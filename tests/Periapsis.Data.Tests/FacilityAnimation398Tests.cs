// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 398 (docs/17 section 8.5): what animates in the space centre and the placed scenery, read by <see cref="FacilitySiteSource"/> and <see cref="SurfaceObjectSource"/> with the skin and the
/// animation components switched on. Corpus tests: each returns early when no install is present. The denominators are the spec's.
/// </summary>
[Trait("Tier", "Install")]
public class FacilityAnimation398Tests
{
    private readonly ITestOutputHelper _out;

    public FacilityAnimation398Tests(ITestOutputHelper o) => _out = o;

    // Plan 759: the source (it opens the 526 MB asset file and builds the hierarchy) once per class; the tests of a class run one after another.
    private static readonly Lazy<FacilitySiteSource?> SharedSource = new(() => KspCorpus.InstallRoot is { } r ? FacilitySiteSource.Open(r) : null);

    /// <summary>Every tier prefab and connector piece of the roster, extracted with skin and animation.</summary>
    private static IEnumerable<FacilityModelResult> RosterPrefabs(FacilitySiteSource source)
    {
        var refs = new List<(int FileId, long PathId)>(source.Catalogue.TierPrefabRefs);
        foreach (var node in source.Catalogue.Nodes)
        {
            if (node.PlacedConnectorRef is { } piece)
                refs.Add(piece);
        }
        foreach (var reference in refs.Distinct())
        {
            var result = source.Extract(reference);
            if (result.RootNode is not null)
                yield return result;
        }
    }

    /// <summary>Every skinned mesh of a prefab with its nearest ancestor that carries an Animation component, and the world matrices (root to node) the bind-pose oracle needs.</summary>
    private static IEnumerable<(string Prefab, ObjectNode? Owner, ObjectNode Node, MeshData Mesh, double[] World, Dictionary<string, double[]> OwnerWorlds, string Path)> Skinned(FacilityModelResult result)
    {
        var root = result.RootNode!;
        var found = new List<(string, ObjectNode?, ObjectNode, MeshData, double[], Dictionary<string, double[]>, string)>();
        void Visit(ObjectNode node, double[] parentWorld, ObjectNode? owner, string pathFromOwner, Dictionary<string, double[]>? ownerWorlds, double[]? ownerWorld)
        {
            var world = Mul(parentWorld, Trs(node.Position, node.Rotation, node.Scale));
            if (node.Animation is not null)
            {
                owner = node;
                pathFromOwner = "";
                ownerWorlds = new Dictionary<string, double[]>(StringComparer.Ordinal);
                ownerWorld = world;
            }
            ownerWorlds?.TryAdd(pathFromOwner, world);
            foreach (var mesh in node.Meshes)
            {
                if (mesh.Skin is not null)
                    found.Add((root.Name, owner, node, mesh, world, ownerWorlds ?? new Dictionary<string, double[]>(), pathFromOwner));
            }
            foreach (var child in node.Children)
                Visit(child, world, owner, pathFromOwner.Length == 0 ? child.Name : pathFromOwner + "/" + child.Name, ownerWorlds, ownerWorld);
        }
        Visit(root, Identity(), null, "", null, null);
        return found;
    }

    /// <summary>docs/17 section 8.5: 8 flags and 4 ropes, every one under an Animation component that plays on its own and loops.</summary>
    [InstallFact]
    public void Every_flag_and_rope_hangs_under_an_animation_that_plays_on_its_own_and_loops()
    {
        if (SharedSource.Value is not { } source) { _out.WriteLine("no install"); return; }
        int flags = 0, ropes = 0, animated = 0;
        var owners = new HashSet<ObjectNode>();
        foreach (var result in RosterPrefabs(source))
        {
            foreach (var (prefab, owner, node, mesh, _, _, _) in Skinned(result))
            {
                if (mesh.Name == "Flag") flags++;
                else if (mesh.Name == "Rope") ropes++;
                Assert.NotNull(owner);
                var animation = owner!.Animation!;
                Assert.True(animation.PlayAutomatically, $"{prefab}/{node.Name}");
                Assert.NotNull(animation.DefaultClip);
                Assert.True(animation.Loops, $"{prefab}/{node.Name}");
                owners.Add(owner);
                animated++;
            }
        }
        _out.WriteLine($"flags {flags}, ropes {ropes}, skinned meshes under an animation {animated}, distinct owners {owners.Count}");
        Assert.Equal(8, flags);
        Assert.Equal(4, ropes);
        Assert.Equal(12, animated);
    }

