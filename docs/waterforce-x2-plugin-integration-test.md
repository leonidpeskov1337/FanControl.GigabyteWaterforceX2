# Actual plugin-interface test and conditional deployment

Outcome update (2026-12-06): the user approved this group; the exact candidate61B52... passed all five actual-API phases at00:26–00:28 local time and was conditionally installed with its enabled sidecar. Full original readback and normal monitoring were verified. Evidence:`DiagnosticTool/gcc-free-plugin-interface-20261205T222631118Z-test.jsonl`, `.research/captures/plugin-integration-approved-state.json`, `.research/captures/control-deployment-state.json`. Backup:`.research/deployment-backups/control-20261205T222816924Z/`. This approval is spent; the proposal below is historical and must not be rerun automatically.

A later user slider entry at00:38:33 reported907 fan RPM and latched off after original restoration. Therefore the passed attended API test did not establish reliable everyday control. Automatic mapping was applied at12:24, with both controls off. The separate [pump2800 probe](waterforce-x2-pump2800-probe.md) later failed its speed-response criterion and was fully restored; no preset/runtime upgrade has been deployed after that result.

## Current evidence and candidate

GCC is uninstalled. Native1500 and2000 fan points passed; direct Quiet→2400 aborted at947 RPM. That failed group remains blocked, and its950 floor is retained. The separately approved unchanged-mode1500→2000→2400 ramp subsequently **passed**, including final2400 readings2429/2463/2494, original configuration and settled physical RPM. The separate pump-only test **passed**2979→3208..3299 RPM and Balanced restoration. These establish short native responses, not a fully validated FanControl integration or the cause of the earlier dip.

The new candidate implements actual `IPlugin2` control sensors, not another raw-packet UI:

| Control | Stable ID | Meaning |
|---|---|---|
| Radiator Fan Target | `GigabyteWaterforce/X2FanTarget` |0..100% maps to1000..2400 requested RPM, quantized25 RPM;78%→2100 |
| Pump Preset (0 Balanced / 100 Turbo) | `GigabyteWaterforce/X2PumpPreset` |0..49% Balanced,50..100% Turbo;0% never requests a pump stop |

They pair with the existing FanRpm/PumpRpm sensors. Their values are software requests, not measured PWM. Temperature/status bytes8..11 remain unknown; no X II coolant temperature or fabricated duty sensor is added. Existing Fan #1–#3 cards are not these Waterforce controls.

Default remains RPM monitoring. Explicit sidecar `FanControl.GigabyteWaterforce.json` with `{"EnableExperimentalX2Controls":true}` opts in. Missing, malformed, oversized or unknown settings fail closed. Only the exact reviewed ICE/model1, firmware2.0, raw quantity2, original Quiet/Balanced and both original curves can arm controls. Other profiles can monitor but cannot write. Refreshing after an ineligible profile does not invent a recovery command.

Sensor Set/Reset callbacks only change a bounded mailbox; the polling worker owns all HID operations. Finite inputs clamp to0..100; nonfinite inputs are ignored. Pump only uses E5 Balanced/Turbo. Fan entry always starts at1500; later curve-only changes are at most500 RPM per confirmed10-second window. Each step needs three matching readings and must respond within12 seconds. Initial78% therefore takes roughly20–30 seconds to reach2100; slider changes intentionally ramp. Repeated identical commands are suppressed, unused resets do not starve the other channel, and explicit channel resets preserve the other override.

While control is active, unexpected modes, RPM outside the policy, conflicting known controllers or transport faults latch writes off and attempt original modified-channel restoration once. Reconnect monitoring does not automatically reapply an override after a control fault; inspect cooling and refresh explicitly after recovery. Graceful Close attempts restoration with bounded shutdown wait. **Process crash/USB loss can prevent cleanup; hardware watchdog, cold-boot/resume and unattended thermal safety are not proven.** FanControl supplies its curve decisions; the plugin does not add a CPU thermal watchdog or send host E0.

Reviewed artifacts: staged plugin SHA256 `61B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499`; opt-in JSON `B33CDD64A6BAF4591A77510BBE21466F7B31BDDCC9E5758F013509DD2204F71C`; DiagnosticTool `44E44E8CFA2F62FC49E9EBF8BC4C78C2F58FA9498703058CC0BB75D004B7C7B2`. **219 mocked tests pass**, Release builds zero warnings/errors. Offline load/construct/close using the real shared plugin API passed without Initialize/discovery/HID. The staged enabled settings have not been executed; installed monitoring DLL remains030F... with no options file.

## Proposed single test and conditional installation group

Keep the PC idle, without stress tests or builds. Temporarily restart the current installed plugin as an acknowledged observer, retaining genuine FanControl CPU IPC. A separate DiagnosticTool process loads the **actual staged plugin assembly**, calls Initialize/Load, and invokes its actual sensor Set/Reset methods through the shared FanControl API. The candidate owns HID; the installed observer opens no cooler connection. This checks the production queue/worker/sensors, not just serializer mocks. It is not yet a GUI test.

