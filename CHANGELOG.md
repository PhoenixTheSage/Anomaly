# Changelog

Anomaly uses semantic versioning. The project began at `1.0.0`; the lineage below is reconstructed from repository history so the current version reflects shipped capability rather than the inherited SE-DLSS version.

## 1.20.0 — 2026-12-21

- Add `TemporalCut`, the one camera-cut rule for temporal history on both renderers: a jump over 40 m, a turn past forward dot 0.82, a vertical FOV change over 0.04 rad, or a new render size. DX11 `CameraVelocityPass` uses it (it only tested an 80 m jump before; `CameraCutMeters` is now 40), and SE-Vulkan applies the same values to the guest frame.
- Vulkan: `WasUpscaleNotified` / `HasUpscaledColor` follow the renderer per frame (SE-Vulkan guest frame service bit 128) instead of a flag that never cleared, so a failed evaluate no longer reads as upscaled. Older renderers keep the old behavior.
- Vulkan: `OwnedPassRegistry.RegisterUpscaleEvaluator` / `UnregisterUpscaleEvaluator` / `UpscaleEvaluatorsSupported` let an upscaler pack other than DLSS record its SDK evaluate in the renderer's command buffer while it holds the upscale claim. DX11 returns false; DX11 upscalers keep evaluating themselves.
- Docs: `Vulkan.md` no longer says vendor SDK calls stay in the plugins on Vulkan; DLSS and FSR run inside SE-Vulkan there.

## 1.19.1 — 2026-12-13

- Keep generated shader sources, compiled SPIR-V, pack extraction and source generations under `<UserDataPath>/Anomaly/Cache` (new `AnomalyCache`) instead of fixed folders in the system temp directory. On Linux `/tmp` is shared, so a pre-created folder could plant symlinks or SPIR-V cache hits. Fingerprinted generation folders older than 14 days are pruned on first use each session, and on Windows the legacy `%TEMP%\anomaly-*` and `AnomalyPacks` folders are removed. The first Vulkan launch after updating recompiles guest shaders once.
- Drop the machine-specific `T:\SteamLibrary` Bin64 fallback from `ClientPlugin.csproj`; set a custom game folder in `Directory.Build.props.user`.

## 1.19.0 — 2026-12-12

- Merge `Anomaly.Dx11.dll` into `Anomaly.dll`. Pulsar compiles one assembly per hub entry, so PluginHub installs never received the DX11 framework; `Anomaly.xml` now lists `ClientPlugin`. The DX11 framework (`Dx11Plugin`, `Dx11*` registries) is installed only after the renderer commits DX11 and is reached only through `Dx11Call`, so Vulkan sessions never load SharpDX or `VRage.Render11`.
- Rename the DX11 implementations of public facades with a `Dx11` prefix; the facade names packs call are unchanged. Remove satellite lookup.
- Declare `[assembly: SEVulkan.DualRenderer]`, the SE-Vulkan opt-in that replaces the RendererRoute handshake check.
- `RenderTrace`, `Config` status and Rich HUD settings no longer touch DX11 types on Vulkan; settings install once the renderer route is decided on both renderers.
- Align the source (PluginHub) and MSBuild assembly versions with the release version.

## 1.18.0 — 2026-12-09

- Add `BufferCatalog.SetConsumerDemand`/`ReleaseConsumerDemand` so plugins declare which owned products (velocity, linearDepth, Hi-Z, history color/depth, reactive mask, lit mips) they read; Anomaly produces only the union of declared demand, while undeclared legacy consumers keep historical production.
- Gate DX11 velocity, camera-velocity, GBuffer-velocity, owned-buffer and temporal passes on that demand, with caller-assembly attribution and survival across world/device epochs.
- Report demand in framework, velocity and buffer status; add ConsumerDemand and stage-binding regression tests and document the contract in Extensibility (Slice AI) and the Buffer catalog.

## 1.17.0 — 2026-11-03

- Add owner-scoped Reflex mode requests and diagnostics with shared frame identity and lifecycle hooks.
- Integrate NVAPI sleep, markers and timing on DX11 and route Vulkan operations through SE-Vulkan, with device and frame epoch handling and generated output coverage.
- Expose conditional colored terminal status notices and preserve glyph formatting across both renderers.
- Document cross-renderer acceptance, Steam overlay and resize evidence, and remaining input-timing, visibility freshness and production tracking work.

