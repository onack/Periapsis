// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Runtime.CompilerServices;
using Periapsis.Data.Parts;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Craft;

/// <summary>
/// Plan 2332 (F2): which part modules are engines. The two stock names, and the engine-family modules a provider supplies (a DLL engine such as the
/// fuel mod's <c>ModuleEnginesRF</c>, whose numbers the provider reads: <see cref="ExternalEngineState"/>). The family is the stock base type's name
/// (<c>ModuleEngines*</c>); a provider module outside it is not an engine here.
/// </summary>
public static class EngineModuleNames
{
    /// <summary>The name prefix of the engine family (the stock base type and its subclasses).</summary>
    public const string FamilyPrefix = "ModuleEngines";

    /// <summary>True for the two stock engine names.</summary>
    public static bool IsStock(string name) => name is "ModuleEngines" or "ModuleEnginesFX";

    /// <summary>
    /// Name only (no part instance known): the stock names, or an engine-family module the provider supplies.
    /// </summary>
    public static bool IsEngine(string name) =>
        IsStock(name) || (name.StartsWith(FamilyPrefix, StringComparison.Ordinal) && ExternalModules.Provider?.SuppliesModule(name) == true);

    /// <summary>
    /// A module of a flight part: the stock names, or an engine-family module whose provider state is not null (<paramref name="moduleIndex"/> as
    /// <see cref="IExternalModuleProvider.EngineState"/> counts it).
    /// </summary>
    public static bool IsEngine(string name, string partId, int moduleIndex) =>
        IsStock(name) || (name.StartsWith(FamilyPrefix, StringComparison.Ordinal) && ExternalModules.EngineStateOf(partId, moduleIndex) is not null);

    private sealed class CandidateBox
    {
        public CandidateBox(bool value) => Value = value;
        public bool Value { get; }
    }

    private static readonly ConditionalWeakTable<PartDefinition, CandidateBox> Candidates = new();

    /// <summary>
    /// True when the definition has a MODULE node of the engine family that is not a stock name: the only definitions whose engines a provider can
    /// supply. A pure function of the definition (the provider is asked only for these), read once per definition.
    /// </summary>
    public static bool HasSuppliedEngineCandidate(PartDefinition definition) =>
        Candidates.GetValue(definition, static d => new CandidateBox(ReadCandidate(d))).Value;

    private static bool ReadCandidate(PartDefinition definition)
    {
        foreach (var child in definition.SourceNode.Nodes)
        {
            if (!string.Equals(child.Name, "MODULE", StringComparison.Ordinal))
                continue;
            var names = child.GetValues("name");
            if (names.Count == 0)
                continue;
            var name = names[0].Trim();
            if (!IsStock(name) && name.StartsWith(FamilyPrefix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
