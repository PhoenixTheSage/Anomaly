using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using VRage.Render11.Common;
using System.Threading;
using HarmonyLib;
using SharpDX;
using SharpDX.DXGI;
using VRageRender;

namespace ClientPlugin.ShaderFramework.Reflex;

/// <summary>Anomaly-owned DX11 boundary. No plugin receives device pointers.
/// Render submission stays open through Present prefixes (including SE-FG's
/// preparation); the exact physical Present call closes it.</summary>
public static class ReflexDx11Bridge
{
    const string Owner = "Anomaly.Reflex.Dx11";
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    sealed class Callbacks
    {
        internal Func<object, bool, ulong[]> Begin;
        internal Func<int, bool> Validate;
        internal Action<bool, int> End;
    }
    sealed class Output
    {
        internal Callbacks Callbacks;
        internal NvReflexDevice Device;
        internal ulong Epoch, Parent, Ordinal;
        internal int Result;
        internal bool Drawable, Validated, RenderOpen, Presented, Canceled;
    }
    static readonly object Gate = new object();
    static Harmony harmony;
    static Callbacks callbacks;
    static NvReflexDevice device;
    static IntPtr attachedPointer, attemptedPointer;
    static DateTime nextAttach;
    static string diagnostic;
    public static string Diagnostic() => Volatile.Read(ref diagnostic);
    static string status = "DX11 Reflex boundary not installed";
    [ThreadStatic] static Output output;
    [ThreadStatic] static Generated generated;
    public static int LifecycleVersion() => 2;
    public static bool Ready() => harmony != null && Volatile.Read(ref device)?.Snapshot().Bound == true;
    public static string Status() => Volatile.Read(ref status);
    public static bool Install()
    {
        lock (Gate)
        {
            if (harmony != null) return true;
            var candidate = new Harmony(Owner);
            try
            {
                candidate.Patch(AccessTools.DeclaredMethod(typeof(MyRender11), "FullDraw", new[] { typeof(bool) }),
                    prefix: Hook(nameof(BeforeDraw)), finalizer: Hook(nameof(AfterDraw)));
                candidate.Patch(AccessTools.DeclaredMethod(typeof(MyRender11), "SimpleDraw", new[] { typeof(bool) }), prefix: Hook(nameof(BeforeSimpleDraw)));
                candidate.Patch(AccessTools.DeclaredMethod(typeof(MyRender11), "ProcessMessageQueue", new[] { typeof(bool) }),
                    postfix: Hook(nameof(AfterQueue)));
                candidate.Patch(AccessTools.DeclaredMethod(typeof(MyRender11), "Present", Type.EmptyTypes),
                    transpiler: Hook(nameof(PresentCalls)), finalizer: Hook(nameof(AfterPresent)));
                candidate.Patch(AccessTools.DeclaredMethod(typeof(MyRender11), "DisposeDevice", Type.EmptyTypes),
                    prefix: Hook(nameof(BeforeDispose)));
                harmony = candidate;status = "DX11 Reflex waiting for renderer device";return true;
            }
            catch (Exception error)
            { diagnostic = error.ToString();candidate.UnpatchAll(Owner);status = "DX11 Reflex boundary failed: " + error.GetBaseException().Message;return false; }
        }
    }
    static HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(ReflexDx11Bridge), method);
    public static bool SetLifecycle(Func<object, bool, ulong[]> begin, Action<bool, int> end, Func<int, bool> validate)
    {
        if ((begin == null) != (end == null) || (begin != null && validate == null)) return false;
        Volatile.Write(ref callbacks, begin == null ? null : new Callbacks { Begin = begin, End = end, Validate = validate });
        return true;
    }
    // Field 2 is this adapter's binding revision (1), not a Vulkan extension
    // revision. DX11 uses the public SetLatencyMarker OOB enum values. The
    // separately exposed R565 async entry point is not required by this path.
    public static object[] Snapshot()
    {
        var binding = Volatile.Read(ref device);if (binding == null) return null;
        var state = binding.Snapshot();
        return new object[] { 1, true, 1u, state.Bound, state.ConfiguredMode, state.Result,
            state.Epoch, state.Sleeps, state.Markers };
    }
    public static object[] DriverStatus()
    {
        var binding = Volatile.Read(ref device);if (binding == null) return null;
        var state = binding.Snapshot();int result = binding.ReadDriverStatus(state.Epoch, out var driver);
        return new object[] { 1, state.Epoch, result, result == 0 ? (int)driver.LowLatency : -1, result == 0 ? (int)driver.UsesGameSleep : -1 };
    }
    // Reports are raw SDK timestamps; an accepted query with zero valid
    // frames is missing timing evidence, not a measured zero-latency result.
    public static object[] LatencyStatus()
    {
        var binding = Volatile.Read(ref device);if (binding == null) return null;
        var state = binding.Snapshot();int result = binding.ReadLatency(state.Epoch, out var reports);
        int valid = 0;NvReflexApi.LatencyFrame latest = default;
        foreach (var frame in reports) if (frame.FrameId != 0) { valid++;latest = frame; }
        return new object[] { 1, state.Epoch, result, valid, latest.FrameId, latest.SimulationStart, latest.SimulationEnd,
            latest.RenderStart, latest.RenderEnd, latest.PresentStart, latest.PresentEnd, latest.GpuStart, latest.GpuEnd };
    }
    public static int Configure(ulong epoch, int mode) => Volatile.Read(ref device)?.Configure(epoch, mode) ?? NvReflexDevice.StaleEpoch;
    public static int Sleep(ulong epoch) => Volatile.Read(ref device)?.Sleep(epoch) ?? NvReflexDevice.StaleEpoch;
    public static int Marker(ulong epoch, ulong id, uint marker) => Volatile.Read(ref device)?.Mark(epoch, id, marker) ?? NvReflexDevice.StaleEpoch;
    public static void PrepareRetirement()
    {
        // The controller calls this on the render thread before mode Off. A
        // rejected queue read can already have a provisional render-start.
        var current = output;
        if (current != null && current.RenderOpen)
        {
            current.RenderOpen = false;
            int result = Mark(current, current.Ordinal == 0 ? 3u : 10u, current.Ordinal != 0);
            if (result != 0) current.Result = result;
        }
        generated?.EndRenderForRetirement();
    }
    public static int Retire(ulong epoch) => Volatile.Read(ref device)?.Retire(epoch) ?? NvReflexDevice.StaleEpoch;
    static void Attach()
    {
        IntPtr pointer = MyRender11.DeviceInstance?.NativePointer ?? IntPtr.Zero;
        if (pointer == attachedPointer && Volatile.Read(ref device) != null) return;
        if (pointer == attemptedPointer && DateTime.UtcNow < nextAttach) return;
        BeforeDispose();attemptedPointer = pointer;nextAttach = DateTime.UtcNow.AddSeconds(2);
        if (pointer != IntPtr.Zero && NvReflexDevice.TryAttach(pointer, out var binding, out var error))
        { attachedPointer = pointer;Volatile.Write(ref device, binding);status = "DX11 Reflex device reference attached"; }
    }
    static void BeforeSimpleDraw()
    {
        Close(false, NvReflexDevice.StaleEpoch);
        var source = Volatile.Read(ref callbacks);if (source == null) return;
        try
        {
            source.Begin(MyRender11.SharedData, false);
            source.End(false, 0);
        }
        catch (Exception error) { status = "DX11 Reflex deferred draw retirement: " + error.GetBaseException().Message; }
    }
    static void BeforeDraw(bool draw)
    {
        Close(false, -3); // An abandoned previous output must not own this Draw.
        try
        {
            Attach();var source = Volatile.Read(ref callbacks);if (source == null) return;
            bool drawable = draw && MyRender11.m_swapchain != null && !MyRender11.m_deferredStateChanges &&
                !MyManagers.Ansel.IsCaptureRunning && !MyRender11.m_screenshot.HasValue;
            if (drawable)
            {
                IntPtr window = MyRender11.m_swapchain.Description.OutputHandle;
                if (window != IntPtr.Zero && IsIconic(window)) drawable = false;
            }
            var packet = source.Begin(MyRender11.SharedData, drawable);
            var current = new Output { Callbacks = source, Device = Volatile.Read(ref device), Drawable = drawable };
            output = current;
            if (packet == null) return;
            if (packet.Length != 4) throw new InvalidOperationException("DX11 Reflex output requires four values");
            current.Epoch = packet[0];current.Parent = packet[1];current.Ordinal = packet[2];
            if (current.Parent == 0) return; // Warm read has no native frame.
            if (!drawable || current.Device == null) { Cancel(current, -3);return; }
            int result = Mark(current, current.Ordinal == 0 ? 2u : 9u, current.Ordinal != 0);
            if (result != 0) { Cancel(current, result);return; }
            current.RenderOpen = true;
        }
        catch (Exception error) { status = "DX11 Reflex draw start: " + error.GetBaseException().Message;Close(false, -3);BeforeSimpleDraw(); }
    }
    static int Mark(Output current, uint marker, bool outOfBand)
    {
        try
        {
            int result = current.Device?.Mark(current.Epoch, current.Parent, marker) ?? NvReflexDevice.StaleEpoch;
            if (result != 0) status = "DX11 Reflex last marker failure: marker=" + marker + ", outOfBand=" + outOfBand + ", api=SetLatencyMarker" +
                ", parent=" + current.Parent + ", epoch=" + current.Epoch + ", result=" + result;
            return result;
        }
        catch (Exception error) { status = "DX11 Reflex marker: " + error.GetBaseException().Message;return -3; }
    }
    static void Cancel(Output current, int result)
    {
        if (current.Canceled) return;
        current.Result = result != 0 ? result : NvReflexDevice.StaleEpoch;current.Canceled = true;
        // The controller can retire the known device epoch before any further
        // frame-specific GPU work. The game/FG renderer continues untracked.
        try { current.Callbacks.Validate(current.Result); }
        catch (Exception error) { status = "DX11 Reflex cancel: " + error.GetBaseException().Message; }
        current.RenderOpen = false;
    }
    static void AfterQueue()
    {
        var current = output;if (current == null || current.Canceled) return;
        try
        {
            if (!current.Callbacks.Validate(current.Result)) { Cancel(current, NvReflexDevice.StaleEpoch);return; }
            current.Validated = true;
        }
        catch (Exception error) { status = "DX11 Reflex queue validation: " + error.GetBaseException().Message;Cancel(current, -3); }
    }
    static Exception AfterDraw(bool draw, Exception __exception)
    {
        if (__exception != null || !draw) Close(false, __exception == null ? 0 : -3);
        return __exception;
    }
    static void EndRender(Output current)
    {
        if (!current.RenderOpen) return;
        current.RenderOpen = false;
        int result = Mark(current, current.Ordinal == 0 ? 3u : 10u, current.Ordinal != 0);
        if (result != 0) Cancel(current, result);
    }
    static int PresentMarker(Output current, bool end)
    {
        if (current == null || current.Parent == 0 || current.Canceled) return 0;
        return Mark(current, current.Ordinal == 0 ? (end ? 5u : 4u) : (end ? 12u : 11u), current.Ordinal != 0);
    }
    static Result ActualPresent(SwapChain swapchain, int interval, PresentFlags flags)
    {
        var current = output;
        if (current != null) { EndRender(current);int start = PresentMarker(current, false);if (start != 0) Cancel(current, start); }
        try
        {
            Result result = swapchain.Present(interval, flags);
            if (current != null) { current.Presented = result.Success;if (result.Failure) current.Result = result.Code; }
            return result;
        }
        catch { if (current != null) current.Result = -3;throw; }
        finally { int end = PresentMarker(current, true);if (end != 0) Cancel(current, end); }
    }
    static IEnumerable<CodeInstruction> PresentCalls(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.DeclaredMethod(typeof(SwapChain), "Present", new[] { typeof(int), typeof(PresentFlags) });
        var replacement = AccessTools.DeclaredMethod(typeof(ReflexDx11Bridge), nameof(ActualPresent));
        var code = new List<CodeInstruction>(instructions);int count = 0;
        foreach (var instruction in code)
            if (instruction.Calls(original)) { instruction.opcode = OpCodes.Call;instruction.operand = replacement;count++; }
        if (count != 2) throw new InvalidOperationException("Expected exactly two stock physical Present calls, found " + count);
        return code;
    }
    static Exception AfterPresent(Exception __exception)
    {
        Close(__exception == null, __exception == null ? 0 : -3);return __exception;
    }
    static void Close(bool success, int result)
    {
        var current = output;output = null;if (current == null) return;
        try
        {
            if (current.RenderOpen) EndRender(current);
            if (result == 0) result = current.Result;
            current.Callbacks.End(success && current.Drawable && current.Validated && current.Presented && !current.Canceled, result);
        }
        catch (Exception error) { status = "DX11 Reflex draw close: " + error.GetBaseException().Message; }
    }
    static void BeforeDispose()
    {
        BeforeSimpleDraw(); // Suspend input and retire while the device is alive.
        var previous = Interlocked.Exchange(ref device, null);attachedPointer = attemptedPointer = IntPtr.Zero;nextAttach = default;
        try { previous?.Dispose(); }
        catch (Exception error) { status = "DX11 Reflex device detach: " + error.GetBaseException().Message; }
    }
    public static IDisposable BeginGeneratedOutput()
    {
        var current = output;
        if (current == null || current.Parent == 0 || !current.Validated || !current.Presented || current.Canceled) return null;
        if (generated != null) { Cancel(current, -3);return null; }
        int result = Mark(current, 9, true);
        if (result != 0) { Cancel(current, result);return null; }
        generated = new Generated(current);return generated;
    }
    public static void PresentGenerated(Action present)
    {
        if (present == null) throw new ArgumentNullException(nameof(present));
        var scope = generated;
        if (scope == null) { present();return; }
        scope.EndRender();var current = scope.Output;
        int result = current.Canceled ? 0 : Mark(current, 11, true);
        if (result != 0) Cancel(current, result);
        bool failed = false;
        try { present(); }
        catch { failed = true;throw; }
        finally
        {
            if (!current.Canceled)
            {
                result = Mark(current, 12, true);if (result != 0) Cancel(current, result);
            }
            if (failed) Cancel(current, -3);
        }
    }
    sealed class Generated : IDisposable
    {
        internal readonly Output Output;
        readonly int thread = Thread.CurrentThread.ManagedThreadId;
        bool renderOpen = true, closed;
        internal Generated(Output output) { Output = output; }
        internal void EndRenderForRetirement()
        {
            if (!renderOpen) return;renderOpen = false;
            int result = Mark(Output, 10, true);if (result != 0) Output.Result = result;
        }
        internal void EndRender()
        {
            if (!renderOpen) return;renderOpen = false;
            if (!Output.Canceled) { int result = Mark(Output, 10, true);if (result != 0) Cancel(Output, result); }
        }
        public void Dispose()
        {
            if (closed) return;
            if (Thread.CurrentThread.ManagedThreadId != thread) throw new InvalidOperationException("Generated DX11 output must close on its entering thread");
            closed = true;
            try { EndRender(); }
            finally { if (ReferenceEquals(generated, this)) generated = null; }
        }
    }
}
