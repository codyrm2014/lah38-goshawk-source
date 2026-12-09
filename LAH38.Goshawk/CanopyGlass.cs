using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** (2)b. THE IN-FLIGHT CONSEQUENCE OBSERVER FOR CANOPY CRACKING.
    /// READ-ONLY. IT WRITES NOTHING. ***
    ///
    /// WHY THIS FILE CHANGED SHAPE MID-PASS, SAID PLAINLY. The first cut of
    /// was a runtime WRITER, built because `GoshawkBuild.cs` was dirty
    /// in the working tree and the authoring half looked unavailable this pass.
    /// vango landed the AUTHORED `Canopy` at `068aee7` while that was being
    /// written - serialized component, `attachedPart` = the cockpit part,
    /// `glassRenderers[]` = the two twins, 100/50, gated by S86a/b/c.
    /// HIS IS THE RIGHT FIX AND IT SUPERSEDES MINE: it is serialized, it is
    /// inside the Unity gate suite, and he found a hazard I had read the wrong
    /// way round - `Canopy.EjectionSequence` dereferences `attachedPart.rb`
    /// BEFORE its own `ejectionTransform == null` guard, so a `Canopy` reachable
    /// from `Aircraft.canopies` with unauthored ejection fields is an unguarded
    /// deref on the DEATH path. I had called that guard protective. It is not.
    ///
    /// So the write is GONE. What remains is the half his gate cannot do, and
    /// the half the brief asked for by name:
    ///
    ///   "Gate the CONSEQUENCE: damage applied to the canopy moves
    ///    `_Cracked_Amount` on the enumerated interior renderers AND ON NOTHING
    ///    ELSE. Not 'the array is non-empty'."
    ///
    /// A BUILD-TIME GATE CANNOT ASSERT THAT, and S86a/b do not claim to: no
    /// damage occurs at build time, so the strongest a builder can say is that
    /// the WIRING is right. Whether the float actually MOVED, on exactly those
    /// renderers and on nothing else, is only decidable in flight. That is what
    /// this observes, on the owner's next sortie, into the BepInEx log.
    ///
    /// IT IS AN INDEPENDENT RE-DERIVATION, NOT A RESTATEMENT. The expected
    /// value is computed from `CanopyGlassRules.CrackAmount` - our own
    /// implementation of the engine's ramp - against the thresholds READ OFF
    /// THE AUTHORED COMPONENT, and compared with the value that actually landed
    /// in the material. Two numbers that have to agree, never one number
    /// compared with the constant that wrote it. If they disagree, either the
    /// authored band is not what the gate reports or something else wrote the
    /// property.
    ///
    /// AND IT CROSS-CHECKS THE AUTHORED ARRAY AGAINST A MEASUREMENT. The set of
    /// renderers whose SLOT 0 exposes `_Cracked_Amount` is enumerated live and
    /// required to EQUAL the authored `glassRenderers[]`. S86b asserts the same
    /// equality in the editor; this asserts it on the aircraft the owner is
    /// actually flying, which is a different object - the editor sees pointers,
    /// the game loads a file.
    ///
    /// ORDERING. `Canopy_OnInitialize` subscribes `onApplyDamage` during
    /// `aircraft.onInitialize`, which `Unit.InitializeUnit` invokes
    /// (`Unit.cs:745`) from `Aircraft.OnStartClient` (`Aircraft.cs:1240`). This
    /// observer subscribes from a POSTFIX on that same method, so it registers
    /// later and C# invokes it later - the engine's write has already landed
    /// when we read. A prefix would read the PREVIOUS frame's value and report a
    /// false mismatch on every event.
    ///
    /// CANNOT AFFECT ANYTHING. No `SetFloat`, no `.material` call (which would
    /// itself instantiate), no transform, no rigidbody. `sharedMaterials` is the
    /// only accessor used and it does not fork. The handler body is inside a
    /// try/catch. Scoped to our jsonKey and, like the feature itself, to the
    /// local aircraft - `Canopy.cs:82` means no other aircraft ever writes, so
    /// there is nothing to observe on one.
    /// </summary>
    internal static class CanopyGlass
    {
        /// <summary>*** THE GREP TOKEN FOR THE IN-FLIGHT CONSEQUENCE. ***</summary>
        internal const string LogTag = "[canopy-crack]";

        internal static int Wired, DamageEvents;

        private static readonly FieldInfo FGlassRenderers =
            AccessTools.Field(typeof(Canopy), "glassRenderers");
        private static readonly FieldInfo FThreshold =
            AccessTools.Field(typeof(Canopy), "glassDamageThreshold");
        private static readonly FieldInfo FLimit =
            AccessTools.Field(typeof(Canopy), "glassDamageLimit");

        internal static bool AllFieldsResolved =>
            FGlassRenderers != null && FThreshold != null && FLimit != null;

        private sealed class Rig
        {
            public Renderer[] Observed;          // the renderers that CAN take the float
            public Material[] SharedAtWire;      // their slot-0 SHARED assets, pre-damage
            public Renderer[] Others;            // every other renderer on the aircraft
            public UnitPart Host;
            public float Threshold, Limit;
            public string AircraftName = "?";
            public bool FirstEventLogged;
        }

        /// <summary>PURE. The scope, one function, one return.</summary>
        internal static bool ShouldApply(string aircraftJsonKey)
            => string.Equals(aircraftJsonKey, SalvoOrder.GoshawkJsonKey,
                             StringComparison.Ordinal);

        /// <summary>
        /// Does this renderer's SLOT 0 expose `_Cracked_Amount`? The eligibility
        /// question, measured on the live material rather than inferred from a
        /// name or a slot index - which is what makes the `cockpit` mis-wire
        /// (slot 0 = GOSHAWK_body on Shader Graphs/AircraftSkin) structurally
        /// detectable instead of merely avoided.
        /// </summary>
        internal static bool Slot0Exposes(Renderer r)
        {
            if (r == null) return false;
            var mats = r.sharedMaterials;
            if (mats == null || mats.Length == 0 || mats[0] == null) return false;
            return mats[0].HasProperty(CanopyGlassRules.CrackedAmountProperty);
        }

        internal static string Wire(Aircraft ac)
        {
            if (ac == null) return "no Aircraft";
            if (!AllFieldsResolved)
                return "*** one of `Canopy`'s serialized fields did not resolve "
                       + "(glassRenderers / glassDamageThreshold / glassDamageLimit) - the "
                       + "in-flight consequence cannot be observed ***";

            bool local;
            try { local = GameManager.IsLocalAircraft(ac); }
            catch { local = false; }
            if (!local)
                return "not the local aircraft - nothing to observe, because `Canopy.cs:82` "
                       + "means a remote or AI Goshawk never subscribes the damage handler "
                       + "and its glass never cracks. That is ENGINE behaviour and vango is "
                       + "right that it must not be 'fixed' for AI aircraft.";

            var canopy = ac.GetComponentInChildren<Canopy>(true);
            if (canopy == null)
                return "*** NO `Canopy` COMPONENT ON THIS AIRCRAFT. The glass cannot crack. "
                       + "Expected the one authored at this fix (2) on the `cockpit` part. If the "
                       + "deployed .nobp predates 068aee7 this is the EXPECTED reading and "
                       + "the owner has not flown the fix yet ***";

            var authored = FGlassRenderers.GetValue(canopy) as Renderer[] ?? new Renderer[0];
            float thr = (float)FThreshold.GetValue(canopy);
            float lim = (float)FLimit.GetValue(canopy);

            // ---- the independent measurement, live on the flown aircraft ----
            var all = ac.GetComponentsInChildren<Renderer>(true);
            var exposers = new List<Renderer>();
            var others = new List<Renderer>();
            foreach (var r in all)
            {
                if (r == null) continue;
                if (CanopyGlassRules.IsEligible(Slot0Exposes(r))) exposers.Add(r);
                else others.Add(r);
            }

            // ---- SET EQUALITY, in both directions -------------------------
            var authoredSet = new HashSet<Renderer>();
            int nullsInArray = 0;
            foreach (var r in authored)
            {
                if (r == null) { nullsInArray++; continue; }
                authoredSet.Add(r);
            }
            bool setsEqual = authoredSet.SetEquals(new HashSet<Renderer>(exposers));

            var rig = new Rig
            {
                Observed = exposers.ToArray(),
                Others = others.ToArray(),
                Host = FirstPartAbove(exposers.Count > 0 ? exposers[0].transform
                                                         : canopy.transform),
                Threshold = thr,
                Limit = lim,
                AircraftName = SafeName(ac),
            };
            rig.SharedAtWire = new Material[rig.Observed.Length];
            for (int i = 0; i < rig.Observed.Length; i++)
                rig.SharedAtWire[i] = rig.Observed[i].sharedMaterials[0];

            if (rig.Host == null)
                return "*** no `UnitPart` above the interior glass, so there is no damage "
                       + "event to observe ***";

            rig.Host.onApplyDamage += e =>
            {
                try { OnDamage(rig, e); }
                catch { /* an observer that throws must not break damage handling */ }
            };
            Wired++;

            string verdict =
                "OBSERVING on '" + rig.AircraftName + "': authored Canopy on '"
                + canopy.gameObject.name + "', host part '" + rig.Host.gameObject.name
                + "', band " + thr.ToString("0") + " -> " + lim.ToString("0")
                + " hitPoints (READ OFF THE COMPONENT, not assumed)"
                + " | authored glassRenderers[] = " + authored.Length + " entr(y/ies)"
                + (nullsInArray > 0 ? " INCLUDING " + nullsInArray + " NULL" : "")
                + " | renderers whose SLOT 0 exposes "
                + CanopyGlassRules.CrackedAmountProperty + " = " + exposers.Count
                + " of " + all.Length + " (" + Names(exposers) + ")"
                + " | SET EQUALITY = " + setsEqual;

            if (!setsEqual && GoshawkPlugin.Log != null)
                GoshawkPlugin.Log.LogError(
                    LogTag + " *** THE AUTHORED `glassRenderers[]` IS NOT THE SET OF "
                    + "RENDERERS THAT CAN ACTUALLY TAKE THE CRACK FLOAT, measured on the "
                    + "FLOWN aircraft. Either a crackable surface is left out, or the float "
                    + "is aimed at a surface whose shader has not got the property and the "
                    + "write is a SILENT no-op. The UH-90 Ibis ships this exact defect: "
                    + "`door_FL.glassRenderers` is a single NULL entry, so its front-left "
                    + "door cannot crack and a non-empty-array check calls it a pass. "
                    + "authored=[" + Names(new List<Renderer>(authored)) + "] exposers=["
                    + Names(exposers) + "] ***");

            if (thr <= lim && GoshawkPlugin.Log != null)
                GoshawkPlugin.Log.LogError(
                    LogTag + " *** the authored damage band is degenerate (threshold "
                    + thr.ToString("0.0") + " <= limit " + lim.ToString("0.0")
                    + "): the engine's own expression divides by their difference ***");

            for (int i = 0; i < rig.SharedAtWire.Length; i++)
            {
                var m = rig.SharedAtWire[i];
                if (m == null) continue;
                float at = m.GetFloat(CanopyGlassRules.CrackedAmountProperty);
                if (at > 0.001f && GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(
                        LogTag + " *** " + m.name + " already reads "
                        + CanopyGlassRules.CrackedAmountProperty + "=" + at.ToString("0.000")
                        + " BEFORE any damage - the canopy spawns cracked ***");
            }

            return verdict;
        }

        private static void OnDamage(Rig rig, UnitPart.OnApplyDamage e)
        {
            DamageEvents++;

            // THE INDEPENDENT RE-DERIVATION. Our own implementation of the
            // engine's ramp, against the AUTHORED band. Two numbers that have to
            // agree - never the constant that wrote the field.
            float expected = CanopyGlassRules.CrackAmount(e.hitPoints, rig.Threshold,
                                                          rig.Limit);

            int moved = 0;
            var detail = new System.Text.StringBuilder();
            for (int i = 0; i < rig.Observed.Length; i++)
            {
                var r = rig.Observed[i];
                if (r == null) continue;
                // `sharedMaterials`, NEVER `.material`. The engine's write has
                // already replaced slot 0 with its per-renderer instance, so
                // reading the shared array returns that instance - and reading
                // it cannot fork anything. Calling `.material` here would
                // instantiate a SECOND copy just to look at the first.
                var mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0 || mats[0] == null) continue;
                float got = mats[0].HasProperty(CanopyGlassRules.CrackedAmountProperty)
                            ? mats[0].GetFloat(CanopyGlassRules.CrackedAmountProperty)
                            : float.NaN;
                bool agrees = !float.IsNaN(got) && Mathf.Abs(got - expected) < 0.01f;
                if (agrees) moved++;
                detail.Append(i > 0 ? "; " : "").Append(r.gameObject.name)
                      .Append(" slot0=").Append(mats[0].name)
                      .Append(" got=")
                      .Append(float.IsNaN(got) ? "ABSENT" : got.ToString("0.000"))
                      .Append(agrees ? " AGREES" : " *** DISAGREES ***")
                      .Append(ReferenceEquals(mats[0], rig.SharedAtWire[i])
                                  ? " [still the SHARED ASSET - `.material` has not forked]"
                                  : " [per-renderer INSTANCE - `.material` forked the "
                                    + "BINDING, not the asset]");
            }

            // ---- "AND ON NOTHING ELSE" ------------------------------------
            int othersMoved = 0;
            string firstOther = null;
            for (int i = 0; i < rig.Others.Length; i++)
            {
                var r = rig.Others[i];
                if (r == null) continue;
                var mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int s = 0; s < mats.Length; s++)
                {
                    if (mats[s] == null) continue;
                    if (!mats[s].HasProperty(CanopyGlassRules.CrackedAmountProperty)) continue;
                    if (mats[s].GetFloat(CanopyGlassRules.CrackedAmountProperty) > 0.001f)
                    {
                        othersMoved++;
                        if (firstOther == null)
                            firstOther = r.gameObject.name + "[" + s + "]/" + mats[s].name;
                    }
                }
            }

            // ---- the SHARED PROJECT ASSET must not have moved --------------
            bool sharedUnmoved = true;
            string movedAsset = null;
            for (int i = 0; i < rig.SharedAtWire.Length; i++)
            {
                var m = rig.SharedAtWire[i];
                if (m == null) continue;
                // Only meaningful once the binding has forked; while slot 0 IS
                // the asset the two readings are the same object by definition.
                bool forked = rig.Observed[i] != null
                              && rig.Observed[i].sharedMaterials.Length > 0
                              && !ReferenceEquals(rig.Observed[i].sharedMaterials[0], m);
                if (forked && m.GetFloat(CanopyGlassRules.CrackedAmountProperty) > 0.001f)
                {
                    sharedUnmoved = false;
                    movedAsset = m.name;
                }
            }

            bool consequence = CanopyGlassRules.Consequence(
                rig.Observed.Length, moved, othersMoved, sharedUnmoved);

            if (GoshawkPlugin.Log == null) return;

            string line = LogTag + " unit=" + rig.AircraftName
                          + " host=" + rig.Host.gameObject.name
                          + " hitPoints=" + e.hitPoints.ToString("0.0")
                          + " detached=" + e.detached
                          + " | EXPECTED " + CanopyGlassRules.CrackedAmountProperty + "="
                          + expected.ToString("0.000")
                          + " (re-derived from the AUTHORED band "
                          + rig.Threshold.ToString("0") + "/" + rig.Limit.ToString("0") + ")"
                          + " | " + detail
                          + " | enumerated=" + rig.Observed.Length
                          + " moved=" + moved
                          + " othersMoved=" + othersMoved
                          + (firstOther != null ? " (" + firstOther + ")" : "")
                          + " sharedAssetUnmoved=" + sharedUnmoved
                          + (movedAsset != null ? " (" + movedAsset + ")" : "")
                          + " | CONSEQUENCE(damage moves "
                          + CanopyGlassRules.CrackedAmountProperty
                          + " on the enumerated interior renderers AND ON NOTHING ELSE)="
                          + consequence
                          + "  events=" + DamageEvents;

            if (!consequence)
                GoshawkPlugin.Log.LogError(
                    line + "  *** DO NOT report canopy cracking as working. ***");
            else if (DamageEvents <= 3 || DamageEvents % 25 == 0)
                GoshawkPlugin.Log.LogInfo(line);

            if (!rig.FirstEventLogged)
            {
                rig.FirstEventLogged = true;
                GoshawkPlugin.Log.LogInfo(
                    LogTag + " FIRST DAMAGE EVENT - `.material` vs `.sharedMaterial`, "
                    + "measured in flight rather than argued: " + detail
                    + " | the SHARED project asset(s) still read "
                    + CanopyGlassRules.CrackedAmountProperty + "="
                    + (sharedUnmoved ? "0" : "NON-ZERO")
                    + ". => `Canopy.cs:95`'s `.material` forks the renderer's BINDING, not "
                    + "the asset, so the crack is confined to THIS aircraft and no other "
                    + "Goshawk in the mission or in the hangar preview is affected. "
                    + "`.sharedMaterial` would have cracked all of them for the rest of the "
                    + "session, because Unity mutates the loaded asset in place. The fork "
                    + "ceiling is " + rig.Observed.Length + " copies, because `Canopy.cs:82` "
                    + "means only the local aircraft ever writes.");
            }
        }

        internal static UnitPart FirstPartAbove(Transform t)
        {
            while (t != null)
            {
                var p = t.GetComponent<UnitPart>();
                if (p != null) return p;
                t = t.parent;
            }
            return null;
        }

        private static string Names(List<Renderer> rs)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < rs.Count; i++)
                sb.Append(i > 0 ? ", " : "")
                  .Append(rs[i] == null ? "NULL" : rs[i].gameObject.name);
            return sb.ToString();
        }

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
    }

    /// <summary>
    /// POSTFIX ON `Aircraft.OnStartClient`, WHOSE LAST SUBSTANTIVE STATEMENT IS
    /// `base.InitializeUnit()` (`Aircraft.cs:1240`) - the single site that
    /// invokes `onInitialize` (`Unit.cs:745`), the delegate
    /// `Canopy_OnInitialize` is on. Running after it returns means the engine's
    /// damage subscription already exists, so this observer's own subscription
    /// is strictly LATER in the multicast chain and reads the value AFTER the
    /// engine wrote it. A prefix would read the previous frame's value and
    /// report a false mismatch on every event.
    /// </summary>
    [HarmonyPatch(typeof(Aircraft), "OnStartClient")]
    internal static class CanopyGlassPatch
    {
        private static void Postfix(Aircraft __instance)
        {
            try
            {
                if (__instance == null) return;
                var def = __instance.definition;
                if (def == null) return;
                if (!CanopyGlass.ShouldApply(def.jsonKey)) return;

                string outcome = CanopyGlass.Wire(__instance);
                if (GoshawkPlugin.Log == null) return;
                if (outcome.StartsWith("***"))
                    GoshawkPlugin.Log.LogError(CanopyGlass.LogTag + " " + outcome);
                else
                    GoshawkPlugin.Log.LogInfo(CanopyGlass.LogTag + " " + outcome);
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogError(
                        CanopyGlass.LogTag + " the observer failed to wire. The glass still "
                        + "cracks - the authored Canopy does that - but the in-flight "
                        + "consequence will not be reported: " + e);
            }
        }
    }
}
