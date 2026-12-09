// AlternatingSalvo.cs - the Harmony hook, and the guard that keeps it ours.
//
// All the ordering arithmetic lives in SalvoOrder.cs, which has no Unity types
// and is exercised by a standalone unit test. This file is only the bridge:
// find the aircraft, REFUSE unless it is ours, read geometry, write priority.
//
//
// WHY A PREFIX ON WeaponStation.SortWeapons
// -----------------------------------------
// Three candidate hooks were considered and this one is the only one that is
// cleanly scopeable:
//
//   WeaponManager.OrganizeWeaponStations  private, and WeaponManager.aircraft
//       is `[SerializeField] private Aircraft aircraft` - identifying the
//       airframe needs reflection or AccessTools, i.e. more machinery between
//       us and the guard.
//   WeaponStation.PrioritizeByPosition    already fully replaced, GLOBALLY and
//       for every aircraft, by Blueprinter's own
//       WeaponStationPrioritizeByPositionPatch (Prefix returning false).
//       Stacking a second mod's prefix on a method another mod already owns is
//       how you break base-game stuff.
//   WeaponStation.SortWeapons(Aircraft)   *** PUBLIC, and the engine hands us
//       the aircraft as an argument. *** The guard is therefore one ordinal
//       string compare on a value we were given, with no reflection, no cached
//       state and nothing to go stale.
//
// We return true in every case, so the ORIGINAL sort always runs and does the
// actual reordering. We only improve its inputs. That means we cannot corrupt
// the sort, cannot skip the null-stripping the original does first, and cannot
// change the order for anything whose priorities we did not write.
//
// *** THE INERTNESS ARGUMENT, STATED PLAINLY. ***
// For any aircraft that is not the Goshawk, the entire contribution of this
// plugin is: read aircraft.definition.jsonKey, read the station's geometry,
// hand both to SalvoOrder.ShouldApply, get `false` plus a NULL priority back,
// return true. No field is written, no collection is reordered. A vanilla
// Chicane with mirrored rocket pods therefore fires exactly as it does with
// the plugin absent, because nothing in its WeaponStation has been touched.
//
// ⚠ That is now proven BEHAVIOURALLY and not from this file's text.
// A unit test calls ShouldApply with the Chicane's own jsonKey and
// a mirrored 7+7 pod geometry that WOULD qualify, over 15 foreign keys and a
// 2,000-key fuzz, and requires false + null every time. The previous gate was
// a substring-position check on this file and an internal audit proved by execution that
// it PASSED on a logic-inverted guard - i.e. on a build that skipped the
// Goshawk and wrote priority on every other aircraft in the game. What is
// still reasoned rather than measured is only the in-game consequence (we
// have not flown a Chicane with the plugin loaded); the write-reachability is
// executed.
//
// ⚠ And the ONE claim that was wrong: the stock order on a mirrored pair is
// NOT "one pod empties, then the other". Under Blueprinter's live
// PrioritizeByPosition the two pods interleave with a peak running imbalance
// of 3 of 7 rounds, and the first round fired is a PORT round. See
// SalvoOrder.cs's header.
//
// No asset is cloned. Hardpoint.cs:97 does
// `Instantiate(weaponMount.prefab, transform)`, so the rockets on our aircraft
// are INSTANCES; writing `priority` on a component of an instantiated prefab
// cannot reach the shared WeaponMount asset, the shared rocket prefab, or any
// other airframe. Cloning the Lynchpin into our own mount - the owner's
// suggestion - would have meant owning its model, mass, damage profile and
// balance, and diverging from the base game the next time it is patched.

