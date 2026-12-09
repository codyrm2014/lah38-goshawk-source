// TelemetryModel.cs - the TELEMETRY OVERLAY's arithmetic and its text layout,
// as pure C#.
//
// WHAT THE OWNER ASKED FOR
// ------------------------
//   "i wish i had a way to track my inputs against a video so that we could
//    really get the numbers"
//   "it needs to be onscreen when i record it so that i can show you action vs
//    input"
//   "we could even make it a setting we can toggle on and off if possible. so i
//    can check it against other aircraft."
//
// Same discipline as SalvoOrder.cs and RocketImpact.cs: this file imports
// nothing but System and System.Globalization, so every rule in it executes
// outside the game. A standalone unit test compiles these exact bytes and proves
// the cap formula against the engine, the fixed-width guarantee against a value
// sweep, and the peak-hold against a synthetic roll.
// TelemetryOverlay.cs is the Unity bridge and contains no arithmetic.
//
// ============================================================================
// 1. THE ONE MEASUREMENT THIS EXISTS FOR
// ============================================================================
// Peak achieved BODY ROLL RATE in a full-stick roll at speed.
//
// Two models of the aircraft's control moment disagree by 2.7x - the project's
// own instrument says 1,441 N.m/deg, a blade-element replica says ~3,927, and
// the gap is a `flapDamp` hub term the project's formula omits. Propagated, the
// achievable roll rate sweeps 28-114 deg/s against a SERIALIZED CAP of
// 149 deg/s (`maxAngularVel.z` = 2.6 rad/s).
//
//   - if the achieved peak approaches 149, `maxAngularVel.z` BINDS and is the
//     lever for the owner's turn complaint
//   - if it is 70-90, the cap is INERT and that whole line closes
//
// No amount of further derivation settles that. One flight log line does. So
// the peak is PEAK-HELD (it does not decay), it carries the airspeed it
// happened at, it is quoted as a PERCENTAGE OF THE SERIALIZED CAP so the answer
// is readable without arithmetic, and it is the largest text on screen.
//
// A second peak is held separately for FULL STICK ONLY (|stick| >= 0.95),
// because "peak roll rate in a full-stick roll" is the actual question and a
// peak latched during a half-stick input would answer a different one.
//
// ============================================================================
// 2. THE PITCH CAP IS CLAMPED AND THE ROLL CAP IS NOT - SHOWN LIVE
// ============================================================================
// ⚠ H4: THE TRANSCRIBED METHOD BODY THAT WAS HERE IS DELETED. The
// 2026-11-28 audit called this site "mathematical paraphrase, not literal C#";
// a closer measurement found that was NOT TRUE -- it reproduced compilable
// statements including `Mathf.Clamp(...)` and ILSpy's own rendering of unary
// negation (`0f - num`), which no human writes. Against this project's
// decompilation policy
// that is COPYING, not translating, and it was sitting in shipping source in a
// public repository. The DERIVATION below is ours and is load-bearing, so the
// transcription is deleted and the knowledge is not.
//
// BEHAVIOUR, read out of `HeloControlsFilter.cs:41-42` (citation in policy;
// the statements are not reproduced):
//
//   The filter converts the pilot's three stick axes into a commanded angular
//   velocity by scaling each axis by its own `maxAngularVel` component. It
//   then applies a g-limit to the PITCH AXIS ONLY: pitch is clamped
//   symmetrically to +/- (gLimit * g) / max(airspeed, 10), the standard
//   level-turn load-factor bound omega = n*g/V with a 10 m/s floor on the
//   denominator so the bound does not diverge at the hover. ROLL AND YAW ARE
//   NOT CLAMPED AT ALL. Roll additionally enters with the opposite sign, which
//   is a frame convention and not a limit.
//
// THE MEASUREMENT THAT ESTABLISHED IT, which is the part that matters: the
// table below is computed from OUR serialized `gLimit` and `maxAngularVel`
// against the two shipped helicopters' own values, and the divergence it shows
// is the finding. A clamp applied to one of three axes cannot be inferred from
// a field list; it was read, then PRICED.
//
// ⇒ the available pitch rate SHRINKS WITH SPEED while the available roll rate
// does not, so the roll:pitch authority ratio grows without bound:
//
//                   100km/h  150   200   250   300   350
//   Goshawk pitch cap  80/s   54    40    32    27    23
//           roll  cap 149/s  149   149   149   149   149
//           roll:pitch 1.9x  2.8x  3.7x  4.6x  5.5x  6.4x
//   Chicane roll:pitch 1.5x  1.7x  2.3x  2.8x  3.4x  4.0x
//   Ibis    roll:pitch 1.5x  1.5x  1.7x  2.1x  2.6x  3.0x
//
// We are the most roll-dominant of the three AT EVERY SPEED, and we hand over
// to the g-limiter EARLIEST (101 km/h against 132 and 177) precisely because
// our pitch `maxAngularVel.x` is the highest in the fleet - asking for more
// pitch agility moved the clamp earlier.
//
// The owner's words for the symptom: "sometimes its like your in an f16 and you
// just turned your fly by wire off mid turn". A 5.5:1 roll-to-pitch authority
// ratio entering a fast turn is what that would feel like.
//
// *** So ActivePitchCap() computes the cap THE SAME WAY THE ENGINE DOES and the
// overlay prints it live, next to the achieved pitch rate, with WHICH TERM IS
// BINDING. He watches the number tighten as he accelerates instead of being
// told that it does. ***
//
// ⚠ Nothing here hard-codes gLimit or maxAngularVel. The overlay reads them off
// the live aircraft (see TelemetryOverlay.BindAircraft) so the cap line is
// correct on a Chicane and an Ibis too. The table above is what a unit test
// asserts this formula REPRODUCES - 18 cells and 3 onset speeds -
// which is how we know the formula on screen is the formula that produced the
// finding.
//
// ============================================================================
// 3. WHY THE SPEC'S NAMED ACCESSORS COULD NOT BE USED, STATED OUT LOUD
// ============================================================================
// The overlay's design spec names these and says to "confirm the roll and
// yaw equivalents exist on the same type before building; if only pitch has
// accessors, read the backing fields and SAY SO rather than silently
// reflecting." They were confirmed. The result is worse than the spec assumed:
//
//   ControlsFilter.FlyByWire   - PUBLIC nested class, reachable through the
//     public ControlsFilter.GetFlyByWire(). Exposes GetRawPitch(),
//     GetTargetPitchAngVel(), GetPitchAngVel(), GetPitchTrim(),
//     GetRemapFactor(). *** PITCH ONLY. There is no roll or yaw equivalent. ***
//
//   HeloControlsFilter.HeloFlyByWire - the class that actually runs on every
//     helicopter in the game. PRIVATE nested class, held in the PRIVATE field
//     `heloFlyByWire`, and it has *** NO ACCESSORS OF ANY KIND ***. Not pitch,
//     not roll, not yaw.
//
// And HeloControlsFilter.Filter OVERRIDES ControlsFilter.Filter without calling
// base, so on a helicopter the inherited `flyByWire` is never Filter()ed at
// all: GetPitchAngVel() and GetTargetPitchAngVel() return STALE ZEROS. An
// overlay built on the spec's accessors would have printed 0.0 commanded and
// 0.0 achieved on the owner's own aircraft, in a legible monospace font, and
// looked finished.
//
// So the overlay derives the three commanded rates itself, from the engine's own
// expressions, and it labels its source on screen (CMD line). The inputs to
// those expressions - gLimit, maxAngularVel, directControlFactor,
// maxRollAngularVel - are serialized private fields read ONCE per aircraft by
// reflection at bind time and cached as floats. ⚠ ONCE, not per frame: a
// reflected Vector3 read boxes, and the spec forbids per-frame allocation that
// could move frame timing. They are serialized tuning values that nothing
// writes at runtime, so one read is correct as well as cheap.
//
// ACHIEVED rates need none of that. They are rb.angularVelocity transformed
// into body axes - fully public, no reflection, no accessor - which is also why
// the headline number of this whole exercise is the most trustworthy value on
// the screen.
//
// ============================================================================
// 4. SIGN CONVENTION - DELIBERATELY THE ENGINE'S, NOT THE PILOT'S
// ============================================================================
// Commanded and achieved are printed in the ENGINE's body-axis convention,
// unaltered, because the ENTIRE POINT of the overlay is the gap between those
// two numbers and any sign flip applied to one and not the other manufactures a
// gap that is not there. Unity body axes: +X nose-down, +Y nose-right,
// +Z roll-left.
//
// Peak is an unsigned MAGNITUDE, so the headline cannot be misread.
// Attitude is converted to the pilot convention (+bank right, +pitch nose-up)
// because that is the only form in which it is useful, and the legend line on
// screen says both.

