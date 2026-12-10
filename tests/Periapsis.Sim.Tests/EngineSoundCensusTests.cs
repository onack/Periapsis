// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1552: which sounds an engine part's <c>EFFECTS</c> ask for and at what level: the group binding (a module key, or the conventional group name when no module
/// names one), the two engine modes of a dual-mode part, the tangents of a curve key, and a census of every engine of the stock install and of the modded copy.
/// </summary>
public class EngineSoundCensusTests
{
    private readonly ITestOutputHelper _out;

    public EngineSoundCensusTests(ITestOutputHelper output) => _out = output;

    private const double Eps = 1e-9;

    private static string Group(string name, string clip, bool loop) =>
        $"{name}\n{{\n AUDIO\n {{\n channel = Ship\n clip = {clip}\n loop = {(loop ? "true" : "false")}\n }}\n}}\n";

    private static PartDefinition Part(string effects, string modules) =>
        PartDefinition.Parse("PART\n{\n name = t\n EFFECTS\n {\n" + effects + " }\n" + modules + "}");

    private const string PlainFx = "MODULE\n{\n name = ModuleEnginesFX\n}\n";

    [Fact]
    public void UnkeyedGroupsOfAnEngineBindToTheirConventionalNames()
    {
        var spec = PartSoundData.TryParse(Part(
            Group("running", "c_run", true) + Group("power", "c_pow", true) + Group("engage", "c_on", false) + Group("disengage", "c_off", false) + Group("flameout", "c_out", false),
            PlainFx))!;
        Assert.Equal("c_run", spec.OfRole(SoundRole.Running).Single().Clip);
        Assert.Equal("c_pow", spec.OfRole(SoundRole.Power).Single().Clip);
        Assert.Equal("c_on", spec.OfRole(SoundRole.Engage).Single().Clip);
        Assert.Equal("c_off", spec.OfRole(SoundRole.Disengage).Single().Clip);
        Assert.Equal("c_out", spec.OfRole(SoundRole.Flameout).Single().Clip);
    }

    [Fact]
    public void AModuleKeyWinsOverTheConventionalName()
    {
        // The module names running_closed for the power loop; the part's own "running" group is then a different role's conventional group, and a group a key names is never bound twice.
        var spec = PartSoundData.TryParse(Part(
            Group("running_closed", "c_closed", true) + Group("running", "c_run", true) + Group("engage", "c_on", false),
            "MODULE\n{\n name = ModuleEnginesFX\n runningEffectName = running_closed\n engageEffectName = engage\n}\n"))!;
        var running = spec.OfRole(SoundRole.Running).ToList();
        Assert.Single(running);
        Assert.Equal("c_closed", running[0].Clip);
        Assert.Single(spec.OfRole(SoundRole.Engage));
    }

    [Fact]
    public void APartWithNoEngineModuleBindsNothingByName()
    {
        var spec = PartSoundData.TryParse(Part(Group("running", "c_run", true), "MODULE\n{\n name = ModuleLight\n}\n"));
        Assert.Null(spec);
    }

    [Fact]
    public void ACurveKeyWithTangentsIsJoinedByTheCubicHermite()
    {
        // B9's volume curve: (0, 0, tangents 0 and 25), (0.1, 1.12, 0.145 and 0.145), (1, 1.25, 0.145 and 0).
        var curve = PartSoundData.Curve(new[] { "0 0 0 25", "0.1 1.12 0.145 0.145", "1.0 1.25 0.145 0" });
        Assert.Equal(25.0, curve[0].OutTangent);
        Assert.Equal(0.0, SoundRules.CurveValue(curve, 0.0, 1.0), Eps);
        Assert.Equal(1.12, SoundRules.CurveValue(curve, 0.1, 1.0), Eps);
        Assert.Equal(1.25, SoundRules.CurveValue(curve, 1.0, 1.0), Eps);
        // Half way up the first segment: h10 = 0.125 (times 0.1 * 25), h01 = 0.5 (times 1.12), h11 = -0.125 (times 0.1 * 0.145): linear would give 0.56.
        var half = 0.125 * 0.1 * 25.0 + 0.5 * 1.12 - 0.125 * 0.1 * 0.145;
        Assert.Equal(half, SoundRules.CurveValue(curve, 0.05, 1.0), Eps);
        Assert.True(half > 0.8);
        // Two-number keys have no tangents and stay straight lines.
        var plain = PartSoundData.Curve(new[] { "0 0", "1 1" });
        Assert.Equal(0.3, SoundRules.CurveValue(plain, 0.3, 1.0), Eps);
        // An infinite tangent holds the value until the next key.
        var step = PartSoundData.Curve(new[] { "0 0 0 Infinity", "0.5 1 Infinity 0" });
        Assert.Equal(0.0, SoundRules.CurveValue(step, 0.4, 1.0), Eps);
    }

    private const string TwoMode = "MODULE\n{\n name = MultiModeEngine\n primaryEngineID = Dry\n secondaryEngineID = Wet\n}\n"
        + "MODULE\n{\n name = ModuleEnginesFX\n engineID = Dry\n runningEffectName = run_dry\n}\n"
        + "MODULE\n{\n name = ModuleEnginesFX\n engineID = Wet\n runningEffectName = run_wet\n}\n";

