# X II USB protocol notes

The commands the plugin sends and reads, and the behaviors that shaped the design. Design is in [design.md](design.md); test results in [validation.md](validation.md).

**Contents:** [Identity and framing](#identity-and-framing) · [Queries](#queries-all-read-only) · [Writes](#writes-the-plugin-uses) · [Behaviors](#behaviors-that-shaped-the-design) · [Captures](#captures) · [Sources](#sources)

What the plugin relies on, and how each fact was established. "Hardware" means observed on the one unit used for development (360 ICE, firmware 2.0).

## Identity and framing

- VID:PID `0414:7A5E`, HID usage `0000:0002`
- Report lengths (in/out/feature): 256 / 6144 / 0
- Report ID 99, declared in the report descriptor

- Every command is written as exactly 6144 bytes: `99 <cmd> <args…>` padded with zeros. There is no extra `00` report-ID prefix.
- Every reply is 256 bytes and echoes `99 <cmd>`.
- Match on VID and PID together, never PID alone (the first-generation cooler is `1044:7A4D` and is not handled). More than one X II is rejected rather than driven ambiguously.

## Queries (all read-only)

| Cmd | Meaning | Reply on the test unit |
|---|---|---|
| `D6` | firmware | `99 D6 02 00 01` → 2.0 |
| `DE` | model | `99 DE 01` → code 1 (360 ICE) |
| `C7` | fan quantity | `99 C7 02`; raw code, not trusted as a fan count |
| `DD` | active modes | `99 DD 06 00` → fan Quiet, pump Balanced |
| `D9 01` / `D9 02` | stored fan / pump curve | fan 0:1000 30:1000 50:1500 80:2500; pump flat 2800 |
| `DA` | live status | RPM, see below |

`DA` layout: fan RPM is a 24-bit little-endian value at bytes 2..4, pump RPM at 5..7. Bytes 8..11 are unknown. Bytes 8 and 9 move with channel changes, but there is no evidence that they are duty cycle or temperature, so they are logged raw and never interpreted. The cooler exposes no coolant temperature; the plugin registers no liquid-temperature sensor.

## Writes the plugin uses

| Cmd | Meaning |
|---|---|
| `E5 <channel> <mode>` | set mode. Channel 1 = fan, 2 = pump |
| `E6 <channel> …` | set a four-point custom curve (temperature byte, big-endian RPM) |

Modes: Balanced 0, Customized 1, Default 2, FixedRPM 3, Turbo 4, Performance 5, Quiet 6, ZeroRPM 7. FixedRPM is not used (listed in the enum, never verified).

The plugin never sends `E0` (host telemetry for the cooler's own temperature curves) or `B6` (save to flash). GCC sends `B6` after Apply and `E0` roughly every 2.57 s; neither is needed for runtime control, and avoiding `B6` avoids flash wear.

## Behaviors that shaped the design

- **Entering Customized mode with a flat curve from Quiet makes the fan dip.** Flat 1500 RPM written the way the first tests did it produced 885–910 RPM readings several seconds after the write, twice. A direct jump from Quiet to 2400 RPM aborted at 947 RPM. GCC's own order for the same change is `E5` fan Customized, `E5` pump, `E6`, `B6`; it did not dip when the stored curve was activated. The plugin therefore writes the `E6` curve first and `E5` Customized second, and changes targets while staying in Customized mode.
- **Pump targets in Customized mode work.** 2500 and 3000 RPM targets passed on hardware; a single 2800 probe passed readback but missed its speed criterion and was not retried. Pump native Turbo reaches about 3240–3260 RPM, Balanced about 2930–2990.
- **Fan stop works through ZeroRPM mode** and the fan restarts when a curve is written again. Restart takes several seconds, so supervision must tolerate a spin-up window.
- Official ratings for the 360 ICE: pump 2500–3000 RPM ±10 %, fans 800–2400 RPM ±10 %, three radiator fans. Commanded values are requests, not measured speeds.

## Captures

USB traffic was captured with USBPcap while GCC was operated by the user, to compare against the serializers:

- Fan Balanced/Quiet and pump Balanced `E5` packets match the C# serializers byte for byte.
- GCC activating the existing fan curve produced `E5` Customized and a full `E6` packet identical to the serializers. The fan rose from about 1280 to 1800–1900 RPM 5–8 s after `E6`.
- An idle capture showed `DA` replies consistent with the 24-bit RPM parser.

Raw captures are not kept in the repository. Selected replies are fixtures in `Tests/Fixtures/` (see `gcc-mode-capture.md` and `native-2400-abort.md` there).

## Sources

Independent C# implementation. GPL projects were read as references, not copied.

| Source | Used for |
|---|---|
| [RigDeck](https://github.com/gabriellaines/rigdeck) `b9a89b3` (`rigdeck/modules/waterforce/device.py`, `docs/protocols/aorus-waterforce-x2.md`) | command set, report layout, preset curves |
| [aorus-waterforce-x2-linux](https://github.com/kiwi1005/aorus-waterforce-x2-linux) `0e504b3` | firmware 2.x layout |
| [SignalRGB MR 1258](https://gitlab.com/signalrgb/signal-plugins/-/merge_requests/1258) | custom-mode and flat-curve sequence. Its pump minimum of 1600 is not adopted |
| [OpenRGB MR 3224](https://gitlab.com/CalcProgrammer1/OpenRGB/-/merge_requests/3224) | confirms VID/PID, usage, output length |
| [FanControl plugin API](https://github.com/Rem0/FanControl.Releases/wiki/Plugins) and [FanControl.DataServer](https://github.com/JesusRomero77/FanControl.DataServer) | plugin interfaces; public read-only IPC for CPU temperature |
| [Gigabyte 360 ICE specifications](https://www.gigabyte.com/CPU-Cooler/AORUS-WATERFORCE-X-II-360-ICE/sp) | nominal RPM ranges |
