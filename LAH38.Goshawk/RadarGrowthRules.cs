using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE RULES, PURE. RADAR GROWS INTO THE FREED HEIGHT. ***
    ///
    /// Imports `System` and nothing else - no UnityEngine, no HarmonyLib, no
    /// game assembly - so a standalone unit test can link this file and
    /// execute every predicate on a plain .NET runtime. `RadarGrowth.cs` is
    /// the engine-facing shell (UnityEngine, HarmonyLib, TacScreen) and has no
    /// rules in it. Same split as `MfdRadarRules`/`MfdRadarPage` and
    /// `SystemStatusLegendRules`/`SystemStatusLegend`.
    ///
    /// ⚠⚠ THE DELIVERABLE IS A CONJUNCTION OF
    /// TWO ASSERTIONS AND ONLY THE SECOND IS THIS FILE'S DELIVERABLE: the
    /// lower-left FACE's extent stays unchanged (already proven at Blender
    /// build time by `mfd_live_face_aspect_is_unmoved_by_the_growth`, -
    /// untouched by anything here) and the RADAR's own rendered content grows
    /// into the freed height (nowhere in the repo until - `radar_
    /// rendered_height_grown` below is that gate, named to match the exact
    /// token the audit grepped for and found zero hits on).
    /// </summary>
    internal static class RadarGrowthRules
    {
        /// <summary>*** THE GATE'S NAME, LITERAL, SO A FUTURE GREP FINDS IT. ***</summary>
        internal const string GateName = "radar_rendered_height_grown";

        /// <summary>
        /// Every `TacScreen` field this fix depends on. A renamed engine field
        /// must be a loud failure rather than a feature that quietly does not
        /// exist - this is the single place the names live, read by the
        /// plugin's startup check AND by the fixture's metadata census, so the
        /// two cannot drift.
        /// </summary>
        internal static readonly string[] RequiredTacScreenFields =
        {
            "radarCenter", "iconLayer", "displaySize", "metersPerPixel",
        };

        /// <summary>Tolerance on a canvas-pixel height comparison. Loose enough
        /// to survive float round-tripping through a RectTransform, tight
        /// enough that no real growth can hide inside it.</summary>
        internal const float HeightToleranceCanvasPx = 0.05f;

        /// <summary>Tolerance on the metersPerPixel/height ratio check, as a
        /// FRACTION of the expected ratio. This is a derived identity
        /// (metersPerPixel = height / displaySize with displaySize untouched),
        /// not a real-world measurement, so the tolerance only needs to absorb
        /// float rounding.</summary>
        internal const float RatioToleranceFraction = 1e-3f;

        /// <summary>PURE. The scoping decision - same shape as every other
        /// `ShouldApply` in this plugin.</summary>
        internal static bool ShouldApply(string aircraftJsonKey, string goshawkJsonKey)
            => string.Equals(aircraftJsonKey, goshawkJsonKey, StringComparison.Ordinal);

        /// <summary>
        /// PURE. How far (in the canvas's own local Y, same units on both
        /// operands) the radar page's CURRENT bottom edge sits above the
        /// canvas floor. Never negative: a radar already at or past the floor
        /// has nothing to grow into, and reporting that honestly (zero) beats
        /// asserting a growth that cannot happen.
        /// </summary>
        internal static float GrowthAvailable(float radarBottomLocalY, float canvasFloorLocalY)
        {
            float d = radarBottomLocalY - canvasFloorLocalY;
            return d > 0f ? d : 0f;
        }

        /// <summary>
        /// PURE. The new `RectTransform.offsetMin.y` that extends a rect's
        /// BOTTOM edge down by `growBy` while leaving `offsetMax` - and
        /// therefore the TOP edge - exactly where it was. This identity holds
        /// for ANY anchor preset (stretched or not): `rect.height =
        /// (anchorMax.y - anchorMin.y) * parentHeight + offsetMax.y -
        /// offsetMin.y`, so reducing `offsetMin.y` by `growBy` adds exactly
        /// `growBy` to the height and moves only the bottom.
        /// </summary>
        internal static float GrownOffsetMinY(float currentOffsetMinY, float growBy)
            => currentOffsetMinY - growBy;

        /// <summary>PURE. Rect height from its two edges, in the same local
        /// units they were measured in.</summary>
        internal static float Height(float bottomY, float topY) => topY - bottomY;

        /// <summary>
        /// PURE. *** THE CONSEQUENCE, AND IT IS A CONJUNCTION, LIKE EVERY
        /// OTHER ONE IN THIS PLUGIN. *** Deliberately NOT "the RectTransform
        /// was written" - three independently falsifiable terms, every one of
        /// them measured, none of them assumed:
        ///
        ///   1. `fieldsResolved` - a growth applied to nothing and reported
        ///      green is this repository's most expensive recurring defect
        ///      (the alternating salvo that never fired once while every gate
        ///      passed).
        ///   2. `lookupSucceeded` - `fieldsResolved` only proves
        ///      the TacScreen TYPE still has these fields; it says nothing
        ///      about whether THIS CALL's canvas/iconLayer lookup actually
        ///      resolved on the live instance. Before this fix the shell left
        ///      `heightBefore` at its stale default (0) whenever the lookup
        ///      failed, which made `heightAfter > heightBefore` trivially
        ///      true and reported a grown radar that was never touched -
        ///      confirmed on every one of Cody's real sorties. This term
        ///      is false whenever the shell's own measurement never ran.
        ///   3. `heightAfter > heightBefore` past tolerance - the radar's
        ///      RENDERED height actually increased, not "a write happened to
        ///      some field".
        ///   4. the engine's OWN post-`Initialize` `metersPerPixel` field
        ///      matches `heightAfter / displaySize` within a tight fraction.
        ///      ⚠⚠ THIS IS THE TERM THAT CATCHES THE SHAPE THIS FIX IS MOST AT
        ///      RISK OF: a resize applied to a RectTransform `Initialize`
        ///      already finished reading, so the rect LOOKS grown but the
        ///      engine's own icon-placement scale never moved - the "a write
        ///      happened but nothing downstream used it" defect this
        ///      project has shipped before (this fix's unregistered patch, in a
        ///      different shape). If the engine's field does not track the
        ///      grown rect, this term is false even though term 3 is true.
        /// </summary>
        internal static bool Consequence(bool fieldsResolved, bool lookupSucceeded,
                                         float displaySize, float heightBefore, float heightAfter,
                                         float engineMetersPerPixelAfter)
        {
            if (!fieldsResolved) return false;
            if (!lookupSucceeded) return false;
            if (displaySize <= 0f) return false;
            if (!(heightAfter > heightBefore + HeightToleranceCanvasPx)) return false;
            float expected = heightAfter / displaySize;
            if (expected <= 0f) return false;
            float diff = Math.Abs(engineMetersPerPixelAfter - expected);
            return diff <= expected * RatioToleranceFraction;
        }
    }
}
