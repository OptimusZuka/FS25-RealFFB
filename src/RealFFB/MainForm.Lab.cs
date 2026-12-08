// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.20 (experimental): Advanced FFB engine selection, Test Lab host and session recording.
using System;
using System.Globalization;
using System.Windows.Forms;

namespace FS25RealFFB
{
    internal sealed partial class MainForm : TestLabForm.IHost
    {
        private string labSessionMode;          // null = the saved default (settings.FfbMode)
        private string appliedMode = "";
        private TestLabForm labForm;
        private readonly SessionRecorder recorder = new SessionRecorder();
        private TelemetryFrame labFrame; private double labAge = 9999;

        // The mode actually used: a locked profile never runs; it falls back (and the log says so once).
        private string EffectiveMode()
        {
            string m = Settings.NormalizeMode(labSessionMode ?? settings.FfbMode);
            if (m == "enhanced" && !AdvancedParams.EnhancedValidated) m = AdvancedParams.ConservativeValidated ? "conservative" : "classic";
            if (m == "conservative" && !AdvancedParams.ConservativeValidated) m = "classic";
            if (m == "structural" && !R7Params.Validated) m = "classic";
            return m;
        }

        private static AdvSteer AdvSteerFor(SteerKind k, TelemetryFrame f)
        {
            string c = f != null ? (f.Category ?? "").ToUpperInvariant() : "";
            string t = f != null ? (f.VehicleType ?? "").ToLowerInvariant() : "";
            switch (k)
            {
                case SteerKind.Mechanical:
                    return c.Contains("QUAD") || c.Contains("ATV") || t.Contains("quad") || t.Contains("atv") ? AdvSteer.Unassisted : AdvSteer.Assisted;
                case SteerKind.Unknown: return AdvSteer.Assisted;
                // 0.20 R7: hydrostatic / articulated / tracks / levers are non-reactive: no wheel torque reaches the wheel,
                // whatever the centering preference (the preference is Classic's spring, not a mechanical link)
                default: return AdvSteer.NoLink;
            }
        }

        // called every FFB cycle, before engine.Update
        private void ApplyFfbMode(TelemetryFrame f, double age)
        {
            labFrame = f; labAge = age;
            string m = EffectiveMode();
            if (m != appliedMode)
            {
                string asked = Settings.NormalizeMode(labSessionMode ?? settings.FfbMode);
                appliedMode = m;
                engine.Advanced = m != "classic";
                engine.Structural = m == "structural";
                engine.Adv.P = m == "enhanced" ? AdvancedParams.EnhancedSet() : AdvancedParams.Conservative();
                engine.Adv.Reset();
                engine.R7.P = R7Params.Selected();
                engine.R7.Reset();
                Log("Force feedback engine: " + m + (asked != m ? " (" + asked + " is locked: it did not pass the simulation criteria)" : "")
                    + (labSessionMode != null ? " [Test Lab, this session only]" : ""));
                if (recorder.Recording) recorder.Event("engine " + m);
            }
            engine.AdvSteerKind = AdvSteerFor(centerKind, f);
            engine.SteerHw = centerKind;
            string cat = f != null ? (f.Category ?? "").ToUpperInvariant() : "", typ = f != null ? (f.VehicleType ?? "").ToLowerInvariant() : "";
            engine.QuadHw = cat.Contains("QUAD") || cat.Contains("ATV") || typ.Contains("quad") || typ.Contains("atv");
            // 0.20: in Advanced, the vibrations also leave room for the adapter's centering helper force (NewCentering), which
            // Classic's mixer does not count. Classic: 0 (unchanged).
            mixer.ReserveNm = engine.Advanced && settings.NewCentering && !settings.GearDriven ? DiConditionMapper.AuxNm(settings) : 0.0;
        }

        // ---------------------------------------------------------------- Test Lab host
        public string SessionMode { get { return EffectiveMode(); } }
        public string DefaultMode { get { return Settings.NormalizeMode(settings.FfbMode); } }

        public void SetSessionMode(string mode)
        {
            labSessionMode = Settings.NormalizeMode(mode);
            if (ffbModeBox != null) SyncModeBox();
        }

        public void SaveDefaultMode(string mode)
        {
            settings.FfbMode = Settings.NormalizeMode(mode);
            try { settings.Save(); } catch { }
            Log("Default force feedback engine saved: " + settings.FfbMode);
            if (ffbModeBox != null) SyncModeBox();
        }

