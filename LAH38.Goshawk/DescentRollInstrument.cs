using System;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** WHAT **COMMANDS** THE DESCENT, AND WHETHER THE ROLL CHANNEL IS
    /// SATURATED WHILE IT HAPPENS. INSTRUMENT ONLY - NOTHING IS BOUND, NOTHING
    /// IS CLAMPED, NOTHING IS WRITTEN. ***
    ///
    /// The owner's numbers: −20 to −29 m/s at 26–47 m AGL is 3,900–5,700 ft/min
    /// inside 150 ft of terrain, ~1.5 s from impact; and *"shallow descents dont
    /// seem to do it as often"*. With the anti-torque mechanism, VRS and ground
    /// effect all measured dead at this fix, the surviving candidate is the plain
    /// one: the AI commands a descent it cannot stop.
    ///
    /// ====================================================================
    /// ⚠⚠⚠ READ THE ATTACK PATH FIRST - IT CORRECTS THE BRIEF'S LEAD.
    /// ====================================================================
    /// `AutopilotHelo.BoresightAim` (AutopilotHelo.cs:48-92), in order:
    ///
    ///   :50  value = aircraft.radarAlt - altitudeHold;
    ///   :51  value = Mathf.Clamp(value, -40f, 20f);
    ///   :54  vector = self.normalized * aircraft.speed - aircraft.rb.velocity;
    ///   :56  value -= vector.y;
    ///   :63  num2 = 0.4f - value * ((value &lt; 0f) ? 1f : 0.02f)
    ///                    - aircraft.rb.velocity.y * 0.2f;
    ///   :77  num2 += Mathf.Min((meanRPM - nominalRPM) * 1.5f, 0f);
    ///   :78  num2 += meanVRSFactor * 2f;
    ///   :90  controlInputs.throttle = Mathf.Clamp01(num2);
    ///
    /// ⚠ CORRECTION ①. THE 50× GAIN ASYMMETRY IS THE OTHER WAY ROUND FROM THE
    /// WAY THE BRIEF READS IT. `value` is positive when the aircraft is ABOVE
    /// its hold altitude. So gain 1.0 is the **climb-ward** branch (`value &lt; 0`,
    /// below the hold, strong correction) and gain **0.02 is the descent-ward
    /// branch**. The 50× collapse does not *drive* a descent; it makes the
    /// altitude channel 50× LESS willing to take collective off when it is
    /// high, and - the half that matters - it means a `value` pushed positive by
    /// the aim geometry is almost ignored.
    ///
    /// ⚠ CORRECTION ②, AND IT IS THE REAL MECHANISM IN `value -= vector.y`.
    /// `vector.y` is **the vertical speed the AI WANTS minus the vertical speed
    /// it HAS** (`self.normalized * speed` is the velocity that would close on
    /// the aim point at current speed). Aiming down at a target it has not yet
    /// matched makes `vector.y` NEGATIVE, so `value -= vector.y` pushes `value`
    /// UP - the altitude channel is told it is HIGHER than it is, by the amount
    /// of descent rate it has not yet achieved, and that instantly selects the
    /// 0.02 gain. **The aim geometry is injected into the altitude error, and
    /// the clamp at :51 happens BEFORE it, so nothing bounds the result.** That
    /// is the structural coupling the brief was pointing at, and it is
    /// describable in one sentence the owner can falsify: *the steeper it is
    /// aiming, the less the altitude channel believes it is descending.*
    ///
    /// ⚠ CORRECTION ③, AND IT IS WHY THIS PASS BUILDS NO BOUND. At −25 m/s the
    /// `- rb.velocity.y * 0.2f` term alone contributes **+5.0** to `num2`,
    /// which saturates `Clamp01` on its own. So on the arithmetic the AI should
    /// already be commanding **FULL** collective during the dive, and an
    /// altitude-channel lever would buy nothing. The term that can still take it
    /// to zero is the droop relay at :77 - `Min((RPM - nominalRPM) * 1.5, 0)`
    /// - where **30 rpm of droop subtracts 45** and `Clamp01` floors the result.
    /// ⇒ THE TWO CANDIDATES ARE NOW DISTINGUISHABLE IN ONE SORTIE, which is the
    /// whole point of this instrument: if `num2PreClamp` is ≥ 1 at the deepest
    /// event, the command is NOT the problem and the power is; if it is ≤ 0
    /// because of the droop term, the relay is. The instrument prints both
    /// terms separately so nobody has to infer which.
    ///
    /// ====================================================================
    /// ⚠⚠ THE ROLL CHANNEL, AND THE DEAD INTEGRATOR - CONFIRMED, AND IT IS
    ///    **ENGINE-WIDE**, WHICH RETIRES IT AS A THING OUR AIRCRAFT DOES.
    /// ====================================================================
    /// `Autopilot.HoverController.ApplyInputs` (Autopilot.cs:89-91) is the ONLY
    /// place all three axes are produced, on the hover path AND both AI attack
    /// paths:
    ///
    ///   inputs.roll = Mathf.Clamp(zPID.GetOutput(error.z,
    ///                     localAngularVelocity.z, 0f, Time.fixedDeltaTime), -1f, 1f);
    ///
    /// and the overload it reaches, `PID.GetOutput(currentError, measuredD,
    /// iThreshold, deltaTime)` at `PID.cs:90-95`, is:
    ///
    ///   i = ((Mathf.Abs(p) &lt; iThreshold) ? (i + p * deltaTime) : 0f);
    ///   return p * pFactor + i * iFactor + measuredD * dFactor;
    ///
    /// With `iThreshold` a literal `0f`, `Mathf.Abs(p) &lt; 0` is false for EVERY
    /// p **including p == 0**, so `i` is not merely never charged - it is
    /// **assigned 0f on every single tick**. The integrator is structurally
    /// dead and `iFactor` multiplies an exact zero.
    ///
    /// ⇒ THREE CONSEQUENCES, AND THE THIRD IS THE ONE THAT MATTERS:
    ///   ① it is dead on ALL THREE AXES, not just roll - pitch and yaw pass the
    ///      same literal `0f`;
    ///   ② the serialized `I` term of `rollHoverPID`/`pitchHoverPID`/
    ///      `yawHoverPID` is a DEAD VALUE on every aircraft in the game;
    ///   ③ ⚠⚠ **IT IS A LITERAL IN THE BASE `Autopilot` CLASS, SO IT IS
    ///      ENGINE-WIDE.** Every helicopter the game ships flies with a P–D
    ///      hover controller. **It is therefore NOT something our aircraft does
    ///      that theirs does not, and it cannot by itself explain why ours
    ///      departs and the Chicane does not.** The hypothesis is not dead -
    ///      a P–D controller genuinely cannot null a steady moment - but the
    ///      asymmetry has to come from the MOMENT or the INERTIA, not from the
    ///      controller being broken on ours.
    ///
    /// ⇒ SO THE INSTRUMENT ASKS THE QUESTION THAT IS STILL OPEN: **is the roll
    /// command SATURATED during the departure?** `error.z * 0.05 +
    /// localAngularVelocity.z * 0.5`, clamped to ±1. At the measured −100°/s
    /// (−1.745 rad/s) the D term ALONE is 0.87, so the channel is within 13 %
    /// of saturation on rate before the attitude error contributes anything.
    /// **If it is saturated, the answer is AUTHORITY, not tuning, and no gain
    /// change helps** - which is exactly the discriminator worth one sortie.
    ///
    /// ⚠ The live `i` is read OUT OF THE PID BY REFLECTION every sample, so
    /// "the integrator is dead" is MEASURED IN FLIGHT rather than read out of a
    /// decompiler listing. `iMaxAbs` must stay exactly 0.000000.
    ///
    /// ====================================================================
    /// ⚠ THE INERTIA / MASS CORRELATION, FOR THE OWNER'S OBSERVATION
    /// ====================================================================
    /// Owner, verbatim and hedged: *"yes more weight on the pylons seems to
    /// help but i dont have numbers to prove it"*. Asking him to prove it is
    /// the wrong move - the instrument already exists. `AiCollectiveLoadout`
    /// reads per-side store mass and station, so every event line carries the
    /// mass AND its spanwise radius, and the correlation can be built after the
    /// fact from the log with no extra sorties and no instruction to him.
    ///
    /// ⚠⚠ AND THE HONEST DISCRIMINATOR, BECAUSE TWO MECHANISMS BOTH PREDICT
    /// "HEAVIER IS BETTER":
    ///   * ROLL INERTIA goes as mass × radius², so it tracks the **second
    ///     moment** `sum(m*r²)`, which this line emits as `rollInertiaKgM2`;
    ///   * the THRUST-DEFICIT story goes as **total mass** alone, because more
    ///     mass means more collective to hover and therefore less margin at the
    ///     bottom of a dump.
    /// Same mass at a different RADIUS separates them and nothing else does.
    /// ⚠ There is **no centreline station on this aircraft**, so the
    /// heavy-centreline-versus-heavy-outboard test is not available - the
    /// discriminator has to come from the spread of radii the real stations
    /// give (S1/S2 differ in span), which is why the radius is emitted per side
    /// rather than just the mass.
    ///
    /// ⚠⚠ NOTHING HERE IS A LEVER. No bound, no cap, no gain moved. The owner
    /// instructed one clean baseline sortie on the reverted build first, and the
    /// floor is why: a cost proof is not a safety proof.
    ///
    /// ⚠ SEPARATE LOG LINE, SEPARATE TAG. `[descent-roll]` is NOT
    /// `[ai-collective-telemetry]`. The line is parsed by the owner and
    /// the baseline sortie depends on it, so not one key in it is added,
    /// removed, renamed or reordered by this file.
    /// </summary>
    internal static class DescentRollInstrument
    {
        /// <summary>*** THE GREP TOKEN. ***</summary>
        internal const string LogTag = "[descent-roll]";

        /// <summary>*** THE SECOND GREP TOKEN, AND IT IS SEPARATE ON
        /// PURPOSE. *** `[roll-event]` is ONE LINE PER COMPLETED EVENT and is
        /// the line to count; `[descent-roll]` stays a time-sampled state dump
        /// and is NOT countable. Mixing them is how 692 interval samples got
        /// published as 692 events. Count `[roll-event]`, read
        /// `[descent-roll]`.</summary>
        internal const string RollEventTag = "[roll-event]";

        /// <summary>Emit no more than one line per this many seconds per
        /// aircraft, plus one immediately whenever a new deepest event is set.
        /// The attack paths run at 50 Hz and a per-tick line would bury the
        /// telemetry line the owner parses.</summary>
        private const float EmitIntervalSec = 5f;

        /// <summary>The engine's own literals, named here so the arithmetic
        /// below is traceable to a line rather than to a memory.</summary>
        internal const float AltGainClimb = 1.00f;   // AutopilotHelo.cs:63, value < 0
        internal const float AltGainDescend = 0.02f; // AutopilotHelo.cs:63, value >= 0
        internal const float VertDampGain = 0.20f;   // AutopilotHelo.cs:63
        internal const float VrsGain = 2.00f;        // AutopilotHelo.cs:78
        internal const float AltClampLo = -40f;      // AutopilotHelo.cs:51
        internal const float AltClampHi = 20f;       // AutopilotHelo.cs:51

        /// <summary>
        /// ⚠⚠⚠ CORRECTION. *** `DroopGain = 1.50f` IS GONE, AND IT IS THE
        /// SINGLE BIGGEST DEFECT THIS INSTRUMENT HAD. ***
        ///
        /// 1.5 is `BoresightAim`'s coefficient (AutopilotHelo.cs:77). This file
        /// applied it on BOTH paths, and `via=autoaim` ran **691 of 692
        /// samples**, where the coefficient is **1.0** (AutopilotHelo.cs:104)
        /// and the term is additionally **gated off at or below 7 m radarAlt**
        /// (AutopilotHelo.cs:186). So the published peak `droopTerm = -44.849`
        /// is wrong three ways at once: 1.5x a 1.0-coefficient quantity, on the
        /// wrong path, through a gate that was not modelled - and the frame it
        /// was measured on had `radarAlt = 4.8 m`, **below the gate, where the
        /// engine applied no droop term at all.**
        ///
        /// The per-path, per-gate term now comes from
        /// `AiSpeedCap.EngineDroopTerm(which, ...)`, which is the same function
        /// the this fix bound is derived against, so the instrument and the bound
        /// cannot disagree about what the engine did.
        ///
        /// ⚠ THE SAME CLASS OF ERROR IS STILL PRESENT IN THE `ALTCH` AND
        /// `COLLECTIVE` BLOCKS AND IS NOW LABELLED RATHER THAN SILENT.
        /// `num2Base` is `0.4 + altTerm + vertDampTerm` - **`BoresightAim`'s
        /// expression**. On `AutoAim` the collective is
        ///     num8 = Lerp(a3, num7, num3 * 2) + 0.5*urgency + vrs + droop
        ///     a3   = 0.4 - num4 * ((num4 &lt; 0) ? 1 : 0.05) - vy * 0.2
        ///     num7 = Clamp01(0.5 + magnitude*0.001 - speed*0.02)
        ///     num3 = SmoothStep(0, 1, speed / maxSpeed)
        /// and `Mathf.Lerp` clamps `t`, so **`num3 * 2 &gt;= 1` whenever
        /// `speed &gt;= maxSpeed/2 = 39 m/s`, at which point `num8 == num7`
        /// EXACTLY and `a3` - every altitude and vertical-speed term - leaves
        /// the loop.** The aircraft was above 39 m/s for essentially the whole
        /// sortie. ⇒ **`num2Base`, `altTerm`, `vertDampTerm` and `num2PreClamp`
        /// are quantities the AutoAim path never computed.** The line now prints
        /// the real `num7`, `num3` and the previously-missing
        /// `0.5 * terrainAvoidanceUrgency` beside them, and flags the block.
        ///
        /// ⚠ `0.5 * terrainAvoidanceUrgency` (AutopilotHelo.cs:184) was absent
        /// entirely and reaches **+3.75** - the single largest term in the real
        /// expression, and the one that fires at a ridge, which is where the
        /// owner says the departures live.
        /// </summary>
        internal const string DroopGainRetracted =
            ": DroopGain 1.50 retracted - it is BoresightAim's coefficient and "
            + "AutoAim ran 691/692 samples at coefficient 1.0 behind a 7 m gate";

        // ---- the deepest event, and the counters the report quotes ----------
        internal static int Samples;
#if GOSHAWK_TELEMETRY
        internal static int EmittedLines;
#endif
        internal static int RollSaturatedFrames, RollNearSatFrames;
        internal static int ThrottleSatHighFrames, ThrottleSatLowFrames;
        internal static int DroopRelayFrames;
        internal static float IntegratorMaxAbs;      // MUST stay 0.000000
        internal static bool IntegratorReadable;

        internal static float DeepestVs = 0f;        // most negative vertical speed seen
        internal static string DeepestLine = "(no event yet)";

#if GOSHAWK_TELEMETRY
        private static float _lastEmit = -999f;
#endif
        private static bool _bannerDone;
        private static bool _broken;

        // ------------------------------------------------------------- refs
        private static readonly FieldInfo FHoverController =
            AccessTools.Field(typeof(Autopilot), "hoverController");
        private static readonly FieldInfo FRotorShafts =
            AccessTools.Field(typeof(AutopilotHelo), "rotorShafts");
        private static readonly FieldInfo FNominalRpm =
            AccessTools.Field(typeof(AutopilotHelo), "nominalRPM");
        private static FieldInfo _fZPid, _fPidI, _fPidP, _fPFactor, _fIFactor, _fDFactor;

        internal static bool ShouldApply(string jsonKey)
            => TacScreenBothPicturesRules.ShouldApply(jsonKey, SalvoOrder.GoshawkJsonKey);

        /// <summary>
        /// Announced once, so a sortie in which the AI never flew is
        /// DISTINGUISHABLE from a sortie in which the instrument did not run.
        /// A silent instrument reads exactly like a quiet aircraft.
        /// </summary>
        internal static string Banner()
        {
#if GOSHAWK_TELEMETRY
            return LogTag + " ARMED. One line per AI Goshawk every "
                   + EmitIntervalSec.ToString("0") + " s on BOTH attack paths, plus one on "
                   + "every new deepest descent. GREP THIS EXACT TOKEN; it is NOT the "
                   + "[ai-collective-telemetry] line and nothing in that line is changed by "
                   + "this file. INSTRUMENT ONLY - no bound, no clamp, no gain moved. "
                   + "⚠ WHAT TO READ FIRST at the deepest event: (1) `num2PreClamp` - if it "
                   + "is >= 1.0 the AI is ALREADY commanding full collective and the altitude "
                   + "channel is NOT the lever; (2) `droopTerm` - if that is what drags "
                   + "num2PreClamp below 0 then the rotor-droop relay is the mechanism, "
                   + "not the command; (3) `rollSat` - a saturated roll command during the "
                   + "departure means AUTHORITY, not tuning, and no gain change helps. "
                   + "⚠ `iMaxAbs` is the live private `i` of the roll PID read by reflection "
                   + "and MUST stay 0.000000: `Autopilot.cs:91` passes `iThreshold` as a "
                   + "literal 0f and `PID.cs:92` then assigns `i = 0f` on EVERY tick, so the "
                   + "hover controller is P-D only on all three axes - ENGINE-WIDE, in the "
                   + "base Autopilot class, for every helicopter the game ships. ZERO LINES "
                   + "with AI Goshawks airborne means the instrument did not run, not that "
                   + "nothing happened.";
#else
            // *** RELEASE: both the periodic SampleCore() line below and
            // FeedRollEvent()'s [roll-event] line are compiled OUT - measured
            // at ~2.3 KB/line x 720 lines/hour/AI Goshawk (~1.6 MB/hour) for
            // the periodic line ALONE, before any roll events. This is a
            // dev-only derivation instrument, not a release diagnostic
            // anyone downstream needs - AiCollective.Limit and
            // AiSpeedCap.Apply (the actual clamp/cap/droop-floor) are a
            // DIFFERENT file each and are completely unaffected.
            return LogTag + " and [roll-event] are DISABLED in this RELEASE build - "
                   + "compiled out. The bounds this instrument watched "
                   + "(AiCollective.Limit, AiSpeedCap's speed cap/droop floor) are in "
                   + "different files and are unaffected.";
#endif
        }

        /// <summary>
        /// *** ONE LINE PER COMPLETED ROLL EVENT. ***
        ///
        /// This is the whole requirement of the pass: **"how often" and "how
        /// hard" become first-class measurements**, which the `PEAK` block
        /// structurally could not deliver. That block was a RUNNING MAXIMUM per
        /// aircraft re-emitted every interval; counting its distinct tuples as
        /// events produced a false "deterministic to one decimal" and an
        /// inflated "they all roll the same way". A completed event is
        /// reportable exactly once and is countable by definition - the same
        /// shape as `AiCollectiveRates.StepDownRun`, which already proved this
        /// project can bound a discrete event.
        ///
        /// ⚠ THE EVENT BOUNDARY IS THE ENGINE'S OWN CLAMP, NOT A TYPED
        /// THRESHOLD. An event is a maximal run of frames on which the roll
        /// PID's PRE-CLAMP output has magnitude >= 1, i.e. `Autopilot.cs:91`'s
        /// `Mathf.Clamp(..., -1f, 1f)` is binding. Zero free parameters, and it
        /// is exactly the quantity this fix identified: while it is saturated no gain
        /// change can do anything.
        ///
        /// ⚠⚠ PER-AIRCRAFT, keyed on the autopilot instance. The emit used
        /// STATIC `_lastEmit` and `DeepestVs` across ~NINE airframes (68,527
        /// samples / 156.8 s = 437 Hz against a 50 Hz step), which is why two
        /// rows 3.3 s apart both read vsAchieved ~ -60.6 m/s at radarAlt 4.8 m
        /// and 40.5 m - one airframe cannot do that and two obviously can.
        ///
        /// ⚠⚠⚠ WHAT THE EVENT LINE DELIBERATELY DOES **NOT** CLAIM. It records
        /// `sawDroop` per event so the correlation question is answered by the
        /// instrument instead of by eye, and on the owner's log the answer
        /// was **no correlation at all**: the entire -117 deg/s burst carried
        /// `droopTerm = 0.000`. If `rollEvents` with `sawDroop=1` stays at or
        /// near zero on the next sortie, **the droop bound is not what changed
        /// anything and the speed cap is**, and that must be reported that way.
        /// </summary>
        internal static void FeedRollEvent(string which, AutopilotHelo ap, Aircraft ac,
                                           AiSpeedCap.State st, bool droopActive,
                                           float droopEngine, float meanRpm,
                                           float nominalRpm, float overspeed,
                                           float refSpeed, float dt)
        {
            if (_broken || st == null || ac == null) return;
            try
            {
                var rb = ac.rb;
                if (rb == null) return;

                var localAv = rb.transform.InverseTransformDirection(rb.angularVelocity);
                float rollRateDps = localAv.z * Mathf.Rad2Deg;
                if (Mathf.Abs(rollRateDps) > Mathf.Abs(st.WorstRollRateDps))
                    st.WorstRollRateDps = rollRateDps;

                float errDeg = float.NaN, preClamp = float.NaN;
                var zPid = ResolveRollPid(ap);
                if (zPid != null)
                {
                    float pF = _fPFactor != null ? Convert.ToSingle(_fPFactor.GetValue(zPid)) : float.NaN;
                    float dF = _fDFactor != null ? Convert.ToSingle(_fDFactor.GetValue(zPid)) : float.NaN;
                    if (_fPidP != null) errDeg = Convert.ToSingle(_fPidP.GetValue(zPid));
                    if (!float.IsNaN(pF) && !float.IsNaN(dF) && !float.IsNaN(errDeg))
                        preClamp = errDeg * pF + localAv.z * dF;
                }
                // A frame we cannot decide saturation on must not OPEN or CLOSE
                // an event - it is a missing measurement, not a quiet one.
                if (float.IsNaN(preClamp)) return;
                float preAbs = Mathf.Abs(preClamp);
                bool saturated = preAbs >= 1f;

                // ---- pre-event ring: every frame, before the detector --
                if (st.Ring == null) st.Ring = AiRollRing.NewRing();
                float urgencyNow = AiSpeedCap.ReadTerrainUrgency(ap);
                var inputs = ac.GetInputs();
                AiRollRing.Push(st.Ring, new AiRollRing.Frame
                {
                    T = Time.timeSinceLevelLoad,
                    RollCmdPreClamp = preClamp,
                    RollRateDps = rollRateDps,
                    BankErrDeg = errDeg,
                    SpeedMs = ac.speed,
                    Vs = rb.velocity.y,
                    Collective = inputs != null ? inputs.throttle : float.NaN,
                    RotorRpm = meanRpm,
                    NominalRpm = nominalRpm,
                    RadarAlt = ac.radarAlt,
                    TerrainUrgency = float.IsNaN(urgencyNow) ? 0f : urgencyNow,
                    Overspeed = overspeed
                });
                // Freeze the window on the frame the event OPENS: the ordering
                // question is about what happened BEFORE, so a snapshot taken at
                // close would already be contaminated by the departure itself.
                bool wasOpen = st.Roll.Open;
                if (saturated && !wasOpen)
                    AiRollRing.ArmSnapshot(st.Ring, Time.timeSinceLevelLoad);

                AiSpeedCapRules.RollEvent done;
                bool closed = AiSpeedCapRules.StepRollEvent(
                    ref st.Roll, saturated, rollRateDps, errDeg, preAbs, preClamp,
                    ac.radarAlt, ac.speed, rb.velocity.y, droopActive, overspeed,
                    dt, out done);
                if (!closed) return;

                st.RollEvents++;
                AiSpeedCapRules.RollEventsClosed++;
                // *** RELEASE: everything from here to the [roll-event]
                // Log.LogInfo call below is compiled OUT. The two counters
                // just above are NOT gated - `AiSpeedCap.Report()` (a
                // separate, low-volume, release-visible end-of-sortie line)
                // reads `RollEventsClosed` and must keep counting correctly
                // in Release. Only this file's own high-volume per-event
                // diagnostic line is removed.
#if !GOSHAWK_TELEMETRY
                return;
#else
                if (GoshawkPlugin.Log == null) return;

                var ld = AiCollectiveLoadout.Read(ac);
                float portR, stbdR; int stations;
                float rollInertia = StoreSecondMoment(ac, out portR, out stbdR, out stations);

                // ---- the pre-event window, and the ORDER it establishes
                bool departure = AiRollRing.IsDeparture(done.PeakErrDeg, done.PeakRateDps);
                string orderText = "n/a(window-not-armed)";
                string trendText = "n/a";
                if (st.Ring != null && st.Ring.SnapshotArmed && st.Ring.Snapshot != null)
                {
                    var win = st.Ring.Snapshot;
                    var th = AiRollRing.DefaultThresholds();
                    // *** DECOUPLED FROM THE BOUND. this fix set this to
                    // `refSpeed`, which made `FIRST=speed` tautological with
                    // `overCap` and blinded the channel below the very number
                    // the derivation had to replace. It is now the ENGINE's own
                    // helicopter speed constant (AutopilotHelo.cs:84), which is
                    // independent of our cap and is corroborated to 1.1 % by the
                    // measured minimum antecedent inversion-entry speed of
                    // 80.9 m/s. The uncensored entry speed is reported separately
                    // and unconditionally, so nothing depends on this threshold
                    // any more.
                    th.SpeedMs = AiSpeedCapRules.EngineHeloSpeedThresholdMs;
                    var onsets = AiRollRing.Order(win, st.Ring.SnapshotAtT, th);

                    // earliest FIRED onset, and whether anything ties with it
                    int first = -1;
                    for (int i = 0; i < onsets.Length; i++)
                        if (onsets[i].Fired && (first < 0 || onsets[i].LeadSec > onsets[first].LeadSec))
                            first = i;

                    var sb = new StringBuilder();
                    sb.Append("windowSec=").Append(
                        (win.Length > 0 ? st.Ring.SnapshotAtT - win[0].T : 0f).ToString("0.00"))
                      .Append(" frames=").Append(win.Length);
                    for (int i = 0; i < onsets.Length; i++)
                    {
                        sb.Append(' ').Append(onsets[i].Channel).Append('=');
                        if (!onsets[i].Fired) sb.Append("never");
                        else sb.Append("lead").Append(onsets[i].LeadSec.ToString("0.00"))
                               .Append("s@").Append(onsets[i].Value.ToString("0.0"));
                    }
                    if (first < 0) sb.Append(" FIRST=none-fired");
                    else
                    {
                        sb.Append(" FIRST=").Append(onsets[first].Channel);
                        for (int i = 0; i < onsets.Length; i++)
                            if (i != first && AiRollRing.Simultaneous(onsets[first], onsets[i]))
                                sb.Append("+").Append(onsets[i].Channel);
                        sb.Append(" (a '+' means WITHIN 0.04 s - two channels tied inside "
                                  + "this instrument's resolution and the order between them "
                                  + "is NOT a measurement)");
                    }
                    orderText = sb.ToString();

                    // the ANTECEDENT state, unconditional and uncensored.
                    // `maxSpeed` below is sampled DURING the event and is a
                    // consequence of it; this is the only speed sample that
                    // precedes the departure, and it is the one the reference is
                    // derived from.
                    float entrySpd, entryVs, entryAlt, winPeakSpd;
                    AiRollRing.EntryState(win, out entrySpd, out entryVs,
                                          out entryAlt, out winPeakSpd);
                    sb.Length = 0;
                    sb.Append(" | ENTRY entrySpeed=").Append(entrySpd.ToString("0.0"))
                      .Append("m/s (").Append((entrySpd * AiSpeedCapRules.KnotsPerMs).ToString("0"))
                      .Append("kt) entryVs=").Append(entryVs.ToString("0.0"))
                      .Append(" entryRadarAlt=").Append(entryAlt.ToString("0.0"))
                      .Append("m windowPeakSpeed=").Append(winPeakSpd.ToString("0.0"))
                      .Append("m/s");
                    for (int i = 0; i < onsets.Length; i++)
                        if (AiRollRing.LeadCensored(onsets[i], win.Length > 0
                                ? st.Ring.SnapshotAtT - win[0].T : 0f))
                            sb.Append(" CENSORED(").Append(onsets[i].Channel)
                              .Append(")=lead is a LOWER BOUND, not a measurement");
                    orderText += sb.ToString();

                    float meanBefore, slope; int nBefore;
                    float untilT = (first >= 0) ? onsets[first].T : st.Ring.SnapshotAtT;
                    AiRollRing.CommandTrend(win, untilT, out meanBefore, out nBefore, out slope);
                    trendText = "preRampMeanCmd=" + meanBefore.ToString("0.0000")
                              + " n=" + nBefore
                              + " cmdSlope=" + slope.ToString("0.000") + "/s";
                }
                AiRollRing.ClearSnapshot(st.Ring);

                GoshawkPlugin.Log.LogInfo(
                    RollEventTag + " ac=" + st.Tag
                    + " via=" + which
                    + " t=" + Time.timeSinceLevelLoad.ToString("0.0")
                    + " n=" + st.RollEvents            // per-aircraft LIFETIME count
                    + " DEPARTURE=" + (departure ? "yes" : "no")
                    + " | HOW HARD peakRollRate=" + done.PeakRateDps.ToString("0.0") + "deg/s"
                    + " sign=" + AiRollRing.RollSignLabel(done.PeakRateDps)
                    + " peakBankErr=" + done.PeakErrDeg.ToString("0.0") + "deg"
                    + " peakRollCmdPreClamp=" + done.PeakCommandSigned.ToString("0.000")
                    + " | SAME-FRAME atPeakRate cmd=" + done.AtPeakRateCommand.ToString("0.000")
                    + " bankErr=" + done.AtPeakRateErrDeg.ToString("0.0") + "deg"
                    + " spd=" + done.AtPeakRateSpeedMs.ToString("0.0")
                    + " vs=" + done.AtPeakRateVs.ToString("0.0")
                    + " OPPOSED=" + (done.OpposedAtPeakRate ? "yes" : "no")
                    + " atPeakCmd rate=" + done.AtPeakCommandRateDps.ToString("0.0") + "deg/s"
                    + " SATURATED=true"                // true by construction
                    + " seconds=" + done.Seconds.ToString("0.000")
                    + " | ORDER " + orderText
                    + " | TREND " + trendText
                    + " | WHERE minRadarAlt=" + done.MinRadarAlt.ToString("0.0") + "m"
                    + " maxSpeed=" + done.MaxSpeedMs.ToString("0.0") + "m/s"
                    + " (" + (done.MaxSpeedMs * AiSpeedCapRules.KnotsPerMs).ToString("0") + "kt)"
                    + " ownDepth(minVs)=" + done.MinVs.ToString("0.00") + "m/s"
                    + " (" + (done.MinVs * 196.85f).ToString("0") + "fpm)"
                    + " | CAUSE peakOverspeed=" + done.PeakOverspeed.ToString("0.000")
                    + " refSpeed=" + refSpeed.ToString("0.0") + "m/s"
                    + " overCap=" + (done.MaxSpeedMs > refSpeed ? "YES" : "no")
                    + " sawDroop=" + (done.SawDroop ? "1" : "0")
                    + " | LIFETIME events=" + st.RollEvents
                    + " frames=" + st.Frames
                    + " speedCapFrames=" + st.SpeedCapFrames
                    + " droopFloorFrames=" + st.DroopFloorFrames
                    + " worstRollRate=" + st.WorstRollRateDps.ToString("0.0") + "deg/s"
                    + " aircraftTracked=" + AiSpeedCap.Tracked
                    + " | LOADOUT totalStoreKg=" + ld.TotalStoreKg.ToString("0.0")
                    + " rollInertiaKgM2=" + rollInertia.ToString("0.00")
                    + " loadedStations=" + stations
                    + " loadedHardpointsNote=HARDPOINTS_NOT_SETS"
                    // ---- WHAT IS ON THE RAILS ----------------------
                    // Owner: "add the new telemetry as well so we can track
                    // who has what". Same LOADOUT block, same traversal that
                    // produced totalStoreKg -- not a second record that can
                    // disagree with the first.
                    + ld.MountsBlock()
                    + " " + ld
                    + "  (⚠⚠ THE INERTIA DISCRIMINATOR CANNOT RUN AND THIS IS NOT "
                    + "'INCONCLUSIVE'. The test-sortie flew ONE loadout for its entire "
                    + "duration: totalStoreKg was 254.0 on all 692 lines and "
                    + "rollInertiaKgM2 spanned 535.43..536.19 - a 0.14% spread that is "
                    + "hardpoint transform jitter, not a loadout difference. A correlation "
                    + "needs TWO loadouts. The owner's 'more weight on the pylons seems to "
                    + "help' is UNTESTED, not unsupported, and it stays untested until he "
                    + "flies mixed loads in one sortie."
                    + " ⚠⚠ AND THE 254.0 FIGURE ABOVE WAS ALSO PARTLY A BUG - "
                    + "`totalStoreKg` omitted centreline mass entirely, so any aircraft "
                    + "with a chin turret or a centreline pod under-reported by the whole "
                    + "mount. Fixed; `mounts=` now names every station's store so "
                    + "gun-armed and missile-armed can be compared AT MATCHED MASS)");
#endif
            }
            catch (Exception e)
            {
                _broken = true;
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(
                        RollEventTag + " the roll-event detector threw and has LATCHED OFF: "
                        + e);
            }
        }

        /// <summary>
        /// Called from the postfix of either attack path. Reads only; never
        /// throws; latches itself OFF on the first exception, because an
        /// instrument that can take the aircraft down is worse than no
        /// instrument.
        /// </summary>
        internal static void Sample(string which, AutopilotHelo ap, Aircraft ac,
                                    float altitudeHold, Vector3 aimDelta, bool aimValid)
        {
            if (_broken || ap == null || ac == null) return;
            try { SampleCore(which, ap, ac, altitudeHold, aimDelta, aimValid); }
            catch (Exception e)
            {
                _broken = true;
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(
                        LogTag + " the instrument threw and has LATCHED OFF for the rest of "
                        + "this session. NOTHING ELSE IS AFFECTED - this file writes to no "
                        + "engine state at all: " + e);
            }
        }

        private static void SampleCore(string which, AutopilotHelo ap, Aircraft ac,
                                       float altitudeHold, Vector3 aimDelta, bool aimValid)
        {
            var rb = ac.rb;
            if (rb == null) return;
            // ⚠ per-aircraft state. A null here means the tracking cap is
            // full, and the correct response is to measure NOTHING for this
            // airframe rather than to attribute its frames to a shared counter.
            var st = AiSpeedCap.For(ap);
            if (st == null) return;
            float now = Time.timeSinceLevelLoad;
            Samples++;

            if (!_bannerDone && GoshawkPlugin.Log != null)
            { _bannerDone = true; GoshawkPlugin.Log.LogInfo(Banner()); }

            // ---------------------------------------------------- the descent
            float vs = rb.velocity.y;              // ACHIEVED vertical speed
            float radarAlt = ac.radarAlt;
            float speed = ac.speed;

            // COMMANDED vertical speed, from the aim geometry, exactly as
            // `AutopilotHelo.cs:54` builds it: the velocity that would close on
            // the aim point at the current speed.
            float cmdVs = float.NaN, vectorY = float.NaN, depressionDeg = float.NaN,
                  slant = float.NaN;
            if (aimValid)
            {
                slant = aimDelta.magnitude;
                var n = aimDelta.normalized;
                cmdVs = n.y * speed;
                vectorY = cmdVs - vs;              // = vector.y at AutopilotHelo.cs:56
                depressionDeg = -Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) * Mathf.Rad2Deg;
            }

            // The altitude channel, term by term.
            float valueRaw = Mathf.Clamp(radarAlt - altitudeHold, AltClampLo, AltClampHi);
            float valueCorr = aimValid ? valueRaw - vectorY : valueRaw;
            float altGain = valueCorr < 0f ? AltGainClimb : AltGainDescend;
            float altTerm = -valueCorr * altGain;
            float vertTerm = -vs * VertDampGain;
            float num2Base = 0.4f + altTerm + vertTerm;

            // The two rotor terms, read off the same shafts the autopilot reads.
            // ⚠⚠ the droop term is now PER-PATH and PER-GATE, through
            // `AiSpeedCap.EngineDroopTerm`. See `DroopGainRetracted` above - the
            // old unconditional 1.5 coefficient is why the published -44.849
            // cannot be believed.
            float droopTerm = 0f, vrsTerm = 0f, meanRpm = float.NaN, nominalRpm = float.NaN;
            var shafts = FRotorShafts != null ? FRotorShafts.GetValue(ap) as RotorShaft[] : null;
            if (shafts != null && shafts.Length > 0)
            {
                float sumRpm = 0f, sumVrs = 0f; int n = 0;
                for (int i = 0; i < shafts.Length; i++)
                {
                    if (shafts[i] == null) continue;
                    sumRpm += shafts[i].GetRPM();
                    sumVrs += shafts[i].GetVRSFactor();
                    n++;
                }
                if (n > 0)
                {
                    meanRpm = sumRpm / n;
                    nominalRpm = FNominalRpm != null
                        ? Convert.ToSingle(FNominalRpm.GetValue(ap)) : float.NaN;
                    droopTerm = AiSpeedCap.EngineDroopTerm(which, meanRpm, nominalRpm,
                                                           radarAlt);
                    vrsTerm = (sumVrs / n) * VrsGain;
                }
            }
            // ⚠ the term that was MISSING ALTOGETHER, and it is the
            // biggest one in the real AutoAim expression (AutopilotHelo.cs:184).
            float urgency = AiSpeedCap.ReadTerrainUrgency(ap);
            float urgencyTerm = float.IsNaN(urgency) ? 0f : 0.5f * urgency;
            float num2Pre = num2Base + droopTerm + vrsTerm + urgencyTerm;
            float num2Post = Mathf.Clamp01(num2Pre);

            if (num2Pre >= 1f) ThrottleSatHighFrames++;
            if (num2Pre <= 0f) ThrottleSatLowFrames++;
            // ⚠ The droop relay, defined as a CONSEQUENCE and not as "droop
            // existed": the term has to be large enough that it alone is what
            // takes an otherwise-commanding num2 to zero. Counting any negative
            // droop term would count ordinary rotor sag.
            if (droopTerm < 0f && num2Base + vrsTerm > 0f && num2Pre <= 0f) DroopRelayFrames++;

            // -------------------------------------------------------- the roll
            float rollCmd = float.NaN, rollErrDeg = float.NaN, rollRateDps = float.NaN,
                  pGainOut = float.NaN, dGainOut = float.NaN, iLive = float.NaN;
            float pF = float.NaN, iF = float.NaN, dF = float.NaN;
            bool rollSat = false;

            var ci = AiCollective.InScopeInputs(ap);
            if (ci != null) rollCmd = ci.roll;

            var localAv = rb.transform.InverseTransformDirection(rb.angularVelocity);
            rollRateDps = localAv.z * Mathf.Rad2Deg;

            var zPid = ResolveRollPid(ap);
            if (zPid != null)
            {
                if (_fPFactor != null) pF = Convert.ToSingle(_fPFactor.GetValue(zPid));
                if (_fIFactor != null) iF = Convert.ToSingle(_fIFactor.GetValue(zPid));
                if (_fDFactor != null) dF = Convert.ToSingle(_fDFactor.GetValue(zPid));
                if (_fPidP != null) rollErrDeg = Convert.ToSingle(_fPidP.GetValue(zPid));
                if (_fPidI != null)
                {
                    iLive = Convert.ToSingle(_fPidI.GetValue(zPid));
                    IntegratorReadable = true;
                    float a = Mathf.Abs(iLive);
                    if (a > IntegratorMaxAbs) IntegratorMaxAbs = a;
                }
                if (!float.IsNaN(pF)) pGainOut = rollErrDeg * pF;
                if (!float.IsNaN(dF)) dGainOut = localAv.z * dF;
            }
            // SATURATED means the PID's own output hit the ±1 clamp inside
            // `ApplyInputs`, which is decidable from the terms rather than from
            // the clamped result (a clamped result of exactly 1.0 is
            // indistinguishable from an unclamped 1.0).
            float rollPreClamp = (float.IsNaN(pGainOut) || float.IsNaN(dGainOut))
                                 ? float.NaN : pGainOut + dGainOut;
            if (!float.IsNaN(rollPreClamp))
            {
                if (Mathf.Abs(rollPreClamp) >= 1f) { rollSat = true; RollSaturatedFrames++; }
                else if (Mathf.Abs(rollPreClamp) >= 0.8f) RollNearSatFrames++;
            }

            // ----------------------------------------------------- the inertia
            var ld = AiCollectiveLoadout.Read(ac);
            float rollInertia = StoreSecondMoment(ac, out float portR, out float stbdR,
                                                  out int stations);

            // ⚠⚠⚠ *** THE EMIT CONDITION IS THE DEFECT THAT INVALIDATED
            // EVERY PUBLISHED PERCENTAGE, AND THIS IS THE FIX. ***
            //
            // It was `newDeepest || now - _lastEmit >= 5s` with `DeepestVs` and
            // `_lastEmit` both STATIC and shared across every airborne Goshawk.
            // **668 of the 692 emitted lines - 96.5 % - carried NEW DEEPEST
            // DESCENT**, so the published sample was ~96 % composed of the
            // sortie's deepest-descent frames. Against the in-code all-frame
            // counters on the same lines (`samples=68527`):
            //     num2PreClamp >= 1    published 90 %  ->  TRUE 25.9 %
            //     roll SATURATED       published 49 %  ->  TRUE  6.6 %
            //     droop relay          published 14    ->  TRUE   671 frames (1.0 %)
            //
            // ⇒ Two changes, and the first matters more than the second:
            //   ① THE DEEPEST-EVENT TRIGGER NO LONGER EMITS. The deepest LINE is
            //      still retained for the end-of-sortie report, so nothing is
            //      lost - but it no longer selects the sample, so the
            //      `[descent-roll]` rows become a fair time series and
            //      percentages computed over them mean what they say.
            //   ② THE INTERVAL IS PER AIRCRAFT. With ~nine airframes on one
            //      static `_lastEmit`, the "one line per aircraft every 5 s" the
            //      banner promised was one line per 5 s GLOBALLY.
            bool newDeepest = vs < st.DeepestVs;
            if (newDeepest) st.DeepestVs = vs;
            if (vs < DeepestVs) DeepestVs = vs;   // fleet worst, for the report only

            string line = LogTag + " via=" + which
                + " unit=" + (ac.definition != null ? ac.definition.jsonKey : "?")
                + " ac=" + st.Tag          // ⚠ WHICH airframe this row is
                + " t=" + now.ToString("0.0")
                // ---- the descent, commanded vs achieved
                + " | DESCENT vsAchieved=" + vs.ToString("0.00") + "m/s"
                + " (" + (vs * 196.85f).ToString("0") + "fpm)"
                + " vsCommanded=" + (aimValid ? cmdVs.ToString("0.00") : "n/a") + "m/s"
                + " shortfall(vector.y)=" + (aimValid ? vectorY.ToString("0.00") : "n/a")
                + " radarAlt=" + radarAlt.ToString("0.0")
                + " altitudeHold=" + altitudeHold.ToString("0.0")
                + " speed=" + speed.ToString("0.0")
                // ---- the aim geometry that drives it
                + " | AIM slant=" + (aimValid ? slant.ToString("0") : "n/a") + "m"
                + " depression=" + (aimValid ? depressionDeg.ToString("0.0") : "n/a") + "deg"
                // ---- the gain state, which is the brief's lead, corrected
                + " | ALTCH valueRaw=" + valueRaw.ToString("0.00")
                + " valueAfterAimCorrection=" + valueCorr.ToString("0.00")
                + " gain=" + altGain.ToString("0.000")
                + " (" + (valueCorr < 0f ? "CLIMB-ward 1.00" : "DESCEND-ward 0.02") + ")"
                + " altTerm=" + altTerm.ToString("0.000")
                + " vertDampTerm=" + vertTerm.ToString("0.000")
                // ---- the two rotor terms, separated so nobody has to infer
                + " | ROTOR meanRPM=" + (float.IsNaN(meanRpm) ? "n/a" : meanRpm.ToString("0"))
                + " nominalRPM=" + (float.IsNaN(nominalRpm) ? "n/a" : nominalRpm.ToString("0"))
                + " droopTerm=" + droopTerm.ToString("0.000")
                + " droopGainThisPath="
                + (which == "boresight"
                    ? AiSpeedCapRules.EngineDroopGainBoresight.ToString("0.0")
                    : AiSpeedCapRules.EngineDroopGainAutoAim.ToString("0.0"))
                + " droopGateApplies=" + (which == "boresight" ? "no"
                    : (radarAlt > AiSpeedCapRules.DroopGateRadarAltM ? "armed(>7m)" : "GATED-OFF(<=7m)"))
                + " derivedDroopTerm="
                + (float.IsNaN(nominalRpm) ? "n/a"
                   : (-AiSpeedCapRules.DroopAllowance(meanRpm, nominalRpm)).ToString("0.0000"))
                + " vrsTerm=" + vrsTerm.ToString("0.000")
                // ---- what the AI actually commanded
                + " | COLLECTIVE num2Base=" + num2Base.ToString("0.000")
                + " urgencyTerm=" + urgencyTerm.ToString("0.000")
                + " terrainUrgency=" + (float.IsNaN(urgency) ? "n/a" : urgency.ToString("0.00"))
                + " num2PreClamp=" + num2Pre.ToString("0.000")
                + " num2Applied=" + num2Post.ToString("0.000")
                + " satHigh=" + ThrottleSatHighFrames
                + " satLow=" + ThrottleSatLowFrames
                + " droopRelay=" + DroopRelayFrames
                + (which == "autoaim"
                    ? " (⚠ num2Base/altTerm/vertDampTerm/num2PreClamp are "
                      + "BoresightAim's EXPRESSION. On this path num8 = Lerp(a3, num7, "
                      + "num3*2) and num3*2 >= 1 above maxSpeed/2 = 39 m/s, so num8 == num7 "
                      + "EXACTLY and every altitude/vertical term LEAVES THE LOOP. Read "
                      + "urgencyTerm and droopTerm, which ARE on this path; treat num2* as "
                      + "indicative only)" : "")
                + (num2Pre >= 1f
                    ? " *** THE AI IS ALREADY COMMANDING FULL COLLECTIVE - the altitude "
                      + "channel is NOT the lever on this frame ***" : "")
                + (droopTerm < 0f && num2Pre <= 0f
                    ? " *** THE DROOP TERM ALONE TOOK THE COMMAND TO ZERO - this is the "
                      + "rotor-droop relay, not a command to descend ***" : "")
                // ---- the roll channel
                + " | ROLL cmdApplied=" + (float.IsNaN(rollCmd) ? "n/a" : rollCmd.ToString("0.000"))
                + " preClamp=" + (float.IsNaN(rollPreClamp) ? "n/a" : rollPreClamp.ToString("0.000"))
                + " SATURATED=" + rollSat
                + " satFrames=" + RollSaturatedFrames
                + " nearSatFrames=" + RollNearSatFrames
                + " errDeg=" + (float.IsNaN(rollErrDeg) ? "n/a" : rollErrDeg.ToString("0.00"))
                + " rollRate=" + rollRateDps.ToString("0.0") + "deg/s"
                + " pTerm=" + (float.IsNaN(pGainOut) ? "n/a" : pGainOut.ToString("0.000"))
                + " dTerm=" + (float.IsNaN(dGainOut) ? "n/a" : dGainOut.ToString("0.000"))
                + " PID=(" + (float.IsNaN(pF) ? "?" : pF.ToString("0.000"))
                + "," + (float.IsNaN(iF) ? "?" : iF.ToString("0.0000"))
                + "," + (float.IsNaN(dF) ? "?" : dF.ToString("0.000")) + ")"
                + " iLive=" + (float.IsNaN(iLive) ? "UNREADABLE" : iLive.ToString("0.000000"))
                + " iMaxAbs=" + IntegratorMaxAbs.ToString("0.000000")
                + (IntegratorReadable && IntegratorMaxAbs == 0f
                    ? " (DEAD, as predicted: Autopilot.cs:91 passes iThreshold=0f and "
                      + "PID.cs:92 then assigns i=0f every tick - ENGINE-WIDE, so this is a "
                      + "vanilla constraint and NOT something our aircraft does)"
                    : (IntegratorReadable
                        ? " *** THE INTEGRATOR IS NOT DEAD - the iThreshold reading is WRONG "
                          + "and the roll analysis must be redone ***" : ""))
                + (rollSat
                    ? " *** THE ROLL COMMAND IS SATURATED: this is AUTHORITY, not tuning, and "
                      + "no gain change helps while it stays here ***" : "")
                // ---- the inertia / mass correlation, for the owner's note
                + " | LOADOUT " + ld
                + " totalStoreKg=" + ld.TotalStoreKg.ToString("0.0")
                + " rollInertiaKgM2=" + rollInertia.ToString("0.00")
                + " portRadius=" + portR.ToString("0.000")
                + " stbdRadius=" + stbdR.ToString("0.000")
                + " loadedStations=" + stations
                + " loadedHardpointsNote=HARDPOINTS_NOT_SETS"
                + ld.MountsBlock()
                + " (⚠ ROLL INERTIA tracks sum(m*r^2); the thrust-deficit story tracks TOTAL "
                + "MASS alone. Both predict 'heavier is better', so only the RADIUS term "
                + "separates them - correlate severity against rollInertiaKgM2 AND against "
                + "totalStoreKg and say which one it follows."
                + " ⚠⚠ THE 'no centreline station exists on this aircraft' CLAUSE THAT "
                + "USED TO BE HERE WAS STALE FROM THE MOMENT THIS FIX SHIPPED, and the stale "
                + "comment sat directly above a `totalStoreKg` that silently OMITTED "
                + "centreline mass. Both are fixed: two centreline stations exist, "
                + "`totalStoreKg` now includes them, and `mounts=` names them. "
                + "⚠ `loadedStations` counts HARDPOINTS, not hardpoint SETS - see "
                + "StoreSecondMoment, where `stations++` is inside the per-hardpoint "
                + "loop. On this aircraft the two happen to be equal (4 sets x 1 "
                + "hardpoint), so loadedStations=4 means ALL FOUR SETS ARE LOADED, which "
                + "the turret-XOR-pod exclusion is supposed to forbid)"
                + " | mass=" + rb.mass.ToString("0")
                + " samples=" + Samples;

            if (newDeepest) DeepestLine = line;

            // *** RELEASE: the periodic [descent-roll] Log.LogInfo call
            // below is compiled OUT - this was a previously-flagged
            // UNCONDITIONAL logger. Measured at ~2.3 KB/line x up to 720
            // lines/hour/AI Goshawk if armed = ~1.6 MB/hour/aircraft from
            // this line alone. Every read above (droop/vrs/roll-PID terms,
            // the per-frame counters) still runs in BOTH configs; this is a
            // dev-only derivation instrument, not a release diagnostic, and
            // nothing it computes feeds back into AiSpeedCap's actual speed
            // cap/droop floor (a different file) or AiCollective's clamp.
#if !GOSHAWK_TELEMETRY
            return;
#else
            if (GoshawkPlugin.Log == null) return;
            // ⚠ the interval alone, PER AIRCRAFT. `newDeepest` is NOT in
            // this condition any more - see the block above; it is what made the
            // sample 96.5 % deepest-descent frames.
            if (now - st.LastEmit < EmitIntervalSec) return;
            st.LastEmit = now;
            _lastEmit = now;
            EmittedLines++;
            GoshawkPlugin.Log.LogInfo(line
                + (newDeepest ? "  (this is also a new deepest descent FOR THIS AIRCRAFT - "
                                + "noted, NOT the reason this line was emitted)" : "")
                // ⚠ the OBSERVED engagement of both bounds rides on the
                // interval line, not only on the event line, so a sortie with
                // ZERO roll events still reports whether the speed cap engaged.
                // A bound whose engagement is only visible when the defect it
                // bounds occurs cannot be distinguished from a bound that was
                // never registered.
                + "  || " + AiSpeedCap.Report());
#endif
        }

        /// <summary>
        /// `sum(m * r^2)` over loaded hardpoints about the roll axis, where `r`
        /// is the lateral distance from the aircraft centreline. ⚠ THIS IS THE
        /// TERM THAT SEPARATES THE TWO "HEAVIER IS BETTER" MECHANISMS, and it is
        /// computed from the SAME hardpoint walk `AiCollectiveLoadout` uses so
        /// the two cannot disagree about which stations are loaded.
        /// ⚠ HONEST LIMIT: this is the STORES' contribution only. It is not the
        /// airframe's roll inertia and must never be quoted as one - it is the
        /// quantity that CHANGES with loadout, which is the only part the
        /// owner's observation can be about.
        /// </summary>
        private static float StoreSecondMoment(Aircraft ac, out float portR,
                                               out float stbdR, out int stations)
        {
            portR = 0f; stbdR = 0f; stations = 0;
            float sum = 0f, portW = 0f, stbdW = 0f, portM = 0f, stbdM = 0f;
            try
            {
                var wm = ac.weaponManager;
                var acT = ac.transform;
                if (wm == null || wm.hardpointSets == null || acT == null) return 0f;
                for (int s = 0; s < wm.hardpointSets.Length; s++)
                {
                    var set = wm.hardpointSets[s];
                    if (set == null) continue;
                    var mount = set.weaponMount;
                    if (mount == null) continue;
                    var hps = set.hardpoints;
                    if (hps == null) continue;
                    float perHp = mount.mass;
                    for (int h = 0; h < hps.Count; h++)
                    {
                        var hp = hps[h];
                        if (hp == null || hp.transform == null) continue;
                        float x = acT.InverseTransformPoint(hp.transform.position).x;
                        sum += perHp * x * x;
                        stations++;
                        if (x >= 0f) { stbdW += perHp * x; stbdM += perHp; }
                        else { portW += perHp * (-x); portM += perHp; }
                    }
                }
                // Mass-weighted mean radius per side, so "same mass, different
                // radius" is readable off the line directly.
                portR = portM > 0f ? portW / portM : 0f;
                stbdR = stbdM > 0f ? stbdW / stbdM : 0f;
                return sum;
            }
            catch { return sum; }
        }

        /// <summary>
        /// The roll PID instance, reached through the private
        /// `Autopilot.hoverController`. Resolved once and cached.
        /// ⚠ READ-ONLY. Nothing is assigned - the owner closed "control gains",
        /// and the AI's `rollHoverPID` is not moved on anybody's authority here.
        /// </summary>
        private static object ResolveRollPid(Autopilot ap)
        {
            if (FHoverController == null) return null;
            var hc = FHoverController.GetValue(ap);
            if (hc == null) return null;
            if (_fZPid == null)
            {
                _fZPid = AccessTools.Field(hc.GetType(), "zPID");
                if (_fZPid == null) return null;
            }
            var pid = _fZPid.GetValue(hc);
            if (pid == null) return null;
            if (_fPidI == null)
            {
                var t = pid.GetType();
                _fPidI = AccessTools.Field(t, "i");
                _fPidP = AccessTools.Field(t, "p");
                _fPFactor = AccessTools.Field(t, "pFactor");
                _fIFactor = AccessTools.Field(t, "iFactor");
                _fDFactor = AccessTools.Field(t, "dFactor");
            }
            return pid;
        }
    }

    /// <summary>
    /// POSTFIX on the boresight attack path. ⚠ POSTFIX, so every term is read
    /// AFTER the autopilot has written `controlInputs` - a prefix would read the
    /// previous frame's roll command and the previous frame's RPM, and the whole
    /// question is what the aircraft was commanded on THIS frame.
    /// ⚠ A SECOND PATCH ON A METHOD `AiCollectiveBoresightPatch` ALREADY
    /// PATCHES. Harmony composes them; this one is read-only, so order between
    /// the two cannot matter to the aircraft - but it DOES matter to the
    /// reading, and `AiCollective`'s postfix is what applies the clamp, so the
    /// `num2Applied` figure here may differ from `ci.throttle` by the clamp.
    /// That is why this file recomputes `num2` from the engine's own terms
    /// rather than reading the delivered value and calling it the command.
    /// </summary>
    [HarmonyPatch(typeof(AutopilotHelo), "BoresightAim",
                  new Type[] { typeof(GlobalPosition), typeof(float) })]
    internal static class DescentRollBoresightPatch
    {
        private static void Postfix(AutopilotHelo __instance, GlobalPosition aimPoint,
                                    float altitudeHold)
        {
            try
            {
                var ac = __instance != null ? __instance.aircraft : null;
                if (ac == null || ac.definition == null) return;
                if (!DescentRollInstrument.ShouldApply(ac.definition.jsonKey)) return;
                // `self` at AutopilotHelo.cs:52, rebuilt the same way.
                Vector3 delta = aimPoint - ac.GlobalPosition();
                DescentRollInstrument.Sample("boresight", __instance, ac,
                                             altitudeHold, delta, true);
            }
            catch { /* an instrument must never break the autopilot */ }
        }
    }

    /// <summary>
    /// POSTFIX on the AutoAim attack path. ⚠ The aim geometry on this path is
    /// NOT the same quantity: `AutoAim` flies to a TerrainWaypoint and its
    /// altitude term is `followTerrain ? radarAlt - altitudeHold : -vector.y -
    /// altitudeHold` (`AutopilotHelo.cs:160`), with a different descend-ward
    /// gain (0.05, not 0.02, `:182`). The aim-corrected `value` of the
    /// boresight path has no counterpart here, so this patch passes
    /// `aimValid: false` and the ALTCH block reports the RAW altitude error
    /// only. Printing the boresight arithmetic on this path would be inventing
    /// a number.
    /// </summary>
    [HarmonyPatch(typeof(AutopilotHelo), "AutoAim",
                  new Type[] { typeof(GlobalPosition), typeof(float), typeof(Vector3),
                               typeof(Vector3), typeof(bool) })]
    internal static class DescentRollAutoAimPatch
    {
        private static void Postfix(AutopilotHelo __instance, float altitudeHold)
        {
            try
            {
                var ac = __instance != null ? __instance.aircraft : null;
                if (ac == null || ac.definition == null) return;
                if (!DescentRollInstrument.ShouldApply(ac.definition.jsonKey)) return;
                DescentRollInstrument.Sample("autoaim", __instance, ac,
                                             altitudeHold, Vector3.zero, false);
            }
            catch { /* an instrument must never break the autopilot */ }
        }
    }
}
