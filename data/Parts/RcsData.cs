// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Geometry;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Parts;

/// <summary>
/// Parsed RCS thruster data from a part's MODULE children (plan 021d).
/// Same corpus-validated discipline as <see cref="LiftingSurfaceData"/> and
/// <see cref="ReactionWheelData"/>.
/// </summary>
/// <remarks>
/// Confirmed against the reference install:
/// <list type="bullet">
///   <item><description><b>Module node shape:</b> <c>MODULE { name = ModuleRCSFX }</c> — the node's
///   own name is the literal <c>MODULE</c>. No plain <c>ModuleRCS</c> instances found in the stock
///   corpus. See <see cref="LiftingSurfaceData"/>'s note on the reader defect this corrects.</description></item>
///   <item><description><b>Thrust key:</b> <c>thrusterPower</c> — force in <b>kN</b> (e.g.
///   <c>rcsBlockRV-105</c> declares <c>thrusterPower = 1</c>, i.e. 1 kN per nozzle).
///   <see cref="RcsEntry.ThrustNewtons"/> holds newtons.</description></item>
///   <item><description><b>Resource key:</b> <c>resourceName</c> — propellant resource name,
///   confirmed to be <c>MonoPropellant</c> on every instance.</description></item>
///   <item><description><b>Specific impulse:</b> nested <c>atmosphereCurve</c>, keyed by ambient
///   pressure in atmospheres — <c>key = 0 240</c> gives the vacuum figure. This reader takes the
///   vacuum (pressure-zero) key as a single scalar; a pressure-dependent curve is a documented
///   simplification, matching how 021d scopes RCS generally.</description></item>
/// </list>
/// </remarks>
public static class RcsData
{
    /// <summary>Module name confirmed against stock parts.</summary>
    public const string ModuleName = "ModuleRCSFX";

    /// <summary>Literal node name every part module is wrapped in.</summary>
    public const string ModuleNodeName = LiftingSurfaceData.ModuleNodeName;

    /// <summary>Config thrust values are kN; <see cref="RcsEntry.ThrustNewtons"/> is N.</summary>
    public const double KiloNewtonsToNewtons = 1000.0;

    /// <summary>Fallback vacuum Isp (s) when a module declares no <c>atmosphereCurve</c>.</summary>
    public const double DefaultVacuumIspSeconds = 240.0;

    /// <summary>
    /// Per-part RCS data, keyed by <see cref="PartDefinition.JoinKey"/> so a caller can join against the
    /// parts a specific vessel is actually built from. A part with several RCS modules is summed into
    /// one entry. Parts with no RCS module are absent from the result.
    /// </summary>
    public static IReadOnlyDictionary<string, RcsEntry> BuildByPartName(IReadOnlyList<PartDefinition> parts)
    {
        Guard.ThrowIfNull(parts);

        var byName = new Dictionary<string, RcsEntry>(StringComparer.Ordinal);

        foreach (var def in parts)
        {
            var thrust = 0.0;
            string? resource = null;
            var isp = 0.0;
            var found = false;
            string? thrusterTransformName = null;

            foreach (var node in def.SourceNode.Nodes)
            {
                if (!string.Equals(node.Name, ModuleNodeName, StringComparison.Ordinal))
                    continue;

                var names = node.GetValues("name");
                if (names.Count == 0 || !string.Equals(names[0], ModuleName, StringComparison.Ordinal))
                    continue;

                var powerVals = node.GetValues("thrusterPower");
                if (powerVals.Count == 0 || !double.TryParse(
                        powerVals[0],
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out var power))
                    continue;

                found = true;
                thrust += power * KiloNewtonsToNewtons;

                var resourceVals = node.GetValues("resourceName");
                resource ??= resourceVals.Count > 0 ? resourceVals[0] : "MonoPropellant";

                if (isp == 0)
                    isp = ReadVacuumIsp(node);

                // Block 1: parse the thruster transform name from the module node.
                thrusterTransformName ??= FirstValue(node, "thrusterTransformName");
            }

            if (found)
            {
                // Block 1: parse the model path from the PART node itself.
                // Plan 144: current stock parts name the model inside a MODEL child node
                // (`MODEL { model = Squad/Parts/... }`), not as a key on the PART node. Reading only the PART key
                // found no model for 6 of the 8 stock RCS parts, so no directions resolved and every nozzle fell back
                // to the omnidirectional pool. The three legacy parts that use `mesh = x.mu` (relative to the config
                // file's directory, which a PartDefinition does not carry) still resolve nothing.
                var modelPath = ModelPathOf(def);

                byName[def.JoinKey] = new RcsEntry(
                    def.JoinKey,
                    thrust,
                    resource ?? "MonoPropellant",
                    isp > 0 ? isp : DefaultVacuumIspSeconds,
                    ThrusterTransformName: thrusterTransformName,
                    ModelPath: modelPath,
                    ModelScale: def.ModelScale);
            }
        }

        return byName;
    }

