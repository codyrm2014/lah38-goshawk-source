using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE RADAR PAGE STAYS ON THE BOTTOM SURFACE. THE OTHER HALF OF
    /// THE SPEC THAT WAS SPECIFIED AND NOT SHIPPED. ***
    ///
    ///   "i want the radar on the bottom screen permanently and the target cam
    ///    on the top, i want to see both at once"
    ///
    /// this fix delivered the top half: the target cam's picture now lands on
    /// `mfd_tcam_L`, the upper face, instead of on the 20-vertex display HOUSING
    /// whose UV0 is one degenerate point. That alone leaves him with the
    /// PICTURE ON BOTH SCREENS the instant he designates - better than a dead
    /// screen, and still not what he asked for. This file is the bottom half.
    ///
    /// ⚠⚠ WHAT IT IS, MEASURED, AND WHY IT IS A RE-ARCHITECTURE RATHER THAN A
    /// RE-ASSIGNMENT. The swap is VANILLA BEHAVIOUR INHERITED FROM SINGLE-SCREEN
    /// HELICOPTERS. `TacScreen.targetCamDisplay` is a GameObject INSIDE the tac
    /// canvas, and `TacScreen_OnCamToggle` (`TacScreen.cs:242-247`) `SetActive`s
    /// it on every cam toggle. Nothing is re-pointed, nothing is re-parented:
    /// an overlay is switched on over the radar page.
    ///
    /// THREE-WAY COMPARATOR DIFF, run first as the standing lesson requires,
    /// measured off the ripped canvas prefabs rather than argued:
    ///
    ///                    targetCamDisplay                     sibling of the radar page?
    ///   SAH-46 Chicane   Canvas/TargetCam         (RawImage)  YES - Canvas/Radar
    ///   UH-90 Ibis       Canvas/Border/targetCamBackground    YES - Border/Radar
    ///   ours             Canvas/TargetCam         (RawImage)  YES - we instantiate the
    ///                                                        Chicane's canvas by name
    ///
    /// ⇒ FOUR MEASUREMENTS THAT DECIDE THE DESIGN:
    ///
    ///   1. THE OVERLAY IS A SIBLING OF THE RADAR PAGE, NEVER ITS PARENT. On
    ///      both comparators `Radar` and the cam overlay sit side by side under
    ///      the same RectTransform. So suppressing the overlay CANNOT hide the
    ///      radar - there is nothing to re-enable, and that is why this fix is
    ///      a suppression and not a page manager.
    ///
    ///   2. AND IT COVERS THE RADAR EXACTLY. On the Chicane's 1024x512 canvas
    ///      the overlay's rect is x 94..670, y 128..512 and `Radar`'s is
    ///      x 120..504, y 128..512 - the radar is STRICTLY INSIDE the overlay on
    ///      both axes. 100 % occlusion, pixel-measured. The page is not
    ///      "partly covered"; while the cam is up the radar is gone.
    ///
    ///   3. BOTH CAM OVERLAYS BIND THE SAME RENDER TEXTURE WE PUT ON THE TOP
    ///      FACE. `Canvas/TargetCam` and `Canvas/LandingCam` are both RawImages
    ///      whose texture is `RenderTexture/TargetWindowRender` - the identical
    ///      asset that `Material/targetCamDisplay.mat` carries and that this fix bound to `mfd_tcam_L`. So after this fix the bottom overlay is a STRICT
    ///      DUPLICATE of the top face. Suppressing it removes a duplicate; it
    ///      does not remove a view.
    ///
    ///   4. BOTH COMPARATORS HAVE ONE DISPLAY SURFACE AND WE HAVE TWO. That is
    ///      the whole reason vanilla behaves this way and the whole reason it is
    ///      wrong here. There is no field to set: the engine has no concept of a
    ///      second surface to send the picture to.
    ///
    /// ⚠ SCOPED TO `LAH38_Goshawk`, TWICE OVER.
    ///   * the Harmony postfix refuses unless `aircraft.definition.jsonKey` is
    ///     ours, so no other aircraft's canvas is touched;
    ///   * and it is INHERENTLY LOCAL-PLAYER-ONLY without any check of ours,
    ///     because `Cockpit.cs:105-111` builds a `TacScreen` solely when
    ///     `SceneSingleton&lt;CombatHUD&gt;.i.aircraft == aircraft`. A remote or AI
    ///     Goshawk has no tac canvas for this code to find.
    ///
    /// ⚠⚠ WHY A LATE EVENT SUBSCRIBER AND NOT A PATCH ON
    /// `TacScreen_OnCamToggle`. `TacScreen.Initialize` subscribes to
    /// `aircraft.targetCam.onCamToggle` at its FOURTH statement
    /// (`TacScreen.cs:89`). A postfix on `Initialize` therefore runs strictly
    /// AFTER that subscription, and C# multicast delegates invoke in
    /// registration order - so our handler is guaranteed to run after
    /// `TacScreen`'s on every toggle, in the same call, before anything renders.
    /// There is no frame on which the overlay is visible and no flicker. The
    /// alternative - patching the private `TacScreen_OnCamToggle` - would hook a
    /// method shared by every aircraft in the game and make the scoping a
    /// runtime name compare instead of a structural one.
    ///
    /// ⚠ THE CLOCK IS PUT BACK, because hiding it was a consequence of the
    /// overlay and not a choice. `TacScreen.cs:252-255` does
    /// `timeObject.SetActive(!e.enabled)` when `targetCamHidesTime` is true, and
    /// it is true on the Chicane's canvas. With the overlay suppressed there is
    /// nothing for the clock to collide with, so hiding it on designation would
    /// be a NEW defect introduced by this fix: he would lose the time-of-day
    /// readout from the bottom screen every time he locked something.
    ///
    /// ⚠ THE LANDING CAM IS SUPPRESSED TOO, AND THAT IS DELIBERATE AND
    /// REVERSIBLE. Measurement 3 above applies to it identically - same
    /// RenderTexture, same rect, same 100 % occlusion of the radar - so leaving
    /// it switched would reinstate exactly the defect being fixed, in landing
    /// mode. `GOSHAWK_MFD_KEEP_LANDING_OVERLAY=1` restores vanilla behaviour for
    /// the landing cam alone if he wants it to take the bottom surface.
    /// </summary>
    internal static class MfdRadarPage
    {
        /// <summary>
        /// Set this environment variable to keep the vanilla landing-cam
        /// overlay on the bottom surface. The target-cam overlay is suppressed
        /// either way: that one is the owner's explicit request.
        /// </summary>
        internal const string KeepLandingOverlayEnv = "GOSHAWK_MFD_KEEP_LANDING_OVERLAY";

        /// <summary>*** THE GREP TOKEN FOR THE IN-FLIGHT CONSEQUENCE. ***</summary>
        internal const string LogTag = "[mfd-radar]";

        /// <summary>How many canvases this has been wired onto. One, on a local
        /// sortie in a Goshawk; zero otherwise.</summary>
        internal static int Wired;

        /// <summary>Cam toggles observed, and of those, how many left the radar
        /// page presented. These must be EQUAL - see `Consequence` below.</summary>
        internal static int Toggles, RadarPresentedOnToggle, OverlaySuppressed;

        // ---------------------------------------------------------------- refs
        private static readonly FieldInfo FTargetCamDisplay =
            AccessTools.Field(typeof(TacScreen), "targetCamDisplay");
        private static readonly FieldInfo FLandingCamDisplay =
            AccessTools.Field(typeof(TacScreen), "landingCamDisplay");
        private static readonly FieldInfo FTimeObject =
            AccessTools.Field(typeof(TacScreen), "timeObject");
        private static readonly FieldInfo FTargetCamHidesTime =
            AccessTools.Field(typeof(TacScreen), "targetCamHidesTime");
        private static readonly FieldInfo FRadarCenter =
            AccessTools.Field(typeof(TacScreen), "radarCenter");
        private static readonly FieldInfo FTargetScreenRenderer =
            AccessTools.Field(typeof(TargetCam), "targetScreenRenderer");
        private static readonly FieldInfo FTargetList =
            AccessTools.Field(typeof(TargetCam), "targetList");

        /// <summary>
        /// Every field this fix depends on, named in ONE place -
        /// `MfdRadarRules`, which a standalone unit test links - so the
        /// plugin's startup check and the fixture's metadata census cannot
        /// drift apart.
        /// </summary>
        internal static string[] RequiredTacScreenFields
            => MfdRadarRules.RequiredTacScreenFields;

        internal static bool AllFieldsResolved =>
            FTargetCamDisplay != null && FLandingCamDisplay != null
            && FTimeObject != null && FTargetCamHidesTime != null
            && FRadarCenter != null;

        /// <summary>The scoping decision. Rule in `MfdRadarRules`.</summary>
        internal static bool ShouldApply(string aircraftJsonKey)
            => MfdRadarRules.ShouldApply(aircraftJsonKey, SalvoOrder.GoshawkJsonKey);

        /// <summary>
        /// *** THE CONSEQUENCE PREDICATE. *** Deliberately NOT "a SetActive call
        /// was intercepted" - the full derivation and the three independently
        /// falsifiable terms are in `MfdRadarRules.Consequence`, which the
        /// fixture links and exercises over the whole truth table.
        /// </summary>
        internal static bool Consequence(bool designated, bool radarPresented,
                                         bool overlaySuppressed)
            => MfdRadarRules.Consequence(designated, radarPresented, overlaySuppressed);

        /// <summary>
        /// Wire one freshly-initialised tac canvas. Returns the human-readable
        /// outcome for the log; never throws.
        /// </summary>
        internal static string Wire(TacScreen ts, Aircraft ac)
        {
            if (ts == null || ac == null) return "no TacScreen or no Aircraft";
            if (!AllFieldsResolved)
                return "*** ONE OF TacScreen's FIELDS DID NOT RESOLVE - the radar page will "
                       + "still be covered by the target cam overlay. Required: "
                       + string.Join(", ", RequiredTacScreenFields) + " ***";

            var overlay = FTargetCamDisplay.GetValue(ts) as GameObject;
            var landing = FLandingCamDisplay.GetValue(ts) as GameObject;
            var timeObj = FTimeObject.GetValue(ts) as GameObject;
            var radarCenter = FRadarCenter.GetValue(ts) as Transform;
            var radarPage = RadarPage(radarCenter, ts.transform);

            if (overlay == null)
                return "*** TacScreen.targetCamDisplay is NULL on this canvas - nothing to "
                       + "suppress, and `TacScreen.Initialize` would have thrown at its own "
                       + "line 90 before reaching here ***";

            bool keepLanding = !string.IsNullOrEmpty(
                Environment.GetEnvironmentVariable(KeepLandingOverlayEnv));

            // ⚠ THE ENGINE'S OWN CLOCK-HIDING IS TURNED OFF, not fought on every
            // toggle. `targetCamHidesTime` is the flag; leaving it true and
            // re-enabling the clock in the handler would work but would be a
            // second place where the two of us disagree about the same object.
            try { FTargetCamHidesTime.SetValue(ts, false); } catch { }

            // The overlays are already inactive here: `TacScreen.Initialize`
            // sets both false at its lines 90-91, and this postfix runs after
            // Initialize returns. The subscription below is what keeps them that
            // way.
            var cam = ac.targetCam;
            if (cam == null)
                return "*** Aircraft.targetCam is NULL - `TacScreen.cs:89` dereferences it "
                       + "unguarded, so this cannot happen on a canvas that initialised ***";

            cam.onCamToggle += e =>
            {
                try { OnToggle(ts, cam, overlay, landing, timeObj, radarPage, keepLanding, e); }
                catch { /* a suppression that throws must not break the cam */ }
            };
            Wired++;

            return "WIRED on '" + ts.gameObject.name + "': overlay='" + overlay.name
                   + "'" + (landing != null ? " landing='" + landing.name + "'" : "")
                   + " radarPage='" + (radarPage != null ? radarPage.name : "NOT FOUND")
                   + "' clock='" + (timeObj != null ? timeObj.name : "-")
                   + "' targetCamHidesTime->false"
                   + (keepLanding ? "  [" + KeepLandingOverlayEnv + " SET: the landing cam "
                                  + "overlay is left on vanilla behaviour]" : "")
                   + ". Our handler is registered AFTER TacScreen's own (TacScreen.cs:89 runs "
                   + "inside Initialize, this runs after it returns), so it is invoked second "
                   + "in the same call and there is no frame on which the overlay is visible.";
        }

        private static void OnToggle(TacScreen ts, TargetCam cam, GameObject overlay,
                                     GameObject landing, GameObject timeObj,
                                     Transform radarPage, bool keepLanding,
                                     TargetCam.OnCamToggle e)
        {
            Toggles++;

            bool landingMode = e.camMode == TargetCam.CamMode.landingMode;
            GameObject subject = landingMode ? landing : overlay;
            bool suppressThisOne = !(landingMode && keepLanding);

            if (suppressThisOne && subject != null && subject.activeSelf)
                subject.SetActive(false);
            // And the sibling overlay, because `TacScreen_OnCamToggle` only ever
            // touches one of the two per call: a landing toggle leaves a stale
            // target-cam overlay up, which is the same occlusion wearing the
            // other name.
            if (!landingMode && landing != null && landing.activeSelf && !keepLanding)
                landing.SetActive(false);
            if (landingMode && overlay != null && overlay.activeSelf)
                overlay.SetActive(false);

            if (timeObj != null && !timeObj.activeSelf) timeObj.SetActive(true);

            // ---------------- the consequence, OBSERVED, not asserted --------
            int designatedCount = DesignatedCount(cam);
            bool radarPresented = radarPage != null && radarPage.gameObject.activeInHierarchy;
            bool overlaySuppressed =
                (overlay == null || !overlay.activeInHierarchy)
                && (keepLanding || landing == null || !landing.activeInHierarchy);
            if (overlaySuppressed) OverlaySuppressed++;
            if (radarPresented) RadarPresentedOnToggle++;

            bool consequence = Consequence(designatedCount > 0, radarPresented,
                                           overlaySuppressed);
            string line = LogTag + " camToggle enabled=" + e.enabled
                          + " mode=" + e.camMode
                          + " designatedTargets=" + designatedCount
                          + " | radarPage='" + (radarPage != null ? radarPage.name : "-")
                          + "' activeInHierarchy=" + radarPresented
                          + " | targetCamOverlay='" + (overlay != null ? overlay.name : "-")
                          + "' activeInHierarchy="
                          + (overlay != null && overlay.activeInHierarchy)
                          + " | landingOverlay='" + (landing != null ? landing.name : "-")
                          + "' activeInHierarchy="
                          + (landing != null && landing.activeInHierarchy)
                          + " | topFace=" + TopFaceDescription()
                          + " | CONSEQUENCE(radar presented on the bottom WHILE a target is "
                          + "designated)=" + (designatedCount > 0 ? consequence.ToString()
                                                                  : "n/a (nothing designated)")
                          + "  toggles=" + Toggles
                          + " radarPresented=" + RadarPresentedOnToggle
                          + " overlaySuppressed=" + OverlaySuppressed;

            if (GoshawkPlugin.Log == null) return;
            if (designatedCount > 0 && !consequence)
                GoshawkPlugin.Log.LogError(
                    line + "  *** THE OWNER'S SPEC IS NOT BEING MET ON THIS TOGGLE. Either "
                    + "the radar page is not presented or an overlay is still up. DO NOT "
                    + "report 'radar permanently on the bottom' as working. ***");
            else
                GoshawkPlugin.Log.LogInfo(line);
        }

        /// <summary>
        /// How many units the target cam is actually designating, read from
        /// `TargetCam.targetList`. -1 when it cannot be read, which is reported
        /// rather than silently treated as zero.
        /// </summary>
        internal static int DesignatedCount(TargetCam cam)
        {
            if (cam == null || FTargetList == null) return -1;
            try
            {
                var list = FTargetList.GetValue(cam) as ICollection;
                return list == null ? 0 : list.Count;
            }
            catch { return -1; }
        }

        /// <summary>
        /// Describe where the target cam's picture is actually going, so one
        /// line proves "I see both at once" rather than only "the bottom one is
        /// clean". `TargetCam.targetScreenRenderer` is the top face after this fix;
        /// this fix moved it off the display housing onto `mfd_tcam_L`.
        /// </summary>
        internal static string TopFaceDescription()
        {
            try
            {
                var cam = CombatHudAircraftTargetCam();
                if (cam == null || FTargetScreenRenderer == null) return "unreadable";
                var r = FTargetScreenRenderer.GetValue(cam) as Renderer;
                if (r == null) return "targetScreenRenderer=NULL (no home for the picture)";
                var m = r.sharedMaterial;
                return "'" + r.gameObject.name + "' material='"
                       + (m != null ? m.name : "none") + "'";
            }
            catch { return "unreadable"; }
        }

        private static TargetCam CombatHudAircraftTargetCam()
        {
            try
            {
                var hud = SceneSingleton<CombatHUD>.i;
                var ac = hud != null ? hud.aircraft : null;
                return ac != null ? ac.targetCam : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// The radar PAGE: the ancestor of `radarCenter` that is a direct child
        /// of the object holding the whole page set. Walked rather than named,
        /// because the Chicane's is `Canvas/Radar` and the Ibis's is
        /// `Canvas/Border/Radar` - a hard-coded path would be right on exactly
        /// one of them, and we instantiate the Chicane's canvas today.
        /// </summary>
        internal static Transform RadarPage(Transform radarCenter, Transform tacScreenRoot)
        {
            if (radarCenter == null) return null;
            var t = radarCenter;
            while (t.parent != null && t.parent != tacScreenRoot)
            {
                if (string.Equals(t.name, "Radar", StringComparison.Ordinal)) return t;
                t = t.parent;
            }
            // Fall back to the outermost ancestor below the canvas root, which is
            // the page either way.
            return t;
        }
    }

    /// <summary>
    /// ⚠ POSTFIX ON `Initialize`, NOT A PREFIX AND NOT ON THE TOGGLE HANDLER.
    /// The postfix position is load-bearing: `TacScreen.Initialize` subscribes
    /// to `onCamToggle` at `TacScreen.cs:89`, so running after it returns is
    /// what puts our handler second in the multicast chain. A prefix would make
    /// us FIRST, and `TacScreen`'s `SetActive(true)` would then overwrite the
    /// suppression on every single toggle - a fix that compiles, registers,
    /// logs, and does nothing.
    /// </summary>
    [HarmonyPatch(typeof(TacScreen), "Initialize")]
    internal static class MfdRadarPagePatch
    {
        private static void Postfix(TacScreen __instance, Aircraft aircraft)
        {
            try
            {
                if (aircraft == null) return;
                var def = aircraft.definition;
                if (def == null) return;
                if (!MfdRadarPage.ShouldApply(def.jsonKey)) return;

                string outcome = MfdRadarPage.Wire(__instance, aircraft);
                if (GoshawkPlugin.Log == null) return;
                if (outcome.StartsWith("***"))
                    GoshawkPlugin.Log.LogError(MfdRadarPage.LogTag + " " + outcome);
                else
                    GoshawkPlugin.Log.LogInfo(MfdRadarPage.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(
                        MfdRadarPage.LogTag + " the suppression failed to wire and the target "
                        + "cam overlay will cover the radar page on the bottom surface: " + e);
            }
        }
    }
}
