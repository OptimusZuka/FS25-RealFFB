"""Exact Python port of FfbMixer.Finish and DiConditionMapper.Map (the parts the simulators use), for the parity test
FfbTests 'adv: mixer + adapter parity'. Run: python tools/sim/mixmap.py  -> prints C# test vectors.
Rounding follows .NET: Math.Round = banker's rounding; (int) casts truncate toward zero."""
import math


def net_round(x):
    # Math.Round(double) default: MidpointRounding.ToEven (Python's round does the same on floats)
    return float(round(x))


def trunc(x):
    return int(math.trunc(x))


class Settings:
    def __init__(self, base_nm=8.0, max_nm=3.0, gear=False, newc=False, scale=1.0, vendor=100.0, sign_known=True, sign=1):
        self.BaseNm = base_nm; self.MaxNm = max_nm; self.GearDriven = gear; self.NewCentering = newc; self.ForceScale = scale
        self.VendorFfPercent = vendor; self.sign_known = sign_known; self.sign = sign; self.HwPeakNm = 0.0
        self.ProbeFrictionNm = float("nan")

    @property
    def PeakNm(self):
        return min(self.BaseNm, self.HwPeakNm) if self.HwPeakNm > 0 else min(self.BaseNm, 40.0)

    @property
    def ForceCapNm(self):
        return min(self.MaxNm, self.PeakNm)

    @property
    def EffectivePeakNm(self):
        return max(0.5, self.PeakNm * max(10, min(100, self.VendorFfPercent)) / 100.0)

    def ToMag(self, nm):
        cap = self.ForceCapNm
        if nm < 0: nm = 0
        if nm > cap: nm = cap
        return trunc(min(10000, net_round(nm / self.EffectivePeakNm * 10000.0)))

    def ToSignedMag(self, nm):
        m = self.ToMag(abs(nm))
        return -m if nm < 0 else m


def mixer_finish(r, s, dt, last_spring, reserve=0.0):
    """r: dict of ForceRequest fields. Returns (dict, new last_spring). Mirrors FfbMixer.Finish."""
    o = dict(r)
    gain = o["Gain"]
    scale = max(0.25, min(4.0, s.ForceScale))
    for k in ("SpringNm", "DamperNm", "FrictionNm", "BumpNm", "TextureNm", "EngineNm"):
        o[k] *= scale
    for k in ("SpringNm", "DamperNm", "FrictionNm", "BumpNm", "TextureNm"):
        o[k] *= gain
    steerTot = o["SpringNm"] + o["FrictionNm"]
    if steerTot > s.MaxNm and steerTot > 0:
        k = s.MaxNm / steerTot
        o["SpringNm"] *= k; o["FrictionNm"] *= k; steerTot = s.MaxNm
    room = max(0.25 * s.MaxNm, s.MaxNm - steerTot)
    fx = abs(o["BumpNm"]) + o["TextureNm"]
    if fx > room and fx > 0:
        k = room / fx
        o["BumpNm"] *= k; o["TextureNm"] *= k
    if o["DamperNm"] > s.MaxNm: o["DamperNm"] = s.MaxNm
    cap = s.ForceCapNm
    capf = lambda nm: 0.0 if nm < 0 else (cap if nm > cap else nm)
    o["SpringNm"] = capf(o["SpringNm"])
    maxStep = 0.3 * s.PeakNm * max(0.002, dt)
    if not math.isnan(last_spring) and abs(o["SpringNm"] - last_spring) > maxStep:
        o["SpringNm"] = last_spring + math.copysign(1.0, o["SpringNm"] - last_spring) * maxStep
    last_spring = o["SpringNm"]
    o["DamperNm"] = capf(o["DamperNm"]); o["FrictionNm"] = capf(o["FrictionNm"]); o["TextureNm"] = capf(o["TextureNm"])
    o["EngineNm"] *= gain
    o["EngineNm"] = capf(o["EngineNm"])
    if o["BumpNm"] > cap: o["BumpNm"] = cap
    elif o["BumpNm"] < -cap: o["BumpNm"] = -cap
    hold = o["SpringNm"] + o["FrictionNm"]
    holdMax = 0.85 * cap
    if hold > holdMax and hold > 0:
        kh = holdMax / hold
        o["SpringNm"] *= kh; o["FrictionNm"] *= kh; hold = holdMax
    vib = o["EngineNm"] + o["TextureNm"] + abs(o["BumpNm"])
    vibRoom = max(0.0, cap - hold - max(0.0, reserve))
    if vib > vibRoom + 1e-9 and vib > 0:
        k = vibRoom / vib
        o["EngineNm"] *= k; o["TextureNm"] *= k; o["BumpNm"] *= k
    if gain <= 0:
        o["SpringK"] = 0; o["DamperK"] = 0
    o["SpringK"] = max(0, min(1, o["SpringK"])); o["DamperK"] = max(0, min(1, o["DamperK"]))
    o["SpringOffset"] = max(-1, min(1, o["SpringOffset"]))
    return o, last_spring


