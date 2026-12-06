# Proposed rated-range fan verification — approval required

This group was explicitly approved, then stopped after 1000 completed and 1500 hit a safety abort. Original settings were restored; 2000/2400 were not executed. See hardware results and the separately proposed fan-range-retry.md; this stopped group does not resume automatically.

## Purpose and evidence

Verify target response across the intended FanControl range before exposing a percentage slider. [GIGABYTE's ICE specifications](https://www.gigabyte.com/CPU-Cooler/AORUS-WATERFORCE-X-II-360-ICE/sp) rate fans 800–2400 RPM +/-10%; we retain a conservative 1000-RPM floor and cap NEW requests at 2400. RigDeck's generic GCC 2800-RPM software envelope is not the ICE fan rating. FanControl percentages will mean normalized requested RPM, not measured electrical PWM or guaranteed linear response.

The E5/E6 format is supported by [RigDeck's pinned captured protocol](https://github.com/gabriellaines/rigdeck/blob/b9a89b3d8a141922c54b4ba6de3eaae1bcf980e6/docs/protocols/aorus-waterforce-x2.md), and the previous 1200-RPM test physically verified application and restoration without B6/E0 on this exact ICE firmware 2.0 unit. Other targets remain unverified.

## Current state and exact commands

Identity must remain ICE/model 1, firmware 2.0, raw fan quantity code 2, fan Quiet (6), pump Balanced (0), with original stored curves exactly matching the earlier snapshots. CPU must be below 65C and fan/pump RPM within the established bench-entry window. Changed configuration or a failed baseline stops the group before new writes.

For each target **1000, 1500, 2000, 2400 RPM**, in that order:

1. Select fan Customized: `99 E5 01 01`.
2. Set four equal RPM points at 0/30/50/80C. Prefix is `99 E6 00 01`; each point is temperature followed by big-endian target RPM:

| Target | Big-endian RPM bytes |
|---|---|
| 1000 | 03 E8 |
| 1500 | 05 DC |
| 2000 | 07 D0 |
| 2400 | 09 60 |

The exact template is `99 E6 00 01 00 HH LL 1E HH LL 32 HH LL 50 HH LL`. All reports include the leading 99 and are zero-padded to 6144 bytes.

3. Monitor CPU, fan/pump RPM and both modes each second for up to 10 samples, with a 12-second cancellation ceiling plus bounded cleanup time.
4. Restore the original stored fan curve and Quiet mode: `99 E5 01 01`, `99 E6 00 01 00 03 E8 1E 03 E8 32 05 DC 50 09 C4`, `99 E5 01 06`; verify readback. The 2500-RPM point is an existing inactive vendor curve restored verbatim, not a new requested operating target.
5. Observe read-only telemetry until fan returns near its prior 1000–1100 RPM range and CPU/pump are stable. Allow at most 15 seconds to settle. If it does not settle, stop the group rather than continue. Recheck original configuration before the next point.

Allow approximately 1–2 minutes for the whole group. There are no pump commands, E0, B6, persistence, RGB/LCD, reset or firmware operations. Higher points can make the fans audibly louder.

## Monitoring, abort and recovery

Use the same genuine CPU source `/amdcpu/0/temperature/2` via FanControl IPC. Missing/invalid/stale data, failed queries, unexpected modes or cancellation abort immediately. IPC sample reception time is not a hardware acquisition timestamp, so no unattended-safety claim is made.

Abort at CPU >75C or >10C over the point's baseline, pump below max(2500,90% of baseline) or above 4000 RPM, fan below 750 or above 3200 RPM, or any unpredictable behavior. Keep the existing conservative fan-test thresholds; they are fault thresholds, not published mechanical limits. Never retry writes automatically after a partial failure. Stop the remaining group after any aborted point.

Cleanup attempts the verified original curve/Quiet mode restoration and checks readback. If recovery fails, use GCC to select original fan Quiet/pump Balanced and verify RPM/CPU. If USB is unavailable and CPU rises, shut down normally; keep pump power connected. No thermal stress tests, builds or deliberate failures during the group. Software cleanup cannot guarantee recovery after crash/USB loss.

An isolated 1569-RPM Quiet-mode reading occurred after the earlier pump test; subsequent 30 read-only samples did not repeat it. Retain all raw samples, do not filter that anomaly away, and stop if unpredictable changes recur during this group.

## CLI

For each point, omit `--approve-live-fan-test` to print a read-only plan. Live commands require approval of this complete group first; earlier approvals do not cover the new targets.

```powershell
dotnet DiagnosticTool/bin/Release/net9.0/DiagnosticTool.dll fan-test --fan-rpm 1000 --approve-live-fan-test --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl' --log DiagnosticTool/fan-range-1000.jsonl
```

Use the same operation for 1500, 2000 and 2400 only within this approved group, with separate logs, restoration and read-only settling checks between points. No unattended loop or broader fan/pump sweep is authorized by this proposal.

