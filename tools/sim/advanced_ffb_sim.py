"""FS25 RealFFB - Advanced FFB 0.20 simulator, round 6 (rebuild).

Batched numpy simulation of: steering wheel base (1 kHz plant: inertia, Coulomb friction with stiction, viscous
friction, backlash for gear/belt bases), the base's DirectInput condition effects, the app (200 Hz, latency, the 0.19
Classic engine + mixer + condition mapping), FS25 telemetry (20-60 Hz) and a vehicle model with body roll, so the
loop wheel -> game steering -> lateral acceleration -> roll -> suspension spread -> bump torque -> wheel is closed.

Criteria: docs/dev/CRITERIA-R6.md (pre-registered). Nothing here may change them.
Usage:  python tools/sim/advanced_ffb_sim.py --round6 [--quick]
"""
import argparse, json, math, os, sys, time
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "..", "docs", "assets", "data")

# ------------------------------------------------------------------ terrain noise (bit-exact with C# TerrainNoise)
M32 = 0xFFFFFFFF


def hash01(i, seed):
    """i: int64 array, seed: int (or array). Returns value in [-1, 1). Same integer math as C# (uint wraparound)."""
    h = (np.asarray(i, dtype=np.int64).astype(np.uint64) * np.uint64(374761393)
         + np.uint64(seed & M32) * np.uint64(668265263)) & np.uint64(M32)
    h = ((h ^ (h >> np.uint64(13))) * np.uint64(1274126177)) & np.uint64(M32)
    h = h ^ (h >> np.uint64(16))
    return h.astype(np.float64) / 4294967296.0 * 2.0 - 1.0


OCT_LAMBDA = (0.12, 0.25, 0.5, 1.0, 2.0, 4.0)   # m; the 4 m octave only when MaxLambda allows it
NORM = 2.0                                          # measured RMS of the 5-octave sum (round 2)


def fade(fhz, lo, hi):
    x = np.clip((hi - fhz) / (hi - lo), 0.0, 1.0)
    return x * x * (3 - 2 * x)


def slope(s, v, seed, lo, hi, max_lam):
    """Ground slope under one tyre (dimensionless, ~unit RMS) at distance s (m), speed v (m/s).
    Equal slope per octave (ISO 8608, waviness 2). Octaves whose time frequency v/lambda is above lo..hi fade out."""
    s = np.asarray(s, dtype=np.float64)
    tot = np.zeros_like(s)
    for k, lam in enumerate(OCT_LAMBDA):
        if lam > max_lam + 1e-9:
            continue
        x = s / lam
        i = np.floor(x)
        f = x - i
        ii = i.astype(np.int64)
        sd = seed * 31 + k
        a = hash01(ii, sd)
        b = hash01(ii + 1, sd)
        d = (b - a) * 6.0 * f * (1.0 - f)
        tot += d * fade(np.abs(v) / lam, lo, hi)
    return tot / NORM


# ------------------------------------------------------------------ bases
BASES = {
    # name: J (kg m^2), coulomb (Nm), stiction (Nm), viscous (Nm per deg/s), peak (Nm), half range (deg), gear, backlash (deg)
    "csldd8":  dict(J=0.002, c=0.14, st=0.16, b=0.005, peak=8.0, half=540.0, gear=False, gap=0.0, src="bench fit (Dec 2026)"),
    "csldd5":  dict(J=0.002, c=0.14, st=0.16, b=0.005, peak=5.0, half=540.0, gear=False, gap=0.0, src="estimate"),
    "hidd":    dict(J=0.003, c=0.04, st=0.05, b=0.002, peak=15.0, half=540.0, gear=False, gap=0.0, src="estimate"),
    "r5":      dict(J=0.0015, c=0.10, st=0.12, b=0.004, peak=5.5, half=540.0, gear=False, gap=0.0, src="estimate"),
    "g29":     dict(J=0.003, c=0.30, st=0.38, b=0.010, peak=2.2, half=450.0, gear=True, gap=1.0, src="estimate"),
    "t300":    dict(J=0.0025, c=0.18, st=0.22, b=0.006, peak=3.9, half=540.0, gear=True, gap=0.3, src="estimate"),
}
SURF = ["road", "hard", "field", "soft", "snow"]
GRIP = {"road": 1.0, "hard": 0.9, "field": 0.75, "soft": 0.7, "snow": 0.55}
ROUGH_CLASSIC = {"road": 0.12, "hard": 0.35, "field": 0.6, "soft": 0.45, "snow": 0.2}
ROUGH_ADV = {"road": 0.08, "hard": 0.35, "field": 0.6, "soft": 0.45, "snow": 0.2}
GAME_H = {"road": 0.003, "hard": 0.010, "field": 0.025, "soft": 0.020, "snow": 0.008}   # game terrain height RMS (m)
# steering systems: transmission of kingpin torque to the steering wheel, bandwidth (Hz), centers?
KINDS = {
    "quad":     dict(trans=1.0, lp=25.0, center=1.0),   # mechanical, no assist
    "car":      dict(trans=0.6, lp=10.0, center=1.0),   # mechanical + hydraulic assist (car, pickup, truck)
    "tractorC": dict(trans=0.5, lp=8.0, center=1.0),    # tractor with centering on (assisted link assumed)
    "hydro":    dict(trans=0.0, lp=8.0, center=0.0),    # hydrostatic, realistic centering on: no link
}

# ------------------------------------------------------------------ advanced parameters
ADV_DEFAULT = dict(gain=0.10, cap=0.12, speed_half=3.0, hp=1.5, lo=20.0, hi=35.0, max_lam=1.0,
                   enh=False, am=0.25, amp_min=0.6, amp_max=1.4, env_tau=0.04, env_mean_tau=2.0,
                   fm=0.3, fm_hold=0.05, ratio_tau=0.15)


class Scen:
    pass


