// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2363 (B): a part whose engine a provider supplies (a DLL engine module of the engine family) is an engine for the stager exactly when the
/// definition reader says so: the same question the flight and the editor ask. Stock names still decide alone.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public class PartStagingSuppliedEngineTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null; // a test puts back the process-wide value it changed

    /// <summary>A supplied (non-stock) engine-family module: the stager's candidate.</summary>
    private const string CandidateConfig = """
        PART
        {
            name = stagerCandidateTest
            title = Test Supplied Engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEnginesFake
            }
        }
        """;

    /// <summary>The same candidate, its engine module saying it is not staged by default (a heat shield's way, plan 490).</summary>
    private const string UnstagedCandidateConfig = """
        PART
        {
            name = stagerUnstagedCandidateTest
            title = Test Unstaged Supplied Engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEnginesFake
                stagingEnabled = False
            }
        }
        """;

    /// <summary>A stock engine: no supplied module, so no provider is asked.</summary>
    private const string StockConfig = """
        PART
        {
            name = stagerStockTest
            title = Test Stock Engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEngines
            }
        }
        """;

    /// <summary>A fake provider that supplies <c>ModuleEnginesFake</c>, with an editor engine state of the test's choice and a count of its calls.</summary>
    private sealed class FakeProvider : IExternalModuleProvider
    {
        public bool Supplies { get; init; } = true;

        /// <summary>The state the provider gives a part's editor engine, or null for none.</summary>
        public ExternalEngineState? State { get; init; }

        /// <summary>How many times the provider was asked for an editor state.</summary>
        public int EditorCalls { get; private set; }

        public ExternalEngineState? EditorEngineState(PartDefinition definition, int moduleIndex)
        {
            EditorCalls++;
            return State;
        }

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public bool SuppliesModule(string moduleName) => Supplies && moduleName == "ModuleEnginesFake";

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels) { }

        public bool WantsFlightSteps => false;

        public ExternalEngineState? EngineState(string partId, int moduleIndex) => null;
    }

    private static ExternalEngineState Engine(double isp) =>
        new(533.3418, 0, new List<(double Time, double Isp)> { (0, isp), (1, isp) },
            new List<PropellantEntry> { new("SolidFuel", 1.0) }, Ignited: true, FlameOut: false, IgnitionsLeft: null,
            EngineId: "Engine", EngineType: "SolidFuel");

    private static PartDefinition Part(string config, string name) => PartCatalogue.FromText(config).ByName[name];

    [Fact]
    public void A_supplied_engine_the_provider_no_longer_reads_is_not_a_stager_engine()
    {
        // The name is supplied but the editor state is null: the definition reader finds no engine, so the stager must not either (was true).
        var provider = new FakeProvider { Supplies = true, State = null };
        ExternalModules.Provider = provider;
        var part = Part(CandidateConfig, "stagerCandidateTest");

        Assert.False(PartStagingEligibility.IsEngine(part));
        Assert.False(PartStagingEligibility.HasStageAction(part));
    }

    [Fact]
    public void A_supplied_engine_the_reader_finds_is_a_stager_engine_even_when_the_name_is_not_supplied()
    {
        // The module is not supplied by name, but the editor state gives an engine with Isp above zero: the reader finds it, so the stager does (was false).
        var provider = new FakeProvider { Supplies = false, State = Engine(isp: 300) };
        ExternalModules.Provider = provider;
        var part = Part(CandidateConfig, "stagerCandidateTest");

        Assert.True(PartStagingEligibility.IsEngine(part));
        Assert.True(PartStagingEligibility.HasStageAction(part));
    }

    [Fact]
    public void A_supplied_engine_with_no_staging_on_any_engine_module_has_no_stage_action()
    {
        // The stager follows the reader's flag, unless every engine-family module says stagingEnabled = False: this one does.
        ExternalModules.Provider = new FakeProvider { State = Engine(isp: 300) };
        var part = Part(UnstagedCandidateConfig, "stagerUnstagedCandidateTest");

        Assert.True(PartStagingEligibility.IsEngine(part));
        Assert.False(PartStagingEligibility.HasStageAction(part));
    }

    [Fact]
    public void A_stock_engine_is_a_stager_engine_whatever_the_provider_says_and_the_provider_is_never_asked()
    {
        var provider = new FakeProvider { State = Engine(isp: 300) };
        ExternalModules.Provider = provider;
        var part = Part(StockConfig, "stagerStockTest");

        Assert.True(PartStagingEligibility.IsEngine(part));
        Assert.True(PartStagingEligibility.HasStageAction(part));
        Assert.Equal(0, provider.EditorCalls);
    }
}
