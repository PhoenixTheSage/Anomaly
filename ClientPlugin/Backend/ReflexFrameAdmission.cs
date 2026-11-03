using System;

namespace ClientPlugin.Backend;

/// <summary>One outstanding fresh-input reservation. It schedules application
/// frames, not physical presents. GPU completion never participates in this gate.
/// Queue/billboard adapters must call these transitions under the game's queue
/// lock where appropriate; this type never acquires that non-reentrant lock.</summary>
internal sealed class ReflexFrameAdmission
{
    internal readonly struct Ticket
    {
        internal readonly ReflexFrameAdmission Owner;
        internal readonly ulong Id;
        internal readonly long Generation;
        internal Ticket(ReflexFrameAdmission owner, ulong id, long generation)
        { Owner = owner; Id = id; Generation = generation; }
    }

    internal sealed class Output
    {
        internal readonly Ticket Parent;
        internal readonly object Frame;
        internal readonly ulong Ordinal;
        internal bool ReadsCompleted, Closed;
        internal bool IsBase => Ordinal == 0;
        internal Output(Ticket parent, object frame, ulong ordinal)
        { Parent = parent; Frame = frame; Ordinal = ordinal; }
    }

    readonly object gate = new object();
    bool enabled, demand, committed, selected;
    long generation;
    ulong nextId, nextOrdinal;
    Ticket pending, parent;
    object pendingFrame, parentFrame;
    Output open;
    int promotions;
    string reason = "host queue and billboard adapters not attached";
    internal bool Enabled { get { lock (gate) return enabled; } }

    internal string Status
    {
        get
        {
            lock (gate)
            {
                if (!enabled) return "frame admission unavailable: " + reason;
                return "frame admission generation " + generation + ": " +
                    (pending.Id != 0 ? committed ? "committed reservation awaiting matched reads" : "claimed before input" :
                     demand ? "fresh input requested" : "idle") + "; parent " + parent.Id;
            }
        }
    }

    internal void Reset(bool enable, string why)
    { lock (gate) ResetLocked(enable, why); }

    void ResetLocked(bool enable, string why)
    {
        ++generation; enabled = enable; reason = why;
        demand = committed = selected = false; pending = parent = default;
        pendingFrame = parentFrame = null; open = null; promotions = 0; nextOrdinal = 0;
        // Never reuse an application frame ID, including after device/session reset.
    }

    internal void RequestFreshOutput()
    {
        lock (gate) { if (enabled && pending.Id == 0) demand = true; }
    }

    internal bool SeedUntrackedParent(object frame)
    {
        lock (gate)
        {
            if (!enabled || frame == null || pending.Id != 0 || parentFrame != null || open != null) return false;
            parent = new Ticket(this, 0, generation); parentFrame = frame; nextOrdinal = 0;
            return true; // Warm-up output ID 0 must never be sent as a native frame.
        }
    }

    /// <summary>Only a successful claim may invoke native pre-input sleep.
    /// Other simulation ticks continue normally, without emitting native frames.</summary>
    internal bool TryClaim(out Ticket ticket)
    {
        lock (gate)
        {
            ticket = default;
            if (!enabled || !demand || pending.Id != 0) return false;
            if (nextId == ulong.MaxValue) throw new InvalidOperationException("Reflex application frame IDs exhausted");
            pending = ticket = new Ticket(this, ++nextId, generation);
            demand = false; committed = false; pendingFrame = null;
            return true;
        }
    }

    bool IsPending(Ticket ticket) => ticket.Owner == this && ticket.Generation == generation &&
        ticket.Id != 0 && ticket.Id == pending.Id;

    /// <summary>Call only after CommitUpdateFrame has actually enqueued frame,
    /// inside MySharedData's lock. Its AfterUpdate prefix is too early.</summary>
    internal bool Commit(Ticket ticket, object frame)
    {
        lock (gate)
        {
            if (!enabled || frame == null || !IsPending(ticket) || committed) return false;
            if (ReferenceEquals(frame, parentFrame))
            { ResetLocked(false, "pooled queue object reused before parent retirement"); return false; }
            pendingFrame = frame; committed = true; return true;
        }
    }

