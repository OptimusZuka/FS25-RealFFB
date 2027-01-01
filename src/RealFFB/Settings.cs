// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 Real FFB - configuracoes (guardadas em RealFFB.ini ao lado do exe).
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FS25RealFFB
{
    internal sealed class Settings
    {
        public double BaseNm = 8.0;        // torque de pico do volante (definido pelo modelo detetado; ajustavel)
        public string BaseDevice = "";
        public string PreferredWheel = "";
        public string PreferredInstance = "";   // 0.13: GUID de instancia do volante escolhido (duas bases iguais)
        public double VendorFfPercent = 100;    // 0.13: "FF %" no software/menu do fabricante (calibracao)
        public string TorqueAskedFor = "";      // 0.19: device (VVVV:PPPP) for which the "unknown torque" question was already shown
        public bool FollowTakeOver = false;     // 0.19: turning the wheel firmly takes over from GPS/AI (advanced; off = the game keeps authority)
        public string TorqueSource = "";        // 0.13: de onde vem BaseNm: catalog | user | assumed
        // 0.17.1: resultado da medicao automatica do volante (WheelProbe), so vale para ProbeDevice
        public string ProbeDevice = "";
        public int ProbeConstSign = 0;              // +1 / -1 / 0 desconhecido
        public double ProbeFrictionNm = double.NaN, ProbeDampNmPerDegS = double.NaN;
        public string ProbeSummary = "";
        // sentido a aplicar a forca constante calculada (modo torque): so inverte com medicao feita neste volante
        public bool ConstSignKnown(string device) { return ProbeConstSign != 0 && ProbeDevice.Length > 0 && ProbeDevice == device; }
        public int ConstSignFor(string device) { return ProbeConstSign < 0 && ProbeDevice.Length > 0 && ProbeDevice == device ? -1 : 1; }
        public string OutputMode = "auto";      // 0.13: auto | conditions | torque (torque = experimental)
        public string Language = "";        // en, pt, es, fr ("" = o escolhido no instalador, senao ingles)  // VID:PID escolhido ("" = automatico)    // VID:PID do volante a que BaseNm diz respeito
        public double MaxNm = 3.0;
        public double ForceScale = 1.0;    // multiplicador geral de forca (1 = como afinado)
        public bool ForceScaleSaved;       // o ficheiro ja tinha ForceScale
        public bool GearDriven;            // volante com engrenagens/correia (Logitech): definido ao abrir, nao gravado         // limite de seguranca da app
        public const int Version = 6;      // ao subir, as afinacoes antigas sao repostas
        public double Center = 0.45;
        public double Damping = 0.08;
        public double Friction = 0.10;
        public double Bumps = 0.60;
        public double Texture = 0.60;
        public double Engine = 0.50;
        public double EngineStart = 0.70;  // 0.15: arranque (motor de arranque + "pegou"), independente da vibracao do motor
        public double RefSpeedKmh = 30;
        public bool InvertBumps = false;
        public bool AltInterface = false;

        // Ponte de comandos (direcao e pedais para o jogo)
        public bool BridgeOn = true;
        public bool KeysOn = false;
        public bool ButtonRouter = true;    // 0.18: wheel buttons through the game's own input system (mod); keys = fallback
        public bool NewCentering = false;   // 0.18 beta: fixed-centre centering with FS25's own force formula (off = 0.17.1 centering)
        public bool AutoHide = true;
        public bool PerVehicle = true;  // afinacoes de FFB guardadas por veiculo
        public bool OpenGame = true;   // 0.15.1: o atalho do ambiente de trabalho tambem abre o FS25
        public bool AutoFfb = true;    // FFB ativo logo ao abrir a app   // liga o HidHide ao abrir a app e desliga ao fechar   // comandos -> teclas (so sem HidHide)
        public double SteerSens = 1.0;     // 1.0 = rotacao total da base = esbarro total do trator
        public bool SteerInvert = false;
        public bool FollowAuto = true;     // 0.11: o volante segue a IA / o GPS do jogo (0.19.1: so para migrar)
        // 0.19.1 (issue #19): separate options. Files from before 0.19.1 only have FollowAuto: both take its value.
        public bool FollowAi = true, FollowGps = true;
        public double TyreForces = 0;         // cornering weight, front slide, wheel spin; 0 = off (exactly as 0.19.2)
        public double FollowStrength = 1.0;   // 0.19.2 (#23): force used to follow AI / GPS, 0.1..1 (1 = as before)
        // 0.19.2: write free keyboard keys into FS25's inputBinding.xml for wheel actions without one (old keyboard
        // fallback). OFF by default: since 0.18 the buttons go through FS25's own controls, and writing the player's
        // controls file surprised people (keys F5/F6 appearing; one made it read-only and lost his own changes).
        public bool AddKeysToGameFile = false;
        private bool followSplitRead;
        public bool RealisticCentering = false;   // 0.12: sem centragem nos veiculos que na vida real nao centram
        public int[] PedalAxis = { -1, -1, -1 };       // acelerador, travao, embraiagem (-1 = nenhum)
        public int[] PedalRel = { 0, 0, 0 };           // valor com o pedal solto
        public int[] PedalFull = { 10000, 10000, 10000 }; // valor com o pedal a fundo
        public string[] PedalKey = { "", "", "" };   // 0.19: identidade do eixo extra (indices >= 8); vazio nos eixos padrao
        public bool[] PedalInvert = { false, false, false };   // 0.19: inverter o sentido (troca solto / a fundo)
        public double BrakeCurve = 1.0;   // 0.19: resposta do travao (expoente: <1 sensivel, 1 linear, >1 progressivo)

        // 0.15: pico do HARDWARE do modelo identificado (catalogo). Definido ao abrir o volante, nunca gravado.
        // 0 = modelo nao identificado (sem teto verificado).
        public double HwPeakNm;
        public string HwModel = "";
        // 0.15: modelo confirmado pelo utilizador para um volante que a app nao identifica sozinha (gravado)
        public string UserModel = "", UserModelDevice = "";
        public double UserModelPeakNm;
        public string UserModelDrive = "";   // 0.19.1: drive of the model chosen by the user (DirectDrive | Belt | Gear), "" = catalog

        // 0.15: pico usado nos calculos: o configurado, mas nunca acima do pico do hardware identificado
        // (ultima linha de defesa: mesmo que BaseNm venha errado de um ficheiro, perfil ou migracao).
        public double PeakNm { get { return HwPeakNm > 0 ? Math.Min(BaseNm, HwPeakNm) : Math.Min(BaseNm, TorqueLimits.GenericCeilingNm); } }

        // 0.13: teto fisico = min("Maximum force", pico do volante)
        public double ForceCapNm { get { return Math.Min(MaxNm, PeakNm); } }

        // 0.13: pico efetivo = pico do volante x "FF %" do fabricante (se o menu da base estiver a 50 %, um pedido
        // de 1 Nm tem de usar o dobro da escala). Com 100 % e igual a antes.
        public double EffectivePeakNm { get { return Math.Max(0.5, PeakNm * Math.Max(10, Math.Min(100, VendorFfPercent)) / 100.0); } }

        public int ToMag(double nm)
        {
            double cap = ForceCapNm;
            // 0.19.2: last barrier before the wheel. An invalid number is no force (as an int it became full force).
            if (double.IsNaN(nm) || double.IsInfinity(nm) || double.IsNaN(cap) || double.IsNaN(EffectivePeakNm)) return 0;
            if (nm < 0) nm = 0;
            if (nm > cap) nm = cap;
            return (int)Math.Min(10000, Math.Round(nm / EffectivePeakNm * 10000.0));
        }

        public int ToSignedMag(double nm)
        {
            int m = ToMag(Math.Abs(nm));
            return nm < 0 ? -m : m;
        }

        // ---- afinacoes de FFB (o que muda de veiculo para veiculo)
        public double[] GlobalTuning;      // se != null, e isto que vai para o RealFFB.ini (o atual e de um perfil)

        public double[] GetTuning()
        {
            return new double[] { MaxNm, Center, Damping, Friction, Bumps, Texture, Engine, RefSpeedKmh, InvertBumps ? 1 : 0 };
        }

        public void SetTuning(double[] t)
        {
            if (t == null || t.Length < 9) return;
            MaxNm = Math.Max(0.5, Math.Min(PeakNm, t[0]));
            Center = Clamp01(t[1]); Damping = Clamp01(t[2]); Friction = Clamp01(t[3]);
            Bumps = Clamp01(t[4]); Texture = Clamp01(t[5]); Engine = Clamp01(t[6]);
            RefSpeedKmh = Math.Max(5, Math.Min(80, t[7]));
            InvertBumps = t[8] > 0.5;
        }

        public static readonly string[] TuningKeys = { "MaxNm", "Center", "Damping", "Friction", "Bumps", "Texture", "Engine", "RefSpeedKmh", "InvertBumps" };

        public static string TuningToText(double[] t)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < TuningKeys.Length; i++) sb.AppendLine(TuningKeys[i] + "=" + t[i].ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        // Le um ficheiro de perfil; chaves em falta ficam com o valor de 'baseline'.
        public static double[] TuningFromLines(string[] lines, double[] baseline)
        {
            double[] t = (double[])baseline.Clone();
            foreach (string raw in lines)
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0) continue;
                int idx = Array.IndexOf(TuningKeys, raw.Substring(0, eq).Trim());
                double d;
                if (idx >= 0 && double.TryParse(raw.Substring(eq + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) && !double.IsInfinity(d)) t[idx] = d;
            }
            return t;
        }

        public static string FilePath
        {
            get { return AppInfo.DataFile("RealFFB.ini"); }
        }

        // 0.19.2: written to a temporary file and swapped in, keeping the previous one as RealFFB.ini.bak, so a crash or a
        // power cut never leaves half a file. A file that could not be read is copied aside before the first save.
        public void Save() { SaveTo(FilePath); }

        public static string LoadNote = "";      // for the log: what happened if the file could not be read
        private bool keepUnread;

        internal void SaveTo(string path)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, ToText());
            if (keepUnread)
            {
                // moved aside instead of replaced: the good RealFFB.ini.bak stays. If this fails nothing is overwritten.
                if (File.Exists(path)) { File.Copy(path, path + ".unread", true); File.Delete(path); }
                keepUnread = false;
            }
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            for (int i = 0; ; i++)
            {
                try { File.Replace(tmp, path, path + ".bak", true); return; }
                catch (IOException) { if (i >= 2) throw; System.Threading.Thread.Sleep(30); }   // antivirus holding it for a moment
            }
        }

        // null = missing, unreadable or without a single setting (e.g. zeroed by a power cut)
        private static string[] ReadLines(string path)
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    if (!File.Exists(path)) return null;
                    string[] l = File.ReadAllLines(path);
                    foreach (string x in l) if (x.IndexOf('=') > 0) return l;
                    return null;
                }
                catch { System.Threading.Thread.Sleep(50); }
            }
            return null;
        }

        internal static Settings LoadFrom(string path, out string note)
        {
            note = "";
            string[] lines = ReadLines(path);
            if (lines != null) return FromLines(lines);
            bool existed = File.Exists(path);
            lines = ReadLines(path + ".bak");
            if (!existed && lines == null) return new Settings();      // first run
            Settings s = lines != null ? FromLines(lines) : new Settings();
            s.keepUnread = existed;
            note = "the settings file could not be read; " + (lines != null ? "the previous copy (RealFFB.ini.bak) is used" : "default settings are used")
                + (existed ? " and the unreadable file is kept as RealFFB.ini.unread" : "") + ".";
            return s;
        }

        // 0.15: texto do ficheiro (separado de Save para os testes, sem tocar no disco)
        public string ToText()
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("SettingsVersion=" + Version);
            sb.AppendLine("BaseNm=" + BaseNm.ToString(c));
            sb.AppendLine("ForceScale=" + ForceScale.ToString(c));
            sb.AppendLine("BaseDevice=" + BaseDevice);
            sb.AppendLine("PreferredWheel=" + PreferredWheel);
            sb.AppendLine("PreferredInstance=" + PreferredInstance);
            sb.AppendLine("VendorFfPercent=" + VendorFfPercent.ToString(c));
            sb.AppendLine("TorqueSource=" + TorqueSource);
            sb.AppendLine("TorqueAskedFor=" + TorqueAskedFor);
            sb.AppendLine("FollowTakeOver=" + (FollowTakeOver ? "1" : "0"));
            sb.AppendLine("EngineStart=" + EngineStart.ToString(c));
            sb.AppendLine("UserModel=" + UserModel);
            sb.AppendLine("UserModelDevice=" + UserModelDevice);
            sb.AppendLine("UserModelPeakNm=" + UserModelPeakNm.ToString(c));
            sb.AppendLine("UserModelDrive=" + UserModelDrive);
            sb.AppendLine("OutputMode=" + OutputMode);
            sb.AppendLine("ProbeDevice=" + ProbeDevice);
            sb.AppendLine("ProbeConstSign=" + ProbeConstSign.ToString(c));
            sb.AppendLine("ProbeFrictionNm=" + (double.IsNaN(ProbeFrictionNm) ? "" : ProbeFrictionNm.ToString(c)));
            sb.AppendLine("ProbeDampNmPerDegS=" + (double.IsNaN(ProbeDampNmPerDegS) ? "" : ProbeDampNmPerDegS.ToString(c)));
            sb.AppendLine("ProbeSummary=" + (ProbeSummary ?? "").Replace("\r", " ").Replace("\n", " "));
            sb.AppendLine("Language=" + Language);
            double[] tu = GlobalTuning ?? GetTuning();
            sb.AppendLine("MaxNm=" + tu[0].ToString(c));
            sb.AppendLine("Center=" + tu[1].ToString(c));
            sb.AppendLine("Damping=" + tu[2].ToString(c));
            sb.AppendLine("Friction=" + tu[3].ToString(c));
            sb.AppendLine("Bumps=" + tu[4].ToString(c));
            sb.AppendLine("Texture=" + tu[5].ToString(c));
            sb.AppendLine("Engine=" + tu[6].ToString(c));
            sb.AppendLine("RefSpeedKmh=" + tu[7].ToString(c));
            sb.AppendLine("InvertBumps=" + (tu[8] > 0.5 ? "1" : "0"));
            sb.AppendLine("AltInterface=" + (AltInterface ? "1" : "0"));
            sb.AppendLine("BridgeOn=" + (BridgeOn ? "1" : "0"));
            sb.AppendLine("KeysOn=" + (KeysOn ? "1" : "0"));
            sb.AppendLine("ButtonRouter=" + (ButtonRouter ? "1" : "0"));
            sb.AppendLine("NewCentering=" + (NewCentering ? "1" : "0"));
            sb.AppendLine("AutoHide=" + (AutoHide ? "1" : "0"));
            sb.AppendLine("AutoFfb=" + (AutoFfb ? "1" : "0"));
            sb.AppendLine("OpenGame=" + (OpenGame ? "1" : "0"));
            sb.AppendLine("PerVehicle=" + (PerVehicle ? "1" : "0"));
            sb.AppendLine("SteerSens=" + SteerSens.ToString(c));
            sb.AppendLine("SteerInvert=" + (SteerInvert ? "1" : "0"));
            sb.AppendLine("FollowAuto=" + (FollowAi || FollowGps ? "1" : "0"));
            sb.AppendLine("FollowAi=" + (FollowAi ? "1" : "0"));
            sb.AppendLine("FollowGps=" + (FollowGps ? "1" : "0"));
            sb.AppendLine("TyreForces=" + TyreForces.ToString(c));
            sb.AppendLine("FollowStrength=" + FollowStrength.ToString(c));
            sb.AppendLine("AddKeysToGameFile=" + (AddKeysToGameFile ? "1" : "0"));
            sb.AppendLine("RealisticCentering=" + (RealisticCentering ? "1" : "0"));
            for (int i = 0; i < 3; i++)
                sb.AppendLine("Pedal" + i + "=" + PedalAxis[i] + ";" + PedalRel[i] + ";" + PedalFull[i]);
            for (int i = 0; i < 3; i++) if (PedalAxis[i] >= 8 && !string.IsNullOrEmpty(PedalKey[i])) sb.AppendLine("PedalKey" + i + "=" + PedalKey[i]);
            sb.AppendLine("PedalInvert=" + (PedalInvert[0] ? 1 : 0) + ";" + (PedalInvert[1] ? 1 : 0) + ";" + (PedalInvert[2] ? 1 : 0));
            sb.AppendLine("BrakeCurve=" + BrakeCurve.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static Settings Load()
        {
            string note;
            Settings s = LoadFrom(FilePath, out note);
            LoadNote = note;
            return s;
        }

        // 0.15: le o texto do ficheiro (importacao/migracao: valores fora dos limites sao corrigidos aqui)
        public static Settings FromLines(string[] lines)
        {
            Settings s = new Settings();
            bool sawVersion = false;
            try
            {
                foreach (string raw in lines)
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim();
                    string v = raw.Substring(eq + 1).Trim();
                    double d;
                    bool isNum = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) && !double.IsInfinity(d);
                    switch (k)
                    {
                        case "SettingsVersion": sawVersion = isNum && (int)d == Version; break;
                        case "BaseNm": if (isNum) s.BaseNm = Math.Max(TorqueLimits.MinNm, Math.Min(TorqueLimits.GenericCeilingNm, d)); break;
                        case "EngineStart": if (isNum) s.EngineStart = Clamp01(d); break;
                        case "UserModel": s.UserModel = v; break;
                        case "UserModelDevice": s.UserModelDevice = v; break;
                        case "UserModelDrive": s.UserModelDrive = v == "DirectDrive" || v == "Belt" || v == "Gear" ? v : ""; break;
                        case "UserModelPeakNm": if (isNum) s.UserModelPeakNm = Math.Max(0, Math.Min(TorqueLimits.GenericCeilingNm, d)); break;
                        case "BaseDevice": s.BaseDevice = v; break;
                        case "ForceScale": if (isNum) { s.ForceScale = Math.Max(0.25, Math.Min(4, d)); s.ForceScaleSaved = true; } break;
                        case "PreferredWheel": s.PreferredWheel = v; break;
                        case "PreferredInstance": s.PreferredInstance = v; break;
                        case "VendorFfPercent": if (isNum) s.VendorFfPercent = Math.Max(10, Math.Min(100, d)); break;
                        case "TorqueSource": s.TorqueSource = v; break;
                        case "TorqueAskedFor": s.TorqueAskedFor = v; break;
                        case "FollowTakeOver": s.FollowTakeOver = v == "1"; break;
                        case "ProbeDevice": s.ProbeDevice = v; break;
                        case "ProbeConstSign": if (isNum) s.ProbeConstSign = d > 0 ? 1 : d < 0 ? -1 : 0; break;
                        case "ProbeFrictionNm": if (isNum) s.ProbeFrictionNm = d; break;
                        case "ProbeDampNmPerDegS": if (isNum) s.ProbeDampNmPerDegS = d; break;
                        case "ProbeSummary": s.ProbeSummary = v; break;
                        case "OutputMode": s.OutputMode = (v == "conditions" || v == "torque") ? v : "auto"; break;
                        case "Language": s.Language = v; break;
                        case "MaxNm": if (isNum) s.MaxNm = Math.Max(0.5, Math.Min(s.BaseNm, d)); break;
                        case "Center": if (isNum) s.Center = Clamp01(d); break;
                        case "Damping": if (isNum) s.Damping = Clamp01(d); break;
                        case "Friction": if (isNum) s.Friction = Clamp01(d); break;
                        case "Bumps": if (isNum) s.Bumps = Clamp01(d); break;
                        case "Texture": if (isNum) s.Texture = Clamp01(d); break;
                        case "Engine": if (isNum) s.Engine = Clamp01(d); break;
                        case "RefSpeedKmh": if (isNum) s.RefSpeedKmh = Math.Max(5, Math.Min(80, d)); break;
                        case "InvertBumps": s.InvertBumps = v == "1"; break;
                        case "AltInterface": s.AltInterface = v == "1"; break;
                        case "BridgeOn": s.BridgeOn = v == "1"; break;
                        case "KeysOn": s.KeysOn = v == "1"; break;
                        case "ButtonRouter": s.ButtonRouter = v == "1"; break;
                        case "NewCentering": s.NewCentering = v == "1"; break;
                        case "AutoHide": s.AutoHide = v == "1"; break;
                        case "AutoFfb": s.AutoFfb = v == "1"; break;
                        case "OpenGame": s.OpenGame = v == "1"; break;
                        case "PerVehicle": s.PerVehicle = v == "1"; break;
                        case "SteerSens": if (isNum) s.SteerSens = Math.Max(0.5, Math.Min(4, d)); break;
                        case "SteerInvert": s.SteerInvert = v == "1"; break;
                        case "FollowAuto": s.FollowAuto = v == "1"; if (!s.followSplitRead) { s.FollowAi = s.FollowAuto; s.FollowGps = s.FollowAuto; } break;
                        case "FollowAi": s.FollowAi = v == "1"; s.followSplitRead = true; break;
                        case "FollowGps": s.FollowGps = v == "1"; s.followSplitRead = true; break;
                        case "TyreForces": if (isNum) s.TyreForces = Clamp01(d); break;
                        case "FollowStrength": if (isNum) s.FollowStrength = Math.Max(0.1, Math.Min(1, d)); break;
                        case "AddKeysToGameFile": s.AddKeysToGameFile = v == "1"; break;
                        case "RealisticCentering": s.RealisticCentering = v == "1"; break;
                        case "PedalInvert":
                            {
                                string[] q = v.Split(';');
                                for (int pi = 0; pi < 3 && pi < q.Length; pi++) s.PedalInvert[pi] = q[pi].Trim() == "1";
                                break;
                            }
                        case "BrakeCurve": if (isNum) s.BrakeCurve = PedalMath.SafeCurve(d); break;
                        case "PedalKey0": s.PedalKey[0] = v.Trim(); break;
                        case "PedalKey1": s.PedalKey[1] = v.Trim(); break;
                        case "PedalKey2": s.PedalKey[2] = v.Trim(); break;
                        case "Pedal0": case "Pedal1": case "Pedal2":
                            {
                                int idx = k[5] - '0';
                                string[] q = v.Split(';');
                                int a, r, f;
                                if (q.Length == 3 && int.TryParse(q[0], out a) && int.TryParse(q[1], out r) && int.TryParse(q[2], out f))
                                { s.PedalAxis[idx] = a; s.PedalRel[idx] = r; s.PedalFull[idx] = f; }
                                break;
                            }
                    }
                }
            }
            catch { }
            if (!sawVersion)
            {   // afinacoes de uma versao antiga: repor os novos valores, mantendo pedais e direcao
                Settings def = new Settings();
                s.Center = def.Center; s.Damping = def.Damping; s.Friction = def.Friction; s.Bumps = def.Bumps; s.Texture = def.Texture;
                s.Engine = def.Engine; s.ForceScale = 1.0;   // 0.7: modelo de forcas novo, partir dos valores recomendados
            }
            return s;
        }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
    }
}
