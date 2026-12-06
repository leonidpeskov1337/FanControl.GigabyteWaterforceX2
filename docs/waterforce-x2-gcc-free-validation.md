# Completion path and proposed GCC-free diagnostic

Latest status (2026-12-06): candidate61B52... was subsequently approved, passed the actual interface test and was installed. An ordinary slider entry later faulted at907 fan RPM with original restoration. Both Waterforce controls are now off; automatic sensor mapping has been applied and verified. The newly approved [pump2800 curve probe](waterforce-x2-pump2800-probe.md) ran once and failed its speed-response criterion: baseline2985, final3035/3035/3002 RPM despite successful mode/curve readback. Original modes/curves and settled physical RPM were restored, and normal monitoring resumed. No additional target or retry followed. Full preset integration remains blocked. Earlier "prepared/not deployed" statements below are historical.

## What remains before full control is ready

The exact ICE firmware 2.0 E5/E6 format is now verified against actual GCC traffic. The remaining blockers are behavior and recovery, not guessed packet offsets:

1. Establish that native volatile flat fan demands work with GCC's UI and cooler service absent. The two earlier 1500-RPM trials produced low raw RPM and aborted; their cause remains unresolved.
2. After that gate passes, validate the remaining supported fan range and pump presets in separately reviewed bounded groups. Previously observed 1200-RPM fan and Turbo/Balanced pump results are evidence, not proof of the whole range.
3. Finish control registration/worker integration using only validated capabilities, clamping, deduplication, explicit reset behavior and stale/null handling. Verify reconnect, shutdown and failure paths before installing a control-capable build.
4. Perform approved live FanControl integration and restart/retention/recovery tests. Do not equate orderly rollback with crash protection or claim a firmware watchdog. Unattended GCC-free operation requires evidence that retained settings/fallback are safe. First-generation physical regression remains an upstream-release requirement, especially for the previously changed flash-save policy.

FanControl already computes its software temperature curves. If flat four-point fan demands and safe pump presets work independently, the plugin may not need to feed CPU temperatures to the cooler at all. That is the next experiment, not an established fact. Do not add E0 just because GCC sends it. The public CPU IPC is currently for **attended diagnostic observation**; its reception timestamps do not prove hardware acquisition age and are insufficient to claim an unattended fresh-temperature feed.

## Prepared changes and verification

- Cancellation now reaches runtime E5/E6 batches and is checked before each report, after input draining and after reading. A cancelled baseline callback cannot start a cooling write. A partially cancelled batch still gets an uncancelled, bounded-I/O restoration attempt; no automatic retry.
- The ordinary `fan-test` >=1500 block remains. A separate **1500-only** `fan-transition-test` is read-only unless its own `--approve-live-fan-transition-test` flag is supplied after renewed approval. It cannot enable 2000/2400.
- The reviewed test keeps the 950-RPM floor and tightens pump maximum to **3300 RPM**. Passing also requires **each** final three readings within 15% of 1500 and at least 100 RPM above baseline. No averaging or discarding inconvenient transition data.
- Known competing controllers are checked before live work and before each real CPU observation. A returning GCC/cooler service aborts the experiment.
- `cpu-check` reads the explicit real CPU sensor through FanControl IPC without opening HID. Invalid/unavailable readings fail; an unchanged entire CPU metric vector for ten seconds fails. This does not resolve the missing acquisition timestamps.
- Cached RPM staleness now uses monotonic elapsed time for both generations; a backward Windows wall-clock correction cannot keep old readings fresh.

Both Release builds pass without warnings/errors. **145 mocked tests pass**, including cancellation after baseline logging, cancellation between mode/curve writes, restoration after cancellation, actual target-response checks and wall-clock changes. The administrative PowerShell runner was syntax-checked and its default plan-only mode run; its live service-control path has **not** been executed or hardware-validated.

The new CLI preview was run without its approval flag. Its captured TX list contained only D6/DE/C7/DD/D9, no E0/E5/E6/B6. Original Quiet/Balanced and both stored curves remained unchanged. Log: `DiagnosticTool/reviewed-transition-preview.jsonl`.

## Approval requested: one attended native 1500-RPM test

The original approval covered **opening FanControl with its existing installation/configuration**, temporarily stopping only **GCC.exe and AorusLcdService**, the single native fan test below, and restoring those GCC components afterward. GCC's normal restart/initialization could itself send host telemetry or settings/flash writes; that vendor restoration was part of that scope. The user subsequently reported GCC crashed and asked not to rely on its UI. The runner now leaves GCC UI closed unless `-RestoreGccUi` is separately approved. The attempted group stopped before cooling writes; see the checkpoint below. Do not treat the original approval as permission to retry a cooling test or a new combined shutdown.

