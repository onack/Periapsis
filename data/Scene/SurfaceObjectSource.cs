// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;

namespace Periapsis.Data.Scene;

/// <summary>A named marker node inside an object's tree, in the object's own local numbers (docs/17 §13.5).</summary>
/// <param name="Position">Position relative to the object's root (the root's own transform is excluded: placement replaces it).</param>
/// <param name="AxisX">Image of the marker's local +X in the root's axes (unit).</param>
/// <param name="AxisZ">Image of the marker's local +Z in the root's axes (unit).</param>
public sealed record SurfaceObjectMarker(string Name, (double X, double Y, double Z) Position, (double X, double Y, double Z) AxisX, (double X, double Y, double Z) AxisZ);

/// <summary>
/// The placed surface objects of the install (docs/17 §13) and their object trees, opened from <c>sharedassets9.assets</c> like
/// <see cref="FacilitySiteSource"/> (file-backed). Not thread-safe: one extraction at a time.
/// </summary>
public sealed class SurfaceObjectSource
{
    private readonly FacilityModelExtractor _extractor;

    /// <summary>The <c>KSP_x64_Data</c> directory (stream files and external assets resolve against it).</summary>
    public string DataDirectory { get; }

    /// <summary>Every record with a place on a body, in file order (prefab roots excluded).</summary>
    public IReadOnlyList<SurfaceObjectRecord> Records { get; }

    private SurfaceObjectSource(string dataDirectory, string path, SerializedFile file, IReadOnlyList<SurfaceObjectRecord> records)
    {
        DataDirectory = dataDirectory;
        Records = records;
        _extractor = new FacilityModelExtractor(dataDirectory, path, file, new AssetWorkspace(dataDirectory)) { IncludeSkin = true, IncludeAnimation = true };
    }

    /// <summary>Opens the install's surface objects; null when <c>sharedassets9.assets</c> is missing or holds none.</summary>
    /// <param name="installRoot">The install root (the folder that holds <c>KSP_x64_Data</c>).</param>
    /// <param name="keep">Plan 2332 (slice O): when given, only the records it accepts are kept (the realism home body's removed objects are left out this way).</param>
    public static SurfaceObjectSource? Open(string installRoot, Func<SurfaceObjectRecord, bool>? keep = null)
    {
        if (string.IsNullOrEmpty(installRoot))
            return null;
        var dataDirectory = Periapsis.Data.Content.InstallLayout.DataDirectory(installRoot);
        var path = Path.Combine(dataDirectory, "sharedassets9.assets");
        if (!File.Exists(path))
            return null;
        var records = SurfaceObjectCatalogue.ReadInstall(installRoot);
        if (records is null || records.Count == 0)
            return null;
        if (keep is not null)
            records = records.Where(keep).ToList();
        return new SurfaceObjectSource(dataDirectory, path, SerializedFile.Open(path), records);
    }

    /// <summary>Extracts one object's tree (meshes, colliders, materials, textures).</summary>
    public FacilityModelResult Extract(SurfaceObjectRecord record)
    {
        // Plan 601: the extractor keeps caches, and a head extracts on a worker (the next object of a body) while the main thread may resolve a launch site: one at a time.
        lock (_extractor)
            return _extractor.Extract(record.GameObjectPathId);
    }

    /// <summary>
    /// Finds the first node named <paramref name="markerName"/> in an extracted tree, with its pose composed down from the root (rotation and
    /// scale included, the root's own transform left out). Null when there is none.
    /// </summary>
    public static SurfaceObjectMarker? FindMarker(ObjectNode root, string markerName)
    {
        Guard.ThrowIfNull(root);
        var identity = new[] { 1.0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };
        return Search(root, identity, true, markerName);
    }

    private static SurfaceObjectMarker? Search(ObjectNode node, double[] parent, bool isRoot, string markerName)
    {
        var world = isRoot ? parent : Compose(parent, node);
        if (!isRoot && node.Name == markerName)
        {
            var x = Normalize(world[0], world[1], world[2]);
            var z = Normalize(world[6], world[7], world[8]);
            return new SurfaceObjectMarker(node.Name, (world[9], world[10], world[11]), x, z);
        }
        foreach (var child in node.Children)
        {
            if (Search(child, world, false, markerName) is { } found)
                return found;
        }
        return null;
    }

    private static (double, double, double) Normalize(double x, double y, double z)
    {
        var l = Math.Sqrt(x * x + y * y + z * z);
        return l > 0 ? (x / l, y / l, z / l) : (0, 0, 0);
    }

    /// <summary>Parent matrix (3 columns of 3, then the translation) times the node's local TRS.</summary>
    private static double[] Compose(double[] p, ObjectNode n)
    {
        double x = n.Rotation[0], y = n.Rotation[1], z = n.Rotation[2], w = n.Rotation[3];
        double[] r =
        {
            1 - 2 * (y * y + z * z), 2 * (x * y + z * w), 2 * (x * z - y * w),
            2 * (x * y - z * w), 1 - 2 * (x * x + z * z), 2 * (y * z + x * w),
            2 * (x * z + y * w), 2 * (y * z - x * w), 1 - 2 * (x * x + y * y),
        };
        for (var c = 0; c < 3; c++)
        {
            for (var i = 0; i < 3; i++)
                r[c * 3 + i] *= n.Scale[c];
        }
        var o = new double[12];
        for (var c = 0; c < 3; c++)
        {
            for (var i = 0; i < 3; i++)
                o[c * 3 + i] = p[i] * r[c * 3] + p[3 + i] * r[c * 3 + 1] + p[6 + i] * r[c * 3 + 2];
        }
        for (var i = 0; i < 3; i++)
            o[9 + i] = p[9 + i] + p[i] * n.Position[0] + p[3 + i] * n.Position[1] + p[6 + i] * n.Position[2];
        return o;
    }
}
