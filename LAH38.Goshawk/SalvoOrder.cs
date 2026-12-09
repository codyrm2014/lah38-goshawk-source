// SalvoOrder.cs - the ALTERNATING SALVO order, as pure arithmetic.
//
// WHAT THE OWNER ASKED FOR
// ------------------------
//   "is there a way we could make it fire back and forth between pods when
//    mirrored?"
//   "as long as we dont break base game stuff then itll be fine"
//
// The second sentence is the harder requirement and it is treated here as a
// gate, not a preference. See AlternatingSalvo.cs for the Harmony hook and the
// guard; this file deliberately contains NO Unity and NO Harmony types at all,
// so every rule below is executable outside the game. A standalone unit test
// compiles this exact file and proves the ordering AND the inertness.
//
//
// WHY THE ORDER IS WRONG IN THE FIRST PLACE
// -----------------------------------------
// WeaponStation.SortWeapons (WeaponStation.cs:388-413) sorts DESCENDING on
//
//     key(w) = PrioritizeByPosition(w.transform, aircraft) * 0.001f - w.priority
//
// *** THE 0.001 SCALES THE GEOMETRY TERM AND NOT `priority`. ***
//
// ⚠ WHICH PrioritizeByPosition. The game's own body returns the weapon's
// horizontal sqrMagnitude from the aircraft origin plus
// 0.1 * Dot(dir.normalized, aircraft.right) - AND IT NEVER RUNS. Blueprinter
// 2.1.1's WeaponStationPrioritizeByPositionPatch is a Prefix that returns
// false on WeaponStation.PrioritizeByPosition, UNCONDITIONALLY and for every
// aircraft in the game (bp.decompiled.cs:3482-3497), replacing it with
//
//     local.x * (local.x - 0.05) + |local.y| + |local.z|
//
// in aircraft-local space. Everything in this repo that models the firing
// order models THAT formula; modelled the dead vanilla one and got the
// first-fired SIDE backwards as a result. This file never computes either:
// AlternatingSalvo.cs calls the live method and passes the answer in, so the
// arithmetic cannot drift from whatever is actually installed.
//
// At our +/-1.460 m stand-off the live key is ~2.52 (port) / ~2.32
// (starboard), so after the 0.001 one unit of `priority` outweighs the whole
// geometry term by ~397x. Every rocket in the stock pods ships `priority: 0`,
// which is why the stock order collapses to pure geometry and the two pods
// come out IMBALANCED (peak running imbalance 3 of 7 rounds - see N1; the
// claim that one pod empties completely first was an artefact of modelling
// each pod as a point).
//
// *** THE FIRST ROUND FIRED IS A PORT ROUND, NOT A STARBOARD ONE. *** Under
// the live formula x=-1.460 scores (-1.460)(-1.510) = 2.2046 against
// starboard's (1.460)(1.410) = 2.0586, so the highest key - and therefore the
// descending sort's first pick - is on the PORT side. Under the dead vanilla
// formula the +0.1*dot(r_hat, right) term put starboard first. Anything that
// says "starboard fires first" on this airframe is quoting the dead formula.
//
// So `priority` is a precise, intended lever on firing order, and setting it
// to 0,1,2,3... in the order we want is all that is required. We do not
// re-implement the sort - we feed the engine's own sort better keys.
//
//
// THE ORDER IS THE SAME UNDER BOTH OF SortWeapons' BRANCHES
// ---------------------------------------------------------
// SortWeapons has two paths, chosen by the mount's `sortWeapons` flag:
//
//   sortWeapons = true   Sort DESCENDING on (pos * 0.001f - priority).
//                        Because priority dominates ~500x, descending on
//                        -priority means ASCENDING priority. 0 fires first.
//   sortWeapons = false  Sort ASCENDING on priority directly.
//                        0 fires first.
//
// Both land on the same answer, so "priority = index in the firing order I
// want" is correct whichever flag the mount ships. Our rocket mounts ship
// sortWeapons: 1, so the first branch is the live one - but the property is
// worth having, because it means a future mount with the flag cleared does not
// silently invert the salvo.
//
//
// INERTNESS IS A PROPERTY OF THIS FILE, NOT JUST OF THE GUARD
// -----------------------------------------------------------
// ShouldApply() - the ONE decision this plugin makes - returns false, with a
// NULL priority array, whenever we must change nothing:
//
//   * the aircraft is not ours (the scoping guard, and it is INSIDE this pure
//     function on purpose: see below);
//   * fewer than two weapons;
//   * every weapon on one side of the centreline. This is the case for a
//     single pod, for a centreline store, AND for the mixed fit: two
//     DIFFERENT mounts land in two different WeaponStations (RegisterWeapon
//     groups by weapon.info), so each station this method sees is already
//     one-sided and is left strictly alone;
//   * a side being shot off reduces to the same thing. Hardpoint.RemoveMount
//     Destroy()s the spawned prefab, SortWeapons' own first loop removes the
//     null entries, and the station becomes one-sided -> inert -> the survivor
//     fires in the engine's natural order.
//
//
// *** WHY THE GUARD LIVES HERE AND NOT IN THE HARMONY PREFIX. ***
// It used to live in AlternatingSalvo.cs, and the gate that asserted it was a
// SOURCE-TEXT POSITION CHECK: "the string `SalvoOrder.AppliesTo(` appears
// before the string `.priority =`". sauron falsified that gate by execution.
// Mutating the shipped file three ways and running the fixture each time:
//
//   guard block DELETED     -> the gate failed, correctly.
//   guard sense INVERTED    -> THE GATE PASSED. `if (AppliesTo(k)) return;`
//                              skips the Goshawk and writes priority on
//                              EVERY OTHER AIRCRAFT IN THE GAME. The one
//                              outcome the owner forbade, shipping green.
//   guard COMMENTED OUT     -> THE GATE PASSED.
//
// A text-position compare cannot see the SENSE of a branch, so the whole
// chain from "the predicate discriminates" to "the plugin is scoped" rested
// on a substring offset. The decision is therefore extracted into
// ShouldApply() below, which is pure, has no Unity types, and is the ONLY
// entry point AlternatingSalvo.cs is allowed to call. The fixture now asserts
// the BEHAVIOUR - ShouldApply returns false, with a null priority, for 15
// foreign jsonKeys and for a 2,000-key fuzz, on geometry that WOULD otherwise
// qualify - so deleting, inverting or commenting out the guard is a LOGIC
// failure instead of a question about text layout. All three mutations were
// re-run against the new gate and all three go red.
//
// The out-parameter is load-bearing too, and it is what closes the one hole a
// pure predicate would leave - a caller that inverts the CALL rather than the
// guard. `false` always comes with `priority == null`, so a careless
//
//     if (SalvoOrder.ShouldApply(...)) return true;   // inverted call site
//     for (...) weapons[i].priority = priority[i];
//
// dereferences null on the first iteration, BEFORE any write (C# evaluates
// `weapons[0]`, then throws on `priority[0]`), the prefix's catch swallows it
// and the engine's untouched sort runs. Inverting the call site is therefore
// fail-safe, and DELETING it does not compile at all, because `priority` is
// the out variable. Asserted as G5-c.