The exact target is the already observed `0414:7A5E`, model 1 ICE, firmware 2.0, raw quantity code 2, original Quiet/Balanced and these stored curves:

```text
Fan:  (0,1000), (30,1000), (50,1500), (80,2500)
Pump: (0,2800), (30,2800), (50,2800), (80,2800)
```

One approved sequence:

1. Open FanControl normally with its existing files/configuration; install nothing and change no setting. Validate five real `/amdcpu/0/temperature/2` CPU IPC observations **before stopping GCC**. If the source is unavailable or setup is incomplete, stop here; GCC stays running.
2. Record current GCC process/service state and verify reviewed executable paths. Temporarily stop AorusLcdService and GCC.exe, leaving other services and their startup types unchanged. No permanent disabling. The runner restores these components in `finally` on either success or failure.
3. Read exact cooler configuration. Require five successive sub-65C CPU observations within a 3C range, with a 20-second preflight ceiling, and recheck original configuration. Require baseline fan **1000–1300**, pump **2500–3300 RPM**. Any mismatch cancels without cooling writes.
4. Start one automatic control phase: `99 E5 01 01`, followed by the flat-1500 fan curve below. Only the fan channel is modified. No E0, B6, pump mode or pump curve write is sent by DiagnosticTool.

```text
99 E6 00 01 00 05 DC 1E 05 DC 32 05 DC 50 05 DC
```

5. Collect ten CPU/RPM/mode samples approximately one second apart. A **12-second cancellation budget**, including baseline RPM/startup I/O, governs this phase; there is no chat-timed hold. Abort on CPU >75C or >10C rise; fan <950 or >3200; pump <max(2500,90% baseline) or >3300; wrong mode, missing CPU, competing controller, cancellation or I/O failure. The request must also produce the settled response described above to pass.
6. On success or failure, attempt original fan curve/Quiet restoration without the expired experiment token. Verify modes/curve readback. Success additionally requires complete original configuration readback. The deadline is checked between bounded I/O calls (writes <=500 ms, query reads <=750 ms); an in-flight call and restoration can extend beyond twelve seconds. **This is not a hardware watchdog and cannot cover a process/OS crash or failed USB communication.**
7. Restore the originally running AorusLcdService; leave GCC UI closed per the latest user preference. Read back identity, Quiet/Balanced and both original curves again. Watch physical CPU/RPM recovery. If restoration cannot be verified, stop; do not silently repeat control commands. If cooling cannot be restored and temperature rises, shut down normally; never disconnect pump power.

There is **one attempt only**. A reproduced dip ends the group; do not lower the guard, send B6, add E0, retry or proceed to 2000/2400. This test is justified by the newly captured exact-hardware E5/E6 evidence, but it does not presume to fix the earlier failure. If it passes, further range/recovery testing still requires a reviewed scope.

## Concrete runner and commands

The prepared runner is `DiagnosticTool/Invoke-GccFreeTransition.ps1`. Its default is plan-only:

```powershell
.\DiagnosticTool\Invoke-GccFreeTransition.ps1
```

After the above explicit approval, FanControl must already be running. Execute this once in elevated PowerShell:

```powershell
.\DiagnosticTool\Invoke-GccFreeTransition.ps1 -ApproveLiveTransitionTest
```

The runner checks CPU first, closes the exact reviewed GCC process if present, stops/restores AorusLcdService, invokes the single separately gated diagnostic, and checks final original configuration. It records unique local JSONL files under DiagnosticTool; none are committed. One approved invocation reached the controller-conflict gate but sent no cooling command; it must not be rerun under that spent group.

Individual read-only CPU check, useful before the runner:

```powershell
dotnet .\DiagnosticTool\bin\Release\net9.0\DiagnosticTool.dll cpu-check --samples 5 --interval-ms 1000 --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl' --log .\DiagnosticTool\cpu-readiness.jsonl
```

## Execution checkpoint and current block

The approved group reached CPU validation, then stopped because the AorusLcdService process was still alive after service status changed to Stopped. No HID session was opened by the live test and **no cooling packet was sent**. The service was restored. The user reported GCC crashed; firmware/status queries then timed out even during a read-only check after the original service process was verified exited (FanControl remained open). The runner now also waits for process exit; that corrected live path has not been run.

At the user's explicit request, the old first-generation plugin was removed from the Plugins directory and this monitoring-only build installed. FanControl loads it without the former no-sensors error, but reports communication timeout. A diagnostic status request made with old FanControl stopped also timed out (vendor service was running). These are separate observations: a state with **all** readers stopped has not yet been tested. Do not claim that software contention or a firmware fault is proven.

