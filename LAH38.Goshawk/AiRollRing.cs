using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE PRE-EVENT RING BUFFER. THE FIRST INSTRUMENT ON THIS
    /// PROJECT THAT CAN ESTABLISH ORDER RATHER THAN COINCIDENCE. ***
    ///
    /// Everything built so far measures the departure. Nothing measured the few
    /// seconds BEFORE it, and every causal claim made about this defect has
    /// therefore rested on correlation between quantities sampled at 5-second
    /// intervals. The owner's observation - *"they are trying to roll left
    /// slightly before the roll happens like it might be gradual and they are
    /// trying to correct before losing it"* - is a statement about ORDER, and no
    /// 5-second sample can resolve a ramp that completes in one or two.
    ///
    /// ⚠ WHY A 5 s SAMPLE PRODUCED A FALSE NULL. A standing-bias test over 679
    /// samples found mean pre-clamp roll command -0.0115 at 60-78 m/s and
    /// -0.0046 at 78-95 m/s, sign split even, and that was read as "no
    /// uncompensated moment". Both halves of that measurement are correct and
    /// the conclusion did not follow: a transient ramp averages to zero against
    /// a sampling interval longer than the ramp. This buffer runs at the
    /// physics step.
    ///
    /// ⚠⚠ WHAT IT IS FOR, PRECISELY: for each candidate channel, the time at
    /// which it FIRST crossed its onset threshold before the event opened.
    /// Whatever moves FIRST, consistently, across several events, is the cause.
    /// If two channels move together the report says so - `Order()` returns
    /// every channel's lead time, not a winner.
    ///
    /// ⚠⚠⚠ FOUR OF THE SIX ONSET THRESHOLDS ARE THE ENGINE'S OWN CONSTANTS AND
    /// CARRY NO FREE PARAMETER:
    ///   speed      - `aircraftParameters.maxSpeed` (78.0 m/s), the same
    ///                reference the this fix bound is derived against
    ///   collective - 1.0, the engine's own `Mathf.Clamp01` at
    ///                AutopilotHelo.cs:190
    ///   rotor rpm  - `nominalRPM`, the engine's own droop onset at
    ///                AutopilotHelo.cs:104 (`Min(GetRPM() - nominalRPM, 0)`)
    ///   urgency    - &gt; 0, the engine's own `Max(urgency, 0)` at
    ///                AutopilotHelo.cs:150
    /// The remaining two are declared, not hidden:
    ///   command    - 0.5, HALF the engine's `Mathf.Clamp(-1, 1)` at
    ///                Autopilot.cs:91, i.e. "the correction has begun and has
    ///                half the range left"
    ///   sink       - MEASURED, not typed: on sortie_D68_saves.log the
    ///                inversion rate stratified by speed steps from 1.0 %
    ///                (vs &gt; -5, below cap) to 31.4 % (vs &lt; -15, below cap),
    ///                so -15 m/s is where this airframe's outcome changes.
    ///                It is a field on <see cref="Thresholds"/> so the fixture
    ///                can sweep it and nobody has to trust the number.
    ///
    /// This file imports nothing but System so the fixture can link it and
    /// execute the ordering logic with no Unity and no game install.
    /// </summary>
    internal static class AiRollRing
    {
        /// <summary>Frames held per aircraft: 3.0 s at the 50 Hz physics step.</summary>
        internal const int DefaultCapacity = 150;

        /// <summary>
        /// One physics-step sample. Deliberately a flat struct of floats - a
        /// ring of 150 of these per aircraft over 30 aircraft is ~250 kB and
        /// allocates once, so the instrument cannot become the thing that
        /// perturbs the flight it is measuring.
        /// </summary>
        internal struct Frame
        {
            public float T;                 // Time.timeSinceLevelLoad
            public float RollCmdPreClamp;   // SIGNED, pre-clamp, from the live PID
            public float RollRateDps;       // SIGNED local angular velocity z
            public float BankErrDeg;        // SIGNED roll error the PID is fed
            public float SpeedMs;
            public float Vs;                // rb.velocity.y
            public float Collective;        // controlInputs.throttle as applied
            public float RotorRpm;
            public float NominalRpm;
            public float RadarAlt;
            public float TerrainUrgency;
            public float Overspeed;
            public bool Valid;
        }

        /// <summary>
        /// Onset thresholds. Every one is a field rather than a literal in the
        /// comparison, so the fixture can prove each gate fires and prove it
        /// stops firing when the threshold is moved. A threshold inlined at its
        /// comparison site is a threshold no negative control can reach.
        /// </summary>
        internal struct Thresholds
        {
            public float SpeedMs;        // engine: aircraftParameters.maxSpeed
            public float SinkMs;         // MEASURED from the log, see class doc
            public float Collective;     // engine: Mathf.Clamp01 ceiling
            public float RpmDeficit;     // engine: nominalRPM, as a deficit of 0
            public float Urgency;        // engine: Max(urgency, 0)
            public float CommandAbs;     // half the engine's Clamp(-1, 1)
        }

        internal static Thresholds DefaultThresholds()
        {
            return new Thresholds
            {
                SpeedMs = 78.0f,
                SinkMs = -15.0f,
                Collective = 1.0f,
                RpmDeficit = 0.0f,
                Urgency = 0.0f,
                CommandAbs = 0.5f
            };
        }

        internal sealed class Ring
        {
            internal Frame[] Buf;
            internal int Head;      // next write slot
            internal int Count;     // frames held, <= Buf.Length

            /// <summary>
            /// The window copied out when an event OPENED. The ordering question
            /// is about the frames BEFORE the event, so the snapshot is taken at
            /// open; the line is emitted at close, once the event is known to
            /// have been a departure. Dumping at open would emit 444 junk
            /// windows per sortie for events that never left 60 deg of bank.
            /// </summary>
            internal Frame[] Snapshot;
            internal float SnapshotAtT;
            internal bool SnapshotArmed;
        }

        internal static Ring NewRing() { return NewRing(DefaultCapacity); }

        internal static Ring NewRing(int capacity)
        {
            if (capacity < 2) capacity = 2;
            return new Ring { Buf = new Frame[capacity], Head = 0, Count = 0 };
        }

        internal static void Push(Ring r, Frame f)
        {
            if (r == null || r.Buf == null) return;
            f.Valid = true;
            r.Buf[r.Head] = f;
            r.Head = (r.Head + 1) % r.Buf.Length;
            if (r.Count < r.Buf.Length) r.Count++;
        }

        /// <summary>Oldest-first copy of the live window.</summary>
        internal static Frame[] Ordered(Ring r)
        {
            if (r == null || r.Buf == null || r.Count == 0) return new Frame[0];
            var outp = new Frame[r.Count];
            int start = (r.Head - r.Count + r.Buf.Length) % r.Buf.Length;
            for (int i = 0; i < r.Count; i++)
                outp[i] = r.Buf[(start + i) % r.Buf.Length];
            return outp;
        }

        /// <summary>Called the frame an event opens: freeze the pre-event window.</summary>
        internal static void ArmSnapshot(Ring r, float tNow)
        {
            if (r == null) return;
            r.Snapshot = Ordered(r);
            r.SnapshotAtT = tNow;
            r.SnapshotArmed = true;
        }

        internal static void ClearSnapshot(Ring r)
        {
            if (r == null) return;
            r.Snapshot = null;
            r.SnapshotArmed = false;
        }

        /// <summary>One channel's onset within the pre-event window.</summary>
        internal struct Onset
        {
            public string Channel;
            /// <summary>True if the channel was ever on the far side of its threshold.</summary>
            public bool Fired;
            /// <summary>Time of the FIRST crossing in the window.</summary>
            public float T;
            /// <summary>Seconds between that crossing and the event opening. Larger = earlier.</summary>
            public float LeadSec;
            /// <summary>Value at the crossing frame.</summary>
            public float Value;
        }

        /// <summary>
        /// THE MEASUREMENT. Returns one <see cref="Onset"/> per channel, in the
        /// fixed order below, with its lead time ahead of the event.
        ///
        /// ⚠ It does NOT return a winner and it must not be made to. Two
        /// channels whose lead times are within one physics step of each other
        /// did not happen in an order this instrument can resolve, and the
        /// report has to say that instead of picking. <see cref="Simultaneous"/>
        /// is the predicate for exactly that case.
        /// </summary>
        internal static Onset[] Order(Frame[] win, float tEvent, Thresholds th)
        {
            var res = new Onset[6];
            res[0] = Scan(win, tEvent, "speed", 0, th);
            res[1] = Scan(win, tEvent, "sink", 1, th);
            res[2] = Scan(win, tEvent, "collective", 2, th);
            res[3] = Scan(win, tEvent, "rpmdeficit", 3, th);
            res[4] = Scan(win, tEvent, "urgency", 4, th);
            res[5] = Scan(win, tEvent, "rollcmd", 5, th);
            return res;
        }

        private static Onset Scan(Frame[] win, float tEvent, string name, int which, Thresholds th)
        {
            var o = new Onset { Channel = name, Fired = false, T = 0f, LeadSec = 0f, Value = 0f };
            if (win == null) return o;
            for (int i = 0; i < win.Length; i++)
            {
                if (!win[i].Valid) continue;
                float v;
                bool over;
                switch (which)
                {
                    case 0: v = win[i].SpeedMs; over = v >= th.SpeedMs; break;
                    case 1: v = win[i].Vs; over = v <= th.SinkMs; break;
                    case 2: v = win[i].Collective; over = v >= th.Collective; break;
                    // the engine's own droop onset: a NEGATIVE rpm deficit
                    case 3: v = win[i].RotorRpm - win[i].NominalRpm; over = v < th.RpmDeficit; break;
                    case 4: v = win[i].TerrainUrgency; over = v > th.Urgency; break;
                    default:
                        v = win[i].RollCmdPreClamp;
                        over = (v < 0f ? -v : v) >= th.CommandAbs;
                        break;
                }
                if (over)
                {
                    o.Fired = true;
                    o.T = win[i].T;
                    o.LeadSec = tEvent - win[i].T;
                    o.Value = v;
                    return o;   // FIRST crossing in the window, not the largest
                }
            }
            return o;
        }

        /// <summary>
        /// *** THE CENSORING DEFECT IN MY OWN INSTRUMENT, AND ITS FIX. ***
        ///
        /// `Scan` returns the FIRST crossing in the window, so a channel already
        /// over its threshold at the oldest retained frame reports
        /// `LeadSec == windowSec` - which is not a lead time, it is "at least the
        /// window, and unmeasured". On sortie_D69_ring.log **all 28 speed-channel
        /// onsets came back censored at exactly 2.48 s**, and because `Order()`'s
        /// caller picks the largest `LeadSec` as FIRST, a censored channel wins
        /// any uncensored one BY CONSTRUCTION. The "speed leads sink by 4 to 1"
        /// reading is therefore NOT a timing measurement; what the data actually
        /// supports is the weaker and still sufficient claim that speed CROSSED
        /// on 28 of 52 departures where sink crossed on 9.
        ///
        /// ⚠⚠ WORSE, AND THIS IS THE PART THAT BLOCKED THE DERIVATION: this fix set
        /// `th.SpeedMs = refSpeed` at DescentRollInstrument.cs:394, so the one
        /// channel that could answer "what speed does a departure START at" was
        /// blind below the very number the next pass had to replace. Five of the
        /// nineteen inversions entered below 78 m/s and the instrument cannot
        /// say at what speed.
        ///
        /// ⇒ This records the window's ENTRY STATE UNCONDITIONALLY - no
        /// threshold, no gate, nothing to be blind below. It is the antecedent
        /// sample the speed derivation needs and the event's own `maxSpeed`
        /// cannot be, because `maxSpeed` is sampled DURING the event: the nine
        /// simultaneous inversions at t = 79-84 s entered at 80.9-82.5 m/s
        /// and reached 97-100 m/s **while inverted and sinking at -63 m/s**,
        /// gaining +15 to +19 m/s from gravity after control was already lost.
        /// Pooling that with the antecedent speed is the same confounder the
        /// project correctly identified for `ownDepth(minVs)`, and it applies to
        /// `maxSpeed` with exactly equal force.
        /// </summary>
        internal static void EntryState(Frame[] win,
                                        out float entrySpeedMs,
                                        out float entryVs,
                                        out float entryRadarAlt,
                                        out float peakSpeedInWindow)
        {
            entrySpeedMs = float.NaN;
            entryVs = float.NaN;
            entryRadarAlt = float.NaN;
            peakSpeedInWindow = float.NaN;
            if (win == null) return;
            for (int i = 0; i < win.Length; i++)
            {
                if (!win[i].Valid) continue;
                if (float.IsNaN(entrySpeedMs))
                {
                    entrySpeedMs = win[i].SpeedMs;
                    entryVs = win[i].Vs;
                    entryRadarAlt = win[i].RadarAlt;
                    peakSpeedInWindow = win[i].SpeedMs;
                }
                else if (win[i].SpeedMs > peakSpeedInWindow)
                    peakSpeedInWindow = win[i].SpeedMs;
            }
        }

        /// <summary>
        /// True when an onset's lead time is pinned to the window length, i.e.
        /// the channel was ALREADY over threshold when the buffer opened and the
        /// lead is a lower bound rather than a measurement. The report must say
        /// so instead of printing a number that looks like a time.
        /// </summary>
        internal static bool LeadCensored(Onset o, float windowSec)
        {
            if (!o.Fired) return false;
            float d = o.LeadSec - windowSec;
            if (d < 0f) d = -d;
            return d <= 0.021f;        // one physics step at 60 Hz
        }

        /// <summary>
        /// True when two onsets are closer together than the instrument's own
        /// resolution, i.e. the order between them is NOT a measurement. One
        /// physics step at 50 Hz is 0.02 s; two steps is the honest floor.
        /// </summary>
        internal static bool Simultaneous(Onset a, Onset b)
        {
            if (!a.Fired || !b.Fired) return false;
            float d = a.LeadSec - b.LeadSec;
            if (d < 0f) d = -d;
            return d <= 0.04f;
        }

        /// <summary>
        /// The owner's "hanging left before it goes": mean SIGNED pre-clamp roll
        /// command over the part of the window BEFORE any channel fired, and the
        /// per-second slope across the whole window. A standing moment shows up
        /// as a non-zero mean; a RAMPING moment shows up as a slope with a mean
        /// near zero - which is the distinction the 5-second sampler could not
        /// draw and the reason its null was not a refutation.
        /// </summary>
        internal static void CommandTrend(Frame[] win, float untilT,
                                          out float meanBefore, out int nBefore,
                                          out float slopePerSec)
        {
            meanBefore = 0f; nBefore = 0; slopePerSec = 0f;
            if (win == null || win.Length < 2) return;

            double sum = 0; int n = 0;
            for (int i = 0; i < win.Length; i++)
            {
                if (!win[i].Valid || win[i].T > untilT) continue;
                sum += win[i].RollCmdPreClamp; n++;
            }
            if (n > 0) { meanBefore = (float)(sum / n); nBefore = n; }

            // least squares on the full window: slope of command against time
            double st = 0, sy = 0, stt = 0, sty = 0; int m = 0;
            for (int i = 0; i < win.Length; i++)
            {
                if (!win[i].Valid) continue;
                double t = win[i].T, y = win[i].RollCmdPreClamp;
                st += t; sy += y; stt += t * t; sty += t * y; m++;
            }
            if (m >= 2)
            {
                double den = m * stt - st * st;
                if (den > 1e-9 || den < -1e-9)
                    slopePerSec = (float)((m * sty - st * sy) / den);
            }
        }

        // ====================================================================
        // *** THE DEPARTURE CRITERION. ***
        //
        // The detector's event boundary is the engine's own
        // `Mathf.Clamp(-1, 1)` at Autopilot.cs:91 - zero free parameters, which
        // was the right choice for "is the command saturated" and the WRONG
        // choice for "did the aircraft depart". With P = 0.05 the command rails
        // at a 20 deg bank error with the aircraft dead level, and with D = 0.5
        // the rate term alone rails it at 115 deg/s, so saturation is the
        // ORDINARY state of this channel, not an exceptional one.
        //
        // ⚠ CONSEQUENCE, AND IT INVALIDATES A PUBLISHED FINDING: every event in
        // the dataset is railed BY CONSTRUCTION. "35 of the 52 events above
        // 100 deg/s have the command RAILED" is a tautology, not a measurement -
        // the sampled `satFrac` is 1.00 in every single bank-error band because
        // saturation is the entry condition.
        //
        // ⚠⚠ THE BOUNDARY IS MEASURED, FROM sortie_D68_saves.log, n = 619:
        //     bankErr   0- 60   n = 444   medSpd 12-23 m/s  medVs  -1.0   INVERTED   0
        //     bankErr  60-100   n =  71   medSpd 78.6 m/s   medVs  -3.3   INVERTED   0
        //     bankErr 100-150   n =  25   medSpd 92.2 m/s   medVs -38.7   INVERTED   0
        //     bankErr 150-181   n =  79   medSpd 86.7 m/s   medVs -39.2   INVERTED  79
        // The population is bimodal at 60 deg: below it, 444 events at taxi and
        // hover speeds with essentially no sink and not one inversion; above it,
        // 175 events at a median 82 m/s with -25 m/s of sink carrying every
        // inversion in the sortie. 60 deg is where the two populations separate,
        // and the rate floor is set at the same number so a slow drift through
        // 60 deg of bank is not counted as a departure.
        // ====================================================================

        internal const float DepartureBankDeg = 60.0f;
        internal const float DepartureRateDps = 60.0f;

        internal static bool IsDeparture(float peakBankErrDeg, float peakRateDps)
        {
            float r = peakRateDps < 0f ? -peakRateDps : peakRateDps;
            return peakBankErrDeg >= DepartureBankDeg && r >= DepartureRateDps;
        }

        /// <summary>
        /// *** THE SIGN CONVENTION, AND THE DEFECT IT REPLACES. ***
        ///
        /// Unity rotates `+X` toward `+Y` for a positive rotation about `+Z`.
        /// With the aircraft basis `+X` = right, `+Y` = up, `+Z` = forward, a
        /// POSITIVE body roll rate about `+Z` lifts the right wing, which is a
        /// roll to the LEFT; a NEGATIVE rate is a roll to the RIGHT.
        ///
        /// ⚠ THE LINE PRINTED THIS BACKWARDS - `sign = (PeakRateDps &lt; 0)
        /// ? "LEFT" : "RIGHT"` - and that single inverted label is the origin of
        /// the "108 left / 82 right" count, of its retraction, and of the
        /// conclusion that the departures had no preferred direction. Read with
        /// the engine's convention the same data says the opposite and says it
        /// overwhelmingly: of the 79 events on sortie_D68_saves.log that reach
        /// inversion, 69 roll RIGHT and 10 roll LEFT. The owner has said RIGHT
        /// from the first sortie.
        /// </summary>
        internal static string RollSignLabel(float rateDps)
        {
            if (rateDps == 0f) return "none";
            return rateDps < 0f ? "RIGHT" : "LEFT";
        }
    }
}
