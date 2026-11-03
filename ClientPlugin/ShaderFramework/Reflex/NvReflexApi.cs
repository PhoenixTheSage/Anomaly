using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ClientPlugin.ShaderFramework.Reflex;

/// <summary>Driver-provided DX11 Reflex entry points. Device pointers are borrowed
/// for synchronous calls; the renderer must protect the owning COM lifetime.
/// Release the associated D3D objects before disposing this driver's NVAPI lease.
/// ABI: NVIDIA/nvapi 70d337db9186e968eab622f7e786de7e437faf3d.
/// See Docs/ThirdParty/NVAPI-LICENSE.txt. No NVIDIA DLL is redistributed.</summary>
internal sealed class NvReflexApi : IDisposable
{
    [StructLayout(LayoutKind.Explicit, Size = 44)]
    internal struct SleepMode
    {
        [FieldOffset(0)] internal uint Version;
        [FieldOffset(4)] internal byte LowLatency;
        [FieldOffset(5)] internal byte Boost;
        [FieldOffset(8)] internal uint MinimumIntervalUs;
        [FieldOffset(12)] internal byte UseMarkers;
        [FieldOffset(13)] internal byte UseMinQueueTime;
        internal static SleepMode Create(int mode) => new SleepMode
        {
            Version = 44 | (1u << 16), LowLatency = (byte)(mode == 0 ? 0 : 1),
            Boost = (byte)(mode == 2 ? 1 : 0), UseMarkers = 1
        };
    }

    [StructLayout(LayoutKind.Explicit, Size = 136)]
    internal struct SleepStatus
    {
        [FieldOffset(0)] internal uint Version;
        [FieldOffset(4)] internal byte LowLatency;
        [FieldOffset(5)] internal byte FullscreenVrr;
        [FieldOffset(6)] internal byte ControlPanelVsync;
        [FieldOffset(8)] internal uint SleepIntervalUs;
        [FieldOffset(12)] internal byte UsesGameSleep;
        [FieldOffset(13)] internal byte FullscreenIFlip;
        [FieldOffset(14)] internal byte FrameGenerationMultiplier;
        [FieldOffset(15)] internal byte DynamicFrameGeneration;
        [FieldOffset(16)] internal uint DynamicFrameTimeTargetUs;
    }

    [StructLayout(LayoutKind.Explicit, Size = 88)]
    internal struct LatencyMarker
    {
        [FieldOffset(0)] internal uint Version;
        [FieldOffset(8)] internal ulong FrameId;
        [FieldOffset(16)] internal uint Marker;
        internal static LatencyMarker Create(ulong frameId, uint marker) =>
            new LatencyMarker { Version = 88 | (1u << 16), FrameId = frameId, Marker = marker };
    }

    // R565 D3D11 asynchronous/OOB markers. PresentFrameId is deliberately zero
    // until a caller supplies a verified physical-present correlation contract.
    [StructLayout(LayoutKind.Explicit, Size = 88)]
    internal struct AsyncFrameMarker
    {
        [FieldOffset(0)] internal uint Version;
        [FieldOffset(8)] internal ulong FrameId;
        [FieldOffset(16)] internal uint Marker;
        [FieldOffset(24)] internal ulong PresentFrameId;
        [FieldOffset(32)] internal byte VendorInternal;
        internal static AsyncFrameMarker Create(ulong frameId, uint marker) =>
            new AsyncFrameMarker { Version = 88 | (1u << 16), FrameId = frameId, Marker = marker };
    }

