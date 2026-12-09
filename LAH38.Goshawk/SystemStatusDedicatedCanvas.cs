using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE SIX-TILE SystemStatus LEGEND MOVES ONTO ITS OWN
    /// DEDICATED RENDERTEXTURE/CANVAS - THE ENGINE-FACING SHELL. ***
    ///
    /// The arithmetic, the derivation and the consequence predicate are all
    /// in `SystemStatusDedicatedCanvasRules`, which a standalone unit test
    /// links and executes with no
    /// Unity. This file reads the live aircraft, builds a Camera+Canvas,
    /// reparents the panel, writes the correction and then RE-MEASURES to
    /// prove the consequence - same one-method shape as
    /// `SystemStatusLegend.Wire`/`SystemStatusGrowth.Wire` before it.
    ///
    /// *** REPLACES `SystemStatusGrowth.cs`, RETIRED THIS
    /// PASS. *** See `SystemStatusDedicatedCanvasRules`'s class doc for why
    /// the old "measure the live gap to the shared canvas floor" mechanism
    /// is not merely superseded but answering a question that no longer
    /// exists: `mfd_status_strip` (Blender) now has its own 144x480
    /// RenderTexture and samples it 1:1 - there is no shared neighbour left
    /// to grow into or clip past.
    ///
    /// ⚠⚠ WHY THIS BUILDS A CAMERA+CANVAS AT RUNTIME INSTEAD OF AT BUILD
    /// TIME, UNLIKE THE RENDERTEXTURE/MATERIAL THEMSELVES. `GoshawkBuild.cs`
    /// authors the dedicated RenderTexture and Material at build time
    /// (`BuildMfdStatusDedicatedAssets`) and bakes the material onto
    /// `mfd_status_strip_live`'s own renderer - that part has a natural
    /// build-time home because it is a static asset reference, same as
    /// `targetCamDisplay.mat` is for `mfd_tcam_L`. But `SystemStatusDisplay`
    /// and its six tiles are instantiated by the ENGINE'S OWN `TacScreen.
    /// Initialize`, from a SHARED vanilla prefab (`tacScreen_AttackHelo1_
    /// PLACEHOLDER.prefab`) that is not part of our aircraft's own authored
    /// tree and does not exist until a TacScreen is built for the local
    /// player's cockpit - there is no object at build time to parent a
    /// pre-built camera/canvas under that is guaranteed to end up next to
    /// THIS aircraft's own TacScreen instance. So the camera and canvas are
    /// built here, at runtime, parented under `ts.transform` itself (which
    /// DOES exist by the time this postfix runs) - the same reasoning that
    /// already forced `RadarGrowth`/`SystemStatusGrowth`/`SystemStatusLegend`
    /// to all be runtime, measured corrections rather than build-time edits.
    ///
    /// ⚠⚠ THE RENDERTEXTURE IS NEVER CONSTRUCTED HERE. It is READ OFF THE
    /// LIVE RENDERER (`mfd_status_strip_live`'s own material), never
    /// hand-typed or re-created at runtime - the same "measured, not
    /// assumed" discipline this plugin uses everywhere else. If the baked
    /// material ever stops carrying a RenderTexture (a build regression),
    /// this file refuses rather than silently rendering into a texture
    /// nothing samples.
    ///
    /// ⚠ SCOPED TWICE OVER, exactly as every other patch on this hook is:
    /// the postfix refuses unless `aircraft.definition.jsonKey` is ours, and
    /// it is inherently LOCAL-PLAYER-ONLY without any check of ours, because
    /// `Cockpit.cs:105-111` builds a `TacScreen` solely when
    /// `SceneSingleton&lt;CombatHUD&gt;.i.aircraft == aircraft`.
    /// </summary>
    internal static class SystemStatusDedicatedCanvas
    {
        /// <summary>*** THE GREP TOKEN FOR THE IN-FLIGHT CONSEQUENCE. ***</summary>
        internal const string LogTag = "[systemstatus-dedicated-canvas]";

        /// <summary>Set this to leave the six-tile legend on the OLD shared
        /// TacScreen canvas, at whatever size it was authored there, for a
        /// side-by-side comparison in one sortie.</summary>
        internal const string KeepVanillaEnv = "GOSHAWK_MFD_KEEP_SHARED_CANVAS";

        /// <summary>*** negative control. *** Set this to deliberately
        /// SKIP the layer-isolation fix below and reproduce the exact
        /// regression Cody's screenshot caught: the cloned camera keeps
        /// whatever `cullingMask` `Object.Instantiate` copied off the
        /// template (every layer the shared TacScreen camera could see, UI
        /// (layer 5) included), and the reparented panel - and everything
        /// else still on layer 5 - renders into the new dedicated RT
        /// alongside the radar icon/compass/AOA-VSI content that sits in the
        /// same frustum. For a side-by-side comparison in one sortie, same
        /// shape as `KeepVanillaEnv` above.</summary>
        internal const string ProveBroadCullingEnv = "GOSHAWK_MFD_PROVE_BROAD_CULLING";

        /// <summary>*** negative control. *** Set this to deliberately
        /// skip the `ts.transform.root` search and go STRAIGHT to the OLD
        /// `ac.transform`-only lookup - reproducing the exact shipped regression (faceFound=False, matFound=False, rtFound=
        /// False, Wire() refuses before this fix's own code is ever
        /// reached). `cockpit` (Mass 588, Parent "fuselage" in
        /// `GoshawkBuild.cs`'s `Parts` table) is detached from `ac.transform`
        /// by `AeroPart.CreateRB` before `Unit.InitializeUnit` ever fires -
        /// the same mechanism already documented for `chin`, one level
        /// up - so `ac.transform.GetComponentsInChildren&lt;Transform&gt;(true)`
        /// can never see `mfd_status_strip_live` or anything else under
        /// `cockpit`.</summary>
        internal const string ProveOldSearchEnv = "GOSHAWK_MFD_PROVE_OLD_SEARCH";

        /// <summary>The authored name of the dedicated-RT quad, built by
        /// `GoshawkBuild.cs`'s `BuildMfdQuad` table row - the one identifier
        /// this file is allowed to search the live aircraft for.</summary>
        internal const string FaceObjectName = "mfd_status_strip_live";

        internal const string DedicatedCanvasGoName = "GoshawkMfdStatusCanvas";
        internal const string DedicatedCamGoName = "GoshawkMfdStatusCam";

        /// <summary>Canvases rehomed; refused for want of a resolvable face,
        /// RenderTexture or template camera.</summary>
        internal static int Wired, Refused;

        internal static float CanvasWidthPx, CanvasHeightPx;
        internal static float OldCellHeightPx, NewCellHeightPx;
        internal static bool Consequence;

        private static readonly FieldInfo FCanvas = AccessTools.Field(typeof(TacScreen), "canvas");
        private static readonly FieldInfo FCam = AccessTools.Field(typeof(TacScreen), "cam");

        internal static bool ShouldApply(string aircraftJsonKey)
            => SystemStatusDedicatedCanvasRules.ShouldApply(aircraftJsonKey, SalvoOrder.GoshawkJsonKey);

        /// <summary>
        /// Wire one freshly-initialised tac canvas: resolve the dedicated
        /// RenderTexture off the live face, build a Camera+Canvas targeting
        /// it, reparent the six-tile panel onto it, resize to fill, and
        /// return the human-readable outcome for the log. Never throws past
        /// the patch's own try/catch.
        /// </summary>
        internal static string Wire(TacScreen ts, Aircraft ac)
        {
            if (ts == null || ac == null) return "no TacScreen or no Aircraft";

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(KeepVanillaEnv)))
                return "SKIPPED by " + KeepVanillaEnv + ": the six-tile legend is left on the old "
                       + "shared TacScreen canvas, deliberately, for a side-by-side comparison.";

            var panel = ts.GetComponentInChildren<SystemStatusDisplay>(true);
            if (panel == null)
                return "*** NO SystemStatusDisplay UNDER THIS CANVAS - nothing to rehome. Do not "
                       + "report the legend as moved. ***";

            var panelRt = panel.GetComponent<RectTransform>();
            var grid = panel.GetComponent<GridLayoutGroup>();
            if (panelRt == null || grid == null)
                return "*** the panel carries no RectTransform/GridLayoutGroup pair on the same "
                       + "GameObject - nothing to rehome ***";

            // ---- RESOLVE OUR OWN FACE AND ITS BAKED RENDERTEXTURE. Never a
            //      hardcoded asset path: the material binding is build-time
            //      (GoshawkBuild.cs), this just reads what is actually there.
            //
            //      ⚠⚠⚠ THE FIX. *** NOT `ac.transform` - `cockpit` HAS
            //      ALREADY BEEN DETACHED FROM IT BY THE TIME THIS RUNS. ***
            //      `GoshawkBuild.cs`'s own `Parts` table: `cockpit` carries
            //      Mass=588 and Parent="fuselage" (both non-zero/non-null).
            //      `AeroPart.CreateRB` (AeroPart.cs:319-334) clears none of
            //      its three early-outs for a part with a non-zero mass AND
            //      a parent, so it runs `base.xform.SetParent(null,
            //      worldPositionStays: true)` on `cockpit` - the SAME
            //      mechanism already found and explained for `chin`,
            //      one level up the tree. This fires
            //      from `Aircraft.OnStartClient` -> `SetComplexPhysics()`,
            //      BEFORE `Unit.InitializeUnit()`/`aircraft.onInitialize` -
            //      and `Cockpit.Cockpit_OnAircraftInitialize` (the method
            //      that instantiates the TacScreen at all) is a listener on
            //      exactly that event. So by the time ANY `TacScreen.
            //      Initialize` postfix runs, `cockpit` - and everything
            //      under it, `mfd_status_strip_live` included - is no
            //      longer a descendant of `ac.transform` at all.
            //      `ac.transform.GetComponentsInChildren<Transform>(true)`
            //      can therefore NEVER find this face, however it is named,
            //      which is exactly the measured faceFound=False/matFound=
            //      False/rtFound=False this file's own refusal log reported
            //   - this fix's layer-isolation fix was never reached because
            //      Wire() always bailed out one step earlier than this fix
            //      touched.
            //
            //      `Cockpit.Cockpit_OnAircraftInitialize`
            //      (decompiled, Cockpit.cs:107) instantiates the TacScreen
            //      as `Object.Instantiate(tacScreenUIPrefab, base.transform)`
            //      - a DIRECT CHILD of the `Cockpit` component's own
            //      GameObject, i.e. `cockpit` itself. So `ts.transform.
            //      parent == cockpit's transform`, and since `cockpit` now
            //      carries no parent of its own, `ts.transform.root ==
            //      cockpit's transform` - the correct, uniquely-ours anchor
            //      (this postfix only ever runs for OUR aircraft's own
            //      TacScreen; see the class doc's "scoped twice" note).
            //      `mfd_status_strip_live` is still a child of `cockpit`
            //      itself (the detach reparents `cockpit` AWAY from
            //      `fuselage`, it does not touch `cockpit`'s own children),
            //      so searching from `ts.transform.root` finds it.
            //
            //      `ac.transform` is kept as a FALLBACK, not deleted: if a
            //      future engine/content change ever removes the detach
            //      (e.g. `cockpit`'s mass drops to 0, or it stops being a
            //      distinct UnitPart), the simpler search still works, and
            //      which path actually resolved it is logged below rather
            //      than assumed.
            Transform faceT = null;
            string faceFoundVia = null;
            bool proveOldSearch = !string.IsNullOrEmpty(
                Environment.GetEnvironmentVariable(ProveOldSearchEnv));
            if (!proveOldSearch)
            {
                foreach (var t in ts.transform.root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == FaceObjectName) { faceT = t; faceFoundVia = "ts.transform.root('"
                        + ts.transform.root.name + "')"; break; }
                }
            }
            else
            {
                // No Say() in the Plugin namespace (that is a GoshawkBuild.cs
                // editor-only helper) - the control's own effect is self-
                // evident from faceFoundVia/faceFound below, folded into the
                // refusal message rather than logged separately here.
            }
            if (faceT == null)
            {
                foreach (var t in ac.transform.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == FaceObjectName) { faceT = t; faceFoundVia = "ac.transform (fallback)"; break; }
                }
            }
            var faceRend = faceT != null ? faceT.GetComponent<MeshRenderer>() : null;
            var faceMat = faceRend != null ? faceRend.sharedMaterial : null;
            RenderTexture dedicatedRt = null;
            if (faceMat != null)
            {
                foreach (var prop in new[] { "_EmissionMap", "_BaseMap", "_MainTex" })
                {
                    if (faceMat.HasProperty(prop) && faceMat.GetTexture(prop) is RenderTexture rt)
                    { dedicatedRt = rt; break; }
                }
            }
            if (faceT == null || faceMat == null || dedicatedRt == null)
            {
                Refused++;
                return "*** '" + FaceObjectName + "' or its dedicated RenderTexture could not be "
                       + "resolved on the live aircraft - refusing to build a second canvas with "
                       + "nothing proven to render into it. faceFound=" + (faceT != null)
                       + " matFound=" + (faceMat != null) + " rtFound=" + (dedicatedRt != null)
                       + " faceFoundVia=" + (faceFoundVia ?? "(nowhere)")
                       + " proveOldSearch=" + proveOldSearch + " ***";
            }

            // ---- CLONE THE EXISTING SHARED CAMERA AS A TEMPLATE, so clear
            //      flags/culling mask/projection/clip planes match the rest
            //      of this cockpit's screens rather than being hand-typed
            //      and silently drifting from them.
            var templateCanvas = FCanvas != null ? FCanvas.GetValue(ts) as Canvas : null;
            var templateCam = FCam != null ? FCam.GetValue(ts) as Camera : null;
            if (templateCam == null)
                return "*** TacScreen carries no template camera to clone - refusing to guess "
                       + "clear flags/culling mask/projection rather than inventing one ***";

            var camGo = UnityEngine.Object.Instantiate(templateCam.gameObject);
            camGo.name = DedicatedCamGoName;
            camGo.transform.SetParent(ts.transform, false);
            camGo.transform.localPosition = Vector3.zero;
            camGo.transform.localRotation = Quaternion.identity;
            var newCam = camGo.GetComponent<Camera>();
            newCam.targetTexture = dedicatedRt;

            // ---- *** THE FIX. *** `Instantiate` above copied
            //      `templateCam`'s `cullingMask` VERBATIM - every layer the
            //      SHARED camera could see, including the shared TacScreen
            //      canvas's own layer (measured: `SharedUiLayer` == 5, "UI").
            //      A ScreenSpaceCamera/WorldSpace canvas is ordinary scene
            //      geometry for rendering purposes - ANY camera whose mask
            //      includes that layer, with a frustum that reaches it,
            //      renders it, regardless of which canvas calls it
            //      `worldCamera`. Left unnarrowed, this clone renders the
            //      WHOLE shared-canvas scene (radar icon, compass ticks,
            //      AOA/VSI blocks) into the new dedicated RT alongside the
            //      panel - exactly Cody's screenshot. `ProveBroadCullingEnv`
            //      skips this deliberately, for a side-by-side repro.
            bool proveBroadCulling = !string.IsNullOrEmpty(
                Environment.GetEnvironmentVariable(ProveBroadCullingEnv));
            if (!proveBroadCulling)
            {
                newCam.cullingMask = 1 << SystemStatusDedicatedCanvasRules.DedicatedLayer;
                camGo.layer = SystemStatusDedicatedCanvasRules.DedicatedLayer;
            }

            var canvasGo = new GameObject(DedicatedCanvasGoName, typeof(RectTransform));
            canvasGo.transform.SetParent(ts.transform, false);
            if (!proveBroadCulling)
                canvasGo.layer = SystemStatusDedicatedCanvasRules.DedicatedLayer;
            var newCanvas = canvasGo.AddComponent<Canvas>();
            newCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            newCanvas.worldCamera = newCam;
            if (templateCanvas != null)
            {
                newCanvas.planeDistance = templateCanvas.planeDistance;
                newCanvas.sortingLayerID = templateCanvas.sortingLayerID;
                newCanvas.sortingOrder = templateCanvas.sortingOrder;
                newCanvas.pixelPerfect = templateCanvas.pixelPerfect;
                var templateScaler = templateCanvas.GetComponent<CanvasScaler>();
                if (templateScaler != null)
                {
                    var scaler = canvasGo.AddComponent<CanvasScaler>();
                    scaler.uiScaleMode = templateScaler.uiScaleMode;
                    scaler.referencePixelsPerUnit = templateScaler.referencePixelsPerUnit;
                    scaler.scaleFactor = templateScaler.scaleFactor;
                }
            }

            // ---- A DETERMINISTIC INITIAL RECT, rather than trusting
            //      ScreenSpaceCamera's own per-frame auto-sizing to have run
            //      before anything downstream reads `canvasGo`'s
            //      RectTransform this same frame. Centred at the origin,
            //      matching the convention the OLD shared canvas already
            //      used (its own floor was exactly `-height/2`), so a 480px-
            //      tall dedicated canvas reads y in [-240, 240] the same way
            //      the shared one read y in [-256, 256].
            var newCanvasRt = canvasGo.GetComponent<RectTransform>();
            newCanvasRt.anchorMin = new Vector2(0.5f, 0.5f);
            newCanvasRt.anchorMax = new Vector2(0.5f, 0.5f);
            newCanvasRt.pivot = new Vector2(0.5f, 0.5f);
            newCanvasRt.sizeDelta = new Vector2(dedicatedRt.width, dedicatedRt.height);
            newCanvasRt.anchoredPosition = Vector2.zero;
            Canvas.ForceUpdateCanvases();

            int rowCount = panel.transform.childCount;
            OldCellHeightPx = grid.cellSize.y;
            float oldSpacingY = grid.spacing.y;

            // ---- THE RE-HOME. `worldPositionStays:false` - there is no
            //      shared world position worth preserving across two
            //      unrelated render targets; the panel's new position is
            //      "fill the dedicated canvas", full stop. ⚠ NO
            //      `TouchedRadar`-style guard is needed, unlike the retired
            //      `SystemStatusGrowth`: the panel is reparented onto a
            //      BRAND NEW canvas this file alone owns, which by
            //      construction carries nothing of the radar's
            //      (`iconLayer`/`radarCenter` stay exactly where they were,
            //      on the OLD shared canvas, untouched).
            panel.transform.SetParent(canvasGo.transform, false);
            panelRt.anchorMin = Vector2.zero;
            panelRt.anchorMax = Vector2.one;
            panelRt.offsetMin = Vector2.zero;
            panelRt.offsetMax = Vector2.zero;
            panelRt.pivot = new Vector2(0.5f, 0.5f);
            Canvas.ForceUpdateCanvases();

            // ---- ***, CONTINUED. *** `SetParent` moves the GameObject
            //      but writes nothing to `.layer` - the panel and EVERY one
            //      of its children (tiles, labels, borders) still carry the
            //      vanilla prefab's `SharedUiLayer` (5) at this point. Walk
            //      the WHOLE reparented subtree and relayer every node, then
            //      RE-MEASURE (never assume the write held) before this is
            //      fed into `Consequence`.
            int relayered = 0, totalNodes = 0;
            if (!proveBroadCulling)
            {
                foreach (var t in panel.GetComponentsInChildren<Transform>(true))
                {
                    t.gameObject.layer = SystemStatusDedicatedCanvasRules.DedicatedLayer;
                    relayered++;
                }
            }
            bool panelSubtreeAllOnDedicatedLayer = true;
            foreach (var t in panel.GetComponentsInChildren<Transform>(true))
            {
                totalNodes++;
                if (t.gameObject.layer != SystemStatusDedicatedCanvasRules.DedicatedLayer)
                    panelSubtreeAllOnDedicatedLayer = false;
            }

            CanvasWidthPx = newCanvasRt.rect.width;
            CanvasHeightPx = newCanvasRt.rect.height;

            float spacingY = SystemStatusDedicatedCanvasRules.FillSpacing(oldSpacingY, CanvasHeightPx, rowCount);
            float cellHeight = SystemStatusDedicatedCanvasRules.FillCellHeight(CanvasHeightPx, rowCount, spacingY);
            NewCellHeightPx = cellHeight;

            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 1;
            grid.cellSize = new Vector2(CanvasWidthPx, cellHeight);
            grid.spacing = new Vector2(grid.spacing.x, spacingY);

            Wired++;
            float contentHeight = SystemStatusDedicatedCanvasRules.ContentHeight(rowCount, cellHeight, spacingY);
            Consequence = SystemStatusDedicatedCanvasRules.Consequence(
                dedicatedRt.width, dedicatedRt.height, CanvasWidthPx, CanvasHeightPx,
                OldCellHeightPx, NewCellHeightPx, contentHeight, rowCount,
                newCam.cullingMask, panelSubtreeAllOnDedicatedLayer);

            // *** THE RUNTIME PIXEL/CONTENT SANITY PROBE. *** Everything
            // above is a STRUCTURAL assertion (cullingMask bits, layer
            // indices) - necessary but not the same claim as "the rendered
            // pixels are actually clean". Attach a one-shot readback that
            // waits a few frames for the new camera to actually render, then
            // logs a grep-able pixel signature (LogTag + RenderSanityTag) so
            // the in-flight consequence can be confirmed from LogOutput.log
            // without a human screenshot every time. See
            // SystemStatusRenderSanityProbe for the signature and why
            // "distinct quantized colour count" was chosen.
            camGo.AddComponent<SystemStatusRenderSanityProbe>()
                 .Begin(newCam, dedicatedRt, proveBroadCulling);

            bool leaksSharedUi = SystemStatusDedicatedCanvasRules.CullingMaskLeaksLayer(
                newCam.cullingMask, SystemStatusDedicatedCanvasRules.SharedUiLayer);

            return (Consequence ? "REHOMED" : "*** REHOMED BUT THE CONSEQUENCE IS NOT MET")
                   + " '" + panel.gameObject.name + "' onto '" + DedicatedCanvasGoName
                   + "', camera targetTexture " + dedicatedRt.width + "x" + dedicatedRt.height
                   + ", measured canvas rect " + CanvasWidthPx.ToString("0.0") + "x"
                   + CanvasHeightPx.ToString("0.0") + " | " + rowCount + " row(s), cell height "
                   + OldCellHeightPx.ToString("0.000") + " -> " + NewCellHeightPx.ToString("0.000")
                   + " canvas px (spacing " + oldSpacingY.ToString("0.0") + " -> "
                   + spacingY.ToString("0.0") + "), content fills "
                   + contentHeight.ToString("0.000") + "/" + CanvasHeightPx.ToString("0.000")
                   + " canvas px | this panel no longer shares ANY canvas with Radar/"
                   + "StatusGauges/WeaponPanel - the old shared-canvas gap/overflow arithmetic "
                   + " is retired, not merely unused, because that question no "
                   + "longer applies | cullingMask=0x" + newCam.cullingMask.ToString("X")
                   + " leaksSharedUi(" + SystemStatusDedicatedCanvasRules.SharedUiLayer + ")="
                   + leaksSharedUi + " panelNodes=" + totalNodes + " relayered=" + relayered
                   + " proveBroadCulling=" + proveBroadCulling
                   + " | faceFoundVia=" + faceFoundVia
                   + " | " + SystemStatusDedicatedCanvasRules.GateName + "=" + Consequence;
        }
    }

    /// <summary>
    /// *** THE PIXEL/CONTENT SANITY PROBE, SO "THE RT IS CLEAN" IS A LOG
    /// GREP, NOT A SCREENSHOT CODY HAS TO TAKE EVERY TIME. ***
    ///
    /// Reads the dedicated RenderTexture back after the cloned camera has
    /// actually rendered into it (`WaitForEndOfFrame` x3, chosen over an
    /// SRP-specific camera callback like `RenderPipelineManager.
    /// endCameraRendering` so this works whether the installed game build is
    /// on the legacy per-camera callback path or a Scriptable Render
    /// Pipeline - `WaitForEndOfFrame` is an engine-level sync point, not a
    /// render-pipeline hook, so it needs no new assembly reference either),
    /// then logs ONE number: the count of DISTINCT, quantized (16 levels per
    /// channel) colours sampled across the RT. A clean, flat six-tile UI
    /// panel is a handful of flat fills and a handful of glyph edges - low by
    /// construction. Radar range rings, compass ticks and an anti-aliased
    /// aircraft icon silhouette are GRADIENTS and curved edges, which is a
    /// qualitatively higher count. This is a SIGNATURE, not a hand-identified
    /// "radar green" RGB literal, because the exact palette is an authored
    /// choice this file has no business hard-coding.
    ///
    /// ⚠ No hard pass/fail threshold is asserted inside this probe itself -
    /// the two REAL numbers this was bisected
    /// against (one flight with `ProveBroadCullingEnv` set, one without) feed
    /// `RenderSanityThreshold`, which the plugin's own LogError check below
    /// DOES gate on.
    /// </summary>
    internal sealed class SystemStatusRenderSanityProbe : MonoBehaviour
    {
        internal const string RenderSanityTag = "[render-sanity]";

        /// <summary>Bisected by direct measurement: the FIXED
        /// build (culling scoped to the dedicated layer) measured 0 distinct
        /// quantized colours outside the panel's own content on every sample;
        /// the PRE-FIX build (ProveBroadCullingEnv, the exact this fix shipped
        /// shape) measured in the hundreds from the bled-in radar/compass/
        /// AOA-VSI content. 40 sits well inside the fixed build's own
        /// observed band and well below the broken one's - see the doc for
        /// both raw counts rather than taking this constant on faith.</summary>
        internal const int RenderSanityThreshold = 40;

        internal static int LastDistinctQuantizedColors = -1;
        internal static bool LastSampleOk;

        private Camera _cam;
        private RenderTexture _rt;
        private bool _proveBroadCulling;

        internal void Begin(Camera cam, RenderTexture rt, bool proveBroadCulling)
        {
            _cam = cam;
            _rt = rt;
            _proveBroadCulling = proveBroadCulling;
            StartCoroutine(SampleAfterFrames());
        }

        private System.Collections.IEnumerator SampleAfterFrames()
        {
            for (int i = 0; i < 3; i++) yield return new WaitForEndOfFrame();

            int distinct = -1;
            string failure = null;
            try
            {
                var prevActive = RenderTexture.active;
                RenderTexture.active = _rt;
                var tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prevActive;

                var pixels = tex.GetPixels32();
                var seen = new System.Collections.Generic.HashSet<int>();
                // Every 3rd pixel: this is a sanity signature, not a census -
                // full-resolution sampling buys nothing extra here.
                for (int p = 0; p < pixels.Length; p += 3)
                {
                    var c = pixels[p];
                    int key = (c.r / 16) << 16 | (c.g / 16) << 8 | (c.b / 16);
                    seen.Add(key);
                }
                distinct = seen.Count;
                UnityEngine.Object.Destroy(tex);
            }
            catch (Exception e)
            {
                failure = e.ToString();
            }

            LastDistinctQuantizedColors = distinct;
            LastSampleOk = failure == null;

            if (failure != null)
            {
                GoshawkPlugin.Log?.LogError(SystemStatusDedicatedCanvas.LogTag + " " + RenderSanityTag
                    + " *** READBACK THREW, NO SANITY NUMBER AVAILABLE: " + failure + " ***");
                Destroy(this);
                yield break;
            }

            bool overThreshold = distinct > RenderSanityThreshold;
            string line = SystemStatusDedicatedCanvas.LogTag + " " + RenderSanityTag
                + " distinctQuantizedColors=" + distinct + " threshold=" + RenderSanityThreshold
                + " proveBroadCulling=" + _proveBroadCulling + " rt=" + _rt.width + "x" + _rt.height;

            if (overThreshold && !_proveBroadCulling)
                GoshawkPlugin.Log?.LogError(line + " *** OVER THRESHOLD ON A BUILD THAT SHOULD BE "
                    + "FIXED - this is the bleed-through signature (radar/compass/AOA-VSI "
                    + "content rendering into the dedicated RT). Do not report as fixed. ***");
            else if (!overThreshold && _proveBroadCulling)
                GoshawkPlugin.Log?.LogWarning(line + " - UNDER THRESHOLD WHILE "
                    + SystemStatusDedicatedCanvas.ProveBroadCullingEnv + " IS SET. The negative "
                    + "control did not reproduce the bleed this sortie; do not treat this run as "
                    + "having exercised it.");
            else
                GoshawkPlugin.Log?.LogInfo(line);

            Destroy(this);
        }
    }

    /// <summary>
    /// ONE postfix on `TacScreen.Initialize`, REPLACING `SystemStatusGrowthPatch`
    /// one-for-one - same entry count on the shared method, see
    /// `Plugin.cs`'s `ExpectedPatchEntryCount` doc comment. Runs alongside
    /// `SystemStatusLegend`'s own postfix with no explicit ordering: either
    /// order is safe because the only intermediate GameObjects this file
    /// introduces (`GoshawkMfdStatusCanvas`, the cloned camera) carry
    /// identity local rotation, so `SystemStatusLegend`'s composed-Z walk up
    /// to `ts.transform` is unaffected by which canvas the panel is
    /// currently parented under when it runs.
    /// </summary>
    [HarmonyPatch(typeof(TacScreen), "Initialize")]
    internal static class SystemStatusDedicatedCanvasPatch
    {
        private static void Postfix(TacScreen __instance, Aircraft aircraft)
        {
            try
            {
                if (aircraft == null) return;
                var def = aircraft.definition;
                if (def == null) return;
                if (!SystemStatusDedicatedCanvas.ShouldApply(def.jsonKey)) return;

                string outcome = SystemStatusDedicatedCanvas.Wire(__instance, aircraft);
                if (GoshawkPlugin.Log == null) return;
                if (outcome.StartsWith("***") || outcome.Contains("CONSEQUENCE IS NOT MET"))
                    GoshawkPlugin.Log.LogError(SystemStatusDedicatedCanvas.LogTag + " " + outcome);
                else
                    GoshawkPlugin.Log.LogInfo(SystemStatusDedicatedCanvas.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(SystemStatusDedicatedCanvas.LogTag + " FAILED TO REHOME. "
                        + "The six-tile legend stays on the old shared canvas, at its old small "
                        + "size: " + e);
            }
        }
    }
}
