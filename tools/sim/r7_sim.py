"""FS25 RealFFB - Advanced FFB round 7 simulator.

Differences from round 6 (tools/sim/advanced_ffb_sim.py, kept unchanged for reproducibility of R6):
- vehicle classes evaluated separately (hydrostatic tractor with / without centering, truck-pickup, quad, articulated, tracks);
  hydrostatic, articulated and tracked steering are non-reactive: no directional wheel torque reaches the wheel;
- measured tyre contact forces from the game (TyreRaw recorded in the user's traces, docs/assets/data/r7-tyre-library.npz)
  drive the new components, normalised by their running mean (units unconfirmed);
- gear/belt bases: two-mass plant (motor + rim) with a real gap, instead of a timed interruption after a sign flip;
- the mixer / adapter math is the exact port in mixmap.py (parity-tested against C#), the adapter's helper force included;
- criteria R7: absolute safety separated from regression against Classic (docs/dev/CRITERIA-R7.md).
"""
import json, math, os, sys, time
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import advanced_ffb_sim as A6
from advanced_ffb_sim import GRIP, ROUGH_CLASSIC, GAME_H, clamp
import copy
# R7: CSL DD viscous friction fitted to 10 clean returns of the user's recording (2026-12-07): x1.35 of the bench value
# (mean log error of return time from -0.23 to ~0; individual scatter +-40 %, hands not excluded). R6 tables unchanged.
BASES = copy.deepcopy(A6.BASES)
for _k in ("csldd8", "csldd5"):
    BASES[_k]["b"] = 0.005 * 1.35
    BASES[_k]["src"] = "bench fit + 10 recorded returns (R7)"

OUT = os.path.join(HERE, "..", "..", "docs", "assets", "data")
LIB = os.path.join(OUT, "r7-tyre-library.npz")

CLASSES = {
    # center: Classic spring on; trans/lp: directional wheel torque reaching the wheel; mount: structural vibration path
    "hydroT":   dict(center=0.0, trans=0.0, lp=8.0, mount=1.0, label="hydrostatic tractor, centering off"),
    "tractorC": dict(center=1.0, trans=0.0, lp=8.0, mount=1.0, label="hydrostatic tractor, centering on"),
    "truck":    dict(center=1.0, trans=0.6, lp=10.0, mount=0.7, label="truck / pickup (assisted mechanical)"),
    "quad":     dict(center=1.0, trans=1.0, lp=25.0, mount=1.0, label="quad (unassisted mechanical)"),
    "artic":    dict(center=0.0, trans=0.0, lp=8.0, mount=1.0, label="articulated"),
    "tracks":   dict(center=0.0, trans=0.0, lp=8.0, mount=1.0, label="tracks"),
}
CLASS_NAMES = list(CLASSES)

# R7 parameters (Advanced). bg: share of Classic's sine kept; ks/kd: structural / directional gain (x MaxNm x slider);
# hp_c/hp_d: high-pass of the common / differential load; duck: how far the background recedes on an event.
R7_DEFAULT = dict(hz_mul=1.0, bg=1.0, ks=0.0, kd=0.0, hp_c=3.0, hp_d=2.0, smooth=25.0, duck=0.0, ev_k=2.0,
                  ev_att=0.015, ev_rel=0.15, lvl_tau=1.5, mean_tau=2.0)

DT = 0.001
APP_EVERY = 5
T_END = 9.0
T_REL = 1.0
T_FREEZE = 6.0


def load_library(part):
    """part: 'train' (even 9 s windows) or 'holdout' (odd windows). Returns list of (fl, fr, session) at 64 Hz."""
    z = np.load(LIB)
    out = []
    n = len(z["session"])
    for i in range(n):
        fl, fr, ses = z[f"fl{i}"], z[f"fr{i}"], int(z["session"][i])
        w = int(9.5 * 64)
        k = 0
        for st in range(0, len(fl) - w + 1, w):
            if (k % 2 == 0) == (part == "train"):
                out.append((fl[st:st + w], fr[st:st + w], ses))
            k += 1
    return out


class Scen:
    pass


JD = os.path.join(OUT, "r9-jd3650-tyres.npz")


def load_jd(part):
    """R9: the John Deere 3650 recording (2026-12-08), 9.5 s windows per surface, alternating train / holdout."""
    z = np.load(JD); out = {}
    w = int(9.5 * 64)
    for i in range(int(z["n"])):
        fl, fr, sf = z[f"fl{i}"], z[f"fr{i}"], str(z[f"surf{i}"])
        k = 0
        for st in range(0, len(fl) - w + 1, w):
            if (k % 2 == 0) == (part == "train"):
                out.setdefault(sf, []).append((fl[st:st + w], fr[st:st + w], 100 + i))
            k += 1
    return out


def make_scenarios(n, seed, part, bases=None, classes=None):
    rng = np.random.default_rng(seed)
    lib = load_library(part)
    S = Scen()
    names = list(BASES) if bases is None else bases
    cl = CLASS_NAMES if classes is None else classes
    S.cls = np.array([cl[i % len(cl)] for i in range(n)])      # balanced classes
    rng.shuffle(S.cls)
    S.base = rng.choice(names, n)
    S.surf = rng.choice(A6.SURF, n, p=[0.25, 0.15, 0.30, 0.15, 0.15])
    S.kmh = rng.uniform(3, 40, n)
    S.mass = np.exp(rng.uniform(np.log(1.5), np.log(25), n))
    S.held = rng.random(n) < 0.35
    S.th0 = np.where(S.held, 0.0, rng.choice([-1, 1], n) * rng.uniform(30, 200, n))
    S.newc = rng.random(n) < 0.4
    S.delay = rng.integers(4, 21, n)
    S.trate = rng.uniform(20, 60, n)
    S.maxnm = np.array([min(BASES[b]["peak"], x) for b, x in zip(S.base, rng.uniform(2.0, 5.0, n))])
    S.seedL = rng.integers(1, 2**31 - 1, n); S.seedR = rng.integers(1, 2**31 - 1, n); S.gseed = rng.integers(1, 2**31 - 1, n)
    S.roll_k = rng.uniform(0.004, 0.014, n)
    S.lib = rng.integers(0, len(lib), n)
    S.libflip = rng.random(n) < 0.5          # swap left/right
    S.libgain = rng.uniform(0.6, 1.4, n)     # surfaces rougher / smoother than the recording
    S.part = part
    S.r9 = False
    S.kind = np.array([{"hydroT": "hydro", "tractorC": "tractorC", "truck": "car", "quad": "quad", "artic": "hydro", "tracks": "hydro"}[c] for c in S.cls])
    S.n = n
    return S


def mixer_room(hold, maxnm, cap, aux_reserve):
    """Vibration room exactly as FfbMixer.Finish (+ the R7 reserve for the adapter's helper force)."""
    room1 = np.maximum(0.25 * maxnm, maxnm - hold)
    room2 = np.maximum(0, cap - hold - aux_reserve)
    return room1, room2


