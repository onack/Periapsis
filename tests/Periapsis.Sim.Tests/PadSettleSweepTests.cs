// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Scene;
using Periapsis.Data.Tests;
using Periapsis.Sim.Collision;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;
using GVec = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2266: every stock craft (Ships/VAB on the pad, Ships/SPH on the runway) is spawned, the launch-site collision world is attached as
/// the head attaches it, and it settles 30 s of sim time with no input. Per craft: the largest tilt, the final tilt, the largest rise above the
/// spawn altitude, and whether it ends upright. Rows go to the file named by <c>PERIAPSIS_PAD_SWEEP_OUT</c>. Run once
/// The test never fails on the numbers: it is a measurement. <c>PERIAPSIS_PAD_SWEEP_ONLY</c> (comma-separated craft names) and
/// <c>PERIAPSIS_PAD_SWEEP_TRACE=1</c> (a line every second) are for tracing one craft.
/// <para>
/// Plan 2272: a pad craft (VAB) is upright when its tilt is under 5 degrees. A runway craft (SPH, a plane on its gear) is upright when every one of its
/// wheels or legs is loaded (touching the runway), not by an absolute tilt: a plane's nose-up rest is its own geometry. Its pitch and roll are
/// reported separately (the plane's nose is body -Y, its up is body +Z).
/// </para>
/// </summary>
[Trait("Tier", "Install")]
public sealed class PadSettleSweepTests
{
    private const double SettleSeconds = 30.0;
    private const double StepSeconds = 1.0 / 30.0;
    private const double UprightDegrees = 5.0;
    private const string SweepOutVariable = "PERIAPSIS_PAD_SWEEP_OUT";

    private readonly ITestOutputHelper _out;

    public PadSettleSweepTests(ITestOutputHelper output) => _out = output;

    /// <summary>One row of the sweep.</summary>
    private sealed record Row(string Site, string Craft, double MaxTiltDegrees, double FinalTiltDegrees, double MaxRiseMetres, bool Upright, bool Landed,
        double FinalPitchDegrees, double FinalRollDegrees, int Wheels, int WheelsTouching, string? Error);

    [InstallFact]
    public void Every_stock_craft_settles_on_the_pad_or_runway_and_is_measured()
    {
        var root = KspCorpus.InstallRoot;
        if (root is null)
        {
            _out.WriteLine("no install: the sweep did not run");
            return;
        }
        var rows = new List<Row>();
        // Plan 2286: the part catalogue of the install (the stock parts and the pack's, as the game reads them); a craft with a part it does not hold is skipped.
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var skipped = new List<string>();
        // PERIAPSIS_PAD_SWEEP_ONLY=name1,name2 measures only those craft (a trace run); unset measures every stock craft.
        var onlyVariable = Environment.GetEnvironmentVariable("PERIAPSIS_PAD_SWEEP_ONLY");
        var only = string.IsNullOrEmpty(onlyVariable) ? null : onlyVariable.Split(',').Select(s => s.Trim()).ToHashSet(StringComparer.Ordinal);
        foreach (var (site, folder) in new[] { ("pad", "VAB"), ("runway", "SPH") })
        {
            var dir = Path.Combine(root, "Ships", folder);
            foreach (var craftPath in Directory.GetFiles(dir, "*.craft").OrderBy(p => p, StringComparer.Ordinal))
            {
                var name = Path.GetFileNameWithoutExtension(craftPath);
                if (only is not null && !only.Contains(name))
                    continue;
                // Plan 2286: a craft that names a part the install does not hold cannot be loaded (nor launched); it is not measured.
                var missingParts = CraftMissingParts.NamesMissing(CraftDocument.Parse(File.ReadAllText(craftPath)), catalogue);
                if (missingParts.Count > 0)
                {
                    skipped.Add(name);
                    _out.WriteLine($"{site,-6} {name,-28} skipped: parts not installed: {string.Join(", ", missingParts)}");
                    continue;
                }
                var row = Settle(root, craftPath, name, site == "runway");
                rows.Add(row);
                _out.WriteLine($"{site,-6} {name,-28} max {row.MaxTiltDegrees,7:F2}  final {row.FinalTiltDegrees,7:F2}  pitch {row.FinalPitchDegrees,7:F2}  roll {row.FinalRollDegrees,7:F2}  "
                    + $"rise {row.MaxRiseMetres,6:F3} m  wheels {row.WheelsTouching}/{row.Wheels}  upright {row.Upright}  landed {row.Landed}  {row.Error}");
            }
        }

        var output = Environment.GetEnvironmentVariable(SweepOutVariable);
        if (!string.IsNullOrEmpty(output))
            File.WriteAllText(output, Format(rows), Encoding.UTF8);
        var upright = rows.Count(r => r.Upright && r.Error is null);
        var measured = rows.Count(r => r.Error is null);
        // Plan 2286: the denominator is the craft whose parts all exist; the skipped ones are named above.
        _out.WriteLine($"upright {upright} of {measured} craft whose parts all exist ({rows.Count + skipped.Count} stock craft, {skipped.Count} skipped: parts not installed)");
    }

