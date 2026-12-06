# Manual targets and named presets

Status (2026-12-06): the V2 runtime and automatic setup are implemented locally and pass mock tests; hardware groups for pump 2500/3000, fan preload and fan stop/restart passed (see CURRENT-STATE.md). The V2 build is **not installed**, and actual-plugin and first-load setup tests through FanControl are still pending. The existing live control behavior and fault latch are unchanged. Run from the repository:

```powershell
dotnet run --project DiagnosticTool -c Release -- preset-plan
```

This operation returns before file logging, CPU IPC or HID discovery. It cannot change a control or the FanControl configuration. `Protocol/X2PresetPlan.cs` holds the independent data model and interpolation. It is not connected to the transport or runtime coordinator.

## Requested UI

Manual on: use a bounded target request. Manual off: choose a named preset through FanControl's existing curve selector. The public plugin SDK exposes `Set(0..100)` and `Reset()`; it does not expose a custom dropdown or the card's Manual state. A plugin receives the same percentage callback for both a slider and a selected curve. Named curves would be shared FanControl configuration entries, prefixed `Fans -` and `Pump -`, rather than a new per-card menu supplied by the DLL.

Updated user requirement: create all presets and pair sensors automatically during setup/loading, with no manual card configuration or curve creation. Automatic profile preparation is implemented in `Setup/X2ProfileSetup.cs`. Sensor mapping has been applied; the full preset profile remains a non-installable draft pending a verified runtime. The public sensor container has no curve-creation API, so setup must run before profile loading; rewriting a live profile from `Load` risks being overwritten by FanControl's in-memory state. Do not silently reload a profile to replay active cooling requests.

The X II pairing IDs have been corrected in source. Read-only inspection of installed V287's managed metadata confirms the host builds a speed sensor identifier as `plugin.Name + "/" + sensor.Id`, while taking `PairedFanSensorId` verbatim. The correct X II pairing IDs are therefore `GigabyteWaterforce/GigabyteWaterforce/FanRpm` and `GigabyteWaterforce/GigabyteWaterforce/PumpRpm`, matching the previously captured IPC identifiers. Raw sensor/control IDs are unchanged, preserving existing saved manual pairings. A load-registration regression check resolves each X II control to exactly one registered RPM sensor. This source fix has not been installed or observed in a fresh live profile yet; first-generation pairing behavior is unchanged.

Do not overwrite an old profile backup to add curves. Preserve the active profile and any in-memory edits before a merge. The installed V287 serialization models and interface deserialization maps have now been inspected read-only: graph points are invariant strings such as`"0,41.666666666666664"`, and trigger curves have separate load/idle thresholds and outputs. A research-only harness read the generated draft using the installed host's reader and confirmed one trigger plus six graph presets; target points, CPU source, thresholds and response settings survived a round trip. This is model-level compatibility, not a live application/preset-control test.

```powershell
dotnet run --project DiagnosticTool -c Release -- setup-preview --input-profile <saved-profile.json> --output-draft <new-draft.json> --cpu-sensor /amdcpu/0/temperature/2
```

The draft is deliberately wrapped with`Installable:false` and required contract`X2TargetRpmV2`; it is not a FanControl import file. Its future percent mapping (fanRPM/24, pump(RPM-2500)/5) differs from installed V1, so it must not be loaded with that DLL. No artificial physical calibration is generated. Setup preserves unrelated fields/cards/curves, rejects duplicate or conflicting managed names, runs idempotently and keeps both Waterforce controls off. V2 preparation clears only those cards' incompatible old calibration/offset/ramp settings. Curve names are prefixed`Waterforce X II /` to avoid unrelated user names. Automatic startup/deployment of this draft remains blocked by runtime verification.

The host's initial trigger comparison is strict`>`. The generated threshold uses the preceding representable double below65, so the float CPU source is off for every value below65°C and on at exactly65°C. This has boundary regression tests; actual stop/restart response and a CPU-loss watchdog still require hardware verification.

## Nominal targets

| Preset | 0°C | 30°C | 50°C | 65°C and above |
|---|---:|---:|---:|---:|
| Fans - Zero RPM | Stop | Stop | Stop | 1000 |
| Fans - Quiet | 1000 | 1000 | 1000 | 1500 |
| Fans - Balanced | 1200 | 1200 | 1400 | 1800 |
| Fans - Turbo | 2300 | 2300 | 2300 | 2400 |
| Pump - Quiet | 2500 | 2500 | 2650 | 2800 |
| Pump - Balanced | 2500 | 2500 | 2500 | 3000 |
| Pump - Turbo | 3000 | 3000 | 3000 | 3000 |

