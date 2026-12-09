using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** PURE RULES FOR THE ENGINE GAUGE NEEDLE-SCALE FIX. ***
    ///
    /// this fix docket item 1: "power under-reads 2.88x, tail duct thrust
    /// under-reads 6.8x". Ruled out as a unit-conversion bug by the owner's
    /// brief (kW&lt;-&gt;hp is 1.34x, lbf&lt;-&gt;kN is 4.45x - neither matches) and
    /// confirmed BY MEASUREMENT (reading both the shipped .nobp and the
    /// ripped donor prefab's live values directly) to be: our
    /// Cockpit.tacScreenUIPrefab is the SAH-46 Chicane's own
    /// tacScreen_AttackHelo1_PLACEHOLDER.prefab, loaded WHOLESALE by
    /// GoshawkBuild.cs's `TacScreenUiAsset` constant and never re-authored.
    /// That prefab's three EngineTelemetry components carry the CHICANE's
    /// gauge-face `maxValue` literals: engine_L / engine_R at 1500 (kW),
    /// tailrotor at 40000 (N). `EngineTelemetry.Start()` binds each one BY
    /// NAME to whichever `IEngine` lives on the identically-named
    /// GameObject - and our engine_L/engine_R/tailrotor GameObjects use the
    /// SAME names (by design, so the shared canvas binds at all) but carry
    /// OUR much smaller engine:
    ///   1500 kW  / our TurbineEngine.GetMaxPower() (520 kW, measured)  = 2.885x
    ///   40000 N  / our DuctedFan.GetMaxThrust()   (~5861 N, measured)  = 6.825x
    /// Both match the reported 2.88x / 6.8x to measurement precision.
    ///
    /// This file holds ONLY the arithmetic and the scoping predicate - no
    /// UnityEngine, no reflection, no Harmony - so it is testable from a
    /// plain `dotnet run` console project with no game DLLs on disk. See
    /// EngineGaugeScale.cs for the Harmony postfix and the reflection that
    /// reads/writes the real component.
    /// </summary>
    internal static class EngineGaugeScaleRules
    {
        /// <summary>PURE. The scoping decision - same shape as every other
        /// `ShouldApply` in this plugin.</summary>
        internal static bool ShouldApply(string aircraftJsonKey, string goshawkJsonKey)
        {
            return string.Equals(aircraftJsonKey, goshawkJsonKey, StringComparison.Ordinal);
        }

        /// <summary>
        /// Mirrors `EngineTelemetry.Update()`'s OWN dispatch, not a
        /// reinterpretation of it: `UpdatePower` always runs first whenever
        /// `displayPower` is true (true for BOTH TurbineEngine and
        /// DuctedFan, since both implement IPowerSource); `UpdateThrust`
        /// then runs AFTER it, in the SAME Update() call, whenever
        /// `preferDisplayThrust` is set AND the bound engine is an
        /// IThrustSource. Both methods write the IDENTICAL `reading.text`
        /// and `needle` fields on the ONE shared `Gauge`, so whichever one
        /// runs last is what survives to be seen - UpdateThrust, when this
        /// returns true.
        /// </summary>
        internal static bool FinalStateIsThrust(bool preferDisplayThrust, bool engineIsThrustSource)
        {
            return preferDisplayThrust && engineIsThrustSource;
        }

        /// <summary>
        /// The corrected `maxValue`, in the SAME units the surviving
        /// Update* method divides by: `UpdatePower` divides
        /// `(power * 0.001f)` - i.e. kW - by `maxValue`, so a power gauge's
        /// `maxValue` must be in kW. `UpdateThrust` divides raw `thrust` -
        /// i.e. N - by `maxValue` with NO 0.001 factor, so a thrust gauge's
        /// `maxValue` must be in N. Never a literal: derived LIVE from the
        /// actually-bound engine's own `GetMaxPower()`/`GetMaxThrust()`, so
        /// a future RotorShaft/DuctedFan re-tune cannot drift this stale
        /// again the way the Chicane's literal did.
        /// </summary>
        internal static float CorrectedMaxValue(bool finalStateIsThrust,
            float maxPowerWatts, float maxThrustNewtons)
        {
            return finalStateIsThrust ? maxThrustNewtons : maxPowerWatts * 0.001f;
        }

        /// <summary>
        /// The CONSEQUENCE PREDICATE, exercised by the fixture over the
        /// whole truth table: a correction counts as having actually fired
        /// only if the new maxValue is BOTH finite/positive AND materially
        /// different from the Chicane literal it replaced (not a no-op that
        /// happened to compute the same number back). `toleranceFraction`
        /// is the minimum fractional change required to count as "fixed"
        /// rather than "coincidentally already correct".
        /// </summary>
        internal static bool Consequence(float chicaneLiteral, float corrected,
            float toleranceFraction = 0.05f)
        {
            if (!(corrected > 0f) || float.IsNaN(corrected) || float.IsInfinity(corrected))
                return false;
            // ⚠ A near-zero maxValue is "different" by any fractional measure but is
            // NOT a fix: Gauge.UpdatePower/UpdateThrust divide BY maxValue, so a value
            // this small pins the needle at full deflection on every frame - visibly
            // WORSE than Chicane-scaled, not better. Guarded in absolute terms (1.0,
            // in whichever unit this call is for - kW or N) because the fractional
            // check alone cannot see it: 0.0001 is a huge fractional change from 1500.
            if (corrected < 1f)
                return false;
            float change = Math.Abs(corrected - chicaneLiteral) / chicaneLiteral;
            return change >= toleranceFraction;
        }

        // The Chicane's own authored literals (tacScreen_AttackHelo1.prefab,
        // read directly off the donor prefab), kept here as named
        // constants purely so the fixture can cite ONE source
        // for "what the bug used to read", never re-typed as a bare number.
        internal const float ChicaneEnginePowerMaxValueKw = 1500f;
        internal const float ChicaneTailThrustMaxValueN = 40000f;
    }
}
