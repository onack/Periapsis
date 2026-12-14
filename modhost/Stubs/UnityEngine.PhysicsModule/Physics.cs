// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 1610 (ADR-020): placeholders for the physics names a compiled mod refers to (type references into UnityEngine.PhysicsModule), so
// that a type whose fields or signatures mention them can load. Our sim has its own integrator and no physics bodies; nothing here moves
// anything. Slice 1 runs no code path that reads them.
namespace UnityEngine
{
    /// <summary>A physics body. Values are what the host last wrote; nothing integrates them.</summary>
    public sealed partial class Rigidbody : Component
    {
        public float mass { get; set; }

        /// <summary>Plan 1629: the spin limit, rad/s (kept [H]; the default the script reference gives).</summary>
        public float maxAngularVelocity { get; set; } = 7f;

        public Vector3 velocity { get; set; }

        public Vector3 angularVelocity { get; set; }

        public bool isKinematic { get; set; }

        /// <summary>Plan 1634 (DMagic): whether gravity acts on it (kept; our sim applies gravity).</summary>
        public bool useGravity { get; set; } = true;

        public Vector3 worldCenterOfMass => transform == null ? Vector3.zero : transform.position;

        /// <summary>
        /// Plan 1794: the forces the mods apply to this body, summed until the host takes them (<see cref="PeriapsisTakeForces"/>, read after each step).
        /// Kilonewtons and kilonewton metres, the original's units (its masses are tonnes); the torque is about the body's own position. Nothing integrates the
        /// body: the host hands the sum to the sim as the part's load.
        /// </summary>
        private Vector3 _periapsisForce;
        private Vector3 _periapsisTorque;
        private bool _periapsisQueued;
        private static readonly System.Collections.Generic.List<Rigidbody> _periapsisQueue = new();

        /// <summary>Plan 1794: the bodies that received a force since the last take, each once; the queue is cleared.</summary>
        public static System.Collections.Generic.List<Rigidbody> PeriapsisTakePending()
        {
            var pending = new System.Collections.Generic.List<Rigidbody>(_periapsisQueue);
            foreach (var body in pending)
                body._periapsisQueued = false;
            _periapsisQueue.Clear();
            return pending;
        }

        /// <summary>Plan 1794: the force (kN) and torque (kN m) applied to this body since it was last taken, then cleared.</summary>
        public (Vector3 Force, Vector3 Torque) PeriapsisTakeForces()
        {
            var r = (_periapsisForce, _periapsisTorque);
            _periapsisForce = Vector3.zero;
            _periapsisTorque = Vector3.zero;
            return r;
        }

        private void PeriapsisApply(Vector3 force, Vector3? position, ForceMode mode)
        {
            // Force: the value as given (kN). Acceleration: a change of speed, so the mass counts. Impulse and VelocityChange are spread over the fixed step [H].
            var dt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
            var m = mass > 0f ? mass : 1f;
            var scale = mode switch
            {
                ForceMode.Acceleration => m,
                ForceMode.Impulse => 1f / dt,
                ForceMode.VelocityChange => m / dt,
                _ => 1f,
            };
            var f = force * scale;
            _periapsisForce += f;
            if (position.HasValue && transform != null)
                _periapsisTorque += Vector3.Cross(position.Value - transform.position, f);
            if (!_periapsisQueued)
            {
                _periapsisQueued = true;
                _periapsisQueue.Add(this);
            }
        }

        public void AddForce(Vector3 force) => PeriapsisApply(force, null, ForceMode.Force);

        /// <summary>Plan 1634 (Firespitter): the body's position (its transform's; nothing integrates it).</summary>
        public Vector3 position
        {
            get => transform == null ? Vector3.zero : transform.position;
            set
            {
                if (transform != null)
                    transform.position = value;
            }
        }

        /// <summary>Plan 1634: linear drag (kept; our sim computes drag itself).</summary>
        public float drag { get; set; }

