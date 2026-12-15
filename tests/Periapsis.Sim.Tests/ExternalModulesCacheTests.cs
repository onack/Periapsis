// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2363 (A): the editor engine states an external module provider gives are cached per definition and module index, and a cache belongs to the
/// provider that filled it. A provider set while another provider's answer is being read must not leave that answer for the new provider.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public class ExternalModulesCacheTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null; // a test puts back the process-wide value it changed

    private const string EngineConfig = """
        PART
        {
            name = fakeEngineCacheTest
            title = Test Fake Engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEnginesFake
            }
        }
        """;

    /// <summary>A fake provider that reads the editor state of its one engine. <see cref="OnEditorState"/> runs inside the call, before the answer returns.</summary>
    private sealed class EngineProvider : IExternalModuleProvider
    {
        public ExternalEngineState? State { get; init; }

        public Action? OnEditorState { get; init; }

        /// <summary>How many times the provider was asked for an editor state.</summary>
        public int EditorCalls { get; private set; }

        public ExternalEngineState? EditorEngineState(PartDefinition definition, int moduleIndex)
        {
            EditorCalls++;
            OnEditorState?.Invoke();
            return State;
        }

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public bool SuppliesModule(string moduleName) => moduleName == "ModuleEnginesFake";

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels) { }

        public bool WantsFlightSteps => false;

        public ExternalEngineState? EngineState(string partId, int moduleIndex) => null;
    }

    private static ExternalEngineState Engine() =>
        new(533.3418, 0, new List<(double Time, double Isp)> { (0, 260), (1, 240) },
            new List<PropellantEntry> { new("SolidFuel", 1.0) }, Ignited: true, FlameOut: false, IgnitionsLeft: null,
            EngineId: "Engine", EngineType: "SolidFuel");

    private static PartDefinition Definition() => PartCatalogue.FromText(EngineConfig).ByName["fakeEngineCacheTest"];

    [Fact]
    public void A_provider_set_during_an_editor_state_call_does_not_leave_its_answer_for_the_provider_that_replaces_it()
    {
        var definition = Definition();
        var second = new EngineProvider { State = null };
        var first = new EngineProvider { State = Engine(), OnEditorState = () => ExternalModules.Provider = second };
        ExternalModules.Provider = first;

        // The first provider's own caller still gets the answer it asked for.
        Assert.NotNull(ExternalModules.EditorEngineStateOf(definition, 0));

        // The provider now set answers for itself: it is asked (once) and its null is what the editor sees, not the first provider's state.
        Assert.Null(ExternalModules.EditorEngineStateOf(definition, 0));
        Assert.Equal(1, second.EditorCalls);
    }

    [Fact]
    public void A_provider_is_asked_for_an_editor_state_once_per_definition_and_module_index()
    {
        var definition = Definition();
        var provider = new EngineProvider { State = Engine() };
        ExternalModules.Provider = provider;

        var first = ExternalModules.EditorEngineStateOf(definition, 0);
        var second = ExternalModules.EditorEngineStateOf(definition, 0);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(1, provider.EditorCalls);
    }
}
