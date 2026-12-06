# Proposed bounded X II fan test — approval required

## Scope and evidence

Stage A only. This proposal was explicitly approved and executed on 2026-12-05; [results and verified restoration](waterforce-x2-hardware-results.md) are recorded separately. This approval excludes pump tests, host E0, flash saves, deployment, firmware operations, GCC uninstallation, permanent service changes, sleep/reboot tests and thermal stress.

[RigDeck's pinned protocol](https://github.com/gabriellaines/rigdeck/blob/b9a89b3d8a141922c54b4ba6de3eaae1bcf980e6/docs/protocols/aorus-waterforce-x2.md) describes E5 fan Customized and four-point E6 curves from GCC analysis plus firmware 1.9 captures. [SignalRGB MR 1258](https://gitlab.com/signalrgb/signal-plugins/-/merge_requests/1258) uses flat E6 curves in a runtime loop without B6. Neither establishes that volatile control works on this particular firmware 2.0 ICE unit; this bounded experiment checks that question. No flash-write fallback is permitted.

## Original configuration

Read twice without mutations, including the read-only CLI plan:

- Identity `0414:7A5E`, firmware 2.0, model 1. User confirms white ICE.
- Fan `06` Quiet; pump `00` Balanced.
- Stored fan custom curve: `(0C,1000), (30C,1000), (50C,1500), (80C,2500)`.
- Stored pump custom curve: 2800 RPM at 0/30/50/80C, currently inactive.
- User's GCC idle reference: fans about 1000–1100 RPM, pump about 2800–2900 RPM.
- Thirty HID samples: fan 993–1128, pump 2924–3004 RPM. These were not simultaneous with the GCC reference and do not establish precision calibration.

The harness rereads configuration immediately before testing and uses that fresh snapshot for restoration. If it differs from this approved configuration, do not proceed without review.

## Exact reports

All prefixes include leading `99`. Every output is zero-padded to **6144 bytes**. RPM targets are big-endian.

1. Fan Customized: `99 E5 01 01`.
2. 1200 RPM at 0/30/50/80C: `99 E6 00 01 00 04 B0 1E 04 B0 32 04 B0 50 04 B0`.
3. Query DD and require fan Customized and unchanged pump mode.
4. Up to 10 one-second samples. A **12-second cancellation ceiling** bounds the test, plus bounded I/O/rollback time. Read CPU through FanControl sensor IPC and fan/pump RPM through `99 DA`.
5. Restore the stored fan curve and original mode. For the recorded baseline:

   - `99 E5 01 01`
   - `99 E6 00 01 00 03 E8 1E 03 E8 32 05 DC 50 09 C4`
   - `99 E5 01 06`

6. Read DD and D9 01 to verify original modes/curve. Record raw packets and measurements in JSONL.

There are **no E5 type=2, pump E6, E0, B6, LCD, RGB, reset or firmware writes**. The test temporarily replaces the custom fan curve in RAM even though Quiet was previously active; rollback restores that curve too.

Expected response: fan approaches 1200 RPM, without changing pump mode or substantially reducing pump RPM. Mode readback alone does not prove physical RPM control. If RPM does not respond, record failure; do not claim support or add B6 automatically.

## Monitoring and abort

Preflight: CPU <65C, pump 2500..4000 RPM, fan 1000..1300 RPM and valid original modes/curve. These are conservative test-entry conditions, not claimed firmware operating limits.

CPU source: explicitly selected `/amdcpu/0/temperature/2` (Core Tctl/Tdie), already observed through FanControl 287 IPC. The adapter checks HasValue/numeric validity, uses a 750ms RPC deadline, and rejects an unchanged CPU temperature/clock/load/power snapshot after 10 seconds. IPC lacks an acquisition timestamp; reception timestamp is not proof of hardware sample freshness. This limitation precludes unattended safety claims.

Abort on the first invalid/stale/missing CPU sample, failed communication, cancellation, mode mismatch, CPU >75C or >10C above baseline, pump below max(2500, 90% of baseline) or above 4000 RPM, or fan below 750 or above 3200 RPM. Pump zero always aborts. The 12-second ceiling also cancels. Do not run builds or CPU loads during testing.

Known competing processes (`AorusLcdService`, `GCC`, `RGBFusion`, `SignalRgb`, `OpenRGB`) block the live CLI. Process-name checks and HidSharp exclusive access cannot prove arbitrary clients are excluded. None were found in the last scan; GIGABYTE Update Service remained running. No services were stopped. Keep FanControl running for CPU IPC; its installed original plugin does not match X II. Reassess contention after any new plugin is deployed.

## Recovery

The harness attempts rollback even after abort/cancellation, without automatic retries or flash saves. Successful readback is a volatile configuration check, not a guarantee of cooling safety or persistence.

If rollback fails but GCC communicates, select original fan Quiet/pump Balanced in GCC and verify RPM/CPU temperature. If USB is unavailable and temperature rises, shut down Windows normally and recover using GCC after normal startup. Keep pump power connected. Do not hot-unplug the cooler, reset USB indiscriminately, flash firmware or stress the CPU. Cleanup cannot protect against process crash or loss of communication.

## Commands

Read-only plan, already exercised:

```powershell
dotnet DiagnosticTool/bin/Release/net9.0/DiagnosticTool.dll fan-test --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl' --log DiagnosticTool/fan-test-plan.jsonl
```

Only after explicit approval:

```powershell
dotnet DiagnosticTool/bin/Release/net9.0/DiagnosticTool.dll fan-test --approve-live-fan-test --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl' --log DiagnosticTool/fan-test-live.jsonl
```

Changed baseline or environmental conditions require review rather than expanded authorization. Pump/E0 tests need separate evidence and approval.
