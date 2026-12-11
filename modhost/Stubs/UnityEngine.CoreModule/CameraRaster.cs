// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace UnityEngine
{
    /// <summary>
    /// Plan 1901: a camera that targets a render texture is drawn by a small software rasteriser, so a picture a mod renders of its own objects reaches the
    /// head. The user is KIS's item icons (<c>KIS_IconViewer</c>: a camera on its own layer looks at the part's model and the inventory window draws the
    /// render texture); the stand-in camera had no <c>Render</c>, so the icon was empty. What it draws: the triangles of the mesh renderers on the camera's
    /// culling layers, a perspective or an orthographic projection from the camera's settings and the target's size, a depth buffer, the directional lights
    /// on those layers (Lambert, two-sided) over an ambient term, the material's main texture where it has pixels and else the material colour; a solid
    /// clear colour fills the background, otherwise it is transparent. Triangles with a vertex behind the near plane or beyond the far plane are dropped
    /// rather than clipped [H: an icon's framing keeps the model in front of its camera].
    /// </summary>
    public static class CameraRaster
    {
        /// <summary>Seconds before a target that is drawn again is rendered again (a part's picture does not change from frame to frame).</summary>
        public const double RefreshSeconds = 1.0;

        /// <summary>
        /// Plan 1914 [H]: the light a surface gets with no light of its own. The scene's ambient is not read; KIS's icon light is made only in flight, so the
        /// editor's icons are lit by this term alone. The value is chosen so an icon's lit faces read as lit, not measured.
        /// </summary>
        public const float AmbientLight = 0.6f;

        /// <summary>Plan 2237: the layer of a body's scaled-space object (<c>StockSystemPrefab</c> puts it there); no world camera draws it (see <see cref="RenderCore"/>).</summary>
        public const int ScaledSpaceLayer = 10;

        /// <summary>Plan 2287: the render queue from which a material is transparent (Unity's Transparent queue; the Standard shader's Transparent mode sets it).</summary>
        public const int TransparentQueue = 3000;

        /// <summary>
        /// Plan 2198: the part a mesh was built for (a part's icon model, <c>NativeWorld.IconPrefabOf</c>). KIS's icon copies share the mesh, so a
        /// render texture that draws one is a picture of that part (<see cref="DrawnParts"/>).
        /// </summary>
        public static readonly ConditionalWeakTable<Mesh, string> MeshParts = new ConditionalWeakTable<Mesh, string>();

        /// <summary>Plan 2198: the part of the meshes a target's last real draw showed (no entry: none of them was a part's).</summary>
        public static readonly ConditionalWeakTable<RenderTexture, string> DrawnParts = new ConditionalWeakTable<RenderTexture, string>();

        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly ConditionalWeakTable<RenderTexture, StrongBox<double>> LastRender = new ConditionalWeakTable<RenderTexture, StrongBox<double>>();

        /// <summary>A directional light in the camera's view space: <paramref name="Toward"/> is the unit direction to the light, the colour is intensity-scaled.</summary>
        private readonly record struct ViewLight(Vector3 Toward, float R, float G, float B, int LayerMask);

        /// <summary>Renders the camera's view into its target texture (nothing when it has none). Bumps the texture's version.</summary>
        public static void Render(Camera cam)
        {
            var started = Clock.Elapsed.TotalMilliseconds;
            var before = RenderCount;
            try
            {
                RenderCore(cam);
            }
            finally
            {
                var took = Clock.Elapsed.TotalMilliseconds - started;
                RenderMilliseconds += took;
                var real = RenderCount != before;
                // A call that was costly (drawing a busy world's picture, or only working out that nothing changed in it) holds the target's next call back: a draw for
                // three seconds (a heavy picture is of a busy world, whose slow drift is not worth a hitch more than that often: the owner saw a red warp marker every
                // few seconds from a 35 ms draw each second on a slow machine), a look that found nothing changed for a quarter of a second, and in both cases for at
                // least nine times as long as it took, so the target never takes more than a tenth of the time.
                if (took > HeavyMilliseconds && cam != null && cam.targetTexture != null)
                    HeavyUntil.GetOrCreateValue(cam.targetTexture).Value = started + took + Math.Max(took * 9.0, real ? HeavyRedrawMilliseconds : 250.0);
                if (Probing && cam != null)
                {
                    var key =(real ? "draw " : "skip ") + cam.name;
                    CostByCamera.TryGetValue(key, out var c);
                    CostByCamera[key] = (c.Calls + 1, c.Total + took, Math.Max(c.Max, took));
                }
            }
        }

        /// <summary>Whether a costly call holds the target's next ones back (on; a test that wants every call examined, whatever the machine's speed, turns it off).</summary>
        public static bool Holds { get; set; } = true;

        /// <summary>A real draw that takes longer than this holds the next changed picture back (see <see cref="RenderCore"/>).</summary>
        public const double HeavyMilliseconds = 4.0;

        /// <summary>How long a target waits to be drawn again after a heavy draw that put a new picture in it.</summary>
        public const double HeavyRedrawMilliseconds = 3000.0;

        /// <summary>Per target: the time (ms on <see cref="Clock"/>) before which a changed picture is not drawn again after a heavy draw.</summary>
        private static readonly ConditionalWeakTable<RenderTexture, StrongBox<double>> HeavyUntil = new ConditionalWeakTable<RenderTexture, StrongBox<double>>();

        /// <summary>Probe: calls, total and worst milliseconds by camera name and by whether the call drew.</summary>
        public static Dictionary<string, (int Calls, double Total, double Max)> CostByCamera { get; } = new Dictionary<string, (int, double, double)>();

        /// <summary>Renders held back because a heavy picture had just been drawn.</summary>
        public static long ThrottleCount { get; private set; }

        [ThreadStatic]
        private static Vector3[] _viewVerts = Array.Empty<Vector3>();

        [ThreadStatic]
        private static float[] _sx = Array.Empty<float>();

        [ThreadStatic]
        private static float[] _sy = Array.Empty<float>();

        /// <summary>The wall time spent in <see cref="Render"/> so far (a check reads the change over a stretch of frames).</summary>
        public static double RenderMilliseconds { get; private set; }

        private static void RenderCore(Camera cam)
        {
            if (cam == null || cam.targetTexture is not { } rt || rt.width <= 0 || rt.height <= 0)
                return;
            // Held back by an earlier costly call on this target (see <see cref="Render"/>): nothing is worked out, the picture stands. A target never drawn is not held.
            if (Holds && !Diagnostics && HeavyUntil.TryGetValue(rt, out var until) && Clock.Elapsed.TotalMilliseconds < until.Value && Signatures.TryGetValue(rt, out _))
            {
                ThrottleCount++;
                return;
            }
            Stamp(rt);
            var w = rt.width;
            var h = rt.height;
            var px = rt.PeriapsisPixels;
            var view = cam.transform.worldToLocalMatrix;
            var aspect = (double)w / h;
            var near = Math.Max(1e-4f, cam.nearClipPlane);
            var far = Math.Max(near, cam.farClipPlane);
            var ortho = cam.orthographic;
            var halfHeight = Math.Max(1e-6, cam.orthographicSize);
            var f = 1.0 / Math.Tan(cam.fieldOfView * Math.PI / 360.0);
            // Screen position in pixels, origin bottom left (the engine's texture order): an orthographic camera maps the view's half height to
            // orthographicSize and the half width to orthographicSize * aspect; a perspective one maps the field of view.
            (float X, float Y) ToPixel(Vector3 p)
            {
                double nx, ny;
                if (ortho)
                {
                    nx = p.x / (halfHeight * aspect);
                    ny = p.y / halfHeight;
                }
                else
                {
                    nx = p.x * f / (aspect * p.z);
                    ny = p.y * f / p.z;
                }
                return ((float)((nx + 1.0) * 0.5 * w), (float)((ny + 1.0) * 0.5 * h));
            }
            // The world's objects, not the renderer registry: a model copied into an icon (KIS's) has renderers the registry does not hold, so the picture was empty.
            // What is in view is worked out from the whole world, which costs the world's size (14 ms for the 1,400 renderers of a full mod set): a camera whose last
            // analysis was that costly keeps its set of visible models and its lights for a quarter of a second (the models are looked at again each call: one that
            // is gone is dropped, one that moved is drawn where it is; one that comes into view from outside the box shows up a quarter of a second late).
            var analysisStart = Clock.Elapsed.TotalMilliseconds;
            List<Renderer> visible;
            List<ViewLight> lights;
            int culled;
            if (Analyses.TryGetValue(rt, out var cached) && cached.Heavy && analysisStart - cached.AtMs < AnalysisReuseMilliseconds)
            {
                visible = new List<Renderer>(cached.Visible.Count);
                foreach (var kept in cached.Visible)
                    if (!kept.Destroyed && kept.enabled && kept.gameObject is { } keptObject && keptObject.activeInHierarchy)
                        visible.Add(kept);
                lights = ViewLights(cached.Lights, view);
                culled = cached.Culled;
            }
            else
            {
            // Plan 2138: the world's meshes and lights come from one snapshot shared by every icon of a frame (see WorldFor); each render keeps only the tests that
            // can change between two renders (the layer, the enabled flags, the activity), so the picture is the one the per-render scan made.
            var world = WorldFor();
            var lightComponents = new List<Light>(world.Lights.Count);
            foreach (var light in world.Lights)
                if (!light.Destroyed)
                    lightComponents.Add(light);
            lights = ViewLights(lightComponents, view);
            var renderers = new List<Renderer>();
            // One pass with no allocation, the layer first: a world holds thousands of objects (a mod set's parts, bodies and effects) and a picture of one icon
            // reads only the few on its camera's layers.
            var mask = cam.cullingMask;
            foreach (var (go, mr) in world.Meshes)
            {
                if (((mask >> go.layer) & 1) == 0)
                    continue;
                // Plan 2237: a body's scaled-space object is drawn by the stock scaled camera only, never by a world camera (the stock main camera culls that
                // layer). Here the bodies sit near the stand-in's origin, so a portrait with every layer in its mask drew six 117-vertex spheres over the whole picture.
                if (go.layer == ScaledSpaceLayer)
                    continue;
                if (!mr.Destroyed && mr.enabled && go.activeInHierarchy)
                    renderers.Add(mr);
            }
            // Nothing the picture depends on has changed since this target was drawn (KIS asks for each icon's picture a dozen times a frame, and the model of an
            // icon that is not hovered does not move): the picture stands, and no pixel is touched. The scan above costs the object count in cheap tests; the draw
            // below costs the triangles of the models, for every call.
            // A model whose box lies wholly outside the view (beyond a side, in front of the near plane or past the far one) draws no pixel: every triangle of it would
            // be dropped or off the picture. It is neither transformed nor part of the signature (a smoke puff far away must not redraw an icon). KAS's item camera (an
            // everything-mask camera on the person, 0.7 m deep) otherwise rasterised the 1,400 renderers of a full mod set, 780,000 triangles, 138 ms a picture.
            visible = new List<Renderer>();
            culled = 0;
            foreach (var r in renderers)
            {
                var model = r.transform.localToWorldMatrix;
                if (r.gameObject?.GetComponent<MeshFilter>()?.sharedMesh is not { } m || OutsideView(m, model, view, ortho, halfHeight * aspect, halfHeight, aspect / f, 1.0 / f, near, far))
                    culled++;
                else
                    visible.Add(r);
            }
            Analyses.Remove(rt);
            Analyses.Add(rt, new Analysis(analysisStart, Clock.Elapsed.TotalMilliseconds - analysisStart > HeavyMilliseconds, visible, lightComponents, culled));
            }
            var signature = Signature(cam, rt, visible, lights);
            if (!Diagnostics && Signatures.TryGetValue(rt, out var known) && known.Hash == signature && known.Version == rt.PeriapsisVersion && !Moved(known.Views, visible, view, cam, rt.height))
            {
                SkipCount++;
                return;
            }
            RenderCount++;
            // Plan 2198: the part this picture shows, from the first of the visible meshes that a part's icon model built (none: the target keeps no part).
            string shownPart = null;
            foreach (var r in visible)
                if (r.gameObject?.GetComponent<MeshFilter>()?.sharedMesh is { } shownMesh && MeshParts.TryGetValue(shownMesh, out var owner))
                {
                    shownPart = owner;
                    break;
                }
            if (shownPart is null)
                DrawnParts.Remove(rt);
            else
                DrawnParts.AddOrUpdate(rt, shownPart);
            // A solid clear colour fills the picture (the camera's default alpha is 0: transparent); any other clear mode leaves it transparent.
            var clear = cam.clearFlags == CameraClearFlags.SolidColor ? ToColor32(cam.backgroundColor) : new Color32(0, 0, 0, 0);
            Array.Fill(px, clear);
            var depth = new float[w * h];
            Array.Fill(depth, float.PositiveInfinity);
            int onLayers = 0, withMesh = 0, trianglesDrawn = 0, trianglesSeen = 0, trianglesClipped = 0;
            var drawn = new List<string>();
            foreach (var r in OpaqueFirst(visible))
            {
                if (r is not MeshRenderer || r.gameObject is not { } go || ((cam.cullingMask >> go.layer) & 1) == 0)
                    continue;
                onLayers++;
                var mesh = go.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || mesh.vertices is not { } verts || mesh.triangles is not { } tris)
                    continue;
                withMesh++;
                var toView = view * r.transform.localToWorldMatrix;
                trianglesSeen += tris.Length / 3;
                var uv = mesh.uv ?? Array.Empty<Vector2>();
                var mat = r.PeriapsisMaterialInUse;
                var blend = mat != null && mat.renderQueue >= TransparentQueue;
                var tex = mat?.mainTexture as Texture2D;
                if (tex != null && !tex.PeriapsisHasPixels)
                    tex = null;
                var tint = mat != null && mat.HasProperty("_Color") ? mat.color : new Color(1f, 1f, 1f, 1f);
                // The arrays of one model are kept for the next (a large model's three arrays were the garbage of every picture of a busy world).
                if (_viewVerts == null || _viewVerts.Length < verts.Length)
                {
                    var size = Math.Max(verts.Length, (_viewVerts?.Length ?? 0) * 2);
                    _viewVerts = new Vector3[size];
                    _sx = new float[size];
                    _sy = new float[size];
                }
                var viewVerts = _viewVerts;
                var sx = _sx;
                var sy = _sy;
                var vertCount = verts.Length;
                var minV = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                var maxV = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                var notes = Diagnostics && drawn.Count < 6;
                for (var i = 0; i < vertCount; i++)
                {
                    var v = toView.MultiplyPoint3x4(verts[i]);
                    viewVerts[i] = v;
                    if (notes)
                    {
                        minV = Vector3.Min(minV, v);
                        maxV = Vector3.Max(maxV, v);
                    }
                    (sx[i], sy[i]) = ToPixel(v);
                }
                if (notes)
                    drawn.Add($"{go.name}@{go.layer} {verts.Length} verts under '{PathOf(go.transform)}', view x {minV.x:0.###}..{maxV.x:0.###} y {minV.y:0.###}..{maxV.y:0.###} z {minV.z:0.###}..{maxV.z:0.###}");
                // The lights on this renderer's layer (a light's culling mask), as this renderer is lit.
                var lit = new List<ViewLight>();
                foreach (var l in lights)
                    if (((l.LayerMask >> go.layer) & 1) != 0)
                        lit.Add(l);
                for (var t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if (i0 >= vertCount || i1 >= vertCount || i2 >= vertCount)
                        continue;
                    var a = viewVerts[i0];
                    var b = viewVerts[i1];
                    var c = viewVerts[i2];
                    if (a.z < near || b.z < near || c.z < near || a.z > far || b.z > far || c.z > far)
                    {
                        trianglesClipped++;
                        continue;
                    }
                    // A triangle wholly off the picture draws nothing: it is dropped before its normal and its light are worked out (most of a large model's triangles
                    // are off a small icon's picture).
                    var ax = sx[i0]; var bx = sx[i1]; var cxs = sx[i2];
                    var ay = sy[i0]; var by = sy[i1]; var cys = sy[i2];
                    if (Math.Max(ax, Math.Max(bx, cxs)) < 0f || Math.Min(ax, Math.Min(bx, cxs)) > w || Math.Max(ay, Math.Max(by, cys)) < 0f || Math.Min(ay, Math.Min(by, cys)) > h)
                        continue;
                    // Flat normal in view space, turned toward the camera (two-sided).
                    double ux = b.x - a.x, uy = b.y - a.y, uz = b.z - a.z;
                    double vx = c.x - a.x, vy = c.y - a.y, vz = c.z - a.z;
                    double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                    var nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (nl < 1e-12)
                        continue;
                    nx /= nl; ny /= nl; nz /= nl;
                    double cx = (a.x + b.x + c.x) / 3.0, cy = (a.y + b.y + c.y) / 3.0, cz = (a.z + b.z + c.z) / 3.0;
                    if (-(nx * cx + ny * cy + nz * cz) < 0.0)
                    {
                        nx = -nx; ny = -ny; nz = -nz;
                    }
                    // Lambert per light, per colour channel, over the ambient term; the shade may exceed 1 and is clamped when written.
                    double shadeR = AmbientLight, shadeG = AmbientLight, shadeB = AmbientLight;
                    foreach (var l in lit)
                    {
                        var d = Math.Max(0.0, nx * l.Toward.x + ny * l.Toward.y + nz * l.Toward.z);
                        shadeR += d * l.R;
                        shadeG += d * l.G;
                        shadeB += d * l.B;
                    }
                    // Screen corners in pixels; depth is the view z.
                    var sx0 = sx[i0]; var sy0 = sy[i0];
                    var sx1 = sx[i1]; var sy1 = sy[i1];
                    var sx2 = sx[i2]; var sy2 = sy[i2];
                    var area = (sx1 - sx0) * (sy2 - sy0) - (sx2 - sx0) * (sy1 - sy0);
                    if (Math.Abs(area) < 1e-9f)
                        continue;
                    var minX = Math.Max(0, (int)Math.Floor(Math.Min(sx0, Math.Min(sx1, sx2))));
                    var maxX = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(sx0, Math.Max(sx1, sx2))));
                    var minY = Math.Max(0, (int)Math.Floor(Math.Min(sy0, Math.Min(sy1, sy2))));
                    var maxY = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(sy0, Math.Max(sy1, sy2))));
                    // The barycentric weights and the depth are linear in the pixel centre: each is a constant plus a slope in x and in y. A row then covers only the span
                    // where all three weights are non-negative (worked out from the slopes), and the depth test runs on the incremental depth before anything else is
                    // computed: the bounding-box scan with three cross products and two divisions a pixel cost 2.9 million tests for a 128 px icon of a busy world (31 ms).
                    var inv = 1.0 / area;
                    double b0x = (sy1 - sy2) * inv, b0y = (sx2 - sx1) * inv, b0k = ((double)sx1 * sy2 - (double)sx2 * sy1) * inv;
                    double b1x = (sy2 - sy0) * inv, b1y = (sx0 - sx2) * inv, b1k = ((double)sx2 * sy0 - (double)sx0 * sy2) * inv;
                    double b2x = -(b0x + b1x), b2y = -(b0y + b1y), b2k = 1.0 - b0k - b1k;
                    double zx = b0x * a.z + b1x * b.z + b2x * c.z, zy = b0y * a.z + b1y * b.z + b2y * c.z, zk = b0k * a.z + b1k * b.z + b2k * c.z;
                    var textured = tex != null && uv.Length == verts.Length;
                    if (!textured && tint.a <= 0f)
                        continue;
                    var flatR = (float)(tint.r * shadeR);
                    var flatG = (float)(tint.g * shadeG);
                    var flatB = (float)(tint.b * shadeB);
                    var flat = textured ? default : new Color32(ToByte(flatR), ToByte(flatG), ToByte(flatB), 255);
                    for (var y = minY; y <= maxY; y++)
                    {
                        double qy = y + 0.5;
                        double lo = minX + 0.5, hi = maxX + 0.5;
                        if (!ClipSpan(b0k + b0y * qy, b0x, ref lo, ref hi) || !ClipSpan(b1k + b1y * qy, b1x, ref lo, ref hi) || !ClipSpan(b2k + b2y * qy, b2x, ref lo, ref hi))
                            continue;
                        var xs = Math.Max(minX, (int)Math.Ceiling(lo - 0.5));
                        var xe = Math.Min(maxX, (int)Math.Floor(hi - 0.5));
                        var zRow = zk + zy * qy;
                        for (var x = xs; x <= xe; x++)
                        {
                            double qx = x + 0.5;
                            var z = (float)(zRow + zx * qx);
                            var at = y * w + x;
                            if (z >= depth[at])
                                continue;
                            if (!textured)
                            {
                                // Plan 2287: a transparent surface blends over the picture and leaves the depth as the opaque surfaces left it.
                                if (blend)
                                    BlendOver(px, at, flatR, flatG, flatB, tint.a);
                                else
                                {
                                    depth[at] = z;
                                    px[at] = flat;
                                }
                                trianglesDrawn++;
                                continue;
                            }
                            var b0 = (float)(b0k + b0x * qx + b0y * qy);
                            var b1 = (float)(b1k + b1x * qx + b1y * qy);
                            var b2 = 1f - b0 - b1;
                            var u = b0 * uv[i0].x + b1 * uv[i1].x + b2 * uv[i2].x;
                            var v = b0 * uv[i0].y + b1 * uv[i1].y + b2 * uv[i2].y;
                            var s = tex!.GetPixel(Math.Clamp((int)(u * tex.width), 0, Math.Max(0, tex.width - 1)), Math.Clamp((int)(v * tex.height), 0, Math.Max(0, tex.height - 1)));
                            var col = new Color(tint.r * s.r, tint.g * s.g, tint.b * s.b, tint.a * s.a);
                            if (col.a <= 0f)
                                continue;
                            if (blend)
                                BlendOver(px, at, (float)(col.r * shadeR), (float)(col.g * shadeG), (float)(col.b * shadeB), col.a);
                            else
                            {
                                depth[at] = z;
                                px[at] = new Color32(ToByte((float)(col.r * shadeR)), ToByte((float)(col.g * shadeG)), ToByte((float)(col.b * shadeB)), 255);
                            }
                            trianglesDrawn++;
                        }
                    }
                }
            }
            LastDraw = $"onLayers {onLayers} withMesh {withMesh} culled {culled} triangles {trianglesSeen} drawn px {trianglesDrawn}";
            if (onLayers > 200 && Heavy.Count < 4)
            {
                var chain = new List<string>();
                for (var t = cam.transform; t != null && chain.Count < 5; t = t.parent)
                    chain.Add(t.gameObject.name);
                Heavy.Add($"camera '{cam.name}' chain [{string.Join("<", chain)}] at {cam.transform.position} ortho {cam.orthographic} size {cam.orthographicSize} fov {cam.fieldOfView} clip {cam.nearClipPlane}..{cam.farClipPlane} target '{rt.name}' enabled {cam.enabled} depth {cam.depth}");
            }
            rt.PeriapsisVersion++;
            Signatures.Remove(rt);
            Signatures.Add(rt, new Drawn(signature, rt.PeriapsisVersion, ViewMatrices(visible, view)));
            if (!Diagnostics)
                return;
            // The picture's covered box (pixels with alpha), for the harness's framing numbers.
            int x0 = w, x1 = -1, y0 = h, y1 = -1, covered = 0;
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    if (px[y * w + x].a > 0)
                    {
                        covered++;
                        x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                        y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                    }
            var worldObjects = new List<GameObject>(Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects);
            var p = cam.transform.position;
            var fwd = cam.transform.forward;
            var layers = new SortedSet<int>();
            foreach (var r in visible)
                if (r.gameObject != null)
                    layers.Add(r.gameObject.layer);
            // Diagnostic: every mesh renderer of the world, active or not, with its layer (the icon's model is not among the drawn ones).
            int allMeshes = 0, inactiveMeshes = 0, skinned = 0;
            var sample = new List<string>();
            var nearRoots = new List<string>();
            var camPos = cam.transform.position;
            foreach (var go in worldObjects)
            {
                foreach (var mr in go.GetComponents<MeshRenderer>())
                {
                    allMeshes++;
                    if (!go.activeInHierarchy)
                        inactiveMeshes++;
                    if (sample.Count < 6 && (go.layer != 0 || !go.activeInHierarchy))
                        sample.Add($"{go.name}@{go.layer}{(go.activeInHierarchy ? "" : " off")}");
                }
                foreach (var sk in go.GetComponents<SkinnedMeshRenderer>())
                    if (sk.enabled && go.activeInHierarchy && ((cam.cullingMask >> go.layer) & 1) != 0)
                        skinned++;
                // Diagnostic: the roots near the camera (an icon's model is placed in front of its camera), with their layer, state and mesh renderers.
                if (go.transform.parent == null && nearRoots.Count < 6 && Vector3.Distance(go.transform.position, camPos) < 3f)
                    nearRoots.Add($"{go.name} at ({go.transform.position.x:0.0},{go.transform.position.y:0.0},{go.transform.position.z:0.0}) layer {go.layer}, "
                        + $"{(go.activeSelf ? "on" : "off")}, {go.GetComponentsInChildren<MeshRenderer>(true).Length} mesh renderers under it"
                        + (go.name == "icon" ? " children [" + string.Join(", ", ChildInfo(go.transform)) + "]" : ""));
            }
            Near = string.Join("; ", nearRoots);
            var projection = ortho ? $"orthographic, size {halfHeight:0.###}" : $"perspective, fov {cam.fieldOfView:0.#}";
            var lightNote = string.Join(", ", lights.ConvertAll(l => $"toward ({l.Toward.x:0.00},{l.Toward.y:0.00},{l.Toward.z:0.00}) x{Math.Max(l.R, Math.Max(l.G, l.B)):0.###} layers 0x{l.LayerMask:X}"));
            Last = $"{w}x{h} target, {projection}, near {near:0.###}, far {far:0.###}, clear {cam.clearFlags} {cam.backgroundColor}, "
                + $"camera at ({p.x:0.00},{p.y:0.00},{p.z:0.00}) forward ({fwd.x:0.00},{fwd.y:0.00},{fwd.z:0.00}), culling 0x{cam.cullingMask:X}; "
                + $"{onLayers} of {visible.Count} mesh renderers on the camera's layers, {withMesh} with a mesh ({trianglesSeen} triangles, {trianglesClipped} clipped by near/far); "
                + $"{trianglesDrawn} triangle pixels drawn, {covered} of {w * h} pixels covered ({100.0 * covered / Math.Max(1, w * h):0.0}%), "
                + (covered > 0 ? $"covered box x {x0}..{x1}, y {y0}..{y1}; " : "no covered pixel; ")
                + $"drawn [{string.Join("; ", drawn)}]; {lights.Count} directional light(s) [{lightNote}], ambient {AmbientLight}; "
                + $"skinned renderers on the layers {skinned}; renderers' layers [{string.Join(",", layers)}]; "
                + $"world: {allMeshes} mesh renderers, {inactiveMeshes} inactive, off-layer or inactive sample [{string.Join(", ", sample)}]";
            Recent.Add(Last);
            if (Recent.Count > 16)
                Recent.RemoveAt(0);
            // Plan 2236: KIS's own cameras (the person's portrait is "KASCamItem", parented to the part) are logged (DiagnosticLine), so the run's log shows the pose
            // and target of each one (the notes above reach only the harness report). Capped: KIS renders ten icons a frame.
            // Plan 2236: the name KIS gives is the camera's GameObject's ("KASCamItem..."); the component's own name is not checked here.
            // Plan 2237: the name test was wrong (run 1 logged no KASCam camera while the portrait was drawn, and the icons used up the cap). Now the first draw of each
            // camera name is logged, whatever its name, so the portrait's camera shows once; the cap counts those lines only.
            if (Diagnostics && KisCameraLogLines < KisCameraLogLimit && LoggedCameraNames.Add(cam.gameObject.name))
            {
                KisCameraLogLines++;
                var local = cam.transform.localPosition;
                var euler = cam.transform.localEulerAngles;
                var parent = cam.transform.parent != null ? cam.transform.parent.name : "(none)";
                DiagnosticLine($"[camera-diag] '{cam.gameObject.name}' parent '{parent}' local ({local.x:0.###},{local.y:0.###},{local.z:0.###}) "
                    + $"localEuler ({euler.x:0.#},{euler.y:0.#},{euler.z:0.#}) target '{rt.name}' {w}x{h}: {Last}");
            }
        }

        /// <summary>
        /// Plan 2236: a diagnostic line into the run's log, through the engine runtime's log sink (the one the modhost's own messages use; stderr is not in the
        /// harness log file). Without a runtime, stderr.
        /// </summary>
        /// <summary>Plan 2239: a transform's name path from its root (<c>part/model/octoBody</c>), for the diagnostic's drawn list.</summary>
        private static string PathOf(Transform t)
        {
            var path = t.name;
            for (var p = t.parent; p != null; p = p.parent)
                path = p.name + "/" + path;
            return path;
        }

        /// <summary>Plan 2275: copies the stand-in does not perform (<c>Graphics.Blit</c>, <c>Texture2D.ReadPixels</c>): counted, and the first 20 logged under the diagnostic flag.</summary>
        public static int CopyCount { get; private set; }

        public static void NoteCopy(string call, Texture source, Texture dest)
        {
            CopyCount++;
            if (!Diagnostics || CopyCount > 20)
                return;
            DiagnosticLine($"[camera-diag] {call} #{CopyCount}: source '{source?.name}' {source?.width}x{source?.height} {source?.GetType().Name}, destination '{dest?.name}' {dest?.width}x{dest?.height} {dest?.GetType().Name}");
        }

        private static void DiagnosticLine(string text)
        {
            if (Periapsis.ModHost.Native.Engine.EngineRuntime.Current?.LogSink is { } sink)
                sink(Periapsis.ModHost.Native.Engine.LogKind.Info, text);
            else
                Console.Error.WriteLine(text);
        }

        /// <summary>Plan 2236: how many KIS camera lines the diagnostic has written so far.</summary>
        private static int KisCameraLogLines;

        /// <summary>Plan 2237 (diagnostic): the camera names already logged, so each name shows once.</summary>
        private static readonly HashSet<string> LoggedCameraNames = new HashSet<string>();

        /// <summary>Plan 2236: how many draws of a render target the diagnostic has written so far.</summary>
        private static int KisRefreshLogLines;

        /// <summary>Plan 2236: the most draws of a render target the diagnostic writes in one run.</summary>
        private const int KisRefreshLogLimit = 400;

        /// <summary>Plan 2236: the most KIS camera lines the diagnostic writes in one run.</summary>
        private const int KisCameraLogLimit = 40;

        /// <summary>
        /// Plan 1914: the enabled directional lights of the world, in the camera's view space. Only directional lights are modelled: a light's direction is
        /// its transform's forward, the light comes from the opposite way [H: a Unity directional light].
        /// </summary>
        private static List<ViewLight> ViewLights(List<Light> lights, Matrix4x4 view)
        {
            var list = new List<ViewLight>();
            foreach (var light in lights)
            {
                var go = light.gameObject;
                if (light.Destroyed || go == null || !light.enabled || !go.activeInHierarchy || light.type != LightType.Directional || light.intensity <= 0f)
                    continue;
                var toward = view.MultiplyVector(-go.transform.forward).normalized;
                var c = light.color;
                list.Add(new ViewLight(toward, light.intensity * c.r, light.intensity * c.g, light.intensity * c.b, light.cullingMask));
            }
            return list;
        }

        /// <summary>
        /// Plan 2138: the world's mesh renderers (with their objects, in the order of the world's object list) and lights, as one snapshot. Valid while the
        /// structure the scan reads is unchanged: the object list's count, the component, activity and parent versions, the renderer registry's version.
        /// A render still tests a renderer's layer, enabled flag, destruction and activity itself, so the list holds every mesh renderer of the world.
        /// </summary>
        private sealed class WorldSnapshot
        {
            public (int Objects, int Components, int Active, int Parent, int Renderers) Key;
            public readonly List<(GameObject Object, MeshRenderer Mesh)> Meshes = new List<(GameObject, MeshRenderer)>();
            public readonly List<Light> Lights = new List<Light>();
        }

        private static WorldSnapshot _world;

        /// <summary>On (the default); a test turns it off to compare every picture against a snapshot made for that picture alone.</summary>
        public static bool WorldCache { get; set; } = true;

        /// <summary>The world's snapshot, rebuilt only when its key changes (a copy of the object list, as the per-render scan made: GetComponents may add objects).</summary>
        private static WorldSnapshot WorldFor()
        {
            var objects = Periapsis.ModHost.Native.Engine.EngineRuntime.Current.Objects;
            if (WorldCache && _world is { } known && known.Key == WorldKey(objects.Count))
                return known;
            var copy = new List<GameObject>(objects);
            var built = new WorldSnapshot();
            foreach (var go in copy)
            {
                var components = go.Components;
                for (var i = 0; i < components.Count; i++)
                {
                    if (components[i] is MeshRenderer mesh)
                        built.Meshes.Add((go, mesh));
                    else if (components[i] is Light light)
                        built.Lights.Add(light);
                }
            }
            built.Key = WorldKey(objects.Count);
            _world = built;
            CameraRasterWorldBuilds++;
            return built;
        }

        private static (int, int, int, int, int) WorldKey(int objectCount) =>
            (objectCount, GameObject.ComponentVersion, GameObject.ActiveVersion, Transform.ParentVersion, Renderer.PeriapsisVersion);

        /// <summary>Plan 2138 (diagnostic): how many times the world snapshot was rebuilt (a picture of each icon of a frame shares one).</summary>
        public static long CameraRasterWorldBuilds { get; private set; }

        /// <summary>What a camera last worked out from the world: the models in its view, the world's lights, and how many models were outside.</summary>
        private sealed record Analysis(double AtMs, bool Heavy, List<Renderer> Visible, List<Light> Lights, int Culled);

        private static readonly ConditionalWeakTable<RenderTexture, StrongBox<Analysis>> AnalysisTable = new ConditionalWeakTable<RenderTexture, StrongBox<Analysis>>();

        private static readonly AnalysisStore Analyses = new AnalysisStore();

        private sealed class AnalysisStore
        {
            public bool TryGetValue(RenderTexture rt, out Analysis analysis)
            {
                if (AnalysisTable.TryGetValue(rt, out var box))
                {
                    analysis = box.Value;
                    return true;
                }
                analysis = null;
                return false;
            }

            public void Remove(RenderTexture rt) => AnalysisTable.Remove(rt);

            public void Add(RenderTexture rt, Analysis analysis) => AnalysisTable.Add(rt, new StrongBox<Analysis>(analysis));
        }

        /// <summary>How long a heavy analysis stands (see the render).</summary>
        public const double AnalysisReuseMilliseconds = 250.0;

        private readonly record struct Drawn(int Hash, int Version, Matrix4x4[] Views);

        private static readonly SignatureTable Signatures = new SignatureTable();

        /// <summary>What a target was last drawn from (a hash of the camera, the renderers on its layers and the lights) and the version the draw left.</summary>
        private sealed class SignatureTable
        {
            private readonly ConditionalWeakTable<RenderTexture, StrongBox<Drawn>> _table = new ConditionalWeakTable<RenderTexture, StrongBox<Drawn>>();

            public bool TryGetValue(RenderTexture rt, out Drawn drawn)
            {
                if (_table.TryGetValue(rt, out var box))
                {
                    drawn = box.Value;
                    return true;
                }
                drawn = default;
                return false;
            }

            public void Remove(RenderTexture rt) => _table.Remove(rt);

            public void Add(RenderTexture rt, Drawn drawn) => _table.Add(rt, new StrongBox<Drawn>(drawn));
        }

        /// <summary>Renders skipped because nothing the picture depends on had changed.</summary>
        public static long SkipCount { get; private set; }

        /// <summary>Probe: which part of the signature (camera, lights, renderers) differed at the last render, and what that render covered.</summary>
        public static string Probe { get; private set; } = "";

        private static readonly ConditionalWeakTable<RenderTexture, StrongBox<(int Cam, int Light, int Rend)>> PartsOf = new ConditionalWeakTable<RenderTexture, StrongBox<(int Cam, int Light, int Rend)>>();

        private sealed class Box
        {
            public int Revision = -1;
            public int Count = -1;
            public Vector3 Min, Max;
        }

        private static readonly ConditionalWeakTable<Mesh, Box> Boxes = new ConditionalWeakTable<Mesh, Box>();

        /// <summary>
        /// Whether a mesh's box, placed by <paramref name="model"/>, lies wholly outside the camera's view: beyond one side of the frustum (an orthographic box of half
        /// width and height, or a perspective pyramid: |x| against z times <paramref name="slopeX"/>, |y| against z times <paramref name="slopeY"/>), or wholly before the
        /// near plane or past the far one. The box is the mesh's own vertices' (kept per mesh and revision).
        /// </summary>
        private static bool OutsideView(Mesh mesh, Matrix4x4 model, Matrix4x4 view, bool ortho, double halfWidth, double halfHeight, double slopeX, double slopeY, double near, double far)
        {
            var verts = mesh.vertices;
            if (verts == null || verts.Length == 0)
                return true;
            var box = Boxes.GetOrCreateValue(mesh);
            if (box.Revision != mesh.Revision || box.Count != verts.Length)
            {
                var lo = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                var hi = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                foreach (var v in verts)
                {
                    lo = Vector3.Min(lo, v);
                    hi = Vector3.Max(hi, v);
                }
                box.Min = lo;
                box.Max = hi;
                box.Revision = mesh.Revision;
                box.Count = verts.Length;
            }
            var toView = view * model;
            int left = 0, right = 0, below = 0, above = 0, front = 0, back = 0;
            for (var i = 0; i < 8; i++)
            {
                var p = toView.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? box.Min.x : box.Max.x, (i & 2) == 0 ? box.Min.y : box.Max.y, (i & 4) == 0 ? box.Min.z : box.Max.z));
                if (p.z < near) front++;
                if (p.z > far) back++;
                // A perspective view's sides open with the depth; a corner behind the camera is not outside a side (the near test holds it).
                var wx = ortho ? halfWidth : p.z * slopeX;
                var wy = ortho ? halfHeight : p.z * slopeY;
                if (!ortho && p.z <= 0)
                    continue;
                if (p.x < -wx) left++;
                if (p.x > wx) right++;
                if (p.y < -wy) below++;
                if (p.y > wy) above++;
            }
            return front == 8 || back == 8 || left == 8 || right == 8 || below == 8 || above == 8;
        }

        /// <summary>Narrows the pixel-centre span [lo, hi] of a row to where <c>constant + slope * x</c> is not negative; false when no centre is left.</summary>
        private static bool ClipSpan(double constant, double slope, ref double lo, ref double hi)
        {
            const double Tolerance = 1e-9;
            if (Math.Abs(slope) < 1e-15)
                return constant >= -Tolerance;
            var edge = (-constant - Tolerance) / slope;
            if (slope > 0.0)
                lo = Math.Max(lo, edge);
            else
                hi = Math.Min(hi, edge);
            return lo <= hi;
        }

        private static readonly ConditionalWeakTable<RenderTexture, StrongBox<int[]>> EachOf = new ConditionalWeakTable<RenderTexture, StrongBox<int[]>>();

        public static string ChangedWhy { get; private set; } = "";

        public static long Changes { get; private set; }

        public static List<string> Heavy { get; } = new List<string>();

        /// <summary>Probe: what the last real render covered.</summary>
        public static string LastDraw { get; private set; } = "";

        private static int Signature(Camera cam, RenderTexture rt, List<Renderer> renderers, List<ViewLight> lights)
        {
            var h = new HashCode();
            var hr = new HashCode();
            var hl = new HashCode();
            h.Add(rt.width);
            h.Add(rt.height);
            h.Add(cam.clearFlags);
            h.Add(cam.backgroundColor);
            h.Add(cam.orthographic);
            h.Add(cam.orthographicSize);
            h.Add(cam.fieldOfView);
            h.Add(cam.nearClipPlane);
            h.Add(cam.farClipPlane);
            h.Add(cam.cullingMask);
            // The camera's own pose is not hashed: the picture is of the models as the camera sees them (their matrices in the camera's space, below), so a camera
            // that stands on a turning body with everything it sees (KAS's item camera on the person on the pad) draws the same picture each frame. The numbers are
            // rounded to a millimetre (a unit rotation entry to a thousandth), below a pixel of any icon.
            var view = cam.transform.worldToLocalMatrix;
            var camPart = h.ToHashCode();
            foreach (var l in lights)
            {
                // A direction to 1/256 (a shade changes by under one 8-bit level): a light that turns with the scene's slow frame does not redraw the picture each second.
                hl.Add((int)Math.Round(l.Toward.x * 256f));
                hl.Add((int)Math.Round(l.Toward.y * 256f));
                hl.Add((int)Math.Round(l.Toward.z * 256f));
                hl.Add(l.R);
                hl.Add(l.G);
                hl.Add(l.B);
                hl.Add(l.LayerMask);
            }
            var each = Probing ? new int[renderers.Count * 2] : null;
            var at = 0;
            foreach (var r in renderers)
            {
                var hs = new HashCode();
                var hm = new HashCode();
                hs.Add(r);
                var mesh = r.gameObject?.GetComponent<MeshFilter>()?.sharedMesh;
                hs.Add(mesh);
                hs.Add(mesh?.vertexCount ?? 0);
                var mat = r.PeriapsisMaterialInUse;
                hs.Add(mat);
                if (mat != null)
                {
                    hs.Add(mat.mainTexture);
                    hs.Add((mat.mainTexture as Texture2D)?.PeriapsisVersion ?? 0);
                    hs.Add(mat.HasProperty("_Color") ? mat.color : new Color(1f, 1f, 1f, 1f));
                }
                var hStatic = hs.ToHashCode();
                // Where a model is does not go into the hash: the draw looks at how far each has moved since the last draw (see Moved).
                if (each != null)
                {
                    AddMatrix(ref hm, view * r.transform.localToWorldMatrix);
                    each[at++] = hStatic;
                    each[at++] = hm.ToHashCode();
                }
                hr.Add(hStatic);
            }
            var parts = (camPart, hl.ToHashCode(), hr.ToHashCode());
            if (Probing)
                ProbeChange(cam, rt, renderers, lights, each, parts);
            return HashCode.Combine(parts.camPart, parts.Item2, parts.Item3);
        }

        /// <summary>Probe (<c>PERIAPSIS_CAMERA_PROBE=1</c>): which part of a target's signature changed since its last call, and the first model that did.</summary>
        private static void ProbeChange(Camera cam, RenderTexture rt, List<Renderer> renderers, List<ViewLight> lights, int[] each, (int, int, int) parts)
        {
            var eachPrev = EachOf.GetValue(rt, _ => new StrongBox<int[]>(Array.Empty<int>()));
            if (eachPrev.Value.Length == each.Length && renderers.Count > 0)
                for (var i = 0; i < each.Length; i += 2)
                    if (each[i] != eachPrev.Value[i] || each[i + 1] != eachPrev.Value[i + 1])
                    {
                        var rr = renderers[i / 2];
                        var mf = rr.gameObject?.GetComponent<MeshFilter>()?.sharedMesh;
                        ChangedWhy = $"{rr.gameObject?.name} static {each[i] != eachPrev.Value[i]} matrix {each[i + 1] != eachPrev.Value[i + 1]} verts {mf?.vertexCount}";
                        break;
                    }
            if (eachPrev.Value.Length != each.Length)
                ChangedWhy = $"renderer count {eachPrev.Value.Length / 2} to {renderers.Count}";
            eachPrev.Value = each;
            var prev = PartsOf.GetValue(rt, _ => new StrongBox<(int Cam, int Light, int Rend)>());
            var p0 = prev.Value;
            if (p0.Cam != parts.Item1 || p0.Light != parts.Item2 || p0.Rend != parts.Item3)
            {
                Changes++;
                Probe = $"changed: cam {parts.Item1 != p0.Cam} light {parts.Item2 != p0.Light} renderers {parts.Item3 != p0.Rend} ({renderers.Count} renderers, {lights.Count} lights, mask 0x{cam.cullingMask:X}, {rt.width}x{rt.height})";
            }
            prev.Value = (parts.Item1, parts.Item2, parts.Item3);
        }

        /// <summary>The probes of the harness (the cost by camera, what changed between two calls) are on only with <c>PERIAPSIS_CAMERA_PROBE=1</c>.</summary>
        public static bool Probing { get; set; } = Environment.GetEnvironmentVariable("PERIAPSIS_CAMERA_PROBE") == "1";

        /// <summary>The probe's own hash of a model's matrix (a millimetre, a thousandth): what <see cref="ChangedWhy"/> names. The draw decision is <see cref="Moved"/>.</summary>
        private static void AddMatrix(ref HashCode h, Matrix4x4 m)
        {
            h.Add(Q(m.m00)); h.Add(Q(m.m01)); h.Add(Q(m.m02)); h.Add(Q(m.m03));
            h.Add(Q(m.m10)); h.Add(Q(m.m11)); h.Add(Q(m.m12)); h.Add(Q(m.m13));
            h.Add(Q(m.m20)); h.Add(Q(m.m21)); h.Add(Q(m.m22)); h.Add(Q(m.m23));
        }

        private static int Q(float v) => float.IsFinite(v) ? (int)Math.Clamp(Math.Round(v * 1000.0), int.MinValue, int.MaxValue) : 0;

        /// <summary>How far a model may have moved in the picture since it was drawn, in pixels, before the picture is drawn again.</summary>
        public const double RedrawPixels = 1.0;

        /// <summary>The camera-space matrices of the models, in list order (what a draw leaves for <see cref="Moved"/>).</summary>
        private static Matrix4x4[] ViewMatrices(List<Renderer> renderers, Matrix4x4 view)
        {
            var result = new Matrix4x4[renderers.Count];
            for (var i = 0; i < result.Length; i++)
                result[i] = view * renderers[i].transform.localToWorldMatrix;
            return result;
        }

        /// <summary>
        /// True when a model has moved, in the picture, more than <see cref="RedrawPixels"/> since the target was drawn: a corner of its box is compared between the two
        /// camera-space matrices, in pixels at the model's depth. A body that turns slowly under a camera that does not (the scene's frame against a person standing on the
        /// pad: 0.0003 rad a second, 2 mm a second at a model 7 m across, and KIS's icon models turning slowly) changed a hash of rounded matrices at every look, a full draw
        /// of 33 ms each second, and the sum of a draw's changes under a pixel is invisible.
        /// </summary>
        private static bool Moved(Matrix4x4[] before, List<Renderer> renderers, Matrix4x4 view, Camera cam, int pixelsHigh)
        {
            if (before == null || before.Length != renderers.Count)
                return true;
            var near = Math.Max(1e-4f, cam.nearClipPlane);
            var tan = Math.Tan(cam.fieldOfView * Math.PI / 360.0);
            for (var i = 0; i < before.Length; i++)
            {
                var now = view * renderers[i].transform.localToWorldMatrix;
                var was = before[i];
                var lo = new Vector3(-0.5f, -0.5f, -0.5f);
                var hi = new Vector3(0.5f, 0.5f, 0.5f);
                if (renderers[i].gameObject?.GetComponent<MeshFilter>()?.sharedMesh is { } mesh && Boxes.TryGetValue(mesh, out var box) && box.Count > 0)
                {
                    lo = box.Min;
                    hi = box.Max;
                }
                var depth = Math.Max(near, Math.Max(now.m23, was.m23));
                var pixel = (cam.orthographic ? 2.0 * cam.orthographicSize : 2.0 * depth * tan) / Math.Max(1, pixelsHigh);
                var limit = pixel * RedrawPixels;
                for (var corner = 0; corner < 8; corner++)
                {
                    var c = new Vector3((corner & 1) == 0 ? lo.x : hi.x, (corner & 2) == 0 ? lo.y : hi.y, (corner & 4) == 0 ? lo.z : hi.z);
                    var d = now.MultiplyPoint3x4(c) - was.MultiplyPoint3x4(c);
                    if (Math.Abs(d.x) > limit || Math.Abs(d.y) > limit || (!cam.orthographic && Math.Abs(d.z) > limit))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The harness's notes of a render (<see cref="Last"/>, <see cref="Recent"/>, <see cref="Near"/>) read every object of the world a second time, with arrays and
        /// a long text each, and KIS renders ten icons a frame: on only with <c>PERIAPSIS_CAMERA_DIAG=1</c> (the KIS item-icon check sets it) or by this property.
        /// </summary>
        public static bool Diagnostics { get; set; } = Environment.GetEnvironmentVariable("PERIAPSIS_CAMERA_DIAG") == "1";

        /// <summary>Renders made so far (a check reads the difference over a stretch of frames: the raster is the costly call of an icon).</summary>
        public static long RenderCount { get; private set; }

        /// <summary>Plan 1901 (diagnostic): what the last render drew, for the harness report.</summary>
        public static string Last { get; private set; } = "";

        /// <summary>Plan 1914 (diagnostic): the notes of the last renders, oldest first (each icon of a window is a render of its own).</summary>
        public static List<string> Recent { get; } = new List<string>();

        /// <summary>Plan 1901 (diagnostic): the scene roots within 3 m of the last render's camera.</summary>
        public static string Near { get; private set; } = "";

        /// <summary>
        /// Draws the render texture's camera again when it was last rendered at least <see cref="RefreshSeconds"/> ago (or never). Called where the texture is
        /// drawn (an interface draws it each pass): the picture is made when it is read, and a picture of a part is not redrawn every frame.
        /// </summary>
        public static void Refresh(RenderTexture rt)
        {
            if (rt == null || rt.width <= 0 || rt.height <= 0)
                return;
            var now = Clock.Elapsed.TotalSeconds;
            if (LastRender.TryGetValue(rt, out var last) && now - last.Value < RefreshSeconds)
                return;
            var targeting = new List<string>();
            foreach (var cam in Camera.allCameras)
                if (cam.targetTexture == rt)
                {
                    targeting.Add(cam.gameObject.name);
                    Render(cam);
                }
            // Plan 2236 (diagnostic): each picture drawn is named with the cameras aimed at it, so a portrait that is not rendered shows in the log.
            if (Diagnostics && KisRefreshLogLines < KisRefreshLogLimit)
            {
                KisRefreshLogLines++;
                DiagnosticLine($"[camera-diag] draw of target {rt.width}x{rt.height}: {targeting.Count} camera(s) aimed at it of {Camera.allCamerasCount} [{string.Join(", ", targeting)}]");
            }
            Stamp(rt);
        }

        /// <summary>Plan 1901 (diagnostic): a transform's children as name, layer and state, one level down.</summary>
        private static List<string> ChildInfo(Transform t)
        {
            var list = new List<string>();
            for (var i = 0; i < t.childCount && list.Count < 6; i++)
            {
                var c = t.GetChild(i);
                list.Add($"{c.gameObject.name}@{c.gameObject.layer}{(c.gameObject.activeSelf ? "" : " off")}"
                    + $"{(c.childCount > 0 ? " (" + string.Join("/", ChildInfo(c)) + ")" : "")}");
            }
            return list;
        }

        private static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);

        /// <summary>
        /// Plan 2287: a surface blended over the picture by its alpha (the Standard shader's Transparent mode: the colour is multiplied by the alpha and the
        /// picture behind keeps the rest). Its alpha is the picture's own, so the face of a kerbal shows through a visor's glass.
        /// </summary>
        private static void BlendOver(Color32[] px, int at, float r, float g, float b, float a)
        {
            var d = px[at];
            var keep = 1f - a;
            px[at] = new Color32(
                ToByte(r * a + d.r / 255f * keep),
                ToByte(g * a + d.g / 255f * keep),
                ToByte(b * a + d.b / 255f * keep),
                ToByte(a + d.a / 255f * keep));
        }

        /// <summary>
        /// Plan 2287: the renderers with the opaque ones first and the transparent ones after them, so the transparent ones are drawn against the opaque depth
        /// (the list is returned as it is when nothing is transparent).
        /// </summary>
        private static List<Renderer> OpaqueFirst(List<Renderer> renderers)
        {
            var anyTransparent = false;
            foreach (var r in renderers)
                if (IsTransparent(r))
                {
                    anyTransparent = true;
                    break;
                }
            if (!anyTransparent)
                return renderers;
            var ordered = new List<Renderer>(renderers.Count);
            foreach (var r in renderers)
                if (!IsTransparent(r))
                    ordered.Add(r);
            foreach (var r in renderers)
                if (IsTransparent(r))
                    ordered.Add(r);
            return ordered;
        }

        private static bool IsTransparent(Renderer r) => r.PeriapsisMaterialInUse is { } m && m.renderQueue >= TransparentQueue;

        private static Color32 ToColor32(Color c) => new Color32(ToByte(c.r), ToByte(c.g), ToByte(c.b), ToByte(c.a));

        private static void Stamp(RenderTexture rt)
        {
            var now = Clock.Elapsed.TotalSeconds;
            if (LastRender.TryGetValue(rt, out var box))
                box.Value = now;
            else
                LastRender.Add(rt, new StrongBox<double>(now));
        }
    }

    public partial class RenderTexture
    {
        /// <summary>Plan 1901 (not a loader literal): the pixels as RGBA bytes, top row first (the head's picture order; the engine keeps rows bottom first).</summary>
        public byte[] PeriapsisRgbaTopDown()
        {
            var px = PeriapsisPixels;
            var o = new byte[px.Length * 4];
            for (var y = 0; y < height; y++)
            {
                var src = (height - 1 - y) * width;
                for (var x = 0; x < width; x++)
                {
                    var c = px[src + x];
                    var at = (y * width + x) * 4;
                    o[at] = c.r;
                    o[at + 1] = c.g;
                    o[at + 2] = c.b;
                    o[at + 3] = c.a;
                }
            }
            return o;
        }
    }
}