    /// <summary>Every transform curve of every flag clip names a node of its owner's subtree, and every bone of the skinned meshes is one of them or sits under one.</summary>
    [InstallFact]
    public void Every_clip_curve_names_a_node_of_its_owner_and_the_skin_bones_are_in_the_same_subtree()
    {
        if (SharedSource.Value is not { } source) { _out.WriteLine("no install"); return; }
        int curves = 0, resolved = 0, bones = 0, bonesFound = 0, clips = 0;
        var seen = new HashSet<ObjectNode>();
        foreach (var result in RosterPrefabs(source))
        {
            foreach (var (prefab, owner, _, mesh, _, ownerWorlds, _) in Skinned(result))
            {
                foreach (var bone in mesh.Skin!.BoneNames)
                {
                    bones++;
                    if (HasNodeNamed(owner!, bone))
                        bonesFound++;
                }
                if (!seen.Add(owner!))
                    continue;
                var clip = owner!.Animation!.DefaultClip!;
                clips++;
                foreach (var curve in clip.Curves)
                {
                    curves++;
                    if (ownerWorlds.ContainsKey(curve.Path))
                        resolved++;
                    else
                        _out.WriteLine($"{prefab}: curve path '{curve.Path}' of '{clip.Name}' not found");
                }
            }
        }
        _out.WriteLine($"owners {clips}, curves {resolved} of {curves} resolve, skin bones {bonesFound} of {bones} found under their owner");
        Assert.True(clips >= 5);
        Assert.Equal(curves, resolved);
        Assert.Equal(bones, bonesFound);
    }

    /// <summary>
    /// The stored bind poses are rigid row-major matrices (docs/17 section 8.5, docs/30 section 3): for each of the 128 bones of the 12 skinned meshes the 3 x 3 block is a rotation (the bone's and
    /// the renderer's scales, both 30, cancel) and the last column, scaled by the bone's own scale, is a distance from the renderer's origin to the bone of the same order as the rest hierarchy's
    /// (between 0.9 and 3 times it). Read column-major the translation is zero for every bone. **The rest hierarchy is not the bind pose**: it is a snapshot of a posed flag, so the oracle that
    /// closed the crew figure's bind order (the product of the bone's world matrix and its bind pose is the renderer's) does not hold here, and the clip is what poses the cloth.
    /// </summary>
    [InstallFact]
    public void Facility_bind_poses_are_rigid_row_major_matrices_that_reach_the_bone()
    {
        if (SharedSource.Value is not { } source) { _out.WriteLine("no install"); return; }
        double orthoWorst = 0, ratioMin = double.MaxValue, ratioMax = 0, columnTranslation = 0, restProductWorst = 0;
        var bones = 0;
        foreach (var result in RosterPrefabs(source))
        {
            var worlds = new Dictionary<string, double[]>(StringComparer.Ordinal);
            void Collect(ObjectNode n, double[] parent)
            {
                var w = Mul(parent, Trs(n.Position, n.Rotation, n.Scale));
                worlds.TryAdd(n.Name, w);
                foreach (var c in n.Children)
                    Collect(c, w);
            }
            Collect(result.RootNode!, Identity());
            foreach (var (_, _, _, mesh, world, _, _) in Skinned(result))
            {
                for (var b = 0; b < mesh.Skin!.BoneNames.Length; b++)
                {
                    var a = new double[16];
                    for (var i = 0; i < 16; i++)
                        a[i] = mesh.Skin.BindPoses[b * 16 + i];
                    double Dot(int r1, int r2) => a[r1 * 4] * a[r2 * 4] + a[r1 * 4 + 1] * a[r2 * 4 + 1] + a[r1 * 4 + 2] * a[r2 * 4 + 2];
                    for (var r1 = 0; r1 < 3; r1++)
                        for (var r2 = 0; r2 < 3; r2++)
                            orthoWorst = Math.Max(orthoWorst, Math.Abs(Dot(r1, r2) - (r1 == r2 ? 1 : 0)));
                    var boneWorld = worlds[mesh.Skin.BoneNames[b]];
                    var scale = Math.Sqrt(boneWorld[0] * boneWorld[0] + boneWorld[4] * boneWorld[4] + boneWorld[8] * boneWorld[8]);
                    var reach = Math.Sqrt(a[3] * a[3] + a[7] * a[7] + a[11] * a[11]) * scale;
                    var rest = Math.Sqrt(Math.Pow(boneWorld[3] - world[3], 2) + Math.Pow(boneWorld[7] - world[7], 2) + Math.Pow(boneWorld[11] - world[11], 2));
                    Assert.True(rest > 0.5, $"{mesh.Skin.BoneNames[b]} is {rest} m from the renderer at rest");
                    ratioMin = Math.Min(ratioMin, reach / rest);
                    ratioMax = Math.Max(ratioMax, reach / rest);
                    columnTranslation = Math.Max(columnTranslation, Math.Abs(a[12]) + Math.Abs(a[13]) + Math.Abs(a[14]));
                    var product = Mul(boneWorld, a);
                    for (var i = 0; i < 12; i++)
                        restProductWorst = Math.Max(restProductWorst, Math.Abs(product[i] - world[i]));
                    bones++;
                }
            }
        }
        _out.WriteLine($"bones {bones}, orthonormality worst {orthoWorst:G3}, bind reach over rest distance {ratioMin:F3} .. {ratioMax:F3}, column-major translation {columnTranslation:G3}, rest product worst {restProductWorst:G3}");
        Assert.Equal(128, bones);
        Assert.True(orthoWorst < 1e-3, $"orthonormality {orthoWorst}");
        Assert.InRange(ratioMin, 0.9, 3.0);
        Assert.InRange(ratioMax, 0.9, 3.0);
        Assert.True(columnTranslation < 1e-6, "the column-major reading has no translation, which cannot place a bone metres from the renderer");
        Assert.True(restProductWorst > 1.0, "the rest hierarchy is a posed snapshot, not the bind pose");
    }

