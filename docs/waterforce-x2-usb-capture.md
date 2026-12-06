# Targeted GCC USB capture investigation

## Why capture is now justified

The second approved 1500-RPM trial passed stable-CPU preflight but again reported low fan RPM at the command transition: baseline 1075 RPM, then 910 RPM at sample 6 while CPU fell from 60.125C to 53.625C. Raw status byte 8 changed 30->48 at the same sample. The earlier trial showed 885 RPM when byte 8 similarly changed to 48. A thermal-rise explanation alone therefore does not account for the repeated report.

The controller's mode remained Customized/Balanced until cleanup. Original modes/curves were restored with matching readback. The measured low values are valid 256-byte replies, not a length/echo rejection; they are retained as fixtures. This does not establish whether the dip is physical, a firmware tachometer transition artifact, a command-sequencing issue or another protocol difference.

Existing RigDeck and waterc source agrees with our E6 offsets, big-endian curve targets and 24-bit little-endian RPM decoding. Their descriptions do not establish this firmware 2.0 ICE transition behavior. No speculative commands, flash commits, polling-rate workaround or weakened guard will be tried to make the test pass. Live fan-test targets >=1500 are now blocked in the CLI entry point pending more evidence. FanControl X II controls remain unregistered.

## Initial tool inventory (before approved installation)

Read-only checks found no Wireshark/USBPcap executable in PATH or their conventional installation directories and no USBPcap service. No GCC uninstall entry was found either; this is incomplete evidence, not proof that no portable/vendor copy exists. The user must confirm GCC availability before any launch or capture.

