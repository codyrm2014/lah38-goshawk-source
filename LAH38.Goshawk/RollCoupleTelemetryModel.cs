// RollCoupleTelemetryModel.cs - the per-aircraft fleet telemetry logger, pass 1.
//
// *** PASS 1 IS A LOGGER, NOT A FIX. THIS FILE WRITES TO NOTHING. ***
//
// The deliverable for pass 1:
//   "Pass 1 changes nothing about how anything flies. It cannot affect the
//    owner's handling because it alters no flight code. Per aircraft, log:
//      - store mass per side and the signed asymmetry between them
//      - spawn point and the route actually flown
//      - departed? recovered? hit ground?
//      - airspeed and bank angle at departure onset
//      - the same fields for every vanilla AI helicopter in the mission,
//        for the baseline"
//
// Same discipline as TelemetryModel.cs: this file imports nothing but System,
// System.Collections.Generic, System.Globalization and System.Text, so every
// rule in it executes on a plain .NET runtime with no Unity, no BepInEx and no
// game install. A standalone unit test compiles these exact bytes.
// RollCoupleFleetTelemetry.cs is the Unity bridge and contains no arithmetic
// and no decision logic - it only resolves engine state and hands numbers in.
//
// ============================================================================
// WHY THE DEPARTURE/RECOVERY CRITERION IS A BANK-ANGLE THRESHOLD, NOT A
// REPRODUCTION OF DescentRollInstrument'S ROLL-PID SATURATION DETECTOR
// ============================================================================
// DescentRollInstrument already has a precise, engine-derived departure
// detector (the roll command's pre-clamp magnitude crossing 1.0), but it is
// built on reflected PRIVATE fields of the Goshawk's own AI attack path and is
// deliberately scoped to the Goshawk only (the baseline still needs
// EVERY vanilla AI helicopter logged separately). There is no PID to reflect on
// a vanilla airframe from outside its own assembly in the same way, and this
// pass's hard constraint is zero flight-model/AI-behaviour code - so this
// instrument reads
// only what is PUBLIC and IDENTICAL on every aircraft in the game: its own
// attitude, read off the Rigidbody/Transform the engine already maintains.
//
// The threshold is therefore a DELIBERATELY SIMPLE, NAMED, DOCUMENTED proxy
// for "entered an uncommanded roll-couple departure" - not a claim that it
// reproduces the AI's own saturation state. It is good enough for pass 1's
// job, which is to hand Cody raw per-aircraft outcome data for a 3-group
// flight experiment comparing departure/recovery outcomes.
// ============================================================================
// ⚠ COMPILED OUT OF RELEASE, SAME MECHANISM AS TelemetryModel.cs
// ============================================================================
// This whole file is inside #if GOSHAWK_TELEMETRY, defined ONLY by
// -p:GoshawkTelemetry=true (see LAH38.Goshawk.csproj) and by
// a standalone unit test. A release assembly therefore contains no
// RollCoupleTelemetryModel and no RollCoupleFleetTelemetry at all, and
// a release-gate check's F1/F5 checks (undeclared "Telemetry"-named types; the
// literal "Telemetry" in the string heap) stay meaningful rather than being
// satisfied by a type nobody meant to ship. Measured: without this guard, a
// release build of the plugin FAILS that gate's F1 and F5 on exactly this
// type.
#if GOSHAWK_TELEMETRY

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LAH38.Goshawk
{
    public static class RollCoupleTelemetryModel
    {
        // ====================================================================
        // MASS PER SIDE. Same sign convention as DescentRollInstrument's
        // StoreSecondMoment (x >= 0 => starboard/right, x < 0 => port/left),
        // so a reader who already knows that file's convention does not have
        // to learn a second one on this airframe.
        // ====================================================================
        public struct PartMass
        {
            public float Mass;
            public float LocalX;
        }

        public struct MassSplit
        {
            public float PortKg;              // local X < 0
            public float StbdKg;               // local X >= 0
            public float AsymmetrySignedKg;    // StbdKg - PortKg; positive = heavier starboard/right
        }

        public static MassSplit ComputeMassSplit(IEnumerable<PartMass> parts)
        {
            float port = 0f, stbd = 0f;
            if (parts != null)
            {
                foreach (var p in parts)
                {
                    if (!(p.Mass > 0f)) continue;   // NaN-safe: NaN > 0f is false
                    if (p.LocalX >= 0f) stbd += p.Mass;
                    else port += p.Mass;
                }
            }
            return new MassSplit { PortKg = port, StbdKg = stbd, AsymmetrySignedKg = stbd - port };
        }

        // ====================================================================
        // DEPARTED / RECOVERED / HIT-GROUND STATE MACHINE.
        // ====================================================================
        /// <summary>Bank angle (degrees from level, 0=level/180=inverted) at
        /// or above which an aircraft is considered to have DEPARTED - past
        /// knife-edge, heading toward inverted. This is a coarse proxy for
        /// "entered a barrel-roll-type departure", not a reproduction of any
        /// AI saturation state - see the file header.</summary>
        public const float DepartureBankDeg = 90f;

        /// <summary>Bank angle at or below which a departed aircraft is
        /// considered RECOVERED (and the detector re-arms for a further
        /// departure). Set well clear of DepartureBankDeg so ordinary
        /// turning flight cannot chatter the detector across both edges.
        /// </summary>
        public const float RecoveryBankDeg = 25f;

        /// <summary>Radar altitude (AGL, metres) at or below which a
        /// disable-transition is considered consistent with ground impact.
        /// </summary>
        public const float GroundProximityM = 10f;

        /// <summary>Vertical speed (m/s, negative = descending) at or below
        /// which a disable-transition is considered consistent with ground
        /// impact. Both this AND GroundProximityM must hold - a unit disabled
        /// while low but climbing, or high but falling fast, is not called a
        /// ground impact by this heuristic.</summary>
        public const float GroundDescentMs = -3f;

        public sealed class DepartureTracker
        {
            public bool EverDeparted;
            public bool Armed = true;      // re-arms once bank falls to/under RecoveryBankDeg
            public int DepartureCount;
            public bool EverRecovered;
            public bool Disabled;
            public bool HitGroundInferred;

            public float OnsetSpeedMs = float.NaN;
            public float OnsetBankDeg = float.NaN;
            public float OnsetRadarAltM = float.NaN;
            public float OnsetTimeSec = float.NaN;

            public float EndTimeSec = float.NaN;
            public float EndRadarAltM = float.NaN;
            public float EndVsMs = float.NaN;
        }

        /// <summary>
        /// One state-machine step. PURE: mutates only the tracker passed in,
        /// reads only the five numbers handed to it, and returns which events
        /// (if any) fired on THIS call so the caller can log them without
        /// re-deriving the edge itself.
        /// ⚠ ORDER MATTERS: the ground-impact edge is checked and, if it
        /// fires, the function returns before touching the departure/recovery
        /// state - a unit that is gone cannot depart or recover afterward.
        /// </summary>
        public static void Step(DepartureTracker t, float bankDeg, float speedMs,
                                 float radarAltM, float vsMs, bool disabled, float nowSec,
                                 out bool departedNow, out bool recoveredNow, out bool hitGroundNow)
        {
            departedNow = false; recoveredNow = false; hitGroundNow = false;
            if (t == null) return;

            // ---- ground impact: edge on disabled, false -> true ----------
            if (disabled && !t.Disabled)
            {
                t.Disabled = true;
                t.EndTimeSec = nowSec;
                t.EndRadarAltM = radarAltM;
                t.EndVsMs = vsMs;
                t.HitGroundInferred = radarAltM <= GroundProximityM && vsMs <= GroundDescentMs;
                hitGroundNow = t.HitGroundInferred;
            }
            if (t.Disabled) return;    // nothing further to track once gone

            // ---- departure onset: edge on bank crossing UP through the
            // threshold while re-armed --------------------------------------
            if (t.Armed && bankDeg >= DepartureBankDeg)
            {
                t.Armed = false;
                t.DepartureCount++;
                departedNow = true;
                if (!t.EverDeparted)
                {
                    t.EverDeparted = true;
                    t.OnsetSpeedMs = speedMs;
                    t.OnsetBankDeg = bankDeg;
                    t.OnsetRadarAltM = radarAltM;
                    t.OnsetTimeSec = nowSec;
                }
            }
            // ---- recovery: bank back under control, re-arms the detector -
            else if (!t.Armed && bankDeg <= RecoveryBankDeg)
            {
                t.Armed = true;
                if (t.EverDeparted && !t.EverRecovered)
                {
                    t.EverRecovered = true;
                    recoveredNow = true;
                }
            }
        }

        // ====================================================================
        // CSV. One row per tracked aircraft, rewritten whole on every flush -
        // see RollCoupleFleetTelemetry.cs for why (the file always holds the
        // complete current picture rather than a possibly-truncated append
        // log).
        // ====================================================================
        public const string CsvHeader =
            "aircraftId,jsonKey,isOurs,firstSeenSec,lastSeenSec,"
            + "spawnX,spawnY,spawnZ,routePoints,routeLengthM,"
            + "portKg,stbdKg,asymmetrySignedKg,"
            + "everDeparted,departureCount,everRecovered,disabled,hitGroundInferred,"
            + "onsetSpeedMs,onsetBankDeg,onsetRadarAltM,onsetTimeSec,"
            + "endTimeSec,endRadarAltM,endVsMs";

        public struct FleetRecordSnapshot
        {
            public int AircraftId;
            public string JsonKey;
            public bool IsOurs;
            public float FirstSeenSec, LastSeenSec;
            public float SpawnX, SpawnY, SpawnZ;
            public int RoutePoints;
            public float RouteLengthM;
            public float PortKg, StbdKg, AsymmetrySignedKg;
            public bool EverDeparted;
            public int DepartureCount;
            public bool EverRecovered;
            public bool Disabled;
            public bool HitGroundInferred;
            public float OnsetSpeedMs, OnsetBankDeg, OnsetRadarAltM, OnsetTimeSec;
            public float EndTimeSec, EndRadarAltM, EndVsMs;
        }

        public static string FormatCsvRow(FleetRecordSnapshot r)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append(r.AircraftId).Append(',')
              .Append(CsvEscape(r.JsonKey)).Append(',')
              .Append(r.IsOurs ? 1 : 0).Append(',')
              .Append(r.FirstSeenSec.ToString("0.00", ci)).Append(',')
              .Append(r.LastSeenSec.ToString("0.00", ci)).Append(',')
              .Append(r.SpawnX.ToString("0.0", ci)).Append(',')
              .Append(r.SpawnY.ToString("0.0", ci)).Append(',')
              .Append(r.SpawnZ.ToString("0.0", ci)).Append(',')
              .Append(r.RoutePoints).Append(',')
              .Append(r.RouteLengthM.ToString("0.0", ci)).Append(',')
              .Append(r.PortKg.ToString("0.0", ci)).Append(',')
              .Append(r.StbdKg.ToString("0.0", ci)).Append(',')
              .Append(r.AsymmetrySignedKg.ToString("0.0", ci)).Append(',')
              .Append(r.EverDeparted ? 1 : 0).Append(',')
              .Append(r.DepartureCount).Append(',')
              .Append(r.EverRecovered ? 1 : 0).Append(',')
              .Append(r.Disabled ? 1 : 0).Append(',')
              .Append(r.HitGroundInferred ? 1 : 0).Append(',')
              .Append(FmtOrBlank(r.OnsetSpeedMs, ci)).Append(',')
              .Append(FmtOrBlank(r.OnsetBankDeg, ci)).Append(',')
              .Append(FmtOrBlank(r.OnsetRadarAltM, ci)).Append(',')
              .Append(FmtOrBlank(r.OnsetTimeSec, ci)).Append(',')
              .Append(FmtOrBlank(r.EndTimeSec, ci)).Append(',')
              .Append(FmtOrBlank(r.EndRadarAltM, ci)).Append(',')
              .Append(FmtOrBlank(r.EndVsMs, ci));
            return sb.ToString();
        }

        private static string FmtOrBlank(float v, CultureInfo ci)
            => float.IsNaN(v) ? "" : v.ToString("0.00", ci);

        private static string CsvEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
#endif // GOSHAWK_TELEMETRY
