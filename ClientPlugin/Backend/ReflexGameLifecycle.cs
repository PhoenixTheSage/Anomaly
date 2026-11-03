using System;
using System.Reflection;
using HarmonyLib;
using VRageRender;

namespace ClientPlugin.Backend;

/// <summary>Shared game-thread identity handoff for DX11 and Vulkan. Does not
/// initialize a graphics device or advertise NVIDIA Reflex capability.</summary>
internal static class ReflexGameLifecycle
{
    const string Owner = "Anomaly.Reflex.GameLifecycle";
    static Harmony harmony;
    static bool failed;
    static MethodInfo update, input, commit, retire;
    [ThreadStatic] static ReflexFrameIdentity.Token simulation;
    [ThreadStatic] static bool inSimulation;
    [ThreadStatic] static bool published;
    [ThreadStatic] static bool inputStarted;
    static string Status { set => ReflexService.FrameIdentityStatus = value; }

    internal static void Ensure()
    {
        if (harmony != null || failed || !ReflexService.HasRequests || !RendererRoute.Decided) return;
        try
        {
            var game = typeof(Sandbox.MySandboxGame).BaseType;
            update = AccessTools.DeclaredMethod(game, "UpdateInternal", Type.EmptyTypes);
            input = AccessTools.DeclaredMethod(typeof(Sandbox.Graphics.GUI.MyGuiSandbox), "Update", new[] { typeof(int) });
            commit = AccessTools.DeclaredMethod(typeof(MySharedData), "AfterUpdate",
                new[] { typeof(VRage.Library.Utils.MyTimeSpan?), typeof(bool) });
            retire = AccessTools.DeclaredMethod(typeof(MySharedData), "ReturnPreFrame", new[] { typeof(MyUpdateFrame) });
            if (update == null || input == null || commit == null || retire == null) throw new MissingMethodException("Reflex game lifecycle hooks do not match this game build");
            var candidate = new Harmony(Owner);
            try
            {
                candidate.Patch(update, prefix: Hook(nameof(BeforeSimulation)), finalizer: Hook(nameof(AfterSimulation)));
                candidate.Patch(input, prefix: Hook(nameof(BeforeInput)));
                candidate.Patch(commit, prefix: Hook(nameof(BeforeCommit)));
                candidate.Patch(retire, prefix: Hook(nameof(BeforeRetire)));
                harmony = candidate;
            }
            catch
            {
                candidate.Unpatch(update, HarmonyPatchType.All, Owner);
                candidate.Unpatch(input, HarmonyPatchType.All, Owner);
                candidate.Unpatch(commit, HarmonyPatchType.All, Owner);
                candidate.Unpatch(retire, HarmonyPatchType.All, Owner);
                throw;
            }
            Status = "simulation provenance hooks installed; post-TickSync pre-input admission installed";
            ReflexQueueHooks.Ensure();
        }
        catch (Exception e) { failed = true; Status = "frame identity hooks unavailable: " + e.GetBaseException().Message; }
    }

    static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(ReflexGameLifecycle), name);

    static void BeforeSimulation()
    {
        inSimulation = false;
        published = false;
        inputStarted = false;
        bool tracking = ReflexService.HasRequests && RendererRoute.Decided && !Sandbox.Engine.Platform.Game.IsDedicated;
        if (!tracking) return;
        simulation = ReflexService.Frames.Begin();
        inSimulation = true;
        // Provenance starts here, but native admission waits for BeforeInput.
        // Stock SyncRendering draws the previous update inside Update before
        // MyGuiSandbox.Update samples hardware input through MyDX9Gui.Update.
    }

    static void BeforeInput()
    {
        // Gui updates outside an ordinary UpdateInternal (loading/progress) do
        // not own input-bearing application frames. Never claim for those calls.
        if (!inSimulation) return;
        if (inputStarted) { ReflexQueueHooks.Suspend("multiple GUI/input updates in one simulation scope"); return; }
        inputStarted = true;
        ReflexQueueHooks.BeginSimulationScope(ReflexService.HasRequests && RendererRoute.Decided &&
            !Sandbox.Engine.Platform.Game.IsDedicated);
    }

    static void BeforeCommit(MySharedData __instance, VRage.Library.Utils.MyTimeSpan? updateTimestamp)
    {
        var frame = __instance.CurrentUpdateFrame;
        // Loading/progress screens can publish multiple null-timestamp frames
        // inside a single UpdateInternal. They are not ordinary input frames.
        if (!updateTimestamp.HasValue) { inSimulation = false; ReflexService.Frames.Forget(frame); return; }
        if (inSimulation && !published)
        {
            ReflexService.Frames.Publish(frame, simulation);
            published = true;
        }
        else ReflexService.Frames.Forget(frame); // Includes reused pooled objects on untracked ticks.
    }

    static void BeforeRetire(MyUpdateFrame frame)
    {
        ReflexService.Frames.Forget(frame);
    }

    static void AfterSimulation()
    {
        ReflexQueueHooks.EndSimulationScope();
        inSimulation = false; published = false; inputStarted = false; simulation = default;
    }

    internal static void Shutdown()
    {
        ReflexQueueHooks.Shutdown();
        if (harmony != null)
        {
            harmony.Unpatch(update, HarmonyPatchType.All, Owner);
            harmony.Unpatch(input, HarmonyPatchType.All, Owner);
            harmony.Unpatch(commit, HarmonyPatchType.All, Owner);
            harmony.Unpatch(retire, HarmonyPatchType.All, Owner);
            harmony = null;
        }
        ReflexService.Frames.Reset();
        ReflexService.Admission.Reset(false, "Anomaly host stopped");
        inSimulation = false;
        inputStarted = false;
        simulation = default;
        failed = false;
        Status = "frame identity hooks not installed";
    }
}
