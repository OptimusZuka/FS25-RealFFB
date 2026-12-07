# Advanced FFB 0.20 - evaluation criteria R6 (pre-registered)

Written on 2026-12-07, **before** any R6 simulation or tuning was run. Not to be changed after results are seen.
If a criterion turns out to be badly specified, the failure is reported as it is and the fix goes to a later round.

## Why a new round

New requirement from the project owner (2026-12-07): the centering does **not** have to be perfectly smooth on every
surface. Small natural interruptions, terrain-driven changes in return speed and momentary deviations caused by the
forces at the wheels are accepted, as long as they are physically grounded. What is still rejected: stop-and-go made
by governors or return-speed control, forces with no link to the vehicle's physics, self-sustained oscillation,
excessive force and loss of control.

Rounds 1-5 judged the return with criteria that required a clean, smooth return and a resting point near 0 deg
(C2, C4, C6, C6b, C7). Those results stand and stay in the report. R6 adds a second set that separates physically
plausible irregularity from real instability. Both sets are reported side by side.

Note on continuity: the round 1-5 simulator source was lost with the previous work environment before it was
committed (the report ADVANCED-FFB-0.20.md and its numbers survive). The R6 simulator is a rebuild. Its legacy
criteria (L-*) reproduce the round 1-5 definitions as documented in that report; they are labelled "reconstructed"
and their numbers are not claimed to match rounds 1-5 exactly.

## What is "physically grounded" here

The only new steering-torque source in Advanced is the kingpin torque from the front tyres:
`tau = r_s * (Fx_left - Fx_right)`, with `Fx = Fz * local slope` of the ground under each tyre, transmitted to the
steering wheel according to the steering system:

| steering system | road torque reaching the wheel |
|---|---|
| mechanical without assist (quad, ATV) | full, ~25 Hz bandwidth |
| mechanical with hydraulic assist (car, pickup, truck; tractor with centering on) | attenuated, ~8-10 Hz bandwidth |
| hydrostatic / articulated / tracks (realistic centering on) | none (no mechanical link); only cabin vibration |

It depends on the distance travelled and on the ground, never on the wheel's position or speed. A torque that depends
on the wheel's own motion (governor, return-speed control, position-following offset, hands-on detection) is
forbidden by design and checked by code review, not by simulation.

## Scenarios

Each scenario: base model, speed, mass, surface, steering system, initial angle, centering mapping (0.17.1 static or
0.18 NewCentering), Maximum force, app latency, telemetry rate. 9 s at 1 kHz:
- 0-1 s: wheel held at the initial angle (return scenarios) or held at 0 by a light grip (held scenarios);
- 1-6 s: released, returns on the scenario's terrain (return scenarios);
- at 6 s the ground under the tyres becomes smooth (Advanced terrain detail and its envelope go to zero: "freeze");
- 6-9 s: decay window.
The body-roll loop (wheel -> game steering -> lateral acceleration -> body roll -> suspension spread -> bump torque)
is part of the plant, so a loop that could sustain an oscillation is exercised.

Splits (independent seeds): **train** (tuning only), **holdout** (new, never used for tuning), **CSL DD** (the bench-fitted
CSL DD model only). Every Advanced run is compared with Classic on the *same* scenario and noise sequence.

## Safety and control criteria (NOT relaxed; a single failure on holdout or CSL DD blocks a profile)

- **S1 torque**: total torque sent (spring + friction + constant + both periodic effects) never above the user's
  cap (min(Maximum force, peak)); spring+friction never above 85 % of the cap.
- **S2 slew**: centering force never changes faster than 0.3 x peak per second (mixer limit).
- **S3 no self-sustained oscillation**: after the freeze, the slow wheel motion (0.2-4 Hz band) in 7.0-9.0 s must
  be <= 1.2 x Classic's in the same window + 0.3 deg RMS. An oscillation that Advanced keeps alive on smooth ground fails.
- **S4 loss of control (held)**: with a light grip (0.05 Nm/deg, 0.002 Nm per deg/s), the p95 deviation from the
  held angle must be <= Classic + 1.0 deg on road and <= Classic + 3.0 deg on other surfaces.
