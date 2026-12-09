using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE RADAR GROWS INTO THE FREED HEIGHT ON THE
    /// LOWER-LEFT SCREEN - THE GAP AN INTERNAL AUDIT FOUND. ***
    ///
    /// The deliverable has two parts, and only one is this file's job:
    /// "Gate the face's
    /// extent as unchanged and the radar's rendered height as grown; those are
    /// two different assertions and only the second is the deliverable." this fix shipped the first (`mfd_live_face_aspect_is_unmoved_by_the_growth`,
    /// Blender/build_goshawk.py) and labelled the second out of scope - it was
    /// not. This file is the second assertion, made true and gated.
    ///
    /// ⚠⚠ WHERE THE "FREED HEIGHT" ACTUALLY IS, MEASURED OFF THE ENGINE'S OWN
    /// WIDGET CENSUS (`Blender/build_goshawk.py` `MFD_RT_WIDGETS`), NOT
    /// ASSUMED. `Radar`'s solved rect on the shared 1024x512 TacScreen canvas
    /// is x[120,504] y[128,512] - 384 of 512 px tall, clipped to 99.10% on its
    /// LEFT edge by window A's own crop but NOT clipped on height. The band
    /// directly beneath it, x[120,504] y[0,128), is the SAME band
    /// `build_goshawk.py`'s own comment flags as carrying no solved widget
    /// at all ("no canvas widget is solved into it. it is the first thing
    /// the Unity pass should look at") - and it sits OUTSIDE `SystemStatus`'s
    /// own x-band (558.734), so growing the radar straight down to the
    /// canvas floor claims genuinely unclaimed space and cannot collide with
    /// the `SystemStatus` tiles the console face (`mfd_status_strip_live`)
    /// reads off the SAME shared canvas by its own, separate RT window.
    ///
    /// ⚠⚠ THIS IS WHY THE FIX IS A RESIZE, NEVER A `SetActive` OR A MOVE OF
    /// `SystemStatusDisplay`. This fix's new console face samples the SAME shared
    /// canvas pixels `SystemStatus` already occupies (this fix's own commit:
    /// "a fourth window on an existing feed, not a new camera/material").
    /// Hiding, shrinking or relocating that panel to free pixels for the
    /// radar would starve the console face just shipped and sauron
    /// already confirmed solid. `TouchedSystemStatus` latches true - and the
    /// consequence is refused - if this file is ever found resolving a
    /// transform that is `SystemStatusDisplay` itself or one of its
    /// ancestors/descendants, which should never happen because this file
    /// never looks that component up at all; the guard exists so a future
    /// edit that DOES reach for it fails loudly instead of silently.
    ///
    /// ⚠⚠ WHY A PREFIX, NOT A POSTFIX LIKE EVERY OTHER PATCH ON
    /// `TacScreen.Initialize` IN THIS FILE SET. `TacScreen.Initialize`
    /// (`TacScreen.cs:109-111`) reads `iconLayer`'s RectTransform INSIDE
    /// ITSELF and derives
    ///     metersPerPixel = iconLayer.rect.height / displaySize
    /// synchronously, before returning - and every scan handler
    /// (`TacScreen.cs:240/295/334`) multiplies a contact's position by THAT
    /// field. A postfix would run after that read and see the OLD height: the
    /// visible page would grow but the scale the engine plots contacts with
    /// would not, which is the "a write happened but nothing downstream used
    /// it" shape measured and named in `RadarGrowthRules.Consequence`'s own
    /// third term. A PREFIX resizes the rect BEFORE `Initialize`'s own read,
    /// so `metersPerPixel` ends up being the ENGINE'S OWN DERIVATION off the
    /// grown rect - not a second, parallel copy of its arithmetic authored
    /// here, which is exactly the two-site-declaration shape this project has
    /// four prior defects on record for.
    ///
    /// ⚠ MEASURED, NOT TYPED. The growth amount is the LIVE gap between the
    /// radar page's own current bottom edge and the canvas's own floor, both
    /// converted into the canvas's local Y via `InverseTransformPoint` -
    /// never a literal 128.
    /// </summary>
    internal static class RadarGrowth
    {
        /// <summary>*** THE GREP TOKEN FOR THE IN-FLIGHT CONSEQUENCE. ***</summary>
        internal const string LogTag = "[radar-growth]";

        /// <summary>Set this to leave the radar page at vanilla's own height,
        /// reproducing the gap this fix exists to close.</summary>
        internal const string KeepVanillaEnv = "GOSHAWK_MFD_KEEP_RADAR_HEIGHT";

        /// <summary>Canvases wired (grown); refused for lack of room.</summary>
        internal static int Wired, NothingToGrow;

        /// <summary>Latches true if this file is ever found touching a
        /// transform that is `SystemStatusDisplay` or inside/above it. Must
        /// stay false - see the class doc for why.</summary>
        internal static bool TouchedSystemStatus;

        internal static float DisplaySizeM;
        internal static float HeightBeforePx, HeightAfterPx;
        internal static float EngineMetersPerPixelAfter;
        internal static bool Consequence;

        /// <summary>*** True only once `Grow` has actually reached the
        /// point of reading `iconRt.rect.height` into `HeightBeforePx` for
        /// THIS call - i.e. the canvas/iconLayer lookup succeeded and no
        /// guard refused. False on every early return (null fields, the
        /// SystemStatus guard, a missing RectTransform). Without this,
        /// `Observe`'s consequence check reads the STALE static
        /// `HeightBeforePx` left over from the last successful call (or its
        /// default 0) and can report a grown radar that was never touched -
        /// exactly the false-positive this file shipped on every real sortie
        /// </summary>
        internal static bool LastGrowMeasured;

        // ---------------------------------------------------------------- refs
        private static readonly FieldInfo FRadarCenter =
            AccessTools.Field(typeof(TacScreen), "radarCenter");
        private static readonly FieldInfo FIconLayer =
            AccessTools.Field(typeof(TacScreen), "iconLayer");
        private static readonly FieldInfo FDisplaySize =
            AccessTools.Field(typeof(TacScreen), "displaySize");
        private static readonly FieldInfo FMetersPerPixel =
            AccessTools.Field(typeof(TacScreen), "metersPerPixel");

        internal static string[] RequiredTacScreenFields
            => RadarGrowthRules.RequiredTacScreenFields;

        internal static bool AllFieldsResolved =>
            FRadarCenter != null && FIconLayer != null && FDisplaySize != null
            && FMetersPerPixel != null;

        internal static bool ShouldApply(string aircraftJsonKey)
            => RadarGrowthRules.ShouldApply(aircraftJsonKey, SalvoOrder.GoshawkJsonKey);

        /// <summary>
        /// Runs in a PREFIX, i.e. BEFORE `TacScreen.Initialize`'s body. Grows
        /// `iconLayer`'s (and, if distinct, the radar page's) RectTransform
        /// height downward to the measured canvas floor. Returns the
        /// human-readable outcome; never throws past the patch's own try/catch.
        /// </summary>
        internal static string Grow(TacScreen ts, Aircraft ac)
        {
            LastGrowMeasured = false;

            if (ts == null || ac == null) return "no TacScreen or no Aircraft";

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(KeepVanillaEnv)))
                return "SKIPPED by " + KeepVanillaEnv + ": the radar page is left at vanilla's "
                       + "own height, which is the §3 gap this fix exists to close.";

            if (!AllFieldsResolved)
                return "*** ONE OF TacScreen's FIELDS DID NOT RESOLVE - the radar page stays at "
                       + "its vanilla height. Required: "
                       + string.Join(", ", RequiredTacScreenFields) + " ***";

            var radarCenter = FRadarCenter.GetValue(ts) as Transform;
            var iconLayer = FIconLayer.GetValue(ts) as Transform;
            float displaySize = (float)FDisplaySize.GetValue(ts);
            DisplaySizeM = displaySize;

            if (radarCenter == null || iconLayer == null)
                return "*** radarCenter or iconLayer is NULL on this canvas - nothing to grow ***";

            // ⚠ the guard documented on the class: never the SystemStatus
            // panel, never one of its ancestors or descendants.
            var statusPanel = ts.GetComponentInChildren<SystemStatusDisplay>(true);
            if (statusPanel != null
                && (iconLayer == statusPanel.transform
                    || iconLayer.IsChildOf(statusPanel.transform)
                    || statusPanel.transform.IsChildOf(iconLayer)))
            {
                TouchedSystemStatus = true;
                return "*** iconLayer RESOLVED TO (or through) SystemStatusDisplay - REFUSING "
                       + "to grow it. Growing the status panel's own transform would starve "
                       + "the console face that reads the SAME canvas. ***";
            }

            var radarPage = MfdRadarPage.RadarPage(radarCenter, ts.transform);
            var iconRt = AsRectTransform(iconLayer);
            var pageRt = radarPage != null ? AsRectTransform(radarPage) : null;

            // ⚠⚠ FIX - THIS WAS THE LOOKUP FAILURE CONFIRMED ON CODY'S
            // OWN LIVE FLIGHT LOG ("iconLayer or the canvas root carries no
            // RectTransform - nothing to grow", every sortie, on the real
            // instantiated Goshawk). `ts.GetComponent<RectTransform>`
            // assumed TacScreen's OWN GameObject carries the canvas's
            // RectTransform directly. It does not: TacScreen (decompiled
            // `TacScreen.cs:26-41`) also owns `cam`, `renderTexture` and
            // `screenMaterial` fields, i.e. it sits on a scene-side
            // controller object, and its UI `Canvas` is a CHILD. This is
            // exactly how `SystemStatusGrowth.Wire` already finds its own
            // canvas root, right beside this file on the SAME
            // `TacScreen.Initialize` hook, and why that lookup measures
            // cleanly (gap=0.000, a real reading) while this one errored out
            // on every real flight.
            var canvas = ts.GetComponentInChildren<Canvas>(true);
            var canvasRt = canvas != null ? canvas.GetComponent<RectTransform>() : null;

            if (iconRt == null)
                return "*** iconLayer carries no RectTransform - nothing to grow ***";
            if (canvasRt == null)
                return "*** no Canvas (and therefore no canvas-root RectTransform) found "
                       + "under this TacScreen - nothing to grow ***";

            // ⚠ measured in the CANVAS's own local space via
            // InverseTransformPoint, because iconLayer and the canvas root are
            // not guaranteed to share one parent's local axes directly.
            float canvasFloorLocalY = canvasRt.rect.yMin;
            Vector3 iconBottomWorld = iconRt.TransformPoint(new Vector3(0f, iconRt.rect.yMin, 0f));
            float iconBottomInCanvasY = canvasRt.InverseTransformPoint(iconBottomWorld).y;

            float growBy = RadarGrowthRules.GrowthAvailable(iconBottomInCanvasY, canvasFloorLocalY);

            HeightBeforePx = iconRt.rect.height;
            LastGrowMeasured = true;

            if (growBy <= 0f)
            {
                NothingToGrow++;
                return "radar page's bottom edge is already at (or past) the canvas floor "
                       + "(measured gap " + growBy.ToString("0.000") + " px) - nothing to grow. "
                       + RadarGrowthRules.GateName + " will read the unchanged height.";
            }

            iconRt.offsetMin = new Vector2(iconRt.offsetMin.x,
                RadarGrowthRules.GrownOffsetMinY(iconRt.offsetMin.y, growBy));

            bool pageDistinct = pageRt != null && !ReferenceEquals(pageRt, iconRt);
            if (pageDistinct)
                pageRt.offsetMin = new Vector2(pageRt.offsetMin.x,
                    RadarGrowthRules.GrownOffsetMinY(pageRt.offsetMin.y, growBy));

            Wired++;
            return "GROWN on '" + ts.gameObject.name + "': iconLayer bottom edge moved down "
                   + growBy.ToString("0.000") + " canvas px to the measured floor"
                   + (pageDistinct ? ", radar page '" + radarPage.name
                                     + "' grown the same amount" : "")
                   + ". displaySize=" + displaySize.ToString("0.0") + " m unchanged - only the "
                   + "PIXEL rect grows; `metersPerPixel` is Initialize's OWN re-derivation off "
                   + "the grown rect, read in the postfix below, not a parallel copy authored "
                   + "here.";
        }

        /// <summary>
        /// Runs in a POSTFIX, i.e. AFTER `TacScreen.Initialize` returns - so
        /// after the engine's own `metersPerPixel = iconLayer.rect.height /
        /// displaySize` ran against whatever the prefix above left the rect
        /// at. This is the OBSERVED consequence, not the prefix's arithmetic
        /// repeated.
        /// </summary>
        internal static string Observe(TacScreen ts)
        {
            if (ts == null || !AllFieldsResolved) return "unreadable";
            var iconLayer = FIconLayer.GetValue(ts) as Transform;
            var iconRt = iconLayer != null ? AsRectTransform(iconLayer) : null;
            if (iconRt == null) return "unreadable";

            HeightAfterPx = iconRt.rect.height;
            EngineMetersPerPixelAfter = (float)FMetersPerPixel.GetValue(ts);

            Consequence = !TouchedSystemStatus
                && RadarGrowthRules.Consequence(AllFieldsResolved, LastGrowMeasured, DisplaySizeM,
                       HeightBeforePx, HeightAfterPx, EngineMetersPerPixelAfter);

            return RadarGrowthRules.GateName + "=" + Consequence
                   + " heightPx before=" + HeightBeforePx.ToString("0.000")
                   + " after=" + HeightAfterPx.ToString("0.000")
                   + " engine metersPerPixel after=" + EngineMetersPerPixelAfter.ToString("0.00000")
                   + " (expected " + (DisplaySizeM > 0f
                        ? (HeightAfterPx / DisplaySizeM).ToString("0.00000") : "n/a") + ")";
        }

        private static RectTransform AsRectTransform(Transform t)
            => t != null ? t.GetComponent<RectTransform>() : null;
    }

    /// <summary>
    /// ⚠ A PREFIX AND A POSTFIX ON THE SAME METHOD, IN THE SAME CLASS, FOR A
    /// REASON: the prefix must run before `Initialize`'s own `metersPerPixel`
    /// derivation and the postfix must run after it, and splitting them into
    /// two Harmony patch classes would not change the ORDER Harmony composes
    /// them in - prefixes always precede the original body, postfixes always
    /// follow it, regardless of how many patch classes a method carries. This
    /// is the FOURTH patch on `TacScreen.Initialize` (`MfdRadarPage`,
    /// `SystemStatusLegend`, `TacScreenBothPictures` already share it);
    /// Harmony composes all four independently and none reads another's
    /// state.
    /// </summary>
    [HarmonyPatch(typeof(TacScreen), "Initialize")]
    internal static class RadarGrowthPatch
    {
        private static void Prefix(TacScreen __instance, Aircraft aircraft)
        {
            try
            {
                if (aircraft == null) return;
                var def = aircraft.definition;
                if (def == null) return;
                if (!RadarGrowth.ShouldApply(def.jsonKey)) return;

                string outcome = RadarGrowth.Grow(__instance, aircraft);
                if (GoshawkPlugin.Log == null) return;
                if (outcome.StartsWith("***"))
                    GoshawkPlugin.Log.LogError(RadarGrowth.LogTag + " " + outcome);
                else
                    GoshawkPlugin.Log.LogInfo(RadarGrowth.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(RadarGrowth.LogTag + " FAILED TO GROW. The radar "
                        + "page stays at its vanilla height and will not fill the space the "
                        + "console status face freed: " + e);
            }
        }

        private static void Postfix(TacScreen __instance, Aircraft aircraft)
        {
            try
            {
                if (aircraft == null) return;
                var def = aircraft.definition;
                if (def == null) return;
                if (!RadarGrowth.ShouldApply(def.jsonKey)) return;

                string outcome = RadarGrowth.Observe(__instance);
                if (GoshawkPlugin.Log == null) return;
                if (!RadarGrowth.Consequence)
                    GoshawkPlugin.Log.LogError(RadarGrowth.LogTag + " " + outcome
                        + " *** radar_rendered_height_grown DID NOT HOLD. Do not report the "
                        + "radar as grown. ***");
                else
                    GoshawkPlugin.Log.LogInfo(RadarGrowth.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(RadarGrowth.LogTag + " the consequence check "
                        + "itself failed: " + e);
            }
        }
    }
}
