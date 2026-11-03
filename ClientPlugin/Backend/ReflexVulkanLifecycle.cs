using System;

namespace ClientPlugin.Backend;

internal static class ReflexVulkanLifecycle
{
    sealed class Bridge : IReflexRendererBridge
    {
        public int LifecycleVersion => GuestBridgeClient.ReflexLifecycleVersion;
        public bool Ready => GuestBridgeClient.ReflexLifecycleReady;
        public object[] Snapshot() => GuestBridgeClient.ReflexBindingState();
        public bool SetLifecycle(Func<object, bool, ulong[]> begin, Action<bool, int> end, Func<int, bool> validate) =>
            GuestBridgeClient.SetReflexLifecycle(begin, end, validate);
        public int Configure(ulong epoch, int mode) => GuestBridgeClient.ReflexConfigure(epoch, mode);
        public int Sleep(ulong epoch) => GuestBridgeClient.ReflexSleep(epoch);
        public int Marker(ulong epoch, ulong id, uint marker) => GuestBridgeClient.ReflexMarker(epoch, id, marker);
        public void PrepareRetirement() { } // Native retirement drains its closed-frame work.
        public int Retire(ulong epoch) => GuestBridgeClient.ReflexRetire(epoch);
    }
    static readonly ReflexRendererController Controller = new ReflexRendererController(new Bridge());
    internal static void Update(bool active)
    {
        if (active)
        {
            ReflexService.AvailableProvider = () => Controller.Available;
            ReflexService.ConfiguredModeProvider = () => Controller.ConfiguredMode;
            ReflexService.AppliedModeProvider = () => Controller.AppliedMode;
            ReflexService.StatusProvider = () => Controller.Status;
        }
        Controller.Update(active);
    }
    internal static void Shutdown() => Controller.Shutdown();
}
