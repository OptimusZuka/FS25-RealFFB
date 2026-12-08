// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.20 Advanced FFB tests (no hardware). Parity values come from tools/sim/make_parity.py (the simulator's own code).
using System;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace FS25RealFFB.Tests
{
    internal static class AdvancedFfbTests
    {
        private static Action<string, bool> ok;

        private static bool Near(double a, double b, double tol) { return Math.Abs(a - b) <= tol * Math.Max(1.0, Math.Abs(b)); }

        public static void Run(Action<string, bool> check)
        {
            ok = check;
            Parity();
            ClassicIdentical();
            AdvancedBounds();
            Misc();
            R7Parity();
            MixMapParity();
            R7Engine();
        }

        // ---------------------------------------------------------------- C# == simulator
        private static void Parity()
        {
            double[,] hashCases = {
                { 0, 1, 0.536549108568579 },
                { -3, 5, 0.9946924750693142 },
                { 123456, 2147483647, -0.9772761040367186 },
                { 77, 3000000000, -0.1171371047385037 },
            };
            for (int i = 0; i < hashCases.GetLength(0); i++)
                ok("adv: hash parity " + i, TerrainNoise.Hash((long)hashCases[i, 0], (long)hashCases[i, 1]) == hashCases[i, 2]);

            double[,] slopeCases = {
                { 0.0, 5.0, 1234567, 20, 35, 1.0, 0.0 },
                { 3.71, 8.3, 7654321, 20, 35, 1.0, 0.7929448719405816 },
                { 125.234, 2.2, 99, 20, 35, 4.0, -1.1676162945981314 },
                { 987.65, 11.0, 2147483000, 20, 35, 0.5, 0.08914605325349145 },
                { 0.061, 0.9, 1234574, 20, 35, 0.25, 0.8527161144772705 },
                { 55.5, 14.0, 42, 20, 35, 2.0, 1.2955230007355567 },
            };
            for (int i = 0; i < slopeCases.GetLength(0); i++)
            {
                double got = TerrainNoise.Slope(slopeCases[i, 0], slopeCases[i, 1], (long)slopeCases[i, 2], slopeCases[i, 3], slopeCases[i, 4], slopeCases[i, 5]);
                ok("adv: slope parity " + i + " (" + got.ToString("R", CultureInfo.InvariantCulture) + ")", Near(got, slopeCases[i, 6], 1e-12));
            }

            double[,] stepCases = {   // step, terrain Nm, amp, freq
                { 0, -0.0005225930270528748, 1.0, 1.1716059672287245 },
                { 1, -0.0013838898867166477, 1.003279194187814, 1.1716059672287245 },
                { 2, -0.0024467770458772697, 1.010027096387724, 1.1716059672287245 },
                { 10, -0.010193728592676289, 1.216189245895532, 1.1716059672287245 },
                { 299, 0.00457331380485651, 1.1996619643880164, 0.8345948240880903 },
                { 300, -0.028905916497163016, 1.1990634459803904, 0.8345948240880903 },
                { 301, -0.05319146275674676, 1.1984670185438775, 0.8345948240880903 },
                { 777, -0.09856100911122095, 1.207770186967777, 0.8239837972467318 },
                { 1200, 0.029879073935948408, 0.7215016575496489, 0.7019204200272111 },
                { 1499, 0.031291527079015544, 0.9453039365555814, 0.7000000528195228 },
            };
            AdvancedDetail d = new AdvancedDetail();
            AdvancedParams p = new AdvancedParams();
            p.Gain = 0.3; p.Cap = 0.2; p.HpHz = 3.0; p.MaxLambda = 1.0; p.Enhanced = true;
            d.P = p;
            double dist = 0, dt = 0.005;
            int row = 0, bad = 0;
            for (int k = 0; k < 1500; k++)
            {
                double v = 0.5 + 10.0 * k / 1500.0;
                dist += v * dt;
                double sL = TerrainNoise.Slope(dist, v, 1234567, 20, 35, 1.0);
                double sR = TerrainNoise.Slope(dist, v, 7654321, 20, 35, 1.0);
                double sS = TerrainNoise.Slope(dist, v, 1234574, 20, 35, 0.25);
                double rough = (k / 300) % 2 == 0 ? 0.6 : 0.08;
                double t = d.StepFromSlopes(v, dt, sL, sR, sS, rough, rough, 0.6, 10.0, 3.0, false);
                if (row < stepCases.GetLength(0) && (int)stepCases[row, 0] == k)
                {
                    if (!Near(t, stepCases[row, 1], 1e-9) || !Near(d.EnhAmp, stepCases[row, 2], 1e-9) || !Near(d.EnhFreq, stepCases[row, 3], 1e-9))
                    {
                        bad++;
                        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  step {0}: {1:R} {2:R} {3:R}", k, t, d.EnhAmp, d.EnhFreq));
                    }
                    row++;
                }
            }
            ok("adv: step parity with the simulator (terrain, Enhanced amplitude and frequency)", bad == 0 && row == stepCases.GetLength(0));
        }

        // ---------------------------------------------------------------- telemetry used by the engine tests
        private static TelemetryFrame Frame(int i, double kmh, string surf, double t)
        {
            // 4 wheels: front pair at z=1.5 (x = +-0.9), rear at z=-1.2
            double sl = 0.03 * Math.Sin(t * 7.1) + 0.01 * Math.Sin(t * 23.0), sr = 0.03 * Math.Sin(t * 6.3 + 1) + 0.012 * Math.Sin(t * 19.0);
            string w = string.Format(CultureInfo.InvariantCulture,
                "1,{0},{1:0.#####},0.1,0.9,1.5;1,{0},{2:0.#####},0.1,-0.9,1.5;1,{0},0.01,0,0.9,-1.2;1,{0},0.01,0,-0.9,-1.2", surf, sl, sr);
            string line = string.Format(CultureInfo.InvariantCulture,
                "RFFB|1|seq={0}|t={1:0}|act=1|veh=Tester|vtype=tractor|cat=TRACTORSL|ses=sp|spd={2:0.###}|mass=7.5|vx=0.1|vy={3:0.####}|vz={4:0.###}|wz={5:0.####}|rpm=1500|load=0.4|eng=1|mst=3|w={6}",
                i, 1000 + t * 1000, kmh, 0.05 * Math.Sin(t * 9), kmh / 3.6, 0.02 * Math.Sin(t * 3), w);
            TelemetryFrame f = TelemetryServer.ParseLine(line);
            f.SuspSpreadRate = 0.4 * Math.Cos(t * 7.1) - 0.3 * Math.Cos(t * 6.3 + 1);
            f.VertAcc = 1.5 * Math.Sin(t * 13); f.RollAcc = 0.2 * Math.Sin(t * 5);
            return f;
        }

        private static Settings Dd() { Settings s = new Settings(); s.BaseNm = 8; s.MaxNm = 3; s.GearDriven = false; s.ForceScale = 1; return s; }

        private static void SetRng(object engine, int seed)
        {
            FieldInfo fi = engine.GetType().GetField("rng", BindingFlags.NonPublic | BindingFlags.Instance);
            fi.SetValue(engine, new Random(seed));
        }

        private static string Diff(ForceRequest a, ForceRequest b)
        {
            foreach (FieldInfo fi in typeof(ForceRequest).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object x = fi.GetValue(a), y = fi.GetValue(b);
                if (x == null && y == null) continue;
                if (x == null || !x.Equals(y)) return fi.Name + ": " + x + " vs " + y;
            }
            return null;
        }

        // Classic (Advanced off, Lab default) == frozen 0.19 copy, every field, every step, several scenarios.
        private static void ClassicIdentical()
        {
            string[] surfs = { "field", "road", "soft" };
            bool[] gears = { false, true };
            int compared = 0; string firstDiff = null;
            foreach (bool gear in gears)
                foreach (string surf in surfs)
                {
                    Settings s = Dd();
                    if (gear) { s.BaseNm = 2.2; s.MaxNm = 2.2; s.GearDriven = true; }
                    FfbEngine e = new FfbEngine(); FfbEngineReference r = new FfbEngineReference();
                    SetRng(e, 42); SetRng(r, 42);
                    double dt = 0.005;
                    TelemetryFrame f = null;
                    for (int k = 0; k < 3000; k++)
                    {
                        double t = k * dt;
                        if (k % 4 == 0) f = Frame(k / 4 + 1, 4 + 20 * (0.5 + 0.5 * Math.Sin(t * 0.7)), k > 1500 && surf == "field" ? "road" : surf, t);
                        e.WheelPos = r.WheelPos = 0.2 * Math.Sin(t * 1.3);
                        e.CenterFactor = r.CenterFactor = k > 2200 ? 0.0 : 1.0;
                        ForceRequest a = e.Update(f, 10, true, dt, s);
                        ForceRequest b = r.Update(f, 10, true, dt, s);
                        string d = Diff(a, b);
                        if (d != null && firstDiff == null) firstDiff = surf + (gear ? "/gear" : "/dd") + " step " + k + " " + d;
                        compared++;
                    }
                }
            if (firstDiff != null) Console.WriteLine("  " + firstDiff);
            ok("adv: Classic identical to the frozen 0.19 engine (" + compared + " steps, all fields)", firstDiff == null);
        }

        // Advanced on: steering forces identical to Classic; terrain bounded, zero mean, only in the constant force.
        private static void AdvancedBounds()
        {
            foreach (string mode in new[] { "conservative", "enhanced" })
            {
                Settings s = Dd();
                FfbEngine e = new FfbEngine(); FfbEngineReference r = new FfbEngineReference();
                SetRng(e, 7); SetRng(r, 7);
                AdvancedParams p = new AdvancedParams();
                p.Gain = 0.45; p.Cap = 0.3; p.HpHz = 3.0; p.MaxLambda = 1.0; p.Enhanced = mode == "enhanced";
                e.Advanced = true; e.Adv.P = p; e.AdvSteerKind = AdvSteer.Assisted;
                bool steerSame = true, capOk = true, onlyConst = true, texOk = true;
                double sum = 0, sum2 = 0, texA = 0, texC = 0; int n = 0;
                double dt = 0.005; TelemetryFrame f = null;
                for (int k = 0; k < 6000; k++)
                {
                    double t = k * dt;
                    if (k % 4 == 0) f = Frame(k / 4 + 1, 18, "field", t);
                    e.WheelPos = r.WheelPos = 0.1 * Math.Sin(t);
                    ForceRequest a = e.Update(f, 10, true, dt, s);
                    ForceRequest b = r.Update(f, 10, true, dt, s);
                    if (a.SpringNm != b.SpringNm || a.SpringK != b.SpringK || a.DamperNm != b.DamperNm || a.DamperK != b.DamperK || a.FrictionNm != b.FrictionNm || a.SpringOffset != b.SpringOffset) steerSame = false;
                    if (Math.Abs(e.AdvTerrainNm) > p.Cap * s.MaxNm + 1e-12) capOk = false;
                    if (Math.Abs(a.BumpNm - (b.BumpNm + e.AdvTerrainNm)) > 1e-12) onlyConst = false;
                    if (mode == "conservative" && (a.TextureNm != b.TextureNm || a.TextureHz != b.TextureHz)) texOk = false;
                    if (mode == "enhanced" && (a.TextureNm > b.TextureNm * p.AmpMax + 1e-12 || a.TextureHz < 4 || a.TextureHz > 60)) texOk = false;
                    if (k > 400) { sum += e.AdvTerrainNm; sum2 += e.AdvTerrainNm * e.AdvTerrainNm; n++; texA += a.TextureNm; texC += b.TextureNm; }
                }
                double mean = sum / n, rms = Math.Sqrt(sum2 / n);
                ok("adv " + mode + ": centering, damping and friction identical to Classic", steerSame);
                ok("adv " + mode + ": terrain torque within its cap", capOk);
                ok("adv " + mode + ": terrain only in the constant force", onlyConst);
                ok("adv " + mode + ": texture rule (Conservative = Classic; Enhanced <= 1.4x, 4-60 Hz)", texOk);
                ok("adv " + mode + ": terrain torque has ~zero mean (" + mean.ToString("0.0000", CultureInfo.InvariantCulture) + " Nm, rms " + rms.ToString("0.000", CultureInfo.InvariantCulture) + ")", Math.Abs(mean) < 0.1 * rms && rms > 0.01);
                if (mode == "enhanced")
                    ok("adv enhanced: mean texture not above Classic's (+3 % tolerance): " + (texA / texC).ToString("0.000", CultureInfo.InvariantCulture), texA <= texC * 1.03);
            }
        }

        private static void Misc()
        {
            // parked: nothing
            AdvancedDetail d = new AdvancedDetail(); d.P = AdvancedParams.Conservative();
            double t0 = 0;
            for (int i = 0; i < 200; i++) t0 = d.Step(0.1, 0.005, 0.6, 0.6, 1.0, 25, 3, false);
            ok("adv: parked gives no terrain torque", t0 == 0 && d.Distance == 0);
            // no link (hydrostatic, centering off): nothing
            d.Reset(); double mx = 0;
            for (int i = 0; i < 2000; i++) mx = Math.Max(mx, Math.Abs(d.Step(5, 0.005, 0.6, 0.6, 0.0, 8, 3, false)));
            ok("adv: no mechanical link gives no terrain torque", mx == 0);
            // field >> road
            double rf = RmsOn(0.6), rr = RmsOn(0.08);
            ok("adv: field terrain >= 4x road (" + (rf / Math.Max(rr, 1e-9)).ToString("0.0", CultureInfo.InvariantCulture) + "x)", rf >= 4 * rr);
            // octave fade: at high speed the 0.12 m octave (>= 35 Hz) is gone
            ok("adv: fade", TerrainNoise.Fade(36, 20, 35) == 0 && TerrainNoise.Fade(19, 20, 35) == 1);
            // front pair by position (wheels listed rear first)
            TelemetryFrame f = TelemetryServer.ParseLine("RFFB|1|seq=1|t=1|act=1|veh=V|spd=10|w=1,road,0,0,0.9,-1.2;1,road,0,0,-0.9,-1.2;1,field,0,0.1,0.9,1.6;0,field,0,0.1,-0.9,1.6");
            int l, r; AdvancedDetail.FrontPair(f, out l, out r);
            ok("adv: front pair found by position", l == 2 && r == 3);
            ok("adv: per-wheel surface parsed (air without contact)", f.WheelSurf.Length == 4 && f.WheelSurf[2] == "field" && f.WheelSurf[3] == "air");
            // multiplayer client: nothing
            Settings s = Dd(); FfbEngine e = new FfbEngine(); e.Advanced = true;
            double mxc = 0;
            for (int k = 0; k < 800; k++)
            {
                TelemetryFrame g = Frame(k + 1, 20, "field", k * 0.005); g.Session = "client";
                e.Update(g, 10, true, 0.005, s); mxc = Math.Max(mxc, Math.Abs(e.AdvTerrainNm));
            }
            ok("adv: multiplayer client gives no terrain torque", mxc == 0);
            // lab masks only remove
            FfbLabMask m = new FfbLabMask(); m.Texture = false; m.Centering = false;
            ForceRequest q = new ForceRequest(); q.SpringNm = 1; q.SpringK = 0.5; q.TextureNm = 0.4; q.DamperNm = 0.2; q.EngineNm = 0.1;
            m.Apply(q);
            ok("adv: lab mask only removes", q.SpringNm == 0 && q.TextureNm == 0 && q.DamperNm == 0.2 && q.EngineNm == 0.1 && new FfbLabMask().IsDefault);
            // settings round trip, unknown values safe
            string txt = string.Join("\n", new[] { "FfbMode=enhanced" });
            Settings b = Settings.FromLines(txt.Split('\n'));
            ok("adv: FfbMode read back", b.FfbMode == "enhanced" && Settings.NormalizeMode("weird") == "classic" && Settings.NormalizeMode("advanced") == "conservative" && new Settings().FfbMode == "classic");
            // recorder: every row has every field
            SessionRecorder rec = new SessionRecorder();
            string p = rec.Start("test");
            for (int i = 0; i < 3; i++) { if (i == 1) rec.Marker(2); object[] v = new object[SessionRecorder.FieldCount - 2]; for (int j = 0; j < v.Length; j++) v[j] = j % 2 == 0 ? (object)(j * 0.5) : "x,y"; rec.Row(v); System.Threading.Thread.Sleep(25); }
            rec.Stop("test");
            bool rowsOk = true; int rows = 0;
            foreach (string line in File.ReadAllLines(p))
            {
                if (line.StartsWith("#") || line.StartsWith("t_s")) continue;
                rows++;
                if (line.Split(',').Length != SessionRecorder.FieldCount) rowsOk = false;
            }
            try { File.Delete(p); } catch { }
            ok("adv: recorder rows have all " + SessionRecorder.FieldCount + " fields (" + rows + " rows)", rowsOk && rows == 3);
        }

        private static double RmsOn(double rough)
        {
            AdvancedDetail d = new AdvancedDetail(); AdvancedParams p = new AdvancedParams();
            p.Gain = 0.3; p.Cap = 0.3; p.HpHz = 3; p.MaxLambda = 1.0; d.P = p;
            double s2 = 0; int n = 0;
            for (int i = 0; i < 4000; i++) { double t = d.Step(5, 0.005, rough, rough, 0.6, 10, 3, false); if (i > 400) { s2 += t * t; n++; } }
            return Math.Sqrt(s2 / n);
        }

        // ---------------------------------------------------------------- round 7
        private static void R7Parity()
        {
            double[,] r7Cases = {   // step, structural, directional, bg, over
                { 0, 0.0, 0.0, 0.75, 0.0 },
                { 1, 0.013170035578891948, 0.0006415652413523662, 0.75, 0.0 },
                { 50, -0.05877472309260114, 0.0006565285603370313, 0.4845356705401155, 0.707904878559692 },
                { 399, -0.01933605249655075, -0.03931494771998023, 0.75, 0.0 },
                { 401, 0.04957381258688161, -0.02948731254389629, 0.75, 0.0 },
                { 405, -0.018025551084953604, 0.0015729815486888734, 0.75, 0.0 },
                { 600, 0.009516664301291975, -0.005325254594241286, 0.75, 0.0 },
                { 710, -0.00010351783052700079, -0.0017731337919492868, 0.75, 0.0 },
                { 760, -0.016825805351217776, 0.022936149108375423, 0.75, 0.0 },
                { 999, 0.009840046012115806, -0.0005941653756092396, 0.75, 0.0 },
                { 1100, 3.6961847996558204e-28, -6.715962415470253e-15, 0.75, 0.0 },
            };
            AdvancedR7 a = new AdvancedR7();
            R7Params p = new R7Params(); p.Bg = 0.75; p.Ks = 0.5; p.Kd = 0.4; p.Duck = 0.5; p.HpC = 6.0; p.ReplaceMech = true;
            a.P = p; a.Reset();
            int row = 0, bad = 0;
            for (int k = 0; k < 1200; k++)
            {
                double t = k * 0.005;
                double fl = 20 + 5 * Math.Sin(t * 37) + 3 * Math.Sin(t * 91) + (k >= 400 && k < 404 ? 8 : 0);
                double fr = 21 + 4 * Math.Sin(t * 29 + 1) + 2 * Math.Sin(t * 120);
                if (k >= 700 && k < 720) fl = double.NaN;
                double v = k < 1000 ? 6.0 : 0.1;
                a.Step(0.005, fl, fr, v, false, 0.6, 10.0, true);
                if (row < r7Cases.GetLength(0) && (int)r7Cases[row, 0] == k)
                {
                    if (Math.Abs(a.Structural - r7Cases[row, 1]) > 1e-9 || Math.Abs(a.Directional - r7Cases[row, 2]) > 1e-9
                        || Math.Abs(a.BgScale - r7Cases[row, 3]) > 1e-9 || Math.Abs(a.Over - r7Cases[row, 4]) > 1e-9)
                    {
                        bad++;
                        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  r7 step {0}: {1:R} {2:R} {3:R} {4:R}", k, a.Structural, a.Directional, a.BgScale, a.Over));
                    }
                    row++;
                }
            }
            ok("adv r7: step parity with the simulator (structural, directional, background, event)", bad == 0 && row == r7Cases.GetLength(0));
        }

        private static int mixBad;
        private static void P(string name, double baseNm, double maxNm, bool gear, bool newc, double vendor, int sign, double reserve, double pos,
                              double[] req, double[] expMix, int[] expMap)
        {
            Settings s = new Settings();
            s.BaseNm = baseNm; s.MaxNm = maxNm; s.GearDriven = gear; s.NewCentering = newc; s.ForceScale = 1; s.VendorFfPercent = vendor;
            s.ProbeDevice = "TEST"; s.BaseDevice = "TEST"; s.ProbeConstSign = sign;
            ForceRequest r = new ForceRequest();
            r.Gain = 1; r.State = "ACTIVE";
            r.SpringNm = req[0]; r.SpringK = req[1]; r.DamperNm = req[2]; r.DamperK = req[3]; r.FrictionNm = req[4];
            r.BumpNm = req[5]; r.TextureNm = req[6]; r.TextureHz = req[7]; r.EngineNm = req[8]; r.EngineHz = req[9];
            FfbMixer mx = new FfbMixer(); mx.ReserveNm = reserve;
            ForceRequest o = mx.Finish(r, s, 0.005);
            double[] got = { o.SpringNm, o.DamperNm, o.FrictionNm, o.BumpNm, o.TextureNm, o.EngineNm, o.SpringK, o.DamperK };
            FfbOutput m = new DiConditionMapper().Map(o, pos, 0.005, s);
            int[] gm = { m.SpringCoef, m.SpringSat, m.SpringOffset, m.DamperCoef, m.DamperSat, m.FrictionSat, m.ConstMag, m.SineMag, m.SinePeriodUs, m.EngineMag, m.EnginePeriodUs };
            bool same = true;
            for (int i = 0; i < got.Length; i++) if (Math.Abs(got[i] - expMix[i]) > 1e-12) same = false;
            for (int i = 0; i < gm.Length; i++) if (gm[i] != expMap[i]) same = false;
            if (!same)
            {
                mixBad++;
                Console.WriteLine("  mixmap " + name + ": " + string.Join(", ", Array.ConvertAll(got, x => x.ToString("R", CultureInfo.InvariantCulture))) + " | " + string.Join(", ", Array.ConvertAll(gm, x => x.ToString())));
            }
        }

        // The simulators use tools/sim/mixmap.py; this proves it equals FfbMixer + DiConditionMapper (incl. the helper force).
        private static void MixMapParity()
        {
            mixBad = 0;
            // generated by tools/sim/mixmap.py
            P("dd static", 8.0, 3.0, false, false, 100.0, 1, 0.0, 0.15,
              new double[] { 0.9, 0.8, 0.3, 0.2, 0.1, -0.4, 0.6, 17.0, 0.2, 75.0 },
              new double[] { 0.9, 0.3, 0.1, -0.4, 0.6, 0.2, 0.8, 0.2 },
              new int[] { 10000, 1125, 375, 2000, 375, 125, -500, 750, 58823, 250, 13333 });
            P("dd static big", 8.0, 3.0, false, false, 100.0, 1, 0.0, -0.6,
              new double[] { 2.9, 1.0, 3.5, 0.4, 0.3, 1.8, 1.2, 23.0, 0.5, 60.0 },
              new double[] { 2.3109375, 3.0, 0.23906249999999996, 0.16200000000000006, 0.10800000000000004, 0.18000000000000008, 1.0, 0.4 },
              new int[] { 10000, 2889, -3111, 4000, 3750, 299, 203, 135, 43478, 225, 16666 });
            P("dd newc", 8.0, 3.0, false, true, 100.0, 1, 0.0, 0.004,
              new double[] { 0.7, 0.9, 0.2, 0.1, 0.0, 0.25, 0.5, 12.0, 0.1, 80.0 },
              new double[] { 0.7, 0.2, 0.0, 0.25, 0.5, 0.1, 0.9, 0.1 },
              new int[] { 10000, 875, 0, 1000, 875, 0, 189, 625, 83333, 125, 12500 });
            P("dd newc reserve", 8.0, 3.0, false, true, 100.0, 1, 0.16, -0.002,
              new double[] { 1.9, 0.9, 0.2, 0.1, 0.2, 0.6, 0.6, 12.0, 0.3, 80.0 },
              new double[] { 1.9, 0.2, 0.2, 0.2774999999999999, 0.2774999999999999, 0.18499999999999997, 0.9, 0.1 },
              new int[] { 10000, 2375, 0, 1000, 2375, 250, 416, 347, 83333, 231, 12500 });
            P("dd sign-", 8.0, 3.0, false, false, 100.0, -1, 0.0, 0.3,
              new double[] { 0.5, 0.7, 0.1, 0.05, 0.0, 0.33, 0.2, 40.0, 0.0, 40.0 },
              new double[] { 0.5, 0.1, 0.0, 0.33, 0.2, 0.0, 0.7, 0.05 },
              new int[] { 10000, 625, 2375, 500, 125, 0, -412, 250, 25000, 0, 25000 });
            P("gear", 2.2, 2.2, true, false, 100.0, 1, 0.0, 0.2,
              new double[] { 0.8, 0.5, 0.4, 0.3, 0.15, -0.2, 0.3, 9.0, 0.15, 30.0 },
              new double[] { 0.8, 0.4, 0.15, -0.2, 0.3, 0.15, 0.5, 0.3 },
              new int[] { 10000, 3636, 0, 3000, 1818, 682, -909, 1364, 111111, 682, 33333 });
            P("vendor 50", 8.0, 3.0, false, false, 50, 1, 0.0, -0.05,
              new double[] { 1.2, 0.6, 0.3, 0.2, 0.05, 0.45, 0.7, 15.0, 0.2, 70.0 },
              new double[] { 1.2, 0.3, 0.05, 0.45, 0.7, 0.2, 0.6, 0.2 },
              new int[] { 10000, 3000, 2492, 2000, 3000, 125, 1125, 1750, 66666, 500, 14285 });
            ok("adv: mixer + DirectInput mapping parity with the simulators' port (" + mixBad + " mismatches)", mixBad == 0);
        }

        private static TelemetryFrame TyreFrame(int i, double t, bool withTyre, string ses)
        {
            TelemetryFrame f = Frame(i, 20, "field", t);
            if (withTyre)
            {
                f.TyreRaw = string.Format(CultureInfo.InvariantCulture, "0.01,{0:0.###};0.02,{1:0.###};0,30;0,31",
                    20 + 6 * Math.Sin(t * 47), 21 + 5 * Math.Sin(t * 39 + 1));
                TelemetryServer.ParseTyres(f);
            }
            f.Session = ses;
            return f;
        }

        // Structural mode: steering forces identical to Classic; nothing without tyre data; hydrostatic: no directional part.
        private static void R7Engine()
        {
            Settings s = Dd();
            FfbEngine e = new FfbEngine(); FfbEngineReference r = new FfbEngineReference();
            SetRng(e, 3); SetRng(r, 3);
            e.Advanced = true; e.Structural = true; e.SteerHw = SteerKind.Hydrostatic;
            R7Params p = new R7Params(); p.Bg = 0.75; p.Ks = 0.5; p.Kd = 0.4; p.Duck = 0.5; e.R7.P = p;
            bool steerSame = true, dirZero = true, any = false, budgetOk = true;
            for (int k = 0; k < 3000; k++)
            {
                double t = k * 0.005;
                TelemetryFrame f = TyreFrame(k / 4 + 1, t, true, "sp");
                ForceRequest a = e.Update(f, 10, true, 0.005, s);
                ForceRequest b = r.Update(f, 10, true, 0.005, s);
                if (a.SpringNm != b.SpringNm || a.SpringK != b.SpringK || a.DamperNm != b.DamperNm || a.FrictionNm != b.FrictionNm) steerSame = false;
                if (e.R7DirNm != 0) dirZero = false;
                if (e.R7StructNm != 0) any = true;
                if (a.TextureNm > e.ClassicTextureNm * p.Bg + 1e-12) budgetOk = false;   // the background is a share of Classic's sine
            }
            ok("adv r7: centering, damping and friction identical to Classic", steerSame);
            ok("adv r7: hydrostatic (non-reactive) steering gets no directional torque", dirZero);
            ok("adv r7: structural vibration present with tyre data", any);
            ok("adv r7: background texture never above its share of Classic's", budgetOk);
            // no tyre data: Classic's road bump kept, nothing new
            FfbEngine e2 = new FfbEngine(); FfbEngineReference r2 = new FfbEngineReference(); SetRng(e2, 5); SetRng(r2, 5);
            e2.Advanced = true; e2.Structural = true; e2.SteerHw = SteerKind.Mechanical; e2.R7.P = p;
            bool sameNoTyre = true;
            for (int k = 0; k < 2000; k++)
            {
                double t = k * 0.005;
                TelemetryFrame f = TyreFrame(k / 4 + 1, t, false, "sp");
                ForceRequest a = e2.Update(f, 10, true, 0.005, s);
                ForceRequest b = r2.Update(f, 10, true, 0.005, s);
                if (Diff(a, b) != null) sameNoTyre = false;
            }
            ok("adv r7: without tyre data the output is exactly Classic", sameNoTyre);
            // R8 selection: a vehicle that centers stays exactly Classic, even with tyre data; one that does not gets the structure
            FfbEngine e4 = new FfbEngine(); FfbEngineReference r4 = new FfbEngineReference(); SetRng(e4, 9); SetRng(r4, 9);
            e4.Advanced = true; e4.Structural = true; e4.SteerHw = SteerKind.Hydrostatic; e4.R7.P = R7Params.Selected();
            bool sameCentering = true; bool gotStruct = false;
            for (int k = 0; k < 3000; k++)
            {
                double t = k * 0.005;
                e4.CenterFactor = r4.CenterFactor = k < 1500 ? 1.0 : 0.0;
                TelemetryFrame f = TyreFrame(k / 4 + 1, t, true, "sp");
                ForceRequest a = e4.Update(f, 10, true, 0.005, s);
                ForceRequest b = r4.Update(f, 10, true, 0.005, s);
                if (k < 1500 && Diff(a, b) != null) sameCentering = false;
                if (k > 2000 && e4.R7StructNm != 0) gotStruct = true;
            }
            ok("adv r8: a vehicle that centers is exactly Classic in Structural mode", sameCentering);
            ok("adv r8: a vehicle that does not center gets the measured structure", gotStruct);
            // multiplayer client: nothing new even with tyre data
            FfbEngine e3 = new FfbEngine(); e3.Advanced = true; e3.Structural = true; e3.SteerHw = SteerKind.Mechanical; e3.R7.P = p;
            double mx = 0;
            for (int k = 0; k < 1000; k++) { e3.Update(TyreFrame(k / 4 + 1, k * 0.005, true, "client"), 10, true, 0.005, s); mx = Math.Max(mx, Math.Abs(e3.R7StructNm) + Math.Abs(e3.R7DirNm)); }
            ok("adv r7: multiplayer client gives nothing", mx == 0);
            // a wheel without contact invalidates the pair
            AdvancedR7 q = new AdvancedR7(); q.P = p;
            q.Step(0.005, double.NaN, 20, 5, false, 0.6, 10, true);
            ok("adv r7: missing / invalid wheel data gives no force", !q.Valid && q.Structural == 0 && q.Directional == 0);
            // steered pair by steering angle (front-most pair is not steering: e.g. a rear-steered machine)
            TelemetryFrame g = TelemetryServer.ParseLine("RFFB|1|seq=1|t=1|act=1|veh=RS|spd=10|w=1,road,0,0,0.9,1.6;1,road,0,0,-0.9,1.6;1,road,0,0.3,0.9,-1.4;1,road,0,0.3,-0.9,-1.4");
            int sl, sr; new AdvancedR7().SteeredPair(g, out sl, out sr);
            ok("adv r7: steered pair found by steering angle, not by position", sl == 2 && sr == 3);
            // mixer reserve: Classic unchanged at 0, Advanced leaves the helper's room
            Settings s2 = Dd(); ForceRequest rq = new ForceRequest(); rq.Gain = 1; rq.SpringNm = 2.4; rq.SpringK = 1; rq.TextureNm = 1; rq.BumpNm = 1;
            FfbMixer m0 = new FfbMixer(); FfbMixer m1 = new FfbMixer(); m1.ReserveNm = 0.2;
            ForceRequest o0 = m0.Finish(rq.Clone(), s2, 0.005), o1 = m1.Finish(rq.Clone(), s2, 0.005);
            double t0 = o0.SpringNm + o0.FrictionNm + o0.TextureNm + Math.Abs(o0.BumpNm) + o0.EngineNm;
            double t1 = o1.SpringNm + o1.FrictionNm + o1.TextureNm + Math.Abs(o1.BumpNm) + o1.EngineNm;
            ok("adv r7: mixer reserve leaves room for the helper force (" + t0.ToString("0.00", CultureInfo.InvariantCulture) + " -> " + t1.ToString("0.00", CultureInfo.InvariantCulture) + " Nm)", Math.Abs(t0 - 3.0) < 1e-9 && Math.Abs(t1 - 2.8) < 1e-9);
        }
    }
}
