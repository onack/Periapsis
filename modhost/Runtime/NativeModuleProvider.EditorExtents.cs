// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using UnityEngine;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2340: the editor's limit objects (<c>EditorBounds</c>, <c>EditorCamera</c>, <c>VABCamera</c>, <c>SPHCamera</c>, the switch button and a stand-in
/// building: a hall root with one drawn mesh, and its scenery root) are made when the editor scene starts, before the scene's addons, with fixed seed values,
/// and destroyed when it ends. A mod that widens the editor (the hangar extender) finds and scales them; <see cref="EditorLimits"/> reads them back as factors
/// on the seeds, which the head applies to its own room frame. The seeds are the host's [H]: only their ratios leave the layer.
/// </summary>
public sealed partial class NativeModuleProvider
{
    // Seeds [H]: any positive values do, the head reads ratios. Sizes are full box sizes in metres.
    private static readonly Vector3 SeedConstructionCentre = new(0f, 15f, 0f);
    private static readonly Vector3 SeedConstructionSize = new(30f, 30f, 30f);
    private const float SeedCameraMin = 3f, SeedCameraMax = 35f, SeedCameraStart = 15f, SeedCameraHeight = 30f, SeedDisplace = 15f, SeedFar = 1000f;

    /// <summary>The names the original's buildings carry [P: the hangar extender matches its roots by these names, lowercased].</summary>
    private const string HallRootName = "VABlvl3", SceneryRootName = "VABscenery";

    private readonly List<GameObject> _editorExtentObjects = new();
    private EditorBounds? _editorBounds;
    private VABCamera? _vabCamera;
    private SPHCamera? _sphCamera;
    private Transform? _hallRoot;
    private Renderer? _hallRenderer;

    /// <summary>Makes the editor's limit objects with their seeds (the old ones go first). Called as the editor scene starts, before its addons.</summary>
    private void MakeEditorExtents(NativeWorld world)
    {
        DestroyEditorExtents(world);
        var boundsObject = new GameObject("EditorBounds");
        _editorBounds = boundsObject.AddComponent<EditorBounds>();
        _editorBounds.constructionBounds = new Bounds(SeedConstructionCentre, SeedConstructionSize);
        _editorBounds.cameraOffsetBounds = new Bounds(SeedConstructionCentre, SeedConstructionSize);
        _editorBounds.cameraMinDistance = SeedCameraMin;
        _editorBounds.cameraMaxDistance = SeedCameraMax;
        _editorBounds.cameraStartDistance = SeedCameraStart;
        EditorBounds.Instance = _editorBounds;

        var cameraObject = new GameObject("EditorCamera");
        var editorCamera = cameraObject.AddComponent<EditorCamera>();
        editorCamera.cam = cameraObject.AddComponent<Camera>();
        editorCamera.cam.farClipPlane = SeedFar;
        EditorCamera.Instance = editorCamera;
        _vabCamera = cameraObject.AddComponent<VABCamera>();
        _vabCamera.maxDistance = SeedCameraMax;
        _vabCamera.maxHeight = SeedCameraHeight;
        _sphCamera = cameraObject.AddComponent<SPHCamera>();
        _sphCamera.maxDistance = SeedCameraMax;
        _sphCamera.maxHeight = SeedCameraHeight;
        _sphCamera.maxDisplaceX = SeedDisplace;
        _sphCamera.maxDisplaceZ = SeedDisplace;

        var hall = new GameObject(HallRootName);
        var shell = new GameObject("hall");
        shell.transform.parent = hall.transform;
        shell.AddComponent<MeshFilter>();
        _hallRenderer = shell.AddComponent<MeshRenderer>();
        _hallRoot = hall.transform;
        var scenery = new GameObject(SceneryRootName);

        var switchObject = new GameObject("switchEditorBtn");
        if (EditorLogic.fetch != null)
            EditorLogic.fetch.switchEditorBtn = switchObject.AddComponent<UnityEngine.UI.Button>();

        _editorExtentObjects.AddRange(new[] { boundsObject, cameraObject, hall, scenery, switchObject });
    }

    /// <summary>Destroys the editor's limit objects (the editor scene ended).</summary>
    private void DestroyEditorExtents(NativeWorld world)
    {
        foreach (var go in _editorExtentObjects)
            if (go != null)
                world.Runtime.DestroyNow(go);
        _editorExtentObjects.Clear();
        _editorBounds = null;
        _vabCamera = null;
        _sphCamera = null;
        _hallRoot = null;
        _hallRenderer = null;
        EditorBounds.Instance = null;
        EditorCamera.Instance = null;
    }

    /// <inheritdoc />
    public ExternalEditorLimits EditorLimits
    {
        get
        {
            if (_scene != ExternalScene.Editor || _editorBounds == null)
                return ExternalEditorLimits.Identity;
            var b = _editorBounds;
            var size = b.constructionBounds.extents * 2f;
            var vab = _vabCamera != null ? _vabCamera.maxHeight / (double)SeedCameraHeight : 0.0;
            var sph = _sphCamera != null ? _sphCamera.maxHeight / (double)SeedCameraHeight : 0.0;
            var height = _vabCamera == null && _sphCamera == null ? 1.0 : Math.Max(vab, sph);
            var scale = _hallRoot != null ? _hallRoot.localScale.y : 1f;
            var limits = new ExternalEditorLimits(
                b.cameraMaxDistance / SeedCameraMax, b.cameraMinDistance / SeedCameraMin, height,
                size.x / SeedConstructionSize.x, size.y / SeedConstructionSize.y, size.z / SeedConstructionSize.z,
                scale, _hallRenderer != null && !_hallRenderer.enabled);
            return limits.IsIdentity ? ExternalEditorLimits.Identity : limits;
        }
    }
}