    /// <summary>
    /// The part's first model path: the PART node's <c>model</c> key, else the first <c>MODEL</c> child's (plan 144), else the legacy <c>mesh = x.mu</c>
    /// key made absolute against the declaring config's directory (plan 148); null when none resolves.
    /// </summary>
    internal static string? ModelPathOf(PartDefinition def)
    {
        var modelPath = FirstValue(def.SourceNode, "model");
        if (string.IsNullOrEmpty(modelPath))
        {
            foreach (var child in def.SourceNode.Nodes)
            {
                if (string.Equals(child.Name, "MODEL", StringComparison.Ordinal)
                    && FirstValue(child, "model") is { Length: > 0 } inner)
                {
                    modelPath = inner;
                    break;
                }
            }
        }

        if (string.IsNullOrEmpty(modelPath)
            && FirstValue(def.SourceNode, "mesh") is { Length: > 0 } mesh
            && !string.IsNullOrEmpty(def.ConfigDirectory))
        {
            if (!mesh.EndsWith(".mu", StringComparison.OrdinalIgnoreCase))
                mesh += ".mu";
            modelPath = Path.Combine(def.ConfigDirectory, mesh.Trim());
        }
        return modelPath;
    }

    /// <summary>The full path of a model key: rooted as is, else under <c>GameData</c>, with <c>.mu</c> added when missing.</summary>
    internal static string FullModelFilePath(string modelPath, string installRoot)
    {
        if (!modelPath.EndsWith(".mu", StringComparison.OrdinalIgnoreCase))
            modelPath += ".mu";
        return FullModelPath(modelPath, installRoot);
    }

    /// <summary>
    /// Plan 2373: the model-frame direction of <paramref name="localAxis"/> of every leaf under the transforms named <paramref name="name"/> (hierarchy order),
    /// carried up the chain with each link's scale and rotation (<see cref="CarryDirection"/>), normalised, NOT converted to the body frame; null when none is named so.
    /// The model root's own rotation is not applied (a part loader does not apply it, docs/18 section 10.8 as corrected by plan 1588); its scale is.
    /// </summary>
    internal static List<Vec3d>? ModelAxesOf(ObjectNode root, string name, Vec3d localAxis)
    {
        var result = new List<Vec3d>();
        var matched = false;
        void Walk(ObjectNode node, List<ChainLink> chain, bool inside)
        {
            chain.Add(ReferenceEquals(node, root) ? LinkOf(node) with { Rotation = (0, 0, 0, 1) } : LinkOf(node));
            var here = inside || string.Equals(node.Name, name, StringComparison.Ordinal);
            if (here && !inside)
                matched = true;
            if (here && node.Children.Count == 0)
            {
                var d = CarryDirection(chain, localAxis);
                var length = System.Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
                if (length > 1e-12)
                    result.Add(new Vec3d(d.X / length, d.Y / length, d.Z / length));
            }
            else
            {
                foreach (var child in node.Children)
                    Walk(child, chain, here);
            }
            chain.RemoveAt(chain.Count - 1);
        }
        Walk(root, new List<ChainLink>(), false);
        return matched ? result : null;
    }

    /// <summary>First value for a key from a config node, or null when absent.</summary>
    private static string? FirstValue(ConfigNode node, string key)
    {
        var vals = node.GetValues(key);
        return vals.Count > 0 ? vals[0] : null;
    }

