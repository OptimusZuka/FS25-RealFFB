// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// "Tyre forces" (off by default). Two parts, both pure:
//   TyreSense   measures what the tyres do from how the vehicle really moves. It makes no force.
//   TyreRecipe  says how much of that reaches the steering wheel in each type of vehicle.
// The Classic engine only scales the centering it already has (and adds a vibration for spinning wheels): nothing here
// pushes the wheel by itself, so a vehicle that does not center still does not center.
// FS25's own lateral slip value is not used: it jumps between its limits while driving straight.
using System;

namespace FS25RealFFB
{
    internal sealed class TyreRecipe
    {
        public string Name = "none";
        public double Corner;          // extra centering in a hard bend (0.5 = +50 %)
        public double CornerFull = 6;  // sideways acceleration (m/s2) for all of it
        public double Tau = 0.1;       // s: how quickly the weight builds
        public double Relief;          // how much lighter when the front slides
        public double SlideStart = 2;  // deg above normal driving where the slide starts to be felt
        public bool Spin;              // wheels can spin

        public static readonly TyreRecipe None = new TyreRecipe();

        // alwaysCenter: the player chose "always" for this vehicle (an old tractor with mechanical steering, for instance)
        public static TyreRecipe For(SteerKind kind, string typeName, string category, bool alwaysCenter)
        {
            string t = (typeName ?? "").ToLowerInvariant(), c = (category ?? "").ToUpperInvariant();
            bool bike = t.Contains("motorbike") || t.Contains("motorcycle") || t.Contains("quad") || t.Contains("atv") || c.Contains("QUAD") || c.Contains("ATV");
            if (bike) return Make("motorbike / quad", 0.25, 6, 0.08, 0.50, true);
            switch (kind)
            {
                case SteerKind.Mechanical:
                    return t.Contains("truck") || (c.Contains("TRUCK") && !c.Contains("PICKUP")) ? Make("truck", 0.50, 5, 0.20, 0.55, true) : Make("car", 0.50, 6, 0.08, 0.65, true);
                case SteerKind.Hydrostatic:
                    return alwaysCenter ? Later(Make("mechanical tractor", 0.35, 4, 0.15, 0.55, true)) : Make("hydrostatic", 0, 6, 0.1, 0, true);
                case SteerKind.Articulated: return Make("articulated", 0, 6, 0.1, 0, true);
                case SteerKind.Tracks: return Make("tracks", 0, 6, 0.1, 0, false);
                case SteerKind.Levers: return Make("levers", 0, 6, 0.1, 0, false);   // skid steers turn by spinning their wheels
                default: return None;                                                 // unknown: as before
            }
        }

        // the recorded tractor varies more in normal driving than the truck: a slide must be clearer
        private static TyreRecipe Later(TyreRecipe r) { r.SlideStart = 3; return r; }

        private static TyreRecipe Make(string n, double corner, double full, double tau, double relief, bool spin)
        {
            TyreRecipe r = new TyreRecipe(); r.Name = n; r.Corner = corner; r.CornerFull = full; r.Tau = tau; r.Relief = relief; r.Spin = spin; return r;
        }
    }

    internal sealed class TyreSense
    {
        // Slide of the front axle: the angle of the steered wheels minus the angle the vehicle really turns with
        // (wheelbase x yaw / speed), in degrees. In normal driving a part grows with the steering angle (tyres scrub): AngleShare.
        // On recordings of a truck and a tractor what is left stays below 0.7 and 2.2 deg in 99 % of the time.
        public const double MinSpeed = 2.5, AngleShare = 0.25, SlideFull = 8.0;
        public const double CornerDead = 0.5;
        // wheel spin: share of the wheel's speed that is not movement
        public const double SpinStart = 0.25, SpinFull = 0.70, SpeedAgree = 0.15, SpeedAgreeSec = 2.0;

        private string veh = "";
        private double angSm = double.NaN, agreeS, disagreeS;
        public double SlideDeg { get; private set; }     // measured, for the recording; NaN = not measured now
        public double Slide { get; private set; }        // 0..1
        public double LatAcc { get; private set; }       // m/s2, always >= 0
        public double Corner { get; private set; }       // 0..1, smoothed with the vehicle's own delay
        public double Spin { get; private set; }         // 0..1
        public double WheelSpeed { get; private set; }   // m/s of the wheel that spins most
        public bool SpeedTrusted { get { return agreeS >= SpeedAgreeSec; } }

        public TyreSense() { Reset(); }
        public void Reset() { angSm = double.NaN; agreeS = 0; disagreeS = 0; SlideDeg = double.NaN; Slide = 0; LatAcc = 0; Corner = 0; Spin = 0; WheelSpeed = 0; }

        private static bool Ok(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
        private static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }

