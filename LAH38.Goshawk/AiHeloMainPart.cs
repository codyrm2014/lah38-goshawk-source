using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE AI-CREWED TAKEOFF SHIM, AND IT IS A SHIM - SAID PLAINLY. ***
    ///
    /// THE DEFECT, as the owner flew it 2026-11-28:
    ///     "ok so no AI leaving the pad, i heard engine start up sound this
    ///      time but they didnt leave"
    ///     "rotors arents pinning either which they should be if the engine is
    ///      on"
    ///     "works on mine tho so idk whats going on"
    ///
    /// THE MECHANISM, from the engine's own IL (`AIHeloTakeoffState.EnterState`,
    /// IL 0x0046 and 0x0062):
    ///
    ///     mainPart = aircraft.gameObject.GetComponent&lt;UnitPart&gt;();
    ///     mainPart.onApplyDamage += Takeoff_OnTakeDamage;   // NO GUARD
    ///
    /// **MEASURED on the built artifact: the LAH-38's root GameObject carries
    /// NO `UnitPart`-derived component at all** (14 components, none of them a
    /// part). Both shipped helicopters carry an `AeroPart` on their root -
    /// `AttackHelo1` mass 2000, `UtilityHelo1` mass 1200 - because **their root
    /// IS the fuselage**. Ours is an empty container with `fuselage` as a child.
    /// So `GetComponent&lt;UnitPart&gt;()` returns null on our root and the next
    /// instruction throws.
    ///
    /// WHY THAT GROUNDS THE ROTORS RATHER THAN JUST THE TAKEOFF: the throw
    /// happens inside `Pilot_OnInitialize`, which is a subscriber to the
    /// `aircraft.onInitialize` **MULTICAST** delegate. A handler that throws
    /// cancels every handler after it, and `RotorShaft_OnSpawnedInPosition` -
    /// the ONLY writer of `unfolded = true` - is in that list.
    /// `RotorShaft.FixedUpdate` then runs
    /// `if (disengaged || !unfolded) torqueFromEngine = 0f` on EVERY TICK, at
    /// EVERY collective setting. Engine audible, rotors static, indefinitely.
    /// It is this fix's mechanism returning through a different thrower.
    ///
    /// WHY IT IS PERFECTLY ASYMMETRIC, which is why "works on mine" was true:
    ///   * `SetStartingAiState` runs only when `player == null`, so a HUMAN
    ///     pilot never executes `EnterState` at all;
    ///   * an AIRBORNE spawn is routed to `AIHeloCombatState` instead, and
    ///     `RotorShaft` separately hands an airborne spawn a PRE-SPUN rotor
    ///     (`unfolded = true; startupProgress = 1f`).
    ///   ⇒ player fine, AI airborne fine, AI on the ground dead.
    ///   ⚠⚠ AND THEREFORE "an airborne AI hovers, so the driveline is
    ///   exonerated" IS FALSE - it was argued on this project and it is wrong.
    ///   The airborne test and the pre-spun-rotor test are the SAME PREDICATE
    ///   character-for-character, so the flip moves both at once.
    ///
    /// ===================================================================
    /// ⚠⚠⚠ THIS IS A COMPATIBILITY SHIM FOR AN ENGINE INVARIANT OUR AIRFRAME
    /// VIOLATES. IT IS **NOT** A FIX TO THE AIRCRAFT.
    /// ===================================================================
    /// The invariant is "an Aircraft's root GameObject carries its main
    /// `UnitPart`", and THREE engine AI states depend on it unguarded -
    /// `AIHeloTakeoffState`, `AIPilotTakeoffState` and `AIPilotTaxiState`
    /// (census of every `UnitPart` component lookup in the whole assembly).
    /// Each one will bite as it is first exercised. Long-term the owner is
    /// better served by the STRUCTURAL fix - making the root carry the
    /// fuselage, as both shipped helicopters do - which is a geometry-side
    /// change and is deferred as a larger follow-up because it touches the
    /// authored prefab, not just code.
    ///
    /// WHY THE AUTHORING FIX WAS REFUSED THIS PASS - MEASURED, NOT ASSUMED:
    /// `UnitPart.Awake` derives a part's PARENT PART from
    /// `xform.parent.GetComponent&lt;UnitPart&gt;()` - the **TRANSFORM** parent,
    /// not the authored Part table. `fuselage` is a DIRECT transform child of
    /// our root with mass 510. So the instant the root acquires ANY
    /// `UnitPart`-derived component, `fuselage.attachInfo` becomes non-null,
    /// and with a non-zero mass it clears all three of `AeroPart.CreateRB`'s
    /// early-outs ⇒ `SetParent(null)` ⇒ **`fuselage` DETACHES before
    /// `Unit.onInitialize` fires**, destroying the second of this fix's only two
    /// detach-safe stations. SECOND, INDEPENDENT KILL: `CreateRB`'s early-out
    /// branch ends with `rb.mass = mass` where `rb == parentUnit.rb`, so
    /// `fuselage` is today what sets the AIRCRAFT's rigidbody mass; a root part
    /// with mass 0 would leave the aircraft MASSLESS. Vanilla is immune only
    /// because its root IS the fuselage - confirmed by walking the live
    /// `UnitPart`/`fuselage` reference chain at runtime, not by reading the
    /// decompile alone.
    ///
    /// ⚠ THE COST OF SHIPPING IT HERE, STATED: THIS FIX lives in the PLUGIN
    /// DLL, not the `.nobp`. Anyone who installs only the aircraft package gets
    /// a parked AI. The deploy step already treats a missing plugin
    /// assembly as FATAL, and G10 now asserts this patch is inside the one that
    /// shipped.
    ///
    /// WHY A TRANSPILER AND NOT A PREFIX: a prefix that returned false would
    /// have to RE-IMPLEMENT `EnterState`, which is a line-by-line translation
    /// of decompiled game code, which this project's decompilation policy
    /// forbids outright. This
    /// replaces ONE call instruction's operand and runs the engine's own body.
    ///
    /// WHY IT IS SAFE FOR EVERY OTHER AIRCRAFT IN THE GAME, and this is a
    /// STRONGER scope than the project's usual `jsonKey` compare:
    /// `ResolveMainPart` returns `go.GetComponent&lt;UnitPart&gt;()` whenever that
    /// is non-null, so for any aircraft that satisfies the engine's invariant -
    /// including both shipped helicopters - the patched method is
    /// behaviourally IDENTICAL to the unpatched one. A name compare could go
    /// stale; this cannot, because the fallback branch is unreachable on a
    /// conformant airframe.
    /// </summary>
    internal static class AiHeloMainPart
    {
        /// <summary>How many times the fallback has fired, so the log says it
        /// WORKED rather than leaving it to be inferred. ⚠ Inference is how
        /// this project told the owner a feature was live for six
        /// milestones.</summary>
        internal static int FallbackHits;

        private static bool _loggedFallback;

        /// <summary>
        /// The replacement for `aircraft.gameObject.GetComponent&lt;UnitPart&gt;()`.
        ///
        /// ⚠ ORDER IS LOAD-BEARING. The root lookup comes FIRST and is the exact
        /// call the engine makes, so a conformant aircraft never reaches the
        /// rest of this method.
        /// </summary>
        internal static UnitPart ResolveMainPart(GameObject go)
        {
            if (go == null) return null;

            // 1. THE ENGINE'S OWN QUESTION, UNCHANGED. Vanilla answers here.
            var onRoot = go.GetComponent<UnitPart>();
            if (onRoot != null) return onRoot;

            // 2. OUR AIRFRAME. The hull part is `fuselage`, a direct child of
            //    the container root, and it is DETACH-SAFE: it is the only Part
            //    row with Parent = null, so `UnitPart.CreateAttachInfo` leaves
            //    its `attachInfo` null and `AeroPart.CreateRB` early-outs
            //    instead of reparenting it. It is therefore still a
            //    descendant of the root when this runs, which is exactly the
            //    property the `chin` lookup did NOT have.
            //    includeInactive: true on purpose - a detached part is no
            //    longer a child at all, so this cannot resurrect one, and the
            //    `false` overload would additionally depend on
            //    `activeInHierarchy` AT THIS INSTANT, which is the runtime
            //    property that made undecidable from a file.
            var inSubtree = go.GetComponentInChildren<UnitPart>(true);
            if (inSubtree != null) return Report(inSubtree);

            // 3. LAST RESORT, AND IT IS HIERARCHY-INDEPENDENT. `partLookup` is
            //    filled by `UnitPart.Awake` and survives any reparent, so it
            //    answers even for a part the engine has already detached.
            var unit = go.GetComponent<Unit>();
            if (unit != null && unit.partLookup != null)
            {
                for (int i = 0; i < unit.partLookup.Count; i++)
                    if (unit.partLookup[i] != null)
                        return Report(unit.partLookup[i]);
            }
            return null;
        }

        private static UnitPart Report(UnitPart part)
        {
            FallbackHits++;
            if (!_loggedFallback && GoshawkPlugin.Log != null)
            {
                _loggedFallback = true;
                GoshawkPlugin.Log.LogInfo(
                    "[ai-mainpart] AIHeloTakeoffState.EnterState asked this "
                    + "aircraft's ROOT for a UnitPart and the root has none - "
                    + "this airframe's root is a container, not the fuselage. "
                    + "Resolved to `" + part.gameObject.name + "` instead, so "
                    + "the state enters without an NRE and "
                    + "RotorShaft_OnSpawnedInPosition still runs. Without this "
                    + "the AI parks on the pad with the engine audible and the "
                    + "rotors static.");
            }
            return part;
        }

        /// <summary>
        /// Resolved once, loudly, so a renamed engine method is an ERROR line
        /// and not a silently absent feature.
        /// </summary>
        internal static MethodInfo EngineGetComponentUnitPart()
        {
            return AccessTools.Method(typeof(GameObject), "GetComponent",
                                      new Type[0], new[] { typeof(UnitPart) });
        }

        /// <summary>
        /// *** C2. THE TRANSPILER'S DECISION, AND IT FAILS CLOSED. ***
        ///
        /// THE DEFECT THIS REPLACES, found by an internal audit: the
        /// previous body rewrote EVERY matching call site, recorded
        /// the count, `LogError`d when it was not 1, and then **returned the
        /// mutated sequence anyway**. A `LogError` is not a guard, and this
        /// project has already shipped a feature dead for a whole milestone
        /// behind a log line nobody read (`Plugin.cs` legend fix).
        ///
        /// WHY THAT MATTERS *HERE* AND NOT ON OUR OTHER PATCHES: this is the
        /// project's ONLY patch that is not name-scoped, and
        /// `AIHeloTakeoffState.EnterState` runs for EVERY AI-crewed helicopter
        /// in the game. `CodeInstruction.Calls(target)` matches on the METHOD,
        /// not on the RECEIVER. So a future Nuclear Option revision adding a
        /// second `GameObject.GetComponent&lt;UnitPart&gt;()` in that method
        /// against a DIFFERENT GameObject - a wingman, a target, a cargo unit -
        /// gets that site rewritten too. `ResolveMainPart` step 3 then returns
        /// `unit.partLookup[0]`: an arbitrary part of an arbitrary vanilla
        /// unit, to which the engine's very next instruction subscribes a
        /// damage handler. We fail toward parking OUR AI on the pad - loud,
        /// local, and already printed by two separate self-tests - rather than
        /// toward mis-aiming a subscription inside somebody else's aircraft.
        ///
        /// ⚠⚠ AND THE REASON THIS IS NOT THE THREE-LINE FIX THE AUDIT PRICED.
        /// The audit's `if (hits != 1) return instructions;` is NOT SUFFICIENT,
        /// and nothing in the audit could have seen it. `new List&lt;CodeInstruction&gt;(
        /// instructions)` copies REFERENCES: `list[i]` and the caller's
        /// `instructions[i]` are the SAME `CodeInstruction` OBJECT. The old
        /// loop mutated `.opcode`/`.operand` in place BEFORE the count was
        /// known, so returning `instructions` on the refusal path would have
        /// handed back the ALREADY-REWRITTEN IL and the refusal would have been
        /// cosmetic. **Count first, mutate second** - on the refusal path not a
        /// single instruction is ever touched, which is the property the
        /// offline control in an isolated unit test asserts instruction-by-
        /// instruction rather than by reference identity alone.
        ///
        /// Pure by construction: no `GoshawkPlugin.Log`, no Harmony state, no
        /// Unity object. That is what lets the shipping assembly's own copy of
        /// this decision be exercised offline against a SYNTHETIC two-call-site
        /// body, which is the only way the `hits == 2` branch is observable at
        /// all - the engine has exactly one site today, so a control that
        /// waited for a game patch would never fire.
        /// </summary>
        /// <param name="instructions">The engine's own IL, as Harmony hands it
        /// over.</param>
        /// <param name="sitesFound">How many call sites MATCHED. Note this is
        /// "found", not "rewritten": on the refusal path it is 0 or >= 2 and
        /// NOTHING was rewritten.</param>
        /// <param name="refused">True when the patch declined and the caller is
        /// being handed the engine's own unmodified sequence back.</param>
        /// <returns>The rewritten list when EXACTLY ONE site matched;
        /// otherwise the <paramref name="instructions"/> reference itself,
        /// with every instruction untouched.</returns>
        internal static IEnumerable<CodeInstruction> RewriteOrRefuse(
            IEnumerable<CodeInstruction> instructions,
            MethodInfo target, MethodInfo shim,
            out int sitesFound, out bool refused)
        {
            if (instructions == null)
            {
                sitesFound = 0;
                refused = true;
                return instructions;
            }

            var list = new List<CodeInstruction>(instructions);

            // PASS 1 - COUNT ONLY. Not one byte of IL is modified here, which
            // is the whole point: the refusal path must be able to hand back
            // the caller's own objects unharmed.
            var sites = new List<int>();
            if (target != null && shim != null)
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i] != null && list[i].Calls(target)) sites.Add(i);
            }
            sitesFound = sites.Count;

            if (sitesFound != 1)
            {
                refused = true;
                return instructions;
            }

            // PASS 2 - REWRITE, now that the count is known good. Stack shape
            // is identical: both pop one GameObject and push one UnitPart, so
            // no other instruction moves.
            refused = false;
            list[sites[0]].opcode = OpCodes.Call;
            list[sites[0]].operand = shim;
            return list;
        }
    }

    [HarmonyPatch(typeof(AIHeloTakeoffState), "EnterState")]
    internal static class AiHeloMainPartPatch
    {
        /// <summary>
        /// ⚠ EXACTLY ONE call site is expected, and the count is ASSERTED.
        /// A transpiler that matches nothing returns the method unchanged and
        /// Harmony reports success - which is indistinguishable from a working
        /// patch unless somebody counts. `LeaveState` also dereferences
        /// `mainPart`, but it READS the field this method WRITES, so fixing the
        /// single assignment fixes both; that is why only one method is
        /// patched, and a standalone runtime probe carries the cross-method
        /// provenance that proves it.
        /// </summary>
        internal static int Replacements;

        /// <summary>
        /// ⚠ C2. TRUE when the transpiler DECLINED and handed the engine
        /// its own IL back untouched. Published separately from
        /// <see cref="Replacements"/> because "0 or 2 sites were found" and
        /// "the rewrite was applied" are different claims, and the self-test
        /// must be able to say which happened without inferring it from a
        /// count.
        /// </summary>
        internal static bool Refused;

        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var target = AiHeloMainPart.EngineGetComponentUnitPart();
            var shim = AccessTools.Method(typeof(AiHeloMainPart),
                                          nameof(AiHeloMainPart.ResolveMainPart));

            // ⚠⚠ THE DECISION LIVES IN `AiHeloMainPart.RewriteOrRefuse` AND
            // NOT HERE, ON PURPOSE. Read its summary for why it fails CLOSED
            // and why a `hits != 1` early return on the old in-place loop would
            // have been cosmetic. It is a pure function so the SHIPPING
            // assembly's own copy can be driven offline with a synthetic
            // two-call-site body in an isolated unit test - which is the
            // only way this branch is observable while the engine has
            // exactly one site.
            var result = AiHeloMainPart.RewriteOrRefuse(
                instructions, target, shim, out int hits, out bool refused);

            Replacements = refused ? 0 : hits;
            Refused = refused;

            if (GoshawkPlugin.Log != null)
            {
                if (!refused)
                    GoshawkPlugin.Log.LogInfo(
                        "Harmony       : ai-mainpart transpiler rewrote 1 "
                        + "`gameObject.GetComponent<UnitPart>()` call site in "
                        + "AIHeloTakeoffState.EnterState (identity for any "
                        + "aircraft whose root DOES carry a part, so both "
                        + "shipped helicopters are unaffected)");
                else
                    GoshawkPlugin.Log.LogError(
                        "Harmony       : *** ai-mainpart transpiler found "
                        + hits + " `gameObject.GetComponent<UnitPart>()` call "
                        + "site(s) in AIHeloTakeoffState.EnterState, EXPECTED "
                        + "EXACTLY 1, so THE PATCH DECLINED: the engine's own "
                        + "IL was returned UNMODIFIED and NOTHING was "
                        + "rewritten. AI-crewed Goshawks will PARK ON THE PAD "
                        + "with the engine audible and the rotors static. "
                        + "THIS IS THE DELIBERATE FAILURE DIRECTION - "
                        + "rewriting an unknown second call site would aim a "
                        + "damage-handler subscription at an arbitrary part of "
                        + "an arbitrary VANILLA unit, and parking our own AI is "
                        + "the cheaper harm. target="
                        + (target == null ? "UNRESOLVED" : target.ToString())
                        + " shim="
                        + (shim == null ? "UNRESOLVED" : shim.ToString())
                        + " - do not report AI takeoff as working. ***");
            }
            return result;
        }
    }
}