    /// <summary>
    /// Vacuum Isp from a module's <c>atmosphereCurve</c>: the value of the key at pressure 0.
    /// Returns 0 when the curve is absent or unparseable, letting the caller apply its own default.
    /// </summary>
    private static double ReadVacuumIsp(ConfigNode module)
    {
        foreach (var child in module.Nodes)
        {
            if (!string.Equals(child.Name, "atmosphereCurve", StringComparison.Ordinal))
                continue;

            foreach (var key in child.GetValues("key"))
            {
                var parts = key.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                    continue;
                if (!double.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var pressure)
                    || pressure != 0)
                    continue;
                if (double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var isp))
                    return isp;
            }
        }

        return 0;
    }

    /// <summary>
    /// Resolve per-nozzle push directions from .mu models (plan 029, Block 2).
    /// Returns a new dictionary with the same keys but with <see cref="RcsEntry.Directions"/>
    /// populated for entries whose models could be loaded and whose transforms were found.
    /// Entries without both <see cref="RcsEntry.ModelPath"/> and
    /// <see cref="RcsEntry.ThrusterTransformName"/> are returned unchanged (empty directions).
    /// Missing model files or missing transforms are handled gracefully — the entry's directions
    /// remain empty, and the caller falls back to omnidirectional behaviour.
    /// </summary>
    /// <param name="entries">The dictionary from <see cref="BuildByPartName"/>.</param>
    /// <param name="installRoot">
    /// Root of the game install (e.g. from PERIAPSIS_KSP_INSTALL env var).
    /// The .mu file path is <c>Path.Combine(installRoot, "GameData", modelPath)</c>.
    /// </param>
    public static IReadOnlyDictionary<string, RcsEntry> ResolveDirections(
        IReadOnlyDictionary<string, RcsEntry> entries,
        string installRoot)
    {
        Guard.ThrowIfNull(entries);
        Guard.ThrowIfNullOrEmpty(installRoot);

        var result = new Dictionary<string, RcsEntry>(entries.Count, StringComparer.Ordinal);

        foreach (var kvp in entries)
        {
            var entry = kvp.Value;
            var directions = TryResolveDirections(entry, installRoot);
            if (directions is { Count: > 0 })
            {
                result[kvp.Key] = entry with { Directions = directions, Positions = TryResolvePositions(entry, installRoot, directions.Count), NozzlePaths = TryResolvePaths(entry, installRoot, directions.Count) };
            }
            else
            {
                result[kvp.Key] = entry;
            }
        }

        return result;
    }

    /// <summary>
    /// Try to resolve directions for a single entry. Returns null when the model cannot be loaded
    /// or the transform is not found.
    /// </summary>
    private static IReadOnlyList<Vec3d>? TryResolveDirections(RcsEntry entry, string installRoot)
    {
        if (string.IsNullOrEmpty(entry.ModelPath) || string.IsNullOrEmpty(entry.ThrusterTransformName))
            return null;

        // Build the full .mu file path. The model key may or may not include the .mu extension.
        var modelPath = entry.ModelPath!;
        if (!modelPath.EndsWith(".mu", StringComparison.OrdinalIgnoreCase))
            modelPath += ".mu";
        var fullPath = FullModelPath(modelPath, installRoot);

        if (!File.Exists(fullPath))
            return null;

        ModelExtract extract;
        try
        {
            extract = ModelExtractCache.ExtractFile(fullPath);
        }
        catch
        {
            return null;
        }

        if (extract.RootObject is null)
            return null;

        // Plan 148: visit every transform carrying the thruster name (depth-first, hierarchy order, not searching inside
        // a match), each with its own accumulated rotation. Stopping at the first one gave a multi-nozzle block a
        // single direction.
        return DirectionsFromModel(extract.RootObject, entry.ThrusterTransformName!);
    }

    /// <summary>The body-frame push direction of every nozzle under the transforms named <paramref name="thrusterName"/> in a model (hierarchy order); null when none is named so. Public so a test can build a model tree (plan 1480).</summary>
    public static IReadOnlyList<Vec3d>? DirectionsFromModel(ObjectNode root, string thrusterName)
    {
        var directions = new List<Vec3d>();
        var matched = false;
        CollectMatchedDirections(root, thrusterName, new List<ChainLink>(), directions, ref matched);
        return matched ? directions : null;
    }

    /// <summary>Plan 148: a rooted model path (from a legacy <c>mesh</c> key) is used as-is; otherwise it is under GameData.</summary>
    private static string FullModelPath(string modelPath, string installRoot) =>
        Path.IsPathRooted(modelPath) ? modelPath : Path.Combine(installRoot, "GameData", modelPath);

    /// <summary>Nozzle positions parallel to the directions, or null when the count does not line up.</summary>
    private static IReadOnlyList<Vec3d>? TryResolvePositions(RcsEntry entry, string installRoot, int expectedCount)
    {
        var modelPath = entry.ModelPath!;
        if (!modelPath.EndsWith(".mu", StringComparison.OrdinalIgnoreCase))
            modelPath += ".mu";
        try
        {
            var extract = ModelExtractCache.ExtractFile(FullModelPath(modelPath, installRoot));
            if (extract.RootObject is null)
                return null;
            var list = CollectPositions(extract.RootObject, entry.ThrusterTransformName!, entry.ModelScale);
            return list is { Count: > 0 } && list.Count == expectedCount ? list : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Plan 380: the object names from the root to each nozzle, in the order <see cref="CollectDirections"/> yields; null when the count does not line up.</summary>
    private static IReadOnlyList<IReadOnlyList<string>>? TryResolvePaths(RcsEntry entry, string installRoot, int expectedCount)
    {
        var modelPath = entry.ModelPath!;
        if (!modelPath.EndsWith(".mu", StringComparison.OrdinalIgnoreCase))
            modelPath += ".mu";
        try
        {
            var extract = ModelExtractCache.ExtractFile(FullModelPath(modelPath, installRoot));
            if (extract.RootObject is null)
                return null;
            var paths = new List<IReadOnlyList<string>>();
            CollectPaths(extract.RootObject, entry.ThrusterTransformName!, new List<string>(), paths);
            return paths.Count == expectedCount ? paths : null;
        }
        catch
        {
            return null;
        }
    }

    private static void CollectPaths(ObjectNode node, string name, List<string> trail, List<IReadOnlyList<string>> paths)
    {
        trail.Add(node.Name ?? string.Empty);
        if (string.Equals(node.Name, name, StringComparison.Ordinal))
            CollectLeafPaths(node, trail, paths);
        else
            foreach (var child in node.Children)
                CollectPaths(child, name, trail, paths);
        trail.RemoveAt(trail.Count - 1);
    }

    private static void CollectLeafPaths(ObjectNode node, List<string> trail, List<IReadOnlyList<string>> paths)
    {
        if (node.Children.Count == 0)
        {
            paths.Add(trail.ToArray());
            return;
        }
        foreach (var child in node.Children)
        {
            trail.Add(child.Name ?? string.Empty);
            CollectLeafPaths(child, trail, paths);
            trail.RemoveAt(trail.Count - 1);
        }
    }

    /// <summary>Plan 148: directions for every transform named <paramref name="name"/>; per match, the leaf/children rule applies.</summary>
    private static void CollectMatchedDirections(
        ObjectNode node, string name, List<ChainLink> chain, List<Vec3d> directions, ref bool matched)
    {
        chain.Add(LinkOf(node));
        if (string.Equals(node.Name, name, StringComparison.Ordinal))
        {
            matched = true;
            CollectDirections(node, chain, directions);
            chain.RemoveAt(chain.Count - 1);
            return;
        }
        foreach (var child in node.Children)
            CollectMatchedDirections(child, name, chain, directions, ref matched);
        chain.RemoveAt(chain.Count - 1);
    }

    /// <summary>One transform of the chain from the model root: its local rotation and its local scale.</summary>
    private readonly record struct ChainLink((double x, double y, double z, double w) Rotation, Vec3d Scale);

    private static ChainLink LinkOf(ObjectNode node) =>
        new(NodeToQuaternion(node), new Vec3d(Component(node.Scale, 0, 1), Component(node.Scale, 1, 1), Component(node.Scale, 2, 1)));

    /// <summary>
    /// Plan 1480: a direction carried up the whole chain, each link scaling then rotating it (the transform's own scale applies in its own axes). Rotations
    /// alone lost a mirror: a model that repeats a nozzle block under parents scaled by -1 (Near Future's pods: 8 clusters of 3 nozzles, the clusters
    /// mirrored by a negative scale on one axis) gave every copy of a nozzle the direction of the unmirrored one, so a pod's thrusters all pushed one way
    /// and a translation fired a diagonal set.
    /// </summary>
    private static Vec3d CarryDirection(IReadOnlyList<ChainLink> chain, Vec3d local)
    {
        var v = local;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var link = chain[i];
            v = RotateByQuaternion(link.Rotation, new Vec3d(v.X * link.Scale.X, v.Y * link.Scale.Y, v.Z * link.Scale.Z));
        }
        return v;
    }

    /// <summary>
    /// Collect push directions from a transform and its children recursively. <paramref name="rotation"/> is the
    /// accumulated rotation from the model root <b>including</b> <paramref name="node"/>'s own, the same chain
    /// <see cref="WalkToTarget"/> uses for positions. A node with children defers to them; a leaf yields its push axis.
    /// Plan 148: the push axis is the transform's local <b>-Y</b>, not +Z. Corpus probe over the nozzles of the multi-nozzle
    /// RCS parts, offset from the nozzle centroid: local -Y is anti-parallel (cos &lt; -0.7) for 9 of 9 nozzles on
    /// RCSBlock_v2 and RCSblock_01_small and 4 of 4 on RCSBlock; no other of the six axes exceeds 0 of those. The earlier
    /// code also composed the matched node's rotation twice (once into the parent rotation passed in, once again here).
    /// </summary>
    private static void CollectDirections(ObjectNode node, List<ChainLink> chain, List<Vec3d> directions)
    {
        if (node.Children.Count > 0)
        {
            foreach (var child in node.Children)
            {
                chain.Add(LinkOf(child));
                CollectDirections(child, chain, directions);
                chain.RemoveAt(chain.Count - 1);
            }
        }
        else
        {
            var worldDir = CarryDirection(chain, new Vec3d(0, -1, 0));
            var length = System.Math.Sqrt(worldDir.X * worldDir.X + worldDir.Y * worldDir.Y + worldDir.Z * worldDir.Z);
            if (length > 1e-12)
                worldDir = new Vec3d(worldDir.X / length, worldDir.Y / length, worldDir.Z / length);
            directions.Add(ConvertAssemblyToBodyFrame(worldDir));
        }
    }

    /// <summary>
    /// Plan 145: model-frame positions of the nozzle transforms, in the same order as the directions
    /// <see cref="CollectDirections"/> yields. Each is the chain of local transforms from the model root (the root's own
    /// scale and rotation included and its own position dropped, as the loader does) times <paramref name="modelScale"/> (the part's rescaleFactor, the same
    /// factor <see cref="PartDefinition.ModelScale"/> gives the drawn model). Assembly frame converted to body frame.
    /// </summary>
    private static List<Vec3d>? CollectPositions(ObjectNode root, string targetName, double modelScale)
    {
        var result = new List<Vec3d>();
        var found = WalkToTarget(root, targetName, (0, 0, 0, 1), new Vec3d(0, 0, 0), new Vec3d(1, 1, 1), modelScale, result,
            isRoot: true);
        return found ? result : null;
    }

    private static bool WalkToTarget(
        ObjectNode node, string targetName,
        (double x, double y, double z, double w) parentRot, Vec3d parentPos, Vec3d parentScale,
        double modelScale, List<Vec3d> output, bool isRoot = false)
    {
        var rot = MultiplyQuaternions(parentRot, NodeToQuaternion(node));
        // Plan 151: the model root's own position is scene junk and the loader zeroes it (PartLoader, docs/18 §10.9);
        // its rotation and scale are kept. Including it put the vernier's nozzle 2.5 m from where it is drawn.
        var pos = isRoot ? parentPos : ChildOrigin(node, parentRot, parentPos, parentScale);
        var scale = new Vec3d(parentScale.X * Component(node.Scale, 0, 1), parentScale.Y * Component(node.Scale, 1, 1),
            parentScale.Z * Component(node.Scale, 2, 1));

        if (string.Equals(node.Name, targetName, StringComparison.Ordinal))
        {
            CollectLeafPositions(node, rot, pos, scale, modelScale, output);
            return true;
        }

        // Plan 148: keep walking after a match so every same-named transform contributes, in hierarchy order.
        var any = false;
        foreach (var child in node.Children)
            if (WalkToTarget(child, targetName, rot, pos, scale, modelScale, output))
                any = true;
        return any;
    }

    private static void CollectLeafPositions(
        ObjectNode node, (double x, double y, double z, double w) rot, Vec3d pos, Vec3d scale,
        double modelScale, List<Vec3d> output)
    {
        if (node.Children.Count == 0)
        {
            output.Add(ConvertAssemblyToBodyFrame(pos * modelScale));
            return;
        }
        foreach (var child in node.Children)
        {
            var childPos = ChildOrigin(child, rot, pos, scale);
            var childRot = MultiplyQuaternions(rot, NodeToQuaternion(child));
            var childScale = new Vec3d(scale.X * Component(child.Scale, 0, 1), scale.Y * Component(child.Scale, 1, 1),
                scale.Z * Component(child.Scale, 2, 1));
            CollectLeafPositions(child, childRot, childPos, childScale, modelScale, output);
        }
    }

    /// <summary>Origin of <paramref name="node"/> in the model root's space, given its parent's accumulated transform.</summary>
    private static Vec3d ChildOrigin(ObjectNode node, (double x, double y, double z, double w) parentRot, Vec3d parentPos, Vec3d parentScale)
    {
        var local = new Vec3d(Component(node.Position, 0) * parentScale.X, Component(node.Position, 1) * parentScale.Y,
            Component(node.Position, 2) * parentScale.Z);
        return parentPos + RotateByQuaternion(parentRot, local);
    }

    private static double Component(float[] v, int i, double fallback = 0) => v.Length > i ? v[i] : fallback;

    /// <summary>Convert an ObjectNode's float rotation (xyzw) to a double quaternion tuple.</summary>
    private static (double x, double y, double z, double w) NodeToQuaternion(ObjectNode node)
    {
        var r = node.Rotation;
        if (r.Length >= 4)
            return (r[0], r[1], r[2], r[3]);
        return (0, 0, 0, 1); // identity
    }

    /// <summary>Hamilton product of two quaternions (a * b): apply b first, then a.</summary>
    private static (double x, double y, double z, double w) MultiplyQuaternions(
        (double x, double y, double z, double w) a,
        (double x, double y, double z, double w) b)
    {
        return (
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
            a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
    }

    /// <summary>Rotate a vector by a quaternion (xyzw tuple).</summary>
    private static Vec3d RotateByQuaternion((double x, double y, double z, double w) q, Vec3d v)
    {
        // t = 2 * cross(q.xyz, v); v' = v + q.w * t + cross(q.xyz, t)
        var qv = new Vec3d(q.x, q.y, q.z);
        var t = qv.Cross(v) * 2.0;
        return v + t * q.w + qv.Cross(t);
    }

    /// <summary>
    /// Convert a direction or position from the model/assembly frame (.mu root space, left-handed) to the vessel body frame: the same map as
    /// <c>CraftAssembly.AssemblyToBodyPosition</c> (plan 281), X negated then 90 degrees about +X. Assembly +Y becomes body +Z, +Z becomes -Y, +X becomes -X
    /// (the craft's right, as built, is the body's -X).
    /// </summary>
    private static Vec3d ConvertAssemblyToBodyFrame(Vec3d assemblyDir)
    {
        // Negate X, then 90 degrees about +X: (x, y, z) -> (-x, y, z) -> (-x, -z, y)
        return new Vec3d(-assemblyDir.X, -assemblyDir.Z, assemblyDir.Y);
    }

    /// <summary>RCS thruster data for a single part.</summary>
    public readonly record struct RcsEntry(
        /// <summary>Part name — used to join with CraftAssemblyPart.PartName at runtime.</summary>
        string PartName,
        /// <summary>Total thrust in newtons from this part's RCS module(s).</summary>
        double ThrustNewtons,
        /// <summary>Propellant resource name, e.g. <c>MonoPropellant</c>.</summary>
        string ResourceName,
        /// <summary>Vacuum specific impulse in seconds, for the propellant-drain mass flow.</summary>
        double VacuumIspSeconds,
        /// <summary>
        /// Name of the transform in the .mu model that holds the nozzle direction(s)
        /// (from <c>thrusterTransformName</c> in the ModuleRCSFX node). Null when not parsed.
        /// </summary>
        string? ThrusterTransformName = null,
        /// <summary>
        /// Path to the .mu model file (from the <c>model</c> key on the PART node).
        /// Null when not parsed.
        /// </summary>
        string? ModelPath = null,
        /// <summary>
        /// Per-nozzle push directions resolved from the .mu model (plan 029).
        /// Empty when the model could not be loaded or the transform was not found;
        /// the caller falls back to omnidirectional behaviour in that case.
        /// Directions are in the BODY frame (same as ComRelativePosition), after
        /// handedness conversion from the .mu (Unity left-handed) model.
        /// </summary>
        IReadOnlyList<Vec3d>? Directions = null,
        /// <summary>
        /// Plan 145: the rescaleFactor-scaled factor from model units to metres (<see cref="PartDefinition.ModelScale"/>).
        /// </summary>
        double ModelScale = 1.0,
        /// <summary>
        /// Plan 145: per-nozzle positions (metres, part's body frame, relative to the part origin), parallel to
        /// <see cref="Directions"/>. Null when not resolved; the caller then uses the part origin.
        /// </summary>
        IReadOnlyList<Vec3d>? Positions = null,
        /// <summary>
        /// Plan 380: per nozzle, the names of the model objects from the root down to the nozzle, parallel to <see cref="Directions"/>. A variant that hides one of them
        /// hides the nozzle (<see cref="ActiveNozzles"/>). Null when not resolved.
        /// </summary>
        IReadOnlyList<IReadOnlyList<string>>? NozzlePaths = null)
    {
        /// <summary>
        /// Plan 380: the indexes of the nozzles the placed part really has: those no object of the active variant (<paramref name="variantName"/>, null for the default)
        /// hides, and of nozzles at one position pointing one way (a duplicate transform) only the first. Every nozzle when the part has no variants or no paths.
        /// </summary>
        private static bool Near(Vec3d a, Vec3d b) => Math.Abs(a.X - b.X) < 1e-4 && Math.Abs(a.Y - b.Y) < 1e-4 && Math.Abs(a.Z - b.Z) < 1e-4;

        public IReadOnlyList<int> ActiveNozzles(PartDefinition? definition, string? variantName)
        {
            var directions = ResolvedDirections;
            var result = new List<int>(directions.Count);
            var variants = definition?.Variants;
            for (var i = 0; i < directions.Count; i++)
            {
                if (variants is not null && NozzlePaths is { } paths && i < paths.Count)
                {
                    var hidden = false;
                    foreach (var pair in variants.Active(variantName).GameObjects)
                    {
                        if (!pair.Value && paths[i].Contains(pair.Key))
                        {
                            hidden = true;
                            break;
                        }
                    }
                    if (hidden)
                        continue;
                }
                var duplicate = false;
                foreach (var kept in result)
                {
                    var samePlace = Positions is not { } ps || ps.Count != directions.Count || Near(ps[i], ps[kept]);
                    if (samePlace && Near(directions[i], directions[kept]))
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (!duplicate)
                    result.Add(i);
            }
            return result;
        }

        /// <summary>Directions, never null — empty list when unresolved.</summary>
        public IReadOnlyList<Vec3d> ResolvedDirections => Directions ?? EmptyDirections;
    }

    /// <summary>Shared empty list for entries with no resolved directions.</summary>
    private static readonly IReadOnlyList<Vec3d> EmptyDirections = Array.Empty<Vec3d>();
}
