# FanControl.GigabyteWaterforceX2

FanControl plugin for the **GIGABYTE AORUS WATERFORCE X II** liquid coolers (developed and tested on the 360 ICE, firmware 2.0), with the first-generation WATERFORCE X path kept from the original plugin. It reads fan and pump RPM and controls the cooler from FanControl without GIGABYTE Control Center running.

## Status

- **Automatic setup:** on first load the plugin creates seven presets in FanControl's curve list (fans: Zero RPM, Quiet, Balanced, Turbo; pump: Quiet, Balanced, Turbo), pairs both RPM sensors and selects fans Quiet / pump Balanced. Setup needs one automatic FanControl restart and backs up the profile first.
- **Control:** manual sliders and presets work through FanControl's normal Control cards. Fan 0% stops the fans; pump 0% requests 2500 RPM and never stops the pump. Zero RPM stops the fans below 65 °C and requests 1000 RPM at 65 °C and above.
- **Safety:** CPU temperature comes from FanControl; missing, stale or hot readings fall back to native Turbo, and the original cooler settings are restored when FanControl exits.
- **Verified on one cooler** (360 ICE, firmware 2.0) in short hardware tests. Not verified: other X II sizes, the first-generation model after these changes, sleep/resume, USB unplug and long-duration runs. See [CURRENT-STATE.md](CURRENT-STATE.md) for the detailed test record and open items.

## Credits and license

