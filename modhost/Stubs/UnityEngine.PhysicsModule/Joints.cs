// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 1751 (Kerbal Attachment System): the joint types and members KAS's DLL names, so its winch, strut and pipe types load. Placeholders as the rest of
// this assembly: a joint holds what a mod wrote and joins nothing; our sim has no constraint between bodies, so a winch's cable or a strut does not pull
// on the craft. Numbers and names are the public script reference's; the members are only those KAS's DLL references (its census, plan 1751).
namespace UnityEngine
{
    /// <summary>Plan 1751: a joint's shared members (kept; nothing is constrained).</summary>
    public partial class Joint
    {
        public Vector3 anchor { get; set; }

        public Vector3 axis { get; set; }

        public Vector3 connectedAnchor { get; set; }

        public bool autoConfigureConnectedAnchor { get; set; }

        public float breakForce { get; set; } = float.PositiveInfinity;

        public float breakTorque { get; set; } = float.PositiveInfinity;

        public bool enableCollision { get; set; }

        public bool enablePreprocessing { get; set; } = true;
    }

    /// <summary>Plan 1751: a drive of one joint axis (a spring to a target position, with a damper and a force cap).</summary>
    public struct JointDrive
    {
        public float positionSpring { get; set; }

        public float positionDamper { get; set; }

        public float maximumForce { get; set; }
    }

    /// <summary>Plan 1751: a soft limit of one joint axis.</summary>
    public struct SoftJointLimit
    {
        public float limit { get; set; }

        public float bounciness { get; set; }

        public float contactDistance { get; set; }
    }

    /// <summary>Plan 1751: the spring of a soft limit.</summary>
    public struct SoftJointLimitSpring
    {
        public float spring { get; set; }

        public float damper { get; set; }
    }

    /// <summary>Plan 1751: the joint's drives, limits and targets (kept; nothing is driven).</summary>
    public partial class ConfigurableJoint
    {
        public JointDrive xDrive { get; set; }

        public JointDrive yDrive { get; set; }

        public JointDrive zDrive { get; set; }

        public JointDrive angularXDrive { get; set; }

        public JointDrive angularYZDrive { get; set; }

        /// <summary>Plan 2332: the combined rotation drive (the joint mod sets it). Kept; nothing is driven.</summary>
        public JointDrive slerpDrive { get; set; }

        private SoftJointLimit _linearLimit;

        /// <summary>Plan 1760: a change raises <see cref="Joint.PeriapsisChanged"/> (a limit is a rest length of the link it makes).</summary>
        public SoftJointLimit linearLimit
        {
            get => _linearLimit;
            set
            {
                _linearLimit = value;
                PeriapsisChanged?.Invoke(this);
            }
        }

        public SoftJointLimit angularYLimit { get; set; }

        public SoftJointLimit angularZLimit { get; set; }

        public SoftJointLimit lowAngularXLimit { get; set; }

        public SoftJointLimit highAngularXLimit { get; set; }

        public SoftJointLimitSpring linearLimitSpring { get; set; }

        public SoftJointLimitSpring angularXLimitSpring { get; set; }

        public SoftJointLimitSpring angularYZLimitSpring { get; set; }

        public Vector3 secondaryAxis { get; set; }

        public Vector3 targetAngularVelocity { get; set; }

        public Quaternion targetRotation { get; set; } = Quaternion.identity;
    }

    /// <summary>Plan 1751: a joint that holds two bodies at a fixed relative pose (kept; nothing is held).</summary>
    public partial class FixedJoint : Joint
    {
    }

    /// <summary>Plan 2367: a hinge joint (ROLib's rotating tank adds one with <c>AddComponent</c> and sets the base joint members on it). Kept; nothing
    /// is held. It is not one of the joint kinds the native layer links vessels by (`NativeModuleProvider.VesselLinks`), so it joins nothing.</summary>
    public partial class HingeJoint : Joint
    {
    }

    /// <summary>Plan 1751: a joint that pulls two bodies towards a rest distance (kept; nothing is pulled).</summary>
    public partial class SpringJoint : Joint
    {
        public float spring { get; set; }

        public float damper { get; set; }

        public float minDistance { get; set; }

        private float _maxDistance;

        /// <summary>Plan 1760: a change raises <see cref="Joint.PeriapsisChanged"/> (the rest length of the link it makes).</summary>
        public float maxDistance
        {
            get => _maxDistance;
            set
            {
                _maxDistance = value;
                PeriapsisChanged?.Invoke(this);
            }
        }

        public float tolerance { get; set; }
    }

    /// <summary>Plan 1751: a collider's trigger flag and the nearest point of its shape (none is kept: the object's position [H]).</summary>
    public partial class Collider
    {
        private bool _isTrigger;

        public bool isTrigger
        {
            get => _isTrigger;
            set
            {
                _isTrigger = value;
                // Plan 2125: the trigger colliders a mod made (KAS's connector has one the person's reach enters) are kept for the host's trigger messages.
                lock (PeriapsisTriggers)
                {
                    if (value)
                    {
                        if (!PeriapsisTriggers.Contains(this))
                            PeriapsisTriggers.Add(this);
                    }
                    else
                        PeriapsisTriggers.Remove(this);
                }
            }
        }

        /// <summary>Plan 2125: every collider that was marked a trigger and has not been unmarked (a destroyed one is dropped by the host's pump).</summary>
        public static readonly System.Collections.Generic.List<Collider> PeriapsisTriggers = new System.Collections.Generic.List<Collider>();

        public Vector3 ClosestPoint(Vector3 position) => ClosestPointOnBounds(position);
    }
}
