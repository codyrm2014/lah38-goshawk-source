using System;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE LOADOUT'S LATERAL STATE, READ AT THE INSTANT OF THE
    /// WORST DOWNWARD COLLECTIVE COMMAND. READ-ONLY, AND IT IS A FREE
    /// PASSENGER ON A LOG THAT WAS ALREADY GOING TO BE GENERATED. ***
    ///
    /// WHY IT EXISTS, AND WHAT IT IS **NOT**. The owner's words, carefully
    /// hedged by him and carried here with the hedge intact:
    ///     "it is not always that violent, and i should say that i have only
    ///      seen it that violent when they are asymetric, but that doesnt
    ///      necessarily prove it it doesnt happen on symetric loadouts. but it
    ///      is a possibility. but again its not always that violent even on
    ///      asymetric. so idk"
    ///
    /// ⚠⚠ THAT IS A **SEVERITY** CLAIM AND NOT A **TRIGGER** CLAIM, AND THE
    /// DISTINCTION IS THE ONLY REASON THIS FILE IS ALLOWED TO EXIST.
    /// Loadout asymmetry as a TRIGGER is DEAD and stays dead - D55c measured
    /// AI Goshawks as already symmetric off the owner's own log
    /// (`[LoadoutPatch] LAH38_Goshawk ... [0] = RocketPod1_single
    /// [1] = RocketPod1_single`, five times, no exception) and he departs on
    /// symmetric loadouts anyway. Nothing here re-promotes it. What is being
    /// measured is whether a lateral imbalance MODULATES the severity of a
    /// departure that happens regardless.
    ///
    /// ⚠ IT IS DELIBERATELY NOT AN INVESTIGATION. No sweep, no hypothesis
    /// test, no second instrument: the collective telemetry already captures
    /// peak downward command rate, bank, roll rate, airspeed and altitude at
    /// the departure, so attaching the lateral state to the SAME sample makes
    /// each logged departure carry its own symmetry figure beside its own
    /// severity. One sortie then answers it at no extra cost - if the
    /// high-rate departures all carry an imbalance and the mild ones do not he
    /// is right; if they are mixed it retires like the other candidates. The
    /// fix is still the collective command and the bound is still derived from
    /// the peak down-rate.
    ///
    /// ⚠ DEPENDENCY WORTH NAMING AND NOTHING MORE: if this survives the log,
    /// the mirrored-AI-loadout safeguard he has asked for separately -
    /// "id like them to be able to use any loadout as long as that loadout is
    /// a mirrored one" - stops being cosmetic and becomes a severity
    /// reduction. Nothing is built for that here.
    ///
    /// ⚠⚠ TWO FIGURES, AND THE CHEAP ONE IS ALSO THE PHYSICALLY CORRECT ONE.
    ///   * `ComX` is the rigidbody's own centre of mass expressed in body
    ///     axes, metres, starboard positive. It is ONE property read, it
    ///     cannot throw, and it is the actual moment arm a roll sees - a store
    ///     imbalance only matters to the physics through this number. If the
    ///     hypothesis is real, THIS is the column it will show up in.
    ///   * `PortStores`/`StbdStores` and `PortMass`/`StbdMass` are what the
    ///     owner can match against what he hung on the aircraft in the menu.
    ///     They are derived by walking `WeaponManager.hardpointSets`, taking
    ///     each set's RUNTIME `weaponMount` (null when the station is empty)
    ///     and attributing its mass evenly across that set's hardpoints by the
    ///     sign of each hardpoint's position IN THE AIRCRAFT'S OWN FRAME.
    ///
    /// ⚠⚠ THE SIDE IS DECIDED BY MEASURED POSITION, NEVER BY A NAME OR AN
    /// INDEX SUFFIX. That is this fix's hard-won rule ("the inline mounts go on
    /// geometry not on their names") and this fix's ("a gate that reads the slot
    /// INDEX instead of the polygon stayed green over a dark screen for five
    /// passes") arriving in the same place: `_L`/`_R` in a station name is a
    /// label, and `hardpointSets[0]`/`[1]` is an ordering. The transform's x
    /// in the aircraft's frame is the quantity that actually decides which
    /// side of the centreline the mass hangs on.
    ///
    /// ⚠ EVERY MEMBER READS. It writes nothing to any engine object - no
    /// ControlInputs field, no transform, no rigidbody, no material - and the
    /// whole body is inside a try/catch that returns a zeroed reading rather
    /// than propagating, so a defect here degrades to a boring log line and
    /// cannot reach the flight path. It is called from the sampler that is
    /// already running, so it adds no patch, no MonoBehaviour and no Update
    /// hook.
    /// </summary>
    internal struct LateralLoadout
    {
        public float ComX;          // m, starboard positive, body axes
        public float PortMass;      // kg of store mass left of the centreline
        public float StbdMass;      // kg right of it
        public float CentrelineMass; // kg ON the centreline
        public int PortStores;      // loaded hardpoints left of the centreline
        public int StbdStores;
        public int CentrelineStores;
        public bool Resolved;       // false => the walk could not run at all
        // ---- WHAT IS ON THE RAILS, NOT JUST HOW MUCH IT WEIGHS -----
        // Owner: "add the new telemetry as well so we can track who has what".
        // Built in the SAME walk that sums the mass, so the identity and the
        // kilograms cannot disagree -- "a value declared twice and compared
        // nowhere has bitten four times".
        public string MountsByStation;  // "L:RocketPod1_single|C:gun_12.7mm_pod"
        public string NoseMount;        // the forward-most CENTRELINE mount
        public int MountsNamed;         // how many loaded hardpoints resolved
        public int MountsUnnamed;       // ... and how many did not

        /// <summary>kg of lateral imbalance, starboard positive. The sign is
        /// kept because "which way" is half the claim.</summary>
        public float ImbalanceKg => StbdMass - PortMass;

        /// <summary>
        /// *** THE WHOLE STORE MASS, AND IT IS A PROPERTY SO THERE IS
        /// EXACTLY ONE EXPRESSION FOR IT. ***
        ///
        /// ⚠⚠ THIS IS A FIX FOR A REAL, SHIPPED BUG. Both `[roll-event]` emit
        /// sites computed `totalStoreKg` as `ld.PortMass + ld.StbdMass`, and
        /// `Read()` incremented `CentrelineStores` for a centreline hardpoint
        /// WITHOUT EVER ADDING ITS MASS. So from the moment this fix shipped two
        /// centreline stations, **a centreline store contributed 0 kg to
        /// `totalStoreKg` while still being counted in `loadedStations`** --
        /// two numbers on one line, from two traversals, disagreeing by
        /// construction. That is the whole explanation of the telemetry
        /// anomaly: "identical 254 kg, 2 stations vs 3 stations" were NOT
        /// identical loads. The 3-station aircraft carried the same 254 kg of
        /// pylon stores PLUS an unweighed nose store.
        /// </summary>
        public float TotalStoreKg => PortMass + StbdMass + CentrelineMass;

        public override string ToString()
        {
            if (!Resolved)
                return "comX=" + ComX.ToString("0.0000") + " lateral=UNRESOLVED"
                       + " (the hardpoint walk could not run - NOT the same thing as"
                       + " a symmetric aircraft)";
            return "comX=" + ComX.ToString("0.0000")
                   + " port=" + PortStores + "/" + PortMass.ToString("0") + "kg"
                   + " stbd=" + StbdStores + "/" + StbdMass.ToString("0") + "kg"
                   + " ctr=" + CentrelineStores + "/" + CentrelineMass.ToString("0") + "kg"
                   + " imbalance=" + ImbalanceKg.ToString("+0;-0;0") + "kg";
        }

        /// <summary>
        /// The identity block for the `[roll-event]` LOADOUT record.
        /// ⚠ NOTHING IS EMITTED FOR AN UNREADABLE MOUNT. No "unknown", no
        /// "null", no sentinel: this fix's `count delta 9` was a cannot-compare
        /// marker rendered as if it were a nine-store imbalance, and an
        /// unreadable mount is better reported as absent than as a plausible
        /// wrong name. The COUNT of unreadable ones is published instead, so
        /// absence is still visible.
        /// </summary>
        public string MountsBlock()
        {
            if (!Resolved) return "";
            string s = "";
            if (!string.IsNullOrEmpty(MountsByStation))
                s += " mounts=" + MountsByStation;
            if (!string.IsNullOrEmpty(NoseMount))
                s += " noseMount=" + NoseMount;
            if (MountsUnnamed > 0)
                s += " mountsUnreadable=" + MountsUnnamed;
            return s;
        }
    }

    internal static class AiCollectiveLoadout
    {
        /// <summary>
        /// Half-width of the band around the centreline inside which a
        /// hardpoint is counted as CENTRELINE rather than as one side.
        /// ⚠ NOT a tuning constant and not fitted to our aircraft: it is a
        /// classification tolerance on a measured position, and it is smaller
        /// than the narrowest lateral station spacing of any mount in the game
        /// by more than an order of magnitude (the narrowest measured
        /// side-by-side double, `AGM1_double_compact`, is 0.472 m wide, so its
        /// rounds sit ~0.118 m off its own axis). Anything inside 20 mm of the
        /// centreline is a fuselage station, not a wing station.
        /// </summary>
        internal const float CentrelineBandM = 0.020f;

        private static bool _broken;

        /// <summary>
        /// PURE apart from the engine reads. Returns a zeroed, UNRESOLVED
        /// reading rather than throwing, because an instrument that can take
        /// the aircraft down is worse than no instrument.
        /// </summary>
        internal static LateralLoadout Read(Aircraft ac)
        {
            var r = new LateralLoadout();
            if (_broken || ac == null) return r;
            var mounts = new System.Collections.Generic.List<string>();
            float noseZ = float.NegativeInfinity;
            try
            {
                var rb = ac.rb;
                // ⚠ `rb.centerOfMass` is already in the rigidbody's LOCAL
                // frame, which for this aircraft is the root's frame, so no
                // InverseTransform is needed and applying one would be wrong.
                if (rb != null) r.ComX = rb.centerOfMass.x;

                var wm = ac.weaponManager;
                if (wm == null || wm.hardpointSets == null) return r;
                var acT = ac.transform;
                if (acT == null) return r;

                for (int s = 0; s < wm.hardpointSets.Length; s++)
                {
                    var set = wm.hardpointSets[s];
                    if (set == null) continue;
                    var mount = set.weaponMount;      // RUNTIME mount; null = empty
                    if (mount == null) continue;
                    var hps = set.hardpoints;
                    if (hps == null || hps.Count == 0) continue;

                    // The set's mount mass is attributed EVENLY across the
                    // set's own hardpoints. ⚠ Stated because it is an
                    // assumption and not a reading: a HardpointSet is the unit
                    // the engine hangs ONE mount type on, and
                    // `HardpointSet.SpawnMounts` spawns that mount at EVERY
                    // hardpoint in the set, so the per-hardpoint share is the
                    // mount's own mass - not a fraction of it.
                    float perHp = mount.mass;
                    // ---- THE IDENTITY, FROM THIS SAME WALK ---------
                    // ⚠⚠ `mount.name` IS THE ASSET NAME and it is the one
                    // string that matches `Blender/build_goshawk.py`'s store
                    // tables, the fit report and the loadout dropdown. It is
                    // read from the SAME `mount` object whose `mass` is being
                    // summed one line above, so the kilograms and the name
                    // are one reading and cannot drift apart.
                    // ⚠ A NULL OR EMPTY NAME IS COUNTED, NOT NAMED. See
                    // LateralLoadout.MountsBlock().
                    string mname = null;
                    try { mname = mount.name; } catch { mname = null; }
                    bool named = !string.IsNullOrEmpty(mname);

                    for (int h = 0; h < hps.Count; h++)
                    {
                        var hp = hps[h];
                        if (hp == null || hp.transform == null) continue;
                        Vector3 local = acT.InverseTransformPoint(hp.transform.position);
                        float x = local.x;
                        // ⚠ SIDE BY MEASURED POSITION, never by name or index
                        // Unchanged.
                        string side;
                        if (x > CentrelineBandM)
                        { side = "R"; r.StbdStores++; r.StbdMass += perHp; }
                        else if (x < -CentrelineBandM)
                        { side = "L"; r.PortStores++; r.PortMass += perHp; }
                        else
                        {
                            // *** THE MASS IS ADDED HERE NOW. It never
                            // was, which is the shipped bug -- see
                            // LateralLoadout.TotalStoreKg. ***
                            side = "C";
                            r.CentrelineStores++;
                            r.CentrelineMass += perHp;
                        }
                        if (named)
                        {
                            r.MountsNamed++;
                            mounts.Add(side + ":" + mname);
                            // ⚠ THE NOSE STATION IS THE FORWARD-MOST LOADED
                            // CENTRELINE HARDPOINT, BY MEASURED z IN THE
                            // AIRCRAFT'S OWN FRAME (Unity +z is nose). Not by
                            // name, not by set index: this aircraft has TWO
                            // centreline stations and the one the owner cares
                            // about is the chin turret, which is the forward
                            // one. If a third ever appears this still answers.
                            if (side == "C" && local.z > noseZ)
                            { noseZ = local.z; r.NoseMount = mname; }
                        }
                        else r.MountsUnnamed++;
                    }
                }
                r.MountsByStation = mounts.Count > 0
                    ? string.Join("|", mounts.ToArray()) : null;
                r.Resolved = true;
                return r;
            }
            catch (Exception e)
            {
                _broken = true;
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(
                        "[ai-collective-telemetry] the LATERAL LOADOUT read threw and has "
                        + "LATCHED OFF for the rest of this session. The collective clamp and "
                        + "the rest of the telemetry are unaffected - nothing in this file "
                        + "writes to anything: " + e);
                return r;
            }
        }
    }
}
