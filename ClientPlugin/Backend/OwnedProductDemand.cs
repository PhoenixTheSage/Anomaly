using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClientPlugin.Contracts;

namespace ClientPlugin.Backend;

internal static class OwnedProductDemand
{
    internal static readonly ConsumerDemandRegistry Consumers = new();
    internal static OwnedProducts Current { get; private set; } = OwnedProducts.Legacy;
    internal static string Status { get; private set; } = "awaiting frame";
    static int assemblyCount = -1;
    static long previousEpoch;
    static IReadOnlyList<string> previousHolds;
    internal static Func<OwnedProducts> HostDemand;
    internal static string Caller()
    {
        foreach (var frame in new System.Diagnostics.StackTrace(1, false).GetFrames() ?? Array.Empty<System.Diagnostics.StackFrame>())
        {
            var assembly = frame.GetMethod()?.DeclaringType?.Assembly;
            if (assembly == null || assembly == typeof(OwnedProductDemand).Assembly || assembly == typeof(object).Assembly ||
                assembly == typeof(MethodInfo).Assembly || assembly.GetName().Name.StartsWith("System.", StringComparison.Ordinal)) continue;
            return assembly.GetName().Name;
        }
        throw new InvalidOperationException("Unable to identify consumer plugin assembly.");
    }
    // Called on Update, never from recording. Unknown loaded plugins keep the historical products.
    internal static void DiscoverLegacy()
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        if (assemblyCount == assemblies.Length) return;
        assemblyCount = assemblies.Length;
        var legacy = new List<string>();
        foreach (var assembly in assemblies)
        {
            string name = assembly.GetName().Name;
            if (assembly == typeof(OwnedProductDemand).Assembly || name == "Anomaly.Dx11" ||
                assembly.GetType("ClientPlugin.Rendering.GuestBridge", false) != null) continue;
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException error) { types = error.Types; }
            catch { continue; }
            if (types.Any(t => t != null && !t.IsAbstract && t.GetInterfaces().Any(i => i.FullName == "VRage.Plugins.IPlugin")) && MayConsume(assembly)) legacy.Add(name);
        }
        Consumers.SetLegacyAssemblies(legacy);
    }
    static bool MayConsume(Assembly assembly)
    {
        // Reflection consumers have no AssemblyRef to Anomaly. Inspect their literal type
        // names as well. Unreadable/dynamic modules remain conservative. Unrelated plugins
        // (Zoom, intro removal, loader compatibility) must not enable rendering products.
        try
        {
            if (assembly.GetReferencedAssemblies().Any(a => a.Name.StartsWith("Anomaly", StringComparison.OrdinalIgnoreCase))) return true;
            if (assembly.IsDynamic || string.IsNullOrEmpty(assembly.Location)) return true;
            var bytes=System.IO.File.ReadAllBytes(assembly.Location);
            string metadata=System.Text.Encoding.UTF8.GetString(bytes), literals=System.Text.Encoding.Unicode.GetString(bytes);
            return metadata.IndexOf("Anomaly",StringComparison.OrdinalIgnoreCase)>=0 ||
                new[]{"ClientPlugin.Buffers.","ClientPlugin.Velocity.","ClientPlugin.Shaders.","ClientPlugin.Backend."}
                    .Any(marker=>literals.IndexOf(marker,StringComparison.Ordinal)>=0);
        }
        catch { return true; }
    }
    internal static uint ExternalMask() => (uint)Consumers.Capture(out _);
    internal static OwnedProducts Capture(IReadOnlyList<GuestProgram> programs, GuestStageBindings.FrameBindings bindings)
    {
        var mask = Consumers.Capture(out var holds);
        if(GuestBridgeClient.Call("ProductDemandVersion") is int version && version>=1 && GuestBridgeClient.Call("RequiredProducts") is uint required)
            mask |= (OwnedProducts)required;
        foreach (var p in programs)
        {
            if (p == null || p.Helper || p.Id.StartsWith("anomaly.owned.", StringComparison.Ordinal) || !p.Enabled || p.ConflictDisabled) continue;
            // The ordinary fullscreen ABI includes these inputs without RequestSrv.
            mask |= OwnedProducts.Velocity | OwnedProducts.LinearDepth | OwnedProducts.HistoryColor | OwnedProducts.ReactiveMask;
            if (p.Srvs != null) foreach (var srv in p.Srvs) mask |= ConsumerDemandRegistry.Product(srv.Name);
            if ((p.Policy & 4) != 0) mask |= OwnedProducts.ReactiveMask;
            if ((p.Policy & 2) != 0) mask |= OwnedProducts.Velocity;
        }
        if (bindings != null)
            foreach (var request in bindings.Requests)
                if (bindings.Owners.Any(o => StageBindingModel.Matches(request.Stage, o.Stage) && (o.Mask & (1u << request.Slot)) != 0))
                    mask |= ConsumerDemandRegistry.Product(request.CatalogName);
        if (HostDemand != null) mask |= HostDemand();
        if (GuestOccupancy.Requested || VolumeRegistryState.Requested && VolumeRegistryState.HasEnabledMedia)
            mask |= OwnedProducts.LinearDepth;
        if (VolumeRegistryState.Requested && VolumeRegistryState.HasEnabledMedia)
            mask |= OwnedProducts.Velocity | OwnedProducts.ReactiveMask;
        if (GuestOwned.ExplicitLitMipLevels > 0 || GuestOwned.DebugLitMips) mask |= OwnedProducts.LitMips;
        mask = ConsumerDemandRegistry.Expand(mask);
        const OwnedProducts temporal = OwnedProducts.Velocity | OwnedProducts.HistoryColor | OwnedProducts.HistoryDepth;
        long epoch=GuestBridgeClient.ResourceEpoch;
        if (previousEpoch != epoch || ((mask & ~Current) & temporal) != 0)
        {
            GuestFrame.Invalidate();
            GuestBridgeClient.InvalidateColorSnapshot();
        }
        previousEpoch=epoch;
        if (Current != mask || !ReferenceEquals(previousHolds, holds))
            Status = mask + (holds.Count == 0 ? "; no legacy holds" : "; legacy: " + string.Join(", ", holds));
        Current = mask;
        previousHolds = holds;
        return Current;
    }
    internal static bool Runs(GuestProgram p, OwnedProducts mask)
    {
        OwnedProducts product;
        switch (p.Id)
        {
            case "anomaly.owned.CameraVelocity": product = OwnedProducts.Velocity; break;
            case "anomaly.owned.LinearDepth": product = OwnedProducts.LinearDepth; break;
            case "anomaly.owned.HiZ": product = OwnedProducts.HiZ; break;
            case "anomaly.owned.HistoryCopy": product = OwnedProducts.HistoryColor; break;
            case "anomaly.owned.ReactiveClear": product = OwnedProducts.ReactiveMask; break;
            case "anomaly.owned.LitMips": product = OwnedProducts.LitMips; break;
            default: return true;
        }
        return (mask & product) != 0;
    }
}