## 1.16.0 — 2026-11-01

- Add portable RenderClock.Exposure diagnostics for desired/adapted auto-exposure, a delayed DX11 staging readback ring and opt-in once-per-second ANOMALY_EXPOSURE_LOG output for renderer comparisons.
- Add DisplayServices.SetHdrBillboards for Vulkan emissive billboard gain and replay it after restoration, sharing HdrRender's LDR intensity setting while DX11 retains its companion path.
- Keep Display-policy grading at scene resolution before upscaling, fixing the squeezed output caused by using output-sized uniforms.
- Fix the Vulkan main-menu volume-registry deadlock, publish the absolute camera through SceneView and cache bridge reflection/pass ordering once per frame.
- Document opt-in split/two-stage callback threading, interleaved frame-state requirements, low-latency presentation semantics and remaining displayColor sampling limitations.
- Align core, DX11 companion and Pulsar source-build assembly versions.

## 1.15.1 — 2026-10-24

- Move ShaderStages into Backend so Pulsar's manifest-based source build includes it and Anomaly can load; preserve the DX11 companion's explicit inclusion.
- Update GuestContract, GuestRuntime and the source map for the move; include RayFacades in GuestRuntime to match the core's RayScene delivery dependency.

## 1.15.0 — 2026-10-24

- Make display demand owner-qualified, retain the union of requests and replay it after device restoration.
- Add portable TonemapInputs and RenderClock; publish Vulkan luminance, bloom and dirt inputs.
- Derive HDR display tenancy from enabled Display registrations and expose HUD transforms, display information, tearing, low latency and HDR screenshots.
- Add portable opaque-lighting ownership and RayScene v1 registration, delivery and completion callbacks before Vulkan guest submission.
- Carry Vulkan tenant resources in the v1 frame and compile tenant compute and inline ray-query shaders to SPIR-V.
- Document voxel, reserved-input and debug-line parity and remaining ray-scene coverage limits.

## 1.14.0 — 2026-10-23

- Share pack admission, authenticated immutable source capture, stage reservations, binding diagnostics and fenced catalog upload/target ownership across renderers.
- Activate coordinated frame-boundary native generations for owned raster, lighting/postprocess, atmosphere/foliage, decals, probes, particles, shadows, geometry, OIT, glass/holo and billboard owners, with rollback and execution evidence.
- Generate same-invocation GBuffer velocity and pack attachment headers for admitted classic, skinned, instanced/cube, native-cell and GPU geometry owners.
- Restore portable callbacks and temporal participation; isolate fullscreen composition/null resources, freeze previous-frame histories and capture late render-sized color history.
- Add the shared Vulkan velocity debug probe, celestial probe-face shader variant and strict stage-interface checks; extend SSGI feedback and owner regressions.
- Record plugin parity audit findings, host-blocked clock/display/debug capabilities and scoped native-owner acceptance.

## 1.13.0 — 2026-10-17

- Add feature-gated guest pipelines, extended resources/constants, atomic batch submission, format validation, and recovery-aware compiler/pipeline diagnostics.
- Produce requested lit mip pyramids, depth-derived voxel occupancy, copied-geometry point-shadow atlases/player depth, and the shared froxel scattering/reactive chain on Vulkan.
- Share CPU volume registration, frame/shadow/interior layouts, planet/character snapshots, and provider shader generation between the core and DX11 companion.
- Restore CPU-backed catalog images, volume mips, structured buffers, retained demand, and pack lifetime callbacks across guest context replacement; expire stale renderer handles.
- Add independent scene-depth prerequisites, current-frame validity, resize/history rejection, attachment aliases, volume staging, and transactional fallback to legacy provider rendering.
- Track authoritative gas topology and grid/door edits for sealed zero-oxygen interiors; retain explicit depth-buffer demand for public occupancy/volume requests on DX11.
- Document contracts, producer acceptance provenance and remaining limits; add actual-core, topology, compiler, GPU producer and recovery regression coverage.

## 1.12.1 — 2026-10-15

