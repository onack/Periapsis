// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Txt = Periapsis.Data.Localization.OwnText;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Data.Craft;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.GodotHead.Ui;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;

namespace Periapsis.GodotHead;

/// <summary>
/// The vessel editor of one building (plan 274, roadmap step 7 in the Godot head): the draft being built, the scene that draws it, the part in hand
/// (<see cref="EditorPlacementController"/>), the catalogue, the symmetry bar and the top bar with Save, Load, Launch and Return. The hub opens it from the assembly
/// building or the spaceplane hangar and it keeps its draft while hidden. A craft is saved into the active game's <c>Ships/&lt;building&gt;</c> folder and launched through the
/// game's <c>Editor/launch.craft</c>, the files the Unity editor writes, by the shared <see cref="EditorCraftFiles"/>. Plan 275 added the staging column
/// (<see cref="EditorStagingColumn"/>, the shared <see cref="EditorStaging"/> rules) and the crew window (<see cref="EditorCrewWindow"/>, the shared
/// <see cref="EditorCrewAssignment"/>): the crew manifest is not saved into the craft file, it goes with the launch (<see cref="CrewManifest"/>). Plan 276 added the tool strip (Place, Move, Rotate) with the offset
/// gizmo (<see cref="EditorGizmo"/>, the shared <see cref="EditorGizmoRules"/>), the part windows (<see cref="EditorPartWindows"/>: launch settings through the shared <see cref="PartWindowModel.BuildEditor"/>) and
/// the building interior (<see cref="EditorInterior"/>, the shared <see cref="EditorInteriorLayout"/>).
/// </summary>
public sealed partial class VesselEditor : Node
{
    private readonly EditorFacility _facility;
    private readonly PartCatalogue _catalogue;
    private readonly LocalizationDictionary? _localization;
    private readonly Func<KeyBindings> _bindings;
    private readonly Func<string?> _shipsDirectory;

    /// <summary>The game's ships, autosave and subassembly folders as the editor reads them now (plan 810: harness checks that they follow the active game).</summary>
    public (string? Ships, string? Editor, string? Subassemblies) GamePathsNow => (_shipsDirectory(), _editorDirectory(), SubassembliesDirectory?.Invoke());
    private readonly Func<string?> _editorDirectory;
    private readonly Func<IReadOnlyList<CraftListEntry>> _craftList;
    private readonly Func<IReadOnlyDictionary<string, double>?> _densities;
    private readonly Func<string?> _persistentSave;
    private readonly EditorPartModels _models;
    private readonly string _dataDirectory;
    private readonly string _gameDataDirectory;
    private readonly Lazy<Periapsis.Sim.Robotics.ServoCatalogue> _servos;
    private readonly EditorStaging _staging;
    private EditorCrewAssignment _crew;

    /// <summary>Plan 408: the level stars of a roster member under the game's rule (set by the host); null shows names only.</summary>
    public Func<CrewMember, string>? CrewStars { get; set; }
    private EditorStagingColumn _stagingColumn = null!;
    private EditorCrewWindow _crewWindow = null!;
    private EditorAssemblyDraft _draft;
    private EditorScene _scene = null!;
    private EditorPlacementController _placement = null!;
    private EditorGizmo _gizmo = null!;
    private EditorToolStrip _toolStrip = null!;
    private EditorPartWindows _partWindows = null!;
    private EditorInterior _interior = null!;
    private CataloguePanel _cataloguePanel = null!;
    private PartPreviewRenderer _previews = null!;
    private SymmetryBar _symmetry = null!;
    private EditorTopBar _topBar = null!;
    private EditorActionGroupsPanel _actionGroups = null!;
    private CanvasLayer _ui = null!;
    private CanvasLayer _modal = null!;
    private CraftPicker? _picker;
    private ConfirmDialog? _confirm;
    /// <summary>Plan 1736: the craft as the last Save, load or launch wrote it (null when never written); a load that would replace unsaved work asks first.</summary>
    private EditorDraftState? _savedState;
    private bool _showCentres;
    private bool _showThrust;
    private EditorCentres.Centres? _centres;
    private bool _showLift;
    private Vec3? _centreOfLift;
    private string _lastNote = "";

    /// <summary>The editor's last status note (a refusal to launch says why here); for the harness.</summary>
    public string LastNote => _lastNote;
    private bool _wasPlacing;
    private readonly EditorDraftHistory _history = new();
    private string? _savedPath;
    private string? _savedName;

