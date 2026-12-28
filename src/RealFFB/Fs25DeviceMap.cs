// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.17.2 - mapa de botoes/eixos do proprio FS25 para um comando conhecido.
//
// O FS25 tem um ficheiro por comando conhecido em Documents\My Games\FarmingSimulator2025\inputDevices (e os do
// jogador em inputDevicesManual, que tem prioridade). Nesses ficheiros:
//   <buttonMapping physical="8" logical="11" label="RB" />   physical = botao real (0 = primeiro),
//                                                             logical  = numero no inputBinding.xml (0 = BUTTON_1)
//   <axisMapping physical="Y" logical="11" scale="-2" offset="1" label="BRK" />
// Num comando SEM ficheiro (ex.: Fanatec CSL DD) o FS25 usa a numeracao real: BUTTON_1 = botao 0. Num comando COM
// ficheiro (ex.: Logitech G920) a numeracao e outra: ate a 0.17.1 a app assumia sempre a real, por isso no G920
// alguns botoes funcionavam e outros carregavam a tecla errada (relato no GitHub: "ENTER" a disparar com a patilha).
// O D-pad aparece como botoes com label "DP-Up/Right/Down/Left"; a app le-o do POV do volante.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace FS25RealFFB
{
    internal sealed class Fs25DeviceMap
    {
        public string File = "";
        public readonly Dictionary<int, int> ButtonPhysical = new Dictionary<int, int>();   // logical -> botao real
        public readonly Dictionary<int, int> ButtonPov = new Dictionary<int, int>();        // logical -> 0 cima,1 dir,2 baixo,3 esq
        // 0.19.2 (#13): the button the file gives to a "DP-..." input. On the MOZA rims the arrows are ordinary buttons (4..7 in
        // FS25's own file), not a D-pad (POV): both are accepted.
        public readonly Dictionary<int, int> PovButton = new Dictionary<int, int>();        // logical -> real button
        public readonly Dictionary<int, int> AxisPhysical = new Dictionary<int, int>();     // logical -> eixo (0 X ... 7 S1)

        private static readonly Regex TagRx = new Regex("<(buttonMapping|axisMapping|separateAxisMapping)\\b([^>]*)>", RegexOptions.IgnoreCase);
        private static readonly Regex AttrRx = new Regex("(\\w+)\\s*=\\s*\"([^\"]*)\"");
        private static readonly Regex IdTagRx = new Regex("<[^>]*\\b(?:vendorId|productId)\\s*=[^>]*>", RegexOptions.IgnoreCase);

        private static Dictionary<string, string> Attrs(string s)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in AttrRx.Matches(s)) d[m.Groups[1].Value] = m.Groups[2].Value;
            return d;
        }

        // "X","Y","Z","RX","RY","RZ","SLIDER..." -> indice do formato de dados da app (FfbDevice.AxisNames)
        internal static int AxisIndex(string name)
        {
            string n = (name ?? "").Trim().ToUpperInvariant().Replace("_", "");
            switch (n)
            {
                case "X": return 0;
                case "Y": return 1;
                case "Z": return 2;
                case "RX": return 3;
                case "RY": return 4;
                case "RZ": return 5;
                case "S0": case "SLIDER": case "SLIDER0": case "SLIDER1": case "U": return 6;
                case "S1": case "SLIDER2": case "V": return 7;
            }
            return -1;
        }

        // Puro (testado): le um ficheiro de comando do FS25.
        internal static Fs25DeviceMap Parse(string xml)
        {
            Fs25DeviceMap m = new Fs25DeviceMap();
            foreach (Match t in TagRx.Matches(xml ?? ""))
            {
                Dictionary<string, string> a = Attrs(t.Groups[2].Value);
                string ph, lo;
                int logical;
                if (!a.TryGetValue("physical", out ph) || !a.TryGetValue("logical", out lo) || !int.TryParse(lo, out logical)) continue;
                if (t.Groups[1].Value.Equals("buttonMapping", StringComparison.OrdinalIgnoreCase))
                {
                    string label;
                    a.TryGetValue("label", out label);
                    int pov = PovOf(label);
                    int phys;
                    if (pov >= 0)
                    {
                        m.ButtonPov[logical] = pov;
                        if (int.TryParse(ph, out phys) && phys >= 0 && phys < ButtonMapper.PovBase) m.PovButton[logical] = phys;
                        continue;
                    }
                    if (int.TryParse(ph, out phys) && phys >= 0 && !m.ButtonPhysical.ContainsKey(logical)) m.ButtonPhysical[logical] = phys;
                }
                else
                {
                    int ax = AxisIndex(ph);
                    if (ax >= 0 && !m.AxisPhysical.ContainsKey(logical)) m.AxisPhysical[logical] = ax;
                }
            }
            return m;
        }

        private static int PovOf(string label)
        {
            if (string.IsNullOrEmpty(label)) return -1;
            string l = label.Trim().ToUpperInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
            if (l.StartsWith("DPAD")) l = l.Substring(4); else if (l.StartsWith("DP")) l = l.Substring(2); else return -1;
            switch (l)
            {
                case "UP": case "U": return 0;
                case "RIGHT": case "R": return 1;
                case "DOWN": case "D": return 2;
                case "LEFT": case "L": return 3;
            }
            return -1;
        }

        // Puro (testado): o ficheiro e deste comando? (vendorId/productId no mesmo elemento)
        internal static bool Matches(string xml, int vid, int pid)
        {
            foreach (Match t in IdTagRx.Matches(xml ?? ""))
            {
                Dictionary<string, string> a = Attrs(t.Value);
                string v, p;
                int iv, ip;
                if (a.TryGetValue("vendorId", out v) && a.TryGetValue("productId", out p)
                    && int.TryParse(v, NumberStyles.HexNumber, null, out iv) && int.TryParse(p, NumberStyles.HexNumber, null, out ip)
                    && iv == vid && ip == pid) return true;
            }
            return false;
        }

        // Procura o ficheiro do comando: primeiro inputDevicesManual (do jogador), depois inputDevices (do jogo).
        // null = comando sem ficheiro (o FS25 usa a numeracao real dos botoes).
        public static Fs25DeviceMap Find(string profileDir, int vid, int pid, Action<string> log)
        {
            foreach (string sub in new string[] { "inputDevicesManual", "inputDevices" })
            {
                string dir = Path.Combine(profileDir, sub);
                string[] files;
                try { if (!Directory.Exists(dir)) continue; files = Directory.GetFiles(dir, "*.xml"); } catch { continue; }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string f in files)
                {
                    string xml;
                    try { xml = System.IO.File.ReadAllText(f); } catch { continue; }
                    if (!Matches(xml, vid, pid)) continue;
                    Fs25DeviceMap m = Parse(xml);
                    m.File = sub + "\\" + Path.GetFileName(f);
                    if (log != null)
                        log(string.Format("Wheel buttons: FS25 device file {0} ({1} buttons, {2} D-pad, {3} axes renumbered by FS25).",
                            m.File, m.ButtonPhysical.Count, m.ButtonPov.Count, m.AxisPhysical.Count));
                    return m;
                }
            }
            return null;
        }
    }
}
