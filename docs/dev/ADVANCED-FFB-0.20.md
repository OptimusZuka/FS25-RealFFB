# Advanced FFB 0.20 - report (rounds 1-6)

Status: **experimental, off by default. Not validated on real hardware.** Everything below comes from simulation.
Classic (the 0.19 force feedback) is unchanged, stays the default, and is proven identical to 0.19 sample by sample
(test `adv: Classic identical to the frozen 0.19 engine`).

## Rounds 1-5 (summary; full numbers in the earlier version of this report sent on 2026-12-06)

- Advanced Conservative shipped as a subtle terrain detail: ~0.07 Nm RMS on field, 0.006 Nm on road, centering
  identical to Classic. Judged too close to Classic by the project owner.
- Advanced Enhanced (dynamic texture, round 5): 122 of 1260 failures where Classic passes (9.7 %), perception goals not
  met. Locked.
- Known weaknesses kept on record: C6 failed by Classic in 943 of 1260 scenarios; first C6b implementation had an FFT
  wrap-around bug (fixed filter, unchanged criterion); C6b's growth clause failed by Classic in 144 of 1260.
- The round 1-5 code (C#, simulator) was lost with the work environment before it was committed. Round 6 rebuilt it.

## Round 6 - new requirement

The return to centre no longer has to be perfectly smooth. Physically grounded irregularities (short stops, terrain-driven
speed changes, momentary deviations from the forces at the wheels) are accepted. Still rejected: governors, return-speed
control, forces unrelated to the vehicle's physics, self-sustained oscillation, excessive force, loss of control.

Criteria: `docs/dev/CRITERIA-R6.md`, written and committed **before** any R6 run (commit 6091aca), amended once before
the train run (R6a, commit 77a3cc7) and extended once before R6-ext (commit a4320e1). Each amendment states why.

### What Advanced does now (physics)

- **Kingpin torque of the two front tyres**: `tau = r_s (Fx_left - Fx_right)`, `Fx = Fz x slope of the ground under
  that tyre`. The ground below the game's resolution is generated from the distance travelled (value noise, ISO 8608
  equal-slope octaves). Each front tyre has its own ground and its own ground class (per-wheel surface from the mod;
  front axle found by wheel position, not by index).
- **Steering system**: unassisted mechanical (quad, ATV): full torque, ~25 Hz; hydraulically assisted mechanical
  (car, pickup, truck): 60 %, ~10 Hz; tractor with centering on: 50 %, ~8 Hz; hydrostatic / articulated / tracks with
  realistic centering: no mechanical link, no terrain torque (only the cabin vibration).
- Depends only on distance, speed and ground. **Never on the wheel's position or speed**: no governor, no return-speed
  control, no hands-on detection, nothing that follows the wheel.
- Centering, damping and friction: identical to Classic (tested). The torque cap, the 85 % hold limit and the spring slew
  limit are the mixer's, unchanged.

### Simulator (rebuilt)

1 kHz plant per base (inertia, Coulomb friction with stiction, viscous friction, backlash on gear/belt bases), the
base's condition effects as the app maps them (0.17.1 static centering and 0.18 NewCentering), the app at 200 Hz with
4-20 ms latency, FS25 telemetry at 20-60 Hz, and a vehicle model with body roll that **closes the loop** wheel ->
game steering -> lateral acceleration -> roll -> suspension spread -> bump torque -> wheel. Bases: CSL DD 8 Nm
(bench fit), CSL DD 5 Nm, high-end DD, R5, G29, T300 (all but the first are estimates).
Each scenario: 1 s held, 5 s released on its terrain, then the ground under the tyres becomes smooth ("freeze") and
3 s of decay: an oscillation that Advanced keeps alive on smooth ground fails S3.
Not simulated: the oscillation guard (it trips at ~1300 deg/s, far above anything seen here) and the force ramp-in.

### Results

Train: 400 scenarios. Holdout2: 1200 new scenarios. CSL DD2: 240 new scenarios on the bench-fitted CSL DD.
"wc" = failures where Classic passes the same criterion on the same scenario.