    /// <param name="facility">The building (the assembly building builds for the pad, the hangar for the runway).</param>
    /// <param name="catalogue">The part catalogue (the session's).</param>
    /// <param name="gameDataDirectory">The install's GameData folder (the part models).</param>
    /// <param name="localization">The install's localisation, for part names, or null.</param>
    /// <param name="bindings">The current key bindings.</param>
    /// <param name="shipsDirectory">The active game's <c>Ships/&lt;building&gt;</c> folder (Save writes here), or null with no game.</param>
    /// <param name="editorDirectory">The active game's <c>Editor</c> folder (Launch writes here), or null with no game.</param>
    /// <param name="craftList">The craft Load offers.</param>
    /// <param name="densities">The install's resource densities (kg per unit), for the stage readout.</param>
    /// <param name="persistentSave">The text of the active game's persistent save (its roster is the crew the seats choose from), or null.</param>
    public VesselEditor(
        EditorFacility facility, PartCatalogue catalogue, string gameDataDirectory, LocalizationDictionary? localization, Func<KeyBindings> bindings,
        Func<string?> shipsDirectory, Func<string?> editorDirectory, Func<IReadOnlyList<CraftListEntry>> craftList,
        Func<IReadOnlyDictionary<string, double>?> densities, Func<string?> persistentSave)
    {
        _densities = densities;
        _persistentSave = persistentSave;
        _staging = new EditorStaging(catalogue);
        _crew = new EditorCrewAssignment(CrewRoster.Default());
        // Plan 471: the stage readout weighs the people the craft would launch with.
        _staging.CrewMassKgByEntryId = CrewMassKgByEntry;
        _staging.CrewVersion = () => _crew.Version;
        _facility = facility;
        _catalogue = catalogue;
        // Plan 1614 (ADR-020, experimental): with PERIAPSIS_MODHOST_NATIVE=1 the editor's action groups offer mod DLL actions too (off by default: nothing happens).
        if (Periapsis.Sim.World.ExternalModules.Provider is null && !string.IsNullOrEmpty(gameDataDirectory))
            Periapsis.ModHost.Native.NativeModuleProvider.InstallIfEnabled(System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(gameDataDirectory)), Periapsis.Data.Content.ModSelection.Loaded?.Folders);
        _localization = localization;
        _bindings = bindings;
        _shipsDirectory = shipsDirectory;
        _editorDirectory = editorDirectory;
        _craftList = craftList;
        _models = new EditorPartModels(catalogue, gameDataDirectory, message => GD.Print(message));
        _gameDataDirectory = gameDataDirectory;
        // Plan 432: the joint geometry of the servo models is read once, in the background, while the player picks parts (21 small models).
        _servos = new Lazy<Periapsis.Sim.Robotics.ServoCatalogue>(BuildServoCatalogue, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
        System.Threading.Tasks.Task.Run(() => _ = _servos.Value);
        // The install's data folder sits beside GameData (the building interiors are read from it).
        _dataDirectory = Periapsis.Data.Content.InstallLayout.DataDirectory(Path.GetDirectoryName(gameDataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? gameDataDirectory);
        _draft = new EditorAssemblyDraft(facility) { MissionFlag = FlagLibrary.Agency, WheelCatalogue = catalogue };
        _models.FlagProvider = () => CraftFlag;
        ProcessMode = ProcessModeEnum.Disabled;
    }

    /// <summary>Raised with the path of the launch file when Launch wrote one: the host spawns it.</summary>
    public event Action<string>? LaunchRequested;

    /// <summary>Raised when Return was pressed: the host gives the screen back to the hub.</summary>
    public event Action? ReturnRequested;

    /// <summary>The building.</summary>
    public EditorFacility Facility => _facility;

    /// <summary>The draft being built.</summary>
    public EditorAssemblyDraft Draft => _draft;

    /// <summary>The scene that draws the draft.</summary>
    public EditorScene Scene => _scene;

    /// <summary>The part in hand.</summary>
    public EditorPlacementController Placement => _placement;

    /// <summary>The catalogue panel.</summary>
    public CataloguePanel Catalogue => _cataloguePanel;

    /// <summary>The renders of the catalogue tiles (plan 317).</summary>
    public PartPreviewRenderer Previews => _previews;

    /// <summary>The install's texture catalogue (the category glyphs come from it), or null; set before the editor is added to the tree.</summary>
    public BodyTextureCatalog? TextureCatalog { get; init; }

    /// <summary>Plan 592: the generated body config text (the install's bodies), for the stage readout's body choice; null leaves the readout at the home body.</summary>
    public string? BodyConfigText { get; init; }

    /// <summary>Plan 2332 (slice O): the install's placed surface objects (after the planet pack's removals), read when the launch list is built; null offers every site.</summary>
    public Func<IReadOnlyList<SurfaceObjectRecord>?>? SurfaceRecords { get; init; }

    /// <summary>Plan 2332 (slice O): the home body's id, the body <see cref="SurfaceRecords"/> is read for.</summary>
    public Func<int>? HomeBodyId { get; init; }

    /// <summary>The symmetry bar.</summary>
    public SymmetryBar Symmetry => _symmetry;

    /// <summary>The top bar and status line.</summary>
    public EditorTopBar TopBar => _topBar;

    /// <summary>Plan 375: the Action Groups mode's panels.</summary>
    public EditorActionGroupsPanel ActionGroups => _actionGroups;

    /// <summary>Plan 375: true while the editor is in Action Groups mode (parts are not moved or placed; the default is Parts).</summary>
    public bool ActionGroupsMode { get; private set; }

    /// <summary>The craft picker Load opened, or null.</summary>
    public CraftPicker? OpenPicker => _picker;

    /// <summary>The Clear confirmation while it is up (plan 309), or null.</summary>
    public ConfirmDialog? OpenConfirm => _confirm;

    /// <summary>True while the centre-of-mass and centre-of-thrust markers are shown.</summary>
    public bool CentresShown => _showCentres;

    /// <summary>True while the centre-of-thrust marker and its direction arrow are shown (plan 573: its own toggle).</summary>
    public bool ThrustShown => _showThrust;

    /// <summary>The centres the markers were last put at (the shared <see cref="EditorCentres"/> of the draft), or null for an empty draft.</summary>
    public EditorCentres.Centres? Centres => _centres;

    /// <summary>True while the centre-of-lift marker is shown (plan 353).</summary>
    public bool CentreOfLiftShown => _showLift;

    /// <summary>The centre of lift the marker was last put at (the shared <see cref="EditorCentreOfLift"/> of the draft), or null for a craft with no lifting surface.</summary>
    public Vec3? CentreOfLift => _centreOfLift;

    /// <summary>
    /// Plan 407: which parts the game lets the player use (the session's <see cref="Periapsis.Sim.Career.PartAvailability"/>); null or not gated (sandbox) means all. The catalogue panel lists only unlocked
    /// parts (the locked ones behind a toggle, greyed), a loaded craft that holds locked parts is flagged, and Launch refuses one.
    /// </summary>
    public Func<Periapsis.Sim.Career.PartAvailability?>? Availability { get; init; }

    /// <summary>Plan 1452: the parts this game hides from the catalogue panel (its <c>hidden-parts.txt</c>); null: none.</summary>
    public Func<IReadOnlySet<string>?>? HiddenParts { get; init; }

    /// <summary>Plan 1452: stores a part as hidden (true) or shown (false) for this game; the panel redraws after it.</summary>
    public Action<string, bool>? SetPartHidden { get; init; }

    /// <summary>Plan 407: the parts of the draft that are not unlocked, each once, in draft order (none in sandbox).</summary>
    public IReadOnlyList<PartDefinition> LockedPartsInDraft()
    {
        var availability = Availability?.Invoke();
        if (availability is not { Gated: true })
            return Array.Empty<PartDefinition>();
        var names = new List<string>();
        foreach (var e in _draft.Entries)
            names.Add(e.PartName);
        return availability.LockedAmong(_catalogue, names);
    }

    private int _lockedCount;

    /// <summary>Plan 407: counts the locked parts of the draft again (the status line shows the number; it is not recomputed every frame of a drag).</summary>
    private void RefreshLockedCount() => _lockedCount = LockedPartsInDraft().Count;

    /// <summary>Plan 407: the text refusing a launch of the draft because of locked parts, or null when it may launch.</summary>
    public string? LaunchRefusal() => Availability?.Invoke()?.LaunchRefusal(LockedPartsInDraft(), DisplayName);

    /// <summary>Plan 415: the session whose funds and resource unit costs the editor shows (set by the host); no funds there, no money is shown.</summary>
    public Func<DemoFreePlaySession?>? FundsSession { get; init; }

    /// <summary>
    /// Plan 2055: the career the building's mods read (<c>IExternalModuleProvider.SupplyCareer</c>): the researched tech nodes gate what a mod offers (a
    /// TweakScale scale step), so the editor hands them over once its session is known. Nothing with no mod layer or no session.
    /// </summary>
    public void SupplyCareerToMods()
    {
        if (Periapsis.Sim.World.ExternalModules.Provider is not { } provider || FundsSession?.Invoke() is not { } session)
            return;
        provider.SupplyCareer(session.ExternalCareerForMods());
    }

    /// <summary>
    /// Plan 2158: the part-list filters the loaded mods added when the editor's toolbar became ready (Community Category Kit's categories), shown as buttons of the
    /// part list. Called after the mod layer entered the editor scene (which fires the event); no mod layer shows none.
    /// </summary>
    public void RefreshModFilters() =>
        _cataloguePanel?.SetModFilters(Periapsis.Sim.World.ExternalModules.Provider?.PartFilters() ?? Array.Empty<Periapsis.Sim.World.ExternalPartFilter>());

    // ---- plan 417: facility limits ----------------------------------------------------------------------------------------------------

    /// <summary>The roster name of the building this editor is in (the vessel assembly building or the spaceplane hangar).</summary>
    public string EditorBuilding => _facility == EditorFacility.SPH ? Periapsis.Sim.Career.FacilityBuildings.Sph : Periapsis.Sim.Career.FacilityBuildings.Vab;

    /// <summary>The building the chosen launch site belongs to: the runway or the launch pad.</summary>
    public string SiteBuilding => FacilityLimitRules.SiteBuildingOf(LaunchSite);

    /// <summary>
    /// What the limits look at on the draft: its parts, its launch mass and the size of the box round the placed parts (metres: the width is the larger horizontal extent on a pad, the
    /// across extent on a runway, the length the along extent). The size is null with no placed part.
    /// </summary>
    public CraftLimitStats LimitStats()
    {
        var session = FundsSession?.Invoke();
        var stats = FacilityLimitRules.OfDraft(_draft, LookupPart, session?.ResourceDensitiesKgPerUnit ?? _densities());
        stats = stats with { MassTonnes = stats.MassTonnes + CrewMassTonnes(_draft) }; // plan 471: the launch mass has the people in it
        if (_scene.CraftBounds() is { } box)
        {
            var runway = LaunchSite.IsRunway();
            stats = stats with { Size = (runway ? box.Size.X : System.Math.Max(box.Size.X, box.Size.Z), box.Size.Y, box.Size.Z) };
        }
        return stats;
    }

    /// <summary>The limits the draft is over at this building and launch site (empty outside career or when it is inside them all).</summary>
    public IReadOnlyList<FacilityViolation> LimitViolations() =>
        FundsSession?.Invoke()?.Facilities is { Leveled: true } levels ? FacilityLimitRules.Violations(levels, EditorBuilding, SiteBuilding, LimitStats()) : Array.Empty<FacilityViolation>();

    /// <summary>
    /// The limits line (career only): the buildings and their levels, what the draft has against each recorded limit, and the reason a launch would be refused. Empty in sandbox and science.
    /// A figure that is not recorded is not shown as a limit.
    /// </summary>
    public EditorLimitsView LimitsLine()
    {
        if (FundsSession?.Invoke()?.Facilities is not { Leveled: true } levels)
            return EditorLimitsView.None;
        var stats = LimitStats();
        var editorLimits = levels.LimitsOf(EditorBuilding);
        var siteLimits = levels.LimitsOf(SiteBuilding);
        var ci = CultureInfo.InvariantCulture;
        var parts = new List<string>();
        parts.Add(editorLimits.MaxParts is { } maxParts ? Txt.Get("#PERI_ed_lim_parts_of", stats.Parts.ToString(ci), maxParts.ToString(ci)) : Txt.Get("#PERI_ed_lim_parts", stats.Parts.ToString(ci)));
        parts.Add(siteLimits.MaxMassTonnes is { } maxMass ? Txt.Get("#PERI_ed_lim_mass_of", stats.MassTonnes.ToString("0.##", ci), maxMass.ToString("0.##", ci)) : Txt.Get("#PERI_ed_lim_mass", stats.MassTonnes.ToString("0.##", ci)));
        if (stats.Size is { } size && (siteLimits.MaxHeightMetres is not null || siteLimits.MaxWidthMetres is not null || siteLimits.MaxLengthMetres is not null))
        {
            var runway = LaunchSite.IsRunway();
            string Dim(string label, double value, double? max) => max is { } m ? Txt.Get("#PERI_ed_lim_dim_of", label, value.ToString("0.#", ci), m.ToString("0.#", ci)) : Txt.Get("#PERI_ed_lim_dim", label, value.ToString("0.#", ci));
            parts.Add(Dim(Txt.Get("#PERI_ed_lim_height"), size.Height, siteLimits.MaxHeightMetres) + ", " + Dim(Txt.Get("#PERI_ed_lim_width"), size.Width, siteLimits.MaxWidthMetres) + (runway ? ", " + Dim(Txt.Get("#PERI_ed_lim_length"), size.Length, siteLimits.MaxLengthMetres) : "") + " m");
        }
        var head = Periapsis.Sim.Presentation.HubFacilityRules.DisplayName(EditorBuilding) + " " + levels.LevelOf(EditorBuilding).ToString(ci) + ", "
            + Periapsis.Sim.Presentation.HubFacilityRules.DisplayName(SiteBuilding) + " " + levels.LevelOf(SiteBuilding).ToString(ci) + ": ";
        var violations = LimitViolations();
        var text = head + string.Join(", ", parts);
        if (violations.Count > 0)
            text += "  |  " + Txt.Get("#PERI_ed_lim_over", string.Join(" ", violations.Select(v => v.Text())));
        // Plan 491: the pill shows only the figures, compactly; the full wording (buildings, levels, the reason) is its tooltip.
        var items = new List<LimitItem>();
        items.Add(new LimitItem(Txt.Get("#PERI_ed_lim_pill_parts", stats.Parts.ToString(ci) + (editorLimits.MaxParts is { } p ? "/" + p.ToString(ci) : "")), ToneOf(stats.Parts, editorLimits.MaxParts)));
        items.Add(new LimitItem(stats.MassTonnes.ToString("0.#", ci) + (siteLimits.MaxMassTonnes is { } m ? "/" + m.ToString("0.#", ci) : "") + " t", ToneOf(stats.MassTonnes, siteLimits.MaxMassTonnes)));
        if (stats.Size is { } box && (siteLimits.MaxHeightMetres is not null || siteLimits.MaxWidthMetres is not null || siteLimits.MaxLengthMetres is not null))
        {
            LimitItem Dim(string label, double value, double? max) => new(label + " " + value.ToString("0.0", ci) + (max is { } x ? "/" + x.ToString("0.#", ci) : "") + " m", ToneOf(value, max));
            items.Add(Dim(Txt.Get("#PERI_ed_lim_h"), box.Height, siteLimits.MaxHeightMetres));
            items.Add(Dim(Txt.Get("#PERI_ed_lim_w"), box.Width, siteLimits.MaxWidthMetres));
            if (LaunchSite.IsRunway())
                items.Add(Dim(Txt.Get("#PERI_ed_lim_l"), box.Length, siteLimits.MaxLengthMetres));
        }
        return new EditorLimitsView(items, text);
    }

    /// <summary>How near <paramref name="value"/> is to <paramref name="max"/> (none recorded: well inside): past it is over, within a tenth of it is near.</summary>
    private static LimitTone ToneOf(double value, double? max) =>
        max is not { } limit || limit <= 0.0 ? LimitTone.Ok : value > limit + 1e-9 ? LimitTone.Over : value >= limit * 0.9 ? LimitTone.Near : LimitTone.Ok;

    private CraftCost? _cost;

    /// <summary>Plan 415: the cost of the draft (career only), kept up to date when the draft or a fill changes; null when the game has no funds.</summary>
    public CraftCost? Cost => _cost;

    private PartDefinition? LookupPart(string name) => _catalogue.TryGet(name, out var def) ? def : null;

    private Periapsis.Sim.Inventory.InventoryCatalogue? _itemCatalogue;

    /// <summary>Plan 447: the item specs (volume, stack, mass) of every part, built once from the part catalogue.</summary>
    public Periapsis.Sim.Inventory.InventoryCatalogue ItemCatalogue => _itemCatalogue ??= new Periapsis.Sim.Inventory.InventoryCatalogue(_catalogue.Parts);

    /// <summary>Plan 447 (inventory step 4): what the part window's slots row needs, with the game's part gating as it is now.</summary>
    public EditorInventoryContext InventoryContext() =>
        new(ItemCatalogue, LookupPart, Periapsis.Sim.Inventory.EditorInventory.StorableItems(_catalogue, ItemCatalogue), DisplayName, Availability?.Invoke());

    private void RefreshCost()
    {
        var session = FundsSession?.Invoke();
        _cost = session is { FundsActive: true } ? CraftCostRules.OfDraft(_draft, LookupPart, session.ResourceUnitCosts) : null;
        _limits = LimitsLine(); // plan 417: the parts, mass and size against the buildings' limits, kept with the cost
    }

    /// <summary>Plan 417: a building's level changed while this editor exists (an upgrade at the hub): the limits line is worked out again.</summary>
    public void RefreshLimits()
    {
        RefreshCost();
        UpdateStatus();
    }

    private EditorLimitsView _limits = EditorLimitsView.None;

    /// <summary>Plan 417: the facility limits as last worked out (career only; plan 491: the craft summary pill's second line).</summary>
    public EditorLimitsView Limits => _limits;

    /// <summary>Plan 415: the funds in hand, or null when the game has none.</summary>
    public double? FundsInHand => FundsSession?.Invoke() is { FundsActive: true } s ? s.Funds!.Balance : null;

    /// <summary>Plan 415: "Cost 500 (dry 316)" for a part in a catalogue tile's tooltip, or null in a game without funds.</summary>
    public string? PartCostLine(PartDefinition part)
    {
        if (FundsSession?.Invoke() is not { FundsActive: true } s)
            return null;
        var line = Txt.Get("#PERI_pi_cost") + " " + CraftCostRules.OfPart(part, null, null, s.ResourceUnitCosts).Text();
        // Plan 1496: the entry cost only matters while the part is locked in R&D; once unlocked the tooltip does not list it.
        if (part.EntryCost is { } entry and > 0 && Availability?.Invoke() is { Gated: true } availability && !availability.IsUnlocked(part))
        {
            var charged = s.EntryCostOf(part);
            line += "; entry cost " + charged.ToString("N0", CultureInfo.InvariantCulture);
            // Plan 427: a strategy's discount on the entry cost, with the price it carries.
            if (System.Math.Abs(charged - entry) > 0.5 && s.StrategyChargeNote(Periapsis.Sim.Career.StrategyReasons.RnDPartPurchase, entry) is { } note)
                line += " (" + note + ")";
        }
        return line;
    }

    /// <summary>Plan 415: the cost line of a part in the draft for its window: its variant and what its tanks hold are counted.</summary>
    public string? EntryCostLine(string entryId)
    {
        if (FundsSession?.Invoke() is not { FundsActive: true } s || !_draft.TryGetEntry(entryId, out var entry) || LookupPart(entry.PartName) is not { } part)
            return null;
        return Txt.Get("#PERI_pi_cost") + " " + CraftCostRules.Compute(new[] { CraftCostRules.CostedPartOf(entry, part, LookupPart) }, LookupPart, s.ResourceUnitCosts).Text();
    }

    /// <summary>The install's physics configuration (its lift curves), for the centre-of-lift marker; null until the session has loaded it.</summary>
    public Func<Periapsis.Data.Physics.PhysicsConfig?>? PhysicsConfig { get; init; }

    /// <summary>The offset gizmo.</summary>
    public EditorGizmo Gizmo => _gizmo;

    /// <summary>The Place, Move and Rotate strip.</summary>
    public EditorToolStrip ToolStrip => _toolStrip;

    /// <summary>The editor's part windows.</summary>
    public EditorPartWindows PartWindows => _partWindows;

    /// <summary>The building interior (it is built a moment after the editor first exists: see <see cref="InteriorReady"/>).</summary>
    public EditorInterior Interior => _interior;

    /// <summary>Shows or hides the editor's panels (the harness measures the lit scene without them).</summary>
    public void SetUiVisible(bool visible)
    {
        _ui.Visible = visible;
        _modal.Visible = visible;
    }

    /// <summary>True once the building interior is drawn and the assembly origin is at its anchor.</summary>
    public bool InteriorReady => _interior.IsReady;

    /// <summary>
    /// Plan 486: everything the editor's first frame needs is there: the building interior is drawn and the catalogue's first page has its part pictures (the loading screen stays up until then; before,
    /// the pictures and the room were seen arriving).
    /// </summary>
    public bool FirstFrameReady => _interior.IsReady && _previews.Pending == 0;

    /// <summary>Plan 486: catalogue part pictures still to be drawn (the harness reads it when the loading screen goes).</summary>
    public int PicturesPending => _previews.Pending;

    /// <summary>Plan 486: how far the editor's load is (0 to 1) and what it is waiting for, for the loading screen's bar.</summary>
    public (double Fraction, string Text) LoadProgress()
    {
        var shown = _previews.Rendered + _previews.Pending;
        var pictures = shown == 0 ? 1.0 : (double)_previews.Rendered / shown;
        var room = _interior.IsReady ? 1.0 : _interior.Objects > 0 ? 0.5 : 0.0;
        var text = !_interior.IsReady ? Txt.Get("#PERI_ed_building_the_hangar") : _previews.Pending > 0 ? Txt.Get("#PERI_ed_drawing_pictures", _previews.Rendered.ToString(CultureInfo.InvariantCulture), shown.ToString(CultureInfo.InvariantCulture)) : Txt.Get("#PERI_ed_ready");
        return (0.6 * room + 0.4 * pictures, text);
    }

    /// <summary>The staging column.</summary>
    public EditorStagingColumn StagingColumn => _stagingColumn;

    /// <summary>The crew window.</summary>
    public EditorCrewWindow CrewWindow => _crewWindow;

    /// <summary>The shared staging rules this editor follows.</summary>
    public EditorStaging Staging => _staging;

    /// <summary>The crew assignment: the seats chosen so far.</summary>
    public EditorCrewAssignment Crew => _crew;

    /// <summary>Plan 640: the live game's roster (it holds the tourists of accepted tours before any save); the crew is chosen from it when set, else from the saved roster.</summary>
    public Func<CrewRoster?>? LiveRoster { get; set; }

    /// <summary>The crew manifest that goes with a launch (part index in the draft to names), or null while every seat is the default fill.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<string>>? CrewManifest => _crew.LaunchManifest(_draft, CapacityOf);

    /// <summary>Plan 832: puts the crew choice of a launch back (the revert to the building).</summary>
    public void RestoreCrew(IReadOnlyDictionary<int, IReadOnlyList<string>>? manifest) => _crew.Restore(manifest, _draft, CapacityOf);

    /// <summary>Plan 1716: the loose parts of the draft (not connected to the craft) as craft texts, carried by a launch so a revert to the building brings them back.</summary>
    public IReadOnlyList<string> LooseCraftTexts() => EditorLooseParts.WriteGroups(_draft, _catalogue);

    /// <summary>
    /// Plan 1716: puts the loose parts of a launch back beside the craft a revert to the building has loaded, at their saved poses and settings. The craft
    /// itself is not changed; the loose parts are free parts, so the craft's own numbering and crew seats stay as they are.
    /// </summary>
    public void RestoreLooseParts(IReadOnlyList<string>? texts)
    {
        if (texts is null || texts.Count == 0)
            return;
        var restored = EditorLooseParts.Restore(_draft, _catalogue, texts, out var problems);
        if (restored == 0 && problems.Count == 0)
            return;
        _scene.Rebuild(_draft);
        _history.Reset(_draft);
        RefreshCentres();
        RefreshCost(); // plan 415
        foreach (var problem in problems)
            GD.PushWarning($"[Periapsis.Godot] loose parts: {problem}");
        GD.Print($"[Periapsis.Godot] editor restored {restored} loose part(s)");
    }

    /// <summary>Plan 832: why the craft cannot launch for want of anyone to control it (no one aboard, no probe core), or null.</summary>
    public string? CrewLaunchRefusal() =>
        _crew.LaunchRefusal(_draft, CapacityOf, name => _models.Definition(name) is { } def && Periapsis.Data.Parts.CommandModuleData.MinimumCrew(def) == 0);

    /// <summary>The install's resource densities the stage readout uses (the harness re-runs the analysis with them).</summary>
    public IReadOnlyDictionary<string, double>? Densities => _densities();

    /// <summary>The seats of a part by name (0 for none).</summary>
    public int CapacityOf(string partName) => PartCrewCapacity.Read(_models.Definition(partName));

    /// <summary>
    /// Plan 471: the mass of the people the draft would launch with, kg by entry id (each seated person weighs the install's <c>kerbalCrewMass</c>), or null when nobody sits
    /// in a part or the config says nothing. The mass readout, the launch limits and the stage delta-v all add it, as the flight does.
    /// </summary>
    public IReadOnlyDictionary<string, double>? CrewMassKgByEntry(EditorAssemblyDraft draft)
    {
        var config = PhysicsConfig?.Invoke();
        var unitKg = config is { KerbalCrewMassTonnes: > 0 } ? Periapsis.Sim.Units.MassUnits.TonnesToKg(config.KerbalCrewMassTonnes) : 0.0;
        var perSeat = config?.PerSeatReductionTonnes ?? 0.0;
        if (unitKg <= 0 && perSeat <= 0)
            return null;
        var occupied = _crew.OccupiedByEntryId(draft, CapacityOf);
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        // Plan 475: signed. Every seat takes its reduction off the part's config mass (filled or not) and each person adds back the crew mass.
        foreach (var entry in draft.Entries)
        {
            var kg = occupied.TryGetValue(entry.EntryId, out var people) ? people * unitKg : 0.0;
            kg -= Periapsis.Sim.Units.MassUnits.TonnesToKg(PartCrewCapacity.SeatReductionTonnes(_models.Definition(entry.PartName), perSeat));
            if (System.Math.Abs(kg) > 1e-9)
                result[entry.EntryId] = kg;
        }
        return result.Count == 0 ? null : result;
    }

    /// <summary>The mass of everyone the draft would launch with, tonnes (0 when nobody).</summary>
    public double CrewMassTonnes(EditorAssemblyDraft draft)
    {
        var total = 0.0;
        if (CrewMassKgByEntry(draft) is { } byEntry)
            foreach (var kg in byEntry.Values)
                total += kg;
        return Periapsis.Sim.Units.MassUnits.KgToTonnes(total);
    }

    /// <summary>The part catalogue.</summary>
    public PartCatalogue PartCatalogue => _catalogue;

    /// <summary>True while the editor is shown (and takes input).</summary>
    public bool Active { get; private set; }

    /// <summary>Where a launch from this building goes: the assembly building to the pad, the hangar to the runway.</summary>
    public SpawnSite LaunchSite => _siteChoice ?? DefaultSite;

    private SpawnSite DefaultSite => _facility == EditorFacility.SPH ? SpawnSite.Runway : SpawnSite.Pad;

    private SpawnSite? _siteChoice;

    /// <summary>Plan 352: the sites the Launch button's list offers: the space centre's own first, then the building's other sites (runways for the hangar, pads for the assembly building, <see cref="SurfaceSites"/>).</summary>
    public IReadOnlyList<(SpawnSite Site, string Label)> LaunchSites()
    {
        var runway = _facility == EditorFacility.SPH;
        var sites = new List<(SpawnSite, string)> { (DefaultSite, runway ? LaunchSiteMarkers.RunwayLabel : LaunchSiteMarkers.PadLabel) };
        foreach (var other in SurfaceSites.LaunchSitesFor(runway, SurfaceRecords?.Invoke(), HomeBodyId?.Invoke() ?? -1))
            sites.Add((other.Site, other.Label));
        return sites;
    }

    /// <summary>Launches the craft from another site than the default (a pick from the Launch button's list); returns the launch file's path, or null when the launch was refused.</summary>
    public string? LaunchAt(SpawnSite site)
    {
        _siteChoice = site;
        try
        {
            return Launch();
        }
        finally
        {
            _siteChoice = null;
        }
    }

    /// <summary>The part models (the harness reads the definitions through it).</summary>
    public EditorPartModels Models => _models;

    // Plan 700: the templates are models outside the tree; only the editor that built them can free them.
    public override void _ExitTree()
    {
        if (Active)
            WriteAutosave(); // plan 1270: quitting from inside the editor keeps the craft, its crew and its saved identity
        if (ExternalGuiLayer.PartPictures == _previews)
            ExternalGuiLayer.PartPictures = null; // plan 2198: a mod's item icons no longer read this editor's pictures
        _models.FreeTemplates();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest && Active)
            WriteAutosave(); // plan 1270: the window's close button
    }

