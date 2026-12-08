// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.20 (experimental, off by default): Advanced FFB.
//
// One new steering-torque source: a ground-slope PROXY of the front tyres' kingpin torque. Motivated by
//   tau = r_s * (Fx_left - Fx_right),  Fx = Fz * slope of the ground under that tyre,
// but computed as gain * MaxNm * roughness * (slope_left - slope_right): Fz and r_s are not used (no measured value).
// Transmitted by steering hardware: mechanical yes; hydrostatic / articulated / tracks (non-reactive) no (round 7). The ground detail below the game's own resolution is generated from the distance travelled
// (1D value noise, ISO 8608 equal-slope octaves 0.12-4 m), so it is the same every time the same path is driven.
// It depends ONLY on the distance, the speed and the ground: never on the wheel's position or speed (no governor, no
// return-speed control, no hands-on detection). Natural irregularities in the return are therefore allowed; a loop
// that could sustain an oscillation is not created (checked in tools/sim/advanced_ffb_sim.py, criterion S3).
//
// Enhanced (dynamic texture): the Classic texture sine keeps its mean amplitude (anti-stiction dither), but its
// amplitude follows the vertical excitation under the front tyres and its frequency follows the short/long
// wavelength balance. Mean-preserving: never more vibration on average than Classic.
//
// Must match tools/sim/advanced_ffb_sim.py bit for bit in TerrainNoise and step for step in the filters
// (checked by FfbTests.AdvancedFfbTest).
using System;

namespace FS25RealFFB
{
    internal sealed class AdvancedParams
    {
        public double Gain, Cap, SpeedHalf = 3.0, HpHz, FadeLoHz = 20.0, FadeHiHz = 35.0, MaxLambda;
        public bool Enhanced;
        public double AmDepth = 0.25, AmpMin = 0.6, AmpMax = 1.4, EnvTau = 0.04, EnvMeanTau = 2.0;
        public double FmDepth = 0.3, FmHoldS = 0.05, RatioTau = 0.15;

        public AdvancedParams Clone() { return (AdvancedParams)MemberwiseClone(); }

        // Values chosen by round 6 (docs/dev/ADVANCED-FFB-0.20.md). Set by Selected* below.
        public static AdvancedParams Conservative()
        {
            AdvancedParams p = new AdvancedParams();
            p.Gain = SelectedConsGain; p.Cap = SelectedConsCap; p.HpHz = SelectedConsHp; p.MaxLambda = SelectedConsLam;
            return p;
        }

        public static AdvancedParams EnhancedSet()
        {
            AdvancedParams p = new AdvancedParams();
            p.Gain = SelectedEnhGain; p.Cap = SelectedEnhCap; p.HpHz = SelectedEnhHp; p.MaxLambda = SelectedEnhLam;
            p.Enhanced = true;
            return p;
        }

        // --- round 6 (R6-ext) selection, docs/assets/data/r6ext-final.json and docs/dev/ADVANCED-FFB-0.20.md.
        // Conservative: passed train, holdout2 (1200 new scenarios) and CSL DD2 (240 new scenarios) under criteria R6a.
        public const double SelectedConsGain = 0.30, SelectedConsCap = 0.30, SelectedConsHp = 5.0, SelectedConsLam = 1.0;
        // Enhanced: no candidate was eligible on train (best: 11 of 400 failures where Classic passes > 2 %). LOCKED.
        // Kept here (closest to passing) only for the record and the tests; it never runs while locked.
        public const double SelectedEnhGain = 0.10, SelectedEnhCap = 0.20, SelectedEnhHp = 5.0, SelectedEnhLam = 0.5;
        // 0.20: Advanced FFB CLOSED by the project owner after round 9 (2026-12-08). Code kept for the record and the
        // tests; no profile runs (MainForm.Lab EffectiveMode always falls back to Classic).
        public const bool ConservativeValidated = false, EnhancedValidated = false;
    }

    internal static class TerrainNoise
    {
        public static readonly double[] Lambda = { 0.12, 0.25, 0.5, 1.0, 2.0, 4.0 };
        public const double Norm = 2.0;