def aux_nm(s):
    return 0.16   # ProbeFrictionNm unknown -> AuxDefaultNm


def mapper(r, wheel_pos, s):
    """Mirrors DiConditionMapper.Map for the three branches (gear, 0.17.1 static, 0.18 NewCentering). Follow off."""
    o = {}
    cf = math.sqrt(8.0 / max(1.0, s.PeakNm))
    gm = min(2.0, cf * 1.5) if s.GearDriven else cf
    o["SpringCoef"] = trunc(min(10000, trunc(10000 * r["SpringK"]) * gm))
    o["SpringSat"] = s.ToMag(r["SpringNm"])
    o["SpringOffset"] = trunc(net_round(max(-1, min(1, r["SpringOffset"])) * 10000))
    o["DamperCoef"] = trunc(10000 * r["DamperK"])
    o["DamperSat"] = s.ToMag(r["DamperNm"])
    o["FrictionCoef"] = o["FrictionSat"] = s.ToMag(r["FrictionNm"])
    sign = -1 if (s.sign_known and s.sign < 0) else 1
    o["ConstMag"] = s.ToSignedMag(r["BumpNm"] * sign)
    o["SineMag"] = s.ToMag(r["TextureNm"])
    o["SinePeriodUs"] = trunc(1000000 / max(1.0, r["TextureHz"]))
    o["EngineMag"] = s.ToMag(r["EngineNm"])
    o["EnginePeriodUs"] = trunc(1000000 / max(1.0, r["EngineHz"]))
    o["AuxNm"] = 0.0
    ok = not (math.isnan(wheel_pos) or math.isinf(wheel_pos))
    if not s.GearDriven and not s.NewCentering and o["SpringCoef"] >= 200 and o["SpringSat"] > 0 and ok:
        o["SpringCoef"] = 10000
        x = max(-1, min(1, wheel_pos)) * 10000.0; ax = abs(x)
        want = o["SpringSat"] * math.tanh(ax / 150.0)
        sgn = (x > 0) - (x < 0)
        o["SpringOffset"] = 0 if ax < 1 else trunc(net_round(max(-10000, min(10000, x - sgn * want * 10000.0 / o["SpringCoef"]))))
        if ax < 556.0:
            o["DamperCoef"] = max(o["DamperCoef"], trunc(3000 * (1.0 - ax / 556.0)))
            o["DamperSat"] = max(o["DamperSat"], o["SpringSat"])
    elif not s.GearDriven and s.NewCentering and o["SpringSat"] > 0 and ok:
        o["SpringOffset"] = 0
        o["SpringCoef"] = trunc(min(10000.0, o["SpringSat"] * 10000.0 / (45.0 * 10000.0 / 540.0)))
        if o["SpringCoef"] < 1: o["SpringCoef"] = 1
        deg = max(-1, min(1, wheel_pos)) * 540.0
        aux = aux_nm(s) * max(0, min(1, r["SpringNm"] / 0.3))
        if aux > 0 and s.sign_known:
            tq = -aux * math.tanh(deg / 3.0)
            o["ConstMag"] = trunc(max(-10000, min(10000, o["ConstMag"] + s.ToSignedMag(tq * sign))))
            o["AuxNm"] = tq
        o["DamperCoef"] = max(o["DamperCoef"], 400)
        o["DamperSat"] = max(o["DamperSat"], o["SpringSat"])
    return o


