// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.17.1 - janela da medicao automatica do volante (ver Devices/WheelProbe.cs).
using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace FS25RealFFB
{
    internal sealed class WheelProbeForm : Form
    {
        private readonly IEffectSink dev;
        private readonly Settings s;
        private readonly Label text = new Label(), stage = new Label();
        private readonly Button start = new Button(), close = new Button();
        private readonly Timer timer = new Timer();
        private readonly Stopwatch clock = new Stopwatch();
        public WheelProbe Probe;

        public WheelProbeForm(IEffectSink dev, Settings s)
        {
            this.dev = dev; this.s = s;
            Text = L.T("Measure my wheel");
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.UI(9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(600, 360);
            text.SetBounds(20, 16, 560, 230); text.ForeColor = Theme.Soft;
            text.Text = L.T("The app measures how your wheel base behaves, by itself, in about 25 seconds.") + "\n\n"
                + L.T("1. Stop the vehicle (or pause the game).") + "\n"
                + L.T("2. Take your hands OFF the wheel and keep them off until the end.") + "\n"
                + L.T("3. The wheel will turn by itself to about 90 degrees and come back to the centre, several times, with low forces.") + "\n\n"
                + L.T("Nothing in the wheel's driver is changed. You can close this window at any time: the forces stop.");
            stage.SetBounds(20, 250, 560, 40); stage.ForeColor = Theme.Yellow;
            Controls.Add(text); Controls.Add(stage);
            start.Text = L.T("Start"); start.SetBounds(20, 300, 160, 36);
            start.FlatStyle = FlatStyle.Flat; start.BackColor = Theme.Yellow; start.ForeColor = Color.Black;
            close.Text = L.T("Close"); close.SetBounds(420, 300, 160, 36);
            close.FlatStyle = FlatStyle.Flat; close.BackColor = Theme.Card; close.ForeColor = Theme.Text;
            Controls.Add(start); Controls.Add(close);
            start.Click += delegate
            {
                start.Enabled = false;
                Probe = new WheelProbe(dev, s);
                clock.Restart();
                timer.Interval = 10;
                timer.Start();
            };
            close.Click += delegate { Close(); };
            timer.Tick += delegate
            {
                if (Probe == null) return;
                Probe.Step(clock.Elapsed.TotalSeconds);
                stage.Text = L.T("Measuring...") + " " + Probe.Stage;
                if (Probe.Finished)
                {
                    timer.Stop();
                    stage.Text = Probe.Ok ? L.T("Done.") : L.T("Stopped:") + " " + Probe.Error;
                    text.Text = Probe.Summary().Replace(" | ", "\n");
                    start.Enabled = true; start.Text = L.T("Measure again");
                }
            };
            FormClosing += delegate { timer.Stop(); if (Probe != null && !Probe.Finished) Probe.Abort("window closed"); };
        }
    }
}
