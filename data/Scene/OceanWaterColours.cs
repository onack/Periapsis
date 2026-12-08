// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Geometry;
using Periapsis.Data.Model;

namespace Periapsis.Data.Scene;

/// <summary>
/// Plan 2191: the sea colours of one stock ocean body. Red, green and blue each 0 to 1.
/// <see cref="Shallow"/> is the sea's own surface colour (the material's <c>_Color</c>), <see cref="Deep"/> the colour the material gives the sea
/// seen from its far side (<c>_ColorFromSpace</c>) [P: the deep stand-in; the sea shader's depth term is not decoded].
/// </summary>
public sealed record SeaColours(double[] Shallow, double[] Deep);

/// <summary>
/// Plan 2191: the stock ocean bodies' own sea colours, read from the ocean materials in <c>sharedassets9.assets</c> (docs/14 §7.6, §7.14.4). Each
/// "&lt;Body&gt;Ocean" GameObject carries a terrain (PQS) component whose <c>PPtr&lt;Material&gt;</c> fields name the sea material; the first same-file
/// material that is not the "Fallback" variant is the sea's (the fallback is the older shader's copy of the same colours). The home sea keeps the water
/// shader's own colours (plan 1623) and is not read.
/// </summary>
public static class OceanWaterColours
{
    /// <summary>The GameObject name suffix of a stock sea body's ocean root.</summary>
    public const string OceanSuffix = "Ocean";

    /// <summary>The material colour that is the sea's surface (the shallows).</summary>
    public const string ShallowProperty = "_Color";

    /// <summary>The material colour of the sea seen from its far side (the deep stand-in).</summary>
    public const string DeepProperty = "_ColorFromSpace";

    private const string FallbackSuffix = "Fallback";
    private const int MaterialClassId = 21;

    private static readonly object Gate = new();
    private static IReadOnlyDictionary<int, SeaColours> _byId = new Dictionary<int, SeaColours>();

    /// <summary>The colours read last (by body id); empty before a read or without an install.</summary>
    public static IReadOnlyDictionary<int, SeaColours> Current
    {
        get { lock (Gate) return _byId; }
    }

    /// <summary>The sea colours of a body, or null (the home sea, a body without a read, or no install).</summary>
    public static SeaColours? For(int bodyId)
    {
        lock (Gate)
            return _byId.TryGetValue(bodyId, out var c) ? c : null;
    }

    /// <summary>Keeps the colours of the last read for <see cref="For"/>.</summary>
    public static void Set(IReadOnlyDictionary<int, SeaColours> colours)
    {
        Guard.ThrowIfNull(colours);
        lock (Gate)
            _byId = colours;
    }

    /// <summary>
    /// The sea colours of every stock ocean body in <paramref name="sf"/> except the home body, by body id. A body whose ocean root or material is
    /// missing is left out (its water keeps the shader's colours).
    /// </summary>
    public static IReadOnlyDictionary<int, SeaColours> ReadAll(SerializedFile sf)
    {
        Guard.ThrowIfNull(sf);

        var byPathId = new Dictionary<long, ObjectEntry>(sf.Objects.Count);
        foreach (var o in sf.Objects)
            byPathId[o.PathId] = o;

        var result = new Dictionary<int, SeaColours>();
        foreach (var (obj, _) in sf.EnumerateByClassId(1))
        {
            var go = SceneGameObject.Parse(sf.ReadObjectBytes(obj));
            if (!go.Name.EndsWith(OceanSuffix, StringComparison.Ordinal))
                continue;
            var bodyName = go.Name[..^OceanSuffix.Length];
            if (!StockBodyConfigGenerator.BodyIdByName.TryGetValue(bodyName, out var bodyId) || bodyId == BiomeSurfaceRules.HomeBodyId)
                continue;

            var colours = ReadSeaColours(sf, byPathId, go);
            if (colours is not null)
                result[bodyId] = colours;
        }
        return result;
    }

    private static SeaColours? ReadSeaColours(SerializedFile sf, Dictionary<long, ObjectEntry> byPathId, SceneGameObject go)
    {
        foreach (var (fid, pid) in go.Components)
        {
            if (fid != 0 || !byPathId.TryGetValue(pid, out var comp))
                continue;
            if (!CelestialBodyReader.MatchesScript(sf, comp, ProceduralTerrainReader.PqsScriptId))
                continue;

            var bytes = sf.ReadObjectBytes(comp);
            // A PPtr<Material> is 12 bytes: int32 file id 0 (this file) and an int64 path id. Only the path ids that name a Material count.
            for (int i = 0; i + 12 <= bytes.Length; i++)
            {
                if (BitConverter.ToInt32(bytes, i) != 0)
                    continue;
                long pathId = BitConverter.ToInt64(bytes, i + 4);
                if (!byPathId.TryGetValue(pathId, out var mat) || mat.TypeId < 0 || mat.TypeId >= sf.Types.Count || sf.Types[mat.TypeId].ClassId != MaterialClassId)
                    continue;
                var matBytes = sf.ReadObjectBytes(mat);
                if (ReadName(matBytes).EndsWith(FallbackSuffix, StringComparison.Ordinal))
                    continue;
                var material = SceneMaterial.Parse(matBytes);
                if (material is null)
                    continue;
                var shallow = Colour(material, ShallowProperty);
                var deep = Colour(material, DeepProperty);
                if (shallow is null || deep is null)
                    continue;
                return new SeaColours(shallow, deep);
            }
        }
        return null;
    }

    private static double[]? Colour(SceneMaterial material, string property)
    {
        foreach (var (name, r, g, b, _) in material.Colours)
            if (name == property)
                return new double[] { r, g, b };
        return null;
    }

    private static string ReadName(byte[] bytes)
    {
        int length = new LittleEndianReader(bytes, 0).ReadInt32();
        return length is >= 0 and <= 256 && bytes.Length >= 4 + length ? Encoding.ASCII.GetString(bytes, 4, length) : "";
    }
}