        public FfbLabMask LabMask
        {
            get { return engine.Lab.Clone(); }
            set
            {
                engine.Lab = value ?? new FfbLabMask();
                Log("Test Lab: " + engine.Lab.Describe());
                if (recorder.Recording) recorder.Event("lab " + engine.Lab.Describe());
            }
        }

        public void LabClosed()
        {
            labForm = null;
            engine.Lab = new FfbLabMask();
            labSessionMode = null;
            if (ffbModeBox != null) SyncModeBox();
            Log("Test Lab closed: all forces on, engine back to the saved default (" + DefaultMode + ").");
        }

        public LabSnapshot Snapshot()
        {
            LabSnapshot s = new LabSnapshot();
            s.Mode = appliedMode.Length > 0 ? appliedMode : EffectiveMode();
            s.SteerKind = engine.Advanced ? engine.AdvSteerKind.ToString() : "-";
            TelemetryFrame f = labFrame;
            if (f != null && f.Active && labAge < 300) { s.Vehicle = f.Vehicle; s.Surface = f.Surface; s.Kmh = Math.Abs(f.SpeedKmh); }
            s.WheelDeg = double.IsNaN(engine.WheelPos) ? double.NaN : engine.WheelPos * WheelHalfDeg();
            ForceRequest r = lastReq;
            if (r != null) { s.SpringNm = r.SpringNm; s.ConstNm = r.BumpNm; s.TextureNm = r.TextureNm; s.TextureHz = r.TextureHz; s.State = r.State; }
            s.ClassicBumpNm = engine.ClassicBumpNm; s.TerrainNm = engine.Structural ? engine.R7StructNm + engine.R7DirNm : engine.AdvTerrainNm; s.ClassicTextureNm = engine.ClassicTextureNm;
            if (engine.Structural) { s.EnhAmp = engine.R7.BgScale; s.EnhFreq = 1; }
            s.EnhAmp = engine.Advanced ? engine.Adv.EnhAmp : 1; s.EnhFreq = engine.Advanced ? engine.Adv.EnhFreq : 1;
            s.CapNm = settings.ForceCapNm;
            return s;
        }

        private double WheelHalfDeg() { return 540.0; }

        public string StartRecording()
        {
            try
            {
                string p = recorder.Start(AppInfo.Version + " | engine " + EffectiveMode() + " | " + settings.BaseDevice + " | cap " +
                    settings.ForceCapNm.ToString("0.0", CultureInfo.InvariantCulture) + " Nm");
                Log("Recording session: " + p);
                return p;
            }
            catch (Exception e) { Log("Recording failed: " + e.Message); return null; }
        }

        public void StopRecording() { recorder.Stop("stopped by the user"); Log("Recording stopped (" + recorder.Rows + " rows)."); }

        public string ExportRecording()
        {
            try { string p = recorder.ExportToDesktop(); if (p != null) Log("Recording copied to " + p); return p; }
            catch (Exception e) { Log("Copy failed: " + e.Message); return null; }
        }

        public void AddMarker(int i)
        {
            if (!recorder.Recording) return;
            recorder.Marker(i);
            Log("Marker " + (i + 1) + ": " + SessionRecorder.MarkerNames[i]);
        }

        public bool IsRecording { get { return recorder.Recording; } }

        public string RecordingStatus
        {
            get
            {
                if (recorder.Recording) return L.F("Recording: {0} rows - {1}", recorder.Rows, recorder.Path);
                if (recorder.Path != null) return L.F("Stopped ({0}): {1}", recorder.StopReason, recorder.Path);
                return L.T("Not recording.");
            }
        }