using System;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.SortWeapons))]
    internal static class AlternatingSalvoPatch
    {
        // Counters, logged once per spawn, so the owner's log says whether the
        // patch did anything rather than leaving it to be assumed.
        internal static int Applied;
        internal static int SkippedForeign;
        internal static int SkippedNotMirrored;

        private static bool Prefix(WeaponStation __instance, Aircraft aircraft)
        {
            try
            {
                // Nothing above the ShouldApply call below writes anything;
                // these are the reads needed to ASK it.
                if (aircraft == null) { return true; }
                var def = aircraft.definition;
                if (def == null) { return true; }

                var weapons = __instance.Weapons;
                if (weapons == null || weapons.Count < 2) return true;

                // Cargo stations are ordered by a different engine function
                // (GenerateCargoPriority) and are not a salvo. Leave them.
                if (__instance.Cargo) return true;

                int n = weapons.Count;
                var localX = new float[n];
                var posKey = new float[n];
                var tf = aircraft.transform;

                for (int i = 0; i < n; i++)
                {
                    var w = weapons[i];
                    if (w == null) return true;   // let the original strip nulls first.

                    // GUNS ARE DELIBERATELY OUT OF SCOPE. The owner asked for
                    // rockets ("fire back and forth between pods"), a gun pod
                    // contributes ONE Weapon per side rather than a list of
                    // rounds, and its firing path (Gun.Fire / the heat and
                    // magazine model) is not the LaunchMount index walk the
                    // rocket salvo uses. Reordering a two-gun station is an
                    // unverified behaviour change for no asked-for benefit, so
                    // the whole station is left to the engine.
                    if (w is Gun) return true;

                    var local = tf.InverseTransformPoint(w.transform.position);
                    localX[i] = local.x;

                    // *** CALL THE ENGINE'S OWN FUNCTION, do not reimplement it. ***
                    // PrioritizeByPosition is public, and - importantly - it is
                    // REPLACED WHOLESALE by Blueprinter's own
                    // WeaponStationPrioritizeByPositionPatch, unconditionally
                    // and for every aircraft in the game. The live formula is
                    // therefore Blueprinter's `x*(x-0.05) + |y| + |z|`, not the
                    // game's `|r_xz|^2 + 0.1*dot(r_hat, right)`. Calling the
                    // method means we order within a side by whatever is
                    // actually live and cannot drift from it.
                    posKey[i] = __instance.PrioritizeByPosition(w.transform, aircraft);
                }

                // ---------------- THE ONE DECISION, AND THE ONLY CALL THIS
                // FILE MAKES INTO SalvoOrder. The scoping guard is the first
                // statement inside it, the jsonKey comes from the parameter
                // the engine handed us, and `false` always carries a null
                // priority - so there is no path from a foreign aircraft to
                // the write below, and no second entry point that could skip
                // the guard. SalvoOrder.AppliesTo and SalvoOrder.Assign are
                // deliberately NOT called from here; G5-d fails the build if
                // they ever are.
                int[] priority;
                SalvoOrder.Decision why;
                if (!SalvoOrder.ShouldApply(def.jsonKey, localX, posKey,
                                            out priority, out why))
                {
                    // Not ours, or not a mirrored pair: single pod, centreline
                    // store, mixed per-side fit, or a side already shot off.
                    // Change nothing. The REASON comes back out of the same
                    // call rather than from a second predicate consulted here,
                    // because a second entry point is a second thing that
                    // could disagree with the guard.
                    if (why == SalvoOrder.Decision.NotOurAircraft) SkippedForeign++;
                    else SkippedNotMirrored++;
                    return true;
                }

                for (int i = 0; i < n; i++) weapons[i].priority = priority[i];
                Applied++;
                GoshawkPlugin.Log?.LogInfo(
                    $"[salvo] alternating order set on {n} rounds " +
                    $"({def.jsonKey}, station {__instance.Number})");
            }
            catch (Exception e)
            {
                // A throwing prefix would take the engine's sort down with it
                // and break weapon selection for the player. Swallow, log, and
                // fall through to the untouched original.
                GoshawkPlugin.Log?.LogWarning("[salvo] prefix failed, falling back " +
                                              "to the engine order: " + e);
            }
            return true;    // ALWAYS: the engine's own sort does the work.
        }
    }
}
