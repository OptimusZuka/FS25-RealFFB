// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.19.2, second part: calibration pulse, assistants, GPS start, R5 Pro, MOZA arrows, false impacts, safe files, update notice.
// Simulated wheels: this proves the app's logic, not how a real base feels.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace FS25RealFFB.Tests
{
    internal static class Release0192SafetyTests
    {
        private static Action<string, bool> Ok;

        public static void Run(Action<string, bool> ok)
        {
            Ok = ok;
            Pulse(); Assistants(); Follow(); Catalogue(); MozaArrows(); Impacts(); Files(); Banner();
        }

        // ---------------------------------------------------------------- calibration pulse
        // a real motor of realNm; the user typed typedNm. Returns the highest torque that reached the wheel.
        private static double SimPulse(double typedNm, double realNm, bool identified, double stictionNm, bool held, out TestPulse p, out double turnedDeg)
        {
            Settings t = new Settings(); t.BaseNm = typedNm; t.MaxNm = Math.Min(3, typedNm);
            p = new TestPulse(t.ToMag(Math.Min(1.0, t.ForceCapNm)) / 10000.0, identified ? realNm : 0);
            double x = 0, v = 0, top = 0; const double J = 0.03;
            for (int n = 0; n < 1000; n++)
            {
                double nm = p.Step(0.015, x / 540.0) * realNm;
                if (p.Done) break;
                top = Math.Max(top, nm);
                for (int k = 0; k < 15 && !held; k++)
                {
                    double net = Math.Abs(v) < 0.5 && nm <= stictionNm ? -v * J : nm - stictionNm * 0.8 * Math.Sign(v == 0 ? nm : v);
                    v += net / J * 57.3 * 0.001; if (nm <= stictionNm && v < 0) v = 0; x += v * 0.001;
                }
            }
            turnedDeg = x;
            return top;
        }

        private static void Pulse()
        {
            TestPulse p; double deg;
            Ok("pulse: starts at 2 % of the motor whatever was typed", Math.Abs(new TestPulse(1.0, 0).Step(0.001, 0) - 0.02) < 0.001);
            double nm = SimPulse(1, 25, false, 0.15, false, out p, out deg);
            Ok("pulse: 1 Nm typed on an unknown 25 Nm base stays light (was 25 Nm; now " + nm.ToString("0.00", CultureInfo.InvariantCulture) + " Nm, " + deg.ToString("0", CultureInfo.InvariantCulture) + " deg)", p.Moved && nm < 1.2 && deg < 15);
            nm = SimPulse(8, 8, true, 0.14, false, out p, out deg);
            Ok("pulse: CSL DD 8 Nm: moves, never above about 1 Nm", p.Moved && nm <= 1.01);
            nm = SimPulse(2.2, 2.2, true, 0.25, false, out p, out deg);
            Ok("pulse: a gear wheel (2.2 Nm, more friction) still moves", p.Moved && nm <= 1.01);
            nm = SimPulse(1, 25, false, 0, true, out p, out deg);
            Ok("pulse: wheel held on an unknown base: at most 25 % of the motor, then stops by itself", p.Done && !p.Moved && nm <= 0.25 * 25 + 1e-9);
            nm = SimPulse(1, 8, true, 0, true, out p, out deg);
            Ok("pulse: 1 Nm typed for a known 8 Nm base, wheel held: never above 3 Nm", p.Done && nm <= 3.001);
            TestPulse up = new TestPulse(0.5, 5); double last = 0, jump = 0;
            for (int i = 0; i < 600 && !up.Done; i++) { double f = up.Step(0.015, 0); if (!up.Done) { jump = Math.Max(jump, f - Math.Max(last, 0.02)); last = f; } }
            Ok("pulse: rises slowly (10 % of the motor per second)", up.Done && jump <= 0.0016);
            TestPulse blind = new TestPulse(0.5, 5); double bt = 0; int steps = 0;
            while (!blind.Done && steps++ < 1000) bt = Math.Max(bt, blind.Step(0.015, double.NaN));
            Ok("pulse: without a wheel position it stays at the lightest force and stops", blind.Done && bt <= 0.0201 && steps < 60);
            Ok("pulse: a low torque on an unknown base has to be confirmed; known bases and chosen models do not",
                TestPulse.NeedsConfirm(false, false, 1) && TestPulse.NeedsConfirm(false, false, 4.9) && !TestPulse.NeedsConfirm(false, false, 5)
                && !TestPulse.NeedsConfirm(true, false, 2.2) && !TestPulse.NeedsConfirm(false, true, 2.2));
        }

        // ---------------------------------------------------------------- watchdog in the assistants
        private static void Assistants()
        {
            // the three assistants must go through Guarded(), which arms the watchdog; the loop must beat for them
            Type mf = typeof(MainForm);
            const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
            Ok("assistants: the window has the guard and its flag", mf.GetMethod("Guarded", F) != null && mf.GetField("assistantOpen", F) != null);
            int guard = mf.GetMethod("Guarded", F).MetadataToken;
            foreach (string m in new[] { "RunWheelProbe", "RunWheelTest", "RunCalibration" })
                Ok("assistants: " + m + " runs under the watchdog", Calls(mf.GetMethod(m, F), guard));
            Ok("assistants: the FFB loop reads the assistant flag", UsesField(mf.GetMethod("Tick", F), mf.GetField("assistantOpen", F).MetadataToken));

            WheelProbe whole = TestMain.RunProbeWithPause(0), paused = TestMain.RunProbeWithPause(3);
            Ok("assistants: a measurement interrupted by a freeze is not used", whole.Error.Length == 0 && paused.Finished && paused.Error.Contains("stopped for safety"));

            long now = 0; int stops = 0;
            Watchdog w = new Watchdog(delegate { stops++; }, delegate { return now; });
            bool ffbOn = false, assistant = true;
            w.Beat(ffbOn || assistant); now = 140; w.Check(); int early = stops; now = 200; w.Check();
            Ok("assistants: with the force feedback off, a frozen assistant is stopped after 150 ms", early == 0 && stops == 1);
        }

        private static bool Calls(MethodInfo m, int token) { return HasToken(m, token, 0x28, 0x6F); }
        private static bool UsesField(MethodInfo m, int token) { return HasToken(m, token, 0x7B, 0x7B); }
        private static bool HasToken(MethodInfo m, int token, byte op1, byte op2)
        {
            byte[] il = m.GetMethodBody().GetILAsByteArray();
            for (int i = 0; i + 4 < il.Length; i++) if ((il[i] == op1 || il[i] == op2) && BitConverter.ToInt32(il, i + 1) == token) return true;
            return false;
        }

        // ---------------------------------------------------------------- GPS / AI following
        private sealed class Sim { public double Force, Speed, FirstHalf, End; }

        // the whole chain (engine, mixer, conditions) on a simulated direct drive base: J inertia, c viscous, fr friction
        private static Sim RunFollow(double peak, double maxNm, double scale, double strength, double tgtDeg, double J, double c, double fr)
        {
            Settings s = new Settings();
            s.BaseNm = peak; s.MaxNm = maxNm; s.GearDriven = false; s.ForceScale = scale; s.FollowStrength = strength; s.FollowGps = true; s.SteerSens = 1;
            FfbEngine e = new FfbEngine(); FfbMixer mx = new FfbMixer(); DiConditionMapper map = new DiConditionMapper();
            TelemetryFrame f = new TelemetryFrame();
            f.Active = true; f.Vehicle = "T"; f.VehicleType = "tractor"; f.SpeedKmh = 10; f.Vz = 2.8; f.MassT = 8; f.Contacts = 4; f.Wheels = 4; f.Auto = 2;
            f.Steer = -tgtDeg / 540.0;   // the game counts the other way
            Sim r = new Sim(); double x = 0, v = 0;
            for (int n = 0; n < 800; n++)
            {
                e.WheelPos = x / 540.0;
                FfbOutput o = map.Map(mx.Finish(e.Update(f, 10, true, 0.01, s), s, 0.01), x / 540.0, 0.01, s);
                for (int k = 0; k < 20; k++)
                {
                    double spring = Clamp((o.SpringOffset - x / 540.0 * 10000.0) * o.SpringCoef / 10000.0, -o.SpringSat, o.SpringSat) / 10000.0 * peak;
                    double damp = Clamp(-v / 540.0 * 7.5 * o.DamperCoef, -o.DamperSat, o.DamperSat) / 10000.0 * peak;
                    double a = (spring + damp - c * v / 57.3 - fr * Math.Tanh(v / 3)) / J * 57.3;
                    v += a * 0.0005; x += v * 0.0005;
                    r.Force = Math.Max(r.Force, Math.Abs(spring)); r.Speed = Math.Max(r.Speed, Math.Abs(v));
                    if (n < 50) r.FirstHalf = Math.Max(r.FirstHalf, Math.Abs(v));
                }
            }
            r.End = x;
            return r;
        }

        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : v > hi ? hi : v; }

        private static void Follow()
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            foreach (double peak in new[] { 8.0, 25.0 })
                foreach (double deg in new[] { 30.0, 90.0, 360.0 })
                {
                    double J = peak > 10 ? 0.035 : 0.02, c = peak > 10 ? 0.03 : 0.286, fr = peak > 10 ? 0.05 : 0.14;
                    Sim n = RunFollow(peak, Math.Min(10, peak), 1, 1, deg, J, c, fr);
                    Console.WriteLine(string.Format(ci, "  follow {0,2:0} Nm, target {1,3:0} deg: at most {2:0.00} Nm, {3:0} deg/s ({4:0} in the first 0.5 s), ends at {5:0} deg", peak, deg, n.Force, n.Speed, n.FirstHalf, n.End));
                    Ok(string.Format(ci, "follow: {0:0} Nm base, {1:0} deg away: at most 2.5 Nm, below 700 deg/s, soft first half second", peak, deg), n.Force <= 2.51 && n.Speed < 700 && n.FirstHalf < 130);
                    Ok(string.Format(ci, "follow: {0:0} Nm base, {1:0} deg away: the wheel gets there", peak, deg), Math.Abs(n.End - deg) < 12);
                    Sim x4 = RunFollow(peak, Math.Min(10, peak), 4, 1, deg, J, c, fr);
                    Ok(string.Format(ci, "follow: {0:0} Nm base, {1:0} deg away: Force multiplier 400 % does not make it stronger", peak, deg), x4.Force <= n.Force + 0.02 && x4.Speed <= n.Speed + 2);
                }
            Sim half = RunFollow(25, 10, 1, 0.4, 360, 0.035, 0.03, 0.05);
            Ok("follow: strength 40 % = at most 1 Nm, still follows", half.Force <= 1.01 && Math.Abs(half.End - 360) < 15);

            // default and gear/belt wheels as before
            Ok("follow: the default strength is 100 %; saved, read back and limited to 10-100 %", new Settings().FollowStrength == 1.0
                && Settings.FromLines(new[] { "FollowStrength=0.35" }).FollowStrength == 0.35 && Settings.FromLines(new[] { "FollowStrength=0" }).FollowStrength == 0.1
                && Settings.FromLines(new[] { "FollowStrength=9" }).FollowStrength == 1.0);
            Settings sv = new Settings(); sv.FollowStrength = 0.35;
            Ok("follow: the strength is written to the settings file", sv.ToText().Contains("FollowStrength=0.35"));
            Ok("follow: no soft start on gear/belt wheels", FfbEngine.FollowSlewAt(0, false) == FfbEngine.FollowSlewAt(10, true));
            Ok("follow: soft start only at the beginning on direct drive", FfbEngine.FollowSlewAt(0, true) < 0.2 && FfbEngine.FollowSlewAt(3, true) == 1.5);
            Settings g = new Settings(); g.BaseNm = 2.2; g.MaxNm = 2.2; g.GearDriven = true; g.ForceScale = 2;
            ForceRequest q = new ForceRequest(); q.Gain = 1; q.Follow = true; q.SpringNm = 0.5; q.SpringK = 1;
            Ok("follow: the multiplier keeps working on gear/belt wheels", Math.Abs(new FfbMixer().Finish(q, g, 0.01).SpringNm - 1.0) < 1e-6);
            Settings d = new Settings(); d.BaseNm = 25; d.MaxNm = 10; d.ForceScale = 2;
            ForceRequest b = new ForceRequest(); b.Gain = 1; b.Follow = true; b.SpringNm = 1; b.SpringK = 1; b.BumpNm = 0.5; b.TextureNm = 0.2;
            ForceRequest bo = new FfbMixer().Finish(b, d, 0.01);
            Ok("follow: on direct drive the multiplier still applies to bumps and texture", bo.SpringNm <= 1.0 + 1e-9 && Math.Abs(bo.BumpNm - 1.0) < 1e-6 && Math.Abs(bo.TextureNm - 0.4) < 1e-6);
            ForceRequest nb = new ForceRequest(); nb.Gain = 1; nb.SpringNm = 1; nb.SpringK = 1;
            Ok("follow: normal driving still uses the multiplier on direct drive", Math.Abs(new FfbMixer().Finish(nb, d, 0.01).SpringNm - 2.0) < 1e-6);
        }

        // ---------------------------------------------------------------- catalogue
        private static void Catalogue()
        {
            CatalogEntry pro = DeviceCatalog.Find(0x346E, 0x0004, "MOZA R5 Pro Base"), r5 = DeviceCatalog.Find(0x346E, 0x0004, "MOZA R5 Base");
            Ok("r5 pro: 6 Nm on the USB ID it shares with the R5 (issue #20)", pro.CeilingNm == 6 && pro.Model == "MOZA R5 Pro" && pro.IdentifiedBy == "usb");
            Ok("r5 pro: the R5 stays at 5.5 Nm, also without a name", r5.CeilingNm == 5.5 && DeviceCatalog.Find(0x346E, 0x0004).CeilingNm == 5.5);
            Ok("r5 pro: same behaviour flags as the R5", pro.Drive == r5.Drive && pro.QuirksText == r5.QuirksText);
            Ok("simucube: models by name (17 / 25 / 32 Nm)", DeviceCatalog.Find(0x16D0, 0x0D60, "Simucube 2 Pro").CeilingNm == 25
                && DeviceCatalog.Find(0x16D0, 0x0D61, "Simucube 2 Sport").CeilingNm == 17 && DeviceCatalog.Find(0x16D0, 0x0D5F, "Simucube 2 Ultimate").CeilingNm == 32);
            Ok("unknown base: 20 Nm assumed; a Simucube of unknown model: 35 Nm; Asetek: 27 Nm", WheelCatalog.AssumedNm(0x1234, 0x5678, "Wheel") == 20
                && WheelCatalog.AssumedNm(0x16D0, 0x0001, "Simucube") == 35 && WheelCatalog.AssumedNm(0x2433, 0xF301, "Asetek Invicta") == 27);
        }

        // ---------------------------------------------------------------- MOZA rim arrows (issue #13)
        private static void MozaArrows()
        {
            // the entries of FS25's own file for the MOZA R5 (346E:0004) that matter here
            string dev = "<deviceMapping><productKey productId=\"0004\" vendorId=\"346E\" /><category>wheel</category>"
                + "<buttonMapping physical=\"20\" logical=\"10\" label=\"21\" />"
                + "<buttonMapping physical=\"4\" logical=\"16\" label=\"DP-Up\" /><buttonMapping physical=\"5\" logical=\"17\" label=\"DP-Right\" />"
                + "<buttonMapping physical=\"6\" logical=\"18\" label=\"DP-Down\" /><buttonMapping physical=\"7\" logical=\"19\" label=\"DP-Left\" /></deviceMapping>";
            Fs25DeviceMap map = Fs25DeviceMap.Parse(dev);
            Dictionary<string, string> n = ButtonNames.MapNames(map);
            bool all = true;
            for (int i = 0; i < 4; i++) { string b, p; all &= n.TryGetValue("B" + (4 + i), out b) & n.TryGetValue("P" + i, out p) && b == "BUTTON_" + (17 + i) && p == b; }
            Ok("moza arrows: the router accepts the rim buttons 5-8 and a D-pad, with FS25's names", all);
            string id = "0_346E-0004-0000";
            string xml = "<inputBinding><actionBinding action=\"MENU_AXIS_UP\"><binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_up\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/>"
                + "<binding device=\"" + id + "\" input=\"BUTTON_17\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/></actionBinding></inputBinding>";
            int others; List<string> missing = new List<string>();
            List<ButtonMapper.Mapping> l = ButtonMapper.BuildFromBindings(xml, 0x346E, 0x0004, "MOZA R5", missing, out others, map);
            Ok("moza arrows: the keyboard path has one binding that accepts both", l.Count == 1 && l[0].Index == ButtonMapper.PovBase && l[0].Alt == 4);
            Fs25DeviceMap clash = Fs25DeviceMap.Parse(dev.Replace("physical=\"20\"", "physical=\"4\""));
            l = ButtonMapper.BuildFromBindings(xml, 0x346E, 0x0004, "MOZA R5", missing, out others, clash);
            Ok("moza arrows: a button that already is another FS25 button is never used twice", l.Count == 1 && l[0].Alt == -1 && ButtonNames.MapNames(clash)["B4"] == "BUTTON_11");
        }

        // ---------------------------------------------------------------- impacts
        private static void Impacts()
        {
            FfbEngine e = new FfbEngine(); Settings s = new Settings(); s.BaseNm = 8; s.MaxNm = 3;
            typeof(FfbEngine).GetField("collCount", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(e, 7);
            TelemetryFrame f = new TelemetryFrame(); f.Active = true; f.Vehicle = "T"; f.VehicleType = "tractor"; f.SpeedKmh = 10; f.MassT = 8; f.Contacts = 4; f.Wheels = 4;
            int logged = -1, impacts = 0;
            for (int i = 0; i < 300; i++)
            {
                double age = (i / 20) % 2 == 0 ? 10 : 400;     // the telemetry stops and comes back every 0.2 s
                int c = e.Update(f, age, true, 0.01, s).CollCount;
                if (c != logged) { if (logged >= 0 && c > logged) impacts++; logged = c; }
            }
            Ok("impacts: telemetry that stops and returns is not an impact (" + impacts + ")", impacts == 0);
        }

        // ---------------------------------------------------------------- files
        private static void Files()
        {
            string dir = Path.Combine(Path.GetTempPath(), "realffb_safe_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string f = Path.Combine(dir, "a.txt");
                SafeFile.Write(f, "one"); SafeFile.Write(f, "two");
                Ok("files: written, replaced, nothing left behind", File.ReadAllText(f) == "two" && Directory.GetFiles(dir).Length == 1);
                File.WriteAllText(f + ".tmp", "half a fi");   // a crash while writing
                Ok("files: a crash while writing leaves the old file whole", File.ReadAllText(f) == "two");
                SafeFile.Write(f, "three");
                Ok("files: the next save works after that", File.ReadAllText(f) == "three" && !File.Exists(f + ".tmp"));
                SafeFile.KeepAside(f);
                Ok("files: a file that could not be read is kept aside", File.ReadAllText(f + ".unread") == "three");
                Ok("files: accents survive (no BOM)", RoundTrip(Path.Combine(dir, "b.txt")));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }

            // centragem.ini that cannot be opened is never replaced
            string ini = AppInfo.DataFile("centragem.ini");
            byte[] before = File.Exists(ini) ? File.ReadAllBytes(ini) : null;
            FieldInfo mp = typeof(CenteringOverrides).GetField("map", BindingFlags.NonPublic | BindingFlags.Static);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ini));
                File.WriteAllText(ini, "Old tractor=on\r\n");
                mp.SetValue(null, null);
                bool threw = false;
                using (new FileStream(ini, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    CenteringOverrides.Get("x");
                    if (CenteringOverrides.Unread) try { CenteringOverrides.Set("New tractor", 2); } catch (IOException) { threw = true; }
                }
                Ok("files: centragem.ini in use by another program is not replaced", threw && File.ReadAllText(ini).Contains("Old tractor=on"));
                CenteringOverrides.Set("New tractor", 2);
                string t = File.ReadAllText(ini);
                Ok("files: ...and once it can be read, the old and the new choices are both there", t.Contains("Old tractor=on") && t.Contains("New tractor=off"));
            }
            finally
            {
                if (before != null) File.WriteAllBytes(ini, before); else try { File.Delete(ini); } catch { }
                mp.SetValue(null, null);
            }
        }

        private static bool RoundTrip(string f) { SafeFile.Write(f, "Café=1"); return File.ReadAllText(f) == "Café=1" && File.ReadAllBytes(f)[0] == (byte)'C'; }

        // ---------------------------------------------------------------- update notice
        private static void Banner()
        {
            string was = L.Current;
            try
            {
                foreach (string lang in L.Codes)
                {
                    L.Set(lang);
                    using (Form f = new Form())
                    using (UpdateBanner b = new UpdateBanner())
                    {
                        Ok("update notice: hidden until there is a new version [" + lang + "]", !b.Visible);
                        f.ClientSize = new Size(640, 400); f.Controls.Add(b); f.ShowInTaskbar = false; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-3000, -3000);
                        int clicks = 0;
                        b.Install += delegate { clicks += 1; }; b.Notes += delegate { clicks += 10; }; b.Later += delegate { clicks += 100; };
                        b.SetVersion("9.9.9"); b.Visible = true; f.Show(); f.PerformLayout(); b.PerformLayout();
                        FlowLayoutPanel acts = null; Label title = null;
                        foreach (Control c in b.Controls) { if (c is FlowLayoutPanel) acts = (FlowLayoutPanel)c; else if (c.Text == b.TitleText) title = (Label)c; }
                        int right = 0; foreach (Control c in acts.Controls) if (c.Visible) right = Math.Max(right, c.Right);
                        Ok("update notice: says the version and has room for it at the smallest window [" + lang + "]", b.TitleText.Contains("9.9.9") && TextRenderer.MeasureText(title.Text, title.Font).Width <= title.Width && acts.Controls.Count == 3 && right <= acts.Width);
                        MethodInfo click = typeof(Button).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance);
                        foreach (Control c in acts.Controls) click.Invoke(c, new object[] { EventArgs.Empty });
                        Ok("update notice: each button does its own thing [" + lang + "]", clicks == 111);
                    }
                }
            }
            finally { L.Set(was); }
        }
    }
}