This project started as a fork of [FanControl.GigabyteWaterforce](https://github.com/brenoperucchi/FanControl.GigabyteWaterforce) by **Breno Perucchi**, who wrote the original plugin for the first-generation AORUS WATERFORCE X coolers and the HID approach it is built on. It has since grown into a separate project focused on the X II, and the original author's work remains the foundation of the first-generation code path.

The upstream README says MIT, but the upstream repository contains no `LICENSE` file, so no license has been confirmed for that code. This repository does not add one on the original author's behalf; confirmation from the original author is needed before redistributing.

## Device support

| Device | VID:PID | Sensors | Controls |
|---|---|---|---|
| WATERFORCE X240 / X280 / X360 | `1044:7A4D` | Existing RPM and liquid temperature layout | Existing fan RPM curve and pump mode layout; see legacy note below |
| WATERFORCE X II 240 / 360I (ICE) / 360 | `0414:7A5E` | Fan/pump RPM; no liquid-temperature sensor | Opt-in ICE firmware2.0 fan target/pump presets; default monitoring only |

The local X II ICE unit reports firmware **2.0**, model code **1**, raw fan quantity **2**, HID name `Castor3`, usage `0000:0002`, input/output/feature lengths **256/6144/0**. Firmware/model queries, 30 continuous read-only samples, one approved 1200-RPM fan test, and pump Turbo/Balanced switching with successful restoration have been exercised on this unit. [Hardware results](docs/waterforce-x2-hardware-results.md) include fan/pump live samples and post-restoration observations. Other variants are identified by documented model codes but have not been tested here.

X II status reports contain 24-bit little-endian RPM at bytes 2..4 and 5..7. Bytes 8..11 are unknown. No measured coolant temperature is established, so this generation never registers a liquid-temperature sensor or interprets those bytes as PWM duty.

**Legacy note:** first-generation identity, sensor IDs, parsing offsets, fan command layout, percentage mapping and E5 pump mode pair remain separate from X II. The old recurring `B6` flash save was removed from normal updates. Pump behavior without that save needs first-generation hardware regression testing; do not describe backward compatibility as physically validated. Reset stops overrides; autonomous firmware fallback is not proven.

## Build and tests

The plugin targets `net9.0` and uses HidSharp **2.1.0** and the bundled `lib/FanControl.Plugins.dll`. It requires a compatible modern .NET FanControl host implementing IPlugin2; the .NET Framework edition is not compatible. The locally installed FanControl **287** uses .NET **10** and has loaded our approved monitoring-only build. Older FanControl version numbers have not been verified.

```powershell
dotnet restore FanControl.GigabyteWaterforce.csproj
dotnet build -c Release
dotnet test Tests/FanControl.GigabyteWaterforce.Tests.csproj -c Release
dotnet build DiagnosticTool/DiagnosticTool.csproj -c Release
```

Install the official .NET 9 SDK to reproduce the current target. .NET 9 reached end of support on November 10, 2026; this branch preserves the requested target rather than silently changing host compatibility. The standalone diagnostic rolls forward to the latest installed runtime because optional FanControl IPC must use the installed host's runtime generation. The local .NET 10 runtime is already present.

Output: `bin/Release/net9.0/FanControl.GigabyteWaterforce.dll` and `HidSharp.dll`. Tests use fake transports and never enumerate or open the physical cooler. Captured fixtures and synthetic legacy fixtures are labeled separately.

## Read-only diagnostics

The previous automatic pump-test program is preserved as `DiagnosticTool/legacy/Program.cs.disabled` and is not compiled. The new CLI defaults to information queries only.

```powershell
dotnet run --project DiagnosticTool -c Release -- inspect --log DiagnosticTool/inspect.jsonl
dotnet run --project DiagnosticTool -c Release -- monitor --samples 60 --interval-ms 1000 --log DiagnosticTool/monitor.jsonl
```

Use `--samples 0` for continuous logging and Ctrl+C to stop. After a disconnect, monitoring reopens the device and rereads firmware/configuration. It never restores overrides on reconnect. Reports, timestamps, identity, modes, RPM, configuration, unknown status bytes and errors are recorded in JSONL. Logs are local ignored artifacts; the Phase 1 and initial read-only query logs are preserved separately.

Optional genuine CPU readings from **FanControl 287's read-only IPC**, without a second hardware driver:

```powershell
dotnet run --project DiagnosticTool -c Release -- monitor --samples 30 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl' --log DiagnosticTool/with-cpu.jsonl
```

The sensor ID above was observed on this computer; choose the correct CPU sensor explicitly elsewhere. IPC has no hardware-acquisition timestamp. The adapter checks HasValue and rejects invalid data, failed RPCs, and an unchanged CPU temperature/clock/load/power snapshot after 10 seconds. Reception time alone does not establish hardware freshness. Background-service/UI transitions still require validation. No `E0` is transmitted by the plugin or monitor.

## Experimental controls and approval

[Protocol, evidence and acceptance matrix](docs/waterforce-x2-development.md) distinguish local observations, external captures, GCC analysis and unverified assumptions. [The bounded fan-test proposal](docs/waterforce-x2-live-test.md) specifies commands, monitoring, abort criteria and rollback.

Offline-tested candidates are a constant fan RPM curve and genuine pump Balanced/Turbo presets. FixedRPM and ZeroRPM are rejected; pump custom-curve transmission is blocked. The ICE fan target mapping 1000..2400 is a normalized RPM request, not a calibrated physical PWM percentage. The 1000/1200-RPM fan points and earlier pump Balanced/Turbo response completed physical testing. After GCC was uninstalled, a separately approved 1500-RPM fan test also passed with restored settings and settled RPM. Earlier failed1500 trials remain documented. The later2000 point passed;2400 aborted at947 RPM and the combined pump phase was skipped; a separately approved GCC-free pump-only test subsequently passed Turbo/Balanced response and restoration. Full range and continuous integration remain unverified.

The session is read-only by default. Its explicit test mode only permits validated fan curves and documented E5 modes, with write deduplication, 25-RPM quantization, a one-second minimum change interval, and no automatic retry after a partial write. There is no flash-save API. `E0` serializers for firmware 1.x/2.x and a 1.5-second scheduling policy are mocked only; the physical transport refuses E0, B6, firmware, LCD and RGB operations.

The fan-test CLI prints a plan unless its live-approval flag is supplied. Its approved single-point test confirmed a short runtime fan response without B6/E0; full range and continuous operation remain unverified. A separate [pump-mode test proposal](docs/waterforce-x2-pump-test.md) and `pump-test` CLI were separately approved and exercised; without `--approve-live-pump-test`, that operation only prints a read-only plan. Pump and E0 live tests are not included in fan-test approval. Default X II loading registers no controls. The opt-in candidate maps pump0% to Balanced and never requests a pump stop; its actual host-interface test and deployment remain approval gated.

## Installation and rollback

The actual installation found here is **`C:\Program Files (x86)\FanControl\`**, not `C:\Program Files\FanControl\`. At the user's request, the old plugin was backed up and replaced with our monitoring-only build. The shared HidSharp dependency was already identical and retained. The bench-capable monitoring DLL is installed. The new control candidate and explicit opt-in settings are staged locally for their approval-gated interface test and conditional deployment.

After deployment approval, exit FanControl and its background service using its normal controls, verify they have stopped, then run an elevated PowerShell from this repository:

```powershell
$pluginDirectory = 'C:\Program Files (x86)\FanControl\Plugins'
$backupDirectory = Join-Path (Join-Path $env:USERPROFILE 'Documents') 'FanControl-plugin-backups' (Get-Date -Format 'yyyyMMdd-HHmmss')
New-Item -ItemType Directory -Path $backupDirectory -Force | Out-Null
foreach ($name in 'FanControl.GigabyteWaterforce.dll', 'HidSharp.dll') {
    $existingFile = Join-Path $pluginDirectory $name
    if (Test-Path -LiteralPath $existingFile) {
        Copy-Item -LiteralPath $existingFile -Destination $backupDirectory
    }
}
Copy-Item -LiteralPath '.\bin\Release\net9.0\FanControl.GigabyteWaterforce.dll', '.\bin\Release\net9.0\HidSharp.dll' -Destination $pluginDirectory -Force
$backupDirectory
```

Do not copy `FanControl.Plugins.dll` over the host's API or install another IPC DLL. Start FanControl only after the deployment has been approved. The X II should show radiator fan and pump RPM with no liquid-temperature or control sliders. Keep GCC available; do not uninstall it or permanently disable its services.

To roll back: exit FanControl/service, set `$backupDirectory` to the exact saved folder, and run:

```powershell
Copy-Item -LiteralPath (Join-Path $backupDirectory 'FanControl.GigabyteWaterforce.dll'), (Join-Path $backupDirectory 'HidSharp.dll') -Destination 'C:\Program Files (x86)\FanControl\Plugins' -Force
```

If no prior plugin existed, remove only the newly installed plugin DLL; retain shared dependencies used by other plugins. Restoring plugin binaries does not itself restore hardware cooling state.

## Troubleshooting and recovery

- Missing device: check the exact VID/PID and internal USB connection. If absent when FanControl starts, use its normal plugin/sensor refresh after reconnection. Once detected, the polling worker reconnects automatically. Multiple coolers are intentionally rejected rather than controlled ambiguously.
- Null readings: communication failed or data is older than three seconds. Inspect FanControl's error log; do not interpret null as zero RPM.
- Timeouts/unexpected echoes: close competing cooling/RGB controllers before an approved control test. HidSharp exclusive access coordinates cooperating clients but cannot prevent arbitrary GCC or other HID traffic. The CLI checks known conflicting process names and refuses the live test when detected.
- Quiet/Balanced behavior with GCC absent: hardware curves use host CPU telemetry, and RigDeck reports retention of the last supplied temperature. No watchdog, stale-temperature fallback, crash safety, cold-boot safety or Windows resume behavior has been verified here.
- Aborted live test: the harness attempts volatile restoration and verifies curve/mode readback. If that fails, use GCC to select the original fan Quiet/pump Balanced configuration and verify RPM and CPU temperature. If USB is unavailable and temperature rises, shut down Windows normally. Do not unplug pump power or conduct thermal stress tests.

Background HID I/O is serialized and kept off FanControl's update thread. Loading this experimental X II build only reads cooling state. It does not yet satisfy independent, unattended cooling control.

## Attribution

Independent C# implementation informed by [RigDeck's protocol research](https://github.com/gabriellaines/rigdeck), [aorus-waterforce-x2-linux](https://github.com/kiwi1005/aorus-waterforce-x2-linux), and the linked SignalRGB/OpenRGB work. GPL implementations were inspected as references, not copied or translated. [FanControl.DataServer](https://github.com/JesusRomero77/FanControl.DataServer) helped identify the public read-only IPC surface; no source was copied. Full pinned source/function references and license notes are in the development document. The original repository README declared MIT but supplied no standalone LICENSE; maintainer confirmation is needed before redistribution.


The approved pump test raised RPM from 2988 to 3238–3257 and restored Balanced with matching original modes/curves; no flash save was used. This is preset control, not continuous pump RPM control. Official ICE fans are rated 800–2400 RPM +/-10%; NEW runtime targets are conservatively restricted to 1000..2400 on the physically tested ICE firmware 2.0 profile. Other model/firmware combinations stay monitoring-only. The original captured inactive curve is retained verbatim for rollback.

The approved [four-point range group](docs/waterforce-x2-fan-range-test.md) stopped on the 1500-RPM CPU-rise guard after completing 1000. Settings were restored and 2000/2400 were not sent. The [revised group](docs/waterforce-x2-fan-range-retry.md) was separately approved, then reproduced a 910-RPM fan dip while CPU fell and aborted with successful restoration. Live CLI fan targets >=1500 are now blocked pending [targeted GCC USB capture](docs/waterforce-x2-usb-capture.md). Full range remains unverified; 2000/2400 were not sent. Existing temperature/pump limits are unchanged. An isolated post-pump-test Quiet-mode fan reading of 1569 RPM remains unexplained; thirty follow-up samples did not repeat it. No uncontrolled filtering or temperature interpretation is applied to raw status data.

A later approved GCC preset capture verified fan Balanced/Quiet and pump Balanced E5 packets against the serializer byte-for-byte; GCC Apply also emitted B6 saves. A separately approved [existing custom-curve capture](docs/waterforce-x2-gcc-custom-capture.md) then verified E5 Customized and the complete E6 packet against our serializers. Read-only queries afterward confirmed Quiet/Balanced and both original curves unchanged. Different conditions and a documented manual timing deviation prevent treating these captures as proof of safe GCC-free flat targets; the ordinary live block stays in place. The plugin itself sends no E0/B6. Current offline validation: **219 passing tests**, clean Release builds.

The separately approved [GCC-free validation](docs/waterforce-x2-gcc-free-validation.md) passed at1500 RPM after GCC removal, with cancellation between writes, actual response verification, and verified restoration. The [remaining-control group](docs/waterforce-x2-remaining-control-test.md) ran:2000 passed,2400 aborted on947 RPM and pump was skipped; restoration and settled RPM were verified. That failed fan group is now blocked. A separately gated [pump-only test](docs/waterforce-x2-gcc-free-pump-response.md) passed without fan changes. A [new unchanged-mode fan ramp](docs/waterforce-x2-fan-ramp-test.md) is prepared, preserving the950 floor and blocked direct2400 group. The original `fan-test` >=1500 block and 2000/2400 live blocks remain. A new read-only `cpu-check` never opens HID; the administrative runner is plan-only by default and requires separate permission to temporarily stop/restore GCC components. Monotonic cache age prevents clock corrections from keeping old RPM readings fresh. The installed plugin still monitors only. The new opt-in X II control registration is prepared for actual-interface validation and conditional installation.

Current machine checkpoint: after the user-reported cold recovery, our installed monitoring plugin receives changing fan/pump RPM through FanControl. A read-only IPC check on 2026-12-05 at 18:21 local time observed fan 1052–1235 RPM, pump 2772–3114 RPM, CPU 61–65.875C. No cooling write accompanied the check. The earlier failed receive-path observations remain documented; their cause is unproven. Current offline validation is **219 passing tests** and clean Release builds.

For read-only monitoring while our plugin owns HID, use `ipc-sensors --samples 5 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl'` with DiagnosticTool. Direct HID diagnostics must not compete with the plugin. The prepared runner temporarily restarts FanControl with a unique process-scoped observer token, confirms that our plugin opens no X II HID connection, and retains genuine CPU IPC. All live CLI cooling operations require that acknowledgement in addition to approval. Closing the observer invalidates it. The runner restores normal FanControl monitoring afterward and leaves GCC UI closed by default. See the [reviewed single-attempt procedure](docs/waterforce-x2-gcc-free-validation.md); no new live cooling test has been executed with this observer yet.

## Opt-in FanControl control candidate

The new [actual-plugin interface test and conditional deployment](docs/waterforce-x2-plugin-integration-test.md) is prepared, not yet executed.219 mocked tests pass; plugin and DiagnosticTool Release builds are clean. The actual shared IPlugin2 API load/construct/close check passed without initializing hardware.

With explicitly enabled `FanControl.GigabyteWaterforce.json` beside the plugin DLL:

```json
{"EnableExperimentalX2Controls":true}
```

The reviewed ICE firmware2.0 profile gains two paired controls: **Radiator Fan Target** (`GigabyteWaterforce/X2FanTarget`) and **Pump Preset (0 Balanced / 100 Turbo)** (`GigabyteWaterforce/X2PumpPreset`). Fan0..100% means1000..2400 requested RPM, quantized25 RPM;78% requests2100. Pump0..49% means Balanced and50..100% Turbo. These are software requests/presets, not measured electrical PWM. Do not treat pump presets as continuous RPM control or use an automatic PWM calibration to characterize them. Fan0% never requests a fan stop, and pump0% never requests a pump stop.

Callbacks queue only; all HID operations belong to the polling worker. Fan entry starts at1500 and staged curve changes of<=500 RPM require10-second response windows before the next change, so initial slider response is intentionally gradual. Mode selection is not resent for each target while Customized stays active. Invalid/nonfinite requests cannot reach hardware. Repeated unused resets cannot starve the other channel. A channel reset preserves the other override; graceful Close attempts original modified-channel restoration.

Known controller conflicts, mode changes, RPM faults and failed I/O latch writes off; monitor reconnect does not reapply a faulted override. Missing/malformed/unknown options default to monitoring. An opted-in unreviewed profile cannot control and logs why. Settings changes require a normal plugin/application restart. Original-profile eligibility is intentionally strict; a crash leaving a different state may require reviewed recovery before rearming. The plugin does not add a CPU thermal watchdog, feed E0, save cooler flash or establish hardware crash fallback; use FanControl's genuine temperature curves and keep the documented limits/remaining validation in mind.

Only after approval of the concrete test and conditional installation scope:

```powershell
.\DiagnosticTool\Invoke-PluginIntegration.ps1 -ApproveHostTestAndDeployment
```

Without that flag the script only prints a plan. The exact tested DLL/settings are hash pinned, backed up and installed only after every actual-plugin phase and restoration passes. `HidSharp.dll` stays unchanged after hash verification. No existing motherboard/GPU control or saved profile is edited by the scripts. Backups and a rollback path are retained. The final UI check must confirm the new Waterforce cards; existing unpaired Fan #1–#3 cards are different endpoints.
