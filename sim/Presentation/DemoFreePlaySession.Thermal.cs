// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Thermal;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>One part's temperature for the HUD, overlay and harness (plan 070 §G).</summary>
/// <param name="ExposedFraction">Windward face area over total face area: how much of the part meets the flow.</param>
/// <param name="AblatorUnits">Ablator left on the part, resource units (plan 118); 0 with none.</param>
/// <param name="AblatorMaxUnits">Ablator the part holds when full, resource units; 0 for a part with no ablator.</param>
public readonly record struct PartThermalReadout(
    string InstanceId,
    string Title,
    double Kelvin,
    double LimitKelvin,
    double ExposedFraction,
    double ExposedArea,
    double AblatorUnits = 0,
    double AblatorMaxUnits = 0,
    double SkinKelvin = 0,
    double SkinLimitKelvin = 0)
{
    /// <summary>True when the part carries ablator (full or spent).</summary>
    public bool HasAblator => AblatorMaxUnits > 0;

    /// <summary>Ablator left as a fraction of full, 0 with none.</summary>
    public double AblatorFraction => AblatorMaxUnits > 0 ? AblatorUnits / AblatorMaxUnits : 0;

    /// <summary>True when the part has a skin temperature of its own (plan 578): <see cref="Kelvin"/> is then the interior.</summary>
    public bool HasSkin => SkinLimitKelvin > 0;

    /// <summary>True when the skin is the node <see cref="Ratio"/> comes from (plan 582).</summary>
    public bool CriticalIsSkin => HasSkin && SkinKelvin / SkinLimitKelvin > (LimitKelvin > 0 ? Kelvin / LimitKelvin : 0);

    /// <summary>The temperature <see cref="Ratio"/> comes from: the skin's or the interior's (plan 582).</summary>
    public double CriticalKelvin => CriticalIsSkin ? SkinKelvin : Kelvin;

    /// <summary>The limit <see cref="Ratio"/> is taken against (plan 582).</summary>
    public double CriticalLimitKelvin => CriticalIsSkin ? SkinLimitKelvin : LimitKelvin;

    /// <summary>Temperature as a fraction of the limit: the hotter of the interior and (when the part has one) the skin.</summary>
    public double Ratio
    {
        get
        {
            var inner = LimitKelvin > 0 ? Kelvin / LimitKelvin : 0;
            return HasSkin ? System.Math.Max(inner, SkinKelvin / SkinLimitKelvin) : inner;
        }
    }
}

/// <summary>Plan 070: per-part heating of the active vessel, overheat destruction and on-rails relaxation.</summary>
public sealed partial class DemoFreePlaySession
{
    private readonly Dictionary<string, PartThermalKeys> _thermalKeysByPartName = new(StringComparer.Ordinal);
    private IReadOnlyList<PartThermalReadout> _thermalReadoutsList = Array.Empty<PartThermalReadout>();
    private (double Time, IReadOnlyList<string> PartIds, string Message)? _lastOverheat;

    /// <summary>Every write of the readouts counts (the step path refills one of two lists, so the list's identity says nothing about whether it changed).</summary>
    private IReadOnlyList<PartThermalReadout> _thermalReadouts
    {
        get => _thermalReadoutsList;
        set
        {
            _thermalReadoutsList = value;
            ThermalReadoutsVersion++;
        }
    }

    /// <summary>Plan 1487: counts the writes of <see cref="ThermalReadouts"/>; a reader that derives something from the readouts redoes it only when this changed.</summary>
    public int ThermalReadoutsVersion { get; private set; }

    /// <summary>Per-part temperatures of the active vessel after the last step, hottest (by ratio) first.</summary>
    public IReadOnlyList<PartThermalReadout> ThermalReadouts => _thermalReadouts;

    /// <summary>The hottest part's temperature over its limit, 0 with no readout.</summary>
    public double HottestThermalRatio => _thermalReadouts.Count > 0 ? _thermalReadouts[0].Ratio : 0;

    /// <summary>The last overheat that destroyed parts: when, which, and the HUD text ("X overheated").</summary>
    public (double Time, IReadOnlyList<string> PartIds, string Message)? LastOverheat => _lastOverheat;

    /// <summary>Wall time of the last thermal step, ms (plan 070 performance row).</summary>
    public double LastThermalMilliseconds { get; private set; }

    /// <summary>The thermal keys of a part (plan 070 §B), cached by part name; fallbacks without a catalogue entry.</summary>
    private PartThermalKeys ThermalKeys(string partName)
    {
        if (_thermalKeysByPartName.TryGetValue(partName, out var keys))
            return keys;
        PartDefinition? def = null;
        _partCatalogueByName?.TryGetValue(partName, out def);
        keys = PartThermal.Read(def!);
        _thermalKeysByPartName[partName] = keys;
        return keys;
    }