The next proposed action is **read-only isolation**, not another fan-speed experiment: briefly close FanControl and any crashed GCC process, stop AorusLcdService, wait for actual process exit, issue only DA and (if it responds) configuration queries, restore the background service and reopen FanControl with our installed plugin, leaving GCC UI closed. This temporarily pauses software CPU monitoring and cooler host telemetry. Automatic approval review rejected the attempted combined-stop tool call because the transcript lacked explicit approval for that new group. No action from the rejected call executed. Obtain explicit approval before it, or use another genuinely safer authorized path; do not bypass the rejection.

Our installed monitoring worker is now also a possible HID owner. A future live CLI test must ensure one owner while retaining a real temperature observer; do not assume the former setup with the old first-generation-only plugin still applies. No further cooling experiment is ready to run until communication/ownership is resolved.

## Explicitly approved all-reader isolation: receive path still unresponsive

The user explicitly approved the combined read-only group. On 2026-12-05 it ran **17:25:31.775–17:25:35.389 local time**. FanControl and any GCC UI process were stopped; SCM reported the cooler service stopped and its original PID **8644** was verified exited before probing. No known FanControl/GCC/AorusLcdService reader remained at the probe gate. Exactly one zero-padded **99 DA** request was sent. It timed out, so configuration queries were skipped. **No E5/E6/E0/B6 command was sent by this diagnostic.**

The background service was restored (new PID 11744, Running/Automatic), then FanControl reopened through its normal app launcher with our monitoring-only DLL. GCC UI was left closed as requested. State/log artifacts: `.research/captures/all-readers-stopped-state.json`, `.research/captures/all-readers-stopped.txt`, `DiagnosticTool/all-readers-stopped-status.jsonl`. This resolves the prior authorization block; it does not resolve communication.

A subsequent **30-second passive, cooler-only USB capture** observed the installed plugin's normal read-only retries without changing any mode/service/application state. File `.research/captures/transport-readonly-20261205T152736Z.pcap` contains **22 complete records**, only bus 3/address 7, spanning 29.206470 seconds. Apart from six injected descriptor records, it shows **8 D6 OUT submissions and 8 successful OUT completions**, and **no incoming-report completion**. There is also no E0 traffic in this window; a Running service alone is not evidence that it is feeding host telemetry. The outgoing requests reached the USB transport successfully. The trace cannot determine whether the device or Windows receive path is responsible for missing input; it is not grounds to change packet offsets or send initialization guesses.

The original direct Windows FileStream probe (without HidSharp) was cross-checked once at **17:30:32 local time**. It reconfirmed VID 0414/PID 7A5E, Castor3, usage 0000:0002, IN256/OUT6144/feature0, sent only the existing 99 DA request, and also timed out after **2000 ms**. `Discover-Hid.ps1` now has an optional ProductId filter so this check cannot probe another Gigabyte product. Artifact `.research/captures/win32-readonly-crosscheck.txt`.

Transport-capture SHA256: `92FE90EF412207B455EF30EA00BA53CBEC2651FBC796D4DEB46B7F5AE68CB4B1`. Final process/service inventory confirmed FanControl and AorusLcdService running, no GCC UI process, service startup type unchanged (Automatic).

Both implementations therefore fail to receive input in the current state, including the isolated check with all known readers absent. No additional control attempt is justified. The next requested recovery is a **manual normal Windows restart**, after saving work, leaving GCC UI closed afterward. No programmatic USB reset, cooler power interruption, firmware operation, permanent service change or reboot has been performed by the agent. A restart is a recovery step to try, not a promise that it will fix firmware/driver state. Recheck read-only monitoring after reboot before any control proposal.

## Normal reboot did not recover reports

The user completed a normal reboot; Windows reports boot time **2026-12-05 17:35:20.5 local time**. At the first check FanControl and GCC UI were absent; AorusLcdService had automatically started (PID 4956, Automatic). The installed plugin SHA256 remained the reviewed `0411960A849EEE3A5AE17F149B3F9B432A71E2C806AF26ABD83DC9C0132FE044`.

Read-only DiagnosticTool D6 timed out (`DiagnosticTool/post-reboot-readback.jsonl`). The direct Windows 99 DA probe at **17:39:35** also timed out after two seconds, with unchanged Castor3 identity, usage and report lengths (`.research/captures/post-reboot-win32-probe.txt`). No cooling command was sent.

HidSharp's parsed report descriptor independently confirms **ReportsUseID=true**, input **ID 0x99 / length 256**, output **ID 0x99 / length 6144**. Artifact `.research/captures/post-reboot-report-definition.json`. Thus ID/length selection is based on the actual descriptor, not inferred from a plausible response prefix.

