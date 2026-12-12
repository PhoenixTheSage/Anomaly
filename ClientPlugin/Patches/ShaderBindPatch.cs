using System.Reflection;
using ClientPlugin.ShaderFramework;
using ClientPlugin.Shaders;
using HarmonyLib;
using VRage.Library.Collections;
using VRage.Render11.LightingStage;
using VRage.Render11.RenderContext;
using VRage.Render11.Scene.Components;
using VRageRender;

namespace ClientPlugin.Patches;

[HarmonyPatch]
static class LightingPreparePointLightsPatch
{
    static bool Prepare() => TargetMethod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyLightsRendering), "PreparePointLights");

    static void Postfix(MyList<MyLightComponent> visibleLights)
    {
        PointLightCatalog.PublishFromKeen();
        PointShadowPass.CaptureLights(visibleLights);
    }
}

[HarmonyPatch]
static class LightingRenderCatalogPatch
{
    static bool Prepare() => TargetMethod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyLightsRendering), "Render");

    static void Postfix()
    {
        if (!MyRender11.DebugOverrides.PointLights)
            PointLightCatalog.Clear();
    }
}

[HarmonyPatch]
static class LightingPointBindPatch
{
    static bool Prepare() => TargetMethod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyLightsRendering), "RenderPointlightsTiled");

    static void Prefix(MyRenderContext rc) => Dx11ShaderBindRegistry.Bind(rc, ShaderStages.LightingPoint);

    static void Postfix(MyRenderContext rc) => Dx11ShaderBindRegistry.Unbind(rc, ShaderStages.LightingPoint);
}

[HarmonyPatch]
static class LightingSpotBindPatch
{
    static bool Prepare() => TargetMethod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyLightsRendering), "RenderSpotlights");

    static void Prefix(MyRenderContext rc) => Dx11ShaderBindRegistry.Bind(rc, ShaderStages.LightingSpot);

    static void Postfix(MyRenderContext rc) => Dx11ShaderBindRegistry.Unbind(rc, ShaderStages.LightingSpot);
}

[HarmonyPatch]
static class LightingDirBindPatch
{
    static bool Prepare() => TargetMethod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyLightsRendering), "RenderDirectionalEnvironmentLight");

    static void Prefix(MyRenderContext rc) => Dx11ShaderBindRegistry.Bind(rc, ShaderStages.LightingDir);

    static void Postfix(MyRenderContext rc) => Dx11ShaderBindRegistry.Unbind(rc, ShaderStages.LightingDir);
}

[HarmonyPatch]
static class TonemapBindPatch
{
    static bool Prepare() => TargetMethod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyToneMapping), "Run");

    static void Prefix() => Dx11ShaderBindRegistry.Bind(MyRender11.RC, ShaderStages.PostTonemap);

    static void Postfix() => Dx11ShaderBindRegistry.Unbind(MyRender11.RC, ShaderStages.PostTonemap);
}

[HarmonyPatch]
static class HbaoBindPatch
{
    static bool Prepare() => TargetMethod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyHBAO), "Run");

    static void Prefix(MyRenderContext rc) => Dx11ShaderBindRegistry.Bind(rc, ShaderStages.PostHbao);

    static void Postfix(MyRenderContext rc) => Dx11ShaderBindRegistry.Unbind(rc, ShaderStages.PostHbao);
}

[HarmonyPatch]
static class OitResolveBindPatch
{
    static bool Prepare() => TargetMethod() != null;

    static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(MyTransparentRendering), "ResolveOIT");

    static void Prefix(MyRenderContext rc) => Dx11ShaderBindRegistry.Bind(rc, ShaderStages.Transparent);

    static void Postfix(MyRenderContext rc) => Dx11ShaderBindRegistry.Unbind(rc, ShaderStages.Transparent);
}
