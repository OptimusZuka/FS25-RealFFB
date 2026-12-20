// Copyright (c) 2026 OptimusZuka. All rights reserved.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace FS25RealFFB
{
    // Veiculo visto de cima (desenho original e generico por categoria: trator, ceifeira, camiao, carro,
    // outro), com cada roda na posicao real enviada pelo mod. As pecas brilham onde estao as forcas:
    //  - rodas que viram (direcao): centragem;
    //  - cada roda em separado: pancadas da suspensao DESSA roda (frente/tras, esquerda/direita);
    //  - rodas no chao: textura do piso;
    //  - motor: vibracao do motor.
    // O brilho sobe logo e desce devagar, para ser legivel a olho. Frente do veiculo para cima.
    internal sealed class TractorView : Control
    {
        public double Steer, Weight, Bump, Texture, Engine;   // Nm, como no painel de forcas
        public bool Active;
        public TelemetryFrame Frame;
        public int TopRightReserve;   // largura do canto superior direito ocupada por um botao
        public int CollCount; public double CollLevel, CollX, CollZ;   // ultimo embate (ver FfbOutput)
        private int lastColl = -1; private double flash, flashX, flashZ;

        private enum Kind { Tractor, Combine, Truck, Car, Other }

        // uma cor por origem da forca (diferem tambem em luminosidade)
        private static readonly Color CSteer = Color.FromArgb(90, 180, 255);   // direcao / centragem: azul
        private static readonly Color CSusp = Color.FromArgb(255, 150, 40);    // suspensao / pancadas: laranja
        private static readonly Color CGround = Color.FromArgb(110, 215, 120); // piso / textura: verde
        private static readonly Color CEngine = Color.FromArgb(235, 70, 70);   // motor: vermelho
        private static readonly Color CImpact = Color.FromArgb(255, 240, 200); // embate: branco quente

        private double gSteer, gTex, gEng, groundOff;
        private double[] gWheel = new double[0];
        private double[] lastSusp = new double[0];
        private double lastT = double.NaN;

        public TractorView()
        {
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        // 0.15.1: desenhar fora do ecra (capturas do README: ReadmeShots)
        public void PaintTo(Graphics g) { OnPaint(new PaintEventArgs(g, ClientRectangle)); }

        private static double Follow(double g, double target)
        {
            return target > g ? target : g + (target - g) * 0.15;   // sobe ja, desce ~15% por atualizacao
        }

        private static Kind KindOf(TelemetryFrame f)
        {
            switch (VehicleLook.KindOf(f))
            {
                case "tractor": return Kind.Tractor;
                case "combine": return Kind.Combine;
                case "truck": return Kind.Truck;
                case "car": return Kind.Car;
                default: return Kind.Other;
            }
        }

        // 0.19.1: ultimo erro de desenho (as capturas do CI mostram-no; na app o painel continua a funcionar)
        public static Exception LastPaintError;

        protected override void OnPaint(PaintEventArgs e)
        {
            try { PaintView(e); }
            catch (Exception ex) { LastPaintError = ex; }
        }

        private void PaintView(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            if (Width < 8 || Height < 8) return;
            using (LinearGradientBrush bg = new LinearGradientBrush(ClientRectangle, Theme.Card, Theme.Bg, LinearGradientMode.Vertical))
                g.FillRectangle(bg, ClientRectangle);
            TelemetryFrame f = Frame;
            bool on = Active && f != null && f.Wheels > 0;

            if (!on)
            {
                using (Font fn = Theme.UI(8.5f))
                using (SolidBrush m = new SolidBrush(Theme.Muted))
                    g.DrawString(L.T("Waiting for FS25"), fn, m, 36, 9);
                return;
            }

            int n = f.Wheels;
            if (gWheel.Length != n) { gWheel = new double[n]; lastSusp = new double[0]; }

            // pancadas por roda: velocidade da suspensao de cada roda (m/s) entre amostras
            double tNow = f.GameTimeMs;
            double dt = Ok(lastT) ? (tNow - lastT) / 1000.0 : 0;
            bool fresh = dt > 0.001 && dt < 0.5 && lastSusp.Length == f.Susp.Length;
            double bumpScale = Math.Min(1.0, Math.Abs(Bump) / 0.8);
            for (int i = 0; i < n; i++)
            {
                double v = 0;
                if (fresh && i < f.Susp.Length && Ok(f.Susp[i]) && Ok(lastSusp[i])) v = Math.Abs(f.Susp[i] - lastSusp[i]) / dt;
                double target = Math.Min(1.0, v / 0.6) * Math.Max(0.35, bumpScale);
                gWheel[i] = Follow(gWheel[i], target);
            }
            if (!fresh || tNow != lastT) { lastSusp = (double[])f.Susp.Clone(); lastT = tNow; }
            gSteer = Follow(gSteer, Math.Min(1.0, (Math.Abs(Steer) + Math.Abs(Weight)) / 1.0));
            gTex = Follow(gTex, Math.Min(1.0, Math.Abs(Texture) / 0.35));
            gEng = Follow(gEng, Math.Min(1.0, Math.Abs(Engine) / 0.25));

            // posicoes das rodas (m). Sem posicao: pares da frente para tras, esquerda/direita alternadas.
            double[] wx = new double[n], wz = new double[n];
            bool havePos = f.WheelX.Length == n;
            for (int i = 0; i < n && havePos; i++) if (!Ok(f.WheelX[i]) || !Ok(f.WheelZ[i])) havePos = false;
            for (int i = 0; i < n; i++)
            {
                if (havePos) { wx[i] = f.WheelX[i]; wz[i] = f.WheelZ[i]; }
                else { wx[i] = (i % 2 == 0) ? 0.9 : -0.9; wz[i] = 1.5 - (i / 2) * 1.6; }
            }
            double minX = 0, maxX = 0, minZ = 0, maxZ = 0;
            for (int i = 0; i < n; i++)
            {
                if (i == 0 || wx[i] < minX) minX = wx[i]; if (i == 0 || wx[i] > maxX) maxX = wx[i];
                if (i == 0 || wz[i] < minZ) minZ = wz[i]; if (i == 0 || wz[i] > maxZ) maxZ = wz[i];
            }
            Kind kind = KindOf(f);
            double track = Math.Max(1.2, maxX - minX), wheelbase = Math.Max(1.5, maxZ - minZ);
            // extensao total do desenho em metros (inclui carrocaria a frente/atras das rodas)
            double front = maxZ + (kind == Kind.Combine ? 1.6 : kind == Kind.Tractor ? 1.0 : 0.8);
            double back = minZ - (kind == Kind.Truck ? 1.5 : 0.9);
            double halfW = Math.Max(track / 2 + 0.6, kind == Kind.Combine ? track * 0.85 : 0);
            double midX = (minX + maxX) / 2;

            float pad = 14;
            float sc = (float)Math.Min((Width - 2 * pad) / (2 * halfW + 0.4), (Height - 2 * pad - 40) / (front - back));
            float cx = Width / 2f, top = pad;
            // x do veiculo: positivo = esquerda -> no ecra a esquerda
            Func<double, float> SX = x => cx - (float)((x - midX) * sc);
            Func<double, float> SY = z => top + (float)((front - z) * sc);

            // 0.19.1: cores do veiculo conduzido: cor escolhida na loja > cores da marca > cor do tipo (VehicleLook)
            VehicleLook look = VehicleLook.Resolve(f);
            Color body = look.Body, bodyHi = Light(body, 0.3f), roofC = look.Roof;
            Color glass = Color.FromArgb(86, 140, 184), dark = Color.FromArgb(40, 44, 50), metal = Color.FromArgb(140, 148, 158),
                  tail = Color.FromArgb(224, 51, 43), amber = Color.FromArgb(255, 191, 58), lamp = Color.FromArgb(255, 244, 194);
            float bodyW = (float)(track * sc * 0.72);
            float m1 = (float)sc;   // 1 metro em pixeis

            // chao: linhas de cultivo que passam com a velocidade (andar para a frente -> descem)
            float gap = Math.Max(10f, 1.2f * sc);
            if (fresh && Ok(f.Vz)) groundOff += f.Vz * dt * sc;
            groundOff %= gap; if (groundOff < 0) groundOff += gap;
            using (Pen rowPen = new Pen(Color.FromArgb(30, 255, 255, 255), 1))
                for (float gy = (float)groundOff; gy < Height - 32; gy += gap) g.DrawLine(rowPen, 6, gy, Width - 6, gy);

            // sombra suave (camadas), ligeiramente deslocada para baixo/direita como a luz do desenho
            {
                float shW = (float)(2 * halfW * sc), shH = SY(back) - SY(front);
                for (int k = 0; k < 4; k++)
                {
                    float grow = (3 - k) * 0.035f * Math.Min(shW, shH);
                    using (SolidBrush sh = new SolidBrush(Color.FromArgb(26, 0, 0, 0)))
                        g.FillEllipse(sh, cx - shW / 2 - grow + 5, SY(front) + 8 - grow, shW + 2 * grow, shH + 2 * grow);
                }
            }

            // trator: eixo da frente por baixo das rodas
            if (kind == Kind.Tractor)
            {
                float axL = float.MaxValue, axR = float.MinValue, axY = 0; int fw = 0;
                for (int i = 0; i < n; i++)
                    if (wz[i] >= (minZ + maxZ) / 2) { float ax = SX(wx[i]); axL = Math.Min(axL, ax); axR = Math.Max(axR, ax); axY += SY(wz[i]); fw++; }
                if (fw >= 2 && axR - axL > 4) Shade(g, new RectangleF(axL, axY / fw - 0.09f * m1, axR - axL, 0.18f * m1), dark, Light(dark, 0.3f), 2);
            }

            // rodas: eixo motriz maior (trator: tras; ceifeira: frente). Pneus agricolas com garras que andam com o
            // veiculo; estrada com piso liso. Os brilhos de forca ficam como antes.
            bool agri = kind == Kind.Tractor || kind == Kind.Combine || kind == Kind.Other;
            for (int i = 0; i < n; i++)
            {
                bool rearAxle = wz[i] < (minZ + maxZ) / 2;
                double size = 1.0;
                if (kind == Kind.Tractor) size = rearAxle ? 1.6 : 1.05;
                else if (kind == Kind.Combine) size = rearAxle ? 0.95 : 1.6;
                else if (kind == Kind.Car) size = 0.75;
                float wl = (float)(0.85 * size * sc), ww = (float)(0.38 * size * sc);
                float px = SX(wx[i]), py = SY(wz[i]);
                double steerA = (i < f.WheelSteerA.Length && Ok(f.WheelSteerA[i])) ? f.WheelSteerA[i] : 0;
                bool steered = Math.Abs(steerA) > 0.005 || (!havePos ? i < 2 : false);
                bool contact = i < f.WheelContact.Length && f.WheelContact[i];

                GraphicsState st = g.Save();
                g.TranslateTransform(px, py);
                g.RotateTransform((float)(-steerA * 180 / Math.PI));
                RectangleF wr = new RectangleF(-ww / 2, -wl / 2, ww, wl);
                // piso (verde) por baixo, direcao (azul) no contorno das rodas que viram
                if (contact) Glow(g, wr, gTex * 0.9, 9, CGround);
                if (steered) Glow(g, wr, gSteer * 0.6, 5, CSteer);
                // 0.19.1: pancada nessa roda como halo por baixo do pneu (por cima escondia o pneu)
                float lvl = (float)Math.Min(1.0, gWheel[i]);
                if (lvl > 0.02) Glow(g, wr, lvl * 0.8, 6, CSusp);
                Tyre(g, wr, agri, groundOff);
                bool lit = steered && gSteer > 0.05;
                using (Pen p = new Pen(lit ? Mix(Color.FromArgb(150, 158, 170), CSteer, gSteer) : Color.FromArgb(12, 13, 15), lit ? 2.6f : 1.2f))
                using (GraphicsPath gp = Rounded(wr, Math.Min(ww, wl) * 0.3f)) g.DrawPath(p, gp);
                // trator: guarda-lamas da frente, viram com a roda
                if (kind == Kind.Tractor && !rearAxle && ww > 4)
                {
                    RectangleF ar = new RectangleF(-ww * 0.72f, -wl * 0.4f, ww * 1.44f, wl * 0.55f);
                    using (Pen p1 = new Pen(Dark(body, 0.55f), Math.Max(3.5f, ww * 0.3f))) g.DrawArc(p1, ar, 205, 130);
                    using (Pen p2 = new Pen(body, Math.Max(2f, ww * 0.2f))) g.DrawArc(p2, ar, 207, 126);
                }
                g.Restore(st);

                // suspensao (laranja): barra ao lado de fora da roda, altura = pancada nessa roda
                float side = wx[i] >= midX ? -1 : 1;   // esquerda do veiculo = esquerda do ecra
                float bx = px + side * (ww / 2 + 5) - (side < 0 ? 4 : 0);
                float bh = wl;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(60, CSusp))) g.FillRectangle(b, bx, py - bh / 2, 4, bh);
                if (lvl > 0.02)
                    using (SolidBrush b = new SolidBrush(CSusp)) g.FillRectangle(b, bx, py + bh / 2 - bh * lvl, 4, bh * lvl);
            }

            // carrocaria por categoria (desenhos originais e genericos; so as cores vem do veiculo)
            RectangleF engineRect;
            switch (kind)
            {
                case Kind.Tractor:
                {
                    float hoodW = bodyW * 0.5f;
                    // pesos frontais
                    RectangleF weights = new RectangleF(cx - hoodW * 0.75f, SY(front) - 2, hoodW * 1.5f, 0.38f * m1);
                    Shade(g, weights, Color.FromArgb(58, 63, 70), Color.FromArgb(96, 102, 110), 4);
                    using (Pen p = new Pen(Color.FromArgb(100, 107, 116), 1.4f))
                        for (float xx = weights.X + 4; xx < weights.Right - 3; xx += Math.Max(4f, weights.Width / 10f)) g.DrawLine(p, xx, weights.Y + 2, xx, weights.Bottom - 2);
                    // capo afunilado: grelha, farois, friso, grelhas laterais e escape
                    RectangleF hood = new RectangleF(cx - hoodW / 2, weights.Bottom + 1, hoodW, (float)((front - minZ - 0.6) * sc * 0.55));
                    engineRect = hood;
                    Glow(g, hood, gEng, 8, CEngine);
                    using (GraphicsPath hp = HoodPath(hood)) Side(g, hp, hood, body);
                    using (SolidBrush hl = new SolidBrush(Color.FromArgb(38, 255, 255, 255)))
                        g.FillRectangle(hl, cx - hood.Width * 0.09f, hood.Y + hood.Height * 0.08f, hood.Width * 0.18f, hood.Height * 0.88f);
                    float nose = Math.Min(hood.Height * 0.22f, hood.Width * 0.45f);
                    if (hood.Width > 8 && hood.Height > 12)
                        using (Pen gr = new Pen(Color.FromArgb(22, 24, 27), Math.Max(2f, hood.Width * 0.09f)))
                            g.DrawArc(gr, hood.X + hood.Width * 0.18f, hood.Y + nose * 0.25f, hood.Width * 0.64f, Math.Max(2f, nose * 0.9f), 200, 140);
                    float hlw = Math.Max(2.5f, hood.Width * 0.13f), hlh = Math.Max(3f, hood.Width * 0.18f);
                    Lamp(g, new RectangleF(hood.X + hood.Width * 0.14f, hood.Y + nose * 1.05f, hlw, hlh), lamp);
                    Lamp(g, new RectangleF(hood.Right - hood.Width * 0.14f - hlw, hood.Y + nose * 1.05f, hlw, hlh), lamp);
                    using (Pen vp = new Pen(Dark(body, 0.5f), Math.Max(1.2f, hood.Width * 0.05f)))
                        for (int k = 0; k < 5; k++)
                        {
                            float vy = hood.Y + hood.Height * (0.5f + k * 0.08f), vh = hood.Height * 0.04f;
                            g.DrawLine(vp, hood.X + hood.Width * 0.16f, vy, hood.X + hood.Width * 0.16f, vy + vh);
                            g.DrawLine(vp, hood.Right - hood.Width * 0.16f, vy, hood.Right - hood.Width * 0.16f, vy + vh);
                        }
                    float er = Math.Max(2.5f, hood.Width * 0.11f), ex = hood.Right - hood.Width * 0.3f, ey = hood.Bottom - hood.Height * 0.14f;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(27, 29, 32))) g.FillEllipse(b, ex - er, ey - er, 2 * er, 2 * er);
                    using (Pen p = new Pen(Color.FromArgb(154, 163, 173), 1.5f)) g.DrawEllipse(p, ex - er, ey - er, 2 * er, 2 * er);
                    // guarda-lamas traseiros por cima de cada roda de tras (posicao real), com pisca e farolim
                    for (int i = 0; i < n; i++)
                    {
                        if (wz[i] >= (minZ + maxZ) / 2) continue;
                        float rwl = (float)(0.85 * 1.6 * sc), rww = (float)(0.38 * 1.6 * sc);
                        float rpx = SX(wx[i]), rpy = SY(wz[i]);
                        RectangleF fr = new RectangleF(rpx - rww / 2 - 3, rpy - rwl * 0.3f, rww + 6, rwl * 0.58f);
                        Shade(g, fr, body, bodyHi, Math.Min(fr.Width, fr.Height) * 0.35f);
                        float lmw = fr.Width * 0.28f, lmx = rpx < cx ? fr.X + 3 : fr.Right - 3 - lmw;
                        Lamp(g, new RectangleF(lmx, fr.Y + 2, lmw, Math.Max(2.5f, fr.Height * 0.06f)), amber);
                        Lamp(g, new RectangleF(lmx, fr.Bottom - 2 - Math.Max(3f, fr.Height * 0.08f), lmw, Math.Max(3f, fr.Height * 0.08f)), tail);
                    }
                    // cabine: estrutura, vidros, tejadilho, pilares, espelhos, farois de trabalho e pirilampo
                    RectangleF cab = new RectangleF(cx - bodyW * 0.5f, hood.Bottom - 2, bodyW, 1.5f * m1);
                    float arm = Math.Max(4f, cab.Width * 0.18f);
                    using (Pen mp = new Pen(Color.FromArgb(17, 17, 17), 2.2f))
                    {
                        g.DrawLine(mp, cab.X + 2, cab.Y + 6, cab.X - arm, cab.Y - 3);
                        g.DrawLine(mp, cab.Right - 2, cab.Y + 6, cab.Right + arm, cab.Y - 3);
                    }
                    Shade(g, new RectangleF(cab.X - arm - 4, cab.Y - 10, 8, 12), dark, Light(dark, 0.3f), 2);
                    Shade(g, new RectangleF(cab.Right + arm - 4, cab.Y - 10, 8, 12), dark, Light(dark, 0.3f), 2);
                    Shade(g, cab, Color.FromArgb(33, 36, 41), Color.FromArgb(70, 75, 82), 10);
                    RectangleF win = Inset(cab, Math.Max(3f, cab.Width * 0.05f));
                    Glass(g, win, glass, 8);
                    RectangleF roof = Inset(cab, Math.Max(6f, Math.Min(cab.Width, cab.Height) * 0.13f));
                    Shade(g, roof, roofC, Light(roofC, 0.4f), 8);
                    using (SolidBrush hl = new SolidBrush(Color.FromArgb(150, 255, 255, 255))) g.FillRectangle(hl, roof.X + roof.Width * 0.1f, roof.Y + 4, roof.Width * 0.45f, 2.5f);
                    float pil = Math.Max(3f, cab.Width * 0.07f);
                    using (SolidBrush pb = new SolidBrush(Color.FromArgb(17, 17, 17)))
                    {
                        g.FillRectangle(pb, win.X, win.Y, pil, pil); g.FillRectangle(pb, win.Right - pil, win.Y, pil, pil);
                        g.FillRectangle(pb, win.X, win.Bottom - pil, pil, pil); g.FillRectangle(pb, win.Right - pil, win.Bottom - pil, pil, pil);
                    }
                    float wlw = Math.Max(3f, roof.Width * 0.09f);
                    for (int k = 0; k < 4; k++) Lamp(g, new RectangleF(roof.X + roof.Width * (0.14f + k * 0.2f), roof.Y + roof.Height * 0.08f + 3, wlw, Math.Max(2f, wlw * 0.5f)), lamp);
                    Beacon(g, roof.Right - roof.Width * 0.2f, roof.Y + roof.Height * 0.32f, Math.Max(2.5f, cab.Width * 0.05f));
                    // degraus e engate de tres pontos
                    using (SolidBrush sb = new SolidBrush(dark))
                    {
                        g.FillRectangle(sb, cab.X - 0.18f * m1, cab.Y + cab.Height * 0.55f, 0.16f * m1, 0.35f * m1);
                        g.FillRectangle(sb, cab.Right + 0.02f * m1, cab.Y + cab.Height * 0.55f, 0.16f * m1, 0.35f * m1);
                    }
                    float hy0 = cab.Bottom - 2, hy1 = cab.Bottom + 0.42f * m1;
                    using (Pen hp2 = new Pen(Color.FromArgb(28, 30, 34), Math.Max(2f, 0.08f * m1)))
                    {
                        hp2.StartCap = hp2.EndCap = LineCap.Round;
                        g.DrawLine(hp2, cx - 0.28f * m1, hy0, cx - 0.36f * m1, hy1);
                        g.DrawLine(hp2, cx + 0.28f * m1, hy0, cx + 0.36f * m1, hy1);
                    }
                    using (Pen hp3 = new Pen(Color.FromArgb(70, 76, 84), Math.Max(2f, 0.07f * m1))) g.DrawLine(hp3, cx - 0.36f * m1, hy1, cx + 0.36f * m1, hy1);
                    Shade(g, new RectangleF(cx - 0.08f * m1, hy0, 0.16f * m1, 0.2f * m1), metal, Light(metal, 0.3f), 2);
                    break;
                }
                case Kind.Combine:
                {
                    // plataforma de corte: dentes da barra, molinete e sem-fim
                    RectangleF header = new RectangleF(cx - (float)(halfW * sc), SY(front) + 2, (float)(2 * halfW * sc), 1.0f * m1);
                    Shade(g, header, Color.FromArgb(178, 185, 194), Color.FromArgb(214, 219, 225), 6);
                    using (Pen tp = new Pen(Color.FromArgb(85, 89, 95), 1.3f))
                        for (float xx = header.X + 4; xx < header.Right - 3; xx += Math.Max(4f, 0.22f * m1)) g.DrawLine(tp, xx, header.Y + 1, xx + 1.5f, header.Y + 5);
                    Shade(g, new RectangleF(header.X + 2, header.Y + header.Height * 0.22f, header.Width - 4, Math.Max(3f, 0.13f * m1)), Color.FromArgb(214, 52, 43), Color.FromArgb(240, 90, 80), 2);
                    RectangleF auger = new RectangleF(header.X + 6, header.Y + header.Height * 0.55f, header.Width - 12, Math.Max(4f, 0.24f * m1));
                    SideRect(g, auger, Color.FromArgb(125, 132, 140), 3);
                    using (Pen fp = new Pen(Color.FromArgb(74, 79, 87), 1.4f))
                        for (float xx = auger.X + 4; xx < auger.Right - 4; xx += Math.Max(4f, 0.25f * m1)) g.DrawLine(fp, xx, auger.Y + 1, xx + 3, auger.Bottom - 1);
                    Shade(g, new RectangleF(cx - bodyW * 0.22f, header.Bottom - 3, bodyW * 0.44f, 10), metal, Light(metal, 0.3f), 2);
                    RectangleF hull = new RectangleF(cx - bodyW / 2, header.Bottom + 4, bodyW, SY(back + 0.2) - header.Bottom - 4);
                    SideRect(g, hull, body, 12);
                    // cabine envidracada a frente, tejadilho, farois de trabalho e dois pirilampos
                    RectangleF cab = new RectangleF(cx - bodyW * 0.36f, hull.Y + 4, bodyW * 0.72f, 1.15f * m1);
                    Shade(g, cab, Color.FromArgb(33, 36, 41), Color.FromArgb(70, 75, 82), 9);
                    RectangleF win = Inset(cab, Math.Max(3f, cab.Width * 0.06f));
                    Glass(g, win, glass, 7);
                    RectangleF roof = new RectangleF(win.X + 4, win.Y + win.Height * 0.3f, win.Width - 8, win.Height * 0.64f);
                    Shade(g, roof, roofC, Light(roofC, 0.4f), 6);
                    using (SolidBrush hl = new SolidBrush(Color.FromArgb(150, 255, 255, 255))) g.FillRectangle(hl, roof.X + 5, roof.Y + 4, roof.Width * 0.45f, 2.5f);
                    float cwl = Math.Max(3f, win.Width * 0.09f);
                    for (int k = 0; k < 4; k++) Lamp(g, new RectangleF(win.X + win.Width * (0.08f + k * 0.25f), win.Y + 3, cwl, Math.Max(2f, cwl * 0.5f)), lamp);
                    // tremonha com duas tampas
                    RectangleF tank = new RectangleF(cx - bodyW * 0.44f, cab.Bottom + 8, bodyW * 0.88f, hull.Height * 0.35f);
                    Shade(g, tank, Dark(body, 0.15f), Light(body, 0.1f), 8);
                    float lid = (tank.Width - 0.3f * m1) / 2;
                    Shade(g, new RectangleF(tank.X + 0.06f * m1, tank.Y + 0.08f * m1, lid - 0.06f * m1, tank.Height - 0.16f * m1), Light(body, 0.22f), Light(body, 0.4f), 5);
                    Shade(g, new RectangleF(tank.Right - lid, tank.Y + 0.08f * m1, lid - 0.06f * m1, tank.Height - 0.16f * m1), Light(body, 0.22f), Light(body, 0.4f), 5);
                    using (SolidBrush cb2 = new SolidBrush(Color.FromArgb(42, 45, 50))) g.FillRectangle(cb2, cx - 0.08f * m1, tank.Y + 2, 0.16f * m1, tank.Height - 4);
                    float bcr = Math.Max(2.5f, cab.Width * 0.06f);
                    Beacon(g, cab.X + bcr, cab.Bottom + bcr + 2, bcr);
                    Beacon(g, cab.Right - bcr, cab.Bottom + bcr + 2, bcr);
                    // tubo de descarga recolhido do lado esquerdo
                    SideRect(g, new RectangleF(hull.X - 0.2f * m1, tank.Y + 4, Math.Max(4f, 0.26f * m1), hull.Height * 0.5f), Color.FromArgb(154, 162, 171), 4);
                    // motor: grelha e escape
                    engineRect = new RectangleF(cx - bodyW * 0.36f, hull.Bottom - 1.1f * m1, bodyW * 0.72f, 0.85f * m1);
                    Glow(g, engineRect, gEng, 8, CEngine);
                    Fill(g, engineRect, Color.FromArgb(36, 39, 44), 6);
                    using (Pen p = new Pen(Color.FromArgb(90, 97, 106), Math.Max(1.2f, engineRect.Height / 14f)))
                        for (int k = 1; k < 7; k++) g.DrawLine(p, engineRect.X + 5, engineRect.Y + k * engineRect.Height / 7, engineRect.Right - 5, engineRect.Y + k * engineRect.Height / 7);
                    float cer = Math.Max(2.5f, 0.12f * m1);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(27, 29, 32))) g.FillEllipse(b, engineRect.Right - 3 * cer, engineRect.Y - 2.6f * cer, 2 * cer, 2 * cer);
                    using (Pen p = new Pen(Color.FromArgb(154, 163, 173), 1.5f)) g.DrawEllipse(p, engineRect.Right - 3 * cer, engineRect.Y - 2.6f * cer, 2 * cer, 2 * cer);
                    Lamp(g, new RectangleF(hull.X + 4, hull.Bottom - 7, Math.Max(4f, hull.Width * 0.08f), 4), tail);
                    Lamp(g, new RectangleF(hull.Right - 4 - Math.Max(4f, hull.Width * 0.08f), hull.Bottom - 7, Math.Max(4f, hull.Width * 0.08f), 4), tail);
                    break;
                }
                case Kind.Truck:
                {
                    RectangleF cab = new RectangleF(cx - bodyW / 2, SY(front) + 2, bodyW, 2.0f * m1);
                    engineRect = new RectangleF(cab.X + 4, cab.Y + 4, cab.Width - 8, cab.Height * 0.45f);
                    Glow(g, engineRect, gEng, 8, CEngine);
                    // espelhos
                    using (Pen mp = new Pen(Color.FromArgb(17, 17, 17), 2.2f))
                    {
                        g.DrawLine(mp, cab.X + 2, cab.Y + cab.Height * 0.14f, cab.X - 0.25f * m1, cab.Y + cab.Height * 0.08f);
                        g.DrawLine(mp, cab.Right - 2, cab.Y + cab.Height * 0.14f, cab.Right + 0.25f * m1, cab.Y + cab.Height * 0.08f);
                    }
                    Shade(g, new RectangleF(cab.X - 0.25f * m1 - 4, cab.Y + 2, 8, Math.Max(8f, 0.3f * m1)), dark, Light(dark, 0.3f), 2);
                    Shade(g, new RectangleF(cab.Right + 0.25f * m1 - 4, cab.Y + 2, 8, Math.Max(8f, 0.3f * m1)), dark, Light(dark, 0.3f), 2);
                    SideRect(g, cab, body, 10);
                    Glass(g, new RectangleF(cab.X + cab.Width * 0.08f, cab.Y + cab.Height * 0.06f, cab.Width * 0.84f, cab.Height * 0.22f), glass, 6);
                    RectangleF roof = new RectangleF(cab.X + cab.Width * 0.1f, cab.Y + cab.Height * 0.33f, cab.Width * 0.8f, cab.Height * 0.6f);
                    Shade(g, roof, Light(body, 0.08f), Light(body, 0.35f), 8);
                    float mk = Math.Max(3f, roof.Width * 0.08f);
                    for (int k = 0; k < 4; k++) Lamp(g, new RectangleF(roof.X + roof.Width * (0.12f + k * 0.21f), roof.Y + 3, mk, Math.Max(2f, mk * 0.45f)), amber);
                    float tlw = Math.Max(5f, cab.Width * 0.14f);
                    Lamp(g, new RectangleF(cab.X + 3, cab.Y - 1, tlw, 3.5f), lamp);
                    Lamp(g, new RectangleF(cab.Right - 3 - tlw, cab.Y - 1, tlw, 3.5f), lamp);
                    // reboque com nervuras, depositos e farolins
                    RectangleF box = new RectangleF(cx - bodyW / 2, cab.Bottom + 5, bodyW, SY(back + 0.1) - cab.Bottom - 5);
                    SideRect(g, new RectangleF(box.X - Math.Max(5f, 0.2f * m1), box.Y + 0.1f * m1, Math.Max(5f, 0.2f * m1), 0.8f * m1), Color.FromArgb(185, 192, 200), 3);
                    SideRect(g, new RectangleF(box.Right, box.Y + 0.1f * m1, Math.Max(5f, 0.2f * m1), 0.8f * m1), Color.FromArgb(185, 192, 200), 3);
                    SideRect(g, box, Color.FromArgb(125, 134, 145), 6);
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(86, 94, 104))) g.FillRectangle(tb, box.X + 1, box.Y + 1, box.Width - 2, Math.Max(3f, 0.12f * m1));
                    using (Pen p = new Pen(Color.FromArgb(75, 82, 91), Math.Max(1.5f, 0.07f * m1)))
                        for (float yy = box.Y + 0.6f * m1; yy < box.Bottom - 4; yy += Math.Max(6f, 0.55f * m1)) g.DrawLine(p, box.X + 2, yy, box.Right - 2, yy);
                    float blw = Math.Max(4f, box.Width * 0.1f);
                    Lamp(g, new RectangleF(box.X + 4, box.Bottom - 6, blw, 4), tail);
                    Lamp(g, new RectangleF(box.Right - 4 - blw, box.Bottom - 6, blw, 4), tail);
                    break;
                }
                default:
                {
                    // carro / carrinha (e veiculos sem categoria): capo, para-brisas, tejadilho, vidro de tras e caixa
                    RectangleF hull = new RectangleF(cx - bodyW / 2, SY(front) + 2, bodyW, SY(back + 0.1) - SY(front) - 2);
                    engineRect = new RectangleF(hull.X + 4, hull.Y + 4, hull.Width - 8, hull.Height * 0.25f);
                    Glow(g, engineRect, gEng, 8, CEngine);
                    float mir = Math.Max(4f, hull.Width * 0.12f);
                    using (Pen mp = new Pen(Color.FromArgb(17, 17, 17), 2f))
                    {
                        g.DrawLine(mp, hull.X + 2, hull.Y + hull.Height * 0.3f, hull.X - mir, hull.Y + hull.Height * 0.28f);
                        g.DrawLine(mp, hull.Right - 2, hull.Y + hull.Height * 0.3f, hull.Right + mir, hull.Y + hull.Height * 0.28f);
                    }
                    using (GraphicsPath hp = CarPath(hull)) Side(g, hp, hull, body);
                    using (SolidBrush hl = new SolidBrush(Color.FromArgb(32, 255, 255, 255)))
                        g.FillRectangle(hl, cx - hull.Width * 0.07f, hull.Y + hull.Height * 0.02f, hull.Width * 0.14f, hull.Height * 0.25f);
                    float clw = Math.Max(5f, hull.Width * 0.2f);
                    Lamp(g, new RectangleF(hull.X + hull.Width * 0.08f, hull.Y + hull.Height * 0.02f, clw, Math.Max(3f, hull.Height * 0.015f)), lamp);
                    Lamp(g, new RectangleF(hull.Right - hull.Width * 0.08f - clw, hull.Y + hull.Height * 0.02f, clw, Math.Max(3f, hull.Height * 0.015f)), lamp);
                    using (GraphicsPath ws = new GraphicsPath())
                    {
                        float y0 = hull.Y + hull.Height * 0.25f, y1 = hull.Y + hull.Height * 0.33f;
                        ws.AddLine(hull.X + hull.Width * 0.08f, y0 + hull.Height * 0.02f, cx, y0);
                        ws.AddLine(cx, y0, hull.Right - hull.Width * 0.08f, y0 + hull.Height * 0.02f);
                        ws.AddLine(hull.Right - hull.Width * 0.08f, y0 + hull.Height * 0.02f, hull.Right - hull.Width * 0.1f, y1);
                        ws.AddLine(hull.Right - hull.Width * 0.1f, y1, hull.X + hull.Width * 0.1f, y1);
                        ws.CloseFigure();
                        using (LinearGradientBrush gb = new LinearGradientBrush(new RectangleF(hull.X, y0 - 1, hull.Width, y1 - y0 + 2), Light(glass, 0.35f), Dark(glass, 0.3f), 70f))
                            g.FillPath(gb, ws);
                    }
                    RectangleF roof = new RectangleF(hull.X + hull.Width * 0.1f, hull.Y + hull.Height * 0.33f, hull.Width * 0.8f, hull.Height * 0.24f);
                    Shade(g, roof, Light(body, 0.1f), Light(body, 0.35f), 8);
                    using (SolidBrush hl = new SolidBrush(Color.FromArgb(130, 255, 255, 255))) g.FillRectangle(hl, roof.X + 5, roof.Y + 5, roof.Width * 0.4f, 2.5f);
                    Glass(g, new RectangleF(hull.X + hull.Width * 0.12f, hull.Y + hull.Height * 0.58f, hull.Width * 0.76f, hull.Height * 0.04f), glass, 3);
                    string all = ((f.VehicleType ?? "") + " " + (f.Category ?? "") + " " + (f.Vehicle ?? "")).ToLowerInvariant();
                    if (kind == Kind.Car && (all.Contains("pickup") || all.Contains("pick-up") || hull.Height > hull.Width * 2.1f))
                    {
                        RectangleF bed = new RectangleF(hull.X + hull.Width * 0.08f, hull.Y + hull.Height * 0.64f, hull.Width * 0.84f, hull.Height * 0.33f);
                        Fill(g, bed, Color.FromArgb(28, 31, 36), 5);
                        using (Pen p = new Pen(Color.FromArgb(43, 47, 54), Math.Max(1.5f, bed.Width / 30f)))
                            for (int k = 1; k < 6; k++) g.DrawLine(p, bed.X + k * bed.Width / 6, bed.Y + 4, bed.X + k * bed.Width / 6, bed.Bottom - 4);
                    }
                    float tw2 = Math.Max(4f, hull.Width * 0.14f);
                    Lamp(g, new RectangleF(hull.X + hull.Width * 0.08f, hull.Bottom - 6, tw2, 4), tail);
                    Lamp(g, new RectangleF(hull.Right - hull.Width * 0.08f - tw2, hull.Bottom - 6, tw2, 4), tail);
                    break;
                }
            }

            // embate: clarao no ponto da carrocaria onde aconteceu, ~1,2 s
            if (CollCount != lastColl)
            {
                if (CollCount > lastColl && lastColl >= 0) { flash = Math.Max(0.4, CollLevel); flashX = CollX; flashZ = CollZ; }
                lastColl = CollCount;
            }
            if (flash > 0.02)
            {
                double fx = Clamp1(flashX), fz = Clamp1(flashZ);
                double len = Math.Max(Math.Abs(fx), Math.Abs(fz)); if (len < 1e-3) { fz = 1; len = 1; }
                fx /= len; fz /= len;   // leva o ponto ate a borda do retangulo do veiculo
                float ix = cx - (float)(fx * halfW * sc * 0.95), iy = SY((front + back) / 2 + fz * (front - back) / 2 * 0.95);
                float rr = (float)(10 + 26 * flash);
                for (int k = 3; k >= 1; k--)
                    using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(110 * flash / k), 255, 60, 40)))
                        g.FillEllipse(b, ix - rr * k / 2f, iy - rr * k / 2f, rr * k, rr * k);
                using (Pen p = new Pen(Color.FromArgb((int)(255 * flash), 255, 210, 80), 2))
                    for (int k = 0; k < 8; k++)
                    {
                        double a = k * Math.PI / 4;
                        g.DrawLine(p, ix + (float)(Math.Cos(a) * rr * 0.3), iy + (float)(Math.Sin(a) * rr * 0.3), ix + (float)(Math.Cos(a) * rr), iy + (float)(Math.Sin(a) * rr));
                    }
                using (Font ff = Theme.Bold(8.5f))
                using (SolidBrush tb = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, flash * 1.5)), CImpact)))
                {
                    string s = L.T("IMPACT");
                    SizeF sz = g.MeasureString(s, ff);
                    float tx = Math.Max(2, Math.Min(Width - sz.Width - 2, ix - sz.Width / 2));
                    float ty = Math.Max(2, Math.Min(Height - 60, iy - rr - sz.Height));
                    g.DrawString(s, ff, tb, tx, ty);
                }
                flash *= 0.9;
            }

            // legenda: cor + nivel de cada origem
            {
                string[] names = { L.T("Steering"), L.T("Suspension"), L.T("Surface"), L.T("Engine") };
                Color[] cols = { CSteer, CSusp, CGround, CEngine };
                double maxW = 0; for (int i = 0; i < gWheel.Length; i++) maxW = Math.Max(maxW, gWheel[i]);
                double[] lv = { gSteer, maxW, gTex, gEng };
                float lw = (Width - 16) / 4f, ly = Height - 26;
                Fill(g, new RectangleF(4, Height - 30, Width - 8, 27), Color.FromArgb(110, 0, 0, 0), 6);
                using (Font lf = Theme.UI(7.5f))
                using (SolidBrush tb = new SolidBrush(Theme.Soft))
                using (SolidBrush trk = new SolidBrush(Theme.Line))
                    for (int i = 0; i < 4; i++)
                    {
                        float lx = 8 + i * lw;
                        using (SolidBrush cb = new SolidBrush(cols[i])) g.FillRectangle(cb, lx, ly + 3, 8, 8);
                        g.DrawString(names[i], lf, tb, lx + 11, ly);
                        g.FillRectangle(trk, lx, ly + 15, lw - 10, 4);
                        using (SolidBrush cb = new SolidBrush(cols[i])) g.FillRectangle(cb, lx, ly + 15, (float)((lw - 10) * Math.Min(1, lv[i])), 4);
                    }
            }

            // orientacao
            using (Font fn = Theme.UI(7.5f))
            using (SolidBrush m = new SolidBrush(Theme.Muted))
            {
                g.DrawString(L.T("front"), fn, m, Width - 46 - TopRightReserve, 6);
                g.DrawString(L.T("L"), fn, m, 8, Height - 44);
                g.DrawString(L.T("R"), fn, m, Width - 16, Height - 44);
            }
        }

        private static double Clamp1(double v) { return Ok(v) ? Math.Max(-1, Math.Min(1, v)) : 0; }

        // 0.19.1: volume com luz de cima a esquerda (claro -> cor -> escuro) e contorno fino mais escuro
        private static void Shade(Graphics g, RectangleF r, Color c, Color hi, float rad)
        {
            if (r.Width <= 2 || r.Height <= 2) return;
            using (GraphicsPath p = Rounded(r, rad)) Volume(g, p, r, c, hi);
        }

        private static void Volume(Graphics g, GraphicsPath p, RectangleF r, Color c, Color hi)
        {
            if (r.Width <= 2 || r.Height <= 2) return;
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), hi, c, 55f))
            {
                ColorBlend cb = new ColorBlend(3);
                cb.Colors = new Color[] { Light(hi, 0.12f), c, Dark(c, 0.35f) };
                cb.Positions = new float[] { 0f, 0.5f, 1f };
                b.InterpolationColors = cb;
                g.FillPath(b, p);
            }
            using (Pen o = new Pen(Color.FromArgb(150, Dark(c, 0.55f)), 1f)) g.DrawPath(o, p);
        }

        private static void Glass(Graphics g, RectangleF r, Color c, float rad)
        {
            if (r.Width <= 2 || r.Height <= 2) return;
            using (GraphicsPath p = Rounded(r, rad))
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Light(c, 0.35f), Dark(c, 0.3f), 70f))
                g.FillPath(b, p);
        }

        // capo visto de cima: mais estreito a frente, nariz arredondado
        private static GraphicsPath HoodPath(RectangleF r)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 4 || r.Height <= 8) { p.AddRectangle(r); return p; }
            float t = r.Width * 0.09f, nose = Math.Min(r.Height * 0.22f, r.Width * 0.45f);
            p.AddLine(r.X, r.Bottom, r.X + t, r.Y + nose);
            p.AddBezier(r.X + t, r.Y + nose, r.X + t, r.Y + nose * 0.15f, r.X + r.Width * 0.3f, r.Y, r.X + r.Width / 2, r.Y);
            p.AddBezier(r.X + r.Width / 2, r.Y, r.Right - r.Width * 0.3f, r.Y, r.Right - t, r.Y + nose * 0.15f, r.Right - t, r.Y + nose);
            p.AddLine(r.Right - t, r.Y + nose, r.Right, r.Bottom);
            p.CloseFigure();
            return p;
        }

        // cilindro visto de cima: sombra - luz - cor - sombra, com contorno escuro
        private static void Side(Graphics g, GraphicsPath p, RectangleF r, Color c)
        {
            if (r.Width <= 2 || r.Height <= 2) return;
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), c, c, LinearGradientMode.Horizontal))
            {
                ColorBlend cb = new ColorBlend(4);
                cb.Colors = new Color[] { Dark(c, 0.35f), Light(c, 0.25f), c, Dark(c, 0.45f) };
                cb.Positions = new float[] { 0f, 0.35f, 0.7f, 1f };
                b.InterpolationColors = cb;
                g.FillPath(b, p);
            }
            using (Pen o = new Pen(Color.FromArgb(170, Dark(c, 0.6f)), 1f)) g.DrawPath(o, p);
        }

        private static void SideRect(Graphics g, RectangleF r, Color c, float rad)
        {
            if (r.Width <= 2 || r.Height <= 2) return;
            using (GraphicsPath p = Rounded(r, rad)) Side(g, p, r, c);
        }

        private static void Lamp(Graphics g, RectangleF r, Color c)
        {
            if (r.Width < 1 || r.Height < 1) return;
            using (GraphicsPath p = Rounded(r, Math.Min(r.Width, r.Height) * 0.4f))
            {
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                using (Pen o = new Pen(Color.FromArgb(160, Dark(c, 0.5f)), 0.8f)) g.DrawPath(o, p);
            }
        }

        // pirilampo laranja com brilho
        private static void Beacon(Graphics g, float x, float y, float r)
        {
            if (r < 1) return;
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(x - r * 3, y - r * 3, r * 6, r * 6);
                using (PathGradientBrush pb = new PathGradientBrush(gp))
                {
                    pb.CenterColor = Color.FromArgb(130, 255, 162, 26);
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, 255, 162, 26) };
                    g.FillPath(pb, gp);
                }
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 162, 26))) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
            using (Pen p = new Pen(Color.FromArgb(150, 90, 10), 1f)) g.DrawEllipse(p, x - r, y - r, 2 * r, 2 * r);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 243, 209))) g.FillEllipse(b, x - r * 0.6f, y - r * 0.6f, r * 0.6f, r * 0.6f);
        }

        // pneu: borracha com volume; agricola com garras em V que andam com o veiculo, estrada com piso liso
        private static void Tyre(Graphics g, RectangleF r, bool agri, double off)
        {
            if (r.Width <= 2 || r.Height <= 2) return;
            using (GraphicsPath p = Rounded(r, Math.Min(r.Width, r.Height) * 0.3f))
            {
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y, r.Width + 2, r.Height), Color.Black, Color.Black, LinearGradientMode.Horizontal))
                {
                    ColorBlend cb = new ColorBlend(4);
                    cb.Colors = new Color[] { Color.FromArgb(24, 26, 30), Color.FromArgb(64, 68, 76), Color.FromArgb(38, 41, 46), Color.FromArgb(20, 22, 25) };
                    cb.Positions = new float[] { 0f, 0.35f, 0.7f, 1f };
                    b.InterpolationColors = cb;
                    g.FillPath(b, p);
                }
                GraphicsState s = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                if (agri)
                {
                    float step = Math.Max(5f, r.Width * 0.24f);
                    float o = (float)(((off % step) + step) % step);
                    using (Pen lp = new Pen(Color.FromArgb(82, 88, 97), Math.Max(1.6f, r.Width * 0.13f)))
                    {
                        lp.StartCap = LineCap.Round; lp.EndCap = LineCap.Round;
                        for (float y = r.Y - step + o; y < r.Bottom + step; y += step)
                        {
                            g.DrawLine(lp, r.X - 1, y + step * 0.55f, r.X + r.Width * 0.42f, y - step * 0.15f);
                            g.DrawLine(lp, r.X + r.Width * 0.58f, y + step * 0.25f, r.Right + 1, y - step * 0.45f);
                        }
                    }
                }
                else
                    using (Pen tp = new Pen(Color.FromArgb(70, 74, 82), 1f))
                        for (float y = r.Y + 3; y < r.Bottom - 2; y += 4) g.DrawLine(tp, r.X + 2, y, r.Right - 2, y);
                g.Restore(s);
            }
        }

        // carro visto de cima: frente e traseira arredondadas
        private static GraphicsPath CarPath(RectangleF r)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 4 || r.Height <= 8) { p.AddRectangle(r); return p; }
            float f = Math.Min(r.Width * 0.45f, r.Height * 0.12f), b = Math.Max(1f, Math.Min(r.Width * 0.15f, r.Height * 0.05f));
            p.AddBezier(r.X, r.Y + f, r.X, r.Y + f * 0.2f, r.X + r.Width * 0.2f, r.Y, r.X + r.Width / 2, r.Y);
            p.AddBezier(r.X + r.Width / 2, r.Y, r.Right - r.Width * 0.2f, r.Y, r.Right, r.Y + f * 0.2f, r.Right, r.Y + f);
            p.AddLine(r.Right, r.Y + f, r.Right, r.Bottom - b);
            p.AddArc(r.Right - 2 * b, r.Bottom - 2 * b, 2 * b, 2 * b, 0, 90);
            p.AddArc(r.X, r.Bottom - 2 * b, 2 * b, 2 * b, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static Color Light(Color c, float k) { return Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * k), (int)(c.G + (255 - c.G) * k), (int)(c.B + (255 - c.B) * k)); }
        private static Color Light(Color c, double k) { return Light(c, (float)k); }
        private static Color Dark(Color c, float k) { return Color.FromArgb(c.A, (int)(c.R * (1 - k)), (int)(c.G * (1 - k)), (int)(c.B * (1 - k))); }

        private static bool Ok(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        private static RectangleF Inset(RectangleF r, float d) { return new RectangleF(r.X + d, r.Y + d, r.Width - 2 * d, r.Height - 2 * d); }

        private static void Fill(Graphics g, RectangleF r, Color c, float rad)
        {
            if (r.Width <= 1 || r.Height <= 1) return;
            using (GraphicsPath p = Rounded(r, rad))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        private static void Glow(Graphics g, RectangleF r, double a, float spread, Color col)
        {
            if (a < 0.03 || r.Width <= 1 || r.Height <= 1) return;
            for (int i = 3; i >= 1; i--)
            {
                float d = spread * i / 3f;
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)Math.Min(255, 125 * a / i), col)))
                using (GraphicsPath p = Rounded(new RectangleF(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d), 4 + d))
                    g.FillPath(b, p);
            }
        }

        private static Color Mix(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        private static GraphicsPath Rounded(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Max(1f, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