// ============================================================================
// 5. ⚠ THIS WHOLE FILE IS COMPILED OUT OF A RELEASE BUILD
// ============================================================================
// Owner's ruling: "we will not be shipping those readouts in a public build but
// it will be nice for testing."
//
// Not hidden - ABSENT. Everything below, arithmetic included, sits inside
// #if GOSHAWK_TELEMETRY, which is defined ONLY by -p:GoshawkTelemetry=true (see
// LAH38.Goshawk.csproj) and by a standalone unit test. A release assembly
// therefore contains no TelemetryModel, no TelemetryOverlay, no hotkey
// registration and no OnGUI at all, and a release-gate check inspects the built
// artifact's metadata and FAILS if any of those four things is present.
//
// A companion test proves that gate can fail, by building the
// same project WITH the symbol defined and requiring the gate to go red.

#if GOSHAWK_TELEMETRY

using System;
using System.Globalization;

namespace LAH38.Goshawk
{
    /// <summary>Text size band for one overlay line. The renderer maps these to
    /// pixels; a separate legibility check maps them to the SAME pixels, so the
    /// legibility proof is a render of the shipped layout and not a mock-up.</summary>
    public enum LineSize
    {
        /// <summary>Headline. The peak roll rate.</summary>
        Huge = 0,
        /// <summary>The per-axis table and the cap lines.</summary>
        Normal = 1,
        /// <summary>Column headers, regime line.</summary>
        Small = 2,
        /// <summary>Provenance and legend.</summary>
        Tiny = 3,
    }

    public struct TelemetryLine
    {
        public string Text;
        public LineSize Size;
        /// <summary>True for the one line that answers the open question. The
        /// renderer draws it in the highlight colour.</summary>
        public bool Highlight;

        public TelemetryLine(string text, LineSize size, bool highlight = false)
        {
            Text = text;
            Size = size;
            Highlight = highlight;
        }
    }

    /// <summary>Which term is setting the commanded pitch rate right now.</summary>
    public enum PitchCapSource
    {
        /// <summary>maxAngularVel.x is smaller than the g-limit: full commanded
        /// pitch rate is available.</summary>
        MaxAngularVel = 0,
        /// <summary>gLimit * 9.81 / max(speed,10) is smaller: the g-limiter is
        /// clamping, and it tightens as the aircraft accelerates.</summary>
        GLimit = 1,
    }

    /// <summary>Peak-hold for one axis. Latches a magnitude and the airspeed it
    /// occurred at, and NEVER decays - a decaying peak cannot answer "what was
    /// the peak", which is the whole question.</summary>
    public struct PeakHold
    {
        public float Peak;          // deg/s, magnitude
        public float SpeedAtPeak;   // m/s
        public bool Valid;

        /// <summary>
        /// *** The STICK MAGNITUDE at the instant the peak was latched. ***
        ///
        /// Without this the overlay can only divide the peak by the FULL
        /// serialized rate command, which on partial stick divides by a command
        /// that was never given and understates the overshoot - the exact error
        /// that let a full-stick-only study conclude the roll loop was fine.
        /// With it, PEAK/CMD is computable and is the quantity that actually has
        /// a meaning, because `maxAngularVel.z` scales the SETPOINT and clamps
        /// nothing (HeloControlsFilter.cs:42 clamps the pitch component only).
        /// Latched in the same statement as the peak, so the two can never
        /// describe different moments.
        /// </summary>
        public float StickAtPeak;

        /// <summary>Full-stick peak: only latches while the stick is at or beyond
        /// <see cref="FullStickThreshold"/>. "Peak roll rate in a FULL-STICK roll"
        /// is the question; a peak latched at half stick answers a different one.</summary>
        public float FullStickPeak;
        public float FullStickSpeedAtPeak;
        public bool FullStickValid;

        public const float FullStickThreshold = 0.95f;

        public void Observe(float signedRateDegPerSec, float speedMetresPerSec, float stick)
        {
            float mag = signedRateDegPerSec < 0f ? -signedRateDegPerSec : signedRateDegPerSec;
            if (float.IsNaN(mag) || float.IsInfinity(mag)) return;

            float stickMag = stick < 0f ? -stick : stick;

            if (!Valid || mag > Peak)
            {
                Peak = mag;
                SpeedAtPeak = speedMetresPerSec;
                StickAtPeak = stickMag;      // same statement, same instant
                Valid = true;
            }

            if (stickMag >= FullStickThreshold && (!FullStickValid || mag > FullStickPeak))
            {
                FullStickPeak = mag;
                FullStickSpeedAtPeak = speedMetresPerSec;
                FullStickValid = true;
            }
        }

        public void Reset()
        {
            Peak = 0f; SpeedAtPeak = 0f; StickAtPeak = 0f; Valid = false;
            FullStickPeak = 0f; FullStickSpeedAtPeak = 0f; FullStickValid = false;
        }
    }

    /// <summary>One frame of aircraft state, in plain floats. Assembled by
    /// TelemetryOverlay from public accessors plus the once-read serialized
    /// tuning values; consumed here with no Unity types in sight.</summary>
    public struct TelemetrySample
    {
        public string AircraftName;

        // Raw stick, -1..+1, as the player's controller reports it.
        public float StickPitch, StickYaw, StickRoll;
        public bool StickValid;

        // Commanded body rates, deg/s, engine body axes.
        public float CmdPitch, CmdYaw, CmdRoll;
        public bool CmdPitchValid, CmdYawValid, CmdRollValid;

        // Achieved body rates, deg/s, engine body axes. Always valid: public rb.
        public float ActPitch, ActYaw, ActRoll;

        // Peak-hold, magnitudes, deg/s.
        public PeakHold PeakPitch, PeakYaw, PeakRoll;

        // Attitude, pilot convention, degrees.
        public float BankDeg, PitchAttDeg;

        // Caps, deg/s.
        public float ActivePitchCapDeg;
        public float RollCapDeg;
        public bool CapsValid;
        public PitchCapSource PitchCapBinding;
        public float GLimit;
        public float MaxAngVelPitchDeg, MaxAngVelYawDeg, MaxAngVelRollDeg;

        // Regime.
        public float Collective;        // 0..1
        public bool CollectiveValid;
        public float RotorRpmRatio;     // 0..1
        public float RotorRpm;
        public bool RotorValid;
        public float SpeedMetresPerSec; // aircraft.speed - the value the cap divides by
        public float RadarAltMetres;

        // Provenance string for the CMD line: how the commanded rates were obtained.
        public string CommandSource;

        // ================================================================
        // - THE FIVE RUNTIME READINGS THAT SETTLE WHAT MODELLING COULD NOT
        // ================================================================

