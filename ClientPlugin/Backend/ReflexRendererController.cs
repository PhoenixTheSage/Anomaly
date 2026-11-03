using System;
using System.Threading;
using VRageRender;

namespace ClientPlugin.Backend;

internal interface IReflexRendererBridge
{
    int LifecycleVersion { get; }
    bool Ready { get; }
    object[] Snapshot();
    bool SetLifecycle(Func<object, bool, ulong[]> begin, Action<bool, int> end, Func<int, bool> validate);
    int Configure(ulong epoch, int mode);
    int Sleep(ulong epoch);
    int Marker(ulong epoch, ulong id, uint marker);
    void PrepareRetirement();
    int Retire(ulong epoch);
}

// All native retirement runs at the renderer's closed-frame pre-Apply boundary.
// Input callbacks never take the controller's registration lock or a queue lock
// around driver calls. An accepted configuration is not measured latency proof.
internal sealed class ReflexRendererController
{
    sealed class State
    {
        internal bool Enabled, Bound;
        internal uint Revision;
        internal int Mode, Result;
        internal ulong Epoch, Sleeps, Markers;
        internal bool Usable => Enabled && Bound && Epoch != 0;
        internal static State Read(object[] a)
        {
            if (a == null || a.Length != 9 || !(a[0] is int v) || v != 1 || !(a[1] is bool enabled) ||
                !(a[2] is uint revision) || !(a[3] is bool bound) || !(a[4] is int mode) || mode < -1 || mode > 2 ||
                !(a[5] is int result) || !(a[6] is ulong epoch) || !(a[7] is ulong sleeps) || !(a[8] is ulong markers)) return null;
            return new State { Enabled = enabled, Bound = bound, Revision = revision, Mode = mode, Result = result,
                Epoch = epoch, Sleeps = sleeps, Markers = markers };
        }
    }
    sealed class Session
    {
        internal readonly ulong Epoch;
        internal readonly MySharedData Shared;
        internal int Mode = -1, Armed, Stopping, Failure;
        internal long Inputs, Outputs;
        internal Session(ulong epoch, MySharedData shared) { Epoch = epoch; Shared = shared; }
    }
    sealed class Draw
    {
        internal ReflexRendererController Owner;
        internal Session Session;
        internal ReflexFrameAdmission.Output Output;
    }
    [ThreadStatic] static Draw drawing;
    readonly IReflexRendererBridge bridge;
    readonly string backend;
    readonly uint minimumRevision;
    readonly object registration = new object();
    Session session;
    State observed;
    int connected, route, disposed;
    int blockedMode = -1;
    ulong blockedEpoch;
    string status = "Reflex controller pending";
    internal ReflexRendererController(IReflexRendererBridge bridge, string backend = "Vulkan", uint minimumRevision = 3)
    { this.bridge = bridge;this.backend = backend;this.minimumRevision = minimumRevision; }
    bool Usable(State state) => state != null && state.Usable && state.Revision >= minimumRevision;
    int Wanted => Volatile.Read(ref route) != 0 && Volatile.Read(ref disposed) == 0 ? ReflexService.RequestedMode : 0;
    internal bool Available
    {
        get
        {
            var s = Volatile.Read(ref session);var state = Volatile.Read(ref observed);
            return s != null && state != null && Usable(state) && state.Epoch == s.Epoch &&
                Volatile.Read(ref s.Armed) != 0 && Volatile.Read(ref s.Stopping) == 0 &&
                Volatile.Read(ref s.Failure) == 0 && Wanted > 0 && ReflexService.Admission.Enabled;
        }
    }
    internal int AppliedMode => Volatile.Read(ref session) != null ? -1 : 0;
    internal int ConfiguredMode => Volatile.Read(ref session) is Session s ? Volatile.Read(ref s.Mode) : -1;
    internal string Status
    {
        get
        {
            var s = Volatile.Read(ref session);
            return Volatile.Read(ref status) + (s == null ? "" : "; native epoch " + s.Epoch + ", configured mode " + Volatile.Read(ref s.Mode) +
                ", input scopes " + Interlocked.Read(ref s.Inputs) + ", admitted outputs queued " + Interlocked.Read(ref s.Outputs)) +
                "; effective driver mode and latency reduction unverified";
        }
    }
    State Snapshot()
    {
        State state;
        try { state = State.Read(bridge.Snapshot()); }
        catch (Exception error)
        {
            // A failed diagnostic is unknown state, not a reason to skip Off
            // or shutdown retirement of the epoch we already own.
            state = null;status = backend + " Reflex diagnostic failed: " + error.GetBaseException().Message;
        }
        Volatile.Write(ref observed, state);return state;
    }
    bool Blocked(int mode, State state)
    {
        lock (registration)
        {
            if (blockedMode < 0) return false;
            if (mode != blockedMode || (blockedEpoch != 0 && state != null && state.Epoch != blockedEpoch))
            { blockedMode = -1; blockedEpoch = 0; return false; }
            return true;
        }
    }
    internal void Update(bool vulkan)
    {
        Volatile.Write(ref route, vulkan ? 1 : 0);
        if (Wanted == 0)
        {
            lock (registration) { blockedMode = -1;blockedEpoch = 0; }
            var stopping = Volatile.Read(ref session);
            if (stopping != null) ReflexQueueHooks.SuspendOwner(stopping, backend + " Reflex stop requested; retiring at next Draw");
            else status = backend + " Reflex Off";
            return;
        }
        if (Volatile.Read(ref connected) != 0) return;
        try
        {
            var state = Snapshot();
            if (state == null || !Usable(state) || bridge.LifecycleVersion != 2 || !bridge.Ready || !ReflexQueueHooks.Installed)
            { status = backend + " Reflex unavailable: device, required attribution or lifecycle API pending";return; }
            if (Blocked(Wanted, state)) return;
            lock (registration)
            {
                if (connected == 0 && Wanted > 0 && bridge.SetLifecycle(BeginDraw, EndDraw, ValidateDraw))
                { Volatile.Write(ref connected, 1);status = backend + " Reflex waiting for a matched stock read"; }
            }
        }
        catch (Exception e) { status = backend + " Reflex connection failed: " + e.GetBaseException().Message; }
    }
    void Fault(Session s, int result)
    {
        if (s == null || !ReferenceEquals(Volatile.Read(ref session), s) || Volatile.Read(ref s.Stopping) != 0) return;
        Interlocked.CompareExchange(ref s.Failure, result != 0 ? result : -3, 0);
        // The queue callback rejects only its captured generation; Draw retires
        // this failed session at its next closed boundary.
    }
    bool BeginInput(Session s, ulong id)
    {
        bool started = false;
        try
        {
            int mode = Wanted;
            if (mode == 0 || !ReferenceEquals(Volatile.Read(ref session), s) || s.Stopping != 0 || s.Failure != 0) return false;
            if (Volatile.Read(ref s.Mode) != mode)
            {
                int configured = bridge.Configure(s.Epoch, mode);
                if (configured != 0) { Fault(s, configured);return false; }
                Volatile.Write(ref s.Mode, mode);
            }
            int result = bridge.Sleep(s.Epoch);
            if (result != 0) { Fault(s, result);return false; }
            if (Wanted == 0 || s.Stopping != 0 || !ReferenceEquals(Volatile.Read(ref session), s)) return false;
            result = bridge.Marker(s.Epoch, id, 0);
            if (result != 0) { Fault(s, result);return false; }
            started = true;Interlocked.Increment(ref s.Inputs);return true;
        }
        catch { if (started) try { bridge.Marker(s.Epoch, id, 1); } catch { } Fault(s, -3);return false; }
    }
    bool EndInput(Session s, ulong id)
    {
        try { int result = bridge.Marker(s.Epoch, id, 1);if (result == 0) return true;Fault(s, result); }
        catch { Fault(s, -3); }
        return false;
    }
    bool Stop(Session s, State state, string why)
    {
        if (s == null) return true;
        Volatile.Write(ref s.Stopping, 1);ReflexQueueHooks.SuspendOwner(s, why);
        try
        {
            bridge.PrepareRetirement();
            // A changed, observed epoch or a destroyed binding already retired
            // this session. A missing diagnostic alone is not proof of that.
            if (state == null || (state.Bound && state.Epoch == s.Epoch))
            {
                int result = bridge.Retire(s.Epoch);
                if (result != 0 && result != -1000001004)
                { status = backend + " Reflex retirement pending, native result " + result;return false; }
            }
            Interlocked.CompareExchange(ref session, null, s);
            return true;
        }
        catch (Exception e) { status = backend + " Reflex retirement pending: " + e.GetBaseException().Message;return false; }
    }
    void Disconnect()
    {
        lock (registration)
        {
            if (connected != 0 && bridge.SetLifecycle(null, null, null)) Volatile.Write(ref connected, 0);
        }
    }
    ulong[] BeginDraw(object source, bool draw)
    {
        drawing = null;
        try
        {
            var state = Snapshot();var s = Volatile.Read(ref session);int mode = Wanted;
            bool fault = s != null && Volatile.Read(ref s.Failure) != 0;
            if (s != null && (mode == 0 || !draw || state == null || !Usable(state) || state.Epoch != s.Epoch ||
                !ReferenceEquals(s.Shared, source) || s.Stopping != 0 || fault || (s.Armed != 0 && !ReflexService.Admission.Enabled)))
            {
                if (!Stop(s, state, backend + " Reflex output suspended")) return null;
                if (fault && s.Failure != -1000001004 && state != null && state.Epoch == s.Epoch)
                {
                    var retired = Snapshot();
                    lock (registration) { blockedMode = mode;blockedEpoch = retired?.Epoch ?? 0; }
                    status = backend + " Reflex stopped after native/scheduling failure; change mode or recreate device to retry";
                    Disconnect();return null;
                }
                s = null;state = Snapshot();
            }
            if (mode == 0) { Disconnect();status = backend + " Reflex Off";return null; }
            if (!draw) { status = backend + " Reflex paused for non-drawable output";return null; }
            if (state == null || !Usable(state) || !(source is MySharedData shared) || Blocked(mode, state)) return null;
            if (s == null)
            {
                s = new Session(state.Epoch, shared);Volatile.Write(ref session, s);
                int result = bridge.Configure(s.Epoch, mode);
                if (result != 0) { Fault(s, result);return null; }
                Volatile.Write(ref s.Mode, mode);
            }
            if (Volatile.Read(ref s.Armed) == 0)
            {
                var captured = s;
                if (!ReflexQueueHooks.TryArm(shared, id => BeginInput(captured, id), id => EndInput(captured, id), captured)) return null;
                Volatile.Write(ref s.Armed, 1);
            }
            var output = ReflexQueueHooks.BeginOutput(true, s);
            if (output == null) { Stop(s, Snapshot(), backend + " Reflex admission canceled before freeze");return null; }
            drawing = new Draw { Owner = this, Session = s, Output = output };
            status = backend + " Reflex admission active";
            return output.Parent.Id == 0 ? new ulong[4] : new[] { s.Epoch, output.Parent.Id, output.Ordinal, checked((ulong)output.Parent.Generation) };
        }
        catch (Exception e) { status = backend + " Reflex Draw failure: " + e.GetBaseException().Message;Fault(Volatile.Read(ref session), -3);return null; }
    }
    bool ValidateDraw(int result)
    {
        var draw = drawing;
        if (draw == null || !ReferenceEquals(draw.Owner, this)) return result == 0;
        var state = Snapshot();
        if (result == 0 && Wanted > 0 && state != null && Usable(state) && state.Epoch == draw.Session.Epoch &&
            ReflexService.Admission.IsCurrentOutput(draw.Output)) return true;
        bool nativeFailure = result != 0 && result != -1000001004;
        if (nativeFailure) Fault(draw.Session, result);
        if (Stop(draw.Session, state, backend + " Reflex provisional output canceled before packet capture") && nativeFailure)
        {
            var retired = Snapshot();
            lock (registration) { blockedMode = draw.Session.Mode;blockedEpoch = retired?.Epoch ?? 0; }
            status = backend + " Reflex stopped after native result " + result + "; change mode or recreate device to retry";
            Disconnect();
        }
        return false;
    }
    void EndDraw(bool produced, int result)
    {
        var draw = drawing;
        if (draw == null || !ReferenceEquals(draw.Owner, this)) return;
        drawing = null;
        try
        {
            bool closed = ReflexQueueHooks.EndOutput();
            if (draw.Session.Stopping != 0 || !ReferenceEquals(Volatile.Read(ref session), draw.Session)) return;
            if (!produced || result != 0 || !closed) { Fault(draw.Session, result != 0 ? result : -1000001004);return; }
            if (draw.Output.Parent.Id != 0 && draw.Output.IsBase) Interlocked.Increment(ref draw.Session.Outputs);
        }
        catch { Fault(draw.Session, -3); }
    }
    internal void Shutdown()
    {
        Volatile.Write(ref disposed, 1);
        var stopping = Volatile.Read(ref session);
        if (stopping != null) ReflexQueueHooks.SuspendOwner(stopping, backend + " Reflex host shutting down");
        // Retain the registered callback until its next closed-frame boundary.
        // If the renderer stops first, native device destruction resets pacing.
        status = backend + " Reflex shutdown pending closed-frame retirement";
    }
}
