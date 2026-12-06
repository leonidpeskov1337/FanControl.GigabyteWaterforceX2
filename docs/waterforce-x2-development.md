# Waterforce X II development

## Status (2026-12-05)

Branch: `feature/waterforce-x2-support`. Existing `.idea/` and Phase 1 artifacts preserved.
The user separately approved Stage A fan and Stage B pump-mode tests; both completed with verified restoration. Later GCC capture groups are recorded below: user-operated GCC emitted host telemetry and approved vendor B6 saves; this plugin/harness has not transmitted E0/B6. No firmware operation performed. The user later explicitly requested removal of the old installed plugin and use of this build; the monitoring-only build is now installed and loaded, as recorded below. No control-capable X II build has been deployed. Official SDK/capture-tool installations were explicitly approved and completed; the user installed/launched GCC personally. During development the work was kept local and uncommitted; it was later published as a standalone repository.

## Evidence and sources

Research checkouts are local and ignored under `.research/`; source is not incorporated into the plugin.

| Source | Revision / relevant code | Evidence |
|---|---|---|
| [RigDeck](https://github.com/gabriellaines/rigdeck) | `b9a89b3d8a141922c54b4ba6de3eaae1bcf980e6` (v0.8.3); `rigdeck/modules/waterforce/device.py`: `find_hidraw`, `Cooler.send/query/firmware/model/rpm/modes/curve/set_modes/set_curve/send_sensors/save`; `docs/protocols/aorus-waterforce-x2.md` | GCC 26.08 application analysis and hardware captures on firmware 1.9. Initial driver commit `12df2245b10896bb9c826badfe5174bbf79d3edc`. GPL-3.0-or-later. |
| [X2 Linux](https://github.com/kiwi1005/aorus-waterforce-x2-linux) | `0e504b32bf0f0aacb7884b777ae745906348943b`; `docs/protocol.md`, `waterforce_linux/device.py`, telemetry/tests | F2.0 CPU display tested on X II 240; no full power-cycle claim. Documents F2 layout based on GCC CoolerDataApi.SendCoolerData47A5EElite. GPL-3.0-or-later. |
| [SignalRGB MR 1258](https://gitlab.com/signalrgb/signal-plugins/-/merge_requests/1258) | downloaded diff; blob `c262a6662588d11b7182213e6264ef0d467a9101`; `Gigabyte_AORUS_Waterforce_X_II.js`: Initialize, PollFans, setFanCurve, setPumpCurve, getSpeeds | Custom mode + flat curves, no B6 in speed loop. Pump minimum 1600 in this implementation is NOT adopted as a validated safe minimum. Firmware unspecified; MR alone does not establish hardware verification. |
| [OpenRGB MR 3224](https://gitlab.com/CalcProgrammer1/OpenRGB/-/merge_requests/3224) | downloaded diff, controller discovery/firmware query | Confirms 0414:7A5E, usage 0000:0002, output 6144. RGB feature speed is NOT cooling RPM control. |
| [Linux reset patch](https://lists.openwall.net/linux-kernel/2026/08/24/2070) | 2026-08-24, USB_QUIRK_RESET for 0414:7A5E | Reports disconnect/reconnect after resume. Does not verify Windows recovery or cooling fallback. |
| [waterc](https://github.com/antoArd/waterc) | `e481b29c5708a53c8c19aa0f0e66f5e92e47bfd5`; `Api/DeviceApi.cs`, `Handlers/PumpFanHandler.cs` | C# Linux proof of concept; same commands, saves after mode/curve changes. Does not establish fixed-RPM safety or suit direct Windows integration. GPL. |
| [FanControl API](https://github.com/Rem0o/FanControl.Releases/wiki/Plugins) | bundled `lib/FanControl.Plugins.dll`, reflection inspected | IPlugin2, controls and plugin-owned sensor lists; no documented getter for built-in CPU temperatures. Reset returns control to default; lifecycle may repeat. |
| [FanControl.DataServer](https://github.com/JesusRomero77/FanControl.DataServer) | `8f969e40768c0f9a90751933f1b8e9719ac1c1fa`; `Source/RpcReader.cs`: public IPCFactory.GetSensorClient and GetAllSensors | MIT reference inspected, not copied. Led to successful independent read-only queries of the installed FanControl 287 IPC. SensorValue.HasValue available; no sample timestamp. |

All new implementation is independent C# based on protocol facts, not a translation of GPL source. Upstream README says MIT but the repository contains no LICENSE file; do not invent a copyright grant. Maintainer should supply the original license before upstream redistribution. No vendor binaries or disassembly are included.

Public references reviewed do not supply a complete hardware-validated Windows FanControl implementation. No X II liquid-temperature sensor is established. RigDeck's host `liquidTemp` argument is not evidence of such a sensor.

Public GitHub API check on 2026-12-05 found no open/closed pull requests in the original plugin repository and RigDeck's latest release v0.8.3, matching the inspected checkout. RigDeck's existing test directory has no Waterforce-specific protocol suite; this branch adds independent mocked coverage rather than assuming upstream testing establishes safety.

## Comparison and design

| Topic | Original plugin | X II evidence / decision |
|---|---|---|
| Identity | 1044:7A4D | Separate generation 0414:7A5E; never match PID alone |
| Reports | Descriptor-sized, 99 prefix | Exactly 6144 output / 256 input on this device, including leading 99; no extra 00 report-ID prefix |
| RPM | Two 16-bit LE fields | Two 24-bit LE fields at 2..4 and 5..7 |
| Status bytes 8..11 | Treated partly as duty | Unknown on X II; retain raw, do not expose as duty or temperature |
| Temperature | Offsets 13/14 | Omit X II liquid sensor; not verified |
| Fan E6 | 99 E6 01 01 ... | 99 E6 00 01 followed by four temp/u16-BE RPM points |
| Pump E5 | Two packets plus B6 every update | E5 type=2 mode=0/4 documented; B6 persists, exclude from runtime |
| FixedRPM | Not used | Enum 3 exists but RigDeck excludes it; not verified, reject |
| Host CPU data | None | E0 differs for firmware 1.x/2.x; pure serializer first, no live transmission without approval and a genuine source |
| Failure safety | Swallowed exceptions, synchronous reads | Background serialized I/O, null stale values, bounded waits/reconnect, explicit errors; hardware autonomous fallback remains unknown |

Plan: default X II support is read-only. Prepare and test experimental serializers and runtime write policy independently; enable live controls only after approval and hardware validation. Candidate fan mechanism is a constant custom curve. Candidate pump mechanism is genuine Balanced/Turbo presets, not simulated continuous RPM. Do not select FixedRPM just because the enum exists. Do not send B6 from normal updates.

The plugin API itself has no built-in temperature getter, but the installed FanControl 287 public sensor IPC successfully supplies `/amdcpu/0/temperature/2` Core Tctl/Tdie plus CPU clock/load/power. The new optional adapter uses only public read-only methods through late binding, avoiding a second monitoring driver or copied IPC dependencies. It enforces RPC deadline/HasValue/numeric checks and rejects an unchanged CPU vector after 10 seconds using monotonic time. IPC provides no acquisition timestamp; reception timestamp is explicitly labeled and cannot prove internal hardware sample freshness. Service/UI transitions remain unverified. E0 stays physically blocked. Alternative HWiNFO shared memory adds an application dependency; a separate LHM reader adds driver/conflict concerns. A software fallback cannot protect after crash or USB loss.

## Read-only hardware results

Raw complete replies: `DiagnosticTool/phase2-readonly.log`. No repeated Phase 1 enumeration was needed. Commands were padded to 6144 bytes. Every reply was 256 bytes with matching 99/command echo.

| Query | Significant reply prefix | Decoding |
|---|---|---|
| D6 | 99 D6 02 00 01 | Firmware 2.0; byte 4 retained, not assigned a meaning |
| DE | 99 DE 01 | Model code 1, documented 360I/ICE; user calls device X II 360 |
| C7 | 99 C7 02 | Raw fan quantity 2 (do not change or assume actual number of installed radiator fans) |
| DD | 99 DD 06 00 | Fan Quiet (6), pump Balanced (0); keep exact raw values for rollback |
| D9 01 | 99 D9 01 01 00 03 E8 1E 03 E8 32 05 DC 50 09 C4 | Fan custom curve 0:1000,30:1000,50:1500,80:2500; currently not active |
| D9 02 | 99 D9 02 02 00 0A F0 1E 0A F0 32 0A F0 50 0A F0 | Pump stored custom curve 2800 flat; currently not active |
| DA | 99 DA 54 04 00 9E 0B 00 1E 5B 66 4E | Fan 1108, pump 2974 RPM; plausibility only, independent reference still pending |

Phase 1 unknown bytes 8..11 were 1E 5B 30 58, now 1E 5B 66 4E. No documented semantics or coolant sensor established.

## Environment and progress

- Plugin and diagnostic both target net9.0/HidSharp 2.1.0, with the bundled FanControl plugin API. The original diagnostic's mismatched 2.6.4 dependency has been reconciled.
- Official winget Microsoft.DotNet.SDK.9 version 9.0.321 installation completed after explicit approval and UAC confirmation.
- Unchanged baseline Release build passed before substantial C# edits (0 warnings/errors).
- Final plugin and DiagnosticTool Release builds pass (0 warnings/errors). Diagnostic runtime rolls forward to installed .NET 10 when using FanControl 287 IPC; first attempt on .NET 9 alone could not load its System.Runtime 10 dependency and was corrected before hardware logging.
- Current mocked suite: **124 passed, 0 failed, 0 skipped**, `dotnet test Tests/FanControl.GigabyteWaterforce.Tests.csproj -c Release`; report `Tests/TestResults/protocol-tests.trx`. Automated tests never open hardware. Includes serializers, captured fixtures, safety gates, partial-write faults, rollback, concurrency, lifecycle/reconnect, stale values, legacy synthetic fixtures, and separate fan/pump test abort/rollback coverage.
- Separate X II implementation registers fan/pump RPM only. Worker serializes I/O off the FanControl update thread, retries disconnected connections, invalidates stale samples and logs errors. Loading the plugin cannot activate X II controls/E0.
- First-generation wire layouts and stable sensor IDs retained, but repeated B6 saves removed. Legacy runtime-only pump effectiveness requires first-generation hardware validation; full backward compatibility is not claimed yet.
- Installed FanControl: version 287, registry InstallLocation `C:\Program Files (x86)\FanControl\`. Process running; executable path inaccessible from current process privileges. Deployment not performed.
- GIGABYTE Update Service running. No AorusLcdService found by service-name/display-name scan; this is not proof no competing HID client exists. No processes/services stopped.
- User independently confirmed white ICE and GCC Quiet-mode idle fan about 1000–1100 RPM/pump about 2800–2900 RPM. This broadly corroborates scale, not synchronized accuracy.
- Thirty successful continuous read-only samples: fan 993–1128 RPM, pump 2924–3004 RPM, CPU 47.750008–67.12501C, no sample CPU errors, modes Quiet/Balanced throughout. Raw local evidence `DiagnosticTool/phase2-monitor.jsonl` (ignored, retained). An initial CPU IPC runtime-load failure precedes the successful trace and is preserved as an error record. Unknown status bytes are retained, not assigned temperature semantics.
- Verified trace TX command set: C7,D6,D9,DA,DD,DE only. No E0,E5,E6,B6.
- After explicit fan-test approval, the live 1200-RPM fan test completed all 10 samples with exit code 0 and verified rollback. Baseline fan/pump 1014/2961 RPM. Last five fan samples 1203–1319 RPM (median 1265), final sample 1203; pump 2923–2961 RPM; CPU 49.50–57.88C. Original Quiet/Balanced modes and original fan curve read back restored at 14:19:54 +02:00. No pump, E0 or B6 writes. Details and complete sample table in `docs/waterforce-x2-hardware-results.md`; raw local trace `DiagnosticTool/fan-test-live.jsonl`.
- Fifteen post-restoration read-only samples: fan 1014–1073 RPM, pump 2917–3005 RPM, CPU 49.75–60.38C; Quiet/Balanced throughout and both stored curves unchanged. Raw trace `DiagnosticTool/fan-test-post-restore.jsonl`. This verifies a short runtime fan response and restoration, not the full range or long-term temperature independence.
- Separate pump-test CLI prepared and mocked, with shared baseline/CPU validation, documented Turbo-only selection followed by original Balanced restoration, mode/curve readback, 12-second ceiling and stricter >5% pump-drop abort. Read-only `pump-test` plan exercised with no live flag. Proposal in `docs/waterforce-x2-pump-test.md`; Stage B was subsequently approved and executed below; E0/deployment approval remains pending.
- README includes actual installed path, exact backup/copy commands, rollback, recovery and limitations. Local upstream PR draft in `docs/upstream-pr-draft.md`; no remote action.
- Research transport note is internally inconsistent about report-ID terminology; live Windows successful report framing is authoritative for this implementation.

## Acceptance matrix

| Capability | Status |
|---|---|
| X II identity, firmware query, model query | Verified on physical hardware (PowerShell) |
| Fan/pump RPM continuous logging | Verified on physical hardware (30 samples) |
| Fan/pump RPM accuracy | User GCC idle reference corroborates scale; precise simultaneous comparison remains blocked |
| Fan control physical response | Verified on physical hardware for one short 1200-RPM flat-curve test with restoration; full range/continuous use unverified; FanControl control not registered |
| Pump control physical response | Verified on physical hardware: Turbo 3238–3257 RPM, then Balanced 2931–2990 RPM with original modes/curves restored; continuous/custom-RPM control unverified; FanControl control not registered |
| Genuine liquid-temperature sensor | Unsupported by current evidence; omitted |
| Firmware-specific E0 | Serializers/1.5s policy verified by automated tests; genuine CPU IPC read on hardware; physical E0 blocked pending freshness validation and approval |
| GCC independence / crash, sleep, reboot, USB fallback | Blocked pending controlled validation |
| Automated tests / Release build | Verified by automated tests: 124 passing; both Release builds pass |
| Original X compatibility | Synthetic layout regression tests pass; removal of recurring B6 needs first-generation physical validation |
| Flash endurance | Runtime B6 blocked; policy verified by automated tests |
| Reconnect / stale data / failure handling | Verified by automated tests; physical sleep/USB/crash scenarios remain blocked |
| Documentation / installation / rollback | Implemented; deployment instructions untested and require approval |

Next: the separately approved revised 1500 trial reproduced a low-RPM report and stopped again. Do not retry or expose a fan slider; obtain targeted GCC USB capture evidence using docs/waterforce-x2-usb-capture.md. Capture-tool installation permission and GCC availability are pending. Pump preset switching has produced a physical response, but this is not variable-RPM pump control. E0, continuous FanControl control and deployment remain separate unapproved steps. Independent unattended operation and hardware-autonomous fallback are not established. No stress, reset, firmware or persistence tests planned.


## Stage B outcome and next controlled validation

- Separately approved pump test completed 10 samples with exit code 0. Baseline 2988 RPM; Turbo settled at 3238–3257 RPM; CPU stayed 49.75–58.75C. Fan Quiet remained unchanged. Only two pump E5 writes; no E6/E0/B6/fan writes.
- Original identity, both curves and Quiet/Balanced modes restored at 14:27:24 +02:00. Post-restoration pump 2931–2990 RPM. One isolated fan 1569-RPM packet occurred after restoration and is retained as unresolved; 30 further read-only samples showed fan 1012–1115/pump 2933–3008 RPM, unchanged modes, no recurrence. Full evidence in `docs/waterforce-x2-hardware-results.md` and three local pump JSONL traces.
- Official ICE specifications: https://www.gigabyte.com/CPU-Cooler/AORUS-WATERFORCE-X-II-360-ICE/sp — pump 2500–3000 +/-10%, fan 800–2400 +/-10%, three radiator fans. Observed Turbo is within tolerance. C7 value 2 is a raw code of unresolved encoding.
- Corrected new ICE fan target ceiling to 2400 (conservative floor 1000), distinct from RigDeck's generic GCC 2800 software envelope. Original inactive 2500-RPM vendor curve point remains restorable verbatim. Normalized target mapping now 1000..2400; no linear physical-PWM claim. Runtime controls restricted to tested ICE/model 1, firmware 2.0; other models/firmware remain monitoring-only.
- Bytes 8/9 correlate with channel changes (fan 30->37, pump 91->100); retain as candidate drive readback, not temperature or established duty units. Bytes 10/11 unknown.
- Target-specific 1000/1500/2000/2400 fan-test plans exercised READ-ONLY, no live flag. New targets are not approved or executed. Prepared CLI includes per-sample mode validation and the same rollback/CPU/RPM protections. Tests cover request ceiling, unverified model/firmware gating and mocked target serialization/rollback. Current suite 124 passing; Release builds pass without warnings/errors.
- Host E0 remains physically blocked. Short constant fan/pump preset tests do not establish long-term independence from host telemetry or safe autonomous fallback. No recommendation to remove GCC or run unattended.


## Range-group abort checkpoint

- Approved group completed 1000 RPM, then stopped at 1500 on the relative CPU-rise guard (last sample 59.875C). The accompanying 885-RPM fan dip remains unexplained. 2000/2400 were not sent. Original curve and Quiet/Balanced restored with matching readback at 14:41:12.910 +02:00.
- Post-abort 15 read-only samples: fan 1013–1099/pump 2925–2997 RPM, CPU 52.38–62.88C. Sixty additional read-only samples: fan 1012–1127/pump 2916–3011 RPM, CPU 45.38–58.38C. CPU also rose >10C during read-only operation; causation of the aborted test is not established.
- Old fan trace omitted explicit CPU baseline and used a generic abort message. New code logs baseline and individual faults, performs read-only stable-temperature preflight, and preserves all existing limits. Higher targets add a tighter 950-RPM fan-dip guard. No new hardware run has exercised these changes.
- Current suite: 124 passing; Release builds pass. Original staged group remains stopped; a revised three-target proposal is concrete/reviewable in `docs/waterforce-x2-fan-range-retry.md` and needs new approval. No commits, pushes, deployment, E0, flash or firmware work.


## Reproduced fan-transition fault checkpoint

- Revised group separately approved. Stable preflight baseline 60.125008C, fan 1075/pump 2974 RPM. Six live samples then ended at fan 910/pump 2991 RPM, CPU 53.6C: the 950-RPM fan-dip guard aborted while CPU fell. No thermal-limit relaxation or additional retry.
- Original curve and Quiet/Balanced restored at 14:50:55.916 +02:00. Post-restoration 15 read-only samples: fan 1003–1108/pump 2935–2996 RPM, CPU 47.75–60C. 2000/2400 never attempted.
- Both 885/910-RPM reports coincide with byte 8 changing 30->48 about 4–5 seconds after E6. Preserve as unresolved transition evidence, not proof of PWM meaning, physical stall or temperature. Reference source agrees with framing/endianness; it does not resolve this behavior. Full replies are new fixtures; no filtering.
- Live fan CLI targets >=1500 are now blocked before CPU/device-control access. Other serializers remain offline tools; FanControl X II controls remain unregistered. Current suite 124 passing; Release builds pass.
- No Wireshark/USBPcap executables/service were found in the checked paths; no GCC uninstall entry found (portable copy still possible). Official signed installers/package metadata and device-filtered capture procedure researched in docs/waterforce-x2-usb-capture.md. Request installation approval and confirm GCC availability before any install/launch. USBPcap maintainer requires manual restart; no USB reset/reboot or capture is performed automatically. Any GCC Apply/B6 or host-telemetry traffic needs a separately reviewed capture scope.

## Capture tools: installation checkpoint (superseded below)

The user approved installing Wireshark and USBPcap. Both official installers downloaded and Authenticode-verified (Wireshark Foundation/Tomasz Mon); hashes and installer-behavior review recorded in docs/waterforce-x2-usb-capture.md. Wireshark 4.6.10 MSI launched with reboot suppression and is waiting at Windows UAC. USBPcap 1.5.4.0 is verified but not yet started. No reboot, USB reset, GCC launch/install, capture or new cooling command. GCC availability remains unconfirmed.

## First approved GCC idle capture completed

Both approved capture tools installed successfully. The user restarted Windows and installed/launched GCC personally. USBPcap driver/interface verification and cached hub connection information confirmed the cooler on USBPcap3, address 7 (physical port 17). With separate user approval, one 30-second passive filtered capture completed, with no GCC interaction, cooler commands from this agent, or retry. All 172 PCAP records are complete and restricted to the cooler; raw artifacts remain ignored under `.research/captures/`. Thirty-six DA replies support the existing 24-bit RPM parser against the user's broad GCC screen reading. Eleven E0 packets recur every ~2.57 seconds in this session and populate additional fields beyond our offline CPU-only serializer. No E5/E6/B6 occurred. This does not resolve the transition fault or authorize E0 replay. Detailed evidence, bytes, SHA256 and limitations are in docs/waterforce-x2-usb-capture.md. No C# behavior changed; latest prior validation remains 124 offline tests/clean Release builds. No commits, pushes or deployment.

## Manual GCC preset capture and regression validation

After one preflight-timing cancellation and one unregistered automated UI selection, a separately coordinated manual capture recorded GCC fan Balanced -> Quiet with pump Balanced maintained, including a repeated Quiet Apply group. Six E5 reports and three B6 saves were captured; no E6. Actual mode bytes/padding match the independent C# serializer. Balanced lasted 11.686 seconds before the first Quiet write; fan 1251–1648 and pump 2818–2940 RPM during that interval. Twenty later DA replies after the repeated Quiet were fan 1147–1253/pump 2785–2907 RPM. Intermittent screenshots and wire data are preserved without claiming continuous automated guarding.

Read-only inspect afterward verified DD Quiet/Balanced and both original D9 curves unchanged. Full hashes/timestamps and the actual nine-command sequence are in docs/waterforce-x2-usb-capture.md. Three complete captured E5 output fixtures plus provenance now test byte-for-byte mode framing; **127 offline tests pass**, and both Release builds pass without warnings/errors. The plugin still registers X II monitoring only. No custom-curve behavior, E0 replay/freshness, unattended recovery or >=1500 CLI safety is established by this preset trace; those remain outstanding. No new hardware test is automatically authorized by completion of this group.

## Exact-hardware E6 verification

The separately approved [GCC custom-curve capture](waterforce-x2-gcc-custom-capture.md) recorded the existing unedited curve on firmware 2.0 ICE. Full E5 Customized/E6 packets match the C# serializers byte-for-byte, including 6144-byte padding. GCC's observed order was fan mode, pump Balanced, fan E6, B6; no assumption is made that redundant pump/flash writes are required for volatile control. Fan rose from ~1280 into 1795–1894 RPM around 4.75–7.7 seconds after E6; the earlier flat-1500 dip did not recur under these different conditions. The post-Quiet 2080-RPM transition value remains visible in raw evidence.

Manual custom-mode duration was 36.889579 seconds rather than the intended 10; this is explicitly documented as a timing deviation. Intermittent screenshots are not continuous automated guards. No further manual timed control experiment is proposed here. Read-only DD/D9 afterward confirmed Quiet/Balanced and both original curves unchanged. Native/GCC-free flat-target safety and real-host telemetry freshness remain unverified; the >=1500 CLI block and monitoring-only registration remain. Two new captured-report cases bring the suite to **129 passing offline tests**, and both Release builds are clean. No runtime control-policy change, deployment, commit or push.

## Automated GCC-free validation prepared, not executed

The user asked to proceed toward completion. Cancellation is now propagated to E5/E6 runtime batches and checked before every report and around query drain/read boundaries. Tests reproduce expired-baseline and mid-batch cancellation and verify rollback without late test writes. The ordinary higher-target CLI block remains; a separate 1500-only diagnostic is explicitly gated and requires final target response, rather than treating absence of a guard fault as success. Known-controller checks run during live sampling. Cache ages for both generations now use monotonic elapsed time.

Added read-only CPU IPC check (no HID), and a plan-by-default administrative runner to stop/restore only GCC.exe and AorusLcdService around one newly approved test. No live flag or service action has been executed. Detailed scope, exact packets, limits, soft-deadline caveats, original-state backup and further completion gates are in [GCC-free validation](waterforce-x2-gcc-free-validation.md). Both Release builds are clean; **145 mocked tests pass**; script parsing/default plan and CLI read-only preview pass. The preview emitted no control commands. No deployment, commit or push.

## Approved GCC-free group blocked before cooling writes

The user approved opening existing FanControl and temporarily stopping GCC/service for one native test. FanControl 287 opened; its old installed plugin logged no sensors, but genuine CPU IPC readings worked. One setup-only invocation stopped before any component change because GCC UI was already closed; the check was adapted to accept that valid state. The subsequent runner stopped the service, but its process lingered after SCM reported Stopped. The CLI's controller guard rejected it before HID opening. **No E5/E6/E0/B6 or 1500 demand was sent.** The service restarted; GCC UI restart was requested, and the user reported GCC crashed. Readback D6/DA queries subsequently timed out. No physical control retry was performed.

A read-only isolation check verified the original service PID actually exited, queried only DA with FanControl still running, and restored the service; DA still timed out. CPU observations remained around 55–57C. The service runner now waits for original-process exit as well as SCM status. Per the user's preference, it leaves GCC UI closed by default; optional future UI restoration uses the observed LaunchGCC.exe/working directory, not direct GCC.exe. These revised live paths have not been rerun.

The installed old DLL's Connect IL was inspected without executing it: constants are VID 1044/PID 7A4D, so it was not an X II owner. Nevertheless the user explicitly requested removing it and using only this build.

## User-authorized monitoring-only installation

At **17:14:47–17:14:48 local time on 2026-12-05**, FanControl was stopped, its old plugin and HidSharp backed up locally, and only the named old plugin DLL was removed/replaced in `C:\Program Files (x86)\FanControl\Plugins`. No configuration file was explicitly edited. HidSharp was already byte-identical to this build's 2.1.0 dependency and was retained.

- Old plugin SHA256: `5A639A9DC62BADE2B4A121DDD734F7003594DAFD56032D6BDAC3492B947F248E`.
- Installed monitoring-only plugin SHA256: `0411960A849EEE3A5AE17F149B3F9B432A71E2C806AF26ABD83DC9C0132FE044`.
- Retained HidSharp SHA256: `61EB2E22A5620D789A23D389F1AF9D38FAFF4D85F46ADEDBC28FB22CFEC61BF9`.
- Backup: `.research/deployment-backups/20261205T151447197Z/`.

FanControl reopened with the existing userConfig.json. Its log at 17:15:09 confirms this plugin's experimental monitoring-only path loaded; at 17:15:10 it logs a bounded 750-ms timeout, without the prior no-sensors initialization error. Readings are unavailable, not fabricated; X II controls/E0 remain disabled. A DA-only probe while old FanControl was stopped also timed out. Therefore replacing the old DLL has not resolved communication, and the old DLL is not established as the cause.

An attempted next diagnostic to stop **both FanControl and remaining vendor readers**, issue only known status/configuration queries, then restore FanControl/service while leaving GCC UI closed was rejected by automatic approval review: no explicit authorization for that new combined stop-all-readers group. **That tool call did not execute.** It remains pending explicit approval; do not bypass the rejection or run control tests while communication is unresolved. The original task remains incomplete: full GCC-free control is not claimed. Source/build history, backups and diagnostic artifacts remain local; no commits/pushes.

## Approved complete reader isolation and transport evidence

The user then explicitly approved that exact read-only group. FanControl/vendor readers were stopped and actual service-process exit verified before the sole DA probe, which still timed out. No control/host/flash command was sent. The service and FanControl with our installed DLL were restored; GCC UI stayed closed. The prior automatic-approval block is resolved, not bypassed.

Passive USB capture afterward confirms eight D6 queries reached OUT endpoint 02 and completed successfully, with no input completions in ~29 seconds. A direct Windows FileStream 99 DA probe (no HidSharp) also timed out after 2 seconds, with unchanged exact HID identity/descriptors. This rules out blaming the old DLL or solely our HidSharp read wrapper; it does not distinguish device firmware from the host receive path. Running AorusLcdService did not emit E0 in the captured interval, so do not equate service status with active telemetry.

Detailed evidence and local artifacts are in the GCC-free validation document. A manual normal Windows restart is the next recovery checkpoint; no USB reset, cooler power loss, firmware operation or further cooling test is performed automatically. The source probe gained only an optional exact PID filter; DiagnosticTool builds cleanly, and the most recent mocked suite remains 145 passing. New monitoring-only plugin remains installed/loaded; no commits/pushes.

## Post-reboot receive-path failure persists

The user rebooted normally (boot 17:35:20.5 local time). With FanControl/GCC UI initially absent, D6 still timed out; the original direct Windows DA probe also timed out with unchanged identity/lengths. The parsed HID report descriptor explicitly declares report ID 99 for input256/output6144. A single standard input-state read returned an invalid all-zero buffer and is not exposed as telemetry or adopted for polling. Full evidence and Microsoft API reference are in the validation document.

The user then opened FanControl; our installed monitoring-only plugin loaded, and CPU IPC observations were genuine/changing (53–63C), while cooler reads still timed out. No arbitrary initialization, fan/pump, flash, firmware, USB reset or power command has been attempted. A cold powered-off recovery would require separate explicit agreement; a normal reboot alone has not restored input. Full GCC-free control remains incomplete, and no new cooling test is ready to run.

Latest hardware checkpoint: the2026-12-05 22:40 local time native1500 fan test **passed with GCC/service absent**, including actual target response, exact restoration, and settled RPM after normal FanControl restart. See [results](waterforce-x2-gcc-free-validation.md). Full range, a new GCC-free pump response, continuous FanControl control integration and fault/restart/resume remain outstanding. A separate [remaining-control proposal](waterforce-x2-remaining-control-test.md) and gated CLI are prepared; no new hardware approval is inferred. Current validation168 passing mocked tests; no local commits or remote publication performed.

Current checkpoint superseding the prepared-only note above: the remaining group was explicitly approved and ran. **2000 passed; 2400 aborted on947 RPM; pump skipped.** Original configuration and settled physical RPM were verified afterward. CLI/runner now block repetition of that failed fan group without a new reviewed approach; no guard was lowered. An [independent pump-only group](waterforce-x2-gcc-free-pump-response.md) is prepared but not yet approved/executed.172 mocked tests pass. No control-capable FanControl build has been deployed.

Latest checkpoint: independent GCC-free pump Turbo/Balanced response **passed at23:03 local time**, including measured increase, original configuration and physical restoration. The failed direct2400 fan group remains blocked. [New fan-ramp proposal](waterforce-x2-fan-ramp-test.md) tests mode deduplication at1500→2000→2400 with unchanged950 floor; it is not yet a physical fix.179 mocked tests pass, Release builds clean. The installed monitoring DLL remains SHA256030F..., while the new runtime-helper library is a local candidate only. No commit/push performed.

Current integration checkpoint(2026-12-06): native pump switching and unchanged-mode fan ramp1500/2000/2400 passed; direct Quiet→2400 remains failed and blocked. Opt-in worker-owned IPlugin2 controls and [actual host-interface/conditional deployment scope](waterforce-x2-plugin-integration-test.md) are ready locally,219 mocked tests pass, Release/API construction checks clean. No candidate deployment or host-interface control test has yet occurred. Installed DLL remains030F...monitoring; source candidate61B52...is staged only. No commit/push.
