using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE RULES, PURE. ***
    ///
    /// Imports `System` and nothing else - no UnityEngine, no HarmonyLib, no
    /// game assembly - so a standalone unit test can link this file and execute
    /// the predicates on a plain .NET runtime. There is exactly one copy of them
    /// in the repository and the fixture compiles the same bytes the plugin
    /// ships. `MfdRadarPage.cs` is the engine-facing shell and delegates here.
    /// </summary>
    internal static class MfdRadarRules
    {
        /// <summary>
        /// Every `TacScreen` field the suppression depends on. A renamed engine
        /// field has to be a loud failure rather than a feature that quietly
        /// does not exist, and this list is the single place the names live - it
        /// is read by the plugin's startup check AND by the fixture's metadata
        /// census, so the two cannot drift.
        /// </summary>
        internal static readonly string[] RequiredTacScreenFields =
        {
            "targetCamDisplay", "landingCamDisplay", "timeObject",
            "targetCamHidesTime", "radarCenter",
        };

        /// <summary>
        /// PURE. The scoping decision, one function, one return - the shape
        /// `AiCollective.ShouldApply` and `RocketImpact.ShouldApply` use.
        /// </summary>
        internal static bool ShouldApply(string aircraftJsonKey, string goshawkJsonKey)
        {
            return string.Equals(aircraftJsonKey, goshawkJsonKey, StringComparison.Ordinal);
        }

        /// <summary>
        /// PURE. *** THE CONSEQUENCE PREDICATE, AND IT IS DELIBERATELY NOT "A
        /// SetActive CALL WAS INTERCEPTED". ***
        ///
        /// What the owner asked for is that the radar page is PRESENTED on the
        /// bottom surface WHILE A TARGET IS DESIGNATED. That is a conjunction of
        /// three independently falsifiable facts:
        ///
        ///   * `designated` - something is actually locked, read from
        ///     `TargetCam.targetList`. Asserting the other two with nothing
        ///     locked is asserting the state the aircraft is in anyway, which is
        ///     the shape of a gate that cannot fail.
        ///   * `radarPresented` - the radar page is active in the hierarchy. If
        ///     the engine ever made the cam overlay the radar's PARENT instead
        ///     of its SIBLING, suppressing the overlay would take the radar with
        ///     it and this goes false. The comparator diff measured that sibling
        ///     relationship on both helicopters precisely because the whole
        ///     design rests on it.
        ///   * `overlaySuppressed` - the cam overlay is NOT active. Without this
        ///     term the radar is behind a RawImage covering 100 % of its rect
        ///     (measured: overlay x 94..670 y 128..512 strictly contains Radar
        ///     x 120..504 y 128..512 on the 1024x512 canvas), so
        ///     "activeInHierarchy" would be true and the page invisible.
        /// </summary>
        internal static bool Consequence(bool designated, bool radarPresented,
                                         bool overlaySuppressed)
        {
            return designated && radarPresented && overlaySuppressed;
        }
    }
}
