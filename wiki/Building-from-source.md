# Building from source

## Requirements

- Windows with Space Engineers and [Pulsar](https://github.com/SpaceGT/Pulsar)
- .NET Framework 4.8.1 targeting pack
- .NET 10 SDK

## Build and deploy

Build `ClientPlugin`. The build deploys to Pulsar's `Legacy\Local` or `Interim\Local` folder. Close the game first if the DLL is in use.

Debug with Pulsar's `Legacy.exe` or `Interim.exe`, started with `-sources`.

GPU work uses Keen's SharpDX D3D11 from C#. This repo has no NGX native wrapper; SE-DLSS owns that.

## PluginHub

PluginHub compiles Anomaly from GitHub source: the `ClientPlugin` tree plus `Assets`.

- Before pinning a commit, confirm it builds in a Pulsar dev folder or with `-sources`.
- Pulsar's Roslyn publicizer does not expose virtual game methods. Harmony targets use string names, not `nameof`.

## How it fits together

What a build ships, in brief. Each item links to its detailed page.

- **Compile intercept.** Keen permutations compile with `ANOMALY=1` and Anomaly's include directory. See [[How-the-frame-works]].
- **Velocity.**
  - Camera velocity is an `RG16F` buffer at internal resolution, written after GBuffer. Actor history snapshots world matrices by ActorID.
  - The GBuffer path overlays `Geometry/Passes/GBuffer` + `GBufferWrite.hlsli` and binds a fourth `RG16F` target on GBuffer only (`ANOMALY_VELOCITY`). It packs previous worlds in Stage 2 instance order.
  - A composite pass keeps GBuffer motion on geometry and fills sky, particles and foliage from depth.
  - Velocity, `linearDepth` and `hiZ` freeze at `MyRenderScheduler.Done`, before atmosphere and transparent.
  - See [[Velocity-contract]].
- **Owned passes.**
  - `OwnedPassRegistry` owns AfterLighting, AfterAtmosphere, AfterTransparent, BeforeTonemap, AfterTonemap and AfterUpscale.
  - `ClaimUpscale` + `NotifyUpscaleComplete(rc, color)` publishes `upscaledColor`.
  - See [[Owned-passes]].
- **Fullscreen programs.**
  - `FullscreenPassRegistry` compiles pack `Fullscreen/<Slot>/*.hlsl` and `passes[]`. Anomaly owns the draw.
  - IsolatedAdd is the default, and Replace fails closed.
  - See [[Fullscreen-programs]].
- **Temporal.**
  - `FrameTemporal` reads SE-DLSS jitter and republishes an unjittered VP on the extras constant buffer.
  - `TemporalPolicy.Reactive` publishes `reactiveMask`. `TemporalPolicy.Display` marks an AfterUpscale display tenant, so the upscaler evaluates pre-tonemap HDR.
  - The atmosphere wrap binds extras at **t6**; Keen's `DensityLut` stays at t5.
- **Packs.**
  - Packs are named Pulsar assets (`AssetFolder` + `Shaders`) registered with `ShaderPackRegistry.Register`.
  - A pack can ship `Overlay/` (fails closed on conflict), stage-scoped `Inject/`, `defines`, extra MRTs, and named-stage binds.
  - After a pack applies, Anomaly compiles a sentinel for each live named stage and rolls back the pack if it breaks one.
  - Overlay rules: writing GBuffer needs `exclusive: ["GBuffer"]`, `Lighting/Light.hlsli` needs `exclusive: ["Lighting"]`, and the AtmosphereCommon wrap needs `exclusive: ["Atmosphere"]`.
  - See [[Your-first-pack]], [[Overlay-vs-inject]], [[Named-stages]], [[GBuffer-attachments]] and [[Pass-begin-binds]].
- **Buffers.** `BufferCatalog.Active` / `Publish` / `RegisterLifetime` cover velocity, linear depth, Hi-Z, history, reactive mask, `hdrColor` and `upscaledColor`. See [[Buffer-catalog]].
- **Local packs.** A developer-only drop folder lives under Pulsar `Data/Anomaly/Packs`.