        // integer hash -> [-1, 1); identical to the Python hash01 (uint32 wraparound)
        public static double Hash(long i, long seed)
        {
            unchecked
            {
                uint h = (uint)i * 374761393u + (uint)seed * 668265263u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return h / 4294967296.0 * 2.0 - 1.0;
            }
        }

        public static double Fade(double fhz, double lo, double hi)
        {
            double x = (hi - fhz) / (hi - lo);
            if (x < 0) x = 0; else if (x > 1) x = 1;
            return x * x * (3 - 2 * x);
        }

        // ground slope under one tyre at distance s (m) and speed v (m/s); ~unit RMS
        public static double Slope(double s, double v, long seed, double lo, double hi, double maxLam)
        {
            double tot = 0;
            for (int k = 0; k < Lambda.Length; k++)
            {
                double lam = Lambda[k];
                if (lam > maxLam + 1e-9) continue;
                double x = s / lam;
                double i = Math.Floor(x);
                double f = x - i;
                long ii = (long)i;
                long sd = seed * 31 + k;
                double a = Hash(ii, sd), b = Hash(ii + 1, sd);
                double d = (b - a) * 6.0 * f * (1.0 - f);
                tot += d * Fade(Math.Abs(v) / lam, lo, hi);
            }
            return tot / Norm;
        }

        public static double Roughness(string s)
        {
            switch (s)
            {
                case "road": return 0.08;
                case "hard": return 0.35;
                case "field": return 0.6;
                case "soft": return 0.45;
                case "snow": return 0.2;
                case "water": return 0.15;
                default: return 0.0;   // air, unknown, "na", "other": no ground detail is generated for ground we do not know
            }
        }
    }

    // How much of the kingpin torque reaches the steering wheel, by steering system.
    internal enum AdvSteer { Unassisted, Assisted, TractorCentering, NoLink }

    internal sealed class AdvancedDetail
    {
        public const long SeedL = 1234567, SeedR = 7654321;
        public AdvancedParams P = AdvancedParams.Conservative();

        public double Distance;
        public double TerrainNm, EnhAmp = 1.0, EnhFreq = 1.0, SlopeL, SlopeR;
        private double hpPrev, hpOut, lpOut;
        private double env, envMean = double.NaN, ampMean = double.NaN, rs, rl, fmT, fmHeld = 1.0;

        public static void Steer(AdvSteer k, out double trans, out double lpHz)
        {
            switch (k)
            {
                case AdvSteer.Unassisted: trans = 1.0; lpHz = 25.0; break;
                case AdvSteer.Assisted: trans = 0.6; lpHz = 10.0; break;
                case AdvSteer.TractorCentering: trans = 0.5; lpHz = 8.0; break;
                default: trans = 0.0; lpHz = 8.0; break;
            }
        }

        private static bool Ok(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }

        // filters and outputs only (the ground position is kept)
        public void ResetFilters()
        {
            double d = Distance; Reset(); Distance = d;
        }

        public void Reset()
        {
            Distance = 0; TerrainNm = 0; EnhAmp = 1; EnhFreq = 1; SlopeL = 0; SlopeR = 0;
            hpPrev = 0; hpOut = 0; lpOut = 0; env = 0; envMean = double.NaN; ampMean = double.NaN; rs = 0; rl = 0; fmT = 0; fmHeld = 1.0;
        }

        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }

        // One step. v: speed (m/s, >= 0), roughL/R: ground class roughness under each front tyre, trans/lpHz: steering
        // system, maxNm: the user's Maximum force, gear: gear/belt wheel. Returns the terrain torque (Nm).
        // v is SIGNED (reverse < 0): the ground stays where it is when the vehicle stops, reverses or starts again.
        public double Step(double v, double dt, double roughL, double roughR, double trans, double lpHz, double maxNm, bool gear)
        {
            if (!Ok(v) || !Ok(dt) || !Ok(roughL) || !Ok(roughR) || !Ok(trans) || !Ok(maxNm)) { ResetFilters(); return 0; }
            if (dt <= 0) return TerrainNm;
            if (Math.Abs(v) < 0.2) { ResetFilters(); return 0; }   // stopped: nothing rolls; the distance is kept
            Distance += v * dt;
            v = Math.Abs(v);
            double lo = P.FadeLoHz, hi = P.FadeHiHz;
            double sL = TerrainNoise.Slope(Distance, v, SeedL, lo, hi, P.MaxLambda);
            double sR = TerrainNoise.Slope(Distance, v, SeedR, lo, hi, P.MaxLambda);
            SlopeL = sL; SlopeR = sR;
            double sS = P.Enhanced ? TerrainNoise.Slope(Distance, v, SeedL + 7, lo, hi, 0.25) : 0.0;
            return StepFromSlopes(v, dt, sL, sR, sS, roughL, roughR, trans, lpHz, maxNm, gear);
        }

