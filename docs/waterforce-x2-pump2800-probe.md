# One pump-target prerequisite probe

Status: separately approved and physically run on2026-12-06. **Response criterion failed; original settings and normal monitoring restored. Approval is spent; no retry.** This does not enable presets or install a DLL.

The requested Pump Quiet2500..2800 curve requires continuous pump target control. The pinned SignalRGB MR1258 explicitly sends `99 E5 02 01 00` during Initialize, followed by pump E6 in `setPumpCurve`. With zero padding, the E5 frame is identical to `99 E5 02 01` padded to6144 bytes. This establishes a candidate packet layout, not hardware response on this ICE2.0 device. The reference's1600-RPM lower limit is not adopted. RigDeck's driver exposes only native Balanced/Turbo and is not evidence that Customized cannot work.

## Proposed single scope

1. Require exactly the reviewed installed plugin, exact DiagnosticTool hash, original ICE firmware2.0 identity/quantity/curves and Quiet/Balanced modes. Require saved Waterforce cards, back up the latest profile, gracefully exit FanControl and keep only those two controls off. No forced process kill, unrelated slider change or DLL replacement.
2. Restart the existing plugin in its acknowledged paused-HID observer mode, retaining FanControl CPU IPC. GCC and all other known controller processes must remain absent. No vendor software is installed, started or stopped by this runner.
3. Before mutation: five genuine CPU readings below65°C spanning at most3°C, within20 seconds; fan1000..1300 and pump2900..3100 RPM. Recheck original configuration and genuine CPU/RPM at the final write boundary.
4. Send pump mode Customized once (`99 E5 02 01`) and a flat2800-RPM pump curve once (`99 E6 00 02`, four points at0/30/50/65°C, speed`0A F0`). Both reports are6144 bytes including reportID99. No fan mode/curve commands, fan stop,2500/3000 targets, hostE0, flashB6, RGB or LCD commands.
5. Require curve readback and pump Customized/fan Quiet modes. Take ten monitored samples within12 seconds. Abort on missing/invalid/stale CPU or communication, CPU>75°C or >baseline+10°C, pump<2500 or >3300 RPM, fan<750 or >1600 RPM, a changed mode or failed readback. The previous Turbo test's95%-of-baseline pump guard is **not used** because this experiment intentionally lowers pump RPM; the absolute2500 floor remains. No zero reading is filtered.
6. Require the final three pump readings each within2520..3080 RPM (2800±10%) **and** at least100 RPM below the original baseline. An accepted write/readback alone is not success.
7. On success, fault, partial entry or cancellation, attempt restoration once: pump Balanced first, then the original inactive pump curve at0/30/50/80°C. Read back the entire original identity/modes/curves. Observe original-mode settling for up to20 seconds: three consecutive CPU<65°C, fan1000..1300, pump2500..3100 readings; restoration hard guards fan950..2640/pump2500..3300/CPU<=75. Cancelled or lost-monitoring settling is not claimed verified. Any failure ends the group; no retry or next target.
8. Independently inspect original configuration before releasing the observer. Gracefully close it and restart normal FanControl monitoring with both Waterforce controls still off. Confirm three CPU/RPM samples. A failed restoration/monitoring check must be reported, not treated as success.

## Reviewable harness

```powershell
dotnet DiagnosticTool/bin/Release/net9.0/DiagnosticTool.dll pump2800-probe
./DiagnosticTool/Invoke-Pump2800Probe.ps1
```

Both commands above are plan-only and do not open HID or CPU IPC. The separately approved runner requires `-ApproveLiveProbe -ReviewedCliSha256 <exact hash>` from an elevated PowerShell. The CLI separately requires `--approve-live-pump2800-probe`, an acknowledged bench token, a genuine CPU sensor and a new log path. No approval is inferred from running a plan.

The transport capability is isolated from ordinary runtime controls, cannot be combined with them, and constructs only the fixed2800 experiment and original restoration reports. Production never enables it; its existing pump-curve/Customized/ZeroRPM/E0/B6 prohibitions remain. One session cannot retry entry/restoration after use. Mock tests cover successful response, changed configuration, missing pre-write CPU, missing response, low pump report, cancellation, partial entry and failed restoration. Synthetic responses are not hardware captures.