Units are requested RPM, with linear interpolation between temperatures except the Zero RPM preset. Fan Zero RPM is an exact step: below65°C requests stop; at65°C and above requests1000 RPM. It has no additional hysteresis or rising ramp. Pump Quiet (formerly Low Speed) has proposed intermediate points and is not a manufacturer mode. The other Quiet/Balanced/Turbo points are protocol-reference facts from [RigDeck's X II protocol documentation](https://github.com/gabriellaines/rigdeck/blob/b9a89b3d8a141922c54b4ba6de3eaae1bcf980e6/docs/protocols/aorus-waterforce-x2.md). The pinned checkout and source location are recorded in `waterforce-x2-development.md`. No GPL implementation was copied or translated.

The Zero RPM row expresses a host-managed fan stop/restart selection, not a four-point zero-RPM curve or proof of a built-in hardware65°C threshold. It is not an unattended safety policy: CPU monitoring, over-temperature override, restart verification and behavior on lost telemetry must be designed and tested before enabling stop. The preview rejects invalid CPU samples even for a flat/stopped preset. The requested1000 RPM above65°C may also need a separately documented emergency override at higher temperatures; none is silently introduced by this model.

Manual pump targets must stay in 2500..3000; Pump Quiet stays in 2500..2800. No request may stop the pump. Fan requests must not exceed 2400; zero means a separate fan-stop mode. A continuous 1..999-RPM spinning range is not established by prior tests. The currently validated running request floor remains 1000. Nominal requested bounds must be kept separate from measured RPM tolerance; an exact 2500-RPM measured floor cannot be guaranteed by commanding 2500.

## Evidence and remaining work

The reference confirms fan E5 Zero RPM and the existing fan E6 layout. Its driver explicitly exposes only Balanced/Turbo pump modes. SignalRGB MR1258 (pinned in the development notes) explicitly sends pump Customized E5 during Initialize and writes pump E6 in its speed loop. This is a source-backed candidate sequence, not evidence that this ICE firmware accepts continuous2500..3000 targets. A stored inactive pump curve alone also does not establish behavior. The separately approved [single2800 prerequisite probe](waterforce-x2-pump2800-probe.md) confirmed mode and curve readback but failed its measured speed-response criterion. Original settings/settled RPM and normal monitoring were verified afterward; there was no retry. Ordinary runtime restrictions on pump E6/Customized, all Zero RPM, E0 and B6 remain intact. Later distinct-target tests (3000 and 2500 RPM) passed on hardware, so pump Customized targets are verified in short runs; the full preset runtime through FanControl remains undeployed and untested.

GCC is uninstalled and must remain absent. Native temperature-dependent presets rely on host telemetry in the protocol reference; no E0 is sent by this plugin. Software curves driven by FanControl's CPU sensor are the intended route for temperature response, conditional on validated pump target control and a reliable fan transition.

The installed build's actual API test and conditional deployment passed on December 6, but a subsequent user slider entry at 00:38:33 reported fan907/pump2963 and triggered the 950-RPM floor. Original modified settings were restored/read back and **both controls latched off**. This explains the unresponsive sliders. The 907 value is a logger observation, not a new raw-report fixture. Previous 947, 910 and 885 transition observations remain failures under their original scopes. A successful attended test does not establish reliable everyday entry into Customized mode.

Before enabling these features: resolve the runtime transition/fault behavior with synthetic regression tests and a newly reviewed physical test; establish a pump control sequence from stronger evidence; implement a fan-stop watchdog and restart/rollback path; confirm the host's graph-curve schema; then build and review a specific bounded test harness. Existing completed approvals do not authorize a new pump-curve or fan-stop experiment. No new cooling writes, automatic rearm, installation or FanControl profile changes were performed for this proposal.

## Automatic sensor mapping applied

On December6 at12:24 local time FanControl was not running. Its saved profile still predated the new cards. A separately prepared V1-compatible mapping profile was verified with the installed host's reader and applied with an exact-hash atomic replacement and full original-profile backup. This added the two paired Waterforce cards, both disabled/manual off, without adding any V2 presets or changing the installed DLL. FanControl was started normally for read-only monitoring; callbacks have no active demand to replay. The old process's907 fault is historical; the current instance starts with the controls off.

Native UI inspection verified both cards automatically paired and showing approximately1040 fan/2940 pump RPM, no manual pairing. Independent IPC after the setup helper completed returned fan1056/pump2929 RPM and CPU45.88°C. Startup IPC had one65.75°C CPU reception; this setup was read-only and did not apply a cooling-test preflight claim. Sensor pairing does not establish that the previously unreliable manual transition has been fixed. The user should not be told the new preset/runtime features are installed.

Backup:`.research/deployment-backups/automatic-mapping-20261206T102405292Z/`. Original profile SHA256:`8394F9CF14B7544393048E4114509348982A2CC99E8C329CD373344691DA8B5F`; applied profile:`A8DFC8C4C5DB7E9F38FF446E64DEB6266E184B656AAB180C39A15586F086A1D5`. State:`.research/captures/automatic-sensor-mapping-state.json`, phase`mapping-applied-monitoring-verified`. The older statement of no profile changes applies to the initial proposal only. The later mapping-only application is recorded here explicitly.

Windows PowerShell5.1 initially refused to execute local scripts (no profile changed). The already available PowerShell7 runtime executed the reviewed helper with elevation. No execution policy or persistent security setting was changed. No manual configuration action was required.

## Offline validation

On 2026-12-06 the plugin and DiagnosticTool Release builds completed with zero warnings/errors; all254 mock tests pass after the threshold, pairing, profile preparation and isolated probe work. New tests reject nonfinite/invalid CPU temperatures, check interpolated pump bounds over0..125°C, verify64.999/65/65.001°C stop/restart boundaries, verify idempotence/preservation/conflict rejection, and ensure each X II control's pairing ID matches exactly one host-prefixed speed sensor. Probe tests use synthetic telemetry only. The CLI preview executed successfully and its output is saved in `waterforce-x2-preset-plan.json`. Full preset drafts also passed the installed host-reader round trip; live pairing-only setup passed native UI and IPC verification. None of these checks proves fan stop or variable pump control on hardware.
