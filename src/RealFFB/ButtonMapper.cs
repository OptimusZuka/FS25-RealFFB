// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 Real FFB - comandos -> teclado.
// Com os joysticks desligados no FS25 (necessario para o FFB), a app le a ButtonBox, o TCA,
// o A320, o aro Fanatec, etc., e carrega nas teclas que o FS25 usa para cada funcao.
// "Importar do FS25" le o inputBinding.xml do jogo e cria as atribuicoes automaticamente:
// para cada acao, o botao/eixo que estava no comando passa a carregar a tecla dessa acao.
// 0.16.3: so o volante escondido pelo HidHide e traduzido (os outros comandos o FS25 ve diretamente;
// traduzi-los fazia cada botao contar duas vezes). A importacao e automatica: ao abrir o volante e
// sempre que o inputBinding.xml muda, sem o jogador ter de fazer nada.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace FS25RealFFB
{
    internal sealed class ButtonMapper : IDisposable
    {
        public const string WheelId = "FANATEC";
        private const int Axes = 8, Buttons = 128, Size = Axes * 4 + Buttons;

        private sealed class Joy
        {
            public string Id, Name; public int Vid, Pid;
            public IDirectInputDevice8W Dev;
            public int[] Axis = new int[Axes], Base = new int[Axes];
            public bool HasBase;
            public bool[] Now = new bool[Buttons];
        }

        public sealed class Mapping
        {
            public string DeviceId, DeviceName, Action = "";
            public int Kind;      // 0 = botao, 1 = eixo
            public int Index;     // botao ou eixo (base 0)
            public int Alt = -1;  // 0.19.2 (#13): the same input as another button (MOZA arrows: D-pad in FS25's file, buttons in Windows)
            public int Sign = 1;  // eixo: +1 / -1
            public int[] Vks = new int[0];
            public bool Down;
            public override string ToString()
            {
                StringBuilder k = new StringBuilder();
                foreach (int v in Vks) { if (k.Length > 0) k.Append("+"); k.Append(((Keys)v).ToString()); }
                string[] dp = { "D-pad up", "D-pad right", "D-pad down", "D-pad left" };
                string src = Kind == 0 ? (Index >= PovBase && Index < PovBase + 4 ? dp[Index - PovBase] : "button " + (Index + 1))
                    : "axis " + (Index < FfbDevice.AxisNames.Length ? FfbDevice.AxisNames[Index] : (Index + 1).ToString()) + (Sign > 0 ? "+" : Sign < 0 ? "-" : "");
                return DeviceName + " " + src + " -> " + k + (Action.Length > 0 ? "  (" + Action + ")" : "");
            }
        }

        [StructLayout(LayoutKind.Explicit, Size = 40)]
        private struct INPUT
        {
            [FieldOffset(0)] public int type;
            [FieldOffset(8)] public ushort wVk;
            [FieldOffset(10)] public ushort wScan;
            [FieldOffset(12)] public uint dwFlags;
            [FieldOffset(16)] public uint time;
            [FieldOffset(24)] public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll")] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

        private readonly Action<string> log;
        private readonly List<Joy> joys = new List<Joy>();
        private readonly bool[] wheelNow = new bool[Buttons];
        private readonly List<IntPtr> allocs = new List<IntPtr>();
        private IDirectInput8W di;
        private IntPtr format, buf;
        private readonly string path = AppInfo.DataFile("RealFFB_comandos.txt");
        private readonly Dictionary<int, int> keyRefs = new Dictionary<int, int>();

        public readonly List<Mapping> Mappings = new List<Mapping>();
        public const int PovBase = 124;   // 0.17.2: botoes virtuais do D-pad do volante (cima, direita, baixo, esquerda)
        private readonly int[] wheelAxis = new int[Axes], wheelBase = new int[Axes];
        private bool wheelHasBase;

        public int LearnState;   // 1 = a espera de botao, 2 = a espera de tecla
        private string learnDev, learnName;
        private int learnButton;

        public ButtonMapper(Action<string> log) { this.log = log; }

        // ------------------------------------------------------------------ volante escondido (0.16.3)
        private int hiddenVid = -1, hiddenPid = -1;
        private string hiddenName = "Wheel";
        private DateTime importedStamp = DateTime.MinValue;
        private double nextCheckMs;

        // MainForm chama isto em cada ciclo: o volante aberto pela saida de FFB e escondido do jogo, ou -1.
        public void SetHiddenWheel(int vid, int pid, string name)
        {
            if (vid == hiddenVid && pid == hiddenPid) return;
            hiddenVid = vid; hiddenPid = pid;
            wheelHasBase = false;   // repouso dos pedais volta a ser lido
            if (vid >= 0)
            {
                hiddenName = string.IsNullOrEmpty(name) ? "Wheel" : name;
                foreach (Mapping m in Mappings) if (m.DeviceId == WheelId) m.DeviceName = hiddenName;
                AdoptWheelMappings();
                importedStamp = DateTime.MinValue;   // volante (novo): importar outra vez
            }
        }

        public bool HasHiddenWheel { get { return hiddenVid >= 0; } }

        // 0.17.2: atribuicoes feitas a mao no volante quando ele estava visivel (ou com "outros comandos") ficavam
        // gravadas com o ID do DirectInput dele. Com o volante escondido esse caminho e ignorado (para nao ler
        // duas vezes), e os botoes so funcionavam com "traduzir outros comandos" ligado (relato de um T248).
        // Passam a pertencer ao volante escondido.
        private void AdoptWheelMappings()
        {
            int moved = 0;
            foreach (Joy j in joys)
            {
                if (j.Vid != hiddenVid || j.Pid != hiddenPid) continue;
                foreach (Mapping m in Mappings)
                {
                    if (m.DeviceId != j.Id) continue;
                    bool taken = Mappings.Exists(delegate(Mapping x) { return x.DeviceId == WheelId && x.Kind == m.Kind && x.Index == m.Index && x.Sign == m.Sign; });
                    if (taken) continue;
                    m.DeviceId = WheelId; m.DeviceName = hiddenName; moved++;
                }
                Mappings.RemoveAll(delegate(Mapping x) { return x.DeviceId == j.Id; });   // duplicados de botoes ja atribuidos
            }
            if (moved > 0) { Save(); log("Wheel buttons: " + moved + " bindings set up by hand on " + hiddenName + " now work with the wheel hidden."); }
        }

        // Puro (testado): comandos com atribuicoes no inputBinding.xml do FS25, "VVVV:PPPP" -> numero de atribuicoes.
        // Os que nao seguem o formato "<n>_VVVV-PPPP" ficam como "?<inicio do id>".
        internal static Dictionary<string, int> BindingDevices(string xml)
        {
            Dictionary<string, int> res = new Dictionary<string, int>();
            foreach (Match bm in new Regex("<binding device=\"([^\"]+)\"").Matches(xml ?? ""))
            {
                string dev = bm.Groups[1].Value;
                if (dev == "KB_MOUSE_DEFAULT") continue;
                int v, p;
                string key = ParsePadDevice(dev, out v, out p) ? v.ToString("X4") + ":" + p.ToString("X4") : "?" + (dev.Length > 24 ? dev.Substring(0, 24) : dev);
                int n; res.TryGetValue(key, out n); res[key] = n + 1;
            }
            return res;
        }

        // Puro (testado): se o FS25 gravou o volante com outro ID de produto (o mesmo volante pode mudar de PID com o
        // modo PC/consola ou o firmware), aceita-se um comando do mesmo fabricante que nao esteja ligado como outro
        // comando. So se houver exatamente um; senao nao se adivinha. Devolve o PID ou -1.
        internal static int FallbackPid(Dictionary<string, int> devices, int vid, int pid, ICollection<string> connectedOthers)
        {
            int found = -1, count = 0;
            string pre = vid.ToString("X4") + ":";
            foreach (string k in devices.Keys)
            {
                if (!k.StartsWith(pre) || k == pre + pid.ToString("X4") || connectedOthers.Contains(k)) continue;
                found = int.Parse(k.Substring(5), System.Globalization.NumberStyles.HexNumber); count++;
            }
            return count == 1 ? found : -1;
        }

        // Importa sozinho quando o volante aparece e quando o jogador muda as atribuicoes no FS25.
        public void AutoImport(double nowMs)
        {
            if (hiddenVid < 0 || nowMs < nextCheckMs) return;
            nextCheckMs = nowMs + 2000;
            string file;
            try { file = Path.Combine(GameEdition.ProfileDir(), "inputBinding.xml"); } catch { return; }
            DateTime stamp;
            try { if (!File.Exists(file)) return; stamp = File.GetLastWriteTimeUtc(file); } catch { return; }
            bool gameOn = GameRunning();
            if (stamp == importedStamp && !(pendingKeys && MayWriteKeys(WriteFreeKeys, gameOn))) return;
            if (MayWriteKeys(WriteFreeKeys, gameOn))
            {
                // com o jogo fechado: as acoes do volante sem tecla recebem uma tecla livre (o FS25 regrava o
                // ficheiro ao sair, por isso so se escreve com ele fechado; le-o de novo ao arrancar)
                try { AddFreeKeysToFile(file); } catch (Exception ex) { log("Wheel buttons: could not add keys - " + ex.Message); }
                pendingKeys = false;
                try { stamp = File.GetLastWriteTimeUtc(file); } catch { }
            }
            importedStamp = stamp;
            ImportFromGame();
        }

        private bool pendingKeys;
        // 0.19.2: only when the player turned it on (Settings.AddKeysToGameFile). Otherwise the app only READS the file.
        public bool WriteFreeKeys;

        // Pure (tested): may AutoImport write keys into inputBinding.xml now?
        internal static bool MayWriteKeys(bool optedIn, bool gameRunning) { return optedIn && !gameRunning; }

        public static bool GameRunning()
        {
            try { return System.Diagnostics.Process.GetProcessesByName("FarmingSimulator2025Game").Length > 0; }
            catch { return false; }
        }

        // Volta a importar ja (fim do modo "configurar botoes do volante no FS25").
        public void ForceImport() { importedStamp = DateTime.MinValue; nextCheckMs = 0; }

        private void AddFreeKeysToFile(string file)
        {
            byte[] raw = File.ReadAllBytes(file);
            bool bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            string xml = new UTF8Encoding(false).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0));
            List<string> added = new List<string>();
            string nx = AddFreeKeys(xml, hiddenVid, hiddenPid, added);
            if (added.Count == 0) return;
            // o FS25 repoe o ficheiro de origem se o achar estragado (a pessoa perdia tudo): so gravar XML valido
            try { new System.Xml.XmlDocument().LoadXml(nx); }
            catch (Exception ex) { log("Wheel buttons: keys NOT added, the result would not be valid XML (" + ex.Message + "). Nothing was changed."); return; }
            string bak = file + ".realffb-backup";
            if (!File.Exists(bak)) File.Copy(file, bak);   // a copia do ficheiro original da pessoa, uma vez
            File.Copy(file, file + ".realffb-last", true);
            byte[] body = new UTF8Encoding(false).GetBytes(nx);
            using (FileStream fs = new FileStream(file, FileMode.Create, FileAccess.Write))
            {
                if (bom) fs.Write(new byte[] { 0xEF, 0xBB, 0xBF }, 0, 3);
                fs.Write(body, 0, body.Length);
            }
            log("Wheel buttons: " + added.Count + " actions on the wheel had no keyboard key; a free key was added to each (nothing else changed, backup: " + Path.GetFileName(bak) + "):");
            foreach (string a in added) log("  " + a);
        }

        // Candidatas, por ordem: teclas que quase ninguem usa no FS25. So se usa uma que nao aparece em
        // NENHUMA acao do ficheiro (nem sozinha, nem em combinacao), por isso nao pode criar conflitos.
        private static readonly string[] FreeBase = {
            "KEY_KP_0", "KEY_KP_1", "KEY_KP_2", "KEY_KP_3", "KEY_KP_4", "KEY_KP_5", "KEY_KP_6", "KEY_KP_7", "KEY_KP_8", "KEY_KP_9",
            "KEY_KP_multiply", "KEY_KP_divide", "KEY_KP_minus", "KEY_KP_plus",
            "KEY_f5", "KEY_f6", "KEY_f7", "KEY_f8", "KEY_f9", "KEY_f10", "KEY_f11", "KEY_f12",
            "KEY_insert", "KEY_home", "KEY_end", "KEY_pageup", "KEY_pagedown" };   // so nomes confirmados no FS25
        private static readonly string[] FreeMods = { "", "KEY_lctrl ", "KEY_lalt ", "KEY_lshift " };

        // 0.17.2: identificador de comando do FS25 = "<n>_VVVV-PPPP...". Ate a 0.17.1 so se aceitava "0_" (o unico
        // visto na CSL DD do autor); com varios comandos ligados o numero pode ser outro, e entao nenhum botao
        // do volante era importado (relato de um G920 no GitHub). Aceita qualquer numero.
        private static readonly Regex PadIdRx = new Regex("^(\\d{1,3})_([0-9A-Fa-f]{4})-([0-9A-Fa-f]{4})");
        internal static bool ParsePadDevice(string dev, out int vid, out int pid)
        {
            vid = pid = -1;
            Match m = PadIdRx.Match(dev ?? "");
            if (!m.Success) return false;
            vid = int.Parse(m.Groups[2].Value, System.Globalization.NumberStyles.HexNumber);
            pid = int.Parse(m.Groups[3].Value, System.Globalization.NumberStyles.HexNumber);
            return true;
        }

        // Puro (testado): acrescenta uma tecla livre as acoes ligadas a um botao do volante escondido que nao
        // tem nenhuma tecla. Nao mexe em mais nada do ficheiro.
        internal static string AddFreeKeys(string xml, int vid, int pid, List<string> added)
        {
            Regex actRx = new Regex("<actionBinding action=\"([^\"]+)\">(.*?)</actionBinding>", RegexOptions.Singleline);
            Regex kbRx = new Regex("<binding device=\"KB_MOUSE_DEFAULT\" input=\"([^\"]*)\"[^>]*>");
            Regex padRx = new Regex("<binding device=\"(\\d{1,3}_[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}[^\"]*)\" input=\"(?:BUTTON|HALF_AXIS)_\\d+\" axisComponent=\"([+-])\"");
            // teclas ja usadas em todo o ficheiro
            HashSet<string> usedCombo = new HashSet<string>(), usedKey = new HashSet<string>();
            string template = null;
            foreach (Match k in kbRx.Matches(xml))
            {
                string inp = k.Groups[1].Value.Trim();
                if (inp.Length == 0) continue;
                if (template == null) template = k.Value;
                usedCombo.Add(inp);
                foreach (string part in inp.Split(' ')) usedKey.Add(part);
            }
            if (template == null) return xml;   // sem nenhuma tecla de exemplo no ficheiro: nao arriscar o formato
            StringBuilder sb = new StringBuilder();
            int last = 0;
            foreach (Match am in actRx.Matches(xml))
            {
                string inner = am.Groups[2].Value, comp = null;
                foreach (Match pm in padRx.Matches(inner))
                {
                    int pv, pp;
                    if (ParsePadDevice(pm.Groups[1].Value, out pv, out pp) && pv == vid && pp == pid) { comp = pm.Groups[2].Value; break; }
                }
                if (comp == null) continue;
                bool hasKey = false;
                foreach (Match k in kbRx.Matches(inner)) if (k.Groups[1].Value.Trim().StartsWith("KEY_")) hasKey = true;
                if (hasKey) continue;
                string key = PickFree(usedCombo, usedKey);
                if (key == null) break;   // sem teclas livres (muito improvavel)
                usedCombo.Add(key); foreach (string part in key.Split(' ')) if (!IsModifier(part)) usedKey.Add(part);
                string newInner;
                Match empty = Regex.Match(inner, "<binding device=\"KB_MOUSE_DEFAULT\" input=\"\"[^>]*>");
                if (empty.Success)
                {
                    string filled = empty.Value.Replace("input=\"\"", "input=\"" + key + "\"");
                    filled = Regex.Replace(filled, "axisComponent=\"[+-]\"", "axisComponent=\"" + comp + "\"");
                    newInner = inner.Substring(0, empty.Index) + filled + inner.Substring(empty.Index + empty.Length);
                }
                else
                {
                    string nb = Regex.Replace(template, "input=\"[^\"]*\"", "input=\"" + key + "\"");
                    nb = Regex.Replace(nb, "axisComponent=\"[+-]\"", "axisComponent=\"" + comp + "\"");
                    // entra antes do espaco final, com a mesma separacao da ultima <binding> (o XML fica igual ao do jogo)
                    int end = inner.Length;
                    while (end > 0 && char.IsWhiteSpace(inner[end - 1])) end--;
                    int lb = inner.LastIndexOf("<binding");
                    int ws = lb;
                    while (ws > 0 && char.IsWhiteSpace(inner[ws - 1])) ws--;
                    string sep = lb >= 0 ? inner.Substring(ws, lb - ws) : "";
                    newInner = inner.Substring(0, end) + sep + nb + inner.Substring(end);
                }
                Group g = am.Groups[2];
                sb.Append(xml, last, g.Index - last);
                sb.Append(newInner);
                last = g.Index + g.Length;
                added.Add(am.Groups[1].Value + " -> " + key.Replace("KEY_", "").Replace(" ", "+"));
            }
            if (added.Count == 0) return xml;
            sb.Append(xml, last, xml.Length - last);
            return sb.ToString();
        }

        private static bool IsModifier(string k) { return k == "KEY_lctrl" || k == "KEY_lalt" || k == "KEY_lshift" || k == "KEY_rctrl" || k == "KEY_ralt" || k == "KEY_rshift"; }

        private static string PickFree(HashSet<string> usedCombo, HashSet<string> usedKey)
        {
            foreach (string mod in FreeMods)
                foreach (string b in FreeBase)
                {
                    if (usedKey.Contains(b)) continue;   // a tecla base nao pode aparecer em lado nenhum
                    string c = (mod + b).Trim();
                    if (!usedCombo.Contains(c)) return c;
                }
            return null;
        }

        private IntPtr Alloc(int n)
        {
            IntPtr p = Marshal.AllocHGlobal(n);
            for (int i = 0; i < n; i++) Marshal.WriteByte(p, i, 0);
            allocs.Add(p);
            return p;
        }

        public void Open(IntPtr hwnd)
        {
            Guid[] ag = {
                new Guid("A36D02E0-C9F3-11CF-BFC7-444553540000"), new Guid("A36D02E1-C9F3-11CF-BFC7-444553540000"),
                new Guid("A36D02E2-C9F3-11CF-BFC7-444553540000"), new Guid("A36D02F4-C9F3-11CF-BFC7-444553540000"),
                new Guid("A36D02F5-C9F3-11CF-BFC7-444553540000"), new Guid("A36D02E3-C9F3-11CF-BFC7-444553540000"),
                new Guid("A36D02E4-C9F3-11CF-BFC7-444553540000"), new Guid("A36D02E4-C9F3-11CF-BFC7-444553540000") };
            int objs = Axes + Buttons;
            IntPtr odf = Alloc(24 * objs);
            for (int i = 0; i < Axes; i++)
            {
                IntPtr g = Alloc(16); Marshal.StructureToPtr(ag[i], g, false);
                Marshal.WriteIntPtr(odf, i * 24, g);
                Marshal.WriteInt32(odf, i * 24 + 8, i * 4);
                Marshal.WriteInt32(odf, i * 24 + 12, unchecked((int)0x80FFFF03));
            }
            for (int j = 0; j < Buttons; j++)
            {
                int k = Axes + j;
                Marshal.WriteIntPtr(odf, k * 24, IntPtr.Zero);
                Marshal.WriteInt32(odf, k * 24 + 8, Axes * 4 + j);
                Marshal.WriteInt32(odf, k * 24 + 12, unchecked((int)0x80FFFF0C));
            }
            format = Alloc(32);
            Marshal.WriteInt32(format, 0, 32); Marshal.WriteInt32(format, 4, 24);
            Marshal.WriteInt32(format, 8, 1); Marshal.WriteInt32(format, 12, Size);
            Marshal.WriteInt32(format, 16, objs); Marshal.WriteIntPtr(format, 24, odf);
            buf = Alloc(Size);

            Guid iid = DI.IID_IDirectInput8W;
            if (DI.DirectInput8Create(DI.GetModuleHandle(null), 0x0800, ref iid, out di, IntPtr.Zero) < 0 || di == null) { log("Controllers: DirectInput failed."); return; }
            List<DIDEVICEINSTANCEW> list = new List<DIDEVICEINSTANCEW>();
            EnumDevicesCallback cb = delegate(IntPtr p, IntPtr r)
            {
                list.Add((DIDEVICEINSTANCEW)Marshal.PtrToStructure(p, typeof(DIDEVICEINSTANCEW))); return 1;
            };
            di.EnumDevices(DI.DI8DEVCLASS_GAMECTRL, cb, IntPtr.Zero, DI.DIEDFL_ATTACHEDONLY);
            GC.KeepAlive(cb);
            foreach (DIDEVICEINSTANCEW d in list)
            {
                uint d1 = BitConverter.ToUInt32(d.guidProduct.ToByteArray(), 0);
                int vid = (int)(d1 & 0xFFFF), pid = (int)(d1 >> 16);
                if (vid == 0x0EB7) continue;   // a Fanatec e lida pela saida de FFB
                Guid g = d.guidInstance;
                IDirectInputDevice8W dev;
                if (di.CreateDevice(ref g, out dev, IntPtr.Zero) < 0 || dev == null) continue;
                if (dev.SetDataFormat(format) < 0) continue;
                SetRange(dev);
                dev.SetCooperativeLevel(hwnd, 0x2 | 0x8);   // NONEXCLUSIVE | BACKGROUND
                dev.Acquire();
                Joy j = new Joy();
                j.Id = d.guidInstance.ToString(); j.Name = d.tszProductName.Trim(); j.Dev = dev; j.Vid = vid; j.Pid = pid;
                joys.Add(j);
                log(string.Format("Controllers: connected {0} (VID {1:X4} PID {2:X4})", j.Name, vid, pid));
            }
            Load();
            if (hiddenVid >= 0) AdoptWheelMappings();
        }

        private static void SetRange(IDirectInputDevice8W dev)
        {
            IntPtr p = Marshal.AllocHGlobal(24);
            try
            {
                Marshal.WriteInt32(p, 0, 24); Marshal.WriteInt32(p, 4, 16);
                Marshal.WriteInt32(p, 8, 0); Marshal.WriteInt32(p, 12, 0);
                Marshal.WriteInt32(p, 16, -10000); Marshal.WriteInt32(p, 20, 10000);
                dev.SetProperty(new IntPtr(4), p);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        // ------------------------------------------------------------------ leitura
        public void Poll(bool[] wheelButtons, bool others) { Poll(wheelButtons, null, null, others); }

        // 0.17.2: D-pad (POV) nos botoes virtuais PovBase..PovBase+3 e eixos do volante (pedais/patilhas analogicas
        // ligados a acoes no FS25 como HALF_AXIS_n).
        public void Poll(bool[] wheelButtons, bool[] wheelPov, int[] wheelAxes, bool others)
        {
            if (!GameInFront())
            {
                foreach (Mapping m in Mappings) if (m.Down) { Press(m.Vks, false); m.Down = false; }
                return;
            }
            if (wheelButtons != null && SuppressWheel && wheelKeysDown) { ReleaseWheel(true); wheelKeysDown = false; }
            // wheel input gone (setup mode, wheel unplugged, FS25 still holds it): its held keys are released once
            if (wheelButtons == null && wheelKeysDown) { ReleaseWheel(false); wheelKeysDown = false; }
            if (wheelButtons != null)
            {
                wheelKeysDown = !SuppressWheel;
                for (int i = 0; i < Buttons; i++) wheelNow[i] = i < wheelButtons.Length && wheelButtons[i];
                if (wheelPov != null) for (int d = 0; d < 4 && d < wheelPov.Length; d++) wheelNow[PovBase + d] = wheelPov[d];
                int[] ax = null;
                if (wheelAxes != null)
                {
                    for (int i = 0; i < Axes && i < wheelAxes.Length; i++) wheelAxis[i] = wheelAxes[i];
                    if (!wheelHasBase) { Array.Copy(wheelAxis, wheelBase, Axes); wheelHasBase = true; }
                    ax = wheelAxis;
                }
                Apply(WheelId, hiddenName, wheelNow, ax, wheelBase);
            }
            if (!others) return;
            foreach (Joy j in joys)
            {
                if (j.Vid == hiddenVid && j.Pid == hiddenPid) continue;   // ja lido acima (nao contar duas vezes)
                j.Dev.Poll();
                if (j.Dev.GetDeviceState(Size, buf) < 0) { j.Dev.Acquire(); continue; }
                for (int i = 0; i < Axes; i++) j.Axis[i] = Marshal.ReadInt32(buf, i * 4);
                for (int i = 0; i < Buttons; i++) j.Now[i] = (Marshal.ReadByte(buf, Axes * 4 + i) & 0x80) != 0;
                if (!j.HasBase) { Array.Copy(j.Axis, j.Base, Axes); j.HasBase = true; }
                Apply(j.Id, j.Name, j.Now, j.Axis, j.Base);
            }
        }

        private readonly Dictionary<string, bool[]> lastButtons = new Dictionary<string, bool[]>();

        internal static readonly HashSet<string> BridgeActions = new HashSet<string> { "AXIS_ACCELERATE_VEHICLE", "AXIS_BRAKE_VEHICLE", "AXIS_MOVE_SIDE_VEHICLE", "AXIS_CLUTCH_VEHICLE" };

        // Keys are only pressed while FS25 is the window in front: a wheel button must never type into a browser or
        // click this app's own buttons. Checked at most every 250 ms.
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr h, int flags, System.Text.StringBuilder name, ref int size);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private static int frontCheckMs = -100000;
        private static bool frontIsGame;

        // Folder of the game chosen at install (GameEdition), used to recognise the game's own executables.
        public static string GameDirHint;

        // Puro (testado). Is this executable FS25? The game's processes are FarmingSimulator2025.exe (launcher) and
        // FarmingSimulator2025Game.exe (Steam, GIANTS, Epic; the Microsoft Store copy lives under WindowsApps with the same
        // names as far as known - not verified on a Store install). Also accepted: any exe inside the game folder.
        internal static bool IsGameImage(string path, string gameDir)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string file = System.IO.Path.GetFileNameWithoutExtension(path) ?? "";
            if (file.Equals("FarmingSimulator2025Game", StringComparison.OrdinalIgnoreCase) || file.Equals("FarmingSimulator2025", StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(gameDir))
            {
                string d = gameDir.TrimEnd('\\', '/') + "\\";
                if (path.StartsWith(d, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Full path of the foreground window's process; null when unknown (then: no new presses).
        private static string ForegroundImage()
        {
            try
            {
                int pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                if (pid <= 0) return null;
                IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (h == IntPtr.Zero) return null;
                try
                {
                    System.Text.StringBuilder sb = new System.Text.StringBuilder(1024); int n = sb.Capacity;
                    return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
                }
                finally { CloseHandle(h); }
            }
            catch { return null; }
        }

        // Cached (250 ms) - used to release held keys when the game loses focus.
        public static bool GameInFront()
        {
            int now = Environment.TickCount;
            if (unchecked(now - frontCheckMs) < 250) return frontIsGame;
            return GameInFrontNow();
        }

        // Uncached - used right before every new key press. In doubt (no path), false.
        public static bool GameInFrontNow()
        {
            frontCheckMs = Environment.TickCount;
            frontIsGame = IsGameImage(ForegroundImage(), GameDirHint);
            return frontIsGame;
        }

        // 0.18 (experimental Input Router): true = the hidden wheel is not translated to keys here.
        public bool SuppressWheel;
        private bool wheelKeysDown;

        // true if any key of the hidden wheel's mappings is held right now (the app only switches paths when idle)
        public bool WheelKeyHeld { get { foreach (Mapping m in Mappings) if (m.DeviceId == WheelId && m.Down && m.Action.Length > 0) return true; return false; } }

        private void ReleaseWheel(bool importedOnly)
        {
            foreach (Mapping m in Mappings)
                if (m.DeviceId == WheelId && m.Down && (!importedOnly || m.Action.Length > 0)) { Press(m.Vks, false); m.Down = false; }
        }

        // physical keys (ButtonNames format) of the hidden wheel's buttons set up by hand in the app
        public List<string> ManualWheelKeys()
        {
            List<string> k = new List<string>();
            foreach (Mapping m in Mappings)
            {
                if (m.DeviceId != WheelId || m.Action.Length > 0) continue;
                if (m.Kind == 0) k.Add(m.Index >= PovBase ? "P" + (m.Index - PovBase) : "B" + m.Index);
                else k.Add("A" + m.Index);
            }
            return k;
        }

        private void Apply(string id, string name, bool[] now, int[] axis, int[] bas)
        {
            bool[] prev;
            if (!lastButtons.TryGetValue(id, out prev)) { prev = new bool[Buttons]; lastButtons[id] = prev; }
            if (LearnState == 1)
                for (int b = 0; b < Buttons; b++)
                    if (now[b] && !prev[b])
                    {
                        learnDev = id; learnName = name; learnButton = b; LearnState = 2;
                        log("Button " + (b + 1) + " of " + name + ". Now press the KEY (Esc cancels).");
                        break;
                    }
            Array.Copy(now, prev, Buttons);

            foreach (Mapping m in Mappings)
            {
                if (m.DeviceId != id) continue;
                // 0.18: with the Input Router, actions that came from FS25's bindings go through the game; buttons the
                // player set up by hand in the app keep their key
                if (SuppressWheel && id == WheelId && m.Action.Length > 0) continue;
                bool want;
                if (m.Kind == 0) want = (m.Index < Buttons && now[m.Index]) || (m.Alt >= 0 && m.Alt < Buttons && now[m.Alt]);
                else
                {
                    if (axis == null || m.Index >= Axes) continue;
                    int dv = m.Sign == 0 ? Math.Abs(axis[m.Index] - bas[m.Index]) : (axis[m.Index] - bas[m.Index]) * m.Sign;   // 0 = pedal: qualquer sentido a partir do repouso
                    want = m.Down ? dv > 3500 : dv > 5000;   // histerese
                }
                // a NEW press is only sent after checking, right now, that FS25 is in front (no cache); releases always go
                if (want && !m.Down && !GameInFrontNow()) continue;
                if (want != m.Down) { Press(m.Vks, want); m.Down = want; }
            }
        }

        // ------------------------------------------------------------------ teclado
        private static readonly int[] Extended = { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x6F, 0xA3, 0xA5, 0x5B, 0x5C, 0x5D };

        private void Press(int[] vks, bool down)
        {
            if (down) { for (int i = 0; i < vks.Length; i++) Key(vks[i], true); }
            else { for (int i = vks.Length - 1; i >= 0; i--) Key(vks[i], false); }
        }

        // Contagem por tecla: dois botoes que partilhem uma tecla (ex.: Shift) nao a largam um ao outro.
        private void Key(int vk, bool down)
        {
            int n;
            keyRefs.TryGetValue(vk, out n);
            if (down) { keyRefs[vk] = n + 1; if (n > 0) return; }
            else { if (n <= 0) return; keyRefs[vk] = n - 1; if (n > 1) return; }
            INPUT[] inp = new INPUT[1];
            inp[0].type = 1;
            inp[0].wScan = (ushort)MapVirtualKey((uint)vk, 0);
            uint flags = 0x0008;
            if (Array.IndexOf(Extended, vk) >= 0) flags |= 0x0001;
            if (!down) flags |= 0x0002;
            inp[0].dwFlags = flags;
            SendInput(1, inp, 40);
        }

        public void ReleaseAll()
        {
            foreach (Mapping m in Mappings) if (m.Down) { Press(m.Vks, false); m.Down = false; }
        }

        // ------------------------------------------------------------------ atribuicao manual
        public void StartLearn() { LearnState = 1; log("Press the controller button you want to set up..."); }
        public void CancelLearn() { if (LearnState != 0) log("Setup cancelled."); LearnState = 0; }

        public void LearnKey(Keys key)
        {
            if (LearnState != 2) return;
            Mappings.RemoveAll(delegate(Mapping x) { return x.DeviceId == learnDev && x.Kind == 0 && x.Index == learnButton; });
            Mapping m = new Mapping();
            m.DeviceId = learnDev; m.DeviceName = learnName; m.Kind = 0; m.Index = learnButton; m.Vks = new int[] { (int)key };
            Mappings.Add(m);
            LearnState = 0;
            Save();
            log("Saved: " + m);
        }

        public void Remove(Mapping m)
        {
            if (m == null) return;
            if (m.Down) Press(m.Vks, false);
            Mappings.Remove(m);
            Save();
        }

        // ------------------------------------------------------------------ importar do FS25
        private static int KeyToVk(string k)
        {
            if (!k.StartsWith("KEY_")) return 0;
            string n = k.Substring(4);
            if (n.Length == 1 && n[0] >= 'a' && n[0] <= 'z') return 0x41 + (n[0] - 'a');
            if (n.Length == 1 && n[0] >= '0' && n[0] <= '9') return 0x30 + (n[0] - '0');
            if (n.StartsWith("KP_") && n.Length == 4 && char.IsDigit(n[3])) return 0x60 + (n[3] - '0');
            if (n.Length >= 2 && n[0] == 'f' && char.IsDigit(n[1])) { int fn; if (int.TryParse(n.Substring(1), out fn) && fn >= 1 && fn <= 24) return 0x6F + fn; }
            switch (n)
            {
                case "space": return 0x20; case "return": return 0x0D; case "tab": return 0x09; case "backspace": return 0x08;
                case "esc": return 0x1B; case "lshift": return 0xA0; case "rshift": return 0xA1; case "lctrl": return 0xA2;
                case "rctrl": return 0xA3; case "lalt": return 0xA4; case "ralt": return 0xA5; case "up": return 0x26;
                case "down": return 0x28; case "left": return 0x25; case "right": return 0x27; case "insert": return 0x2D;
                case "delete": return 0x2E; case "home": return 0x24; case "end": return 0x23; case "pageup": return 0x21;
                case "pagedown": return 0x22; case "comma": return 0xBC; case "period": return 0xBE; case "minus": return 0xBD;
                case "plus": return 0xBB; case "slash": return 0xBF; case "backslash": return 0xDC; case "pause": return 0x13;
                case "print": return 0x2C; case "KP_plus": return 0x6B; case "KP_minus": return 0x6D; case "KP_multiply": return 0x6A;
                case "KP_divide": return 0x6F; case "KP_period": return 0x6E; case "KP_enter": return 0x0D;
            }
            return 0;
        }

        private static int[] Keys2Vks(string input)
        {
            string[] parts = input.Split(' ');
            List<int> v = new List<int>();
            foreach (string p in parts) { int k = KeyToVk(p); if (k == 0) return null; v.Add(k); }
            return v.ToArray();
        }

        public void ImportFromGame()
        {
            string file = Path.Combine(GameEdition.ProfileDir(), "inputBinding.xml");
            if (!File.Exists(file)) { log("Import: not found " + file); return; }
            if (hiddenVid < 0) { log("Import: the wheel is not open yet (or is not hidden from FS25), nothing to import."); return; }
            string xml;
            try { xml = File.ReadAllText(file); } catch (Exception ex) { log("Import: could not read " + file + " - " + ex.Message); return; }
            List<string> missing = new List<string>();
            int others;
            Fs25DeviceMap map = null;
            try { map = Fs25DeviceMap.Find(GameEdition.ProfileDir(), hiddenVid, hiddenPid, log); } catch { }
            if (map == null) log("Wheel buttons: FS25 has no device file for this wheel; its buttons are numbered as Windows reports them.");
            List<Mapping> made = BuildFromBindings(xml, hiddenVid, hiddenPid, hiddenName, missing, out others, map);
            Dictionary<string, int> devs = BindingDevices(xml);
            StringBuilder dl = new StringBuilder();
            foreach (KeyValuePair<string, int> kv in devs) dl.Append(dl.Length > 0 ? ", " : "").Append(kv.Key).Append(" (").Append(kv.Value).Append(")");
            log("Wheel buttons: FS25's controls file has bindings for " + (dl.Length > 0 ? dl.ToString() : "no controllers") +
                "; the hidden wheel is " + hiddenVid.ToString("X4") + ":" + hiddenPid.ToString("X4") + ".");
            if (made.Count == 0 && missing.Count == 0)
            {
                List<string> conn = new List<string>();
                foreach (Joy j in joys) if (j.Vid != hiddenVid || j.Pid != hiddenPid) conn.Add(j.Vid.ToString("X4") + ":" + j.Pid.ToString("X4"));
                int alt = FallbackPid(devs, hiddenVid, hiddenPid, conn);
                if (alt >= 0)
                {
                    log("Wheel buttons: no bindings under the wheel's own ID; using the ones FS25 saved for " + hiddenVid.ToString("X4") + ":" + alt.ToString("X4") + " (same maker, not connected as another controller).");
                    Fs25DeviceMap map2 = null;
                    try { map2 = Fs25DeviceMap.Find(GameEdition.ProfileDir(), hiddenVid, alt, log); } catch { }
                    made = BuildFromBindings(xml, hiddenVid, alt, hiddenName, missing, out others, map2 ?? map);
                }
            }
            // 0.17.2: se o ficheiro deixou de ter QUALQUER atribuicao deste volante (ex.: o FS25 regravou-o com o
            // volante escondido) mas ja havia botoes importados, mantem-se o que havia em vez de apagar tudo.
            bool hadImported = Mappings.Exists(delegate(Mapping x) { return x.Action.Length > 0; });
            if (made.Count == 0 && missing.Count == 0 && hadImported)
            {
                log("Wheel buttons: inputBinding.xml has no bindings for " + hiddenName + " any more; keeping the " +
                    Mappings.FindAll(delegate(Mapping x) { return x.Action.Length > 0; }).Count + " imported before.");
                return;
            }
            ReleaseAll();
            Mappings.RemoveAll(delegate(Mapping x) { return x.Action.Length > 0; });   // as manuais ficam
            // um botao do volante que o jogador ja atribuiu a mao fica como ele quis (nao carregar duas teclas)
            made.RemoveAll(delegate(Mapping n)
            {
                foreach (Mapping x in Mappings) if (x.DeviceId == WheelId && x.Kind == 0 && x.Index == n.Index) return true;
                return false;
            });
            foreach (Mapping n in made) if (n.Alt >= 0 && Mappings.Exists(delegate(Mapping x) { return x.DeviceId == WheelId && x.Kind == 0 && x.Index == n.Alt; })) n.Alt = -1;
            Mappings.AddRange(made);
            Save();
            log(string.Format("Wheel buttons: {0} bindings from FS25 for {1}. {2} with no keyboard key in FS25. Other controllers ({3} bindings) are used by the game directly.",
                made.Count, hiddenName, missing.Count, others));
            if (missing.Count > 0 && GameRunning())
            {
                pendingKeys = true;
                log("  " + missing.Count + " wheel actions have no keyboard key in FS25. A free key will be added to them automatically next time FS25 is closed:");
            }
            foreach (string s in missing) log("    " + s);
        }

        // Puro (testado no FfbTests): atribuicoes do volante escondido a partir do inputBinding.xml.
        internal static List<Mapping> BuildFromBindings(string xml, int vid, int pid, string wheelName, List<string> missing, out int others)
        {
            return BuildFromBindings(xml, vid, pid, wheelName, missing, out others, null);
        }

        // 0.17.2: com o mapa do FS25 para este comando (Fs25DeviceMap), BUTTON_n e HALF_AXIS_n sao traduzidos para o
        // botao/eixo real; sem mapa, BUTTON_n = botao real n-1 (como antes).
        internal static List<Mapping> BuildFromBindings(string xml, int vid, int pid, string wheelName, List<string> missing, out int others, Fs25DeviceMap map)
        {
            Regex actRx = new Regex("<actionBinding action=\"([^\"]+)\">(.*?)</actionBinding>", RegexOptions.Singleline);
            Regex bRx = new Regex("<binding device=\"([^\"]+)\" input=\"([^\"]+)\" axisComponent=\"([+-])\"");
            Regex btnRx = new Regex("^BUTTON_(\\d+)$"), halfRx = new Regex("^HALF_AXIS_(\\d+)$");
            List<Mapping> res = new List<Mapping>();
            others = 0;
            foreach (Match am in actRx.Matches(xml))
            {
                string action = am.Groups[1].Value;
                List<string[]> kb = new List<string[]>(), pads = new List<string[]>();
                foreach (Match bm in bRx.Matches(am.Groups[2].Value))
                {
                    string dev = bm.Groups[1].Value, inp = bm.Groups[2].Value, comp = bm.Groups[3].Value;
                    if (dev == "KB_MOUSE_DEFAULT") { if (inp.StartsWith("KEY_")) kb.Add(new string[] { inp, comp }); }
                    else { int dv, dp; if (ParsePadDevice(dev, out dv, out dp)) pads.Add(new string[] { dev, inp, comp }); }
                }
                // driving controls go through the mod's bridge, never as keys (ByFe: the brake pedal pressed the brake's
                // key in any window - the browser scrolled, the app's buttons were clicked)
                if (BridgeActions.Contains(action)) continue;
                foreach (string[] pb in pads)
                {
                    int v, p;
                    if (!ParsePadDevice(pb[0], out v, out p)) continue;
                    if (v != vid || p != pid) { others++; continue; }   // o jogo ve este comando: nao traduzir
                    Match mb = btnRx.Match(pb[1]), mh = halfRx.Match(pb[1]);
                    int kind = 0, index, sign = 1, second = -1;
                    if (mb.Success)
                    {
                        int logical = int.Parse(mb.Groups[1].Value) - 1;   // FS25: BUTTON_1 = logico 0
                        int phys, pov;
                        if (map == null) index = logical;
                        else if (map.ButtonPov.TryGetValue(logical, out pov))
                        {
                            index = PovBase + pov;
                            // 0.19.2 (#13): arrows that are ordinary buttons in Windows (MOZA rims)
                            if (!map.PovButton.TryGetValue(logical, out second) || map.ButtonPhysical.ContainsValue(second)) second = -1;
                        }
                        else if (map.ButtonPhysical.TryGetValue(logical, out phys)) index = phys;
                        else { missing.Add(action + " (" + wheelName + " " + pb[1] + ": not in FS25's file for this wheel)"); continue; }
                    }
                    else if (mh.Success)
                    {
                        // pedal/patilha analogica usada como botao (ex.: embraiagem -> mudar de sentido)
                        int logical = 9 + int.Parse(mh.Groups[1].Value), ax;   // FS25: HALF_AXIS_n = axis 10+n (logical 9+n)
                        int known = -1;
                        foreach (KeyValuePair<string, string> kp in ButtonLearner.KnownPairs(vid, pid))
                            if (kp.Value == pb[1] && kp.Key.StartsWith("A")) int.TryParse(kp.Key.Substring(1), out known);
                        if (known >= 0) index = known;   // seen on the real wheel (the file's axis names are not Windows')
                        else if (map != null && map.AxisPhysical.TryGetValue(logical, out ax)) index = ax;
                        else if (map == null) index = logical;
                        else { missing.Add(action + " (" + wheelName + " " + pb[1] + ": not in FS25's file for this wheel)"); continue; }
                        if (index < 0 || index >= Axes) continue;
                        kind = 1; sign = 0;
                    }
                    else continue;   // direcao e pedais normais vao pela ponte do mod
                    int[] vks = null;
                    foreach (string[] k in kb) if (k[1] == pb[2]) { vks = Keys2Vks(k[0]); if (vks != null) break; }
                    if (vks == null) { missing.Add(action + " (" + wheelName + " " + pb[1] + ")"); continue; }
                    bool dup = false;
                    foreach (Mapping x in res) if (x.Kind == kind && x.Index == index && x.Action == action) dup = true;
                    if (dup) continue;
                    Mapping m = new Mapping();
                    m.DeviceId = WheelId; m.DeviceName = wheelName; m.Kind = kind; m.Index = index; m.Sign = sign; m.Vks = vks; m.Action = action; m.Alt = second;
                    res.Add(m);
                }
            }
            return res;
        }

        // ------------------------------------------------------------------ ficheiro
        private void Save()
        {
            StringBuilder sb = new StringBuilder();
            foreach (Mapping m in Mappings)
            {
                StringBuilder k = new StringBuilder();
                foreach (int v in m.Vks) { if (k.Length > 0) k.Append(","); k.Append(v); }
                sb.AppendLine(m.DeviceId + "|" + m.Kind + "|" + m.Index + "|" + m.Sign + "|" + k + "|" + m.DeviceName.Replace("|", " ") + "|" + m.Action);
            }
            try { if (unread) { SafeFile.KeepAside(path); unread = false; } SafeFile.Write(path, sb.ToString()); } catch (Exception ex) { log("Controllers: could not save - " + ex.Message); }
        }

        private bool unread;   // 0.19.2: the bindings file exists but could not be read
        private void Load()
        {
            try
            {
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] p = line.Split('|');
                    int kind, idx, sign;
                    if (p.Length < 7 || !int.TryParse(p[1], out kind) || !int.TryParse(p[2], out idx) || !int.TryParse(p[3], out sign)) continue;
                    List<int> v = new List<int>();
                    foreach (string s in p[4].Split(',')) { int x; if (int.TryParse(s, out x)) v.Add(x); }
                    Mapping m = new Mapping();
                    m.DeviceId = p[0]; m.Kind = kind; m.Index = idx; m.Sign = sign; m.Vks = v.ToArray(); m.DeviceName = p[5]; m.Action = p[6];
                    Mappings.Add(m);
                }
                log("Controllers: " + Mappings.Count + " bindings loaded.");
            }
            catch (Exception ex) { unread = true; log("Controllers: the bindings file could not be read (" + ex.Message + "); a copy is kept as RealFFB_comandos.txt.unread before anything is saved."); }
        }

        public void Dispose()
        {
            ReleaseAll();
            foreach (Joy j in joys) { try { j.Dev.Unacquire(); Marshal.ReleaseComObject(j.Dev); } catch { } }
            joys.Clear();
            if (di != null) { try { Marshal.ReleaseComObject(di); } catch { } di = null; }
            foreach (IntPtr p in allocs) Marshal.FreeHGlobal(p);
            allocs.Clear();
        }
    }
}