        // called every FFB cycle after the mixer
        private void RecordRow(TelemetryFrame f, double age, ForceRequest o)
        {
            if (!recorder.Due() || o == null) return;
            bool act = f != null && f.Active && age < 300;
            object[] v = {
                appliedMode, engine.Lab.Describe(), act ? f.Vehicle : "", act ? Math.Abs(f.SpeedKmh) : double.NaN, act ? f.Surface : "",
                act ? f.MassT : double.NaN, engine.Advanced ? engine.AdvSteerKind.ToString() : "-", engine.CenterFactor,
                double.IsNaN(engine.WheelPos) ? double.NaN : engine.WheelPos * WheelHalfDeg(),
                o.SpringNm, o.DamperNm, o.FrictionNm, o.BumpNm, engine.ClassicBumpNm, engine.AdvTerrainNm,
                o.TextureNm, o.TextureHz, engine.ClassicTextureNm, engine.Advanced ? engine.Adv.EnhAmp : 1.0, engine.Advanced ? engine.Adv.EnhFreq : 1.0,
                o.EngineNm, o.EngineHz, engine.Advanced ? engine.Adv.SlopeL : 0.0, engine.Advanced ? engine.Adv.SlopeR : 0.0,
                act ? f.SuspSpreadRate : double.NaN, act ? f.VertAcc : double.NaN,
                engine.R7StructNm, engine.R7DirNm, engine.Structural ? engine.R7.BgScale : 1.0, TyreFor(f, act, true), TyreFor(f, act, false),
                settings.ForceCapNm, age, o.State
            };
            recorder.Row(v);
        }

        private double TyreFor(TelemetryFrame f, bool act, bool left)
        {
            if (!act || f.TyreLoad == null || f.TyreLoad.Length == 0) return double.NaN;
            int l, r; engine.R7.SteeredPair(f, out l, out r);
            int i = left ? l : r;
            return i >= 0 && i < f.TyreLoad.Length ? f.TyreLoad[i] : double.NaN;
        }

        // ---------------------------------------------------------------- controls
        private ComboBox ffbModeBox;
        private bool syncingMode;

        private void SyncModeBox()
        {
            syncingMode = true;
            int i = Array.IndexOf(new[] { "classic", "conservative", "enhanced", "structural" }, Settings.NormalizeMode(settings.FfbMode));
            ffbModeBox.SelectedIndex = Math.Max(0, i);
            syncingMode = false;
        }

        // Force feedback page: default engine (saved). Locked profiles are listed but cannot be chosen.
        private void AddFfbModeControls(FlowLayoutPanel flow, int W)
        {
            flow.Controls.Add(Theme.Section(L.T("Force feedback engine (experimental)"), W));
            ffbModeBox = new ComboBox();
            ffbModeBox.DropDownStyle = ComboBoxStyle.DropDownList; ffbModeBox.Width = W;
            ffbModeBox.FlatStyle = FlatStyle.Flat; ffbModeBox.BackColor = Theme.Card; ffbModeBox.ForeColor = Theme.Text;
            ffbModeBox.Items.Add(L.T("Classic (0.19) - recommended"));
            ffbModeBox.Items.Add(L.T("Advanced Conservative") + (AdvancedParams.ConservativeValidated ? "" : " - " + L.T("locked")));
            ffbModeBox.Items.Add(L.T("Advanced Enhanced") + (AdvancedParams.EnhancedValidated ? "" : " - " + L.T("locked")));
            ffbModeBox.Items.Add(L.T("Advanced Structural (measured tyre forces)") + (R7Params.Validated ? "" : " - " + L.T("locked")));
            SyncModeBox();
            ffbModeBox.SelectedIndexChanged += delegate
            {
                if (syncingMode) return;
                string m = new[] { "classic", "conservative", "enhanced", "structural" }[Math.Max(0, ffbModeBox.SelectedIndex)];
                bool ok = m == "classic" || (m == "conservative" && AdvancedParams.ConservativeValidated) || (m == "enhanced" && AdvancedParams.EnhancedValidated)
                       || (m == "structural" && R7Params.Validated);
                if (!ok)
                {
                    MessageBox.Show(this, L.T("This engine is locked: it did not pass the stability criteria in simulation."), Text);
                    SyncModeBox();
                    return;
                }
                SaveDefaultMode(m);
            };
            flow.Controls.Add(ffbModeBox);
            Label info = new Label(); info.Width = W; info.Height = 40; info.ForeColor = Theme.Muted;
            info.Text = L.T("Advanced adds the force of the ground at the front wheels. Off by default; try it in the Test Lab (System page).");
            flow.Controls.Add(info);
        }

        // System page: Test Lab button
        private void AddTestLabButton(FlowLayoutPanel flow)
        {
            Button b = Theme.Btn(L.T("Test Lab (experimental)"), 220, 32, false);
            b.Click += delegate
            {
                if (labForm != null && !labForm.IsDisposed) { labForm.Activate(); return; }
                labForm = new TestLabForm(this);
                labForm.Show(this);
            };
            flow.Controls.Add(b);
        }
    }
}