**R6 (literal)**: 6 of 90 candidates eligible on train, all with the round-5 gain. The best 3 passed holdout (24 of 1200)
but **failed CSL DD (7 of 240 = 2.9 %)**, all C6R/C7R on unassisted steering on field, where Classic itself is within
1 deg of the limit. By the rule: both profiles locked.

**R6-ext** (design hypothesis registered before running: the generated detail should only represent ground below the
game's resolution, so no octaves above 1 m and nothing below 3-5 Hz): 25 of 183 candidates eligible on train.

| | train (400) | holdout2 (1200) | CSL DD2 (240) |
|---|---|---|---|
| **Advanced Conservative** (gain 0.30, cap 30 %, high-pass 5 Hz, wavelengths <= 1 m) | 7 wc (1.75 %) | 21 wc (1.75 %) | 4 wc (1.7 %) |
| S1 torque / S2 slew / S3 decay / S4 held / S5 runaway | 0 / 0 / 0 / 0 / 0 | 0 / 0 / 0 / 0 / 0 | 0 / 0 / 0 / 0 / 0 |
| failures that remain | C6R, C7R | C6R 15, C7R 7 | C6R 3, C7R 1 |
| terrain felt on field, CSL DD (Nm RMS) | 0.20 | 0.19 | 0.17 |
| field / road ratio | - | 8.6 | 8.9 |
| mean texture vs Classic | 1.00 | 1.00 | 1.00 |

**Passed** on both new sets. This is the shipped Advanced Conservative. Terrain felt on field is **2.4-2.8 x** the round 5
value (0.07 Nm). Goal G1 (>= 0.20 Nm on the CSL DD) is met on train only (0.17-0.19 on the new sets): **not met**.

**Advanced Enhanced: still LOCKED.** No Enhanced candidate was eligible on train in R6 or R6-ext. The best had 11 of 400
wc (2.75 %): S5 (4: on hydrostatic steering, where nothing centers, the modulated vibration makes the released wheel
creep more than 5 deg), C6R 3, C7R 2, S3 1, C2R-abs 1. Its perception goal G4 was met (texture modulation 1.56 x Classic)
and its mean amplitude stayed below Classic's (0.95 x). In this model, a texture that changes with the ground moves the
wheel more, and that crossed the limits. It stays in the build, visible and locked.

![Round 6 candidates](../assets/png/advanced-ffb-r6.png)

### Configurations rejected earlier only for irregular returns

Under R6 the legacy criteria (reconstructed: raw resting point, monotone return, no stop, no growth, overshoot <= 3 deg)
are reported, not used. On train Classic itself fails L-C2 87 times, L-C4 51, L-C6 65, L-C7 42 of ~200 return scenarios:
those criteria judged "smoothness" that Classic never had. Relaxing them did **not** unlock large gains by itself: high
gains (>= 0.45) still fail S4 (held wheel pulled away), S3 (slow motion that does not decay) and C6R (swings > 8 deg),
which protect against loss of control and were not relaxed. What unlocked a 2.4-2.8 x stronger Conservative was removing
the low-frequency, long-wavelength part of the generated detail, which the game already represents.

### Honest limits

- One bench fit (CSL DD); all other bases are estimates. The terrain model is synthetic below the game's resolution.
- The remaining failures sit at the C6R/C7R limits on unassisted steering on field, where Classic is also near them.
- The decision rule allows up to 3 validation tries per profile; R6 used 3 (all failed CSL DD), R6-ext used 1.
- The R6 runs used the simulator before a refactor that moved the Advanced step into one function shared with the
  parity generator; the refactor was checked to reproduce the same results within 1e-13.
- Nothing here is a hardware test.

## Files

- `src/RealFFB/Ffb/AdvancedDetail.cs`, `Ffb/FfbLab.cs`, `SessionRecorder.cs`, `UI/TestLabForm.cs`, `MainForm.Lab.cs`
- `tests/Ffb/AdvancedFfbTests.cs`, `tests/Ffb/FfbEngineReference.cs` (frozen 0.19 engine, never edit)
- `tools/sim/advanced_ffb_sim.py` (`--round6`, `--stage ext`), `tools/sim/make_parity.py`, `tools/sim/plot_r6.py`
- `docs/assets/data/r6*.json`, `r6*.out`, `r6.log`