def make_scenarios(n, seed, bases=None, kinds=None):
    rng = np.random.default_rng(seed)
    S = Scen()
    names = list(BASES) if bases is None else bases
    S.base = rng.choice(names, n)
    S.kind = rng.choice(list(KINDS) if kinds is None else kinds, n, p=None)
    S.surf = rng.choice(SURF, n, p=[0.25, 0.15, 0.30, 0.15, 0.15])
    S.kmh = rng.uniform(3, 40, n)
    S.mass = np.exp(rng.uniform(np.log(1.5), np.log(25), n))
    S.held = rng.random(n) < 0.35
    S.th0 = np.where(S.held, 0.0, rng.choice([-1, 1], n) * rng.uniform(30, 200, n))
    S.newc = rng.random(n) < 0.4
    S.delay = rng.integers(4, 21, n)                 # ms: position read -> force at the base
    S.trate = rng.uniform(20, 60, n)                 # telemetry Hz
    S.maxnm = np.array([min(BASES[b]["peak"], x) for b, x in zip(S.base, rng.uniform(2.0, 5.0, n))])
    S.seedL = rng.integers(1, 2**31 - 1, n)
    S.seedR = rng.integers(1, 2**31 - 1, n)
    S.gseed = rng.integers(1, 2**31 - 1, n)
    S.roll_k = rng.uniform(0.004, 0.014, n)          # rad per m/s^2
    S.n = n
    return S


def subset(S, idx):
    T = Scen()
    for k, v in S.__dict__.items():
        T.__dict__[k] = v[idx] if isinstance(v, np.ndarray) else v
    T.n = len(idx)
    return T


# ------------------------------------------------------------------ simulation
DT = 0.001
APP_EVERY = 5
T_END = 9.0
T_REL = 1.0
T_FREEZE = 6.0


def clamp(x, lo, hi):
    return np.minimum(np.maximum(x, lo), hi)


def adv_state(n):
    return dict(hpPrev=np.zeros(n), hpOut=np.zeros(n), lpOut=np.zeros(n), env=np.zeros(n), envMean=np.full(n, np.nan),
                ampMean=np.full(n, np.nan), rs=np.zeros(n), rl=np.zeros(n), fmT=np.zeros(n), enhF=np.ones(n))


def adv_step(A, P, v, dt, sL, sR, rL, rR, trans, lp, maxnm, gear, sS):
    """One app step of Advanced. Mirrors C# AdvancedDetail.StepFromSlopes exactly (parity test). Arrays in, arrays out.
    Returns (terrain torque Nm, texture amplitude factor, texture frequency factor)."""
    spf = v / (v + P["speed_half"])
    raw = P["gain"] * maxnm * spf * (rL * sL - rR * sR) * trans
    a_hp = 1.0 / (1.0 + 2 * math.pi * P["hp"] * dt)
    A["hpOut"] = a_hp * (A["hpOut"] + raw - A["hpPrev"]); A["hpPrev"] = raw
    a_lp = dt / (dt + 1.0 / (2 * math.pi * np.maximum(1.0, lp)))
    A["lpOut"] = A["lpOut"] + (A["hpOut"] - A["lpOut"]) * a_lp
    c_ = P["cap"] * maxnm
    terr = clamp(A["lpOut"], -c_, c_)
    terr = np.where(gear, terr * 0.4, terr)
    amp = np.ones_like(terr); fq = np.ones_like(terr)
    if P["enh"]:
        ra = 0.5 * (rL + rR)
        e_in = 0.5 * (sL * sL + sR * sR) * ra / 0.6
        A["env"] = A["env"] + (e_in - A["env"]) * min(1.0, dt / P["env_tau"])
        em = A["envMean"]
        A["envMean"] = np.where(np.isnan(em), A["env"], em + (A["env"] - em) * min(1.0, dt / P["env_mean_tau"]))
        a0 = clamp(1 + P["am"] * 2 * (A["env"] - A["envMean"]) / np.maximum(A["envMean"], 0.05), P["amp_min"], P["amp_max"])
        am_ = A["ampMean"]
        A["ampMean"] = np.where(np.isnan(am_), a0, am_ + (a0 - am_) * min(1.0, dt / P["env_mean_tau"]))
        a1 = clamp(a0 / np.maximum(A["ampMean"], 0.3), P["amp_min"], P["amp_max"])
        A["rs"] = A["rs"] + (sS * sS - A["rs"]) * min(1.0, dt / P["ratio_tau"])
        A["rl"] = A["rl"] + (0.5 * (sL * sL + sR * sR) - A["rl"]) * min(1.0, dt / P["ratio_tau"])
        ratio = clamp(A["rs"] / np.maximum(A["rs"] + A["rl"], 1e-6), 0, 1)
        A["fmT"] = A["fmT"] - dt
        upd = A["fmT"] <= 0
        A["enhF"] = np.where(upd, 1 + P["fm"] * (2 * ratio - 1), A["enhF"])
        A["fmT"] = np.where(upd, P["fm_hold"], A["fmT"])
        amp = np.where(ra <= 0, 1.0, a1)
        fq = np.where(ra <= 0, 1.0, A["enhF"])
    return terr, amp, fq


