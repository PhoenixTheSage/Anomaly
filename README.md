# Anomaly Shader Framework

A [Pulsar](https://github.com/SpaceGT/Pulsar) client plugin for Space Engineers 1. Anomaly hooks the game's shader compiler and publishes shared GPU buffers. Other plugins use those buffers and add their own shaders.

On its own, Anomaly does not change the picture. It is the shared layer that renderer plugins build on, such as [SE-DLSS](https://github.com/PhoenixTheSage/SE-DLSS). It works on Keen's DX11 renderer and on SE-Vulkan.

## What it provides

- **Shared buffers**: velocity (object and camera motion), linear depth, Hi-Z, history colour, reactive mask, HDR colour and upscaled colour.
- **Shader packs**: Pulsar plugins can overlay, inject or add fullscreen HLSL through one compile hook, so no plugin has to patch the renderer.
- **Owned passes**: fixed points in the frame where packs draw and an upscaler hands back its result.
- **Terminal pages**: optional [Rich HUD](https://steamcommunity.com/sharedfiles/filedetails/?id=1965654081) settings under **Anomaly Shaders**. Pulsar's own settings dialog always works.

## Using it

1. Install Space Engineers with Pulsar.
2. Enable **Anomaly Shader Framework** from PluginHub. Plugins that need it list it as a dependency, so Pulsar enables it automatically.
3. Open Anomaly's settings and use **Show Status** to check that it is working.

No particular GPU is required. Consumers such as SE-DLSS have their own requirements.

## Building

You need the .NET Framework 4.8.1 targeting pack and the .NET 10 SDK. Building `ClientPlugin` deploys it to Pulsar's `Local` folder. See [Building from source](https://github.com/PhoenixTheSage/Anomaly/wiki/Building-from-source).

## Documentation

| | |
|--|--|
| [Shader developer wiki](https://github.com/PhoenixTheSage/Anomaly/wiki) | Writing packs, consuming buffers, the frame graph |
| [Settings and diagnostics](https://github.com/PhoenixTheSage/Anomaly/wiki/Settings-and-diagnostics) | Every option, debug views, known interactions, bug reports |
| [Docs/Compatibility.md](Docs/Compatibility.md) | Integration and migration rules for renderer plugins |
| [Docs/ShaderAPI.md](Docs/ShaderAPI.md) · [Docs/ShaderPacks.md](Docs/ShaderPacks.md) | Full API and pack contract |
| [Docs/ROADMAP.md](Docs/ROADMAP.md) · [Docs/Extensibility.md](Docs/Extensibility.md) | Planned work and open framework gaps |

## Bug reports

Open an issue with the **Show Status** and **Velocity Status** text, your GPU, driver version and `SpaceEngineers.log`.

## License

See [LICENSE](LICENSE).