- Sanitize Pulsar repository IDs when locating source-cache companions, preserve GUID lookup, and require the matching pack ID boundary.
- Wrap CPU catalog uploads in Keen ISrvBindable, retire only host-owned uploads on replacement/clear/unpublish, and forward deferred resolution/device lifetime callbacks.
- Validate lighting and atmosphere wrapper hashes independently; retain original game includes and skip reserved bindings when wrappers are unrecognized.
- Limit Rich HUD nested-page recursion to Anomaly-owned categories and cache reflection metadata.
- Build volume diagnostic strings only when requested; gate sample logging behind DEBUG and ANOMALY_VOLUME_SAMPLES=1.
- Extract pack archives beneath the game user-data Anomaly/Packs/Extracted directory instead of the shared system temporary directory.
- Document pack compatibility fixes and add dual-runtime upload/companion fixtures plus shader-guard, volume-status, and terminal-isolation regressions.

## 1.12.0 — 2026-10-14

- Move the terminal registry, Rich HUD client, corner overlays, interactive windows, and logging into the renderer-independent core; register session components on live sessions.
- Add a reserved framework Status page and renderer-neutral diagnostics; bind DX11 settings callbacks and deferred persistence to the live shared registry.
- Hold owned-pass registrations and enabled state until DX11 programs exist, preventing default-on replacement passes from overwriting world HDR.
- Rebind the DX11 companion to the live Pulsar source assembly; isolate intermediate outputs, declare valid access grants, and build/deploy matching companions.
- Document shared terminal ownership and renderer parity; add Legacy/Interim status-navigation and source-identity regression harnesses.

## 1.11.0 — 2026-10-14

- Split the Pulsar plugin from the DX11 satellite. `Anomaly.dll` keeps registries, pack scan, settings, and the HLSL bus. `Anomaly.Dx11.dll` loads only after the live renderer is Keen DX11. Rich HUD’s session host is registered on that live session, because Keen has already scanned assemblies by the time the satellite loads.

- `RendererRoute` is pending, DX11, or Vulkan. The shared bus stays open on all three. DX11 device work and Vulkan guest images stay mutually exclusive.
- Guest fullscreen packets carry slot, SPIR-V, bindings, uniforms, and compose mode. Native replay runs at the six existing marks. Catalog `velocity`, `volumeReactive`, and `reactiveMask` use the same names as DX11.
- Catalog publish gains `PublishRgba8`, `PublishVolumeRgba8`, `PublishStructuredFloats`, and `PublishVolumeMips`. Display services request an FP16 swapchain, the frame-generation warp, and the temporal upscale.
- RayScene API v1 captures meshes, lights, and glass optics at AfterLighting, with optional far-sun depth. Opaque lighting ownership stays on the host.
- Interactive Rich HUD windows (API v1) sit beside the existing corner-text overlay host.
- Far-sun clip and far-sun shadows publish a shared distant-sun depth product for tenants that opt in.

## 1.10.1 — 2026-10-01

- Restore inherited frame constants and pixel samplers when AfterAtmosphere exits, including failed tenants. Isolated velocity contribution cleared pixel b0 before Keen's soft-particle billboards, suppressing thruster emission. Linked production D3D11 WARP probes pass on immediate/deferred contexts for net48 and net10; in-game confirmation is pending.

## 1.10.0 — 2026-10-01

- Opt-in `SetVelocityDistanceScale(id, metresPerAlphaUnit)` keeps isolated temporal distances within FP16 range with matched host decoding; default 1 preserves legacy packs. Invalid/nonpositive hits retain geometry motion. Aurora clears non-volume alpha without changing RGB. Dual-runtime and hardware regression probes pass; in-game validation is pending.
- Celestial art clears cancel queued uploads; replacement/unregistration retire textures on the render path, and invalid positive replacements preserve existing art.
- Shared volume composite failures restore pre-legacy scene, reactive, velocity and fullscreen-history resources before replaying the full legacy interval. Interval resets attempt every current/frozen callback. Successful render order is unchanged; recovery checkpoint copies still require live GPU timing.
- Interior upload caches packed topology and bounds, reuses transform storage with WRITE_DISCARD, and avoids cell-sized work on unchanged frames. Added linked-production/WARP framework regressions on net48 and net10; point-shadow projection checks now cover hard and soft helpers explicitly.

