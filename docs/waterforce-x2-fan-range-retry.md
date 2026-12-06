# Revised remaining fan-range group — new approval required

The original approved group stopped after its 1500-RPM point hit the +10C CPU-rise guard. Quiet/Balanced and both original curves were restored. The 1000-RPM point completed; 2000/2400 were not sent. That stopped group will not resume automatically.

## Proposed remaining targets and exact operations

This group was separately approved, then stopped at 1500 when the fan-dip guard triggered at 910 RPM while CPU fell. Original settings were restored; 2000/2400 were not sent. Higher-target live CLI tests are now blocked pending targeted GCC USB capture. The following is the historical approved procedure, not authorization or instructions for another retry: test **1500, 2000, 2400 RPM** in that order. Same verified ICE/firmware 2.0 identity, original Quiet/Balanced modes and stored curves must match before each point. These targets remain within the [official nominal 2400-RPM fan maximum](https://www.gigabyte.com/CPU-Cooler/AORUS-WATERFORCE-X-II-360-ICE/sp); the [original range proposal](waterforce-x2-fan-range-test.md) records protocol evidence and exact rollback.

Each target uses `99 E5 01 01`, followed by one flat four-point E6 curve at 0/30/50/80C. Full prefixes:

- 1500: `99 E6 00 01 00 05 DC 1E 05 DC 32 05 DC 50 05 DC`
- 2000: `99 E6 00 01 00 07 D0 1E 07 D0 32 07 D0 50 07 D0`
- 2400: `99 E6 00 01 00 09 60 1E 09 60 32 09 60 50 09 60`

All reports include the leading 99 and are zero-padded to 6144 bytes. No pump, E0, B6, RGB/LCD, reset or firmware writes. No source install, deployment, service changes, commits or pushes.

## Changes to preflight and diagnostics

Before each target, perform only read-only CPU observations until five consecutive real sub-65C samples span no more than 3C. Use the **last real sample** as baseline; never substitute, clamp, select a maximum or fabricate temperature. At most 15 samples / a 20-second cancellation ceiling; no stable window means no cooling write. Requery original hardware configuration after this warm-up.

The unchanged live test then lasts up to ten one-second samples with a 12-second ceiling plus bounded rollback time. CPU, fan/pump RPM and both modes are monitored on every sample. Exact baseline and individual abort causes are now logged, fixing the previous trace's missing explicit CPU baseline.

Original abort thresholds remain: CPU >75C or >10C over the latest real preflight baseline; pump below max(2500,90% of baseline) or above 4000 RPM; fan below 750 or above 3200 RPM; any missing/invalid/stale data, mode mismatch, communication failure, cancellation or unpredictable behavior. Additionally, these higher-target tests now abort if fan RPM falls below **950 RPM**, to stop a recurrence of the unexplained 885-RPM reading. This is a conservative test fault threshold, not a claimed mechanical minimum.

No safety threshold has been relaxed. Read-only data showed a >10C CPU swing without any control command, which motivates warm-up but does not establish the cause of the earlier abort or the fan dip.

## Restoration and recovery

After every point, including abort/cancellation, attempt the exact original fan restoration: `99 E5 01 01`, `99 E6 00 01 00 03 E8 1E 03 E8 32 05 DC 50 09 C4`, `99 E5 01 06`. Verify modes/curve readback and observe read-only settling for at most 15 seconds before another point. Stop the rest of the group on any failed/aborted point or unpredictable reading. No automatic retries or flash saves.

If restoration fails, use GCC to select original fan Quiet/pump Balanced and verify RPM/CPU. If USB is lost and CPU rises, shut down normally; keep pump power connected. No thermal stress tests or builds during live testing. No hardware-autonomous fallback or crash-safety claim.

Allow approximately 2–3 minutes for the full revised group. Authorization is only for these three points, with the read-only warm-up, original guards plus tighter fan-dip guard, exact restoration and monitoring described above. E0, deployment and GCC removal remain separate unapproved actions.

## CLI (after new approval only)

```powershell
dotnet DiagnosticTool/bin/Release/net9.0/DiagnosticTool.dll fan-test --fan-rpm 1500 --approve-live-fan-test --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl' --log DiagnosticTool/fan-range-retry-1500.jsonl
```

Use the corresponding target/log for 2000 and 2400 only if the previous point fully passes and settles. Omitting the live flag remains a read-only plan. The revised 1500 run was executed and aborted; do not retry. See hardware results and waterforce-x2-usb-capture.md.

