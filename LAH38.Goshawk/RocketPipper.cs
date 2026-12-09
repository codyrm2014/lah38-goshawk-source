// RocketPipper.cs - the Harmony bridge for the rocket aiming mark.
//
// All the arithmetic and the whole scoping decision live in RocketImpact.cs,
// which has no Unity types and is exercised by a standalone unit test. This
// file is only the bridge: find the aircraft, the station and the locked
// target, ASK RocketImpact whether this is ours, and if it is, draw the answer
// it returns.
//
//
// ============================================================================
// *** - WHY NOTHING DREW ON THE OWNER'S SORTIE. PROVED, NOT REASONED. ***
// ============================================================================
// The report flagged this file as REASONED, NOT PROVED: it compiled, every
// failure mode was a no-op, and no assertion in the repository had ever observed
// a pipper on screen. The owner then flew it. His log shows
//
//     [pipper] unguided impact mark armed for AGR-18 (LAH38_Goshawk, station 0)
//
// and no warning after it, so the patch, the scoping and the whole decision path
// worked. Nothing appeared on screen. He was at 237 km/h in shallow flight -
// the conditioning-refusal regime - so the obvious reading is "it correctly
// withheld the mark and he missed the NO SOL text".
//
// *** THAT READING IS WRONG, AND THE REAL CAUSE IS WORSE: NOTHING COULD HAVE
// DRAWN IN ANY REGIME, INCLUDING THE NO SOL TEXT. ***  Read out of the shipped
// scene (Assets/Scenes/GameWorld/GameWorld.unity, where FlightHud is declared;
// HUDCenter is fileID 2514, velocityVector is 4196):
//
//   1. HUDCenter has exactly ONE TextMeshProUGUI descendant - `HUDMessage` -
//      and it ships `m_IsActive: 0`. So
//         centre.GetComponentInChildren<TextMeshProUGUI>(true)
//      with includeInactive:true found it, `Instantiate` COPIED ITS INACTIVE
//      STATE, and the old code then set `_readout.enabled = true`. Enabling a
//      component on an INACTIVE GameObject renders nothing. *** The NO SOL
//      refusal was unrenderable by construction. ***
//
//   2. `FlightHud.Update` ends with
//         velocityVector.gameObject.SetActive(magnitude > 10f);
//      so the donor Image is INACTIVE below 10 m/s. The station is selected at
//      spawn, at zero airspeed, which is when EnsureWidgets ran - so the pipper
//      clone was born inactive too, and `_pipper.enabled = true` could not
//      bring it back.
//
// Both widgets were therefore components enabled on dead GameObjects. The old
// code never called `gameObject.SetActive` on anything it created. This is the
// project's "complete, correct, ENTIRELY UNWIRED" shape for the third time, and
// the shape is always the same: what fails is the glue nobody executed, not the
// arithmetic everybody reviewed.
//
// THE THREE FIXES, AND WHY EACH IS THE FIX AND NOT A WORKAROUND
// -------------------------------------------------------------
//   A. Every created GameObject gets an explicit SetActive(true) at birth, and
//      visibility is driven by `gameObject.SetActive` rather than by the
//      component's `enabled` flag. A clone's inherited active state is now
//      never load-bearing.
//   B. *** FAILURE IS LOUD. *** Every early return that used to be a silent
//      no-op now logs, once per distinct cause, through Warn(). The old code
//      could fail in five places without writing a line; there is no such place
//      left. A heartbeat also prints the full widget/camera/verdict state on
//      every verdict transition and otherwise every HeartbeatSeconds, so the
//      NEXT sortie's log answers "did it draw" directly instead of by inference.
//   C. The camera is `SceneSingleton<CameraStateManager>.i.mainCamera`, which is
//      what every shipped HUD state uses (HUDBombingState.cs:63,
//      HUDBoresightState.cs:58), with Camera.main only as a logged fallback.
//      `Camera.main` is a tag search over the four cameras in this scene and is
//      not necessarily the one the HUD is positioned against.
//
//
// ============================================================================
// *** AND THE OWNER CHANGED THE QUESTION: LOCK-ON IS NOW THE PRIMARY MODE. ***
// ============================================================================
//   "i think the pipper should be on by default and track specifically to a
//    locked targed if you have one like the gun does"
//
// This does NOT overrule the conditioning refusal - it asks a different
// and much better conditioned question. "Where will these land" is near
// singular in attitude at low level (124-406 m of impact movement per degree).
// "Where do I point to hit THAT" is well posed at any attitude because the
// range is KNOWN: the unknown becomes an angle, and its sensitivity is the
// RECIPROCAL of the one that blew up. See the block in RocketImpact.cs.
//
// So there are two modes and a strict priority:
//
//   LOCK  a target is selected and the engine vouches for its position ->
//         RocketImpact.SolveLockedAim. Draws a LEAD MARK at the attitude that
//         hits it, plus a LAUNCHER-AXIS mark, so the shot is "fly one onto the
//         other" exactly as the gun's boresight-onto-lead presentation is.
//   CCIP  no lock -> RocketImpact.Solve, the ground impact estimate, WITH the
//         NO SOL refusal unchanged. L9 in the fixture asserts the refusal did
//         not weaken.
//
// ON BY DEFAULT: GoshawkPlugin binds Pipper/Enabled with a default of TRUE.
// There is a config switch because "on by default" presupposes it can be off,
// and the default is the ON he asked for.
//
//
// ============================================================================
// WHY THIS IS ADDITIVE AND DOES NOT REPLACE THE HUD STATE
// ============================================================================
// The obvious implementation is to make CombatHUD.ShowWeaponStation instantiate
// BombingUI instead of LaserGuidedUI for our rocket stations. It was rejected
// for TWO independent reasons, and the first one is the owner's own words:
//
//   1. *** HE STILL WANTS THE LASER OPTION. *** "they are usually laser
//      guided" - the ask is for an unguided ESTIMATE, not for the designator to
//      go away. HUDLaserGuidedState is what draws the MAX-range readout, the
//      alignment arc and the lased/no-shoot cue (HUDLaserGuidedState.cs:95-120).
//      Swapping it out would take all three away on the shot he flies most.
//
//   2. BombingUI's solution is WRONG for a rocket by 2x-13x and always short.
//      See the header of RocketImpact.cs and T2 in the fixture.
//
// So nothing is swapped. The engine's own nested ternary runs untouched for
// every station on every aircraft, LaserGuidedUI is still what our rocket
// stations get, and this file ADDS marks next to it.
//
// *** THE INERTNESS ARGUMENT, STATED PLAINLY. ***
// For any aircraft that is not the Goshawk, and for every station on the
// Goshawk that is not a Lynchpin or a Kingpin, the entire contribution of this
// file is: read definition.jsonKey and the station's WeaponInfo flags, hand them
// to RocketImpact.ShouldApply, get `false` plus an invalid spec back, destroy
// any mark we previously created, and return. No engine field is written, no
// engine object is destroyed, no engine method is skipped. Both patches are
// POSTFIXES with no return value, so they cannot suppress or alter the methods
// they attach to even by throwing - and they do not throw, because each body is
// wrapped and logged.
//
// The two hooks:
//
//   CombatHUD.ShowWeaponStation(WeaponStation)  Postfix. PUBLIC, and it is the
//       single place the engine decides what a station's HUD looks like.
//   CombatHUD.LateUpdate()                      Postfix. The engine's own
//       per-frame driver for weaponState.UpdateWeaponDisplay (CombatHUD.cs:714),
//       so our marks update on exactly the same cadence as the HUD they sit in,
//       after the camera has been placed for the frame.
//
// Neither method is patched by Blueprinter 2.1.1, so no other mod's method is
// being stacked on.