- Slice AT shape tiles: `AnomalyPlanetShapeArcMetres` / `AnomalyPlanetShapeNorthWeight` sample repeating 3D noise as azimuthal metres from the nearer pole. `sin/cos` of longitude is continuous across the date line, and the pole is a point. `AnomalyPlanetShellMetresFromDir` no longer floors `cos(lat)`. Longitude-chart blend weight reaches 1 by 0.06 rad and must reproject the yawed direction at the same point. Weather stays equirectangular. Extras stay **320 B**.
- Volumetric Clouds Min/Max share one altitude unit (0 = sea, 1 = fitted limb). The gate feathers type decks. It is not a spherical shell, and Max > 1 no longer jumps to a multiple of the gameplay column.
- Volumetric Clouds dropped the clipmap octree. Slice AO (`PublishStructured`, `Publish3D`, fullscreen t12/t13) stays for a future stored-density tenant. Clouds coarse skip is the live 64² weather × height profile. Do not bake Nubis Perlin-Worley into bricks.
- Rich HUD terminal wrap follows the live window size. Master has no resize event; Anomaly subclasses `ResizableWindow` for host HUD windows and Harmony-monitors `resizeDir` in Master’s `WindowBase.HandleInput`. Each category is one full-width tile; controls wrap into **internal** columns by prefixing the live tile chain’s `Layout` (`HudChain<TerminalControlBase>` — Master’s default is a centered vertical stack). Packs may `RegisterWindowResized` / `OnResized(width, height)` (HUD input thread — do not serialize). `StatusLine` reports `window=` / `tileW=` / `cols=`.
- Slice AI view LOD: `AnomalyVolumeViewLod(camToVolumeMeters, farMeters)` in `AnomalyFullscreen.hlsli` — 0 at the volume / visual air, 1 at `farMeters`. Complementary to `AnomalyMarchSteps` (slam/TDR). Packs fade octree / shape / far-cap from this instead of a binary orbit flag. Extras stay **320 B**. Volumetric Clouds IsolatedMix is the first tenant.
- Slice AO shipped: `ISharedBuffer.Depth` / `Format`; `PublishedBuffer.PublishStructured`, `Publish3D`, and `PublishBake` (UAV). `Publish` stays the unique 2D method so pack `GetMethod("Publish")` is not ambiguous (Aurora instantiate). Fullscreen pack extras **t12 / t13** (`AnomalyPackSrv3` / `AnomalyPackSrv4`) so IsolatedMix can keep weather on t9. t10/t11 stay tiled lights. `FullscreenPassRegistry.IsPackSrvSlot`. Do not store planet SVO in camera froxels. Extras stay **320 B**. No current tenant.
- Contact soft upgrade: `AnomalyContactVisibilityExcludingPlayer` takes optional `softTaps` (0/1 hard first-hit; 2–8 1D edge filter on neighbor receivers, perpendicular to the projected light, ~3 cm virtual source, pixel-clamped). Receiver-centered — a Vogel disk around the blocker UV used thickness as source size and punched the umbra. Invalid / other-surface taps stay occluded. Default wrappers pass 0. Not the atlas 4×4 tent. Screen Space Shadows Soft Contact toggle; Quality scales taps (Low/Medium 4, High/Ultra 8) on Uniform3.z.
- Point-shadow world lock: cube/occupancy sample with extras `AnomalyViewToWorldAt0`. Contact `towardLight` is LightPoint `light.positionView - viewPos` (same axis). Hits are Euclidean metres to the 3D light-ray segment in the DDA pixel (`thickness` plus a texel footprint), not a view-Z slab — view-Z overlap followed camera silhouettes like a flashlight while atlas stayed world-locked. Facing uses GBuffer view N. Behind-camera endpoints skip (do not clip onto the camera plane).
- Point-shadow match: atlas headers re-transform with live ViewAt0; packs match the nearest header within 5 cm / 2% range (was 1 mm exact — umbras only after a lucky camera angle). Contact marches rank by attenuation×NdotL, not view-dependent BRDF, so umbra direction stays locked to the light.
- Point-shadow perf: `AnomalyPointShadowVisibility` is 1-tap; soft 4×4 tent moved to `AnomalyPointShadowVisibilitySoft`. Screen Space Shadows quality ceilings face (64–256) and atlas lights (1–4) so Low is not the same GPU cost as Ultra. Do not skip opposite-hemisphere mesh faces — light→floor rays sit on adjacent faces and cut the umbra on a hard line.

