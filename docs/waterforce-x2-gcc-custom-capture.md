# GCC custom-curve capture — approved and completed

## Purpose and current evidence

The completed preset capture established actual E5 fan Balanced/Quiet, pump Balanced and B6 save framing on firmware 2.0 ICE. It contained no E6. The prior plugin-generated flat-1500 trials reported fan dips (885/910 RPM) and remain blocked. This proposed vendor-operated test investigates custom-mode/curve command order without editing or inventing a curve. It does not authorize a retry of the blocked CLI operation or replay of captured packets.

Read-only hardware inspection at 2026-12-05 16:31:29 local time confirmed:

- Identity `0414:7A5E`, firmware 2.0, model ICE.
- Original modes fan Quiet, pump Balanced.
- Stored fan custom curve: **0C/1000, 30C/1000, 50C/1500, 80C/2500 RPM**.
- Stored pump custom curve: **2800 RPM at 0/30/50/80C**.

These are the original inactive curves, not newly proposed values. The existing fan curve's 2500-RPM high-temperature point exceeds the plugin's 2400-RPM limit for new demands; no such new target is enabled. Activating that existing curve, even briefly, is a new cooling test and needs explicit approval. It may reproduce the unresolved transition dip. No custom point is to be edited.

## One attended group

1. Recheck exact identity/address, Quiet/Balanced modes and both original curves using read-only queries before capture. Cancel if different. Ensure no FanControl or DiagnosticTool controller remains running. GCC remains the sole active controller.
2. Obtain five visible GCC temperature samples below 65C and spanning <=3C within 20 seconds. Record latest value as baseline and ensure fan/pump meet the existing guards. No stable window means no control actions and no automatic retry.
3. Begin one passive capture filtered only to the cooler, maximum **120 seconds**. The longer observation window allows manual coordination; the custom-mode hold remains **10 seconds**. Do not select or Apply anything before the capture-start signal.
4. The user selects **fan Customized without clicking Apply**. Inspect the displayed points against the backed-up curve above. If the displayed curve differs or cannot be verified, select Quiet again without Apply and cancel the experimental leg. Do not drag points or substitute assumed defaults.
5. Once that check passes, the user clicks **Apply once**, leaves pump selection **Balanced**, watches temperature/RPM continuously, waits **10 seconds**, then selects **fan Quiet and clicks Apply once**. On a guard trip, return to Quiet immediately instead of waiting. No second custom trial.
6. Observe Quiet/Balanced recovery for at least 15 seconds, stop the bounded capture, and perform read-only DD/D9/DA checks after GCC interaction has finished. Verify both original curves unchanged. Preserve all submissions, replies, status values, timing and repeated vendor writes if any.

## Guards, restoration and scope

Abort the experimental leg if CPU >75C or rises >10C from baseline; fan <950 or >3200 RPM; pump <2500 or >3300 RPM; unexpected mode/curve; frozen display; or UI/capture failure. Manual user observation is required; intermittent agent screenshots do not constitute a reliable once-per-second automated safety loop. Capture may continue passively through restoration, within its hard ceiling.

Restore fan Quiet with pump Balanced selected. If restoration cannot be confirmed, stop and request manual restoration; never repeat speculative control commands. If temperature continues rising and restoration is unavailable, shut down Windows normally. Never stop pump power or reset USB.

Approval must include **GCC's possible B6 flash saves** and reapplying the selected Balanced pump configuration when Apply is clicked. No pump-mode toggle, pump-curve edit, fan-curve edit, ZeroRPM, firmware/RGB/LCD operation, service stop, host-telemetry replay, plugin deployment, commit or push is included. This does not authorize additional targets/tests or remove the >=1500 CLI block.

The bounded capture helper is `.research/installers/capture-cooler-custom.ps1`. The procedure above was approved; actual execution and its timing deviation are recorded below. This result cannot alone prove continuous fan control, E0 freshness, crash fallback or GCC-independent unattended operation.

## Execution and restoration

The user explicitly approved this group. Read-only preflight at **16:34:53 local time on 2026-12-05** confirmed firmware 2.0 ICE, Quiet/Balanced and both original curves unchanged (`DiagnosticTool/pre-gcc-custom-readback.jsonl`). GCC was initially on its home page; the user opened the cooler FAN Control page without changing settings. Five visible baseline observations at **16:36:20.577–16:36:25.187** completed in **4664 ms**: CPU **57C** throughout, fan **1319 then 1303 RPM**, pump **2904 then 2907 RPM**. The baseline met the existing conditions; the relative CPU abort threshold was therefore 67C.

One capture ran **16:36:41.710–16:38:41.729**, filtered to the reconfirmed cooler on USBPcap3/address 7. The user selected Customized without Apply; the displayed points matched the read-only backup and were not edited. The user then applied Customized and restored Quiet, confirming restoration in chat. No automated cooling click or plugin/harness control command occurred in this group.