using System;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Vec3 = LAH38.Goshawk.RocketImpact.Vec3;

namespace LAH38.Goshawk
{
    /// <summary>
    /// Owns the aiming marks' GameObjects and their per-frame update. Static
    /// because CombatHUD is a SceneSingleton and there is exactly one HUD.
    /// </summary>
    internal static class RocketPipperView
    {
        internal static int Applied;
        internal static int SkippedForeign;
        internal static int SkippedNotRocket;
        internal static int Withheld;
        internal static int DrawnLock;
        internal static int DrawnCcip;

        /// <summary>Set by GoshawkPlugin from the Pipper/Enabled config entry.
        /// DEFAULT TRUE - "the pipper should be on by default".</summary>
        internal static bool Enabled = true;
        /// <summary>Pipper/GroundCcipFallback. When false, no-lock draws nothing
        /// at all rather than the ground estimate.</summary>
        internal static bool GroundCcipFallback = true;

        private static GameObject _root;
        private static GameObject _pipObj, _refObj, _txtObj;
        private static Image _pipper;        // the LEAD mark: where to point
        private static Image _axisMark;      // the LAUNCHER AXIS: what to point
        private static TextMeshProUGUI _readout;

        private static RocketImpact.RocketSpec _spec;
        private static bool _active;
        private static WeaponStation _station;

