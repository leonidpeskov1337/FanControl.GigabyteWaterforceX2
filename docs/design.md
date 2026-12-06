# Design

## Components

| Path | Role |
|---|---|
| `GigabyteWaterforcePlugin.cs`, `WaterforceX2Device.cs`, `Sensors/` | FanControl `IPlugin2`: discovery, RPM sensors, control sensors |
| `Protocol/`, `Transport/` | Report encoding and validation; HID session with serialized I/O |
| `Runtime/` | Target governor (`X2TargetCoordinator`), baseline store, options, known-controller guard |
| `Telemetry/` | CPU temperature from FanControl's IPC, host sensor schedule |
| `Setup/`, `Bootstrap/` | Profile preparation and the one-shot companion that restarts FanControl |
| `DiagnosticTool/` | Read-only CLI plus the scripts that deploy and test against the real host |
| `Tests/` | Mock tests; they never open the cooler |

All HID traffic runs on one worker thread. FanControl's `Set` and `Reset` callbacks only post a request.

## Controls

Two control sensors, paired to the RPM sensors by host-prefixed ids (`GigabyteWaterforce/GigabyteWaterforce/FanRpm` and `.../PumpRpm`; the host prepends the plugin name to sensor ids but takes `PairedFanSensorId` verbatim).

- `X2FanTarget`: percent × 24 = requested RPM, quantized to 25 RPM, so 100 % = 2400. 0 % selects the cooler's ZeroRPM mode (fans stop). Nonzero requests are clamped to 1000..2400.
- `X2PumpPreset`: RPM = 2500 + percent × 5, so 0 % = 2500 and 100 % = 3000. The pump is never stopped.

Fan changes write the `E6` curve first, then `E5` Customized, and later changes stay in Customized. Pump runs in Customized with a flat curve at the requested RPM.

## Presets

Created in FanControl's curve list by the setup companion, named with the `Waterforce X II /` prefix. Values are requested RPM against CPU temperature, interpolated linearly.

| Preset | 0 °C | 30 °C | 50 °C | 65 °C+ |
|---|---:|---:|---:|---:|
| Fans Zero RPM | stop | stop | stop | 1000 |
| Fans Quiet | 1000 | 1000 | 1000 | 1500 |
| Fans Balanced | 1200 | 1200 | 1400 | 1800 |
| Fans Turbo | 2300 | 2300 | 2300 | 2400 |
| Pump Quiet | 2500 | 2500 | 2650 | 2800 |
| Pump Balanced | 2500 | 2500 | 2500 | 3000 |
| Pump Turbo | 3000 | 3000 | 3000 | 3000 |

Zero RPM is a step, not a curve: below 65 °C stop, at 65 °C and above 1000 RPM. The generated trigger threshold is the double just below 65 so that the host's strict `>` comparison switches exactly at 65. Pump Quiet is this project's own curve, not a Gigabyte preset; the others follow the RigDeck reference curves. The data lives in `Protocol/X2PresetPlan.cs`.

## Safety model

- CPU temperature comes from FanControl through its public IPC. A missing, stale (unchanged for 10 s) or invalid reading counts as a fault.
- On a fault, on CPU ≥ 85 °C, on an unexpected mode change, or on an RPM that does not match the request, the governor releases to the cooler's native Turbo and latches until restart.
- Fan RPM below 750 while running is a fault, except during a 20 s grace after the plugin first touches the fan (spin-up after a stop).
- Every request carries a revision; a request that was superseded while the CPU was being read is dropped, not written stale.
- Known competing controllers (GCC, `AorusLcdService`, RGB Fusion, SignalRGB, OpenRGB) stop the plugin from taking control.
- Only the reviewed model/firmware (ICE, model 1, firmware 2.0) gets controls. Anything else is monitoring only.
- No `E0`, no `B6`, no firmware, RGB or LCD commands.

### Restoring the original settings

On release or FanControl exit the plugin restores the modes and curves it found at startup. Because FanControl closes its IPC pipe before plugins are disposed, the CPU read at shutdown can fail; the plugin then uses a reading taken in the last 5 s if it was below 60 °C. Without one it falls back to Turbo.

To survive a fallback or a crash, `X2BaselineStore` saves the first non-leftover configuration to `%ProgramData%\FanControl.GigabyteWaterforce\x2-baseline.json`. If the next start finds Turbo, Customized or ZeroRPM left over and the stored baseline has the same identity, the baseline is used as the restore target. Deleting that file makes the plugin treat whatever it finds as the original.

## Configuration

`FanControl.GigabyteWaterforce.json` next to the plugin DLL. Missing or malformed means monitoring only.

| Key | Meaning |
|---|---|
| `EnableExperimentalX2Controls` | register the two control sensors |
| `ControlContract` | `X2TargetRpmV2` (current governor) |
| `CpuSensorId` | `auto`, or a FanControl sensor id such as `/amdcpu/0/temperature/2` |
| `HostDirectory` | FanControl install directory, if not the default |
| `SetupSchemaVersion` | 0 on first install; the companion advances it |

## Automatic setup

FanControl keeps its profile in memory and rewrites it on exit, and the plugin API cannot create curves. `Setup/X2AutomaticSetup.cs` therefore starts the helper from `Plugins\GigabyteWaterforce.Setup\`. The helper waits for FanControl to exit gracefully, backs up the profile, adds the seven curves and the sensor pairing (both controls off, fans Quiet and pump Balanced selected), writes `setup-result.json`, and starts FanControl once. Existing cards and curves are preserved, name conflicts abort, and a second run changes nothing.

## Decisions worth remembering

- Software curves driven by FanControl's CPU sensor, not the cooler's own temperature curves, because feeding the cooler its own temperature needs `E0`, which is deliberately never sent.
- Pump 0 % maps to 2500 RPM instead of "off" because a stopped pump with a CPU under load is the worst failure available.
- Scenario tests drive the saved profile and restart FanControl instead of clicking its UI, because an elevated FanControl ignores input from a non-elevated process.
