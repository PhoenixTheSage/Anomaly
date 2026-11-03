using System;
using System.Runtime.CompilerServices;

namespace ClientPlugin.Backend;

/// <summary>Associates completed simulation frames with the actual queued update object.
/// Queue objects may be pooled, skipped or consumed repeatedly. Never infer identity
/// from the latest game-thread counter on the render thread.</summary>
internal sealed class ReflexFrameIdentity
{
    internal readonly struct Token
    {
        internal readonly ulong Id;
        internal readonly long Epoch;
        internal Token(ulong id, long epoch) { Id = id; Epoch = epoch; }
    }

    sealed class Entry { internal ulong Id; }
    readonly object gate = new object();
    ConditionalWeakTable<object, Entry> frames = new ConditionalWeakTable<object, Entry>();
    ulong next;
    long epoch;

    internal Token Begin()
    {
        lock (gate)
        {
            if (next == ulong.MaxValue) throw new InvalidOperationException("Reflex simulation frame IDs exhausted");
            return new Token(++next, epoch);
        }
    }

    // Called immediately before the game commits CurrentUpdateFrame to its render queue.
    // A re-used object receives the new ID before it can become visible to the consumer.
    internal bool Publish(object frame, Token token)
    {
        if (frame == null || token.Id == 0) return false;
        lock (gate)
        {
            if (token.Epoch != epoch) return false;
            frames.GetValue(frame, _ => new Entry()).Id = token.Id;
            return true;
        }
    }

    internal bool TryRead(object frame, out ulong id)
    {
        id = 0;
        if (frame == null) return false;
        lock (gate)
        {
            if (!frames.TryGetValue(frame, out var entry)) return false;
            id = entry.Id;
            return true;
        }
    }

    internal void Forget(object frame)
    {
        if (frame == null) return;
        lock (gate) frames.Remove(frame);
    }

    internal void Reset()
    {
        lock (gate)
        {
            // IDs remain monotonic across resets. In-flight publishers from the old
            // session cannot repopulate the replacement table.
            epoch++;
            frames = new ConditionalWeakTable<object, Entry>();
        }
    }
}
