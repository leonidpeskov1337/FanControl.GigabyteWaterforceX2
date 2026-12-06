# FanControl.GigabyteWaterforceX2

FanControl plugin for the GIGABYTE AORUS WATERFORCE X II liquid coolers. It reads fan and pump RPM and controls both from FanControl, without GIGABYTE Control Center. Developed and tested on a 360 ICE (firmware 2.0). It targets the X II only.

## Why this plugin exists

Gigabyte's own software, GIGABYTE Control Center (GCC), is one of very few ways to control the X II's fans and pump, and in the author's experience it is in poor shape: it crashes constantly, and the author decided to stop running it. This plugin moves fan and pump control into FanControl, which most people already use for the rest of the case, so the cooler follows the same CPU-temperature curves and needs no vendor software running.

## How it looks

After the first start the plugin adds two control cards, paired with the cooler's RPM sensors, and seven ready-made curves. Pick a curve on each card, or switch a card to manual and set a value.

![FanControl with the Radiator Fan Target and Pump RPM Target cards and the seven Waterforce X II curves](docs/images/fancontrol-cards.png)

## What it does

- Registers fan and pump RPM sensors and two control sensors, paired to them: **Radiator Fan Target** and **Pump Preset**.
- Fan: 0 % stops the fans, otherwise 1000–2400 RPM (percent × 24).
- Pump: 0–100 % maps to 2500–3000 RPM. 0 % means 2500, never stopped.
- On first load a setup companion adds seven curves to FanControl (fans: Zero RPM, Quiet, Balanced, Turbo; pump: Quiet, Balanced, Turbo), pairs the sensors, selects fans Quiet / pump Balanced, and restarts FanControl once after backing up the profile.
- Zero RPM stops the fans below 65 °C and requests 1000 RPM from 65 °C.
- The CPU temperature is read from FanControl. A bad reading, CPU ≥ 85 °C or an RPM mismatch hands the cooler back to its native Turbo. On exit the original modes and curves are restored.

Details: [design](docs/design.md), [protocol](docs/protocol.md), [validation record](docs/validation.md).

## Support

| Device | VID:PID | Status |
|---|---|---|
| WATERFORCE X II 360 ICE, firmware 2.0 | `0414:7A5E` | RPM and controls, tested on one unit |
| Other X II sizes/firmware | `0414:7A5E` | RPM only; controls are not enabled |

**First-generation AORUS WATERFORCE X (`1044:7A4D`) is not supported here and this repository will not maintain it.** Use the original plugin by Breno Perucchi: [FanControl.GigabyteWaterforce](https://github.com/brenoperucchi/FanControl.GigabyteWaterforce).

Needs a FanControl build that loads .NET plugins (`IPlugin2`). Tested on version 287.

## Install

Releases are built by CI from every `feat:` and `fix:` change merged to `master`. See the [latest release](https://github.com/leonidpeskov1337/FanControl.GigabyteWaterforceX2/releases/latest).

**Option 1: copy the files.** Close FanControl, download `FanControl.GigabyteWaterforceX2-v<version>.zip` from the latest release and extract its contents into `<FanControl>\Plugins` (usually `C:\Program Files (x86)\FanControl\Plugins`). If you already have a `FanControl.GigabyteWaterforce.json` there, keep yours. Start FanControl.

**Option 2: one-shot script.** Run in an elevated PowerShell. It downloads the latest release, checks its SHA256, closes FanControl gracefully, backs up what it replaces to `%ProgramData%\FanControl.GigabyteWaterforce\backups`, copies the files (keeping an existing settings file), and restarts FanControl.

```powershell
irm https://github.com/leonidpeskov1337/FanControl.GigabyteWaterforceX2/releases/latest/download/Install-Plugin.ps1 | iex
```

While the repository is private, download `Install-Plugin.ps1` from the release page and run it with a token: `.\Install-Plugin.ps1 -Token <github token with repo read access>`. Other parameters: `-Version`, `-FanControlDirectory`, `-SourceZip`, `-NoRestart`.

Either way, FanControl restarts once on first start while the presets are created. Do not run GCC, RGB Fusion, SignalRGB or OpenRGB alongside it; the plugin refuses to take control if they are running.

`DiagnosticTool/Deploy-V2Plugin.ps1` and `Update-V2Plugin.ps1` are developer scripts for installing a locally built DLL.

## Contributing

`master` only accepts pull requests, squash-merged. The PR title (and every commit) must be a [conventional commit](https://www.conventionalcommits.org/): `feat:`, `fix:`, `docs:`, `refactor:`, `perf:`, `test:`, `build:`, `ci:`, `chore:`, `style:` or `revert:`, optionally with a scope.

| Merged title | Release |
|---|---|
| `feat: ...` | minor version bump, new release |
| `fix: ...` | patch bump, new release |
| `feat!: ...` or a `BREAKING CHANGE:` footer | major bump, new release |
| anything else | no release, no artifacts |

CI builds and tests on every PR (`Validation gate`). The release workflow on `master` tags `vX.Y.Z` and uploads the plugin zip, its checksum and the installer script.

## Build and test

.NET 9 SDK.

```powershell
dotnet build -c Release
dotnet test Tests/FanControl.GigabyteWaterforce.Tests.csproj -c Release
dotnet build DiagnosticTool/DiagnosticTool.csproj -c Release
dotnet build Bootstrap/FanControl.GigabyteWaterforce.Bootstrap.csproj -c Release
```

Output: `bin/Release/net9.0/`. Tests use mock transports and never touch the cooler. `lib/FanControl.Plugins.dll` is the host API; do not copy it into the FanControl directory.

## Diagnostics

Read-only CLI, safe to run while nothing else owns the cooler:

```powershell
dotnet run --project DiagnosticTool -c Release -- inspect
dotnet run --project DiagnosticTool -c Release -- monitor --samples 60 --log monitor.jsonl
dotnet run --project DiagnosticTool -c Release -- ipc-sensors --samples 5 --cpu-sensor /amdcpu/0/temperature/2
```

While the plugin owns the HID handle, use `ipc-sensors` (reads through FanControl) instead of `inspect`/`monitor`. `cpu-check` tests the CPU sensor without opening the cooler.

Live hardware scripts, all of which restore the original settings and refuse to run without an explicit switch: `Invoke-PluginTargetInterface.ps1` exercises the real plugin API, and `Invoke-V2HostScenarios.ps1` runs presets and manual controls inside the real FanControl.

## Credits and license

Started as a fork of [FanControl.GigabyteWaterforce](https://github.com/brenoperucchi/FanControl.GigabyteWaterforce) by Breno Perucchi, who wrote the original plugin for the first-generation AORUS WATERFORCE X and the HID approach it uses. That plugin is the place for first-generation coolers; its code has been removed from this repository, which targets only the X II.

The upstream README says MIT but the repository has no `LICENSE` file, so no license is confirmed for that code and none is added here. Confirm with the original author before redistributing.