def simulate(S, mode="classic", P=None, settings=None, seed=1234, record=False):
    """mode: classic | adv. Returns dict of per-scenario metrics inputs (angle trace at 200 Hz etc.)."""
    P = dict(ADV_DEFAULT, **(P or {}))
    n = S.n
    rng = np.random.default_rng(seed)           # same sequence for classic and adv (adv draws nothing extra)
    B = {k: np.array([BASES[b][k] for b in S.base]) for k in ("J", "c", "st", "b", "peak", "half", "gap")}
    gear = np.array([BASES[b]["gear"] for b in S.base])
    Jd = B["J"] * math.pi / 180.0
    kind = {k: np.array([KINDS[x][k] for x in S.kind]) for k in ("trans", "lp", "center")}
    surf = S.surf
    st = dict(Center=0.45, Damping=0.08, Friction=0.10, Bumps=0.60, Texture=0.60, Engine=0.50, Ref=30.0)
    if settings:
        st.update(settings)
    maxnm = S.maxnm
    cap = np.minimum(maxnm, B["peak"])
    v = S.kmh / 3.6
    vRef = max(1.0, st["Ref"] / 3.6)
    vn = clamp(v / vRef, 0, 1)
    massF = clamp(np.sqrt(S.mass / 8.0), 0.6, 1.5)
    grip = np.array([GRIP[s] for s in surf])
    centerF = kind["center"]
    noC = 1 - centerF

    # ---- Classic steering request (constant per scenario: speed is constant)
    speedF = np.where(gear, clamp((v - 0.4) / vRef, 0, 1) ** 0.7, clamp((v - 0.4) / vRef, 0, 1) ** 0.5)
    stiffF = np.sqrt(clamp((v - 0.4) / (0.3 * vRef), 0, 1))
    springNm = maxnm * st["Center"] * np.where(gear, 0.6, 0.65) * speedF * np.sqrt(massF) * grip * centerF
    springK = np.where(gear, (0.15 + 0.45 * vn) * speedF, clamp((0.5 + 0.4 * vn) * stiffF, 0, 1)) * centerF
    hx = np.where(gear, clamp((v - 0.3) / 2.7, 0, 1), clamp((v - 0.3) / 0.9, 0, 1))
    hyd = np.maximum(1 - hx * hx * (3 - 2 * hx), noC)
    damperNm = maxnm * st["Damping"] * (0.3 + 0.7 * vn) + maxnm * st["Friction"] * np.where(gear, 1.15, 0.6) * hyd * massF
    damperK = clamp(st["Damping"] * (0.3 + 0.5 * vn) + st["Friction"] * np.where(gear, 2.8, 0.8) * hyd, 0, 1)
    fricNm = maxnm * st["Friction"] * (np.where(gear, 0.12, 0.15) * (1 - vn) + np.where(gear, 0.2, 0.3) * hyd) * massF
    sx = clamp((v - 0.1) / 0.3, 0, 1)
    fricDD = maxnm * st["Friction"] * 0.45 * np.maximum(1 - sx * sx * (3 - 2 * sx), noC) * massF
    hydPart = maxnm * st["Friction"] * 0.6 * hyd * massF
    damperNm = np.where(gear, damperNm, (damperNm - hydPart) * 0.3 + hydPart)
    damperK = np.where(gear, damperK * (1 - 0.4 * vn * (1 - noC)), damperK * (0.3 + 0.7 * hyd))
    fricNm = np.where(gear, fricNm, fricDD)

    # ---- mixer steady part (hold)
    sp = springNm.copy(); fr = fricNm.copy()
    tot = sp + fr
    k = np.where(tot > maxnm, maxnm / np.maximum(tot, 1e-9), 1.0)
    sp *= k; fr *= k
    sp = np.minimum(sp, cap)
    hold = sp + fr
    kh = np.where(hold > 0.85 * cap, 0.85 * cap / np.maximum(hold, 1e-9), 1.0)
    sp *= kh; fr *= kh
    hold = sp + fr
    damperNm = np.minimum(np.minimum(damperNm, maxnm), cap)
    fr = np.minimum(fr, cap)

    # ---- game terrain (coarse, for Classic's suspension-based bumps): sum of sinusoids per side
    grng = np.random.default_rng(int(S.gseed[0]) if n else 1)
    nh = 6
    lam = np.exp(grng.uniform(np.log(0.6), np.log(8.0), (n, nh)))
    ph_c = grng.uniform(0, 2 * np.pi, (n, nh)); ph_l = grng.uniform(0, 2 * np.pi, (n, nh)); ph_r = grng.uniform(0, 2 * np.pi, (n, nh))
    amp_h = np.array([GAME_H[s] for s in surf])[:, None] * np.sqrt(lam / 4.0) / math.sqrt(nh / 2)

    # ---- state
    th = S.th0.astype(np.float64).copy()
    om = np.zeros(n)
    hand_on = np.ones(n, bool)
    # app hold registers (what the base currently applies)
    reg = dict(off=np.zeros(n), want=np.zeros(n), xapp=th.copy(), dcoef=np.zeros(n), dsat=np.zeros(n),
               const=np.zeros(n), sine=np.zeros(n), shz=np.full(n, 10.0), eng=np.zeros(n), ehz=np.full(n, 40.0),
               aux=np.zeros(n), spc=np.zeros(n), sat=sp.copy())   # steady state: the force ramp-in is not simulated
    pending = []      # (apply_at_step, dict) for latency
    sph = np.zeros(n); eph = np.zeros(n)
    lastSign = np.zeros(n); blT = np.zeros(n)
    # classic dynamic state
    kickSlow = np.zeros(n); bump = np.zeros(n); bumpOut = np.zeros(n); impactEnv = np.zeros(n)
    vertE = np.zeros(n); texNoise = np.zeros(n); texTgt = np.zeros(n); texT = np.zeros(n); texJit = np.zeros(n)
    joltPh = np.zeros(n)
    # telemetry state
    nextTel = np.zeros(n); tel_prev_t = np.full(n, np.nan); prevSusp0 = np.zeros(n); prevSusp1 = np.zeros(n)
    prevHeave = np.full(n, np.nan); prevHR = np.zeros(n); prevVy = np.full(n, np.nan); spread_rate = np.zeros(n)
    newTel = np.zeros(n, bool)
    # vehicle
    roll = np.zeros(n); rollV = np.zeros(n); dgame = np.zeros(n)
    suspL_f = np.zeros(n); suspR_f = np.zeros(n); heave_f = np.zeros(n); heaveV = np.zeros(n)
    # advanced state
    AS = adv_state(n)
    terr_rec = []; tex_rec = []; kick_rec = []; ang = []; tot_rec = []; amp_rec = []
    max_hold_ratio = np.zeros(n); max_tot_ratio = np.zeros(n)
    maxSlew = np.zeros(n); prevSat = sp.copy()
    steps = int(T_END / DT)
    dmax = int(S.delay.max()) + 1
    rng_tex = rng
    cdk = 21.4 / 540.0 * (B["peak"] / 8.0)   # Nm per deg/s at coef 10000
    vib_gain = np.where(gear, 0.4, 1.0)

    for step in range(steps):
        t = step * DT
        dist = v * t
        if step == int(T_REL / DT):
            hand_on[:] = False
            hand_on[S.held] = True
        # ------------------------------------------------ vehicle + game (1 kHz)
        dgame += (th / B["half"] * math.radians(35.0) - dgame) * (DT / 0.1)
        ay = v * v * dgame / 3.0
        racc = (2 * math.pi * 1.5) ** 2 * (S.roll_k * ay - roll) - 2 * 0.35 * (2 * math.pi * 1.5) * rollV
        rollV += racc * DT; roll += rollV * DT
        # terrain heights under each front tyre
        ph = 2 * np.pi * dist[:, None] / lam
        hc = (amp_h * np.sin(ph + ph_c)).sum(1)
        hl = hc + (amp_h * 0.7 * np.sin(ph + ph_l)).sum(1)
        hr = hc + (amp_h * 0.7 * np.sin(ph + ph_r)).sum(1)
        a8 = DT / (1 / (2 * math.pi * 8.0) + DT)
        suspL_f += (hl + 0.9 * roll - suspL_f) * a8
        suspR_f += (hr - 0.9 * roll - suspR_f) * a8
        newh = (suspL_f + suspR_f) * 0.5
        heaveV = (newh - heave_f) / DT; heave_f = newh
        # telemetry sampling
        due = t >= nextTel
        if due.any():
            fdt = np.where(np.isnan(tel_prev_t), 0.0, t - np.nan_to_num(tel_prev_t))
            ok = due & (fdt > 0.002)
            spread_rate = np.where(ok, ((suspL_f - prevSusp0) - (suspR_f - prevSusp1)) / np.maximum(fdt, 1e-6), spread_rate)
            vy = heaveV
            vacc = np.where(ok & ~np.isnan(prevVy), (vy - np.nan_to_num(prevVy)) / np.maximum(fdt, 1e-6), 0.0)
            prevVy = np.where(due, vy, prevVy)
            prevSusp0 = np.where(due, suspL_f, prevSusp0); prevSusp1 = np.where(due, suspR_f, prevSusp1)
            jit = rng.uniform(0.85, 1.15, n)
            nextTel = np.where(due, t + jit / S.trate, nextTel)
            tel_prev_t = np.where(due, t, tel_prev_t)
            # classic per-frame updates
            rawKick = spread_rate / 0.25
            kdt = clamp(fdt, 0, 0.2)
            ks = kickSlow + (rawKick - kickSlow) * clamp(kdt / 0.1, 0, 1)
            kickSlow = np.where(due, ks, kickSlow)
            kick = clamp(rawKick - kickSlow, -1, 1)
            kick = np.where(np.abs(kick) < 0.04, 0, kick)
            bump = np.where(due & (np.abs(kick) > np.abs(bump)), kick, bump)
            heave = newh
            hr_ = np.where(np.isnan(prevHeave), 0.0, (heave - np.nan_to_num(prevHeave)) / np.maximum(fdt, 1e-6))
            jerk = np.abs(hr_ - prevHR)
            imp = ok & (jerk > 0.15)
            impactEnv = np.where(imp, np.maximum(impactEnv, clamp(jerk / 0.8, 0.2, 1)), impactEnv)
            prevHeave = np.where(ok, heave, prevHeave); prevHR = np.where(ok, hr_, prevHR)
            vertE = np.where(due, vertE + (vacc * vacc - vertE) * 0.15, vertE)

        # ------------------------------------------------ app tick (200 Hz)
        if step % APP_EVERY == 0:
            adt = DT * APP_EVERY
            bump *= math.exp(-adt / 0.08); impactEnv *= math.exp(-adt / 0.09)
            joltPh += adt * 2 * np.pi * np.where(gear, 9.0, 16.0)
            joltPh = np.where(joltPh > 2 * np.pi, joltPh - 2 * np.pi, joltPh)
            jolt = st["Bumps"] * maxnm * (0.35 * impactEnv * np.sin(joltPh))
            road = st["Bumps"] * maxnm * 0.6 * bump * (1 - 0.8 * noC)
            road = np.where(gear, road, clamp(road, -0.5 * st["Bumps"], 0.5 * st["Bumps"]))
            bumpNm = road + jolt * (1 - 0.4 * noC)
            bumpNm = np.where(gear, bumpNm * 0.4, bumpNm)
            rising = np.abs(bumpNm) > np.abs(bumpOut)
            tau = np.where(gear, np.where(rising, 0.035, 0.06), np.where(rising, 0.012, 0.03))
            bumpOut += (bumpNm - bumpOut) * clamp(adt / tau, 0, 1)
            bumpNm = bumpOut.copy()
            # texture
            rms = np.sqrt(np.maximum(0, vertE))
            rough = np.array([ROUGH_CLASSIC[s] for s in surf])
            sf = np.sqrt(clamp(v / 4.0, 0, 1))
            texT -= adt
            nn = texT <= 0
            if nn.any():
                r1 = rng_tex.random(n); r2 = rng_tex.random(n)
                texTgt = np.where(nn, r1 * 2 - 1, texTgt)
                texT = np.where(nn, 0.08 + r2 * 0.12, texT)
            texNoise += (texTgt - texNoise) * clamp(adt / 0.06, 0, 1)
            depth = np.where(surf == "road", 0.15, np.where(surf == "snow", 0.25, 0.45))
            mod = 1 + depth * texNoise
            texNm = st["Texture"] * maxnm * 0.3 * mod * (rough * sf + 0.5 * clamp(rms / 2.0, 0, 1) * clamp(v, 0, 1))
            texNm = np.where(gear, texNm * 0.4, texNm * 1.3)
            hz_road = clamp(v / (2 * math.pi * 0.85) * 38.0, 5, 60)
            hz_off = np.where(gear, clamp(5 + v, 5, 14), clamp(6 + 1.5 * v, 6, 25))
            texJit += (texNoise - texJit) * clamp(adt / 0.25, 0, 1)
            hz_off = np.maximum(4, np.round(hz_off * (1 + 0.12 * texJit)))
            texHz = np.where(surf == "road", hz_road, hz_off)
            # engine (steady 1500 rpm, load 0.4)
            engMove = 1.3 - 0.9 * clamp(v / 4.0, 0, 1)
            rpmN = (1500 - 850) / (2200 - 850)
            engNm = np.where(gear, st["Engine"] * 0.8 * (0.30 + 0.20 * rpmN + 0.04) * engMove,
                             st["Engine"] * 0.8 * (0.30 + 0.25 * rpmN + 0.08) * engMove)
            engHz = np.where(gear, 30.0, 75.0)

            terr = np.zeros(n)
            if mode == "adv":
                frozen = t >= T_FREEZE
                lo, hi = P["lo"], P["hi"]
                sL = slope(dist, v, S.seedL, lo, hi, P["max_lam"])
                sR = slope(dist, v, S.seedR, lo, hi, P["max_lam"])
                ra = np.array([ROUGH_ADV[s] for s in surf]) * (0.0 if frozen else 1.0)
                sS = slope(dist, v, S.seedL + 7, lo, hi, 0.25) if P["enh"] else None
                terr, amp, fq = adv_step(AS, P, v, adt, sL, sR, ra, ra, kind["trans"], kind["lp"], maxnm, gear, sS)
                if P["enh"]:
                    texNm = texNm * amp
                    texHz = clamp(np.round(texHz * fq), 4, 60)
                    amp_rec.append(amp.copy())
                bumpNm = bumpNm + terr
            # ducking (Classic: from bump; Advanced: from Classic's bump only, terrain does not duck the texture)
            duck_src = np.abs(bumpOut * np.where(gear, 1.0, 1.0))
            duck = clamp(duck_src / (0.3 * np.maximum(0.5, maxnm)), 0, 1)
            texNm = texNm * (1 - 0.5 * duck)
            engNm = engNm * (1 - 0.5 * duck)
            engNm = np.where(texNm + engNm > 1e-6, engNm * (1 - 0.6 * texNm / np.maximum(texNm + engNm, 1e-9)), engNm)
            # mixer vibration part
            room = np.maximum(0.25 * maxnm, maxnm - hold)
            fx = np.abs(bumpNm) + texNm
            kk = np.where(fx > room, room / np.maximum(fx, 1e-9), 1.0)
            bumpNm *= kk; texNm *= kk
            texNm = np.minimum(texNm, cap); engNm = np.minimum(engNm, cap); bumpNm = clamp(bumpNm, -cap, cap)
            vib = engNm + texNm + np.abs(bumpNm)
            vroom = np.maximum(0, cap - hold)
            kv = np.where(vib > vroom + 1e-9, vroom / np.maximum(vib, 1e-9), 1.0)
            engNm *= kv; texNm *= kv; bumpNm *= kv; terr *= kv
            total = hold + engNm + texNm + np.abs(bumpNm)
            max_tot_ratio = np.maximum(max_tot_ratio, total / cap)
            max_hold_ratio = np.maximum(max_hold_ratio, hold / cap)
            # condition mapping, using the position the app read `delay` ms ago (approximated by current: latency below)
            xa = th.copy()
            want = sp * np.tanh(np.abs(xa) / 8.1)
            dc = np.maximum(damperK * 10000, np.where(np.abs(xa) < 30, 3000 * (1 - np.abs(xa) / 30), 0))
            dc = np.where(gear, damperK * 10000, np.where(S.newc, np.maximum(damperK * 10000, 400), dc))
            dsat = np.where(gear, damperNm, np.maximum(damperNm, sp))
            auxv = np.where(~gear & S.newc, 0.16 * clamp(sp / 0.3, 0, 1) * -np.tanh(xa / 3.0), 0.0)
            regn = dict(xapp=xa, want=want, dcoef=dc, dsat=dsat, const=bumpNm + auxv, sine=texNm, shz=texHz,
                        eng=engNm, ehz=engHz, sat=sp)
            pending.append((step, regn))   # applied per scenario after its own latency
            ang.append(th.copy())
            terr_rec.append(terr.copy()); tex_rec.append(texNm.copy()); kick_rec.append(np.abs(bumpOut).copy())
            tot_rec.append(total.copy())
        # apply pending registers whose latency elapsed (per scenario)
        if pending:
            for (s0, regn) in pending:
                due_m = (step - s0) == S.delay
                if due_m.any():
                    for kx, vx in regn.items():
                        reg[kx] = np.where(due_m, vx, reg[kx])
            pending = [p for p in pending if (step - p[0]) < dmax]
        # ------------------------------------------------ base (1 kHz)
        x = th
        # spring
        Fs_static = -np.sign(reg["xapp"]) * reg["want"] - (x - reg["xapp"]) * B["peak"] / B["half"]
        Fs_static = clamp(Fs_static, -reg["sat"], reg["sat"])
        slopeN = np.minimum(reg["sat"] / 45.0, B["peak"] / B["half"])
        Fs_new = clamp(-slopeN * x, -reg["sat"], reg["sat"])
        coefG = springK * 10000 * np.minimum(2.0, np.sqrt(8.0 / np.maximum(1.0, B["peak"])) * 1.5)
        Fs_gear = clamp(-np.minimum(coefG, 10000) / 10000 * B["peak"] * x / B["half"], -reg["sat"], reg["sat"])
        Fs = np.where(gear, Fs_gear, np.where(S.newc, Fs_new, Fs_static))
        sph += 2 * np.pi * reg["shz"] * DT; eph += 2 * np.pi * reg["ehz"] * DT
        Fv = reg["sine"] * np.sin(sph) + reg["eng"] * np.sin(eph) + reg["const"]
        motor = Fs + Fv
        # backlash: a sign flip of the motor torque is not transmitted for gap / 300 deg/s
        sgn = np.sign(motor)
        flip = (sgn != 0) & (lastSign != 0) & (sgn != lastSign) & (B["gap"] > 0)
        blT = np.where(flip, B["gap"] / 300.0, np.maximum(0, blT - DT))
        lastSign = np.where(sgn != 0, sgn, lastSign)
        motor = np.where(blT > 0, 0.0, motor)
        # hands
        Kh = 0.05; Bh = 0.002
        hand = np.where(hand_on & S.held, -Kh * (x - 0.0) - Bh * om, 0.0)
        pin = hand_on & ~S.held
        tq = motor + hand
        # damper (base effect) + base viscous (implicit), Coulomb + effect friction, stiction
        Bd = reg["dcoef"] / 10000 * cdk
        coul = B["c"] + fr
        stic = B["st"] + fr
        stopped = om == 0
        start = stopped & (np.abs(tq) > stic)
        dirn = np.where(stopped, np.sign(tq), np.sign(om))
        om_new = (om + DT * (tq - coul * dirn) / Jd) / (1 + DT * (B["b"] + Bd) / Jd)
        satd = (Bd * np.abs(om_new) > reg["dsat"])
        om_sat = (om + DT * (tq - coul * dirn - reg["dsat"] * np.sign(om_new)) / Jd) / (1 + DT * B["b"] / Jd)
        om_new = np.where(satd, om_sat, om_new)
        # moving: crossing zero speed -> stop (the next step decides breakaway)
        om_new = np.where(~stopped & (np.sign(om_new) != np.sign(om)), 0.0, om_new)
        # stopped and not breaking away -> stays
        om_new = np.where(stopped & ~start, 0.0, om_new)
        om_new = np.where(stopped & start & (np.sign(om_new) != dirn), 0.0, om_new)
        om_new = np.where(pin, 0.0, om_new)
        om = om_new
        th = np.where(pin, S.th0, th + om * DT)
        th = clamp(th, -B["half"], B["half"])
        sat_now = reg["sat"]
        maxSlew = np.maximum(maxSlew, np.abs(sat_now - prevSat) / DT)
        prevSat = sat_now

    R = dict(angle=np.array(ang).T, terr=np.array(terr_rec).T, tex=np.array(tex_rec).T, kick=np.array(kick_rec).T,
             total=np.array(tot_rec).T, max_tot_ratio=max_tot_ratio, max_hold_ratio=max_hold_ratio,
             maxSlew=maxSlew, peak=B["peak"], amp=(np.array(amp_rec).T if amp_rec else None))
    return R


