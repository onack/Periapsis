// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Scene;

namespace Periapsis.ModHost.Native.Bodies;

/// <summary>
/// Plan 1645: a planet pack's height map modifier (<c>VertexHeightMap { map, offset, deformity }</c>): <c>offset + deformity x grey</c> with the grey value of
/// the map in 0..1, read bilinearly at the point [P: the modifier's documented meaning; the map is laid out like the stock elevation maps
/// (<see cref="EquirectMap"/>, rows bottom first as the bundle stores them), checked by the pack's own colour map lining up in the harness pictures].
/// </summary>
public sealed class HeightMapTerm : ProceduralHeightTerm
{
    private readonly ushort[] _grey;
    private readonly double _full;
    private readonly ushort _max;
    private readonly ulong _hash;

    public HeightMapTerm(int order, int width, int height, byte[] grey, double offsetMetres, double deformityMetres)
        : this(order, width, height, Array.ConvertAll(grey ?? throw new ArgumentNullException(nameof(grey)), b => (ushort)b), 255.0, offsetMetres, deformityMetres)
    {
    }

    /// <summary>
    /// Plan 2332 slice D: a 16-bit map (the realism set's height maps are 16-bit luminance; 8 bits would put the home body's ground in steps of about 77 m).
    /// The grey value is <paramref name="grey"/> / 65,535.
    /// </summary>
    public HeightMapTerm(int order, int width, int height, ushort[] grey, double offsetMetres, double deformityMetres)
        : this(order, width, height, grey, 65535.0, offsetMetres, deformityMetres)
    {
    }

    private HeightMapTerm(int order, int width, int height, ushort[] grey, double full, double offsetMetres, double deformityMetres) : base(order)
    {
        if (width <= 0 || height <= 0 || grey.Length != width * height)
            throw new ArgumentException("height map size does not match its bytes");
        Width = width;
        Height = height;
        _grey = grey;
        _full = full;
        OffsetMetres = offsetMetres;
        DeformityMetres = deformityMetres;
        ulong h = 14695981039346656037UL;
        ushort max = 0;
        foreach (var b in grey)
        {
            h = (h ^ b) * 1099511628211UL;
            if (b > max) max = b;
        }
        _hash = full > 255.0 ? h ^ 0x9E3779B97F4A7C15UL : h;
        _max = max;
    }

    public int Width { get; }
    public int Height { get; }
    public double OffsetMetres { get; }
    public double DeformityMetres { get; }

    /// <summary>The map's grey value (0..1) at a latitude and longitude in radians, bilinear (longitude wraps, latitude clamps).</summary>
    public double Grey(double latitudeRadians, double longitudeRadians)
    {
        var (u, v) = EquirectMap.WrappedUv(latitudeRadians, longitudeRadians);
        var fx = u * Width - 0.5;
        var fy = v * Height - 0.5;
        var x0 = (int)Math.Floor(fx);
        var y0 = (int)Math.Floor(fy);
        var tx = fx - x0;
        var ty = fy - y0;
        int X(int x) => ((x % Width) + Width) % Width;
        int Y(int y) => Math.Clamp(y, 0, Height - 1);
        double At(int x, int y) => _grey[Y(y) * Width + X(x)];
        var top = At(x0, y0) * (1 - tx) + At(x0 + 1, y0) * tx;
        var bottom = At(x0, y0 + 1) * (1 - tx) + At(x0 + 1, y0 + 1) * tx;
        return (top * (1 - ty) + bottom * ty) / _full;
    }

    public override double Metres(double x, double y, double z) =>
        OffsetMetres + DeformityMetres * Grey(Math.Asin(Math.Clamp(z, -1.0, 1.0)), Math.Atan2(y, x));

    public override double MaximumMetres => OffsetMetres + DeformityMetres * Math.Max(0.0, _max / _full);

    public override void WriteFingerprint(BinaryWriter w)
    {
        w.Write(Width); w.Write(Height); w.Write(_hash); w.Write(OffsetMetres); w.Write(DeformityMetres);
    }
}

/// <summary>
/// Plan 1645: the noise modifiers (<c>VertexSimplexHeight</c>, <c>VertexSimplexHeightAbsolute</c>, <c>VertexHeightNoise</c>): the stated amplitude,
/// octaves, persistence, frequency and seed over the project's own noise (<see cref="ProceduralNoise"/>) [H: the field is not the original's, only its
/// size]. The absolute kind lies in 0..deformity, the others in -deformity..deformity.
/// </summary>
public sealed class SimplexTerm : ProceduralHeightTerm
{
    public SimplexTerm(int order, int seed, double deformityMetres, int octaves, double persistence, double frequency, bool absolute, double lacunarity = 2.0)
        : base(order)
    {
        Seed = seed; DeformityMetres = deformityMetres; Octaves = Math.Max(1, octaves); Persistence = persistence; Frequency = frequency;
        Absolute = absolute; Lacunarity = lacunarity;
    }

