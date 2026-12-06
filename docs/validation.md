# Validation record

Unit: AORUS WATERFORCE X II 360 ICE, firmware 2.0, FanControl 287, Ryzen CPU, GCC uninstalled. Tests were run with GCC absent and all other cooler software closed.

## Automated

198 mock tests (`dotnet test Tests/FanControl.GigabyteWaterforce.Tests.csproj -c Release`): protocol serializers and fixtures, session guards, the V2 governor (faults, supersession, grace, shutdown restore), baseline store, profile setup, option parsing, and the first-generation layouts against synthetic data.

## On hardware

| Check | Result |
|---|---|
| Identity, firmware, model, 30 continuous read-only samples | passed; fan 993–1128, pump 2924–3004 RPM at idle |
| Fan flat 1200 and 1500 RPM, then 2000; ramp 1500→2000→2400 staying in Customized | passed with exact restoration |
| Fan direct Quiet→2400 | failed at 947 RPM; not repeated |
| Pump Turbo/Balanced switching | passed (Turbo about 3240–3260 RPM) |
| Pump Customized 2500 and 3000 RPM | passed; 2800 single probe missed its speed criterion |
| Fan stop and restart | passed |
| Real plugin API, nine phases (manual 78 % and 100 %, independent resets, pump 0 % = 2500 RPM without stopping, fan stop below 55 °C and restart) | passed |
| Inside the real FanControl host: fans Turbo + pump Turbo; fans Balanced + pump Quiet; manual 78 % on both; manual fan 0 % with pump 0 %; Zero RPM curve holding the fan at 0 RPM at 48 °C | passed |
| Installation: first load created the seven presets, paired both sensors, selected fans Quiet / pump Balanced, one automatic restart, backups taken | passed |
| Exit from FanControl restores Quiet/Balanced and the original curves | passed after adding the cached-CPU restore and the baseline store |

Earlier failures that drove the design: flat-1500 entry from Quiet dipped to 885–910 RPM (fixed by writing the curve before Customized); a user slider move once tripped the 950 RPM floor and latched controls off (floor and grace reworked); at shutdown the CPU read failed and the cooler was left in Turbo with modified curves (cached read, baseline).

## Not verified

- The exact 65 °C Zero RPM switch on hardware. A heat test only showed the 1000 RPM request at 76.9 °C because the host was starved of CPU; the boundary is covered by unit tests only.
- The first-generation model after these changes (the recurring `B6` was removed there).
- Other X II sizes and firmware versions.
- Sleep/resume, USB unplug, crash, long-duration runs. A Linux kernel patch reports the device disconnecting on resume; Windows behavior is unknown.
- FanControl exit when the sensor pipe fails mid-cycle can still leave the cooler in Turbo until the next start restores the saved baseline.
- Whether the cooler's own firmware falls back to a safe state if the host disappears. Nothing here relies on it.

## Recovery

If the cooler is left in an unexpected state, start FanControl once with the plugin installed (the baseline store restores the original modes), or select fan Quiet / pump Balanced in GCC. If the cooler does not answer and temperatures climb, shut Windows down normally; do not cut pump power.
