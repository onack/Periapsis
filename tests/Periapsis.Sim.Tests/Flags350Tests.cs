// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Newtonsoft.Json;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 350 (docs/31): the agency flag, the craft flag and the part flag survive their files. Expected values are the keys the original files use
/// (<c>flag</c> in a save header and on a part, <c>missionFlag</c> in a craft header), written here by hand, not taken from the code under test.
/// </summary>
public class Flags350Tests
{
    private static SimWorld MakeWorld()
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        return new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
    }

    private static RailsVessel MakeRails(string name) =>
        new(2, new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, name);

    private static SimWorld Reload(SimWorld world)
    {
        var bodies = new[] { new BodyRecord(2, 1e14, 3.5316e12, null, 600_000) };
        return SimWorld.FromFlightSave(world.ToFlightSaveText(), bodies, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
    }

    [Fact]
    public void GameInfo_FlagDefaultsAndRoundTrips()
    {
        Assert.Equal("Squad/Flags/default", new GameInfo("g", "Sandbox").Flag);
        // A game.json written before the field existed reads the default.
        var old = JsonConvert.DeserializeObject<GameInfo>("{\"name\":\"Old\",\"version\":3,\"mode\":\"Sandbox\"}")!;
        Assert.Equal("Squad/Flags/default", old.Flag);
        var info = new GameInfo("g", "Sandbox") { Flag = "Squad/Flags/rings" };
        var json = JsonConvert.SerializeObject(info);
        Assert.Equal("Squad/Flags/rings", JsonConvert.DeserializeObject<GameInfo>(json)!.Flag);
        // The key is the original name.
        Assert.Contains("\"flag\":\"Squad/Flags/rings\"", json);
    }

    [Fact]
    public void GameFolder_WritesAndReadsTheFlag()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-flag-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Flagged");
            Assert.Equal("Squad/Flags/default", folder.ReadFlag(slug));
            Assert.True(folder.WriteFlag(slug, "User/mine"));
            Assert.Equal("User/mine", folder.ReadFlag(slug));
            Assert.False(folder.WriteFlag("no-such-game", "x"));
            Assert.Equal("Squad/Flags/default", folder.ReadFlag("no-such-game"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void UserFlagsFolder_IsBesideTheSavesRoot()
    {
        var root = Path.Combine(TestTemp.Root, "somewhere", "Saves");
        Assert.Equal(Path.Combine(TestTemp.Root, "somewhere", "Flags"), SavesLocation.UserFlagsFolder(root));
        Assert.Equal(Path.Combine(TestTemp.Root, "somewhere", "Flags"), SavesLocation.UserFlagsFolder(root + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void SaveText_CarriesTheAgencyFlagAsTheOriginalFlagKey()
    {
        var world = MakeWorld();
        world.AddVessel(MakeRails("V"), partNames: new[] { "pod" });
        world.AgencyFlag = "Squad/Flags/rings";
        var text = world.ToFlightSaveText();
        // File scope, key `flag`, value the url (docs/01 section 12.4: the GAME header key).
        Assert.Contains("flag = Squad/Flags/rings", text);
        Assert.Equal("Squad/Flags/rings", Reload(world).AgencyFlag);
        world.AgencyFlag = null;
        Assert.Null(Reload(world).AgencyFlag);
        // A stock game header's flag key is read too.
        const string stockText = "GAME\n{\n\tflag = Squad/Flags/stripes\n\tFLIGHTSTATE\n\t{\n\t\tUT = 0\n\t}\n}\n";
        var bodies = new[] { new BodyRecord(2, 1e14, 3.5316e12, null, 600_000) };
        var stock = SimWorld.FromFlightSave(stockText, bodies, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        Assert.Equal("Squad/Flags/stripes", stock.AgencyFlag);
    }

    [Fact]
    public void PartFlagAndPlaque_SurviveASave()
    {
        var world = MakeWorld();
        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "mk1pod", new Pose(Vec3.Zero, Quat.Identity), 1.0, Flag: "Squad/Flags/kerbal2"),
            new CraftAssemblyPart("tank_1", "tank", new Pose(new Vec3(0, -1, 0), Quat.Identity), 1.0, ParentInstanceId: "pod_1"),
        };
        world.AddVessel(MakeRails("Flagged"), partNames: new[] { "mk1pod", "tank" }, assemblyParts: parts);
        var planted = new[] { new CraftAssemblyPart("flag_1", "flag", new Pose(Vec3.Zero, Quat.Identity), 10.0, Flag: "User/mine") };
        world.AddVessel(new WorldVessel(MakeRails("Plant"), Inventory: null, PartNames: new[] { "flag" }, AssemblyParts: planted, Kind: VesselKind.Flag, PlaqueText: "Here we stood"));
        var loaded = Reload(world);
        Assert.Equal("Squad/Flags/kerbal2", loaded.Vessels[0].AssemblyParts![0].Flag);
        Assert.Null(loaded.Vessels[0].AssemblyParts![1].Flag);
        Assert.Equal("User/mine", loaded.Vessels[1].AssemblyParts![0].Flag);
        Assert.Equal("Here we stood", loaded.Vessels[1].PlaqueText);
        Assert.Null(loaded.Vessels[0].PlaqueText);
    }

    private static CraftDocument Craft(string missionFlagLine, string partFlagLine = "") => CraftDocument.Parse(
        "ship = T\nversion = x\ntype = VAB\n" + missionFlagLine + "\n"
        + "PART\n{\n\tpart = a_1\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = b_2\n" + partFlagLine + "}\n"
        + "PART\n{\n\tpart = b_2\n\tpos = 0,-1,0\n\trot = 0,0,0,1\n}\n");

    [Fact]
    public void Craft_MissionFlagReachesEveryPart_AndAPartKeyOverridesIt()
    {
        var plain = CraftAssembly.Build(Craft("missionFlag = Squad/Flags/rings"));
        Assert.All(plain.Parts, p => Assert.Equal("Squad/Flags/rings", p.Flag));
        var overridden = CraftAssembly.Build(Craft("missionFlag = Squad/Flags/rings", "\tflag = Squad/Flags/stripes\n"));
        Assert.Equal("Squad/Flags/stripes", overridden.Parts[0].Flag);
        Assert.Equal("Squad/Flags/rings", overridden.Parts[1].Flag);
        // An empty or missing missionFlag leaves the part with no flag of its own (the agency flag is drawn).
        Assert.All(CraftAssembly.Build(Craft("missionFlag = ")).Parts, p => Assert.Null(p.Flag));
        Assert.All(CraftAssembly.Build(Craft("")).Parts, p => Assert.Null(p.Flag));
    }

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(
        "PART\n{\n\tname = structuralPart\n\tmass = 0.05\n\ttitle = S\n}\n");

    [Fact]
    public void EditorDraft_MissionFlagIsWrittenAndLoadedBack()
    {
        var catalogue = Catalogue();
        var draft = new EditorAssemblyDraft { MissionFlag = "Squad/Flags/trees" };
        draft.PlaceRoot("structuralPart", massTonnes: 1.0);
        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Flagged");
        Assert.Equal("Squad/Flags/trees", doc.GetHeader("missionFlag"));
        Assert.Equal("Squad/Flags/trees", doc.MissionFlag);
        var load = EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(doc.ToConfigString()), catalogue);
        var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(load);
        Assert.Equal("Squad/Flags/trees", success.Draft.MissionFlag);
        Assert.Equal("Squad/Flags/trees", draft.CopyConnectedToRoot().MissionFlag);
        // No flag set: the header stays empty, as the writer always wrote it.
        var none = new EditorAssemblyDraft();
        none.PlaceRoot("structuralPart", massTonnes: 1.0);
        var noneDoc = EditorAssemblyDraftCraftWriter.Write(none, catalogue, "N");
        Assert.Equal("", noneDoc.GetHeader("missionFlag"));
        Assert.Null(noneDoc.MissionFlag);
    }

    [Fact]
    public void FlagSiteData_ReadsTheDeployDelayAndTheClothObjectOfThePlantedFlagPart()
    {
        var catalogue = PartCatalogue.FromText(
            "PART\n{\n\tname = flag\n\tmass = 0.01\n\tMODULE\n\t{\n\t\t__OVERLOAD = True\n\t\tname = FlagSite\n\t\tdeployVisibilityDelay = 1.5\n\t}\n"
            + "\tMODULE\n\t{\n\t\tname = FlagDecal\n\t\ttextureQuadName = mesh_flag\n\t}\n}\n"
            + "PART\n{\n\tname = other\n\tmass = 1\n}\n");
        var site = FlagSiteData.Read(catalogue);
        Assert.NotNull(site);
        Assert.Equal(1.5, site!.DeployVisibilityDelaySeconds, 9);
        Assert.Equal(new[] { "mesh_flag" }, site.ClothObjectNames);
        Assert.True(catalogue.TryGet("other", out var other));
        var plain = FlagSiteData.ReadPart(other!);
        Assert.Equal(0.0, plain.DeployVisibilityDelaySeconds, 9);
        Assert.Empty(plain.ClothObjectNames);
        Assert.Null(FlagSiteData.Read(PartCatalogue.FromText("PART\n{\n\tname = other\n\tmass = 1\n}\n")));
        // The decal module's quad names: the FlagDecal modules of a part, and no quads for a part without one.
        var decals = PartCatalogue.FromText(
            "PART\n{\n\tname = withDecal\n\tmass = 1\n\tMODULE\n\t{\n\t\tname = FlagDecal\n\t\ttextureQuadName = flagTransform\n\t}\n"
            + "\tMODULE\n\t{\n\t\tname = FlagDecal\n\t\ttextureQuadName = flagTransform\n\t}\n"
            + "\tMODULE\n\t{\n\t\tname = FlagDecal\n\t\ttextureQuadName = FLAG02\n\t}\n}\n"
            + "PART\n{\n\tname = plain\n\tmass = 1\n\tMODULE\n\t{\n\t\tname = ModuleLight\n\t}\n}\n");
        Assert.True(decals.TryGet("withDecal", out var with));
        Assert.True(decals.TryGet("plain", out var plainDecal));
        Assert.Equal(new[] { "flagTransform", "FLAG02" }, FlagDecalData.ReadPart(with!)!.QuadNames);
        Assert.Null(FlagDecalData.ReadPart(plainDecal!));
    }

    private const string DecalPartText =
        "PART\n{\n\tname = decalPod\n\tmass = 1\n\ttitle = Decal Pod\n\tMODULE\n\t{\n\t\tname = FlagDecal\n\t\ttextureQuadName = flagTransform\n\t}\n}\n";

    private static CraftDocument DecalCraft(string moduleBody) => CraftDocument.Parse(
        "ship = T\nversion = x\ntype = VAB\nmissionFlag = Squad/Flags/rings\n"
        + "PART\n{\n\tpart = decalPod_1\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tMODULE\n\t{\n\t\tname = FlagDecal\n" + moduleBody + "\t}\n}\n");

    [Fact]
    public void DecalSwitches_ReachTheAssembly_ThenASave_ThenTheRender()
    {
        var hidden = CraftAssembly.Build(DecalCraft("\t\tflagDisplayed = False\n\t\tisMirrored = True\n")).Parts[0];
        Assert.False(hidden.FlagShown);
        Assert.True(hidden.FlagMirrored);
        var plain = CraftAssembly.Build(DecalCraft("\t\tflagDisplayed = True\n\t\tisMirrored = False\n")).Parts[0];
        Assert.Null(plain.FlagShown);
        Assert.Null(plain.FlagMirrored);

        var world = MakeWorld();
        world.AddVessel(MakeRails("Decal"), partNames: new[] { "decalPod" }, assemblyParts: new[] { hidden });
        var loaded = Reload(world).Vessels[0].AssemblyParts![0];
        Assert.False(loaded.FlagShown);
        Assert.True(loaded.FlagMirrored);
        Assert.Equal("Squad/Flags/rings", loaded.Flag);
    }

    [Fact]
    public void EditorDecalSwitches_RoundTripThroughTheCraftFile()
    {
        var catalogue = PartCatalogue.FromText(DecalPartText);
        var loadResult = EditorAssemblyDraftCraftLoader.Load(DecalCraft("\t\tflagDisplayed = False\n\t\tisMirrored = True\n"), catalogue);
        var draft = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(loadResult).Draft;
        var entry = draft.Entries[0];
        Assert.False(entry.LaunchSettings!.Value.FlagShown);
        Assert.True(entry.LaunchSettings.Value.FlagMirrored);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Decals");
        var module = doc.Parts[0].ChildNodes.Single(n => n.Name == "MODULE");
        Assert.Equal("FlagDecal", module.GetValues("name")[0]);
        Assert.Equal("False", module.GetValues("flagDisplayed")[0]);
        Assert.Equal("True", module.GetValues("isMirrored")[0]);

        // A decal part with the default switches saves the defaults, as the reference's craft files do.
        var plain = new EditorAssemblyDraft();
        plain.PlaceRoot("decalPod", massTonnes: 1.0);
        var plainModule = EditorAssemblyDraftCraftWriter.Write(plain, catalogue, "Plain").Parts[0].ChildNodes.Single(n => n.Name == "MODULE");
        Assert.Equal("True", plainModule.GetValues("flagDisplayed")[0]);
        Assert.Equal("False", plainModule.GetValues("isMirrored")[0]);
    }

    [Fact]
    public void EditorPartWindow_OffersTheDecalSwitchesOfADecalPartOnly()
    {
        var catalogue = PartCatalogue.FromText(DecalPartText + "PART\n{\n\tname = plainPod\n\tmass = 1\n\ttitle = Plain\n}\n");
        Assert.True(catalogue.TryGet("decalPod", out var decalPod));
        Assert.True(catalogue.TryGet("plainPod", out var plainPod));
        var draft = new EditorAssemblyDraft();
        var id = draft.PlaceRoot("decalPod", massTonnes: 1.0);
        var rows = PartWindowModel.BuildEditor(draft, id, decalPod!, "Decal").Actions;
        Assert.Equal(new[] { "Flag: Shown", "Flag: Not mirrored" }, rows.Select(r => r.Label).ToArray());

        Assert.Null(PartWindowModel.ApplyEditor(draft, id, decalPod!, PartWindowModel.EditorActionFlagShown));
        Assert.Null(PartWindowModel.ApplyEditor(draft, id, decalPod!, PartWindowModel.EditorActionFlagMirrored));
        Assert.Equal(new[] { "Flag: Hidden", "Flag: Mirrored" }, PartWindowModel.BuildEditor(draft, id, decalPod!, "Decal").Actions.Select(r => r.Label).ToArray());
        Assert.False(draft.Entries[0].LaunchSettings!.Value.FlagShown);
        Assert.True(draft.Entries[0].LaunchSettings!.Value.FlagMirrored);
        // Toggling back stores no switches at all.
        PartWindowModel.ApplyEditor(draft, id, decalPod!, PartWindowModel.EditorActionFlagShown);
        PartWindowModel.ApplyEditor(draft, id, decalPod!, PartWindowModel.EditorActionFlagMirrored);
        Assert.True(draft.Entries[0].LaunchSettings!.Value.FlagShown ?? true);
        Assert.False(draft.Entries[0].LaunchSettings!.Value.FlagMirrored ?? false);

        var plainDraft = new EditorAssemblyDraft();
        var plainId = plainDraft.PlaceRoot("plainPod", massTonnes: 1.0);
        Assert.Empty(PartWindowModel.BuildEditor(plainDraft, plainId, plainPod!, "Plain").Actions);
        Assert.NotNull(PartWindowModel.ApplyEditor(plainDraft, plainId, plainPod!, PartWindowModel.EditorActionFlagShown));
    }
}