        /// <summary>Plan 1634: the velocity of a world point of the body: linear plus angular cross the arm from the centre of mass.</summary>
        public Vector3 GetPointVelocity(Vector3 worldPoint) => velocity + Vector3.Cross(angularVelocity, worldPoint - worldCenterOfMass);

        /// <summary>Plan 1634: wakes a sleeping body (no body sleeps here).</summary>
        public void WakeUp()
        {
        }

        public void AddForceAtPosition(Vector3 force, Vector3 position) => PeriapsisApply(force, position, ForceMode.Force);

        /// <summary>Plan 1631 (Near Future Electrical): a force of a kind (Plan 1794: summed for the host, see <see cref="PeriapsisTakeForces"/>).</summary>
        public void AddForce(Vector3 force, ForceMode mode) => PeriapsisApply(force, null, mode);

        public void AddForceAtPosition(Vector3 force, Vector3 position, ForceMode mode) => PeriapsisApply(force, position, mode);

        /// <summary>Plan 1794: a torque about the body's own position (kN m).</summary>
        public void AddTorque(Vector3 torque)
        {
            _periapsisTorque += torque;
            if (!_periapsisQueued)
            {
                _periapsisQueued = true;
                _periapsisQueue.Add(this);
            }
        }

        /// <summary>
        /// Plan 2332 (E2): a torque of a kind (the overhaul's rotation keeper). A <see cref="ForceMode.Force"/> torque is <see cref="AddTorque(Vector3)"/>;
        /// the other kinds need the body's inertia, which the host keeps, so they are not applied [H].
        /// </summary>
        public void AddTorque(Vector3 torque, ForceMode mode)
        {
            if (mode == ForceMode.Force)
                AddTorque(torque);
        }
    }

    /// <summary>Plan 1631: how a force is applied. Numbers [P] (the public script reference's values).</summary>
    public enum ForceMode
    {
        Force = 0,
        Impulse = 1,
        VelocityChange = 2,
        Acceleration = 5,
    }

    /// <summary>A collision shape (no collision is simulated through it).</summary>
    public partial class Collider : Component
    {
        public bool enabled { get; set; } = true;

        /// <summary>Plan 1634 (DMagic): the body the collider moves with (its own object's or a parent's).</summary>
        public Rigidbody attachedRigidbody => GetComponentInParent<Rigidbody>();
    }

    /// <summary>Plan 1631 (Near Future Electrical): a mesh-shaped collider (its flag kept).</summary>
    public partial class MeshCollider : Collider
    {
        public bool convex { get; set; }
    }

    /// <summary>Plan 1631 (Kerbal Actuators): a contact, as a collision callback gets it (none is made: nothing collides here).</summary>
    public class Collision
    {
        public Collider collider { get; internal set; }
    }

    /// <summary>Plan 1631: whether a joint axis is locked, limited or free. Numbers [P] (the public reference's order).</summary>
    public enum ConfigurableJointMotion
    {
        Locked = 0,
        Limited = 1,
        Free = 2,
    }

    /// <summary>
    /// Plan 1631 (Kerbal Actuators): a joint to another body. Nothing is constrained here; the native layer reads what the joint holds and links the
    /// vessels it joins (plan 1760). <see cref="PeriapsisChanged"/> is raised when a field that makes a link changes (set by the runtime, not a name a mod binds to).
    /// </summary>
    public partial class Joint : Component
    {
        private Rigidbody _connectedBody;

        /// <summary>Plan 1760: raised after the joint's connected body changes (a link is then re-read by the runtime).</summary>
        public static System.Action<Joint> PeriapsisChanged;

        public Rigidbody connectedBody
        {
            get => _connectedBody;
            set
            {
                _connectedBody = value;
                PeriapsisChanged?.Invoke(this);
            }
        }
    }

    /// <summary>Plan 1631 (Kerbal Actuators): a joint whose six axes are each locked, limited or free (kept).</summary>
    public partial class ConfigurableJoint : Joint
    {
        public ConfigurableJointMotion xMotion { get; set; }
        public ConfigurableJointMotion yMotion { get; set; }
        public ConfigurableJointMotion zMotion { get; set; }
        public ConfigurableJointMotion angularXMotion { get; set; }
        public ConfigurableJointMotion angularYMotion { get; set; }
        public ConfigurableJointMotion angularZMotion { get; set; }