        // ---- (1) THE DECIDING MEASUREMENT: ledger this fix's closing condition.
        // Is AeroPart.rb the part's OWN rigidbody, or the parent unit's?
        // Both `UnitPart.rb` and `UnitPart.parentUnit` are PUBLIC, so this is a
        // reference-identity comparison and not a reflected guess.
        public bool AeroProbeValid;
        public bool AeroBodyOwn;          // true => OWN rb at its own station
        public int AeroPartRbId;          // instance IDs, so the reading is
        public int UnitRbId;              // auditable rather than just asserted
        public int AeroOwnCount;          // how many parts have their own rb
        public int AeroPartCount;         // of how many inspected
        public string AeroProbeNote;      // which part was probed / why invalid

        // ---- (2) THE ACTUAL SWASHPLATE, as distinct from the stick (K21/K11).
        // Post-filter cyclic command, i.e. what the FBW wrote to the swashplate,
        // and the disc tilt in degrees that `cyclicTravel` turns it into.
        public bool SwashValid;
        public float SwashPitch, SwashRoll;        // -1..+1, post-filter
        public float DiscTiltPitchDeg, DiscTiltRollDeg;
        public bool CyclicTravelValid;
        public float CyclicTravelDeg;

        // ---- (3) PITCH MOMENT, commanded vs achieved, N.m.
        public bool MomentValid;
        public float MomentCommandedNm;   // T*h*sin(disc) + flap-spring reaction
        public float MomentAchievedNm;    // I_pitch * measured angular accel
        public float PitchInertiaKgM2;
        public float PitchAccelRadS2;

        // ---- (4) IS THE CYCLIC RAILED, and for how long.
        public bool RailValid;
        public bool CyclicRailed;         // |post-filter cyclic| at its stop
        public float RailDwellSec;        // how long it has been there
        public char RailAxis;             // 'P', 'R', 'B'(oth) or '-'

        // ---- (5) T/W from LIVE thrust and LIVE mass (retires the 1.70-2.10
        // band, ledger K28).
        public bool TwValid;
        public float ThrustN;
        public float MassKg;
        public float TwRatio;
        public bool MassIsAssembly;       // summed over distinct part rigidbodies

        // ================================================================
        // M8b - THE THREE READINGS THAT CLOSE THE PITCH DIAGNOSIS AND ONE
        // THAT IS A SAFETY FLAG
        // ================================================================

        // ---- (A) ANGLE OF ATTACK and FLIGHT-PATH ANGLE of the airframe.
        //
        // ⚠ PitchAttDeg (above, in the attitude block) is the discriminator.
        // These two exist so it can be CROSS-CHECKED on the tape: in the
        // vertical plane ATT - FPA == AOA, so three numbers that must agree
        // are better than one number that cannot be checked.
        //
        // AOA is the ENGINE'S OWN expression, negated once into the pilot
        // convention: `AeroJob_Math.Execute` computes
        // `alpha = Atan2(v6.y, v6.z)` on the AIR-RELATIVE velocity rotated
        // into the lift frame, and that alpha is NEGATIVE nose-up. Ours is
        // positive nose-up, to match PitchAttDeg and BankDeg, and the legend
        // line says so.
        public bool AoaValid;
        public float AoaDeg;              // + = nose above the relative wind
        public float FlightPathAngleDeg;  // + = climbing
        /// <summary>The wind the AOA read SUBTRACTED, printed as an operand.
        /// `Aircraft.windVelocity` is assigned in one branch of the engine's
        /// update; if that branch does not run for this aircraft the term is
        /// zero and AOA silently becomes ground-relative. Printing the
        /// magnitude is how a reader sees which of the two they are holding,
        /// instead of trusting a comment.</summary>
        public float WindSpeedMps;

        // ---- (B) BLADE STALL MARGIN. *** A SAFETY READOUT, NOT A
        // DIAGNOSTIC. *** `SwashRotor.SetPitch` (SwashRotor.cs:303-310) is
        //   num5 = -cyclicTravel*cos(psi)*P + cyclicTravel*sin(psi)*R
        //          + collective*collectiveTravel
        // and ONE `cyclicTravel` multiplies BOTH channels, so the cyclic
        // amplitude over a revolution is `cyclicTravel * sqrt(P^2+R^2)` -
        // full pitch AND full roll together is sqrt(2) times either alone.
        // The collective offset rides on top of it, and the sum is tested
        // against the LIVE serialized `stallAngle`.
        public bool BladeValid;
        public float SwashPitchActual, SwashRollActual;   // the rate-limited
        public float SwashCollectiveActual;               // swashplate STATE
        public float CyclicAmplitudeDeg;   // cyclicTravel * sqrt(P^2+R^2)
        public float CollectivePitchDeg;   // collective * collectiveTravel
        public float PeakBladePitchDeg;    // |collective| + cyclic amplitude
        public float StallAngleDeg;        // the LIVE serialized stallAngle
        public float BladeMarginDeg;       // stallAngle - peak; < 0 is past it
        public bool BladeStalled;
    }

    public static class TelemetryModel
    {
        /// <summary>The engine's own literal (ControlsFilter.cs / HeloControlsFilter.cs
        /// both use 57.29578f). Matched exactly so our printed degrees cannot
        /// disagree with the engine's radians by a rounding artefact.</summary>
        public const float Rad2Deg = 57.29578f;

        /// <summary>HeloControlsFilter.cs:41 - the literal 9.81f, and the literal
        /// 10f speed floor. Named rather than inlined so the test can assert the
        /// floor exists.</summary>
        public const float G = 9.81f;
        public const float SpeedFloor = 10f;

        // --------------------------------------------------------------------
        // THE CAP
        // --------------------------------------------------------------------

        /// <summary>The g-limited pitch rate ceiling, rad/s.
        /// HeloControlsFilter.cs:41 verbatim: gLimit * 9.81f / Mathf.Max(speed, 10f).
        /// ⚠ The Mathf.Max(speed, 10f) floor is load-bearing: without it the cap
        /// goes to infinity in the hover and the whole line becomes nonsense.</summary>
        public static float GLimitPitchRateRad(float gLimit, float speedMetresPerSec)
        {
            float s = speedMetresPerSec > SpeedFloor ? speedMetresPerSec : SpeedFloor;
            return gLimit * G / s;
        }

        /// <summary>The ACTIVE commanded-pitch-rate ceiling in deg/s, and which term
        /// sets it.
        ///
        /// The engine writes Mathf.Clamp(inputs.pitch * maxAngularVel.x, -num, num),
        /// so at full stick the commanded rate is min(maxAngularVel.x, num) and the
        /// smaller of the two IS the aircraft's available pitch rate. Printing only
        /// `num` would overstate the cap below the onset speed; printing only
        /// maxAngularVel.x would hide the entire finding.</summary>
        public static float ActivePitchCapDeg(float gLimit, float maxAngVelPitchRad,
                                              float speedMetresPerSec, out PitchCapSource binding)
        {
            float gcap = GLimitPitchRateRad(gLimit, speedMetresPerSec);
            if (gcap < maxAngVelPitchRad)
            {
                binding = PitchCapSource.GLimit;
                return gcap * Rad2Deg;
            }
            binding = PitchCapSource.MaxAngularVel;
            return maxAngVelPitchRad * Rad2Deg;
        }

        /// <summary>The speed, m/s, at or above which the g-limiter starts to bind.
        /// gLimit*9.81/maxAngularVel.x. Measured: Goshawk 28.0 m/s (101 km/h),
        /// Chicane 36.8 (132), Ibis 49.1 (177).</summary>
        public static float GLimitOnsetSpeed(float gLimit, float maxAngVelPitchRad)
        {
            if (maxAngVelPitchRad <= 0f) return float.PositiveInfinity;
            return gLimit * G / maxAngVelPitchRad;
        }