        // The CCIP cadence the engine itself uses for the bomb solution
        // (HUDBombingState.cs:195). Matching it keeps the cost in the same
        // envelope as a feature the game already ships, and L8 proves one
        // locked-aim solve fits inside it.
        private const float RecalcSeconds = 0.1f;
        private static float _lastSolve;
        private static RocketImpact.Solution _sol;
        private static RocketImpact.AimSolution _aim;
        private static bool _lockMode;

        /// <summary>
        /// The engine's own track-quality threshold, copied from
        /// HUDBoresightState.DisplayLead (HUDBoresightState.cs:107) so our mark
        /// and the gun's lead pip refuse on exactly the same evidence.
        /// </summary>
        private const float TrackAccuracyMetres = 10f;

        // ---------------------------------------------------------------- log
        // *** FAILURE IS LOUD, AND BOUNDED. *** Every silent early return in the
        // version is now a Warn() with its own cause string, logged ONCE per
        // activation so a 60 Hz LateUpdate cannot flood the file. A cause that
        // has fired is remembered, so the log says what happened exactly once
        // rather than either never or 3,600 times.
        private const int MaxCauses = 24;
        private static readonly string[] _loggedCauses = new string[MaxCauses];
        private static int _causeCount;
        private const float HeartbeatSeconds = 10f;
        private static float _lastHeartbeat;
        private static string _lastVerdictTag = "";

        private static void Warn(string cause, string detail)
        {
            for (int i = 0; i < _causeCount; i++)
                if (_loggedCauses[i] == cause) return;
            if (_causeCount < MaxCauses) _loggedCauses[_causeCount++] = cause;
            GoshawkPlugin.Log?.LogWarning($"[pipper] NOT DRAWING ({cause}): {detail}");
        }

        private static void Info(string msg)
        {
            GoshawkPlugin.Log?.LogInfo("[pipper] " + msg);
        }

        private static void ResetCauses() { _causeCount = 0; _lastVerdictTag = ""; }

        /// <summary>
        /// *** THE READ SIDE OF THE DIAGNOSTIC COUNTERS. *** incremented
        /// all of these and never read one, so a sortie that drew nothing looked
        /// identical in the log to a sortie that correctly withheld everything.
        /// Logged on every arm and in every heartbeat.
        /// </summary>
        internal static string CountersLine()
        {
            return $"counters applied={Applied} foreign={SkippedForeign} "
                 + $"notRocket={SkippedNotRocket} withheld={Withheld} "
                 + $"drawnLock={DrawnLock} drawnCcip={DrawnCcip}";
        }

        /// <summary>Stop drawing, and forget the station. Safe to call at any time.</summary>
        internal static void Deactivate()
        {
            _active = false;
            _station = null;
            if (_root != null) _root.SetActive(false);
        }

        /// <summary>
        /// Called from the ShowWeaponStation postfix once ShouldApply has said
        /// yes. Never called for a foreign aircraft or a foreign weapon.
        /// </summary>
        internal static void Activate(WeaponStation station, RocketImpact.RocketSpec spec)
        {
            _station = station;
            _spec = spec;
            _active = true;
            _lastSolve = -999f;
            _lastHeartbeat = -999f;
            ResetCauses();
            EnsureWidgets();
            if (_root != null) _root.SetActive(true);
        }