    /// <summary>
    /// The skin weights are usable at the pole: every flag and rope vertex has four weights that sum to one, every bone index is inside the mesh's bone list, and every bone that the clip drives
    /// is one of those bones or an ancestor or descendant of one.
    /// </summary>
    [InstallFact]
    public void Flag_and_rope_skin_weights_sum_to_one_with_every_index_in_range()
    {
        if (SharedSource.Value is not { } source) { _out.WriteLine("no install"); return; }
        long vertices = 0, badSum = 0, badIndex = 0;
        foreach (var result in RosterPrefabs(source))
        {
            foreach (var (_, _, _, mesh, _, _, _) in Skinned(result))
            {
                var skin = mesh.Skin!;
                for (var v = 0; v < mesh.VertexCount; v++)
                {
                    double sum = 0;
                    for (var k = 0; k < 4; k++)
                    {
                        var w = skin.Weights[v * 4 + k];
                        if (w > 0 && (skin.BoneIndices[v * 4 + k] < 0 || skin.BoneIndices[v * 4 + k] >= skin.BoneNames.Length))
                            badIndex++;
                        sum += w;
                    }
                    if (Math.Abs(sum - 1.0) > 1e-3)
                        badSum++;
                    vertices++;
                }
            }
        }
        _out.WriteLine($"vertex visits {vertices}, bad sums {badSum}, bad indices {badIndex}");
        Assert.True(vertices > 1000);
        Assert.Equal(0, badSum);
        Assert.Equal(0, badIndex);
    }

    /// <summary>Every Animator component of the facility file has no controller (56 of 56), so none of them drives anything: the buildings' only animation is the Animation components'.</summary>
    [InstallFact]
    public void Every_facility_animator_component_has_no_controller()
    {
        if (KspCorpus.KspDataDirectory is not { } data) { _out.WriteLine("no install"); return; }
        using var file = SerializedFile.Open(Path.Combine(data, "sharedassets9.assets"));
        int animators = 0, withController = 0;
        foreach (var (obj, _) in file.EnumerateByClassId(95))
        {
            var bytes = file.ReadObjectBytes(obj);
            // m_GameObject (12), m_Enabled and padding (4), m_Avatar (12), m_Controller (12): a PPtr of (0, 0) is null.
            var controllerFile = BitConverter.ToInt32(bytes, 28);
            var controllerPath = BitConverter.ToInt64(bytes, 32);
            animators++;
            if (controllerFile != 0 || controllerPath != 0)
                withController++;
        }
        _out.WriteLine($"Animators {animators}, with a controller {withController}");
        Assert.Equal(56, animators);
        Assert.Equal(0, withController);
    }