        // Angle (rad) of the middle of the front axle and the wheelbase (m). False = the game did not send enough.
        internal static bool Geometry(TelemetryFrame f, out double angle, out double wheelbase)
        {
            angle = 0; wheelbase = 0;
            int n = f.WheelZ.Length;
            if (n < 2 || f.WheelSteerA.Length != n) return false;
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (double z in f.WheelZ) { if (!Ok(z)) return false; lo = Math.Min(lo, z); hi = Math.Max(hi, z); }
            if (hi - lo < 0.8) return false;
            double mid = (lo + hi) / 2, front = 0, rear = 0, cot = 0, sum = 0; int nf = 0, nr = 0, nc = 0;
            for (int i = 0; i < n; i++)
            {
                if (f.WheelZ[i] > hi - 0.6)
                {
                    double a = f.WheelSteerA[i];
                    if (!Ok(a) || Math.Abs(a) > 1.3) return false;
                    front += f.WheelZ[i]; sum += a; nf++;
                    if (Math.Abs(a) > 0.02) { cot += 1 / Math.Tan(a); nc++; }
                }
                else if (f.WheelZ[i] < mid) { rear += f.WheelZ[i]; nr++; }
            }
            if (nf == 0 || nr == 0) return false;
            wheelbase = front / nf - rear / nr;
            // the inner wheel turns more than the outer one: the middle is the average of the cotangents (Ackermann)
            angle = nc == nf && Math.Abs(cot) > 1e-6 ? Math.Atan(nf / cot) : sum / nf;
            return wheelbase > 0.8;
        }

        public void Update(TelemetryFrame f, TyreRecipe r, double dt)
        {
            if (f == null || dt <= 0) return;
            if (f.Vehicle != veh) { veh = f.Vehicle; Reset(); }
            double slide = 0, corner = 0, spin = 0, ang, L;
            bool data = f.Contacts > 0 && !f.ContactUnknown && !f.MpClient && Ok(f.Vz);   // multiplayer guest: no data, no force
            double v = data ? f.Vz : 0, av = Math.Abs(v);
            SlideDeg = double.NaN; LatAcc = 0;
            if (data && Ok(f.Wy))
            {
                LatAcc = Math.Abs(f.Wy) * av;
                corner = Clamp((LatAcc - CornerDead) / (r.CornerFull - CornerDead), 0, 1);
                if (Geometry(f, out ang, out L))
                {
                    // the vehicle follows its wheels with a delay: the angle is delayed alike
                    if (!Ok(angSm)) angSm = ang;
                    angSm += (ang - angSm) * Clamp(dt / 0.1, 0, 1);
                    // the wheel must be steady in its direction: while it crosses the centre there is nothing to compare
                    if (av > MinSpeed && ang * angSm > 0)
                    {
                        double real = Math.Atan(L * f.Wy / v);   // v with its sign: in reverse the vehicle turns the other way
                        SlideDeg = (Math.Sign(angSm) * (angSm - real) - AngleShare * Math.Abs(angSm)) * 180 / Math.PI;
                        // with the wheels little turned the difference cannot be large: full when the vehicle hardly turns at all
                        double full = Clamp(0.6 * Math.Abs(angSm) * 180 / Math.PI, r.SlideStart + 1.5, SlideFull);
                        slide = Clamp((SlideDeg - r.SlideStart) / (full - r.SlideStart), 0, 1);
                    }
                }
            }
            if (data && r.Spin) spin = SpinNow(f, av, dt); else WheelSpeed = 0;
            Slide += (slide - Slide) * Clamp(dt / (slide > Slide ? 0.08 : 0.20), 0, 1);
            Corner += (corner - Corner) * Clamp(dt / r.Tau, 0, 1);
            Spin += (spin - Spin) * Clamp(dt / (spin > Spin ? 0.10 : 0.20), 0, 1);
        }

        private double SpinNow(TelemetryFrame f, double av, double dt)
        {
            int n = f.WheelSpeed.Length;
            WheelSpeed = 0;
            if (n == 0 || f.WheelContact.Length != n || f.WheelX.Length != n) return 0;
            double worst = 0, slowest = double.NaN, yaw = Ok(f.Wy) ? Math.Abs(f.Wy) : 0;
            for (int i = 0; i < n; i++)
            {
                double ws = Math.Abs(f.WheelSpeed[i]);
                if (!Ok(ws) || !f.WheelContact[i]) continue;
                if (!Ok(slowest) || ws < slowest) slowest = ws;
                if (ws < 0.8) continue;
                // the fastest this wheel can go without spinning: the vehicle's speed plus its part of the turn
                double own = av + (Ok(f.WheelX[i]) ? yaw * Math.Abs(f.WheelX[i]) : 0.2 * av);
                double s = Clamp((1 - own / ws - SpinStart) / (SpinFull - SpinStart), 0, 1);
                if (s > worst || WheelSpeed == 0) WheelSpeed = ws;
                if (s > worst) worst = s;
            }
            // Not proven in game yet: used only after the wheels' speed has agreed with the vehicle's for 2 s while rolling
            if (av > 2 && Ok(slowest))
            {
                if (Math.Abs(slowest / av - 1) <= SpeedAgree) { agreeS = Math.Min(10, agreeS + dt); disagreeS = 0; }
                else if (worst <= 0) { disagreeS += dt; if (disagreeS > 3) agreeS = 0; }
            }
            return SpeedTrusted ? worst : 0;
        }
    }
}
