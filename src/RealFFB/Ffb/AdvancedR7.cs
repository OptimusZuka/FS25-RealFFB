// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.20 round 7 (experimental, off by default): "Advanced Structural".
//
// Redistributes the vibration budget instead of adding to it. Three zero-mean components:
//   1. background texture: Classic's sine, keeping a share (Bg) of its amplitude;
//   2. common structural excitation: from the MEASURED front-axle contact forces (TyreRaw, the game's own tyre physics),
//      normalised by their running mean, second-order high-pass: column / cabin vibration. Every steering system;
//   3. directional differential reaction: from the measured left-right difference, high-passed above body roll, times the
//      steering system's transmission: mechanical steering only. Hydrostatic, articulated and tracked steering are
//      non-reactive: no directional wheel torque, whatever the centering preference (CRITERIA-R7.md).
// Event emphasis: when 2-3 rise clearly above their running level, the background recedes (smooth attack / release).
// The spring, damper and friction are never touched. Nothing depends on the wheel's position or speed.
// Without valid tyre data (multiplayer client, missing wheel, no contact, invalid numbers) every component is zero and
// the engine keeps Classic's own road bump. Must match tools/sim/r7_sim.py r7_step step for step (FfbTests parity).
using System;

namespace FS25RealFFB
{
    internal sealed class R7Params
    {
        // --- round 8 (docs/assets/data/r8-validate.json): round 7's best candidate restricted to vehicles that do not
        // center. Passed R7a (noise-calibrated, approved by the project owner on 2026-12-08) on two new sets; literal R7
        // criteria fail (as for every candidate: Classic against itself fails them too).
        public const bool Validated = false;   // closed after round 9 (2026-12-08); see ADVANCED-FFB-0.20.md
        public static R7Params Selected()
        {
            R7Params p = new R7Params();
            p.Bg = 1.0; p.Ks = 0.1; p.BgN = 0.15; p.KsN = 0.5; p.Kd = 0.0; p.Duck = 0.5; p.HpC = 6.0; p.ReplaceMech = false;
            p.OnlyNonCenter = true;
            return p;
        }

        // Bg / Ks: vehicles that center (Classic's spring on: the background sine also helps the return, so it stays);
        // BgN / KsN: vehicles that do not center (no return to help: the sine gives way to the measured structure).
        // ReplaceMech: mechanical steering takes the measured directional reaction INSTEAD of Classic's road bump;
        // false keeps Classic's road bump there and no directional reaction (never both: no double counting).
        public double BgN = 1.0, KsN;
        public bool ReplaceMech = true;
        // R8: only vehicles that do not center use the structural components; vehicles that center stay exactly Classic.
        public bool OnlyNonCenter;
        public double Bg = 1.0, Ks, Kd, HpC = 6.0, HpD = 2.0, SmoothHz = 25.0, Duck, EvK = 2.0;
        public double EvAtt = 0.015, EvRel = 0.15, LvlTau = 1.5, MeanTau = 2.0;
        public R7Params Clone() { return (R7Params)MemberwiseClone(); }
    }

    internal sealed class AdvancedR7
    {
        public R7Params P = new R7Params();
        public double Structural, Directional, BgScale = 1.0, Over;   // outputs (structural/directional in slider x MaxNm units)
        public bool Valid;
        private double mnL = double.NaN, mnR = double.NaN, hpcO, hpcP, hpc2O, hpc2P, hpdO, hpdP, smc, smd, lpd, ev, lvl = 0.02;

