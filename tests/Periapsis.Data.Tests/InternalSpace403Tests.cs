// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Interior;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 403: the internal space reader (docs/32). The hand-built cases need no install; the census reads the install's own Spaces, Props and crewed parts.</summary>
public class InternalSpace403Tests
{
    private readonly ITestOutputHelper _out;

    public InternalSpace403Tests(ITestOutputHelper o) => _out = o;

    private const string Hand = @"
INTERNAL
{
    name = hand
    MODEL
    {
        model = Squad/Spaces/hand/room
        texture = A, Squad/Spaces/shared/A.tga
        position = 0, 0, 0.182
    }
    MODEL
    {
        model = Squad/Spaces/OverlayMasks/HandMask
        rotation = -90, 0, 0
    }
    MODULE
    {
        name = InternalSeat
        seatTransformName = Seat1
        portraitCameraName = Cam
        allowCrewHelmet = false
        kerbalEyeOffset = 0, 0.02, 0
    }
    MODULE
    {
        name = InternalSeat
        seatTransformName = Seat2
    }
    MODULE
    {
        name = InternalCameraSwitch
        colliderTransformName = Trigger
        cameraTransformName = Eye
    }
    PROP
    {
        name = NavBall
        position = -0.0128,0.2204,-0.1631
        rotation = 0.6175281,0,0,0.7865489
        scale = 1.2,1.199999,1.199999
    }
}";

    private static InternalSpaceDefinition ParseHand()
    {
        var result = ConfigParser.Parse(Hand);
        Assert.True(result.Success);
        return InternalSpaceDefinition.FromNode(result.File!.Nodes.First(), "/x")!;
    }