One bounded standard `HidD_GetInputReport` request used that declared input ID/length. The API returned success but an entirely zero-filled 256-byte buffer, including byte 0; this is **invalid protocol data**, not a measurement of zero fan/pump speed. Artifact `.research/captures/declared-input-read.json`. It is not adopted as a polling method or fallback sensor. [Microsoft documents this API as a current-state read and cautions against continuous acquisition with it](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_getinputreport). No feature/output/reset request was added.

An initial local PowerShell signed-hex conversion failed before any device call; correcting the numeric access constant allowed the single actual API request. This was not a control retry. No subsequent arbitrary report IDs or guessed initialization commands were tried.

The user opened FanControl normally after the tool-launched instance was unavailable. Its log at **17:46:39** confirms our monitoring-only plugin loaded and then reported its bounded 750-ms timeout. Genuine CPU IPC readings at **17:47:24–17:47:28** ranged **53.13–63.38C**. No cause is assigned to the earlier application exit; required .NET 10 desktop/runtime components are installed. GCC UI remains closed. The unresolved issue is cooler input, not a missing SDK or the removed old DLL.

A future bench test can temporarily disable only our plugin through FanControl's supported plugin settings while retaining CPU IPC; the existing configuration has `Sensors.DisabledPlugins=[]`. The exact UI setting/identifier must be confirmed before changing it, and restored afterward. Do not introduce a second active HID controller or guess a disabled-plugin identifier. No configuration file has been edited for this purpose.

Further live cooling tests remain blocked. A **fully powered-off cold recovery** is the next proposed hardware step, not yet performed: save work and shut Windows down normally first, then with the PC off remove PSU/mains power briefly before booting. This interrupts cooler power, so it needs the user's explicit agreement under the no-pump-stop safety requirement; never cut cooler/pump power with the CPU running. No programmatic USB reset, power operation or firmware change is authorized by the prior read-only group. After any approved recovery, verify genuine input/modes/RPM first; do not assume recovery succeeded.

## Communication recovered; bench ownership prepared (2026-12-05)

The user reported completing the approved cold recovery. The installed monitoring plugin subsequently received valid, changing RPM reports. At **18:01:36–18:01:40 local time**, `ipc-sensors` read the existing FanControl public IPC endpoint without opening HID: fan **1022–1339 RPM**, pump **2724–2956 RPM**, CPU **56.5–61.875C**. Artifact: `DiagnosticTool/post-cold-cycle-ipc-sensors.jsonl`. The Waterforce identifiers were `GigabyteWaterforce/GigabyteWaterforce/FanRpm` and `GigabyteWaterforce/GigabyteWaterforce/PumpRpm`. These observations supersede the earlier current-state communication block; they do not prove the cause of recovery. No control write accompanied this check. Direct CLI HID access encountered an ACL error on HidSharp's device resource event while our plugin owned the device; do not infer another receive-path timeout from that error.

The prepared observer uses a unique process-scoped `FANCONTROL_WATERFORCE_X2_BENCH_TOKEN`. With this token, the plugin discovers the X II but starts no HID worker and opens no connection. It exposes no X II controls; its unconnected physical RPM readings remain unavailable. FanControl's genuine CPU sensor remains available. A named event acknowledges this paused state; closing the plugin resets and disposes it, including when another handle remains open. Ordinary startup without the token retains monitoring behavior. Legacy X behavior is unaffected.

All live CLI cooling operations now require a matching `--bench-token` acknowledgement before HID access. The fan runner checks it again immediately before control and during monitored CPU observations. This is a conservative software ownership check, not an OS-enforced exclusion of every possible external HID client and not a hardware watchdog. The existing known-controller guard and exclusive HidSharp transport remain.

The revised `Invoke-GccFreeTransition.ps1` remains **plan-only by default**. After a new explicit approval, its single group is: install the reviewed bench-capable monitoring DLL with a backup; restart FanControl in the process-scoped observer; verify CPU IPC; temporarily stop GCC UI and AorusLcdService and confirm actual exit; run exactly one 1500-RPM fan transition; read back the original configuration while readers remain paused; restore the service and normal FanControl monitoring. GCC UI stays closed. No persistent environment or FanControl configuration setting is changed. No pump, E0 or B6 packet is added. A setup failure or abort ends the group, with no automatic cooling retry.

The prior 950-RPM floor, CPU <65C stable preflight, 75C/+10C runtime limits, pump 2500..3300 RPM and 90% baseline floor, fan maximum 3200 RPM, and final-three target-response criterion remain. The active phase has a 12-second cancellation budget around ten observations, with bounded I/O and uncancelled restoration; cleanup can extend beyond that budget. Prior 885/910-RPM reports remain unresolved, and ordinary >=1500 range tests plus 2000/2400 are still blocked. Success would permit review of further validation, not establish full GCC-free reliability or crash recovery.

