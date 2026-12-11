using BepInEx;
using BepInEx.Logging;
#if GOSHAWK_TELEMETRY
// KeyboardShortcut, for the telemetry overlay's toggle and peak-reset hotkeys.
// Guarded so the release compile is byte-identical to one that never knew the
// overlay existed.
using BepInEx.Configuration;
#endif
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// - toolchain proof, plus THIS FIX'S ALTERNATING SALVO patch.
    ///
    /// The announcement below is still the chain proof: SDK builds ->
    /// correct target framework -> BepInEx discovers and loads the assembly ->
    /// our code runs in-process. If it is not in BepInEx/LogOutput.log, nothing
    /// else here ran either.
    ///
    /// 1 adds exactly one Harmony patch, a prefix on
    /// WeaponStation.SortWeapons, which makes mirrored rocket pods fire
    /// alternately instead of emptying one side first. It is scoped to this
    /// aircraft by an ordinal compare on Aircraft.definition.jsonKey and
    /// returns true unconditionally, so the engine's own sort always runs.
    /// See AlternatingSalvo.cs for the inertness argument; a standalone
    /// unit test fails if the guard is
    /// removed.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class GoshawkPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "codyrm2014.lah38goshawk";
        public const string PluginName = "LAH-38 Goshawk";
        public const string PluginVersion = "0.1.1";

        /// <summary>
        /// How many engine methods this plugin MUST have patched by the end of
        /// Awake: WeaponStation.SortWeapons (alternating salvo),
        /// CombatHUD.ShowWeaponStation and CombatHUD.LateUpdate (the rocket
        /// aiming marks). Asserted by the self-test below, so a patch that
        /// silently fails to bind - a renamed engine method, a registration line
        /// nobody added - becomes an ERROR line in the log rather than a feature
        /// that quietly does not exist.
        /// </summary>
        /// ⚠ this fix takes this from 6 to 7: a POSTFIX on TacScreen.Initialize,
        /// which suppresses the vanilla target-cam overlay on OUR tac canvas so
        /// the radar page stays on the bottom surface.
        /// ⚠ this fix takes it to 8: a POSTFIX on Aircraft.OnStartClient, which
        /// wires canopy cracking onto the two interior glass twins.
        /// ⚠ this fix takes it to 9: a POSTFIX on EngineTelemetry.Start, a method
        /// nobody here had patched before, which corrects the Chicane-scaled
        /// engine/thrust gauge needles to our own measured engine specs.
        /// ⚠ does NOT move this constant: RadarGrowthPatch's prefix+postfix
        /// land on TacScreen.Initialize, a method already in this count via
        /// MfdRadarPage. See ExpectedPatchEntryCount for why the ENTRY count
        /// moves instead.
        /// ⚠ ALSO does NOT move this constant, same reason: SystemStatus-
        /// GrowthPatch's single postfix lands on TacScreen.Initialize too.
        public const int ExpectedPatchCount = 9;

        /// <summary>
        /// *** HOW MANY PATCH ENTRIES WE OWN, AND IT EXISTS BECAUSE
        /// `ExpectedPatchCount` HAS A BLIND SPOT THE NEXT FEATURE WALKED
        /// STRAIGHT INTO. ***
        ///
        /// `Harmony.GetAllPatchedMethods` enumerates METHODS, so a SECOND
        /// patch on a method we already patch is invisible to that count.
        /// This fix adds a second POSTFIX to `TacScreen.Initialize` - which
        /// `MfdRadarPage` already patches - so had it failed to bind, the
        /// self-test would still have printed `8/8 patches bound - OK` on a
        /// build whose legend fix did not exist. **That is the exact "gate
        /// green on an absent feature" shape the method count was added to
        /// prevent, reappearing one method deeper.**
        ///
        /// This counts our PREFIX + POSTFIX + TRANSPILER + FINALIZER entries
        /// across every method, so it moves whenever a patch is added or
        /// silently dropped, including a second patch on a shared method.
        ///
        /// The 11, enumerated so the next edit can check it by hand:
        ///   AiCollective         AutoAim prefix + postfix, Boresight prefix
        ///                        + postfix                            = 4
        ///   AiHeloMainPart       AIHeloTakeoffState transpiler         = 1
        ///   AlternatingSalvo     WeaponStation.SortWeapons prefix      = 1
        ///   CanopyGlass          Aircraft.OnStartClient postfix        = 1
        ///   MfdRadarPage         TacScreen.Initialize postfix          = 1
        ///   RocketPipper         CombatHUD x2 postfix                  = 2
        ///   SystemStatusLegend   TacScreen.Initialize postfix  = 1
        ///   TacScreenBothPictures TacScreen.Initialize postfix  = 1
        ///   DescentRollInstrument AutopilotHelo.BoresightAim postfix
        ///                        + AutopilotHelo.AutoAim postfix  = 2
        ///   EngineGaugeScale     EngineTelemetry.Start postfix       = 1
        ///
        /// ⚠⚠ 11 -> 14. +1 for the tac-screen postfix, which is the
        /// **THIRD** postfix on `TacScreen.Initialize`, and +2 for the
        /// descent/roll instrument, which are the **SECOND** patches on both
        /// `AutopilotHelo` attack paths. The METHOD count stays at 8 across all
        /// three, so `ExpectedPatchCount` cannot see ANY of them - exactly the
        /// blind spot this fix opened this constant for, and exactly the shape that
        /// shipped the legend fix dead. If the tac-screen registration were
        /// forgotten the method count would still print `8/8 patches bound - OK`
        /// while the radar silently subtracted the ground picture from the scope.
        /// ⚠ 14 -> 15. UNLIKE every addition, `EngineTelemetry.Start`
        /// is a method NOBODY here had patched before, so THIS ONE DOES move
        /// `ExpectedPatchCount` too (8 -> 9) - the method count and the entry
        /// count agree for once, which is the ordinary case, not a signal
        /// that something is wrong with either constant.
        /// ⚠⚠ 15 -> 17, +2 for ONE new patch CLASS. `RadarGrowthPatch`
        /// carries a PREFIX (must run before `Initialize`'s own
        /// `metersPerPixel` derivation) AND a POSTFIX (observes the engine's
        /// own re-derivation off the grown rect) on `TacScreen.Initialize` -
        /// the method count stays 9 (that method was already patched by
        /// `MfdRadarPage`), so only the entry count can see this land. This
        /// is the FOURTH and FIFTH patch entries on that one shared method.
        /// ⚠⚠ 17 -> 18, +1. `SystemStatusGrowthPatch` is ONE postfix
        /// (no prefix needed - unlike `RadarGrowth`, nothing downstream of
        /// `TacScreen.Initialize` reads this rect before the method
        /// returns) on `TacScreen.Initialize` - the method count stays 9
        /// (already patched five times over), so again only the entry count
        /// can see this land. This is the SIXTH patch entry on that one
        /// shared method.
        /// ⚠⚠ 18 -> 19, +1. `MfdFaceCensusPatch` is ONE postfix (pure
        /// diagnostic hierarchy dump, no write) on `TacScreen.Initialize` -
        /// the method count stays 9 for the same reason as THIS FIX/; only
        /// the entry count can see this land. This is the SEVENTH patch
        /// entry on that one shared method.
        /// ⚠⚠⚠ 19 -> 19, UNCHANGED. `SystemStatusDedicatedCanvasPatch`
        /// REPLACES `SystemStatusGrowthPatch` one-for-one - both are exactly
        /// ONE postfix on `TacScreen.Initialize` - so the entry count does not
        /// move even though the class, the file and the whole mechanism did.
        /// Re-measured on the deployed build, not assumed.
        /// ⚠⚠⚠ the number above was always correct; the bug was that
        /// nothing actually called `harmony.PatchAll(typeof(MfdFaceCensusPatch))`
        /// below, so the LIVE entry count stayed 18 against this literal's 19
        /// on every launch of the deployed build. That is not this
        /// constant failing - it is this constant WORKING: the self-test
        /// below compares it against `Harmony.GetAllPatchedMethods`, live
        /// state, not against another literal, and it printed a LogError on
        /// every one of those launches. This fix adds the missing registration
        /// call and hardens the self-test logging to fail on that line instead
        /// of only printing it.
        /// </summary>
        public const int ExpectedPatchEntryCount = 19;

        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            Log.LogInfo("=====================================================");
            Log.LogInfo($"{PluginName} v{PluginVersion} loaded - toolchain proof");
            Log.LogInfo($"Unity runtime: {Application.unityVersion}");
            Log.LogInfo($"Game version: {Application.version}");
            Log.LogInfo($"Data path: {Application.dataPath}");

            // ONE patch, and it names the aircraft it is allowed to touch.
            var harmony = new Harmony(PluginGuid);
            harmony.PatchAll(typeof(AlternatingSalvoPatch));
            Log.LogInfo($"Harmony: alternating-salvo prefix on " +
                        $"WeaponStation.SortWeapons, scoped to " +
                        $"'{SalvoOrder.GoshawkJsonKey}' only");

            // *** THE UNGUIDED ROCKET IMPACT MARK. ***
            // Two POSTFIXES, both on CombatHUD, both scoped by
            // RocketImpact.ShouldApply to this airframe AND to the Lynchpin and
            // Kingpin only. Nothing is swapped: the engine's own HUD-state
            // selector runs untouched and LaserGuidedUI is still what the rocket
            // stations get, so the designator cues the owner uses when he DOES
            // laser-guide are all still there. The mark is additive.
            //
            // ⚠ EXPLICITLY REGISTERED. PatchAll(typeof(T)) takes ONE type, so
            // the two new patch classes do not come along with the salvo one -
            // and a Harmony patch that is written, correct and never registered
            // is exactly the "complete, correct, ENTIRELY UNWIRED dead code"
            // shape this project's META-GATE exists for. If the two lines below
            // are missing, the pipper is dead code that reviews as finished.
            harmony.PatchAll(typeof(RocketPipperSelectPatch));
            harmony.PatchAll(typeof(RocketPipperDrawPatch));

            // *** THE AI-CREWED TAKEOFF SHIM, AND IT IS A SHIM. ***
            // `AIHeloTakeoffState.EnterState` does
            //     mainPart = aircraft.gameObject.GetComponent<UnitPart>;
            //     mainPart.onApplyDamage +=.;        // NO GUARD
            // and MEASURED on the built artifact, the LAH-38's root carries no
            // UnitPart-derived component at all - both shipped helicopters
            // carry an AeroPart on theirs, because THEIR ROOT IS THE FUSELAGE.
            // The throw happens inside `Pilot_OnInitialize`, a subscriber to
            // the `aircraft.onInitialize` MULTICAST delegate, so it also
            // cancels `RotorShaft_OnSpawnedInPosition` - the only writer of
            // `unfolded = true`. Engine audible, rotors static, pad denied to
            // every other aircraft. See AiHeloMainPart.cs for the full
            // derivation, for why the authoring fix was REFUSED (a root part
            // detaches `fuselage` and leaves the aircraft massless), and for
            // why it cannot affect any other aircraft in the game.
            harmony.PatchAll(typeof(AiHeloMainPartPatch));
            Log.LogInfo($"Harmony: ai-mainpart TRANSPILER on " +
                        $"AIHeloTakeoffState.EnterState - " +
                        $"{AiHeloMainPartPatch.Replacements} call site(s) rewritten " +
                        $"(expected 1). Scoped by the PROPERTY (the root lacks a " +
                        $"UnitPart), not by name: identity for any conformant aircraft.");

            // *** THE AI'S COLLECTIVE CEILING. ***
            //   "yeah they are very flippy"
            //   "thye fly flat as they are going in to land which makes me
            //    think maybe they are just flying at 100 percent collective
            //    most of the time until they have to save it"
            // He was right and the brief was wrong. `AutopilotHelo.AutoAim`
            // already rate-limits the collective to +/-1.0/s, so a slew limit
            // was never the fix - the COMMAND is saturated: `num7` clamps to
            // 1.0 above 140 km/h more than ~2 km from the destination, and
            // `Lerp(., num7, num3*2)` drops the altitude term entirely above
            // half max speed. The AI therefore cruises pinned at 100%
            // collective. Clamped to 0.30/0.35 = 0.857, the fraction that
            // leaves it the SAME 2.857x thrust-to-hover the engine's own AI
            // gets on the Chicane at full lever - and within 0.007 of the
            // ~0.85 nose-authority ceiling the owner measured from his own
            // stick. `BoresightAim` additionally gets AutoAim's own +/-1.0/s,
            // which it is missing. Takeoff and the terminal landing phase are
            // untouched by construction. Full derivation in AiCollective.cs.
            harmony.PatchAll(typeof(AiCollectiveAutoAimPatch));
            harmony.PatchAll(typeof(AiCollectiveBoresightPatch));
            Log.LogInfo($"Harmony: ai-collective CEILING " +
                        $"{AiCollective.Ceiling:0.000} on AutopilotHelo.AutoAim and " +
                        $".BoresightAim (+ AutoAim's own " +
                        $"{AiCollective.CollectiveRatePerSec:0.0}/s slew limit extended " +
                        $"to BoresightAim, which has none), scoped to " +
                        $"'{SalvoOrder.GoshawkJsonKey}'. ⚠ A HUMAN PILOT CANNOT REACH " +
                        $"THIS CODE: both methods are called only from the AIHelo*State " +
                        $"machine, never from the input path.");

            // *** THE COLLECTIVE TELEMETRY, ANNOUNCED SO SILENCE IS
            //     DISTINGUISHABLE FROM A QUIET AIRCRAFT. ***
            // No patch of its own: it is sampled from the two postfixes
            // that already exist, reads only, and writes nothing to any engine
            // object. It exists because `AiCollective.Report` latches after the
            // FIRST clamp, so SlewHits/CeilingHits were counted and never
            // printed - and the one line the owner's log does carry arrived via
            // CEILING, never via slew. Until these numbers come back off a real
            // sortie there is no evidence the raw command ever descends faster
            // than the engine's own 1.0/s, and typing a tighter number would be
            // inventing a constant.
            Log.LogInfo(AiCollectiveTelemetry.Banner());

            // *** THE RADAR STAYS ON THE BOTTOM SURFACE. ***
            // ONE postfix, on TacScreen.Initialize. The vanilla cam overlay is a
            // GameObject INSIDE the tac canvas that `TacScreen.cs:242-247`
            // SetActives over the radar page - inherited from single-screen
            // helicopters, where it is correct. Both comparators have ONE
            // display surface; we have two, and after the top one carries
            // the same RenderTexture the overlay does, so the overlay is now a
            // strict duplicate that covers 100 % of the radar's rect.
            // ⚠ Scoped twice: by jsonKey here, and structurally, because
            // `Cockpit.cs:105-111` only ever builds a TacScreen for
            // CombatHUD.i.aircraft - so no remote or AI Goshawk has a canvas
            // for this to find. See MfdRadarPage.cs for the comparator diff.
            harmony.PatchAll(typeof(MfdRadarPagePatch));
            Log.LogInfo($"Harmony: mfd-radar POSTFIX on TacScreen.Initialize - " +
                        $"suppresses the vanilla target-cam overlay on OUR tac canvas only, " +
                        $"scoped to '{SalvoOrder.GoshawkJsonKey}' AND inherently " +
                        $"local-player-only. Grep '{MfdRadarPage.LogTag}' for the in-flight " +
                        $"consequence: it prints the radar page's activeInHierarchy, both " +
                        $"overlays' activeInHierarchy and the designated-target count on " +
                        $"every cam toggle, and LogError's if the spec is not met while a " +
                        $"target is designated.");

            // ================================================================
            // *** THE LEGEND FIX WAS NEVER REGISTERED AND
            //     THEREFORE SHIPPED DEAD. ***
            // `SystemStatusLegendPatch` was written, compiled, documented and
            // counted in `ExpectedPatchEntryCount` - but the one line that
            // actually binds it was never added, so on the deployed build
            // (md5 987ec15df4d430ccebac2117a241be64) the owner's log reads
            //     SELFTEST: *** 10 patch ENTRIES bound, EXPECTED 11 ***
            //     SELFTEST: 8/8 patches bound - OK
            // and `[systemstatus-legend]` appears ZERO times across 4,022
            // telemetry lines, while `[mfd-radar]` - the sibling postfix on the
            // SAME method - logged WIRED three times.
            // ⚠ THIS IS THE EXACT DEFECT `ExpectedPatchEntryCount` WAS ADDED
            // TO CATCH, ONE PASS AFTER IT WAS ADDED, AND IT CAUGHT IT. The
            // method count said 8/8 OK because both postfixes share
            // TacScreen.Initialize; only the ENTRY count could see it. The
            // lesson is not "add a gate" - the gate worked - it is that
            // `PatchAll(typeof(T))` takes ONE type and a new patch class is
            // invisible until it is named here.
            // ================================================================
            harmony.PatchAll(typeof(SystemStatusLegendPatch));
            Log.LogInfo($"Harmony: systemstatus-legend POSTFIX on "
                        + $"TacScreen.Initialize - rotates the six status tiles upright on "
                        + $"OUR bottom-edge canvas only, measured off the live transforms "
                        + $"with no literal 90 anywhere. Grep '{SystemStatusLegend.LogTag}' "
                        + $"for the consequence. ⚠ this registration was MISSING in "
                        + $", so the feature was absent on the deployed build while the "
                        + $"method-count self-test still read 8/8 OK.");

            // ================================================================
            // *** THE SIX-TILE LEGEND GROWS INTO ITS OWN FREED HEIGHT. ***
            // Cody's own review of the lower-left MFD: the ENGINE/FLIGHT
            // CONTROL/RADAR/GEAR/MODE+NAV/FUEL row already derotates
            // "needs extended vertically so that it doesn't cut it and it
            // fills the space better." ONE postfix, SIXTH patch entry on
            // TacScreen.Initialize (method count stays 9 - see
            // ExpectedPatchEntryCount for why only the entry count moves).
            // Grows the panel's GridLayoutGroup cell height/spacing and its
            // container's RectTransform down to the MEASURED live gap
            // between the panel's current bottom edge and the canvas floor -
            // never a literal, and a measured, logged NO-OP rather than a
            // guess if that gap is not positive. Reciprocal guard to
            // RadarGrowth's own TouchedSystemStatus: refuses and latches
            // TouchedRadar if this file is ever found resolving into the
            // radar's own iconLayer/radarCenter transforms.
            // ================================================================
            // *** THE SIX-TILE SystemStatus LEGEND MOVES ONTO ITS OWN
            //     DEDICATED CANVAS, REPLACING THIS FIX'S SystemStatusGrowthPatch. ***
            // ⚠⚠⚠ RETIRES SystemStatusGrowthPatch, which grew/
            // shrank the panel INSIDE the shared 1024x512 TacScreen canvas it
            // used to crop into (window D). (Blender) cut
            // `mfd_status_strip`'s own dedicated RenderTexture/canvas instead,
            // so there is no shared gap left to grow into or shared floor left
            // to overflow past - the entire "measure the live gap" premise this
            // file's predecessor existed for is gone. `SystemStatusDedicatedCanvas`
            // instead builds a fresh Camera+Canvas at runtime (there is nothing
            // to pre-author at build time - SystemStatusDisplay does not exist
            // until THIS method creates it), targets the dedicated RenderTexture
            // `GoshawkBuild.cs`'s `BuildMfdStatusDedicatedAssets` baked onto
            // `mfd_status_strip_live`'s own material, reparents the panel onto
            // it, and sizes the six rows to FILL the dedicated canvas exactly -
            // no growth factor, no shrink factor, because there is no neighbour
            // to measure against any more. ONE postfix, SAME entry count as the
            // patch it replaces (method count stays 9 - see
            // ExpectedPatchEntryCount; this is still the SIXTH patch entry on
            // that one shared method, not a seventh).
            // ================================================================
            harmony.PatchAll(typeof(SystemStatusDedicatedCanvasPatch));
            Log.LogInfo($"Harmony: systemstatus-dedicated-canvas POSTFIX on "
                        + $"TacScreen.Initialize - rehomes the six-tile legend onto its own "
                        + $"dedicated RenderTexture/canvas, filling it exactly, on "
                        + $"OUR tac canvas only, scoped to '{SalvoOrder.GoshawkJsonKey}'. Grep "
                        + $"'{SystemStatusDedicatedCanvas.LogTag}' for the in-flight consequence, "
                        + $"gated as '{SystemStatusDedicatedCanvasRules.GateName}'. "
                        + $"{SystemStatusDedicatedCanvas.KeepVanillaEnv}=1 leaves the panel on the "
                        + $"old shared canvas, deliberately, for a side-by-side comparison. "
                        + $"⚠ the camera this builds is now scoped EXCLUSIVELY to layer "
                        + $"{SystemStatusDedicatedCanvasRules.DedicatedLayer} (measured unused by "
                        + $"the shipped game) rather than inheriting the shared camera's full "
                        + $"cullingMask, which is what let the radar icon/compass/AOA-VSI content "
                        + $"on layer {SystemStatusDedicatedCanvasRules.SharedUiLayer} bleed into "
                        + $"this RT. {SystemStatusDedicatedCanvas.ProveBroadCullingEnv}=1 "
                        + $"reproduces that exact regression deliberately. Grep "
                        + $"'{SystemStatusRenderSanityProbe.RenderSanityTag}' for the pixel-level "
                        + $"sanity check.");

            // ================================================================
            // *** THE RADAR MUST **ADD** THE AIR PICTURE, NOT **SWAP**
            //     THE SCOPE OFF THE GROUND PICTURE. ***
            // `TacScreen.Initialize` is an if/ELSE on `aircraft.radar != null`
            // (TacScreen.cs:94-104): the radar branch leaves `opticalScanner`
            // NULL and leaves `TacScreen_OnOpticalScan` UNSUBSCRIBED. Only
            // `Aircraft` and `Missile` implement `IRadarReturn` , so the
            // radar is air-only by construction - and without this postfix
            // fitting it makes the tactical scope STOP DRAWING GROUND CONTACTS.
            // On a scout that is strictly worse than carrying no radar, and it
            // is why the radar was held out of the deployed `.nobp` at this fix.
            // ⚠ THE SENSOR IS SELECTED BY **EXCLUDING** Radar-derived
            // components, never by `GetComponentInChildren<TargetDetector>`:
            // `Radar: TargetDetector` and put BOTH on the ROOT, so the
            // naive call would let `AddComponent` ordering decide which sensor
            // the scope reads. That is the slot-index defect again.
            // ⚠ THIRD postfix on TacScreen.Initialize - invisible to
            // ExpectedPatchCount, which is why ExpectedPatchEntryCount is 12.
            // ================================================================
            harmony.PatchAll(typeof(TacScreenBothPicturesPatch));
            Log.LogInfo($"Harmony: tac-both POSTFIX on TacScreen.Initialize - sets the "
                        + $"private `opticalScanner` to the EOTS (selected by EXCLUDING "
                        + $"Radar-derived components, so component order cannot decide it) and "
                        + $"subscribes `TacScreen_OnOpticalScan`, so BOTH pictures reach the "
                        + $"scope with the radar fitted. Scoped to "
                        + $"'{SalvoOrder.GoshawkJsonKey}'. Grep "
                        + $"'{TacScreenBothPictures.LogTag}' for the consequence: it prints the "
                        + $"GROUND and AIR contact counts the scope actually received and "
                        + $"LogError's if every contact is airborne while a radar is fitted. "
                        + $"{TacScreenBothPictures.VanillaScopeEnv}=1 reproduces the "
                        + $"regression deliberately.");

            // ================================================================
            // *** THE DESCENT AND ROLL INSTRUMENT. READ-ONLY. ***
            // Two postfixes, on BOTH AutopilotHelo attack paths. It writes
            // NOTHING to any engine state: no bound, no clamp, no gain moved -
            // the owner instructed one clean baseline sortie first and the // floor is why. What it measures, and why each one decides something:
            //   * commanded vs achieved vertical speed, and `vector.y` - the
            //     aim-geometry term `AutopilotHelo.cs:56` INJECTS INTO THE
            //     ALTITUDE ERROR, which is the mechanism, and which the clamp at
            //:51 does not cover because it runs first;
            //   * `num2PreClamp` - if the AI is already commanding FULL
            //     collective then the altitude channel is not the lever;
            //   * `droopTerm` separately - if that is what floors the command,
            //     the rotor-droop relay is the mechanism, not a descent
            //     command;
            //   * the ROLL channel's saturation, which answers authority-versus-
            //     tuning in one sortie;
            //   * and the live private `i` of the roll PID, which proves the
            //     dead integrator IN FLIGHT. ⚠ It is dead ENGINE-WIDE
            //     (Autopilot.cs:91 passes iThreshold as a literal 0f and
            //     PID.cs:92 then assigns i=0f every tick, on all three axes),
            //     so it is a vanilla constraint and NOT something our aircraft
            //     does differently.
            // ⚠ SECOND patch on both methods (AiCollective has the first), so
            // invisible to ExpectedPatchCount - see ExpectedPatchEntryCount 14.
            // ================================================================
            harmony.PatchAll(typeof(DescentRollBoresightPatch));
            harmony.PatchAll(typeof(DescentRollAutoAimPatch));
            Log.LogInfo($"Harmony: descent-roll POSTFIXES on "
                        + $"AutopilotHelo.BoresightAim and AutopilotHelo.AutoAim - "
                        + $"INSTRUMENT ONLY, writes nothing. Grep "
                        + $"'{DescentRollInstrument.LogTag}' for the commanded-vs-achieved "
                        + $"vertical speed, the aim geometry, the altitude-channel gain state, "
                        + $"the droop and VRS terms separately, the roll command's saturation, "
                        + $"and the live roll-PID integrator. Scoped to "
                        + $"'{SalvoOrder.GoshawkJsonKey}'.");

            // ================================================================
            // *** THE SPEED CAP, THE DROOP FLOOR, AND THE
            //     PER-EVENT ROLL EMIT. ***
            //
            // ⚠⚠ NO NEW PATCH ENTRIES. Both bounds are applied from inside the
            // EXISTING `AiCollective` AutoAim/Boresight postfixes, which already
            // own this actuator and already prefix-capture the pre-call value.
            // `ExpectedPatchEntryCount` therefore stays 14 and the SELFTEST's
            // `14/14 patch ENTRIES bound` keeps its meaning. ⚠ That also means
            // the self-test CANNOT see whether is live - which is exactly
            // the blind spot that shipped the legend fix dead - so the
            // observability is carried by the `[ai-bounds]` banner and by the
            // OBSERVED engagement counters appended to every `[descent-roll]`
            // line. A sortie with `speedCapFrames=0` and no `[ai-bounds]` banner
            // means it did not run; a sortie with the banner and
            // `speedCapFrames=0` means no AI Goshawk exceeded the authored
            // maximum. Those two are different and the log distinguishes them.
            // ================================================================
            Log.LogInfo($"Harmony: this fix bounds registered INSIDE the existing "
                        + $"AiCollective postfixes - no new patch entries, so "
                        + $"ExpectedPatchEntryCount stays "
                        + $"{ExpectedPatchEntryCount}. ① SPEED CAP on the AI's NOSE-DOWN "
                        + $"pitch command above aircraftParameters.maxSpeed "
                        + $"({AiSpeedCapRules.MaxSpeedAuthoredMs:0} m/s = "
                        + $"{AiSpeedCapRules.MaxSpeedAuthoredMs * AiSpeedCapRules.KnotsPerMs:0} "
                        + $"kt authored, read off the LIVE asset at runtime), armed="
                        + $"{AiSpeedCapRules.SpeedCapArmed}. ② DROOP FLOOR at the derived "
                        + $"2/nominalRPM coefficient, armed="
                        + $"{AiSpeedCapRules.DroopBoundArmed}. ③ Grep "
                        + $"'{DescentRollInstrument.RollEventTag}' for ONE LINE PER "
                        + $"COMPLETED ROLL EVENT with its own peak rate, sign, bank, "
                        + $"altitude, speed, overspeed, sawDroop and a per-aircraft "
                        + $"LIFETIME event count - that is the line to COUNT. "
                        + $"'{DescentRollInstrument.LogTag}' stays a time sample and is "
                        + $"NOT countable. Disarm either bound with "
                        + $"{AiSpeedCapRules.SpeedCapArmEnv}=0 / "
                        + $"{AiSpeedCapRules.DroopBoundArmEnv}=0. Scoped to "
                        + $"'{SalvoOrder.GoshawkJsonKey}'.");


            // *** ②b. THE CANOPY-CRACK CONSEQUENCE OBSERVER. READ-ONLY. ***
            // ⚠ THE FEATURE ITSELF IS vango's AUTHORED `Canopy` (068aee7), not
            // this. This writes NOTHING: it subscribes to the same damage event
            // AFTER the engine's own handler and reports whether the float
            // actually moved, on exactly the enumerated renderers and on nothing
            // else. A BUILD-TIME gate cannot assert that - no damage happens at
            // build time - so S86a/b prove the WIRING and this proves the
            // CONSEQUENCE, in flight, on the aircraft he is actually flying.
            // ⚠ The expected value is RE-DERIVED by our own implementation of
            // the engine's ramp against the band READ OFF the authored
            // component: two numbers that have to agree, never one number
            // compared with the constant that wrote it.
            // *** (superseded) - CANOPY CRACKING ***
            // ONE postfix, on Aircraft.OnStartClient, which is the method whose
            // last substantive statement is `base.InitializeUnit`
            // (Aircraft.cs:1240) - the single site that invokes `onInitialize`
            // (Unit.cs:745), the delegate `Canopy_OnInitialize` lives on. So
            // every part, renderer and material already exists when this runs.
            // ⚠ THE RIGHT HOME IS A SERIALIZED `Canopy` ON THE PREFAB. It is
            // not there because vango holds GoshawkBuild.cs in the working tree
            // this pass; the six-field authoring spec is in the commit message.
            // ⚠ Eligibility is keyed off the MEASURED slot-0 shader property
            // `_Cracked_Amount`, never off a name or a slot index, which makes
            // the `cockpit` mis-wire (slot 0 = GOSHAWK_body) structurally
            // unreachable instead of merely avoided. See CanopyGlass.cs for the
            // comparator diff and for the settled `.material` argument.
            harmony.PatchAll(typeof(CanopyGlassPatch));
            Log.LogInfo($"Harmony: canopy-crack POSTFIX on " +
                        $"Aircraft.OnStartClient, scoped to " +
                        $"'{SalvoOrder.GoshawkJsonKey}' AND to the LOCAL aircraft only " +
                        $"(mirroring Canopy.cs:82, so a remote Goshawk's renderers are " +
                        $"left to their owner). Band " +
                        $"{CanopyGlassRules.DamageThreshold:0} -> " +
                        $"{CanopyGlassRules.DamageLimit:0} hitPoints, the SAH-46 Chicane's " +
                        $"own figures. Grep '{CanopyGlass.LogTag}': the first damage event " +
                        $"prints the slot-0 instance ID before and after the write and " +
                        $"re-reads the SHARED asset, which settles `.material` vs " +
                        $"`.sharedMaterial` in flight rather than by argument.");

            if (!MfdRadarPage.AllFieldsResolved)
                Log.LogError("mfd-radar: *** one of TacScreen's serialized fields did " +
                             "not resolve (" +
                             string.Join(", ", MfdRadarPage.RequiredTacScreenFields) +
                             "). The target cam overlay WILL cover the radar page. Do not " +
                             "report 'radar permanently on the bottom' as working. ***");

            // ================================================================
            // *** ( §3, the gap sauron's audit found). THE RADAR
            //     GROWS INTO THE FREED HEIGHT ON THE LOWER-LEFT SCREEN. ***
            // This fix shipped the console status face and its own face-extent-
            // unchanged gate and stopped there. This fix's own text
            // (:28-33) is explicit that the radar's RENDERED HEIGHT growing is
            // a SEPARATE, second assertion and the actual deliverable - this fix's
            // commit labelled it out of scope, which it was not.
            // A PREFIX + POSTFIX pair on TacScreen.Initialize, the FOURTH
            // patch on that method: the prefix grows `iconLayer`'s
            // RectTransform down to the measured canvas floor BEFORE
            // Initialize's own `metersPerPixel = iconLayer.rect.height /
            // displaySize` runs, so the engine derives its own scale off the
            // grown rect rather than this file copying that arithmetic. The
            // postfix observes the engine's own post-run field and gates
            // `radar_rendered_height_grown` against it. See RadarGrowth.cs for
            // why this is a resize and never a SetActive/move of
            // SystemStatusDisplay, which the console face still needs.
            // ================================================================
            harmony.PatchAll(typeof(RadarGrowthPatch));
            Log.LogInfo($"Harmony: radar-growth PREFIX+POSTFIX on "
                        + $"TacScreen.Initialize - grows the radar page's rendered height down "
                        + $"to the measured canvas floor on OUR tac canvas only, scoped to "
                        + $"'{SalvoOrder.GoshawkJsonKey}'. Grep '{RadarGrowth.LogTag}' for the "
                        + $"in-flight consequence: before/after heightPx and the engine's own "
                        + $"metersPerPixel, gated as "
                        + $"'{RadarGrowthRules.GateName}'. {RadarGrowth.KeepVanillaEnv}=1 "
                        + $"reproduces the §3 gap deliberately.");
            if (!RadarGrowth.AllFieldsResolved)
                Log.LogError("radar-growth: *** one of TacScreen's serialized fields did not "
                             + "resolve (" + string.Join(", ", RadarGrowth.RequiredTacScreenFields)
                             + "). The radar page stays at its vanilla height. Do not report "
                             + "the radar as grown. ***");

            // ================================================================
            // *** this fix's MfdFaceCensusPatch WAS WRITTEN, COMPILED, AND
            //     NEVER REGISTERED. THE EXACT SHAPE, TWO PATCHES LATER. ***
            // `MfdFaceCensus.cs` was written, counted in
            // `ExpectedPatchEntryCount` (18 -> 19) and had its live-dump output
            // fully documented - but the one line below
            // that actually binds the class to Harmony was never added. The
            // deployed artifact (md5 ebde3e4c2ad29666b187c8ecded15551)
            // therefore never ran the dump: zero '[mfd-face-census]' lines in
            // the owner's log and no announce line at startup, next to 14
            // siblings that do announce themselves.
            // ⚠ THE SELF-TEST BELOW ALREADY CAUGHT THIS, LOUDLY, ON EVERY
            // LAUNCH SINCE DEPLOY - it is a LIVE count off
            // `Harmony.GetAllPatchedMethods`, not two hand-typed literals
            // compared to each other. Cody's own LogOutput.log carried:
            //     SELFTEST: patched TacScreen.Initialize (6 of our patch entries)
            //     SELFTEST: 9/9 patches bound - OK
            //     SELFTEST: *** 18 patch ENTRIES bound, EXPECTED 19. ***
            // The self-test mechanism is not the gap. The log-checking step
            // printed that ERROR line in its own output and still exited 0 -
            // that gate's own hardening is the actual close.
            // ================================================================
            harmony.PatchAll(typeof(MfdFaceCensusPatch));
            Log.LogInfo($"Harmony: mfd-face-census POSTFIX on TacScreen.Initialize - "
                        + $"read-only live RectTransform hierarchy dump (no write, no layout "
                        + $"consequence), scoped to '{SalvoOrder.GoshawkJsonKey}'. Grep "
                        + $"'{MfdFaceCensus.LogTag}' for the consequence. "
                        + $"{MfdFaceCensus.SkipEnv}=1 skips the dump.");

            // ================================================================
            // *** THE ENGINE GAUGE NEEDLE SCALES, WHICH ARE THE
            //     CHICANE'S. ***
            // This fix docket item 1: "power under-reads 2.88x, tail duct thrust
            // under-reads 6.8x" - MEASURED to be the Chicane's own
            // tacScreen_AttackHelo1_PLACEHOLDER.prefab (GoshawkBuild.cs's
            // TacScreenUiAsset), loaded wholesale and never re-authored.
            // Its three EngineTelemetry components bind BY NAME to our
            // identically-named engine_L/engine_R/tailrotor GameObjects, but
            // keep the Chicane's gauge-face maxValue: 1500 kW (x2) and
            // 40000 N. 1500/520=2.885x, 40000/5861=6.825x - both match the
            // reported ratios to measurement precision. See
            // EngineGaugeScaleRules.cs for the full derivation.
            // ONE postfix, on EngineTelemetry.Start - a method nobody here
            // had patched before, so ExpectedPatchCount moves too (8 -> 9).
            // ================================================================
            harmony.PatchAll(typeof(EngineGaugeScalePatch));
            Log.LogInfo($"Harmony: engine-gauge-scale POSTFIX on "
                        + $"EngineTelemetry.Start - corrects the Chicane-scaled gauge "
                        + $"needle(s) to OUR measured engine specs, scoped to "
                        + $"'{SalvoOrder.GoshawkJsonKey}'. Grep '{EngineGaugeScale.LogTag}' "
                        + $"for the per-instance before/after maxValue and the derivation "
                        + $"it was computed from.");
            if (!EngineGaugeScale.AllFieldsResolved)
                Log.LogError("engine-gauge-scale: *** one of EngineTelemetry's serialized "
                             + "fields did not resolve ("
                             + string.Join(", ", EngineGaugeScale.RequiredEngineTelemetryFields)
                             + "). The engine/thrust gauge needle(s) WILL still read "
                             + "Chicane-scaled. Do not report the gauge fix as working. ***");

            // *** ON BY DEFAULT, AND THE DEFAULT IS THE POINT. ***
            //   "i think the pipper should be on by default and track
            //    specifically to a locked targed if you have one like the gun
            //    does"
            // Bound OUTSIDE the GOSHAWK_TELEMETRY guard, because this is a
            // shipping feature and not a dev instrument. The switch exists
            // because "on by default" presupposes it can be turned off; the
            // DEFAULT is the ON he asked for.
            RocketPipperView.Enabled = Config.Bind(
                "Pipper", "Enabled", true,
                "Rocket aiming marks for the Lynchpin and the Kingpin on the LAH-38 "
                + "only. DEFAULT ON. Primary mode is a lead mark against a LOCKED "
                + "target; with no lock it falls back to a ground impact estimate "
                + "that refuses to draw when the solution is ill-conditioned.").Value;
            RocketPipperView.GroundCcipFallback = Config.Bind(
                "Pipper", "GroundCcipFallback", true,
                "With no locked target, draw the ground impact estimate. Set false "
                + "to show marks ONLY against a locked target. The near-level "
                + "refusal applies either way - it is not a toggle.").Value;

            Log.LogInfo($"Harmony: rocket aiming marks - postfixes on " +
                        $"CombatHUD.ShowWeaponStation and CombatHUD.LateUpdate, scoped to " +
                        $"'{RocketImpact.GoshawkJsonKey}' and to " +
                        $"{string.Join("/", RocketImpact.RocketInfoNames)} only");
            Log.LogInfo($"Pipper: ENABLED={RocketPipperView.Enabled} " +
                        $"(default ON), ground-CCIP fallback=" +
                        $"{RocketPipperView.GroundCcipFallback}");
            Log.LogInfo($"                PRIMARY MODE is lock-on: a lead mark solved " +
                        $"against the locked target's known position and velocity, which " +
                        $"is well posed at ANY attitude because the range is known");
            Log.LogInfo($"                FALLBACK is the ground estimate, still WITHHELD " +
                        $"when ill-conditioned (>{RocketImpact.MaxMetresPerDegree:0} m of " +
                        $"impact movement per degree of pitch) - a confidently wrong " +
                        $"pipper is worse than none");
            Log.LogInfo($"                ⚠ 1 shipped this feature UNRENDERABLE: both " +
                        $"cloned HUD widgets were born from donors whose GameObjects are " +
                        $"inactive (HUDMessage ships inactive; velocityVector is " +
                        $"SetActive(speed>10)), and only the Image/TMP 'enabled' flag was " +
                        $"being set. Every failure path now logs '[pipper] NOT DRAWING'");
            // ===============================================================
            // *** THE DEPLOYMENT SELF-TEST. ***
            //
            // "It is deployed and running" has been INFERRED on this project
            // every time, and was wrong for six milestones: only the.nobp was
            // being copied, so every Harmony patch sat inert on disk while the
            // owner was told the feature was live. A second near-miss had two
            // assemblies claiming this same BepInPlugin GUID, which makes
            // BepInEx drop one and looks identical to the patches not existing.
            //
            // Nothing in the build tree can see the game folder, so "404 gates
            // green" and "the feature is in the game" are unrelated claims. This
            // block makes the second one CHECKABLE by a dedicated log-checking step: it
            // reports the assembly identity, its md5, which build config it is,
            // how many patches Harmony actually applied, and the engine method
            // each one resolved to. A patch that did not bind becomes a LOUD
            // error line rather than silence.
            // ===============================================================
            try
            {
                string loc = typeof(GoshawkPlugin).Assembly.Location;
                string md5 = "unavailable";
                long size = -1;
                if (!string.IsNullOrEmpty(loc) && System.IO.File.Exists(loc))
                {
                    size = new System.IO.FileInfo(loc).Length;
                    using (var fs = System.IO.File.OpenRead(loc))
                    using (var h = System.Security.Cryptography.MD5.Create())
                        md5 = System.BitConverter.ToString(h.ComputeHash(fs))
                                    .Replace("-", "").ToLowerInvariant();
                }
#if GOSHAWK_TELEMETRY
                const string buildConfig = "DEVTELEMETRY (overlay compiled IN)";
#else
                const string buildConfig = "RELEASE (overlay compiled OUT)";
#endif
                Log.LogInfo($"SELFTEST: guid={PluginGuid} version={PluginVersion} "
                            + $"config={buildConfig}");
                Log.LogInfo($"SELFTEST: assembly={loc}");
                Log.LogInfo($"SELFTEST: size={size} bytes md5={md5} (compare against "
                            + $"BepInEx/plugins/{PluginGuid}/DEPLOYED.txt, written by "
                            + "the deploy step)");

                // Harmony's own record of what it actually patched. This is the
                // line that distinguishes "the DLL loaded" from "the patches are
                // bound to real engine methods".
                int ours = 0;
                int entries = 0;
                foreach (var m in Harmony.GetAllPatchedMethods())
                {
                    var info = Harmony.GetPatchInfo(m);
                    if (info == null) continue;
                    bool mine = false;
                    int mineHere = 0;
                    foreach (var pre in info.Prefixes)
                        if (pre.owner == PluginGuid) { mine = true; mineHere++; }
                    foreach (var post in info.Postfixes)
                        if (post.owner == PluginGuid) { mine = true; mineHere++; }
                    // ⚠⚠ TRANSPILERS WERE NOT COUNTED, AND THAT WOULD HAVE
                    // MADE THIS SELF-TEST GREEN FOR THE WRONG REASON. The
                    // ai-mainpart fix is a TRANSPILER, so without this loop
                    // `ours` would have stayed 3, matched an
                    // ExpectedPatchCount of 3, and reported OK on a build in
                    // which the AI takeoff patch had not bound at all - the
                    // exact "gate green on an absent feature" shape this block
                    // exists to prevent. Finalizers counted too, so the next
                    // patch kind is covered without another edit.
                    foreach (var tr in info.Transpilers)
                        if (tr.owner == PluginGuid) { mine = true; mineHere++; }
                    foreach (var fin in info.Finalizers)
                        if (fin.owner == PluginGuid) { mine = true; mineHere++; }
                    if (!mine) continue;
                    ours++;
                    entries += mineHere;
                    Log.LogInfo("SELFTEST: patched "
                                + (m.DeclaringType != null ? m.DeclaringType.Name : "?")
                                + "." + m.Name + " (" + mineHere + " of our patch entr"
                                + (mineHere == 1 ? "y" : "ies") + ")");
                }
                // ⚠ AND THE PATCH BEING BOUND IS NOT THE SAME CLAIM AS THE
                // TRANSPILER HAVING FOUND ITS CALL SITE. A transpiler that
                // matches nothing returns the method unchanged and Harmony
                // reports success.
                //
                // ⚠⚠ C2: `Refused` IS READ FIRST, BECAUSE "the rewrite was
                // declined" and "the rewrite went wrong" are different events
                // and the owner must not have to infer which from a count. The
                // transpiler now returns the engine's IL UNMODIFIED whenever it
                // does not see exactly one call site - see
                // AiHeloMainPart.RewriteOrRefuse. A LogError is not a guard;
                // this line reports a guard that already acted.
                if (AiHeloMainPartPatch.Refused)
                    Log.LogError("SELFTEST: *** the ai-mainpart transpiler DECLINED "
                                 + "and returned AIHeloTakeoffState.EnterState's IL "
                                 + "UNMODIFIED - it did not see exactly one "
                                 + "`gameObject.GetComponent<UnitPart>` call site. "
                                 + "AI-crewed Goshawks will PARK ON THE PAD with the engine "
                                 + "audible and the rotors static, and a parked AI denies the "
                                 + "pad to every other aircraft. DO NOT report AI takeoff as "
                                 + "working. This is the SAFE direction on purpose: the "
                                 + "alternative is subscribing a damage handler to an "
                                 + "arbitrary part of an arbitrary vanilla unit. ***");
                else if (AiHeloMainPartPatch.Replacements != 1)
                    Log.LogError($"SELFTEST: *** the ai-mainpart transpiler rewrote "
                                 + $"{AiHeloMainPartPatch.Replacements} call site(s), EXPECTED "
                                 + "1 - and it did NOT refuse, so the refusal guard itself is "
                                 + "broken. AI-crewed Goshawks will PARK ON THE PAD with the "
                                 + "engine audible and the rotors static. DO NOT report AI "
                                 + "takeoff as working. ***");
                else
                    Log.LogInfo("SELFTEST: ai-mainpart transpiler rewrote 1/1 call site "
                                + "(and would have DECLINED, returning the engine's IL "
                                + "unmodified, on any other count)");
                if (ours == ExpectedPatchCount)
                    Log.LogInfo($"SELFTEST: {ours}/{ExpectedPatchCount} patches bound - OK");
                else
                    Log.LogError($"SELFTEST: *** {ours} patches bound, EXPECTED "
                                 + $"{ExpectedPatchCount}. A feature is silently absent - "
                                 + "do not report it as live. ***");
                // ⚠⚠ AND THE ENTRY COUNT, WHICH IS THE ONE THAT CAN SEE A
                // SECOND PATCH ON AN ALREADY-PATCHED METHOD. The method count
                // above cannot: puts a second POSTFIX on
                // TacScreen.Initialize, so without this line a build whose
                // legend fix failed to bind still reports 8/8 OK.
                if (entries == ExpectedPatchEntryCount)
                    Log.LogInfo($"SELFTEST: {entries}/{ExpectedPatchEntryCount} patch "
                                + "ENTRIES bound - OK (this is the count that can see a "
                                + "second patch on a shared method; the method count cannot)");
                else
                    Log.LogError($"SELFTEST: *** {entries} patch ENTRIES bound, EXPECTED "
                                 + $"{ExpectedPatchEntryCount}. The method count above may "
                                 + "still read OK - two of our patches share "
                                 + "TacScreen.Initialize - so a feature IS silently absent "
                                 + "even if the line above says otherwise. ***");
            }
            catch (System.Exception e)
            {
                Log.LogWarning("SELFTEST: the self-test itself failed: " + e);
            }
            Log.LogInfo("=====================================================");