    // Pinned NVAPI V1 layout: 4-byte version + 4-byte alignment, 64 reports
    // of 240 bytes, then 32 reserved bytes. Every reserved byte starts zero.
    internal const int LatencyResultBytes = 15400, LatencyReportOffset = 8, LatencyReportCount = 64;
    [StructLayout(LayoutKind.Explicit, Size = 240)]
    internal struct LatencyFrame
    {
        [FieldOffset(0)] internal ulong FrameId;
        [FieldOffset(8)] internal ulong InputSample;
        [FieldOffset(16)] internal ulong SimulationStart;
        [FieldOffset(24)] internal ulong SimulationEnd;
        [FieldOffset(32)] internal ulong RenderStart;
        [FieldOffset(40)] internal ulong RenderEnd;
        [FieldOffset(48)] internal ulong PresentStart;
        [FieldOffset(56)] internal ulong PresentEnd;
        [FieldOffset(64)] internal ulong DriverStart;
        [FieldOffset(72)] internal ulong DriverEnd;
        [FieldOffset(80)] internal ulong OsQueueStart;
        [FieldOffset(88)] internal ulong OsQueueEnd;
        [FieldOffset(96)] internal ulong GpuStart;
        [FieldOffset(104)] internal ulong GpuEnd;
        [FieldOffset(112)] internal uint GpuActiveUs;
        [FieldOffset(116)] internal uint GpuFrameUs;
        [FieldOffset(120)] internal ulong CameraConstructed;
        [FieldOffset(128)] internal uint CrossAdapterCopyUs;
        [FieldOffset(132)] internal uint AiFrameUs;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int LatencyFn(IntPtr device, IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int GlobalFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int SetModeFn(IntPtr device, ref SleepMode mode);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int GetStatusFn(IntPtr device, ref SleepStatus status);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int SleepFn(IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int MarkerFn(IntPtr device, ref LatencyMarker marker);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int AsyncMarkerFn(IntPtr device, ref AsyncFrameMarker marker);

    [DllImport("nvapi64.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "nvapi_QueryInterface")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr QueryInterface(uint id);

    readonly ReaderWriterLockSlim lifetime = new ReaderWriterLockSlim();
    readonly GlobalFn unload;
    readonly SetModeFn setMode;
    readonly GetStatusFn getStatus;
    readonly SleepFn sleep;
    readonly MarkerFn mark;
    readonly AsyncMarkerFn asyncMark;
    readonly LatencyFn latency;
    bool disposed;

    internal bool HasLatencyEntryPoint => latency != null;
    internal bool HasAsyncMarkerEntryPoint => asyncMark != null;

    internal NvReflexApi(GlobalFn unload, SetModeFn setMode, GetStatusFn getStatus, SleepFn sleep, MarkerFn mark,
        AsyncMarkerFn asyncMark = null, LatencyFn latency = null)
    {
        this.unload = unload; this.setMode = setMode; this.getStatus = getStatus;
        this.sleep = sleep; this.mark = mark;
        this.asyncMark = asyncMark;this.latency = latency;
    }

    internal static bool TryLoad(out NvReflexApi api, out string error)
    {
        api = null;
        error = null;
        if (Environment.OSVersion.Platform != PlatformID.Win32NT || IntPtr.Size != 8)
        { error = "NVAPI Reflex requires 64-bit Windows"; return false; }
        try
        {
            var initialize = Resolve<GlobalFn>(0x0150e828);
            var unload = Resolve<GlobalFn>(0xd22bdd7e);
            var set = Resolve<SetModeFn>(0xac1ca9e0);
            var get = Resolve<GetStatusFn>(0xaef96ca1);
            var sleep = Resolve<SleepFn>(0x852cd1d2);
            var marker = Resolve<MarkerFn>(0xd9984c05);
            // Older drivers can still expose the ordinary Reflex API. Capability
            // is explicit so a renderer requiring OOB attribution can fail closed.
            var asyncPointer = QueryInterface(0x59c2c510);
            var asyncMarker = asyncPointer == IntPtr.Zero ? null :
                Marshal.GetDelegateForFunctionPointer<AsyncMarkerFn>(asyncPointer);
            var latencyPointer = QueryInterface(0x1a587f9c);
            var latency = latencyPointer == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<LatencyFn>(latencyPointer);
            int result = initialize();
            if (result != 0) { error = "NvAPI_Initialize returned " + result; return false; }
            try { api = new NvReflexApi(unload, set, get, sleep, marker, asyncMarker, latency); }
            catch { unload(); throw; }
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException ||
                                  e is BadImageFormatException || e is NotSupportedException)
        { error = e.GetBaseException().Message; return false; }
    }

    static T Resolve<T>(uint id) where T : Delegate
    {
        var pointer = QueryInterface(id);
        if (pointer == IntPtr.Zero) throw new NotSupportedException("NVAPI entry point unavailable: 0x" + id.ToString("X8"));
        return Marshal.GetDelegateForFunctionPointer<T>(pointer);
    }

    // Read locks allow the simulation Sleep call and render-thread markers to
    // progress concurrently. Unload waits for every active native call to exit.
    int Invoke(IntPtr device, Func<int> call)
    {
        if (device == IntPtr.Zero) throw new ArgumentException("A live D3D11 device is required", nameof(device));
        lifetime.EnterReadLock();
        try
        {
            if (disposed) throw new ObjectDisposedException(nameof(NvReflexApi));
            return call();
        }
        finally { lifetime.ExitReadLock(); }
    }

    internal int SetMode(IntPtr device, int mode)
    {
        if (mode < 0 || mode > 2) throw new ArgumentOutOfRangeException(nameof(mode));
        var parameters = SleepMode.Create(mode);
        return Invoke(device, () => setMode(device, ref parameters));
    }

    internal int GetStatus(IntPtr device, out SleepStatus status)
    {
        var parameters = new SleepStatus { Version = 136 | (1u << 16) };
        int result = Invoke(device, () => getStatus(device, ref parameters));
        status = parameters;
        return result;
    }

    internal int GetLatency(IntPtr device, out LatencyFrame[] reports)
    {
        reports = Array.Empty<LatencyFrame>();
        if (latency == null) throw new NotSupportedException("NVAPI latency reports are unavailable");
        IntPtr packet = Marshal.AllocHGlobal(LatencyResultBytes);
        try
        {
            Marshal.Copy(new byte[LatencyResultBytes], 0, packet, LatencyResultBytes);
            Marshal.WriteInt32(packet, LatencyResultBytes | (1 << 16));
            int result = Invoke(device, () => latency(device, packet));
            if (result != 0) return result;
            reports = new LatencyFrame[LatencyReportCount];
            for (int i = 0; i < reports.Length; i++)
                reports[i] = Marshal.PtrToStructure<LatencyFrame>(IntPtr.Add(packet, LatencyReportOffset + i * Marshal.SizeOf<LatencyFrame>()));
            return result;
        }
        finally { Marshal.FreeHGlobal(packet); }
    }

    internal int Sleep(IntPtr device) => Invoke(device, () => sleep(device));

    internal int Mark(IntPtr device, ulong frameId, uint marker)
    {
        if (frameId == 0) throw new ArgumentOutOfRangeException(nameof(frameId));
        if (marker > 12) throw new ArgumentOutOfRangeException(nameof(marker));
        var parameters = LatencyMarker.Create(frameId, marker);
        return Invoke(device, () => mark(device, ref parameters));
    }

    internal int MarkAsync(IntPtr device, ulong parentFrameId, uint marker)
    {
        if (parentFrameId == 0) throw new ArgumentOutOfRangeException(nameof(parentFrameId));
        // PRESENT_START/END and OUT_OF_BAND render/present start/end. The NVAPI
        // OOB ordinals differ from VK_NV_low_latency2 (9..12 versus 8..11).
        if (marker != 4 && marker != 5 && (marker < 9 || marker > 12))
            throw new ArgumentOutOfRangeException(nameof(marker));
        var parameters = AsyncFrameMarker.Create(parentFrameId, marker);
        return Invoke(device, () => asyncMark != null ? asyncMark(device, ref parameters) :
            throw new NotSupportedException("D3D11 asynchronous Reflex markers require an R565-capable driver"));
    }

    public void Dispose()
    {
        lifetime.EnterWriteLock();
        try
        {
            if (disposed) return;
            disposed = true;
            unload();
        }
        finally { lifetime.ExitWriteLock(); }
    }
}
