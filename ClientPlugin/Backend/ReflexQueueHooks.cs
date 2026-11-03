using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using VRage.Collections;
using VRage.Library.Utils;
using VRageRender;

namespace ClientPlugin.Backend;

/// <summary>Queue and triple-buffer adapter for the admitted-input contract.
/// Installed hooks pass through stock behavior until a native adapter explicitly
/// arms them. No graphics calls or sleeps occur under MySharedData's spinlock.</summary>
internal static class ReflexQueueHooks
{
    const string Owner = "Anomaly.Reflex.QueueAdmission";
    static readonly object Control = new object(), MemoGate = new object();
    static ConditionalWeakTable<MySharedData, SelectedFrame> Sources = new ConditionalWeakTable<MySharedData, SelectedFrame>();
    static ConditionalWeakTable<MyUpdateFrame, SelectedFrame> FrameOwners = new ConditionalWeakTable<MyUpdateFrame, SelectedFrame>();
    static ConditionalWeakTable<object, BatchCalls> Batches = new ConditionalWeakTable<object, BatchCalls>();
    static readonly List<MethodInfo> Targets = new List<MethodInfo>();
    static Harmony harmony;
    static bool failed;
    static PropertyInfo currentFrame;
    static Callbacks callbacks;
    [ThreadStatic] static Producer producer;
    [ThreadStatic] static ReflexFrameAdmission.Output output;
    internal static string HookStatus { get; private set; } = "queue hooks not installed";
    internal static bool Installed => harmony != null;

