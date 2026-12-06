# Draft: Add experimental read-only WATERFORCE X II monitoring and validated protocol groundwork

The original plugin matches only `1044:7A4D` and applies first-generation layouts. The X II ICE unit identifies as `0414:7A5E` and uses different curve/channel semantics and 24-bit RPM fields. This change adds a separate X II implementation exposing fan/pump RPM without registering unverified liquid-temperature or control sensors.

HID I/O runs on a serialized background worker, stale values become unavailable, and disconnects trigger bounded reconnect attempts. Diagnostics default to documented information queries and log raw reports with optional CPU readings through FanControl's public sensor IPC. The previous automatic pump-test program is retained as noncompiled reference material.

Independent serializers, runtime validation and mocked tests prepare fan curve/pump preset work. X II controls and E0 are not activated in FanControl. Runtime sessions reject flash saves, pump curves, firmware, LCD and RGB commands. The old first-generation repeated B6 save is removed; first-generation pump behavior without it requires hardware regression before merging.

## Validation

- Baseline and modified Release builds succeeded using .NET SDK 9.0.321.
- Mocked tests cover identity, framing, captured packets, firmware-specific E0 serialization, invalid inputs, stale data, write policy, concurrency, lifecycle/reconnect, and bounded-test abort/rollback.
- Physical read-only validation: X II ICE, firmware 2.0, model 1, Quiet/Balanced. D6/DE/C7/DD/D9/DA succeeded, and 30 continuous RPM/CPU samples completed without sample errors.
- User's independent GCC idle reference broadly agrees with RPM scale; simultaneous calibration remains pending.
- An explicitly approved 1200-RPM fan-only test produced a physical RPM response without B6/E0, followed by verified original curve/Quiet mode restoration and 15 post-restoration samples at baseline fan speed. This is one target and a short duration only.
- Current mocked suite: 124 passing; both Release builds pass. Separately approved pump test verified physical Turbo/Balanced response and complete original-configuration readback; see hardware results.

## Not ready for a full-support release

Pump custom/variable-RPM control, other fan targets/continuous operation, live E0, deployment, GCC-independence validation, Windows sleep/reboot tests and hardware fallback validation remain unverified. The approved fan-range group completed 1000 then aborted at 1500; original state was restored and 2000/2400 were not executed. The separately approved revised group reproduced a 910-RPM fan dip while CPU fell and aborted with successful restoration. Higher-target live fan tests are now blocked pending GCC capture; 2000/2400 remain untested. A single post-restoration fan RPM spike remains unresolved; 30 follow-up samples did not repeat it. Public IPC exposes no hardware sample timestamp. Original X pump behavior after removing recurring flash saves needs first-generation validation. Source/attribution notes are documented; the upstream README's MIT declaration lacks a standalone LICENSE and needs maintainer confirmation.

This is a local draft only. No pull request, push or remote comment has been created.