    /// <summary>Env <c>PERIAPSIS_EDITOR_TIER=1..3</c> (harness): builds that tier's room whatever the game's level is.</summary>
    public const string TierVariable = "PERIAPSIS_EDITOR_TIER";

    /// <summary>
    /// Plan 546: the room of the building's own level in a leveled (career) game, as the original shows it (the tier-3 rooms are the only ones with vehicles); the first tier's elsewhere
    /// (the room this head has always built). <see cref="TierVariable"/> overrides both.
    /// </summary>
    private int InteriorTier()
    {
        if (int.TryParse(System.Environment.GetEnvironmentVariable(TierVariable), out var forced) && forced is >= 1 and <= 3)
            return forced;
        // Plan 550: outside a career the level is the game's stored tier (the top level unless the game says otherwise), the one rule the hub's buildings use (FacilityLevels.LevelOf).
        return FundsSession?.Invoke()?.Facilities is { } levels ? levels.StockLevelOf(EditorBuilding) : Periapsis.Sim.Save.GameInfo.MaxFacilityTier;
    }

    public override void _Ready()
    {
        _scene = new EditorScene(_facility, _models) { ServosSource = () => Servos };
        AddChild(_scene);
        // Plan 1651: Shift and the wheel move the camera along the craft's long axis (up in the assembly building, along the floor in the hangar), within the craft's extent.
        _scene.Camera.CraftAxis = _scene.Frames.DirectionToGodot(new Periapsis.Sim.Math.Vec3(0, 1, 0)).Normalized();
        _scene.Camera.CraftBox = () => _scene.CraftBounds();
        _placement = new EditorPlacementController(_scene, _models, () => _draft, _bindings);
        _placement.DraftChanged += OnDraftChanged;
        // Plan 1483: the building's part limit, like the pad's mass limit, stops the launch (FacilityLimitRules.Violations), never a placement; the count shows in the danger colour while over.
        _placement.Refused += Note;
        _placement.ReRootClicked += id => ReRootOn(id);
        _placement.RootPlaced += FrameRootPart;
        AddChild(_placement);
        _gizmo = new EditorGizmo(_scene, () => _draft);
        _gizmo.Changed += OnDraftChanged;
        _scene.AddChild(_gizmo);
        _placement.Gizmo = _gizmo;
        _interior = new EditorInterior(_dataDirectory, _facility, message => GD.Print(message), InteriorTier());
        _interior.RoomReady += OnInteriorReady;
        _scene.AddChild(_interior);
        _interior.Begin();

        _ui = new CanvasLayer { Layer = 20, Name = "EditorUi" };
        AddChild(_ui);
        _modal = new CanvasLayer { Layer = 31, Name = "EditorModal" };
        AddChild(_modal);

        _previews = new PartPreviewRenderer(_models) { BudgetMs = LoadingBudgetMs }; // plan 1505: behind the loading screen several pictures a frame; _Process puts the play budget back
        AddChild(_previews);
        ExternalGuiLayer.PartPictures = _previews; // plan 2198: a mod's item icons (KIS's) draw the part's picture from the catalogue
        _cataloguePanel = new CataloguePanel(_catalogue.ListedParts, DisplayName, _previews, new CategoryGlyphs(TextureCatalog, message => GD.Print(message)), () => Availability?.Invoke(), PartCostLine);
        _cataloguePanel.LockedPartPressed += (part, words) => Note(Txt.Get("#PERI_ed_x_is_locked_y", DisplayName(part), words));
        _cataloguePanel.HiddenParts = () => HiddenParts?.Invoke();
        _cataloguePanel.HideRequested += (part, hide) =>
        {
            SetPartHidden?.Invoke(part.Name, hide);
            _cataloguePanel.RefreshAvailability();
            Note(DisplayName(part) + (hide ? " is hidden from this game's editor." : " is shown in this game's editor again."));
        };
        // Plan 327: with a part in hand, a click on a tile drops (discards) the held part, as a click on the grid's background does; it does not pick the tile's part.
        _cataloguePanel.PartPicked += part =>
        {
            if (_placement.Placing)
                _placement.Discard();
            else
                _placement.Pick(part);
        };
        _cataloguePanel.BackgroundPressed += () => _placement.Discard();
        _ui.AddChild(_cataloguePanel);
        WireSubassemblies(); // plan 751

        _symmetry = new SymmetryBar(() => _draft)
        {
            HoveredGroupForcesMirror = () => _placement.Placing && _placement.Candidate is { } m && EditorSymmetryCopies.ForcesMirror(_draft, m.ParentEntryId),
            HoveredGroupSize = () => _placement.Placing && _placement.Candidate is { } c && _draft.GetGroupMembers(c.ParentEntryId).Count >= 2 ? _draft.GetGroupMembers(c.ParentEntryId).Count : null,
        };
        _ui.AddChild(_symmetry);

        // Plan 592: the bodies the stage readout can be for (the home body first and chosen); the choice lasts for the editor session.
        if (BodyConfigText is { } bodyText && _staging.Bodies.Count == 0)
        {
            try
            {
                _staging.Bodies = EditorBodyChoice.FromConfigText(bodyText);
                if (_staging.Bodies.Count > 0)
                    // Plan 1671: the vertical building reads the ascent, the hangar sea level.
                    _staging.Choose(_staging.Bodies[0], _facility == EditorFacility.SPH ? EditorCondition.SeaLevel : EditorCondition.AscentCondition);
            }
            catch (Exception ex)
            {
                GD.PushWarning($"[Periapsis.Godot] editor: the body list for the stage readout could not be read: {ex.Message}");
            }
        }
        _stagingColumn = new EditorStagingColumn(() => _draft, _staging, _densities, name => _models.Definition(name) is { } def ? DisplayName(def) : name);
        _stagingColumn.Hovered += ids => _scene.SetHighlight(IndicesOf(ids));
        _ui.AddChild(_stagingColumn);
        _crewWindow = new EditorCrewWindow(() => _draft, () => _crew, CapacityOf, name => _models.Definition(name) is { } def ? DisplayName(def) : name);
        _ui.AddChild(_crewWindow);
        _crewWindow.PartHovered += index => _scene.SetHighlight(index >= 0 && index < _draft.Entries.Count ? new[] { index } : Array.Empty<int>()); // plan 745

        _toolStrip = new EditorToolStrip(() => _draft);
        _toolStrip.ClearRequested += RequestClear;
        _toolStrip.SubassemblyRequested += () => RequestSaveSubassembly(); // plan 751: saves the part the Move or Rotate tool selected
        _toolStrip.MarkersToggled += () => ShowCentreOfMass(!_showCentres);
        _toolStrip.ThrustToggled += () => ShowCentreOfThrust(!_showThrust);
        _toolStrip.LiftToggled += () => ShowCentreOfLift(!_showLift);
        _toolStrip.ToolChosen += tool =>
        {
            if (tool is EditorHangarTool.Place or EditorHangarTool.ReRoot)
                _gizmo.ClearSelection();
            UpdateStatus();
        };
        _toolStrip.Avoid = () => new Control?[] { _topBar?.StatsPill, _topBar?.Career };
        _ui.AddChild(_toolStrip);
        _partWindows = new EditorPartWindows(() => _draft, _models.Definition, DisplayName, _localization) { CostLine = EntryCostLine, Servos = () => Servos, Inventory = InventoryContext };
        _partWindows.InventoryRefused += why => Note("Inventory: " + why);
        _partWindows.HeldPart = () => _placement.Hand?.Name;
        _partWindows.HeldPartCount = () => _placement.HandPartCount;
        _partWindows.HeldPartStored += () => { _placement.Discard(); Note("Stored in the container."); };
        _cataloguePanel.Description = part => PartNameResolver.ResolveDescription(part, _localization);
        _cataloguePanel.IsStorableItem =part => ItemCatalogue.Get(part.Name) is { IsStorable: true };
        _partWindows.ServoChanged += _ => OnServoChanged();
        _partWindows.FairingBuildRequested += id =>
        {
            // Plan 485: the window closes so it does not stand in the way of the clicks that shape the shell.
            _partWindows.CloseAll();
            _placement.BeginFairingBuild(id);
        };
        // Plan 1719: the fairing's "Expand" row spreads the shell open in the editor (a view; the draft is not changed).
        _partWindows.FairingExpandRequested += id => _scene.SetFairingExpanded(id, !_scene.IsFairingExpanded(id));
        _partWindows.FairingExpanded = id => _scene.IsFairingExpanded(id);
        _partWindows.SubassemblyRequested += id => RequestSaveSubassembly(id); // plan 751: the "Save as subassembly" row
        _partWindows.PreviewRequested += ShowServoPreview;
        _partWindows.SweepRequested += StartSweep;
        _partWindows.WindowClosed += _ => EndPreview();
        _partWindows.VariantChanged += _ =>
        {
            // Plan 380: a variant changes the objects shown, the texture and the nodes (the draft moved what hangs on a moved node): draw the draft again.
            _gizmo.ClearSelection();
            _scene.Rebuild(_draft);
            RefreshCentres();
        };
        _partWindows.SettingChanged += _ =>
        {
            _scene.RefreshDeploy(_draft); // plan 332: a changed start state plays its animation
            _scene.RefreshFlags(_draft, CraftFlag); // plan 350: a flag decal shown, hidden or mirrored
            RefreshCost(); // plan 415: a fill or a variant changes the cost
            UpdateStatus();
            RefreshCentres(); // a fuel amount moves the centre of mass
        };
        _placement.PartWindowRequested += (index, position) =>
            _partWindows.HandleClick(index >= 0 && index < _draft.Entries.Count ? _draft.Entries[index].EntryId : null, position);
        _ui.AddChild(_partWindows);

        _topBar = new EditorTopBar(
            _facility == EditorFacility.SPH ? Txt.Get("#PERI_ed_spaceplane_hangar") : Txt.Get("#PERI_ed_vehicle_assembly_building"),
            Txt.Get("#PERI_ed_launch"));
        _topBar.SaveRequested += name => RequestSave(name);
        _topBar.LoadRequested += OpenLoad;
        _topBar.LaunchRequested += () => Launch();
        _topBar.SetLaunchSites(System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(LaunchSites(), s => s.Label)));
        _topBar.LaunchSiteRequested += index =>
        {
            var sites = LaunchSites();
            if (index >= 0 && index < sites.Count)
                LaunchAt(sites[index].Site);
        };
        _topBar.ReturnRequested += Return;
        _topBar.CareerSource = () => FundsSession?.Invoke()?.BuildCareerSummary() ?? Periapsis.Sim.Presentation.CareerSummary.None;
        _topBar.CrewRequested += () => _crewWindow.Toggle();
        _topBar.ContractsRequested += ToggleContracts;
        _cataloguePanel.ContractTest = part => FundsSession?.Invoke()?.ContractTestLabelOf(part.Name);
        _topBar.FlagRequested += OpenFlagPicker;
        _topBar.ActionGroupsRequested += () => SetActionGroupsMode(!ActionGroupsMode);
        _ui.AddChild(_topBar);

