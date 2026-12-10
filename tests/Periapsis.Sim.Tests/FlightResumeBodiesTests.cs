// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2223: a save resume gives the mod host the bodies before its first part-scale probe makes its world. A world made with no bodies
/// hangs in the mods' start (the home body has no orbit parent), so the order is what this test fixes.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public class FlightResumeBodiesTests : IDisposable
{
    private static readonly BodyRecord Body = new(2, 1e14, 3.5316e12, null, 600_000);
    private const double SavedUt = 54321.5;
    private const string PodText = "PART\n{\nname = pod\nmass = 1\nMODULE\n{\nname = ModuleScaled\n}\n}\n";

    public void Dispose() => ExternalModules.Provider = null;

    [Fact]
    public void A_resume_gives_the_bodies_to_the_mod_host_before_its_first_part_scale()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false);
        var kept = new List<ConfigNode> { new("MODULE", new ConfigElement[] { new ConfigPair("name", "ModuleScaled") }) };
        var parts = new[]
        {
            new CraftAssemblyPart("pod_1", "pod", new Pose(Vec3.Zero, Quat.Identity), 1.0, ParentInstanceId: null, KeptModules: kept),
        };
        var world = new SimWorld(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        world.AddVessel(new RailsVessel(2, new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, SavedUt, 2), SavedUt, "Alpha"),
            partNames: new List<string> { "pod" }, assemblyParts: parts);
        world.SetUniversalTime(SavedUt);
        var save = world.ToFlightSaveText();

        var provider = new OrderProvider();
        ExternalModules.Provider = provider;
        FlightResume.Apply(session, save, PartCatalogue.FromText(PodText));

        var scaled = provider.Calls.IndexOf("partScale");
        var given = provider.Calls.FindIndex(c => c.StartsWith("bodies:", StringComparison.Ordinal));
        Assert.True(scaled >= 0, "the saved part's module must reach the mod host's part-scale probe (the fixture steps nothing otherwise)");
        Assert.True(given >= 0, "the resume must give the bodies to the mod host");
        Assert.True(given < scaled, $"bodies must come before the first part-scale probe: {string.Join(", ", provider.Calls)}");
    }

    private sealed class OrderProvider : IExternalModuleProvider
    {
        public List<string> Calls { get; } = new();

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public void SupplySceneBodies(IReadOnlyList<ExternalBody> bodies) => Calls.Add("bodies:" + bodies.Count);

        public ExternalPartScale? PartScale(Periapsis.Data.Parts.PartDefinition definition, IReadOnlyList<ConfigNode>? craftModules)
        {
            Calls.Add("partScale");
            return new ExternalPartScale(2.0, 0.0, new Dictionary<string, double>());
        }
    }
}
