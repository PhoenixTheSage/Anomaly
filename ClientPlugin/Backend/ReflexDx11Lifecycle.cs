using System;

namespace ClientPlugin.Backend;

internal static class ReflexDx11Lifecycle
{
    const string TypeName = "ClientPlugin.ShaderFramework.Reflex.ReflexDx11Bridge";
    static object Call(string method, params object[] arguments) => Dx11Call.Try(TypeName, method, arguments, out var result) ? result : null;
    sealed class Bridge : IReflexRendererBridge
    {
        public int LifecycleVersion => Call("LifecycleVersion") is int value ? value : 0;
        public bool Ready => Call("Ready") is true;
        public object[] Snapshot() => Call("Snapshot") as object[];
        public bool SetLifecycle(Func<object, bool, ulong[]> begin, Action<bool, int> end, Func<int, bool> validate) =>
            Call("SetLifecycle", begin, end, validate) is true;
        public int Configure(ulong epoch, int mode) => Call("Configure", epoch, mode) is int result ? result : -7;
        public int Sleep(ulong epoch) => Call("Sleep", epoch) is int result ? result : -7;
        public int Marker(ulong epoch, ulong id, uint marker) => Call("Marker", epoch, id, marker) is int result ? result : -7;
        public void PrepareRetirement() => Call("PrepareRetirement");
        public int Retire(ulong epoch) => Call("Retire", epoch) is int result ? result : -7;
    }
    static readonly ReflexRendererController Controller = new ReflexRendererController(new Bridge(), "DX11", 1);
    internal static void Update(bool active)
    {
        if (active)
        {
            ReflexService.AvailableProvider = () => Controller.Available;
            ReflexService.ConfiguredModeProvider = () => Controller.ConfiguredMode;
            ReflexService.AppliedModeProvider = () => Controller.AppliedMode;
            ReflexService.StatusProvider = () => Controller.Status + "; " + (Call("Status") as string ?? "DX11 device boundary pending");
            if (ReflexService.HasRequests) Call("Install");
        }
        Controller.Update(active);
    }
    internal static void Shutdown() => Controller.Shutdown();
}
