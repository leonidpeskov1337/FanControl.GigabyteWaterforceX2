# Design

How the plugin is put together and why. For the protocol it speaks see [protocol.md](protocol.md); for what has been tested see [validation.md](validation.md). The preset values are in the [README](../README.md#presets-and-controls).

**Contents:** [Overview](#overview) · [Controls](#controls) · [Safety](#safety) · [Restoring settings](#restoring-the-original-settings) · [Automatic setup](#automatic-setup) · [Configuration](#configuration) · [Decisions](#decisions)

## Overview

```
FanControl ──Set/Reset──▶ plugin (posts a request)
    ▲                          │
    │ CPU temperature (IPC)    ▼
    └──────────────── X2TargetCoordinator ──HID──▶ cooler
                         one worker thread, owns all I/O
```

| Path | Role |
|---|---|
| `GigabyteWaterforcePlugin.cs`, `WaterforceX2Device.cs`, `Sensors/` | FanControl `IPlugin2`: discovery, RPM sensors, control sensors |
| `Protocol/`, `Transport/` | Report encoding and validation; HID session |
| `Runtime/` | The target governor (`X2TargetCoordinator`), baseline store, options, competing-controller guard |
| `Telemetry/` | CPU temperature from FanControl's IPC |
| `Setup/`, `Bootstrap/` | Profile preparation and the helper that restarts FanControl |
| `DiagnosticTool/` | Read-only CLI and the scripts that test against the real host |
| `Tests/` | Mock tests; they never open the cooler |

FanControl's `Set` and `Reset` callbacks only post a request. All HID traffic happens on a single worker thread.

## Controls

Two control sensors, each paired with an RPM sensor. The paired ids are host-prefixed (`GigabyteWaterforce/GigabyteWaterforce/FanRpm`, `.../PumpRpm`) because the host prepends the plugin name to sensor ids but takes `PairedFanSensorId` verbatim.

| Control | Id | Percent → request |
|---|---|---|
| Radiator Fan Target | `X2FanTarget` | percent × 24 = RPM, in steps of 25. 0 % selects the cooler's ZeroRPM mode (fans stop); any other request is clamped to 1000–2400 |
| Pump RPM Target | `X2PumpPreset` | 2500 + percent × 5 = RPM. Never stops the pump |

How a request reaches the cooler:

1. Fan: write the `E6` curve first, then `E5` Customized. Later changes stay in Customized. Writing the curve first is what avoids the fan dip seen when entering Customized from Quiet.
2. Pump: Customized mode with a flat curve at the requested RPM.

## Safety

| Condition | Response |
|---|---|
| CPU reading missing, invalid, or unchanged for 10 s | fault |
| CPU ≥ 85 °C | fault |
| Mode changed behind the plugin's back, or RPM does not follow the request | fault |
| Fan below 750 RPM for 10 consecutive samples while running, outside the 20 s grace after the plugin first touches the fan (spin-up after a stop) | fault (recoverable) |
| Settled RPM stops following the target for 10 consecutive samples, or does not reach it within 20 s | fault (recoverable) |
| Pump outside 2250–3300 RPM, or fan above 2640 RPM, for 10 consecutive samples | fault (recoverable) |
| The cooler does not answer a command or query in time | fault (recoverable); after 5 missed polls in a row the plugin reconnects and stays off |
| GCC, `AorusLcdService`, RGB Fusion, SignalRGB or OpenRGB running | plugin does not take control |
| Model or firmware other than the reviewed ICE, model 1, firmware 2.0 | monitoring only |

A fault releases the cooler to its native Turbo. Most faults latch until FanControl restarts. Those marked recoverable (a transient RPM report) clear themselves: after 60 s, with the CPU below 60 °C and no competing controller, the plugin puts the original modes and curves back and accepts requests again. After three recoveries within an hour it stays latched. If Turbo could not be confirmed at the time of the fault, it is repeated until it reads back. Readings must stay bad for about 10 s because the cooler returns short bursts of false values (see [validation](validation.md)), so a real fan or pump failure is acted on that much later; the 85 °C CPU guard is immediate. The fault message includes the RPM values that caused it and the last 12 fan/pump samples, oldest first.

To limit curve rewrites, which can briefly dip the fan, a change is written only if it moves the target by 50 RPM or more and the previous write was at least 5 s ago. Zero transitions and the range ends (fan 1000 and 2400, pump 2500 and 3000) are always written. A request that was superseded while the CPU was being read is dropped instead of written stale.

The plugin never sends `E0`, `B6`, or any firmware, RGB or LCD command.

## Restoring the original settings

On release or FanControl exit the plugin puts back the modes and curves it found at startup.

- **Shutdown CPU read.** FanControl closes its IPC pipe before it disposes plugins, so the final CPU read can fail. The plugin then accepts a reading from the last 5 s if it was below 60 °C; with none it falls back to Turbo.
- **Baseline file.** `X2BaselineStore` saves the first clean configuration to `%ProgramData%\FanControl.GigabyteWaterforce\x2-baseline.json`. If the next start finds Turbo, Customized or ZeroRPM left over and the file has the same identity, the file is used as the restore target. Delete it to make the plugin treat whatever it finds as the original.

## Automatic setup

The plugin API cannot create curves, and FanControl rewrites its profile from memory on exit, so the plugin cannot edit the profile while FanControl runs. Instead:

1. On first load `Setup/X2AutomaticSetup.cs` starts the helper from `Plugins\GigabyteWaterforce.Setup\`.
2. The helper waits for FanControl to exit gracefully and backs up the profile.
3. It adds the seven curves and the sensor pairing (both controls off, fans Quiet and pump Balanced selected).
4. It writes `setup-result.json` and starts FanControl once.

Existing cards and curves are kept, a name conflict aborts, and running it again changes nothing.

## Configuration

`FanControl.GigabyteWaterforce.json` next to the plugin DLL. A missing or malformed file means monitoring only.

| Key | Meaning |
|---|---|
| `EnableExperimentalX2Controls` | register the two control sensors |
| `ControlContract` | `X2TargetRpmV2`, the current governor |
| `CpuSensorId` | `auto`, or a FanControl sensor id such as `/amdcpu/0/temperature/2` |
| `HostDirectory` | FanControl install directory, if not the default |
| `SetupSchemaVersion` | 0 on first install; the helper advances it |
| `FanScale`, `PumpScale` | optional, 0.8–1.25, default 1.0. Measured RPM divided by requested RPM on this cooler; the plugin asks for `target / scale` so the reading lands on the target. Requests stay inside 1000–2400 (fan) and 2500–3000 (pump). Anything outside 0.8–1.25 disables the controls, like any invalid option |

## Decisions

- **Software curves, not the cooler's own.** Feeding the cooler its own temperature needs `E0`, which is deliberately never sent. FanControl's CPU sensor drives the curves instead.
- **Pump 0 % is 2500 RPM, not off.** A stopped pump under CPU load is the worst failure available.
- **Scenario tests edit the saved profile and restart FanControl** instead of clicking its UI, because an elevated FanControl ignores input from a non-elevated process.
