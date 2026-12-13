// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.ModHost.Native.Engine;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2059: a solid booster rescaled by TweakScale keeps the thrust the mod gives it. The RT-5 "Flea" (stock 1.25 m, 192 kN) at 1.875 m burns 648 kN
/// (x1.5^3: the ModuleEngines exponent 3 of TweakScale's SRB behaviour, applied to the ModuleEnginesFX subclass), and its dry mass scales with the cube too.
/// A copy of the install with <c>GameData/TweakScale/Plugins</c> (<c>PERIAPSIS_MOD_CORPUS</c>); skipped without it.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class TweakScaleSrbThrustTests
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "TweakScale", "ModuleManager.4.2.3.dll" };

    private const string FleaName = "solidBooster_sm_v2";
    private const double StockSlider = 1.25;

    private readonly ITestOutputHelper _out;

    public TweakScaleSrbThrustTests(ITestOutputHelper o) => _out = o;

    /// <summary>The Flea at TweakScale's slider <paramref name="scale"/>: its thrust factor, dry mass, module maxThrust and the thrust the flight burns.</summary>
    private static (double Factor, double MassTonnes, double ModuleThrustKn, double FlightThrustN) Flea(PartCatalogue catalogue, PartDefinition def, double scale)
    {
        IReadOnlyList<Periapsis.Data.Config.ConfigNode>? nodes = null;
        if (scale != StockSlider)
        {
            var fieldId = ExternalModules.EditorFields(def, null).Single(f => f.Name == "tweakScale").Id;
            nodes = ExternalModules.SetEditorField(def, null, fieldId, scale, out var error);
            Assert.Null(error);
        }
        var craftPart = new CraftPart(FleaName + ".1", Array.Empty<Periapsis.Data.Config.ConfigPair>(),
            nodes ?? new List<Periapsis.Data.Config.ConfigNode>(), Array.Empty<Periapsis.Data.Config.ConfigElement>());
        var factor = CraftModuleMass.EngineThrustFactor(craftPart, def, catalogue.ByName);
        var mass = CraftModuleMass.Bind(craftPart, def, catalogue.ByName).MassTonnes ?? 0.0;
        var part = new CraftAssemblyPart("flea1", FleaName, new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0, EngineThrustFactor: factor);
        var thruster = ActiveEngines.BuildThruster(new[] { part }, new HashSet<string>(StringComparer.Ordinal) { "flea1" }, catalogue.ByName);
        var module = ExternalModules.PartScale(def, nodes)?.EngineMaxThrustKn ?? 0.0;
        return (factor, mass, module, thruster?.ThrustForceNewtons ?? 0.0);
    }

    [ModFact("TweakScale", "ModuleManager.4.2.3.dll")]
    public void Flea_at_1_875_metres_burns_648_kN_and_stock_stays_192_kN()
    {
        var root = Path.GetFullPath(TweakScaleFromDllTests.TweakScaleRoot()!);
        var provider = new NativeModuleProvider(root, new[] { "TweakScale" }, root);
        ExternalModules.Provider = provider;
        try
        {
            var catalogue = BootstrapData.Fresh(root, parallel: false).Parts.Value!;
            var def = catalogue.ByName[FleaName];
            if (EditorLogic.fetch == null)
                EditorLogic.fetch = new UnityEngine.GameObject("EditorLogic").AddComponent<EditorLogic>();

            var stock = Flea(catalogue, def, StockSlider);
            var big = Flea(catalogue, def, 1.875);
            _out.WriteLine($"stock 1.25 m: factor {stock.Factor:F4}, flight thrust {stock.FlightThrustN / 1000:F1} kN, mass {stock.MassTonnes:F4} t");
            _out.WriteLine($"1.875 m: factor {big.Factor:F4}, module maxThrust {big.ModuleThrustKn:F1} kN, flight thrust {big.FlightThrustN / 1000:F1} kN, mass {big.MassTonnes:F4} t");

            // Stock: the config's 192 kN and no factor.
            Assert.True(System.Math.Abs(stock.FlightThrustN / 1000.0 - 192.0) / 192.0 < 0.01, $"stock thrust {stock.FlightThrustN}");
            Assert.True(System.Math.Abs(stock.Factor - 1.0) < 1e-9, $"stock factor {stock.Factor}");
            // 1.875 m: 648 kN within 10 %, the factor 1.5^3 = 3.375, and the flight burns that thrust.
            Assert.True(System.Math.Abs(big.ModuleThrustKn - 648.0) / 648.0 < 0.10, $"module maxThrust {big.ModuleThrustKn}");
            Assert.True(System.Math.Abs(big.Factor - 3.375) < 1e-3, $"factor {big.Factor}");
            Assert.True(System.Math.Abs(big.FlightThrustN / 1000.0 - 648.0) / 648.0 < 0.10, $"flight thrust {big.FlightThrustN}");
            // Dry mass: the Part exponent 3 (1.5^3 x the stock 0.45 t).
            Assert.True(System.Math.Abs(big.MassTonnes / stock.MassTonnes - 3.375) < 1e-3, $"mass {big.MassTonnes} vs {stock.MassTonnes}");
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }
}
