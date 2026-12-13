// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1620 goal 2: a fourth mod's part module from its DLL against our port. Near Future Spacecraft's <c>ModuleAdvancedColorChanger</c> (NearFutureUtils.dll),
/// the cabin lights of its <c>command-25-1</c> pod, switched on in flight: the DLL's own position (its <c>IScalarModule</c> scalar) and the emissive colour it
/// writes to the window renderer's material, sampled over the fade, against our port (<c>mods/NearFuture/Sim/AdvancedColorChangerBehaviour.cs</c>: the stock
/// colour changer the part gets, <c>ColorChangerSpec</c>: the position moves at <c>PositionSpeed</c>, the colour is <c>ColourAt</c> of it).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class NearFutureColorChangerFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "NearFutureSpacecraft" };

    private readonly ITestOutputHelper _out;

    public NearFutureColorChangerFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Pod = "command-25-1";

    [ModFact("NearFutureSpacecraft")]
    public void The_cabin_light_fade_runs_from_its_dll_like_the_port()
    {
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "NearFutureSpacecraft" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(t.Split('\n')[0]); },
        };
        var (s, ids) = NearFutureReactorTests.Fly(provider, Pod);
        Assert.Equal(1, s.ExternalPartCount);

        var part = provider.World!.Vessels.SelectMany(v => v.parts).Single(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "ModuleAdvancedColorChanger"));
        var module = part.Modules.Cast<PartModule>().First(m => m.GetType().Name == "ModuleAdvancedColorChanger");
        var renderers = (System.Collections.IList)module.GetType().GetField("targetRenderers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(module)!;
        _out.WriteLine($"renderers {renderers.Count}");
        // The window object's renderer (its material must say it has the emissive colour: before plan 1620 no stand-in material had a property it was not given).
        Assert.Single(renderers);
        var material = ((UnityEngine.Renderer)renderers[0]!).material;
        float Scalar() => (float)module.GetType().GetProperty("GetScalar")!.GetValue(module)!;

        Assert.Equal(0f, Scalar(), 3);
        module.Events["ToggleEvent"].Invoke();
        var start = material.GetColor("_EmissiveColor");
        var previous = Scalar();
        var rose = true;
        for (var i = 1; i <= 80; i++)
        {
            s.Step(0.02);
            if (i % 10 != 0)
                continue;
            var c = material.GetColor("_EmissiveColor");
            var position = Scalar();
            _out.WriteLine($"step {i}: position {position:F3}; colour ({c.r:F3}, {c.g:F3}, {c.b:F3})");
            rose &= position >= previous - 1e-6f;
            previous = position;
        }
        var end = material.GetColor("_EmissiveColor");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.Empty(exceptions);
        // Absolute: switched on, the fade runs to the end of its range, the window's emissive colour changes from its start colour, and the fade never runs back.
        Assert.Equal(1f, Scalar(), 3);
        Assert.True(rose, "the fade only rises while the light is on");
        Assert.True(System.Math.Abs(end.r - start.r) + System.Math.Abs(end.g - start.g) + System.Math.Abs(end.b - start.b) > 0.05,
            $"the window's colour changes ({start} -> {end})");
    }
}