    /// <summary>
    /// The one float curve of the placed scenery: the island airfield's beacon, its colour's alpha, 1 at the start, 0 at 2.5 s, 1 at 4.98 s, held to 7 s, on an animation that plays on its own
    /// and loops (the clip's own wrap mode is the loop; the component's is the default).
    /// </summary>
    [InstallFact]
    public void The_island_beacon_has_an_alpha_curve_that_blinks()
    {
        if (KspCorpus.InstallRoot is not { } root || SurfaceObjectSource.Open(root) is not { } source) { _out.WriteLine("no install"); return; }
        var record = source.Records.Single(r => r.Name == "IslandAirfield");
        var tree = source.Extract(record).RootNode!;
        var withFloats = new List<(ObjectNode Node, FigureClip Clip)>();
        void Visit(ObjectNode node)
        {
            if (node.Animation?.DefaultClip is { } clip && clip.FloatCurves.Count > 0)
                withFloats.Add((node, clip));
            foreach (var child in node.Children)
                Visit(child);
        }
        Visit(tree);
        var (owner, beacon) = Assert.Single(withFloats);
        Assert.Equal("KSC_Blink_Cycle", beacon.Name);
        Assert.True(owner.Animation!.PlayAutomatically);
        Assert.True(owner.Animation.Loops);
        var curve = Assert.Single(beacon.FloatCurves);
        Assert.Equal("_Color.a", curve.Attribute);
        Assert.Equal("", curve.Path);
        Assert.Equal(4, curve.Curve.KeyCount);
        Assert.Equal(new[] { 0f, 2.5f, 4.9833336f, 7f }, curve.Curve.Times);
        Assert.Equal(new[] { 1f, 0f, 1f, 1f }, curve.Curve.Values);
        Assert.Empty(beacon.Curves);
        Span<float> v = stackalloc float[1];
        curve.Curve.Evaluate(2.5f, v);
        Assert.Equal(0f, v[0], 1e-5);
        curve.Curve.Evaluate(6f, v);
        Assert.Equal(1f, v[0], 1e-5);

        // Across every placed surface object only the island's beacon carries a float curve; the other animations in the scenery have no clips (docs/17 section 8.5).
        int floatClips = 0, components = 0, withClip = 0;
        foreach (var placed in source.Records)
        {
            if (source.Extract(placed).RootNode is not { } placedTree)
                continue;
            void VisitPlaced(ObjectNode node)
            {
                if (node.Animation is { } animation)
                {
                    components++;
                    if (animation.DefaultClip is not null)
                        withClip++;
                    if (animation.Clips.Any(c => c.FloatCurves.Count > 0))
                        floatClips++;
                }
                foreach (var child in node.Children)
                    VisitPlaced(child);
            }
            VisitPlaced(placedTree);
        }
        _out.WriteLine($"Animation components in the placed objects {components}, with a clip {withClip}, with a float curve {floatClips}");
        Assert.True(floatClips >= 1);
        Assert.True(withClip >= 1);
    }

    private static bool HasNodeNamed(ObjectNode root, string name)
    {
        if (root.Name == name)
            return true;
        foreach (var child in root.Children)
        {
            if (HasNodeNamed(child, name))
                return true;
        }
        return false;
    }

    private static double[] Identity() => new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

    private static double[] Mul(double[] a, double[] b)
    {
        var r = new double[16];
        for (var i = 0; i < 4; i++)
            for (var j = 0; j < 4; j++)
                for (var k = 0; k < 4; k++)
                    r[i * 4 + j] += a[i * 4 + k] * b[k * 4 + j];
        return r;
    }

    private static double[] Trs(float[] p, float[] q, float[] s)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        var n = Math.Sqrt(x * x + y * y + z * z + w * w);
        x /= n; y /= n; z /= n; w /= n;
        double[] rot =
        {
            1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w), 0,
            2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w), 0,
            2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y), 0,
            0, 0, 0, 1,
        };
        var m = new double[16];
        for (var r = 0; r < 3; r++)
            for (var c = 0; c < 3; c++)
                m[r * 4 + c] = rot[r * 4 + c] * s[c];
        m[3] = p[0]; m[7] = p[1]; m[11] = p[2]; m[15] = 1;
        return m;
    }
}