Reviewed candidate artifacts (Release, 2026-12-05):

- Plugin SHA256: `030F19293551B4457DAD38A98F1E12B43AE3E184EE8CA1E9F72677A16F20DF4A`.
- DiagnosticTool SHA256: `C1D3686EFCC9506D52158B22F7BC2674FD934FDD4E1D7C688E665A64F6A2FAE3`.
- Plugin and DiagnosticTool Release builds: zero warnings/errors; **151/151 mock-only tests passed**. PowerShell parser and default plan-only execution passed. No observer deployment or live transition occurred during these checks.
- Follow-up IPC check at **18:21:27–18:21:31 local time**: fan 1052..1235 RPM, pump 2772..3114 RPM, CPU 61..65.875C (`DiagnosticTool/recovered-monitoring-confirmation.jsonl`). The live test must still establish its own stable sub-65C starting window; these readings are not a preflight substitute.

After explicit approval, the concrete elevated invocation that also backs up/replaces only the current monitoring DLL is:

```powershell
.\DiagnosticTool\Invoke-GccFreeTransition.ps1 -ApproveLiveTransitionTest -ReviewedPluginSha256 030F19293551B4457DAD38A98F1E12B43AE3E184EE8CA1E9F72677A16F20DF4A
```

This hash pins the local candidate. Before any stop, the runner refuses a changed source plugin, changed installed monitoring DLL, or differing HidSharp dependency. Backup goes to `.research/deployment-backups/bench-<UTC run ID>`. It does not replace HidSharp or FanControl configuration. After restoration, the new monitoring-only DLL remains installed with ordinary default behavior; its prior monitoring DLL is retained in the backup.

## GCC uninstalled; observer setup stopped safely (2026-12-05, 22:32 local time)

The user removed GCC and asked to proceed. No GCC/AorusLcdService process or service was found at the initial inventory. The runner now preserves absent/stopped vendor components instead of requiring a running service or recreating it. Existing running services, if present, still require exact executable validation and confirmed process exit. The user's Fan #1–#3 manual sliders are not X II controls from this plugin; X II control registration remains disabled.

Automatic approval review initially rejected relaunch because an older 15:05 UTC log contained a timeout with unverified restoration. No rejected action executed. A separate read-only isolation at **22:31:32–22:31:35 local time** resolved that concern: exact ICE firmware 2.0 identity, fan Quiet/pump Balanced, and both original curves verified; fan 1019/pump 2944 RPM. Normal FanControl was restored. Artifact `.research/captures/post-uninstall-readonly-state.json`, readback `DiagnosticTool/post-uninstall-readback-20261205T203132740Z.jsonl`. No cooling write occurred.

The newly approved group at **22:32:05–22:32:07** installed the bench-capable monitoring DLL (SHA256 `030F19293551B4457DAD38A98F1E12B43AE3E184EE8CA1E9F72677A16F20DF4A`), acknowledged paused HID access, then stopped at its **read-only CPU startup prerequisite**: the selected CPU temperature was not yet published after FanControl restart. It never entered the live test, opened no test HID session, and sent no cooling packet. Normal FanControl was restarted; follow-up IPC confirmed fan 998..1120, pump 2918..2966 RPM, CPU 45.25..49.625C. No vendor component was changed. Backup `.research/deployment-backups/bench-20261205T203205824Z`; execution/events retain this UTC run ID. The group ended; no automatic live retry is authorized by its one-attempt scope.

The fix adds `cpu-check --wait-ready-ms 30000`: only the first **read-only** CPU acquisition may wait for publication, with logged unavailable results, a monotonic 30-second budget, cancellation, and rejection of late results. Subsequent samples and all active cooling observations still fail immediately on missing CPU data. The five-sample stable-temperature preflight and all thermal/RPM thresholds are unchanged. Readiness is not a hardware acquisition timestamp. Unit tests cover delayed publication, permanent absence, timeout, cancellation, late response, default no-retry behavior, and unmasked programming errors. Current mock validation: **156 passing tests**; DiagnosticTool Release build clean. DiagnosticTool candidate SHA256 `E75249482740205D5C25C7AD88CC50AF7686A9AF08CDC8637B9B124C586FB607`; installed plugin hash unchanged.

`Invoke-GccFreeTransition.ps1 -VerifyObserverOnly` is a separate setup check: it cannot be combined with live approval, deployment, or GCC restart options; it returns after acknowledged observer startup and genuine CPU IPC, before vendor changes or any CLI HID session, then restores normal FanControl. This permits verifying the startup fix without another cooling experiment. A further live group requires fresh approval because the prior proposal explicitly ended the group on setup failure.

