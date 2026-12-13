// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1617: a mod's immediate-mode window (OnGUI) through the GUI stand-in: Near Future Electrical's reactor control window, opened by the reactor's own
/// part-window event, recorded into the sim's model, and answered (power slider, on/off toggle, the advanced-controls button, a window drag).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModGuiWindowTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "NearFutureElectrical" };

    private readonly ITestOutputHelper _out;

    public ModGuiWindowTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private static void Step(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private void Dump(ExternalGuiWindow w)
    {
        _out.WriteLine($"window {w.Id} '{w.Title}' by {w.Owner} at {w.X:F0},{w.Y:F0} {w.Width:F0}x{w.Height:F0} drag={w.Draggable}");
        foreach (var e in w.Elements)
            _out.WriteLine($"  {e.Kind,-10} {e.X,6:F0} {e.Y,6:F0} {e.Width,5:F0}x{e.Height,-4:F0} '{e.Text}' v={e.Value:G4} [{e.Min:G4},{e.Max:G4}] key={e.Key} style={e.Style} tex={e.TextureName} clip={e.ClipIndex}");
    }

    [ModFact("NearFutureElectrical")]
    public void The_reactor_control_window_is_drawn_from_its_dll_and_answers_input()
    {
        var exceptions = new List<string>();
        var provider = CorpusCopy.Provider(new[] { "NearFutureElectrical" });
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
        };
        var (s, ids) = NearFutureReactorTests.Fly(provider, "reactor-0625");
        var id = ids[0];
        Assert.Empty(provider.GuiWindows());
        var toggle = s.GetAvailableActions(0, id).First(a => a.ActionId.EndsWith(":e:ShowReactorControl", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, id, toggle.ActionId));
        Step(s, 0.1);
        var w = provider.GuiWindows().Single(x => x.Owner.EndsWith("ReactorUI", StringComparison.Ordinal) && !x.Screen);
        Dump(w);
        foreach (var e in exceptions)
            _out.WriteLine("  [exception] " + e);
        Assert.Empty(exceptions);
        Assert.True(w.Draggable);
        // Plan 1795: the craft's part sits on its own stand-in vessel (the one in orbit), not always the active one.
        var reactor = provider.World!.Vessels.SelectMany(v => v.parts).SelectMany(p => p.Modules.Cast<PartModule>()).First(m => m.GetType().Name == "FissionReactor");
        float Field(string name) => Convert.ToSingle(reactor.GetType().GetField(name)!.GetValue(reactor));

        // The power slider: 0..100, showing the reactor's power setting.
        var power = w.Elements.Single(e => e.Kind == ExternalGuiKind.Slider && Math.Abs(e.Min) < 1e-9 && Math.Abs(e.Max - 100) < 1e-9);
        Assert.Equal(Field("CurrentPowerPercent"), power.Value, 3);
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Value, power.Key, 40));
        Assert.Equal(40f, Field("CurrentPowerPercent"), 3);
        Assert.Equal(40, provider.GuiWindows().Single(x => x.Id == w.Id && x.Owner == w.Owner).Elements.First(e => e.Key == power.Key).Value, 3);

        // The on/off toggle runs the converter's toggle action.
        var on = w.Elements.Single(e => e.Kind == ExternalGuiKind.Toggle && e.Text == "ON");
        var activeBefore = reactor.GetType().GetField("IsActivated")!.GetValue(reactor) is true;
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, on.Key));
        Assert.Equal(!activeBefore, reactor.GetType().GetField("IsActivated")!.GetValue(reactor) is true);

        // The advanced-controls button opens two more sliders (safety override 700..max temperature, warp limit).
        var advanced = w.Elements.Single(e => e.Kind == ExternalGuiKind.Button && e.Text.StartsWith("[+]", StringComparison.Ordinal));
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, advanced.Key));
        var w2 = provider.GuiWindows().Single(x => x.Id == w.Id && x.Owner == w.Owner);
        Dump(w2);
        var safety = w2.Elements.Single(e => e.Kind == ExternalGuiKind.Slider && Math.Abs(e.Min - 700) < 1e-9);
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Value, safety.Key, 1200));
        Assert.Equal(1200f, Field("CurrentSafetyOverride"), 3);

        // A drag moves the window, and the mod keeps the new position.
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Move, "", 30, -20, WindowId: w.Id, Owner: w.Owner));
        Step(s, 0.04);
        var w3 = provider.GuiWindows().Single(x => x.Id == w.Id && x.Owner == w.Owner);
        Assert.Equal(w.X + 30, w3.X, 3);
        Assert.Equal(w.Y - 20, w3.Y, 3);
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 1619: a text field takes typing with a cursor. The reactor's settings button opens its popup (a rename field and icon choices); a click focuses
    /// the field with the cursor at its end, then keys edit it as the head does (<see cref="ExternalGuiTextEdit"/>) and the mod keeps the result.
    /// </summary>
    [ModFact("NearFutureElectrical")]
    public void The_reactor_rename_field_takes_typing_with_a_cursor()
    {
        var exceptions = new List<string>();
        var provider = CorpusCopy.Provider(new[] { "NearFutureElectrical" });
        provider.Log = (k, t) =>
        {
            if (k == "Exception")
                exceptions.Add(t.Split('\n')[0]);
        };
        var (s, ids) = NearFutureReactorTests.Fly(provider, "reactor-0625");
        var toggle = s.GetAvailableActions(0, ids[0]).First(a => a.ActionId.EndsWith(":e:ShowReactorControl", StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(0, ids[0], toggle.ActionId));
        Step(s, 0.1);
        var w = provider.GuiWindows().Single(x => x.Owner.EndsWith("ReactorUI", StringComparison.Ordinal) && !x.Screen);
        // The small button beside the reactor's icon is its settings button.
        var settings = w.Elements.First(e => e.Kind == ExternalGuiKind.Button && e.ClipIndex >= 0 && e.Width <= 24 && string.IsNullOrEmpty(e.Text));
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, settings.Key));
        Step(s, 0.04);
        foreach (var x in provider.GuiWindows())
            Dump(x);
        ExternalGuiElement Field() => provider.GuiWindows().SelectMany(x => x.Elements).Single(e => e.Kind is ExternalGuiKind.TextField or ExternalGuiKind.TextArea); // the rename popup's is a text area
        var field = Field();
        Assert.Equal(-1, field.Value, 3); // not focused
        var original = field.Text;

        // A click focuses it, cursor at the end.
        provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, field.Key));
        Assert.Equal(original.Length, Field().Value, 3);

        // Home, type "A", End, backspace, type "Z": the edit the head makes from those keys.
        var (text, cursor) = (Field().Text, (int)Field().Value);
        void Send((string Text, int Cursor) edit)
        {
            (text, cursor) = edit;
            provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Text, field.Key, cursor, Text: text));
        }
        Send(ExternalGuiTextEdit.Apply(text, cursor, ExternalGuiTextEdit.EditKey.Home));
        Send(ExternalGuiTextEdit.Type(text, cursor, 'A'));
        Assert.Equal(1, Field().Value, 3);
        Send(ExternalGuiTextEdit.Apply(text, cursor, ExternalGuiTextEdit.EditKey.End));
        Send(ExternalGuiTextEdit.Apply(text, cursor, ExternalGuiTextEdit.EditKey.Backspace));
        Send(ExternalGuiTextEdit.Type(text, cursor, 'Z'));
        Step(s, 0.04);
        var expected = "A" + original[..^1] + "Z";
        _out.WriteLine($"'{original}' -> '{Field().Text}' cursor {Field().Value}");
        Assert.Equal(expected, Field().Text);
        Assert.Equal(expected.Length, Field().Value, 3);
        Assert.Empty(exceptions);
    }
}
