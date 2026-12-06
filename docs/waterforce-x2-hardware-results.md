# Waterforce X II hardware results

Latest status (2026-12-06): the actual plugin-interface test and conditional deployment subsequently passed and installed candidate61B52... . A later ordinary slider transition reported907 fan RPM and fault-latched after original restoration, so reliable everyday entry remains unresolved. At12:24 local time automatic paired-card setup was applied, and FanControl now monitors with both Waterforce controls off. The separately approved12:28–12:29 [pump2800 prerequisite probe](waterforce-x2-pump2800-probe.md) confirmed mode/storage readback but failed its measured speed-response criterion. Original Quiet/Balanced modes, both curves, settled RPM and normal monitoring were verified afterward; no retry. Full temperature-dependent presets, variable pump control and fan stop are not deployed. Historical entries below describe their respective earlier stages.

Device: white AORUS WATERFORCE X II 360 ICE, `0414:7A5E`, firmware 2.0, model 1. Date: 2026-12-05 (local time zone). These are limited physical observations, not a full-support or unattended-safety claim.

## Stage A: approved 1200-RPM fan test

The user explicitly approved the bounded fan-only proposal. DiagnosticTool ran with the live fan flag and completed all 10 samples with exit code 0. No test-aborted or rollback-failed record was produced.

| Sample | Fan RPM | Pump RPM | CPU C (rounded) |
|---|---|---|---|
| 1 | 1014 | 2961 | 49.8 |
| 2 | 1014 | 2961 | 49.5 |
| 3 | 1065 | 2950 | 50.1 |
| 4 | 1102 | 2950 | 52.5 |
| 5 | 1069 | 2950 | 57.9 |
| 6 | 1265 | 2950 | 56.3 |
| 7 | 1275 | 2923 | 54.9 |
| 8 | 1227 | 2923 | 53.6 |
| 9 | 1319 | 2953 | 52.6 |
| 10 | 1203 | 2953 | 51.8 |

Baseline status immediately before the first cooling write was fan **1014**, pump **2961** RPM. Fan Customized mode read back correctly after E5/E6; pump mode stayed Balanced. Fan rose after roughly five samples. Last five fan values were 1203–1319 RPM, median 1265 (about 5.4% above target). Final sample was 1203 RPM. This supports a physical response to the flat fan curve; it does not establish exact RPM regulation, a linear duty relationship or any other target/range.

CPU range: 49.500008–57.875008C. Pump range: 2923–2961 RPM. No abort threshold was reached.

Exact state-changing prefixes (each padded to 6144 bytes):

1. `99 E5 01 01`
2. `99 E6 00 01 00 04 B0 1E 04 B0 32 04 B0 50 04 B0`
3. `99 E5 01 01` (rollback)
4. `99 E6 00 01 00 03 E8 1E 03 E8 32 05 DC 50 09 C4` (restore stored fan curve)
5. `99 E5 01 06` (restore Quiet)

Trace audit found no pump E5 type=2, pump E6, E0 or B6 writes. Complete raw evidence is retained locally in `DiagnosticTool/fan-test-live.jsonl`.

## Restoration verification

At **14:19:54 +02:00**, cleanup logged `restored: true`: fan Quiet (6), pump Balanced (0), original fan custom curve matched exactly. A subsequent fresh connection reread both original curves unchanged.

Fifteen read-only post-restoration samples then showed:

| Quantity | Observed range |
|---|---|
| Fan | 1014–1073 RPM |
| Pump | 2917–3005 RPM |
| CPU | 49.750008–60.375008C |
| Modes | Quiet / Balanced throughout |

No further cooling writes occurred during this observation. Evidence: `DiagnosticTool/fan-test-post-restore.jsonl`.

## Established and unresolved

- Verified on this firmware 2.0 ICE unit: a single 1200-RPM constant fan curve takes effect without B6 or E0 during the short test, and the original fan curve/Quiet mode can be restored with matching readback and physical RPM returning to baseline.
- Not established: other fan speeds, continuous FanControl curves, long-duration behavior, host-temperature independence over time, pump custom/variable-RPM control, hardware watchdog/fallback, crash/USB/sleep/reboot safety or GCC independence.
- Stage B was subsequently approved and executed below. E0, persistence and deployment remain unapproved/unexecuted.
- Work remains local and uncommitted; no changes have been pushed to the fork.