def simulate(S, mode="classic", P=None, settings=None, seed=1234):
    P = dict(R7_DEFAULT, **(P or {}))
    n = S.n
    rng = np.random.default_rng(seed)
    lib = load_library(S.part)
    B = {k: np.array([BASES[b][k] for b in S.base]) for k in ("J", "c", "st", "b", "peak", "half", "gap")}
    gear = np.array([BASES[b]["gear"] for b in S.base])
    C = {k: np.array([CLASSES[c][k] for c in S.cls]) for k in ("center", "trans", "lp", "mount")}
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
    centerF = C["center"]
    noC = 1 - centerF
    adv = mode == "adv"

    # ---- Classic steering request (speed constant per scenario); identical to FfbEngine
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
    aux_max = np.where(~gear & S.newc, 0.16 * clamp(sp / 0.3, 0, 1), 0.0)
    aux_reserve = aux_max if adv else np.zeros(n)
    room1, room2 = mixer_room(hold, maxnm, cap, aux_reserve)

    # ---- game terrain (coarse) for Classic's suspension bumps
    grng = np.random.default_rng(int(S.gseed[0]) if n else 1)
    nh = 6
    lam = np.exp(grng.uniform(np.log(0.6), np.log(8.0), (n, nh)))
    ph_c = grng.uniform(0, 2 * np.pi, (n, nh)); ph_l = grng.uniform(0, 2 * np.pi, (n, nh)); ph_r = grng.uniform(0, 2 * np.pi, (n, nh))
    amp_h = np.array([GAME_H[s] for s in surf])[:, None] * np.sqrt(lam / 4.0) / math.sqrt(nh / 2)
    # ---- measured tyre loads (64 Hz) for this scenario, time-scaled with speed relative to the recording
    W = int(9.5 * 64)
    FL = np.zeros((n, W)); FR = np.zeros((n, W))
    for i in range(n):
        fl, fr_, _ = lib[S.lib[i]]
        if S.libflip[i]:
            fl, fr_ = fr_, fl
        FL[i] = fl; FR[i] = fr_
    # surface-dependent gain on the fluctuation around the mean (road smoother than the recorded runs)
    sg = np.array([{"road": 0.35, "hard": 0.8, "field": 1.0, "soft": 0.9, "snow": 0.6}[s] for s in surf]) * S.libgain
    if getattr(S, "r9", False):
        # R9: measured JD 3650 loads of the scenario's own surface where recorded; no invented surface gains
        jd = load_jd(S.part); jrng = np.random.default_rng(int(S.gseed[0]) + 9)
        for i in range(n):
            if surf[i] in jd:
                fl, fr_, _ = jd[surf[i]][jrng.integers(0, len(jd[surf[i]]))]
                if S.libflip[i]:
                    fl, fr_ = fr_, fl
                FL[i] = fl; FR[i] = fr_
        sg = np.ones(n)
    mL = FL.mean(1, keepdims=True); mR = FR.mean(1, keepdims=True)
    FL = mL + (FL - mL) * sg[:, None]; FR = mR + (FR - mR) * sg[:, None]

    # ---- state: two-mass plant (motor m, rim r). DD: rigid (gap 0) -> one mass.
    th_r = S.th0.astype(float).copy(); th_m = th_r.copy(); om_r = np.zeros(n); om_m = np.zeros(n)
    Jm = np.where(gear, 0.35, 1.0) * B["J"] * math.pi / 180.0
    Jr = np.where(gear, 0.65, 0.0) * B["J"] * math.pi / 180.0
    Kc = 2.0; Cc = 0.004                     # gear mesh contact stiffness (Nm/deg) and damping (Nm per deg/s)
    hand_on = np.ones(n, bool)
    reg = dict(want=np.zeros(n), xapp=th_m.copy(), dcoef=np.zeros(n), dsat=np.zeros(n), const=np.zeros(n),
               sine=np.zeros(n), shz=np.full(n, 10.0), eng=np.zeros(n), ehz=np.full(n, 40.0), sat=sp.copy())
    pending = []
    sph = np.zeros(n); eph = np.zeros(n)
    kickSlow = np.zeros(n); bump = np.zeros(n); bumpOut = np.zeros(n); impactEnv = np.zeros(n)
    vertE = np.zeros(n); texNoise = np.zeros(n); texTgt = np.zeros(n); texT = np.zeros(n); texJit = np.zeros(n); joltPh = np.zeros(n)
    nextTel = np.zeros(n); tel_prev_t = np.full(n, np.nan); prevSusp0 = np.zeros(n); prevSusp1 = np.zeros(n)
    prevHeave = np.full(n, np.nan); prevHR = np.zeros(n); prevVy = np.full(n, np.nan); spread_rate = np.zeros(n)
    telL = FL[:, 0].copy(); telR = FR[:, 0].copy()
    roll = np.zeros(n); rollV = np.zeros(n); dgame = np.zeros(n)
    suspL_f = np.zeros(n); suspR_f = np.zeros(n); heave_f = np.zeros(n); heaveV = np.zeros(n)
    AS = r7_state(n)
    rec = {k: [] for k in ("ang", "tex", "texhz", "struct", "dirn", "kick", "total", "terrin")}
    max_tot = np.zeros(n); max_hold = np.zeros(n)
    steps = int(T_END / DT)
    dmax = int(S.delay.max()) + 1
    cdk = 21.4 / 540.0 * (B["peak"] / 8.0)
    gap2 = np.where(gear, B["gap"] / 2.0, 0.0)

    for step in range(steps):
        t = step * DT
        dist = v * t
        frozen = t >= T_FREEZE
        if step == int(T_REL / DT):
            hand_on[:] = False
            hand_on[S.held] = True
        # vehicle + game
        dgame += (th_r / B["half"] * math.radians(35.0) - dgame) * (DT / 0.1)
        ay = v * v * dgame / 3.0
        racc = (2 * math.pi * 1.5) ** 2 * (S.roll_k * ay - roll) - 2 * 0.35 * (2 * math.pi * 1.5) * rollV
        rollV += racc * DT; roll += rollV * DT
        ph = 2 * np.pi * dist[:, None] / lam
        gk = 0.0 if frozen else 1.0
        hc = gk * (amp_h * np.sin(ph + ph_c)).sum(1)
        hl = hc + gk * (amp_h * 0.7 * np.sin(ph + ph_l)).sum(1)
        hr = hc + gk * (amp_h * 0.7 * np.sin(ph + ph_r)).sum(1)
        a8 = DT / (1 / (2 * math.pi * 8.0) + DT)
        suspL_f += (hl + 0.9 * roll - suspL_f) * a8
        suspR_f += (hr - 0.9 * roll - suspR_f) * a8
        newh = (suspL_f + suspR_f) * 0.5
        heaveV = (newh - heave_f) / DT; heave_f = newh
        due = t >= nextTel
        if due.any():
            fdt = np.where(np.isnan(tel_prev_t), 0.0, t - np.nan_to_num(tel_prev_t))
            ok = due & (fdt > 0.002)
            spread_rate = np.where(ok, ((suspL_f - prevSusp0) - (suspR_f - prevSusp1)) / np.maximum(fdt, 1e-6), spread_rate)
            vy = heaveV
            vacc = np.where(ok & ~np.isnan(prevVy), (vy - np.nan_to_num(prevVy)) / np.maximum(fdt, 1e-6), 0.0)
            prevVy = np.where(due, vy, prevVy)
            prevSusp0 = np.where(due, suspL_f, prevSusp0); prevSusp1 = np.where(due, suspR_f, prevSusp1)
            nextTel = np.where(due, t + rng.uniform(0.85, 1.15, n) / S.trate, nextTel)
            tel_prev_t = np.where(due, t, tel_prev_t)
            # measured tyre loads at this frame (held at the mean after the freeze: the ground became smooth)
            ix = min(W - 1, int(t * 64))
            curL = np.where(frozen, mL[:, 0], FL[:, ix]); curR = np.where(frozen, mR[:, 0], FR[:, ix])
            telL = np.where(due, curL, telL); telR = np.where(due, curR, telR)
            rawKick = spread_rate / 0.25
            kdt = clamp(fdt, 0, 0.2)
            kickSlow = np.where(due, kickSlow + (rawKick - kickSlow) * clamp(kdt / 0.1, 0, 1), kickSlow)
            kick = clamp(rawKick - kickSlow, -1, 1)
            kick = np.where(np.abs(kick) < 0.04, 0, kick)
            bump = np.where(due & (np.abs(kick) > np.abs(bump)), kick, bump)
            hr_ = np.where(np.isnan(prevHeave), 0.0, (newh - np.nan_to_num(prevHeave)) / np.maximum(fdt, 1e-6))
            jerk = np.abs(hr_ - prevHR)
            imp = ok & (jerk > 0.15)
            impactEnv = np.where(imp, np.maximum(impactEnv, clamp(jerk / 0.8, 0.2, 1)), impactEnv)
            prevHeave = np.where(ok, newh, prevHeave); prevHR = np.where(ok, hr_, prevHR)
            vertE = np.where(due, vertE + (vacc * vacc - vertE) * 0.15, vertE)

        if step % APP_EVERY == 0:
            adt = DT * APP_EVERY
            bump *= math.exp(-adt / 0.08); impactEnv *= math.exp(-adt / 0.09)
            joltPh += adt * 2 * np.pi * np.where(gear, 9.0, 16.0)
            joltPh = np.where(joltPh > 2 * np.pi, joltPh - 2 * np.pi, joltPh)
            jolt = st["Bumps"] * maxnm * (0.35 * impactEnv * np.sin(joltPh))
            road = st["Bumps"] * maxnm * 0.6 * bump * (1 - 0.8 * noC)
            road = np.where(gear, road, clamp(road, -0.5 * st["Bumps"], 0.5 * st["Bumps"]))
            if adv and P.get("drop_road", True):
                # non-reactive steering: the one-sided road push is not physical -> dropped; mechanical: dropped only when
                # the measured directional reaction replaces it (mech == "replace")
                drop = (C["trans"] == 0) | (P.get("mech", "replace") == "replace")
                if P.get("only_noncenter"):
                    drop = drop & (C["center"] <= 0)
                road = np.where(drop, 0.0, road)     # Advanced: the measured per-wheel loads replace the suspension-spread road bump
            bumpNm = road + jolt * (1 - 0.4 * noC)
            bumpNm = np.where(gear, bumpNm * 0.4, bumpNm)
            rising = np.abs(bumpNm) > np.abs(bumpOut)
            tau = np.where(gear, np.where(rising, 0.035, 0.06), np.where(rising, 0.012, 0.03))
            bumpOut += (bumpNm - bumpOut) * clamp(adt / tau, 0, 1)
            bumpNm = bumpOut.copy()
            rms = np.sqrt(np.maximum(0, vertE))
            rough = np.array([ROUGH_CLASSIC[s] for s in surf]) * (0.0 if frozen else 1.0)
            sf = np.sqrt(clamp(v / 4.0, 0, 1))
            texT -= adt
            nn = texT <= 0
            if nn.any():
                r1 = rng.random(n); r2 = rng.random(n)
                texTgt = np.where(nn, r1 * 2 - 1, texTgt); texT = np.where(nn, 0.08 + r2 * 0.12, texT)
            texNoise += (texTgt - texNoise) * clamp(adt / 0.06, 0, 1)
            depth = np.where(surf == "road", 0.15, np.where(surf == "snow", 0.25, 0.45))
            texNm = st["Texture"] * maxnm * 0.3 * (1 + depth * texNoise) * (rough * sf + 0.5 * clamp(rms / 2.0, 0, 1) * clamp(v, 0, 1))
            texNm = np.where(gear, texNm * 0.4, texNm * 1.3)
            hz_road = clamp(v / (2 * math.pi * 0.85) * 38.0, 5, 60)
            hz_off = np.where(gear, clamp(5 + v, 5, 14), clamp(6 + 1.5 * v, 6, 25))
            texJit += (texNoise - texJit) * clamp(adt / 0.25, 0, 1)
            hz_off = np.maximum(4, np.round(hz_off * (1 + 0.12 * texJit)))
            texHz = np.where(surf == "road", hz_road, hz_off)
            engMove = 1.3 - 0.9 * clamp(v / 4.0, 0, 1)
            rpmN = (1500 - 850) / (2200 - 850)
            engNm = np.where(gear, st["Engine"] * 0.8 * (0.30 + 0.20 * rpmN + 0.04) * engMove,
                             st["Engine"] * 0.8 * (0.30 + 0.25 * rpmN + 0.08) * engMove)
            engHz = np.where(gear, 30.0, 75.0)

            struct = np.zeros(n); dirn = np.zeros(n)
            if adv:
                Pc = dict(P)
                cen = C["center"] > 0
                Pc["bg"] = np.where(cen, P["bg"], P.get("bg_n", P["bg"]))
                Pc["ks"] = np.where(cen, P["ks"], P.get("ks_n", P["ks"]))
                Pc["kd"] = P["kd"] if P.get("mech", "replace") == "replace" else 0.0
                if P.get("only_noncenter"):
                    Pc["bg"] = np.where(cen, 1.0, P.get("bg_n", P["bg"])); Pc["ks"] = np.where(cen, 0.0, P.get("ks_n", P["ks"]))
                    Pc["kd"] = 0.0; Pc["duck"] = np.where(cen, 0.0, P["duck"])
                structN, dirnN, bgs_new, aS = r7_step(AS, Pc, adt, telL, telR, v, gear, C["trans"], C["lp"])
                struct = st["Texture"] * maxnm * C["mount"] * structN
                dirn = st["Bumps"] * maxnm * dirnN
                struct = np.where(gear, struct * 0.4, struct); dirn = np.where(gear, dirn * 0.4, dirn)
                texNm = texNm * bgs_new
                texHz = clamp(np.round(texHz * P["hz_mul"]), 4, 60)
                bumpNm = bumpNm + struct + dirn
            duck = clamp(np.abs(bumpOut) / (0.3 * np.maximum(0.5, maxnm)), 0, 1)
            texNm = texNm * (1 - 0.5 * duck)
            engNm = engNm * (1 - 0.5 * duck)
            engNm = np.where(texNm + engNm > 1e-6, engNm * (1 - 0.6 * texNm / np.maximum(texNm + engNm, 1e-9)), engNm)
            fx = np.abs(bumpNm) + texNm
            kk = np.where(fx > room1, room1 / np.maximum(fx, 1e-9), 1.0)
            bumpNm *= kk; texNm *= kk; struct *= kk; dirn *= kk
            texNm = np.minimum(texNm, cap); engNm = np.minimum(engNm, cap); bumpNm = clamp(bumpNm, -cap, cap)
            vib = engNm + texNm + np.abs(bumpNm)
            kv = np.where(vib > room2 + 1e-9, room2 / np.maximum(vib, 1e-9), 1.0)
            engNm *= kv; texNm *= kv; bumpNm *= kv; struct *= kv; dirn *= kv
            xa = th_m.copy()
            auxv = np.where(~gear & S.newc, 0.16 * clamp(sp / 0.3, 0, 1) * -np.tanh(xa / 3.0), 0.0)
            total = hold + engNm + texNm + np.abs(bumpNm + auxv)
            max_tot = np.maximum(max_tot, total / cap); max_hold = np.maximum(max_hold, hold / cap)
            want = sp * np.tanh(np.abs(xa) / 8.1)
            dc = np.maximum(damperK * 10000, np.where(np.abs(xa) < 30, 3000 * (1 - np.abs(xa) / 30), 0))
            dc = np.where(gear, damperK * 10000, np.where(S.newc, np.maximum(damperK * 10000, 400), dc))
            dsat = np.where(gear, damperNm, np.maximum(damperNm, sp))
            pending.append((step, dict(xapp=xa, want=want, dcoef=dc, dsat=dsat, const=bumpNm + auxv, sine=texNm, shz=texHz,
                                       eng=engNm, ehz=engHz, sat=sp)))
            rec["ang"].append(th_r.copy()); rec["tex"].append(texNm.copy()); rec["texhz"].append(texHz.copy())
            rec["struct"].append(struct.copy()); rec["dirn"].append(dirn.copy()); rec["kick"].append(bumpNm.copy())
            rec["total"].append(total.copy())
            rec["terrin"].append(np.abs((telL + telR) / np.maximum(mL[:, 0] + mR[:, 0], 1e-6) - 1.0))
        if pending:
            for (s0, regn) in pending:
                dm = (step - s0) == S.delay
                if dm.any():
                    for kx, vx in regn.items():
                        reg[kx] = np.where(dm, vx, reg[kx])
            pending = [p for p in pending if (step - p[0]) < dmax]
        # ---------------- base (1 kHz): forces computed from the motor-side position (encoder)
        x = th_m
        Fs_static = clamp(-np.sign(reg["xapp"]) * reg["want"] - (x - reg["xapp"]) * B["peak"] / B["half"], -reg["sat"], reg["sat"])
        slopeN = np.minimum(reg["sat"] / 45.0, B["peak"] / B["half"])
        Fs_new = clamp(-slopeN * x, -reg["sat"], reg["sat"])
        coefG = springK * 10000 * np.minimum(2.0, np.sqrt(8.0 / np.maximum(1.0, B["peak"])) * 1.5)
        Fs_gear = clamp(-np.minimum(coefG, 10000) / 10000 * B["peak"] * x / B["half"], -reg["sat"], reg["sat"])
        Fs = np.where(gear, Fs_gear, np.where(S.newc, Fs_new, Fs_static))
        sph += 2 * np.pi * reg["shz"] * DT; eph += 2 * np.pi * reg["ehz"] * DT
        motor = Fs + reg["sine"] * np.sin(sph) + reg["eng"] * np.sin(eph) + reg["const"]
        Bh = 0.002
        hand = np.where(hand_on & S.held, -0.05 * th_r - Bh * om_r, 0.0)
        pin = hand_on & ~S.held
        # gear mesh (two-mass): contact torque only beyond the gap
        rel = th_m - th_r
        pen = np.where(np.abs(rel) > gap2, rel - np.sign(rel) * gap2, 0.0)
        tc = np.where(gear, Kc * pen + np.where(pen != 0, Cc * (om_m - om_r), 0.0), 0.0)
        # motor side: motor torque, base friction/viscous, condition damper
        Bd = reg["dcoef"] / 10000 * cdk
        coul = B["c"] + fr; stic = B["st"] + fr
        tq_m = motor - tc + np.where(gear, 0.0, hand)          # DD: rim is the motor (hand acts on it)
        stopped = om_m == 0
        start = stopped & (np.abs(tq_m) > stic)
        dirn_ = np.where(stopped, np.sign(tq_m), np.sign(om_m))
        om_new = (om_m + DT * (tq_m - coul * dirn_) / Jm) / (1 + DT * (B["b"] + Bd) / Jm)
        satd = Bd * np.abs(om_new) > reg["dsat"]
        om_sat = (om_m + DT * (tq_m - coul * dirn_ - reg["dsat"] * np.sign(om_new)) / Jm) / (1 + DT * B["b"] / Jm)
        om_new = np.where(satd, om_sat, om_new)
        om_new = np.where(~stopped & (np.sign(om_new) != np.sign(om_m)), 0.0, om_new)
        om_new = np.where(stopped & ~start, 0.0, om_new)
        om_new = np.where(stopped & start & (np.sign(om_new) != dirn_), 0.0, om_new)
        om_new = np.where(pin, 0.0, om_new)
        om_m = om_new
        th_m = np.where(pin, S.th0, th_m + om_m * DT)
        # rim side (gear bases only): contact torque + hand, light viscous
        Jr_s = np.maximum(Jr, 1e-12)
        om_r_g = (om_r + DT * (tc + hand) / Jr_s) / (1 + DT * 0.001 / Jr_s)
        om_r = np.where(gear, np.where(pin, 0.0, om_r_g), om_m)
        th_r = np.where(gear, np.where(pin, S.th0, th_r + om_r * DT), th_m)
        th_m = clamp(th_m, -B["half"], B["half"]); th_r = clamp(th_r, -B["half"], B["half"])
    R = {k: np.array(v_).T for k, v_ in rec.items()}
    R.update(max_tot_ratio=max_tot, max_hold_ratio=max_hold, peak=B["peak"], maxSlew=np.zeros(n))
    return R


