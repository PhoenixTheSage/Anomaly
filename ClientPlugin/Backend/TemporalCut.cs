using System;
using VRageMath;

namespace ClientPlugin.Shaders;

/// <summary>
/// The one camera-cut rule for temporal history on both renderers. A frame whose camera jumped farther than
/// <see cref="DistanceMetres"/>, turned past <see cref="MinForwardDot"/> (about 35 degrees), changed vertical FOV by
/// more than <see cref="MaxFovDeltaRadians"/>, or changed render size has no valid history.
/// DX11 applies it in <c>CameraVelocityPass</c> (catalog velocity <c>HistoryValid</c>); SE-Vulkan applies the same
/// values natively to the guest frame's <c>history_valid</c>, which DLSS/FSR <c>Reset</c> and guest temporal
/// consumers read. Upscaler plugins should read these values instead of keeping private thresholds.
/// </summary>
public static class TemporalCut
{
    /// <summary>Contract version; bump when a threshold or input changes.</summary>
    public const int Version = 1;
    public const double DistanceMetres = 40.0;
    public const float MinForwardDot = 0.82f;
    public const float MaxFovDeltaRadians = 0.04f;

    /// <summary>True when the step from the previous camera to the current one ends temporal history.</summary>
    public static bool IsCut(Vector3D previousPosition, Vector3D position, Vector3 previousForward, Vector3 forward,
        float previousFovV, float fovV, bool resized)
    {
        if (resized)
            return true;
        if (!(Vector3D.DistanceSquared(position, previousPosition) <= DistanceMetres * DistanceMetres))
            return true;
        if (Vector3.Dot(previousForward, forward) < MinForwardDot)
            return true;
        return previousFovV > 0f && fovV > 0f && Math.Abs(fovV - previousFovV) > MaxFovDeltaRadians;
    }
}
