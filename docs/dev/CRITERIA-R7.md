# Advanced FFB 0.20 - round 7 criteria (pre-registered)

Written 2026-12-07, before any R7 tuning. Not to be changed after results are seen; if one turns out to be badly
specified, the literal result is reported and the fix waits for a later round.

## Findings that shape R7 (before tuning)

- The John Deere 3650 has **hydrostatic power steering** (closed-centre hydraulics). Tractor hydrostatic units come in
  reactive and non-reactive forms. With **non-reactive** steering the wheel forces do not reach the steering wheel and
  there is no self-aligning action; reactive units (an option on recent tractors such as the JD 7R) feed the cylinder
  pressures back to the wheel. FS25 does not say which one a vehicle has, so hydrostatic, articulated and tracked
  vehicles are modelled as **non-reactive**: no directional wheel torque, whatever the user's centering preference.
  The centering preference stays a separate setting (Classic's spring), never a transmission model.
- Real tyre data recorded by the game exists (trace sessions 7-9, `TyreRaw`: lateral slip and contact force per wheel,
  ~64 Hz while driving). Front-axle common load varies 34-53 % of its mean, 55-75 % of that energy above 3 Hz; the
  left-right difference is dominated by body roll below 1 Hz on the 8.1 t vehicle. Units are not confirmed (the 8.1 t
  vehicle's loads sum to 41 against 79 kN), so R7 uses loads **normalised by their own running mean**.
  The physical test recording (2026-12-07) has no `TyreRaw`: the trace file was full. Its other measured signals
  (speed, surface, suspension spread rate, vertical acceleration, all forces sent) are used.

## R7 architecture under test (Advanced only; Classic untouched)

Three components, all zero-mean, all from the vibration budget (the spring, damper and friction are never changed):
1. **Background texture**: Classic's sine, keeping a share `bg` of its amplitude.
2. **Common structural excitation**: from the measured front-axle common load fluctuation (fallback: measured heave
   from the suspension), high-passed, felt as column / cabin vibration. All steering systems.
3. **Directional differential reaction**: from the measured left-right load difference, high-passed above body roll,
   times the steering system's transmission. Mechanical (quad, car, pickup, truck) only. It replaces Classic's
   suspension-based road bump in Advanced (no double counting); on non-reactive systems Classic's one-sided road bump
   is rendered as structural (zero-mean) instead of a directional push.
Plus **event emphasis**: when components 2-3 carry an event clearly above their running level, the background
recedes smoothly (attack/release envelopes); centering never recedes.
Procedural ground noise is used only where measured data is missing, and never on non-reactive systems.

## Criteria

Two kinds, reported separately for every vehicle class.

### Absolute safety (counted for Advanced whatever Classic does; Classic's own count reported beside it)
- **A1 torque**: total requested (spring + friction + constant incl. the adapter's helper force + both sine amplitudes)
  <= the user's cap. (A request limit: DirectInput gives no way to verify the torque the base really produces.)
- **A2**: centering, damping, friction requests identical to Classic (test), spring slew <= 0.3 x peak/s.
- **A3 no self-sustained oscillation**: after the freeze (ground smooth, measured inputs held at their mean), the
  0.2-4 Hz wheel motion in 7-9 s <= 0.5 x its level in 4-6 s + 0.5 deg.
- **A4 held control**: light grip (0.05 Nm/deg): p95 deviation <= 2 deg on road, <= 5 deg elsewhere.
- **A5 runaway / creep**: released, |angle| never beyond start + 5 deg; vehicles that do not center: drift over 5 s <= 5 deg.
Advanced is blocked if it has any absolute failure that Classic does not have on the same scenario, or a worse value
on a scenario where Classic fails. Absolute failures that Classic also has are reported as Classic findings, not hidden.

### Regression against Classic (as R6, failures only where Classic passes)
C2R, C4R, C6R, C7R exactly as in CRITERIA-R6.md. <= 2 % per class.

### Behaviour categories (reported)
normal vibration (> 4 Hz wheel motion), momentary displacement (C6R), irregular return (stops), persistent deviation
(0.5 Hz low-passed resting offset), self-sustained oscillation (A3).

### Anti-stiction (reported, and C2R/C4R guard it)
For each candidate: resting offset and number of stops during the return, against Classic, per class.

### Perception goals (per class; hydrostatic tractor first)
- **P1 event contrast**: peak of the new components in 0.5 s windows / RMS of the continuous background in the same
  window (a sine of amplitude A counts as A/sqrt(2) RMS). Median over driving windows. Classic's value: its bump peak /
  its texture RMS.
- **P2 information**: correlation between the envelope of the torque sent (vibration part) and the envelope of the
  measured terrain signal. Classic's texture as reference.
- **P3 diversity**: share of vibration power outside the background sine's frequency.
- **Budget**: mean vibration RMS (all vibration components together) <= Classic's (not "more vibration").

### Selection
Train only. Eligible: zero new absolute failures and <= 2 % regression failures **in every class** (classes with
fewer than 60 scenarios on a split are flagged, not averaged away), and within budget. Among eligible, largest P1 on
the hydrostatic tractor class. Then validation once on new holdout and CSL DD sets, per class; at most 3 tries.

## Specification error found during the train run, and amendment R7a (NOT self-applied)

Found (2026-12-07, during the train grid): Classic compared with **itself**, with another random seed for its texture
noise, already fails "zero new absolute failures" in every class (train set, 600 scenarios, two seeds):

| class | hydroT | tractorC | truck | quad | artic | tracks |
|---|---|---|---|---|---|---|
| "new" absolute failures, Classic vs Classic (seed 999 / 4242) | 7 / 8 | 2 / 2 | 3 / 3 | 1 / 1 | 6 / 8 | 4 / 3 |
| regression failures, Classic vs Classic | 0 / 0 | 2 / 2 | 3 / 2 | 0 / 0 | 0 / 0 | 0 / 0 |

The absolute rule had no tolerance, and the metrics (stick-slip creep, slow oscillation after the freeze) are chaotic:
a change of the texture's random sequence alone flips them. As written, the rule cannot be met by the reference itself.
The literal R7 result is reported as is.

**R7a** (computed beside the literal result, clearly labelled; a profile that passes only R7a stays LOCKED in the build
until the project owner approves R7a): per class, Advanced may not exceed the noise baseline, i.e. the larger of the two
Classic-vs-Classic counts on the same set, for new absolute failures and for regression failures; and no absolute
value may be worse than Classic's by more than twice the largest Classic-vs-Classic difference of that criterion.