def r7_state(n):
    return dict(mnL=np.full(n, np.nan), mnR=np.full(n, np.nan), hpc_o=np.zeros(n), hpc_p=np.zeros(n), hpc2_o=np.zeros(n), hpc2_p=np.zeros(n),
                hpd_o=np.zeros(n), hpd_p=np.zeros(n), smc=np.zeros(n), smd=np.zeros(n), lpd=np.zeros(n),
                ev=np.zeros(n), lvl=np.full(n, 0.02), duck=np.zeros(n))



def r7_step(A, P, dt, fl, fr, v, gear, trans, lp):
    """One app step of the R7 components from the measured front tyre loads. Mirrors C# AdvancedR7.Step.
    Returns (structural, directional) in units of (slider x MaxNm), the background share, and the event level."""
    valid = np.isfinite(fl) & np.isfinite(fr) & (fl > 0.05) & (fr > 0.05) & (v >= 0.2)
    fl = np.where(valid, fl, 0.0); fr = np.where(valid, fr, 0.0)
    a_m = min(1.0, dt / P["mean_tau"])
    A["mnL"] = np.where(~valid, np.nan, np.where(np.isnan(A["mnL"]), fl, A["mnL"] + (fl - A["mnL"]) * a_m))
    A["mnR"] = np.where(~valid, np.nan, np.where(np.isnan(A["mnR"]), fr, A["mnR"] + (fr - A["mnR"]) * a_m))
    nL = np.where(valid, fl / np.maximum(A["mnL"], 1e-6) - 1.0, 0.0)
    nR = np.where(valid, fr / np.maximum(A["mnR"], 1e-6) - 1.0, 0.0)
    com = 0.5 * (nL + nR); dif = 0.5 * (nL - nR)
    # structural: second-order high-pass (two first-order stages): column / cabin vibration, no slow rotation
    a_c = 1.0 / (1.0 + 2 * math.pi * P["hp_c"] * dt)
    A["hpc_o"] = np.where(valid, a_c * (A["hpc_o"] + com - A["hpc_p"]), 0.0); A["hpc_p"] = np.where(valid, com, 0.0)
    A["hpc2_o"] = np.where(valid, a_c * (A["hpc2_o"] + A["hpc_o"] - A["hpc2_p"]), 0.0); A["hpc2_p"] = np.where(valid, A["hpc_o"], 0.0)
    a_d = 1.0 / (1.0 + 2 * math.pi * P["hp_d"] * dt)
    A["hpd_o"] = np.where(valid, a_d * (A["hpd_o"] + dif - A["hpd_p"]), 0.0); A["hpd_p"] = np.where(valid, dif, 0.0)
    # smoothing of the telemetry steps (no clicks); gear bases smoother
    sm_hz = np.where(gear, 12.0, P["smooth"])
    a_s = dt / (dt + 1.0 / (2 * math.pi * sm_hz))
    A["smc"] = A["smc"] + (A["hpc2_o"] - A["smc"]) * a_s
    A["smd"] = A["smd"] + (A["hpd_o"] - A["smd"]) * a_s
    a_l = dt / (dt + 1.0 / (2 * math.pi * np.maximum(1.0, lp)))
    A["lpd"] = A["lpd"] + (A["smd"] - A["lpd"]) * a_l
    structural = P["ks"] * clamp(A["smc"], -1.0, 1.0)
    directional = P["kd"] * trans * clamp(A["lpd"], -1.0, 1.0)
    # event emphasis: envelope against its running level -> background recedes (smooth attack / release)
    e_in = np.abs(A["smc"]) + np.abs(A["lpd"]) * (trans > 0)
    a_ev = np.where(e_in > A["ev"], min(1.0, dt / P["ev_att"]), min(1.0, dt / P["ev_rel"]))
    A["ev"] = A["ev"] + (e_in - A["ev"]) * a_ev
    A["lvl"] = A["lvl"] + (A["ev"] - A["lvl"]) * min(1.0, dt / P["lvl_tau"])
    over = clamp(A["ev"] / np.maximum(P["ev_k"] * A["lvl"], 1e-4) - 1.0, 0.0, 1.0)
    target = P["bg"] * (1.0 - P["duck"] * over)
    bg_scale = target
    return structural, directional, bg_scale, over