        /// <summary>
        /// Build the marks by CLONING existing HUD graphics, so they inherit the
        /// active theme, sprite, material and canvas scaling instead of us
        /// fabricating a texture that would not match the player's HUD.
        ///
        /// ⚠⚠ EVERY CLONE IS EXPLICITLY SetActive. *** THIS IS THE
        /// DEFECT. *** `Instantiate` copies the donor's activeSelf, and BOTH
        /// donors available under HUDCenter are inactive at the moment this runs:
        /// `HUDMessage` ships m_IsActive 0 in GameWorld.unity, and
        /// `velocityVector` is SetActive(speed > 10) every frame by
        /// FlightHud.Update, which is false at the spawn where the station is
        /// first selected. The old code only ever set the Image/TMP component's
        /// `enabled` flag, which does nothing on a dead GameObject - so the mark
        /// and its NO SOL text were unrenderable in every regime.
        /// </summary>
        private static void EnsureWidgets()
        {
            // ⚠ THE EARLY RETURN IS ON COMPLETENESS, NOT ON `_root != null`.
            // The version returned as soon as `_root` existed, so a build
            // that produced a root but FAILED to clone the Image (which is what
            // happens if FlightHud.velocityVector is momentarily null) could
            // never self-heal for the rest of the session. Rebuild whenever any
            // widget we need is missing; the per-cause Warn() dedupe stops the
            // retry from flooding the log.
            if (_root != null && _pipper != null) return;
            if (_root != null && _pipper == null)
            {
                UnityEngine.Object.Destroy(_root);
                _root = null; _pipObj = _refObj = _txtObj = null;
                _pipper = _axisMark = null; _readout = null;
            }

            var hud = SceneSingleton<FlightHud>.i;
            if (hud == null)
            {
                Warn("no FlightHud",
                     "SceneSingleton<FlightHud>.i is null - the HUD canvas does not "
                   + "exist yet or was destroyed. Nothing can be parented.");
                return;
            }
            var centre = hud.GetHUDCenter();
            if (centre == null)
            {
                Warn("no HUDCenter",
                     "FlightHud.GetHUDCenter() returned null - the serialized "
                   + "HUDCenter reference is missing on this build of the game.");
                return;
            }

            _root = new GameObject("LAH38_RocketPipper");
            // A UI graphic's parent chain should be RectTransforms all the way to
            // the Canvas; a bare Transform in the middle leaves the child's
            // parent rect undefined. Costs nothing and removes a failure class.
            var rootRect = _root.AddComponent<RectTransform>();
            _root.transform.SetParent(centre, worldPositionStays: false);
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            rootRect.localScale = Vector3.one;
            _root.SetActive(true);

            // The velocity vector is an Image that is always PRESENT on the HUD
            // and already themed, so it is the honest thing to clone - but see
            // the warning above about its ACTIVE state.
            var donor = hud.velocityVector;
            bool donorActive = donor != null && donor.gameObject.activeSelf;
            if (donor == null)
            {
                Warn("no velocityVector donor",
                     "FlightHud.velocityVector is null, so there is no themed Image "
                   + "to clone. No mark can be built.");
            }
            else
            {
                _pipObj = Clone(donor.gameObject, "pipper", out _pipper, 0.9f);
                _refObj = Clone(donor.gameObject, "axisMark", out _axisMark, 0.5f);
                if (_pipper == null)
                    Warn("pipper clone has no Image",
                         "the cloned velocityVector carried no Image component.");
            }

            // Likewise find any HUD text to clone, so the font asset is the
            // HUD's own rather than a resource we would have to ship.
            var textDonor = centre.GetComponentInChildren<TextMeshProUGUI>(true);
            bool textDonorActive = textDonor != null && textDonor.gameObject.activeSelf;
            if (textDonor == null)
            {
                Warn("no TMP donor",
                     "no TextMeshProUGUI anywhere under HUDCenter, so no readout "
                   + "can be built. The mark will draw without text.");
            }
            else
            {
                _txtObj = UnityEngine.Object.Instantiate(textDonor.gameObject, _root.transform);
                _txtObj.name = "readout";
                _readout = _txtObj.GetComponent<TextMeshProUGUI>();
                foreach (var c in _txtObj.GetComponents<MonoBehaviour>())
                    if (!(c is TextMeshProUGUI)) UnityEngine.Object.Destroy(c);
                if (_readout != null)
                {
                    _readout.text = "";
                    _readout.enabled = true;     // the GameObject carries visibility
                    _readout.raycastTarget = false;
                }
                // ⚠ THE DONOR (`HUDMessage`) SHIPS INACTIVE. Without the explicit
                // SetActive in Show() the readout can never render, which is half
                // of why the owner saw nothing.
                _txtObj.SetActive(false);        // hidden until there is text
            }

            Info($"widgets built: root=yes pipper={(_pipper != null ? "yes" : "NO")} "
               + $"axisMark={(_axisMark != null ? "yes" : "NO")} "
               + $"readout={(_readout != null ? "yes" : "NO")} | donor activeSelf at "
               + $"clone time: velocityVector={donorActive} text={textDonorActive} "
               + "- these are EXPECTED to be False, which is exactly the "
               + "defect, and is why every clone is explicitly re-activated");
        }

