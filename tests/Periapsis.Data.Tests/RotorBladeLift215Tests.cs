// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 215: surfaces naming a curve set that Physics.cfg lacks carry their own curves.</summary>
public class RotorBladeLift215Tests
{
    private readonly ITestOutputHelper _out;
    public RotorBladeLift215Tests(ITestOutputHelper o) => _out = o;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_census_of_surfaces_naming_an_unknown_curve_set()
    {
        var root = KspCorpus.InstallRootRequired;
        var partsPath = Path.Combine(root, "GameData");
        Assert.True(Directory.Exists(partsPath), "missing in the install: " + partsPath);

        var physics = PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg"));
        var (catalogue, _) = InstallCache.PartCatalogueFrom(partsPath);
        var entries = LiftingSurfaceData.Build(catalogue.Parts).Entries;
        var unknown = entries.Where(e => !physics.LiftingSurfaceCurves.ContainsKey(e.CurveSetName)).ToList();
        _out.WriteLine($"surface entries {entries.Count}; naming a set absent from Physics.cfg {unknown.Count}");
        _out.WriteLine("sets in Physics.cfg: " + string.Join(", ", physics.LiftingSurfaceCurves.Keys));

        var byName = catalogue.Parts.ToDictionary(p => p.JoinKey, StringComparer.Ordinal);
        foreach (var e in unknown)
        {
            var module = byName[e.PartName].SourceNode.Nodes
                .First(n => n.Name == "MODULE" && n.GetValues("name").Count > 0
                    && (n.GetValues("name")[0] == LiftingSurfaceData.ModuleName || n.GetValues("name")[0] == LiftingSurfaceData.ControlModuleName));
            var kids = string.Join("; ", module.Nodes.Select(n => $"{n.Name}[{n.Pairs.Count(p => p.Key == "key")}]"));
            _out.WriteLine($"{e.PartName}: set {e.CurveSetName}, area {e.Area}, inline {kids}, entry curves {(e.InlineCurves is null ? "none" : "yes")}");
        }

        // Plan 215 census (install-gated): the 9 blades are the only surfaces naming a set Physics.cfg lacks, all name
        // Custom, all carry the four inline curves, and every one of the 72 surfaces now resolves to a curve set.
        Assert.Equal(9, unknown.Count);
        Assert.All(unknown, e => Assert.Equal("Custom", e.CurveSetName));
        Assert.All(unknown, e => Assert.True(e.InlineCurves is { Lift: not null, LiftMach: not null, Drag: not null, DragMach: not null }, e.PartName));
        Assert.Equal(0, entries.Count(e => physics.ResolveSurfaceCurveSet(e) is null));

        var names = unknown.Select(e => e.PartName).ToHashSet(StringComparer.Ordinal);
        var used = new Dictionary<string, int>();
        var crafts = 0;
        foreach (var path in CraftCorpus.EnumerateCraftFiles(root))
        {
            crafts++;
            var doc = CraftDocument.Parse(File.ReadAllText(path));
            foreach (var p in doc.Parts)
            {
                var n = CraftDocument.GetPartName(p.PartValue);
                if (names.Contains(n)) used[Path.GetFileName(path) + " " + n] = used.GetValueOrDefault(Path.GetFileName(path) + " " + n) + 1;
            }
        }
        _out.WriteLine($"craft files {crafts}; using one of these parts: {used.Count}");
        foreach (var kv in used) _out.WriteLine("  " + kv.Key + " x" + kv.Value);
    }

    private const string MinimalPhysics = """
        dragMultiplier = 1
        dragCubeMultiplier = 1
        angularDragMultiplier = 1
        liftMultiplier = 1
        liftDragMultiplier = 1
        bodyLiftMultiplier = 1
        partRBMassMin = 1
        DRAG_TIP { }
        DRAG_SURFACE { }
        DRAG_TAIL { }
        DRAG_MULTIPLIER { }
        DRAG_CD { }
        DRAG_CD_POWER { }
        DRAG_PSEUDOREYNOLDS { }
        LIFTING_SURFACE_CURVES
        {
            LIFTING_SURFACE
            {
                name = Default
                lift { key = 0 0 1 1
                       key = 1 1 1 1 }
                liftMach { key = 0 1 0 0 }
                drag { key = 0 0.1 0 0 }
                dragMach { key = 0 1 0 0 }
            }
        }
        """;

    private static void Custom_surface_uses_its_inline_curve_and_falls_back_to_Default_for_the_rest()
    {
        var physics = PhysicsConfig.Parse(MinimalPhysics);
        var inlineLift = new[] { Periapsis.Sim.Curves.Keyframe.Explicit(0, 0, 3, 3), Periapsis.Sim.Curves.Keyframe.Explicit(1, 3, 3, 3) };
        var entry = new LiftingSurfaceEntry("blade", 100, "Custom",
            InlineCurves: new InlineLiftCurves(inlineLift, null, null, null));

        var set = physics.ResolveSurfaceCurveSet(entry);
        Assert.NotNull(set);
        Assert.Same(inlineLift, set!.Lift);
        var def = physics.LiftingSurfaceCurves["Default"];
        Assert.Same(def.LiftMach, set.LiftMach);
        Assert.Same(def.Drag, set.Drag);
        Assert.Same(def.DragMach, set.DragMach);
        // Built once per part: the curve cache keys on the instance.
        Assert.Same(set, physics.ResolveSurfaceCurveSet(entry));
    }

    [Fact]
    public void Unknown_set_without_inline_curves_makes_no_lift_and_a_named_set_is_used_as_is()
    {
        // Plan 2218 merge: the inline-curve surface (was Custom_surface_uses_its_inline_curve...) runs here.
        Custom_surface_uses_its_inline_curve_and_falls_back_to_Default_for_the_rest();

        var physics = PhysicsConfig.Parse(MinimalPhysics);
        Assert.Null(physics.ResolveSurfaceCurveSet(new LiftingSurfaceEntry("x", 1, "Nope")));
        Assert.Same(physics.LiftingSurfaceCurves["Default"],
            physics.ResolveSurfaceCurveSet(new LiftingSurfaceEntry("y", 1, "Default")));
    }
}
