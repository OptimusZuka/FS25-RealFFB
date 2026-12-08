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

- **Ground-slope proxy of the front tyres' kingpin torque**: motivated by `tau = r_s (Fx_left - Fx_right)`,
  `Fx = Fz x slope`, but the code computes `gain x MaxNm x roughness x (slope_left - slope_right)`: it does not use `Fz`
  or `r_s` (corrected in round 7). The ground below the game's resolution is generated from the distance travelled (value noise, ISO 8608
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

---

# Round 7 - physical redistribution (2026-12-07/08)

Criteria: `docs/dev/CRITERIA-R7.md` (written before tuning; one specification error found during the run, reported
there with the R7a amendment, which is **not** self-applied). Simulator: `tools/sim/r7_sim.py`. R6 tools unchanged.

## What changed in the physics

- **Steering hardware decides what reaches the wheel, not the centering preference.** The John Deere 3650 has
  hydrostatic steering. Non-reactive hydrostatic units feed no wheel force back to the steering wheel and have no
  self-aligning action. Hydrostatic, articulated and tracked vehicles are now modelled as non-reactive in every Advanced
  profile (R6 Conservative included: on these vehicles it now adds nothing). Classic's spring stays the centering preference.
- **Measured data first.** The game's own tyre contact forces (`TyreRaw`) are real: ~64 Hz while driving, front-axle
  load varying 34-53 % of its mean with 55-75 % of that above 3 Hz (trace sessions 7-9). Units are unconfirmed (the
  8.1 t vehicle's loads sum to 41 against 79 kN), so loads are normalised by their running mean. The physical test
  recording has no `TyreRaw` (the trace file was full); the recorder now stores the steered wheels' forces.
- **Doc vs code (R6):** the R6 code computed `rough x slope` and never used `Fz` or `r_s`; the documentation is corrected:
  R6 is a ground-slope proxy, not a kingpin-torque model.
- **CSL DD model** recalibrated with 10 clean returns of the recording: viscous friction x1.35 of the bench value
  (return time bias from -23 % to ~0; scatter +-40 % per return, hands not excluded).

## Anti-stiction (CSL DD, centering vehicles, 240 scenarios)

| background sine | x0.5 Hz | x1 Hz | x2 Hz |
|---|---|---|---|
| 100 % (Classic) | - | rest 5.8 deg | - |
| 75 % | 6.3 | 6.3 | 6.5 |
| 50 % | 6.8 | 6.8 | 6.9 |
| 25 % | 7.2 | 7.2 | 7.2 |
| 0 % | - | 7.3 | - |

The amplitude decides the resting point; the frequency barely does (a lower frequency gives slightly more stops, a
higher one slightly worse rest). Return time hardly changes. So the sine has to stay in vehicles that center, and can
give way in vehicles that do not.

## Architecture tested (Advanced Structural)

Background (Classic sine share), common structural excitation (measured front-axle load, second-order high-pass
6 Hz: column / cabin vibration), directional reaction (measured left-right load, mechanical steering only, either
replacing Classic's road bump or not used: never both), event emphasis (background recedes smoothly on events).
Gear bases: x0.4 and 12 Hz smoothing (no physical validation of gear noise). Spring, damper and friction untouched.
Without valid tyre data (multiplayer client, no contact, invalid numbers) the output is exactly Classic.

## Results

- **Grid 1 (192 candidates, same parameters for every class): 0 eligible**, literal or R7a. Removing Classic's road
  bump on mechanical steering worsened returns even when the measured reaction replaced it; a free (non-centering)
  wheel crept up to 35-50 deg under structural vibration with a 3 Hz band (fixed by the 6-10 Hz second-order band).
- **Specification error**: Classic against itself (another random seed) already fails "zero new absolute failures"
  in every class (1-8 per class) and reaches 3 % regression on trucks. Literal R7 cannot be met by the reference.
- **Grid 2 (108 class-split candidates)**: literal 0, R7a 45. Best by the rule:
  vehicles that center: background 100 %, structural 0.1; vehicles that do not: background 15 %, structural 0.5;
  mechanical: Classic's road bump kept, no directional reaction.
- **Validation (new sets): FAILED** (3 tries used). Per class, best candidate:

| class | holdout: new abs (noise) | regression (noise) | event contrast P1 (Classic) | information P2 (Classic) | vibration budget |
|---|---|---|---|---|---|
| hydrostatic tractor, centering off | 1 (8) | 0 (0) | **1.98** (0.31) | **0.37** (-0.01) | 0.26 |
| hydrostatic tractor, centering ON | **5 (2)** | **7 (4)** | 0.06 (0.97) | -0.06 (-0.01) | 0.91 |
| truck / pickup | 5 (4) | 0 (2) | 0.05 (0.97) | -0.02 (0.00) | 0.99 |
| quad | 6 (9) | 0 (3) | 0.07 (0.97) | -0.02 (-0.01) | 0.99 |
| articulated | 2 (14) | 0 (0) | **2.25** (0.29) | **0.34** (0.01) | 0.27 |
| tracks | 0 (11) | 0 (0) | **2.32** (0.31) | **0.37** (0.01) | 0.25 |

CSL DD set: every class within its noise baseline. Literal criteria: failed everywhere.

**Advanced Structural is LOCKED.** It fails on the class that matters most for the owner's setup: a hydrostatic tractor
with centering ON (the John Deere 3650 with Realistic centering off). There, dropping Classic's one-sided road bump
(physically right for non-reactive steering) made returns worse than Classic's own noise, and the small structural
part adds no contrast (0.06 against Classic's bump 0.97).

Where it works: vehicles that do **not** center (hydrostatic with realistic centering, articulated, tracks): event
contrast 6-8 x Classic, the felt vibration follows the measured ground (correlation 0.34-0.37 against ~0), 55 % of the
vibration outside the sine's frequency, a quarter of Classic's vibration in total, no regression, absolute failures
inside the noise baseline. This part passes R7a on every set, but R7a is not approved and literal fails.

## Findings about Classic (not hidden)

- Released wheels of vehicles that do not center creep more than 5 deg under Classic's own vibration (15-16 of 200
  holdout scenarios per such class): stick-slip under the sine and the one-sided road bump. Advanced Structural on
  those vehicles: 0-2.
- Slow motion that does not decay after the ground becomes smooth in 6-9 of 200 holdout scenarios of centering vehicles.
- Both are chaotic: Classic against itself with another seed flips them.

## Code fixes in this round

Advanced follows the Texture slider (structural) and Bumps (directional); procedural ground keeps its position when
the vehicle stops, reverses or restarts (signed distance); steered pair chosen by steering angle (rear-steered
machines), front-most only as fallback; per-wheel contact and invalid numbers zero the components; unknown ground
generates nothing; the 5 Hz / 8 Hz filter pair of R6 no longer meets on tractors (no link there); the mixer leaves
room for the adapter's helper force in Advanced (Classic unchanged: reserve 0); limits are documented as request
limits (DirectInput cannot verify the real torque); the damper is documented as a speed reaction outside the budget.
Mixer + DirectInput mapping parity test between C# and the simulators' port (`tools/sim/mixmap.py`). Gear bases:
two-mass plant with a real gap instead of a timed interruption.

## Next step (needs the owner's decision)

1. Approve or reject R7a (noise-calibrated comparison).
2. If approved, one hypothesis for R8: Structural only where the vehicle does not center (Classic everywhere else),
   validated as its own candidate on new sets. On the owner's setup (centering on for every vehicle) this changes
   nothing; it helps with Realistic centering on.
3. For a perceptible difference on a centering hydrostatic tractor, the question is no longer physics but preference:
   Classic's directional road push is not physical on that steering, yet removing it degrades the return in simulation.


---

# Round 8 (2026-12-08) - owner decisions and result

The project owner approved **R7a** (noise-calibrated comparison) and the build on the experimental branch.
Round 7's best candidate failed even under R7a, on hydrostatic tractors with centering on. Round 8 tests the one
hypothesis named in round 7's report: Advanced Structural **only on vehicles that do not center**; vehicles that center
stay exactly Classic. Validated once, on two new sets never used before (holdout3: 1200 scenarios, seed 9601;
CSL DD3: 300 scenarios, seed 9733).

| class | holdout3 new abs (noise) | regression (noise) | CSL DD3 new abs (noise) | regression (noise) |
|---|---|---|---|---|
| hydrostatic tractor, centering off | 1 (12) | 0 (0) | 2 (2) | 0 (0) |
| hydrostatic tractor, centering on | 0 (3) | 0 (3) | 0 (2) | 0 (0) |
| truck / pickup | 0 (3) | 0 (3) | 0 (1) | 0 (0) |
| quad | 0 (4) | 0 (2) | 0 (2) | 0 (2) |
| articulated | 2 (14) | 0 (0) | 0 (2) | 0 (0) |
| tracks | 2 (14) | 0 (0) | 0 (2) | 0 (0) |

Largest "worse than Classic" values: A5 creep 32.8 deg on holdout3 against a Classic-vs-Classic noise of 36.8 deg
(R7a allows 2 x); A3 0. **R7a: PASS on both sets. Literal R7: FAIL** (as every candidate, and Classic against itself).

**Advanced Structural is unlocked** (experimental, off by default). In practice: with **Realistic centering on**,
hydrostatic, articulated and tracked vehicles get the measured-tyre structure (event contrast 6-8 x Classic, felt
vibration following the measured ground, a quarter of Classic's total vibration); every vehicle that centers is
exactly Classic. With Realistic centering off (every vehicle centers), Advanced Structural changes nothing.
Not validated on real hardware; gear-noise behaviour on Logitech bases not physically validated.

---

# Round 9 (final, 2026-12-08)

Trigger: the physical test of Advanced Structural (R8) felt "not that different". The recording (John Deere 3650,
Realistic centering on, tyre data valid 99 % of the time) showed:
- the R8 profile cut the total vibration on field to ~30 % of Classic (sine 0.68 -> 0.12 Nm, structure 0.12 Nm RMS):
  calmer, not richer;
- the R7 perception metric (event peak / background) rewarded lowering the background: a flaw of the metric;
- the simulator's surface assumption was wrong: measured tyre-load fluctuation on road is 50-80 % of field
  (12-22 km/h: 0.14 vs 0.17; 22-40 km/h: 0.12 vs 0.24), not 35 %.

R9 (criteria `docs/dev/CRITERIA-R9.md`, pre-registered): real JD 3650 loads per surface, no invented gains; total
vibration 0.8-1.0 x Classic; events at least 1.5 x Classic's bump peak in Nm; field/road contrast at least 0.8 x
Classic's; safety and regression with R7a.

- Train: 2 of 50 eligible (background 75 %, structure 0.8). The window is narrow: more structure raises road almost as
  much as field (the measured signal barely tells them apart), lowers the field/road contrast, and makes released
  non-centering wheels creep beyond the noise baseline.
- Validation: **FAILED** on both new sets. CSL DD: events only 1.15 x Classic's bump (need 1.5 x); holdout: events
  1.51 x but creep failures on articulated / tracked vehicles above the noise baseline.

**Conclusion of the Advanced FFB investigation.** Within the safety limits, the vibration budget and the information
the game really provides, no Advanced profile gives a clearly better feel than Classic on a hydrostatic tractor:
- FS25's tyre contact forces vary almost as much on asphalt as in a ploughed field, so they carry little ground
  information beyond what Classic's texture already shows;
- on non-reactive steering, directional wheel forces are not physical, and Classic's road push cannot be removed without
  degrading the return in vehicles that center;
- every gain in perceived detail on a free (non-centering) wheel costs creep.
Advanced Structural stays as validated in R8 (experimental, off by default) unless the owner decides to close it.


## Closed (2026-12-08)

The project owner closed Advanced FFB after round 9. Classic is the only engine. The Advanced profiles were removed
from the interface and are locked in code (kept for the record and the tests). The Test Lab stays without an engine
choice: switching single forces off, live values and the session recorder (which now also stores the steered wheels'
measured tyre forces).
