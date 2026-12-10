// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1959: a person outside is a vessel of one <c>kerbalEVA</c> part, and the external module provider is offered that part like a craft's part
/// (<c>EnsureExternalHosts</c> runs for the vessel), so a mod that adds a module to the kerbal (KIS's inventory) gets a stand-in part to run on.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class EvaStandInPartTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    private const string KerbalPart = "\nPART\n{\n    name = kerbalEVA\n    mass = 0.1\n}\n";

    private static void Run(Periapsis.Sim.Presentation.DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    [Fact]
    public void A_person_outside_is_given_to_the_provider_with_their_crew_record_state_and_a_position_that_follows_them()
    {
        var s = EvaSessionTests.CreatePodOnTheGround(extraParts: KerbalPart);
        var name = s.PrimaryCrew.Values.Single().Single();
        Assert.Null(s.GoEva(name));
        var provider = new RecordingProvider { Fake = true };
        ExternalModules.Provider = provider;
        Run(s, 0.5);

        var request = Assert.Single(provider.Requested, r => r.Definition.Name == "kerbalEVA");
        Assert.NotNull(request.Eva);
        Assert.Equal(name, request.Eva!.CrewName);
        Assert.Equal("Pilot", request.Eva.Trait); // the roster's role
        Assert.True(request.Eva.Fuel > 0);
        Assert.False(request.Eva.OnLadder);
        var view = provider.LastViews.Single(v => v.Eva is not null);
        Assert.True(view.Active);
        Assert.Equal(name, view.Eva!.CrewName);
        Assert.Equal("kerbalEVA", Assert.Single(view.Parts).PartName);
        // The stand-in vessel's position is the person's: the distance of the view's position from the body's centre is the sim person's.
        s.TryPrimaryPhys(out var phys, out _);
        var relative = view.BodyRelativePosition;
        var viewRadius = System.Math.Sqrt(relative.X * relative.X + relative.Y * relative.Y + relative.Z * relative.Z);
        Assert.InRange(viewRadius - phys.Position.Magnitude, -0.5, 0.5);
        // The person's part is offered to the provider as a kerbal part of the vessel (the install's kerbalEVA in the game).
        Assert.Contains(provider.Requested, r => r.Definition.Name == "kerbalEVA" && r.PartId.StartsWith("kerbalEVA_", StringComparison.Ordinal));
    }

    [Fact]
    public void A_person_who_boards_loses_the_stand_in_part_and_the_state_a_mod_kept_on_it_comes_out_with_them_the_next_time()
    {
        var s = EvaSessionTests.CreatePodOnTheGround(extraParts: KerbalPart);
        var name = s.PrimaryCrew.Values.Single().Single();
        var provider = new RecordingProvider { Fake = true };
        ExternalModules.Provider = provider;
        Assert.Null(s.GoEva(name));
        Run(s, 1.0);
        var first = Assert.Single(provider.Parts);
        Assert.Null(first.SavedState); // nothing kept yet: a fresh person
        first.State = "MODULE\n{\n\tname = ModuleKISInventory\n\tmarker = 7\n}\n";
        Run(s, 0.2); // the step saves the state into the person's vessel

        Assert.Null(s.Board());
        Run(s, 0.2);
        Assert.True(first.Disposed); // the person's stand-in part left with the person's vessel
        Assert.Single(s.Roster.Find(name)!.NodeOf("PERIAPSIS_EVA_MODULES")!.Pairs); // the state is on the roster entry while the person is aboard
        // ... and it survives the save's text form of the roster (the entry's own nodes are written and read back as they are).
        var written = Periapsis.Data.Config.ConfigWriter.WriteToString(new Periapsis.Data.Config.ConfigFile(new[] { Periapsis.Sim.Crew.CrewRosterConfig.Write(s.Roster) }));
        var reread = Periapsis.Sim.Crew.CrewRosterConfig.Read(Periapsis.Data.Config.ConfigParser.Parse(written).File!.Nodes.First());
        Assert.Contains("marker", Periapsis.Sim.Crew.CrewRosterConfig.Write(reread).ToString() + written);
        Assert.Single(reread.Find(name)!.NodeOf("PERIAPSIS_EVA_MODULES")!.Pairs);

        Assert.Null(s.GoEva(name));
        Run(s, 0.2);
        Assert.Equal(2, provider.Parts.Count);
        Assert.Contains("marker = 7", provider.Parts[1].SavedState);
        // The roster gave the state up: a person lost outside does not come back with it a second time.
        Assert.Empty(s.Roster.Find(name)!.NodeOf("PERIAPSIS_EVA_MODULES")!.Pairs);
    }

    private sealed class RecordingProvider : IExternalModuleProvider
    {
        public List<ExternalPartRequest> Requested { get; } = new();

        /// <summary>True: parts are made (a fake part per request), so the session steps the vessels; false: none, as before.</summary>
        public bool Fake { get; init; }

        public List<FakePart> Parts { get; } = new();

        public IReadOnlyList<ExternalVesselState> LastViews { get; private set; } = Array.Empty<ExternalVesselState>();

        public IExternalPart? CreatePart(ExternalPartRequest request)
        {
            Requested.Add(request);
            if (!Fake || request.Definition.Name != "kerbalEVA")
                return null;
            var part = new FakePart { SavedState = request.SavedState, State = request.SavedState ?? "" };
            Parts.Add(part);
            return part;
        }

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels) => LastViews = vessels.ToList();

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => null;
    }

    /// <summary>A part with nothing but a saved text and a flag for its disposal.</summary>
    private sealed class FakePart : IExternalPart
    {
        public string? SavedState { get; init; }

        public string State { get; set; } = "";

        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;

        public bool OwnsExperiment(int module) => false;

        public int ExperimentCount => 0;

        public string? Run(int module) => null;

        public string? Reset(int module) => null;

        public IReadOnlyList<ExternalScienceResult> Held(int module) => Array.Empty<ExternalScienceResult>();

        public void Discard(int module, string subjectId)
        {
        }

        public bool Deployed(int module) => false;

        public string SaveState() => State;

        public IReadOnlyList<ExternalControl> Events(bool controlled) => Array.Empty<ExternalControl>();

        public IReadOnlyList<ExternalControl> Actions() => Array.Empty<ExternalControl>();

        public string? Invoke(string id, bool activate = true) => null;

        public bool ReplacesPortControls => false;

        public bool SuppliesModule(string moduleName) => false;

        public IReadOnlyList<ExternalResourceChange> TakeResourceChanges() => Array.Empty<ExternalResourceChange>();

        public IReadOnlyList<(string Label, string Value)> Readouts(bool controlled) => Array.Empty<(string, string)>();
    }
}
