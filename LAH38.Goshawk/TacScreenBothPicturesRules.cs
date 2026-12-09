using System;
using System.Collections.Generic;
using System.Linq;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE RULES, PURE. BOTH PICTURES ON THE SCOPE. ***
    ///
    /// Imports `System`/`System.Linq` and nothing else - no UnityEngine, no
    /// HarmonyLib, no game assembly - so a standalone unit test can link
    /// this file and execute the predicates on a plain .NET runtime. One copy of
    /// the rules in the repository; `TacScreenBothPictures.cs` is the
    /// engine-facing shell and delegates here. Same split as
    /// `MfdRadarRules`/`MfdRadarPage`.
    /// </summary>
    internal static class TacScreenBothPicturesRules
    {
        /// <summary>
        /// Every `TacScreen` member the fix reaches by reflection. A renamed
        /// engine member must be a loud failure rather than a feature that
        /// quietly does not exist, and this is the single place the names live:
        /// read by the plugin's startup check AND by the fixture's metadata
        /// census, so the two cannot drift.
        /// </summary>
        internal static readonly string[] RequiredTacScreenMembers =
        {
            "opticalScanner",            // private TargetDetector - left NULL by the radar branch
            "TacScreen_OnOpticalScan",   // private void() - never subscribed by the radar branch
        };

        /// <summary>PURE. The scoping decision - same shape as every other
        /// `ShouldApply` in this plugin.</summary>
        internal static bool ShouldApply(string aircraftJsonKey, string goshawkJsonKey)
        {
            return string.Equals(aircraftJsonKey, goshawkJsonKey, StringComparison.Ordinal);
        }

        // ====================================================================
        // THE SENSOR SELECTOR, AND IT IS THE WHOLE TRAP.
        // ====================================================================
        /// <summary>
        /// PURE. *** SELECT THE EOTS BY **EXCLUDING** Radar-DERIVED COMPONENTS.
        /// NEVER BY "THE FIRST TargetDetector". ***
        ///
        /// `Radar : TargetDetector` (`Radar.cs:5`), and after THIS FIX **BOTH LIVE ON
        /// THE SAME GameObject** - the aircraft ROOT, because this fix proved the
        /// root is one of only two detach-safe stations and put the Radar
        /// there for the identical reason. So
        /// `GetComponentInChildren&lt;TargetDetector&gt;()` on the root returns
        /// WHICHEVER COMPONENT SITS FIRST IN THE COMPONENT LIST, and the
        /// component list order is decided by the order
        /// `GoshawkBuild.BuildAll` happened to call `AddComponent`.
        ///
        /// ⚠⚠ A TEST THAT PASSES BECAUSE OF DECLARATION ORDER IS THE
        /// SLOT-INDEX DEFECT AGAIN. It is green today, it is green for a reason
        /// nobody wrote down, and it inverts silently the first time somebody
        /// reorders two `AddComponent` calls in a 28,000-line build script.
        ///
        /// This selector is therefore ORDER-INVARIANT BY CONSTRUCTION: it takes
        /// every TargetDetector-derived component, removes every Radar-derived
        /// one, and REFUSES (returns -1) unless exactly one remains. Refusing on
        /// 0 and on 2+ matters as much as picking correctly on 1:
        ///   * 0  -> the EOTS is gone (or the Radar replaced it, which is the
        ///           hazard S66a's second conjunct exists for). Wiring the
        ///           radar as the "optical" scanner would make the scope read
        ///           the air picture twice and report success.
        ///   * 2+ -> ambiguous, and picking either one is a coin flip dressed
        ///           as a fix.
        ///
        /// `isRadar[i]` is supplied by the caller from a REAL type test
        /// (`c is Radar`), not from a name string, so this predicate is
        /// exercisable off-engine while the engine-side shell stays honest.
        /// </summary>
        /// <returns>index of the one non-Radar TargetDetector, or -1.</returns>
        internal static int SelectOpticalScanner(IList<bool> isRadar)
        {
            if (isRadar == null) return -1;
            int found = -1;
            for (int i = 0; i < isRadar.Count; i++)
            {
                if (isRadar[i]) continue;
                if (found >= 0) return -1;   // ambiguous: refuse, never guess
                found = i;
            }
            return found;
        }

        /// <summary>
        /// PURE. *** THE SELECTOR THE BRIEF FORBIDS, KEPT AS AN EXECUTABLE
        /// COUNTEREXAMPLE. *** This is `GetComponentInChildren&lt;TargetDetector&gt;()`:
        /// the first TargetDetector in component order, Radar or not. It exists
        /// so the fixture can DEMONSTRATE that it returns a different sensor
        /// under a different component order while `SelectOpticalScanner`
        /// returns the same one - i.e. so "order-invariant" is a measurement
        /// rather than a claim.
        /// </summary>
        internal static int SelectFirstTargetDetector(IList<bool> isRadar)
        {
            return (isRadar == null || isRadar.Count == 0) ? -1 : 0;
        }

        // ====================================================================
        // THE CONSEQUENCE. DELIBERATELY NOT "opticalScanner IS NON-NULL".
        // ====================================================================
        /// <summary>A contact as the scope sees it. `IsAir` is the engine's own
        /// criterion: only `Aircraft` and `Missile` implement `IRadarReturn`
        ///, which is exactly why the radar is air-only by construction and
        /// why fitting one subtracts the ground picture instead of adding to
        /// it.</summary>
        internal struct Contact
        {
            public string Name;
            public bool IsAir;
            public Contact(string name, bool isAir) { Name = name; IsAir = isAir; }
        }

        /// <summary>
        /// PURE. What the scope ACTUALLY DRAWS, modelled off `TacScreen`'s two
        /// handlers rather than off our intent.
        ///
        ///   `TacScreen_OnRadarScan`   iterates `aircraft.radar.detectedTargets`
        ///   `TacScreen_OnOpticalScan` iterates `opticalScanner.detectedTargets`
        ///
        /// A handler draws nothing unless it is SUBSCRIBED, and
        /// `TacScreen_OnOpticalScan` dereferences `opticalScanner` unguarded
        /// (`TacScreen.cs:219`) - so a subscription with a NULL field throws on
        /// the first scan and draws nothing either. Both terms are therefore
        /// independently necessary, which is the point the brief makes and this
        /// function is where it is enforced.
        /// </summary>
        internal static List<Contact> ScopeDraws(
            bool radarSubscribed, IEnumerable<Contact> radarTargets,
            bool opticalSubscribed, bool opticalScannerNonNull,
            IEnumerable<Contact> opticalTargets)
        {
            var drawn = new List<Contact>();
            if (radarSubscribed && radarTargets != null)
                drawn.AddRange(radarTargets);
            // ⚠ THE CONJUNCTION, NOT EITHER HALF. A subscribed handler with a
            // null field is an NRE per scan, not a picture.
            if (opticalSubscribed && opticalScannerNonNull && opticalTargets != null)
                drawn.AddRange(opticalTargets);
            return drawn;
        }

        /// <summary>
        /// PURE. *** THE CONSEQUENCE GATE: BOTH PICTURES REACH THE SCOPE. ***
        ///
        /// "`opticalScanner` is non-null" IS NOT "ground contacts draw", and the
        /// difference is the whole of this pass. With a radar fitted the vanilla
        /// branch leaves the field null AND leaves the handler unsubscribed, so
        /// the scope SWAPS from the EOTS to the radar; because only `Aircraft`
        /// and `Missile` implement `IRadarReturn`, the radar can never hold a
        /// ground contact, and the scout's scope stops drawing the only picture
        /// that matters to its mission. For a scout that is strictly worse than
        /// having no radar at all.
        ///
        /// So the gate is a CONJUNCTION over what was DRAWN:
        ///   * at least one GROUND contact reached the scope, AND
        ///   * at least one AIR contact reached the scope.
        /// Each term fails on its own: the vanilla radar branch satisfies the
        /// air term and fails the ground term (that IS the regression); an
        /// EOTS-only aircraft with nothing airborne nearby satisfies ground and
        /// fails air. Asserting only the union count, or only non-nullness,
        /// would be green on the defect.
        /// </summary>
        internal static bool BothPicturesReachTheScope(IEnumerable<Contact> drawn)
        {
            if (drawn == null) return false;
            var list = drawn as IList<Contact> ?? drawn.ToList();
            bool ground = false, air = false;
            foreach (var c in list)
            {
                if (c.IsAir) air = true; else ground = true;
            }
            return ground && air;
        }

        /// <summary>
        /// PURE. Is the radar fitted AND the scope still missing the ground
        /// picture? That is the state the owner must never fly, and it is what
        /// the runtime log escalates to LogError on.
        /// </summary>
        internal static bool IsTheRegression(bool radarFitted, IEnumerable<Contact> drawn)
        {
            if (!radarFitted) return false;
            if (drawn == null) return true;
            var list = drawn as IList<Contact> ?? drawn.ToList();
            if (list.Count == 0) return false;   // nothing in range proves nothing
            foreach (var c in list) if (!c.IsAir) return false;
            return true;                          // contacts, and every one airborne
        }
    }
}
