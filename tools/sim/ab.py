# A/B: centragem 0.17 (mola + regulador) vs modelo fisico (torque de autoalinhamento).
# Volante simulado (inercia 0,35, amortecimento e atrito da base variaveis) + veiculo com guinada atrasada.
# NAO e um teste de hardware.
import math, sys
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from port17 import M as OldMapper, target as old_target
DEG = 540.0; G = 9.81
def cl(v, a, b): return a if v < a else b if v > b else v
def tomag(nm, peak=8): return int(min(1e4, round(max(nm, 0) / peak * 1e4)))

# ---------- novo modelo (espelho exato do C#) ----------
TRAIL_MECH, TRAIL_PNEU, JACK, REF_TAU, REF_FRONT = 0.03, 0.05, 0.04, 0.183, 6.0
class SelfAligning:
    def __init__(s, share, L, dmax): s.share, s.L, s.dmax, s.ayM = share, L, dmax, 0.0
    def torque(s, v, pos, yaw, massT, grip, ncap, dt):
        d = min(abs(pos) * s.dmax, 1.2); vv = abs(v)
        ayK = vv * vv * math.tan(d) / s.L
        mu = max(0.2, 0.8 * grip) * G
        if yaw is not None: s.ayM += (vv * abs(yaw) - s.ayM) * cl(dt / 0.05, 0, 1)
        else: s.ayM = ayK
        ay = min(ayK, s.ayM, mu); u = ay / mu
        trail = TRAIL_MECH + TRAIL_PNEU * (1 - u)
        roll = cl((vv - 0.3) / 1.2, 0, 1)
        tau = ay * trail + G * JACK * math.sin(d) * roll
        x = tau / REF_TAU * math.sqrt(cl(massT * s.share / REF_FRONT, 0.2, 3))
        return ncap * math.tanh(x)

ZETA = 0.7
def _stiff(s, v, massT, grip, ncap):
    p = 90.0 / 540.0; vv = abs(v); d = p * s.dmax
    ay = vv * vv * math.tan(d) / s.L; mu = max(0.2, 0.8 * grip) * G; u = min(1, ay / mu)
    tau = ay * (TRAIL_MECH + TRAIL_PNEU * (1 - u)) + G * JACK * math.sin(d) * cl((vv - 0.3) / 1.2, 0, 1)
    return ncap * math.tanh(tau / REF_TAU * math.sqrt(cl(massT * s.share / REF_FRONT, 0.2, 3))) / p
SelfAligning.stiff = _stiff
def new_map(Tc, pos, coef):
    x = cl(pos, -1, 1) * 1e4; ax = abs(x)
    want = tomag(Tc) * math.tanh(ax / 60.0)
    if ax < 1: return 0, tomag(Tc)
    sg = 1 if x > 0 else -1
    return int(round(cl(x - sg * want * 1e4 / coef, -1e4, 1e4))), tomag(Tc)

# ---------- engine 0.17 (DD) ----------
def old_spring(v, massT, center, maxnm=3, ref=30, grip=1.0):
    vRef = max(1, ref / 3.6); vn = cl(v / vRef, 0, 1)
    massF = cl(math.sqrt(massT / 8), 0.6, 1.5)
    speedF = math.pow(cl((v - 0.4) / vRef, 0, 1), 0.5)
    stiffF = math.sqrt(cl((v - 0.4) / (0.3 * vRef), 0, 1))
    return maxnm * center * 0.65 * speedF * math.sqrt(massF) * grip, cl((0.5 + 0.4 * vn) * stiffF, 0, 1)

def damper_app(v, maxnm=3, damping=0.08, ref=30):
    vn = cl(v / max(1, ref / 3.6), 0, 1)
    return maxnm * damping * (0.3 + 0.7 * vn) * 0.3, cl(damping * (0.3 + 0.5 * vn), 0, 1) * 0.3

# ---------- cenario ----------
class Veh:
    def __init__(s, name, massT, L, share, dmax, tau, kus):
        s.name, s.m, s.L, s.share, s.dmax, s.tau, s.kus = name, massT, L, share, dmax, tau, kus
        s.r = 0.0
    def step(s, v, pos, grip, dt):
        d = pos * s.dmax
        rss = v * math.tan(d) / s.L / (1 + s.kus * v * v)
        rmax = 0.8 * grip * G / max(v, 0.5)
        rss = cl(rss, -rmax, rmax)
        s.r += (rss - s.r) * cl(dt / s.tau, 0, 1)
        return s.r

FH16 = ('FH16 15 t', 15.0, 4.6, 0.33, 0.6, 0.45, 0.0025)
ROAD = ('camiao estrada 30 t', 30.0, 5.0, 0.28, 0.55, 0.55, 0.003)
TRACT = ('trator 8 t', 8.1, 2.8, 0.42, 0.7, 0.3, 0.002)