        private static GameObject Clone(GameObject donor, string name,
                                        out Image img, float scale)
        {
            var go = UnityEngine.Object.Instantiate(donor, _root.transform);
            go.name = name;
            img = go.GetComponent<Image>();
            // Strip anything the donor carried that would double-drive it.
            foreach (var c in go.GetComponents<MonoBehaviour>())
                if (!(c is Image)) UnityEngine.Object.Destroy(c);
            if (img != null)
            {
                img.enabled = true;              // the GameObject carries visibility
                img.raycastTarget = false;
                img.transform.localScale = Vector3.one * scale;
            }
            go.SetActive(false);                 // hidden until there is a solution
            return go;
        }

        /// <summary>
        /// The camera every shipped HUD state positions against
        /// (HUDBombingState.cs:63, HUDBoresightState.cs:58). `Camera.main` is a
        /// tag search and this scene has four cameras; using it risks projecting
        /// against a different transform from the one the HUD was laid out for.
        /// </summary>
        private static Camera HudCamera()
        {
            var csm = SceneSingleton<CameraStateManager>.i;
            if (csm != null && csm.mainCamera != null) return csm.mainCamera;
            var fallback = Camera.main;
            if (fallback != null)
                Warn("camera fallback",
                     "CameraStateManager.mainCamera was null; falling back to "
                   + "Camera.main. Marks may be projected against a different "
                   + "camera from the one the HUD is positioned with.");
            else
                Warn("no camera",
                     "neither CameraStateManager.mainCamera nor Camera.main "
                   + "resolved - nothing can be projected to screen space.");
            return fallback;
        }

        /// <summary>
        /// Per-frame. Re-solves at the engine's own 0.1 s CCIP cadence and
        /// repositions every frame, so the marks track smoothly without paying
        /// for an integration each frame.
        /// </summary>
        internal static void Tick(Aircraft aircraft, CombatHUD hud)
        {
            if (!_active) return;
            if (!Enabled)
            {
                Warn("disabled by config",
                     "Pipper/Enabled is false in the BepInEx config. The default is "
                   + "TRUE; something set it off.");
                HideAll();
                return;
            }
            if (aircraft == null)
            {
                Warn("no aircraft", "CombatHUD.aircraft is null on a frame where a "
                                  + "rocket station is selected.");
                return;
            }
            if (_station == null)
            {
                Warn("no station", "the armed WeaponStation reference went null.");
                return;
            }
            if (_root == null)
            {
                EnsureWidgets();
                if (_root == null) return;       // EnsureWidgets already warned
            }

            // Out of rounds, or gear down (the engine hides its own marks on
            // gear-down too - HUDBombingState.cs:71), or no launcher left.
            Weapon launcher = FirstLiveWeapon(_station);
            if (launcher == null || _station.Ammo <= 0 || aircraft.gearDeployed)
            {
                // NOT a defect - but still logged, because "the gear was down" is
                // exactly the kind of ordinary cause that previously looked
                // indistinguishable from a broken feature.
                Warn("no shot available",
                     $"launcher={(launcher != null ? "ok" : "null")} "
                   + $"ammo={_station.Ammo} gearDeployed={aircraft.gearDeployed}");
                HideAll();
                return;
            }

            var cam = HudCamera();
            if (cam == null) { HideAll(); return; }

            var lt = launcher.transform;
            var launchPos = lt.position;
            var vel = aircraft.rb != null
                ? aircraft.rb.GetPointVelocity(launchPos)
                : Vector3.zero;

            if (Time.timeSinceLevelLoad - _lastSolve >= RecalcSeconds)
            {
                _lastSolve = Time.timeSinceLevelLoad;
                Solve(aircraft, hud, launchPos, vel, lt);
            }

            // ---- place the marks
            bool drew;
            if (_lockMode)
            {
                drew = Place(cam, _aim.ShouldDraw,
                             new Vector3(_aim.AimPoint.X, _aim.AimPoint.Y, _aim.AimPoint.Z),
                             launchPos + lt.forward * Mathf.Max(_aim.InterceptRange, 1f),
                             showAxisMark: true);
                if (drew) DrawnLock++;
            }
            else
            {
                drew = Place(cam, _sol.ShouldDraw,
                             new Vector3(_sol.ImpactPoint.X, _sol.ImpactPoint.Y, _sol.ImpactPoint.Z),
                             Vector3.zero, showAxisMark: false);
                if (drew) DrawnCcip++;
            }

            Heartbeat(aircraft, drew, cam);
        }

