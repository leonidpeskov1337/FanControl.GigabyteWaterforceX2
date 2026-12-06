# Fan ramp with unchanged Customized mode — new approval required

## Evidence and hypothesis

Native1500 and2000 fan points passed with GCC absent. The subsequent direct Quiet→Customized/2400 test aborted at947 RPM, below the unchanged950 floor. Original configuration and settled physical RPM were verified afterward. That failed group remains blocked, and no lowering/filtering of its guard is proposed. A separate GCC-free pump-only test then passed Turbo/Balanced response and restoration.

The runtime helper previously reselected Customized whenever a changed fan target was requested, even if its own session had already entered that mode. It now remembers successful mode entry: first request sends E5 Customized plus E6; subsequent targets in the same Customized session send E6 only. Switching to another mode or restoring the session clears that state. Partial write failures still latch a fault. This independently implemented deduplication follows the already documented separation of mode selection and curve updates: [pinned protocol E6](https://github.com/gabriellaines/rigdeck/blob/b9a89b3d8a141922c54b4ba6de3eaae1bcf980e6/docs/protocols/aorus-waterforce-x2.md), `WaterforceDevice.set_curve` in `rigdeck/modules/waterforce/device.py`. No new packet layout or ID is inferred; no GPL source was copied.

**This is a hypothesis test, not a proven fix for947 or the earlier885/910 observations.** It tests incremental changes without returning to Quiet between targets, which differs from the aborted group. A retained low reading still stops immediately. The installed monitoring DLL is unchanged; the candidate runtime helper is exercised only by this separately gated CLI, and no X II sliders are registered.

## One proposed bounded group

Keep the PC idle. Start FanControl with the installed observer build in temporary acknowledged mode, preserving real CPU IPC and GCC/service absence. Startup readiness may wait up to30 seconds for the first real CPU value. Then require the existing five sub65C readings within3C under a20-second budget, exact original ICE firmware2.0 identity, Quiet/Balanced and both original curves, fan1000..1300 and pump2500..3300 RPM.

Use a **single** control session:

1. Select Customized (`99 E5 01 01`) and flat1500 fan E6. This is the already passed starting point, with no pump change.
2. After ten monitored observations and confirmed response, change only E6 to flat2000. Keep Customized selected.
3. After ten further observations and confirmed response, change only E6 to flat2400. Keep Customized selected.
4. After ten further observations, or immediately on any abort, attempt original fan restoration once: Customized, original fan E6, Quiet. Read back the full original configuration.
5. On success, observe read-only restoration for at most20 seconds, requiring three consecutive CPU<65C, fan1000..1300, pump2500..3100 samples and original modes/curves. Normal FanControl monitoring resumes, followed by IPC RPM verification. Any fault ends this group; no automatic retry or alternative command sequence.

E6 prefixes are the already reviewed four-point0/30/50/80C layout:

| Target | Prefix |
|---|---|
| 1500 | `99 E6 00 01 00 05 DC 1E 05 DC 32 05 DC 50 05 DC` |
| 2000 | `99 E6 00 01 00 07 D0 1E 07 D0 32 07 D0 50 07 D0` |
| 2400 | `99 E6 00 01 00 09 60 1E 09 60 32 09 60 50 09 60` |

Every output report is zero padded to6144 bytes. Restoration preserves the original inactive curve `0:1000,30:1000,50:1500,80:2500` and Quiet6. Pump remains original Balanced0 with curve2800 at all four points. **No pump E5/E6, E0, B6, persistent save, RGB/LCD, firmware, USB reset or power operation.** Fans can become audibly louder.

## Unchanged safety and response requirements

Each target has a12-second cancellation budget around its pre-command checks, command and ten approximately one-second observations; bounded I/O and uncancelled cleanup may extend elapsed time. This is not a hardware watchdog. Before the next target, fresh CPU must remain<65C, current fan must still match the preceding verified point's tolerance, and modes must remain Customized/Balanced. CPU/ownership/controller availability is checked throughout; missing data is fatal after initial publication. IPC has no hardware acquisition timestamp, so reception times are not proof of sensor freshness.

Throughout the ramp: CPU<=75C and <=10C over the initial baseline; fan **950..2640 RPM**; pump>=max(2500,90% initial baseline) and<=3300. Modes must be Customized/Balanced after entry. No low sample is ignored or averaged away. Final three fan readings must each be >=initial fan baseline+100 and within15% at1500 or10% at2000/2400. A mode change without an RPM response cannot pass. All raw samples and timing remain logged.

If the native restore/readback fails, original state is unconfirmed: watch CPU/RPM, shut Windows down normally if cooling cannot be restored and temperature rises, and keep pump power connected. No GCC reinstall or guessed command is part of recovery. No stress tests, process-crash test, disconnect or resume test is included. Allow roughly1–2 minutes; this is a single attended experiment.

## Prepared execution

Default runner remains plan-only. Only after explicit approval of this **new** group, run once in elevated PowerShell:

```powershell
.\DiagnosticTool\Invoke-GccFreeTransition.ps1 -ApproveLiveFanRampTest
```

Its CLI operation is `fan-ramp-test --approve-live-fan-ramp-test --bench-token <acknowledged GUID>` with explicit CPU sensor/directory, supplied by the runner. Ramp, transition, pump, blocked remaining group and observer-only scopes cannot be combined. No DLL replacement is needed: the CLI contains the candidate helper while the installed plugin acts only as the acknowledged observer. Local logs use `gcc-free-fan-ramp-<UTC run ID>-*.jsonl`.

Passing would support incremental curve updates after a proven mode-entry target. Direct Quiet→2400 would remain failed/unverified, and sustained FanControl integration plus restart/crash/disconnect/resume behavior would still need validation. First-generation physical regression remains outstanding.

Reviewed candidate: **179 mocked tests pass**, plugin and DiagnosticTool Release builds zero warnings/errors; parser, plan-only and scope-exclusion checks pass. CLI SHA256 `43E85B118C76E69FA9341C729B09DA2E8ECEBAAF281F1F7C89C4832E43EE0B43`; local candidate library SHA256 `EA2A31F0D0C84E12C16B950748E8532A522BBEBD7E2C23DF6CE61A356AE402A6`. The library is not deployed; the installed observer remains SHA256 `030F19293551B4457DAD38A98F1E12B43AE3E184EE8CA1E9F72677A16F20DF4A`. The administrative wrapper pins the CLI and installed observer and requires the preceding original-mode readback; actual identity/configuration are freshly revalidated by CLI. No fan ramp has been executed. Approval for this new sequence is pending.

## Outcome: ramp passed at23:19–23:20 local time

This ramp was explicitly approved and completed. Final three at1500 were1590/1547/1594,2000 were2041/2122/2055,2400 were2429/2463/2494. Original settings and settled normal-monitoring RPM were verified. The974 entry reading is retained; no950 guard was reduced. Only E6 changed between targets; no pump/E0/B6. [Full artifacts/hashes](waterforce-x2-gcc-free-validation.md) preserve all samples. The direct Quiet→2400 failed group remains blocked. [Actual-plugin integration](waterforce-x2-plugin-integration-test.md) is now prepared separately; no inference of deployment approval.
