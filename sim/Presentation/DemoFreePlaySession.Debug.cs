// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 332: the debug window's two placements of the active craft, for testing without flying there: a circular orbit round any body, and a landing at a
/// latitude and longitude. Both act on the primary vessel only, replace its position and velocity at the current time and leave everything else (fuel, staging, deploy
/// states, crew) as it was; a launch clamp still holding the craft is let go first.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>The bodies a debug placement can go to: those with a surface radius and a gravity parameter, in the world's order.</summary>
    public IReadOnlyList<BodyRecord> DebugBodies()
    {
        var bodies = new List<BodyRecord>();
        foreach (var body in World.Bodies)
        {
            if (body.EquatorialRadius is > 0 && body.Mu > 0)
                bodies.Add(body);
        }
        return bodies;
    }

    /// <summary>The name a body is listed under in the debug window: its name, else its id.</summary>
    public static string DebugBodyName(BodyRecord body) => string.IsNullOrWhiteSpace(body.ShownName) ? "Body " + body.Id : body.ShownName!;

    /// <summary>Plan 2353: the internal name → shown name map of this session's bodies, built once on first use.</summary>
    private Lazy<Dictionary<string, string>>? _shownBodyNames;

    /// <summary>
    /// Plan 2353: the name a player reads for the body with internal name <paramref name="internalName"/> (a planet pack's display name). Null or an unmapped
    /// name comes back unchanged (<c>""</c> for null). Text only: lookups and identity keep the internal name.
    /// </summary>
    public string ShownBody(string? internalName)
    {
        if (string.IsNullOrEmpty(internalName))
            return internalName ?? "";
        _shownBodyNames ??= new Lazy<Dictionary<string, string>>(() => Periapsis.Sim.Bodies.BodyShownNames.Build(World.Bodies));
        return _shownBodyNames.Value.TryGetValue(internalName!, out var shown) ? shown : internalName!;
    }

    /// <summary>
    /// Puts the active craft into a circular, equatorial, prograde orbit round <paramref name="bodyId"/> at <paramref name="altitudeMetres"/> above its surface radius,
    /// nose along the velocity. False (with the reason in <paramref name="message"/>) when there is no craft in flight, the body is unknown, or the orbit would be
    /// below the surface or outside the body's sphere of influence, or (unless <paramref name="allowUnsafe"/>) inside the atmosphere.
    /// </summary>
    public bool DebugSetCircularOrbit(int bodyId, double altitudeMetres, out string message, bool allowUnsafe = false)
    {
        if (!DebugCanPlace(out message))
            return false;
        if (!TryDebugBody(bodyId, out var body, out message))
            return false;
        var radius = body.EquatorialRadius!.Value;
        if (double.IsNaN(altitudeMetres) || altitudeMetres < 0)
        {
            message = "The altitude must be zero or more.";
            return false;
        }
        var orbitRadius = radius + altitudeMetres;
        if (body.SphereOfInfluenceRadius > 0 && !double.IsInfinity(body.SphereOfInfluenceRadius) && orbitRadius >= body.SphereOfInfluenceRadius)
        {
            message = $"That altitude is outside the sphere of influence ({(body.SphereOfInfluenceRadius - radius) / 1000.0:F0} km).";
            return false;
        }

        // Plan 374: inside the atmosphere the orbital speed burns the craft up within seconds and the crew with it, so that is not a placement.
        if (!allowUnsafe && body.AtmosphereTopAltitude is > 0 && altitudeMetres < body.AtmosphereTopAltitude)
        {
            message = $"That altitude is inside the atmosphere (it reaches {body.AtmosphereTopAltitude / 1000.0:F0} km); a craft at orbital speed there burns up. Tick 'Allow dangerous' to place it anyway.";
            return false;
        }

        ReleaseClampsForDebug();
        var mass = PrimaryInventory?.TotalMassKg ?? (TryPrimaryPhys(out var current, out _) ? current.Mass : 1.0);
        var position = new Vec3(orbitRadius, 0, 0);
        var velocity = new Vec3(0, System.Math.Sqrt(body.Mu / orbitRadius), 0);
        SetPrimaryPhysics(new PhysicsState(body.Id, position, velocity, UniversalTime, mass));
        SetPrimaryAttitude(FlightControls.LookRotation(velocity, position));
        message = $"In a circular orbit {altitudeMetres / 1000.0:F1} km above {DebugBodyName(body)}.";
        PostDebugMoved(message);
        return true;
    }

    /// <summary>
    /// Puts the active craft on the surface of <paramref name="bodyId"/> at the geodetic <paramref name="latitudeDegrees"/> and <paramref name="longitudeDegrees"/> (the
    /// numbers a flight readout shows), at rest on the ground: a rocket stands on its tail, a craft on wheels sits level on them with its nose north. False (with the
    /// reason in <paramref name="message"/>) when there is no craft in flight or the body is unknown. Landing legs and retractable gear are put down.
    /// Plan 1646: <paramref name="dropMetres"/> above 0 holds the craft that far above where it would rest, moving with the ground and not landed, so it
    /// falls and touches down by the flight's own contact (a dropped landing).
    /// </summary>
    public bool DebugLandOnSurface(int bodyId, double latitudeDegrees, double longitudeDegrees, out string message, double dropMetres = 0)
    {
        if (!DebugCanPlace(out message))
            return false;
        if (!TryDebugBody(bodyId, out var body, out message))
            return false;
        if (double.IsNaN(latitudeDegrees) || double.IsNaN(longitudeDegrees) || latitudeDegrees < -90 || latitudeDegrees > 90)
        {
            message = "The latitude is from -90 to 90 degrees.";
            return false;
        }

        ReleaseClampsForDebug();
        ExtendLegsForDebugLanding();
        var latitude = latitudeDegrees * System.Math.PI / 180.0;
        var longitude = longitudeDegrees * System.Math.PI / 180.0;
        var direction = BodyFixedFrame.ToCartesian(latitude, longitude, 1.0);
        var theta = body.RotationAngleAt(UniversalTime);
        var up = BodyFixedFrame.ToInertial(direction, theta);

        // The ground there: the drawn terrain on a body that has a height map, else the sphere.
        var (elevationLatitude, elevationLongitude, _) = BodyFixedFrame.ToElevationSpherical(direction);
        var groundRadius = SurfaceQuery.ContactRadius(body, ElevationSampler, elevationLatitude, elevationLongitude);

        var mass = PrimaryInventory?.TotalMassKg ?? (TryPrimaryPhys(out var current, out _) ? current.Mass : 1.0);
        // The attitude first: how far the craft reaches below its centre depends on it.
        var provisional = new PhysicsState(body.Id, up * groundRadius, BodyFixedFrame.SurfaceVelocity(up * groundRadius, body.RotationPeriod), UniversalTime, mass);
        Quat attitude;
        if (RunwayCraftDownOverride(World, _wheelsByPartName) is { } craftDown)
        {
            var northBodyFixed = new Vec3(0, 0, 1) - direction * direction.Z;
            if (northBodyFixed.SqrMagnitude < 1e-12)
                northBodyFixed = new Vec3(1, 0, 0) - direction * direction.X;
            attitude = SeedAttitude(World, provisional, padSpawn: false, northBodyFixed.Normalized, craftDown);
        }
        else
        {
            attitude = SeedAttitude(World, provisional, padSpawn: true);
        }
        SetPrimaryAttitude(attitude);
        var clearance = LowestPointBelowComMetres(up);
        var drop = dropMetres > 0 && !double.IsNaN(dropMetres) ? dropMetres : 0.0;
        var position = up * (groundRadius + clearance + drop);
        SetPrimaryPhysics(new PhysicsState(body.Id, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), UniversalTime, mass));
        SetPrimaryAttitude(attitude);
        IsLanded = drop <= 0;
        _groundClearanceMetres = clearance;
        SpawnedOnPad = false;
        message = $"Landed on {DebugBodyName(body)} at {latitudeDegrees:F3}, {longitudeDegrees:F3}.";
        PostDebugMoved(message);
        return true;
    }

    /// <summary>Plan 374: the neutral log line for a debug placement (a move is not a loss, and nothing else is posted for it).</summary>
    private void PostDebugMoved(string text) =>
        PostMessage(Periapsis.Sim.Messages.MessageCategory.Vessel, Periapsis.Sim.Messages.MessageSeverity.Info, "Debug: moved", text);

    private bool DebugCanPlace(out string message)
    {
        if (Frozen || World.Vessels.Count <= PrimaryVesselIndex || IsCrashed || PrimaryKind != Periapsis.Sim.World.VesselKind.Craft)
        {
            message = IsCrashed ? "The craft has crashed." : "There is no craft in flight to move.";
            return false;
        }
        message = "";
        return true;
    }

    private bool TryDebugBody(int bodyId, out BodyRecord body, out string message)
    {
        foreach (var candidate in World.Bodies)
        {
            if (candidate.Id == bodyId && candidate.EquatorialRadius is > 0 && candidate.Mu > 0)
            {
                body = candidate;
                message = "";
                return true;
            }
        }
        body = default;
        message = "That body is not in this world.";
        return false;
    }

    /// <summary>
    /// Landing legs and retractable gear go down for a debug landing: a craft put on the ground should stand as a lander does, on its legs (a tall craft on its engine bells
    /// topples), and a part that already is down stays. Done at once, with no animation.
    /// </summary>
    private void ExtendLegsForDebugLanding()
    {
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { } parts || _wheelsByPartName is null)
            return;
        Dictionary<string, Craft.DeployState>? states = null;
        foreach (var part in parts)
        {
            if (!IsLegName(part.PartName) || DeployStateOf(entry, part.PartInstanceId).IsExtended)
                continue;
            states ??= new Dictionary<string, Craft.DeployState>(entry.DeployStates ?? new Dictionary<string, Craft.DeployState>(), StringComparer.Ordinal);
            states[part.PartInstanceId] = new Craft.DeployState(Craft.DeployPhase.Extended, 1.0);
        }
        if (states is not null)
            World.SetDeployStates(PrimaryVesselIndex, states);
    }

    /// <summary>A launch clamp that still holds the craft is let go (the split that staging makes), so the moved craft is free.</summary>
    private void ReleaseClampsForDebug()
    {
        if (!IsClampAttached || _launchClampPartNames is null || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { } parts)
            return;
        var ids = new List<string>();
        foreach (var part in parts)
        {
            if (part.PartName is not null && _launchClampPartNames.Contains(part.PartName))
                ids.Add(part.PartInstanceId);
        }
        if (ids.Count == 0 || ids.Count >= parts.Count)
            return;
        var firstNew = World.Vessels.Count;
        SplitAtParts(PrimaryVesselIndex, ids, withEjection: false);
        MarkClampFixtures(firstNew);
        RecomputeThrusterFromActivated();
    }

    /// <summary>Plan 2093 (diagnostics): the aerodynamic moment about the centre of mass the last powered step applied (drag plus lift), N m, body frame.</summary>
    public Vec3 LastAeroTorqueBody => _flight is { } f ? f.LastDragTorqueBodyFrame + f.LastLiftTorqueBodyFrame : Vec3.Zero;

    /// <summary>
    /// Plan 2093 (diagnostics): the last stress pass's load on the joint of the part named <paramref name="partName"/> (the one with the highest ratio), split by what
    /// loads it: the whole pass; thrust and the control loads alone (deflected nozzles, wheels, RCS); the aerodynamics alone (ours or a hosted mod's). Each is the
    /// pass run on those loads only, with the rotation they alone give the craft. The solver is linear in the loads, so the parts add as vectors before the ratio's
    /// norm. Also the angular acceleration the pass charged and what was left at the root (N m; zero for a consistent frame). Needs
    /// <see cref="StressBreakdownWanted"/>; null when no pass ran.
    /// </summary>
    public (double Full, double ThrustAndControl, double AeroOnly, int Struts, string Parent, double AlphaMagnitude, double RootMoment)? DebugStressBreakdown(string partName)
    {
        if (_stressTopology is not { } topology || _stressFrame.Count != topology.Count || StressWorstRatio <= 0 || _stressAeroOnlyForce.Length < topology.Count)
            return null;
        var n = topology.Count;
        var index = -1;
        for (var i = 0; i < n; i++)
        {
            if (topology.Names[i] == partName && topology.Parent[i] >= 0 && (index < 0 || _stressResult.Ratio[i] > _stressResult.Ratio[index]))
                index = i;
        }
        if (index < 0)
            return null;
        var source = _stressFrame;
        var frame = new StressFrame();
        frame.Resize(n);
        System.Array.Copy(source.Mass, frame.Mass, n);
        System.Array.Copy(source.Position, frame.Position, n);
        frame.Strength = source.Strength;
        frame.DeriveAlpha = true;
        var result = new StressResult();
        double Run(int mode)
        {
            for (var i = 0; i < n; i++)
            {
                // 0 everything, 1 thrust and control only, 2 aerodynamics only.
                frame.Force[i] = mode == 0 ? source.Force[i] : mode == 1 ? source.Force[i] - _stressAeroOnlyForce[i] : _stressAeroOnlyForce[i];
                frame.Torque[i] = mode == 0 ? source.Torque[i] : mode == 1 ? source.Torque[i] - _stressAeroOnlyTorque[i] : _stressAeroOnlyTorque[i];
            }
            frame.Omega = mode == 0 ? source.Omega : Vec3.Zero;
            JointStressSolver.Solve(topology, frame, result);
            return result.Ratio[index];
        }
        var thrust = Run(1);
        var aero = Run(2);
        var full = Run(0);
        return (full, thrust, aero, topology.StrutsAcross[index], topology.Names[topology.Parent[index]], result.Alpha.Magnitude, result.RootMoment.Magnitude);
    }

    /// <summary>Plan 2093 (diagnostics): the gimbal torque the last powered step applied, N m, body frame.</summary>
    public Vec3 LastGimbalTorqueBody => _flight?.LastGimbalTorqueBodyFrame ?? Vec3.Zero;

    /// <summary>Plan 2093 (diagnostics): the angular acceleration the last stress pass charged (derived from its own loads), rad/s^2, body frame.</summary>
    public Vec3 LastStressAlpha => _stressResult.Alpha;

    /// <summary>Plan 2093 (diagnostics): the moment left at the root by the last stress pass, N m (zero for a consistent frame).</summary>
    public double LastStressRootMoment => _stressResult.RootMoment.Magnitude;

    /// <summary>Plan 2093 (diagnostics): the nozzle deflection of the last powered step (pitch X, yaw Y), radians.</summary>
    public Vec3 LastGimbalAnglesRadians => _flight is { } g ? new Vec3(g.LastGimbalPitchRadians, g.LastGimbalYawRadians, 0) : Vec3.Zero;
}