        /// <summary>
        /// *** THE MODE DECISION, AND IT IS A STRICT PRIORITY. *** A locked
        /// target is the better-posed problem, so it wins whenever it exists and
        /// the engine vouches for it. The ground CCIP - refusal and all - is the
        /// fallback.
        /// </summary>
        private static void Solve(Aircraft aircraft, CombatHUD hud,
                                  Vector3 launchPos, Vector3 vel, Transform lt)
        {
            Unit target = FirstTarget(hud);

            if (target != null)
            {
                _lockMode = true;
                bool accurate = false;
                try
                {
                    accurate = aircraft.NetworkHQ != null
                            && aircraft.NetworkHQ.IsTargetPositionAccurate(
                                   target, TrackAccuracyMetres);
                }
                catch (Exception e)
                {
                    Warn("track query threw",
                         "NetworkHQ.IsTargetPositionAccurate threw, treating the "
                       + "track as unusable: " + e.Message);
                }

                var tgtPos = target.transform.position;
                var tgtVel = target.rb != null ? target.rb.velocity : Vector3.zero;

                _aim = RocketImpact.SolveLockedAim(
                    _spec,
                    ToVec(launchPos), ToVec(vel), ToVec(lt.forward),
                    ToVec(tgtPos), ToVec(tgtVel),
                    AirDensityAt,
                    accurate,
                    SegmentHitsWorld);

                SetText(RocketImpact.AimReadoutFor(_aim, _spec));
                if (!_aim.ShouldDraw) Withheld++;
                return;
            }

            // ---- no lock: the ground CCIP, with its refusal intact.
            _lockMode = false;
            if (!GroundCcipFallback)
            {
                Warn("ccip fallback disabled",
                     "no locked target and Pipper/GroundCcipFallback is false, so "
                   + "nothing is drawn. Lock a target or re-enable the fallback.");
                _sol = default;
                SetText("");
                return;
            }

            _sol = RocketImpact.Solve(
                _spec,
                ToVec(launchPos), ToVec(vel), ToVec(lt.forward), ToVec(lt.right),
                AirDensityAt,
                SegmentHitsWorld,
                // hysteresis state, so a solution sitting on the refusal
                // boundary does not blink the mark on and off
                previouslyDrawing: _sol.ShouldDraw);

            SetText(RocketImpact.ReadoutFor(_sol, _spec));
            if (!_sol.ShouldDraw)
            {
                Withheld++;
                // *** THE OWNER'S SORTIE, EXPLAINED IN HIS OWN LOG NEXT TIME. ***
                Warn("ccip refused",
                     $"no locked target and the ground solution is "
                   + $"{_sol.Verdict} at {_sol.MetresPerDegree:0} m per degree of "
                   + $"pitch (limit {RocketImpact.MaxMetresPerDegree:0}). This is "
                   + "the CORRECT refusal for near-level flight - lock a target and "
                   + "the lock-on mode solves it at any attitude.");
            }
        }

        /// <summary>
        /// Project a world point to screen and show or hide the marks.
        /// Returns true if the lead mark is on screen.
        ///
        /// ⚠ Visibility is `gameObject.SetActive`, NOT `Image.enabled`. See
        /// EnsureWidgets: the clones are born from inactive donors, so the
        /// component flag alone cannot make them render.
        /// </summary>
        private static bool Place(Camera cam, bool shouldDraw, Vector3 world,
                                  Vector3 axisWorld, bool showAxisMark)
        {
            if (!shouldDraw)
            {
                // *** THE REFUSAL IS HONOURED HERE. *** An ill-conditioned or
                // absent solution draws NO MARK AT ALL. The readout has already
                // been set to a no-number string, so the owner sees that the HUD
                // has nothing for him rather than a mark he would trust.
                Show(_pipObj, false);
                Show(_refObj, false);
                return false;
            }

            // Behind the camera, or far off-axis: the engine applies the same
            // 0.5 dot cut to its own CCIP pipper (HUDBombingState.cs:268).
            if (Vector3.Dot((world - cam.transform.position).normalized,
                            cam.transform.forward) < 0.5f)
            {
                Warn("lead mark off-axis",
                     "the solved aim point is more than 60 degrees off the camera "
                   + "axis, so it is not drawn - the same cut the engine applies to "
                   + "its own CCIP pipper. Turn toward the target.");
                Show(_pipObj, false);
                Show(_refObj, false);
                return false;
            }

            var screen = cam.WorldToScreenPoint(world);
            screen.z = 0f;
            if (_pipper != null)
            {
                _pipper.transform.position = screen;
                Show(_pipObj, true);
            }

            if (showAxisMark && _axisMark != null)
            {
                var axisScreen = cam.WorldToScreenPoint(axisWorld);
                axisScreen.z = 0f;
                bool axisVisible = Vector3.Dot(
                    (axisWorld - cam.transform.position).normalized,
                    cam.transform.forward) >= 0.5f;
                if (axisVisible) _axisMark.transform.position = axisScreen;
                Show(_refObj, axisVisible);
            }
            else
            {
                Show(_refObj, false);
            }

            if (_txtObj != null && _readout != null && _readout.text.Length > 0)
            {
                _readout.transform.position = screen + new Vector3(0f, -30f, 0f);
                Show(_txtObj, true);
            }
            return true;
        }