- Slice AS extras: `AnomalyVolumeSkipFloor` / `AnomalyVolumeSkipMul` occupy the last 8 bytes of the **320 B** extras CB (was `AnomalyPlanetAtmospherePad`). `FrameTemporal` writes `0.38` / `6`. Helpers: `AnomalyVolumeEmptyFloor` / `AnomalyVolumeEmptyMul` / `AnomalyVolumeIsEmpty` / `AnomalyVolumeSkipDt` / `AnomalyVolumeAdvance`. Skip scale is a soft quadratic empty factor (occupancy ≥ floor stays 1×). `AnomalyVolumeSkipDt(occ, dt, maxStep)` caps the empty step so a thin volume cannot be jumped. 0 / ≤1 on extras fail closed. Do not bake an SDF Texture3D. Occupancy stays a pack sample. Catalog `occupancy` is the 64³ clipmap — wrong domain. Volumetric Clouds is the tenant.

- Slice AR compromise: `AnomalyForegroundCount(uv, far)` is 0–9 on the same 3×3. `AnomalyIsSolidForeground` is still count == 9 (thickness). Illuminants use a supermajority (6) so silhouettes / window edges still bounce. Gather color stays mip 0. Extras stay **320 B**. Prism.SSGI is the tenant.
- Slice AR follow-up: `AnomalyIsSolidForeground(uv, far)` is a 3×3 `AnomalyIsForeground` on full-res `linearDepth`. Screen-space gathers must not light one-pixel foliage / silhouettes. Gather color is mip 0 only — `litMips` averages canopy holes. Extras stay **320 B**. Prism.SSGI is the tenant.
- `RequestFolderPage(page, folders)` takes an arbitrary folder path beside **Anomaly**. Two-arg `(folder, page)` is unchanged. Path segments nest under the parent folder (`Volumetric Clouds → Low → Stratus`). Folder segments still cannot be reserved titles.
- Slice AR shipped: `AnomalyIsForeground(linearDepth, farMeters)` for AfterLighting screen-space gathers. Complementary-depth 0 reconstructs to ~far; LBuffer there may still hold last-frame atmosphere. Do not light sky as an environment. Half-res `hiZ` at a sky UV can pull neighboring foliage depth — lighting uses full-res `linearDepth`. `litMips` that include sky fall back to mip 0. Extras stay **320 B**. Prism.SSGI is the first tenant.
- `AnomalyVolumeNightScale()` is 0.02 (was 0.05). Night IsolatedMix is still AJ day fill × this scale — look test for a darker night limb, not a black deck. Extras stay **320 B**.
- Slice AP filed: `VisualCeil` still equals `AirTop`. IsolatedMix at that radius sits past Keen's blue Rayleigh rim from orbit. Destination is a tighter optical `AnomalyVisualAtmoCeil` without changing `AirTop` or extras size (320 B). Volumetric Clouds workaround: Max 1 clamps to extras air top × pack `AtmosphereFit` (default 0.5); Max > 1 is High/Cb only.
- Slice AT helper shipped: `AnomalyPlanetShellMetresFromDir` / `AnomalyPlanetShellMetres` / `AnomalyPlanetShellUv` / `AnomalyPlanetSamplePos` in `AnomalyFullscreen.hlsli` — local east/north metres (`lon * R * cos(lat)`, altitude, `lat * R`). Extras stay **320 B**. Do not use `dot(dir, axis)` (small-circle hill streaks) or cartesian Texture3D through the air column. Volumetric Clouds IsolatedMix + octree consume it; weather tiles are ~16 km × Spacing (map rev 26). Medium duplicates the metres math. Second shell tenant still pending.
- Slice AT filed: planet-shell weather UV. Catalog Texture3D wrap is cartesian; a global WMO `centerH` is a spherical isosurface. Destination is `AnomalyPlanetShellUv` (extras stay 320 B). Volumetric Clouds workaround: hill radial project + weather rev 23 64×64×1 per-column G/B; near occupancy is a worker-baked octree clipmap (nodes on `clouds.weather`, bricks on `clouds.detail`, shape noise stays on `clouds.shape` — Slice AO stand-in).

## 1.9.0 — 2026-09-18

