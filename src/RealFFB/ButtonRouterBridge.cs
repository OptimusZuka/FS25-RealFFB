// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.18 (EXPERIMENTAL, off by default) - wheel buttons for the mod's Input Router.
//
// With the router on, the app no longer decides which keyboard key a wheel button means. It tells the mod which
// FS25 inputs of the hidden wheel are pressed ("BUTTON_3", "HALF_AXIS_2"...), and the mod feeds them to the game's own
// bindings and action events (mod/FS25_RealFFBTelemetry/RealFFBInputRouter.lua). Nothing changes in inputBinding.xml.
//
//  ButtonNames   physical buttons / D-pad / pedals -> FS25 names (learned map, FS25's device file, or real numbering)
//  ButtonLearner learns that numbering by itself while the wheel is visible to FS25 (setup mode): the mod reports the
//                FS25 names it sees pressed, the app knows the physical button; one button at a time -> one pair
//  ButtonBridge  writes the state to modSettings\FS25_RealFFB_buttons.xml (same channel as steering/pedals), with a
//                sequence number and the last transitions, so quick taps between two reads are not lost
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace FS25RealFFB
{
    // Physical key of a wheel input: "B2" = button index 2 (0-based, as DirectInput), "P1" = D-pad right
    // (0 up, 1 right, 2 down, 3 left), "A3" = axis 3 pushed away from rest (pedal/paddle used as a button).
    internal static class ButtonNames
    {
        public const int AxisDeflection = 5000;   // same threshold as the keyboard path (ButtonMapper)

        public static List<string> PhysicalKeys(bool[] buttons, bool[] pov, int[] axes, int[] axesRest)
        {
            List<string> k = new List<string>();
            if (buttons != null) for (int i = 0; i < buttons.Length && i < 124; i++) if (buttons[i]) k.Add("B" + i);
            if (pov != null) for (int d = 0; d < 4 && d < pov.Length; d++) if (pov[d]) k.Add("P" + d);
            if (axes != null && axesRest != null)
                for (int a = 1; a < axes.Length && a < axesRest.Length && a < 8; a++)   // axis 0 = steering, never a button
                    if (Math.Abs(axes[a] - axesRest[a]) > AxisDeflection) k.Add("A" + a);
            return k;
        }

        // Puro (testado). FS25 names for the physical keys pressed. Priority: what was learned from the game itself,
        // then FS25's own device file for this wheel, then the real numbering (FS25 does that for wheels without a file).
        public static SortedSet<string> Names(List<string> keys, Fs25DeviceMap map, Dictionary<string, string> learned)
        {
            return Names(keys, map, learned, null);
        }

        // skip = physical keys the player set up by hand in the app: they keep their keyboard key, never both
        public static SortedSet<string> Names(List<string> keys, Fs25DeviceMap map, Dictionary<string, string> learned, ICollection<string> skip)
        {
            SortedSet<string> res = new SortedSet<string>(StringComparer.Ordinal);
            Dictionary<string, string> fromMap = MapNames(map);
            // a name the game itself showed for one physical input is never produced by another one
            HashSet<string> claimed = new HashSet<string>();
            if (learned != null) foreach (string v in learned.Values) claimed.Add(v);
            foreach (string k in keys)
            {
                if (skip != null && skip.Contains(k)) continue;
                string n;
                if (learned != null && learned.TryGetValue(k, out n)) { res.Add(n); continue; }
                if (!fromMap.TryGetValue(k, out n)) n = Default(k, map);
                if (n != null && !claimed.Contains(n)) res.Add(n);
            }
            return res;
        }

        // physical key -> FS25 name from FS25's device file (logical 0 = BUTTON_1)
        internal static Dictionary<string, string> MapNames(Fs25DeviceMap map)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            if (map == null) return d;
            foreach (KeyValuePair<int, int> kv in map.ButtonPhysical) { string k = "B" + kv.Value; if (!d.ContainsKey(k)) d[k] = "BUTTON_" + (kv.Key + 1); }
            foreach (KeyValuePair<int, int> kv in map.ButtonPov) { string k = "P" + kv.Value; if (!d.ContainsKey(k)) d[k] = "BUTTON_" + (kv.Key + 1); }
            foreach (KeyValuePair<int, int> kv in map.PovButton) { string k = "B" + kv.Value; if (!d.ContainsKey(k)) d[k] = "BUTTON_" + (kv.Key + 1); }   // 0.19.2
            // Pedals are NOT taken from the file: its axis names are FS25's, not DirectInput's. On a G920 the file says the
            // clutch is "RZ", but in Windows RZ is the brake and the clutch is the slider, so the brake toggled the
            // direction (ByFe, 1 Dec 2026). Pedals come only from known pairs and learning.
            return d;
        }

        // Not in the learned map nor in the device file. Real numbering, unless the device file already uses that
        // number for another physical button (then it would press the wrong action: nothing is sent, the learner or
        // the diagnostic resolves it). The D-pad has no known name without a file or a learned pair.
        internal static string Default(string key, Fs25DeviceMap map)
        {
            int i;
            if (key.Length < 2 || !int.TryParse(key.Substring(1), out i)) return null;
            if (key[0] == 'B')
            {
                if (map != null && (map.ButtonPhysical.ContainsKey(i) || map.ButtonPov.ContainsKey(i))) return null;
                return "BUTTON_" + (i + 1);
            }
            if (key[0] == 'P')
            {
                // FS25 puts the D-pad on BUTTON_17..20 (up, right, down, left): seen in the G920 file (DP-Right = BUTTON_18,
                // DP-Left = BUTTON_20) and in the bindings FS25 saved for a Fanatec CSL DD (BUTTON_17..20 on the D-pad
                // actions). Not used if the file gives that number to another input.
                int logical = 16 + i;
                if (i < 0 || i > 3 || (map != null && (map.ButtonPhysical.ContainsKey(logical) || map.ButtonPov.ContainsKey(logical)))) return null;
                return "BUTTON_" + (logical + 1);
            }
            // pedals have no safe default: FS25's axis numbering is not DirectInput's (G920: the file says RZ, Windows
            // reports the clutch on the slider). Known pairs and learning cover them.
            return null;
        }
    }

    // Learns physical key -> FS25 name while FS25 itself reads the wheel (setup mode). Only when exactly one physical
    // button and exactly one FS25 button are pressed, and the pair is seen twice in a row: no guessing.
    internal sealed class ButtonLearner
    {
        public readonly Dictionary<string, string> Learned = new Dictionary<string, string>();
        private string candKey, candName;
        private int candCount;
        private bool candReleased;
        public string LastKey, LastName;
        // 0.18: what the "Learn Buttons & Pedals" assistant shows
        public enum LearnState { Waiting, Detected, PressAgain, Learned, AlreadyKnown, Conflict, NoGameInput }
        public LearnState State = LearnState.Waiting;
        public string StateKey = "", StateName = "";
        private int noGameFrames;
        public const int NoGameFrames = 45;   // ~0.75 s with the physical input pressed and nothing in the game
        public void ResetState() { State = LearnState.Waiting; StateKey = StateName = ""; candKey = candName = null; candCount = 0; candReleased = false; noGameFrames = 0; }

        // Puro (testado). true = a new pair was learned (or changed).
        // Inputs that stay "pressed" all the time are not presses: FS25 always reported BUTTON_121 on a CSL DD, and a pedal
        // whose rest position was misread looks held. Anything seen in IdleFrames consecutive observations is ignored.
        public const int IdleFrames = 40;
        private readonly Dictionary<string, int> runKeys = new Dictionary<string, int>(), runNames = new Dictionary<string, int>();

        private static void Run(Dictionary<string, int> run, IEnumerable<string> now)
        {
            Dictionary<string, int> next = new Dictionary<string, int>();
            foreach (string x in now) { int c; run.TryGetValue(x, out c); next[x] = c + 1; }
            run.Clear();
            foreach (KeyValuePair<string, int> kv in next) run[kv.Key] = kv.Value;
        }

        public bool Observe(List<string> keys, IList<string> fs25Names)
        {
            if (fs25Names == null) fs25Names = new List<string>();
            Run(runKeys, keys); Run(runNames, fs25Names);
            List<string> btn = new List<string>(), names = new List<string>();
            foreach (string k in keys) if (runKeys[k] < IdleFrames) btn.Add(k);
            foreach (string n in fs25Names) if (runNames[n] < IdleFrames) names.Add(n);
            if (btn.Count == 0 && names.Count == 0)                                            // both released: a press cycle ended
            {
                candReleased = true; noGameFrames = 0;
                if (State == LearnState.Detected) State = LearnState.PressAgain;
                return false;
            }
            if (btn.Count == 1 && names.Count == 0)
            {
                if (++noGameFrames >= NoGameFrames) { State = LearnState.NoGameInput; StateKey = btn[0]; StateName = ""; }
                return false;
            }
            noGameFrames = 0;
            if (btn.Count > 1 || names.Count > 1) { State = LearnState.Conflict; StateKey = string.Join("+", btn.ToArray()); StateName = string.Join("+", names.ToArray()); return false; }
            if (btn.Count != 1 || names.Count != 1) return false;                              // ambiguous frame (lag): ignored, nothing reset
            string key = btn[0], name = names[0].TrimEnd('-', '+');
            if ((key[0] == 'A') != name.StartsWith("HALF_AXIS_")) { candKey = null; candCount = 0; State = LearnState.Conflict; StateKey = key; StateName = name; return false; }   // pedal <-> half axis only
            // Two INDEPENDENT presses (press, release, press): one long press seen twice is not proof - DirectInput and
            // the game's report can lag each other by a frame or two.
            if (key == candKey && name == candName) { if (candReleased) { candCount++; candReleased = false; } }
            else { candKey = key; candName = name; candCount = 1; candReleased = false; }
            if (candCount < 2) { if (candReleased == false) { State = LearnState.Detected; StateKey = key; StateName = name; } return false; }
            string old;
            if (Learned.TryGetValue(key, out old) && old == name) { State = LearnState.AlreadyKnown; StateKey = key; StateName = name; return false; }
            // one FS25 name belongs to one physical key: a stale pair for the same name is dropped
            List<string> stale = new List<string>();
            foreach (KeyValuePair<string, string> kv in Learned) if (kv.Value == name && kv.Key != key) stale.Add(kv.Key);
            foreach (string s in stale) Learned.Remove(s);
            Learned[key] = name;
            LastKey = key; LastName = name;
            State = LearnState.Learned; StateKey = key; StateName = name;
            return true;
        }

        public static string FileFor(int vid, int pid)
        {
            return AppInfo.DataFile(string.Format("RealFFB_buttonmap_{0:X4}_{1:X4}.txt", vid, pid));
        }

        // Pairs already learned from the game on real wheels, shared with every owner of the same model (a pair the
        // player's own wheel teaches wins). Add new ones from the "Input router (setup)" lines of user diagnostics.
        //   0EB7:0020 Fanatec CSL DD: physical button 26 is BUTTON_31 in FS25 on Windows (seen 30 Nov 2026).
        internal static Dictionary<string, string> KnownPairs(int vid, int pid)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            if (vid == 0x0EB7 && pid == 0x0020) d["B26"] = "BUTTON_31";
            //   046D:C262 Logitech G920: clutch pedal (DirectInput slider, A6) is HALF_AXIS_3 (ByFe's log, 1 Dec 2026).
            if (vid == 0x046D && pid == 0xC262) d["A6"] = "HALF_AXIS_3";
            return d;
        }

        public void Load(string file, int vid, int pid)
        {
            Learned.Clear();
            foreach (KeyValuePair<string, string> kv in KnownPairs(vid, pid)) Learned[kv.Key] = kv.Value;
            Load(file, false);
        }

        public void Load(string file) { Learned.Clear(); Load(file, false); }

        private string unread = "";
        private void Load(string file, bool unused)
        {
            unread = "";
            try
            {
                if (!File.Exists(file)) return;
                foreach (string l in File.ReadAllLines(file))
                {
                    int e = l.IndexOf('=');
                    if (e > 1) Learned[l.Substring(0, e).Trim()] = l.Substring(e + 1).Trim();
                }
            }
            catch { unread = file; }
        }

        public void Save(string file)
        {
            if (unread == file && File.Exists(file)) return;   // 0.19.2: never replace pairs that could not be read
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in Learned) sb.AppendLine(kv.Key + "=" + kv.Value);
            try { SafeFile.Write(file, sb.ToString()); } catch { }
        }
    }

    internal sealed class ButtonBridge
    {
        private readonly Action<string> log;
        private readonly string path;
        private readonly object gate = new object();
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private Thread worker;
        private volatile bool running;
        private const int MinGapMs = 10, HeartbeatMs = 200, Size = 1024, KeepTransitions = 16;

        private bool enabled; private string vid = "", pid = "";
        private SortedSet<string> names = new SortedSet<string>(StringComparer.Ordinal);
        private readonly List<string> transitions = new List<string>();
        private long tseq, seq;
        private int diag, inspect;
        private bool dirty = true;
        private int lastWriteMs, errors;

        public ButtonBridge(Action<string> log)
        {
            this.log = log;
            string dir = Path.Combine(GameEdition.ProfileDir(), "modSettings");
            try { Directory.CreateDirectory(dir); } catch { }
            path = Path.Combine(dir, "FS25_RealFFB_buttons.xml");
        }

        public long TransitionSeq { get { lock (gate) return tseq; } }

        public void Start()
        {
            if (worker != null) return;
            running = true;
            worker = new Thread(Loop);
            worker.IsBackground = true; worker.Name = "RealFFB buttons"; worker.Start();
        }

        public void Stop()
        {
            Publish(false, -1, -1, new SortedSet<string>());
            running = false; wake.Set();
            if (worker != null) { try { worker.Join(500); } catch { } worker = null; }
            WriteNow();
        }

        public void RequestInspect() { lock (gate) { inspect++; dirty = true; } wake.Set(); }
        public void SetDiag(int level) { lock (gate) { if (diag != level) { diag = level; dirty = true; } } }

        // Called from the app's cycle; never waits for the disk.
        public void Publish(bool on, int wheelVid, int wheelPid, SortedSet<string> pressed)
        {
            lock (gate)
            {
                string v = wheelVid >= 0 ? wheelVid.ToString("X4") : "", p = wheelPid >= 0 ? wheelPid.ToString("X4") : "";
                if (on != enabled || v != vid || p != pid) { enabled = on; vid = v; pid = p; dirty = true; }
                SortedSet<string> now = on ? pressed : new SortedSet<string>(StringComparer.Ordinal);
                foreach (string n in names) if (!now.Contains(n)) Add("-" + n);
                foreach (string n in now) if (!names.Contains(n)) Add("+" + n);
                names = new SortedSet<string>(now, StringComparer.Ordinal);
            }
            if (dirty) wake.Set();
        }

        private void Add(string signedName)
        {
            tseq++;
            transitions.Add(tseq.ToString(CultureInfo.InvariantCulture) + signedName.Substring(0, 1) + signedName.Substring(1));
            while (transitions.Count > KeepTransitions) transitions.RemoveAt(0);
            dirty = true;
        }

        // Puro (testado): the XML line. Fixed size, rewritten in place (like the steering file).
        internal static string Format(long seq, bool on, string vid, string pid, IEnumerable<string> pressed, IList<string> trans, int diag, int inspect)
        {
            StringBuilder n = new StringBuilder(), t = new StringBuilder();
            foreach (string s in pressed) { if (n.Length > 0) n.Append(' '); n.Append(s); }
            for (int i = 0; i < trans.Count; i++) { if (i > 0) t.Append(','); t.Append(trans[i]); }
            string x = string.Format(CultureInfo.InvariantCulture, "<b q=\"{0:000000}\" e=\"{1}\" v=\"{2}\" p=\"{3}\" n=\"{4}\" t=\"{5}\" d=\"{6}\" i=\"{7}\"/>",
                seq % 1000000, on ? 1 : 0, vid, pid, n, t, diag, inspect);
            return x.Length < Size ? x.PadRight(Size) : x;
        }

        private void Loop()
        {
            while (running)
            {
                wake.WaitOne(HeartbeatMs);
                if (!running) break;
                int since = Environment.TickCount - lastWriteMs;
                bool d; lock (gate) d = dirty;
                if (!d && since < HeartbeatMs) continue;
                if (since < MinGapMs) Thread.Sleep(MinGapMs - since);
                WriteNow();
            }
        }

        private void WriteNow()
        {
            string xml;
            lock (gate)
            {
                seq++;
                xml = Format(seq, enabled, vid, pid, names, transitions, diag, inspect);
                dirty = false;
            }
            lastWriteMs = Environment.TickCount;
            byte[] data = Encoding.ASCII.GetBytes(xml);
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Write(data, 0, data.Length);
                    if (fs.Length != data.Length) fs.SetLength(data.Length);
                }
            }
            catch (Exception ex)
            {
                lock (gate) dirty = true;   // tried again on the next cycle
                errors++;
                if (errors == 1 || errors % 5000 == 0) log("Input router: write failed (" + ex.Message + ") - fine if occasional.");
            }
        }
    }
}