# ------------------------------------------------------------------ evaluation (CRITERIA-R7.md)
FS = 200.0
idx = A6.idx


def evaluate(S, R):
    R2 = dict(R); R2["angle"] = R["ang"]
    M = A6.evaluate(S, R2)
    th = R["ang"]
    bp = A6.bandpass(th, 0.2, 4.0)
    M["_band_pre"] = np.sqrt((bp[:, idx(4.0):idx(6.0)] ** 2).mean(1))
    M["_drift5"] = np.abs(th[:, idx(6.0)] - th[:, idx(1.0)])
    M["_fast"] = np.sqrt((A6.bandpass(th, 4.0, 40.0)[:, idx(1.5):idx(6.0)] ** 2).mean(1))
    # perception
    w = int(0.5 * FS); a, b = idx(1.5), idx(6.0)
    tex = R["tex"][:, a:b]; kick = R["kick"][:, a:b]; new = (R["struct"] + R["dirn"])[:, a:b]
    nw = (b - a) // w
    def winstat(x, f):
        return np.stack([f(x[:, i * w:(i + 1) * w]) for i in range(nw)], 1)
    bgr = winstat(tex, lambda y: np.sqrt((y ** 2 / 2).mean(1))) + 1e-4
    M["_p1_new"] = np.median(winstat(new, lambda y: np.abs(y).max(1)) / bgr, 1)
    M["_p1_kick"] = np.median(winstat(kick, lambda y: np.abs(y).max(1)) / bgr, 1)
    env = A6.lp1(np.abs(R["kick"]) + R["tex"], 10.0)[:, a:b]; tin = A6.lp1(R["terrin"], 10.0)[:, a:b]
    def corr(x, y):
        x = x - x.mean(1, keepdims=True); y = y - y.mean(1, keepdims=True)
        return (x * y).sum(1) / np.sqrt((x * x).sum(1) * (y * y).sum(1) + 1e-12)
    M["_p2"] = corr(env, tin)
    M["_p3"] = (kick ** 2).mean(1) / ((kick ** 2).mean(1) + (tex ** 2 / 2).mean(1) + 1e-12)
    M["_vibrms"] = np.sqrt((tex ** 2 / 2 + kick ** 2).mean(1))
    return M