    /// <summary>
    /// Test and harness seam: set one part's temperature on the active vessel. Returns false when no
    /// such part exists.
    /// </summary>
    public bool SetPartTemperature(string partInstanceId, double kelvin)
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return false;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { } parts || !parts.Any(p => p.PartInstanceId == partInstanceId))
            return false;
        var map = entry.PartTemperatures is { } existing
            ? new Dictionary<string, double>(existing, StringComparer.Ordinal)
            : new Dictionary<string, double>(StringComparer.Ordinal);
        map[partInstanceId] = kelvin;
        World.SetPartTemperatures(PrimaryVesselIndex, map);
        _thermalWork.SkinMap?.Remove(partInstanceId); // the skin follows the set temperature (plan 578)
        if (entry.PartSkinTemperatures is { } savedSkins && !ReferenceEquals(savedSkins, _thermalWork.SkinMap) && savedSkins.ContainsKey(partInstanceId))
        {
            var without = new Dictionary<string, double>(savedSkins, StringComparer.Ordinal);
            without.Remove(partInstanceId);
            World.SetPartSkinTemperatures(PrimaryVesselIndex, without);
        }
        RefreshThermalReadouts(map, null);
        return true;
    }

    /// <summary>
    /// Ambient temperature at the vessel: the atmosphere's where it has one, else the designed space
    /// value (<see cref="PartThermalModel.SpaceAmbientKelvin"/>).
    /// </summary>
    private static double AmbientKelvin(AtmosphereSource? atmosphere, PhysicsState phys, out double density, out double altitude)
    {
        density = 0;
        altitude = 0;
        if (atmosphere is not { } atm)
            return PartThermalModel.SpaceAmbientKelvin;
        altitude = atm.Altitude(phys.Position.Magnitude);
        var sample = atm.SampleAltitude(altitude);
        density = sample.Density;
        return sample.Temperature is double t && t > 0 && density > 0 ? t : PartThermalModel.SpaceAmbientKelvin;
    }

    /// <summary>
    /// Plan 070 §C/§E: one thermal step for the active vessel after its physics step. Exposure comes
    /// from the drag cubes and occlusion the aero uses, in the same body frame; temperatures live on
    /// the <see cref="World"/> vessel (so staging, part loss and saves carry them). Parts above their
    /// limit are destroyed in one batch.
    /// </summary>
    private void StepThermal(double deltaTime, AtmosphereSource? atmosphere, BodyRecord body)
    {
        _thermalFlowIn = null; // plan 2359 (slice B): the flow of this step's thermal step, if it runs one in air
        if (deltaTime <= 0 || IsCrashed || World.Vessels.Count <= PrimaryVesselIndex || !TryPrimaryPhys(out var phys, out _))
            return;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { Count: > 0 } parts)
            return;

        if (_physicsConfig is { } cfg && _currentWarpRate > cfg.ThermalMaxIntegrationWarp)
        {
            RelaxThermalOnRails(deltaTime, atmosphere);
            return;
        }

        var start = System.Diagnostics.Stopwatch.GetTimestamp();

        // Plan 500: every array of the step lives in the session's workspace and is reused; a steady step makes none.
        var ws = _thermalWork;
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        var snap = BuildThermalSnapshot(entry, parts, phys, atmosphere, body, ws);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("th.snapshot", ref lap);
        var n = parts.Count;
        var ambient = snap.Ambient;
        var flow = snap.Flow;
        var index = snap.Index;
        var inventory = snap.Inventory;
        var ablatorTankIndex = snap.AblatorTankIndex;
        var bodyParts = snap.BodyParts;
        var occlusion = snap.Occlusion;
        var velocityBody = snap.VelocityBody;

        Array.Copy(ws.Temps, ws.Next, n);
        Array.Clear(ws.AblatorWork, 0, n);
        Array.Clear(ws.Lost, 0, n);
        PartThermalModel.StepInPlace(ws.Inputs, snap.Links, flow, deltaTime, ws.Next, ws.AblatorWork, ws.Lost, ws.Over, ws.Skin);
        var next = ws.Next;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("th.model", ref lap);

        // The stored temperatures are one dictionary the session keeps and rewrites in place while the part list's lineage holds
        // (a servo's move or a burn's mass refresh); a new list, or anything else that replaced the dictionary, makes a new one.
        Dictionary<string, double> map;
        if (snap.TempsReused)
        {
            map = ws.Map!;
            for (var i = 0; i < n; i++)
                map[parts[i].PartInstanceId] = next[i];
        }
        else
        {
            map = new Dictionary<string, double>(n, StringComparer.Ordinal);
            for (var i = 0; i < n; i++)
                map[parts[i].PartInstanceId] = next[i];
            World.SetPartTemperatures(PrimaryVesselIndex, map);
        }
        ws.Map = map;
        var skinMap = ws.SkinMap;
        if (!snap.TempsReused || skinMap is null)
            skinMap = ws.SkinMap = new Dictionary<string, double>(n, StringComparer.Ordinal);
        for (var i = 0; i < n; i++)
            skinMap[parts[i].PartInstanceId] = ws.Skin[i];
        if (!ReferenceEquals(World.Vessels[PrimaryVesselIndex].PartSkinTemperatures, skinMap))
            World.SetPartSkinTemperatures(PrimaryVesselIndex, skinMap); // plan 579: saved as each PART's tempExt
        ws.TempsRoot = PartListLineage.RootOf(parts);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("th.map", ref lap);
        DrainAblator(inventory, ablatorTankIndex, ws.Lost);
        StepCanopies(parts, bodyParts, occlusion, velocityBody, ws.Temps, index, flow, ambient, deltaTime);
        (ws.Temps, ws.Next) = (ws.Next, ws.Temps);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("th.ablator-canopies", ref lap);
        RefreshThermalReadoutsStep(ws, parts);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("th.readouts", ref lap);
        LastThermalMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        if (ws.Over.Count > 0)
        {
            var ids = new List<string>(ws.Over.Count);
            for (var k = 0; k < ws.Over.Count; k++)
                ids.Add(parts[ws.Over[k]].PartInstanceId);
            ApplyOverheat(ids, body);
        }
        ApplyLoopOverheat(body);
    }

    /// <summary>Plan 1440: parts whose heat loop stayed above their limit are destroyed by the same rule as a part above its own temperature limit.</summary>
    private void ApplyLoopOverheat(BodyRecord body)
    {
        if (_loopOverheated is not { Count: > 0 } burnt)
            return;
        if (Cheats.NoHeating)
        {
            burnt.Clear(); // plan 1679
            return;
        }
        var ids = new List<string>(burnt.Count);
        if (World.Vessels[PrimaryVesselIndex].AssemblyParts is { } now)
            foreach (var id in burnt)
                if (now.Any(p => string.Equals(p.PartInstanceId, id, StringComparison.Ordinal)))
                    ids.Add(id);
        burnt.Clear();
        foreach (var id in ids)
            _heatSimulation.State.Remove(Periapsis.Data.Parts.Modules.HeatLoops.HeatSimulation.StateKey(id, "overheatSeconds"));
        if (ids.Count > 0)
            ApplyOverheat(ids, body);
    }

    /// <summary>Everything one thermal step reads, built from the current state (plan 129 split it out so the budget can be read). The arrays are the workspace's, valid until the next build into it.</summary>
    private readonly record struct ThermalSnapshot(
        double Ambient, double Density, double Speed, double Mach, ThermalFlow Flow,
        PartThermalInput[] Inputs, double[] Temps, Dictionary<string, int> Index, List<ThermalLink> Links,
        ResourceInventory? Inventory, int[] AblatorTankIndex,
        IReadOnlyList<CraftAssemblyPart>? BodyParts, VesselDragOcclusion? Occlusion, Vec3 VelocityBody,
        bool TempsReused);

    /// <summary>
    /// Plan 2359 (slice B): the flow of the primary vessel's last thermal step in air, as the heating mods read it (<see cref="ExternalVesselState.ThermalFlowIn"/>);
    /// null in vacuum and on a step that ran no thermal step.
    /// </summary>
    private ExternalThermalFlowIn? _thermalFlowIn;

    /// <summary>
    /// Plan 500: the buffers of the thermal step, one set per session, sized to the part list. The per-part facts that a list's lineage fixes
    /// (thermal keys, display title, ablator entry) are read once per lineage; the per-step arrays are rewritten each step.
    /// </summary>
    private sealed class ThermalWork
    {
        public object? StaticRoot;
        public object? CatalogueRef;
        public object? AblatorsRef;
        public object? LocalizationRef;
        public PartThermalKeys[] Keys = Array.Empty<PartThermalKeys>();
        public string[] Titles = Array.Empty<string>();
        public bool[] HasAblator = Array.Empty<bool>();
        public Data.Parts.AblatorEntry[] Ablators = Array.Empty<Data.Parts.AblatorEntry>();
        /// <summary>The exposure a part last had, for a step in which it has no cube (what the readout carried over).</summary>
        public double[] LastFraction = Array.Empty<double>();
        public double[] LastArea = Array.Empty<double>();

        public PartThermalInput[] Inputs = Array.Empty<PartThermalInput>();
        public double[] Temps = Array.Empty<double>();
        public double[] Next = Array.Empty<double>();
        public double[] AblatorWork = Array.Empty<double>();
        public double[] Lost = Array.Empty<double>();
        public double[] Exposed = Array.Empty<double>();
        public double[] Total = Array.Empty<double>();
        public bool[] Has = Array.Empty<bool>();
        public int[] AblatorTank = Array.Empty<int>();
        public readonly List<int> Over = new();
        /// <summary>Plan 578: each two-node part's skin temperature (updated in place by the step) and the same by part id, which seeds the
        /// array again when the part list changes. Session only: a loaded game starts every skin at its part's stored temperature.</summary>
        public double[] Skin = Array.Empty<double>();
        public Dictionary<string, double>? SkinMap;
        /// <summary>Plan 572: the conduction links with the shielded-status factor applied, rewritten each step a shielded set exists.</summary>
        public readonly List<ThermalLink> ScaledLinks = new();

        /// <summary>The list lineage <see cref="Temps"/> and <see cref="Map"/> are the temperatures of, and the dictionary the world holds them in.</summary>
        public object? TempsRoot;
        public Dictionary<string, double>? Map;

        public readonly List<PartThermalReadout>[] Lists = { new(), new() };
        public int Flip;

        /// <summary>The occlusion with the deploy cubes laid over it, and what it was made from.</summary>
        public VesselDragOcclusion? OcclusionBase;
        public IReadOnlyDictionary<string, DragCube>? OcclusionCubes;
        public VesselDragOcclusion? OcclusionWith;

        /// <summary>Plan 576: the windward silhouette areas, the wake shares (1 = in the open), and what the shares were computed for.</summary>
        public double[] Windward = Array.Empty<double>();
        public double[] Shadow = Array.Empty<double>();
        public object? ShadowParts;
        public Vec3 ShadowDirection;
    }

    private ThermalWork _thermalWork = new();

    private static readonly Comparison<PartThermalReadout> ReadoutHottestFirst = static (a, b) => b.Ratio.CompareTo(a.Ratio);

    /// <summary>Sizes the workspace to <paramref name="parts"/> and reads the per-lineage facts again when the lineage, or what they read, changed.</summary>
    private void ThermalPrepare(ThermalWork ws, IReadOnlyList<CraftAssemblyPart> parts)
    {
        var n = parts.Count;
        var root = PartListLineage.RootOf(parts);
        if (ws.Keys.Length != n)
        {
            ws.Keys = new PartThermalKeys[n];
            ws.Titles = new string[n];
            ws.HasAblator = new bool[n];
            ws.Ablators = new Data.Parts.AblatorEntry[n];
            ws.LastFraction = new double[n];
            ws.LastArea = new double[n];
            ws.Inputs = new PartThermalInput[n];
            ws.Temps = new double[n];
            ws.Next = new double[n];
            ws.Skin = new double[n];
            ws.AblatorWork = new double[n];
            ws.Lost = new double[n];
            ws.Exposed = new double[n];
            ws.Total = new double[n];
            ws.Has = new bool[n];
            ws.Windward = new double[n];
            ws.Shadow = new double[n];
            ws.ShadowParts = null;
            ws.AblatorTank = new int[n];
            ws.StaticRoot = null;
            ws.TempsRoot = null;
        }
        if (ReferenceEquals(ws.StaticRoot, root) && ReferenceEquals(ws.CatalogueRef, _partCatalogueByName)
            && ReferenceEquals(ws.AblatorsRef, _ablatorsByPartName) && ReferenceEquals(ws.LocalizationRef, Localization))
            return;

        // What a readout carried for a part with no cube, by id, from the readouts the last step left (parts that stayed keep it).
        var rootChanged = !ReferenceEquals(ws.StaticRoot, root);
        var previous = rootChanged && _thermalReadouts.Count > 0
            ? _thermalReadouts.ToDictionary(r => r.InstanceId, StringComparer.Ordinal)
            : null;
        for (var i = 0; i < n; i++)
        {
            var p = parts[i];
            ws.Keys[i] = ThermalKeys(p.PartName);
            var title = p.PartName;
            if (_partCatalogueByName is not null && _partCatalogueByName.TryGetValue(p.PartName, out var def))
                title = PartNameResolver.ResolveDisplayName(def, Localization);
            ws.Titles[i] = title;
            ws.HasAblator[i] = false;
            ws.Ablators[i] = default;
            if (_ablatorsByPartName is not null && _ablatorsByPartName.TryGetValue(p.PartName, out var ablator))
            {
                ws.HasAblator[i] = true;
                ws.Ablators[i] = ablator;
            }
            if (rootChanged && previous is not null && previous.TryGetValue(p.PartInstanceId, out var old))
            {
                ws.LastArea[i] = old.ExposedArea;
                ws.LastFraction[i] = old.ExposedFraction;
            }
            else if (rootChanged)
            {
                ws.LastArea[i] = 0;
                ws.LastFraction[i] = 0;
            }
        }
        ws.StaticRoot = root;
        ws.CatalogueRef = _partCatalogueByName;
        ws.AblatorsRef = _ablatorsByPartName;
        ws.LocalizationRef = Localization;
    }

    private sealed class ThermalStatic
    {
        public Dictionary<string, int> Index = new(StringComparer.Ordinal);
        public List<ThermalLink> Links = new();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, ThermalStatic> ThermalStaticCache = new();

    /// <summary>The part index and the conduction links (each part to its parent) of a part list, cached by the list's identity. Read-only for every caller.</summary>
    private ThermalStatic ThermalListStatic(IReadOnlyList<CraftAssemblyPart> parts)
    {
        var made = ThermalStaticCache.GetOrCreateValue(PartListLineage.RootOf(parts));
        lock (made)
        {
            if (made.Index.Count > 0 || parts.Count == 0)
                return made;
            var index = made.Index;
            for (var i = 0; i < parts.Count; i++)
                index[parts[i].PartInstanceId] = i;
            var links = made.Links;
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i].ParentInstanceId is { } parent && index.TryGetValue(parent, out var j) && j != i)
                    links.Add(new ThermalLink(i, j, PartThermalModel.Conductance(
                        ThermalKeys(parts[i].PartName).Conductivity, ThermalKeys(parts[j].PartName).Conductivity)));
            }
            return made;
        }
    }

    private ConvectionLaw? _convectionLaw;
    private object? _convectionLawConfig;

    /// <summary>Plan 578: <c>Physics.cfg</c>'s convective law (the shipped values when the session has no config), built once per config.</summary>
    private ConvectionLaw ConvectionLawInUse
    {
        get
        {
            if (_convectionLaw is null || !ReferenceEquals(_convectionLawConfig, _physicsConfig))
            {
                _convectionLaw = _physicsConfig is { } cfg ? ConvectionLaw.FromConfig(cfg) : new ConvectionLaw();
                _convectionLawConfig = _physicsConfig;
            }
            return _convectionLaw;
        }
    }

    private ThermalSnapshot BuildThermalSnapshot(Periapsis.Sim.World.WorldVessel entry, IReadOnlyList<CraftAssemblyPart> parts,
        PhysicsState phys, AtmosphereSource? atmosphere, BodyRecord body, ThermalWork ws)
    {
        var lapT = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        ThermalPrepare(ws, parts);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ts.prepare", ref lapT);
        var n = parts.Count;
        _thermalFlowIn = null; // plan 2359 (slice B): set below only in air
        // The flow, in the frame the atmosphere co-rotates with (plan 021a).
        var ambient = AmbientKelvin(atmosphere, phys, out var density, out var altitude);
        var vAtm = phys.Velocity - BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod);
        var speed = vAtm.Magnitude;
        var flow = ThermalFlow.Vacuum(ambient);
        var machNumber = 0.0;
        if (atmosphere is { } atm && density > 0 && speed > 0)
        {
            var mach = machNumber = PhysicsIntegrator.ComputeMach(atm, altitude, speed);
            var scalar = _physicsConfig?.MachTemperatureScalar ?? 21.0;
            var exponent = _physicsConfig?.MachTemperatureVelocityExponent ?? 0.75;
            var law = ConvectionLawInUse;
            flow = new ThermalFlow(ambient,
                PartThermalModel.RecoveryTemperature(ambient, speed, mach, scalar, exponent,
                    _physicsConfig?.MachTempLerpStartMach ?? PartThermalModel.MachBandLow,
                    _physicsConfig?.MachTempLerpEndMach ?? PartThermalModel.MachBandHigh,
                    _physicsConfig?.MachTempLerpExponent ?? 1.0),
                law.Coefficient(density, speed, mach) * ReentryHeatScale, density, speed, mach, law);
            // Plan 2359 (slice B): the flow our model uses, as the heating mods read it this step (the provider's flight integrator, ThermalFlowIn).
            _thermalFlowIn = new ExternalThermalFlowIn(ambient, flow.RecoveryKelvin, flow.ConvectiveCoefficient, density, speed, mach,
                PrimaryAmbientPressureAtm * 101.325, 0.5 * density * speed * speed / 1000.0);
        }
        // Plan 2359 (slice B): a mod's change to the flow (its hook edited the shock temperature or the coefficient in the provider's step) replaces ours
        // here; one physics tick late, as the host steps after the sim. In air only; in vacuum there is no flow to change.
        if (flow.ConvectiveCoefficient > 0 && ExternalModules.Provider is { } heatingProvider)
            flow = Periapsis.Sim.Thermal.ModHeatFlow.Apply(flow, heatingProvider.ThermalFlowOverride(ExternalVesselKey(PrimaryVesselIndex)));

        // Exposure: the same cubes, occlusion and body frame VesselAeroSampler.Sample is fed (StepPowered).
        Array.Clear(ws.Has, 0, n);
        IReadOnlyList<CraftAssemblyPart>? bodyParts = null;
        VesselDragOcclusion? occlusion = null;
        var velocityBody = Vec3.Zero;
        var shadowOn = false;
        if (_dragCubesByPartName is not null)
        {
            bodyParts = ToBodyFrameAboutCom(parts, MassOf(parts).Com);
            occlusion = ReferenceEquals(_dragOcclusionParts, parts) ? _dragOcclusion
                : _partCatalogueByName is not null
                    ? DragOcclusion.Compute(parts, _partCatalogueByName, _dragCubesByPartName,
                        VesselAeroSampler.DefaultDragCubeLabel, _liftingSurfacesByPartName, entry.SelectedVariants, ServoFractions(entry, ServoParts))
                    : null;
            if (occlusion is not null)
            {
                occlusion = ApplyEnclosures(occlusion, entry);
                // Plan 493: the heat area follows the same deploy cubes the drag flies (an inflated shield's A cube, an open bay,
                // extended gear), not the folded cube every part was heated by before.
                if (DeployCubeOverrides(PrimaryVesselIndex, parts, null) is { } deployCubes)
                {
                    // Plan 500: the copy is made again only when the occlusion or the cubes are other objects than last step's.
                    if (!ReferenceEquals(ws.OcclusionBase, occlusion) || !ReferenceEquals(ws.OcclusionCubes, deployCubes) || ws.OcclusionWith is null)
                    {
                        ws.OcclusionBase = occlusion;
                        ws.OcclusionCubes = deployCubes;
                        ws.OcclusionWith = occlusion with { CubeOverrides = deployCubes };
                    }
                    occlusion = ws.OcclusionWith;
                }
            }
            velocityBody = EffectiveAttitude.Inverse.Rotate(vAtm);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ts.occlusion", ref lapT);
            VesselAeroSampler.SampleExposureInto(Quat.Identity, velocityBody, bodyParts, _dragCubesByPartName,
                VesselAeroSampler.DefaultDragCubeLabel, occlusion, ws.Exposed, ws.Total, ws.Has, ws.Windward);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ts.exposure", ref lapT);
            // Plan 576: the parts in the wake of a wider part ahead of them (the shield behind a stack's nose, along the flow) are not
            // hit by it. The shares depend on the part list and the flow direction alone: recomputed when either changed by over a degree.
            if (speed > 0 && flow.ConvectiveCoefficient > 0)
            {
                shadowOn = true;
                var dirNow = velocityBody.Normalized;
                if (!ReferenceEquals(ws.ShadowParts, bodyParts) || Vec3.Dot(dirNow, ws.ShadowDirection) < 0.99985)
                {
                    WakeShadow.Compute(bodyParts, dirNow, ws.Windward, ws.Has, ws.Shadow);
                    ws.ShadowParts = bodyParts;
                    ws.ShadowDirection = dirNow;
                }
                var chuteStatesForLeak = entry.ParachuteStates;
                for (var k = 0; k < n; k++)
                {
                    if (!ws.Has[k])
                        continue;
                    // A part with no exposed area before the shadow (closed bay or fairing) stays shielded; one the flow could reach but a
                    // wake covers keeps a small share of its area (plan 578).
                    var open = ws.Exposed[k] > 1e-12;
                    ws.Exposed[k] *= ws.Shadow[k];
                    if (open && ws.Shadow[k] < 1.0)
                    {
                        // Plan 621: the fitted absolute leak is the packed chute's alone; any other part in a wake keeps a small share of its
                        // own silhouette (a tiny reaction wheel above a shielded pod got the whole 0.13 m2 and glowed).
                        var isChute = chuteStatesForLeak is { Count: > 0 } && chuteStatesForLeak.ContainsKey(parts[k].PartInstanceId);
                        var leak = isChute ? System.Math.Min(WakeShadow.LeakAreaSquareMetres, ws.Windward[k])
                            : System.Math.Min(WakeShadow.LeakAreaSquareMetres, WakeShadow.OtherLeakShare * ws.Windward[k]);
                        ws.Exposed[k] += leak * (1.0 - ws.Shadow[k]);
                    }
                }
            }
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ts.wake", ref lapT);
        var stored = entry.PartTemperatures;
        var inventory = entry.Inventory as ResourceInventory;
        var ablatorTankIndex = ws.AblatorTank;
        var inputs = ws.Inputs;
        var temps = ws.Temps;
        // The temperatures the last step left are this list's, in the dictionary the world still holds: no lookup per part.
        var root = PartListLineage.RootOf(parts);
        var tempsReused = stored is not null && ReferenceEquals(stored, ws.Map) && ReferenceEquals(ws.TempsRoot, root);
        // Plan 401: the index and the conduction links depend on the part list alone; built once per list.
        var listStatic = ThermalListStatic(parts);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ts.list-static", ref lapT);
        var index = listStatic.Index;
        // Plan 578: a chute with its canopy open has the canopy (its own temperature, StepCanopies) in the flow; the packed part behind it is
        // not hit by it. With the skin model a part left exposed at re-entry speed would reach its limit in a fraction of a second, before
        // the canopy (which has the heat capacity of its cloth) burned.
        if (entry.ParachuteStates is { Count: > 0 } chuteStates && ws.Has.Length >= n)
        {
            foreach (var kv in chuteStates)
                if (kv.Value.IsOpen && index.TryGetValue(kv.Key, out var ck) && ws.Has[ck])
                    ws.Exposed[ck] = 0;
        }
        var anyBurning = _burningEnginePartIds.Count > 0;
        for (var i = 0; i < n; i++)
        {
            var p = parts[i];
            var keys = ws.Keys[i];
            var exposed = ws.Has[i] ? ws.Exposed[i] : 0.0;
            var total = ws.Has[i] ? ws.Total[i] : FallbackRadiatingArea;
            var heat = anyBurning && _burningEnginePartIds.Contains(p.PartInstanceId)
                ? PartThermalModel.EngineHeat(keys.HeatProduction, _controls.Throttle)
                : 0;
            if (_moduleHeatWatts is { } moduleHeat && moduleHeat.TryGetValue(p.PartInstanceId, out var moduleWatts))
                heat += moduleWatts; // plan 1445: a discharging capacitor's own heat
            if (_externalHeatWatts is { } externalHeat && externalHeat.TryGetValue(p.PartInstanceId, out var externalWatts))
                heat += externalWatts; // plan 1614: a mod DLL's AddThermalFlux
            ablatorTankIndex[i] = -1;
            double ablatorKg = 0;
            AblatorSpec? ablatorSpec = null;
            double ablatorMaxKg = 0;
            if (ws.HasAblator[i] && inventory is not null)
            {
                var ablator = ws.Ablators[i];
                ablatorTankIndex[i] = AblatorTankIndex(inventory, p.PartInstanceId, ablator.ResourceName);
                if (ablatorTankIndex[i] >= 0)
                {
                    var at = inventory.Tanks[ablatorTankIndex[i]];
                    ablatorKg = AblatorKg(at, at.Amount);
                    ablatorMaxKg = AblatorKg(at, at.MaxAmount);
                    ablatorSpec = new AblatorSpec(ablator.LossExp, ablator.LossConst,
                        ablator.PyrolysisLossFactor * 1000.0, ablator.ReentryConductivity, ablator.AblationTempThresh);
                }
            }
            var totalArea = total > 0 ? total : FallbackRadiatingArea;
            // Plan 578: every part but a shield (which ablates, and keeps its one lumped temperature) has a skin and an interior. Plan 890: a part that ablates
            // and also states a skin limit (the KV capsules) has both, and its ablator spends against the skin.
            var twoNode = keys.InternalLimitKelvin > 0 && (!ws.HasAblator[i] || keys.SkinLimitKelvin > 0);
            var law = ConvectionLawInUse;
            inputs[i] = twoNode
                ? new PartThermalInput(p.PartInstanceId,
                    PartThermalModel.HeatCapacity(p.MassKg ?? FallbackPartMassKg, keys.ThermalMassModifier),
                    keys.InternalLimitKelvin, keys.Emissivity, exposed, totalArea, heat,
                    ablatorKg, ablatorSpec, ablatorMaxKg,
                    SkinCapacity: PartThermalModel.SkinCapacity(totalArea), SkinLimitKelvin: keys.SkinLimitKelvin,
                    SkinConductance: law.SkinInternalConductance(keys.Conductivity, keys.SkinInternalConductionMult, totalArea),
                    WetShare: shadowOn && ws.Has[i] ? ws.Shadow[i] : 1.0)
                : new PartThermalInput(p.PartInstanceId,
                    PartThermalModel.HeatCapacity(p.MassKg ?? FallbackPartMassKg, keys.ThermalMassModifier),
                    keys.LimitKelvin, keys.Emissivity, exposed, totalArea, heat,
                    ablatorKg, ablatorSpec, ablatorMaxKg,
                    WetShare: shadowOn && ws.Has[i] ? ws.Shadow[i] : 1.0);
            if (!tempsReused)
                temps[i] = stored is not null && stored.TryGetValue(p.PartInstanceId, out var t) ? t : ambient;
        }
        if (!tempsReused)
        {
            // Plan 579: the skin comes from the vessel's stored skin temperatures (kept up to date by every step, split with the parts on a
            // staging, and saved as each PART's tempExt); a part with none (an old save, a seam that set a temperature, a new part) starts
            // at its stored temperature.
            var skinMap = entry.PartSkinTemperatures;
            for (var i = 0; i < n; i++)
                ws.Skin[i] = skinMap is not null && skinMap.TryGetValue(parts[i].PartInstanceId, out var sk) ? sk : temps[i];
        }

        var links = listStatic.Links;
        // Plan 572: the same shielded set the drag reads (closed fairings and closed bays, updated as the doors move). A link between a
        // shielded and an unshielded part conducts at Physics.cfg's shieldedConductionFactor; the parts inside a bay then only feel the
        // bay's heat through that small factor. The list is the workspace's and is rewritten in place (no allocation in a steady step).
        if (occlusion?.ShieldedParts is { Count: > 0 } shieldedSet && links.Count > 0)
        {
            var factor = _physicsConfig?.ShieldedConductionFactor ?? 0.01;
            var scaled = ws.ScaledLinks;
            scaled.Clear();
            for (var k = 0; k < links.Count; k++)
            {
                var l = links[k];
                var a = shieldedSet.Contains(parts[l.A].PartInstanceId);
                var b = shieldedSet.Contains(parts[l.B].PartInstanceId);
                scaled.Add(a == b ? l : l with { ConductanceWattsPerKelvin = l.ConductanceWattsPerKelvin * factor });
            }
            links = scaled;
        }

        return new ThermalSnapshot(ambient, density, speed, machNumber, flow, inputs, temps, index, links, inventory,
            ablatorTankIndex, bodyParts, occlusion, velocityBody, tempsReused);
    }

    /// <summary>One conduction link of a part: the partner, and the conductance, W/K.</summary>
    public readonly record struct ThermalLinkReadout(string PartnerInstanceId, string PartnerName, double ConductanceWattsPerKelvin);

    /// <summary>
    /// One part's heat budget at the current state (plan 129): the thermal inputs the next step would use and the flows
    /// they give at the part's current temperature. Read-only. Flows are W into the part (convective and conductive
    /// positive when the part gains heat, radiative positive when it loses it).
    /// </summary>
    public sealed record PartThermalBudget(
        string InstanceId, string PartName, string Title, string? ParentInstanceId,
        double MassKg, double HeatCapacity, double Kelvin, double LimitKelvin, double Emissivity,
        double ExposedArea, double TotalArea,
        double AmbientKelvin, double Density, double Speed, double Mach, double RecoveryKelvin, double ConvectiveCoefficient,
        double ConvectiveWatts, double RadiativeWatts, double ConductiveWatts, double InternalWatts,
        IReadOnlyList<ThermalLinkReadout> Links, double SkinKelvin = 0, double SkinLimitKelvin = 0, double SkinToInteriorWatts = 0);

    /// <summary>
    /// Plan 129: the heat budget of every part of the active vessel whose part name or title contains
    /// <paramref name="partNameFragment"/> (case-insensitive). Empty with no match or no vessel. No behaviour change.
    /// </summary>
    public IReadOnlyList<PartThermalBudget> ThermalBudget(string partNameFragment)
    {
        var result = new List<PartThermalBudget>();
        if (World.Vessels.Count <= PrimaryVesselIndex || !TryPrimaryPhys(out var phys, out var body))
            return result;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { Count: > 0 } parts)
            return result;
        var budgetWork = new ThermalWork { SkinMap = _thermalWork.SkinMap };
        var snap = BuildThermalSnapshot(entry, parts, phys, PrimaryAtmosphere(), body, budgetWork);
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var title = PartTitle(p.PartName);
            if (p.PartName.IndexOf(partNameFragment, StringComparison.OrdinalIgnoreCase) < 0
                && title.IndexOf(partNameFragment, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            var input = snap.Inputs[i];
            var t = snap.Temps[i];
            var skinT = input.SkinCapacity > 0 ? budgetWork.Skin[i] : t;
            var convective = PartThermalModel.ConvectiveWatts(input, snap.Flow, skinT);
            var radiative = input.Emissivity * PartThermalModel.StefanBoltzmann * input.TotalArea
                * (System.Math.Pow(skinT, 4) - System.Math.Pow(snap.Flow.AmbientKelvin, 4));
            var links = new List<ThermalLinkReadout>();
            var conductive = 0.0;
            foreach (var link in snap.Links)
            {
                var other = link.A == i ? link.B : link.B == i ? link.A : -1;
                if (other < 0)
                    continue;
                links.Add(new ThermalLinkReadout(parts[other].PartInstanceId, parts[other].PartName, link.ConductanceWattsPerKelvin));
                conductive += link.ConductanceWattsPerKelvin * (snap.Temps[other] - t);
            }
            result.Add(new PartThermalBudget(p.PartInstanceId, p.PartName, title, p.ParentInstanceId,
                p.MassKg ?? FallbackPartMassKg, input.HeatCapacity, t, input.LimitKelvin, input.Emissivity,
                input.ExposedArea, input.TotalArea,
                snap.Flow.AmbientKelvin, snap.Density, snap.Speed, snap.Mach, snap.Flow.RecoveryKelvin, snap.Flow.ConvectiveCoefficient,
                convective, radiative, conductive, input.HeatWatts, links,
                input.SkinCapacity > 0 ? skinT : 0, input.SkinCapacity > 0 ? input.SkinLimitKelvin : 0,
                input.SkinCapacity > 0 ? input.SkinConductance * (skinT - t) : 0));
        }
        return result;
    }

    // ── Plan 119: parachute canopy heat ──
    // Persistence (plan 119 §5): the canopy temperature is NOT saved. It lives here, per session, and a chute that is open
    // with no entry (a loaded game, a vessel switch, a new session) is seeded again from its part's temperature. Entries
    // for chutes that are no longer open are dropped every step.
    private readonly Dictionary<string, double> _canopyKelvin = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _canopyExposedArea = new(StringComparer.Ordinal);

    /// <summary>The canopy temperature of an open chute on the primary, K; false when it has none (stowed, armed, cut, or not a chute).</summary>
    public bool TryGetCanopyKelvin(string partInstanceId, out double kelvin) =>
        _canopyKelvin.TryGetValue(partInstanceId, out kelvin);

    /// <summary>
    /// Test and harness seam: set an open chute's canopy temperature on the active vessel. False when the chute has no
    /// canopy temperature (it is not open).
    /// </summary>
    public bool SetCanopyTemperature(string partInstanceId, double kelvin)
    {
        if (!_canopyKelvin.ContainsKey(partInstanceId))
            return false;
        _canopyKelvin[partInstanceId] = kelvin;
        RefreshThermalReadouts(World.Vessels[PrimaryVesselIndex].PartTemperatures
            ?? new Dictionary<string, double>(StringComparer.Ordinal), null);
        return true;
    }

    /// <summary>
    /// Plan 119 §2/§3: heat every open canopy on the primary one step, seed the ones that just opened from their part's
    /// temperature, drop the ones that closed, and cut any canopy above its limit through the chute's own cut path
    /// (the part stays, the packed cube returns). The message goes out through <see cref="LastOverheat"/>.
    /// </summary>
    private void StepCanopies(IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyList<CraftAssemblyPart>? bodyParts,
        VesselDragOcclusion? occlusion, Vec3 velocityBody, double[] partTemps, Dictionary<string, int> index,
        ThermalFlow flow, double ambient, double deltaTime)
    {
        var states = World.Vessels[PrimaryVesselIndex].ParachuteStates;
        if (_parachuteDataByPartName is not { Count: > 0 } || _dragCubesByPartName is null || bodyParts is null
            || states is not { Count: > 0 })
        {
            _canopyKelvin.Clear();
            _canopyExposedArea.Clear();
            return;
        }

        // The deployed cube of each open chute, as the drag samples it.
        List<CraftAssemblyPart>? openBody = null;
        Dictionary<string, DragCube>? cubes = null;
        for (var i = 0; i < parts.Count; i++)
        {
            var id = parts[i].PartInstanceId;
            if (!_parachuteDataByPartName.ContainsKey(parts[i].PartName)
                || !states.TryGetValue(id, out var state) || !state.IsOpen
                || !Data.Parts.PartExtentKey.TryGetDragCubes(_dragCubesByPartName, parts[i].PartName, parts[i].B9Key, out var partCubes)
                || DragCubeBlend.ForParachuteState(state, partCubes) is not { } cube)
                continue;
            (openBody ??= new List<CraftAssemblyPart>()).Add(bodyParts[i]);
            (cubes ??= new Dictionary<string, DragCube>(StringComparer.Ordinal))[id] = cube;
        }

        if (openBody is null || cubes is null)
        {
            _canopyKelvin.Clear();
            _canopyExposedArea.Clear();
            return;
        }

        var chuteOcclusion = occlusion is not null
            ? occlusion with { CubeOverrides = cubes }
            : new VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>(), CubeOverrides: cubes);
        var areas = VesselAeroSampler.SampleExposure(Quat.Identity, velocityBody, openBody, _dragCubesByPartName,
            dragOcclusion: chuteOcclusion);

        foreach (var stale in _canopyKelvin.Keys.Where(k => !cubes.ContainsKey(k)).ToList())
        {
            _canopyKelvin.Remove(stale);
            _canopyExposedArea.Remove(stale);
        }

        List<string>? burntIds = null;
        List<string>? burntTitles = null;
        foreach (var part in openBody)
        {
            var id = part.PartInstanceId;
            var module = _parachuteDataByPartName[part.PartName];
            var area = areas.TryGetValue(id, out var a) ? a.ExposedArea : 0.0;
            if (!_canopyKelvin.TryGetValue(id, out var kelvin))
                kelvin = index.TryGetValue(id, out var pi) ? partTemps[pi] : ambient;
            kelvin = CanopyThermalModel.Step(kelvin, area, module, flow, deltaTime);
            _canopyKelvin[id] = kelvin;
            _canopyExposedArea[id] = area;
            if (!Cheats.NoHeating && CanopyThermalModel.IsBurnt(kelvin, module)) // plan 1679
            {
                (burntIds ??= new List<string>()).Add(id);
                (burntTitles ??= new List<string>()).Add(PartTitle(part.PartName));
            }
        }

        if (burntIds is null || burntTitles is null)
            return;
        var next = new Dictionary<string, ParachuteState>(states, StringComparer.Ordinal);
        foreach (var id in burntIds)
        {
            next[id] = states[id].ManualCut();
            _canopyKelvin.Remove(id);
            _canopyExposedArea.Remove(id);
        }
        World.SetParachuteStates(PrimaryVesselIndex, next);
        _lastOverheat = (UniversalTime, burntIds, FormatCanopyBurnMessage(burntTitles));
    }

    /// <summary>"Mk16 canopy burned"; several at once: "A, B canopies burned".</summary>
    public static string FormatCanopyBurnMessage(IReadOnlyList<string> titles) =>
        titles.Count == 1 ? titles[0] + " canopy burned" : string.Join(", ", titles) + " canopies burned";

    private string PartTitle(string partName) =>
        _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(partName, out var def)
            ? PartNameResolver.ResolveDisplayName(def, Localization)
            : partName;

    /// <summary>Tank index of <paramref name="resourceName"/> owned by the part, or -1.</summary>
    private static int AblatorTankIndex(ResourceInventory inventory, string partInstanceId, string resourceName)
    {
        for (var i = 0; i < inventory.Tanks.Count; i++)
        {
            var t = inventory.Tanks[i];
            if (string.Equals(t.OwnerPartInstanceId, partInstanceId, StringComparison.Ordinal)
                && string.Equals(t.Definition.Name, resourceName, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    /// <summary>Kilograms per unit of a tank's resource; an unknown (zero) density counts as 1 kg per unit (plan 118: the stock figure).</summary>
    private static double AblatorKgPerUnit(ResourceTank tank) =>
        tank.Definition.DensityKgPerUnit > 0 ? tank.Definition.DensityKgPerUnit : 1.0;

    private static double AblatorKg(ResourceTank tank, double units) => units * AblatorKgPerUnit(tank);

    /// <summary>
    /// Plan 118 §5: take each part's ablator loss out of its own tank, so vessel mass, the resource panel and the
    /// save follow. The mass the next physics step reads is the inventory's.
    /// </summary>
    private void DrainAblator(ResourceInventory? inventory, int[] tankIndex, double[] lostKg)
    {
        if (inventory is null)
            return;
        List<ResourceTank>? tanks = null;
        for (var i = 0; i < tankIndex.Length; i++)
        {
            if (tankIndex[i] < 0 || lostKg[i] <= 0)
                continue;
            tanks ??= new List<ResourceTank>(inventory.Tanks);
            var tank = tanks[tankIndex[i]];
            tanks[tankIndex[i]] = tank.WithAmount(tank.Amount - lostKg[i] / AblatorKgPerUnit(tank));
        }
        if (tanks is not null)
            World.ReplaceInventory(PrimaryVesselIndex, inventory.WithTanks(tanks));
    }

    /// <summary>Radiating area for a part with no drag cube, m^2. [H]</summary>
    private const double FallbackRadiatingArea = 1.0;

    /// <summary>Mass for a part with no mass in the assembly, kg. [H]</summary>
    private const double FallbackPartMassKg = 100.0;

    /// <summary>
    /// Plan 070 §E: destroy overheated parts through the plan 062 removal path. The message is
    /// formatted first, while the parts can still be named. Every part gone is a total loss.
    /// </summary>
    private void ApplyOverheat(IReadOnlyList<string> ids, BodyRecord body)
    {
        if (Cheats.NoHeating)
            return; // plan 1679: heat never destroys a part (the temperatures still move)
        var message = FormatOverheatMessage(ids);
        var parts = World.Vessels[PrimaryVesselIndex].AssemblyParts;
        if (parts is null || ids.Count >= parts.Count)
        {
            _lastOverheat = (UniversalTime, ids, message);
            IsCrashed = true;
            IsLanded = false;
            return;
        }

        RecordDestruction(PrimaryVesselIndex, null, ids, primary: false); // plan 480
        SyncThrottleToWorld(PrimaryVesselIndex); // plan 677
        var thermalPieces = World.RemoveParts(PrimaryVesselIndex, ids, BuildDryMassByInstanceId());
        ClassifyNewPieces(World.Vessels.Count - thermalPieces); // plan 626
        RecordCrewLoss(World.LastLostCrew);
        if (_flight is { Mode: FlightMode.Physics } fs)
        {
            var newVessel = World.Vessels[PrimaryVesselIndex].Vessel;
            var mass = PrimaryInventory?.TotalMassKg ?? 1.0;
            _flight = FlightSession.FromPhysics(PhysicsState.FromRails(newVessel, body.Mu, mass), fs.Policy, fs.Name)
                .WithAttitude(fs.Attitude ?? _attitude);
        }
        RecomputeThrusterFromActivated();
        _groundClearanceMetres = null;
        _lastOverheat = (UniversalTime, ids, message);
    }

    /// <summary>
    /// Plan 727 test and harness seam: destroys every command part of the controlled craft the way an overheat does (the explosion, the loss of anybody aboard, the
    /// flight-over event). Returns how many parts went.
    /// </summary>
    public int OverheatCommandParts()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
            return 0;
        var entry = World.Vessels[PrimaryVesselIndex];
        var ids = new List<string>();
        foreach (var part in entry.AssemblyParts ?? (IReadOnlyList<CraftAssemblyPart>)Array.Empty<CraftAssemblyPart>())
            if (part.PartName is { } name && _partCatalogueByName.TryGetValue(name, out var def) && CommandModuleData.HasCommandModule(def))
                ids.Add(part.PartInstanceId);
        if (ids.Count == 0)
            return 0;
        ApplyOverheat(ids, FindBody(World, entry.Vessel.DominantBodyId));
        return ids.Count;
    }

    /// <summary>"Mk1 Pod overheated", "2 × Tank, Engine overheated": the impact message's names and truncation.</summary>
    public string FormatOverheatMessage(IReadOnlyList<string> partInstanceIds, int maxParts = 3)
    {
        var entries = partInstanceIds.Select(id => new ImpactDestroyedEntry(id, 0, 0)).ToList();
        return FormatImpactMessage(entries, maxParts) + " overheated";
    }

    /// <summary>
    /// Plan 070 §F: on rails (and above the integration warp cap) temperatures relax analytically
    /// toward ambient and nothing is destroyed; a part above its limit is held just below it.
    /// </summary>
    private void RelaxThermalOnRails(double deltaTime, AtmosphereSource? atmosphere)
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.PartTemperatures is not { Count: > 0 } stored || entry.AssemblyParts is not { } parts)
            return;
        var ambient = TryPrimaryPhys(out var phys, out _)
            ? AmbientKelvin(atmosphere, phys, out _, out _)
            : PartThermalModel.SpaceAmbientKelvin;
        var rate = _physicsConfig?.AnalyticLerpRateSkin ?? 0.003;
        var map = new Dictionary<string, double>(stored.Count, StringComparer.Ordinal);
        foreach (var p in parts)
        {
            if (stored.TryGetValue(p.PartInstanceId, out var t))
                map[p.PartInstanceId] = PartThermalModel.RelaxOnRails(t, ambient, deltaTime, rate, ThermalKeys(p.PartName).LimitKelvin);
        }
        World.SetPartTemperatures(PrimaryVesselIndex, map);
        World.SetPartSkinTemperatures(PrimaryVesselIndex, null); // plan 579: nothing to save, the skin is the interior
        _thermalWork.SkinMap = null; // on rails the part is one temperature again; the skin starts from it (plan 578)
        if (_canopyKelvin.Count > 0 && _parachuteDataByPartName is not null)
        {
            foreach (var p in parts)
            {
                if (_canopyKelvin.TryGetValue(p.PartInstanceId, out var ck)
                    && _parachuteDataByPartName.TryGetValue(p.PartName, out var chute))
                    _canopyKelvin[p.PartInstanceId] = PartThermalModel.RelaxOnRails(ck, ambient, deltaTime, rate, chute.CanopyMaxTempKelvin);
            }
        }
        RefreshThermalReadouts(map, null);
    }

    /// <summary>The atmosphere of the primary's dominant body, or null.</summary>
    /// <summary>
    /// Plan 138: whether the primary is inside its body's atmosphere (density above zero at its radius). Rails or physics
    /// alike; false with no atmosphere data.
    /// </summary>
    private bool PrimaryInsideAtmosphere() =>
        TryPrimaryPhys(out var phys, out _) && PrimaryAtmosphere() is { } atm
        && atm.SampleRadialDistance(phys.Position.Magnitude).Density > 0;

    private AtmosphereSource? PrimaryAtmosphere() =>
        TryPrimaryPhys(out var phys, out _) && _atmospheresByBodyId is { Count: > 0 }
        && _atmospheresByBodyId.TryGetValue(phys.DominantBodyId, out var atm)
            ? atm
            : null;

    private void RefreshThermalReadouts(IReadOnlyDictionary<string, double> map,
        IReadOnlyDictionary<string, (double ExposedArea, double TotalArea)>? exposure)
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { } parts)
        {
            _thermalReadouts = Array.Empty<PartThermalReadout>();
            return;
        }
        var previous = _thermalReadouts.ToDictionary(r => r.InstanceId, StringComparer.Ordinal);
        var inventory = World.Vessels[PrimaryVesselIndex].Inventory as ResourceInventory;
        var list = new List<PartThermalReadout>(parts.Count);
        foreach (var p in parts)
        {
            if (!map.TryGetValue(p.PartInstanceId, out var t))
                continue;
            double fraction = 0, exposedArea = 0;
            if (exposure is not null && exposure.TryGetValue(p.PartInstanceId, out var e))
            {
                exposedArea = e.ExposedArea;
                fraction = e.TotalArea > 0 ? e.ExposedArea / e.TotalArea : 0;
            }
            else if (previous.TryGetValue(p.PartInstanceId, out var old))
            {
                exposedArea = old.ExposedArea;
                fraction = old.ExposedFraction;
            }
            var title = p.PartName;
            if (_partCatalogueByName is not null && _partCatalogueByName.TryGetValue(p.PartName, out var def))
                title = PartNameResolver.ResolveDisplayName(def, Localization);
            double ablatorLeft = 0, ablatorMax = 0;
            if (inventory is not null && _ablatorsByPartName is not null
                && _ablatorsByPartName.TryGetValue(p.PartName, out var ablatorEntry))
            {
                var ti = AblatorTankIndex(inventory, p.PartInstanceId, ablatorEntry.ResourceName);
                if (ti >= 0)
                {
                    ablatorLeft = inventory.Tanks[ti].Amount;
                    ablatorMax = inventory.Tanks[ti].MaxAmount;
                }
            }
            var keysNow = ThermalKeys(p.PartName);
            var twoNodeNow = ablatorMax <= 0 && !(_ablatorsByPartName?.ContainsKey(p.PartName) ?? false) && keysNow.InternalLimitKelvin > 0;
            var skinNow = twoNodeNow && _thermalWork.SkinMap is { } sm && sm.TryGetValue(p.PartInstanceId, out var skinK) ? skinK : t;
            list.Add(new PartThermalReadout(p.PartInstanceId, title, t, twoNodeNow ? keysNow.InternalLimitKelvin : keysNow.LimitKelvin,
                fraction, exposedArea, ablatorLeft, ablatorMax, twoNodeNow ? skinNow : 0, twoNodeNow ? keysNow.SkinLimitKelvin : 0));
        }
        AppendCanopyReadouts(list, parts);
        list.Sort(ReadoutHottestFirst);
        _thermalReadouts = list;
    }

    /// <summary>The last thermal readout of a part of the primary vessel, or null (plan 582).</summary>
    public PartThermalReadout? FindThermalReadout(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex != PrimaryVesselIndex)
            return null;
        foreach (var r in _thermalReadouts)
            if (string.Equals(r.InstanceId, partInstanceId, StringComparison.Ordinal))
                return r;
        return null;
    }

    /// <summary>Plan 119 §4: an open canopy is its own line.</summary>
    private void AppendCanopyReadouts(List<PartThermalReadout> list, IReadOnlyList<CraftAssemblyPart> parts)
    {
        if (_canopyKelvin.Count == 0 || _parachuteDataByPartName is null)
            return;
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (!_canopyKelvin.TryGetValue(p.PartInstanceId, out var ck)
                || !_parachuteDataByPartName.TryGetValue(p.PartName, out var chute))
                continue;
            var area = _canopyExposedArea.TryGetValue(p.PartInstanceId, out var ca) ? ca : 0.0;
            list.Add(new PartThermalReadout(p.PartInstanceId + CanopyThermalModel.ReadoutSuffix,
                PartTitle(p.PartName) + " canopy", ck, chute.CanopyMaxTempKelvin, area > 0 ? 1.0 : 0.0, area));
        }
    }

    /// <summary>
    /// The readouts after a thermal step (plan 500), from the workspace's arrays into one of two lists the workspace alternates between
    /// (a reader holding the last step's list sees it whole). The values are those <see cref="RefreshThermalReadouts"/> gives for the same
    /// step: a part with no cube keeps the exposure its readout last had.
    /// </summary>
    private void RefreshThermalReadoutsStep(ThermalWork ws, IReadOnlyList<CraftAssemblyPart> parts)
    {
        ws.Flip ^= 1;
        var list = ws.Lists[ws.Flip];
        list.Clear();
        var inventory = World.Vessels[PrimaryVesselIndex].Inventory as ResourceInventory;
        for (var i = 0; i < parts.Count; i++)
        {
            double fraction, exposedArea;
            if (ws.Has[i])
            {
                exposedArea = ws.Exposed[i];
                fraction = ws.Total[i] > 0 ? exposedArea / ws.Total[i] : 0;
                ws.LastArea[i] = exposedArea;
                ws.LastFraction[i] = fraction;
            }
            else
            {
                exposedArea = ws.LastArea[i];
                fraction = ws.LastFraction[i];
            }
            double ablatorLeft = 0, ablatorMax = 0;
            var ti = ws.AblatorTank[i];
            if (inventory is not null && ti >= 0)
            {
                ablatorLeft = inventory.Tanks[ti].Amount;
                ablatorMax = inventory.Tanks[ti].MaxAmount;
            }
            var twoNode = ws.Keys[i].InternalLimitKelvin > 0 && (!ws.HasAblator[i] || ws.Keys[i].SkinLimitKelvin > 0);
            list.Add(new PartThermalReadout(parts[i].PartInstanceId, ws.Titles[i], ws.Temps[i],
                twoNode ? ws.Keys[i].InternalLimitKelvin : ws.Keys[i].LimitKelvin, fraction, exposedArea,
                ablatorLeft, ablatorMax, twoNode ? ws.Skin[i] : 0, twoNode ? ws.Keys[i].SkinLimitKelvin : 0));
        }
        AppendCanopyReadouts(list, parts);
        list.Sort(ReadoutHottestFirst);
        _thermalReadouts = list;
    }
}
