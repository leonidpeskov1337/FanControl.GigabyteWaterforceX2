# Proposed Stage B pump-mode test — separate approval required

This Stage B proposal was separately approved and executed on 2026-12-05; see waterforce-x2-hardware-results.md for the physical response and verified restoration.

## Evidence and expected behavior

[RigDeck's pinned protocol](https://github.com/gabriellaines/rigdeck/blob/b9a89b3d8a141922c54b4ba6de3eaae1bcf980e6/docs/protocols/aorus-waterforce-x2.md) documents SpeedType 2=pump and modes 0=Balanced, 4=Turbo, with both modes observed in GCC captures on firmware 1.9. Its pump Turbo curve is 3000 RPM flat. Our firmware 2.0 unit's information queries and volatile fan mode/curve control have now been verified on hardware. Pump runtime application without B6 remains unverified; this test checks it without any flash-save fallback.

Expected: pump mode reads back Turbo, fan stays Quiet, pump stays near its documented maximum (~3000 RPM), and Balanced restores afterward. Current Balanced RPM is already approximately 2900–3000; a measurable increase is **not guaranteed**. Mode readback alone will not establish variable pump-speed control or prove that stale host temperature is handled safely.

## Current configuration

Fresh read-only pump-plan queries after Stage A found the original configuration intact:

- `0414:7A5E`, firmware 2.0, ICE/model code 1, raw fan quantity 2.
- Fan Quiet (6); pump Balanced (0).
- Fan stored custom curve 0:1000,30:1000,50:1500,80:2500.
- Pump stored custom curve 0:2800,30:2800,50:2800,80:2800.
- Post-fan-test observation: fan 1014–1073 RPM, pump 2917–3005 RPM, CPU 49.75–60.38C; Quiet/Balanced throughout.

The harness rereads and compares this exact identity, modes and curves before any cooling write. A changed configuration stops the test and requires review. Initial CPU must be below 65C, fan 1000..1300 RPM and pump 2500..3300 RPM. These are conservative entry/abort thresholds, not claims about mechanical operating limits.

## Exact commands and monitoring

All reports include the leading `99` and are zero-padded to **6144 bytes**.

1. Select pump Turbo: **`99 E5 02 04`**.
2. Take up to 10 one-second samples, bounded by a 12-second cancellation ceiling plus bounded I/O/cleanup time. Read fan/pump RPM with DA and modes with DD on each sample. Require fan Quiet and pump Turbo.
3. Restore original pump Balanced: **`99 E5 02 00`**.
4. Read firmware/model/quantity, modes and both curves to verify the original configuration. Then observe RPM/CPU using read-only monitoring.

These are the only two state-changing reports. There are **no fan commands, E6 curves, E0 host data, B6 saves, RGB/LCD, reset or firmware operations**. The test only requests a documented preset, never a minimum RPM or ZeroRPM. It does not stop GCC services or deploy the plugin.

CPU monitoring reuses explicitly selected FanControl 287 IPC `/amdcpu/0/temperature/2` Core Tctl/Tdie. Check HasValue/finite values, a 750ms RPC deadline, sample reception age <=3 seconds, and a CPU vector unchanged for no more than 10 seconds. IPC lacks an actual hardware acquisition timestamp, so this is not an unattended safety guarantee. Keep FanControl running and avoid builds or CPU loads during testing.

Abort on the first communication error, missing/invalid/stale CPU reading, cancellation, unexpected mode, CPU >75C or >10C over baseline, pump below max(2500,95% of baseline) or above 3300 RPM, or fan below 750 or above 1600 RPM. Zero pump RPM always aborts. Known competing controller processes block the live CLI, though their absence cannot prove arbitrary HID clients are excluded.

## Recovery

Cleanup attempts Balanced restoration even after an abort/cancellation, then verifies modes and both curves. No automatic retries or flash saves are allowed. No fan command is used to repair an unexpected fan-mode change; that is a fault requiring manual recovery.

If configuration cannot be restored/read, use GCC to select original fan Quiet/pump Balanced and verify RPM/CPU. If USB communication is lost and CPU rises, shut down Windows normally and recover after startup with GCC. Keep pump power connected. Do not hot-unplug, issue USB resets, flash firmware or run a stress test. Process crash/loss of USB can prevent software cleanup; autonomous fallback is unverified.

## Reproducible CLI

Read-only plan, already exercised without pump writes:

```powershell
dotnet DiagnosticTool/bin/Release/net9.0/DiagnosticTool.dll pump-test --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl' --log DiagnosticTool/pump-test-plan.jsonl
```

Only after explicit approval of Stage B:

```powershell
dotnet DiagnosticTool/bin/Release/net9.0/DiagnosticTool.dll pump-test --approve-live-pump-test --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory 'C:\Program Files (x86)\FanControl' --log DiagnosticTool/pump-test-live.jsonl
```

Host E0, continuous pump control, FanControl deployment and GCC-independence testing remain outside this approval.

