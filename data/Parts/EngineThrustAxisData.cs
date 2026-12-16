// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Geometry;
using Periapsis.Data.Model;

namespace Periapsis.Data.Parts;

/// <summary>
/// Plan 2373 C: the direction an engine pushes, read from its model's thrust transforms. An engine's exhaust leaves along its thrust transform's local
/// +Z, so it pushes along local -Z; the push axis of the part is the mean of those directions over every transform of the engine module's
/// <c>thrustVectorTransformName</c> (default <c>thrustTransform</c>), in the part's own model frame. Most engines push along their part +Y; a canted
/// one (a separation or spin motor) does not, and before this the sim flew every engine along its part +Y.
/// </summary>
public static class EngineThrustAxisData
{
    /// <summary>The transform name an engine module uses when it names none.</summary>
    public const string DefaultTransformName = "thrustTransform";

    /// <summary>The engine module names whose thrust transform is read (the first such module of a part counts).</summary>
    private static readonly HashSet<string> EngineModules = new(StringComparer.Ordinal)
    {
        "ModuleEngines", "ModuleEnginesFX", "ModuleEnginesRF", "ModuleEnginesAJEJet", "ModuleEnginesAJEPropeller",
    };

    /// <summary>
    /// Reads the push axis of every engine part in <paramref name="parts"/> from its model under <paramref name="installRoot"/> and gives it to the
    /// definition (<see cref="PartDefinition.SetEngineThrustAxis"/>). A part whose model or transform cannot be read keeps none (it pushes along +Y).
    /// Returns how many parts got an axis.
    /// </summary>
    public static int Resolve(IReadOnlyList<PartDefinition> parts, string installRoot)
    {
        Guard.ThrowIfNull(parts);
        Guard.ThrowIfNullOrEmpty(installRoot);
        var count = 0;
        foreach (var def in parts)
        {
            if (PushAxisOf(def, installRoot) is { } axis)
            {
                def.SetEngineThrustAxis(axis);
                count++;
            }
        }
        return count;
    }

    /// <summary>The push axis of one engine part read from its model (<see cref="PushAxisFromModel"/>) without giving it to the definition; null when not an engine, unreadable, or +Y.</summary>
    public static Vec3d? PushAxisOf(PartDefinition def, string installRoot)
    {
        if (TransformNameOf(def) is not { } name || RcsData.ModelPathOf(def) is not { Length: > 0 } modelPath)
            return null;
        var full = RcsData.FullModelFilePath(modelPath, installRoot);
        if (!File.Exists(full))
            return null;
        try
        {
            return ModelExtractCache.ExtractFile(full).RootObject is { } root ? PushAxisFromModel(root, name) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The normalised mean push direction (local -Z carried to the model root) of the transforms named <paramref name="transformName"/>; null when none is
    /// named so, when the directions cancel, or when the result is +Y to within <see cref="PlusYTolerance"/> (the usual engine: it keeps the exact +Y the sim
    /// used before, so a stock stack flies to the bit as it did).
    /// </summary>
    public static Vec3d? PushAxisFromModel(ObjectNode root, string transformName)
    {
        var axes = RcsData.ModelAxesOf(root, transformName, new Vec3d(0, 0, -1));
        if (axes is not { Count: > 0 })
            return null;
        var sum = new Vec3d(0, 0, 0);
        foreach (var a in axes)
            sum = sum + a;
        var length = System.Math.Sqrt(sum.X * sum.X + sum.Y * sum.Y + sum.Z * sum.Z);
        if (length < 1e-6)
            return null;
        var mean = sum * (1.0 / length);
        if (System.Math.Abs(mean.X) < PlusYTolerance && System.Math.Abs(mean.Z) < PlusYTolerance && mean.Y > 0)
            return null;
        // Only a modest cant is believed. Every engine pushes along its part +Y by convention (docs/18 section 10.9 item 3); a thrust transform that reads
        // far off it (down, sideways, 45 degrees) is an authoring quirk the original does not fly by, not a nozzle aimed that way. Install census
        // (EngineThrustAxisInstallTests): 3 of 57 stock engine parts are canted under this bound (radial engine 5.1, OMS 10.0, escape tower 1.8 degrees);
        // 6 more read 45 to 180 degrees off and keep +Y.
        if (mean.Y < System.Math.Cos(MaxCantDegrees * System.Math.PI / 180.0))
            return null;
        return mean;
    }

    /// <summary>How far (per component, about radians) a push axis may lie off +Y and still count as +Y: float noise of the model's stored rotations.</summary>
    public const double PlusYTolerance = 1e-3;

    /// <summary>The largest angle off +Y a thrust transform's push may lie at and be taken as an authored cant [H]: the stock cants are 10 degrees or less.</summary>
    public const double MaxCantDegrees = 30.0;

    /// <summary>The first engine module's <c>thrustVectorTransformName</c> (default <see cref="DefaultTransformName"/>), or null when the part has no engine module.</summary>
    private static string? TransformNameOf(PartDefinition def)
    {
        foreach (var node in def.SourceNode.Nodes)
        {
            if (!string.Equals(node.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = node.GetValues("name");
            if (names.Count == 0 || !EngineModules.Contains(names[0].Trim()))
                continue;
            var tv = node.GetValues("thrustVectorTransformName");
            return tv.Count > 0 && tv[0].Trim().Length > 0 ? tv[0].Trim() : DefaultTransformName;
        }
        return null;
    }
}