Before controls: bounded CPU publication readiness, candidate connection readiness20 seconds, exact original profile and a five-sample sub65C/within3C CPU preflight under20 seconds. Require fan1000..1300, pump2500..3100 RPM. Missing CPU after initial publication, candidate fault, lost acknowledgement or competing controller ends the group.

| Phase | Callback action | Pass requirement and maximum observation |
|---|---|---|
| Combined78% | Fan.Set(78), Pump.Set(78) |10 consecutive observations: applied normalized fan request≈78.57%, fan1890..2310, pump Turbo>=baseline+100 and<=3300;60 seconds |
| Independent pump reset | Pump.Reset() |3 consecutive Balanced samples<=3100 while fan stays at2100±10%;20 seconds |
| Fan maximum | Fan.Set(100) |10 consecutive2400±10% samples and100% request;60 seconds |
| Fan minimum | Fan.Set(0) |Descending staged curve updates to1000 RPM;10 consecutive850..1150 samples and0% request;60 seconds |
| Fan reset | Fan.Reset() |3 consecutive original Quiet/Balanced samples, fan1000..1300/pump<=3100 and no override request;20 seconds |

Throughout active phases, CPU<=75C and <=10C over the initial stable baseline, pump>=max(2500,95% baseline) and<=3300, fan<=2640. The **950 floor remains for higher demands**. Only the new explicit1000-RPM minimum/idle-restoration phases use the existing low-point750 floor; fan0% is a nonzero1000-RPM request, not ZeroRPM. The worker itself retains950 whenever its applied target is>=1500, even while descending. All samples remain logged; no low reading is filtered, rounded or averaged away. Modes must be appropriate and the candidate must not fault. Sensor availability/CPU data loss is fatal. IPC reception times are not acquisition timestamps.

Any failure stops the sequence without a control retry, closes the candidate, attempts native original restoration once, and checks full original configuration **only after its worker releases HID**. No competing direct session is opened alongside a live candidate. FanControl's normal monitoring is restored. The candidate's safety actions are best effort; bounded I/O, software cancellation and cleanup are not a hardware watchdog. If restoration fails and cooling cannot be restored while temperature rises, shut Windows down normally; never disconnect pump power with the CPU running.

No pump custom curve, E0, B6, persistent cooler save, RGB/LCD, firmware, USB reset or power operation occurs. There is no intentional crash/disconnect test. Allow roughly3–6 minutes including startup and installation verification.

**Only if every interface phase and exact original readback succeeds**, the same approved group may back up and install that exact tested DLL plus enabled sidecar into `C:\Program Files (x86)\FanControl\Plugins\`. The shared HidSharp2.1.0 file is hash-checked and retained unchanged. Existing configuration files are backed up; no profile is edited by the scripts. A graceful FanControl exit request must result in actual process exit before copying; there is no forced kill fallback. The `--exit` option's intent is documented by the [maintainer issue](https://github.com/Rem0o/FanControl.Releases/issues/2861), but observed process exit is the gate, not an assumption about the installed version.

After restart, verify actual CPU/RPM through IPC, then visually confirm the two new paired control cards in FanControl. No unrelated motherboard/GPU slider is changed. Binary/options installation failure attempts a graceful close and rollback to the backed-up monitoring build; unconfirmed cleanup is reported rather than followed by guessed hardware commands. If graceful exit does not succeed, stop and leave the running installation for manual review. Backups and all local JSONL/trace logs remain available. No commits or pushes.

## Concrete commands

Plan-only, already exercised without hardware initialization:

```powershell
.\DiagnosticTool\Invoke-PluginIntegration.ps1
.\DiagnosticTool\Deploy-ReviewedPlugin.ps1
dotnet .\DiagnosticTool\bin\Release\net9.0\DiagnosticTool.dll plugin-api-check --plugin-dll .research\plugin-interface-candidate\FanControl.GigabyteWaterforce.dll
dotnet .\DiagnosticTool\bin\Release\net9.0\DiagnosticTool.dll plugin-interface-test --plugin-dll .research\plugin-interface-candidate\FanControl.GigabyteWaterforce.dll
```

Only after explicit approval of the complete test **and conditional deployment** group, run once in elevated PowerShell:

```powershell
.\DiagnosticTool\Invoke-PluginIntegration.ps1 -ApproveHostTestAndDeployment
```

Both stages are pinned to the hashes above. Deployment additionally requires a successful exact-candidate test marker and original configuration proof; no install follows an aborted test. This scope does not claim that direct Quiet→2400, unattended operation, restart after a crash, USB recovery or resume are validated. Those remain separate acceptance work.