Observer-only startup verification **passed at 22:35:22–22:35:29 local time** (`.research/captures/observer-readiness-state.json`). Five genuine CPU observations were received after restart (53.625..64.75C); these are readiness observations, not the live test's stable preflight. Events confirm normal FanControl restart in cleanup, with no vendor state change or CLI HID session. Follow-up IPC at **22:36:21–22:36:23** confirmed fan 1041..1102 RPM, pump 3009 RPM, CPU 45.5..45.75C. Artifact `DiagnosticTool/post-readiness-verification-monitoring.jsonl`.

The next live invocation uses the already-installed verified observer DLL, so no additional plugin replacement is needed:

```powershell
.\DiagnosticTool\Invoke-GccFreeTransition.ps1 -ApproveLiveTransitionTest
```

This is prepared only; fresh approval is pending after the ended CPU-startup group. It allows up to 30 seconds for the initial CPU publication before the existing five-sample CPU check, then the separate unchanged stable preflight and single guarded 1500-RPM fan transition. Loss of CPU or acknowledgement after startup is still fatal. No pump/E0/B6 command is authorized. Vendor components absent following uninstall stay absent; normal FanControl monitoring is restored. The local wrapper additionally pins the installed plugin and CLI hashes, requires the successful read-only configuration/startup records, and the CLI revalidates the complete physical configuration before any control write. Plan-only execution, parser validation, mutual-exclusion gate, and diff whitespace check passed.

## New group stopped at stable-CPU preflight (22:37 local time)

The user explicitly approved a new single group after the startup fix. Run **22:37:18–22:37:40**, UTC ID `20261205T203718926Z`, passed observer startup and CPU publication, confirmed GCC/service absent, and read the complete original ICE 2.0 configuration. CPU preflight recorded 15 genuine samples declining from **63.75 to 48.25C**, with one intermediate 61.125C rise. No five-sample window met the unchanged 3C span before the sample cap. The final five were **51.375, 50.375, 49.625, 48.875, 48.25C** (span **3.125C**, not rounded down).

The group ended without a cooling write: test TX reports contain only D6/DE/C7/DD and two D9 queries, **no E5/E6/E0/B6**. Cleanup read back exact Quiet/Balanced and both original curves; final read-only DA was fan **1103**, pump **2950 RPM**. Normal FanControl resumed; follow-up IPC at 22:38:05..09 observed fan **1042..1101**, pump **2920..2983 RPM**, CPU **49..53.5C**. No vendor component was recreated or started. Artifacts: `DiagnosticTool/gcc-free-1500-20261205T203718926Z-{test,events,restored}.jsonl`, `.research/captures/gcc-free-approved-20261205T203718784Z.txt`, `DiagnosticTool/post-stability-abort-monitoring.jsonl`.

Investigation found a mismatch between the documented **20-second maximum** and the helper's 15-observation cap (~14 seconds). The helper now permits up to **20 observations**, while the caller's existing 20-second cancellation budget remains authoritative and includes final configuration recheck. Five sub-65C samples within 3C are still mandatory; no values are filtered, rounded or substituted. Missing CPU still fails immediately after initial publication. A regression uses the exact 15 captured temperatures plus one explicitly synthetic 48C continuation to show a valid later window can be accepted without lowering limits; it does not claim the unobserved sixteenth hardware temperature. An oscillating hot/unstable trace still exhausts the bound and fails.

Validation: **157 mock tests pass**, DiagnosticTool Release build zero warnings/errors. New diagnostic SHA256 `0B02ACF65468CC837615EB85E782ED3206CCA5678827644EFBA5F975C8BF07ED`. Installed monitoring DLL unchanged. The ended group is not automatically retried; a new single guarded fan-test approval is pending. No Waterforce controls are registered in FanControl yet.

## Native 1500-RPM fan control passed with GCC absent (22:40 local time)

The explicitly approved group **22:40:18–22:40:50** (UTC ID `20261205T204018600Z`) completed the corrected stable-CPU preflight and the ten-observation fan test. GCC UI and AorusLcdService were absent and remained absent. Baseline fan **1081**, pump **3010 RPM**, CPU **49.500008C**. All raw fan samples were **1081,1580,1491,1609,1588,1562,1527,1588,1573,1511**; pump **3010,2943,2943,2957,2957,2996,2996,2998,2998,2947**. CPU declined to **46.250008C**. The first unchanged fan reading is retained. Final three fan readings **1588/1573/1511** each meet1275..1725 and baseline+100; no averaging was used to pass.

