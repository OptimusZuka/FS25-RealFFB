// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 RealFFB 0.18 - centering monitor (diagnostics only, changes nothing).
//
// Watches the wheel while driving and counts, without the player having to describe it:
//   returns   the wheel coming back to the centre on its own (from > 15 deg, toward the centre, centering active)
//   time      seconds from the start of a return to |angle| < 3 deg
//   stops     "stop-and-go": the wheel stops (< 2 deg/s for 60 ms) more than 3 deg from the centre and then moves on
//   residual  where a return that never reached 3 deg ended
//   overshoot how far past the centre it went in the 1 s after arriving
//   osc       returns followed by more than 2 centre crossings in 2 s
// The force values are what the app REQUESTED (from the physics), not torque measured at the motor: the app cannot
// measure torque. A line "[centering] ..." is written to the log every 60 s of driving with returns.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace FS25RealFFB
{
    internal sealed class CenteringMonitor
    {
        public const double DegPerUnit = 540.0;
        private double lastDeg = double.NaN, lastT = double.NaN, vel, stillT, lastMoveT;
        private bool inReturn, arrived, wasStill;
        private double startT, startDeg, arriveT, overMax, signAtArrive;
        private int crossings;
        private double prevDegForCross;
        private readonly List<double> times = new List<double>();
        public int Returns, Stops, Unfinished, Oscillating;
        public double ResidualSum, OvershootMax;

        public void Reset() { times.Clear(); Returns = Stops = Unfinished = Oscillating = 0; ResidualSum = OvershootMax = 0; }

        // tSec: time; pos: wheel -1..1; centering: true when the app asks for a centering force (vehicle that centres, moving)
        public void Feed(double tSec, double pos, bool centering)
        {
            if (double.IsNaN(pos)) return;
            double deg = pos * DegPerUnit;
            if (!double.IsNaN(lastDeg) && deg != lastDeg)
            {
                double dt = Math.Max(0.001, tSec - lastT);
                vel += ((deg - lastDeg) / dt - vel) * Math.Min(1.0, dt / 0.03);
                lastDeg = deg; lastT = tSec; lastMoveT = tSec;
            }
            else if (double.IsNaN(lastDeg)) { lastDeg = deg; lastT = tSec; lastMoveT = tSec; return; }
            else if (tSec - lastMoveT > 0.06) vel = 0;                     // no new position for 60 ms = still
            double toward = -vel * Math.Sign(deg);

            if (!inReturn)
            {
                if (centering && Math.Abs(deg) > 15 && toward > 10) { inReturn = true; arrived = false; startT = tSec; startDeg = deg; stillT = 0; wasStill = false; }
                return;
            }
            if (!arrived)
            {
                if (toward < -20) { inReturn = false; return; }              // turned away (driver): not a return
                bool still = Math.Abs(vel) < 2;
                if (still) stillT += Math.Max(0.0, tSec - lastT); else stillT = 0;
                if (still && Math.Abs(deg) > 3 && !wasStill && stillT >= 0.06) wasStill = true;
                if (wasStill && toward > 10) { Stops++; wasStill = false; }
                if (Math.Abs(deg) <= 3)
                {
                    arrived = true; arriveT = tSec; overMax = 0; signAtArrive = Math.Sign(startDeg); crossings = 0; prevDegForCross = deg;
                    times.Add(tSec - startT); Returns++;
                }
                else if (wasStill && tSec - startT > 1.0 && stillT > 1.0)
                {
                    Unfinished++; ResidualSum += Math.Abs(deg); inReturn = false;
                }
                return;
            }
            // after arriving: overshoot and oscillation for 2 s
            if (Math.Sign(deg) == -signAtArrive) overMax = Math.Max(overMax, Math.Abs(deg));
            if (deg * prevDegForCross < 0) crossings++;
            prevDegForCross = deg;
            if (tSec - arriveT > 2.0)
            {
                OvershootMax = Math.Max(OvershootMax, overMax);
                if (crossings > 2) Oscillating++;
                inReturn = false;
            }
        }

        public bool HasData { get { return Returns + Unfinished > 0; } }

        public string Summary()
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            List<double> t = new List<double>(times); t.Sort();
            string med = t.Count > 0 ? t[t.Count / 2].ToString("0.00", c) + " s" : "-";
            return string.Format(c, "returns {0} (median {1}) | stop-and-go {2} | unfinished {3} (avg residual {4:0.0} deg) | overshoot max {5:0.0} deg | oscillating {6}",
                Returns, med, Stops, Unfinished, Unfinished > 0 ? ResidualSum / Unfinished : 0, OvershootMax, Oscillating);
        }
    }
}
