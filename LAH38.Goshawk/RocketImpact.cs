// RocketImpact.cs - the UNGUIDED ROCKET IMPACT SOLUTION, as pure arithmetic.
//
// WHAT THE OWNER ASKED FOR
// ------------------------
//   "we need some kind of tweak to the hud so it gives me a landing estimate
//    for the lynchpins and kingpins when firing them unguided. they are usually
//    laser guided but this thing is so fast and short ranged laser guiding is
//    hard"
//   "as long as we dont break base game stuff then itll be fine"
//
// Same discipline as SalvoOrder.cs: this file contains NO Unity and NO Harmony
// types, so every rule in it is executable outside the game.
// A standalone unit test compiles these exact bytes and proves the scoping
// gate, the trajectory and the refusal conditions.  RocketPipper.cs is the
// Harmony bridge and is the ONLY caller of ShouldApply.
//
//
// ============================================================================
// THE ENGINEERING QUESTION FIRST: WHICH SHIPPED HUD STATE TELLS THE TRUTH?
// ============================================================================
// CombatHUD.ShowWeaponStation (CombatHUD.cs:380-400) picks a HUD state from
// WeaponInfo FLAGS, in this order:
//
//     HasTurret() -> TurretUI | boresight -> BoresightUI | bomb -> BombingUI
//     | cargo||troops -> CargoUI | sling -> SlingUI | !laserGuided -> MissileUI
//     | laserGuided -> LaserGuidedUI
//
// and the rockets ship `boresight 0, laserGuided 1, bomb 0`, so today they get
// LaserGuidedUI - a designator display with no ballistic solution of any kind.
// `boresight` is evaluated BEFORE `laserGuided`, so a reroute is reachable.
// The question is whether anything it could be rerouted TO is honest.
//
// *** BOTH CANDIDATES WERE MEASURED, NOT ARGUED. A standalone simulation
// reproduces each one's BEHAVIOUR against the real projectile. ***
//
// --- HUDBoresightState (the gun pipper he already knows): INERT. ------------
// It is gun-specific, and the gun-specific field is fatal rather than merely
// inaccurate.
//
// ⚠ H4: THE TRANSCRIBED STATEMENTS THAT WERE HERE ARE DELETED. The
// 2026-11-28 audit characterised this site as "mathematical paraphrase, not
// literal C#"; a closer measurement found that was NOT TRUE -- these were literal
// statements lifted from `HUDBoresightState.cs:105-113` and
// `ControlsFilter.cs:758`. This project's decompilation policy permits a
// `path:line` citation plus a description of BEHAVIOUR; it forbids reproducing
// the statements themselves. The reasoning and
// every measured number below are ours and are kept in full.
//
// BEHAVIOUR, read out of `HUDBoresightState.DisplayLead`
// (`HUDBoresightState.cs:105-113`) and `ControlsFilter.CalcAim`
// (`ControlsFilter.cs:758`), stated rather than reproduced:
//
//   `DisplayLead` asks the controls filter for an aim point and ABANDONS the
//   whole lead computation when the filter declines to supply one. The filter's
//   own FIRST executable statement is a precondition that returns immediately
//   when the active weapon station's muzzle velocity is EXACTLY ZERO -- an
//   exact compare against the literal, not a tolerance -- leaving the aim point
//   unset.
//
// *** MEASURED: info_rocket1 and info_rocket2 both ship `muzzleVelocity: 0`. ***
// Zero satisfies that exact compare, so for a rocket station the lead pip can
// NEVER appear: not garbage, simply unreachable. The whole aim-assist pipeline
// below it is a constant-muzzle-velocity gun solution -- it propagates the round
// along the mount axis at a fixed speed -- which a rocket does not have. All
// HUDBoresightState would draw is a ring at a FIXED 3000 m along the mount axis
// (HUDBoresightState.cs:56) - no gravity drop, no terrain
// intersection - plus a permanent "OUT OF RANGE" hint, because displayState
// stays at OutOfRange whenever DisplayLead returns false.
//
// --- HUDBombingState (the bomb CCIP): RIGHT SHAPE, WRONG PHYSICS. -----------
// Its machinery is exactly what was asked for: it forward-integrates a
// trajectory, Linecasts it against real terrain, and draws a pipper, a line to
// the velocity vector and a time-of-flight readout.  It is also NOT a
// pure-gravity solution - it carries quadratic drag and it reads the rocket's
// OWN numbers (HUDBombingState.cs:316-319 pulls dragCoef and finArea off
// weaponInfo.weaponPrefab.GetComponent<Missile>(), and mass off massPerRound).
//
// *** BUT ITS INTEGRATOR HAS NO THRUST TERM. *** HUDBombingState.cs:201-239 is
// gravity plus drag and nothing else, and the one place a launch impulse could
// enter is
//
//     + weaponStation.WeaponInfo.muzzleVelocity * aircraft.transform.forward
//
// which is multiplied by zero for both rockets.  So it models a Kingpin as a
// 58 kg object released at aircraft speed - while the real round lights a
// 28,000 N motor for 1.5 s and leaves on 753.8 m/s of delta-V
// (Missile.CalcDeltaV, Missile.cs:672-684).
//
// MEASURED CONSEQUENCE (reproducible by simulating the real projectile):
//
//     regime                              shipped CCIP   actual   error
//     Kingpin  100 m AGL, 150 km/h, level        188 m   2421 m   +2234 m  12.9x
//     Kingpin  150 m AGL, 200 km/h, level        301 m   2884 m   +2583 m   9.6x
//     Lynchpin 100 m AGL, 150 km/h, level        185 m   1835 m   +1649 m   9.9x
//     Lynchpin 150 m AGL, 200 km/h, 10 deg dn    248 m    777 m    +530 m   3.1x
//
// 3.1x to 12.9x, ALWAYS SHORT - i.e. it would plant a confident mark on ground
// the aircraft is about to overfly.  *** Rerouting rockets to an unmodified
// BombingUI is therefore the single worst option available: it is the only one
// that LIES, and it lies in the dangerous direction at low level. ***
//
// --- VERDICT: NEITHER SHIPPED STATE IS USABLE AS-IS. -----------------------
// A rocket is thrust-then-ballistic.  Over the owner's regime it spends ~1.1-1.5 s
// under 500-480 m/s^2 of acceleration and then coasts flat and fast, so:
//   * a pure-gravity/drag fall (bombing) understates the range by ~an order of
//     magnitude, and
//   * a constant-velocity flat gun solution (boresight) has no term for the
//     burn at all and is switched off anyway.
// The honest approximation is to integrate the actual thing: thrust along the
// held body axis for burnTime with the mass draining at fuelMass/burnTime, then
// coast, with the same quadratic drag law the engine's own Missile.CalcRange
// uses, intersected against real terrain.  That is what Solve() below does, and
// it converges to within 1.5 m (Kingpin) / 6.9 m (Lynchpin) between a 20 ms and
// a 2 ms step, so it is affordable inside the HUD's existing 0.1 s CCIP budget.
//
//
// ============================================================================
// AND THE SECOND HONESTY PROBLEM, WHICH IS THE ONE THAT NEARLY SHIPPED A LIE
// ============================================================================
// A correct integrator is NOT sufficient.  A flat-trajectory weapon fired from
// near-level flight has a solution that is almost singular in attitude: the
// path runs nearly parallel to the ground, so a fraction of a degree of pitch
// slides the intersection hundreds of metres.  Measured (same sim, 100 m AGL,
// 200 km/h, d(range)/d(pitch)):
//
//     pitch     Lynchpin        Kingpin       verdict
//     level     +175 m/deg      +433 m/deg    UNUSABLE - 1 deg of noise moves
//      -3 deg   +192 m/deg      +264 m/deg    the mark further than the target
//      -5 deg   +136 m/deg      +148 m/deg    is wide
//     -10 deg    +49 m/deg       +48 m/deg    usable
//     -15 deg    +24 m/deg       +23 m/deg    good
//     -20 deg    +14 m/deg       +14 m/deg    good
//     -30 deg     +7 m/deg        +7 m/deg    good
//
// A pipper drawn at 433 m/deg is arithmetically correct and still a lie, because
// it presents a point estimate whose real uncertainty is larger than the error
// the owner is trying to remove.  He will trust it at 200 km/h at low level -
// that is stated in the brief - so the solution is REFUSED, not drawn, wherever
// it is ill-conditioned.  SolutionVerdict.IllConditioned is a first-class
// outcome here, and it is the reason this file returns a verdict rather than a
// point.
//
// Real aircraft do exactly this: a CCIP pipper is caged or flagged when the
// solution is invalid rather than drawn wrong.
//
//
// ============================================================================
// WHY THE SHARED WeaponInfo ASSETS ARE NOT TOUCHED
// ============================================================================
// Setting `boresight 1` (or a non-zero muzzleVelocity) on info_rocket1 /
// info_rocket2 would be a two-field change that fixes the selector instantly -
// and it would change the Lynchpin and the Kingpin for EVERY AIRCRAFT IN THE
// GAME, which is precisely the owner's one hard constraint.  Those assets are
// shared ScriptableObjects; WeaponInfo.muzzleVelocity in particular is read by
// ControlsFilter.CalcAim, Kinematics.TrajectorySim and HUDBombingState for all
// users.  So the selector is patched instead, scoped by an ordinal compare on
// Aircraft.definition.jsonKey, exactly as the salvo patch is.
//
// *** THE GUARD IS THE FIRST STATEMENT OF ShouldApply AND IT IS INSIDE THIS
// PURE FUNCTION ON PURPOSE. *** The previous generation of this project's
// scoping gate was a SOURCE-TEXT POSITION CHECK and sauron falsified it by
// execution: with the guard's sense INVERTED - patching every aircraft except
// ours - it PASSED.  Commented out, it PASSED.  A text compare cannot see the
// sense of a branch.  So the gate here is an assertion about this method's
// RETURN VALUE over foreign jsonKeys and foreign weapons, and
// a mutation-testing step re-runs the deleted / inverted / commented-out
// mutations against it and fails the build if any of them survives.
//
// `false` is always paired with `spec = default` and a NotApplicable verdict, so
// a caller that inverts the CALL gets an unusable spec rather than a pipper on
// somebody else's aircraft.

