// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections;
using System.Reflection;
using System.Text;
using Periapsis.Data.Scene;
using Periapsis.Data.Science;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2282: the body readers of <c>sharedassets9.assets</c> open the file with only their classes' objects read
/// (<see cref="SerializedFile.OpenClasses"/>), not the whole 527 MB file as one array. Each reader must give the same result
/// on that projection as on a whole-file parse. Install-backed: reports Skipped without the install.
/// </summary>
[Trait("Tier", "Install")]
public class SerializedFileClassProjectionTests
{
    [InstallFact]
    public void Body_readers_give_the_same_results_on_the_class_projection_as_on_the_whole_file()
    {
        var path = Path.Combine(KspCorpus.KspDataDirectoryRequired, "sharedassets9.assets");
        Assert.True(File.Exists(path), "sharedassets9.assets not found");

        using var projected = SerializedFile.OpenClasses(path, SerializedFile.BodyObjectClasses);
        var whole = SerializedFile.Parse(File.ReadAllBytes(path));

        // Plan 2282 measured 396 MiB of 526 MiB: the biome maps and the two scene-map scripts are most of the MonoBehaviour bytes, and the readers need them.
        var projectedBytes = projected.Objects.Sum(o => (long)o.ByteSize);
        var wholeBytes = whole.Objects.Sum(o => (long)o.ByteSize);
        Assert.True(projectedBytes < wholeBytes, $"projection {projectedBytes} object bytes of {wholeBytes}");
        Assert.All(projected.Objects, o => Assert.Contains(projected.Types[o.TypeId].ClassId, SerializedFile.BodyObjectClasses));

        var expected = Read(whole);
        var actual = Read(projected);
        for (var i = 0; i < expected.Length; i++)
        {
            var want = Dump(expected[i].Value);
            var got = Dump(actual[i].Value);
            if (want == got)
                continue;
            var at = 0;
            while (at < Math.Min(want.Length, got.Length) && want[at] == got[at])
                at++;
            Assert.Fail($"reader {expected[i].Name} differs on the projection at {at}: whole [{Excerpt(want, at)}] projection [{Excerpt(got, at)}]");
        }
    }

    /// <summary>The results of every reader the boot path runs on the file, named, in a fixed order.</summary>
    private static (string Name, object? Value)[] Read(SerializedFile sf) =>
    [
        ("ReadBodies", CelestialBodyReader.ReadBodies(sf)),
        ("ReadAtmospheres", AtmosphereReader.ReadAtmospheres(sf)),
        ("ReadShells", AtmosphereVisualReader.ReadShells(sf)),
        ("ReadLimits", BodyWarpLimitsReader.ReadLimits(sf)),
        ("ReadRotations", BodyRotationReader.ReadRotations(sf)),
        ("HeightMaps", BodyHeightMapCatalog.ReadAll(sf)),
        ("LaunchSiteDecals", LaunchSiteDecalCatalog.ReadAll(sf)),
        ("OceanColours", OceanWaterColours.ReadAll(sf)),
        ("ProceduralTerrain", ProceduralTerrainReader.ReadMaplessBodies(sf)),
        ("Biomes", BiomeCatalogue.Build(sf).Bindings),
        ("ScienceValues", BodyScienceReader.Read(sf)),
    ];

    /// <summary>
    /// A canonical text of a reader's result: public properties and fields by name, collections item by item. Positions in the file
    /// (the object starts and ends a result may carry) are left out: they are the one thing the projection changes, by design.
    /// </summary>
    private static string Dump(object? value)
    {
        var sb = new StringBuilder();
        Append(sb, value, 0);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, object? value, int depth)
    {
        if (value is null)
        {
            sb.Append("null");
            return;
        }
        if (depth > 24)
        {
            sb.Append("...");
            return;
        }
        var type = value.GetType();
        if (type.IsPrimitive || value is string || value is decimal || type.IsEnum)
        {
            sb.Append(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        if (value is IDictionary dictionary)
        {
            sb.Append('{');
            foreach (DictionaryEntry e in dictionary)
            {
                Append(sb, e.Key, depth + 1);
                sb.Append(':');
                Append(sb, e.Value, depth + 1);
                sb.Append(',');
            }
            sb.Append('}');
            return;
        }
        if (value is IEnumerable enumerable && value is not string)
        {
            sb.Append('[');
            foreach (var item in enumerable)
            {
                Append(sb, item, depth + 1);
                sb.Append(',');
            }
            sb.Append(']');
            return;
        }
        sb.Append(type.Name).Append('(');
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || IsPosition(p.Name))
                continue;
            sb.Append(p.Name).Append('=');
            Append(sb, p.GetValue(value), depth + 1);
            sb.Append(';');
        }
        foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (IsPosition(f.Name))
                continue;
            sb.Append(f.Name).Append('=');
            Append(sb, f.GetValue(value), depth + 1);
            sb.Append(';');
        }
        sb.Append(')');
    }

    private static string Excerpt(string text, int at) =>
        text.Substring(Math.Max(0, at - 60), Math.Min(120, text.Length - Math.Max(0, at - 60)));

    private static bool IsPosition(string name) =>
        name.Contains("Start", StringComparison.Ordinal) || name.Contains("End", StringComparison.Ordinal) || name.Contains("Offset", StringComparison.Ordinal);
}
