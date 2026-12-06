# Remaining GCC-free fan range and pump-mode test — approval required

## Evidence and scope

The 2026-12-05 22:40 local time native 1500-RPM test passed with GCC and AorusLcdService absent. Baseline fan/pump were 1081/3010 RPM; final three fan readings were 1588, 1573, 1511 RPM, pump stayed 2943..3010, CPU fell 49.5 to 46.25C. Original Quiet/Balanced and both curves were read back, and subsequent monitoring confirmed fan returned to 1008..1112 RPM. This supports a separately approved higher-range test; it does not erase the previous 885/910-RPM observations or prove their cause.

This new group tests **fan 2000, then 2400 RPM, then pump Turbo and back to Balanced**, each once. Any setup failure, guard failure, absent response, communication error or cancellation ends the group, with no remaining phase or automatic control retry. The ordinary `fan-test >=1500` block remains. Only the dedicated group can reach the new points. No FanControl X II sliders are enabled by this harness.

The unchanged required profile is ICE/model1, firmware2.0, raw fan quantity2, fan Quiet6/pump Balanced0, inactive fan curve `0:1000,30:1000,50:1500,80:2500`, pump curve `0:2800,30:2800,50:2800,80:2800`. A changed profile prevents new controls. Both queries and serializers use the actual ID99, IN256/OUT6144 HID descriptor.

## Exact cooling commands

For each fan point select Customized (`99 E5 01 01`), then send a flat four-point fan curve:

| Target | E6 report prefix |
|---|---|
| 2000 RPM | `99 E6 00 01 00 07 D0 1E 07 D0 32 07 D0 50 07 D0` |
| 2400 RPM | `99 E6 00 01 00 09 60 1E 09 60 32 09 60 50 09 60` |

After **each** fan phase restore Customized, original fan E6 `99 E6 00 01 00 03 E8 1E 03 E8 32 05 DC 50 09 C4`, then Quiet (`99 E5 01 06`). Read back the original curves/modes. The existing inactive 2500-RPM point is preserved verbatim during restoration; it is not a new requested operating point.

Only after both fan phases and restoration observations pass, send pump Turbo `99 E5 02 04`; restore original Balanced with `99 E5 02 00` and read back both curves/modes. No pump custom curve, fixed RPM, ZeroRPM, E0, B6, persistent save, RGB/LCD, firmware, USB reset or power operation is permitted. Every report is zero padded to exactly 6144 bytes. Higher fan points may be audibly louder. Pump Turbo can raise pump RPM toward the top of its rating; the pump is never deliberately stopped.

## Observation and limits

Keep the PC idle; no stress tests or builds during execution. FanControl remains a genuine CPU observer on `/amdcpu/0/temperature/2` while our plugin acknowledges paused HID access. The harness is the only cooperating cooler owner. GCC's uninstalled state is preserved. No service is recreated and no GCC UI is launched. If vendor processes return, stop before control. Normal FanControl RPM monitoring is restored in cleanup.

Startup may wait at most 30 seconds for the first real CPU IPC result, logging unavailable results. Thereafter missing CPU is fatal. Each phase has a separate read-only preflight: five CPU readings below65C within3C, a 20-second cancellation budget, exact original configuration recheck, baseline fan1000..1300 and pump2500..3300 RPM. Pump response additionally needs baseline<=3200, so baseline+100 does not exceed3300. These are measurements; no hardware acquisition timestamp is available in FanControl IPC.

Active phases observe ten CPU/RPM/mode samples about once per second, with a 12-second cancellation budget. Cancellation is checked between bounded I/O; this is not a hardware watchdog. Uncancelled bounded restoration may take longer.

| Guard | Fan phases | Pump phase |
|---|---|---|
| CPU | <=75C and <=10C over the phase baseline | Same |
| Pump RPM | >=max(2500,90% baseline), <=3300 | >=max(2500,95% baseline), <=3300 |
| Fan RPM | >=950, <=2640 | Existing 750..1600 guard; baseline1000..1300 |
| Expected modes | Customized/Balanced | Quiet/Turbo |
| Response | All final3 within10% of target and >=baseline+100 | All final3 >=baseline+100 and <=3300 |

The 2640 ceiling is the official ICE 2400 maximum plus its published10% tolerance; it is stricter than the earlier1500 diagnostic's3200 guard. No sample is hidden or averaged away. Pump mode readback alone cannot pass the response criterion.

After each restoration, observe for at most20 seconds. Require three consecutive CPU<65C, fan1000..1300, pump2500..3100 samples; modes must remain original and full original configuration is reread. Transient fan speed above1300 can settle within that window, but CPU>75, fan<950/>2640, pump<2500/>3300, missing telemetry or mode changes stop immediately. No subsequent phase starts without the restored operating window. Allow roughly2–4 minutes for the whole group.

## Recovery and commands

On any phase failure the touched channel's native restoration is attempted once and read back. The script then performs read-only final inspection before resuming the normal plugin. If restoration fails, the original state is **unconfirmed**; observe CPU/RPM. If cooling cannot be restored and temperature rises, shut down Windows normally. Never unplug pump power with the CPU running. No automatic alternative commands or reset are attempted. Software cleanup cannot guarantee recovery after process crash or USB loss.

Default script invocation remains plan-only:

```powershell
.\DiagnosticTool\Invoke-GccFreeTransition.ps1
```

Only after explicit approval of this complete new group, run once in elevated PowerShell:

```powershell
.\DiagnosticTool\Invoke-GccFreeTransition.ps1 -ApproveLiveRemainingControlTest
```

The installed observer build is already present; no DLL deployment is required. `-VerifyObserverOnly`, transition approval and remaining-group approval are mutually exclusive. The live CLI operation is `remaining-control-test --approve-live-remaining-control-test --bench-token <acknowledged GUID>` with the explicit CPU sensor/directory; the runner supplies it. Do not invoke that CLI alongside a normal plugin HID worker. Local logs use `gcc-free-remaining-control-<UTC run ID>-*.jsonl`.

Passing this group would establish short bounded range/preset responses with GCC absent. It would still leave sustained FanControl integration, restart/disconnect/resume and crash behavior to validate before claiming reliable unattended GCC-free cooling. First-generation physical regression remains outstanding.

Reviewed candidate validation: plugin/DiagnosticTool Release builds zero warnings/errors; **168/168 mock tests pass**; parser, default plan-only mode and mutually exclusive approval gates pass. Installed monitoring plugin SHA256 remains `030F19293551B4457DAD38A98F1E12B43AE3E184EE8CA1E9F72677A16F20DF4A`. Next DiagnosticTool candidate SHA256 is `65280B93148EBB00A9298C98396D59D7196A46A6DE67B6D2D0537070B34A8DF6`. The local administrative wrapper pins both builds and the successful1500 evidence before calling this group. No next-group live invocation has occurred; explicit approval is pending.

## Outcome

This proposal was approved and executed at22:49:47..22:50:25 local time.2000 passed;2400 aborted on947 RPM, and the pump phase was skipped. Original configuration and settled physical RPM were verified. **The failed group is now blocked in CLI and runner; do not invoke the historical live command above.** See [recorded results](waterforce-x2-gcc-free-validation.md) and the separate [pump-only proposal](waterforce-x2-gcc-free-pump-response.md). No guard was reduced and no automatic retry occurred.