CASES = [
    # name, settings kwargs, request, wheelPos, reserve
    ("dd static", dict(), dict(SpringNm=0.9, SpringK=0.8, DamperNm=0.3, DamperK=0.2, FrictionNm=0.1, BumpNm=-0.4, TextureNm=0.6, TextureHz=17, EngineNm=0.2, EngineHz=75), 0.15, 0.0),
    ("dd static big", dict(), dict(SpringNm=2.9, SpringK=1.0, DamperNm=3.5, DamperK=0.4, FrictionNm=0.3, BumpNm=1.8, TextureNm=1.2, TextureHz=23, EngineNm=0.5, EngineHz=60), -0.6, 0.0),
    ("dd newc", dict(newc=True), dict(SpringNm=0.7, SpringK=0.9, DamperNm=0.2, DamperK=0.1, FrictionNm=0.0, BumpNm=0.25, TextureNm=0.5, TextureHz=12, EngineNm=0.1, EngineHz=80), 0.004, 0.0),
    ("dd newc reserve", dict(newc=True), dict(SpringNm=1.9, SpringK=0.9, DamperNm=0.2, DamperK=0.1, FrictionNm=0.2, BumpNm=0.6, TextureNm=0.6, TextureHz=12, EngineNm=0.3, EngineHz=80), -0.002, 0.16),
    ("dd sign-", dict(sign=-1), dict(SpringNm=0.5, SpringK=0.7, DamperNm=0.1, DamperK=0.05, FrictionNm=0.0, BumpNm=0.33, TextureNm=0.2, TextureHz=40, EngineNm=0.0, EngineHz=40), 0.3, 0.0),
    ("gear", dict(base_nm=2.2, max_nm=2.2, gear=True), dict(SpringNm=0.8, SpringK=0.5, DamperNm=0.4, DamperK=0.3, FrictionNm=0.15, BumpNm=-0.2, TextureNm=0.3, TextureHz=9, EngineNm=0.15, EngineHz=30), 0.2, 0.0),
    ("vendor 50", dict(vendor=50), dict(SpringNm=1.2, SpringK=0.6, DamperNm=0.3, DamperK=0.2, FrictionNm=0.05, BumpNm=0.45, TextureNm=0.7, TextureHz=15, EngineNm=0.2, EngineHz=70), -0.05, 0.0),
]
FIELDS_MIX = ["SpringNm", "DamperNm", "FrictionNm", "BumpNm", "TextureNm", "EngineNm", "SpringK", "DamperK"]
FIELDS_MAP = ["SpringCoef", "SpringSat", "SpringOffset", "DamperCoef", "DamperSat", "FrictionSat", "ConstMag", "SineMag", "SinePeriodUs", "EngineMag", "EnginePeriodUs"]


def main():
    print("            // generated by tools/sim/mixmap.py")
    for name, sk, req, pos, res in CASES:
        s = Settings(**sk)
        r = dict(Gain=1.0, SpringOffset=0.0, **req)
        o, _ = mixer_finish(r, s, 0.005, o_last := float("nan"), res)
        m = mapper(o, pos, s)
        mix = ", ".join(repr(float(o[k])) for k in FIELDS_MIX)
        mp = ", ".join(str(int(m[k])) for k in FIELDS_MAP)
        print(f'            P("{name}", {sk.get("base_nm", 8.0)}, {sk.get("max_nm", 3.0)}, {str(sk.get("gear", False)).lower()}, '
              f'{str(sk.get("newc", False)).lower()}, {sk.get("vendor", 100.0)}, {sk.get("sign", 1)}, {res}, {pos},\n'
              f'              new double[] {{ {", ".join(repr(float(req[k])) for k in ["SpringNm","SpringK","DamperNm","DamperK","FrictionNm","BumpNm","TextureNm","TextureHz","EngineNm","EngineHz"])} }},\n'
              f'              new double[] {{ {mix} }},\n              new int[] {{ {mp} }});')


if __name__ == "__main__":
    main()
