# Captured 947-RPM status report

`fan-transition-947.hex` is an unmodified 256-byte ID99/DA response captured on the local ICE firmware2.0 unit, at2026-12-05 22:50:24.754623 local time, during the approved GCC-free remaining group.

It decodes fan947 and pump2983 RPM, with genuine CPU45.750008C. It was the third active2400 observation after1041/1088; the conservative950 floor ended the group immediately. No pump test followed. Native restoration read back original Quiet/Balanced and both curves; normal monitoring later confirmed settled fan RPM. This sample is neither zero nor invalid, and is not filtered or rounded up. It does not by itself establish the cause of the transition or a physical fan stall.

Source: `DiagnosticTool/gcc-free-remaining-control-20261205T204947806Z-test.jsonl`, SHA256 `6EB10F66ABF200ECF29AA76782A674D3C6CD3B65C4772BD6AB85620F093A3BB1`. Fixture SHA256 including final LF: `63F07A267781802425AE6B82917487220702B37DB3201D79511235C48A9263C7`.

Unit tests parse the captured bytes and preserve the abort/restoration behavior using a mock transport. They do not replay a physical command. No source was copied from another implementation.