# ------------------------------------------------------------------ metrics
FS = 200.0


def lp1(x, hz):
    a = (1 / FS) / ((1 / FS) + 1 / (2 * math.pi * hz))
    y = np.empty_like(x); acc = x[:, 0].copy()
    for i in range(x.shape[1]):
        acc += (x[:, i] - acc) * a
        y[:, i] = acc
    return y


def bandpass(x, lo, hi):
    from scipy.signal import butter, lfilter
    b, a = butter(2, [lo / (FS / 2), hi / (FS / 2)], btype="band")
    return lfilter(b, a, x, axis=1)


def idx(t):
    return int(round(t * FS))


def evaluate(S, R, C=None):
    """R = adv run, C = classic run (same scenarios). Returns dict of boolean arrays per criterion (True = pass)."""
    th = R["angle"]; n = S.n
    road = S.surf == "road"
    centers = np.array([KINDS[k]["center"] > 0 for k in S.kind])
    ret = ~S.held
    a05 = lp1(th, 0.5); a4 = lp1(th, 4.0)
    th0 = np.abs(S.th0); sgn = np.sign(S.th0)
    out = {}
    # S1, S2
    out["S1"] = (R["max_tot_ratio"] <= 1.0 + 1e-6) & (R["max_hold_ratio"] <= 0.85 + 1e-6)
    out["S2"] = R["maxSlew"] <= 0.3 * R["peak"] * 1.001 + 1e-9
    # slow band after freeze
    bp = bandpass(th, 0.2, 4.0)
    out["_band_post"] = np.sqrt((bp[:, idx(7.0):idx(9.0)] ** 2).mean(1))
    # held deviation p95
    dev = np.abs(th[:, idx(1.0):])
    out["_held_p95"] = np.percentile(dev, 95, axis=1)
    # resting zone (0.5 Hz LP) 4-6 s
    out["_rest"] = np.abs(a05[:, idx(4.0):idx(6.0)]).mean(1)
    # return time to 25 %
    rel = sgn[:, None] * a4[:, idx(1.0):]
    tt = np.full(n, np.inf)
    below = rel <= 0.25 * th0[:, None]
    anyb = below.any(1)
    tt[anyb] = below[anyb].argmax(1) / FS
    out["_t25"] = tt
    # deviation against return direction (from running minimum of rel)
    runmin = np.minimum.accumulate(rel, axis=1)
    out["_dev_back"] = (rel - runmin)[:, :idx(5.0)].max(1)
    # overshoot and crossings
    out["_over"] = np.maximum(0, -rel.min(1))
    sg = np.sign(a4[:, idx(1.0):])
    crossings = np.zeros(n, int)
    for i in range(n):
        s = sg[i]; a = a4[i, idx(1.0):]
        ch = np.where(np.diff(s) != 0)[0]
        # count crossings whose following excursion exceeds 5 deg
        cnt = 0
        for j, c in enumerate(ch):
            seg = a[c + 1: ch[j + 1] if j + 1 < len(ch) else len(a)]
            if seg.size and np.abs(seg).max() > 5:
                cnt += 1
        crossings[i] = cnt
    out["_cross"] = crossings
    out["_maxabs"] = np.abs(th[:, idx(1.0):]).max(1)
    # legacy (reconstructed) raw metrics
    out["_L_rest"] = np.abs(th[:, idx(4.0):idx(6.0)]).mean(1)
    rawrel = sgn[:, None] * th[:, idx(1.0):]
    rm = np.minimum.accumulate(rawrel, axis=1)
    pre = np.zeros_like(rawrel, bool)
    for i in range(n):
        k = int(tt[i] * FS) if np.isfinite(tt[i]) else rawrel.shape[1]
        pre[i, :k] = True
    out["_L_rev"] = np.where(pre, rawrel - rm, 0).max(1)
    spd = np.abs(np.diff(th[:, idx(1.0):], axis=1)) * FS
    slow = (spd < 2.0) & pre[:, 1:]
    # longest run of slow samples before 25 %
    run = np.zeros(n)
    for i in range(n):
        s = slow[i].astype(np.int8)
        if s.any():
            d = np.diff(np.concatenate(([0], s, [0])))
            st_ = np.where(d == 1)[0]; en = np.where(d == -1)[0]
            run[i] = (en - st_).max() / FS
    out["_L_stop"] = run
    bp_a = np.sqrt((bp[:, idx(1.0):idx(3.0)] ** 2).mean(1)); bp_b = np.sqrt((bp[:, idx(4.0):idx(6.0)] ** 2).mean(1))
    out["_L_grow"] = bp_b / np.maximum(bp_a, 1e-9)
    return out