        /// <summary>
        /// Plan 2123: the host's own mark on a joint it made as a part joint (a rigid bar between two parts, <c>PartJoint.Create</c>); not a name a mod binds to. A
        /// joint no mod configured has every axis locked too (the engine's default), so the axes alone do not say a mod meant a rigid link.
        /// </summary>
        public bool PeriapsisRigidBar;
    }

    /// <summary>The result of a ray cast.</summary>
    public struct RaycastHit
    {
        public Vector3 point { get; set; }

        public Vector3 normal { get; set; }

        public float distance { get; set; }

        public Collider collider { get; set; }

        public Transform transform => collider == null ? null : collider.transform;

        public Rigidbody rigidbody => collider == null ? null : collider.GetComponent<Rigidbody>();
    }

    /// <summary>
    /// Scene queries. No scene geometry exists in the compatibility layer; plan 1615: the host may answer a cast against the ground it knows
    /// (<see cref="PeriapsisGround"/>, set by the runtime; not a name any mod binds to). Without it every cast misses.
    /// </summary>
    public static partial class Physics
    {
        /// <summary>Plan 1762: a pair of colliders a mod asks not to collide (a cable's pieces). The stand-in's colliders take no part in a collision [H]: kept as no-op.</summary>
        public static void IgnoreCollision(Collider collider1, Collider collider2, bool ignore = true)
        {
        }

        /// <summary>
        /// Host hook: (origin, unit direction, max distance, layer mask) to the hit distance, the collider hit and the surface's normal (the way it faces, against the
        /// ray), or null for a miss. Plan 2140: the normal is the ground's own, not the reversed ray: a mod that turns a part to the surface (KIS's placement pointer)
        /// tilted it by the ray's slope otherwise, and the part sank into the ground on its low side.
        /// </summary>
        public static System.Func<Vector3, Vector3, float, int, (float Distance, Collider Collider, Vector3 Normal)?> PeriapsisGround;

        /// <summary>
        /// Plan 2119 (slice 3): the colliders a ray may hit besides the ground (the host's loaded parts' own, while a mod that casts at parts is in use), or null for none.
        /// Set by the runtime, not a name any mod binds to.
        /// </summary>
        public static System.Func<System.Collections.Generic.IEnumerable<Collider>> PeriapsisColliders;

        /// <summary>Whether a ray hits anything (the hit itself discarded): the background-simulation mod's form.</summary>
        public static bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, int layerMask) =>
            Raycast(origin, direction, out _, maxDistance, layerMask);

        public static bool Raycast(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance, int layerMask)
        {
            hitInfo = default;
            var dir = direction.normalized;
            var found = false;
            if (PeriapsisGround?.Invoke(origin, dir, maxDistance, layerMask) is { } hit)
            {
                hitInfo = new RaycastHit { point = origin + dir * hit.Distance, distance = hit.Distance, collider = hit.Collider, normal = hit.Normal };
                found = true;
            }
            if (PeriapsisColliders?.Invoke() is { } colliders)
            {
                var ray = new Ray(origin, dir);
                foreach (var collider in colliders)
                    if (OnMask(collider, layerMask) && collider.Raycast(ray, out var part, found ? hitInfo.distance : maxDistance) && (!found || part.distance < hitInfo.distance))
                    {
                        hitInfo = part;
                        found = true;
                    }
            }
            return found;
        }

        /// <summary>Whether the collider's object is on a layer the mask includes.</summary>
        private static bool OnMask(Collider collider, int layerMask) => collider != null && collider.gameObject != null && ((layerMask >> collider.gameObject.layer) & 1) != 0;