    [Fact]
    public void ADualModeEngineMakesOnlyTheSoundOfItsActiveMode_AndAOneModuleEngineKeepsEveryVoice()
    {
        var def = Part(Group("run_dry", "c_dry", true) + Group("run_wet", "c_wet", true), TwoMode);
        var source = EngineSoundSource.From(def)!;
        Assert.Equal(new[] { 0, 1 }, source.Spec.Voices.Select(v => v.Mode).ToArray());
        string[] Clips(bool secondary)
        {
            var director = new FlightSoundDirector();
            var frame = director.Step(new[] { new EngineSoundInput("e", source, true, 1.0, Secondary: secondary) }, 1.0, 0.0, 0, 0);
            return frame.Loops.Select(l => l.Clip).ToArray();
        }
        Assert.Equal(new[] { "c_dry" }, Clips(false));
        Assert.Equal(new[] { "c_wet" }, Clips(true));

        // A one-module engine has no mode to pick: every voice is untagged and the loop sounds in either mode.
        var single = EngineSoundSource.From(Part(Group("running", "c_run", true), PlainFx))!;
        Assert.All(single.Spec.Voices, v => Assert.Equal(-1, v.Mode));
        var frame = new FlightSoundDirector().Step(new[] { new EngineSoundInput("e", single, true, 1.0, Secondary: true) }, 1.0, 0.0, 0, 0);
        Assert.Single(frame.Loops);
    }

    private static string Fmt(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private PartCatalogue Census(string root)
    {
        var catalogue = PartCatalogue.FromDatabase(Periapsis.Data.Content.ConfigDatabase.ForInstall(root)).Catalogue;
        var engines = 0;
        var silent = 0;
        foreach (var part in catalogue.Parts.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (!ExhaustRules.HasEngineModule(part))
                continue;
            engines++;
            var src = EngineSoundSource.From(part);
            var groups = part.SourceNode.Nodes.FirstOrDefault(n => n.Name == "EFFECTS")?.Nodes
                .Select(g => g.Name + "[" + string.Join(",", g.Nodes.Where(n => n.Name.StartsWith("AUDIO", StringComparison.Ordinal)).Select(n => n.Name)) + "]").ToList() ?? new List<string>();
            if (src is null)
            {
                silent++;
                _out.WriteLine($"SILENT {part.Name} file={part.SourceNode.SourceFile} effects={string.Join(" ", groups)}");
                continue;
            }
            var voices = string.Join(" | ", src.Spec.Voices.Where(v => v.Loop && PartSoundSpec.IsLoopRole(v.Role)).Select(v =>
            {
                var a = SoundRules.EngineLoop(v, 1.0);
                var b = SoundRules.EngineLoop(v, 0.5);
                return $"{v.Role}{(v.Mode >= 0 ? "/m" + v.Mode : "")}:{v.Group}:{v.Clip} vol1={Fmt(a.Volume)} vol.5={Fmt(b.Volume)} pit1={Fmt(a.Pitch)}";
            }));
            _out.WriteLine($"{part.Name} solid={src.IsSolid} loops=[{voices}] shots={src.Spec.Voices.Count(v => !v.Loop)}");
        }
        _out.WriteLine($"engines {engines}, silent {silent}");
        return catalogue;
    }

    private static PartSoundSpec Spec(PartCatalogue catalogue, string name) => EngineSoundSource.From(catalogue.Parts.Single(p => p.Name == name))!.Spec;

    [Fact]
    [Trait("Tier", "Install")]
    public void StockCensus_EveryEngineWithAnEffectsRunningGroupIsHeard()
    {
        if (KspCorpus.InstallRoot is not { } root)
            return;
        var catalogue = Census(root);
        // The Spark, the Twitch and the Cub name no group in their module and carry running, engage and disengage: they were silent before plan 1552.
        foreach (var name in new[] { "liquidEngineMini_v2", "smallRadialEngine_v2", "LiquidEngineRV-1" })
        {
            var spec = Spec(catalogue, name);
            Assert.Equal("sound_rocket_mini", spec.OfRole(SoundRole.Running).Single().Clip);
            Assert.NotEmpty(spec.OfRole(SoundRole.Engage));
            Assert.NotEmpty(spec.OfRole(SoundRole.Disengage));
        }
        foreach (var part in catalogue.Parts.Where(ExhaustRules.HasEngineModule))
        {
            var effects = part.SourceNode.Nodes.FirstOrDefault(n => n.Name == "EFFECTS");
            var hasRunning = effects?.Nodes.Any(g => g.Name == "running" && g.Nodes.Any(n => n.Name == "AUDIO_LOOP" || n.Name == "AUDIO")) ?? false;
            if (hasRunning)
                Assert.NotNull(EngineSoundSource.From(part));
        }
    }

    [ModFact("ReStock")]
    [Trait("Tier", "Install")]
    public void ModdedCensus_B9PodsAndTheDualModeEnginesAreHeardByMode()
    {
        var root = ModTier.RootRequired("ReStock");
        var catalogue = Census(root);
        var va1 = Spec(catalogue, "B9_Engine_VA1");
        Assert.NotEmpty(va1.OfRole(SoundRole.Running));
        Assert.NotEmpty(va1.OfRole(SoundRole.Power));
        // A part with two engine modes tags every voice with its mode: 0, 1 or untagged, never both modes' loops at once.
        foreach (var part in catalogue.Parts.Where(p => EngineModes.IsMultiMode(p) && EngineSoundSource.From(p) is not null))
        {
            var spec = EngineSoundSource.From(part)!.Spec;
            foreach (var secondary in new[] { false, true })
            {
                var loops = spec.OfMode(secondary).Where(v => v.Loop && PartSoundSpec.IsLoopRole(v.Role)).ToList();
                Assert.All(loops, v => Assert.True(v.Mode < 0 || v.Mode == (secondary ? 1 : 0)));
            }
        }
    }
}
