// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Bundles;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2031: the serialized-file versions of the install's UnityFS bundles. Version 15 (Unity 5.4, KerbalEngineer's four bundles and the stock
/// <c>squadcorefx.ksp</c>) was refused before; these tests read it from the install (docs/08 §1.5 for the version 15 layout).
/// </summary>
[Trait("Tier", "Install")]
public sealed class BundleSerializedVersion2031Tests
{
    private readonly ITestOutputHelper _out;

    public BundleSerializedVersion2031Tests(ITestOutputHelper output) => _out = output;

    private static bool IsUnityFs(string path)
    {
        Span<byte> head = stackalloc byte[7];
        using var s = File.OpenRead(path);
        return s.Read(head) == 7 && System.Text.Encoding.ASCII.GetString(head) == "UnityFS";
    }

    /// <summary>Every UnityFS bundle under the install's GameData opens and lists its objects: the census by serialized version, with the failures.</summary>
    [ModFact("KerbalEngineer")]
    public void Every_bundle_of_serialized_version_15_to_21_opens_and_lists_its_objects()
    {
        var gameData = Path.Combine(ModTier.RootRequired("KerbalEngineer"), "GameData");
        var files = Directory.EnumerateFiles(gameData, "*", SearchOption.AllDirectories).Where(IsUnityFs).OrderBy(f => f, StringComparer.Ordinal).ToList();
        var byVersion = new SortedDictionary<uint, int>();
        var failures = new List<string>();
        var v15 = new List<string>();
        long objects = 0;
        // Plan 2218: the bundles are independent, so they are read four at a time and added up in file order after.
        var read = new (uint Version, int Objects, string? Unity, string? Failure)[files.Count];
        Parallel.For(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            try
            {
                var b = BundleFile.Read(files[i]);
                read[i] = (b.SerializedVersion, b.Objects.Count, b.UnityVersion, null);
            }
            catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentOutOfRangeException)
            {
                read[i] = (0, 0, null, $"{e.Message} @ {string.Join(" < ", (e.StackTrace ?? "").Split('\n').Take(3).Select(l => l.Trim()))}");
            }
        });
        for (var i = 0; i < files.Count; i++)
        {
            var rel = Path.GetRelativePath(gameData, files[i]).Replace('\\', '/');
            var r = read[i];
            if (r.Failure is not null)
            {
                failures.Add($"{rel}: {r.Failure}");
                continue;
            }
            objects += r.Objects;
            byVersion[r.Version] = byVersion.GetValueOrDefault(r.Version) + 1;
            if (r.Version == 15)
                v15.Add($"{rel} ({r.Unity}, {r.Objects} objects)");
        }
        _out.WriteLine($"UnityFS bundles {files.Count}; read {files.Count - failures.Count}; objects listed {objects}");
        foreach (var (v, n) in byVersion)
            _out.WriteLine($"  serialized version {v}: {n} bundles");
        foreach (var s in v15)
            _out.WriteLine("  version 15: " + s);
        foreach (var s in failures)
            _out.WriteLine("  NOT READ: " + s);
        Assert.Empty(failures);
        Assert.True(files.Count >= 200, $"only {files.Count} bundles found under {gameData}");
        // The four KerbalEngineer bundles are the version 15 mod bundles (plan 2031's census: 4 of 4 mod bundles of version 15).
        Assert.Equal(4, v15.Count(s => s.StartsWith("KerbalEngineer/", StringComparison.Ordinal)));
    }

    /// <summary>KerbalEngineer's toolbar button (<c>buildAppLauncher</c>) takes its icon from the <c>app-launcher-icon</c> texture in its images bundle.</summary>
    [ModFact("KerbalEngineer")]
    public void Kerbal_engineer_app_launcher_icon_texture_decodes()
    {
        var path = Path.Combine(ModTier.RootRequired("KerbalEngineer"), "GameData", "KerbalEngineer", "AssetBundles", "images");
        var b = BundleFile.Read(path);
        Assert.Equal(15u, b.SerializedVersion);
        var texture = Assert.Single(b.Objects, o => o.TypeName == "Texture2D" && o.Name == "app-launcher-icon");
        var decoded = BundleTextures.Decode(b, texture);
        Assert.NotNull(decoded);
        _out.WriteLine($"app-launcher-icon: {decoded.Width}x{decoded.Height}, format {decoded.Format}, {decoded.Rgba.Length} bytes");
        Assert.True(decoded.Width > 0 && decoded.Height > 0);
        Assert.Equal(decoded.Width * decoded.Height * 4, decoded.Rgba.Length);
        // An icon has some opaque pixels: a decode of the wrong bytes comes out flat or transparent.
        var opaque = Enumerable.Range(0, decoded.Width * decoded.Height).Count(i => decoded.Rgba[i * 4 + 3] > 0);
        Assert.True(opaque > decoded.Width * decoded.Height / 10, $"{opaque} opaque pixels of {decoded.Width * decoded.Height}");
    }

    /// <summary>
    /// Plan 2031: in a version 15 file a MonoBehaviour's type has a negative class id and its object record says 114: the object's class and its type's name agree
    /// (the prefabs bundle has 21 types and 195 objects, 74 of them MonoBehaviours).
    /// </summary>
    [ModFact("KerbalEngineer")]
    public void Version_15_monobehaviours_keep_their_class_and_type_name()
    {
        var path = Path.Combine(ModTier.RootRequired("KerbalEngineer"), "GameData", "KerbalEngineer", "AssetBundles", "prefabs");
        var b = BundleFile.Read(path);
        Assert.Equal(15u, b.SerializedVersion);
        Assert.Equal(195, b.Objects.Count);
        var behaviours = b.Objects.Where(o => o.TypeName == "MonoBehaviour").ToList();
        _out.WriteLine($"prefabs: {b.Objects.Count} objects, {behaviours.Count} MonoBehaviours, classes {string.Join(",", b.Objects.Select(o => o.ClassId).Distinct().OrderBy(c => c))}");
        Assert.NotEmpty(behaviours);
        Assert.All(behaviours, o => Assert.Equal(114, o.ClassId));
        Assert.All(b.Objects.Where(o => o.TypeName != "MonoBehaviour"), o => Assert.NotEqual(114, o.ClassId));
    }
}
