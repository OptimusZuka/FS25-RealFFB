"""Fit a CSL DD model (inertia J, Coulomb friction c, viscous b, DirectInput damper scale d) to the REAL bench
measurements of 01/12/2026 (Measure my wheel with release trials), then compare FS25's own force-feedback formula
(Drivable.lua) with the 0.18 centering on that model. Units: deg, s, Nm. 1 axis unit = 540 deg."""
import itertools, math
PEAK = 8.0
MEAS = {  # name: (kind, torque, start_deg, from, to, measured)
 "A1": ("const", .4, 100, 80, 25, 1.07), "A2": ("const", .8, 100, 80, 25, .42),
 "B": ("spring", .6, 100, 80, 25, .60), "C": ("springdamp", .6, 100, 80, 25, 1.60),
 "R1": ("release", 1.0, 296, None, 5, 2.64), "R2": ("release3000", 1.0, 296, None, 5, 4.33)}

def spring_t(x, coef, sat_nm, off_deg=0.0):
    f = coef / 10000.0 * (off_deg - x) / 540.0 * PEAK
    return max(-sat_nm, min(sat_nm, f))

def run(torque_fn, x0, J, c, b, d, T=6.0, dt=1e-3, app_hz=60.0):
    x, v, t, held = x0, 0.0, 0.0, None; out = []; nxt = 0.0; cmd = None
    while t < T:
        if t >= nxt: cmd = torque_fn(x, t); nxt += 1 / app_hz      # app recomputes at 60 Hz
        tq = cmd(x, v) if callable(cmd) else cmd
        if v == 0 and abs(tq) <= c * 1.15: a = 0.0                 # static friction
        else: a = (tq - math.copysign(c, v if v != 0 else tq) - b * v) / J
        nv = v + a * dt
        if v != 0 and nv * v < 0: nv = 0.0
        v = nv; x += v * dt; t += dt; out.append((t, x, v))
    return out

def trial(kind, tq, x0, J, c, b, d):
    if kind == "const": fn = lambda x, t: (lambda X, V: -tq * (1 if X > 0 else -1) if abs(X) > 10.8 else 0.0)
    elif kind == "spring": fn = lambda x, t: (lambda X, V: spring_t(X, 10000, tq))
    elif kind == "springdamp": fn = lambda x, t: (lambda X, V: spring_t(X, 10000, tq) - max(-tq, min(tq, d * 0.35 * V)))
    else:
        dc = 3000 if kind == "release3000" else 1000
        coef = min(10000, tq / PEAK * 10000 * 10000 / (45 * 10000 / 540))
        fn = lambda x, t: (lambda X, V: spring_t(X, coef, tq) - max(-tq, min(tq, d * dc / 10000 * V)) - 0.16 * math.tanh(X / 3))
    return run(fn, x0, J, c, b, d)

def metric(out, frm, to, kind):
    if kind.startswith("release"):
        for t, x, v in out:
            if abs(x) < to: return t
        return 99
    t0 = next((t for t, x, v in out if abs(x) <= frm), None); t1 = next((t for t, x, v in out if abs(x) <= to), None)
    return (t1 - t0) if t0 is not None and t1 is not None else 99

best = None
for J, c, b, d in itertools.product([.002, .004, .007, .01, .015], [.03, .06, .1, .14], [0, .001, .002, .003, .005], [.005, .01, .02, .04]):
    err = 0
    for k, (kind, tq, x0, frm, to, m) in MEAS.items():
        err += (math.log(metric(trial(kind, tq, x0, J, c, b, d), frm, to, kind) / m)) ** 2
    if best is None or err < best[0]: best = (err, J, c, b, d)
print("fit: err %.3f  J %.2f kg m2-equiv  c %.2f Nm  b %.3f Nm/(deg/s)  DI damper %.2f Nm/(deg/s) per 10000" % best)
_, J, c, b, d = best
for k, (kind, tq, x0, frm, to, m) in MEAS.items():
    print("  %-3s measured %.2f s  model %.2f s" % (k, m, metric(trial(kind, tq, x0, J, c, b, d), frm, to, kind)))

def fs25(steer, kmh, intensity=1.0):          # Drivable.lua, FS25 1.x
    af = abs(steer); sf = max(min((kmh - 2) / 15, 1), 0)
    tgt = steer - (0.2 * sf) * (1 if steer > 0 else -1 if steer < 0 else 0)
    return max(abs(tgt) * 0.4, 0.25) * sf * af * 2 * intensity, tgt

def release(ctrl, x0):
    out = run(lambda x, t: ctrl(x), x0, J, c, b, d, T=8)
    t5 = next((t for t, x, v in out if abs(x) < 5), None)
    return t5, abs(out[-1][1]), max([-x * (1 if x0 > 0 else -1) for t, x, v in out] + [0])

def fs25_ctrl(gain):                            # reproduced as a DirectInput spring: offset = targetState, sat = force
    def f(x):
        F, tgt = fs25(x / 540.0, 40)
        sat = min(3.0, F * PEAK * gain)
        return lambda X, V: spring_t(X, 10000, sat, tgt * 540.0)
    return f

def v18_ctrl(nm):
    coef = min(10000, nm / PEAK * 10000 * 10000 / (45 * 10000 / 540))
    return lambda x: (lambda X, V: spring_t(X, coef, nm) - max(-nm, min(nm, d * 0.1 * V)) - 0.16 * math.tanh(X / 3))

print("\nrelease at 40 km/h on the fitted CSL DD (time to 5 deg / where it stops / overshoot):")
for x0 in (296, 90, 30):
    print("  from %3d deg  0.18 (1 Nm): %s" % (x0, release(v18_ctrl(1.0), x0)))
    for g in (0.5, 0.9, 1.0):
        print("              FS25 formula, gain %.1f: %s" % (g, release(fs25_ctrl(g), x0)))
print("\nforce in Nm vs wheel angle (40 km/h): angle  0.18  FS25(gain 0.9)")
for a in (2, 10, 30, 54, 90, 180, 296, 450):
    F, tgt = fs25(a / 540, 40)
    coef = min(10000, 1 / PEAK * 10000 * 10000 / (45 * 10000 / 540))
    print("  %3d  %.2f  %.2f" % (a, abs(spring_t(a, coef, 1.0)) + .16 * math.tanh(a / 3), min(3, F * PEAK * .9)))

def hybrid_ctrl(nm, gain):                       # 0.18 fixed-centre spring, saturation raised to FS25's own force
    def f(x):
        F, _ = fs25(x / 540.0, 40)
        sat = min(3.0, max(nm, F * PEAK * gain))
        coef = min(10000, sat / PEAK * 10000 * 10000 / (45 * 10000 / 540))
        return lambda X, V: spring_t(X, coef, sat) - max(-sat, min(sat, d * 0.1 * V)) - 0.16 * math.tanh(X / 3)
    return f
print("\nhybrid (0.18 spring, saturation = max(0.18 request, FS25 force)), 1 Nm request:")
for x0 in (450, 296, 180, 90, 30):
    print("  from %3d: 0.18 %s | hybrid g1.0 %s" % (x0, tuple(round(v, 2) if v else v for v in release(v18_ctrl(1.0), x0)), tuple(round(v, 2) if v else v for v in release(hybrid_ctrl(1.0, 1.0), x0))))