ABS = ["A1", "A3", "A4", "A5"]
REG = ["C2R", "C4R", "C6R", "C7R"]


def judge(S, M, MC):
    n = S.n; road = S.surf == "road"
    centers = np.array([CLASSES[c]["center"] > 0 for c in S.cls]); ret = ~S.held; rc = ret & centers
    th0 = np.abs(S.th0)
    J = {}; A = {}; V = {}
    J["A1"] = M["S1"]; A["A1"] = np.ones(n, bool); V["A1"] = None
    J["A3"] = M["_band_post"] <= 0.5 * M["_band_pre"] + 0.5; A["A3"] = np.ones(n, bool); V["A3"] = M["_band_post"]
    J["A4"] = M["_held_p95"] <= np.where(road, 2.0, 5.0); A["A4"] = S.held.copy(); V["A4"] = M["_held_p95"]
    J["A5"] = (M["_maxabs"] <= th0 + 5.0) & (centers | (M["_drift5"] <= 5.0)); A["A5"] = ret; V["A5"] = M["_maxabs"] + M["_drift5"]
    J["C2R"] = M["_rest"] <= MC["_rest"] + np.where(road, 3.0, 6.0); A["C2R"] = rc
    J["C4R"] = M["_t25"] <= 1.5 * MC["_t25"] + 0.3; A["C4R"] = rc & np.isfinite(MC["_t25"])
    J["C6R"] = M["_dev_back"] <= np.where(road, 3.0, 8.0); A["C6R"] = rc
    J["C7R"] = (M["_over"] <= MC["_over"] + 3.0) & (M["_cross"] <= 2); A["C7R"] = rc
    return J, A, V