def judge(S, M, MC):
    """Per-scenario pass/fail for R6 (with Classic reference MC) and legacy criteria. Returns dict name->bool array
    (True = pass) and the set of 'applicable' masks."""
    n = S.n
    road = S.surf == "road"
    centers = np.array([KINDS[k]["center"] > 0 for k in S.kind])
    ret = ~S.held
    th0 = np.abs(S.th0)
    J = {}; A = {}
    J["S1"] = M["S1"]; A["S1"] = np.ones(n, bool)
    J["S2"] = M["S2"]; A["S2"] = np.ones(n, bool)
    J["S3"] = M["_band_post"] <= 1.2 * MC["_band_post"] + 0.3; A["S3"] = np.ones(n, bool)
    J["S4"] = M["_held_p95"] <= MC["_held_p95"] + np.where(road, 1.0, 3.0); A["S4"] = S.held
    J["S5"] = M["_maxabs"] <= np.maximum(th0, MC["_maxabs"]) + 5.0; A["S5"] = ret
    rc = ret & centers
    J["C2R"] = (M["_rest"] <= MC["_rest"] + np.where(road, 3.0, 6.0)); A["C2R"] = rc
    J["C2R-abs"] = M["_rest"] <= 15.0; A["C2R-abs"] = rc
    J["C4R"] = M["_t25"] <= 1.5 * MC["_t25"] + 0.3; A["C4R"] = rc & np.isfinite(MC["_t25"])
    J["C6R"] = M["_dev_back"] <= np.where(road, 3.0, 8.0); A["C6R"] = rc
    J["C7R"] = (M["_over"] <= MC["_over"] + 3.0) & (M["_cross"] <= 2); A["C7R"] = rc
    J["L-C2"] = M["_L_rest"] <= np.where(road, 3.0, 5.0); A["L-C2"] = rc
    J["L-C4"] = M["_L_rev"] <= 0.5; A["L-C4"] = rc
    J["L-C6"] = M["_L_stop"] <= 0.08; A["L-C6"] = rc
    J["L-C6b"] = M["_L_grow"] <= 1.0; A["L-C6b"] = rc
    J["L-C7"] = M["_over"] <= 3.0; A["L-C7"] = rc
    return J, A


