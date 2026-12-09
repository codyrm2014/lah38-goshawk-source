using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE SPEED CAP AND THE DROOP BOUND, PURE. ***
    ///
    /// Imports `System` and nothing else - no UnityEngine, no BepInEx, no game
    /// assembly - so a standalone unit test can link this file and executes every
    /// derivation on a plain.NET runtime with no game installed. One copy of
    /// the arithmetic in the repository; the fixture compiles the bytes the
    /// plugin ships. Same contract as `AiCollectiveRates`.
    ///
    /// ====================================================================
    /// ⚠⚠⚠ READ THIS FIRST: THE THREE HEADLINE NUMBERS ARE ARTEFACTS OF
    ///     THE EMIT CONDITION AND THE TRUE RATES ARE 3-7x SMALLER.
    /// ====================================================================
    /// The instrument emitted on `newDeepest || now - lastEmit >= 5s`, and
    /// `DeepestVs` was a STATIC global shared by every AI Goshawk in the air.
    /// **668 of the 692 emitted lines - 96.5 % - carry the NEW DEEPEST DESCENT
    /// flag.** The published sample is therefore ~96 % composed of the deepest
    /// descent frames of the sortie, which is the most biased possible subset
    /// for a question about descents. Against the in-code all-frame counters
    /// printed on the same lines (`samples=68527`):
    ///
    ///                              published (692 emitted)   TRUE (68,527 frames)
    ///   num2PreClamp &gt;= 1.0            624/692 = 90 %        17,720 = 25.9 %
    ///   roll command SATURATED         339/692 = 49 %         4,524 =   6.6 %
    ///   droop relay fired               14/692 = 2.0 %           671 =   1.0 %
    ///
    /// ⇒ **THE DIRECTION OF EVERY CONCLUSION SURVIVES; NOT ONE MAGNITUDE
    /// DOES.** "The AI commands full collective almost continuously" is 26 % of
    /// frames, not 90 %. "Authority, not tuning" rests on 6.6 %, not 49 %.
    /// ⚠ And `samples/wallclock` = 68,527/156.8 s = **437 Hz against a 50 Hz
    /// physics step**, so roughly **NINE** AI Goshawks were funnelling into one
    /// set of static counters, one `_lastEmit` and one `DeepestVs`. That is the
    /// defect this change fixes, and it is why "unique tuples" could never have been
    /// events.
    ///
    /// ====================================================================
    /// ⚠⚠ AND THE DROOP TERM THE INSTRUMENT PRINTED IS NOT THE ONE THAT
    ///    RAN. THE BRIEF'S `AutopilotHelo.cs:77` IS THE PATH THAT FIRED ONCE.
    /// ====================================================================
    /// There are TWO droop relays and they are NOT the same expression:
    ///
    ///   BoresightAim, AutopilotHelo.cs:76-77      (via=boresight: 1 sample)
    ///       num5 = meanRPM - nominalRPM
    ///       num2 += Min(num5 * 1.5f, 0f)              coefficient 1.5, NO gate
    ///
    ///   AutoAim,      AutopilotHelo.cs:104 +:186-189 (via=autoaim: 691 samples)
    ///       num2 = mean_i( Min(RPM_i - nominalRPM, 0f) )
    ///       if (radarAlt &gt; 7f) num8 += Min(num2, 0f) coefficient 1.0, GATED
    ///
    /// `DescentRollInstrument` hard-coded `DroopGain = 1.50f` and applied it on
    /// BOTH paths. **The measured peak `droopTerm = -44.849` is 1.5x a quantity
    /// whose real coefficient on the path it was sampled on is 1.0.** The real
    /// AutoAim term at that frame was **-29.9**, and only because `radarAlt`
    /// was 4.8 m. which is BELOW the engine's own 7 m gate, so on that frame
    /// **the engine applied NO droop term at all.** The headline "-44.849
    /// against a command that saturates at 1.0" is an instrument artefact three
    /// ways over: wrong coefficient, wrong path, and a gate the instrument did
    /// not model.
    ///
    /// ⚠⚠ IT IS ALSO NOT A STEP DISCONTINUITY ON THE PATH THAT RAN, AND
    /// ALREADY BOUNDED THE PATH WHERE IT IS ONE. `AutoAim`'s last collective
    /// statement ACCUMULATES - `throttle += Clamp(Clamp01(num8) - throttle,
    /// -1*dt, +1*dt)` - so on 691 of 692 samples the droop term could only ever
    /// produce a **ramp at 1.0/s (0.86 s from the ceiling to zero)**, never a
    /// cliff. `BoresightAim` overwrites with a bare assignment and IS a
    /// one-frame cliff - and this fix shipped `DownRatePerSec = 0.857/s` on BOTH
    /// paths, so **the cliff is already bounded and has been since `987ec15d`.**
    /// What survives is not a cliff but a **LATCH**: the term is so large that
    /// any droop past ~0.86 RPM ramps the command to zero and holds it there
    /// until NR recovers. That is the defect this fix bounds.
    ///
    /// ====================================================================
    /// ⚠⚠⚠ AND THE DROOP EVENTS DO NOT CORRELATE WITH THE DEPARTURES. THE
    ///      SPEED CAP CARRIES THIS PASS ON ITS OWN.
    /// ====================================================================
    /// All 14 rows with a non-zero droop term, from the owner's log:
    ///   * **12 of 14** sit at t = 20.6-20.8 s, speed **3.1-4.3 m/s**, radarAlt
    ///     21 m. That is a single 0.2-second burst during rotor spin-up and
    ///     lift-off, at 6-8 kt. Not a departure.
    ///   * **1 of 14** is t = 113.2: droop -44.849, meanRPM 389, vsAchieved
    ///     **-60.57 m/s at radarAlt 4.8 m**, speed 100.1 m/s. That is the
    ///     **IMPACT**, 0.08 s from ground contact, and its roll rate is
    ///     **4.2 deg/s** - the aircraft was not rolling at all.
    ///   * **1 of 14** is t = 156.8 at 18.1 m/s.
    ///   * **ZERO of 14 coincide with a high roll rate.** The entire
    ///     highest-roll-rate burst of the sortie - 19 samples, t = 116.5-116.8,
    ///     peak **-117.3 deg/s** - carries `droopTerm = 0.000` on every single
    ///     one.
    /// ⇒ **Bounding the droop relay is a correctness fix on a term that is
    /// 210-315x out of scale. It is NOT claimed to reduce the rolls, and the
    /// owner should not be told it will.**
    ///
    /// ====================================================================
    /// ⚠ THE CHICANE LIVES WITH THE IDENTICAL RELAY AND DOES NOT DEPART.
    /// ====================================================================
    /// Both relays are in `AutopilotHelo`, the base engine class, with literal
    /// coefficients - so they are **ENGINE-WIDE**, like the dead integrator.
    /// The SAH-46 Chicane (`AttackHelo1`) is `compoundHelo: false` **like ours**
    /// and therefore takes the *same* unclamped `AutoAim` branch with the *same*
    /// coefficient-1.0 relay. It does not depart. The UH-90 Ibis escapes:
    /// `compoundHelo: true` caps its collective at `Min(throttle, 0.5f)` above
    /// 80 m/s AND gives it an explicit droop escape on the propeller
    /// (`if (num2 &lt; -5f) customAxis1 = 0.5f`, AutopilotHelo.cs:194-197).
    /// ⇒ **The relay alone is NOT sufficient to cause a departure.** What
    /// differs is whether OUR rotor actually droops, which is a rotor-power
    /// question, and **rotor power is closed by owner ruling.** Scoped by
    /// `jsonKey` regardless, so no vanilla helicopter is touched.
    /// </summary>
    internal static class AiSpeedCapRules
    {
        // ====================================================================
        // *** ① THE SPEED CAP. THE REFERENCE SPEED, VERIFIED - THE
        //     "UNVERIFIED" FLAG IS NOW DISCHARGED. ***
        //
        // The brief required `aircraftParameters.maxSpeed` to be verified before
        // anything was derived from it, because recorded it from the
        // DEFINITION asset rather than the one the autopilot reads. It is
        // verified, and it is stronger than this fix recorded: THERE ARE TWO
        // INDEPENDENTLY AUTHORED FIELDS, IN DIFFERENT ASSETS, IN DIFFERENT
        // UNITS, AND THEY AGREE TO 0.3 %.
        //
        //   AircraftParameters.maxSpeed   78   m/s   LAH38_Goshawk_Parameters.asset:317
        //                                            ^ THIS is the field
        //                                              AutopilotHelo.cs:113 reads
        //   aircraftInfo.maxSpeed        280   km/h LAH38_Goshawk_Definition.asset:66
        //                                            ^ THIS is what the
        //                                              Encyclopedia publishes to
        //                                              the player
        //                                              (EncyclopediaBrowser.cs:363)
        //
        //   78 m/s   = 280.8 km/h = 151.6 kt
        //   280 km/h = 77.78 m/s = 151.2 kt
        //
        // ⚠ THE UNIT CONVENTION IS PROVED AGAINST VANILLA, NOT ASSERTED.
        // Cross-checking both fields on both shipped helicopters confirms it:
        // Chicane 100 m/s / 360 km/h (100 x 3.6 = 360 OK),
        // Ibis 134 m/s / 482 km/h (134 x 3.6 = 482.4 OK). And
        // `CameraCockpitState.cs:75` divides `aircraftInfo.maxSpeed` by 3.6 to
        // get m/s, which fixes that field's unit from the engine side.
        //
        // ⚠⚠ DOES THE ENGINE TREAT IT AS A LIMIT? PARTLY, AND THE HONEST ANSWER
        // MATTERS BECAUSE IT IS THE WHOLE ARGUMENT:
        //   * ENFORCED as a hard ceiling in the mission editor -
        //     `UnitCopyPaste.cs:49` does
        //     `startingSpeed = Mathf.Min(maxSpeed, startingSpeed)`,
        //     and `AircraftOptions.cs:182` bounds the starting-speed slider with
        //     it. The engine will not let you PLACE an aircraft above it.
        //   * PUBLISHED to the player as the aircraft's top speed, via the other
        //     field, in the Encyclopedia.
        //   * **NOT enforced in flight.** `AutopilotHelo.cs:113` uses it only as
        //     the normaliser `t = speed / maxSpeed` for a `SmoothStep` blend.
        //     Nothing anywhere limits a helicopter's airspeed to it.
        // ⇒ So the number is real, authored twice, enforced elsewhere and shown
        // to the player - and an AI cruising above it is exceeding a limit the
        // project itself published. **The cap is not a tuning choice; it is
        // enforcing a number we already authored.** Same shape as the 0.857
        // ceiling (restore the comparator's ratio) and the 0.100 floor (restore
        // the comparator's offset).
        //
        // ⚠⚠⚠ AND THE MEASUREMENT AGREES, WHICH IS THE PART THAT WAS MISSING.
        // Roll-rate magnitude and roll-command saturation by speed band, over
        // the owner's 692 emitted lines:
        //
        //    speed band        n    median |roll rate|   roll cmd SATURATED
        //    --------------- ---   ---------------      -------------------
        //     60- 80 m/s      105        0.6 deg/s            0 of 105 = 0 %
        //    (116-155 kt)
        //     80-100 m/s      479        3.2 deg/s          249 of 479 = 52 %
        //    (155-194 kt)
        //    100-120 m/s       20      102.4 deg/s           20 of 20 = 100 %
        //    (194-233 kt)
        //
        // **EVERY departure-magnitude roll rate in the entire sortie happened
        // above 100 m/s. Below 80 m/s the median roll rate is 0.6 deg/s and the
        // roll command NEVER saturated once in 105 samples.**
        // ⚠ The emitted sample is biased toward the WORST descents (96.5 % are
        // new-deepest lines), so the 60-80 m/s rows are the worst-descent frames
        // in that band - which makes "0 of 105 saturated" **conservative**, not
        // optimistic. The bias works in the finding's favour.
        //
        // ⇒ FIVE INDEPENDENT ANCHORS, SPREAD 151.2-155.5 kt:
        //    1. `aircraftParameters.maxSpeed` 78 m/s = 151.6 kt   (authored)
        //    2. `aircraftInfo.maxSpeed`       280 km/h = 151.2 kt   (authored)
        //    3. measured clean band tops out at 80 m/s = 155   kt (measured)
        //    4. owner's comfortable maximum                155   kt (flown)
        //    5. the engine's own compound collective cap
        //       `if (speed > 80f) throttle = Min(throttle, 0.5f)`
        //       (AutopilotHelo.cs:84,:198)           80 m/s = 155.5 kt
        //       ⚠ FLAGGED: that literal is gated on `compoundHelo` and ours is
        //       false, so it is CORROBORATION, not authority. It is not a
        //       universal engine statement that 80 m/s is unsafe - the Chicane
        //       is also non-compound and its authored maxSpeed is 100 m/s.
        //
        // **The cap used is anchor 1, READ OFF THE LIVE
        // `aircraftParameters.maxSpeed` AT RUNTIME, not typed.** If anyone
        // re-authors the airframe's maximum the cap follows it; the owner's 155
        // would go stale silently. Same rule as this fix: the derived value ships,
        // the owner's independent measurement is the cross-check.
        // ====================================================================

        /// <summary>`AircraftParameters.maxSpeed`, m/s, serialized at
        /// `LAH38_Goshawk_Parameters.asset:317`. ⚠ The SHIPPED cap reads this
        /// off the live asset; this constant exists so the fixture can execute
        /// the cross-unit consistency check without a game install.</summary>
        internal const float MaxSpeedAuthoredMs = 78f;

        /// <summary>`aircraftInfo.maxSpeed`, km/h, serialized at
        /// `LAH38_Goshawk_Definition.asset:66`. A DIFFERENT field in a DIFFERENT
        /// asset in DIFFERENT units, and the whole strength of the derivation is
        /// that it agrees with the one above.</summary>
        internal const float InfoMaxSpeedKmh = 280f;

        /// <summary>The engine's own km/h -&gt; m/s divisor, from
        /// `CameraCockpitState.cs:75` and `EncyclopediaBrowser.cs:363`.</summary>
        internal const float KmhPerMs = 3.6f;

        /// <summary>m/s -&gt; knots, for the report only. Nothing is derived from
        /// knots; the owner's 155 is a cross-check, not an input.</summary>
        internal const float KnotsPerMs = 1.94384f;

        /// <summary>Our `AircraftParameters.approachSpeed`, m/s, asset line 321.
        /// Part of the INERTNESS proof below, not a tuning input.</summary>
        internal const float ApproachSpeedMs = 45f;

        /// <summary>Our `AircraftParameters.landingSpeed`, m/s, asset line 322.</summary>
        internal const float LandingSpeedMs = 25f;

        // ====================================================================
        // *** THE REFERENCE IS RE-DERIVED, AND `maxSpeed` IS RETRACTED
        //     AS THE ANCHOR. ***
        //
        // ⚠ WHY THE ANCHOR WAS WRONG, mechanically and not statistically.
        // `AutopilotHelo.cs:113` is the ONLY use of `aircraftParameters.maxSpeed`
        // on the helicopter autopilot path:
        //
        //     float t = aircraft.speed / aircraftParameters.maxSpeed;
        //.
        //     float num3 = Mathf.SmoothStep(0f, 1f, t);        // line 142
        //
        // `maxSpeed` is a **NORMALISER FOR BEHAVIOUR BLENDING**, not a limit.
        // Nothing in the helicopter autopilot forbids exceeding it, there is no
        // `cruiseSpeed`/`targetSpeed`/`desiredSpeed` field anywhere in
        // Assembly-CSharp for a helo to fly to, and the airframe was OBSERVED at
        // 104.4 m/s (`peakOverspeed` 0.339 against the 78 m/s reference) on
        // sortie_D69_ring.log. This fix imported `AutopilotPlane.cs:61`'s shape, whose
        // denominator `cornerSpeed` means "the speed the aircraft actually flies
        // at", into a context where the denominator means "the blend normaliser".
        // The two are not the same quantity and the substitution is the defect.
        //
        // ⚠⚠ CONSEQUENCE, WHICH IS THE WHOLE REASON THE SHIPPED CAP DID NOT
        // WORK: `Clamp01(v/78 - 1)` reaches FULL authority only at 2 x 78 =
        // 156 m/s = 303 kt, which this airframe cannot reach. The bound was
        // therefore STRUCTURALLY INCAPABLE of more than 0.339 of its range, and
        // that is exactly the `largestNoseDownRemoved` the sortie observed. At
        // the speed where inversions are MEASURED to begin (80.9 m/s) it removed
        // **3.7 % of the nose-down command**. It engaged on 53,541 frames and
        // was nearly inert on every one of them.
        //
        // ⚠⚠⚠ THE ENGINE'S OWN HELICOPTER SPEED CONSTANT, and it is the anchor.
        // `AutopilotHelo.cs:84-86` is the only hard-coded speed threshold on any
        // helicopter path in the engine:
        //
        //     if (aircraft.speed > 80f)
        //         controlInputs.throttle = Mathf.Min(controlInputs.throttle, 0.5f);
        //
        // i.e. the engine's authored opinion is **at 80 m/s, take HALF the
        // authority away**. Both numbers are the engine's, neither is ours.
        //
        // ⚠ IT IS AN ANALOGY AND IT IS LABELLED AS ONE. That relay is gated
        // behind `compoundHelo`, which this fix established is 0 on BOTH our aircraft
        // and the Chicane, and it acts on the COLLECTIVE where ours acts on the
        // NOSE-DOWN PITCH command. What is borrowed is the authored intent (half
        // authority at 80 m/s), not the mechanism. The thing that makes it more
        // than an analogy is that it is CORROBORATED BY MEASUREMENT - see below.
        //
        // ⚠⚠ THE MEASUREMENT IT RESTS ON. Across sortie_D68_saves.log (619
        // events) and sortie_D69_ring.log (206 events), the only speed sample
        // that is ANTECEDENT to a departure is the ring buffer's speed-channel
        // onset value - the event's own `maxSpeed` is sampled DURING the event
        // and is a consequence (see `EntrySpeedMs` in AiRollRing for the proof
        // that inverted events gain +15 to +19 m/s while falling). For the 14
        // inversions where the antecedent speed is measurable it spans
        // **80.9. 90.6 m/s, minimum 80.9, median 81.5** - so the engine's 80
        // and the measured 80.9 agree to 1.1 %, from completely unrelated
        // sources. The owner's own cruise, 155 kt = 79.7 m/s, is the third.
        //
        // ⇒ HALF AUTHORITY AT 80 m/s, with the engine's own scalar shape
        //   unchanged, fixes the reference with no free parameter:
        //
        //       Clamp01(80 / ref - 1) = 0.5   =>   ref = 80 / 1.5 = 53.33 m/s
        //
        // ====================================================================

        /// <summary>
        /// The engine's own hard-coded helicopter speed threshold,
        /// `AutopilotHelo.cs:84`. NOT ours. Corroborated to 1.1 % by the measured
        /// minimum antecedent inversion-entry speed of 80.9 m/s.
        /// </summary>
        internal const float EngineHeloSpeedThresholdMs = 80f;

        /// <summary>
        /// The authority the engine removes at that threshold,
        /// `AutopilotHelo.cs:86` (`Mathf.Min(throttle, 0.5f)`). NOT ours.
        /// </summary>
        internal const float EngineHeloAuthorityAtThreshold = 0.5f;

        /// <summary>
        /// *** THE REFERENCE. Not typed - solved. ***
        ///
        /// The value of `ref` for which the engine's own overspeed scalar
        /// `Clamp01(speed/ref - 1)` equals the engine's own authority reduction
        /// (0.5) at the engine's own helicopter speed threshold (80 m/s).
        /// Both inputs are engine literals, so changing this value requires
        /// changing the engine.
        ///
        /// 80 / (1 + 0.5) = 53.333 m/s = 103.7 kt.
        /// </summary>
        internal static float DerivedReferenceSpeedMs
        {
            get
            {
                return EngineHeloSpeedThresholdMs
                     / (1f + EngineHeloAuthorityAtThreshold);
            }
        }

        /// <summary>
        /// THE INERTNESS PROOF, carried over from this fix and RE-EARNED at the lower
        /// reference because it is the property that made the bound shippable.
        /// `Overspeed` must still be identically 0 at `approachSpeed` and at
        /// `landingSpeed`, so the bound cannot reach an approach or a touchdown
        /// and still needs NO altitude gate - which would be the terrain-
        /// following margin the owner declined, wearing a different hat.
        ///
        /// ⚠ THE MARGIN SHRANK AND THAT IS NAMED, NOT HIDDEN: at the 78 m/s
        /// reference the onset sat 1.73x above `approachSpeed`; at 53.33 it sits
        /// 1.19x above. An approach flown more than 8.3 m/s fast now engages the
        /// bound. The failure mode is one-sided - nose-UP is never touched and
        /// the collective owns the descent - so it is a long/high approach, not
        /// a hard one. It is still a reduction and it is still not flight-proven.
        /// </summary>
        internal static bool InertOnApproach(float referenceSpeed)
        {
            return Overspeed(ApproachSpeedMs, referenceSpeed) == 0f
                && Overspeed(LandingSpeedMs, referenceSpeed) == 0f;
        }

        /// <summary>The two authored maxima, expressed in the same unit, must
        /// agree. 78 vs 77.78 = 0.28 %. A future edit to either asset that does
        /// not move the other breaks this and the fixture goes red, which is the
        /// point: the derivation rests on the AGREEMENT, so the agreement is
        /// what gets gated.</summary>
        internal static float MaxSpeedDisagreementFraction
        {
            get
            {
                float fromInfo = InfoMaxSpeedKmh / KmhPerMs;
                float d = MaxSpeedAuthoredMs - fromInfo;
                if (d < 0f) d = -d;
                return d / fromInfo;
            }
        }

        /// <summary>
        /// *** THE ENGINE'S OWN OVERSPEED SCALAR. NOT OURS. ***
        ///
        /// `AutopilotPlane.cs:61`:
        ///     waypointDelta += 2000f
        ///                    * Mathf.Clamp01(airspeed / aircraftParameters.cornerSpeed - 1f)
        ///                    * Vector3.up;
        ///
        /// **The engine already implements an autopilot speed cap, and this is
        /// its shape**: the fractional overspeed above an authored
        /// `aircraftParameters` reference speed, clamped to [0,1], applied as a
        /// nose-UP bias. Three things are taken from it and nothing is invented:
        ///   * the FUNCTION      `Clamp01(speed / reference - 1)`
        ///   * the NORMALISER    the reference speed itself, so the band is
        ///                       [reference, 2 x reference] with no free width
        ///   * the DIRECTION     nose-up only; the plane's version biases the
        ///                       waypoint upward, never downward
        /// The only substitution is the REFERENCE: the plane's autopilot reads
        /// `cornerSpeed`; the helicopter's autopilot reads `maxSpeed`
        /// (`AutopilotHelo.cs:113`), so `maxSpeed` is the reference the
        /// helicopter path already uses to decide what "fast" means.
        ///
        /// ⚠ CONTINUITY IS WHY THE FORM MATTERS, not elegance. This returns
        /// EXACTLY 0 at the cap, so the bound engages from nothing with no step.
        /// Shipping a hard `Min(pitch, 0)` at a threshold in the same pass whose
        /// other half exists to remove a step discontinuity would be
        /// self-refuting.
        /// </summary>
        internal static float Overspeed(float speed, float referenceSpeed)
        {
            if (referenceSpeed <= 0f || float.IsNaN(speed) || float.IsNaN(referenceSpeed))
                return 0f;
            float t = speed / referenceSpeed - 1f;
            if (t <= 0f) return 0f;
            return t >= 1f ? 1f : t;
        }

        // ====================================================================
        // *** WHICH CHANNEL, AND THE SIGN - DERIVED TWICE, BECAUSE A SIGN ERROR
        //     HERE MAKES THE AI DIVE AT HIGH SPEED. ***
        //
        // This project has already shipped one sign error that buried the gear
        // 80 mm, and this fix found the altitude-gain asymmetry was "the other way
        // round from the way the brief reads it". So the sign is derived from the
        // engine twice, by two different routes, and then OBSERVED in flight by
        // the instrument.
        //
        // DERIVATION A - from `Autopilot.Hover` (Autopilot.cs:269-277), which is
        // the one method whose intent is unambiguous because it is reached with a
        // known destination:
        //     vector3 = Vector3.up * 20f + ClampMagnitude(horizontalError * 0.5f, 6f)
        //     x = TargetCalc.GetAngleOnAxis(aircraft.transform.up, vector3,
        //                                   aircraft.transform.right)
        // Take level flight (up = +Y, right = +X, forward = +Z) and a destination
        // dead ahead, so vector3 = (0, 20, 6) - tilted FORWARD.
        //     GetAngleOnAxis(self, other, axis)
        //         = SignedAngle(cross(axis, self), cross(axis, other), axis)
        //     cross(+X, +Y) = +Z                      = forward
        //     cross(+X, (0,20,6)) = (0, -6, 20)
        //     SignedAngle(+Z, (0,-6,20), +X) = +16.7 deg
        // ⇒ x is POSITIVE when the destination is ahead and the aircraft must
        //   pitch nose-DOWN to accelerate toward it.
        //   `inputs.pitch = Clamp(xPID.GetOutput(x.), -1, 1)` with a positive
        //   pFactor ⇒ **POSITIVE `controlInputs.pitch` = NOSE-DOWN = ACCELERATE.**
        //
        // DERIVATION B - from the fly-by-wire, independently
        // (HeloControlsFilter.cs, HeloFlyByWire.Filter):
        //     vector.x = Clamp(inputs.pitch * maxAngularVel.x, -num, +num)
        //     num      = gLimit * 9.81f / Max(aircraft.speed, 10f)
        // `vector` is a body-frame ANGULAR VELOCITY demand. Rotation about +X by
        // the right-hand rule carries +Z (forward) toward -Y (down), so a
        // positive x-rate demand is a nose-down rate demand.
        // ⇒ **POSITIVE `controlInputs.pitch` = NOSE-DOWN.** Same answer, from a
        // different file, through a different mechanism.
        //
        // CROSS-CHECK C - `AutoAim`'s own two pitch terms use the swapped
        // argument order with a leading minus, which is the same thing:
        //     a    = -GetAngleOnAxis(self, up, right) = +GetAngleOnAxis(up, self, right)
        //     num5 = -GetAngleOnAxis(waypointDelta, velocity + forward*20, right)
        // and `GetAngleOnAxis(A,B,ax) = -GetAngleOnAxis(B,A,ax)`, so both carry
        // Hover's convention. `num5` is positive when the waypoint is BELOW the
        // velocity vector - nose-down to chase it. Consistent.
        //
        // ⚠⚠ AND THAT `num5` IS WHAT PRODUCED THE ONE REAL EVENT IN THE LOG.
        // `x = Lerp(a, num5 * 4f, num3)`, and `num3 = SmoothStep(0,1,speed/maxSpeed)`
        // has been RAILED AT 1.0 since 78 m/s, so above the authored maximum the
        // pitch command IS `num5 * 4` - four times the angle to a
        // `TerrainWaypoint` that is re-solved **once per second** with a
        // look-ahead of `Max(speed,100) * 6` metres. Crest a ridge and the
        // waypoint drops into the valley beyond; `num5 * 4` then commands a
        // saturated nose-down and the aircraft dives. Measured at t = 116.5-116.8:
        // speed 101-103 m/s, **vsAchieved -60.6 to -63.0 m/s (-12,400 ft/min)**,
        // radarAlt 40.5 -> 25.0 m, roll error 84 -> 99 deg, roll rate -117 deg/s,
        // roll command saturated throughout, **droopTerm 0.000 on every frame**.
        // ⇒ The nose-down pitch command above the authored maximum speed is the
        // channel, and this is the bound.
        // ====================================================================

        /// <summary>
        /// *** ① THE SPEED CAP. One-sided bound on the AI's NOSE-DOWN pitch
        /// command, scheduled on the engine's own overspeed scalar. ***
        ///
        /// `Lerp(cmd, Min(cmd, 0), Overspeed(speed, maxSpeed))`:
        ///   * at or below the authored maximum, `Overspeed` is 0 and this
        ///     returns `cmd` BIT-FOR-BIT - the bound does not exist;
        ///   * above it, the nose-down half of the command is faded out in
        ///     proportion to the fractional overspeed;
        ///   * nose-UP is NEVER touched at any speed, so the terrain pull-up,
        ///     the climb and the flare keep full authority. `Min(cmd, 0)` cannot
        ///     raise `cmd`, so this is a bound in one direction only - the same
        ///     shape as this fix's down-rate-only collective limiter.
        ///
        /// ⚠ WHAT IT IS AND IS NOT. **This is a bound on the nose-down COMMAND,
        /// not a speed governor.** At the measured transit speed of 91 m/s
        /// (177 kt) `Overspeed` is 0.167, so 83 % of the nose-down command still
        /// gets through; at the 100.8 m/s peak it is 0.292 and 71 % gets through.
        /// It will shallow the dives and it will NOT hold the aircraft at 151 kt.
        /// Saying otherwise would be inventing authority the derivation does not
        /// contain. **A steeper schedule is available only by inventing a band
        /// width, which is exactly what this pass refuses to do** - the
        /// instrument now measures `Overspeed`, the engagement count and the
        /// speed distribution per event, so the NEXT pass derives the steepness
        /// from the A/B instead of typing it.
        ///
        /// ⚠⚠ WHY IT CANNOT TOUCH THE APPROACH OR THE LANDING, and this is
        /// measured off our own asset rather than argued: `approachSpeed` is
        /// **45 m/s** and `landingSpeed` is **25 m/s**, both far below the 78 m/s
        /// cap, so `Overspeed` is identically 0 through every approach and
        /// touchdown phase. The bound is **structurally inert where the ground is
        /// close** - the same property that made the ceiling shippable, and
        /// here it needs no altitude gate to get it. ⚠ An altitude gate would in
        /// any case be the terrain-following margin the owner explicitly
        /// declined, wearing a different hat.
        ///
        /// ⚠⚠⚠ THE ONE AUTHORITY THIS REMOVES, NAMED - because this fix shipped a
        /// regression by proving a bound cost nothing on the dimension it
        /// measured. Above the reference the AI loses part of its ability to
        /// command a **nose-down descent**.
        ///
        /// ⚠⚠⚠ RETRACTION, MEASURED IN FLIGHT AND NOT ARGUED. This comment
        /// used to continue: *"on a helicopter a descent is commanded on the
        /// COLLECTIVE, which this does not touch, and the AI's vertical channel
        /// is the collective's altitude term - so the normal descent path is
        /// intact."* **THAT IS FALSE FOR THIS AI.** Above `maxSpeed/2` = 39 m/s
        /// the AutoAim collective is `Lerp(a3, num7, num3*2)` with `num3*2 >= 1`,
        /// so `num8 == num7 = Clamp01(0.5 + magnitude*0.001 - speed*0.02)`
        /// EXACTLY - a function of RANGE AND SPEED ONLY, with every altitude and
        /// vertical-speed term gone from the loop. The collective channel does
        /// not know its altitude at cruise, so **the nose-down pitch command is
        /// the AI's SOLE descent authority there**. Flown with a 53.333 m/s
        /// reference the bound removed 0.564 of it and the AI sat at a median
        /// 267.9 m radarAlt against a median 12.0 m `altitudeHold`, CLIMBING at
        /// +4.1 m/s, with departures up from 52 to 118. The collective did not
        /// compensate because it structurally cannot. ⇒ **The nose-down pitch
        /// command is load-bearing for NAVIGATION, not just for diving**, and
        /// that is the most useful thing this failure taught the project.
        /// See the block at the arming flags, and `CapabilityHolds`.
        ///
        /// The bound is now OPT-IN (`GOSHAWK_AI_SPEED_CAP=1` to arm) and this
        /// function is kept, with its derivation and its 40 assertions, because
        /// the reasoning was sound and only the lever was wrong.
        /// </summary>
        internal static float BoundNoseDown(float pitchCommand, float speed,
                                            float referenceSpeed)
        {
            if (float.IsNaN(pitchCommand)) return pitchCommand;
            float k = Overspeed(speed, referenceSpeed);
            if (k <= 0f) return pitchCommand;
            float bounded = pitchCommand < 0f ? pitchCommand : 0f;   // Min(cmd, 0)
            return pitchCommand + (bounded - pitchCommand) * k;      // Lerp
        }

        /// <summary>
        /// The time penalty the cap costs on a leg, as a FRACTION, from a
        /// measured cruise speed and the achieved post-cap speed. Returned as a
        /// function rather than a constant because the owner must be given the
        /// number for HIS cruise, and because the fixture executes it.
        /// `+0.0` means free; `+0.29` means the leg takes 29 % longer.
        /// </summary>
        internal static float TimeOnLegPenaltyFraction(float cruiseMs, float cappedMs)
        {
            if (cruiseMs <= 0f || cappedMs <= 0f) return float.NaN;
            return cruiseMs / cappedMs - 1f;
        }

        /// <summary>Extra seconds of exposure over a run-in of
        /// `metres`, going from `cruiseMs` to `cappedMs`.</summary>
        internal static float ExtraExposureSeconds(float metres, float cruiseMs,
                                                   float cappedMs)
        {
            if (metres <= 0f || cruiseMs <= 0f || cappedMs <= 0f) return float.NaN;
            return metres / cappedMs - metres / cruiseMs;
        }

        // ====================================================================
        // *** ② THE DROOP BOUND. THE MAGNITUDE IS DERIVED FROM THE ENGINE'S OWN
        //     ROTOR, NOT PICKED. ***
        //
        // The relay's stated purpose is to stop the AI commanding more lift than
        // the rotor can deliver. So the honest question is the one the brief
        // asked: **what magnitude actually corresponds to the RPM deficit it is
        // reacting to?** That is answerable exactly, from the engine's own blade
        // element code, with no free parameter.
        //
        // STEP 1 - THRUST IS QUADRATIC IN ROTOR SPEED, read off the source:
        //   SwashRotor.cs:351   num6 = angularSpeed * (r + hubRadius) * cos(flap)
        //                              ^ blade-element airspeed, LINEAR in omega
        //   SwashRotor.cs:316   sqrMagnitude = airVelocity.sqrMagnitude
        //   SwashRotor.cs:319   num = angleOfAttack * liftNumber
        //   SwashRotor.cs:327   vector2 = num * sqrMagnitude * normalized
        //                              ^ lift = liftNumber * AoA * |v|^2
        //   ⇒ **T is proportional to omega^2** (and LINEAR in collective through
        //     AoA, which is the same linearity `AiCollectiveRates` already
        //     documents and relies on - the two statements are consistent, not
        //     competing).
        //
        // STEP 2 - DIFFERENTIATE. T ~ omega^2 ⇒ dT/T = 2 * d(omega)/omega, and
        // RPM is proportional to omega, so
        //
        //       fractional thrust lost = 2 * (nominalRPM - measuredRPM) / nominalRPM
        //
        // STEP 3 - THE COMMAND IS IN THE SAME UNITS. The lever is linear in
        // thrust and spans [0,1], so a fractional thrust loss of `f` is a lever
        // reduction of `f`. **The correctly-scaled relay coefficient is therefore
        // `2 / nominalRPM` per RPM** - not 1.0, not 1.5.
        //
        // STEP 4 - THE NUMBERS, with the autopilot's own `nominalRPM`
        // (AutopilotHelo.cs:39-45: `mean(GetMaxRPM * 0.92)`, and
        // `GetMaxRPM = nominalRPM * 1.06`, so for our serialized rotor
        // nominalRPM 430 it is 430 * 1.06 * 0.92 = **419.4**, and the log
        // confirms `nominalRPM=419` on all 692 lines):
        //
        //       derived coefficient   = 2 / 419.4   = 0.004769 per RPM
        //       engine, AutoAim       = 1.0         per RPM     = 210 x too big
        //       engine, BoresightAim = 1.5         per RPM     = 315 x too big
        //
        //   At the measured 30 RPM deficit (meanRPM 389 vs 419):
        //       derived               = -0.143 of lever
        //       engine, AutoAim       = -30.0
        //       engine, BoresightAim = -45.0   (the brief's -44.849)
        //
        // STEP 5 - WHY THAT IS THE RIGHT SHAPE AND NOT JUST A SMALLER NUMBER.
        // Under the derived coefficient the lever reaches ZERO only when
        // `2 * deficit / nominal >= 1`, i.e. at **50 % rotor speed loss** - a
        // rotor that genuinely cannot fly the aircraft. Under the engine's
        // AutoAim coefficient the whole `Clamp01` range is crossed by **1.0 RPM,
        // 0.24 % of nominal**; under Boresight's, by **0.67 RPM, 0.16 %**. No
        // rotor can sit inside those deadbands. **That is the test the brief
        // asked for: a term that can exceed the command's own range by 30-45x is
        // not expressing the purpose it is named for.**
        // ====================================================================

        /// <summary>The engine's droop coefficient on `AutoAim`
        /// (AutopilotHelo.cs:104) - the path that ran 691 of 692 samples.</summary>
        internal const float EngineDroopGainAutoAim = 1.0f;

        /// <summary>The engine's droop coefficient on `BoresightAim`
        /// (AutopilotHelo.cs:77) - the path that ran ONCE, and the one the brief
        /// and the instrument both quote.</summary>
        internal const float EngineDroopGainBoresight = 1.5f;

        /// <summary>`AutoAim`'s altitude gate on the droop term,
        /// AutopilotHelo.cs:186. BoresightAim has NO gate. The instrument
        /// modelled neither, which is why it printed a droop term on the one
        /// frame where the engine applied none (radarAlt 4.8 m).</summary>
        internal const float DroopGateRadarAltM = 7f;

        /// <summary>Exponent of rotor speed in thrust, read off
        /// `SwashRotor.SampleForces`/`SampleForce`: lift = liftNumber * AoA *
        /// |omega * r|^2. ⚠ Named rather than inlined so that if anyone ever
        /// disagrees with the quadratic reading they have to change THIS, and
        /// the fixture's derived-coefficient assertion moves with it.</summary>
        internal const float ThrustRotorSpeedExponent = 2f;

        /// <summary>
        /// The relay coefficient that actually corresponds to the thrust an RPM
        /// deficit costs: `exponent / nominalRPM`. DERIVED - the only inputs are
        /// the engine's own thrust law and the autopilot's own `nominalRPM`.
        /// Returns NaN on a missing nominal, because a missing measurement must
        /// not return a number.
        /// </summary>
        internal static float DerivedDroopGain(float nominalRpm)
        {
            if (nominalRpm <= 0f || float.IsNaN(nominalRpm)) return float.NaN;
            return ThrustRotorSpeedExponent / nominalRpm;
        }

        /// <summary>How many times too large the engine's coefficient is, on a
        /// given path. 210x on AutoAim, 315x on Boresight at nominalRPM
        /// 419.4.</summary>
        internal static float EngineDroopOverscale(float nominalRpm, float engineGain)
        {
            float d = DerivedDroopGain(nominalRpm);
            if (float.IsNaN(d) || d <= 0f) return float.NaN;
            return engineGain / d;
        }

        /// <summary>
        /// The fraction of lever a droop of `nominalRpm - meanRpm` is ENTITLED
        /// to remove: `2 * deficit / nominal`, never negative, never above 1
        /// (at and beyond 50 % rotor loss the relay may legitimately take the
        /// whole lever, and the engine's own behaviour is then restored).
        /// </summary>
        internal static float DroopAllowance(float meanRpm, float nominalRpm)
        {
            if (nominalRpm <= 0f || float.IsNaN(meanRpm) || float.IsNaN(nominalRpm))
                return 0f;
            float deficit = nominalRpm - meanRpm;
            if (deficit <= 0f) return 0f;
            float f = DerivedDroopGain(nominalRpm) * deficit;
            return f >= 1f ? 1f : f;
        }

        /// <summary>
        /// *** THE BOUND, AND IT IS A LEVEL REFERENCED TO THE DROOP EVENT'S
        /// ONSET - NOT A PER-FRAME DECREMENT. ***
        ///
        /// `onsetLever` is the delivered collective on the last frame BEFORE the
        /// droop term became non-zero. The bound says: *a droop event may take
        /// the lever down from where it was when the droop started, by no more
        /// than the thrust the rotor has actually lost.*
        ///
        ///     floor = Clamp(onsetLever - DroopAllowance(meanRpm, nominal), 0, ceiling)
        ///
        /// ⚠⚠ WHY THE ONSET AND NOT THE PREVIOUS FRAME. Referencing the previous
        /// frame ratchets: each frame subtracts the allowance again, so the floor
        /// walks to zero in `allowance^-1` frames - 6 frames, 0.12 s, at a 30 RPM
        /// deficit. That is the same cliff with a slower fuse, and it is the
        /// first thing this formulation was rewritten to avoid. Anchoring to the
        /// onset makes the bound a LEVEL that releases by itself when NR
        /// recovers, with no latch and no state to go stale.
        ///
        /// ⚠ WHY IT CANNOT BLOCK A DESCENT THE AI ACTUALLY WANTS. The floor is
        /// anchored to the lever the AI had *at the onset of the droop*, so if
        /// the AI was already commanding 0.2 the floor is 0.2 - allowance, not
        /// the ceiling. The bound removes the DROOP's contribution and nothing
        /// else; a commanded descent is untouched because a commanded descent
        /// does not move `onsetLever`.
        ///
        /// ⚠⚠⚠ THE RISK, STATED, BECAUSE IT IS INTRINSIC TO BOUNDING A DROOP
        /// RELAY AND NOT AN IMPLEMENTATION CHOICE: holding the lever UP during a
        /// droop event keeps the rotor loaded, which can DEEPEN the droop
        /// (`torqueFromRotors` opposes the shaft, `RotorShaft.cs:603-605`). That
        /// is positive feedback and it is the honest argument against this
        /// bound. Against it: the alternative is a commanded ZERO collective,
        /// and the one frame in the owner's log where the relay bit hardest was
        /// **0.08 s before an impact at 4.8 m AGL and 100 m/s**, which is the
        /// worst conceivable moment to remove the remaining thrust. The
        /// instrument now records the NR trajectory across every bounded frame,
        /// so the next sortie settles it on data rather than on this paragraph.
        /// `GOSHAWK_AI_DROOP_BOUND=0` disarms it with a restart.
        /// </summary>
        internal static float DroopFloor(float onsetLever, float meanRpm,
                                         float nominalRpm, float ceiling)
        {
            if (float.IsNaN(onsetLever)) return 0f;
            float floor = onsetLever - DroopAllowance(meanRpm, nominalRpm);
            if (floor < 0f) floor = 0f;
            if (floor > ceiling) floor = ceiling;
            return floor;
        }

        /// <summary>
        /// The whole droop bound as one pure function, so the fixture sweeps the
        /// shipped arithmetic. `delivered` is the collective the engine produced
        /// (post-`Clamp01`, post-accumulator, post ceiling and down-rate);
        /// the return value is what the aircraft should get. Monotone in
        /// `delivered` and never below it, so this can only ever RAISE the
        /// lever - it is a floor, not a clamp, and it cannot reduce authority.
        /// </summary>
        internal static float ApplyDroopFloor(float delivered, float onsetLever,
                                              float meanRpm, float nominalRpm,
                                              float ceiling, bool droopActive)
        {
            if (!droopActive || float.IsNaN(delivered)) return delivered;
            // ⚠ CAUGHT BY RUNNING THE FIXTURE, NOT BY READING: with a ZERO
            // deficit the allowance is 0, so the floor collapses onto
            // `onsetLever` and the function RAISES a lever the AI had genuinely
            // reduced. `droopActive` is derived from a negative deficit by the
            // only caller, so the two arguments cannot really disagree in
            // flight - but a bound whose safety depends on its caller agreeing
            // with it is the shape this project keeps shipping. A zero deficit
            // is now inert by construction.
            if (DroopAllowance(meanRpm, nominalRpm) <= 0f) return delivered;
            float floor = DroopFloor(onsetLever, meanRpm, nominalRpm, ceiling);
            return delivered < floor ? floor : delivered;
        }

        // ====================================================================
        // *** ③ THE ROLL EVENT DETECTOR. ONE LINE PER COMPLETED EVENT. ***
        //
        // ⚠ THE THRESHOLD IS NOT A THRESHOLD. The brief's requirement was a
        // discrete event, and the temptation is to pick a roll-rate figure -
        // which would be a typed constant deciding how often the defect
        // "happens". Instead an event is defined by the engine's own clamp:
        //
        //     Autopilot.cs:91
        //       inputs.roll = Mathf.Clamp(zPID.GetOutput(error.z,
        //                        localAngularVelocity.z, 0f, dt), -1f, 1f);
        //
        // **An event is a maximal run of consecutive frames on which that PID's
        // pre-clamp output has magnitude >= 1, i.e. the roll channel is
        // SATURATED.** Zero free parameters, and it is exactly the quantity the
        // owner's fix is aimed at: while it is saturated, no gain change can do
        // anything, which is the finding restated as an event boundary.
        //
        // ⚠ The pre-clamp value is recomputed from the PID's own terms
        // (`p * pFactor + measuredD * dFactor`, with the integrator proved dead)
        // rather than read off `inputs.roll`, because a clamped 1.0 and an
        // unclamped 1.0 are indistinguishable after the clamp.
        //
        // ⚠⚠ AND THE OBSERVED PEAK RATE IS THE FLY-BY-WIRE'S OWN COMMANDED
        // CEILING, WHICH RE-FRAMES "DEPARTURE". Our prefab authors
        // `heloFlyByWire.maxAngularVel.z = 1.79 rad/s = 102.6 deg/s`
        // (LAH38_Goshawk.prefab:26695) and `HeloFlyByWire.Filter` treats
        // `inputs.roll` as a roll-RATE demand scaled by it. The sortie's peak
        // was **117.3 deg/s - 14 % above that ceiling.** So the aircraft is
        // substantially DELIVERING a commanded roll rate (and overshooting it),
        // not diverging aerodynamically. The roll is COMMANDED. That is why the
        // event line carries the saturation flag and the peak rate side by side.
        // ====================================================================

        /// <summary>One discrete roll event. Mutable, passed by ref, pure -
        /// same contract as `AiCollectiveRates.DownRun`.</summary>
        internal struct RollEvent
        {
            public bool Open;
            /// <summary>Peak signed roll rate, deg/s, of this event.</summary>
            public float PeakRateDps;
            /// <summary>Peak absolute roll ERROR, deg, of this event.</summary>
            public float PeakErrDeg;
            /// <summary>Peak absolute pre-clamp roll command of this event.</summary>
            public float PeakCommand;
            /// <summary>Lowest radar altitude seen during this event, m.</summary>
            public float MinRadarAlt;
            /// <summary>Highest speed seen during this event, m/s.</summary>
            public float MaxSpeedMs;
            /// <summary>Most negative vertical speed seen during this event.</summary>
            public float MinVs;
            /// <summary>Seconds the event has been open.</summary>
            public float Seconds;
            /// <summary>True if any frame of this event carried a non-zero
            /// engine droop term - this is how the correlation question gets
            /// answered per event instead of by eye over a log.</summary>
            public bool SawDroop;
            /// <summary>Peak overspeed scalar seen during this event.</summary>
            public float PeakOverspeed;

            // ================================================================
            // *** SAME-FRAME PAIRING. THE DEFECT THAT PRODUCED
            //     "THE AUTOPILOT IS AT FULL OPPOSITE DEFLECTION AND LOSING". ***
            //
            // `PeakRateDps` and `PeakCommand` above are INDEPENDENT MAXIMA over
            // the event. Nothing made them co-temporal, and a report that pairs
            // them - "rate -311.8 deg/s while the command asked +10.077" - is
            // reading two different frames as one. The two can be, and in a
            // 180 deg departure usually are, seconds apart: the command peaks
            // when the bank error peaks, the rate peaks later.
            //
            // ⚠ AND THE ARITHMETIC SAYS THE PAIRED READING WAS IMPOSSIBLE.
            // RotorShaft.cs:572 applies a roll torque of
            //     -angularSpeed * 0.5 * momentOfInertia * localAngularVelocity.z
            // which for this rotor is 20,322 N·m per rad/s against a full-cyclic
            // roll moment of 116,175 N·m, so full cyclic is balanced by a steady
            // 5.72 rad/s = 327 deg/s. A sustained 311 deg/s with the cyclic
            // OPPOSING would be arrested inside 0.1 s. The observed peak rates
            // are what full cyclic PRODUCES, not what it fails to stop.
            //
            // These four fields are the same frame as the peak rate, and the
            // fifth is the rate on the peak-command frame, so the pairing is a
            // measurement instead of an assumption.
            // ================================================================

            /// <summary>Signed pre-clamp command ON the peak-rate frame.</summary>
            public float AtPeakRateCommand;
            /// <summary>Signed roll error ON the peak-rate frame.</summary>
            public float AtPeakRateErrDeg;
            /// <summary>Speed ON the peak-rate frame, m/s.</summary>
            public float AtPeakRateSpeedMs;
            /// <summary>Vertical speed ON the peak-rate frame, m/s.</summary>
            public float AtPeakRateVs;
            /// <summary>Signed roll rate ON the peak-command frame, deg/s.</summary>
            public float AtPeakCommandRateDps;
            /// <summary>Peak SIGNED pre-clamp command (PeakCommand is absolute).</summary>
            public float PeakCommandSigned;
            /// <summary>
            /// True when the command and the roll rate on the SAME frame have
            /// opposite sense, i.e. the channel really was fighting the roll on
            /// that frame. This is the quantity "opposing" should always have
            /// meant.
            /// </summary>
            public bool OpposedAtPeakRate;
        }

        internal static RollEvent NewRollEvent()
        {
            return new RollEvent
            {
                Open = false,
                PeakRateDps = 0f,
                PeakErrDeg = 0f,
                PeakCommand = 0f,
                MinRadarAlt = float.NaN,
                MaxSpeedMs = 0f,
                MinVs = 0f,
                Seconds = 0f,
                SawDroop = false,
                PeakOverspeed = 0f
            };
        }

        /// <summary>
        /// Feed one frame to the detector. Returns true EXACTLY ONCE per
        /// completed event, with `done` describing the event that just closed -
        /// so the caller emits finished events and never a running maximum.
        ///
        /// ⚠⚠ THIS IS THE WHOLE POINT OF. The `PEAK` block was a
        /// running maximum per aircraft, re-emitted every interval, and counting
        /// its distinct tuples as events produced a false "deterministic to one
        /// decimal" and an inflated "they all roll the same way". A completed
        /// event is reportable exactly once and is countable by definition.
        /// </summary>
        internal static bool StepRollEvent(ref RollEvent r, bool saturated,
                                           float rollRateDps, float errDeg,
                                           float preClampAbs, float radarAlt,
                                           float speedMs, float vs,
                                           bool droopActive, float overspeed,
                                           float dt, out RollEvent done)
        {
            return StepRollEvent(ref r, saturated, rollRateDps, errDeg,
                                 preClampAbs, preClampAbs, radarAlt, speedMs, vs,
                                 droopActive, overspeed, dt, out done);
        }

        /// <summary>
        /// overload taking the SIGNED pre-clamp command as well as its
        /// magnitude, so the peak-rate frame's command can be recorded. The
        /// older 11-argument form delegates here with the magnitude in both
        /// slots and is kept only so the existing fixture assertions still
        /// compile and still mean what they meant.
        /// </summary>
        internal static bool StepRollEvent(ref RollEvent r, bool saturated,
                                           float rollRateDps, float errDeg,
                                           float preClampAbs, float preClampSigned,
                                           float radarAlt,
                                           float speedMs, float vs,
                                           bool droopActive, float overspeed,
                                           float dt, out RollEvent done)
        {
            done = default(RollEvent);

            if (saturated)
            {
                if (!r.Open)
                {
                    r = NewRollEvent();
                    r.Open = true;
                    r.MinRadarAlt = radarAlt;
                }
                if (dt > 0f) r.Seconds += dt;
                if (Abs(rollRateDps) > Abs(r.PeakRateDps))
                {
                    r.PeakRateDps = rollRateDps;
                    // SAME FRAME as the peak rate - this is the pairing
                    // assumed and never measured.
                    r.AtPeakRateCommand = preClampSigned;
                    r.AtPeakRateErrDeg = errDeg;
                    r.AtPeakRateSpeedMs = speedMs;
                    r.AtPeakRateVs = vs;
                    // ⚠⚠ SIGN TRAP, AND IT IS THE SAME ONE THAT PRODUCED THE
                    // "FULL OPPOSITE DEFLECTION" READING. A POSITIVE roll
                    // command produces a NEGATIVE body roll rate, which is
                    // provable from the engine without any handedness argument:
                    // `Autopilot.cs:91` feeds the roll PID `+localAngularVelocity.z`
                    // as its D input (pitch and yaw are fed `-`), and the output
                    // is `p*P + measuredD*D` with D = +0.5. For that term to
                    // DAMP rather than drive, a positive rate must produce a
                    // command whose effect is a negative rate. Therefore command
                    // and rate are in the SAME physical sense when their numeric
                    // signs MATCH, and genuinely opposed when they differ. the
                    // other way round from the naive test. Naive sign-comparison
                    // here would have hard-coded the error into the
                    // instrument that was supposed to settle it.
                    r.OpposedAtPeakRate =
                        (preClampSigned > 0f && rollRateDps > 0f) ||
                        (preClampSigned < 0f && rollRateDps < 0f);
                }
                if (Abs(errDeg) > r.PeakErrDeg) r.PeakErrDeg = Abs(errDeg);
                if (preClampAbs > r.PeakCommand)
                {
                    r.PeakCommand = preClampAbs;
                    r.PeakCommandSigned = preClampSigned;
                    r.AtPeakCommandRateDps = rollRateDps;
                }
                if (float.IsNaN(r.MinRadarAlt) || radarAlt < r.MinRadarAlt)
                    r.MinRadarAlt = radarAlt;
                if (speedMs > r.MaxSpeedMs) r.MaxSpeedMs = speedMs;
                if (vs < r.MinVs) r.MinVs = vs;
                if (droopActive) r.SawDroop = true;
                if (overspeed > r.PeakOverspeed) r.PeakOverspeed = overspeed;
                return false;
            }

            if (r.Open)
            {
                done = r;
                r = NewRollEvent();
                return done.Seconds > 0f;
            }
            return false;
        }

        private static float Abs(float v) { return v < 0f ? -v : v; }

        // ====================================================================
        // *** THE CAP IS ARMED BY DEFAULT AT THE REFERENCE, 78.0 m/s.
        //     THE DERIVED 53.333 IS RETRACTED. THREE CONFIGURATIONS HAVE NOW
        //     BEEN FLOWN AND 78 IS A WINDOW WITH BOTH NEIGHBOURS WORSE. ***
        //
        //   reference        median event alt   departures inversions outcome
        //   53.33 m/s        268 m                  118         25      BROKEN
        //   78.0 m/s     80.8 m                 52         18      10/10 home
        //   DISARMED          20.8 m                 18          9      4 CRASHES
        //
        // ⚠ THE 53.333 REFERENCE: the owner flew it and said *"so that broke
        // them, they are flying at 2000 ft now and just kinda flipping around
        // and wobbling"*. The log agreed on every line - largestNoseDownRemoved
        // 0.564, radarAlt median 267.9 m against altitudeHold median 12.0 m,
        // vsAchieved median +4.1 m/s (CLIMBING), roll events 206 -> 344. It
        // removed 56 % of the AI's SOLE descent authority and the flight never
        // arrived. **The derivation was correct and the value is destructive;
        // measurement outranks derivation.** Kept documented as a REJECTED value
        // with its measured reason, exactly as this fix's floor was.
        //
        // ⚠⚠ AND DISARMING IS ALSO WORSE, WHICH IS THE PART THAT WAS NOT KNOWN
        // UNTIL IT WAS FLOWN: *"just had 2 crashes. make that 4 as im typing
        // this"*, *"they just werent keeping high"*. Median event altitude fell
        // to 20.8 m with 37 events below 20 m. Fewer departures, far less
        // altitude, and the departures are only survivable WITH altitude - which
        // is the owner's own standing position on this defect.
        //
        // ⚠⚠⚠ THIS OVERTURNS THE "NEARLY INERT" FINDING, IN THE USEFUL
        // DIRECTION, AND IT IS THE CENTRAL RESULT OF THE WHOLE DEFECT. THIS FIX measured that the 78 m/s reference removes only **3.7 %** of the
        // nose-down command at the speed inversions start, and concluded it was
        // structurally incapable of doing more. **True per frame, false in
        // aggregate.** That 3.7 %, applied across ~53,000 frames, moved the
        // median event altitude from 20.8 m to 80.8 m - a **4x** change - and
        // altitude is the quantity the aircraft survive in. ⇒ **A tiny
        // per-frame bias integrated over a sortie is not inert. "The engagement
        // is small" is NOT evidence that the engagement is pointless, and this
        // project retracted a working bound once on exactly that reasoning.**
        //
        // ⚠ THE OWNER'S OWN HYPOTHESIS, RECORDED AND NOT BUILT: *"i liked the
        // idea of the reference cap, i think that keeping them below my speed by
        // a bit seemed like it would work if the nose auth thing hadnt ruined
        // it."* He is separating the GOAL (meaningfully slower than his ~155 kt)
        // from the MECHANISM (the nose-down bound) and keeping the goal. Then he
        // closed it: *"ok screw it if it worked and kept em alive we keep it for
        // now."* ⇒ NO further actuator is built. Both candidates are recorded
        // dead or unbuilt below so the next pass does not re-propose them.
        //
        // ⚠⚠⚠ DEAD CANDIDATE ①: CAP THE THROTTLE INSTEAD OF THE PITCH. DEAD
        // TWICE OVER, MEASURED FROM THE ENGINE AND NOT REASONED:
        //
        //   KILL ①. `controlInputs.throttle` IS THE COLLECTIVE ON A PURE
        //   HELICOPTER. RotorShaft.cs:511 `num = inputs.throttle + inputs.yaw *
        //   yawCollective` ->:516-517 `swashPlateCollective` ->:539
        //   `SetPitch(., swashPlateCollective.)`. It sets BLADE PITCH.
        //   Capping it caps LIFT, and sink is the variable that separates a
        //   recovered roll from an inversion. A throttle cap would cause the
        //   exact failure the cap exists to prevent.
        //
        //   KILL ②, AND IT RETIRES THE WHOLE DERIVATION RATHER THAN JUST ITS
        //   VALUE: **THE RELAY THE REFERENCE WAS SOLVED FROM IS DEAD CODE.**
        //   `BoresightAim` runs, in this order:
        //:86   if (compoundHelo) {. if (speed > 80f)
        //                 controlInputs.throttle = Min(controlInputs.throttle, 0.5f); }
        //:89   hoverController.ApplyInputs(.)
        //:90   controlInputs.throttle = Mathf.Clamp01(num2);   // UNCONDITIONAL
        //   Line:90 overwrites:86 on the same tick, for EVERY aircraft
        //   including the Ibis. The 0.5 is written and discarded two lines later
        //   and never reaches the rotor. (The AutoAim copy at:199 IS the last
        //   write and does survive - but it is `compoundHelo`-gated, and
        //   compoundHelo is 0 on ours AND on the Chicane, 1 only on the Ibis.)
        //   ⇒ this fix solved 53.333 m/s by inverting `Clamp01(80/ref - 1) = 0.5`
        //   out of a statement the engine writes and throws away. **The value
        //   was not merely applied to the wrong actuator; its source literal has
        //   no behavioural effect on any aircraft on that path.** The derivation
        //   is RETIRED, not just rejected, and nothing may be anchored to that
        //   line again - which is why the capability floor below is justified by
        //   MEASUREMENT and no longer by that literal.
        //
        // ⚠⚠ DEAD CANDIDATE ②: A DIRECT FORWARD-VELOCITY BOUND on the rigidbody.
        // NOT BUILT, and recorded so it is not re-proposed as "the obvious one".
        // It is the only actuator that could deliver "slower" without touching a
        // command - it cannot remove descent authority because it touches no
        // command - but its reference and its deceleration limit are NOT
        // derivable from anything in the engine, so it would ship as two typed
        // numbers on a physics path that has never been flown. Three flight
        // regressions in a row have already been paid for out of the owner's
        // evenings. It is cheaper to leave the AI fast than to spend a fourth.
        //
        // ⚠⚠ AND THE STRUCTURAL REASON COULD NEVER HAVE WORKED, which is
        // physics and not an implementation mistake: **in a helicopter the nose
        // attitude controls BOTH forward speed AND descent - they are the same
        // axis.** Bounding it to limit speed necessarily removes descent
        // authority. That is why 56 % removal left them unable to come down from
        // 268 m, and it is why no re-tuning of a pitch bound can separate the
        // two. ⇒ **The 78 m/s reference works BECAUSE it is small.** It biases
        // the shared axis without taking it away.
        //
        // ⚠ The collective ceiling and up-rate deletion stay armed - they
        // are in AiCollective/AiCollectiveRates and are the only other flight
        // changes with a confirmed positive result on this defect.
        //
        // ⚠ Deliberately NOT consulted inside the pure functions above: arming
        // is the CALLER's business, so the fixture can sweep the armed and the
        // inert configuration in one process. A rule that read the environment
        // itself could only be tested in whichever state the harness launched in.
        // ====================================================================

        internal const string SpeedCapArmEnv = "GOSHAWK_AI_SPEED_CAP";
        internal const string DroopBoundArmEnv = "GOSHAWK_AI_DROOP_BOUND";

        private static bool ArmedByDefault(string key)
        {
            string v = Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrEmpty(v)) return true;
            return !(v == "0" || v == "false" || v == "FALSE" || v == "off" || v == "OFF");
        }

        /// <summary>
        /// ARMED BY DEFAULT at the 78.0 m/s reference - the only
        /// configuration of the three flown in which every aircraft came home.
        /// ⚠ `GOSHAWK_AI_SPEED_CAP=0` still disarms it, and that variable was
        /// set in the owner's environment during the recovery: **it must be
        /// cleared or this default does not take effect on his machine.**
        /// </summary>
        internal static readonly bool SpeedCapArmed = ArmedByDefault(SpeedCapArmEnv);
        internal static readonly bool DroopBoundArmed = ArmedByDefault(DroopBoundArmEnv);

        // ====================================================================
        // *** THE CAPABILITY GATE. THE ASSERTION THAT WAS MISSING BOTH
        //     TIMES THIS PROJECT SHIPPED AN AUTHORITY REDUCTION TO A LIVE
        //     PLAYER. ***
        //
        // This fix removed the collective lever's bottom end and cost the aircraft
        // its recovery. This fix removed the nose-down command and cost it DESCENT.
        // In BOTH cases the fixture proved the bound did exactly what it said it
        // did, and NOTHING anywhere proved the aircraft could still do its job.
        // Every assertion was of the form "the bound is one-sided / inert below
        // the reference / continuous at it / costs k % of leg time". Not one was
        // of the form "the aircraft can still get where it is going".
        //
        // ⚠⚠ THE FLOOR IS MEASURED, AND THE REASON IT IS MEASURED MATTERS. An
        // earlier draft of this gate sourced its 0.5 floor from
        // `AutopilotHelo.cs:86`'s `Min(throttle, 0.5f)` and called it "the
        // engine's own opinion about helicopter vertical authority". **That line
        // is dead code** - `:90` overwrites it unconditionally on the same tick
        // (see the DEAD CANDIDATE ① block above). A gate anchored to it would
        // have been pinned to a constant with no behavioural meaning, which is
        // the exact failure mode `references/gate-suite-integrity.md` calls
        // "pinning a value against the constant that wrote it". ⇒ The floor is
        // now BRACKETED BY TWO FLOWN CONFIGURATIONS and nothing else:
        //     remaining 0.662 (reference 78.0 @ 104.4 m/s observed) -> FLEW
        //     remaining 0.436 (reference 53.3 @ 83.4 m/s observed) -> BROKE
        // 0.50 is the midpoint of a measured bracket. It is not derived and this
        // comment does not pretend it is.
        //
        // ⚠⚠⚠ AND THE SECOND LIMB IS THE ONE THE OWNER ACTUALLY CARES ABOUT:
        // ALTITUDE. The three flown configurations separate on median event
        // altitude far more cleanly than on departure count:
        //     reference 53.33 -> 268 m    118 departures   BROKEN
        //     reference 78.0   ->   80.8 m   52 departures   10/10 home
        //     DISARMED         ->   20.8 m   18 departures   4 CRASHES
        // **The configuration with the FEWEST departures killed four aircraft.**
        // Departure count is not the outcome variable; altitude is. A bound must
        // therefore be gated at BOTH ends - it may not push the event altitude
        // up into "cannot descend", and it may not let it fall into "no room to
        // recover".
        // ====================================================================

        /// <summary>
        /// The fraction of the AI's SOLE descent authority that survives the
        /// bound at `speed`. `1 - Overspeed(speed, reference)` by construction,
        /// because `BoundNoseDown` is `Lerp(cmd, Min(cmd,0), Overspeed)` and on
        /// a nose-DOWN command (positive pitch) `Min(cmd,0)` is 0, so exactly
        /// `(1 - Overspeed)` of it is delivered.
        /// ⚠ Above `maxSpeed/2` = 39 m/s this is the ONLY descent authority the
        /// AI has: the AutoAim collective is `num8 == num7 = Clamp01(0.5 +
        /// magnitude*0.001 - speed*0.02)` exactly, a function of RANGE AND SPEED
        /// only, with every altitude term gone from the loop. "A helicopter
        /// descends on the collective, untouched" is FALSE for this AI, and
        /// is the measurement that says so.
        /// </summary>
        internal static float DescentAuthorityRemaining(float speed, float referenceSpeed)
        {
            return 1f - Overspeed(speed, referenceSpeed);
        }

        /// <summary>
        /// MEASURED, not derived: the midpoint of the bracket between the
        /// configuration that flew (0.662 remaining) and the one that could not
        /// descend (0.436 remaining). See the block above for why this is not
        /// sourced from an engine literal.
        /// </summary>
        internal const float DescentAuthorityFloor = 0.5f;

        /// <summary>
        /// MEASURED floor on median event altitude, m. Between the 80.8 m that
        /// came home 10 of 10 and the 20.8 m that crashed four. ⚠ This is the
        /// limb that catches a bound which reduces departures by flying the
        /// aircraft into the ground, which is what disarming did.
        /// </summary>
        internal const float EventAltitudeFloorM = 40f;

        /// <summary>
        /// MEASURED ceiling on the altitude error a bound may leave unclosed, m.
        /// This fix left 255.9 m open with the AI climbing away from it.
        /// </summary>
        internal const float UnclosedAltitudeErrorCeilingM = 250f;

        /// <summary>
        /// THE CAPABILITY GATE, BOTH LIMBS. True only when the bound leaves the
        /// AI enough of its sole descent authority to close its altitude error
        /// AND does not leave it operating so low that a departure has no room.
        /// ⚠ Must be read before any claim that a bound is cheap. A cost proof
        /// is not a safety proof, and this project has now shipped that mistake
        /// twice.
        /// </summary>
        internal static bool CapabilityHolds(float speedFlown, float referenceSpeed,
                                             float medianEventAltM,
                                             float unclosedAltErrorM)
        {
            if (DescentAuthorityRemaining(speedFlown, referenceSpeed)
                < DescentAuthorityFloor) return false;
            if (medianEventAltM < EventAltitudeFloorM) return false;
            if (unclosedAltErrorM > UnclosedAltitudeErrorCeilingM) return false;
            return true;
        }

        /// <summary>Authority limb alone, for the banner, where the flown
        /// altitude numbers of a sortie that has not happened yet are not
        /// available.</summary>
        internal static bool AuthorityLimbHolds(float speedFlown, float referenceSpeed)
        {
            return DescentAuthorityRemaining(speedFlown, referenceSpeed)
                   >= DescentAuthorityFloor;
        }

        // ---- the three flown configurations, as MEASURED --------------------
        // Log readings, not derived values, so the fixture executes the
        // comparison instead of a document asserting it.
        // ⚠ TRANSCRIBED FROM THE SORTIE REPORTS. The archive files named in the
        // handoff (`Build/logs/sortie_D70_BROKEN.log`,
        // `Build/logs/sortie_capdisarmed.log`) are NOT present in this tree -
        // these are the reported medians, and that provenance is stated rather
        // than implied.

        /// <summary>Reference 78 m/s: max speed OBSERVED, and the aircraft flew
        /// its missions - 10 of 10 came home.</summary>
        internal const float D69ObservedMaxSpeedMs = 104.4f;
        /// <summary>Reference 53.333 m/s: max speed OBSERVED. The cap DID hold
        /// speed down, and the aircraft still could not descend.</summary>
        internal const float D70ObservedMaxSpeedMs = 83.4f;
        /// <summary>test-sortie, median `radarAlt` over 260 lines, m.</summary>
        internal const float D70MedianRadarAltM = 267.9f;
        /// <summary>test-sortie, median `altitudeHold` - what the AI was TRYING
        /// to hold while it sat at 267.9 m, m.</summary>
        internal const float D70MedianAltitudeHoldM = 12.0f;
        /// <summary>test-sortie, median achieved vertical speed. POSITIVE: the
        /// aircraft was climbing while 256 m above its own hold.</summary>
        internal const float D70MedianVsMs = +4.1f;
        /// <summary>test-sortie: largest nose-down command the bound removed.</summary>
        internal const float D70LargestNoseDownRemoved = 0.564f;
        /// <summary>Reference 78 m/s: largest nose-down command removed. THE
        /// NUMBER THAT WAS MISREAD AS "NEARLY INERT".</summary>
        internal const float D68LargestNoseDownRemoved = 0.037f;

        // ---- median EVENT altitude, the real outcome variable --------------
        internal const float D70MedianEventAltM = 268f;    // reference 53.33 - BROKEN
        internal const float D69MedianEventAltM = 80.8f;   // reference 78.0 - 10/10 home
        internal const float DisarmedMedianEventAltM = 20.8f;  // DISARMED - 4 crashes

        internal const int D70Departures = 118, D69Departures = 52, DisarmedDepartures = 18;
        internal const int D70Inversions = 25, D69Inversions = 18, DisarmedInversions = 9;
        internal const int DisarmedCrashes = 4, D69Crashes = 0;
        internal const int D70RollEvents = 344, D69RollEvents = 206;

        /// <summary>test-sortie entry-speed distribution from the uncensored
        /// `ENTRY entrySpeed=` field, n=344.</summary>
        internal const float D70EntrySpeedMedianMs = 62.7f, D70EntrySpeedMaxMs = 80.5f;

        /// <summary>Frames the 78 m/s reference engaged on, over which its
        /// 3.7 % per-frame bias was integrated.</summary>
        internal const int D69SpeedCapFrames = 53541;

        /// <summary>
        /// The altitude error the AI was measured to be unable to close with the
        /// reference armed. A bound that leaves this open is not shippable
        /// at ANY leg-time cost, which is the sentence the cost tables never
        /// contained.
        /// </summary>
        internal static float D70UnclosedAltitudeErrorM
        {
            get { return D70MedianRadarAltM - D70MedianAltitudeHoldM; }
        }

        /// <summary>
        /// *** THE CENTRAL FINDING OF THIS DEFECT, AS A NUMBER. ***
        /// The ratio by which the 78 m/s reference moved the median event
        /// altitude, against the 3.7 % per-frame command bias that produced it.
        /// ⚠ this fix measured the 3.7 % and concluded the bound was "structurally
        /// incapable" of doing more - true PER FRAME and false IN AGGREGATE.
        /// Integrated over 53,541 frames it moved the median event altitude from
        /// 20.8 m to 80.8 m, and altitude is what the aircraft survive in.
        /// ⇒ **A tiny per-frame bias integrated over a sortie is NOT inert, and
        /// "the engagement is small" is not evidence that the engagement is
        /// pointless.** This project nearly retracted a working bound on exactly
        /// that reasoning.
        /// </summary>
        internal static float AltitudeGainRatio
        {
            get { return D69MedianEventAltM / DisarmedMedianEventAltM; }
        }

        // ---- OBSERVED engagement counters. Not "we added a bound" - the ------
        // ---- number of frames on which each bound actually CHANGED a value. --
        // Initialised explicitly so the fixture (which links this file but not
        // the engine-facing shell that writes them) does not warn CS0649 and
        // bury a real warning in noise.
        internal static int SpeedCapFrames = 0, DroopFloorFrames = 0;
        internal static float LargestNoseDownRemoved = 0f, LargestDroopLeverRestored = 0f;
        internal static float PeakOverspeedSeen = 0f;
        internal static int RollEventsClosed = 0;
    }
}
