// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Periapsis.Data.Content;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Diagnostics;
using Periapsis.Sim.Math;
using Periapsis.Sim.Save;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>editor</c> scenario (plan 274): builds a fixed test craft in the vessel editor through the input a player gives (catalogue buttons pressed, the cursor moved with
/// pushed mouse events, left clicks, X and R pressed as key events, the symmetry bar's buttons), saves it into the temp game's Ships folder, loads it back, and launches it.
/// The craft is the one the Unity harness builds through the Unity editor's placement controller (<c>PeriapsisHarness.EditorScriptedBuild</c>): a pod, a tank and an engine
/// stacked; three radial decouplers and three boosters round the tank (Mirror x3); a mirror pair of fins (Radial x2); one panel on the pod. Every aim is a ray from a
/// camera 7 m from a target point of the craft, the same rays the Unity script casts, so the two heads should store the same poses.
/// Checks: the shared hover rules snap where they should; the saved <c>.craft</c> matches the Unity baseline file given with <c>-compare</c> (1e-4); the file loads
/// back to an equal draft; a part picked off the craft goes back on cancel, a copy leaves the original; the Unity baseline loads here to an equal draft; launching the saved
/// file stands the same number of parts on the pad. A short run in the spaceplane hangar checks the rotated root: the same two-part stack stores the same poses.
/// With <c>editor-staging</c> (plan 275) the build is followed by the staging column and the crew window, see <c>EditorCheck.Staging.cs</c>.
/// Arguments: <c>-install</c>, <c>-saves</c>, <c>-content-settings</c> (required, as for <c>hub</c>), <c>-compare &lt;unity .craft&gt;</c>, <c>-out</c>. Writes
/// <c>harness-editor.json</c> and <c>editor-*.png</c>. Exit 1 on a failed check.
/// </summary>
public sealed partial class EditorCheck : Node, IBootFlowCheck
{
    public const string Scenario = "editor";

    /// <summary>The staging and crew scenario (plan 275, <c>EditorCheck.Staging.cs</c>): the same build, then the staging column and the crew window.</summary>
    public const string StagingScenario = "editor-staging";

    /// <summary>The gizmo, part window and interior scenario (plan 276, <c>EditorCheck.Gizmo.cs</c>).</summary>
    public const string GizmoScenario = "editor-gizmo";

    private const int GapFrames = 3;
    private const double TimeoutSeconds = 600.0;
    /// <summary>Plan 1693: the wall-clock budget of the whole scenario (boot included); the autopilot ascent sets its own, longer one.</summary>
    private double _timeoutSeconds = TimeoutSeconds;

    // Plan 1821: a scenario whose frames stop (the main loop blocked inside a step's action, a launch that never returns) never reached its own
    // timeout, which counts frames. A watchdog thread notices no frame for StallSeconds of wall time, says which step stopped, and ends the process.
    // Plan 1924: the limit is 90 s unless -harness-stall <seconds> or PERIAPSIS_HARNESS_STALL_S says otherwise (a Kopernicus body load under load).
    private static readonly double StallSeconds = HarnessStallSetting.Resolve(OS.GetCmdlineUserArgs(), System.Environment.GetEnvironmentVariable(HarnessStallSetting.EnvironmentName));
    private long _lastTickTimestamp;
    private System.Threading.Timer? _stallWatchdog;
    // Plan 1706: the part sweep's presses wait for their effects (see EditorCheck.ModParts.cs), so it sets this longer budget.
    private const double PartSweepTimeoutSeconds = 1500.0;
    // Plan 2212: the part sweep fails when no step has advanced for this long, not after a fixed total. A sweep on a loaded machine ran past
    // the 1500 s total at step 1945 of 1949 while still moving; a hung step still fails here, and the report says how far it got.
    private const double PartSweepStallSeconds = 300.0;
    /// <summary>Plan 2212: when above zero, the scenario fails after this long with no step advancing (instead of <c>_timeoutSeconds</c> in total).</summary>
    private double _stallSeconds;
    /// <summary>Plan 2212: the scenario clock when the current step started (a step that advances resets it).</summary>
    private double _stepStartedSeconds;
    /// <summary>Plan 2212: the longest step so far, in seconds (reported as <c>progress.longestStepSeconds</c>).</summary>
    private double _longestStepSeconds;
    private const double AimDistance = 7.0;
    private const double Tolerance = 1e-4;
    private const string GameName = "Editor harness game";
    private const string ShipName = "Plan274 Baseline";

    private BootFlow _flow = null!;
    private string _outDir = "";
    private string? _comparePath;
    private string? _compareStagedPath;
    private bool _stagingMode;
    private bool _gizmoMode;
    private StartMenu? _menu;
    private int _frames;
    private int _wait;
    private int _step;
    private double _seconds;
    private double _stepSeconds;
    private bool _finished;
    private readonly Dictionary<string, object?> _report = new();
    private readonly List<string> _failures = new();
    private readonly List<Func<bool>> _script = new();
    private readonly List<string> _log = new();
    private string? _savedPath;
    private EditorAssemblyDraft? _builtCopy;
    private Vec3 _aimTarget;
    private int _launchParts;
    private double _launchMass;
    private PartCatalogue _catalogue = null!;

    /// <summary>Builds the check; null (with the reason printed) when an argument it needs is missing or the install is not valid.</summary>
    public static EditorCheck? Create(BootFlow flow, string[] args, bool staging = false, bool gizmo = false, bool plane = false, bool nodes = false, bool catalogue = false, bool light = false, bool symmetry = false, bool links = false, bool flags = false, bool fixes = false, bool actionGroups = false, bool variants = false, bool stack = false, bool tools = false, bool tech = false, bool perf = false, bool robotics = false, bool inventory = false, bool fairing = false, bool attach = false, bool ambient = false, bool camera = false, bool partMods = false, bool missingParts = false, bool subassembly = false, bool toolbar = false, bool looseParts = false, bool seeThrough = false, bool unsaved = false, bool railPlacement = false)
    {
        var install = FlowCheckInput.Arg(args, "-install");
        var settings = FlowCheckInput.Arg(args, "-content-settings");
        var saves = FlowCheckInput.Arg(args, "-saves");
        if (string.IsNullOrWhiteSpace(install) || string.IsNullOrWhiteSpace(settings) || string.IsNullOrWhiteSpace(saves))
        {
            GD.PushError("-harness editor needs -install <dir>, -saves <dir> and -content-settings <file>: it never runs against the player's own settings or games.");
            return null;
        }
        if (!InstallValidator.Validate(install).IsValid)
        {
            GD.PushError($"-install '{install}' is not a valid install folder.");
            return null;
        }
        var check = new EditorCheck
        {
            _flow = flow,
            _outDir = FlowCheckInput.Arg(args, "-out") ?? OS.GetUserDataDir(),
            _comparePath = FlowCheckInput.Arg(args, "-compare"),
            _compareStagedPath = FlowCheckInput.Arg(args, "-compare-staged"),
            _stagingMode = staging,
            _gizmoMode = gizmo,
            _planeMode = plane,
            _nodesMode = nodes,
            _catalogueMode = catalogue,
            _lightMode = light,
            _symmetryMode = symmetry,
            _linksMode = links,
            _pairLines = FlowCheckInput.Arg(args, "-pairlines") is not null,
            _flagsMode = flags,
            _fixesMode = fixes,
            _gearMethod = FlowCheckInput.Arg(args, "-gear-method") == "1" ? 1 : 0,
            _gearOnly = FlowCheckInput.Arg(args, "-gear-only") is not null,
            _mountsOnly = FlowCheckInput.Arg(args, "-mounts-only") is not null,
            // Topic-named flags (-geartwin, -elevon, -reflection, -shroud) are the names to use; the plan-numbered ones stay as aliases.
            _sym633 = FlowCheckInput.Arg(args, "-geartwin") ?? FlowCheckInput.Arg(args, "-sym633"),
            _elevon665 = FlowCheckInput.Arg(args, "-elevon") ?? FlowCheckInput.Arg(args, "-elevon665"),
            _sym638 = FlowCheckInput.Arg(args, "-reflection") ?? FlowCheckInput.Arg(args, "-sym638"),
            _shroud775 = FlowCheckInput.Arg(args, "-shroud") ?? FlowCheckInput.Arg(args, "-shroud775"),
            _shroud775Shots = FlowCheckInput.Arg(args, "-shroud775-shots") ?? "",
            _p754 = FlowCheckInput.Arg(args, "-p754"),
            _p764 = FlowCheckInput.Arg(args, "-p764"),
            _shotSuffix = FlowCheckInput.Arg(args, "-gear-suffix") ?? "",
            _actionGroupsMode = actionGroups,
            _variantsMode = variants,
            _roboticsMode = robotics,
            _inventoryMode = inventory,
            _stackMode = stack,
            _fairingMode = fairing,
            _seeThroughMode = seeThrough,
            _attachMode = attach,
            _ambientMode = ambient,
            _cameraMode = camera,
            _partModsMode = partMods,
            _missingPartsMode = missingParts,
            _subassemblyMode = subassembly,
            _toolbarMode = toolbar,
            _looseMode = looseParts,
            _unsavedMode = unsaved,
            _railPlacementMode = railPlacement,
            _partModsStack = FlowCheckInput.Arg(args, "-mods-stack"),
            _partModsB9 = FlowCheckInput.Arg(args, "-mods-b9") is not null,
            _partModsLimit = int.TryParse(FlowCheckInput.Arg(args, "-mods-parts"), out var modsParts) ? modsParts : int.MaxValue,
            _toolsMode = tools,
            _techMode = tech,
            _perfMode = perf,
            _perfCraft = FlowCheckInput.Arg(args, "-perf-craft"),
            _installPath = install,
            _compareGizmoPath = FlowCheckInput.Arg(args, "-compare-gizmo"),
        };
        Directory.CreateDirectory(check._outDir);
        Directory.CreateDirectory(saves);
        ContentRootSettingsStore.Save(ContentRootSettings.WithInstall(install), settings);
        check._report["savesRoot"] = Path.GetFullPath(saves);
        check._report["contentSettingsFile"] = Path.GetFullPath(settings);
        check._report["comparePath"] = check._comparePath;
        check._report["compareStagedPath"] = check._compareStagedPath;
        return check;
    }

    public void OnScreen(Control screen)
    {
        if (screen is StartMenu menu && _menu is null)
            _menu = menu;
    }

    public override void _Process(double delta)
    {
        try
        {
            Tick(delta);
        }
        catch (Exception ex)
        {
            GD.PushError($"[Periapsis.Godot] editor scenario step {_step} failed: {ex}");
            Fail($"step {_step} threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Tick(double delta)
    {
        if (_finished)
            return;
        System.Threading.Interlocked.Exchange(ref _lastTickTimestamp, System.Diagnostics.Stopwatch.GetTimestamp());
        _stallWatchdog ??= new System.Threading.Timer(_ => StallCheck(), null, 15000, 15000);
        _frames++;
        _seconds += delta;
        _stepSeconds += delta;
        CatalogueFrame(delta);
        LightFrame(delta);
        PerfFrame(delta);
        if (PartSweepLostCraft()) // Plan 1727: the part sweep fails at once when its craft is destroyed or loses its command part
            return;
        if (_script.Count == 0)
        {
            // Plan 350: the flags scenario starts at the New Game page's flag picker; the game is created once it is done.
            if (_flagsMode && FlagsMenuStep())
                return;
            // Plan 1644: -mods-roundtrip resume continues the game the play run made instead of making one.
            if (RoundTripPhase == "resume")
            {
                if (!RoundTripResumeMenuStep())
                    BuildScript();
                return;
            }
            // Plan 1639: -mods-career makes a career game (EditorCheck.ModCareer.cs). Plan 2055: -mods-tweakscale-career makes one for the TweakScale check alone.
            if ((FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-career") is not null || FlowCheckInput.Arg(OS.GetCmdlineUserArgs(), "-mods-tweakscale-career") is not null)
                && ModsCareerMenuStep())
                return;
            if (_menu is not null && _frames >= 6)
            {
                _report["gameSettingsFile"] = _flow.Settings.Path;
                _menu.CreateGame(GameName);
                BuildScript();
            }
            return;
        }
        if (_stallSeconds > 0 ? _seconds - _stepStartedSeconds > _stallSeconds : _seconds > _timeoutSeconds)
        {
            // Plan 1821: a stalled step says which step it is and leaves a picture of the screen.
            Shot("harness-timeout.png");
            Fail(_stallSeconds > 0
                ? $"no step of the scenario advanced for {_seconds - _stepStartedSeconds:F0} s (limit {_stallSeconds:F0} s; stopped at step {_step + 1} of {_script.Count}, source {StepSource(_step)}, {_stepSeconds:F0} s in that step)"
                : $"the scenario did not finish in time (stopped at step {_step + 1} of {_script.Count}, source {StepSource(_step)}, {_stepSeconds:F0} s in that step)");
            return;
        }
        if (_wait > 0)
        {
            _wait--;
            return;
        }
        if (_step >= _script.Count)
        {
            Finish();
            return;
        }
        if (_script[_step]())
        {
            _step++;
            _longestStepSeconds = Math.Max(_longestStepSeconds, _stepSeconds);
            _stepStartedSeconds = _seconds;
            _stepSeconds = 0;
            _wait = GapFrames;
        }
    }

    // ---- the script ---------------------------------------------------------------------------------------------------------------

    private Boot? Flight => _flow.Flight;
    private VesselEditor Editor => Flight!.ActiveEditor!;

    // Plan 1974: each step remembers the source line that added it, so a stall or timeout names the step (file:line), not only its number.
    private readonly List<string> _scriptSources = new();

    private void Add(Func<bool> step, [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        _script.Add(step);
        _scriptSources.Add(Path.GetFileName(file) + ":" + line);
        if (_script.Count == 1)
            _stepStartedSeconds = _seconds; // Plan 2212: the first step's stall clock starts when the script is built
    }

    private void Do(Action action, [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => Add(() =>
    {
        action();
        return true;
    }, file, line);

    /// <summary>The source line (file:line) of the step at <paramref name="index"/>, or "?" past the script's end.</summary>
    private string StepSource(int index) => index >= 0 && index < _scriptSources.Count ? _scriptSources[index] : "?";

    private void BuildScript()
    {
        // The hub: wait until it is up (the session frozen, the home body there).
        Add(() => Flight is { HubActive: true } && _frames > 10 && Flight.Hub is not null && Flight.Session is not null);
        Do(() => _report["hubVessels"] = Flight!.Session!.VesselCount);

        if (_fixesMode)
        {
            AddFixesScript();
            return;
        }

        if (_actionGroupsMode)
        {
            AddActionGroupsScript();
            return;
        }

        if (_flagsMode)
        {
            AddFlagsScript();
            return;
        }

        if (_variantsMode)
        {
            AddVariantsScript();
            return;
        }

        if (_roboticsMode)
        {
            AddRoboticsScript();
            return;
        }

        if (_inventoryMode)
        {
            AddInventoryScript();
            return;
        }

        if (_seeThroughMode)
        {
            AddSeeThroughScript();
            return;
        }

        if (_fairingMode)
        {
            AddFairingScript();
            return;
        }

        if (_attachMode)
        {
            AddAttachScript();
            return;
        }

        if (_ambientMode)
        {
            AddAmbientScript();
            return;
        }

        if (_cameraMode)
        {
            AddCameraScript();
            return;
        }

        if (_partModsMode)
        {
            AddPartModsScript();
            return;
        }

        if (_missingPartsMode)
        {
            AddMissingPartsScript();
            return;
        }

        if (_unsavedMode)
        {
            AddUnsavedScript();
            return;
        }

        if (_railPlacementMode)
        {
            AddRailPlacementScript();
            return;
        }

        if (_toolbarMode)
        {
            AddToolbarScript();
            return;
        }

        if (_subassemblyMode)
        {
            AddSubassemblyScript();
            return;
        }

        if (_looseMode)
        {
            AddLooseScript();
            return;
        }

        if (_stagingMode)
        {
            OpenAndWait(CraftFacility.Vab);
            AddBuild();
            AddStagingScript();
            return;
        }

        if (_lightMode)
        {
            AddLightScript();
            return;
        }

        if (_catalogueMode)
        {
            AddCatalogueScript();
            return;
        }

        if (_techMode)
        {
            AddTechScript();
            return;
        }

        if (_symmetryMode)
        {
            AddSymmetryScript();
            return;
        }

        if (_perfMode)
        {
            AddPerfScript();
            return;
        }

        if (_toolsMode)
        {
            AddToolsScript();
            return;
        }

        if (_stackMode)
        {
            AddStackScript();
            return;
        }

        if (_linksMode)
        {
            AddLinksScript();
            return;
        }

        if (_nodesMode)
        {
            OpenAndWait(CraftFacility.Vab);
            AddNodesScript();
            return;
        }

        if (_planeMode)
        {
            AddPlaneScript();
            return;
        }

        if (_gizmoMode)
        {
            // Plan 1455: the Unity editor's numbers are the first tier's rooms, so the assembly building's interior is measured at tier 1 first (empty draft), then the game's own tier is used.
            Do(() => System.Environment.SetEnvironmentVariable(VesselEditor.TierVariable, "1"));
            OpenAndWait(CraftFacility.Vab);
            Do(() => InteriorChecks("Vab", Editor));
            Do(() => Flight!.CloseEditor());
            Do(() => Flight!.ForgetEditors());
            Do(() => System.Environment.SetEnvironmentVariable(VesselEditor.TierVariable, null));
            OpenAndWait(CraftFacility.Vab);
            AddBuild();
            AddGizmoScript();
            return;
        }

        // 1. The spaceplane hangar: a two-part stack, as a check on the root's quarter turn.
        OpenAndWait(CraftFacility.Sph);
        Do(() => Shot("editor-sph-empty.png"));
        AddSphStack();
        Do(() => Shot("editor-sph-stack.png"));
        // Plan 670: a plane saved in the hangar gets a craft picture on the same plain backdrop (the craft list shows it with the VAB's below).
        Do(() => Check(Editor.LoadFile(Path.Combine(_installPath, "Ships", "SPH", "Aeris 4A.craft")), "the Aeris 4A must load for its thumbnail"));
        Add(() => _stepSeconds > 0.3);
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.SetShipName(SphShipName);
            Editor.TopBar.SaveButton!.EmitSignal(BaseButton.SignalName.Pressed);
            _sphSavedPath = Path.Combine(new GameFolder(_flow.SavesRoot).ShipsSphPath(Flight!.ActiveGameSlug!), SphShipName + ".craft");
        });
        Add(() => ThumbnailCapture.Pending == 0 && _stepSeconds > 0.5);
        Do(() => Check(CraftThumbnails.PathFor(_sphSavedPath!) is { } p && File.Exists(p), "the plane's thumbnail must be written"));
        Do(() => Flight!.CloseEditor());

        // 2. The assembly building: the full build.
        OpenAndWait(CraftFacility.Vab);
        Do(() =>
        {
            Check(Editor.Draft.Entries.Count == 0, "the assembly building starts with an empty draft");
            _report["vabDefaultMethod"] = Editor.Draft.ToolMethod.ToString();
            _report["vabCatalogueCategories"] = Editor.Catalogue.Categories.ToArray();
            var counts = new Dictionary<string, int>();
            foreach (var category in Editor.Catalogue.Categories)
            {
                Editor.Catalogue.SelectCategory(category);
                counts[category] = Editor.Catalogue.ListedPartNames.Count;
            }
            Editor.Catalogue.SelectCategory(Editor.Catalogue.Categories[0]);
            _report["vabCatalogueCounts"] = counts;
            _report["vabCatalogueParts"] = counts.Values.Sum();
            Shot("editor-empty.png");
            ReadCorner("editor-empty"); // Plan 2041: what is drawn in the top-left corner (the blue pixel)
        });
        AddBuild();
        Do(() => SaveBuilt());
        Do(() => Shot("editor-built.png"));
        AddThumbnailChecks();
        Do(() => CompareWithUnity());
        Do(() => CheckLoadBack());
        Do(() => Shot("editor-loaded.png"));
        AddPickChecks();
        Do(() => CheckLoadUnity());
        Do(() => Shot("editor-unity-craft.png"));
        Do(() => ReloadBuilt());
        AddCentresAndAutosave();
        AddLaunch();
    }

    // ---- editor access and input ---------------------------------------------------------------------------------------------------

    private void Open(CraftFacility facility)
    {
        var editor = Flight!.OpenEditor(facility);
        _catalogue = editor?.PartCatalogue ?? _catalogue;
        Check(editor is not null, $"the {facility} editor must open from the hub");
        _report[facility + "EditorOpened"] = editor is not null;
        _report[facility + "HubViewHidden"] = !Flight.Hub!.View.Visible;
    }

    /// <summary>
    /// Opens a building's editor and waits for its interior (plan 276): the room moves the assembly origin to the build volume's centre height when it is ready, so every aim point must be taken
    /// after that. The wait is the extraction on a worker and the object tree under the frame budget.
    /// </summary>
    private void OpenAndWait(CraftFacility facility)
    {
        Do(() => Open(facility));
        Add(() =>
        {
            if (Editor.InteriorReady)
                return true;
            if (_stepSeconds > 120)
            {
                Fail($"the {facility} interior was not ready after 120 s");
                return true;
            }
            return false;
        });
        Do(() => _report[facility + "InteriorSeconds"] = Math.Round(Editor.Interior.ReadySeconds, 2));
    }

    private Viewport View => GetViewport();

    /// <summary>
    /// Puts the camera 7 m from <paramref name="target"/> along <paramref name="fromDirection"/> (assembly frame, as the Unity script does), looking at it, and moves the
    /// cursor to where the target is on screen: the ray through the cursor is the ray from the camera through the target.
    /// </summary>
    private void Aim(Vec3 target, Vec3 fromDirection, double distance = AimDistance)
    {
        var scene = Editor.Scene;
        var frames = scene.Frames;
        var position = target + fromDirection.Normalized * distance;
        scene.Camera.SetFreeView(frames.ToGodot(position), frames.ToGodot(target));
        scene.Camera.Pose();
        var screen = scene.Camera.UnprojectPosition(frames.ToGodot(target));
        _aimTarget = target;
        FlowCheckInput.Motion(View, screen);
    }

    /// <summary>
    /// The direction (assembly frame) the camera looks at the craft from for stack and free placement: against the plane the ghost slides in (its normal), a little above.
    /// In the assembly building that is the Unity script's (0, 0.15, -1); in the hangar the plane is across X, and a camera on the plane would see it edge on.
    /// </summary>
    private Vec3 Front
    {
        get
        {
            var frames = Editor.Scene.Frames;
            var world = frames.Root.Rotate(-frames.PlaneNormal) + new Vec3(0, 0.15, 0);
            return frames.Root.Inverse.Rotate(world);
        }
    }

    /// <summary>The direction from the tank's axis out to a point beside it, a little above: the camera looks at a radial part from outside, so the part is the first thing the cursor ray meets.</summary>
    private static Vec3 OutwardFrom(Vec3 point, Vec3 axisPoint) => new Vec3(point.X - axisPoint.X, 0, point.Z - axisPoint.Z).Normalized + new Vec3(0, 0.15, 0);

    private static Vec3 Az(double degrees) => new(Math.Cos(degrees * Math.PI / 180.0), 0.15, Math.Sin(degrees * Math.PI / 180.0));

    private void ClickAim(bool shift = false)
    {
        var screen = Editor.Scene.Camera.UnprojectPosition(Editor.Scene.Frames.ToGodot(_aimTarget));
        if (!shift)
        {
            FlowCheckInput.Click(View, screen);
            return;
        }
        FlowCheckInput.Motion(View, screen);
        View.PushInput(new InputEventMouseButton { Position = screen, GlobalPosition = screen, ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = true, ButtonMask = MouseButtonMask.Left });
        View.PushInput(new InputEventMouseButton { Position = screen, GlobalPosition = screen, ButtonIndex = MouseButton.Left, Pressed = false, ShiftPressed = true });
    }

    private void PressKey(Key key)
    {
        FlowCheckInput.Key(key, true);
        FlowCheckInput.Key(key, false);
    }

    private void PickFromCatalogue(string partName)
    {
        var def = Editor.Models.Definition(partName) ?? throw new InvalidOperationException("part not in the catalogue: " + partName);
        // Plan 410: a part whose category is none (the original LV-T30 `liquidEngine` among them) is not listed; the scenarios still place it, straight into the hand, as loading a craft that names it does.
        if (def.HiddenFromCatalogue)
        {
            Check(Editor.Catalogue.ButtonFor(partName) is null, $"{partName} has category none and must not be listed in the catalogue");
            Editor.Placement.Pick(def);
            return;
        }
        Editor.Catalogue.SelectCategory(PartCatalogueQuery.CategoryOf(def));
        Check(Editor.Catalogue.Pick(partName), $"{partName} must be listed in the catalogue under {PartCatalogueQuery.CategoryOf(def)}");
    }

    private void PressSegment(HBoxContainer? row, int index)
    {
        if (row is not null && index < row.GetChildCount() && row.GetChild(index) is Button button)
            button.EmitSignal(BaseButton.SignalName.Pressed);
        else
            Fail("a symmetry bar button is missing");
    }

    private EditorAssemblyDraftEntry Entry(int index) => Editor.Draft.Entries[index];

    /// <summary>The index of the first entry of a part (a loaded draft is in the file's order, not the order it was built in).</summary>
    private int IndexOf(string partName) => Editor.Draft.Entries.ToList().FindIndex(e => e.PartName == partName);

    private Vec3 NodeWorld(int entryIndex, string nodeKey)
    {
        var entry = Entry(entryIndex);
        // Plan 1804: the node as the entry's kept nodes bind it (a rescaled part's moved node; the stock node for any other part).
        var node = EditorPlacement.BoundTo(Editor.Models.Definition(entry.PartName)!, entry).GetAttachmentNodes().First(n => n.Key == nodeKey);
        return entry.AssemblyPose.TransformPoint(EditorPlacement.Position(node));
    }

    private static Vec3 NodeLocal(PartCatalogue catalogue, string part, string key) =>
        EditorPlacement.Position(catalogue.ByName[part].GetAttachmentNodes().First(n => n.Key == key));

    private static string Describe(EditorAssemblyDraft draft, EditorPlacementController placement) =>
        $"candidate={(placement.Candidate is { } c ? $"{c.ParentEntryId}/{c.ParentNode.Key}<-{c.ChildNode.Key}{(c.Surface ? " surface" : "")}" : "none")} copies={placement.Copies.Count} entries={draft.Entries.Count}";

    /// <summary>One placement: the part is picked in the catalogue, the cursor aimed, one hover, a left click.</summary>
    private void Place(string label, string part, Func<Vec3> target, Func<Vec3> from, Action<string>? checkHover = null, Action? before = null, Action? shot = null)
    {
        Do(() => PickFromCatalogue(part));
        Do(() =>
        {
            before?.Invoke();
            Aim(target(), from());
        });
        Add(() =>
        {
            // The hover runs every frame; one more after the camera moved.
            var text = Describe(Editor.Draft, Editor.Placement);
            _log.Add($"hover {label}: {text}");
            checkHover?.Invoke(text);
            shot?.Invoke();
            return true;
        });
        Do(() => ClickAim());
        Do(() => _log.Add($"commit {label}: entries={Editor.Draft.Entries.Count}"));
    }

    private void AddBuild()
    {
        var catalogue = () => Editor.PartCatalogue;
        // The root goes straight on.
        Do(() =>
        {
            PickFromCatalogue("mk1pod_v2");
            Check(Editor.Draft.Entries.Count == 1 && !Editor.Placement.Placing, "the first part must go straight on as the root");
        });
        Place("fuelTank", "fuelTank",
            () => NodeWorld(0, "node_stack_bottom") - NodeLocal(catalogue(), "fuelTank", "node_stack_top"), () => Front,
            text => Check(text.StartsWith("candidate=0/node_stack_bottom<-node_stack_top"), "the tank must snap to the pod's bottom node: " + text));
        Place("liquidEngine", "liquidEngine",
            () => NodeWorld(1, "node_stack_bottom") - NodeLocal(catalogue(), "liquidEngine", "node_stack_top"), () => Front,
            text => Check(text.StartsWith("candidate=1/node_stack_bottom<-node_stack_top"), "the engine must snap to the tank's bottom node: " + text));

        // Mirror x3: X pressed twice from x1.
        Do(() =>
        {
            PressSegment(Editor.Symmetry.MethodRow, 1);
            PressKey(Key.X);
            PressKey(Key.X);
        });
        // Plan 561: Mirror keeps its rings (3x and up); Radial is 1x or 2x only.
        Do(() => Check(Editor.Draft.ToolMethod == EditorSymmetryMethod.Mirror && Editor.Draft.RadialCount == 3, $"X twice must give Mirror x3, got {Editor.Draft.ToolMethod} x{Editor.Draft.RadialCount}"));
        Place("radialDecoupler", "radialDecoupler",
            () => Entry(1).AssemblyPose.Position + new Vec3(0, 0.3, 0), () => Az(-45),
            text => Check(text.Contains("surface") && text.Contains("copies=2"), "the decoupler must lie on the tank hull with two copies: " + text),
            shot: () => Shot("editor-symmetry-ghost.png"));
        Place("booster", "fuelTankSmall",
            () => Entry(Editor.Draft.Entries.Count - 1).AssemblyPose.Position, () => OutwardFrom(Entry(Editor.Draft.Entries.Count - 1).AssemblyPose.Position, Entry(1).AssemblyPose.Position),
            text =>
            {
                // Plan 319: the nearest drawn hit wins, so the cursor on a radial decoupler mounts the booster on the decoupler (no collision-mesh rule any more).
                Check(text.Contains("surface") && text.Contains("copies=2"), "the booster must lie on a hull with two copies: " + text);
                var parentId = Editor.Placement.Candidate?.ParentEntryId;
                var parentPart = parentId is not null && Editor.Draft.TryGetEntry(parentId, out var parent) ? parent.PartName : null;
                _report["boosterParentPart"] = parentPart;
                Check(parentPart == "radialDecoupler", "the booster must mount on the radial decoupler under the cursor, not the tank behind it: " + parentPart);
            });

        // Radial x2: R presses to Radial (the count clamps to 2).
        Do(() => PressKey(Key.R));
        Do(() => Check(Editor.Draft.ToolMethod == EditorSymmetryMethod.Radial && Editor.Draft.RadialCount == 2, $"R must give Radial x2, got {Editor.Draft.ToolMethod} x{Editor.Draft.RadialCount}"));
        Place("fin", "basicFin",
            () => Entry(1).AssemblyPose.Position + new Vec3(0, -0.6, 0), () => Az(135),
            text => Check(text.Contains("surface") && text.Contains("copies=1"), "the fin must lie on the hull with one twin: " + text));

        // One panel, no symmetry: R back to Mirror, then the x1 button.
        Do(() =>
        {
            PressKey(Key.R);
            PressSegment(Editor.Symmetry.CountRow, 0);
        });
        Do(() => Check(Editor.Draft.ToolMethod == EditorSymmetryMethod.Mirror && Editor.Draft.RadialCount == 1, $"R and x1 must give Mirror x1, got {Editor.Draft.ToolMethod} x{Editor.Draft.RadialCount}"));
        Place("panel", "solarPanels4",
            () => Entry(0).AssemblyPose.Position + new Vec3(0, 0.1, 0), () => Az(225),
            text => Check(text.Contains("surface") && text.Contains("copies=0"), "the panel must lie on the pod with no copies: " + text));
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            Editor.FrameDraft();
            Editor.Scene.Camera.Distance = 11;
            Editor.Scene.Camera.YawDegrees = 28;
            Editor.Scene.Camera.PitchDegrees = 12;
            _report["buildLog"] = _log.ToArray();
            _report["builtEntries"] = Editor.Draft.Entries.Count;
            _report["builtGroups"] = Editor.Draft.Entries.Where(e => e.SymmetryGroupId is not null).Select(e => e.SymmetryGroupId).Distinct().Count();
            Check(Editor.Draft.Entries.Count == 12, $"the build must hold 12 parts, got {Editor.Draft.Entries.Count}");
        });
    }

    private void AddSphStack()
    {
        var catalogue = () => Editor.PartCatalogue;
        Do(() => PickFromCatalogue("mk1pod_v2"));
        Place("sph fuelTank", "fuelTank",
            () => NodeWorld(0, "node_stack_bottom") - NodeLocal(catalogue(), "fuelTank", "node_stack_top"), () => Front,
            text => Check(text.StartsWith("candidate=0/node_stack_bottom<-node_stack_top"), "SPH: the tank must snap to the pod's bottom node: " + text));
        Do(() =>
        {
            var tank = Entry(1).AssemblyPose.Position;
            _report["sphTankPosition"] = new[] { tank.X, tank.Y, tank.Z };
            // The assembly numbers do not depend on the building: the same stack stores the same pose.
            Check(Math.Abs(tank.X) < Tolerance && Math.Abs(tank.Y - -1.3867629) < Tolerance && Math.Abs(tank.Z) < Tolerance, $"SPH: the tank must store (0, -1.3868, 0), got {tank}");
            Editor.Scene.Camera.ClearFreeView();
            Editor.FrameDraft();
            Editor.Scene.Camera.Distance = 9;
            Editor.Scene.Camera.YawDegrees = 35;
            Editor.Scene.Camera.PitchDegrees = 14;
        });
    }

    // ---- save, compare, load back --------------------------------------------------------------------------------------------------

    /// <summary>Plan 649: the save wrote a craft picture (on a worker, a few frames later) at the install's convention, and the craft picker shows it.</summary>
    private void AddThumbnailChecks()
    {
        Add(() => ThumbnailCapture.Pending == 0 && _stepSeconds > 0.5);
        Do(() =>
        {
            var png = CraftThumbnails.PathFor(_savedPath!);
            _report["craftThumbnailPath"] = png?.Replace('\\', '/').Replace(_flow.SavesRoot.Replace('\\', '/'), "<saves>");
            Check(png is not null && File.Exists(png), "Save must write the craft's thumbnail: " + png);
            if (png is null || !File.Exists(png))
                return;
            var image = Image.LoadFromFile(png);
            _report["craftThumbnailSize"] = new[] { image.GetWidth(), image.GetHeight() };
            _report["craftThumbnailBytes"] = new FileInfo(png).Length;
            Check(image.GetWidth() == ThumbnailCapture.CraftWidth && image.GetHeight() > 100, "the thumbnail must be the craft thumbnail width");
            // Not a blank frame: the craft and the hall make more than one colour.
            var seen = new HashSet<int>();
            for (var y = 0; y < image.GetHeight(); y += 7)
                for (var x = 0; x < image.GetWidth(); x += 7)
                    seen.Add((int)(image.GetPixel(x, y).ToRgba32() >> 12));
            _report["craftThumbnailColours"] = seen.Count;
            Check(seen.Count > 12, "the thumbnail must show the craft, not an empty frame: " + seen.Count + " colours");
            // Plan 670: the craft alone over the plain graded backdrop: the corners are the backdrop's colours, and the craft is a real share of the picture.
            var w = image.GetWidth();
            var h = image.GetHeight();
            var corners = new[] { image.GetPixel(2, 2), image.GetPixel(w - 3, 2), image.GetPixel(2, h - 3), image.GetPixel(w - 3, h - 3) };
            _report["craftThumbnailCorners"] = corners.Select(c => c.ToHtml(true)).ToArray();
            Check(corners.All(c => c.A < 0.02f), "the thumbnail's background must be transparent at its corners");
            var craftPixels = 0;
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    if (image.GetPixel(x, y).A > 0.5f)
                        craftPixels++;
            _report["craftThumbnailCraftShare"] = Math.Round(craftPixels / (double)(w * h), 3);
            Check(craftPixels > w * h / 20, "the thumbnail must hold the craft: " + craftPixels + " opaque pixels");
            Check(Flight!.CraftFor(CraftFacility.Vab).Any(e => e.Name == ShipName && e.ThumbnailPath is not null && File.Exists(e.ThumbnailPath)), "the craft list entry must find the thumbnail");
        });
        Do(() =>
        {
            var picker = new Periapsis.GodotHead.Ui.CraftPicker("Load craft", "Harness: the craft load list with thumbnails", Flight!.CraftFor(CraftFacility.Vab).Concat(Flight.CraftFor(CraftFacility.Sph)).Where(e => e.Name == ShipName || e.Name == SphShipName).ToList());
            var layer = new CanvasLayer { Layer = 45, Name = "ThumbnailPickerLayer" };
            layer.AddChild(picker);
            Flight.AddChild(layer);
            _thumbnailPickerLayer = layer;
            picker.SelectTab(CraftSource.Game);
            var shown = picker.NamesWithPicture;
            _report["pickerNamesWithPicture"] = shown;
            Check(shown.Contains(ShipName), "the craft picker must show the saved craft's picture");
        });
        Add(() => _stepSeconds > 0.4);
        Do(() => Shot("editor-craft-list-thumbnails.png"));
        Do(() =>
        {
            _thumbnailPickerLayer?.QueueFree();
            _thumbnailPickerLayer = null;
            File.Copy(CraftThumbnails.PathFor(_savedPath!)!, Path.Combine(_outDir, "craft-thumbnail.png"), overwrite: true);
        });
    }

    private CanvasLayer? _thumbnailPickerLayer;
    private const string SphShipName = "Plan670 Plane";
    private string? _sphSavedPath;

    private void SaveBuilt()
    {
        Editor.Scene.Camera.ClearFreeView();
        Editor.TopBar.SetShipName(ShipName);
        Editor.TopBar.SaveButton!.EmitSignal(BaseButton.SignalName.Pressed);
        var slug = Flight!.ActiveGameSlug!;
        _savedPath = Path.Combine(new GameFolder(_flow.SavesRoot).ShipsVabPath(slug), ShipName + ".craft");
        _report["savedPath"] = _savedPath;
        _report["statusAfterSave"] = Editor.TopBar.StatusText;
        Check(File.Exists(_savedPath), "Save must write the craft into the game's Ships/VAB folder: " + _savedPath);
        _builtCopy = EditorCraftFiles.Load(_savedPath, Editor.PartCatalogue, out _, out _);
        _report["savedBytes"] = File.Exists(_savedPath) ? new FileInfo(_savedPath).Length : 0;
        _report["savedMassTonnes"] = DryMass(Editor.Draft);
    }

    private double DryMass(EditorAssemblyDraft draft) =>
        draft.Entries.Sum(e => e.MassTonnes ?? (_catalogue.TryGet(e.PartName, out var def) ? def?.MassTonnes : null) ?? 0.0);

    private void CompareWithUnity()
    {
        if (_comparePath is null || !File.Exists(_comparePath))
        {
            _report["unityComparison"] = "not run: no -compare file";
            return;
        }
        var unity = EditorCraftFiles.Load(_comparePath, Editor.PartCatalogue, out _, out var error);
        Check(unity is not null, "the Unity baseline must load here: " + error);
        if (unity is null || _builtCopy is null)
            return;
        var difference = Compare(_builtCopy, unity, Tolerance, out var largest);
        _report["unityComparison"] = difference ?? "equal";
        _report["unityComparisonLargestDelta"] = largest;
        _report["unityComparisonParts"] = new[] { _builtCopy.Entries.Count, unity.Entries.Count };
        Check(difference is null, "the Godot-built craft must equal the Unity baseline within 1e-4: " + difference);
    }

    private void CheckLoadBack()
    {
        var before = Editor.Draft;
        Check(Editor.LoadFile(_savedPath!), "the saved craft must load back");
        var difference = Compare(before, Editor.Draft, Tolerance, out var largest);
        _report["loadBack"] = difference ?? "equal";
        _report["loadBackLargestDelta"] = largest;
        Check(difference is null, "the loaded draft must equal the built one: " + difference);
        Check(Editor.Scene.PlacedCount == Editor.Draft.Entries.Count, "the scene must draw every loaded part");
    }

    private void CheckLoadUnity()
    {
        if (_comparePath is null || !File.Exists(_comparePath))
            return;
        var godotDraft = _builtCopy!;
        var ok = Editor.LoadFile(_comparePath);
        Check(ok, "the Unity-saved craft must open in the Godot editor");
        var difference = Compare(godotDraft, Editor.Draft, Tolerance, out var largest);
        _report["unitySavedOpensEqual"] = difference ?? "equal";
        _report["unitySavedOpenedParts"] = Editor.Draft.Entries.Count;
        _report["unitySavedOpenedMassTonnes"] = DryMass(Editor.Draft);
        Check(difference is null, "the Unity craft must open as the same draft: " + difference);
    }

    private void ReloadBuilt() => Check(Editor.LoadFile(_savedPath!), "the Godot craft must reload for the launch");

    // ---- pick off, duplicate, rotate ---------------------------------------------------------------------------------------------

    private void AddPickChecks()
    {
        List<(string, Pose)> snapshot = new();
        // A part picked off the craft: the engine (the last of the stack), with nothing beneath it.
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            snapshot = Editor.Draft.Entries.Select(e => (e.PartName, e.AssemblyPose)).ToList();
            Aim(Entry(IndexOf("liquidEngine")).AssemblyPose.Position, Front);
        });
        Do(() => ClickAim());
        Do(() =>
        {
            Check(Editor.Placement.Placing && Editor.Placement.Hand?.Name == "liquidEngine", "a click on the engine must pick it off the craft");
            Check(Editor.Draft.Entries.Count == 11, $"picking the engine off must leave 11 parts, got {Editor.Draft.Entries.Count}");
            _report["pickOffHand"] = Editor.Placement.Hand?.Name;
            var ghost = Editor.Scene.InHandHolder;
            _report["ghostCount"] = Editor.Scene.Ghosts.Count;
            _report["ghostVisible"] = ghost?.IsVisibleInTree();
            _report["ghostPoseAssembly"] = new[] { Editor.Placement.GhostPose.Position.X, Editor.Placement.GhostPose.Position.Y, Editor.Placement.GhostPose.Position.Z };
        });
        Do(() => Shot("editor-pickoff.png"));
        Do(() => PressKey(Key.W));
        Do(() => Shot("editor-pickoff-rotated.png"));
        Do(() =>
        {
            // W turns the part in hand a quarter about the world's X; the turn is part of the ghost's rotation.
            var turned = Editor.Placement.FreeRotation.Rotate(Vec3.UnitY);
            _report["rotatedAxisAfterW"] = new[] { turned.X, turned.Y, turned.Z };
            Check(Math.Abs(turned.Z - 1.0) < 1e-6 || Math.Abs(turned.Z + 1.0) < 1e-6, "W must turn the held engine a quarter about X, so its Y axis lies on Z: " + turned);
        });
        Do(() => PressKey(Key.Escape));
        Do(() =>
        {
            Check(!Editor.Placement.Placing, "Escape must drop the part in hand");
            Check(Editor.Draft.Entries.Count == 12, $"Escape must put the picked-off part back, got {Editor.Draft.Entries.Count} parts");
            var restored = Editor.Draft.Entries.Select(e => (e.PartName, e.AssemblyPose)).OrderBy(x => x.PartName).ToList();
            var original = snapshot.OrderBy(x => x.Item1).ToList();
            var same = restored.Count == original.Count && restored.Zip(original).All(z => z.First.PartName == z.Second.Item1 && Near(z.First.AssemblyPose, z.Second.Item2, 1e-9));
            _report["pickOffRestoredEqual"] = same;
            Check(same, "the cancelled pick-off must restore every pose");
        });
        // A copy (Shift+click): the original stays, a cancel drops the copy.
        Do(() => Aim(Entry(IndexOf("liquidEngine")).AssemblyPose.Position, Front));
        Do(() => ClickAim(shift: true));
        Do(() =>
        {
            Check(Editor.Placement.Placing && Editor.Draft.Entries.Count == 12, "Shift+click must put a copy in hand and leave the original");
            _report["duplicateHand"] = Editor.Placement.Hand?.Name;
        });
        Do(() => PressKey(Key.Escape));
        Do(() => Check(!Editor.Placement.Placing && Editor.Draft.Entries.Count == 12, "cancelling a copy must leave the craft as it was"));
        // A drop on the catalogue deletes the part picked off the craft.
        Do(() => Aim(Entry(IndexOf("liquidEngine")).AssemblyPose.Position, Front));
        Do(() => ClickAim());
        Do(() => Editor.Catalogue.PressBackground());
        Do(() =>
        {
            Check(!Editor.Placement.Placing && Editor.Draft.Entries.Count == 11, $"a drop must delete the picked-off engine, got {Editor.Draft.Entries.Count} parts");
        });
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            _report["editorStatusLine"] = Editor.TopBar.StatusText;
        });
    }

    private static bool Near(Pose a, Pose b, double tolerance)
    {
        var dq = Math.Min(Math.Abs(a.Rotation.X - b.Rotation.X) + Math.Abs(a.Rotation.Y - b.Rotation.Y) + Math.Abs(a.Rotation.Z - b.Rotation.Z) + Math.Abs(a.Rotation.W - b.Rotation.W),
            Math.Abs(a.Rotation.X + b.Rotation.X) + Math.Abs(a.Rotation.Y + b.Rotation.Y) + Math.Abs(a.Rotation.Z + b.Rotation.Z) + Math.Abs(a.Rotation.W + b.Rotation.W));
        return (a.Position - b.Position).Magnitude < tolerance && dq < tolerance * 4;
    }

    // ---- launch ------------------------------------------------------------------------------------------------------------------------

    private void AddLaunch()
    {
        Do(() =>
        {
            // A part was deleted by the pick checks; the reload restored the saved craft.
            Editor.Scene.Camera.ClearFreeView();
            _report["launchDraftParts"] = Editor.Draft.Entries.Count;
            Check(Editor.Draft.Entries.Count == 12, "the launch draft must be the saved 12-part craft");
            Editor.TopBar.LaunchButton!.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount == 1 && _stepSeconds > 4.0);
        Do(() =>
        {
            var session = Flight!.Session!;
            _launchParts = Flight.Vessel?.PartNodes.Count ?? 0;
            _launchMass = session.PrimaryPhysics?.Mass ?? double.NaN;
            _report["launchedCraft"] = Path.GetFileName(Flight.LastLaunchedCraft ?? "");
            _report["launchSite"] = session.PrimaryLaunchSite;
            _report["launchedLanded"] = session.IsLanded;
            _report["launchPartCount"] = _launchParts;
            _report["launchMassKg"] = _launchMass;
            _report["launchDryMassTonnes"] = DryMassOfFile(Flight.LastLaunchedCraft);
            Check(session.VesselCount == 1 && session.IsLanded, "the launched craft must stand on the pad");
            Check(session.PrimaryLaunchSite == "Pad", $"the assembly building must launch at the pad, got '{session.PrimaryLaunchSite}'");
            Check(_launchParts == 12, $"the launch must stand 12 parts, got {_launchParts}");
        });
        Do(() => Shot("editor-launched.png"));
        Do(() => CheckAutosaveAfterLaunch());
    }

    private double DryMassOfFile(string? path)
    {
        if (path is null || !File.Exists(path))
            return double.NaN;
        var draft = EditorCraftFiles.Load(path, _catalogue, out _, out _);
        return draft is null ? double.NaN : DryMass(draft);
    }

    // ---- comparing drafts ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Compares two drafts entry by entry in order: part, pose (position and rotation, rotation up to sign, within <paramref name="tolerance"/>), parent (by index), the
    /// two node keys and symmetry group membership (as a partition, ids aside). Null when equal, else the first difference.
    /// </summary>
    public static string? Compare(EditorAssemblyDraft a, EditorAssemblyDraft b, double tolerance, out double largest)
    {
        largest = 0;
        if (a.Entries.Count != b.Entries.Count)
            return $"part count {a.Entries.Count} against {b.Entries.Count}";
        // A saved craft is in the loader's order, a built draft in the order of building: entries are matched by part and pose, not by index.
        var match = new int[a.Entries.Count];
        var taken = new bool[b.Entries.Count];
        for (var i = 0; i < a.Entries.Count; i++)
        {
            var x = a.Entries[i];
            var best = -1;
            var bestDistance = double.MaxValue;
            for (var j = 0; j < b.Entries.Count; j++)
            {
                var y = b.Entries[j];
                if (taken[j] || y.PartName != x.PartName)
                    continue;
                var distance = Distance(x.AssemblyPose, y.AssemblyPose);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = j;
                }
            }
            if (best < 0)
                return $"part {i} {x.PartName} has no counterpart";
            taken[best] = true;
            match[i] = best;
            largest = Math.Max(largest, bestDistance);
            if (bestDistance > tolerance)
                return $"part {i} {x.PartName}: pose {x.AssemblyPose} against {b.Entries[best].AssemblyPose} ({bestDistance:G3})";
        }
        var indexA = a.Entries.Select((e, i) => (e.EntryId, i)).ToDictionary(x => x.EntryId, x => x.i);
        var indexB = b.Entries.Select((e, i) => (e.EntryId, i)).ToDictionary(x => x.EntryId, x => x.i);
        var groupsA = new Dictionary<string, int>();
        var groupsB = new Dictionary<string, List<int>>();
        for (var i = 0; i < a.Entries.Count; i++)
        {
            var x = a.Entries[i];
            var y = b.Entries[match[i]];
            var pa = x.ParentEntryId is null ? -1 : match[indexA[x.ParentEntryId]];
            var pb = y.ParentEntryId is null ? -1 : indexB[y.ParentEntryId];
            if (pa != pb)
                return $"part {i} {x.PartName}: parent {pa} against {pb}";
            if (x.ParentNodeKey != y.ParentNodeKey || x.ChildNodeKey != y.ChildNodeKey)
                return $"part {i} {x.PartName}: nodes {x.ParentNodeKey}/{x.ChildNodeKey} against {y.ParentNodeKey}/{y.ChildNodeKey}";
            if ((x.SymmetryGroupId is null) != (y.SymmetryGroupId is null))
                return $"part {i} {x.PartName}: symmetry group {x.SymmetryGroupId} against {y.SymmetryGroupId}";
            if (x.SymmetryGroupId is not null)
            {
                if (!groupsB.TryGetValue(x.SymmetryGroupId, out var members))
                    groupsB[x.SymmetryGroupId] = members = new List<int>();
                members.Add(match[i]);
                groupsA.TryAdd(x.SymmetryGroupId, groupsA.Count);
            }
        }
        // Each group of a must land wholly in one group of b, and the groups must be as many.
        foreach (var (_, members) in groupsB)
        {
            var ids = members.Select(j => b.Entries[j].SymmetryGroupId).Distinct().Count();
            if (ids != 1)
                return "a symmetry group of the first draft is split across groups of the second";
        }
        if (groupsA.Count != b.Entries.Select(e => e.SymmetryGroupId).Where(g => g is not null).Distinct().Count())
            return "the drafts have different numbers of symmetry groups";
        return null;
    }

    /// <summary>The distance between two poses: the larger of the position difference and the rotation's largest component difference (up to sign).</summary>
    private static double Distance(Pose a, Pose b)
    {
        var dp = (a.Position - b.Position).Magnitude;
        var q1 = Math.Max(Math.Max(Math.Abs(a.Rotation.X - b.Rotation.X), Math.Abs(a.Rotation.Y - b.Rotation.Y)), Math.Max(Math.Abs(a.Rotation.Z - b.Rotation.Z), Math.Abs(a.Rotation.W - b.Rotation.W)));
        var q2 = Math.Max(Math.Max(Math.Abs(a.Rotation.X + b.Rotation.X), Math.Abs(a.Rotation.Y + b.Rotation.Y)), Math.Max(Math.Abs(a.Rotation.Z + b.Rotation.Z), Math.Abs(a.Rotation.W + b.Rotation.W)));
        return Math.Max(dp, Math.Min(q1, q2));
    }

    // ---- bookkeeping ---------------------------------------------------------------------------------------------------------------

    private void Shot(string name) => _flow.SaveShot(Path.Combine(_outDir, name));

    private void Check(bool ok, string what)
    {
        if (!ok)
        {
            _failures.Add(what);
            GD.PushWarning("[Periapsis.Godot] editor check failed: " + what);
        }
    }

    private void Fail(string what)
    {
        _failures.Add(what);
        Finish();
    }

    /// <summary>Plan 1821: runs on the watchdog's thread; ends the process when no frame of the scenario ran for <see cref="StallSeconds"/>.</summary>
    private void StallCheck()
    {
        if (_finished)
            return;
        var idle = System.Diagnostics.Stopwatch.GetElapsedTime(System.Threading.Interlocked.Read(ref _lastTickTimestamp)).TotalSeconds;
        if (idle < StallSeconds)
            return;
        var text = $"no frame of the scenario for {idle:F0} s; stopped at step {_step + 1} of {_script.Count}, source {StepSource(_step)}, {_stepSeconds:F0} s into that step";
        try
        {
            File.WriteAllText(Path.Combine(_outDir, "harness-stalled.txt"), text + System.Environment.NewLine);
        }
        catch (Exception)
        {
            // the process is ended below either way
        }
        GD.Print("[Periapsis.Godot] editor scenario stalled: " + text);
        System.Environment.Exit(3);
    }

    private void Finish()
    {
        if (_finished)
            return;
        _finished = true;
        _report.TryAdd("buildLog", _log.ToArray());
        _report["totalSeconds"] = Math.Round(_seconds, 1);
        // Plan 2212: how far the script got, so a timed-out or slow run says whether it was moving (stepsDone climbing) or hung.
        _report["progress"] = new Dictionary<string, object?>
        {
            ["stepsDone"] = Math.Min(_step, _script.Count),
            ["stepsTotal"] = _script.Count,
            ["longestStepSeconds"] = Math.Round(Math.Max(_longestStepSeconds, _stepSeconds), 1),
            ["stallLimitSeconds"] = _stallSeconds > 0 ? _stallSeconds : null,
        };
        _report["failures"] = _failures.ToArray();
        _report["passed"] = _failures.Count == 0;
        var name = _unsavedMode ? UnsavedScenario : _looseMode ? LooseScenario : _railPlacementMode ? RailPlacementScenario : _toolbarMode ? ToolbarScenario :_subassemblyMode ? SubassemblyScenario : _missingPartsMode ? MissingPartsScenario : _partModsMode ? PartModsScenario : _cameraMode ? CameraScenario : _ambientMode ? AmbientScenario : _seeThroughMode ? SeeThroughScenario : _fairingMode ? FairingScenario : _perfMode ? PerfScenario : _techMode ? TechScenario : _toolsMode ? ToolsScenario : _stackMode ? StackScenario : _inventoryMode ? InventoryScenario : _roboticsMode ? RoboticsScenario : _variantsMode ? VariantsScenario : _actionGroupsMode ? ActionGroupsScenario : _fixesMode ? FixesScenario : _flagsMode ? FlagsScenario : _linksMode ? LinksScenario : _symmetryMode ? SymmetryScenario : _lightMode ? LightScenario : _catalogueMode ? CatalogueScenario : _nodesMode ? NodesScenario : _gizmoMode ? GizmoScenario : _stagingMode ? StagingScenario : Scenario;
        try
        {
            File.WriteAllText(Path.Combine(_outDir, $"harness-{name}.json"), HarnessJson.Serialize(_report, new JsonSerializerOptions { WriteIndented = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals }));
        }
        catch (Exception ex)
        {
            // Plan 577: a report that cannot be written (a value with a cycle) was an exception that left the run spinning without ever quitting.
            _failures.Add("the report could not be written: " + ex.Message);
        }
        GD.Print($"[Periapsis.Godot] {name} scenario {(_failures.Count == 0 ? "passed" : "FAILED: " + string.Join("; ", _failures))}: {_outDir}");
        _flow.GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }
}