    internal bool ShouldCommitBatches(Ticket producer)
    { lock (gate) return enabled && IsPending(producer); }

    /// <summary>Freeze before frame-specific graphics calls, not while probing
    /// GetRenderFrame. A later game commit cannot replace this output's target.</summary>
    internal bool TryFreeze(out Output output)
    {
        lock (gate)
        {
            output = null;
            if (!enabled || open != null) return false;
            if (committed) output = new Output(pending, pendingFrame, 0);
            else if (parentFrame != null)
            {
                if (nextOrdinal == ulong.MaxValue) throw new InvalidOperationException("Reflex output ordinals exhausted");
                output = new Output(parent, parentFrame, ++nextOrdinal);
            }
            if (output == null) return false;
            open = output; selected = false; promotions = 0;
            return true;
        }
    }

    /// <summary>Queue adapter peeks, never dequeues, the matching target and sets
    /// the stock overflow event. Earlier state preframes may retire in order.</summary>
    internal bool IsFrozenTarget(Output output, object frame)
    {
        lock (gate) return enabled && output != null && ReferenceEquals(open, output) &&
            output.Parent.Generation == generation && ReferenceEquals(output.Frame, frame);
    }

    internal bool Selected(Output output, object actualFrame)
    {
        lock (gate)
        {
            if (!enabled || output == null || !ReferenceEquals(open, output)) return false;
            if (!ReferenceEquals(output.Frame, actualFrame))
            { ResetLocked(false, "selected queue object differs from frozen admission"); return false; }
            selected = true;
            if (!output.IsBase) { output.ReadsCompleted = true; open = null; return true; }
            CompletePromotionLocked();
            return true;
        }
    }

    internal bool ShouldPromoteBatches(Output output)
    {
        lock (gate) return enabled && output != null && ReferenceEquals(open, output) && output.IsBase &&
            IsPending(output.Parent) && committed;
    }

    /// <param name="batch">1 for billboards, 2 for triangle billboards.</param>
    internal bool Promoted(Output output, int batch)
    {
        lock (gate)
        {
            if (batch != 1 && batch != 2) throw new ArgumentOutOfRangeException(nameof(batch));
            if (!enabled || output == null || !ReferenceEquals(open, output) || !output.IsBase || !IsPending(output.Parent)) return false;
            promotions |= batch;
            CompletePromotionLocked();
            return true;
        }
    }

    void CompletePromotionLocked()
    {
        if (!selected || promotions != 3) return;
        parent = pending; parentFrame = pendingFrame; nextOrdinal = 0;
        open.ReadsCompleted = true;
        pending = default; pendingFrame = null; committed = false;
        open = null; selected = false; promotions = 0;
        // Release producer demand only after both triple buffers have promoted.
        demand = true;
    }

    internal void Retire(object frame)
    {
        if (frame == null) return;
        lock (gate)
        {
            if (!enabled) return;
            if (ReferenceEquals(frame, pendingFrame) || (open != null && ReferenceEquals(frame, open.Frame)))
            { ResetLocked(false, "admitted queue object retired before its reads completed"); return; }
            if (ReferenceEquals(frame, parentFrame)) { parent = default; parentFrame = null; nextOrdinal = 0; }
        }
    }

    internal bool Invalidate(long expectedGeneration, string why)
    {
        lock (gate)
        {
            if (generation != expectedGeneration) return false;
            ResetLocked(false, why);return true;
        }
    }

    internal bool IsCurrentOutput(Output output)
    {
        lock (gate) return enabled && output != null && output.Parent.Owner == this &&
            output.Parent.Generation == generation && !output.Closed && output.ReadsCompleted && !ReferenceEquals(open, output);
    }

    internal bool FinishOutput(Output output)
    {
        lock (gate)
        {
            if (!enabled || output == null || output.Parent.Owner != this || output.Parent.Generation != generation || output.Closed) return false;
            if (ReferenceEquals(open, output) || !output.ReadsCompleted)
            { ResetLocked(false, "draw ended before its queue and billboard reads completed"); return false; }
            output.Closed = true;
            return true;
        }
    }
}
