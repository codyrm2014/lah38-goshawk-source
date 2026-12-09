using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** FITTING THE RADAR MUST **ADD** THE AIR PICTURE, NOT **SWAP**
    /// THE SCOPE OFF THE GROUND PICTURE. ***
    ///
    /// The defect, read out of the engine rather than observed in flight -
    /// which is why it has to be gated rather than flown for:
    ///
    ///     TacScreen.cs:94   if (aircraft.radar != null) {
    ///     TacScreen.cs:96       scanLine.enabled = true;
    ///     TacScreen.cs:97       aircraft.radar.onScan += TacScreen_OnRadarScan;
    ///                       } else {
    ///     TacScreen.cs:101      scanLine.enabled = false;
    ///     TacScreen.cs:102      opticalScanner =
    ///                             aircraft.gameObject
    ///                               .GetComponentInChildren&lt;TargetDetector&gt;();
    ///     TacScreen.cs:103      opticalScanner.onScan += TacScreen_OnOpticalScan;
    ///                       }
    ///
    /// *** THE RADAR BRANCH LEAVES `opticalScanner` NULL AND LEAVES
    /// `TacScreen_OnOpticalScan` UNSUBSCRIBED. *** It is an if/else, not an
    /// if/if. So the tactical scope's SOURCE is swapped from the EOTS to the
    /// radar - and this fix established that only `Aircraft` and `Missile` implement
    /// `IRadarReturn`, so the radar is air-only BY CONSTRUCTION and can never
    /// hold a ground return.
    ///
    /// ⇒ WITHOUT THIS POSTFIX, FITTING THE RADAR MAKES THE SCOPE **STOP
    /// DRAWING GROUND CONTACTS**. On a scout that is strictly worse than having
    /// no radar, and it is the same class of regression as the collective
    /// floor: a change whose cost was proved and whose SAFETY was not.
    ///
    /// ⚠ THIS IS WHY THE RADAR WAS NOT CLEARED TO DEPLOY AT THIS FIX. The `.nobp`
    /// the owner is flying is the PRE-RADAR package on purpose.
    ///
    /// ====================================================================
    /// WHAT IT DOES - FOUR STATEMENTS
    /// ====================================================================
    ///   1. scoped by `jsonKey`, so no other aircraft's canvas is touched;
    ///   2. acts ONLY on the radar branch (`aircraft.radar != null`) - with no
    ///      radar, vanilla already wired the EOTS correctly and there is
    ///      nothing to add;
    ///   3. sets the private `opticalScanner` field to the EOTS;
    ///   4. subscribes the private `TacScreen_OnOpticalScan` to that EOTS's
    ///      `onScan`, so BOTH handlers are live and BOTH pictures reach the
    ///      scope.
    ///
    /// ====================================================================
    /// ⚠⚠ THE SENSOR IS SELECTED BY **EXCLUDING** Radar-DERIVED COMPONENTS.
    /// ====================================================================
    /// `Radar : TargetDetector` (`Radar.cs:5`) and after this fix **both components
    /// live on the same GameObject** - the aircraft ROOT, because this fix proved the
    /// root is one of only two stations `AeroPart.CreateRB` cannot detach, and
    /// hosted the Radar there for the identical reason.
    ///
    /// So `GetComponentInChildren&lt;TargetDetector&gt;()` would return WHICHEVER
    /// OF THE TWO SITS FIRST IN THE COMPONENT LIST - and that order is decided
    /// by the order `GoshawkBuild` happened to call `AddComponent`, nowhere
    /// else. A fix that works because of declaration order is the
    /// slot-index defect wearing new clothes: green today, green for a reason
    /// nobody wrote down, and silently inverted the first time two lines move in
    /// a 28,000-line build script. `TacScreenBothPicturesRules.SelectOpticalScanner`
    /// is order-invariant by construction and REFUSES on 0 or 2+ candidates
    /// rather than guessing, and a unit test proves the
    /// invariance by running BOTH component orders through both selectors.
    ///
    /// ====================================================================
    /// ⚠ NO LEAK, AND IT IS THE ENGINE THAT CLEANS UP
    /// ====================================================================
    /// `TacScreen.OnDestroy` (`TacScreen.cs:125-127`) does
    ///     if (opticalScanner != null) opticalScanner.onScan -= TacScreen_OnOpticalScan;
    /// Because we set THAT field and subscribe a delegate over THAT method with
    /// THAT instance as its target, the engine's own `-=` matches ours by
    /// delegate equality (same target + same method) and removes it. We add no
    /// teardown of our own, which is the right amount of code: a second
    /// unsubscribe path is a second place the two of us could disagree.
    ///
    /// ====================================================================
    /// ⚠ ONE HONEST COSMETIC LIMIT, STATED RATHER THAN HIDDEN
    /// ====================================================================
    /// `TacScreen.Update` (`TacScreen.cs:285-300`) calls `ScanOptical()` only
    /// when `aircraft.radar == null`; with a radar fitted it calls `ScanRadar()`
    /// while the radar is ACTIVATED and neither while it is switched OFF. Both
    /// routines do the same `iconLayer` heading de-rotation. ⇒ WITH THE RADAR
    /// SWITCHED OFF, ground icons are drawn correctly at scan time but their
    /// heading compensation is not refreshed, so they drift with the aircraft's
    /// heading over their 3-second life. The contacts are PRESENT and in the
    /// right place at the moment of the scan; only the de-rotation is stale.
    /// This is NOT fixed here on purpose: the alternative is patching `Update`,
    /// a per-frame method shared by every aircraft in the game, to get a
    /// cosmetic improvement on one switch position. Recorded as a known limit,
    /// not claimed as working.
    ///
    /// ⚠ DISTURBS NOTHING FROM THIS FIX/. This is an ADDITIONAL postfix on
    /// `TacScreen.Initialize` alongside `MfdRadarPagePatch` - Harmony runs both,
    /// neither reads the other's state, and this fix's suppression is about the
    /// target-cam OVERLAY while this is about the scope's SOURCE. The
    /// `[tac-both]` log line is new and separate from the telemetry
    /// line.
    /// </summary>
    internal static class TacScreenBothPictures
    {
        /// <summary>*** THE GREP TOKEN FOR THE IN-FLIGHT CONSEQUENCE. ***</summary>
        internal const string LogTag = "[tac-both]";

        /// <summary>Set this to leave the scope on vanilla behaviour (radar
        /// only, no ground picture). Exists so the owner can reproduce the
        /// regression deliberately rather than only read about it.</summary>
        internal const string VanillaScopeEnv = "GOSHAWK_TAC_VANILLA_SCOPE";

        /// <summary>Canvases wired. One on a local sortie in a Goshawk with a
        /// radar fitted; zero otherwise.</summary>
        internal static int Wired;

        /// <summary>Scans observed, and the ground/air contact counts the scope
        /// actually received. `GroundContactsSeen` staying at 0 across a whole
        /// sortie with the radar fitted IS the regression.</summary>
        internal static int OpticalScans, RadarScans,
                            GroundContactsSeen, AirContactsSeen,
                            BothPicturesScans;

        // ---------------------------------------------------------------- refs
        private static readonly FieldInfo FOpticalScanner =
            AccessTools.Field(typeof(TacScreen), "opticalScanner");
        private static readonly MethodInfo MOnOpticalScan =
            AccessTools.Method(typeof(TacScreen), "TacScreen_OnOpticalScan");

        internal static string[] RequiredTacScreenMembers
            => TacScreenBothPicturesRules.RequiredTacScreenMembers;

        internal static bool AllMembersResolved =>
            FOpticalScanner != null && MOnOpticalScan != null;

        internal static bool ShouldApply(string aircraftJsonKey)
            => TacScreenBothPicturesRules.ShouldApply(
                   aircraftJsonKey, SalvoOrder.GoshawkJsonKey);

        /// <summary>
        /// *** THE SELECTOR. EXCLUSION, NEVER "THE FIRST ONE". ***
        /// Enumerates every `TargetDetector`-derived component on the aircraft,
        /// drops every `Radar`-derived one (and, belt-and-braces, the component
        /// sitting in `Unit.radar` by REFERENCE), and hands the remaining
        /// candidates to the pure order-invariant rule.
        /// </summary>
        internal static TargetDetector SelectEots(Aircraft ac, out string detail)
        {
            detail = "";
            if (ac == null) return null;

            // ⚠ `true` includes inactive components. A detector that is present
            // but disabled is still the EOTS, and silently skipping it would
            // turn "the sensor is switched off" into "the sensor does not
            // exist" - two very different findings.
            var all = ac.gameObject.GetComponentsInChildren<TargetDetector>(true)
                        .Where(c => c != null).ToList();

            var isRadar = all.Select(c => c is Radar
                                          || ReferenceEquals(c, ac.radar)).ToList();

            int idx = TacScreenBothPicturesRules.SelectOpticalScanner(isRadar);

            detail = "candidates=[" + string.Join(", ", all.Select((c, i) =>
                         c.GetType().Name + "@'" + c.gameObject.name + "'"
                         + (isRadar[i] ? " RADAR-EXCLUDED" : " eots")))
                     + "] -> "
                     + (idx < 0 ? "REFUSED" : all[idx].GetType().Name
                                              + "@'" + all[idx].gameObject.name + "'")
                     + "  (naive GetComponentInChildren<TargetDetector>() would have "
                     + "returned " + (all.Count == 0 ? "null"
                         : all[0].GetType().Name + "@'" + all[0].gameObject.name + "'"
                           + (isRadar[0] ? " - *** THE RADAR, i.e. THE AIR PICTURE "
                                           + "TWICE AND NO GROUND PICTURE ***" : ""))
                     + ")";

            return idx < 0 ? null : all[idx];
        }

        /// <summary>
        /// Wire one freshly-initialised tac canvas. Returns the human-readable
        /// outcome for the log; never throws.
        /// </summary>
        internal static string Wire(TacScreen ts, Aircraft ac)
        {
            if (ts == null || ac == null) return "no TacScreen or no Aircraft";

            if (!string.IsNullOrEmpty(
                    Environment.GetEnvironmentVariable(VanillaScopeEnv)))
                return "*** " + VanillaScopeEnv + " IS SET: the scope is left on VANILLA "
                       + "behaviour. With a radar fitted that means the radar is the scope's "
                       + "ONLY source and THE GROUND PICTURE IS GONE - the regression, "
                       + "reproduced deliberately. ***";

            if (!AllMembersResolved)
                return "*** A `TacScreen` MEMBER DID NOT RESOLVE - the scope will show the "
                       + "AIR picture only and the ground picture will be MISSING. Required: "
                       + string.Join(", ", RequiredTacScreenMembers)
                       + " (opticalScanner=" + (FOpticalScanner != null)
                       + ", TacScreen_OnOpticalScan=" + (MOnOpticalScan != null) + ") ***";

            // ---- 2. ONLY THE RADAR BRANCH NEEDS US ------------------------
            // `Unit.radar` is typed `TargetDetector`, not `Radar`
            // (`Unit.cs:254`), and `Radar.Awake` assigns it (`Radar.cs:66`).
            // This is the SAME field `TacScreen.Initialize:94` branches on, read
            // the same way, so our branch test cannot disagree with the
            // engine's.
            if (ac.radar == null)
                return "no radar on this aircraft, so `TacScreen.Initialize` took its ELSE "
                       + "branch and wired the EOTS itself. Nothing to add - vanilla is "
                       + "correct here and must stay correct.";

            // ---- 3. THE SENSOR, BY EXCLUSION -----------------------------
            string sel;
            var eots = SelectEots(ac, out sel);
            if (eots == null)
                return "*** NO UNAMBIGUOUS NON-RADAR `TargetDetector` ON THIS AIRCRAFT. "
                       + "REFUSING to guess: wiring the Radar in as the 'optical' scanner "
                       + "would make the scope read the AIR picture twice and report success, "
                       + "which is the failure this whole file exists to prevent. The ground "
                       + "picture will be MISSING on the scope. " + sel + " ***";

            // ---- 4. THE FIELD, THEN THE SUBSCRIPTION ---------------------
            // ⚠ BOTH, AND IN THIS ORDER. `TacScreen_OnOpticalScan` dereferences
            // `opticalScanner` unguarded at `TacScreen.cs:219`, so a
            // subscription that lands before the field is set would throw on any
            // scan that beat the assignment.
            var alreadyWired = FOpticalScanner.GetValue(ts) as TargetDetector;
            if (alreadyWired != null)
                return "`opticalScanner` is ALREADY '" + alreadyWired.GetType().Name
                       + "' - somebody (another patch, or a future engine build that made "
                       + "this an if/if) got here first. Doing nothing rather than "
                       + "double-subscribing. " + sel;

            FOpticalScanner.SetValue(ts, eots);

            var handler = (Action)Delegate.CreateDelegate(typeof(Action), ts, MOnOpticalScan);
            eots.onScan += handler;

            // Our own observer, for the consequence line. Registered AFTER the
            // engine's handler so the counts describe a scan the scope has
            // already drawn.
            eots.onScan += () => { try { OnOpticalScan(ts, ac, eots); } catch { } };
            if (ac.radar != null)
                ac.radar.onScan += () => { try { OnRadarScan(ac); } catch { } };

            Wired++;

            return "WIRED on '" + ts.gameObject.name + "': opticalScanner <- "
                   + eots.GetType().Name + "@'" + eots.gameObject.name
                   + "', TacScreen_OnOpticalScan subscribed to its onScan. BOTH pictures now "
                   + "reach the scope: radar (air only - only Aircraft and Missile implement "
                   + "IRadarReturn) AND the EOTS (ground AND air). ⚠ Vanilla's radar branch "
                   + "left this field null and this handler unsubscribed, which SWAPPED the "
                   + "scope off the ground picture instead of adding to it. " + sel
                   + "  [teardown: TacScreen.OnDestroy's own `opticalScanner.onScan -= "
                   + "TacScreen_OnOpticalScan` removes our delegate by equality - same "
                   + "target, same method]";
        }

        // ------------------------------------------------------- the observers
        private static void OnRadarScan(Aircraft ac)
        {
            RadarScans++;
            var drawn = Snapshot(ac != null ? ac.radar : null);
            foreach (var c in drawn) if (c.IsAir) AirContactsSeen++; else GroundContactsSeen++;
        }

        private static void OnOpticalScan(TacScreen ts, Aircraft ac, TargetDetector eots)
        {
            OpticalScans++;

            // What the scope actually drew this scan, from BOTH subscribed
            // sources, classified by the engine's own air criterion.
            var fromRadar = Snapshot(ac != null ? ac.radar : null);
            var fromEots = Snapshot(eots);

            var scanner = FOpticalScanner.GetValue(ts) as TargetDetector;
            var drawn = TacScreenBothPicturesRules.ScopeDraws(
                radarSubscribed: ac != null && ac.radar != null,
                radarTargets: fromRadar,
                opticalSubscribed: true,
                opticalScannerNonNull: scanner != null,
                opticalTargets: fromEots);

            foreach (var c in drawn) if (c.IsAir) AirContactsSeen++; else GroundContactsSeen++;

            bool both = TacScreenBothPicturesRules.BothPicturesReachTheScope(drawn);
            bool regression = TacScreenBothPicturesRules.IsTheRegression(
                                  ac != null && ac.radar != null, drawn);
            if (both) BothPicturesScans++;

            if (GoshawkPlugin.Log == null) return;

            // Throttled: one line per 20 optical scans once it is working, every
            // line while it is not. A per-scan log on a 1-2 s interval would
            // bury the telemetry line the owner parses.
            bool verbose = !both || regression || BothPicturesScans <= 3
                           || OpticalScans % 20 == 0;
            if (!verbose) return;

            string line = LogTag
                + " opticalScan#" + OpticalScans
                + " radarScans=" + RadarScans
                + " | opticalScanner=" + (scanner == null ? "NULL"
                      : scanner.GetType().Name + "@'" + scanner.gameObject.name + "'")
                + " | radar=" + (ac == null || ac.radar == null ? "NONE"
                      : ac.radar.GetType().Name)
                + " | thisScan ground=" + drawn.Count(c => !c.IsAir)
                + " air=" + drawn.Count(c => c.IsAir)
                + " (radarSrc=" + fromRadar.Count + " eotsSrc=" + fromEots.Count + ")"
                + " | cumulative ground=" + GroundContactsSeen
                + " air=" + AirContactsSeen
                + " bothPicturesScans=" + BothPicturesScans
                + " | CONSEQUENCE(a GROUND contact AND an AIR contact reached the scope)="
                + (drawn.Count == 0 ? "n/a (nothing in range)" : both.ToString());

            if (regression)
                GoshawkPlugin.Log.LogError(
                    line + "  *** THE SCOPE HAS CONTACTS AND EVERY ONE OF THEM IS AIRBORNE "
                    + "WHILE A RADAR IS FITTED. That is the regression: the radar SWAPPED "
                    + "the scope off the ground picture instead of adding to it. DO NOT report "
                    + "'the radar works' - a scout whose scope cannot see the ground is worse "
                    + "off than one with no radar. ***");
            else
                GoshawkPlugin.Log.LogInfo(line);
        }

        /// <summary>
        /// A detector's current contacts, classified GROUND/AIR by the engine's
        /// own criterion: `IRadarReturn` is implemented by exactly `Aircraft` and
        /// `Missile`, which is precisely why a radar cannot hold a ground
        /// return. Classifying by `is Aircraft || is Missile` would be a second,
        /// drifting definition of the same fact.
        /// </summary>
        private static List<TacScreenBothPicturesRules.Contact> Snapshot(TargetDetector d)
        {
            var outp = new List<TacScreenBothPicturesRules.Contact>();
            if (d == null || d.detectedTargets == null) return outp;
            foreach (var u in d.detectedTargets)
            {
                if (u == null) continue;
                outp.Add(new TacScreenBothPicturesRules.Contact(
                    u.name, u is IRadarReturn));
            }
            return outp;
        }
    }

    /// <summary>
    /// ⚠ POSTFIX, NOT A PREFIX, AND IT IS LOAD-BEARING FOR A DIFFERENT REASON
    /// THAN THIS FIX'S.
    ///
    /// this fix's postfix position matters because of multicast ORDER. This one
    /// matters because of STATE: a PREFIX would run before
    /// `TacScreen.Initialize` had taken its radar branch, so setting
    /// `opticalScanner` there would be OVERWRITTEN on the no-radar path (where
    /// `Initialize` assigns the field itself at `TacScreen.cs:102`) and would
    /// race the `scanLine` setup on the radar path. Running after `Initialize`
    /// returns means we read the branch the engine ACTUALLY took - via the same
    /// `aircraft.radar` field it tested - rather than predicting it.
    ///
    /// ⚠ A SECOND POSTFIX ON THE SAME METHOD IS INTENTIONAL AND SAFE.
    /// `MfdRadarPagePatch` also postfixes `TacScreen.Initialize`; Harmony
    /// composes multiple postfixes on one target and neither reads the other's
    /// state. suppresses the target-cam OVERLAY; this sets the scope's
    /// SOURCE. They are disjoint by construction and the fixture asserts both
    /// patch classes name the same unambiguous target.
    /// </summary>
    [HarmonyPatch(typeof(TacScreen), "Initialize")]
    internal static class TacScreenBothPicturesPatch
    {
        private static void Postfix(TacScreen __instance, Aircraft aircraft)
        {
            try
            {
                if (aircraft == null) return;
                var def = aircraft.definition;
                if (def == null) return;
                if (!TacScreenBothPictures.ShouldApply(def.jsonKey)) return;

                string outcome = TacScreenBothPictures.Wire(__instance, aircraft);
                if (GoshawkPlugin.Log == null) return;
                if (outcome.StartsWith("***"))
                    GoshawkPlugin.Log.LogError(TacScreenBothPictures.LogTag + " " + outcome);
                else
                    GoshawkPlugin.Log.LogInfo(TacScreenBothPictures.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(
                        TacScreenBothPictures.LogTag + " FAILED TO WIRE. The radar is fitted "
                        + "and the tactical scope will therefore show the AIR picture ONLY - "
                        + "the ground picture a scout exists to produce will be MISSING: " + e);
            }
        }
    }
}