Reviewed artifacts on2026-12-06: DiagnosticTool Release DLL SHA256`AB68BBAD09F5E6347F0180D2DEE9C4D36B44F34A13AA8438A4802651992C05BD`; runner SHA256`0578F7A0D63DF192EF613AF1B380957E4F0FAC990D93DD625F83EB9199EDD3EA`. Both Release builds pass,254 mock tests pass, and the runner parses successfully. Default CLI and runner plans were executed without hardware access. No live result exists for this probe.

## Live result

The user explicitly approved this single group. The runner ran once at12:28:51–12:29:43 local time. No automatic retry or later target followed. The earlier sentence describing no live result records the pre-test review state; this section is the outcome.

Baseline was fan1059/pump2985 RPM. Mode readback confirmed fan Quiet6/pump Customized1, and D9 confirmed the flat2800 curve with last temperature65. Ten actual pump observations were`2985,2985,3051,3051,2982,2982,2982,3035,3035,3002`. Fan range1002..1128 RPM; active CPU51.38..53.75°C. No CPU/RPM guard was breached. The final three readings were within2800±10%, but none met the required <=2885-RPM decrease criterion. The probe therefore failed to establish a measurable response. Acknowledged mode/storage is not proof of speed control. Conversely, this does not prove that custom control is unsupported: the baseline's actual nominal target/calibration remains uncertain, and the stored original pump curve was also2800 flat.

Exactly four6144-byte cooling reports were captured, prefixes:

```text
99 E5 02 01                         enter pump Customized
99 E6 00 02 00 0A F0 1E 0A F0 32 0A F0 41 0A F0   flat2800,0/30/50/65
99 E5 02 00                         restore pump Balanced
99 E6 00 02 00 0A F0 1E 0A F0 32 0A F0 50 0A F0   original curve,0/30/50/80
```

All remaining bytes were zero; no fan/E0/B6 reports occurred. Full original identity, Quiet/Balanced modes and both curves were read back at12:29:29.49. Settling then produced fan1002/1066/1007, pump3002/3002/3008, CPU52.38/54.63/55.13°C. The runner's independent final inspection also confirmed the original profile (`hardwareRestored:true`, no cleanup errors). Normal FanControl restarted with both Waterforce cards off and verified three CPU/RPM samples. Startup CPU briefly reached71.75°C within the reviewed post-start75°C limit. A subsequent independent read-only check at12:30:23–25 confirmed fan1020..1097, pump3000..3004, CPU55.50..56.50°C.

Evidence:

- `DiagnosticTool/pump2800-20261206T102851918Z-test.jsonl`, SHA256`A1E43680F8DA0A4D1BDFC8320E9567C3D0B6FDCBCB77D11B4519B5D2858FE0B2`.
- Final independent inspection:`DiagnosticTool/pump2800-20261206T102851918Z-post.jsonl`, SHA256`577EA230E9AF1BD58613000095279A8FA7AA6567E5EC59921360B3B23F1BAA6F`.
- Normal restart IPC:`DiagnosticTool/pump2800-20261206T102851918Z-post.jsonl.normal.jsonl`, SHA256`3CCC3A7C67456B32334BD38845539776574163C5E5DBBEE4C3B52CAA638F0775`.
- Later settled IPC:`.research/captures/pump2800-independent-normal.jsonl`.
- Runner state:`.research/captures/pump2800-20261206T102851918Z-state.json` (phase`stopped`, response failure,`hardwareRestored:true`, no cleanup errors). The launcher's`failed` status correctly preserves the failed response result; successful restoration does not convert it to a passed test.

Continuous Pump Quiet2500..2800 and full preset deployment remain blocked. No fan-stop test, lower pump target, new sequence, persistence write or further physical experiment is authorized by this completed approval.

Live gating also checks that the current settings have been saved and contain both Waterforce cards. Automatic mapping was applied with both cards off on December6; if the user subsequently changes the running UI, save it automatically and verify the saved state before the test. Do not lose unsaved settings or force a shutdown to get past a save dialog.