**Timing deviation:** wire timestamps show Customized remained active for **36.889579 seconds**, not the planned 10 seconds. An explicit restore instruction was issued when the display still showed Customized. No further custom test or automatic retry was performed. Do not describe this as a successful 10-second bounded test or repeat tightly timed manual tests on the assumption that chat/UI latency can enforce a deadline. The passive capture did enforce its separate 120-second ceiling. Future control experiments need an independently enforced control/rollback deadline.

At **16:38:24**, GCC showed Quiet/Balanced, CPU 55C, fan 1283/pump 2865 RPM. At **16:38:48**, more than 30 seconds after the captured Quiet command, it showed Quiet/Balanced, CPU 59C, fan 1296/pump 2978 RPM. These are intermittent screenshots, not continuous automated guarding.

At **16:39:06**, a read-only DiagnosticTool inspect confirmed DD **Quiet/Balanced** and both D9 curves identical to the pre-test backup; DA fan **1194**, pump **3084 RPM**. Log `DiagnosticTool/post-gcc-custom-readback.jsonl`. No E0/E5/E6/B6 was sent by this diagnostic invocation. Neither curve was edited or replaced.

## Raw capture and exact protocol evidence

Artifact `.research/captures/gcc-custom-20261205T143641Z.pcap`, **1690623 bytes**, SHA256 `F3A7EBBACB5356821ED54B2E88C31EBF0FA558CD2FC00F4FE99918AAF7622F46`. TShark/capinfos and the independent parser verified **938 complete PCAP records**, no truncated last record, only bus 3/address 7, and all USB statuses success. Recorded traffic spans **119.728650 seconds**. PCAP, full packet JSONL, report summary and stage RPM samples remain local/ignored; no capture process remains.

There are **205 DA requests/replies**, **47 E0**, **4 E5**, **1 E6**, **2 B6**, and **1 D9 request/reply**. D9 followed custom-mode selection and returned the unchanged backed-up fan curve. Initial injected descriptor records are not treated as actual GCC initialization.

| Time (local time) | Frame | Meaningful command prefix; remaining bytes zero to 6144 |
|---|---:|---|
| 16:36:58.857032 | 141 | `99 D9 01` read fan curve |
| 16:37:40.129711 | 457 | `99 E5 01 01` fan Customized |
| 16:37:40.142202 | 459 | `99 E5 02 00` pump Balanced |
| 16:37:40.157317 | 461 | `99 E6 00 01 00 03 E8 1E 03 E8 32 05 DC 50 09 C4` original fan curve |
| 16:37:40.172215 | 463 | `99 B6` save |
| 16:38:17.019290 | 733 | `99 E5 01 06` fan Quiet |
| 16:38:17.032822 | 735 | `99 E5 02 00` pump Balanced |
| 16:38:17.051816 | 737 | `99 B6` save |

This verifies **fan mode -> pump mode -> fan curve -> save** for this GCC custom Apply. It does not show that reapplying pump mode or saving flash is necessary when changing only a volatile fan demand; do not add redundant pump/flash writes to the plugin based solely on vendor ordering.

## RPM response and limits of the result

| Interval | DA replies | Fan RPM | Pump RPM |
|---|---:|---|---|
| Quiet before custom write | 100 | 1198–1434 | 2858–3069 |
| Customized before Quiet write | 60 | 1275–1894 | 2865–3065 |
| After Quiet, including transition | 45 | 1213–2080 | 2861–3016 |

The first five custom-mode replies at **1.829–2.563 seconds after E6** were fan 1275–1282 RPM with status byte 8 = 37. At **4.753 seconds**, fan was 1795 and byte 8 = 59; at **5.143 seconds**, fan was 1863. No 885/910-RPM dip recurred. Unknown status-byte semantics remain unproven. The post-Quiet 2080-RPM reading is retained as a transition observation, not filtered away or treated as a new steady-state Quiet target. E0's research-backed CPU byte ranged **55–61**, below the test's 67C threshold; it is not an independent hardware-temperature source.

This is a **different curve and initial state** from the earlier flat-1500 trials, with GCC supplying live E0 and B6 saves. Its result does not isolate which difference matters or establish that a guessed packet change would fix the earlier dip. No captured RPM crossed the existing limits, but screenshot cadence and the manual timing deviation prevent claiming an enforced live safety loop.

The full captured Customized E5 and fan E6 are regression fixtures. The existing independent C# serializer matches both **byte-for-byte across all 6144 bytes**. Both Release builds pass without warnings/errors; **129 offline tests pass**. No production control behavior changed. The >=1500 CLI block, no-E0/B6 runtime policy and monitoring-only X II plugin registration remain in place. No deployment, commit or push occurred.
