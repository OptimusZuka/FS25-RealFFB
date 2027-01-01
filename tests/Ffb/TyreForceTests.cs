// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// "Tyre forces", phase 1. Every force here is the one that reaches the wheel (after the mixer and the DirectInput mapper),
// not the one the engine asked for. Vehicles, tyres and wheel bases are SIMULATED with estimated values: this proves the logic
// and the stability, not how it feels.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace FS25RealFFB.Tests
{
    internal static class TyreForceTests
    {
        private static Action<string, bool> Ok;
        private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;
        private static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }

        // ------------------------------------------------------------------ simulated wheel, vehicle and chain
        internal sealed class Veh
        {
            public string Name, Type, Cat; public double M, I, A, B, Ratio, V; public SteerKind Kind; public bool Real;
            public Veh(string n, string t, string c, double m, double i, double a, double b, double wheelDeg, double v, bool real) { Name = n; Type = t; Cat = c; M = m; I = i; A = a; B = b; Ratio = 540 / wheelDeg; V = v; Real = real; Kind = CenteringRules.Classify(t, c, false, false); }
        }
        internal static readonly Veh Car = new Veh("car", "car", "CARS", 1500, 2600, 1.25, 1.35, 35, 14, false), Truck = new Veh("truck", "woodTruck", "TRUCKS", 15000, 40000, 1.6, 2.9, 40, 12, false),
            Tractor = new Veh("tractor", "tractor", "TRACTORSS", 8000, 14000, 1.4, 1.2, 40, 7, false), TractorReal = new Veh("tractor, realistic centering", "tractor", "TRACTORSS", 8000, 14000, 1.4, 1.2, 40, 7, true);

        internal sealed class Base
        {
            public string Name; public double Peak, Max, J, Fric, Visc; public bool Gear, NewC;
            public Base(string n, double p, double m, double j, double f, double c, bool g, bool nc) { Name = n; Peak = p; Max = m; J = j; Fric = f; Visc = c; Gear = g; NewC = nc; }
            public Settings Make(double feel, bool real) { Settings s = new Settings(); s.BaseNm = Peak; s.MaxNm = Max; s.GearDriven = Gear; s.NewCentering = NewC; s.TyreForces = feel; s.Texture = 0; s.Engine = 0; s.RealisticCentering = real; return s; }
        }
        internal static readonly Base CslDd = new Base("CSL DD", 8, 3, 0.02, 0.14, 0.286, false, false), CslNew = new Base("CSL DD, new centering", 8, 3, 0.02, 0.14, 0.286, false, true), G29 = new Base("G29", 2.2, 2.2, 0.03, 0.08, 0.10, true, false);

        private static double Tyre(double al, double mu, double fz) { double x = 9 * al / mu; return mu * fz * Math.Sin(1.45 * Math.Atan(x * 0.9)); }

        internal sealed class Result { public double T10, Over, Rest, Swing, Peak, MinNm, MaxNm; public List<double> T = new List<double>(), X = new List<double>(), F = new List<double>(), Slip = new List<double>(); }

        // hold(t): steering wheel angle in the hands (deg), NaN = released. mu(t): grip of the front tyres
        internal static Result Drive(Veh c, Base b, double feel, double sec, Func<double, double> hold, Func<double, double> mu, int delayMs, double x0)
        {
            Settings s = b.Make(feel, c.Real);
            FfbEngine e = new FfbEngine(); FfbMixer mx = new FfbMixer(); DiConditionMapper map = new DiConditionMapper();
            e.Recipe = TyreRecipe.For(c.Kind, c.Type, c.Cat, false);
            e.CenterFactor = c.Real && !CenteringRules.CentersInRealLife(c.Kind) ? 0 : 1;
            double g = 9.81, L = c.A + c.B, ff = c.M * g * c.B / L, fr = c.M * g * c.A / L, u = 0, w = 0, x = x0, xd = 0;
            Queue<double[]> line = new Queue<double[]>(); double[] seen = null; long seq = 0;
            Result r = new Result(); FfbOutput o = new FfbOutput(); const double dt = 0.0005;
            int warm = 3000;    // 1.5 s driving straight first: gain and filters settled
            for (int n = -warm; n < (int)(sec / dt); n++)
            {
                double t = n * dt, h = n < 0 ? (x0 == 0 ? 0 : x0) : hold(t), d = x / c.Ratio * Math.PI / 180;
                double al = d - Math.Atan2(u + c.A * w, c.V), ar = -Math.Atan2(u - c.B * w, c.V);
                double Ff = Tyre(al, n < 0 ? 0.9 : mu(t), ff), Fr = Tyre(ar, 0.9, fr);
                u += ((Ff + Fr) / c.M - c.V * w) * dt; w += (c.A * Ff - c.B * Fr) / c.I * dt;
                if ((n + warm) % 32 == 0) { line.Enqueue(new[] { d, w, u }); while (line.Count > 1 + delayMs / 16) seen = line.Dequeue(); if (seen == null) seen = line.Peek(); }
                if ((n + warm) % 10 == 0)
                {
                    TelemetryFrame f = new TelemetryFrame();
                    f.Active = true; f.Vehicle = c.Name; f.VehicleType = c.Type; f.Category = c.Cat; f.MassT = c.M / 1000; f.Wheels = 4; f.Contacts = 4; f.Surface = "road";
                    f.Vz = c.V; f.Vx = seen[2]; f.Vy = 0; f.SpeedKmh = c.V * 3.6; f.Wy = seen[1]; f.WheelSteer = seen[0]; f.Seq = ++seq; f.GameTimeMs = seq * 5;
                    Wheels4(f, seen[0], c.A, c.B);
                    e.WheelPos = x / 540.0;
                    o = map.Map(mx.Finish(e.Update(f, 5, true, 0.005, s), s, 0.005), x / 540.0, 0.005, s);
                }
                double tq = Torque(o, x, b.Peak);
                if (!double.IsNaN(h)) { x = h; xd = 0; }
                else
                {
                    double damp = Clamp(-xd / 540.0 * 7.5 * o.DamperCoef, -o.DamperSat, o.DamperSat) / 10000.0 * b.Peak;
                    double dry = b.Fric + o.FrictionSat / 10000.0 * b.Peak, net = tq + damp - b.Visc * xd * Math.PI / 180;
                    if (Math.Abs(xd) < 0.5 && Math.Abs(net) <= dry) xd = 0;
                    else
                    {
                        double a = (net - dry * Math.Sign(Math.Abs(xd) < 0.5 ? net : xd)) / b.J * 180 / Math.PI, nx = xd + a * dt;
                        if (xd != 0 && Math.Sign(nx) != Math.Sign(xd)) nx = 0;
                        xd = nx;
                    }
                    x += xd * dt;
                }
                if (n >= 0 && n % 10 == 0) { r.T.Add(t); r.X.Add(x); r.F.Add(Math.Abs(tq)); r.Slip.Add(al * 180 / Math.PI); }
            }
            int last = 0; for (int i = 0; i < r.X.Count; i++) { if (Math.Abs(r.X[i]) > 10) last = i; r.Over = Math.Max(r.Over, -r.X[i] * Math.Sign(x0)); }
            r.T10 = r.T[last]; r.Rest = Math.Abs(r.X[r.X.Count - 1]);
            double lo = double.MaxValue, hi = double.MinValue; for (int i = r.X.Count * 3 / 4; i < r.X.Count; i++) { lo = Math.Min(lo, r.X[i]); hi = Math.Max(hi, r.X[i]); }
            r.Swing = hi - lo;
            return r;
        }

        internal static void Wheels4(TelemetryFrame f, double d, double front, double rear)
        {
            double L = front + rear, tr = 1.6, l = d, rr = d;
            if (Math.Abs(d) > 1e-3) { double R = L / Math.Tan(d); l = Math.Atan(L / (R - tr / 2)); rr = Math.Atan(L / (R + tr / 2)); }
            f.WheelX = new[] { tr / 2, -tr / 2, tr / 2, -tr / 2 }; f.WheelZ = new[] { front, front, -rear, -rear }; f.WheelSteerA = new[] { l, rr, 0, 0 };
            f.WheelContact = new[] { true, true, true, true }; f.Susp = new double[] { 0, 0, 0, 0 };
        }

        internal static double Torque(FfbOutput o, double xDeg, double peak)
        {
            double sp = Clamp((o.SpringOffset - xDeg / 540.0 * 10000.0) * o.SpringCoef / 10000.0, -o.SpringSat, o.SpringSat);
            return (sp + (o.AuxNm != 0 ? o.AuxNm / peak * 10000.0 : 0)) / 10000.0 * peak;
        }

        private static readonly Func<double, double> Grip = delegate(double t) { return 0.9; }, Free = delegate(double t) { return double.NaN; };

        public static void Run(Action<string, bool> ok)
        {
            Ok = ok;
            Recipes(); Geometry(); Centering(); Bend(); Slide(); Spin(); Neutral(); Saved();
        }

        // ------------------------------------------------------------------ 1. centering: never worse than without the option
        private static void Centering()
        {
            Console.WriteLine("  release from 120 deg: time to stay within 10 deg / past the centre / rest / swing at the end");
            foreach (Base b in new[] { CslDd, CslNew, G29 })
                foreach (Veh c in new[] { Car, Truck, Tractor })
                    foreach (int delay in new[] { 48, 128 })
                    {
                        Result z = null;
                        foreach (double feel in new[] { 0.0, 0.5, 1.0 })
                        {
                            Result r = Drive(c, b, feel, 6, Free, Grip, delay, 120);
                            if (delay == 48 || feel == 1) Console.WriteLine(string.Format(Ci, "  {0,-22} {1,-8} {2,3:0} ms {3,3:0} %: {4:0.00} s  {5:0.0} deg  {6:0.0} deg  {7:0.00} deg", b.Name, c.Name, delay, feel * 100, r.T10, r.Over, r.Rest, r.Swing));
                            if (feel == 0) { z = r; continue; }
                            Ok(string.Format(Ci, "centering: {0}, {1}, {2} ms, {3:0} %: as fast, no further past the centre, same rest, no swing", b.Name, c.Name, delay, feel * 100),
                                r.T10 <= z.T10 + 0.02 && r.Over <= z.Over + 0.5 && r.Rest <= z.Rest + 0.5 && r.Swing <= Math.Max(0.1, z.Swing + 0.1));
                        }
                    }
            foreach (Base b in new[] { CslDd, G29 })
            {
                Result a = Drive(TractorReal, b, 0, 3, Free, Grip, 48, 120), c = Drive(TractorReal, b, 1, 3, Free, Grip, 48, 120);
                Ok("centering: a vehicle that does not center still does not (" + b.Name + ")", a.X[a.X.Count - 1] > 118 && c.X[c.X.Count - 1] == a.X[a.X.Count - 1]);
            }
            foreach (Veh c in new[] { Car, Truck, Tractor })
                for (int k = 0; k < 2; k++)
                {
                    Base b = k == 0 ? CslDd : G29; double worst = 0;
                    foreach (double ang in new[] { 2.0, 5.0, 10.0 })
                    {
                        Result a = Drive(c, b, 0, 2, delegate(double t) { return ang; }, Grip, 48, ang), d = Drive(c, b, 1, 2, delegate(double t) { return ang; }, Grip, 48, ang);
                        worst = Math.Max(worst, Math.Abs(a.F[a.F.Count - 1] - d.F[d.F.Count - 1]));
                    }
                    Ok("centering: near the centre the force is exactly today's (" + b.Name + ", " + c.Name + ")", worst < 1e-9);
                }
        }

        // ------------------------------------------------------------------ 2. weight in a bend
        private static double Held(Veh c, Base b, double feel, double deg) { Result r = Drive(c, b, feel, 3, delegate(double t) { return Math.Min(deg, deg * t * 2); }, Grip, 48, 0); return r.F[r.F.Count - 1]; }

        private static void Bend()
        {
            foreach (Base b in new[] { CslDd, CslNew, G29 })
                foreach (Veh c in new[] { Car, Truck })
                {
                    double a0 = Held(c, b, 0, 70), a5 = Held(c, b, 0.5, 70), a1 = Held(c, b, 1, 70);
                    Console.WriteLine(string.Format(Ci, "  bend, 70 deg held: {0,-22} {1,-6} {2:0.00} -> {3:0.00} -> {4:0.00} Nm (0 / 50 / 100 %)", b.Name, c.Name, a0, a5, a1));
                    Ok("bend: heavier at the wheel, gradual, never above +50 % (" + b.Name + ", " + c.Name + ")", a1 > a0 * 1.15 && a1 <= a0 * 1.505 && a5 > a0 && a5 < a1);
                }
            Ok("bend: a tractor is not changed", Math.Abs(Held(Tractor, CslDd, 1, 70) - Held(Tractor, CslDd, 0, 70)) < 1e-9);
            Ok("bend: the truck builds its weight more slowly than the car", Rise(Truck) > Rise(Car) + 0.1);
        }
        private static double Rise(Veh v)   // the same sudden bend for both: seconds to 90 % of the weight
        {
            TyreSense q = new TyreSense(); TyreRecipe r = TyreRecipe.For(v.Kind, v.Type, v.Cat, false);
            for (int i = 1; i < 1000; i++) { q.Update(Plain("road", 10, 0.2, 10 * Math.Tan(0.2) / 2.6), r, 0.005); if (q.Corner > 0.9) return i * 0.005; }
            return 9;
        }

        // ------------------------------------------------------------------ 3. front sliding
        private static void Slide()
        {
            foreach (Base b in new[] { CslDd, CslNew, G29 })
                foreach (Veh c in new[] { Car, Truck })
                {
                    Result r = Drive(c, b, 1, 6, delegate(double t) { return Math.Min(90, 90 * t); }, delegate(double t) { return t > 2 && t < 3.4 ? 0.10 : 0.9; }, 48, 0);
                    Result off = Drive(c, b, 0, 6, delegate(double t) { return Math.Min(90, 90 * t); }, delegate(double t) { return t > 2 && t < 3.4 ? 0.10 : 0.9; }, 48, 0);
                    double before = 0, min = 99, half = 9, tyre = 9, after = r.F[r.F.Count - 1], o0 = 0, omin = 99;
                    for (int i = 0; i < r.T.Count; i++) { if (r.T[i] < 1.99) { before = r.F[i]; o0 = off.F[i]; } else if (r.T[i] < 3.4) { min = Math.Min(min, r.F[i]); omin = Math.Min(omin, off.F[i]); } }
                    for (int i = 0; i < r.T.Count; i++) if (r.T[i] > 2 && r.T[i] < 3.4 && r.F[i] < (before + min) / 2) { half = r.T[i] - 2; break; }
                    // a heavy vehicle keeps turning for a while after the grip is gone: the tyre itself needs time to slide
                    for (int i = 0; i < r.T.Count; i++) if (r.T[i] > 2 && Math.Abs(r.Slip[i]) > 4) { tyre = r.T[i] - 2; break; }
                    Console.WriteLine(string.Format(Ci, "  front slides: {0,-22} {1,-6} {2:0.00} -> {3:0.00} Nm, half of it in {4:0.00} s (the tyre passes 4 deg of slip at {8:0.00} s), back to {5:0.00} Nm (option off: {6:0.00} -> {7:0.00})", b.Name, c.Name, before, min, half, after, o0, omin, tyre));
                    Ok("slide: the wheel goes light and the weight comes back (" + b.Name + ", " + c.Name + ")", min < 0.67 * before && min > 0.02 && half < (c == Truck ? 0.60 : 0.35) && after > 0.95 * before);
                }
            Ok("slide: nothing changes in a tractor in this phase", SameRun(Tractor));
            // fast steering with grip, as in an avoiding move, is not a slide
            TyreSense q = new TyreSense(); double ang, lag = 0, worst = 0; TyreRecipe rc = TyreRecipe.For(SteerKind.Mechanical, "car", "CARS", false);
            for (int i = 0; i < 1600; i++)
            {
                ang = 0.30 * Math.Sin(i * 0.005 * 2 * Math.PI * 0.5); lag += (ang - lag) * 0.005 / 0.12;
                TelemetryFrame f = Plain("road", 14, ang, 14 * Math.Tan(lag) / 2.6); q.Update(f, rc, 0.005); worst = Math.Max(worst, q.Slide);
            }
            Ok("slide: fast steering with grip is not a slide (" + worst.ToString("0.00", Ci) + ")", worst < 0.15);
            TyreSense back = new TyreSense(); double rv = 0;
            for (int i = 0; i < 600; i++) { back.Update(Plain("road", -4, 0.4, -4 * Math.Tan(0.4) / 2.6), rc, 0.005); rv = Math.Max(rv, back.Slide); }
            Ok("slide: reversing is not a slide", rv == 0);
        }
        private static bool SameRun(Veh c)
        {
            Func<double, double> h = delegate(double t) { return Math.Min(90, 90 * t); }, m = delegate(double t) { return t > 2 && t < 3.4 ? 0.10 : 0.9; };
            Result a = Drive(c, CslDd, 0, 4, h, m, 48, 0), b = Drive(c, CslDd, 1, 4, h, m, 48, 0);
            for (int i = 0; i < a.F.Count; i++) if (a.F[i] != b.F[i]) return false;
            return true;
        }

        private static long seqNo; private static double ms;
        private static TelemetryFrame Plain(string surface, double v, double ang, double wy)
        {
            TelemetryFrame f = new TelemetryFrame();
            f.Active = true; f.Vehicle = "T"; f.VehicleType = "car"; f.Category = "CARS"; f.MassT = 2; f.Wheels = 4; f.Contacts = 4; f.Surface = surface;
            f.Vz = v; f.Vx = 0; f.Vy = 0; f.SpeedKmh = Math.Abs(v) * 3.6; f.Wy = wy; f.WheelSteer = ang; f.Seq = ++seqNo; f.GameTimeMs = ms += 5;
            Wheels4(f, ang, 1.3, 1.3);
            return f;
        }

        // ------------------------------------------------------------------ 4. geometry
        private static void Geometry()
        {
            double a, L; bool all = true;
            foreach (double d in new[] { -0.5, -0.1, 0.03, 0.2, 0.55 }) { TelemetryFrame f = Plain("road", 5, d, 0); all &= TyreSense.Geometry(f, out a, out L) && Math.Abs(a - d) < 0.002 && Math.Abs(L - 2.6) < 1e-9; }
            Ok("geometry: middle of the axle from the two front wheels, wheelbase from their positions", all);
            TelemetryFrame fh = new TelemetryFrame(); fh.WheelZ = new[] { 3.06, 3.06, -0.84, -0.84, -2.21, -2.21 }; fh.WheelSteerA = new[] { 0.3, 0.27, 0, 0, 0, 0 };
            Ok("geometry: the recorded FH16 (3 axles): 4.6 m", TyreSense.Geometry(fh, out a, out L) && Math.Abs(L - 4.585) < 0.01);
            fh.WheelZ = new[] { 0.71, -0.72, -0.72 }; fh.WheelSteerA = new[] { 0.2, 0, 0 };
            Ok("geometry: motorbike (one front wheel)", TyreSense.Geometry(fh, out a, out L) && Math.Abs(a - 0.2) < 1e-9 && Math.Abs(L - 1.43) < 0.01);
            fh.WheelZ = new[] { 1.0, double.NaN }; fh.WheelSteerA = new[] { 0.1, 0 };
            Ok("geometry: missing data is refused", !TyreSense.Geometry(fh, out a, out L) && !TyreSense.Geometry(new TelemetryFrame(), out a, out L));
        }

        // ------------------------------------------------------------------ 5. wheel spin
        private static void Spin()
        {
            foreach (Base b in new[] { CslDd, G29 })
            {
                double calm, spin, sense; SpinRun(b, TractorReal, 1, 6, 0, 1, out calm, out spin, out sense);
                Console.WriteLine(string.Format(Ci, "  wheels spinning: {0}, tractor with realistic centering: {1:0.00} -> {2:0.00} Nm of vibration", b.Name, calm, spin));
                Ok("spin: felt also in a tractor without centering (" + b.Name + ")", sense > 0.9 && spin > calm + (b.Gear ? 0.02 : 0.2) && spin < b.Max);
            }
            double c, s, q;
            SpinRun(CslDd, TractorReal, 0, 6, 0, 1, out c, out s, out q); double off = s;
            SpinRun(CslDd, TractorReal, 0, 1, 0, 1, out c, out s, out q);
            Ok("spin: nothing with the option off", Math.Abs(off - s) < 0.05);   // the ground texture has its own random part
            SpinRun(CslDd, TractorReal, 1, 6, 0, 3, out c, out s, out q);
            Ok("spin: wheel speeds that do not agree with the vehicle are never used", q == 0);
            SpinRun(CslDd, TractorReal, 1, 1.18, 0.9, 1, out c, out s, out q);
            Ok("spin: the outer wheel of a tight bend is not spinning", q == 0);
            SpinRun(CslDd, TractorReal, 1, 0, 0, 1, out c, out s, out q);
            Ok("spin: locked wheels are not spinning", q == 0);
        }
        // rolls 4 s at 4 m/s with agreeing wheel speeds (x scale), then 1.5 s at 1 m/s (or the same bend) with the wheels at "ws" m/s
        private static void SpinRun(Base b, Veh v, double feel, double ws, double yaw, double scale, out double calm, out double spin, out double sense)
        {
            Settings s = b.Make(feel, true); s.Texture = 0.6; FfbEngine e = new FfbEngine(); FfbMixer m = new FfbMixer(); DiConditionMapper map = new DiConditionMapper(); e.CenterFactor = 0;
            e.Recipe = TyreRecipe.For(v.Kind, v.Type, v.Cat, false); calm = 0; spin = 0;
            for (int i = 0; i < 1100; i++)
            {
                bool two = i >= 800; double sp = two ? 1 : 4;
                TelemetryFrame f = Plain(two ? "soft" : "road", sp, 0, two ? yaw : 0); double w = (two ? ws : sp) * scale;
                f.WheelSpeed = new[] { two ? Math.Min(w, sp) : w, two ? Math.Min(w, sp) : w, w, w };
                FfbOutput o = map.Map(m.Finish(e.Update(f, 5, true, 0.005, s), s, 0.005), 0, 0.005, s); double nm = o.SineMag / 10000.0 * b.Peak;
                if (i >= 600 && i < 800) calm = Math.Max(calm, nm); if (i >= 1000) spin = Math.Max(spin, nm);
            }
            sense = e.Tyres.Spin;
        }

        // ------------------------------------------------------------------ 6. types and neutral cases
        private static void Recipes()
        {
            Func<string, string, bool, string> n = delegate(string t, string c, bool always) { return TyreRecipe.For(CenteringRules.Classify(t, c, false, false), t, c, always).Name; };
            Ok("types: truck, car, pickup, motorbike (names seen in real logs)", n("woodTruck", "TRUCKS", false) == "truck" && n("car", "CARS", false) == "car" && n("pickup", "PICKUPS", false) == "car" && n("motorbike", "CARS", false).StartsWith("motorbike"));
            Ok("types: tractor and harvester are hydrostatic; \"always center\" makes them mechanical", n("tractor", "TRACTORSS", false) == "hydrostatic" && n("combineDrivable", "HARVESTERS", false) == "hydrostatic" && n("tractor", "TRACTORSS", true) == "mechanical tractor");
            TyreRecipe tr = TyreRecipe.For(SteerKind.Tracks, "x", "y", false), le = TyreRecipe.For(SteerKind.Levers, "x", "y", false), un = TyreRecipe.For(SteerKind.Unknown, "x", "y", false), ar = TyreRecipe.For(SteerKind.Articulated, "x", "y", false);
            Ok("types: tracks, levers and unknown get nothing; articulated only wheel spin", tr.Corner + tr.Relief + le.Corner + le.Relief + un.Corner + un.Relief + ar.Corner + ar.Relief == 0 && !tr.Spin && !le.Spin && !un.Spin && ar.Spin);
            Ok("types: a motorbike is lighter than a car", TyreRecipe.For(SteerKind.Mechanical, "motorbike", "CARS", false).Corner < TyreRecipe.For(SteerKind.Mechanical, "car", "CARS", false).Corner);
        }

        private static void Neutral()
        {
            Settings s0 = CslDd.Make(0, false), s1 = CslDd.Make(1, false); TyreRecipe car = TyreRecipe.For(SteerKind.Mechanical, "car", "CARS", false);
            FfbEngine a = new FfbEngine(), b = new FfbEngine(); a.Recipe = b.Recipe = car; bool same = true, air = true;
            for (int i = 0; i < 800; i++)
            {
                TelemetryFrame f = Plain("unknown", 10, 0.3, i < 400 ? 1.2 : 0.1); f.Session = "client"; f.Contacts = 0; f.ContactUnknown = true;
                a.WheelPos = b.WheelPos = 0.2; same &= a.Update(f, 5, true, 0.005, s0).SpringNm == b.Update(f, 5, true, 0.005, s1).SpringNm;
            }
            Ok("neutral: multiplayer guest = exactly as before", same);
            a = new FfbEngine(); b = new FfbEngine(); a.Recipe = b.Recipe = car; a.WheelPos = b.WheelPos = 0.2;
            for (int i = 0; i < 400; i++) { TelemetryFrame f = Plain("air", 10, 0.3, 0.1); f.Contacts = 0; air &= a.Update(f, 5, true, 0.005, s0).SpringNm == b.Update(f, 5, true, 0.005, s1).SpringNm; }
            Ok("neutral: in the air = exactly as before", air);

            // the GPS / AI keeps its target and its force
            bool gps = true; a = new FfbEngine(); b = new FfbEngine(); a.Recipe = b.Recipe = car; s0.FollowGps = s1.FollowGps = true; FfbMixer m0 = new FfbMixer(), m1 = new FfbMixer(); DiConditionMapper p0 = new DiConditionMapper(), p1 = new DiConditionMapper();
            for (int i = 0; i < 1200; i++)
            {
                TelemetryFrame f = Plain("field", 8, 0.3, i % 400 < 200 ? 0.9 : 0.1); f.Auto = 2; f.Steer = -0.3; a.WheelPos = b.WheelPos = 0.1;
                FfbOutput x = p0.Map(m0.Finish(a.Update(f, 5, true, 0.005, s0), s0, 0.005), 0.1, 0.005, s0), y = p1.Map(m1.Finish(b.Update(f, 5, true, 0.005, s1), s1, 0.005), 0.1, 0.005, s1);
                gps &= x.SpringSat == y.SpringSat && x.SpringCoef == y.SpringCoef && x.SpringOffset == y.SpringOffset && x.DamperSat == y.DamperSat;
            }
            Ok("neutral: GPS / AI following is not touched", gps && a.Following && b.Following);

            // another vehicle: nothing of the last one remains
            TyreSense t = new TyreSense(); for (int i = 0; i < 400; i++) t.Update(Plain("road", 12, 0.5, 0.05), car, 0.005); double before = t.Slide;
            TelemetryFrame g = Plain("road", 12, 0, 0); g.Vehicle = "other"; t.Update(g, car, 0.005);
            Ok("neutral: changing vehicle starts from zero", before > 0.9 && t.Slide == 0 && t.Corner < 0.01);
        }

        private static void Saved()
        {
            Settings s = new Settings(); s.TyreForces = 0.4;
            Ok("setting: off by default, saved, read back and limited", new Settings().TyreForces == 0 && s.ToText().Contains("TyreForces=0.4") && Settings.FromLines(new[] { "TyreForces=0.4" }).TyreForces == 0.4 && Settings.FromLines(new[] { "TyreForces=7" }).TyreForces == 1);
        }
    }
}
