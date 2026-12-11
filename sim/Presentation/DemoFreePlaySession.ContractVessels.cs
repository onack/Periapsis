// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

public sealed partial class DemoFreePlaySession
{
    /// <summary>Plan 1441: the <c>GameData</c> folder a <c>SpawnVessel</c> behaviour's <c>craftURL</c> is read from (set by <see cref="FlightSessionBootstrap"/>); null in a bare session, which places nothing.</summary>
    public string? ContractCraftRoot { get; set; }

    /// <summary>
    /// Plan 1441: the body a <c>REF</c> of an <c>ORBIT</c> node names, by index (<c>docs/09</c> section 1.2: 0 is the star, 1 the home body, 2 and 3 its moons, 6 the rust world, 8 the gas giant, 13 the veiled world's moon, 16 the far
    /// world; the saves of the original number the bodies this way, not by <see cref="BodyRecord.Id"/>). The stock bodies' names are data literals the body catalogue is matched by; a game with other bodies sets its own list.
    /// </summary>
    public IReadOnlyList<string> ReferenceBodyOrder { get; set; } = new[]
    {
        "Sun", "Kerbin", "Mun", "Minmus", "Moho", "Eve", "Duna", "Ike", "Jool", "Laythe", "Vall", "Bop", "Tylo", "Gilly", "Pol", "Dres", "Eeloo",
    };

    /// <summary>
    /// Plan 1441: places the craft of a configured contract's <c>SpawnVessel</c> in the world, on rails: on the orbit given (the body is the one named, else the orbit's <c>REF</c>th body of the world's list) or on the
    /// ground at the latitude and longitude. A part the catalogue does not hold refuses the craft (plan 2294: not spawned, the reason posted once to the message log). Returns the vessel's key (its <see cref="WorldVessel.Pid"/>),
    /// or null when the file, the body, every part or any part of the craft is missing. The vessel is a point-mass craft of the type given (<c>Unknown</c> stays that, so no contract treats it as the player's); it has no crew.
    /// </summary>
    public string? SpawnContractVessel(ContractVesselSpec spec)
    {
        if (ContractCraftRoot is not { Length: > 0 } root || TechParts is not { } catalogue)
            return null;
        var path = Path.GetFullPath(Path.Combine(root, spec.CraftUrl.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return null;
        BodyRecord? found = spec.Body is { } named ? BodyNamed(named) : spec.Orbit is { } o && o.ReferenceIndex >= 0 && o.ReferenceIndex < ReferenceBodyOrder.Count ? BodyNamed(ReferenceBodyOrder[o.ReferenceIndex]) : null;
        if (found is not { } body || body.Mu <= 0.0 || (body.EquatorialRadius ?? 0.0) <= 0.0)
            return null;
        CraftDocument craft;
        try
        {
            craft = CraftDocument.Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or FormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
        if (craft.Parts.Count == 0)
            return null;
        // Plan 2294: a craft with a part the install does not hold is not spawned (nothing is stripped); the message is posted once, the attempt returns null.
        if (RefuseCraftWithMissingParts(CraftMissingParts.NamesMissing(craft, catalogue)))
            return null;
        var assembly = CraftAssembly.Build(craft, catalogue, _resourceDensities);
        var built = CraftResourceBuilder.BuildInventory(craft, catalogue, _resourceDensities, 0);
        var pid = Periapsis.Sim.World.World.NewPid();
        var ut = World.UniversalTime;
        var partNames = assembly.Parts.Select(p => p.PartName).ToList();
        var type = VesselTypes.Canonical(spec.VesselType) ?? VesselTypes.Ship;
        if (spec.Orbit is { } orbit && spec.Latitude is null)
        {
            if (orbit.SemiMajorAxis <= 0.0 || orbit.Eccentricity < 0.0 || orbit.Eccentricity >= 1.0)
                return null;
            const double deg = System.Math.PI / 180.0;
            var elements = new OrbitalElements(orbit.SemiMajorAxis, orbit.Eccentricity, orbit.InclinationDegrees * deg, orbit.ArgumentOfPeriapsisDegrees * deg, orbit.LongitudeOfNodeDegrees * deg, orbit.MeanAnomaly, orbit.Epoch, body.Id);
            World.AddVessel(new WorldVessel(
                new RailsVessel(body.Id, elements, ut, spec.Name),
                Inventory: built.Inventory,
                PartNames: partNames,
                Sit: null,
                AssemblyParts: assembly.Parts,
                Attitude: Quat.Identity,
                OnRails: true,
                Kind: VesselKind.Craft,
                TypeName: type,
                Pid: pid));
            return pid;
        }
        if (spec.Latitude is not double lat || spec.Longitude is not double lon)
            return null;
        var unit = BodyFixedFrame.ToCartesian(lat * System.Math.PI / 180.0, lon * System.Math.PI / 180.0, 1.0);
        var (elevationLatitude, elevationLongitude, _) = BodyFixedFrame.ToElevationSpherical(unit);
        var contact = SurfaceQuery.ContactRadius(body, ElevationSampler, elevationLatitude, elevationLongitude);
        if (spec.AltitudeMetres is double altitude)
            contact = System.Math.Max(contact, (body.EquatorialRadius ?? 0.0) + altitude);
        var theta = body.RotationAngleAt(ut);
        var up = BodyFixedFrame.ToInertial(unit, theta);
        var facing = Vec3.Cross(up, Vec3.UnitZ);
        facing = facing.SqrMagnitude < 1e-12 ? Vec3.UnitX : facing.Normalized;
        var attitude = FacingAttitude(up, facing);
        var clearance = PieceClearance(assembly.Parts, attitude, up * contact) + spec.HeightMetres;
        var bodyFixed = unit * (contact + clearance);
        var position = BodyFixedFrame.ToInertial(bodyFixed, theta);
        var mass = built.Inventory.TotalMassKg;
        var phys = new PhysicsState(body.Id, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), ut, mass);
        World.AddVessel(new WorldVessel(
            RailsFromPhysics(phys, body, spec.Name),
            Inventory: built.Inventory,
            PartNames: partNames,
            Sit: "LANDED",
            AssemblyParts: assembly.Parts,
            Attitude: attitude,
            OnRails: true,
            Kind: VesselKind.Craft,
            TypeName: type,
            Pid: pid));
        World.SetLandedBodyFixed(World.Vessels.Count - 1, bodyFixed);
        return pid;
    }

    /// <summary>Plan 1441: takes a vessel <see cref="SpawnContractVessel"/> made out of the world; the controlled vessel is never removed.</summary>
    public void RemoveContractVessel(string vesselKey)
    {
        for (var i = World.Vessels.Count - 1; i >= 0; i--)
        {
            if (string.Equals(World.Vessels[i].Pid, vesselKey, StringComparison.Ordinal) && (i != PrimaryVesselIndex || Frozen))
            {
                RemoveVesselCore(i);
                return;
            }
        }
    }
}
