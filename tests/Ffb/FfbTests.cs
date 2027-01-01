// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.13 - testes automaticos da camada universal de FFB (sem hardware).
// Correm no build.bat (build\FfbTests.exe). Usam dispositivos SIMULADOS: passar aqui prova a logica,
// nao a compatibilidade com um volante real (isso so com o teste guiado num volante verdadeiro).
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace FS25RealFFB.Tests
{
    internal static class TestMain
    {
        private static int pass, fail;
        private static readonly List<string> failures = new List<string>();

        private static void Ok(string name, bool cond)
        {
            if (cond) pass++;
            else { fail++; failures.Add(name); Console.WriteLine("FAIL " + name); }
        }

        private static Settings Dd()
        {
            Settings s = new Settings();
            s.BaseNm = 8; s.MaxNm = 3; s.GearDriven = false; s.ForceScale = 1;
            return s;
        }

        private static Settings Gear()
        {
            Settings s = new Settings();
            s.BaseNm = 2.2; s.MaxNm = 2.2; s.GearDriven = true; s.ForceScale = 1;
            return s;
        }

        private static ForceRequest Req(double spring, double k, double damp, double dk, double fric, double bump, double tex, double eng)
        {
            ForceRequest r = new ForceRequest();
            r.Gain = 1; r.SpringNm = spring; r.SpringK = k; r.DamperNm = damp; r.DamperK = dk; r.FrictionNm = fric;
            r.BumpNm = bump; r.TextureNm = tex; r.TextureHz = 30; r.EngineNm = eng; r.EngineHz = 40; r.State = "ACTIVE";
            return r;
        }

        [STAThread]
        public static int Main()
        {
            Console.WriteLine("FS25 RealFFB - FFB tests (simulated devices; not a hardware test)");
            PhysicsIsDeviceIndependent();
            MixerLimits();
            ConditionMapperParity();
            ReturnGovernorTest();
            SupportLinkTest();
            FalseDampTest();
            WheelProbeTest();
            WheelButtonImportTest();
            InputRouterTest();
            CenteringMonitorTest();
            CenteringModeTest();
            GpsAuthorityTest();
            Release0191Test();
            Release0192Test();
            PedalSafetyTest();
            ContractConditionAdapter();
            ContractTorqueAdapter();
            TorqueModelLimits();
            TorqueStabilityVirtualWheel();
            WatchdogTrips();
            Audit0192Test();
            OscillationGuardTest();
            CatalogTests();
            ClassificationTests();
            SettingsScaling();
            MozaCatalog();
            TorqueCeiling();
            MixerSumCeiling();
            GearEngineQuiet();
            Ok("store: profile under the GIANTS Store package is recognised", GameEdition.IsStoreProfile(@"C:\Users\x\AppData\Local\Packages\GIANTSSoftware.FarmingSimulator25PC_fa8jxm5fj0esw\LocalCache\Local"));
            Ok("store: Documents profile is not the Store edition", !GameEdition.IsStoreProfile(@"C:\Users\x\Documents\My Games\FarmingSimulator2025"));
            EngineStartSequence();
            FfbStateTransitions();
            DedicatedServer();
            Release0192SafetyTests.Run(Ok);
            TyreForceTests.Run(Ok);
            Console.WriteLine("passed " + pass + ", failed " + fail);
            foreach (string f in failures) Console.WriteLine("  - " + f);
            return fail == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ arquitetura
        private static void PhysicsIsDeviceIndependent()
        {
            foreach (FieldInfo f in typeof(ForceRequest).GetFields(BindingFlags.Public | BindingFlags.Instance))
                Ok("ForceRequest." + f.Name + " has no device type", f.FieldType == typeof(double) || f.FieldType == typeof(bool) || f.FieldType == typeof(string) || f.FieldType == typeof(int));
            foreach (FieldInfo f in typeof(FfbEngine).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                Type t = f.FieldType;
                bool dev = t == typeof(FfbOutput) || typeof(IEffectSink).IsAssignableFrom(t) || typeof(IFfbAdapter).IsAssignableFrom(t) || t == typeof(FfbDevice);
                Ok("FfbEngine." + f.Name + " is not a device type", !dev);
            }
            MethodInfo m = typeof(FfbEngine).GetMethod("Update");
            Ok("FfbEngine.Update returns ForceRequest", m != null && m.ReturnType == typeof(ForceRequest));
        }

        // ------------------------------------------------------------------ misturador
        private static void MixerLimits()
        {
            Settings s = Dd();
            FfbMixer mx = new FfbMixer();
            ForceRequest r = mx.Finish(Req(2.5, 0.5, 0.5, 0.1, 1.0, 2.0, 1.0, 0.5), s, 0.01);
            Ok("mixer: centering + friction within Maximum force", r.SpringNm + r.FrictionNm <= s.MaxNm + 1e-9);
            Ok("mixer: bumps+texture use only the room left (>= 25%)", Math.Abs(r.BumpNm) + r.TextureNm <= Math.Max(0.25 * s.MaxNm, s.MaxNm - r.SpringNm - r.FrictionNm) + 1e-9);
            // limite de variacao: 0,3 x pico por segundo
            FfbMixer m2 = new FfbMixer();
            m2.Finish(Req(0, 0.5, 0, 0, 0, 0, 0, 0), s, 0.01);
            ForceRequest r2 = m2.Finish(Req(3.0, 0.5, 0, 0, 0, 0, 0, 0), s, 0.01);
            Ok("mixer: centering slew limited (0.024 Nm in 10 ms at 8 Nm)", r2.SpringNm <= 0.3 * 8 * 0.01 + 1e-9);
            ForceRequest z = Req(1, 0.7, 1, 0.5, 0, 0, 0, 0); z.Gain = 0;
            ForceRequest r3 = new FfbMixer().Finish(z, s, 0.01);
            Ok("mixer: gain 0 -> stiffness and damping coefficients 0", r3.SpringK == 0 && r3.DamperK == 0 && r3.SpringNm == 0);
            ForceRequest big = Req(0, 0, 99, 1, 0, -99, 0, 99);
            ForceRequest r4 = new FfbMixer().Finish(big, s, 0.01);
            Ok("mixer: nothing above the cap", r4.DamperNm <= s.ForceCapNm && Math.Abs(r4.BumpNm) <= s.ForceCapNm && r4.EngineNm <= s.ForceCapNm);
        }

        // ------------------------------------------------------------------ paridade com a 0.12 (modo condicoes)
        private static void ConditionMapperParity()
        {
            Settings s = Dd();
            ForceRequest r = Req(1.0, 0.5, 0.4, 0.2, 0.1, 0.3, 0.2, 0.1);
            r.Follow = true;   // sem centragem moldada: valores diretos
            FfbOutput o = new DiConditionMapper().Map(r, 0.0, 0.01, s);
            Ok("parity: DD spring coef = 10000*K (cf=1 at 8 Nm)", o.SpringCoef == 5000);
            Ok("parity: spring sat = ToMag(1 Nm) = 1250", o.SpringSat == 1250);
            Ok("parity: damper coef 2000", o.DamperCoef == 2000);
            Ok("parity: friction 125", o.FrictionCoef == 125 && o.FrictionSat == 125);
            Ok("parity: constant 375", o.ConstMag == 375);
            Ok("parity: sine period 33333 us", o.SinePeriodUs == 33333);
            Settings g = Gear();
            FfbOutput og = new DiConditionMapper().Map(Req(1.0, 0.5, 0, 0, 0, 0, 0, 0), 0.2, 0.01, g);
            Ok("parity: gear spring coef = 5000*min(2, sqrt(8/2.2)*1.5) = 10000", og.SpringCoef == 10000);
            Settings g25 = Gear(); g25.BaseNm = 2.5; g25.MaxNm = 2.5;
            FfbOutput og25 = new DiConditionMapper().Map(Req(1.0, 0.3, 0, 0, 0, 0, 0, 0), 0.2, 0.01, g25);
            Ok("gear spring: multiplier capped at 2x (G27 2.5 Nm, K 0.3 -> 6000, not 8100)", og25.SpringCoef == 6000);
            // centragem moldada (DD): o centro desloca-se para o lado do centro real, nunca troca o sinal
            DiConditionMapper dm = new DiConditionMapper();
            FfbOutput od = dm.Map(Req(1.0, 0.5, 0, 0, 0, 0, 0, 0), 0.3, 0.01, s);
            Ok("shaped centering: offset between centre and wheel (sign kept)", od.SpringOffset > 0 && od.SpringOffset < 3000);
            Ok("shaped centering: saturation never above the cap", od.SpringSat <= s.ToMag(s.ForceCapNm));
        }

        // 0.16: regulador de regresso ao centro. Volante simulado: inercia 0,35, amortecimento 3,8 (NDP 50 de
        // fabrica, calibrado para o regresso medido na 0.9.4: ~0,8 s de 100 graus a 27 km/h). A base aplica a
        // mola a 1 kHz; a app atualiza a 60 Hz. NAO e um teste de hardware.
        private static double ReturnTime(double kmh, double springNm, out double overDeg, out double peakDegS)
        {
            double endDeg;
            return ReturnTime(kmh, springNm, 3.8, 0, out overDeg, out peakDegS, out endDeg);
        }

        // 0.17: base com Natural Damper e atrito de arranque variaveis; o amortecedor pedido pela app tambem e aplicado
        // (escala suposta: coef 10000 = 7,5 Nm por eixo/s, como no modelo de calibracao).
        private static double ReturnTime(double kmh, double springNm, double baseDamping, double stiction,
            out double overDeg, out double peakDegS, out double endDeg)
        {
            return ReturnTime(kmh, springNm, baseDamping, stiction, 0.02, out overDeg, out peakDegS, out endDeg);
        }

        private static double ReturnTime(double kmh, double springNm, double baseDamping, double stiction, double coulomb,
            out double overDeg, out double peakDegS, out double endDeg)
        {
            return ReturnTime(kmh, springNm, baseDamping, stiction, coulomb, true, out overDeg, out peakDegS, out endDeg);
        }

        // measured = the base's constant-force sign is known (Measure my wheel), as on the author's CSL DD (-1)
        private static Settings DdMeasured()
        {
            Settings s = Dd(); s.BaseDevice = "0EB7:0020"; s.ProbeDevice = "0EB7:0020"; s.ProbeConstSign = -1; s.NewCentering = true; return s;
        }

        private static double ReturnTime(double kmh, double springNm, double baseDamping, double stiction, double coulomb, bool measured,
            out double overDeg, out double peakDegS, out double endDeg)
        {
            Settings s = measured ? DdMeasured() : Dd();
            s.NewCentering = true;   // these checks are for the 0.18 centering (beta option)
            DiConditionMapper m = new DiConditionMapper();
            VirtualWheel w = new VirtualWheel();
            w.Damping = baseDamping; w.Stiction = stiction; w.Coulomb = coulomb;
            w.Pos = 90.0 / 540.0;
            ForceRequest r = Req(springNm, 0.9, 0.05, 0.02, 0, 0, 0, 0);
            r.SpeedKmh = kmh; r.MassT = 8;
            double dt = 0.001, appDt = 1.0 / 60.0, nextApp = 0, t = 0, tIn = -1;
            int coef = 0, sat = 0, off = 0, dc = 0, ds = 0, cm = 0;
            overDeg = 0; peakDegS = 0;
            while (t < 6.0)
            {
                if (t >= nextApp)
                {
                    FfbOutput o = m.Map(r, w.Pos, appDt, s);
                    coef = o.SpringCoef; sat = o.SpringSat; off = o.SpringOffset; dc = o.DamperCoef; ds = o.DamperSat; cm = o.ConstMag;
                    nextApp += appDt;
                }
                double f = coef / 10000.0 * (off - w.Pos * 10000.0);
                f = Math.Max(-sat, Math.Min(sat, f)) / 10000.0 * s.PeakNm;
                double dmp = Math.Min(ds / 10000.0 * s.PeakNm, Math.Abs(dc / 10000.0 * 7.5 * w.Vel));
                f -= Math.Sign(w.Vel) * dmp;
                f += s.ConstSignFor(s.BaseDevice) * cm / 10000.0 * s.PeakNm;   // physical torque of the constant force
                w.Step(f, dt);
                t += dt;
                peakDegS = Math.Max(peakDegS, Math.Abs(w.Vel) * 540.0);
                if (tIn < 0 && Math.Abs(w.Pos) * 540.0 < 2.0) tIn = t;
                if (tIn >= 0) overDeg = Math.Max(overDeg, -w.Pos * 540.0);
            }
            endDeg = w.Pos * 540.0;
            return tIn;
        }

        // 0.17.1: o amortecedor adaptativo nao pode subir por causa de UMA leitura de velocidade errada
        // (trace do FH16, 2026-11-29: dampK ~2750 com o volante a regressar devagar). Excesso continuo, sim.
        private static void FalseDampTest()
        {
            Settings s = Dd();
            ForceRequest r = Req(0.7, 0.9, 0.05, 0.02, 0, 0, 0, 0);
            r.SpeedKmh = 22; r.MassT = 15;
            DiConditionMapper m = new DiConditionMapper();
            double pos = -0.86, dt = 1.0 / 60.0;
            int dMin = int.MaxValue, dMax = 0;
            for (int i = 0; i < 120; i++)
            {
                double p = pos + i * 0.0004;                 // ~13 graus/s para o centro
                if (i == 40 || i == 41) p += 0.02;           // posicao isolada errada
                FfbOutput o = m.Map(r, p, dt, s);
                dMin = Math.Min(dMin, o.DamperCoef); dMax = Math.Max(dMax, o.DamperCoef);
            }
            m = new DiConditionMapper();
            bool cut = false;
            for (int i = 0; i < 60; i++)
            {
                double p = pos + i * 0.012;                  // ~390 graus/s
                FfbOutput o = m.Map(r, p, dt, s);
                dMin = Math.Min(dMin, o.DamperCoef); dMax = Math.Max(dMax, o.DamperCoef);
                if (Math.Abs(p) > 0.05 && Math.Abs(o.SpringOffset - p * 10000.0) < 50) cut = true;
            }
            // 0.17.1: sem regulador. O amortecimento nao depende de leituras de velocidade (nem certas nem erradas)
            Ok("centering: damping does not switch on and off with the wheel speed", dMin == dMax && dMin > 0);
            Ok("centering: a fast return never cuts the centering force to zero", !cut);
        }

        // 0.17.1: medicao automatica do volante contra volantes simulados (o binario da base e calculado aqui a partir
        // dos efeitos pedidos; a forca constante pode ter o sentido contrario ao eixo, como se suspeita na CSL DD).
        private static WheelProbe RunProbe(double damping, double stiction, int constSign) { return RunProbe(damping, stiction, constSign, 1); }

        // 0.19.2: the window freezes for 0.3 s in the middle of a measurement
        private static double pauseAt;
        internal static WheelProbe RunProbeWithPause(double at) { pauseAt = at; try { return RunProbe(0.005, 0.1, 1, 1); } finally { pauseAt = 0; } }

        // offsetMode: how the base applies the spring's moved centre: 1 normal, 0 ignored, -1 the other way round
        // (0.19.2: the Thrustmaster T598 in Advanced Mode never reached 90 degrees with the old moved-centre spring, #17)
        private static WheelProbe RunProbe(double damping, double stiction, int constSign, int offsetMode)
        {
            Settings s = Dd();
            SimulatedEffectDevice d = new SimulatedEffectDevice(SimProfile.Standard);
            VirtualWheel w = new VirtualWheel(); w.Damping = damping; w.Stiction = stiction; d.Wheel = w;
            WheelProbe p = new WheelProbe(d, s);
            double t = 0, dt = 0.001, next = 0;
            while (t < 120 && !p.Finished)
            {
                if (t >= next && !(pauseAt > 0 && t > pauseAt && t < pauseAt + 0.3)) { p.Step(t); next += 1.0 / 60.0; }
                double f = d.SpringCoef / 10000.0 * (offsetMode * d.SpringOffset - w.Pos * 10000.0);
                f = Math.Max(-d.SpringSat, Math.Min(d.SpringSat, f)) / 10000.0 * s.PeakNm;
                f -= Math.Sign(w.Vel) * Math.Min(d.DamperSat / 10000.0 * s.PeakNm, Math.Abs(d.DamperCoef / 10000.0 * 7.5 * w.Vel));
                f += constSign * d.Constant / 10000.0 * s.PeakNm;
                w.Step(f, dt);
                t += dt;
            }
            return p;
        }

        private static void WheelProbeTest()
        {
            bool all = true, sign = true, reached = true; string why = "";
            foreach (double[] b in new double[][] { new double[] { 0.9, 0 }, new double[] { 0.9, 0.3 }, new double[] { 3.8, 0 }, new double[] { 0.3, 0.05 } })
                foreach (int cs in new int[] { -1, 1 })
                {
                    WheelProbe p = RunProbe(b[0], b[1], cs);
                    if (!p.Ok) { all = false; why += " [" + b[0] + "/" + b[1] + "/" + cs + ": " + p.Error + "]"; continue; }
                    if (p.ConstSign != cs) sign = false;
                    foreach (ProbeTrial tr in p.Trials) if (!tr.Reached) reached = false;
                }
            Ok("wheel measurement: completes on bases with high/low damping and start-up friction" + why, all);
            Ok("wheel measurement: finds the direction of the constant force (normal and inverted bases)", sign);
            Ok("wheel measurement: every release reaches the centre zone on these bases", reached);
            // 0.19.2 (#17): bases that ignore or invert the spring's moved centre still complete (start angle by constant force)
            bool t598 = true; string why2 = "";
            foreach (int om in new int[] { 0, -1 })
                foreach (int cs in new int[] { -1, 1 })
                {
                    WheelProbe q = RunProbe(0.9, 0.05, cs, om);
                    if (!q.Ok || q.ConstSign != cs) { t598 = false; why2 += " [offset " + om + "/" + cs + ": " + q.Error + "]"; }
                }
            Ok("wheel measurement: completes without needing a spring with a moved centre" + why2, t598);
            Ok("wheel measurement: start-angle force points to the target, saturates and brakes when moving fast",
                WheelProbe.MoveTorque(0, 100.0 / 540.0, 0, 1.0) == 1.0 && WheelProbe.MoveTorque(0.4, 100.0 / 540.0, 0, 1.0) == -1.0
                && Math.Abs(WheelProbe.MoveTorque(100.0 / 540.0, 100.0 / 540.0, 0, 1.0)) < 1e-9 && WheelProbe.MoveTorque(90.0 / 540.0, 100.0 / 540.0, 400, 1.0) < 0);
            WheelProbe held = RunProbe(0.9, 3.0, 1);   // volante preso (maos): nao se mexe com forcas pequenas
            Ok("wheel measurement: stops safely when the wheel does not move", held.Finished && !held.Ok);
            // analise: um regresso com uma paragem a meio conta 1 paragem; um regresso liso conta 0
            ProbeTrial smooth = new ProbeTrial(), stop = new ProbeTrial();
            for (int i = 0; i <= 80; i++)
            {
                double tt = i / 60.0;
                smooth.T.Add(tt); smooth.P.Add((90 - 80 * tt) / 540.0);
                stop.T.Add(tt); stop.P.Add((90 - 80 * Math.Min(tt, 0.4) - 80 * Math.Max(0, tt - 0.6)) / 540.0);
            }
            ProbeAnalysis.Analyze(smooth); ProbeAnalysis.Analyze(stop);
            Ok("wheel measurement: a smooth return has no stalls", smooth.Reached && smooth.Stalls == 0);
            Ok("wheel measurement: a return that stops half way is detected", stop.Reached && stop.Stalls == 1);
        }

        // 0.18 (experimental Input Router): physical inputs -> FS25 names, learning, bridge format. The Lua half is tested
        // in tests/lua (run by build.bat when Python + lupa are available).
        private static void InputRouterTest()
        {
            string dev = "<inputDevice><deviceId vendorId=\"046D\" productId=\"C262\" /><buttonMappings>"
                + "<buttonMapping physical=\"2\" logical=\"0\" label=\"X\" />"
                + "<buttonMapping physical=\"4\" logical=\"4\" label=\"RB\" />"
                + "<buttonMapping physical=\"30\" logical=\"17\" label=\"DP-Right\" />"
                + "<buttonMapping physical=\"31\" logical=\"19\" label=\"DP-Left\" />"
                + "</buttonMappings><axisMappings><axisMapping physical=\"SLIDER1\" logical=\"12\" scale=\"-1\" offset=\"1\" label=\"CLT\" /></axisMappings></inputDevice>";
            Fs25DeviceMap map = Fs25DeviceMap.Parse(dev);
            SortedSet<string> a = ButtonNames.Names(new List<string> { "B0", "B9" }, null, null);
            Ok("router names: a wheel without a FS25 file uses the real numbering (button 0 = BUTTON_1)", a.Count == 2 && a.Contains("BUTTON_1") && a.Contains("BUTTON_10"));
            SortedSet<string> g = ButtonNames.Names(new List<string> { "B2", "P1", "P3", "A6" }, map, null);
            Ok("router names: G920 file - X (button 3 in Windows) is BUTTON_1, D-pad right/left BUTTON_18/BUTTON_20; pedals never from the file",
                g.Contains("BUTTON_1") && g.Contains("BUTTON_18") && g.Contains("BUTTON_20") && g.Count == 3);
            SortedSet<string> c = ButtonNames.Names(new List<string> { "B17", "B40" }, map, null);
            Ok("router names: a button outside the file never takes a number the file gives to another input", !c.Contains("BUTTON_18") && c.Contains("BUTTON_41") && c.Count == 1);
            Dictionary<string, string> learned = new Dictionary<string, string>(); learned["B17"] = "BUTTON_25"; learned["P0"] = "BUTTON_33";
            SortedSet<string> l = ButtonNames.Names(new List<string> { "B17", "P0", "B2" }, map, learned);
            Ok("router names: what was learned from the game wins over the file and the real numbering", l.Contains("BUTTON_25") && l.Contains("BUTTON_33") && l.Contains("BUTTON_1"));
            SortedSet<string> dp = ButtonNames.Names(new List<string> { "P0", "P2" }, null, null);
            Ok("router names: D-pad without a file -> BUTTON_17 (up) .. BUTTON_20 (left), FS25's numbering", dp.Contains("BUTTON_17") && dp.Contains("BUTTON_19") && dp.Count == 2);
            SortedSet<string> sk = ButtonNames.Names(new List<string> { "B0", "B1" }, null, null, new List<string> { "B1" });
            Ok("router names: a button set up by hand in the app keeps its key (not sent to the game too)", sk.Count == 1 && sk.Contains("BUTTON_1"));
            List<string> keys = ButtonNames.PhysicalKeys(new bool[] { false, true }, new bool[] { false, true, true, false }, new int[] { 9000, 0, 0, 8000 }, new int[] { 0, 0, 0, 0 });
            Ok("router keys: buttons, D-pad diagonal as two directions, pedal pushed; steering never a button",
                keys.Count == 4 && keys.Contains("B1") && keys.Contains("P1") && keys.Contains("P2") && keys.Contains("A3") && !keys.Contains("A0"));

            ButtonLearner le = new ButtonLearner();
            ButtonLearner held = new ButtonLearner();
            held.Observe(new List<string> { "B2" }, new List<string> { "BUTTON_1" });
            bool longPress = held.Observe(new List<string> { "B2" }, new List<string> { "BUTTON_1" }) | held.Observe(new List<string> { "B2" }, new List<string> { "BUTTON_1" });
            Ok("router learning: one long press seen many times is not enough (needs two separate presses)", !longPress && held.Learned.Count == 0);
            bool once = le.Observe(new List<string> { "B2" }, new List<string> { "BUTTON_1" });
            le.Observe(new List<string>(), new List<string>());
            le.Observe(new List<string> { "B2" }, new List<string>());   // DirectInput a frame ahead of the game: ignored, nothing reset
            bool twice = le.Observe(new List<string> { "B2" }, new List<string> { "BUTTON_1" });
            Ok("router learning: one button seen twice in the game -> learned", !once && twice && le.Learned["B2"] == "BUTTON_1");
            bool two = le.Observe(new List<string> { "B3", "B4" }, new List<string> { "BUTTON_2" }) | le.Observe(new List<string> { "B3", "B4" }, new List<string> { "BUTTON_2" });
            bool none = le.Observe(new List<string> { "B5" }, new List<string>()) | le.Observe(new List<string> { "B5" }, new List<string>());
            Ok("router learning: two buttons at once, or nothing seen by the game -> nothing learned", !two && !none && le.Learned.Count == 1);
            for (int i = 0; i < ButtonLearner.IdleFrames; i++) le.Observe(new List<string> { "A3" }, new List<string>());   // pedal misread as held
            le.Observe(new List<string> { "P1", "A3" }, new List<string> { "BUTTON_18" }); le.Observe(new List<string> { "A3" }, new List<string>()); le.Observe(new List<string> { "P1", "A3" }, new List<string> { "BUTTON_18" });
            Ok("router learning: the D-pad is learned too (a pedal held at the same time is ignored)", le.Learned.ContainsKey("P1") && le.Learned["P1"] == "BUTTON_18");
            le.Observe(new List<string> { "B7" }, new List<string> { "BUTTON_1" }); le.Observe(new List<string>(), new List<string>()); le.Observe(new List<string> { "B7" }, new List<string> { "BUTTON_1" });
            Ok("router learning: one FS25 name belongs to one physical button (old pair replaced)", le.Learned.ContainsKey("B7") && le.Learned["B7"] == "BUTTON_1" && !le.Learned.ContainsKey("B2"));

            // real case (CSL DD, 30 Nov 2026): FS25 always reports BUTTON_121 pressed; physical B26 is BUTTON_31
            ButtonLearner lr = new ButtonLearner();
            for (int i = 0; i < ButtonLearner.IdleFrames; i++) lr.Observe(new List<string> { "A5" }, new List<string> { "BUTTON_121" });
            lr.Observe(new List<string> { "B26", "A5" }, new List<string> { "BUTTON_31", "BUTTON_121" });
            lr.Observe(new List<string> { "A5" }, new List<string> { "BUTTON_121" });
            bool got = lr.Observe(new List<string> { "B26", "A5" }, new List<string> { "BUTTON_31", "BUTTON_121" });
            Ok("router learning: an input FS25 always shows as pressed does not block learning (CSL DD B26 = BUTTON_31)", got && lr.Learned["B26"] == "BUTTON_31");
            // G920 (ByFe, 1 Dec 2026): clutch bound as HALF_AXIS_3 = FS25 axis 13 (file: logical 12); Windows reports it on the slider
            ButtonLearner lc = new ButtonLearner();
            lc.Observe(new List<string> { "A6" }, new List<string> { "HALF_AXIS_3" });
            lc.Observe(new List<string>(), new List<string>());
            bool lcl = lc.Observe(new List<string> { "A6" }, new List<string> { "HALF_AXIS_3" });
            ButtonLearner lx = new ButtonLearner();
            lx.Observe(new List<string> { "A6" }, new List<string> { "BUTTON_4" });
            lx.Observe(new List<string>(), new List<string>());
            bool mixed = lx.Observe(new List<string> { "A6" }, new List<string> { "BUTTON_4" });
            Ok("router learning: a pedal is learned as a FS25 half axis (G920 clutch A6 = HALF_AXIS_3), never as a button", lcl && lc.Learned["A6"] == "HALF_AXIS_3" && !mixed);
            // ByFe: the brake also toggled the direction - the file's "RZ" is the brake in Windows; the clutch is the slider
            Dictionary<string, string> g920 = ButtonLearner.KnownPairs(0x046D, 0xC262);
            Ok("router names: G920 - only the clutch (A6) is HALF_AXIS_3, the brake (A5) gives nothing, no default for pedals",
                ButtonNames.Names(new List<string> { "A6" }, map, g920).Contains("HALF_AXIS_3") && ButtonNames.Names(new List<string> { "A5" }, map, g920).Count == 0
                && ButtonNames.Names(new List<string> { "A2" }, null, null).Count == 0);
            Ok("router names: a name learned for one input is never produced by another (default/file)",
                ButtonNames.Names(new List<string> { "B30" }, null, ButtonLearner.KnownPairs(0x0EB7, 0x0020)).Count == 0);
            Ok("router learning: G920 clutch ships with the app", ButtonLearner.KnownPairs(0x046D, 0xC262)["A6"] == "HALF_AXIS_3");
            Ok("router learning: pairs known from real wheels ship with the app (CSL DD B26)", ButtonLearner.KnownPairs(0x0EB7, 0x0020)["B26"] == "BUTTON_31" && ButtonLearner.KnownPairs(0x044F, 0xB696).Count == 0);
            string x = ButtonBridge.Format(42, true, "044F", "B696", new string[] { "BUTTON_1", "BUTTON_5" }, new List<string> { "7+BUTTON_5", "8+BUTTON_1" }, 1, 3);
            Ok("router bridge: fixed size line with state, transitions and wheel id",
                x.Length == 1024 && x.Contains("q=\"000042\"") && x.Contains("e=\"1\"") && x.Contains("v=\"044F\" p=\"B696\"") && x.Contains("n=\"BUTTON_1 BUTTON_5\"") && x.Contains("t=\"7+BUTTON_5,8+BUTTON_1\""));
            Ok("keys: FS25 recognised by its executables (launcher and game), any folder",
                ButtonMapper.IsGameImage(@"D:\SteamLibrary\steamapps\common\Farming Simulator 25\x64\FarmingSimulator2025Game.exe", null)
                && ButtonMapper.IsGameImage(@"C:\Program Files\WindowsApps\GIANTS.FS25_1.0_x64__abc\FarmingSimulator2025.exe", null));
            Ok("keys: a browser or this app never counts as the game; unknown -> no", !ButtonMapper.IsGameImage(@"C:\Program Files\Google\Chrome\Application\chrome.exe", null)
                && !ButtonMapper.IsGameImage(@"C:\Users\x\AppData\Local\Programs\FS25 RealFFB\RealFFB.exe", null) && !ButtonMapper.IsGameImage(null, null));
            Ok("keys: any exe inside the installed game folder counts (other editions' names)",
                ButtonMapper.IsGameImage(@"G:\Games\FS25\x64\fs25.exe", @"G:\Games\FS25") && !ButtonMapper.IsGameImage(@"G:\Games\FS25b\x.exe", @"G:\Games\FS25"));
            Ok("router: on by default since 0.18.0 (keyboard keys are the fallback)", new Settings().ButtonRouter);
        }

        // 0.16.3: botoes do volante escondido. So o volante e traduzido; os outros comandos ficam com o jogo.
        private static void WheelButtonImportTest()
        {
            string w = "0_044F-B696-0000-0000-0000-504944564944", stick = "0_044F-0417-0000-0000-0000-504944564944";
            string xml = "<inputBinding>"
                + "<actionBinding action=\"TOGGLE_LIGHTS\"><binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_l\" axisComponent=\"+\" />"
                + "<binding device=\"" + w + "\" input=\"BUTTON_1\" axisComponent=\"+\" /></actionBinding>"
                + "<actionBinding action=\"ATTACH\"><binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_lctrl KEY_q\" axisComponent=\"+\" />"
                + "<binding device=\"" + w + "\" input=\"BUTTON_12\" axisComponent=\"+\" /></actionBinding>"
                + "<actionBinding action=\"DBL_RADIO_VOL_UP\"><binding device=\"" + w + "\" input=\"BUTTON_23\" axisComponent=\"+\" /></actionBinding>"
                + "<actionBinding action=\"LOWER_IMPLEMENT\"><binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_v\" axisComponent=\"+\" />"
                + "<binding device=\"" + stick + "\" input=\"BUTTON_16\" axisComponent=\"+\" /></actionBinding>"
                + "<actionBinding action=\"AXIS_STEER\"><binding device=\"" + w + "\" input=\"AXIS_1\" axisComponent=\"+\" /></actionBinding>"
                + "</inputBinding>";
            List<string> missing = new List<string>();
            int others;
            List<ButtonMapper.Mapping> m = ButtonMapper.BuildFromBindings(xml, 0x044F, 0xB696, "Thrustmaster Advanced Mode Racer", missing, out others);
            bool lights = false, attach = false, onlyWheel = true;
            foreach (ButtonMapper.Mapping x in m)
            {
                if (x.DeviceId != ButtonMapper.WheelId) onlyWheel = false;
                if (x.Action == "TOGGLE_LIGHTS" && x.Index == 0 && x.Vks.Length == 1 && x.Vks[0] == 0x4C) lights = true;
                if (x.Action == "ATTACH" && x.Index == 11 && x.Vks.Length == 2 && x.Vks[0] == 0xA2 && x.Vks[1] == 0x51) attach = true;
            }
            Ok("wheel buttons: BUTTON_1 -> key of its action (L)", lights);
            Ok("wheel buttons: key combinations work (Ctrl+Q on BUTTON_12)", attach);
            Ok("wheel buttons: only the hidden wheel is translated, other controllers stay with the game", onlyWheel && m.Count == 2 && others == 1);
            Ok("wheel buttons: actions with no keyboard key are reported", missing.Count == 1 && missing[0].StartsWith("DBL_RADIO_VOL_UP"));

            // 0.17.2: o FS25 pode numerar o volante com outro prefixo ("1_", "2_"...) quando ha varios comandos
            // (relato de um G920): antes so "0_" era aceite e nada era importado
            string xmlP = xml.Replace("\"" + w + "\"", "\"1_" + w.Substring(2) + "\"");
            List<string> missP = new List<string>();
            int othP;
            List<ButtonMapper.Mapping> mP = ButtonMapper.BuildFromBindings(xmlP, 0x044F, 0xB696, "T", missP, out othP);
            List<string> addP = new List<string>();
            ButtonMapper.AddFreeKeys(xmlP, 0x044F, 0xB696, addP);
            Ok("wheel buttons: works whatever number FS25 puts before the wheel id (1_, 2_...)", mP.Count == 2 && missP.Count == 1 && addP.Count == 1);

            // 0.17.2: lista de comandos no ficheiro do FS25 e PID alternativo do mesmo fabricante (T248: volante e
            // FarmSticks sao todos 044F). As FarmSticks estao ligadas como outros comandos, por isso nunca contam.
            Dictionary<string, int> devs = ButtonMapper.BindingDevices(xml);
            Ok("wheel buttons: controllers in FS25's file are counted", devs.Count == 2 && devs["044F:B696"] == 4 && devs["044F:0417"] == 1);
            string xmlAlt = xml.Replace(w, "0_044F-B66E-0000-0000-0000-504944564944");
            Dictionary<string, int> devA = ButtonMapper.BindingDevices(xmlAlt);
            int alt = ButtonMapper.FallbackPid(devA, 0x044F, 0xB696, new List<string> { "044F:0417", "044F:0416" });
            int none = ButtonMapper.FallbackPid(devA, 0x044F, 0xB696, new List<string> { "044F:0417", "044F:B66E" });
            int amb = ButtonMapper.FallbackPid(ButtonMapper.BindingDevices(xmlAlt.Replace(stick, "0_044F-B65D-0000")), 0x044F, 0xB696, new List<string>());
            Ok("wheel buttons: same maker, other product id, not another connected controller -> used", alt == 0xB66E);
            Ok("wheel buttons: a connected controller is never taken for the wheel", none == -1);
            Ok("wheel buttons: two candidates -> no guessing", amb == -1);

            // 0.17.2: comandos conhecidos do FS25 (ex.: Logitech G920) tem um ficheiro em inputDevices que renumera os
            // botoes (physical -> logical) e poe o D-pad como botoes "DP-...". Caso real relatado no GitHub: ENTER no
            // BUTTON_1 disparava com a patilha, o D-pad e a embraiagem (HALF_AXIS_3) nao faziam nada.
            string dev = "<inputDevice><deviceId vendorId=\"046D\" productId=\"C262\" /><category>wheel</category><buttonMappings>"
                + "<buttonMapping physical=\"2\" logical=\"0\" label=\"X\" />"
                + "<buttonMapping physical=\"4\" logical=\"4\" label=\"RB\" />"
                + "<buttonMapping physical=\"30\" logical=\"17\" label=\"DP-Right\" />"
                + "<buttonMapping physical=\"31\" logical=\"19\" label=\"DP-Left\" />"
                + "</buttonMappings><axisMappings>"
                + "<axisMapping physical=\"X\" logical=\"0\" scale=\"1\" offset=\"0\" label=\"STR\" />"
                + "<axisMapping physical=\"SLIDER1\" logical=\"12\" scale=\"-1\" offset=\"1\" label=\"CLT\" />"
                + "</axisMappings></inputDevice>";
            Fs25DeviceMap dm = Fs25DeviceMap.Parse(dev);
            Ok("FS25 device file: recognised by vendor/product id, not by others", Fs25DeviceMap.Matches(dev, 0x046D, 0xC262) && !Fs25DeviceMap.Matches(dev, 0x0EB7, 0x0020));
            string g = "0_046D-C262-9604-XFw/XEhJRA==";
            string gx = "<inputBinding>"
                + "<actionBinding action=\"ENTER\"><binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_e\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/>"
                + "<binding device=\"0_XINPUT_GAMEPAD\" input=\"BUTTON_1\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/>"
                + "<binding device=\"" + g + "\" input=\"BUTTON_1\" axisComponent=\"+\" neutralInput=\"0\" index=\"2\"/></actionBinding>"
                + "<actionBinding action=\"SWITCH_VEHICLE\"><binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_tab\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/>"
                + "<binding device=\"" + g + "\" input=\"BUTTON_18\" axisComponent=\"+\" neutralInput=\"0\" index=\"2\"/></actionBinding>"
                + "<actionBinding action=\"DIRECTION_CHANGE\"><binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_space\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/>"
                + "<binding device=\"0_XINPUT_GAMEPAD\" input=\"HALF_AXIS_1 BUTTON_11\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/>"
                + "<binding device=\"" + g + "\" input=\"HALF_AXIS_3\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/></actionBinding>"
                + "</inputBinding>";
            List<string> gm = new List<string>();
            int go;
            List<ButtonMapper.Mapping> gl = ButtonMapper.BuildFromBindings(gx, 0x046D, 0xC262, "Logitech G920", gm, out go, dm);
            bool enter = false, dpad = false, clutch = false;
            foreach (ButtonMapper.Mapping x in gl)
            {
                if (x.Action == "ENTER" && x.Kind == 0 && x.Index == 2) enter = true;                           // logico 0 -> botao real 2
                if (x.Action == "SWITCH_VEHICLE" && x.Kind == 0 && x.Index == ButtonMapper.PovBase + 1) dpad = true;   // DP-Right
                if (x.Action == "DIRECTION_CHANGE" && x.Kind == 1 && x.Index == 6 && x.Sign == 0) clutch = true;  // embraiagem = slider
            }
            Ok("G920: BUTTON_1 goes to the real button FS25 uses for it (not the paddle)", enter);
            Ok("G920: the D-pad works (BUTTON_18 = D-pad right)", dpad);
            Ok("G920: a pedal bound as a button works (clutch HALF_AXIS_3 -> change direction)", clutch);
            Ok("G920: the Xbox gamepad's bindings are left to the game", gl.Count == 3);
            string bx = "<inputBinding><actionBinding action=\"AXIS_BRAKE_VEHICLE\"><binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_s\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/>"
                + "<binding device=\"" + g + "\" input=\"HALF_AXIS_2\" axisComponent=\"+\" neutralInput=\"0\" index=\"1\"/></actionBinding></inputBinding>";
            int bo; List<string> bm2 = new List<string>();
            Ok("wheel buttons: driving controls (brake pedal) are never turned into keys", ButtonMapper.BuildFromBindings(bx, 0x046D, 0xC262, "G920", bm2, out bo, dm).Count == 0);
            bool[] dirs = new bool[4];
            FfbDevice.PovToDirs(9000, dirs); bool right = dirs[1] && !dirs[0] && !dirs[2] && !dirs[3];
            FfbDevice.PovToDirs(-1, dirs); bool centred = !dirs[0] && !dirs[1] && !dirs[2] && !dirs[3];
            FfbDevice.PovToDirs(4500, dirs); bool diag = dirs[0] && dirs[1];
            Ok("D-pad: right / centred / diagonal read correctly", right && centred && diag);

            // acoes sem tecla: recebem uma tecla livre, sem mexer em mais nada
            string xml2 = xml.Replace("KEY_v", "KEY_KP_0");   // KP_0 ja usada: a livre tem de ser outra
            List<string> added = new List<string>();
            string fixedXml = ButtonMapper.AddFreeKeys(xml2, 0x044F, 0xB696, added);
            bool valid = true;
            try { new System.Xml.XmlDocument().LoadXml(fixedXml); } catch { valid = false; }
            List<string> added2 = new List<string>();
            string again = ButtonMapper.AddFreeKeys(fixedXml, 0x044F, 0xB696, added2);
            List<string> miss2 = new List<string>();
            int oth2;
            List<ButtonMapper.Mapping> m2 = ButtonMapper.BuildFromBindings(fixedXml, 0x044F, 0xB696, "T", miss2, out oth2);
            bool radio = false;
            foreach (ButtonMapper.Mapping x in m2) if (x.Action == "DBL_RADIO_VOL_UP" && x.Index == 22 && x.Vks.Length == 1 && x.Vks[0] == 0x61) radio = true;
            Ok("free keys: the action with no key gets a key nobody uses (numpad 1)", added.Count == 1 && radio && miss2.Count == 0);
            Ok("free keys: the file stays valid XML and the rest is untouched",
                valid && fixedXml.Replace("<binding device=\"KB_MOUSE_DEFAULT\" input=\"KEY_KP_1\" axisComponent=\"+\" />", "") == xml2);
            Ok("free keys: running it again changes nothing", added2.Count == 0 && again == fixedXml);
        }

        // 0.16.2: cartao de apoio. Endereco fixo, imagem embutida, textos traduzidos.
        private static void SupportLinkTest()
        {
            Ok("support: Ko-fi address is the fixed constant", MainForm.KofiUrl == "https://ko-fi.com/optimuszuka");
            System.IO.Stream st = typeof(MainForm).Assembly.GetManifestResourceStream("RealFFB.kofi.png");
            bool img = false;
            if (st != null) using (System.Drawing.Image i = System.Drawing.Image.FromStream(st)) img = i.Width >= 64 && i.Height >= 64;
            Ok("support: coffee emote is embedded in the program", img);
            string[] keys = { "Support FS25 RealFFB", "FS25 RealFFB is free. If it helped you, you can buy the author a coffee on Ko-fi.", "PayPal or card · no account needed" };
            bool tr = true;
            foreach (string c in new[] { "pt", "es", "fr" })
            { L.Set(c); foreach (string k in keys) if (L.T(k) == k) tr = false; }
            L.Set("en");
            Ok("support: texts translated to PT, ES and FR", tr);
        }

        // 0.17.1: centragem estatica (sem regulador). Volante simulado: inercia 0,35, amortecimento 3,8; e a base MEDIDA
        // na CSL DD pela medicao automatica (0,4 Nm -> 53 graus/s, 0,8 Nm -> 131 graus/s: ~0,13 Nm de atrito +
        // ~2,75 Nm por eixo/s). NAO e um teste de hardware.
        // 0.18: the centering monitor recognises a clean return, a stop-and-go return and an unfinished one (synthetic)
        private static void CenteringMonitorTest()
        {
            CenteringMonitor m = new CenteringMonitor();
            double t = 0;
            for (double d = 60; d > -1; d -= 1.5) { t += 1.0 / 60; m.Feed(t, d / 540.0, true); }        // 90 deg/s, straight in
            for (int i = 0; i < 150; i++) { t += 1.0 / 60; m.Feed(t, -0.5 / 540.0, true); }
            Ok("centering monitor: a clean return is counted, no stop-and-go", m.Returns == 1 && m.Stops == 0);
            CenteringMonitor g = new CenteringMonitor(); t = 0;
            for (double d = 60; d > 30; d -= 1.5) { t += 1.0 / 60; g.Feed(t, d / 540.0, true); }
            for (int i = 0; i < 12; i++) { t += 1.0 / 60; g.Feed(t, 30 / 540.0, true); }                  // stops 200 ms at 30 deg
            for (double d = 30; d > -1; d -= 1.5) { t += 1.0 / 60; g.Feed(t, d / 540.0, true); }
            for (int i = 0; i < 150; i++) { t += 1.0 / 60; g.Feed(t, 0, true); }
            Ok("centering monitor: a return that stops and goes again is counted as stop-and-go", g.Returns == 1 && g.Stops == 1);
            CenteringMonitor u = new CenteringMonitor(); t = 0;
            for (double d = 60; d > 8; d -= 1.5) { t += 1.0 / 60; u.Feed(t, d / 540.0, true); }
            for (int i = 0; i < 200; i++) { t += 1.0 / 60; u.Feed(t, 8 / 540.0, true); }
            Ok("centering monitor: a return that stays 8 deg off is unfinished, residual ~8", u.Unfinished == 1 && Math.Abs(u.ResidualSum - 8) < 1);
            CenteringMonitor d0 = new CenteringMonitor(); t = 0;
            for (double d = 60; d > -1; d -= 1.5) { t += 1.0 / 60; d0.Feed(t, d / 540.0, false); }
            Ok("centering monitor: nothing counted when the vehicle does not centre", !d0.HasData);
        }

        // 0.18 candidate: native fixed-centre spring + small static-friction helper + native damper
        // (tools/sim/centering2.py; docs/CENTERING-0.18.md). Simulated only - NOT a hardware test.
        // 0.19: a wheel that cannot keep up with the GPS (weak base, wrong peak) must NOT cancel the GPS
        // 0.19: pedais (issue #14 MOMO, #13 curva do travao) e leitor de todos os eixos
        private static void PedalSafetyTest()
        {
            // linear = conta da 0.18
            double old = Math.Max(0, Math.Min(1, ((5000 - 0) / 10000.0 - 0.04) / 0.96));
            Ok("pedal: linear igual a 0.18", Math.Abs(PedalMath.Normalize(true, 5000, 0, 10000, false, 1.0) - old) < 1e-12);
            Ok("pedal: solto = 0", PedalMath.Normalize(true, 0, 0, 10000, false, 1.0) == 0);
            Ok("pedal: a fundo = 1", PedalMath.Normalize(true, 10000, 0, 10000, false, 1.0) == 1);
            // leitura invalida nunca da pedal (nem a fundo, nem meio)
            Ok("pedal: leitura invalida com acelerador a fundo = 0", PedalMath.Normalize(false, 10000, 0, 10000, false, 1.0) == 0);
            Ok("pedal: leitura invalida com travao a fundo = 0", PedalMath.Normalize(false, -10000, 10000, -10000, false, 1.6) == 0);
            Ok("pedal: eixo parado a 0 com calibracao -10000..10000 e leitura invalida = 0", PedalMath.Normalize(false, 0, -10000, 10000, false, 1.0) == 0);
            Ok("pedal: calibracao vazia = 0", PedalMath.Normalize(true, 5000, 3000, 3000, false, 1.0) == 0);
            // inversao = trocar solto/a fundo
            Ok("pedal: invertido solto (le a fundo) = 0", PedalMath.Normalize(true, 10000, 0, 10000, true, 1.0) == 0);
            Ok("pedal: invertido a fundo = 1", PedalMath.Normalize(true, 0, 0, 10000, true, 1.0) == 1);
            // curvas: 0 -> 0, 1 -> 1, monotonas, nunca NaN
            bool curvesOk = true;
            foreach (double c in new double[] { 0.7, 1.0, 1.6, 2.2, double.NaN, double.PositiveInfinity, -5, 99 })
            {
                double prev = -1;
                for (int v = -10000; v <= 10000; v += 250)
                {
                    double y = PedalMath.Normalize(true, v, -10000, 10000, false, c);
                    if (double.IsNaN(y) || y < 0 || y > 1 || y < prev) curvesOk = false;
                    prev = y;
                }
                if (PedalMath.Normalize(true, -10000, -10000, 10000, false, c) != 0 || PedalMath.Normalize(true, 10000, -10000, 10000, false, c) != 1) curvesOk = false;
            }
            Ok("travao: todas as curvas monotonas, 0 e 100%, sem NaN", curvesOk);
            Ok("travao: progressiva trava menos a meio", PedalMath.Normalize(true, 5000, 0, 10000, false, 1.6) < PedalMath.Normalize(true, 5000, 0, 10000, false, 1.0));
            Ok("travao: curva corrompida volta ao linear", PedalMath.SafeCurve(double.NaN) == 1.0 && PedalMath.SafeCurve(50) == 3.0 && PedalMath.CurveIndex(double.NaN) == 1);
            Ok("travao: indice das curvas", PedalMath.CurveIndex(0.7) == 0 && PedalMath.CurveIndex(1.6) == 2 && PedalMath.CurveIndex(2.2) == 3);

            // pedais desligados: protecao da 0.18; direcao a mexer nao a desliga
            int[] std = { 7000, 0, 0, 0, 0, 0, 0, 0 };
            Ok("pedais desligados: direcao a mexer (padrao)", PedalMath.PedalsDead(std, new int[0]));
            Ok("pedais desligados: sem eixos extra atribuidos", PedalMath.PedalsDead(std, null));
            Ok("pedais ligados: eixo extra atribuido a mexer", !PedalMath.PedalsDead(std, new int[] { -4000 }));
            Ok("pedais ligados: um eixo padrao fora de 0", !PedalMath.PedalsDead(new int[] { 0, 0, 0, 0, 0, 0, -10000, 0 }, null));

            // duplicados: o formato principal ja le X, Y, Z, Rx, Ry, Rz e 2 sliders (por ordem de instancia)
            Guid[] t = { PedalMath.StandardTypes[0], PedalMath.StandardTypes[1], PedalMath.StandardTypes[1], Guid.Empty, PedalMath.StandardTypes[6], PedalMath.StandardTypes[6], PedalMath.StandardTypes[6] };
            bool[] dup, steer;
            PedalMath.MarkDuplicates(t, out dup, out steer);
            Ok("eixos: X e a direcao", steer[0] && dup[0] && !steer[1]);
            Ok("eixos: 1.o Y duplicado, 2.o Y extra", dup[1] && !dup[2]);
            Ok("eixos: tipo desconhecido e extra", !dup[3]);
            Ok("eixos: 2 sliders duplicados, o 3.o extra", dup[4] && dup[5] && !dup[6]);

            // Detetar: padrao primeiro (CSL DD igual), extra so se nenhum padrao mexer; nunca abaixo do minimo
            bool[] all = new bool[12]; for (int k = 0; k < 12; k++) all[k] = true;
            int[] dStd = new int[12]; dStd[1] = 9000; dStd[9] = 9500;
            Ok("detetar: padrao ganha ao extra", PedalMath.ChooseAxis(dStd, 8, all) == 1);
            int[] dExt = new int[12]; dExt[6] = 300; dExt[10] = 12000;
            Ok("detetar: extra quando nenhum padrao mexe", PedalMath.ChooseAxis(dExt, 8, all) == 10);
            bool[] noSteer = (bool[])all.Clone(); noSteer[10] = false;
            Ok("detetar: eixo nao elegivel (direcao/invalido) ignorado", PedalMath.ChooseAxis(dExt, 8, noSteer) == -1);
            Ok("detetar: sem movimento = nada", PedalMath.ChooseAxis(new int[12], 8, all) == -1);
            int[] dTie = new int[12]; dTie[2] = 8000; dTie[3] = 8000;
            Ok("detetar: empate escolhe o indice mais baixo (como na 0.18)", PedalMath.ChooseAxis(dTie, 8, all) == 2);

            // identidade dos eixos extra: ordem diferente encontra o mesmo; ambiguo ou desaparecido = desligado
            string ka = PedalMath.AxisKey(Guid.Empty, 3, 1, 0x32, 0), kb = PedalMath.AxisKey(Guid.Empty, 4, 1, 0x35, 0);
            Ok("identidade: ordem de enumeracao mudou", PedalMath.ResolveKey(kb, new string[] { kb, ka }) == 0 && PedalMath.ResolveKey(kb, new string[] { ka, kb }) == 1);
            Ok("identidade: eixo desaparecido", PedalMath.ResolveKey(kb, new string[] { ka }) == -1);
            Ok("identidade: ambigua nao adivinha", PedalMath.ResolveKey(ka, new string[] { ka, ka }) == -1);
            Ok("identidade: vazia", PedalMath.ResolveKey("", new string[] { "" }) == -1);

            // intervalos reais do driver
            int sc;
            Ok("intervalo: 0..1023 a meio = 0", PedalMath.Scale(511, 0, 1023, out sc) && Math.Abs(sc) <= 10);
            Ok("intervalo: extremos", PedalMath.Scale(0, 0, 255, out sc) && sc == -10000 && PedalMath.Scale(255, 0, 255, out sc) && sc == 10000);
            Ok("intervalo: invalido recusado", !PedalMath.Scale(5, 7, 7, out sc) && !PedalMath.Scale(5, 10, 0, out sc));
            Ok("intervalo: sem overflow", PedalMath.Scale(int.MaxValue, int.MinValue, int.MaxValue, out sc) && sc == 10000);

            // definicoes: 0.18 sem as chaves novas; 0.19 ida e volta; valores corrompidos
            Settings s18 = Settings.FromLines(new string[] { "Pedal0=6;0;-10000", "Pedal1=5;10000;-10000" });
            Ok("definicoes 0.18: pedais iguais, sem inversao, travao linear", s18.PedalAxis[0] == 6 && s18.PedalFull[1] == -10000 && !s18.PedalInvert[0] && !s18.PedalInvert[1] && s18.BrakeCurve == 1.0 && s18.PedalKey[0] == "");
            Settings w = new Settings();
            w.PedalAxis[1] = 9; w.PedalKey[1] = kb; w.PedalInvert[2] = true; w.BrakeCurve = 1.6;
            Settings r = Settings.FromLines(w.ToText().Split('\n'));
            Ok("definicoes 0.19: ida e volta", r.PedalAxis[1] == 9 && r.PedalKey[1] == kb && r.PedalInvert[2] && !r.PedalInvert[1] && Math.Abs(r.BrakeCurve - 1.6) < 1e-9);
            Settings bad = Settings.FromLines(new string[] { "BrakeCurve=NaN", "PedalInvert=x;1", "PedalKey0=" });
            Ok("definicoes corrompidas: valores seguros", bad.BrakeCurve == 1.0 && !bad.PedalInvert[0] && bad.PedalInvert[1] && bad.PedalKey[0] == "");

            // 0.19 (2.a revisao)
            Ok("pedal: leitura invalida com inversao = 0", PedalMath.Normalize(false, 0, 0, 10000, true, 1.0) == 0);
            Ok("pedal: calibracao descendente (solto +10000, a fundo -10000)", PedalMath.Normalize(true, -10000, 10000, -10000, false, 1.0) == 1
                && PedalMath.Normalize(true, 10000, 10000, -10000, false, 1.0) == 0 && Math.Abs(PedalMath.Normalize(true, 0, 10000, -10000, false, 1.0) - (0.5 - 0.04) / 0.96) < 1e-9);
            Ok("pedal: calibracao com intervalo minusculo = 0", PedalMath.Normalize(true, 150, 0, 150, false, 1.0) == 0 && PedalMath.Normalize(true, -100, 0, -150, true, 1.0) == 0);
            Ok("pedal: limites inteiros sem overflow", PedalMath.Normalize(true, int.MaxValue, int.MinValue, int.MaxValue, false, 1.0) == 1
                && PedalMath.Normalize(true, int.MinValue, int.MinValue, int.MaxValue, false, 2.2) == 0);

            // eixos elegiveis no Detetar (n = 8 padrao + 4 extra)
            bool[] val = new bool[12]; for (int k = 0; k < 12; k++) val[k] = true;
            int[] dupOf = { 0, 2, -1, 3 };            // extra 8 = direcao (X), 9 = copia de Y(2)... (indices padrao)
            bool[] st = { true, false, false, false };
            bool[] e0 = PedalMath.Eligible(12, 8, val, dupOf, st, new int[] { -1, -1 });
            Ok("detetar: direcao nunca (padrao 0 e a sua copia)", !e0[0] && !e0[8]);
            Ok("detetar: livres sao elegiveis", e0[1] && e0[2] && e0[9] && e0[10] && e0[11]);
            bool[] e1 = PedalMath.Eligible(12, 8, val, dupOf, st, new int[] { 2, -1 });
            Ok("detetar: copia de um eixo padrao ja usado nao pode", !e1[2] && !e1[9] && e1[10]);
            bool[] e2 = PedalMath.Eligible(12, 8, val, dupOf, st, new int[] { 11, -1 });
            Ok("detetar: eixo padrao cujo extra ja esta usado nao pode", !e2[3] && !e2[11] && e2[2]);
            bool[] badVal = (bool[])val.Clone(); badVal[10] = false;
            Ok("detetar: eixo invalido nao e elegivel", !PedalMath.Eligible(12, 8, badVal, dupOf, st, new int[] { -1, -1 })[10]);
            int[] dLimit = new int[12]; dLimit[10] = PedalMath.DetectMinDelta - 1;
            Ok("detetar: abaixo do minimo nada; no minimo escolhe", PedalMath.ChooseAxis(dLimit, 8, e0) == -1 && PedalMath.ChooseAxis(new int[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, PedalMath.DetectMinDelta, 0 }, 8, e0) == 10);

            // copias exatas pelos objetos do formato principal (GetObjectInfo); sem eles, regra por tipo
            int[] stdT = { 0x00000102, 0x00000202, 0, 0, 0, 0x00000502, 0, 0 };   // X inst 1, Y inst 2, Rz inst 5
            int[] dw = { 0x00000102, 0x00000902, 0x00000202, 0x00000502 };
            Guid[] gt = { PedalMath.StandardTypes[0], Guid.Empty, PedalMath.StandardTypes[1], PedalMath.StandardTypes[5] };
            int[] dx = PedalMath.DuplicateOf(gt, dw, stdT);
            Ok("eixos: copia exata pela instancia", dx[0] == 0 && dx[1] == -1 && dx[2] == 1 && dx[3] == 5);
            int[] dh = PedalMath.DuplicateOf(gt, dw, new int[8]);
            Ok("eixos: sem objetos do formato principal usa o tipo", dh[0] == 0 && dh[1] == -1 && dh[2] == 1 && dh[3] == 5);

            // a identidade inclui o volante: a calibracao de outro volante nunca e reutilizada
            string keyMomo = "046D:CA03|" + ka, keyT = "044F:B696|" + ka;
            Ok("identidade: outro volante com o mesmo eixo nao serve", PedalMath.ResolveKey(keyMomo, new string[] { keyT }) == -1 && PedalMath.ResolveKey(keyMomo, new string[] { keyT, keyMomo }) == 1);

            // ponte: comandos velhos nunca ficam
            Ok("ponte: comandos recentes passam", !PedalMath.BridgeStale(1000, 900, PedalMath.BridgeStaleMs));
            Ok("ponte: leitura parada ha mais de 300 ms = pedais a 0", PedalMath.BridgeStale(1000, 600, PedalMath.BridgeStaleMs));
            Ok("ponte: volta do contador do Windows", PedalMath.BridgeStale(int.MinValue + 500, int.MaxValue - 100, PedalMath.BridgeStaleMs)
                && !PedalMath.BridgeStale(int.MinValue + 50, int.MaxValue - 100, PedalMath.BridgeStaleMs));

            // ligacao secundaria que nunca abriu (ou ja libertada): nada e valido, libertar duas vezes e seguro
            AllAxesReader none = new AllAxesReader();
            int nv;
            bool noneOk = !none.TryGet(0, out nv) && none.Count == 0;
            none.Release(); none.Release(); none.Read();
            Ok("eixos extra: sem ligacao nada e valido e libertar e idempotente", noneOk && !none.TryGet(0, out nv));

            // 0.19 (3.a revisao): GetObjectInfo parcial. So "nao encontrado" esconde um eixo; outros erros = desconhecido = 0.18
            int NF = PedalMath.DIERR_OBJECTNOTFOUND, EF = unchecked((int)0x80004005);
            bool[] av = PedalMath.StandardAvailability(new int[] { 0, 0, NF, NF, NF, 0, NF, NF });
            Ok("eixos padrao: os que nao existem ficam indisponiveis", av[0] && av[1] && !av[2] && av[5] && !av[6]);
            bool[] avp = PedalMath.StandardAvailability(new int[] { 0, EF, NF, 0, EF, NF, 0, 0 });
            Ok("eixos padrao: resposta parcial (erro desconhecido = disponivel)", avp[1] && avp[4] && !avp[2] && !avp[5] && avp[3]);
            bool[] avx = PedalMath.StandardAvailability(new int[] { EF, NF, NF, NF, NF, NF, NF, NF });
            bool allTrue = true; foreach (bool b in avx) if (!b) allTrue = false;
            Ok("eixos padrao: sem a direcao nao se confia nas respostas (todos como na 0.18)", allTrue);
            bool[] avn = PedalMath.StandardAvailability(new int[] { NF, NF, NF, NF, NF, NF, NF, NF });
            allTrue = true; foreach (bool b in avn) if (!b) allTrue = false;
            Ok("eixos padrao: driver que diz 'nao encontrado' para tudo = 0.18", allTrue);

            // chaves das builds de teste
            string mig;
            string[] now19 = { "046D:CA03|" + ka, "046D:CA03|" + kb };
            Ok("chaves: as da 0.19 resolvem sem migrar", PedalMath.ResolveKeyMigrating(now19[1], now19, out mig) == 1 && mig == null);
            Ok("chaves: as da 2.a build (sem volante) migram se forem unicas", PedalMath.ResolveKeyMigrating(kb, now19, out mig) == 1 && mig == now19[1]);
            Ok("chaves: migracao ambigua nao adivinha", PedalMath.ResolveKeyMigrating(ka, new string[] { "046D:CA03|" + ka, "046D:CA04|" + ka }, out mig) == -1 && mig == null);
            Ok("chaves: as da 1.a build (vazias) nao se adivinham", PedalMath.ResolveKeyMigrating("", now19, out mig) == -1 && mig == null);
        }

        // 0.19.1: MOZA effects reloaded after a stop (#16, #21); T598 shares the T248/T128 USB ID and is chosen by the user (#17)
        // 0.19.2: FS25's controls file is only written when the player asks; the mouse wheel does not change lists or number boxes
        private static void Release0192Test()
        {
            Ok("buttons: inputBinding.xml is never written unless the player turns on the old keyboard mode",
                !ButtonMapper.MayWriteKeys(false, false) && !ButtonMapper.MayWriteKeys(false, true) && !ButtonMapper.MayWriteKeys(true, true) && ButtonMapper.MayWriteKeys(true, false));
            Ok("buttons: old keyboard mode is off by default and saved", !new Settings().AddKeysToGameFile
                && Settings.FromLines(new[] { "AddKeysToGameFile=1" }).AddKeysToGameFile && !Settings.FromLines(new[] { "FollowAuto=1" }).AddKeysToGameFile);
            Ok("ui: the mouse wheel changes a list only while it is open, a number box only while typing in it",
                !WheelGuard.Allows(true, false, true) && WheelGuard.Allows(true, true, true) && !WheelGuard.Allows(false, false, false) && WheelGuard.Allows(false, false, true));
        }

        private static void Release0191Test()
        {
            CatalogEntry r9 = DeviceCatalog.Find(0x346E, 0x0002, "MOZA R9 Base");
            CatalogEntry r5 = DeviceCatalog.Find(0x346E, 0x0004, "MOZA R5 Base");
            CatalogEntry anyMoza = DeviceCatalog.Find(0x346E, 0x7777, "Gudsen Racing Base");
            CatalogEntry csl = DeviceCatalog.Find(0x0EB7, 0x0020, "FANATEC CSL DD");
            CatalogEntry g29 = DeviceCatalog.Find(0x046D, 0xC24F, "Logitech G29");
            Ok("moza: R9, R5 and any MOZA vendor ID reload their effects after a stop", r9.Quirks.ReloadAfterStop && r5.Quirks.ReloadAfterStop && anyMoza.Quirks.ReloadAfterStop);
            Ok("moza: other brands unchanged (no reload)", !csl.Quirks.ReloadAfterStop && !g29.Quirks.ReloadAfterStop && g29.Quirks.StopAllOnOpen);
            Ok("moza: quirk text round trip", DeviceQuirks.Parse("ReloadAfterStop").ToString().Contains("ReloadAfterStop"));
            CatalogEntry tm = DeviceCatalog.Find(0x044F, 0xB696, "Thrustmaster Advanced Mode Racer");
            Ok("t598: the shared USB ID names the T598 too and stays belt until the user chooses", tm.Model.Contains("T598") && tm.Drive == WheelDrive.Belt);
            CatalogEntry t598 = null;
            foreach (CatalogEntry m in DeviceCatalog.ModelsWithTorque()) if (m.Model == "Thrustmaster T598") t598 = m;
            Ok("t598: can be chosen in Calibrate force (5 Nm, direct drive)", t598 != null && Math.Abs(t598.PeakNm - 5) < 1e-9 && t598.Drive == WheelDrive.DirectDrive);
            Settings s = Settings.FromLines(new[] { "UserModelDrive=DirectDrive" });
            Settings bad = Settings.FromLines(new[] { "UserModelDrive=Warp" });
            Ok("t598: chosen drive saved and read back; unknown values ignored", s.UserModelDrive == "DirectDrive" && bad.UserModelDrive == "");
            WheelInfo wi = WheelCatalog.Find(0x044F, 0xB696, "Thrustmaster Advanced Mode Racer").WithDrive(WheelDrive.DirectDrive);
            Ok("t598: direct drive profile once chosen", !wi.GearProfile);

            // 0.19.1: vehicle view colours: shop colour > brand > vehicle type
            Ok("look: linear -> sRGB (0, 1, mid grey, out of range)", VehicleLook.ToSrgb(0) == 0 && VehicleLook.ToSrgb(1) == 255
                && Math.Abs(VehicleLook.ToSrgb(0.214) - 128) <= 1 && VehicleLook.ToSrgb(7) == 255 && VehicleLook.ToSrgb(double.NaN) == 0);
            Ok("look: brand names match however they are written", VehicleLook.Key("John Deere") == "JOHNDEERE" && VehicleLook.KnownBrand("Case IH") && VehicleLook.KnownBrand("CLAAS") && !VehicleLook.KnownBrand(""));
            TelemetryFrame lf = TelemetryServer.ParseLine("RFFB|1|seq=1|act=1|vtype=tractor|cat=TRACTORSM|brand=JOHNDEERE|col=0.0284,0.2101,0.0061,cfg|vsize=2.6,5.4");
            Ok("look: brand, shop colour and size are read from the mod", lf != null && lf.Brand == "JOHNDEERE" && Math.Abs(lf.ColG - 0.2101) < 1e-9 && lf.ColSource == "cfg"
                && Math.Abs(lf.SizeW - 2.6) < 1e-9 && Math.Abs(lf.SizeL - 5.4) < 1e-9);
            VehicleLook l1 = VehicleLook.Resolve(lf);
            Ok("look: the colour chosen in the shop wins (linear game colour converted to sRGB)", l1.Source == "shop colour" && Math.Abs(l1.Body.R - 48) <= 8 && Math.Abs(l1.Body.G - 125) <= 4 && l1.Body.B <= 30);
            TelemetryFrame lb = TelemetryServer.ParseLine("RFFB|1|seq=1|act=1|vtype=combineDrivable|cat=HARVESTERS|brand=CLAAS");
            VehicleLook l2 = VehicleLook.Resolve(lb);
            Ok("look: no shop colour -> the brand's colours", l2.Source == "brand CLAAS" && l2.Roof.R > 230);
            TelemetryFrame lt = TelemetryServer.ParseLine("RFFB|1|seq=1|act=1|vtype=truck|cat=TRUCKS|brand=SOMEMOD|col=nan,0.1,0.1,cfg");
            VehicleLook l3 = VehicleLook.Resolve(lt);
            Ok("look: unknown brand and a broken colour -> the vehicle type colour", l3.Source.StartsWith("vehicle type") && double.IsNaN(lt.ColR));
            TelemetryFrame lo = TelemetryServer.ParseLine("RFFB|1|seq=1|act=1|vtype=tractor");
            Ok("look: an older mod (no look fields) still draws", lo.Brand == "" && !VehicleLook.HasShopColour(lo) && VehicleLook.Resolve(lo).Body.A == 255);
            Ok("look: the log line says where the colour came from", VehicleLook.Describe(lf).Contains("shop colour") && VehicleLook.Describe(lf).Contains("2.6 x 5.4"));
        }

        private static void GpsAuthorityTest()
        {
            Settings s = Dd(); s.FollowAi = true; s.FollowGps = true;
            TelemetryFrame f = Veh("T", "TRACTORSM", 3, 900, true);
            f.SpeedKmh = 10; f.Vz = 2.8; f.Auto = 2; f.Steer = -0.4;        // GPS steering hard to one side
            FfbEngine e = new FfbEngine(); e.WheelPos = 0;                  // the wheel stays at 0: it cannot follow
            bool took = false, followed = false;
            for (double t = 0; t < 5; t += 0.01) { e.Update(f, 10, true, 0.01, s); took |= e.TakeOver; followed |= e.Following; }
            Ok("gps: a wheel that cannot follow never takes over by default (game keeps authority)", !took && followed);
            s.FollowTakeOver = true;
            FfbEngine e2 = new FfbEngine(); e2.WheelPos = 0; took = false;
            for (double t = 0; t < 5; t += 0.01) { e2.Update(f, 10, true, 0.01, s); took |= e2.TakeOver; }
            Ok("gps: with the advanced option, holding the wheel away from the target takes over", took);
            Ok("gps: take-over by the wheel is off for a new install", !new Settings().FollowTakeOver);
            s.FollowTakeOver = false; s.FollowGps = false;
            FfbEngine e3 = new FfbEngine(); e3.WheelPos = 0.3; ForceRequest r3 = null;
            for (double t = 0; t < 1; t += 0.01) r3 = e3.Update(f, 10, true, 0.01, s);
            Ok("gps: with 'follow' off the wheel is not driven and nothing takes over", !e3.Following && !e3.TakeOver && !r3.Follow);
            // 0.19.1 (issue #19): AI workers and GPS are separate options
            s.FollowAi = true; s.FollowGps = false;
            FfbEngine e4 = new FfbEngine(); e4.WheelPos = 0; bool f4 = false;
            for (double t = 0; t < 1; t += 0.01) { e4.Update(f, 10, true, 0.01, s); f4 |= e4.Following; }
            TelemetryFrame fa = Veh("T", "TRACTORSM", 3, 900, true); fa.SpeedKmh = 10; fa.Vz = 2.8; fa.Auto = 1; fa.Steer = -0.4;
            FfbEngine e5 = new FfbEngine(); e5.WheelPos = 0; bool f5 = false;
            for (double t = 0; t < 1; t += 0.01) { e5.Update(fa, 10, true, 0.01, s); f5 |= e5.Following; }
            Ok("follow: GPS off and AI on -> the wheel follows the AI worker but not the GPS", !f4 && f5);
            // 0.19.2 (#17): more damping while following on direct drive bases; gear/belt wheels unchanged
            FfbEngine e6 = new FfbEngine(); e6.WheelPos = 0; ForceRequest r6 = null;
            for (double t = 0; t < 1; t += 0.01) r6 = e6.Update(fa, 10, true, 0.01, s);
            Settings gs = Dd(); gs.FollowAi = true; gs.FollowGps = true; gs.GearDriven = true;
            FfbEngine e7 = new FfbEngine(); e7.WheelPos = 0; ForceRequest r7 = null;
            for (double t = 0; t < 1; t += 0.01) r7 = e7.Update(fa, 10, true, 0.01, gs);
            Ok("follow: direct drive gets more damping while following (no overshoot on low-damping bases)", e6.Following && r6.Follow && Math.Abs(r6.DamperK - 0.20) < 1e-9 && Math.Abs(r6.DamperNm - 0.35) < 1e-9);
            Ok("follow: gear/belt wheels keep the previous follow damping", e7.Following && Math.Abs(r7.DamperK - 0.12) < 1e-9);
            Settings old = Settings.FromLines(new[] { "FollowAuto=0" });
            Settings neu = Settings.FromLines(new[] { "FollowAuto=1", "FollowAi=0", "FollowGps=1" });
            Ok("follow: a pre-0.19.1 file sets both options; the new keys win", !old.FollowAi && !old.FollowGps && !neu.FollowAi && neu.FollowGps);
        }

        // 0.18.0: the 0.17.1 centering stays the default; the 0.18 centering is the beta option (Settings.NewCentering)
        private static void CenteringModeTest()
        {
            Settings c = DdMeasured(); c.NewCentering = false;
            ForceRequest r = Req(1.0, 0.8, 0.2, 0.1, 0, 0, 0, 0);
            FfbOutput oc = new DiConditionMapper().Map(r, 0.2, 0.016, c);
            Ok("centering mode: default is the 0.17.1 centering (offset follows the wheel, no helper)", oc.SpringOffset != 0 && oc.AuxNm == 0);
            Settings n = DdMeasured();
            FfbOutput on = new DiConditionMapper().Map(r, 0.2, 0.016, n);
            Ok("centering mode: beta option uses the fixed-centre spring", on.SpringOffset == 0);
            Ok("centering mode: a new install has the beta centering OFF and the Input Router ON", !new Settings().NewCentering && new Settings().ButtonRouter);
        }

        private static void ReturnGovernorTest()
        {
            double o10, o30, o50, p10, p30, p50;
            double t10 = ReturnTime(10, 0.55, out o10, out p10);
            double t30 = ReturnTime(30, 1.0, out o30, out p30);
            double t50 = ReturnTime(50, 1.03, out o50, out p50);
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "  return to centre (simulated, 90 deg): 10 km/h {0:0.00} s, 30 km/h {1:0.00} s, 50 km/h {2:0.00} s; overshoot {3:0.0}/{4:0.0}/{5:0.0} deg",
                t10, t30, t50, o10, o30, o50));
            Ok("centering 0.18: wheel reaches the centre at every speed (simulated)", t10 > 0 && t30 > 0 && t50 > 0);
            Ok("centering 0.18: slower with less centering force than with more (simulated)", t10 >= t30 && t30 >= t50 - 0.05);
            Ok("centering 0.18: overshoot below 3 degrees (simulated)", o10 < 3 && o30 < 3 && o50 < 3);
            double ov, pk, end;
            double tm = ReturnTime(20, 0.6, 2.75, 0.15, 0.13, out ov, out pk, out end);
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "  measured CSL DD base, 0.6 Nm from 90 deg: {0:0.00} s, overshoot {1:0.0} deg, ends at {2:0.0} deg", tm, ov, end));
            Ok("centering 0.18: on the measured CSL DD base the wheel ends within 3 degrees (helper on)", Math.Abs(end) <= 3.0);
            Ok("centering 0.18: on the measured CSL DD base overshoot stays below 3 degrees", ov < 3.0);
            double ovU, pkU, endU;
            ReturnTime(20, 0.6, 2.75, 0.15, 0.13, false, out ovU, out pkU, out endU);
            Ok("centering 0.18: base never measured -> no constant force; the wheel may stop a few degrees off (safe)", Math.Abs(endU) >= Math.Abs(end) - 0.1);

            Settings s = DdMeasured();
            ForceRequest r = Req(1.0, 0.9, 0, 0, 0, 0, 0, 0);
            r.SpeedKmh = 30;
            DiConditionMapper slow = new DiConditionMapper(), fast = new DiConditionMapper();
            FfbOutput a1 = null, b1 = null;
            for (int i = 0; i < 30; i++) a1 = slow.Map(r, 0.30 - i * 0.0005, 0.016, s);
            for (int i = 0; i < 30; i++) b1 = fast.Map(r, 0.30 - 29 * 0.0005 + (29 - i) * 0.01, 0.016, s);
            Ok("centering 0.18: the force does not depend on how fast the wheel moves", a1.SpringCoef == b1.SpringCoef && a1.SpringSat == b1.SpringSat && a1.ConstMag == b1.ConstMag && a1.DamperCoef == b1.DamperCoef);
            bool fixedCentre = true;
            for (double p = -0.9; p <= 0.9; p += 0.05) if (new DiConditionMapper().Map(r, p, 0.016, s).SpringOffset != 0) fixedCentre = false;
            Ok("centering 0.18: the spring centre never moves (offset always 0)", fixedCentre);
            // progressive: force at 10 deg well below the force at 60 deg (0.17.1: 84% of the maximum at 10 deg)
            Func<double, double> force = delegate(double deg)
            {
                FfbOutput o = new DiConditionMapper().Map(r, deg / 540.0, 0.016, s);
                double sp = Math.Min(o.SpringSat, o.SpringCoef / 10000.0 * deg / 540.0 * 10000.0) / 10000.0 * s.PeakNm;
                return sp + Math.Abs(o.AuxNm);
            };
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "  force (1 Nm request): 2 deg {0:0.00}, 5 deg {1:0.00}, 10 deg {2:0.00}, 30 deg {3:0.00}, 60 deg {4:0.00}, 90 deg {5:0.00} Nm",
                force(2), force(5), force(10), force(30), force(60), force(90)));
            Ok("centering 0.18: progressive - 10 deg is under 40% of the 60 deg force", force(10) < 0.4 * force(60));
            Ok("centering 0.18: grows all the way up to the saturation (no plateau before 30 deg)", force(30) > 1.5 * force(10) && force(60) > force(30));
            FfbOutput big = new DiConditionMapper().Map(r, 0.5, 0.016, s);
            Ok("centering 0.18: helper never above 0.22 Nm", Math.Abs(big.AuxNm) <= 0.2201);
            ForceRequest parked = Req(0, 0.9, 0, 0, 0, 0, 0, 0);
            FfbOutput pk0 = new DiConditionMapper().Map(parked, 0.2, 0.016, s);
            Ok("centering 0.18: no centering request (parked, hydrostatic) -> no helper force", pk0.AuxNm == 0 && pk0.ConstMag == 0);
            FfbOutput un = new DiConditionMapper().Map(r, 0.2, 0.016, Dd());
            Ok("centering 0.18: sign of the base unknown -> the helper is not used", un.AuxNm == 0 && un.ConstMag == 0);
            FfbOutput sg = new DiConditionMapper().Map(r, 0.2, 0.016, s);
            Ok("centering 0.18: helper pushes toward the centre (measured sign applied)", sg.AuxNm < 0 && s.ConstSignFor(s.BaseDevice) * sg.ConstMag < 0);
        }

        // ------------------------------------------------------------------ contrato dos adaptadores
        private static void ContractChecks(string name, IFfbAdapter a, SimulatedEffectDevice d, Settings s, bool threaded)
        {
            Random rnd = new Random(7);
            bool threw = false;
            int capMag = s.ToMag(s.ForceCapNm);
            for (int i = 0; i < 300; i++)
            {
                ForceRequest r = Req(rnd.NextDouble() * 5, rnd.NextDouble(), rnd.NextDouble() * 5, rnd.NextDouble(), rnd.NextDouble() * 2,
                    (rnd.NextDouble() - 0.5) * 8, rnd.NextDouble() * 3, rnd.NextDouble() * 3);
                r = new FfbMixer().Finish(r, s, 0.01);
                d.Position = (int)((rnd.NextDouble() - 0.5) * 20000);
                try { a.Apply(r, d.Position / 10000.0, 0.01, s); } catch { threw = true; }
                if (threaded) Thread.Sleep(1);
            }
            Ok(name + ": never throws (profile " + d.Profile + ")", !threw);
            Ok(name + ": force magnitudes within the cap (profile " + d.Profile + ")",
                Math.Abs(d.Constant) <= capMag && d.SpringSat <= capMag && d.DamperSat <= capMag && d.FrictionSat <= capMag && d.SineMag <= capMag && d.EngineMag <= capMag);
            a.Stop();
            Ok(name + ": Stop -> device stopped (profile " + d.Profile + ")", d.Stopped);
        }

        private static void ContractConditionAdapter()
        {
            foreach (SimProfile p in Enum.GetValues(typeof(SimProfile)))
            {
                SimulatedEffectDevice d = new SimulatedEffectDevice(p);
                ContractChecks("condition adapter", new DiConditionAdapter(d), d, Dd(), false);
            }
            SimulatedEffectDevice nd = new SimulatedEffectDevice(SimProfile.NoConditions);
            Ok("caps: NoConditions -> conditions not usable", !nd.Caps.ConditionsUsable);
            Ok("caps: AcceptsNotPlays -> created but not playing", new SimulatedEffectDevice(SimProfile.AcceptsNotPlays).Caps.Get("Spring") == EffectStatus.Created);
            Ok("caps: Standard -> conditions usable", new SimulatedEffectDevice(SimProfile.Standard).Caps.ConditionsUsable);
            // dispositivo desligado: nao recebe nada
            SimulatedEffectDevice dr = new SimulatedEffectDevice(SimProfile.DropsAfterN); dr.DropAfter = 3;
            DiConditionAdapter ad = new DiConditionAdapter(dr);
            for (int i = 0; i < 10; i++) ad.Apply(Req(1, 0.5, 0, 0, 0, 0, 0, 0), 0, 0.01, Dd());
            int c = dr.Commands;
            ad.Apply(Req(1, 0.5, 0, 0, 0, 0, 0, 0), 0, 0.01, Dd());
            Ok("disconnected device receives no commands", dr.Commands == c && !dr.IsOpen);
        }

        private static void ContractTorqueAdapter()
        {
            foreach (SimProfile p in new SimProfile[] { SimProfile.Standard, SimProfile.NoConditions, SimProfile.Failing })
            {
                SimulatedEffectDevice d = new SimulatedEffectDevice(p);
                DiTorqueAdapter a = new DiTorqueAdapter(d);
                ContractChecks("torque adapter", a, d, Dd(), true);
                a.Dispose();
            }
            // pedido desatualizado (janela parada) -> binario a zero
            SimulatedEffectDevice ds = new SimulatedEffectDevice(SimProfile.Standard);
            ds.Position = 3000;
            DiTorqueAdapter ta = new DiTorqueAdapter(ds);
            ta.Apply(new FfbMixer().Finish(Req(2, 0.6, 0, 0, 0, 0, 0, 0), Dd(), 1.0), 0.3, 0.01, Dd());
            Thread.Sleep(60);
            bool pushing = ds.Constant != 0;
            Thread.Sleep(300);
            Ok("torque adapter: pushes while the request is fresh", pushing);
            Ok("torque adapter: zero torque when the request is older than 150 ms", ds.Constant == 0);
            ta.Stop();
            Thread.Sleep(30);
            ds.Constant = 0; ds.Stopped = true;
            Thread.Sleep(50);
            Ok("torque adapter: paused after Stop (no new commands)", ds.Constant == 0);
            ta.Dispose();
        }

        private static void TorqueModelLimits()
        {
            TorqueModel m = new TorqueModel();
            ForceRequest r = Req(3, 0.6, 1, 0.3, 0.2, 2, 1, 1);
            double t = m.Torque(r, 0.9, -5, 8, 3, false, true, 0.123);
            Ok("torque model: within cap", Math.Abs(t) <= 3 + 1e-9);
            double c = m.Torque(Req(2, 0.6, 0, 0, 0, 0, 0, 0), 0.3, 0, 8, 3, false, false, 0);
            Ok("torque model: centering pulls towards the centre", c < 0);
            double c2 = m.Torque(Req(2, 0.6, 0, 0, 0, 0, 0, 0), -0.3, 0, 8, 3, false, false, 0);
            Ok("torque model: symmetric", Math.Abs(c + c2) < 1e-9);
            double runaway = m.Torque(Req(0, 0, 0, 0, 0, 2, 0, 0), 0, 8, 8, 3, false, false, 0);
            Ok("torque model: power limit stops pushing a fast-spinning wheel", Math.Abs(runaway) < 1e-9);
        }

        private static void TorqueStabilityVirtualWheel()
        {
            Settings s = Dd();
            TorqueModel m = new TorqueModel();
            VirtualWheel w = new VirtualWheel();
            w.Pos = 0.4;
            ForceRequest r = Req(2, 0.6, 1, 0.1, 0.05, 0, 0, 0);
            double dt = 0.002, prevPos = w.Pos, vel = 0, delayed = 0;
            double maxFirst = 0, maxLast = 0;
            for (int i = 0; i < 1500; i++)   // 3 s a 500 Hz, com 1 amostra de atraso
            {
                double vNow = (w.Pos - prevPos) / dt; prevPos = w.Pos;
                vel += (vNow - vel) * Math.Min(1, dt / 0.004);
                double tq = m.Torque(r, w.Pos, vel, s.BaseNm, s.ForceCapNm, false, false, i * dt);
                w.Step(delayed, dt);
                delayed = tq;
                if (i > 250 && i < 750) maxFirst = Math.Max(maxFirst, Math.Abs(w.Pos));
                if (i >= 1000) maxLast = Math.Max(maxLast, Math.Abs(w.Pos));
            }
            Ok("virtual wheel: returns near the centre within 3 s (simulated, not a hardware test)", Math.Abs(w.Pos) < 0.05);
            Ok("virtual wheel: oscillation decays (simulated)", maxLast <= maxFirst + 1e-6);
        }

        // ------------------------------------------------------------------ seguranca
        private static void WatchdogTrips()
        {
            long now = 0;
            int stops = 0;
            Watchdog w = new Watchdog(delegate { stops++; }, delegate { return now; });
            w.Beat(true);
            now = 100; Ok("watchdog: no trip at 100 ms", !w.Check());
            now = 200; Ok("watchdog: trips after 150 ms", w.Check() && stops == 1);
            now = 400; Ok("watchdog: trips once until the next beat", !w.Check() && stops == 1);
            w.Beat(false);
            now = 2000; Ok("watchdog: not armed with FFB off", !w.Check());
        }

        // 0.19.2 audit fixes
        private static void Audit0192Test()
        {
            // HidHide list
            string dl = "ok (--dev-hide \"HID\\VID_0EB7&PID_0020&MI_00\\8&1&0&0000\")";
            Ok("hidhide: the wheel is found in the hidden devices list", HidHideControl.ListHas(dl, 0x0EB7, 0x0020) && HidHideControl.ListHas(dl.ToLowerInvariant(), 0x0EB7, 0x0020));
            Ok("hidhide: a wheel that is not in the list is not reported as hidden", !HidHideControl.ListHas(dl, 0x044F, 0xB696) && !HidHideControl.ListHas("ok", 0x0EB7, 0x0020) && !HidHideControl.ListHas(null, 0x0EB7, 0x0020));
            string wide = ""; foreach (char ch in dl) wide += ch + "\0";
            Ok("hidhide: UTF-16 output is understood", HidHideControl.ListHas(wide, 0x0EB7, 0x0020));

            // settings file
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RealFFB_test_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string f = System.IO.Path.Combine(dir, "RealFFB.ini"), note;
                Settings a = Settings.LoadFrom(f, out note);
                Ok("settings: first run uses defaults, no warning", note == "" && a.MaxNm == new Settings().MaxNm);
                a.MaxNm = 2.5; a.SaveTo(f); a.MaxNm = 2.0; a.SaveTo(f);
                Ok("settings: save and load, previous file kept, no temporary file left", Settings.LoadFrom(f, out note).MaxNm == 2.0 && note == ""
                    && System.IO.File.ReadAllText(f + ".bak").Contains("MaxNm=2.5") && !System.IO.File.Exists(f + ".tmp"));
                System.IO.File.WriteAllBytes(f, new byte[400]);        // zeroed by a power cut
                Settings z = Settings.LoadFrom(f, out note);
                Ok("settings: a zeroed file falls back to the previous copy", z.MaxNm == 2.5 && note.Length > 0);
                z.SaveTo(f);
                Ok("settings: the unreadable file is kept aside", new System.IO.FileInfo(f + ".unread").Length == 400 && Settings.LoadFrom(f, out note).MaxNm == 2.5 && note == "");
                string g = System.IO.Path.Combine(dir, "locked.ini"), text = "MaxNm=1.5\r\n";
                System.IO.File.WriteAllText(g, text);
                Settings l; bool refused = false;
                using (System.IO.FileStream hold = new System.IO.FileStream(g, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
                {
                    l = Settings.LoadFrom(g, out note);
                    try { l.SaveTo(g); } catch (System.IO.IOException) { refused = true; }
                }
                Ok("settings: a locked file is never replaced by defaults", refused && note.Length > 0 && System.IO.File.ReadAllText(g) == text);
                l.SaveTo(g);
                Ok("settings: once unlocked, the original is kept aside before saving", System.IO.File.ReadAllText(g + ".unread") == text);
            }
            finally { try { System.IO.Directory.Delete(dir, true); } catch { } }

            // invalid numbers
            Settings s = Dd();
            Ok("force: an invalid number is no force", s.ToMag(double.NaN) == 0 && s.ToSignedMag(double.NaN) == 0 && s.ToMag(double.PositiveInfinity) == 0 && s.ToMag(1.0) > 0);
            ForceRequest r = Req(1.0, 0.8, 0.2, 0.1, 0, 0, 0, 0); r.Follow = true; r.SpringOffset = double.NaN; r.BumpNm = double.NaN;
            FfbOutput o = new DiConditionMapper().Map(r, 0, 0.016, s);
            Ok("force: an invalid target or bump does not reach the wheel", o.SpringOffset == 0 && o.ConstMag == 0);
            Settings bad = Settings.FromLines(new string[] { "MaxNm=NaN", "BaseNm=Infinity" });
            Ok("settings: NaN and Infinity in the file are ignored", bad.MaxNm == new Settings().MaxNm && bad.BaseNm == new Settings().BaseNm);

            // watchdog: Dispose waits for a stop in progress and nothing fires afterwards
            bool inside = false, done = false; int fired = 0;
            Watchdog w = new Watchdog(delegate { inside = true; System.Threading.Thread.Sleep(200); done = true; fired++; });
            w.TimeoutMs = 20; w.Beat(true); w.Start();
            for (int i = 0; i < 200 && !inside; i++) System.Threading.Thread.Sleep(5);
            w.Dispose();
            bool waited = inside && done; int n = fired;
            w.Beat(true); System.Threading.Thread.Sleep(120);
            Ok("watchdog: closing waits for a stop in progress and none comes later", waited && n == 1 && fired == 1);
        }

        private static void OscillationGuardTest()
        {
            OscillationGuard g = new OscillationGuard();
            double dt = 0.01;
            bool tripped = false;
            for (int i = 0; i < 150; i++)
            {
                ForceRequest r = Req(2, 0.6, 0.2, 0.1, 0, 0, 0, 0);
                g.Apply(r, 0.1 * Math.Sin(2 * Math.PI * 4 * i * dt), dt);
                if (g.Active) tripped = true;
            }
            Ok("oscillation guard: trips on a 4 Hz oscillation around the centre", tripped);
            OscillationGuard g2 = new OscillationGuard();
            bool t2 = false;
            for (int i = 0; i < 150; i++)
            {
                double pos = i < 40 ? 0.4 - i * 0.012 : (i < 50 ? -0.08 + (i - 40) * 0.008 : 0);   // largar o volante: um so passar do centro
                ForceRequest r = Req(2, 0.6, 0.2, 0.1, 0, 0, 0, 0);
                g2.Apply(r, pos, dt);
                if (g2.Active) t2 = true;
            }
            Ok("oscillation guard: a single overshoot does not trip it", !t2);
        }

        // ------------------------------------------------------------------ catalogo e classificacao
        private static void CatalogTests()
        {
            DeviceCatalog.Reload();
            CatalogEntry csl = DeviceCatalog.Find(0x0EB7, 0x0020);
            Ok("catalog: embedded devices.ini loaded", DeviceCatalog.LoadNote.StartsWith("embedded"));
            Ok("catalog: CSL DD confirmed, 8 Nm", csl.Validation == ValidationLevel.Confirmed && Math.Abs(csl.PeakNm - 8) < 1e-9);
            int confirmed = 0;
            foreach (KeyValuePair<string, Dictionary<string, string>> kv in DeviceCatalog.All())
            {
                string v;
                if (kv.Value.TryGetValue("Validation", out v) && v.Equals("Confirmed", StringComparison.OrdinalIgnoreCase)) confirmed++;
            }
            Ok("catalog: only hardware-tested devices are 'Confirmed' (exactly 1: the author's CSL DD)", confirmed == 1);
            CatalogEntry g29 = DeviceCatalog.Find(0x046D, 0xC24F);
            Ok("catalog: G29 quirks merged with Logitech defaults", g29.Quirks.SpringFloor1 && g29.Quirks.SpringBoost == 1800 && g29.Drive == WheelDrive.Gear);
            CatalogEntry lgUnknown = DeviceCatalog.Find(0x046D, 0x1234);
            Ok("catalog: unknown Logitech gets vendor quirks but is not 'known'", !lgUnknown.Known && lgUnknown.Quirks.StopAllOnOpen);
            CatalogEntry moza = DeviceCatalog.Find(0x1111, 0x2222, "MOZA Farming Control System");
            Ok("catalog: MOZA brand alone -> Documented, no torque and no ceiling", moza.Validation == ValidationLevel.Documented && moza.PeakNm == 0 && moza.CeilingNm == 0);
            CatalogEntry none = DeviceCatalog.Find(0x9999, 0x9999, "Some Wheel");
            Ok("catalog: unknown device -> Unknown level, assumed torque", none.Validation == ValidationLevel.Unknown && !none.Known);
            WheelInfo wi = WheelCatalog.Find(0x9999, 0x9999);
            Ok("catalog facade: unknown -> 0 Nm (app assumes 20 Nm)", wi.PeakNm == 0 && WheelCatalog.UnknownNm == 20.0);
            DeviceQuirks q = DeviceQuirks.Parse("SpringFloor1, SpringBoost=99999, Nonsense");
            Ok("quirks: parse and clamp", q.SpringFloor1 && q.SpringBoost == 10000);
        }

        private static void ClassificationTests()
        {
            Ok("classify: FFB driving device -> wheel base", DirectInputProvider.Classify(0x16, 1, true, "FANATEC Wheel") == DeviceKind.Wheelbase);
            Ok("classify: FFB device reported as joystick -> wheel base", DirectInputProvider.Classify(0x14, 0, true, "R9 Base") == DeviceKind.Wheelbase);
            Ok("classify: combined pedals -> pedals", DirectInputProvider.Classify(0x16, 2, false, "Pedals") == DeviceKind.Pedals);
            Ok("classify: shifter by name", DirectInputProvider.Classify(0x14, 0, false, "TH8A Shifter") == DeviceKind.Shifter);
            Ok("classify: handbrake by name", DirectInputProvider.Classify(0x14, 0, false, "USB Handbrake") == DeviceKind.Handbrake);
            Ok("classify: gamepad", DirectInputProvider.Classify(0x15, 0, false, "Controller") == DeviceKind.Gamepad);
            Ok("classify: non-FFB 'wheel' is never a wheel base", DirectInputProvider.Classify(0x16, 1, false, "Wheel rim buttons") != DeviceKind.Wheelbase);
        }


        // ------------------------------------------------------------------ 0.15: catalogo MOZA
        private static void MozaCatalog()
        {
            CatalogEntry r5 = DeviceCatalog.Find(0x346E, 0x0004, "MOZA R5 Base");
            Ok("moza: R5 by USB ID (tester's report) = 5.5 Nm", r5.Known && r5.PeakNm == 5.5 && r5.IdentifiedBy == "usb" && r5.CeilingNm == 5.5);
            Ok("moza: R5 is Documented, not Confirmed", r5.Validation == ValidationLevel.Documented);
            string[] names = { "MOZA R3 Base", "MOZA R5 Base", "MOZA R9 Base", "MOZA R12 Base", "MOZA R16 Base", "MOZA R21 Base" };
            double[] nm = { 3.9, 5.5, 9, 12, 16, 21 };
            for (int i = 0; i < names.Length; i++)
            {
                CatalogEntry e = DeviceCatalog.Find(0x346E, 0x7FFF, names[i]);
                Ok("moza: " + names[i] + " = " + nm[i] + " Nm (by device name)", e.Known && e.PeakNm == nm[i] && e.IdentifiedBy == "name" && e.CeilingNm == nm[i]);
            }
            Ok("moza: R21 marked as sustained rating", DeviceCatalog.Find(0x346E, 0x7FFF, "MOZA R21 Ultra Base").Sustained);
            Ok("moza: R5 Pro by device name = 6 Nm, never taken for an R5", DeviceCatalog.Find(0x346E, 0x7FFE, "MOZA R5 Pro Base").CeilingNm == 6 && DeviceCatalog.Find(0x346E, 0x7FFE, "MOZA R5 Base").CeilingNm == 5.5);
            CatalogEntry b696 = DeviceCatalog.Find(0x044F, 0xB696, "Thrustmaster Advance Racer");
            Ok("thrustmaster: 044F:B696 (T248 / T128) is identified but gets NO torque (shared ID, not published)", b696.Known && b696.CeilingNm == 0 && !WheelCatalog.Find(0x044F, 0xB696).Known);
            Ok("thrustmaster: T300 RS identified, no torque assumed", DeviceCatalog.Find(0x044F, 0xB66E).Known && DeviceCatalog.Find(0x044F, 0xB66E).CeilingNm == 0);
            Ok("moza: R12 is not matched by the R1x of another name", DeviceCatalog.Find(0x346E, 0x7FFD, "MOZA R12 Base").PeakNm == 12);
            Ok("moza: stalk is not a wheel base model", DeviceCatalog.Find(0x346E, 0x0024, "MOZA Multi-function Stalk").CeilingNm == 0);
            Ok("moza: a model token without the brand is not identified", DeviceCatalog.Find(0x1234, 0x5678, "R9 Base").CeilingNm == 0);
            Ok("moza: USB ID wins over the name (except the R5 Pro, which shares the R5's ID)", DeviceCatalog.Find(0x346E, 0x0004, "MOZA R9 Base").PeakNm == 5.5);
            Ok("catalog: model list for the chooser includes the MOZA R5", DeviceCatalog.ModelsWithTorque().Exists(delegate(CatalogEntry e) { return e.Model == "MOZA R5" && e.PeakNm == 5.5; }));
        }

        // ------------------------------------------------------------------ 0.15: teto do binario
        private static void TorqueCeiling()
        {
            string why;
            Ok("ceiling: R5 rejects 21 Nm -> 5.5 with an explanation", TorqueLimits.Validate(21, 5.5, "MOZA R5", out why) == 5.5 && why.Length > 0);
            Ok("ceiling: R9 rejects 9.1 Nm", TorqueLimits.Validate(9.1, 9, "MOZA R9", out why) == 9 && why.Length > 0);
            Ok("ceiling: R9 accepts 9 Nm without a message", TorqueLimits.Validate(9, 9, "MOZA R9", out why) == 9 && why.Length == 0);
            Ok("ceiling: lower value accepted (limited base) but warned", TorqueLimits.Validate(5, 8, "CSL DD", out why) == 5 && why.Length == 0
                && TorqueLimits.BelowSpecWarning(5, 8, "CSL DD").Length > 0);
            Ok("ceiling: NaN rejected", TorqueLimits.Validate(double.NaN, 5.5, "MOZA R5", out why) == 5.5 && why.Length > 0);
            Ok("ceiling: below minimum rejected", TorqueLimits.Validate(0.2, 5.5, "MOZA R5", out why) == TorqueLimits.MinNm && why.Length > 0);
            Ok("ceiling: unknown base -> generic 40 Nm ceiling", TorqueLimits.Validate(55, 0, "", out why) == TorqueLimits.GenericCeilingNm && why.Length > 0);
            Ok("ceiling: unknown base assumes 20 Nm (forces start LOW)", WheelCatalog.UnknownNm == 20.0);

            // configuracao importada com 21 Nm num R5: o pico usado nos calculos nunca passa 5,5
            Settings s = Settings.FromLines(new string[] { "SettingsVersion=" + Settings.Version, "BaseNm=21", "MaxNm=21", "ForceScale=4" });
            s.HwPeakNm = 5.5; s.HwModel = "MOZA R5";
            Ok("ceiling: imported 21 Nm on an R5 -> effective peak 5.5", s.PeakNm == 5.5);
            Ok("ceiling: force cap never above the hardware", s.ForceCapNm <= 5.5);
            Ok("ceiling: config file cannot hold more than the generic ceiling", Settings.FromLines(new string[] { "BaseNm=999" }).BaseNm == TorqueLimits.GenericCeilingNm);
            Ok("ceiling: corrupted value -> default kept", Settings.FromLines(new string[] { "BaseNm=abc" }).BaseNm == new Settings().BaseNm);

            // a forca enviada nunca passa o teto, seja qual for o ganho/multiplicador
            FfbMixer mx = new FfbMixer();
            ForceRequest big = Req(50, 1, 50, 1, 50, 50, 50, 50);
            ForceRequest r = mx.Finish(big, s, 0.5);
            double cap = s.ForceCapNm;
            Ok("ceiling: multiplier x4 cannot pass the cap (each effect)", r.SpringNm <= cap + 1e-9 && r.DamperNm <= cap + 1e-9 && r.FrictionNm <= cap + 1e-9 && Math.Abs(r.BumpNm) <= cap + 1e-9 && r.TextureNm <= cap + 1e-9 && r.EngineNm <= cap + 1e-9);
            int mag = s.ToMag(1000);
            Ok("ceiling: final magnitude never above the cap in Nm", mag <= (int)Math.Round(cap / s.EffectivePeakNm * 10000) && mag <= 10000);
            Ok("ceiling: output torque on the real R5 <= its 5.5 Nm", mag / 10000.0 * 5.5 <= 5.5 + 1e-9);

            // calibracao manual valida mantem-se ao gravar e ler
            Settings u = new Settings(); u.BaseNm = 4.5; u.TorqueSource = "user"; u.VendorFfPercent = 80;
            u.UserModel = "MOZA R5"; u.UserModelDevice = "346E:9999"; u.UserModelPeakNm = 5.5;
            Settings back = Settings.FromLines(u.ToText().Split(new[] { "\r\n", "\n" }, StringSplitOptions.None));
            Ok("persistence: manual peak, source, FF % and chosen model survive save/load",
                back.BaseNm == 4.5 && back.TorqueSource == "user" && back.VendorFfPercent == 80 && back.UserModel == "MOZA R5" && back.UserModelPeakNm == 5.5 && back.UserModelDevice == "346E:9999");
            Settings cfgOld = Settings.FromLines(new string[] { "SettingsVersion=" + Settings.Version, "BaseNm=8", "MaxNm=3" });
            Ok("compat: an existing valid 8 Nm CSL DD config is kept", cfgOld.BaseNm == 8 && cfgOld.MaxNm == 3);
        }

        // ------------------------------------------------------------------ 0.15: soma das forcas
        private static void MixerSumCeiling()
        {
            Settings s = Dd();
            FfbMixer mx = new FfbMixer();
            ForceRequest r = mx.Finish(Req(2.9, 0.5, 0, 0, 0.1, 1.0, 0.8, 0.9), s, 0.5);
            double sum = r.SpringNm + r.FrictionNm + Math.Abs(r.BumpNm) + r.TextureNm + r.EngineNm;
            Ok("mixer: sum of spring+friction+bump+texture+engine <= Maximum force", sum <= s.ForceCapNm + 1e-9);
            Ok("mixer: centering+friction at most 85% of the cap (fixed reserve)", r.SpringNm + r.FrictionNm <= 0.85 * s.ForceCapNm + 1e-9);
            Ok("mixer: vibrations keep at least 15% of the cap", Math.Abs(r.BumpNm) + r.TextureNm + r.EngineNm >= 0.15 * s.ForceCapNm - 1e-9);
            // 0.15.1 (relato G27): a centragem tem de ser a mesma com e sem vibracoes
            FfbMixer m1 = new FfbMixer(), m2 = new FfbMixer();
            double sp1 = 0, sp2 = 0;
            for (int i = 0; i < 100; i++)
            {
                sp1 = m1.Finish(Req(1.8, 0.5, 0, 0, 0.1, 0, 0, 0), s, 0.01).SpringNm;
                sp2 = m2.Finish(Req(1.8, 0.5, 0, 0, 0.1, (i % 7 == 0) ? 1.5 : 0, 0.8, 0.9), s, 0.01).SpringNm;
                if (Math.Abs(sp1 - sp2) > 1e-9) break;
            }
            Ok("mixer: centering identical with and without engine/texture/bumps", Math.Abs(sp1 - sp2) < 1e-9);
            Settings gs = Gear();
            ForceRequest gr = new FfbMixer().Finish(Req(1.5, 0.5, 0, 0, 0.2, 1.0, 0.5, 0.6), gs, 0.5);
            double gsum = gr.SpringNm + gr.FrictionNm + Math.Abs(gr.BumpNm) + gr.TextureNm + gr.EngineNm;
            Ok("mixer (gear): sum <= Maximum force", gsum <= gs.ForceCapNm + 1e-9);
            // reforco da mola (quirk SpringBoost) nunca passa o teto e nao salta com molas pequenas
            Ok("spring boost: small spring at most doubled", FfbDevice.BoostedSpringSat(300, 1800, 10000) == 600);
            Ok("spring boost: never above the app cap", FfbDevice.BoostedSpringSat(5000, 1800, 6000) == 6000);
            Ok("spring boost: normal case adds the boost", FfbDevice.BoostedSpringSat(3000, 1800, 10000) == 4800);
            Ok("spring boost: zero stays zero", FfbDevice.BoostedSpringSat(0, 1800, 10000) == 0);
            ForceRequest q = mx.Finish(Req(0.5, 0.5, 0, 0, 0, 0, 0, 0.3), s, 0.5);
            Ok("mixer: small forces are not touched", Math.Abs(q.EngineNm - 0.3) < 1e-9);
            ForceRequest z = Req(2, 0.5, 1, 0.5, 1, 1, 1, 1); z.Gain = 0;
            ForceRequest zr = new FfbMixer().Finish(z, s, 0.5);
            Ok("mixer: gain 0 -> no force at all", zr.SpringNm == 0 && zr.EngineNm == 0 && zr.TextureNm == 0 && zr.BumpNm == 0 && zr.SpringK == 0);
        }

        // ------------------------------------------------------------------ 0.15: arranque do motor (simulado)
        private static TelemetryFrame Veh(string name, string cat, int mst, double rpm, bool on)
        {
            TelemetryFrame f = new TelemetryFrame();
            f.Active = true; f.Vehicle = name; f.Category = cat; f.MotorState = mst; f.Rpm = rpm; f.EngineOn = on; f.HasEngine = true;
            f.SpeedKmh = 0; f.Vx = 0; f.Vz = 0; f.Vy = 0; f.MassT = 6; f.Surface = "road"; f.Wheels = 4; f.Contacts = 4; f.EngineLoad = 0.2;
            return f;
        }

        // corre o motor de FFB durante 'secs' e devolve a forca maxima do motor e a ultima frequencia
        private static double RunEngine(FfbEngine e, TelemetryFrame f, Settings s, double secs, out double lastHz)
        {
            double mx = 0; lastHz = 0;
            for (double t = 0; t < secs; t += 0.01)
            {
                ForceRequest r = e.Update(f, 10, true, 0.01, s);
                if (r.EngineNm > mx) mx = r.EngineNm;
                lastHz = r.EngineHz;
            }
            return mx;
        }

        private static void GearEngineQuiet()
        {
            // 0.15.1 (relato G27 "extremamente barulhento" parado): motor no ralenti num volante de engrenagens
            Settings s = Gear(); s.BaseNm = 2.5; s.MaxNm = 2.5; s.Engine = 0.5; s.EngineStart = 0.5;
            FfbEngine e = new FfbEngine(); double hz;
            RunEngine(e, Veh("T", "TRACTORSM", 0, double.NaN, false), s, 0.5, out hz);
            double crank = RunEngine(e, Veh("T", "TRACTORSM", 2, double.NaN, false), s, 3.0, out hz);
            RunEngine(e, Veh("T", "TRACTORSM", 3, 750, true), s, 4.0, out hz);
            double idle = RunEngine(e, Veh("T", "TRACTORSM", 3, 750, true), s, 2.0, out hz);
            Ok("gear engine: idle <= 12% of the peak", idle <= 0.12 * s.PeakNm);
            Ok("gear engine: idle still felt", idle > 0.03);
            Ok("gear engine: cranking <= 12% of the peak", crank <= 0.12 * s.PeakNm);
        }

        private static void EngineStartSequence()
        {
            Settings s = Dd();
            double hz;
            // trator: a arrancar (estado 2) -> pegou (3, sem rpm ainda) -> ralenti
            FfbEngine e = new FfbEngine();
            RunEngine(e, Veh("T", "TRACTORSM", 0, double.NaN, false), s, 0.5, out hz);
            double crank = RunEngine(e, Veh("T", "TRACTORSM", 2, double.NaN, false), s, 3.0, out hz);
            Ok("engine: tractor cranking is felt (starter motor)", crank > 0.15 && crank < 0.5);
            Ok("engine: cranking at a low frequency (9-13 Hz)", hz >= 9 && hz <= 13);
            ForceRequest c1 = e.Update(Veh("T", "TRACTORSM", 3, 750, true), 10, true, 0.01, s);
            Ok("engine: catch = low-frequency rock (engine on its mounts)", c1.EngineHz <= 11 && c1.EngineNm > 0);
            double idle = RunEngine(e, Veh("T", "TRACTORSM", 3, 750, true), s, 2.0, out hz);
            ForceRequest i1 = e.Update(Veh("T", "TRACTORSM", 3, 750, true), 10, true, 0.01, s);
            Ok("engine: settles into idle at the firing frequency (rpm/20)", i1.EngineHz >= 35 && i1.EngineHz <= 40);
            Ok("engine: idle smaller than the catch", i1.EngineNm < c1.EngineNm + 1e-9);
            ForceRequest i2 = e.Update(Veh("T", "TRACTORSM", 3, 1800, true), 10, true, 0.01, s);
            RunEngine(e, Veh("T", "TRACTORSM", 3, 1800, true), s, 1.0, out hz);
            Ok("engine: higher rpm -> higher frequency", hz > 80);

            // camiao: mesma sequencia, muito mais suave (cabine suspensa)
            FfbEngine et = new FfbEngine();
            RunEngine(et, Veh("K", "TRUCKS", 0, double.NaN, false), s, 0.5, out hz);
            double crankT = RunEngine(et, Veh("K", "TRUCKS", 2, double.NaN, false), s, 3.0, out hz);
            ForceRequest k1 = et.Update(Veh("K", "TRUCKS", 3, 650, true), 10, true, 0.01, s);
            Ok("engine: truck cranking < half of the tractor's", crankT < 0.5 * crank + 1e-9);
            Ok("engine: truck catch < half of the tractor's", k1.EngineNm < 0.5 * c1.EngineNm + 1e-9);
            Ok("engine: profiles differ by vehicle type", EngineProfile.For("TRUCKS").Mount < EngineProfile.For("TRACTORSM").Mount && EngineProfile.For("CARS").Mount < EngineProfile.For("TRUCKS").Mount);

            // nunca fica preso no arranque
            FfbEngine es = new FfbEngine();
            double stuck = 0;
            RunEngine(es, Veh("S", "TRACTORSM", 2, double.NaN, false), s, FfbEngine.MaxCrankSeconds + 1, out hz);
            stuck = RunEngine(es, Veh("S", "TRACTORSM", 2, double.NaN, false), s, 1.0, out hz);
            Ok("engine: starter vibration stops after " + FfbEngine.MaxCrankSeconds + " s even if the game stays in 'starting'", stuck == 0);

            // arrancar outra vez nao duplica: segundo arranque = mesma amplitude
            FfbEngine er = new FfbEngine();
            RunEngine(er, Veh("R", "TRACTORSM", 0, double.NaN, false), s, 0.3, out hz);
            double a1 = RunEngine(er, Veh("R", "TRACTORSM", 2, double.NaN, false), s, 2.0, out hz);
            RunEngine(er, Veh("R", "TRACTORSM", 3, 750, true), s, 1.0, out hz);
            RunEngine(er, Veh("R", "TRACTORSM", 0, double.NaN, false), s, 1.0, out hz);
            double a2 = RunEngine(er, Veh("R", "TRACTORSM", 2, double.NaN, false), s, 2.0, out hz);
            Ok("engine: repeated start has the same strength (no stacking)", Math.Abs(a1 - a2) < 0.02);

            // entrar num veiculo com o motor ja ligado: sem "pegou" falso vindo do veiculo anterior
            FfbEngine ev = new FfbEngine();
            RunEngine(ev, Veh("A", "TRACTORSM", 2, double.NaN, false), s, 1.0, out hz);
            ForceRequest sw = ev.Update(Veh("B", "TRUCKS", 3, 650, true), 10, true, 0.01, s);
            Ok("engine: switching vehicle mid-start gives no catch jolt", sw.EngineHz > 20);

            // desligar a vibracao do motor nao desliga o resto
            Settings off = Dd(); off.Engine = 0; off.EngineStart = 0;
            FfbEngine eo = new FfbEngine();
            RunEngine(eo, Veh("O", "TRACTORSM", 0, double.NaN, false), off, 0.3, out hz);
            double o1 = RunEngine(eo, Veh("O", "TRACTORSM", 2, double.NaN, false), off, 2, out hz);
            double o2 = RunEngine(eo, Veh("O", "TRACTORSM", 3, 900, true), off, 2, out hz);
            TelemetryFrame mv = Veh("O", "TRACTORSM", 3, 900, true); mv.SpeedKmh = 25; mv.Vz = 7;
            ForceRequest om = null;
            for (int i = 0; i < 200; i++) om = eo.Update(mv, 10, true, 0.01, off);
            Ok("engine: Engine start 0 and Engine vibration 0 -> no engine force", o1 == 0 && o2 == 0 && om.EngineNm == 0);
            Ok("engine: ...but centering still works", om.SpringNm > 0);
            Settings onlyStart = Dd(); onlyStart.Engine = 0;
            FfbEngine e2 = new FfbEngine();
            RunEngine(e2, Veh("P", "TRACTORSM", 0, double.NaN, false), onlyStart, 0.3, out hz);
            Ok("engine: start feel independent of the engine vibration slider", RunEngine(e2, Veh("P", "TRACTORSM", 2, double.NaN, false), onlyStart, 2, out hz) > 0);
        }

        // ------------------------------------------------------------------ 0.15: FFB ligado/desligado (simulado)
        private static void FfbStateTransitions()
        {
            Settings s = Dd();
            FfbEngine e = new FfbEngine();
            TelemetryFrame f = Veh("T", "TRACTORSM", 3, 800, true); f.SpeedKmh = 20; f.Vz = 5.5;
            ForceRequest r = null;
            for (int i = 0; i < 60; i++) r = e.Update(f, 10, true, 0.01, s);
            Ok("state: gain reaches 100% within 0.6 s", r.Gain > 0.99 && r.State == "ACTIVE");
            for (int i = 0; i < 40; i++) r = e.Update(f, 500, true, 0.01, s);
            Ok("state: stale telemetry -> gain 0 and explained", r.Gain == 0 && r.State.Contains("waiting"));
            for (int i = 0; i < 60; i++) r = e.Update(f, 10, true, 0.01, s);
            Ok("state: recovers by itself when telemetry returns", r.Gain > 0.99);
            TelemetryFrame outv = Veh("T", "TRACTORSM", 3, 800, true); outv.Active = false;
            for (int i = 0; i < 40; i++) r = e.Update(outv, 10, true, 0.01, s);
            Ok("state: leaving the vehicle -> gain 0, no residual forces", r.Gain == 0 && r.EngineNm == 0 && r.SpringNm == 0);
            for (int i = 0; i < 60; i++) r = e.Update(f, 10, true, 0.01, s);
            Ok("state: re-entering -> active again", r.Gain > 0.99);
            for (int i = 0; i < 40; i++) r = e.Update(f, 10, false, 0.01, s);
            Ok("state: FFB switched off -> gain 0 and explained", r.Gain == 0 && r.State == "FFB off");
            e.Halt();
            r = e.Update(f, 10, false, 0.01, s);
            Ok("state: emergency stop -> zero immediately", r.Gain == 0);
        }

        // ------------------------------------------------------------------ 0.15: servidor dedicado
        private static void DedicatedServer()
        {
            string line = "RFFB|1|seq=1|t=1000|act=1|veh=Truck|cat=TRUCKS|ses=client|spd=20|mass=8|w=0,na,0,0;0,na,0,0;0,na,0,0;0,na,0,0";
            TelemetryFrame c = TelemetryServer.ParseLine(line);
            Ok("mp: session parsed", c != null && c.MpClient);
            Ok("mp: no wheel contact on a client is 'unknown', not 'air'", c.Surface == "unknown" && c.ContactUnknown && c.Contacts == 0);
            TelemetryFrame sp = TelemetryServer.ParseLine(line.Replace("ses=client", "ses=sp"));
            Ok("mp: in single player no contact still means 'air'", sp.Surface == "air" && !sp.ContactUnknown);
            TelemetryFrame old = TelemetryServer.ParseLine(line.Replace("|ses=client", ""));
            Ok("mp: old mod without session -> unchanged behaviour", old.Surface == "air" && old.Session == "");

            Settings s = Dd();
            // centragem: cliente (contacto desconhecido) ~ normal; "no ar" quase nada
            double springClient = SpringAt(c, s), springAir = SpringAt(sp, s);
            Ok("mp: centering works on a dedicated server", springClient > 3 * springAir && springClient > 0.3);
            // os degraus de velocidade da rede nao sao embates
            FfbEngine e = new FfbEngine();
            int coll = 0;
            for (int i = 0; i < 200; i++)
            {
                TelemetryFrame f = TelemetryServer.ParseLine(line);
                f.Seq = i + 2; f.GameTimeMs = 1000 + i * 16; f.Vz = (i % 12 < 6) ? 5.5 : 2.5; f.Vx = 0; f.SpeedKmh = f.Vz * 3.6;
                ForceRequest r = e.Update(f, 10, true, 0.016, s);
                coll = r.CollCount;
            }
            Ok("mp: network speed steps are not reported as impacts", coll == 0);
            FfbEngine e2 = new FfbEngine();
            for (int i = 0; i < 200; i++)
            {
                TelemetryFrame f = TelemetryServer.ParseLine(line.Replace("ses=client", "ses=sp").Replace("w=0,", "w=1,"));
                f.Seq = i + 2; f.GameTimeMs = 1000 + i * 16; f.Vz = (i % 12 < 6) ? 5.5 : 2.5; f.Vx = 0; f.SpeedKmh = f.Vz * 3.6;
                ForceRequest r = e2.Update(f, 10, true, 0.016, s);
                coll = r.CollCount;
            }
            Ok("mp: the same steps in single player still count as impacts (detection unchanged)", coll > 0);
            Ok("mp: no invented terrain texture on a client", TexAt(c, s) == 0);
        }

        private static double SpringAt(TelemetryFrame f0, Settings s)
        {
            FfbEngine e = new FfbEngine();
            ForceRequest r = null;
            for (int i = 0; i < 200; i++)
            {
                TelemetryFrame f = TelemetryServer.ParseLine("RFFB|1|seq=1|t=1000|act=1|veh=V|cat=TRUCKS|ses=" + f0.Session + "|spd=20|mass=8|w=0,na,0,0;0,na,0,0;0,na,0,0;0,na,0,0");
                f.Seq = i + 2; f.Vz = 5.5; f.Vx = 0; f.SpeedKmh = 20; f.GameTimeMs = 1000 + i * 10;
                r = e.Update(f, 10, true, 0.01, s);
            }
            return r.SpringNm;
        }

        private static double TexAt(TelemetryFrame f0, Settings s)
        {
            FfbEngine e = new FfbEngine();
            double mx = 0;
            for (int i = 0; i < 200; i++)
            {
                TelemetryFrame f = TelemetryServer.ParseLine("RFFB|1|seq=1|t=1000|act=1|veh=V|cat=TRUCKS|ses=" + f0.Session + "|spd=20|mass=8|w=0,na,0,0;0,na,0,0;0,na,0,0;0,na,0,0");
                f.Seq = i + 2; f.Vz = 5.5; f.Vx = 0; f.SpeedKmh = 20; f.GameTimeMs = 1000 + i * 10;
                ForceRequest r = e.Update(f, 10, true, 0.01, s);
                if (r.TextureNm > mx) mx = r.TextureNm;
            }
            return mx;
        }

        private static void SettingsScaling()
        {
            Settings s = Dd();
            Ok("scaling: 1 Nm on 8 Nm = 1250", s.ToMag(1.0) == 1250);
            s.VendorFfPercent = 50;
            Ok("scaling: manufacturer FF 50 % -> double scale", s.ToMag(1.0) == 2500);
            Ok("scaling: never above 10000", s.ToMag(100) <= 10000);
            s.VendorFfPercent = 100; s.MaxNm = 3;
            Ok("scaling: cap = Maximum force", s.ToMag(5) == s.ToMag(3));
        }
    }
}
