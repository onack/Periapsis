// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Data.Content;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Periapsis.Testing;
using UnityEngine;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1769: Procedural Parts (KSP-RO, 2.8.0.0 for KSP 1.12; procedurally shaped tanks, SRBs and structural parts) run from its own DLL through the native
/// layer. The checks are the load (its module classes register) and the parts' modules on the pad, with the exceptions the runtime logs while they start.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ProceduralPartsFromDllTests
{
    private readonly ITestOutputHelper _out;

    public ProceduralPartsFromDllTests(ITestOutputHelper output) => _out = output;

    /// <summary>Plan 1778: when <c>PERIAPSIS_PP_CRAFT_DIR</c> names a folder, the written craft is saved there (the pictures of the tank load it); nothing without it.</summary>
    private void WriteCraftFor(string name, Periapsis.Data.Craft.CraftDocument craft)
    {
        var dir = System.Environment.GetEnvironmentVariable("PERIAPSIS_PP_CRAFT_DIR");
        if (string.IsNullOrEmpty(dir))
            return;
        File.WriteAllText(Path.Combine(dir, name + ".craft"), craft.ToConfigString());
        _out.WriteLine($"craft written to {Path.Combine(dir, name + ".craft")}");
    }

    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll" };

    /// <summary>The Procedural Parts copy the tests read: the first present mod set holding <see cref="Needs"/> (plan 2335).</summary>
    internal static string ModRoot() => ModTier.RootRequired(Needs);

    /// <summary>The folders whose DLLs load: the mod, its library (ROUtils needs the community fixes to be present, a plugin with a missing dependency is held back).</summary>
    internal static readonly string[] Folders = { "ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll" };

    /// <summary>The part module classes of Procedural Parts that its part configs name; each must register from the DLL.</summary>
    internal static readonly string[] PartModules =
    {
        "ProceduralPart", "ProceduralShapeCylinder", "ProceduralShapeCone", "ProceduralShapePill", "ProceduralShapeBezierCone", "ProceduralShapePolygon",
        "ProceduralShapeHollowPill", "TankContentSwitcher",
    };

    /// <summary>One part of each Procedural Parts part file (the names as the configs name them).</summary>
    internal static readonly string[] Parts = { "proceduralTankLiquid", "proceduralStackDecoupler", "proceduralHeatshield" };

    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_parts_dll_loads_and_registers_every_part_module_class()
    {
        var gameData = Path.Combine(ModRoot()!, "GameData");
        var loader = NativeModLoader.Load(gameData, Folders);
        _out.WriteLine($"ProceduralParts: {loader.Assemblies.Count} assemblies, {loader.Modules.Count} part module classes, {loader.Addons.Count} addons, {loader.Failures.Count} types failed to load");
        foreach (var f in loader.Failures.Take(40))
            _out.WriteLine($"  failure {f.Assembly} {f.Type}: {f.Reason}");
        foreach (var name in PartModules)
            Assert.True(loader.Modules.ContainsKey(name), "not registered from the DLL: " + name);
    }

    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_parts_start_on_the_pad_and_their_exceptions_are_reported()
    {
        var started = StartOnPad();
        foreach (var (part, host) in started.Hosts)
            _out.WriteLine($"{part}: {host.Modules.Count} DLL module(s): {string.Join(", ", host.Modules.Select(x => x.Module.GetType().Name))}");
        if (started.Hosts.Count > 0)
            DumpTree(started.Hosts[0].Host.Part.gameObject.transform, 0, _out);
        _out.WriteLine($"logged runtime exceptions while the parts were set up: {started.Exceptions.Count}");
        Assert.Equal(Parts.Length, started.Hosts.Count);
        Assert.All(started.Hosts, h => Assert.NotEmpty(h.Host.Modules));
        // Plan 1771: the texture sets resolve (the install's textures are the stand-ins of the engine's loaded textures), so the only exception left is
        // ModuleManager's patch election (its Awake finds no patch files in the host, plan 1769). Any other exception is a regression.
        var unexpected = started.Exceptions.Where(e => !e.Contains("ModuleManager", StringComparison.Ordinal)).ToList();
        Assert.Empty(unexpected);
    }

    /// <summary>
    /// Plan 1771: the tank builds its shape once its texture sets resolve: its attachment nodes are set and its mass is positive. The reflection dump
    /// lists what the part's DLL module holds (its mesh, volume and so on), for the report.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_tank_resolves_its_texture_sets_and_builds_its_shape()
    {
        var started = StartOnPad();
        var tank = started.Hosts.Single(h => h.Part == "proceduralTankLiquid").Host;
        var module = tank.Modules.Single(m => m.Module.GetType().Name == "ProceduralPart").Module;
        DumpMembers(module, _out);
        _out.WriteLine("--- TankContentSwitcher");
        DumpMembers(tank.Modules.Single(m => m.Module.GetType().Name == "TankContentSwitcher").Module, _out);
        _out.WriteLine($"part mass {tank.Part.mass}, attach nodes {tank.Part.attachNodes.Count}, resources {tank.Part.Resources.Count}");
        Assert.DoesNotContain(started.Exceptions, e => e.Contains("LegacyTextureHandler", StringComparison.Ordinal));
        Assert.DoesNotContain(started.Exceptions, e => e.Contains("ProceduralPart.UpdateTexture", StringComparison.Ordinal));
        Assert.NotEmpty(tank.Part.attachNodes);
        // The shape's numbers: the volume is the module's own (0.589 m3 for the stock size, measured), and the tank's dry mass follows from it (the
        // module's mass field, in tonnes). The part's own mass stays the config's 1 t here: the host does not fold module masses into it [H].
        var switcher = tank.Modules.Single(m => m.Module.GetType().Name == "TankContentSwitcher").Module;
        var tankMass = (float)switcher.GetType().GetField("mass")!.GetValue(switcher)!;
        var volume = (float)module.GetType().GetProperty("Volume")!.GetValue(module)!;
        Assert.True(volume > 0, "the tank has no volume");
        var sides = (Mesh)module.GetType().GetProperty("SidesMesh")!.GetValue(module)!;
        Assert.True(sides.vertexCount > 0, "the tank's procedural sides mesh has no vertices");
        Assert.True(tankMass > 0, "the tank has no mass");
    }

    /// <summary>
    /// Plan 1774: the tank's sides and ends are the meshes the mod wrote (the model's own objects, changed after the build), so the render channel draws them
    /// and the head hides the built copies. The ends had no drawn mesh before: the channel read only mesh objects a mod made.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_tank_sides_and_ends_are_drawn_as_the_mods_meshes()
    {
        var started = StartOnPad();
        var tank = started.Hosts.Single(h => h.Part == "proceduralTankLiquid").Host;
        var module = tank.Modules.Single(m => m.Module.GetType().Name == "ProceduralPart").Module;
        var sidesMesh = (Mesh)module.GetType().GetProperty("SidesMesh")!.GetValue(module)!;
        var endsMesh = (Mesh)module.GetType().GetProperty("EndsMesh")!.GetValue(module)!;
        var held = new List<Renderer>();
        Renderer.PeriapsisHolding(held);
        foreach (var (name, mesh) in new[] { ("sides", sidesMesh), ("ends", endsMesh) })
        {
            var renderer = tank.Part.gameObject.GetComponentsInChildren<MeshRenderer>(true).Single(r => r.transform.name == name);
            _out.WriteLine($"{name}: {mesh.vertexCount} vertices, {mesh.triangles.Length} indices, revision {mesh.Revision}");
            Assert.True(ReferenceEquals(renderer.gameObject.GetComponent<MeshFilter>().sharedMesh, mesh), name + " does not carry the mod's mesh");
            Assert.True(mesh.vertexCount > 0 && mesh.triangles.Length > 0, name + " has no drawn geometry");
            Assert.True(ModelObjectVisibility.MeshReplaced(renderer), name + " is not seen as the mod's mesh");
            Assert.Contains(held, r => ReferenceEquals(r, renderer));
            // Plan 1780: the mod sets the texture on the renderer's own material (an instance), which is what the render channel reads; the colour is white
            // (unset _Color), so the texture shows its own colours.
            var inUse = renderer.PeriapsisMaterialInUse;
            _out.WriteLine($"{name}: material in use {inUse?.name}, main texture {inUse?.mainTexture?.name}, colour {inUse?.color.r},{inUse?.color.g},{inUse?.color.b}");
            Assert.NotNull(inUse?.mainTexture);
            Assert.Contains(name, inUse!.mainTexture!.name, StringComparison.Ordinal);
        }
        var hidden = ModelObjectVisibility.HiddenNames(tank.Part);
        _out.WriteLine("hidden model objects: " + string.Join(", ", hidden));
        Assert.Contains("ends", hidden);
        Assert.Contains("sides", hidden);
    }

    /// <summary>
    /// Plan 1910: the generated meshes the editor draws the tank with carry the texture their renderers draw with (the file under GameData, the mesh's
    /// coordinates and the material's scale and offset), so the editor's copy is textured as the mod's renderer is. Before the fix they carried none.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_tank_generated_meshes_carry_the_texture_their_renderers_draw_with()
    {
        var root = Path.GetFullPath(ModRoot()!);
        var provider = new NativeModuleProvider(root, Folders, root);
        provider.Log = (kind, text) => _out.WriteLine($"  [{kind}] {(text.Length > 300 ? text[..300] : text)}");
        ExternalModules.Provider = provider;
        provider.EnterScene(ExternalScene.Editor);
        var data = BootstrapData.Fresh(ModRoot()!, parallel: false);
        var definition = data.Parts.Value!.ByName["proceduralTankLiquid"];
        var meshes = ExternalModules.PartScale(definition, null)?.GeneratedMeshes;
        Assert.NotNull(meshes);
        foreach (var mesh in meshes!)
        {
            _out.WriteLine($"{mesh.Name}: texture {mesh.TexturePath ?? "none"}, uvs {(mesh.Uvs?.Length ?? 0) / 2}, transform {string.Join(",", mesh.UvTransform ?? Array.Empty<float>())}");
            Assert.Contains(mesh.Name, new[] { "sides", "ends" });
            Assert.NotNull(mesh.TexturePath);
            Assert.True(File.Exists(mesh.TexturePath), "the texture file is not on disk: " + mesh.TexturePath);
            Assert.Contains(mesh.Name, mesh.TexturePath!, StringComparison.Ordinal);
            Assert.Equal(mesh.Positions.Length / 3 * 2, mesh.Uvs!.Length);
        }
    }

    /// <summary>
    /// Plan 1774: the default tank holds its fuel (the tank switcher sets its LiquidFuel and Oxidizer in the editor; the amounts are full) and its dry mass
    /// is the switcher's own (0.064 t, the module's dry density times the volume), which the sim adds the fuel to.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Default_tank_holds_its_fuel_and_its_dry_mass_is_the_tank_switchers()
    {
        var root = Path.GetFullPath(ModRoot()!);
        var provider = new NativeModuleProvider(root, Folders, root);
        provider.Log = (kind, text) => _out.WriteLine($"  [{kind}] {(text.Length > 300 ? text[..300] : text)}");
        ExternalModules.Provider = provider;
        try
        {
            // The head enters the editor before it asks for a part's numbers: that starts the mods' addons (the texture lists the tank's shape reads).
            provider.EnterScene(ExternalScene.Editor);
            var data = BootstrapData.Fresh(ModRoot()!, parallel: false);
            var definition = data.Parts.Value!.ByName["proceduralTankLiquid"];
            var scale = ExternalModules.PartScale(definition, null);
            Assert.NotNull(scale);
            _out.WriteLine("capacities " + string.Join(", ", scale!.ResourceMaxAmounts.Select(kv => kv.Key + "=" + kv.Value)));
            _out.WriteLine("amounts " + string.Join(", ", scale.ResourceAmounts.Select(kv => kv.Key + "=" + kv.Value)));
            _out.WriteLine($"dry mass {scale.MassTonnes} t");
            Assert.True(scale.ResourceAmounts.TryGetValue("LiquidFuel", out var fuel) && fuel > 0, "the tank holds no LiquidFuel");
            Assert.True(scale.ResourceAmounts.TryGetValue("Oxidizer", out var oxidizer) && oxidizer > 0, "the tank holds no Oxidizer");
            Assert.True(Math.Abs(fuel - scale.ResourceMaxAmounts["LiquidFuel"]) < 1e-6, "the tank is not full");
            Assert.True(Math.Abs(scale.MassTonnes - 0.0641474) < 1e-4, $"dry mass {scale.MassTonnes} t, expected the switcher's 0.064 t");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 1776: a tank placed in the editor weighs what its module gives it (the draft entry), is written with the resources its module
    /// left it (the craft's RESOURCE nodes), and the sim's inventory holds them (the craft is built from that file on launch).
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Placed_tank_weighs_and_holds_what_its_modules_give_it_in_the_draft_and_the_sim()
    {
        var root = Path.GetFullPath(ModRoot()!);
        var provider = new NativeModuleProvider(root, Folders, root);
        provider.Log = (kind, text) => _out.WriteLine($"  [{kind}] {(text.Length > 200 ? text[..200] : text)}");
        ExternalModules.Provider = provider;
        try
        {
            provider.EnterScene(ExternalScene.Editor);
            var catalogue = BootstrapData.Fresh(ModRoot()!, parallel: false).Parts.Value!;
            var definition = catalogue.ByName["proceduralTankLiquid"];
            var draft = new Periapsis.Sim.Craft.EditorAssemblyDraft();
            var placed = Periapsis.Sim.Craft.EditorPlacement.Commit(draft, n => catalogue.ByName.TryGetValue(n, out var d) ? d : null,
                new Periapsis.Sim.Craft.EditorInHand(definition), null, Periapsis.Sim.Math.Pose.Identity, null, Periapsis.Sim.Math.Vec3.UnitY);
            var entry = draft.Entries.Single(e => e.EntryId == placed.RootEntryId);
            _out.WriteLine($"draft entry mass {entry.MassTonnes} t");
            Assert.True(entry.MassTonnes is { } mass && Math.Abs(mass - 0.0641474) < 1e-4, $"draft mass {entry.MassTonnes} t, expected 0.0641474");

            var written = Periapsis.Sim.Craft.EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Placed");
            WriteCraftFor("default", written);
            var built =Periapsis.Sim.Craft.CraftResourceBuilder.BuildInventory(written, catalogue.ByName, null, 0);
            var inventory = built.Inventory;
            // Plan 1778: the launch's dry mass is the draft's (the module's 0.0641 t, not the config's 1 t).
            _out.WriteLine($"sim dry mass {built.DryMassKg} kg, draft {entry.MassTonnes * 1000} kg");
            Assert.True(Math.Abs(built.DryMassKg - entry.MassTonnes!.Value * 1000.0) < 1e-6, $"sim dry mass {built.DryMassKg} kg, draft {entry.MassTonnes} t");
            foreach (var tank in inventory.Tanks)
                _out.WriteLine($"sim tank {tank.Definition.Name} amount {tank.Amount} max {tank.MaxAmount}");
            var fuel = inventory.Tanks.Single(t => t.Definition.Name == "LiquidFuel");
            var oxidizer = inventory.Tanks.Single(t => t.Definition.Name == "Oxidizer");
            Assert.True(Math.Abs(fuel.Amount - 46.19) < 0.01, $"sim LiquidFuel {fuel.Amount}, expected 46.19");
            Assert.True(Math.Abs(oxidizer.Amount - 56.45) < 0.01, $"sim Oxidizer {oxidizer.Amount}, expected 56.45");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 1776: the tank's editor fields are its diameter and length (the shape module's sliders). Setting the diameter in the editor rebuilds the draft
    /// entry: the module's kept MODULE node, the mass and the resources the sim is built from, and the stand-in's mesh and attachment nodes.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Tank_resized_in_the_editor_rebuilds_its_mass_and_fuel_in_the_draft_and_the_sim()
    {
        var root = Path.GetFullPath(ModRoot()!);
        var provider = new NativeModuleProvider(root, Folders, root);
        provider.Log = (kind, text) => _out.WriteLine($"  [{kind}] {(text.Length > 200 ? text[..200] : text)}");
        ExternalModules.Provider = provider;
        try
        {
            provider.EnterScene(ExternalScene.Editor);
            var catalogue = BootstrapData.Fresh(ModRoot()!, parallel: false).Parts.Value!;
            var definition = catalogue.ByName["proceduralTankLiquid"];
            var fields = ExternalModules.EditorFields(definition, null);
            foreach (var f in fields)
                _out.WriteLine($"field {f.Id} '{f.Label}' kind={f.Kind} value={f.Value} min={f.Min} max={f.Max}");
            var diameter = fields.Single(f => f.Module == "ProceduralShapeCylinder" && f.Name == "diameter");
            // Plan 1778: only the shape the tank is (the cylinder) lists its size; the other shape modules are switched off and show nothing.
            Assert.True(fields.Where(f => f.Name is "diameter" or "length").All(f => f.Module == "ProceduralShapeCylinder"),
                "the inactive shape modules list no size fields: " + string.Join(", ", fields.Select(f => f.Module + "." + f.Name)));

            var stock = ExternalModules.PartScale(definition, null)!;
            _out.WriteLine($"stock: mass {stock.MassTonnes} t, LiquidFuel max {stock.ResourceMaxAmounts["LiquidFuel"]}, scale {stock.ScaleRatio}");

            _out.WriteLine($"diameter field {diameter.Id} range {diameter.Min}..{diameter.Max} step {diameter.Step} value {diameter.Value}");
            var nodes = ExternalModules.SetEditorField(definition, null, diameter.Id, 1.25, out var error);
            Assert.Null(error);
            Assert.NotNull(nodes);
            var resized = ExternalModules.PartScale(definition, nodes)!;
            _out.WriteLine($"resized to 1.25 m: mass {resized.MassTonnes} t, LiquidFuel max {resized.ResourceMaxAmounts["LiquidFuel"]}, Oxidizer max {resized.ResourceMaxAmounts["Oxidizer"]}, scale {resized.ScaleRatio}");
            Assert.True(resized.MassTonnes > stock.MassTonnes, "a wider tank is heavier");
            Assert.True(resized.ResourceMaxAmounts["LiquidFuel"] > stock.ResourceMaxAmounts["LiquidFuel"], "a wider tank holds more fuel");

            // The draft: the entry takes the kept node and the mass the module gives it (as the part window's action does), and the sim's inventory holds
            // the resized fuel (the writer saves the module's resources with the kept node).
            var draft = new Periapsis.Sim.Craft.EditorAssemblyDraft();
            var placed = Periapsis.Sim.Craft.EditorPlacement.Commit(draft, n => catalogue.ByName.TryGetValue(n, out var d) ? d : null,
                new Periapsis.Sim.Craft.EditorInHand(definition), null, Periapsis.Sim.Math.Pose.Identity, null, Periapsis.Sim.Math.Vec3.UnitY);
            draft.SetKeptModules(placed.RootEntryId, nodes);
            draft.SetEntryMass(placed.RootEntryId, resized.MassTonnes);
            var entry = draft.Entries.Single(e => e.EntryId == placed.RootEntryId);
            Assert.True(entry.MassTonnes is { } m && Math.Abs(m - resized.MassTonnes) < 1e-9, "the draft's mass is the resized mass");

            var written = Periapsis.Sim.Craft.EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Resized");
            WriteCraftFor("resized", written);
            var builtResized = Periapsis.Sim.Craft.CraftResourceBuilder.BuildInventory(written, catalogue.ByName, null, 0);
            var inventory = builtResized.Inventory;
            // Plan 1778: the resized tank's launch dry mass is its module's 0.0871 t, the draft's mass.
            Assert.True(Math.Abs(builtResized.DryMassKg - resized.MassTonnes * 1000.0) < 1e-6, $"sim dry mass {builtResized.DryMassKg} kg, module {resized.MassTonnes} t");
            var fuel = inventory.Tanks.Single(t => t.Definition.Name == "LiquidFuel");
            _out.WriteLine($"sim after resize: LiquidFuel {fuel.Amount}/{fuel.MaxAmount}, dry mass kg {inventory.DryMassKg}");
            Assert.True(Math.Abs(fuel.MaxAmount - resized.ResourceMaxAmounts["LiquidFuel"]) < 1e-6, "the sim holds the resized capacity");
            Assert.True(Math.Abs(fuel.Amount - resized.ResourceAmounts["LiquidFuel"]) < 1e-6, "the sim holds the resized fuel");        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 2110: a decoupler placed under a tank sits on the tank's node: the part in hand and the placed part stack by the node positions the mod gave the
    /// decoupler (0.2 m tall), not the config's (1 m); before, the placed part was drawn right but sat 0.4 m off its parent until a property changed.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Placed_decoupler_sits_on_its_parent_node_with_no_offset()
    {
        var root = Path.GetFullPath(ModRoot()!);
        var provider = new NativeModuleProvider(root, Folders, root);
        ExternalModules.Provider = provider;
        try
        {
            provider.EnterScene(ExternalScene.Editor);
            var catalogue = BootstrapData.Fresh(ModRoot()!, parallel: false).Parts.Value!;
            PartDefinition? Lookup(string n) => catalogue.ByName.TryGetValue(n, out var d) ? d : null;
            var draft = new Periapsis.Sim.Craft.EditorAssemblyDraft();
            var tankPlaced = Periapsis.Sim.Craft.EditorPlacement.Commit(draft, Lookup, new Periapsis.Sim.Craft.EditorInHand(catalogue.ByName["proceduralTankLiquid"]), null,
                Periapsis.Sim.Math.Pose.Identity, null, Periapsis.Sim.Math.Vec3.UnitY);
            var tank = draft.Entries.Single(e => e.EntryId == tankPlaced.RootEntryId);
            var tankDef = Periapsis.Sim.Craft.EditorPlacement.BoundTo(catalogue.ByName["proceduralTankLiquid"], tank);
            var decouplerDef = catalogue.ByName["proceduralStackDecoupler"];
            var held = Periapsis.Sim.Craft.EditorPlacement.BoundForHand(decouplerDef, null);
            var configTop = decouplerDef.GetAttachmentNodes().Single(n => n.Key == "node_stack_top");
            var heldTop = held.GetAttachmentNodes().Single(n => n.Key == "node_stack_top");
            _out.WriteLine($"decoupler top node: config y {configTop.PosY}, as its modules leave it y {heldTop.PosY}");
            Assert.True(Math.Abs(heldTop.PosY - configTop.PosY) > 0.1, "the hand's node is still the config's");
            var parentNode = tankDef.GetAttachmentNodes().Single(n => n.Key == "node_stack_bottom");
            var candidate = new Periapsis.Sim.Craft.EditorCandidate(tank.EntryId, parentNode, heldTop, false);
            var placed = Periapsis.Sim.Craft.EditorPlacement.Commit(draft, Lookup, new Periapsis.Sim.Craft.EditorInHand(decouplerDef), candidate,
                Periapsis.Sim.Math.Pose.Identity, null, Periapsis.Sim.Math.Vec3.UnitY);
            var entry = draft.Entries.Single(e => e.EntryId == placed.RootEntryId);
            var childDef = Periapsis.Sim.Craft.EditorPlacement.BoundTo(decouplerDef, entry);
            var childTop = childDef.GetAttachmentNodes().Single(n => n.Key == "node_stack_top");
            var parentWorld = tank.AssemblyPose.TransformPoint(new Periapsis.Sim.Math.Vec3(parentNode.PosX, parentNode.PosY, parentNode.PosZ));
            var childWorld = entry.AssemblyPose.TransformPoint(new Periapsis.Sim.Math.Vec3(childTop.PosX, childTop.PosY, childTop.PosZ));
            _out.WriteLine($"parent node {parentWorld}, child node {childWorld}");
            Assert.True((parentWorld - childWorld).Magnitude < 1e-4, "the placed decoupler's node is off its parent's node");
            Assert.True(Math.Abs(childTop.PosY - heldTop.PosY) < 1e-6, "the placed part binds other nodes than the part in hand");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 2111: the tank's texture and shape fields are option choosers (a name from a list), not free sliders: they come as <see cref="ExternalFieldKind.Choice"/>
    /// with their option labels, and setting option N switches the texture set or the shape.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Texture_and_shape_fields_are_option_choosers_and_option_n_switches_them()
    {
        var root = Path.GetFullPath(ModRoot()!);
        var provider = new NativeModuleProvider(root, Folders, root);
        provider.Log = (kind, text) => _out.WriteLine($"  [{kind}] {(text.Length > 200 ? text[..200] : text)}");
        ExternalModules.Provider = provider;
        try
        {
            provider.EnterScene(ExternalScene.Editor);
            var catalogue = BootstrapData.Fresh(ModRoot()!, parallel: false).Parts.Value!;
            var definition = catalogue.ByName["proceduralTankLiquid"];
            var fields = ExternalModules.EditorFields(definition, null);
            foreach (var f in fields)
                _out.WriteLine($"field {f.Id} '{f.Label}' kind={f.Kind} value={f.Value} min={f.Min} max={f.Max} step={f.Step} text={f.Text} options={string.Join("|", f.Options ?? Array.Empty<string>())}");
            foreach (var name in new[] { "textureSet", "capTextureIndex", "shapeName" })
            {
                var field = fields.SingleOrDefault(f => f.Name == name);
                Assert.True(field is not null, name + " is listed: " + string.Join(", ", fields.Select(f => f.Module + "." + f.Name)));
                Assert.Equal(ExternalFieldKind.Choice, field!.Kind);
                Assert.True(field.Options is { Count: >= 2 }, name + " has its option labels");
                // Option 1 is a different one than the current: the kept node changes with it (the texture name or the shape the module saves).
                var nodes = ExternalModules.SetEditorField(definition, null, field.Id, 1, out var error);
                Assert.Null(error);
                Assert.NotNull(nodes);
                var after = ExternalModules.EditorFields(definition, nodes).Single(f => f.Name == name);
                _out.WriteLine($"{name}: after option 1 value {after.Value} text {after.Text}");
                Assert.True(System.Math.Abs(after.Value - 1) < 1e-9, name + " now reads option 1");
                Assert.Equal(field.Options![1], after.Text);
            }
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 2110: the procedural SRB's bell carries its atmosphere curve (the bell config's curve node loads through the curve's own reader), so its
    /// specific impulse, mass flow and burn time are finite; every slider range is finite (a sandbox game's unlimited sizes are drawn on a bounded slider);
    /// and setting the thrust, over the slider's range, gives a finite thrust and burn time. Before: the thrust slider's range ended at infinity and a drag
    /// gave NaN.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_srb_thrust_and_burn_time_stay_finite_when_the_thrust_is_changed()
    {
        var root = Path.GetFullPath(ModRoot()!);
        var provider = new NativeModuleProvider(root, Folders, root);
        provider.Log = (kind, text) => _out.WriteLine($"  [{kind}] {(text.Length > 300 ? text[..300] : text)}");
        ExternalModules.Provider = provider;
        try
        {
            provider.EnterScene(ExternalScene.Editor);
            var catalogue = BootstrapData.Fresh(ModRoot()!, parallel: false).Parts.Value!;
            var def = catalogue.ByName["proceduralTankSRB"];
            var scale = ExternalModules.PartScale(def, null);
            _out.WriteLine($"scale {scale?.ScaleRatio}, mass {scale?.MassTonnes}, thrust {scale?.EngineMaxThrustKn}, nodes {string.Join("; ", scale?.AttachNodePositions?.Select(kv => kv.Key + "=" + kv.Value) ?? Array.Empty<string>())}");
            foreach (var m in scale?.GeneratedMeshes ?? Array.Empty<ExternalPartMesh>())
            {
                var xs = Enumerable.Range(0, m.Positions.Length / 3).Select(i => (m.Positions[i * 3], m.Positions[i * 3 + 1], m.Positions[i * 3 + 2])).ToList();
                _out.WriteLine($"mesh {m.Name}: {xs.Count} vertices; y {xs.Min(v => v.Item2)}..{xs.Max(v => v.Item2)}; x {xs.Min(v => v.Item1)}..{xs.Max(v => v.Item1)}; nan {xs.Any(v => float.IsNaN(v.Item1 + v.Item2 + v.Item3))}");
            }
            var fields = ExternalModules.EditorFields(def, null);
            foreach (var f in fields)
                _out.WriteLine($"field {f.Id} = {f.Value} [{f.Min}..{f.Max}] {f.Label}");
            Assert.All(fields, f => Assert.True(double.IsFinite(f.Min) && double.IsFinite(f.Max), f.Id + " has an unbounded range"));
            var thrust = fields.Single(f => f.Id.EndsWith(":f:thrust", StringComparison.Ordinal));
            var burn = fields.Single(f => f.Id.EndsWith(":f:burnTimeME", StringComparison.Ordinal));
            Assert.True(double.IsFinite(burn.Value) && burn.Value > 1, "the default burn time is " + burn.Value);
            foreach (var t in new[] { thrust.Min, thrust.Min + (thrust.Max - thrust.Min) * 0.5, thrust.Max })
            {
                var kept = ExternalModules.SetEditorField(def, null, thrust.Id, t, out var error);
                Assert.Null(error);
                var after = ExternalModules.PartScale(def, kept);
                var edited = ExternalModules.EditorFields(def, kept);
                var thrustNow = edited.Single(f => f.Id == thrust.Id).Value;
                var burnNow = edited.Single(f => f.Id == burn.Id).Value;
                _out.WriteLine($"thrust set {t}: field {thrustNow}, engine {after?.EngineMaxThrustKn}, burn time {burnNow}");
                Assert.True(double.IsFinite(thrustNow) && Math.Abs(thrustNow - t) < 1.0, $"thrust field {thrustNow} after setting {t}");
                Assert.True(after is { EngineMaxThrustKn: { } kn } && double.IsFinite(kn) && kn > 0, "engine thrust " + after?.EngineMaxThrustKn);
                Assert.True(double.IsFinite(burnNow) && burnNow > 0, "burn time " + burnNow);
            }
            // The bell is a model object, not a generated mesh: the editor keeps it (it only replaces the meshes the module generates).
            Assert.DoesNotContain(scale!.GeneratedMeshes!, m => m.Name.Contains("Bell", StringComparison.Ordinal));
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// Plan 2113: changing the procedural SRB's length (or diameter) keeps its bell: the part scale reports the pose of the bell model the mod moved, at the
    /// bottom of the new length, with a finite scale.
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Procedural_srb_keeps_its_bell_at_the_bottom_when_the_length_or_diameter_changes()
    {
        var root = Path.GetFullPath(ModRoot()!);
        var provider = new NativeModuleProvider(root, Folders, root);
        provider.Log = (kind, text) => _out.WriteLine($"  [{kind}] {(text.Length > 300 ? text[..300] : text)}");
        ExternalModules.Provider = provider;
        try
        {
            provider.EnterScene(ExternalScene.Editor);
            var catalogue = BootstrapData.Fresh(ModRoot()!, parallel: false).Parts.Value!;
            var def = catalogue.ByName["proceduralTankSRB"];
            var fields = ExternalModules.EditorFields(def, null);
            string Id(string suffix) => fields.Single(f => f.Id.EndsWith(":f:" + suffix, StringComparison.Ordinal)).Id;
            // The bell stands at the bottom of the tank the module built (the lowest vertex of its generated meshes), on the config's own place at the default size.
            ExternalModelObject Bell(IReadOnlyList<Periapsis.Data.Config.ConfigNode>? kept)
            {
                var scale = ExternalModules.PartScale(def, kept);
                var objects = scale?.ModelObjects;
                Assert.NotNull(objects);
                var bell = objects!.Single(o => o.Name == "SRBBell");
                var bottom = scale!.GeneratedMeshes!.SelectMany(m => Enumerable.Range(0, m.Positions.Length / 3).Select(i => m.Positions[i * 3 + 1])).Min();
                _out.WriteLine($"bell at ({bell.X}, {bell.Y}, {bell.Z}), active {bell.Active}, tank bottom {bottom}; low {objects!.Single(o => o.Name == "LowRatioBell").Active}, high {objects!.Single(o => o.Name == "HighRatioBell").Active}");
                Assert.True(float.IsFinite(bell.X + bell.Y + bell.Z));
                Assert.True(bell.Active);
                Assert.InRange(bell.Y, bottom - 0.03f, bottom + 0.03f); // the mod itself leaves the default bell 0.025 m above the tank's bottom
                return bell;
            }
            Bell(null);
            foreach (var metres in new[] { 4.0, 1.0, 6.0 })
            {
                var kept = ExternalModules.SetEditorField(def, null, Id("length"), metres, out var error);
                Assert.Null(error);
                Assert.InRange(Bell(kept).Y, -metres / 2 - 0.03, -metres / 2 + 0.03); // the bell follows the tank's bottom
                // A diameter change keeps the bell at the bottom and on.
                var wider = ExternalModules.SetEditorField(def, kept, Id("diameter"), 2.0, out error);
                Assert.Null(error);
                Bell(wider);
                // The other bell model: still a bell at the bottom, the first one switched off.
                var other = ExternalModules.SetEditorField(def, kept, Id("selectedBellName"), 1, out error);
                Assert.Null(error);
                Bell(other);
                var objects = ExternalModules.PartScale(def, other)!.ModelObjects!;
                Assert.True(objects.Single(o => o.Name == "HighRatioBell").Active);
                Assert.False(objects.Single(o => o.Name == "LowRatioBell").Active);
                // A thrust change keeps the bell.
                var thrust = ExternalModules.SetEditorField(def, kept, Id("thrust"), 200, out error);
                Assert.Null(error);
                Bell(thrust);
            }
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    private static float LimitOf(NativePartHost host, string field)
    {
        var module = host.Modules.Single(m => m.Module.GetType().Name == "ProceduralPart").Module;
        var f = module.GetType().GetField(field, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        return (float)f.GetValue(module)!;
    }

    /// <summary>
    /// Plan 2110: a sandbox game applies every part upgrade (the mod asks for them in sandbox), so the decoupler's diameter limit is the largest the config
    /// names (unlimited), not the base 1.75 m, and the battery's are its largest (1.75 m, 0.64 m3 at most; the config's unlimited upgrades follow).
    /// </summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void In_sandbox_the_size_limits_are_the_configs_largest()
    {
        var started = StartOnPad(new[] { "proceduralStackDecoupler", "proceduralBattery" });
        var decoupler = started.Hosts.Single(h => h.Part == "proceduralStackDecoupler").Host;
        var battery = started.Hosts.Single(h => h.Part == "proceduralBattery").Host;
        foreach (var f in new[] { "diameterMin", "diameterMax", "lengthMin", "lengthMax", "volumeMax" })
            _out.WriteLine($"decoupler {f} = {LimitOf(decoupler, f)}; battery {f} = {LimitOf(battery, f)}");
        Assert.True(LimitOf(decoupler, "diameterMax") > 4.5f);
        Assert.True(LimitOf(decoupler, "diameterMin") < 0.02f);
        Assert.True(LimitOf(battery, "diameterMax") > 1.75f - 1e-4f);
        Assert.True(LimitOf(battery, "volumeMax") > 0.64f - 1e-4f);
    }

    /// <summary>Plan 2110: in a career only the researched tech's upgrades apply: with nothing researched the decoupler keeps its base 1.75 m.</summary>
    [ModFact("ProceduralParts", "ROUtils", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void In_a_career_only_the_researched_upgrades_apply()
    {
        var mode = HighLogic.CurrentGame.Mode;
        try
        {
            HighLogic.CurrentGame.Mode = global::Game.Modes.CAREER;
            ResearchAndDevelopment.PeriapsisSetResearched(new[] { "start" });
            var started = StartOnPad(new[] { "proceduralStackDecoupler" });
            var limit = LimitOf(started.Hosts.Single().Host, "diameterMax");
            _out.WriteLine("career decoupler diameterMax = " + limit);
            Assert.InRange(limit, 1.7499f, 1.7501f);
        }
        finally
        {
            HighLogic.CurrentGame.Mode = mode;
            ResearchAndDevelopment.PeriapsisSetResearched(null);
        }
    }

    /// <summary>Plan 1771: the three probe parts started on the pad with the mods' DLLs (shared by the tests).</summary>
    private (List<(string Part, NativePartHost Host)> Hosts, List<string> Exceptions) StartOnPad(string[]? only = null)
    {
        var root = ModRoot()!;
        var gameData = Path.Combine(root, "GameData");
        var loader = NativeModLoader.Load(gameData, Folders);
        var data = BootstrapData.Fresh(root, parallel: false);
        var world = new NativeWorld(null, null, ConfigDatabase.ForInstall(root));
        var exceptions = new List<string>();
        world.Runtime.LogSink = (kind, text) =>
        {
            if (kind == Periapsis.ModHost.Native.Engine.LogKind.Exception)
            {
                exceptions.Add(text);
                var first = text.Split('\n')[0];
                var frames = text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("at ", StringComparison.Ordinal) && !l.StartsWith("at System.", StringComparison.Ordinal)
                    && !l.Contains("NativeWorld.cs", StringComparison.Ordinal)).Take(4).Select(l => l.Replace("in /home/runner/work/ProceduralParts/ProceduralParts/Source/", "in "));
                _out.WriteLine("  [exception] " + first.Trim() + " @ " + string.Join(" < ", frames));
            }
        };
        world.Mirror(new VesselView("Home", true, 70000, Vessel.Situations.PRELAUNCH, 70, 0, 0, "LaunchPad", ""));
        var once = new HashSet<Type>();
        loader.StartAddons(KSPAddon.Startup.Instantly, once);
        loader.StartAddons(KSPAddon.Startup.MainMenu, once);
        world.Tick(0.02);

        var hosts = new List<(string Part, NativePartHost Host)>();
        uint id = 500;
        foreach (var name in only ?? Parts)
        {
            if (!data.Parts.Value!.ByName.TryGetValue(name, out var definition))
            {
                _out.WriteLine("part not in the catalogue: " + name);
                continue;
            }
            hosts.Add((name, NativePartHost.Create(world, definition, n => loader.Resolve(n, force: true), id++, new List<(string, double)>(), PartModule.StartState.PreLaunch,
                modelRoots: ModelRootsOf(definition, gameData))));
        }
        for (var i = 0; i < 50; i++)
            world.Tick(0.02);
        return (hosts, exceptions);
    }

    /// <summary>Writes a module's fields and properties with their values (the simple types, vectors and meshes), for the report.</summary>
    private static void DumpMembers(object module, ITestOutputHelper o)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var members = module.GetType().GetFields(flags).Cast<System.Reflection.MemberInfo>().Concat(module.GetType().GetProperties(flags));
        foreach (var member in members)
        {
            object? value;
            try
            {
                value = member is System.Reflection.FieldInfo f ? f.GetValue(module) : ((System.Reflection.PropertyInfo)member).GetValue(module);
            }
            catch (Exception)
            {
                continue;
            }
            switch (value)
            {
                case null:
                case GameObject or Transform or Component:
                    break;
                case Mesh mesh:
                    o.WriteLine($"  {member.Name} = mesh, {mesh.vertexCount} vertices, {mesh.triangles.Length} triangle indices");
                    break;
                case System.Array array:
                    o.WriteLine($"  {member.Name} = {array.GetType().GetElementType()!.Name}[{array.Length}]");
                    break;
                case string or bool or int or float or double or Vector3 or System.Enum:
                    o.WriteLine($"  {member.Name} = {value}");
                    break;
            }
        }
    }

    /// <summary>The part's model roots as the provider reads them (its MODEL nodes' .mu files under <paramref name="gameData"/>).</summary>
    private static List<ObjectNode> ModelRootsOf(PartDefinition definition, string gameData)
    {
        var list = new List<ObjectNode>();
        foreach (var model in definition.SourceNode.Nodes.Where(n => n.Name == "MODEL"))
            foreach (var url in model.GetValues("model"))
            {
                var path = Path.Combine(gameData, url.Replace('/', Path.DirectorySeparatorChar) + ".mu");
                if (File.Exists(path) && ModelExtractCache.ExtractFile(path).RootObject is { } root)
                    list.Add(root);
            }
        return list;
    }

    /// <summary>Writes a transform's child names, depth first (a probe of the part's hierarchy).</summary>
    private static void DumpTree(Transform t, int depth, ITestOutputHelper o)
    {
        if (depth > 4)
            return;
        o.WriteLine(new string(' ', depth * 2) + "- " + t.name);
        for (var i = 0; i < t.childCount; i++)
            DumpTree(t.GetChild(i), depth + 1, o);
    }
}