using System;
using System.Collections.Generic;

namespace LAH38.Goshawk
{
    /// <summary>
    /// Pure firing-order arithmetic. No Unity types, no Harmony, no I/O - so
    /// a standalone unit test can execute every rule in this file on a plain
    /// .NET runtime and fail the build when one of them regresses.
    /// </summary>
    public static class SalvoOrder
    {
        /// <summary>
        /// The ONLY aircraft this plugin may alter. Compared with
        /// StringComparison.Ordinal against Aircraft.definition.jsonKey, which
        /// is the key Encyclopedia.Lookup is built from and the same string our
        /// AircraftDefinition serialises.
        /// </summary>
        public const string GoshawkJsonKey = "LAH38_Goshawk";

        /// <summary>
        /// Weapons nearer the centreline than this (metres, aircraft-local X)
        /// count as centreline rather than as a side. A pylon store sits at
        /// +/-1.460 m, so the threshold is not close to anything real; it exists
        /// so a belly or nose station can never be mistaken for a side and
        /// dragged into an alternation.
        /// </summary>
        public const float CentrelineEpsilon = 0.05f;

        /// <summary>
        /// *** THE SCOPING GUARD. ***
        ///
        /// Exact, ordinal, case-sensitive. Everything else in the game - every
        /// vanilla airframe and every other mod's airframe - must take the
        /// `false` branch and reach the engine's own sort completely untouched.
        ///
        /// Ordinal and case-SENSITIVE on purpose: a case-insensitive compare
        /// would widen the guard for no benefit, and jsonKey is a fixed
        /// authored identifier ("dont change jsonKey after it is set"), not
        /// user input. A null or blank key - which is what a half-initialised
        /// or encyclopedia-state unit presents - returns false.
        /// </summary>
        public static bool AppliesTo(string aircraftJsonKey)
        {
            return string.Equals(aircraftJsonKey, GoshawkJsonKey, StringComparison.Ordinal);
        }