using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// Pure impact-point arithmetic and the scoping decision for the unguided
    /// rocket pipper.  No Unity types, no Harmony, no I/O.
    /// </summary>
    public static class RocketImpact
    {
        // -------------------------------------------------------------------
        // SCOPE
        // -------------------------------------------------------------------

        /// <summary>
        /// The ONLY aircraft this feature may alter.  Deliberately the same
        /// constant the salvo patch uses, so there is one spelling of the
        /// airframe identity in the plugin.
        /// </summary>
        public const string GoshawkJsonKey = SalvoOrder.GoshawkJsonKey;

        /// <summary>
        /// The ONLY two weapons this feature may alter, matched on the
        /// WeaponInfo asset name - which is what Blueprinter resolves our
        /// mounts against and what the shipped weapon data itself reports.
        ///
        /// Named rather than inferred ("any laserGuided station with
        /// muzzleVelocity 0") on purpose: an inferred rule would also capture a
        /// laser-guided bomb or any future designated weapon, and silently give
        /// it a rocket's motor curve.  The owner asked for two weapons.
        /// </summary>
        public static readonly string[] RocketInfoNames = { "info_rocket1", "info_rocket2" };

        /// <summary>AGR-18 Lynchpin, 70 mm. info_rocket1 + Rocket1.prefab.</summary>
        public static readonly RocketSpec Lynchpin = new RocketSpec(
            infoName: "info_rocket1",
            shortName: "AGR-18",
            // Rocket1.prefab, Missile component
            mass: 11.0f,        // mass: 11
            finArea: 0.02f,     // finArea: 0.02
            thrust: 5800.0f,    // motors[0].thrust: 5800
            burnTime: 1.1f,     // motors[0].burnTime: 1.1
            fuelMass: 4.5f,     // motors[0].fuelMass: 4.5
            // info_rocket1.asset
            dragCoef: 0.5f,     // dragCoef: 0.5
            minRange: 500.0f,   // targetRequirements.minRange: 500
            maxRange: 6000.0f,  // targetRequirements.maxRange: 6000
            // RocketPod1_single/_triple.prefab, MountedMissile
            railSpeed: 0.0f);   // railSpeed: 0

        /// <summary>AGR-24 Kingpin, 127 mm. info_rocket2 + Rocket2.prefab.</summary>
        public static readonly RocketSpec Kingpin = new RocketSpec(
            infoName: "info_rocket2",
            shortName: "AGR-24",
            // Rocket2.prefab, Missile component
            mass: 58.0f,        // mass: 58
            finArea: 0.07f,     // finArea: 0.07
            thrust: 28000.0f,   // motors[0].thrust: 28000
            burnTime: 1.5f,     // motors[0].burnTime: 1.5
            fuelMass: 4.5f,     // motors[0].fuelMass: 4.5
            // info_rocket2.asset
            dragCoef: 0.5f,     // dragCoef: 0.5
            minRange: 500.0f,   // targetRequirements.minRange: 500
            maxRange: 8000.0f,  // targetRequirements.maxRange: 8000
            // Rocket2_4Pod.prefab, MountedMissile
            railSpeed: 20.0f);  // railSpeed: 20, railDirection: 0 (Forward)

        /// <summary>
        /// *** THE ONE DECISION. The ONLY entry point RocketPipper.cs calls. ***
        ///
        /// True, with the rocket's spec, if and only if this is OUR airframe AND
        /// this station is one of the two rockets the owner named AND the engine
        /// would otherwise have given it the designator UI.  False, with
        /// <paramref name="spec"/> set to default and a reason, in every other
        /// case.
        ///
        /// The scoping guard is the FIRST statement.  See the file header for
        /// the three mutations that proved a text-position gate cannot protect
        /// this.
        /// </summary>
        /// <param name="aircraftJsonKey">Aircraft.definition.jsonKey, handed to us by the engine.</param>
        /// <param name="weaponInfoName">WeaponInfo.name - the ScriptableObject asset name.</param>
        /// <param name="hasTurret">WeaponStation.HasTurret() - earlier in the engine's own priority order.</param>
        /// <param name="boresight">WeaponInfo.boresight - ditto.</param>
        /// <param name="bomb">WeaponInfo.bomb - ditto.</param>
        /// <param name="cargo">WeaponInfo.cargo - ditto.</param>
        /// <param name="troops">WeaponInfo.troops - ditto.</param>
        /// <param name="sling">WeaponInfo.sling - ditto.</param>
        /// <param name="laserGuided">WeaponInfo.laserGuided - what the rockets actually carry.</param>
        public static bool ShouldApply(string aircraftJsonKey,
                                       string weaponInfoName,
                                       bool hasTurret,
                                       bool boresight,
                                       bool bomb,
                                       bool cargo,
                                       bool troops,
                                       bool sling,
                                       bool laserGuided,
                                       out RocketSpec spec,
                                       out ScopeDecision why)
        {
            spec = default;

            // ---------------- THE GUARD. Nothing below runs for anyone else.
            if (!AppliesTo(aircraftJsonKey))
            {
                why = ScopeDecision.NotOurAircraft;
                return false;
            }

            // Never pre-empt a state the engine would have chosen EARLIER than
            // laserGuided. If any of these is set the station is a turret, a
            // gun, a bomb, cargo, troops or a sling load and is none of our
            // business - leaving the engine's own nested ternary authoritative
            // for every case except the one the owner asked about.
            if (hasTurret || boresight || bomb || cargo || troops || sling)
            {
                why = ScopeDecision.NotADesignatorStation;
                return false;
            }

            // The engine only reaches LaserGuidedUI when laserGuided is set;
            // !laserGuided goes to MissileUI (that is the AGM-48's path, and it
            // is left alone).
            if (!laserGuided)
            {
                why = ScopeDecision.NotADesignatorStation;
                return false;
            }

            if (!TryGetSpec(weaponInfoName, out spec))
            {
                spec = default;
                why = ScopeDecision.NotARocket;
                return false;
            }

            why = ScopeDecision.Applied;
            return true;
        }

        /// <summary>
        /// Exact, ordinal, case-sensitive compare against the one airframe.
        /// A null or blank key - what a half-initialised or encyclopedia-state
        /// unit presents - returns false.
        /// </summary>
        public static bool AppliesTo(string aircraftJsonKey)
        {
            return string.Equals(aircraftJsonKey, GoshawkJsonKey, StringComparison.Ordinal);
        }

        /// <summary>Resolve a WeaponInfo asset name to one of the two rockets.</summary>
        public static bool TryGetSpec(string weaponInfoName, out RocketSpec spec)
        {
            if (string.Equals(weaponInfoName, Lynchpin.InfoName, StringComparison.Ordinal))
            {
                spec = Lynchpin;
                return true;
            }
            if (string.Equals(weaponInfoName, Kingpin.InfoName, StringComparison.Ordinal))
            {
                spec = Kingpin;
                return true;
            }
            spec = default;
            return false;
        }

        /// <summary>Why ShouldApply answered as it did, from the SAME call.</summary>
        public enum ScopeDecision
        {
            /// <summary>Ours, a rocket, and the designator station: draw a solution.</summary>
            Applied = 0,
            /// <summary>*** THE GUARD REFUSED. *** Every other airframe.</summary>
            NotOurAircraft = 1,
            /// <summary>Ours, but the engine would not have shown LaserGuidedUI here.</summary>
            NotADesignatorStation = 2,
            /// <summary>Ours and a designator station, but not a Lynchpin or Kingpin.</summary>
            NotARocket = 3,
        }

        // -------------------------------------------------------------------
        // THE SOLUTION
        // -------------------------------------------------------------------

        /// <summary>
        /// Integration step. 20 ms agrees with a 2 ms step to within 1.5 m
        /// (Kingpin) / 6.9 m (Lynchpin), confirmed by simulating both step
        /// sizes against the real projectile -
        /// which is far inside the weapon's own dispersion and cheap enough for
        /// the HUD's existing 0.1 s CCIP cadence.
        /// </summary>
        public const float StepSeconds = 0.02f;

        /// <summary>
        /// Hard ceiling on integration, so a shot into the sky terminates.
        /// 12 s is ~1.7x the longest time-of-flight measured anywhere in the
        /// owner's regime (8.5 s, Lynchpin level at 200 m).
        /// </summary>
        public const float MaxFlightSeconds = 12.0f;

        /// <summary>
        /// *** THE CONDITIONING REFUSAL. ***
        ///
        /// If one degree of pitch moves the impact point further than this, the
        /// point estimate is withheld.  60 m/deg sits in the measured gap
        /// between the ill-conditioned shallow cases (124-406 m/deg at 0 to
        /// -5 deg) and the well-conditioned dive (3-43 m/deg at -10 deg and
        /// steeper), so the pipper appears exactly over the diving attack the
        /// owner is actually flying and refuses the near-level lob where the
        /// answer cannot be held.
        ///
        /// Chosen from measurement, not taste: see the table in the file header.
        /// </summary>
        public const float MaxMetresPerDegree = 60.0f;

        /// <summary>
        /// *** HYSTERESIS, AND WHY IT IS NOT A WEAKENING OF THE REFUSAL. ***
        ///
        /// A single hard threshold makes the mark FLICKER at the boundary: the
        /// fixture's C2 caught exactly this, at 150 m AGL and -10 deg, where the
        /// solution measures 63 m/deg against a 60 m/deg limit and ordinary
        /// attitude noise would toggle the pipper on and off several times a
        /// second - in the middle of the dive the owner actually flies. A mark
        /// that blinks is worse than one that is absent, because it reads as a
        /// display fault rather than as a refusal.
        ///
        /// So the solution must be BETTER than MaxMetresPerDegree to appear and
        /// is kept while it stays better than this, slightly looser, bound. The
        /// held band is still a bound - 90 m/deg is well inside the 124-406
        /// m/deg the near-level shot measures, so no amount of hysteresis can
        /// walk the pipper into the regime the refusal exists to exclude. C2-b
        /// proves both halves: no flicker, and no entry to the shallow regime.
        /// </summary>
        public const float HoldMetresPerDegree = 90.0f;

        /// <summary>
        /// Half-angle of the finite-difference probe used to measure
        /// conditioning.  Small enough to be a local derivative, large enough
        /// not to be swamped by the integrator's own step error.
        /// </summary>
        public const float ConditioningProbeDegrees = 0.5f;

        /// <summary>Sea-level gravity, as the engine uses it (9.81 everywhere in Missile/HUDBombingState).</summary>
        public const float Gravity = 9.81f;

        /// <summary>
        /// A rocket's own numbers, read out of the shipped assets.  Immutable
        /// and value-typed so no caller can edit the shared definition.
        /// </summary>
        public struct RocketSpec
        {
            public string InfoName { get; private set; }
            public string ShortName { get; private set; }
            /// <summary>Missile.mass, kg, at launch (includes fuel).</summary>
            public float Mass { get; private set; }
            /// <summary>Missile.finArea, m^2.</summary>
            public float FinArea { get; private set; }
            /// <summary>Motor.thrust, newtons.</summary>
            public float Thrust { get; private set; }
            /// <summary>Motor.burnTime, seconds.</summary>
            public float BurnTime { get; private set; }
            /// <summary>Motor.fuelMass, kg, drained at fuelMass/burnTime.</summary>
            public float FuelMass { get; private set; }
            /// <summary>WeaponInfo.dragCoef.</summary>
            public float DragCoef { get; private set; }
            public float MinRange { get; private set; }
            public float MaxRange { get; private set; }
            /// <summary>MountedMissile.railSpeed, m/s along the rail at release.</summary>
            public float RailSpeed { get; private set; }

            public RocketSpec(string infoName, string shortName, float mass, float finArea,
                              float thrust, float burnTime, float fuelMass, float dragCoef,
                              float minRange, float maxRange, float railSpeed)
            {
                InfoName = infoName; ShortName = shortName;
                Mass = mass; FinArea = finArea;
                Thrust = thrust; BurnTime = burnTime; FuelMass = fuelMass;
                DragCoef = dragCoef; MinRange = minRange; MaxRange = maxRange;
                RailSpeed = railSpeed;
            }

            public bool IsValid
            {
                get
                {
                    return InfoName != null && Mass > 0f && BurnTime > 0f
                        && FuelMass > 0f && FuelMass < Mass && FinArea > 0f;
                }
            }

            /// <summary>
            /// *** THE TSIOLKOVSKY ROCKET EQUATION, AND NOTHING ELSE. ***
            ///
            /// ⚠ H4: THE LABEL IS THE FIX HERE, AND THE BODY MUST NOT
            /// BE TOUCHED. This method was labelled *"Missile.CalcDeltaV
            /// (Missile.cs:672-684), verbatim for one stage"*, which invited
            /// exactly the cleanup that the two sites at the head of this file
            /// needed -- and sauron flagged that the brief he was given was
            /// WRONG IN THAT DIRECTION. The body is
            ///
            ///     v_e  = Thrust * BurnTime / FuelMass      (mean exhaust
            ///                                               velocity from
            ///                                               total impulse)
            ///     dV   = v_e * ln(m0 / m1)                 (Tsiolkovsky, 1903)
            ///
            /// which is squarely inside this project's decompilation policy's "Physics and
            /// mathematics" free list -- a 120-year-old published result, not
            /// anybody's expression of it. There is only one way to write it.
            /// Rewriting it to look different would make the code WORSE and the
            /// legal position NO BETTER, which is what "delete the
            /// transcription, not the knowledge" means read in the other
            /// direction.
            ///
            /// The engine computes the same quantity for its own missiles; that
            /// the two agree is the arithmetic agreeing, not a transcription.
            /// Textbook: Sutton &amp; Biblarz, *Rocket Propulsion Elements*,
            /// ch. 2 (ideal rocket equation); the single-stage form is
            /// Tsiolkovsky's original.
            ///
            /// MEASURED on our own stores: 745.9 m/s (Lynchpin) / 753.8 m/s
            /// (Kingpin) - the delta-V the shipped bombing CCIP omits entirely,
            /// which is this method's reason for existing.
            /// </summary>
            public float DeltaV()
            {
                float ve = Thrust * BurnTime / FuelMass;
                return ve * (float)Math.Log(Mass / (Mass - FuelMass));
            }
        }

        /// <summary>Minimal 3-vector, so this file needs no UnityEngine.</summary>
        public struct Vec3
        {
            public float X, Y, Z;
            public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
            public static Vec3 Zero { get { return new Vec3(0f, 0f, 0f); } }
            public static Vec3 Up { get { return new Vec3(0f, 1f, 0f); } }
            public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
            public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
            public static Vec3 operator *(Vec3 a, float s) { return new Vec3(a.X * s, a.Y * s, a.Z * s); }
            public static Vec3 operator *(float s, Vec3 a) { return a * s; }
            public float Magnitude { get { return (float)Math.Sqrt(X * X + Y * Y + Z * Z); } }
            public float SqrMagnitude { get { return X * X + Y * Y + Z * Z; } }
            public Vec3 Normalized
            {
                get
                {
                    float m = Magnitude;
                    return m > 1e-6f ? new Vec3(X / m, Y / m, Z / m) : Zero;
                }
            }
            public static float Dot(Vec3 a, Vec3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
            public static Vec3 Cross(Vec3 a, Vec3 b)
            {
                return new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
            }
            public override string ToString() { return $"({X:F1}, {Y:F1}, {Z:F1})"; }
        }

        /// <summary>
        /// A terrain query.  The Harmony bridge supplies Physics.Linecast; the
        /// fixture supplies a flat or sloped analytic plane.  Returns true and
        /// the hit point if the segment from <c>a</c> to <c>b</c> strikes
        /// anything solid.
        ///
        /// Passed in rather than imported so the whole solver is executable
        /// off a plain .NET runtime - the same reason SalvoOrder takes the live
        /// position key as an argument instead of recomputing it.
        /// </summary>
        public delegate bool SegmentQuery(Vec3 a, Vec3 b, out Vec3 hit);

        public enum SolutionVerdict
        {
            /// <summary>A well-conditioned impact point. Draw it.</summary>
            Valid = 0,
            /// <summary>The trajectory never struck anything inside the time limit.</summary>
            NoImpact = 1,
            /// <summary>
            /// *** The maths converged and the answer is still not worth
            /// showing. *** One degree of pitch moves it more than
            /// MaxMetresPerDegree, so the point estimate hides an uncertainty
            /// bigger than the error it claims to remove. Withhold the pipper.
            /// </summary>
            IllConditioned = 2,
            /// <summary>Caller passed an unusable spec or a degenerate attitude.</summary>
            BadInput = 3,
        }

        /// <summary>The answer, with everything needed to decide whether to draw it.</summary>
        public struct Solution
        {
            public SolutionVerdict Verdict;
            public Vec3 ImpactPoint;
            public float TimeOfFlight;
            public float ImpactSpeed;
            /// <summary>Straight-line launcher-to-impact distance, metres.</summary>
            public float SlantRange;
            /// <summary>
            /// Measured sensitivity, metres of impact movement per degree of
            /// pitch. The conditioning refusal compares this to
            /// MaxMetresPerDegree.
            /// </summary>
            public float MetresPerDegree;
            /// <summary>True only for SolutionVerdict.Valid.</summary>
            public bool ShouldDraw { get { return Verdict == SolutionVerdict.Valid; } }
        }

        /// <summary>
        /// *** THE IMPACT SOLUTION: thrust, then ballistic, against real terrain.
        /// ***
        ///
        /// Models what MountedMissile/Missile actually do to an unguided round:
        ///   * launch at the aircraft's point velocity plus the rail ejection
        ///     (MountedMissile.RailLaunch: owner.rb.GetPointVelocity + railVector*railSpeed);
        ///   * Motor.Burn adds thrust along the BODY FORWARD axis for burnTime
        ///     (Missile.cs:334), with mass draining at fuelMass/burnTime (:229);
        ///   * quadratic drag 0.5*Cd*rho*A/m opposing velocity, the same law the
        ///     engine's own Missile.CalcRange/GetTopSpeed use (Missile.cs:730);
        ///   * gravity.
        ///
        /// The body is held at its launch attitude because unguided means no
        /// designated target, hence no aimpoint and no steering command - and
        /// both rockets ship maxTurnRate: 0 besides.
        ///
        /// Then it probes conditioning and may REFUSE the answer. Read the
        /// header: a correct number is not automatically an honest display.
        /// </summary>
        /// <param name="launchPos">Launcher world position.</param>
        /// <param name="carrierVelocity">Aircraft velocity at the launcher, m/s.</param>
        /// <param name="bodyForward">Launcher forward axis, unit length.</param>
        /// <param name="bodyRight">Launcher right axis - the pitch axis the conditioning probe rotates about.</param>
        /// <param name="airDensityAt">Air density as a function of altitude, so the caller supplies LevelInfo.GetAirDensity.</param>
        /// <param name="ground">Terrain query (Physics.Linecast).</param>
        /// <param name="previouslyDrawing">
        /// Whether the caller drew a mark on the previous solve. Supplies the
        /// hysteresis state WITHOUT making this function stateful, so the
        /// fixture can drive both branches deterministically.
        /// </param>
        public static Solution Solve(RocketSpec spec,
                                      Vec3 launchPos,
                                      Vec3 carrierVelocity,
                                      Vec3 bodyForward,
                                      Vec3 bodyRight,
                                      Func<float, float> airDensityAt,
                                      SegmentQuery ground,
                                      bool previouslyDrawing = false)
        {
            var sol = new Solution { Verdict = SolutionVerdict.BadInput };

            if (!spec.IsValid || airDensityAt == null || ground == null) return sol;
            float fwdMag = bodyForward.Magnitude;
            float rightMag = bodyRight.Magnitude;
            if (fwdMag < 1e-4f || rightMag < 1e-4f) return sol;

            var fwd = bodyForward.Normalized;
            var right = bodyRight.Normalized;

            // ---- the nominal shot
            Vec3 impact;
            float tof, vimp;
            if (!Integrate(spec, launchPos, carrierVelocity, fwd, airDensityAt, ground,
                           out impact, out tof, out vimp))
            {
                sol.Verdict = SolutionVerdict.NoImpact;
                return sol;
            }

            sol.ImpactPoint = impact;
            sol.TimeOfFlight = tof;
            sol.ImpactSpeed = vimp;
            sol.SlantRange = (impact - launchPos).Magnitude;

            // ---- *** THE CONDITIONING PROBE. *** Re-fly the shot with the
            // body pitched +/- ConditioningProbeDegrees about the launcher's
            // right axis and see how far the mark slides. This is the step that
            // stops a mathematically correct pipper from being a lie.
            Vec3 upProbe, downProbe;
            float t2, v2;
            bool okUp = Integrate(spec, launchPos, carrierVelocity,
                                  RotateAbout(fwd, right, ConditioningProbeDegrees),
                                  airDensityAt, ground, out upProbe, out t2, out v2);
            bool okDown = Integrate(spec, launchPos, carrierVelocity,
                                    RotateAbout(fwd, right, -ConditioningProbeDegrees),
                                    airDensityAt, ground, out downProbe, out t2, out v2);

            if (!okUp || !okDown)
            {
                // A probe that leaves the world means we are within half a
                // degree of the horizon-grazing case. That IS the
                // ill-conditioned case, by definition.
                sol.MetresPerDegree = float.PositiveInfinity;
                sol.Verdict = SolutionVerdict.IllConditioned;
                return sol;
            }

            float spread = (upProbe - downProbe).Magnitude;
            sol.MetresPerDegree = spread / (2f * ConditioningProbeDegrees);

            // *** HYSTERESIS. *** Harder to EARN the mark than to KEEP it, so
            // ordinary attitude noise at the boundary cannot flicker it. Both
            // bounds are bounds: see HoldMetresPerDegree.
            float limit = previouslyDrawing ? HoldMetresPerDegree : MaxMetresPerDegree;
            sol.Verdict = sol.MetresPerDegree <= limit
                ? SolutionVerdict.Valid
                : SolutionVerdict.IllConditioned;
            return sol;
        }

        /// <summary>
        /// One forward integration. Separated from Solve so the conditioning
        /// probe re-flies the SAME code rather than an approximation of it.
        /// </summary>
        public static bool Integrate(RocketSpec spec,
                                      Vec3 launchPos,
                                      Vec3 carrierVelocity,
                                      Vec3 bodyForward,
                                      Func<float, float> airDensityAt,
                                      SegmentQuery ground,
                                      out Vec3 impact,
                                      out float timeOfFlight,
                                      out float impactSpeed,
                                      float step = 0f)
        {
            impact = Vec3.Zero;
            timeOfFlight = 0f;
            impactSpeed = 0f;

            // The shipping path always uses StepSeconds. The override exists so
            // T4 can prove the integration has CONVERGED at that step rather
            // than merely asserting it - a solver nobody checked for step
            // dependence is a solver whose answer is an artefact of its step.
            float h = step > 0f ? step : StepSeconds;

            // MountedMissile.RailLaunch: the round leaves on the carrier's
            // point velocity plus the rail ejection along the rail direction
            // (railDirection: 0 == Forward on every pod we mount).
            Vec3 v = carrierVelocity + bodyForward * spec.RailSpeed;
            Vec3 p = launchPos;

            float m = spec.Mass;
            float burnRate = spec.FuelMass / spec.BurnTime;
            float t = 0f;
            int guard = (int)(MaxFlightSeconds / h) + 2;

            for (int i = 0; i < guard; i++)
            {
                if (t >= MaxFlightSeconds) return false;

                float rho = airDensityAt(p.Y);
                float k = 0.5f * spec.DragCoef * rho * spec.FinArea / m;

                Vec3 a = new Vec3(0f, -Gravity, 0f);

                // Motor.Burn: AddForce(thrust * throttle * transform.forward).
                // Throttle is 1 for a single-stage rocket motor.
                if (t < spec.BurnTime) a = a + bodyForward * (spec.Thrust / m);

                float sp = v.Magnitude;
                if (sp > 1e-6f) a = a - v.Normalized * (k * sp * sp);

                v = v + a * h;
                Vec3 pNext = p + v * h;

                // Terrain. Queried per segment, so the first thing the round
                // touches is the answer - a hill between here and the ballistic
                // ground intercept wins, exactly as Physics.Linecast would have
                // it. This replaces HUDBombingState's SplitSearchTrajectory
                // binary search, which exists only because its 32 coarse
                // growing steps are too sparse to linecast end to end.
                Vec3 hit;
                if (ground(p, pNext, out hit))
                {
                    impact = hit;
                    timeOfFlight = t + h * ((hit - p).Magnitude
                                        / Math.Max((pNext - p).Magnitude, 1e-6f));
                    impactSpeed = v.Magnitude;
                    return true;
                }

                p = pNext;
                if (t < spec.BurnTime)
                {
                    m -= burnRate * h;
                    if (m < spec.Mass - spec.FuelMass) m = spec.Mass - spec.FuelMass;
                }
                t += h;
            }
            return false;
        }

        /// <summary>
        /// Rotate <paramref name="v"/> about <paramref name="axis"/> by
        /// <paramref name="degrees"/> (Rodrigues).  Used only by the
        /// conditioning probe.
        /// </summary>
        public static Vec3 RotateAbout(Vec3 v, Vec3 axis, float degrees)
        {
            var k = axis.Normalized;
            double r = degrees * Math.PI / 180.0;
            float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
            return v * c + Vec3.Cross(k, v) * s + k * (Vec3.Dot(k, v) * (1f - c));
        }

        /// <summary>
        /// The text the HUD shows.  Kept here, with the arithmetic, so the
        /// fixture can assert that an ill-conditioned solution never renders a
        /// number that looks like an answer.
        /// </summary>
        public static string ReadoutFor(Solution sol, RocketSpec spec)
        {
            switch (sol.Verdict)
            {
                case SolutionVerdict.Valid:
                    return $"{spec.ShortName} ToF {sol.TimeOfFlight:F1}";
                case SolutionVerdict.IllConditioned:
                    // *** NO NUMBER. *** The whole point of the refusal is that
                    // a figure here would be read as a solution.
                    return $"{spec.ShortName} NO SOL";
                case SolutionVerdict.NoImpact:
                    return $"{spec.ShortName} ---";
                default:
                    return "";
            }
        }

        // ===================================================================
        // *** - THE LOCKED-TARGET AIM SOLUTION. THE PRIMARY MODE. ***
        // ===================================================================
        //
        // THE OWNER CHANGED THE QUESTION, AND THAT IS WHY THIS EXISTS
        // -----------------------------------------------------------
        //   "i think the pipper should be on by default and track specifically
        //    to a locked targed if you have one like the gun does"
        //
        // The ground CCIP above answers "WHERE WILL THESE LAND", and near level
        // that question is genuinely close to unanswerable: the path runs almost
        // parallel to the ground, so the impact point slides 124-406 m per degree
        // of pitch (the table in the header). The refusal is correct and it
        // stays.
        //
        // *** A LOCKED TARGET ASKS A DIFFERENT AND FAR BETTER CONDITIONED
        // QUESTION: "WHERE DO I POINT TO HIT THAT". ***  The range is KNOWN, so
        // the unknown is an ANGLE rather than a distance, and the ill-conditioned
        // direction of the old problem - impact distance against attitude -
        // simply does not appear. Formally the old problem evaluated
        // range(theta), whose derivative blows up as the trajectory flattens
        // against the ground; this one inverts it and evaluates theta(range),
        // whose derivative is the RECIPROCAL and is therefore smallest exactly
        // where the other was largest. Near level is the EASY case here.
        //
        // That is also why `HUDBoresightState` can serve guns at any attitude:
        // it is solving this problem, not the CCIP one. We cannot route a rocket
        // to it - `ControlsFilter.CalcAim` returns immediately on
        // `muzzleVelocity == 0` and both rockets ship 0, so the lead pip is
        // unreachable, and its gun solution is a constant-velocity straight line
        // besides. So the same question gets answered here, with the rocket's own
        // motor curve.
        //
        // THE METHOD
        // ----------
        // A two-level fixed point, because time of flight and aim direction each
        // depend on the other:
        //
        //   outer: predict the target forward by the current time-of-flight
        //          estimate, P = targetPos + targetVel*t   (the LEAD)
        //   inner: bisect launch elevation until the trajectory's altitude at
        //          P's horizontal range equals P's altitude
        //   then:  take t from that trajectory and repeat
        //
        // The inner function - altitude at a fixed horizontal range, as a
        // function of elevation - is monotonically increasing over the usable
        // band, which is what makes bisection the right tool and makes the answer
        // unique. The SAME `Integrate`-style dynamics are used as the ground
        // CCIP: thrust along the held body axis for burnTime with the mass
        // draining, then coast, with quadratic drag. One solver, one set of
        // physics, two questions.
        //
        // WHAT IS STILL REFUSED, AND WHY EACH REFUSAL IS REAL
        // ---------------------------------------------------
        //   StaleTrack  the caller could not vouch for the target's position.
        //               `Aircraft.NetworkHQ.IsTargetPositionAccurate` is the
        //               engine's own precondition and `HUDBoresightState.
        //               DisplayLead` refuses on it too - a datalink contact
        //               decayed to `lastKnownPosition` must not get a pipper.
        //   OutOfRange  beyond the weapon's own serialized maxRange.
        //   NoSolution  no elevation in +-85 deg reaches it, or the fixed point
        //               did not converge to within AimMissTolerance.
        //   Masked      terrain between here and the intercept. Uses the SAME
        //               Physics.Linecast the ground CCIP uses, so the two marks
        //               cannot disagree about where the ground is.
        //
        // NOTE the conditioning refusal is deliberately ABSENT from this mode and
        // that is not an oversight: there is no ill-conditioned direction left to
        // refuse. `MetresPerDegree` is still REPORTED (it is the useful "how
        // accurately must I point" figure, ~R*pi/180) but it is not a gate.

        /// <summary>Outer fixed-point iterations on time of flight. 3 converges
        /// the lead to well under a metre for anything a helicopter is shooting
        /// at; the fixture measures it (L5).</summary>
        public const int AimIterations = 3;

        /// <summary>Inner bisection steps on elevation. 18 over a 170-degree
        /// bracket is 0.00065 deg, far finer than the aircraft can be pointed.</summary>
        public const int AimBisectIterations = 18;

        /// <summary>Elevation bracket, degrees either side of horizontal.</summary>
        public const float AimElevLimitDeg = 85.0f;

        /// <summary>
        /// The converged solution must pass this close to the predicted
        /// intercept or it is reported as NoSolution rather than drawn. This is
        /// a CONVERGENCE check on our own arithmetic, not a dispersion estimate -
        /// a mark drawn from a fixed point that did not converge is a mark with
        /// no defined meaning.
        /// </summary>
        public const float AimMissTolerance = 10.0f;

        /// <summary>
        /// Terrain struck more than this far short of the intercept counts as
        /// masking. Slack, because the engine's terrain collider and the
        /// intercept point can legitimately disagree by a few metres right at a
        /// ground target's own feet - which is where most of these shots go.
        /// </summary>
        public const float AimMaskClearance = 30.0f;

        public enum AimVerdict
        {
            /// <summary>A converged, unmasked aim direction. Draw it.</summary>
            Valid = 0,
            /// <summary>No elevation reaches it, or the fixed point did not converge.</summary>
            NoSolution = 1,
            /// <summary>Beyond the weapon's own serialized maxRange.</summary>
            OutOfRange = 2,
            /// <summary>*** The caller could not vouch for the target position. ***</summary>
            StaleTrack = 3,
            /// <summary>Terrain between the launcher and the intercept.</summary>
            Masked = 4,
            /// <summary>Unusable spec, degenerate attitude or a null delegate.</summary>
            BadInput = 5,
        }

        /// <summary>The lock-on answer, with everything needed to draw or refuse it.</summary>
        public struct AimSolution
        {
            public AimVerdict Verdict;
            /// <summary>Unit vector: the launcher axis that produces a hit.</summary>
            public Vec3 AimDirection;
            /// <summary>
            /// *** THE THING THE HUD DRAWS. *** The aim direction projected out
            /// to the intercept's own range, so putting the launcher axis mark on
            /// it is the same as flying the required attitude - which is exactly
            /// how the gun's boresight-onto-lead presentation works.
            /// </summary>
            public Vec3 AimPoint;
            /// <summary>Where the target is predicted to BE at impact (the lead).</summary>
            public Vec3 InterceptPoint;
            public float TimeOfFlight;
            /// <summary>Launcher-to-intercept distance, metres.</summary>
            public float InterceptRange;
            /// <summary>Angle between the CURRENT launcher axis and AimDirection.</summary>
            public float AngleOffDeg;
            /// <summary>Converged residual of the fixed point, metres.</summary>
            public float MissMetres;
            /// <summary>
            /// Reported, NOT gated: how far the impact point moves per degree of
            /// aim error at this range. The honest "how accurately must I point"
            /// figure, and the quantity the ground CCIP had to refuse on.
            /// </summary>
            public float MetresPerDegree;
            public bool ShouldDraw { get { return Verdict == AimVerdict.Valid; } }
        }

        /// <summary>
        /// *** SOLVE "WHERE DO I POINT TO HIT THAT". *** See the block comment
        /// above for why this is well posed where the ground CCIP is not.
        /// </summary>
        /// <param name="trackIsAccurate">
        /// The caller's answer to Aircraft.NetworkHQ.IsTargetPositionAccurate.
        /// Passed in rather than imported, for the same reason the terrain query
        /// is: the whole solver stays executable off a plain .NET runtime.
        /// </param>
        /// <param name="ground">
        /// Optional. When supplied, the converged trajectory is checked for
        /// terrain masking with the engine's own Linecast. Null skips the check
        /// (the fixture exercises both).
        /// </param>
        public static AimSolution SolveLockedAim(RocketSpec spec,
                                                 Vec3 launchPos,
                                                 Vec3 carrierVelocity,
                                                 Vec3 bodyForward,
                                                 Vec3 targetPos,
                                                 Vec3 targetVelocity,
                                                 Func<float, float> airDensityAt,
                                                 bool trackIsAccurate,
                                                 SegmentQuery ground = null)
        {
            var sol = new AimSolution { Verdict = AimVerdict.BadInput };

            if (!spec.IsValid || airDensityAt == null) return sol;
            if (bodyForward.Magnitude < 1e-4f) return sol;
            var fwdNow = bodyForward.Normalized;

            // *** THE ENGINE'S OWN PRECONDITION, FIRST. *** A contact that has
            // decayed to lastKnownPosition is not a target you may draw a pipper
            // against, and the gun refuses on exactly this test.
            if (!trackIsAccurate)
            {
                sol.Verdict = AimVerdict.StaleTrack;
                return sol;
            }

            Vec3 toTarget = targetPos - launchPos;
            float range0 = toTarget.Magnitude;
            if (range0 < 1f) return sol;                 // degenerate, BadInput
            if (range0 > spec.MaxRange)
            {
                sol.Verdict = AimVerdict.OutOfRange;
                sol.InterceptRange = range0;
                return sol;
            }

            // Seed the time of flight from the straight-line range at a rough
            // average speed. The outer loop corrects this; it only has to be
            // close enough for the first lead not to be absurd.
            float t = range0 / 500f;
            Vec3 intercept = targetPos;
            Vec3 aimDir = fwdNow;
            float tofFinal = 0f;
            bool converged = false;

            for (int outer = 0; outer < AimIterations; outer++)
            {
                intercept = targetPos + targetVelocity * t;

                Vec3 rel = intercept - launchPos;
                var horiz = new Vec3(rel.X, 0f, rel.Z);
                float rh = horiz.Magnitude;
                Vec3 hdir;
                if (rh < 1e-3f)
                {
                    // Straight up or straight down. There is no horizontal
                    // problem to solve; keep the current heading so the
                    // elevation bisection still has a well-defined plane.
                    var fh = new Vec3(fwdNow.X, 0f, fwdNow.Z);
                    if (fh.Magnitude < 1e-3f) return sol;
                    hdir = fh.Normalized;
                    rh = 1e-3f;
                }
                else
                {
                    hdir = horiz.Normalized;
                }

                // ---- INNER: bisect elevation. f(theta) = altitude at range rh
                // minus the intercept's altitude, monotonically increasing.
                //
                // ⚠ THE BRACKET IS BUILT FROM THE LINE OF SIGHT, NOT FROM A
                // FIXED +-85 deg. A fixed wide bracket does not work and the
                // fixture caught it: at -85 deg the round makes almost no
                // horizontal progress, never reaches range rh inside
                // MaxFlightSeconds, and AltitudeAtRange correctly returns its
                // "never got there" sentinel - which is a LARGE POSITIVE number.
                // So f(-85) came out POSITIVE, the bracket test
                // `fLo > 0 -> unreachable` fired, and every shot in the envelope
                // was reported NoSolution. The sentinel is only meaningful on the
                // HIGH side.
                //
                // The physical bracket is exact and much tighter: gravity only
                // ever pulls the round DOWN relative to the launch axis, so the
                // required elevation is always at or ABOVE the line of sight.
                // Start lo at the LOS elevation (which always reaches the range,
                // because that is where the target is) and walk hi up until the
                // trajectory passes above the target. Both walks are bounded.
                float elevLos = (float)(Math.Atan2(rel.Y, rh) * 180.0 / Math.PI);
                float lo = Math.Max(-AimElevLimitDeg, Math.Min(AimElevLimitDeg, elevLos));
                float fLo = AltitudeAtRange(spec, launchPos, carrierVelocity, hdir, lo,
                                            rh, airDensityAt, out float tLo) - intercept.Y;
                for (int g = 0; fLo > 0f && lo > -AimElevLimitDeg && g < 24; g++)
                {
                    lo = Math.Max(-AimElevLimitDeg, lo - 4f);
                    fLo = AltitudeAtRange(spec, launchPos, carrierVelocity, hdir, lo,
                                          rh, airDensityAt, out tLo) - intercept.Y;
                }
                float hi = Math.Min(AimElevLimitDeg, lo + 2f);
                float fHi = AltitudeAtRange(spec, launchPos, carrierVelocity, hdir, hi,
                                            rh, airDensityAt, out float tHi) - intercept.Y;
                for (int g = 0; fHi < 0f && hi < AimElevLimitDeg && g < 60; g++)
                {
                    hi = Math.Min(AimElevLimitDeg, hi + 2f);
                    fHi = AltitudeAtRange(spec, launchPos, carrierVelocity, hdir, hi,
                                          rh, airDensityAt, out tHi) - intercept.Y;
                }
                if (fLo > 0f || fHi < 0f)
                {
                    // Not bracketed even after both walks: no elevation in the
                    // band puts the round through that point. A genuinely
                    // unreachable shot.
                    sol.Verdict = AimVerdict.NoSolution;
                    sol.InterceptRange = range0;
                    return sol;
                }

                float mid = 0.5f * (lo + hi), tMid = tLo;
                for (int b = 0; b < AimBisectIterations; b++)
                {
                    mid = 0.5f * (lo + hi);
                    float tThis;
                    float fMid = AltitudeAtRange(spec, launchPos, carrierVelocity, hdir, mid,
                                                 rh, airDensityAt, out tThis) - intercept.Y;
                    // Only keep a time from a trajectory that actually GOT there;
                    // the sentinel branch reports 0 and must not become the ToF.
                    if (tThis > 0f) tMid = tThis;
                    if (fMid < 0f) lo = mid; else hi = mid;
                }

                aimDir = DirectionFrom(hdir, mid);
                tofFinal = tMid > 0f ? tMid : t;
                t = tofFinal;
                converged = true;
            }

            if (!converged)
            {
                sol.Verdict = AimVerdict.NoSolution;
                return sol;
            }

            // ---- The residual. Re-fly the converged shot and take the closest
            // approach to the predicted intercept. This is the ONLY statement
            // that decides whether the fixed point actually solved the problem,
            // so it re-flies the same dynamics rather than trusting the loop.
            float miss = ClosestApproach(spec, launchPos, carrierVelocity, aimDir,
                                         intercept, airDensityAt, out float tClose);
            sol.AimDirection = aimDir;
            sol.InterceptPoint = intercept;
            sol.InterceptRange = (intercept - launchPos).Magnitude;
            sol.AimPoint = launchPos + aimDir * sol.InterceptRange;
            sol.TimeOfFlight = tClose > 0f ? tClose : tofFinal;
            sol.MissMetres = miss;
            sol.AngleOffDeg = AngleBetweenDeg(fwdNow, aimDir);
            // R * pi/180: metres of impact movement per degree of aim error.
            sol.MetresPerDegree = sol.InterceptRange * 0.0174532925f;

            if (miss > AimMissTolerance)
            {
                sol.Verdict = AimVerdict.NoSolution;
                return sol;
            }

            // ---- Terrain masking, with the engine's own query.
            if (ground != null)
            {
                Vec3 hit;
                if (TrajectoryHitsTerrain(spec, launchPos, carrierVelocity, aimDir,
                                          sol.TimeOfFlight, airDensityAt, ground, out hit)
                    && (hit - sol.InterceptPoint).Magnitude > AimMaskClearance)
                {
                    sol.Verdict = AimVerdict.Masked;
                    return sol;
                }
            }

            sol.Verdict = AimVerdict.Valid;
            return sol;
        }

        /// <summary>
        /// Altitude the round reaches at horizontal range <paramref name="rangeH"/>
        /// along <paramref name="hdir"/>, launched at <paramref name="elevDeg"/>.
        ///
        /// Terrain is deliberately IGNORED here: this is the inner function of a
        /// root find, and a trajectory that clips a hill on its way to a low
        /// elevation still has to report its (negative) altitude so the
        /// bisection stays monotonic. Masking is checked once, afterwards, on the
        /// converged answer.
        /// </summary>
        public static float AltitudeAtRange(RocketSpec spec,
                                             Vec3 launchPos,
                                             Vec3 carrierVelocity,
                                             Vec3 hdir,
                                             float elevDeg,
                                             float rangeH,
                                             Func<float, float> airDensityAt,
                                             out float timeAtRange)
        {
            timeAtRange = 0f;
            Vec3 dir = DirectionFrom(hdir, elevDeg);

            Vec3 v = carrierVelocity + dir * spec.RailSpeed;
            Vec3 p = launchPos;
            float m = spec.Mass;
            float burnRate = spec.FuelMass / spec.BurnTime;
            float h = StepSeconds;
            float t = 0f;
            float sPrev = 0f;
            int guard = (int)(MaxFlightSeconds / h) + 2;

            for (int i = 0; i < guard; i++)
            {
                if (t >= MaxFlightSeconds) break;

                float rho = airDensityAt(p.Y);
                float k = 0.5f * spec.DragCoef * rho * spec.FinArea / m;

                Vec3 a = new Vec3(0f, -Gravity, 0f);
                if (t < spec.BurnTime) a = a + dir * (spec.Thrust / m);
                float sp = v.Magnitude;
                if (sp > 1e-6f) a = a - v.Normalized * (k * sp * sp);

                v = v + a * h;
                Vec3 pNext = p + v * h;

                float sNext = Vec3.Dot(pNext - launchPos, hdir);
                if (sNext >= rangeH)
                {
                    float span = sNext - sPrev;
                    float f = span > 1e-6f ? (rangeH - sPrev) / span : 0f;
                    timeAtRange = t + h * f;
                    return p.Y + (pNext.Y - p.Y) * f;
                }

                p = pNext;
                sPrev = sNext;
                if (t < spec.BurnTime)
                {
                    m -= burnRate * h;
                    if (m < spec.Mass - spec.FuelMass) m = spec.Mass - spec.FuelMass;
                }
                t += h;
            }

            // Never got there inside the time limit - which is what a near
            // vertical shot does. Returning a very large altitude keeps
            // f(theta) monotonically increasing, so the bisection walks DOWN
            // toward the lowest elevation that actually reaches the range
            // instead of losing its bracket.
            timeAtRange = 0f;
            return 1e9f;
        }

        /// <summary>
        /// Closest approach of the converged trajectory to <paramref name="aimAt"/>,
        /// metres, and the time it happens. The convergence check.
        /// </summary>
        public static float ClosestApproach(RocketSpec spec,
                                             Vec3 launchPos,
                                             Vec3 carrierVelocity,
                                             Vec3 dir,
                                             Vec3 aimAt,
                                             Func<float, float> airDensityAt,
                                             out float timeAtClosest)
        {
            timeAtClosest = 0f;
            Vec3 v = carrierVelocity + dir * spec.RailSpeed;
            Vec3 p = launchPos;
            float m = spec.Mass;
            float burnRate = spec.FuelMass / spec.BurnTime;
            float h = StepSeconds;
            float t = 0f;
            float best = (p - aimAt).Magnitude;
            int guard = (int)(MaxFlightSeconds / h) + 2;

            for (int i = 0; i < guard; i++)
            {
                if (t >= MaxFlightSeconds) break;
                float rho = airDensityAt(p.Y);
                float k = 0.5f * spec.DragCoef * rho * spec.FinArea / m;
                Vec3 a = new Vec3(0f, -Gravity, 0f);
                if (t < spec.BurnTime) a = a + dir * (spec.Thrust / m);
                float sp = v.Magnitude;
                if (sp > 1e-6f) a = a - v.Normalized * (k * sp * sp);
                v = v + a * h;
                Vec3 pNext = p + v * h;

                // Distance from the segment p->pNext to the aim point, so a
                // 20 ms step cannot manufacture a miss out of its own coarseness.
                Vec3 seg = pNext - p;
                float segLen2 = seg.SqrMagnitude;
                float u = segLen2 > 1e-9f
                    ? Vec3.Dot(aimAt - p, seg) / segLen2
                    : 0f;
                if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
                float d = ((p + seg * u) - aimAt).Magnitude;
                if (d < best)
                {
                    best = d;
                    timeAtClosest = t + h * u;
                }

                p = pNext;
                if (t < spec.BurnTime)
                {
                    m -= burnRate * h;
                    if (m < spec.Mass - spec.FuelMass) m = spec.Mass - spec.FuelMass;
                }
                t += h;
            }
            return best;
        }

        /// <summary>
        /// Does the converged trajectory strike terrain before
        /// <paramref name="untilSeconds"/>?  Uses the caller's Linecast, so our
        /// masking test and the game agree about what terrain is.
        /// </summary>
        public static bool TrajectoryHitsTerrain(RocketSpec spec,
                                                  Vec3 launchPos,
                                                  Vec3 carrierVelocity,
                                                  Vec3 dir,
                                                  float untilSeconds,
                                                  Func<float, float> airDensityAt,
                                                  SegmentQuery ground,
                                                  out Vec3 hit)
        {
            hit = Vec3.Zero;
            if (ground == null) return false;
            Vec3 v = carrierVelocity + dir * spec.RailSpeed;
            Vec3 p = launchPos;
            float m = spec.Mass;
            float burnRate = spec.FuelMass / spec.BurnTime;
            float h = StepSeconds;
            float t = 0f;
            float limit = untilSeconds > 0f ? untilSeconds : MaxFlightSeconds;
            int guard = (int)(MaxFlightSeconds / h) + 2;

            for (int i = 0; i < guard; i++)
            {
                if (t >= limit) return false;
                float rho = airDensityAt(p.Y);
                float k = 0.5f * spec.DragCoef * rho * spec.FinArea / m;
                Vec3 a = new Vec3(0f, -Gravity, 0f);
                if (t < spec.BurnTime) a = a + dir * (spec.Thrust / m);
                float sp = v.Magnitude;
                if (sp > 1e-6f) a = a - v.Normalized * (k * sp * sp);
                v = v + a * h;
                Vec3 pNext = p + v * h;
                if (ground(p, pNext, out hit)) return true;
                p = pNext;
                if (t < spec.BurnTime)
                {
                    m -= burnRate * h;
                    if (m < spec.Mass - spec.FuelMass) m = spec.Mass - spec.FuelMass;
                }
                t += h;
            }
            return false;
        }

        /// <summary>Unit vector at <paramref name="elevDeg"/> above the horizontal
        /// direction <paramref name="hdir"/>.</summary>
        public static Vec3 DirectionFrom(Vec3 hdir, float elevDeg)
        {
            var h = new Vec3(hdir.X, 0f, hdir.Z).Normalized;
            double r = elevDeg * Math.PI / 180.0;
            float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
            return new Vec3(h.X * c, s, h.Z * c).Normalized;
        }

        /// <summary>Angle between two vectors, degrees. Clamped, so float noise
        /// at 0 and 180 cannot produce a NaN in a HUD readout.</summary>
        public static float AngleBetweenDeg(Vec3 a, Vec3 b)
        {
            float ma = a.Magnitude, mb = b.Magnitude;
            if (ma < 1e-6f || mb < 1e-6f) return 0f;
            float c = Vec3.Dot(a, b) / (ma * mb);
            if (c > 1f) c = 1f; else if (c < -1f) c = -1f;
            return (float)(Math.Acos(c) * 180.0 / Math.PI);
        }

        /// <summary>
        /// The lock-on readout.  Same honesty rule as ReadoutFor: a refused
        /// solution renders NO NUMBER that could be read as an answer, so the
        /// time of flight appears only on a Valid verdict.
        /// </summary>
        public static string AimReadoutFor(AimSolution sol, RocketSpec spec)
        {
            switch (sol.Verdict)
            {
                case AimVerdict.Valid:
                    return $"{spec.ShortName} LOCK  ToF {sol.TimeOfFlight:F1}  "
                         + $"{sol.InterceptRange:F0}m";
                case AimVerdict.OutOfRange:
                    // The RANGE is not the solution and is honest to show - it is
                    // measured, not solved, and it tells him how much to close.
                    return $"{spec.ShortName} OUT OF RANGE {sol.InterceptRange:F0}m";
                case AimVerdict.Masked:
                    return $"{spec.ShortName} LOCK  MASKED";
                case AimVerdict.StaleTrack:
                    return $"{spec.ShortName} LOCK  NO TRACK";
                case AimVerdict.NoSolution:
                    return $"{spec.ShortName} LOCK  NO SOL";
                default:
                    return "";
            }
        }
    }
}
