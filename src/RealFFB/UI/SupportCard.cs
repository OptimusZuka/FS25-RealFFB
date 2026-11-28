// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.16.2 - cartao "apoiar o projeto" no fundo do menu lateral.
// Regras: o endereco do Ko-fi e uma constante deste ficheiro (nunca lido de ficheiros, definicoes ou rede);
// o botao so abre o navegador predefinido; a imagem vem embutida no exe (RealFFB.kofi.png); sem pedidos a internet.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace FS25RealFFB
{
    internal sealed partial class MainForm
    {
        internal const string KofiUrl = "https://ko-fi.com/optimuszuka";

        private static Image KofiImage()
        {
            try
            {
                Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("RealFFB.kofi.png");
                return s == null ? null : Image.FromStream(s);
            }
            catch { return null; }
        }

        // Cartao com o emote (64 px), duas linhas de texto e o botao. Largura = coluna do menu.
        private Panel BuildSupportCard(int width)
        {
            const int pad = 10;
            int inner = width - 2 * pad;
            Panel card = new Panel();
            card.Dock = DockStyle.Bottom; card.Width = width; card.BackColor = Theme.Nav;

            Panel line = new Panel(); line.Dock = DockStyle.Top; line.Height = 1; line.BackColor = Theme.Line;
            card.Controls.Add(line);

            int y = 12;
            Image img = KofiImage();
            if (img != null)
            {
                PictureBox pic = new PictureBox();
                pic.Image = img; pic.SizeMode = PictureBoxSizeMode.Zoom;
                pic.Size = new Size(64, 64); pic.Location = new Point((width - 64) / 2, y);
                pic.BackColor = Color.Transparent; pic.Cursor = Cursors.Hand;
                pic.Click += delegate { OpenKofi(); };
                card.Controls.Add(pic);
                y += 64 + 6;
            }

            Label msg = new Label();
            msg.Text = L.T("FS25 RealFFB is free. If it helped you, you can buy the author a coffee on Ko-fi.");
            msg.ForeColor = Theme.Soft; msg.Font = Theme.UI(8.5f); msg.TextAlign = ContentAlignment.TopCenter;
            msg.Location = new Point(pad, y); msg.Size = new Size(inner, TextHeight(msg.Text, msg.Font, inner));
            card.Controls.Add(msg);
            y += msg.Height + 2;

            Label how = new Label();
            how.Text = L.T("PayPal or card · no account needed");
            how.ForeColor = Theme.Muted; how.Font = Theme.UI(8f); how.TextAlign = ContentAlignment.TopCenter;
            how.Location = new Point(pad, y); how.Size = new Size(inner, TextHeight(how.Text, how.Font, inner));
            card.Controls.Add(how);
            y += how.Height + 6;

            Button btn = Theme.Btn(L.T("Support FS25 RealFFB"), inner, 30, true);
            btn.Font = Theme.Bold(9f);
            btn.Location = new Point(pad, y);
            btn.Click += delegate { OpenKofi(); };
            card.Controls.Add(btn);
            tips.SetToolTip(btn, KofiUrl);
            y += btn.Height + 12;

            card.Height = y;
            return card;
        }

        private static int TextHeight(string text, Font f, int w)
        {
            return TextRenderer.MeasureText(text, f, new Size(w, 0), TextFormatFlags.WordBreak).Height + 2;
        }

        // So o endereco fixo acima, no navegador predefinido. Nada e enviado pela app.
        private void OpenKofi()
        {
            try { Process.Start(new ProcessStartInfo(KofiUrl) { UseShellExecute = true }); }
            catch (Exception ex) { Log("Could not open the browser: " + ex.Message); }
        }
    }
}
