using System;
using System.Diagnostics;
using System.Globalization;
using ClientPlugin.Shaders;
using Sandbox.Game.World;
using VRage.Utils;

namespace ClientPlugin.Backend;

/// <summary>
/// ANOMALY_EXPOSURE_LOG=1 writes Keen's auto-exposure to the game log once a second, on DX11 and Vulkan alike,
/// with the renderer and camera position so the two can be compared on the same scene.
/// </summary>
static class ExposureLog
{
    static readonly bool Enabled = Environment.GetEnvironmentVariable("ANOMALY_EXPOSURE_LOG") == "1";
    static long nextAt;
    static string lastError;

    public static void Update()
    {
        if (!Enabled)
            return;
        long now = Stopwatch.GetTimestamp();
        if (now < nextAt)
            return;
        nextAt = now + Stopwatch.Frequency;
        try
        {
            var values = RenderClock.Exposure;
            if (values == null || values.Length < 2)
                return;
            var camera = MySector.MainCamera?.Position;
            var c = CultureInfo.InvariantCulture;
            MyLog.Default.WriteLine(string.Format(c,
                "Anomaly exposure ({0}): desired {1:0.000} EV, adapted {2:0.000} EV, scale {3:0.0000}, camera {4}",
                RenderHost.IsDx11 ? "DX11" : "Vulkan", values[0], values[1], Math.Pow(2, values[1]),
                camera.HasValue ? string.Format(c, "{0:0.0} {1:0.0} {2:0.0}", camera.Value.X, camera.Value.Y, camera.Value.Z) : "none"));
        }
        catch (Exception e)
        {
            var message = e.GetBaseException().Message;
            if (message == lastError)
                return;
            lastError = message;
            MyLog.Default.WriteLine("Anomaly exposure log: " + message);
        }
    }
}
