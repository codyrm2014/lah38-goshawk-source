// RollCoupleFleetTelemetry.cs - the Unity/BepInEx
// bridge for the roll-couple PER-AIRCRAFT fleet logger.
//
// Contains NO arithmetic and NO decision logic - that all lives in
// RollCoupleTelemetryModel.cs, which executes outside the game and is gated by
// a standalone unit test. This file does four things and nothing
// else:
//   1. find EVERY helicopter in the scene - ours AND vanilla AI - every tick
//   2. read public engine accessors into the model's plain-number inputs
//   3. step the pure state machine and log any event it reports
//   4. periodically rewrite one CSV with the current state of every tracked
//      aircraft
//
// ============================================================================
// ⚠⚠ THIS IS PASS 1 OF THE ROLL-COUPLE FLEET TELEMETRY LOGGER, AND
// PASS 1 IS A LOGGER, NOT A FIX.
// ============================================================================
// Docket section 6, verbatim: "Pass 1 changes nothing about how anything
// flies. It cannot affect the owner's handling because it alters no flight
// code." This file INSTALLS NO HARMONY PATCH, WRITES NO ENGINE FIELD, CALLS NO
// SETTER ON ANY AIRCRAFT, and TOUCHES NO FLIGHT-MODEL OR AI-BEHAVIOUR CODE. It
// reads public members of the engine's own types and writes one file of its
// own. Every member it reads is already read the same way, read-only,
// elsewhere in this plugin:
//   Aircraft.GetControlsFilter() / HeloControlsFilter   TelemetryOverlay.cs
//   Unit.partLookup / UnitPart.mass                     TelemetryOverlay.cs
//   Aircraft.speed / Aircraft.radarAlt / Unit.rb         DescentRollInstrument.cs
//   Unit.disabled                                        public engine field
//
// ============================================================================
// WHY NO HARMONY PATCH, UNLIKE DescentRollInstrument
// ============================================================================
// DescentRollInstrument reaches its data from inside the AI attack path via a
// Harmony postfix, because it needs the AI's live command terms (which are
// private, reflected, and scoped to the Goshawk). This instrument needs none
// of that - every field below is PUBLIC and identical in shape on any
// aircraft - so it is a plain polling MonoBehaviour,
// UnityEngine.Object.FindObjectsOfType<Aircraft>() every SampleIntervalSec.
// That means ⚠ ZERO new Harmony patch entries, so `ExpectedPatchCount` and
// `ExpectedPatchEntryCount` in Plugin.cs are UNTOUCHED by this file.
//
// ============================================================================
// COMPILED OUT OF RELEASE, LIKE EVERYTHING ELSE DEV-TELEMETRY
// ============================================================================
// This whole file is inside #if GOSHAWK_TELEMETRY, same mechanism as
// TelemetryOverlay.cs (see TELEMETRY_OVERLAY_SPEC.md section 7). It is
// instrumentation built for the owner's 3-group flight experiment
// (docket section 4) and has no business in a public build. ⚠ This means
// `DEV_BUILD_INSTALLED` stays EXPECTED-RED while this pass is in use, exactly
// as the dispatch says: do not flip it now, that would remove the very
// logger this pass exists to add. Revisit before any --release/ship build.
#if GOSHAWK_TELEMETRY

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace LAH38.Goshawk
{
    /// <summary>Added to the plugin's own GameObject by GoshawkPlugin.Awake,
    /// dev builds only - see TelemetryOverlay for the sibling pattern.</summary>
    public class RollCoupleFleetTelemetry : MonoBehaviour
    {
        internal const string LogTag = "[roll-couple-fleet]";

        private const float SampleIntervalSec = 0.25f;
        private const float RouteSampleIntervalSec = 3f;
        private const int MaxRoutePoints = 400;
        private const float FlushIntervalSec = 10f;
        private const int MaxTracked = 128;

        private sealed class Rec
        {
            public int Id;
            public string JsonKey = "?";
            public bool IsOurs;
            public float FirstSeen, LastSeen;
            public Vector3 Spawn;
            public readonly List<Vector3> Route = new List<Vector3>();
            public float LastRouteSampleT = -999f;
            public float RouteLengthM;
            public bool MassComputed;
            public float PortKg, StbdKg, AsymmetrySignedKg;
            public readonly RollCoupleTelemetryModel.DepartureTracker Tracker =
                new RollCoupleTelemetryModel.DepartureTracker();
        }

        private readonly Dictionary<int, Rec> _tracked = new Dictionary<int, Rec>();
        private float _lastSample = -999f;
        private float _lastFlush = -999f;
        private bool _broken;
        private bool _bannerDone;
        private string _csvPath;

        private void Update()
        {
            if (_broken) return;
            try { Tick(); }
            catch (Exception e)
            {
                _broken = true;
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(LogTag + " the fleet logger threw and has "
                        + "LATCHED OFF for the rest of this session. It writes to no engine "
                        + "object - only its own CSV file under this plugin's folder - so "
                        + "nothing else is affected: " + e);
            }
        }

        private void Tick()
        {
            float now = Time.timeSinceLevelLoad;
            if (!_bannerDone)
            {
                _bannerDone = true;
                EnsurePath();
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogInfo(LogTag + " ARMED (pass 1 of the roll-couple "
                        + "telemetry logger - a LOGGER, not a fix; it alters no flight code). Per-helicopter "
                        + "mass asymmetry, spawn/route, departed/recovered/hit-ground, and bank+"
                        + "speed at departure onset - OURS AND EVERY VANILLA AI HELICOPTER. "
                        + "READ-ONLY: no Harmony patch, writes to no engine object. "
                        + "CSV: " + (_csvPath ?? "UNAVAILABLE - see the warning above"));
            }
            if (now - _lastSample < SampleIntervalSec) return;
            _lastSample = now;

            Aircraft[] all = UnityEngine.Object.FindObjectsOfType<Aircraft>();
            for (int i = 0; i < all.Length; i++)
            {
                Aircraft ac = all[i];
                if (ac == null) continue;

                // Helicopters only - the SAME public type check TelemetryOverlay
                // already uses (`cf as HeloControlsFilter`), read-only.
                ControlsFilter cf = null;
                try { cf = ac.GetControlsFilter(); } catch (Exception) { }
                if (!(cf is HeloControlsFilter)) continue;

                SampleOne(ac, now);
            }

            if (now - _lastFlush >= FlushIntervalSec)
            {
                _lastFlush = now;
                Flush();
            }
        }

        private void SampleOne(Aircraft ac, float now)
        {
            int id = ac.GetInstanceID();
            Rec r;
            if (!_tracked.TryGetValue(id, out r))
            {
                if (_tracked.Count >= MaxTracked) return;   // capped; see MaxTracked
                r = new Rec { Id = id, FirstSeen = now, Spawn = ac.transform.position };
                r.JsonKey = ac.definition != null ? ac.definition.jsonKey : "?";
                r.IsOurs = string.Equals(r.JsonKey, SalvoOrder.GoshawkJsonKey, StringComparison.Ordinal);
                _tracked[id] = r;
            }
            r.LastSeen = now;

            // ---- mass per side, once per aircraft -------------------------
            if (!r.MassComputed)
            {
                ComputeMass(ac, r);
                r.MassComputed = true;
            }

            // ---- route: spawn point already captured above; sparse samples,
            // capped, so a long mission cannot grow this without bound -------
            if (now - r.LastRouteSampleT >= RouteSampleIntervalSec && r.Route.Count < MaxRoutePoints)
            {
                Vector3 pos = ac.transform.position;
                if (r.Route.Count > 0)
                    r.RouteLengthM += Vector3.Distance(r.Route[r.Route.Count - 1], pos);
                r.Route.Add(pos);
                r.LastRouteSampleT = now;
            }

            // ---- departed / recovered / hit ground -------------------------
            float bankDeg = Vector3.Angle(ac.transform.up, Vector3.up);
            float speed = ac.speed;
            float radarAlt = ac.radarAlt;
            float vs = ac.rb != null ? ac.rb.velocity.y : 0f;
            bool disabled = ac.disabled;

            bool departedNow, recoveredNow, hitGroundNow;
            RollCoupleTelemetryModel.Step(r.Tracker, bankDeg, speed, radarAlt, vs, disabled, now,
                                          out departedNow, out recoveredNow, out hitGroundNow);

            if (GoshawkPlugin.Log == null) return;
            if (departedNow)
                GoshawkPlugin.Log.LogInfo(LogTag + " DEPARTED ac=" + id + " jsonKey=" + r.JsonKey
                    + " ours=" + r.IsOurs + " n=" + r.Tracker.DepartureCount
                    + " bankDeg=" + bankDeg.ToString("0.0") + " speedMs=" + speed.ToString("0.0")
                    + " radarAlt=" + radarAlt.ToString("0.0") + " t=" + now.ToString("0.0"));
            if (recoveredNow)
                GoshawkPlugin.Log.LogInfo(LogTag + " RECOVERED ac=" + id + " jsonKey=" + r.JsonKey
                    + " ours=" + r.IsOurs + " t=" + now.ToString("0.0"));
            if (hitGroundNow)
                GoshawkPlugin.Log.LogInfo(LogTag + " HIT-GROUND(inferred) ac=" + id
                    + " jsonKey=" + r.JsonKey + " ours=" + r.IsOurs
                    + " radarAltAtDisable=" + radarAlt.ToString("0.0")
                    + " vsAtDisable=" + vs.ToString("0.0") + " t=" + now.ToString("0.0"));
            else if (disabled && r.Tracker.Disabled && !r.Tracker.HitGroundInferred
                     && Mathf.Approximately(r.Tracker.EndTimeSec, now))
                GoshawkPlugin.Log.LogInfo(LogTag + " DISABLED(not inferred ground impact) ac=" + id
                    + " jsonKey=" + r.JsonKey + " radarAltAtDisable=" + radarAlt.ToString("0.0")
                    + " vsAtDisable=" + vs.ToString("0.0") + " t=" + now.ToString("0.0"));
        }

        /// <summary>Mass per side, read from the engine's own part list - the
        /// SAME public members TelemetryOverlay's probe already reads
        /// (`Unit.partLookup`, `UnitPart.mass`), so this needs no reflection
        /// and no new API surface on the engine. Computed once per aircraft:
        /// loadout mass does not change mid-sortie for the purpose this pass
        /// serves (comparing the three spawned groups), and recomputing every
        /// tick would buy nothing but cost.</summary>
        private void ComputeMass(Aircraft ac, Rec r)
        {
            try
            {
                List<UnitPart> parts = ac.partLookup;
                if (parts == null) return;
                var list = new List<RollCoupleTelemetryModel.PartMass>(parts.Count);
                Transform acT = ac.transform;
                for (int i = 0; i < parts.Count; i++)
                {
                    UnitPart p = parts[i];
                    if (p == null || !(p.mass > 0f)) continue;
                    float x = acT.InverseTransformPoint(p.transform.position).x;
                    list.Add(new RollCoupleTelemetryModel.PartMass { Mass = p.mass, LocalX = x });
                }
                RollCoupleTelemetryModel.MassSplit split = RollCoupleTelemetryModel.ComputeMassSplit(list);
                r.PortKg = split.PortKg;
                r.StbdKg = split.StbdKg;
                r.AsymmetrySignedKg = split.AsymmetrySignedKg;
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(LogTag + " mass split failed for ac="
                        + ac.GetInstanceID() + ": " + e.Message);
            }
        }

        private void EnsurePath()
        {
            try
            {
                string asmDir = Path.GetDirectoryName(typeof(GoshawkPlugin).Assembly.Location);
                string dir = Path.Combine(string.IsNullOrEmpty(asmDir) ? "." : asmDir,
                                          "goshawk-telemetry");
                Directory.CreateDirectory(dir);
                _csvPath = Path.Combine(dir, "d97-roll-couple-fleet.csv");
            }
            catch (Exception e)
            {
                _csvPath = null;
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(LogTag + " could not resolve a CSV path under "
                        + "the plugin folder; flushes will be skipped: " + e.Message);
            }
        }

        /// <summary>Rewrites the WHOLE CSV every flush, so the file on disk
        /// always holds the complete current picture of every tracked
        /// aircraft rather than an append log that a crash could leave half
        /// written. Low rate (every FlushIntervalSec) and off the render
        /// path entirely - this is not the per-frame OnGUI draw the spec's
        /// "no disk writes" rule (TELEMETRY_OVERLAY_SPEC.md section 5) was
        /// written against.</summary>
        private void Flush()
        {
            if (string.IsNullOrEmpty(_csvPath)) return;
            try
            {
                var sb = new StringBuilder();
                sb.Append(RollCoupleTelemetryModel.CsvHeader).Append('\n');
                foreach (KeyValuePair<int, Rec> kv in _tracked)
                {
                    Rec r = kv.Value;
                    var snap = new RollCoupleTelemetryModel.FleetRecordSnapshot
                    {
                        AircraftId = r.Id,
                        JsonKey = r.JsonKey,
                        IsOurs = r.IsOurs,
                        FirstSeenSec = r.FirstSeen,
                        LastSeenSec = r.LastSeen,
                        SpawnX = r.Spawn.x, SpawnY = r.Spawn.y, SpawnZ = r.Spawn.z,
                        RoutePoints = r.Route.Count,
                        RouteLengthM = r.RouteLengthM,
                        PortKg = r.PortKg, StbdKg = r.StbdKg,
                        AsymmetrySignedKg = r.AsymmetrySignedKg,
                        EverDeparted = r.Tracker.EverDeparted,
                        DepartureCount = r.Tracker.DepartureCount,
                        EverRecovered = r.Tracker.EverRecovered,
                        Disabled = r.Tracker.Disabled,
                        HitGroundInferred = r.Tracker.HitGroundInferred,
                        OnsetSpeedMs = r.Tracker.OnsetSpeedMs,
                        OnsetBankDeg = r.Tracker.OnsetBankDeg,
                        OnsetRadarAltM = r.Tracker.OnsetRadarAltM,
                        OnsetTimeSec = r.Tracker.OnsetTimeSec,
                        EndTimeSec = r.Tracker.EndTimeSec,
                        EndRadarAltM = r.Tracker.EndRadarAltM,
                        EndVsMs = r.Tracker.EndVsMs,
                    };
                    sb.Append(RollCoupleTelemetryModel.FormatCsvRow(snap)).Append('\n');
                }
                File.WriteAllText(_csvPath, sb.ToString());
            }
            catch (Exception e)
            {
                if (GoshawkPlugin.Log != null)
                    GoshawkPlugin.Log.LogWarning(LogTag + " CSV flush failed: " + e.Message);
            }
        }

        private void OnApplicationQuit()
        {
            if (!_broken) Flush();
        }
    }
}
#endif
