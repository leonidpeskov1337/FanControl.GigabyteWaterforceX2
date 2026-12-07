# FanControl.GigabyteWaterforceX2

FanControl plugin for the GIGABYTE AORUS WATERFORCE X II liquid coolers. It reads fan and pump RPM and controls both from FanControl, without GIGABYTE Control Center. Developed and tested on a 360 ICE (firmware 2.0). It targets the X II only.

## Why this plugin exists

Gigabyte's own software, GIGABYTE Control Center (GCC), is one of very few ways to control the X II's fans and pump, and in the author's experience it is in poor shape: it crashes constantly, and the author decided to stop running it. This plugin moves fan and pump control into FanControl, which most people already use for the rest of the case, so the cooler follows the same CPU-temperature curves and needs no vendor software running.

## How it looks

After the first start the plugin adds two control cards, paired with the cooler's RPM sensors, and seven ready-made curves. Pick a curve on each card, or switch a card to manual and set a value.

![FanControl with the Radiator Fan Target and Pump RPM Target cards and the seven Waterforce X II curves](docs/images/fancontrol-cards.png)

## What it does

- Reads fan and pump RPM and exposes two control cards, **Radiator Fan Target** and **Pump RPM Target**, paired with those RPM sensors.
- Adds seven ready-made curves on first start (see [Presets and controls](#presets-and-controls)); one automatic FanControl restart, after a profile backup.
- Takes the CPU temperature from FanControl. A bad reading, CPU ≥ 85 °C or an RPM mismatch hands the cooler back to its native Turbo; on exit the original modes and curves are restored.

Design, protocol notes and the test record: [design](docs/design.md), [protocol](docs/protocol.md), [validation](docs/validation.md).

## Install

Releases are built by CI from every `feat:` and `fix:` change merged to `master`. See the [latest release](https://github.com/leonidpeskov1337/FanControl.GigabyteWaterforceX2/releases/latest).

**Option 1: copy the files.** Close FanControl, download `FanControl.GigabyteWaterforceX2-v<version>.zip` from the latest release and extract its contents into `<FanControl>\Plugins` (usually `C:\Program Files (x86)\FanControl\Plugins`). If you already have a `FanControl.GigabyteWaterforce.json` there, keep yours. Start FanControl.

**Option 2: one-shot script.** Run in an elevated PowerShell. It downloads the latest release, checks its SHA256, closes FanControl gracefully, backs up what it replaces to `%ProgramData%\FanControl.GigabyteWaterforce\backups`, copies the files (keeping an existing settings file), and restarts FanControl.

```powershell
irm https://github.com/leonidpeskov1337/FanControl.GigabyteWaterforceX2/releases/latest/download/Install-Plugin.ps1 | iex
```

Script parameters: `-Version`, `-FanControlDirectory`, `-SourceZip`, `-NoRestart`.

Either way, FanControl restarts once on first start while the presets are created. Do not run GCC, RGB Fusion, SignalRGB or OpenRGB alongside it; the plugin refuses to take control if they are running.

`DiagnosticTool/Deploy-V2Plugin.ps1` and `Update-V2Plugin.ps1` are developer scripts for installing a locally built DLL.

## Presets and controls

The setup companion adds seven curves to FanControl's curve list, all named with the prefix `Waterforce X II /`. Values are requested RPM (the fans land within about ±100 RPM of them, see [Accuracy](#accuracy)) against CPU temperature, interpolated linearly between the points. This table is the only place the preset values are written in prose; a unit test fails if it drifts from the code (`Protocol/X2PresetPlan.cs`).

| Preset | 0 °C | 30 °C | 50 °C | 65 °C+ |
|---|---:|---:|---:|---:|
| Fans Zero RPM | stop | stop | stop | 1000 |
| Fans Quiet | 1000 | 1000 | 1000 | 1500 |
| Fans Balanced | 1200 | 1200 | 1400 | 1800 |
| Fans Turbo | 2300 | 2300 | 2300 | 2400 |
| Pump Quiet | 2500 | 2500 | 2650 | 2800 |
| Pump Balanced | 2500 | 2500 | 2500 | 3000 |
| Pump Turbo | 3000 | 3000 | 3000 | 3000 |

- **Zero RPM** is a step, not a curve: the fans stop below 65 °C and run at 1000 RPM from 65 °C.
- **Pump Quiet** is this project's own curve. The other pump and fan curves follow the reference curves of the Gigabyte presets as documented by [RigDeck](https://github.com/gabriellaines/rigdeck).
- The first start selects fans Quiet and pump Balanced.

For manual control, switch a card to manual:

| Card | 0 % | 100 % |
|---|---|---|
| Radiator Fan Target | fans stop | 2400 RPM ±100 (percent × 24, minimum running request 1000) |
| Pump RPM Target | 2500 RPM | 3000 RPM (never stopped; reads higher, see below) |

### Accuracy

Targets are requests, not exact speeds.

- **Fans:** expect the measured speed to settle within about ±100 RPM of the request at low and medium speeds. Gigabyte rates the fans at ±10 %, so at the top of the range the spread can reach about ±240 RPM.
- **Pump:** the reading runs higher than the request. With requests of 2500–2700 RPM the pump reported roughly 2900–3000 RPM. Treat the pump numbers as a relative setting, not an absolute speed; Gigabyte rates the pump at 2500–3000 RPM ±10 %.
- **Calibration (optional):** if your cooler reads consistently high or low, set `FanScale` and/or `PumpScale` in `FanControl.GigabyteWaterforce.json` (0.8–1.25, default 1.0). The plugin then requests `target / scale`.
  1. Note a few requested targets from FanControl's `log.txt` (lines like `Pump nominal target2650 RPM`).
  2. Read the settled RPM at the same time; scale = average reading ÷ requested target. Example: a request of 2650 that reads about 2830 gives `PumpScale` 1.07.
  3. Add `"PumpScale": 1.07` to the file and restart FanControl.

  The pump request cannot go below 2500 RPM, so a scale only corrects the pump above about 2675 RPM. It removes a steady offset, not the wobble between samples.
- The plugin checks a reading against the target with a tolerance of at least ±100 RPM for the fans, and flags a fault if the settled speed stops following the request.

## Support

| Device | VID:PID | Status |
|---|---|---|
| WATERFORCE X II 360 ICE, firmware 2.0 | `0414:7A5E` | RPM and controls, tested on one unit |
| Other X II sizes/firmware | `0414:7A5E` | RPM only; controls are not enabled |

**First-generation AORUS WATERFORCE X (`1044:7A4D`) is not supported here and this repository will not maintain it.** Use the original plugin by Breno Perucchi: [FanControl.GigabyteWaterforce](https://github.com/brenoperucchi/FanControl.GigabyteWaterforce).

Needs a FanControl build that loads .NET plugins (`IPlugin2`). Tested on version 287.

## For developers

### Build and test

.NET 9 SDK.

```powershell
dotnet build -c Release
dotnet test Tests/FanControl.GigabyteWaterforce.Tests.csproj -c Release
dotnet build DiagnosticTool/DiagnosticTool.csproj -c Release
dotnet build Bootstrap/FanControl.GigabyteWaterforce.Bootstrap.csproj -c Release
```

Output: `bin/Release/net9.0/`. Tests use mock transports and never touch the cooler. `lib/FanControl.Plugins.dll` is the host API; do not copy it into the FanControl directory.

### Diagnostics

Read-only CLI, safe to run while nothing else owns the cooler:

```powershell
dotnet run --project DiagnosticTool -c Release -- inspect
dotnet run --project DiagnosticTool -c Release -- monitor --samples 60 --log monitor.jsonl
dotnet run --project DiagnosticTool -c Release -- ipc-sensors --samples 5 --cpu-sensor /amdcpu/0/temperature/2
```

While the plugin owns the HID handle, use `ipc-sensors` (reads through FanControl) instead of `inspect`/`monitor`. `cpu-check` tests the CPU sensor without opening the cooler.

Live hardware scripts, all of which restore the original settings and refuse to run without an explicit switch: `Invoke-PluginTargetInterface.ps1` exercises the real plugin API, and `Invoke-V2HostScenarios.ps1` runs presets and manual controls inside the real FanControl.

### Contributing

`master` only accepts pull requests, squash-merged. The PR title (and every commit) must be a [conventional commit](https://www.conventionalcommits.org/): `feat:`, `fix:`, `docs:`, `refactor:`, `perf:`, `test:`, `build:`, `ci:`, `chore:`, `style:` or `revert:`, optionally with a scope.

| Merged title | Release |
|---|---|
| `feat: ...` | minor version bump, new release |
| `fix: ...` | patch bump, new release |
| `feat!: ...` or a `BREAKING CHANGE:` footer | major bump, new release |
| anything else | no release, no artifacts |

CI builds and tests on every PR (`Validation gate`). The release workflow on `master` tags `vX.Y.Z` and uploads the plugin zip, its checksum and the installer script.

## Credits

- **[Breno Perucchi](https://github.com/brenoperucchi)**: wrote [FanControl.GigabyteWaterforce](https://github.com/brenoperucchi/FanControl.GigabyteWaterforce), the original plugin for the first-generation AORUS WATERFORCE X. This project started as a fork of it and keeps its HID approach and plugin structure. Use that plugin for first-generation coolers.
- **[RigDeck](https://github.com/gabriellaines/rigdeck)** (gabriellaines): the X II report layout, command set and the reference preset curves.
- **[aorus-waterforce-x2-linux](https://github.com/kiwi1005/aorus-waterforce-x2-linux)** (kiwi1005): the firmware 2.x layout.
- **[SignalRGB](https://gitlab.com/signalrgb/signal-plugins/-/merge_requests/1258) X II plugin**: the custom-mode and flat-curve write sequence.
- **[OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB/-/merge_requests/3224) X II support**: confirmation of the device identity and report sizes.
- **[FanControl](https://github.com/Rem0o/FanControl.Releases)** (Rem0o): the host application and plugin API.
- **[FanControl.DataServer](https://github.com/JesusRomero77/FanControl.DataServer)** (JesusRomero77): showed the public read-only IPC used to read the CPU temperature.
- **[HidSharp](https://www.zer7.com/software/hidsharp)**: USB HID access.
- **[Claude](https://claude.com/claude-code)** (Anthropic): helped develop this plugin.

The protocol facts were taken from these projects and checked on hardware; the code here is an independent implementation, not a copy of any of them.

## License

[MIT](LICENSE). The software is provided as is, without any warranty: there is no guarantee that it works on your hardware or keeps it cool. It controls a CPU cooler and has been tested on one unit only, so you use it at your own risk and should keep an eye on your temperatures. This project is not affiliated with or endorsed by GIGABYTE.

Third-party components, such as HidSharp and the FanControl plugin API library, keep their own licenses.