        private static void SetText(string t)
        {
            if (_readout == null) return;
            if (_readout.text != t) _readout.text = t;
            // An empty string must HIDE the object rather than render an empty
            // one, so a stale refusal string cannot linger beside a drawn mark.
            if (t.Length == 0) Show(_txtObj, false);
            else Show(_txtObj, true);
        }

        private static void Show(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on) go.SetActive(on);
        }

        private static void HideAll()
        {
            Show(_pipObj, false);
            Show(_refObj, false);
            Show(_txtObj, false);
        }

        /// <summary>
        /// *** THE LINE THAT ANSWERS "DID IT DRAW" NEXT TIME. *** Logged on every
        /// verdict TRANSITION immediately, and otherwise every HeartbeatSeconds
        /// while armed. The version could run for a whole sortie writing
        /// nothing after the arming line, which is why its failure had to be
        /// reconstructed out of the shipped scene instead of read off the log.
        /// </summary>
        private static void Heartbeat(Aircraft aircraft, bool drew, Camera cam)
        {
            string tag = _lockMode
                ? $"LOCK/{_aim.Verdict}/{(drew ? "DRAWN" : "hidden")}"
                : $"CCIP/{_sol.Verdict}/{(drew ? "DRAWN" : "hidden")}";
            bool transition = tag != _lastVerdictTag;
            if (!transition && Time.timeSinceLevelLoad - _lastHeartbeat < HeartbeatSeconds)
                return;
            _lastHeartbeat = Time.timeSinceLevelLoad;
            _lastVerdictTag = tag;

            string geom = _lockMode
                ? $"range {_aim.InterceptRange:0} m, ToF {_aim.TimeOfFlight:0.0} s, "
                + $"aim {_aim.AngleOffDeg:0.0} deg off, residual {_aim.MissMetres:0.0} m, "
                + $"{_aim.MetresPerDegree:0.0} m/deg at the target"
                : $"impact {_sol.SlantRange:0} m, ToF {_sol.TimeOfFlight:0.0} s, "
                + $"{_sol.MetresPerDegree:0} m/deg (limit {RocketImpact.MaxMetresPerDegree:0})";

            Info($"{tag} | {_spec.ShortName} | {geom} | speed "
               + $"{aircraft.speed * 3.6f:0} km/h, radarAlt {aircraft.radarAlt:0} m | "
               + $"widgets pip={(_pipObj != null && _pipObj.activeSelf ? "on" : "off")} "
               + $"axis={(_refObj != null && _refObj.activeSelf ? "on" : "off")} "
               + $"text={(_txtObj != null && _txtObj.activeSelf ? "'" + (_readout != null ? _readout.text : "") + "'" : "off")} "
               + $"| cam {(cam != null ? cam.name : "none")} | " + CountersLine());
        }

