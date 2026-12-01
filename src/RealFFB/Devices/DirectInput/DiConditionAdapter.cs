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
//    + regulador de regresso (0.16): o volante volta ao centro a uma velocidade ligada a velocidade e ao
//    peso do veiculo, abrandando nos ultimos 30 graus; a ajuda (compensa o Natural Damper da base) so
//    atua quando o volante vem mais lento do que esse alvo. Substitui o "travao a chegada" da 0.9.4.
using System;

namespace FS25RealFFB
{
    internal sealed class DiConditionMapper
    {
        public const double TunedBaseNm = 8.0;
        private const double CenterShapeU = 800.0;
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
        private double prevPos = double.NaN, turnFac = 1.0, lastVel, velF, lastDt = 0.016, velAcc, floorNm, extraDamp, overT;
        private bool returning;
        // Regulador de regresso (0.16). Medido em simulacao com uma base calibrada pelo trace de 2026-11-08
        // (0.9.4: ~0,8 s de 100 graus a 27 km/h): 90 graus -> centro em ~2,0 s a 10 km/h, ~1,35 s a 30 km/h,
        // ~1,1 s a 50 km/h, sem passar do centro, estavel a 45-100 Hz. Nao e um teste de hardware.
        private const double WheelDeg = 540.0;          // graus por unidade de eixo (base a 1080 graus)
        // 0.17.1: o regulador JA NAO corta a mola. Trace do FH16 (2026-11-29, Center 0.45): a andar com o volante fora do
        // centro, a forca da centragem ia a ZERO em 27% do tempo (offset = posicao), ~3 vezes por segundo, ~64 ms de cada
        // vez - o "volta, trava, volta". Era um laco de ganho alto a 60 Hz sobre uma velocidade filtrada (atrasada).
        // O excesso de velocidade passa a ser travado so pelo amortecedor, que a base aplica a ~1 kHz sobre a
        // velocidade real (suave, sem cortes de forca).
        private const double GovKv = 0.0;
        private const double GovBrakeNm = 0.0;          // 0.16.1: sem travao invertido (era 0.6 Nm; fazia o volante parar e arrancar)
        // 0.17 (autoajuste, a confirmar no volante): nao depender do atrito nem do Natural Damper da base.
        private const double FloorMaxNm = 0.4;          // empurrao maximo perto do centro quando o volante fica preso
        private const double FloorUpNmS = 0.6, FloorDownNmS = 1.5;
        private const double DampMaxNm = 1.2;           // amortecedor da app quando o volante vem depressa demais (0.17.1: era 0,6)
        private const int DampCoef = 7000;   // 0.17.1: ja nao e aplicado (ver HydCoef)
        private const int HydCoef = 3500;              // 0.17.1: resistencia hidraulica constante (escala DI: ~7,5 Nm por eixo/s a 10000)
        private const double HydSatFrac = 1.0;          // teto do amortecedor = forca da centragem              // escala do DirectInput depende da base: calibrar
        private const double VelTau = 0.04;             // filtro da velocidade (s)
        private const double VelStale = 0.06;           // sem mudanca de posicao durante isto = volante parado
        private const double GovSlowDeg = 30.0;         // abaixo disto o alvo desce em proporcao ao angulo
        private const double GovMinDegS = 15.0;         // alvo minimo junto ao centro (sem tremer)
        private const double GovDeadDegS = 8.0;         // excesso ignorado (ruido da posicao)
        // 0.17.1: amortecedor adaptativo so com excesso CONFIRMADO. No trace do FH16 (2026-11-29) saltou duas vezes
        // para dampK ~2750 durante ~0,2 s com o volante MAIS LENTO do que o alvo: uma leitura isolada de velocidade
        // (posicao nova depois de um intervalo sem mudanca) bastava. Agora: excesso continuo durante DampConfirmS,
        // histerese (desliga so abaixo de metade do limiar) e subida/descida limitadas.
        private const double DampConfirmS = 0.05;
        private const double DampRiseS = 0.20, DampFallS = 0.10;   // 0 -> 1 em 0,2 s; 1 -> 0 em 0,1 s

        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
        private static bool Ok(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        public void Reset() { prevPos = double.NaN; turnFac = 1.0; lastVel = 0; velF = 0; velAcc = 0; floorNm = 0; extraDamp = 0; overT = 0; returning = false; }
        public double ExtraDamp { get { return extraDamp; } }

        // Velocidade alvo de regresso ao centro, em eixo/s, para o angulo atual (|x| em eixo).
        public static double ReturnTarget(double kmh, double massT, double scale, double ax)
        {
            double w = 50.0 + 2.0 * Math.Max(0, kmh);
            w *= Clamp(Math.Sqrt(8.0 / Math.Max(0.5, massT)), 0.75, 1.15);
            w = Math.Min(180.0, w) * Clamp(scale, 0.5, 2.0);
            double prof = Math.Max(GovMinDegS, w * Math.Min(1.0, ax * WheelDeg / GovSlowDeg));
            return prof / WheelDeg;
        }

        public FfbOutput Map(ForceRequest r, double wheelPos, double dt, Settings s)
        {
            lastDt = dt > 0 ? dt : 0.016;
            FfbOutput o = new FfbOutput();
            o.CopyInfo(r);
            double cf = Math.Sqrt(TunedBaseNm / Math.Max(1.0, s.PeakNm));
            // 0.15.1: em volantes de engrenagens o multiplicador total fica limitado a 2x. Com o pico certo
            // (G27 2,5 Nm) sqrt(8/2,5)*1,5 dava ~2,7x: uma mola tao dura que vibrava/batia no centro.
            double gm = s.GearDriven ? Math.Min(2.0, cf * 1.5) : cf;
            o.SpringCoef = (int)Math.Min(10000, (int)(10000 * r.SpringK) * gm);
            o.SpringSat = s.ToMag(r.SpringNm);
            o.SpringOffset = (int)Math.Round(Clamp(r.SpringOffset, -1, 1) * 10000);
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
                o.SpringCoef = (int)Math.Min(10000.0, o.SpringSat * 10000.0 / (MainSatDeg * 10000.0 / WheelDeg));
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
            return o;
        }

        private int ShapeCentering(int coef, ref int satU, double wheelPos, int capU, double target, int brakeU, int unitsPerNm)
        {
            if (coef < 200 || satU <= 0 || !Ok(wheelPos)) { prevPos = double.NaN; turnFac = 1.0; velF = 0; velAcc = 0; floorNm = 0; extraDamp = 0; overT = 0; returning = false; return 0; }
            double x = Clamp(wheelPos, -1, 1) * 10000.0;
            double ax = Math.Abs(x);
            // 0.16.1: velocidade medida so quando a posicao muda. Uma leitura repetida (o driver ainda nao
            // tinha posicao nova) dava velocidade 0 e a seguinte o dobro: o regulador ajudava e travava aos
            // solavancos ("volta, trava, volta"). Sem mudanca durante VelStale, o volante esta parado mesmo.
            velAcc += Math.Max(0.001, lastDt);
            if (!Ok(prevPos)) { prevPos = wheelPos; velAcc = 0; }
            else if (wheelPos != prevPos || velAcc >= VelStale)
            {
                double vel = (wheelPos - prevPos) / velAcc;
                lastVel = vel;
                velF += (vel - velF) * Clamp(velAcc / VelTau, 0, 1);
                prevPos = wheelPos; velAcc = 0;
            }
            double toward = -velF * Math.Sign(x);                   // > 0: a caminho do centro
            double fade = Clamp((ax / 10000.0 - 0.02) / 0.10, 0, 1);
            // ajuda ao regresso so quando o volante vem MAIS LENTO do que o alvo (o NDP da base a trava-lo);
            // antes ajudava mais quanto mais depressa ja vinha
            double slow = Clamp((0.7 * target - toward) / Math.Max(1e-6, 0.7 * target), 0, 1);
            double tgt = toward > 0 ? 1.0 + 0.8 * slow * fade : 1.0;
            turnFac += (tgt - turnFac) * Clamp(lastDt / 0.08, 0, 1);
            int capSat = (int)Math.Min(capU, satU * turnFac);
            double want = capSat * Math.Tanh(ax / CenterShapeU);
            // regulador: a vir mais depressa do que o alvo, a forca para o centro baixa progressivamente
            // (nunca inverte desde a 0.16.1; o Natural Damper da base faz o resto). So atua a caminho do centro.
            double excess = toward - target - GovDeadDegS / WheelDeg;
            if (excess > 0 && ax * WheelDeg / 10000.0 > 2.0) want -= GovKv * excess;
            // 0.17: autoajuste. (1) volante largado que fica parado fora do centro (atrito da base): o empurrao
            // cresce devagar ate ele andar; so depois de ter vindo para o centro, para nao mudar as curvas em que
            // o condutor segura o volante. (2) a vir depressa demais: amortecedor da app (aplicado pela base a
            // ~1 kHz; vai a zero quando o volante abranda, por isso nao faz "volta, trava").
            double deg = ax * WheelDeg / 10000.0, spdDeg = toward * WheelDeg, fdt = Clamp(lastDt, 0.001, 0.1);
            if (spdDeg > 5) returning = true; else if (spdDeg < -3) returning = false;
            if (returning && deg > 1.0 && Math.Abs(spdDeg) < 3) floorNm = Math.Min(FloorMaxNm, floorNm + FloorUpNmS * fdt);
            else if (Math.Abs(spdDeg) > 6 || deg < 0.7 || !returning) floorNm = Math.Max(0, floorNm - FloorDownNmS * fdt);
            if (excess <= 0 && floorNm > 0) want = Math.Max(want, floorNm * unitsPerNm * Clamp((deg - 0.5) / 1.5, 0, 1));
            double dampWant = Clamp(excess * WheelDeg / 40.0, 0, 1);
            if (excess > 0) overT += fdt; else if (excess < -0.5 * GovDeadDegS / WheelDeg) overT = 0;
            if (overT < DampConfirmS) dampWant = 0;
            extraDamp = dampWant > extraDamp ? Math.Min(dampWant, extraDamp + fdt / DampRiseS)
                                             : Math.Max(dampWant, extraDamp - fdt / DampFallS);
            if (want < -brakeU) want = -brakeU;
            satU = (int)Math.Max(capSat, Math.Abs(want));
            if (ax < 1) return 0;
            double off = x - Math.Sign(x) * want * 10000.0 / coef;
            return (int)Math.Round(Clamp(off, -10000, 10000));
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
            mapper.Reset();
            if (sink != null) sink.EmergencyStop();
        }

        public void Dispose() { }
    }
}
