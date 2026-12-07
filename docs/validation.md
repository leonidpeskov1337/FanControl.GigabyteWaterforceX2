# Validation record

What has been tested, on what, and what has not. Design is in [design.md](design.md).

**Test unit:** AORUS WATERFORCE X II 360 ICE, firmware 2.0, FanControl 287, AMD CPU. GCC uninstalled; no other cooler software running.

**Contents:** [Automated tests](#automated-tests) · [On hardware](#on-hardware) · [Failures that shaped the design](#failures-that-shaped-the-design) · [Not verified](#not-verified) · [Idle fan stalls](#idle-fan-stalls) · [Single-sample pump report](#single-sample-pump-report) · [False readings](#false-readings-without-any-command) · [Recovery](#recovery)

## Automated tests

Mock tests run with `dotnet test Tests/FanControl.GigabyteWaterforce.Tests.csproj -c Release`. They cover the protocol serializers and captured fixtures, session guards, the governor (faults, superseded requests, startup grace, shutdown restore), the baseline store, profile setup, option parsing, and the README preset table against the code. They never open the cooler.

## On hardware

All of these passed.

| Area | What was checked |
|---|---|
| Read-only | identity, firmware, model; 30 continuous samples (idle fan 993–1128, pump 2924–3004 RPM) |
| Fan control | flat 1200 and 1500 RPM; 2000 RPM; ramp 1500 → 2000 → 2400 while staying in Customized; stop and restart. Each with exact restoration |
| Pump control | Turbo/Balanced switching (Turbo about 3240–3260 RPM); Customized 2500 and 3000 RPM |
| Real plugin API | nine phases: manual 78 % and 100 %, independent resets, pump 0 % = 2500 RPM without stopping, fan stop below 55 °C and restart |
| Inside real FanControl | fans Turbo + pump Turbo; fans Balanced + pump Quiet; manual 78 % on both; manual fan 0 % with pump 0 %; Zero RPM curve holding the fan at 0 RPM at 48 °C |
| Installation | first load created the seven presets, paired both sensors, selected fans Quiet / pump Balanced, restarted once, took backups |
| FanControl exit | restores Quiet/Balanced and the original curves |

## Failures that shaped the design

| Failure | Fix |
|---|---|
| Flat 1500 RPM entered from Quiet dipped the fan to 885–910 RPM, twice | write the `E6` curve before `E5` Customized |
| Direct Quiet → 2400 RPM aborted at 947 RPM | stay in Customized and change targets in steps; the direct jump is not used |
| A single pump 2800 RPM probe read back correctly but missed its speed criterion | not retried; 2500 and 3000 RPM were verified instead |
| A user slider move tripped the 950 RPM floor and latched the controls off | floor and startup grace reworked |
| At exit the CPU read failed, leaving the cooler in Turbo with modified curves | cached CPU reading and the saved baseline |

## Not verified

- The fan-guard debounce, write deadband and fault recovery added after the 16:17 fault (see the log) are covered by unit tests only; they have not been run on the cooler yet.
- The exact 65 °C Zero RPM switch on hardware. A heat test only showed the 1000 RPM request at 76.9 °C because the host was starved of CPU; the boundary is covered by unit tests only.
- Other X II sizes and firmware versions.
- Sleep/resume, USB unplug, crash, long runs. A Linux kernel patch reports the device disconnecting on resume; Windows behavior is unknown.
- FanControl exiting while its sensor pipe fails mid-cycle can still leave the cooler in Turbo until the next start restores the saved baseline.
- Whether the cooler's own firmware falls back safely if the host disappears. Nothing here relies on it.

## Idle fan stalls

On 2026-12-06 the settled-RPM fault fired twice while the fan sat at a flat 1000 RPM request near 48 °C with no writes for several minutes: measured 482 RPM at 17:26 and 0 RPM at 21:35. Each time the plugin released to Turbo and recovered after 60 s. A HID command also timed out once (18:58) and latched control until restart. Whether the fan really stalls or the cooler misreports was not established. A floor of 1100 RPM was tried in v0.2.1 and then withdrawn, so the minimum is 1000 RPM again; the cause is still open. Faults log the last 12 samples so the next one shows which it is.

## Single-sample pump report

On 2026-12-06 at 23:34 (v0.2.1) the cooler reported pump 0 RPM for one sample between steady readings of 2660–2740 RPM, with a normal fan. The RPM guard acted on that single sample and latched, leaving the cooler in Turbo until restart. v0.2.2 changed it to need 3 consecutive out-of-range samples and to recover like the other transient faults.

## False readings without any command

On 2026-12-07 the cooler was recorded for 64 minutes with FanControl closed, in its own Quiet fan and Balanced pump modes, with read queries only (3600 samples). The fan reading jumped four times while the pump stayed steady: 1772, 366, 442, and one burst of 1770, 457, 0, 271 RPM, each time back near 1100 RPM within about 2 s. A real stop takes several seconds to spin up again, so these are taken to be false readings. Near the end (22:25 local) the pump read 0 RPM for 3 samples between readings of 2977 and 2917 RPM while the fan stayed steady; under the earlier 3-sample rule that alone would have faulted. No timeouts occurred. The thresholds were raised from 3 to 10 samples and command timeouts made recoverable; both changes are covered by unit tests only.

## Recovery

- Start FanControl once with the plugin installed: the baseline file restores the original modes.
- Or select fan Quiet / pump Balanced in GCC.
- If the cooler does not answer and temperatures climb, shut Windows down normally. Do not cut pump power.
