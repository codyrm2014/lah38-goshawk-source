using System;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** DIAGNOSTIC ONLY - NO WRITE, NO HARMONY BEHAVIOUR CHANGE. ***
    ///
    /// Cody, after flying the diagnostics: the SystemStatus six-tile
    /// legend does not need to grow INTO StatusGauges/WeaponPanel - *"it
    /// needs to stretch vertically, not grow into other panels, there is so
    /// much space up and down"* - and his screenshot shows a large, visually
    /// EMPTY black rectangle directly ABOVE the six-tile panel on the
    /// physical screen he is looking at.
    ///
    /// That contradicts the mental model - THIS FIX built from
    /// `Blender/build_goshawk.py`'s `MFD_RT_WIDGETS` census, which places
    /// `StatusGauges`/`WeaponPanel` directly above `SystemStatus` IN THE SAME
    /// RENDER-TEXTURE PIXEL COLUMN. That census is real (this fix cites it
    /// correctly, same as `RadarGrowth`'s own census use), but it describes
    /// which RT PIXELS each window SAMPLES, not where each window's PHYSICAL
    /// screen face sits in the cockpit relative to the others. this fix's own
    /// analysis says the
    /// six-tile legend is its OWN face ("a fourth window... on an existing
    /// feed"), `mfd_status_strip`, built "in the console block BETWEEN the
    /// port screen pair and the ten-knob column" (per that analysis) - i.e. a
    /// physically separate, small screen below/beside the main radar/gauges
    /// screen, not a sub-region of the same quad. this fix's docket also has the
    /// TargetCam face explicitly going ABOVE the main tac page on that same
    /// console stack. Candidate (a) from Cody's own framing - the black area
    /// is a camera-feed face (`TargetCamDisplay`/`LandingCamDisplay`) that is
    /// simply `SetActive(false)` while grounded with no lock - fits both the
    /// decompiled `TacScreen.TacScreen_OnCamToggle` behaviour and the
    /// stacking, and would mean growing SystemStatus upward is reaching into
    /// a face that DOES render in other contexts - which is exactly the risk
    /// Cody's own correction and the house rules ask us to settle before
    /// touching layout.
    ///
    /// Rather than pick one of (a)/(b)/(c) by reading static documents a
    /// third time, this file dumps the REAL, LIVE RectTransform hierarchy
    /// under the TacScreen's own canvas - every GameObject that carries a
    /// RectTransform, its active state, whether it carries a renderable
    /// (`Graphic`/`Image`/`RawImage`), and its rect converted into the
    /// canvas's own local space via the SAME `InverseTransformPoint`
    /// technique `RadarGrowth`/`SystemStatusGrowth` already use - so the
    /// next flight's log answers "what IS in/above that black rectangle"
    /// from the live, Blueprinter-instantiated aircraft, not from a second
    /// guess.
    ///
    /// ⚠ READ-ONLY. This file calls no setter on any RectTransform, Image,
    /// GridLayoutGroup or any other component. It cannot move, grow, shrink,
    /// hide or show anything - it only reads and logs. No `TouchedRadar` or
    /// `TouchedSystemStatus`-style guard is needed because there is nothing
    /// here that could touch either.
    /// </summary>
    internal static class MfdFaceCensus
    {
        /// <summary>*** THE GREP TOKEN FOR THE LIVE HIERARCHY DUMP. ***</summary>
        internal const string LogTag = "[mfd-face-census]";

        /// <summary>Set to skip the dump entirely (it is verbose - several
        /// lines per TacScreen.Initialize call).</summary>
        internal const string SkipEnv = "GOSHAWK_MFD_SKIP_CENSUS";

        /// <summary>Hard cap on nodes walked, so a future deeply-nested
        /// canvas cannot flood the log or cost meaningful frame time.</summary>
        internal const int MaxNodes = 400;

        internal static bool ShouldApply(string aircraftJsonKey)
            => string.Equals(aircraftJsonKey, SalvoOrder.GoshawkJsonKey, StringComparison.Ordinal);

        /// <summary>
        /// Walk every RectTransform under `ts`'s own canvas and log name,
        /// active state, renderable component (if any) and canvas-local
        /// rect (x0,x1,y0,y1 in canvas px) for each. Never throws past the
        /// patch's own try/catch; returns the human-readable summary line.
        /// </summary>
        internal static string Dump(TacScreen ts)
        {
            if (ts == null) return "no TacScreen";

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(SkipEnv)))
                return "SKIPPED by " + SkipEnv;

            var canvas = ts.GetComponentInChildren<Canvas>(true);
            var canvasRt = canvas != null ? canvas.GetComponent<RectTransform>() : null;
            if (canvasRt == null)
                return "*** no Canvas found under this TacScreen - cannot dump ***";

            var sb = new StringBuilder();
            sb.Append("hierarchy under '").Append(ts.gameObject.name)
              .Append("' canvas '").Append(canvas.gameObject.name)
              .Append("' (canvas rect ").Append(RectStr(canvasRt.rect))
              .Append("):");

            int n = 0;
            WalkRecursive(canvasRt.transform, canvasRt, sb, ref n, 0);

            return (n >= MaxNodes ? "*** TRUNCATED at " + MaxNodes + " nodes *** " : "")
                   + n + " RectTransform node(s) walked | " + sb;
        }

        private static void WalkRecursive(Transform node, RectTransform canvasRt,
                                            StringBuilder sb, ref int count, int depth)
        {
            if (count >= MaxNodes) return;

            for (int i = 0; i < node.childCount; i++)
            {
                if (count >= MaxNodes) return;
                var child = node.GetChild(i);
                var rt = child.GetComponent<RectTransform>();
                if (rt == null) continue;

                count++;

                string canvasRectStr;
                try
                {
                    Vector3 bl = rt.TransformPoint(new Vector3(rt.rect.xMin, rt.rect.yMin, 0f));
                    Vector3 tr = rt.TransformPoint(new Vector3(rt.rect.xMax, rt.rect.yMax, 0f));
                    Vector3 blInCanvas = canvasRt.InverseTransformPoint(bl);
                    Vector3 trInCanvas = canvasRt.InverseTransformPoint(tr);
                    canvasRectStr = "x[" + blInCanvas.x.ToString("0.0") + ","
                                   + trInCanvas.x.ToString("0.0") + "] y["
                                   + blInCanvas.y.ToString("0.0") + ","
                                   + trInCanvas.y.ToString("0.0") + "]";
                }
                catch (Exception e)
                {
                    canvasRectStr = "unreadable(" + e.GetType().Name + ")";
                }

                var graphic = child.GetComponent<Graphic>();
                string renderable = graphic != null
                    ? graphic.GetType().Name + (graphic.enabled ? "" : ":disabled")
                    : "-";

                sb.Append("\n  ").Append(new string(' ', depth * 2))
                  .Append(child.name)
                  .Append(" active=").Append(child.gameObject.activeSelf)
                  .Append(" renderable=").Append(renderable)
                  .Append(" canvasRect=").Append(canvasRectStr);

                WalkRecursive(child, canvasRt, sb, ref count, depth + 1);
            }
        }

        private static string RectStr(Rect r)
            => "x[" + r.xMin.ToString("0.0") + "," + r.xMax.ToString("0.0")
             + "] y[" + r.yMin.ToString("0.0") + "," + r.yMax.ToString("0.0") + "]";
    }

    /// <summary>
    /// ONE postfix on `TacScreen.Initialize`, scoped to our aircraft only -
    /// same scoping shape as every other patch on this hook. READ-ONLY (see
    /// `MfdFaceCensus`'s own doc), so it is safe to run alongside
    /// `RadarGrowthPatch` and `SystemStatusGrowthPatch`'s writes without any
    /// ordering concern: Harmony postfixes on the same method all run after
    /// the original body and after each other prefix/postfix's own writes
    /// have already landed, so this dump reports the FINAL, already-grown
    /// state on a build carrying.
    /// </summary>
    [HarmonyPatch(typeof(TacScreen), "Initialize")]
    internal static class MfdFaceCensusPatch
    {
        private static void Postfix(TacScreen __instance, Aircraft aircraft)
        {
            try
            {
                if (aircraft == null) return;
                var def = aircraft.definition;
                if (def == null) return;
                if (!MfdFaceCensus.ShouldApply(def.jsonKey)) return;

                string outcome = MfdFaceCensus.Dump(__instance);
                if (GoshawkPlugin.Log == null) return;
                if (outcome.StartsWith("***"))
                    GoshawkPlugin.Log.LogError(MfdFaceCensus.LogTag + " " + outcome);
                else
                    GoshawkPlugin.Log.LogInfo(MfdFaceCensus.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(MfdFaceCensus.LogTag + " the dump itself failed "
                        + "(diagnostic-only, no layout consequence): " + e);
            }
        }
    }
}
