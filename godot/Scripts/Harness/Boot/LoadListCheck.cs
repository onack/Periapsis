// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>loadlist</c> scenario (plan 724, plan 2299): the Load Game list with games of every mode and long and short names, and the invalid games of plan 2299 (a
/// save with a part the install does not hold). Fails when a mode tag is not inside its box or the rows' columns (name button, tag, delete button) do not start at
/// the same x; when an invalid game is not marked and greyed; when Continue picks an invalid game; when its save point can be pressed; or when the list's call on
/// the largest save takes longer than <c>PERIAPSIS_MAIN_CHECK_LIMIT_MS</c> (default 20) on the main thread (the check's own cost is written as well).
/// Writes <c>harness-loadlist.json</c>, <c>loadlist.png</c> and <c>loadlist-save.png</c>. Arguments: <c>-install</c>, <c>-saves</c>, <c>-content-settings</c> (required), <c>-out</c>; the window size is
/// <c>PERIAPSIS_WINDOW_SIZE</c> or <c>--resolution</c>.
/// </summary>
public sealed partial class LoadListCheck : Node, IBootFlowCheck
{
    public const string Scenario = "loadlist";

    /// <summary>The part the invalid saves hold that no install has.</summary>
    private const string MissingPart = "zzPackFuelTank";

    private readonly Dictionary<string, object?> _report = new();
    private readonly List<string> _failures = new();
    private BootFlow _flow = null!;
    private string _outDir = "";
    private string _saves = "";
    private StartMenu? _menu;
    private int _frames;
    private int _stage;
    private int _stageFrame;
    private int _quietFrames;
    private bool _done;
    private string _validSlug = "";
    private string _brokenSlug = "";
    private string _bigSlug = "";

