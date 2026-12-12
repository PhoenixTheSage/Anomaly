# Settings and diagnostics

Anomaly's options live in Pulsar's MyGui settings. When [Rich HUD Master](https://steamcommunity.com/sharedfiles/filedetails/?id=1965654081) is in the world, the same options also appear in the terminal under **Anomaly Shaders → Anomaly**. See [[Terminal-config]].

## Everyday settings

| Setting | What it does |
|--|--|
| **Velocity source** | `GBuffer` (default): object motion on Keen geometry pixels, with sky, particles and foliage filled from depth. `CameraOnly`: fullscreen depth reprojection only. |
| **Show Status** | Framework health: shader integration, Rich HUD, passes and published buffers. On Vulkan the same sections are filled from the guest bus. |
| **Velocity Status** | Velocity output, producer, history and observed motion. Deep proof details appear only while a probe, checkpoint or Pipeline Audit is on. On Vulkan the motion image supplies size, history and the frame. |

## Velocity Debug page

Developer tools. Return each one to `Off` / `Live` after testing.

### Debug view

Overlays one catalog texture at the presented size, after the scene copy (so it covers DLSS/DRS output): `Off`, `Velocity`, `GBufferVelocityRaw`, `VelocityPipelineAudit`, `LinearDepth`, `HistoryColor`, `HiZ`, `ReactiveMask`, `FullscreenIsolated`, `UpscaledColor`.

- `Velocity` is the final, camera-filled product. `GBufferVelocityRaw` is `SV_Target3` before that fill.
- Velocity colours:
  - dark grey: sky (complementary depth 0);
  - mid-grey: no motion on geometry;
  - red/green: signed X/Y pixel delta from the current frame to the previous one;
  - blue: speed;
  - magenta: invalid history on geometry.
- `VelocityPipelineAudit` shows one Keen geometry draw in six panels:

  | | Left | Middle | Right |
  |--|--|--|--|
  | **Top** | Target3 | Pixel execution (green = true, dark red = false) | PS b7 (magenta = true) |
  | **Bottom** | Untouched VS→PS velocity | GBuffer0 b7 marker | Raw GBuffer0 |

  Its target is allocated and bound only while this view is selected.

### Other controls

- **Debug scale (px)**: the pixel motion that maps to full colour (1–128, default 32). Lower values are more sensitive.
- **Persistent visualization**: debug-only peak retention for `Velocity` and `GBufferVelocityRaw`.
  - It needs probe `Off` and checkpoint `Live`. Turn it on before moving.
  - Motion gain defaults to 8×. Fade half-life defaults to 2 s and goes up to 10 s.
  - Pausing freezes the trail, so opening Velocity Status keeps it.
  - These are screen-space trails, not instantaneous vectors. Turn persistence off for accuracy checks.
  - Switching views, resizing, turning the overlay off, or an unpaused history invalidation clears the trail.
  - Published consumer buffers are never modified.
- **Velocity probe**: GBuffer diagnostics. Every probe applies immediately, with no shader rebuild.

  | Probe | What it does |
  |--|--|
  | `TargetClear` | Writes a known +X into the raw target before geometry. |
  | `MrtWrite` | Clears to −X, then selects +X in the velocity VS and the final GBuffer PS. It repeats the four-target and constant-buffer binds and repairs the Target3 blend mask at the draw boundary. Pink = write, cyan = no write, grey = explicit zero. |
  | `HistoryCoverage` | +X where the previous world was hit, +Y where it was missed. |
  | `PassEndClear` | Clears the final Target3 once on Keen's immediate context, after every deferred geometry list has run. |
- **Target3 checkpoint**: chooses which point in the frame `GBufferVelocityRaw` and the audit's Target3 panel show.
  - `Live` is the final raw target.
  - Every other choice copies one scheduler boundary into a snapshot: clear, old geometry, Stage 2, decals, resolver, transparent, GBuffer teardown, or scheduler end.
  - Only the selected checkpoint copies. The published velocity always uses the live target.

## Known interactions

- **Rich HUD Master** is optional. Show Status reports `Rich HUD: registered  pages=…` once the handshake succeeds. Without Master it stays `waiting` / `idle`, and MyGui settings still work.
- **[SmoothFrames](https://github.com/WhiteFang34/SmoothFrames)** also patches the render thread. Its camera interpolation can interact with upscaler jitter.

See [[Troubleshooting]] for symptoms and fixes.

## Bug reports

Open an issue on [GitHub](https://github.com/PhoenixTheSage/Anomaly/issues). Include:

- the **Show Status** and **Velocity Status** text;
- your GPU and driver version;
- `SpaceEngineers.log`.
