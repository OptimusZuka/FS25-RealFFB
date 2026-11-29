# Centering research (Nov 2026): self-aligning torque vs the 0.17 spring

Status: research. The physical model below is NOT in the app. It lives in `tools/sim/ab.py` (simulation only).

## Outcome (0.17.1)
The stutter ("comes back, stops, comes back") was not the base and not the physics model. It was the app reacting to the **wheel speed**, with five mechanisms, one after the other:
- the 0.16 governor cutting the spring to zero, 19-27% of the time while returning;
- after the cut was removed, the damper pulsing (26% of the time, ~2 times per second);
- a spring boost of up to 1.8x when the wheel came back slowly;
- a push when it stopped;
- a constant damper (tried and dropped: it cut the return speed to a third).

Proof that the base itself was fine came from the automatic wheel measurement (`Devices/WheelProbe.cs`): on the CSL DD, hands off and with factory driver settings, there were 0 stalls with a plain spring and with a constant force.

| Trial | Return speed (80 to 25 deg) |
|---|---|
| constant force 0.4 Nm | 53 deg/s |
| constant force 0.8 Nm | 131 deg/s |
| base spring 0.6 Nm | 94 deg/s |
| spring + constant damper | 35 deg/s |

A fit of these numbers gives a base friction of ~0.1 Nm and damping of ~2.75 Nm per axis/s.

0.17.1 uses **static centering**: the force depends only on the position. It is the plain spring scaled by the vehicle physics as before, shaped over ~8 deg near the centre, plus a damping over the last ~30 deg that also depends only on the position. Driven on the CSL DD (15 t truck, tractor), it was reported as natural, following the vehicle.

The measurement also found that on the CSL DD a positive constant force pushes **against** the axis. That is why the experimental torque mode "turned the wheel by itself"; it now uses the measured direction.

The sections below are the earlier investigation, kept for reference.

## 1. Evidence (FH16, 15 t, ~540 deg, CSL DD, trace of 2026-11-29)

| Measured | Value |
|---|---|
| Return after releasing the wheel | 322 deg in 11 s (~29 deg/s), 20-47 km/h |
| Centering torque actually applied (spring sat / offset) | median ~0.37 Nm, peak 0.76 Nm |
| Truck profile (`perfis/Riedler Fahrzeugbau FH16 600.ini`) | **Center=0.2** (global 0.45) |
| Expected spring saturation with that profile | 3 x 0.2 x 0.65 x sqrt(sqrt(15/8)) = 0.46 Nm, matching the trace |
| Fitted resistance of the base while returning | ~0.31 Nm + 0.0016 Nm per deg/s (weak fit, r = 0.34) |
| False adaptive-damper pulses | 2 (dampK ~2750 for ~0.2 s while the wheel was slower than the target) |
| Game steering vs wheel | matches within ~0.01 |

Conclusion of the audit:
- **"Travando" is stick-slip.** The centering torque (~0.37 Nm) is barely above the steering resistance (~0.3 Nm). The wheel moves, stops and moves again.
- The main reason the torque is that low is the per-truck profile `Center=0.2`.
- The 0.17 floor never engaged: it only acts below 3 deg/s, and the wheel crawled at ~30 deg/s.
- The false damper pulses came from one velocity reading after a gap without position change. That reading went straight into `extraDamp`. **Fixed in 0.17.1** with confirmation, hysteresis and rise/fall limits; see `FalseDampTest`.

## 2. What SCS documents (ETS2/ATS)

Documented:
- **FFB FAQ, Oct 2021:**
  - the new FFB runs at 120 Hz, independent of the main loop;
  - centering and tyre friction are computed from forces on the first steering axle and simulate a hydraulic steering gear;
  - the output is one constant-force effect;
  - there are sliders for centering at low speed (full at 0 km/h), centering at high speed (full at 90 km/h) and internal friction.
- **1.44 open beta:** revisited power-steering curves and self-centering pressure gain; internal friction now depends on steering speed.

Not documented: equations, trail values, assist curves and damping. Everything below about SCS internals is deduction.

## 3. Telemetry FS25 gives us

| Status | Data |
|---|---|
| Available | speed, local velocity (Vx lateral, Vz forward), local angular velocity (Wy = yaw rate), mass, per-wheel position (x, z), per-wheel steer angle, most-turned wheel angle, contact, suspension compression, surface, engine state, `autoRotateBackSpeed` |
| Not available (or not confirmed) | tyre lateral force, per-wheel vertical load, centre of mass, steering ratio, real assist curve |

`getWheelShapeContactForce` and similar engine calls are unconfirmed and would need a Lua probe.

## 4. Candidate model (simulated, not shipped)

- Front axle share comes from the wheel layout, assuming the centre of mass at the wheel centroid. This is an approximation, not a measurement. FH16: 0.33.
- Lateral acceleration:
  - kinematic: `ayK = v^2 tan(delta) / L`;
  - measured: `ayM = v |yaw|` (50 ms filter);
  - used: `ay = min(ayK, ayM, mu g)`.
- Pneumatic trail falls with friction use: `trail = t_mech + t_pneu (1 - ay / (mu g))`.
- Driver torque:
  - `tau = ay * trail + g * k_jack * sin(delta) * rolling(v)`;
  - `T = Ncap * tanh(tau / tau_ref * sqrt(front_t / 6 t))`, with `Ncap = MaxNm * Center / tanh(1)`.
- Hydraulic damping: `c = 2 * zeta * sqrt(k_secant * J_ref)`.

Calibration constants (estimates, not measured): t_mech 0.03 m, t_pneu 0.05 m, k_jack 0.04 m, tau_ref 0.183, J_ref 0.35, zeta 0.7.

## 5. A/B result (simulation, `ab.py`)

Bases simulated:
- the one measured above (0.9 Nm per axis/s plus 0.3 Nm friction);
- high NDP with no friction;
- almost no resistance.

| Case | 0.17 | Candidate |
|---|---|---|
| Measured base, Center 0.2 | stick-slip, 4 stops, 7.7 s at 30 km/h (matches the real complaint) | stops for good 30-95 deg from the centre |
| Measured base, Center 0.45 | 4.7 s, 1 stop | still a 9-40 deg dead band |
| Low-resistance base | ~1.5 deg overshoot | 30 deg overshoot at 30 km/h |

So the candidate fails the acceptance criteria in simulation, and it was not put in the app.

Why: any centering torque that falls to zero towards the centre stops wherever it equals the base's dry friction. With an unknown base (NDP/NFR differ per user, per brand), a pure physical torque cannot both return fully on a frictional base and avoid overshoot on a frictionless one. Doing both would need:
- device friction and damping compensation, which the brief ruled out; or
- calibration with real data.

## 6. Needs real-world validation

- The trace now logs `yawRate;latVel;wheelAngle`, so the model can be fitted to real FS25 vehicle dynamics instead of the simulated yaw lag.
- The 0.3 Nm resistance estimate must be checked with NFR/NDP known (FanaLab, read only).
- Test the FH16 with its profile at Center 0.45, the global value, before any model change.