        /// <summary>
        /// *** THE ONE DECISION. The ONLY entry point the Harmony prefix calls.
        /// ***
        ///
        /// Returns true, with a priority permutation, if and only if this
        /// aircraft is ours AND the station really is a mirrored pair.
        /// Returns false, with <paramref name="priority"/> set to NULL, in
        /// every other case - which the prefix turns into "return true and let
        /// the engine's untouched sort run".
        ///
        /// The scoping guard is the FIRST statement and it is inside this pure
        /// function deliberately: the gate that protects the owner's one hard
        /// constraint ("as long as we dont break base game stuff") is now an
        /// executable assertion about this method's RETURN VALUE over 15
        /// foreign jsonKeys plus a fuzz, not a substring-position check on the
        /// shipped patch file. A deleted, inverted or commented-out guard is a
        /// logic failure. See the file header for the three mutations that
        /// proved the old gate could not see an inversion.
        ///
        /// `false` is always paired with a null priority, so a caller that
        /// inverts the CALL throws before it can write anything.
        /// </summary>
        public static bool ShouldApply(string aircraftJsonKey,
                                       float[] localX,
                                       float[] positionKey,
                                       out int[] priority,
                                       out Decision why)
        {
            priority = null;

            // ---------------- THE GUARD. Nothing below runs for anyone else.
            if (!AppliesTo(aircraftJsonKey))
            {
                why = Decision.NotOurAircraft;
                return false;
            }

            priority = Assign(localX, positionKey);
            why = priority == null ? Decision.NotMirrored : Decision.Applied;
            return priority != null;
        }

        /// <summary>
        /// Why ShouldApply answered the way it did. Returned from the SAME
        /// call, so the prefix's log counters never need a second predicate
        /// that could disagree with the guard.
        /// </summary>
        public enum Decision
        {
            /// <summary>Ours, mirrored pair, priorities written.</summary>
            Applied = 0,
            /// <summary>*** THE GUARD REFUSED. *** Every other airframe.</summary>
            NotOurAircraft = 1,
            /// <summary>Ours, but not a clean mirrored pair.</summary>
            NotMirrored = 2,
        }

