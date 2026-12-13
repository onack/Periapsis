// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 2340: the engine members the hangar extender (FShangarExtender) binds to beside those other mods already needed (docs/analysis-tools/modsigs on
// HangerExtenderExtended.dll). All are stored as set; nothing is drawn from them here.
namespace UnityEngine
{
    public partial class Camera
    {
        private float[] _layerCullDistances = new float[32];

        /// <summary>Plan 2340: the per-layer cull distances (32 layers, 0 = the far plane) [P: the script reference]. The array itself is returned, so a
        /// mod that scales its entries in place keeps them.</summary>
        public float[] layerCullDistances
        {
            get => _layerCullDistances;
            set => _layerCullDistances = value ?? new float[32];
        }
    }

    public sealed partial class GameObject
    {
        /// <summary>Plan 2340: the static-batching flag. Stored as set [H].</summary>
        public bool isStatic { get; set; }
    }

    public partial class Mesh
    {
        /// <summary>Plan 2340: a hint that the mesh changes often. Nothing to do here [H].</summary>
        public void MarkDynamic()
        {
        }
    }
}