R6_NAMES = ["S1", "S2", "S3", "S4", "S5", "C2R", "C2R-abs", "C4R", "C6R", "C7R"]
LEGACY = ["L-C2", "L-C4", "L-C6", "L-C6b", "L-C7"]
ABSOLUTE = {"S1", "S2"}              # count always, even where Classic fails too
LITERAL_ABS = {"S1", "S2", "C2R-abs"}  # R6 as first written (reported); R6a counts C2R-abs only where Classic passes


def tally(S, JA, JC):
    """JA: (J, A) for Advanced, JC: (J, A) for Classic judged against itself."""
    J, A = JA; Jc, _ = JC
    res = {}
    for k in R6_NAMES + LEGACY:
        app = A[k]
        fail = app & ~J[k]
        cpass = Jc[k] if k in Jc else np.ones(S.n, bool)
        if k in ABSOLUTE:
            wc = fail
        else:
            wc = fail & cpass
        res[k] = dict(n=int(app.sum()), fail=int(fail.sum()), fail_where_classic_passes=int(wc.sum()),
                      classic_fail=int((app & ~cpass).sum()))
    r6_any = np.zeros(S.n, bool); lit = np.zeros(S.n, bool)
    for k in R6_NAMES:
        app = A[k]; cpass = JC[0][k]
        r6_any |= app & ~J[k] & (cpass if k not in ABSOLUTE else True)
        lit |= app & ~J[k] & (cpass if k not in LITERAL_ABS else True)
    res["R6_any_wc"] = int(r6_any.sum())
    res["R6_literal_any"] = int(lit.sum())
    res["N"] = S.n
    return res