        /// <summary>Roll:pitch authority ratio at this speed - the single number that
        /// the three-aircraft table above is made of.</summary>
        public static float RollPitchRatio(float rollCapDeg, float activePitchCapDeg)
        {
            if (activePitchCapDeg <= 0f) return float.NaN;
            return rollCapDeg / activePitchCapDeg;
        }

        // --------------------------------------------------------------------
        // THE COMMANDED RATES
        // --------------------------------------------------------------------

        /// <summary>HeloControlsFilter.cs:42, all three components, in rad/s and in
        /// the engine's body-axis signs. The pitch component is clamped; yaw and
        /// roll are not, which is the asymmetry the overlay exists to display.</summary>
        public static void HeloCommandedRatesRad(float stickPitch, float stickYaw, float stickRoll,
                                                 float gLimit,
                                                 float mavPitchRad, float mavYawRad, float mavRollRad,
                                                 float speedMetresPerSec,
                                                 out float cmdPitch, out float cmdYaw, out float cmdRoll)
        {
            float num = GLimitPitchRateRad(gLimit, speedMetresPerSec);
            float p = stickPitch * mavPitchRad;
            cmdPitch = p < -num ? -num : (p > num ? num : p);   // Mathf.Clamp(p, -num, num)
            cmdYaw = stickYaw * mavYawRad;
            cmdRoll = (0f - stickRoll) * mavRollRad;
        }

        /// <summary>ControlsFilter.FlyByWire's commanded ROLL rate, rad/s
        /// (ControlsFilter.cs:287). Needed for the fixed-wing comparison the owner
        /// asked for. `num2` is the engine's normalised dynamic-pressure ratio
        /// speed^2 * rho / (cornerSpeed^2 * 1.225).
        /// ⚠ The engine compares that RATIO against `maxRollSpeed`, which is
        /// serialized as a SPEED (300). That mismatch is the engine's, not ours; we
        /// reproduce it rather than "fix" it, or the printed command stops being
        /// what the aircraft was told to do.</summary>
        public static float FbwCommandedRollRad(float stickRoll, float maxRollAngularVelRad,
                                                float maxRollSpeed, float dynPressureRatio)
        {
            float k = dynPressureRatio / maxRollSpeed;
            if (k < 0.5f) k = 0.5f; else if (k > 1f) k = 1f;    // Mathf.Clamp(.., 0.5f, 1f)
            return (0f - stickRoll) * maxRollAngularVelRad * k;
        }

        /// <summary>ControlsFilter.cs:227 - the normalised dynamic pressure ratio the
        /// fixed-wing filter keys everything off.</summary>
        public static float FbwDynPressureRatio(float speed, float airDensity, float cornerSpeed)
        {
            float denom = cornerSpeed * cornerSpeed * 1.225f;
            if (denom <= 0f) return 0f;
            return speed * speed * airDensity / denom;
        }

        // --------------------------------------------------------------------
        // M8b. ANGLE OF ATTACK, FLIGHT-PATH ANGLE, AND THE BLADE STALL BUDGET
        // --------------------------------------------------------------------

        /// <summary>Airframe angle of attack, degrees, POSITIVE NOSE-UP.
        ///
        /// ⚠ THIS IS THE ENGINE'S OWN EXPRESSION WITH ONE STATED SIGN FLIP, NOT
        /// AN INVENTED CONVENTION. `AeroJob_Math.Execute` computes
        /// `alpha = Mathf.Atan2(vector6.y, vector6.z)` where `vector6` is the
        /// AIR-RELATIVE velocity (`fields.velocity - CalcWind(...)`) rotated into
        /// the part's lift frame. That alpha is NEGATIVE for a conventional
        /// nose-up incidence, because +y in the lift frame is up and a nose-up
        /// aircraft meets the air from below. We negate once, so AOA reads
        /// positive nose-up like `PitchAttDeg` and `BankDeg` and the identity
        /// `ATT - FPA = AOA` holds with the signs the pilot expects. The legend
        /// line on screen states both.
        ///
        /// ⚠ The FRAME is the aircraft ROOT transform, and that is a MEASURED
        /// choice rather than an assumed one: resolving all seven Goshawk
        /// lifting surfaces through their transform chains confirms each one
        /// at IDENTITY rotation / 0.000 deg incidence, so the root frame IS this airframe's aerodynamic reference
        /// frame. There is no separate fuselage reference line to invent.</summary>
        public static float AngleOfAttackDeg(float vLocalY, float vLocalZ)
        {
            if (vLocalY == 0f && vLocalZ == 0f) return 0f;
            return -(float)Math.Atan2(vLocalY, vLocalZ) * Rad2Deg;
        }

        /// <summary>Flight-path angle, degrees, POSITIVE CLIMBING. Pure
        /// kinematics on the air-relative velocity - no convention to choose
        /// and nothing serialized in it, which is why it is the honest
        /// cross-check on AOA rather than a second derivation of it.</summary>
        public static float FlightPathAngleDeg(float vAirY, float vAirMagnitude)
        {
            if (vAirMagnitude <= 1e-4f) return 0f;
            float s = vAirY / vAirMagnitude;
            if (s > 1f) s = 1f; else if (s < -1f) s = -1f;
            return (float)Math.Asin(s) * Rad2Deg;
        }

        /// <summary>*** THE SHARED BUDGET PITCH AND ROLL ACTUALLY COMPETE FOR. ***
        ///
        /// `SwashRotor.SetPitch` (SwashRotor.cs:303-310):
        ///
        ///     num  = Dot(hinge.forward,  swashPlate.forward)
        ///     num2 = Dot(hinge.forward, -swashPlate.right)
        ///     num5 = num*P*(-cyclicTravel) + num2*R*(+cyclicTravel)
        ///            + collective*collectiveTravel
        ///     span.localEulerAngles.z = num5 * directionMult
        ///
        /// `hinge.forward` sweeps azimuth as the rotor turns and
        /// (`swashPlate.forward`, `-swashPlate.right`) is an orthonormal pair, so
        /// (num, num2) traces the unit circle and the 1/rev term is
        /// `cyclicTravel * sqrt(P^2 + R^2) * cos(psi - delta)`.
        ///
        /// ⚠⚠ ONE `cyclicTravel` MULTIPLIES BOTH CHANNELS. The per-axis clamps
        /// at `RotorShaft.cs:507-510` and `HeloControlsFilter.cs:60-62` are
        /// genuinely independent - there is no `ClampMagnitude` anywhere - so
        /// railing pitch costs the roll axis no TRAVEL. What it costs is BLADE
        /// ANGLE: full pitch and full roll together is sqrt(2) = 1.414 times the
        /// amplitude of either alone.</summary>
        public static float CyclicAmplitudeDeg(float cyclicTravelDeg, float swashPitch, float swashRoll)
        {
            float m = (float)Math.Sqrt((double)swashPitch * swashPitch
                                     + (double)swashRoll * swashRoll);
            return Math.Abs(cyclicTravelDeg) * m;
        }

