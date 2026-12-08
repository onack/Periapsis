// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Godot;
using Periapsis.Data.Scene;

namespace Periapsis.GodotHead;

/// <summary>
/// The sea-level water surface of the terrain (plan 326). Transparent: the water column along the view ray (scene depth behind the surface minus the
/// surface's own) sets colour and opacity, from turquoise in the shallows to deep blue, so the shore blends into the sea floor; thin water gets a foam
/// fringe. Waves are a normal perturbation from value noise at the chunk's tiling position (<c>CUSTOM1</c>, metres modulo 4096, as the land), drifting
/// with time; the sun's glint is the ordinary specular term on a low roughness.
/// </summary>
public static class WaterShader
{
    /// <summary>The surface-array flag for the one custom array: <c>CUSTOM1</c> three floats (the tiling position).</summary>
    public static Mesh.ArrayFormat CustomFlags =>
        (Mesh.ArrayFormat)((ulong)Mesh.ArrayCustomFormat.RgbFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift);

    private static Shader? _shader;

    /// <summary>The preset's wave level on a water material (plan 345): the octave retirement bias.</summary>
    public static void SetQuality(ShaderMaterial material, float lodBias) => material.SetShaderParameter("lod_bias", lodBias);

    private static bool _globalAdded;

    private static void EnsureGlobal()
    {
        if (_globalAdded)
            return;
        _globalAdded = true;
        RenderingServer.GlobalShaderParameterAdd("water_under", RenderingServer.GlobalShaderParameterType.Float, 0f);
    }

    /// <summary>Plan 1435: whether the camera is under the sea (the surface's back face is drawn as the ceiling only then; above the sea it is discarded).</summary>
    public static void SetCameraUnder(bool under)
    {
        EnsureGlobal();
        RenderingServer.GlobalShaderParameterSet("water_under", under ? 1f : 0f);
    }

    /// <summary>
    /// Plan 2191: the water of a body. A stock sea body other than the home body takes its own sea colours (<see cref="OceanWaterColours"/>, read from its
    /// ocean material); any other body keeps the shader's colours, which are the home sea's.
    /// </summary>
    public static ShaderMaterial CreateMaterial(int bodyId = 0)
    {
        HazeShader.EnsureGlobals();
        EnsureGlobal();
        var material = new ShaderMaterial { Shader = _shader ??= new Shader { Code = Code, ResourceName = "TerrainWater" }, ResourceName = "Water" };
        ApplySeaColours(material, bodyId);
        return material;
    }

    /// <summary>Plan 2191: sets the shallow and deep colour of a water material to the body's own sea colours, when it has them.</summary>
    public static void ApplySeaColours(ShaderMaterial material, int bodyId)
    {
        if (OceanWaterColours.For(bodyId) is not { } sea)
            return;
        material.SetShaderParameter("shallow_colour", new Vector3((float)sea.Shallow[0], (float)sea.Shallow[1], (float)sea.Shallow[2]));
        material.SetShaderParameter("deep_colour", new Vector3((float)sea.Deep[0], (float)sea.Deep[1], (float)sea.Deep[2]));
    }

    /// <summary>
    /// Plan 1503: the same water, opaque: no read of the scene's depth, no alpha, back faces culled. It draws in the opaque pass (depth pre-pass, early depth test of everything under it) and is
    /// pixel-for-pixel what <see cref="CreateMaterial"/> gives where the water is far (<c>far_water</c> = 1: deep colour, no foam, alpha 1). Used for a chunk wholly beyond <see cref="OpaqueBeyondMetres"/>
    /// with the camera above the sea.
    /// </summary>
    public static ShaderMaterial CreateOpaqueMaterial(int bodyId = 0)
    {
        HazeShader.EnsureGlobals();
        EnsureGlobal();
        var material = new ShaderMaterial { Shader = _opaqueShader ??= new Shader { Code = OpaqueCode, ResourceName = "TerrainWaterOpaque" }, ResourceName = "WaterOpaque" };
        ApplySeaColours(material, bodyId);
        return material;
    }

    private static Shader? _opaqueShader;

    /// <summary>Plan 1503: the transparent shader fades its column, foam and alpha to the far look between these view distances (so it already equals the opaque material at the second).</summary>
    public const float FadeStartMetres = 800f, OpaqueBeyondMetres = 1600f;

