using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE SIDEWAYS `SystemStatus` LEGENDS, FIXED ON OUR CANVAS
    /// ONLY - THE ENGINE-FACING SHELL. ***
    ///
    /// The arithmetic, the derivation, the owner's video evidence and the
    /// consequence predicate are all in `SystemStatusLegendRules`, which
    /// a standalone unit test links and executes with no Unity. This
    /// file reads live transforms, calls those rules, writes the correction and
    /// then RE-MEASURES to prove the consequence.
    ///
    /// ⚠ SCOPED TWICE OVER, exactly as `MfdRadarPage` is:
    ///   * the Harmony postfix refuses unless `aircraft.definition.jsonKey` is
    ///     ours, so no vanilla helicopter's legends are rotated - and on those
    ///     aircraft the quarter turn is CORRECT, because they present the row
    ///     on a narrow vertical side panel;
    ///   * and it is inherently LOCAL-PLAYER-ONLY without any check of ours,
    ///     because `Cockpit.cs:105-111` builds a `TacScreen` solely when
    ///     `SceneSingleton&lt;CombatHUD&gt;.i.aircraft == aircraft`.
    ///
    /// ⚠⚠ THE WRITE IS BOUNDED TO THE CANVAS SUBTREE BY CONSTRUCTION. Every
    /// transform this file can write to is obtained by walking DOWN from the
    /// `SystemStatusDisplay` or UP toward - and never past - the TacScreen
    /// root, and `TouchedFaceFrame` latches true if that invariant is ever
    /// violated, which fails the consequence. The screen's face frame is not an
    /// ancestor of anything here (the canvas renders into a RenderTexture; the
    /// face frame is the geometry that samples it), so vango's 9.24 deg
    /// face roll cannot be reached and the camera image cannot tip.
    /// </summary>
    internal static class SystemStatusLegend
    {
        /// <summary>*** THE GREP TOKEN FOR THE IN-FLIGHT CONSEQUENCE. ***</summary>
        internal const string LogTag = "[mfd-legend]";

        /// <summary>Set this to leave the legends exactly as vanilla authored
        /// them, for a side-by-side comparison in one sortie.</summary>
        internal const string KeepVanillaEnv = "GOSHAWK_MFD_KEEP_LEGEND_ROTATION";

        /// <summary>Canvases wired; labels found; labels measured upright AFTER
        /// the write; transforms actually written to.</summary>
        internal static int Wired, LabelsFound, LabelsUpright, TransformsCorrected;

        /// <summary>Latches true if a write was ever attempted on a transform
        /// at or above the canvas root. Must stay false.</summary>
        internal static bool TouchedFaceFrame;

        /// <summary>The composed rotation measured BEFORE the correction, so
        /// the log carries what vanilla actually authored rather than our
        /// assumption about it.</summary>
        internal static float MeasuredBeforeDeg;

        internal static bool ShouldApply(string aircraftJsonKey)
            => string.Equals(aircraftJsonKey, SalvoOrder.GoshawkJsonKey,
                             StringComparison.Ordinal);

        /// <summary>
        /// Sum the local Z rotations from `leaf` up to - and not past - `root`.
        /// Returns NaN and sets `wentPastRoot` if `root` is not an ancestor of
        /// `leaf`, which is the condition that would let a write escape the
        /// canvas.
        /// </summary>
        internal static float ComposedZ(Transform leaf, Transform root,
                                        out bool reachedRoot, out bool wentPastRoot,
                                        List<Transform> chain)
        {
            reachedRoot = false;
            wentPastRoot = false;
            if (leaf == null || root == null) return float.NaN;
            var zs = new List<float>();
            var t = leaf;
            int guard = 0;
            while (t != null && guard++ < 64)
            {
                if (t == root) { reachedRoot = true; break; }
                zs.Add(t.localEulerAngles.z);
                if (chain != null) chain.Add(t);
                t = t.parent;
            }
            if (!reachedRoot) { wentPastRoot = true; return float.NaN; }
            return SystemStatusLegendRules.ComposeZ(zs.ToArray());
        }

        /// <summary>
        /// Make one transform's chain upright by adjusting ITS OWN local Z.
        /// Refuses - and latches `TouchedFaceFrame` - if the subject is the
        /// canvas root or outside it.
        /// </summary>
        private static bool Correct(Transform subject, Transform root)
        {
            if (subject == null || root == null) return false;
            if (subject == root || !subject.IsChildOf(root))
            {
                TouchedFaceFrame = true;
                return false;
            }
            float composed = ComposedZ(subject, root, out bool reached,
                                       out bool past, null);
            if (!SystemStatusLegendRules.WalkIsInsideCanvas(reached, past))
            {
                TouchedFaceFrame = true;
                return false;
            }
            float correction = SystemStatusLegendRules.CorrectionFor(composed);
            if (correction == 0f) return false;        // already upright: no write
            var e = subject.localEulerAngles;
            subject.localEulerAngles = new Vector3(
                e.x, e.y, SystemStatusLegendRules.NormalizeDeg(e.z - correction));
            TransformsCorrected++;
            return true;
        }

        /// <summary>
        /// Wire one freshly-initialised tac canvas. Returns the human-readable
        /// outcome for the log; never throws.
        /// </summary>
        internal static string Wire(TacScreen ts, Aircraft ac)
        {
            if (ts == null || ac == null) return "no TacScreen or no Aircraft";

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(KeepVanillaEnv)))
                return "SKIPPED by " + KeepVanillaEnv + ": the legend row is left exactly as "
                       + "vanilla authored it, which is CORRECT for the Chicane's narrow "
                       + "vertical side panel and sideways on our bottom-edge presentation.";

            var root = ts.transform;
            var panel = ts.GetComponentInChildren<SystemStatusDisplay>(true);
            if (panel == null)
                return "*** NO SystemStatusDisplay UNDER THIS CANVAS - the six ENGINE / "
                       + "FLIGHT CONTROL / OPTICAL / GEAR / MODE / FUEL tiles are not "
                       + "present, so there is nothing to straighten. The legend row would "
                       + "be MISSING rather than sideways; do not report this as fixed. ***";

            // ---- MEASURE FIRST, so the log says what vanilla authored -------
            float before = ComposedZ(panel.transform, root, out bool reached,
                                     out bool past, null);
            if (!SystemStatusLegendRules.WalkIsInsideCanvas(reached, past))
            {
                TouchedFaceFrame = true;
                return "*** THE SystemStatusDisplay IS NOT A DESCENDANT OF THE TacScreen "
                       + "ROOT. Nothing is written: a correction applied outside the canvas "
                       + "could reach the screen's face frame and tip the camera image, "
                       + "which is worse than the defect. ***";
            }
            MeasuredBeforeDeg = before;

            // ---- the container, then every label, because a child can carry
            //      its own quarter turn and leave the row sideways while the
            //      container measures upright.
            Correct(panel.transform, root);

            var labels = panel.GetComponentsInChildren<TextMeshProUGUI>(true);
            int found = 0, upright = 0;
            var detail = new List<string>();
            for (int i = 0; i < labels.Length; i++)
            {
                var lt = labels[i] != null ? labels[i].transform : null;
                if (lt == null) continue;
                found++;
                Correct(lt, root);
                float after = ComposedZ(lt, root, out bool r2, out bool p2, null);
                bool ok = SystemStatusLegendRules.WalkIsInsideCanvas(r2, p2)
                          && SystemStatusLegendRules.IsUpright(after);
                if (ok) upright++;
                if (detail.Count < 8)
                    detail.Add(labels[i].name + "=" + after.ToString("0.00") + "deg"
                               + (ok ? "" : " NOT-UPRIGHT"));
            }
            LabelsFound = found;
            LabelsUpright = upright;
            Wired++;

            bool consequence = SystemStatusLegendRules.Consequence(found, upright,
                                                                   TouchedFaceFrame);
            return (consequence ? "WIRED" : "*** WIRED BUT THE CONSEQUENCE IS NOT MET")
                   + " on '" + ts.gameObject.name + "/" + panel.gameObject.name + "'"
                   + ": composed Z BEFORE = " + before.ToString("0.00") + " deg"
                   + " (read off the live transforms - no literal 90 anywhere in this fix)"
                   + ", transformsCorrected=" + TransformsCorrected
                   + ", labelsFound=" + found + " labelsUpright=" + upright
                   + ", faceFrameTouched=" + TouchedFaceFrame
                   + " | CONSEQUENCE(the legend row reads upright on OUR bottom-edge "
                   + "presentation, measured per label AFTER the write)=" + consequence
                   + " | " + string.Join(" ", detail.ToArray())
                   + (consequence
                        ? ". Vanilla's rotation is CORRECT for the Chicane's narrow vertical "
                          + "side panel (owner's own footage) - this is a PLACEMENT fix on "
                          + "our instantiated canvas and no other aircraft is touched."
                        : " ***");
        }
    }

    /// <summary>
    /// Postfix on `TacScreen.Initialize`, the same hook `MfdRadarPage` uses and
    /// for the same reason: the canvas and its children exist by the time
    /// `Initialize` returns, and the HUDApps have had their own `Initialize`
    /// called, so the transforms we measure are the ones that will render.
    ///
    /// ⚠ A SEPARATE patch class rather than extra code inside
    /// `MfdRadarPagePatch`: a throw in the legend fix must not be able to stop
    /// the radar-page suppression from wiring, and Harmony runs the two
    /// postfixes independently.
    /// </summary>
    [HarmonyPatch(typeof(TacScreen), "Initialize")]
    internal static class SystemStatusLegendPatch
    {
        private static void Postfix(TacScreen __instance, Aircraft aircraft)
        {
            try
            {
                if (aircraft == null) return;
                var def = aircraft.definition;
                if (def == null) return;
                if (!SystemStatusLegend.ShouldApply(def.jsonKey)) return;

                string outcome = SystemStatusLegend.Wire(__instance, aircraft);
                if (GoshawkPlugin.Log == null) return;
                if (outcome.StartsWith("***") || outcome.Contains("CONSEQUENCE IS NOT MET"))
                    GoshawkPlugin.Log.LogError(SystemStatusLegend.LogTag + " " + outcome);
                else
                    GoshawkPlugin.Log.LogInfo(SystemStatusLegend.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(
                        SystemStatusLegend.LogTag + " the legend correction failed to apply "
                        + "and the six status tiles will read sideways along the bottom edge: "
                        + e);
            }
        }
    }
}
