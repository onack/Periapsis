// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Linq;
using Periapsis.ModHost.Native.Engine;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1901: a camera that targets a render texture draws its mesh renderers on its culling layers into the texture (KIS's item icons). No install: one
/// quad in front of a camera.
/// </summary>
/// <remarks>
/// Plan 1934: the rasteriser draws every mesh renderer of <see cref="EngineRuntime.Current"/>, a static the other tests share. The class is in the
/// <c>NativeWorld</c> collection (no test of it runs beside one that builds a world or adds objects), and each test starts from a fresh runtime, so the
/// objects an earlier test left on a culling layer cannot cover the picture (the orthographic coverage test failed once in a quick-tier run, not alone).
/// </remarks>
[Collection("NativeWorld")]
public sealed class CameraRasterTests
{
    private static (Camera Cam, RenderTexture Target) Scene(int layer, int cullingMask)
    {
        EngineRuntime.Reset();
        var quad = new GameObject("quad");
        quad.layer = layer;
        quad.transform.position = new Vector3(0f, 0f, 5f);
        var filter = quad.AddComponent<MeshFilter>();
        filter.sharedMesh = new Mesh
        {
            vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        quad.AddComponent<MeshRenderer>();
        var camObject = new GameObject("cam");
        var cam = camObject.AddComponent<Camera>();
        cam.fieldOfView = 60f;
        cam.cullingMask = cullingMask;
        var target = new RenderTexture(64, 64, 0);
        cam.targetTexture = target;
        return (cam, target);
    }

    [Fact]
    public void A_camera_draws_the_mesh_in_front_of_it_and_leaves_the_rest_transparent()
    {
        var (cam, target) = Scene(9, 1 << 9);
        var before = target.PeriapsisVersion;
        cam.Render();
        Assert.True(target.PeriapsisVersion > before);
        var px = target.PeriapsisPixels;
        Assert.Equal(255, px[32 * 64 + 32].a); // the centre: the quad covers it
        Assert.Equal(0, px[0].a); // a corner: outside the quad
    }

    /// <summary>Plan 2287: a quad of one colour at <paramref name="z"/>; a transparent one has its alpha in the colour and the transparent render queue.</summary>
    private static void AddQuad(float z, Color colour, bool transparent)
    {
        var quad = new GameObject("quad" + z.ToString("0.0")) { layer = 9 };
        quad.transform.position = new Vector3(0f, 0f, z);
        quad.AddComponent<MeshFilter>().sharedMesh = new Mesh
        {
            vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        var material = new Material(Shader.Find("KSP/Bumped")) { renderQueue = transparent ? CameraRaster.TransparentQueue : 2000 };
        material.color = colour;
        quad.AddComponent<MeshRenderer>().sharedMaterial = material;
    }

    /// <summary>Plan 2287: the centre pixel of a camera at the origin looking down +z, with a near quad at z 3 and a far one at z 5.</summary>
    private static Color32 CentreOf(Color near, bool nearTransparent, Color far, bool farTransparent)
    {
        EngineRuntime.Reset();
        AddQuad(3f, near, nearTransparent);
        AddQuad(5f, far, farTransparent);
        var cam = new GameObject("cam").AddComponent<Camera>();
        cam.fieldOfView = 60f;
        cam.cullingMask = 1 << 9;
        var target = new RenderTexture(64, 64, 0);
        cam.targetTexture = target;
        cam.Render();
        return target.PeriapsisPixels[32 * 64 + 32];
    }

    [Fact]
    public void A_transparent_surface_in_front_lets_the_opaque_one_behind_show_through()
    {
        // Plan 2287, the visor: blue glass at half alpha in front of red. Both colours reach the picture; the glass is neither solid blue nor missing.
        var centre = CentreOf(new Color(0f, 0f, 1f, 0.5f), true, new Color(1f, 0f, 0f, 1f), false);
        Assert.Equal(255, centre.a);
        Assert.True(centre.r > 40 && centre.b > 40, $"red {centre.r} blue {centre.b}");
        Assert.True(centre.g < 10);
    }

    [Fact]
    public void An_opaque_surface_in_front_hides_a_transparent_one_behind_it()
    {
        var centre = CentreOf(new Color(1f, 0f, 0f, 1f), false, new Color(0f, 0f, 1f, 0.5f), true);
        Assert.True(centre.r > 100, $"red {centre.r}");
        Assert.True(centre.b < 10, $"blue {centre.b}");
    }

    [Fact]
    public void A_mesh_on_a_layer_the_camera_does_not_cull_in_is_not_drawn()
    {
        var (cam, target) = Scene(9, 1 << 5);
        cam.Render();
        Assert.Equal(0, target.PeriapsisPixels[32 * 64 + 32].a);
    }

    [Fact]
    public void A_refresh_of_a_drawn_target_waits_a_second_before_drawing_again()
    {
        var (cam, target) = Scene(9, 1 << 9);
        CameraRaster.Refresh(target);
        var first = target.PeriapsisVersion;
        Assert.True(first > 0);
        CameraRaster.Refresh(target);
        Assert.Equal(first, target.PeriapsisVersion);
    }

    /// <summary>
    /// Owner report, full mod set: KAS's item camera sees every layer in a box 0.7 m deep, and the world holds 1,400 models of 780,000 triangles; each picture took 138 ms.
    /// A model whose box is wholly outside the view is not transformed (3,000 big models far away allocate nothing per model, and the one in view is drawn).
    /// </summary>
    [Fact]
    public void A_camera_that_sees_every_layer_does_not_transform_models_that_are_outside_its_view()
    {
        var (cam, target) = Scene(9, -1);
        CameraRaster.Holds = false; // the second render must run, however long the first took
        var big = new Mesh { vertices = new Vector3[600], triangles = new int[1800] };
        for (var i = 0; i < 600; i++)
            big.vertices[i] = new Vector3(i % 3, i % 5, 0f);
        for (var i = 0; i < 3000; i++)
        {
            var far = new GameObject("far" + i);
            far.transform.position = new Vector3(500f + i, 0f, 5f);
            far.AddComponent<MeshFilter>().sharedMesh = big;
            far.AddComponent<MeshRenderer>();
        }
        cam.Render();
        var before = GC.GetAllocatedBytesForCurrentThread();
        cam.transform.position = new Vector3(0.01f, 0f, 0f); // another picture
        cam.Render();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        CameraRaster.Holds = true;
        Assert.True(bytes < 1_000_000, $"a render allocated {bytes:N0} bytes with 3,000 models outside its view");
        Assert.Equal(255, target.PeriapsisPixels[32 * 64 + 32].a);
    }

    /// <summary>
    /// Owner report: a render of a picture whose camera, models and lights have not changed since it was drawn is skipped (the pixels stand), and a change of any
    /// of them draws it again.
    /// </summary>
    [Fact]
    public void A_render_of_an_unchanged_scene_is_skipped_and_a_moved_model_draws_again()
    {
        var (cam, target) = Scene(9, 1 << 9);
        CameraRaster.Holds = false; // a cold first render (JIT) may take longer than the bound and would hold the later ones back
        try
        {
            cam.Render();
            var version = target.PeriapsisVersion; // the target's own counter: the class-wide render count is shared with every other test
            for (var i = 0; i < 10; i++)
                cam.Render();
            Assert.Equal(version, target.PeriapsisVersion);
            Assert.Equal(255, target.PeriapsisPixels[32 * 64 + 32].a);
            var quad = EngineRuntime.Current.Objects.First(o => o.name == "quad");
            quad.transform.position = new Vector3(5f, 0f, 5f); // out of the view
            cam.Render();
            Assert.Equal(version + 1, target.PeriapsisVersion);
            Assert.Equal(0, target.PeriapsisPixels[32 * 64 + 32].a);
        }
        finally
        {
            CameraRaster.Holds = true;
        }
    }

    /// <summary>
    /// Owner report (the warp marker turned red every 3 to 4 s with the backpack open): a model that drifts under a pixel of the picture (the scene's frame turns
    /// slowly under the person's camera) did not change the picture, yet a hash of millimetre-rounded matrices flipped at every look and a 33 ms draw followed.
    /// The picture is drawn again only when a model has moved by more than a pixel; the negative control is a move of two pixels.
    /// </summary>
    [Fact]
    public void A_model_that_drifts_under_a_pixel_does_not_draw_the_picture_again_and_one_that_moves_two_pixels_does()
    {
        var (cam, target) = Scene(9, 1 << 9);
        CameraRaster.Holds = false;
        try
        {
            cam.Render();
            var version = target.PeriapsisVersion;
            var quad = EngineRuntime.Current.Objects.First(o => o.name == "quad");
            var pixel = 2.0 * 5.0 * Math.Tan(30.0 * Math.PI / 180.0) / 64.0; // metres a pixel covers at the quad's 5 m
            for (var i = 1; i <= 20; i++)
            {
                quad.transform.position = new Vector3((float)(i * pixel / 40.0), 0f, 5f); // up to half a pixel in all, in 20 small steps
                cam.Render();
            }
            Assert.Equal(version, target.PeriapsisVersion);
            quad.transform.position = new Vector3((float)(2.0 * pixel), 0f, 5f);
            cam.Render();
            Assert.Equal(version + 1, target.PeriapsisVersion);
        }
        finally
        {
            CameraRaster.Holds = true;
        }
    }

    /// <summary>
    /// The rasteriser works out each row's span from the triangle's edge slopes and tests the depth on the incremental depth. Against the plain definition (a pixel
    /// centre is covered when the point lies inside the projected triangle): every centre well inside is drawn and every centre well outside is not, for a skewed
    /// triangle with no axis-aligned edge, drawn in both windings.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_skewed_triangle_covers_the_pixel_centres_inside_it_and_no_others(bool reversed)
    {
        EngineRuntime.Reset();
        var tri = new GameObject("tri");
        tri.layer = 9;
        tri.transform.position = new Vector3(0f, 0f, 5f);
        var a = new Vector3(-1.3f, -0.7f, 0f);
        var b = new Vector3(1.1f, -0.2f, 0f);
        var c = new Vector3(0.2f, 1.4f, 0f);
        tri.AddComponent<MeshFilter>().sharedMesh = new Mesh { vertices = new[] { a, b, c }, triangles = reversed ? new[] { 0, 2, 1 } : new[] { 0, 1, 2 } };
        tri.AddComponent<MeshRenderer>();
        var cam = new GameObject("cam").AddComponent<Camera>();
        cam.fieldOfView = 60f;
        cam.cullingMask = 1 << 9;
        var target = new RenderTexture(64, 64, 0);
        cam.targetTexture = target;
        cam.Render();
        var f = 1.0 / Math.Tan(30.0 * Math.PI / 180.0);
        (double X, double Y) Project(Vector3 p) => ((p.x * f / 5.0 + 1.0) * 0.5 * 64.0, (p.y * f / 5.0 + 1.0) * 0.5 * 64.0);
        var (ax, ay) = Project(a);
        var (bx, by) = Project(b);
        var (cx, cy) = Project(c);
        double Edge(double x0, double y0, double x1, double y1, double x, double y) => ((x1 - x0) * (y - y0) - (y1 - y0) * (x - x0)) / Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        var inside = 0;
        for (var y = 0; y < 64; y++)
            for (var x = 0; x < 64; x++)
            {
                double qx = x + 0.5, qy = y + 0.5;
                var d0 = Edge(ax, ay, bx, by, qx, qy);
                var d1 = Edge(bx, by, cx, cy, qx, qy);
                var d2 = Edge(cx, cy, ax, ay, qx, qy);
                var distance = Math.Min(Math.Min(Math.Abs(d0), Math.Abs(d1)), Math.Abs(d2)); // pixels to the nearest edge line
                var covered = target.PeriapsisPixels[y * 64 + x].a == 255;
                if (distance < 0.02)
                    continue; // on an edge: either answer is the definition's
                var isInside = (d0 > 0 && d1 > 0 && d2 > 0) || (d0 < 0 && d1 < 0 && d2 < 0);
                Assert.True(covered == isInside, $"pixel {x},{y}: covered {covered}, inside {isInside}");
                if (isInside)
                    inside++;
            }
        Assert.True(inside > 200, $"only {inside} centres inside: the triangle is not drawn");
    }

    /// <summary>
    /// Owner report, KIS backpack at 1 fps: KIS renders a dozen icons a frame, and each render read every object of the world twice with arrays and a long note
    /// text. A render's cost must not grow with the objects off its camera's layers: 20,000 of them (a mod set's parts and effects) add a copy of the list and
    /// no per-object arrays (the old scan allocated about 6 MB a render here).
    /// </summary>
    [Fact]
    public void A_render_allocates_nothing_per_object_of_the_world_that_is_off_its_layers()
    {
        var (cam, target) = Scene(9, 1 << 9);
        CameraRaster.Holds = false; // the second render must run, however long the first took
        for (var i = 0; i < 20000; i++)
        {
            var other = new GameObject("other" + (i % 7));
            other.layer = 0;
            other.AddComponent<MeshFilter>();
            other.AddComponent<MeshRenderer>();
        }
        cam.Render(); // warms the code paths
        var before = GC.GetAllocatedBytesForCurrentThread();
        cam.Render();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        CameraRaster.Holds = true;
        Assert.True(bytes < 1_000_000, $"a render allocated {bytes:N0} bytes with 20,000 objects off its layers");
        Assert.Equal(255, target.PeriapsisPixels[32 * 64 + 32].a);
    }

    /// <summary>Plan 1914: a 1 m square 2 m in front of an orthographic camera of half height 0.75 m (KIS's icon camera) covers (1/1.5)^2 of the picture.</summary>
    private static (Camera Cam, RenderTexture Target) Framed(int layer, bool withLightOn, Color? clear = null)
    {
        EngineRuntime.Reset();
        var quad = new GameObject("framed-quad");
        quad.layer = layer;
        quad.transform.position = new Vector3(0f, 0f, 2f);
        quad.AddComponent<MeshFilter>().sharedMesh = new Mesh
        {
            vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        quad.AddComponent<MeshRenderer>();
        var camObject = new GameObject("framed-cam");
        var cam = camObject.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 0.75f;
        cam.cullingMask = 1 << layer;
        if (clear is { } c)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = c;
        }
        if (withLightOn)
        {
            var light = new GameObject("framed-light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.4f;
            light.cullingMask = 1 << layer;
        }
        var target = new RenderTexture(64, 64, 0);
        cam.targetTexture = target;
        return (cam, target);
    }

    [Fact]
    public void An_orthographic_camera_frames_the_model_at_its_size_and_covers_the_share_of_the_picture()
    {
        var (cam, target) = Framed(20, withLightOn: false);
        cam.Render();
        var px = target.PeriapsisPixels;
        var covered = px.Count(p => p.a > 0) / (double)px.Length;
        Assert.InRange(covered, 0.42, 0.47); // (1 / 1.5)^2 = 0.444
        Assert.Equal(255, px[32 * 64 + 32].a); // the centre
        Assert.Equal(0, px[0].a); // a corner: outside the square
    }

    [Fact]
    public void A_solid_clear_colour_fills_the_picture_behind_the_model()
    {
        var (cam, target) = Framed(19, withLightOn: false, clear: new Color(1f, 0f, 0f, 1f));
        cam.Render();
        var px = target.PeriapsisPixels;
        Assert.Equal(255, px[0].a); // the corner is the clear colour, opaque
        Assert.True(px[0].r > 250 && px[0].g < 5 && px[0].b < 5);
        Assert.True(px[32 * 64 + 32].a == 255 && px[32 * 64 + 32].g > 100); // the model (white, shaded) is in front of the red clear
    }

    [Fact]
    public void A_directional_light_head_on_adds_its_intensity_over_the_ambient_term()
    {
        var (dimCam, dimTarget) = Framed(22, withLightOn: false);
        dimCam.Render();
        var (litCam, litTarget) = Framed(21, withLightOn: true);
        litCam.Render();
        var dim = dimTarget.PeriapsisPixels[32 * 64 + 32].r;
        var lit = litTarget.PeriapsisPixels[32 * 64 + 32].r;
        // Ambient 0.6 alone is about 153; a head-on light of 0.4 adds 0.4 and clamps at 255.
        Assert.InRange(dim, 145, 160);
        Assert.True(lit > dim + 80, $"lit {lit} should be well above unlit {dim}");
    }

    /// <summary>
    /// Plan 2138: the world snapshot that the icons of one frame share must draw what a fresh scan draws. Three targets, each with its own camera and layers,
    /// are rendered through a sequence of changes (a model moves, one appears, one is switched off, one leaves its layer); the pictures of the cached run
    /// must equal those of a run that rebuilds the snapshot for every picture (<see cref="CameraRaster.WorldCache"/> off).
    /// </summary>
    [Fact]
    public void A_world_snapshot_shared_by_several_pictures_draws_what_a_fresh_scan_draws()
    {
        var cached = RunSequence(cache: true);
        var fresh = RunSequence(cache: false);
        Assert.Equal(fresh.Count, cached.Count);
        for (var i = 0; i < fresh.Count; i++)
            Assert.True(fresh[i].SequenceEqual(cached[i]), $"picture {i} differs from a fresh scan");
    }

    private static List<Color32[]> RunSequence(bool cache)
    {
        EngineRuntime.Reset();
        CameraRaster.Holds = false;
        CameraRaster.WorldCache = cache;
        var pictures = new List<Color32[]>();
        try
        {
            var cams = new List<(Camera Cam, RenderTexture Target)>();
            for (var layer = 9; layer < 12; layer++)
            {
                for (var k = 0; k < 3; k++)
                {
                    var quad = new GameObject("quad" + layer + "-" + k);
                    quad.layer = layer;
                    quad.transform.position = new Vector3(k - 1f, 0f, 5f + k);
                    quad.AddComponent<MeshFilter>().sharedMesh = new Mesh
                    {
                        vertices = new[] { new Vector3(-0.6f, -0.6f, 0f), new Vector3(0.6f, -0.6f, 0f), new Vector3(0.6f, 0.6f, 0f), new Vector3(-0.6f, 0.6f, 0f) },
                        triangles = new[] { 0, 1, 2, 0, 2, 3 },
                    };
                    quad.AddComponent<MeshRenderer>();
                }
                var camObject = new GameObject("cam" + layer);
                var cam = camObject.AddComponent<Camera>();
                cam.fieldOfView = 60f;
                cam.cullingMask = (1 << layer) | (1 << 10);
                var target = new RenderTexture(64, 64, 0);
                cam.targetTexture = target;
                cams.Add((cam, target));
            }
            void Pictures()
            {
                foreach (var (cam, _) in cams)
                    cam.Render();
                foreach (var (_, target) in cams)
                    pictures.Add((Color32[])target.PeriapsisPixels.Clone());
            }
            Pictures();
            EngineRuntime.Current.Objects.First(o => o.name == "quad9-1").transform.position = new Vector3(0.5f, 0.2f, 6f);
            Pictures();
            var added = new GameObject("late");
            added.layer = 10;
            added.transform.position = new Vector3(0f, 0.3f, 4f);
            added.AddComponent<MeshFilter>().sharedMesh = new Mesh
            {
                vertices = new[] { new Vector3(-0.4f, -0.4f, 0f), new Vector3(0.4f, -0.4f, 0f), new Vector3(0.4f, 0.4f, 0f) },
                triangles = new[] { 0, 1, 2 },
            };
            added.AddComponent<MeshRenderer>();
            Pictures();
            EngineRuntime.Current.Objects.First(o => o.name == "quad10-0").GetComponent<MeshRenderer>().enabled = false;
            Pictures();
            EngineRuntime.Current.Objects.First(o => o.name == "quad11-2").layer = 9;
            Pictures();
            return pictures;
        }
        finally
        {
            CameraRaster.Holds = true;
            CameraRaster.WorldCache = true;
        }
    }
}
