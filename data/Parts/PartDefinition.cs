// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Globalization;
using Periapsis.Data.Config;

namespace Periapsis.Data.Parts;

/// <summary>
/// Minimal part definition from a GameData-style <c>PART</c> node (docs/01 §5 / §7).
/// Retains the full node for later; does not expand localization.
/// </summary>
public sealed class PartDefinition
{
    public const string NodeName = "PART";

    public PartDefinition(
        string name,
        double? massTonnes,
        string? title,
        string? category,
        bool[]? attachRules,
        ConfigNode sourceNode)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Part name is required.", nameof(name));
        Name = name.Trim();
        MassTonnes = massTonnes;
        Title = title;
        Category = category;
        AttachRules = attachRules ?? new bool[5];
        AllowRoot = ParseAllowRoot(sourceNode is null ? null : FirstOrNull(sourceNode, "attachRules"));
        _rawNode = sourceNode ?? throw new ArgumentNullException(nameof(sourceNode));
        SourceNode = Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.Adapt(sourceNode); // plan 1395: stock equivalents of registered plugin modules
        ScaleKey = ReadFactor(sourceNode, "scale", 1.0);
        RescaleFactor = ReadFactor(sourceNode, "rescaleFactor", AbsentRescaleFactor);
        TechRequired = FirstOrNull(sourceNode, "TechRequired")?.Trim() is { Length: > 0 } tech ? tech : null;
        Cost = ReadNumber(sourceNode, "cost");
        EntryCost = ReadNumber(sourceNode, "entryCost");
        TechHidden = string.Equals(FirstOrNull(sourceNode, "TechHidden")?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The file's <c>TechHidden = true</c> (plan 410): a part the original keeps out of its part lists (a superseded copy of a part).</summary>
    public bool TechHidden { get; }

    /// <summary>
    /// True when the original never lists the part in the editor (plan 410): <c>TechHidden</c>, or a category of <c>none</c> or <c>-1</c>, or no category at all (the prebuilt flag and the crew figures).
    /// Such a part still resolves by name, so a craft file that names it loads.
    /// </summary>
    public bool HiddenFromCatalogue =>
        TechHidden
        || string.IsNullOrWhiteSpace(Category)
        || string.Equals(Category.Trim(), "none", StringComparison.OrdinalIgnoreCase)
        || Category.Trim() == "-1";

    /// <summary>
    /// The tech node that unlocks this part in a science or career game (<c>TechRequired</c>, plan 407): a node id of <c>TechTree.cfg</c>, <c>Unresearcheable</c> (a part the tree never unlocks) or null
    /// (the 5 prebuilt parts of the install: flag and the EVA figures, which carry none and are always available).
    /// </summary>
    public string? TechRequired { get; }

    /// <summary>The part's <c>cost</c> in funds, or null when the file states none.</summary>
    public double? Cost { get; private set; }

    /// <summary>The funds a career game charges once to unlock the part inside its node (<c>entryCost</c>), or null when the file states none.</summary>
    public double? EntryCost { get; }

    private static double? ReadNumber(ConfigNode node, string key) =>
        FirstOrNull(node, key) is { } text && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : null;

    /// <summary>The value of an absent <c>rescaleFactor</c> key (docs/01 §7.1 "Units of a node position", docs/09 rule 1).</summary>
    public const double AbsentRescaleFactor = 1.25;

    /// <summary>
    /// Config key <c>scale</c> (absent or unparseable → 1). It multiplies attach-node positions but is not
    /// applied to the drawn model (the mesh is already authored in <c>scale</c> units). Plan 093; node rule
    /// <b>[C]</b>, 1,028 of 1,037 craft <c>attN</c> values (docs/01 §7.1 "Units of a node position").
    /// </summary>
    public double ScaleKey { get; }

    /// <summary>
    /// Config key <c>rescaleFactor</c> (absent or unparseable → <see cref="AbsentRescaleFactor"/>, 1.25).
    /// Plan 093; node rule <b>[C]</b> (census above), model rule <b>[P]</b> (see <see cref="ModelScale"/>).
    /// </summary>
    public double RescaleFactor { get; }

    /// <summary>
    /// Factor from a config attach-node position to metres: <see cref="ScaleKey"/> × <see cref="RescaleFactor"/>.
    /// Directions are never scaled. <b>[C]</b> — 1,028 of 1,037 resolved <c>attN</c> values in the install's
    /// craft; the 9 misses are variant-moved <c>bottom</c> nodes (docs/01 §7.1 "Units of a node position").
    /// </summary>
    public double NodeScale => ScaleKey * RescaleFactor;

    /// <summary>
    /// Factor applied to the drawn model: <see cref="RescaleFactor"/> only, not <see cref="ScaleKey"/>.
    /// <b>[P]</b> — one part measured live (the mesh top of a <c>scale = 0.1</c> engine sits at config node ×
    /// <c>scale</c>, and × 1.25 gives the saved node and the 1.25 m diameter) plus the drag-cube rule (docs/09 rule 1).
    /// </summary>
    public double ModelScale => RescaleFactor;

    private static double ReadFactor(ConfigNode node, string key, double absent)
    {
        var vals = node.GetValues(key);
        if (vals.Count > 0
            && double.TryParse(vals[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            && !double.IsNaN(v) && !double.IsInfinity(v))
            return v;
        return absent;
    }

    /// <summary>Required stock key <c>name</c> (part type id, not craft instance id).</summary>
    public string Name { get; }

    /// <summary>Dry mass from config key <c>mass</c> in tonnes (stock config units). Never converted in place — use <see cref="Periapsis.Sim.Units.MassUnits"/> at sim boundaries.</summary>
    public double? MassTonnes { get; private set; }

    /// <summary>Raw <c>title</c> string (may be <c>#autoLOC_…</c>; not expanded).</summary>
    public string? Title { get; }

    /// <summary>Optional <c>category</c> string.</summary>
    public string? Category { get; }

    /// <summary>Attachment rules: 5-element bool array parsed from <c>attachRules</c> config key (docs/01 §9 item 2).
    /// Positions 0–2 correlate with node-kind gating; positions 3–4 have no clear correlation yet.
    /// Missing or malformed <c>attachRules</c> values are treated as <c>false</c> at that position.
    /// </summary>
    public bool[] AttachRules { get; }

    /// <summary>
    /// Plan 1475: whether the part may be the root (first) part of a vessel: the eighth, optional field of <c>attachRules</c>
    /// (stack, srfAttach, allowStack, allowSrfAttach, allowCollision, allowDock, allowRotate, allowRoot). True when the key has
    /// fewer than eight fields (the 565 five-field stock parts). The six stock landing gears write <c>1,1,1,1,1,0,0,0</c>.
    /// Fields six and seven (allowDock, allowRotate) are not read: nothing in the editor depends on them (plan 1475).
    /// </summary>
    public bool AllowRoot { get; }

    /// <summary>Plan 1475: the allowRoot field of a raw <c>attachRules</c> value; true when absent, unreadable or short.</summary>
    public static bool ParseAllowRoot(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            return true;
        var parts = rawValue.Split(',');
        if (parts.Length < 8)
            return true;
        var field = parts[7].Trim();
        return !(field == "0" || string.Equals(field, "False", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Plan 148: directory of the <c>.cfg</c> file this PART node came from; null when parsed from text. Legacy
    /// <c>mesh = x.mu</c> keys are relative to it (docs/03 model-resolution rule). Set by
    /// <see cref="PartCatalogue.FromDirectory"/>.
    /// </summary>
    public string? ConfigDirectory { get; internal set; }

    /// <summary>Plan 1471: where the part comes from, as the player reads it ("Stock", a mod's name from its <c>.version</c> file, or its <c>GameData</c> folder name); null when parsed from text.</summary>
    public string? Origin { get; internal set; }

    /// <summary>Plan 1588: the name of the mod whose model a stock-folder part is drawn with (a patch swapped the model for the mod's: ReStock's boosters on the expansion tanks), null when the model is in a stock folder or the part is not stock.</summary>
    public string? ModelOrigin { get; internal set; }

    /// <summary>
    /// Plan 663: the names of this part's <c>MODULE</c> nodes this build does not implement (a third-party plugin's modules), set by <see cref="PartCatalogue"/> when it is built;
    /// empty for a stock part. The part loads and works without them; <see cref="ModuleSupport"/> says what counts as implemented.
    /// </summary>
    public IReadOnlyList<string> UnsupportedModules { get; internal set; } = Array.Empty<string>();

    /// <summary>Full PART config node (opaque retention). With a B9 switcher (plan 673) its <c>mass</c>, <c>cost</c> and <c>RESOURCE</c> nodes are the switcher's, set for the bound subtypes.</summary>
    public ConfigNode SourceNode { get; private set; }

    // Plan 1395: the config as read, before the registry added stock equivalents; part switch data is applied to this and the equivalents are made again from the result.
    private readonly ConfigNode _rawNode;

    private sealed record B9Base(
        ConfigNode Node, double? Mass, double? Cost, IReadOnlyList<B9SwitchModule> Modules,
        IReadOnlyDictionary<string, B9TankType> TankTypes, HashSet<string> Managed, IReadOnlyList<string> Disabled);

    private B9Base? _b9;

    /// <summary>The part's <c>ModuleB9PartSwitch</c> modules (plan 673), empty when it has none.</summary>
    public IReadOnlyList<B9SwitchModule> B9Modules => _b9?.Modules ?? Array.Empty<B9SwitchModule>();

    /// <summary>The names of every resource a part switcher of this part can hold in some subtype (plan 1390): the switchers' to set, the part's own <c>RESOURCE</c> nodes of those names are replaced.</summary>
    public IReadOnlyCollection<string> B9ManagedResources => _b9?.Managed ?? (IReadOnlyCollection<string>)Array.Empty<string>();

    /// <summary>The model objects the bound B9 subtypes show and hide (plan 673); both empty for a part with no switcher.</summary>
    public B9Resolved? B9State { get; private set; }

    private string? _b9DefaultKey;

    /// <summary>
    /// Plan 679: the extent key suffix (<see cref="PartExtentKey.B9KeyOf"/>) of the objects the bound subtypes hide, or null when they hide what the default subtypes hide (the plain extent
    /// entries then apply). Placed parts carry it as <c>CraftAssemblyPart.B9Key</c>.
    /// </summary>
    public string? B9ExtentKey { get; private set; }

    /// <summary>
    /// Plan 2121: whether a head has to keep this part's model objects by name, because a B9 switcher (a subtype's <c>transform</c> lines, a disable-transform module) or the mount layout
    /// shows or hides some of them. A head that collapses the model into nameless meshes for speed must not do it for such a part, or every subtype is drawn at once.
    /// </summary>
    public bool ShowsObjectsByName =>
        B9HiddenTransforms.Count > 0 || System.Linq.Enumerable.Any(B9Modules, m => System.Linq.Enumerable.Any(m.Subtypes, s => s.Transforms.Count > 0))
        || DynamicNodesData.HiddenObjects(this).Count > 0 || DynamicNodesData.ShownObject(this) is not null;

    /// <summary>The names of the child objects the part's B9 switchers hide in the bound state (plan 673).</summary>
    public IReadOnlyCollection<string> B9HiddenTransforms => B9State?.HiddenTransforms ?? Array.Empty<string>();

    /// <summary>
    /// Plan 673: binds the part's B9 switchers to their default subtypes (called once by <see cref="PartCatalogue"/>, which knows the tank types): <see cref="MassTonnes"/>, <see cref="Cost"/>
    /// and the <c>RESOURCE</c> nodes of <see cref="SourceNode"/> then describe the part as the switcher leaves it. No-op for a part with no switcher.
    /// </summary>
    internal void BindB9(IReadOnlyDictionary<string, B9TankType> tankTypes)
    {
        if (_b9 is not null)
            return;
        var modules = B9PartSwitch.ReadModules(SourceNode);
        var disabled = B9PartSwitch.ReadDisabledTransforms(SourceNode);
        if (modules.Count == 0 && disabled.Count == 0)
            return;
        _b9 = new B9Base(_rawNode, MassTonnes, Cost, modules, tankTypes, B9PartSwitch.ManagedResources(modules, tankTypes), disabled);
        ApplyB9(null);
    }

    private void ApplyB9(IReadOnlyDictionary<string, string>? choices)
    {
        var b = _b9!;
        var resolved = B9PartSwitch.Resolve(b.Modules, b.TankTypes, b.Mass ?? 0.0, b.Cost, choices, b.Disabled);
        B9State = resolved;
        var key = PartExtentKey.B9KeyOf(resolved.HiddenTransforms);
        _b9DefaultKey ??= key; // the first bind is the default subtypes'
        B9ExtentKey = key == _b9DefaultKey ? null : key;
        SourceNode = Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.Adapt(B9PartSwitch.ApplyToNode(b.Node, b.Managed, resolved));
        MassTonnes = b.Mass is null && resolved.MassTonnes <= 0.0 ? null : resolved.MassTonnes;
        Cost = resolved.Cost;
        _variants = null;
        _variantsRead = false;
        _robotics = null;
        _roboticsRead = false;
        _attachmentNodes = null;
    }

    /// <summary>
    /// A copy bound to the subtypes a placed part saved (plan 673: <c>moduleID</c> to <c>currentSubtype</c>, see <see cref="B9PartSwitch.SavedChoices"/>). A part with no switcher, and
    /// choices that change nothing, return this instance.
    /// </summary>
    public PartDefinition WithB9Choices(IReadOnlyDictionary<string, string>? choices)
    {
        if (choices is null || choices.Count == 0)
            return this;
        // Plan 753: the saved node set (a ModuleDynamicNodes choice) binds beside the B9 subtypes.
        var self = this;
        if (choices.TryGetValue(DynamicNodesData.ChoiceKey, out var setText) && DynamicNodesData.ReadPart(this) is { } sets
            && int.TryParse(setText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var setIndex) && sets.Clamp(setIndex) != NodeSetIndex)
        {
            self = (PartDefinition)MemberwiseClone();
            self._boundCache = null;
            self._settingCache = null;
            self.NodeSetIndex = sets.Clamp(setIndex);
            self._attachmentNodes = null;
        }
        return self.WithB9ChoicesOnly(choices);
    }

    // Plan 1390: the definitions this one was bound to, by the choices asked for (a flight step asks for every engine's bound definition every tick, and every cache keyed by a definition
    // needs the same instance back). Per instance: the three clones below start with none.
    private System.Collections.Concurrent.ConcurrentDictionary<string, PartDefinition>? _boundCache;

    private PartDefinition WithB9ChoicesOnly(IReadOnlyDictionary<string, string> choices)
    {
        if (_b9 is null)
            return this;
        var cache = _boundCache ??= new System.Collections.Concurrent.ConcurrentDictionary<string, PartDefinition>(StringComparer.Ordinal);
        var key = string.Join("\u001e", choices.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "\u001f" + p.Value));
        if (cache.TryGetValue(key, out var cached))
            return cached;
        var wanted = B9PartSwitch.Resolve(_b9.Modules, _b9.TankTypes, _b9.Mass ?? 0.0, _b9.Cost, choices, _b9.Disabled).Chosen;
        PartDefinition result;
        if (B9State is { } now && wanted.Count == now.Chosen.Count && wanted.All(p => now.Chosen.TryGetValue(p.Key, out var v) && v == p.Value))
            result = this;
        else
        {
            var copy = (PartDefinition)MemberwiseClone();
            copy._boundCache = null;
            copy._settingCache = null;
            copy.ApplyB9(choices);
            result = copy;
        }
        return cache.GetOrAdd(key, result);
    }

    /// <summary>
    /// A copy bound to the subtypes a placed part keeps in its saved module nodes (plan 678; a flight part's or a draft entry's <c>KeptModules</c>); this instance for a part with no switcher
    /// or nodes that hold no choice.
    /// </summary>
    /// <summary>
    /// Plan 1778: a copy whose dry mass is the one a mod module reports for this placed part (a Procedural Parts tank sized by its shape module weighs what the
    /// module gives it, not the config's mass). This instance when the mass is already that.
    /// </summary>
    public PartDefinition WithModuleMass(double massTonnes)
    {
        if (MassTonnes is double current && Math.Abs(current - massTonnes) < 1e-12)
            return this;
        var copy = (PartDefinition)MemberwiseClone();
        copy._boundCache = null;
        copy._settingCache = null;
        copy.MassTonnes = massTonnes;
        return copy;
    }

    public PartDefinition WithSavedB9(IReadOnlyList<Periapsis.Data.Config.ConfigNode>? keptModules) =>
        (_b9 is null && DynamicNodesData.ReadPart(this) is null ? this : WithB9Choices(B9PartSwitch.ChoicesOf(keptModules))).WithModuleSettings(keptModules);

    /// <summary>
    /// Plan 1776: a copy whose stack nodes sit where the part's kept <c>ATTACHNODE</c> nodes put them (<c>id</c>, <c>pos</c> = x,y,z): a mod's rescale moved
    /// them, and a draft stacks a part on those positions. This instance when the part kept none.
    /// </summary>
    public PartDefinition WithSavedAttachNodes(IReadOnlyList<Periapsis.Data.Config.ConfigNode>? keptModules)
    {
        if (keptModules is null || keptModules.Count == 0)
            return this;
        var saved = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);
        foreach (var node in keptModules)
        {
            if (node.Name != "ATTACHNODE" || node.GetValues("id") is not { Count: > 0 } ids || node.GetValues("pos") is not { Count: > 0 } pos)
                continue;
            var parts = pos[0].Split(',');
            if (parts.Length != 3
                || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
                continue;
            saved["node_stack_" + ids[0].Trim()] = (x, y, z);
        }
        if (saved.Count == 0)
            return this;
        var copy = (PartDefinition)MemberwiseClone();
        copy._boundCache = null;
        copy._settingCache = null;
        var nodes = new List<AttachmentNode>();
        foreach (var n in GetAttachmentNodes())
            nodes.Add(saved.TryGetValue(n.Key, out var p) ? n with { PosX = p.X, PosY = p.Y, PosZ = p.Z } : n);
        copy._attachmentNodes = nodes;
        return copy;
    }

    private System.Collections.Concurrent.ConcurrentDictionary<string, PartDefinition>? _settingCache;

    /// <summary>
    /// Plan 1398: a copy whose engine modules are tuned to the numeric module settings the part saved in <paramref name="keptModules"/> (<see cref="Periapsis.Data.Parts.Modules.ModuleEngineTuning"/>); this
    /// instance when the part saved none. One instance per distinct setting, so every cache keyed by a definition sees the same object back.
    /// </summary>
    public PartDefinition WithModuleSettings(IReadOnlyList<Periapsis.Data.Config.ConfigNode>? keptModules)
    {
        if (keptModules is null || keptModules.Count == 0 || Periapsis.Data.Parts.Modules.ModuleEngineTuning.ReadSettings(SourceNode, keptModules) is not { } settings)
            return this;
        var cache = _settingCache ??= new System.Collections.Concurrent.ConcurrentDictionary<string, PartDefinition>(StringComparer.Ordinal);
        var key = Periapsis.Data.Parts.Modules.ModuleEngineTuning.KeyOf(settings);
        if (cache.TryGetValue(key, out var cached))
            return cached;
        var tuned = Periapsis.Data.Parts.Modules.ModuleEngineTuning.Tune(SourceNode, settings);
        PartDefinition result = this;
        if (!ReferenceEquals(tuned, SourceNode))
        {
            result = (PartDefinition)MemberwiseClone();
            result._boundCache = null;
            result._settingCache = null;
            result.SourceNode = tuned;
        }
        return cache.GetOrAdd(key, result);
    }

    /// <summary>
    /// Plan 753: the index of the <c>ModuleDynamicNodes</c> set this definition is bound to (0, the first set, by default; see <see cref="DynamicNodesData"/>). It decides which of the part's config
    /// <c>NODE</c>s <see cref="GetAttachmentNodes"/> offers and which set's mesh object is drawn. Bind with <see cref="WithB9Choices"/> (the saved choice rides with the B9 choices) or <see cref="WithNodeSet"/>.
    /// </summary>
    public int NodeSetIndex { get; private set; }

    /// <summary>Where each config <c>NODE</c> block's model object stands (plan 753), by node name, or null until <see cref="DynamicNodesData.ResolvePoints"/> read the model.</summary>
    public IReadOnlyDictionary<string, DynamicNodePoint>? DynamicNodePoints { get; private set; }

    /// <summary>Plans 1484 and 1531: the wheel collider numbers read from the part's model (a mapped wheel's radius and travel), or null until a mod's <see cref="Mods.IPeriapsisMod.ResolvePartModels"/> read the model.</summary>
    public WheelModelGeometry? WheelModelGeometry { get; private set; }

    /// <summary>
    /// Plan 2373 C: the direction the engine pushes in the part's own model frame (the mean of its thrust transforms' local -Z, <see cref="EngineThrustAxisData"/>),
    /// or null until the model was read or when the part has none; null means +Y.
    /// </summary>
    public Geometry.Vec3d? EngineThrustAxis { get; private set; }

    /// <summary>Gives the definition its engine's push axis (plan 2373 C; called by <see cref="EngineThrustAxisData.Resolve"/>, or a test).</summary>
    public void SetEngineThrustAxis(Geometry.Vec3d axis) => EngineThrustAxis = axis;

    /// <summary>Gives the definition its wheel's model geometry (plan 1484; called by a mod's <see cref="Mods.IPeriapsisMod.ResolvePartModels"/>).</summary>
    public void SetWheelModelGeometry(WheelModelGeometry geometry) => WheelModelGeometry = geometry;

    /// <summary>Gives the definition the positions of its dynamic nodes (plan 753; called once by <see cref="DynamicNodesData.ResolvePoints"/>).</summary>
    public void SetDynamicNodePoints(IReadOnlyDictionary<string, DynamicNodePoint> points)
    {
        DynamicNodePoints = points;
        _attachmentNodes = null;
    }

    /// <summary>A copy bound to node set <paramref name="index"/> (plan 753); this instance when it is the bound one or the part has no sets.</summary>
    public PartDefinition WithNodeSet(int index)
    {
        if (DynamicNodesData.ReadPart(this) is not { } sets || sets.Clamp(index) == NodeSetIndex)
            return this;
        var copy = (PartDefinition)MemberwiseClone();
        copy._boundCache = null;
        copy._settingCache = null;
        copy.NodeSetIndex = sets.Clamp(index);
        copy._attachmentNodes = null;
        return copy;
    }

    private PartVariantsEntry? _variants;
    private bool _variantsRead;

    /// <summary>The part's <c>ModulePartVariants</c> (plan 209, 380), or null when it has none. Read once and kept.</summary>
    public PartVariantsEntry? Variants
    {
        get
        {
            if (!_variantsRead)
            {
                _variants = PartVariantsData.Parse(SourceNode);
                _variantsRead = true;
            }
            return _variants;
        }
    }

    private Periapsis.Data.Robotics.RoboticPartData? _robotics;
    private bool _roboticsRead;

    /// <summary>The part's robotic modules (plan 432: hinge, piston, rotation servo, rotor, controller), or null when it has none. Read once and kept.</summary>
    public Periapsis.Data.Robotics.RoboticPartData? Robotics
    {
        get
        {
            if (!_roboticsRead)
            {
                _robotics = Periapsis.Data.Robotics.RoboticReader.Read(this);
                _roboticsRead = true;
            }
            return _robotics;
        }
    }

    /// <summary>
    /// The variant this definition is bound to (plan 380): the <c>selectedVariant</c> a craft saved for one placed part, or null for the part's default. It decides
    /// which <c>NODES</c> <see cref="GetAttachmentNodes"/> returns. Bind with <see cref="WithVariant"/>.
    /// </summary>
    public string? VariantName { get; private set; }

    /// <summary>
    /// A copy of this definition bound to the variant a placed part has (plan 380: the one rule every node reader shares). A part with no variants, and a null or
    /// unchanged name, return this instance.
    /// </summary>
    public PartDefinition WithVariant(string? savedName)
    {
        if (Variants is null || string.Equals(savedName, VariantName, StringComparison.Ordinal))
            return this;
        var copy = (PartDefinition)MemberwiseClone();
        copy._boundCache = null;
        copy._settingCache = null;
        copy.VariantName =string.IsNullOrWhiteSpace(savedName) ? null : savedName.Trim();
        copy._attachmentNodes = null; // the bound variant moves nodes of its own
        return copy;
    }

    private IReadOnlyList<AttachmentNode>? _attachmentNodes;

    /// <summary>
    /// Attachment points from <c>node_stack_*</c> / <c>node_attach</c> pairs (docs/01 §7.1), with the bound variant's <c>NODES</c> (the default variant's when none is bound).
    /// Invalid or non-node keys are ignored. Positions are in <b>metres</b>: the config position × <see cref="NodeScale"/>
    /// (plan 093); directions and size class are unchanged.
    /// </summary>
    public IReadOnlyList<AttachmentNode> GetAttachmentNodes() => _attachmentNodes ??= AttachmentNode.ParseAll(this); // plan 468: read once per definition and variant binding (the drag occlusion of a 600-part craft parsed every part's nodes for every contact on every stage press); the list is shared, never edited

    /// <summary>
    /// Try map a <c>PART</c> node. Missing or empty <c>name</c> → <c>false</c> (skip policy for catalogue walks).
    /// </summary>
    public static bool TryParse(ConfigNode node, out PartDefinition? definition)
    {
        definition = null;
        Guard.ThrowIfNull(node);
        if (!string.Equals(node.Name, NodeName, StringComparison.Ordinal))
            return false;

        var names = node.GetValues("name");
        if (names.Count == 0 || string.IsNullOrWhiteSpace(names[0]))
            return false;

        double? mass = null;
        var massVals = node.GetValues("mass");
        if (massVals.Count > 0
            && double.TryParse(massVals[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var m))
            mass = m;

        var title = FirstOrNull(node, "title");
        var category = FirstOrNull(node, "category");
        var attachRules = ParseAttachRules(FirstOrNull(node, "attachRules"));

        definition = new PartDefinition(names[0], mass, title, category, attachRules, node);

        return true;
    }

    /// <summary>Parse a text snippet containing one or more <c>PART</c> nodes; throws if config parse fails.</summary>
    public static PartDefinition Parse(string partText)
    {
        var all = PartCatalogue.FromText(partText);
        if (all.Parts.Count == 0)
            throw new InvalidOperationException("No PART node with a name key found.");
        return all.Parts[0];
    }

    private static string? FirstOrNull(ConfigNode node, string key)
    {
        var v = node.GetValues(key);
        return v.Count > 0 ? v[0] : null;
    }

    /// <summary>
    /// This part's name normalised for joining against <c>CraftAssemblyPart.PartName</c>: dots become
    /// underscores, matching <see cref="PartCatalogue"/>'s key convention and
    /// <c>CraftDocument.GetPartName</c>'s. Any per-part lookup table keyed for runtime use must use
    /// this, not <see cref="Name"/> — a table keyed by the raw name silently matches nothing for
    /// every part whose name contains a dot.
    /// </summary>
    public string JoinKey => Name.Replace('.', '_');

    /// <summary>
    /// Extract drag-cube data from this part's own PART config node (same DRAG_CUBE/cube = ...
    /// nodes that DragCubeSet parses). Returns null when no drag cubes found.
    /// </summary>
    public IReadOnlyList<Data.Parts.DragCube>? TryGetDragCubes()
    {
        const string CubeKey = "cube";
        const string DragCubeNode = "DRAG_CUBE";
        var cubes = new List<Data.Parts.DragCube>();
        foreach (var child in SourceNode.Nodes)
        {
            if (!string.Equals(child.Name, DragCubeNode, StringComparison.Ordinal))
                continue;
            foreach (var pair in child.Pairs)
            {
                if (!string.Equals(pair.Key, CubeKey, StringComparison.Ordinal))
                    continue;
                if (Data.Parts.DragCube.TryParseLine(pair.Value, out var cube, out _))
                    cubes.Add(cube!);
            }
        }
        return cubes.Count > 0 ? cubes : null;
    }

    private static bool[]? ParseAttachRules(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            return null;

        var parts = rawValue.Split(',');
        var result = new bool[5];

        for (int i = 0; i < Math.Min(parts.Length, 5); i++)
        {
            var part = parts[i].Trim();
            if (part == "1" || string.Equals(part, "True", StringComparison.OrdinalIgnoreCase))
                result[i] = true;
            else if (part == "0" || string.Equals(part, "False", StringComparison.OrdinalIgnoreCase))
                result[i] = false;
            // else: leave as default false
        }

        return result;
    }
}
