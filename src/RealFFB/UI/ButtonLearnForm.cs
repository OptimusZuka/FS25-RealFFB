// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.18 - "Learn Buttons & Pedals" assistant. Optional: only for a button or pedal that does not work.
// While it is open the wheel is visible to FS25 (setup mode) and force feedback is off; the app compares the physical
// input it reads with the input FS25 reports (mod) and keeps the pair. FS25's own bindings are never changed.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace FS25RealFFB
{
    internal sealed class ButtonLearnForm : Form
    {
        private readonly ButtonLearner learner;
        private readonly Func<int> routerStatus;          // -2 = FS25 can read the wheel (setup mode); int.MinValue = no mod answer
        private readonly string wheelName;
        private readonly int vid, pid;
        private readonly Dictionary<string, string> builtIn;
        private readonly Label intro = new Label(), state = new Label(), detail = new Label(), listLab = new Label();
        private readonly ListBox list = new ListBox();
        private readonly Timer timer = new Timer();
        private string lastList = null;
        public bool Keep;                                  // true = Finish, false = Cancel (the learned pairs of this session are dropped)
        public int LearnedThisSession;

        public ButtonLearnForm(ButtonLearner learner, Func<int> routerStatus, string wheelName, int vid, int pid)
        {
            this.learner = learner; this.routerStatus = routerStatus; this.wheelName = wheelName; this.vid = vid; this.pid = pid;
            builtIn = ButtonLearner.KnownPairs(vid, pid);
            Text = L.T("Learn Buttons & Pedals");
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.UI(9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(640, 560);

            intro.SetBounds(20, 14, 600, 150); intro.ForeColor = Theme.Soft;
            intro.Text = L.T("Only needed when a wheel button or pedal does not work in FS25. Your FS25 bindings are not changed.") + "\n\n"
                + L.T("1. If FS25 is open, close it and start it again: FS25 only detects wheels when it starts.") + "\n"
                + L.T("2. Load your savegame and get into a vehicle.") + "\n"
                + L.T("3. Press and release the button or pedal that does not work. Then do it again.") + "\n"
                + L.T("4. Repeat for any other input. Click Finish when you are done.") + "\n"
                + L.T("Force feedback is off while this window is open.");
            state.SetBounds(20, 172, 600, 30); state.Font = Theme.Bold(13f); state.ForeColor = Theme.Yellow;
            detail.SetBounds(20, 204, 600, 40); detail.ForeColor = Theme.Soft;
            listLab.SetBounds(20, 250, 600, 20); listLab.ForeColor = Theme.Muted; listLab.Text = L.T("Learned inputs for this wheel");
            list.SetBounds(20, 272, 600, 170); list.BackColor = Theme.Card; list.ForeColor = Theme.Text; list.BorderStyle = BorderStyle.None;
            Controls.Add(intro); Controls.Add(state); Controls.Add(detail); Controls.Add(listLab); Controls.Add(list);

            Button del = Theme.Btn(L.T("Remove selected"), 190, 32, false); del.Location = new Point(20, 452);
            del.Click += delegate { RemoveSelected(); };
            Button exp = Theme.Btn(L.T("Export report"), 190, 32, false); exp.Location = new Point(220, 452);
            exp.Click += delegate { Export(); };
            Controls.Add(del); Controls.Add(exp);

            Button finish = Theme.Btn(L.T("Finish"), 190, 38, true); finish.Location = new Point(430, 504);
            finish.Click += delegate { Keep = true; Close(); };
            Button cancel = Theme.Btn(L.T("Cancel"), 190, 38, false); cancel.Location = new Point(20, 504);
            cancel.Click += delegate { Keep = false; Close(); };
            Controls.Add(finish); Controls.Add(cancel);
            AcceptButton = finish; CancelButton = cancel;

            timer.Interval = 100;
            timer.Tick += delegate { Refresh2(); };
            Shown += delegate { timer.Start(); Refresh2(); };
            FormClosing += delegate { timer.Stop(); };
        }

        private void Refresh2()
        {
            int st = routerStatus();
            if (st == int.MinValue)
            {
                state.Text = L.T("Waiting for FS25..."); state.ForeColor = Theme.Muted;
                detail.Text = L.T("Start FS25 (or restart it if it was already open) and load your savegame.");
            }
            else if (st != -2)
            {
                state.Text = L.T("Restart FS25"); state.ForeColor = Theme.Yellow;
                detail.Text = L.T("FS25 cannot see the wheel yet. Close FS25 and start it again: it only detects wheels when it starts.");
            }
            else
            {
                switch (learner.State)
                {
                    case ButtonLearner.LearnState.Waiting: Set(L.T("Waiting for input"), Theme.Yellow, L.T("Press the button or pedal that does not work.")); break;
                    case ButtonLearner.LearnState.Detected: Set(L.T("Input detected"), Theme.Yellow, Pair()); break;
                    case ButtonLearner.LearnState.PressAgain: Set(L.T("Press again to confirm"), Theme.Yellow, Pair()); break;
                    case ButtonLearner.LearnState.Learned: Set(L.T("Mapping successfully learned"), Theme.Good, Pair() + "  " + L.T("You can learn another input or click Finish.")); break;
                    case ButtonLearner.LearnState.AlreadyKnown: Set(L.T("Already learned"), Theme.Good, Pair()); break;
                    case ButtonLearner.LearnState.Conflict: Set(L.T("Input conflict detected"), Theme.Bad, L.T("Press only one button or pedal at a time.") + "  " + learner.StateKey + " / " + learner.StateName); break;
                    case ButtonLearner.LearnState.NoGameInput: Set(L.T("No matching game input found"), Theme.Bad, L.F("The app reads {0}, but FS25 reports nothing for it. If FS25 was opened before this window, restart it.", learner.StateKey)); break;
                }
            }
            RefreshList();
        }

        private void Set(string s, Color c, string d) { state.Text = s; state.ForeColor = c; detail.Text = d; }

        private string Pair()
        {
            return L.F("Physical {0}  ->  FS25 {1}", Show(learner.StateKey), learner.StateName);
        }

        // B26 -> "button 26", P0 -> "D-pad up", A6 -> "axis 6"
        private static string Show(string key)
        {
            if (string.IsNullOrEmpty(key)) return "-";
            if (key[0] == 'B') return L.T("button") + " " + key.Substring(1);
            if (key[0] == 'P') { string[] d = { "D-pad up", "D-pad right", "D-pad down", "D-pad left" }; int i; return int.TryParse(key.Substring(1), out i) && i >= 0 && i < 4 ? L.T(d[i]) : key; }
            if (key[0] == 'A') return L.T("pedal / axis") + " " + key.Substring(1);
            return key;
        }

        private void RefreshList()
        {
            StringBuilder sig = new StringBuilder();
            List<string> keys = new List<string>(learner.Learned.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys) sig.Append(k).Append('=').Append(learner.Learned[k]).Append(';');
            if (sig.ToString() == lastList) return;
            lastList = sig.ToString();
            list.Items.Clear();
            foreach (string k in keys)
            {
                string b;
                bool known = builtIn.TryGetValue(k, out b) && b == learner.Learned[k];
                list.Items.Add(new Item(k, Show(k) + "  ->  " + learner.Learned[k] + (known ? "   (" + L.T("built-in, confirmed on real hardware") + ")" : "")));
            }
            if (keys.Count == 0) list.Items.Add(L.T("(none yet - nothing is needed if every input works)"));
        }

        private sealed class Item
        {
            public readonly string Key, Label;
            public Item(string k, string l) { Key = k; Label = l; }
            public override string ToString() { return Label; }
        }

        private void RemoveSelected()
        {
            Item it = list.SelectedItem as Item;
            if (it == null) return;
            if (builtIn.ContainsKey(it.Key) && builtIn[it.Key] == learner.Learned[it.Key])
            {
                MessageBox.Show(this, L.T("This pair is built into the app (confirmed on real hardware) and comes back automatically. Learn the input again to replace it."), "FS25 RealFFB");
                return;
            }
            learner.Learned.Remove(it.Key);
            lastList = null; RefreshList();
        }

        // Plain text the user can attach to a GitHub issue. Nothing is sent anywhere.
        private void Export()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("FS25 RealFFB " + AppInfo.Version + " - learned inputs");
            sb.AppendLine(string.Format("Wheel: {0} ({1:X4}:{2:X4})", wheelName, vid, pid));
            sb.AppendLine("Date: " + DateTime.Now.ToString("yyyy-MM-dd"));
            sb.AppendLine("Format: physical input (B = button, P = D-pad, A = axis/pedal) = FS25 input");
            List<string> keys = new List<string>(learner.Learned.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys)
            {
                string b;
                bool known = builtIn.TryGetValue(k, out b) && b == learner.Learned[k];
                sb.AppendLine(k + " = " + learner.Learned[k] + (known ? "   (built-in)" : ""));
            }
            sb.AppendLine();
            sb.AppendLine("Share it on https://github.com/OptimusZuka/FS25-RealFFB/issues to help other owners of this wheel.");
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                string.Format("RealFFB_learned_inputs_{0:X4}_{1:X4}.txt", vid, pid));
            try
            {
                File.WriteAllText(file, sb.ToString());
                MessageBox.Show(this, L.F("Saved on your desktop:\n{0}\n\nNothing was sent anywhere. You can attach this file to a GitHub issue to help other owners of this wheel.", file), "FS25 RealFFB");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "FS25 RealFFB"); }
        }
    }
}