    private static string Format(IEnumerable<Row> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("site,craft,max_tilt_deg,final_tilt_deg,final_pitch_deg,final_roll_deg,wheels,wheels_touching,max_rise_m,upright,landed_at_end,error");
        foreach (var r in rows)
            sb.AppendLine(string.Join(",", r.Site, "\"" + r.Craft + "\"",
                r.MaxTiltDegrees.ToString("F3", CultureInfo.InvariantCulture), r.FinalTiltDegrees.ToString("F3", CultureInfo.InvariantCulture),
                r.FinalPitchDegrees.ToString("F3", CultureInfo.InvariantCulture), r.FinalRollDegrees.ToString("F3", CultureInfo.InvariantCulture),
                r.Wheels, r.WheelsTouching,
                r.MaxRiseMetres.ToString("F3", CultureInfo.InvariantCulture), r.Upright, r.Landed, (r.Error ?? string.Empty).Replace(',', ';')));
        return sb.ToString();
    }

    private static bool Trace => Environment.GetEnvironmentVariable("PERIAPSIS_PAD_SWEEP_TRACE") == "1";

    private static Row Settle(string root, string craftPath, string name, bool runway)
    {
        var site = runway ? "runway" : "pad";
        try
        {
            var result = FlightSessionBootstrap.Create(new FlightSessionRequest
            {
                InstallRoot = root, Data = SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value,
                CraftPath = craftPath, RequestRunway = runway, SpawnOnPad = true, AltitudeMetres = 100_000,
            });
            var session = result.Session;
            AttachLaunchSite(session, root);

            var maxTilt = 0.0;
            var maxRise = 0.0;
            var startAltitude = Altitude(session, out _);
            for (var i = 0; i < (int)System.Math.Round(SettleSeconds / StepSeconds); i++)
            {
                session.Step(StepSeconds);
                var tilt = TiltDegrees(session);
                maxTilt = System.Math.Max(maxTilt, tilt);
                maxRise = System.Math.Max(maxRise, Altitude(session, out _) - startAltitude);
                if (Trace && i % 30 == 29)
                    Console.WriteLine($"trace {name} t={(i + 1) * StepSeconds:F1}s tilt={tilt:F3} rise={Altitude(session, out _) - startAltitude:F3} landed={session.IsLanded} clamp={session.IsClampHeld} padDeck={session.StandingOnPadDeck}");
            }
            var finalTilt = TiltDegrees(session);
            var (pitch, roll) = PitchRollDegrees(session);
            var wheels = session.PrimaryContactElements.Count;
            var touching = session.LastContactSummary.LoadedContactCount;
            if (Trace)
                DumpGeometry(session, name);
            // Plan 2272: a runway plane is judged by its wheels (all touching); the pad craft by its tilt.
            var upright = runway && wheels > 0 ? touching == wheels : finalTilt < UprightDegrees;
            return new Row(site, name, maxTilt, finalTilt, maxRise, upright, session.IsLanded, pitch, roll, wheels, touching, null);
        }
        catch (Exception ex)
        {
            return new Row(site, name, double.NaN, double.NaN, double.NaN, false, false, double.NaN, double.NaN, 0, 0, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Builds the launch-site collision world the way the head does (the roster in pad-first order, the pad's tier) and attaches it.</summary>
    private static void AttachLaunchSite(DemoFreePlaySession session, string root)
    {
        var source = FacilitySiteSource.Open(root);
        if (source is null)
            return;
        var stockPad = session.PadBodyFixedPosition;
        var frame = SpaceCentreSiteFrame.Create(new GVec(stockPad.X, stockPad.Y, stockPad.Z), (447.36, 29.70, 0.0));
        var world = new FacilityCollisionWorld();
        var builder = new FacilityCollisionWorldBuilder(world, frame);
        var index = 0;
        foreach (var node in FacilitySelection.PadFirstOrder(source.Catalogue.Nodes))
        {
            var prefab = node.Tiers is not null ? FacilitySelection.ChosenTierRef(node, PadTier) : node.PlacedConnectorRef;
            if (prefab is not { } p)
                continue;
            var extracted = source.Extract(p);
            if (extracted.RootNode is not null)
                builder.AddRosterNode(node, index++, extracted.RootNode);
        }
        session.AttachFacilityCollision(world);
    }

    /// <summary>The pad's build tier in the sweep (the head's sandbox level is not read here; tier 3 is the drawn deck).</summary>
    private const int PadTier = 3;

    private static double Altitude(DemoFreePlaySession session, out Vec3 position)
    {
        position = Vec3.Zero;
        if (!session.TryGetPrimaryRelativeState(out var rel, out _))
            return 0;
        position = rel.Position;
        return rel.Position.Magnitude;
    }

    /// <summary>
    /// Trace only (plan 2270): the settled geometry of one craft. Each body axis against the radial up (a plane's nose is body -Y, a rocket's
    /// is +Z), each wheel and leg anchor and each hull point as a height above the pad surface, the lowest hull points first.
    /// </summary>
    private static void DumpGeometry(DemoFreePlaySession session, string name)
    {
        if (!session.TryGetPrimaryRelativeState(out var rel, out _))
            return;
        var q = session.EffectiveAttitude;
        var up = rel.Position.Normalized;
        var surfaceRadius = session.PadBodyFixedPosition.Magnitude;
        double Height(Vec3 vesselPoint) => (rel.Position + q.Rotate(vesselPoint)).Magnitude - surfaceRadius;
        var com = session.PrimaryCentreOfMassBodyFrame;
        Console.WriteLine($"geometry {name}: pad radius={surfaceRadius:F3} resting surface radius={session.RestingFacilitySurfaceRadiusMetres:F3} (a height of {surfaceRadius - session.RestingFacilitySurfaceRadiusMetres:F3} m below the pad deck)");
        Console.WriteLine($"geometry {name}: centre of mass (body) = ({com.X:F3},{com.Y:F3},{com.Z:F3})");
        Console.WriteLine($"geometry {name}: up.X={Vec3.Dot(up, q.Rotate(Vec3.UnitX)):F3} up.Y={Vec3.Dot(up, q.Rotate(Vec3.UnitY)):F3} up.Z={Vec3.Dot(up, q.Rotate(Vec3.UnitZ)):F3}");
        foreach (var e in session.PrimaryContactElements)
            Console.WriteLine($"geometry {name}: element {e.PartId} kind={e.Kind} anchor=({e.AnchorVesselFrame.X:F3},{e.AnchorVesselFrame.Y:F3},{e.AnchorVesselFrame.Z:F3}) "
                + $"height={Height(e.AnchorVesselFrame):F3} radius={e.RadiusMetres:F3} travel={e.TravelMetres:F3}");
        var hull = session.HullPointsVesselFrame;
        var lowest = hull.Select(p => (P: p, H: Height(p))).OrderBy(t => t.H).Take(6);
        Console.WriteLine($"geometry {name}: hull points={hull.Count} loaded contacts={session.LastContactSummary.LoadedContactCount} hull in contact={session.HullPointsInContact}");
        foreach (var (p, h) in lowest)
            Console.WriteLine($"geometry {name}: hull lowest ({p.X:F3},{p.Y:F3},{p.Z:F3}) height={h:F3}");
        // The lowest points aft of the centre of mass (body +Y is the tail of an SPH plane): what holds a tail-down craft up.
        foreach (var (p, h) in hull.Where(p => p.Y > com.Y).Select(p => (P: p, H: Height(p))).OrderBy(t => t.H).Take(4))
            Console.WriteLine($"geometry {name}: hull lowest aft of CoM ({p.X:F3},{p.Y:F3},{p.Z:F3}) height={h:F3}");
    }

    private static double TiltDegrees(DemoFreePlaySession session)
    {
        if (!session.TryGetPrimaryRelativeState(out var rel, out _))
            return 0;
        var up = rel.Position.Normalized;
        var nose = session.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized;
        return System.Math.Acos(System.Math.Clamp(Vec3.Dot(up, nose), -1.0, 1.0)) * 180.0 / System.Math.PI;
    }

    /// <summary>
    /// Plan 2272: the settled pitch (nose up positive) and roll (right wing down positive) of a plane, from the radial up in the body frame: the nose is
    /// body -Y and the up of a level plane is body +Z, so pitch is atan2(-up.Y, up.Z) and roll atan2(up.X, up.Z). Both are zero for a craft that is level.
    /// </summary>
    private static (double Pitch, double Roll) PitchRollDegrees(DemoFreePlaySession session)
    {
        if (!session.TryGetPrimaryRelativeState(out var rel, out _))
            return (0, 0);
        var upBody = session.EffectiveAttitude.Inverse.Rotate(rel.Position.Normalized);
        var pitch = System.Math.Atan2(-upBody.Y, upBody.Z) * 180.0 / System.Math.PI;
        var roll = System.Math.Atan2(upBody.X, upBody.Z) * 180.0 / System.Math.PI;
        return (pitch, roll);
    }
}