        public void Reset()
        {
            mnL = double.NaN; mnR = double.NaN; hpcO = hpcP = hpc2O = hpc2P = hpdO = hpdP = smc = smd = lpd = ev = 0; lvl = 0.02;
            Structural = Directional = Over = 0; BgScale = 1.0; Valid = false;
        }

        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
        private static bool Ok(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        // fl, fr: measured contact force of the steered pair (any unit; NaN if unknown); v: speed m/s; trans, lpHz: steering system
        public void Step(double dt, double fl, double fr, double v, bool gear, double trans, double lpHz, bool centers)
        {
            double bg = centers ? P.Bg : P.BgN, ks = centers ? P.Ks : P.KsN, kd = P.ReplaceMech ? P.Kd : 0.0;
            if (!Ok(dt) || dt <= 0) return;
            bool valid = Ok(fl) && Ok(fr) && fl > 0.05 && fr > 0.05 && Ok(v) && v >= 0.2;
            Valid = valid;
            if (!valid) { fl = 0; fr = 0; }
            double aM = Math.Min(1.0, dt / P.MeanTau);
            if (!valid) { mnL = double.NaN; mnR = double.NaN; }
            else
            {
                mnL = double.IsNaN(mnL) ? fl : mnL + (fl - mnL) * aM;
                mnR = double.IsNaN(mnR) ? fr : mnR + (fr - mnR) * aM;
            }
            double nL = valid ? fl / Math.Max(mnL, 1e-6) - 1.0 : 0.0;
            double nR = valid ? fr / Math.Max(mnR, 1e-6) - 1.0 : 0.0;
            double com = 0.5 * (nL + nR), dif = 0.5 * (nL - nR);
            double aC = 1.0 / (1.0 + 2 * Math.PI * P.HpC * dt);
            if (valid)
            {
                hpcO = aC * (hpcO + com - hpcP); hpcP = com;
                hpc2O = aC * (hpc2O + hpcO - hpc2P); hpc2P = hpcO;
            }
            else { hpcO = 0; hpcP = 0; hpc2O = 0; hpc2P = 0; }
            double aD = 1.0 / (1.0 + 2 * Math.PI * P.HpD * dt);
            if (valid) { hpdO = aD * (hpdO + dif - hpdP); hpdP = dif; }
            else { hpdO = 0; hpdP = 0; }
            double smHz = gear ? 12.0 : P.SmoothHz;
            double aS = dt / (dt + 1.0 / (2 * Math.PI * smHz));
            smc = smc + (hpc2O - smc) * aS;
            smd = smd + (hpdO - smd) * aS;
            double aL = dt / (dt + 1.0 / (2 * Math.PI * Math.Max(1.0, lpHz)));
            lpd = lpd + (smd - lpd) * aL;
            Structural = ks * Clamp(smc, -1.0, 1.0);
            Directional = kd * trans * Clamp(lpd, -1.0, 1.0);
            double eIn = Math.Abs(smc) + (trans > 0 ? Math.Abs(lpd) : 0.0);
            double aEv = eIn > ev ? Math.Min(1.0, dt / P.EvAtt) : Math.Min(1.0, dt / P.EvRel);
            ev = ev + (eIn - ev) * aEv;
            lvl = lvl + (ev - lvl) * Math.Min(1.0, dt / P.LvlTau);
            Over = Clamp(ev / Math.Max(P.EvK * lvl, 1e-4) - 1.0, 0.0, 1.0);
            BgScale = bg * (1.0 - P.Duck * Over);
        }

        // Steered pair: the two wheels (left x > 0, right x < 0) with the largest steering angle seen on this vehicle;
        // without steering angles, the front-most pair (AdvancedDetail.FrontPair).
        private string pairVeh = "";
        private double[] maxSteer = new double[0];

        public void SteeredPair(TelemetryFrame f, out int left, out int right)
        {
            AdvancedDetail.FrontPair(f, out left, out right);
            int n = f.WheelSteerA != null ? f.WheelSteerA.Length : 0;
            string veh = f.Vehicle ?? "";
            if (veh != pairVeh || maxSteer.Length != n) { pairVeh = veh; maxSteer = new double[n]; }
            for (int i = 0; i < n; i++) if (Ok(f.WheelSteerA[i])) maxSteer[i] = Math.Max(maxSteer[i], Math.Abs(f.WheelSteerA[i]));
            if (f.WheelX == null || f.WheelX.Length < n) return;
            int l = -1, r = -1;
            for (int i = 0; i < n; i++)
            {
                if (maxSteer[i] < 0.02 || !Ok(f.WheelX[i])) continue;
                if (f.WheelX[i] > 0 && (l < 0 || maxSteer[i] > maxSteer[l])) l = i;
                if (f.WheelX[i] < 0 && (r < 0 || maxSteer[i] > maxSteer[r])) r = i;
            }
            if (l >= 0 && r >= 0) { left = l; right = r; }
        }

        // Directional transmission by steering hardware (not by the centering preference).
        public static void Transmission(SteerKind k, bool quad, out double trans, out double lpHz)
        {
            switch (k)
            {
                case SteerKind.Mechanical: trans = quad ? 1.0 : 0.6; lpHz = quad ? 25.0 : 10.0; break;
                case SteerKind.Unknown: trans = 0.6; lpHz = 10.0; break;
                default: trans = 0.0; lpHz = 8.0; break;   // hydrostatic, articulated, tracks, levers: non-reactive
            }
        }
    }
}