        /// <summary>Peak COMMANDED GEOMETRIC blade pitch over one revolution,
        /// degrees: `|collective*collectiveTravel| + cyclicTravel*sqrt(P^2+R^2)`.
        ///
        /// The engine's own stall test is `Mathf.Abs(angleOfAttack) > stallAngle`
        /// (SwashRotor.cs:320), so the governing quantity is the larger
        /// MAGNITUDE of the two extremes `C + A` and `C - A`, which is
        /// `|C| + A`.
        ///
        /// ⚠⚠ STATED PLAINLY BECAUSE IT IS THE LIMIT OF THIS READOUT: the engine
        /// stalls on the ELEMENT'S AERODYNAMIC angle of attack, which is this
        /// geometric pitch MINUS the inflow angle and MINUS `washout` at the
        /// inboard stations. Inflow subtracts (the blade meets its own downwash
        /// from above), so the geometric peak is an UPPER bound and the flag
        /// fires slightly BEFORE the true stall - the conservative direction for
        /// a warning, and the only direction a safety readout may err in. It is
        /// labelled GEOM on screen and the two operands are printed beside it so
        /// nobody has to take the sum on trust.</summary>
        public static float PeakBladePitchDeg(float cyclicTravelDeg, float swashPitch, float swashRoll,
                                              float collective, float collectiveTravelDeg)
        {
            float coll = collective * collectiveTravelDeg;
            if (coll < 0f) coll = -coll;
            return coll + CyclicAmplitudeDeg(cyclicTravelDeg, swashPitch, swashRoll);
        }

        /// <summary>Blade stall margin, degrees. Positive is margin remaining;
        /// NEGATIVE means the commanded blade angle is past the LIVE serialized
        /// `stallAngle` and `SwashRotor.cs:320-325`'s post-stall `SmoothStep` is
        /// REDUCING Cl - i.e. the pilot is losing authority on both axes at once
        /// rather than running out of travel on either.
        ///
        /// ⚠ The threshold is the aircraft's own `stallAngle`, passed in from a
        /// live reflected read, NEVER a literal 13. A hard-coded threshold is how
        /// an instrument stops tracking the thing it measures, and it would also
        /// make this readout wrong on the Chicane and the Ibis - which the owner
        /// explicitly flies it against.</summary>
        public static float BladeStallMarginDeg(float peakBladePitchDeg, float stallAngleDeg)
            => stallAngleDeg - peakBladePitchDeg;

        // --------------------------------------------------------------------
        // FIXED-WIDTH FORMATTING
        // --------------------------------------------------------------------
        //
        // "Fixed decimal places - a number that changes width is unreadable in
        // motion" (spec 4). PadLeft alone is not enough: right-aligned
        // "  9.9" -> " 10.0" moves every digit one column left between frames,
        // which is exactly the jitter a vision model reading a compressed frame
        // cannot cope with. So integer digits are ZERO-PADDED too and every
        // numeric field is byte-for-byte the same width and the same column
        // positions on every frame, for every value.
        //
        // ⚠ CultureInfo.InvariantCulture, explicitly. A German locale renders
        // "084,3" and a locale with a digit-group separator can change the
        // field's LENGTH, which would silently defeat the entire fixed-width
        // design on somebody else's machine.

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Signed rate or angle: sign + 3 integer digits + 1 decimal, 6
        /// chars, always. Clamped to +-999.9 so the width can never grow.</summary>
        public static string Rate(float v, bool valid = true)
        {
            if (!valid) return "  --  ";
            if (float.IsNaN(v) || float.IsInfinity(v)) return " nan  ";
            if (v > 999.9f) v = 999.9f; else if (v < -999.9f) v = -999.9f;
            return v.ToString("+000.0;-000.0;+000.0", Inv);
        }

        /// <summary>Unsigned magnitude: 3 integer digits + 1 decimal, 5 chars.</summary>
        public static string Mag(float v, bool valid = true)
        {
            if (!valid) return " --- ";
            if (float.IsNaN(v) || float.IsInfinity(v)) return " nan ";
            if (v < 0f) v = -v;
            if (v > 999.9f) v = 999.9f;
            return v.ToString("000.0", Inv);
        }

        /// <summary>Stick position: sign + 1 integer digit + 2 decimals, 5 chars.</summary>
        public static string Stick(float v, bool valid = true)
        {
            if (!valid) return " --- ";
            if (float.IsNaN(v) || float.IsInfinity(v)) return " nan ";
            if (v > 9.99f) v = 9.99f; else if (v < -9.99f) v = -9.99f;
            return v.ToString("+0.00;-0.00;+0.00", Inv);
        }

        /// <summary>Unsigned integer field, zero-padded to <paramref name="digits"/>.</summary>
        public static string Int(float v, int digits, bool valid = true)
        {
            if (!valid || float.IsNaN(v) || float.IsInfinity(v)) return new string('-', digits);
            if (v < 0f) v = 0f;
            double r = Math.Floor(v + 0.5);
            double max = Math.Pow(10, digits) - 1;
            if (r > max) r = max;
            return ((long)r).ToString(Inv).PadLeft(digits, '0');
        }

        /// <summary>. Signed moment in N.m: sign + 6 integer digits, 7 chars.
        /// No decimal - a newton-metre is already finer than this measurement's
        /// error bar, and a decimal here would imply a precision the instrument
        /// does not have. Clamped to +-999,999 so the width can never grow.</summary>
        public static string Nm(float v, bool valid = true)
        {
            if (!valid) return "   --  ";
            if (float.IsNaN(v) || float.IsInfinity(v)) return "  nan  ";
            if (v > 999999f) v = 999999f; else if (v < -999999f) v = -999999f;
            return v.ToString("+000000;-000000;+000000", Inv);
        }

        /// <summary>. A Unity instance ID, signed, 7 integer digits, 8 chars.
        /// Printed so the AEROBODY verdict can be AUDITED off the tape rather
        /// than taken on trust: two different IDs is the whole finding.</summary>
        public static string Id(int v, bool valid = true)
        {
            if (!valid) return "   --   ";
            long l = v;
            if (l > 9999999L) l = 9999999L; else if (l < -9999999L) l = -9999999L;
            return l.ToString("+0000000;-0000000;+0000000", Inv);
        }

        /// <summary>Ratio with 2 decimals, 5 chars ("05.52").</summary>
        public static string Ratio(float v, bool valid = true)
        {
            if (!valid || float.IsNaN(v) || float.IsInfinity(v)) return "--.--";
            if (v < 0f) v = 0f;
            if (v > 99.99f) v = 99.99f;
            return v.ToString("00.00", Inv);
        }

        // --------------------------------------------------------------------
        // THE LAYOUT
        // --------------------------------------------------------------------

        /// <summary>Width, in characters, of the fixed table. Every table row and the
        /// column header are exactly this long; a unit test asserts it over
        /// a value sweep.</summary>
        public const int TableWidth = 45;

        /// <summary>
        /// *** The PEAK/CMD ratio above which the overlay SHOUTS. ***
        ///
        /// ⚠ The ratio, not percent-of-cap. `maxAngularVel.z` scales the
        /// SETPOINT and clamps nothing - HeloControlsFilter.cs:42 clamps only
        /// the pitch component, and no code anywhere limits the achieved body
        /// rate - so "exceeded the cap" would name a limiter the engine does not
        /// have. What 178.9 deg/s against a commanded 149.0 actually is, is
        /// OVERSHOOT, and on partial stick percent-of-cap divides by a command
        /// that was never given and hides it.
        ///
        /// A loop that tracks exactly reaches 100 %, so a bare "> 100" would
        /// flag every clean roll. 105 leaves ~1 point for the capture transient,
        /// ~1 for this field's integer rounding and three of margin. The shipped
        /// defect measures 132 % and the fix 100 %, so it discriminates them -
        /// the only thing that makes a threshold worth printing. Mirrors
        /// RollOvershootBound in GoshawkBuild.cs: the build gate and the cockpit
        /// instrument answer the same question with the same number.
        /// </summary>
        public const float RollOvershootPercent = 105f;