    public static LoadListCheck? Create(BootFlow flow, string[] args)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves))
        {
            GD.PushError("-harness loadlist needs -install <dir>, -saves <dir> and -content-settings <file>.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        Directory.CreateDirectory(saves);
        ContentRootSettingsStore.Save(ContentRootSettings.WithInstall(install), settings);
        var folder = new GameFolder(saves);
        folder.CreateGame("Alpha", "Sandbox");
        folder.CreateGame("Science run with a rather long name", "Science");
        folder.CreateGame("Career", "Career");
        folder.CreateGame("My very long career game name that cannot possibly fit in the list row at all", "Career");
        folder.CreateGame("B", "Science");
        // Plan 2299: a valid game with a save, then an invalid one (one part the install does not hold), then the largest save made (1200 parts in four vessels, all
        // of them missing). Continue passes over the two invalid games and picks the valid one.
        var valid = folder.CreateGame("Valid game", "Sandbox");
        folder.WriteSavePoint(valid, GameFolder.PersistentName, SaveText(Array.Empty<int>(), missing: false), new GameSave(100.0, 0, "Flight"));
        Thread.Sleep(50);
        var broken = folder.CreateGame("Broken game", "Sandbox");
        folder.WriteSavePoint(broken, GameFolder.PersistentName, SaveText(new[] { 2 }, missing: true), new GameSave(200.0, 0, "Flight"));
        Thread.Sleep(50);
        var big = folder.CreateGame("Largest save", "Sandbox");
        folder.WriteSavePoint(big, GameFolder.PersistentName, SaveText(new[] { 600, 200, 200, 200 }, missing: true), new GameSave(300.0, 0, "Flight"));
        Thread.Sleep(50);
        var outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir();
        Directory.CreateDirectory(outDir);
        return new LoadListCheck { _flow = flow, _outDir = outDir, _saves = saves, _validSlug = valid, _brokenSlug = broken, _bigSlug = big, _install = install };
    }

    private string _install = "";

    /// <summary>
    /// A save text with one vessel per entry of <paramref name="partsPerVessel"/> parts (a chain of parts). With <paramref name="missing"/> every part is
    /// <see cref="MissingPart"/>, a part no install holds; without it the parts are <c>zzStockPart</c> (use no vessel for a save that must be valid).
    /// </summary>
    private static string SaveText(int[] partsPerVessel, bool missing)
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var name = missing ? MissingPart : "zzStockPart";
        for (var v = 0; v < partsPerVessel.Length; v++)
        {
            var parts = new List<CraftAssemblyPart>();
            for (var i = 0; i < partsPerVessel[v]; i++)
            {
                var id = $"{name}_{v}_{i}";
                var parent = i == 0 ? null : $"{name}_{v}_{i - 1}";
                parts.Add(new CraftAssemblyPart(id, name, new Pose(new Vec3(0, -0.5 * i, 0), Quat.Identity), 100.0, ParentInstanceId: parent));
            }
            world.AddVessel(new RailsVessel(2, new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 100, 2), 100, "Vessel " + v),
                partNames: parts.ConvertAll(p => p.PartName), assemblyParts: parts);
        }
        world.SetUniversalTime(100);
        return world.ToFlightSaveText();
    }

    public void OnScreen(Control screen)
    {
        if (screen is StartMenu menu)
            _menu = menu;
    }

    public override void _Process(double delta)
    {
        if (_done || _menu is null)
            return;
        _frames++;
        try
        {
            switch (_stage)
            {
                case 0:
                    // The install's parts are read in the background: the invalid games are judged once they are there.
                    if (_menu.Validity?.Catalogue is null)
                    {
                        if (_frames > 6000)
                            throw new InvalidOperationException("the install's parts were not read in time");
                        return;
                    }
                    _menu.OpenLoad();
                    Advance();
                    return;
                case 1:
                    // The background checks must have answered and the list been drawn again (a few quiet frames after the last one).
                    _quietFrames = (_menu.Validity?.Pending ?? 0) > 0 ? 0 : _quietFrames + 1;
                    if (_frames - _stageFrame < 12 || _quietFrames < 6)
                    {
                        if (_frames > 6000)
                            throw new InvalidOperationException("the save checks did not finish in time");
                        return;
                    }
                    InspectGames();
                    _menu.SelectGame(_brokenSlug);
                    Advance();
                    return;
                case 2:
                    if (_frames - _stageFrame < 8)
                        return;
                    InspectSaves();
                    Finish();
                    return;
            }
        }
        catch (Exception ex)
        {
            _failures.Add($"threw {ex.GetType().Name}: {ex.Message}");
            Finish();
        }
    }

    private void Advance()
    {
        _stage++;
        _stageFrame = _frames;
    }

    private void InspectGames()
    {
        var rows = new List<Control>();
        foreach (var node in _menu!.FindChildren("Game_*", "HBoxContainer", true, false))
            rows.Add((Control)node);
        _report["rows"] = rows.Count;
        if (rows.Count < 5)
            _failures.Add($"expected 5 game rows, found {rows.Count}");
        var firstX = new double[4];
        var first = true;
        var lines = new List<string>();
        foreach (var row in rows)
        {
            var slug = row.Name.ToString()["Game_".Length..];
            var name = row.GetChild<Control>(0);
            var tag = row.FindChild("ModeTag_" + slug, true, false) as Control;
            var del = row.FindChild("Delete_" + slug, true, false) as Control;
            if (tag is null || del is null)
            {
                _failures.Add($"{slug}: tag or delete button missing");
                continue;
            }
            // the tag's box is the control that draws its background; the label inside must sit within it
            var box = tag.GetParent() as Control ?? tag;
            if (!ReferenceEquals(box, name))
                _failures.Add($"{slug}: the mode tag must sit inside the name button's box");
            var text = tag as Label ?? tag.FindChild("*", true, false) as Label;
            var textRect = text?.GetGlobalRect() ?? tag.GetGlobalRect();
            var boxRect = box.GetGlobalRect();
            var rowRect = row.GetGlobalRect();
            lines.Add($"{slug}: name x={name.GetGlobalRect().Position.X:0.#} w={name.Size.X:0.#} tag x={boxRect.Position.X:0.#} w={boxRect.Size.X:0.#} del x={del.GetGlobalRect().Position.X:0.#}");
            if (textRect.Position.X < boxRect.Position.X - 0.5f || textRect.End.X > boxRect.End.X + 0.5f)
                _failures.Add($"{slug}: the mode tag text ({textRect.Position.X:0.#}..{textRect.End.X:0.#}) is outside its box ({boxRect.Position.X:0.#}..{boxRect.End.X:0.#})");
            if (text is not null && text.GetMinimumSize().X > text.Size.X + 0.5f)
                _failures.Add($"{slug}: the mode tag text is wider than its label");
            if (boxRect.End.X > rowRect.End.X + 0.5f)
                _failures.Add($"{slug}: the tag box leaves the row");
            // columns: name button, tag box, delete button, right edge of the tag text
            var xs = new double[] { name.GetGlobalRect().Position.X, boxRect.Position.X, del.GetGlobalRect().Position.X, textRect.End.X };
            if (first)
            {
                xs.CopyTo(firstX, 0);
                first = false;
            }
            else
            {
                for (var i = 0; i < 4; i++)
                    if (Math.Abs(xs[i] - firstX[i]) > 0.5f)
                        _failures.Add($"{slug}: column {i} starts at x={xs[i]:0.#}, the first row's at {firstX[i]:0.#}");
            }
            // Plan 2299: an invalid game carries the mark; a game none of whose saves can be loaded is greyed.
            var marked = row.FindChild("MissingParts", true, false) is not null;
            var greyed = name is Button nameButton && nameButton.Disabled;
            var invalid = slug == _brokenSlug || slug == _bigSlug;
            if (invalid != marked)
                _failures.Add($"{slug}: marked {marked}, expected {invalid}");
            if (invalid != greyed)
                _failures.Add($"{slug}: greyed {greyed}, expected {invalid}");
            lines.Add($"{slug}: marked={marked} greyed={greyed}");
        }
        _report["rowsDetail"] = lines;
        if (!_menu.ContinueText.Contains("Valid game", StringComparison.Ordinal))
            _failures.Add($"Continue picks the wrong game: '{_menu.ContinueText}'");
        _report["continueText"] = _menu.ContinueText;
        _report["canContinue"] = _menu.CanContinue;
        MeasureChecks();
        _flow.SaveShot(Path.Combine(_outDir, "loadlist.png"));
    }

    /// <summary>
    /// Plan 2299: the cost of the check on the largest save. The check itself runs on a worker (a file read and parse of about 0.2 MB, 1200 parts): its time is
    /// written as <c>bigSaveCheckMs</c> (the parse alone as <c>bigSaveParseMs</c>). The main thread's part is the list's call, which must stay under
    /// <c>PERIAPSIS_MAIN_CHECK_LIMIT_MS</c> (default 20 ms; a failure otherwise).
    /// </summary>
    private void MeasureChecks()
    {
        var catalogue = _menu!.Validity?.Catalogue;
        if (catalogue is null)
            return;
        var path = Path.Combine(_saves, _bigSlug, GameFolder.PersistentName + ".sfs");
        var bytes = new FileInfo(path).Length;
        var (coldMs, parseMs, missingCount) = Task.Run(() =>
        {
            var watch = Stopwatch.StartNew();
            var missing = new SaveMissingPartsCache().MissingPartsOf(path, catalogue);
            var cold = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            SaveMissingParts.NamesMissing(File.ReadAllText(path), catalogue);
            return (cold, watch.Elapsed.TotalMilliseconds, missing.Count);
        }).GetAwaiter().GetResult();
        // The list's call on a save the cache does not know yet: a stat and a queued worker, no parse.
        var probe = new SaveValidity { Catalogue = catalogue };
        var watchMain = Stopwatch.StartNew();
        probe.MissingFor(path, _bigSlug);
        var mainMs = watchMain.Elapsed.TotalMilliseconds;
        _report["bigSaveBytes"] = bytes;
        _report["bigSaveParts"] = 1200;
        _report["bigSaveMissingNames"] = missingCount;
        _report["bigSaveCheckMs"] = Math.Round(coldMs, 2);
        _report["bigSaveParseMs"] = Math.Round(parseMs, 2);
        _report["mainThreadListCallMs"] = Math.Round(mainMs, 3);
        var limit = double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_MAIN_CHECK_LIMIT_MS"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var l) ? l : 20.0;
        if (mainMs > limit)
            _failures.Add($"the list's check of the largest save took {mainMs:0.#} ms on the main thread (limit {limit:0} ms)");
    }

    private void InspectSaves()
    {
        var button = _menu!.FindChild("Point_" + GameFolder.PersistentName, true, false) as Button;
        if (button is null)
        {
            _failures.Add("the invalid game's save point is not listed");
            return;
        }
        var markNode = button.FindChild("MissingParts", false, false) as Button;
        var mark = markNode is not null;
        _report["savePointDisabled"] = button.Disabled;
        _report["savePointMarked"] = mark;
        _report["savePointTooltip"] = markNode?.TooltipText ?? "";
        if (!button.Disabled || !mark)
            _failures.Add($"the invalid save point must be marked ({mark}) and greyed ({button.Disabled})");
        _flow.SaveShot(Path.Combine(_outDir, "loadlist-save.png"));
    }

    private void Finish()
    {
        _done = true;
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        File.WriteAllText(Path.Combine(_outDir, "harness-loadlist.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print($"[Periapsis.Godot] loadlist scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
