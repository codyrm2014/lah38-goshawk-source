// TelemetryOverlay.cs - the Unity/BepInEx bridge for the telemetry overlay.
//
// Contains NO arithmetic and NO layout decisions. Everything that can be wrong
// about a number lives in TelemetryModel.cs, which executes outside the game and
// is gated by a standalone unit test. This file does four things and nothing else:
//
//   1. find the LOCAL player's aircraft (and nothing else - see below)
//   2. read public accessors into a TelemetrySample
//   3. read the serialized tuning constants ONCE per aircraft, by reflection,
//      and say so on screen
//   4. draw TelemetryModel.BuildLines() in OnGUI
//
// ============================================================================
// ⚠ NO ShouldApply, AND THAT IS DELIBERATE - KEEP THIS DISTINCTION SHARP
// ============================================================================
// AlternatingSalvo and RocketPipper are scoped to this airframe by
// SalvoOrder.AppliesTo / RocketImpact.ShouldApply because they CHANGE BEHAVIOUR,
// and the owner's one hard rule is "as long as we dont break base game stuff
// then itll be fine".
//
// This overlay changes nothing. It installs no Harmony patch, writes no field,
// calls no setter, and touches no disk. It reads public accessors and draws
// text. So the base-game constraint does not reach it, and scoping it to the
// Goshawk would destroy THE MOST VALUABLE THING IT DOES:
//
//   "we could even make it a setting we can toggle on and off if possible. so i
//    can check it against other aircraft."
//
// Every handling conclusion in this project so far has compared our aircraft to
// a SIMULATED Chicane. With this overlay the owner flies a REAL Chicane through
// the same turn entry and arrest and we get its genuine commanded-versus-
// achieved trace. A scoped overlay cannot do that, and the comparison is the
// point.
//
// What IS still guarded, because the spec requires it:
//   - LOCAL AIRCRAFT ONLY. GameManager.GetLocalAircraft() every rebind; a remote
//     aircraft in multiplayer is never sampled and never drawn.
//   - NO DISK WRITES of its own. The one thing written is the BepInEx config
//     entry, by BepInEx, when the owner toggles it.
//   - NO PER-FRAME ALLOCATION PATH THAT COULD MOVE FRAME TIMING. Reflection
//     happens once per aircraft, never per frame. The display strings are
//     rebuilt on a timer (default 10 Hz), not per frame, and OnGUI draws the
//     cached array. Sampling itself is struct-only and allocation-free.
//     ⚠ THIS CLAIM WAS FALSE UNTIL AND IS RECORDED HERE RATHER THAN
//     QUIETLY FIXED. OnGUI allocated `new GUIContent(...)` twice per line per
//     repaint and measured every line twice, on EVERY frame, regardless of the
//     refresh timer - about 30 short-lived allocations a frame in the draw path
//     of the one instrument that exists to be trusted when frames are scarce.
//     The measurement and the GUIContent objects are now cached against the
//     rebuild tick and the pixel scale. The peak-hold was never affected: it
//     has always been in FixedUpdate and nothing here touches fixedDeltaTime.
//     A false claim in a comment is worse than no comment, because it is how
//     the next reader stops looking.
//   - DEFAULT OFF, and the toggle persists between sessions, because he plays
//     this game with friends.
//
// ============================================================================
// ⚠ COMPILED OUT OF RELEASE
// ============================================================================
// The entire file is inside #if GOSHAWK_TELEMETRY. See TelemetryModel.cs 5.

#if GOSHAWK_TELEMETRY

