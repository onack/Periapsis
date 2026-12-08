// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using Periapsis.Data.Geometry;

namespace Periapsis.Data.Parts;

/// <summary>
/// Plan 2168: a table of per-part boxes or hull points (<see cref="PartExtentKey"/> keys) that also answers for a part drawn at another size than stock (a DLL module's rescale,
/// TweakScale). Such a part carries <c>sz=&lt;ratio&gt;</c> in its extent key (<see cref="PartExtentKey.WithSize"/>); a lookup of that key finds the stock entry the plain lookup would
/// find and returns it scaled by the ratio, kept so the second call costs a dictionary hit. Every other key goes to the table as it is.
/// </summary>
public sealed class ScaledPartTable<T> : IReadOnlyDictionary<string, T>
{
    private readonly IReadOnlyDictionary<string, T> _inner;
    private readonly Func<T, double, T> _scale;
    private readonly ConcurrentDictionary<string, (bool Found, T Value)> _derived = new(StringComparer.Ordinal);

    public ScaledPartTable(IReadOnlyDictionary<string, T> inner, Func<T, double, T> scale)
    {
        _inner = inner;
        _scale = scale;
    }

    public T this[string key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key);

    public IEnumerable<string> Keys => _inner.Keys;

    public IEnumerable<T> Values => _inner.Values;

    public int Count => _inner.Count;

    public bool ContainsKey(string key) => TryGetValue(key, out _);

    public bool TryGetValue(string key, out T value)
    {
        if (_inner.TryGetValue(key, out value!))
            return true;
        var at = key.LastIndexOf(PartExtentKey.SizeMarker, StringComparison.Ordinal);
        if (at <= 0 || (key[at - 1] != '~' && key[at - 1] != '|'))
        {
            value = default!;
            return false;
        }
        if (_derived.TryGetValue(key, out var kept))
        {
            value = kept.Value;
            return kept.Found;
        }
        var found = false;
        value = default!;
        if (double.TryParse(key.AsSpan(at + PartExtentKey.SizeMarker.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio) && ratio > 0)
        {
            var baseKey = key.Substring(0, at - 1);
            // The stock entry the plain lookup would take: the key without the size, else (a B9 entry the part has none of) the part's own key.
            if (_inner.TryGetValue(baseKey, out var stock) || (baseKey.IndexOf('~') is var tilde && tilde > 0 && _inner.TryGetValue(baseKey.Substring(0, tilde), out stock)))
            {
                value = _scale(stock, ratio);
                found = true;
            }
        }
        _derived[key] = (found, value);
        return found;
    }

    public IEnumerator<KeyValuePair<string, T>> GetEnumerator() => _inner.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>The extent box of a part scaled by <paramref name="ratio"/> about the part's origin (the faces' drag data is not part of the box and is kept).</summary>
    public static DragCube ScaleBox(DragCube cube, double ratio) => new(cube.Label, cube.Faces, cube.Centre * ratio, cube.Extent * ratio);

    /// <summary>
    /// Plan 2184: the drag cubes of a part scaled by <paramref name="ratio"/> about the part's origin: the box and the centre by the ratio, each face's area by its square
    /// and its length by the ratio (the coefficient is a shape number and is kept).
    /// </summary>
    public static PartDragCubes ScalePartCubes(PartDragCubes cubes, double ratio)
    {
        var scaled = new List<DragCube>(cubes.Cubes.Count);
        foreach (var cube in cubes.Cubes)
        {
            var faces = new List<DragCubeFace>(cube.Faces.Count);
            foreach (var face in cube.Faces)
                faces.Add(new DragCubeFace(face.Area * ratio * ratio, face.Coefficient, face.Length * ratio));
            scaled.Add(new DragCube(cube.Label, faces, cube.Centre * ratio, cube.Extent * ratio));
        }
        return new PartDragCubes(cubes.Url, scaled);
    }

    /// <summary>The hull points of a part scaled by <paramref name="ratio"/> about the part's origin.</summary>
    public static Vec3d[] ScaleHull(Vec3d[] points, double ratio)
    {
        var scaled = new Vec3d[points.Length];
        for (var i = 0; i < points.Length; i++)
            scaled[i] = points[i] * ratio;
        return scaled;
    }
}
