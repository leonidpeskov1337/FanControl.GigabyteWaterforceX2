# FanControl.GigabyteWaterforce project guide

This project extends a .NET 9 FanControl plugin that originally supported first-generation GIGABYTE AORUS WATERFORCE X coolers. This project adds support for the AORUS WATERFORCE X II, with the 360 ICE on firmware 2.0 as the development and test unit. The goal is to read fan and pump speeds and control the cooler from FanControl without GIGABYTE Control Center (GCC) running. The original model keeps a separate USB protocol path. [Original plugin by Breno Perucchi](https://github.com/brenoperucchi/FanControl.GigabyteWaterforce)

The intended experience is to install the plugin and have FanControl pair both RPM sensors and create the presets automatically. With Manual enabled, the sliders request a speed. With Manual off, the existing curve picker offers Zero RPM, Quiet, Balanced, and Turbo for the radiator fans, and Quiet, Balanced, and Turbo for the pump. The Zero RPM preset stops the fans below 65°C and requests 1000 RPM from 65°C onward. Pump Quiet requests 2500–2800 RPM based on CPU temperature, and the pump always has a nonzero target.

## How it was built

The X II uses a different USB identity and report layout from the original X. We identified the cooler through its HID descriptors, read its live RPM and configuration, and compared its behavior with USB captures from GCC and open-source references. RigDeck documented the report layout and presets. SignalRGB showed a pump custom-curve sequence that we then tested on this cooler. Gigabyte’s specifications supplied the nominal RPM limits. [Protocol research and pinned references](docs/waterforce-x2-development.md) · [USB capture notes](docs/waterforce-x2-usb-capture.md) · [Gigabyte 360 ICE specifications](https://www.gigabyte.com/CPU-Cooler/AORUS-WATERFORCE-X-II-360-ICE/sp)

The plugin uses HidSharp to talk to the cooler and FanControl’s sensor API to expose controls and RPM readings. The V2 worker reads CPU temperature from FanControl for its temperature safeguards. FanControl’s public plugin API handles sensor pairing, while a setup companion prepares the profile curves and restarts the app once to load them. [FanControl plugin API](https://github.com/Rem0o/FanControl.Releases/wiki/Plugins) · [Preset design and setup history](docs/waterforce-x2-presets.md)

## Where to look in the repository

| Area | What it does |
| --- | --- |
| [`GigabyteWaterforcePlugin.cs`](GigabyteWaterforcePlugin.cs), [`WaterforceX2Device.cs`](WaterforceX2Device.cs), and [`Sensors/`](Sensors/) | Discover the cooler, register the FanControl cards, and publish readings. |
| [`Protocol/`](Protocol/) and [`Transport/`](Transport/) | Encode and validate USB reports, with separate implementations for X and X II. |
| [`Runtime/`](Runtime/) and [`Telemetry/`](Telemetry/) | Apply speed requests, verify RPM response, and handle CPU readings and faults. |
| [`Setup/`](Setup/) and [`Bootstrap/`](Bootstrap/) | Prepare the FanControl profile, create named presets, and preserve existing settings. |
| [`DiagnosticTool/`](DiagnosticTool/) and [`Tests/`](Tests/) | Provide hardware diagnostics and mock regression tests. |

## Current state

Updated December 6, 2026 (afternoon). The V2 plugin is installed in FanControl and running. On first load its setup companion created the seven named presets, paired both RPM sensors and selected Fans Quiet / Pump Balanced, with one automatic restart and backups. 280 mock tests pass.

Verified live on the real hardware: the staged V2 plugin passed all nine actual-plugin-API phases (manual 78%/100%, independent resets, pump 0% = 2500 RPM and never stopping, fan stop below 55°C and restart). Inside the real FanControl host these also passed: fans Turbo with pump Turbo, fans Balanced with pump Quiet, manual 78% on both, manual fan 0% (stop) with manual pump 0%, and the Zero RPM curve holding the fan at 0 RPM at 48°C. Restoring the original Quiet/Balanced modes and curves on FanControl exit is verified.

Not fully verified: the exact 65°C Zero RPM boundary (a bounded heat test only showed the 1000 RPM request at 76.9°C, because the host was starved of CPU; the boundary itself is covered by unit tests), the original first-generation model, sleep/resume, hot-unplug and long-duration runs. FanControl exit can leave the cooler in native Turbo if its sensor pipe fails mid-tick; the saved baseline in `%ProgramData%\FanControl.GigabyteWaterforce\x2-baseline.json` restores the user's real modes on the next start. [Hardware test history](docs/waterforce-x2-hardware-results.md)

The [README](README.md) contains build and diagnostic instructions. This file records the latest checkpoint, including results newer than some of the older chronology notes in the test documents.
