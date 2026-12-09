using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE SIX-TILE SystemStatus LEGEND FILLS ITS OWN DEDICATED
    /// CANVAS - RULES, PURE. ***
    ///
    /// Imports `System` and nothing else - no UnityEngine, no HarmonyLib, no
    /// game assembly - so a standalone unit test can link
    /// this file and execute every predicate on a plain .NET runtime.
    /// `SystemStatusDedicatedCanvas.cs` is the engine-facing shell and has no
    /// rules in it. Same split as `RadarGrowthRules`/`RadarGrowth` and
    /// `SystemStatusLegendRules`/`SystemStatusLegend`.
    ///
    /// *** THIS FILE REPLACES `SystemStatusGrowthRules.cs`,
    /// RETIRED THIS PASS. SAY WHY, EXPLICITLY, BECAUSE THE OLD FRAMING IS NOT
    /// MERELY OUT OF DATE - IT IS ANSWERING A QUESTION THAT NO LONGER EXISTS. ***
    ///
    /// - THIS FIX solved "how much may the six-tile panel grow into the gap
    /// below it / how much must it shrink to stop clipping past the floor",
    /// measured against the SHARED 1024x512 TacScreen canvas's own floor
    /// (y = -256) and the live rects of its SHARED NEIGHBOURS on that same
    /// canvas (`StatusGauges`, `WeaponPanel`, the radar's own `iconLayer`/
    /// `radarCenter`) - because until, `mfd_status_strip`'s physical
    /// screen opening was a 92.750 mm CROP of that shared canvas (window D),
    /// so growing the panel risked eating a neighbour's pixels on the SAME
    /// render target.
    ///
    /// (Blender, vango) cut `mfd_status_strip` its own physical opening
    /// (105.398 x 350.558 mm, +278% in height) and converted its UV0 to a
    /// full-unit-square sample of a DEDICATED RenderTexture
    /// (`GoshawkBuild.cs`'s `BuildMfdStatusDedicatedAssets()`, 144x480). The
    /// panel now lives on ITS OWN canvas with NOTHING ELSE ON IT - no
    /// StatusGauges, no WeaponPanel, no radar, no shared floor to clip past.
    /// Every quantity the old rules measured (the live gap to a floor, the
    /// overflow past it, the retry loop that pulled a bottom edge back up)
    /// describes a relationship to a SPECIFIC OTHER CANVAS that no longer
    /// exists for this panel. Keeping those rules running would not merely
    /// be redundant - `GrowthAvailable`/`OverflowAvailable` would now be
    /// measuring the panel's rect against the SHARED canvas's floor
    /// (y = -256) from a panel that is no longer ON that canvas at all,
    /// which is either a stale no-op (if the shared canvas coordinates
    /// happen not to intersect the new one) or actively wrong (if some
    /// future refactor left the panel's old RectTransform values in place
    /// while a DIFFERENT component reparented it). Retiring the whole file
    /// removes the chance of either.
    ///
    /// THE NEW QUESTION, measured off the dedicated canvas's OWN rect (no
    /// neighbour, no floor to share): "does the six-tile content EXACTLY
    /// FILL the dedicated canvas" - no growth factor, no shrink factor,
    /// because filling a canvas you own alone is arithmetic, not negotiation.
    /// </summary>
    internal static class SystemStatusDedicatedCanvasRules
    {
        /// <summary>*** THE GATE'S NAME, LITERAL, SO A FUTURE GREP FINDS IT. ***</summary>
        internal const string GateName = "system_status_fills_its_own_dedicated_canvas";

        /// <summary>Tolerance on a canvas-pixel height/position comparison.
        /// Same magnitude and reasoning as the retired
        /// `SystemStatusGrowthRules.ToleranceCanvasPx` - loose enough to
        /// survive float round-tripping through a RectTransform, tight
        /// enough that no real shortfall can hide inside it.</summary>
        internal const float ToleranceCanvasPx = 0.05f;

        /// <summary>Tolerance for comparing a canvas's measured pixel rect
        /// against the dedicated RenderTexture's own declared resolution.
        /// One full pixel: looser than `ToleranceCanvasPx` because this
        /// comparison crosses from Unity's RectTransform float math into an
        /// integer RenderTexture dimension, and the two are not the same
        /// kind of number.</summary>
        internal const float ToleranceRtPx = 1.0f;

        /// <summary>The OLD shared canvas's own resolution - the value this
        /// gate must NEVER see on the new, supposedly-dedicated canvas. If a
        /// future regression re-points the material at the shared RT (the
        /// exact failure `GOSHAWK_PROVE_D113NODEDICATED` injects on the
        /// Unity build side), the "dedicated" canvas is 1024x512 again and
        /// this predicate must say so.</summary>
        internal const int SharedCanvasWidth = 1024, SharedCanvasHeight = 512;

        /// <summary>
        /// *** THE ROOT CAUSE OF THE DUPLICATED/OVERLAPPING RENDER. ***
        /// MEASURED, not guessed: `~/NO-Research/assetripper/.../
        /// tacScreen_AttackHelo1.prefab` - every GameObject under the shared
        /// TacScreen `Canvas` (`Radar`, `center`/`IconLayer` (the radar's own
        /// aircraft icon + compass ticks + range rings), `StatusGauges` (the
        /// AOA/VSI ball's blue/orange split), `WeaponPanel`, and
        /// `SystemStatus`'s own six tiles) carries `m_Layer: 5`. Index 5 in
        /// `ProjectSettings/TagManager.asset` (both ours and the SHIPPED
        /// game's) is named "UI". this fix's `Wire()` cloned the shared camera
        /// (`Object.Instantiate(templateCam.gameObject)`), which copies its
        /// `cullingMask` VERBATIM - still every layer the template camera
        /// could see, UI (5) included - and never narrowed it. A
        /// ScreenSpaceCamera/WorldSpace Canvas is ordinary scene geometry for
        /// rendering purposes: ANY camera whose `cullingMask` includes a
        /// layer, and whose frustum reaches where that layer's content sits,
        /// renders it - rendering is NOT exclusive to whichever camera a
        /// canvas names as its own `worldCamera`. The new camera, parented at
        /// `ts.transform` right next to the original, therefore rendered the
        /// WHOLE shared-canvas scene still sitting on layer 5 (radar icon,
        /// compass ticks, AOA/VSI blocks) straight into the new dedicated RT,
        /// on top of the six-tile panel this file correctly reparented onto
        /// it. Reparenting was NOT the bug (`SetParent` genuinely detaches
        /// from the old canvas - this fix's old shared canvas carries nothing
        /// after the move); the bug is that isolation was never attempted.
        /// </summary>
        internal const int SharedUiLayer = 5;

        /// <summary>
        /// The layer this panel's canvas/content/camera get EXCLUSIVELY, so
        /// nothing else in the scene can ever share it. Measured against the
        /// SHIPPED game's own `ProjectSettings/TagManager.asset`
        /// (`~/NO-Research/assetripper/.../ProjectSettings/TagManager.asset`):
        /// 18 named layers, indices 0-17 (0 Default .. 17 GrassBlockerProxy).
        /// 18-31 are unnamed and UNUSED by vanilla content and by every
        /// runtime layer assignment found in the decompiled assembly (grepped
        /// for `.layer =`/`cullingMask =`/`LayerMask.NameToLayer(` - the only
        /// two hits are a transient `mainCamera.cullingMask` save/restore in
        /// `ObjectiveOutcomeGraph`, never a persistent claim on an index).
        /// 31 (the topmost) is picked over 18 (the nearest free one) to
        /// minimise collision risk if a future game update adds new named
        /// layers sequentially from 18 upward, which is the ordinary way a
        /// TagManager grows.
        /// </summary>
        internal const int DedicatedLayer = 31;

        /// <summary>
        /// PURE. The new camera's `cullingMask` must be EXACTLY one bit -
        /// `DedicatedLayer`'s - and nothing else. Not "includes" the
        /// dedicated layer: a mask that also still carries `SharedUiLayer`
        /// (or any other bit) is the exact regression, restated as a
        /// bitmask rather than assumed fixed by construction.
        /// </summary>
        internal static bool CullingMaskIsExclusive(int cullingMask, int dedicatedLayer)
            => cullingMask == (1 << dedicatedLayer);

        /// <summary>
        /// PURE. True if `cullingMask` still includes `otherLayer` - the
        /// specific, nameable way `CullingMaskIsExclusive` can fail. Kept as
        /// its own predicate (rather than only the exclusivity check above)
        /// so a failing build's log/fixture output can say WHICH shared
        /// layer leaked, not merely that the mask was wrong.
        /// </summary>
        internal static bool CullingMaskLeaksLayer(int cullingMask, int otherLayer)
            => (cullingMask & (1 << otherLayer)) != 0;

        /// <summary>PURE. The scoping decision - same shape as every other
        /// `ShouldApply` in this plugin.</summary>
        internal static bool ShouldApply(string aircraftJsonKey, string goshawkJsonKey)
            => string.Equals(aircraftJsonKey, goshawkJsonKey, StringComparison.Ordinal);

        /// <summary>
        /// PURE. Total height of the six-tile `GridLayoutGroup`'s content: a
        /// single column, `rowCount` cells tall, `rowCount - 1` gaps between
        /// them. Identical identity to the retired
        /// `SystemStatusGrowthRules.ContentHeight` - the row/column
        /// arithmetic did not change, only what it is measured against did.
        /// </summary>
        internal static float ContentHeight(int rowCount, float cellHeight, float spacingY)
            => rowCount > 0 ? rowCount * cellHeight + (rowCount - 1) * spacingY : 0f;

        /// <summary>
        /// PURE. The row spacing to use once the panel fills its own
        /// dedicated canvas. Keeps the AUTHORED spacing (so a future re-tune
        /// of the prefab's own `GridLayoutGroup.spacing` is honoured rather
        /// than overwritten by a bare constant here), clamped so it can never
        /// consume more than half the canvas height across every gap - which
        /// would be a degenerate layout with zero or negative room left for
        /// the cells themselves.
        /// </summary>
        internal static float FillSpacing(float authoredSpacingY, float canvasHeightPx, int rowCount)
        {
            if (rowCount <= 1) return 0f;
            if (authoredSpacingY <= 0f) return 0f;
            float maxTotalSpacing = canvasHeightPx * 0.5f;
            float maxPerGap = maxTotalSpacing / (rowCount - 1);
            return authoredSpacingY < maxPerGap ? authoredSpacingY : maxPerGap;
        }

        /// <summary>
        /// PURE. *** THE WHOLE POINT OF THIS FIX. *** The cell height that makes
        /// `rowCount` rows plus `(rowCount - 1)` gaps of `spacingY` EXACTLY
        /// fill `canvasHeightPx` - no growth factor measured against a live
        /// gap, no shrink factor measured against a live overflow, because
        /// there is no neighbour on this canvas to measure a gap or an
        /// overflow against. The panel owns the whole canvas; this is simple
        /// division, not negotiation.
        /// </summary>
        internal static float FillCellHeight(float canvasHeightPx, int rowCount, float spacingY)
        {
            if (rowCount <= 0) return 0f;
            float h = (canvasHeightPx - (rowCount - 1) * spacingY) / rowCount;
            return h > 0f ? h : 0f;
        }

        /// <summary>
        /// PURE. *** THE CONSEQUENCE, A CONJUNCTION, LIKE EVERY OTHER ONE IN
        /// THIS PLUGIN. *** Eight independently falsifiable terms, every one
        /// measured AFTER the write:
        ///
        ///   1/2. `rtWidth`/`rtHeight` are NOT the old shared canvas's
        ///        1024x512 - the gate that fires if `GOSHAWK_PROVE_
        ///        D113NODEDICATED` (or a real regression of the same shape)
        ///        re-points the material at the shared feed. A "dedicated"
        ///        canvas sampling the shared RT is dedicated in name only.
        ///   3/4. the new canvas's OWN measured pixel rect matches that
        ///        RenderTexture's declared resolution within one pixel -
        ///        i.e. the ScreenSpaceCamera auto-sizing this file relies on
        ///        actually fired, rather than leaving the canvas at
        ///        whatever default rect `new GameObject` started with.
        ///   5. the rows got TALLER than the OLD authored cell height - the
        ///      entire reason existed and continues to exist for.
        ///   6. the six rows' total content height FILLS the canvas to
        ///      within tolerance, never overflowing it - this fix's explicit
        ///      ask ("use the FULL new dedicated canvas height"), not merely
        ///      "bigger than before".
        ///   7. *** `cullingMask` is EXACTLY `DedicatedLayer` - the
        ///      camera cannot see `SharedUiLayer` (or anything else), which
        ///      is the actual fix for the duplicated/overlapping render this
        ///      pass closes. This is the term `GOSHAWK_MFD_PROVE_BROAD_
        ///      CULLING` (Plugin-side) and `SSDC_PROVE_BROADCULLING` (the
        ///      .NET harness) each falsify.
        ///   8. *** `panelSubtreeAllOnDedicatedLayer` - every
        ///      GameObject under the reparented panel was actually WALKED
        ///      and relayered, not merely the canvas root. A camera whose
        ///      mask is correct but whose own content never left
        ///      `SharedUiLayer` renders nothing at all, which is a different
        ///      failure from this fix's but just as wrong.
        /// </summary>
        internal static bool Consequence(int rtWidth, int rtHeight, float canvasWidthPx,
                                          float canvasHeightPx, float oldCellHeight,
                                          float newCellHeight, float contentHeight, int rowCount,
                                          int cullingMask, bool panelSubtreeAllOnDedicatedLayer)
        {
            if (rtWidth == SharedCanvasWidth && rtHeight == SharedCanvasHeight) return false;
            if (Math.Abs(canvasWidthPx - rtWidth) > ToleranceRtPx) return false;
            if (Math.Abs(canvasHeightPx - rtHeight) > ToleranceRtPx) return false;
            if (!(newCellHeight > oldCellHeight + ToleranceCanvasPx)) return false;
            if (rowCount <= 0) return false;
            float perRowTolerance = ToleranceCanvasPx * rowCount;
            if (Math.Abs(contentHeight - canvasHeightPx) > perRowTolerance) return false;
            if (!CullingMaskIsExclusive(cullingMask, DedicatedLayer)) return false;
            if (!panelSubtreeAllOnDedicatedLayer) return false;
            return true;
        }
    }
}