- Shared atmospheric volumes (opt-in): medium registry, inject/integrate/composite shaders, interior upload, directional volume shadows, GPU timers, and pack docs (`Docs/SharedVolumetrics.md`). Final Frontier Atmosphere and Volumetric Clouds consume this path.
- Slice AN shipped: catalog `volumeSunShadow` (PublishOnly `output`, not reserved). Helper `AnomalyVolumeSunShadow` fail closed to 1 when `.a < 0.5` (unbound SRV samples 0). AfterAtmosphere IsolatedSub dest uses `AnomalyIsolatedSubEnergy`. Extras stay **320 B**. Do not bind Keen CSM. Volumetric Clouds stamps weather OD along `AnomalySunToward`, then IsolatedSub dest, then IsolatedMix.
- Celestial background registry and main/probe shader contract for Final Frontier: live uniforms, immutable float4 catalogue data, paired compilation, depth masking, and explicit fallback (no foreground-lighting fork). MSAA falls back to vanilla. Solar glare / projected labels remain deferred.
- Point-shadow atlas: isolate character-shadow projection from Keen pass constants; capture cube-face geometry relative to the light so camera motion does not rewrite transforms; preserve camera-relative `playerDepth`. Contact-shadow helpers and projection acceptance scripts land with the atlas work.
- Folder settings pages unregister by their full key without treating pack Settings pages as reserved host pages.

## 1.8.0 — 2026-09-17

