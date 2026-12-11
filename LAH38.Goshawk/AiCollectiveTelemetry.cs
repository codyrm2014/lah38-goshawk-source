using System;
using System.Collections.Generic;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE COLLECTIVE TELEMETRY. READ-ONLY, AND IT EXISTS TO DERIVE
    /// A BOUND FROM HIS NEXT SORTIE RATHER THAN TO TYPE ONE. ***
    ///
    /// WHY THIS IS THE NEXT STEP AND NOT A SLEW LIMIT.
    /// `AiCollective.SlewHits` / `CeilingHits` are counted, but
    /// `AiCollective.Report` has a `_logged` latch, so ONLY THE FIRST CLAMP IN
    /// A SESSION IS EVER LOGGED. The owner's log carries exactly one such line
    /// and it arrived **via ceiling** (0.859 -> 0.857), never via slew. So as of
    /// today there is NO EVIDENCE AT ALL that the raw command ever descends
    /// faster than 1.0/s, and the three steers that asked for a tighter number
    /// than 1.0/s were asking for a constant to be invented. This file measures
    /// the quantity those steers assumed.
    ///
    /// ⚠⚠ THE TWO PATHS ANSWER THE QUESTION DIFFERENTLY, AND THAT ASYMMETRY IS
    /// THE WHOLE INSTRUMENT.
    ///
    ///   * `AutopilotHelo.BoresightAim` writes the collective with a BARE
    ///     `controlInputs.throttle = Mathf.Clamp01(num2)` - a single-frame step
    ///     with no engine rate limit of any kind. Its frame-to-frame difference
    ///     IS the raw command's rate, unbounded, directly observable.
    ///     ⇒ `boresightPeakDown` is the number that settles "does the raw
    ///     command ever descend faster than 1.0/s".
    ///
    ///   * `AutopilotHelo.AutoAim` already rate-limits itself to +/-1.0/s
    ///     (`throttle += Clamp(Clamp01(num8) - throttle, -1*dt, +1*dt)`), so its
    ///     observable rate CANNOT exceed 1.0/s and a peak there proves nothing
    ///     on its own. What IS informative is SATURATION: a frame in which the
    ///     observed down-rate sits on -1.0/s means the engine's own limiter was
    ///     RAILED, i.e. the pre-limiter demand was steeper than 1.0/s.
    ///     ⇒ `autoAimRailedDownFrames` is the indirect evidence for the same
    ///     claim on the path the AI spends the transit on.
    ///
    /// ⚠ AND THE PATH SPLIT IS ALREADY THE PHASE DISCRIMINATOR HE DESCRIBED.
    /// Measured call sites in the helo state machine:
    ///     AIHeloCombatState.cs:573   BoresightAim   <- ENGAGED
    ///     AIHeloCombatState.cs:577   AutoAim        <- transit / disengage-and-return
    ///     AIHeloLandingState.cs:195  AutoAim        <- the >200 m run-in only
    ///     AIHeloTransportState.cs:587,614  AutoAim
    /// His observed trigger set is "departs on disengage-and-return, downslope,
    /// evasive break after a FAILED flare, hard turn, deceleration" and "does
    /// NOT depart while still engaged, while climbing, or while landing". That
    /// maps onto AutoAim-vs-BoresightAim with no extra plumbing: the engaged
    /// phase is the Boresight path, the return leg is the AutoAim path. So the
    /// peaks are kept PER PATH rather than pooled, because pooling them would
    /// destroy exactly the distinction his report is about.
    ///
    /// ⚠ LANDINGS ARE SEPARABLE AND THAT IS WHAT MAKES ANY EVENTUAL LIMIT
    /// SHIPPABLE - restated here because it is the load-bearing half:
    ///     `AIHeloLandingState.cs:178-196` writes the collective DIRECTLY under
    ///     0.2 radarAlt, uses `Autopilot.Hover` inside 200 m, and only calls
    ///     `AutoAim` on the >200 m run-in.
    /// A collective rate limit on AutoAim/BoresightAim therefore cannot reach
    /// the touchdown phase at all. `landingBandFrames` below counts the frames
    /// that arrive through this path while inside the landing band anyway, so
    /// that separability is MEASURED on his sortie and not merely argued from
    /// the listing.
    ///
    /// ⚠ THE PHYSICAL STATE IS CAPTURED AT THE PEAK, NOT AVERAGED. "Dumping
    /// mid-roll is not survivable; completing a ~90 deg roll BEFORE dumping is"
    /// is a statement about the COINCIDENCE of two quantities, so the bank angle
    /// and roll rate at the instant of the worst downward command are recorded
    /// with it. Likewise "when a roll is violent enough to shed the weapon
    /// mounts, the aircraft recovers instantly - store inertia sustains the
    /// departure once it starts": the live rigidbody mass at the peak is the
    /// cheapest available proxy for whether the stores were still on, since a
    /// shed pylon takes its Rigidbody and its store mass with it.
    ///
    /// ⚠⚠ WHY IT CANNOT AFFECT FLIGHT, which is a requirement and not a hope.
    /// Every member of this class READS. It writes nothing to any engine object:
    /// no `ControlInputs` field, no transform, no rigidbody. The whole sampling
    /// body is inside a try/catch that swallows and latches off, so a telemetry
    /// defect degrades to silence rather than to a control glitch. It is called
    /// from the two postfixes that already exist, so it adds no patch, no
    /// MonoBehaviour and no Update hook. The periodic emit is driven off
    /// `Time.time` inside those same postfixes.
    ///
    /// ⚠ SCOPED exactly as the clamp is - through `AiCollective.InScopeInputs`,
    /// which returns null for any aircraft whose `definition.jsonKey` is not
    /// ours. No other aircraft in the game is sampled, logged or read.
    ///
    /// *** THE GREP TOKEN IS `[ai-collective-telemetry]` ***
    /// in `BepInEx/LogOutput.log`. One line per aircraft per emit interval.
    /// A single summary line also carries the token so a sortie in which the AI
    /// never flew is distinguishable from a sortie in which the instrument did
    /// not run.
    /// </summary>
    internal static class AiCollectiveTelemetry
    {
        /// <summary>Seconds between emitted lines, per aircraft. Chosen so a
        /// twenty-minute sortie produces a few hundred lines rather than tens of
        /// thousands - the log has to stay greppable by hand.</summary>
        internal const float EmitIntervalSec = 5f;

        /// <summary>
        /// The rate at which `AutoAim`'s own limiter is considered RAILED
        /// downward. `AutoAim` clamps to exactly `CollectiveRatePerSec` per
        /// second, so anything within this fraction of it is saturation.
        /// ⚠ NOT a tuning constant: it is a measurement tolerance on a rate the
        /// ENGINE sets, and it is deliberately loose enough to survive a
        /// variable frame time.
        /// </summary>
        internal const float RailTolerance = 0.02f;

        /// <summary>
        /// Measurement allowance on the down-rate consequence gate. ⚠
        /// this was an unnamed inline `1.05f`. Measured interval jitter on the
        /// owner's 8,793-row sortie moves the reported peak 0.47 % above the
        /// bound, so 5 % was ten times looser than the noise and could have
        /// absorbed a 4 % real breach silently. NOT a tuning constant: it is a
        /// tolerance on a quantity the frame scheduler sets.
        /// </summary>
        internal const float BoundMeasurementTolerance = 1.02f;

        /// <summary>How long an untouched per-aircraft record is kept before it
        /// is dropped, so a mission change cannot leak entries.</summary>
        private const float StaleAfterSec = 30f;

        private sealed class Track
        {
            public string Name = "?";
            public float LastThrottleAutoAim = float.NaN;
            public float LastThrottleBoresight = float.NaN;
            public float LastSeen;
            public float NextEmit;

            // --- the quantity the steers assumed and nobody had measured ---
            public float AutoAimPeakDown;        // >= 0, units of collective/s
            public float BoresightPeakDown;      // >= 0, units of collective/s
            public int   AutoAimRailedDownFrames;
            public int   AutoAimFrames, BoresightFrames;

            // =============================================================
            // *** THE POST-CLAMP CHANNELS, KEPT SEPARATE FROM THE RAW
            //     ONES ON PURPOSE. ***
            // The requirement is that the next log shows the DELIVERED rate
            // under the derived bound WHILE the raw peaks still record the
            // engine's 60/s demand. If both collapsed to the bound the
            // instrument would have lost the ability to see the demand and
            // could no longer detect a regression - so these are new fields,
            // not a redefinition of the old ones.
            // =============================================================
            public float AutoAimAppliedPeakDown, BoresightAppliedPeakDown;
            public float LastAppliedAutoAim = float.NaN;
            public float LastAppliedBoresight = float.NaN;
            public float LastAppliedTimeAutoAim = float.NaN;
            public float LastAppliedTimeBoresight = float.NaN;
            public int   AppliedOverBoundFrames;   // MUST stay 0. The gate.
            public float WorstAppliedOverBound;

            // --- the quantity that decides the NEXT bound (see the header of
            //     AiCollectiveRates' excursion block): how far the DELIVERED
            //     lever gets down in one unbroken run, and how long that took.
            // ⚠ the detector is now an EVENT detector. The old one could
            // not terminate a run (it ended only on `lever > runStart`, and
            // runStart was the unreachable ceiling), so it reported whole
            // sorties - 435.8 s at worst - and `impliedBound` was an artefact.
            public AiCollectiveRates.DownRun Run;
            public float MaxDownExcursion, MaxDownRunSec, ExcursionAtMaxRunSec;
            public int   CompletedRuns;
            /// <summary>The start lever and airspeed of the DEEPEST completed
            /// event. ⚠ these are the owner's two stated preconditions -
            /// "only roll if im at a collective that i have to keep the nose
            /// down myself, so like 80 and above" and "low speed doesnt have
            /// enough power to roll it so below like 120 its fine" - so the
            /// next sortie can DERIVE the thresholds instead of eyeballing
            /// them. Recorded at the event, not at emit time.</summary>
            public float DeepestRunStartLever, DeepestRunSpeed, DeepestRunDepth;

            /// <summary>*** THE FLOOR'S CONSEQUENCE COUNTER. ***
            /// Frames on which the floor actually RAISED the delivered lever.
            /// ⚠ "A floor exists in the code" is not "the floor moved the
            /// lever" - that is the S82a lesson (a gate that read the slot
            /// INDEX stayed green over a dark screen for five passes). If this
            /// reads 0 while `minAppliedLever` sits at the floor, the floor is
            /// inert and the pass claimed nothing.</summary>
            public int   FloorHits;
            public float MinAppliedLever = float.NaN;
            /// <summary>: frames inside the touchdown band on which our
            /// write actually CHANGED the lever. This is the counter the
            /// separability claim is gated on now; `TouchdownBandFrames` only
            /// says a patched method ran, which the owner's "the aircraft
            /// still land fine" shows is harmless on its own.</summary>
            public int   TouchdownClampChanged;

            // --- instrument-integrity counters. Both measure how much of
            //     the headline was OUR OWN WRITE or a sampling gap. ---
            public float LastSampleTimeAutoAim = float.NaN;
            public float LastSampleTimeBoresight = float.NaN;
            public int   OneFrameFullChops;          // gap-proof full chops
            public int   GappedSamplesAutoAim, GappedSamplesBoresight;
            public float MaxSampleGapSec;
            public int   AutoAimForeignWriteFrames;  // a THIRD writer was there

            // --- phase counters, one frame each, over the whole life ---
            public int DescendFrames, ClimbFrames, HardTurnFrames,
                       DeceleratingFrames, LandingBandFrames, TouchdownBandFrames;

            // --- the physical state captured AT the worst downward command ---
            public string PeakWho = "-";
            public float PeakRate, PeakFrom, PeakTo, PeakAlt, PeakSpeed,
                         PeakVertSpeed, PeakBankDeg, PeakRollRateDeg, PeakMass;

            // ⚠: THE LOADOUT'S LATERAL STATE AT THE SAME INSTANT, so
            // each logged departure carries its own SYMMETRY figure beside its
            // own SEVERITY. The owner's hedge is kept verbatim in
            // AiCollectiveLoadout's header: asymmetry as a TRIGGER is dead and
            // stays dead; this is a low-confidence SEVERITY hypothesis and it
            // is a free passenger on a log that was already being generated.
            // ⚠⚠, MEASURED AND CLOSED: across the 865 lines the sign is
            // AGAINST the hypothesis. P(imbalance | peak > 5/s) = 0.185 (5 of
            // 27) against P(imbalance | peak <= 5/s) = 0.618 (55 of 89);
            // Fisher two-sided p = 0.0001. The severe events are SIGNIFICANTLY
            // LESS likely to carry lateral imbalance. Kept in the log because
            // it is free and because a reversed correlation still wants a
            // second sortie before it is called settled.
            public LateralLoadout PeakLateral;

            public float LastSpeed = float.NaN;
        }

        private static readonly Dictionary<int, Track> _tracks = new Dictionary<int, Track>();
        private static bool _broken;
#if GOSHAWK_TELEMETRY
        private static int _emits;
#endif

        /// <summary>
        /// ⚠ THE ARITHMETIC IS NOT HERE. Every rule lives in
        /// `AiCollectiveRates.cs`, which imports `System` and nothing else so
        /// a standalone unit test can link it and execute the rules
        /// with no Unity and no game install. This file is the engine-facing
        /// shell: it reads fields, calls those rules, and prints. Keeping the
        /// rate maths in a file the fixture cannot compile is how an instrument
        /// ends up unable to report the thing it was built to find.
        /// </summary>
        internal static float DownRate(float previous, float current, float dt)
            => AiCollectiveRates.DownRate(previous, current, dt);

        /// <summary>
        /// Sample one call of one path. `rawCommanded` is the collective the
        /// autopilot produced BEFORE our clamp - that is the "raw command" the
        /// bound has to be derived against, which is why the callers pass the
        /// pre-clamp value and not `ci.throttle` after the write.
        /// </summary>
        internal static void Sample(string who, Autopilot ap, float rawCommanded)
        {
            if (_broken) return;
            try { SampleCore(who, ap, rawCommanded); }
            catch (Exception e)
            {
                _broken = true;
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(
                        "[ai-collective-telemetry] the instrument itself threw and has "
                        + "LATCHED OFF for the rest of this session; the clamp is unaffected "
                        + "because nothing here writes to it: " + e);
            }
        }

        private static void SampleCore(string who, Autopilot ap, float rawCommanded)
        {
            var ac = ap.aircraft;
            if (ac == null) return;
            int id = ap.GetInstanceID();
            if (!_tracks.TryGetValue(id, out var t))
            {
                t = new Track { Name = SafeName(ac), NextEmit = Time.time + EmitIntervalSec,
                                Run = AiCollectiveRates.NewDownRun() };
                _tracks[id] = t;
            }
            float now = Time.time;
            float dt = Time.deltaTime;
            t.LastSeen = now;

            bool boresight = who == "boresight";
            float prev = boresight ? t.LastThrottleBoresight : t.LastThrottleAutoAim;
            float rate = DownRate(prev, rawCommanded, dt);

            // ---------------------------------------------------------------
            // *** THE SAMPLE INTERVAL IS NOW MEASURED, NOT ASSUMED. ***
            // `DownRate` divides by the CURRENT frame's dt, but consecutive
            // samples of ONE path need not be consecutive frames: BoresightAim
            // ran on 0 frames in 636 of the 865 logged rows, so that path is
            // intermittent. A command that fell 1.000 -> 0.000 over two SECONDS
            // and was next seen on the Boresight path reads exactly 60.0/s too,
            // because the divisor is always one fixed step. ⇒ THE HEADLINE
            // CANNOT TELL A ONE-FRAME CHOP FROM A GAP. `OneFrameFullChops` can,
            // and `gapped*` says how often the ambiguity arose.
            // ---------------------------------------------------------------
            float lastSampleTime = boresight ? t.LastSampleTimeBoresight
                                             : t.LastSampleTimeAutoAim;
            float gap = float.IsNaN(lastSampleTime) ? float.NaN : now - lastSampleTime;
            if (!float.IsNaN(gap))
            {
                if (gap > t.MaxSampleGapSec) t.MaxSampleGapSec = gap;
                if (gap > dt * 1.5f)
                {
                    if (boresight) t.GappedSamplesBoresight++;
                    else           t.GappedSamplesAutoAim++;
                }
                if (AiCollectiveRates.IsOneFrameFullChop(gap, dt, prev, rawCommanded))
                    t.OneFrameFullChops++;
            }
            if (boresight) t.LastSampleTimeBoresight = now; else t.LastSampleTimeAutoAim = now;

            if (boresight) { t.LastThrottleBoresight = rawCommanded; t.BoresightFrames++; }
            else           { t.LastThrottleAutoAim   = rawCommanded; t.AutoAimFrames++;   }

            if (boresight)
            {
                if (rate > t.BoresightPeakDown) t.BoresightPeakDown = rate;
            }
            else
            {
                if (rate > t.AutoAimPeakDown) t.AutoAimPeakDown = rate;
                // AutoAim's own limiter railed downward => the PRE-limiter demand
                // was steeper than the engine's 1.0/s. This is the only way to
                // see through that limiter without a transpiler.
                if (AiCollectiveRates.IsRailedDown(
                        rate, AiCollective.CollectiveRatePerSec, RailTolerance))
                    t.AutoAimRailedDownFrames++;
                // ⚠ AND THE SAME READING, HELD TO THE STANDARD IT IMPLIES.
                // AutoAim cannot exceed its own limiter, and our clamp can add
                // at most one bound per frame, so anything above
                // engine + bound had a THIRD writer. 10 of the 128 distinct
                // AutoAim peaks in the owner's log did - four of them at
                // radarAlt 0.9-1.4 m, i.e. a touchdown writer zeroing the
                // lever. Those were being reported as AutoAim rates.
                if (AiCollectiveRates.IsForeignWrite(
                        rate, AiCollective.CollectiveRatePerSec, AiCollective.DownRatePerSec))
                    t.AutoAimForeignWriteFrames++;
            }

            // ---- phase counters, all read-only off the engine's own fields ----
            var rb = ac.rb;
            float vy = rb != null ? rb.velocity.y : 0f;
            float bank = BankDeg(ac.transform);
            float rollRate = rb != null
                ? ac.transform.InverseTransformDirection(rb.angularVelocity).z * Mathf.Rad2Deg
                : 0f;
            float mass = rb != null ? rb.mass : 0f;

            if (AiCollectiveRates.IsDescending(vy)) t.DescendFrames++;
            else if (AiCollectiveRates.IsClimbing(vy)) t.ClimbFrames++;
            if (AiCollectiveRates.IsHardTurn(bank)) t.HardTurnFrames++;
            if (AiCollectiveRates.IsDecelerating(t.LastSpeed, ac.speed, dt))
                t.DeceleratingFrames++;
            t.LastSpeed = ac.speed;
            // `AIHeloLandingState.cs:178-196`: the direct write is under 0.2
            // radarAlt and `Hover` owns everything inside 200 m. A frame that
            // arrives HERE while inside that band is the only thing that could
            // make a limiter on these two methods reach a touchdown, so it is
            // counted rather than assumed to be zero.
            if (AiCollectiveRates.InLandingBand(ac.radarAlt)) t.LandingBandFrames++;
            // ⚠ AND THE BAND THAT ACTUALLY DISCRIMINATES. `radarAlt<200`
            // measured 100 % of frames on 706 of the 865 rows and never fell
            // below 46.8 % - a helicopter is always low, so that counter cannot
            // carry the separability claim. `radarAlt<5` strictly contains the
            // engine's own 0.2-radarAlt direct-write threshold, so THIS is the
            // counter the claim is gated on, and it must read 0 for the claim
            // to hold.
            if (AiCollectiveRates.InTouchdownBand(ac.radarAlt)) t.TouchdownBandFrames++;

            // ---- the state AT the peak, whichever path produced it ----
            if (rate > t.PeakRate)
            {
                t.PeakRate = rate;
                t.PeakWho = who;
                t.PeakFrom = prev;
                t.PeakTo = rawCommanded;
                t.PeakAlt = ac.radarAlt;
                t.PeakSpeed = ac.speed;
                t.PeakVertSpeed = vy;
                t.PeakBankDeg = bank;
                t.PeakRollRateDeg = rollRate;
                t.PeakMass = mass;
                // ⚠ READ AT THE PEAK, NOT AVERAGED AND NOT READ AT EMIT TIME.
                // The claim under test is a COINCIDENCE between an imbalance
                // and a severity, so the imbalance has to be sampled at the
                // same instant as the worst command - an emit-time read would
                // be up to EmitIntervalSec stale and could describe a
                // different loadout entirely after a pylon is shed.
                t.PeakLateral = AiCollectiveLoadout.Read(ac);
            }

            if (now >= t.NextEmit)
            {
                t.NextEmit = now + EmitIntervalSec;
                Emit(id, t, now);
            }
            Purge(now);
        }

        /// <summary>
        /// *** THE POST-CLAMP CHANNEL. THE CONSEQUENCE GATE LIVES HERE. ***
        ///
        /// `Sample` measures what the ENGINE asked for. This measures what the
        /// AIRCRAFT GOT, after our ceiling and our down-rate bound. Both are
        /// kept, separately, because requirement ④ is that the next log shows
        /// the delivered rate under the bound WHILE the raw peak still records
        /// the 60/s demand - if the two collapsed into one number the
        /// instrument would have lost the ability to see the demand and could
        /// no longer detect a regression.
        ///
        /// ⚠ `appliedOverBound` is the GATE and it must read 0. It is not
        /// "a clamp exists": it is the delivered lever's own measured rate
        /// compared against the bound, every frame, on the real aircraft.
        ///
        /// ⚠ AND THE INTERVAL IS THE PATH'S OWN, not `Time.deltaTime`, so a
        /// gap between two engagements cannot be reported as a violation.
        /// Read-only, like everything else in this file.
        /// </summary>
        internal static void SampleApplied(string who, Autopilot ap, float applied)
        {
            if (_broken) return;
            try { SampleAppliedCore(who, ap, applied); }
            catch
            {
                _broken = true;
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(
                        "[ai-collective-telemetry] the POST-CLAMP channel threw and the "
                        + "instrument has LATCHED OFF for the rest of this session; the clamp "
                        + "is unaffected because nothing here writes to it.");
            }
        }

        private static void SampleAppliedCore(string who, Autopilot ap, float applied)
        {
            if (ap == null) return;
            int id = ap.GetInstanceID();
            if (!_tracks.TryGetValue(id, out var t)) return;   // Sample() creates
            bool boresight = who == "boresight";
            float now = Time.time;

            float prev = boresight ? t.LastAppliedBoresight : t.LastAppliedAutoAim;
            float prevT = boresight ? t.LastAppliedTimeBoresight : t.LastAppliedTimeAutoAim;
            float interval = float.IsNaN(prevT) ? float.NaN : now - prevT;

            if (!float.IsNaN(prev) && !float.IsNaN(interval) && interval > 0f)
            {
                float r = AiCollectiveRates.DownRate(prev, applied, interval);
                if (boresight) { if (r > t.BoresightAppliedPeakDown) t.BoresightAppliedPeakDown = r; }
                else           { if (r > t.AutoAimAppliedPeakDown)   t.AutoAimAppliedPeakDown = r;   }

                // ---- THE GATE. The bound, plus a measurement allowance for a
                // variable sample interval; anything above it is a real breach.
                // ⚠⚠ THE ALLOWANCE WAS 1.05 AND THAT IS TEN TIMES THE
                // JITTER IT EXISTS TO ABSORB. Measured on the owner's second
                // sortie (8,793 rows): the reported APPLIED peak reached
                // 0.861/s against the 0.857/s bound - **0.47 % over** - while
                // OVERBOUND stayed 0. Both readings were correct and they
                // looked contradictory only because the gate tolerated 5 %.
                // A consequence gate that is 5 % loose about its own quantity
                // can hide a 4 % real breach, which is exactly the shape this
                // project keeps shipping. 1.02 is still four times the
                // measured 0.47 % interval jitter and four times tighter than
                // before, so it absorbs the noise without absorbing a defect.
                float bound = AiCollective.DownRatePerSec * BoundMeasurementTolerance;
                if (r > bound)
                {
                    t.AppliedOverBoundFrames++;
                    if (r > t.WorstAppliedOverBound) t.WorstAppliedOverBound = r;
                }

                // ---- the quantity that decides the NEXT bound ----
                // ⚠ a COMPLETED event only. The detector returns true
                // once per event, so these maxima are over finished descents
                // rather than over a run that never terminates.
                if (AiCollectiveRates.StepDownRun(ref t.Run, applied, interval,
                                                  out float depth, out float runSec,
                                                  out float runStartLever))
                {
                    t.CompletedRuns++;
                    if (depth > t.MaxDownExcursion)
                    {
                        t.MaxDownExcursion = depth;
                        // the owner's two preconditions, captured AT the
                        // deepest event so the next sortie can derive his
                        // ~0.80 collective and ~120 kt thresholds rather than
                        // taking the cockpit eyeball as a constant.
                        t.DeepestRunDepth = depth;
                        // ⚠⚠⚠ WAS `depth + applied`, WHICH
                        // REPORTED 1.429 - ABOVE BOTH THE 0.857 LEVER CEILING
                        // AND THE 1.1 SWASHPLATE CLAMP, i.e. a number that
                        // cannot exist. `applied` on the closing frame is the
                        // sample that ROSE and ended the run, so it sits above
                        // the trough and `depth + applied` overstated the start
                        // by the first frame of recovery. The detector now
                        // RETURNS the event's own StartLever; see
                        // AiCollectiveRates.StepDownRun for the full arithmetic.
                        t.DeepestRunStartLever = runStartLever;
                        var acS = ap.aircraft;
                        t.DeepestRunSpeed = acS != null ? acS.speed : float.NaN;
                    }
                    if (runSec > t.MaxDownRunSec)
                    {
                        t.MaxDownRunSec = runSec;
                        t.ExcursionAtMaxRunSec = depth;
                    }
                }
            }

            // *** THE FLOOR'S CONSEQUENCE, MEASURED ON THE DELIVERED
            // LEVER. *** Not "a floor exists": the floor is only doing
            // something if the lever is actually arriving AT it, and the
            // minimum delivered lever is the number that says so.
            if (float.IsNaN(t.MinAppliedLever) || applied < t.MinAppliedLever)
                t.MinAppliedLever = applied;
            if (applied <= AiCollectiveRates.Floor + 1e-6f) t.FloorHits++;

            // ================================================================
            // *** THE TOUCHDOWN-BAND COUNTER, RE-SCOPED TO A
            //     CONSEQUENCE - BECAUSE THE PRESENCE COUNTER WENT RED ON A
            //     HEALTHY AIRCRAFT. ***
            // `radarAlt<5` fired on 1,643 frames on one airframe and 83 on
            // another, and the owner's independent observation is "the
            // aircraft still land fine". So "a patched method RAN inside the
            // touchdown band" is a BAND OVERLAP, not a hazard: AutoAim is
            // still being called while the aircraft is on or near the ground
            // and the only thing that matters is whether our write changed
            // what it was given. THIS is the discriminating counter - frames
            // inside the band on which the delivered lever actually DIFFERS
            // from the engine's command. `radarAlt<5` is kept beside it
            // because a presence counter that is known to overlap is still
            // the denominator.
            // ================================================================
            var acT = ap.aircraft;
            if (acT != null && AiCollectiveRates.InTouchdownBand(acT.radarAlt))
            {
                float rawBefore = boresight ? t.LastThrottleBoresight : t.LastThrottleAutoAim;
                if (!float.IsNaN(rawBefore) && Mathf.Abs(applied - rawBefore) > 1e-6f)
                    t.TouchdownClampChanged++;
            }

            if (boresight) { t.LastAppliedBoresight = applied; t.LastAppliedTimeBoresight = now; }
            else           { t.LastAppliedAutoAim   = applied; t.LastAppliedTimeAutoAim   = now; }
        }

        /// <summary>Signed bank angle in degrees: positive right wing down.
        /// The trigonometry is in `AiCollectiveRates` so the sign is testable -
        /// a sign error here would silently invert his mid-roll hypothesis.</summary>
        internal static float BankDeg(Transform tr)
            => tr == null ? 0f : AiCollectiveRates.BankDegFromRightY(tr.right.y);

        private static string SafeName(Aircraft ac)
        {
            try
            {
                var n = ac.UniqueName;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch { }
            return ac.name;
        }

        private static void Emit(int id, Track t, float now)
        {
            // *** RELEASE: this entire diagnostic line (measured at ~1.3 KB
            // x 720 emits/hour/AI Goshawk = ~930 KB/hour/aircraft, without
            // ever having been load-tested against more than one airborne
            // AI Goshawk) is compiled OUT below. `Sample`/`SampleApplied`
            // above still run in full in BOTH configs - they feed nothing
            // back into `AiCollective.Limit` (the actual clamp, a different
            // file) and cost nothing to keep computing; only the log OUTPUT
            // is removed.
#if !GOSHAWK_TELEMETRY
            return;
#else
            if (GoshawkPlugin.Log == null) return;
            _emits++;
            GoshawkPlugin.Log.LogInfo(
                "[ai-collective-telemetry] id=" + id + " unit=" + t.Name
                + " t=" + now.ToString("0.0")
                // the two clamp counters, which until now were counted and never printed
                + " | ceilingHits=" + AiCollective.CeilingHits
                + " slewHits=" + AiCollective.SlewHits
                // *** the numbers the bound has to be derived from ***
                + " | boresightPeakDown=" + t.BoresightPeakDown.ToString("0.000") + "/s"
                + " (UNBOUNDED path, " + t.BoresightFrames + " frames)"
                + " autoAimPeakDown=" + t.AutoAimPeakDown.ToString("0.000") + "/s"
                + " (engine-limited to " + AiCollective.CollectiveRatePerSec.ToString("0.0")
                + "/s, " + t.AutoAimFrames + " frames)"
                + " autoAimRailedDown=" + t.AutoAimRailedDownFrames
                + " frames (=pre-limiter demand steeper than "
                + AiCollective.CollectiveRatePerSec.ToString("0.0") + "/s)"
                // *** WHAT THE AIRCRAFT ACTUALLY GOT, beside what it was
                // asked for. The raw peaks above MUST still read ~60/s or the
                // instrument has stopped being able to see the demand. ***
                + " | APPLIED boresight=" + t.BoresightAppliedPeakDown.ToString("0.000") + "/s"
                + " autoaim=" + t.AutoAimAppliedPeakDown.ToString("0.000") + "/s"
                + " bound=" + AiCollective.DownRatePerSec.ToString("0.000") + "/s"
                + " OVERBOUND=" + t.AppliedOverBoundFrames + " frames"
                + (t.AppliedOverBoundFrames > 0
                     ? " worst=" + t.WorstAppliedOverBound.ToString("0.000") + "/s *** THE "
                       + "DOWN-RATE BOUND IS BEING EXCEEDED ON THE DELIVERED LEVER ***"
                     : "")
                + " upStepsPastEngineRate=" + AiCollective.UpSteps
                + " largestUpStep=" + AiCollective.LargestUpStep.ToString("0.0000")
                // the quantity that decides the NEXT bound
                + " | RUN n=" + t.CompletedRuns
                + " maxDownExcursion=" + t.MaxDownExcursion.ToString("0.000")
                + " maxDownRunSec=" + t.MaxDownRunSec.ToString("0.000")
                + " excursionAtMaxRun=" + t.ExcursionAtMaxRunSec.ToString("0.000")
                + " hoverLossExcursion=" + AiCollectiveRates.HoverLossExcursion.ToString("0.000")
                + " impliedBound=" + AiCollectiveRates.BoundFromRun(t.MaxDownRunSec).ToString("0.000")
                + "/s (INSTRUMENT ONLY - nothing is sized from it)"
                // *** THE FLOOR - REVERTED AND INERT. ***
                // ⚠⚠ LINE FORMAT: no key is added, removed, renamed or
                // reordered by the revert. `FLOOR`, `floorHits=`,
                // `minAppliedLever=` and `worstSpan=` are all in place and in
                // order. What changed is two VALUES: FLOOR now prints the
                // APPLIED floor (0.000 while inert) and worstSpan the APPLIED
                // span (0.857), so `FLOOR 0.000 ... worstSpan=0.857`
                // identifies a reverted build from the log alone.
                + " | FLOOR " + AiCollectiveRates.AppliedFloor.ToString("0.000")
                + " (= Chicane collectiveMin " + AiCollectiveRates.CollectiveMinChicane.ToString("0.0")
                + " - ours " + AiCollectiveRates.CollectiveMinOurs.ToString("0.0")
                + " = " + AiCollectiveRates.Floor.ToString("0.000")
                + " DERIVED, but REVERTED and INERT unless "
                + AiCollectiveRates.FloorArmEnv + " is set - the turn case "
                + "regressed under it; armed=" + AiCollectiveRates.FloorArmed + ")"
                + " floorHits=" + t.FloorHits + " frames"
                + " minAppliedLever=" + t.MinAppliedLever.ToString("0.000")
                + " worstSpan=" + AiCollectiveRates.AppliedWorstSpan.ToString("0.000")
                // ⚠⚠: THIS BANNER'S MEANING INVERTED WITH THE REVERT
                // AND IS RE-WORDED RATHER THAN LEFT TO MISLEAD. While the
                // floor was armed, floorHits==0 meant "the floor never bit".
                // With it inert, `floorHits` is keyed to the DERIVED 0.100 and
                // counts frames on which the UNMODIFIED aircraft reached or
                // passed it - so a ZERO now means the AI never goes that low
                // on its own, which would retire the floor as a lever
                // altogether. That is a finding, not a null result.
                + (t.FloorHits == 0 && t.CompletedRuns > 0
                     ? " *** THE UNMODIFIED AI NEVER REACHED THE DERIVED 0.100 ON THIS "
                       + "SORTIE - the floor would have been inert anyway and is not the "
                       + "lever ***" : "")
                // the owner's two preconditions, at the deepest event
                + " | DEEPEST depth=" + t.DeepestRunDepth.ToString("0.000")
                + " startLever=" + t.DeepestRunStartLever.ToString("0.000")
                + " speed=" + t.DeepestRunSpeed.ToString("0.0") + "m/s"
                + " (his thresholds: startLever>~0.80 AND speed>~62m/s/120kt)"
                // instrument integrity,: how much of the headline was
                // our own write or a sampling gap
                + " | INTEGRITY oneFrameFullChops=" + t.OneFrameFullChops
                + " gappedSamples=" + t.GappedSamplesBoresight + "/" + t.GappedSamplesAutoAim
                + " maxGap=" + t.MaxSampleGapSec.ToString("0.000") + "s"
                + " autoAimForeignWrites=" + t.AutoAimForeignWriteFrames
                // phases, his trigger set
                + " | descend=" + t.DescendFrames + " climb=" + t.ClimbFrames
                + " bank>45=" + t.HardTurnFrames + " decel=" + t.DeceleratingFrames
                + " radarAlt<200=" + t.LandingBandFrames
                + " radarAlt<5=" + t.TouchdownBandFrames
                + " touchdownClampChanged=" + t.TouchdownClampChanged
                + (t.TouchdownClampChanged > 0
                     ? " *** OUR WRITE CHANGED THE LEVER INSIDE THE TOUCHDOWN BAND - this is "
                       + "the counter that can threaten a landing; radarAlt<5 alone is a band "
                       + "overlap and the owner reports landings fine ***" : "")
                // the coincidence he described, captured at the worst instant
                + " | PEAK via=" + t.PeakWho + " rate=" + t.PeakRate.ToString("0.000") + "/s"
                + " lever=" + t.PeakFrom.ToString("0.000") + "->" + t.PeakTo.ToString("0.000")
                + " radarAlt=" + t.PeakAlt.ToString("0.0")
                + " speed=" + t.PeakSpeed.ToString("0.0")
                + " vs=" + t.PeakVertSpeed.ToString("0.0")
                + " bank=" + t.PeakBankDeg.ToString("0.0")
                + " rollRate=" + t.PeakRollRateDeg.ToString("0.0")
                + " mass=" + t.PeakMass.ToString("0")
                // the symmetry figure beside the severity figure
                + " | LATERAL " + t.PeakLateral);
#endif
        }

        private static void Purge(float now)
        {
            if (_tracks.Count < 2) return;
            List<int> dead = null;
            foreach (var kv in _tracks)
                if (now - kv.Value.LastSeen > StaleAfterSec)
                    (dead ?? (dead = new List<int>())).Add(kv.Key);
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) _tracks.Remove(dead[i]);
        }

        /// <summary>
        /// Announced once at Awake, so a sortie in which the AI never flew is
        /// DISTINGUISHABLE from a sortie in which the instrument did not run.
        /// ⚠ A silent instrument reads exactly like a quiet aircraft, and this
        /// project has already shipped "measured, printed, never bounded" once.
        /// </summary>
        internal static string Banner()
        {
#if GOSHAWK_TELEMETRY
            return "[ai-collective-telemetry] ARMED. One line per AI Goshawk every "
                   + EmitIntervalSec.ToString("0") + " s on the two engine collective "
                   + "paths. GREP THIS EXACT TOKEN. boresightPeakDown is the raw "
                   + "command's own downward rate (BoresightAim has NO engine rate "
                   + "limit, so it is unbounded and directly observable); "
                   + "autoAimRailedDown counts frames where AutoAim's own "
                   + AiCollective.CollectiveRatePerSec.ToString("0.0") + "/s limiter was "
                   + "RAILED downward, which is the only visible evidence that its "
                   + "PRE-limiter demand was steeper. ZERO LINES with AI Goshawks "
                   + "airborne means the instrument did not run - not that the lever "
                   + "never moved.";
#else
            // *** RELEASE: the per-5s-per-aircraft Emit() line below is
            // compiled OUT (see Emit()) - this banner must say so rather than
            // repeat the DEV-build "ARMED" claim, which would be a lie in
            // this config (measured at ~1.3 KB/line x 720 lines/hour/AI
            // Goshawk = ~930 KB/hour/aircraft if it were armed here). The
            // clamp itself (AiCollective.Limit) is UNCHANGED and still runs;
            // only this diagnostic's log OUTPUT is gone.
            return "[ai-collective-telemetry] DISABLED in this RELEASE build - "
                   + "compiled out. The clamp this instrument "
                   + "watches (AiCollective.Limit) is unaffected; only the per-5s "
                   + "diagnostic log line is gone.";
#endif
        }

#if GOSHAWK_TELEMETRY
        /// <summary>For the fixture: how many lines have been emitted.</summary>
        internal static int EmitCount => _emits;
#endif
    }
}