using System;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// On-screen commanded-versus-achieved telemetry. Added to the plugin's own
    /// GameObject by GoshawkPlugin.Awake, dev builds only.
    /// </summary>
    public class TelemetryOverlay : MonoBehaviour
    {
        // ---- configuration (persisted by BepInEx in its own .cfg) ----
        internal static ConfigEntry<bool> CfgEnabled;
        internal static ConfigEntry<KeyboardShortcut> CfgToggleKey;
        internal static ConfigEntry<KeyboardShortcut> CfgResetKey;
        internal static ConfigEntry<int> CfgCorner;
        internal static ConfigEntry<float> CfgScale;
        internal static ConfigEntry<float> CfgRefreshHz;

        // ---- the aircraft we are bound to, and its once-read constants ----
        private Aircraft boundAircraft;
        private Transform boundTransform;
        private Rigidbody boundRb;
        private RotorShaft boundRotor;

        private bool constantsValid;
        private float gLimit;
        private float mavPitchRad, mavYawRad, mavRollRad;
        private string commandSource = "unbound";
        private bool isHelo;

        // ================================================================
        // - state for the five runtime readings.
        //
        // ⚠ READ-ONLY. Nothing below writes a field, calls a setter, installs a
        // patch or touches disk. Every handle is a PUBLIC member of the engine's
        // own types (`UnitPart.rb`, `UnitPart.parentUnit`, `UnitPart.mass`,
        // `Unit.partLookup`, `Aircraft.GetInputs()`, `RotorShaft.GetThrust()`),
        // so the only reflection added is for the two PRIVATE SERIALIZED rotor
        // constants - read ONCE per aircraft at bind, exactly like gLimit and
        // maxAngularVel above.
        // ================================================================

        // The AeroPart the probe reads, resolved once per aircraft.
        private UnitPart aeroProbePart;
        private string aeroProbeNote = "unbound";
        private int aeroOwnCount, aeroPartCount;

        // Private serialized RotorShaft constants, read ONCE at bind.
        private bool rotorConstsValid;
        private float cyclicTravelDeg;      // SwashRotor.cs:307's multiplier
        private float flapSpringUp;         // the hub flap-spring reaction
        private int bladeCount = 4;

        // ================================================================
        // M8b. THE BLADE STALL BUDGET - two more PRIVATE SERIALIZED constants
        // read ONCE at bind, and three PRIVATE RUNTIME floats read on the
        // 10 Hz rebuild tick.
        //
        // ⚠ ALLOCATION, DISCLOSED RATHER THAN CLAIMED AWAY. `FieldInfo.GetValue`
        // on a float BOXES, so the three runtime reads cost 3 short-lived
        // allocations per rebuild = ~30/s at the default 10 Hz. That is against
        // the ~1,800/s (30 per frame at 60 fps) that THIS FIX REMOVED from the draw
        // path, and it is in Sample() on the rebuild timer, never in OnGUI and
        // never in FixedUpdate. The FieldInfo LOOKUPS - the expensive part - are
        // cached here at bind. The header's no-per-frame-allocation claim was
        // once false and was corrected rather than quietly kept; this is the
        // same disclosure, made before anyone has to find it.
        //
        // ⚠ WHY THE RUNTIME STATE AND NOT `inputs.pitch/roll/throttle`: those
        // are the COMMAND into the swashplate. `RotorShaft.cs:507-517` rate-
        // limits it at `maxInputRate` (live 8 /s) into `swashPlatePitch`,
        // `swashPlateRoll` and `swashPlateCollective`, and `SetPitch` is handed
        // those three. A stall warning must describe the blade's ACTUAL angle,
        // not the angle it was asked for ~0.1 s ago. The collective channel also
        // carries `inputs.yaw * yawCollective` and the `collectiveMin` offset
        // (live -0.1), neither of which appears in `inputs.throttle` - which is
        // exactly why `collectiveTravel` 10 gives 4.0 deg at the 0.50 hover
        // stick and not 5.0 (ledger K7).
        private float stallAngleDeg;
        private float collectiveTravelDeg;
        private bool stallConstsValid;
        private FieldInfo fiSwashPitch, fiSwashRoll, fiSwashCollective;

        // Hub height above the assembly CG, for T*h. Measured at bind from the
        // live transforms, never a literal - a literal copy of a derived
        // quantity is this project's most repeated defect.
        private float hubAboveCgM;
        private bool hubGeomValid;

        // Live mass / inertia basis, recomputed on the rebuild tick.
        private float massKg; private bool massIsAssembly;
        private float pitchInertia;

        // ---- rail dwell and pitch acceleration, both accumulated at the
        // PHYSICS tick. A rail that begins and ends between two rendered frames
        // is exactly the event this flag exists to catch, so neither of these
        // may live in Update(). ----
        private bool railed; private float railDwell; private char railAxis = '-';
        private float prevPitchRateRad; private bool prevPitchRateValid;
        private float pitchAccelRadS2;
        private float swashPitch, swashRoll; private bool swashValid;

        // fixed-wing-only extras
        private bool fbwValid;
        private ControlsFilter.FlyByWire fbw;
        private float fbwMaxRoll, fbwMaxRollSpeed, fbwCornerSpeed, fbwGLimitPos, fbwMaxPitch;

        // ---- peak-hold, sampled at the physics tick (60 Hz; the game's
        // ProjectSettings/TimeManager.asset Fixed Timestep is 0.016666668).
        // ⚠ Sampling the peak in Update() instead would miss the peak of a fast
        // roll entirely whenever the frame rate dips below the physics rate -
        // which is exactly the recorded-video case this tool is built for. ----
        private PeakHold peakPitch, peakYaw, peakRoll;

        // ---- cached render state ----
        private TelemetryLine[] lines = new TelemetryLine[0];
        private float lastBuild = -999f;
        private float lastBind = -999f;

        private GUIStyle[] styles;
        private Texture2D boxTex;
        private bool stylesReady;

        // Legibility baseline. Designed, rendered and READ BACK at 1280x720; every
        // size scales with screen height from that baseline, so a 1080p recording
        // downscaled to 720p lands on the same pixel sizes that were proven
        // readable. These exact pixel values are asserted against the shipped
        // layout's own constants table, so the proof is a render of the real
        // thing and not a mock-up.
        internal const float BaselineHeight = 720f;
        internal static readonly int[] BaselinePx = { 34, 22, 17, 13 }; // Huge, Normal, Small, Tiny

        private void Awake()
        {
            GoshawkPlugin.Log.LogInfo(
                "Telemetry     : overlay component attached - " +
                $"toggle {CfgToggleKey.Value}, reset-peak {CfgResetKey.Value}, " +
                $"currently {(CfgEnabled.Value ? "ON" : "OFF")} (persisted)");
        }

        private void Update()
        {
            if (CfgToggleKey.Value.IsDown())
            {
                CfgEnabled.Value = !CfgEnabled.Value;
                GoshawkPlugin.Log.LogInfo($"Telemetry     : overlay {(CfgEnabled.Value ? "ON" : "OFF")}");
            }
            if (CfgEnabled.Value && CfgResetKey.Value.IsDown())
            {
                peakPitch.Reset(); peakYaw.Reset(); peakRoll.Reset();
                GoshawkPlugin.Log.LogInfo("Telemetry     : peak-hold reset");
            }
        }

        /// <summary>Peak-hold and rebinding run at the physics tick so a fast roll's
        /// true peak cannot be missed between rendered frames.</summary>
        private void FixedUpdate()
        {
            if (!CfgEnabled.Value) return;

            // Rebind at most twice a second: GetLocalAircraft is cheap but not free,
            // and the aircraft changes only on spawn/death/vehicle swap.
            if (boundAircraft == null || Time.unscaledTime - lastBind > 0.5f)
            {
                lastBind = Time.unscaledTime;
                Rebind();
            }
            if (boundAircraft == null || boundRb == null) return;

            Vector3 w = boundTransform.InverseTransformDirection(boundRb.angularVelocity);
            float spd = boundAircraft.speed;

            ReadStick(out float sp, out float sy, out float sr, out bool stickValid);

            peakPitch.Observe(w.x * TelemetryModel.Rad2Deg, spd, stickValid ? sp : 0f);
            peakYaw.Observe(w.y * TelemetryModel.Rad2Deg, spd, stickValid ? sy : 0f);
            peakRoll.Observe(w.z * TelemetryModel.Rad2Deg, spd, stickValid ? sr : 0f);

            // ============================================================
            // THE POST-FILTER SWASHPLATE, THE RAIL DWELL AND THE PITCH
            // ACCELERATION - ALL THREE AT THE PHYSICS TICK, DELIBERATELY.
            //
            // ⚠ This is the one place the post-filter command can honestly be
            // read. `HeloControlsFilter.Filter` overwrites
            // `inputs.pitch/roll/yaw` IN PLACE every tick
            // (HeloControlsFilter.cs:60-62), so after it has run `GetInputs()`
            // holds the FBW's output TO THE SWASHPLATE - which is precisely the
            // quantity ledger K21 says everyone has been missing, and precisely
            // why the raw stick had to be read from Rewired instead.
            //
            // ⚠ A rail that starts and ends between two rendered frames is
            // exactly the event this flag exists to catch, so the dwell cannot
            // be accumulated in Update(). Same reasoning as the peak-hold.
            //
            // ⚠ Allocation-free: ControlInputs is an existing object, the reads
            // are floats, and nothing here boxes. The overlay's no-per-frame-
            // allocation claim was once false and was corrected rather than
            // quietly kept, so it is honoured here from the first line.
            var fi = boundAircraft.GetInputs();
            if (fi != null)
            {
                swashPitch = fi.pitch;
                swashRoll = fi.roll;
                swashValid = true;

                // 0.999, not 1.0: the integrator's clamp is exactly +-1 but the
                // value arrives through a float multiply and compare, and a
                // strict == would miss a genuinely railed actuator. 0.999 of
                // full travel is railed by any standard the pilot cares about.
                const float RailAt = 0.999f;
                bool rp = fi.pitch >= RailAt || fi.pitch <= -RailAt;
                bool rr = fi.roll >= RailAt || fi.roll <= -RailAt;
                bool nowRailed = rp || rr;
                railAxis = rp && rr ? 'B' : (rp ? 'P' : (rr ? 'R' : '-'));
                if (nowRailed)
                {
                    // Dwell accumulates while it STAYS railed and resets the
                    // moment it comes off the stop. "How long has it been
                    // there" is the question; a latched maximum would answer a
                    // different one and would never come back down.
                    railDwell = railed ? railDwell + Time.fixedDeltaTime
                                       : Time.fixedDeltaTime;
                }
                else railDwell = 0f;
                railed = nowRailed;
            }
            else swashValid = false;

            // Pitch angular acceleration, one backward difference at the
            // physics tick. The ACHIEVED moment is I*alpha and alpha is the only
            // term that has to be differentiated, so it is taken at the highest
            // rate available rather than off the 10 Hz display timer.
            float pitchRateRad = w.x;
            if (prevPitchRateValid && Time.fixedDeltaTime > 1e-6f)
                pitchAccelRadS2 = (pitchRateRad - prevPitchRateRad) / Time.fixedDeltaTime;
            prevPitchRateRad = pitchRateRad;
            prevPitchRateValid = true;
        }

        // --------------------------------------------------------------------
        // BINDING
        // --------------------------------------------------------------------

        private void Rebind()
        {
            Aircraft a = null;
            try
            {
                if (!GameManager.GetLocalAircraft(out a)) a = null;
            }
            catch (Exception) { a = null; }

            if (a == boundAircraft) return;   // nothing changed

            boundAircraft = a;
            constantsValid = false;
            fbwValid = false;
            isHelo = false;
            boundTransform = null;
            boundRb = null;
            boundRotor = null;
            commandSource = "no local aircraft";
            if (a == null) return;

            boundTransform = a.transform;
            boundRb = a.rb;
            aeroProbePart = null; aeroProbeNote = "not resolved";
            aeroOwnCount = aeroPartCount = 0;
            rotorConstsValid = false; hubGeomValid = false;
            // ⚠ M8b: clear the stall handles too. They are FieldInfos bound to
            // `RotorShaft`, and a helicopter -> jet vehicle swap leaves
            // `boundRotor` null while `ReadRotorConstants()` is never called on
            // the fixed-wing path - so without this a stale handle would be
            // read against a dead target on every rebuild.
            stallConstsValid = false;
            fiSwashPitch = fiSwashRoll = fiSwashCollective = null;
            railed = false; railDwell = 0f; railAxis = '-';
            prevPitchRateValid = false; pitchAccelRadS2 = 0f;
            swashValid = false;
            ResolveAeroProbe(a);

            ControlsFilter cf = null;
            try { cf = a.GetControlsFilter(); } catch (Exception) { }
            if (cf == null) { commandSource = "no ControlsFilter"; return; }

            // ---- helicopter: HeloControlsFilter.heloFlyByWire ----
            // *** REFLECTED, AND SAID SO. ***  HeloFlyByWire is a PRIVATE nested
            // class in a PRIVATE field with NO accessors of any kind (see
            // TelemetryModel.cs 3), so there is no public route to gLimit or
            // maxAngularVel. Read ONCE here, cached as floats, never touched again -
            // a reflected Vector3 read boxes, and the spec forbids per-frame
            // allocation.
            var helo = cf as HeloControlsFilter;
            if (helo != null)
            {
                isHelo = true;
                try { boundRotor = helo.GetRotorShaft(); } catch (Exception) { }
                ReadRotorConstants();
                ResolveAeroProbe(a);   // re-run now that boundRotor exists, for T*h

                var fHfbw = typeof(HeloControlsFilter).GetField("heloFlyByWire",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                object hfbw = fHfbw != null ? fHfbw.GetValue(helo) : null;
                if (hfbw == null)
                {
                    commandSource = "helo-fbw NOT FOUND (engine changed?)";
                    return;
                }
                Type t = hfbw.GetType();
                object g = t.GetField("gLimit", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(hfbw);
                object m = t.GetField("maxAngularVel", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(hfbw);
                if (!(g is float) || !(m is Vector3))
                {
                    commandSource = "helo-fbw fields NOT FOUND (engine changed?)";
                    return;
                }
                gLimit = (float)g;
                Vector3 mav = (Vector3)m;
                mavPitchRad = mav.x; mavYawRad = mav.y; mavRollRad = mav.z;
                constantsValid = true;
                commandSource = string.Format(
                    "helo-fbw refl  gL {0:0.00} mav {1:0.00}/{2:0.00}/{3:0.00} rad/s",
                    gLimit, mav.x, mav.y, mav.z);
                return;
            }

            // ---- fixed-wing: ControlsFilter.FlyByWire ----
            // The spec's named accessors live here and are PITCH ONLY:
            // GetTargetPitchAngVel() is exact and is used as-is; the roll command has
            // no accessor and its inputs are reflected the same way. FBW YAW IS NOT A
            // RATE COMMAND AT ALL (ControlsFilter.cs:280 drives a surface deflection
            // through yawTightness), so commanded yaw is reported INVALID rather than
            // printed as a plausible-looking zero.
            try { fbw = cf.GetFlyByWire(); } catch (Exception) { fbw = null; }
            if (fbw == null) { commandSource = "no FlyByWire on this aircraft"; return; }
            if (!fbw.Enabled)
            {
                commandSource = "FlyByWire DISABLED - no rate command exists";
                return;
            }
            Type ft = typeof(ControlsFilter.FlyByWire);
            const BindingFlags BF = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            object r1 = ft.GetField("maxRollAngularVel", BF)?.GetValue(fbw);
            object r2 = ft.GetField("maxRollSpeed", BF)?.GetValue(fbw);
            object r3 = ft.GetField("cornerSpeed", BF)?.GetValue(fbw);
            object r4 = ft.GetField("gLimitPositive", BF)?.GetValue(fbw);
            object r5 = ft.GetField("maxPitchAngularVel", BF)?.GetValue(fbw);
            if (!(r1 is float) || !(r2 is float) || !(r3 is float) || !(r4 is float) || !(r5 is float))
            {
                commandSource = "fbw fields NOT FOUND (engine changed?)";
                return;
            }
            fbwMaxRoll = (float)r1; fbwMaxRollSpeed = (float)r2; fbwCornerSpeed = (float)r3;
            fbwGLimitPos = (float)r4; fbwMaxPitch = (float)r5;
            fbwValid = true;
            // Reuse the cap display for fixed-wing: gLimitPositive is the g-limit term
            // and maxPitchAngularVel the unclamped ceiling, so ActivePitchCapDeg means
            // the same thing. The divisor floor differs (cornerSpeed*0.75 rather than
            // 10 m/s) and is noted on screen.
            gLimit = fbwGLimitPos;
            mavPitchRad = fbwMaxPitch;
            mavYawRad = 0f;
            mavRollRad = fbwMaxRoll;
            constantsValid = true;
            commandSource = string.Format(
                "fbw accessor+refl  gL+ {0:0.00} maxP {1:0.00} maxR {2:0.00} (yaw: not a rate cmd)",
                fbwGLimitPos, fbwMaxPitch, fbwMaxRoll);
        }

        /// <summary>
        /// *** THE DECIDING MEASUREMENT - ledger this fix's closing
        /// condition, resolved ONCE per aircraft. ***
        ///
        /// Two expert agents read the same decompile and reached OPPOSITE
        /// conclusions about whether `AeroPart.rb` is the part's OWN rigidbody
        /// or the parent unit's, and no build-time analysis can resolve it.
        /// It is decided by one runtime read:
        ///
        ///   OWN    -> each part has its own rb at its own station, so a
        ///             no-position `rb.AddForce` DOES moment the airframe.
        ///             sauron is right; trashman's zero-moment finding and his
        ///             whole `centerOfLift` fix are retracted.
        ///   SHARED -> every part shares one rb, a part's station contributes
        ///             nothing, and E65/E66/W1/K3/S22 must ALL be retracted
        ///             together.
        ///
        /// ⚠ REFERENCE IDENTITY, NOT NAME EQUALITY, and not a mass/joint
        /// inference either: Unity allows duplicate names, and the whole dispute
        /// is about which object a field points at. `UnitPart.rb` and
        /// `UnitPart.parentUnit` are both PUBLIC, so this needs no reflection at
        /// all - it is `part.rb != parentUnit.rb`, plus both instance IDs
        /// printed so the verdict can be AUDITED off the tape instead of
        /// believed.
        ///
        /// ⚠ `stabiliser_L` is the named probe because it is the part K25
        /// and `S22` all argue about. The census over every part is reported
        /// beside it so a reader can see whether the probe is representative or
        /// an outlier - one part's answer stated alone is how a sample becomes a
        /// conclusion.
        /// </summary>
        private void ResolveAeroProbe(Aircraft a)
        {
            try
            {
                var parts = a.partLookup;
                if (parts == null) { aeroProbeNote = "partLookup is null"; return; }

                Rigidbody unitRb = a.rb;
                int own = 0, seen = 0;
                UnitPart named = null, fallback = null;
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p == null) continue;
                    seen++;
                    if (p.rb != null && !ReferenceEquals(p.rb, unitRb)) own++;
                    if (named == null && p.name == "stabiliser_L") named = p;
                    // An AeroPart with a mass and a joint is the closest
                    // analogue if the named part is absent (another airframe).
                    if (fallback == null && p is AeroPart && p.mass > 0f) fallback = p;
                }
                aeroOwnCount = own; aeroPartCount = seen;
                aeroProbePart = named != null ? named : fallback;
                aeroProbeNote = named != null
                    ? "stabiliser_L"
                    : (fallback != null
                        ? "no stabiliser_L; nearest AeroPart " + fallback.name
                        : "no AeroPart with mass found");

                // Hub above the ASSEMBLY CG, measured live for T*h. Never a
                // literal: a literal copy of a derived quantity is the defect
                // shape that killed PYLON_TIP_X and the 2.92 width.
                var shaft = boundRotor;
                if (shaft != null)
                {
                    float m = 0f; Vector3 c = Vector3.zero;
                    for (int i = 0; i < parts.Count; i++)
                    {
                        var p = parts[i];
                        if (p == null || p.mass <= 0f) continue;
                        c += p.transform.position * p.mass; m += p.mass;
                    }
                    if (m > 1f)
                    {
                        c /= m;
                        hubAboveCgM = shaft.transform.position.y - c.y;
                        hubGeomValid = hubAboveCgM > 0.2f && hubAboveCgM < 4f;
                    }
                }
            }
            catch (Exception e) { aeroProbeNote = "probe threw: " + e.GetType().Name; }
        }

        /// <summary>. The two PRIVATE SERIALIZED RotorShaft constants the
        /// swashplate and moment lines need - `cyclicTravel` (SwashRotor.cs:307's
        /// multiplier, passed down from RotorShaft.cs:250) and `flapSpringUp`.
        /// Read ONCE per aircraft at bind and cached as floats, exactly like
        /// gLimit and maxAngularVel: the spec forbids per-frame allocation and a
        /// reflected read is not free. They are serialized tuning values that
        /// nothing writes at runtime, so one read is correct as well as
        /// cheap.</summary>
        private void ReadRotorConstants()
        {
            rotorConstsValid = false;
            stallConstsValid = false;
            fiSwashPitch = fiSwashRoll = fiSwashCollective = null;
            if (boundRotor == null) return;
            try
            {
                const BindingFlags BF = BindingFlags.Instance | BindingFlags.NonPublic
                                      | BindingFlags.Public;
                Type rt = typeof(RotorShaft);
                object ct = rt.GetField("cyclicTravel", BF)?.GetValue(boundRotor);
                object fs = rt.GetField("flapSpringUp", BF)?.GetValue(boundRotor);
                object bl = rt.GetField("rotors", BF)?.GetValue(boundRotor);
                if (!(ct is float) || !(fs is float)) return;
                cyclicTravelDeg = (float)ct;
                flapSpringUp = (float)fs;
                var arr = bl as System.Collections.ICollection;
                if (arr != null && arr.Count > 0) bladeCount = arr.Count;
                rotorConstsValid = cyclicTravelDeg > 0f;

                // ---- M8b. The blade stall budget's two constants and three
                // runtime handles. Separate validity flag, deliberately: if the
                // engine renames `stallAngle` tomorrow the STALL line must go
                // to dashes while the feathering and moment lines keep working.
                // One shared flag would take four readings down for one missing
                // field, which is how an instrument stops being used.
                object sa = rt.GetField("stallAngle", BF)?.GetValue(boundRotor);
                object ctr = rt.GetField("collectiveTravel", BF)?.GetValue(boundRotor);
                fiSwashPitch = rt.GetField("swashPlatePitch", BF);
                fiSwashRoll = rt.GetField("swashPlateRoll", BF);
                fiSwashCollective = rt.GetField("swashPlateCollective", BF);
                if (sa is float && ctr is float
                    && fiSwashPitch != null && fiSwashRoll != null && fiSwashCollective != null)
                {
                    stallAngleDeg = (float)sa;
                    collectiveTravelDeg = (float)ctr;
                    // A zero or negative stallAngle would make the margin
                    // meaningless rather than merely wrong, so it is a
                    // precondition on the READING, not something the line
                    // prints around.
                    stallConstsValid = stallAngleDeg > 0f && collectiveTravelDeg > 0f;
                }
            }
            catch (Exception) { rotorConstsValid = false; stallConstsValid = false; }
        }

        /// <summary>M8b. The three PRIVATE RUNTIME swashplate floats that
        /// `RotorShaft.RotorPhysics` hands to `SwashRotor.SetPitch` - the
        /// rate-limited STATE, not the command. Called from Sample() on the
        /// 10 Hz rebuild tick only; the FieldInfos were resolved at bind.
        /// Returns false rather than zeros, so a failed read prints dashes
        /// instead of a plausible-looking "no stall".</summary>
        private bool ReadSwashplateState(out float p, out float r, out float coll)
        {
            p = r = coll = 0f;
            if (boundRotor == null || fiSwashPitch == null
                || fiSwashRoll == null || fiSwashCollective == null) return false;
            try
            {
                object op = fiSwashPitch.GetValue(boundRotor);
                object or = fiSwashRoll.GetValue(boundRotor);
                object oc = fiSwashCollective.GetValue(boundRotor);
                if (!(op is float) || !(or is float) || !(oc is float)) return false;
                p = (float)op; r = (float)or; coll = (float)oc;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Raw stick, straight off the player's controller.
        ///
        /// ⚠ NOT Aircraft.GetInputs(): the filters OVERWRITE
        /// ControlInputs.pitch/roll/yaw in place every tick
        /// (HeloControlsFilter.cs:60-62), so by the time anything outside
        /// FixedUpdate reads them they hold the FBW's output to the swashplate,
        /// not the pilot's hand. Printing that as "STICK" would have made the
        /// commanded-versus-achieved comparison compare the filter to itself.
        ///
        /// Rewired is the engine's own input layer and
        /// PilotPlayerState.cs:128-130 reads these exact three axis names.</summary>
        private void ReadStick(out float pitch, out float yaw, out float roll, out bool valid)
        {
            pitch = yaw = roll = 0f;
            valid = false;
            try
            {
                var p = GameManager.playerInput;
                if (p == null) return;
                pitch = p.GetAxis("Pitch");
                roll = p.GetAxis("Roll");
                yaw = p.GetAxis("Yaw");
                valid = true;
            }
            catch (Exception) { valid = false; }
        }

        // --------------------------------------------------------------------
        // SAMPLING
        // --------------------------------------------------------------------

        private bool Sample(out TelemetrySample s)
        {
            s = default(TelemetrySample);
            if (boundAircraft == null || boundRb == null || boundTransform == null) return false;

            float spd = boundAircraft.speed;
            Vector3 w = boundTransform.InverseTransformDirection(boundRb.angularVelocity);

            s.AircraftName = SafeName();
            s.ActPitch = w.x * TelemetryModel.Rad2Deg;
            s.ActYaw = w.y * TelemetryModel.Rad2Deg;
            s.ActRoll = w.z * TelemetryModel.Rad2Deg;
            s.PeakPitch = peakPitch; s.PeakYaw = peakYaw; s.PeakRoll = peakRoll;

            ReadStick(out s.StickPitch, out s.StickYaw, out s.StickRoll, out s.StickValid);

            // Attitude, pilot convention. Bank is ill-conditioned within a few
            // degrees of vertical; that is inherent, not a defect, and the atan2
            // form degrades gracefully rather than wrapping.
            Vector3 right = boundTransform.right;
            Vector3 up = boundTransform.up;
            Vector3 fwd = boundTransform.forward;
            s.BankDeg = -Mathf.Atan2(right.y, up.y) * Mathf.Rad2Deg;
            // ================================================================
            // *** M8b. THE PITCH ATTITUDE, AND WHICH TRANSFORM/AXIS IT IS. ***
            //
            // `boundTransform` is `Aircraft.transform` - the UNIT ROOT, the same
            // transform `boundRb.angularVelocity` is resolved against two lines
            // above, and the body the root Rigidbody drives. `Transform.forward`
            // in Unity is the WORLD-SPACE +Z basis vector of that transform, so
            // `fwd.y` is the vertical component of the aircraft's nose axis in
            // world space and `Asin(fwd.y)` is its elevation ABOVE THE HORIZON,
            // POSITIVE NOSE-UP. That is the aircraft's true pitch attitude.
            //
            // ⚠ WHY IT IS NOT A LOCAL OR PARENT-RELATIVE ANGLE, which is the
            // thing the brief asked to be sure of:
            //   - NOT `localEulerAngles.x`: that is measured against the PARENT
            //     and is a decomposition with a gimbal order, so it would read
            //     wrong at bank and would silently change meaning if anything
            //     ever reparented the unit.
            //   - NOT `eulerAngles.x`: world-space but still a decomposition,
            //     it wraps through 270 deg for nose-down, and it is contaminated
            //     by bank.
            //   - NOT a part transform. Under complex physics `AeroPart.CreateRB`
            //     does `SetParent(null)` on the parts (K25), so a part
            //     transform is no longer in the airframe's hierarchy at all and
            //     its own local angles mean nothing about the aircraft.
            //   `Asin(forward.y)` is a direct projection of one world basis
            //   vector onto the vertical. It needs no frame assumption, no
            //   rotation order, and no parent.
            //
            // ⚠ +Z IS THE NOSE, AND THAT IS MEASURED, NOT ASSUMED:
            // A prior calibration pass's station table resolves
            // `cockpit` to arm_z +1.518 m and `tailboom`/`tailrotor` to -3.824
            // and -5.564 m off the PhysX CG, in this frame. Nose is +Z.
            // ================================================================
            s.PitchAttDeg = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;

            // ---- M8b. AIRFRAME ANGLE OF ATTACK and FLIGHT-PATH ANGLE.
            //
            // The air-relative velocity is `rb.velocity - GetWindVelocity()`,
            // which is the SAME subtraction `AeroJob_Math.Execute` performs
            // (`vector -= CalcWind(globalPosition)`) before it takes its own
            // alpha. `Unit.GetWindVelocity()` is PUBLIC - no reflection - and
            // the wind MAGNITUDE is printed on the tape beside AOA, because
            // `Aircraft.windVelocity` is assigned inside one branch of the
            // engine's update and if that branch does not run for this aircraft
            // the term is zero and AOA quietly becomes ground-relative. The
            // operand on screen is how a reader tells those apart; a comment is
            // not.
            //
            // ⚠ KNOWN LIMIT, STATED: the wind is sampled at the ROOT and the
            // velocity is the ROOT body's, so this is alpha AT THE CG. Under
            // complex physics each part has its own rb and its own omega x r,
            // so the tailplane sees a slightly different alpha during a pitch
            // rate. At the hands-off trim conditions the census is about, the
            // pitch rate is ~0 and the difference with it.
            try
            {
                Vector3 vAir = boundRb.velocity;
                Vector3 wind = boundAircraft.GetWindVelocity();
                s.WindSpeedMps = wind.magnitude;
                vAir -= wind;
                float vMag = vAir.magnitude;
                // Below ~2 m/s the direction of the velocity vector is noise and
                // an AOA computed from it is a number nobody can interpret -
                // which is precisely the thing this pass was told not to print.
                if (vMag > 2f)
                {
                    Vector3 vLocal = boundTransform.InverseTransformDirection(vAir);
                    s.AoaDeg = TelemetryModel.AngleOfAttackDeg(vLocal.y, vLocal.z);
                    s.FlightPathAngleDeg = TelemetryModel.FlightPathAngleDeg(vAir.y, vMag);
                    s.AoaValid = true;
                }
            }
            catch (Exception) { s.AoaValid = false; }

            s.SpeedMetresPerSec = spd;
            s.RadarAltMetres = boundAircraft.radarAlt;

            var inputs = boundAircraft.GetInputs();
            if (inputs != null)
            {
                // throttle IS collective on a helicopter, and no filter writes it -
                // HeloFlyByWire touches pitch/yaw/roll only - so this one is safe to
                // read outside FixedUpdate.
                s.Collective = inputs.throttle;
                s.CollectiveValid = true;
            }
            if (boundRotor != null)
            {
                try
                {
                    s.RotorRpm = boundRotor.GetRPM();
                    s.RotorRpmRatio = boundRotor.GetRPMRatio();
                    s.RotorValid = true;
                }
                catch (Exception) { s.RotorValid = false; }
            }

            s.CommandSource = commandSource;

            // ================================================================
            // THE FIVE RUNTIME READINGS.
            // ⚠ All of this runs on the 10 Hz REBUILD tick, not per frame - the
            // only things that had to be at the physics tick (the rail dwell,
            // the post-filter swashplate and the pitch acceleration) are already
            // accumulated in FixedUpdate.
            // ================================================================

            // ---- (1) THE DECIDING MEASUREMENT. Reference identity, both IDs.
            s.AeroProbeNote = aeroProbeNote;
            s.AeroOwnCount = aeroOwnCount;
            s.AeroPartCount = aeroPartCount;
            if (aeroProbePart != null && boundRb != null)
            {
                var prb = aeroProbePart.rb;
                s.AeroPartRbId = prb != null ? prb.GetInstanceID() : 0;
                s.UnitRbId = boundRb.GetInstanceID();
                // OWN is "points at a DIFFERENT rigidbody than the unit's", by
                // reference. A null part rb is neither OWN nor SHARED and must
                // not be reported as either.
                s.AeroProbeValid = prb != null;
                s.AeroBodyOwn = prb != null && !ReferenceEquals(prb, boundRb);
            }

            // ---- (2) THE ACTUAL SWASHPLATE, and (4) the rail, both sampled in
            // FixedUpdate. Disc tilt is the post-filter command through
            // SwashRotor.cs:307's own multiplier: one `cyclicTravel` scales BOTH
            // channels, which is why a single field moved both this pass.
            s.SwashValid = swashValid;
            s.SwashPitch = swashPitch;
            s.SwashRoll = swashRoll;
            s.CyclicTravelValid = rotorConstsValid;
            s.CyclicTravelDeg = cyclicTravelDeg;
            if (swashValid && rotorConstsValid)
            {
                s.DiscTiltPitchDeg = swashPitch * cyclicTravelDeg;
                s.DiscTiltRollDeg = swashRoll * cyclicTravelDeg;
            }
            else s.SwashValid = swashValid && rotorConstsValid;
            s.RailValid = swashValid;
            s.CyclicRailed = railed;
            s.RailDwellSec = railDwell;
            s.RailAxis = railAxis;

            // ================================================================
            // ---- M8b (3). THE BLADE STALL BUDGET.
            //
            // Peak COMMANDED GEOMETRIC blade pitch over one revolution, from
            // the LIVE rate-limited swashplate STATE and the LIVE serialized
            // `cyclicTravel` / `collectiveTravel`, against the LIVE serialized
            // `stallAngle`. Every operand is read off the aircraft; the only
            // literals in the chain are the engine's own structure.
            //
            // ⚠ THE EXCEEDANCE THRESHOLD IS `stallAngle` ITSELF, not a margin
            // somebody chose. There is no owner ruling on an acceptable blade
            // margin, so inventing one and flagging against it would be a
            // threshold with no provenance - the D1b/ shape. `stallAngle` is
            // where the engine's `SmoothStep` starts cutting Cl, which is a
            // physical event, and that is the only defensible flag point.
            // ================================================================
            if (stallConstsValid && rotorConstsValid
                && ReadSwashplateState(out float swP, out float swR, out float swC))
            {
                s.SwashPitchActual = swP;
                s.SwashRollActual = swR;
                s.SwashCollectiveActual = swC;
                s.CyclicAmplitudeDeg = TelemetryModel.CyclicAmplitudeDeg(
                    cyclicTravelDeg, swP, swR);
                s.CollectivePitchDeg = swC * collectiveTravelDeg;
                s.PeakBladePitchDeg = TelemetryModel.PeakBladePitchDeg(
                    cyclicTravelDeg, swP, swR, swC, collectiveTravelDeg);
                s.StallAngleDeg = stallAngleDeg;
                s.BladeMarginDeg = TelemetryModel.BladeStallMarginDeg(
                    s.PeakBladePitchDeg, stallAngleDeg);
                s.BladeStalled = s.BladeMarginDeg < 0f;
                s.BladeValid = true;
            }

            // ---- live mass and pitch inertia, on the PIVOT instrument.
            // ⚠⚠ THE INSTRUMENT IS NAMED BECAUSE IT MATTERS: point masses at
            // part pivots, which is the SAME instrument GoshawkBuild's `S3`
            // family uses for a_roll/a_pitch and the same one the vanilla fleet
            // figures were taken on. Mixing the pivot and collider instruments
            // moves roll by ~1.9x, so the overlay must not quietly use a
            // different one from the build it is validating.
            // ⚠ The mass is summed over DISTINCT rigidbodies, so it is right
            // under either physics LOD - under complex physics `rb.mass` alone
            // is the CORE body, which is reading (1) arriving on the mass axis.
            massKg = 0f; pitchInertia = 0f; massIsAssembly = false;
            try
            {
                var parts = boundAircraft.partLookup;
                if (parts != null)
                {
                    float m = 0f; Vector3 c = Vector3.zero; int distinct = 0;
                    for (int i = 0; i < parts.Count; i++)
                    {
                        var p = parts[i];
                        if (p == null || p.mass <= 0f) continue;
                        c += p.transform.position * p.mass; m += p.mass;
                        if (p.rb != null && !ReferenceEquals(p.rb, boundRb)) distinct++;
                    }
                    if (m > 1f)
                    {
                        c /= m;
                        for (int i = 0; i < parts.Count; i++)
                        {
                            var p = parts[i];
                            if (p == null || p.mass <= 0f) continue;
                            Vector3 r = boundTransform.InverseTransformVector(
                                p.transform.position - c);
                            // I about the body X (pitch) axis: m*(y^2 + z^2),
                            // identical to GoshawkBuild's RollAccelPivot iPi.
                            pitchInertia += p.mass * (r.y * r.y + r.z * r.z);
                        }
                        massKg = m;
                        massIsAssembly = distinct > 0;
                    }
                }
            }
            catch (Exception) { massKg = 0f; }
            if (massKg <= 1f && boundRb != null) { massKg = boundRb.mass; massIsAssembly = false; }

            // ---- (3) PITCH MOMENT, COMMANDED vs ACHIEVED.
            // COMMANDED is the project's own closed form - `T*h + (N/2)*k_beta`
            // per radian of disc tilt (the 9,933 N.m family) -
            // built from LIVE thrust, LIVE hub height and the LIVE flap spring.
            // ACHIEVED is `I * alpha`, a MEASUREMENT: the three disputed
            // authority figures disagree 4.4x and all three are models, so one
            // in-flight reading of the achieved moment collapses the spread.
            // ⚠ No aerodynamic or gyroscopic cross term is included and that is
            // stated rather than hidden - this is the rigid-body moment the
            // solver actually produced about the pitch axis.
            if (boundRotor != null && rotorConstsValid && hubGeomValid
                && swashValid && pitchInertia > 1f)
            {
                try
                {
                    float thrust = boundRotor.GetThrust();
                    float discRad = swashPitch * cyclicTravelDeg * Mathf.Deg2Rad;
                    s.MomentCommandedNm =
                        (thrust * hubAboveCgM + (bladeCount * 0.5f) * flapSpringUp) * discRad;
                    s.MomentAchievedNm = pitchInertia * pitchAccelRadS2;
                    s.PitchInertiaKgM2 = pitchInertia;
                    s.PitchAccelRadS2 = pitchAccelRadS2;
                    s.MomentValid = true;

                    // ---- (5) T/W from LIVE thrust and LIVE mass.
                    if (massKg > 1f)
                    {
                        s.ThrustN = thrust;
                        s.MassKg = massKg;
                        s.TwRatio = thrust / (massKg * 9.81f);
                        s.MassIsAssembly = massIsAssembly;
                        s.TwValid = true;
                    }
                }
                catch (Exception) { s.MomentValid = false; s.TwValid = false; }
            }

            if (constantsValid)
            {
                s.CapsValid = true;
                s.GLimit = gLimit;
                s.MaxAngVelPitchDeg = mavPitchRad * TelemetryModel.Rad2Deg;
                s.MaxAngVelYawDeg = mavYawRad * TelemetryModel.Rad2Deg;
                s.MaxAngVelRollDeg = mavRollRad * TelemetryModel.Rad2Deg;
                s.RollCapDeg = mavRollRad * TelemetryModel.Rad2Deg;

                PitchCapSource binding;
                float capSpeed = isHelo ? spd : Mathf.Max(spd, fbwCornerSpeed * 0.75f);
                s.ActivePitchCapDeg = TelemetryModel.ActivePitchCapDeg(
                    gLimit, mavPitchRad, capSpeed, out binding);
                s.PitchCapBinding = binding;

                if (s.StickValid)
                {
                    if (isHelo)
                    {
                        TelemetryModel.HeloCommandedRatesRad(
                            s.StickPitch, s.StickYaw, s.StickRoll,
                            gLimit, mavPitchRad, mavYawRad, mavRollRad, spd,
                            out float cp, out float cy, out float cr);
                        s.CmdPitch = cp * TelemetryModel.Rad2Deg; s.CmdPitchValid = true;
                        s.CmdYaw = cy * TelemetryModel.Rad2Deg; s.CmdYawValid = true;
                        s.CmdRoll = cr * TelemetryModel.Rad2Deg; s.CmdRollValid = true;
                    }
                    else if (fbwValid)
                    {
                        // Pitch: the engine's OWN accessor, exact, no derivation.
                        s.CmdPitch = fbw.GetTargetPitchAngVel() * TelemetryModel.Rad2Deg;
                        s.CmdPitchValid = true;
                        float q = TelemetryModel.FbwDynPressureRatio(
                            spd, boundAircraft.airDensity, fbwCornerSpeed);
                        s.CmdRoll = TelemetryModel.FbwCommandedRollRad(
                            s.StickRoll, fbwMaxRoll, fbwMaxRollSpeed, q) * TelemetryModel.Rad2Deg;
                        s.CmdRollValid = true;
                        s.CmdYawValid = false;   // FBW yaw is not a rate command. Shown as "--".
                    }
                }
            }
            return true;
        }

        private string SafeName()
        {
            try
            {
                var d = boundAircraft.definition;
                if (d != null && !string.IsNullOrEmpty(d.unitName)) return d.unitName;
            }
            catch (Exception) { }
            return boundAircraft != null ? boundAircraft.name : "UNKNOWN";
        }

        // --------------------------------------------------------------------
        // DRAWING
        // --------------------------------------------------------------------

        private void OnGUI()
        {
            if (!CfgEnabled.Value) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (boundAircraft == null) return;

            float hz = CfgRefreshHz.Value > 0.5f ? CfgRefreshHz.Value : 10f;
            bool rebuilt = false;
            if (Time.unscaledTime - lastBuild > 1f / hz)
            {
                lastBuild = Time.unscaledTime;
                if (Sample(out TelemetrySample s))
                {
                    lines = TelemetryModel.BuildLines(in s);
                    rebuilt = true;
                }
            }
            if (lines.Length == 0) return;

            EnsureStyles();

            // Pixel sizes scale from the 720p baseline that was rendered and read
            // back, so a 1080p capture downscaled to 720p for upload lands on the
            // sizes proven legible rather than on 2/3 of them.
            float k = (Screen.height / BaselineHeight) * Mathf.Max(0.25f, CfgScale.Value);

            // ⚠⚠ MEASUREMENT IS CACHED TO THE REBUILD TIMER, NOT DONE PER FRAME.
            //
            // The previous version allocated `new GUIContent(...)` TWICE PER LINE
            // PER REPAINT and called CalcSize twice per line, regardless of
            // CfgRefreshHz - roughly 30 short-lived allocations every frame. That
            // is GC pressure in the frame path of the one instrument built to be
            // trusted precisely WHEN FRAMES ARE SCARCE, which is self-defeating.
            // (The header's old claim of no per-frame allocation was simply
            // false; it is corrected there too. The peak-hold has always been in
            // FixedUpdate and is unaffected either way - that part was right.)
            //
            // Re-measure only when the STRINGS changed (the rebuild tick) or when
            // the SCALE changed (resolution or CfgScale moved). Everything else
            // reuses the cached GUIContent objects and sizes.
            float pad = Mathf.Max(6f, 10f * k);
            if (rebuilt || contents == null || contents.Length != lines.Length
                || Mathf.Abs(k - measuredAtK) > 1e-4f)
            {
                if (contents == null || contents.Length != lines.Length)
                {
                    contents = new GUIContent[lines.Length];
                    lineSizes = new Vector2[lines.Length];
                    for (int i = 0; i < lines.Length; i++) contents[i] = new GUIContent();
                }
                measuredAtK = k;
                measuredW = 0f;
                measuredH = 0f;
                for (int i = 0; i < lines.Length; i++)
                {
                    contents[i].text = lines[i].Text;
                    var st = StyleFor(lines[i].Size, k, false);
                    Vector2 sz = st.CalcSize(contents[i]);
                    lineSizes[i] = sz;
                    if (sz.x > measuredW) measuredW = sz.x;
                    measuredH += sz.y + 2f * k;
                }
            }
            float w = measuredW, h = measuredH;

            float x, y;
            switch (CfgCorner.Value)
            {
                case 1: x = Screen.width - w - 2f * pad - 12f * k; y = 12f * k; break;   // top-right
                case 2: x = 12f * k; y = Screen.height - h - 2f * pad - 12f * k; break;  // bottom-left
                case 3: x = Screen.width - w - 2f * pad - 12f * k;
                        y = Screen.height - h - 2f * pad - 12f * k; break;               // bottom-right
                default: x = 12f * k; y = 12f * k; break;                                 // top-left
            }

            var box = new Rect(x, y, w + 2f * pad, h + 2f * pad);
            GUI.DrawTexture(box, boxTex);

            float cy = y + pad;
            for (int i = 0; i < lines.Length; i++)
            {
                // Cached size - no GUIContent allocation and no second CalcSize.
                var st = StyleFor(lines[i].Size, k, lines[i].Highlight);
                Vector2 sz = lineSizes[i];
                GUI.Label(new Rect(x + pad, cy, w, sz.y), lines[i].Text, st);
                cy += sz.y + 2f * k;
            }
        }

        // Measurement cache, refreshed on the rebuild tick or a scale change.
        // See the comment in OnGUI: this exists so the draw path allocates
        // nothing per frame, which the previous version claimed and did not do.
        private GUIContent[] contents;
        private Vector2[] lineSizes;
        private float measuredAtK = -1f;
        private float measuredW, measuredH;

        private void EnsureStyles()
        {
            if (stylesReady) return;

            // Opaque, near-black, NOT translucent. A semi-transparent panel is the
            // single most common way a debug overlay becomes unreadable once a video
            // encoder has mixed moving terrain through it.
            boxTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            boxTex.SetPixel(0, 0, new Color(0.02f, 0.02f, 0.03f, 1f));
            boxTex.Apply();
            boxTex.hideFlags = HideFlags.HideAndDontSave;

            styles = new GUIStyle[8];
            stylesReady = true;
        }

        private GUIStyle StyleFor(LineSize size, float k, bool highlight)
        {
            int idx = (int)size * 2 + (highlight ? 1 : 0);
            int px = Mathf.Max(8, Mathf.RoundToInt(BaselinePx[(int)size] * k));
            var st = styles[idx];
            if (st == null)
            {
                st = new GUIStyle();
                // Monospace, and FONT-FIRST: Unity's built-in GUI font is
                // proportional, which would undo every fixed-width guarantee in
                // TelemetryModel. Ask the OS for a mono face by name, in order of
                // how likely it is to be installed.
                Font f = TryFont("Consolas", "Lucida Console", "Courier New", "DejaVu Sans Mono", "Liberation Mono");
                if (f != null) st.font = f;
                st.richText = false;
                st.wordWrap = false;
                st.alignment = TextAnchor.UpperLeft;
                st.normal.textColor = highlight
                    ? new Color(1f, 0.86f, 0.25f, 1f)     // amber: the answer line
                    : new Color(0.92f, 0.96f, 1f, 1f);    // near-white
                styles[idx] = st;
            }
            st.fontSize = px;
            return st;
        }

        private static Font TryFont(params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    var f = Font.CreateDynamicFontFromOSFont(names[i], 22);
                    if (f != null) return f;
                }
                catch (Exception) { }
            }
            return null;
        }
    }
}

#endif // GOSHAWK_TELEMETRY
