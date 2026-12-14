// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Periapsis.Testing;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2335 (slice 8): the shape of the mod tests, checked without any install, so it runs on GitHub with the rest of the install-free suite
/// (a machine without the mods cannot run a mod test, but it can see that one is declared wrongly). A class tagged <c>Tier=Install</c> that
/// declares a <c>Needs</c> field of folders must gate every test with <c>[ModFact]</c> or <c>[ModTheory]</c> naming those same folders, and no
/// per-mod gate attribute (<c>*CorpusFact*</c>) may remain.
/// </summary>
public class ModGateShapeTests
{
    /// <summary>One test method's gate, reduced to what the shape check reads.</summary>
    internal readonly record struct Gate(string Kind, string[]? Folders, string? Set);

    [Fact]
    public void Every_Install_class_with_Needs_gates_each_test_with_ModFact_on_those_folders()
    {
        var problems = new List<string>();
        foreach (var type in typeof(ModGateShapeTests).Assembly.GetTypes().Where(IsInstallClassWithNeeds))
            problems.AddRange(ShapeViolations(type.FullName!, NeedsOf(type), GatesOf(type)));
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void No_per_mod_gate_attribute_remains()
    {
        var leftovers = typeof(ModGateShapeTests).Assembly.GetTypes()
            .Where(t => t.Name.Contains("CorpusFact", StringComparison.Ordinal) || t.Name.Contains("CorpusTheory", StringComparison.Ordinal))
            .Select(t => t.FullName!)
            .ToList();
        Assert.True(leftovers.Count == 0, "per-mod gate attribute still declared: " + string.Join(", ", leftovers));
    }

    /// <summary>Negative control: the checker reports a mismatched folder, a plain gate and a pinned set, and passes the right shape.</summary>
    [Fact]
    public void The_checker_reports_a_mismatched_or_plain_gate_and_passes_a_correct_one()
    {
        var needs = new[] { "KAS", "KIS" };
        Assert.Empty(ShapeViolations("ok", needs, new[] { new Gate("ModFact", new[] { "KIS", "KAS" }, null) }));
        Assert.Single(ShapeViolations("mismatch", needs, new[] { new Gate("ModFact", new[] { "KAS" }, null) }));
        Assert.Single(ShapeViolations("plain", needs, new[] { new Gate("Fact", null, null) }));
        Assert.Single(ShapeViolations("oldgate", needs, new[] { new Gate("KasCorpusFact", needs, null) }));
    }

    /// <summary>The problems one class's gates have against its <c>Needs</c>; an empty list when the shape is right.</summary>
    internal static IReadOnlyList<string> ShapeViolations(string className, string[] needs, IEnumerable<Gate> gates)
    {
        var problems = new List<string>();
        foreach (var gate in gates)
        {
            if (gate.Kind is not ("ModFact" or "ModTheory"))
            {
                problems.Add($"{className}: a test uses {gate.Kind}, not ModFact/ModTheory (plan 2335: name the mod folders)");
                continue;
            }
            // A test pinned to one set (the RSS and census classes) names its own folders; it is still checked against Needs when the class has them.
            // A test may name more folders than the class's Needs (one test loads a second mod), never fewer.
            var named = gate.Folders ?? Array.Empty<string>();
            var missing = needs.Except(named, StringComparer.Ordinal).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            if (missing.Length > 0)
                problems.Add($"{className}: [ModFact] omits {string.Join(", ", missing)} that Needs names");
        }
        return problems;
    }

    private static bool IsInstallClassWithNeeds(Type type) =>
        type.IsClass && type.GetCustomAttributesData().Any(d => d.AttributeType.Name == "TraitAttribute"
            && d.ConstructorArguments.Count == 2 && d.ConstructorArguments[0].Value as string == "Tier" && d.ConstructorArguments[1].Value as string == "Install")
        && NeedsField(type) is not null;

    private static FieldInfo? NeedsField(Type type) =>
        type.GetField("Needs", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
        ?? type.GetField("Needs", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    private static string[] NeedsOf(Type type) => (string[])NeedsField(type)!.GetValue(null)!;

    private static IEnumerable<Gate> GatesOf(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(all))
        {
            foreach (var attr in method.GetCustomAttributes(inherit: true))
            {
                switch (attr)
                {
                    case ModFactAttribute mod:
                        yield return new Gate("ModFact", mod.Folders, mod.Set);
                        break;
                    case ModTheoryAttribute mod:
                        yield return new Gate("ModTheory", mod.Folders, mod.Set);
                        break;
                    case FactAttribute:
                        yield return new Gate(attr.GetType().Name, null, null);
                        break;
                }
            }
        }
    }
}
