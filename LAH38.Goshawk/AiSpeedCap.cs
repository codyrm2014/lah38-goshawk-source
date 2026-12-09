using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE ENGINE-FACING HALF: WHERE THE TWO BOUNDS ARE APPLIED
    /// AND WHERE THE PER-AIRCRAFT STATE LIVES. ***
    ///
    /// Every rule is in `AiSpeedCapRules`, which the fixture links. This file
    /// has no arithmetic in it beyond unit conversion - it resolves engine
    /// state, keeps per-aircraft state, and calls the pure functions.
    ///
    /// ⚠⚠ NO NEW HARMONY PATCHES. Both bounds are applied from inside the
    /// EXISTING `AiCollectiveAutoAimPatch` / `AiCollectiveBoresightPatch`
    /// postfixes, which already prefix-capture the pre-call collective and
    /// already own the clamp on this actuator. So `ExpectedPatchEntryCount`
    /// stays **14** and the SELFTEST's `14/14 patch ENTRIES bound` keeps its
    /// meaning. Adding a third pair of postfixes to the same two methods would
    /// have introduced an ordering question between our own patches for no gain.
    ///
    /// ⚠⚠⚠ PER-AIRCRAFT STATE, AND IT EXISTS BECAUSE THIS FIX PROVED THE STATIC
    /// VERSION CANNOT WORK. The owner's sortie sampled at **437 Hz against a
    /// 50 Hz physics step**, i.e. roughly NINE AI Goshawks sharing one
    /// `_lastEmit`, one `DeepestVs` and one set of counters. Two rows 3.3 s
    /// apart both read `vsAchieved ~ -60.6 m/s` at radarAlt **4.8 m** and
    /// **40.5 m** - unreachable for one airframe and obvious for two. Nothing
    /// per-aircraft can be measured off static state, so the state is keyed on
    /// the autopilot instance ID here and in the instrument.
    /// </summary>
    internal static class AiSpeedCap
    {
        /// <summary>Everything we remember about one AI Goshawk.</summary>
        internal sealed class State
        {
            /// <summary>Delivered collective on the last frame on which the
            /// engine's droop term was ZERO - the anchor the droop floor is
            /// referenced to.</summary>
            public float OnsetLever = float.NaN;
            public bool DroopWasActive;
            public AiSpeedCapRules.RollEvent Roll = AiSpeedCapRules.NewRollEvent();
            /// <summary>Lifetime completed roll events for THIS aircraft, which
            /// is the "how often" the brief asked to become first-class.</summary>
            public int RollEvents;
            public float WorstRollRateDps;
            public int Frames;
            public int SpeedCapFrames, DroopFloorFrames;
            public float LastEmit = -999f;
            /// <summary>Deepest vertical speed seen by THIS aircraft. had
            /// one static copy shared by ~nine airframes, which is how two rows
            /// 3.3 s apart both read -60.6 m/s at 4.8 m and at 40.5 m.</summary>
            public float DeepestVs = 0f;
            public string Tag = "?";

            /// <summary>
            /// pre-event ring, PER AIRCRAFT. Allocated lazily on the
            /// first frame this aircraft is fed, so an aircraft that never
            /// enters the attack path never pays for 150 frames of buffer.
            /// </summary>
            public AiRollRing.Ring Ring;
        }

        // Keyed by instance ID rather than by reference so a despawned aircraft
        // cannot keep a managed reference alive. Capped: an unbounded dictionary
        // in a 437 Hz hot path is a leak, and a leak in an instrument is how an
        // instrument becomes the defect.
        private const int MaxTracked = 64;
        private static readonly Dictionary<int, State> States = new Dictionary<int, State>();

        internal static State For(Autopilot ap)
        {
            if (ap == null) return null;
            int id = ap.GetInstanceID();
            State s;
            if (States.TryGetValue(id, out s)) return s;
            if (States.Count >= MaxTracked) return null;
            s = new State();
            var ac = ap.aircraft;
            s.Tag = "ac" + (ac != null ? ac.GetInstanceID().ToString() : "?");
            States[id] = s;
            return s;
        }

        internal static int Tracked { get { return States.Count; } }

        // ------------------------------------------------------------- refs
        private static readonly FieldInfo FRotorShafts =
            AccessTools.Field(typeof(AutopilotHelo), "rotorShafts");
        private static readonly FieldInfo FNominalRpm =
            AccessTools.Field(typeof(AutopilotHelo), "nominalRPM");
        private static readonly FieldInfo FTerrainUrgency =
            AccessTools.Field(typeof(AutopilotHelo), "terrainAvoidanceUrgency");

        private static bool _bannerDone;
        private static bool _broken;

        /// <summary>
        /// *** THE REFERENCE IS BACK TO THE LIVE ASSET MAXIMUM, 78.0 m/s.
        ///     THE DERIVED 53.333 IS RETRACTED - CORRECTLY SOLVED AND
        ///     EMPIRICALLY DESTRUCTIVE, AND MEASUREMENT OUTRANKS DERIVATION. ***
        ///
        /// Read LIVE off `aircraftParameters.maxSpeed` so a silent re-author of
        /// the asset moves the cap with it and cannot drift away from the field
        /// the inertness proof and the cross-unit agreement check are both
        /// expressed against. The gated constant is a FALLBACK only, and the
        /// banner says which one was used.
        ///
        /// ⚠ THE THREE CONFIGURATIONS, ALL FLOWN, WHICH IS WHY THIS VALUE AND
        /// NOT THE SOLVED ONE:
        ///     reference 53.33  ->  median event alt 268 m, 118 departures,
        ///                          25 inversions. BROKEN - the AI could not
        ///                          descend and wobbled at 2000 ft.
        ///     reference 78.0   ->  median event alt  80.8 m, 52 departures,
        ///                          18 inversions. 10 of 10 CAME HOME.
        ///     DISARMED         ->  median event alt  20.8 m, 18 departures,
        ///                          9 inversions, 37 events below 20 m,
        ///                          FOUR CRASHES.
        /// 78 m/s is a WINDOW, not a monotone axis: both neighbours are worse,
        /// for opposite reasons. Lower removes the descent authority the AI
        /// navigates with; absent removes the altitude the departures are
        /// survivable at.
        ///
        /// ⚠⚠⚠ AND IT OVERTURNS THIS FILE'S OWN "NEARLY INERT" FINDING, IN THE
        /// USEFUL DIRECTION. showed the 78 m/s reference removes only
        /// 3.7 % of the nose-down command at the measured inversion-entry speed
        /// and concluded it was structurally incapable of doing more. **That is
        /// true per frame and false in aggregate.** 3.7 % applied across ~53,000
        /// frames moved the median event altitude from 20.8 m to 80.8 m - a 4x
        /// change - and altitude is the quantity the owner's aircraft survive
        /// in. ⇒ **A tiny per-frame bias integrated over a sortie is not inert,
        /// and "the engagement is small" is not evidence that the engagement is
        /// pointless.** That is the central finding of this entire defect.
        ///
        /// ⚠ WHY THE ASSET IS STILL NOT RE-AUTHORED: `AutopilotHelo.cs:113,142`
        /// uses `maxSpeed` as the normaliser for `SmoothStep(0, 1, speed/maxSpeed)`
        /// and `num3 * 2 >= 1` above `maxSpeed / 2`. The bound carrying its own
        /// reference means the two can never be changed independently by
        /// accident - but since the reference is now EQUAL to the asset value,
        /// reading it live is strictly better than duplicating it.
        /// </summary>
        internal static float ReferenceSpeed(Aircraft ac, out bool fromAsset)
        {
            fromAsset = false;
            try
            {
                var p = ac != null ? ac.GetAircraftParameters() : null;
                if (p != null && p.maxSpeed > 1f)
                {
                    fromAsset = true;
                    return p.maxSpeed;
                }
            }
            catch { }
            // Fallback ONLY. The banner reports `fromAsset=false` so a sortie
            // flown on the constant is distinguishable from one flown on the
            // asset, which is the difference between a measurement and a guess.
            return AiSpeedCapRules.MaxSpeedAuthoredMs;
        }

        /// <summary>The asset's authored maximum, still read so a silent
        /// re-author is visible in the banner. NOT the cap any more.</summary>
        internal static float AssetMaxSpeed(Aircraft ac)
        {
            try
            {
                var p = ac != null ? ac.GetAircraftParameters() : null;
                if (p != null && p.maxSpeed > 1f) return p.maxSpeed;
            }
            catch { }
            return AiSpeedCapRules.MaxSpeedAuthoredMs;
        }

        /// <summary>Mean RPM and the autopilot's own `nominalRPM`, read off the
        /// same shafts the autopilot reads. NaN when unresolvable - and a NaN
        /// propagates to "no bound", never to a guessed bound.</summary>
        internal static void ReadRotor(AutopilotHelo ap, out float meanRpm,
                                       out float nominalRpm)
        {
            meanRpm = float.NaN;
            nominalRpm = float.NaN;
            try
            {
                var shafts = FRotorShafts != null
                    ? FRotorShafts.GetValue(ap) as RotorShaft[] : null;
                if (shafts == null || shafts.Length == 0) return;
                float sum = 0f; int n = 0;
                for (int i = 0; i < shafts.Length; i++)
                {
                    if (shafts[i] == null) continue;
                    sum += shafts[i].GetRPM();
                    n++;
                }
                if (n == 0) return;
                meanRpm = sum / n;
                if (FNominalRpm != null)
                    nominalRpm = Convert.ToSingle(FNominalRpm.GetValue(ap));
            }
            catch { }
        }

        internal static float ReadTerrainUrgency(AutopilotHelo ap)
        {
            try
            {
                if (FTerrainUrgency == null) return float.NaN;
                return Convert.ToSingle(FTerrainUrgency.GetValue(ap));
            }
            catch { return float.NaN; }
        }

        /// <summary>
        /// The engine's own droop term for a path, INCLUDING the gate that path
        /// actually has. ⚠ The instrument modelled neither the per-path
        /// coefficient nor `AutoAim`'s 7 m altitude gate, which is why it
        /// reported a -44.849 droop term on a frame at radarAlt 4.8 m where the
        /// engine applied exactly zero.
        /// </summary>
        internal static float EngineDroopTerm(string which, float meanRpm,
                                              float nominalRpm, float radarAlt)
        {
            if (float.IsNaN(meanRpm) || float.IsNaN(nominalRpm)) return 0f;
            float deficit = meanRpm - nominalRpm;
            if (deficit >= 0f) return 0f;
            if (which == "boresight")
                return deficit * AiSpeedCapRules.EngineDroopGainBoresight;
            // AutoAim: gated off at or below 7 m radarAlt (AutopilotHelo.cs:186)
            if (radarAlt <= AiSpeedCapRules.DroopGateRadarAltM) return 0f;
            return deficit * AiSpeedCapRules.EngineDroopGainAutoAim;
        }

        /// <summary>
        /// *** THE ONE ENTRY POINT. Called from both existing AI postfixes,
        /// AFTER `AiCollective.Limit` has applied the ceiling and down-rate,
        /// so this composes with them instead of racing them. ***
        ///
        /// Returns the collective the aircraft should get. Also writes the
        /// bounded pitch command, and feeds the roll-event detector.
        ///
        /// NEVER THROWS, and latches itself off on the first exception: a bound
        /// that can take the aircraft down is worse than no bound.
        /// </summary>
        internal static float Apply(string which, AutopilotHelo ap, Aircraft ac,
                                    ControlInputs ci, float deliveredCollective,
                                    float dt)
        {
            if (_broken || ap == null || ac == null || ci == null)
                return deliveredCollective;
            try
            {
                return ApplyCore(which, ap, ac, ci, deliveredCollective, dt);
            }
            catch (Exception e)
            {
                _broken = true;
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(
                        "[ai-bounds] the this fix bounds THREW and have LATCHED OFF for the rest "
                        + "of this session. The aircraft keeps the engine's own unbounded "
                        + "behaviour plus the ceiling/down-rate, which are in a different "
                        + "file and are unaffected: " + e);
                return deliveredCollective;
            }
        }

        private static float ApplyCore(string which, AutopilotHelo ap, Aircraft ac,
                                       ControlInputs ci, float delivered, float dt)
        {
            var st = For(ap);
            if (st == null) return delivered;
            st.Frames++;

            if (!_bannerDone && GoshawkPlugin.Log != null)
            { _bannerDone = true; GoshawkPlugin.Log.LogInfo(Banner(ac)); }

            float speed = ac.speed;
            float radarAlt = ac.radarAlt;
            bool fromAsset;
            float refSpeed = ReferenceSpeed(ac, out fromAsset);

            // ---------------------------------------------------- ① SPEED CAP
            float overspeed = AiSpeedCapRules.Overspeed(speed, refSpeed);
            if (overspeed > AiSpeedCapRules.PeakOverspeedSeen)
                AiSpeedCapRules.PeakOverspeedSeen = overspeed;

            if (AiSpeedCapRules.SpeedCapArmed && overspeed > 0f)
            {
                float before = ci.pitch;
                float after = AiSpeedCapRules.BoundNoseDown(before, speed, refSpeed);
                if (Mathf.Abs(after - before) > 1e-6f)
                {
                    ci.pitch = after;
                    st.SpeedCapFrames++;
                    AiSpeedCapRules.SpeedCapFrames++;
                    float removed = before - after;        // nose-down removed, >= 0
                    if (removed > AiSpeedCapRules.LargestNoseDownRemoved)
                        AiSpeedCapRules.LargestNoseDownRemoved = removed;
                }
            }

            // -------------------------------------------------- ② DROOP FLOOR
            float meanRpm, nominalRpm;
            ReadRotor(ap, out meanRpm, out nominalRpm);
            float droopEngine = EngineDroopTerm(which, meanRpm, nominalRpm, radarAlt);
            bool droopActive = droopEngine < 0f;

            if (!droopActive)
            {
                // Not drooping: this frame's delivered lever is the anchor the
                // NEXT droop event will be measured from.
                st.OnsetLever = delivered;
                st.DroopWasActive = false;
            }
            else
            {
                if (!st.DroopWasActive)
                {
                    st.DroopWasActive = true;
                    // onset anchor is whatever the last clean frame left; if the
                    // very first frame we ever see is already drooping there is
                    // no anchor and the bound stays inert rather than guessing.
                }
                if (AiSpeedCapRules.DroopBoundArmed && !float.IsNaN(st.OnsetLever))
                {
                    float after = AiSpeedCapRules.ApplyDroopFloor(
                        delivered, st.OnsetLever, meanRpm, nominalRpm,
                        AiCollective.Ceiling, true);
                    if (after - delivered > 1e-6f)
                    {
                        float restored = after - delivered;
                        delivered = after;
                        st.DroopFloorFrames++;
                        AiSpeedCapRules.DroopFloorFrames++;
                        if (restored > AiSpeedCapRules.LargestDroopLeverRestored)
                            AiSpeedCapRules.LargestDroopLeverRestored = restored;
                    }
                }
            }

            // --------------------------------- ③ feed the roll event detector
            DescentRollInstrument.FeedRollEvent(which, ap, ac, st, droopActive,
                                                droopEngine, meanRpm, nominalRpm,
                                                overspeed, refSpeed, dt);
            return delivered;
        }

        internal static string Banner(Aircraft ac)
        {
            bool fromAsset;
            float refSpeed = ReferenceSpeed(ac, out fromAsset);
            float assetMax = AssetMaxSpeed(ac);
            float nominalGuess = 419.4f;
            return "[ai-bounds] *** THE SPEED CAP IS RESTORED TO THE REFERENCE AND "
                + "ARMED BY DEFAULT. THE 53.333 m/s REFERENCE IS REJECTED. *** "
                + "THIS BUILD: speedCap="
                + (AiSpeedCapRules.SpeedCapArmed
                    ? "ARMED at reference " + refSpeed.ToString("0.0") + " m/s = "
                      + (refSpeed * AiSpeedCapRules.KnotsPerMs).ToString("0") + " kt"
                    : "*** DISARMED - " + AiSpeedCapRules.SpeedCapArmEnv + " IS SET TO A "
                      + "NEGATIVE IN THE ENVIRONMENT. THIS IS THE 4-CRASH CONFIGURATION. "
                      + "CLEAR THAT VARIABLE ***")
                + ", droopFloor="
                + (AiSpeedCapRules.DroopBoundArmed ? "ARMED" : "DISARMED")
                + ", reference read "
                + (fromAsset
                    ? "LIVE off aircraftParameters.maxSpeed"
                    : "*** FROM THE FALLBACK CONSTANT - the asset read FAILED, say so in "
                      + "the report ***")
                + ". *** THREE CONFIGURATIONS HAVE BEEN FLOWN AND 78 m/s IS A WINDOW WITH "
                + "BOTH NEIGHBOURS WORSE: at reference 53.33 the median event altitude was "
                + "268 m with 118 departures and the AI could not descend at all (\"they "
                + "are flying at 2000 ft now and just kinda flipping around and "
                + "wobbling\"); at reference 78.0 it was 80.8 m with 52 departures and "
                + "10 of 10 came home; DISARMED it was 20.8 m with only 18 departures and "
                + "FOUR CRASHES (\"they just werent keeping high\"). "
                + "⚠⚠⚠ DEPARTURE COUNT IS NOT THE OUTCOME VARIABLE - ALTITUDE IS. The "
                + "configuration with the FEWEST departures killed four aircraft. "
                + "⚠⚠ AND THIS RETRACTS THIS FILE'S OWN \"NEARLY INERT\" FINDING, IN THE "
                + "USEFUL DIRECTION: the 78 m/s reference removes only "
                + AiSpeedCapRules.D68LargestNoseDownRemoved.ToString("0.000")
                + " of the nose-down command at the speed inversions start, which read "
                + "as structurally incapable of doing more. TRUE PER FRAME, FALSE IN "
                + "AGGREGATE: integrated over " + AiSpeedCapRules.D69SpeedCapFrames
                + " frames it moved the median event altitude "
                + AiSpeedCapRules.AltitudeGainRatio.ToString("0.0")
                + "x, from 20.8 m to 80.8 m. A TINY PER-FRAME BIAS INTEGRATED OVER A SORTIE "
                + "IS NOT INERT. "
                + "⚠ WHY 53.333 IS REJECTED, TWO INDEPENDENT REASONS: (1) EMPIRICAL - it "
                + "removed 0.564 of the nose-down command, and above maxSpeed/2 = 39 m/s "
                + "that command is the AI's SOLE descent authority, because the AutoAim "
                + "collective is num8 == num7 = Clamp01(0.5 + magnitude*0.001 - speed*0.02) "
                + "EXACTLY - a function of RANGE AND SPEED ONLY with every altitude term "
                + "gone from the loop. \"A helicopter descends on the collective, "
                + "untouched\" is FALSE for this AI. In a helicopter the nose attitude "
                + "controls BOTH forward speed AND descent; they are the same axis, so "
                + "bounding it for speed necessarily removes descent, and that is physics "
                + "rather than a bug to tune around. (2) ITS SOURCE IS DEAD CODE - the "
                + "53.333 was solved by inverting Clamp01(80/ref - 1) = 0.5 out of "
                + "AutopilotHelo.cs:86, and :90 overwrites controlInputs.throttle "
                + "UNCONDITIONALLY two lines later, on every aircraft including the Ibis. "
                + "That literal never reaches the rotor. A derivation from an unexecuted "
                + "statement is not a derivation. (Related: controlInputs.throttle IS the "
                + "collective - RotorShaft.cs:511,516,539 - so capping it would cap LIFT, "
                + "which is why the throttle-actuator variant was NOT built either.) "
                + "⚠ SPEED IS ALSO NOT THE CHANNEL: the uncensored ENTRY entrySpeed field "
                + "read median 62.7 m/s (n=344) with the cap crushing cruise below 80, and "
                + "departures still MORE THAN DOUBLED - the kill condition this project "
                + "specified in advance, and it FIRED. The cap earns its place by raising "
                + "the ALTITUDE events happen at, not by preventing them. "
                + "The bound shape is unchanged: Lerp(pitch, Min(pitch,0), "
                + "Clamp01(speed/ref - 1)), the engine's OWN overspeed scalar from "
                + "AutopilotPlane.cs:61, NOSE-UP NEVER TOUCHED, and identically inert at "
                + "approachSpeed " + AiSpeedCapRules.ApproachSpeedMs.ToString("0")
                + " and landingSpeed " + AiSpeedCapRules.LandingSpeedMs.ToString("0")
                + " so no altitude gate is needed. ⚠ CAPABILITY GATE, authority "
                + "limb at this reference evaluated at the 83.4 m/s the test-sortie actually "
                + "flew: "
                + AiSpeedCapRules.DescentAuthorityRemaining(
                      AiSpeedCapRules.D70ObservedMaxSpeedMs, refSpeed).ToString("0.000")
                + " against a MEASURED floor of "
                + AiSpeedCapRules.DescentAuthorityFloor.ToString("0.00")
                + " (the midpoint of the bracket between the 0.662 that flew and the 0.436 "
                + "that broke - NOT an engine literal, because the line it used to cite is "
                + "dead) => "
                + (AiSpeedCapRules.AuthorityLimbHolds(
                      AiSpeedCapRules.D70ObservedMaxSpeedMs, refSpeed)
                   ? "authority limb HOLDS"
                   : "*** AUTHORITY LIMB RED - DO NOT FLY THIS REFERENCE ***")
                + ", and the sortie's own median event altitude must come back above "
                + AiSpeedCapRules.EventAltitudeFloorM.ToString("0")
                + " m or the bound is doing the DISARMED failure in a new costume. "
                + "*** DROOP FLOOR: coefficient " + nominalGuess.ToString("0")
                + " -> derived gain 2/nominalRPM = "
                + AiSpeedCapRules.DerivedDroopGain(nominalGuess).ToString("0.000000")
                + " per RPM, because rotor thrust goes as omega^2 "
                + "(SwashRotor.cs:316,327,351: lift = liftNumber*AoA*|omega*r|^2) so the "
                + "lever a deficit is entitled to remove is 2*deficit/nominal. The engine "
                + "uses 1.0/RPM on AutoAim ("
                + AiSpeedCapRules.EngineDroopOverscale(nominalGuess,
                      AiSpeedCapRules.EngineDroopGainAutoAim).ToString("0")
                + "x too large) and 1.5/RPM on BoresightAim ("
                + AiSpeedCapRules.EngineDroopOverscale(nominalGuess,
                      AiSpeedCapRules.EngineDroopGainBoresight).ToString("0")
                + "x). ⚠⚠ THE DROOP EVENTS DO NOT CORRELATE WITH THE DEPARTURES - 12 of the "
                + "14 logged were a 0.2 s burst at 3-4 m/s during spin-up, 1 was the impact "
                + "itself at 4.8 m AGL with a 4.2 deg/s roll rate, and the whole -117 deg/s "
                + "burst carried droopTerm 0.000. THIS BOUND IS A CORRECTNESS FIX AND IS NOT "
                + "CLAIMED TO REDUCE THE ROLLS. ⚠ Scoped by jsonKey: both relays are "
                + "engine-wide literals in AutopilotHelo and the Chicane flies the identical "
                + "coefficient-1.0 relay without departing, so the relay alone is NOT "
                + "sufficient and our rotor's droop is the difference - which is rotor power, "
                + "and rotor power is closed. ⚠ the speed cap is OPT-IN - arm with "
                + AiSpeedCapRules.SpeedCapArmEnv + "=1 (and read the capability line above "
                + "first); disarm the droop floor with "
                + AiSpeedCapRules.DroopBoundArmEnv + "=0 (restart, no rebuild).";
        }

        /// <summary>
        /// The end-of-sortie accounting the owner greps. ⚠ These are OBSERVED
        /// engagement counts, not "a bound was added": a bound that never
        /// changed a value is not known to do anything, which is the assertion
        /// shape this project keeps shipping.
        /// </summary>
        internal static string Report()
        {
            return "[ai-bounds] OBSERVED: speedCapFrames="
                + AiSpeedCapRules.SpeedCapFrames
                + " largestNoseDownRemoved="
                + AiSpeedCapRules.LargestNoseDownRemoved.ToString("0.000")
                + " peakOverspeed=" + AiSpeedCapRules.PeakOverspeedSeen.ToString("0.000")
                + " | droopFloorFrames=" + AiSpeedCapRules.DroopFloorFrames
                + " largestLeverRestored="
                + AiSpeedCapRules.LargestDroopLeverRestored.ToString("0.000")
                + " | rollEventsClosed=" + AiSpeedCapRules.RollEventsClosed
                + " aircraftTracked=" + Tracked
                + (AiSpeedCapRules.SpeedCapFrames == 0
                    ? (AiSpeedCapRules.SpeedCapArmed
                        ? "  *** THE SPEED CAP IS ARMED AND NEVER ENGAGED: either no AI "
                          + "Goshawk exceeded the reference, or the bound is not reaching the "
                          + "pitch channel. A zero here is NOT evidence it works ***"
                        : "  *** THE SPEED CAP IS DISARMED - " + AiSpeedCapRules.SpeedCapArmEnv
                          + " is set to a negative in the environment. THIS IS THE "
                          + "CONFIGURATION THAT CRASHED FOUR AIRCRAFT (median event altitude "
                          + "20.8 m against 80.8 m armed). CLEAR THAT VARIABLE ***")
                    : "")
                + (AiSpeedCapRules.DroopFloorFrames == 0
                    ? "  *** THE DROOP FLOOR NEVER ENGAGED - expected, droop was 1.0% of "
                      + "frames last sortie ***" : "");
        }
    }
}