#if GOSHAWK_TELEMETRY
            // *** TELEMETRY OVERLAY - DEV BUILDS ONLY. ***
            //
            // Everything in this block, the ConfigEntry declarations included, is
            // inside #if GOSHAWK_TELEMETRY. The owner's ruling is "we will not be
            // shipping those readouts in a public build", and the spec's wording is
            // "compile it out, do not merely hide it" - so a release assembly must
            // contain no overlay TYPE, no HOTKEY REGISTRATION and no OnGUI entry
            // point. A release-gate check reads the built artifact's metadata and
            // FAILS if it finds any of them; a companion test proves
            // that gate can go red by building this project WITH the symbol defined.
            //
            // NOT SCOPED to the Goshawk, and that is the whole point: the overlay
            // mutates nothing, so the base-game constraint does not reach it, and
            // flying a REAL Chicane through the same turn is the comparison every
            // handling conclusion in this project has so far had to simulate.
            // See TelemetryOverlay.cs for the inertness argument.
            TelemetryOverlay.CfgEnabled = Config.Bind(
                "Telemetry", "Enabled", false,
                "On-screen commanded-rate vs achieved-rate overlay. DEFAULT OFF. " +
                "Persists between sessions. Runs on whatever the local player is flying.");
            TelemetryOverlay.CfgToggleKey = Config.Bind(
                "Telemetry", "ToggleKey", new KeyboardShortcut(KeyCode.F8),
                "Toggle the overlay in-game.");
            TelemetryOverlay.CfgResetKey = Config.Bind(
                "Telemetry", "ResetPeakKey", new KeyboardShortcut(KeyCode.F9),
                "Clear the peak-hold readings.");
            TelemetryOverlay.CfgCorner = Config.Bind(
                "Telemetry", "Corner", 0,
                "0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right.");
            TelemetryOverlay.CfgScale = Config.Bind(
                "Telemetry", "Scale", 1f,
                "Extra size multiplier on top of the 720p-baseline auto-scaling.");
            TelemetryOverlay.CfgRefreshHz = Config.Bind(
                "Telemetry", "RefreshHz", 10f,
                "Display rebuild rate. Peak-hold always samples at the physics tick " +
                "regardless of this, so a fast roll's peak cannot be missed.");

            gameObject.AddComponent<TelemetryOverlay>();
            Log.LogInfo("Telemetry: *** DEV BUILD *** overlay compiled IN - toggle " +
                        TelemetryOverlay.CfgToggleKey.Value + ", default " +
                        (TelemetryOverlay.CfgEnabled.Value ? "ON" : "OFF") +
                        ", UNSCOPED (reads any local aircraft, mutates nothing)");
            Log.LogWarning("Telemetry: this assembly MUST NOT be published - " +
                           "build without -p:GoshawkTelemetry=true for release");

            // ================================================================
            // *** THE ROLL-COUPLE TELEMETRY LOGGER, PASS 1
            //     - A LOGGER, NOT A FIX. ***
            // No Harmony patch (see RollCoupleFleetTelemetry.cs for why), so
            // this does not move ExpectedPatchCount or ExpectedPatchEntryCount.
            // Per-helicopter mass asymmetry, spawn point + route, departed /
            // recovered / hit-ground, and airspeed + bank at departure onset -
            // OURS AND EVERY VANILLA AI HELICOPTER IN THE MISSION, for the
            // owner's 3-group flight experiment (docket section 4). Writes to
            // no engine object; its own CSV only.
            // ================================================================
            gameObject.AddComponent<RollCoupleFleetTelemetry>();
            Log.LogInfo("Telemetry: roll-couple FLEET LOGGER added (pass 1 of the " +
                        "roll-couple telemetry logger - alters no flight code). Polls every helicopter in the " +
                        "scene, ours and vanilla AI, for mass-per-side asymmetry, spawn/route, " +
                        "departed/recovered/hit-ground and bank+speed at departure onset. CSV " +
                        "under this plugin's folder, goshawk-telemetry/d97-roll-couple-fleet.csv. " +
                        "Grep '[roll-couple-fleet]' for the live events.");
            Log.LogInfo("=====================================================");
#endif
        }
    }
}

