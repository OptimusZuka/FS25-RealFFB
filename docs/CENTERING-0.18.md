# Centering 0.18 (candidate): native fixed-centre spring

Branch `experimental/centering`, on top of `experimental/input-router`. Not released. Validated only in simulation.

## What other games do (and what FS25 can use)

| Game | How the force is made | Source | Usable here? |
|---|---|---|---|
| BeamNG.drive | FFB is the torque measured on the simulated steering rack, with no speed-based post-processing; power steering is a strength factor (low / high speed); there is smoothing and a "side acceleration" option | BeamNG docs and developer posts | The idea of *low/high-speed strength* yes. There is no rack torque in FS25. |
| Euro/American Truck Simulator 2 | Physics-based since 1.4x; "Centering at High Speed / Low Speed" settings; guides say ETS2 does not use the wheel's spring/damper effects | SCS blog (linked in community threads), setup guides | Speed-dependent centering yes. The game drives a constant force at its physics rate; we cannot (60 Hz, see below). |
| Assetto Corsa / LFS / iRacing / rF2 | Aligning torque from the tyre model at the physics rate (hundreds of Hz to kHz), sent as constant force | public documentation of these games (not open source) | Tyre data from FS25 is prepared below; not enough yet to replace the model. |
| Fanatec SPR (base setting) | an artificial spring computed by the base, "regardless of what's happening in the sim" | Fanatec support pages | This is what a native spring is. We use it as the main spring, with the force set by the physics. |

The lesson that applies to FS25: the good feel comes from a force that is **smooth and progressive around the
centre, computed at a high rate**. We only update at about 60 Hz. The base computes spring and damper at about 1 kHz.
So the force with the most "feel" has to be the base's own spring, not something the app rebuilds every frame.

## What FS25 gives us

- Already used: speed, mass, steering kind (mechanical, hydrostatic, articulated, tracks, levers), the game's own
  return speed, surface, wheel contact, wheel steering angles, yaw rate, lateral velocity.
- **Prepared, not used for forces:** per-wheel tyre **lateral slip** and **contact force**, from `getWheelShapeSlip`
  and `getWheelShapeContactForce`. These are the calls the game's own VehicleDebug uses; in the FS22 source:
  `local longSlip, latSlip = getWheelShapeSlip(wheel.node, wheel.wheelShape)`, and the tyre load from
  `getWheelShapeContactForce`, corrected by the contact normal and the wheel mass.
  - They run on the server only (single player is the server).
  - The mod sends them as `ts=lat,load;...`; the app keeps them in the trace (`tyre` column).
  - Units and signs still have to be checked in game before an aligning-torque model can use them.

## The hard limit found: a native spring cannot be steep

DirectInput: `force = coef/10000 × (x − offset)`, with coef at most 10000, over an axis of ±10000 = full lock.

On a 1080° wheel with an 8 Nm base, the steepest possible native spring is **8 Nm / 540° = 0.0148 Nm/°**. On the
measured CSL DD, the static friction is about 0.15 Nm. A native spring alone therefore leaves the wheel stopped where
`0.0148 × θ < 0.15`, i.e. **about 10° off centre** at best. This is why the 0.17.1 spring used a moving offset: the
narrow `tanh` shape beat the friction, but it put 84% of the force within 10°, which is the "hard centre".

## The architecture chosen

For direct-drive and belt bases. Logitech (gear-driven) keeps its own path.

```
main spring   centre 0 (never moves), linear, reaches the requested force at 45 deg (or later: slope limit)
              force = what the physics asks (speed, mass, grip, Center slider, steering kind) - unchanged
helper        tq = -aux * tanh(deg / 3 deg), aux = 1.15 x measured friction (0.06..0.22 Nm), default 0.16 Nm,
              faded in with the centering request (none when parked / hydrostatic);
              a constant force from the ABSOLUTE position (fixed centre) - used ONLY if this base's force sign
              was measured (Measure my wheel); otherwise off (the wheel may stop a few degrees off, never pushed away)
damper        native, position independent, at least coef 1000 while centering (the physics damper on top)
```

