# Independent GCC-free pump-response test — approval required

The fan2000 phase passed; fan2400 then reported947 RPM and the approved remaining group stopped. **No pump command was sent in that group.** Original Quiet/Balanced and both curves were verified afterward, and normal monitoring confirmed fan1030..1108/pump2917..2992 RPM. The failed fan group is now blocked in both CLI and runner; its950 floor is unchanged. This proposal is a new pump-only group, not continuation or retry of the fan group.

## Proposed operation

Run once on the same validated ICE firmware2.0 profile, keeping fan Quiet and both curves unchanged:

1. Restart the already-installed monitoring DLL in temporary acknowledged observer mode, retaining genuine FanControl CPU IPC. Preserve GCC/service absence. No DLL replacement or persistent FanControl/environment setting change.
2. Read-only CPU startup readiness may wait up to30 seconds for the first published value. Then require five real sub65C readings within3C under the existing20-second stable preflight, exact original identity/modes/curves, fan1000..1300, pump2500..3200 RPM. Missing CPU after initial publication fails immediately. Changed configuration or insufficient headroom prevents control.
3. Send **`99 E5 02 04`** (pump Turbo), padded with zeros to6144 bytes. Observe ten genuine CPU/DA RPM/DD mode samples about once per second, with a12-second cancellation budget around active work.
4. Require fan Quiet/pump Turbo throughout. Abort on CPU>75C or >10C over baseline, pump<max(2500,95% baseline) or >3300, fan<750 or >1600 RPM, missing/invalid CPU, lost acknowledgement, competing controller, communication error, cancellation or unexpected modes. Pump is never deliberately stopped, and no zero/minimum pump RPM is requested.
5. To pass, **all final three pump observations must each be >=baseline+100 and <=3300 RPM**. Mode readback alone cannot pass. A missing response fails without alternate commands or retry. This is documented preset response, not continuous pump RPM control.
6. In cleanup send only **`99 E5 02 00`** (original Balanced), then read back exact original identity, both modes and both curves. Observe up to20 seconds for three consecutive CPU<65C, fan1000..1300, pump2500..3100 samples, and reread the original configuration. During settling CPU>75, fan<950/>2640, pump<2500/>3300, missing telemetry or changed modes stops immediately.
7. Final read-only inspection precedes normal FanControl restart; then verify physical RPM via its IPC. GCC remains uninstalled. No fan mode/curve command, pump curve, E0, B6, persistent save, RGB/LCD, firmware, USB reset or power operation.

Any setup failure or abort ends this single group; no automatic control retry. Allow about1–2 minutes. Keep the PC idle and run no stress tests/builds during execution. FanControl IPC supplies reception times, not hardware acquisition timestamps. Cancellation is checked between bounded I/O, and uncancelled restoration may extend beyond the active budget; this is not a hardware watchdog. If native restoration/readback fails, original state is unconfirmed: watch CPU/RPM, and shut Windows down normally if cooling cannot be restored and temperature rises. Keep pump power connected. No GCC reinstall or unverified recovery commands are requested.

## Prepared command and validation

Default runner remains plan-only. Only after explicit approval of this new complete group, run once in elevated PowerShell:

```powershell
.\DiagnosticTool\Invoke-GccFreeTransition.ps1 -ApproveLivePumpTest
```

The CLI operation is `pump-test --approve-live-pump-test --bench-token <acknowledged GUID>` with the explicit CPU sensor/directory; the runner supplies those. Pump, transition, blocked remaining-group and observer-only scopes cannot be combined. Standalone pump testing now includes stable CPU preflight, strict response verification and physical restoration observations.

Reviewed candidate: **172 passing mocked tests**, clean Release builds. Installed observer DLL SHA256 `030F19293551B4457DAD38A98F1E12B43AE3E184EE8CA1E9F72677A16F20DF4A`; DiagnosticTool SHA256 `949F1ADE9BBB43FA990D741507E56A43F9A51333DDBFAE29C787448B87A551DA`. Local administrative wrapper pins both builds and the preceding final configuration record. This pump-only group has not been run; explicit approval is pending.

Passing would establish short GCC-free preset switching and restoration. Fan2400, sustained FanControl integration, crash/disconnect/reconnect/resume and first-generation physical regression would remain unverified. X II FanControl sliders stay disabled pending a reviewed integration build and its own deployment/validation scope.

## Outcome: passed at23:03 local time

This independent group was explicitly approved and completed. Pump2979→3208..3299 RPM, final three3219/3210/3210, with Quiet fan unchanged. Exactly Turbo/Balanced E5 reports were sent, no fan/E6/E0/B6. Original curves/modes and three settled Balanced observations were verified; subsequent normal FanControl readings were fan1037..1111 and pump2927..2990 RPM. [Detailed logs and hashes](waterforce-x2-gcc-free-validation.md) retain the3299 peak and3268 settling readings. No pump retry or subsequent fan test occurred under this approval. Continuous integration/recovery remains pending.
