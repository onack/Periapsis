// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

namespace UnityEngine
{
    // The physics members a procedural fairing mod calls (its auto struts and its payload shielding), from its DLL's metadata.

    public partial class Physics
    {
        /// <summary>The colliders touching a sphere; the stand-in keeps no collider volumes, so none [H].</summary>
        public static Collider[] OverlapSphere(Vector3 position, float radius, int layerMask) => System.Array.Empty<Collider>();
    }

    public partial class ConfigurableJoint
    {
        /// <summary>The joint's projection distance and angle (kept; nothing is projected).</summary>
        public float projectionDistance { get; set; } = 0.1f;

        public float projectionAngle { get; set; } = 180f;
    }
}
