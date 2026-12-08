// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.20 Test Lab: session recorder. One CSV per session in %APPDATA%\FS25 RealFFB\sessions, ~50 rows per second, with
// markers (buttons or Ctrl+Alt+1..7) and events. Every column is tagged in the legend: M measured, C calculated by the
// app, E estimated, R requested from the wheel. Stops by itself after 2 h or 300 MB. Nothing leaves the PC.
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FS25RealFFB
{
    internal sealed class SessionRecorder : IDisposable
    {
        public static readonly string[] MarkerNames = {
            "felt good", "too strong", "too weak", "wheel stopped / stuck", "wheel oscillated", "strange force", "bump felt"
        };

        // name, tag, description
        public static readonly string[,] Columns = {
            { "t_s", "M", "time since recording started (s)" },
            { "marker", "M", "marker pressed in this row (empty = none)" },
            { "mode", "C", "engine: classic | conservative | enhanced" },
            { "lab", "C", "Test Lab components switched off" },
            { "vehicle", "M", "vehicle name (FS25)" },
            { "kmh", "M", "speed (FS25)" },
            { "surface", "M", "ground under most wheels (FS25)" },
            { "mass_t", "M", "vehicle mass (FS25)" },
            { "steer_kind", "C", "steering system used for the terrain torque" },
            { "center_factor", "C", "1 = this vehicle centers, 0 = it does not" },
            { "wheel_deg", "M", "steering wheel angle (deg, from the wheel axis, assuming 1080 deg of rotation)" },
            { "spring_nm", "R", "centering force sent (after mixer)" },
            { "damper_nm", "R", "damper saturation sent" },
            { "friction_nm", "R", "friction sent" },
            { "const_nm", "R", "constant force sent (bumps + terrain)" },
            { "classic_bump_nm", "C", "Classic bump part (before mixer)" },
            { "adv_terrain_nm", "C", "Advanced terrain torque (before mixer)" },
            { "texture_nm", "R", "texture sine amplitude sent" },
            { "texture_hz", "R", "texture sine frequency sent" },
            { "classic_texture_nm", "C", "Classic texture amplitude (before Enhanced and mixer)" },
            { "enh_amp", "C", "Enhanced amplitude factor (1 = Classic)" },
            { "enh_freq", "C", "Enhanced frequency factor (1 = Classic)" },
            { "engine_nm", "R", "engine sine amplitude sent" },
            { "engine_hz", "R", "engine sine frequency sent" },
            { "slope_l", "E", "generated ground slope under the front-left tyre" },
            { "slope_r", "E", "generated ground slope under the front-right tyre" },
            { "susp_spread_rate", "M", "left-right suspension speed of the first axle (m/s, FS25)" },
            { "vert_acc", "C", "vertical acceleration (m/s2, from FS25 speeds)" },
            { "r7_struct_nm", "C", "Structural: common vibration from the measured front tyre forces (before mixer)" },
            { "r7_dir_nm", "C", "Structural: directional reaction from the measured left-right tyre forces (before mixer)" },
            { "r7_bg", "C", "Structural: share of the Classic texture kept (event emphasis included)" },
            { "tyre_l", "M", "contact force of the steered left wheel (FS25 TyreRaw, unit unconfirmed)" },
            { "tyre_r", "M", "contact force of the steered right wheel (FS25 TyreRaw, unit unconfirmed)" },
            { "cap_nm", "C", "force cap: min(Maximum force, wheel peak)" },
            { "telemetry_age_ms", "M", "age of the last FS25 frame" },
            { "state", "C", "engine state text" },
        };

        public const double MaxSeconds = 7200;
        public const long MaxBytes = 300L * 1024 * 1024;
        public const double RowEvery = 0.02;   // s

        private StreamWriter w;
        private readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
        private double lastRow = -1;
        private string pendingMarker = "";
        public string Path { get; private set; }
        public bool Recording { get { return w != null; } }
        public long Rows { get; private set; }
        public string StopReason { get; private set; }

        public static string Folder { get { return System.IO.Path.Combine(AppInfo.DataDir, "sessions"); } }

        public static int FieldCount { get { return Columns.GetLength(0); } }

        public string Start(string header)
        {
            Stop("restarted");
            Directory.CreateDirectory(Folder);
            Path = System.IO.Path.Combine(Folder, "session-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv");
            w = new StreamWriter(Path, false, new UTF8Encoding(false));
            w.WriteLine("# FS25 RealFFB session recording - " + (header ?? ""));
            w.WriteLine("# Tags: M measured, C calculated by the app, E estimated, R requested from the wheel");
            for (int i = 0; i < FieldCount; i++) w.WriteLine("# " + Columns[i, 0] + " [" + Columns[i, 1] + "] " + Columns[i, 2]);
            StringBuilder h = new StringBuilder();
            for (int i = 0; i < FieldCount; i++) { if (i > 0) h.Append(','); h.Append(Columns[i, 0]); }
            w.WriteLine(h.ToString());
            Rows = 0; lastRow = -1; pendingMarker = ""; StopReason = "";
            clock.Reset(); clock.Start();
            return Path;
        }

        public void Stop(string reason)
        {
            if (w == null) return;
            try { w.WriteLine("# stopped: " + reason); w.Flush(); w.Dispose(); } catch { }
            w = null; StopReason = reason; clock.Stop();
        }

        public void Marker(int i)
        {
            if (i < 0 || i >= MarkerNames.Length) return;
            pendingMarker = MarkerNames[i];
            Event("marker " + (i + 1) + ": " + MarkerNames[i]);
        }

        public void Event(string text)
        {
            if (w == null) return;
            try { w.WriteLine("# event t=" + clock.Elapsed.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture) + " " + Clean(text)); } catch { }
        }

        // Returns true when a row is due (callers build the values only then).
        public bool Due()
        {
            if (w == null) return false;
            double t = clock.Elapsed.TotalSeconds;
            if (pendingMarker.Length > 0) return true;
            return lastRow < 0 || t - lastRow >= RowEvery;
        }

        // values: one per column after t_s and marker (FieldCount - 2)
        public void Row(object[] values)
        {
            if (w == null) return;
            double t = clock.Elapsed.TotalSeconds;
            lastRow = t;
            StringBuilder b = new StringBuilder();
            b.Append(t.ToString("0.000", CultureInfo.InvariantCulture)).Append(',').Append(Clean(pendingMarker));
            pendingMarker = "";
            for (int i = 0; i < values.Length; i++)
            {
                b.Append(',');
                object v = values[i];
                if (v is double)
                {
                    double d = (double)v;
                    b.Append(double.IsNaN(d) || double.IsInfinity(d) ? "" : d.ToString("0.####", CultureInfo.InvariantCulture));
                }
                else if (v != null) b.Append(Clean(v.ToString()));
            }
            try
            {
                w.WriteLine(b.ToString());
                Rows++;
                if (Rows % 500 == 0) w.Flush();
                if (t > MaxSeconds) Stop("2 h limit");
                else if (w.BaseStream.Length > MaxBytes) Stop("300 MB limit");
            }
            catch (Exception e) { Stop("write error: " + e.Message); }
        }

        public string ExportToDesktop()
        {
            if (Path == null || !File.Exists(Path)) return null;
            if (w != null) try { w.Flush(); } catch { }
            string dst = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), System.IO.Path.GetFileName(Path));
            using (FileStream src = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (FileStream o = new FileStream(dst, FileMode.Create, FileAccess.Write))
                src.CopyTo(o);
            return dst;
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace(',', ';').Replace('\r', ' ').Replace('\n', ' ');
        }

        public void Dispose() { Stop("closed"); }
    }
}