def run(model, vehp, kmh, start_deg, base, center=0.45, hold=None, T=10.0, grip=1.0, hydro=False):
    """hold: None = volante largado em start_deg; ('turn', degs) = condutor roda a velocidade fixa (mede resistencia)."""
    veh = Veh(*vehp); v = kmh / 3.6
    Dm, st = base
    pos = start_deg / DEG; vel = 0.0; t = 0; dt = 1e-3; nxt = 0; app = 1 / 60
    # o veiculo ja esta em curva estabilizada com este angulo
    for _ in range(3000): veh.step(v, pos, grip, dt)
    om = OldMapper(); sa = SelfAligning(vehp[3], vehp[2], vehp[4])
    coef = sat = off = 0; dc = ds = 0; lastSpring = None
    log = []; tin = -1; over = 0; stops = 0; moving = False; zc = 0; lastsign = 1 if pos > 0 else -1
    torques = []; accs = []; lastvel = 0
    cf = 0.0 if hydro else 1.0
    while t < T:
        r = veh.step(v, pos, grip, dt)
        if t >= nxt:
            sn, sk = old_spring(v, vehp[1], center, grip=grip)
            sn *= cf; sk *= cf
            dN, dK = damper_app(v)
            if hydro: dN += 3 * 0.1 * 0.6 * 1.0; dK += 0.1 * 0.8
            if model=='old':
                coef = int(min(1e4, int(1e4 * sk)))
                req = sn
            else:
                ncap = 3 * center / math.tanh(1.0) * cf
                req = sa.torque(v, pos, r, vehp[1], grip, ncap, app)
                k = sa.stiff(v, vehp[1], grip, ncap)
                ch = 2 * ZETA * math.sqrt(k * 0.35)
                hydK = min(1.0, ch / 7.5); hydN = min(ncap, ch * 0.4)
                coef = int(min(1e4, int(1e4 * sk))) if sk > 0 else 0
            # limite de variacao 2,4 Nm/s (misturador)
            if lastSpring is not None and abs(req - lastSpring) > 2.4 * app: req = lastSpring + math.copysign(2.4 * app, req - lastSpring)
            lastSpring = req
            dc = int(1e4 * dK); ds = tomag(dN)
            if model.startswith('new'): dc = max(dc, int(1e4 * hydK)); ds = max(ds, tomag(hydN))
            if coef < 200 or req <= 0: off, sat = 0, 0
            elif model=='old':
                off, sat = om.shape(coef, tomag(req), pos, tomag(3), old_target(kmh, vehp[1], 1, abs(pos)), 0, tomag(1.0), app)
                if om.ed > 0: dc = max(dc, int(4000 * om.ed)); ds = max(ds, tomag(0.6 * om.ed))
            else:
                off, sat = new_map(req, pos, coef)
            nxt += app
        f = coef / 1e4 * (off - pos * 1e4); f = max(-sat, min(sat, f)) / 1e4 * 8
        dmp = min(ds / 1e4 * 8, abs(dc / 1e4 * 7.5 * vel)); f -= math.copysign(dmp, vel) if vel else 0
        tq = max(-8, min(8, f)); torques.append(tq)
        if hold is not None:
            vel = math.radians(0) + hold / DEG; pos += vel * dt
        else:
            if st > 0 and abs(vel) < 1e-3 and abs(tq) < st: vel = 0
            else:
                fr = math.copysign(0.7 * st, vel) if abs(vel) > 1e-4 else 0
                vel += (tq - Dm * vel - fr) / 0.35 * dt
                pos += vel * dt
        accs.append((vel - lastvel) / dt * DEG); lastvel = vel
        sd = abs(vel) * DEG; ad = abs(pos) * DEG
        if hold is None:
            if sd > 10: moving = True
            elif moving and sd < 3 and ad > 5 and tin < 0: stops += 1; moving = False
            if tin < 0 and ad < 2: tin = t
            if tin >= 0: over = max(over, -math.copysign(1, start_deg) * pos * DEG)
            sg = 1 if pos > 0 else -1
            if sg != lastsign and ad > 0.5: zc += 1; lastsign = sg
        t += dt
    dT = [abs(torques[i + 1] - torques[i]) / dt for i in range(0, len(torques) - 1, 17)]
    return dict(t=tin, over=over, end=pos * DEG, stops=stops, zc=zc, tq0=torques[50], tqmax=max(abs(x) for x in torques),
                tqrate=max(dT) if dT else 0, accmax=max(abs(a) for a in accs[100:]) if len(accs) > 100 else 0,
                hold_tq=sum(abs(x) for x in torques[-2000:]) / 2000)

BASES = {'medida no FH16 (NDP+atrito ~0,3 Nm)': (0.9, 0.30), 'NDP alto, sem atrito': (3.8, 0.0), 'quase sem resistencia': (0.4, 0.05)}
if __name__ == '__main__':
    center = float(sys.argv[1]) if len(sys.argv) > 1 else 0.45
    print("Center", center)
    for bn, base in BASES.items():
        print("== base:", bn)
        for vehp, kmh, deg in ((FH16, 10, 300), (FH16, 30, 300), (FH16, 50, 150), (ROAD, 80, 40), (TRACT, 15, 200), (TRACT, 30, 90)):
            a = run('old', vehp, kmh, deg, base, center); b = run('new', vehp, kmh, deg, base, center)
            fm = lambda d: "t %5.2fs over %4.1f end %5.1f paragens %d cruz %d Tini %.2f Tmax %.2f dT/dt %4.1f" % (d['t'], d['over'], d['end'], d['stops'], d['zc'], abs(d['tq0']), d['tqmax'], d['tqrate'])
            print("  %-20s %3d km/h %3d deg\n     0.17: %s\n     novo: %s" % (vehp[0], kmh, deg, fm(a), fm(b)))