        private static Unit FirstTarget(CombatHUD hud)
        {
            if (hud == null) return null;
            try
            {
                var list = hud.GetTargetList();
                if (list == null || list.Count == 0) return null;
                return list[0];
            }
            catch (Exception e)
            {
                Warn("target list threw",
                     "CombatHUD.GetTargetList() threw; falling back to the ground "
                   + "CCIP: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// First non-null, still-loaded weapon on the station. Stations keep
        /// null entries after a pylon is shot off until SortWeapons strips
        /// them, so this is a per-element null walk and not Weapons[0].
        /// </summary>
        private static Weapon FirstLiveWeapon(WeaponStation station)
        {
            var list = station.Weapons;
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].transform != null) return list[i];
            return null;
        }

        private static Vec3 ToVec(Vector3 v) { return new Vec3(v.x, v.y, v.z); }

        private static float AirDensityAt(float altitude)
        {
            return LevelInfo.GetAirDensity(altitude);
        }

        /// <summary>
        /// The engine's own terrain test, with HUDBombingState's mask, so the
        /// marks cannot disagree with the game about where the ground is.
        /// </summary>
        private static bool SegmentHitsWorld(Vec3 a, Vec3 b, out Vec3 hit)
        {
            hit = default;
            var pa = new Vector3(a.X, a.Y, a.Z);
            var pb = new Vector3(b.X, b.Y, b.Z);
            RaycastHit info;
            if (Physics.Linecast(pa, pb, out info, ~(int)PhysicsLayers.ExclusionZonesMask))
            {
                hit = new Vec3(info.point.x, info.point.y, info.point.z);
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Decide, once per station selection, whether this station gets the marks.
    /// POSTFIX: the engine's own ShowWeaponStation has already completed, so
    /// nothing here can change which HUD state the player got.
    /// </summary>
    [HarmonyPatch(typeof(CombatHUD), nameof(CombatHUD.ShowWeaponStation))]
    internal static class RocketPipperSelectPatch
    {
        private static void Postfix(CombatHUD __instance, WeaponStation weaponStation)
        {
            try
            {
                if (weaponStation == null) { RocketPipperView.Deactivate(); return; }

                var aircraft = __instance.aircraft;
                if (aircraft == null) { RocketPipperView.Deactivate(); return; }
                var def = aircraft.definition;
                if (def == null) { RocketPipperView.Deactivate(); return; }

                var info = weaponStation.WeaponInfo;
                if (info == null) { RocketPipperView.Deactivate(); return; }

                // ---------------- THE ONE DECISION, AND THE ONLY CALL THIS
                // FILE MAKES INTO THE SCOPING LOGIC. The jsonKey comes from the
                // definition the engine owns; every flag comes from the engine's
                // own WeaponInfo, in the same order ShowWeaponStation evaluates
                // them. RocketImpact.AppliesTo and TryGetSpec are deliberately
                // NOT called from here - S4 fails the build if they ever are,
                // because a second entry point is a second thing that could
                // disagree with the guard.
                RocketImpact.RocketSpec spec;
                RocketImpact.ScopeDecision why;
                if (!RocketImpact.ShouldApply(def.jsonKey, info.name,
                                              weaponStation.HasTurret(),
                                              info.boresight, info.bomb,
                                              info.cargo, info.troops, info.sling,
                                              info.laserGuided,
                                              out spec, out why))
                {
                    if (why == RocketImpact.ScopeDecision.NotOurAircraft)
                        RocketPipperView.SkippedForeign++;
                    else
                        RocketPipperView.SkippedNotRocket++;
                    RocketPipperView.Deactivate();
                    return;
                }

                RocketPipperView.Activate(weaponStation, spec);
                RocketPipperView.Applied++;
                // *** THE COUNTERS ARE READ HERE. ***  Applied / SkippedForeign /
                // SkippedNotRocket / Withheld / DrawnLock / DrawnCcip were
                // incremented by and read by NOTHING - collected and
                // discarded. They are the only data that distinguishes
                // "correctly withheld" from "invisible widget", which is exactly
                // the question the owner's sortie posed and could not answer.
                // "Measured, printed, never bounded" with the printing missing
                // too. Logging the whole tuple on every arm is the cheapest
                // possible fix and it lives where check-log.sh can see it.
                GoshawkPlugin.Log?.LogInfo(
                    $"[pipper] armed for {spec.ShortName} " +
                    $"({def.jsonKey}, station {weaponStation.Number}) - LOCK-ON is " +
                    "the primary mode, ground CCIP is the no-lock fallback | " +
                    RocketPipperView.CountersLine());
            }
            catch (Exception e)
            {
                // A throwing postfix on a HUD method would break weapon
                // switching. Swallow, log, and leave the engine's own HUD -
                // which has already finished - exactly as it was.
                RocketPipperView.Deactivate();
                GoshawkPlugin.Log?.LogWarning("[pipper] select postfix failed, no mark: " + e);
            }
        }
    }

    /// <summary>
    /// Drive the marks on the engine's own HUD cadence. POSTFIX on the method
    /// that already drives weaponState.UpdateWeaponDisplay, so they are placed
    /// after the camera is final for the frame.
    /// </summary>
    [HarmonyPatch(typeof(CombatHUD), "LateUpdate")]
    internal static class RocketPipperDrawPatch
    {
        private static void Postfix(CombatHUD __instance)
        {
            try
            {
                RocketPipperView.Tick(__instance.aircraft, __instance);
            }
            catch (Exception e)
            {
                RocketPipperView.Deactivate();
                GoshawkPlugin.Log?.LogWarning("[pipper] draw postfix failed, mark removed: " + e);
            }
        }
    }
}