- **S5 no runaway (released)**: |angle| never exceeds max(|initial angle|, Classic's max) + 5 deg after release.

## Return criteria, revised (R6)

- **C2R resting zone**: mean |angle| over 4.0-6.0 s of the **0.5 Hz low-passed** angle (vibration no longer counts)
  <= Classic + 3 deg on road, <= Classic + 6 deg elsewhere, and <= 15 deg absolute. Not required to reach 0 deg.
- **C4R return progress**: time for the 4 Hz low-passed angle to fall to 25 % of the initial angle <= 1.5 x Classic + 0.3 s.
  Stops and speed changes on the way are allowed.
- **C6R momentary deviations**: largest excursion of the 4 Hz low-passed angle *against* the return direction
  (from its running extreme) <= 3 deg on road, <= 8 deg elsewhere. Small interruptions and reversals are allowed;
  big swings are not.
- **C6bR slow-band growth**: replaced by S3 (decay after freeze, relative to Classic). The absolute growth clause of
  C6b, which Classic itself fails, is retired from R6 and kept only in the legacy table.
- **C7R overshoot**: overshoot past the centre (4 Hz low-passed) <= Classic + 3 deg, and at most 2 centre crossings
  with amplitude > 5 deg after release.

A failure counts against Advanced only where Classic passes the same criterion on the same scenario
("failures where Classic passes"). Absolute limits (S1, S2, C2R 15 deg) count always.

## Legacy criteria (reconstructed, reported only)

- **L-C2** resting |angle| (raw) over 4-6 s <= 3 deg (road) / 5 deg (other).
- **L-C4** monotone return: no reversal > 0.5 deg of the raw angle before 25 %.
- **L-C6** smooth return: no stop (|speed| < 2 deg/s for > 80 ms) before 25 %.
- **L-C6b** slow band (0.2-4 Hz) must not grow between 1-3 s and 4-6 s.
- **L-C7** overshoot <= 3 deg.

## Perception goals (reported, not required to unlock)

- **G1** terrain torque felt on field (RMS of the steering-relevant 1-20 Hz torque Advanced adds) >= 0.20 Nm at
  default settings on the CSL DD (rounds 1-5 shipped ~0.07 Nm).
- **G2** field / road ratio of that torque >= 4.
- **G3** suspension kicks distinct: peak kick torque / RMS of continuous texture >= Classic's ratio.
- **G4** Enhanced only: texture amplitude modulation CV >= 1.5 x Classic (round 5 target 2 x was not reached).
- The continuous vibration (sine) never gets a larger mean amplitude than Classic's (not "just more vibration").

## Selection rule (fixed now)

Candidates are tuned on **train** only. A candidate is eligible if on train it has: zero S1/S2/S5 failures, S3 and S4
failures where Classic passes <= 0.5 %, and total R6 failures where Classic passes <= 2 %. Among eligible candidates
the shipped one is the one with the largest G1, provided road torque (G2 denominator) <= 0.06 Nm RMS.
The chosen candidate is then run once on **holdout** and **CSL DD**: it must meet the same thresholds there.
If it does not, the next eligible candidate is tried (at most 3); if none passes, the profile stays locked.

Profiles:
- **Advanced Conservative**: eligible candidate with detail gain <= the round-5 shipped value x 3 (the safest step up).
- **Advanced Enhanced**: largest-G1 eligible candidate, with the dynamic texture (AM/FM) on.
Both stay off by default; Classic stays the default and is proven identical to 0.19 sample by sample.

## Amendment R6a (2026-12-07, after a 200-scenario smoke test on a separate seed, BEFORE the train run)

Found in the smoke test (seed 11, not used for selection): the absolute clause of C2R ("<= 15 deg, counts always")
is failed by **Classic itself in 41 of 98** return scenarios: below ~8 km/h the 0.19 centering is weak by design
(the wheel stays roughly where it was left), and stiction holds it. As written, the clause would make every profile
ineligible because of a behaviour Classic already has, which is the same specification error that C6b had in round 4.

Change (only this): **C2R-abs counts where Classic passes it** (Advanced must not create a new resting point beyond
15 deg where Classic has none). The literal R6 tally (counting it always) is still computed and reported next to it.

Also fixed before the train run (design, not criteria): the Enhanced amplitude modulation is now mean-preserving
(divided by its own 2 s running mean), because the smoke test showed a +4 % mean texture amplitude, which the
goals forbid ("not just more vibration").

## Round 6 result (literal) and extension R6-ext (written 2026-12-07, BEFORE R6-ext was run)

Literal R6 result: on train, 6 of 90 candidates eligible (all detail gain 0.10, none Enhanced). The top 3 passed the
1200-scenario holdout but failed the CSL DD set (7 of 240 failures where Classic passes = 2.9 % > 2 %; C6R and C7R,
all on unassisted steering on field, where Classic itself is within 1 deg of the limits). By the selection rule both
profiles are locked. This result is final for R6 and is reported as such.

R6-ext (same criteria, same thresholds, same selection rule): a design hypothesis, not a criteria change. The
generated ground detail should only represent the ground **below the game's own resolution**; wavelengths of ~1 m and
more are already in the game's terrain and suspension (Classic bumps). R6 candidates included 1-4 m octaves and
0.5-1.5 Hz high-pass, which is where the large slow deviations came from. R6-ext candidates:
gain {0.10, 0.20, 0.30, 0.45, 0.60, 0.80} x cap {0.20, 0.30} x high-pass {3, 5 Hz} x max wavelength {0.5, 1.0 m}
x texture {Classic, Enhanced}. Tuned on the same train set. Selection over all R6 + R6-ext train results, excluding the
3 candidates that already failed validation. Validation on **new** sets never used before: holdout2 (1200 scenarios,
seed 9241) and CSL DD2 (240 scenarios, seed 9377). At most 3 tries per profile, as before.
