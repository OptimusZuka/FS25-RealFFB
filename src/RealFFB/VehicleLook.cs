// Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace FS25RealFFB
{
    // 0.19.1: colours of the live vehicle view, as close as possible to the vehicle being driven.
    // Order: 1) the base colour chosen in the game's shop (sent by the mod, linear 0..1 like the game stores it),
    //        2) the brand's usual colours, 3) a colour per vehicle type. Only colours: no logos, no brand art.
    internal sealed class VehicleLook
    {
        public Color Body, Roof;
        public string Source = "";   // "shop colour" | "brand <NAME>" | "vehicle type"

        // brand name as FS25 gives it (JOHNDEERE, CASEIH...) or as written (John Deere): letters and digits only
        public static string Key(string brand)
        {
            if (string.IsNullOrEmpty(brand)) return "";
            char[] o = new char[brand.Length]; int n = 0;
            foreach (char c in brand) if (char.IsLetterOrDigit(c)) o[n++] = char.ToUpperInvariant(c);
            return new string(o, 0, n);
        }

        private static readonly Dictionary<string, Color[]> Brands = new Dictionary<string, Color[]>
        {
            { "JOHNDEERE",      new[] { Color.FromArgb(54, 124, 43),  Color.FromArgb(233, 226, 200) } },
            { "CASEIH",         new[] { Color.FromArgb(193, 18, 31),  Color.FromArgb(43, 45, 49) } },
            { "FENDT",          new[] { Color.FromArgb(127, 174, 46), Color.FromArgb(59, 64, 70) } },
            { "CLAAS",          new[] { Color.FromArgb(168, 194, 26), Color.FromArgb(242, 242, 242) } },
            { "NEWHOLLAND",     new[] { Color.FromArgb(31, 95, 174),  Color.FromArgb(233, 236, 239) } },
            { "MASSEYFERGUSON", new[] { Color.FromArgb(181, 18, 27),  Color.FromArgb(154, 160, 166) } },
            { "KUBOTA",         new[] { Color.FromArgb(240, 122, 26), Color.FromArgb(43, 45, 49) } },
            { "DEUTZFAHR",      new[] { Color.FromArgb(108, 179, 63), Color.FromArgb(43, 45, 49) } },
            { "STEYR",          new[] { Color.FromArgb(196, 22, 28),  Color.FromArgb(233, 236, 239) } },
            { "MCCORMICK",      new[] { Color.FromArgb(196, 22, 28),  Color.FromArgb(59, 64, 70) } },
            { "VALTRA",         new[] { Color.FromArgb(196, 22, 28),  Color.FromArgb(233, 236, 239) } },
            { "SAME",           new[] { Color.FromArgb(196, 22, 28),  Color.FromArgb(233, 236, 239) } },
            { "ZETOR",          new[] { Color.FromArgb(196, 22, 28),  Color.FromArgb(233, 236, 239) } },
            { "JCB",            new[] { Color.FromArgb(255, 184, 28), Color.FromArgb(43, 45, 49) } },
            { "CHALLENGER",     new[] { Color.FromArgb(217, 169, 26), Color.FromArgb(43, 45, 49) } },
            { "KRONE",          new[] { Color.FromArgb(0, 132, 61),   Color.FromArgb(233, 236, 239) } },
            { "MANITOU",        new[] { Color.FromArgb(226, 35, 26),  Color.FromArgb(43, 45, 49) } },
            { "LAMBORGHINI",    new[] { Color.FromArgb(120, 130, 138),Color.FromArgb(233, 236, 239) } },
        };

        public static bool KnownBrand(string brand) { return Brands.ContainsKey(Key(brand)); }

        // tractor | combine | truck | car | other (same rules as the drawing)
        public static string KindOf(TelemetryFrame f)
        {
            string t = ((f.VehicleType ?? "") + " " + (f.Category ?? "")).ToLowerInvariant();
            if (t.Contains("combine") || t.Contains("harvester") || t.Contains("forage") || t.Contains("beet") || t.Contains("potato")) return "combine";
            if (t.Contains("tractor")) return "tractor";
            if (t.Contains("truck") || t.Contains("semi") || t.Contains("lorry")) return "truck";
            if (t.Contains("car") || t.Contains("pickup") || t.Contains("suv")) return "car";
            if (f.Wheels >= 6) return "truck";
            return f.Wheels == 4 ? "tractor" : "other";
        }

        private static Color TypeColor(string kind)
        {
            switch (kind)
            {
                case "tractor": return Color.FromArgb(63, 143, 42);
                case "combine": return Color.FromArgb(207, 154, 26);
                case "truck": return Color.FromArgb(184, 49, 42);
                case "car": return Color.FromArgb(47, 111, 179);
                default: return Color.FromArgb(110, 120, 132);
            }
        }

        // linear (0..1) -> sRGB byte. The game stores colours in linear space; drawing them raw makes them too dark.
        public static int ToSrgb(double c)
        {
            if (double.IsNaN(c) || double.IsInfinity(c)) return 0;
            c = Math.Max(0, Math.Min(1, c));
            double s = c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
            return (int)Math.Round(Math.Max(0, Math.Min(1, s)) * 255);
        }

        public static bool HasShopColour(TelemetryFrame f)
        {
            return f != null && !double.IsNaN(f.ColR) && !double.IsNaN(f.ColG) && !double.IsNaN(f.ColB);
        }

        public static VehicleLook Resolve(TelemetryFrame f)
        {
            VehicleLook l = new VehicleLook();
            string kind = f == null ? "other" : KindOf(f);
            Color[] br = null;
            if (f != null && !Brands.TryGetValue(Key(f.Brand), out br)) br = null;
            l.Roof = br != null ? br[1] : Color.FromArgb(223, 227, 232);
            if (HasShopColour(f))
            {
                l.Body = Color.FromArgb(ToSrgb(f.ColR), ToSrgb(f.ColG), ToSrgb(f.ColB));
                l.Source = "shop colour";
            }
            else if (br != null)
            {
                l.Body = br[0];
                l.Source = "brand " + Key(f.Brand);
            }
            else
            {
                l.Body = TypeColor(kind);
                l.Source = "vehicle type (" + kind + ")";
            }
            return l;
        }

        public static string Describe(TelemetryFrame f)
        {
            VehicleLook l = Resolve(f);
            return string.Format(CultureInfo.InvariantCulture, "Vehicle look: {0} - colour #{1:X2}{2:X2}{3:X2} from the {4}{5}",
                f.Brand.Length > 0 ? f.Brand : "brand unknown", l.Body.R, l.Body.G, l.Body.B, l.Source,
                !double.IsNaN(f.SizeW) && !double.IsNaN(f.SizeL) ? string.Format(CultureInfo.InvariantCulture, ", size {0:0.0} x {1:0.0} m", f.SizeW, f.SizeL) : "");
        }
    }
}
