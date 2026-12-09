using System;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE AI'S COLLECTIVE CEILING, AND IT IS A SHIM FOR AN ENGINE
    /// ASSUMPTION - SAID PLAINLY, THE SAME WAY THIS FIX'S WAS. ***
    ///
    /// THE REPORT, as the owner flew and filmed it 2026-11-28:
    ///     "they do do an occasional barrel roll, they save it usually and
    ///      keep going tho"
    ///     "yeah they are very flippy"
    ///     "thye fly flat as they are going in to land which makes me think
    ///      maybe they are just flying at 100 percent collective most of the
    ///      time until they have to save it"
    ///
    /// ⚠⚠ HE DIAGNOSED IT HIMSELF AND HE IS RIGHT. The brief that commissioned
    /// this work prescribed a SLEW LIMIT - "the AI just moves the lever faster
    /// than a human" - and that prescription is WRONG, proved from the engine's
    /// own arithmetic rather than argued:
    ///
    ///   1. `AutopilotHelo.AutoAim` ALREADY HAS A SLEW LIMIT. Its last
    ///      collective statement is
    ///          throttle += Clamp(Clamp01(num8) - throttle, -1*dt, +1*dt)
    ///      i.e. +/-1.0 per second. The brief asked whether one existed; it
    ///      does, and it is the path the AI spends the whole sortie on.
    ///
    ///   2. THE COMMAND IS SATURATED, SO THERE IS NO RATE TO LIMIT. In that
    ///      same method
    ///          num7 = Clamp01(0.5 + distance*0.001 - speed*0.02)
    ///          num3 = SmoothStep(0, 1, speed / maxSpeed)
    ///          num8 = Lerp(altitudeTerm, num7, num3 * 2)
    ///      `Mathf.Lerp` clamps t, so `num3*2 >= 1` makes `num8 == num7`
    ///      EXACTLY and the altitude term drops out of the loop entirely. With
    ///      our `aircraftInfo.maxSpeed` of 280 km/h that happens at 38.9 m/s
    ///      (140 km/h). And `num7` hits its own clamp at
    ///      `distance >= 500 + 20*speed` metres - 1,278 m at 38.9 m/s, 2,056 m
    ///      at full speed.
    ///      ⇒ **ABOVE 140 km/h AND MORE THAN ~2 km FROM THE DESTINATION THE
    ///      COMMANDED COLLECTIVE IS EXACTLY 1.0, CONTINUOUSLY.** Mission legs
    ///      are tens of kilometres. A rate limiter on a lever that is pinned at
    ///      maximum and staying there does nothing, which is why this file
    ///      clamps the LEVEL and not the rate. The owner called this before we
    ///      measured it: "the plane pilot would do on flight to objective is
    ///      full throttle, which would be 100% collective in the helo, which
    ///      causes nose up and a barrel roll".
    ///      It also explains the detail that made him right - "they fly flat as
    ///      they are going in to land" - because the approach leg is long
    ///      enough to keep `num7` clamped while `num3` is still above 0.5.
    ///
    /// ⚠ WHY THIS IS AN ENGINE ASSUMPTION AND NOT A DEFECT WE INTRODUCED.
    /// THREE-WAY COMPARATOR DIFF on `AutopilotHelo`, run first as the standing
    /// lesson requires, with the prefab-to-aircraft mapping verified from
    /// `unitName:` and not from the basename:
    ///
    ///              maxTilt compoundHelo hoverThrottle
    ///   ours          0.5       false          0.30
    ///   AttackHelo1   0.5       false          0.35   (= SAH-46 Chicane)
    ///   UtilityHelo1 0.2       true           0.50   (= UH-90 Ibis)
    ///
    /// Our topology matches the Chicane's, and the Chicane gets the SAME
    /// unclamped `num7` we do - so the engine commands full collective for it
    /// too. (The Ibis escapes it: `compoundHelo` true takes the
    /// `if (speed > 80f) throttle = Min(throttle, 0.5f)` branch.) The engine is
    /// assuming full lever is a safe cruise command, which is true at the
    /// comparator's power-to-weight and false at ours. Nothing about our
    /// authoring is out of family; the aircraft is simply stronger than the
    /// expression was written for. **This compensates for that assumption. It
    /// is not a fix to the aircraft, and the flight model, the rotor power and
    /// the control gains are all closed by owner ruling and untouched.**
    ///
    /// ⚠⚠ WHERE THE CEILING COMES FROM - DERIVED, THEN CROSS-CHECKED AGAINST
    /// THE OWNER'S OWN MEASUREMENT, AND THE TWO AGREE TO 0.007.
    ///
    /// `hoverThrottle` is the collective fraction that actually holds a hover,
    /// so `1.0 / hoverThrottle` is the thrust-to-hover ratio the engine's AI
    /// expression buys itself at full lever:
    ///     Chicane   1.0 / 0.35 = 2.857x hover thrust
    ///     ours      1.0 / 0.30 = 3.333x hover thrust   (17% more authority
    ///                                                   than the expression
    ///                                                   has ever been tuned
    ///                                                   against)
    /// Restore the comparator's ratio and the ceiling falls out:
    ///     ceiling = hoverThrottle_ours / hoverThrottle_Chicane
    ///             = 0.30 / 0.35
    ///             = 0.857
    /// ⇒ **At the ceiling the AI still has 2.857x hover thrust - EXACTLY what
    /// the engine's own AI gets on the comparator helicopter at FULL lever.**
    /// That is the whole argument for why it cannot be sluggish: it is not a
    /// reduction below what the code was written for, it is a restoration of it.
    ///
    /// INDEPENDENT CROSS-CHECK, from the only person who has flown this
    /// airframe: "it also brough up the point of collective where i have nose
    /// authority to 85". He measured the authority ceiling at ~0.85 from his own
    /// stick, on a heavy loadout. The derivation lands on 0.857. Two
    /// independent methods, 0.7% apart. **The DERIVED value is the one used**,
    /// because it is re-derivable from two serialized fields if either moves,
    /// where his number would go stale silently.
    ///
    /// ⚠ WHY IT CANNOT BREAK THE LANDING, which currently works unaided and is
    /// the one thing a ceiling could plausibly wreck. Two reasons, both measured:
    ///   * `AIHeloLandingState:195` calls `AutoAim`, and in the TERMINAL phase
    ///     the command is nowhere near the ceiling - at 200 m out and 30 m/s,
    ///     `num7 = Clamp01(0.5 + 0.2 - 0.6) = 0.1`, and `num3` has fallen below
    ///     0.5 so the altitude term is back in control. The clamp is INERT
    ///     exactly where the aircraft is close to the ground.
    ///   * Arresting a descent or going around needs MORE collective, and
    ///     2.857x hover thrust is more margin than either vanilla helicopter
    ///     has at full lever. There is no manoeuvre the AI could previously
    ///     complete that 0.857 of a 3.33x rotor cannot.
    ///   * `AIHeloTakeoffState` touches NEITHER patched method - it drives
    ///     `Autopilot.Hover` and its own `Mathf.Lerp` - so leaving the pad is
    ///     untouched by construction.
    ///
    /// ⚠ WHY THE PLAYER IS PROVABLY UNAFFECTED, and it is stronger than the
    /// usual jsonKey scope. `AutoAim` and `BoresightAim` are called from
    /// `AIHeloCombatState`, `AIHeloLandingState` and `AIHeloTransportState` and
    /// from NOWHERE ELSE in the assembly. A human pilot's collective enters
    /// through `ControlInputs` from the input system and never passes through
    /// either method, so his stick cannot reach this code. The jsonKey compare
    /// is still applied on top, so no other aircraft in the game is touched
    /// either.
    ///
    /// ⚠ THE SECOND, SMALLER HALF: `BoresightAim` HAS NO SLEW LIMIT AT ALL.
    /// Its collective statement is a bare `controlInputs.throttle =
    /// Mathf.Clamp01(num2)` - a single-frame step - while its sibling `AutoAim`
    /// rate-limits the same actuator to +/-1.0/s. That asymmetry is an engine
    /// inconsistency rather than a tuning choice, and `BoresightAim` is the
    /// method the AI uses while ENGAGING, which is where "very flippy" lives.
    /// So the engine's OWN rate is extended to its own sibling. No invented
    /// constant: `CollectiveRatePerSec` is `AutoAim`'s 1.0, and the owner has
    /// already flight-tested a collective moving at that rate for the whole of
    /// every transit and every landing he has watched succeed.
    ///
    /// ⚠ THE COST OF SHIPPING IT HERE, STATED, same as before: this lives in the
    /// PLUGIN DLL, not the `.nobp`. Anyone who installs only the aircraft
    /// package gets the unclamped behaviour. The deploy step already
    /// treats a missing plugin assembly as FATAL.
    /// </summary>
    internal static class AiCollective
    {
        /// <summary>
        /// Our `AutopilotHelo.hoverController.hoverThrottle`.
        /// ⚠ the VALUE now lives in `AiCollectiveRates`, which the fixture
        /// can compile. For six passes the 0.857 ceiling was the project's
        /// flagship "derived, not typed" number and **no executable had ever
        /// re-derived it**, because the two inputs lived in this file and this
        /// file imports UnityEngine.
        /// </summary>
        internal const float HoverThrottleOurs = AiCollectiveRates.HoverThrottleOurs;

        /// <summary>
        /// `AttackHelo1.prefab`'s serialized `hoverController.hoverThrottle`.
        /// ⚠ AttackHelo1 IS THE SAH-46 CHICANE - verified from `unitName:` in
        /// `MonoBehaviour/AttackHelo1.asset`, not from the basename, because
        /// this project has mislabelled the two comparator prefabs twice. It is
        /// the right comparator because its `compoundHelo` is FALSE like ours,
        /// so it takes the same unclamped branch of `AutoAim`; the Ibis does
        /// not and is therefore not comparable here.
        /// </summary>
        internal const float HoverThrottleChicane = AiCollectiveRates.HoverThrottleChicane;

        /// <summary>
        /// The ceiling on the AI's commanded collective = the fraction that
        /// leaves our AI the SAME thrust-to-hover ratio the engine's AI gets on
        /// the Chicane at full lever (2.857x). Derived, not typed: 0.30/0.35 =
        /// 0.857. The owner independently measured his own nose-authority
        /// ceiling at ~0.85.
        /// </summary>
        internal static float Ceiling => AiCollectiveRates.Ceiling;

        /// <summary>
        /// `AutopilotHelo.AutoAim`'s own collective slew limit, per second,
        /// read off the engine. Not a tuning parameter of ours. Retained as the
        /// REFERENCE rate the instrument's saturation detector compares
        /// against - it is no longer the rate we apply.
        /// </summary>
        internal const float CollectiveRatePerSec = AiCollectiveRates.EngineRatePerSec;

        /// <summary>
        /// *** THE RATE WE NOW APPLY, DOWNWARD ONLY. ***
        /// 0.30/0.35 = 0.857/s, derived in `AiCollectiveRates.DownRatePerSec`
        /// from the same two serialized fields and by the same thrust-linearity
        /// argument that produced the ceiling.
        /// </summary>
        internal static float DownRatePerSec => AiCollectiveRates.DownRatePerSec;

        /// <summary>How many times each arm has actually clamped something, so
        /// the log says it WORKED rather than leaving it to be inferred.
        /// ⚠ Inference is how this project told the owner a feature was live
        /// for six milestones.
        /// ⚠ `UpSteps` counts frames on which the limiter let the lever
        /// move UP by more than the old symmetric limiter would have allowed.
        /// It is the OBSERVED proof that the up-rate is unconstrained; "we
        /// removed a clamp" is not evidence that anything moved faster.</summary>
        internal static int CeilingHits, SlewHits, UpSteps;

        /// <summary>The largest single-frame UPWARD step the limiter has passed
        /// through, in collective units. Must exceed `DownRatePerSec * dt` at
        /// least once or the up path is not demonstrably free.</summary>
        internal static float LargestUpStep;

        private static bool _logged;

        private static readonly AccessTools.FieldRef<Autopilot, ControlInputs> InputsRef =
            AccessTools.FieldRefAccess<Autopilot, ControlInputs>("controlInputs");

        /// <summary>
        /// PURE, so it is testable with no Unity and no game running, and so
        /// the scoping decision is one function with one `return`.
        /// </summary>
        internal static bool ShouldApply(string aircraftJsonKey)
        {
            return string.Equals(aircraftJsonKey, SalvoOrder.GoshawkJsonKey,
                                 StringComparison.Ordinal);
        }

        /// <summary>
        /// PURE. The whole limiter: clamp to the ceiling, then (when a previous
        /// value is supplied) bound the DOWNWARD change inside the derived
        /// rate. Returns the collective the AI should actually get.
        ///
        /// ⚠⚠ THIS IS NO LONGER SYMMETRIC AND THE ASYMMETRY IS THE FIX.
        /// The arithmetic is in `AiCollectiveRates.LimitAsym`, which the
        /// fixture links and sweeps; the full derivation of both numbers and
        /// the argument for why removing the up-limit makes this net
        /// authority-POSITIVE are in that file's header.
        ///
        /// ⚠⚠ THE FLOOR PASSED HERE IS `AppliedFloor`, WHICH IS 0.000
        /// UNLESS `GOSHAWK_AI_COLLECTIVE_FLOOR` IS SET. The floor is
        /// REVERTED on the owner's report that the turn case regressed under
        /// it; this fix's ceiling, down-rate bound and up-rate deletion are
        /// UNCHANGED and are the confirmed-good part.
        /// </summary>
        internal static float Limit(float commanded, float? previous, float dt)
        {
            return AiCollectiveRates.LimitAsym(
                commanded,
                previous.HasValue ? previous.Value : float.NaN,
                dt, Ceiling, DownRatePerSec,
                AiCollectiveRates.AppliedFloor);
        }

        /// <summary>
        /// Resolve this autopilot's `ControlInputs` and its aircraft's jsonKey,
        /// or report that we must not touch it. Returns null when out of scope
        /// or unresolvable - a patch that cannot identify the aircraft must do
        /// NOTHING rather than guess.
        /// </summary>
        internal static ControlInputs InScopeInputs(Autopilot ap)
        {
            if (ap == null) return null;
            var ac = ap.aircraft;
            if (ac == null) return null;
            var def = ac.definition;
            if (def == null) return null;
            if (!ShouldApply(def.jsonKey)) return null;
            try { return InputsRef(ap); }
            catch { return null; }
        }

        /// <summary>
        /// Record that the limiter passed an UPWARD step through that the OLD
        /// symmetric limiter would have truncated.
        /// ⚠ This is the control for consequence gate ③: "the upward rate is
        /// demonstrably unconstrained" is only evidence if a step LARGER than
        /// the engine's 1.0/s - the value the old symmetric limiter capped at -
        /// was actually observed arriving in one frame. Counting every upward
        /// step would be green on the pre-fix code too, which is the assertion
        /// shape this project keeps shipping.
        /// </summary>
        internal static void ObserveUp(float delivered, float previous, float dt)
        {
            if (float.IsNaN(previous) || dt <= 0f) return;
            float step = delivered - previous;
            if (step <= CollectiveRatePerSec * dt + 1e-7f) return;
            UpSteps++;
            if (step > LargestUpStep) LargestUpStep = step;
        }

        internal static void Report(string which, float before, float after)
        {
            if (which == "ceiling") CeilingHits++; else SlewHits++;
            if (_logged || GoshawkPlugin.Log == null) return;
            _logged = true;
            GoshawkPlugin.Log.LogInfo(
                "[ai-collective] first clamp applied via " + which + ": the autopilot "
                + "commanded " + before.ToString("0.000") + " collective and got "
                + after.ToString("0.000") + ". Ceiling " + Ceiling.ToString("0.000")
                + " = hoverThrottle 0.30 / Chicane 0.35, which leaves the AI the same "
                + "2.857x thrust-to-hover the engine's own AI gets on the Chicane at FULL "
                + "lever. *** the DOWNWARD rate is now bounded at "
                + DownRatePerSec.ToString("0.000") + "/s on BOTH AI paths (same division, "
                + "same two fields - collective is linear in thrust so restoring the "
                + "comparator's level and its rate are the same arithmetic), and the UPWARD "
                + "rate is UNBOUNDED where the old symmetric limiter held it to "
                + CollectiveRatePerSec.ToString("0.0") + "/s on the attack path. *** "
                + "Reason: AutoAim's num7 clamps to 1.0 above 140 km/h beyond ~2 km "
                + "to run, so the AI flew pinned at 100% collective - the owner's own "
                + "diagnosis, and he measured his nose-authority ceiling at ~0.85.");
        }
    }

    /// <summary>
    /// ⚠⚠ THIS HALF NOW APPLIES THE DOWN-RATE TOO, AND THAT NEEDED A
    /// PREFIX THAT DID NOT EXIST.
    ///
    /// This fix reasoned that `AutoAim` already rate-limits itself, so a ceiling was
    /// enough here. The owner's sortie says otherwise and the engine source
    /// says why: `AutoAim`'s collective carries the same ROTOR-DROOP RELAY
    /// (`AutopilotHelo.cs:104,188` - `num8 += Min(meanOf(min(RPM - nominal,
    /// 0)), 0)`, gated off below 7 m radarAlt), so its own +/-1.0/s limiter is
    /// railed DOWNWARD on **up to 49.5 % of frames** - median 9.1 %, never zero
    /// on any of the 865 logged rows. A limiter that is railed half the time is
    /// not a limit on the demand, it is a ramp generator, and it is the path
    /// the owner says he departs on ("disengage-and-return"). The engine's rate
    /// is therefore the thing being tightened, not the thing being trusted.
    ///
    /// ⚠ AND THE PREFIX FIXES A MEASURED INSTRUMENT DEFECT AS A SIDE EFFECT.
    /// With `previous = null` the postfix clamped to the ceiling with no
    /// memory, so our write and `AutoAim`'s accumulator alternated every frame
    /// (ceiling -> +1.0*dt -> ceiling -> -1.0*dt.). That sawtooth is why
    /// **51 of the 128 distinct AutoAim peaks in the log read exactly 2.000/s**
    /// - twice a limit the engine cannot exceed. Our own clamp was half of its
    /// own measurement. Chaining from the pre-call value removes the second
    /// half of that sawtooth.
    /// </summary>
    [HarmonyPatch(typeof(AutopilotHelo), "AutoAim",
                  new[] { typeof(GlobalPosition), typeof(float), typeof(Vector3),
                          typeof(Vector3), typeof(bool) })]
    internal static class AiCollectiveAutoAimPatch
    {
        private static void Prefix(AutopilotHelo __instance, out float __state)
        {
            var ci = AiCollective.InScopeInputs(__instance);
            // NaN is the "no previous value, do not rate-limit" sentinel: a
            // real 0.0 would make the first tick clamp toward zero.
            __state = ci == null ? float.NaN : ci.throttle;
        }

        private static void Postfix(AutopilotHelo __instance, float __state)
        {
            var ci = AiCollective.InScopeInputs(__instance);
            if (ci == null) return;
            float before = ci.throttle;
            // *** SAMPLE THE RAW COMMAND BEFORE THE CLAMP TOUCHES IT. ***
            // `before` is what the ENGINE produced; sampling after the write
            // would measure our own limiter instead of the thing we are trying
            // to bound. Read-only - see AiCollectiveTelemetry's header.
            AiCollectiveTelemetry.Sample("autoaim", __instance, before);
            float after = AiCollective.Limit(before, float.IsNaN(__state) ? (float?)null : __state,
                                             Time.deltaTime);
            if (Mathf.Abs(after - before) > 1e-6f)
            {
                ci.throttle = after;
                AiCollective.Report(
                    after < AiCollective.Ceiling - 1e-6f ? "slew" : "ceiling", before, after);
            }
            AiCollective.ObserveUp(after, __state, Time.deltaTime);

            // *** THE SPEED CAP AND THE DROOP FLOOR. ***
            // Applied HERE, after the ceiling and down-rate, from inside the
            // patch that already owns this actuator - so no third postfix is
            // added to this method and `ExpectedPatchEntryCount` stays 14. The
            // speed cap writes `ci.pitch`; the droop floor can only RAISE the
            // collective, so it cannot interact with the ceiling or the
            // down-rate except by being bounded by the ceiling, which it is.
            var acAA = __instance != null ? __instance.aircraft : null;
            if (acAA != null)
                after = AiSpeedCap.Apply("autoaim", __instance, acAA, ci, after,
                                         Time.deltaTime);
            if (Mathf.Abs(after - ci.throttle) > 1e-6f) ci.throttle = after;

            // *** THE POST-CLAMP CHANNEL. ***
            // Requirement: the next log must show the DELIVERED rate under the
            // new bound while the RAW peak still records the engine's 60/s
            // demand. Two separate channels, so a regression in either is
            // visible; collapsing them to one number would hide the demand and
            // the instrument would stop being able to detect a regression.
            AiCollectiveTelemetry.SampleApplied("autoaim", __instance, after);
        }
    }

    /// <summary>
    /// `BoresightAim` writes the collective with a bare assignment and NO rate
    /// limit of any kind, unlike its sibling, so this half has always applied
    /// both arms. The prefix captures the pre-call value because the method
    /// overwrites rather than accumulates - there is nothing to read
    /// afterwards.
    ///
    /// ⚠⚠ WHAT THE ENGINE IS ACTUALLY DOING ON THIS PATH, read out of
    /// `AutopilotHelo.cs:48-92` and `AIHeloCombatState.cs:572`:
    ///     minimumRadarAlt = Max(minimumRadarAlt, radarAlt + 2)   <- every frame
    ///     value = Clamp(radarAlt - altitudeHold, -40, 20)       <- therefore <= -2
    ///     num2   = 0.4 - value * ((value &lt; 0) ? 1: 0.02) - vy * 0.2
    ///     num2 += Min((meanRPM - nominalRPM) * 1.5, 0)
    ///     throttle = Clamp01(num2)
    /// The altitude term is pinned at -2 by the engine's own `Max`, so the
    /// steady-state command is `Clamp01(2.4 -.)` = **1.000, continuously** -
    /// the Boresight twin of the `num7` saturation this fix found on AutoAim. The
    /// only term that can reach zero from there is the droop relay, whose gain
    /// is **1.5 per RPM on a 430-RPM rotor**: with the autopilot's own
    /// `nominalRPM` = 430 x 1.06 x 0.92 = 419.3, the command is 1.000 above
    /// 418.4 RPM and 0.000 below 417.7 RPM. **The entire lever travels the full
    /// Clamp01 range across 0.67 RPM of NR - 0.16 % of nominal.**
    /// ⇒ The 106 logged `lever=1.000->0.000` lines are not a tactical command
    /// and were never an intent to descend: they are a bang-bang relay with a
    /// deadband no rotor can sit inside. That is why bounding this costs ZERO
    /// attack authority - there is no manoeuvre whose execution requires the
    /// lever to arrive at zero in one frame - and it is the whole answer to
    /// "will this make the break sluggish".
    /// </summary>
    [HarmonyPatch(typeof(AutopilotHelo), "BoresightAim",
                  new[] { typeof(GlobalPosition), typeof(float) })]
    internal static class AiCollectiveBoresightPatch
    {
        private static void Prefix(AutopilotHelo __instance, out float __state)
        {
            var ci = AiCollective.InScopeInputs(__instance);
            // NaN is the "no previous value, do not rate-limit" sentinel: a
            // real 0.0 would make the first tick clamp toward zero.
            __state = ci == null ? float.NaN : ci.throttle;
        }

        private static void Postfix(AutopilotHelo __instance, float __state)
        {
            if (float.IsNaN(__state)) return;
            var ci = AiCollective.InScopeInputs(__instance);
            if (ci == null) return;
            float before = ci.throttle;
            // *** THE PATH THAT ANSWERS THE QUESTION. ***
            // `BoresightAim` has no engine rate limit and OVERWRITES rather
            // than accumulates, so `before` is purely the engine's own computed
            // command and its sample-to-sample difference is the raw command's
            // rate. Sampled before our clamp, read-only.
            AiCollectiveTelemetry.Sample("boresight", __instance, before);
            float after = AiCollective.Limit(before, __state, Time.deltaTime);
            if (Mathf.Abs(after - before) > 1e-6f)
            {
                ci.throttle = after;
                AiCollective.Report(
                    after < AiCollective.Ceiling - 1e-6f ? "slew" : "ceiling", before, after);
            }
            AiCollective.ObserveUp(after, __state, Time.deltaTime);

            // *** Same two bounds, same reasons, on the boresight
            // twin. ⚠ This is the path the brief's `AutopilotHelo.cs:77` droop
            // coefficient of 1.5 actually lives on - and it ran exactly ONCE in
            // 692 samples, which is why `EngineDroopTerm` takes the path name.
            var acBS = __instance != null ? __instance.aircraft : null;
            if (acBS != null)
                after = AiSpeedCap.Apply("boresight", __instance, acBS, ci, after,
                                         Time.deltaTime);
            if (Mathf.Abs(after - ci.throttle) > 1e-6f) ci.throttle = after;

            AiCollectiveTelemetry.SampleApplied("boresight", __instance, after);
        }
    }
}