    [Fact]
    public void A_space_reads_its_models_seats_cameras_and_props()
    {
        var space = ParseHand();
        Assert.Equal("hand", space.Name);
        Assert.Equal(2, space.Models.Count);
        Assert.Equal("Squad/Spaces/hand/room", space.Models[0].Model);
        Assert.Equal("Squad/Spaces/shared/A.tga", space.Models[0].Textures["A"]);
        Assert.Equal(0.182f, space.Models[0].Position[2], 1e-6f);
        Assert.False(space.Models[0].IsOverlay);
        Assert.True(space.Models[1].IsOverlay);
        Assert.Equal(-90f, space.Models[1].EulerDegrees[0], 1e-6f);
        Assert.Equal(2, space.Seats.Count);
        Assert.Equal("Seat1", space.Seats[0].SeatTransformName);
        Assert.False(space.Seats[0].AllowCrewHelmet);
        Assert.Equal(0.02f, space.Seats[0].EyeOffset[1], 1e-6f);
        Assert.True(space.Seats[1].AllowCrewHelmet);
        Assert.Single(space.CameraSwitches);
        Assert.Equal("Eye", space.CameraSwitches[0].CameraTransformName);
        var prop = Assert.Single(space.Props);
        Assert.Equal("NavBall", prop.Name);
        Assert.Equal(0.2204f, prop.Position[1], 1e-6f);
        Assert.Equal(0.7865489f, prop.Rotation[3], 1e-6f);
        Assert.Equal(1.2f, prop.Scale[0], 1e-6f);

        // A prop without a rotation or scale has the identity rotation and unit scale.
        var bare = ConfigParser.Parse(@"INTERNAL
{
 name = a
 PROP
 {
 name = p
 position = 1,2,3
 }
}
");
        var bareSpace = InternalSpaceDefinition.FromNode(bare.File!.Nodes.First(), "/x")!;
        Assert.Equal(new[] { 0f, 0f, 0f, 1f }, bareSpace.Props[0].Rotation);
        Assert.Equal(new[] { 1f, 1f, 1f }, bareSpace.Props[0].Scale);
    }

    [Fact]
    public void A_node_without_a_name_is_not_a_space()
    {
        var result = ConfigParser.Parse(@"INTERNAL
{
 MODEL
 {
 model = a/b
 }
}
");
        Assert.Null(InternalSpaceDefinition.FromNode(result.File!.Nodes.First(), "/x"));
    }

    private sealed record Census(int Crewed, int WithInternal, int SpacesFound, int ModelsParsed, int ModelsExpected, int SeatsFound, int SeatsExpected, int PropsResolved, int PropsExpected, List<string> Problems);

    private static Census TakeCensus(string root)
    {
        var gameData = Path.Combine(root, "GameData");
        var catalogue = InternalSpaceCatalogue.Load(gameData);
        var parts = new List<PartDefinition>();
        foreach (var dir in new[] { Path.Combine(gameData, "Squad", "Parts"), Path.Combine(gameData, "SquadExpansion", "MakingHistory", "Parts"), Path.Combine(gameData, "SquadExpansion", "Serenity", "Parts"), Path.Combine(gameData, "Squad", "zDeprecated", "Parts") })
        {
            if (Directory.Exists(dir))
                parts.AddRange(InstallCache.PartCatalogueFrom(dir).Item1.Parts);
        }
        var problems = new List<string>();
        int crewed = 0, withInternal = 0, spacesFound = 0, modelsParsed = 0, modelsExpected = 0, seatsFound = 0, seatsExpected = 0, propsResolved = 0, propsExpected = 0;
        foreach (var part in parts.GroupBy(p => p.Name).Select(g => g.First()))
        {
            if (PartCrewCapacity.Read(part) <= 0)
                continue;
            crewed++;
            var name = InternalSpaceCatalogue.InternalNameOf(part);
            if (name is null)
                continue;
            withInternal++;
            if (!catalogue.TryGetSpace(name, out var space))
            {
                problems.Add($"{part.Name}: no space '{name}'");
                continue;
            }
            spacesFound++;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (model, path) in InternalSpaceCatalogue.ModelFiles(space, gameData))
            {
                modelsExpected++;
                if (path is null)
                {
                    problems.Add($"{part.Name}: model '{model?.Model ?? "model.mu"}' missing");
                    continue;
                }
                try
                {
                    var extract = InstallCache.MuExtract(path);
                    modelsParsed++;
                    void Collect(ObjectNode n)
                    {
                        names.Add(n.Name);
                        foreach (var c in n.Children)
                            Collect(c);
                    }
                    if (extract.RootObject is { } rootObject)
                        Collect(rootObject);
                }
                catch (Exception ex)
                {
                    problems.Add($"{part.Name}: model '{model?.Model ?? "model.mu"}' failed: {ex.Message}");
                }
            }
            foreach (var seat in space.Seats)
            {
                seatsExpected++;
                if (names.Contains(seat.SeatTransformName))
                    seatsFound++;
                else
                    problems.Add($"{part.Name}: seat transform '{seat.SeatTransformName}' not in the space's models");
            }
            foreach (var placed in space.Props)
            {
                propsExpected++;
                if (catalogue.TryGetProp(placed.Name, out var prop) && prop.ResolveModelPath(gameData) is not null)
                    propsResolved++;
                else
                    problems.Add($"{part.Name}: prop '{placed.Name}' has no model");
            }
        }
        return new Census(crewed, withInternal, spacesFound, modelsParsed, modelsExpected, seatsFound, seatsExpected, propsResolved, propsExpected, problems);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_crewed_part_with_an_interior_resolves_its_space_models_seats_and_props()
    {
        var root = KspCorpus.InstallRootRequired;
        var c = TakeCensus(root);
        _out.WriteLine($"crewed parts {c.Crewed}; with an INTERNAL block {c.WithInternal}; space found {c.SpacesFound}; models parsed {c.ModelsParsed} of {c.ModelsExpected}; seat transforms found {c.SeatsFound} of {c.SeatsExpected}; props with a model {c.PropsResolved} of {c.PropsExpected}");
        foreach (var p in c.Problems)
            _out.WriteLine("PROBLEM " + p);
        Assert.Empty(c.Problems);
        Assert.Equal(c.WithInternal, c.SpacesFound);
        Assert.True(c.WithInternal >= 20, "the stock install has 24 crewed parts with an interior");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_install_has_its_spaces_and_props()
    {
        var root = KspCorpus.InstallRootRequired;
        var catalogue = InternalSpaceCatalogue.Load(Path.Combine(root, "GameData"));
        _out.WriteLine($"{catalogue.Spaces.Count} spaces, {catalogue.Props.Count} props, {catalogue.Errors.Count} errors");
        Assert.Empty(catalogue.Errors);
        Assert.True(catalogue.TryGetSpace("mk1pod_IVA", out var pod));
        Assert.Single(pod.Seats);
        Assert.Equal("pilotSeat_01", pod.Seats[0].SeatTransformName);
        Assert.True(catalogue.TryGetSpace("Mk1-3", out var mk13));
        Assert.Equal(3, mk13.Seats.Count);
        Assert.True(catalogue.TryGetSpace("mk1CockpitInternal", out var cockpit));
        Assert.Equal("Seat1", cockpit.Seats[0].SeatTransformName);
        Assert.Equal(2, cockpit.Models.Count(m => m.IsOverlay));
    }

    private static void Visit(ObjectNode node, ObjectNode? parent, Action<ObjectNode, ObjectNode?> visit)
    {
        visit(node, parent);
        foreach (var child in node.Children)
            Visit(child, node, visit);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_camera_object_is_closed_by_its_own_marker_so_its_siblings_are_not_its_children()
    {
        var root = KspCorpus.InstallRootRequired;
        // The camera chunk (tag 30) is 45 bytes; the 4 bytes after it are the object's own close marker. Read as one 49-byte chunk the marker was swallowed and every later
        // sibling hung under the camera (the Mk1-3's third seat landed outside the pod, the large lab's six cameras were a chain six deep).
        var mk13 = InstallCache.MuExtract(Path.Combine(root, "GameData", "Squad", "Spaces", "Mk1-3", "model.mu"));
        var parents = new Dictionary<string, string?>(StringComparer.Ordinal);
        Visit(mk13.RootObject!, null, (n, p) => parents[n.Name] = p?.Name);
        Assert.Equal(parents["pilotCamera_01"], parents["pilotCamera_02"]);
        Assert.Equal(parents["pilotCamera_01"], parents["pilotCamera_03"]);
        Assert.Equal(parents["pilotSeat_01"], parents["pilotSeat_02"]);
        Assert.Equal(parents["pilotSeat_01"], parents["pilotSeat_03"]);

        int files = 0, cameras = 0, nested = 0;
        foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories))
        {
            var model = InstallCache.MuExtract(path);
            if (model.RootObject is not { } rootObject)
                continue;
            var any = false;
            Visit(rootObject, null, (n, p) =>
            {
                if (n.RawChunks.All(c => c.Tag != 30))
                    return;
                any = true;
                cameras++;
                if (p is not null && p.RawChunks.Any(c => c.Tag == 30))
                    nested++;
            });
            if (any)
                files++;
        }
        _out.WriteLine($"{cameras} camera objects in {files} model files; {nested} of them inside another camera object");
        Assert.True(cameras >= 40);
        Assert.Equal(0, nested);
    }
}