    private static string OpaqueCode => Code
        .Replace("render_mode blend_mix, depth_draw_opaque, cull_disabled;", "render_mode depth_draw_opaque, cull_back;")
        .Replace("uniform sampler2D depth_tex : hint_depth_texture, repeat_disable, filter_nearest;", "")
        .Replace("float depth = texture(depth_tex, SCREEN_UV).r;", "")
        .Replace("vec4 ndc = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);", "")
        .Replace("vec3 behind = ndc.xyz / ndc.w;", "")
        .Replace("float column = max(length(behind) - view_dist, 0.0);", "float column = 1.0e4;")
        .Replace("float far_water = max(smoothstep(4.0, 30.0, footprint), smoothstep(800.0, 1600.0, view_dist));", "float far_water = 1.0;")
        .Replace("ALPHA = mix(clamp(max(mix(0.0, 0.96, opacity_depth), foam * 0.9) * smoothstep(0.0, 0.25, column), 0.0, 1.0), 1.0, far_water);", "")
        .Replace("if (!FRONT_FACING && water_under < 0.5) { discard; }", "")
        // Plan 1675: the under-sea ceiling's alpha too (back faces are culled here, so the branch never runs). Any write of ALPHA in the code puts the
        // material in Godot's transparent pass; with it left in, this "opaque" water was sorted after the cloud shells (whose centre is the body's) and
        // drew over them: clouds showed over land and not over the sea.
        .Replace("ALPHA = 0.88;", "");