Only five cooling reports were transmitted: fan Customized, flat1500 fan E6, then restoration Customized/original fan E6/Quiet. All are6144 bytes. No pump E5/E6, E0 or B6 was sent. The pump was observed, not controlled. Full original modes/curves were reread twice after restoration. Immediate restored-mode fan1591 RPM was a retained settling transient; after normal FanControl restarted, fifteen IPC observations at **22:41:11–22:41:25** confirmed fan **1008..1112**, pump **2927..2999 RPM**, CPU **47.125..60.25C**. This demonstrates restored physical fan speed as well as configuration readback.

Artifacts: `DiagnosticTool/gcc-free-1500-20261205T204018600Z-{test,events,restored}.jsonl`, `.research/captures/gcc-free-approved-20261205T204018462Z.txt`, `DiagnosticTool/post-1500-success-monitoring.jsonl`. Test-log SHA256 `AEE252488B9C041E6F59AEC3D5F9C097C74C43015EBA58881A248B8147825040`; follow-up SHA256 `0309DFA3A64C0DECFEA9EA4DB42345CFBC6A6018126F2E8F0E15C5C6CF4FF147`.

This supports a short native1500 response without GCC on this exact profile. It does not prove that contention caused the previous885/910 readings, full range, pump response with GCC absent, sustained control, or crash/resume recovery. Earlier failures and raw samples remain preserved. The next separately reviewed group is [remaining fan-range and pump validation](waterforce-x2-remaining-control-test.md); no next-point or pump write was performed under this1500 approval. X II FanControl sliders remain disabled.

## Remaining group: 2000 passed, 2400 aborted, pump skipped (22:50 local time)

The explicitly approved group ran22:49:47..22:50:25, UTC ID `20261205T204947806Z`, with GCC/service absent. Fan2000 baseline1045/pump3007, CPU59.875008C. All fan samples: **1045,1130,992,2084,2071,2109,2051,2062,2093,2080**. Final three2062/2093/2080 each met1800..2200; the992 transition reading is retained. Pump2929..3007, CPU fell to49.250008C. Original configuration was restored and three consecutive baseline-range observations passed before the next phase.

Fan2400 baseline1041/pump2983, CPU45.875008C. Its samples were **1041,1088,947 RPM**, pump2983 throughout, CPU45.875008/45.750008/45.750008C. The third947 reading was below950, so the group aborted immediately. **No pump phase or pump E5/E6 occurred.** No E0/B6 was sent. Native fan restoration and full read-only final inspection verified original Quiet/Balanced and both curves. Immediate restored-mode fan1802 RPM is retained as a settling observation. Normal FanControl restarted; fifteen IPC samples at22:50:41..55 confirmed fan1030..1108, pump2917..2992 RPM, CPU49.5..61.375C.

Artifacts: `DiagnosticTool/gcc-free-remaining-control-20261205T204947806Z-{test,events,restored}.jsonl`; `.research/captures/remaining-control-approved-20261205T204947675Z.txt`; `DiagnosticTool/post-2400-abort-monitoring.jsonl`. Test-log SHA256 `6EB10F66ABF200ECF29AA76782A674D3C6CD3B65C4772BD6AB85620F093A3BB1`; post-monitor SHA256 `D5D64EF9D390FB547AA0462D1E02348D53CD9BACCCE15B73FD29BFAB7736259C`.

The unmodified256-byte947 report is preserved as `Tests/Fixtures/fan-transition-947.hex` with provenance and a mock regression proving it still triggers restoration. It is not discarded, rounded up, called zero, or attributed to a physical stall without evidence. The failed remaining fan group is now blocked in CLI before HID access and in the runner before any action; its950 floor is unchanged. Earlier successful1500/2000 points do not establish2400 or sustained integration. Source reference inspection found no new evidence proving the cause, so no guessed packet format/save/reset workaround is adopted.

The pump phase was explicitly skipped under the ended group. A new [independent pump-only proposal](waterforce-x2-gcc-free-pump-response.md) is prepared, with unchanged original configuration, stable CPU preflight, exact Turbo/Balanced E5 only, strict actual-response requirement, physical restoration observations, no fan commands, and its own explicit approval gate. Validation now **172 mock tests pass**, DiagnosticTool Release build clean; candidate SHA256 `949F1ADE9BBB43FA990D741507E56A43F9A51333DDBFAE29C787448B87A551DA`. Installed monitoring DLL remains unchanged. No pump-only test has been executed or inferred from the ended group.

## Independent pump-only group passed (23:03 local time)

The user separately approved the new pump-only group. It ran23:03:17..23:03:44, UTC ID `20261205T210317074Z`, with GCC/service absent. Baseline fan1028, pump2979 RPM, CPU62.500008C. All pump readings were **2979,3299,3299,3208,3208,3219,3219,3219,3210,3210**; fan1016..1117, CPU fell to51.875008C. The two3299 observations are retained, just below the3300 guard. Final three3219/3210/3210 each exceeded baseline+100=3079.