        /// <summary>⚠⚠ THE FIRST COLUMN IS RELABELLED `RAW` AND THAT IS A
        /// CORRECTION, NOT COSMETICS. Ledger K21: every frame-by-frame reading
        /// taken in two days assumed this column was the cyclic. It is the raw
        /// Rewired axis, and the FBW overwrites `inputs.pitch/roll/yaw` in place
        /// before the swashplate ever sees them. The post-filter command is now
        /// on its own `SWASH` line and the two can no longer be confused.
        /// ⚠ Width-preserving: 10 spaces + "RAW" lands the column end on the
        /// same index "STICK" did, so TableWidth and every row offset are
        /// unchanged and T7 still holds.
        ///
        /// ⚠⚠ M8b: THE LAST COLUMN IS RELABELLED `ANGLE`, AND THAT IS ALSO A
        /// CORRECTION. It was `ATT`, and it held BANK on the ROLL row and PITCH
        /// ATTITUDE on the PITCH row - two differently-named quantities under
        /// one three-letter label, in a table whose other four columns are all
        /// RATES. **The pitch attitude that two full analysis passes called
        /// "the one column that is not on the tape" has been on the tape since
        /// `551c64a`, in this column, and nobody could find it.** That is a
        /// LEGIBILITY defect with the cost of a measurement defect, and the
        /// token collision is removed rather than argued about: the column is
        /// `ANGLE`, the pitch attitude also gets its own labelled line, and the
        /// legend states which row means what.
        /// ⚠ Width-preserving again: 3 spaces + "ANGLE" ends on index 45,
        /// exactly where "ATT" did, so TableWidth is untouched.</summary>
        public const string ColumnHeader = "          RAW     CMD     ACT    PEAK   ANGLE";

