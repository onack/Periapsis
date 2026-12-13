// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// The backpack key (Tab) on a person outside opens KIS's inventory window once and closes it once, and the person carries one inventory module however the person
/// came outside (first time, again after boarding, in a second flight of the same process). Run through the mods' own DLLs (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KisTabTests
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "KIS", "KAS" };

    private readonly ITestOutputHelper _out;

    public KisTabTests(ITestOutputHelper output) => _out = output;

    private static string Craft(string dir)
    {
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craftPath, "ship = Tab\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = mk1pod_v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n");
        return craftPath;
    }

    private static DemoFreePlaySession NewSession(string root, BootstrapData data, string craftPath) =>
        FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craftPath, Data = data, SpawnOnPad = true }).Session!;

    private static int InventoryWindows(NativeModuleProvider provider) =>
        provider.GuiWindows().Count(w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal) && !w.Screen && w.Title != "Action");

    private static void Run(DemoFreePlaySession session, NativeModuleProvider provider, int steps)
    {
        for (var i = 0; i < steps; i++)
        {
            session.Step(0.02);
            provider.GuiPass();
        }
    }

    /// <summary>One press of the backpack key as the head delivers it: down for a few frames, then up.</summary>
    private static void PressTab(DemoFreePlaySession session, NativeModuleProvider provider)
    {
        provider.Input(new ExternalKeyState(new[] { "Tab" }, 0, 0, 0));
        Run(session, provider, 3);
        provider.Input(new ExternalKeyState(Array.Empty<string>(), 0, 0, 0));
        Run(session, provider, 30);
    }

    private void GoEvaAndCheck(DemoFreePlaySession session, NativeModuleProvider provider, string label)
    {
        Run(session, provider, 10);
        session.EvaStartsOnLadder = false;
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        Run(session, provider, 80);
        Assert.True(session.PersonUsesExternalInventory, label + ": the person has no KIS backpack");
        var persons = provider.KisFlightPersonInventoryCounts();
        _out.WriteLine(label + ": " + string.Join(" ; ", persons));
        Assert.True(persons.Count == 2 && persons[0].Contains(": 1 inventory modules", StringComparison.Ordinal), label + ": the person's inventory modules: " + string.Join(" ; ", persons));
        Assert.Equal(0, InventoryWindows(provider));
        PressTab(session, provider);
        Assert.Equal(1, InventoryWindows(provider));
        PressTab(session, provider);
        Assert.Equal(0, InventoryWindows(provider));
        PressTab(session, provider);
        Assert.Equal(1, InventoryWindows(provider));
        PressTab(session, provider);
        Assert.Equal(0, InventoryWindows(provider));
        _out.WriteLine(label + " after the keys: " + string.Join(" ; ", provider.KisFlightPersonInventoryCounts()));
    }

    private static NativeModuleProvider NewProvider(List<string> exceptions) =>
        new(CorpusCopy.Content("KIS", "KAS"), CorpusCopy.Folders(new[] { "KIS", "KAS" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(string.Join(" | ", t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4))); },
        };

    [ModFact("KIS", "KAS")]
    public void Tab_opens_and_closes_one_inventory_window_on_a_first_outing() => Scenario(outings: 1, flights: 1);

    [ModFact("KIS", "KAS")]
    public void Tab_opens_one_window_after_boarding_and_going_out_again() => Scenario(outings: 2, flights: 1);

    [ModFact("KIS", "KAS")]
    public void Tab_opens_one_window_in_a_second_flight_of_the_same_process() => Scenario(outings: 1, flights: 2);

    private void Scenario(int outings, int flights)
    {
        var root = ModTier.RootRequired(Needs);
        var data = InstallData.Read(root);
        var exceptions = new List<string>();
        var provider = NewProvider(exceptions);
        ExternalModules.Provider = provider;
        try
        {
            var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-kistab-" + Guid.NewGuid().ToString("N"));
            var craftPath = Craft(dir);
            for (var flight = 1; flight <= flights; flight++)
            {
                var session = NewSession(root, data, craftPath);
                for (var outing = 1; outing <= outings; outing++)
                {
                    if (outing > 1)
                    {
                        Run(session, provider, 20);
                        Assert.Null(session.Board());
                        Run(session, provider, 40);
                    }
                    GoEvaAndCheck(session, provider, $"flight {flight}, outing {outing}");
                }
            }
            foreach (var e in exceptions)
                _out.WriteLine("exception: " + e);
        }
        finally
        {
            provider.Input(new ExternalKeyState(Array.Empty<string>(), 0, 0, 0));
            ExternalModules.Provider = null;
        }
    }
}
