// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.13 - adaptador "efeitos de condicao" (o modo de sempre, migrado 1:1 de FfbEngine.Finish).
//
// A base faz a centragem (spring), o amortecimento (damper) e o atrito (friction) ela propria, a ~1 kHz;
// a app atualiza os parametros a ~100 Hz. Pancadas = constant force; textura e motor = dois sine.
// Interface: DirectInput 8 (efeitos padrao; nos dispositivos HID PID o Windows traduz para o padrao USB PID).
// Referencias: Microsoft Docs, "DirectInput - Using Force Feedback" e "DICONDITION".
//
// Particularidades de dispositivo que vivem aqui (e nao na fisica):
//  - normalizacao da rigidez pelo torque de pico (as afinacoes foram feitas numa base de 8 Nm):
//    cf = sqrt(8 / pico); transmissao por engrenagens/correia: rigidez x1,5;
//  - centragem moldada (direct drive): o centro da mola desloca-se a cada ciclo para que, na posicao
//    atual, a mola faca sat * tanh(|x| / 0,08) (a mola DI linear dava pouca forca perto do centro);
//    a forca depende so da posicao, nunca da velocidade do volante (0.19.2: removido o resto do regulador da 0.16).
using System;

namespace FS25RealFFB
{
    internal sealed class DiConditionMapper
    {
        public const double TunedBaseNm = 8.0;
        public const double StaticShapeU = 150.0;    // 0.17.1: ~8 graus (unidades de eixo x10000)
        public const double CenterDampWidth = 556.0;  // 0.17.1b: ~30 graus
        public const int CenterDampCoef = 3000;
        // 0.18 candidate (see Map and docs/CENTERING-0.18.md)
        public const double MainSatDeg = 45.0;     // main spring reaches its force here (or later, DirectInput slope limit)
        public const double AuxDeg = 3.0;          // helper shape width (tanh)
        public const double AuxFullAtNm = 0.3;     // helper fades in with the centering force (none when parked)
        public const int CenterDamp = 400;         // minimum native damper while centering (was 1000: heavy when turning; the CSL DD brakes ~0.005 Nm per deg/s by itself, bench 01/12/2026)
        public const double AuxDefaultNm = 0.16;   // helper force when the base's friction was not measured
        public bool AuxActive { get; private set; }
        // helper force: a bit above the measured static friction when known, otherwise the CSL DD value; never > 0.22 Nm
        public static double AuxNm(Settings s)
        {
            double f = s.ProbeFrictionNm;
            if (!double.IsNaN(f) && f > 0 && s.ProbeDevice.Length > 0 && s.ProbeDevice == s.BaseDevice) return Clamp(1.15 * f, 0.06, 0.22);
            return AuxDefaultNm;
        }
        private const double WheelDeg = 540.0;          // graus por unidade de eixo (base a 1080 graus)

        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
        private static bool Ok(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        public FfbOutput Map(ForceRequest r, double wheelPos, double dt, Settings s)
        {
            FfbOutput o = new FfbOutput();
            o.CopyInfo(r);
            double cf = Math.Sqrt(TunedBaseNm / Math.Max(1.0, s.PeakNm));
            // 0.15.1: em volantes de engrenagens o multiplicador total fica limitado a 2x. Com o pico certo
            // (G27 2,5 Nm) sqrt(8/2,5)*1,5 dava ~2,7x: uma mola tao dura que vibrava/batia no centro.
            double gm = s.GearDriven ? Math.Min(2.0, cf * 1.5) : cf;
            o.SpringCoef = (int)Math.Min(10000, (int)(10000 * r.SpringK) * gm);
            o.SpringSat = s.ToMag(r.SpringNm);
            o.SpringOffset = Ok(r.SpringOffset) ? (int)Math.Round(Clamp(r.SpringOffset, -1, 1) * 10000) : 0;
            o.DamperCoef = (int)(10000 * r.DamperK);
            o.DamperSat = s.ToMag(r.DamperNm);
            o.FrictionCoef = o.FrictionSat = s.ToMag(r.FrictionNm);
            o.ConstMag = s.ToSignedMag(r.BumpNm * s.ConstSignFor(s.BaseDevice));   // 0.18: measured force sign, as in DiTorqueAdapter
            o.SineMag = s.ToMag(r.TextureNm);
            o.SinePeriodUs = (int)(1000000 / Math.Max(1.0, r.TextureHz));
            o.EngineMag = s.ToMag(r.EngineNm);
            o.EnginePeriodUs = (int)(1000000 / Math.Max(1.0, r.EngineHz));
            AuxActive = false;
            if (!s.GearDriven && !r.Follow && !s.NewCentering && o.SpringCoef >= 200 && o.SpringSat > 0 && Ok(wheelPos))
            {
                // 0.17.1 centering (default in 0.18.0; the 0.18 centering below is the beta option "NewCentering").
                // Static: the force depends only on the wheel position and the physics request, never on the wheel speed.
                // Shape sat * tanh(|x| / StaticShapeU); damping that grows near the centre, from the POSITION only.
                o.SpringCoef = 10000;
                double x = Clamp(wheelPos, -1, 1) * 10000.0, ax = Math.Abs(x);
                double want = o.SpringSat * Math.Tanh(ax / StaticShapeU);
                o.SpringOffset = ax < 1 ? 0 : (int)Math.Round(Clamp(x - Math.Sign(x) * want * 10000.0 / o.SpringCoef, -10000, 10000));
                if (ax < CenterDampWidth)
                {
                    o.DamperCoef = Math.Max(o.DamperCoef, (int)(CenterDampCoef * (1.0 - ax / CenterDampWidth)));
                    o.DamperSat = Math.Max(o.DamperSat, o.SpringSat);
                }
            }
            else if (!s.GearDriven && !r.Follow && s.NewCentering && o.SpringSat > 0 && Ok(wheelPos))
            {
                // 0.18 (candidate): NATIVE FIXED-CENTRE centering. Nothing follows the wheel and nothing depends on how
                // fast it moves. Chosen by simulation (tools/sim/centering2.py, 217 candidates, 5 base models, latency
                // and jitter, hands-off returns and hands-on corrections) over the 0.17.1 shape, whose force reached
                // ~84% of its maximum 10 degrees off centre: the "hard centre" felt when driving straight.
                //  - main spring: centre 0, linear, saturating at MainSatDeg (or later: a DirectInput spring cannot be
                //    steeper than peak / 540 deg - hard limit, coef 10000);
                //  - helper: a small constant force from the absolute position, sat * tanh(deg / AuxDeg), only to beat the
                //    base's static friction (measured on the CSL DD: ~0.13-0.15 Nm). A native spring cannot be steep
                //    enough for this. Used ONLY when the force sign of this base was measured (Measure my wheel); without
                //    it the wheel stops a few degrees from the centre instead (safe);
                //  - damper: native, constant, at least CenterDamp while centering. Position independent.
                o.SpringOffset = 0;
                o.SpringCoef = (int)Math.Min(10000.0, o.SpringSat / TyreW(r) * 10000.0 / (MainSatDeg * 10000.0 / WheelDeg));
                if (o.SpringCoef < 1) o.SpringCoef = 1;
                double deg = Clamp(wheelPos, -1, 1) * WheelDeg;
                double aux = AuxNm(s) * Clamp(r.SpringNm / AuxFullAtNm, 0, 1);
                AuxActive = aux > 0 && s.ConstSignKnown(s.BaseDevice);
                if (AuxActive)
                {
                    double tq = -aux * Math.Tanh(deg / AuxDeg);                 // torque wanted, + = toward +axis
                    o.ConstMag = (int)Clamp(o.ConstMag + s.ToSignedMag(tq * s.ConstSignFor(s.BaseDevice)), -10000, 10000);
                    o.AuxNm = tq;
                }
                o.DamperCoef = Math.Max(o.DamperCoef, CenterDamp);
                o.DamperSat = Math.Max(o.DamperSat, o.SpringSat);
            }
            if (!r.Follow && o.SpringSat > 0 && Ok(wheelPos) && TyreW(r) != 1 && (s.GearDriven || s.NewCentering)) ApplyTyreWeight(o, TyreW(r), wheelPos);
            return o;
        }

        private static double TyreW(ForceRequest r) { return r.Follow || !Ok(r.TyreWeight) ? 1 : Clamp(r.TyreWeight, 0.2, 1.6); }

        // "Tyre forces" on a spring with a fixed centre. Lighter: a softer spring. Heavier: the stiffness is often already at the
        // DirectInput limit, so the spring is moved a little past the centre, by the wheel position only (as the 0.17.1 centering
        // does). The weight is 1 near the centre, so the centre itself never moves.
        private static void ApplyTyreWeight(FfbOutput o, double w, double wheelPos)
        {
            if (w < 1) { o.SpringCoef = (int)(o.SpringCoef * w); return; }
            if (o.SpringCoef < 200) return;
            double x = Clamp(wheelPos, -1, 1) * 10000.0;
            double now = Math.Min(o.SpringSat / w, Math.Abs(x) * o.SpringCoef / 10000.0);
            o.SpringOffset = (int)Math.Round(Clamp(x - Math.Sign(x) * now * w * 10000.0 / o.SpringCoef, -10000, 10000));
        }
    }

