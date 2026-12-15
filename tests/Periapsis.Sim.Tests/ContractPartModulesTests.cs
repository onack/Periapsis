// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Data.Parts;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2363 (E): the contract world's <c>partModuleType = Engine</c> check, install-free. A stock engine counts when unlocked; a DLL engine counts only when
/// the provider gives it an engine state with a vacuum Isp; a hidden part never counts; any other module type is false.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class ContractPartModulesTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    private const string StockEngine = """
        PART
        {
            name = testStockEngine
            title = Test stock engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEngines
                maxThrust = 250
                atmosphereCurve
                {
                    key = 0 350
                    key = 1 280
                }
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 1.0
                }
            }
        }
        """;

    private const string FakeEngine = """
        PART
        {
            name = testFakeEngine
            title = Test DLL engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEnginesFake
            }
        }
        """;

    private const string HiddenEngine = """
        PART
        {
            name = testHiddenEngine
            title = Test hidden engine
            category = none
            mass = 0.5
            MODULE
            {
                name = ModuleEngines
                maxThrust = 250
                atmosphereCurve
                {
                    key = 0 350
                }
            }
        }
        """;

    private const string ScienceModule = """
        PART
        {
            name = testScience
            title = Test science part
            category = Science
            mass = 0.1
            MODULE
            {
                name = ModuleScienceExperiment
            }
        }
        """;

    private static readonly Func<PartDefinition, bool> Unlocked = _ => true;
    private static readonly Func<PartDefinition, bool> Locked = _ => false;
    private static readonly Func<PartDefinition, bool> NotHidden = p => !p.HiddenFromCatalogue;

    private static PartDefinition Part(string text) => PartDefinition.Parse(text);

    /// <summary>A provider that supplies <c>ModuleEnginesFake</c> and gives the fake part an engine of 300 s vacuum Isp (the DLL engine the editor reads).</summary>
    private sealed class EngineProvider : IExternalModuleProvider
    {
        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public bool SuppliesModule(string moduleName) => moduleName == "ModuleEnginesFake";

        public ExternalEngineState? EditorEngineState(PartDefinition definition, int moduleIndex) =>
            definition.Name == "testFakeEngine" && moduleIndex == 0
                ? new ExternalEngineState(100.0, 0, new List<(double Time, double Isp)> { (0, 300) },
                    new List<PropellantEntry> { new("LiquidFuel", 1.0) }, Ignited: true, FlameOut: false, IgnitionsLeft: null,
                    EngineId: "Engine", EngineType: "LiquidFuel")
                : null;
    }

    [Fact]
    public void A_stock_engine_counts_when_unlocked_and_not_when_locked()
    {
        ExternalModules.Provider = null;
        var parts = new[] { Part(StockEngine) };

        Assert.True(ContractPartModules.AnyUnlockedWithModuleType(parts, Unlocked, "Engine"));
        Assert.False(ContractPartModules.AnyUnlockedWithModuleType(parts, Locked, "Engine"));
    }

    [Fact]
    public void A_DLL_engine_counts_only_with_a_provider_that_gives_it_an_engine_state()
    {
        var parts = new[] { Part(FakeEngine) };

        ExternalModules.Provider = null;
        Assert.False(ContractPartModules.AnyUnlockedWithModuleType(parts, Unlocked, "Engine"));

        ExternalModules.Provider = new EngineProvider();
        Assert.True(ContractPartModules.AnyUnlockedWithModuleType(parts, Unlocked, "Engine"));
    }

    [Fact]
    public void Any_other_module_type_is_false_as_before()
    {
        ExternalModules.Provider = null;
        var parts = new[] { Part(ScienceModule) };

        Assert.False(ContractPartModules.AnyUnlockedWithModuleType(parts, Unlocked, "ModuleScienceExperiment"));
    }

    [Fact]
    public void A_hidden_engine_does_not_count_for_the_session_predicate()
    {
        ExternalModules.Provider = null;
        var parts = new[] { Part(HiddenEngine) };

        Assert.False(ContractPartModules.AnyUnlockedWithModuleType(parts, NotHidden, "Engine"));
        Assert.True(ContractPartModules.AnyUnlockedWithModuleType(parts, Unlocked, "Engine"));
    }
}
