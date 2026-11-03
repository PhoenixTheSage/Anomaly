namespace ClientPlugin.Backend;

internal static class ReflexBindingReport
{
    internal static string Describe(object[] data)
    {
        if (data == null) return "Vulkan Reflex binding diagnostics unavailable (native library or guest bridge needs update)";
        if (data.Length != 9 || !(data[0] is int api) || api != 1 ||
            !(data[1] is bool enabled) || !(data[2] is uint revision) || !(data[3] is bool bound) ||
            !(data[4] is int mode) || mode < -1 || mode > 2 || !(data[5] is int result) ||
            !(data[6] is ulong epoch) || !(data[7] is ulong sleeps) || !(data[8] is ulong markers))
            return "Vulkan Reflex binding diagnostic schema unsupported";
        if (!enabled) return "Vulkan Reflex extension unavailable or dependencies missing; advertised revision " + revision;
        if (!bound) return "Vulkan Reflex extensions enabled; waiting for a latency-enabled swapchain and entry points";
        string accepted = mode < 0 ? "none" : mode == 0 ? "Off" : mode == 1 ? "On" : "On with Boost";
        return "Vulkan Reflex binding ready; revision " + revision + ", epoch " + epoch +
            ", accepted mode " + accepted + ", last result " + result +
            ", sleep calls " + sleeps + ", marker calls " + markers +
            "; applied-mode evidence pending";
    }
}
