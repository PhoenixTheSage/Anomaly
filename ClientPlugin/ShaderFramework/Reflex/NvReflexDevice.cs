using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ClientPlugin.ShaderFramework.Reflex;

/// <summary>One owned reference to a live renderer device. Attach/Dispose belong
/// to the render thread; synchronous input and marker calls borrow its read lease.
/// The NVAPI initialization reference is deliberately process-lived: other plugins
/// may retain D3D objects after Keen's DisposeDevice has returned.</summary>
internal sealed class NvReflexDevice : IDisposable
{
    internal const int StaleEpoch = -1000001004;
    static readonly object DriverGate = new object();
    static NvReflexApi processApi;
    static long nextEpoch;
    readonly NvReflexApi api;
    readonly Action<IntPtr> release;
    readonly ReaderWriterLockSlim lifetime = new ReaderWriterLockSlim();
    IntPtr device;
    ulong epoch;
    int mode = -1, lastResult, driverLowLatency = -1;
    long sleeps, markers;

    internal readonly struct State
    {
        internal readonly bool Bound, AsyncEntryPoint;
        internal readonly ulong Epoch, Sleeps, Markers;
        internal readonly int ConfiguredMode, Result, DriverLowLatency;
        internal State(bool bound, bool asyncEntryPoint, ulong epoch, int mode, int result, int driverLowLatency, long sleeps, long markers)
        { Bound = bound;AsyncEntryPoint = asyncEntryPoint;Epoch = epoch;ConfiguredMode = mode;Result = result;
          DriverLowLatency = driverLowLatency;Sleeps = checked((ulong)sleeps);Markers = checked((ulong)markers); }
    }
    static ulong NewEpoch()
    {
        long value = Interlocked.Increment(ref nextEpoch);
        if (value <= 0) throw new InvalidOperationException("DX11 Reflex device epochs exhausted");
        return (ulong)value;
    }
    internal NvReflexDevice(NvReflexApi api, IntPtr device, Action<IntPtr> addRef, Action<IntPtr> release)
    {
        if (api == null) throw new ArgumentNullException(nameof(api));
        if (device == IntPtr.Zero) throw new ArgumentException("A live renderer device is required", nameof(device));
        if (addRef == null) throw new ArgumentNullException(nameof(addRef));
        this.release = release ?? throw new ArgumentNullException(nameof(release));
        this.api = api;epoch = NewEpoch();
        addRef(device);this.device = device;
    }
    internal static bool TryAttach(IntPtr device, out NvReflexDevice binding, out string error)
    {
        binding = null;error = null;
        lock (DriverGate)
        {
            if (processApi == null && !NvReflexApi.TryLoad(out processApi, out error)) return false;
            binding = new NvReflexDevice(processApi, device, pointer => { Marshal.AddRef(pointer); }, pointer => { Marshal.Release(pointer); });
            return true;
        }
    }
    internal State Snapshot()
    {
        lifetime.EnterReadLock();
        try { return new State(device != IntPtr.Zero, api.HasAsyncMarkerEntryPoint, epoch, mode,
            Volatile.Read(ref lastResult), Volatile.Read(ref driverLowLatency), Interlocked.Read(ref sleeps), Interlocked.Read(ref markers)); }
        finally { lifetime.ExitReadLock(); }
    }
    bool Current(ulong expected) => device != IntPtr.Zero && expected != 0 && epoch == expected;
    int Result(int result) { Volatile.Write(ref lastResult, result);return result; }
    internal int Configure(ulong expected, int requested)
    {
        if (requested < 0 || requested > 2) throw new ArgumentOutOfRangeException(nameof(requested));
        lifetime.EnterWriteLock();
        try
        {
            if (!Current(expected)) return StaleEpoch;
            int result = api.SetMode(device, requested);
            if (result == 0) { mode = requested;driverLowLatency = -1; }
            return Result(result);
        }
        finally { lifetime.ExitWriteLock(); }
    }
    internal int Sleep(ulong expected)
    {
        lifetime.EnterReadLock();
        try
        {
            if (!Current(expected)) return StaleEpoch;
            int result = api.Sleep(device);if (result == 0) Interlocked.Increment(ref sleeps);
            return Result(result);
        }
        finally { lifetime.ExitReadLock(); }
    }
    internal int Mark(ulong expected, ulong parent, uint marker, bool asynchronous = false)
    {
        lifetime.EnterReadLock();
        try
        {
            if (!Current(expected)) return StaleEpoch;
            int result = asynchronous ? api.MarkAsync(device, parent, marker) : api.Mark(device, parent, marker);
            if (result == 0) Interlocked.Increment(ref markers);
            return Result(result);
        }
        finally { lifetime.ExitReadLock(); }
    }
    internal int ReadDriverStatus(ulong expected, out NvReflexApi.SleepStatus status)
    {
        status = default;
        lifetime.EnterReadLock();
        try
        {
            if (!Current(expected)) return StaleEpoch;
            int result = api.GetStatus(device, out status);
            Volatile.Write(ref driverLowLatency, result == 0 ? status.LowLatency : -1);
            return Result(result);
        }
        finally { lifetime.ExitReadLock(); }
    }
    internal int ReadLatency(ulong expected, out NvReflexApi.LatencyFrame[] reports)
    {
        reports = Array.Empty<NvReflexApi.LatencyFrame>();
        lifetime.EnterReadLock();
        try
        {
            if (!Current(expected)) return StaleEpoch;
            if (!api.HasLatencyEntryPoint) return Result(-3); // NVAPI_NO_IMPLEMENTATION
            return Result(api.GetLatency(device, out reports));
        }
        finally { lifetime.ExitReadLock(); }
    }
    internal int Retire(ulong expected)
    {
        lifetime.EnterWriteLock();
        try
        {
            if (!Current(expected)) return StaleEpoch;
            int result = api.SetMode(device, 0);
            if (result == 0)
            {
                epoch = NewEpoch();mode = -1;driverLowLatency = -1;
                Interlocked.Exchange(ref sleeps, 0);Interlocked.Exchange(ref markers, 0);
            }
            // Failure preserves ownership and epoch so Off can be retried.
            return Result(result);
        }
        finally { lifetime.ExitWriteLock(); }
    }
    public void Dispose()
    {
        lifetime.EnterWriteLock();
        try
        {
            if (device == IntPtr.Zero) return;
            IntPtr owned = device;
            try { if (mode > 0) Result(api.SetMode(owned, 0)); }
            finally
            {
                // Device destruction cannot be deferred indefinitely after a
                // driver failure. Invalidate every input lease before releasing
                // our AddRef; leave the process API reference initialized.
                device = IntPtr.Zero;epoch = NewEpoch();mode = -1;driverLowLatency = -1;
                release(owned);
            }
        }
        finally { lifetime.ExitWriteLock(); }
    }
}