def tally(S, JA, JC, M, MC):
    J, A, V = JA; Jc, _, Vc = JC
    out = {}
    for cl in CLASS_NAMES + ["ALL"]:
        m = np.ones(S.n, bool) if cl == "ALL" else (S.cls == cl)
        r = dict(N=int(m.sum()))
        new_abs = np.zeros(S.n, bool)
        for k in ABS:
            app = A[k] & m
            fa = app & ~J[k]; fc = app & ~Jc[k]
            worse = fc & fa & (V[k] > Vc[k] + 1e-9) if V[k] is not None else np.zeros(S.n, bool)
            nn = (fa & ~fc) | worse
            new_abs |= nn
            r[k] = dict(n=int(app.sum()), adv_fail=int(fa.sum()), classic_fail=int(fc.sum()), new=int(nn.sum()))
        reg_any = np.zeros(S.n, bool)
        for k in REG:
            app = A[k] & m
            wc = app & ~J[k] & Jc[k]
            reg_any |= wc
            r[k] = dict(n=int(app.sum()), wc=int(wc.sum()), classic_fail=int((app & ~Jc[k]).sum()))
        r["new_abs"] = int(new_abs.sum()); r["reg_wc"] = int(reg_any.sum())
        r["p1_new"] = float(np.median(M["_p1_new"][m])); r["p1_classic_kick"] = float(np.median(MC["_p1_kick"][m]))
        r["p1_adv_kick"] = float(np.median(M["_p1_kick"][m]))
        r["p2_adv"] = float(np.nanmedian(M["_p2"][m])); r["p2_classic"] = float(np.nanmedian(MC["_p2"][m]))
        r["p3_adv"] = float(np.median(M["_p3"][m])); r["p3_classic"] = float(np.median(MC["_p3"][m]))
        r["budget"] = float(M["_vibrms"][m].mean() / max(MC["_vibrms"][m].mean(), 1e-9))
        r["rest_adv"] = float(np.mean(M["_rest"][m & (~S.held)])) if (m & ~S.held).any() else float("nan")
        r["rest_classic"] = float(np.mean(MC["_rest"][m & (~S.held)])) if (m & ~S.held).any() else float("nan")
        r["stops_adv"] = float(np.mean(M["_L_stop"][m & (~S.held)])) if (m & ~S.held).any() else float("nan")
        r["stops_classic"] = float(np.mean(MC["_L_stop"][m & (~S.held)])) if (m & ~S.held).any() else float("nan")
        out[cl] = r
    return out


def noise_baseline(S, MC, JC, seeds=(999, 4242)):
    """Classic vs Classic with other texture seeds: per class counts and largest 'worse' differences (R7a)."""
    base = {c: dict(new_abs=0, reg_wc=0) for c in CLASS_NAMES}; worst = {k: 0.0 for k in ABS}
    for sd in seeds:
        R2 = simulate(S, "classic", seed=sd); M2 = evaluate(S, R2); J2 = judge(S, M2, MC); T = tally(S, J2, JC, M2, MC)
        for c in CLASS_NAMES:
            base[c]["new_abs"] = max(base[c]["new_abs"], T[c]["new_abs"]); base[c]["reg_wc"] = max(base[c]["reg_wc"], T[c]["reg_wc"])
        J, A, V = J2; Jc, _, Vc = JC
        for k in ABS:
            if V[k] is None: continue
            m = A[k] & ~J[k] & ~Jc[k]
            if m.any(): worst[k] = max(worst[k], float((V[k] - Vc[k])[m].max()))
    return dict(per_class=base, worst=worst)


def max_worse(S, JA, JC):
    J, A, V = JA; Jc, _, Vc = JC; out = {}
    for k in ABS:
        if V[k] is None: out[k] = 0.0; continue
        m = A[k] & ~J[k] & ~Jc[k]
        out[k] = float((V[k] - Vc[k])[m].max()) if m.any() else 0.0
    return out


def eligible_r7a(T, mw, NB):
    for c in CLASS_NAMES:
        r = T[c]; b = NB["per_class"][c]
        if r["new_abs"] > b["new_abs"] or r["reg_wc"] > b["reg_wc"] or r["budget"] > 1.01:
            return False
    for k, v_ in mw.items():
        if v_ > 2 * NB["worst"].get(k, 0.0) + 1e-9:
            return False
    return True


def vmetrics(S, R, RC):
    """R9 V1-V3 on class hydroT (released and held scenarios together)."""
    out = {}
    a, b = idx(1.5), idx(6.0)
    def vib(X):
        return np.sqrt((X["tex"][:, a:b] ** 2 / 2 + X["kick"][:, a:b] ** 2).mean(1))
    va, vc = vib(R), vib(RC)
    w = int(0.5 * FS); nw = (b - a) // w
    def medpeak(x):
        return np.median(np.stack([np.abs(x[:, i * w:(i + 1) * w]).max(1) for i in range(nw)], 1), 1)
    newp = medpeak((R["struct"] + R["dirn"])[:, a:b]); clp = medpeak(RC["kick"][:, a:b])
    h = S.cls == "hydroT"
    for sf in ("field", "road"):
        m = h & (S.surf == sf)
        out[f"v1_{sf}"] = float(va[m].mean() / max(vc[m].mean(), 1e-9)) if m.any() else float("nan")
    m = h & (S.surf == "field")
    out["v2_new_peak_Nm"] = float(np.median(newp[m])); out["v2_classic_bump_peak_Nm"] = float(np.median(clp[m]))
    mf, mr = h & (S.surf == "field"), h & (S.surf == "road")
    out["v3_adv_field_road"] = float(va[mf].mean() / max(va[mr].mean(), 1e-9)); out["v3_classic_field_road"] = float(vc[mf].mean() / max(vc[mr].mean(), 1e-9))
    out["ok"] = bool(0.8 <= out["v1_field"] <= 1.0 and 0.8 <= out["v1_road"] <= 1.0
                     and out["v2_new_peak_Nm"] >= 1.5 * out["v2_classic_bump_peak_Nm"]
                     and out["v3_adv_field_road"] >= 0.8 * out["v3_classic_field_road"])
    return out


