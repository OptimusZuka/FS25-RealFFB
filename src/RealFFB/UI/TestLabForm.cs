// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.20 Test Lab (experimental): choose the force feedback engine for this session, switch single components off,
// see the forces live and record the session with markers (buttons or Ctrl+Alt+1..7, also while FS25 has the focus).
// Closing the window puts every component back on and returns to the saved engine.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FS25RealFFB
{
    internal sealed class LabSnapshot
    {
        public string Mode = "classic", Vehicle = "", Surface = "-", SteerKind = "", State = "";
        public double Kmh, WheelDeg, SpringNm, ConstNm, TerrainNm, ClassicBumpNm, TextureNm, TextureHz, ClassicTextureNm, EnhAmp = 1, EnhFreq = 1, CapNm;
    }

    internal sealed class TestLabForm : Form
    {
        internal interface IHost
        {
            string SessionMode { get; }
            string DefaultMode { get; }
            void SetSessionMode(string mode);
            void SaveDefaultMode(string mode);
            FfbLabMask LabMask { get; set; }
            LabSnapshot Snapshot();
            string StartRecording();
            void StopRecording();
            string ExportRecording();
            void AddMarker(int i);
            bool IsRecording { get; }
            string RecordingStatus { get; }
            void LabClosed();
        }

        private readonly IHost host;
        private readonly RadioButton[] modeBtns = new RadioButton[4];
        private static readonly string[] Modes = { "classic", "conservative", "enhanced", "structural" };
        private readonly CheckBox[] comp = new CheckBox[6];
        private readonly Label live, recStatus;
        private readonly Button recBtn;
        private readonly Timer timer;
        private HotkeyWindow hotkeys;
        private bool loading;

        public TestLabForm(IHost host)
        {
            this.host = host;
            Text = L.T("Test Lab (experimental)");
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.UI(9.5f);
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(560, 730);
            const int W = 520;

            FlowLayoutPanel flow = new FlowLayoutPanel();
            flow.Dock = DockStyle.Fill; flow.FlowDirection = FlowDirection.TopDown; flow.WrapContents = false;
            flow.AutoScroll = true; flow.Padding = new Padding(18, 12, 10, 12); flow.BackColor = Theme.Panel;
            Controls.Add(flow);

            Label intro = new Label();
            intro.Width = W; intro.Height = 58; intro.ForeColor = Theme.Soft;
            intro.Text = L.T("Experimental. Classic is the 0.19 force feedback and stays the default. The choice below applies to this session only; closing this window goes back to the saved engine.");
            flow.Controls.Add(intro);

            flow.Controls.Add(Theme.Section(L.T("Force feedback engine"), W));
            string[] names = { L.T("Classic (0.19)"), L.T("Advanced Conservative"), L.T("Advanced Enhanced"), L.T("Advanced Structural (measured tyre forces)") };
            bool[] ok = { true, AdvancedParams.ConservativeValidated, AdvancedParams.EnhancedValidated, R7Params.Validated };
            for (int i = 0; i < 4; i++)
            {
                RadioButton rb = new RadioButton();
                rb.Width = W; rb.Height = 24; rb.ForeColor = ok[i] ? Theme.Text : Theme.Muted;
                rb.Text = names[i] + (ok[i] ? "" : "  -  " + L.T("LOCKED: did not pass the stability criteria in simulation"));
                rb.Enabled = ok[i];
                rb.Checked = host.SessionMode == Modes[i];
                int idx = i;
                rb.CheckedChanged += delegate { if (!loading && rb.Checked) host.SetSessionMode(Modes[idx]); };
                modeBtns[i] = rb;
                flow.Controls.Add(rb);
            }
            Button def = Theme.Btn(L.T("Use the selected engine by default"), 260, 30, false);
            def.Click += delegate
            {
                string m = host.SessionMode;
                if (MessageBox.Show(this, L.F("Save \"{0}\" as the default force feedback engine?", m), Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) host.SaveDefaultMode(m);
            };
            flow.Controls.Add(def);

            flow.Controls.Add(Theme.Section(L.T("Components (switch off to feel the others alone)"), W));
            string[] cn = { L.T("Centering"), L.T("Weight (damping and friction)"), L.T("Suspension bumps"), L.T("Terrain at the front wheels (Advanced)"), L.T("Terrain texture"), L.T("Engine vibration") };
            for (int i = 0; i < 6; i++)
            {
                CheckBox c = Theme.Check(cn[i], true, W);
                c.CheckedChanged += delegate { if (!loading) PushMask(); };
                comp[i] = c;
                flow.Controls.Add(c);
            }

            flow.Controls.Add(Theme.Section(L.T("Live"), W));
            live = new Label();
            live.Width = W; live.Height = 128; live.Font = Theme.Mono(9f); live.ForeColor = Theme.Text;
            flow.Controls.Add(live);

            flow.Controls.Add(Theme.Section(L.T("Recording"), W));
            FlowLayoutPanel row = new FlowLayoutPanel(); row.Width = W; row.Height = 40; row.FlowDirection = FlowDirection.LeftToRight;
            recBtn = Theme.Btn(L.T("Start recording"), 160, 32, true);
            recBtn.Click += delegate
            {
                if (host.IsRecording) host.StopRecording();
                else host.StartRecording();
                UpdateRec();
            };
            Button exp = Theme.Btn(L.T("Copy to desktop"), 160, 32, false);
            exp.Click += delegate
            {
                string p = host.ExportRecording();
                MessageBox.Show(this, p == null ? L.T("No recording yet.") : L.F("Copied to the desktop:\n{0}", p), Text);
            };
            row.Controls.Add(recBtn); row.Controls.Add(exp);
            flow.Controls.Add(row);
            recStatus = new Label(); recStatus.Width = W; recStatus.Height = 36; recStatus.ForeColor = Theme.Soft;
            flow.Controls.Add(recStatus);

            Label mk = new Label(); mk.Width = W; mk.Height = 22; mk.ForeColor = Theme.Soft;
            mk.Text = L.T("Markers (also Ctrl+Alt+1..7 while driving):");
            flow.Controls.Add(mk);
            FlowLayoutPanel mrow = new FlowLayoutPanel(); mrow.Width = W; mrow.Height = 84; mrow.FlowDirection = FlowDirection.LeftToRight;
            for (int i = 0; i < SessionRecorder.MarkerNames.Length; i++)
            {
                int idx = i;
                Button b = Theme.Btn((i + 1) + " " + L.T(SessionRecorder.MarkerNames[i]), 168, 34, false);
                b.Click += delegate { host.AddMarker(idx); UpdateRec(); };
                mrow.Controls.Add(b);
            }
            flow.Controls.Add(mrow);

            timer = new Timer(); timer.Interval = 100;
            timer.Tick += delegate { UpdateLive(); };
            Load += delegate
            {
                loading = true;
                FfbLabMask m = host.LabMask;
                comp[0].Checked = m.Centering; comp[1].Checked = m.Weight; comp[2].Checked = m.Bumps;
                comp[3].Checked = m.Terrain; comp[4].Checked = m.Texture; comp[5].Checked = m.Engine;
                loading = false;
                try { hotkeys = new HotkeyWindow(delegate(int i) { host.AddMarker(i); }); } catch { hotkeys = null; }
                UpdateRec(); UpdateLive(); timer.Start();
            };
            FormClosed += delegate
            {
                timer.Stop();
                if (hotkeys != null) { hotkeys.Dispose(); hotkeys = null; }
                host.LabClosed();
            };
        }

        private void PushMask()
        {
            FfbLabMask m = new FfbLabMask();
            m.Centering = comp[0].Checked; m.Weight = comp[1].Checked; m.Bumps = comp[2].Checked;
            m.Terrain = comp[3].Checked; m.Texture = comp[4].Checked; m.Engine = comp[5].Checked;
            host.LabMask = m;
        }

        private void UpdateRec()
        {
            recBtn.Text = host.IsRecording ? L.T("Stop recording") : L.T("Start recording");
            recStatus.Text = host.RecordingStatus;
        }

        private void UpdateLive()
        {
            LabSnapshot s = host.Snapshot();
            loading = true;
            for (int i = 0; i < 4; i++) if (modeBtns[i].Checked != (s.Mode == Modes[i])) modeBtns[i].Checked = s.Mode == Modes[i];
            loading = false;
            live.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "engine   {0}  ({1})\nvehicle  {2}\nspeed    {3,5:0.0} km/h   ground {4}   wheel {5,6:0.0} deg\n" +
                "center   {6,5:0.00} Nm   constant {7,6:0.00} Nm (bumps {8,5:0.00}, terrain {9,5:0.00})\n" +
                "texture  {10,5:0.00} Nm @ {11,3:0} Hz   (Classic {12,5:0.00} Nm; x{13:0.00} amp, x{14:0.00} freq)\ncap      {15:0.0} Nm   {16}",
                s.Mode, s.SteerKind, s.Vehicle, s.Kmh, s.Surface, s.WheelDeg, s.SpringNm, s.ConstNm, s.ClassicBumpNm, s.TerrainNm,
                s.TextureNm, s.TextureHz, s.ClassicTextureNm, s.EnhAmp, s.EnhFreq, s.CapNm, s.State);
            if (host.IsRecording) recStatus.Text = host.RecordingStatus;
        }

        // Global hotkeys Ctrl+Alt+1..7 (work while FS25 has the focus). Released when the Lab closes.
        private sealed class HotkeyWindow : NativeWindow, IDisposable
        {
            [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mod, uint vk);
            [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
            private const int WM_HOTKEY = 0x0312;
            private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
            private const int BaseId = 0x5A10;
            private readonly Action<int> onKey;
            private readonly bool[] ok = new bool[7];

            public HotkeyWindow(Action<int> onKey)
            {
                this.onKey = onKey;
                CreateHandle(new CreateParams());
                for (int i = 0; i < 7; i++) ok[i] = RegisterHotKey(Handle, BaseId + i, MOD_ALT | MOD_CONTROL | MOD_NOREPEAT, (uint)('1' + i));
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_HOTKEY)
                {
                    int id = m.WParam.ToInt32() - BaseId;
                    if (id >= 0 && id < 7) { try { onKey(id); } catch { } }
                    return;
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero)
                {
                    for (int i = 0; i < 7; i++) if (ok[i]) UnregisterHotKey(Handle, BaseId + i);
                    DestroyHandle();
                }
            }
        }
    }
}