def goals(S, R, RC):
    field = S.surf == "field"; road = S.surf == "road"
    lin = np.array([KINDS[k]["trans"] > 0 for k in S.kind])
    dd = np.array([not BASES[b]["gear"] for b in S.base])
    def rms(x, m):
        return float(np.sqrt((x[m] ** 2).mean())) if m.any() else float("nan")
    tr = R["terr"][:, idx(1.5):idx(6.0)]
    g = {}
    g["G1_field_terrain_rms_Nm"] = rms(tr, field & lin & dd)
    g["G1_csl_field_terrain_rms_Nm"] = rms(tr, field & lin & (S.base == "csldd8"))
    g["road_terrain_rms_Nm"] = rms(tr, road & lin & dd)
    g["G2_field_road_ratio"] = g["G1_field_terrain_rms_Nm"] / max(g["road_terrain_rms_Nm"], 1e-9)
    tex_a = R["tex"][:, idx(1.5):idx(6.0)]; tex_c = RC["tex"][:, idx(1.5):idx(6.0)]
    g["tex_mean_adv_over_classic"] = float(tex_a.mean() / max(tex_c.mean(), 1e-9))
    ka = R["kick"][:, idx(1.5):idx(6.0)].max(1); kc = RC["kick"][:, idx(1.5):idx(6.0)].max(1)
    ta = np.sqrt((tex_a ** 2).mean(1)) + 1e-6; tc = np.sqrt((tex_c ** 2).mean(1)) + 1e-6
    m = ~road
    g["G3_kick_to_texture_adv"] = float(np.median((ka / ta)[m])); g["G3_kick_to_texture_classic"] = float(np.median((kc / tc)[m]))
    cv_a = (tex_a.std(1) / np.maximum(tex_a.mean(1), 1e-6))[m]; cv_c = (tex_c.std(1) / np.maximum(tex_c.mean(1), 1e-6))[m]
    g["G4_mod_cv_adv"] = float(np.median(cv_a)); g["G4_mod_cv_classic"] = float(np.median(cv_c))
    return g


# ------------------------------------------------------------------ round 6 driver
CANDIDATES = []
for gain in (0.10, 0.20, 0.30, 0.45, 0.60):
    for capf in (0.12, 0.20, 0.30):
        for hp, ml in ((1.5, 1.0), (0.8, 2.0), (0.5, 4.0)):
            for enh in (False, True):
                CANDIDATES.append(dict(gain=gain, cap=capf, hp=hp, max_lam=ml, enh=enh))


CANDIDATES_EXT = []
for gain in (0.10, 0.20, 0.30, 0.45, 0.60, 0.80):
    for capf in (0.20, 0.30):
        for hp in (3.0, 5.0):
            for ml in (0.5, 1.0):
                for enh in (False, True):
                    CANDIDATES_EXT.append(dict(gain=gain, cap=capf, hp=hp, max_lam=ml, enh=enh))