def eligible_r9(T, mw, NB, V):
    """R7a safety / regression (no budget cap: V1 replaces it) and V1-V3."""
    for c in CLASS_NAMES:
        r = T[c]; b = NB["per_class"][c]
        if r["new_abs"] > b["new_abs"] or r["reg_wc"] > b["reg_wc"]:
            return False
    for k, v_ in mw.items():
        if v_ > 2 * NB["worst"].get(k, 0.0) + 1e-9:
            return False
    return V["ok"]


GRID9 = [dict(mech="keep", kd=0.0, bg=1.0, ks=0.1, bg_n=bg, ks_n=ks, duck=d, hp_c=6.0, only_noncenter=True)
         for bg in (0.3, 0.45, 0.6, 0.75, 0.9) for ks in (0.5, 0.8, 1.1, 1.4, 1.8) for d in (0.3, 0.6)]


def eligible(T):
    for cl in CLASS_NAMES:
        r = T[cl]
        if r["new_abs"] > 0 or r["reg_wc"] > 0.02 * r["N"] or r["budget"] > 1.01:
            return False
    return True


GRID = []
for hp_c in (6.0, 10.0):
    for bg in (1.0, 0.75, 0.5, 0.35):
        for ks in (0.2, 0.35, 0.5, 0.7):
            for kd in (0.0, 0.2, 0.4):
                for duck in (0.0, 0.5):
                    GRID.append(dict(hp_c=hp_c, bg=bg, ks=ks, kd=kd, duck=duck))


def run(S, Ps, label, log):
    t0 = time.time()
    RC = simulate(S, "classic"); MC = evaluate(S, RC); JC = judge(S, MC, MC)
    log(f"[{label}] classic {time.time()-t0:.0f}s N={S.n}")
    out = []
    for i, P in enumerate(Ps):
        RA = simulate(S, "adv", P); MA = evaluate(S, RA); JA = judge(S, MA, MC)
        T = tally(S, JA, JC, MA, MC)
        out.append(dict(P=P, T=T))
        h = T["hydroT"]
        log(f"[{label}] {i+1}/{len(Ps)} {P} elig={eligible(T)} newabs={T['ALL']['new_abs']} reg={[T[c]['reg_wc'] for c in CLASS_NAMES]} "
            f"bud={max(T[c]['budget'] for c in CLASS_NAMES):.2f} p1hydro={h['p1_new']:.2f} p2hydro={h['p2_adv']:.2f}")
    return out, tally(S, JC, JC, MC, MC)


GRID2 = []
for mech, kd in (("keep", 0.0), ("replace", 0.3)):
    for bg in (1.0, 0.9):
        for ks in (0.1, 0.2, 0.3):
            for bg_n in (0.6, 0.35, 0.15):
                for ks_n in (0.2, 0.35, 0.5):
                    GRID2.append(dict(mech=mech, kd=kd, bg=bg, ks=ks, bg_n=bg_n, ks_n=ks_n, duck=0.5, hp_c=6.0))