    internal sealed class DiConditionAdapter : IFfbAdapter
    {
        private readonly IEffectSink sink;
        private readonly DiConditionMapper mapper = new DiConditionMapper();

        public DiConditionAdapter(IEffectSink sink) { this.sink = sink; }

        public string Name { get { return "DirectInput - condition effects"; } }
        public string Version { get { return "1.0"; } }
        public ValidationLevel Level { get { return ValidationLevel.Confirmed; } }   // validado na CSL DD (0.6-0.12)

        public FfbOutput Apply(ForceRequest r, double wheelPos, double dt, Settings s)
        {
            FfbOutput o = mapper.Map(r, wheelPos, dt, s);
            o.Adapter = "conditions";
            if (sink == null || !sink.IsOpen) return o;
            sink.SetSpring(o.SpringCoef, o.SpringSat, o.SpringOffset);
            sink.SetDamper(o.DamperCoef, o.DamperSat);
            sink.SetFriction(o.FrictionCoef, o.FrictionSat);
            sink.SetConstant(o.ConstMag);
            sink.SetSine(o.SineMag, o.SinePeriodUs);
            sink.SetEngine(o.EngineMag, o.EnginePeriodUs);
            return o;
        }

        public void Stop()
        {
            if (sink != null) sink.EmergencyStop();
        }

        public void Dispose() { }
    }
}