        // Same as Step, with the slopes given (used by the parity test with the simulator).
        public double StepFromSlopes(double v, double dt, double sL, double sR, double sS, double roughL, double roughR, double trans, double lpHz, double maxNm, bool gear)
        {
            double spf = v / (v + P.SpeedHalf);
            double raw = P.Gain * maxNm * spf * (roughL * sL - roughR * sR) * trans;
            double aHp = 1.0 / (1.0 + 2 * Math.PI * P.HpHz * dt);
            hpOut = aHp * (hpOut + raw - hpPrev); hpPrev = raw;
            double aLp = dt / (dt + 1.0 / (2 * Math.PI * Math.Max(1.0, lpHz)));
            lpOut += (hpOut - lpOut) * aLp;
            double c = P.Cap * maxNm;
            double terr = Clamp(lpOut, -c, c);
            if (gear) terr *= 0.4;
            TerrainNm = terr;

            if (P.Enhanced)
            {
                double ra = 0.5 * (roughL + roughR);
                double eIn = 0.5 * (sL * sL + sR * sR) * ra / 0.6;
                env += (eIn - env) * Math.Min(1.0, dt / P.EnvTau);
                envMean = double.IsNaN(envMean) ? env : envMean + (env - envMean) * Math.Min(1.0, dt / P.EnvMeanTau);
                double amp = Clamp(1 + P.AmDepth * 2 * (env - envMean) / Math.Max(envMean, 0.05), P.AmpMin, P.AmpMax);
                ampMean = double.IsNaN(ampMean) ? amp : ampMean + (amp - ampMean) * Math.Min(1.0, dt / P.EnvMeanTau);
                amp = Clamp(amp / Math.Max(ampMean, 0.3), P.AmpMin, P.AmpMax);
                rs += (sS * sS - rs) * Math.Min(1.0, dt / P.RatioTau);
                rl += (0.5 * (sL * sL + sR * sR) - rl) * Math.Min(1.0, dt / P.RatioTau);
                double ratio = Clamp(rs / Math.Max(rs + rl, 1e-6), 0, 1);
                fmT -= dt;
                if (fmT <= 0) { fmHeld = 1 + P.FmDepth * (2 * ratio - 1); fmT = P.FmHoldS; }
                EnhAmp = ra <= 0 ? 1.0 : amp;
                EnhFreq = ra <= 0 ? 1.0 : fmHeld;
            }
            else { EnhAmp = 1.0; EnhFreq = 1.0; }
            return terr;
        }

        // Front axle: the two wheels with the largest forward position (z); falls back to wheels 0 and 1.
        public static void FrontPair(TelemetryFrame f, out int left, out int right)
        {
            left = 0; right = 1;
            int n = f.WheelZ != null ? f.WheelZ.Length : 0;
            if (n < 2 || f.WheelX == null || f.WheelX.Length < n) return;
            double zmax = double.NegativeInfinity;
            for (int i = 0; i < n; i++) if (!double.IsNaN(f.WheelZ[i]) && f.WheelZ[i] > zmax) zmax = f.WheelZ[i];
            if (double.IsInfinity(zmax)) return;
            int l = -1, r = -1;
            for (int i = 0; i < n; i++)
            {
                if (double.IsNaN(f.WheelZ[i]) || double.IsNaN(f.WheelX[i]) || f.WheelZ[i] < zmax - 0.3) continue;
                if (f.WheelX[i] > 0 && (l < 0 || f.WheelX[i] > f.WheelX[l])) l = i;
                if (f.WheelX[i] < 0 && (r < 0 || f.WheelX[i] < f.WheelX[r])) r = i;
            }
            if (l >= 0 && r >= 0) { left = l; right = r; }
        }
    }
}
