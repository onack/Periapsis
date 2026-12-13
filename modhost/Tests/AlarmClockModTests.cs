// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Mod.AlarmClock;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1642: the alarm-clock mod (TriggerTech's KerbalAlarmClock.dll) from its own DLL, with its dependencies (the toolbar wrapper and the
/// click-through blocker): it runs in flight and in the space centre, its window opens from its toolbar button, an alarm added through its own API
/// fires on time under warp and is kept in its scenario's save; and the stock alarm-clock disabler turns our own alarm clock off.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class AlarmClockModTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "TriggerTech" };

    internal static readonly string[] Folders = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "TriggerTech" };

    private readonly ITestOutputHelper _out;

    public AlarmClockModTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private (NativeModuleProvider Provider, List<string> Exceptions) Provider(params string[] extra)
    {
        var folders = Folders.Concat(extra).ToArray();
        var exceptions = new List<string>();
        var provider = CorpusCopy.Provider(folders);
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
            else if (Environment.GetEnvironmentVariable("PERIAPSIS_TEST_MODLOG") == "1")
                _out.WriteLine($"[{k}] {t.Split('\n')[0]}");
        };
        return (provider, exceptions);
    }

    private void Dump(ExternalGuiWindow w) =>
        _out.WriteLine($"window '{w.Title}' owner={w.Owner} screen={w.Screen} {w.Width:F0}x{w.Height:F0} {w.Elements.Count} elements: "
            + string.Join(" | ", w.Elements.Select(e => e.Text).Where(t => t.Length > 0).Take(16)));

    private void Report(NativeModuleProvider provider, List<string> exceptions)
    {
        foreach (var g in provider.Digest.Groups)
            _out.WriteLine($"  [exception] x{g.Count} {g.Type} at {g.Site} (mod frame {g.ModFrame})\n{g.FirstText}");
        Assert.Empty(exceptions);
    }

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "TriggerTech")]
    public void The_alarm_clock_runs_in_flight_and_its_window_opens()
    {
        var (provider, exceptions) = Provider();
        var (s, _) = NearFutureReactorTests.Fly(provider, "fuelTankSmallFlat");
        Step(s, 1.0);
        foreach (var b in provider.ToolbarButtons())
            _out.WriteLine($"button {b.Key} owner={b.Owner} tex='{b.TextureName}' on={b.On}");
        foreach (var w in provider.GuiWindows())
            Dump(w);
        Assert.Contains(provider.ToolbarButtons(), b => b.TextureName.StartsWith(ExternalTextures.Prefix, StringComparison.Ordinal)); // icons loaded from files have pixels
        Assert.True(OpenByToolbar(provider, () => Step(s, 0.1), "KerbalAlarmClock.KACFlight") is { } kacWindow && kacWindow.Elements.Any(e => e.Text.Replace('\n', ' ') == "Alarm List"));
        Report(provider, exceptions);
    }

    /// <summary>Presses each toolbar button in turn until a window of <paramref name="owner"/> shows; returns it (the button is left on).</summary>
    private ExternalGuiWindow? OpenByToolbar(NativeModuleProvider provider, Action step, string owner)
    {
        foreach (var b in provider.ToolbarButtons())
        {
            provider.ToolbarPress(b.Key);
            step();
            if (provider.GuiWindows().FirstOrDefault(w => w.Owner == owner && !w.Screen) is { } found)
            {
                _out.WriteLine($"button {b.Key} opened:");
                Dump(found);
                return found;
            }
            provider.ToolbarPress(b.Key);
            step();
        }
        return null;
    }

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "TriggerTech")]
    public void The_alarm_clock_runs_in_the_space_centre_and_its_window_opens()
    {
        var (provider, exceptions) = Provider();
        ExternalModules.Provider = provider;
        provider.EnterScene(ExternalScene.SpaceCentre);
        for (var i = 0; i < 15; i++)
            provider.SceneStep(1.0 / 30.0);
        var w = OpenByToolbar(provider, () =>
        {
            for (var i = 0; i < 3; i++)
                provider.SceneStep(1.0 / 30.0);
        }, "KerbalAlarmClock.KACSpaceCenter");
        Assert.NotNull(w);
        // Plan 2010: the header label is 65 units wide and its style wraps, so its words may sit on two lines.
        Assert.Contains(w!.Elements, e => e.Text.Replace('\n', ' ') == "Alarm List");
        Report(provider, exceptions);
    }

    private static Type KacType(NativeModuleProvider provider) =>
        provider.Loader!.Assemblies.Single(a => a.GetName().Name == "KerbalAlarmClock").GetType("KerbalAlarmClock.KerbalAlarmClock", true)!;

    private static object? Alarm(NativeModuleProvider provider, string id)
    {
        var list = KacType(provider).GetField("alarms", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null) as System.Collections.IEnumerable;
        foreach (var a in list!)
            if ((string?)a.GetType().GetField("ID")?.GetValue(a) == id)
                return a;
        return null;
    }

    private static bool Triggered(object alarm) =>
        alarm.GetType().GetField("Triggered", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(alarm) is true;

    /// <summary>An alarm made through the mod's own API (the one other mods call) fires when the clock passes it under warp, and its scenario saves it.</summary>
    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "TriggerTech")]
    public void An_alarm_fires_on_time_under_warp_and_is_saved()
    {
        var (provider, exceptions) = Provider();
        var (s, _) = NearFutureReactorTests.Fly(provider, "fuelTankSmallFlat");
        Step(s, 1.0);
        var kac = KacType(provider);
        var api = kac.GetField("APIInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null);
        Assert.NotNull(api);
        var create = kac.GetMethod("CreateAlarm", BindingFlags.Instance | BindingFlags.Public)!;
        var type = create.GetParameters()[0].ParameterType;
        var start = Planetarium.GetUniversalTime();
        var at = start + 300;
        var id = (string)create.Invoke(api, new[] { Enum.Parse(type, "Raw"), "Periapsis test alarm", (object)at })!;
        _out.WriteLine($"alarm {id} at UT {at:F1} (now {start:F1})");
        var alarm = Alarm(provider, id)!;
        Assert.NotNull(alarm);

        // Warp at 10x (each step 2 s of game time): not triggered before its time, triggered within one step after it.
        double? firedAt = null;
        for (var i = 0; i < 400 && firedAt is null; i++)
        {
            var before = Planetarium.GetUniversalTime();
            s.Step(2.0, 10);
            var now = Planetarium.GetUniversalTime();
            if (Triggered(alarm))
            {
                firedAt = now;
                Assert.True(before < at + 1e-6 || now >= at, "triggered before its time");
                Assert.True(now >= at - 1e-6, $"triggered at {now:F1}, before {at:F1}");
            }
        }
        _out.WriteLine($"fired at UT {firedAt:F1} (alarm {at:F1}); now stand-in {Planetarium.GetUniversalTime():F1}, session {s.World.UniversalTime:F1}");
        if (firedAt is null)
        {
            string Show(object? o)
            {
                try
                {
                    return o?.GetType().GetProperty("UT")?.GetValue(o)?.ToString() ?? o?.ToString() ?? "null";
                }
                catch (Exception e)
                {
                    return "!" + e.GetType().Name;
                }
            }
            foreach (var f in alarm.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                _out.WriteLine($"  alarm.{f.Name} = {Show(f.GetValue(alarm))}");
            var gs = kac.Assembly.GetType("KerbalAlarmClock.KACWorkerGameState")!;
            foreach (var p in gs.GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(p => p.Name.Contains("Time") || p.Name.Contains("Scene")))
                _out.WriteLine($"  state.{p.Name} = {Show(p.GetValue(null))}");
            foreach (var f in gs.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(p => p.Name.Contains("Time") || p.Name.Contains("Scene")))
                _out.WriteLine($"  state.{f.Name} = {Show(f.GetValue(null))}");
        }
        Assert.NotNull(firedAt);
        Assert.True(firedAt!.Value - at <= 2.0 + 1e-6, $"fired {firedAt - at:F1} s late");

        // Plan 1653: the alarm's warp kill reaches the session (and so the head's own rate), not only the stand-in.
        var killed = false;
        for (var i = 0; i < 5 && !killed; i++)
        {
            killed = s.TakeWarpKillRequest();
            if (!killed)
                s.Step(2.0, 10);
        }
        _out.WriteLine($"warp kill reached the session: {killed}");
        Assert.True(killed, "the alarm's warp stop did not reach the session");

        // The scenario keeps the alarm.
        var saved = ((IExternalModuleProvider)provider).SaveScenarios() ?? "";
        _out.WriteLine(saved.Length > 1500 ? saved[..1500] : saved);
        Assert.Contains("Periapsis test alarm", saved);
        Report(provider, exceptions);

        // A new game session loads the saved scenario: the alarm is back in the mod's list.
        ExternalModules.Provider = null;
        var (again, exceptions2) = Provider();
        ((IExternalModuleProvider)again).LoadScenarios(saved);
        var (s2, _) = NearFutureReactorTests.Fly(again, "fuelTankSmallFlat");
        Step(s2, 0.5);
        var back = Alarm(again, id);
        Assert.NotNull(back);
        Assert.Equal("Periapsis test alarm", back!.GetType().GetField("Name", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(back));
        Report(again, exceptions2);
    }

    /// <summary>The stock alarm-clock disabler, with the alarm clock it hands the toolbar slot to, turns our own (stock-style) alarm clock off; without it ours stays on.</summary>
    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "TriggerTech", Skip = "Plan 1807 (owner decision): the disabler's addon is present but not started, so its patches never install and ours stays on. Open: the owner decides whether the disabler's effect must come back without its addon.")]
    public void The_stock_alarm_clock_disabler_turns_ours_off()
    {
        var (plain, _) = Provider();
        var (s0, _) = NearFutureReactorTests.Fly(plain, "fuelTankSmallFlat");
        Step(s0, 0.2);
        Assert.False(plain.StockClockDisabled);
        Assert.False(AlarmClockMod.Disabled);

        var (provider, exceptions) = Provider("StockAlarmClockDisabler");
        var (s, _) = NearFutureReactorTests.Fly(provider, "fuelTankSmallFlat");
        Step(s, 0.2);
        foreach (var r in HarmonyLib.Harmony.PeriapsisPatches.Where(p => p.Patch.StartsWith("StockAlarmClockDisabler", StringComparison.Ordinal)))
            _out.WriteLine("patch " + r);
        Assert.True(provider.StockClockDisabled);
        Assert.True(AlarmClockMod.Disabled);
        // Our clock fires nothing while it is off: an alarm 10 s ahead does not fire across a minute.
        var alarm = s.AddManualAlarm("ours", 10);
        Step(s, 1.0);
        s.Step(60, 1);
        Assert.Empty(s.TakeFiredAlarms());
        _out.WriteLine($"our alarm {alarm.Title} kept, not fired");
        Report(provider, exceptions);
    }
}