## Stage B: approved pump Turbo / Balanced test

The user separately approved Stage B. At **14:27:13 +02:00**, baseline was fan **1074 RPM**, pump **2988 RPM**, CPU **49.750008C**, modes Quiet/Balanced. All ten samples completed with exit code 0 and no abort or failed rollback.

| Sample | Fan RPM | Pump RPM | CPU C (rounded) | Modes |
|---|---|---|---|---|
| 1 | 1074 | 2988 | 49.8 | Quiet / Turbo |
| 2 | 1018 | 2988 | 49.9 | Quiet / Turbo |
| 3 | 1059 | 3238 | 54.3 | Quiet / Turbo |
| 4 | 1074 | 3238 | 54.5 | Quiet / Turbo |
| 5 | 1037 | 3257 | 58.8 | Quiet / Turbo |
| 6 | 1067 | 3257 | 57.0 | Quiet / Turbo |
| 7 | 1117 | 3257 | 55.4 | Quiet / Turbo |
| 8 | 1083 | 3251 | 54.0 | Quiet / Turbo |
| 9 | 999 | 3251 | 52.9 | Quiet / Turbo |
| 10 | 1093 | 3241 | 51.8 | Quiet / Turbo |

After two samples, pump was **3238–3257 RPM**, about 8–9% above baseline. DD reported fan Quiet/pump Turbo throughout. This establishes physical preset response, not continuous pump RPM control.

Only state-changing prefixes **99 E5 02 04** and **99 E5 02 00** were sent, one each, padded to 6144 bytes. No fan, E6, E0 or B6 writes. Evidence: `DiagnosticTool/pump-test-live.jsonl`.

At **14:27:24 +02:00**, rollback matched original identity, Quiet/Balanced modes and both curves exactly. Fifteen subsequent read-only samples: pump **2931–2990 RPM**, CPU **49.125008–58.125008C**, unchanged modes. Fan generally **993–1125 RPM**, with one **1569 RPM** reading at 14:27:46. Its raw prefix was `99 DA 21 06 00 82 0B 00 1E 5B F5 5A 00 00 00 00`; the packet is retained, not filtered/reinterpreted. Evidence: `DiagnosticTool/pump-test-post-restore.jsonl`.

Thirty additional read-only samples: fan **1012–1115**, pump **2933–3008 RPM**, CPU **47.250008–60.750008C**, Quiet/Balanced throughout, no repeated spike. Cause of the isolated reading remains unresolved. Evidence: `DiagnosticTool/pump-test-followup.jsonl`.

## Official ratings and status-byte observations