        // Plan 375: the Action Groups mode's panels (hidden until the top bar's button switches to them).
        _actionGroups = new EditorActionGroupsPanel(() => _draft, _catalogue, name => _models.Definition(name) is { } def ? DisplayName(def) : name) { Visible = false };
        _actionGroups.GroupGate = group =>
            FundsSession?.Invoke()?.ActionGroupRefusal(_facility == EditorFacility.SPH ? CraftFacility.Sph : CraftFacility.Vab, group);
        _actionGroups.GateRefused += Note;
        _actionGroups.Hovered += ids => _scene.SetHighlight(IndicesOf(ids));
        _actionGroups.SelectionChanged += () => _scene.SetSelection(IndicesOf(_actionGroups.SelectedEntries));
        _actionGroups.Changed += () => { UpdateStatus(); };
        _placement.ActionGroupPartClicked += index =>
            _actionGroups.SelectEntry(index >= 0 && index < _draft.Entries.Count ? _draft.Entries[index].EntryId : null);
        _ui.AddChild(_actionGroups);
        _topBar.SetFlag(CraftFlag);

        _scene.Rebuild(_draft);
        _history.Reset(_draft);
        UpdateStatus();
    }

    /// <summary>A part's display name (the localisation resolves a title key; the part name otherwise).</summary>
    public string DisplayName(PartDefinition part) => PartNameResolver.ResolveDisplayName(part, _localization);

    /// <summary>
    /// The room is built: its floor and lights replace the plain ones, the assembly origin moves to the build volume's centre height and the camera is framed on the room (the shared layout's limits).
    /// </summary>
    /// <summary>The graphics shadow level in force (plan 383, a <c>GraphicsSettings.ShadowQuality…</c> code): read when the room is ready and each time the editor is entered. The host sets it; null means Off.</summary>
    public Func<int>? ShadowQuality { get; set; }

    private void ApplyShadows() => _interior.ApplyShadows(ShadowQuality?.Invoke() ?? 0);

    /// <summary>Plan 556: the box the camera may be in: the shell's bounds cut to the hall's and kept above the floor (the shell reaches down into the foundations).</summary>
    public static Aabb? CameraHall(Aabb? hall, Aabb? shell, double floorY)
    {
        if (shell is not { } s)
            return hall;
        var lo = s.Position;
        var hi = s.End;
        if (hall is { } h)
        {
            lo = new Vector3(Math.Max(lo.X, h.Position.X), Math.Max(lo.Y, h.Position.Y), Math.Max(lo.Z, h.Position.Z));
            hi = new Vector3(Math.Min(hi.X, h.End.X), Math.Min(hi.Y, h.End.Y), Math.Min(hi.Z, h.End.Z));
        }
        lo.Y = (float)Math.Max(lo.Y, floorY);
        return hi.X > lo.X && hi.Y > lo.Y && hi.Z > lo.Z ? new Aabb(lo, hi - lo) : hall;
    }

    private void OnInteriorReady(EditorInteriorPlan plan)
    {
        _scene.UseInterior(_interior, plan, _draft);
        ApplyShadows();
        RefreshCentres();
        _roomFrame = plan.Camera;
        if (plan.Camera is { } frame)
            _scene.Camera.FrameRoom(frame);
        ApplyEditorLimits();
        FrameDraft();
        UpdateStatus();
    }

    // ---- showing and hiding ------------------------------------------------------------------------------------------------

    /// <summary>The indices in the draft of the entries with the given ids (those that are not in it are left out).</summary>
    private List<int> IndicesOf(IReadOnlyList<string> ids)
    {
        var indices = new List<int>();
        for (var i = 0; i < _draft.Entries.Count; i++)
        {
            foreach (var id in ids)
            {
                if (string.Equals(_draft.Entries[i].EntryId, id, StringComparison.Ordinal))
                    indices.Add(i);
            }
        }
        return indices;
    }

    /// <summary>
    /// Plan 375: switches between building (Parts, the default) and assigning actions to groups. In Action Groups mode the catalogue, tool strip, symmetry bar and
    /// staging column are hidden, the gizmo and the part in hand are put away and a click on the craft picks a part for the group panels; the camera still turns and zooms.
    /// </summary>
    public void SetActionGroupsMode(bool on)
    {
        if (on == ActionGroupsMode)
            return;
        // Plan 806: the mode always opens; a group the building's level locks shows its lock message in the panel and takes no assignment (plan 417 refused the mode with a passing note).
        _placement.Cancel();
        _gizmo.ClearSelection();
        _partWindows.CloseAll();
        _crewWindow.Close();
        _scene.SetHighlight(Array.Empty<int>());
        ClearHoverOutline();
        ActionGroupsMode = on;
        _placement.ActionGroupsMode = on;
        _gizmo.Enabled = !on && _picker is null && _confirm is null && _flagPicker is null;
        _cataloguePanel.Visible = !on;
        _toolStrip.Visible = !on;
        _symmetry.Visible = !on;
        _stagingColumn.Visible = !on;
        _actionGroups.Visible = on;
        _topBar.SetActionGroupsMode(on);
        if (on)
            _actionGroups.SelectEntry(null);
        else
        {
            _actionGroups.SelectEntry(null);
            _scene.SetSelection(Array.Empty<int>());
        }
        _outlinedId = null;
        UpdateStatus();
    }

    /// <summary>Shows the editor: it takes input, its camera is current and its panels are up. The crew is chosen from the game's roster as the save has it now.</summary>
    public void Enter()
    {
        var previousCrew = _crew;
        _crew = new EditorCrewAssignment(LiveRoster?.Invoke() ?? EditorCrewAssignment.RosterFromSave(_persistentSave())) { StarsOf = CrewStars };
        _crew.Adopt(previousCrew); // plan 832: the seats chosen last time are still chosen
        Active = true;
        ProcessMode = ProcessModeEnum.Inherit;
        _scene.Visible = true;
        _ui.Visible = true;
        _modal.Visible = true;
        _scene.Camera.MakeCurrent();
        ApplyShadows();
        FrameDraft();
        // Plan 407: what was researched since the last visit (the research building is in the hub) shows up in the grid.
        _cataloguePanel.RefreshAvailability();
        _cataloguePanel.RefreshSubassemblies(); // plan 751: one list for both buildings: what the other one saved shows here
        RefreshLockedCount();
        RefreshCost();
        UpdateStatus();
    }

    /// <summary>Hides the editor, keeping its draft; any part in hand goes back where it came from.</summary>
    public void Leave()
    {
        _placement.Cancel();
        _gizmo.ClearSelection();
        _partWindows.CloseAll();
        ClosePicker();
        CloseSubassemblyDialog();
        _crewWindow.Close();
        if (_contracts is not null)
        {
            _contracts.Visible = false;
            UiKit.SetButtonLook(_topBar.ContractsButton!, UiKit.ButtonLook.Idle);
        }
        CloseConfirm();
        SetActionGroupsMode(false);
        _scene.SetHighlight(Array.Empty<int>());
        ClearHoverOutline();
        Active = false;
        _interior.ReleaseShadows();
        _scene.Visible = false;
        _ui.Visible = false;
        _modal.Visible = false;
        ProcessMode = ProcessModeEnum.Disabled;
    }

    /// <summary>Plan 1517: the first part was placed: the orbit target goes to the middle of its box and the camera to the distance that makes it fill a sensible share of the view (<see cref="EditorRootFraming"/>).</summary>
    public void FrameRootPart()
    {
        if (_scene.CraftBounds() is not { } box)
            return;
        var camera = _scene.Camera;
        camera.CentreOn(box.GetCenter());
        camera.Distance = EditorRootFraming.Distance(box.Size.Length() * 0.5, camera.Fov);
    }

    /// <summary>Points the camera at the middle of the draft (the origin when empty).</summary>
    public void FrameDraft()
    {
        var any = false;
        var centre = Vector3.Zero;
        foreach (var e in _draft.Entries)
        {
            centre += _scene.Frames.ToGodot(e.AssemblyPose.Position);
            any = true;
        }
        _scene.Camera.CentreOn(any ? centre / _draft.Entries.Count : _scene.Frames.Origin);
    }

    // ---- save, load, launch -----------------------------------------------------------------------------------------------

    /// <summary>Saves the draft as <paramref name="shipName"/> in the active game's building folder. Returns the path, or null (an empty draft, or no game).</summary>
    public string? Save(string shipName)
    {
        if (_draft.Entries.Count == 0)
        {
            Note(Txt.Get("#PERI_ed_nothing_to_save_the_craft_is_empty"));
            return null;
        }
        if (EditorCraftFiles.IsUntitled(shipName))
        {
            Note(Txt.Get("#PERI_ed_name_the_craft_before_saving_it"));
            _topBar.NameField?.GrabFocus();
            return null;
        }
        if (_shipsDirectory() is not { } directory)
        {
            Note(Txt.Get("#PERI_ed_nothing_saved_no_game_is_active_so_t"));
            return null;
        }
        try
        {
            // Plan 393: a craft that came from a file (or was reopened by a revert) and still has its name is saved over that same file.
            // Only a file in the game's own Ships folder is written over: a craft that came from the install is never touched, a save makes a copy in the game's folder.
            Periapsis.Sim.World.ExternalModules.KeepReshapedModuleStates(_draft); // a reshaped part's module state goes into the craft file
            var path = _savedPath is not null && string.Equals(shipName, _savedName, StringComparison.Ordinal) && IsInside(directory, _savedPath)
                ? EditorCraftFiles.SaveTo(_draft, _catalogue, shipName, _savedPath)
                : EditorCraftFiles.Save(_draft, _catalogue, shipName, directory);
            _savedPath = path;
            _savedName = shipName;
            _savedState = _draft.CaptureState(); // plan 1736: the craft as written is no longer unsaved work
            WriteAutosave(); // plan 1270: the autosave and the saved identity (and the crew) are current, so a quit now loses nothing
            RequestThumbnail(path);
            Note(Txt.Get("#PERI_scan_saved_x", Path.GetFileName(path)));
            GD.Print($"[Periapsis.Godot] editor saved {path}");
            return path;
        }
        catch (Exception ex)
        {
            Note(Txt.Get("#PERI_ed_save_failed_x", ex.Message));
            GD.PushWarning($"[Periapsis.Godot] editor save failed: {ex}");
            return null;
        }
    }

    /// <summary>
    /// Plan 649: the picture of the craft the load list shows, at <see cref="CraftThumbnails.PathFor"/> beside the saved file. The camera looks from where the
    /// player's camera is (same direction) at the middle of the parts, far enough to hold all of them, so a craft hidden behind a side panel is still in the frame.
    /// No interface is drawn (<see cref="ThumbnailCapture"/> renders the 3D world on its own).
    /// </summary>
    private const double ThumbnailFill = 0.82;

    private void RequestThumbnail(string craftPath)
    {
        if (CraftThumbnails.PathFor(craftPath) is not { } png || _draft.Entries.Count == 0)
            return;
        RequestPicture(png, null);
    }

    /// <summary>
    /// The picture of the craft (or, with <paramref name="only"/>, of those draft entries alone: plan 751, a subassembly's picture shows its own parts and nothing else), framed as plan 649 and 670 frame it, written to <paramref name="png"/>.
    /// </summary>
    private void RequestPicture(string png, IReadOnlyCollection<int>? only)
    {
        var shown = new List<EditorAssemblyDraftEntry>();
        for (var i = 0; i < _draft.Entries.Count; i++)
        {
            if (only is null || only.Contains(i))
                shown.Add(_draft.Entries[i]);
        }
        if (shown.Count == 0)
            return;
        var centre = Vector3.Zero;
        foreach (var e in shown)
            centre += _scene.Frames.ToGodot(e.AssemblyPose.Position);
        centre /= shown.Count;
        var radius = 1.0;
        foreach (var e in shown)
            radius = Math.Max(radius, (_scene.Frames.ToGodot(e.AssemblyPose.Position) - centre).Length() + 0.9);
        var camera = _scene.Camera;
        var direction = camera.GlobalPosition - camera.Target;
        direction = direction.LengthSquared() < 1e-6 ? new Vector3(0.4, 0.25, 1).Normalized() : direction.Normalized();
        var fit = radius / Math.Sin(Math.Min((double)camera.Fov, 60.0) * Math.PI / 360.0) * 1.05;
        var position = centre + direction * Math.Min(fit, camera.DistanceLimits.Max);
        var points = _scene.CraftBoundsPoints(only);
        if (points.Count > 0)
        {
            // Plan 670: fit the drawn meshes' box corners as seen from that direction to the 16:9 frame (the limiting side fills Fill of the half-extent), not a bounding sphere.
            var look = new Transform3D(Basis.Identity, Vector3.Zero).LookingAt(-direction, Vector3.Up);
            var right = look.Basis.X;
            var up = look.Basis.Y;
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            foreach (var p in points)
            {
                var x = p.Dot(right);
                var y = p.Dot(up);
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
            var mid = right * (float)((minX + maxX) / 2) + up * (float)((minY + maxY) / 2);
            var ty = Math.Tan(Math.Min((double)camera.Fov, 60.0) * Math.PI / 360.0) * ThumbnailFill;
            var tx = ty * 16.0 / 9.0;
            var distance = 1.0;
            foreach (var p in points)
            {
                var q = p - mid;
                var toward = q.Dot(direction); // how far the point is toward the camera from the middle
                distance = Math.Max(distance, Math.Max(Math.Abs(q.Dot(right)) / tx, Math.Abs(q.Dot(up)) / ty) + toward);
            }
            position = mid + direction * (float)Math.Min(distance, camera.DistanceLimits.Max * 4);
            centre = mid;
        }
        var pose = new Transform3D(Basis.Identity, position).LookingAt(centre, Vector3.Up);
        _scene.MarkCraftLayer(only);
        ThumbnailCapture.Request(this, png, pose, EditorScene.CraftLayer);
    }

    private static bool IsInside(string directory, string path)
    {
        var folder = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Loads a craft file into the editor, replacing the draft. Returns false (and says why in the status line) when it does not load. <paramref name="shipName"/> is the name
    /// the top bar shows (plan 324: a revert's file is not named after the ship); null shows the file's name. <paramref name="savedPath"/> (plan 393) is the file Save writes over while the name is
    /// unchanged: a revert reopens the craft as the file it was saved to; null when the craft has no file of its own.
    /// </summary>
    public bool LoadFile(string path, string? shipName = null, string? savedPath = null)
    {
        _placement.Cancel();
        _gizmo.ClearSelection();
        _partWindows.CloseAll();
        var loaded = EditorCraftFiles.Load(path, _catalogue, out var warnings, out var error);
        if (loaded is null)
        {
            Note(Txt.Get("#PERI_ed_load_failed_x", error.Split('\n')[0]));
            GD.PushWarning($"[Periapsis.Godot] editor load failed for {path}: {error}");
            return false;
        }
        _draft = loaded;
        _actionGroups.SelectEntry(null);
        _topBar.SetFlag(CraftFlag);
        _crew.Reset(); // the seats are by part index: another craft, other seats
        _topBar.SetShipName(shipName ?? Path.GetFileNameWithoutExtension(path));
        _savedPath = savedPath;
        _savedName = shipName ?? Path.GetFileNameWithoutExtension(path);
        _savedState = _draft.CaptureState(); // plan 1736: what was read from the file is the saved state
        _scene.Rebuild(_draft);
        _history.Reset(_draft);
        FrameDraft();
        RefreshCentres();
        var lockedOnLoad = LockedPartsInDraft();
        _lockedCount = lockedOnLoad.Count;
        RefreshCost(); // plan 415
        Note(Txt.Get("#PERI_ed_loaded_x", Path.GetFileName(path)) + (warnings.Count > 0 ? " (" + Txt.Get("#PERI_ed_n_warnings", warnings.Count.ToString()) + ")" : "")
            + (lockedOnLoad.Count > 0 ? ". " + Txt.Get("#PERI_ed_locked_on_load", lockedOnLoad.Count.ToString(), string.Join(", ", System.Linq.Enumerable.Select(lockedOnLoad, DisplayName))) : ""),
            NoteSeconds);
        GD.Print($"[Periapsis.Godot] editor loaded {path}: {_draft.Entries.Count} part(s)");
        return true;
    }

    /// <summary>Starts again with an empty draft.</summary>
    public void Clear()
    {
        _placement.Cancel();
        _gizmo.ClearSelection();
        _partWindows.CloseAll();
        // Plan 393: cleared in place (every part of the editor holds this draft), so Ctrl+Z can bring the craft back.
        _draft.Clear();
        _draft.MissionFlag = FlagLibrary.Agency;
        _savedPath = null;
        _savedName = null;
        _savedState = null; // plan 1736: a new craft has never been written
        _topBar.SetShipName(EditorCraftFiles.DefaultNewCraftName); // plan 1180: a new craft has the original's default name, so a Save cannot overwrite the cleared craft's file
        _actionGroups.SelectEntry(null);
        _crew.Reset();
        _scene.Rebuild(_draft);
        _topBar.SetFlag(CraftFlag);
        RefreshCentres();
        CommitHistory();
        RefreshCost(); // plan 415
        Note(Txt.Get("#PERI_ed_cleared"));
    }

    /// <summary>The Clear button (plan 309): asks first, because it throws the craft away. An empty draft has nothing to clear.</summary>
    public void RequestClear()
    {
        if (_confirm is not null)
            return;
        if (_draft.Entries.Count == 0)
        {
            Note(Txt.Get("#PERI_ed_nothing_to_clear_the_craft_is_empty"));
            return;
        }
        _placement.Cancel();
        var count = _draft.Entries.Count;
        _confirm = new ConfirmDialog(Txt.Get("#PERI_ed_clear_the_craft"), Txt.Get(count == 1 ? "#PERI_ed_all_x_part_are_removed_from_the_edit" : "#PERI_ed_all_x_parts_are_removed_from_the_edi", count.ToString(CultureInfo.InvariantCulture)), Txt.Get("#PERI_ed_clear"));
        _confirm.Confirmed += () =>
        {
            CloseConfirm();
            Clear();
        };
        _confirm.Cancelled += CloseConfirm;
        _modal.AddChild(_confirm);
        SetWindowOpen(true);
    }

    /// <summary>The path a Save of <paramref name="shipName"/> would write, or null when there is no game folder.</summary>
    public string? SaveTargetPath(string shipName)
    {
        if (_shipsDirectory() is not { } directory)
            return null;
        return _savedPath is not null && string.Equals(shipName, _savedName, StringComparison.Ordinal) && IsInside(directory, _savedPath)
            ? _savedPath
            : Path.Combine(directory, EditorCraftFiles.SanitiseFileName(shipName) + ".craft");
    }

    /// <summary>The Save button (plan 1180): a name that already has a craft file on disk (not this craft's own file) asks before overwriting, as the original does.</summary>
    public void RequestSave(string shipName)
    {
        if (_confirm is not null)
            return;
        var target = _draft.Entries.Count > 0 && !EditorCraftFiles.IsUntitled(shipName) ? SaveTargetPath(shipName) : null;
        if (target is null || !EditorCraftFiles.SaveNeedsOverwriteConfirm(target, _savedPath))
        {
            Save(shipName);
            return;
        }
        _placement.Cancel();
        _confirm = new ConfirmDialog(Txt.Get("#PERI_ed_overwrite_the_craft_q"), Txt.Get("#PERI_ed_craft_x_exists", Path.GetFileNameWithoutExtension(target)), Txt.Get("#PERI_menu_overwrite"));
        _confirm.Confirmed += () =>
        {
            CloseConfirm();
            Save(shipName);
        };
        _confirm.Cancelled += CloseConfirm;
        _modal.AddChild(_confirm);
        SetWindowOpen(true);
    }

    private void CloseConfirm()
    {
        if (_confirm is null)
            return;
        _modal.RemoveChild(_confirm);
        _confirm.QueueFree();
        _confirm = null;
        SetWindowOpen(false);
    }

    // ---- undo and redo, re-root (plan 393) ----------------------------------------------------------------------------------------------

    /// <summary>The craft's saved file (a Save wrote it, or it was loaded from the game's own Ships folder, or a revert reopened it), or null; Save writes over it while the name is unchanged.</summary>
    public string? SavedPath => _savedPath;

    /// <summary>The name typed in the top bar, or null while it is empty: a launch records it so a revert reopens the craft under it.</summary>
    public string? TypedShipName => string.IsNullOrWhiteSpace(_topBar.NameField?.Text) ? null : _topBar.ShipName;

    /// <summary>The undo and redo history (the harness reads its depth).</summary>
    public EditorDraftHistory History => _history;

    private int _stableFrames;
    private int _pollTick;

    /// <summary>
    /// Records the draft as an undo step when it differs from the last recorded state (plan 393). It runs from <see cref="_Process"/> every frame: a change counts as finished once the draft has held still
    /// for two looks (every third frame) with no mouse button down, no part in hand and no gizmo drag, so a drag or a slider is one step, a click is one step, and the half-way states of a pick-up are never recorded.
    /// </summary>
    private void PollHistory()
    {
        if (++_pollTick % 3 != 0)
            return;
        if (_placement.Placing || _gizmo.Dragging || Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right))
        {
            _stableFrames = 0;
            return;
        }
        if (_history.IsCurrent(_draft))
        {
            _stableFrames = 0;
            return;
        }
        if (++_stableFrames >= 2)
            CommitHistory();
    }

    /// <summary>Records the draft as an undo step now (nothing happens when it equals the last recorded state).</summary>
    public bool CommitHistory()
    {
        _stableFrames = 0;
        return _history.Commit(_draft);
    }

    /// <summary>Ctrl+Z: puts the craft back to before the last change. False (with a note) when there is nothing to undo.</summary>
    public bool Undo() => StepHistory(redo: false);

    /// <summary>Ctrl+Y or Ctrl+Shift+Z: puts back what Undo took away. False (with a note) when there is nothing to redo.</summary>
    public bool Redo() => StepHistory(redo: true);

    private bool StepHistory(bool redo)
    {
        if (_placement.Placing)
            _placement.Cancel(); // a part in hand goes back where it came from first
        CommitHistory(); // a change still waiting to be recorded is a step too
        var state = redo ? _history.Redo() : _history.Undo();
        if (state is null)
        {
            Note(redo ? Txt.Get("#PERI_ed_nothing_to_redo") : Txt.Get("#PERI_ed_nothing_to_undo"));
            return false;
        }
        var sameParts = _draft.Entries.Select(e => e.EntryId).SequenceEqual(state.EntryIds);
        _gizmo.ClearSelection();
        _partWindows.CloseAll();
        _draft.RestoreState(state);
        if (!sameParts)
            _crew.Reset(); // the seats are by part index
        _scene.Rebuild(_draft);
        _scene.RefreshFlags(_draft, CraftFlag);
        _topBar.SetFlag(CraftFlag);
        if (_actionGroups.SelectedEntries.Any(id => !_draft.TryGetEntry(id, out _)))
            _actionGroups.SelectEntry(null);
        RefreshCentres();
        Note(redo ? Txt.Get("#PERI_ed_redo") : Txt.Get("#PERI_ed_undo"));
        return true;
    }

    /// <summary>The Re-root tool's click (plan 393): the part becomes the root of the craft. The reason is in the status line when it cannot.</summary>
    public bool ReRootOn(string entryId)
    {
        if (_draft.WhyNotRoot(entryId, _models.Definition) is { } reason)
        {
            Note(reason);
            return false;
        }
        var name = _draft.TryGetEntry(entryId, out var entry) ? entry.PartName : entryId;
        if (_models.Definition(name) is { } definition && EditorCompoundLink.IsCompound(definition))
        {
            Note(Txt.Get("#PERI_ed_a_fuel_line_or_strut_cannot_be_the_r"));
            return false;
        }
        _placement.Cancel();
        CommitHistory();
        _draft.ReRoot(entryId, _models.Definition);
        _crew.Reset(); // the part order changed: the seats are by part index
        _gizmo.ClearSelection();
        _scene.Rebuild(_draft);
        RefreshCentres();
        CommitHistory();
        _toolStrip.Choose(EditorHangarTool.Place); // plan 628: the job is done, back to placing parts
        Note(Txt.Get("#PERI_ed_rerooted_x", name));
        return true;
    }

    // ---- centre markers --------------------------------------------------------------------------------------------------------------

    /// <summary>Shows or hides the centre-of-mass (yellow) and centre-of-thrust (cyan) markers (plan 309; hidden by default as in the Unity editor).</summary>
    public void ShowCentres(bool show)
    {
        _showCentres = show;
        _showThrust = show;
        _toolStrip.SetMarkersShown(show);
        _toolStrip.SetThrustShown(show);
        RefreshCentres();
    }

    /// <summary>Plan 573: shows or hides the centre-of-mass marker alone (the CoM button).</summary>
    public void ShowCentreOfMass(bool show)
    {
        _showCentres = show;
        _toolStrip.SetMarkersShown(show);
        RefreshCentres();
    }

    /// <summary>Plan 573: shows or hides the centre-of-thrust marker and its direction arrow (the CoT button).</summary>
    public void ShowCentreOfThrust(bool show)
    {
        _showThrust = show;
        _toolStrip.SetThrustShown(show);
        RefreshCentres();
    }

    /// <summary>Shows or hides the centre-of-lift marker (plan 353; hidden by default).</summary>
    public void ShowCentreOfLift(bool show)
    {
        _showLift = show;
        _toolStrip.SetLiftShown(show);
        RefreshCentres();
    }

    /// <summary>Puts the markers at the shared <see cref="EditorCentres"/> and <see cref="EditorCentreOfLift"/> of the draft as it stands.</summary>
    public void RefreshCentres()
    {
        if (_scene is null)
            return;
        if (_draft.Entries.Count == 0)
        {
            _centres = null;
            _centreOfLift = null;
            _scene.SetCentres(null, null, null, _showCentres, _showThrust);
            _scene.SetCentreOfLift(null, _showLift);
            _toolStrip.SetThrustOffset(null);
            return;
        }
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark(); // plan 2076: where a drag frame's centres go
        var centres = EditorCentres.Compute(_draft, _catalogue, _densities(), CrewMassKgByEntry(_draft));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ed.centres-compute", ref lap);
        // Plan 448: the thrust marker sits at the nozzles' thrust transforms, which only the drawn models know.
        if (centres.CentreOfThrust is not null && _scene.NozzleThrustCentre(_draft) is { } nozzleCentre)
            centres = centres with { CentreOfThrust = nozzleCentre };
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ed.centres-nozzle", ref lap);
        _centres = centres;
        _toolStrip.SetThrustOffset(_showCentres && _showThrust ? EditorCentres.ThrustLineOffset(centres) : null); // plan 594
        _scene.SetCentres(centres.CentreOfMass, centres.CentreOfThrust, centres.ThrustDirection, _showCentres, _showThrust);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ed.centres-set", ref lap);
        _centreOfLift = PhysicsConfig?.Invoke() is { } physics ? EditorCentreOfLift.Compute(_draft, _catalogue, physics) : null;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ed.centres-lift", ref lap);
        _scene.SetCentreOfLift(_centreOfLift, _showLift);
    }

    // ---- autosave (plan 309) -------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Writes the draft as the building's autosave, <c>autosave-&lt;VAB|SPH&gt;.craft</c> in the active game's Editor folder (the shared <see cref="EditorCraftFiles"/> rule the Unity
    /// editor follows). Nothing is written for an empty draft or with no game. Returns the path, or null.
    /// </summary>
    public string? WriteAutosave()
    {
        if (_draft.Entries.Count == 0 || _editorDirectory() is not { } directory)
            return null;
        try
        {
            var path = EditorCraftFiles.WriteAutosave(_draft, _catalogue, directory, TypedShipName);
            WriteBuildingFile(directory); // plan 1270: the seats chosen and the saved file's identity go with the craft they belong to
            GD.Print($"[Periapsis.Godot] editor autosave {path}");
            return path;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Periapsis.Godot] editor autosave failed: {ex}");
            return null;
        }
    }

    /// <summary>Plan 804: the name the game's last launch was recorded under (the revert record), for an autosave that carries only the placeholder name; null or "" when there is none.</summary>
    public Func<string?>? LastLaunchName { get; set; }

    /// <summary>
    /// Entering the building again: the craft last left or launched is loaded from the autosave, as the Unity editor does on entry. Only an empty draft is replaced (a craft
    /// already on the floor is newer than the file). False when there is no autosave or it does not load.
    /// </summary>
    public bool RestoreAutosave()
    {
        if (_draft.Entries.Count > 0 || _editorDirectory() is not { } directory)
            return false;
        var path = EditorCraftFiles.AutosavePath(directory, _facility);
        if (!File.Exists(path) || !LoadFile(path))
            return false;
        _crew = new EditorCrewAssignment(LiveRoster?.Invoke() ?? EditorCrewAssignment.RosterFromSave(_persistentSave())) { StarsOf = CrewStars }; // the game's roster, not the constructor's default one
        RestoreCrew(EditorCrewFile.Read(directory, _facility)); // plan 1270: the seats chosen before the restart (an ineligible person goes back to the default fill)
        var restored = EditorCraftFiles.RestoredShipName(File.ReadAllText(path), LastLaunchName?.Invoke());
        _topBar.SetShipName(restored); // the craft comes back under its name
        _savedName = null;
        _savedPath = null;
        // Plan 1270: the craft is still the one saved under its name, so a Save writes over that file without asking.
        if (EditorCrewFile.ReadSaved(directory, _facility) is { } saved && string.Equals(saved.Name, restored, StringComparison.Ordinal)
            && _shipsDirectory() is { } ships && IsInside(ships, saved.Path) && File.Exists(saved.Path))
        {
            _savedPath = saved.Path;
            _savedName = saved.Name;
        }
        Note(Txt.Get("#PERI_ed_restored_the_craft_you_left_autosave"));
        return true;
    }

    /// <summary>Plan 1270: the building's file beside the autosave: the crew seats chosen and the file this craft was saved as.</summary>
    private void WriteBuildingFile(string directory) => EditorCrewFile.Write(directory, _facility, CrewManifest, _savedPath, _savedName);

    /// <summary>Return (plan 309): the craft is autosaved, then the host gives the screen back to the hub.</summary>
    public void Return()
    {
        WriteAutosave();
        ReturnRequested?.Invoke();
    }

    /// <summary>
    /// Writes the draft as the game's launch file and asks the host to spawn it, at the building's site. Refused (with the reason in the status line) for an empty
    /// draft or with no game. Returns the launch file's path or null.
    /// </summary>
    public string? Launch()
    {
        if (_draft.Entries.Count == 0)
        {
            Note(Txt.Get("#PERI_ed_nothing_to_launch_the_craft_is_empty"));
            return null;
        }
        // Plan 407: a craft that holds a part the game has not unlocked does not launch; the status line names the parts and the technology each needs.
        if (LaunchRefusal() is { } refusal)
        {
            Note(refusal);
            return null;
        }
        // Plan 832: nobody aboard and no probe core: nothing could control it. A timed note on the status line, no popup.
        if (CrewLaunchRefusal() is { } crewRefusal)
        {
            Note(crewRefusal, MissingPartsNoteSeconds / 3);
            return null;
        }
        // Plan 417: in a career game the buildings' levels limit the craft: parts (this building), mass and size (the pad or runway it launches from). The note lists every limit it is over.
        if (FundsSession?.Invoke() is { } facilitySession
            && facilitySession.LaunchFacilityRefusal(LimitStats(), _facility == EditorFacility.SPH ? CraftFacility.Sph : CraftFacility.Vab, LaunchSite) is { } facilityRefusal)
        {
            Note(facilityRefusal);
            return null;
        }
        // Plan 415: in a career game the craft's cost is charged at launch; short funds refuse it here as in the hub, with the amounts.
        RefreshCost();
        if (FundsSession?.Invoke() is { } fundsSession && fundsSession.LaunchFundsRefusal(_cost) is { } fundsRefusal)
        {
            Note(fundsRefusal);
            return null;
        }
        if (_editorDirectory() is not { } directory)
        {
            Note(Txt.Get("#PERI_ed_nothing_launched_no_game_is_active_s"));
            return null;
        }
        _placement.Cancel();
        try
        {
            Periapsis.Sim.World.ExternalModules.KeepReshapedModuleStates(_draft); // a reshaped part's module state goes into the craft file
            var path = EditorCraftFiles.WriteLaunch(_draft, _catalogue, directory, TypedShipName);
            GD.Print($"[Periapsis.Godot] editor launch file {path}");
            // The launched craft is what the building shows next time (plan 309; the Unity editor copies launch.craft the same way).
            var autosave = EditorCraftFiles.CopyLaunchToAutosave(path, directory, _facility);
            EditorLooseParts.WriteSidecar(_draft, _catalogue, autosave); // plan 2189: the building comes back with its loose parts, as the launch's record keeps them
            _savedState = _draft.CaptureState(); // plan 1736: a launched craft is written (the revert record), so it is not unsaved work
            WriteBuildingFile(directory);
            LaunchRequested?.Invoke(path);
            return path;
        }
        catch (Exception ex)
        {
            Note(Txt.Get("#PERI_ed_launch_failed_x", ex.Message));
            GD.PushWarning($"[Periapsis.Godot] editor launch failed: {ex}");
            return null;
        }
    }

    /// <summary>The Load button (plan 327): the craft picker of the building's own and stock craft. A pick of a craft that would replace unsaved work asks first (plan 1736).</summary>
    public void OpenLoad()
    {
        if (_picker is not null)
            return;
        _placement.Cancel();
        var entries = new List<CraftListEntry>();
        foreach (var entry in _craftList())
        {
            if (entry.Facility == (_facility == EditorFacility.SPH ? CraftFacility.Sph : CraftFacility.Vab))
                entries.Add(entry);
        }
        _picker = new CraftPicker(Txt.Get("#PERI_ed_load_craft"), Txt.Get("#PERI_ed_x_craft_yours_first_then_the_install", _facility == EditorFacility.SPH ? Txt.Get("#PERI_fx_spaceplane_hangar") : Txt.Get("#PERI_ed_assembly_building")), entries);
        _picker.Chosen += entry =>
        {
            ClosePicker();
            LoadAfterAsking(() => LoadFile(entry.Path, null, entry.Source == CraftSource.Game ? entry.Path : null));
        };
        _picker.Cancelled += ClosePicker;
        _modal.AddChild(_picker);
        SetWindowOpen(true);
    }

    private FlagPicker? _flagPicker;

    /// <summary>The craft's flag (plan 350): its own (<c>missionFlag</c>), else the agency flag.</summary>
    public string CraftFlag => FlagLibrary.UrlOrDefault(_draft.MissionFlag ?? FlagLibrary.Agency);

    /// <summary>The flag picker while it is open, or null.</summary>
    public FlagPicker? FlagPickerWindow => _flagPicker;

    /// <summary>Opens the craft's flag picker (what the top bar's flag button does).</summary>
    public void OpenFlagPicker()
    {
        if (_picker is not null || _flagPicker is not null)
            return;
        _placement.Cancel();
        FlagLibrary.EnsureUserFolder();
        FlagLibrary.Rescan();
        _flagPicker = new FlagPicker(Txt.Get("#PERI_ed_craft_flag"), CraftFlag);
        _flagPicker.Chosen += url =>
        {
            CloseFlagPicker();
            SetCraftFlag(url);
        };
        _flagPicker.Cancelled += CloseFlagPicker;
        _modal.AddChild(_flagPicker);
        SetWindowOpen(true);
    }

    private void CloseFlagPicker()
    {
        if (_flagPicker is null)
            return;
        _modal.RemoveChild(_flagPicker);
        _flagPicker.QueueFree();
        _flagPicker = null;
        SetWindowOpen(false);
    }

    /// <summary>Gives the craft a flag: every flag decal in the editor shows it, and Save and Launch write it as <c>missionFlag</c>.</summary>
    public void SetCraftFlag(string url)
    {
        _draft.MissionFlag = FlagLibrary.UrlOrDefault(url);
        _scene.RefreshFlags(_draft, _draft.MissionFlag);
        _topBar.SetFlag(CraftFlag);
        Note(Txt.Get("#PERI_ed_craft_flag_x", FlagLibrary.DisplayName(_draft.MissionFlag)));
    }

    /// <summary>
    /// Plan 1736: every load of another craft (the player's own, a stock craft, any list) runs through here. When the craft in the editor has unsaved work
    /// (<see cref="EditorUnsavedWork.WouldLoseWork"/>) the player is asked first; otherwise the load runs at once.
    /// </summary>
    private void LoadAfterAsking(Action load)
    {
        if (!EditorUnsavedWork.WouldLoseWork(_draft, _savedState))
        {
            load();
            return;
        }
        if (_confirm is not null)
            return;
        _confirm = new ConfirmDialog(Txt.Get("#PERI_ed_discard_unsaved_q"), Txt.Get("#PERI_ed_unsaved_would_be_lost"), Txt.Get("#PERI_ed_discard_and_load"));
        _confirm.Confirmed += () =>
        {
            CloseConfirm();
            load();
        };
        _confirm.Cancelled += CloseConfirm;
        _modal.AddChild(_confirm);
        SetWindowOpen(true);
    }

    private void ClosePicker()
    {
        if (_picker is null)
            return;
        _modal.RemoveChild(_picker);
        _picker.QueueFree();
        _picker = null;
        SetWindowOpen(false);
    }

    private void SetWindowOpen(bool open)
    {
        _scene.Camera.InputEnabled = !open;
        _placement.KeysEnabled = !open;
        _gizmo.Enabled = !open && !ActionGroupsMode;
    }

    // ---- state ---------------------------------------------------------------------------------------------------------------

    /// <summary>Plan 397: the draft is written to the building's autosave this often (seconds) while it has changed, so a crash or a kill mid-edit loses at most this much.</summary>
    public const double AutosaveIntervalSeconds = 30.0;

    private double _autosaveClock;
    private bool _autosaveDirty;
    private readonly EditorChangeWatch _crewWatch = new();

    /// <summary>Plan 397: the periodic autosave's clock, run from <see cref="_Process"/>. True when it wrote the file this call.</summary>
    public bool TickAutosave(double delta)
    {
        _autosaveClock += delta;
        if (_crewWatch.Changed(_crew.Version))
            _autosaveDirty = true; // plan 1270: a crew choice alone is an unsaved change (it is written beside the autosave)
        if (_autosaveClock < AutosaveIntervalSeconds)
            return false;
        _autosaveClock = 0;
        if (!_autosaveDirty)
            return false;
        _autosaveDirty = false;
        return WriteAutosave() is not null;
    }

    /// <summary>
    /// Plan 2132: the part in hand is put into the open KIS inventory window of the craft's part <paramref name="containerId"/> (as KIS's own editor drop does with a
    /// part dragged over its window). A single part only (a branch, a subassembly or the whole craft is not an item); the module may refuse (full, no room), and
    /// then the part stays in hand. On success the container's kept nodes hold the item, the part in hand is gone (a part picked off the craft is deleted, as a
    /// drop on the catalogue deletes it) and the craft is marked changed. True when the click was taken.
    /// </summary>
    public bool DropHandOnInventory(string containerId)
    {
        if (!_placement.Placing || _placement.Hand is not { } hand)
            return false;
        if (_placement.HandPartCount != 1)
        {
            Note("Inventory: only a single part goes into an inventory");
            return true;
        }
        var kept = Periapsis.Sim.World.ExternalModules.EditorPutIntoInventory(containerId, hand, _draft.KeptModulesOf(containerId), out var error);
        if (kept is null)
        {
            Note("Inventory: " + (error ?? "refused"));
            return true;
        }
        _draft.SetKeptModules(containerId, kept);
        _placement.Discard();
        OnDraftChanged();
        Note("Inventory: " + hand.Name + " put in");
        return true;
    }

    private void OnDraftChanged()
    {
        using var whole = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.draft-changed"); // plan 2076: what a changed draft costs each time
        _autosaveDirty = true;
        _partWindows.CloseRemoved(); // plan 2115: a pinned window of a part that left the craft goes with it
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.draft-locked"))
            RefreshLockedCount();
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.draft-cost"))
            RefreshCost();
        UpdateStatus();
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.draft-centres"))
            RefreshCentres();
    }

    private void Note(string text) => Note(text, NoteSeconds);

    private void Note(string text, double seconds)
    {
        _lastNote = text;
        _noteAge = 0;
        _noteSeconds = seconds;
        UpdateStatus();
    }

    // Plan 514: a note (a refused launch, a locked part) is a timed message, not a permanent line.
    private const double NoteSeconds = 6.0;
    private double _noteAge;
    private double _noteSeconds = NoteSeconds;

    /// <summary>Plan 663: how long the notice of parts left out of a loaded craft stays on the status line (seconds): longer than a usual note, it says what the player must fix.</summary>
    private const double MissingPartsNoteSeconds = 30.0;

    /// <summary>The status line: the part in hand, else the last note, with the parts and the dry mass of the craft.</summary>
    public void UpdateStatus()
    {
        if (_topBar is null)
            return;
        using var _ = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.status");
        var parts = 0;
        var mass = 0.0;
        foreach (var e in _draft.Entries)
        {
            var known = _catalogue.TryGet(e.PartName, out var def);
            if (known && Periapsis.Data.Parts.LaunchClampData.HasClamp(def))
                continue; // plan 1513: launch clamps are not counted in the parts or the mass
            parts++;
            mass += e.MassTonnes ?? (known ? def?.MassTonnes ?? 0.0 : 0.0);
        }
        mass += CrewMassTonnes(_draft); // plan 471: dry mass is the craft without propellant, with the people in it
        var massText = mass.ToString("F3", CultureInfo.InvariantCulture);
        var summary = parts == 1
            ? Txt.Get("#PERI_ed_summary_one", massText)
            : Txt.Get("#PERI_ed_summary_parts", parts.ToString(CultureInfo.InvariantCulture), massText);
        if (_lockedCount > 0)
            summary += ", " + Txt.Get("#PERI_ed_summary_locked", _lockedCount.ToString(CultureInfo.InvariantCulture));
        // Plans 415 and 427: a career game shows what the craft costs (dry in the bracket once it holds fuel) and the launch charge when launch clamps or a strategy make it differ; the funds are the career bar's.
        if (_cost is { } cost)
        {
            summary += ", " + Txt.Get("#PERI_ed_summary_cost", cost.Text());
            var session = FundsSession?.Invoke();
            var charge = session?.LaunchChargeOf(cost) ?? cost.LaunchCharge;
            if (System.Math.Abs(charge - cost.Total) > 0.5)
            {
                var note = session?.StrategyChargeNote(Periapsis.Sim.Career.StrategyReasons.VesselRollout, cost.LaunchCharge);
                summary += " (" + Txt.Get("#PERI_ed_summary_launch", charge.ToString("N0", CultureInfo.InvariantCulture)) + (note is null ? "" : ", " + note) + ")";
            }
        }
        var line = ActionGroupsMode ? Txt.Get("#PERI_ed_action_groups_pick_a_group_click_a_p") : _placement.Placing || _placement.FairingBuilding ? _placement.DescribeHand() : _gizmo.Selected is not null ? DescribeGizmo() : _lastNote;
        _topBar.SetStats(summary); // plan 485: the craft's summary is the top left pill; the line of hints stays under the view
        _topBar.SetStatus(line ?? "");
        _topBar.SetLimits(_limits);
    }

    /// <summary>One line on the offset gizmo: the selected part, and the drag in progress with its amount.</summary>
    public string DescribeGizmo()
    {
        if (_gizmo.Selected is not { } id || !_draft.TryGetEntry(id, out var entry))
            return "";
        var ci = CultureInfo.InvariantCulture;
        if (_gizmo.Drag is { } drag)
        {
            var axis = "XYZ"[drag.Axis];
            return drag.IsRotate
                ? Txt.Get("#PERI_ed_drag_rotating", entry.PartName, axis.ToString(), drag.Amount.ToString("F0", ci))
                : Txt.Get("#PERI_ed_drag_moving", entry.PartName, (drag.Axis == 2 ? "-" : "") + axis, drag.Amount.ToString("F2", ci));
        }
        return Txt.Get(_draft.HangarTool == EditorHangarTool.Rotate ? "#PERI_ed_selected_drag_ring" : "#PERI_ed_selected_drag_arrow", entry.PartName);
    }

    private string? _outlinedId;
    private int _outlinedVersion = -1;
    private int _outlinedMembers = -1;

    /// <summary>Plan 353: the selected part (the Move or Rotate tool's) and the members of its symmetry set carry the outline; it follows the gizmo's selection and the scene's rebuilds.</summary>
    private void RefreshSelectionOutline()
    {
        // Plan 375: in Action Groups mode the outline is the clicked part set's, kept by the panel.
        if (ActionGroupsMode)
            return;
        var id = _draft.HangarTool == EditorHangarTool.Place ? null : _gizmo.Selected;
        var ids = new List<string>();
        if (id is not null && _draft.TryGetEntry(id, out _))
        {
            foreach (var member in _draft.GetGroupMembers(id))
                ids.Add(member.EntryId);
        }
        if (id == _outlinedId && _scene.Version == _outlinedVersion && ids.Count == _outlinedMembers)
            return;
        _outlinedId = id;
        _outlinedVersion = _scene.Version;
        _outlinedMembers = ids.Count;
        _scene.SetSelection(IndicesOf(ids));
    }

    private int _hoverTick;
    private string? _hoverEntry;
    private bool _hoverFrom3D;

    /// <summary>Plan 375: in Action Groups mode the part under the cursor that has an action lights up (its whole symmetry set), about 15 times a second.</summary>
    private void HoverActionGroupsPart()
    {
        if (++_hoverTick % 4 != 0)
            return;
        string? entry = null;
        if (!_actionGroups.Covers(_placement.Cursor))
        {
            var index = _placement.PartIndexUnderCursor();
            if (index >= 0 && index < _draft.Entries.Count)
            {
                var id = _draft.Entries[index].EntryId;
                if (_draft.IsConnectedToRoot(id) && EditorActionGroups.HasActions(_draft, _catalogue, id))
                    entry = id;
            }
        }
        else if (!_hoverFrom3D)
            return; // the pointer is over a panel: its own rows decide what is lit
        if (entry == _hoverEntry && (entry is not null || !_hoverFrom3D))
            return;
        _hoverEntry = entry;
        _hoverFrom3D = entry is not null;
        _scene.SetHighlight(entry is null ? Array.Empty<int>() : IndicesOf(_draft.GetGroupMembers(entry).Select(m => m.EntryId).ToList()));
    }

    private Vector2 _hoverCursorSeen = new(float.NaN, float.NaN);
    private int _hoverVersionSeen = -1;
    private int _hoverSelectedSeen = -1;
    private int _hoverTickCount;
    private string? _hoverOutlineEntry;

    /// <summary>
    /// Plan 393: the part under the cursor (with nothing in hand and the pointer over the 3D view, not a panel or a window) gets an outline, green on the root part and blue on any other, and so do
    /// the parts of its symmetry set. It is looked for about 20 times a second, and only when the cursor, the drawn craft or the selection changed. The selection's own outline (plan 353) keeps its colour.
    /// </summary>
    private void RefreshHoverOutline()
    {
        var wants = !_placement.Placing && !_gizmo.Dragging && _picker is null && _confirm is null && _flagPicker is null && _placement.KeysEnabled
            && GetViewport().GuiGetHoveredControl() is null;
        if (!wants)
        {
            ClearHoverOutline();
            return;
        }
        var cursor = _placement.Cursor;
        if (cursor == _hoverCursorSeen && _scene.Version == _hoverVersionSeen && _scene.Selected.Count == _hoverSelectedSeen)
            return;
        if (++_hoverTickCount % 3 != 0)
            return;
        _hoverCursorSeen = cursor;
        _hoverVersionSeen = _scene.Version;
        _hoverSelectedSeen = _scene.Selected.Count;
        var index = _placement.PartIndexUnderCursor();
        string? id = index >= 0 && index < _draft.Entries.Count ? _draft.Entries[index].EntryId : null;
        if (id is null)
        {
            // Plan 409: nothing under the cursor. The outline is cleared but the cursor stays seen: forgetting it here made an empty-space cursor look again every third frame (a ray over every mesh).
            if (_hoverOutlineEntry is not null || _scene.Hovered.Count != 0)
            {
                _hoverOutlineEntry = null;
                _scene.SetHoverOutline(Array.Empty<int>(), EditorScene.HoverPartColour);
            }
            return;
        }
        var members = _draft.GetGroupMembers(id);
        var ids = members.Count > 0 ? members.Select(m => m.EntryId).ToList() : new List<string> { id };
        var root = string.Equals(id, _draft.RootEntryId, StringComparison.Ordinal);
        _hoverOutlineEntry = id;
        _scene.SetHoverOutline(IndicesOf(ids), root ? EditorScene.HoverRootColour : EditorScene.HoverPartColour);
    }

    private Vector2 _seeThroughCursorSeen = new(float.NaN, float.NaN);
    private int _seeThroughVersionSeen = -1;
    private int _seeThroughTick;

    /// <summary>
    /// Plan 1719: a fairing or cargo bay under the pointer is drawn see-through, so the parts inside it show and the picks go through to them. The pointer over a fairing
    /// with nothing inside it still shows the shell see-through (the owner's original). It is looked for about 20 times a second and only when the cursor or the drawn craft
    /// changed; with nothing under the pointer (or a window, a panel, a build) the one applied part goes back to its rest and nothing else is done.
    /// </summary>
    private void RefreshSeeThrough()
    {
        var wants = !_gizmo.Dragging && _picker is null && _confirm is null && _flagPicker is null && _placement.KeysEnabled
            && !_placement.FairingBuilding && GetViewport().GuiGetHoveredControl() is null;
        if (!wants)
        {
            if (_scene.SeeThroughIndex >= 0)
                _scene.SetSeeThrough(-1);
            _seeThroughCursorSeen = new Vector2(float.NaN, float.NaN);
            return;
        }
        var cursor = _placement.Cursor;
        if (cursor == _seeThroughCursorSeen && _scene.Version == _seeThroughVersionSeen)
            return;
        if (++_seeThroughTick % 3 != 0)
            return;
        _seeThroughCursorSeen = cursor;
        _seeThroughVersionSeen = _scene.Version;
        var index = _placement.RawTopIndexUnderCursor();
        _scene.SetSeeThrough(index >= 0 && _placement.SeeThroughEligible(index) ? index : -1);
    }

    private void ClearHoverOutline()
    {
        _hoverCursorSeen = new Vector2(float.NaN, float.NaN);
        if (_hoverOutlineEntry is null && _scene.Hovered.Count == 0)
            return;
        _hoverOutlineEntry = null;
        _scene.SetHoverOutline(Array.Empty<int>(), EditorScene.HoverPartColour);
    }

    private PanelContainer? _infoPanel;
    private string? _infoText;
    private string? _infoPart;
    private string? _infoEntry;
    private double _infoSeconds;

    /// <summary>The text of the placed-part info tooltip while it shows, else null (the harness reads it).</summary>
    public string? PartInfoText => _infoPanel is { Visible: true } ? _infoText : null;

    /// <summary>
    /// Plan 554: a part held under the cursor for half a second (nothing in hand, no drag: exactly when the hover outline is on) shows its info lines
    /// (<see cref="PartInfoLines"/>) in a panel beside the cursor, kept inside the window.
    /// </summary>
    private void TickPartInfo(double delta)
    {
        var entry = _hoverOutlineEntry;
        if (entry is null || ActionGroupsMode)
        {
            _infoEntry = null;
            if (_infoPanel is not null)
                _infoPanel.Visible = false;
            return;
        }
        if (!string.Equals(entry, _infoEntry, StringComparison.Ordinal))
        {
            _infoEntry = entry;
            _infoSeconds = 0;
            if (_infoPanel is not null)
                _infoPanel.Visible = false;
            return;
        }
        _infoSeconds += delta;
        if (_infoSeconds < 0.5)
            return;
        var partName = _draft.Entries.Where(e => string.Equals(e.EntryId, entry, StringComparison.Ordinal)).Select(e => e.PartName).FirstOrDefault();
        if (partName is null || LookupPart(partName) is not { } part)
            return;
        if (_infoPanel is null)
        {
            _infoPanel = UiKit.Panel(new Control());
            _infoPanel.AddThemeStyleboxOverride("panel", UiKit.TooltipStyle());
            _infoPanel.Name = "PartInfoTip";
            _infoPanel.MouseFilter = Control.MouseFilterEnum.Ignore;
            _infoPanel.ZIndex = 100;
            _ui.AddChild(_infoPanel);
        }
        // Plan 1471: the same card as a catalogue tile's tooltip; rebuilt only when the part under the cursor changed.
        if (!string.Equals(_infoPart, partName, StringComparison.Ordinal))
        {
            _infoPart = partName;
            var card = PartInfoLines.Card(part, DisplayName(part));
            foreach (var child in _infoPanel.GetChildren())
            {
                _infoPanel.RemoveChild(child);
                child.QueueFree();
            }
            _infoPanel.AddChild(PartInfoCardView.Build(card));
            _infoText = PartInfoCardView.PlainText(card);
            _infoPanel.ResetSize();
        }
        _infoPanel.Visible = true;
        var size = _infoPanel.GetCombinedMinimumSize();
        var screen = GetViewport().GetVisibleRect().Size;
        var at = _placement.Cursor + new Vector2(18, 18);
        at.X = Mathf.Clamp(at.X, 0, Mathf.Max(0, screen.X - size.X));
        at.Y = Mathf.Clamp(at.Y, 0, Mathf.Max(0, screen.Y - size.Y));
        _infoPanel.Position = at;
        _infoPanel.Size = size;
    }

    /// <summary>The entry the hover outline is on now, or null (the harness reads it).</summary>
    public string? HoveredEntry => _hoverOutlineEntry;

    /// <summary>Looks for the part under the cursor now and outlines it (the harness calls it after moving the cursor; the editor does it from its frame).</summary>
    public void RefreshHoverNow()
    {
        _hoverCursorSeen = new Vector2(float.NaN, float.NaN);
        _hoverTickCount = 2;
        RefreshHoverOutline();
    }

    private ContractsWindow? _contracts;
    private double _contractsPoll = 1.0;

    /// <summary>Plan 486: the contracts panel (the same window the flight tracker and the space centre use), or null before it was first opened.</summary>
    public ContractsWindow? ContractsPanel => _contracts;

    /// <summary>Plan 486: shows the contracts panel, or hides it when it is up (the top bar's Contracts button).</summary>
    public void ToggleContracts()
    {
        if (FundsSession?.Invoke() is not { ContractsActive: true } session)
        {
            Note(Txt.Get("#PERI_ed_contracts_are_a_career_rule_this_gam"));
            return;
        }
        if (_contracts is null)
        {
            // Left of the crew window, at the staging column's height: the strip under the top bar (career bar, limits line) stays clear.
            _contracts = new ContractsWindow(session) { AutoRefresh = true, WindowKey = "editor-contracts" };
            // Plan 771: the lines tick for what the craft being built already meets (the place lines wait: it is on the ground).
            _contracts.ObservationSource = () => session.ContractObservationOfDraft(_draft);
            _contracts.SetAnchorsPreset(Control.LayoutPreset.TopRight);
            _contracts.GrowHorizontal = Control.GrowDirection.Begin;
            _contracts.OffsetRight = -UiTheme.Px(UiTheme.Margin * 3f + UiTheme.EditorStagingWidth + UiTheme.EditorCrewWidth);
            _contracts.OffsetLeft = _contracts.OffsetRight - UiTheme.Px(ContractsWindow.Width);
            // Under the strip (career bar and limits line), which reaches over the middle of the screen for about 150 px below the staging column's top.
            _contracts.OffsetTop = UiTheme.Px(UiTheme.EditorStagingTop + 150f);
            _ui.AddChild(_contracts);
        }
        _contracts.Visible = !_contracts.Visible;
        UiKit.SetButtonLook(_topBar.ContractsButton!, _contracts.Visible ? UiKit.ButtonLook.Active : UiKit.ButtonLook.Idle);
        if (_contracts.Visible)
            _contracts.Refresh();
    }

    /// <summary>Plan 1505: the part pictures' per-frame set-up budget while the loading screen is up, ms (the first page's pictures arrive in a few frames).</summary>
    private const double LoadingBudgetMs = 30.0;

    public override void _Process(double delta)
    {
        if (_previews is not null && _previews.BudgetMs > 5.0 && FirstFrameReady)
            _previews.BudgetMs = 5.0;
        if (!Active)
            return;
        TickSubassemblyPreview();
        PollEditorLimits();
        if (_lastNote.Length > 0)
        {
            _noteAge += delta;
            if (_noteAge >= _noteSeconds)
            {
                _lastNote = "";
                UpdateStatus();
            }
        }
        _contractsPoll += delta;
        if (_contractsPoll >= 0.5)
        {
            // Plan 486: the Contracts button exists in a career game; the catalogue's green tiles follow contracts accepted, finished or cancelled.
            _contractsPoll = 0.0;
            if (_topBar.ContractsButton is { } contractsButton)
                contractsButton.Visible = FundsSession?.Invoke() is { ContractsActive: true };
            _cataloguePanel.RefreshContractMarks();
        }
        using var whole = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.editor-process");
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.autosave"))
            TickAutosave(delta);
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.selection-outline"))
            RefreshSelectionOutline();
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.hover-outline"))
        {
            if (ActionGroupsMode)
                HoverActionGroupsPart();
            else
                RefreshHoverOutline();
        }
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.see-through"))
            RefreshSeeThrough();
        TickPartInfo(delta);
        TickServoPreview(delta); // plan 432: a sweep plays, a preview ends when the craft changes
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ed.history-poll"))
            PollHistory();
        if (_gizmo.Dragging)
            UpdateStatus();
        var typing = (_topBar.NameField?.HasFocus() ?? false) || (_cataloguePanel.SearchField?.HasFocus() ?? false);
        _placement.KeysEnabled = !typing && _picker is null;
        if (_placement.Placing || _wasPlacing)
            UpdateStatus();
        _wasPlacing = _placement.Placing;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        // A click in the 3D view takes the keyboard back from a text field.
        if (@event is InputEventMouseButton { Pressed: true })
            GetViewport().GuiReleaseFocus();
        if (@event is not InputEventKey { Pressed: true, Echo: false } key || !_placement.KeysEnabled)
            return;
        // Plan 393: Ctrl+Z undoes, Ctrl+Y and Ctrl+Shift+Z redo (Cmd on a Mac).
        if ((key.CtrlPressed || key.MetaPressed) && !key.AltPressed && (key.Keycode == Key.Z || key.Keycode == Key.Y))
        {
            if (key.Keycode == Key.Y || key.ShiftPressed)
                Redo();
            else
                Undo();
            GetViewport().SetInputAsHandled();
            return;
        }
        var bindings = _bindings();
        if (bindings.Matches("editor.symmetry_cycle_count", key))
            _draft.CycleCount(key.ShiftPressed);
        else if (bindings.Matches("editor.symmetry_toggle_method", key))
            _draft.ToggleMethod();
        else if (bindings.Matches("editor.toggle_surface_snap", key))
            _draft.ToggleSurfaceSnap();
        else if (bindings.Matches("editor.toggle_gizmo_axes", key))
            _draft.ToggleGizmoLocalAxes();
        else
            return;
        _symmetry.Refresh();
        if (_placement.Placing)
            _placement.Hover();
        GetViewport().SetInputAsHandled();
    }
}
