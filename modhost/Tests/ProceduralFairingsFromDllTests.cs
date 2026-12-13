// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Sim.Presentation;
using Periapsis.Testing;
using UnityEngine;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Procedural Fairings (fairing bases, and fairing sides the mod shapes around the payload) run from its own DLL through the native layer: the load, the
/// members it binds to, the sides' shape in the editor's ship, and the sides and the base's decoupler in flight.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ProceduralFairingsFromDllTests
{
    private readonly ITestOutputHelper _out;

    public ProceduralFairingsFromDllTests(ITestOutputHelper output) => _out = output;

    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ProceduralFairings", "ProceduralFairings-ForEverything", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll" };

    /// <summary>The Procedural Fairings copy the tests read: the first present mod set holding <see cref="Needs"/> (plan 2335).</summary>
    internal static string ModRoot() => ModTier.RootRequired(Needs);

    /// <summary>The folders whose DLLs load: the mod, its library (ROUtils, which needs the community fixes) and the patcher.</summary>
    internal static readonly string[] Folders = Needs;

    /// <summary>The part module classes the mod's part configs name; each must register from the DLL.</summary>
    internal static readonly string[] PartModules =
        { "ProceduralFairingBase", "ProceduralFairingSide", "ProceduralFairingDecoupler", "KzNodeNumberTweaker", "KzFairingBaseShielding" };

    [ModFact("ProceduralFairings", "ProceduralFairings-ForEverything", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_fairings_dll_loads_and_registers_every_part_module_class()
    {
        var loader = NativeModLoader.Load(Path.Combine(ModRoot()!, "GameData"), Folders);
        _out.WriteLine($"ProceduralFairings: {loader.Assemblies.Count} assemblies, {loader.Modules.Count} part module classes, {loader.Failures.Count} types failed to load");
        foreach (var f in loader.Failures.Take(40))
            _out.WriteLine($"  failure {f.Assembly} {f.Type}: {f.Reason}");
        foreach (var name in PartModules)
            Assert.True(loader.Modules.ContainsKey(name), "not registered from the DLL: " + name);
    }

    /// <summary>
    /// Every method of the mod's DLL binds to the stand-ins (the census's per-method gaps: 22 methods were blocked before, by 30 missing members), and so does
    /// the drag cube tool of the library it calls.
    /// </summary>
    [ModFact("ProceduralFairings", "ProceduralFairings-ForEverything", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_fairings_dll_has_no_stand_in_gaps()
    {
        var dll = Path.Combine(ModRoot()!, "GameData", "ProceduralFairings", "Plugins", "ProceduralFairings.dll");
        var gaps = NativeLoadCensus.MethodGaps(dll, out var methods);
        var lib = Directory.GetFiles(Path.Combine(ModRoot()!, "GameData", "ROUtils"), "ROUtils.dll", SearchOption.AllDirectories).Single();
        var libGaps = NativeLoadCensus.MethodGaps(lib, out _).Where(g => g.Method.Contains("DragCubeTool", StringComparison.Ordinal)).ToList();
        foreach (var g in gaps.Concat(libGaps))
            _out.WriteLine($"BLOCKED\t{g.Method}\t{string.Join(" | ", g.Missing.Select(r => r.Key))}");
        _out.WriteLine($"methods {methods}, blocked {gaps.Count}, drag cube tool blocked {libGaps.Count}");
        Assert.True(methods > 0);
        Assert.Empty(gaps);
        Assert.Empty(libGaps);
    }

    /// <summary>
    /// A craft of a fairing base, a tank on its top node and two fairing sides on its connect nodes: the text of a craft file (the base is the root; the
    /// sides and the tank are its children). The tank's top is 2.375 m above the base, 2.275 m above the sides' nodes.
    /// </summary>
    internal const string FairingCraft = "ship = Fairing Test\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = KzResizableFairingBase_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tlink = KzProcFairingSide1_300\n\tlink = KzProcFairingSide1_400\n"
        + "\tattN = top,fuelTank_200_0|0.5|0\n\tattN = connect01,KzProcFairingSide1_300_0.5|0.1|0\n\tattN = connect02,KzProcFairingSide1_400_-0.5|0.1|0\n}\n\n"
        + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,1.4375,0\n\trot = 0,0,0,1\n\tattN = bottom,KzResizableFairingBase_100_0|-0.9375|0\n}\n\n"
        + "PART\n{\n\tpart = KzProcFairingSide1_300\n\tpos = 0.5,0.1,0\n\trot = 0,0,0,1\n\tsym = KzProcFairingSide1_400\n\tattN = connect,KzResizableFairingBase_100_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KzProcFairingSide1_400\n\tpos = -0.5,0.1,0\n\trot = 0,1,0,0\n\tsym = KzProcFairingSide1_300\n\tattN = connect,KzResizableFairingBase_100_0|0|0\n}\n\n";

    private const float TankTopAboveSideNode = 2.275f;

    /// <summary>
    /// In the editor's ship the sides build their mesh around the tank: each side's mesh reaches over the tank's top, the provider reports it as the side's
    /// rebuilt mesh for the head, and nothing throws. Negative control: the same craft with every part at the origin (the editor ship before its parts were
    /// posed) gives a side that does not clear the tank.
    /// </summary>
    [ModFact("ProceduralFairings", "ProceduralFairings-ForEverything", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Fairing_sides_in_the_editor_ship_build_their_mesh_around_the_payload()
    {
        var posed = SideShapes(withPoses: true);
        var unposed = SideShapes(withPoses: false);
        foreach (var (id, top, reported) in posed.Sides)
            _out.WriteLine($"posed side {id}: mesh top {top:F3} m above its node, reported to the head: {reported} vertices");
        foreach (var (id, top, _) in unposed.Sides)
            _out.WriteLine($"unposed side {id}: mesh top {top:F3} m above its node");
        Assert.Equal(2, posed.Sides.Count);
        Assert.All(posed.Sides, s => Assert.True(s.Top > TankTopAboveSideNode, $"the side's mesh reaches {s.Top} m, not over the tank's top ({TankTopAboveSideNode} m)"));
        Assert.All(posed.Sides, s => Assert.True(s.Reported > 88, $"the head is given the rebuilt side ({s.Reported} vertices; the model file's has 88)"));
        Assert.Empty(posed.Exceptions);
        Assert.All(unposed.Sides, s => Assert.True(s.Top < TankTopAboveSideNode, $"negative control: an unposed ship's side reaches {s.Top} m"));
    }

    private (List<(string Id, float Top, int Reported)> Sides, List<string> Exceptions) SideShapes(bool withPoses)
    {
        var root = ModRoot()!;
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(root, CorpusCopy.Folders(Folders, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not "Exception")
                    return;
                exceptions.Add(t);
                _out.WriteLine("  [exception] " + string.Join(" < ", t.Split('\n').Take(3).Select(l => l.Trim())));
            },
        };
        ExternalModules.Provider = provider;
        try
        {
            provider.EnterScene(ExternalScene.Editor);
            var catalogue = InstallDataCache.For(root).Parts.Value!;
            var draft = Assert.IsType<Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.LoadResult.Success>(
                Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(FairingCraft), catalogue)).Draft;
            var craft = ExternalEditorCraft.FromDraft(draft, n => catalogue.TryGet(n, out var d) ? d : null, "Fairing Test");
            if (!withPoses)
                craft = craft with { Parts = craft.Parts.Select(p => p with { AssemblyPose = null }).ToList() };
            provider.SupplyEditorCraft(craft);
            for (var i = 0; i < 10; i++)
                provider.SceneStep(0.02);
            var sides = new List<(string, float, int)>();
            foreach (var p in craft.Parts.Where(p => p.Definition.Name == "KzProcFairingSide1"))
            {
                var part = provider.EditorShipParts[craft.Parts.ToList().IndexOf(p)].Part; // every part of this craft has a stand-in, in the craft's order
                var top = float.MinValue;
                foreach (var f in part.gameObject.GetComponentsInChildren<MeshFilter>(true))
                    if (f.sharedMesh is { vertexCount: > 0 } m)
                        foreach (var v in m.vertices)
                            top = Math.Max(top, part.transform.InverseTransformPoint(f.transform.TransformPoint(v)).y);
                var reported = provider.EditorGeneratedMeshes(p.PartId)?.Sum(g => g.Positions.Length / 3) ?? 0;
                sides.Add((p.PartId, top, reported));
            }
            return (sides, exceptions);
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>The fairing craft with a probe core on the tank (a craft a launch accepts), the sides in stage 1 and the base in stage 0.</summary>
    internal static string FlightCraft() => FairingCraft
        .Replace("\tlink = fuelTank_200\n", "\tlink = fuelTank_200\n\tistg = 0\n", StringComparison.Ordinal)
        .Replace("\tpart = fuelTank_200\n\tpos = 0,1.4375,0\n\trot = 0,0,0,1\n", "\tpart = fuelTank_200\n\tpos = 0,1.4375,0\n\trot = 0,0,0,1\n\tlink = probeCoreOcto.v2_500\n\tattN = top,probeCoreOcto.v2_500_0|0.9375|0\n", StringComparison.Ordinal)
        .Replace("\tsym = KzProcFairingSide1_400\n", "\tsym = KzProcFairingSide1_400\n\tistg = 1\n", StringComparison.Ordinal)
        .Replace("\tsym = KzProcFairingSide1_300\n", "\tsym = KzProcFairingSide1_300\n\tistg = 1\n", StringComparison.Ordinal)
        + "PART\n{\n\tpart = probeCoreOcto.v2_500\n\tpos = 0,2.5620818,0\n\trot = 0,0,0,1\n\tattN = bottom,fuelTank_200_0|-0.1870818|0\n}\n\n";


    /// <summary>
    /// The flight craft as the editor writes it: the parts are posed in the editor's ship, the sides shape themselves around the payload there, and with
    /// <paramref name="keepStates"/> the sides' module state goes into the craft file (<see cref="ExternalModules.KeepReshapedModuleStates"/>); without it
    /// (the negative control) the file carries the bare craft.
    /// </summary>
    private string FlightCraftFromEditor(NativeModuleProvider provider, string root, bool keepStates)
    {
        provider.EnterScene(ExternalScene.Editor);
        var catalogue = InstallDataCache.For(root).Parts.Value!;
        var draft = Assert.IsType<Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.LoadResult.Success>(
            Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(FlightCraft()), catalogue)).Draft;
        provider.SupplyEditorCraft(ExternalEditorCraft.FromDraft(draft, n => catalogue.TryGet(n, out var d) ? d : null, "Fairing Test"));
        for (var i = 0; i < 10; i++)
            provider.SceneStep(0.02);
        if (keepStates)
            _out.WriteLine($"parts whose module state the craft keeps: {ExternalModules.KeepReshapedModuleStates(draft)}");
        var dir = Path.Combine(CorpusCopy.RunRoot, "fairing-flight-" + Guid.NewGuid().ToString("N"));
        return Periapsis.Sim.Craft.EditorCraftFiles.WriteLaunch(draft, catalogue, dir, "Fairing Test");
    }

    private NativeModuleProvider NewProvider(string root) => new(root, CorpusCopy.Folders(Folders, out var pluginRoot), pluginRoot)
    {
        Log = (k, t) =>
        {
            if (k is "Exception")
                _out.WriteLine("  [exception] " + string.Join(" < ", t.Split('\n').Take(3).Select(l => l.Trim())));
        },
    };

    /// <summary>
    /// How far the top of each flight side's mesh is from the base's axis, in metres: the two halves close into one nose only when both tops are on the axis.
    /// Also the largest gap, in degrees, between the two halves around the axis at mid-height.
    /// </summary>
    private (double ApexOffset, double SeamGapDegrees) FlightSeam(NativeModuleProvider provider)
    {
        var parts = provider.FlightParts().ToList();
        var basePart = parts.Single(p => p.Part.name.StartsWith("KzResizableFairingBase", StringComparison.Ordinal)).Part;
        var apex = 0.0;
        var angles = new List<double>();
        foreach (var (_, _, side) in parts.Where(p => p.Part.name.StartsWith("KzProcFairingSide1", StringComparison.Ordinal)))
        {
            var top = (Y: float.MinValue, R: 0.0);
            foreach (var f in side.gameObject.GetComponentsInChildren<MeshFilter>(true))
                if (f.sharedMesh is { vertexCount: > 0 } m)
                    foreach (var v in m.vertices)
                    {
                        var p = basePart.transform.InverseTransformPoint(f.transform.TransformPoint(v));
                        var r = Math.Sqrt(p.x * p.x + p.z * p.z);
                        if (p.y > top.Y)
                            top = (p.y, r);
                        if (r > 0.4)
                            angles.Add(Math.Atan2(p.z, p.x) * 180 / Math.PI);
                    }
            apex = Math.Max(apex, top.R);
        }
        var sorted = angles.Select(a => (a + 360) % 360).Distinct().OrderBy(a => a).ToList();
        var gap = sorted.Count == 0 ? 360 : sorted.Zip(sorted.Skip(1), (a, b) => b - a).Append(sorted[0] + 360 - sorted[^1]).Max();
        return (apex, gap);
    }

    /// <summary>
    /// The two sides of a craft the editor wrote close into one nose in flight: each side's top is on the base's axis and the halves leave no gap around it
    /// wider than the mod's own segment step (360 / 2 sides / 12 segments = 15 degrees). Negative control: the bare craft file (no module state from the
    /// editor) gives sides whose tops stand off the axis, as the gap in the picture showed.
    /// </summary>
    [ModFact("ProceduralFairings", "ProceduralFairings-ForEverything", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Fairing_sides_close_into_one_nose_in_flight()
    {
        var root = ModRoot()!;
        (double, double) Seam(bool keep)
        {
            var provider = NewProvider(root);
            ExternalModules.Provider = provider;
            try
            {
                var craft = FlightCraftFromEditor(provider, root, keep);
                var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = true }).Session!;
                for (var i = 0; i < 25; i++)
                    s.Step(0.02);
                return FlightSeam(provider);
            }
            finally
            {
                ExternalModules.Provider = null;
            }
        }
        var (apex, gap) = Seam(true);
        var (bareApex, bareGap) = Seam(false);
        _out.WriteLine($"craft from the editor: apex {apex:F3} m off the axis, widest gap {gap:F1} degrees; bare craft: apex {bareApex:F3} m, gap {bareGap:F1} degrees");
        Assert.True(apex < 0.05, $"a side's top stands {apex:F3} m off the base's axis");
        Assert.True(gap < 15.5, $"the halves leave a gap of {gap:F1} degrees");
        Assert.True(bareApex > 0.3, $"negative control: the bare craft's sides close too ({bareApex:F3} m)");
    }

    /// <summary>
    /// One staging run of the craft the editor wrote: two stage presses, two seconds apart. With <paramref name="ejection"/> off (the negative control) the
    /// sides' decoupler's push (<c>ejectionDv</c>, <c>ejectionLowDv</c>) is set to zero before the press. Gives the vessel counts before, after the first
    /// press and at the end, and each side's distance from the payload two seconds after the first press.
    /// </summary>
    private (int Before, int AfterSides, int End, List<double> SideDistances, int Pushes, double SideMassKg) StageRun(bool onPad, bool ejection)
    {
        var root = ModRoot()!;
        var provider = NewProvider(root);
        ExternalModules.Provider = provider;
        try
        {
            var craft = FlightCraftFromEditor(provider, root, keepStates: true);
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = InstallDataCache.For(root), SpawnOnPad = onPad }).Session!;
            for (var i = 0; i < 25; i++)
                s.Step(0.02);
            if (!ejection)
                foreach (var (_, _, part) in provider.FlightParts())
                    foreach (var m in part.Modules.Cast<PartModule>().Where(m => m.GetType().Name == "ProceduralFairingDecoupler"))
                        foreach (var name in new[] { "ejectionDv", "ejectionLowDv" })
                            m.GetType().GetField(name)!.SetValue(m, 0f);
            var before = s.VesselCount;
            s.SetControls(s.CurrentControls with { StageRequested = true });
            for (var i = 0; i < 100; i++)
            {
                s.Step(0.02);
                if (i % 25 == 24)
                    _out.WriteLine($"  {(i + 1) * 0.02:F1} s after the press: sides {string.Join(", ", SideDistances(s).Select(d => d.ToString("F2")))} m from the payload");
            }
            var afterSides = s.VesselCount;
            var sideMass = s.World.Vessels.Where(v => v.AssemblyParts is { Count: 1 } p && p[0].PartName == "KzProcFairingSide1").Select(v => v.AssemblyParts![0].MassKg ?? 0.0).DefaultIfEmpty().Max();
            var distances = SideDistances(s);
            s.SetControls(s.CurrentControls with { StageRequested = true });
            for (var i = 0; i < 50; i++)
                s.Step(0.02);
            return (before, afterSides, s.VesselCount, distances, s.ExternalPiecePushes, sideMass);
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// On the pad the fairing is one vessel; the first stage press fires the sides' decouplers and each side leaves as a vessel of its own; the second fires
    /// the base's decoupler (its top node) and the payload leaves the base.
    /// </summary>
    [ModFact("ProceduralFairings", "ProceduralFairings-ForEverything", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Fairing_sides_and_base_decoupler_separate_when_staged()
    {
        var run = StageRun(onPad: true, ejection: true);
        _out.WriteLine($"pad: vessels {run.Before} -> {run.AfterSides} -> {run.End}; a side flies at {run.SideMassKg:F3} kg");
        Assert.Equal(1, run.Before);
        Assert.Equal(3, run.AfterSides);
        Assert.Equal(4, run.End);
        // The side's shell mass comes from the mod's module (its config says 0.1 kg; the shell around a 1.25 m tank is about 4 kg).
        Assert.True(run.SideMassKg > 1.0, $"a side flies at {run.SideMassKg:F3} kg, its config mass");
    }

    /// <summary>
    /// In orbit the mod's fairing decoupler pushes each side off as it leaves: two seconds after the press both sides are more than 2 m from the payload.
    /// Negative control: with the decoupler's push set to zero they stay within 2 m (they part only by the separation itself).
    /// </summary>
    [ModFact("ProceduralFairings", "ProceduralFairings-ForEverything", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Fairing_sides_are_pushed_away_from_the_payload()
    {
        var pushed = StageRun(onPad: false, ejection: true);
        var still = StageRun(onPad: false, ejection: false);
        _out.WriteLine($"push on: vessels {pushed.Before} -> {pushed.AfterSides}, sides {string.Join(", ", pushed.SideDistances.Select(d => d.ToString("F2")))} m, pushes {pushed.Pushes}; "
            + $"push off: sides {string.Join(", ", still.SideDistances.Select(d => d.ToString("F2")))} m, pushes {still.Pushes}");
        Assert.Equal(2, pushed.SideDistances.Count);
        Assert.All(pushed.SideDistances, d => Assert.True(d > 2.0, $"a side is {d:F2} m from the payload 2 s after the press"));
        Assert.Equal(2, still.SideDistances.Count);
        Assert.All(still.SideDistances, d => Assert.True(d < 2.0, $"negative control: with no push a side is {d:F2} m away"));
    }
    /// <summary>The distance of each side's vessel from the payload's vessel (the one with the probe core), in metres; empty while the sides are aboard.</summary>
    private static List<double> SideDistances(Periapsis.Sim.Presentation.DemoFreePlaySession s)
    {
        var frame = s.CaptureFrame();
        var payload = frame.Vessels.FirstOrDefault(v => v.PartNames?.Contains("probeCoreOcto_v2") == true);
        var sides = frame.Vessels.Where(v => v.PartNames is { Count: 1 } names && names[0] == "KzProcFairingSide1").ToList();
        if (payload.PartNames is null)
            return new List<double>();
        return sides.Select(v => (v.CameraLocalPositionExact - payload.CameraLocalPositionExact).Magnitude).ToList();
    }
}