[GIGABYTE ICE specifications](https://www.gigabyte.com/CPU-Cooler/AORUS-WATERFORCE-X-II-360-ICE/sp) list pump **2500–3000 RPM +/-10%**, fans **800–2400 RPM +/-10%**, and three radiator fans. Observed Turbo maximum 3257 is within published tolerance. C7 reply 2 remains a raw code of unresolved encoding, not evidence that only two fans are installed.

NEW ICE fan requests are capped at 2400 RPM with conservative 1000-RPM floor. The captured inactive vendor curve's 2500-RPM point is preserved for exact rollback; it is not a new requested operating target. The low-level generic protocol envelope is distinct from this runtime model-specific guard.

Bytes 8/9 correlate with channel changes: fan test byte 8 **30 -> 37** while byte 9 stayed 91; pump test byte 9 **91 -> 100** while byte 8 stayed 30. This supports a drive/duty-like readback hypothesis, not temperature. Exact semantics/scaling remain unestablished; no duty sensor is exposed. Bytes 10/11 remain unknown; no coolant-temperature claim.


## Stage C: approved fan-range group stopped by its safety guard

The user approved 1000/1500/2000/2400-RPM targets as one bounded group, with restoration between points and a mandatory stop after any abort. No remaining point was attempted after the abort.

| Target | Result | Samples | Fan RPM | Pump RPM | CPU C |
|---|---|---|---|---|---|
| 1000 | Completed, original curve/modes restored | 10 | 996–1114 | 2946–2966 | 48.000008–56.750008 |
| 1500 | Aborted, original curve/modes restored | 5 | 885–1079 | 2934–2984 | 49.750008–59.875008 |
| 2000 | Not executed | 0 | — | — | — |
| 2400 | Not executed | 0 | — | — | — |

1000-RPM evidence: `DiagnosticTool/fan-range-1000.jsonl`; last sample 1032 RPM. Five read-only settling samples confirmed Quiet/Balanced and both original curves before starting 1500.

The 1500-RPM run reported a safety-threshold exception at **14:41:12 +02:00**, CPU **59.875008C**, fan **885**, pump **2934 RPM**, modes Customized/Balanced. Original curve and Quiet/Balanced readback restored at **14:41:12.910 +02:00**. No pump/E0/B6 writes were sent.

The old harness logged a generic combined-threshold message and omitted the explicit CPU baseline. With absolute CPU below 75C, fan above the then-750 floor and pump within limits, the code's relative +10C CPU-rise guard accounts for the abort. Exact pre-write CPU baseline is not recoverable from that trace; do not invent it. The first recorded test CPU was 49.750008C. The 885-RPM fan dip is retained as unexplained, and 1500-RPM target response is NOT verified. Evidence: `DiagnosticTool/fan-range-1500.jsonl`.

Fifteen read-only post-abort samples confirmed both original curves and Quiet/Balanced: fan **1013–1099**, pump **2925–2997 RPM**, CPU **52.375008–62.875008C**. A separate 60-sample read-only baseline then showed fan **1012–1127**, pump **2916–3011 RPM**, CPU **45.375008–58.375008C**. The first readings in that read-only run rose from approximately 46C to 58.4C without cooling writes. This demonstrates temperature variation independent of a new control command; it does not prove the cause of the earlier rise/dip. Evidence: `DiagnosticTool/fan-range-abort-restored.jsonl` and `DiagnosticTool/fan-range-readonly-baseline.jsonl`.

## Diagnostic improvements after the abort (not rerun on hardware)

- Fan test now records its exact CPU/RPM baseline and specific abort conditions, rather than a generic combined message.
- A future newly approved fan run first observes CPU read-only until five real sub-65C samples span <=3C. It uses the latest actual reading as baseline and rechecks original configuration before writes. No stable window within 15 samples / 20 seconds means no writes.
- Existing CPU +10C /75C and pump limits are unchanged. Higher-target tests now additionally abort on fan below 950 RPM, so another 885-RPM dip cannot be treated as an ordinary sample. This is a conservative bench fault threshold, not a mechanical rating.
- No cooling retry or remaining target was run after the group stopped. Revised remaining-group proposal: `docs/waterforce-x2-fan-range-retry.md`.
- Offline suite now **122 passed**, with stable-preflight, explicit-fault and fan-dip rollback coverage; plugin/diagnostic Release builds pass. This does not verify the revised preflight on physical hardware.

## Revised range group: reproduced low fan reading

The user separately approved the revised remaining 1500/2000/2400 group. The read-only stable-CPU preflight succeeded: five consecutive sub-65C samples fit within 3C; the latest genuine reading **60.125008C** became the baseline. Configuration was rechecked before writes.

At **14:50:50 +02:00**, fan baseline was **1075 RPM**, pump **2974 RPM**. Samples:

| Sample | Fan RPM | Pump RPM | CPU C (rounded) | Modes |
|---|---|---|---|---|
| 1 | 1075 | 2974 | 60.1 | Customized / Balanced |
| 2 | 1039 | 2991 | 58.3 | Customized / Balanced |
| 3 | 1070 | 2991 | 57.5 | Customized / Balanced |
| 4 | 1066 | 2917 | 55.9 | Customized / Balanced |
| 5 | 1097 | 2917 | 54.0 | Customized / Balanced |
| 6 | 910 | 2991 | 53.6 | Customized / Balanced |

At **14:50:55.815 +02:00**, the higher-target fan-dip guard aborted on **910 <950 RPM**, not a CPU-rise condition. The CPU was falling and pump remained near baseline. The entire group stopped again; 2000 and 2400 were not attempted.

At **14:50:55.916 +02:00**, original curve and Quiet/Balanced modes read back restored. Fifteen subsequent read-only samples: fan **1003–1108**, pump **2935–2996 RPM**, CPU **47.750008–60.000008C**, with both original curves and modes unchanged. Evidence: `DiagnosticTool/fan-range-retry-1500.jsonl` and `DiagnosticTool/fan-range-retry-abort-restored.jsonl`.

Raw low-fan prefix: `99 DA 8E 03 00 AF 0B 00 30 5B 91 53 00 00 00 00`. The earlier 885-RPM prefix was `99 DA 75 03 00 76 0B 00 30 5B 2D 58 00 00 00 00`. Both show byte 8 changing from 30 to 48 as the low RPM is reported, around 4–5 seconds after E6. Exact semantics and whether the dip is physical or a firmware reporting/transition artifact remain unresolved.

Both full 256-byte replies are now regression fixtures (`fan-transition-885.hex`, `fan-transition-910.hex`). Parsing preserves the actual low values; no smoothing/filtering disguises them. Existing reference source agrees with our curve framing and RPM endian/offset rules, but does not explain firmware 2.0 ICE transition behavior.

## Current control block and next evidence

The real CLI entry point now blocks all live fan targets >=1500 **before CPU/device-control access**, even if its old live flag is supplied. Pure serializers and mocked tests remain available for investigation. X II FanControl controls stay unregistered; no deployment or broader range validation is claimed. No guard was loosened and no further control test is proposed yet.

Current offline suite: **124 passing**, including the live-entry block and both captured dip packets. Release builds pass without warnings/errors. A targeted GCC USB capture is now justified; prerequisites and separate approvals are in `docs/waterforce-x2-usb-capture.md`.

## GCC idle capture checkpoint

With separate approval, signed Wireshark 4.6.10 and USBPcap 1.5.4.0 were installed. The user restarted Windows, then installed/launched GCC personally. A further approved 30-second passive device-filtered capture completed at 16:13:36 local time on 2026-12-05: 172 complete records, bus 3/address 7 only, 36 DA requests/replies and 11 E0 packets, no E5/E6/B6. Captured E0 interval mean 2.568823 seconds (session-specific). Fan 1081–1384/pump 2742–3141 RPM broadly agree with the user's post-capture GCC readings of fan 1150–1200/pump about 2800, CPU 54C, Quiet/Balanced. No cooling changes or E0 were sent by this agent during capture. The unresolved fan-transition fault and control block remain. Full raw prefixes, hashes, packet-boundary caveats and limitations are in `docs/waterforce-x2-usb-capture.md`; raw PCAP/JSONL stay local.

## Manual GCC preset transition captured

The approved, user-operated sequence produced one captured Balanced Apply and two Quiet Apply groups; all nine E5/B6 submissions are preserved in the capture document. Balanced lasted 11.686 seconds before first Quiet. Fan rose into 1251–1648 RPM, pump 2818–2940, then returned to fan 1147–1253/pump 2785–2907 in twenty replies after the repeated Quiet. No captured RPM crossed guards. No E6 occurred, so this does not verify custom curves or explain the prior 885/910-RPM faults. The agent's screenshots were intermittent; no claim of continuous temperature guarding is made.

Read-only inspect at 16:31:29 local time confirmed firmware 2.0, DD Quiet/Balanced and both original stored curves unchanged (`DiagnosticTool/post-gcc-preset-readback.jsonl`). Actual GCC E5 reports are new complete fixtures; all **127 offline tests pass** and Release builds are clean. X II controls remain unregistered and the higher fan CLI block remains. Nothing was deployed, committed or pushed.

## Existing custom curve: vendor packet verified

The subsequently approved [custom capture](waterforce-x2-gcc-custom-capture.md) recorded one GCC E6 for the unchanged original fan curve, matching our serializer across all 6144 bytes. GCC sent E5 fan Customized, E5 pump Balanced, E6 fan curve, B6. Read-only DD/D9 after user restoration again verified Quiet/Balanced and both original curves unchanged. Sixty DA replies during Customized: fan 1275–1894/pump 2865–3065 RPM; no prior 885/910 dip. Different curve, GCC E0 and B6 prevent treating this as validation of the earlier GCC-free flat-1500 operation.

The manual hold lasted 36.889579 seconds instead of the planned 10; it is a documented deviation, not an enforced-duration safety pass. Post-Quiet range included a 2080-RPM transition value and later returned toward ~1200–1300. Complete records and raw values are retained. The capture confirms packet format; it does not establish cause of the earlier dip or unattended cooling reliability. **129 offline tests pass**, clean Release builds. Existing control blocks remain; no deployment/commit/push.

## Successful GCC-free 1500 point — 2026-12-05 22:40 local time

After GCC removal, an explicitly approved single1500 fan group passed. Baseline1081 RPM rose to1491..1609 after the first unchanged sample; final three1588/1573/1511 each met the response criterion. Pump2943..3010 RPM, CPU49.5->46.25C. Original Quiet/Balanced and both stored curves were read back, then normal FanControl monitoring confirmed fan1008..1112 and pump2927..2999 RPM over15 observations. No pump command, E0 or B6 was sent. [Detailed logs/hashes](waterforce-x2-gcc-free-validation.md) preserve all samples and earlier failed points.

The2000/2400 fan points and new pump response with GCC absent are [prepared as a separate approval-gated group](waterforce-x2-remaining-control-test.md), not yet tested. Current mock validation168 passing tests, Release builds clean. The installed plugin remains monitoring-only; full unattended GCC-free support is not complete.

## Remaining group outcome — 2026-12-05 22:50 local time

Fan2000 **passed** with final three2062/2093/2080 RPM. Fan2400 **aborted** on its third947-RPM observation; the pump phase was skipped. Original Quiet/Balanced and both curves were read back, then normal monitoring confirmed fan1030..1108, pump2917..2992 RPM. No pump/E0/B6 command occurred. [Full outcome and artifact hashes](waterforce-x2-gcc-free-validation.md) preserve the transition data, including the992 reading during2000 and947 during2400. The failed fan group is blocked and its950 floor retained.

An [independent GCC-free pump-response test](waterforce-x2-gcc-free-pump-response.md) is prepared under fresh approval, without fan changes. Current mock validation172 passing tests, clean Release build. X II FanControl control registration, full fan range and unattended operation remain incomplete.

## Independent GCC-free pump response passed —23:03 local time

After separate approval, pump-only Turbo raised2979 to3208..3299 RPM; final three3219/3210/3210 exceeded baseline+100. Only pump E5 Turbo/Balanced was transmitted. Original modes/curves and physical Balanced return were verified, with subsequent normal monitoring pump2927..2990/fan1037..1111 RPM. [Full outcome](waterforce-x2-gcc-free-validation.md) preserves all samples and artifact hashes. This proves short preset response without GCC, not continuous pump RPM or crash safety.

The unresolved fan2400 entry remains blocked; an [incremental fan-ramp experiment](waterforce-x2-fan-ramp-test.md) is prepared separately, retaining the950 floor. Current mock validation179 passing tests and clean Release builds. Installed FanControl build remains monitoring-only.

## Incremental fan ramp passed; integration prepared

The separately approved1500→2000→2400 unchanged-mode ramp passed23:19–23:20 local time on2026-12-05. Final2400 samples2429/2463/2494, no pump/E0/B6, exact original restoration and settled RPM verified. Direct Quiet→2400 remains failed/unverified; the cause is not established. See [full results](waterforce-x2-gcc-free-validation.md).

On2026-12-06 the opt-in IPlugin2 control candidate is implemented with219 passing mocked tests and clean Release builds. Offline API construction passed without hardware initialization. [Actual interface test and conditional deployment](waterforce-x2-plugin-integration-test.md) remains pending approval. Current installed build is still monitoring-only; sustained operation, crash/resume/USB recovery and first-gen physical regression are not established.
