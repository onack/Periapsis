// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Craft;
using SimWorld = Periapsis.Sim.World.World;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 471: a person seated in a part weighs the install's <c>kerbalCrewMass</c> and the part carries it; the editor's readouts weigh the crew it would launch with.</summary>
public class CrewMass471Tests
{
    private readonly ITestOutputHelper _out;
    public CrewMass471Tests(ITestOutputHelper o) => _out = o;

    private static DemoFreePlaySession Fly(string root, string craft)
    {
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root),
            CraftPath = Path.Combine(root, "Ships", craft),
            RequestRunway = false,
            SpawnOnPad = true,
        });
        var s = result.Session;
        for (var i = 0; i < 25; i++) s.Step(0.02);
        return s;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_seated_person_adds_the_mass_to_the_vessel_its_part_and_the_centre_of_mass()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var s = Fly(root, Path.Combine("VAB", "Kerbal X.craft"));
        var people = s.PrimaryCrew.Values.Sum(n => n.Count);
        Assert.True(people > 0, "the default fill seats the roster in the Kerbal X's pod");
        var unit = s.CrewMemberMassKg;
        Assert.Equal(45.0, unit, 6);

        var parts = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!;
        // Plan 475: every seat takes perSeatReduction (45 kg) off the config mass and each person adds kerbalCrewMass back, so a full part weighs its config mass.
        var seats = parts.Sum(p => s.CrewCapacityOf(p.PartName));
        Assert.Equal((people - seats) * unit, parts.Sum(p => p.CrewMassKg), 6);
        var withCrew = s.PrimaryInventory!.TotalMassKg;
        var comWith = Com(parts);
        var seat = parts.Single(p => s.CrewCapacityOf(p.PartName) > 0);
        _out.WriteLine($"Kerbal X: {people} of {seats} seats filled, mass {withCrew:F1} kg, seat part {seat.PartName} {seat.MassKg:F1} kg ({seat.CrewMassKg:F1} kg against its config)");

        // Everybody leaves: the vessel, the seat part and the inventory lose exactly their mass.
        s.World.SetCrew(DemoFreePlaySession.PrimaryVesselIndex, null);
        Assert.True(s.RefreshLiveMass());
        Assert.Equal(withCrew - people * unit, s.PrimaryInventory!.TotalMassKg, 6);
        var partsAfter = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!;
        Assert.Equal(-seats * unit, partsAfter.Sum(p => p.CrewMassKg), 6); // an empty seat still takes its reduction
        Assert.Equal(seat.MassKg!.Value - people * unit, partsAfter.Single(p => p.PartInstanceId == seat.PartInstanceId).MassKg!.Value, 6);
        var comAfter = Com(partsAfter);
        Assert.True((comAfter - comWith).Magnitude > 1e-5, "a person at the seat moves the centre of mass");

        // And they come back aboard.
        s.World.SetCrew(DemoFreePlaySession.PrimaryVesselIndex, s.PrimaryCrew.Count == 0 ? SeatedAgain(seat, people) : null);
        Assert.True(s.RefreshLiveMass());
        Assert.Equal(withCrew, s.PrimaryInventory!.TotalMassKg, 6);
    }

    private static Periapsis.Sim.Math.Vec3 Com(IReadOnlyList<CraftAssemblyPart> parts)
    {
        var sum = Periapsis.Sim.Math.Vec3.Zero;
        var mass = 0.0;
        foreach (var p in parts)
        {
            var m = p.MassKg ?? 0.0;
            sum += p.MassPoint * m;
            mass += m;
        }
        return sum / mass;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> SeatedAgain(CraftAssemblyPart seat, int people)
    {
        return new Dictionary<string, IReadOnlyList<string>> { [seat.PartInstanceId] = Enumerable.Range(0, people).Select(i => "Person " + i).ToList() };
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_saved_vessel_holds_the_mass_without_its_crew_and_a_load_weighs_them_again()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var s = Fly(root, Path.Combine("VAB", "Kerbal X.craft"));
        var people = s.PrimaryCrew.Values.Sum(n => n.Count);
        var live = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex];
        var crewKg = live.AssemblyParts!.Sum(p => p.CrewMassKg);
        var seats = live.AssemblyParts!.Sum(p => s.CrewCapacityOf(p.PartName));
        Assert.Equal((people - seats) * 45.0, crewKg, 6);

        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[0];
        _out.WriteLine($"live dry {live.Inventory!.DryMassKg:F1} kg, saved dry {loaded.Inventory!.DryMassKg:F1} kg, crew {crewKg:F1} kg");
        Assert.Equal(live.Inventory.DryMassKg - crewKg, loaded.Inventory.DryMassKg, 3);
        Assert.Equal(0.0, loaded.AssemblyParts!.Sum(p => p.CrewMassKg), 9);
        var seat = live.AssemblyParts!.Single(p => s.CrewCapacityOf(p.PartName) > 0);
        Assert.Equal(seat.MassKg!.Value - seat.CrewMassKg, loaded.AssemblyParts!.Single(p => p.PartInstanceId == seat.PartInstanceId).MassKg!.Value, 3);
        // The crew keys survive, so the first step after a load seats the weight again.
        Assert.Equal(people, loaded.Crew!.Values.Sum(n => n.Count));
    }

    [Fact]
    public void The_editor_weighs_the_crew_it_would_launch_with_and_the_delta_v_falls_with_it()
    {
        var cat = PartCatalogue.FromText(SyntheticPartsText);
        var draft = new EditorAssemblyDraft();
        var pod = draft.PlaceRoot("synthSeat", 0.8);
        draft.AddStage();
        var tank = draft.Attach(pod, Node("node_stack_bottom", -1), "synthTank", Node("node_stack_top", 1), childMassTonnes: 0.5);
        var engine = draft.Attach(tank, Node("node_stack_bottom", -1), "synthEngine", Node("node_stack_top", 1), childMassTonnes: 0.5);
        draft.AssignStage(engine, 0);
        var densities = new Dictionary<string, double> { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0 };
        var none = new HashSet<string>(StringComparer.Ordinal);

        var roster = CrewRoster.Default();
        var assignment = new EditorCrewAssignment(roster);
        var seated = assignment.OccupiedByEntryId(draft, name => name == "synthSeat" ? 2 : 0);
        Assert.Equal(2, seated[pod]);

        var bare = EditorStageAnalysis.TotalDeltaV(EditorStageAnalysis.Analyse(draft, cat.ByName, densities, 3.5316e12, 600000, none, null));
        var crewed = EditorStageAnalysis.TotalDeltaV(EditorStageAnalysis.Analyse(draft, cat.ByName, densities, 3.5316e12, 600000, none, null,
            crewMassKgByEntryId: seated.ToDictionary(kv => kv.Key, kv => kv.Value * 45.0)));
        _out.WriteLine($"editor dV bare {bare:F2} crewed (2 x 45 kg) {crewed:F2}");
        Assert.True(crewed < bare);

        // By hand: dry 0.8 + 0.5 + 0.5 = 1800 kg, 100 LF + 120 Ox at 5 kg = 1100 kg, the mix burns 120 Ox and 98.18 LF.
        var burned = (120 + 120 * 0.9 / 1.1) * 5.0;
        double Dv(double dry) => 345 * 9.80665 * System.Math.Log((dry + 1100) / (dry + 1100 - burned));
        Assert.Equal(Dv(1800), bare, 3);
        Assert.Equal(Dv(1800 + 90), crewed, 3);

        // A seat chosen empty weighs nothing.
        assignment.Choose(0, 0, 2, EditorCrewAssignment.Empty);
        assignment.Choose(0, 1, 2, EditorCrewAssignment.Empty);
        Assert.Empty(assignment.OccupiedByEntryId(draft, name => name == "synthSeat" ? 2 : 0));
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData("PT Series Munsplorer.craft")]
    [InlineData("Kerbal X.craft")]
    public void Stock_craft_total_delta_v_with_the_default_crew_against_without(string craftName)
    {
        var installRoot = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var gameData = Path.Combine(installRoot, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var decouplers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in catalogue.Parts)
            if (PartStagingEligibility.IsDecouplerOrClamp(def))
                decouplers.Add(def.JoinKey);
        var doc = CraftDocument.Parse(Periapsis.Data.Config.ConfigParser.ParseFile(Path.Combine(installRoot, "Ships", "VAB", craftName)).File!);
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, catalogue));

        var assignment = new EditorCrewAssignment(CrewRoster.Default());
        var seated = assignment.OccupiedByEntryId(load.Draft, name => catalogue.TryGet(name, out var d) ? PartCrewCapacity.Read(d) : 0);
        // Plan 475: each seat takes perSeatReduction (read from the install) off the config mass and each person adds kerbalCrewMass back.
        var cfg = PhysicsConfig.ParseFile(Path.Combine(installRoot, "Physics.cfg"));
        Assert.Equal(0.045, cfg.PerSeatReductionTonnes, 6);
        Assert.Equal(0.094, cfg.PerCommandSeatReductionTonnes, 6);
        var crew = new Dictionary<string, double>(StringComparer.Ordinal);
        var seats = 0;
        foreach (var entry in load.Draft.Entries)
        {
            var capacity = catalogue.TryGet(entry.PartName, out var d) ? PartCrewCapacity.Read(d) : 0;
            seats += capacity;
            var kg = (seated.GetValueOrDefault(entry.EntryId) * cfg.KerbalCrewMassTonnes - PartCrewCapacity.SeatReductionTonnes(d, cfg.PerSeatReductionTonnes)) * 1000.0;
            if (capacity > 0)
                crew[entry.EntryId] = kg;
        }
        var bare = EditorStageAnalysis.TotalDeltaV(EditorStageAnalysis.Analyse(load.Draft, catalogue.ByName, densities, 3.5316e12, 600000, decouplers, null));
        var crewed = EditorStageAnalysis.TotalDeltaV(EditorStageAnalysis.Analyse(load.Draft, catalogue.ByName, densities, 3.5316e12, 600000, decouplers, null, crewMassKgByEntryId: crew));
        _out.WriteLine($"{craftName}: {seated.Values.Sum()} of {seats} seats filled, editor total dV {bare:F1} at config mass, {crewed:F1} with the seat reduction and crew ({crewed - bare:F2} m/s)");
        if (seated.Values.Sum() == seats)
            Assert.Equal(bare, crewed, 3); // a full crew weighs the config mass
        else
            Assert.True(crewed >= bare - 1e-9);
        if (craftName.Contains("Munsplorer"))
            Assert.InRange(crewed, 6820.0, 6820.7); // the owner's reading in the original, 6,820 m/s
    }

    private static AttachmentNode Node(string key, double y)
    {
        Assert.True(AttachmentNode.TryParse(key, $"0,{y},0,0,{y},0", out var n));
        return n;
    }

    private const string SyntheticPartsText = """
        PART { name = synthSeat
          mass = 0.8
          CrewCapacity = 2 }
        PART { name = synthTank
          mass = 0.5
          RESOURCE { name = LiquidFuel
            amount = 100
            maxAmount = 100 }
          RESOURCE { name = Oxidizer
            amount = 120
            maxAmount = 120 } }
        PART { name = synthEngine
          mass = 0.5
          MODULE { name = ModuleEngines
            maxThrust = 60
            atmosphereCurve { key = 0 345
              key = 1 300 }
            PROPELLANT { name = LiquidFuel
              ratio = 0.9 }
            PROPELLANT { name = Oxidizer
              ratio = 1.1 } } }
        """;
}