What is not used (as asked): no governor, no GovKv, no turnFac, no floor push, no reverse brake, no spring offset
following the wheel, nothing based on the wheel's speed, no hands-on detection.

## Simulation (`tools/sim/centering2.py`)

- **Base model:** inertia; static and Coulomb friction; natural damping. The damper scale was measured on the CSL DD:
  b = 0.00513 Nm/(°/s) and c = 0.128 Nm from the constant-force runs, and the DI damper at coef 10000 = 0.0237
  Nm/(°/s) from the spring+damper run.
- **App loop:** 60 Hz ±15%, latency 12 ±4 ms. Effects evaluated by the base at 1 kHz between updates.
- **Bases:**
  - CSL DD (measured);
  - DD with low or high friction;
  - belt 3 Nm;
  - DD 12 Nm with a heavy rim.

  Everything except the measured CSL DD is a labelled estimate.
- **Scenarios:**
  - hands off from 90° and from 20°;
  - hands on: a driver correcting ±3° at 0.4 Hz plus noise;
  - requested force 0.3 / 0.6 / 1.0 Nm.
- **Score**, ordered by priority:
  1. progressivity: force at 10° vs 90°, near-centre slope, a helper larger than the friction counts as a notch;
  2. stability: stop-and-go, oscillation, overshoot;
  3. residual error;
  4. return time;
  5. roughness.

217 candidates (0.17.1, native-only and native+helper variants).

| | CSL DD 1.0 Nm, 90° hands off | CSL DD 0.3 Nm | force 2° / 10° / 30° / 90° (1 Nm) | score |
|---|---|---|---|---|
| 0.17.1 | 0.69 s to 3°, ends 0.2° | stops 3.8° off | 0.24 / **0.84** / 1.00 / 1.00 | 19.9 |
| native spring only (best) | stops 4.4° off | stops 6.1° off | 0.06 / 0.30 / 0.69 / 1.25 | 12.1 |
| **chosen: 45°, helper 0.16 Nm @3°, damper 1000** | 1.38 s to 3°, ends 2.0°, no overshoot | 3.2 s, ends 2.6° | 0.12 / **0.31** / 0.60 / 1.16 | ≈13 |

Top scores went to a 0.25 Nm helper at 2°. That is larger than the measured friction, so it would be felt as a small
notch. The helper was set to the friction level (1.15×) on purpose. Estimated high-friction bases still stop 4–9° off;
the helper scales with the measured friction where it was measured.

## Tests (CI, Windows)

`ReturnGovernorTest` was rewritten for 0.18. On the simulated wheel it checks:

- return at 10, 30 and 50 km/h;
- overshoot < 3°;
- the measured CSL DD ends within 3°;
- an unmeasured base gets no constant force;
- the result does not depend on the wheel's speed;
- the offset is always 0;
- 10° is under 40% of the 60° force;
- the helper is ≤ 0.22 Nm, is 0 when parked, and pushes toward the centre.

`CenteringMonitorTest` checks clean, stop-and-go and unfinished returns.

**No test proves the feel; that needs the wheel.**

## Diagnostics for the physical test

- **The `[centering]` line** in the app log every 60 s while driving, from `CenteringMonitor`: returns and median
  time, stop-and-go, unfinished returns and residual, max overshoot, oscillations.
- **The trace** (`trace.on`) has new columns: `springNm` (requested, not measured), `auxNm`, `damperNm`, `massT`,
  `tyre`.
- **`tools/sim/analyze_trace.py RealFFB_trace.csv`** replays the trace offline: returns, stops, residual, requested
  force by speed band.

## Physical test checklist (short)

1. Run **Measure my wheel** once (Hardware page). It enables the helper; without it the helper stays off.
2. Create `trace.on` in the app's data folder.
3. **Truck at 40–80 km/h, straight:** small corrections. Is the centre still hard or notchy?
4. **Car or pickup:** let go after a turn at 30–50 km/h, 3 times.
5. **Mechanical tractor** at 10–20 km/h, and a **hydrostatic tractor** (must not centre).
6. Send `RealFFB_log.txt` (the `[centering]` lines) and `RealFFB_trace.csv`.

## Rollback

Install 0.17.1, or the `experimental/input-router` build. Nothing in the settings changes.
