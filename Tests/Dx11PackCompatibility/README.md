# DX11 pack compatibility regression

Build Anomaly and Prism.SSGI in Debug first. Run:

```powershell
dotnet run --project Tests/Dx11PackCompatibility/Dx11PackCompatibility.csproj -f net10.0 -- net10.0 uploads
dotnet run --project Tests/Dx11PackCompatibility/Dx11PackCompatibility.csproj -f net10.0 -- net10.0 snapshot
dotnet run --project Tests/Dx11PackCompatibility/Dx11PackCompatibility.csproj -f net10.0 -- net10.0 portable
dotnet build Tests/Dx11PackCompatibility/Dx11PackCompatibility.csproj -f net48
./Tests/Dx11PackCompatibility/bin/Debug/net48/Dx11PackCompatibility.exe net48 uploads
```

The fixture loads the actual Anomaly assembly, which holds both the
renderer-neutral facades and the DX11 framework (`Dx11*` implementation types,
reached through `Dx11Call`). It suppresses only Keen's `MyRender11` static
game/platform bootstrap in an in-memory copy, sets a real D3D11 hardware device,
checks the installed Keen `ISrvBindable` contract, and reads uploaded RGBA pixels
through shader t7. It verifies upload retirement, deferred lifetime callbacks,
and suppression of the duplicate guest SVGF chain on DX11. Snapshot and portable
modes cover captured pack source generations and the device-free portable pass
context. No game install, source configuration, or player settings are changed.
Full in-world effect visibility remains a separate check.
