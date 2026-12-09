using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE CANOPY CRACK RULES, PURE. ***
    ///
    /// Imports `System` and nothing else, so it can be linked into a
    /// standalone unit test and execute every rule on a plain .NET runtime with no Unity
    /// and no game install. `CanopyGlass.cs` is the engine-facing shell.
    ///
    /// ⚠⚠ THE CRACK CURVE IS THE ENGINE'S OWN EXPRESSION, RE-DERIVED, NOT
    /// COPIED. `Canopy_OnApplyDamage` (`Canopy.cs:88-98`) computes
    ///     f = 1 - Clamp01((hitPoints - glassDamageLimit)
    ///                     / (glassDamageThreshold - glassDamageLimit))
    /// and writes `Sqrt(f)` into `_Cracked_Amount`. That is a two-term ramp and
    /// a square root; it is restated here in our own code so the behaviour is
    /// identical to both comparators without any engine source entering this
    /// repository. Cited rather than pasted, per the standing rule.
    ///
    /// ⚠ THE BAND IS THE COMPARATORS' OWN, MEASURED, NOT INVENTED:
    ///     SAH-46 Chicane  `canopyframe`  threshold 100, limit 50
    ///     UH-90 Ibis      `door_FL/FR`   threshold 100, limit 60
    /// and `item 7` of our own build report measures every one of our 19 parts
    /// at `hitPoints == 100` (`UnitPart.Awake` hard-sets it), so the Chicane's
    /// numbers transfer with no rescaling at all: cracking starts on the first
    /// hit and saturates when the host part is down to half structure.
    /// </summary>
    internal static class CanopyGlassRules
    {
        /// <summary>The shader property every interior glass twin exposes and no
        /// exterior glass material does. this fix measured exactly 14 materials in
        /// the ripped export carrying it and every one is an `_int` twin.</summary>
        internal const string CrackedAmountProperty = "_Cracked_Amount";

        /// <summary>SAH-46 Chicane `canopyframe.glassDamageThreshold`. The host
        /// part's hitPoints at or above which the glass is CLEAR.</summary>
        internal const float DamageThreshold = 100f;

        /// <summary>SAH-46 Chicane `canopyframe.glassDamageLimit`. The host
        /// part's hitPoints at or below which the glass is FULLY cracked.</summary>
        internal const float DamageLimit = 50f;

        /// <summary>
        /// PURE. The crack amount written into `_Cracked_Amount` for a host part
        /// at `hitPoints`. 0 = clear, 1 = fully cracked.
        ///
        /// ⚠ A ZERO-WIDTH BAND IS A DIVISION BY ZERO AND WOULD WRITE NaN INTO A
        /// SHADER PROPERTY, which is a visual defect with no error message. It
        /// is treated as a step at the threshold instead, and the fixture
        /// asserts that.
        /// </summary>
        internal static float CrackAmount(float hitPoints, float threshold, float limit)
        {
            float band = threshold - limit;
            float t;
            if (band <= 0f)
                t = hitPoints >= threshold ? 1f : 0f;
            else
                t = Clamp01((hitPoints - limit) / band);
            float f = 1f - t;
            return (float)Math.Sqrt(f < 0f ? 0f : f);
        }

        internal static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        /// <summary>
        /// PURE. *** THE ELIGIBILITY RULE, AND IT IS KEYED OFF THE MEASURED
        /// PROPERTY RATHER THAN A NAME OR A SLOT INDEX. ***
        ///
        /// A renderer may be written to if and only if its SLOT 0 material
        /// exposes `_Cracked_Amount`. Both halves are load-bearing:
        ///
        ///   * SLOT 0, because `Renderer.material` IS `materials[0]`. A renderer
        ///     carrying the property on slot 3 is NOT eligible - writing
        ///     `.material` on it would hit slot 0 and do something else
        ///     entirely. That is the shape of the defect, where a binding
        ///     keyed off a slot INDEX agreed with a gate keyed off the same
        ///     index and both were wrong about the polygon.
        ///
        ///   * THE PROPERTY, because it makes the `cockpit` trap structurally
        ///     unreachable instead of merely avoided. `cockpit`'s slot 0 is
        ///     `GOSHAWK_body`, which does not expose `_Cracked_Amount`, so this
        ///     rule excludes it WITHOUT a name check - and a name check is what
        ///     would silently stop protecting us the day a mesh is renamed.
        ///     Pointing at `cockpit` would fail twice over: the write would be a
        ///     silent no-op on a property the shader has not got, and
        ///     `Renderer.material` would fork the shared `AircraftSkin` asset
        ///     into a per-renderer copy on first damage.
        /// </summary>
        internal static bool IsEligible(bool slot0ExposesCrackedAmount)
            => slot0ExposesCrackedAmount;

        /// <summary>
        /// PURE. *** THE CONSEQUENCE PREDICATE. Deliberately NOT "the array is
        /// non-empty". ***
        ///
        /// Damage applied to the canopy's host part must move `_Cracked_Amount`
        /// on the ENUMERATED interior renderers AND ON NOTHING ELSE. Four
        /// independently falsifiable terms:
        ///
        ///   * `enumerated > 0`      - an empty set writes nowhere and a
        ///                             non-empty-array gate would be green on it
        ///                             the moment the two twins were renamed.
        ///   * `written == enumerated` - every enumerated renderer actually took
        ///                             the value. A renderer whose slot 0 lacks
        ///                             the property accepts `SetFloat` silently
        ///                             and changes nothing, so "we called
        ///                             SetFloat" is not evidence.
        ///   * `othersMoved == 0`    - the "and on nothing else" half. This is
        ///                             the one that catches the `cockpit`
        ///                             mis-wire and catches a shared asset being
        ///                             mutated for every aircraft of the type.
        ///   * `sharedAssetUnmoved`  - the project asset itself still reads 0.
        ///                             `Renderer.material` is supposed to fork
        ///                             the BINDING, not the asset; if the asset
        ///                             moved, every other Goshawk in the mission
        ///                             and the hangar preview just cracked too.
        /// </summary>
        internal static bool Consequence(int enumerated, int written, int othersMoved,
                                         bool sharedAssetUnmoved)
        {
            return enumerated > 0 && written == enumerated && othersMoved == 0
                   && sharedAssetUnmoved;
        }
    }
}