    sealed class SelectedFrame { internal MyUpdateFrame Frame; }
    sealed class Callbacks
    {
        internal readonly Func<ulong, bool> BeginInput, EndInput;
        internal readonly object Owner;
        internal Callbacks(Func<ulong, bool> begin, Func<ulong, bool> end, object owner) { BeginInput = begin; EndInput = end;Owner = owner; }
    }
    sealed class Producer
    {
        internal ReflexFrameAdmission.Ticket Ticket;
        internal Callbacks Callbacks;
        internal bool Ended, Ordinary, Published;
    }
    sealed class BatchCalls
    {
        internal readonly Action Commit;
        internal readonly Func<bool> Refresh;
        internal BatchCalls(object queue)
        {
            Commit = (Action)Delegate.CreateDelegate(typeof(Action), queue, queue.GetType().GetMethod("CommitWrite"));
            Refresh = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), queue, queue.GetType().GetMethod("RefreshRead"));
        }
    }

    internal static bool Ensure()
    {
        if (Installed) return true;
        if (failed) return false;
        var candidate = new Harmony(Owner);
        try
        {
            var type = typeof(MySharedData).Assembly.GetType("VRageRender.MyUpdateData", true);
            currentFrame = type.GetProperty("CurrentUpdateFrame");
            var queueCommit = Required(type, "CommitUpdateFrame", Type.EmptyTypes);
            var queueRead = Required(type, "GetRenderFrame", new[] { typeof(bool).MakeByRefType() });
            var sharedCommit = Required(typeof(MySharedData), "AfterUpdate", new[] { typeof(MyTimeSpan?), typeof(bool) });
            var sharedRead = Required(typeof(MySharedData), "GetRenderFrame", new[] { typeof(bool).MakeByRefType() });
            var sharedDraw = Required(typeof(MySharedData), "GetDrawRenderFrame", Type.EmptyTypes);
            var retire = Required(typeof(MySharedData), "ReturnPreFrame", new[] { typeof(MyUpdateFrame) });
            if (currentFrame == null) throw new MissingMemberException(type.FullName, "CurrentUpdateFrame");
            candidate.Patch(queueCommit, prefix: Hook(nameof(CaptureCommit)), postfix: Hook(nameof(Enqueued)));
            candidate.Patch(queueRead, prefix: Hook(nameof(ReadQueue)), postfix: Hook(nameof(SelectedQueue)));
            candidate.Patch(sharedCommit, prefix: Hook(nameof(BeforeSharedCommit)), transpiler: Hook(nameof(CommitWrites)));
            candidate.Patch(sharedRead, postfix: Hook(nameof(RememberRead)), transpiler: Hook(nameof(RefreshReads)));
            candidate.Patch(sharedDraw, prefix: Hook(nameof(SpecialDraw)));
            candidate.Patch(retire, prefix: Hook(nameof(Retired)));
            harmony = candidate; HookStatus = "queue and matched billboard hooks installed";
            return true;
        }
        catch (Exception e)
        {
            foreach (var target in Targets) candidate.Unpatch(target, HarmonyPatchType.All, Owner);
            failed = true; HookStatus = "queue hooks unavailable: " + e.GetBaseException().Message;
            return false;
        }
    }

    static MethodInfo Required(Type type, string name, Type[] arguments)
    {
        var method = AccessTools.DeclaredMethod(type, name, arguments);
        if (method == null) throw new MissingMethodException(type.FullName, name);
        Targets.Add(method); return method;
    }
    static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(ReflexQueueHooks), name);

    /// <summary>Caller must already have a complete native render/present adapter.
    /// Arming requires a known stock read so the transition need not blank a frame.
    /// Callbacks run outside the game's queue lock; false means they retired their
    /// partial native operation and admission must stop.</summary>
    internal static bool TryArm(MySharedData shared, Func<ulong, bool> beginInput, Func<ulong, bool> endInput, object owner = null)
    {
        if (!Installed || shared == null || beginInput == null || endInput == null) return false;
        lock (Control)
        lock (MemoGate)
        {
            if (!Sources.TryGetValue(shared, out var source) || source.Frame == null) return false;
            callbacks = new Callbacks(beginInput, endInput, owner);
            ReflexService.Admission.Reset(true, "native adapter armed");
            return ReflexService.Admission.SeedUntrackedParent(source.Frame);
        }
    }

    internal static void Suspend(string why)
    {
        lock (Control) { callbacks = null; ReflexService.Admission.Reset(false, why); }
    }

    internal static void SuspendOwner(object owner, string why)
    {
        if (owner == null) return;
        lock (Control)
        {
            if (callbacks != null && ReferenceEquals(callbacks.Owner, owner))
            { callbacks = null;ReflexService.Admission.Reset(false, why); }
        }
    }

    static void Suspend(Callbacks expected, long generation, string why)
    {
        lock (Control)
        {
            // A driver call can return after another Draw armed a new session.
            // Its failure must not invalidate the replacement's input demand.
            if (ReferenceEquals(callbacks, expected) && ReflexService.Admission.Invalidate(generation, why)) callbacks = null;
        }
    }

    internal static void BeginSimulationScope(bool tracking)
    {
        if (producer != null)
        {
            EndSimulationScope();
            Suspend("nested or unclosed input scope");
            return;
        }
        producer = null;
        Callbacks native; ReflexFrameAdmission.Ticket ticket;
        lock (Control)
        {
            native = callbacks;
            if (!tracking || native == null || !ReflexService.Admission.TryClaim(out ticket)) return;
        }
        try
        {
            if (!native.BeginInput(ticket.Id)) { Suspend(native, ticket.Generation, "native pre-input frame start refused"); return; }
            if (!ReflexService.Admission.ShouldCommitBatches(ticket))
            { native.EndInput(ticket.Id); return; }
            producer = new Producer { Ticket = ticket, Callbacks = native };
        }
        catch (Exception e) { Suspend(native, ticket.Generation, "native input start: " + e.GetBaseException().Message); }
    }

    internal static void EndSimulationScope()
    {
        var scope = producer; producer = null;
        if (scope == null) return;
        if (!scope.Ended) EndInput(scope);
        if (!scope.Published) ReflexService.Admission.Invalidate(scope.Ticket.Generation, "simulation ended without an ordinary queued admission");
    }

    static bool EndInput(Producer scope)
    {
        scope.Ended = true;
        try
        {
            if (scope.Callbacks.EndInput(scope.Ticket.Id)) return true;
            Suspend(scope.Callbacks, scope.Ticket.Generation, "native simulation end refused");
        }
        catch (Exception e) { Suspend(scope.Callbacks, scope.Ticket.Generation, "native simulation end: " + e.GetBaseException().Message); }
        return false;
    }

    internal static ReflexFrameAdmission.Output BeginOutput(bool draw, object owner = null)
    {
        if (output != null) Suspend("previous draw scope was not closed");
        output = null;
        if (!draw) { Suspend("Draw(false) is not an application output"); return null; }
        lock (Control)
        {
            if (owner != null && (callbacks == null || !ReferenceEquals(callbacks.Owner, owner))) return null;
            ReflexService.Admission.RequestFreshOutput();
            ReflexService.Admission.TryFreeze(out output);
            return output;
        }
    }

    internal static bool EndOutput()
    {
        var scope = output; output = null;
        return scope != null && ReflexService.Admission.FinishOutput(scope);
    }

    static void BeforeSharedCommit(MyTimeSpan? updateTimestamp)
    {
        if (!ReflexService.Admission.Enabled) return;
        if (!updateTimestamp.HasValue) { Suspend("special loading/progress frame publication"); return; }
        var scope = producer;
        if (scope == null) return; // Unadmitted ticks still enqueue state messages.
        if (scope.Published || scope.Ordinary) { Suspend("multiple ordinary commits in one input scope"); return; }
        scope.Ordinary = true;
        EndInput(scope); // Before taking MySharedData.m_lock.
    }

    static void CaptureCommit(object __instance, out MyUpdateFrame __state) =>
        __state = (MyUpdateFrame)currentFrame.GetValue(__instance);

    static void Enqueued(MyUpdateFrame __state)
    {
        var scope = producer;
        if (scope != null && scope.Ordinary && scope.Ended)
            scope.Published = ReflexService.Admission.Commit(scope.Ticket, __state);
    }

    static bool ReadQueue(ref MyUpdateFrame __result, ref bool isPreFrame,
        MyConcurrentQueue<MyUpdateFrame> ___m_updateDataQueue, ManualResetEvent ___m_overflowGate)
    {
        if (!ReflexService.Admission.Enabled) return true;
        if (output == null)
        {
            // Never consume a reservation that became ready after this draw froze.
            __result = null; isPreFrame = false; ___m_overflowGate.Set(); return false;
        }
        if (___m_updateDataQueue.TryPeek(out var front) && ReflexService.Admission.IsFrozenTarget(output, front))
        { __result = front; isPreFrame = false; ___m_overflowGate.Set(); return false; }
        return true; // Earlier one-shot/state messages retire in the stock order.
    }

    static void SelectedQueue(MyUpdateFrame __result, bool isPreFrame)
    {
        if (!isPreFrame && output != null && ReflexService.Admission.Enabled)
            ReflexService.Admission.Selected(output, __result);
    }

    static void RememberRead(MySharedData __instance, MyUpdateFrame __result, bool isPreFrame)
    {
        if (isPreFrame || __result == null) return;
        lock (MemoGate)
        {
            var state = Sources.GetValue(__instance, _ => new SelectedFrame());
            if (state.Frame != null) FrameOwners.Remove(state.Frame);
            state.Frame = __result;
            FrameOwners.Remove(__result); FrameOwners.Add(__result, state);
        }
    }

    static void SpecialDraw(MySharedData __instance)
    {
        if (ReflexService.Admission.Enabled) Suspend("deferred/loading draw has separate state consumers");
        // This lane refreshes ordinary billboards without the paired triangle
        // read. Require a new matched stock read before warming admission again.
        lock (MemoGate)
        {
            if (Sources.TryGetValue(__instance, out var state) && state.Frame != null) FrameOwners.Remove(state.Frame);
            Sources.Remove(__instance);
        }
    }

    static void Retired(MyUpdateFrame frame)
    {
        lock (MemoGate)
        {
            if (frame != null && FrameOwners.TryGetValue(frame, out var owner) && ReferenceEquals(owner.Frame, frame)) owner.Frame = null;
            if (frame != null) FrameOwners.Remove(frame);
        }
        ReflexService.Admission.Retire(frame);
    }

    static void CommitBatch(object queue)
    {
        if (!ReflexService.Admission.Enabled || (producer != null && producer.Ordinary && producer.Published &&
            ReflexService.Admission.ShouldCommitBatches(producer.Ticket)))
            Batches.GetValue(queue, q => new BatchCalls(q)).Commit();
        // Stock Write.Clear remains in place on every producer tick.
    }

    static bool RefreshBillboards(object queue) => RefreshBatch(queue, 1);
    static bool RefreshTriangles(object queue) => RefreshBatch(queue, 2);
    static bool RefreshBatch(object queue, int batch)
    {
        if (!ReflexService.Admission.Enabled) return Batches.GetValue(queue, q => new BatchCalls(q)).Refresh();
        var scope = output;
        if (!ReflexService.Admission.ShouldPromoteBatches(scope)) return false;
        bool changed = Batches.GetValue(queue, q => new BatchCalls(q)).Refresh();
        if (changed) ReflexService.Admission.Promoted(scope, batch);
        else ReflexService.Admission.Invalidate(scope.Parent.Generation, "admitted billboard batch did not promote");
        return changed;
    }

    static IEnumerable<CodeInstruction> CommitWrites(IEnumerable<CodeInstruction> source) => ReplaceCalls(source, "CommitWrite", false);
    static IEnumerable<CodeInstruction> RefreshReads(IEnumerable<CodeInstruction> source) => ReplaceCalls(source, "RefreshRead", true);
    static IEnumerable<CodeInstruction> ReplaceCalls(IEnumerable<CodeInstruction> source, string name, bool refresh)
    {
        var result = new List<CodeInstruction>(); int count = 0;
        foreach (var original in source)
        {
            var instruction = new CodeInstruction(original);
            if ((instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt) &&
                instruction.operand is MethodInfo method && method.Name == name &&
                method.DeclaringType.Name.StartsWith("MySwapQueue`", StringComparison.Ordinal))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.Method(typeof(ReflexQueueHooks), refresh ?
                    count == 0 ? nameof(RefreshBillboards) : nameof(RefreshTriangles) : nameof(CommitBatch));
                ++count;
            }
            result.Add(instruction);
        }
        if (count != 2) throw new InvalidOperationException("Reflex expected two stock billboard " + name + " sites, found " + count);
        return result;
    }

    internal static void Shutdown()
    {
        EndSimulationScope();
        Suspend("queue host stopped");
        if (harmony != null) foreach (var method in Targets) harmony.Unpatch(method, HarmonyPatchType.All, Owner);
        harmony = null; failed = false; Targets.Clear(); output = null; producer = null;
        lock (MemoGate)
        {
            Sources = new ConditionalWeakTable<MySharedData, SelectedFrame>();
            FrameOwners = new ConditionalWeakTable<MyUpdateFrame, SelectedFrame>();
            Batches = new ConditionalWeakTable<object, BatchCalls>();
        }
        HookStatus = "queue hooks not installed";
    }
}
