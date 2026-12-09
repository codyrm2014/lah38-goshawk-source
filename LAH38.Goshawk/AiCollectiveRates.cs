using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE COLLECTIVE-RATE ARITHMETIC, PURE. ***
    ///
    /// Imports `System` and nothing else - no UnityEngine, no BepInEx, no game
    /// assembly - so it can be linked into a standalone unit test and
    /// execute every rule on a plain .NET runtime with no game installed. There
    /// is exactly one copy of this arithmetic in the repository and the fixture
    /// compiles the same bytes the plugin ships.
    ///
    /// ⚠⚠ WHY THE RATE INSTRUMENT MUST NOT BE BOUNDED BY THE THING IT MEASURES.
    /// The open question is whether the AI's RAW collective command ever
    /// descends faster than the engine's own 1.0/s. An instrument that clamped
    /// its own reading to 1.0/s - or that reported a per-frame DELTA instead of
    /// a per-second RATE - could never answer it, and would be green forever.
    /// A unit test asserts a 1.0 -> 0.0 step across one
    /// 60 Hz frame reads as 60.0/s, so a future clamp on the reading goes RED.
    /// </summary>
    internal static class AiCollectiveRates
    {
        // ====================================================================
        // *** THE TWO SERIALIZED FIELDS THE WHOLE LIMITER IS DERIVED
        //     FROM, AND THEY LIVE HERE SO THE FIXTURE CAN EXECUTE THE
        //     DERIVATION RATHER THAN RE-TYPE ITS ANSWER. ***
        //
        // ⚠ THEY USED TO LIVE IN AiCollective.cs, WHICH THE FIXTURE CANNOT
        // COMPILE (UnityEngine, HarmonyLib, Assembly-CSharp). So the 0.857
        // ceiling - the project's flagship "derived, not typed" value - was
        // never once checked by an executable. `AiCollective` now delegates to
        // these, and a unit test re-derives both numbers from the two inputs
        // and asserts the division, so a future edit to
        // either field moves the gate instead of moving silently.
        // ====================================================================

        /// <summary>Our `AutopilotHelo.hoverController.hoverThrottle`, authored
        /// in GoshawkBuild.cs and gated there (build item 10).</summary>
        internal const float HoverThrottleOurs = 0.30f;

        /// <summary>`AttackHelo1.prefab`'s serialized `hoverThrottle`.
        /// AttackHelo1 IS the SAH-46 Chicane, verified from `unitName:`. It is
        /// the right comparator because its `compoundHelo` is FALSE like ours,
        /// so it takes the same unclamped branch of `AutoAim`.</summary>
        internal const float HoverThrottleChicane = 0.35f;

        /// <summary>`AutopilotHelo.AutoAim`'s own collective slew limit, per
        /// second, read off the engine. Not a tuning parameter of ours.</summary>
        internal const float EngineRatePerSec = 1.0f;

        // ====================================================================
        // *** THE BOTTOM OF THE RANGE, AND IT IS THE SAME SHAPE OF
        //     COMPARATOR DEFECT AS THE CEILING WAS. ***
        //
        // `RotorShaft.RotorPhysics` (RotorShaft.cs:516-517) maps the AI's lever
        // onto actual blade pitch like this:
        //
        //      swashPlateCollective += Clamp(num - swashPlateCollective,
        //                                    -maxInputRate*dt, +maxInputRate*dt)
        //      swashPlateCollective  = Clamp(swashPlateCollective + collectiveMin,
        //                                    collectiveMin, 1.1f)
        //
        // `collectiveMin` is RE-ADDED EVERY PHYSICS FRAME, so it is an OFFSET
        // and not merely a clamp: the settled applied collective is
        // `stick + collectiveMin`, floored at `collectiveMin`. That is not our
        // reading of it - a standalone simulation executes the engine's own
        // accumulator arithmetic directly and prints the fixed point it
        // settles at, and it is a gated fixture.
        //
        //   ours        collectiveMin -0.1   stick 0.000 -> applied -0.100 (-1.20 deg)
        //   Chicane     collectiveMin  0.0   stick 0.000 -> applied  0.000 ( 0.00 deg)
        //
        // ⇒ **AT LEVER ZERO OUR ROTOR SITS AT NEGATIVE BLADE PITCH AND THE
        // COMPARATOR'S SITS AT ZERO.** The engine's AI expressions drive the
        // lever to 0.000 freely (both paths; measured on 5,481 telemetry rows),
        // and on the only helicopters that expression has ever been tuned
        // against, lever 0.000 means "no blade pitch". On ours it means
        // "inverted blade pitch". That is the bottom-of-range twin of the
        // ceiling defect: the engine assumes a property of the comparator that
        // our authoring does not have.
        //
        // AND IT IS WHAT THE OWNER REPRODUCED ON HIS OWN STICK:
        //     "the only thing that routinely forces a barrel roll is droping
        //      collective to zero in forward flight"
        //     "only roll if im at a collective that i have to keep the nose
        //      down myself, so like 80 and above, and low speed doesnt have
        //      enough power to roll it so below like 120 its fine"
        // ====================================================================

        /// <summary>Our `RotorShaft.collectiveMin`, serialized at
        /// `LAH38_Goshawk.prefab:34419`.</summary>
        internal const float CollectiveMinOurs = -0.1f;

        /// <summary>`AttackHelo1.prefab:41019`'s `RotorShaft.collectiveMin`.
        /// AttackHelo1 IS the SAH-46 Chicane and is the right comparator for
        /// the same reason it is the right comparator for the ceiling: its
        /// `compoundHelo` is FALSE like ours, so it takes the same unclamped
        /// branch of `AutoAim` and its AI is given the same lever range.
        /// ⚠ The UH-90 Ibis is ALSO -0.1 - but it is `compoundHelo` true, so
        /// the engine clamps its collective to 0.5 above 80 m/s and its AI
        /// never rides the bottom of the range at speed. It is not comparable
        /// here, exactly as it was not comparable for the ceiling.</summary>
        internal const float CollectiveMinChicane = 0.0f;

        /// <summary>
        /// *** THE FLOOR ON THE AI's COMMANDED COLLECTIVE, DERIVED. ***
        ///
        /// The lever offset that cancels our rotor's negative collective bias,
        /// i.e. the stick value at which OUR applied blade collective equals
        /// the applied blade collective the COMPARATOR gets at ITS floor:
        ///
        ///     stick + CollectiveMinOurs = CollectiveMinChicane
        ///     Floor = CollectiveMinChicane - CollectiveMinOurs
        ///           = 0.0 - (-0.1)
        ///           = 0.100
        ///
        /// ⚠⚠ WHY THIS FLOOR COSTS EXACTLY ZERO THRUST, WHICH IS THE WHOLE
        /// REASON IT IS SHIPPABLE AGAINST "a floor that stops them descending,
        /// hiding behind terrain, or landing is provably worse than the rolls".
        /// At the floor the applied blade collective is **0.000, i.e. zero
        /// blade pitch and therefore zero rotor thrust.** The aircraft descends
        /// exactly as fast at lever 0.100 as it did at lever 0.000, because the
        /// only thing between them is NEGATIVE pitch. So this floor:
        ///   * cannot arrest or slow a descent,
        ///   * cannot prevent terrain masking or a dive to cover,
        ///   * cannot hold an aircraft off the ground in the touchdown band
        ///     (owner, independently: "the aircraft still land fine"), and
        ///   * cannot defeat `AutoAim`'s tail-rotor-failure branch, which sets
        ///     `throttle = 0; brake = 1; return` - raising that 0 to 0.100
        ///     still delivers zero thrust.
        /// **0.100 is the UNIQUE value with that property.** Anything higher
        /// buys real thrust and could hold the aircraft up; anything lower
        /// leaves inverted blade pitch reachable. It is therefore not a tuning
        /// choice at all - it is the only floor that is free.
        ///
        /// ⚠ WHAT IT IS CLAIMED TO DO, AND WHAT IT IS NOT CLAIMED TO DO. The
        /// owner set the acceptance criterion himself after watching the AI
        /// nearly save the departure - "i see them actively fighting the roll
        /// when they start to go over til they realize they need to just follow
        /// through, so i think gentler could theoretically fix it enough that
        /// the ai can counter it". So the target is RECOVERABILITY, not
        /// prevention. His own severity scale, in lever-span units:
        ///     span 1.00 (100 -> 0)   worst
        ///     span 0.80 (80 -> 0)    "much lighter"
        ///     span 0.70 (100 -> 30)  "much lighter"
        /// Our AI's worst reachable span is `Ceiling - 0` = 0.857, which sits
        /// ABOVE both of his lighter cases. With the floor it is
        /// `Ceiling - Floor` = **0.757, bracketed by the two spans he calls
        /// "much lighter"**. That is an interpolation on HIS OWN reported
        /// severities, not an aerodynamic model, and it is stated as such:
        /// **the floor is expected to make the departure recoverable, not to
        /// make it disappear.** A surviving wobble that the AI catches is the
        /// success case.
        /// </summary>
        internal static float Floor => CollectiveMinChicane - CollectiveMinOurs;

        /// <summary>
        /// ⚠⚠⚠ *** THE FLOOR IS REVERTED. IT IS INERT BY DEFAULT AND THE
        /// DERIVATION ABOVE IS RETAINED UNCHANGED, BECAUSE THE DERIVATION WAS
        /// NOT WHAT WAS WRONG. ***
        ///
        /// OWNER, after flying the floor build (`311961f4`), verbatim:
        ///     "almost all barrel rolled over the top of the hill both going
        ///      there and back, there was a lot of turning barrel rolls too and
        ///      they crashed a lot. landings still work"
        ///
        /// On the PREVIOUS build (`987ec15d`) he reported "launched
        /// missiles banked right ... and did not roll on the turn". **The floor
        /// is the only flight-affecting change between those two builds** - the
        /// other commits are the legend patch registration and docs. So the
        /// TURN case regressed, and the floor is the only candidate.
        ///
        /// ⚠⚠ AND THE MECHANISM ENGAGED EXACTLY AS SPECIFIED. From 786 parsed
        /// telemetry rows: `floorHits` max **1,683**, `minAppliedLever`
        /// **0.100** on every aircraft, `worstSpan` 0.857 -> 0.757,
        /// `OVERBOUND=0`, rebuilt run detector healthy (median run 0.633 s, 263
        /// completed events). **The floor did what it was designed to do and the
        /// aircraft got worse.** That is the strongest possible refutation: it
        /// is not an implementation defect, it is the HYPOTHESIS that was wrong.
        ///
        /// ⇒ THE RETRACTED CLAIM, NAMED SO IT CANNOT BE RE-PROPOSED FROM THE
        /// DERIVATION ALONE: *"at the floor the applied blade collective is
        /// 0.000, so the floor costs EXACTLY ZERO THRUST and therefore cannot
        /// make anything worse."* The thrust arithmetic is still correct and is
        /// not retracted. **The INFERENCE from it is retracted.** Zero thrust is
        /// not zero CONSEQUENCE: a rotor at -1.20 deg of blade pitch is
        /// UNLOADING the disc, and disc unloading is how a rolling moment is
        /// killed. The owner had already described the behaviour the floor
        /// disarmed - "i see them actively fighting the roll when they start to
        /// go over til they realize they need to just follow through". If
        /// negative pitch was part of that fight, raising the reachable minimum
        /// to exactly 0.000 deg took the tool away, and it would show up
        /// SPECIFICALLY on the turn case, which is the roll they were winning.
        /// **That is the leading hypothesis and it is NOT asserted here** - the
        /// evidence that stands without it is the A/B: floor in, turn case
        /// regressed; floor out is the test.
        ///
        /// ⚠ WHY AN ENV FLAG RATHER THAN A DELETION. The derivation, the
        /// `collectiveMin` -0.1-vs-0.0 finding and the whole fixture are
        /// correct and worth keeping, and re-arming must not cost a rebuild
        /// (same reason as `GOSHAWK_MFD_KEEP_LEGEND_ROTATION`). Set
        /// `GOSHAWK_AI_COLLECTIVE_FLOOR=1` to put it back.
        ///
        /// ⚠⚠ THE INSTRUMENT STAYS ARMED AND IS KEYED TO THE *DERIVED* FLOOR,
        /// NOT TO THE APPLIED ONE. `floorHits` and `minAppliedLever` therefore
        /// now measure **the unmodified aircraft** - how often the engine's own
        /// AI would have taken the lever to or below 0.100 - which is the
        /// number that sizes the next lever. Keying them to the applied floor
        /// would make them read 0 on an inert build and measure nothing, which
        /// is "did not run reads as passed" wearing an instrument's clothes.
        /// </summary>
        internal const string FloorArmEnv = "GOSHAWK_AI_COLLECTIVE_FLOOR";

        /// <summary>
        /// Read ONCE at type init. ⚠ Deliberately NOT consulted inside
        /// `LimitAsym`: the floor is a PARAMETER of the limiter exactly as the
        /// ceiling and the down-rate are, so the fixture can sweep BOTH the
        /// inert and the armed configuration in one process. A limiter that
        /// read the environment itself could only ever be tested in whichever
        /// state the test harness happened to launch in.
        /// </summary>
        internal static readonly bool FloorArmed =
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(FloorArmEnv));

        /// <summary>The floor the shipped limiter actually applies: 0.000
        /// (inert) unless re-armed by the environment.</summary>
        internal static float AppliedFloor => FloorArmed ? Floor : 0f;

        /// <summary>
        /// The worst lever span the AI can still command after the DERIVED
        /// floor, which is the quantity the owner's severity reports are
        /// expressed in. ⚠ This is the DESIGN span (0.757) and is kept because
        /// the derivation is kept; what the aircraft actually flies with is
        /// `AppliedWorstSpan`.
        /// </summary>
        internal static float WorstSpan => Ceiling - Floor;

        /// <summary>The worst lever span the AI can command on THIS BUILD -
        /// 0.857 while the floor is inert. This is the one the telemetry line
        /// prints, so `FLOOR 0.000 ... worstSpan=0.857` identifies a reverted
        /// build from the log alone, with no change to the line's shape.
        /// </summary>
        internal static float AppliedWorstSpan => Ceiling - AppliedFloor;

        /// <summary>
        /// The ceiling on the AI's commanded collective, DERIVED: the fraction
        /// that leaves our AI the same thrust-to-hover ratio the engine's AI
        /// gets on the Chicane at full lever. 0.30/0.35 = 0.857.
        /// </summary>
        internal static float Ceiling => HoverThrottleOurs / HoverThrottleChicane;

        /// <summary>
        /// *** THE DOWNWARD RATE BOUND ON THE AI's COLLECTIVE, DERIVED
        /// FROM THE SAME TWO FIELDS AND BY THE SAME ARGUMENT AS THE CEILING. ***
        ///
        /// Rotor thrust is LINEAR in commanded collective in this engine, so
        /// `1/hoverThrottle` is the thrust available at full lever expressed in
        /// hover-weights:
        ///     Chicane   1/0.35 = 2.857 x hover
        ///     ours      1/0.30 = 3.333 x hover
        ///
        /// The engine's +/-1.0/s in `AutoAim` is therefore not a budget in any
        /// physical unit - it is a THRUST-REMOVAL budget, and on the only
        /// helicopter whose AI that expression has ever been tuned against it
        /// removes
        ///     1.0/s x 2.857 hover/lever = 2.857 hover-weights per second.
        /// For our AI to remove thrust at the rate the engine's own code was
        /// written to remove it:
        ///     R x 3.333 = 2.857   =>   R = 0.30/0.35 = 0.857 /s
        ///
        /// ⇒ **The down-rate bound is the SAME ratio as the ceiling, and that
        /// is a consequence of the derivation rather than a coincidence**:
        /// collective is linear in thrust, so restoring the comparator's LEVEL
        /// and restoring the comparator's RATE are the same division. If either
        /// serialized field moves, both re-derive together.
        ///
        /// ⚠⚠ SAID PLAINLY BECAUSE THE OWNER IS OWED IT: this is a 14.3 %
        /// tightening on 1.0/s and **it is not predicted to be felt**. It is
        /// shipped because it is the only re-derivable number available and
        /// because it travels with the UP-rate fix below, which is a strict
        /// authority INCREASE. The number that would justify going lower is
        /// `maxAppliedDownExcursion` / `maxDownRunSec`, which no sortie has
        /// measured yet and which this build's instrument now records.
        /// </summary>
        internal static float DownRatePerSec => HoverThrottleOurs / HoverThrottleChicane;

        /// <summary>
        /// *** THE LIMITER, PURE AND ASYMMETRIC. ***
        ///
        /// Clamp to the ceiling, then bound the DOWNWARD movement only. Upward
        /// movement is returned untouched.
        ///
        /// ⚠⚠ WHY THE ASYMMETRY IS A DEFECT FIX AND NOT A CONCESSION. The
        /// limiter was SYMMETRIC - `Clamp(target - previous, -max, +max)` - so
        /// on the `BoresightAim` path, which is the ATTACK AND EVASION path, we
        /// have been rate-limiting the AI's collective UPWARD at 1.0/s. That is
        /// against the owner's three independent observations that climbing is
        /// fine, against the standing requirement that no limit may make the
        /// break sluggish, and it is a limit the engine itself does not impose
        /// on that path. Removing it gives the AI a single-frame step to the
        /// ceiling while engaged.
        /// ⇒ NET AUTHORITY CHANGE: up goes from 1.0/s to INSTANT, down goes
        /// from 1.0/s to 0.857/s. The break gets faster, not slower, which is
        /// what makes this shippable against "a change that is provably worse
        /// must be declined".
        ///
        /// ⚠ ORDER IS LOAD-BEARING. The ceiling is applied FIRST so the rate
        /// bound walks toward the clamped target rather than toward 1.0;
        /// reversing them lets the lever creep above the ceiling for a tick
        /// every time the command steps.
        ///
        /// ⚠⚠ `floorLevel` IS NOW A PARAMETER AND THE SHIPPED CALLER
        /// PASSES 0.000. It is a parameter rather than a read of
        /// `AiCollectiveRates.Floor` so that the fixture can sweep the inert
        /// and the armed configuration in the SAME process - a limiter that
        /// consulted the environment itself could only be tested in whichever
        /// state the harness launched in, and that is how a reverted feature
        /// goes untested in both of its states.
        /// </summary>
        internal static float LimitAsym(float commanded, float previous, float dt,
                                        float ceiling, float downRatePerSec,
                                        float floorLevel)
        {
            float target = commanded < ceiling ? commanded : ceiling;
            // *** THE DERIVED FLOOR, APPLIED BEFORE THE RATE BOUND. ***
            // ⚠ ORDER: the floor is applied to the TARGET, so the rate bound
            // then walks toward an already-floored value. Applying it after
            // the rate bound would let a ramp pass below the floor for as many
            // ticks as the ramp lasts, which is exactly the window the
            // departure lives in.
            // ⚠⚠ REVERTED. `floorLevel` is 0.000 on the shipped path,
            // so this branch is a no-op for any non-negative command and the
            // AI can reach lever 0.000 (-1.20 deg of blade pitch) again. The
            // ordering above is retained because it is still correct for the
            // armed configuration.
            if (target < floorLevel) target = floorLevel;
            if (!float.IsNaN(previous) && dt > 0f && downRatePerSec > 0f)
            {
                float floor = previous - downRatePerSec * dt;
                if (target < floor) target = floor;     // DOWN is bounded
                // UP is deliberately NOT bounded: no `target > previous + ...`
                // branch exists here, and the fixture asserts its absence by
                // requiring a full-scale pull to arrive in one frame.
            }
            return target < 0f ? 0f : (target > 1f ? 1f : target);
        }

        /// <summary>
        /// DOWNWARD rate of change of the collective, per second, as a POSITIVE
        /// number. 0 when the lever rose, held, or when there is no previous
        /// sample.
        ///
        /// ⚠ `previous` is NaN-SENTINELLED, never 0-sentinelled. A real 0.0 as
        /// "no previous value" makes the first observed frame read as a
        /// full-scale dump, which is the single most likely way this instrument
        /// could manufacture the evidence it exists to look for.
        /// </summary>
        internal static float DownRate(float previous, float current, float dt)
        {
            if (float.IsNaN(previous) || dt <= 0f) return 0f;
            float delta = current - previous;
            return delta < 0f ? -delta / dt : 0f;
        }

        /// <summary>
        /// Was the engine's OWN collective slew limiter railed downward this
        /// frame? `AutopilotHelo.AutoAim`'s last collective statement is
        ///     throttle += Clamp(Clamp01(num8) - throttle, -rate*dt, +rate*dt)
        /// so an observed down-rate sitting ON that limit means the PRE-limiter
        /// demand was steeper than `engineRatePerSec`. It is the only way to see
        /// through that limiter without a transpiler, and it is the evidence for
        /// the steep-raw-command hypothesis on the path the AI spends the whole
        /// transit on.
        ///
        /// `tolerance` is a measurement allowance on a rate the ENGINE sets, not
        /// a tuning constant of ours: a variable frame time makes the observed
        /// quotient land slightly either side of the limit.
        /// </summary>
        internal static bool IsRailedDown(float observedDownRate, float engineRatePerSec,
                                          float tolerance)
        {
            if (engineRatePerSec <= 0f) return false;
            return observedDownRate >= engineRatePerSec * (1f - tolerance);
        }

        /// <summary>
        /// Signed bank angle in degrees from a right-wing vector's world Y,
        /// positive right-wing-DOWN. Split out of the Unity call site so the
        /// trigonometry is testable: "completing a ~90 deg roll BEFORE dumping
        /// is survivable, dumping mid-roll is not" is a claim about this number
        /// coinciding with a large `DownRate`, so a sign error here would
        /// silently invert his hypothesis.
        /// </summary>
        internal static float BankDegFromRightY(float rightY)
        {
            float y = rightY < -1f ? -1f : (rightY > 1f ? 1f : rightY);
            return (float)(-Math.Asin(y) * 180.0 / Math.PI);
        }

        // ---- the phase buckets, as the owner described the triggers ---------
        // Thresholds are DISCRIMINATORS for a log line, not control constants:
        // nothing downstream of them changes any input. They exist so a line
        // says which of his five triggers the aircraft was in.

        internal const float DescendVertSpeedMs = -2f;
        internal const float ClimbVertSpeedMs = 2f;
        internal const float HardTurnBankDeg = 45f;
        internal const float DecelMsPerSec = -2f;
        /// <summary>`AIHeloLandingState.cs:178-196` - `Hover` owns everything
        /// inside 200 m and the direct collective write is under 0.2 radarAlt,
        /// so neither patched method can reach a touchdown. Frames arriving
        /// here inside the band are COUNTED rather than assumed to be zero.</summary>
        internal const float LandingBandMetres = 200f;

        internal static bool IsDescending(float vertSpeedMs)
            => vertSpeedMs < DescendVertSpeedMs;

        internal static bool IsClimbing(float vertSpeedMs)
            => vertSpeedMs > ClimbVertSpeedMs;

        internal static bool IsHardTurn(float bankDeg)
            => (bankDeg < 0f ? -bankDeg : bankDeg) > HardTurnBankDeg;

        internal static bool IsDecelerating(float previousSpeed, float speed, float dt)
        {
            if (float.IsNaN(previousSpeed) || dt <= 0f) return false;
            return (speed - previousSpeed) / dt < DecelMsPerSec;
        }

        internal static bool InLandingBand(float radarAlt)
            => radarAlt < LandingBandMetres;

        /// <summary>
        /// *** THE TOUCHDOWN BAND, AND IT EXISTS BECAUSE THE 200 m
        /// COUNTER TURNED OUT TO DISCRIMINATE NOTHING. ***
        ///
        /// MEASURED on the owner's 865-line sortie: `radarAlt&lt;200` was
        /// **100 % of sampled frames on 706 of the 865 rows**, and its minimum
        /// over the whole log was 46.8 %. A helicopter is always low, so
        /// "inside 200 m" is not a landing discriminator - it is the normal
        /// cruise state, and a counter that reads 100 % everywhere cannot
        /// support the separability claim it was added to support. The 200 m
        /// band is kept because it is the band `Autopilot.Hover` owns in
        /// `AIHeloLandingState`, but THIS is the band that isolates a
        /// touchdown, and it is the one the separability claim is now gated on.
        ///
        /// 5 m is chosen as the band that strictly CONTAINS the engine's own
        /// 0.2-radarAlt direct-write threshold with margin for the skid stance,
        /// so a frame arriving through AutoAim/BoresightAim this low is a
        /// genuine threat to the touchdown phase and nothing else is.
        /// </summary>
        internal const float TouchdownBandMetres = 5f;

        internal static bool InTouchdownBand(float radarAlt)
            => radarAlt < TouchdownBandMetres;

        // ====================================================================
        // *** THE QUANTITY THAT DECIDES THE NEXT BOUND, AND NOBODY HAS
        //     EVER MEASURED IT. ***
        //
        // The engine's collective term on BOTH AI paths contains a ROTOR-DROOP
        // RELAY, not a governor (`AutopilotHelo.cs:76-78` and `:104,188`):
        //      num2 += Min((measuredRPM - nominalRPM) * 1.5, 0)      Boresight
        //      num8 += Min(meanOf(min(RPM - nominalRPM, 0)), 0)      AutoAim
        // With our `RotorShaft.nominalRPM = 430`, the autopilot's own
        // `nominalRPM` is 430 x 1.06 x 0.92 = 419.3, and on the Boresight path
        // the whole `Clamp01` range is crossed by **0.67 RPM of NR** - 0.16 %
        // of nominal. No rotor can sit inside that deadband, so the command
        // chatters between 1.000 and 0.000 at frame rate. That is the shape of
        // the 106 logged `lever=1.000->0.000` lines.
        //
        // ⇒ A RATE BOUND CONVERTS A SQUARE WAVE INTO A RAMP, SO WHAT ACTUALLY
        // HURTS THE AIRFRAME IS NOT THE RATE BUT **HOW FAR THE LEVER GETS
        // DOWN BEFORE THE RELAY FLIPS BACK** - the excursion DEPTH and the run
        // DURATION. Those are what this accumulator records, on the APPLIED
        // lever, so the next sortie can derive a bound instead of assuming one:
        //      required bound <= (ceiling - hoverThrottle) / maxDownRunSec
        // i.e. the rate at which the lever cannot reach the hover requirement
        // within the longest observed relay-OFF run.
        // ====================================================================

        /// <summary>
        /// The collective excursion that costs the aircraft its hover: from the
        /// ceiling down to the fraction that merely holds a hover. DERIVED from
        /// the same two fields. 0.857 - 0.300 = 0.557.
        /// </summary>
        internal static float HoverLossExcursion => Ceiling - HoverThrottleOurs;

        /// <summary>
        /// The down-rate bound implied by an observed relay-OFF run: the rate
        /// at which the lever cannot fall from the ceiling to the hover
        /// requirement inside `runSeconds`. Returns NaN when there is no run to
        /// derive from - a missing measurement must not return a number.
        /// </summary>
        internal static float BoundFromRun(float runSeconds)
        {
            if (runSeconds <= 0f || float.IsNaN(runSeconds)) return float.NaN;
            return HoverLossExcursion / runSeconds;
        }

        /// <summary>
        /// ⚠⚠ THE RUN DETECTOR, REBUILT - THE OLD ONE COULD NOT
        /// TERMINATE A RUN AND THEREFORE MEASURED NOTHING USABLE.
        ///
        /// MEASURED on the owner's log (5,481 telemetry rows): `maxDownRunSec`
        /// read **287.0, 261.7, 237.2, 176.3 and up to 435.8 seconds**. Those
        /// are whole sorties, not dump events, and `impliedBound` therefore
        /// collapsed to a median of **0.010 /s** - an artefact, not a bound.
        ///
        /// THE DEFECT, EXACTLY. The old detector ended a run only when
        /// `lever > runStart`, and `runStart` is set from the first sample of
        /// the run, which on this aircraft is almost always the CEILING. **The
        /// ceiling is the maximum attainable value, so `lever > runStart` is
        /// unsatisfiable and the run could never end.** It also accumulated
        /// time through PLATEAUX, so a lever parked at the ceiling for four
        /// minutes and then dumped reported a four-minute "descent".
        ///
        /// ⇒ A RUN IS NOW A DISCRETE DOWNWARD EVENT WITH A DEFINED START AND
        /// END: it opens on the first strict fall from a local maximum, its
        /// clock advances ONLY on frames in which the lever actually fell, and
        /// it closes on the first strict rise. Depth is measured from the local
        /// maximum the fall began at to the deepest point reached.
        ///
        /// ⚠⚠ AND THE CONSEQUENCE FOR THE BRIEF'S OWN DERIVATION RULE, WHICH
        /// IS WRONG AND MUST NOT BE USED. this fix said that if `maxDownExcursion`
        /// approaches `HoverLossExcursion` the bound must fall to
        /// `HoverLossExcursion / maxDownRunSec`. **That rule is a self-
        /// referential iteration that converges to zero.** Once the delivered
        /// lever is rate-bounded at R, a full excursion E necessarily takes
        /// E/R seconds, so the "implied" next bound is
        /// `HoverLossExcursion / (E/R)` - a fixed fraction of R - and each
        /// sortie ratchets it down again until the AI cannot reduce collective
        /// at all. **`BoundFromRun` is kept only as the instrument it always
        /// was and nothing is sized from it.** The floor, not another rate cut,
        /// is what this pass ships.
        /// </summary>
        internal const float RunNoiseTolerance = 1e-4f;

        /// <summary>
        /// One discrete downward-excursion event. Mutable, passed by ref, pure.
        /// `Open` is false between events.
        /// </summary>
        internal struct DownRun
        {
            public bool Open;
            /// <summary>The local maximum the current fall started from.</summary>
            public float StartLever;
            /// <summary>The previous sample, used to detect the turn.</summary>
            public float PrevLever;
            /// <summary>Seconds spent FALLING in this event - plateaux excluded.</summary>
            public float FallingSeconds;
            /// <summary>Deepest point reached in this event.</summary>
            public float MinLever;
        }

        /// <summary>
        /// Feed one delivered-lever sample to the run detector.
        ///
        /// Returns true exactly once per completed event, with `depth`,
        /// `seconds` and `startLever` describing the event that just CLOSED -
        /// so a caller records maxima of finished events rather than of a run
        /// still in progress. `depth` is `StartLever - MinLever`.
        ///
        /// ⚠⚠⚠ *** `startLever` IS A NEW OUT PARAMETER AND
        /// IT EXISTS BECAUSE THE CALLER WAS RECONSTRUCTING IT AND GETTING A
        /// NUMBER THAT CANNOT EXIST. ***
        ///
        /// OBSERVED on the owner's floor sortie: `DEEPEST startLever` reached
        /// **1.429**. The AI lever is clamped to the 0.857 ceiling and
        /// `swashPlateCollective` to 1.1, so 1.429 is unreachable - and the
        /// owner was right that "it is a number that cannot exist, so something
        /// in the chain is not what we think it is".
        ///
        /// THE CAUSE, EXACTLY, AND IT IS THE INSTRUMENT AND NOT THE AIRCRAFT.
        /// This method RESETS `StartLever` and `MinLever` to NaN before
        /// returning, so the caller could not read either one. It reconstructed
        /// the start lever as `depth + applied`, where `applied` is the sample
        /// ON THE CLOSING FRAME - i.e. the sample that ROSE and thereby ended
        /// the run. That sample is strictly ABOVE the trough, so
        ///     depth + applied  =  (StartLever - MinLever) + applied
        ///                      =  StartLever + (applied - MinLever)
        /// overstates the start lever by exactly the first frame of recovery.
        /// Reproduced arithmetically: depth 0.757 (the design worst span) with
        /// a closing sample of 0.672 gives **1.429** to three decimals.
        ///
        /// ⇒ The event's own `StartLever` is now RETURNED instead of inferred,
        /// so the published number is the local maximum the fall began from and
        /// is bounded above by the ceiling by construction. ⚠ The reported
        /// value WILL be lower than on the previous sortie and that is the fix
        /// landing, not a behaviour change: no control input moved.
        /// </summary>
        internal static bool StepDownRun(ref DownRun r, float lever, float dt,
                                         out float depth, out float seconds,
                                         out float startLever)
        {
            depth = 0f;
            seconds = 0f;
            startLever = float.NaN;
            if (float.IsNaN(r.PrevLever))
            {
                r.PrevLever = lever;
                return false;
            }
            float delta = lever - r.PrevLever;
            bool fell = delta < -RunNoiseTolerance;
            bool rose = delta > RunNoiseTolerance;

            if (fell)
            {
                if (!r.Open)
                {
                    // the event opens at the local maximum we are falling FROM
                    r.Open = true;
                    r.StartLever = r.PrevLever;
                    r.FallingSeconds = 0f;
                    r.MinLever = r.PrevLever;
                }
                if (dt > 0f) r.FallingSeconds += dt;
                if (lever < r.MinLever) r.MinLever = lever;
                r.PrevLever = lever;
                return false;
            }

            if (rose && r.Open)
            {
                // the lever turned: the event is over and is reportable.
                // ⚠ read StartLever BEFORE the reset below. Reading it
                // after is how it became unavailable in the first place.
                depth = r.StartLever - r.MinLever;
                seconds = r.FallingSeconds;
                startLever = r.StartLever;
                r.Open = false;
                r.StartLever = float.NaN;
                r.FallingSeconds = 0f;
                r.MinLever = float.NaN;
                r.PrevLever = lever;
                return depth > 0f && seconds > 0f;
            }

            // a plateau: neither advances the clock nor closes the event
            r.PrevLever = lever;
            return false;
        }

        /// <summary>A fresh detector. `PrevLever` is NaN-sentinelled for the
        /// same reason `DownRate`'s `previous` is: a real 0.0 would make the
        /// first sample look like a full-scale dump.</summary>
        internal static DownRun NewDownRun()
        {
            return new DownRun
            {
                Open = false,
                StartLever = float.NaN,
                PrevLever = float.NaN,
                FallingSeconds = 0f,
                MinLever = float.NaN
            };
        }

        /// <summary>
        /// ⚠ THE GUARD THAT PROVES A SAMPLE INTERVAL WAS ONE FRAME.
        ///
        /// MEASURED DEFECT IN THE INSTRUMENT: `DownRate` divides by the
        /// CURRENT frame's dt, but consecutive samples of one path need not be
        /// consecutive frames - `BoresightAim` ran on 0 frames in 636 of the
        /// 865 logged rows, so the path is intermittent. A command that fell
        /// from 1.000 to 0.000 over two SECONDS of AutoAim flight and was next
        /// seen on the Boresight path therefore also reads exactly 60.0/s,
        /// because the divisor is always one fixed step. **The 60/s figure
        /// cannot distinguish a one-frame chop from an arbitrary gap**, and the
        /// headline number of the whole test-sortie rests on that distinction.
        ///
        /// This is the uncontaminated replacement: a full chop is only counted
        /// when the sample interval really was ONE frame. The gap is measured
        /// from the path's own previous sample time, not assumed.
        /// </summary>
        internal static bool IsOneFrameFullChop(float gapSeconds, float dt,
                                                float previous, float current)
        {
            if (float.IsNaN(previous) || dt <= 0f) return false;
            if (gapSeconds > dt * 1.5f) return false;        // not consecutive
            return (previous - current) > 0.9f;
        }

        /// <summary>
        /// ⚠ THE SECOND MEASURED CONTAMINATION, MADE COUNTABLE.
        ///
        /// On the AutoAim path the engine's own limiter caps its command at
        /// `EngineRatePerSec`, so an observed down-rate above that is NOT
        /// AutoAim. Our own ceiling write can add at most one bound's worth per
        /// frame, so anything above `engine + bound` had a THIRD writer between
        /// the two samples. MEASURED on the owner's log: **51 of 128 distinct
        /// AutoAim peaks sat at exactly 2.000/s** - the signature of AutoAim's
        /// accumulator and our ceiling clamp alternating - and **10 exceeded
        /// 2.1/s**, four of them at radarAlt 0.9-1.4 m, i.e. a touchdown writer
        /// zeroing the lever. Those are not AutoAim rates and must not be
        /// reported as if they were.
        /// </summary>
        internal static bool IsForeignWrite(float observedDownRate,
                                            float engineRatePerSec,
                                            float ourBoundPerSec)
        {
            return observedDownRate > (engineRatePerSec + ourBoundPerSec) * 1.05f;
        }
    }
}