        /// <summary>
        /// Plan 2119 (slice 3): every hit along a ray, nearest first: the ground's and each of the host's part colliders' on the mask. (The engine's order is not
        /// defined; KIS sorts what it gets.)
        /// </summary>
        public static RaycastHit[] RaycastAll(Ray ray, float maxDistance, int layerMask)
        {
            var hits = new System.Collections.Generic.List<RaycastHit>();
            var dir = ray.direction.normalized;
            if (PeriapsisGround?.Invoke(ray.origin, dir, maxDistance, layerMask) is { } ground)
                hits.Add(new RaycastHit { point = ray.origin + dir * ground.Distance, distance = ground.Distance, collider = ground.Collider, normal = ground.Normal });
            if (PeriapsisColliders?.Invoke() is { } colliders)
                foreach (var collider in colliders)
                    if (OnMask(collider, layerMask) && collider.Raycast(new Ray(ray.origin, dir), out var part, maxDistance))
                        hits.Add(part);
            hits.Sort((a, b) => a.distance.CompareTo(b.distance));
            return hits.ToArray();
        }

        public static RaycastHit[] RaycastAll(Vector3 origin, Vector3 direction, float maxDistance, int layerMask) =>
            RaycastAll(new Ray(origin, direction), maxDistance, layerMask);

        public static bool Raycast(Ray ray, out RaycastHit hitInfo, float maxDistance, int layerMask) =>
            Raycast(ray.origin, ray.direction, out hitInfo, maxDistance, layerMask);

        public static bool Raycast(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance) =>
            Raycast(origin, direction, out hitInfo, maxDistance, -1);

        public static void IgnoreCollision(Collider collider1, Collider collider2)
        {
        }

        /// <summary>Plan 1634 (Firespitter): every hit along a ray (plan 2119: the ground's and, while the host gives them, the parts').</summary>
        public static RaycastHit[] RaycastAll(Ray ray, float maxDistance) => RaycastAll(ray, maxDistance, -1);
    }

    /// <summary>Plan 1634 (SystemHeat): one ray cast of a batch. A batch runs at once against the host's ground (<see cref="Physics.Raycast(Vector3, Vector3, out RaycastHit, float, int)"/>),
    /// one hit per command; a miss leaves the hit default (no collider), as the script reference documents [P].</summary>
    public struct RaycastCommand
    {
        public Vector3 from { get; set; }
        public Vector3 direction { get; set; }
        public float distance { get; set; }
        public int layerMask { get; set; }
        public int maxHits { get; set; }

        public RaycastCommand(Vector3 from, Vector3 direction, float distance = float.MaxValue, int layerMask = -5, int maxHits = 1)
        {
            this.from = from;
            this.direction = direction;
            this.distance = distance;
            this.layerMask = layerMask;
            this.maxHits = maxHits;
        }

        public static Unity.Jobs.JobHandle ScheduleBatch(Unity.Collections.NativeArray<RaycastCommand> commands, Unity.Collections.NativeArray<RaycastHit> results,
            int minCommandsPerJob, Unity.Jobs.JobHandle dependsOn = default)
        {
            for (var i = 0; i < commands.Length; i++)
            {
                var c = commands[i];
                // Each command owns maxHits result slots, in command order.
                var at = i * System.Math.Max(1, c.maxHits);
                if (at < results.Length)
                    results[at] = Physics.Raycast(c.from, c.direction, out var hit, c.distance, c.layerMask) ? hit : default;
            }
            return default;
        }
    }

    /// <summary>Plan 1634 (Firespitter's wheels): a spring of a joint or a wheel suspension (kept).</summary>
    public struct JointSpring
    {
        public float spring;
        public float damper;
        public float targetPosition;
    }

    /// <summary>Plan 1634: a wheel's tyre friction curve (kept; nothing rolls here). Defaults [P]: the public script reference's.</summary>
    public struct WheelFrictionCurve
    {
        public float extremumSlip { get; set; }
        public float extremumValue { get; set; }
        public float asymptoteSlip { get; set; }
        public float asymptoteValue { get; set; }
        public float stiffness { get; set; }
    }
}
