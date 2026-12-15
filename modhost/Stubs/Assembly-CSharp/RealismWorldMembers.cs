// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using UnityEngine;

// Plan 2332 slice E2: the world members the planet set (RealSolarSystem), the joint mod (KerbalJointReinforcement) and the overhaul's per-frame
// behaviours (RealismOverhaul's HSClobberer and VesselModuleRotationRO) bind to. Shapes from the census (NativeLoadCensus MISSING rows) and
// docs/analysis-tools/modsigs; values are [H] unless said. The host moves no floating origin and builds no terrain quads: what those members
// describe is kept, not acted on.

public partial class FloatingOrigin
{
    /// <summary>The scene's floating origin (a static field, as the planet set's runway fix reads it). Made by <see cref="PeriapsisCreate"/>.</summary>
    public static FloatingOrigin fetch;

    /// <summary>
    /// The distance from the origin, m, past which the original shifts the world. [H: 6,000 m, the stock default as players report it]; the planet set's
    /// runway fix raises it while a craft rolls on a runway and puts it back after. The host never shifts, so the value is only kept.
    /// </summary>
    public float threshold = 6000f;

    /// <summary>The square of <see cref="threshold"/> (a field the runway fix sets with it).</summary>
    public float thresholdSqr = 36000000f;

    /// <summary>Not a loader literal: whether a shift may run now (kept from <see cref="SetSafeToEngage"/>).</summary>
    public static bool PeriapsisSafeToEngage { get; private set; } = true;

    /// <summary>Whether a shift may run now (the runway fix holds it off while a craft is on the runway). Kept; the host never shifts.</summary>
    public static void SetSafeToEngage(bool safe) => PeriapsisSafeToEngage = safe;

    /// <summary>Not a loader literal: the host makes the scene's floating origin object (findable by type), as the original's flight scene has one.</summary>
    public static void PeriapsisCreate()
    {
        fetch = new GameObject("FloatingOrigin").AddComponent<FloatingOrigin>();
        PeriapsisSafeToEngage = true;
    }
}

public partial class FlightGlobals
{
    /// <summary>The body the active flight is in (the planet set's watchdog reads it every frame): the current main body.</summary>
    public static CelestialBody getMainBody() => currentMainBody;

    /// <summary>The speed readout's mode as a field (the overhaul's rotation keeper saves it) [P: kept with <see cref="speedDisplayMode"/>'s default].</summary>
    public static SpeedDisplayModes speedMode = SpeedDisplayModes.Surface;
}

public partial class Vessel
{
    /// <summary>
    /// The vessel's pre-step module (the joint mod reads it every physics frame). The original adds one in its own wake-up; so does the stand-in, a
    /// plain <see cref="VesselPrecalculate"/> that does nothing [H: the flight-integrator mod's replacement is not offered here].
    /// </summary>
    public VesselPrecalculate precalc;

    /// <summary>Whether the original's ground placement is skipped when the vessel leaves rails (the planet set and the joint mod set it). Kept.</summary>
    public bool skipGroundPositioning;

    private void Awake()
    {
        if (precalc == null && gameObject != null)
            precalc = gameObject.AddComponent<VesselPrecalculate>();
    }

    /// <summary>The one-argument form of <see cref="SetPosition(Vector3d, bool)"/> (the overhaul's rotation keeper calls it).</summary>
    public void SetPosition(Vector3d position) => SetPosition(position, false);
}

public partial class VesselPrecalculate
{
    /// <summary>Whether gravity is being eased in after the vessel left rails (the joint mod waits for it) [H: false; the host does not ease it].</summary>
    public bool isEasingGravity => false;
}

public partial class CollisionEnhancer
{
    /// <summary>Frames the collision check skips (the planet set's runway fix sets it). Kept; the stand-in checks nothing.</summary>
    public int framesToSkip;
}

public partial class PQ
{
    /// <summary>The quad's subdivision level (the planet set's coast smoothing reads it). Never set: the host builds no quads.</summary>
    public int subdivision;
}

public partial class PQS
{
    public partial class VertexBuildData
    {
        /// <summary>The quad the vertex is built for (the planet set's coast smoothing reads it). Null: the host builds no quads.</summary>
        public PQ buildQuad;
    }
}

namespace CommNet
{
    public partial class CommNetParams
    {
        /// <summary>Whether the ground stations take part (the planet set's network settings set it) [P: the normal preset's on].</summary>
        public bool enableGroundStations = true;

        /// <summary>Line-of-sight scale in atmosphere (the planet set's network settings set it) [H: 0.75].</summary>
        public float occlusionMultiplierAtm = 0.75f;

        /// <summary>Line-of-sight scale in vacuum [H: 0.9].</summary>
        public float occlusionMultiplierVac = 0.9f;
    }
}

public partial class DestructibleBuilding
{
    /// <summary>Raised when a space-centre structure is loaded (the planet set's runway fix adds a handler); nothing raises it here [H].</summary>
    public static EventData<DestructibleBuilding> OnLoaded = new EventData<DestructibleBuilding>("OnLoaded");
}

public partial class ProtoTargetInfo
{
    /// <summary>The saved target as a live one (the overhaul's rotation keeper restores it). None: the stand-in saves no target [H].</summary>
    public ITargetable FindTarget() => null;
}

public partial class Orbit
{
    /// <summary>The velocity relative to the reference body at the last <see cref="UpdateFromUT"/> (a field, as the overhaul and its utilities read it).</summary>
    public Vector3d vel;

    /// <summary>Brings the orbit's state to a time (the overhaul's utilities call it before reading <see cref="vel"/>) [P: the velocity at that time].</summary>
    public void UpdateFromUT(double UT) => vel = getOrbitalVelocityAtUT(UT);
}