    public int Seed { get; }
    public double DeformityMetres { get; }
    public int Octaves { get; }
    public double Persistence { get; }
    public double Frequency { get; }
    public bool Absolute { get; }
    public double Lacunarity { get; }

    public override double Metres(double x, double y, double z)
    {
        var n = ProceduralNoise.Fbm(x, y, z, Frequency, Octaves, Persistence, Lacunarity, Seed);
        return Absolute ? DeformityMetres * ProceduralNoise.Unit(n) : DeformityMetres * Math.Clamp(n * ProceduralBodyTerrain.NoiseSpread, -1.0, 1.0);
    }

    public override double MaximumMetres => Math.Abs(DeformityMetres);

    public override void WriteFingerprint(BinaryWriter w)
    {
        w.Write(Seed); w.Write(DeformityMetres); w.Write(Octaves); w.Write(Persistence); w.Write(Frequency); w.Write(Absolute); w.Write(Lacunarity);
    }
}

/// <summary>
/// Plan 1645: the crater modifier (<c>VoronoiCraters { deformation, voronoiFrequency, voronoiSeed, jitter, CraterCurve }</c>): a crater centred on each
/// jittered lattice point at the stated frequency; at a point the nearest centre's distance d (in lattice cells) gives t = 2 min(d / R, 1) - 1 with
/// R = 0.5, and the height is <c>deformation x curve(t)</c>, the curve read linearly between its keys [H: our own lattice and distance mapping; the curve
/// and the amplitude are the pack's].
/// </summary>
public sealed class CraterTerm : ProceduralHeightTerm
{
    private const double CraterRadiusCells = 0.5;
    private readonly (double T, double V)[] _keys;

    public CraterTerm(int order, int seed, double deformationMetres, double frequency, double jitter, IReadOnlyList<(double T, double V)> keys) : base(order)
    {
        Seed = seed; DeformationMetres = deformationMetres; Frequency = frequency; Jitter = Math.Clamp(jitter, 0.0, 1.0);
        _keys = keys.OrderBy(k => k.T).ToArray();
    }

    public int Seed { get; }
    public double DeformationMetres { get; }
    public double Frequency { get; }
    public double Jitter { get; }

    public double Curve(double t)
    {
        if (t <= _keys[0].T) return _keys[0].V;
        for (var i = 1; i < _keys.Length; i++)
            if (t <= _keys[i].T)
            {
                var (t0, v0) = _keys[i - 1];
                var (t1, v1) = _keys[i];
                return t1 - t0 < 1e-12 ? v1 : v0 + (v1 - v0) * (t - t0) / (t1 - t0);
            }
        return _keys[^1].V;
    }

    public override double Metres(double x, double y, double z)
    {
        double px = x * Frequency, py = y * Frequency, pz = z * Frequency;
        int cx = (int)Math.Floor(px), cy = (int)Math.Floor(py), cz = (int)Math.Floor(pz);
        var best = double.MaxValue;
        for (var i = -1; i <= 1; i++)
            for (var j = -1; j <= 1; j++)
                for (var k = -1; k <= 1; k++)
                {
                    int gx = cx + i, gy = cy + j, gz = cz + k;
                    var fx = gx + 0.5 + Jitter * (Hash(gx, gy, gz, Seed) - 0.5);
                    var fy = gy + 0.5 + Jitter * (Hash(gx, gy, gz, Seed + 1) - 0.5);
                    var fz = gz + 0.5 + Jitter * (Hash(gx, gy, gz, Seed + 2) - 0.5);
                    var d = (fx - px) * (fx - px) + (fy - py) * (fy - py) + (fz - pz) * (fz - pz);
                    if (d < best) best = d;
                }
        var t = 2.0 * Math.Min(Math.Sqrt(best) / CraterRadiusCells, 1.0) - 1.0;
        return DeformationMetres * Curve(t);
    }

    public override double MaximumMetres => Math.Abs(DeformationMetres) * _keys.Max(k => Math.Abs(k.V));

    public override void WriteFingerprint(BinaryWriter w)
    {
        w.Write(Seed); w.Write(DeformationMetres); w.Write(Frequency); w.Write(Jitter); w.Write(_keys.Length);
        foreach (var (t, v) in _keys) { w.Write(t); w.Write(v); }
    }

    private static double Hash(int x, int y, int z, int seed)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }
    }
}
