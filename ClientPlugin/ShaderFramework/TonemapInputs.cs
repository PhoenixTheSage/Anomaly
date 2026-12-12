using System;
using System.Diagnostics;
using ClientPlugin.Buffers;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using VRage.Render11.Common;
using VRage.Render11.Resources;
using VRage.Render11.Resources.Textures;
using VRage.Utils;
using VRageRender;

namespace ClientPlugin.Shaders;

/// <summary>
/// Well-known type. Resolve by name:
/// <c>ClientPlugin.Shaders.Dx11TonemapInputs</c>. Anomaly captures Keen
/// <c>MyToneMapping.Run</c> SRVs (avg luminance, bloom, dirt) even when a
/// later prefix skips the original, so AfterUpscale Display programs can
/// sample them. Packs do not patch <c>Run</c>.
/// </summary>
public static class Dx11TonemapInputs
{
    public const string AvgLuminance = "avgLuminance";
    public const string Bloom = "bloom";
    public const string Dirt = "dirt";

    static readonly object Gate = new();
    static bool enableTonemapping = true;
    static bool needsAlphaLuminance;
    static bool captured;
    static string lastDirtError;

    /// <summary>Keen <c>enableTonemapping</c> for this frame (true when post is on).</summary>
    public static bool EnableTonemapping
    {
        get { lock (Gate) return enableTonemapping; }
    }

    /// <summary>Keen <c>needsAlphaLuminance</c> — FXAA reads dest.a as luma.</summary>
    public static bool NeedsAlphaLuminance
    {
        get { lock (Gate) return needsAlphaLuminance; }
    }

    /// <summary>True after this frame's <c>MyToneMapping.Run</c> prefix captured SRVs.</summary>
    public static bool Captured
    {
        get { lock (Gate) return captured; }
    }

    /// <summary>MyRender11.Postprocess grading values, in the portable Dx11TonemapInputs.Grading order.</summary>
    public static float[] Grading
    {
        get
        {
            ref var pp = ref MyRender11.Postprocess;
            var d = pp.Data;
            return new[] { d.BloomMult, d.BloomDirtRatio, d.GrainStrength, d.GrainAmount, d.GrainSize, d.Contrast,
                d.Brightness, d.Saturation, d.BrightnessFactorR, d.BrightnessFactorG, d.BrightnessFactorB, d.Vibrance,
                d.SepiaStrength, d.LightColor.X, d.LightColor.Y, d.LightColor.Z, d.DarkColor.X, d.DarkColor.Y, d.DarkColor.Z };
        }
    }

    // Auto-exposure diagnostic: Keen's 1x1 avgLuminance texel (x desired, y adapted log2 stops, as EyeAdaptation
    // writes it) is copied into a staging ring while Exposure is being read, and mapped a ring length later so the
    // map does not wait on the GPU. Reading Exposure keeps the copies armed for a few seconds.
    const int ExposureRing = 4;
    static readonly Texture2D[] exposureStaging = new Texture2D[ExposureRing];
    static readonly bool[] exposurePending = new bool[ExposureRing];
    static int exposureSlot;
    static long exposureArmedUntil;
    static float[] exposure;
    static string lastExposureError;

    /// <summary>Diagnostics: [desired, adapted] Keen auto-exposure in log2 stops from a few frames ago; null until read back.</summary>
    public static float[] Exposure
    {
        get
        {
            lock (Gate)
            {
                exposureArmedUntil = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 3;
                return exposure;
            }
        }
    }

    /// <summary>MyCommon.FrameTime in seconds; the portable RenderClock forwards here on DX11.</summary>
    public static double FrameSeconds => MyCommon.FrameTime.Seconds;

    internal static void BeginFrame()
    {
        lock (Gate)
        {
            enableTonemapping = true;
            needsAlphaLuminance = false;
            captured = false;
        }

        Dx11BufferCatalog.Set(AvgLuminance, null);
        Dx11BufferCatalog.Set(Bloom, null);
        Dx11BufferCatalog.Set(Dirt, null);
    }

    internal static void Capture(object avgLum, object bloom, bool enableTonemap, string dirtTexture,
        bool needsAlpha)
    {
        lock (Gate)
        {
            enableTonemapping = enableTonemap;
            needsAlphaLuminance = needsAlpha;
            captured = true;
        }

        Dx11BufferCatalog.SetKeen(AvgLuminance, avgLum);
        Dx11BufferCatalog.SetKeen(Bloom, bloom);
        Dx11BufferCatalog.SetKeen(Dirt, ResolveDirt(dirtTexture));
        ReadExposure(avgLum);
    }

    static void ReadExposure(object avgLum)
    {
        long armedUntil;
        lock (Gate) armedUntil = exposureArmedUntil;
        if (Stopwatch.GetTimestamp() > armedUntil)
            return;
        var rc = MyRender11.RC;
        if (!((avgLum as IResource)?.Resource is Texture2D source) || rc == null || !rc.IsInitialized)
            return;
        try
        {
            var context = rc.DeviceContext;
            int slot = exposureSlot;
            exposureSlot = (slot + 1) % ExposureRing;
            var staging = exposureStaging[slot];
            if (exposurePending[slot] && staging != null)
            {
                var box = context.MapSubresource(staging, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
                try
                {
                    var values = new float[2];
                    System.Runtime.InteropServices.Marshal.Copy(box.DataPointer, values, 0, 2);
                    lock (Gate) exposure = values;
                }
                finally
                {
                    context.UnmapSubresource(staging, 0);
                }
                exposurePending[slot] = false;
            }

            var desc = source.Description;
            if (desc.Format != Format.R32G32_Float)
                throw new InvalidOperationException("avgLuminance is " + desc.Format + ", expected R32G32_Float");
            if (staging == null)
            {
                desc.Width = desc.Height = 1; desc.MipLevels = 1; desc.ArraySize = 1;
                desc.Usage = ResourceUsage.Staging; desc.CpuAccessFlags = CpuAccessFlags.Read;
                desc.BindFlags = BindFlags.None; desc.OptionFlags = ResourceOptionFlags.None;
                desc.SampleDescription = new SampleDescription(1, 0);
                staging = exposureStaging[slot] = new Texture2D(MyRender11.DeviceInstance, desc);
            }
            context.CopySubresourceRegion(source, 0, new ResourceRegion(0, 0, 0, 1, 1, 1), staging, 0);
            exposurePending[slot] = true;
        }
        catch (Exception e)
        {
            if (lastExposureError == e.Message)
                return;
            lastExposureError = e.Message;
            MyLog.Default.WriteLine("Anomaly exposure readback: " + e.Message);
        }
    }

    static object ResolveDirt(string dirtTexture)
    {
        if (string.IsNullOrEmpty(dirtTexture))
            return null;
        try
        {
            return MyManagers.Textures.GetTempTexture(dirtTexture,
                new MyTextureStreamingManager.QueryArgs
                {
                    TextureType = MyFileTextureEnum.ALPHAMASK,
                    WaitUntilLoaded = true,
                    SkipQualityReduction = true
                });
        }
        catch (Exception e)
        {
            var message = e.Message;
            lock (Gate)
            {
                if (lastDirtError == message)
                    return null;
                lastDirtError = message;
            }

            MyLog.Default.WriteLine("Anomaly tonemap dirt: " + message);
            return null;
        }
    }
}