- Official Wireshark package: winget `WiresharkFoundation.Wireshark`, inspected version 4.6.10, publisher Wireshark Foundation. [Official Windows installation guide](https://www.wireshark.org/docs/wsug_html_chunked/ChBuildInstallWinInstall.html). Install Wireshark/TShark for USB analysis; Npcap network capture is unnecessary for this task and the documented silent installer does not install it.
- USB capture driver: the signed end-user installer linked by the [USBPcap maintainer](https://desowin.org/usbpcap/), currently 1.5.4.0. The maintainer requires a restart after installation. Request explicit installation permission first. A normal restart must be performed by the user at an agreed time; never use the tool's alternative of restarting all USB devices while this cooler is running.
- Do not install a test-signed development driver or change Windows security settings. Check the actual downloaded publisher/signature before executing installers. No capture, installation, restart, GCC launch or service change has been performed for this investigation.

## Separate capture/interaction approval needed

Installation approval alone does not authorize GCC startup, changing cooling configuration, persistent writes or new plugin control tests. If GCC is absent, any temporary installation is a separate decision. Its initialization can send cooling/host telemetry, so it must not be launched automatically under a read-only assumption.

Once tools and GCC are available, prepare a concrete bounded capture with the user. First identify the actual root hub and current USB device address for the already observed `0414:7A5E` Castor3. Use USBPcap's device-address capture filter so unrelated USB devices are excluded; do not capture all devices/new devices. Root-hub names and addresses must come from the tool's live device tree, not guessed constants. Inject existing descriptors where supported rather than unplugging or resetting the cooler.

[USBPcap's extcap tour](https://desowin.org/usbpcap/tour.html) describes root-hub identification and Wireshark integration. The [maintainer's CMD source](https://github.com/desowin/usbpcap/blob/master/USBPcapCMD/cmd.c) documents `--devices` and descriptor injection; verify installed-version help before using these options.

Use separate short captures for initialization/idle and, only after explicit approval, one GCC fan change and restoration. Leave the plugin/DiagnosticTool control paths inactive so GCC is the sole controller. No stress, pump minimum, ZeroRPM, firmware, RGB or LCD operations. GCC Apply may send B6 (persistent flash save); explain and obtain explicit approval for that possibility before clicking Apply. Do not silently allow flash writes as part of a presumed harmless speed toggle.

## Evidence to collect

- Exact firmware/model and original fan/pump modes/curves; real CPU temperature source and timestamped RPM reference.
- Every cooler command near the transition: E5/E6 order, padding/length, runtime versus B6 saves, E0 cadence and payload, acknowledgements and DA/DD/D9 replies.
- Timing between a target change, status byte-8 change, raw RPM dip, and physical/GCC RPM settling. Preserve the entire selected-device trace; do not discard an inconvenient transition sample.
- Compare GCC's E6 1500-RPM report to our exact `99 E6 00 01 00 05 DC 1E 05 DC 32 05 DC 50 05 DC`, and compare temperatures/points before assuming that firmware requires a different target encoding.
- Reassemble HID/URB fragments correctly and distinguish output submissions/input completions from duplicated transfer events. Preserve direction, endpoint, transfer length, timestamp and complete bytes. Keep files local and out of Git unless the user requests publication.

No capture replay or additional hardware control is authorized by this document. Installation was subsequently approved and completed as recorded below. GCC availability still needs confirmation before a separately reviewed capture procedure.

## Approved capture-tool installation checkpoint

The user approved Wireshark/USBPcap installation only. No capture, GCC launch/installation, cooling changes or reboot is authorized by that approval.

Downloaded and verified before execution:

| Installer | Signature | Publisher | SHA256 |
|---|---|---|---|
| Wireshark 4.6.10 x64 MSI (winget official package) | Valid | Wireshark Foundation | DBCFC374215C48F12F16BF059943BE59D1F17C68A22E58F7AB6D84C131B42006 |
| USBPcapSetup 1.5.4.0 (maintainer-linked GitHub release) | Valid | Tomasz Mon | 87A7EDF9BBBCF07B5F4373D9A192A6770D2FF3ADD7AA1E276E82E38582CCB622 |

Local installer provenance is retained in `.research/installers/signature-inventory.json`. Wireshark's MSI features/custom actions were inspected; no Npcap installation action was found. Install invocation uses `/qn /norestart REBOOT=ReallySuppress` and a verbose local log.

The exact USBPcap 1.5.4.0 NSIS script was inspected. It uses SetupAPI DefaultInstall mode 132, which prompts before a required reboot (Microsoft InstallHinfSection documentation); it does not explicitly reboot automatically. Its optional USB3 detection calls the root-hub hardware-ID initializer, not the separate restart-all-USB routine. Do not run that reset routine. No developer/test-signed driver is used.

The initial Wireshark elevation request was dismissed. After the user asked to proceed, one elevated helper ran both verified installers. On 2026-12-05 at 16:00 local time, the helper recorded completion: Wireshark exit 3010 (success, restart required), USBPcap exit 0. No automatic reboot or USB reset was performed. Installer state, event history and the Wireshark MSI log remain under `.research/installers/`.

Read-only verification confirmed TShark 4.6.10 and valid Authenticode signatures on installed TShark, USBPcapCMD and USBPcap.sys. Npcap is absent, as intended for this USB-only investigation. USBPcapCMD's installed help confirms device-address filtering and descriptor injection options. An unsandboxed interface enumeration returned no interfaces; the USBPcap driver is installed but stopped (manual start). No capture or GCC operation occurred.

**Next checkpoint:** the user should save work and perform a normal Windows restart when convenient, then return for read-only driver/interface verification. Do not start/reset USB devices to bypass this checkpoint. Confirm whether GCC is currently available before proposing the separately approved capture.

## Post-restart verification

The user completed a normal restart (Windows boot time 2026-12-05 16:04:16 local time). Read-only checks confirmed USBPcap is running and exposes five interfaces: USBPcap1 through USBPcap5. The cooler's particular root hub/address has not yet been mapped; no capture was started.

The user confirmed GCC is absent and chose to install it personally. No GCC installer was run by this agent. After installation, check whether GCC or its services started automatically before coordinating a separately reviewed capture. Do not assume installation leaves the cooler untouched, or launch GCC as a read-only diagnostic action.

## GCC installed by user; idle capture proposal (pending approval)

The user subsequently reported GCC installed and launched. Read-only inventory found GCC.exe (file version 25.09.12.1), AorusLcdService.exe, GigabyteUpdateService.exe and GBT_DL_LIB.exe running. AorusLcdService and GigabyteUpdateService are automatic services; EasyTuneEngineService is also running. No FanControl or DiagnosticTool process was returned by that inventory. No service was changed or stopped.

The cooler's PnP node is `USB\VID_0414&PID_7A5E\8&6C00884&0&17`, parent `USB\ROOT_HUB30\7&360c8ead&0&0`, physical port 17. The USBPcap read-only hub-symbolic-link query maps that parent to `\\.\USBPcap3`. A separate Windows `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX` query of port 17 confirms VID 0414, PID 7A5E, connected status 1 and **USB device address 7**. Port 17 is not the capture address. Constants and packed offsets were verified against Microsoft's usbioctl.h/usbiodef.h headers. Raw mapping artifacts remain under `.research/installers/`.

Proposed next step is one 30-second passive idle capture with GCC already running and untouched. Use USBPcapCMD with `-d \\.\USBPcap3 --devices 7 --inject-descriptors`, saving a new file under `.research/captures/`. Recheck identity/address before starting. Omit both all-device and newly-connected-device capture flags. Stop only the capture process after the bounded interval, then inspect locally with TShark and preserve raw bytes/timing. No GCC restart, Apply, mode/speed change, additional HID query/control, service change, USB reset or deliberate flash save is part of this proposal. Traffic generated autonomously by the already running GCC may include host telemetry or settings writes; observation does not replay or suppress it. No capture has started yet.

## Approved idle capture results

The user approved this single passive capture. It ran on 2026-12-05 from **16:13:06.519 to 16:13:36.551 local time**, after a cached hub query reconfirmed `0414:7A5E`, connected, address 7. GCC was left running and untouched; no FanControl or DiagnosticTool process was present. Only the bounded USBPcap process was terminated at the deadline. No capture process remains, and there was no second capture/retry.

Artifact: `.research/captures/gcc-idle-20261205T141306Z.pcap`, 305493 bytes, SHA256 `F2C8993D3480FBC94FE2C47001955FEBE9ED1DCE0C68ADA18BC2EDB7A49F200C`. Full packet JSONL, report summary and decoded sample/timing analysis are beside it. Files remain local/ignored. TShark and capinfos read the file successfully; an independent offline record walk verified **172 complete records**, no truncated final record, and only **bus 3 / address 7**. Actual first-to-last recorded traffic spans 28.992535 seconds. Six initial records are USBPcap's injected descriptor/configuration information, not evidence that GCC initialized or reconfigured the device in this window.

| Observed interrupt traffic | Count | Length | Endpoint |
|---|---:|---:|---|
| `99 DA` status request, all remaining bytes zero | 36 | 6144 | OUT 02 |
| `99 DA` status reply | 36 | 256 | IN 81 |
| `99 E0` host telemetry | 11 | 6144 | OUT 02 |

No E5, E6 or B6 occurred in this idle window. All captured USB statuses are success. Output submissions/completions were separated; empty completions were not counted as duplicate reports. IRP addresses are reused over time, so grouping globally by address is invalid. Chronological pairing finds 81 fully observed interrupt transfers, two initial IN completions whose submissions preceded capture, and two outstanding IN submissions at the end. Report payloads are complete URB buffers; no HID-fragment concatenation was needed.

The ten E0 intervals are **2.560288–2.580124 seconds**, mean **2.568823 seconds**. This is measured for this GCC/service session, not a universal firmware interval or a replacement for RigDeck's externally observed ~1.5-second cadence. First complete E0 prefix (24 bytes, remainder zero):

```text
99 E0 00 00 38 00 04 08 00 00 00 1A 00 31 27 20 02 08 03 00 3A 0C 03 E8
```

The research-backed CPU positions produce plausible values (byte 4 temperature 52–62, bytes 6/7 clock 4.4–5.4 GHz, byte 11 utilization, bytes 12/13 power). These were not sampled simultaneously against the host sensor, so plausibility is not independent field validation. Bytes 14–23 are populated; the existing offline CPU-only serializer deliberately does not reproduce them. Their presence does not authorize inventing GPU measurements or replaying E0. E0 transmission by this plugin/harness remains disabled.

First DA reply prefix, frame 9:

```text
99 DA C9 04 00 D8 0A 00 22 56 79 52 00 00 00 00
```

Independent 24-bit little-endian decoding gives fan **1225**, pump **2776 RPM**. Across 36 replies, fan **1081–1384 RPM**, pump **2742–3141 RPM**. After capture, the user read GCC: fan **1150–1200**, pump **about 2800 RPM**, CPU **54C**, pump **Balanced**, fan **Quiet**. This supports broad agreement with our RPM decoding; the screen reading was not timestamp-synchronized to each USB sample, and modes were user-reported rather than captured DD responses. Unknown DA bytes 8–11 remain uninterpreted.

This idle trace confirms framing, ongoing host telemetry and plausible RPM interpretation on the exact hardware. It does **not** establish initialization, E6/E5 order, persistent-save requirements, physical behavior during a fan change, CPU sensor freshness, crash recovery or GCC-independent cooling. Higher live fan targets stay blocked, and X II FanControl control sensors remain unregistered. A separately reviewed GCC interaction capture is still required to investigate the transition fault; installation or idle-capture approval does not authorize that interaction.

## Proposed GCC preset transition capture (not approved yet)

Read-only inspection of the existing GCC window confirmed the cooler FAN Control page, fan Quiet selected, pump Balanced selected, and an Apply button. At that observation it displayed CPU 55C, fan 1233 RPM, pump 2847 RPM. The graph showed a temperature-dependent Quiet fan curve and Balanced pump curve; this is UI evidence, not a byte-exact readback of stored curves. Only window activation/inspection was performed; no radio button or Apply was clicked.

Proposed single bounded group, using GCC as the sole controller:

1. Recheck cooler capture address and ensure FanControl/DiagnosticTool remain absent. Observe five successive GCC samples below 65C and spanning no more than 3C; allow up to 20 seconds to obtain that stable baseline. Cancel without settings changes if it fails. Record current Quiet/Balanced selections and displayed RPM/CPU. GCC has no acquisition timestamps, so this is attended display-based observation, not proof of sensor freshness or an unattended safety mechanism.
2. Start one cooler-address-filtered capture, hard ceiling **60 seconds**. Record at least five seconds of untouched baseline.
3. Select **fan Balanced** and click **Apply once**, leaving the pump selection **Balanced**. Observe the GCC CPU/RPM display throughout the next **10 seconds**, taking fresh screenshots approximately once per second. This is a vendor preset, not a repeat of our blocked flat-1500 CLI command.
4. Select **fan Quiet**, click **Apply once**, verify Quiet/Balanced and observe recovery for at least **15 seconds**. Stop the capture and inspect all commands/timing offline. Do not repeat the transition in the same approval group.

Abort the experimental leg and restore Quiet immediately if CPU exceeds 75C or rises more than 10C above baseline, fan falls below 950 or exceeds 3200 RPM, pump falls below 2500 or exceeds 3300 RPM, the displayed mode is unexpected, the display stops refreshing, or UI/capture access fails. If restoration cannot be verified, stop testing and ask the user to restore Quiet/Balanced manually; do not loop/retry speculative commands. If temperature continues rising with restoration unavailable, shut down Windows normally. Never stop pump power or reset USB.

**Explicit approval must cover GCC Apply possibly issuing B6 flash saves** for the test selection and restoration, plus resending the currently selected Balanced pump configuration. The vendor may write more than the fan mode when Apply is clicked. No pump-mode toggle, custom-curve edit, ZeroRPM, firmware/RGB/LCD operation, service stop, E0 replay or plugin deployment is included. This trace may establish preset command order/save behavior; it cannot by itself prove our flat-1500 curve safe or lift the CLI block. A separately reviewed exact-target investigation may still be necessary.

## Approved preset group cancelled at baseline timing checkpoint

The user approved the proposed preset group. The cached Windows hub query reconfirmed the cooler at address 7. Only GCC window activation and read-only snapshots followed; no radio button/Apply was clicked and no capture started.

Five displayed CPU samples were 53, 56, 54, 54, 54C, below 65C and spanning 3C. Fan readings were 1131, 1198, 1229, 1253, 1207 RPM; pump readings 2773, 2759, 2841, 2819, 2819 RPM. Quiet/Balanced stayed selected. However, collection elapsed **20119 ms**, exceeding the approved 20000-ms preflight ceiling, so this group was cancelled before control/capture. This was an observation-scheduling failure, not a thermal/RPM guard trip. There was no automatic retry.

The screenshots were collected through separate model/tool round trips. A replacement read-only sampler has been prepared locally at `.research/installers/gcc-baseline-sampler.js`: one node_repl call gathers five snapshots about 1.1 seconds apart and retains the same 20-second deadline. It does not evaluate unobserved values, click controls or start a capture; all returned screenshots must be visually qualified before proceeding. No deadline or temperature/RPM guard was relaxed. A renewed attempt needs user approval; the proposed mode sequence and flash-save scope remain exactly as above. The cancelled attempt's timestamps/readings are preserved at `.research/captures/gcc-preset-preflight-cancelled.json`.

## Renewed preset group: baseline passed, UI selection did not register

The user approved a renewed attempt. The batch sampler completed five screenshots in **4779 ms**, CPU **57, 55, 55, 57, 57C**; baseline 57C. Fan readings **1246, 1253, 1253, 1239, 1239 RPM**, pump **2913, 2866, 2866, 2913, 2913 RPM**. Quiet/Balanced remained selected. The approved identity/process checks passed, and one 60-second filtered capture started at **16:23:05.448 local time**.

After more than five seconds of untouched capture baseline, one attempted GUI click on the fan Balanced radio did not visibly register: Quiet remained selected. The agent omitted the screenshot-ID binding on that click; the precise cause of the unchanged UI is not established, so this is not evidence that GCC itself is defective. No Apply was clicked. A subsequent fresh observation still showed Quiet/Balanced (CPU 54C, fan 1103, pump 2830 RPM). With insufficient remaining capture time for the complete approved hold/recovery window, the attempt was cancelled without further control clicks. No transition or automatic retry occurred.

The capture stopped at **16:24:05.487 local time**. Artifact `.research/captures/gcc-preset-20261205T142305Z.pcap`, **721997 bytes**, SHA256 `81F20B57DA747AD722E300393FF79782FF069F866C9917B691688758B737D488`. TShark/capinfos and the independent record walk verify **404 complete records**, 59.815667 seconds of traffic, only address 7. There are **88 DA requests, 88 DA replies, 23 E0 packets, no E5/E6/B6**. Thus this remains an additional idle trace, not a successful preset-transition test. It provides no basis to lift the live fan block. No capture process remains.

For a future attended attempt, manual user clicks are a fallback: with the same baseline/guards and a fresh explicitly coordinated capture, the user selects fan Balanced/Apply, waits 10 seconds while watching GCC, then selects Quiet/Apply and confirms restoration. Pump stays selected Balanced; possible vendor B6/resending pump configuration remains part of the approval scope. The user must wait for a capture-start signal before clicking. No manual interaction or new capture is initiated by this note.

## Manual preset capture completed

The user confirmed readiness for the same approved manual group. Five new baseline snapshots completed in **4728 ms**, CPU **51, 51, 52, 52, 52C**, fan **1231/1139 RPM**, pump **2767/2711 RPM**. The UI already showed fan Balanced selected before capture; selection alone does not establish that Apply had occurred. The agent therefore instructed no repeat of the selection and requested a captured restoration. The user subsequently confirmed completing the actions. No automated radio/Apply click occurred in this attempt.

One filtered capture ran **16:26:24.142–16:27:24.175 local time**, producing `.research/captures/gcc-preset-20261205T142623Z.pcap`, **778067 bytes**, SHA256 `B9FE1AC7832ADC1B0BBCD851F52A0B9AD7506439BCAD7DB91BCD7BF6109E8754`. The independent parser and capinfos verify **422 complete records**, 59.424475 seconds of recorded traffic, bus 3/address 7 only, all USB statuses success. Raw PCAP/JSONL, report summary and stage RPM samples are retained locally/ignored.

The actual wire sequence resolves the selection-versus-Apply ambiguity: it contains **one fan Balanced Apply group**, followed by **two Quiet Apply groups**. Preserve both restoration groups, rather than describing the run as exactly two Apply operations:

| Time (local time) | Frame | Complete meaningful prefix; remainder of 6144-byte report zero |
|---|---:|---|
| 16:26:55.618836 | 207 | `99 E5 01 00` fan Balanced |
| 16:26:55.632009 | 209 | `99 E5 02 00` pump Balanced |
| 16:26:55.648175 | 211 | `99 B6` save |
| 16:27:07.305293 | 301 | `99 E5 01 06` fan Quiet |
| 16:27:07.319206 | 303 | `99 E5 02 00` pump Balanced |
| 16:27:07.332286 | 305 | `99 B6` save |
| 16:27:10.959874 | 327 | `99 E5 01 06` fan Quiet again |
| 16:27:10.974277 | 329 | `99 E5 02 00` pump Balanced |
| 16:27:10.987276 | 331 | `99 B6` save again |

Thus Balanced-to-first-Quiet fan commands were **11.686457 seconds** apart. These are captured vendor writes, not plugin-generated commands. The trace has **6 E5, 3 B6, 88 DA requests/replies and 23 E0**, and **no E6**. Each Apply's fan->pump->save order agrees with the external research and our mode serializer. It does not prove that B6 is needed for volatile control, and B6 remains prohibited in the plugin runtime.

| Wire interval | DA replies | Fan RPM | Pump RPM |
|---|---:|---|---|
| Before captured Balanced command | 44 | 1154–1333 | 2850–2944 |
| Balanced command to first Quiet command | 20 | 1251–1648 | 2818–2940 |
| First Quiet to repeated Quiet | 4 | 1618–1624 | 2922 |
| After repeated Quiet through capture end | 20 | 1147–1253 | 2785–2907 |

No captured RPM crossed the existing fan/pump guards. E0 byte-4 values were 54–57 (research-backed CPU-temperature field, not an independent hardware-temperature source). Attended screenshots showed CPU 54–57C and selected pump Balanced throughout the observed transition. Screenshots were intermittent, not a proven once-per-second automated guard; do not describe them as continuous acquisition. At 16:27:26, after more than 15 seconds from the repeated Quiet command, the UI showed Quiet/Balanced, CPU 54C, fan 1242/pump 2814 RPM. No physical stall or custom-curve safety conclusion follows from this preset-only run.

An additional **read-only** DiagnosticTool inspect at **16:31:29** confirmed firmware 2.0/model ICE, DD **Quiet/Balanced**, fan curve **0:1000,30:1000,50:1500,80:2500** and pump curve **2800 at 0/30/50/80**, unchanged from the original captured configuration. One DA sample was fan 1122/pump 2661 RPM. Log: `DiagnosticTool/post-gcc-preset-readback.jsonl`. Only the whitelisted D6/DE/C7/DD/D9/DA queries were used; no control, E0 or B6 was sent by this diagnostic invocation.

Three complete captured E5 submissions are now offline fixtures with provenance in `Tests/Fixtures/gcc-mode-capture.md`. The existing C# serializer matches them byte-for-byte, including full 6144-byte padding. Plugin and diagnostic Release builds passed with zero warnings/errors; **127 offline tests passed**. The initial sandboxed test runner stalled before reporting cases; after cancelling that runner, the same built mocked suite passed outside the sandbox with a 30-second hang ceiling. No tests open hardware. No production control behavior was changed, no deployment/commit/push occurred, and the >=1500 CLI block remains.
