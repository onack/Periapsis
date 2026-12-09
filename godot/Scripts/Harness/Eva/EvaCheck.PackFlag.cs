// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Periapsis.GodotHead;

/// <summary>
/// The flag patch on the person's pack (plan 2166): every harness frame the patch's position is read in the space of the pack's base mesh (a rigid mesh on the pack's bone); while
/// a clip moves the pack that offset must not change. It is recorded per clip, and <see cref="PackFlagReport"/> turns the spread into the step <c>packFlagFollows</c>.
/// <c>PERIAPSIS_CREW_PACK_FLAG=rest</c> draws the patch the way it was drawn before the fix, for the before numbers.
/// </summary>
public sealed partial class EvaCheck
{
    /// <summary>The offset of the patch from the pack's base mesh may vary by at most this over a clip, m. The patch is a rigid piece: the spread is float rounding.</summary>
    private const double PackFlagSpreadLimitMetres = 0.002;

    /// <summary>The pack must have moved at least this much (in the figure's frame) over the run, or the check measured a figure that did not move, m.
    /// Plan 2206: 20 mm sat on the jetpack-suspended clip's own range (measured 19.8 to 20.6 mm across runs; the pack's bone moves by about that much in that clip),
    /// so a run that sampled slightly less of the cycle failed a figure that moved as the clip does. A still figure measures 0 mm (the offset's float noise is far below this), so 10 mm keeps the proof.</summary>
    private const double PackTravelMinimumMetres = 0.01;

    private sealed class PackSamples
    {
        public Vector3 Min = new(float.MaxValue, float.MaxValue, float.MaxValue);
        public Vector3 Max = new(float.MinValue, float.MinValue, float.MinValue);
        public Vector3 TravelMin = new(float.MaxValue, float.MaxValue, float.MaxValue);
        public Vector3 TravelMax = new(float.MinValue, float.MinValue, float.MinValue);
        public Vector3 First;
        public int Count;
        public double Spread => Count == 0 ? 0.0 : (Max - Min).Length();
        public double Travel => Count == 0 ? 0.0 : (TravelMax - TravelMin).Length();
    }

    private readonly Dictionary<string, PackSamples> _packSamples = new(StringComparer.Ordinal);

    /// <summary>Called once per harness frame (from <c>ProbeFrame</c>): one sample of the patch against the pack, under the clip playing now.</summary>
    private void PackFlagSample()
    {
        if (Figure() is not { PackFlagDecal: { } decal, PackBase: { } packBase } figure
            || !GodotObject.IsInstanceValid(decal) || !GodotObject.IsInstanceValid(packBase) || !decal.IsInsideTree() || !packBase.IsInsideTree())
            return;
        var key = figure.CurrentClip ?? "(none)";
        if (!_packSamples.TryGetValue(key, out var s))
            _packSamples[key] = s = new PackSamples();
        var offset = packBase.GlobalTransform.AffineInverse() * decal.GlobalPosition;
        var travel = figure.ToLocal(packBase.GlobalPosition);
        s.Min = new Vector3(Math.Min(s.Min.X, offset.X), Math.Min(s.Min.Y, offset.Y), Math.Min(s.Min.Z, offset.Z));
        s.Max = new Vector3(Math.Max(s.Max.X, offset.X), Math.Max(s.Max.Y, offset.Y), Math.Max(s.Max.Z, offset.Z));
        s.TravelMin = new Vector3(Math.Min(s.TravelMin.X, travel.X), Math.Min(s.TravelMin.Y, travel.Y), Math.Min(s.TravelMin.Z, travel.Z));
        s.TravelMax = new Vector3(Math.Max(s.TravelMax.X, travel.X), Math.Max(s.TravelMax.Y, travel.Y), Math.Max(s.TravelMax.Z, travel.Z));
        if (s.Count == 0)
            s.First = offset;
        if (_packFirst is null)
            _packFirst = offset;
        s.Count++;
    }

    private Vector3? _packFirst;

    /// <summary>Adds the step <c>packFlagFollows</c> (called when the scenario's report is made): the patch's offset spread per clip, and how far the pack travelled in each.</summary>
    private void PackFlagReport()
    {
        PackFlagTextureStep();
        if (_packSamples.Count == 0)
            return;
        var perClip = _packSamples.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}:n={kv.Value.Count},offsetSpread={kv.Value.Spread * 1000.0:0.00}mm,packTravel={kv.Value.Travel * 1000.0:0.0}mm");
        var worst = _packSamples.Values.Max(v => v.Spread);
        var travel = _packSamples.Values.Max(v => v.Travel);
        Step("packFlagFollows", new Dictionary<string, object?>
        {
            ["worstOffsetSpreadMm"] = Math.Round(worst * 1000.0, 2),
            ["limitMm"] = PackFlagSpreadLimitMetres * 1000.0,
            ["mostPackTravelMm"] = Math.Round(travel * 1000.0, 1),
            ["firstOffsetInBaseMesh"] = _packFirst is { } f ? $"({f.X:0.000}, {f.Y:0.000}, {f.Z:0.000})" : null,
            ["perClip"] = string.Join(" | ", perClip),
        }, worst <= PackFlagSpreadLimitMetres && travel >= PackTravelMinimumMetres);
    }
}
