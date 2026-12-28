// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.19.2: the calibration test pulse. Until 0.19.1 it was a step of "1 Nm" worked out from the torque the user had just
// typed: with 1 Nm typed on a 25 Nm base, that was 100 % of the motor at once. Now it starts at 2 % of the motor, whatever was
// typed, rises slowly and stops as soon as the wheel moves. Pure (no device), so it is tested.
using System;

namespace FS25RealFFB
{
    internal sealed class TestPulse
    {
        public const double StartPct = 0.02, RisePctPerS = 0.10, MovedAxis = 0.005, HoldS = 0.35, MaxS = 6.0;   // 0.005 axis = 2.7 deg at 1080 deg
        public const double UnknownCapPct = 0.25;    // base not identified: never above a quarter of the motor
        public const double KnownCapNm = 3.0;        // known base: never above 3 Nm, even if a wrong torque or percentage was typed
        public const double LowTorqueNm = 5.0;       // below this, on a base that is not identified, the user has to confirm

        private readonly double capPct;
        private double t, startPos = double.NaN, topT;
        public bool Done { get; private set; }
        public bool Moved { get; private set; }
        public double Pct { get; private set; }

        // wantedPct: what about 1 Nm is with the values typed (0..1)
        // knownPeakNm: the maker's peak torque (identified base or model chosen in the list); 0 = unknown
        public TestPulse(double wantedPct, double knownPeakNm)
        {
            double c = double.IsNaN(wantedPct) || wantedPct <= 0 ? StartPct : Math.Min(1.0, wantedPct);
            capPct = Math.Max(StartPct, Math.Min(c, knownPeakNm > 0 ? KnownCapNm / knownPeakNm : UnknownCapPct));
        }

        public double CapPct { get { return capPct; } }

        // returns the force to send now (0..1 of the motor); pos in axis units, NaN = no reading
        public double Step(double dt, double pos)
        {
            if (Done) return 0;
            // no position = no way to know that the wheel moved: only the lightest force, and for a short time
            bool blind = double.IsNaN(pos) || double.IsInfinity(pos);
            dt = Math.Max(0, Math.Min(0.05, dt));
            t += dt;
            if (!blind)
            {
                if (double.IsNaN(startPos)) startPos = pos;
                if (Math.Abs(pos - startPos) >= MovedAxis) { Moved = true; return Stop(); }
            }
            double want = blind ? StartPct : Math.Min(capPct, StartPct + RisePctPerS * t);
            Pct = want;
            if (blind ? t >= HoldS : want >= capPct - 1e-9) { topT += dt; if (topT >= HoldS) return Stop(); }
            if (t >= MaxS + HoldS + 4) return Stop();
            return want;
        }

        private double Stop() { Done = true; return 0; }

        public static bool NeedsConfirm(bool identified, bool modelChosen, double peakNm) { return !identified && !modelChosen && peakNm < LowTorqueNm; }
    }
}