        /// <summary>Build the exact lines the overlay draws. No Unity, no allocation
        /// beyond the strings themselves, and the SAME function feeds the
        /// legibility render - so what is proven readable is what ships.</summary>
        public static TelemetryLine[] BuildLines(in TelemetrySample s)
        {
            // 16, not 13: this fix adds the PEAK/CMD line plus a CONDITIONAL
            // overshoot warning, and an out-of-range write is how a safety flag
            // takes the whole overlay down instead of reporting a defect.
            // Array.Resize at the end trims the unused slot when the flag is
            // not firing.
            // ⚠ 16 -> 28. Ten new lines (the five runtime readings, three of
            // them carrying a Tiny evidence/legend line) plus the existing
            // conditional overshoot warning. An out-of-range write is how a
            // safety flag takes the whole overlay down instead of reporting a
            // defect, so the array is sized for the maximum and Array.Resize at
            // the end trims whatever the conditional did not use.
            var lines = new TelemetryLine[36];
            int n = 0;

            string name = s.AircraftName ?? "UNKNOWN";
            if (name.Length > 24) name = name.Substring(0, 24);
            lines[n++] = new TelemetryLine("TELEMETRY  " + name.ToUpperInvariant(), LineSize.Small);

            // ---- the headline: the one measurement this tool exists for ----
            // Unsigned magnitude, peak-held, with the speed it happened at and the
            // percentage of the serialized cap, so the open question is answered by
            // reading and not by dividing.
            bool haveRollPeak = s.PeakRoll.FullStickValid || s.PeakRoll.Valid;
            float peak = s.PeakRoll.FullStickValid ? s.PeakRoll.FullStickPeak : s.PeakRoll.Peak;
            float peakSpd = s.PeakRoll.FullStickValid ? s.PeakRoll.FullStickSpeedAtPeak : s.PeakRoll.SpeedAtPeak;
            string stickTag = s.PeakRoll.FullStickValid ? "FULL" : "PART";

            lines[n++] = new TelemetryLine(
                "PEAK ROLL " + Mag(peak, haveRollPeak) + " /s", LineSize.Huge, true);

            float pctOfCap = (s.CapsValid && s.RollCapDeg > 0f) ? 100f * peak / s.RollCapDeg : float.NaN;
            // *** THE OWNER'S ACCEPTANCE TEST, ON HIS OWN INSTRUMENT. ***
            // He flew a Chicane and the Goshawk back to back and read 40 % of cap
            // against 120 %. 120 % means the rate loop did not hold the airframe,
            // because maxAngularVel is the rate the fly-by-wire COMMANDS - that is
            // "sometimes its like your in an f16 and you just turned your fly by
            // wire off mid turn". pFactor.z 2.5 -> 0.40 is the fix.
            //
            // The flag LATCHES for free: PeakHold never decays and the ROLL cap is
            // a constant (maxAngularVel.z, with no speed schedule - the g-limiter
            // touches pitch only), so a percentage computed from a latched peak
            // over a fixed cap is itself latched. He does not have to catch the
            // moment; one screenshot at the end of the sortie answers it.
            //
            // ⚠ ROLL ONLY, DELIBERATELY. The PITCH cap is gLimit*9.81/speed and
            // therefore moves continuously, so a latched pitch peak over a
            // momentary pitch cap is a ratio of two things that never coexisted.
            // Flagging it would be a number that looks measured and is not.
            // *** PEAK/CMD IS THE ACCEPTANCE TEST. *** The rate actually
            // commanded at the instant of the peak is stickAtPeak * the rate
            // command, so this is peak achieved / commanded - the overshoot
            // ratio. Percent-of-cap is still shown beside it because it is the
            // headline he already knows, but the FLAG fires on the ratio.
            float stickAtPeak = s.PeakRoll.FullStickValid
                ? 1f : s.PeakRoll.StickAtPeak;
            float cmdAtPeak = s.CapsValid ? stickAtPeak * s.RollCapDeg : 0f;
            bool haveRatio = haveRollPeak && s.CapsValid && cmdAtPeak > 1f;
            float peakOverCmd = haveRatio ? 100f * peak / cmdAtPeak : float.NaN;
            bool rollOvershoot = haveRatio && peakOverCmd > RollOvershootPercent;

            lines[n++] = new TelemetryLine(
                "AT " + Int(peakSpd, 3, haveRollPeak) + " m/s  STICK " + stickTag +
                "  CAP " + Mag(s.RollCapDeg, s.CapsValid) +
                "  " + Int(pctOfCap, 3, haveRollPeak && s.CapsValid) + "%",
                LineSize.Normal, true);
            lines[n++] = new TelemetryLine(
                "PEAK/CMD " + Int(peakOverCmd, 3, haveRatio) + "%  CMD AT PEAK " +
                Mag(cmdAtPeak, haveRatio) + " /s  STK " + Stick(stickAtPeak, haveRatio),
                LineSize.Normal, rollOvershoot);
            if (rollOvershoot)
                lines[n++] = new TelemetryLine(
                    "*** ROLL OVERSHOT ITS COMMANDED RATE ***", LineSize.Normal, true);

            // ---- per-axis: commanded and achieved SIDE BY SIDE ----
            lines[n++] = new TelemetryLine(ColumnHeader, LineSize.Small);
            lines[n++] = new TelemetryLine(Row("ROLL   ", s.StickRoll, s.StickValid,
                                               s.CmdRoll, s.CmdRollValid, s.ActRoll,
                                               s.PeakRoll.Peak, s.PeakRoll.Valid,
                                               s.BankDeg, true), LineSize.Normal);
            lines[n++] = new TelemetryLine(Row("PITCH  ", s.StickPitch, s.StickValid,
                                               s.CmdPitch, s.CmdPitchValid, s.ActPitch,
                                               s.PeakPitch.Peak, s.PeakPitch.Valid,
                                               s.PitchAttDeg, true), LineSize.Normal);
            lines[n++] = new TelemetryLine(Row("YAW    ", s.StickYaw, s.StickValid,
                                               s.CmdYaw, s.CmdYawValid, s.ActYaw,
                                               s.PeakYaw.Peak, s.PeakYaw.Valid,
                                               0f, false), LineSize.Normal);

            // ================================================================
            // ---- M8b (1). *** PITCH ATTITUDE, ON ITS OWN LABELLED LINE. ***
            //
            // ⚠⚠ TWO THINGS ARE TRUE AT ONCE AND BOTH MATTER.
            //
            // (1) THE NUMBER WAS ALREADY HERE. `s.PitchAttDeg` has been sampled
            //     and printed since `551c64a` - in the rate table's
            //     `ATT` column, on the PITCH row.
            //     A prior calibration pass's own notes each state that
            //     the trim attitude "is not on the tape" and name printing it
            //     as the one measurement that closes the whole census. It WAS
            //     on the tape. A six-character field at the end of a row whose
            //     other four columns are all RATES, under a label that means
            //     BANK one line above, is a number nobody can find - and two
            //     full analysis passes did not find it. The fix is therefore a
            //     LABEL, which is why this line exists and why the column is
            //     now `ANGLE` instead of `ATT`.
            //
            // (2) IT IS ALSO AN INSTRUMENT THE PILOT DOES NOT OTHERWISE HAVE.
            //     The owner has said repeatedly that the cockpit has no
            //     attitude indicator. So this is not only the discriminator
            //     between H-A (+3.4 to +3.8 deg nose-up) and H-B (-4.4 to -9.2
            //     deg nose-down), which differ by 7.8-12.7 deg and prescribe
            //     OPPOSITE signs on the same corrective change - it is a usable
            //     flight instrument. It goes in the upper third of the panel,
            //     at Normal size, highlighted.
            //
            // ⚠ NOSE-UP POSITIVE, relative to the HORIZON, read off the
            // aircraft ROOT transform's WORLD forward vector
            // (`Asin(transform.forward.y)`) - not a parent-relative local Euler
            // angle and not a part-local angle. See TelemetryOverlay.Sample.
            //
            // ⚠ BANK is repeated here beside it. It is in the ANGLE column too,
            // and that duplication is deliberate: an attitude line that gives
            // pitch without bank is unreadable as an attitude instrument,
            // because a 12 deg nose-up reading means something different at 60
            // deg of bank.
            // ================================================================
            lines[n++] = new TelemetryLine(
                "PITCH ATT " + Rate(s.PitchAttDeg) + " deg  BANK " + Rate(s.BankDeg),
                LineSize.Normal, true);
            lines[n++] = new TelemetryLine(
                "AOA " + Rate(s.AoaDeg, s.AoaValid) +
                "  FPA " + Rate(s.FlightPathAngleDeg, s.AoaValid) +
                "  W " + Mag(s.WindSpeedMps, s.AoaValid),
                LineSize.Normal);
            lines[n++] = new TelemetryLine(
                "  ^ nose-up+ | ATT-FPA=AOA | W=wind m/s removed",
                LineSize.Tiny);

            // ---- the live pitch cap, and which term is binding ----
            string binding = s.PitchCapBinding == PitchCapSource.GLimit ? "G-LIM" : "MAXAV";
            lines[n++] = new TelemetryLine(
                "PITCH CAP " + Mag(s.ActivePitchCapDeg, s.CapsValid) + " /s <" + binding + ">" +
                "   gL " + Ratio(s.GLimit, s.CapsValid), LineSize.Normal,
                s.PitchCapBinding == PitchCapSource.GLimit);
            lines[n++] = new TelemetryLine(
                "ROLL  CAP " + Mag(s.RollCapDeg, s.CapsValid) + " /s <MAXAV>" +
                "   R:P " + Ratio(RollPitchRatio(s.RollCapDeg, s.ActivePitchCapDeg), s.CapsValid),
                LineSize.Normal);

            // ---- regime ----
            lines[n++] = new TelemetryLine(
                "SPD " + Int(s.SpeedMetresPerSec, 3) + " m/s " + Int(s.SpeedMetresPerSec * 3.6f, 3) +
                " kph  ALT " + Int(s.RadarAltMetres, 5) + " m", LineSize.Normal);
            lines[n++] = new TelemetryLine(
                "COLL " + Stick(s.Collective, s.CollectiveValid) +
                "  RPM " + Int(s.RotorRpmRatio * 100f, 3, s.RotorValid) + "% " +
                Int(s.RotorRpm, 4, s.RotorValid), LineSize.Normal);

            // ================================================================
            // ----. THE FIVE RUNTIME READINGS. ----
            //
            // ⚠⚠ ONE SORTIE WITH THIS BLOCK SETTLES WHAT A DAY OF MODELLING
            // COULD NOT. Two expert agents reached OPPOSITE conclusions from the
            // same decompile, and no build-time analysis can settle it -
            // it needs a runtime read. These are
            // those reads.
            //
            // ⚠ READ-ONLY, and that is structural rather than promised: every
            // value below arrives in this struct already computed by
            // TelemetryOverlay from PUBLIC accessors. This file imports only
            // System and System.Globalization, so it cannot write a field, call
            // a setter or install a patch even by accident.
            //
            // ⚠ The lines are UNCONDITIONAL - all five print on every frame,
            // including when invalid, where they print dashes. The owner reads
            // this tape in flight and a line that appears and disappears moves
            // every line below it; a dash is information and a moving layout is
            // not.
            // ================================================================

            // ---- (1) THE DECIDING MEASUREMENT. ledger this fix's closing condition,
            // and it decides WHICH OF TWO EXPERT AGENTS IS RIGHT:
            //   OWN    -> sauron is right. trashman's zero-moment finding and
            //             his whole centerOfLift fix are retracted.
            //   SHARED -> trashman is right. E65/E66/W1/K3/S22 must ALL be
            //             retracted together.
            // Printed as a plain verdict because a reader must not have to
            // derive it, and with both instance IDs because a verdict without
            // its evidence is the thing this project keeps getting burned by.
            string aeroVerdict = !s.AeroProbeValid ? "NO READ"
                               : (s.AeroBodyOwn ? "OWN   " : "SHARED");
            lines[n++] = new TelemetryLine(
                "AEROBODY " + aeroVerdict + "  " +
                Int(s.AeroOwnCount, 2, s.AeroProbeValid) + "/" +
                Int(s.AeroPartCount, 2, s.AeroProbeValid) + " own-rb",
                LineSize.Normal, true);
            lines[n++] = new TelemetryLine(
                "  rb part " + Id(s.AeroPartRbId, s.AeroProbeValid) +
                "  unit " + Id(s.UnitRbId, s.AeroProbeValid),
                LineSize.Tiny);

            // ---- (2) THE ACTUAL SWASHPLATE ANGLE, not the stick.
            // `TelemetryOverlay.cs` prints the raw Rewired axis in the table
            // above and EVERYONE INCLUDING THE OWNER HAS BEEN MISREADING IT ALL
            // DAY (ledger K21/K11). This is the post-filter command the FBW
            // actually wrote, and the disc tilt in degrees it becomes.
            lines[n++] = new TelemetryLine(
                "SWASH(CMD) P " + Stick(s.SwashPitch, s.SwashValid) +
                "  R " + Stick(s.SwashRoll, s.SwashValid),
                LineSize.Normal);
            // ⚠⚠ M8b (4). *** RELABELLED: THIS WAS `DISC TILT` AND THAT WAS
            // WRONG. *** It is `swashPitch * cyclicTravel`, which per
            // `SwashRotor.cs:303-310` is the BLADE FEATHERING AMPLITUDE written
            // to `span.localEulerAngles.z`. The DISC's tilt is the FLAP
            // RESPONSE to that feathering, attenuated by `flapSpringUp`,
            // `flapDamp` and `momentOfInertia` at `SwashRotor.cs:368-376`, and
            // it is NOT this number. Found and confirmed by a prior
            // calibration pass; fixed here.
            //
            // This project lost two days to the `STICK` column meaning
            // something other than its label (ledger K21). A second
            // mislabelled instrument on the same tape is not a cosmetic debt.
            // ⚠ The `P `/`R ` columns stay on the same indices as the
            // SWASH(CMD) line above ("FEATHER    P " and "SWASH(CMD) P " are
            // both 13 characters), so the two lines still read as a pair.
            lines[n++] = new TelemetryLine(
                "FEATHER    P " + Rate(s.DiscTiltPitchDeg, s.SwashValid) +
                " R " + Rate(s.DiscTiltRollDeg, s.SwashValid) + " deg",
                LineSize.Normal);
            lines[n++] = new TelemetryLine(
                "  ^ SWASH is the CYCLIC. 'RAW' col above is the STICK.",
                LineSize.Tiny);
            lines[n++] = new TelemetryLine(
                "  ^ FEATHER = blade feather amp, NOT disc flap (SR:307)",
                LineSize.Tiny);

            // ================================================================
            // ---- M8b (3). *** BLADE STALL MARGIN. A SAFETY READOUT. ***
            //
            // ⚠⚠ THIS IS NOT A DIAGNOSTIC LINE AND IT IS NOT HERE FOR THE
            // CENSUS. It tells the pilot the difference between RUNNING OUT OF
            // AUTHORITY and STALLING THE BLADE, which look identical from the
            // seat and have opposite recoveries.
            //
            // A prior calibration pass established the mechanism and
            // this is its cockpit instrument: pitch and roll are clamped
            // PER-AXIS (`RotorShaft.cs:507-510`,
            // `HeloControlsFilter.cs:60-62`, no `ClampMagnitude` anywhere), so
            // railing pitch costs the roll axis NO TRAVEL - but both channels
            // multiply ONE `cyclicTravel` at `SwashRotor.cs:307`, so full pitch
            // AND full roll together is `sqrt(2)` of the amplitude of either
            // alone. Add the collective offset and the peak blade angle can
            // cross the LIVE `stallAngle`, at which point
            // `SwashRotor.cs:320-325`'s post-stall `SmoothStep` REDUCES Cl and
            // the pilot loses authority on BOTH axes at once.
            //
            // ⚠⚠ AND IT PRICES A SHIPPED CHANGE NOBODY PRICED. `554789c` took
            // `cyclicTravel` 7 -> 9. That bought 29 % more amplitude per axis
            // AND moved the both-axes-railed peak 2.8 deg further past the
            // stall angle. The owner is flying that build now. This readout is
            // how he can see it happen instead of being told about it.
            //
            // ⚠ The threshold is the aircraft's own serialized `stallAngle`,
            // reflected live at bind - never a literal 13. See
            // TelemetryModel.BladeStallMarginDeg.
            // ================================================================
            lines[n++] = new TelemetryLine(
                "BLADE PK " + Mag(s.PeakBladePitchDeg, s.BladeValid) +
                " STALL " + Mag(s.StallAngleDeg, s.BladeValid) +
                " MGN " + Rate(s.BladeMarginDeg, s.BladeValid),
                LineSize.Normal, s.BladeValid && s.BladeStalled);
            if (s.BladeValid && s.BladeStalled)
                lines[n++] = new TelemetryLine(
                    "*** BLADE PAST stallAngle - Cl FALLING ***",
                    LineSize.Normal, true);
            lines[n++] = new TelemetryLine(
                "  = coll " + Mag(s.CollectivePitchDeg, s.BladeValid) +
                " + cyc " + Mag(s.CyclicAmplitudeDeg, s.BladeValid) +
                " deg GEOM pre-inflow",
                LineSize.Tiny);

            // ---- (4) IS THE CYCLIC RAILED, with its dwell. *** THE SINGLE
            // MOST USEFUL LINE ON THE TAPE: it tells the pilot the difference
            // between "the aircraft WILL not" and "the aircraft CANNOT". ***
            // Placed directly under the swashplate reading it qualifies.
            lines[n++] = new TelemetryLine(
                s.RailValid
                  ? (s.CyclicRailed
                      ? "*** CYCLIC RAILED " + Mag(s.RailDwellSec) + " s  " + s.RailAxis + " ***"
                      : "CYCLIC not railed   dwell " + Mag(0f) + " s")
                  : "CYCLIC  -- no read --",
                LineSize.Normal, s.RailValid && s.CyclicRailed);

            // ---- (3) PITCH MOMENT: COMMANDED vs ACHIEVED, N.m.
            // The project's three authority figures disagree 4.4x (44,097 /
            // 9,933 / 23,330 N.m - ledger). A single in-flight reading
            // collapses that, because ACHIEVED is a measurement and all three of
            // those are models.
            lines[n++] = new TelemetryLine(
                "PITCH M CMD " + Nm(s.MomentCommandedNm, s.MomentValid) +
                " ACH " + Nm(s.MomentAchievedNm, s.MomentValid),
                LineSize.Normal);
            lines[n++] = new TelemetryLine(
                "  N.m = I " + Int(s.PitchInertiaKgM2, 5, s.MomentValid) +
                " x a " + Rate(s.PitchAccelRadS2, s.MomentValid) + " rad/s2",
                LineSize.Tiny);

            // ---- (5) T/W FROM LIVE THRUST AND LIVE MASS, to retire the
            // 1.70-2.10 band (ledger, K28). ⚠ The mass basis is printed:
            // under COMPLEX physics each part carries its own rigidbody, so
            // `aircraft.rb.mass` alone is the CORE body and not the aircraft -
            // which is the same rb-identity question as (1), arriving on the
            // mass axis. ASM = summed over distinct part rigidbodies.
            lines[n++] = new TelemetryLine(
                "T/W " + Ratio(s.TwRatio, s.TwValid) +
                "  T " + Int(s.ThrustN, 6, s.TwValid) + " N  " +
                Int(s.MassKg, 5, s.TwValid) + " kg" +
                (s.TwValid ? (s.MassIsAssembly ? " ASM" : " RB") : ""),
                LineSize.Normal);

            // ---- provenance and legend. Small, but NOT optional: an overlay that
            // does not say where its commanded rates came from is a number without
            // a source, and this project has been burned by exactly that. ----
            lines[n++] = new TelemetryLine("CMD " + (s.CommandSource ?? "unknown"), LineSize.Tiny);
            lines[n++] = new TelemetryLine(
                "AXES +X nose-dn +Y nose-rt +Z roll-lt | ATT pilot", LineSize.Tiny);
            // ⚠ M8b. The ANGLE column holds a DIFFERENT quantity per row, and
            // saying so on the tape is the whole point of the relabel: that
            // ambiguity is why the pitch attitude went unread for two passes.
            lines[n++] = new TelemetryLine(
                "ANGLE col: BANK on ROLL row, PITCH ATT on PITCH row", LineSize.Tiny);

            if (n != lines.Length) Array.Resize(ref lines, n);
            return lines;
        }

        private static string Row(string label,
                                  float stick, bool stickValid,
                                  float cmd, bool cmdValid,
                                  float act,
                                  float peak, bool peakValid,
                                  float att, bool attValid)
        {
            // label(7) + 2+stick(5) + 2+cmd(6) + 2+act(6) + 2+peak(5) + 2+att(6) = 45
            return label
                 + "  " + Stick(stick, stickValid)
                 + "  " + Rate(cmd, cmdValid)
                 + "  " + Rate(act)
                 + "  " + Mag(peak, peakValid)
                 + "  " + Rate(att, attValid);
        }
    }
}

#endif // GOSHAWK_TELEMETRY
