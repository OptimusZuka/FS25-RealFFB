// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.19.2: "new version available" across the top of the window. Not a pop-up: it never takes the focus from the game.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace FS25RealFFB
{
    internal sealed class UpdateBanner : Panel
    {
        private readonly Label title = new Label(), sub = new Label();
        private readonly FlowLayoutPanel actions = new FlowLayoutPanel();
        private readonly Button notesBtn;
        public event EventHandler Install, Notes, Later;

        public UpdateBanner()
        {
            Dock = DockStyle.Top; Height = 58; BackColor = Theme.Yellow; Visible = false;
            title.AutoSize = false; title.Font = Theme.Bold(12.5f); title.ForeColor = Color.Black; title.AutoEllipsis = true;
            sub.AutoSize = false; sub.Font = Theme.UI(9f); sub.ForeColor = Color.FromArgb(50, 42, 0); sub.AutoEllipsis = true;
            sub.Text = L.F("You have v{0}. Your settings, pedals and buttons are kept.", AppInfo.Version);
            actions.Dock = DockStyle.Right; actions.AutoSize = true; actions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actions.FlowDirection = FlowDirection.LeftToRight; actions.WrapContents = false; actions.Padding = new Padding(0, 11, 12, 0);
            actions.Controls.Add(Btn(L.T("Update now"), 140, true, delegate { if (Install != null) Install(this, EventArgs.Empty); }));
            notesBtn = Btn(L.T("What's new"), 110, false, delegate { if (Notes != null) Notes(this, EventArgs.Empty); });
            actions.Controls.Add(notesBtn);
            actions.Controls.Add(Btn(L.T("Later"), 90, false, delegate { if (Later != null) Later(this, EventArgs.Empty); }));
            Controls.Add(title); Controls.Add(sub); Controls.Add(actions);
            SetVersion("");
        }

        public string TitleText { get { return title.Text; } }
        public void SetVersion(string v) { title.Text = L.F("New version available: v{0}", v); }

        // narrow window: the version matters more than "What's new" (the notes link is also in the question before installing)
        protected override void OnSizeChanged(EventArgs e) { if (notesBtn != null) notesBtn.Visible = Width >= 800; base.OnSizeChanged(e); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int w = Math.Max(0, actions.Left - 28);
            title.SetBounds(18, 7, w, 25); sub.SetBounds(19, 32, w, 20);
        }

        private static Button Btn(string text, int w, bool primary, EventHandler click)
        {
            Button b = new Button();
            b.Text = text; b.Width = w; b.Height = 36; b.FlatStyle = FlatStyle.Flat; b.Cursor = Cursors.Hand;
            b.Font = primary ? Theme.Bold(10f) : Theme.UI(9.5f);
            b.BackColor = primary ? Color.Black : Theme.Yellow; b.ForeColor = primary ? Theme.Yellow : Color.Black;
            b.FlatAppearance.BorderColor = Color.Black; b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(45, 45, 45) : Color.FromArgb(255, 220, 80);
            b.Margin = new Padding(8, 0, 0, 0);
            b.Click += click;
            return b;
        }
    }
}
