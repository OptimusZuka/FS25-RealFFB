# Advanced FFB 0.20 - round 9 criteria (final round, pre-registered 2026-12-08 before any R9 run)

Why: the physical test of Advanced Structural (2026-12-08, John Deere 3650, Realistic centering on) felt "not that
different". The recording shows the R8 profile cut the total vibration on field to ~30 % of Classic (background sine
0.68 -> 0.12 Nm), and that the R7 perception metric (event peak / background RMS) rewarded lowering the background.
The recording also shows the simulator's surface assumption was wrong: measured tyre-load fluctuation on road is
50-80 % of field (the simulator assumed 35 %).

Unchanged: absolute safety A1-A5 and regression C2R/C4R/C6R/C7R, judged with **R7a** (noise-calibrated, approved by the
owner on 2026-12-08), per vehicle class. Structural applies only to vehicles that do not center (R8); vehicles that
center stay exactly Classic.

Changed inputs: measured tyre loads of the John Deere 3650 recording (2026-12-08, per surface) drive field / road /
hard scenarios of their own surface; the older trace library is used for the other surfaces. No invented surface gains.

New perception requirements (all required, class "hydrostatic tractor, centering off", field, CSL DD and all bases):
- **V1 budget**: total vibration RMS 0.8-1.0 x Classic on field and on road (no quieter, no louder).
- **V2 events, absolute**: median over 0.5 s windows of the peak of the new components >= 1.5 x the median peak of
  Classic's own bump channel on field (events stronger in Nm, not only relative to a quieter background).
- **V3 terrain discrimination**: field / road ratio of total vibration RMS >= 0.8 x Classic's ratio.
Selection: among candidates meeting safety (R7a), regression (R7a) and V1-V3 on train, the largest V2. Validation once
on new holdout and CSL DD sets. If none passes, Advanced Structural keeps the R8 parameters (or is closed, as the owner
decides) and the round ends.