        /// <summary>
        /// Compute the alternating firing order for one WeaponStation.
        /// </summary>
        /// <param name="localX">
        /// Each weapon's aircraft-local X. Sign is the side.
        /// </param>
        /// <param name="positionKey">
        /// Each weapon's LIVE PrioritizeByPosition value, read out of the
        /// engine (Blueprinter's replacement body, not the game's dead one).
        /// Used ONLY to order within a side and to choose which side goes
        /// first, so that within-pod order and the very first round of the
        /// salvo are unchanged from the order the engine would have produced
        /// on its own. ⚠ Never computed in this repo's shipping code; the
        /// fixture reproduces the live formula only so it can assert the
        /// outcome.
        /// </param>
        /// <returns>
        /// A priority per weapon (0 fires first), or <c>null</c> meaning
        /// "not a mirrored pair - change nothing".
        /// </returns>
        public static int[] Assign(float[] localX, float[] positionKey)
        {
            if (localX == null || positionKey == null) return null;
            if (localX.Length != positionKey.Length) return null;
            int n = localX.Length;
            if (n < 2) return null;

            var right = new List<int>();
            var left = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (localX[i] > CentrelineEpsilon) right.Add(i);
                else if (localX[i] < -CentrelineEpsilon) left.Add(i);
                // centreline weapons are deliberately dropped: their presence
                // makes this not a clean mirrored pair, and the count check
                // below then returns null.
            }

            // INERT unless this really is a two-sided station. Covers the
            // single pod, the centreline store, the mixed per-side fit (which
            // is two separate stations anyway) and the shot-off side.
            if (right.Count == 0 || left.Count == 0) return null;
            if (right.Count + left.Count != n) return null;

            // Within a side, keep the ENGINE'S OWN LIVE order: DESCENDING
            // position key. The key is not computed here and not modelled
            // here - AlternatingSalvo.cs reads it straight out of
            // WeaponStation.PrioritizeByPosition, which is Blueprinter's
            // replacement body, so "the engine's own order" means whatever is
            // actually installed rather than whatever this file believes.
            // ⚠ "outermost first" is NOT a safe gloss: under the live formula
            // x*(x-0.05) is not symmetric in x, so the highest key on a
            // mirrored pair is a PORT round, and within a pod the ranking
            // depends on |y| and |z| too.
            Comparison<int> byKeyDesc = (a, b) => positionKey[b].CompareTo(positionKey[a]);
            right.Sort(byKeyDesc);
            left.Sort(byKeyDesc);

            // Start with whichever side the sort would have fired first with
            // all-zero priorities, so ROUND ONE IS UNCHANGED and only the
            // rounds after it move. On this airframe that side is PORT (key
            // 2.2046 against starboard's 2.0586 from the x term alone).
            // Ties break to the right side for determinism.
            bool startRight = positionKey[right[0]] >= positionKey[left[0]];

            var order = new List<int>(n);
            var a1 = startRight ? right : left;
            var b1 = startRight ? left : right;
            int ia = 0, ib = 0;
            while (ia < a1.Count || ib < b1.Count)
            {
                if (ia < a1.Count) order.Add(a1[ia++]);
                if (ib < b1.Count) order.Add(b1[ib++]);
            }

            // An odd total simply leaves the surplus rounds on the longer side
            // at the tail, still in their natural order. Nothing special is
            // needed and nothing is dropped - asserted by the test.
            var priority = new int[n];
            for (int p = 0; p < order.Count; p++) priority[order[p]] = p;
            return priority;
        }

        /// <summary>
        /// The engine's own comparator, reproduced EXACTLY as
        /// WeaponStation.SortWeapons writes it, so the test can prove that our
        /// priorities produce the intended order through the real arithmetic -
        /// including the 0.001f that scales only the geometry term - rather
        /// than through our own idea of what the sort does.
        ///
        /// This is reference arithmetic for verification. It is never called
        /// from the patch: the engine does its own sorting.
        /// </summary>
        public static int[] EngineFireOrder(float[] positionKey, int[] priority, bool sortWeapons)
        {
            int n = positionKey.Length;
            var idx = new List<int>(n);
            for (int i = 0; i < n; i++) idx.Add(i);
            if (sortWeapons)
            {
                // Weapons.Sort((a,b) => (pos(b)*0.001f - b.priority)
                //                       .CompareTo(pos(a)*0.001f - a.priority))
                idx.Sort((a, b) =>
                    (positionKey[b] * 0.001f - priority[b])
                        .CompareTo(positionKey[a] * 0.001f - priority[a]));
            }
            else
            {
                idx.Sort((a, b) => priority[a].CompareTo(priority[b]));
            }
            return idx.ToArray();
        }
    }
}