public partial class OrbitDriver
{
    /// <summary>Whether the driver runs in reverse (the orbit sets the vessel, or the vessel sets the orbit). Kept [H: false].</summary>
    public bool reverse;

    /// <summary>The velocity relative to the reference body (a field) [H: not mirrored; zero, as <see cref="pos"/>].</summary>
    public Vector3d vel;

    /// <summary>The time of the last update (the overhaul's orbit-driver patch reads it) [H: not mirrored; zero].</summary>
    public double updateUT;
}

public partial class ModuleAblator
{
    /// <summary>The amount of ablator, units (the overhaul's heat-shield pass reads it). Kept; the host's heating does not ablate through it.</summary>
    public double ablativeAmount;

    /// <summary>The flow mode of the ablated resource. Kept.</summary>
    public ResourceFlowMode ablativeFlowMode = ResourceFlowMode.NO_FLOW;

    /// <summary>The ablated resource's id. Kept.</summary>
    public int ablativeID;

    /// <summary>Whether the module ablates (the overhaul's heat-shield pass sets it). Kept.</summary>
    public bool useAblator = true;
}

public partial class Part
{
    /// <summary>The skin-to-skin conduction scale (the overhaul's heat-shield pass sets it) [P: the stock default 1]. Kept; not read by the host.</summary>
    public double skinSkinConductionMult = 1d;

    /// <summary>The amount and capacity of a resource with a flow mode (the overhaul's heat-shield pass): the vessel's totals [H: the mode is not applied].</summary>
    public void GetConnectedResourceTotals(int id, ResourceFlowMode flowMode, out double amount, out double maxAmount, bool pulling = true) =>
        GetConnectedResourceTotals(id, out amount, out maxAmount, pulling);

    /// <summary>
    /// The mass the part's physics body carries, tonnes (the joint mod waits until the root's is non-zero, then scales its joint strengths by it). Set by
    /// the host when it makes a flight part [H: the dry mass; not refreshed as resources drain].
    /// </summary>
    public double physicsMass;

    /// <summary>Whether the part is a launch clamp (the joint mod leaves clamps out of its reinforcement): it carries a <see cref="LaunchClamp"/> module.</summary>
    public bool isLaunchClamp()
    {
        foreach (var m in Modules)
            if (m is LaunchClamp)
                return true;
        return false;
    }
}

public partial class PhysicsGlobals
{
    /// <summary>Plan 2367: whether the stock thermal data display is on (RealismOverhaul's CoM shifter reads it each frame). Off: the stand-in draws no
    /// thermal readout [H].</summary>
    public static bool ThermalDataDisplay => false;

    /// <summary>
    /// The joint drive force the original's part joints use (the joint mod builds its own joints with it). Not a <c>Physics.cfg</c> key in the reference
    /// install [H: unlimited, so a joint built with it holds; the stand-in's joints between parts of one vessel do not reach the sim anyway].
    /// </summary>
    public static float JointForce => float.PositiveInfinity;
}

public static partial class GameEvents
{
    /// <summary>Raised when a robotic part's lock changes (the joint mod re-reinforces the vessel). Nothing raises it here: the host's servos lock themselves [H].</summary>
    public static EventData<Part, bool> onRoboticPartLockChanged = new EventData<Part, bool>("onRoboticPartLockChanged");

    /// <summary>Raised when a part joint is made (the joint mod reinforces the new joint). Nothing raises it here [H: the host's part joints are KAS-style links].</summary>
    public static EventData<PartJoint> onPartJointSet = new EventData<PartJoint>("onPartJointSet");
}

public partial class CelestialBody
{
    /// <summary>The velocity of the body's rotating frame at an orbit's present position (the overhaul's rotation keeper) [H: <see cref="getRFrmVel"/> there].</summary>
    public Vector3d getRFrmVelOrbit(Orbit o) =>
        o == null ? new Vector3d() : getRFrmVel(position + o.getRelativePositionAtUT(Planetarium.GetUniversalTime()));
}

namespace UnityEngine
{
    public partial struct QuaternionD
    {
        /// <summary>The rotation with Y and Z swapped (between the world's Y-up and the inertial frame's Z-up) [P: the axis swap of <c>Planetarium.Zup</c>].</summary>
        public QuaternionD swizzle => new QuaternionD(x, z, y, -w);
    }
}

public partial class Planetarium
{
    public partial struct CelestialFrame
    {
        /// <summary>A vector in this frame's axes to world axes (the inverse of <c>WorldToLocal</c>; the axes are orthonormal).</summary>
        public Vector3d LocalToWorld(Vector3d r) => X * r.x + Y * r.y + Z * r.z;

        /// <summary>The frame as a rotation (its Z forward, its Y up) [H: the axes the stand-in keeps, read as a look rotation].</summary>
        public QuaternionD Rotation => QuaternionD.LookRotation(Z, Y);
    }
}

public partial class VesselAutopilot
{
    /// <summary>Whether the autopilot (stability assist) is on (the overhaul's rotation keeper reads it) [H: off; the head's assist is its own].</summary>
    public bool Enabled => false;
}

public partial struct Vector3d
{
    /// <summary>True when every component is zero (the overhaul's rotation keeper tests velocities with it).</summary>
    public bool IsZero() => Math.Abs(x) < double.Epsilon && Math.Abs(y) < double.Epsilon && Math.Abs(z) < double.Epsilon;
}

public static partial class VectorExtensions
{
    /// <summary>Zeroes a vector passed by value (the original's helper; the caller's copy is not changed, as in the original's signature).</summary>
    public static void Zero(this Vector3 v)
    {
        v.x = 0f;
        v.y = 0f;
        v.z = 0f;
    }
}