Exactly two cooling reports were transmitted:6144-byte `99 E5 02 04` Turbo, then `99 E5 02 00` Balanced. **No fan E5/E6, pump E6, E0 or B6 occurred.** Full original identity/modes/curves were reread. Settling pump3268/3268 was retained before2968/2968/2970 established three consecutive restored-range observations; final read-only inspection was fan1083/pump2970. Normal FanControl resumed; ten IPC observations23:04:03..12 confirmed fan1037..1111, pump2927..2990 RPM, CPU49.125..60.875C.

Artifacts: `DiagnosticTool/gcc-free-pump-response-20261205T210317074Z-{test,events,restored}.jsonl`; `.research/captures/pump-response-approved-20261205T210316903Z.txt`; `DiagnosticTool/post-pump-response-monitoring.jsonl`. Test-log SHA256 `3524F7E4723D26219B25B00F934E4C32ACE7FBE9D0E1D4F90D39B2E4D0F11BE5`; post-monitor SHA256 `8B94AE4F27571C6EE48539AE2E034D6090899F169B480FCFD1D7DC8494E871C2`.

This establishes short native pump preset response and restoration with GCC absent, not continuous pump RPM adjustment or crash safety. The failed direct2400 group stays blocked. A new [unchanged-mode fan ramp proposal](waterforce-x2-fan-ramp-test.md) is prepared: enter the passed1500 point once, then E6-only2000/2400 in the same Customized session. Mode deduplication is an offline candidate, not a proven cure for947/885/910; the950 floor is unchanged.179 mocked tests and clean Release builds validate the candidate. No X II controls are registered or new runtime-helper DLL deployed to FanControl.

## Unchanged-mode fan ramp passed (23:19–23:20 local time,2026-12-05)

The user explicitly approved the new ramp. Run UTC ID `20261205T211900867Z` baseline fan1040/pump3009 RPM, CPU49.125008C. All three response checks passed: final1500 readings1590/1547/1594,2000 readings2041/2122/2055,2400 readings2429/2463/2494. Retained per-phase fan ranges were974..1594,1524..2125,2065..2494; pump2916..3011 overall, CPU49.125..45.375C. The974 entry sample is preserved, above the unchanged950 floor. All stages retained Customized/Balanced.

Observed cooling TX sequence was exactly fan E5 Customized, E6flat1500, E6flat2000, E6flat2400, then restoration E5 Customized/original E6/Quiet. No mode selection between targets, no pump/E0/B6 command. Original configuration was read back; normal monitoring after restoration confirmed fan1017..1100, pump2912..2975 RPM over ten IPC observations. This supports that specific incremental sequence, not a causal explanation for947/885/910 or proof of direct Quiet→2400.

Artifacts `DiagnosticTool/gcc-free-fan-ramp-20261205T211900867Z-{test,events,restored}.jsonl`, `.research/captures/fan-ramp-approved-20261205T211900677Z.txt`, `DiagnosticTool/post-fan-ramp-monitoring.jsonl`. Test-log SHA256 `FAB40BD9D496AADCBB5C3A2733D5698247D8AAF0E8A4C53BD78F4C0219F610F4`; post-monitor SHA256 `6E515C59C770BB41139E2A03E5F1BFE813A10FD66D2FBD357A072C818A888DF9`. The direct2400 failed group remains blocked.

## Opt-in actual-plugin integration candidate (2026-12-06)

The new worker-owned control mailbox and paired IPlugin2 sensors are implemented locally, default monitoring only. Exact reviewed-profile eligibility, finite clamping, nonzero fan floor, pump Balanced/Turbo only,1500 bootstrap,<=500-RPM staged changes, response validation, separate channel restoration, conflict checks, fault latch and read-only reconnect are covered by **219 passing mocked tests**. Shared read-only diagnostic getters do not issue USB requests. Bounded two-channel shutdown has a six-second worker wait and no second owner while an old worker remains.

Release builds are clean. Offline actual API load/construct/close passed without Initialize/discovery/HID. The [actual plugin-interface test and conditional deployment](waterforce-x2-plugin-integration-test.md) is prepared but not executed or approved: real callback78% fan/pump requests, independent pump reset, fan100%, nonzero fan0% minimum, fan reset/Close and exact original readback; only then install the exact tested opt-in DLL and verify FanControl UI. Current installed DLL remains the prior monitoring build030F..., no live options file. Candidate SHA25661B52C6EDC866A48789254B80B2AF541118012DF009D97C163544A3B0302F499; CLI44E44E8CFA2F62FC49E9EBF8BC4C78C2F58FA9498703058CC0BB75D004B7C7B2. No control candidate has been deployed. Crash/resume/USB recovery and first-gen physical regression remain open; no commit/push performed.
