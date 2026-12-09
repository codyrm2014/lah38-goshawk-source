using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE ENGINE GAUGE NEEDLE SCALES, WHICH ARE THE CHICANE'S. ***
    ///
    /// See EngineGaugeScaleRules.cs for the full derivation and the measured
    /// numbers. This file is the Harmony wiring and the reflection that
    /// touches the real, private, Unity-serialized fields.
    ///
    /// ⚠ POSTFIX ON `EngineTelemetry.Start`, AFTER vanilla runs. Vanilla's
    /// own `Start()` is what resolves `engineInterface` (the by-name search
    /// over `aircraft.damageables`) - running before it would find nothing
    /// to correct. Running as a prefix would be pointless for the same
    /// reason; this is a postfix on purpose, not an oversight.
    ///
    /// ⚠ SCOPED to '{SalvoOrder.GoshawkJsonKey}' only - the Chicane's own
    /// three EngineTelemetry instances, on the Chicane, read its own correct
    /// numbers already and are left untouched.
    /// </summary>
    internal static class EngineGaugeScale
    {
        internal const string LogTag = "[engine-gauge-scale]";

        private static readonly FieldInfo FAircraft =
            AccessTools.Field(typeof(EngineTelemetry), "aircraft");
        private static readonly FieldInfo FEngineInterface =
            AccessTools.Field(typeof(EngineTelemetry), "engineInterface");
        private static readonly FieldInfo FPreferDisplayThrust =
            AccessTools.Field(typeof(EngineTelemetry), "preferDisplayThrust");
        private static readonly FieldInfo FThrustGauge =
            AccessTools.Field(typeof(EngineTelemetry), "thrustGauge");
        private static readonly FieldInfo FEngineName =
            AccessTools.Field(typeof(EngineTelemetry), "engineName");

        /// <summary>
        /// Every private field this fix depends on, resolved ONCE at
        /// class-load and checked here rather than discovered piecemeal -
        /// the same shape as `MfdRadarPage.AllFieldsResolved`. A renamed
        /// field on an engine update becomes a LOUD line in Plugin.cs's own
        /// startup log, not a silent no-op three patches from now.
        /// </summary>
        internal static readonly string[] RequiredEngineTelemetryFields =
        {
            "aircraft", "engineInterface", "preferDisplayThrust", "thrustGauge", "engineName",
        };

        internal static bool AllFieldsResolved =>
            FAircraft != null && FEngineInterface != null && FPreferDisplayThrust != null
            && FThrustGauge != null && FEngineName != null;

        /// <summary>The scoping decision. Rule in `EngineGaugeScaleRules`.</summary>
        internal static bool ShouldApply(string aircraftJsonKey)
            => EngineGaugeScaleRules.ShouldApply(aircraftJsonKey, SalvoOrder.GoshawkJsonKey);

        /// <summary>
        /// Resolves the bound `Aircraft` off a LIVE `EngineTelemetry`
        /// instance via reflection (the method has no parameter to read it
        /// from - vanilla resolves it internally in `Start()`). Returns
        /// null if the field is missing or unset.
        /// </summary>
        internal static Aircraft ResolveAircraft(EngineTelemetry instance)
        {
            if (FAircraft == null) return null;
            return FAircraft.GetValue(instance) as Aircraft;
        }

        /// <summary>
        /// Does the correction on one LIVE `EngineTelemetry` instance.
        /// Returns a human-readable outcome line for the caller to log, or
        /// null if there was genuinely nothing to correct (no engine
        /// resolved, or a required field is missing). Never throws - the
        /// Harmony postfix wraps this, but the method is also exercised
        /// directly by the fixture against a reflection-shaped stub.
        /// </summary>
        internal static string Correct(EngineTelemetry instance)
        {
            if (!AllFieldsResolved)
                return "*** a required EngineTelemetry field did not resolve ("
                     + string.Join(", ", RequiredEngineTelemetryFields)
                     + ") - the needle is STILL Chicane-scaled. ***";

            object engineInterface = FEngineInterface.GetValue(instance);
            if (engineInterface == null)
                return null; // vanilla's own Start() already warned; nothing bound, nothing to fix.

            object gauge = FThrustGauge.GetValue(instance);
            if (gauge == null)
                return "*** thrustGauge is null on this instance - nothing to correct. ***";

            FieldInfo fMaxValue = AccessTools.Field(gauge.GetType(), "maxValue");
            if (fMaxValue == null)
                return "*** Gauge.maxValue did not resolve - the engine's internal layout "
                     + "changed; the needle is STILL Chicane-scaled. ***";

            bool preferDisplayThrust = (bool)FPreferDisplayThrust.GetValue(instance);
            bool isThrustSource = engineInterface is IThrustSource;
            bool isPowerSource = engineInterface is IPowerSource;
            bool finalIsThrust = EngineGaugeScaleRules.FinalStateIsThrust(
                preferDisplayThrust, isThrustSource);

            float maxPowerWatts = isPowerSource ? ((IPowerSource)engineInterface).GetMaxPower() : 0f;
            float maxThrustN = isThrustSource ? ((IThrustSource)engineInterface).GetMaxThrust() : 0f;
            float corrected = EngineGaugeScaleRules.CorrectedMaxValue(
                finalIsThrust, maxPowerWatts, maxThrustN);

            float before = (float)fMaxValue.GetValue(gauge);
            fMaxValue.SetValue(gauge, corrected);
            float after = (float)fMaxValue.GetValue(gauge);

            string engineName = (FEngineName.GetValue(instance) as string) ?? "?";
            string mode = finalIsThrust ? "THRUST(N)" : "POWER(kW)";
            return $"engineName={engineName} mode={mode} maxValue {before:0.0} -> {after:0.0} "
                 + $"(from measured maxPower={maxPowerWatts:0}W maxThrust={maxThrustN:0}N)";
        }
    }

    [HarmonyPatch(typeof(EngineTelemetry), "Start")]
    internal static class EngineGaugeScalePatch
    {
        private static void Postfix(EngineTelemetry __instance)
        {
            try
            {
                Aircraft aircraft = EngineGaugeScale.ResolveAircraft(__instance);
                string jsonKey = aircraft != null && aircraft.definition != null
                    ? aircraft.definition.jsonKey : null;
                if (jsonKey == null || !EngineGaugeScale.ShouldApply(jsonKey)) return;

                string outcome = EngineGaugeScale.Correct(__instance);
                if (GoshawkPlugin.Log == null) return;
                if (outcome == null)
                    return; // nothing bound on this instance; vanilla already warned.
                if (outcome.StartsWith("***"))
                    GoshawkPlugin.Log.LogError(EngineGaugeScale.LogTag + " " + outcome);
                else
                    GoshawkPlugin.Log.LogInfo(EngineGaugeScale.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(
                        EngineGaugeScale.LogTag + " the correction threw and the needle is "
                        + "STILL Chicane-scaled on this instance: " + e);
            }
        }
    }
}
