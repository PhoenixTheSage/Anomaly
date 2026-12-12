using System;
using ClientPlugin.Buffers;
using ClientPlugin.Contracts;
using ClientPlugin.Shaders;

namespace ClientPlugin.ShaderFramework;

internal static class Dx11ProductDemand
{
    internal static OwnedProducts Current {get;private set;} = OwnedProducts.Legacy;
    internal static bool Wants(OwnedProducts product) => (Current & product) != 0;
    internal static void BeginFrame()
    {
        // A companion without the new core preserves its historical behavior.
        var mask = Dx11BufferCatalog.CoreDemand == null ? OwnedProducts.Legacy : (OwnedProducts)Dx11BufferCatalog.CoreDemand();
        mask |= Dx11FullscreenPassRegistry.ProductDemand();
        mask |= Dx11ShaderBindRegistry.ProductDemand();
        if(Dx11OwnedPassRegistry.HasUpscaleConsumer)mask |= OwnedProducts.Velocity | OwnedProducts.ReactiveMask;
        if(PointShadowPass.NeedsOccupancyDepth || Dx11VolumetricMediumRegistry.Requested && Dx11VolumetricMediumRegistry.HasEnabledMedia)
            mask |= OwnedProducts.LinearDepth;
        if(Dx11VolumetricMediumRegistry.Requested && Dx11VolumetricMediumRegistry.HasEnabledMedia)
            mask |= OwnedProducts.Velocity | OwnedProducts.ReactiveMask;
        string debug=(Config.Current?.DebugBuffer ?? DebugBuffer.Off).ToString();
        mask |= debug.StartsWith("Velocity",StringComparison.Ordinal) || debug=="GBufferVelocityRaw" ? OwnedProducts.Velocity : ConsumerDemandRegistry.Product(debug);
        if((Config.Current?.VelocityProbe ?? VelocityProbe.Off)!=VelocityProbe.Off ||
            (Config.Current?.Target3Checkpoint ?? Target3Checkpoint.Live)!=Target3Checkpoint.Live)mask |= OwnedProducts.Velocity;
        mask=ConsumerDemandRegistry.Expand(mask);
        if(((mask & ~Current) & (OwnedProducts.Velocity | OwnedProducts.HistoryColor | OwnedProducts.HistoryDepth))!=0)
            Dx11FrameTemporal.InvalidateHistory();
        Current=mask;
    }
}
