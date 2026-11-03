using System;
using System.Collections.Generic;

namespace ClientPlugin.Backend;

/// <summary>Renderer-neutral desired state. This is not a capability or an applied-mode report.</summary>
public static class ReflexService
{
    public const int ApiVersion = 1;
    public const int Off = 0, On = 1, OnWithBoost = 2;
    static readonly object Gate = new object();
    static readonly Dictionary<string, int> Requests = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    internal static readonly ReflexFrameIdentity Frames = new ReflexFrameIdentity();
    internal static readonly ReflexFrameAdmission Admission = new ReflexFrameAdmission();
    public static string SchedulingStatus => ReflexQueueHooks.HookStatus + "; " + Admission.Status;
    public static string FrameIdentityStatus { get; internal set; } = "frame identity hooks not installed";
    public static string BackendBindingStatus { get; internal set; } = "";

    /// <summary>Returns the ID attached to this exact committed update object.
    /// Unknown/uncommitted objects have no identity. A consumer must copy the ID
    /// before returning a pooled frame to the game and carry it through async work.</summary>
    public static bool TryGetSimulationFrameId(object updateFrame, out ulong frameId) =>
        Frames.TryRead(updateFrame, out frameId);

    internal static bool HasRequests { get { lock (Gate) return Requests.Count != 0; } }

    public static void RequestFor(string owner, int mode)
    {
        if (string.IsNullOrWhiteSpace(owner)) throw new ArgumentException("A Reflex owner is required.", nameof(owner));
        if (mode < Off || mode > OnWithBoost) throw new ArgumentOutOfRangeException(nameof(mode));
        lock (Gate) Requests[owner.Trim()] = mode;
    }

    public static void ReleaseOwner(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner)) return;
        bool empty;
        lock (Gate) { Requests.Remove(owner.Trim()); empty = Requests.Count == 0; }
        // Never leave queue/billboard admission enabled after the final consumer
        // unloads. Native adapters separately observe RequestedMode=Off.
        if (empty && !HasRequests) ReflexQueueHooks.Suspend("last Reflex owner released");
    }

    public static int RequestedMode
    {
        get { lock (Gate) { int result = Off; foreach (int mode in Requests.Values) result = Math.Max(result, mode); return result; } }
    }

    internal static Func<bool> AvailableProvider;
    internal static Func<int> ConfiguredModeProvider;
    internal static Func<int> AppliedModeProvider;
    internal static Func<string> StatusProvider;
    public const int Unknown = -1;
    public static bool Available => AvailableProvider?.Invoke() ?? false;
    /// <summary>Last accepted native configuration, or Unknown. This is not driver acknowledgement.</summary>
    public static int ConfiguredMode => ConfiguredModeProvider?.Invoke() ?? Unknown;
    /// <summary>Effective mode remains Unknown while active until driver status is implemented.</summary>
    public static int AppliedMode => AppliedModeProvider?.Invoke() ?? Off;
    public static string Status => (StatusProvider?.Invoke() ?? "Reflex renderer lifecycle pending; request retained") +
        "; " + FrameIdentityStatus + "; " + SchedulingStatus +
        (string.IsNullOrEmpty(BackendBindingStatus) ? "" : "; " + BackendBindingStatus);
}