    private static readonly string Code = @"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled;

uniform sampler2D depth_tex : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 shallow_colour = vec3(0.03, 0.30, 0.30);
uniform vec3 deep_colour = vec3(0.005, 0.03, 0.10);
uniform float clear_depth = 6.0;
uniform float deep_depth = 60.0;
// Plan 345: the quality preset: the footprint multiplier that retires a wave octave (1.5: its cell under one and a half pixels; larger drops the fine waves sooner).
uniform float lod_bias = 1.5;
global uniform float water_under;
" + HazeShader.Chunk + @"
varying vec3 tile_pos;
varying vec3 mnormal;

void vertex() {
    tile_pos = CUSTOM1.xyz;
    mnormal = NORMAL;
}

float hash3(ivec3 p, int cells) {
    // Plan 345: `cells` is a power of two (128 and up): the wrap is a mask, not two integer modulos.
    p = p & ivec3(cells - 1);
    uint h = uint(p.x) * 73856093u ^ uint(p.y) * 19349663u ^ uint(p.z) * 83492791u;
    h ^= h >> 15u; h *= 0x2c1b3c6du; h ^= h >> 12u; h *= 0x297a2d39u; h ^= h >> 15u;
    return float(h & 0xffffffu) / 16777215.0;
}

float vnoise(vec3 x, int cells) {
    vec3 q = x * (float(cells) / 4096.0);
    vec3 i = floor(q);
    vec3 f = q - i;
    f = f * f * (3.0 - 2.0 * f);
    ivec3 b = ivec3(i);
    return mix(mix(mix(hash3(b, cells), hash3(b + ivec3(1, 0, 0), cells), f.x), mix(hash3(b + ivec3(0, 1, 0), cells), hash3(b + ivec3(1, 1, 0), cells), f.x), f.y),
               mix(mix(hash3(b + ivec3(0, 0, 1), cells), hash3(b + ivec3(1, 0, 1), cells), f.x), mix(hash3(b + ivec3(0, 1, 1), cells), hash3(b + ivec3(1, 1, 1), cells), f.x), f.y), f.z);
}

// Wave height field, cell sizes 32 m down to 4 m, drifting; octaves finer than the pixel footprint are dropped.
float waves(vec3 p, float footprint) {
    float t = TIME * 0.6;
    float sum = 0.0;
    float amp = 1.0;
    float norm = 0.0;
    int cells = 128;
    for (int k = 0; k < 4; k++) {
        float cell_m = 4096.0 / float(cells);
        float vis = clamp(1.0 - footprint * lod_bias / cell_m, 0.0, 1.0);
        if (vis > 0.0) { sum += amp * vis * vnoise(p + vec3(t * cell_m * 0.3, 0.0, t * cell_m * 0.2), cells); }
        norm += amp;
        amp *= 0.55;
        cells *= 2;
    }
    return sum / norm;
}

void fragment() {
    // Plan 709: the surface seen from below (the camera under the sea): a bright, mostly opaque ceiling in the water's own colour, no waves or foam.
    // Plan 1435: the transparent sea writes no depth, so its far side, beyond the horizon of the coarse sphere, is not hidden by the near side; those back faces drew a dark one or two pixel line along
    // the limb and every distant coast. The ceiling is only for a camera under the sea (UnderwaterView sets the global).
    if (!FRONT_FACING && water_under < 0.5) { discard; }
    if (!FRONT_FACING) {
        float under_haze = clamp(length(VERTEX) / 60.0, 0.0, 1.0);
        ALBEDO = mix(vec3(0.10, 0.42, 0.48), vec3(0.03, 0.16, 0.24), under_haze);
        ROUGHNESS = 0.3;
        ALPHA = 0.88;
    } else {
    float depth = texture(depth_tex, SCREEN_UV).r;
    vec4 ndc = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
    vec3 behind = ndc.xyz / ndc.w;
    float view_dist = length(VERTEX);
    float column = max(length(behind) - view_dist, 0.0);

    float footprint = max(length(dFdx(tile_pos)), length(dFdy(tile_pos)));
    float e = max(footprint, 0.25);
    vec3 up = normalize(mnormal);
    float h0 = waves(tile_pos, footprint);
    // Plan 345: the slope along the surface from two samples along its tangents (the field's slope along the normal is dropped anyway), not three along the axes.
    vec3 t1 = normalize(cross(up, abs(up.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0)));
    vec3 t2 = cross(up, t1);
    vec3 grad = (waves(tile_pos + t1 * e, footprint) - h0) / e * t1 + (waves(tile_pos + t2 * e, footprint) - h0) / e * t2;
    float calm = 1.0 - 0.65 * smoothstep(2000.0, 30000.0, view_dist);
    vec3 n_model = normalize(up - grad * 6.0 * calm);
    NORMAL = normalize((VIEW_MATRIX * MODEL_MATRIX * vec4(n_model, 0.0)).xyz);

    // Plan 389: from far away the shallows and the foam are thinner than a pixel and read as a one-pixel turquoise outline along every coast. By the pixel's footprint (4 m: whole, 30 m: gone) the water
    // is read as deeper than it is and the foam is dropped, so the coast meets the ocean with a soft shade change.
    float far_water = max(smoothstep(4.0, 30.0, footprint), smoothstep(800.0, 1600.0, view_dist));
    float seen_column = mix(column, max(column, deep_depth), far_water);
    float opacity_depth = 1.0 - exp(-seen_column / clear_depth);
    vec3 colour = mix(shallow_colour, deep_colour, smoothstep(0.0, deep_depth, seen_column));
    float foam_zone = (1.0 - smoothstep(0.0, 1.2, column)) * (1.0 - far_water);
    float foam = foam_zone * smoothstep(0.35, 0.75, h0 + 0.35 * foam_zone);
    colour = mix(colour, vec3(0.8, 0.85, 0.85), foam * 0.8);
    // Grazing view: the sea mirrors the sky (a pale blue), more so the flatter the view, with the wave field breaking it up.
    float fres = pow(1.0 - clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0), 4.0);
    colour = mix(colour, vec3(0.20, 0.34, 0.50) * (0.8 + 0.5 * h0), clamp(fres * 1.2, 0.0, 0.85));
    // Plan 351: distance haze over the water, after lighting (the surface's own colour thinned, the sky's colour added).
    float haze = haze_opacity(VERTEX, VIEW_MATRIX);
    ALBEDO = colour * (1.0 - haze);
    EMISSION = haze_colour(VERTEX, VIEW_MATRIX) * haze;
    // Plan 389: the sun's glint is not a mirror. Wave slopes average out with distance and at a flat view angle, so the roughness rises (0.06 close, 0.42 far) and the highlight widens into a soft patch;
    // the globe's ocean (GlobeShader) uses the same far value. The close-up sparkle comes from the wave normals above.
    float graze = pow(1.0 - clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0), 2.0);
    float far_r = smoothstep(300.0, 25000.0, view_dist);
    float rough = clamp(mix(0.06, 0.42, far_r) + 0.2 * graze, 0.06, 0.5);
    ROUGHNESS = mix(rough, 0.6, foam);
    // A rougher lobe spreads the same sunlight over a wider patch: the strength falls with it, so the patch is soft rather than a blown-out disc.
    SPECULAR = 0.6 * (1.0 - haze) * mix(1.0, 0.25, far_r);
    // Far away the water is opaque: any sea floor seen through the last few per cent (its coast-ring colour, in chunks that only reach part of the way) drew the polygon outlines along the coasts.
    ALPHA = mix(clamp(max(mix(0.0, 0.96, opacity_depth), foam * 0.9) * smoothstep(0.0, 0.25, column), 0.0, 1.0), 1.0, far_water);
    }
}
";
}