- Slice AL shipped: `MeshDepth` VS skins with Keen `VertexTemplateBase` and interpolates camera-rel world (euclidean `length(world-LightPos)`). Do not bind Keen DEPTH_ONLY VS (`z=max(z,0)` striped the atlas). IsolatedSub mins `CubeVisibility` when `RequestPointShadows > 0`. Contact still owns GBuffer hits — do not skip `TryGetCamRelBox`. First-person skips `SkipInMainView` + head/hood/glass/visor (no Harmony `EnableHead`). AABB cubes stay optional (`RequestWorldBoxes`). Extras stay **320 B**.
- Slice AM terminator: `AnomalySunTransmittance` is a monotonic squared limb (`smoothstep(-t, t, μ)` then `geo²`). Returning raw `geo` when `μ≤0` and `geo*exp(-OD)` when `μ>0` peaked vis on the night side of `μ=0` (bright band) and cut IsolatedMix HDR into a wall. Cap is 0.40 (0.18 sat inside Pertam's geometric sunset). `hdrLift` stays pack-side, deep-day only. Night fill remains AJ × 0.05. Extras stay **320 B**.
- Slice AM night fill is AJ × `AnomalyVolumeNightScale()`, not dest luma. Dest luma vanished over night terrain. 3-arg `destRgb` overload is ignored. Extras stay **320 B**.
- Slice AM shipped: `AnomalyVolumeNight` night inscatter (AJ × 0.05, Keen night ambient from orbit). AJ `AnomalyVolumeAmbient` stays in-cloud day fill — 2.8% sun over dest≈0 is headlights. `AnomalySunTransmittance` is air-limb twilight `sqrt(2h/r)` plus 6-step air-column OD (no hard `μ≤0`, no 12% Lambert wrap). Extras stay **320 B**. Volumetric Clouds rebases; Aurora `NightAt` uses transmittance. Do not bind Keen CSM.
- `Label(text, get)` now pulls on `Refresh()` (mount used to freeze the first getter result). Still no `CustomValueGetter`. Packs that show live km / planet status should call `Refresh()` from `Plugin.Update` when the string changes.
- `AnomalyLightingViewPosUnjittered` / `AnomalyViewToUnjitteredUv` / `AnomalyLightingJitterUv` / `AnomalyViewToDepthUv`: contact / SSGI reconstruct unjittered view (lights are unjittered) and sample `linearDepth` at unjittered UV plus Halton (`AnomalyLightingJitter` is Projection M31/M32). `AnomalyViewToLightingUv` stays the inverse of live `compute_screen_ray` for LightPoint BRDF. Do not sample jittered depth at unjittered UV, and do not project with `AnomalyUnjitteredViewProj` as a substitute. `AnomalyIsolatedSubEnergy` clamps `removed` to dest and applies a soft knee so occ=1 at the photometric falloff cannot dest-punch (duplicate silhouettes that do not appear in the bright center). 3-arg overload also clamps to unshadowed point-light energy.
- `AnomalyViewToLightingUv(viewPos)` is the inverse of `compute_screen_ray` / `AnomalyLightingViewPos` (live Keen projection, including Halton M31/M32). Contact / SSGI marches sample `linearDepth` at that UV. Do not project with `AnomalyUnjitteredViewProj` against jittered depth (shadows swim when the camera moves). Do not scale contact **step length** with `AnomalySafetyScale` — dropping 48→8 steps during a look changes origin bias and the umbra jumps. `AnomalyMarchSteps` is for volume sample count, not AfterLighting contact.
- `AnomalyIgnWorld(world.xz)` is interleaved-gradient dither in world XZ so contact / SSGI step phase does not crawl when the camera moves. Do not scale the seed (high-frequency IGN flips when viewPos jitters 1 cm). Pixel `AnomalyIgn` still follows the raster (volumes). IsolatedSub of tiled lights marches the brightest N by photometric energy; vis may continue ~1.4× `light.range`, IsolatedSub energy does not (a BRDF tail dest-punches at the falloff). Adjacent-floor self-hits (`receiverZ - sceneZ` 8–15 cm) IsolatedSub dest to black — use a ~0.22 m min sep and a fixed along-L bias, not a camera-ray radial cone.
- Slice AK shipped: extras CB is **320 B**. `AnomalyPlanetAirTop` / `AnomalyVisualAtmoCeil` are radii from the planet center (meters), fail closed to 0. Game-thread `PlanetAtmosphere` publishes the nearest `HasAtmosphere` / CloudLayers planet; `FrameTemporal` copies onto both extras write paths. HLSL `AnomalyVolumeCeil` / `AnomalyClampRadialToCeil` / `AnomalyVolumeCeilFade`. Do not Harmony `MyAtmosphereRenderer` or skip `Atmosphere_sphere`. Visual ceil equals air top today (`AverageRadius + AtmosphereAltitude`). Volumetric Clouds rebases onto extras; Base height 0–1 from terrain, CloudLayer height bands, GBuffer-only march clip.

## 1.7.0 — 2026-09-16

- Slice AJ night fill: `AnomalySkyAmbient` is unlifted `SunColorRaw * 0.028` only. Do not scale by `AmbientForwardPass` (Keen adds probe ambient into that field). `AnomalyVolumeAmbient()` caps at the same 3% so a stale extras tail cannot equal sun. `AnomalySunVisibility` wrap is atmosphere thickness, **capped at 12% of occluder radius**, so geometric AtmosphereRadius cannot sun-light the night disk.
- Slice AI shipped: extras CB grew with `AnomalySunColor` / `AnomalySunDiffuse` / `AnomalySunToward` / `AnomalySkyLuma`; `AnomalyMarchSteps` cheapens fullscreen marches from a uniform camera-to-volume distance; `AnomalySunVisibility` uses local-up × sun with atmosphere-thickness wrap. IsolatedMix stays over — `src.rgb` is LBuffer energy. No IsolatedMixLit.
- Documented the own-the-gap rule so pack lighting/LOD hacks become Anomaly work instead of private contracts (`wiki/Framework-gaps.md`).
- Live Replace is exclusive at draw time: a pack-disabled Replace no longer permanently disables IsolatedAdd/Sub siblings on the same slot. Two live Replaces still fail closed.
- IsolatedSub dest-write is Anomaly-owned: pack writes a 0–1 dest fraction (`AnomalyIsolatedSub` / `AnomalyIsolatedSubEnergy`). IsolatedSub draws occupancy to scratch, then **blends** `dest*(1-src)` onto dest (same dest RTV as Replace). IsolatedSub blits dest for t0 when dest aliases LBuffer so occ can be `removed/dest`. Umbra stamps IsolatedSub `.a` for Reactive. `TryGetProgramStatus` reports last merge/skip/dest.
- `AnomalyIgn` is interleaved-gradient dither in pixel coordinates. `AnomalyIsolatedSubEnergy(removed, dest)` is the IsolatedSub fraction so a minVis OR of many lights cannot zero ambient.
- Json `passes[]` with different ids may share one `Fullscreen/` hlsl (IsolatedSub + debug Replace). Matching existing programs by file used to overwrite the first pass.
- Fullscreen compile failures stay on Status as `id!compile`. Packs call `TryGetProgramStatus`. Keen `Math.hlsli` already defines `rand` — fullscreen shaders must not redeclare it.
- `AnomalySceneUvOffset` converts a full-res pixel radius to UV (`AnomalyInvSceneSize`). Scaled passes must not march with `AnomalyInvPassSize`.
- `FullscreenPassRegistry.DrawFullscreen(rc, width, height)` wraps Keen `DrawFullscreenQuad` with the RT viewport. A no-viewport call uses `SetScreenViewport()` and clips scaled AfterFullscreen RTs to the top-left of UV 0–1.
- Optional `__compute_shader` + `AnomalyComputeDest` u0 (`ANOMALY_FULLSCREEN_COMPUTE`) so Display Replace can grade into a UAV when dest aliases t0 after upscale.
- Isolated programs with `ContributeVelocity` reconstruct camera MVs at Isolated.a hit distance (`IsolatedVelocity.hlsl`) so DLSS can lock volume curtains instead of far-plane sky parallax.
- Catalog `pointLights` / `tileIndices` wrap Keen tiled point-light GPU buffers (`PointLightCatalog`). Optional AABB light-view atlas (`PointShadowPass`, `BoxDepth.hlsl`) and 64³ occupancy clipmap (`OccupancyStamp` / `OccupancySplat`).
- Pack 3D SRVs: `#define ANOMALY_PACK_SRVn_TYPE Texture3D` before `AnomalyFullscreen.hlsli`. AfterLighting helpers reconstruct LightPoint UV/view/normal (`AnomalyLightingUv` / `AnomalyLightingViewPos` / `AnomalyLightingN`).
- Rich HUD `Refresh()` now pushes dropdown selections from getters (same pull path as sliders/checkboxes; still no `CustomValueGetter`). Ships `HudOverlayRegistry` for corner status.

## 1.6.0 — 2026-09-10

- Packs and consumers register Rich HUD pages under **Anomaly Shaders** via `TerminalConfigRegistry` (no second Rich HUD client; Master optional).
- `HudOverlayRegistry` draws optional corner status (`Register(id, get)`) when Master is registered. Getters return a cached string; they must not write config.
- AfterUpscale Display tenants get an fp16 dest (`DisplayDest`) so BT.2390 can write scRGB above 1; `TonemapInputs` captures bloom / luminance / dirt without packs patching `MyToneMapping.Run`.
- Config saves are dirty-flagged and flushed off the HUD thread after ~400 ms so slider ticks cannot stall Present.
- Parallel shader-cache fill, program warmup, deferred-context guards, and a main-view gate keep LCD / TargetView / TargetCamera off HDR-slot work.
- Isolated fullscreen programs can stamp a dilated `reactiveMask` for DLSS; owned-pass phases and render-trace bind help packs debug the frame.
- Fullscreen HLSL lint plus wiki/docs for terminal config, Display dest, and pack onboarding.

## 1.5.0 — 2026-09-06

- Publishes visually proven object and camera motion vectors in current-to-previous pixel-space convention.
- Adds persistent motion visualization and a dedicated Velocity Debug page.
- Separates concise framework and velocity status screens.
- Keeps probes, checkpoint copies, and the full-resolution pipeline-audit target opt-in.
- Documents the consumer contract and DLSS integration requirements.

## Semantic lineage

- `1.0` — Pulsar shader-framework foundation and initial pack model.
- `1.1` — compile interception, camera velocity, ActorID history, and GBuffer object velocity.
- `1.2` — programmatic pack registration, rollback validation, and named overlays.
- `1.3` — additive injection, pack defines, GBuffer attachments, lighting binds, named buffers, and expanded stages.
- `1.4` — owned render slots, data-driven fullscreen programs, depth/history catalogs, and temporal participation.
- `1.5` — corrected and visually proven motion-vector output, audit instrumentation, persistence, compatibility guidance, and production-safe debug gating.
- `1.6` — terminal config registry, Display dest / tonemap inputs, deferred config I/O, compile warmup, reactive stamp, and pack-facing render trace.
- `1.7` — extras-CB sun/sky/march helpers, IsolatedSub dest-write, compute Display grade, point-light catalog, occupancy/light-view owned passes, IsolatedVelocity, and scaled-pass UV/viewport.
- `1.8` — MeshDepth atlas skinning, sun transmittance terminator, planet atmosphere ceilings, and lighting UV/jitter helpers.
- `1.9` — shared atmospheric volumes, celestial background registry, volumeSunShadow catalog, and camera-stable point-shadow atlas.

The intermediate entries describe compatibility epochs, not previously tagged releases.
