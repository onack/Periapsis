// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// The aerodynamics mod's flight window in a flight started from the space centre: closed at the start (its button is off), and once the button opens it the
/// frame holds every row (the window is as tall as its layout) and the Reynolds number is a number. The mod's settings are written into a copy of its folder.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FarFlightWindowTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll" };

    public FarFlightWindowTests() => GuiTestIsolation.Begin();

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void The_flight_window_starts_closed_then_holds_its_rows_and_shows_the_Reynolds_number()
    {
        if (AppDomain.CurrentDomain.GetAssemblies().Any(a => (System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(a)?.Name ?? "").StartsWith("modhost-", StringComparison.Ordinal)))
            return; // another test's mod contexts are in this process: run this one alone
        var corpus = ModTier.RootRequired(Needs);
        var folders = CorpusCopy.Folders(FerramAerospaceFromDllTests.Folders, out var pluginRoot);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(corpus, folders, pluginRoot)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(string.Join(" | ", t.Split('\n').Take(4))); },
        };
        ExternalModules.Provider = provider;
        var run = Task.Run(() =>
        {
            var data = InstallData.Read(corpus);
            provider.EnterScene(ExternalScene.MainMenu);
            provider.EnterScene(ExternalScene.SpaceCentre);
            for (var i = 0; i < 20; i++)
            {
                provider.SceneStep(0.02);
                provider.GuiPass();
            }
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest
            {
                InstallRoot = corpus, CraftPath = Path.Combine(corpus, "Ships", "VAB", "Kerbal X.craft"), Data = data, SpawnOnPad = true,
            }).Session!;
            Run(s, provider, 100);
            // Closed at the start: the mod's one button is off and its flight window is not drawn (it opens from the button).
            var button = provider.ToolbarButtons().Single(b => b.Owner.EndsWith("FARDebugAndSettings", StringComparison.Ordinal));
            Assert.False(button.On, "the button is off at the flight's start");
            Assert.DoesNotContain(provider.GuiWindows(), w => !w.Screen && w.Elements.Count > 0);

            provider.ToolbarPress(button.Key);
            Run(s, provider, 20);
            var window = provider.GuiWindows().Single(w => !w.Screen && w.Title.StartsWith("FAR, v", StringComparison.Ordinal));
            var lowest = window.Elements.Max(e => e.Y + e.Height);
            Assert.True(lowest > 250, $"the rows reach {lowest}"); // the toggles and the assistance row are in it, not only the readouts
            Assert.True(window.Height >= lowest, $"the window is {window.Height} tall, its rows reach {lowest}");
            var reynolds = window.Elements.Select(e => e.Text).Single(t => t.Contains("Reynolds", StringComparison.Ordinal));
            Assert.Matches(new Regex(@"Reynolds: \d\.\d\dE[+-]\d{3}"), reynolds);
            Assert.DoesNotContain('｢', reynolds);
        });
        Assert.True(run.Wait(TimeSpan.FromMinutes(6)), "stalled");
        if (run.IsFaulted)
            throw run.Exception!;
        Assert.DoesNotContain(exceptions, e => e.Contains("FerramAerospaceResearch", StringComparison.Ordinal));
    }

    private static void Run(DemoFreePlaySession s, NativeModuleProvider p, int steps)
    {
        for (var i = 0; i < steps; i++)
        {
            s.Step(0.02);
            p.GuiPass();
        }
    }
}
