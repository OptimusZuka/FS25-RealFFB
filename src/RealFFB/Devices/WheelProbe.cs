// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.17.1 - medicao automatica do volante ("Medir o volante").
//
// Porque existe: o software nao consegue ler o binario que a base aplica, e cada base (e cada configuracao
// do driver: NDP, NFR, DPR...) trava o volante de maneira diferente. Afinar a centragem a partir de traces
// de conducao nao funcionou (as maos do condutor e a propria base misturam-se). Aqui a app mede a base
// sozinha, com o volante largado:
//   1. sentido da forca constante (+ empurra para + ou para - do eixo?);
//   2. leva o volante a ~90 graus (mola da base) e larga-o 4 vezes:
//        A1 forca constante 0,4 Nm para o centro, A2 forca constante 0,8 Nm,
//        B  mola da base (saturada a 0,6 Nm), C mola + o amortecimento constante da centragem;
//   3. de cada regresso tira a velocidade media e as "paragens" (o volante quase para e volta a andar).
// Comparando A com B/C: se o parar-e-arrancar so aparece com a mola/amortecedor da base, a causa e a forma como
// a base executa esses efeitos; se aparece tambem com forca constante, e resistencia da propria base.
// Forcas: no maximo 0,8 Nm e nunca acima de metade do "Maximum force". Aborta se o volante passar ~216 graus.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FS25RealFFB
{
    internal sealed class ProbeTrial
    {
        public string Name;          // A1, A2, B, C
        public string Kind;          // const | spring | spring+damper
        public double TorqueNm;
        public readonly List<double> T = new List<double>(), P = new List<double>();
        public double MeanDegS, Secs; public int Stalls; public bool Reached;
        // 0.18: "release" trials (fixed-centre spring + constant damper, from ~300 deg, like letting go in a truck)
        public int DamperCoef; public double FarDeg, OvershootDeg, SettleS = double.NaN, EndDeg; public int Crossings;
    }

    internal static class ProbeAnalysis
    {
        public const double FromDeg = 80, ToDeg = 25, StallFrac = 0.3, StallMinS = 0.06, SpeedWinS = 0.04;

        // Regresso de |p| desde FromDeg ate ToDeg (graus, 1 eixo = 540 graus).
        public static void Analyze(ProbeTrial tr)
        {
            List<double> t = tr.T, p = tr.P;
            int i0 = -1, i1 = -1;
            for (int i = 0; i < p.Count; i++)
            {
                double d = Math.Abs(p[i]) * 540.0;
                if (i0 < 0 && d <= FromDeg) i0 = i;
                if (i0 >= 0 && d <= ToDeg) { i1 = i; break; }
            }
            tr.Reached = i0 >= 0 && i1 > i0;
            if (!tr.Reached)
            {
                int a = Math.Max(0, i0);
                double moved = p.Count > 0 ? (Math.Abs(p[a]) - Math.Abs(p[p.Count - 1])) * 540.0 : 0;
                double dur = p.Count > 1 ? t[p.Count - 1] - t[a] : 0;
                tr.MeanDegS = dur > 0 ? Math.Max(0, moved / dur) : 0; tr.Secs = dur; tr.Stalls = 0;
                return;
            }
            tr.Secs = t[i1] - t[i0];
            tr.MeanDegS = (FromDeg - ToDeg) / Math.Max(1e-3, tr.Secs);
            // velocidade em janelas de >= SpeedWinS; paragem = abaixo de StallFrac da media durante >= StallMinS
            int stalls = 0; double stallStart = -1; bool counted = false;
            int k = i0;
            for (int i = i0 + 1; i <= i1; i++)
            {
                while (k < i - 1 && t[i] - t[k + 1] >= SpeedWinS) k++;
                if (t[i] - t[k] < SpeedWinS * 0.5) continue;
                double v = (Math.Abs(p[k]) - Math.Abs(p[i])) * 540.0 / (t[i] - t[k]);
                if (v < StallFrac * tr.MeanDegS)
                {
                    if (stallStart < 0) { stallStart = t[i]; counted = false; }
                    else if (!counted && t[i] - stallStart >= StallMinS) { stalls++; counted = true; }
                }
                else stallStart = -1;
            }
            tr.Stalls = stalls;
        }

        // 0.18: regresso largado de longe (como largar o volante a meio de uma curva no camiao).
        public static void AnalyzeRelease(ProbeTrial tr)
        {
            List<double> t = tr.T, p = tr.P;
            if (p.Count == 0) { tr.Reached = false; return; }
            double s0 = Math.Sign(p[0]); tr.FarDeg = Math.Abs(p[0]) * 540.0;
            double over = 0, settle = double.NaN; int cross = 0, lastSide = (int)s0; bool reached = false;
            for (int i = 0; i < p.Count; i++)
            {
                double d = p[i] * 540.0;
                if (Math.Abs(d) < 5) { reached = true; if (double.IsNaN(settle)) settle = t[i]; }
                else settle = double.NaN;
                over = Math.Max(over, -s0 * d);
                if (Math.Abs(d) > 2) { int side = Math.Sign(d); if (side != lastSide) { cross++; lastSide = side; } }
            }
            tr.Reached = reached; tr.OvershootDeg = over; tr.Crossings = cross; tr.SettleS = settle;
            tr.EndDeg = Math.Abs(p[p.Count - 1]) * 540.0; tr.Secs = t[t.Count - 1];
        }

        // Resistencia da base a partir de duas forcas constantes: T = atrito + c * v.
        public static bool FitResistance(ProbeTrial a1, ProbeTrial a2, out double frictionNm, out double dampNmPerDegS)
        {
            frictionNm = double.NaN; dampNmPerDegS = double.NaN;
            if (a1 == null || a2 == null) return false;
            if (!a1.Reached && a1.MeanDegS < 5) { frictionNm = a1.TorqueNm; return false; }   // nem se mexeu: atrito >= T1
            double dv = a2.MeanDegS - a1.MeanDegS;
            if (dv <= 1) return false;
            dampNmPerDegS = (a2.TorqueNm - a1.TorqueNm) / dv;
            frictionNm = Math.Max(0, a1.TorqueNm - dampNmPerDegS * a1.MeanDegS);
            return true;
        }
    }

    internal sealed class WheelProbe
    {
        private enum Ph { Center, Zero, Sign, Zero2, Move, Trial, Done, Failed }
        private readonly IEffectSink dev;
        private readonly Settings s;
        private Ph ph = Ph.Center;
        private double phStart = double.NaN, now, holdSince = -1, signP0, signTorque, lastP = double.NaN, lastT;
        private int trialIx;
        public int ConstSign;                          // +1: forca constante positiva move o eixo para +; -1: para -
        public readonly List<ProbeTrial> Trials = new List<ProbeTrial>();
        public string Error = "";
        public double FrictionNm = double.NaN, DampNmPerDegS = double.NaN;
        public bool Finished { get { return ph == Ph.Done || ph == Ph.Failed; } }
        public bool Ok { get { return ph == Ph.Done; } }
        public string Stage { get { return ph == Ph.Trial || ph == Ph.Move ? ph + " " + (trialIx + 1) + "/" + Trials.Count : ph.ToString(); } }

        public const double TargetAxis = 100.0 / 540.0, StartAxis = 85.0 / 540.0, AbortAxis = 0.4, EndAxis = 0.02;
        public const int HydCoef = 3500;              // o mesmo amortecimento constante da centragem (DiConditionMapper)

        public WheelProbe(IEffectSink dev, Settings s)
        {
            this.dev = dev; this.s = s;
            double lim = Math.Max(0.2, 0.5 * s.ForceCapNm);
            AddTrial("A1", "const", Math.Min(0.4, lim * 0.5));
            AddTrial("A2", "const", Math.Min(0.8, lim));
            AddTrial("B", "spring", Math.Min(0.6, lim * 0.75));
            AddTrial("C", "spring+damper", Math.Min(0.6, lim * 0.75));
            foreach (int dc in new int[] { 1000, 3000, 6000 })
            { AddTrial("R" + (Trials.Count - 3), "release", Math.Min(1.0, lim)); Trials[Trials.Count - 1].DamperCoef = dc; }
        }

        private bool IsRelease { get { return trialIx < Trials.Count && Trials[trialIx].Kind == "release" && (ph == Ph.Move || ph == Ph.Trial); } }
        public const double ReleaseTargetAxis = 300.0 / 540.0, ReleaseStartAxis = 270.0 / 540.0, ReleaseAbortAxis = 0.95, ReleaseSecs = 5.0, AuxNm = 0.16, AuxDeg = 3.0;

        private void AddTrial(string n, string k, double nm) { ProbeTrial t = new ProbeTrial(); t.Name = n; t.Kind = k; t.TorqueNm = nm; Trials.Add(t); }

        private void Zero()
        {
            try { dev.SetConstant(0); dev.SetSpring(0, 0, 0); dev.SetDamper(0, 0); dev.SetFriction(0, 0); dev.SetSine(0, 50000); dev.SetEngine(0, 25000); } catch { }
        }

        public void Abort(string why)
        {
            Zero();
            try { dev.EmergencyStop(); } catch { }
            if (!Finished) { Error = why; ph = Ph.Failed; }
        }

        private void Go(Ph p) { ph = p; phStart = now; holdSince = -1; }

        // Chamar a cada ~10-20 ms (thread dona do volante). tSec: relogio em segundos.
        public void Step(double tSec)
        {
            now = tSec;
            if (Finished) return;
            if (double.IsNaN(phStart))
            {
                // 0.18: the wheel may have been left turned (e.g. after driving): bring it to the centre first
                phStart = now; Zero();
                dev.SetSpring(10000, s.ToMag(Math.Min(1.0, 0.5 * s.ForceCapNm)), 0);
                dev.SetDamper(3000, s.ToMag(Math.Min(0.6, 0.5 * s.ForceCapNm)));
            }
            int raw;
            if (!dev.IsOpen || !dev.Poll(out raw)) { Abort("the wheel stopped answering"); return; }
            double p = raw / 10000.0, el = now - phStart;
            // 0.19.2: after a pause this long the watchdog has already stopped the forces: the trial is worthless, start again
            if (!double.IsNaN(lastP) && now - lastT > MaxPauseS) { Abort("the app was busy for a moment and the forces were stopped for safety - measure again"); return; }
            if (Math.Abs(p) > (IsRelease || ph == Ph.Center ? ReleaseAbortAxis : AbortAxis))
            { Abort(string.Format(CultureInfo.InvariantCulture, "the wheel turned further than expected (hands on it?) - at {0:+0;-0;0} deg during {1}", p * 540.0, Stage)); return; }
            double prevP = lastP, prevT = lastT; lastP = p; lastT = now;
            switch (ph)
            {
                case Ph.Center:
                    {
                        double spd = double.IsNaN(prevP) ? 999 : Math.Abs(p - prevP) * 540.0 / Math.Max(1e-3, now - prevT);
                        if (Math.Abs(p) < 0.03 && spd < 20) { if (holdSince < 0) holdSince = now; } else holdSince = -1;
                        if (holdSince >= 0 && now - holdSince > 0.3) { Zero(); Go(Ph.Zero); }
                        else if (el > 8.0) Abort("could not bring the wheel to the centre (hands on it?)");
                    }
                    break;
                case Ph.Zero:
                    if (el >= 0.6) { signP0 = p; signTorque = Math.Min(0.4, 0.5 * s.ForceCapNm); dev.SetConstant(s.ToMag(signTorque)); Go(Ph.Sign); }
                    break;
                case Ph.Sign:
                    {
                        double d = p - signP0;
                        if (Math.Abs(d) > 0.02) { ConstSign = Math.Sign(d); dev.SetConstant(0); Go(Ph.Zero2); }
                        else if (el > 0.7)
                        {
                            if (signTorque < 0.75 && s.ForceCapNm >= 1.6) { signTorque = 0.8; dev.SetConstant(s.ToMag(signTorque)); phStart = now; }
                            else if (Math.Abs(d) > 0.004) { ConstSign = Math.Sign(d); dev.SetConstant(0); Go(Ph.Zero2); }
                            else Abort("the wheel did not move with a small force (hold it lightly? or force feedback is off in the driver)");
                        }
                    }
                    break;
                case Ph.Zero2:
                    if (el >= 0.4) { trialIx = 0; StartMove(); }
                    break;
                case Ph.Move:
                    {
                        // 0.17.1: aceita onde o volante assentar acima de ~85 graus (com atrito da base nunca chega
                        // exatamente ao alvo); parado = menos de 20 graus/s
                        double spd = double.IsNaN(prevP) ? 999 : Math.Abs(p - prevP) * 540.0 / Math.Max(1e-3, now - prevT);
                        double vel = double.IsNaN(prevP) ? 0 : (p - prevP) * 540.0 / Math.Max(1e-3, now - prevT);
                        bool relMove = Trials[trialIx].Kind == "release";
                        double u = MoveTorque(p, relMove ? ReleaseTargetAxis : TargetAxis, vel, Math.Min(1.0, 0.5 * s.ForceCapNm));
                        dev.SetConstant(ConstSign * Math.Sign(u) * s.ToMag(Math.Abs(u)));
                        moveMin = Math.Min(moveMin, p); moveMax = Math.Max(moveMax, p);
                        if (p >= (Trials[trialIx].Kind == "release" ? ReleaseStartAxis : StartAxis) && spd < 20) { if (holdSince < 0) holdSince = now; } else holdSince = -1;
                    }
                    if (holdSince >= 0 && now - holdSince > 0.35) StartTrial();
                    else if (el > (Trials[trialIx].Kind == "release" ? 8.0 : 4.0))
                        Abort(string.Format(CultureInfo.InvariantCulture, "could not bring the wheel to {0:0} degrees (hands on it?) - reached {1:+0;-0;0} to {2:+0;-0;0} deg",
                            (Trials[trialIx].Kind == "release" ? ReleaseTargetAxis : TargetAxis) * 540.0, moveMin * 540.0, moveMax * 540.0));
                    break;
                case Ph.Trial:
                    {
                        ProbeTrial tr = Trials[trialIx];
                        tr.T.Add(el); tr.P.Add(p);
                        if (tr.Kind == "const")
                            dev.SetConstant(Math.Abs(p) > EndAxis ? -ConstSign * Math.Sign(p) * s.ToMag(tr.TorqueNm) : 0);
                        if (tr.Kind == "release")
                        {
                            double deg = p * 540.0, aux = AuxNm * Math.Abs(Math.Tanh(deg / AuxDeg));
                            dev.SetConstant(-ConstSign * Math.Sign(p) * s.ToMag(aux));
                        }
                        if (tr.Kind == "release" ? el > ReleaseSecs : (Math.Abs(p) <= EndAxis || el > 4.0))
                        {
                            Zero();
                            if (tr.Kind == "release") ProbeAnalysis.AnalyzeRelease(tr); else ProbeAnalysis.Analyze(tr);
                            trialIx++;
                            if (trialIx < Trials.Count) StartMove();
                            else Finish();
                        }
                    }
                    break;
            }
        }

        // 0.19.2: o volante vai ao angulo de partida com FORCA CONSTANTE (sentido ja medido na fase Sign), ja nao
        // com uma mola de centro deslocado: perto do alvo a mola linear fica fraca (~0,14 Nm a 85 graus numa base de
        // 5 Nm) e o atrito podia parar o volante antes dos 90 graus. No Thrustmaster T598 falhou uma vez e passou
        // noutras com a mesma versao 0.19.1 (issue #17): causa provavel, nao confirmada. O amortecedor
        // (sem centro) fica para assentar sem oscilar.
        private double moveMin, moveMax;
        public const double MaxPauseS = 0.15;
        public const double MoveFullErrDeg = 30.0, MoveDampDegS = 250.0;

        private void StartMove()
        {
            Zero();
            dev.SetDamper(3000, s.ToMag(Math.Min(0.6, 0.5 * s.ForceCapNm)));   // assenta sem oscilar em bases com pouco amortecimento
            moveMin = double.MaxValue; moveMax = double.MinValue;
            Go(Ph.Move);
        }

        // Pura (testada no FfbTests): forca a pedir, em Nm com sinal no sentido do EIXO (+ = para +), para levar o
        // volante de p ao alvo (eixo -1..1 = -540..540 graus) com velocidade v (graus/s). Satura em maxNm.
        public static double MoveTorque(double p, double target, double vDegS, double maxNm)
        {
            double errDeg = (target - p) * 540.0;
            double u = maxNm * (errDeg / MoveFullErrDeg) - maxNm * (vDegS / MoveDampDegS);
            return Math.Max(-maxNm, Math.Min(maxNm, u));
        }

        private void StartTrial()
        {
            ProbeTrial tr = Trials[trialIx];
            Zero();
            if (tr.Kind == "spring" || tr.Kind == "spring+damper") dev.SetSpring(10000, s.ToMag(tr.TorqueNm), 0);
            if (tr.Kind == "spring+damper") dev.SetDamper(HydCoef, s.ToMag(tr.TorqueNm));
            if (tr.Kind == "release")
            {
                // exactly the 0.18 centering: fixed-centre spring (full force at 45 deg or the slope limit) + constant damper
                int coef = (int)Math.Min(10000.0, s.ToMag(tr.TorqueNm) * 10000.0 / (45.0 * 10000.0 / 540.0));
                dev.SetSpring(Math.Max(1, coef), s.ToMag(tr.TorqueNm), 0);
                dev.SetDamper(tr.DamperCoef, s.ToMag(tr.TorqueNm));
            }
            Go(Ph.Trial);
        }

        private void Finish()
        {
            Zero();
            double f, c;
            // A1/A2 sao curtos demais (~55 graus) para separar atrito de amortecimento com rigor (verificado em
            // simulacao: o ajuste errava o atrito em 3x). So se guarda o caso inequivoco: nem com A1 o volante andou.
            if (!ProbeAnalysis.FitResistance(Trials[0], Trials[1], out f, out c) && !double.IsNaN(f)) FrictionNm = f;
            Go(Ph.Done);
        }

        public string Summary()
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.Append(ConstSign > 0 ? "constant force +: same direction as the axis" : ConstSign < 0 ? "constant force +: OPPOSITE to the axis" : "constant force direction: unknown");
            foreach (ProbeTrial t in Trials)
                if (t.Kind == "release")
                    sb.AppendFormat(ci, " | {0} release {1:0.00} Nm damper {2}: {3}", t.Name, t.TorqueNm, t.DamperCoef,
                        t.T.Count == 0 ? "not run" : string.Format(ci, "from {0:0} deg, overshoot {1:0} deg, {2} crossing(s), {3}, ends {4:0.0} deg",
                            t.FarDeg, t.OvershootDeg, t.Crossings, double.IsNaN(t.SettleS) ? "never settles within 5 deg" : string.Format(ci, "within 5 deg after {0:0.00} s", t.SettleS), t.EndDeg));
                else
                sb.AppendFormat(ci, " | {0} {1} {2:0.00} Nm: {3}", t.Name, t.Kind, t.TorqueNm,
                    t.T.Count == 0 ? "not run" : t.Reached ? string.Format(ci, "{0:0} deg/s, {1} stall(s), {2:0.00} s", t.MeanDegS, t.Stalls, t.Secs) : string.Format(ci, "did not reach 25 deg ({0:0} deg/s)", t.MeanDegS));
            if (!double.IsNaN(DampNmPerDegS)) sb.AppendFormat(ci, " | base resistance: friction {0:0.00} Nm + damping {1:0.000} Nm per deg/s", FrictionNm, DampNmPerDegS);
            else if (!double.IsNaN(FrictionNm)) sb.AppendFormat(ci, " | base friction above {0:0.00} Nm", FrictionNm);
            if (Error.Length > 0) sb.Append(" | stopped: " + Error);
            return sb.ToString();
        }
    }
}