def main():
    import argparse
    ap = argparse.ArgumentParser(); ap.add_argument("--stage", default="train"); a = ap.parse_args()
    logf = open(os.path.join(OUT, "r7.log"), "a", encoding="utf-8")
    def log(s):
        print(s, flush=True); logf.write(s + "\n"); logf.flush()
    if a.stage == "train":
        log(f"=== R7 train {time.strftime('%Y-%m-%d %H:%M')}")
        S = make_scenarios(600, 7001, "train")
        res, ct = run(S, GRID, "train", log)
        json.dump(dict(N=600, classic=ct, results=res), open(os.path.join(OUT, "r7-train.json"), "w"), indent=1, default=float)
    if a.stage == "train2":
        log(f"=== R7 train2 (class-split) {time.strftime('%Y-%m-%d %H:%M')}")
        S = make_scenarios(600, 7001, "train")
        RC = simulate(S, "classic"); MC = evaluate(S, RC); JC = judge(S, MC, MC)
        NB = noise_baseline(S, MC, JC)
        log(f"noise baseline: {NB}")
        res = []
        for i, P in enumerate(GRID2):
            RA = simulate(S, "adv", P); MA = evaluate(S, RA); JA = judge(S, MA, MC)
            T = tally(S, JA, JC, MA, MC); mw = max_worse(S, JA, JC)
            res.append(dict(P=P, T=T, mw=mw, lit=eligible(T), r7a=eligible_r7a(T, mw, NB)))
            log(f"[train2] {i+1}/{len(GRID2)} {P} lit={res[-1]['lit']} r7a={res[-1]['r7a']} newabs={[T[c]['new_abs'] for c in CLASS_NAMES]} "
                f"reg={[T[c]['reg_wc'] for c in CLASS_NAMES]} bud={max(T[c]['budget'] for c in CLASS_NAMES):.2f} p1h={T['hydroT']['p1_new']:.2f}")
        json.dump(dict(N=600, NB=NB, classic=tally(S, JC, JC, MC, MC), results=res), open(os.path.join(OUT, "r7-train2.json"), "w"), indent=1, default=float)
    if a.stage == "validate2":
        D = json.load(open(os.path.join(OUT, "r7-train2.json")))
        el = [r for r in D["results"] if r["r7a"]]
        log(f"R7a-eligible on train: {len(el)} of {len(D['results'])}; literal: {sum(1 for r in D['results'] if r['lit'])}")
        el.sort(key=lambda r: -r["T"]["hydroT"]["p1_new"])
        sets = (("holdout", make_scenarios(1200, 7919, "holdout")), ("csldd", make_scenarios(300, 8237, "holdout", bases=["csldd8"])))
        base = {}
        for name, S in sets:
            RC = simulate(S, "classic"); MC = evaluate(S, RC); JC = judge(S, MC, MC)
            base[name] = (S, MC, JC, noise_baseline(S, MC, JC))
            log(f"[{name}] noise baseline {base[name][3]}")
        final = dict(tried=[], chosen=None)
        for r in el[:3]:
            e = dict(P=r["P"], train=r["T"], train_mw=r["mw"])
            ok_all = True
            for name, _ in sets:
                S, MC, JC, NB = base[name]
                RA = simulate(S, "adv", r["P"]); MA = evaluate(S, RA); JA = judge(S, MA, MC)
                T = tally(S, JA, JC, MA, MC); mw = max_worse(S, JA, JC)
                lit, r7a = eligible(T), eligible_r7a(T, mw, NB)
                e[name] = dict(T=T, mw=mw, NB=NB, literal=lit, r7a=r7a, classic=tally(S, JC, JC, MC, MC))
                ok_all = ok_all and r7a
                log(f"candidate {r['P']} [{name}] literal {'PASS' if lit else 'FAIL'} R7a {'PASS' if r7a else 'FAIL'} "
                    f"newabs={[T[c]['new_abs'] for c in CLASS_NAMES]} reg={[T[c]['reg_wc'] for c in CLASS_NAMES]} mw={mw}")
            e["passed_r7a"] = ok_all
            final["tried"].append(e)
            if ok_all:
                final["chosen"] = e; break
        json.dump(final, open(os.path.join(OUT, "r7-final.json"), "w"), indent=1, default=float)
    if a.stage == "r8":
        P = dict(mech="keep", kd=0.0, bg=1.0, ks=0.1, bg_n=0.15, ks_n=0.5, duck=0.5, hp_c=6.0, only_noncenter=True)
        log(f"=== R8 (single hypothesis, R7a approved by the owner) {P}")
        out = dict(P=P)
        for name, S in (("holdout3", make_scenarios(1200, 9601, "holdout")), ("csldd3", make_scenarios(300, 9733, "holdout", bases=["csldd8"]))):
            RC = simulate(S, "classic"); MC = evaluate(S, RC); JC = judge(S, MC, MC); NB = noise_baseline(S, MC, JC)
            RA = simulate(S, "adv", P); MA = evaluate(S, RA); JA = judge(S, MA, MC)
            T = tally(S, JA, JC, MA, MC); mw = max_worse(S, JA, JC)
            lit, r7a = eligible(T), eligible_r7a(T, mw, NB)
            out[name] = dict(T=T, mw=mw, NB=NB, literal=lit, r7a=r7a)
            log(f"[{name}] literal {'PASS' if lit else 'FAIL'} R7a {'PASS' if r7a else 'FAIL'} newabs={[T[c]['new_abs'] for c in CLASS_NAMES]} "
                f"noise={[NB['per_class'][c]['new_abs'] for c in CLASS_NAMES]} reg={[T[c]['reg_wc'] for c in CLASS_NAMES]} "
                f"noise_reg={[NB['per_class'][c]['reg_wc'] for c in CLASS_NAMES]} mw={mw} worst={NB['worst']}")
        json.dump(out, open(os.path.join(OUT, "r8-validate.json"), "w"), indent=1, default=float)
    if a.stage in ("r9", "r9val"):
        def mk(nn, seed, part, bases=None):
            S = make_scenarios(nn, seed, part, bases=bases, classes=None)
            S.r9 = True
            # more hydrostatic field / road scenarios: half of the hydroT scenarios on field, a third on road
            hi = np.where(S.cls == "hydroT")[0]
            S.surf[hi[: len(hi) // 2]] = "field"; S.surf[hi[len(hi) // 2: len(hi) // 2 + len(hi) // 3]] = "road"
            return S
        def evalset(S, Ps, label):
            RC = simulate(S, "classic"); MC = evaluate(S, RC); JC = judge(S, MC, MC); NB = noise_baseline(S, MC, JC)
            log(f"[{label}] noise {NB}")
            res = []
            for i, P in enumerate(Ps):
                RA = simulate(S, "adv", P); MA = evaluate(S, RA); JA = judge(S, MA, MC)
                T = tally(S, JA, JC, MA, MC); mw = max_worse(S, JA, JC); V = vmetrics(S, RA, RC)
                e = eligible_r9(T, mw, NB, V)
                res.append(dict(P=P, T=T, mw=mw, V=V, NB=NB, ok=e))
                log(f"[{label}] {i+1}/{len(Ps)} bg_n={P['bg_n']} ks_n={P['ks_n']} duck={P['duck']} ok={e} newabs={[T[c]['new_abs'] for c in CLASS_NAMES]} "
                    f"reg={[T[c]['reg_wc'] for c in CLASS_NAMES]} V1 {V['v1_field']:.2f}/{V['v1_road']:.2f} V2 {V['v2_new_peak_Nm']:.3f} vs {V['v2_classic_bump_peak_Nm']:.3f} "
                    f"V3 {V['v3_adv_field_road']:.2f} vs {V['v3_classic_field_road']:.2f}")
            return res
        if a.stage == "r9":
            log(f"=== R9 train {time.strftime('%Y-%m-%d %H:%M')}")
            res = evalset(mk(600, 9101, "train"), GRID9, "r9train")
            json.dump(res, open(os.path.join(OUT, "r9-train.json"), "w"), indent=1, default=float)
        else:
            res = json.load(open(os.path.join(OUT, "r9-train.json")))
            el = sorted([r for r in res if r["ok"]], key=lambda r: -r["V"]["v2_new_peak_Nm"])
            log(f"R9 eligible on train: {len(el)} of {len(res)}")
            final = dict(tried=[], chosen=None)
            for r in el[:3]:
                h = evalset(mk(1200, 9311, "holdout"), [r["P"]], "r9holdout")[0]
                c = evalset(mk(300, 9433, "holdout", bases=["csldd8"]), [r["P"]], "r9csldd")[0]
                e = dict(P=r["P"], train=r, holdout=h, csldd=c, passed=bool(h["ok"] and c["ok"]))
                final["tried"].append(e)
                log(f"R9 candidate {r['P']}: holdout {'PASS' if h['ok'] else 'FAIL'} csldd {'PASS' if c['ok'] else 'FAIL'}")
                if e["passed"]:
                    final["chosen"] = e; break
            json.dump(final, open(os.path.join(OUT, "r9-final.json"), "w"), indent=1, default=float)
    if a.stage == "validate":
        D = json.load(open(os.path.join(OUT, "r7-train.json")))
        el = [r for r in D["results"] if eligible(r["T"])]
        log(f"eligible on train: {len(el)} of {len(D['results'])}")
        el.sort(key=lambda r: -r["T"]["hydroT"]["p1_new"])
        hold = make_scenarios(1200, 7919, "holdout"); csl = make_scenarios(300, 8237, "holdout", bases=["csldd8"])
        final = dict(tried=[], chosen=None)
        for r in el[:3]:
            rh, ch = run(hold, [r["P"]], "holdout", log); rc, cc = run(csl, [r["P"]], "csldd", log)
            okh, okc = eligible(rh[0]["T"]), eligible(rc[0]["T"])
            log(f"candidate {r['P']}: holdout {'PASS' if okh else 'FAIL'} csldd {'PASS' if okc else 'FAIL'}")
            e = dict(P=r["P"], train=r["T"], holdout=rh[0]["T"], csldd=rc[0]["T"], classic_holdout=ch, classic_csldd=cc, passed=bool(okh and okc))
            final["tried"].append(e)
            if okh and okc:
                final["chosen"] = e; break
        json.dump(final, open(os.path.join(OUT, "r7-final.json"), "w"), indent=1, default=float)


if __name__ == "__main__":
    main()