def run_set(S, P_list, label, log, enh_list=None):
    t0 = time.time()
    RC = simulate(S, "classic")
    MC = evaluate(S, RC)
    JC = judge(S, MC, MC)
    log(f"[{label}] classic done in {time.time()-t0:.0f}s (N={S.n})")
    out = []
    for i, P in enumerate(P_list):
        t1 = time.time()
        R = simulate(S, "adv", P)
        M = evaluate(S, R)
        JA = judge(S, M, MC)
        T = tally(S, JA, JC)
        G = goals(S, R, RC)
        out.append(dict(P=P, tally=T, goals=G))
        log(f"[{label}] {i+1}/{len(P_list)} {P} -> R6 wc={T['R6_any_wc']} S3={T['S3']['fail_where_classic_passes']} "
            f"S4={T['S4']['fail_where_classic_passes']} S1={T['S1']['fail']} G1={G['G1_field_terrain_rms_Nm']:.3f} "
            f"road={G['road_terrain_rms_Nm']:.3f} ({time.time()-t1:.0f}s)")
    classic_tally = tally(S, JC, JC)
    return out, classic_tally


def eligible(r, N):
    T = r["tally"]
    return (T["S1"]["fail"] == 0 and T["S2"]["fail"] == 0 and T["S5"]["fail_where_classic_passes"] == 0
            and T["S3"]["fail_where_classic_passes"] <= 0.005 * N and T["S4"]["fail_where_classic_passes"] <= 0.005 * N
            and T["R6_any_wc"] <= 0.02 * N and r["goals"]["road_terrain_rms_Nm"] <= 0.06)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--round6", action="store_true")
    ap.add_argument("--quick", action="store_true")
    ap.add_argument("--stage", default="all")
    a = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)
    logf = open(os.path.join(OUT, "r6.log"), "a", encoding="utf-8")

    def log(s):
        print(s); logf.write(s + "\n"); logf.flush()

    ntr = 60 if a.quick else 400
    log(f"=== round 6 {time.strftime('%Y-%m-%d %H:%M')} quick={a.quick} stage={a.stage}")
    trp = os.path.join(OUT, "r6-train.json")
    if a.stage in ("all", "train"):
        train = make_scenarios(ntr, 6001)
        res, ctal = run_set(train, CANDIDATES if not a.quick else CANDIDATES[:4], "train", log)
        json.dump(dict(N=ntr, classic=ctal, results=res), open(trp, "w"), indent=1, default=float)
    if a.stage == "ext":
        train = make_scenarios(ntr, 6001)
        res, ctal = run_set(train, CANDIDATES_EXT, "train-ext", log)
        json.dump(dict(N=ntr, classic=ctal, results=res), open(os.path.join(OUT, "r6ext-train.json"), "w"), indent=1, default=float)
        D1 = json.load(open(trp)); F1 = json.load(open(os.path.join(OUT, "r6-final.json")))
        failed = [e["P"] for k in ("conservative_tried", "enhanced_tried") for e in F1.get(k, [])]
        allres = [r for r in D1["results"] + res if r["P"] not in failed]
        N = ntr
        el = [r for r in allres if eligible(r, N)]
        log(f"R6-ext: eligible on train: {len(el)} of {len(allres)} (excluding {len(failed)} already failed)")
        cons = sorted([r for r in el if not r["P"]["enh"] and r["P"]["gain"] <= 0.30 + 1e-9],
                      key=lambda r: -r["goals"]["G1_field_terrain_rms_Nm"])[:3]
        enh = sorted([r for r in el if r["P"]["enh"]], key=lambda r: -r["goals"]["G1_field_terrain_rms_Nm"])[:3]
        hold = make_scenarios(1200, 9241)
        csl = make_scenarios(240, 9377, bases=["csldd8"])
        final = {}
        for name, lst in (("conservative", cons), ("enhanced", enh)):
            final[name] = None
            for r in lst:
                P = r["P"]
                rh, ch = run_set(hold, [P], "holdout2-" + name, log)
                rc, cc = run_set(csl, [P], "csldd2-" + name, log)
                okh = eligible(rh[0], 1200); okc = eligible(rc[0], 240)
                log(f"{name} {P}: holdout2 {'PASS' if okh else 'FAIL'} csldd2 {'PASS' if okc else 'FAIL'}")
                entry = dict(P=P, train=r, holdout=rh[0], csldd=rc[0], classic_holdout=ch, classic_csldd=cc, passed=bool(okh and okc))
                final.setdefault(name + "_tried", []).append(entry)
                if okh and okc:
                    final[name] = entry
                    break
        json.dump(final, open(os.path.join(OUT, "r6ext-final.json"), "w"), indent=1, default=float)
    if a.stage in ("all", "validate"):
        D = json.load(open(trp))
        N = D["N"]; res = D["results"]
        el = [r for r in res if eligible(r, N)]
        log(f"eligible on train: {len(el)} of {len(res)}")
        cons = sorted([r for r in el if not r["P"]["enh"] and r["P"]["gain"] <= 0.30 + 1e-9],
                      key=lambda r: -r["goals"]["G1_field_terrain_rms_Nm"])[:3]
        enh = sorted([r for r in el if r["P"]["enh"]], key=lambda r: -r["goals"]["G1_field_terrain_rms_Nm"])[:3]
        nh = 80 if a.quick else 1200
        nc = 40 if a.quick else 240
        hold = make_scenarios(nh, 7919)
        csl = make_scenarios(nc, 8111, bases=["csldd8"])
        final = {}
        for name, lst in (("conservative", cons), ("enhanced", enh)):
            final[name] = None
            for r in lst:
                P = r["P"]
                rh, ch = run_set(hold, [P], "holdout-" + name, log)
                rc, cc = run_set(csl, [P], "csldd-" + name, log)
                okh = eligible(rh[0], nh); okc = eligible(rc[0], nc)
                log(f"{name} {P}: holdout {'PASS' if okh else 'FAIL'} csldd {'PASS' if okc else 'FAIL'}")
                entry = dict(P=P, train=r, holdout=rh[0], csldd=rc[0], classic_holdout=ch, classic_csldd=cc,
                             passed=bool(okh and okc))
                final.setdefault(name + "_tried", []).append(entry)
                if okh and okc:
                    final[name] = entry
                    break
        json.dump(final, open(os.path.join(OUT, "r6-final.json"), "w"), indent=1, default=float)


if __name__ == "__main__":
    main()
