// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Time;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Thin free-play session for presentation hosts (Unity U2, tests).
/// Default <see cref="Step"/> is rails-only; <see cref="SetControls"/> enables a powered path.
/// Demo content only — no reference-install load (U4). No UnityEngine types.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    public const int DefaultBodyId = 2;
    public const double DefaultAltitudeMetres = 200_000;
    public const double RailsMaxStep = 60.0;
    public const double PhysicsMaxStep = 0.05;
    public const int PrimaryVesselIndex = 0;

    /// <summary>
    /// Synthetic docking gate (plan 023c). Not a stock-claimed figure — Headless's 1000 m / 50 m/s
    /// is a test convenience, too loose for a close-up capture. 20 m and 2 m/s are the session's
    /// own gameplay thresholds.
    /// </summary>
    public const double DockMaxDistanceMetres = 20.0;

    /// <summary>See <see cref="DockMaxDistanceMetres"/>.</summary>
    public const double DockMaxRelSpeedMetresPerSecond = 5.0;

    /// <summary>Offset along body +X when <see cref="SpawnDockingTarget"/> places a hover target.</summary>
    public const double DockingTargetOffsetMetres = 30.0;

    /// <summary>Circular-orbit altitude for the docking-pair fixture (F5 / HUD).</summary>
    public const double OrbitalDockingPairAltitudeMetres = 100_000;

    /// <summary>
    /// Along-track gap between the two copies. Outside <see cref="DockMaxDistanceMetres"/> so
    /// translation still has something to do, close enough to see the other craft.
    /// </summary>
    public const double OrbitalDockingPairSeparationMetres = 40.0;

    /// <summary>
    /// <c>LaunchPadLevel1</c> geodetic pad — now a cross-check against the data-derived position
    /// (036d plan: the site is anchored to the data-derived <c>LaunchPad_spawn</c> marker).
    /// docs/17-ksc-facility-data.md §7.3 [P]: longitude assumes the space-centre frame's +x axis points east.
    /// This constant remains as fallback for sessions that have not visited the hub.
    /// </summary>
    public const double StockPadLatitudeDegrees = -0.096910;

    /// <summary>Pad longitude cross-check (docs/17-ksc-facility-data.md §7.3 [P]) — see <see cref="StockPadLatitudeDegrees"/>.</summary>
    public const double StockPadLongitudeDegrees = -74.557674;

    /// <summary>
    /// Sun elevation at the pad when a new game opens (plan 219): mid-morning, rising. Project-chosen.
    /// </summary>
    public const double NewGameSunElevationDegrees = 30.0;

    /// <summary>
    /// The UT of the first time at or after UT 0 that the sun stands <see cref="NewGameSunElevationDegrees"/> above the
    /// stock pad's horizon and rising.
    /// </summary>
    public static double ComputeNewGameUniversalTime(IReadOnlyList<BodyRecord> bodies, int bodyId)
    {
        var (latitude, longitude) = PadGeodetic(bodies.FirstOrDefault(b => b.Id == bodyId));
        return SiteDaylight.NextUtWithSunElevation(
            bodies, bodyId,
            latitude * System.Math.PI / 180.0,
            longitude * System.Math.PI / 180.0,
            fromUt: 0, NewGameSunElevationDegrees, rising: true);
    }

    /// <summary>
    /// Plan 2332 (slice H): the pad's geodetic place on a body, in degrees: the body's own space centre when its catalogue entry gives one (a planet pack's
    /// <c>SpaceCenter</c>, the realism set's Cape Canaveral on Earth), else the install's stock pad. A null body gets the stock pad.
    /// </summary>
    public static (double LatitudeDegrees, double LongitudeDegrees) PadGeodetic(BodyRecord? body) =>
        body?.SpaceCentre ?? (StockPadLatitudeDegrees, StockPadLongitudeDegrees);

    /// <summary>
    /// Plan 2332 (slice H): a body-fixed point of the stock space centre's site (the runway's places, measured against the stock pad) turned to the body's pad:
    /// the site moves as one piece about the body's centre, so its offsets from the pad are kept. The identity on a body whose pad is the stock one.
    /// </summary>
    public static Vec3 TurnToPad(BodyRecord? body, Vec3 stockSitePoint)
    {
        var (latitude, longitude) = PadGeodetic(body);
        if (latitude == StockPadLatitudeDegrees && longitude == StockPadLongitudeDegrees)
            return stockSitePoint;
        var from = BodyFixedFrame.ToCartesian(StockPadLatitudeDegrees * System.Math.PI / 180.0, StockPadLongitudeDegrees * System.Math.PI / 180.0, 1.0);
        var to = BodyFixedFrame.ToCartesian(latitude * System.Math.PI / 180.0, longitude * System.Math.PI / 180.0, 1.0);
        // Rodrigues' rotation taking the stock pad's direction onto the body's pad direction, about their cross product.
        var axisRaw = Vec3.Cross(from, to);
        var sine = axisRaw.Magnitude;
        var cosine = Vec3.Dot(from, to);
        if (sine < 1e-12)
            throw new ArgumentException("TurnToPad: the body's pad is at the stock pad's antipode; no turn is defined.", nameof(body));
        var axis = axisRaw / sine;
        var angle = System.Math.Atan2(sine, cosine);
        var c = System.Math.Cos(angle);
        var s = System.Math.Sin(angle);
        return stockSitePoint * c + Vec3.Cross(axis, stockSitePoint) * s + axis * (Vec3.Dot(axis, stockSitePoint) * (1.0 - c));
    }

    /// <summary>
    /// Environment variable naming the reference-install root, used only as a fallback when a host
    /// does not pass its own <c>PhysicsConfig</c> to <see cref="Create"/>.
    /// </summary>
    public const string InstallRootEnvironmentVariable = "PERIAPSIS_KSP_INSTALL";

    /// <summary>
    /// Plan 2218: the install root <see cref="FlightSessionBootstrap.Create"/> names for the session it is building, for the
    /// length of that call and only on the calling thread and the tasks it starts. It used to set the environment
    /// variable itself for the call; that is process-wide, so two sessions built at once on different threads (the
    /// test classes run in parallel) read each other's root, or none.
    /// </summary>
    internal static readonly System.Threading.AsyncLocal<string?> InstallRootForCreate = new();

    /// <summary>The install root a session reads its fallbacks from: the one the bootstrap call under way names, else the environment variable.</summary>
    internal static string? InstallRootSetting =>
        InstallRootForCreate.Value ?? System.Environment.GetEnvironmentVariable(InstallRootEnvironmentVariable);

    /// <summary>
    /// Height of the launch pad's deck above the space centre's own ground plane.
    /// <para>
    /// CORRECTION (was 24.835): that is docs/17 §7.2's composed space-centre-local <i>y</i> of the
    /// pad marker — 24.8 from the facility node plus 0.035 from the marker inside its prefab — and
    /// using it as a height above terrain treats site-frame y = 0 as the ground. It is not.
    /// docs/17 §5.3 <c>[C]</c>: <b>every</b> facility node sits at y = 24.8, so that plane is the
    /// space centre's ground, and the pad's deck stands only the marker's own height above it.
    /// <c>SpaceCenterController</c> anchors the whole site by this marker, so the old value lifted
    /// every building at KSC ~24.8 m into the air — measured in the running editor, the runway mesh
    /// floated 26.2 m above the terrain under it (the extra ~1.4 m being real ground slope away
    /// from the pad plus tangent-plane curvature). Only the launch pad looked right, because the
    /// pad-deck hold (<see cref="PadDeckFootprintRadiusMetres"/>) pins craft to this same lifted
    /// point rather than to the ground.
    /// </para>
    /// <para>
    /// 4.9 is the tier-3 marker's own offset inside <c>LaunchPadLevel4</c> — the tier
    /// <c>SpaceCenterController</c> actually builds. The three tiers' decks differ (0.035 / 2.303 /
    /// 4.900); this tracks what is drawn, not tier 1.
    /// </para>
    /// </summary>
    /// <para>
    /// CORRECTION 2 (was <c>PadMarkerAboveSiteApronMetres + SiteApronClearanceMetres</c>): that
    /// extra metre lifted the entire rigid site, aprons and runway with it, one metre above the
    /// ground craft actually rest on (<c>SurfaceQuery.ContactRadius</c> reads the terrain, and the
    /// facility meshes carry no contact surface at all). The visible result was a runway floating
    /// a metre over the terrain with the craft a metre inside it. The clearance the drawing needed
    /// is real, but it belongs on the drawn terrain, not on the site - see
    /// <see cref="SiteTerrainRenderDropMetres"/>.
    /// </para>
    public const double StockPadHeightAbovePlateauMetres = PadMarkerAboveSiteApronMetres;

    /// <summary>
    /// How far the pad's spawn marker stands above the space centre's apron surface.
    /// <para>
    /// Measured off the built site: every facility's apron mesh tops out at site-frame
    /// y = 24.85 (model_launchpad_ground_v46n, model_vab_exterior_ground_v46n,
    /// model_sph_exterior_ground_v46n and five others all agree), and the tier-3 pad marker sits at
    /// y = 29.70. Each apron also carries a skirt down to y = 19.78 - a 5 m foundation the prefabs
    /// expect to have buried, which is why a little terrain over the base is correct and only
    /// too much of it is wrong.
    /// </para>
    /// </summary>
    public const double PadMarkerAboveSiteApronMetres = 4.85;

    /// <summary>
    /// How far the pad's spawn marker stands above the top of the drawn pad deck (<c>obj_pad</c>, tier 3), measured by ray cast
    /// over the built site (plan 294: 0.1208 m; the marker is at 4.9 above the apron, the deck top at 4.779). The install authors
    /// the marker, not the deck, as the place a craft is put: the sim rests the lowest part box (launch clamps left out) on the
    /// marker, the clamp feet then stand within 0.03 m of the trench floor, and no solid collider is under the craft (the
    /// <c>PadFXReceiver</c> box there is a trigger). So a craft on the pad stands this far above the deck plate on purpose, and a
    /// check of its contact against the deck holds it to this value, not to zero.
    /// </summary>
    public const double PadMarkerAboveDeckMetres = 0.1208;

    /// <summary>
    /// How far below the levelled ground the terrain under the space centre is <i>drawn</i>
    /// (<c>BodyElevationSampler.SiteFlatten.RenderDropMetres</c>). Nothing rests on this - contact
    /// stays on the levelled ground, which is the apron plane.
    /// <para>
    /// Replaces what was <c>SiteApronClearanceMetres</c>, which solved the same drawing problem by
    /// raising the site instead. Same separation between the two surfaces, opposite sign, and this
    /// way round the plane craft rest on is the plane the player sees them parked on. A rover on
    /// the runway now sits on the strip rather than inside it, and the strip no longer
    /// floats.
    /// </para>
    /// <para>
    /// A small fraction of a metre because the problem is float32 quantisation, not modelling
    /// error: the terrain mesh is built around a 600 km radius, where a float32 holds about 6 cm,
    /// and it is then display-scaled. A few centimetres would be inside the noise; the drop has to clear
    /// it and stay buried by the aprons' own 5 m skirts.
    /// </para>
    /// <para>
    /// CORRECTION (plan 217): the first value, 1 m, was about 16x the ~6 cm quantisation it was
    /// sized against. On open grass inside the site the whole metre showed as the craft floating
    /// above the drawn ground (measured: contact 67.496 m vs drawn 66.496 m beside the runway).
    /// 0.15 m (2.5x the quantisation) left the runway and facility aprons clean in renders from
    /// the flight camera and from 400 m up with a 5 m near plane, and the grass gap became
    /// 0.150 m.
    /// </para>
    /// <para>
    /// CORRECTION (plan 220): 0.15 m let terrain poke through the paving at places plan 217 did not render. The drop is 1 m
    /// again, and the floating is fixed at its source instead: contact (<c>SurfaceQuery.ContactRadius</c>) now reads the
    /// drawn terrain, so off the paving a craft rests on the grass it is drawn on, and paving holds it up through the
    /// facility colliders. Site anchoring (pad and runway placement) still uses the levelled plane
    /// (<c>SurfaceQuery.GroundRadius</c>).
    /// </para>
    /// </summary>
    public const double SiteTerrainRenderDropMetres = 1.0;

    /// <summary>Radius (m) within which the space centre's ground is fully levelled.</summary>
    public const double SiteFlattenInnerRadiusMetres = 2500.0;

    /// <summary>Radius (m) by which the levelled ground has blended back to natural terrain.</summary>
    public const double SiteFlattenOuterRadiusMetres = 5000.0;

    /// <summary>
    /// The levelled site under the space centre, ready to hand to
    /// <c>BodyElevationSampler.AddSiteFlatten</c>.
    /// <para>
    /// This lives here, rather than at the one call site in the Unity host, for a single reason:
    /// the centre has to be expressed in the ELEVATION-MAP lat/lon convention, and that is not the
    /// convention the pad constants are written in. Elevation longitude is <c>atan2(X, Y)</c>
    /// where geodetic is <c>atan2(Y, X)</c> (see <see cref="BodyFixedFrame.ToElevationSpherical"/>),
    /// so the two differ by <c>lon -> 90 deg - lon</c> - a quarter turn plus a reflection, not a
    /// rounding difference.
    /// </para>
    /// <para>
    /// CORRECTION: the host previously built this inline from the raw geodetic constants. The pad's
    /// -74.557676 became 164.557676 in the frame the sampler is indexed by, so the flatten governed
    /// open ocean on the far side of the body while the space centre stood on untouched spherical
    /// terrain. Nothing failed - the flatten registered, reported itself in the log, and did
    /// nothing. It surfaced as the runway appearing sunk along its middle with both ends proud,
    /// which is just the sphere's sagitta under a flat 2428 m strip: 2428^2/8R = 1.2 m.
    /// </para>
    /// <para>
    /// Every other site query already does this round trip -
    /// <see cref="ResolvePadBodyFixedPosition"/> converts before sampling - so the mismatch was
    /// only ever in the registration. Keeping it in one tested place is the point.
    /// </para>
    /// </summary>
    public static BodyElevationSampler.SiteFlatten CreateSpaceCentreSiteFlatten(
        int bodyId, double bodyRadiusMetres, (double LatitudeDegrees, double LongitudeDegrees)? site = null,
        double? groundMetres = null, double? siteRadiusMetres = null)
    {
        if (bodyRadiusMetres <= 0)
            throw new ArgumentException(
                "CreateSpaceCentreSiteFlatten requires a positive body radius.",
                nameof(bodyRadiusMetres));

        // Plan 2332 (slice H): the body's own pad when the caller names it (PadGeodetic), else the stock pad.
        var (padLatitude, padLongitude) = site ?? (StockPadLatitudeDegrees, StockPadLongitudeDegrees);
        var direction = BodyFixedFrame.ToCartesian(
            padLatitude * System.Math.PI / 180.0,
            padLongitude * System.Math.PI / 180.0,
            1.0);
        var (latitude, longitude, _) = BodyFixedFrame.ToElevationSpherical(direction);

        // Plan 2341: a planet pack's space centre gives the decal's radius; the site blends back by it (the levelled core keeps the stock
        // inner radius, or half the decal when that is smaller).
        var outer = siteRadiusMetres is double r && r > 0 ? r : SiteFlattenOuterRadiusMetres;
        var inner = System.Math.Min(SiteFlattenInnerRadiusMetres, outer * 0.5);
        return new BodyElevationSampler.SiteFlatten(
            BodyId: bodyId,
            LatitudeRadians: latitude,
            LongitudeRadians: longitude,
            BodyRadiusMetres: bodyRadiusMetres,
            InnerRadiusMetres: inner,
            OuterRadiusMetres: outer,
            // No pinned height on the stock body (plan 066): the space-centre decal puts land under the site,
            // so the slab takes the natural elevation at its centre, as it was designed to. The
            // interim 115 m pin (plan 059) held the site over open sea. Plan 2341: a planet pack's space
            // centre pins it at its repositionRadiusOffset (the realism set's Cape: 53 m), where the
            // pack's own height map has the site at sea level.
            RenderDropMetres: SiteTerrainRenderDropMetres,
            CentreElevationMetres: groundMetres);
    }

    /// <summary>
    /// Horizontal radius (m) of the pad deck's footprint around <see cref="PadBodyFixedPosition"/>.
    /// Inside it the deck — not the dirt <see cref="StockPadHeightAbovePlateauMetres"/> below it —
    /// is the surface a craft rests on. The sim owns this number rather than reading it off the
    /// presentation layer, which draws two different decks (the KSC site's 10 m slab and
    /// <c>LaunchPad</c>'s 40 m fallback plate); physics cannot depend on which one is visible.
    /// </summary>
    public const double PadDeckFootprintRadiusMetres = 10.0;

    /// <summary>
    /// How far above the deck plane a craft still counts as standing on it, and how far above
    /// contact a throttled craft must climb before it has left the ground.
    /// <para>
    /// This is only a tolerance for the free fall a landed craft accumulates between pins. It used
    /// to be the <i>whole</i> deck test (a ±0.5 m window on radius alone, with no footprint), and
    /// that is why a pad-spawned craft ended up 25 m under the deck: Unity clamps
    /// <c>Time.deltaTime</c> at 1/3 s, ½·g·t² is 0.55 m there, so one hitched frame — exactly what
    /// loading a craft's meshes causes — fell the craft out of the window. The vessel was then
    /// pinned to the terrain, whose radius can never re-enter a ±0.5 m window around the deck, so
    /// the demotion was permanent.
    /// </para>
    /// </summary>
    public const double PadDeckHoldToleranceMetres = 0.5;

    /// <summary>
    /// Max surface-relative speed (m/s) that still counts as a landing.
    /// Above this, contact is a crash. ~80 m/s is a short hop or a braked
    /// deorbit; leftover orbital speed is far above.
    /// </summary>
    public const double LandSpeedThresholdMetresPerSecond = 80.0;

    /// <summary>
    /// When true, <see cref="Step"/> is a no-op — body ephemerides stop propagating
    /// and vessel states are untouched. Used by the SpaceCenter hub where the scene
    /// must be completely static (no jitter from advancing Keplerian orbits).
    /// </summary>
    public bool Frozen { get; set; }

    /// <summary>
    /// Plan 2080: true while a space centre or tracking station steps the clock (the head sets it around <see cref="Step"/>). Such a step is not a flight:
    /// the external modules' flight step does not run for it, so the flight scene is not entered and the mods' flight windows do not come back in the
    /// hub's warp. Set back to false before the flight's own steps.
    /// </summary>
    public bool ClockStepOutsideFlight { get; set; }

    private FlightControls _controls;
    private FlightSession? _flight;
    private SimpleThruster? _thruster;

    // Body-frame thrust axis of the primary vessel's active engines (plan 089), cached against the thruster
    // object it was computed for: a rebuilt thruster is a new object, so a reference change is the rebuild signal.
    private Vec3 _thrustAxisBody = Vec3.UnitZ;
    private SimpleThruster? _thrustAxisFor;

    // ── Flight stage analysis cache (plan 061 §B) ──
    private FlightStageAnalysis.FlightAnalysisResult _flightAnalysisCache;
    private int _cacheStage = -1;
    private int _cachePartCount = -1;
    private int _cacheActivatedCount = -1;
    private long _cachePropellantKey = -1;
    private double _cacheLastRecomputeUt = double.NegativeInfinity;
    private const double CacheMinIntervalSec = 0.25;

    /// <summary>Plan 391: the last HUD stage-stack rows and what they were built from.</summary>
    private sealed record StageStackCacheEntry(
        object Parts, long InventorySignature, long ActivatedSignature, long BurningSignature, long ChuteSignature, int NextStage,
        IReadOnlyList<StageStackRow> Rows);

    private StageStackCacheEntry? _stageStackCache;

    /// <summary>
    /// Plan 391: when true, the flight stage analysis (the Δv rows of the HUD) is refreshed on a worker thread while only its propellant or age changed; a change of structure
    /// still recomputes at once. Off by default (tests and tools see the exact value of the step they ask in); the Godot head turns it on.
    /// </summary>
    public bool AsyncFlightAnalysis { get; set; }

    private Task<AnalysisAnswer>? _analysisTask;
    private bool _analysisFaulted;

    private sealed record AnalysisAnswer(FlightStageAnalysis.FlightAnalysisResult Result, int Stage, int PartCount, int ActivatedCount, long PropKey, double Ut)
    {
        public bool StructureStillCurrent(int stage, int partCount, int activatedCount) =>
            Stage == stage && PartCount == partCount && ActivatedCount == activatedCount;
    }

    /// <summary>An order-free hash of each parachute's id and phase (the states dictionary is rebuilt every step; the rows read only the phase).</summary>
    private static long ChuteSignature(IReadOnlyDictionary<string, ParachuteState>? states)
    {
        if (states is null)
            return -1;
        long x = 0;
        foreach (var (id, state) in states)
            x ^= id.GetHashCode() * 31L + (int)state.Phase + ((int)state.Safety << 4) + ((int)state.Mode << 8);
        return ((long)states.Count << 32) ^ x;
    }

    /// <summary>The size and an order-free hash of a set of part ids (the burning set is a new object every step).</summary>
    private static long SetSignature(HashSet<string>? set)
    {
        if (set is null)
            return -1;
        long x = 0;
        foreach (var id in set)
            x ^= id.GetHashCode();
        return ((long)set.Count << 32) ^ x;
    }

    /// <summary>A hash of the tank count and every tank's amount: the inventory is a new object every step, so the stack cache compares what the rows read from it instead.</summary>
    private static long TankSignature(ResourceInventory? inventory)
    {
        if (inventory is null)
            return 0;
        unchecked
        {
            long h = 1469598103934665603L ^ inventory.Tanks.Count;
            for (var i = 0; i < inventory.Tanks.Count; i++)
                h = (h ^ BitConverter.DoubleToInt64Bits(inventory.Tanks[i].Amount)) * 1099511628211L;
            return h;
        }
    }

    /// <summary>
    /// Engine part ids that actually produced thrust on the last powered step (plan 046): activated,
    /// in a feed section that still had propellant, throttle up. Drives plumes and the HUD's
    /// per-stage "burning" state. Empty whenever the vessel is not burning.
    /// </summary>
    private HashSet<string> _burningEnginePartIds = new(StringComparer.Ordinal);

    /// <summary>Engine part ids that burned on the last powered step (plan 046).</summary>
    public IReadOnlyCollection<string> BurningEnginePartIds => _burningEnginePartIds;

    /// <summary>Plan 1686: activated engines of the primary no fuelled group fed on the last step (null when none, or no mod layer runs).</summary>
    private HashSet<string>? _starvedEnginePartIds;

    /// <summary>Part definitions keyed by join key, for engine spec lookups (plan 046).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.PartDefinition>? _partCatalogueByName;

    /// <summary>Struts and fuel lines (plan 114): left out of vessel-vessel collision boxes.</summary>
    private readonly HashSet<string> _compoundPartNames = new(StringComparer.Ordinal);

    // Plan 062: crash tolerance (m/s) keyed by part join key, built once from the catalogue.
    private readonly IReadOnlyDictionary<string, double>? _crashToleranceByPartId;

    // Plan 062: catalogue dry mass (kg) keyed by part join key, built once from the catalogue.
    private readonly IReadOnlyDictionary<string, double>? _dryMassByPartId;

    // Plan 062: last impact event for HUD/overlay. Null when no impact has occurred.
    // FormattedMessage is computed before RemoveParts so part titles survive part removal.
    private (double Time, double Speed, IReadOnlyList<ImpactDestroyedEntry> Destroyed, string FormattedMessage)? _lastImpact;

    /// <summary>
    /// Last impact event (plan 062): time, closing speed, destroyed parts, and pre-formatted
    /// message (part titles from the catalogue). Null when no impact has occurred.
    /// </summary>
    public (double Time, double Speed, IReadOnlyList<ImpactDestroyedEntry> Destroyed, string FormattedMessage)? LastImpact => _lastImpact;

    /// <summary>
    /// Localization used to turn part titles (<c>#autoLOC_…</c> keys in stock content) into display
    /// names for the impact message (plan 062 §E). Null falls back to the literal title or part name.
    /// </summary>
    public Data.Localization.LocalizationDictionary? Localization
    {
        get => _localization;
        set
        {
            _localization = value;
            RenameKeyNamedVessels();
        }
    }

    private Data.Localization.LocalizationDictionary? _localization;

    private const string DebrisSuffix = "-debris";

    /// <summary>Plan 334: true for the name of a decoupled piece (a vessel whose name ends <c>-debris</c>); the one rule the session's naming and the tracking station's classes share.</summary>
    public static bool IsDebrisName(string? name) => name is not null && name.EndsWith(DebrisSuffix, StringComparison.Ordinal);

    /// <summary>
    /// Plan 097: the display name for a vessel made from a craft. A craft's <c>ship</c> header is a
    /// localisation key in stock content; this returns the dictionary's value for it. A key the dictionary lacks
    /// (or no dictionary) falls back to the craft file's name without extension, and only if that is unknown too
    /// does the key stay. A name that is not a key is returned unchanged.
    /// </summary>
    public static string ResolveVesselName(
        string? name,
        Data.Localization.LocalizationDictionary? localization,
        string? craftFilePath)
    {
        if (string.IsNullOrEmpty(name) || name![0] != '#'
            || !Data.Localization.LocalizationDictionary.IsAutoLocReference(name))
            return name ?? "";

        if (localization is not null && localization.KeyExists(PartNameResolver.DefaultLanguage, name))
        {
            var resolved = localization.Resolve(PartNameResolver.DefaultLanguage, name);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved;
        }

        if (!string.IsNullOrEmpty(craftFilePath))
        {
            var stem = System.IO.Path.GetFileNameWithoutExtension(craftFilePath);
            if (!string.IsNullOrWhiteSpace(stem))
                return stem;
        }

        return name;
    }

    /// <summary>The session's vessel name for <paramref name="craft"/> loaded from <paramref name="craftPath"/>.</summary>
    private string? VesselNameFor(CraftDocument craft, string? craftPath) =>
        string.IsNullOrEmpty(craft.Ship) ? craft.Ship : ResolveVesselName(craft.Ship, _localization, craftPath);

    /// <summary>
    /// Plan 097: a vessel still named by its key (a save written before the name was resolved, or a dictionary that
    /// arrived late) takes the resolved name, keeping a trailing <c>-debris</c>. The craft file is not known here.
    /// </summary>
    private void RenameKeyNamedVessels()
    {
        if (_localization is null || World is null)
            return;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var current = World.Vessels[i].Vessel.Name;
            var renamed = RenameKeyName(current, _localization);
            if (renamed is null)
                continue;
            World.RenameVessel(i, renamed);
            if (i == PrimaryVesselIndex && _flight is not null)
                _flight = _flight.WithName(renamed);
        }
    }

    private static string? RenameKeyName(string? name, Data.Localization.LocalizationDictionary dictionary)
    {
        if (string.IsNullOrEmpty(name))
            return null;
        var suffix = name!.EndsWith(DebrisSuffix, StringComparison.Ordinal) ? DebrisSuffix : "";
        var stem = suffix.Length > 0 ? name.Substring(0, name.Length - suffix.Length) : name;
        var resolved = ResolveVesselName(stem, dictionary, craftFilePath: null);
        return string.Equals(resolved, stem, StringComparison.Ordinal) ? null : resolved + suffix;
    }

    // Plan 048: occlusion is a function of the vessel's part list; cached against that list.
    private IReadOnlyList<CraftAssemblyPart>? _dragOcclusionParts;
    private Aero.VesselDragOcclusion? _dragOcclusion;

    /// <summary>Plan 474: what <see cref="_dragOcclusion"/> was worked from, so a servo that moved a few parts updates it instead of measuring the whole craft again. Always the state of the list in <see cref="_dragOcclusionParts"/>.</summary>
    private Aero.DragOcclusionState? _dragOcclusionState;

    /// <summary>
    /// Deflection of every control surface on the flown vessel (plan 112 M2). The one mutable carrier: surfaces move toward
    /// the control law's command at their actuator speed, so the state must outlive a step.
    /// </summary>
    private readonly Aero.ControlSurfaceState _controlSurfaces = new();

    /// <summary>Plan 2083: the press ramp and the release handover of the steering inputs; owned here so it outlives each flight step (see <see cref="ControlHandover"/>).</summary>
    private readonly ControlHandover _controlHandover = new();

    /// <summary>Plan 2104: the factor (per control axis: pitch, yaw, roll) the stability assist's limit-cycle guard has scaled the hold's gain by on axes that aerodynamic surfaces fly; 1 as designed (diagnostics and tests).</summary>
    public Vec3 HoldGuardFactor => _controlHandover.HoldFactor;

    /// <summary>
    /// Control-surface deflections, radians, keyed by part instance id (plan 112 M2), in the lifting-surface sampler's
    /// angle-of-attack sense. Empty when the vessel has no control surface or no attitude dynamics have run.
    /// </summary>
    public IReadOnlyDictionary<string, double> ControlSurfaceDeflectionsRadians => _controlSurfaces.DeflectionsRadians;

    /// <summary>
    /// Signed drag-cube blend fraction of every control surface and airbrake, <c>deflection / range</c> (plan 125): positive
    /// toward its <c>fullDeflectionPos</c> cube, negative toward <c>fullDeflectionNeg</c>.
    /// </summary>
    public IReadOnlyDictionary<string, double> ControlSurfaceCubeBlendFractions => _controlSurfaces.CubeBlendFractions;

    private readonly Aero.VesselAeroBreakdown _aeroBreakdown = new();
    private bool _captureDragBreakdown;

    /// <summary>
    /// Plan 127 diagnostic: while true, the primary's aero sampling fills <see cref="LastDragBreakdown"/> (the last
    /// sample of the last physics step). Off by default so normal flight pays nothing; the harness turns it on.
    /// </summary>
    public bool CaptureDragBreakdown
    {
        get => _captureDragBreakdown;
        set
        {
            _captureDragBreakdown = value;
            if (!value)
                _aeroBreakdown.Clear();
        }
    }

    /// <summary>The primary's per-part aero breakdown from the last physics step, empty unless <see cref="CaptureDragBreakdown"/> is on.</summary>
    public IReadOnlyList<Aero.PartAeroBreakdown> LastDragBreakdown => _aeroBreakdown.Parts;

    /// <summary>Plan 2061: the flight session of the primary vessel (diagnostics only; null on rails).</summary>
    public FlightSession? FlightForDiagnostics => _flight;

    /// <summary>Plan 2061: the control law's result for the last physics step (torque demanded, gimbal, wheels, RCS, surfaces); diagnostics only.</summary>
    public FlightControls.ControlTorqueResult LastControlTorque { get; private set; }

    /// <summary>The surfaces' last command (control frame pitch, yaw, roll in [-1, 1]) and their full-deflection authority.</summary>
    public (Vec3 Command, Vec3 AuthorityNewtonMetres) ControlSurfaceReadout =>
        (_controlSurfaces.LastCommand, _controlSurfaces.LastAuthority);

    /// <summary>plan 463: the command (control frame pitch, yaw, roll in [-1, 1]) the control law gave the rotors' steering blades in the last step, and the torque they offered it at full command (N m per axis).</summary>
    public (Vec3 Command, Vec3 AuthorityNewtonMetres) RotorSteeringReadout =>
        (_controlSurfaces.RotorCommand, _controlSurfaces.RotorAuthority);

    /// <summary>Plan 355: the stability-assist trim torque (control frame pitch, yaw, roll, N.m) the trim integrator holds; zero with assist off.</summary>
    public Vec3 AssistTrimTorque => _controlSurfaces.AssistTrim;

    /// <summary>
    /// The per-surface authority record (signs and responses in the control frame) the last step gave the surfaces; null
    /// without airflow (plan 176 readout).
    /// </summary>
    public Aero.ControlSurfaceAuthority? ControlSurfaceMeasurement => _controlSurfaces.LastMeasured;

    /// <summary>
    /// Plan 048 Decision 2 load report: how many part entries fell back to their first drag-cube
    /// label, of how many. Null when none did or no drag cubes are loaded. The host logs it.
    /// </summary>
    public string? DragCubeLabelReport => _dragCubesByPartName is null
        ? null
        : Aero.DragCubeLabelChoice.FallbackReport(_dragCubesByPartName, Aero.VesselAeroSampler.DefaultDragCubeLabel);

    /// <summary>
    /// Why RCS thruster directions could not be resolved (051), or null when they were or the craft
    /// has no RCS. Thrusters then fall back to omnidirectional. The host logs it once at creation,
    /// like <see cref="DragCubeLabelReport"/>.
    /// </summary>
    public string? RcsResolutionFailure => _rcsResolutionFailure;

    /// <summary>Plan 420: where the time of <see cref="Create"/> went (a line of name and milliseconds pairs); the bootstrap logs it.</summary>
    public string CreateTimings { get; private set; } = "";

    /// <summary>
    /// Plan 420: whether <see cref="Create"/> reads the ladder boxes and the hatches on threads of their own while it resolves the RCS directions (the part models they share are extracted once either way). Off by default,
    /// so the unit tests build sessions as they always did; the heads turn it on.
    /// </summary>
    public static bool ParallelStartup { get; set; }

    private string? _rcsResolutionFailure;

    /// <summary>Resource densities (kg per unit) for propellant mix conversion (plan 047).</summary>
    private readonly IReadOnlyDictionary<string, double>? _resourceDensities;

    /// <summary>Atmosphere lookup by body id (from BodyCatalogue at create time).</summary>
    private readonly IReadOnlyDictionary<int, Periapsis.Sim.Aero.AtmosphereSource>? _atmospheresByBodyId;

    /// <summary>Drag-cube join by part name (built from PartCatalogue + craft parts at create time).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.PartDragCubes>? _dragCubesByPartName;

    /// <summary>Lifting-surface join by part name (built from PartCatalogue at create time).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.LiftingSurfaceEntry>? _liftingSurfacesByPartName;

    /// <summary>Heat-shield ablator data per part name, from the part catalogue (plan 118).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.AblatorEntry>? _ablatorsByPartName;

    /// <summary>Parachute module data per part name, from the part catalogue (plan 050).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.ParachuteEntry>? _parachuteDataByPartName;
    private IReadOnlyDictionary<string, Data.Parts.ParachuteEntry>? _parachuteNamesSource;
    private HashSet<string>? _parachuteNamesSet;

    /// <summary>
    /// Reaction-wheel capacity <b>per part name</b>, from the part catalogue. Joined against the
    /// vessel's own parts each step — never summed across the whole catalogue, which would hand one
    /// craft the combined authority of every part in the game.
    /// </summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.ReactionWheelData.TorquePerAxis>? _reactionWheelsByPartName;

    /// <summary>RCS capability per part name, from the part catalogue. Joined per vessel, as above.</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.RcsData.RcsEntry>? _rcsByPartName;

    /// <summary>Gimbal module data per part name, from the part catalogue (docs/18 §5). A part may carry multiple blocks.</summary>
    private readonly IReadOnlyDictionary<string, IReadOnlyList<Data.Parts.GimbalSpec>>? _gimbalsByPartName;

    /// <summary>Max thrust (N) per engine part name, used to apportion gimbal mount thrust shares.</summary>
    private readonly IReadOnlyDictionary<string, double>? _maxThrustByPartName;

    /// <summary>Drag-cube extents per part name, for <see cref="MomentOfInertia"/>'s 021c shape term.</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.DragCube>? _partExtentsByPartName;
    /// <summary>Plan 541: the points of each part's drawn mesh the hull contact rests on (set by <see cref="Create"/> from the part models; null: the part boxes' corners).</summary>
    private IReadOnlyDictionary<string, Data.Geometry.Vec3d[]>? _partHullPoints;
    /// <summary>Plan 1707, 1710: the hull points of each deployable part at its deployed end, by part key (null: the stored hull is the only one).</summary>
    private IReadOnlyDictionary<string, Data.Geometry.Vec3d[]>? _deployedHulls;

    /// <summary>Plan 1481: the hull planes of the last ground-contact step, reused while the craft stands still.</summary>
    private readonly GroundContactDynamics.HullPlaneCache _hullPlaneCache = new();

    /// <summary>Wheel module data per part name, from the part catalogue (plan 039c).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.WheelSpec>? _wheelsByPartName;

    /// <summary>Solar panel generator data per part name, from the part catalogue.</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.SolarPanelEntry>? _solarPanelsByPartName;

    /// <summary>Battery storage data per part name, from the part catalogue.</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.BatteryEntry>? _batteriesByPartName;

    /// <summary>EC consumer data per part name, from the part catalogue.</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.EcConsumerEntry>? _ecConsumersByPartName;

    /// <summary>Generator data (RTGs) per part name, from the part catalogue (plan 076).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.GeneratorEntry>? _generatorsByPartName;

    /// <summary>Command module EC draw data per part name, from the part catalogue (plan 076).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.CommandModuleEntry>? _commandModulesByPartName;

    /// <summary>Reaction wheel EC draw data per part name, from the part catalogue (plan 076).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.ReactionWheelEcEntry>? _reactionWheelEcByPartName;

    /// <summary>Alternator EC generation data per part name, from the part catalogue (plan 076 Block F).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.AlternatorEntry>? _alternatorsByPartName;

    /// <summary>SAS module EC draw data per part name, from the part catalogue (plan 076 Block F).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.SasModuleEntry>? _sasModulesByPartName;

    /// <summary>Active radiator EC draw data per part name, from the part catalogue (plan 076 Block F).</summary>
    private readonly IReadOnlyDictionary<string, Data.Parts.ActiveRadiatorEcEntry>? _activeRadiatorsByPartName;

    /// <summary>Part names that are decouplers or clamps (plan 045 Phase B).</summary>
    private readonly HashSet<string>? _decouplerPartNames;

    /// <summary>Plan 078: part names of the launch clamps only (decouplers do not hold the craft).</summary>
    private readonly HashSet<string>? _launchClampPartNames;

    /// <summary>Precomputed EC pool snapshot for the primary vessel (plan 076). Rebuilt on structure changes.</summary>
    private EcPoolSnapshot? _ecSnapshot;

    /// <summary>Per-instance solar panel tracking state for the primary vessel (plan 076).</summary>
    private PanelTrackingState? _panelTracking;

    // ── Plan 076 Block E: per-vessel EC catch-up ────────────────────────────

    /// <summary>
    /// Seconds of game UT between periodic EC catch-up ticks for unfocused vessels (plan 076 Block E).
    /// Public tunable — lower values give more accurate EC at the cost of more computation.
    /// </summary>
    public double UnfocusedEcCatchUpIntervalSeconds { get; set; } = 60.0;

    /// <summary>
    /// Maximum sub-step duration (seconds) for the EC catch-up integrator (plan 076 Block E).
    /// Caps each integration step so shadow/distance changes are sampled at this resolution.
    /// </summary>
    public double MaxEcCatchUpSubStepSeconds { get; set; } = 60.0;

    /// <summary>
    /// UT at which the periodic unfocused-vessel EC catch-up last ran (plan 076 Block E).
    /// Compared against <see cref="SimWorld.UniversalTime"/> to decide when to tick.
    /// </summary>
    private double _lastUnfocusedEcCatchUpUt;

    /// <summary>
    /// True once the session has initialised its per-vessel EC tracking (plan 076 Block E).
    /// Set on the first Step after construction or load so the primary vessel gets a baseline.
    /// </summary>
    private bool _ecCatchUpInitialised;

    /// <summary>
    /// Pooled electrical charge for the primary vessel (plan 076). Computed from the inventory's
    /// EC tanks — no separate field. Consumed by the EC end-to-end tests and by telemetry.
    /// </summary>
    public EcState EcState
    {
        get
        {
            if (World.Vessels.Count <= PrimaryVesselIndex)
                return new EcState(0, 0);
            var entry = World.Vessels[PrimaryVesselIndex];
            if (entry.Inventory is not ResourceInventory inv)
                return new EcState(0, 0);
            return ElectricalSystem.ComputeState(inv, _ecSnapshot?.TotalCapacity ?? 0);
        }
    }

    /// <summary>
    /// Set the primary vessel's pooled charge, clamped to capacity (harness and tests: a full
    /// battery hides any generation rate). Writes directly to the inventory's PoolOnly EC tanks.
    /// </summary>
    public void SetPooledEc(double ec)
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.Inventory is not ResourceInventory inv)
            return;

        var maxEc = _ecSnapshot?.TotalCapacity ?? 0;
        var clamped = System.Math.Max(0.0, System.Math.Min(maxEc, ec));

        // Find PoolOnly EC tanks.
        var poolOnlyIndices = new List<int>();
        for (var i = 0; i < inv.Tanks.Count; i++)
        {
            var t = inv.Tanks[i];
            if (string.Equals(t.Definition.Name, ResourceDefinition.ElectricCharge.Name, StringComparison.Ordinal)
                && t.EcFlowMode == EcFlowMode.PoolOnly)
                poolOnlyIndices.Add(i);
        }
        if (poolOnlyIndices.Count == 0)
            return;

        // Distribute proportionally to tank capacities.
        double totalCap = 0;
        foreach (var idx in poolOnlyIndices)
            totalCap += inv.Tanks[idx].MaxAmount;

        var newTanks = new List<ResourceTank>(inv.Tanks);
        foreach (var idx in poolOnlyIndices)
        {
            var tank = newTanks[idx];
            var fraction = totalCap > 0 ? tank.MaxAmount / totalCap : 0;
            newTanks[idx] = tank.WithAmount(clamped * fraction);
        }
        World.ReplaceInventory(PrimaryVesselIndex, inv.WithTanks(newTanks));
    }

    /// <summary>
    /// The vessel's rotational state, and the session's single source of truth for orientation
    /// whenever <see cref="AttitudeDynamicsAvailable"/> holds.
    /// </summary>
    /// <remarks>
    /// Held here rather than only inside <see cref="FlightSession.Attitude"/> because the flight
    /// session is null on rails and is rebuilt from scratch by the surface-pinning paths — so an
    /// attitude living only there is silently discarded on any coast or landed frame, which
    /// deactivates attitude dynamics exactly when the player is most likely to be steering.
    /// </remarks>
    private AttitudeState? _attitude;

    /// <summary>Moment of inertia (kg·m²) from the last physics step, about the vessel CoM.</summary>
    private double _momentOfInertia;

    /// <summary>RCS thrusters from the last physics step (plan 029). Used by the presentation layer for visualization.</summary>
    private IReadOnlyList<FlightControls.RcsThruster>? _lastRcsThrusters;

    /// <summary>True when the last physics step ran the real attitude-dynamics path.</summary>
    private bool _attitudeDynamicsActive;

    /// <summary>Per-wheel suspension and rotation state (plan 039c). Reset when the active vessel changes.</summary>
    private Physics.WheelState[]? _wheelStates;

    /// <summary>Cached list of wheels for the active vessel (plan 039c). Reset when the active vessel changes.</summary>
    private IReadOnlyList<CraftAssemblyPart>? _wheelParts;

    /// <summary>Parsed Physics.cfg — null when no install is available.</summary>
    private readonly Periapsis.Data.Physics.PhysicsConfig? _physicsConfig;

    /// <summary>Synthetic ballistic aero profile, used only on the flat (non-attitude) aero path.</summary>
    private readonly Periapsis.Sim.Aero.AeroProfile? _aeroProfile;

    private DemoFreePlaySession(
        SimWorld world,
        string bodiesSource,
        string? craftSource,
        SimpleThruster? thruster,
        FlightControls controls,
        FlightSession? flight,
        Vec3 padBodyFixedPosition,
        int padBodyId,
        bool spawnedOnPad,
        BodyElevationSampler? elevationSampler,
        double aftClearance,
        IReadOnlyDictionary<int, Periapsis.Sim.Aero.AtmosphereSource>? atmospheresByBodyId = null,
        IReadOnlyDictionary<string, Data.Parts.PartDragCubes>? dragCubesByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.LiftingSurfaceEntry>? liftingSurfacesByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.ReactionWheelData.TorquePerAxis>? reactionWheelsByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.RcsData.RcsEntry>? rcsByPartName = null,
        IReadOnlyDictionary<string, IReadOnlyList<Data.Parts.GimbalSpec>>? gimbalsByPartName = null,
        IReadOnlyDictionary<string, double>? maxThrustByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.DragCube>? partExtentsByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.WheelSpec>? wheelsByPartName = null,
        Periapsis.Data.Physics.PhysicsConfig? physicsConfig = null,
        Periapsis.Sim.Aero.AeroProfile? aeroProfile = null,
        IReadOnlyDictionary<string, Data.Parts.SolarPanelEntry>? solarPanelsByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.BatteryEntry>? batteriesByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.EcConsumerEntry>? ecConsumersByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.GeneratorEntry>? generatorsByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.CommandModuleEntry>? commandModulesByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.ReactionWheelEcEntry>? reactionWheelEcByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.AlternatorEntry>? alternatorsByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.SasModuleEntry>? sasModulesByPartName = null,
        IReadOnlyDictionary<string, Data.Parts.ActiveRadiatorEcEntry>? activeRadiatorsByPartName = null,
        HashSet<string>? decouplerPartNames = null,
        bool standingOnPadDeck = true,
        IReadOnlyDictionary<string, Data.Parts.PartDefinition>? partCatalogueByName = null,
        IReadOnlyDictionary<string, double>? resourceDensities = null,
        IReadOnlyDictionary<string, Data.Parts.ParachuteEntry>? parachuteDataByPartName = null,
        string? rcsResolutionFailure = null,
        HashSet<string>? launchClampPartNames = null,
        IReadOnlyDictionary<string, Data.Parts.AblatorEntry>? ablatorsByPartName = null,
        Data.Parts.EvaChuteSpec? evaChuteSpec = null)
    {
        _evaChuteSpec = evaChuteSpec;
        World = world;
        world.PartStateWriter = ExportPartState; // plan 1440: heat state saved with the part
        BodiesSource = bodiesSource;
        CraftSource = craftSource;
        _thruster = thruster;
        _controls = controls;
        _flight = flight;
        PadBodyFixedPosition = padBodyFixedPosition;
        PadBodyId = padBodyId;
        SpawnedOnPad = spawnedOnPad;
        // A craft that spawned somewhere else on the surface (the runway) is landed the same way
        // a pad craft is, but the deck is not what holds it up: the pad's bookkeeping is a raised
        // 24.8 m slab with a 10 m footprint, and pinning to it hundreds of metres away would drag
        // the craft to the pad. Start the latch false there and let the ordinary terrain contact
        // path take it — which is also the path wheels need.
        _standingOnPadDeck = spawnedOnPad && standingOnPadDeck;
        ElevationSampler = elevationSampler;
        IsLanded = spawnedOnPad;
        AftClearance = aftClearance;
        _atmospheresByBodyId = atmospheresByBodyId;
        _dragCubesByPartName = dragCubesByPartName;
        _liftingSurfacesByPartName = liftingSurfacesByPartName;
        _parachuteDataByPartName = parachuteDataByPartName;
        _ablatorsByPartName = ablatorsByPartName;
        _reactionWheelsByPartName = reactionWheelsByPartName;
        _rcsByPartName = rcsByPartName;
        _gimbalsByPartName = gimbalsByPartName;
        _maxThrustByPartName = maxThrustByPartName;
        _partExtentsByPartName = partExtentsByPartName;
        _wheelsByPartName = wheelsByPartName;
        _physicsConfig = physicsConfig;
        _solarPanelsByPartName = solarPanelsByPartName;
        _batteriesByPartName = batteriesByPartName;
        _ecConsumersByPartName = ecConsumersByPartName;
        _generatorsByPartName = generatorsByPartName;
        _commandModulesByPartName = commandModulesByPartName;
        _reactionWheelEcByPartName = reactionWheelEcByPartName;
        _alternatorsByPartName = alternatorsByPartName;
        _sasModulesByPartName = sasModulesByPartName;
        _activeRadiatorsByPartName = activeRadiatorsByPartName;
        _decouplerPartNames = decouplerPartNames;
        _launchClampPartNames = launchClampPartNames;
        _partCatalogueByName = partCatalogueByName;
        _resourceDensities = resourceDensities;
        _rcsResolutionFailure = rcsResolutionFailure;

        // Plan 1410: a docked pair meets node to node, so the world needs where each docking port's node stands (config stack node, else the model's node transform).
        if (partCatalogueByName is { Count: > 0 })
        {
            var dockNodes = Data.Parts.DockingNodeData.BuildByPartName(partCatalogueByName.Values, InstallRootSetting);
            if (dockNodes.Count > 0)
                World.DockNodeOf = name => dockNodes.TryGetValue(name, out var n)
                    ? new DockingMagnet.DockNode(new Vec3(n.Position.X, n.Position.Y, n.Position.Z), new Vec3(n.Axis.X, n.Axis.Y, n.Axis.Z))
                    : null;
        }

        // Plan 062: build crash-tolerance and dry-mass lookups from the catalogue.
        if (_partCatalogueByName is not null)
        {
            var tol = new Dictionary<string, double>(StringComparer.Ordinal);
            var mass = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kvp in _partCatalogueByName)
            {
                tol[kvp.Key] = PartCrashTolerance.Read(kvp.Value);
                var massKg = Sim.Units.MassUnits.PartMassKg(kvp.Value);
                if (massKg.HasValue)
                    mass[kvp.Key] = massKg.Value;
            }
            _crashToleranceByPartId = tol;
            _dryMassByPartId = mass;
            _dryMassTable = mass; // plan 1390: parts set to a part switch subtype add their own under their bound name
            foreach (var kvp in _partCatalogueByName)
            {
                if (PartStagingEligibility.IsCompoundPart(kvp.Value))
                    _compoundPartNames.Add(kvp.Key);
            }
        }
        // Synthetic ballistic profile: if drag cube join is unavailable (they live in
        // PartDatabase.cfg inside sharedassets9.assets), use Physics.cfg scalars for defaults.
        var defaultCd = _physicsConfig?.DragMultiplier ?? 0.75;
        var rbMin = _physicsConfig?.PartRBMassMin;
        var defaultArea = (rbMin.HasValue && rbMin.Value > 0)
            ? System.Math.Max(rbMin.Value * 0.5, 2.0)
            : 4.0;
        _aeroProfile = aeroProfile ?? Periapsis.Sim.Aero.AeroProfile.Create(defaultCd, defaultArea);
    }

    public SimWorld World { get; }
    public string BodiesSource { get; }
    public string? CraftSource { get; private set; }
    public double UniversalTime => World.UniversalTime;
    public int VesselCount => World.Vessels.Count;

    /// <summary>
    /// Ordered plan of impulsive manoeuvre nodes for the primary vessel (plan 023d).
    /// Created once in the constructor; the HUD and orbit-line renderer read it each frame.
    /// </summary>
    public ManoeuvrePlan ManoeuvrePlan { get; } = new();

    // ── Burn execution tracking (plan 035) ──
    // Tracks the active burn. The target is always the first node in the plan (closest
    // upcoming burn), regardless of which node is selected in the editor. The inertial
    // burn direction is fixed at burn start (for the manoeuvre hold mode). Remaining Δv
    // is tracked by scalar accumulation — the node's components are scaled proportionally
    // so the ghost orbit always reflects the remaining burn.

    private BurnExecution _burnExecution;
    private double _burnAccumulatedDeltaV;
    private double _burnOriginalPro;
    private double _burnOriginalNormal;
    private double _burnOriginalRadial;
    private int _burnTargetNodeIndex = -1;

    /// <summary>Plan 435: the throttle was cut mid-burn; the burn's progress (original Δv, Δv flown) is kept for as long as the node is as the burn left it.</summary>
    private bool _burnPaused;
    private double _burnPausedUt;

    /// <summary>Plan 435: true when a paused burn can still be shown or resumed: the first node exists and holds exactly what is left of the original, and at least the removal threshold remains.</summary>
    /// <summary>Plan 705: the vessel state right after the first node's burn as planned when its burn began (null when no burn of it is going or paused); the map draws the planned path from it, so the plan stays fixed while the burn changes the current path.</summary>
    public RailsVessel? PinnedBurnPlannedState =>
        _burnPinnedPostBurn is not null && _burnTargetNodeIndex == 0 && ManoeuvrePlan.Count > 0 && (_burnExecution.IsActive || PausedBurnValid())
            ? _burnPinnedPostBurn
            : null;

    private RailsVessel? _burnPinnedPostBurn;

    private bool PausedBurnValid()
    {
        if (!_burnPaused || _burnTargetNodeIndex != 0 || ManoeuvrePlan.Count == 0)
            return false;
        var original = System.Math.Sqrt(_burnOriginalPro * _burnOriginalPro + _burnOriginalNormal * _burnOriginalNormal + _burnOriginalRadial * _burnOriginalRadial);
        var remaining = original - _burnAccumulatedDeltaV;
        if (original <= 1e-9 || remaining < BurnExecution.RemovalThresholdMetresPerSecond)
            return false;
        var node = ManoeuvrePlan.Nodes[0];
        var scale = remaining / original;
        const double Tolerance = 1e-3;
        return node.UniversalTime == _burnPausedUt
            && System.Math.Abs(node.DeltaVPrograde - _burnOriginalPro * scale) <= Tolerance
            && System.Math.Abs(node.DeltaVNormal - _burnOriginalNormal * scale) <= Tolerance
            && System.Math.Abs(node.DeltaVRadial - _burnOriginalRadial * scale) <= Tolerance;
    }

    private double _warpStoppedForNodeUt = double.NaN;
    private double _warpStoppedForLaunchUt = double.NaN;

    /// <summary>Last commanded / integrated controls (seeded at create, updated by <see cref="Step"/>).</summary>
    public FlightControls CurrentControls => _controls;

    /// <summary>Rails unless a live physics session is in progress.</summary>
    public FlightMode FlightMode =>
        _flight is { Mode: FlightMode.Physics } ? FlightMode.Physics : FlightMode.Rails;

    /// <summary>
    /// Per-thruster duty cycle (0.0–1.0) from the most recent RCS translation computation (plan 029).
    /// Same length as the RCS thruster list. Null when RCS translation was not computed.
    /// </summary>
    public double[]? LastRcsTranslationFiringThrusters => _flight?.LastRcsTranslationFiringThrusters;

    /// <summary>
    /// Per-thruster duty cycle (0.0–1.0) from the most recent RCS torque computation (plan 029).
    /// Same length as the RCS thruster list. Null when RCS torque was not computed.
    /// </summary>
    public double[]? LastRcsTorqueFiringThrusters => _flight?.LastRcsTorqueFiringThrusters;

    /// <summary>
    /// RCS thrusters from the most recent physics step (plan 029).
    /// Null when no physics step has been completed or when the vessel is on rails.
    /// </summary>
    public IReadOnlyList<FlightControls.RcsThruster>? LastRcsThrusters => _lastRcsThrusters;

    /// <summary>
    /// Parachute deployment states from the most recent physics step (plan 050), keyed by part instance id.
    /// Null when no physics step has been completed or when parachute data is unavailable.
    /// Read from the primary vessel's world record (051), so it follows staging splits, vessel
    /// switches and saves.
    /// </summary>
    public IReadOnlyDictionary<string, Craft.ParachuteState>? ParachuteStates =>
        World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].ParachuteStates : null;

    /// <summary>
    /// Which launch site the primary vessel left from (<c>"Pad"</c> / <c>"Runway"</c>); saved with
    /// the vessel so it survives a save/load. Null when unknown (an old save, or no vessel).
    /// </summary>
    public string? PrimaryLaunchSite
    {
        get => World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].LaunchSite : null;
        set
        {
            if (World.Vessels.Count > PrimaryVesselIndex)
            {
                World.SetLaunchSite(PrimaryVesselIndex, value);
                // Plan 708: the launch site gives the vessel its type (runway = Plane, any other site = Ship) when it has none; the steering layout follows the type.
                if (World.Vessels[PrimaryVesselIndex] is { Kind: VesselKind.Craft, TypeName: null } && Enum.TryParse<SpawnSite>(value, true, out var site))
                    World.SetVesselType(PrimaryVesselIndex, site.IsRunway() ? VesselTypes.Plane : VesselTypes.Ship);
            }
        }
    }

    /// <summary>Primary vessel inventory, or null when the probe fallback has no tanks.</summary>
    public ResourceInventory? PrimaryInventory =>
        World.Vessels.Count > PrimaryVesselIndex
            ? World.Vessels[PrimaryVesselIndex].Inventory
            : null;

    /// <summary>
    /// The stage number that will fire on the next Space press (from <see cref="PrimaryInventory.CurrentStage"/>).
    /// Exposed for the HUD to mark the next-stage row without re-deriving it. Must use the same value
    /// the firing code uses in <see cref="Step"/>.
    /// </summary>
    public int CurrentStage => PrimaryInventory?.CurrentStage ?? 0;

    // Plan 1540: the most Δv each stage of the primary vessel was seen to have, what the stage card's bar is measured against.
    private readonly Dictionary<int, double> _stageFullDv = new();
    private string? _stageFullDvVessel;

    /// <summary>How many times the stage key has fired so far (plan 315: the sound of a staging is one event per rise).</summary>
    public int StagingSerial { get; private set; }

    /// <summary>How many decouplers the latest staging cut (0 when it only lit engines or opened chutes).</summary>
    public int LastStagingDecouplers { get; private set; }

    /// <summary>
    /// When true, a powered step still burns for thrust but the pre-step inventory
    /// is written back (FreePlay debug). Default false so tests drain normally.
    /// </summary>
    public bool UnlimitedPropellant { get; set; }

    /// <summary>Resolved body-fixed pad point (stock coordinate or demo +X fallback).</summary>
    public Vec3 PadBodyFixedPosition { get; private set; }

    /// <summary>
    /// Move the session pad to a new body-fixed point (the KSC site's launch-pad marker).
    /// Spawn, pin-to-pad, and hub origin all read this property.
    /// </summary>
    public void RelocatePad(Vec3 bodyFixed)
    {
        if (bodyFixed.Magnitude <= 0)
            return;
        PadBodyFixedPosition = bodyFixed;
    }

    /// <summary>
    /// Move an already-spawned primary vessel onto the current
    /// <see cref="PadBodyFixedPosition"/> (used when the KSC site relocates the pad
    /// after <see cref="Create"/> already spawned at the stock point).
    /// </summary>
    public void RepinPrimaryToPad()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        var body = FindBody(World, PadBodyId);
        var mass = PrimaryInventory?.TotalMassKg ?? 1.0;
        var phys = CraftSpawn.SurfacePhysicsState(
            body, UniversalTime, mass, bodyFixedPosition: PadRestBodyFixedPosition);
        SetPrimaryPhysics(phys);
        SpawnedOnPad = true;
        _standingOnPadDeck = true;
        _siteHoldOver = false;
        _siteHoldTouched = false;
        _siteHoldAltitude = double.NaN;
        // Placed on the pad: any facility surface it was resting on no longer applies.
        _restingSurfaceRadiusMetres = 0;
        IsLanded = true;
        IsCrashed = false;
    }

    /// <summary>
    /// Put a craft that has just been spawned on the pad at <see cref="PadRestBodyFixedPosition"/> (plan 095). The
    /// spawn builds its first pose from <see cref="AftClearance"/>, before the seeded attitude is in place and the
    /// pad rest clearance (a lowest-box measurement at that attitude) can be read, so the pad paths call this once
    /// the attitude is set. The clearance is measured again here, never taken from an earlier read.
    /// </summary>
    private void RepinSpawnToPadRest()
    {
        _padRestClearanceParts = null;
        if (_flight?.ActivePhysics is not { } phys || World.Vessels.Count <= PrimaryVesselIndex)
            return;
        var body = FindBody(World, PadBodyId);
        var rest = CraftSpawn.SurfacePhysicsState(
            body, UniversalTime, phys.Mass, bodyFixedPosition: PadRestBodyFixedPosition);
        _flight = FlightSession.FromPhysics(rest, _flight.Policy, _flight.Name).WithAttitude(_attitude ?? _flight.Attitude);
        CommitFlightToWorld();
    }

    /// <summary>
    /// Same aft-clearance offset (metres) <see cref="Vessel.CraftSpawn.ToSurface"/> already adds to
    /// <see cref="PadBodyFixedPosition"/>'s magnitude at spawn (Block 6:
    /// <c>CraftAssembly.AftClearance</c>) — captured once here, at the same place
    /// <see cref="PadBodyFixedPosition"/> itself is first resolved, so <see cref="PinToPad"/> can
    /// replicate that same correction instead of pinning to the raw, uncorrected pad point. Zero
    /// for the probe fallback (no craft) or a craft with no resolvable mass data — in both cases the
    /// pad-relative logic below degrades to exactly its pre-Block-12 behaviour.
    /// </summary>
    public double AftClearance { get; private set; }

    /// <summary>
    /// Body-fixed point a craft <b>resting on the pad</b> occupies: <see cref="PadBodyFixedPosition"/>
    /// pushed out by <see cref="AftClearance"/>, because the tracked point of a spawned craft is its
    /// centre of mass while the pad point describes where its aft end sits.
    /// <para>
    /// This exists as one definition because the expression was previously written out in four
    /// places — the spawn, <see cref="RepinPrimaryToPad"/>, the pad-deck test, and the presentation
    /// layer — and the presentation copy was the one that omitted the correction, so the renderer
    /// pinned a landed craft to the raw pad radius and drew it sunk into the pad by its whole
    /// aft clearance. Read this rather than re-deriving it.
    /// </para>
    /// </summary>
    public Vec3 PadRestBodyFixedPosition
    {
        get
        {
            var clearance = PadRestClearanceMetres;
            return clearance != 0.0
                ? PadBodyFixedPosition.Normalized * (PadBodyFixedPosition.Magnitude + clearance)
                : PadBodyFixedPosition;
        }
    }

    /// <summary>
    /// How far the primary reaches below its centre of mass when it stands on the pad (plan 095): the lowest part
    /// box along the pad's up at the craft's current attitude, launch clamps left out (their tower stretches to
    /// the ground, so they cannot lift the craft). Cached against the primary's part list, so a split or a
    /// destroyed part measures again. Falls back to <see cref="AftClearance"/> when the session has no part
    /// extents or the primary has no parts.
    /// </summary>
    public double PadRestClearanceMetres
    {
        get
        {
            if (World.Vessels.Count <= PrimaryVesselIndex
                || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { Count: > 0 } parts
                || _partExtentsByPartName is null
                || PadBodyFixedPosition.SqrMagnitude == 0)
                return AftClearance;
            if (ReferenceEquals(_padRestClearanceParts, parts) && _padRestClearanceMetres is double cached)
                return cached;
            // The attitude is inertial, so up must be too: the pad's body-fixed direction turned to this UT.
            var clearance = VesselCollisionShape.BoxClearanceBelowCentre(
                parts, _partExtentsByPartName, EffectiveAttitude, CurrentPadInertialPosition.Normalized,
                _launchClampPartNames)
                ?? AftClearance;
            _padRestClearanceParts = parts;
            _padRestClearanceMetres = clearance;
            return clearance;
        }
    }

    private IReadOnlyList<CraftAssemblyPart>? _padRestClearanceParts;
    private double? _padRestClearanceMetres;

    /// <summary>
    /// Pad location in the body-centred inertial frame at the current UT
    /// (body-fixed point spun by <see cref="BodyRecord.RotationAngleAt"/>).
    /// </summary>
    public Vec3 CurrentPadInertialPosition
    {
        get
        {
            var body = FindBody(World, PadBodyId);
            return BodyFixedFrame.ToInertial(
                PadBodyFixedPosition, body.RotationAngleAt(UniversalTime));
        }
    }

    /// <summary>Body the pad is attached to (the Create <c>bodyId</c>).</summary>
    public int PadBodyId { get; }

    /// <summary>
    /// Straight-line distance (m) from the primary vessel to the pad, or null when the vessel is not
    /// in the pad body's sphere of influence. Lets the presentation build the launch site for a vessel
    /// that is near it without having been spawned there this session (a resumed save — the site was
    /// missing after "Resume" with the rover parked by the runway, owner 2026-10-08).
    /// </summary>
    public double? PrimaryDistanceToPadMetres
    {
        get
        {
            if (!TryGetPrimaryRelativeState(out var state, out var body) || body.Id != PadBodyId)
                return null;
            var bodyFixed = BodyFixedFrame.FromInertial(state.Position, body.RotationAngleAt(UniversalTime));
            return (bodyFixed - PadBodyFixedPosition).Magnitude;
        }
    }

    /// <summary>True when this session's primary vessel was spawned on the pad.</summary>
    public bool SpawnedOnPad
    {
        get => _spawnedOnPad;
        set
        {
            _spawnedOnPad = value;
            if (!value)
            {
                ClearPadDeckLatch("spawned-on-pad cleared");
                _restingSurfaceRadiusMetres = 0;
            }
        }
    }

    private bool _spawnedOnPad;

    /// <summary>
    /// Latched "the craft is standing on the pad deck" — the answer to <i>which surface is under
    /// this vessel</i>, held as state rather than re-derived from geometry every frame.
    /// <para>
    /// It has to be state. A landed craft's inertial position is only rewritten when
    /// <see cref="PinToPad"/> runs, so at the moment the deck test is made the vessel's body-fixed
    /// position is always stale by one step's worth of body rotation — 3 m at 60 Hz, but a quarter
    /// of the planet in one 5400 s rails-warp step. No geometric test on that stale position can
    /// tell "still on the pad" from "somewhere else entirely".
    /// </para>
    /// <para>
    /// Set on every pad placement (spawn / repin), cleared on lift-off, crash, teardown, and
    /// re-decided from <see cref="IsInPadFootprint"/> at each touchdown — the one moment the
    /// position is fresh enough for geometry to mean something.
    /// </para>
    /// </summary>
    private bool _standingOnPadDeck;

    /// <summary>Diagnostic (plan 099): why and at what UT the pad-deck latch was last cleared.</summary>
    public string? PadLatchClearReason { get; private set; }

    private void ClearPadDeckLatch(string reason)
    {
        if (_standingOnPadDeck)
            NotePadLatchCleared(reason);
        _standingOnPadDeck = false;
    }

    private void NotePadLatchCleared(string reason) =>
        PadLatchClearReason = reason + " at UT " + UniversalTime.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Plan 099: a facility surface this close (m) to the pad deck's radius is the deck itself (the pad
    /// receiver box's top face), not a roof, so touching it does not unlatch a craft standing on the deck.
    /// </summary>
    private const double PadDeckFacilityToleranceMetres = 0.5;

    /// <summary>Plan 290: how far from the deck plane a landed pad-footprint save may sit and still resume latched to the deck.</summary>
    private const double ResumePadDeckToleranceMetres = 1.0;

    /// <summary>
    /// Body-fixed radius of the raised surface the vessel is currently resting on, or 0 for none
    /// (plan 042b Block 1). This is the general form of what <see cref="_standingOnPadDeck"/> does
    /// for exactly one surface: it tells <see cref="TryContactRadius"/> that the ground under this
    /// craft is not the terrain the elevation sampler reports.
    ///
    /// <para><b>The launch pad is deliberately NOT recorded here.</b> It is resolved live in
    /// <see cref="RestingSurfaceRadius"/> from <see cref="PadRestBodyFixedPosition"/> instead, because
    /// that property depends on <see cref="AftClearance"/> and the two are not always assigned in the
    /// same order — <c>Create</c> sets the pad latch before <c>AftClearance</c>, while
    /// <c>TryLoadCraft</c> sets it after. A radius snapshotted at latch time would be correct on one
    /// path and stale on the other. Facility surfaces have no such dependency: their radius comes from
    /// the contact point itself, which is complete at the moment it is recorded.</para>
    ///
    /// <para>Set at touchdown on a facility surface; cleared wherever
    /// <see cref="_standingOnPadDeck"/> is cleared, and whenever the craft leaves the surface. Set and
    /// clear must stay symmetric — a surface that is never cleared holds the craft at roof altitude
    /// over open ground.</para>
    /// </summary>
    private double _restingSurfaceRadiusMetres;

    /// <summary>Home-body elevation reader when a stock catalogue supplied one; otherwise null.</summary>
    public BodyElevationSampler? ElevationSampler { get; }

    /// <summary>Parked on contact (pad or any surface) with <c>v = ω × r</c>.</summary>
    public bool IsLanded { get; private set; }

    /// <summary>Hit the surface faster than <see cref="LandSpeedThresholdMetresPerSecond"/>.</summary>
    public bool IsCrashed
    {
        get => _isCrashed;
        private set
        {
            // Plan 071a: a total loss loses everyone aboard, whichever path destroyed the craft.
            if (value && !_isCrashed && World.Vessels.Count > PrimaryVesselIndex)
            {
                RecordCrewLoss(World.LoseAllCrew(PrimaryVesselIndex));
                // Plan 364: the loss of the controlled vessel is in the log (a person outside who is killed is told by the crew message).
                if (World.Vessels[PrimaryVesselIndex].Kind == VesselKind.Craft)
                {
                    var crashed = World.Vessels[PrimaryVesselIndex].Vessel.Name ?? "";
                    PostMessage(MessageCategory.Vessel, MessageSeverity.Critical, MessageTexts.CrashedTitle(crashed), MessageTexts.CrashedBody(crashed));
                    RecordPrimaryDestruction(); // plan 480: the head draws the fireball
                }
            }
            if (value && !_isCrashed)
            {
                // Plan 221: which code path declared the crash, for the harness (method names of the two callers).
                var trace = new System.Diagnostics.StackTrace(1, false);
                var names = new System.Collections.Generic.List<string>();
                for (var i = 0; i < trace.FrameCount && names.Count < 3; i++)
                    if (trace.GetFrame(i)?.GetMethod() is { } m)
                        names.Add(m.Name);
                LastCrashSource = string.Join(" <- ", names);
                LastCrashUniversalTime = World.UniversalTime;
            }
            _isCrashed = value;
        }
    }

    /// <summary>Plan 221 diagnostic: the methods that last set <see cref="IsCrashed"/> (innermost first), or null.</summary>
    public string? LastCrashSource { get; private set; }

    /// <summary>Plan 221 diagnostic: world UT when <see cref="LastCrashSource"/> was recorded.</summary>
    public double LastCrashUniversalTime { get; private set; }

    private bool _isCrashed;

    /// <summary>
    /// Player view / speed frame. Default <see cref="FlightViewMode.Auto"/> follows
    /// periapsis vs the body's space line; <see cref="CycleViewMode"/> locks Surface,
    /// Orbit, or Docking.
    /// </summary>
    public FlightViewMode ViewMode { get; private set; } = FlightViewMode.Auto;

    /// <summary>
    /// True while still on the launch pad (not a hop-land elsewhere).
    /// Inertial velocity is the ground's spin (<c>ω × r</c>), not zero.
    /// </summary>
    public bool IsRestingOnPad =>
        SpawnedOnPad
        && IsLanded
        && !IsCrashed
        && _controls.Throttle == 0
        && PrimaryPhysics is { } phys
        && IsOnPadDeck(phys);

    /// <summary>Configured vacuum thrust (N) at throttle 1. Independent of current throttle. Zero when no engine is activated.</summary>
    public double ThrustForceNewtons => _thruster?.ThrustForceNewtons ?? 0;

    private Quat _controlFrame = Quat.Identity;
    private IReadOnlyList<CraftAssemblyPart>? _controlFrameParts;

    /// <summary>
    /// The primary vessel's control frame <c>K</c> (plan 089): the body-frame rotation from body +Z to the control
    /// part's forward (<see cref="ControlFrames.Compute"/>). Identity for a rocket with an upright pod; +90 degrees
    /// about body X for an SPH cockpit (control +Z maps to body -Y, control +Y to body +Z). Recomputed whenever the
    /// vessel's part list is replaced (staging, docking, undocking), so each vessel carries its own.
    /// </summary>
    public Quat ControlFrame
    {
        get
        {
            var parts = World.Vessels.Count > PrimaryVesselIndex
                ? World.Vessels[PrimaryVesselIndex].AssemblyParts
                : null;
            var chosen = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].ControlPartId : null;
            if (!ReferenceEquals(parts, _controlFrameParts) || !string.Equals(chosen, _controlFrameChosen, StringComparison.Ordinal))
            {
                _controlFrameParts = parts;
                _controlFrameChosen = chosen;
                _controlFrame = ControlFrames.Compute(parts, _partCatalogueByName, chosen);
            }
            return _controlFrame;
        }
    }

    private string? _controlFrameChosen;

    /// <summary>
    /// Plan 1380: the instance id of the part the primary vessel is controlled from: the one chosen with "Control from here", else
    /// its first command part (what the frame used before the choice existed). Null for an empty vessel.
    /// </summary>
    public string? ControlPartId
    {
        get
        {
            if (World.Vessels.Count <= PrimaryVesselIndex || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { Count: > 0 } parts)
                return null;
            var entry = World.Vessels[PrimaryVesselIndex];
            return parts[ControlFrames.ResolveIndex(parts, _partCatalogueByName, entry.ControlPartId)].PartInstanceId;
        }
    }

    /// <summary>
    /// Where the pilot points, in the same frame as <see cref="EffectiveAttitude"/>: the body attitude turned by
    /// <see cref="ControlFrame"/>. Control +Z is the nose, +Y the top, +X the right wing. The navball, the HUD and the
    /// stability hold read this; the vessel's rendering keeps the body attitude.
    /// </summary>
    public Quat ControlAttitude => (EffectiveAttitude * ControlFrame).Normalized;

    private Vec3? _controlDriveFacing;
    private IReadOnlyList<CraftAssemblyPart>? _controlDriveFacingParts;
    private string? _controlDriveFacingChosen;
    private bool _controlDriveFacingKnown;

    /// <summary>
    /// Plan 1738: the body-frame direction the controlling part faces (<see cref="DriveFacing.BodyFacing"/>: a pod's +Z, a docking port's face), the
    /// direction a rover drives along (W) and steers ahead/behind by. Null when the controlling part declares no facing. It follows the control part
    /// the player has chosen, so a change of control point is picked up on the next step.
    /// </summary>
    public Vec3? ControlDriveFacing
    {
        get
        {
            var parts = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].AssemblyParts : null;
            var chosen = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].ControlPartId : null;
            if (!_controlDriveFacingKnown || !ReferenceEquals(parts, _controlDriveFacingParts)
                || !string.Equals(chosen, _controlDriveFacingChosen, StringComparison.Ordinal))
            {
                _controlDriveFacingKnown = true;
                _controlDriveFacingParts = parts;
                _controlDriveFacingChosen = chosen;
                _controlDriveFacing = null;
                if (parts is { Count: > 0 } && _partCatalogueByName is not null)
                {
                    var part = parts[ControlFrames.ResolveIndex(parts, _partCatalogueByName, chosen)];
                    if (part.PartName is { } name && _partCatalogueByName.TryGetValue(name, out var definition))
                        _controlDriveFacing = DriveFacing.BodyFacing(part, definition);
                }
            }
            return _controlDriveFacing;
        }
    }

    /// <summary>The primary vessel's contact elements (wheels and legs) as last built, for tests and the harness; empty when it has none.</summary>
    public IReadOnlyList<ContactElement> PrimaryContactElements => _contactElements ?? Array.Empty<ContactElement>();

    /// <summary>
    /// The primary vessel's thrust axis in the body frame (plan 089): where its active engines push, from their own
    /// part +Y (<see cref="ActiveEngines.ThrustAxisBody"/>). Body +Z for a rocket stack, body -Y for an SPH plane;
    /// body +Z when no engine is active. Recomputed whenever the thruster is rebuilt.
    /// </summary>
    public Vec3 ThrustAxisBody
    {
        get
        {
            if (!ReferenceEquals(_thrustAxisFor, _thruster))
            {
                _thrustAxisFor = _thruster;
                _thrustAxisBody = Vec3.UnitZ;
                if (_thruster is not null && _partCatalogueByName is not null
                    && World.Vessels.Count > PrimaryVesselIndex)
                {
                    var primary = World.Vessels[PrimaryVesselIndex];
                    if (primary.AssemblyParts is { Count: > 0 } parts && primary.ActivatedPartIds is { } activated)
                        _thrustAxisBody = ActiveEngines.ThrustAxisBody(
                            parts, activated, _partCatalogueByName, primary.ThrustLimits, primary.EngineModes);
                }
            }
            return _thrustAxisBody;
        }
    }

    /// <summary>
    /// Full-throttle thrust (N) at ambient pressure for radius <paramref name="radius"/> from the
    /// centre of body <paramref name="bodyId"/> (plan 047: fixed mass flow, Isp follows pressure).
    /// Vacuum thrust when the body has no atmosphere or its model reports no pressure.
    /// </summary>
    private double ThrustAtRadiusNewtons(int bodyId, double radius)
    {
        if (_thruster is null)
            return 0;
        if (_atmospheresByBodyId is null || !_atmospheresByBodyId.TryGetValue(bodyId, out var atm))
            return _thruster.ThrustForceNewtonsAtPressure(0);
        return _thruster.ThrustForceNewtonsAtPressure(AmbientPressureAtm(atm, radius));
    }

    private static double AmbientPressureAtm(Periapsis.Sim.Aero.AtmosphereSource atm, double radius)
    {
        const double PaPerAtm = 101325.0;
        var sample = atm.SampleAltitude(atm.Altitude(radius));
        return sample.Pressure is double p ? p / PaPerAtm : 0;
    }

    /// <summary>
    /// True when the activated engines have no drainable propellant remaining in their feed sections (plan 046).
    /// Checks per-section feed, not vessel-wide — an engine may be starved even if other sections have fuel.
    /// The renderer uses this to stop plumes when the engine is starved even though throttle is still commanded.
    /// </summary>
    public bool AreEnginesStarved
    {
        get
        {
            if (_thruster is null) return true;
            if (PrimaryInventory is not { } inv) return true;

            // Check per-section feed: build thruster groups and see if any group has fuel.
            if (_partCatalogueByName is not null && World.Vessels.Count > PrimaryVesselIndex)
            {
                var entry = World.Vessels[PrimaryVesselIndex];
                var activated = entry.ActivatedPartIds;
                var asmParts = entry.AssemblyParts;
                if (activated is { Count: > 0 } && asmParts is { Count: > 0 })
                {
                    var groups = Craft.ActiveEngines.BuildThrusterGroups(
                        asmParts, activated, _partCatalogueByName, _decouplerPartNames, inv, _resourceDensities,
                        entry.ThrustLimits, entry.EngineModes);
                    if (groups.Count > 0)
                    {
                        // Starved only if ALL groups have no drainable fuel (mix-aware)
                        foreach (var group in groups)
                        {
                            if (Craft.ActiveEngines.IsGroupLive(group, inv))
                                return false;
                        }
                        return true;
                    }
                }
            }

            // Fallback: no groups (no activated engines or no catalogue) — check vessel-wide (mix-aware)
            return !inv.HasDrainablePropellant(_thruster.PropellantMix);
        }
    }

    /// <summary>
    /// True when the primary vessel actually applied thrust on the last physics step.
    /// <para>
    /// Presentation reads this to decide how much prediction work is worth doing: a burning
    /// vessel's orbital elements change every tick, so its predicted path cannot be served from
    /// cache and must be rebuilt. Sampling that rebuild coarsely costs nothing visually — the
    /// orbit is a moving target anyway — whereas a coasting vessel's cached path is free and can
    /// afford full resolution.
    /// </para>
    /// </summary>
    public bool IsThrusting =>
        _flight is { } flight
        && flight.LastThrustAccelerationWorldFrame.SqrMagnitude > 1e-18;

    /// <summary>
    /// Thrust-to-weight ratio at full throttle on the primary body's surface.
    /// TWR = thrust / (mass * g). Returns 0 if mass or gravity is unknown.
    /// </summary>
    public double InitialTWR
    {
        get
        {
            if (World.Vessels.Count == 0)
                return 0;
            var vessel = World.Vessels[PrimaryVesselIndex].Vessel;
            var body = FindBody(World, vessel.DominantBodyId);
            var mass = PrimaryInventory?.TotalMassKg ?? 0;
            if (mass <= 0 || body.EquatorialRadius is not double R || R <= 0)
                return 0;
            var g = body.Mu / (R * R);
            return ThrustAtRadiusNewtons(body.Id, R) / (mass * g);
        }
    }

    /// <summary>Live physics state of the primary vessel, or null when on rails.</summary>
    public PhysicsState? PrimaryPhysics =>
        _flight is { Mode: FlightMode.Physics, ActivePhysics: { } phys } ? phys : null;

    /// <summary>
    /// Body-relative (r, v) of the primary vessel: physics state when a physics session
    /// is live (so a parked pad is v ≈ 0, not the fictional circular bookkeeping speed).
    /// </summary>
    public bool TryGetPrimaryRelativeState(out StateVector state, out BodyRecord body)
    {
        if (World.Vessels.Count > PrimaryVesselIndex)
        {
            if (PrimaryPhysics is { } phys)
            {
                body = FindBody(World, phys.DominantBodyId);
                state = phys.RelativeState;
                return true;
            }

            var vessel = World.Vessels[PrimaryVesselIndex].Vessel;
            body = FindBody(World, vessel.DominantBodyId);
            state = vessel.RelativeState(body.Mu);
            return true;
        }

        state = default;
        body = default;
        return false;
    }

    /// <summary>
    /// True while Auto would pick Surface: landed/crashed, or periapsis still at
    /// or below this body's <see cref="SpaceBoundary"/>.
    /// </summary>
    public bool PrimaryUsesRadialCameraUp()
    {
        if (!TryGetPrimaryRelativeState(out var state, out var body))
            return false;
        return SpaceBoundary.UseRadialCameraUp(body, state, IsLanded || IsCrashed);
    }

    /// <summary>
    /// Resolved view: Auto becomes Rover (if drivable, plan 068), Surface, or Orbit; a locked mode is returned as-is.
    /// Camera and (later) the navball should read this, not <see cref="ViewMode"/> raw.
    /// </summary>
    public FlightViewMode EffectiveViewMode
    {
        get
        {
            if (ViewMode != FlightViewMode.Auto)
            {
                _autoViewBeforeBurn = null;
                return ViewMode;
            }
            // Plan 1515 (owner design choice, an improvement on the original): while the craft thrusts (engine or RCS) the automatic view keeps what it was when the burn began; it is worked out again once the burn stops.
            if (_autoViewBeforeBurn is { } held && (_controls.Throttle > 0 || IsThrusting || AnyRcsFiring(LastRcsTorqueFiringThrusters) || AnyRcsFiring(LastRcsTranslationFiringThrusters)))
                return held;
            var auto = AutoViewModeNow();
            _autoViewBeforeBurn = auto;
            return auto;
        }
    }

    private FlightViewMode? _autoViewBeforeBurn;

    private FlightViewMode AutoViewModeNow()
    {
        if (_isDrivable)
            return FlightViewMode.Rover;
        // Plan 416: near a vessel target the ball shows the target view (velocity relative to it, the target's markers).
        if (AutoTargetView())
            return FlightViewMode.Docking;
        // Plan 436: a vessel on a landing trajectory low enough gets the surface frame, even where the altitude rule alone says Orbit.
        return PrimaryUsesRadialCameraUp() || AutoLandingView() ? FlightViewMode.Surface : FlightViewMode.Orbit;
    }

    /// <summary>
    /// Cycle Auto → Surface → Orbit → Docking → Rover (negative <paramref name="direction"/> reverses). Plan 1545: a step never lands on a
    /// mode that shows what the ball already shows (Auto resolving to Surface, then Surface, listed Surface twice), and Docking (the target
    /// view) needs a target, Rover a drivable craft: each mode the player sees is listed once.
    /// </summary>
    public void CycleViewMode(int direction = 1)
    {
        var shown = EffectiveViewMode;
        var step = direction < 0 ? -1 : 1;
        var candidate = (int)ViewMode;
        for (var i = 0; i < 5; i++)
        {
            candidate = ((candidate + step) % 5 + 5) % 5;
            var mode = (FlightViewMode)candidate;
            var resolved = mode == FlightViewMode.Auto ? AutoViewModeNow() : mode;
            if (resolved == shown)
                continue;
            if ((mode == FlightViewMode.Docking && !HasTarget) || (mode == FlightViewMode.Rover && !_isDrivable))
                continue;
            ViewMode = mode;
            return;
        }
    }

    /// <summary>Lock or return to Auto. Used by tests and a future UI control.</summary>
    public void SetViewMode(FlightViewMode mode) => ViewMode = mode;

    // ── Manoeuvre plan convenience (plan 023d, Block 2) ──────────────
    // ── Save / resume (051) ──────────────────────────────────────────
    // While flying, the primary vessel's live state is session state: the physics state, the
    // attitude, the throttle and the manoeuvre plan. The world vessel record carries it into and
    // out of a save. The host calls these at those two points.

    /// <summary>
    /// Write the primary vessel's live state onto its world record so a save captures it: the live
    /// physics state as its orbit, whether it is in physics or on rails, the current attitude (otherwise synced only on staging and
    /// docking, so a save wrote the spawn attitude), the throttle and the manoeuvre plan.
    /// </summary>
    public void PrepareWorldForSave()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;

        // Plan 076 Block E: catch up all vessels' EC to current UT before saving,
        // so the saved EC state reflects the full time elapsed.
        CatchUpAllVesselsEc(World.UniversalTime);

        // Plan 1402: the scan coverage is brought up to now and written into the scenario.
        SaveScanCoverage();

        // Plan 121: the panels' tracking angles go onto the world record with the rest.
        SyncPanelAnglesToWorld();
        // Plan 687: the cores' thermal energy goes onto the world records the same way.
        SyncCoreEnergiesToWorld();
        // Plan 375: the group switches the sim keeps itself (SAS, RCS, brakes, gear, lights).
        SyncActionGroupsToWorld();

        if (_flight?.ActivePhysics is { } live)
        {
            var body = FindBody(World, live.DominantBodyId);
            // Plan 160: a landed craft is saved as the state it rests in (the ground's own velocity), so the
            // ORBIT is the near-radial ellipse through its position, not a ground-level circular record.
            var landedNow = IsLanded && !IsCrashed;
            var record = landedNow && LandedRailsFromPhysics(live, body, _flight.Name) is { } held
                ? held
                : RailsFromPhysics(live, body, _flight.Name);
            World.ReplaceVessel(PrimaryVesselIndex, record);
            if (World.Vessels[PrimaryVesselIndex].LandedBodyFixed is null)
                World.SetLandedMark(PrimaryVesselIndex, landedNow);
        }
        World.SetOnRails(PrimaryVesselIndex, _flight?.ActivePhysics is null);
        World.SetAttitude(PrimaryVesselIndex, EffectiveAttitude);
        World.SetThrottle(PrimaryVesselIndex, _controls.Throttle);
        CommitManoeuvrePlanToWorld();
    }

    /// <summary>
    /// Plan 371: write the live manoeuvre plan onto the primary vessel's world record, the one stored copy. Every route that leaves
    /// the vessel (a save, a switch of control) calls it, so a node deleted or burned is gone from the record too and cannot come back.
    /// </summary>
    private void CommitManoeuvrePlanToWorld()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        World.SetManoeuvreNodes(
            PrimaryVesselIndex,
            ManoeuvrePlan.Count > 0 ? ManoeuvrePlan.Nodes.ToArray() : null,
            ManoeuvrePlan.SelectedIndex);
        // Plan 416: the target goes with the record the same way.
        CommitTargetToWorld();
    }

    /// <summary>
    /// Re-derive session state from the world's vessel records after they were replaced by a
    /// loaded save: the flight state, attitude and throttle, the thruster from the saved lit engines
    /// (it is otherwise rebuilt only on a stage press, so a resumed craft would stay dark), and the
    /// manoeuvre plan.
    /// </summary>
    public void ApplyLoadedVesselState()
    {
        // Plan 097: a save written before vessel names were resolved holds the key; rename before the flight
        // state below copies the primary vessel's name.
        RenameKeyNamedVessels();
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        var vessel = World.Vessels[PrimaryVesselIndex];
        LoadCoreEnergiesFromWorld(); // plan 687

        // The session's flight state still describes the craft it was created with. Rebuild it
        // from the loaded record: physics from the saved orbit (a craft saved mid-ascent is still
        // in physics), the saved attitude with no spin, and the saved throttle.
        var attitude = vessel.Attitude ?? EffectiveAttitude;
        var attitudeState = new AttitudeState(attitude, Vec3.Zero);
        var onPad = false;
        var onDeck = false;
        var restoreLanded = false;
        if (vessel.OnRails)
        {
            _flight = FlightSession.FromRails(vessel.Vessel);
        }
        else
        {
            var body = FindBody(World, vessel.Vessel.DominantBodyId);
            var mass = vessel.Inventory?.TotalMassKg ?? 1.0;
            var phys = PhysicsState.FromRails(vessel.Vessel, body.Mu, mass);
            _flight = FlightSession.FromPhysics(phys, _flight?.Policy, vessel.Vessel.Name)
                .WithAttitude(attitudeState);
            // A craft saved standing on (or just above) the pad comes back on the pad (056): the
            // deck is what holds it, and the host builds the space centre only for a pad craft.
            // Resetting this unconditionally left a pad quicksave with no deck and no site.
            onPad = IsInPadFootprint(phys);
            // Plan 160: a craft saved on the ground comes back resting on it, at the ground's own velocity.
            if (string.Equals(vessel.Sit, "LANDED", StringComparison.Ordinal) && vessel.Kind is VesselKind.Craft or VesselKind.Eva)
            {
                restoreLanded = true;
                // Plan 290: tracked point on the deck plane means it stood on the deck: the latch comes back (it was cleared
                // here, so the craft settled on the terrain under the pad, 0.46 m lower in the owner's save).
                onDeck = onPad && System.Math.Abs(phys.Position.Magnitude - PadRestBodyFixedPosition.Magnitude) <= ResumePadDeckToleranceMetres;
                phys = phys with { Velocity = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod) };
                _flight = FlightSession.FromPhysics(phys, _flight.Policy, vessel.Vessel.Name)
                    .WithAttitude(attitudeState);
                // World's rails step would hold it as a piece; the session owns the primary.
                World.SetLandedBodyFixed(PrimaryVesselIndex, null);
            }
        }
        _attitude = attitudeState;
        _controls = new FlightControls(vessel.Throttle ?? 0, attitude);
        // A resumed flight starts its engines at the target, so a quickload mid-flight does not cut them (plan 092).
        ResetEngineSpool(vessel.Throttle ?? 0);
        SpawnedOnPad = onPad;
        if (onDeck)
            _standingOnPadDeck = true;
        else
            ClearPadDeckLatch("loaded vessel state applied");
        IsLanded = restoreLanded;

        RecomputeThrusterFromActivated();
        NormaliseCrewStatuses();

        // Plan 121: the EC structure and the panels' sun angles come from the loaded record, not from the craft
        // the session was created with (whose part ids may coincide), and a throttle held for want of power
        // is the saved one.
        _ecSnapshot = null;
        _panelTracking = null;
        RebuildEcSnapshot();
        _controlLost = false;
        _heldThrottle = vessel.Throttle;
        ManoeuvrePlan.Restore(
            vessel.ManoeuvreNodes ?? System.Array.Empty<Vessel.ManoeuvreNode>(),
            vessel.ManoeuvreSelectedIndex);
        // Plan 416: the target the vessel had.
        RestoreTargetFromWorld();
    }


    /// <summary>
    /// Place a manoeuvre node a quarter orbital period ahead of the primary vessel's current
    /// position with the given Δv components (m/s, orbital local frame). The node is auto-selected.
    /// </summary>
    /// <returns>True when the node was added; false with a human-readable reason otherwise.</returns>
    public bool TryAddManoeuvreNode(
        double deltaVPrograde,
        double deltaVNormal,
        double deltaVRadial,
        out string? reason)
    {
        reason = null;
        // Plan 417: manoeuvre nodes come with the tracking station's level.
        if (ManeuverFacilityRefusal() is { } facilityRefusal)
        {
            reason = facilityRefusal;
            return false;
        }
        if (World.Vessels.Count <= PrimaryVesselIndex)
        {
            reason = "No primary vessel.";
            return false;
        }

        var vessel = World.Vessels[PrimaryVesselIndex].Vessel;
        var body = FindBody(World, vessel.DominantBodyId);

        // Quarter-period ahead: a natural default placement (KSP convention). Plan 435: on a hyperbolic path, a quarter of the way to the sphere of influence's edge.
        double nodeUt;
        double? exitUt = null;
        if (OrbitSituationClassifier.Classify(vessel.Elements) == OrbitSituation.Escaping)
        {
            exitUt = PathExitUt(vessel);
            if (exitUt is not double exit)
            {
                reason = "This path never leaves a sphere of influence it can be measured in.";
                return false;
            }
            nodeUt = World.UniversalTime + (exit - World.UniversalTime) * 0.25;
        }
        else
        {
            var period = TwoBody.Period(body.Mu, vessel.Elements.SemiMajorAxis);
            nodeUt = World.UniversalTime + period * 0.25;
        }

        return ManoeuvrePlan.TryAddNode(
            nodeUt, deltaVPrograde, deltaVNormal, deltaVRadial,
            World.UniversalTime, vessel.Elements, out reason, exitUt);
    }

    /// <summary>Plan 435: when a hyperbolic path leaves the sphere of influence it is in (the last point of the sampled path), or null when it cannot be told.</summary>
    private double? PathExitUt(RailsVessel vessel)
    {
        try
        {
            var path = ForwardOrbitPath.Sample(vessel, World.Bodies, World.BodyPositions, World.BodyVelocities, World.UniversalTime, 64);
            return path.Current.Count >= 2 ? path.Current[path.Current.Count - 1].Ut : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Place a manoeuvre node at an arbitrary epoch with zero Δv, then auto-select it.
    /// Used for click-to-place interaction in the map view.
    /// </summary>
    /// <returns>True when the node was added; false with a human-readable reason otherwise.</returns>
    public bool TryAddManoeuvreNodeAtUt(
        double universalTime,
        out string? reason)
    {
        reason = null;
        // Plan 417: manoeuvre nodes come with the tracking station's level.
        if (ManeuverFacilityRefusal() is { } facilityRefusal)
        {
            reason = facilityRefusal;
            return false;
        }
        if (World.Vessels.Count <= PrimaryVesselIndex)
        {
            reason = "No primary vessel.";
            return false;
        }

        var vessel = World.Vessels[PrimaryVesselIndex].Vessel;
        var situation = OrbitSituationClassifier.Classify(vessel.Elements);
        if (situation == OrbitSituation.Escaping)
        {
            // Plan 435: a hyperbolic path has one pass: a time in the past is refused with the reason. Plan 1562: a time after the edge of the sphere of influence is not: the path goes on
            // about the next body (an orbit of the star after an escape), and a node on that patch is carried to by the walk over the sphere changes.
            return ManoeuvrePlan.TryAddNode(
                universalTime, deltaVPrograde: 0, deltaVNormal: 0, deltaVRadial: 0,
                World.UniversalTime, vessel.Elements, out reason);
        }
        if (situation != OrbitSituation.BoundEllipse)
        {
            reason = "Cannot place a node on this orbit (no usable orbit).";
            return false;
        }

        // On a closed orbit the sampling window wraps: points visually just behind the craft have UTs from the previous pass. Whole periods are added until the time is not before now, so the
        // node lands on the NEXT pass rather than being rejected as "in the past". Plan 1573: "now" is the clock, not the time of the vessel's record (a craft that has been in orbit for
        // days keeps the time of its last update, and a click time worked out against that was a past one, so every click was refused).
        var now = World.UniversalTime;
        if (universalTime < now)
        {
            var body = FindBody(World, vessel.DominantBodyId);
            var period = TwoBody.Period(body.Mu, vessel.Elements.SemiMajorAxis);
            if (period > 0 && double.IsFinite(period))
                universalTime += System.Math.Ceiling((now - universalTime) / period) * period;
        }

        return ManoeuvrePlan.TryAddNode(
            universalTime, deltaVPrograde: 0, deltaVNormal: 0, deltaVRadial: 0,
            now, vessel.Elements, out reason);
    }

    /// <summary>
    /// Adjust the selected manoeuvre node's UT by <paramref name="deltaSeconds"/>.
    /// Clamped so the node never moves before the vessel's current time.
    /// </summary>
    public void AdjustManoeuvreNodeTime(double deltaSeconds)
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        ManoeuvrePlan.AdjustSelectedTime(deltaSeconds, World.UniversalTime);
    }

    /// <summary>
    /// Set the selected manoeuvre node's UT to an absolute value (seconds).
    /// Clamped so it never precedes the vessel's current time.
    /// No-op when nothing is selected.
    /// </summary>
    public void SetManoeuvreNodeTime(double universalTime)
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        ManoeuvrePlan.SetSelectedTime(universalTime, World.UniversalTime);
    }

    /// <summary>
    /// Plan 791: the orbital period at the selected manoeuvre node (the orbit the node sits on, with the nodes before it burned), or null when nothing is selected
    /// or that orbit has no period (an escape path).
    /// </summary>
    public double? ManoeuvreNodeOrbitPeriod()
    {
        var plan = ManoeuvrePlan;
        if (plan.SelectedNode is null || World.Vessels.Count <= PrimaryVesselIndex)
            return null;
        var vessel = World.Vessels[PrimaryVesselIndex].Vessel;
        var states = _chainCache.States(plan, vessel, World.Bodies, World.BodyPositions, World.BodyVelocities, PinnedBurnPlannedState); // plan 1574: the node panel asks every frame
        if (states is null || plan.SelectedIndex >= states.Count)
            return null;
        var origin = states[plan.SelectedIndex];
        if (OrbitSituationClassifier.Classify(origin.Elements) != OrbitSituation.BoundEllipse)
            return null;
        var period = TwoBody.Period(FindBody(World, origin.DominantBodyId).Mu, origin.Elements.SemiMajorAxis);
        return double.IsFinite(period) && period > 0.0 ? period : null;
    }

    /// <summary>Plan 791: the time the selected node would move to one orbit later (<paramref name="direction"/> above 0) or earlier, or null when that step is disabled.</summary>
    public double? ManoeuvreNodeOrbitStepUt(int direction)
    {
        if (ManoeuvrePlan.SelectedNode is not { } node || World.Vessels.Count <= PrimaryVesselIndex || ManoeuvreNodeOrbitPeriod() is not { } period)
            return null;
        return ManoeuvreEditing.OrbitStepUt(node.UniversalTime, period, direction, World.UniversalTime);
    }

    /// <summary>Plan 791: moves the selected node one orbit later or earlier. False when the step is disabled (nothing selected, an escape path, or before now).</summary>
    public bool StepManoeuvreNodeOrbit(int direction)
    {
        if (ManoeuvreNodeOrbitStepUt(direction) is not { } ut)
            return false;
        SetManoeuvreNodeTime(ut);
        return true;
    }

    /// <summary>
    /// Adjust the selected manoeuvre node's Δv by <paramref name="deltaPrograde"/>, <paramref name="deltaNormal"/>, <paramref name="deltaRadial"/>.
    /// Accumulates with the current Δv. No-op when nothing is selected.
    /// </summary>
    public void AdjustManoeuvreNodeDeltaV(double deltaPrograde, double deltaNormal, double deltaRadial)
    {
        ManoeuvrePlan.AdjustSelectedDeltaV(deltaPrograde, deltaNormal, deltaRadial);
    }

    /// <summary>
    /// Set the selected manoeuvre node's Δv to absolute values.
    /// Replaces (does not accumulate). No-op when nothing is selected.
    /// </summary>
    public void SetManoeuvreNodeDeltaV(double deltaVPrograde, double deltaVNormal, double deltaVRadial)
    {
        ManoeuvrePlan.SetSelectedDeltaV(deltaVPrograde, deltaVNormal, deltaVRadial);
    }

    /// <summary>
    /// Select a manoeuvre node by its index in the ordered list (0 to Count-1).
    /// Out-of-range indices are clamped to valid range. No-op when the plan is empty.
    /// </summary>
    public void SelectManoeuvreNodeIndex(int index)
    {
        ManoeuvrePlan.SelectIndex(index);
    }

    /// <summary>Remove the selected manoeuvre node from the plan.</summary>
    public void RemoveSelectedManoeuvre()
    {
        if (ManeuverControlRefusal() is not null)
            return; // plan 444: without control (or a pilot, when crewed and unconnected) a node cannot be deleted either
        ManoeuvrePlan.RemoveSelected();
    }

    /// <summary>
    /// Execute the selected manoeuvre node (apply the burn to the live vessel).
    /// Advances the vessel to the node's UT, applies the burn, and updates the live state.
    /// Removes the executed node from the plan so later nodes re-anchor to the new vessel state.
    /// Returns the post-burn vessel state, or null if execution fails.
    /// </summary>
    public RailsVessel? ExecuteSelectedManoeuvre()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return null;
        // Plan 429: a burn needs the throttle: partial control and none cannot execute a node.
        if (ControlRefusal(Periapsis.Sim.CommNet.ControlAction.Throttle) is not null)
            return null;

        var node = ManoeuvrePlan.SelectedNode;
        if (node is not { } selectedNode)
            return null;

        var currentVessel = World.Vessels[PrimaryVesselIndex].Vessel;
        var bodies = World.Bodies;
        var positions = World.BodyPositions;
        var velocities = World.BodyVelocities;

        RailsVessel postBurn;
        try
        {
            postBurn = RailsPropagator.ExecuteManoeuvre(
                currentVessel, bodies, positions, selectedNode,
                maxStep: RailsMaxStep, velocities);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }

        // Update the live vessel in the world so later nodes re-evaluate against the new real state.
        World.ReplaceVessel(PrimaryVesselIndex, postBurn);

        // Remove the executed node.
        ManoeuvrePlan.RemoveSelected();

        return postBurn;
    }

    // ── Hohmann transfer to another body (plan 023e, Block 2) ────────

    /// <summary>
    /// Bodies reachable by a Hohmann transfer from the primary vessel's current orbit.
    /// Rule: share the primary vessel's dominant body as parent — moons of the current
    /// planet when inside a planet's SOI, other planets when inside the star's SOI.
    /// Excludes the dominant body itself and bodies without an ephemeris.
    /// Returns an empty list when the vessel has no dominant body or is landed/crashed.
    ///
    /// Eligible targets:
    /// - Bodies whose parent is the dominant body (e.g., moons when orbiting a planet)
    /// - Bodies whose parent is the same as the dominant body's parent (e.g., other planets when orbiting a planet)
    /// This allows both intra-SOI transfers (moon-to-moon) and interplanetary transfers (planet-to-planet).
    /// </summary>
    public IReadOnlyList<BodyRecord> GetEligibleHohmannTargets()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return Array.Empty<BodyRecord>();

        if (IsLanded || IsCrashed)
            return Array.Empty<BodyRecord>();

        var vessel = World.Vessels[PrimaryVesselIndex].Vessel;
        var dominantBodyId = vessel.DominantBodyId;

        // Vessel must have a dominant body (i.e. be orbiting something).
        if (dominantBodyId < 0)
            return Array.Empty<BodyRecord>();

        // Find the dominant body to get its parent.
        BodyRecord? dominantBody = null;
        foreach (var body in World.Bodies)
        {
            if (body.Id == dominantBodyId)
            {
                dominantBody = body;
                break;
            }
        }

        if (dominantBody == null)
            return Array.Empty<BodyRecord>();

        var dominantParentId = dominantBody.Value.ParentId;

        var results = new List<BodyRecord>();
        foreach (var candidate in World.Bodies)
        {
            // Must not be the dominant body itself.
            if (candidate.Id == dominantBodyId)
                continue;

            // Must have an ephemeris (orbital elements for the transfer calculation).
            if (candidate.Ephemeris is null)
                continue;

            // Eligible if:
            // 1. Parent is the dominant body (e.g., moons when orbiting a planet), OR
            // 2. Parent is the same as the dominant body's parent (e.g., other planets when orbiting a planet)
            bool isChildOfDominant = candidate.ParentId == dominantBodyId;
            bool isSiblingOfDominant = dominantParentId.HasValue && candidate.ParentId == dominantParentId.Value;

            if (!isChildOfDominant && !isSiblingOfDominant)
                continue;

            results.Add(candidate);
        }

        return results;
    }

    /// <summary>
    /// Plan a Hohmann transfer from the primary vessel's current orbit to <paramref name="targetBodyId"/>
    /// and add the transfer (departure) burn to the plan, selected.
    /// </summary>
    /// <param name="targetBodyId">Target body to transfer to.</param>
    /// <param name="failureReason">Reason for failure, or null on success.</param>
    /// <param name="waitTime">Wait time in seconds until departure burn (0 on failure).</param>
    /// <param name="totalDeltaV">Δv in m/s of the transfer burn — the added node's (0 on failure).</param>
    /// <returns>True when the node was added; false with a reason otherwise.</returns>
    public bool TryPlanHohmannTo(int targetBodyId, out string? failureReason,
        out double waitTime, out double totalDeltaV)
    {
        failureReason = null;
        waitTime = 0;
        totalDeltaV = 0;

        if (World.Vessels.Count <= PrimaryVesselIndex)
        {
            failureReason = "No primary vessel.";
            return false;
        }

        var vessel = World.Vessels[PrimaryVesselIndex].Vessel;

        if (!HohmannPlanner.TryPlanToBody(
                vessel, World.Bodies, targetBodyId,
                out var result, out failureReason, TransferWaitsForInPlaneWindow, TransferAsap))
        {
            return false;
        }

        // result is non-null when TryPlanToBody returns true.
        return AddPlannedTransfer(result!.Value, vessel, out failureReason, out waitTime, out totalDeltaV);
    }

    /// <summary>Adds the departure burn of a planned transfer (to a body or, plan 870, to a vessel's orbit) to the manoeuvre plan, selected, and records it.</summary>
    private bool AddPlannedTransfer(HohmannPlanToBodyResult plan, RailsVessel vessel, out string? failureReason, out double waitTime, out double totalDeltaV)
    {
        failureReason = null;
        waitTime = 0;
        totalDeltaV = 0;

        // Add departure burn (node 1).
        if (!ManoeuvrePlan.TryAddNode(
                plan.Node1.UniversalTime,
                plan.Node1.DeltaVPrograde,
                plan.Node1.DeltaVNormal,
                plan.Node1.DeltaVRadial,
                vessel.UniversalTime,
                vessel.Elements,
                out failureReason))
        {
            return false;
        }

        // Only the transfer burn. The planner's second node circularises about the parent at the
        // target's orbital radius, which is not a burn anyone flies once the target's SOI captures the
        // vessel; adding it made the panel's Δv (both burns) disagree with the node's (playtest
        // 2026-09-29: 1186.7 vs 826.9 for a low-orbit-to-moon transfer).

        // Select the first node (departure burn) — it has the earlier UT.
        // Nodes are sorted by UT after each add, so re-find node 1 by its field values rather
        // than assuming it landed at a particular index.
        //
        // This used to cycle SelectNext() while comparing the live selection against node 1 with
        // Math.Abs(...) < double.Epsilon for UT and plain == for the three Δv components.
        // double.Epsilon (~4.9e-324) is the smallest representable positive double, so that
        // "tolerance" was exact equality in every practical sense — and the AGENTS.md rule is to
        // never compare doubles with == at all. ManoeuvrePlan.IndexOfNode applies the same
        // relative-tolerance match the plan itself uses to re-find a node after every sort.
        var node1Index = ManoeuvrePlan.IndexOfNode(plan.Node1);
        if (node1Index >= 0)
            ManoeuvrePlan.SelectIndex(node1Index);

        waitTime = plan.WaitTime;
        totalDeltaV = System.Math.Abs(plan.Node1.DeltaVPrograde);
        PlannedTransferDepartureUt = plan.Node1.UniversalTime;
        LastHohmannPlan = plan;
        LastPlanWasCorrection = false;
        return true;
    }

    /// <summary>
    /// Plan 384: the planner result behind the last successful <see cref="TryPlanHohmannTo"/> (the relative inclination for the warning and the predicted closest
    /// approach), or null before one.
    /// </summary>
    public HohmannPlanToBodyResult? LastHohmannPlan { get; private set; }

    /// <summary>
    /// UT of the departure node the last successful <see cref="TryPlanHohmannTo"/> added, or null.
    /// Null again once that node is no longer in the plan (deleted, or burned and removed).
    /// </summary>
    public double? PlannedTransferDepartureUt
    {
        get
        {
            if (_plannedTransferDepartureUt is not double ut) return null;
            foreach (var n in ManoeuvrePlan.Nodes)
                if (System.Math.Abs(n.UniversalTime - ut) <= 1e-6 * System.Math.Max(1.0, System.Math.Abs(ut)))
                    return ut;
            return null;
        }
        private set => _plannedTransferDepartureUt = value;
    }

    private double? _plannedTransferDepartureUt;

    /// <summary>
    /// Plan 077: the primary vessel's resource summary (whole vessel and this stage, EC rate and
    /// times), built on demand from the current inventory and the last step's EC rates.
    /// </summary>
    public ResourceSummary BuildResourceSummary()
    {
        var summary = ResourceSummary.Build(PrimaryInventory, EcState, LastEcGenerationRate, LastEcDrawRate);
        return BuildJetAir() is { } jet ? summary.WithJetAir(jet) : summary;
    }

    /// <summary>
    /// Plan 369: the lowest air thrust fraction across the lit jets of the primary (each at the last step's air, ignoring the flame-out,
    /// so a flamed-out engine still reads how thin the air is) and how many are flamed out; null without a lit jet.
    /// </summary>
    /// <remarks>
    /// Plan 2361 (C): stays on the stock reader (<c>TryParseStockEngine</c>) on purpose: the stock jet curves (<c>velCurve</c>/<c>atmCurve</c>) apply to
    /// stock jets only; a DLL jet runs its own flameout (<see cref="ExternalEngineState"/>), which this rule must not touch.
    /// </remarks>
    public JetAirInfo? BuildJetAir()
    {
        if (_partCatalogueByName is null || World.Vessels.Count <= PrimaryVesselIndex)
            return null;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { } parts || entry.ActivatedPartIds is not { Count: > 0 } activated)
            return null;
        var conditions = new JetConditions(_lastAir.Mach, _lastAir.DensityRatio);
        var lit = 0;
        var flamed = 0;
        var lowest = double.PositiveInfinity;
        foreach (var part in parts)
        {
            if (part.PartName is null || !activated.Contains(part.PartInstanceId)
                || !_partCatalogueByName.TryGetValue(part.PartName, out var def)
                || !DemoEngineModule.TryParseStockEngine(def, ActiveEngines.IsSecondary(entry.EngineModes, part.PartInstanceId), out var spec)
                || spec is null
                || !((spec.UseVelCurve && spec.VelCurve is not null) || (spec.UseAtmCurve && spec.AtmCurve is not null)))
                continue;
            lit++;
            if (_jetFlamedOut.Contains(part.PartInstanceId))
                flamed++;
            var term = new JetEngineTerm(1.0, spec.UseVelCurve ? spec.VelCurve : null, spec.UseAtmCurve ? spec.AtmCurve : null, spec.FlowMultCap);
            lowest = System.Math.Min(lowest, JetThrust.AirScale(term, conditions));
        }
        return lit == 0 ? null : new JetAirInfo(lowest, lit, flamed);
    }

    /// <summary>
    /// Plan 077: estimated burn duration for a Δv magnitude with the current staging, from the
    /// same per-stage analysis the burn bar uses; null when it has no answer (no engines).
    /// </summary>
    public double? EstimateBurnDurationSeconds(double deltaVMagnitude) =>
        deltaVMagnitude > 1e-12
            ? FlightStageAnalysis.BurnDurationSeconds(GetOrRecomputeFlightAnalysis(), deltaVMagnitude)
            : 0.0;

    /// <summary>
    /// Speed in the current view frame: surface-relative, orbital (inertial about
    /// the attractor), or target-relative. Docking has no target yet, so it
    /// reports orbital speed and <paramref name="hasTarget"/> is false — the
    /// navball can swap this the moment a target exists.
    /// </summary>
    public bool TryGetPrimaryViewSpeed(out double speedMetresPerSecond, out bool hasTarget)
    {
        hasTarget = false;
        speedMetresPerSecond = 0;
        if (!TryGetPrimaryRelativeState(out var state, out var body))
            return false;

        switch (EffectiveViewMode)
        {
            case FlightViewMode.Surface:
            case FlightViewMode.Rover:
                // A rover's speedometer means ground speed, the same surface-relative subtraction
                // Surface mode already does — falling through to the `default` inertial-speed case
                // below would report the body's own rotation speed for a stationary parked rover.
                var surface = BodyFixedFrame.SurfaceVelocity(state.Position, body.RotationPeriod);
                speedMetresPerSecond = (state.Velocity - surface).Magnitude;
                return true;
            case FlightViewMode.Docking:
                if (TryTargetRelativeKinematics(out _, out var relSpeed, out _) && relSpeed is { } tgtSpeed)
                {
                    speedMetresPerSecond = tgtSpeed;
                    hasTarget = true;
                }
                else
                    speedMetresPerSecond = state.Velocity.Magnitude;
                return true;
            default:
                speedMetresPerSecond = state.Velocity.Magnitude;
                return true;
        }
    }

    /// <summary>
    /// Ambient static pressure at the primary vessel, in standard atmospheres; 0 in vacuum, without a primary vessel, or
    /// when its body has no atmosphere model. Read by the engine plume (plan 241) to widen the plume as the air thins.
    /// </summary>
    public double PrimaryAmbientPressureAtm
    {
        get
        {
            if (!TryGetPrimaryRelativeState(out var state, out var body))
                return 0;
            if (_atmospheresByBodyId is null || !_atmospheresByBodyId.TryGetValue(body.Id, out var atm))
                return 0;
            return AmbientPressureAtm(atm, state.Position.Magnitude);
        }
    }

    /// <summary>
    /// Ambient static pressure, atm, <paramref name="metresAboveVessel"/> along the radial from the primary vessel's reference point (negative below
    /// it). The plume of a nozzle that stands above or below the reference point reads the air at its own height (plan 301); 0 as
    /// <see cref="PrimaryAmbientPressureAtm"/> when there is no primary or no atmosphere.
    /// </summary>
    public double PrimaryAmbientPressureAtmAbove(double metresAboveVessel)
    {
        if (!TryGetPrimaryRelativeState(out var state, out var body))
            return 0;
        if (_atmospheresByBodyId is null || !_atmospheresByBodyId.TryGetValue(body.Id, out var atm))
            return 0;
        return AmbientPressureAtm(atm, System.Math.Max(0.0, state.Position.Magnitude + metresAboveVessel));
    }

    /// <summary>
    /// Sea-level altitude is <c>|r| − R</c> (the water plane / equatorial datum).
    /// Radar altitude is <c>|r| − contact</c>, where contact is dry ground or sea
    /// level, whichever is higher — so a pad on a coastal plateau does not read
    /// as "140 m above ground" just because the ocean is next door.
    /// </summary>
    public bool TryGetPrimaryAltitudes(out double radarMetres, out double seaLevelMetres)
    {
        radarMetres = 0;
        seaLevelMetres = 0;
        if (!TryGetPrimaryRelativeState(out var state, out var body))
            return false;
        if (body.EquatorialRadius is not double R || R <= 0)
        {
            seaLevelMetres = state.Position.Magnitude;
            radarMetres = seaLevelMetres;
            return true;
        }

        seaLevelMetres = state.Position.Magnitude - R;
        var bodyFixed = BodyFixedFrame.FromInertial(
            state.Position, body.RotationAngleAt(UniversalTime));
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bodyFixed);
        var contact = SurfaceQuery.ContactRadius(body, ElevationSampler, lat, lon);
        radarMetres = state.Position.Magnitude - contact;
        return true;
    }

    /// <summary>
    /// Build an immutable snapshot of the flight HUD state for the primary vessel.
    /// Returns null when there is no primary vessel. Never throws.
    /// Safe on the pad (zero body-relative velocity, degenerate r × v), in orbit, and when landed/crashed.
    ///
    /// Sign convention for heading/pitch/roll (aviation standard):
    /// - Heading: 0° = frame-forward direction, measured clockwise (when viewed from above) to vessel-forward.
    ///   90° = frame-right, 180° = frame-backward, 270° = frame-left.
    /// - Pitch: 0° = frame-horizontal, positive = nose-up, 90° = pointing at frame-up, negative = nose-down.
    /// - Roll: rotation about the vessel's own forward axis; 0° = level wings (vessel-up aligned with frame-up),
    ///   90° = right wing down, 180° = inverted, 270° = left wing down.
    /// </summary>
    public FlightHudSnapshot? BuildFlightHudSnapshot()
    {
var lapH = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        if (!TryGetPrimaryRelativeState(out var relState, out var body))
            return null;

        if (!TryGetPrimaryAltitudes(out var radarM, out var aslM))
            return null;

        if (!TryGetPrimaryViewSpeed(out var viewSpeed, out _))
            return null;

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.alt-speeds", ref lapH);
        // Plan 337: where the vessel is, and its height over the drawn terrain (not the sea-clamped radar altitude).
        double coordLat = 0, coordLon = 0, aboveTerrain = radarM;
        if (body.EquatorialRadius is double coordRadius && coordRadius > 0)
        {
            var coordFixed = BodyFixedFrame.FromInertial(relState.Position, body.RotationAngleAt(UniversalTime));
            var (cLat, cLon, cRadius) = BodyFixedFrame.ToSpherical(coordFixed);
            coordLat = cLat * 180.0 / System.Math.PI;
            coordLon = cLon * 180.0 / System.Math.PI;
            var (eLat, eLon, _) = BodyFixedFrame.ToElevationSpherical(coordFixed);
            aboveTerrain = ElevationSampler is { } coordSampler
                ? cRadius - SurfaceQuery.DrawnGroundRadius(body, coordSampler, eLat, eLon)
                : cRadius - coordRadius;
        }

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.coords-terrain", ref lapH);
        // Plan 386: the landing aids (airless bodies only), cached.
        var landingAids = LandingAids;

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.landing-aids", ref lapH);
        var effective = EffectiveViewMode;

        // EffectiveAttitude, not _controls.Attitude: the commanded quaternion can lag the real
        // orientation (ExternalSpin mutates _attitude without writing back to _controls), and when
        // attitude dynamics is unavailable EffectiveAttitude already falls back to _controls itself.
        // The navball must show where the craft actually points.
        // ControlAttitude (plan 089): the navball shows where the pilot's nose points, which for an SPH plane is
        // body -Y, not body +Z.
        var attitude = ControlAttitude;
        var targetVelocity = TargetRelativeVelocityOfVessel();
        var navRef = NavReference.Compute(relState.Position, relState.Velocity, attitude, effective,
            body.RotationPeriod, targetVelocity);
        if (TryTargetWorldDirection() is { } targetDir)
            navRef = navRef with { TargetDirection = targetDir };

        // Manoeuvre burn direction (plan 023d): the selected node's Δv as an inertial unit vector,
        // in the node's own orbital basis — see NodeBurnDirection for why not the current one.
        if (ManoeuvrePlan.SelectedIndex >= 0
            && NodeBurnDirection(ManoeuvrePlan.SelectedIndex) is { } burnDir)
            navRef = navRef with { ManoeuvreDirection = burnDir };

        // Heading / pitch / roll against the navball frame. The math is pure and lives in
        // NavReference so it is directly testable — see NavReference.HeadingPitchRoll for the sign
        // convention a navball renderer has to match.
        // The vessel's attitude expressed in the navball frame. A renderer cannot orient the ball
        // from the frame triad alone — that triad does not change when the craft rotates.
        var vesselRightWorld = attitude.Rotate(Vec3.UnitX).Normalized;
        var vesselUpWorld = attitude.Rotate(Vec3.UnitY).Normalized;
        var vesselForwardInFrame = NavReference.ToFrameLocal(
            navRef.VesselForward, navRef.Right, navRef.Up, navRef.Forward);
        var vesselUpInFrame = NavReference.ToFrameLocal(
            vesselUpWorld, navRef.Right, navRef.Up, navRef.Forward);

        var angles = NavReference.HeadingPitchRoll(
            vesselForward: navRef.VesselForward,
            vesselRight: vesselRightWorld,
            vesselUp: vesselUpWorld,
            frameForward: navRef.Forward,
            frameRight: navRef.Right,
            frameUp: navRef.Up);
        var headingDegrees = angles.HeadingDegrees;
        var pitchDegrees = angles.PitchDegrees;
        var rollDegrees = angles.RollDegrees;

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.navball", ref lapH);
        // Throttle from current controls.
        var throttle = _controls.Throttle;

        // TWR: thrust / (mass * g). Zero when mass or gravity is unknown, or engines are starved.
        double twr = 0;
        if (PrimaryInventory is { } inv && inv.TotalMassKg > 0 && !AreEnginesStarved)
        {
            var rm = relState.Position.Magnitude;
            if (rm > 0 && body.Mu > 0)
            {
                var g = body.Mu / (rm * rm);
                var thrust = ThrustAtRadiusNewtons(body.Id, rm) * throttle;
                // Plan 368: a jet's thrust is what the air and its spool give it (the last step's applied thrust), not its rated figure.
                if (_thruster?.JetTerms is not null)
                    thrust = AppliedThrustNewtons;
                // Plan 1519: a throttle-locked engine (a solid booster) burns whatever the throttle says, so the throttle-scaled
                // rated figure drops it (TWR 0.0 with the liquid engine shut down and both boosters firing). What the last step
                // really applied counts every burning engine; the larger of the two is the readout.
                else if (AppliedThrustNewtons > thrust)
                    thrust = AppliedThrustNewtons;
                twr = thrust / (inv.TotalMassKg * g);
            }
        }

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.twr", ref lapH);
        // Apsides: periapsis and apoapsis altitudes. Escaping flag when e >= 1 or a <= 0.
        double? apoAlt = null;
        double peAlt = 0;
        bool escaping = false;

        // Guard conditions from DebugOverlay.TryApsides:
        // - Not landed/crashed
        // - body.Mu > 0
        // - position not zero
        // - velocity not zero
        // - r × v not degenerate
        if (!IsLanded && !IsCrashed && body.Mu > 0 && relState.Position.SqrMagnitude > 0
            && relState.Velocity.SqrMagnitude > 0)
        {
            var crossMag = Vec3.Cross(relState.Position, relState.Velocity).SqrMagnitude;
            if (crossMag > 0)
            {
                try
                {
                    var el = TwoBody.ElementsFromState(body.Mu, relState);
                    var radius = body.EquatorialRadius ?? 0;
                    peAlt = TwoBody.PeriapsisRadius(el.SemiMajorAxis, el.Eccentricity) - radius;

                    if (el.Eccentricity >= 1.0 || el.SemiMajorAxis <= 0)
                    {
                        escaping = true;
                    }
                    else
                    {
                        apoAlt = TwoBody.ApoapsisRadius(el.SemiMajorAxis, el.Eccentricity) - radius;
                    }
                }
                catch (ArgumentException)
                {
                    // Degenerate state; leave apoAlt = null, peAlt = 0, escaping = false.
                }
            }
        }

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.apsides", ref lapH);
        // Stage info: remaining blocks and current-stage fuel fraction.
        var blockCount = FlightStagingOverview.RemainingStageBlockCount(PrimaryInventory);
        double fuelFraction = 0;
        var snapshotFeedTanks = GetActivatedFeedTankIndices();
        if (snapshotFeedTanks is not null && _thruster is not null && _thruster.PropellantMix.Count > 0
            && PrimaryInventory is not null)
        {
            // Plan 085: the tank group the running engines drop next, same rule as the stage-stack rows.
            var mixNames = new List<string>(_thruster.PropellantMix.Count);
            foreach (var entry in _thruster.PropellantMix)
                if (entry.Name != IntakeAir.ResourceName)   // plan 369: the intake buffer is not a fuel bar
                    mixNames.Add(entry.Name);
            fuelFraction = FlightStagingOverview.NextDropGroupFuelFraction(
                PrimaryInventory, snapshotFeedTanks, mixNames);
        }
        else if (_thruster is not null && _thruster.PropellantMix.Count > 0 && PrimaryInventory is not null)
        {
            // Fallback (no activated engines / no assembly): fuel fraction across all propellants in the mix
            double totalAmount = 0, totalMax = 0;
            foreach (var entry in _thruster.PropellantMix)
            {
                if (entry.Name == IntakeAir.ResourceName)
                    continue;
                foreach (var t in PrimaryInventory.Tanks)
                {
                    if (!string.Equals(t.Definition.Name, entry.Name, StringComparison.Ordinal))
                        continue;
                    if (t.FlowMode == ResourceFlowMode.NoFlow)
                        continue;
                    totalAmount += t.Amount;
                    totalMax += t.MaxAmount;
                }
            }
            if (totalMax > 0)
                fuelFraction = totalAmount / totalMax;
        }

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.fuel-fraction", ref lapH);
        // Per-stage stack rows (plan 051 Block 4): one per stage in firing order with counts of all
        // stageable parts (engines, decouplers, parachutes), fuel fraction, and the next-stage marker.
        IReadOnlyList<StageStackRow> stageStack = System.Array.Empty<StageStackRow>();
        if (_partCatalogueByName is not null && World.Vessels.Count > PrimaryVesselIndex
            && World.Vessels[PrimaryVesselIndex].AssemblyParts is { Count: > 0 } hudParts)
        {
            var nextStage = PrimaryInventory?.CurrentStage ?? 0;
            // Plan 1538: the names of the chute parts are read once per table (the table is replaced, never edited).
            if (!ReferenceEquals(_parachuteNamesSource, _parachuteDataByPartName) || _parachuteNamesSet is null)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                if (_parachuteDataByPartName is not null)
                    foreach (var name in _parachuteDataByPartName.Keys)
                        names.Add(name);
                _parachuteNamesSet = names;
                _parachuteNamesSource = _parachuteDataByPartName;
            }
            var parachutePartNames = _parachuteNamesSet;

            // Plan 391: the rows follow the part list, the lit and burning sets, the inventory, the chute states and the next stage; while none of them
            // is a new object (or a set of another size) the rows of the last frame are still right.
            var stackActivated = World.Vessels[PrimaryVesselIndex].ActivatedPartIds;
            var stackChutes = World.Vessels[PrimaryVesselIndex].ParachuteStates;
            var stackInventorySignature = TankSignature(PrimaryInventory);
            if (_stageStackCache is { } hit && ReferenceEquals(hit.Parts, hudParts) && hit.InventorySignature == stackInventorySignature
                && hit.ActivatedSignature == SetSignature(stackActivated) && hit.BurningSignature == SetSignature(_burningEnginePartIds)
                && hit.ChuteSignature == ChuteSignature(stackChutes) && hit.NextStage == nextStage)
            {
                stageStack = hit.Rows;
            }
            else
            {
                stageStack = StageStack.BuildStageStack(
                    hudParts, stackActivated, _burningEnginePartIds,
                    _partCatalogueByName, _decouplerPartNames, parachutePartNames, PrimaryInventory, nextStage,
                    parachuteStates: stackChutes);
                _stageStackCache = new StageStackCacheEntry(hudParts, stackInventorySignature, SetSignature(stackActivated), SetSignature(_burningEnginePartIds), ChuteSignature(stackChutes), nextStage, stageStack);
            }

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.stage-stack", ref lapH);
            // Merge flight stage analysis Δv into the stage stack rows (plan 061 §B)
            var analysis = GetOrRecomputeFlightAnalysis();
            if (analysis.Rows is { Count: > 0 })
            {
                var dvByStage = new Dictionary<int, double>();
                foreach (var row in analysis.Rows)
                    dvByStage[row.Stage] = row.DeltaVMetresPerSecond;

                // Plan 1540: the bar is the Δv left over the most this stage was seen to have (kept per stage for this vessel), so it moves with the readout.
                var dvVessel = World.Vessels[PrimaryVesselIndex].Pid;
                if (!string.Equals(dvVessel, _stageFullDvVessel, StringComparison.Ordinal))
                {
                    _stageFullDv.Clear();
                    _stageFullDvVessel = dvVessel;
                }
                var enriched = new List<StageStackRow>(stageStack.Count);
                foreach (var row in stageStack)
                {
                    var rowDv = dvByStage.TryGetValue(row.Stage, out var dv) ? dv : 0;
                    var full = _stageFullDv.TryGetValue(row.Stage, out var seen) ? seen : 0;
                    if (rowDv > full)
                    {
                        full = rowDv;
                        _stageFullDv[row.Stage] = rowDv;
                    }
                    enriched.Add(row with
                    {
                        DeltaVMetresPerSecond = rowDv,
                        DeltaVFraction = full > 0 ? System.Math.Clamp(rowDv / full, 0.0, 1.0) : null,
                    });
                }
                stageStack = enriched;
            }
        }

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.flight-analysis", ref lapH);
        // Compute surface and orbital speeds.
        double orbitalSpeed = relState.Velocity.Magnitude;

        // Plan 338: a body that does not turn (no period) has no surface motion to subtract; the speed over its ground is the whole velocity (it read 0 there before, so a rover driving on such a body showed a stopped speedometer).
        var surfaceSpeed = (relState.Velocity - BodyFixedFrame.SurfaceVelocity(relState.Position, body.RotationPeriod)).Magnitude;

        // Plan 259: climb rate, the radial component of the surface-relative velocity (positive up). A body that does not
        // turn has no surface motion to subtract.
        var surfaceRelativeVelocity = body.RotationPeriod.HasValue
            ? relState.Velocity - BodyFixedFrame.SurfaceVelocity(relState.Position, body.RotationPeriod.Value)
            : relState.Velocity;
        var radialDistance = relState.Position.Magnitude;
        var verticalSpeed = radialDistance > 0
            ? Vec3.Dot(surfaceRelativeVelocity, relState.Position) / radialDistance
            : 0.0;

        // Check if a directional hold is available (any mode except Current can produce a quaternion).
        var orbitalBasisDef = NavReference.OrbitalBasisDefined(relState.Position, relState.Velocity);
        var progradeDef = NavReference.ProgradeDefined(
            relState.Position, relState.Velocity, effective, body.RotationPeriod, targetRelativeVelocity: targetVelocity);

        // Manoeuvre burn direction for stability hold (plan 035).
        var manoeuvreDirection = GetManoeuvreBurnDirection(relState);

        var directionalAvailable = _holdMode != StabilityHoldMode.Current &&
                                   StabilityHold.TryResolve(
                                       _holdMode, navRef, orbitalBasisDef, progradeDef, attitude,
                                       navRef.TargetDirection,
                                       manoeuvreBurnDirection: manoeuvreDirection,
                                       surfaceSpeed: NavReference.ProgradeSpeed(relState.Position, relState.Velocity, effective, body.RotationPeriod, targetVelocity),
                                       landingBlend: effective == FlightViewMode.Surface || effective == FlightViewMode.Rover) is not null;

        TryTargetRelativeKinematics(out var targetDistance, out var targetRelSpeed, out var targetBodyDir);
        double? targetClosing = null;
        TargetApproachInfo? targetApproach = null;
        if (targetDistance is { } targetDelta && TryGetTargetRelativeMotion(out var deltaPosition, out var deltaVelocity))
        {
            targetClosing = targetDelta > 1e-9 ? -Vec3.Dot(deltaPosition, deltaVelocity) / targetDelta : 0.0;
            targetApproach = NextTargetApproach;
        }

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.hold-target", ref lapH);
        // Manoeuvre node info (plan 023d, Block 2; burn estimate plan 035).
        (double Prograde, double Normal, double Radial)? mnDv = null;
        double? mnUt = null;
        double? mnRemaining = null;
        double? burnDuration = null;
        double? burnCountdown = null;
        double? burnRemaining = null;
        double? burnOriginal = null;
        bool burnStagingRequired = false;
        bool burnActive = false;
        IReadOnlyList<FlightStageAnalysis.BurnStageShare>? burnShares = null;
        var burnShortfall = 0.0;
        if (ManoeuvrePlan.SelectedNode is { } selNode)
        {
            mnDv = (selNode.DeltaVPrograde, selNode.DeltaVNormal, selNode.DeltaVRadial);
            mnUt = selNode.UniversalTime;

            // Remaining Δv: from the node's current (scaled) components — the same mechanism
            // the node planner window uses. Always reflects the live remaining burn.
            mnRemaining = System.Math.Sqrt(
                selNode.DeltaVPrograde * selNode.DeltaVPrograde
                + selNode.DeltaVNormal * selNode.DeltaVNormal
                + selNode.DeltaVRadial * selNode.DeltaVRadial);

            // Burn estimate (plan 035, Block 1): duration, countdown, staging flag.
            var plannedMag = System.Math.Sqrt(
                selNode.DeltaVPrograde * selNode.DeltaVPrograde
                + selNode.DeltaVNormal * selNode.DeltaVNormal
                + selNode.DeltaVRadial * selNode.DeltaVRadial);
            if (plannedMag > 1e-12
                && _thruster is not null
                && World.Vessels.Count > PrimaryVesselIndex
                && World.Vessels[PrimaryVesselIndex].Inventory is ResourceInventory burnInv)
            {
                // Use feed-section capacity (plan 061 §B) instead of AllVessel
                var feedTanks = GetActivatedFeedTankIndices();
                var estimate = BurnEstimate.Compute(_thruster, burnInv, plannedMag, feedTanks);
                // Stage-aware duration (each stage with its own Isp, flow and mass); the
                // single-thruster estimate is the fallback when the analysis has no rows.
                var stagedDuration = FlightStageAnalysis.BurnDurationSeconds(
                    GetOrRecomputeFlightAnalysis(), plannedMag);
                var durationSeconds = stagedDuration ?? estimate.DurationSeconds;
                burnDuration = durationSeconds;
                // Plan 385: the same split, stage by stage, for the burn bar and the timer arc (the Δv still to fly, so a staging in mid-burn re-splits it).
                burnShares = FlightStageAnalysis.BurnStageShares(GetOrRecomputeFlightAnalysis(), plannedMag, out burnShortfall);
                // Staging is needed when the stage flying the burn cannot supply the remaining Δv. The
                // single-thruster estimate mixes every lit engine's Isp (including spent ones still
                // attached), so it can claim staging is required for a burn one stage covers; use the
                // same per-stage analysis the bars use so the cue and the bars cannot disagree.
                var burnAnalysis = GetOrRecomputeFlightAnalysis();
                burnStagingRequired = burnAnalysis.Rows is { Count: > 0 }
                    ? plannedMag > FlightStageAnalysis.ActiveStageDeltaV(burnAnalysis) * 1.001 + 0.5
                    : estimate.StagingRequired;
                var burnStartUt = BurnEstimate.BurnStartUniversalTime(
                    selNode.UniversalTime, durationSeconds);
                burnCountdown = burnStartUt - World.UniversalTime;
            }
        }

        // Burn execution state (plan 035, Block 2).
        // During an active burn, the bar reads from the node's scaled components (remaining)
        // vs the stored original components (full width). Same mechanism as the node planner.
        // Plan 435: a burn paused by cutting the throttle keeps showing its progress while the node is as the burn left it.
        if (_burnPaused && !PausedBurnValid())
            _burnPaused = false;
        if (_burnExecution.IsActive || _burnPaused)
        {
            burnActive = true;
            burnRemaining = mnRemaining;
            burnOriginal = System.Math.Sqrt(
                _burnOriginalPro * _burnOriginalPro
                + _burnOriginalNormal * _burnOriginalNormal
                + _burnOriginalRadial * _burnOriginalRadial);
        }

Periapsis.Sim.Diagnostics.FrameProfiler.Lap("hud.manoeuvre", ref lapH);
        return new FlightHudSnapshot
        {
            Situation = PrimarySituation(),
            ScienceSituationNow = CurrentScienceSituation(),
            BodyName = TryGetPrimaryRelativeState(out _, out var hudBody) ? hudBody.ShownName : null, // plan 2353: HudText only
            BiomeDisplayName = CurrentBiome?.DisplayName,
            RadarAltitudeMetres = radarM,
            LatitudeDegrees = coordLat,
            LongitudeDegrees = coordLon,
            AboveTerrainMetres = aboveTerrain,
            SuicideBurn = AgedBurn(landingAids.Burn, landingAids.UniversalTime, UniversalTime), // plan 1551: the countdown runs with the clock between recomputations
            LandingSeconds = landingAids.Burn is not null && landingAids.Current is { } landingSpot ? landingSpot.UniversalTime - UniversalTime : null,
            SeaLevelAltitudeMetres = aslM,
            SurfaceSpeedMetresPerSecond = surfaceSpeed,
            VerticalSpeedMetresPerSecond = verticalSpeed,
            OrbitalSpeedMetresPerSecond = orbitalSpeed,
            TargetRelativeSpeedMetresPerSecond = targetRelSpeed,
            TargetDistanceMetres = targetDistance,
            TargetDirectionBodyFrame = targetBodyDir,
            TargetKind = targetDistance is null ? TargetKind.None : TargetKind,
            TargetName = targetDistance is null ? null : TargetName,
            TargetWaypointSurfaceMetres = targetDistance is null ? null : TargetWaypointReach()?.SurfaceMetres,
            TargetWaypointRangeMetres = targetDistance is null ? null : TargetWaypointReach()?.RangeMetres,
            TargetClosingSpeedMetresPerSecond = targetClosing,
            TargetClosestApproachMetres = targetApproach?.LabelDistanceMetres,
            TargetClosestApproachSeconds = targetApproach is { } approach ? approach.UniversalTime - UniversalTime : null,
            PadRendezvous = targetDistance is null ? null : PadRendezvousNow(),
            PadRendezvousUniversalTime = UniversalTime,
            CanDock = TargetVesselIndex is not null
                && targetDistance is { } d
                && targetRelSpeed is { } v
                && d <= DockMaxDistanceMetres
                && v <= DockMaxRelSpeedMetresPerSecond,
            HeadingDegrees = headingDegrees,
            PitchDegrees = pitchDegrees,
            RollDegrees = rollDegrees,
            Throttle = throttle,
            ThrustToWeightRatio = twr,
            ApoapsisAltitudeMetres = apoAlt,
            PeriapsisAltitudeMetres = peAlt,
            Escaping = escaping,
            RcsEnabled = RcsEnabled,
            StabilityAssistEnabled = StabilityAssistEnabled,
            SasUnavailable = !SasAvailable,
            SasRefusal = SasRefusal,
            SasModesLimited = SasModesLimited,
            SasServiceLevel = SasServiceLevel,
            BrakesOn = BrakesApplied,
            ActionGroupsOn = ActionGroupsOn(),
            GearDown = GearDown,
            LightsOn = LightsOn,
            ControlLostReason = ControlLostReason,
            CrewDimming = CrewDimming,
            GForce = GMeterG,
            GToleranceG = CrewLowestSustainableG,
            EffectiveViewMode = effective,
            RemainingStageBlockCount = blockCount,
            CurrentStageFuelFraction = fuelFraction,
            StageStack = stageStack,
            NavReference = navRef,
            VesselForwardInFrame = vesselForwardInFrame,
            VesselUpInFrame = vesselUpInFrame,
            ActiveHoldMode = _holdMode,
            DirectionalHoldAvailable = directionalAvailable,
            ManoeuvreNodeDeltaV = mnDv,
            ManoeuvreNodeUt = mnUt,
            ManoeuvreNodeRemainingDeltaV = mnRemaining,
            ManoeuvreNodeCount = ManoeuvrePlan.Count,
            ManoeuvreNodeSelectedIndex = ManoeuvrePlan.SelectedIndex,
            BurnDurationSeconds = burnDuration,
            BurnCountdownSeconds = burnCountdown,
            BurnRemainingDeltaV = burnRemaining,
            BurnOriginalDeltaV = burnOriginal,
            BurnStagingRequired = burnStagingRequired,
            BurnActive = burnActive,
            BurnActiveStageDeltaV = FlightStageAnalysis.ActiveStageDeltaV(_flightAnalysisCache),
            CraftTotalDeltaV = _flightAnalysisCache.CraftTotalDeltaVMetresPerSecond,
            BurnStageShares = burnShares,
            BurnShortfallDeltaV = burnShortfall,
        };
    }

    /// <summary>
    /// Body-fixed pad position at stock <c>LaunchPadLevel1</c> coordinate.
    /// </summary>
    public static Vec3 ResolvePadBodyFixedPosition(
        BodyRecord body,
        BodyElevationSampler? elevationSampler = null)
    {
        if (body.EquatorialRadius is not double R || R <= 0)
            throw new ArgumentException(
                "ResolvePadBodyFixedPosition requires BodyRecord.EquatorialRadius > 0.",
                nameof(body));

        // Plan 2332 (slice H): the body's own space centre (PadGeodetic), the stock pad on the stock home body.
        var (padLatitude, padLongitude) = PadGeodetic(body);
        var lat = padLatitude * System.Math.PI / 180.0;
        var lon = padLongitude * System.Math.PI / 180.0;
        // Place at the pad's geodetic (lat, lon). Sample height with the mesh/UV
        // longitude so the deck sits on the painted plateau, not a texel 90° away.
        var dir = BodyFixedFrame.ToCartesian(lat, lon, 1.0);
        var (elat, elon, _) = BodyFixedFrame.ToElevationSpherical(dir);
        var ground = elevationSampler is null
            ? R
            : SurfaceQuery.GroundRadius(body, elevationSampler, elat, elon);
        return BodyFixedFrame.ToCartesian(lat, lon, ground + StockPadHeightAbovePlateauMetres);
    }

    /// <summary>
    /// Runway threshold (the <c>End09</c> marker of <c>RunwayLevel3</c>) and its far end.
    /// <para>
    /// MEASURED, not derived. Two earlier attempts to compute these from docs/17's tables were
    /// wrong in different ways — first by composing the <c>Runway</c> facility node instead of its
    /// spawn marker (~1.1 km out), then by inheriting §7.3's <c>[P]</c> "+x is east" assumption,
    /// which is off by the same 90° longitude-convention slip <c>BodyFixedFrame</c>'s own remarks
    /// warn about. These come from reading the built site in the running editor: each marker's
    /// composed site-frame offset put through the live <c>KSC_Site</c> transform, into the body
    /// transform's local frame, and out as body-fixed. The method is self-checking — run on the
    /// pad marker it returns lat −0.096910, lon −74.557676, reproducing
    /// <see cref="StockPadLatitudeDegrees"/>/<see cref="StockPadLongitudeDegrees"/> to 2e-6, and
    /// the two ends come out 2427.4 m apart against docs/17 §7.1's tabulated 2427.8 m.
    /// </para>
    /// <para>
    /// CORRECTION (plan 059): the measurement above was taken on a site turned 90° by an arbitrary
    /// mesh tangent in the anchor placement, so the strip came out north–south and this remark used
    /// to set docs/17 §7.1's "east–west from End09/End27" aside. §7.1 was right. With the site yawed
    /// +90° about the pad (a yaw plan 294 later replaced by the shared <c>SpaceCentreSiteFrame</c> basis; measured after: End09
    /// → End27 heading 090.0°, VAB → pad 090.0°), these values are the earlier measurement's
    /// offsets from the pad rotated by exactly +90° (clockwise seen from above) in the local
    /// east/north plane — an exact transform of a 2e-6° measurement, rather than a re-read of the
    /// float32 mesh positions, which came out ~7 % short. The strip is 2427 m long either way.
    /// Previously: threshold (−0.264044, −74.605035), far end (−0.032262, −74.605128).
    /// </para>
    /// </summary>
    public const double StockRunwayLatitudeDegrees = -0.049551;

    /// <summary>Runway threshold longitude — see <see cref="StockRunwayLatitudeDegrees"/>.</summary>
    public const double StockRunwayLongitudeDegrees = -74.724810;

    /// <summary>Far end of the strip (<c>End27</c>), used only to aim the craft along it.</summary>
    public const double StockRunwayFarEndLatitudeDegrees = -0.049458;

    /// <summary>Far end longitude — see <see cref="StockRunwayFarEndLatitudeDegrees"/>.</summary>
    public const double StockRunwayFarEndLongitudeDegrees = -74.493028;

    /// <summary>
    /// How far below <see cref="PadBodyFixedPosition"/> the runway threshold sits (measured:
    /// 600140.125 − 600138.125).
    /// <para>
    /// Expressed relative to the pad rather than to sampled terrain because the space centre is
    /// anchored to the pad, not to the heightmap: <c>SpaceCenterController</c> positions the site
    /// so the pad's spawn marker lands exactly on the sim's pad position, and every other building
    /// follows from there. Deriving this from ground elevation put the craft 20 m under.
    /// </para>
    /// <para>
    /// Note it is NOT simply the two markers' site-frame height difference (−4.76 m): the site is
    /// a flat plane laid tangent at the pad, so a point 1.8 km away rides about 2.8 m above the
    /// sphere it is tangent to. The measured 2.0 m already contains that curvature.
    /// </para>
    /// </summary>
    public const double StockRunwayDropBelowPadMetres = 2.000;

    /// <summary>
    /// Extra clearance above the runway surface so the craft settles onto it rather than starting
    /// intersecting it. Small — wheels only need to fall a few centimetres.
    /// <para>
    /// Plan 088: a runway spawn now stands the craft on its own up (assembly +Y, or its wheels' down), so
    /// the runway path applies <see cref="AftClearance"/> exactly as the pad does (or the collision-sphere
    /// clearance when the wheels turned the craft off assembly +Y), and this constant is only the
    /// settling gap on top of that.
    /// </para>
    /// <para>
    /// <b>Briefly raised to 3.0 m on 2026-09-24 and reverted the same day.</b> The reasoning was that
    /// this constant is a craft's whole allowance for its own aft extent, since the runway path then applied
    /// no <see cref="AftClearance"/> (it does now, plan 088). Measured in the editor, that changed nothing: the craft is landed
    /// at spawn, so the surface hold re-pins it every frame and the spawn height is overwritten
    /// immediately. The real cause was <see cref="PinToRadius"/> and the 039c wheeled hold (deleted by plan 068)
    /// placing the craft's <i>root</i> on the contact radius with no aft clearance — see those two.
    /// Recorded because the wrong fix is a plausible one and someone will reach for it again.
    /// </para>
    /// </summary>
    public const double RunwaySpawnClearanceMetres = 0.5;

    /// <summary>
    /// Body-fixed runway position, on the terrain at
    /// <see cref="StockRunwayLatitudeDegrees"/>/<see cref="StockRunwayLongitudeDegrees"/>.
    /// </summary>
    public static Vec3 ResolveRunwayBodyFixedPosition(
        BodyRecord body,
        BodyElevationSampler? elevationSampler = null)
    {
        var padRadius = ResolvePadBodyFixedPosition(body, elevationSampler).Magnitude;
        // Plan 2332 (slice H): the runway is part of the space centre's site, so it turns with the pad (TurnToPad).
        return TurnToPad(body, RunwayPoint(
            StockRunwayLatitudeDegrees,
            StockRunwayLongitudeDegrees,
            padRadius - StockRunwayDropBelowPadMetres + RunwaySpawnClearanceMetres));
    }

    /// <summary>
    /// Body-fixed heading a runway spawn faces: along the strip, from the threshold toward the far
    /// end. Both endpoints are measured (see <see cref="StockRunwayLatitudeDegrees"/>), so this
    /// needs no compass convention — it is simply the direction from one to the other, levelled.
    /// </summary>
    public static Vec3 ResolveRunwayNoseBodyFixed(Vec3 runwayBodyFixedPosition, BodyRecord? body = null)
    {
        // Plan 2332 (slice H): the far end turns with the pad as the threshold does (TurnToPad); a null body is the stock site.
        var farEnd = RunwayPoint(
            StockRunwayFarEndLatitudeDegrees,
            StockRunwayFarEndLongitudeDegrees,
            runwayBodyFixedPosition.Magnitude);
        if (body is not null)
            farEnd = TurnToPad(body, farEnd);

        var along = farEnd - runwayBodyFixedPosition;
        var radialOut = runwayBodyFixedPosition.Normalized;
        var level = along - radialOut * Vec3.Dot(along, radialOut);
        return level.SqrMagnitude > 1e-12 ? level.Normalized : Vec3.UnitX;
    }

    private static Vec3 RunwayPoint(double latitudeDegrees, double longitudeDegrees, double radius) =>
        BodyFixedFrame.ToCartesian(
            latitudeDegrees * System.Math.PI / 180.0,
            longitudeDegrees * System.Math.PI / 180.0,
            radius);

    /// <summary>
    /// Create a free-play session: circular orbit on <paramref name="bodyId"/> at
    /// <paramref name="altitudeAboveSurface"/> using the provided craft, else a probe.
    /// Pass <paramref name="spawnOnPad"/> to start parked at the resolved pad instead.
    /// Bodies must come from <paramref name="bodiesConfigText"/> (stock extraction).
    /// </summary>
    public static DemoFreePlaySession Create(
        int bodyId = DefaultBodyId,
        double altitudeAboveSurface = DefaultAltitudeMetres,
        string? bodiesConfigText = null,
        bool spawnOnPad = false,
        BodyElevationSampler? elevationSampler = null,
        string? externalCraftPath = null,
        PartCatalogue? externalPartCatalogue = null,
        IReadOnlyDictionary<string, double>? externalResourceDensities = null,
        Periapsis.Data.Physics.PhysicsConfig? physicsConfig = null,
        Data.Parts.DragCubeSet? dragCubes = null,
        bool suppressProbeFallback = false,
        Vec3? surfaceSpawnBodyFixed = null,
        Vec3? surfaceSpawnNoseBodyFixed = null,
        Data.Localization.LocalizationDictionary? localization = null,
        double startUniversalTime = 0,
        bool allowInstallPhysicsFallback = true,
        PartModelData? partModels = null)
    {
        if (string.IsNullOrEmpty(bodiesConfigText))
            throw new ArgumentException(
                "bodiesConfigText is required (generate from stock via StockBodyConfigGenerator).",
                nameof(bodiesConfigText));
        // Plan 2293: a direct start from a craft file (the -craft argument, a harness, a test) with a part the install does not hold is refused, as the
        // original game refuses it; it is not flown without the part. The hub's launch is refused earlier, by its launch check.
        if (!string.IsNullOrEmpty(externalCraftPath) && externalPartCatalogue is not null && File.Exists(externalCraftPath))
            CraftMissingParts.ThrowIfMissing(CraftMissingParts.NamesMissing(CraftDocument.Parse(File.ReadAllText(externalCraftPath)), externalPartCatalogue));

        var cat = BodyCatalogueConfig.Parse(bodiesConfigText);
        var createClock = System.Diagnostics.Stopwatch.StartNew();
        var createLaps = new List<string>();
        void CreateLap(string name)
        {
            createLaps.Add(name + " " + createClock.ElapsedMilliseconds);
            createClock.Restart();
        }
        var bodies = cat.ToList();
        string bodiesSource = "<generated>";

        // Build aero + control data from PartCatalogue (if available). Everything here is keyed by
        // part name and joined against the *vessel's* parts at step time — see StepPowered. Summing
        // any of it across the whole catalogue would give one craft the authority of every part in
        // the game, which is what the first cut of 021d did with reaction wheels.
        var atmospheresByBodyId = cat.Atmospheres;
        IReadOnlyDictionary<string, Data.Parts.PartDragCubes>? dragCubesByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.LiftingSurfaceEntry>? liftingSurfacesByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.ParachuteEntry>? parachuteDataByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.ReactionWheelData.TorquePerAxis>? reactionWheelsByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.RcsData.RcsEntry>? rcsByPartName = null;
        IReadOnlyDictionary<string, IReadOnlyList<Data.Parts.GimbalSpec>>? gimbalsByPartName = null;
        IReadOnlyDictionary<string, double>? maxThrustByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.DragCube>? partExtentsByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.WheelSpec>? wheelsByPartName = null;

        // Electrical system joins: solar panels, batteries, and EC consumers keyed by part name.
        IReadOnlyDictionary<string, Data.Parts.SolarPanelEntry>? solarPanelsByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.BatteryEntry>? batteriesByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.EcConsumerEntry>? ecConsumersByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.GeneratorEntry>? generatorsByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.CommandModuleEntry>? commandModulesByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.ReactionWheelEcEntry>? reactionWheelEcByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.AlternatorEntry>? alternatorsByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.SasModuleEntry>? sasModulesByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.ActiveRadiatorEcEntry>? activeRadiatorsByPartName = null;
        HashSet<string>? decouplerPartNames = null;
        HashSet<string>? launchClampPartNames = null;
        IReadOnlyDictionary<string, Data.Parts.AblatorEntry>? ablatorsByPartName = null;
        Data.Parts.EvaChuteSpec? evaChuteSpec = null;
        IReadOnlyDictionary<string, Data.Parts.PartLadders>? laddersByPartName = null;
        IReadOnlyDictionary<string, Data.Parts.PartAirlock>? airlocksByPartName = null;
        IReadOnlyDictionary<string, Data.Robotics.RoboticJointGeometry>? roboticGeometryByPartName = null;
        IReadOnlyDictionary<string, Data.Geometry.Vec3d[]>? hullPointsByPartName = null;
        IReadOnlyDictionary<string, Data.Geometry.Vec3d[]>? deployedHullsByPartName = null;

        string? rcsResolutionFailure = null;
        if (externalPartCatalogue is { } catalogue && catalogue.Parts.Count > 0)
        {
            liftingSurfacesByPartName = Data.Parts.LiftingSurfaceData
                .Build(catalogue.Parts).Entries.ToDictionary(e => e.PartName, StringComparer.Ordinal);
            parachuteDataByPartName = Data.Parts.ParachuteData
                .Build(catalogue.Parts).Entries.ToDictionary(e => e.PartName, StringComparer.Ordinal);
            reactionWheelsByPartName = Data.Parts.ReactionWheelData.BuildByPartName(catalogue.Parts);
            ablatorsByPartName = Data.Parts.AblatorData.BuildByPartName(catalogue.Parts);
            if (Data.Parts.EvaChuteSpec.TryRead(catalogue.Parts, out var evaChute))
                evaChuteSpec = evaChute;

            CreateLap("part data (lifting, parachutes, wheels, ablators)");
            // Plan 214: the climbable boxes of the part models (docs/28), plan 362: the hatches, plan 029: the RCS thruster directions. All three read the part models of the install named by the
            // environment variable (without it nothing can be grabbed or resolved). Plan 420: a head that preloaded them hands them in (PartModelData, the same for every session of the install);
            // otherwise they are read here, the three at once with ParallelStartup and the models they share extracted once.
            var models = partModels ?? PartModelData.Build(catalogue.Parts, InstallRootSetting,ParallelStartup, PartModelData.MeshBoxWanted(dragCubes));
            laddersByPartName = models.Ladders;
            airlocksByPartName = models.Airlocks;
            roboticGeometryByPartName = models.Robotics;
            hullPointsByPartName = models.HullPoints is { } modelHulls
                ? new Data.Parts.ScaledPartTable<Data.Geometry.Vec3d[]>(modelHulls, Data.Parts.ScaledPartTable<Data.Geometry.Vec3d[]>.ScaleHull) // plan 2168: a rescaled part's hull at its size
                : null;
            rcsByPartName = models.Rcs;
            rcsResolutionFailure = models.RcsFailure;
            CreateLap("RCS directions");
            gimbalsByPartName = Data.Parts.EnginePartData.BuildByPartName(catalogue.Parts);
            CreateLap("engine part data (gimbals)");

            // Wheel module data (plan 039c).
            wheelsByPartName = Data.Parts.WheelPartData.BuildByPartName(catalogue.Parts);
            CreateLap("wheel data");

            // Max thrust per engine part, for apportioning gimbal mount thrust shares.
            var thrustMap = DemoEngineModule.BuildMaxThrustByPartName(catalogue.Parts);
            maxThrustByPartName = thrustMap.Count > 0 ? thrustMap : null;
            CreateLap("max thrust by part");

            // Drag cubes. The authoritative source is PartDatabase.cfg (498 parts, joining 351 of
            // the 358 stock parts) — supplied by the caller as `dragCubes`. Only 33 stock parts
            // carry an inline DRAG_CUBE node in their own .cfg, so building the join from those
            // alone (as this session did before) leaves ~90% of every craft with no drag data,
            // which reads in-game as "the atmosphere does nothing". Inline cubes are still merged
            // in for the handful of parts PartDatabase.cfg does not cover.
            var dragCubeByPartName = new Dictionary<string, Data.Parts.PartDragCubes>(StringComparer.Ordinal);
            if (dragCubes is not null)
            {
                foreach (var pair in Periapsis.Sim.Aero.VesselAeroSampler.ResolveByPartName(dragCubes))
                    dragCubeByPartName[pair.Key] = pair.Value;
            }

            foreach (var def in catalogue.Parts)
            {
                var cubes = def.TryGetDragCubes();
                if (cubes is { Count: > 0 } && !dragCubeByPartName.ContainsKey(def.JoinKey))
                    dragCubeByPartName[def.JoinKey] = new Data.Parts.PartDragCubes($"part://{def.Name}", cubes);
            }

            // The first cube doubles as the part's extent for MomentOfInertia's 021c shape term.
            var extentByPartName = new Dictionary<string, Data.Parts.DragCube>(StringComparer.Ordinal);
            foreach (var pair in dragCubeByPartName)
            {
                if (pair.Value.Cubes.Count > 0)
                    extentByPartName[pair.Key] = pair.Value.Cubes[0];
            }

            // Plan 490: a part with no stored cube (the table marks the NERV, the engine plates and the service modules procedural) had no box, so the ground and the inertia took it for a point at
            // its origin and the NERV's bell sank into the ground; and the second-model Reliant, Swivel and Poodle carry the first model's stale cube, 0.8 to 1.2 m short. Their box is the extent
            // of the drawn mesh (only the box: it is not given a drag cube).
            if (models.MeshBoxes is { Count: > 0 } meshBoxes)
                Data.Parts.PartMeshBounds.MergeInto(extentByPartName, meshBoxes);

            // Plan 2184: a part a DLL module rescaled (TweakScale) is sampled with its drag cube at its size (its B9 key carries the ratio, PartExtentKey.WithSize).
            dragCubesByPartName = new Data.Parts.ScaledPartTable<Data.Parts.PartDragCubes>(dragCubeByPartName, Data.Parts.ScaledPartTable<Data.Parts.PartDragCubes>.ScalePartCubes);
            // Plan 2168: a part a DLL module rescaled (TweakScale) has its stock box at its size (the part's extent key carries the ratio, PartExtentKey.WithSize).
            partExtentsByPartName = new Data.Parts.ScaledPartTable<Data.Parts.DragCube>(extentByPartName, Data.Parts.ScaledPartTable<Data.Parts.DragCube>.ScaleBox);
            CreateLap("drag cube and extent joins");

            // Electrical joins: solar panels, batteries, and EC consumers, keyed by part name.
            // Plan 2095: a head's preload (PartModelData) already read the panels' fans and surfaces and the deployed hulls beside the other model reads; without one they are built here, as before.
            if (models.SolarPanels is { } preSolar && models.DeployedHulls is { } preHulls
                && InstallRootSetting is { Length: > 0 })
            {
                // Plan 1617 (mod branch): panels a native mod supplies are dropped from the table (a pure key removal, so it equals dropping them before the fans and surfaces were read).
                solarPanelsByPartName = Periapsis.Sim.World.ExternalModules.WithoutSuppliedSolar(preSolar, catalogue.Parts);
                deployedHullsByPartName = preHulls;
                CreateLap("solar panels and deployed hulls (preloaded)");
            }
            else
            {
                solarPanelsByPartName = Data.Parts.SolarPanelData.BuildByPartName(catalogue.Parts);
                CreateLap("solar panel data");
                if (InstallRootSetting is { Length: > 0 } solarInstallRoot)
                    solarPanelsByPartName = Data.Parts.PanelTransformFan.WithFans(solarPanelsByPartName, catalogue.Parts, solarInstallRoot);
                CreateLap("panel fans");
                solarPanelsByPartName = Periapsis.Sim.World.ExternalModules.WithoutSuppliedSolar(solarPanelsByPartName, catalogue.Parts); // plan 1617
                if (InstallRootSetting is { Length: > 0 } surfaceInstallRoot)
                    solarPanelsByPartName = Data.Parts.SunCatcherSurface.WithSurfaces(solarPanelsByPartName, catalogue.Parts, surfaceInstallRoot, DeployedSurfacePose.Of);
                CreateLap("sun catcher surfaces");
                // Plan 1707, generalised by plan 1710: the hull of every deployable part (a deploy clip: panels, antennas, radiators, legs, bay doors) at its deployed end. The shade
                // takes it as a blocker while the part is past the halfway point of its transition toward extended, built once here.
                if (InstallRootSetting is { Length: > 0 } hullInstallRoot)
                    deployedHullsByPartName = Data.Parts.PartHullPoints.BuildDeployed(
                        catalogue.Parts.Where(part => Data.Parts.DeployAnimationData.TryParse(part, out _)).ToList(), hullInstallRoot, DeployedSurfacePose.Of);
                CreateLap("deployed hulls");
            }
            batteriesByPartName = Data.Parts.BatteryData.BuildByPartName(catalogue.Parts);
            ecConsumersByPartName = Data.Parts.EcConsumerData.BuildByPartName(catalogue.Parts);
            generatorsByPartName = Data.Parts.GeneratorData.BuildByPartName(catalogue.Parts);
            commandModulesByPartName = Data.Parts.CommandModuleData.BuildByPartName(catalogue.Parts);
            reactionWheelEcByPartName = Data.Parts.ReactionWheelEcData.BuildByPartName(catalogue.Parts);
            alternatorsByPartName = Data.Parts.AlternatorData.BuildByPartName(catalogue.Parts);
            sasModulesByPartName = Data.Parts.SasModuleData.BuildByPartName(catalogue.Parts);
            activeRadiatorsByPartName = Data.Parts.ActiveRadiatorEcData.BuildByPartName(catalogue.Parts);

            // Decoupler/clamp part names (plan 045 Phase B).
            // Plan 634: the set also knows which of them let fuel through by the config's default (a saved vessel that says nothing about crossfeed).
            var decouplerNames = new PartCrossfeed.DecouplerNameSet(catalogue.Parts.Where(PartStagingEligibility.IsDecouplerOrClamp));
            decouplerPartNames = decouplerNames.Count > 0 ? decouplerNames : null;

            // Plan 078: the launch clamp subset of the above, by its own module (decouplers do not count).
            var clampNames = new HashSet<string>(
                Data.Parts.LaunchClampData.BuildByPartName(catalogue.Parts).Keys, StringComparer.Ordinal);
            launchClampPartNames = clampNames.Count > 0 ? clampNames : null;
        }

        CreateLap("remaining part data");
        // Physics.cfg: prefer the caller's (the Unity host knows its own content root), falling back
        // to the install-path environment variable the test tools already set. Note this is only used
        // for aero scalars — attitude dynamics no longer silently switches itself off when it is
        // absent, which is how the first cut of 021d could look wired-up and do nothing.
        var loadedPhysics = physicsConfig;
        if (loadedPhysics is null && allowInstallPhysicsFallback)
        {
            var installRoot = InstallRootSetting;
            if (!string.IsNullOrEmpty(installRoot))
            {
                // Physics.cfg sits in the root of the install, not in GameData.
                var physPath = System.IO.Path.Combine(installRoot, "Physics.cfg");
                try
                {
                    loadedPhysics = Periapsis.Data.Physics.PhysicsConfig.ParseFile(physPath);
                }
                catch (System.IO.IOException)
                {
                }
                catch (System.FormatException)
                {
                }
            }
        }

        if (!bodies.Any(b => b.Id == bodyId))
            throw new InvalidOperationException($"Body id {bodyId} not in catalogue.");

        var body = bodies.First(b => b.Id == bodyId);
        var padPosition = ResolvePadBodyFixedPosition(body, elevationSampler);

        // A surface spawn away from the pad (the runway) places the craft at its own body-fixed
        // point and keeps PadBodyFixedPosition pointing at the real pad, so the deck footprint
        // test correctly reports "not on the deck" out there rather than dragging the craft back.
        var spawnPosition = surfaceSpawnBodyFixed ?? padPosition;
        var onPadDeck = surfaceSpawnBodyFixed is null;
        var positions = HasAnyEphemeris(bodies)
            ? BodyPropagator.ComputePositions(bodies, universalTime: startUniversalTime)
            : BodyLayout.DemoLayout(bodies);
        var velocities = HasAnyEphemeris(bodies)
            ? BodyPropagator.ComputeVelocities(bodies, universalTime: startUniversalTime)
            : null;
        var world = new SimWorld(bodies, positions, universalTime: startUniversalTime, velocities);
        CreateLap("world");

        string? craftSource = null;
        var thruster = DemoEngineModule.CreateFallbackThruster();
        var aftClearance = 0.0;

        // Plan 1795: a craft's part-scale probe runs a throwaway part's modules (their Start too) while the craft loads, before the first step
        // gives the layer its bodies. The hub and the editor give them before a flight (SupplySceneBodies); a flight started on its own did not,
        // and a curved solar panel's Start read a null body. The same list the step gives follows (EnsureExternalHosts).
        if (ExternalModules.Provider is { } craftProvider && !string.IsNullOrEmpty(externalCraftPath))
            craftProvider.SupplySceneBodies(ExternalBodiesOf(world, body.Name));
        TryAddCraftFromFile(
            world, body, spawnPosition, spawnOnPad, altitudeAboveSurface,
            externalCraftPath, externalPartCatalogue, externalResourceDensities,
            ref thruster, ref aftClearance, ref craftSource, localization, dragCubesByPartName);

        // Probe fallback when no craft files available (skipped for Space Center entry).
        if (!suppressProbeFallback && world.Vessels.Count == 0)
        {
            if (spawnOnPad)
            {
                var padRails = CraftSpawn.CircularBookkeepingAt(body, spawnPosition, startUniversalTime, "DemoProbe");
                world.AddVessel(padRails);
            }
            else
            {
                var R = body.EquatorialRadius ?? 600_000;
                var radius = R + altitudeAboveSurface;
                var elements = new Periapsis.Sim.Orbit.OrbitalElements(radius, 0, 0, 0, 0, 0, 0, bodyId);
                world.AddVessel(new RailsVessel(bodyId, elements, universalTime: startUniversalTime, name: "DemoProbe"));
            }
        }

        FlightSession? flight = null;
        if (spawnOnPad && world.Vessels.Count > 0)
        {
            var mass = world.Vessels[PrimaryVesselIndex].Inventory?.TotalMassKg ?? 1.0;
            // Block 12 (Bug B): CraftSpawn.SurfacePhysicsState takes a bare bodyFixedPosition with
            // no knowledge of assembly CoM/AftClearance — mirror the exact same correction
            // CraftSpawn.ToSurface's own bodyFixedPosition branch applies to padPosition, so the
            // live physics state this session actually steps (not just the ToSurface RailsVessel
            // bookkeeping written to World.Vessels) starts at the same AftClearance-corrected pad
            // radius that IsOnPadDeck/PinToPad now compare against and pin to. Zero AftClearance
            // reproduces padPosition exactly (no craft / no resolvable mass data).
            // Plan 088: the runway gets the same correction as the pad. A runway spawn now stands the craft
            // on its own up, so its stack axis is radial there too and AftClearance is a radial distance.
            var radialCorrection = aftClearance;
            var correctedPadPosition = radialCorrection != 0.0
                ? spawnPosition.Normalized * (spawnPosition.Magnitude + radialCorrection)
                : spawnPosition;
            var phys = CraftSpawn.SurfacePhysicsState(
                body, universalTime: startUniversalTime, mass, bodyFixedPosition: correctedPadPosition);
            flight = FlightSession.FromPhysics(phys, name: world.Vessels[PrimaryVesselIndex].Vessel.Name);
        }

        // Seed the dynamics attitude from the same orientation the kinematic controls get, at rest.
        // Identity would point a pad-spawned rocket sideways; and seeding only on the pad path (as
        // the first cut of 021d did) left every orbital spawn without an AttitudeState at all, which
        // silently disabled attitude dynamics for the entire flight.
        // Plan 088: a runway spawn reaches the wheel catalogue and part extents here (both are locals of
        // this factory), so it can stand a craft on its wheels' down and clear its lowest point.
        var runwayCraftDown = surfaceSpawnNoseBodyFixed is not null
            ? RunwayCraftDownOverride(world, wheelsByPartName)
            : null;
        var seededAttitude = SeedAttitude(
            world, flight?.ActivePhysics, spawnOnPad, surfaceSpawnNoseBodyFixed, runwayCraftDown);
        if (flight is not null && runwayCraftDown is not null && flight.ActivePhysics is { } seededPhys)
        {
            var clearance = RunwaySphereClearance(
                world, seededAttitude, seededPhys.Position.Normalized, partExtentsByPartName, aftClearance);
            if (System.Math.Abs(clearance - aftClearance) > 1e-9)
            {
                var raised = spawnPosition.Normalized * (spawnPosition.Magnitude + clearance);
                var mass = world.Vessels[PrimaryVesselIndex].Inventory?.TotalMassKg ?? 1.0;
                flight = FlightSession.FromPhysics(
                    CraftSpawn.SurfacePhysicsState(body, universalTime: startUniversalTime, mass, bodyFixedPosition: raised),
                    name: world.Vessels[PrimaryVesselIndex].Vessel.Name);
            }
        }

        CreateLap("craft spawn");
        var seededAttitudeState = new AttitudeState(seededAttitude, Vec3.Zero);
        if (flight is not null)
            flight = flight.WithAttitude(seededAttitudeState);

        var controls = new FlightControls(0, seededAttitude);
        var session = new DemoFreePlaySession(
            world, bodiesSource, craftSource, thruster, controls,
            flight, padPosition, bodyId, spawnOnPad, elevationSampler, aftClearance,
            atmospheresByBodyId, dragCubesByPartName, liftingSurfacesByPartName,
            reactionWheelsByPartName, rcsByPartName, gimbalsByPartName, maxThrustByPartName, partExtentsByPartName,
            wheelsByPartName, loadedPhysics, aeroProfile: null,
            solarPanelsByPartName, batteriesByPartName, ecConsumersByPartName,
            generatorsByPartName, commandModulesByPartName, reactionWheelEcByPartName,
            alternatorsByPartName, sasModulesByPartName, activeRadiatorsByPartName,
            decouplerPartNames,
            standingOnPadDeck: onPadDeck,
            partCatalogueByName: externalPartCatalogue?.ByName,
            resourceDensities: externalResourceDensities,
            parachuteDataByPartName: parachuteDataByPartName,
            rcsResolutionFailure: rcsResolutionFailure,
            launchClampPartNames: launchClampPartNames,
            ablatorsByPartName: ablatorsByPartName,
            evaChuteSpec: evaChuteSpec);

        // Plan 097: the dictionary the first spawn above already named the vessel with.
        session._localization = localization;
        session.CreateTimings = string.Join(", ", createLaps) + " ms";
        session._partHullPoints = hullPointsByPartName;
        session._deployedHulls = deployedHullsByPartName;
        session._laddersByPartName = laddersByPartName;
        session._airlocksByPartName = airlocksByPartName;
        session._roboticGeometryByPartName = roboticGeometryByPartName;
        // Plan 447: a game with the install's servo models runs the joint dynamics (a test fixture that injects its own geometry keeps the kinematic servos unless it asks).
        session.ArticulatedServos = roboticGeometryByPartName is { Count: > 0 };
        session.JointsBreak = session.ArticulatedServos;

        // Plan 046 Phase A: set up activated engine ids at spawn.
        // Fallback: if no engine has a valid istg (probe or synthetic test craft), activate all engines.
        session.InitializeActivatedEnginesAtSpawn();

        // Plan 071a: seat crew from the (default) roster; the host swaps in the game's roster.
        session.FillLaunchCrew();

        session._attitude = seededAttitudeState;

        // Plan 286: a surface spawn off the pad (the runway) writes its place into the world's record here too. The record the spawn
        // built stands the body-fixed point as an inertial one, which on a body that has turned since time zero is a whole spin angle from the
        // live state, so a frame drawn before the first step put the craft in the wrong place (the pad path gets this from the repin below).
        // Plan 095: the spawn above used AftClearance; the pad rest clearance is a box measurement at the
        // seeded attitude, so the session moves the craft to it now that it can read it.
        if (spawnOnPad && onPadDeck)
            session.RepinSpawnToPadRest();
        else if (spawnOnPad)
        {
            session.SeatOnGear(spawnPosition);
            session.CommitFlightToWorld();
        }

        // Plan 076: build EC pool snapshot and panel tracking state from the primary vessel.
        session.RebuildEcSnapshot();

        return session;
    }

    /// <summary>
    /// Load a <c>.craft</c> onto the existing pad in this session (hub → Launch).
    /// Same path <see cref="Create"/> uses: parse, <see cref="CraftSpawn.ToSurface"/>,
    /// inventory/assembly, pad physics. Replaces any current vessels.
    /// </summary>
    public bool TrySpawnCraftOnPad(
        string absoluteCraftPath,
        PartCatalogue? catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities) =>
        TrySpawnCraftOnSurface(absoluteCraftPath, catalogue, resourceDensities,
            surfaceBodyFixedPosition: null, noseBodyFixed: null);

    /// <summary>
    /// Load a <c>.craft</c> onto the existing pad OR a specific surface point (the runway) in this
    /// session — hub -> Launch, and Revert-to-launch-site for either building.
    /// <para>
    /// Generalises what was <see cref="TrySpawnCraftOnPad"/> so a mid-session (re)spawn can use the
    /// exact same surface a fresh <see cref="Create"/> would have used: <paramref
    /// name="surfaceBodyFixedPosition"/>/<paramref name="noseBodyFixed"/> null means the pad
    /// (unchanged behaviour, byte-for-byte, from before this generalisation), non-null means a
    /// runway-style level spawn at that point facing that nose — the same two parameters
    /// <see cref="Create"/> takes as <c>surfaceSpawnBodyFixed</c>/<c>surfaceSpawnNoseBodyFixed</c>.
    /// </para>
    /// <para>
    /// CORRECTION: before this existed, Revert-to-launch-site always called the pad-only method,
    /// so a craft launched from the SPH onto the runway reverted onto the PAD instead — the
    /// building you actually launched from was silently discarded on every revert.
    /// </para>
    /// </summary>
    public bool TrySpawnCraftOnSurface(
        string absoluteCraftPath,
        PartCatalogue? catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        Vec3? surfaceBodyFixedPosition,
        Vec3? noseBodyFixed)
    {
        if (string.IsNullOrEmpty(absoluteCraftPath) || !File.Exists(absoluteCraftPath))
            return false;
        if (catalogue == null || catalogue.Parts.Count == 0)
            return false;
        // Plan 2294: a revert to the launch or a contract craft that names a part the install does not hold is refused before anything changes (the vessels stay, the message says why).
        if (RefuseCraftWithMissingParts(CraftFileMissingParts(absoluteCraftPath, catalogue)))
            return false;

        // Plan 792: a launch adds a craft; it never removes the others (a station, a craft left in orbit, debris, a landed vessel). Plan 796: a vessel standing on the
        // site is refused before this (TrySpawnCraftAtSite, the head offers to recover it); only the controlled craft resting on the point (a revert's flown craft) is replaced here.
        var launchPoint = surfaceBodyFixedPosition ?? PadBodyFixedPosition;
        var keep = new List<(WorldVessel Entry, Quat? Held)>();
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var other = World.Vessels[i];
            // The clamps a previous launch released stand at the site and go with it (they are no craft: the station does not list them, nothing obstructs for them).
            if (other.Kind == VesselKind.GroundFixture && other.LandedBodyFixed is Vec3 fixtureAt && other.Vessel.DominantBodyId == PadBodyId && (fixtureAt - launchPoint).Magnitude < LaunchSiteClearMetres)
                continue;
            // The controlled vessel's own state is the session's: when it rests on the launch point it is the craft being replaced.
            if (i == PrimaryVesselIndex && IsLanded && other.Vessel.DominantBodyId == PadBodyId && TryGetPrimaryRelativeState(out var primaryRel, out _)
                && FindBody(World, PadBodyId) is { } padBody
                && (BodyFixedFrame.FromInertial(primaryRel.Position, padBody.RotationAngleAt(UniversalTime)) - launchPoint).Magnitude < LaunchSiteClearMetres)
                continue;
            keep.Add((other, _heldAttitudeBodyFixed.TryGetValue(i, out var heldQ) ? heldQ : null));
        }
        var strandedToKeep = StrandedVesselsToKeep(); // plan 644
        _unpacked.Clear();
        _crashPieces.Clear(); // plan 729
        _separating.Clear();
        _heldAttitudeBodyFixed.Clear();
        while (World.Vessels.Count > 0)
            World.RemoveVessel(World.Vessels.Count - 1);

        var body = FindBody(World, PadBodyId);
        var spawnPosition = surfaceBodyFixedPosition ?? PadBodyFixedPosition;
        var onPadDeck = surfaceBodyFixedPosition is null;
        var thruster = DemoEngineModule.CreateFallbackThruster();
        var aft = 0.0;
        string? source = null;
        if (!TryAddCraftFromFile(
                World, body, spawnPosition, spawnOnPad: true,
                altitudeAboveSurface: 0,
                absoluteCraftPath, catalogue, resourceDensities,
                ref thruster, ref aft, ref source, _localization, _dragCubesByPartName))
        {
            // Plan 792: a craft that cannot be built does not cost the vessels that were there.
            while (World.Vessels.Count > 0)
                World.RemoveVessel(World.Vessels.Count - 1);
            foreach (var (entry, held) in keep)
            {
                if (held is { } heldAttitude)
                    _heldAttitudeBodyFixed[World.Vessels.Count] = heldAttitude;
                World.AddVessel(entry);
            }
            return false;
        }

        _thruster = thruster;
        AftClearance = aft;
        CraftSource = source;
        SpawnedOnPad = true;
        _standingOnPadDeck = onPadDeck;
        _restingSurfaceRadiusMetres = 0;
        IsLanded = true;
        IsCrashed = false;
        ResetFlightRecord();

        // Plan 046 Phase A: initialize activated engines (fallback or empty set)
        InitializeActivatedEnginesAtSpawn();

        // Same aft-clearance correction Create() applies (plan 088): a runway spawn is the runway point plus
        // this craft's AftClearance (the runway constants add RunwaySpawnClearanceMetres on top), or the sphere
        // clearance below when the wheels turn the craft off assembly +Y. The pad starts there too and is
        // moved to its box rest radius by RepinSpawnToPadRest once the attitude is seeded (plan 095).
        var restPosition = aft != 0.0 ? spawnPosition.Normalized * (spawnPosition.Magnitude + aft) : spawnPosition;
        var mass = World.Vessels[PrimaryVesselIndex].Inventory?.TotalMassKg ?? 1.0;
        var phys = CraftSpawn.SurfacePhysicsState(
            body, UniversalTime, mass, bodyFixedPosition: restPosition);
        _flight = FlightSession.FromPhysics(phys, name: World.Vessels[PrimaryVesselIndex].Vessel.Name);
        // The instance holds the wheel catalogue and the part extents the runway rule needs.
        var runwayCraftDown = noseBodyFixed is not null
            ? RunwayCraftDownOverride(World, _wheelsByPartName)
            : null;
        var seededAttitude = SeedAttitude(World, _flight.ActivePhysics, onPadDeck, noseBodyFixed, runwayCraftDown);
        if (runwayCraftDown is not null && _flight.ActivePhysics is { } seededPhys)
        {
            var clearance = RunwaySphereClearance(
                World, seededAttitude, seededPhys.Position.Normalized, _partExtentsByPartName, aft);
            if (System.Math.Abs(clearance - aft) > 1e-9)
            {
                var raised = spawnPosition.Normalized * (spawnPosition.Magnitude + clearance);
                _flight = FlightSession.FromPhysics(
                    CraftSpawn.SurfacePhysicsState(body, UniversalTime, mass, bodyFixedPosition: raised),
                    name: World.Vessels[PrimaryVesselIndex].Vessel.Name);
            }
        }
        var seededAttitudeState = new AttitudeState(seededAttitude, Vec3.Zero);
        _flight = _flight.WithAttitude(seededAttitudeState);
        _attitude = seededAttitudeState;
        _controls = new FlightControls(0, seededAttitude);
        // Plan 273: the stability hold the craft before kept is an attitude in that craft's frame; left in place it turns this craft toward it
        // (the same rule as SetPrimaryAttitude). The next step seats a new hold on the attitude seeded here.
        _holdAttitude = null;
        DirectionalHoldResolved = false;
        ResetControlSwitchesForNewLaunch();
        Frozen = false;
        // Plan 095: the pad rest clearance is a box measurement at the seeded attitude, so it can only be read now.
        if (onPadDeck)
            RepinSpawnToPadRest();
        else
        {
            SeatOnGear(spawnPosition);
            CommitFlightToWorld();
        }

        // Plan 076: rebuild EC snapshot after respawn.
        RebuildEcSnapshot();
        _controlLost = false;
        _heldThrottle = null;

        // Plan 644: the people and craft the accepted rescues strand stay out there after the primary (they come after it, so the primary keeps its index).
        foreach (var (entry, held) in keep)
        {
            if (held is { } heldAttitude)
                _heldAttitudeBodyFixed[World.Vessels.Count] = heldAttitude;
            World.AddVessel(entry);
        }
        foreach (var stranded in strandedToKeep)
        {
            if (!World.Vessels.Contains(stranded))
                World.AddVessel(stranded);
        }
        return true;
    }

    /// <summary>
    /// Shared craft load used by <see cref="Create"/> and <see cref="TrySpawnCraftOnPad"/>.
    /// Returns false when the file is missing or the catalogue cannot resolve parts.
    /// Plan 2294: a craft with a part the catalogue does not hold throws <see cref="Periapsis.Sim.Craft.CraftPartsMissingException"/> (nothing is stripped); every caller checks first.
    /// </summary>
    private static bool TryAddCraftFromFile(
        SimWorld world,
        BodyRecord body,
        Vec3 padPosition,
        bool spawnOnPad,
        double altitudeAboveSurface,
        string? externalCraftPath,
        PartCatalogue? externalPartCatalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        ref SimpleThruster thruster,
        ref double aftClearance,
        ref string? craftSource,
        Data.Localization.LocalizationDictionary? localization = null,
        IReadOnlyDictionary<string, Data.Parts.PartDragCubes>? dragCubesByPartName = null)
    {
        if (string.IsNullOrEmpty(externalCraftPath) || !File.Exists(externalCraftPath))
            return false;
        if (externalPartCatalogue == null)
            return false;

        // Plan 2294: a part the catalogue does not hold is refused, as the original game does (plan 663 stripped it; the revert and the contract craft were the last to).
        var craft = CraftDocument.Parse(File.ReadAllText(externalCraftPath));
        Periapsis.Sim.Craft.CraftMissingParts.ThrowIfMissing(Periapsis.Sim.Craft.CraftMissingParts.NamesMissing(craft, externalPartCatalogue));
        var assembly = CraftAssembly.Build(craft, externalPartCatalogue, resourceDensities);
        var partNames = assembly.Parts.Select(p => p.PartName).ToList();
        var assemblyParts = assembly.Parts;
        aftClearance = assembly.AftClearance;

        // Seed the real stage count from the craft's own staging, not a hardcoded 1: the tallest
        // istg on the assembly. CraftAssembly.Build already parsed and validated istg per part, so
        // read it back off the assembly rather than re-parsing the CraftDocument here.
        var maxIstg = 0;
        foreach (var part in assemblyParts)
        {
            if (part.Stage is int stage && stage > maxIstg)
                maxIstg = stage;
        }

        var vesselName = string.IsNullOrEmpty(craft.Ship)
            ? craft.Ship
            : ResolveVesselName(craft.Ship, localization, externalCraftPath);
        var spawn = spawnOnPad
            ? CraftSpawn.ToSurface(
                craft,
                externalPartCatalogue,
                body,
                universalTime: world.UniversalTime,
                allowMissingParts: true,
                useAssemblyCom: true,
                resourceDensities: resourceDensities,
                currentStage: maxIstg,
                bodyFixedPosition: padPosition,
                vesselName: vesselName)
            : CraftSpawn.ToCircularOrbit(
                craft,
                externalPartCatalogue,
                body,
                altitudeAboveSurface,
                universalTime: world.UniversalTime,
                allowMissingParts: true,
                useAssemblyCom: true,
                resourceDensities: resourceDensities,
                currentStage: maxIstg,
                vesselName: vesselName);
        // Plan 078, decision 3: a pad craft is held by its clamps, so their mass is not the craft mass.
        // externalPartCatalogue is non-null here (the early return above).
        var craftInventory = spawnOnPad
            ? WithoutLaunchClampMass(spawn.Inventory, assemblyParts, externalPartCatalogue)
            : spawn.Inventory;
        world.AddVessel(spawn.Vessel, craftInventory, partNames, sit: null, assemblyParts: assemblyParts);
        // Gear and legs launch as the craft saved them, else legs retracted and gear extended.
        var savedDeploy = CraftDeployStates.ForLaunch(craft, assemblyParts, externalPartCatalogue.ByName, dragCubesByPartName);
        if (savedDeploy.Count > 0)
            world.SetDeployStates(world.Vessels.Count - 1, savedDeploy);
        // Engine thrust limits from the craft file (plan 075 Block C)
        var craftThrustLimits = CraftDeployStates.ReadThrustLimits(craft);
        if (craftThrustLimits.Count > 0)
            world.SetThrustLimits(world.Vessels.Count - 1, craftThrustLimits);
        var (craftSteerEnabled, craftSteerInvert, craftSteerAuto) = CraftDeployStates.ReadWheelSteering(craft);
        if (craftSteerEnabled.Count + craftSteerInvert.Count + craftSteerAuto.Count > 0)
            world.SetWheelSteering(world.Vessels.Count - 1, craftSteerEnabled.Count > 0 ? craftSteerEnabled : null,
                craftSteerInvert.Count > 0 ? craftSteerInvert : null, craftSteerAuto.Count > 0 ? craftSteerAuto : null);
        // Engine modes and auto-switch from the craft file (plan 092)
        CraftDeployStates.ReadEngineModes(craft, out var craftEngineModes, out var craftAutoSwitch);
        if (craftEngineModes.Count > 0)
            world.SetEngineModes(world.Vessels.Count - 1, craftEngineModes);
        if (craftAutoSwitch.Count > 0)
            world.SetEngineAutoSwitch(world.Vessels.Count - 1, craftAutoSwitch);
        // Fuel cells that the craft saved running (plan 195; stock craft save them off)
        var craftConverters = CraftDeployStates.ReadConverterStates(craft);
        if (craftConverters.Count > 0)
            world.SetConverterStates(world.Vessels.Count - 1, craftConverters);
        // Probe cores that the craft saved hibernating (plan 197)
        var (craftAsleep, craftOnWarp) = CraftDeployStates.ReadHibernationStates(craft);
        if (craftAsleep.Count > 0)
            world.SetHibernationStates(world.Vessels.Count - 1, craftAsleep);
        if (craftOnWarp.Count > 0)
            world.SetHibernateOnWarp(world.Vessels.Count - 1, craftOnWarp);
        // Part variants (plan 209): the variant each variant part was built in
        var craftVariants = CraftDeployStates.ReadSelectedVariants(craft, externalPartCatalogue.ByName);
        if (craftVariants.Count > 0)
            world.SetSelectedVariants(world.Vessels.Count - 1, craftVariants);
        // Plan 375: the craft's action-group assignments
        ApplyCraftActionAssignments(world, world.Vessels.Count - 1, craft, externalPartCatalogue.ByName);
        // Plan 432: the servos' and rotors' settings
        ApplyCraftServoStates(world, world.Vessels.Count - 1, craft, externalPartCatalogue.ByName);
        // Plan 447: what the craft's parts store
        ApplyCraftInventory(world, world.Vessels.Count - 1, craft, externalPartCatalogue);
        craftSource = externalCraftPath;

        if (DemoEngineModule.TryFindFirst(craft, externalPartCatalogue, out var spec))
            thruster = DemoEngineModule.ToThruster(spec);
        else if (DemoEngineModule.TryCreateStockThruster(craft, externalPartCatalogue, resourceDensities, out var stockThruster))
            thruster = stockThruster;

        return world.Vessels.Count > 0;
    }

    /// <summary>Replace the commanded controls (consumed on the next <see cref="Step"/>).</summary>
    public void SetControls(FlightControls controls)
    {
        // Plan 1485: a stage press is one event; with no physics tick in the frame it arrived in, the next frame's controls (stage not pressed) must not erase it.
        // The first tick that runs consumes it (StepCore clears it).
        if (_controls.StageRequested && !controls.StageRequested)
            controls = controls with { StageRequested = true };
        if (IsCrashed)
            _controls = controls with { Throttle = 0 };
        else
            _controls = controls;
        _controlsFromAutopilot = false; // plan 1680: the pilot's own controls again
    }

    /// <summary>Test/tool seam: replace the primary vessel's live physics state.</summary>
    public void SetPrimaryPhysics(PhysicsState phys)
    {
        IsLanded = false;
        IsCrashed = false;
        // Same contract as IsLanded above: the craft has been put somewhere else, so it is no
        // longer standing on anything until the surface hold decides again. (RepinPrimaryToPad
        // re-latches after this call — it knows the new position IS the pad.)
        ClearPadDeckLatch("primary physics replaced");
        _restingSurfaceRadiusMetres = 0;
        _groundClearanceMetres = null;
        // Contacts and support measured against the old pose must not be applied to the new one.
        _pendingFacilityContacts = null;
        _facilityContactsReported = false;
        _pendingSupportRadius = null;
        _supportReported = false;
        ResetContactState();
        var name = World.Vessels.Count > PrimaryVesselIndex
            ? World.Vessels[PrimaryVesselIndex].Vessel.Name
            : _flight?.Name;
        _flight = FlightSession.FromPhysics(phys, _flight?.Policy, name);
        CommitFlightToWorld();
    }

    /// <summary>
    /// Advance by <paramref name="deltaTime"/> seconds (clamped ≥ 0).
    /// With default / idle controls this is today's <see cref="SimWorld.AdvanceRails"/> path.
    /// <paramref name="warpRate"/> above <see cref="TimeWarp.PhysicsMaxRate"/> is rails-only:
    /// physics is dropped to Kepler and the engine is not stepped, even under throttle.
    /// </summary>
    public void Step(double deltaTime, double warpRate = 1.0)
    {
        var lapStep = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        // Plan 1485: a step taken outside StepFrame (rails, the hub, a test) leaves no earlier pose to blend with.
        if (!_stepInsideFrame)
        {
            _poseBlend.Invalidate();
            _hudBefore = null; // plan 1696: the HUD's earlier state goes with the pose's
        }
        if (!_inRailsStepFrame)
            _railsFrameDriven = false; // plan 1578: a step taken by hand ends the head's rails-warp gating of upkeep
        RefreshSasAvailability();
        DropUnusableHoldMode();
        ApplyResourceCheats(); // plan 1679: a step starts and ends with the cheated tanks full
        StepCore(deltaTime, warpRate);
        ApplyResourceCheats();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sim.stepcore", ref lapStep);
        // Plan 405: transmissions and labs advance with universal time.
        if (deltaTime > 0)
        {
            TickScience();
            TickExternalModules(deltaTime, warpRate); // plan 1611: nothing without an external module provider
            RefreshSuppliedEngines(); // plan 2332 (F2): a DLL engine's thrust is known once its module has loaded
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tick.science", ref lapStep);
            TickCrewLog();
            TickCrewG(deltaTime, warpRate);
            TickResourceTransfers(deltaTime); // plan 758
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tick.crew-transfers", ref lapStep);
            TickContracts();
            TickStrategies();
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tick.contracts", ref lapStep);
            TickCommNet();
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tick.commnet", ref lapStep);
            TickSpaceObjects(); // plan 688
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tick.space-objects", ref lapStep);
            StepModSessions(); // plan 1808: the mods' end-of-step hooks (the alarm clock fires its alarms here)
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("tick.mods", ref lapStep);
        }
        // Plan 334: a missing crew member whose time has come is back in the roster.
        if (deltaTime > 0 && World.Roster.ReleaseRespawned(World.UniversalTime) is { Count: > 0 } back)
            PostMessage(MessageCategory.Crew, MessageSeverity.Good, MessageTexts.CrewBackTitle(back), MessageTexts.CrewBackBody(back));
        // Plan 234: the flight record and its end event, once per step after everything has moved.
        if (deltaTime > 0)
            UpdateFlightRecord(deltaTime, warpRate);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sim.flight-record", ref lapStep);
        // Plan 263: with a collision world attached, measure facility contact against the pose this step produced; the session applies it at
        // the head of the next step (the order the Unity head's probe keeps: measure after Step, apply before the next).
        if (deltaTime > 0)
            RunFacilityProbe(deltaTime, warpRate);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sim.facility-probe", ref lapStep);    }

    private void StepCore(double deltaTime, double warpRate)
    {
        if (deltaTime < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        if (deltaTime == 0)
            return;
        TimeWarp.ValidateRate(warpRate);
        AppliedThrottle = 0; // plan 1872 (diagnostics): set again by a powered step

        // Only a powered step below refills this; any other path (rails, warp, frozen) burns nothing.
        if (_burningEnginePartIds.Count > 0)
            _burningEnginePartIds = new HashSet<string>(StringComparer.Ordinal);
        if (_debrisBurning.Count > 0)
            _debrisBurning.Clear(); // plan 677: the same for the pieces that burn beside it

        // Plan 091: the jet and intake readouts describe the last powered step only; a rails or frozen step has none.
        ResetJetReadouts();
        _currentStepSeconds = deltaTime;

        // Space Center hub: scene is completely frozen — no body propagation, no vessel state changes.
        if (Frozen)
            return;

        _currentWarpRate = warpRate;

        // Plan 042b Block 2: facility contacts the presentation layer reported for last frame's pose
        // are applied here, at the head of the step, so everything downstream — ApplySurfaceHold in
        // particular — sees the corrected pose and the resting surface instead of overwriting them.
        //
        // 042's implementation applied them from Unity's LateUpdate, after the step had already
        // committed, which is the mechanical reason the surface hold won every argument and a
        // roof-landed craft was teleported to the terrain on the following frame.
        ConsumePendingFacilityContacts();

        // Plan 232: a resource set or transferred since the last step (harness, transfer, converters) moves the centre of mass.
        RefreshLiveMass();

        // plan 459: a playing KAL writes its program's values into the servos' and rotors' targets before they step.
        var lapRobotics = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        StepAxisBindings();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rob.axes", ref lapRobotics);
        StepKals(deltaTime * warpRate);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rob.kals", ref lapRobotics);

        // Plan 432: the servos of the controlled vessel move toward their targets, and pose the parts they carry.
        StepServos(deltaTime * warpRate, TimeWarp.AllowsPhysics(warpRate));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rob.servos", ref lapRobotics);

        // plan 458: the rotors spin up or down, draw charge or burn fuel and air, and give the aero sample of this step the spin they now have.
        StepRotors(deltaTime * warpRate, TimeWarp.AllowsPhysics(warpRate));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("rob.rotors", ref lapRobotics);

        // Plan 078: fixtures the active vessel has got far from are dropped.
        RemoveDistantClampFixtures();

        // Plan 076 Block E: initialise per-vessel EC tracking on first Step.
        var lapHead = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        InitialiseEcCatchUp();

        // Plan 1402: scanners cover the ground below (every vessel, stepped by angle so the warp rate does not matter).
        StepScanning();

        // Plan 076 Block E: during warp, periodically catch up unfocused vessels' EC.
        // This runs the EC integrator for non-primary vessels so their batteries reflect
        // generation and drain while the player isn't focused on them.
        // Plan 1578: on rails warp every frame is hundreds of game seconds, so this ran in every frame and built an EC snapshot per craft each time (1.4 ms for 5 craft, 0.2 ms
        // each more); the catch-up integrates over whatever time has passed in its own sub-steps, so running it 10 times a second of real time gives the same charge.
        if (UnfocusedEcCatchUpIntervalSeconds > 0
            && World.UniversalTime - _lastUnfocusedEcCatchUpUt >= UnfocusedEcCatchUpIntervalSeconds
            && RailsUpkeepDue(_lastEcCatchUpRealClock))
        {
            CatchUpAllVesselsEc(World.UniversalTime);
            _lastUnfocusedEcCatchUpUt = World.UniversalTime;
            _lastEcCatchUpRealClock = _railsRealClock;
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sc.scan-ec", ref lapHead);
        var railsOnly = !TimeWarp.AllowsPhysics(warpRate);
        // Plan 1523: no attitude control runs in rails warp, so the wheels draw nothing; the last step's torque is not held through it.
        _railsWarpStep = railsOnly;
        if (railsOnly)
            _railsWheelTorque = Vec3.Zero;

        ApplyExternalAutopilot(); // plan 1680: a mod's autopilot flies this step (before authority: no power, no autopilot)
        // Plan 121: an unmanned craft with an empty charge pool cannot be steered, staged or throttled.
        ApplyControlAuthority();

        // Kinematic attitude override — only for vessels that are NOT on the attitude-dynamics path.
        // Running both integrates the same commanded rates twice: the kinematic one snaps instantly
        // to the commanded rate and (being what the presentation layer used to read) completely
        // masked the real dynamics. Whichever path runs, rotation is applied exactly once.
        //
        // Don't integrate body rates by the warped sim Δt either — at 1000× a held key would spin
        // the craft through many turns per frame.
        if (!railsOnly && !AttitudeDynamicsAvailable())
            _controls = FlightControls.Integrate(_controls, deltaTime, ControlFrame);

        if (_controls.StageRequested)
        {
            var lapStage = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
            // Capture the stage being fired BEFORE ActivateStage drops the counter
            var firedStage = PrimaryInventory?.CurrentStage ?? 0;
            // Plan 513: part tests of everything this stage acts on are judged now, before any of it changes the vessel.
            NoteStagedPartsFiring(PrimaryVesselIndex, firedStage);

            // Plan 072b Block B1: staging and the part window share one per-part activation path.
            // Engines and chutes are armed BEFORE the decoupler split so each piece keeps its own.
            if (World.Vessels.Count > PrimaryVesselIndex && _partCatalogueByName is not null)
            {
                var primary = World.Vessels[PrimaryVesselIndex];
                var asmParts = primary.AssemblyParts;
                if (asmParts is { Count: > 0 })
                {
                    // Pass 1: activate engines and chutes. Plan 401: all of the stage's parts in one go (each one copied the activated set, searched the
                    // part list and rebuilt the thruster: 95 parachutes in a stage took 25 ms).
                    List<(string Id, bool Fairing)>? firing = null;
                    foreach (var part in asmParts)
                    {
                        if (part.Stage.HasValue && part.Stage.Value == firedStage)
                        {
                            var isEngine = IsEnginePart(part, _partCatalogueByName);
                            var isParachute = _parachuteDataByPartName?.ContainsKey(part.PartName) ?? false;
                            // Plan 1791: a part whose module the mod runs from its own code (an engine no stock type stands for, such as Firespitter's
                            // FSengine) is lit by its stage too: the provider gets OnActive for it, as the original's staging does for every module.
                            var runsSuppliedModule = !isEngine && RunsSuppliedModule(part, _partCatalogueByName);
                            // Plan 131: a payload fairing deploys with its stage; its shell stops being applied.
                            if (isEngine || isParachute || part.Fairing is not null || runsSuppliedModule)
                                (firing ??= new List<(string, bool)>()).Add((part.PartInstanceId, part.Fairing is not null));
                        }
                    }
                    if (firing is not null)
                        ActivatePartsTogether(PrimaryVesselIndex, firing);
                    // Plan 1534: a part whose module lets go of named objects (a reactor's aeroshell panels) sheds them as debris when its stage fires.
                    List<string>? shedding = null;
                    foreach (var part in asmParts)
                    {
                        if (part.Stage == firedStage && _partCatalogueByName.TryGetValue(part.PartName, out var shedDef)
                            && Periapsis.Data.Parts.Modules.ModuleBehaviourRegistry.ObjectJettisonOf(shedDef) is not null)
                            (shedding ??= new List<string>()).Add(part.PartInstanceId);
                    }
                    if (shedding is not null)
                        ReleaseObjects(PrimaryVesselIndex, shedding);
                    // Plan 1436: a deployable solar panel the player put in this stage opens with it (owner design choice; the original gives such a part no stage).
                    foreach (var part in asmParts)
                    {
                        if (part.Stage == firedStage && IsDeployablePanelName(part.PartName))
                            SetDeployState(PrimaryVesselIndex, part.PartInstanceId, extending: true);
                    }
                }
            }

            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("stage.engines-chutes", ref lapStage);
            // Plan 083: lower the counter, but jettison by stage number only tanks that belong to no part.
            // A tank owned by a part leaves with that part, through the decoupler split below; deleting it
            // here by stage number emptied every dropped booster and any attached mis-staged tank.
            if (PrimaryInventory is ResourceInventory staged)
                World.ReplaceInventory(PrimaryVesselIndex,
                    Staging.ActivateStage(staged, droppedDryMass: 0, onlyUnownedTanks: true));

            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("stage.activate-inventory", ref lapStage);
            var decouplersCut = 0;
            // Decoupler split (plan 045 Phase B): cut the tree at every decoupler in the fired
            // stage in ONE split, the same path "decouple here" uses for a single part.
            if (World.Vessels.Count > PrimaryVesselIndex && _decouplerPartNames is not null
                && World.Vessels[PrimaryVesselIndex].AssemblyParts is { Count: >= 2 } splitParts)
            {
                var decouplerIds = new List<string>();
                foreach (var part in splitParts)
                {
                    if (part.Stage.HasValue && part.Stage.Value == firedStage
                        && _decouplerPartNames.Contains(part.PartName))
                        decouplerIds.Add(part.PartInstanceId);
                }
                if (decouplerIds.Count > 0)
                {
                    SplitAtParts(PrimaryVesselIndex, decouplerIds, withEjection: true);
                    decouplersCut = decouplerIds.Count;
                }
            }
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("stage.split", ref lapStage);
            LastStagingDecouplers = decouplersCut;
            StagingSerial++;
            NoteStageFired();
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("stage.note", ref lapStage);

            // Recompute thruster from activated engines (after split, so each vessel has its own)
            RecomputeThrusterFromActivated();
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("stage.recompute-thruster", ref lapStage);

            _controls = _controls with { StageRequested = false };
        }

        // Plan 072c: deployables move on every step, whatever the flight mode. Only stepping them
        // in powered physics left a panel deployed while coasting in orbit stuck "Extending".
        if (World.Vessels.Count > PrimaryVesselIndex && World.Vessels[PrimaryVesselIndex].AssemblyParts is { } deployParts)
            StepDeployStates(deployParts, deltaTime);

        // Plan 332: extended panels, antennas and radiators are torn off by the air.
        if (TimeWarp.AllowsPhysics(warpRate))
            BreakExtendedDeployablesInAir(deltaTime);

        if (IsCrashed)
        {
            HoldOnSurface(deltaTime);
            return;
        }

        if (railsOnly)
        {
            // Plan 1412: a neighbour that was in the physics bubble goes back to its rails record (written back every physics step, so current) for the warp. Its physics
            // state is not stepped on rails: kept, it froze at the pre-warp pose while the world moved on, and the target readout, closest approach and everything else
            // that prefers the live state read a vessel left behind kilometres away. It unpacks again from its record when physics resumes and it is within range.
            if (_unpacked.Count > 0)
            {
                foreach (var key in new List<int>(_unpacked.Keys))
                {
                    if (!_rolling.Contains(key))
                        _unpacked.Remove(key);
                }
            }
            // Plan 070 §F: on rails temperatures relax toward ambient and nothing is destroyed.
            RelaxThermalOnRails(deltaTime, PrimaryAtmosphere());
            // Nothing burns on rails, so the engines are at their target when physics resumes (plan 092).
            ResetEngineSpool(_controls.Throttle);
            // Plan 1060: a craft the person left, woken onto its wheels beside them, is not on rails: its record is the orbit through the ground, and the rails step below
            // destroyed it as debris under the surface (the craft vanished at warp). It is held on the ground as when the person walks far; it wakes again when they are near.
            if (_rolling.Count > 0)
            {
                foreach (var rolling in new List<int>(_rolling))
                {
                    if (rolling < World.Vessels.Count)
                        HoldRollingCraft(rolling, FindBody(World, World.Vessels[rolling].Vessel.DominantBodyId));
                }
            }
            // Plan 1020: a person on a ladder rides with the host through the warp (a rails orbit of their own would carry them off the craft; warp on a ladder is allowed).
            if (PrimaryKind == Periapsis.Sim.World.VesselKind.Eva && EvaHeld && StepEvaHeld(deltaTime, onRails: true))
            {
                ApplyElectricalOnRails(deltaTime);
                return;
            }
            if (IsLanded)
            {
                HoldOnSurface(deltaTime);
                // Landed warp is the commonest warp of all (waiting on the pad, a parked lander):
                // charge must move here too, against the turning body's sun angle.
                ApplyElectricalOnRails(deltaTime);
                return;
            }

            var lapRails = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
            AdvanceRailsCheckingContact(deltaTime);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sc.rails-advance", ref lapRails);
            ApplyElectricalOnRails(deltaTime); // plan 076 Block D
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sc.electrical", ref lapRails);
            return;
        }

        var inPhysics = _flight is { Mode: FlightMode.Physics };
        if (PrimaryKind == Periapsis.Sim.World.VesselKind.Eva)
        {
            // Plan 071b: the controlled person walks or flies on their own model.
            StepEva(deltaTime);
        }
        // Plan 138: a craft coasting on rails at 1x must leave the rails inside an atmosphere. Before this, after any time
        // warp a coasting capsule (throttle 0) stayed on the rails path through the air: no drag, no heating, no landing
        // (it flew through a 29.6 km periapsis at 2.2 km/s with its orbit unchanged). StepPowered's AdvancePowered enters
        // physics wherever the density is above zero.
        else if (_controls.Throttle > 0 || ((HasLockedEngineActive() || HoverEngineActive()) && !AreEnginesStarved) || inPhysics || IsLanded || PrimaryInsideAtmosphere() || RcsFiringDemanded() || LinkKeepsPhysics())
        {
            StepPowered(deltaTime);
        }
        else
        {
            // Coasting on rails: no translational physics, but the player can still steer. Rotation
            // used to come from the kinematic integrator on this path; now that attitude dynamics
            // owns it, it has to be advanced here too or an unthrottled craft would be frozen.
            ResetEngineSpool(_controls.Throttle);
            AdvanceAttitudeOnly(deltaTime);
            AdvanceRailsCheckingContact(deltaTime);
            RelaxThermalOnRails(deltaTime, PrimaryAtmosphere());
            ApplyElectricalOnRails(deltaTime); // plan 076 Block D: coasting
        }
    
        // A node the vessel coasted past is a missed burn window, not a cancelled plan:
        // roll it whole periods forward so it recurs at the same point on a later orbit.
        // Without this the node kept its past epoch, vanished from the drawn path (which is
        // only sampled forward from now) and yet still showed in the editor — present in the
        // numbers, absent from the map.
        TrackBurnExecution(deltaTime);
        RollPassedManoeuvreNodes();
}

    /// <summary>
    /// Drive the burn tracker from the actually applied thrust (plan 035, Block 3).
    /// <para>
    /// When thrust is on and a node exists, the inertial burn direction is captured once and
    /// the accumulated thrust magnitude is tracked as a scalar. The node's planned components
    /// are scaled proportionally so the ghost orbit reflects the remaining burn — the same
    /// mechanism the node planner window uses. When the remaining magnitude crosses below 1 m/s
    /// the node is removed via the same path the context menu uses.
    /// </para>
    /// <para>
    /// When thrust stops above the threshold the node keeps its reduced Δv — the burn is
    /// abandoned, not removed. Removal happens only on crossing.
    /// </para>
    /// </summary>
    private void TrackBurnExecution(double deltaTime)
    {
        if (ManoeuvrePlan.Count == 0)
        {
            _burnExecution.End();
            _burnAccumulatedDeltaV = 0;
            _burnTargetNodeIndex = -1;
            _burnPaused = false;
            return;
        }

        var thrustAccel = _flight?.LastThrustAccelerationWorldFrame ?? Vec3.Zero;
        var thrustMag = thrustAccel.Magnitude;
        const int targetIndex = 0;

        if (thrustMag > 1e-9 && deltaTime > 0)
        {
            // Begin tracking if not already active or if the target node changed.
            if (!_burnExecution.IsActive || _burnTargetNodeIndex != targetIndex)
            {
                var node = ManoeuvrePlan.Nodes[targetIndex];
                // Plan 435: thrust again after a cut throttle carries on from the progress made; a node that was moved or replaced starts a new burn.
                var resume = PausedBurnValid();
                if (!resume)
                {
                    _burnOriginalPro = node.DeltaVPrograde;
                    _burnOriginalNormal = node.DeltaVNormal;
                    _burnOriginalRadial = node.DeltaVRadial;
                    _burnAccumulatedDeltaV = 0;
                    // Plan 705: what the burn is for, as planned from the state it starts from.
                    _burnPinnedPostBurn = null;
                    if (World.Vessels.Count > PrimaryVesselIndex
                        && ManoeuvrePlan.GetChainedStates(World.Vessels[PrimaryVesselIndex].Vessel, World.Bodies, World.BodyPositions, World.BodyVelocities) is { Count: > 1 } chain)
                        _burnPinnedPostBurn = chain[1];
                }
                _burnPaused = false;
                _burnTargetNodeIndex = targetIndex;

                // Capture the inertial burn direction once at burn start (for hold mode), in the
                // node's own basis like the navball marker (NodeBurnDirection) — a burn started half
                // its duration early must still point where the marker was lined up.
                OrbitalBasis? nodeBasis = World.Vessels.Count > PrimaryVesselIndex
                    ? ManoeuvrePlan.GetNodeBasisAtEpoch(targetIndex, World.Vessels[PrimaryVesselIndex].Vessel,
                        World.Bodies, World.BodyPositions, World.BodyVelocities)
                    : null;
                if (nodeBasis is { } nb)
                {
                    _burnExecution.Begin(node, nb);
                }
                else if (TryGetPrimaryRelativeState(out var relState, out _)
                    && NavReference.OrbitalBasisDefined(relState.Position, relState.Velocity))
                {
                    _burnExecution.Begin(node, OrbitalBasis.FromState(relState.Position, relState.Velocity));
                }
                else
                {
                    return;
                }
            }

            // Accumulate thrust magnitude (scalar).
            // Plan 371: only the thrust along the node's burn direction counts (the projection, negative when pushed against it),
            // so thrust pointing off the node does not burn it down.
            var burnDir = _burnExecution.BurnDirection;
            var along = burnDir.SqrMagnitude > 1e-18 ? Vec3.Dot(thrustAccel, burnDir.Normalized) : thrustMag;
            _burnAccumulatedDeltaV += along * deltaTime;

            // Scale the node's planned components proportionally for the ghost orbit.
            var originalMag = System.Math.Sqrt(
                _burnOriginalPro * _burnOriginalPro
                + _burnOriginalNormal * _burnOriginalNormal
                + _burnOriginalRadial * _burnOriginalRadial);
            var remaining = originalMag - _burnAccumulatedDeltaV;
            var scale = originalMag > 1e-9 ? remaining / originalMag : 0.0;

            ManoeuvrePlan.SetNodeDeltaVByIndex(
                targetIndex,
                _burnOriginalPro * scale,
                _burnOriginalNormal * scale,
                _burnOriginalRadial * scale);

            // Auto-remove when the remaining magnitude crosses below the threshold.
            if (remaining < BurnExecution.RemovalThresholdMetresPerSecond
                && _burnTargetNodeIndex >= 0
                && _burnTargetNodeIndex < ManoeuvrePlan.Count)
            {
                ManoeuvrePlan.SelectIndex(_burnTargetNodeIndex);
                ManoeuvrePlan.RemoveSelected();
                _burnExecution.End();
                _burnAccumulatedDeltaV = 0;
                _burnTargetNodeIndex = -1;
                _burnPaused = false;
            }
        }
        else if (_burnExecution.IsActive)
        {
            // Thrust ended above the threshold: the burn is not removed. Plan 435: its progress is kept (paused) while the node stays as the burn left it.
            _burnExecution.End();
            _burnPaused = true;
            _burnPausedUt = ManoeuvrePlan.Nodes[0].UniversalTime;
        }
    }

    /// <summary>
    /// Roll any manoeuvre node the vessel has already coasted past onto a later orbit.
    /// Only meaningful for a closed orbit — on an escape trajectory there is no next pass,
    /// so the node is left where it is.
    /// <para>
    /// <b>Suppressed entirely.</b> The oldest node is always the active burn target (the
    /// 1Δv rule) until its delta-v is consumed or it is manually deleted — even when its
    /// epoch is in the past.  Auto-rolling would move the target to a later orbit, which
    /// is wrong: a missed or in-progress burn window stays at its original epoch.
    /// </para>
    /// </summary>
    private void RollPassedManoeuvreNodes()
    {
        // No-op: nodes stay at their original epoch until completed or deleted.
    }


    /// <summary>
    /// Decide what stability assist is holding this step, for whichever path is advancing attitude.
    /// <para>
    /// <b>Shared deliberately.</b> This logic used to live inline in <see cref="StepPowered"/>, and
    /// <c>AdvanceAttitudeOnly</c> — the path taken while coasting on rails — had no hold support at
    /// all: it called <c>ControlTorque</c> with <c>stabilityAssist</c> set but no
    /// <c>holdAttitude</c>, so it damped rates and obeyed the stick and nothing else. The visible
    /// consequence was that every directional hold mode worked while the engine was firing and did
    /// nothing whatsoever while coasting in orbit, which is where prograde/normal/radial are
    /// actually useful. Measured: 34 degrees off prograde, wheels commanding 0.0 N.m, angular
    /// velocity exactly zero. One owner for this decision means a new mode cannot reach one path and
    /// miss the other again.
    /// </para>
    /// </summary>
    private void MaintainHoldAttitude(Quat currentOrientation)
    {
        NoteTouchdownForHold(currentOrientation);
        if (!AssistActive)
        {
            _holdAttitude = null;
            DirectionalHoldResolved = false;
            return;
        }

        // The directional resolver points the NOSE, so it runs on the control attitude and returns a control-frame
        // target; the hold the session keeps is body frame (target * K^-1). the control-law wrapper converts it back exactly
        // once, in ControlFrames.ControlTorqueInFrame. Hold-current bookkeeping below is body frame throughout.
        var k = ControlFrame;
        var controlOrientation = (currentOrientation * k).Normalized;
        Quat? resolvedHold = null;
        if (TryGetPrimaryRelativeState(out var relState, out var resolverBody) &&
            RelativeStateToNavRef(relState, controlOrientation, resolverBody) is { } frame)
        {
            var orbitalBasisDefined = NavReference.OrbitalBasisDefined(relState.Position, relState.Velocity);
            var effectiveView = EffectiveViewMode;
            var holdTargetVelocity = TargetRelativeVelocityOfVessel();
            var progradeDefined = NavReference.ProgradeDefined(
                relState.Position, relState.Velocity, effectiveView, resolverBody.RotationPeriod, targetRelativeVelocity: holdTargetVelocity);
            var controlTarget = StabilityHold.TryResolve(
                _holdMode, frame, orbitalBasisDefined, progradeDefined, controlOrientation,
                TryTargetHoldDirection(),
                manoeuvreBurnDirection: GetManoeuvreBurnDirection(relState),
                surfaceSpeed: NavReference.ProgradeSpeed(relState.Position, relState.Velocity, effectiveView, resolverBody.RotationPeriod, holdTargetVelocity),
                landingBlend: effectiveView == FlightViewMode.Surface || effectiveView == FlightViewMode.Rover);
            resolvedHold = controlTarget is { } target ? (target * k.Inverse).Normalized : null;
        }

        if (resolvedHold is null)
        {
            // Resolver declined (Current, a reserved mode, or a degenerate frame): hold-current
            // bookkeeping. Follow the craft while the player steers, stand still when they let go.
            var steering = _controls.PitchRate != 0 || _controls.YawRate != 0 || _controls.RollRate != 0
                || (SteerExperiment.HoldSeat && _controlHandover.Releasing); // plan 2093 (experiment)
            var seated = false;
            if (steering || _holdAttitude is null)
            {
                _holdAttitude = currentOrientation;
                seated = true;
            }
            FollowHorizonWithHold(seated);
        }
        else
        {
            // A directional hold is a moving target; recompute it every step and do NOT let stick
            // input re-seat it, or the first nudge would turn the mode back into hold-current.
            _holdAttitude = resolvedHold;
        }

        DirectionalHoldResolved = resolvedHold is not null;
    }

    /// <summary>Seconds of flight needed before ground contact counts as a touchdown for the hold switch (<see cref="NoteTouchdownForHold"/>), so a craft that spawns on the pad keeps its mode.</summary>
    public const double TouchdownAirborneSeconds = 1.0;

    /// <summary>Within this angle of the local vertical a touchdown holds the craft upright instead of at the attitude it touched down in (plan 386).</summary>
    public const double TouchdownUprightDegrees = 10.0;

    private bool _holdWasTouching;
    private double _holdAirborneSeconds;
    private double _holdLastUt = double.NaN;

    /// <summary>The craft touches the ground: landed, or a wheel, leg or hull point loaded (plan 386).</summary>
    private bool TouchingGround => IsLanded || _contactLoadedSeconds > 0;

    /// <summary>
    /// Plan 386: on touchdown any direction hold (retrograde, prograde, Up, ...) gives way to ordinary stability assist, so the hold does not chase a surface
    /// velocity that is noise on the ground and tip the craft over. The craft keeps the attitude it had at contact, or stands upright when it was within
    /// <see cref="TouchdownUprightDegrees"/> of the vertical. Runs once per step; a switch needs a real flight first (<see cref="TouchdownAirborneSeconds"/>).
    /// </summary>
    private void NoteTouchdownForHold(Quat currentOrientation)
    {
        var ut = UniversalTime;
        var dt = double.IsNaN(_holdLastUt) ? 0.0 : System.Math.Clamp(ut - _holdLastUt, 0.0, 1.0);
        _holdLastUt = ut;
        var touching = TouchingGround;
        if (!touching)
        {
            _holdAirborneSeconds += dt;
            _holdWasTouching = false;
            return;
        }
        var landedNow = !_holdWasTouching && _holdAirborneSeconds >= TouchdownAirborneSeconds;
        _holdWasTouching = true;
        _holdAirborneSeconds = 0;
        if (!landedNow || _holdMode == StabilityHoldMode.Current)
            return;

        StabilityHoldMode = StabilityHoldMode.Current;
        if (TryGetPrimaryRelativeState(out var state, out _) && state.Position.SqrMagnitude > 0)
        {
            var k = ControlFrame;
            var controlOrientation = (currentOrientation * k).Normalized;
            var up = state.Position.Normalized;
            var nose = controlOrientation.Rotate(Vec3.UnitZ).Normalized;
            if (Vec3.Dot(nose, up) >= System.Math.Cos(TouchdownUprightDegrees * System.Math.PI / 180.0))
                _holdAttitude = (StabilityHold.PointNoseAt(up, controlOrientation) * k.Inverse).Normalized;
        }
    }

    /// <summary>The local vertical (unit, inertial frame) at the last <see cref="FollowHorizonWithHold"/> call; null before the first.</summary>
    private Vec3? _holdHorizonUp;

    /// <summary>
    /// Plan 355: a hold-current target in the air turns with the local horizon. The hold is an inertial attitude, and a plane
    /// at 300 m/s over a 600 km body sees its horizon tip 0.029 degrees per second (the track's curvature plus the body's spin
    /// under it), so an inertial pitch target drifted the nose 1.7 degrees up in a minute: +9 m/s of climb at the stick-centred
    /// cruise. For a craft that flies on aerodynamic surfaces in air the target is carried with the vertical (the same shortest
    /// rotation the landed case applies for the body's spin), so "hold" means "hold level and on heading". Rockets and craft
    /// outside the air keep the inertial hold.
    /// </summary>
    private void FollowHorizonWithHold(bool seatedThisStep)
    {
        if (!TryPrimaryPhys(out var phys, out _) || phys.Position.SqrMagnitude <= 0)
        {
            _holdHorizonUp = null;
            return;
        }

        var up = phys.Position.Normalized;
        if (_holdHorizonUp is { } previous && !seatedThisStep && _holdAttitude is { } hold
            && _controlSurfaces.LastAuthority.SqrMagnitude > 0)
        {
            var turn = ControlFrames.ShortestArc(previous, up);
            _holdAttitude = (turn * hold).Normalized;
        }

        _holdHorizonUp = up;
    }

    /// <summary>
    /// Inertial direction for the manoeuvre hold mode (plan 035).
    /// During an active burn, the fixed inertial direction from <see cref="BurnExecution"/> is
    /// authoritative (captured once at burn start). When no burn is active but nodes exist, the
    /// first node's local-frame Δv is converted via the current orbital basis.
    /// Returns null when no direction is available.
    /// </summary>
    private Vec3? GetManoeuvreBurnDirection(StateVector relState)
    {
        if (_burnExecution.IsActive && _burnExecution.BurnDirection.SqrMagnitude > 1e-18)
            return _burnExecution.BurnDirection;

        if (ManoeuvrePlan.Count > 0)
            return NodeBurnDirection(0);

        return null;
    }

    /// <summary>
    /// Inertial unit direction of node <paramref name="nodeIndex"/>'s burn — the spot the navball
    /// marker shows, fixed until the node is deleted or edited.
    /// <list type="bullet">
    /// <item>Once that node's burn has started, the direction captured at ignition (the one the
    /// hold flies), so the marker does not creep while the burn changes the orbit.</item>
    /// <item>Otherwise the node's Δv in the orbital basis at the node's own epoch
    /// (<see cref="ManoeuvrePlan.GetNodeBasisAtEpoch"/>: chained trajectory, prior nodes folded in,
    /// propagated forward or back to the node).</item>
    /// <item>If that cannot be computed this frame, the last direction computed for the same node —
    /// never the vessel's current basis.</item>
    /// </list>
    /// <para>
    /// CORRECTION (playtest 2026-09-29): this first used the current state's basis, so the marker
    /// swept across the ball during the coast to a circularisation node; then it still fell back to
    /// the current basis past the node's epoch, mid-burn, and on failure. The user's rule: the marker
    /// always stays on its spot unless the node is deleted.
    /// </para>
    /// </summary>
    private Vec3? NodeBurnDirection(int nodeIndex)
    {
        if (nodeIndex < 0 || nodeIndex >= ManoeuvrePlan.Count)
            return null;
        if (_lastNodeBurnDirection.Count > ManoeuvrePlan.Count + 8)
        {
            var live = new HashSet<ManoeuvreNode>(ManoeuvrePlan.Nodes);
            foreach (var stale in _lastNodeBurnDirection.Keys.Where(k => !live.Contains(k)).ToList())
                _lastNodeBurnDirection.Remove(stale);
        }
        var node = ManoeuvrePlan.Nodes[nodeIndex];

        if (_burnExecution.IsActive && _burnTargetNodeIndex == nodeIndex
            && _burnExecution.BurnDirection.SqrMagnitude > 1e-18)
            return _burnExecution.BurnDirection.Normalized;

        // Plan 1574: the navball and the hold ask for this twice a frame; a coasting vessel's nodes have the same basis from one frame to the next (the fold is kept).
        OrbitalBasis?[]? bases = null;
        try
        {
            if (World.Vessels.Count > PrimaryVesselIndex)
                bases = _chainCache.Bases(ManoeuvrePlan, World.Vessels[PrimaryVesselIndex].Vessel, World.Bodies, World.BodyPositions, World.BodyVelocities);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Plan 1599: a node whose orbit the two-body maths refuses keeps its last good direction; it must never take the frame down.
            bases = null;
        }
        if (bases is not null && nodeIndex < bases.Length && bases[nodeIndex] is { } basis)
        {
            var burn = basis.ToInertial(node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial);
            if (burn.SqrMagnitude > 0)
            {
                _lastNodeBurnDirection[node] = burn.Normalized;
                return burn.Normalized;
            }
        }

        return _lastNodeBurnDirection.TryGetValue(node, out var last) ? last : null;
    }

    /// <summary>Last good burn direction per node (keyed by the node value, so an edit is a new
    /// key); see <see cref="NodeBurnDirection"/>. Pruned to the plan's current nodes.</summary>
    private readonly Dictionary<ManoeuvreNode, Vec3> _lastNodeBurnDirection = new();

    private readonly ChainedStateCache _chainCache = new();

    /// <summary>Plan 1574: the kept fold of the manoeuvre plan the node panel, the navball, the landing aids and the target's approaches share (a test and the harness read its hits and misses).</summary>
    public ChainedStateCache ChainCache => _chainCache;

    /// <summary>
    /// True when RCS is on and the player is commanding a translation or a rotation. Plan 142: RCS thrusters push the
    /// vessel as well as turning it (a translation command is pure force, and a rotation command's thrusters do not
    /// cancel when the layout is off-centre), but a craft coasting on rails integrates no force at all. While this is
    /// true the step runs in physics, so the net force reaches the velocity; it hands back to rails on the first step
    /// the commands stop.
    /// </summary>
    private bool RcsFiringDemanded() =>
        RcsEnabled
        && _rcsByPartName is { Count: > 0 } rcsParts
        && World.Vessels.Count > PrimaryVesselIndex
        && World.Vessels[PrimaryVesselIndex].AssemblyParts is { } demandParts
        && demandParts.Any(p => p.PartName is not null && rcsParts.ContainsKey(p.PartName))
        && (System.Math.Abs(_controls.TranslateRight) + System.Math.Abs(_controls.TranslateUp)
            + System.Math.Abs(_controls.TranslateForward) > 1e-9
            || System.Math.Abs(_controls.PitchRate) + System.Math.Abs(_controls.YawRate)
            + System.Math.Abs(_controls.RollRate) > 1e-9);

    /// <summary>
    /// Plan 1739: whether the attitude controller (reaction wheels, SAS) must run this step on a craft that is landed or held on the ground, where the
    /// flight session would otherwise stay on rails with no throttle and never integrate rotation. A command the controller acts on is a rotation
    /// command (the roll key; a rover's pitch and yaw drive its wheels and are not an attitude command), or a spin the craft still carries, which SAS
    /// then damps and holds. Without this a craft parked on rails never runs its controller when the roll key is pressed.
    /// </summary>
    private bool AttitudeCommandDemanded()
    {
        if (!AttitudeDynamicsAvailable())
            return false;
        var commanded = _isRover
            ? System.Math.Abs(_controls.RollRate)
            : System.Math.Abs(_controls.PitchRate) + System.Math.Abs(_controls.YawRate) + System.Math.Abs(_controls.RollRate);
        return commanded > 1e-9 || (_attitude is { } attitude && attitude.AngularVelocity.Magnitude > 1e-6);
    }

    /// <summary>
    /// Advance rotation alone under real control torque — the rails-coast counterpart to the
    /// attitude integration <see cref="StepPowered"/> gets from <c>AdvancePowered</c>. No
    /// aerodynamic torque here: a vessel on rails is by definition not in atmosphere thick enough
    /// to need physics.
    /// </summary>
    private void AdvanceAttitudeOnly(double deltaTime)
    {
        // Plan 2062: the hold's rate loop is stable only within PhysicsMaxStep (its gain times the step must stay under 2), so a longer
        // tick is split, as the powered path splits it, and the control law runs again in each sub-step.
        _railsWheelTorque = Vec3.Zero;
        var remaining = deltaTime;
        while (remaining > 0)
        {
            var dt = remaining < PhysicsMaxStep ? remaining : PhysicsMaxStep;
            AdvanceAttitudeSubStep(dt);
            remaining -= dt;
        }
    }

    private void AdvanceAttitudeSubStep(double deltaTime)
    {
        _railsWheelTorque = Vec3.Zero;
        if (!AttitudeDynamicsAvailable() || _attitude is not { } attitude)
            return;

        var assemblyParts = World.Vessels[PrimaryVesselIndex].AssemblyParts!;
        var (centreOfMass, momentOfInertia) = MassOf(assemblyParts);
        if (momentOfInertia <= 0)
            return;

        _momentOfInertia = momentOfInertia;
        _attitudeDynamicsActive = true;

        // Same hold decision the powered path makes — see MaintainHoldAttitude for why this must not
        // be a second, independent copy.
        MaintainHoldAttitude(attitude.Orientation);

        var reactionWheelTorque = _reactionWheelsByPartName is null || IsOutOfPower
            ? default
            : Data.Parts.ReactionWheelData.SumForParts(
                _reactionWheelsByPartName, assemblyParts.Select(p => p.PartName));

        var result = ControlFrames.ControlTorqueInFrame(
            ControlFrame,
            _controls,
            attitude,
            momentOfInertia,
            reactionWheelTorque,
            BuildRcsThrusters(assemblyParts, centreOfMass, _rcsByPartName, _partCatalogueByName, World.Vessels[PrimaryVesselIndex].SelectedVariants),
            RcsEnabled,
            stabilityAssist: AssistActive,
            holdAttitude: _holdAttitude,
            isGroundedAndWheeled: _isRover);

        var torque = result.Torque;
        LastControlTorque = result; // plan 2061: the last physics step's control law result (diagnostics)
        // Plan 370: the wheels' share of this step, for the electric draw. A vessel coasting on rails has no flight session to read it from.
        _railsWheelTorque = result.ReactionWheelTorque;
        if (result.RcsPropellantMassFlowKgPerSec > 0
            && result.RcsResourceName is { } resource
            && !IsClampHeld
            && World.Vessels[PrimaryVesselIndex].Inventory is { } inventory)
        {
            var requestedUnits = ResourceUnitsFor(
                inventory, resource, result.RcsPropellantMassFlowKgPerSec * deltaTime);
            if (requestedUnits > 0)
            {
                var (after, drained) = inventory.Drain(resource, requestedUnits, ResourceFlowMode.AllVessel);
                if (drained <= 0)
                    torque = Vec3.Zero;
                else
                {
                    if (drained < requestedUnits)
                        torque *= drained / requestedUnits;
                    if (!UnlimitedPropellant)
                        World.ReplaceInventory(PrimaryVesselIndex, after);
                }
            }
        }

        _attitude = AttitudeState.Integrate(attitude, torque, momentOfInertia, deltaTime);
        _controls = _controls with { Attitude = _attitude.Value.Orientation };
        _flight = _flight?.WithAttitude(_attitude);
    }

    /// <summary>
    /// Convert a propellant mass to resource units via the tank's density, mirroring
    /// <c>PoweredPhysics</c>'s conversion. Returns 0 when the vessel carries no such tank.
    /// </summary>
    private static double ResourceUnitsFor(ResourceInventory inventory, string resourceName, double massKg)
    {
        if (massKg <= 0)
            return 0;
        var idx = inventory.IndexOf(resourceName);
        if (idx < 0)
            return 0;
        var density = inventory.Tanks[idx].Definition.DensityKgPerUnit;
        return density > 0 ? massKg / density : 0;
    }

    /// <summary>
    /// Re-elementise any live physics state and drop the flight session so the next
    /// advance is Kepler-only. Used when entering rails warp (10×+).
    /// </summary>
    private void DropPhysicsToRails()
    {
        if (_flight is not { Mode: FlightMode.Physics, ActivePhysics: { } phys })
        {
            _flight = null;
            return;
        }

        if (World.Vessels.Count > PrimaryVesselIndex)
        {
            var body = FindBody(World, phys.DominantBodyId);
            World.ReplaceVessel(PrimaryVesselIndex, RailsFromPhysics(phys, body, _flight.Name));
        }

        _flight = null;
    }

    /// <summary>
    /// Camera-local presentation frame (origin = primary vessel by default).
    /// </summary>
    /// <remarks>
    /// The orientation handed to the presentation layer is <see cref="EffectiveAttitude"/>, i.e. the
    /// physics-integrated one whenever attitude dynamics is running. Rendering
    /// <c>FlightControls.Attitude</c> unconditionally — which is what 021d shipped — meant the
    /// vessel on screen kept following the old kinematic integrator no matter what the simulation
    /// computed, making all of 019–021 invisible in the live scene.
    /// </remarks>
    public RenderFrameSnapshot CaptureFrame(Vec3? cameraOriginInertial = null, int primaryVesselIndex = 0, double? blendAlpha = null)
    {
        VesselForceSnapshot? primaryForceSnapshot = null;
        if (_flight is { } flight && World.Vessels.Count > primaryVesselIndex)
        {
            var vessel = World.Vessels[primaryVesselIndex];
            var body = FindBody(World, flight.DominantBodyId);
            primaryForceSnapshot = BuildForceSnapshot(flight, body, vessel, UniversalTime);
        }
        UpdateCrewLoad(primaryForceSnapshot);

        // Plan 039e: per-wheel live state (steering/spin/compression), keyed by PartInstanceId so
        // BuildRenderParts can look each one up without colliding on shared part names (a rover's
        // four wheels are usually the same part, mounted four times).
        IReadOnlyDictionary<string, Physics.WheelState>? wheelStatesByInstanceId = null;
        if (_wheelParts is { Count: > 0 } wheelParts && _wheelStates is { } wheelStates
            && wheelStates.Length == wheelParts.Count)
        {
            var byInstanceId = new Dictionary<string, Physics.WheelState>(wheelParts.Count, StringComparer.Ordinal);
            for (var i = 0; i < wheelParts.Count; i++)
                byInstanceId[wheelParts[i].PartInstanceId] = wheelStates[i];
            wheelStatesByInstanceId = byInstanceId;
        }

        return SimPresentationAdapter.Capture(World, cameraOriginInertial, primaryVesselIndex, EffectiveAttitude,
            _flight?.LastGimbalPitchRadians ?? 0.0, _flight?.LastGimbalYawRadians ?? 0.0,
            primaryForceSnapshot, wheelStatesByInstanceId, _burningEnginePartIds,
            _controlSurfaces.DeflectionsRadians,
            ControlFrame,
            ServoParts.HasServos || ServoParts.HasRotors ? capturedIndex => capturedIndex < World.Vessels.Count ? ServoJointPoses(World.Vessels[capturedIndex]) : null : null,
            ServoParts.HasRotors ? capturedIndex => capturedIndex == primaryVesselIndex ? SpunPartsForRender(primaryVesselIndex) : null : null,
            LeftWheelSnapshot,
            _debrisBurning.Count > 0 ? burnIndex => BurningEnginesOfVessel(burnIndex) : null,
            _moduleStates.Count > 0 ? ModuleStatesOfVessel : null,
            blendAlpha is null ? null : _poseBlend, blendAlpha ?? 1.0, hiddenObjectsOfVessel: _hiddenModelObjects.Count > 0 ? HiddenObjectsOfVessel : null); // plan 1485: between two physics ticks, the blend of the last two
    }

    /// <summary>
    /// The vessel's authoritative orientation: the physics-integrated attitude when attitude
    /// dynamics is driving rotation, otherwise the kinematic <see cref="FlightControls.Attitude"/>.
    /// </summary>
    public Quat EffectiveAttitude =>
        AttitudeDynamicsAvailable() && _attitude is { } a ? a.Orientation : _controls.Attitude;

    /// <summary>True when the last physics step advanced rotation through real attitude dynamics.</summary>
    public bool AttitudeDynamicsActive => _attitudeDynamicsActive;

    /// <summary>
    /// How many bodies in this session have a usable <c>AtmosphereSource</c>. Zero means no drag,
    /// no lift and no aerodynamic torque anywhere in the session — worth asserting on, because the
    /// symptom in-game is indistinguishable from "aero is implemented but weak".
    /// </summary>
    public int AtmosphereBodyCount => _atmospheresByBodyId?.Count ?? 0;

    /// <summary>How many parts have resolvable drag-cube data. See <see cref="AtmosphereBodyCount"/>.</summary>
    public int DragCubePartCount => _dragCubesByPartName?.Count ?? 0;

    /// <summary>Moment of inertia (kg·m²) about the vessel CoM from the last step; 0 before the first.</summary>
    public double MomentOfInertiaAboutCom => _momentOfInertia;

    /// <summary>
    /// Body-frame angular velocity (rad/s) under attitude dynamics; zero when the kinematic path is
    /// driving rotation, which has no rate state of its own.
    /// </summary>
    public Vec3 AngularVelocity => _attitude?.AngularVelocity ?? Vec3.Zero;

    /// <summary>
    /// Player-facing RCS toggle. When off, RCS thrusters contribute no torque and burn no
    /// propellant; reaction wheels are unaffected.
    /// </summary>
    public bool RcsEnabled { get; set; }

    /// <summary>Flip <see cref="RcsEnabled"/> and return the new state.</summary>
    public bool ToggleRcs() => RcsEnabled = !RcsEnabled;

    /// <summary>
    /// Nearby vessels currently unpacked off rails (docs/09 §1.4.7 orbit unpack/pack).
    /// The primary's physics lives on <c>_flight</c>, not here.
    /// </summary>
    private readonly Dictionary<int, PhysicsState> _unpacked = new();
    private int? _pendingAutoCaptureIndex;

    /// <summary>
    /// Plan 090: pieces that have just left the primary and are exempt from the bounding-sphere collision
    /// with it, keyed by the piece's first part instance id (vessel indices shift, ids do not).
    /// </summary>
    private readonly HashSet<string> _separating = new(StringComparer.Ordinal);

    /// <summary>First part id of the primary the <see cref="_separating"/> pieces left; a different primary voids the set.</summary>
    private string? _separatingFrom;

    /// <summary>How many pieces are currently exempt from colliding with the primary they left (plan 090).</summary>
    public int SeparatingPieceCount => _separating.Count;

    /// <summary>True when vessel <paramref name="vesselIndex"/> is a freshly separated piece still exempt from colliding with the primary.</summary>
    public bool IsSeparating(int vesselIndex)
    {
        var id = FirstPartId(vesselIndex);
        return id is not null && _separating.Contains(id);
    }

    private string? FirstPartId(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return null;
        var parts = World.Vessels[vesselIndex].AssemblyParts;
        return parts is { Count: > 0 } ? parts[0].PartInstanceId : null;
    }

    /// <summary>Record the pieces <c>World.DecouplerSplit</c> just appended from index <paramref name="firstNew"/>; ground fixtures are not recorded.</summary>
    private void RecordSeparatingPieces(int firstNew)
    {
        var from = FirstPartId(PrimaryVesselIndex);
        if (from is null)
            return;
        if (_separatingFrom != from)
            _separating.Clear();
        _separatingFrom = from;
        for (var i = firstNew; i < World.Vessels.Count; i++)
        {
            if (World.Vessels[i].Kind == VesselKind.GroundFixture)
                continue;
            var id = FirstPartId(i);
            if (id is not null)
                _separating.Add(id);
        }
    }

    /// <summary>
    /// Forget the set when the primary is no longer the vessel the pieces left, and drop ids that match
    /// no vessel any more (crashed, destroyed), so the set cannot grow without bound.
    /// </summary>
    private void PruneSeparating()
    {
        if (_separating.Count == 0)
            return;
        if (FirstPartId(PrimaryVesselIndex) != _separatingFrom)
        {
            _separating.Clear();
            return;
        }

        var live = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var id = FirstPartId(i);
            if (id is not null)
                live.Add(id);
        }
        _separating.RemoveWhere(id => !live.Contains(id));
    }

    /// <summary>
    /// True while vessel <paramref name="vesselIndex"/> is a separating piece whose bounding sphere still
    /// overlaps the primary's: it is skipped by the collision. The first step the spheres no longer overlap
    /// the exemption ends and the piece collides normally from then on.
    /// </summary>
    private bool IsExemptFromPrimaryCollision(int vesselIndex, double distance, double minDistance)
    {
        if (_separating.Count == 0)
            return false;
        var id = FirstPartId(vesselIndex);
        if (id is null || !_separating.Contains(id))
            return false;
        if (distance < minDistance)
            return true;
        _separating.Remove(id);
        return false;
    }

    /// <summary>
    /// Plan 639: ends the separation exemption of vessel <paramref name="vesselIndex"/> (it is a normal piece from the next step on). The exemption used to last while the
    /// two bounding spheres overlapped (tens of metres for a rocket), so a stage that fell against the stack it left met no collider; now it lasts only while the part
    /// boxes themselves touch at the joint (<see cref="ResolveUnpackedCollisions"/>, <see cref="ResolveHeldPieceCollisions"/>).
    /// </summary>
    private void EndSeparationExemption(int vesselIndex)
    {
        if (_separating.Count == 0)
            return;
        if (FirstPartId(vesselIndex) is { } id)
            _separating.Remove(id);
    }

    /// <summary>
    /// Index of the targeted other vessel, or null. Always a non-primary slot when set.
    /// </summary>
    public int? TargetVesselIndex
    {
        get => _targetVesselIndex;
        private set
        {
            _targetVesselIndex = value;
            if (value is null)
                _targetPartId = null; // plan 1350
            // Plan 416: one target at a time, a vessel or a body.
            if (value is not null)
            {
                TargetBodyId = null;
                _targetWaypoint = null;
            }
        }
    }

    private int? _targetVesselIndex;

    /// <summary>True when vessel <paramref name="index"/> is inside the physics bubble.</summary>
    public bool IsNearbyVesselInPhysics(int index) => _unpacked.ContainsKey(index);

    /// <summary>
    /// Plan 2247: a neighbour's physics state is dropped so its next unpack reads its rails record again (the harness moves a neighbour's record with it;
    /// a state kept in physics would ignore the move).
    /// </summary>
    public void ForgetNeighbourPhysics(int index) => _unpacked.Remove(index);

    /// <summary>Last <see cref="TryDockWithTarget"/> failure reason, or null after a success or no attempt.</summary>
    public string? LastDockFailureReason { get; private set; }

    /// <summary>
    /// Place a second vessel a few tens of metres along the primary's body +X, matching its
    /// velocity about the same body — a relative hover, so translation RCS can close (plan 023c).
    /// If another non-primary vessel already exists, target that instead of spawning.
    /// </summary>
    public bool SpawnDockingTarget(double offsetMetres = DockingTargetOffsetMetres)
    {
        if (HasTargetableVessel())
        {
            CycleTarget();
            return TargetVesselIndex is not null;
        }

        if (!TryGetPrimaryRelativeState(out var rel, out var body) || body.Mu <= 0)
            return false;

        var offset = EffectiveAttitude.Rotate(Vec3.UnitX) * offsetMetres;
        var targetState = new StateVector(rel.Position + offset, rel.Velocity);
        try
        {
            var elements = TwoBody.ElementsFromState(body.Mu, targetState, UniversalTime, body.Id);
            World.AddVessel(new RailsVessel(body.Id, elements, UniversalTime, name: "TargetProbe"));
        }
        catch (ArgumentException)
        {
            return false;
        }

        TargetVesselIndex = World.Vessels.Count - 1;
        LastDockFailureReason = null;
        return true;
    }

    /// <summary>
    /// Wipe the current vessels and put one copy of <paramref name="absoluteCraftPath"/> in a
    /// circular 100 km orbit. Developer fixture for quick flight testing.
    /// </summary>
    public bool TrySpawnSingleCraftOrbital(
        string absoluteCraftPath,
        PartCatalogue catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        double altitudeMetres = OrbitalDockingPairAltitudeMetres)
    {
        if (string.IsNullOrEmpty(absoluteCraftPath) || !File.Exists(absoluteCraftPath))
            return false;
        if (catalogue.Parts.Count == 0)
            return false;

        var body = FindBody(World, PadBodyId);
        if (body.EquatorialRadius is not double radius || radius <= 0 || body.Mu <= 0)
            return false;

        var craft = ReadOrbitalCraftFile(absoluteCraftPath, catalogue);
        if (craft is null)
            return false;
        var assembly = CraftAssembly.Build(craft, catalogue, resourceDensities);
        var partNames = assembly.Parts.Select(p => p.PartName).ToList();
        var maxIstg = 0;
        foreach (var part in assembly.Parts)
        {
            if (part.Stage is int stage && stage > maxIstg)
                maxIstg = stage;
        }

        var ut = UniversalTime;
        _unpacked.Clear();
        _crashPieces.Clear(); // plan 729
        _separating.Clear();

        var primary = CraftSpawn.ToCircularOrbit(
            craft, catalogue, body, altitudeMetres, ut,
            allowMissingParts: true, useAssemblyCom: true,
            resourceDensities: resourceDensities, currentStage: maxIstg, meanAnomalyRadians: 0,
            vesselName: VesselNameFor(craft, absoluteCraftPath));

        _heldAttitudeBodyFixed.Clear();
        while (World.Vessels.Count > 0)
            World.RemoveVessel(World.Vessels.Count - 1);

        var att0 = FlightControls.LookRotation(primary.Vessel.RelativeState(body.Mu).Velocity, primary.Vessel.RelativeState(body.Mu).Position);

        World.AddVessel(primary.Vessel, primary.Inventory, partNames, sit: null,
            assemblyParts: assembly.Parts, attitude: att0);
        var savedDeploy = CraftDeployStates.ForLaunch(craft, assembly.Parts, catalogue.ByName, _dragCubesByPartName);
        if (savedDeploy.Count > 0)
            World.SetDeployStates(PrimaryVesselIndex, savedDeploy);
        // Engine thrust limits from the craft file (plan 075 Block C)
        var craftThrustLimits = CraftDeployStates.ReadThrustLimits(craft);
        if (craftThrustLimits.Count > 0)
            World.SetThrustLimits(PrimaryVesselIndex, craftThrustLimits);
        var (craftSteerEnabled, craftSteerInvert, craftSteerAuto) = CraftDeployStates.ReadWheelSteering(craft);
        if (craftSteerEnabled.Count + craftSteerInvert.Count + craftSteerAuto.Count > 0)
            World.SetWheelSteering(PrimaryVesselIndex, craftSteerEnabled.Count > 0 ? craftSteerEnabled : null,
                craftSteerInvert.Count > 0 ? craftSteerInvert : null, craftSteerAuto.Count > 0 ? craftSteerAuto : null);
        // Engine modes and auto-switch from the craft file (plan 092)
        CraftDeployStates.ReadEngineModes(craft, out var craftEngineModes, out var craftAutoSwitch);
        if (craftEngineModes.Count > 0)
            World.SetEngineModes(PrimaryVesselIndex, craftEngineModes);
        if (craftAutoSwitch.Count > 0)
            World.SetEngineAutoSwitch(PrimaryVesselIndex, craftAutoSwitch);
        // Fuel cells that the craft saved running (plan 195; stock craft save them off)
        var craftConverters = CraftDeployStates.ReadConverterStates(craft);
        if (craftConverters.Count > 0)
            World.SetConverterStates(PrimaryVesselIndex, craftConverters);
        // Probe cores that the craft saved hibernating (plan 197)
        var (craftAsleep, craftOnWarp) = CraftDeployStates.ReadHibernationStates(craft);
        if (craftAsleep.Count > 0)
            World.SetHibernationStates(PrimaryVesselIndex, craftAsleep);
        if (craftOnWarp.Count > 0)
            World.SetHibernateOnWarp(PrimaryVesselIndex, craftOnWarp);
        // Part variants (plan 209): the variant each variant part was built in
        var craftVariants = CraftDeployStates.ReadSelectedVariants(craft, catalogue.ByName);
        if (craftVariants.Count > 0)
            World.SetSelectedVariants(PrimaryVesselIndex, craftVariants);
        // Plan 375: the craft's action-group assignments
        ApplyCraftActionAssignments(World, PrimaryVesselIndex, craft, catalogue.ByName);
        // Plan 432: the servos' and rotors' settings
        ApplyCraftServoStates(World, PrimaryVesselIndex, craft, catalogue.ByName);

        var mass = primary.Inventory?.TotalMassKg ?? 1.0;
        var phys = PhysicsState.FromRails(World.Vessels[PrimaryVesselIndex].Vessel, body.Mu, mass);
        var seeded = att0;
        var seededState = new AttitudeState(seeded, Vec3.Zero);
        _flight = FlightSession.FromPhysics(phys, _flight?.Policy, World.Vessels[PrimaryVesselIndex].Vessel.Name)
            .WithAttitude(seededState);
        _attitude = seededState;
        _controls = new FlightControls(0, seeded);
        // Plan 094: the hold stability assist kept belongs to the previous flight (a pad launch's
        // attitude); left in place it turned the new craft ~180 degrees within 10 s. Back to hold-current.
        StabilityHoldMode = StabilityHoldMode.Current;
        // Plan 046 Phase A: use activated-engine thruster instead of first-engine-in-order
        _thruster = null;
        InitializeActivatedEnginesAtSpawn();
        CraftSource = absoluteCraftPath;
        AftClearance = assembly.AftClearance;
        SpawnedOnPad = false;
        ClearPadDeckLatch("orbital spawn");
        _restingSurfaceRadiusMetres = 0;
        IsLanded = false;
        IsCrashed = false;
        ResetFlightRecord();
        Frozen = false;
        RcsEnabled = true;
        ClearTarget();
        LastDockFailureReason = null;
        SetViewMode(FlightViewMode.Orbit);
        return true;
    }

    /// <summary>
    /// Developer fixture (plan 122): add one more craft, from <paramref name="absoluteCraftPath"/>, in a circular orbit
    /// <paramref name="altitudeMetres"/> above the surface of body <paramref name="bodyId"/>, at the given mean anomaly.
    /// The primary and every other vessel are left alone, so control can be switched to it. Returns its index,
    /// or -1 when the craft or body cannot be used.
    /// </summary>
    public int TryAddOrbitalVessel(
        string absoluteCraftPath,
        PartCatalogue catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        int bodyId,
        double altitudeMetres,
        double meanAnomalyDegrees)
    {
        if (string.IsNullOrEmpty(absoluteCraftPath) || !File.Exists(absoluteCraftPath) || catalogue.Parts.Count == 0)
            return -1;
        BodyRecord? found = null;
        foreach (var b in World.Bodies)
        {
            if (b.Id == bodyId)
                found = b;
        }
        if (found is not { } body || body.EquatorialRadius is not double radius || radius <= 0 || body.Mu <= 0)
            return -1;

        var craft = ReadOrbitalCraftFile(absoluteCraftPath, catalogue);
        if (craft is null)
            return -1;
        var assembly = CraftAssembly.Build(craft, catalogue, resourceDensities);
        var partNames = assembly.Parts.Select(p => p.PartName).ToList();
        var maxIstg = 0;
        foreach (var part in assembly.Parts)
        {
            if (part.Stage is int stage && stage > maxIstg)
                maxIstg = stage;
        }

        var spawned = CraftSpawn.ToCircularOrbit(
            craft, catalogue, body, altitudeMetres, UniversalTime,
            allowMissingParts: true, useAssemblyCom: true,
            resourceDensities: resourceDensities, currentStage: maxIstg,
            meanAnomalyRadians: meanAnomalyDegrees * System.Math.PI / 180.0,
            vesselName: VesselNameFor(craft, absoluteCraftPath));
        var rel = spawned.Vessel.RelativeState(body.Mu);
        var attitude = FlightControls.LookRotation(rel.Velocity, rel.Position);
        World.AddVessel(spawned.Vessel, spawned.Inventory, partNames, sit: null,
            assemblyParts: assembly.Parts, attitude: attitude);
        return World.Vessels.Count - 1;
    }

    /// <summary>
    /// Plan 2251b: a developer fixture like <see cref="TryAddOrbitalVessel"/>, for a craft that sits across the track from the primary: it is
    /// <paramref name="metres"/> from the primary along the orbit's normal (the primary's position cross its velocity), at the primary's velocity, so its
    /// orbit is the primary's to a fraction of a metre and the two stay together on rails. Returns its index, or -1 when the craft or body cannot be used.
    /// </summary>
    public int TryAddOrbitalVesselAcrossTrack(
        string absoluteCraftPath,
        PartCatalogue catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        int bodyId,
        double metres)
    {
        if (string.IsNullOrEmpty(absoluteCraftPath) || !File.Exists(absoluteCraftPath) || catalogue.Parts.Count == 0)
            return -1;
        BodyRecord? found = null;
        foreach (var b in World.Bodies)
        {
            if (b.Id == bodyId)
                found = b;
        }
        if (found is not { } body || body.EquatorialRadius is not double radius || radius <= 0 || body.Mu <= 0)
            return -1;
        var primaryRel = World.Vessels[PrimaryVesselIndex].Vessel.RelativeState(body.Mu);
        var normal = Vec3.Cross(primaryRel.Position, primaryRel.Velocity).Normalized;

        var craft = ReadOrbitalCraftFile(absoluteCraftPath, catalogue);
        if (craft is null)
            return -1;
        var assembly = CraftAssembly.Build(craft, catalogue, resourceDensities);
        var partNames = assembly.Parts.Select(p => p.PartName).ToList();
        var maxIstg = 0;
        foreach (var part in assembly.Parts)
        {
            if (part.Stage is int stage && stage > maxIstg)
                maxIstg = stage;
        }

        // The spawn gives the craft its parts, mass and inventory; its orbit is then replaced by the primary's state, offset across the track.
        var spawned = CraftSpawn.ToCircularOrbitRadius(
            craft, catalogue.Parts.ToDictionary(p => p.Name, StringComparer.Ordinal), body, radiusFromCentre: primaryRel.Position.Magnitude, UniversalTime,
            allowMissingParts: true, useAssemblyCom: true,
            resourceDensities: resourceDensities, currentStage: maxIstg,
            meanAnomalyRadians: 0, vesselName: VesselNameFor(craft, absoluteCraftPath));
        // The parts sit at a vessel's origin, not at its centre of mass (the sim's position): the port's origin is put <paramref name="metres"/> from the
        // primary's origin, so the port is where its parts are across the track (plan 2251b). Centres of mass are taken in the inertial frame.
        var primaryRecord = World.Vessels[PrimaryVesselIndex];
        var primaryAttitude = EffectiveAttitude; // the primary's own attitude (the record's is the one it was spawned with)
        var primaryComInertial = primaryAttitude.Rotate(CraftAssembly.AssemblyToBodyPosition(CraftAssembly.ComputeCom(primaryRecord.AssemblyParts ?? new List<CraftAssemblyPart>())));
        var originPrimary = primaryRel.Position - primaryComInertial;
        var attitude = FlightControls.LookRotation(primaryRel.Velocity, primaryRel.Position);
        var portComInertial = attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(CraftAssembly.ComputeCom(assembly.Parts)));
        var state = new StateVector(originPrimary + normal * metres + portComInertial, primaryRel.Velocity);
        var elements = TwoBody.ElementsFromState(body.Mu, state, UniversalTime, body.Id);
        var placed = spawned with { Vessel = new RailsVessel(body.Id, elements, UniversalTime, VesselNameFor(craft, absoluteCraftPath)) };
        World.AddVessel(placed.Vessel, placed.Inventory, partNames, sit: null,
            assemblyParts: assembly.Parts, attitude: attitude);
        return World.Vessels.Count - 1;
    }

    /// <summary>
    /// Developer fixture (plan 114): move and push the primary while it is in physics, inertial frame, to
    /// set up a collision pass in the harness. False when the primary is on rails.
    /// </summary>
    public bool NudgePrimary(Vec3 positionChange, Vec3 velocityChange)
    {
        if (_flight?.ActivePhysics is not { } phys)
            return false;
        phys = phys with { Position = phys.Position + positionChange, Velocity = phys.Velocity + velocityChange };
        _flight = FlightSession.FromPhysics(phys, _flight.Policy, _flight.Name)
            .WithAttitude(_flight.Attitude ?? _attitude);
        return true;
    }

    /// <summary>
    /// Wipe the current vessels and put two copies of <paramref name="absoluteCraftPath"/> in a
    /// circular 100 km orbit, <see cref="OrbitalDockingPairSeparationMetres"/> apart along-track,
    /// with the second already targeted. Primary is in physics so RCS translation works.
    /// Developer fixture for 023c — not a game feature.
    /// </summary>
    public bool TrySpawnOrbitalDockingPair(
        string absoluteCraftPath,
        PartCatalogue catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        double altitudeMetres = OrbitalDockingPairAltitudeMetres,
        double separationMetres = OrbitalDockingPairSeparationMetres)
    {
        if (string.IsNullOrEmpty(absoluteCraftPath) || !File.Exists(absoluteCraftPath))
            return false;
        if (catalogue.Parts.Count == 0)
            return false;

        var body = FindBody(World, PadBodyId);
        if (body.EquatorialRadius is not double radius || radius <= 0 || body.Mu <= 0)
            return false;

        var craft = ReadOrbitalCraftFile(absoluteCraftPath, catalogue);
        if (craft is null)
            return false;
        var assembly = CraftAssembly.Build(craft, catalogue, resourceDensities);
        var partNames = assembly.Parts.Select(p => p.PartName).ToList();
        var maxIstg = 0;
        foreach (var part in assembly.Parts)
        {
            if (part.Stage is int stage && stage > maxIstg)
                maxIstg = stage;
        }

        var orbitRadius = radius + altitudeMetres;
        var meanAnomalyOffset = separationMetres / orbitRadius;
        var ut = UniversalTime;
        _unpacked.Clear();
        _crashPieces.Clear(); // plan 729
        _separating.Clear();

        var primary = CraftSpawn.ToCircularOrbit(
            craft, catalogue, body, altitudeMetres, ut,
            allowMissingParts: true, useAssemblyCom: true,
            resourceDensities: resourceDensities, currentStage: maxIstg, meanAnomalyRadians: 0,
            vesselName: VesselNameFor(craft, absoluteCraftPath));
        var target = CraftSpawn.ToCircularOrbit(
            craft, catalogue, body, altitudeMetres, ut,
            allowMissingParts: true, useAssemblyCom: true,
            resourceDensities: resourceDensities, currentStage: maxIstg,
            meanAnomalyRadians: meanAnomalyOffset,
            vesselName: VesselNameFor(craft, absoluteCraftPath));

        _heldAttitudeBodyFixed.Clear();
        while (World.Vessels.Count > 0)
            World.RemoveVessel(World.Vessels.Count - 1);

        var rel0 = primary.Vessel.RelativeState(body.Mu);
        var rel1 = target.Vessel.RelativeState(body.Mu);
        var toTarget = rel1.Position - rel0.Position;
        // Plan 094: turn each craft so its docking port, not its nose, faces the other one.
        var att0 = PortFacingAttitude(assembly.Parts, toTarget, rel0.Position);
        var att1 = PortFacingAttitude(assembly.Parts, toTarget * -1.0, rel1.Position);

        World.AddVessel(primary.Vessel, primary.Inventory, partNames, sit: null,
            assemblyParts: assembly.Parts, attitude: att0);
        World.AddVessel(target.Vessel, target.Inventory, partNames, sit: null,
            assemblyParts: assembly.Parts, attitude: att1);

        var mass = primary.Inventory?.TotalMassKg ?? 1.0;
        var phys = PhysicsState.FromRails(World.Vessels[PrimaryVesselIndex].Vessel, body.Mu, mass);
        const double closingMetresPerSecond = 0.8;
        if (toTarget.SqrMagnitude > 1e-12)
            phys = phys with { Velocity = phys.Velocity + toTarget.Normalized * closingMetresPerSecond };
        var seeded = att0;
        var seededState = new AttitudeState(seeded, Vec3.Zero);
        _flight = FlightSession.FromPhysics(phys, _flight?.Policy, World.Vessels[PrimaryVesselIndex].Vessel.Name)
            .WithAttitude(seededState);
        _attitude = seededState;
        _controls = new FlightControls(0, seeded);
        // Plan 094: the hold stability assist kept belongs to the previous flight (a pad launch's
        // attitude); left in place it turned the new craft ~180 degrees within 10 s. Back to hold-current.
        StabilityHoldMode = StabilityHoldMode.Current;
        // Plan 046 Phase A: use activated-engine thruster instead of first-engine-in-order
        _thruster = null;
        InitializeActivatedEnginesAtSpawn();
        CraftSource = absoluteCraftPath;
        AftClearance = assembly.AftClearance;
        SpawnedOnPad = false;
        ClearPadDeckLatch("orbital docking-pair spawn");
        _restingSurfaceRadiusMetres = 0;
        IsLanded = false;
        IsCrashed = false;
        ResetFlightRecord();
        Frozen = false;
        RcsEnabled = true;
        TargetVesselIndex = 1;
        LastDockFailureReason = null;
        SetViewMode(FlightViewMode.Docking);
        return true;
    }

    /// <summary>
    /// Body attitude that points the craft's first docking port along <paramref name="direction"/> (world frame),
    /// rolled so body +Y is as close as possible to <paramref name="up"/>. The port's outward axis in the body
    /// frame is the one <see cref="DockingMagnet.PortsOn"/> reports, the same one the dock merge tests for
    /// facing (each port's axis must be within 60 degrees of the line to the other: <c>MinForwardDot</c>).
    /// A craft with no docking port falls back to pointing the nose (body +Z) along the direction.
    /// </summary>
    internal Quat PortFacingAttitude(IReadOnlyList<CraftAssemblyPart>? parts, Vec3 direction, Vec3 up)
    {
        var ports = DockingMagnet.PortsOn(parts, World.DockNodeOf); // plan 1410: an inline port faces sideways, not along the part's +Y
        if (ports.Count == 0)
            return FlightControls.LookRotation(direction, up);
        var dir = direction.Normalized;
        if (dir.SqrMagnitude < 1e-18)
            return Quat.Identity;

        var q0 = DockingMagnet.RotationFromTo(ports[0].BodyOut, dir);
        // Roll about the port axis so the craft's top sits toward "up" (radial).
        var upFlat = up - dir * Vec3.Dot(up, dir);
        var topFlat = q0.Rotate(Vec3.UnitY);
        topFlat -= dir * Vec3.Dot(topFlat, dir);
        if (upFlat.SqrMagnitude < 1e-18 || topFlat.SqrMagnitude < 1e-18)
            return q0;
        var angle = System.Math.Atan2(
            Vec3.Dot(Vec3.Cross(topFlat.Normalized, upFlat.Normalized), dir),
            Vec3.Dot(topFlat.Normalized, upFlat.Normalized));
        return (Quat.FromAxisAngle(dir, angle) * q0).Normalized;
    }

    /// <summary>Cycle the target among non-primary vessels. No-op when none exist.</summary>
    public void CycleTarget()
    {
        if (World.Vessels.Count <= 1)
        {
            TargetVesselIndex = null;
            return;
        }

        var start = TargetVesselIndex ?? PrimaryVesselIndex;
        for (var step = 1; step < World.Vessels.Count; step++)
        {
            var i = (start + step) % World.Vessels.Count;
            if (i != PrimaryVesselIndex && World.Vessels[i].Kind != VesselKind.GroundFixture)
            {
                _targetPartId = null; // plan 1350
                TargetVesselIndex = i;
                return;
            }
        }

        TargetVesselIndex = null;
    }


    /// <summary>
    /// Bookkeeping dock against the current target using <see cref="DockMaxDistanceMetres"/> /
    /// <see cref="DockMaxRelSpeedMetresPerSecond"/>. On success the target index is cleared.
    /// </summary>
    public bool TryDockWithTarget()
    {
        LastDockFailureReason = null;
        if (TargetVesselIndex is not int target || target == PrimaryVesselIndex)
        {
            LastDockFailureReason = TargetBodyId is not null ? "the target is a body, not a vessel" : _targetWaypoint is not null ? "the target is a waypoint, not a vessel" : "no target";
            return false;
        }

        World.SetAttitude(PrimaryVesselIndex, EffectiveAttitude);
        // Merge reads rails. Auto-capture runs before this step's CommitFlightToWorld,
        // so write the live physics CoMs first or the snap uses last-frame (or worse)
        // Kepler state and leaves a multi-metre gap between the ports.
        if (_flight?.ActivePhysics is { } live)
        {
            var body = FindBody(World, live.DominantBodyId);
            World.ReplaceVessel(PrimaryVesselIndex, RailsFromPhysics(live, body, _flight.Name));
            if (_unpacked.TryGetValue(target, out var otherLive))
                World.ReplaceVessel(target, otherLive.ToRails(body.Mu, World.Vessels[target].Vessel.Name));
        }

        var dockedA = ContractsActive ? ContractObservationOfPrimary()?.Key : null; // plan 1399: keys before the merge
        var dockedB = ContractsActive && target < World.Vessels.Count ? ContractObservationOf(target)?.Key : null;
        var result = World.TryDock(
            PrimaryVesselIndex, target, DockMaxDistanceMetres, DockMaxRelSpeedMetresPerSecond);
        if (!result.Success)
        {
            LastDockFailureReason = result.Reason;
            return false;
        }
        ContractsDocked(dockedA, dockedB);
        LockRevertIfControlled(PrimaryVesselIndex); // plan 2301: a dock is a switch for the revert lock (the controlled vessel is always A here)
        NoteDockingSound(DockingSoundKind.Latch, result.HostPortId); // plan 1459

        TargetVesselIndex = null;
        // Plan 286: with the target gone the docking view (target velocity on the navball) has nothing to show; back to the automatic view.
        if (ViewMode == FlightViewMode.Docking)
            ViewMode = FlightViewMode.Auto;
        _unpacked.Clear();
        _crashPieces.Clear(); // plan 729
        _separating.Clear();
        _primaryInventoryMerged = true; // plan 606
        LastDockFailureReason = null;
        SyncPhysicsAfterDock();
        return true;
    }

    /// <summary>
    /// After a bookkeeping merge the survivor's rails origin and inventory mass have changed.
    /// Copy those onto the live physics state so the next render/step does not keep flying
    /// the pre-dock CoM.
    /// </summary>
    private void SyncPhysicsAfterDock()
    {
        if (_flight?.ActivePhysics is not { } phys || World.Vessels.Count <= PrimaryVesselIndex)
            return;

        var body = FindBody(World, phys.DominantBodyId);
        var survivor = World.Vessels[PrimaryVesselIndex];
        var rel = survivor.Vessel.RelativeState(body.Mu);
        var mass = survivor.Inventory?.TotalMassKg ?? phys.Mass;
        if (mass <= 0)
            mass = phys.Mass;
        phys = phys with { Position = rel.Position, Velocity = rel.Velocity, Mass = mass };
        _flight = FlightSession.FromPhysics(phys, _flight.Policy, _flight.Name)
            .WithAttitude(_flight.Attitude ?? _attitude);
    }

    /// <summary>Relative state of the targeted vessel, if any, in the same frame as the primary.</summary>
    public bool TryGetTargetRelativeState(out StateVector state, out BodyRecord body)
    {
        state = default;
        body = default;
        if (TargetVesselIndex is not int i || i < 0 || i >= World.Vessels.Count || i == PrimaryVesselIndex)
            return false;

        var vessel = World.Vessels[i].Vessel;
        body = FindBody(World, vessel.DominantBodyId);
        state = vessel.RelativeState(body.Mu);
        return true;
    }

    private Vec3? TryTargetWorldDirection()
    {
        // Plan 416: any target (a vessel, a planet, a moon), whichever body each is about.
        if (!TryGetTargetRelativeMotion(out var delta, out _))
            return null;
        if (delta.SqrMagnitude < 1e-18)
            return null;
        return delta.Normalized;
    }

    /// <summary>
    /// The direction a hold on the target aims at: the line of sight led ahead by the hold loop's own time constant
    /// (<see cref="StabilityHold.LeadTargetDirection"/>). The attitude loop commands angle / time constant, so a craft that
    /// follows a line of sight turning at w settles w times that constant behind it: 3 degrees off at 6.6 m with the target
    /// drifting 0.4 m/s sideways, which the owner saw as "not pointing at the target" close in.
    /// </summary>
    private Vec3? TryTargetHoldDirection()
    {
        if (!TryGetTargetRelativeMotion(out var delta, out var velocity) || delta.SqrMagnitude < 1e-18)
            return null;
        return StabilityHold.LeadTargetDirection(delta, velocity, FlightControls.AttitudeHoldTimeConstantSeconds);
    }

    private bool TryTargetRelativeKinematics(
        out double? distanceMetres,
        out double? relSpeedMetresPerSecond,
        out Vec3? directionBodyFrame)
    {
        distanceMetres = null;
        relSpeedMetresPerSecond = null;
        directionBodyFrame = null;
        if (!TryGetTargetRelativeMotion(out var delta, out var relativeVelocity))
            return false;

        distanceMetres = delta.Magnitude;
        relSpeedMetresPerSecond = relativeVelocity.Magnitude;
        if (delta.SqrMagnitude > 1e-18)
            directionBodyFrame = ControlAttitude.Inverse.Rotate(delta.Normalized);
        return true;
    }

    /// <summary>
    /// Player-facing stability-assist toggle, <b>on at spawn</b>. While off, reaction wheels and RCS
    /// produce torque only on axes the player is actively commanding, so a vessel keeps whatever
    /// rotation it has and an aerodynamic flip can build. While on, they also work to null
    /// uncommanded rates, holding attitude against disturbance.
    /// </summary>
    /// <remarks>
    /// <b>Deliberately unlike the original, which launches with assist off.</b> Changed on request
    /// 2026-09-03: forgetting to press <c>T</c> is a recurring annoyance and not an interesting
    /// decision to have to remember. The toggle itself is untouched, so the original's behaviour is
    /// one keypress away.
    /// <para>
    /// This does weaken a property 021 established on purpose. `docs/09` records that unconditional
    /// rate-nulling makes a craft immune to aerodynamic departure — release the controls mid-flip
    /// and the wheels spend their full capacity opposing the rotation — and that assist being a
    /// toggle rather than a permanent state is what preserves the possibility of a flip. Defaulting
    /// it on means the default flight experience is the stabilised one; a player who wants a
    /// departure to be able to build has to switch assist off first, which is now an explicit act
    /// rather than the starting condition. That trade is the point of the change, not a side effect
    /// of it, and the tests that guard the departure behaviour drive the flag explicitly rather than
    /// relying on this default.
    /// </para>
    /// </remarks>
    public bool StabilityAssistEnabled { get; set; } = true;

    /// <summary>
    /// Attitude stability assist tries to hold, when it is on and the player is not steering.
    /// Captured when assist engages and refreshed to the live attitude for as long as the player IS
    /// steering, so releasing the stick holds the new heading instead of snapping back to the old
    /// one. Null means "nothing to hold" and assist degrades to pure rate-nulling.
    /// </summary>
    private Quat? _holdAttitude;

    /// <summary>
    /// What stability assist is currently holding, or null when it holds nothing.
    /// <para>
    /// Exposed for diagnosis: with a directional mode selected in orbit the craft produced exactly
    /// zero wheel torque and never rotated, and the two candidate explanations — the resolver
    /// declining (so the hold silently reverts to "hold current", giving a zero error) versus a real
    /// error whose torque is not reaching the wheels — are indistinguishable from outside without
    /// seeing this value.
    /// </para>
    /// </summary>
    public Quat? HoldAttitude => _holdAttitude;

    /// <summary>
    /// Angle in degrees between the craft's attitude and what assist is holding; 0 when nothing is
    /// held. This is the quantity the outer loop turns into commanded torque, so a near-zero reading
    /// beside a visibly wrong attitude means the hold TARGET is wrong, not the controller.
    /// </summary>
    public double HoldAttitudeErrorDegrees
    {
        get
        {
            if (_holdAttitude is not { } hold)
                return 0;
            var error = (EffectiveAttitude.Inverse * hold).Normalized;
            var w = System.Math.Min(1.0, System.Math.Abs(error.W));
            return 2.0 * System.Math.Acos(w) * 180.0 / System.Math.PI;
        }
    }

    /// <summary>True when the selected mode produced a directional hold this step.</summary>
    public bool DirectionalHoldResolved { get; private set; }

    /// <summary>
    /// Which direction stability assist should hold: current attitude, prograde, retrograde, orbital
    /// directions, or a reserved hold-to-target (023c) or hold-to-manoeuvre (023d). Defaults to
    /// <see cref="StabilityHoldMode.Current"/>.
    /// </summary>
    private StabilityHoldMode _holdMode = StabilityHoldMode.Current;

    /// <summary>
    /// The direction stability assist is currently trying to hold.
    /// Changing this clears the stored hold attitude, so switching TO <see cref="StabilityHoldMode.Current"/>
    /// stores the attitude right now, and switching AWAY leaves nothing stale.
    /// </summary>
    public StabilityHoldMode StabilityHoldMode
    {
        get => _holdMode;
        set
        {
            if (!HoldModeAllowed(value))
                return;  // Plan 1457: a mode the craft's service level does not open is refused
            _holdMode = value;
            _holdAttitude = null;  // Clear stored attitude on any mode change
        }
    }

    /// <summary>Flip <see cref="StabilityAssistEnabled"/> and return the new state.</summary>
    public bool ToggleStabilityAssist() => StabilityAssistEnabled = !StabilityAssistEnabled;

    /// <summary>
    /// Build the NavReferenceFrame from a relative state, using the same view mode, attitude, and
    /// rotation period as BuildFlightHudSnapshot, so hold targets and markers agree on the frame.
    /// Returns null if the body is not found or other preconditions fail.
    /// </summary>
    private NavReferenceFrame? RelativeStateToNavRef(StateVector relState, Quat attitude, BodyRecord body)
    {
        var effective = EffectiveViewMode;
        return NavReference.Compute(relState.Position, relState.Velocity, attitude, effective, body.RotationPeriod, TargetRelativeVelocityOfVessel());
    }

    /// <summary>
    /// Build a force snapshot from the last captured physics state, converting accelerations to forces.
    /// Gravity is recomputed from the vessel's position and the body's gravitational parameter.
    /// </summary>
    private VesselForceSnapshot BuildForceSnapshot(FlightSession flight, BodyRecord body, WorldVessel vessel, double universalTime)
    {
        if (flight.ActivePhysics is not { } phys)
            return VesselForceSnapshot.Zero;

        var mass = phys.Mass;
        if (mass <= 0)
            return VesselForceSnapshot.Zero;

        // Convert accelerations to forces (world frame). Accelerations come directly from the physics step.
        var thrustForceWorldFrame = flight.LastThrustAccelerationWorldFrame * mass;
        var aeroForceWorldFrame = flight.LastAeroAccelerationWorldFrame * mass;

        // Aero forces are captured as forces already (not accelerations), but in the vessel BODY
        // frame — that is the frame VesselAeroSampler works in, being the frame its part poses are
        // expressed in. VesselForceSnapshot declares its force vectors as WORLD frame, so they must
        // be rotated before they go in. The first cut put the body-frame vectors straight into the
        // world-frame fields: the renderer, trusting the declaration, would have drawn a drag arrow
        // rotated by the craft's whole attitude — the plausible-looking wrong arrow 025's risk table
        // rates highest.
        //
        // Order matters. The application point must be computed from force and torque in the SAME
        // frame, and must come out in the body frame to anchor to the mesh, so it is derived first,
        // from the body-frame pair; only then is the force rotated for display.
        var dragForceBodyFrame = flight.LastDragForceBodyFrame;
        var dragTorqueBodyFrame = flight.LastDragTorqueBodyFrame;
        var liftForceBodyFrame = flight.LastLiftForceBodyFrame;
        var liftTorqueBodyFrame = flight.LastLiftTorqueBodyFrame;

        var dragApplicationPointBodyFrame = ComputeApplicationPoint(dragForceBodyFrame, dragTorqueBodyFrame);
        var liftApplicationPointBodyFrame = ComputeApplicationPoint(liftForceBodyFrame, liftTorqueBodyFrame);

        var orientation = flight.Attitude?.Orientation ?? _controls.Attitude;
        var dragForceWorldFrame = orientation.Rotate(dragForceBodyFrame);
        var liftForceWorldFrame = orientation.Rotate(liftForceBodyFrame);

        // Control torques are already in newtons-meters (body frame).
        var reactionWheelTorqueBodyFrame = flight.LastReactionWheelTorqueBodyFrame;
        var gimbalTorqueBodyFrame = flight.LastGimbalTorqueBodyFrame;
        var rcsTorqueBodyFrame = flight.LastRcsTorqueBodyFrame;

        // Thrust application point: where the nozzles are, so the arrow comes out of the engine
        // rather than out of the middle of the craft.
        //
        // FlightSession derives its own value from the GIMBAL MOUNTS, which is only the engines that
        // declare ModuleGimbal — docs/18 §5.1 counts 35 of 58 stock engines, so on any of the other
        // 23 that value stays zero and the arrow anchors at the centre of mass. 025's plan said
        // "thrust at the engine mount (the gimbal mounts 024 already builds carry exactly this
        // position)", which was wrong for exactly that reason: gimballing and producing thrust are
        // different properties. Derive it here from the engine parts instead, and fall back to the
        // session's gimbal-derived value only if there is no engine thrust data at all.
        var thrustApplicationPointBodyFrame = ThrustApplicationPoint(vessel.AssemblyParts)
            ?? flight.LastThrustApplicationPointBodyFrame;

        // Gravity: recompute from position and mu. Applied at CoM, so application point is zero.
        // a = mu / r^2 toward the body centre.
        var rMag = phys.Position.Magnitude;
        var gravityAcceleration = rMag > 0
            ? (body.Mu / (rMag * rMag)) * (-phys.Position.Normalized)
            : Vec3.Zero;
        var gravityForceWorldFrame = gravityAcceleration * mass;

        return new VesselForceSnapshot(
            thrustForceWorldFrame,
            thrustApplicationPointBodyFrame,
            dragForceWorldFrame,
            dragApplicationPointBodyFrame,
            liftForceWorldFrame,
            liftApplicationPointBodyFrame,
            gravityForceWorldFrame,
            reactionWheelTorqueBodyFrame,
            gimbalTorqueBodyFrame,
            rcsTorqueBodyFrame);
    }

    /// <summary>
    /// Compute the application point of a force from torque using: torque = arm × force.
    /// Given force F and torque T (both in body frame, CoM-relative), solves for arm r
    /// such that T = r × F. For the solver to work, F and r must be perpendicular.
    /// Returns zero when force magnitude is too small to trust the division.
    /// </summary>
    /// <summary>
    /// Thrust-weighted mean position of the vessel's engine parts, in the vessel body frame relative
    /// to the centre of mass — the anchor the thrust arrow is drawn from. Null when the vessel has no
    /// part the catalogue knows an engine thrust for, in which case the caller decides what to do.
    /// </summary>
    /// <remarks>
    /// Keyed on engine thrust (<c>_maxThrustByPartName</c>, built from <c>ModuleEngines*</c>), NOT on
    /// <c>ModuleGimbal</c>: a non-gimballing engine still produces thrust from its own nozzle, and
    /// anchoring on gimbal data put the arrow at the centre of mass for the 23 stock engines that do
    /// not gimbal. Weighted by each engine's thrust so a cluster's arrow sits at the thrust centroid
    /// rather than the geometric one, which is the same reason
    /// <see cref="BuildGimbalMounts"/> apportions by thrust.
    /// </remarks>
    private Vec3? ThrustApplicationPoint(IReadOnlyList<CraftAssemblyPart>? parts)
    {
        if (parts is not { Count: > 0 } || _maxThrustByPartName is not { Count: > 0 })
            return null;

        // The thrust-weighted centroid is the shared rule (plan 309: the editor's thrust-centre marker reads it too); the map is linear, so it carries through.
        if (CraftAssembly.ThrustCentre(parts, _maxThrustByPartName) is not { } centroid)
            return null;
        return CraftAssembly.AssemblyToBodyPosition(centroid - CraftAssembly.ComputeCom(parts));
    }

    /// <summary>
    /// The point at which <paramref name="force"/> would have to act to produce
    /// <paramref name="torque"/> about the centre of mass — the anchor an overlay draws the force
    /// arrow from. Body frame, CoM-relative, in metres.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The inversion is not unique, and the returned point is a specific choice.</b> Solving
    /// <c>r × F = T</c> for <c>r</c> determines only the component of <c>r</c> perpendicular to
    /// <c>F</c>: any multiple of <c>F</c> added to <c>r</c> leaves the moment unchanged, because a
    /// force sliding along its own line of action produces the same torque. This returns the
    /// minimum-norm solution, i.e. the point closest to the centre of mass on that line. For a real
    /// aerodynamic force the true centre of pressure sits somewhere along the line through this
    /// point parallel to <c>F</c>; the arrow is therefore anchored honestly with respect to the
    /// <i>moment</i> it depicts, which is what the overlay is for, and not to be read as the
    /// physical centre of pressure.
    /// </para>
    /// <para>
    /// <b>The sign matters and was wrong once.</b> From <c>(r × F) × F = F(r·F) − r|F|²</c>, with
    /// <c>r ⊥ F</c> this is <c>−r|F|²</c>, so <c>T × F = −r|F|²</c> and therefore
    /// <c>r = (F × T)/|F|²</c>. The first implementation used <c>(T × F)/|F|²</c>, which is the
    /// mirror image of the correct point through the centre of mass: a drag arrow would have been
    /// anchored on the wrong side of the craft and appeared to produce the opposite moment. Pinned
    /// by <c>ForceSnapshotTests.ApplicationPointRoundTripsThroughTheMomentItProduces</c>.
    /// </para>
    /// </remarks>
    public static Vec3 ComputeApplicationPoint(Vec3 force, Vec3 torque)
    {
        // Guard the division, not just the magnitude: a force too small to divide by has no
        // meaningful line of action, and the CoM is the honest answer for "nowhere in particular".
        if (force.Magnitude < 1e-6)
            return Vec3.Zero;

        return Vec3.Cross(force, torque) / force.SqrMagnitude;
    }

    /// <summary>
    /// Whether the next physics step will run attitude dynamics. Decided from state that is already
    /// settled before the step — a resolvable multi-part assembly and a loaded <c>Physics.cfg</c> —
    /// so <see cref="Step"/> can pick the rotation path up front rather than after the fact. The
    /// probe fallback (no <c>CraftAssembly</c>) keeps the kinematic path, an accepted degradation
    /// per 021d's plan.
    /// </summary>
    /// <summary>
    /// Whether this session can run attitude dynamics at all — it needs a <c>PhysicsConfig</c> and a
    /// real assembly. Exposed so a test can tell "the hold logic is wrong" apart from "this fixture
    /// has no reference install and the attitude path cannot run", which are otherwise the same
    /// failure.
    /// </summary>
    public bool AttitudeDynamicsAvailableForTests => AttitudeDynamicsAvailable();

    private bool AttitudeDynamicsAvailable() =>
        _physicsConfig is not null
        && World.Vessels.Count > PrimaryVesselIndex
        && World.Vessels[PrimaryVesselIndex].AssemblyParts is { Count: > 0 };

    /// <summary>
    /// Clamp a requested warp rate to what the vessel's altitude allows: <b>rails-only warp is
    /// refused below the space boundary</b>, dropping to 1x.
    /// <para>
    /// The player's rule, and it applies to every body: "if we are at 10x+ and hit (not in space) it
    /// should drop to 1x… the rule is for all planets, both atmosphere and not".
    /// <see cref="SpaceBoundary.AltitudeMetres"/> already encodes that distinction — 70 km where
    /// there is an atmosphere, 20 km for an airless moon — so this needs no separate notion of "has
    /// air": being below that line is what "not in space" means, whatever the body.
    /// </para>
    /// <para>
    /// Measured against CURRENT altitude, not periapsis. <see cref="SpaceBoundary.UseRadialCameraUp"/>
    /// uses periapsis because it is choosing a camera frame for an entire orbit; this is answering
    /// "are we there now", and a craft in a high orbit with a low periapsis is still in space.
    /// </para>
    /// <para>
    /// Clamped continuously rather than only on the way down, so warp cannot be raised while already
    /// low either — the same protection, and it removes any dependence on catching a transition.
    /// </para>
    /// </summary>
    public double ClampWarpRate(double requestedRate)
    {
        WarpRefusalReason = null;
        var granted = ClampWarpRateCore(requestedRate);
        if (granted >= requestedRate - 1e-9)
            WarpRefusalReason = null;
        return granted;
    }

    /// <summary>
    /// Plan 830: why the last <see cref="ClampWarpRate"/> gave less than was asked (for the toast the head shows), or null when it gave what was asked or the cut was only the
    /// approach to a chosen warp time.
    /// </summary>
    public string? WarpRefusalReason { get; private set; }

    /// <summary>Plan 830: shows <see cref="WarpRefusalReason"/> as a toast (never a blocking popup); false when there is nothing to say.</summary>
    public bool PostWarpRefusalToast()
    {
        if (WarpRefusalReason is not { } reason)
            return false;
        const string title = "Time warp refused";
        var severity = Periapsis.Sim.Messages.MessageSeverity.Warning;
        PostMessage(Periapsis.Sim.Messages.MessageCategory.General, severity, title, reason, toast: true);
        // A sandbox game toasts only science posts (CareerToasts.Qualifies), but a refused warp must say why in every mode.
        if (!_careerToasts.Any(t => t.Text == CareerToasts.Make(severity, title, reason).Text))
            _careerToasts.Add(CareerToasts.Make(severity, title, reason));
        return true;
    }

    /// <summary>Plan 830: the engine of the flown vessel is firing, so only physics warp is allowed (the original refuses rails warp under thrust).</summary>
    public bool BurningUnderThrottle =>
        !Frozen && _controls.Throttle > 0 && _thruster is not null && World.Vessels.Count > PrimaryVesselIndex;

    /// <summary>
    /// Plan 830: the rate of a pending "warp here" for this frame: the top of the ladder under the limits of where the vessel is now, so the rate climbs when the altitude limit
    /// lifts and falls again near the target (the approach cut of <see cref="ClampWarpRate"/>) or another limit. A pending warp the limits now refuse altogether (the rate
    /// would be 1x while the target is still well ahead) is cancelled, with the reason in <see cref="WarpRefusalReason"/>. Without a pending warp: <paramref name="current"/> clamped.
    /// </summary>
    public double WarpTowardTargetRate(double current)
    {
        if (WarpTargetUt is not double target)
            return ClampWarpRate(current);
        var top = TimeWarp.Steps[^1];
        var rate = ClampWarpRate(top);
        // Far from the target the rate falls to physics warp only when the limits forbid rails warp here (the approach cut alone gives at most this at under 20 s left).
        if (WarpTargetUt is not null && rate <= TimeWarp.PhysicsMaxRate + 1e-9
            && target - World.UniversalTime - WarpStopLeadSeconds > WarpApproachSeconds * TimeWarp.PhysicsMaxRate * 2.0)
        {
            WarpTargetUt = null;
            WarpRefusalReason ??= "Cannot warp to that time from here";
        }
        return rate;
    }

    /// <summary>The warp-stop rule of a manoeuvre burn and a launch window: true when the event is within 10 s or half a second of wall time at the requested rate (so a high rate steps down before it, never past it).</summary>
    private bool WarpStopDue(double eventUt, double requestedRate) =>
        eventUt - World.UniversalTime < System.Math.Max(10.0, requestedRate * 0.5);

    private double ClampWarpRateCore(double requestedRate)
    {
        // Plan 1391 / 1808: the mods may cut the rate (the alarm clock lowers it as an alarm nears, to 1x at the alarm, so the warp stops at it).
        requestedRate = ModLimitedRate(requestedRate);

        // Plan 384: a warp to a chosen time (the map path menu): the rate falls as the time nears so the step never passes it, and the warp
        // ends WarpStopLeadSeconds before. Everything below (the node stop, the space-boundary rule) still applies to what is left.
        if (WarpTargetUt is double warpTarget)
        {
            var remaining = warpTarget - World.UniversalTime - WarpStopLeadSeconds;
            if (remaining <= 0.0)
            {
                WarpTargetUt = null;
                return 1.0;
            }
            requestedRate = System.Math.Min(requestedRate, System.Math.Max(1.0, remaining / WarpApproachSeconds));
        }

        // Auto-stop warp ONCE when approaching the burn start of the next manoeuvre node.
        // Burn start is centred on the node: t_start = t_node − t/2. We stop 10s before
        // t_start (not t_node), giving the player time to orient and throttle up before
        // the burn window opens. After the stop fires, the player can speed up again.
        // The stop re-arms only when a different node becomes the next upcoming one.
        if (ManoeuvrePlan.Count > 0)
        {
            var now = World.UniversalTime;
            for (int i = 0; i < ManoeuvrePlan.Count; i++)
            {
                var node = ManoeuvrePlan.Nodes[i];
                var timeToNode = node.UniversalTime - now;
                if (timeToNode < 0)
                    continue; // already passed — skip to the next node

                // Only fire once per node: if we already stopped for this exact
                // node epoch, let the player warp freely.
                if (System.Math.Abs(_warpStoppedForNodeUt - node.UniversalTime) < 1e-6)
                    break;

                // Compute burn start from the burn duration estimate.
                var burnStartUt = ManoeuvreBurnStartUt(node);

                if (WarpStopDue(burnStartUt, requestedRate))
                {
                    _warpStoppedForNodeUt = node.UniversalTime;
                    WarpRefusalReason = "Time warp stopped before the manoeuvre burn";
                    return 1.0;
                }
                break; // only the next upcoming node matters
            }
        }

        // Plan 1514: the pad's countdown to a launch window to a target in orbit stops the warp the same way (10 s lead, stepping down early enough that a high rate cannot overshoot), once per window.
        if (IsLanded && PadRendezvousNow() is { Best: { } launch } && launch.UniversalTime > World.UniversalTime
            && !(System.Math.Abs(_warpStoppedForLaunchUt - launch.UniversalTime) < 1e-6) && WarpStopDue(launch.UniversalTime, requestedRate))
        {
            _warpStoppedForLaunchUt = launch.UniversalTime;
            WarpRefusalReason = "Time warp stopped before the launch window";
            return 1.0;
        }

        if (TimeWarp.AllowsPhysics(requestedRate))
            return requestedRate;

        // Plan 830: rails warp is refused while the engine fires (only physics warp), whatever the altitude.
        if (BurningUnderThrottle)
        {
            WarpRefusalReason = "Rails time warp is not allowed while an engine is firing";
            return TimeWarp.PhysicsMaxRate;
        }

        // Plan 639: in the hub and the tracking station debris never blocks the warp (what is doomed in the air is destroyed, DestroyDoomedUnloadedVessels).
        if (Frozen && World.Vessels.Count > PrimaryVesselIndex && IsUncontrollableVessel(PrimaryVesselIndex))
            return requestedRate;

        if (!TryGetPrimaryRelativeState(out var state, out var body))
            return requestedRate;
        if (body.EquatorialRadius is not double radius || radius <= 0)
            return requestedRate;

        // Standing still on the surface: rails warp is allowed (player, playtest 2026-09-29). Step's
        // rails path already parks a landed craft with HoldOnSurface instead of propagating a conic,
        // so there is nothing to fall through. Moving (a rolling rover), throttled or crashed does not
        // qualify and keeps the space-boundary rule.
        if (IsStandingStill(state, body))
            return requestedRate;

        // Plan 602: the body's own limits (the install's altitude per rails rate); a body without them keeps the space-boundary rule.
        var altitude = state.Position.Magnitude - radius;

        // Plan 631: a descent toward the top of an atmosphere stops at the line: the rate is cut so one step (AtmosphereWarpLookaheadSeconds of wall time) cannot carry the craft below it.
        // Plan 1200: only an orbit whose own periapsis dips into the atmosphere is on its way down; a 103 x 98 km orbit has a small negative radial speed for half of every
        // revolution and the lookahead (which scales with the requested rate, the top of the ladder for a warp to a node) refused its warp to a node.
        if (body.AtmosphereTopAltitude is > 0 and var atmosphereTop && altitude >= atmosphereTop
            && PeriapsisRadiusOf(state, body.Mu) - radius < atmosphereTop)
        {
            var radialSpeed = Vec3.Dot(state.Position, state.Velocity) / System.Math.Max(1.0, state.Position.Magnitude);
            if (radialSpeed < 0.0 && (altitude - atmosphereTop) < -radialSpeed * requestedRate * AtmosphereWarpLookaheadSeconds)
            {
                WarpRefusalReason = "Time warp stopped: descending into the atmosphere";
                return 1.0;
            }
        }

        // Plan 786: in the hub and the tracking station nobody flies the craft, so a craft in space is on rails at any rate: the altitude limits
        // belong to the flown vessel (the original warps from the space centre with a craft in a low orbit). Only a craft in the air is refused.
        if (Frozen && (body.AtmosphereTopAltitude is not > 0 || altitude >= body.AtmosphereTopAltitude))
            return requestedRate;

        if (SpaceBoundary.WarpAllowedAt(body, requestedRate, altitude))
            return requestedRate;
        WarpRefusalReason = "Too low for that time warp rate: warp is limited by altitude";
        if (body.WarpAltitudeLimits is not { Length: > 0 })
            return 1.0;
        // Plan 631: inside an atmosphere a refused on-rails request drops to 1x (physics warp is asked for by its own rate and passed above).
        if (body.AtmosphereTopAltitude is > 0 and var atmosphereTopNow && altitude < atmosphereTopNow)
        {
            WarpRefusalReason = "Rails time warp is not allowed inside the atmosphere";
            return 1.0;
        }

        // Highest ladder rate this altitude allows, at most the requested one (the physics rates are always allowed).
        var granted = 1.0;
        foreach (var step in TimeWarp.Steps)
        {
            if (step > requestedRate + 1e-9)
                break;
            if (TimeWarp.AllowsPhysics(step) || SpaceBoundary.WarpAllowedAt(body, step, altitude))
                granted = step;
        }
        return granted;
    }

    /// <summary>Plan 1200: the periapsis radius (m from the body's centre) of the two-body orbit through <paramref name="state"/> (body-relative); the present radius when mu is unknown.</summary>
    private static double PeriapsisRadiusOf(StateVector state, double mu)
    {
        var r = state.Position.Magnitude;
        if (mu <= 0.0 || r <= 0.0)
            return r;
        var h = Vec3.Cross(state.Position, state.Velocity);
        var eVec = Vec3.Cross(state.Velocity, h) / mu - state.Position / r;
        return h.SqrMagnitude / (mu * (1.0 + eVec.Magnitude));
    }

    /// <summary>Plan 631: wall-clock seconds of one warp step the atmosphere-top lookahead allows for (a long frame).</summary>
    public const double AtmosphereWarpLookaheadSeconds = 0.25;

    /// <summary>
    /// Plan 710: when the burn of a node starts (the burn is centred on the node: the node's time less half the estimated burn duration); the node's own time when the craft has
    /// no engine to estimate with. The warp-to-node of the map's node menu aims at this, so the warp ends (<see cref="WarpStopLeadSeconds"/>, and the node stop of <see cref="ClampWarpRate"/>)
    /// ahead of the burn with time to turn the craft round, as the original's warp to manoeuvre does.
    /// </summary>
    public double ManoeuvreBurnStartUt(ManoeuvreNode node)
    {
        var burnStartUt = node.UniversalTime;
        if (World.Vessels.Count > PrimaryVesselIndex
            && World.Vessels[PrimaryVesselIndex].Inventory is ResourceInventory warpInv)
        {
            var dvMag = System.Math.Sqrt(
                node.DeltaVPrograde * node.DeltaVPrograde
                + node.DeltaVNormal * node.DeltaVNormal
                + node.DeltaVRadial * node.DeltaVRadial);
            if (dvMag > 1e-12 && _thruster is not null)
            {
                var warpFeedTanks = GetActivatedFeedTankIndices();
                var estimate = BurnEstimate.Compute(_thruster, warpInv, dvMag, warpFeedTanks);
                var warpDuration = FlightStageAnalysis.BurnDurationSeconds(
                    GetOrRecomputeFlightAnalysis(), dvMag) ?? estimate.DurationSeconds;
                burnStartUt = BurnEstimate.BurnStartUniversalTime(node.UniversalTime, warpDuration);
            }
        }
        return burnStartUt;
    }

    /// <summary>Plan 384: how long before a chosen warp time the warp stops (s), so the player is just before the point.</summary>
    public const double WarpStopLeadSeconds = 5.0;

    /// <summary>Plan 384: the rate near a chosen warp time is at most the time left over this many seconds (the warp eases down over about that long).</summary>
    public const double WarpApproachSeconds = 2.0;

    /// <summary>Plan 384: the universal time the player asked to warp to, or null. Cleared on arrival and by <see cref="CancelWarpTarget"/>.</summary>
    public double? WarpTargetUt { get; private set; }

    /// <summary>Plan 384: asks for a warp to <paramref name="universalTime"/> (a time in the past or too near is ignored). <see cref="ClampWarpRate"/> does the rest.</summary>
    public void SetWarpTarget(double universalTime)
    {
        WarpTargetUt = universalTime - World.UniversalTime > WarpStopLeadSeconds ? universalTime : null;
    }

    /// <summary>Plan 384: drops a pending warp-to-time (the player slowed the warp down).</summary>
    public void CancelWarpTarget() => WarpTargetUt = null;

    /// <summary>Surface speed below which a landed craft counts as standing still for warp.</summary>
    public const double StandingStillSurfaceSpeedMetresPerSecond = 0.1;

    private bool IsStandingStill(StateVector state, BodyRecord body)
    {
        if (!IsLanded || IsCrashed || _controls.Throttle > 0 || HoverEngineActive()) // plan 1464: a hover hold is a throttle of its own
            return false;
        var surfaceVelocity = body.RotationPeriod is double period
            ? BodyFixedFrame.SurfaceVelocity(state.Position, period)
            : Vec3.Zero;
        return (state.Velocity - surfaceVelocity).Magnitude < StandingStillSurfaceSpeedMetresPerSecond;
    }

    /// <summary>
    /// True when the vessel may be handed off to rails at all this step.
    /// <para>
    /// <b>Rails is a time-warp mechanism, not a coasting mechanism</b> — the player's ruling, and
    /// the right shape: "as long as the speed is below 10x and we have actively flying the craft, it
    /// should not be on rails, at least keep SAS working". <see cref="TimeWarp.PhysicsMaxRate"/> is
    /// 5, and <see cref="TimeWarp.AllowsPhysics"/> already draws exactly that line ("10x and above
    /// are rails-only").
    /// </para>
    /// <para>
    /// Before this, an unthrottled craft coasting at 1x was handed to rails the moment its extra
    /// acceleration fell to zero. That silently moved attitude onto
    /// <see cref="AdvanceAttitudeOnly"/>, a path that had no hold-attitude support, so stability
    /// assist quietly stopped holding anything the instant the engine cut. Keeping physics while
    /// physics warp is selected means the craft a player is actually flying stays on the path that
    /// can steer it.
    /// </para>
    /// </summary>
    private bool RailsHandoffAllowed() => !TimeWarp.AllowsPhysics(_currentWarpRate);

    /// <summary>Warp rate for the step in progress, so the handoff rule above can see it.</summary>
    private double _currentWarpRate = 1.0;

    /// <summary>The warp rate of the last step (1 at real time); a harness reads it to report what the mods saw.</summary>
    public double CurrentWarpRate => _currentWarpRate;

    private void StepPowered(double deltaTime)
    {
        // Element list and drivable classification once per step (plans 039c, 068).
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        // Plan 639: a vessel that goes on rails inside an atmosphere on a falling path is destroyed (the original's rule for an unloaded vessel).
        if (World.Vessels.Count > PrimaryVesselIndex + 1 && !TimeWarp.AllowsPhysics(_currentWarpRate))
            DestroyDoomedUnloadedVessels(leavingFlight: Frozen);
        UpdateGroundedAndWheeledClassification();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.classify", ref lap);
        CapturePreStep();
        CaptureClampHeldAttitude();

        if (World.Vessels.Count <= PrimaryVesselIndex)
        {
            AdvanceRailsWithGround(null, deltaTime, RailsMaxStep);
            return;
        }

        var entry = World.Vessels[PrimaryVesselIndex];
        var utBefore = _flight?.ActivePhysics?.UniversalTime;
        if (entry.Inventory is not ResourceInventory inventory)
        {
            if (_flight is { Mode: FlightMode.Physics })
            {
                var allowHandoff = RailsHandoffAllowed() && CanHandoffFromSurface(_flight.ActivePhysics);
                _flight = _flight.Advance(
                    deltaTime,
                    PhysicsMaxStep,
                    World.Bodies,
                    World.BodyPositions,
                    extraAcceleration: Vec3.Zero,
                    World.BodyVelocities,
                    tryRailsHandoffWhenCoasting: allowHandoff);
                // Plan 259: the world clock is written only by the rails advance. Without this the probe fallback's
                // physics UT ran while World.UniversalTime stood still. The primary is skipped, as in the main branch.
                AdvanceRailsWithGround(new HashSet<int> { PrimaryVesselIndex }, deltaTime, RailsMaxStep);
                ApplySurfaceHold(utBefore);
                CommitFlightToWorld();
                return;
            }

            AdvanceRailsWithGround(null, deltaTime, RailsMaxStep);
            return;
        }

        if (_flight is not { Mode: FlightMode.Physics })
            _flight = FlightSession.FromRails(entry.Vessel);

        // Plan 138: on rails the call below passes no atmosphere, so FlightSession's own "enter physics where the density
        // is above zero" check could never fire and only firing an engine left the rails. Inside the air, leave them here.
        // Plan 1812: a link stretched past its rest length takes the craft into physics too, so the rope can pull it (a craft at rest on the pad is on rails).
        // Plan 2247: a craft joined to another by a rope stays in physics (and enters it here), so the rope solves between two ends in physics.
        if (_flight.Mode == FlightMode.Rails && (PrimaryInsideAtmosphere() || RcsFiringDemanded() || AttitudeCommandDemanded() || VesselLinkStretchedFor(PrimaryVesselIndex) || LinkKeepsPhysics()))
            _flight = _flight.EnterPhysics(World.Bodies, inventory.TotalMassKg);

        var inventoryBefore = inventory;
        // Plan 1739: a craft that is turning under its reaction wheels stays in physics; a coasting handoff would drop the wheel torque (and its charge) at the step's end.
        // Plan 2247: nor a rope's pull (a coasting handoff would leave the other end's rope with nothing to act on).
        var tryHandoff = RailsHandoffAllowed() && CanHandoffFromSurface(_flight.ActivePhysics) && !AttitudeCommandDemanded() && !LinkKeepsPhysics();
        if (_flight.ActivePhysics is not { } phys)
        {
            // No physics state yet — nothing to advance with real aero/torque.
            (_flight, inventory) = _flight.AdvancePowered(
                deltaTime,
                PhysicsMaxStep,
                World.Bodies,
                World.BodyPositions,
                inventory,
                _thruster,
                _controls.Throttle,
                bodyVelocitiesInertial: World.BodyVelocities,
                tryRailsHandoffWhenCoasting: tryHandoff,
                atmosphere: null,
                aeroProfile: null,
                flowMode: ResourceFlowMode.AllVessel,
                thrustDirectionOverride: null);
            // Plan 078, decision 4: a held craft burns nothing. The engines still run; their thrust moves nothing.
            if (IsClampHeld)
                inventory = inventoryBefore;
            AdvanceRailsWithGround(new HashSet<int> { PrimaryVesselIndex }, deltaTime, RailsMaxStep);
            // Inventory first: the surface hold can remove parts (plan 062) and replace the
            // vessel's inventory, which a write-back after it would undo.
            World.ReplaceInventory(PrimaryVesselIndex, UnlimitedPropellant ? inventoryBefore : inventory);
            ApplySurfaceHold(utBefore);
            CommitFlightToWorld();
            return;
        }
        var body = FindBody(World, phys.DominantBodyId);

        // Atmosphere lookup + matched aero profile.
        var atmosphere = (_atmospheresByBodyId is { Count: > 0 } && _atmospheresByBodyId.TryGetValue(phys.DominantBodyId, out var atm)) ? (Periapsis.Sim.Aero.AtmosphereSource?)atm : null;

        var assemblyParts = entry.AssemblyParts ?? System.Array.Empty<CraftAssemblyPart>();

        // Plan 091: the intakes gather air first, so the engines of this step draw what was gathered. Only physics
        // steps get here (landed or flying); rails, warp and frozen steps return earlier and gather nothing.
        inventory = StepIntakes(assemblyParts, inventory, phys, body, atmosphere);
        StepJetFlameout(assemblyParts, entry);
        StepModuleStates(assemblyParts, entry, deltaTime); // plan 1403
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.intakes", ref lap);
        inventoryBefore = inventory;
        var stepStartMassKg = inventory.TotalMassKg;

        // Plan 092: a multi-mode engine with auto-switch picks its mode from this step's air before thrust is built.
        if (StepEngineAutoSwitch(entry, inventory))
            entry = World.Vessels[PrimaryVesselIndex];

        // Plan 046 Phase B: compute thruster groups for per-section fuel feed.
        IReadOnlyList<ActiveEngines.ThrusterGroup>? thrusterGroups = null;
        if (_thruster is not null && _partCatalogueByName is not null && assemblyParts.Count > 0)
        {
            var activated = WithoutHeldEngines(entry.ActivatedPartIds);
            if (activated is { Count: > 0 })
            {
                // The groups are what the physics flies, so they must carry the limiter too (plan 077
                // review: without it the readout and TWR were limited but the burn was not).
                thrusterGroups = ActiveEngines.BuildThrusterGroups(
                    assemblyParts, activated, _partCatalogueByName, _decouplerPartNames, inventory, _resourceDensities,
                    entry.ThrustLimits, entry.EngineModes, _jetFlamedOut);
                // Plan 092: spooled engines burn at their own output fraction; the rest at the vessel throttle.
                thrusterGroups = StampEngineSpool(thrusterGroups, assemblyParts, entry, inventory, deltaTime);
                thrusterGroups = WithStepEcCost(thrusterGroups, deltaTime);
            }
        }
        // The throttle the physics gates on: a spooling engine keeps burning after the throttle is cut, so the gate
        // is the larger of the vessel throttle and any group's effective throttle (plan 092). Equal when nothing spools.
        var gateThrottle = System.Math.Clamp(_controls.Throttle, 0.0, 1.0);
        if (thrusterGroups is not null)
        {
            foreach (var g in thrusterGroups)
            {
                if (g.EffectiveThrottle is { } eff && eff > gateThrottle)
                    gateThrottle = System.Math.Min(eff, 1.0);
            }
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.thruster-groups", ref lap);
        RecordJetReadouts(thrusterGroups, inventory);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.jet-readouts", ref lap);

        // Plan 050: chutes advance on every physics step, whichever attitude path runs below —
        // including landed steps, which is where the auto-cut fires.
        var chuteCubeOverrides = StepParachutes(assemblyParts, entry.ActivatedPartIds, atmosphere, phys, deltaTime);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.parachutes", ref lap);

        // Seed rotational state on first use — a session that entered physics from rails has no
        // AttitudeState yet, and without one the attitude-dynamics path can never activate.
        var attitude = _attitude ?? _flight.Attitude ?? (assemblyParts.Count > 0
            ? new AttitudeState(_controls.Attitude, Vec3.Zero)
            : (AttitudeState?)null);

        // A moment of inertia of zero means no part on this assembly has usable mass — which happens
        // legitimately, e.g. immediately after a tail split leaves a stub with no mass data.
        // ControlTorque THROWS on a non-positive inertia, so entering the attitude path with one
        // takes the whole sim down; AdvanceAttitudeOnly already guards this and StepPowered did not.
        // Found when a leaked environment variable gave an unrelated test a physics config and it
        // died with "Moment of inertia must be > 0" — a real hole, exposed by accident.
        var inertiaUsable = assemblyParts.Count > 0 && MassOf(assemblyParts).Inertia > 0;

        if (attitude is { } att && assemblyParts.Count > 0 && _physicsConfig is not null && inertiaUsable)
        {
            // Centre of mass in the ASSEMBLY frame. Every lever arm below — the moment of inertia,
            // the RCS torque arms, VesselAeroSampler's per-part aero — is measured from here.
            // Passing the vessel's inertial world position instead (as the first cut of 021d did)
            // puts the origin ~600 km away and inflates I by eleven orders of magnitude, which
            // zeroes out every torque the sim computes.
            var (centreOfMass, momentOfInertia) = MassOf(assemblyParts);
            _momentOfInertia = momentOfInertia;
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.com-inertia", ref lap);

            // Control authority from this VESSEL's parts, not the whole catalogue.
            var reactionWheelTorque = _reactionWheelsByPartName is null || IsOutOfPower
                ? default
                : Data.Parts.ReactionWheelData.SumForParts(
                    _reactionWheelsByPartName, assemblyParts.Select(p => p.PartName));
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.reaction-wheels", ref lap);
            var rcsThrusters = BuildRcsThrusters(assemblyParts, centreOfMass, _rcsByPartName, _partCatalogueByName, World.Vessels[PrimaryVesselIndex].SelectedVariants);
            _lastRcsThrusters = rcsThrusters;
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.rcs-build", ref lap);

            // The total the mount shares are apportioned out of MUST be the thrust this step will
            // actually apply — ThrustForceNewtons (sum of activated engines, plan 046) — and not
            // the sum of the catalogue's max thrusts over the vessel's engine parts.
            // Apportioning shares out of the catalogue sum instead would hand that craft more
            // gimbal capacity than the applied thrust could physically produce — torque that the
            // applied thrust could not physically produce, which is exactly the momentum
            // inconsistency 024's Solution section forbids. `_maxThrustByPartName` still decides
            // how the total is DIVIDED between mounts; it must not decide the total.
            // Plan 163: "the thrust this step will actually apply" excludes dry groups. ThrustForceNewtons is the nameplate
            // sum of every activated engine, so burned-out boosters still on the craft (plan 162's solid motors) kept
            // lending the live engine their gimbal torque.
            var liveThrustNewtons = ThrustForceNewtons;
            HashSet<string>? liveEngineIds = null;
            _stressLiveGroups = null;
            if (thrusterGroups is not null)
            {
                var liveGroups = ActiveEngines.LiveGroups(thrusterGroups, inventory);
                liveThrustNewtons = liveGroups.Sum(g => g.Thruster.ThrustForceNewtons);
                _stressLiveGroups = liveGroups;
                liveEngineIds = new HashSet<string>(
                    liveGroups.SelectMany(g => g.EnginePartIndices).Select(i => assemblyParts[i].PartInstanceId),
                    StringComparer.Ordinal);
            }
            var gimbalMounts = BuildGimbalMountsForVessel(
                assemblyParts, centreOfMass, liveThrustNewtons, liveEngineIds);
            _stressGimbalMounts = gimbalMounts; // plan 2093: the stress pass puts each nozzle's side force on its engine

            // AERO WANTS CoM-RELATIVE PARTS IN THE VESSEL BODY FRAME, and `assemblyParts` are
            // neither. VesselAeroSampler's parameter is literally named `comRelativeParts` and its
            // doc says "the output of CraftAssembly.RebaseToCentreOfMass … used directly as the
            // CoM-relative lever arm"; PhysicsIntegrator rotates the airstream into the body frame
            // before sampling, so the poses must share that frame. Assembly poses have their origin
            // at the ROOT PART and run the stack along +Y.
            //
            // Passing them raw was wrong on both counts at once, and measurably so. On a pod +
            // FL-T100 + LV-T45 at 152 m/s and 11 degrees AoA the flight reported a 5,042 N.m drag
            // moment with an application point of (0.000, -0.597, 0.101) — a Y-dominant lever arm,
            // which is the signature of an assembly-frame position read as a body-frame one — while
            // sampling the same craft, speed and density with CoM-relative body-frame poses gives
            // about 300 N.m at an arm of 0.025 m. Sixteen times too much moment, from an offset that
            // is just the distance from the root part to the centre of mass. Drag MAGNITUDE was
            // unaffected (12,763 N against ~12,000 sampled), which is why this survived: only the
            // lever arm was wrong, so nothing about the craft's speed or altitude looked off.
            //
            // The same mistake, in the same shape, as 024's gimbal arms — see the seam table in
            // docs/plans/how-to-implement-a-plan.md. MomentOfInertia gets away with the CoM
            // subtraction alone because it needs only |r|. The gimbal builder already did both
            // steps; the RCS builder did not (021d known defect) until 023c. This aero path was
            // the one 027 Block 3a caught.
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.gimbal-build", ref lap);
            var aeroBodyParts = ToBodyFrameAboutCom(assemblyParts, centreOfMass);
            _stressBodyParts = aeroBodyParts;
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.body-frame-parts", ref lap);

            // Drag occlusion and per-part cube labels (plan 048). Rebuilt only when the vessel's part
            // list changes: staging split and decoupling hand the vessel a new list, and a link to a
            // part that left re-exposes the face it covered.
            if (!ReferenceEquals(_dragOcclusionParts, assemblyParts))
            {
                _dragOcclusionParts = assemblyParts;
                _dragOcclusionState = _partCatalogueByName is not null && _dragCubesByPartName is not null
                    ? Aero.DragOcclusion.ComputeState(
                        assemblyParts, _partCatalogueByName, _dragCubesByPartName,
                        Aero.VesselAeroSampler.DefaultDragCubeLabel, _liftingSurfacesByPartName,
                        World.Vessels[PrimaryVesselIndex].SelectedVariants,
                        ServoFractions(World.Vessels[PrimaryVesselIndex], ServoParts))
                    : null;
                _dragOcclusion = _dragOcclusionState?.Result;
            }

            // Parachute cubes follow each chute's state (plan 050). A per-step copy: the cached
            // record is rebuilt only when the part list changes, and must not keep a stale override.
            // Deployables (gear, legs, antennas, radiators, panels) follow their deploy state (plan 111).
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.drag-occlusion", ref lap);
            var stepCubeOverrides = DeployCubeOverrides(PrimaryVesselIndex, assemblyParts, chuteCubeOverrides);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.co.deploy", ref lap);
            // Payload fairings (plan 131): a fairing is deployed once it is in the activated set; the closed ones shield
            // what is inside and fly their shell. Applied to the cached record, before the per-step cube overrides.
            var fairingOcclusion = _dragOcclusion is not null
                ? ApplyEnclosures(_dragOcclusion, entry)
                : null;
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.co.enclosures", ref lap);
            var stepOcclusion = fairingOcclusion is not null && stepCubeOverrides is not null
                ? fairingOcclusion with { CubeOverrides = stepCubeOverrides }
                : fairingOcclusion;
            // Plan 2066: under a hosted aerodynamics mod, the mod's load is taken per overridden part (an open canopy is ours, a packed one is the mod's
            // alone). The provider is asked for the parts this step overrides, and the packed ones are named to the sampler.
            if (ExternalModules.ReplaceAerodynamics && stepCubeOverrides is { Count: > 0 })
            {
                ExternalModules.AeroPartIdsWanted = stepCubeOverrides.Keys.ToArray();
                if (stepOcclusion is not null)
                    stepOcclusion = stepOcclusion with { PackedOverrideParts = PackedOverridePartIds(PrimaryVesselIndex, stepCubeOverrides) };
            }
            else
                ExternalModules.AeroPartIdsWanted = null;
            if (stepOcclusion is not null && _flowAlignedChutes is { Count: > 0 } alignedChutes)
                stepOcclusion = stepOcclusion with { FlowAlignedParts = alignedChutes };
            // plan 458: the vessel's rotors for this step; their blades are sampled as a set (and a vessel with no drag cubes still has them).
            if (_rotorAero is { } rotorAeroSet)
                stepOcclusion = (stepOcclusion ?? new Aero.VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>())) with { Rotors = rotorAeroSet };
            // plan 463: the parts of a hinge or piston link that has a rate meet the air its link moves them through.
            if (BuildPartLinks(entry, assemblyParts) is { } partLinks)
                stepOcclusion = (stepOcclusion ?? new Aero.VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>())) with { PartLinks = partLinks };
            if (_captureDragBreakdown && stepOcclusion is not null)
                stepOcclusion = stepOcclusion with { BreakdownSink = _aeroBreakdown };
            // Plan 1673 (opt-in, ExternalModules.ReplaceAerodynamics): a hosted aerodynamics mod's load replaces our sample for this step.
            var externalAero = ExternalAeroLoadAbout(centreOfMass);
            LastExternalAero = externalAero;
            if (externalAero is not null)
                stepOcclusion = (stepOcclusion ?? new Aero.VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>())) with { ExternalAero = externalAero };
            // Plan 1794: the hosted mods' bodies' load (a DLL engine's thrust), applied whether or not the aerodynamics are replaced.
            var partLoad = PartLoadBodyAbout(centreOfMass);
            LastPartLoad = partLoad;
            if (partLoad is not null)
                stepOcclusion = (stepOcclusion ?? new Aero.VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>())) with { PartLoad = partLoad };

            // Resolve the stability hold target. Three cases:
            // 1. Assist off → no hold attitude at all.
            // 2. Resolver declines (Current mode, reserved modes, or undefined orbital basis) → today's
            //    hold-current bookkeeping: follow the craft while steering, hold when releasing.
            // 3. Resolver produces a quaternion → recompute it every step and do NOT apply the
            //    follow-while-steering rule (directional holds are moving targets; re-seating them would
            //    turn them back into hold-current on the first stick nudge).
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.cube-overrides-enclosures", ref lap);
            MaintainHoldAttitude(att.Orientation);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.hold-attitude", ref lap);

            _attitudeDynamicsActive = true;

            // aeroProfile must be null here: the flat ballistic profile and the per-part
            // VesselAeroSampler path are mutually exclusive (PoweredPhysics's double-counting note).
            // Plan 1618: the per-part aerodynamic forces of this advance are kept for the stress pass.
            StressBeforeAdvance();
            try
            {
            (_flight, inventory) = _flight.AdvancePowered(
                deltaTime,
                PhysicsMaxStep,
                World.Bodies,
                World.BodyPositions,
                inventory,
                _thruster,
                gateThrottle,
                bodyVelocitiesInertial: World.BodyVelocities,
                tryRailsHandoffWhenCoasting: tryHandoff,
                atmosphere: atmosphere,
                aeroProfile: null,
                flowMode: ResourceFlowMode.AllVessel,
                // Thrust follows the DYNAMICS attitude, not the kinematic one — otherwise the
                // vessel visibly rotates one way and accelerates another.
                thrustDirectionOverride: att.Orientation.Rotate(ThrustAxisBody),
                attitude: attitude,
                bodyFrameParts: aeroBodyParts,
                dragCubesByPartName: _dragCubesByPartName,
                vesselPhysics: _physicsConfig,
                momentOfInertia: momentOfInertia,
                controls: _controls,
                liftingSurfacesByPartName: _liftingSurfacesByPartName,
                dragOcclusion: stepOcclusion,
                reactionWheelTorque: reactionWheelTorque,
                rcsThrusters: rcsThrusters,
                rcsEnabled: RcsEnabled,
                stabilityAssist: AssistActive,
                gimbalMounts: gimbalMounts,
                holdAttitude: _holdAttitude,
                isGroundedAndWheeled: _isRover,
                thrusterGroups: thrusterGroups,
                controlFrame: ControlFrame,
                controlSurfaces: _controlSurfaces,
                controlHandover: _controlHandover);
            }
            finally
            {
                StressAfterAdvance();
            }
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.advance-powered", ref lap);
            // Plan 078, decision 4: a held craft burns nothing. The engines still run; their thrust moves nothing.
            if (IsClampHeld)
                inventory = inventoryBefore;

            // The dynamics attitude is authoritative from here on. Mirror it into the kinematic
            // controls so the navball, camera, and every other _controls.Attitude reader agree with
            // what the physics actually did.
            if (_flight.Attitude is { } advanced)
            {
                _attitude = advanced;
                _controls = _controls with { Attitude = advanced.Orientation };
            }
        }
        else
        {
            _attitudeDynamicsActive = false;
            var aeroProfile = atmosphere != null ? _aeroProfile : null;
            (_flight, inventory) = _flight.AdvancePowered(
                deltaTime,
                PhysicsMaxStep,
                World.Bodies,
                World.BodyPositions,
                inventory,
                _thruster,
                gateThrottle,
                bodyVelocitiesInertial: World.BodyVelocities,
                tryRailsHandoffWhenCoasting: tryHandoff,
                atmosphere: atmosphere,
                aeroProfile: aeroProfile,
                flowMode: ResourceFlowMode.AllVessel,
                thrustDirectionOverride: _controls.Attitude.Rotate(ThrustAxisBody),
                thrusterGroups: thrusterGroups);
            // Plan 078, decision 4: a held craft burns nothing. The engines still run; their thrust moves nothing.
            if (IsClampHeld)
                inventory = inventoryBefore;
        }

        // Plan 091: the thrust the step applied (scaled), from the acceleration it integrated at the start mass.
        AppliedThrustNewtons = (_flight?.LastThrustAccelerationWorldFrame.Magnitude ?? 0) * stepStartMassKg;
        AppliedThrottle = gateThrottle; // plan 1872 (diagnostics)
        // Plan 1618: the tick's forces are final; the stress pass runs on a worker beside the rest of the tick and is joined at its end.
        StartStressPass(assemblyParts, phys, body, atmosphere, deltaTime);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.stress-start", ref lap);

        // Plan 046: record which engines really burned this step (live groups only).
        var burning = new HashSet<string>(StringComparer.Ordinal);
        if (IsThrusting && gateThrottle > 0)
        {
            if (thrusterGroups is not null)
            {
                foreach (var g in ActiveEngines.LiveGroups(thrusterGroups, inventory))
                    foreach (var idx in g.EnginePartIndices)
                        burning.Add(assemblyParts[idx].PartInstanceId);
            }
            else if (entry.ActivatedPartIds is { } act)
            {
                burning.UnionWith(act);
            }
        }
        // Plan 369: a flamed-out jet burns nothing, so its flame, shimmer, trail and sound stop with it.
        if (_jetFlamedOut.Count > 0)
            burning.ExceptWith(_jetFlamedOut);
        if (_engineHeld.Count > 0)
            burning.ExceptWith(_engineHeld); // plan 1403
        _burningEnginePartIds = burning;
        // Plan 1686: activated engines that no fuelled group feeds (whatever the throttle), only while a mod layer runs: a hosted mod reads them as flamed out.
        _starvedEnginePartIds = null;
        if (ExternalModules.Provider is not null && thrusterGroups is not null && entry.ActivatedPartIds is { Count: > 0 } activatedIds)
        {
            var fed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in ActiveEngines.LiveGroups(thrusterGroups, inventory))
                foreach (var idx in g.EnginePartIndices)
                    fed.Add(assemblyParts[idx].PartInstanceId);
            foreach (var g in thrusterGroups)
                foreach (var idx in g.EnginePartIndices)
                    if (activatedIds.Contains(assemblyParts[idx].PartInstanceId) && !fed.Contains(assemblyParts[idx].PartInstanceId))
                        (_starvedEnginePartIds ??= new HashSet<string>(StringComparer.Ordinal)).Add(assemblyParts[idx].PartInstanceId);
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.burning-set", ref lap);

        var skipRails = MaintainNearbyPhysics(deltaTime);
        // Plan 606: a dock or a grab in that call merged another vessel's tanks into the primary's inventory; the local copy of this step is the pre-merge one,
        // and the electrical step below would read tank indices of the merged parts list off it (an out-of-range index) and write it back over the merge.
        if (_primaryInventoryMerged)
        {
            _primaryInventoryMerged = false;
            if (World.Vessels[PrimaryVesselIndex].Inventory is { } mergedInventory)
                inventory = mergedInventory;
        }
        skipRails.Add(PrimaryVesselIndex);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.nearby", ref lap);
        AdvanceRailsWithGround(skipRails, deltaTime, RailsMaxStep);

        // Inventory before the surface hold: an impact can remove parts (plan 062) and replace the
        // vessel's inventory, which a write-back after it would undo.
        if (!UnlimitedPropellant)
        {
            inventory = StepElectrical(inventory, deltaTime);
            World.ReplaceInventory(PrimaryVesselIndex, inventory);
            // Plan 076 Block E: track when the primary's EC was last advanced.
            World.SetLastEcAdvanceUt(PrimaryVesselIndex, World.UniversalTime);
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.electrical-rails", ref lap);
        // Plan 232: the burn moved propellant, so the part masses, centre of mass and inertia follow it.
        RefreshLiveMass();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.live-mass", ref lap);
        ApplySurfaceHold(utBefore);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.live-mass-surface-hold", ref lap);
        CommitFlightToWorld();

        // Plan 070: heat after the surface hold, so an impact this step resolves first and the
        // thermal step runs on the survivors; one overheat batch per step.
        StepThermal(deltaTime, atmosphere, body);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.thermal", ref lap);
        if (_lastOverheat is { } overheat && overheat.Time == UniversalTime)
            CommitFlightToWorld();
        JoinStressPass();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("pw.stress-join", ref lap);
    }

    /// <summary>
    /// Unpack other vessels inside the orbit bubble, step them as point masses, and bounce
    /// overlapping bounding spheres. Returns the indices that must not be Kepler-stepped.
    /// </summary>
    private HashSet<int> MaintainNearbyPhysics(double deltaTime)
    {
        var skip = new HashSet<int>();
        if (_debrisBurning.Count > 0)
            _debrisBurning.Clear(); // plan 677: refilled by the pieces that burn in this step
        var lapN = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        if (World.Vessels.Count <= 1 || !TryGetPrimaryRelativeState(out var self, out var body))
        {
            _unpacked.Clear();
            ApplyVesselLinks(deltaTime); // plan 1755: a link to an anchor or a lone craft still acts
            return skip;
        }

        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (i == PrimaryVesselIndex)
                continue;

            var entry = World.Vessels[i];
            if (entry.Kind == VesselKind.SpaceObject)
            {
                // Plan 688: an asteroid stays on its fixed rails. Plan 697: the craft touches it by ResolveRockContacts (a fixed sphere) and a grabbing unit takes it into the vessel.
                _unpacked.Remove(i);
                continue;
            }
            if (entry.LandedBodyFixed is not null)
            {
                // Held on the surface by World's rails step; integrating it would drop it (plan 064).
                // Plan 607: a wheeled craft its crew left wakes with its wheel physics when the person comes back within range.
                if (_craftSwitches.Count > 0 && TryResumeLeftCraft(i, body, self.Position))
                    continue;
                _unpacked.Remove(i);
                continue;
            }
            if (entry.Vessel.DominantBodyId != body.Id)
            {
                // Plan 122: another body's vessel is nowhere near the primary, and its state is not in this
                // body's frame: it stays on rails.
                _unpacked.Remove(i);
                continue;
            }
            var pos = _unpacked.TryGetValue(i, out var existing)
                ? existing.Position
                : entry.Vessel.RelativeState(body.Mu).Position;
            var dist = (pos - self.Position).Magnitude;

            // Plan 522: inside the atmosphere the flying row applies (unpack 2 km, pack 25 km): drag works on a piece
            // for as long as it is near, not only within the 350 m of the orbit row.
            var inAir = _atmospheresByBodyId is { Count: > 0 }
                && _atmospheresByBodyId.TryGetValue(body.Id, out var airSource)
                && pos.Magnitude - airSource.BodyRadius < airSource.TopAltitude;
            var unpackRange = inAir ? VesselActivationRanges.FlyingUnpackMetres : VesselActivationRanges.OrbitUnpackMetres;
            var packRange = inAir ? VesselActivationRanges.FlyingPackMetres : VesselActivationRanges.OrbitPackMetres;
            // Plan 2247: a neighbour joined to the controlled craft by a rope is in physics at any distance (the rope acts only between two ends in physics).
            var roped = LinkedToPrimary(i);
            // Plan 2252: a neighbour joined by a rope to another neighbour, both in the load range of the controlled craft, is in physics with it (no rails warp
            // runs this step; the rails branch packs both). Out of range, the pair follows the distance rules above.
            var pairKept = !roped && NeighbourKeptInLoad(i, self.Position, body.Id);
            if (dist <= unpackRange || roped || pairKept)
            {
                if (!_unpacked.ContainsKey(i))
                {
                    var mass = entry.Inventory?.TotalMassKg ?? 1.0;
                    if (mass <= 0)
                        mass = 1.0;
                    _unpacked[i] = PhysicsState.FromRails(entry.Vessel, body.Mu, mass);
                }
            }
            else if (dist >= packRange)
            {
                if (_rolling.Contains(i))
                    HoldRollingCraft(i, body); // plan 586: rails would drop it through the ground; it stops where it is
                else
                    _unpacked.Remove(i);
            }
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("nb.unpack", ref lapN);
        var stale = new List<int>();
        foreach (var key in _unpacked.Keys)
        {
            if (key <= PrimaryVesselIndex || key >= World.Vessels.Count)
                stale.Add(key);
        }
        foreach (var key in stale)
            _unpacked.Remove(key);

        var grounded = new List<int>();
        foreach (var index in new List<int>(_unpacked.Keys))
        {
            // Plan 462: a limp person tumbles, lies and stands up (plan 442's ragdoll); only limp ones pay for it.
            if (_limpPersons.Count > 0 && _limpPersons.ContainsKey(index))
            {
                var limpPhys = StepLimpPerson(index, _unpacked[index], body, deltaTime, out var recovered);
                if (!recovered)
                {
                    _unpacked[index] = limpPhys;
                    skip.Add(index);
                }
                continue;
            }

            // Plan 586: a craft left rolling on the ground moves on its momentum and slows by rolling resistance or its brakes.
            if (_rolling.Contains(index))
            {
                var rolled = StepRollingCraft(index, _unpacked[index], body, deltaTime, out var rolledStopped);
                _unpacked[index] = rolled;
                if (rolledStopped)
                    HoldRollingCraft(index, body);
                else
                    skip.Add(index);
                continue;
            }

            // Aero and chutes on debris, and the ground under it (plan 067).
            var phys = StepDebrisInBubble(index, _unpacked[index], body, deltaTime, out var touchedDown);
            // Plan 462: a person who comes down hard goes limp instead of being held.
            if (touchedDown && World.Vessels[index].Kind == VesselKind.Eva && TryBeginLimpOnLanding(index, phys, body))
                touchedDown = false;

            _unpacked[index] = phys;
            // Plan 401: a piece that stays in the bubble is written back once, after the collisions (below); only one that touched down
            // is read from the world by LandDebris, so only that one is written here.
            if (touchedDown)
            {
                World.ReplaceVessel(index, PieceRails(index, phys, body));
                grounded.Add(index);
            }
            else
                skip.Add(index);
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("nb.step-debris", ref lapN);
        DebrisLaps.Flush();

        // Highest index first: a total loss removes its vessel and shifts the ones after it.
        grounded.Sort();
        for (var g = grounded.Count - 1; g >= 0; g--)
            LandDebris(grounded[g], body);
        StepCrashPieces(body); // plan 729: rest clocks and despawn of the pieces a crash made
        if (grounded.Count > 0)
        {
            // Indices may have shifted; the skip set is rebuilt from what is still unpacked.
            skip.Clear();
            foreach (var key in _unpacked.Keys)
                skip.Add(key);
        }

        PrunePersonsThrown();
        ApplyDockingMagnet(body, deltaTime);
        ApplyVesselLinks(deltaTime); // plan 1755: cables and struts between craft, after the vessels moved this tick
        // Plan 2126: a rope that lifted a held piece off the ground put it in physics just now; the rails step after this must not take it (its ground-level
        // place, off the rails state it had when held, read as "below the surface" and the piece was deleted as stage debris).
        foreach (var key in _unpacked.Keys)
            skip.Add(key);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("nb.docking", ref lapN);
        PruneSeparating();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("nb.prune-separating", ref lapN);
        ResolveUnpackedCollisions(body);
        CollideLaps.Flush(); // Plan 2307: the pair laps of this step, once
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("nb.collide-unpacked", ref lapN);
        ResolveRockContacts(body); // plan 697
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("nb.collisions", ref lapN);
        ResolveHeldPieceCollisions(body, skip);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("nb.held", ref lapN);
        foreach (var index in skip)
        {
            if (!_unpacked.TryGetValue(index, out var phys))
                continue;
            World.ReplaceVessel(index, PieceRails(index, phys, body));
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("nb.replace", ref lapN);

        if (_pendingAutoCaptureIndex is int capture)
        {
            _pendingAutoCaptureIndex = null;
            TargetVesselIndex = capture;
            TryDockWithTarget();
        }
        ProcessPendingGrapple(); // plan 606
        ProcessPendingRockGrab(); // plan 697

        return skip;
    }

    /// <summary>Plan 1422: the latch limits of the port part with this id (its <c>ModuleDockingNode</c>, absent keys the default).</summary>
    private DockingMagnet.LatchSpec LatchSpecOf(IReadOnlyList<CraftAssemblyPart>? parts, string? partInstanceId)
    {
        if (parts is not null && partInstanceId is not null && _partCatalogueByName is not null)
            foreach (var p in parts)
                if (string.Equals(p.PartInstanceId, partInstanceId, StringComparison.Ordinal))
                    return _partCatalogueByName.TryGetValue(p.PartName, out var def) && DockingMagnet.LatchSpec.FromPart(def) is { } s ? s : DockingMagnet.LatchSpec.Default;
        return DockingMagnet.LatchSpec.Default;
    }

    private void ApplyDockingMagnet(BodyRecord body, double deltaTime)
    {
        if (_flight?.ActivePhysics is not { } primary || _unpacked.Count == 0)
            return;

        var attA = EffectiveAttitude;
        var portsA = DockingMagnet.PortsOn(World.Vessels[PrimaryVesselIndex].AssemblyParts, World.DockNodeOf);
        if (portsA.Count == 0)
            return;

        var changedPrimary = false;
        foreach (var index in new List<int>(_unpacked.Keys))
        {
            var other = _unpacked[index];
            var attB = World.Vessels[index].Attitude ?? attA;
            var portsB = DockingMagnet.PortsOn(World.Vessels[index].AssemblyParts, World.DockNodeOf);
            if (portsB.Count == 0)
                continue;
            if (!DockingMagnet.TryBestPair(
                    portsA, attA, primary.Position, portsB, attB, other.Position,
                    out var fromAtoB, out var dist, out var latchPortA, out var latchPortB))
            {
                _undockHoldIndices.Remove(index); // clear of the pull range: the hold is over (plan 1407)
                continue;
            }
            if (_undockHoldIndices.Contains(index))
                continue;

            // Plan 1422: it latches only when the faces are nearly straight and the closing is slow; otherwise the magnet pulls and nothing latches.
            // The pull does not speed the pair past 80 % of the latch speed limit (it would otherwise carry a gentle approach over the limit and refuse its own capture).
            var latchSpec = DockingMagnet.LatchSpec.Stricter(LatchSpecOf(World.Vessels[PrimaryVesselIndex].AssemblyParts, latchPortA.PartInstanceId),
                LatchSpecOf(World.Vessels[index].AssemblyParts, latchPortB.PartInstanceId));
            var force = (other.Velocity - primary.Velocity).Magnitude < 0.8 * latchSpec.MaxRelativeSpeed
                ? DockingMagnet.AttractiveForceOnA(fromAtoB, dist)
                : Vec3.Zero;
            if (primary.Mass > 0)
                primary = primary with { Velocity = primary.Velocity + force * (deltaTime / primary.Mass) };
            if (other.Mass > 0)
                other = other with { Velocity = other.Velocity - force * (deltaTime / other.Mass) };
            _unpacked[index] = other;
            changedPrimary = true;

            if (DockingMagnet.CanLatch(latchSpec, dist, attA.Rotate(latchPortA.BodyOut), attB.Rotate(latchPortB.BodyOut), other.Velocity - primary.Velocity))
                _pendingAutoCaptureIndex = index;
        }

        if (changedPrimary)
        {
            _flight = FlightSession.FromPhysics(primary, _flight.Policy, _flight.Name)
                .WithAttitude(_flight.Attitude ?? _attitude);
        }
    }

    /// <summary>
    /// Plan 114: two vessels collide by their parts' boxes when both have boxes, and by their bounding spheres
    /// otherwise (no drag cubes). While a docking-port pair is within <see cref="DockingMagnet.AcquireRangeMetres"/>,
    /// the two port parts and the parts they hang off do not collide, so the magnet and capture take over there.
    /// Returns the same four changes as <see cref="VesselActivationRanges.TryComputeSphereCollision"/>.
    /// </summary>
    /// <summary>Plan 2307: where one vessel-vessel pair's collision test spends its time (the broad phase, the boxes of each side, the ports, the deepest pair, the push), given to the profiler once a call.</summary>
    private static readonly Periapsis.Sim.Diagnostics.LapSet CollideLaps = new(
        "nbc.broad", "nbc.boxes-a", "nbc.boxes-b", "nbc.ports", "nbc.deepest", "nbc.push");

    private bool TryComputeVesselCollision(
        in PhysicsState a,
        Quat attitudeA,
        IReadOnlyList<CraftAssemblyPart>? partsA,
        double radiusA,
        in PhysicsState b,
        Quat attitudeB,
        IReadOnlyList<CraftAssemblyPart>? partsB,
        double radiusB,
        out Vec3 positionChangeA,
        out Vec3 velocityChangeA,
        out Vec3 positionChangeB,
        out Vec3 velocityChangeB)
    {
        // Plan 323: a person is a sphere of their own radius against the other vessel's part boxes (as a bounding sphere of a vessel's size they
        // were stopped a metre or more short of a hull). Either side can be the person: a craft flown past one left standing.
        // A person holding a ladder is held against the hull by design (plan 214): no push while they hold it.
        if ((PersonRadius(partsA) is not null || PersonRadius(partsB) is not null) && EvaHeld)
        {
            positionChangeA = velocityChangeA = positionChangeB = velocityChangeB = Vec3.Zero;
            return false;
        }
        if (PersonRadius(partsA) is { } personA && CollisionBoxesOf(partsB, attitudeB) is { Count: > 0 } boxesOfB)
            return VesselPartCollision.TrySphereAgainstBoxes(a, personA, b, boxesOfB, null,
                out positionChangeA, out velocityChangeA, out positionChangeB, out velocityChangeB);
        if (PersonRadius(partsB) is { } personB && CollisionBoxesOf(partsA, attitudeA) is { Count: > 0 } boxesOfA)
            return VesselPartCollision.TrySphereAgainstBoxes(b, personB, a, boxesOfA, null,
                out positionChangeB, out velocityChangeB, out positionChangeA, out velocityChangeA);

        // Plan 401: out of reach of each other's bounding reach, nothing touches (the box broad phase and the sphere test both say so),
        // and building every part box of both vessels to find that out cost 0.8 MB a frame with debris about.
        var lap = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        if ((b.Position - a.Position).Magnitude >= radiusA + radiusB)
        {
            positionChangeA = velocityChangeA = positionChangeB = velocityChangeB = Vec3.Zero;
            return false;
        }
        CollideLaps.Lap(0, ref lap);

        var boxesA = CollisionBoxesOf(partsA, attitudeA);
        CollideLaps.Lap(1, ref lap);
        var boxesB = boxesA.Count == 0
            ? boxesA
            : CollisionBoxesOf(partsB, attitudeB);
        CollideLaps.Lap(2, ref lap);
        if (boxesA.Count == 0 || boxesB.Count == 0)
            return VesselActivationRanges.TryComputeSphereCollision(
                a, b, radiusA, radiusB,
                out positionChangeA, out velocityChangeA, out positionChangeB, out velocityChangeB);

        HashSet<string>? skipA = null;
        HashSet<string>? skipB = null;
        if (DockingMagnet.TryBestPair(
                PortsOfParts(partsA), attitudeA, a.Position,
                PortsOfParts(partsB), attitudeB, b.Position,
                out _, out _, out var portA, out var portB))
        {
            skipA = PortAndParentIds(partsA, portA.PartInstanceId);
            skipB = PortAndParentIds(partsB, portB.PartInstanceId);
        }
        CollideLaps.Lap(3, ref lap);

        // Plan 2307: the deepest pair is searched once; the push is worked out from that same contact (it used to search the box pairs a second time).
        var contact = VesselPartCollision.DeepestContact(a, b, boxesA, boxesB, radiusA, radiusB, skipA, skipB);
        if (contact is { } found)
        {
            LastVesselPartContact = found;
            _grappleContact = found;
        }
        CollideLaps.Lap(4, ref lap);
        var hit = VesselPartCollision.ComputeFromContact(
            a, b, contact,
            out positionChangeA, out velocityChangeA, out positionChangeB, out velocityChangeB);
        CollideLaps.Lap(5, ref lap);
        return hit;
    }

    /// <summary>Plan 323: the person's collision radius when these parts are one person outside (a single <see cref="EvaPartName"/> part), else null.</summary>
    private static double? PersonRadius(IReadOnlyList<CraftAssemblyPart>? parts) =>
        parts is { Count: 1 } && string.Equals(parts[0].PartName, EvaPartName, StringComparison.Ordinal) ? EvaMotion.RadiusMetres : null;

    /// <summary>
    /// The deepest part pair of the latest vessel-vessel box contact (plan 114), for the harness; null until one
    /// happens. Part A is on the primary.
    /// </summary>
    public VesselPartContact? LastVesselPartContact { get; private set; }

    /// <summary>
    /// Broad-phase radius of a vessel (plan 114): the larger of the bounding sphere (part origins) and the reach of
    /// its part boxes, which also covers a wide part sideways of the axis. Rotation does not change either.
    /// </summary>
    private double CollisionReach(IReadOnlyList<CraftAssemblyPart>? parts)
    {
        // Plan 401: per part list (a list is replaced, never edited, when the craft changes).
        if (parts is null)
            return ComputeCollisionReach(parts);
        var box = _collisionReachCache.GetValue(parts, p => new System.Runtime.CompilerServices.StrongBox<double>(ComputeCollisionReach(p)));
        return box.Value;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, System.Runtime.CompilerServices.StrongBox<double>> _collisionReachCache = new();

    private double ComputeCollisionReach(IReadOnlyList<CraftAssemblyPart>? parts) =>
        System.Math.Max(VesselActivationRanges.CollisionRadius(parts),
            VesselPartCollision.Reach(CollisionBoxesOf(parts, Quat.Identity)));

    private HashSet<string>? CompoundPartIds(IReadOnlyList<CraftAssemblyPart>? parts)
    {
        if (parts is null || _compoundPartNames.Count == 0)
            return null;
        HashSet<string>? ids = null;
        foreach (var p in parts)
        {
            if (p.PartName is not null && _compoundPartNames.Contains(p.PartName))
                (ids ??= new HashSet<string>(StringComparer.Ordinal)).Add(p.PartInstanceId);
        }
        return ids;
    }

    /// <summary>Plan 2307: the docking ports of a part list, read once per list (a list is replaced, never edited, when the craft changes): the pair test asked for them for every piece every tick, and the primary's list is 600 parts.</summary>
    private IReadOnlyList<DockingMagnet.Port> PortsOfParts(IReadOnlyList<CraftAssemblyPart>? parts)
    {
        if (parts is null)
            return DockingMagnet.PortsOn(parts, World.DockNodeOf);
        if (_portsOfParts.TryGetValue(parts, out var known) && ReferenceEquals(known.NodeOf, World.DockNodeOf))
            return known.Ports;
        var ports = DockingMagnet.PortsOn(parts, World.DockNodeOf);
        _portsOfParts.AddOrUpdate(parts, new PortsOfPartsEntry(World.DockNodeOf, ports));
        return ports;
    }

    private sealed record PortsOfPartsEntry(Func<string, DockingMagnet.DockNode?>? NodeOf, IReadOnlyList<DockingMagnet.Port> Ports);

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, PortsOfPartsEntry> _portsOfParts = new();

    private static HashSet<string> PortAndParentIds(IReadOnlyList<CraftAssemblyPart>? parts, string? portId)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (portId is null || parts is null)
            return ids;
        ids.Add(portId);
        foreach (var p in parts)
            if (p.PartInstanceId == portId && p.ParentInstanceId is { } parent)
                ids.Add(parent);
        return ids;
    }

    private void ResolveUnpackedCollisions(BodyRecord body)
    {
        if (_flight?.ActivePhysics is not { } primary || _unpacked.Count == 0)
            return;

        var primaryRadius = CollisionReach(World.Vessels[PrimaryVesselIndex].AssemblyParts);
        var changedPrimary = false;

        // Plan 090: every piece is resolved against the primary as it stood at the start of the pass,
        // and the primary's corrections are summed and applied once. Resolving through a primary the
        // previous piece had already moved made two mirror-image pieces get different results.
        var snapshot = primary;
        var primaryAttitude = EffectiveAttitude;
        var primaryPosition = Vec3.Zero;
        var primaryVelocity = Vec3.Zero;
        foreach (var index in new List<int>(_unpacked.Keys))
        {
            var other = _unpacked[index];
            var otherRadius = CollisionReach(World.Vessels[index].AssemblyParts);
            // Plan 639: a freshly separated piece is exempt only while its part boxes touch the stack at the joint; the first step they do not touch it collides like any other.
            var separating = IsSeparating(index);
            _grappleContact = null;
            // Plan 2120: a piece tied to the controlled craft by a rope (a hook on its winch's cable) does not collide with it, as the original's cable
            // parts ignore the craft they hang from: its bounding spheres overlap the part it hangs from and held it there.
            if (IsRopedTo(PrimaryVesselIndex, index))
                continue;
            if (!TryComputeVesselCollision(
                    snapshot, primaryAttitude, World.Vessels[PrimaryVesselIndex].AssemblyParts, primaryRadius,
                    other, World.Vessels[index].Attitude ?? Quat.Identity, World.Vessels[index].AssemblyParts, otherRadius,
                    out var positionA, out var velocityA, out var positionB, out var velocityB))
            {
                if (separating)
                    EndSeparationExemption(index);
                continue;
            }
            if (separating)
                continue; // still touching at the joint it left: no push
            // Plan 606: an armed grabbing unit that touches latches (queued; done at the end of the step).
            if (_grappleContact is { } grappleContact)
                NoteGrappleContact(index, grappleContact, primaryAttitude, snapshot, World.Vessels[index].Attitude ?? Quat.Identity, other);
            // Plan 454: the controlled person run into by a vessel at speed goes limp (or is killed).
            if (PrimaryKind == VesselKind.Eva)
                StrikeControlledPerson(snapshot, other, velocityA, body);
            primaryPosition += positionA;
            primaryVelocity += velocityA;
            // Plan 632: a craft standing on its wheels is pushed along the ground; a push into the ground is the wheels' to carry, not a shove of the hull through them.
            if (IsLeftCraftOnWheels(index) && other.Position.SqrMagnitude > 0)
            {
                var up = other.Position.Normalized;
                var down = Vec3.Dot(positionB, up);
                if (down < 0)
                    positionB -= up * down;
                var sink = Vec3.Dot(velocityB, up);
                if (sink < 0)
                    velocityB -= up * sink;
            }
            _unpacked[index] = other with
            {
                Position = other.Position + positionB,
                Velocity = other.Velocity + velocityB,
            };
            changedPrimary = true;
        }

        if (changedPrimary)
        {
            primary = primary with
            {
                Position = primary.Position + primaryPosition,
                Velocity = primary.Velocity + primaryVelocity,
            };
            _flight = FlightSession.FromPhysics(primary, _flight.Policy, _flight.Name)
                .WithAttitude(_flight.Attitude ?? _attitude);
        }
    }

    /// <summary>
    /// Re-express assembly-frame parts as CoM-relative poses in the vessel BODY frame — the frame
    /// <see cref="Aero.VesselAeroSampler.Sample"/> documents for its <c>comRelativeParts</c>
    /// parameter, and the one <c>PhysicsIntegrator</c> rotates the airstream into before sampling.
    /// <para>
    /// Two steps, and both matter: subtract the centre of mass (assembly poses are measured from the
    /// root part) and rotate assembly axes into body axes (the assembly stack runs along +Y, the body
    /// frame's thruster axis is +Z). Doing only the first leaves the moment about the wrong axes;
    /// doing neither inflates every aerodynamic lever arm by the root-to-CoM distance.
    /// </para>
    /// </summary>
    /// <remarks>
    /// <b>Public deliberately, so the frame contract can be tested.</b> This conversion being absent
    /// was a live defect that every one of 1,178 tests passed through, because the wiring that feeds
    /// the aero sampler is not reachable from any test fixture (the synthetic craft has no drag
    /// cubes). Exposing the pure function makes the property assertable —
    /// <c>AeroFrameConversionTests</c> — rather than resting on a flight nobody will repeat.
    /// </remarks>
    public static IReadOnlyList<CraftAssemblyPart> ToBodyFrameAboutCom(
        IReadOnlyList<CraftAssemblyPart> assemblyParts,
        Vec3 centreOfMass)
    {
        // Plan 401: the same list and centre of mass give the same answer, and the aero, the thermal step and the debris all ask every
        // frame; a part list is replaced, never edited, when the craft changes. The answer is read-only for every caller.
        var cache = BodyFrameCache.GetOrCreateValue(assemblyParts);
        lock (cache)
        {
            if (cache.Result is not null
                && BitConverter.DoubleToInt64Bits(cache.Com.X) == BitConverter.DoubleToInt64Bits(centreOfMass.X)
                && BitConverter.DoubleToInt64Bits(cache.Com.Y) == BitConverter.DoubleToInt64Bits(centreOfMass.Y)
                && BitConverter.DoubleToInt64Bits(cache.Com.Z) == BitConverter.DoubleToInt64Bits(centreOfMass.Z))
                return cache.Result;
            var made = ConvertToBodyFrame(assemblyParts, centreOfMass);
            cache.Com = centreOfMass;
            cache.Result = made;
            return made;
        }
    }

    private sealed class BodyFrameEntry
    {
        public Vec3 Com;
        public IReadOnlyList<CraftAssemblyPart>? Result;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, BodyFrameEntry> BodyFrameCache = new();

    private static IReadOnlyList<CraftAssemblyPart> ConvertToBodyFrame(IReadOnlyList<CraftAssemblyPart> assemblyParts, Vec3 centreOfMass)
    {
        // Plan 499: a list a servo's step made (blocks, most shared with the step before) is read in the body frame without a copy; the rotations are kept per block.
        if (assemblyParts is PartBlockList blockParts)
            return new BodyFramePartList(blockParts, centreOfMass);
        // Plan 476: in blocks (small arrays on the ordinary heap), not one array of 170 KiB on the large object heap that a moving servo made anew every step.
        return PartBlockList.Create(assemblyParts.Count, i =>
        {
            var part = assemblyParts[i];
            var comRelative = new Pose(part.LocalPose.Position - centreOfMass, part.LocalPose.Rotation);
            return new CraftAssemblyPart(
                part.PartInstanceId,
                part.PartName,
                CraftAssembly.AssemblyToBodyPose(comRelative),
                part.MassKg,
                part.Stage,
                part.AftExtentBelowOrigin,
                MirrorAxis: part.MirrorAxis,
                SymmetryGroupId: part.SymmetryGroupId);
        });
    }

    /// <summary>
    /// Join this vessel's parts against the catalogue's RCS data, converting each matched part's
    /// assembly-frame pose into a CoM-relative lever arm in the vessel BODY frame.
    /// <para>
    /// The conversion is the same one <see cref="BuildGimbalMounts"/> already applies:
    /// subtract CoM, then <see cref="CraftAssembly.AssemblyToBodyPosition"/>. Without it a
    /// centreline block's arm stays <c>(0, −L, 0)</c> in the hangar frame, so yaw capacity is
    /// exactly zero and roll is invented — 021d's known defect, identical in shape to the
    /// gimbal join 024 had to fix. Public so a test can go through this join rather than
    /// around it.
    /// </para>
    /// </summary>
    public static IReadOnlyList<FlightControls.RcsThruster> BuildRcsThrusters(
        IReadOnlyList<CraftAssemblyPart> parts,
        Vec3 centreOfMass,
        IReadOnlyDictionary<string, Data.Parts.RcsData.RcsEntry>? rcsByPartName,
        IReadOnlyDictionary<string, Data.Parts.PartDefinition>? catalogue = null,
        IReadOnlyDictionary<string, string>? selectedVariants = null)
    {
        if (rcsByPartName is not { Count: > 0 })
            return System.Array.Empty<FlightControls.RcsThruster>();

        var thrusters = new List<FlightControls.RcsThruster>();
        foreach (var part in parts)
        {
            if (part.PartName is null || !rcsByPartName.TryGetValue(part.PartName, out var rcs))
                continue;
            var assemblyArm = part.LocalPose.Position - centreOfMass;
            var bodyPos = CraftAssembly.AssemblyToBodyPosition(assemblyArm);

            var directions = rcs.ResolvedDirections;
            if (directions.Count > 0)
            {
                // The resolved directions are in the part's own (unplaced) body frame. A radially attached block is
                // placed turned, so each direction must be carried by the part's orientation, exactly as the arm is
                // carried by its position (plan 144). Left unrotated, every block of a ring pushed the same way.
                var partRotation = CraftAssembly.AssemblyToBodyOrientation(part.LocalPose.Rotation);
                // One thruster per nozzle direction. Thrust is divided equally among nozzles
                // since the config's thrusterPower is per-part total.
                // Plan 380: only the nozzles of the part's active variant (a block's model holds the nozzles of every variant, and a duplicate transform is one nozzle).
                Data.Parts.PartDefinition? definition = null;
                catalogue?.TryGetValue(part.PartName, out definition);
                string? variantName = null;
                if (part.PartInstanceId is not null)
                    selectedVariants?.TryGetValue(part.PartInstanceId, out variantName);
                var active = rcs.ActiveNozzles(definition, variantName);
                var perNozzleThrust = rcs.ThrustNewtons / System.Math.Max(1, active.Count);
                var positions = rcs.Positions is { } ps && ps.Count == directions.Count ? ps : null;
                foreach (var n in active)
                {
                    var dir = directions[n];
                    // Plan 145: the arm is the nozzle's own position (part origin + part orientation x nozzle offset),
                    // not the part origin, when the model gave one.
                    var arm = positions is null
                        ? bodyPos
                        : bodyPos + partRotation.Rotate(new Vec3(positions[n].X, positions[n].Y, positions[n].Z));
                    thrusters.Add(new FlightControls.RcsThruster(
                        arm,
                        perNozzleThrust,
                        rcs.VacuumIspSeconds,
                        rcs.ResourceName,
                        Direction: partRotation.Rotate(new Vec3(dir.X, dir.Y, dir.Z)),
                        PartName: part.PartName,
                        PartInstanceId: part.PartInstanceId,
                        NozzleIndex: n));
                }
            }
            else
            {
                // Fallback: omnidirectional thruster (Direction = zero vector).
                thrusters.Add(new FlightControls.RcsThruster(
                    bodyPos,
                    rcs.ThrustNewtons,
                    rcs.VacuumIspSeconds,
                    rcs.ResourceName));
            }
        }

        return thrusters;
    }

    /// <summary>
    /// Plan 1791: whether one of the part's MODULE nodes is run by the external provider from its own code (<see cref="IExternalModuleProvider.SuppliesModule"/>).
    /// Names only: the answer is the same for every part of a definition, and a stage press reads it once per part of the craft.
    /// </summary>
    private static bool RunsSuppliedModule(
        CraftAssemblyPart part,
        IReadOnlyDictionary<string, Data.Parts.PartDefinition> partCatalogue)
    {
        if (ExternalModules.Provider is not { } provider || part.PartName is null || !partCatalogue.TryGetValue(part.PartName, out var def))
            return false;
        foreach (var child in def.SourceNode.Nodes)
            if (string.Equals(child.Name, "MODULE", StringComparison.Ordinal) && child.GetValues("name") is { Count: > 0 } names
                && provider.SuppliesModule(names[0].Trim()))
                return true;
        return false;
    }

    /// <summary>
    /// Check whether an assembly part is an engine (has a stock ModuleEngines or demo.engine module).
    /// </summary>
    private static bool IsEnginePart(
        CraftAssemblyPart part,
        IReadOnlyDictionary<string, Data.Parts.PartDefinition> partCatalogue)
    {
        if (part.PartName is null || !partCatalogue.TryGetValue(part.PartName, out var def))
            return false;
        // Plan 2332 (G): a DLL engine the provider supplies to this flight part is an engine too (EngineModuleNames.IsEngine, through the flight's state).
        if (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, false, out var stockSpec) && stockSpec is not null
            && stockSpec.VacuumIspSeconds > 0)
            return true;
        if (DemoEngineModule.TryFindOnPart(def, out var demoSpec) && demoSpec.IspSeconds > 0)
            return true;
        return false;
    }

    private IReadOnlyList<CraftAssemblyPart>? _suppliedScanParts;
    private bool _suppliedScanResult;

    /// <summary>
    /// Plan 2332 (F2): a primary vessel with a part a provider may supply an engine for (<see cref="EngineModuleNames.HasSuppliedEngineCandidate"/>) reads its
    /// thruster again each step: the provider's module loads after the craft is built (its thrust is 0 at spawn), so the thruster built then is the fallback.
    /// The scan of the part list is kept by its reference (the list is replaced, never edited, when the craft changes).
    /// </summary>
    private void RefreshSuppliedEngines()
    {
        if (ExternalModules.Provider is null || _partCatalogueByName is null || World.Vessels.Count <= PrimaryVesselIndex)
            return;
        var parts = World.Vessels[PrimaryVesselIndex].AssemblyParts;
        if (parts is null || parts.Count == 0)
            return;
        if (!ReferenceEquals(parts, _suppliedScanParts))
        {
            _suppliedScanParts = parts;
            _suppliedScanResult = false;
            foreach (var p in parts)
                if (p.PartName is not null && _partCatalogueByName.TryGetValue(p.PartName, out var def) && EngineModuleNames.HasSuppliedEngineCandidate(def))
                {
                    _suppliedScanResult = true;
                    break;
                }
        }
        if (_suppliedScanResult)
            RecomputeThrusterFromActivated();
    }

    /// <summary>
    /// Recompute <see cref="_thruster"/> from the primary vessel's activated engine parts (plan 046 Phase A).
    /// Sets _thruster to null when no engines are activated (coast).
    /// </summary>
    private void RecomputeThrusterFromActivated()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
        {
            _thruster = null;
            return;
        }

        var primary = World.Vessels[PrimaryVesselIndex];
        var asmParts = primary.AssemblyParts;
        var activated = WithoutHeldEngines(primary.ActivatedPartIds);

        if (asmParts is null || asmParts.Count == 0 || activated is null || activated.Count == 0)
        {
            _thruster = null;
            return;
        }

        _thruster = ActiveEngines.BuildThruster(asmParts, activated, _partCatalogueByName, _resourceDensities,
            primary.ThrustLimits, primary.EngineModes, _jetFlamedOut);
    }

    /// <summary>
    /// Return the cached flight stage analysis, recomputing when the key changes (plan 061 §B).
    /// Key: CurrentStage, part count, activated-set count, total propellant (rounded to 0.1%).
    /// Recomputes at most every 0.25s while engines burn.
    /// </summary>
    private FlightStageAnalysis.FlightAnalysisResult GetOrRecomputeFlightAnalysis()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
        {
            _flightAnalysisCache = default;
            _analysisTask = null;
            return default;
        }

        var primary = World.Vessels[PrimaryVesselIndex];
        var asmParts = primary.AssemblyParts;
        var inventory = primary.Inventory;
        if (asmParts is null || asmParts.Count == 0 || inventory is null)
        {
            _flightAnalysisCache = default;
            _analysisTask = null;
            return default;
        }

        var activated = primary.ActivatedPartIds;
        var currentStage = inventory.CurrentStage;
        var partCount = asmParts.Count;
        var activatedCount = activated?.Count ?? 0;

        // Propellant key: total propellant mass rounded to 0.1% for cache invalidation
        double totalProp = 0;
        foreach (var t in inventory.Tanks)
            totalProp += t.ContentsMassKg;
        var propKey = totalProp > 0 ? (long)(totalProp * 1000) : 0;

        // Check if cache is still valid
        // Plan 391: a burn changes the propellant key every frame, and the stage walk costs 4 ms on a 600-part craft; the propellant alone forces a recompute only
        // when it has moved by more than half a percent since the last one (the interval below refreshes it otherwise), the structure at once.
        var propMoved = propKey != _cachePropellantKey
                        && System.Math.Abs(propKey - _cachePropellantKey) > System.Math.Max(1, System.Math.Abs(_cachePropellantKey) / 200);
        var keyChanged = currentStage != _cacheStage
                      || partCount != _cachePartCount
                      || activatedCount != _cacheActivatedCount
                      || propMoved;

        var isBurning = _burningEnginePartIds.Count > 0;
        var timeSinceRecompute = UniversalTime - _cacheLastRecomputeUt;
        var shouldRecompute = keyChanged || (!isBurning && timeSinceRecompute > CacheMinIntervalSec)
                              || (isBurning && timeSinceRecompute > CacheMinIntervalSec);

        // Plan 391: a head that asks for it (Godot) gets the refresh of a figure that only aged (the burn's propellant, the 0.25 s interval) from a worker thread: the stage walk of a
        // 600-part craft takes tens of milliseconds, a visible hitch four times a second and again at every staging, and the answer is only ever shown a little late. The rows of the
        // craft before a staging stand for the few frames the worker needs; an answer computed for a structure that is no longer the craft's is dropped and asked for again. The first
        // answer (nothing to show yet) is computed on the spot. The inputs are immutable (the part list, the inventory) or copied (the lit set).
        if (AsyncFlightAnalysis && !_analysisFaulted)
        {
            if (_analysisTask is { IsCompleted: true } finished)
            {
                _analysisTask = null;
                // A worker that threw is not asked again: the computation falls back to the caller's thread, where the same exception surfaces as it always did.
                if (finished.IsFaulted)
                {
                    _analysisFaulted = true;
                    _ = finished.Exception;
                    return GetOrRecomputeFlightAnalysis();
                }
                if (finished.IsCompletedSuccessfully && finished.Result is { } done && done.StructureStillCurrent(currentStage, partCount, activatedCount))
                {
                    _flightAnalysisCache = done.Result;
                    _cacheStage = done.Stage;
                    _cachePartCount = done.PartCount;
                    _cacheActivatedCount = done.ActivatedCount;
                    _cachePropellantKey = done.PropKey;
                    _cacheLastRecomputeUt = done.Ut;
                    timeSinceRecompute = UniversalTime - _cacheLastRecomputeUt;
                    shouldRecompute = (currentStage != _cacheStage || partCount != _cachePartCount || activatedCount != _cacheActivatedCount)
                                      || timeSinceRecompute > CacheMinIntervalSec;
                    propMoved = false;
                }
            }
            if (_flightAnalysisCache.Rows is { Count: > 0 })
            {
                if (shouldRecompute && _analysisTask is null)
                {
                    var partsCopy = asmParts;
                    var inventoryCopy = inventory;
                    var activatedCopy = activated is null ? null : new HashSet<string>(activated, StringComparer.Ordinal);
                    var catalogue = _partCatalogueByName;
                    var decouplers = _decouplerPartNames;
                    var densities = _resourceDensities;
                    var stageNow = currentStage;
                    var utNow = UniversalTime;
                    var propNow = propKey;
                    _analysisTask = Task.Run(() =>
                    {
                        var result = FlightStageAnalysis.Analyse(partsCopy, inventoryCopy, activatedCopy, stageNow, catalogue, decouplers, densities);
                        return new AnalysisAnswer(result, stageNow, partsCopy.Count, activatedCopy?.Count ?? 0, propNow, utNow);
                    });
                }
                return _flightAnalysisCache;
            }
            // Nothing to show yet: compute now.
            _analysisTask = null;
        }
        else if (!shouldRecompute && _flightAnalysisCache.Rows is { Count: > 0 })
        {
            return _flightAnalysisCache;
        }

        // Recompute
        var lapA = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        _flightAnalysisCache = FlightStageAnalysis.Analyse(
            asmParts, inventory, activated, currentStage,
            _partCatalogueByName, _decouplerPartNames, _resourceDensities);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("an.analyse", ref lapA);

        _cacheStage = currentStage;
        _cachePartCount = partCount;
        _cacheActivatedCount = activatedCount;
        _cachePropellantKey = propKey;
        _cacheLastRecomputeUt = UniversalTime;

        return _flightAnalysisCache;
    }

    private FlightStageAnalysis.FlightAnalysisResult ClearFlightAnalysisCache()
    {
        _flightAnalysisCache = default;
        _analysisTask = null;
        _cacheStage = _cachePartCount = _cacheActivatedCount = -1;
        _cachePropellantKey = -1;
        return default;
    }

    /// <summary>
    /// Diagnostic (harness): one line per thruster group the physics flies — engines, thrust, mass
    /// flow, propellant mix, how many feed tanks (with their resources) it can drain, and the distinct stages
    /// of those tanks (plan 084: a booster's tanks show a higher stage than the core's).
    /// </summary>
    public string DescribeEngineFeed()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
            return "no vessel";
        var primary = World.Vessels[PrimaryVesselIndex];
        if (primary.AssemblyParts is not { Count: > 0 } asm || primary.ActivatedPartIds is not { Count: > 0 } act || primary.Inventory is not { } inv)
            return "no activated engines";
        var groups = ActiveEngines.BuildThrusterGroups(asm, act, _partCatalogueByName, _decouplerPartNames, inv,
            _resourceDensities, primary.ThrustLimits, primary.EngineModes);
        var sb = new System.Text.StringBuilder();
        sb.Append("groups=").Append(groups.Count).Append(" activated=").Append(act.Count)
            .Append(" tanksWithOwner=").Append(inv.Tanks.Count(t => t.OwnerPartInstanceId is not null))
            .Append('/').Append(inv.Tanks.Count).AppendLine();
        foreach (var g in groups)
        {
            var mix = string.Join("+", g.Thruster.PropellantMix.Select(m => m.Name + ":" + m.MassFraction.ToString("F2")));
            var feed = string.Join(",", g.FeedTankIndices.Select(i => inv.Tanks[i].Definition.Name).Distinct());
            sb.Append("  engines=").Append(g.EnginePartIndices.Count)
                .Append(" thrust=").Append(g.Thruster.ThrustForceNewtons.ToString("F0"))
                .Append(" mdot=").Append(g.Thruster.PropellantMassFlowKgPerSec.ToString("F2"))
                .Append(" mix=").Append(mix)
                .Append(" feedTanks=").Append(g.FeedTankIndices.Count).Append(" (").Append(feed).Append(")")
                .Append(" feedStages=").Append(string.Join(",", g.FeedTankIndices.Select(i => (g.FeedTankIndices as FeedTankSet)?.DropStageOf(i) ?? inv.Tanks[i].Stage).Distinct().OrderByDescending(x => x)))
                .AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>One tank of the primary vessel as the fuel-flow harness reads it (plan 365).</summary>
    public readonly record struct TankLevel(string OwnerPartInstanceId, string PartName, string Resource, double Amount, double MaxAmount, int DropStage);

    /// <summary>
    /// Diagnostic (harness, plan 365): every tank of the primary vessel with its content and the stage at which its part is separated (the flow priority: a higher
    /// stage drains first; -1 is never separated). Empty without a vessel.
    /// </summary>
    public IReadOnlyList<TankLevel> DescribeTankLevels()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return System.Array.Empty<TankLevel>();
        var primary = World.Vessels[PrimaryVesselIndex];
        if (primary.AssemblyParts is not { Count: > 0 } asm || primary.Inventory is not { } inv)
            return System.Array.Empty<TankLevel>();
        var drop = ActiveEngines.ComputeDropStages(asm, _decouplerPartNames);
        var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < asm.Count; i++)
            indexOf[asm[i].PartInstanceId] = i;
        var result = new List<TankLevel>(inv.Tanks.Count);
        foreach (var t in inv.Tanks)
        {
            if (t.OwnerPartInstanceId is not { } owner || !indexOf.TryGetValue(owner, out var idx))
                continue;
            result.Add(new TankLevel(owner, asm[idx].PartName ?? "", t.Definition.Name, t.Amount, t.MaxAmount, drop[idx]));
        }
        return result;
    }

    /// <summary>
    /// Diagnostic (harness, plan 087): one line per vessel - index, kind, whether it is held landed,
    /// the CoM radius above the pad deck and above the terrain contact radius under it, and the
    /// horizontal distance from the pad centre.
    /// </summary>
    public string DescribeVesselRest()
    {
        var sb = new System.Text.StringBuilder();
        var deck = PadBodyFixedPosition.Magnitude;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var entry = World.Vessels[i];
            var body = FindBody(World, entry.Vessel.DominantBodyId);
            var position = entry.Vessel.RelativeState(body.Mu).Position;
            var kind = i == PrimaryVesselIndex ? "primary" : "piece";
            sb.Append('[').Append(i).Append("] ").Append(kind)
                .Append(" landed=").Append(entry.LandedBodyFixed.HasValue ? "yes" : "no");
            if (position.SqrMagnitude == 0 || body.EquatorialRadius is not double R || R <= 0)
            {
                sb.AppendLine(" no position");
                continue;
            }
            var radius = position.Magnitude;
            var bodyFixed = BodyFixedFrame.FromInertial(position, body.RotationAngleAt(entry.Vessel.UniversalTime));
            var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bodyFixed);
            var terrain = SurfaceQuery.ContactRadius(body, ElevationSampler, lat, lon);
            // The vessel's own reach below its CoM (collision spheres, plan 065): resting on a surface means
            // aboveDeck or aboveTerrain equals this. The primary also reports the pad rest's AftClearance.
            var up = position.Normalized;
            var clearance = i == PrimaryVesselIndex
                ? LowestPointBelowComMetres(up)
                : PieceClearance(entry.AssemblyParts, entry.Attitude ?? Quat.Identity, position);
            sb.Append(" aboveDeck=").Append((radius - deck).ToString("F2"))
                .Append(" aboveTerrain=").Append((radius - terrain).ToString("F2"))
                .Append(" clearance=").Append(clearance.ToString("F2"));
            if (i == PrimaryVesselIndex)
                sb.Append(" aftClearance=").Append(AftClearance.ToString("F2"));
            if (PadBodyFixedPosition.SqrMagnitude > 0 && body.Id == PadBodyId)
            {
                var padFixed = PadBodyFixedPosition;
                var angle = System.Math.Acos(System.Math.Clamp(
                    Vec3.Dot(padFixed.Normalized, bodyFixed.Normalized), -1.0, 1.0));
                sb.Append(" padDistance=").Append((padFixed.Magnitude * angle).ToString("F2"));
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>
    /// Diagnostic (harness, plan 095): for each part of vessel <paramref name="vesselIndex"/>, how high above the pad
    /// deck plane its origin, its collision sphere's lowest point and its drag-cube box's lowest point sit, along the
    /// vessel's local up. Tab-separated: id, name, origin, sphere bottom, box bottom (metres). Header line first.
    /// </summary>
    public string DescribePartRestHeights(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "no vessel " + vesselIndex;
        var entry = World.Vessels[vesselIndex];
        var parts = entry.AssemblyParts;
        if (parts is not { Count: > 0 } || _partExtentsByPartName is null)
            return "no parts or extents";
        var body = FindBody(World, entry.Vessel.DominantBodyId);
        var position = entry.Vessel.RelativeState(body.Mu).Position;
        if (vesselIndex == PrimaryVesselIndex && TryPrimaryPhys(out var live, out _))
            position = live.Position;
        if (position.SqrMagnitude == 0)
            return "no position";
        var up = position.Normalized;
        var attitude = vesselIndex == PrimaryVesselIndex ? EffectiveAttitude : entry.Attitude ?? Quat.Identity;
        var comAboveDeck = position.Magnitude - PadBodyFixedPosition.Magnitude;
        var com = CraftAssembly.ComputeCom(parts);
        Vec3 ToUp(Vec3 assemblyOffset) => attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(assemblyOffset));
        var sb = new System.Text.StringBuilder();
        sb.Append("comAboveDeck=").Append(comAboveDeck.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)).AppendLine();
        foreach (var p in parts)
        {
            var origin = comAboveDeck + Vec3.Dot(ToUp(p.LocalPose.Position - com), up);
            double? sphere = null;
            double? box = null;
            if (p.PartName is { } name && Data.Parts.PartExtentKey.TryGet(_partExtentsByPartName, name, p.Variant, p.B9Key, out var cube))
            {
                var extent = new Vec3(cube.Extent.X, cube.Extent.Y, cube.Extent.Z);
                var centreLocal = new Vec3(cube.Centre.X, cube.Centre.Y, cube.Centre.Z);
                sphere = comAboveDeck + Vec3.Dot(ToUp(p.LocalPose.Position + centreLocal - com), up) - extent.Magnitude * 0.5;
                var rot = p.LocalPose.Rotation;
                var centre = Vec3.Dot(ToUp(p.LocalPose.Position + rot.Rotate(centreLocal) - com), up);
                var reach = System.Math.Abs(Vec3.Dot(ToUp(rot.Rotate(Vec3.UnitX)), up)) * extent.X * 0.5
                    + System.Math.Abs(Vec3.Dot(ToUp(rot.Rotate(Vec3.UnitY)), up)) * extent.Y * 0.5
                    + System.Math.Abs(Vec3.Dot(ToUp(rot.Rotate(Vec3.UnitZ)), up)) * extent.Z * 0.5;
                box = comAboveDeck + centre - reach;
            }
            sb.Append(p.PartInstanceId).Append('\t').Append(p.PartName).Append('\t')
                .Append(origin.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)).Append('\t')
                .Append(sphere?.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) ?? "-").Append('\t')
                .Append(box?.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) ?? "-").AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>
    /// Collect feed tank indices for the activated engines (plan 061 §B).
    /// Used by BurnEstimate to compute feed-section capacity.
    /// </summary>
    private HashSet<int>? GetActivatedFeedTankIndices()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
            return null;

        var primary = World.Vessels[PrimaryVesselIndex];
        var asmParts = primary.AssemblyParts;
        var activated = primary.ActivatedPartIds;
        var inventory = primary.Inventory;
        if (asmParts is null || asmParts.Count == 0 || activated is null || activated.Count == 0 || inventory is null)
            return null;

        var groups = ActiveEngines.BuildThrusterGroups(
            asmParts, activated, _partCatalogueByName, _decouplerPartNames, inventory, _resourceDensities,
            primary.ThrustLimits, primary.EngineModes);
        if (groups.Count == 0)
            return null;

        var feedTanks = new HashSet<int>();
        foreach (var g in groups)
            feedTanks.UnionWith(g.FeedTankIndices);
        return feedTanks;
    }

    /// <summary>
    /// Plan 046 Phase A: initialize activated engine ids at spawn.
    /// Fallback: if no engine part has a valid istg (probe core or synthetic test craft with demo.engine),
    /// activate all engines so the craft can fly without pressing Stage.
    /// Otherwise, start with no activated engines — the player must press Stage to ignite.
    /// </summary>
    internal void InitializeActivatedEnginesAtSpawn()
    {
        ResetEngineSpool(0);
        if (World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
            return;

        var primary = World.Vessels[PrimaryVesselIndex];
        var asmParts = primary.AssemblyParts;
        if (asmParts is null || asmParts.Count == 0)
            return;

        if (!ActiveEngines.AnyEngineHasValidStage(asmParts, _partCatalogueByName))
        {
            // Fallback: no engine has a valid istg → activate all engines
            var allEngineIds = ActiveEngines.CollectAllEnginePartIds(asmParts, _partCatalogueByName);
            if (allEngineIds.Count > 0)
            {
                World.SetActivatedPartIds(PrimaryVesselIndex, allEngineIds);
                RecomputeThrusterFromActivated();
            }
        }
        else
        {
            // Normal case: no engines activated until Stage is pressed
            _thruster = null;
        }
    }

    /// <summary>
    /// Build gimbal mounts from assembly parts, catalogue gimbal data, and engine thrust.
    /// Mirrors the pure-function pattern of <see cref="MomentOfInertia.Compute"/> for testability.
    /// Each mount carries its lever arm, cone half-angle, and its share of the vessel's total thrust
    /// (apportioned by part max thrust, then divided across each part's gimbal blocks so twin-nozzle
    /// engines do not double-count). A craft with no gimballed engines yields an empty list.
    /// </summary>
    /// <param name="parts">Vessel assembly parts.</param>
    /// <param name="centreOfMass">Assembly-frame centre of mass, used to compute lever arms.</param>
    /// <param name="gimbalsByPartName">Gimbal specs keyed by part name (from catalogue).</param>
    /// <param name="maxThrustByPartName">Max thrust per engine part name (from catalogue).</param>
    /// <param name="totalThrustNewtons">Total engine thrust to apportion across mounts.</param>
    public static IReadOnlyList<FlightControls.GimbalMount> BuildGimbalMounts(
        IReadOnlyList<CraftAssemblyPart> parts,
        Vec3 centreOfMass,
        IReadOnlyDictionary<string, IReadOnlyList<Data.Parts.GimbalSpec>>? gimbalsByPartName,
        IReadOnlyDictionary<string, double>? maxThrustByPartName,
        double totalThrustNewtons,
        HashSet<string>? activatedPartIds = null)
    {
        if (gimbalsByPartName is not { Count: > 0 })
            return System.Array.Empty<FlightControls.GimbalMount>();

        var mounts = new List<FlightControls.GimbalMount>();

        // First pass: compute total parsed thrust and total gimbal block count.
        var totalParsedThrust = 0.0;
        var totalGimbalBlocks = 0;

        foreach (var part in parts)
        {
            // Phase C: only activated engines get gimbal mounts
            if (activatedPartIds is not null && !activatedPartIds.Contains(part.PartInstanceId))
                continue;
            if (part.PartName is null || !gimbalsByPartName.TryGetValue(part.PartName, out var gimbalSpecs))
                continue;
            if (gimbalSpecs.Count == 0)
                continue;

            totalGimbalBlocks += gimbalSpecs.Count;

            // Look up max thrust from the catalogue if available.
            if (maxThrustByPartName is not null && maxThrustByPartName.TryGetValue(part.PartName, out var thrust))
                totalParsedThrust += thrust;
        }

        if (totalGimbalBlocks == 0)
            return System.Array.Empty<FlightControls.GimbalMount>();

        // Second pass: build mounts with apportioned thrust shares.
        // Each part's share is divided by its block count so twin-nozzle engines don't double-count.
        for (var partIndex = 0; partIndex < parts.Count; partIndex++)
        {
            var part = parts[partIndex];
            // Phase C: only activated engines get gimbal mounts
            if (activatedPartIds is not null && !activatedPartIds.Contains(part.PartInstanceId))
                continue;
            if (part.PartName is null || !gimbalsByPartName.TryGetValue(part.PartName, out var gimbalSpecs))
                continue;

            // Assembly frame -> vessel BODY frame. CraftAssemblyPart.LocalPose is in the assembly
            // (hangar) frame, where the stack runs along +Y; ControlTorque's axes are body frame,
            // where it runs along +Z (CraftAssembly.AssemblyToBodyBasis, +90 degrees about X).
            //
            // Skipping this did not merely misplace an arrow, it deleted an axis of authority: for a
            // centreline engine the assembly arm is (0, -L, 0), and the capacity formulas take
            // sqrt(Y^2+Z^2) for pitch but sqrt(X^2+Z^2) for yaw — so pitch got the full arm and yaw
            // got exactly ZERO. In the body frame the same arm is (0, 0, -L) and both axes get L,
            // which is correct: a gimballed centreline engine steers pitch and yaw alike.
            // GimbalAuthorityTests never caught it because its fixtures construct mounts with
            // body-frame arms directly, bypassing this join.
            var leverArm = CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Position - centreOfMass);

            // Look up max thrust from the catalogue if available.
            var partMaxThrust = 0.0;
            if (maxThrustByPartName is not null && maxThrustByPartName.TryGetValue(part.PartName, out var pt))
                partMaxThrust = pt;

            // Apportion this part's share of the total engine thrust. Both branches yield a PART
            // share, which the per-block division below then splits — hence the apparently
            // redundant `* gimbalSpecs.Count` in the fallback. Without it the fallback divides by
            // the block count twice and a twin-nozzle craft claims half the thrust it has, which is
            // the same double-counting bug as the parsed branch's, mirrored. The invariant both
            // branches must preserve is that the mount shares sum to totalThrustNewtons — that is
            // what keeps gimbal torque consistent with the force actually applied.
            var partThrustShare = totalParsedThrust > 0
                ? totalThrustNewtons * (partMaxThrust / totalParsedThrust)
                : totalThrustNewtons * gimbalSpecs.Count / totalGimbalBlocks;

            // Each gimbal block (nozzle) gets an equal fraction of the part's share.
            var sharePerBlock = partThrustShare / gimbalSpecs.Count;

            foreach (var gimbal in gimbalSpecs)
            {
                var coneRadians = gimbal.GimbalRangeDegrees * System.Math.PI / 180.0 * SteerExperiment.GimbalRangeScale;
                // Plan 2083: the config's gimbalResponseSpeed (degrees per second), when the part says to use it.
                var responseRad = gimbal.UseGimbalResponseSpeed && gimbal.GimbalResponseSpeed is { } speed && speed > 0 ? speed * System.Math.PI / 180.0 : 0.0;
                if (SteerExperiment.GimbalSpeed > 0)
                    responseRad = SteerExperiment.GimbalSpeed * System.Math.PI / 180.0; // plan 2093 (experiment)
                // Plan 2112: a nozzle with different pitch and yaw ranges (gimbalRangeXP... of a mod's pitch-only vectoring jet) carries them; the uniform ones keep the cone alone.
                var perAxis = gimbal.PitchRangeDegrees is not null || gimbal.YawRangeDegrees is not null;
                mounts.Add(new FlightControls.GimbalMount(leverArm, coneRadians, sharePerBlock, responseRad, partIndex,
                    perAxis ? gimbal.PitchDegrees * System.Math.PI / 180.0 * SteerExperiment.GimbalRangeScale : -1.0,
                    perAxis ? gimbal.YawDegrees * System.Math.PI / 180.0 * SteerExperiment.GimbalRangeScale : -1.0));
            }
        }

        return mounts;
    }

    /// <summary>
    /// Private wrapper that calls the public static BuildGimbalMounts with this session's catalogue data.
    /// </summary>
    private IReadOnlyList<FlightControls.GimbalMount> BuildGimbalMountsForVessel(
        IReadOnlyList<CraftAssemblyPart> parts,
        Vec3 centreOfMass,
        double totalThrustNewtons,
        HashSet<string>? liveEngineIds = null)
    {
        // Plan 163: when the step knows which engines can fire, only those carry a gimbal share.
        var activated = liveEngineIds ?? (World.Vessels.Count > PrimaryVesselIndex
            ? World.Vessels[PrimaryVesselIndex].ActivatedPartIds
            : null);
        return BuildGimbalMounts(parts, centreOfMass, _gimbalsByPartName, _maxThrustByPartName, totalThrustNewtons, activated);
    }

    /// <summary>
    /// Build per-vessel wheel list by joining against the catalogue. Called once when the vessel
    /// changes and cached in _wheelParts. Returns an empty list if the catalogue has no wheels.
    /// </summary>
    private IReadOnlyList<CraftAssemblyPart> BuildWheelPartsForVessel(
        IReadOnlyList<CraftAssemblyPart> parts)
    {
        if (_wheelsByPartName is not { Count: > 0 })
            return System.Array.Empty<CraftAssemblyPart>();

        // Plan 072c: legs only provide ground contact when their deploy state is Extended.
        // Wheels (non-legs) always provide contact.
        var entry = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex] : default;
        return SelectWheelParts(parts, _wheelsByPartName, entry.DeployStates, entry.BrokenParts);
    }

    /// <summary>
    /// The wheel, gear and leg parts that give ground contact, as a static rule so a spawn can use it
    /// before any session state exists (plan 088). Retracted or transitioning legs and retractable gear
    /// (plan 072c, <c>ModuleWheelDeployment</c>) give none.
    /// </summary>
    private static List<CraftAssemblyPart> SelectWheelParts(
        IReadOnlyList<CraftAssemblyPart> parts,
        IReadOnlyDictionary<string, Data.Parts.WheelSpec>? wheelsByPartName,
        IReadOnlyDictionary<string, DeployState>? deployStates,
        IReadOnlyDictionary<string, bool>? brokenParts = null)
    {
        var wheels = new List<CraftAssemblyPart>();
        if (wheelsByPartName is not { Count: > 0 })
            return wheels;
        foreach (var part in parts)
        {
            if (part.PartName is null || !wheelsByPartName.TryGetValue(part.PartName, out var spec))
                continue;
            // Plan 430: a broken leg or wheel gives no suspension, contact or drive.
            if (brokenParts is not null && brokenParts.TryGetValue(part.PartInstanceId, out var isBroken) && isBroken)
                continue;

            if (spec.Kind == Data.Parts.WheelKind.Leg || spec.Deployable)
            {
                var deployState = deployStates is not null && deployStates.TryGetValue(part.PartInstanceId, out var d)
                    ? d : CraftDeployStates.LaunchDefault(spec);
                if (!deployState.IsExtended)
                    continue; // Retracted or transitioning — no ground contact
            }

            wheels.Add(part);
        }

        return wheels;
    }

    /// <summary>
    /// Plan 068 Risk 8 consensus: the normalised mean of every wheel part's part-local down in the body
    /// frame, or null when they cancel out (or there are none). Shared by the contact elements and the
    /// runway spawn (plan 088).
    /// </summary>
    private static Vec3? WheelConsensusDown(IReadOnlyList<CraftAssemblyPart> wheelParts, IReadOnlyDictionary<string, Data.Parts.WheelSpec>? specs)
    {
        var consensus = Vec3.Zero;
        foreach (var part in wheelParts)
            consensus += CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Rotation.Rotate(part.Flipped(WheelLocalDown(part, specs)))).Normalized;
        return consensus.SqrMagnitude > 1e-12 ? consensus.Normalized : null;
    }

    /// <summary>
    /// The direction a wheel's suspension acts in the part's own frame: its <c>-Y</c> ([H]), unless the wheel's model says otherwise (a mod's wheel whose collider has its own down, plans 1484 and 1531:
    /// a biplane gear that hangs down the part's <c>-Z</c>).
    /// </summary>
    /// <summary>Plan 1737: one wheel's tyre faces per hull array (the parts of a definition share one), kept for the last axle and radius asked.</summary>
    private sealed class TyreFaceMemo
    {
        public Vec3 Axle;
        public double Radius;
        public (double Min, double Max)? Faces;
        public bool Read;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Data.Geometry.Vec3d[], TyreFaceMemo> TyreFaceMemos = new();

    /// <summary>Plan 1737: the tyre faces of a part's hull along its spin axle (<see cref="Data.Parts.TyreFaces"/>), memoised per hull; null when it has no rim.</summary>
    private static (double Min, double Max)? TyreFaceOf(Data.Geometry.Vec3d[] hull, Vec3 spinLocal, double radiusMetres)
    {
        var memo = TyreFaceMemos.GetOrCreateValue(hull);
        if (memo.Read && (memo.Axle - spinLocal).Magnitude < 1e-12 && System.Math.Abs(memo.Radius - radiusMetres) < 1e-12)
            return memo.Faces;
        var found = Data.Parts.TyreFaces.TryFromHull(hull, (spinLocal.X, spinLocal.Y, spinLocal.Z), radiusMetres, out var min, out var max);
        memo.Axle = spinLocal;
        memo.Radius = radiusMetres;
        memo.Faces = found ? (min, max) : null;
        memo.Read = true;
        return memo.Faces;
    }

    private static Vec3 WheelLocalDown(CraftAssemblyPart part, IReadOnlyDictionary<string, Data.Parts.WheelSpec>? specs) =>
        part.PartName is { } name && specs is not null && specs.TryGetValue(name, out var spec) && spec.SuspensionAxisLocal is { } axis ? new Vec3(axis.X, axis.Y, axis.Z) : -Vec3.UnitY;

    /// <summary>
    /// Plan 088: a wheel consensus more than this far from body -Z (assembly -Y) turns the runway
    /// spawn's craft-up off assembly +Y.
    /// </summary>
    public const double RunwayWheelOverrideDegrees = 30.0;

    /// <summary>
    /// Plan 088: the wheel consensus down, only when it is more than <see cref="RunwayWheelOverrideDegrees"/>
    /// from body -Z; null otherwise, so a craft whose wheels agree with assembly -Y gets exactly the pad
    /// rule (assembly +Y up).
    /// </summary>
    private static Vec3? RunwayCraftDownOverride(
        SimWorld world, IReadOnlyDictionary<string, Data.Parts.WheelSpec>? wheelsByPartName)
    {
        if (world.Vessels.Count == 0 || world.Vessels[0].AssemblyParts is not { Count: > 0 } parts)
            return null;
        var wheelParts = SelectWheelParts(parts, wheelsByPartName, world.Vessels[0].DeployStates, world.Vessels[0].BrokenParts);
        if (wheelParts.Count == 0 || WheelConsensusDown(wheelParts, wheelsByPartName) is not { } down)
            return null;
        var cosLimit = System.Math.Cos(RunwayWheelOverrideDegrees * System.Math.PI / 180.0);
        return Vec3.Dot(down, -Vec3.UnitZ) < cosLimit ? down : null;
    }

    /// <summary>
    /// Plan 088: the radial clearance a runway spawn needs when the wheel override turned the craft off
    /// assembly +Y. <see cref="AftClearance"/> runs along assembly -Y, which is not radial then, so use the
    /// plan 065 collision-sphere clearance along <paramref name="up"/> at the seeded attitude, the measure
    /// the surface hold uses. Falls back to <paramref name="aftClearance"/> with no sphere data.
    /// </summary>
    private static double RunwaySphereClearance(
        SimWorld world,
        Quat attitude,
        Vec3 up,
        IReadOnlyDictionary<string, Data.Parts.DragCube>? partExtentsByPartName,
        double aftClearance)
    {
        if (world.Vessels.Count == 0 || world.Vessels[0].AssemblyParts is not { Count: > 0 } parts)
            return aftClearance;
        var (spheres, _) = VesselCollisionShape.Derive(parts, partExtentsByPartName: partExtentsByPartName);
        return VesselCollisionShape.ClearanceBelowCentre(spheres, attitude, up) ?? aftClearance;
    }

    /// <summary>Plan 611: the gap left under the lowest wheel of a craft stood on its gear at spawn.</summary>
    public const double GearSeatGapMetres = 0.005;

    /// <summary>
    /// Plan 2272: how far a wheel foot may sit under the surface at the spawn placement and still count as clear. Albatross 3 has its feet 0.04 m under
    /// and spawned right; the runway craft that bounced had their feet 0.6 and 0.9 m under. The threshold sits between the two.
    /// </summary>
    public const double GearSeatSinkToleranceMetres = 0.2;

    /// <summary>Plan 611: the largest pitch a spawn will turn a craft by to bring its wheels to the ground together.</summary>
    public const double GearSeatMaxPitchDegrees = 6.0;

    /// <summary>
    /// Plan 611: stands a wheeled craft spawned on a surface (the runway) on its gear, as the original's planes sit: pitched until the two wheels
    /// that carry it touch together, with the lowest wheel a few millimetres above the ground (<paramref name="surfaceBodyFixed"/> is the ground
    /// point plus <see cref="RunwaySpawnClearanceMetres"/>, as <see cref="ResolveRunwayBodyFixedPosition"/> gives it). Dropped level, the lowest wheel
    /// hit alone and its impact swung the craft past the tipping angle (Ravenspear Mk1, Mk3, Thunderbird). Leaves a craft with fewer than two wheels
    /// as the spawn made it. A craft whose wheels do not pair across its centre of mass, or need more than the pitch cap, keeps its spawn placement
    /// unless a wheel foot would be under the surface there; then it is stood level on its deepest wheel (<see cref="GearSeating.Lowest"/>). Plan 2272:
    /// the aft clearance measures a wheel's origin, not its foot, so the spawn left some of those feet under the runway and the craft launched off it
    /// (Satellite Launcher 0.6 m, M2X ESTOC's feet 0.4 m under).
    /// </summary>
    private void SeatOnGear(Vec3 surfaceBodyFixed)
    {
        if (_flight?.ActivePhysics is not { } phys || World.Vessels.Count <= PrimaryVesselIndex
            || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { Count: > 0 } parts || _wheelsByPartName is null)
            return;
        // The elements are built on the side: the session's own contact state is left for its first step.
        var wheelParts = BuildWheelPartsForVessel(parts);
        if (wheelParts.Count < 2)
            return;
        var elements = BuildContactElements(wheelParts, MassOf(parts).Com, phys.Mass, new Dictionary<string, Vec3>(StringComparer.Ordinal), ControlDriveFacing, out _);
        var attitude = EffectiveAttitude;
        var up = phys.Position.Normalized;
        var noseWorld = attitude.Rotate(ControlFrame.Rotate(Vec3.UnitZ));
        var nose = noseWorld - up * Vec3.Dot(noseWorld, up);
        if (nose.SqrMagnitude < 1e-12)
            return;
        nose = nose.Normalized;
        var points = new List<(double Along, double Depth)>(elements.Length);
        foreach (var e in elements)
        {
            if (e.Kind == Data.Parts.WheelKind.Leg)
                continue;
            var contact = attitude.Rotate(e.AnchorVesselFrame + e.AxisVesselFrame * (e.TravelMetres + e.RadiusMetres));
            points.Add((Vec3.Dot(contact, nose), -Vec3.Dot(contact, up)));
        }
        if (points.Count < 2)
            return;
        var surfaceRadius = surfaceBodyFixed.Magnitude - RunwaySpawnClearanceMetres;        var seated = GearSeating.Solve(points, GearSeatMaxPitchDegrees * System.Math.PI / 180.0);
        if (seated is not { } seat)
        {
            // Plan 2272: no pair spans the centre of mass within the cap. The spawn placement stands unless a wheel foot would be under the surface.
            if (!GearSeating.FeetBelowSurface(points, phys.Position.Magnitude, surfaceRadius, GearSeatSinkToleranceMetres) || GearSeating.Lowest(points) is not { } lowest)
                return;
            seat = lowest;
        }

        var body = FindBody(World, World.Vessels[PrimaryVesselIndex].Vessel.DominantBodyId);
        var radius = surfaceBodyFixed.Magnitude - RunwaySpawnClearanceMetres + seat.DepthBelowCentreMetres + GearSeatGapMetres;
        var pitch = Quat.FromAxisAngle(Vec3.Cross(nose, up).Normalized, seat.PitchRadians);
        var placed = CraftSpawn.SurfacePhysicsState(body, UniversalTime, phys.Mass, bodyFixedPosition: surfaceBodyFixed.Normalized * radius);
        _flight = FlightSession.FromPhysics(placed, name: World.Vessels[PrimaryVesselIndex].Vessel.Name);
        SetPrimaryAttitude((pitch * attitude).Normalized);
    }

    /// <summary>
    /// Refresh the wheel/leg element list and the plan 068 classification: a <i>ground-contact
    /// vessel</i> has at least one element; it is <i>drivable</i> when it also has a loaded
    /// Motorized or steerable element. Must be called once per step, ahead of any physics that
    /// depends on it. Resets wheel state when the element count changes.
    /// </summary>
    private void UpdateGroundedAndWheeledClassification()
    {
        IReadOnlyList<CraftAssemblyPart>? parts = null;
        if (World.Vessels.Count > PrimaryVesselIndex)
        {
            var entry = World.Vessels[PrimaryVesselIndex];
            parts = entry.AssemblyParts ?? System.Array.Empty<CraftAssemblyPart>();
        }

        if (parts is null || parts.Count == 0)
        {
            _isDrivable = false;
            _isRover = false;
            _wheelParts = null;
            _wheelStates = null;
            _contactElements = null;
            _contactStates = null;
            _hullPoints = null;
            _hullStates = null;
            return;
        }

        var lapC = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        _wheelParts = BuildWheelPartsForVessel(parts);
        if (_wheelStates is null || _wheelStates.Length != _wheelParts.Count)
            _wheelStates = _wheelParts.Count > 0 ? new Physics.WheelState[_wheelParts.Count] : null;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("cl.wheel-parts", ref lapC);

        RebuildContactElements(parts);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("cl.contact-elements", ref lapC);

        var drivable = false;
        var rover = false;
        if (!IsCrashed && _contactElements is { } elements && _contactStates is { } states && states.Length == elements.Length)
        {
            for (var i = 0; i < elements.Length; i++)
            {
                var steerable = elements[i].Kind == Data.Parts.WheelKind.Motorized || elements[i].SteerRangeRadians > 0;
                if (steerable && states[i].InContact && states[i].LoadNewtons > 0)
                {
                    drivable = true;
                    if (elements[i].Kind == Data.Parts.WheelKind.Motorized)
                    {
                        rover = true;
                        break;
                    }
                }
            }
        }

        _isDrivable = drivable;
        _isRover = rover;
    }

    private void HoldOnSurface(double deltaTime)
    {
        AdvanceRailsWithGround(new HashSet<int> { PrimaryVesselIndex }, deltaTime, RailsMaxStep);
        var utBefore = _flight?.ActivePhysics?.UniversalTime;
        if (_flight?.ActivePhysics is { } parked)
        {
            // Plan 099: carry the parked state with the body. Re-stamping to the world UT keeps the inertial
            // position, which leaves the craft behind the rotating ground (174.7 m/s at the equator, 69 km
            // after 400 s at 50x). Go to body-fixed at the state's own angle, back to inertial at the new one.
            var holdBody = FindBody(World, parked.DominantBodyId);
            if (holdBody.RotationPeriod is > 0 && System.Math.Abs(World.UniversalTime - parked.UniversalTime) > 0)
            {
                var thetaOld = holdBody.RotationAngleAt(parked.UniversalTime);
                var thetaNew = holdBody.RotationAngleAt(World.UniversalTime);
                var posFixed = BodyFixedFrame.FromInertial(parked.Position, thetaOld);
                var velFixed = BodyFixedFrame.FromInertial(parked.Velocity, thetaOld);
                parked = parked with
                {
                    Position = BodyFixedFrame.ToInertial(posFixed, thetaNew),
                    Velocity = BodyFixedFrame.ToInertial(velFixed, thetaNew),
                };
            }

            _flight = FlightSession.FromPhysics(
                parked with { UniversalTime = World.UniversalTime },
                _flight.Policy,
                _flight.Name);
        }

        _holdingOnRails = true;
        try
        {
            ApplySurfaceHold(utBefore);
        }
        finally
        {
            _holdingOnRails = false;
        }

        // Plan 1489: a craft held on the ground through a rails warp turns with the body (the contact path's warp hold carries its attitude body-fixed but never touched the
        // hold), so the hold fell behind by the body's spin (15 degrees in 15 minutes) and assist steered to it at lift-off. A hold-current target is the craft's own attitude here.
        if (IsLanded && !IsCrashed && _holdAttitude is not null && _holdMode == StabilityHoldMode.Current && _attitude is { } landedAttitude)
            _holdAttitude = landedAttitude.Orientation;

        CommitFlightToWorld();
    }

    private void AdvanceRailsCheckingContact(double deltaTime)
    {
        if (_flight is { Mode: FlightMode.Physics })
            DropPhysicsToRails();

        var remaining = deltaTime;
        while (remaining > 0 && !IsLanded && !IsCrashed)
        {
            var dt = remaining;
            if (PrimaryWouldIntersectSurface())
                dt = remaining < 1.0 ? remaining : 1.0;
            var maxStep = dt < RailsMaxStep ? dt : RailsMaxStep;
            if (maxStep <= 0)
                break;
            AdvanceRailsWithGround(null, dt, maxStep);
            remaining -= dt;
            ApplySurfaceHold(previousUniversalTime: null);
        }
    }

    private bool PrimaryWouldIntersectSurface()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return false;
        var vessel = World.Vessels[PrimaryVesselIndex].Vessel;
        var body = FindBody(World, vessel.DominantBodyId);
        if (body.EquatorialRadius is not double R || R <= 0)
            return false;
        var el = vessel.Elements;
        if (el.Eccentricity < 0)
            return false;
        var pe = TwoBody.PeriapsisRadius(el.SemiMajorAxis, el.Eccentricity);
        return pe < R + 1_000;
    }

    /// <summary>
    /// Clamp / land / crash against <see cref="SurfaceQuery.ContactRadius"/>.
    /// The launch pad is a raised deck: while still on it, hold there instead of
    /// the dirt 25 m below. Returns true if the vessel is now landed or crashed.
    /// </summary>
    private bool ApplySurfaceHold(double? previousUniversalTime)
    {
        if (!IsClampHeld)
            _clampHeldAttitudeBodyFixed = null;
        if (IsCrashed)
        {
            ClearPadDeckLatch("crash (surface hold)");
            // The resting surface is kept: a wreck on a roof stays on the roof (plan 062). It is 0
            // for a terrain crash anyway, and the crash paths decide it when they set IsCrashed.
            if (TryPrimaryPhys(out var crashed, out var crashedBody) &&
                TryContactRadius(crashed, crashedBody, out var crashContact, out var crashOnPad))
                PinToRadius(crashed, crashedBody, crashContact + GroundClearance(crashed, crashOnPad),
                    previousUniversalTime);
            return true;
        }

        if (!TryPrimaryPhys(out var phys, out var body))
            return false;

        // Plan 606: a landed craft whose armed grabbing unit rests on the ground latches onto it, and a craft whose unit holds the ground stays exactly
        // where it is (pinned to the ground as it turns), at any throttle, ahead of the wheel and hull contact paths, until the unit is released.
        if (IsLanded && !IsClampHeld)
        {
            TryGrappleSurface(phys, body);
            if (PrimaryHoldsSurface())
            {
                PinToRadius(phys, body, phys.Position.Magnitude, previousUniversalTime);
                return true;
            }
        }

        // Plan 078, decision 2: a craft held by launch clamps is pinned at any throttle, ahead of the wheel path
        // and the throttle branch below. Its engines still run, and their thrust moves nothing.
        if (IsClampHeld && TryContactRadius(phys, body, out var clampSurface, out var clampIsPad))
        {
            HoldClampedPose(phys, body, clampSurface + GroundClearance(phys, clampIsPad), IsOnPadDeck(phys), previousUniversalTime);
            return true;
        }

        // Plan 333: over deep water the sea is water, not a plane at sea level (buoyancy, drag, splashdown impact).
        var lapSh = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        if (TryApplyWater(phys, body, previousUniversalTime))
            return IsCrashed;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sh.water", ref lapSh);

        // Plan 068: a vessel with wheels or legs is supported by its suspension while any element
        // can reach the ground, on terrain and on the pad deck alike.
        var groundContact = TryApplyGroundContact(phys, body, previousUniversalTime, out var contactLanded);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sh.ground-contact", ref lapSh);
        if (groundContact)
        {
            // Plan 167: the contact solver casts its probes from where a point is, so a point that ended a step (or began
            // one) below the terrain finds no ground above it and the craft flies on underground. A craft whose centre
            // of mass is buried falls through to the rigid impact / pin below, which lands, crashes or puts it back.
            if (!TryPrimaryPhys(out var buriedPhys, out var buriedBody) || !IsBuriedBelowTerrain(buriedPhys, buriedBody))
                return contactLanded || IsCrashed;
            if (IsCrashed)
                return true;
            phys = buriedPhys;
            body = buriedBody;
        }

        if (!TryContactRadius(phys, body, out var surface, out var contactIsPad))
            return false;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sh.contact-radius", ref lapSh);

        // Plan 065: everything below compares and pins the CENTRE OF MASS, so the surface radius is
        // raised by how far the craft reaches below its CoM. Touchdown is then the moment the lowest
        // part arrives, not the CoM, and a landed craft rests on its lowest part instead of buried by
        // it. The pad deck needs none - its contact radius is already the CoM rest radius
        // (PadRestBodyFixedPosition). The wheeled path is handed the bare surface; it applies its own
        // ride height.
        var clearance = GroundClearance(phys, contactIsPad);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("sh.ground-clearance", ref lapSh);
        var contact = surface + clearance;

        var radius = phys.Position.Magnitude;
        var onPadDeck = IsOnPadDeck(phys);

        // Throttle must be allowed to leave a deck, but a powered descent that
        // has already crossed contact is still a land / crash — otherwise the
        // vessel tunnels through the body while the engine is open.
        if ((_controls.Throttle > 0 || HoverEngineActive()) && radius >= contact) // plan 1464: a hover hold lifts off like a throttle
        {
            // One expression for both cases: on the pad, `contact` IS the deck plane (see
            // TryContactRadius), so this is the pad's old
            // `PadBodyFixedPosition + AftClearance + 0.5` without the fourth copy of that sum.
            // Note the deliberate absence of a pin here — a real lift-off has to accumulate
            // altitude across frames, and clamping it every frame would ground every craft.
            // A throttle too weak to lift the craft sinks back below `contact`, drops out of this
            // branch, and is held by the landed branch below.
            var leaveRadius = contact + PadDeckHoldToleranceMetres;
            if (radius > leaveRadius)
            {
                IsLanded = false;
                // Airborne: whatever it comes down on has to be decided again at touchdown.
                ClearPadDeckLatch("lift-off");
                _restingSurfaceRadiusMetres = 0;
                _groundClearanceMetres = null;
            }
            return IsLanded;
        }

        // Plan 115: a landed craft is pinned AT the contact radius, so one far above it has lost its surface (the
        // roof or ledge under it ended). Pinning it would teleport it down; it falls instead, and lands through
        // the normal touchdown and impact path.
        if (IsLanded && radius > contact + LandedDetachMetres)
        {
            ReleaseLanded("surface lost beneath");
            return false;
        }

        if (IsLanded)
        {
            if (onPadDeck)
                PinToPad(phys, body, previousUniversalTime);
            else
                PinToRadius(phys, body, contact, previousUniversalTime);
            return true;
        }

        if (radius > contact)
            return false;

        // Per-part crash tolerance (plan 062): if we have part data, use the cascade.
        if (HasPartDataForImpact())
        {
            var localUp = phys.Position.Magnitude > 1e-9 ? phys.Position.Normalized : Vec3.UnitY;
            var spheres = GetVesselCollisionSpheres();
            var angularVel = AngularVelocity;
            var surfaceVel = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod);
            var srfRelVel = phys.Velocity - surfaceVel;
            var impactResult = ResolveImpactCascade(spheres, srfRelVel, angularVel, localUp,
                ImpactFrame.Inertial);
            if (ApplyImpactResult(impactResult, phys, body, previousUniversalTime,
                contactIsPad ? PadBodyFixedPosition.Magnitude : surface, contact))
                return true;
            // Nothing broke: still record the touchdown speed, so a landing can be read back.
            NoteTouchdownSpeed(impactResult.MaxClosingSpeed);
            // Verdict was None — fall through to the speed-threshold path below.
        }

        var vRel = SurfaceRelativeSpeed(phys, body);
        if (vRel <= LandSpeedThresholdMetresPerSecond)
        {
            IsLanded = true;
            // Touchdown is the one moment the vessel's body-fixed position is fresh (it is still
            // being integrated), so it is where geometry gets to decide what it landed on: the
            // deck if it came down over the pad, the dirt otherwise.
            _standingOnPadDeck = SpawnedOnPad && IsInPadFootprint(phys);
            if (!_standingOnPadDeck) NotePadLatchCleared("touchdown off the deck");
            if (_standingOnPadDeck)
                PinToPad(phys, body, previousUniversalTime);
            else
                PinToRadius(phys, body, contact, previousUniversalTime);
        }
        else
        {
            IsCrashed = true;
            IsLanded = false;
            ClearPadDeckLatch("crash (surface contact)");
            _restingSurfaceRadiusMetres = 0;
            PinToRadius(phys, body, contact, previousUniversalTime);
        }

        return true;
    }

    /// <summary>Plan 167: how far (m) the centre of mass may sit below the terrain before the craft counts as buried.</summary>
    public const double BuriedBelowTerrainMetres = 2.0;

    /// <summary>
    /// Plan 167: true when the centre of mass is more than <see cref="BuriedBelowTerrainMetres"/> below the terrain
    /// (the elevation surface only: a recorded roof or the pad deck is not tunnelling). The lowest part is at or below
    /// the CoM, so no legitimate contact puts the CoM this far under the ground.
    /// </summary>
    private bool IsBuriedBelowTerrain(PhysicsState phys, BodyRecord body)
    {
        if (body.EquatorialRadius is not double R || R <= 0)
            return false;
        var bodyFixed = BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime));
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bodyFixed);
        var terrain = SurfaceQuery.ContactRadius(body, ElevationSampler, lat, lon);
        return phys.Position.Magnitude < terrain - BuriedBelowTerrainMetres;
    }

    /// <summary>How far above its contact radius a landed craft may be before it counts as having lost its surface (m).</summary>
    public const double LandedDetachMetres = 2.0;

    private void ReleaseLanded(string reason)
    {
        IsLanded = false;
        ClearPadDeckLatch(reason);
        _restingSurfaceRadiusMetres = 0;
        _groundClearanceMetres = null;
        _contactSettled = null;
    }

    public bool TryPrimaryPhys(out PhysicsState phys, out BodyRecord body)
    {
        if (_flight is { Mode: FlightMode.Physics, ActivePhysics: { } live })
        {
            phys = live;
            body = FindBody(World, live.DominantBodyId);
            return true;
        }

        if (World.Vessels.Count <= PrimaryVesselIndex)
        {
            phys = default;
            body = default;
            return false;
        }

        var vessel = World.Vessels[PrimaryVesselIndex].Vessel;
        body = FindBody(World, vessel.DominantBodyId);
        var rel = vessel.RelativeState(body.Mu);
        var mass = PrimaryInventory?.TotalMassKg ?? 1.0;
        phys = new PhysicsState(body.Id, rel.Position, rel.Velocity, vessel.UniversalTime, mass);
        return true;
    }

    private bool TryContactRadius(PhysicsState phys, BodyRecord body, out double contactMetres) =>
        TryContactRadius(phys, body, out contactMetres, out _);

    /// <param name="isPadDeck">
    /// True when the pad deck is what holds the craft up. Its radius is already the CoM rest radius
    /// (<see cref="PadRestBodyFixedPosition"/>), unlike terrain and facility surfaces (plan 065).
    /// </param>
    private bool TryContactRadius(PhysicsState phys, BodyRecord body, out double contactMetres, out bool isPadDeck)
    {
        contactMetres = 0;
        isPadDeck = false;
        if (body.EquatorialRadius is not double R || R <= 0)
            return false;
        var bodyFixed = BodyFixedFrame.FromInertial(
            phys.Position, body.RotationAngleAt(phys.UniversalTime));
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bodyFixed);
        contactMetres = SurfaceQuery.ContactRadius(body, ElevationSampler, lat, lon);

        // One rule for every raised surface (plan 042b Block 1): the ground under this craft is the
        // highest of the terrain and whatever solid thing it is standing on. The pad used to be the
        // only such thing and was special-cased here; it is now the first instance of the general
        // case, and a facility roof is the second.
        var resting = RestingSurfaceRadius(phys, body, out var restingIsPad);
        if (resting > contactMetres)
        {
            contactMetres = resting;
            isPadDeck = restingIsPad;
        }

        return true;
    }

    /// <summary>
    /// Body-fixed radius of the raised surface holding the vessel up, or 0 when the terrain is what
    /// holds it (plan 042b Block 1). Two sources, and the greater wins:
    ///
    /// <list type="bullet">
    /// <item><b>The launch pad deck</b>, resolved live — see <see cref="_restingSurfaceRadiusMetres"/>
    /// for why it is not recorded. The latch is checked first because it is the reliable half: a craft
    /// already standing on the deck is over the pad by definition, however stale its body-fixed
    /// position has got. The geometric test is what picks the deck up for a craft that is still
    /// flying — climbing off it, or descending back onto it.</item>
    /// <item><b>A recorded facility surface</b> — a roof the craft touched down on.</item>
    /// </list>
    /// </summary>
    /// <summary>
    /// The body-fixed radius the surface hold would currently hold the primary vessel at — terrain,
    /// or whatever raised surface it is standing on (plan 042b). A diagnostic read of
    /// <see cref="TryContactRadius"/>; returns false when there is no primary vessel or the body has
    /// no radius.
    /// </summary>
    public bool TryGetPrimaryContactRadius(out double contactMetres)
    {
        contactMetres = 0;
        return TryPrimaryPhys(out var phys, out var body)
            && TryContactRadius(phys, body, out contactMetres);
    }

    /// <summary>
    /// The recorded facility resting surface radius, or 0 when none. Diagnostic read of
    /// <see cref="_restingSurfaceRadiusMetres"/> (plan 042b).
    /// </summary>
    public double RestingFacilitySurfaceRadiusMetres => _restingSurfaceRadiusMetres;

    private double RestingSurfaceRadius(PhysicsState phys, BodyRecord body, out bool isPadDeck)
    {
        var radius = _restingSurfaceRadiusMetres > 0 ? _restingSurfaceRadiusMetres : 0.0;
        isPadDeck = false;

        // Plan 220: paving is solid but sits above the drawn terrain. A current probe report is the truth (highest hit,
        // or none = grass); with no current report inside a levelled site the paving is assumed at the levelled plane.
        var paving = ResolvePavingRadius(
            SiteReportCurrent(), HighestCurrentSiteHitRadius(), InsideLevelledSite(phys, body),
            () => LevelledRadiusAt(phys, body));
        if (paving > radius)
            radius = paving;

        // Plan 115: a roof the wheels stand on is ground for the range gate, impact check and altitude readouts.
        if (TryCurrentRoofPlane(out var roof) && roof.PointBodyFixed.Magnitude > radius)
            radius = roof.PointBodyFixed.Magnitude;

        if (SpawnedOnPad && (_standingOnPadDeck || IsInPadFootprint(phys)))
        {
            var deck = PadRestBodyFixedPosition.Magnitude;
            if (deck > radius)
            {
                radius = deck;
                isPadDeck = true;
            }
        }

        return radius;
    }

    /// <summary>
    /// Plan 220 rule for the paving under a craft: with a current site report the highest hit radius (0 when every entry is
    /// null: grass, the drawn terrain stands); with no current report inside a levelled site the levelled plane's radius;
    /// else 0. <paramref name="levelledRadius"/> is only evaluated when needed.
    /// </summary>
    public static double ResolvePavingRadius(bool reportCurrent, double highestHitRadius, bool insideLevelledSite,
        Func<double> levelledRadius)
    {
        if (reportCurrent)
            return highestHitRadius;
        return insideLevelledSite ? levelledRadius() : 0.0;
    }

    /// <summary>Plan 220: a wheel or hull probe report is present and not aged out.</summary>
    private bool SiteReportCurrent() =>
        (_siteSurfaceHits is not null && UniversalTime - _siteSurfaceHitsUt <= SiteSurfaceHitMaxAgeSeconds)
        || CurrentHullSurfaceHits() is not null;

    /// <summary>Plan 220: highest body-fixed radius among the current wheel and hull hits (ground and roof); 0 when none.</summary>
    private double HighestCurrentSiteHitRadius()
    {
        var best = 0.0;
        if (_siteSurfaceHits is { } wheel && UniversalTime - _siteSurfaceHitsUt <= SiteSurfaceHitMaxAgeSeconds)
            foreach (var h in wheel)
                if (h is { } hit && hit.PointBodyFixed.Magnitude > best)
                    best = hit.PointBodyFixed.Magnitude;
        if (CurrentHullSurfaceHits() is { } hull)
            foreach (var h in hull)
                if (h is { } hit && hit.PointBodyFixed.Magnitude > best)
                    best = hit.PointBodyFixed.Magnitude;
        return best;
    }

    private (double Lat, double Lon) ElevationLatLon(PhysicsState phys, BodyRecord body)
    {
        var bodyFixed = BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime));
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bodyFixed);
        return (lat, lon);
    }

    /// <summary>Plan 220: the craft is inside a levelled site (<c>SiteInfluence &gt; 0</c>).</summary>
    private bool InsideLevelledSite(PhysicsState phys, BodyRecord body)
    {
        if (ElevationSampler is null)
            return false;
        var (lat, lon) = ElevationLatLon(phys, body);
        return ElevationSampler.SiteInfluence(body.Id, lat, lon) > 0;
    }

    private double LevelledRadiusAt(PhysicsState phys, BodyRecord body)
    {
        if (ElevationSampler is null)
            return 0.0;
        var (lat, lon) = ElevationLatLon(phys, body);
        return SurfaceQuery.GroundRadius(body, ElevationSampler, lat, lon);
    }

    /// <summary>
    /// How far the primary vessel reaches below its centre of mass along local up (plan 065, boxes since
    /// plan 095): the lowest part box, rotated by <see cref="EffectiveAttitude"/> exactly as the impact
    /// cascade rotates its spheres. Launch clamps are left out. With no part extents it falls back to the
    /// collision-sphere clearance, then to <see cref="AftClearance"/>, and to 0 when that is 0 too - the
    /// pre-065 origin-at-contact behaviour.
    /// </summary>
    public double LowestPointBelowComMetres(Vec3 localUp)
    {
        var parts = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].AssemblyParts : null;
        return VesselCollisionShape.BoxClearanceBelowCentre(
                   parts, _partExtentsByPartName, EffectiveAttitude, localUp, _launchClampPartNames, parts is { Count: > 0 } ? MassOf(parts).Com : null)
               ?? VesselCollisionShape.ClearanceBelowCentre(GetVesselCollisionSpheres(), EffectiveAttitude, localUp)
               ?? System.Math.Max(0.0, AftClearance);
    }

    /// <summary>
    /// The clearance the surface hold adds to the surface radius (plan 065). 0 on the pad deck, whose
    /// contact radius already includes it. Airborne it is re-measured every step; once landed or
    /// crashed the value from touchdown is held, so turning the craft on the ground does not make it
    /// bob. A cascade that removes parts clears the cache.
    /// </summary>
    private double GroundClearance(PhysicsState phys, bool onPadDeck)
    {
        if (onPadDeck)
            return 0.0;
        if ((IsLanded || IsCrashed) && _groundClearanceMetres is double held)
            return held;
        var up = phys.Position.SqrMagnitude > 0 ? phys.Position.Normalized : Vec3.UnitY;
        var clearance = LowestPointBelowComMetres(up);
        _groundClearanceMetres = clearance;
        return clearance;
    }

    /// <summary>Clearance held since touchdown; null while airborne. See <see cref="GroundClearance"/>.</summary>
    private double? _groundClearanceMetres;

    private static double SurfaceRelativeSpeed(PhysicsState phys, BodyRecord body)
    {
        var surface = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod);
        return (phys.Velocity - surface).Magnitude;
    }

    private void PinToPad(PhysicsState phys, BodyRecord body, double? previousUniversalTime)
    {
        var thetaNow = body.RotationAngleAt(phys.UniversalTime);
        var padNow = BodyFixedFrame.ToInertial(PadBodyFixedPosition, thetaNow);
        if (padNow.SqrMagnitude == 0)
            return;
        CarryAttitude(body, thetaNow, previousUniversalTime);
        // Re-pinning to the raw pad point would undo the CoM-anchored spawn placement every time the vessel is
        // judged resting, so pin to the pad rest radius (plan 095: the deck plus the lowest part box), along the
        // pad's direction at this UT.
        var onPad = padNow.Normalized * PadRestBodyFixedPosition.Magnitude;
        var resting = phys with
        {
            Position = onPad,
            Velocity = BodyFixedFrame.SurfaceVelocity(onPad, body.RotationPeriod),
            UniversalTime = phys.UniversalTime,
        };
        // Preserve rotational state across the rebuild: FromPhysics defaults Attitude to null, and
        // dropping it here would deactivate attitude dynamics on every landed frame.
        _flight = FlightSession
            .FromPhysics(resting, _flight?.Policy, _flight?.Name ?? phys.DominantBodyId.ToString())
            .WithAttitude(_attitude ?? _flight?.Attitude);
    }

    private void PinToRadius(PhysicsState phys, BodyRecord body, double contact, double? previousUniversalTime)
    {
        if (phys.Position.SqrMagnitude == 0 || contact <= 0)
            return;
        var thetaNow = body.RotationAngleAt(phys.UniversalTime);
        CarryAttitude(body, thetaNow, previousUniversalTime);

        // `contact` is the radius the CENTRE OF MASS rests at, not the surface: callers add the
        // craft's ground clearance (plan 065, GroundClearance). Before 065 they passed the bare
        // surface and a landed craft sat buried by its own lower extent.
        var pos = phys.Position.Normalized * contact;
        var name = _flight?.Name;
        if (name is null && World.Vessels.Count > PrimaryVesselIndex)
            name = World.Vessels[PrimaryVesselIndex].Vessel.Name;
        var pinned = phys with
        {
            Position = pos,
            Velocity = BodyFixedFrame.SurfaceVelocity(pos, body.RotationPeriod),
        };
        // Preserve rotational state across the rebuild — see PinToPad.
        _flight = FlightSession.FromPhysics(pinned, _flight?.Policy, name).WithAttitude(_attitude ?? _flight?.Attitude);
    }

    // ── Ground contact (plan 068) ────────────────────────────────────────────────────────

    /// <summary>
    /// Dwell (seconds) on both landed transitions of a ground-contact vessel: loaded this long to
    /// count as landed, unloaded this long to count as lifted off. Stops a bouncing craft flipping
    /// between the two every frame (plan 068 Risk 5).
    /// </summary>
    public const double ContactLandedDwellSeconds = 0.25;

    /// <summary>
    /// Closing speed (m/s) above which an element hitting the end of its travel is treated as an
    /// impact and handed to the plan 062 cascade. [H] Below it the stop absorbs the touchdown.
    /// </summary>
    public const double BottomOutImpactToleranceMetresPerSecond = 3.0;

    /// <summary>
    /// [H] Plan 068 Risk 8: a part-local "down" more than this far from the consensus of all the
    /// vessel's element axes (their normalised mean) is replaced by the consensus (radial mounts
    /// angled out).
    /// <para><b>Correction (Editor acceptance, 2026-10-03).</b> The plan compared against the
    /// vessel's own down at build time. That trusts the spawn attitude, which need not stand the
    /// craft on its wheels: the runway spawn lays SPH craft down plane-fashion (intended, confirmed
    /// by the owner 2026-10-03), so all four wheels of the stock Prospector Rover were "corrected"
    /// to point sideways, though their part-local down was right, and the rover rolled over on
    /// placement. The consensus does not depend on the attitude at all.</para>
    /// </summary>
    public const double SuspensionAxisFallbackDegrees = 60.0;

    /// <summary>
    /// A recorded facility surface counts as a roof (no wheel contact) only when it is this far
    /// above the terrain under the craft.
    /// </summary>
    public const double RoofAboveGroundMetres = 0.5;

    /// <summary>Contact elements for the active vessel, parallel to <see cref="_wheelParts"/>.</summary>
    private ContactElement[]? _contactElements;

    /// <summary>Per-element contact state, carried between steps (friction anchors), parallel to <see cref="_contactElements"/>.</summary>
    private ContactElementState[]? _contactStates;

    /// <summary>
    /// Plan 105: the craft hull points (extreme box corners of every part that is not a wheel, leg or launch clamp),
    /// vessel body frame relative to the CoM. Null when the craft has no wheel or leg part, or no part extents.
    /// </summary>
    private Vec3[]? _hullPoints;

    /// <summary>Per-hull-point contact state (friction anchors), parallel to <see cref="_hullPoints"/>.</summary>
    private ContactElementState[]? _hullStates;

    /// <summary>The assembly the hull points were built from (reference and count), so they are rebuilt when parts change.</summary>
    private IReadOnlyList<CraftAssemblyPart>? _hullBuiltFrom;
    private int _hullBuiltCount = -1;

    /// <summary>
    /// Plan 1742: the tyre body of each wheel (its rim points, <see cref="Data.Parts.TyreFaces.RimPoints"/>) appended to <see cref="_hullPoints"/>, and the
    /// wheel's <c>PartInstanceId</c> per hull point (null for the craft's own hull). A broken wheel keeps its tyre body; a wheel with no suspension (retracted)
    /// has none. The references behind the broken and deployed flags decide when the hull is rebuilt.
    /// </summary>
    private string?[]? _hullPointWheelIds;
    private HashSet<string>? _hullBrokenWheelIds;
    private object? _hullBrokenRef;
    private object? _hullDeployRef;
    private int[]? _hullOwners;
    private string?[]? _hullOwnersIds;
    private string[]? _hullOwnersElementIds;

    /// <summary>Plan 474: the corners behind <see cref="_hullPoints"/>, kept so a list of the same lineage updates them instead of building them again.</summary>
    private SupportPointCache? _hullCache;

    /// <summary>
    /// Plan 105: a hull point hitting the ground faster than this (m/s) runs the plan 062 impact cascade. Below it
    /// the hull rests, slides or settles without breaking anything.
    /// </summary>
    public const double HullImpactCheckSpeedMetresPerSecond = 1.0;

    /// <summary>
    /// Plan 729 [H]: a wheeled craft whose contact step takes more than this (m/s^2, about 6 g) off its speed into the ground runs the plan 062 cascade, as a hull hit does.
    /// Free fall changes that speed by 10 m/s^2, a gear landing at 10 m/s spends about 50 m/s^2 over its travel, a dive onto the gear thousands.
    /// </summary>
    public const double WheelStrikeDecelerationMetresPerSecondSquared = 60.0;

    /// <summary>Number of hull points of the active vessel (plan 105); 0 without a hull.</summary>
    public int HullPointCount => _hullPoints?.Length ?? 0;

    /// <summary>Hull points carrying load at the end of the last contact step (plan 105).</summary>
    public int HullPointsInContact => _contactSummary.HullContactCount;

    /// <summary>Summary of the last contact step.</summary>
    private ContactSummary _contactSummary;

    /// <summary>Count of elements whose part-local axis was replaced by the vessel's down (Risk 8).</summary>
    private int _contactAxisFallbacks;

    private double _contactLoadedSeconds;
    private double _contactUnloadedSeconds;

    /// <summary>Last settled body-fixed CoM position and attitude, for the warp hold.</summary>
    private (Vec3 PositionBodyFixed, Quat AttitudeBodyFixed)? _contactSettled;

    /// <summary>State at the start of the step in progress, so the contact path can re-run the step.</summary>
    private (PhysicsState Phys, AttitudeState Attitude)? _preStep;

    /// <summary>True while <see cref="HoldOnSurface"/> is calling the surface hold (time warp on rails).</summary>
    private bool _holdingOnRails;

    /// <summary>The active vessel has at least one wheel or leg element (plan 068 §E).</summary>
    public bool IsGroundContactVessel => HasContactPath;

    /// <summary>
    /// The contact path applies (plan 105): the craft has a wheel or leg element, or it has a wheel or leg part
    /// (deployed or not) and a hull that carries it alone.
    /// </summary>
    private bool HasContactPath => _contactElements is { } e && (e.Length > 0 || _hullPoints is { Length: > 0 });

    /// <summary>
    /// A ground-contact vessel with a loaded Motorized or steerable element. Only this
    /// reinterprets W/S/A/D as throttle and steer and selects the Rover view (plan 068 §E).
    /// </summary>
    public bool IsDrivable => _isDrivable;

    private bool _isDrivable;

    /// <summary>
    /// True only while a loaded wheel element is Motorized (a rover). The control law takes this, not
    /// <see cref="_isDrivable"/>: on a rover pitch and yaw mean wheel throttle and steering (plan 039c), but a plane on
    /// free, steerable gear keeps attitude control while its nose gear still steers from yaw (plan 091 review).
    /// </summary>
    private bool _isRover;

    /// <summary>True while a loaded Motorized wheel is in contact: pitch and yaw then drive the wheels, not attitude.</summary>
    public bool IsRover => _isRover;

    /// <summary>Per-element contact readout for the overlay and harness; empty when there are no elements.</summary>
    public IReadOnlyList<ContactReadout> ContactReadouts
    {
        get
        {
            if (_contactElements is not { } elements || _contactStates is not { } states || states.Length != elements.Length)
                return Array.Empty<ContactReadout>();
            var list = new ContactReadout[elements.Length];
            for (var i = 0; i < elements.Length; i++)
            {
                var e = elements[i];
                var s = states[i];
                list[i] = new ContactReadout(e.PartId, e.Kind, s.InContact, s.CompressionMetres, e.TravelMetres,
                    s.LoadNewtons, s.SlipSpeedMetresPerSecond, s.NormalGroundFrame, s.BottomedOut, e.AxisVesselFrame,
                    e.AnchorVesselFrame, e.RadiusMetres, s.InContact ? SurfaceSourceOf(i) : "none", e.ForwardVesselFrame);
            }
            return list;
        }
    }

    /// <summary>Wall time of the last <see cref="GroundContactDynamics.Step"/> call, ms (plan 068 performance row).</summary>
    public double LastContactSolveMilliseconds { get; private set; }

    /// <summary>Summary of the last contact step: loaded count, bottom-out and its closing speed.</summary>
    public ContactSummary LastContactSummary => _contactSummary;

    /// <summary>
    /// Why the last surface hold did or did not take the contact path (diagnostic, plan 068).
    /// </summary>
    public string LastContactDecision => _contactDecision;

    private string _contactDecision = "none";

    /// <summary>Whether the last step's decision was the wheel and leg contact path (<see cref="Decide"/>).</summary>
    private bool _contactHandledLastStep;

    /// <summary>
    /// Plan 544: the wheels and legs carried the craft on the last step (the contact path ran with a loaded element). A facility surface the support
    /// cast finds under the body (a footing, a ledge beside the wheels) is then not a roof the craft rests on: it does not hand the craft to the
    /// rigid hold, which would drop the gear through the ground the wheels were standing on.
    /// </summary>
    private bool WheelsCarryTheCraft => _contactHandledLastStep && _contactSummary.LoadedContactCount > 0;

    private bool Decide(bool handled, string reason)
    {
        _contactDecision = (handled ? "contact path: " : "legacy hold: ") + reason;
        _contactHandledLastStep = handled;
        return handled;
    }

    /// <summary>Elements whose suspension axis fell back to the vessel's down (plan 068 Risk 8).</summary>
    public int ContactAxisFallbackCount => _contactAxisFallbacks;

    /// <summary>
    /// Set the primary vessel's attitude (vessel → inertial) with no spin. For harness placement
    /// and tests that stand a craft on the ground (plan 068); also clears contact state.
    /// </summary>
    public void SetPrimaryAttitude(Quat attitude)
    {
        var state = new AttitudeState(attitude.Normalized, Vec3.Zero);
        _attitude = state;
        _controls = _controls with { Attitude = state.Orientation };
        _flight = _flight?.WithAttitude(state);
        // The hold stability assist kept belongs to the old attitude; left in place it turns the
        // craft straight back (plan 070: a capsule placed retrograde was swung 87 degrees off in 10 s).
        _holdAttitude = null;
        ResetContactState();
    }

    /// <summary>Forget friction anchors, dwell timers, the settled pose and the cached suspension axes.</summary>
    private void ResetContactState()
    {
        _contactStates = _contactElements is { } e ? new ContactElementState[e.Length] : null;
        _hullStates = _hullPoints is { } h ? new ContactElementState[h.Length] : null;
        _contactLoadedSeconds = 0;
        _contactUnloadedSeconds = 0;
        _contactSettled = null;
        _contactSummary = default;
        _contactAxes.Clear();
    }

    /// <summary>
    /// Suspension axis per part instance, decided once (including the Risk 8 fallback) so the axis
    /// never chases the vessel's attitude from step to step.
    /// </summary>
    private readonly Dictionary<string, Vec3> _contactAxes = new(StringComparer.Ordinal);

    private void CapturePreStep()
    {
        _preStep = _flight?.ActivePhysics is { } phys
            ? (phys, _attitude ?? new AttitudeState(_controls.Attitude, Vec3.Zero))
            : null;
    }

    /// <summary>
    /// Build (or refresh) the contact elements for the active vessel from its wheel parts. Anchors
    /// and axes are geometry; the damper depends on the vessel's mass, so this runs every step.
    /// </summary>
    private void RebuildContactElements(IReadOnlyList<CraftAssemblyPart> assemblyParts)
    {
        // Plan 105/106: every craft with part extents has a hull, and a hull puts it on the contact path: it carries
        // the craft alone when no element is deployed, or when the craft has no wheel or leg part at all (zero elements).
        var lapH2 = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        RefreshHullPoints(assemblyParts);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("cl.hull-points", ref lapH2);

        if (_wheelParts is not { Count: > 0 } wheelParts)
        {
            if (_contactElements is not { Length: 0 })
            {
                _contactElements = Array.Empty<ContactElement>();
                _contactStates = Array.Empty<ContactElementState>();
            }
            _contactAxisFallbacks = 0;
            return;
        }

        var com = MassOf(assemblyParts).Com;
        var mass = _flight?.ActivePhysics?.Mass is double m && m > 0 ? m : PrimaryInventory?.TotalMassKg ?? 1.0;

        var elements = BuildContactElements(wheelParts, com, mass, _contactAxes, ControlDriveFacing, out var fallbacks);

        var noseBody = WheelSteerAxis(PrimaryVesselIndex); // plan 1732: the ahead/behind axis, not always the control nose
        // Plan 228: the sign resolves against the wheelbase midpoint of every non-leg wheel, which does not move as fuel burns.
        var feet = new List<double>(elements.Length);
        foreach (var el in elements)
            if (el.Kind != Data.Parts.WheelKind.Leg)
                feet.Add(Vec3.Dot(el.AnchorVesselFrame, noseBody));
        var steerReference = WheelSteering.Reference(feet);
        var steerVessel = World.Vessels[PrimaryVesselIndex];
        for (var i = 0; i < elements.Length; i++)
        {
            var wheelSpec = _wheelsByPartName![wheelParts[i].PartName];
            var wheelId = wheelParts[i].PartInstanceId;
            elements[i] = elements[i] with
            {
                SteerSign = WheelSteering.Resolve(
                    WheelSteering.Flag(steerVessel.WheelSteerEnabled, wheelId, WheelSteering.DefaultEnabled(Vec3.Dot(elements[i].AnchorVesselFrame, noseBody), steerReference)),
                    WheelSteering.Flag(steerVessel.WheelSteerInvert, wheelId, false),
                    Vec3.Dot(elements[i].AnchorVesselFrame, noseBody),
                    WheelSteering.Flag(steerVessel.WheelSteerAutoAdjust, wheelId, wheelSpec.AutoSteeringAdjust), steerReference),
            };
        }

        if (_contactElements is null || _contactElements.Length != elements.Length || _contactStates is null)
            _contactStates = new ContactElementState[elements.Length];
        _contactElements = elements;
        _contactAxisFallbacks = fallbacks;
    }

    /// <summary>
    /// The contact elements of <paramref name="wheelParts"/> (anchors, axes, rolling directions) for a craft of <paramref name="mass"/> kg with its centre of mass at
    /// <paramref name="com"/> (assembly frame). Shared by the controlled vessel and a craft left behind that keeps its wheel physics (plan 607);
    /// <paramref name="axes"/> holds each part's suspension axis, decided once.
    /// </summary>
    private ContactElement[] BuildContactElements(IReadOnlyList<CraftAssemblyPart> wheelParts, Vec3 com, double mass, Dictionary<string, Vec3> axes, Vec3? facing, out int fallbacks)
    {
        var share = mass / wheelParts.Count;

        // Risk 8 consensus: the normalised mean of every element's part-local down.
        var consensusDown = WheelConsensusDown(wheelParts, _wheelsByPartName);

        var elements = new ContactElement[wheelParts.Count];
        fallbacks = 0;
        var cosLimit = System.Math.Cos(SuspensionAxisFallbackDegrees * System.Math.PI / 180.0);
        for (var i = 0; i < wheelParts.Count; i++)
        {
            var part = wheelParts[i];
            var spec = _wheelsByPartName![part.PartName];
            var origin = CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Position - com);
            if (!axes.TryGetValue(part.PartInstanceId, out var axis))
            {
                // [H] the suspension runs along the part's own local down.
                axis = CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Rotation.Rotate(part.Flipped(WheelLocalDown(part, _wheelsByPartName)))).Normalized;
                if (consensusDown is { } down && Vec3.Dot(axis, down) < cosLimit)
                    axis = down.Normalized;
                axes[part.PartInstanceId] = axis;
            }

            var partDown = CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Rotation.Rotate(part.Flipped(WheelLocalDown(part, _wheelsByPartName)))).Normalized;
            if ((axis - partDown).Magnitude > 1e-9)
                fallbacks++;

            // [H] The part origin is not where the wheel or foot is: a stock leg's foot is its far
            // end, ~2.3 m from the origin on the large leg. The drag cube's box is the part's
            // measured extent, so its farthest point along the axis is taken as the foot at full
            // extension, and the travel runs back up the axis from there. Without it the large
            // lander's feet ended 0.8 m above its own engine bells (plan 068 Editor acceptance).
            var anchor = origin;
            if (_partExtentsByPartName is { } cubes && Data.Parts.PartExtentKey.TryGet(cubes, part.PartName, part.Variant, part.B9Key, out var cube))
            {
                var localAxis = part.Flipped(part.LocalPose.Rotation.Inverse.Rotate(CraftAssembly.BodyToAssemblyPosition(axis))); // plan 638: the box centre is in the part's own (flipped) axes
                var support = localAxis.X * cube.Centre.X + localAxis.Y * cube.Centre.Y + localAxis.Z * cube.Centre.Z
                    + 0.5 * (System.Math.Abs(localAxis.X * cube.Extent.X) + System.Math.Abs(localAxis.Y * cube.Extent.Y)
                             + System.Math.Abs(localAxis.Z * cube.Extent.Z));
                var radius = spec.RadiusMetres > 0 ? spec.RadiusMetres : 0.1;
                anchor = origin + axis * (support - spec.SuspensionDistanceMetres - radius);
            }

            // Plan 1738: a controlling part with a horizontal facing sets the way the wheel rolls (W), projected off the axis.
            // [H] Otherwise the old rule: wheels roll towards the vessel's nose (body +Z), projected off the axis; a wheel
            // whose axis is along the nose rolls along body -Y instead.
            var forward = DriveFacing.HorizontalAlong(facing, axis) ?? Vec3.UnitZ - axis * Vec3.Dot(Vec3.UnitZ, axis);
            if (forward.SqrMagnitude < 0.01)
                forward = -Vec3.UnitY - axis * Vec3.Dot(-Vec3.UnitY, axis);

            // Plan 1737: the tyre's faces along its spin axle (the part's X, or Z when it spins about Z: PartPoseRules). The width is the tyre's own,
            // read from the rim points of the part's support hull (Data.Parts.TyreFaces), not the drag box, which is the whole part. A part with no
            // readable model has no width (zero faces): its single cast is the whole contact, as before.
            var spinLocal = spec.SpinAboutZ ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
            var axle = Vec3.Cross(axis, forward).Normalized;
            var lateralMin = 0.0;
            var lateralMax = 0.0;
            if (_partHullPoints is { } hulls && Data.Parts.PartExtentKey.TryGet(hulls, part.PartName, part.Variant, part.B9Key, out var tyreHull)
                && TyreFaceOf(tyreHull, spinLocal, spec.RadiusMetres) is { } faces)
            {
                // The map from the part's frame to the body frame is a rotation and a mirror (both orthogonal), so the faces along the mapped axle are the
                // faces along the local one: they are read in the part's frame and the axle is mapped once.
                axle = CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Rotation.Rotate(part.Flipped(spinLocal))).Normalized;
                lateralMin = faces.Min;
                lateralMax = faces.Max;
            }
            elements[i] = ContactElement.FromSpec(part.PartInstanceId, spec, anchor, axis, forward, share) with
            {
                TyreAxleVesselFrame = lateralMax > lateralMin ? axle : Vec3.Zero,
                TyreLateralMinMetres = lateralMin,
                TyreLateralMaxMetres = lateralMax,
            };
        }

        return elements;
    }

    /// <summary>
    /// Plan 105: (re)build the hull points when the assembly changed. The hull is every part that is not a wheel,
    /// leg or launch clamp (by name, deployed or not: a retracted leg is not part of the hull either), as the
    /// extreme corners of the part boxes (<see cref="VesselCollisionShape.SupportPoints"/>), vessel body frame
    /// relative to the CoM. Without part extents there is no box to build, so no hull.
    /// </summary>
    private void RefreshHullPoints(IReadOnlyList<CraftAssemblyPart> assemblyParts)
    {
        // Plan 1742: a break or a deploy changes which wheels carry a tyre body, so the hull is rebuilt when those references change.
        var vesselBroken = World.Vessels.Count > 0 ? (object?)World.Vessels[PrimaryVesselIndex].BrokenParts : null;
        var vesselDeploy = World.Vessels.Count > 0 ? (object?)World.Vessels[PrimaryVesselIndex].DeployStates : null;
        if (ReferenceEquals(_hullBuiltFrom, assemblyParts) && _hullBuiltCount == assemblyParts.Count && _hullStates is not null
            && ReferenceEquals(_hullBrokenRef, vesselBroken) && ReferenceEquals(_hullDeployRef, vesselDeploy))
            return;
        _hullBuiltFrom = assemblyParts;
        _hullBuiltCount = assemblyParts.Count;

        Vec3[]? points = null;
        if (_partExtentsByPartName is { Count: > 0 })
        {
            // Plan 474: the corners and each block's best corner per direction are kept; a list of the same lineage (a burn changed the masses, a servo moved a few parts) measures only the blocks of the parts that moved,
            // and the centre of mass is taken off when the points are read, so a mass change costs 26 reads of the block bests.
            var cache = _hullCache;
            if (cache is not null && cache.Source.Count == assemblyParts.Count
                && ReferenceEquals(PartListLineage.RootOf(cache.Source), PartListLineage.RootOf(assemblyParts)))
            {
                if (!ReferenceEquals(cache.Source, assemblyParts))
                    cache.Update(assemblyParts, PoseChangedIndices(cache.Source, assemblyParts));
            }
            else
            {
                var excluded = new HashSet<string>(StringComparer.Ordinal);
                if (_launchClampPartNames is not null)
                    excluded.UnionWith(_launchClampPartNames);
                foreach (var part in assemblyParts)
                    if (part.PartName is not null && _wheelsByPartName is not null && _wheelsByPartName.ContainsKey(part.PartName))
                        excluded.Add(part.PartName);
                // Plan 618: a stage press or a decoupling leaves most parts where they were, so what the old cache measured of them is taken over (the mesh points of a part are hundreds of corners).
                cache = _hullCache = new SupportPointCache(assemblyParts, _partExtentsByPartName, excluded, _partHullPoints, cache);
            }
            var list = cache.Points(MassOf(assemblyParts).Com);
            if (list.Count > 0)
                points = list.ToArray();
        }
        else
        {
            _hullCache = null;
        }

        AddTyreBodyPoints(assemblyParts, ref points);
        _hullPoints = points;
        _hullStates = points is null ? null : new ContactElementState[points.Length];
    }

    /// <summary>
    /// Plan 1742: appends the tyre body of every wheel that is broken or has its suspension out (not retracted), as its rim points, body frame relative to
    /// the CoM. A wheel's tyre is cast by its suspension only while upright; a rolled or broken wheel has no other solid body (the wheels are left out of
    /// the craft's own hull), so its tyre rests on these points (<see cref="GroundContactDynamics.Step"/>, <c>hullOwners</c>).
    /// </summary>
    private void AddTyreBodyPoints(IReadOnlyList<CraftAssemblyPart> assemblyParts, ref Vec3[]? points)
    {
        _hullPointWheelIds = null;
        _hullBrokenWheelIds = null;
        _hullOwners = null;
        _hullBrokenRef = null;
        _hullDeployRef = null;
        if (World.Vessels.Count == 0)
            return;
        var entry = World.Vessels[PrimaryVesselIndex];
        _hullBrokenRef = entry.BrokenParts;
        _hullDeployRef = entry.DeployStates;
        _hullPointWheelIds = TyreBodyPoints(entry, assemblyParts, MassOf(assemblyParts).Com, ref points, out _hullBrokenWheelIds);
    }

    /// <summary>
    /// Plan 1742: the tyre bodies of <paramref name="entry"/>'s wheels (<see cref="AddTyreBodyPoints"/>, and a left craft's hull with the same rule): the rim points of
    /// every wheel that is broken or whose suspension is out, appended to <paramref name="points"/> (body frame relative to <paramref name="com"/>). Returns the
    /// wheel's part id for each point of the merged array, or null when no wheel adds a body (<paramref name="points"/> is then unchanged). <paramref name="broken"/>
    /// is the set of broken wheels' part ids when a body was added.
    /// </summary>
    private string?[]? TyreBodyPoints(WorldVessel entry, IReadOnlyList<CraftAssemblyPart> assemblyParts, Vec3 com, ref Vec3[]? points, out HashSet<string>? broken)
    {
        broken = null;
        if (_wheelsByPartName is not { Count: > 0 } || _partHullPoints is not { Count: > 0 })
            return null;
        var brokenIds = new HashSet<string>(StringComparer.Ordinal);
        if (entry.BrokenParts is { } flags)
            foreach (var kv in flags)
                if (kv.Value)
                    brokenIds.Add(kv.Key);
        var selected = new HashSet<string>(
            SelectWheelParts(assemblyParts, _wheelsByPartName, entry.DeployStates, entry.BrokenParts).Select(p => p.PartInstanceId), StringComparer.Ordinal);
        var extra = new List<Vec3>();
        var extraIds = new List<string>();
        foreach (var part in assemblyParts)
        {
            if (part.PartName is null || !_wheelsByPartName.TryGetValue(part.PartName, out var spec) || spec.Kind == Data.Parts.WheelKind.Leg)
                continue;
            var isBroken = brokenIds.Contains(part.PartInstanceId);
            if (!isBroken && !selected.Contains(part.PartInstanceId))
                continue;
            if (!SupportPointCache.TryHullOf(_partHullPoints, part, out var hull))
                continue;
            var spinLocal = spec.SpinAboutZ ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
            var rim = Data.Parts.TyreFaces.RimPoints(hull, (spinLocal.X, spinLocal.Y, spinLocal.Z), spec.RadiusMetres > 0 ? spec.RadiusMetres : 0.1);
            var rot = part.LocalPose.Rotation;
            foreach (var h in rim)
            {
                var assembly = part.LocalPose.Position + rot.Rotate(part.Flipped(new Vec3(h.X, h.Y, h.Z)));
                extra.Add(CraftAssembly.AssemblyToBodyPosition(assembly - com));
                extraIds.Add(part.PartInstanceId);
            }
        }
        if (extra.Count == 0)
            return null;
        var main = points ?? Array.Empty<Vec3>();
        var merged = new Vec3[main.Length + extra.Count];
        main.CopyTo(merged, 0);
        extra.CopyTo(merged, main.Length);
        var ids = new string?[merged.Length];
        for (var k = 0; k < extraIds.Count; k++)
            ids[main.Length + k] = extraIds[k];
        broken = brokenIds;
        points = merged;
        return ids;
    }

    /// <summary>
    /// Plan 1742: per hull point, the contact element that owns it: its wheel's index among <paramref name="elements"/> (-1 for a broken wheel's tyre, which is
    /// always on, and for a wheel that has no element), -2 for the craft's own hull (a null id).
    /// </summary>
    private static int[] WheelOwners(string?[] ids, HashSet<string>? broken, IReadOnlyList<ContactElement> elements)
    {
        var owners = new int[ids.Length];
        for (var j = 0; j < owners.Length; j++)
        {
            var id = ids[j];
            if (id is null)
                owners[j] = -2;
            else if (broken is not null && broken.Contains(id))
                owners[j] = -1;
            else
            {
                owners[j] = -1;
                for (var e = 0; e < elements.Count; e++)
                    if (elements[e].PartId == id)
                    {
                        owners[j] = e;
                        break;
                    }
            }
        }
        return owners;
    }

    /// <summary>
    /// Plan 1742: per hull point, the element that owns it (its wheel's index among the contact elements; -1 for a broken wheel's tyre, which is always on;
    /// -2 for the craft's own hull). Cached until the hull or the elements change.
    /// </summary>
    private int[]? HullOwners()
    {
        var ids = _hullPointWheelIds;
        var points = _hullPoints;
        if (ids is null || points is null || ids.Length != points.Length)
            return null;
        // The element array is replaced on every refresh of the wheel setup, so it is not the key: the owners depend on the hull's ids and on which
        // elements (by part) are there, in order. Compared by part id, with no allocation.
        var elements = _contactElements ?? Array.Empty<ContactElement>();
        if (_hullOwners is { } cached && ReferenceEquals(_hullOwnersIds, ids) && SameElementPartIds(elements))
            return cached;
        var owners = WheelOwners(ids, _hullBrokenWheelIds, elements);
        _hullOwners = owners;
        _hullOwnersIds = ids;
        _hullOwnersElementIds = new string[elements.Length];
        for (var e = 0; e < elements.Length; e++)
            _hullOwnersElementIds[e] = elements[e].PartId;
        return owners;
    }

    /// <summary>Plan 1742: whether <paramref name="elements"/> has the part ids the owners were built from (same count, same order).</summary>
    private bool SameElementPartIds(ContactElement[] elements)
    {
        var keys = _hullOwnersElementIds;
        if (keys is null || keys.Length != elements.Length)
            return false;
        for (var e = 0; e < keys.Length; e++)
            if (!string.Equals(keys[e], elements[e].PartId, StringComparison.Ordinal))
                return false;
        return true;
    }

    /// <summary>
    /// Plan 1809: whether hull point <paramref name="index"/> can carry load this step, for the surface report that the facility probe makes
    /// (<see cref="HullPointsVesselFrame"/>). A tyre body is read by the contact step only while its wheel is tilted (or broken, or has no contact
    /// element): an upright wheel's tyre has weight 0 (<c>GroundContactDynamics.TyreBodyWeights</c>), so a surface under it is not reported. Any
    /// other point is always true. <paramref name="bodyFixedUp"/> is the craft's up in the body-fixed frame; <paramref name="vesselToBodyFixed"/> its attitude.
    /// </summary>
    public bool TyreBodyHullPointMayTouch(int index, Vec3 bodyFixedUp, Quat vesselToBodyFixed)
    {
        if (_hullPointWheelIds is not { } ids || index < 0 || index >= ids.Length || ids[index] is not { } id)
            return true;
        if (_hullBrokenWheelIds is { } broken && broken.Contains(id))
            return true;
        if (_contactElements is not { } elements)
            return true;
        for (var e = 0; e < elements.Length; e++)
            if (elements[e].PartId == id)
            {
                var axisGround = vesselToBodyFixed.Rotate(elements[e].AxisVesselFrame);
                return Vec3.Dot(axisGround, -bodyFixedUp) < GroundContactDynamics.TyreBodyTiltCos;
            }
        return true;
    }

    /// <summary>
    /// Plan 1742 (harness and tests): the tyre-body points of the active vessel, vessel frame relative to the CoM, with the wheel each belongs to.
    /// </summary>
    public IReadOnlyList<(string WheelId, Vec3 Point)> TyreBodyPointsVesselFrame
    {
        get
        {
            var list = new List<(string WheelId, Vec3 Point)>();
            if (_hullPoints is not { } points || _hullPointWheelIds is not { } ids || ids.Length != points.Length)
                return list;
            for (var j = 0; j < points.Length; j++)
                if (ids[j] is { } id)
                    list.Add((id, points[j]));
            return list;
        }
    }

    /// <summary>
    /// The plan 068 ground path: re-run the step from its pre-step state through
    /// <see cref="GroundContactDynamics"/>, carrying every non-contact acceleration and torque the
    /// ordinary integrator produced. Returns false when this vessel is not handled here (no
    /// elements, out of probe range, a roof, no step to re-run), so the caller falls back to the
    /// legacy hold.
    /// </summary>
    private bool TryApplyGroundContact(PhysicsState phys, BodyRecord body, double? previousUniversalTime, out bool landedOrCrashed)
    {
        landedOrCrashed = false;
        if (!HasContactPath || _contactElements is not { } elements || _contactStates is not { } states)
            return Decide(false, "no elements");
        var thetaNow = body.RotationAngleAt(phys.UniversalTime);

        // Facility roofs have no wheel contact (plan 068 Risk 7): the rigid spheres hold the craft
        // there. Only a surface ABOVE the ground the probe sees is a roof. Measured in the Editor:
        // the runway's own collider is recorded as a facility surface 2.6 m below the terrain under
        // the rover, and treating every recorded surface as a roof handed a driving rover back to
        // the legacy pin.
        if (_restingSurfaceRadiusMetres > 0 && body.EquatorialRadius is > 0)
        {
            var (rLat, rLon, _) = BodyFixedFrame.ToElevationSpherical(BodyFixedFrame.FromInertial(phys.Position, thetaNow));
            var ground = SurfaceQuery.ContactRadius(body, ElevationSampler, rLat, rLon);
            // The pad deck is not a roof: the contact path probes it itself. A craft held by the
            // legacy pin on the deck (legs retracted, plan 072c) records the deck as its resting
            // surface, and without this its legs never took the load back once extended.
            var isPadDeck = SpawnedOnPad && body.Id == PadBodyId && IsInPadFootprint(phys)
                && _restingSurfaceRadiusMetres <= PadBodyFixedPosition.Magnitude + RoofAboveGroundMetres;
            // Plan 115: a wheel or leg standing on a reported roof takes the wheel path; the rigid rest is for
            // craft with no wheel on it.
            // Plan 149: nor does a hull point standing on a roof (a craft balanced on a ledge can tip).
            if (!isPadDeck && _restingSurfaceRadiusMetres > ground + RoofAboveGroundMetres && !IsStandingOnRoofPlane
                && HullRoofHitCount == 0 && !WheelsCarryTheCraft)
                return Decide(false, "on a roof");
        }

        if (_holdingOnRails)
        {
            if (!IsLanded || _contactSettled is not { } settled)
                return Decide(false, "warp hold: not landed or not settled");
            // Warp: pin at the last settled pose, not at the plan 065 clearance.
            var held = BodyFixedFrame.ToInertial(settled.PositionBodyFixed, thetaNow);
            var heldAttitude = (Quat.FromAxisAngle(Vec3.UnitZ, thetaNow) * settled.AttitudeBodyFixed).Normalized;
            WriteContactResult(phys with { Position = held, Velocity = BodyFixedFrame.SurfaceVelocity(held, body.RotationPeriod) },
                new AttitudeState(heldAttitude, Vec3.Zero));
            landedOrCrashed = true;
            return Decide(true, "warp hold at the settled pose");
        }

        if (previousUniversalTime is not double ut0 || _preStep is not { } pre
            || System.Math.Abs(pre.Phys.UniversalTime - ut0) > 1e-9 || pre.Phys.DominantBodyId != phys.DominantBodyId)
            return Decide(false, "no pre-step state for this step");
        var dt = phys.UniversalTime - ut0;
        if (dt <= 0)
            return Decide(false, "zero step");

        var theta0 = body.RotationAngleAt(ut0);
        var preBodyFixed = BodyFixedFrame.FromInertial(pre.Phys.Position, theta0);

        // Probe range: the vessel is handled here only while some element could reach the ground.
        var reach = 0.0;
        foreach (var e in elements)
            reach = System.Math.Max(reach, e.AnchorVesselFrame.Magnitude + e.TravelMetres + e.RadiusMetres);
        if (_hullPoints is { } hullForReach)
            foreach (var hp in hullForReach)
                reach = System.Math.Max(reach, hp.Magnitude);
        if (!TryContactRadius(pre.Phys, body, out var surfaceUnder))
            return Decide(false, "no contact radius");
        if (preBodyFixed.Magnitude - surfaceUnder > reach + 1.0)
        {
            // Out of reach: airborne. A lift-off already cleared IsLanded through the dwell below; a craft whose
            // surface vanished from under it (the roof it stood on ended, plan 115) never reaches that dwell, so
            // it is un-landed here, or the legacy hold below would pin it to the terrain far beneath.
            _contactLoadedSeconds = 0;
            if (IsLanded)
                ReleaseLanded("out of probe range");
            CoastWheelSpin(dt);
            return Decide(false, "out of probe range");
        }

        // Ground frame = body-fixed (rotating). Non-contact acceleration from what the ordinary
        // integrator did this step, plus the centrifugal term of the rotating frame (Coriolis is
        // neglected at ground speeds).
        var aInertial = (phys.Velocity - pre.Phys.Velocity) / dt;
        var gravityBodyFixed = BodyFixedFrame.FromInertial(aInertial, theta0);
        if (body.RotationPeriod is double period && period > 0)
        {
            var spin = 2.0 * System.Math.PI / period;
            gravityBodyFixed += new Vec3(preBodyFixed.X, preBodyFixed.Y, 0) * (spin * spin);
        }

        var lapGc = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        var assemblyParts = World.Vessels[PrimaryVesselIndex].AssemblyParts ?? Array.Empty<CraftAssemblyPart>();
        var (centreOfMass, momentOfInertia) = MassOf(assemblyParts);
        if (momentOfInertia <= 0)
            momentOfInertia = 1.0;
        var mass = phys.Mass > 0 ? phys.Mass : 1.0;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("gc.inertia", ref lapGc);

        // Non-contact torque from what the integrator did to the spin rate this step.
        var post = _attitude ?? pre.Attitude;
        var externalTorque = (post.AngularVelocity - pre.Attitude.AngularVelocity) / dt * momentOfInertia;

        var preVelocityBodyFixed = BodyFixedFrame.FromInertial(
            pre.Phys.Velocity - BodyFixedFrame.SurfaceVelocity(pre.Phys.Position, body.RotationPeriod), theta0);
        var preAttitudeBodyFixed = (Quat.FromAxisAngle(Vec3.UnitZ, -theta0) * pre.Attitude.Orientation).Normalized;
        var state = new GroundContactState(preBodyFixed, preVelocityBodyFixed, preAttitudeBodyFixed, pre.Attitude.AngularVelocity);

        // Empty pool: no drive torque (plan 076, owner 2026-10-07); steering and brakes need no power.
        // Plan 333: the throttle is an accelerator for powered wheels too, added to W/S.
        var driveThrottle = IsOutOfPower ? 0.0 : System.Math.Clamp(_controls.PitchRate + _controls.Throttle, -1.0, 1.0);
        var command = _isDrivable
            ? new DriveCommand(driveThrottle, System.Math.Clamp(_controls.YawRate + _controls.WheelSteer, -1.0, 1.0), _controls.Brake > 0.5, WheelBrakeParts(), !AntiLockBrakes)
            : new DriveCommand(0, 0, _controls.Brake > 0.5, WheelBrakeParts(), !AntiLockBrakes);

        var solveStart = System.Diagnostics.Stopwatch.GetTimestamp();
        var baseProbe = ContactProbe(body);
        var siteProbes = SiteSurfaceProbes(elements.Length, baseProbe,
            SitePatchRadiusMetres(state.Velocity.Magnitude, UniversalTime - _siteSurfaceHitsUt, dt));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("gc.probes", ref lapGc);
        // Plan 1799: a mod's wheel collider runs on its live radius, travel, spring, damper and torques (the mod's own numbers), not the stock spec.
        var externalWheels = ExternalWheelDrives();
        var stepElements = elements;
        if (externalWheels is { } wheels)
        {
            stepElements = WithExternalWheels(elements, wheels.Drives, driveThrottle, out var externalBrake);
            if (externalBrake)
                command = command with { Brake = true };
        }
        var (next, summary) = GroundContactDynamics.Step(
            state, mass, momentOfInertia, gravityBodyFixed, stepElements, states, baseProbe, command, dt, externalTorque, siteProbes,
            _hullPoints, _hullStates, HullProbe(baseProbe, reach), HullSurfaceProbes(baseProbe),
            preBodyFixed.SqrMagnitude > 0 ? body.Mu / preBodyFixed.SqrMagnitude : 0.0, _hullPlaneCache, HullOwners());
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("gc.solve", ref lapGc);
        _lastContactProbes = (state, body);
        LastContactSolveMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - solveStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _contactSummary = summary;

        // Wheel animation state from the real compression (plan 068 §E).
        UpdateWheelStatesFromContacts(next, dt, command);
        if (externalWheels is { } reported)
            ReportExternalWheels(reported.Key, reported.Drives, stepElements, states, next);
        // Plan 430: a leg or wheel carrying more than its tolerance breaks; it stops being an element from the next step.
        CheckWheelBreakage(dt);

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("gc.wheel-states", ref lapGc);
        var position = BodyFixedFrame.ToInertial(next.Position, thetaNow);
        var velocity = BodyFixedFrame.ToInertial(next.Velocity, thetaNow) + BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
        var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, thetaNow) * next.Attitude).Normalized;
        var resolved = phys with { Position = position, Velocity = velocity };
        WriteContactResult(resolved, new AttitudeState(attitude, next.AngularVelocity));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("gc.write-result", ref lapGc);

        // A hull point hitting the ground faster than HullImpactCheckSpeedMetresPerSecond (plan 105; this replaced
        // the old check that the rigid parts were below the surface, which read the solver push-out as an impact),
        // or a hard bottom-out: the plan 062 cascade decides what breaks, measured with the velocity the craft
        // arrived with.
        if (TryContactRadius(resolved, body, out var surfaceNow))
        {
            var up = position.Normalized;
            var rigidClearance = RigidClearanceBelowCom(attitude, up);
            var rigidTouch = summary.PeakHullClosingSpeed > HullImpactCheckSpeedMetresPerSecond;
            var hardBottom = summary.AnyBottomedOut && summary.PeakBottomOutClosingSpeed > BottomOutImpactToleranceMetresPerSecond;
            // Plan 729: a wheel or leg that takes a craft arriving faster than the bottom-out tolerance runs the cascade too. The suspension alone absorbed a
            // 130 m/s dive onto the gear with nothing broken: the springs are stiff enough to stop any speed in one step and never report bottoming out.
            // Below every part's tolerance the cascade finds nothing, so an ordinary or hard landing on gear is unchanged.
            var wheelStrike = false;
            if (preBodyFixed.SqrMagnitude > 0 && next.Position.SqrMagnitude > 0)
            {
                var closingBefore = -Vec3.Dot(preVelocityBodyFixed, preBodyFixed.Normalized);
                var closingAfter = -Vec3.Dot(next.Velocity, next.Position.Normalized);
                wheelStrike = closingBefore > BottomOutImpactToleranceMetresPerSecond
                    && (closingBefore - closingAfter) / dt > WheelStrikeDecelerationMetresPerSecondSquared;
            }
            if ((rigidTouch || hardBottom || wheelStrike) && HasPartDataForImpact())
            {
                var impact = ResolveImpactCascade(GetVesselCollisionSpheres(),
                    pre.Phys.Velocity - BodyFixedFrame.SurfaceVelocity(pre.Phys.Position, body.RotationPeriod),
                    AngularVelocity, up, ImpactFrame.Inertial);
                if (wheelStrike && impact.Verdict == ImpactVerdict.None)
                {
                    // Plan 729: nothing broke with the rate the contact step left the craft with (a 130 m/s dive onto the gear spun it at hundreds of m/s at the wheels, away
                    // from the ground): judge it with the turning rate the craft arrived with.
                    impact = ResolveImpactCascade(GetVesselCollisionSpheres(),
                        pre.Phys.Velocity - BodyFixedFrame.SurfaceVelocity(pre.Phys.Position, body.RotationPeriod),
                        pre.Attitude.AngularVelocity, up, ImpactFrame.Inertial);
                }
                NoteTouchdownSpeed(impact.MaxClosingSpeed);
                // The pieces leave with the state the craft arrived with (the contact step's own result is the rebound of a suspension, not what a part carries on with).
                if (ApplyImpactResult(impact, resolved, body, previousUniversalTime, surfaceNow, surfaceNow + (rigidClearance ?? 0), (pre.Phys, pre.Attitude)))
                {
                    landedOrCrashed = true;
                    return Decide(true, "impact cascade");
                }
            }
        }

        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("gc.impact-check", ref lapGc);
        // Touchdown and lift-off with a dwell on both transitions (plan 068 §E).
        if (summary.LoadedContactCount + summary.HullContactCount > 0)
        {
            _contactLoadedSeconds += dt;
            _contactUnloadedSeconds = 0;
            if (!IsLanded && _contactLoadedSeconds >= ContactLandedDwellSeconds
                && SurfaceRelativeSpeed(resolved, body) <= LandSpeedThresholdMetresPerSecond)
            {
                IsLanded = true;
                _standingOnPadDeck = SpawnedOnPad && IsInPadFootprint(resolved);
                if (!_standingOnPadDeck) NotePadLatchCleared("landing off the deck");
            }
        }
        else
        {
            _contactUnloadedSeconds += dt;
            _contactLoadedSeconds = 0;
            if (IsLanded && _contactUnloadedSeconds >= ContactLandedDwellSeconds)
            {
                IsLanded = false;
                ClearPadDeckLatch("left the ground");
                _groundClearanceMetres = null;
            }
        }

        if (IsLanded)
            _contactSettled = (next.Position, next.Attitude);
        landedOrCrashed = IsLanded;
        return Decide(true, "contact step");
    }

    // ---- Site surfaces under each element (plan 069) ------------------------------------------

    /// <summary>
    /// How long a reported site hit stays usable (s of sim time). The presentation layer reports once
    /// per frame; a frame can run more than one step, and a hit must survive those, but a craft whose
    /// probe has stopped reporting (map view) falls back to the terrain within a few frames.
    /// </summary>
    public const double SiteSurfaceHitMaxAgeSeconds = 0.25;

    /// <summary>
    /// How far from the reported point a site hit is extended as a plane (m). Covers a frame or two of
    /// travel at driving speed (25 m/s x 0.04 s = 1 m) without carrying a wheel off the slab's edge.
    /// </summary>
    public const double SiteSurfacePatchRadiusMetres = 2.0;

    /// <summary>
    /// How far below the terrain a reported site surface may lie and still be the one a wheel rides
    /// (m). Measured along the runway: its top is 0.03 to 0.05 m under the terrain heightfield on
    /// every frame of a full-length drive (plan 069 Outcome). Deeper than this, the slab is buried. Plan 220: paving now
    /// stands ~1 m ABOVE the drawn terrain, so its hit is the nearer one and wins outright; the tolerance only matters for
    /// a surface below the terrain, and is unchanged.
    /// </summary>
    public const double SiteSurfaceBelowTerrainToleranceMetres = 0.15;

    /// <summary>
    /// How far from the reported point a site hit is extended as a plane for a craft moving at
    /// <paramref name="speedMetresPerSecond"/> (plan 289): <see cref="SiteSurfacePatchRadiusMetres"/> plus the distance
    /// the craft covers over the hit's age and the step about to be taken. A fixed 2 m patch is the right size at driving
    /// speed and far too small on a take-off roll: past about 50 m/s the craft is out of the patch before the next
    /// report, the paving is dropped and every wheel reports <c>terrain</c> on a strip that is still under it.
    /// </summary>
    public static double SitePatchRadiusMetres(double speedMetresPerSecond, double hitAgeSeconds, double stepSeconds) =>
        SiteSurfacePatchRadiusMetres + System.Math.Max(0.0, speedMetresPerSecond) * (System.Math.Max(0.0, hitAgeSeconds) + System.Math.Max(0.0, stepSeconds));

    private ContactSurfaceHit?[]? _siteSurfaceHits;
    private double _siteSurfaceHitsUt;
    private (GroundContactState State, BodyRecord Body)? _lastContactProbes;

    /// <summary>
    /// Report the site surface found under each contact element (plan 069), indexed as
    /// <see cref="ContactReadouts"/>. A null entry is "measured, nothing there" and clears that element's
    /// previous hit. Not calling this at all ("probe not running": headless, map view, geometry not
    /// built) leaves plan 068 behaviour: the hits age out after <see cref="SiteSurfaceHitMaxAgeSeconds"/>.
    /// </summary>
    public void ReportContactSurfaceHits(IReadOnlyList<ContactSurfaceHit?> hits)
    {
        Guard.ThrowIfNull(hits);
        var copy = new ContactSurfaceHit?[hits.Count];
        for (var i = 0; i < copy.Length; i++)
            copy[i] = hits[i];
        _siteSurfaceHits = copy;
        _siteSurfaceHitsUt = UniversalTime;
    }

    // ---- Building roofs as ground (plan 115) --------------------------------------------------

    private ContactSurfaceHit? _roofPlane;
    private double _roofPlaneUt;

    /// <summary>
    /// Report the roof a wheel or leg stands on (plan 115): the hit a wheel's ray found on a facility collider that
    /// is not ground-tagged (a building). While it is current (<see cref="SiteSurfaceHitMaxAgeSeconds"/>, as the
    /// site hits) it is ground: the facility rigid rest yields to the wheel path, hull points get it as a preferred
    /// bounded plane, and wheels with no per-element hit of their own use it. A null report is "measured, no wheel
    /// on a roof" and clears it; never calling this leaves a report to age out.
    /// </summary>
    public void ReportRoofPlane(ContactSurfaceHit? plane)
    {
        _roofPlane = plane;
        _roofPlaneUt = UniversalTime;
    }

    // ---- Hull points finding buildings themselves (plan 149) ----------------------------------

    private ContactSurfaceHit?[]? _hullSurfaceHits;
    private double _hullSurfaceHitsUt;

    /// <summary>The craft hull points, vessel frame relative to the CoM (plan 149), for the presentation probe; empty without a hull.</summary>
    public IReadOnlyList<Vec3> HullPointsVesselFrame => (IReadOnlyList<Vec3>?)_hullPoints ?? Array.Empty<Vec3>();

    /// <summary>
    /// Plan 149: report the surface found straight below each hull point (indexed as
    /// <see cref="HullPointsVesselFrame"/>); an entry with <see cref="ContactSurfaceHit.IsRoof"/> is a building top.
    /// A null entry is "measured, nothing". Hits age out as the site hits do
    /// (<see cref="SiteSurfaceHitMaxAgeSeconds"/>). While a current hit is on a roof the rigid-rest "on a roof"
    /// early-out does not apply, so the hull contact path can tip a craft off a narrow ledge.
    /// </summary>
    public void ReportHullSurfaceHits(IReadOnlyList<ContactSurfaceHit?> hits)
    {
        Guard.ThrowIfNull(hits);
        var copy = new ContactSurfaceHit?[hits.Count];
        for (var i = 0; i < copy.Length; i++)
            copy[i] = hits[i];
        _hullSurfaceHits = copy;
        _hullSurfaceHitsUt = UniversalTime;
    }

    // Plan 149 review: inside the pad footprint the pad deck owns the support (plan 072c). Measured live: the hull
    // rays found the pad's FX receiver box as a "roof" 0.2 m off the deck and took the pod off the deck path.
    private ContactSurfaceHit?[]? CurrentHullSurfaceHits() =>
        _hullSurfaceHits is { } h && _hullPoints is { } p && h.Length == p.Length
        && UniversalTime - _hullSurfaceHitsUt <= SiteSurfaceHitMaxAgeSeconds
        && !(SpawnedOnPad && TryPrimaryPhys(out var phys, out var body) && body.Id == PadBodyId && IsInPadFootprint(phys))
            ? h : null;

    /// <summary>Number of current hull-point hits on non-ground colliders, building tops (plan 149 diagnostic).</summary>
    public int HullRoofHitCount
    {
        get
        {
            var n = 0;
            if (CurrentHullSurfaceHits() is { } hits)
                foreach (var h in hits)
                    if (h is { IsRoof: true })
                        n++;
            return n;
        }
    }

    /// <summary>
    /// Per-hull-point bounded planes from the last report (plan 149), as <see cref="SiteSurfaceProbes"/> composes
    /// them. Plan 220: ground-tagged hits get a plane too (paving stands above the drawn terrain). Null
    /// when no hit is current; a null entry falls back to the shared hull probe.
    /// </summary>
    private IGroundProbe?[]? HullSurfaceProbes(IGroundProbe baseProbe)
    {
        if (CurrentHullSurfaceHits() is not { } hits)
            return null;
        var probes = new IGroundProbe?[hits.Length];
        var any = false;
        for (var i = 0; i < hits.Length; i++)
        {
            if (hits[i] is not { } h)
                continue;
            probes[i] = new PreferredGroundProbe(
                new BoundedPlaneGroundProbe(h.PointBodyFixed, h.NormalBodyFixed, HullSurfacePatchRadiusMetres),
                baseProbe, SiteSurfaceBelowTerrainToleranceMetres);
            any = true;
        }
        return any ? probes : null;
    }

    /// <summary>Plan 149: how far (m) a hull point's own roof hit is extended as a plane. Small, so a ledge's edge ends the plane about where it ends.</summary>
    public const double HullSurfacePatchRadiusMetres = 1.0;

    /// <summary>The reported roof plane while current, else false.</summary>
    private bool TryCurrentRoofPlane(out ContactSurfaceHit plane)
    {
        if (_roofPlane is { } p && UniversalTime - _roofPlaneUt <= SiteSurfaceHitMaxAgeSeconds)
        {
            plane = p;
            return true;
        }
        plane = default;
        return false;
    }

    /// <summary>Whether a wheel or leg is standing on a reported roof right now (plan 115).</summary>
    public bool IsStandingOnRoofPlane => TryCurrentRoofPlane(out _);

    /// <summary>The collider name of the current roof plane, or null (diagnostic, plan 115).</summary>
    public string? RoofPlaneSource => TryCurrentRoofPlane(out var p) ? p.Source : null;

    /// <summary>
    /// The shared probe for the hull points: while a roof plane is current it is preferred, over a patch wide
    /// enough to cover the craft, so a tipped rover rests on the roof instead of falling to the terrain below.
    /// </summary>
    private IGroundProbe HullProbe(IGroundProbe baseProbe, double craftReachMetres)
    {
        if (!TryCurrentRoofPlane(out var roof))
            return baseProbe;
        return new PreferredGroundProbe(
            new BoundedPlaneGroundProbe(roof.PointBodyFixed, roof.NormalBodyFixed,
                2.0 * craftReachMetres + SiteSurfacePatchRadiusMetres),
            baseProbe, SiteSurfaceBelowTerrainToleranceMetres);
    }

    /// <summary>Per-element bounded planes from the last report, or null when none is current.</summary>
    private IGroundProbe?[]? SiteSurfaceProbes(int elementCount, IGroundProbe baseProbe, double patchRadiusMetres)
    {
        if (_siteSurfaceHits is not { } hits || hits.Length != elementCount
            || UniversalTime - _siteSurfaceHitsUt > SiteSurfaceHitMaxAgeSeconds)
        {
            // No per-element report to trust: a current roof plane stands in for every element. With a report,
            // its null entries are measured ("no roof under this wheel") and are not overridden.
            if (!TryCurrentRoofPlane(out var roof))
                return null;
            var fallback = new IGroundProbe?[elementCount];
            for (var i = 0; i < elementCount; i++)
                fallback[i] = new PreferredGroundProbe(
                    new BoundedPlaneGroundProbe(roof.PointBodyFixed, roof.NormalBodyFixed, patchRadiusMetres),
                    baseProbe, SiteSurfaceBelowTerrainToleranceMetres);
            return fallback;
        }
        var probes = new IGroundProbe?[elementCount];
        var any = false;
        for (var i = 0; i < elementCount; i++)
        {
            if (hits[i] is not { } h)
                continue;
            probes[i] = new PreferredGroundProbe(
                new BoundedPlaneGroundProbe(h.PointBodyFixed, h.NormalBodyFixed, patchRadiusMetres),
                baseProbe, SiteSurfaceBelowTerrainToleranceMetres);
            any = true;
        }
        return any ? probes : null;
    }

    /// <summary>
    /// Which surface the element's last cast found nearest: the reported site collider's name,
    /// <c>deck</c> or <c>terrain</c> (diagnostic, plan 069). Re-casts each source from the pre-step pose.
    /// </summary>
    private string SurfaceSourceOf(int index)
    {
        if (_lastContactProbes is not { } last || _contactElements is not { } elements || index >= elements.Length)
            return "none";
        var e = elements[index];
        var anchor = last.State.Position + last.State.Attitude.Rotate(e.AnchorVesselFrame);
        var axis = last.State.Attitude.Rotate(e.AxisVesselFrame);
        var reach = e.TravelMetres + e.RadiusMetres + 1.0;
        var best = double.MaxValue;
        var source = "none";
        var patchRadius = SitePatchRadiusMetres(last.State.Velocity.Magnitude, UniversalTime - _siteSurfaceHitsUt, PhysicsMaxStep);
        void Try(IGroundProbe? p, string name)
        {
            if (p != null && p.TryCast(anchor, axis, reach, out var hit) && hit.Distance < best)
            {
                best = hit.Distance;
                source = name;
            }
        }
        Try(new TerrainGroundProbe(last.Body, ElevationSampler), "terrain");
        if (SpawnedOnPad && last.Body.Id == PadBodyId && PadBodyFixedPosition.SqrMagnitude > 0)
            Try(new PadDeckGroundProbe(PadBodyFixedPosition, PadBodyFixedPosition.Magnitude, PadDeckFootprintRadiusMetres), "deck");
        // The site surface wins within the tolerance, as SiteSurfaceProbes composes it.
        if (_siteSurfaceHits is { } hits && index < hits.Length && hits[index] is { } h
            && new BoundedPlaneGroundProbe(h.PointBodyFixed, h.NormalBodyFixed, patchRadius)
                .TryCast(anchor, axis, reach, out var siteHit)
            && siteHit.Distance <= best + SiteSurfaceBelowTerrainToleranceMetres)
            source = h.Source;
        // Plan 115: with no per-element report to trust, the roof plane stands in (as SiteSurfaceProbes composes it).
        else if ((_siteSurfaceHits is not { } own || own.Length != elements.Length
                  || UniversalTime - _siteSurfaceHitsUt > SiteSurfaceHitMaxAgeSeconds)
                 && TryCurrentRoofPlane(out var roof)
                 && new BoundedPlaneGroundProbe(roof.PointBodyFixed, roof.NormalBodyFixed, patchRadius)
                     .TryCast(anchor, axis, reach, out var roofHit)
                 && roofHit.Distance <= best + SiteSurfaceBelowTerrainToleranceMetres)
            source = roof.Source;
        return source;
    }

    /// <summary>
    /// Plan 069 diagnostic: per element, the reported site hit (source, age) and the distance from the
    /// element's current anchor along its axis to that plane (unbounded and within the patch), next to
    /// the terrain's distance. Negative means the anchor is below the surface.
    /// </summary>
    public string DescribeSiteSurfaces()
    {
        if (_contactElements is not { } elements || !TryPrimaryPhys(out var phys, out var body))
            return "no contact elements";
        var theta = body.RotationAngleAt(phys.UniversalTime);
        var com = BodyFixedFrame.FromInertial(phys.Position, theta);
        var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * EffectiveAttitude).Normalized;
        var sb = new System.Text.StringBuilder();
        var age = UniversalTime - _siteSurfaceHitsUt;
        sb.AppendLine($"site hits: {(_siteSurfaceHits is null ? "never reported" : $"{_siteSurfaceHits.Length} entries, age {age:F3} s")}");
        var terrain = new TerrainGroundProbe(body, ElevationSampler);
        for (var i = 0; i < elements.Length; i++)
        {
            var e = elements[i];
            var anchor = com + attitude.Rotate(e.AnchorVesselFrame);
            var axis = attitude.Rotate(e.AxisVesselFrame);
            var t = terrain.TryCast(anchor - axis * 5, axis, 15, out var th) ? (th.Distance - 5).ToString("F3") : "-";
            var line = $"  {e.PartId}: terrain {t}";
            if (_siteSurfaceHits is { } hits && i < hits.Length && hits[i] is { } h)
            {
                var plane = new PlaneGroundProbe(h.PointBodyFixed, h.NormalBodyFixed);
                var d = plane.TryCast(anchor - axis * 5, axis, 15, out var ph) ? (ph.Distance - 5).ToString("F3") : "-";
                var lateral = plane.TryCast(anchor - axis * 5, axis, 15, out var ph2) ? (ph2.Point - h.PointBodyFixed).Magnitude.ToString("F2") : "-";
                line += $", site {h.Source} {d} (hit {lateral} m from the reported point, normal tilt " +
                        $"{System.Math.Acos(System.Math.Clamp(Vec3.Dot(h.NormalBodyFixed.Normalized, com.Normalized), -1, 1)) * 180 / System.Math.PI:F2} deg)";
            }
            else
                line += ", site none";
            sb.AppendLine(line);
        }
        // Plan 149: the hull points' own downward hits.
        if (_hullSurfaceHits is not { } hullHits)
            sb.AppendLine("hull hits: never reported");
        else
        {
            var sources = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var h in hullHits)
                if (h is { } hh)
                    sources[(hh.IsRoof ? "roof " : "ground ") + hh.Source] = sources.GetValueOrDefault(
                        (hh.IsRoof ? "roof " : "ground ") + hh.Source) + 1;
            sb.AppendLine($"hull hits: {hullHits.Length} points, age {UniversalTime - _hullSurfaceHitsUt:F3} s, " +
                          $"{hullHits.Count(x => x != null)} hit, {HullRoofHitCount} on roofs" +
                          (sources.Count > 0 ? " [" + string.Join(", ", sources.Select(kv => $"{kv.Key} x{kv.Value}")) + "]" : ""));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Plan 069 diagnostic: the largest height of a reported site surface above the terrain under any
    /// element (m, along the element's axis; negative when every reported surface is below the
    /// terrain), or null with no current report.
    /// </summary>
    public double? SiteSurfaceAboveTerrainMetres()
    {
        if (_contactElements is not { } elements || _siteSurfaceHits is not { } hits || hits.Length != elements.Length
            || UniversalTime - _siteSurfaceHitsUt > SiteSurfaceHitMaxAgeSeconds || !TryPrimaryPhys(out var phys, out var body))
            return null;
        var theta = body.RotationAngleAt(phys.UniversalTime);
        var com = BodyFixedFrame.FromInertial(phys.Position, theta);
        var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * EffectiveAttitude).Normalized;
        var terrain = new TerrainGroundProbe(body, ElevationSampler);
        double? best = null;
        for (var i = 0; i < elements.Length; i++)
        {
            if (hits[i] is not { } h)
                continue;
            var e = elements[i];
            var start = com + attitude.Rotate(e.AnchorVesselFrame) - attitude.Rotate(e.AxisVesselFrame) * 5;
            var axis = attitude.Rotate(e.AxisVesselFrame);
            if (!terrain.TryCast(start, axis, 15, out var th)
                || !new PlaneGroundProbe(h.PointBodyFixed, h.NormalBodyFixed).TryCast(start, axis, 15, out var ph))
                continue;
            var above = th.Distance - ph.Distance;
            best = best is double b ? System.Math.Max(b, above) : above;
        }
        return best;
    }

    /// <summary>Terrain, plus the pad deck plane when the site has one (nearest hit wins).</summary>
    private IGroundProbe ContactProbe(BodyRecord body, bool allowPavingAssumption = true, bool? assumePavingOverride = null)
    {
        // Plan 220: no current report inside a levelled site = paving assumed, so the wheels' fallback is the levelled plane.
        // Plan 632: a craft left behind decides it for itself (its own position): the head's reports are about the controlled vessel.
        var assumePaving = assumePavingOverride
                           ?? (allowPavingAssumption && !SiteReportCurrent() && TryPrimaryPhys(out var pp, out var pb) && pb.Id == body.Id
                               && InsideLevelledSite(pp, pb));
        var terrain = new TerrainGroundProbe(body, ElevationSampler, assumePaving);
        if (!SpawnedOnPad || body.Id != PadBodyId || PadBodyFixedPosition.SqrMagnitude == 0)
            return terrain;
        var deck = new PadDeckGroundProbe(PadBodyFixedPosition, PadBodyFixedPosition.Magnitude, PadDeckFootprintRadiusMetres);
        return new CombinedGroundProbe(deck, terrain);
    }

    /// <summary>
    /// How far the vessel's rigid parts (everything except wheels, legs and launch clamps) reach below the CoM
    /// along <paramref name="up"/>: their part boxes since plan 095 (a bounding sphere reaches far below a wide
    /// part, so a rover's tank body "touched" the ground every step). Falls back to the rigid spheres without
    /// part extents; null with no collision data.
    /// </summary>
    private double? RigidClearanceBelowCom(Quat attitude, Vec3 up)
    {
        var parts = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].AssemblyParts : null;
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        if (_launchClampPartNames is not null)
            excluded.UnionWith(_launchClampPartNames);
        if (_wheelParts is not null)
        {
            foreach (var wheel in _wheelParts)
            {
                if (wheel.PartName is not null)
                    excluded.Add(wheel.PartName);
            }
        }
        return VesselCollisionShape.BoxClearanceBelowCentre(parts, _partExtentsByPartName, attitude, up, excluded)
            ?? VesselCollisionShape.ClearanceBelowCentre(RigidCollisionSpheres(), attitude, up);
    }

    private void WriteContactResult(PhysicsState resolved, AttitudeState attitude)
    {
        _attitude = attitude;
        _controls = _controls with { Attitude = attitude.Orientation };
        var name = _flight?.Name ?? World.Vessels[PrimaryVesselIndex].Vessel.Name;
        // Plan 1739: a session in physics keeps the step's control torques (reaction wheels, gimbals, RCS), which the force readout reads.
        // FromPhysics cleared them, so the readout showed no wheel torque after the ground step that follows the flight step.
        _flight = (_flight is { Mode: FlightMode.Physics } kept
            ? kept.WithPhysics(resolved)
            : FlightSession.FromPhysics(resolved, _flight?.Policy, name)).WithAttitude(attitude);
    }

    /// <summary>
    /// +1 or -1 so the renderer's spin (about the wheel transform's local X) rolls forward on both
    /// sides. A radially mirrored wheel is the same part turned 180 degrees, so its local X points the
    /// other way across the vessel and the same angle spun it backwards (reported in manual testing).
    /// Measured reference: a wheel whose local X points along -(axis x forward) already rolled the
    /// right way on screen.
    /// </summary>
    private double SpinSign(int index, ContactElement e) => SpinSignOf(_wheelParts, index, e);

    private static double SpinSignOf(IReadOnlyList<CraftAssemblyPart>? wheelParts, int index, ContactElement e)
    {
        if (wheelParts is not { } parts || index >= parts.Count)
            return 1.0;
        var axle = CraftAssembly.AssemblyToBodyPosition(parts[index].LocalPose.Rotation.Rotate(Vec3.UnitX));
        var lateral = Vec3.Cross(e.AxisVesselFrame, e.ForwardVesselFrame);
        // Plan 281: the body frame is the craft as built, the mirror image of the frame this reference was measured in. Both the axle and the
        // cross product flip their relation to each other under a reflection, so the test reads the other way round to give the same sign.
        return Vec3.Dot(axle, lateral) > 0 ? 1.0 : -1.0;
    }

    /// <summary>
    /// Plan 807: +1 or -1 so the drawn steering turn (about the part's own +Y, as the unflipped pose gives it) is a right turn for a positive command. The reference
    /// wheel has that axis pointing up, against the suspension axis. A Radial twin that is flipped along its own Y draws its strut down the part's +Y, so the
    /// unflipped hinge points the other way and the same angle turned the twin the wrong way round (owner, 2026-10-31).
    /// </summary>
    public static double HingeSignOf(IReadOnlyList<CraftAssemblyPart>? wheelParts, int index, ContactElement e)
    {
        if (wheelParts is not { } parts || index >= parts.Count)
            return 1.0;
        var hinge = CraftAssembly.AssemblyToBodyPosition(parts[index].LocalPose.Rotation.Rotate(Vec3.UnitY));
        return Vec3.Dot(hinge, e.AxisVesselFrame) > 0 ? -1.0 : 1.0;
    }

    /// <summary>Plan 341: no wheel is on the ground; each keeps turning and slows down.</summary>
    private void CoastWheelSpin(double dt)
    {
        if (_wheelStates is not { } wheels)
            return;
        for (var i = 0; i < wheels.Length; i++)
        {
            var rate = Physics.WheelSpin.Advance(wheels[i].SpinRateRadiansPerSecond, 0.0, false, dt);
            wheels[i] = wheels[i] with { SpinAngleRadians = wheels[i].SpinAngleRadians + rate * dt, SpinRateRadiansPerSecond = rate };
        }
    }

    private void UpdateWheelStatesFromContacts(GroundContactState state, double dt, DriveCommand command)
    {
        if (_contactElements is not { } elements || _contactStates is not { } states)
            return;
        if (_wheelStates is null || _wheelStates.Length != elements.Length)
            _wheelStates = new WheelState[elements.Length];
        var velocityVessel = state.Attitude.Inverse.Rotate(state.Velocity);
        for (var i = 0; i < elements.Length; i++)
        {
            var e = elements[i];
            var spin = _wheelStates[i].SpinAngleRadians;
            var rate = _wheelStates[i].SpinRateRadiansPerSecond;
            if (e.Kind != Data.Parts.WheelKind.Leg && e.RadiusMetres > 0)
            {
                // Plan 341: every wheel has its own rate, up to the ground in contact, coasting down in the air.
                var wheelVelocity = velocityVessel + Vec3.Cross(state.AngularVelocity, e.AnchorVesselFrame); // the wheel's own point, so a turn gives the inner and outer wheels their own rates
                var groundRate = SpinSign(i, e) * Vec3.Dot(wheelVelocity, e.ForwardVesselFrame) / e.RadiusMetres;
                rate = Physics.WheelSpin.Advance(rate, groundRate, states[i].InContact, dt);
                spin += rate * dt;
            }
            _wheelStates[i] = new WheelState(states[i].CompressionMetres, spin, command.Steer * e.SteerSign * HingeSignOf(_wheelParts, i, e) * e.SteerLimitRadians(state.Velocity.Magnitude), rate);
        }
    }

    private void CarryAttitude(BodyRecord body, double thetaNow, double? previousUniversalTime)
    {
        if (previousUniversalTime is not double ut0 || body.RotationPeriod is not > 0)
            return;
        var dTheta = thetaNow - body.RotationAngleAt(ut0);
        if (dTheta == 0)
            return;
        // Plan 059: prograde spin (+dTheta about +Z). The craft attitude must co-rotate
        // with the body, so the quaternion rotates by +dTheta (was -dTheta for retrograde).
        var spin = Quat.FromAxisAngle(Vec3.UnitZ, dTheta);
        _controls = _controls with { Attitude = (spin * _controls.Attitude).Normalized };

        // Carry the dynamics attitude with the rotating body too. Rotating only the kinematic copy
        // would let the two diverge while landed, so a craft that sat on the pad would appear to
        // twist as soon as attitude dynamics took over.
        if (_attitude is { } att)
        {
            _attitude = att with { Orientation = (spin * att.Orientation).Normalized };
            _flight = _flight?.WithAttitude(_attitude);
        }

        // The stability hold is inertial; a landed craft co-rotates with the body, so the hold has to turn with it
        // or it falls behind at the body's spin rate and the wheels lean the craft toward the stale target.
        if (_holdAttitude is { } hold)
            _holdAttitude = (spin * hold).Normalized;
    }

    /// <summary>
    /// True when <paramref name="phys"/> is over the pad deck's footprint — the test that decides
    /// whether the deck or the terrain is the surface underneath the craft.
    /// <para>
    /// Deliberately says nothing about how far <i>below</i> the deck plane the craft has got: that
    /// is what lets a craft which fell through the plane during a long frame be recovered onto the
    /// deck instead of being handed to the terrain permanently. Inside a
    /// <see cref="PadDeckFootprintRadiusMetres"/> circle there is nothing under the deck but the
    /// pad structure, so "below the deck, over the pad" can only mean "should be on the deck".
    /// </para>
    /// </summary>
    private bool IsInPadFootprint(PhysicsState phys) =>
        IsInPadFootprint(phys.Position, phys.UniversalTime, phys.DominantBodyId);

    /// <summary>
    /// <see cref="IsInPadFootprint(PhysicsState)"/> for a bare inertial position (body-centred) at a
    /// universal time on a body: the primary's test, shared with debris (plan 087).
    /// </summary>
    private bool IsInPadFootprint(Vec3 positionInertial, double universalTime, int dominantBodyId)
    {
        if (dominantBodyId != PadBodyId || positionInertial.SqrMagnitude == 0)
            return false;
        var padRest = PadRestBodyFixedPosition;
        if (padRest.SqrMagnitude == 0)
            return false;

        var body = FindBody(World, PadBodyId);
        var bodyFixed = BodyFixedFrame.FromInertial(
            positionInertial, body.RotationAngleAt(universalTime));
        if (bodyFixed.SqrMagnitude == 0)
            return false;

        // Great-circle offset at pad radius, from the angle between the two directions. Measuring
        // the component perpendicular to the pad normal instead would report ~0 at the ANTIPODE
        // too, hence the hemisphere guard.
        var up = padRest.Normalized;
        var dir = bodyFixed.Normalized;
        if (Vec3.Dot(up, dir) <= 0)
            return false;
        return padRest.Magnitude * Vec3.Cross(up, dir).Magnitude <= PadDeckFootprintRadiusMetres;
    }

    /// <summary>
    /// True when the craft is standing on the pad deck, i.e. when the pad — not the terrain
    /// <see cref="StockPadHeightAbovePlateauMetres"/> below it — is what holds it up. Reads the
    /// <see cref="_standingOnPadDeck"/> latch; see there for why this cannot be a geometry test.
    /// </summary>
    private bool IsOnPadDeck(PhysicsState phys) =>
        SpawnedOnPad && _standingOnPadDeck && phys.DominantBodyId == PadBodyId;

    private bool CanHandoffFromSurface(PhysicsState? phys)
    {
        if (IsLanded || IsCrashed || _inWater)
            return false;
        if (!CanFormRails(phys) || phys is not { } state)
            return false;
        if (IsOnPadDeck(state))
            return false;
        if (TryContactRadius(state, FindBody(World, state.DominantBodyId), out var contact) &&
            state.Position.Magnitude <= contact + 0.5)
            return false;
        return true;
    }

    private readonly Dictionary<string, double> _liveMassScratch = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 232: bring the primary vessel's part masses (and so its centre of mass and moment of inertia) in line with the
    /// propellant it holds now. Cheap when nothing moved: one pass over the tanks, no allocation, and a change under
    /// <see cref="LiveMassRefresh.RelativeThreshold"/> of the vessel's mass (at least
    /// <see cref="LiveMassRefresh.AbsoluteThresholdKg"/>) is ignored. <paramref name="force"/> skips the threshold
    /// (harness and tests that set a resource and read the result at once). Returns true when the part list changed.
    /// <para>
    /// The centre of mass moving is not allowed to move the craft: the vessel's position is the centre of mass, so it is
    /// shifted by the same offset the dock merge uses (<see cref="CraftAssembly.AssemblyToBodyPosition"/> turned by the
    /// attitude). The physics state takes it when the vessel is in physics, the rails record otherwise. The velocity
    /// the rotation would add (omega x delta) is neglected; delta is millimetres to centimetres per refresh [H].
    /// </para>
    /// </summary>
    public bool RefreshLiveMass(bool force = false)
    {
        // Plan 697: the mass a drill took from a held asteroid goes into its part first.
        var rockMoved = ApplyPendingRockMass();
        // Plan 471: whoever sits in the parts is part of their mass; a change of crew is brought in first.
        // Plan 2119: what a mod's inventory gained or lost in flight (KIS's container) is part of the part's mass.
        rockMoved |= ApplyPendingExternalPartMass();
        var crewMoved = SyncCrewMass() || rockMoved;
        if (_dryMassByPartId is null || World.Vessels.Count <= PrimaryVesselIndex)
            return crewMoved;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { Count: > 0 } old || entry.Inventory is not ResourceInventory inv)
            return crewMoved;
        RegisterBoundDryMass(old); // plan 1390
        var fresh = LiveMassRefresh.Refresh(old, inv, _dryMassByPartId, _liveMassScratch, force, CradleKgByPartName());
        if (fresh is null)
            return crewMoved;
        CommitFreshPrimaryParts(old, fresh);
        return true;
    }

    /// <summary>
    /// Replaces the primary vessel's part list with <paramref name="fresh"/> (the same parts with new masses), keeps the reference-keyed caches on it and moves
    /// the vessel by the centre-of-mass shift so the craft itself does not move (plan 232; plan 378 uses it for a fairing that drops its panels).
    /// </summary>
    private void CommitFreshPrimaryParts(IReadOnlyList<CraftAssemblyPart> old, IReadOnlyList<CraftAssemblyPart> fresh, bool posesChanged = false)
    {
        // Plan 476: the centre of mass and inertia are kept for the list, and a servo that moved a few parts sums only their blocks again.
        var lapC = Periapsis.Sim.Diagnostics.FrameProfiler.Mark();
        var changed = posesChanged && old.Count == fresh.Count ? PoseChangedIndices(old, fresh) : null;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("cm.changed", ref lapC);
        var comBefore = MassOf(old).Com;
        AdoptMassOf(old, fresh, changed);
        var deltaAssembly = _massCom - comBefore;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("cm.mass", ref lapC);
        World.ReplaceAssemblyParts(PrimaryVesselIndex, fresh);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("cm.replace", ref lapC);

        // Caches keyed on the list reference that do not depend on mass follow it, so a refresh does not rebuild them. A servo that moved (plan 432: posesChanged) changed the poses too:
        // the drag occlusion, the electrical snapshot (panel normals) and the control frame read them and are built again; what reads parts alone follows.
        if (!posesChanged && ReferenceEquals(_dragOcclusionParts, old)) _dragOcclusionParts = fresh;
        if (!posesChanged && ReferenceEquals(_ecSnapshotParts, old)) _ecSnapshotParts = fresh;
        if (ReferenceEquals(_intakePartsSnapshot, old)) _intakePartsSnapshot = fresh;
        if (ReferenceEquals(_commandPartsChecked, old)) _commandPartsChecked = fresh;
        if (!posesChanged && ReferenceEquals(_controlFrameParts, old)) _controlFrameParts = fresh;
        // A servo moved parts: how far the craft reaches below its centre of mass (held since touchdown) is measured again.
        if (posesChanged)
        {
            _groundClearanceMetres = null;
            FollowPoseChange(old, fresh, changed);
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("cm.follow", ref lapC);

        if (deltaAssembly.SqrMagnitude < 1e-18)
            return;
        var attitude = EffectiveAttitude;
        var shift = attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(deltaAssembly));
        if (_flight is { Mode: FlightMode.Physics } && _flight.ActivePhysics is { } phys)
            _flight = _flight.WithPhysics(phys with { Position = phys.Position + shift });
        // The rails record is shifted too: a physics step overwrites it at commit, but a rails or warp step reads it.
        var body = FindBody(World, World.Vessels[PrimaryVesselIndex].Vessel.DominantBodyId);
        World.ReplaceVessel(PrimaryVesselIndex,
            SimWorld.ShiftRailsToCombinedCom(World.Vessels[PrimaryVesselIndex].Vessel, old, fresh, attitude, body.Mu, deltaAssembly));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("cm.shift", ref lapC);
    }

    /// <summary>
    /// Plan 474: the indices of the parts whose pose is not the same in <paramref name="fresh"/> as in <paramref name="old"/> (the same parts in the same order, a servo moved some of them).
    /// </summary>
    public static List<int> PoseChangedIndices(IReadOnlyList<CraftAssemblyPart> old, IReadOnlyList<CraftAssemblyPart> fresh)
    {
        var changed = new List<int>();
        var sharing = old as PartBlockList;
        var freshBlocks = fresh as PartBlockList;
        for (var i = 0; i < fresh.Count; i++)
        {
            // Plan 476: two lists in blocks that share a block have the same parts in it.
            if (sharing is not null && freshBlocks is not null && freshBlocks.SharesBlock(sharing, i / PartBlockList.BlockSize))
            {
                i = (i / PartBlockList.BlockSize + 1) * PartBlockList.BlockSize - 1;
                continue;
            }
            if (!old[i].LocalPose.Equals(fresh[i].LocalPose))
                changed.Add(i);
        }
        return changed;
    }

    /// <summary>
    /// Plan 474: a servo moved a few parts of the primary vessel (<paramref name="old"/> became <paramref name="fresh"/>, same parts in the same order). Every cache that read the old poses and still stands for <paramref name="old"/>
    /// follows by changing only what those parts' poses change, so the result is what measuring <paramref name="fresh"/> from scratch gives and a step does not pay for the whole craft: the drag occlusion, the electrical snapshot's
    /// panel axes. (The caches that are not brought along are measured again on their next use, as before.)
    /// </summary>
    private void FollowPoseChange(IReadOnlyList<CraftAssemblyPart> old, IReadOnlyList<CraftAssemblyPart> fresh, List<int>? changedIndices)
    {
        if (old.Count != fresh.Count || changedIndices is null)
            return;
        var changed = changedIndices;
        if (changed.Count == 0)
        {
            if (ReferenceEquals(_dragOcclusionParts, old)) _dragOcclusionParts = fresh;
            if (ReferenceEquals(_ecSnapshotParts, old)) _ecSnapshotParts = fresh;
            return;
        }
        if (_dragOcclusionState is { } occlusionState && ReferenceEquals(_dragOcclusionParts, old) && _partCatalogueByName is not null && _dragCubesByPartName is not null
            && World.Vessels.Count > PrimaryVesselIndex)
        {
            var entry = World.Vessels[PrimaryVesselIndex];
            var updated = Aero.DragOcclusion.Update(
                occlusionState, fresh, changed, _partCatalogueByName, _dragCubesByPartName, Aero.VesselAeroSampler.DefaultDragCubeLabel, _liftingSurfacesByPartName,
                entry.SelectedVariants, ServoFractions(entry, ServoParts));
            if (updated is not null)
            {
                _dragOcclusionParts = fresh;
                _dragOcclusion = updated.Result;
            }
        }
        if (_ecSnapshot is not null && ReferenceEquals(_ecSnapshotParts, old))
        {
            _ecSnapshot = _ecSnapshot.WithPartPoses(fresh, changed);
            _ecSnapshotParts = fresh;
        }
    }

    /// <summary>
    /// Plan 232: the primary vessel's mass properties as the physics reads them: total mass, centre of mass (assembly
    /// frame), scalar moment of inertia, and the five heaviest parts with their dry and current mass.
    /// </summary>
    public string DescribeMassProperties()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { Count: > 0 } parts)
            return "no vessel parts";
        var inv = World.Vessels[PrimaryVesselIndex].Inventory;
        var com = CraftAssembly.ComputeCom(parts);
        var inertia = MomentOfInertia.Compute(parts, com, _partExtentsByPartName);
        double partsMass = 0;
        foreach (var p in parts)
            partsMass += p.MassKg ?? 0;
        var sb = new System.Text.StringBuilder();
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        sb.Append(string.Format(ci, "mass(inventory)={0:F1} kg, mass(parts)={1:F1} kg, com(asm)=({2:F4}, {3:F4}, {4:F4}), inertia={5:F1} kg m2",
            inv?.TotalMassKg ?? 0, partsMass, com.X, com.Y, com.Z, inertia));
        var order = new List<CraftAssemblyPart>(parts);
        order.Sort((a, b) => (b.MassKg ?? 0).CompareTo(a.MassKg ?? 0));
        for (var i = 0; i < System.Math.Min(5, order.Count); i++)
        {
            var p = order[i];
            double? dry = _dryMassByPartId is not null && _dryMassByPartId.TryGetValue(p.PartName, out var d) ? d : null;
            sb.Append(string.Format(ci, "\n  {0} ({1}): dry={2} kg, now={3:F1} kg",
                p.PartName, p.PartInstanceId, dry.HasValue ? dry.Value.ToString("F1", ci) : "?", p.MassKg ?? 0));
        }
        return sb.ToString();
    }

    private void CommitFlightToWorld()
    {
        if (_flight is null || World.Vessels.Count <= PrimaryVesselIndex)
            return;
        // Plan 806: after a revert only the kept vessels stand, and index 0 may be one of them (a rock). The stale flight must never be written over it: the rock took the
        // craft's state (a rock on the runway that every revert to launch brought back).
        if (World.Vessels[PrimaryVesselIndex].Kind is VesselKind.SpaceObject or VesselKind.Flag or VesselKind.GroundFixture)
            return;

        RailsVessel rails;
        if (_flight.Mode == FlightMode.Rails)
        {
            rails = _flight.Rails!;
            _flight = null;
        }
        else
        {
            var body = FindBody(World, _flight.DominantBodyId);
            rails = RailsFromPhysics(_flight.ActivePhysics!.Value, body, _flight.Name);
        }

        World.ReplaceVessel(PrimaryVesselIndex, rails);
    }

    /// <summary>
    /// Re-elementise when (r, v) has angular momentum; otherwise write circular
    /// bookkeeping at the current position so a parked / radial-ascent state
    /// does not throw inside <see cref="TwoBody.ElementsFromState"/>.
    /// </summary>
    /// <summary>
    /// Plan 160: rails record for a craft resting on the ground: its position carried by the body's rotation
    /// (surface velocity). Null when that has no angular momentum (a body that does not turn).
    /// </summary>
    private static RailsVessel? LandedRailsFromPhysics(PhysicsState phys, BodyRecord body, string? name)
    {
        var v = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod);
        if (!CanFormRails(phys with { Velocity = v }))
            return null;
        try
        {
            return (phys with { Velocity = v }).ToRails(body.Mu, name);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static RailsVessel RailsFromPhysics(PhysicsState phys, BodyRecord body, string? name)
    {
        if (CanFormRails(phys))
        {
            try
            {
                return phys.ToRails(body.Mu, name);
            }
            catch (ArgumentException)
            {
                // Near-parabolic / inconsistent e from a nearly-radial loft.
            }
        }

        return CraftSpawn.CircularBookkeepingAt(body, phys.Position, phys.UniversalTime, name);
    }

    /// <summary>
    /// Rebuild the EC pool snapshot and panel tracking state from the primary vessel's current
    /// assembly and inventory. Call on structure changes (spawn, staging, decouple, dock).
    /// Plan 076.
    /// </summary>
    private void RebuildEcSnapshot()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
        {
            _ecSnapshot = null;
            _panelTracking = null;
            return;
        }

        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is null || entry.AssemblyParts.Count == 0 || entry.Inventory is not ResourceInventory inv)
        {
            _ecSnapshot = null;
            _panelTracking = null;
            return;
        }

        var emptySolar = EmptySolarPanelDict;
        var emptyGen = EmptyGeneratorDict;
        var emptyCmd = EmptyCommandModuleDict;
        var emptyRw = EmptyReactionWheelEcDict;

        _ecSnapshot = ElectricalSystem.BuildSnapshot(
            entry.AssemblyParts,
            inv,
            SolarFor(entry.AssemblyParts),
            _generatorsByPartName ?? emptyGen,
            _commandModulesByPartName ?? emptyCmd,
            _reactionWheelEcByPartName ?? emptyRw,
            _alternatorsByPartName,
            _sasModulesByPartName,
            _activeRadiatorsByPartName,
            WheelMotorEcByPartName,
            ElectricEngineRatesByPartName,
            entry.BrokenParts);

        // Keep tracking angles of panels still aboard, so a structure change does not snap them back.
        var previousTracking = _panelTracking;
        _panelTracking = PanelTrackingState.BuildInitial(_ecSnapshot, entry.AssemblyParts);
        foreach (var gen in _ecSnapshot.VariableGenerators)
        {
            if (!gen.IsTracking)
                continue;
            if (previousTracking?.Get(gen.PartInstanceId) is { } kept)
                _panelTracking.Set(gen.PartInstanceId, kept);
            else if (entry.PanelAngles is { } saved && saved.TryGetValue(gen.PartInstanceId, out var savedAngle))
                _panelTracking.SetAngle(gen.PartInstanceId, savedAngle); // plan 121: the angle a save carried
        }
        _ecSnapshotParts = entry.AssemblyParts;
        _ecWheelCapacity = _reactionWheelsByPartName is null
            ? default
            : Data.Parts.ReactionWheelData.SumForParts(
                _reactionWheelsByPartName, entry.AssemblyParts.Select(p => p.PartName));
        _ecSnapshotTankCount = inv.Tanks.Count;
    }

    private IReadOnlyList<CraftAssemblyPart>? _ecSnapshotParts;

    // ── Intake air and jet readouts (plan 091) ───────────────────────────────────────────────────────────

    private IReadOnlyDictionary<string, IntakeSpec>? _intakeSpecsByPartName;
    private List<IntakeEntry> _intakeEntries = new();
    private IReadOnlyList<CraftAssemblyPart>? _intakePartsSnapshot;
    private int _intakeTankCountSnapshot = -1;
    private AirState _lastAir;

    /// <summary>Length of the step in progress (seconds), for the intake production.</summary>
    private double _currentStepSeconds;

    /// <summary>
    /// The thrust (N) the last powered step applied, after the jet curves (plan 091). Zero on a step that was not a
    /// powered physics step. <see cref="ThrustForceNewtons"/> stays the nominal full-throttle figure.
    /// </summary>
    public double AppliedThrustNewtons { get; private set; }

    /// <summary>Total intake air gathered per second at the last powered step, before tank capacity (units/s).</summary>
    public double LastIntakeProductionUnitsPerSecond { get; private set; }

    /// <summary>Air the burning jets draw per second at the last powered step (units/s); 0 without throttle or jets.</summary>
    public double LastJetAirDemandUnitsPerSecond { get; private set; }

    /// <summary>The jet thrust scale terms at the last powered step; <see cref="JetReadout.IsJet"/> is false without a jet.</summary>
    public JetReadout LastJet { get; private set; }

    /// <summary>The air the vessel moved through at the last powered step (density, airspeed, Mach).</summary>
    public AirState LastAir => _lastAir;

    /// <summary>One intake part of the primary vessel at the last powered step (plan 091 harness readout).</summary>
    public readonly record struct IntakeReadout(
        string PartInstanceId, string PartName, double Area, double IntakeSpeed,
        double UnitsPerSecond, double TankAmount, double TankCapacity);

    /// <summary>
    /// The primary vessel's intakes with the air each gathers per second in the air of the last powered step, and
    /// the amount and capacity of its own tank. Empty when the vessel has none.
    /// </summary>
    public IReadOnlyList<IntakeReadout> IntakeReadouts()
    {
        var rows = new List<IntakeReadout>();
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return rows;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.Inventory is not ResourceInventory inv || entry.AssemblyParts is not { } parts)
            return rows;
        var entries = IntakeEntriesFor(parts, inv);
        var n = 0;
        foreach (var part in parts)
        {
            if (_intakeSpecsByPartName is null || part.PartName is null || !_intakeSpecsByPartName.ContainsKey(part.PartName))
                continue;
            if (n >= entries.Count)
                break;
            var e = entries[n];
            if (inv.Tanks[e.TankIndex].OwnerPartInstanceId != part.PartInstanceId)
                continue;
            n++;
            var tank = inv.Tanks[e.TankIndex];
            rows.Add(new IntakeReadout(
                part.PartInstanceId, part.PartName, e.Area, e.IntakeSpeed,
                IntakeAir.UnitsPerSecond(e, _lastAir), tank.Amount, tank.MaxAmount));
        }
        return rows;
    }

    /// <summary>
    /// One engine of the primary vessel for the harness (plan 092). <paramref name="ModeEngineId"/> is the running
    /// mode's <c>engineID</c> on a two-mode engine, else null; <paramref name="AutoSwitch"/> is null unless the engine
    /// has two modes and offers auto-switch. <paramref name="Target"/> is throttle times thrust limit while the engine
    /// is activated; <paramref name="Output"/> the spooled output fraction (equal to the target for an engine without
    /// spool keys); <paramref name="ThrustNewtons"/> and <paramref name="JetScale"/> use the air of the last powered step.
    /// </summary>
    public readonly record struct EngineReadout(
        string PartInstanceId, string PartName, string? ModeEngineId, bool? AutoSwitch, bool Activated,
        double Target, double Output, bool Spooled, double ThrustNewtons, double JetScale, double JetScaleUncapped = 1.0);

    /// <summary>Every engine part of the primary vessel with its mode, spool and thrust (plan 092 harness readout).</summary>
    public IReadOnlyList<EngineReadout> EngineReadouts()
    {
        var rows = new List<EngineReadout>();
        if (World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
            return rows;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { } parts)
            return rows;
        var throttle = System.Math.Clamp(_controls.Throttle, 0.0, 1.0);
        var conditions = new JetConditions(_lastAir.Mach, _lastAir.DensityRatio);
        foreach (var part in parts)
        {
            if (part.PartName is null || !_partCatalogueByName.TryGetValue(part.PartName, out var def))
                continue;
            var secondary = ActiveEngines.IsSecondary(entry.EngineModes, part.PartInstanceId);
            // Plan 2361 (C): a supplied DLL engine's readout too (its flight state, by the part instance)
            if (!DemoEngineModule.TryParseEngine(def, part.PartInstanceId, secondary, out var spec) || spec is null
                || spec.VacuumIspSeconds <= 0)
                continue;

            var multi = EngineModes.IsMultiMode(def);
            bool? auto = null;
            if (multi && EngineModes.TryReadMultiMode(def, out var mm) && mm is not null && mm.AutoSwitchAvailable)
                auto = EngineModes.IsAutoSwitchOn(mm, entry.EngineAutoSwitch, part.PartInstanceId);

            var limit = entry.ThrustLimits is { } limits && limits.TryGetValue(part.PartInstanceId, out var l)
                ? System.Math.Clamp(l, 0.0, 1.0) : 1.0;
            var activated = entry.ActivatedPartIds?.Contains(part.PartInstanceId) ?? false;
            var target = activated ? throttle * limit : 0.0;
            var spooled = EngineOutputFraction(part.PartInstanceId);
            var output = spooled ?? target;
            var isJet = (spec.UseVelCurve && spec.VelCurve is not null) || (spec.UseAtmCurve && spec.AtmCurve is not null);
            var jetTerm = new JetEngineTerm(1.0,
                spec.UseVelCurve ? spec.VelCurve : null, spec.UseAtmCurve ? spec.AtmCurve : null, spec.FlowMultCap);
            var scale = isJet && !_jetFlamedOut.Contains(part.PartInstanceId) ? JetThrust.EngineScale(jetTerm, conditions) : (isJet ? 0.0 : 1.0);
            var uncapped = isJet ? JetThrust.UncappedScale(jetTerm, conditions) : 1.0;
            rows.Add(new EngineReadout(
                part.PartInstanceId, part.PartName, multi ? spec.EngineId : null, auto, activated,
                target, output, spooled.HasValue, spec.Rescaled(part.EngineThrustFactor).MaxThrustNewtons * output * scale, scale, uncapped)); // plan 2059
        }
        return rows;
    }

    /// <summary>Plan 369: the jet engines of the primary that are flamed out in thin air (<see cref="JetFlameout"/>), by part instance id.</summary>
    private readonly HashSet<string> _jetFlamedOut = new(StringComparer.Ordinal);

    /// <summary>Plan 369: the engines flamed out now (read-only; harness and tests).</summary>
    public IReadOnlyCollection<string> JetFlamedOutPartIds => _jetFlamedOut;

    /// <summary>Plan 369: each lit jet's actual thrust multiplier this step (the air's, 0 when flamed out), by part id; drives the alternators.</summary>
    private readonly Dictionary<string, double> _jetThrustScale = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 369: apply <see cref="JetFlameout.Next"/> to every activated jet of the primary at the air of this step, post one message
    /// when one flames out or relights while the throttle is up, and rebuild the thruster when the set changes. An engine that left
    /// the active set forgets its state.
    /// </summary>
    /// <remarks>
    /// Plan 2361 (C): the stock reader on purpose, as <see cref="BuildJetAir"/>: a DLL jet runs its own flameout (<see cref="ExternalEngineState"/>).
    /// </remarks>
    private void StepJetFlameout(IReadOnlyList<CraftAssemblyPart> assemblyParts, WorldVessel entry)
    {
        _jetThrustScale.Clear();
        if (_partCatalogueByName is null || entry.ActivatedPartIds is not { Count: > 0 } activated)
        {
            if (_jetFlamedOut.Count > 0)
                _jetFlamedOut.Clear();
            return;
        }
        var conditions = new JetConditions(_lastAir.Mach, _lastAir.DensityRatio);
        var changed = false;
        List<string>? lit = null;
        foreach (var part in assemblyParts)
        {
            if (part.PartName is null || !activated.Contains(part.PartInstanceId)
                || !_partCatalogueByName.TryGetValue(part.PartName, out var def)
                || !DemoEngineModule.TryParseStockEngine(def, ActiveEngines.IsSecondary(entry.EngineModes, part.PartInstanceId), out var spec)
                || spec is null)
                continue;
            if (!((spec.UseVelCurve && spec.VelCurve is not null) || (spec.UseAtmCurve && spec.AtmCurve is not null)))
                continue;
            (lit ??= new List<string>()).Add(part.PartInstanceId);
            var term = new JetEngineTerm(1.0, spec.UseVelCurve ? spec.VelCurve : null, spec.UseAtmCurve ? spec.AtmCurve : null, spec.FlowMultCap);
            var was = _jetFlamedOut.Contains(part.PartInstanceId);
            var now = JetFlameout.Next(was, JetThrust.AirScale(term, conditions));
            _jetThrustScale[part.PartInstanceId] = now ? 0.0 : JetThrust.EngineScale(term, conditions);
            if (now == was)
                continue;
            var anyBefore = _jetFlamedOut.Count > 0;
            if (now) _jetFlamedOut.Add(part.PartInstanceId); else _jetFlamedOut.Remove(part.PartInstanceId);
            changed = true;
            // One message per event of the craft: the first jet to flame out, and the last to relight (not one per engine).
            if (_controls.Throttle > 0.01 && (now ? !anyBefore : _jetFlamedOut.Count == 0))
            {
                var vessel = entry.Vessel.Name ?? "";
                PostMessage(MessageCategory.Vessel, now ? MessageSeverity.Warning : MessageSeverity.Good,
                    MessageTexts.JetFlameoutTitle(vessel, now), MessageTexts.JetFlameoutBody(vessel, now));
            }
        }
        if (_jetFlamedOut.Count > 0)
            _jetFlamedOut.RemoveWhere(id => lit is null || !lit.Contains(id));
        if (changed)
            RecomputeThrusterFromActivated();
    }

    private void ResetJetReadouts()
    {
        AppliedThrustNewtons = 0;
        LastIntakeProductionUnitsPerSecond = 0;
        LastJetAirDemandUnitsPerSecond = 0;
        LastJet = default;
        _lastAir = default;
    }

    /// <summary>
    /// Gather air into the intake tanks for this step (plan 091 <c>[H]</c>). In unlimited-propellant mode the intake
    /// tanks are simply kept full, so a harness can isolate thrust from supply; that is written to the world at once
    /// because that mode never writes the step's inventory back.
    /// </summary>
    private ResourceInventory StepIntakes(
        IReadOnlyList<CraftAssemblyPart> assemblyParts, ResourceInventory inventory, PhysicsState phys,
        BodyRecord body, Periapsis.Sim.Aero.AtmosphereSource? atmosphere)
    {
        _lastAir = JetThrust.AirAt(phys.Position, phys.Velocity, atmosphere, body.RotationPeriod);

        if (UnlimitedPropellant)
        {
            var filled = IntakeAir.Fill(inventory);
            if (!ReferenceEquals(filled, inventory))
                World.ReplaceInventory(PrimaryVesselIndex, filled);
            return filled;
        }

        var intakes = IntakeEntriesFor(assemblyParts, inventory);
        LastIntakeProductionUnitsPerSecond = IntakeAir.TotalUnitsPerSecond(intakes, _lastAir);
        return IntakeAir.Produce(inventory, intakes, _lastAir, _currentStepSeconds);
    }

    /// <summary>The primary's intakes with their own tank indices, rebuilt only when the part or tank list changes.</summary>
    private List<IntakeEntry> IntakeEntriesFor(IReadOnlyList<CraftAssemblyPart> assemblyParts, ResourceInventory inventory)
    {
        if (ReferenceEquals(assemblyParts, _intakePartsSnapshot) && inventory.Tanks.Count == _intakeTankCountSnapshot)
            return _intakeEntries;

        _intakeSpecsByPartName ??= BuildIntakeSpecs();
        var entries = new List<IntakeEntry>();
        if (_intakeSpecsByPartName.Count > 0)
        {
            foreach (var part in assemblyParts)
            {
                if (part.PartName is null || !_intakeSpecsByPartName.TryGetValue(part.PartName, out var spec))
                    continue;
                for (var i = 0; i < inventory.Tanks.Count; i++)
                {
                    var t = inventory.Tanks[i];
                    if (t.OwnerPartInstanceId == part.PartInstanceId && t.Definition.Name == spec.ResourceName)
                    {
                        entries.Add(new IntakeEntry(i, spec.Area, spec.IntakeSpeed, spec.MachCurve));
                        break;
                    }
                }
            }
        }

        _intakeEntries = entries;
        _intakePartsSnapshot = assemblyParts;
        _intakeTankCountSnapshot = inventory.Tanks.Count;
        return entries;
    }

    private IReadOnlyDictionary<string, IntakeSpec> BuildIntakeSpecs()
    {
        var map = new Dictionary<string, IntakeSpec>(StringComparer.Ordinal);
        if (_partCatalogueByName is null)
            return map;
        foreach (var (name, def) in _partCatalogueByName)
        {
            if (IntakeSpec.TryParse(def, out var spec) && spec is not null)
                map[name] = spec;
        }
        return map;
    }

    /// <summary>Jet scale terms and the live jets' air demand for this step (plan 091).</summary>
    // -- Engine spool (plan 092) --------------------------------------------------------

    /// <summary>Output fraction (of the engine's unlimited maximum) of each spooling engine, by part instance id.</summary>
    private readonly Dictionary<string, double> _engineSpool = new(StringComparer.Ordinal);

    /// <summary>Plan 1484: the rotor speed share (0..1) of each engine with a rotor model (<see cref="Periapsis.Data.Parts.Modules.EngineRotor"/>), by part instance id; its output fraction is in <see cref="_engineSpool"/>.</summary>
    private readonly Dictionary<string, double> _engineRpm = new(StringComparer.Ordinal);

    /// <summary>Plan 1484: the rotor speed share of an engine part with a rotor model (0..1), or null for any other part (harness and tests).</summary>
    public double? EngineRpm(string partInstanceId) => _engineRpm.TryGetValue(partInstanceId, out var rpm) ? rpm : null;
    private bool _engineSpoolSeeded;
    private double _engineSpoolSeedThrottle;

    /// <summary>
    /// Forget the spool state; the next powered step starts every engine at its target for
    /// <paramref name="throttle"/> (spawn, load, relaunch, and any step on rails, where nothing burns).
    /// </summary>
    private void ResetEngineSpool(double throttle)
    {
        _engineSpool.Clear();
        _engineRpm.Clear();
        _engineSpoolSeeded = false;
        _engineSpoolSeedThrottle = System.Math.Clamp(throttle, 0.0, 1.0);
    }

    /// <summary>
    /// The spooled output fraction of an engine (0..1 of its unlimited maximum), or null when the engine has no
    /// spool keys or is not burning. Presentation and the harness read it (plan 092).
    /// </summary>
    public double? EngineOutputFraction(string partInstanceId) =>
        _engineSpool.TryGetValue(partInstanceId, out var f) ? f : null;

    private object? _lockedScanActivated;
    private object? _lockedScanParts;
    private bool _lockedScanResult;

    /// <summary>
    /// Plan 411: true while a throttle-locked engine (a solid booster) is lit on the controlled vessel, so the step runs the powered path even
    /// at zero throttle (the throttle does not move such an engine). Cached on the activated set and the part list.
    /// </summary>
    private bool HasLockedEngineActive()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
            return false;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.ActivatedPartIds is not { Count: > 0 } activated || entry.AssemblyParts is not { } parts)
            return false;
        if (ReferenceEquals(_lockedScanActivated, activated) && ReferenceEquals(_lockedScanParts, parts))
            return _lockedScanResult;
        var found = false;
        foreach (var part in parts)
        {
            if (part.PartName is null || !activated.Contains(part.PartInstanceId)
                || !_partCatalogueByName.TryGetValue(part.PartName, out var def)
                || !DemoEngineModule.TryParseEngine(def, part.PartInstanceId, ActiveEngines.IsSecondary(entry.EngineModes, part.PartInstanceId), out var spec) || spec is null || !(spec.ThrottleLocked || spec.Rpm is not null)) // plan 1484: an engine with a rotor model winds up at zero throttle too (plan 2332 L: a supplied engine's lock too)
                continue;
            found = true;
            break;
        }
        _lockedScanActivated = activated;
        _lockedScanParts = parts;
        _lockedScanResult = found;
        return found;
    }

    /// <summary>
    /// Advance every spooling engine one step and stamp each affected group with its effective throttle
    /// (plan 092). An engine target is the throttle times its thrust limit, 0 while its group is not live. An engine
    /// with neither <c>engineAccelerationSpeed</c> nor <c>engineDecelerationSpeed</c> is instant, and a group with
    /// no spooling engine is returned unstamped, so a rocket vessel gets back the very list it passed in. The group
    /// effective throttle is the mean of its engines' fractions weighted by their limited thrust.
    /// </summary>
    private IReadOnlyList<ActiveEngines.ThrusterGroup> StampEngineSpool(
        IReadOnlyList<ActiveEngines.ThrusterGroup> groups,
        IReadOnlyList<CraftAssemblyPart> assemblyParts,
        Periapsis.Sim.World.WorldVessel entry,
        ResourceInventory inventory,
        double deltaTime)
    {
        if (_partCatalogueByName is null)
            return groups;

        var throttle = System.Math.Clamp(_controls.Throttle, 0.0, 1.0);
        var seeding = !_engineSpoolSeeded;
        // Plan 1464: engines whose part holds hover follow the vertical-speed hold, not the main throttle.
        var hover = HoverTargetsOf(assemblyParts, entry);
        var climbRate = hover is null ? 0.0 : PrimaryClimbRate();        List<ActiveEngines.ThrusterGroup>? stamped = null;
        HashSet<string>? seen = null;
        for (var gi = 0; gi < groups.Count; gi++)
        {
            var g = groups[gi];
            var live = ActiveEngines.IsGroupLive(g, inventory);
            double weightSum = 0, weighted = 0, fuelWeighted = 0;
            var anySpool = false;
            foreach (var idx in g.EnginePartIndices)
            {
                var part = assemblyParts[idx];
                Periapsis.Data.Parts.Modules.ClimbHoldSpec? holdSpec = null;
                var hoverTarget = 0.0;
                if (hover is not null && hover.TryGetValue(part.PartInstanceId, out var hoverHold))
                    (hoverTarget, holdSpec) = hoverHold;
                var hovering = holdSpec is not null;
                if (part.PartName is null || !_partCatalogueByName.TryGetValue(part.PartName, out var def)
                    || !DemoEngineModule.TryParseEngine( // plan 2332 L: a supplied engine's throttle lock reaches the spool too
                        def, part.PartInstanceId, ActiveEngines.IsSecondary(entry.EngineModes, part.PartInstanceId), out var spec)
                    || spec is null
                    || (spec.AccelerationRate is null && spec.DecelerationRate is null && !spec.ThrottleLocked && !hovering))
                    continue;

                var limit = entry.ThrustLimits is { } limits && limits.TryGetValue(part.PartInstanceId, out var l)
                    ? System.Math.Clamp(l, 0.0, 1.0) : 1.0;
                // Plan 1484: an engine with a rotor model winds its own rotor up and down; the thrust is the throttle times the rotor share, the fuel follows the throttle alone.
                if (spec.Rpm is { } rotor)
                {
                    double rpm;
                    if (_engineRpm.TryGetValue(part.PartInstanceId, out var knownRpm))
                        rpm = knownRpm;
                    else
                        rpm = seeding && live && _engineSpoolSeedThrottle > 0.0 ? 1.0 : 0.0; // resumed flight under throttle: already wound up (a fresh launch's first activation starts cold)
                    rpm = Periapsis.Data.Parts.Modules.EngineRotor.NextRpm(rpm, live, 1.0, throttle, rotor.RisePerSecond, rotor.BrakePerSecond, rotor.DrainPerSecond, deltaTime);
                    _engineRpm[part.PartInstanceId] = rpm;
                    var share = Periapsis.Data.Parts.Modules.EngineRotor.ThrustShare(rpm, throttle, rotor.ThrottleCurve) * limit;
                    _engineSpool[part.PartInstanceId] = share;
                    (seen ??= new HashSet<string>(StringComparer.Ordinal)).Add(part.PartInstanceId);
                    anySpool = true;
                    var rotorWeight = spec.Rescaled(part.EngineThrustFactor).MaxThrustNewtons * limit; // plan 2059: the rescaled thrust weighs the engines
                    weightSum += rotorWeight;
                    weighted += rotorWeight * (limit > 0 ? share / limit : 0.0);
                    fuelWeighted += rotorWeight * (live ? Periapsis.Data.Parts.Modules.EngineRotor.ThrustShare(1.0, throttle, rotor.ThrottleCurve) : 0.0);
                    continue;
                }
                // Plan 411: a throttle-locked engine (a solid booster) ignores the throttle; its thrust limiter is the only dial.
                var partThrottle = holdSpec is not null ? holdSpec.Throttle(climbRate, hoverTarget) : throttle; // plan 1464
                var target = live ? (spec.ThrottleLocked ? 1.0 : partThrottle) * limit : 0.0;
                double current;
                if (_engineSpool.TryGetValue(part.PartInstanceId, out var known))
                    current = known;
                else if (seeding)
                    current = live ? _engineSpoolSeedThrottle * limit : 0.0;   // resumed flight: already at target
                else
                    current = 0.0;                                             // newly activated: starts cold
                var next = EngineSpool.Next(current, target, spec.AccelerationRate, spec.DecelerationRate, deltaTime);
                _engineSpool[part.PartInstanceId] = next;
                (seen ??= new HashSet<string>(StringComparer.Ordinal)).Add(part.PartInstanceId);
                anySpool = true;

                var weight = spec.Rescaled(part.EngineThrustFactor).MaxThrustNewtons * limit; // plan 2059
                weightSum += weight;
                weighted += weight * (limit > 0 ? next / limit : 0.0);
                // Plan 225: fuel follows the command, not the rotor: min(output, target) while spooling down.
                fuelWeighted += weight * (limit > 0 ? System.Math.Min(next, target) / limit : 0.0);
            }
            if (!anySpool)
            {
                stamped?.Add(g);
                continue;
            }
            if (stamped is null)
            {
                stamped = new List<ActiveEngines.ThrusterGroup>(groups.Count);
                for (var k = 0; k < gi; k++)
                    stamped.Add(groups[k]);
            }
            var effective = weightSum > 0 ? System.Math.Clamp(weighted / weightSum, 0.0, 1.0) : 0.0;
            stamped.Add(new ActiveEngines.ThrusterGroup(g.Thruster, g.FeedTankIndices, g.EnginePartIndices, g.EnginePushAxes)
            {
                EcRequiredForStep = g.EcRequiredForStep,
                EffectiveThrottle = effective,
                FuelThrottle = weightSum > 0 ? System.Math.Clamp(fuelWeighted / weightSum, 0.0, 1.0) : 0.0,
            });
        }
        _engineSpoolSeeded = true;

        // Engines that left the groups (decoupled, deactivated) forget their state.
        if (_engineSpool.Count > 0)
        {
            List<string>? gone = null;
            foreach (var id in _engineSpool.Keys)
            {
                if (seen is null || !seen.Contains(id))
                    (gone ??= new List<string>()).Add(id);
            }
            if (gone is not null)
                foreach (var id in gone)
                {
                    _engineSpool.Remove(id);
                    _engineRpm.Remove(id);
                }
        }

        // Plan 225: a group with no spooling engine, in a vessel where another group spools, follows the vessel
        // throttle exactly. Left null it would read the session's gate throttle (the largest spooled output) and keep
        // burning at the jet's level after the cut, so it is stamped with the clamped vessel throttle.
        if (stamped is not null)
        {
            for (var k = 0; k < stamped.Count; k++)
            {
                var g = stamped[k];
                if (g.EffectiveThrottle is not null)
                    continue;
                stamped[k] = new ActiveEngines.ThrusterGroup(g.Thruster, g.FeedTankIndices, g.EnginePartIndices, g.EnginePushAxes)
                {
                    EcRequiredForStep = g.EcRequiredForStep,
                    EffectiveThrottle = throttle,
                    FuelThrottle = throttle,
                };
            }
        }
        return stamped ?? groups;
    }

    /// <summary>
    /// Plan 092 <c>[H]</c>: for each activated multi-mode engine of the primary with auto-switch on, apply
    /// <see cref="EngineModes.WantSecondary"/> to the primary mode's jet scale at the current air. Writes the
    /// new modes to the world and rebuilds the thruster. Returns true when any part changed mode.
    /// </summary>
    private bool StepEngineAutoSwitch(Periapsis.Sim.World.WorldVessel entry, ResourceInventory inventory)
    {
        if (_partCatalogueByName is null || entry.AssemblyParts is not { Count: > 0 } parts
            || entry.ActivatedPartIds is not { Count: > 0 } activated)
            return false;

        var conditions = new JetConditions(_lastAir.Mach, _lastAir.DensityRatio);
        Dictionary<string, bool>? next = null;
        foreach (var part in parts)
        {
            if (!activated.Contains(part.PartInstanceId) || part.PartName is null
                || !_partCatalogueByName.TryGetValue(part.PartName, out var def)
                || !EngineModes.TryReadMultiMode(def, out var mm) || mm is null
                || !EngineModes.IsAutoSwitchOn(mm, entry.EngineAutoSwitch, part.PartInstanceId)
                || EngineModes.ListModes(def) is not { Count: 2 } modes)
                continue;

            var primary = modes[0];
            double? scale = null;
            if ((primary.UseVelCurve && primary.VelCurve is not null) || (primary.UseAtmCurve && primary.AtmCurve is not null))
                scale = JetThrust.EngineScale(new JetEngineTerm(1.0,
                    primary.UseVelCurve ? primary.VelCurve : null, primary.UseAtmCurve ? primary.AtmCurve : null, primary.FlowMultCap), conditions);

            var running = ActiveEngines.IsSecondary(entry.EngineModes, part.PartInstanceId);
            var want = EngineModes.WantSecondary(
                running, scale,
                inventory.HasDrainablePropellant(DemoEngineModule.BuildPropellantMix(primary.Propellants, _resourceDensities)),
                inventory.HasDrainablePropellant(DemoEngineModule.BuildPropellantMix(modes[1].Propellants, _resourceDensities)));
            if (want == running)
                continue;
            next ??= entry.EngineModes is null
                ? new Dictionary<string, bool>(StringComparer.Ordinal)
                : new Dictionary<string, bool>(entry.EngineModes, StringComparer.Ordinal);
            if (want)
                next[part.PartInstanceId] = true;
            else
                next.Remove(part.PartInstanceId);
        }

        if (next is null)
            return false;
        World.SetEngineModes(PrimaryVesselIndex, next.Count > 0 ? next : null);
        RecomputeThrusterFromActivated();
        return true;
    }

    private void RecordJetReadouts(IReadOnlyList<ActiveEngines.ThrusterGroup>? groups, ResourceInventory inventory)
    {
        var jets = new List<SimpleThruster>();
        Dictionary<SimpleThruster, double>? jetThrottle = null;
        HashSet<SimpleThruster>? liveJets = null;
        if (groups is not null)
        {
            // Every jet group reports its scale (so vacuum shows why thrust is zero); only live ones draw air.
            foreach (var g in groups)
            {
                if (g.Thruster.JetTerms is not null)
                {
                    jets.Add(g.Thruster);
                    if (g.EffectiveThrottle is { } groupThrottle)
                        (jetThrottle ??= new Dictionary<SimpleThruster, double>())[g.Thruster] = groupThrottle;
                }
            }
            liveJets = new HashSet<SimpleThruster>(
                ActiveEngines.LiveGroups(groups, inventory).Select(g => g.Thruster));
        }
        else if (_thruster?.JetTerms is not null)
        {
            jets.Add(_thruster);
        }
        if (jets.Count == 0)
            return;

        var conditions = new JetConditions(_lastAir.Mach, _lastAir.DensityRatio);
        var terms = new List<JetEngineTerm>();
        var throttle = System.Math.Clamp(_controls.Throttle, 0.0, 1.0);
        var airKgPerUnit = _resourceDensities is not null
            && _resourceDensities.TryGetValue(IntakeAir.ResourceName, out var d) && d > 0 ? d : 0;
        var demand = 0.0;
        foreach (var jet in jets)
        {
            terms.AddRange(jet.JetTerms!);
            var scale = JetThrust.Scale(jet.JetTerms, conditions);
            if (liveJets is not null && !liveJets.Contains(jet))
                continue;
            foreach (var e in jet.PropellantMix)
            {
                if (e.Name == IntakeAir.ResourceName && airKgPerUnit > 0)
                    demand += jet.PropellantMassFlowKgPerSec
                        * (jetThrottle is not null && jetThrottle.TryGetValue(jet, out var jt) ? jt : throttle)
                        * scale * e.MassFraction / airKgPerUnit;
            }
        }

        var (vel, atm, scaleAll) = JetThrust.Breakdown(terms, conditions);
        LastJet = new JetReadout(true, _lastAir.Mach, _lastAir.DensityRatio, vel, atm, scaleAll,
            JetThrust.UncappedScale(terms, conditions));
        LastJetAirDemandUnitsPerSecond = demand;
    }

    /// <summary>
    /// Plan 082: stamp each group that burns electric charge with what this step's burn costs, so it is live only
    /// when the pool can pay for the whole step (<see cref="ActiveEngines.ThrusterGroup.EcRequiredForStep"/>).
    /// Same rate <see cref="ElectricalSystem.StepPool"/> bills afterwards. Groups without EC are returned as they
    /// are, and a craft with none allocates nothing.
    /// </summary>
    private IReadOnlyList<ActiveEngines.ThrusterGroup> WithStepEcCost(
        IReadOnlyList<ActiveEngines.ThrusterGroup> groups, double deltaTime)
    {
        List<ActiveEngines.ThrusterGroup>? stamped = null;
        var throttle = System.Math.Clamp(_controls.Throttle, 0.0, 1.0);
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            if (g.Thruster.ElectricChargePerKg <= 0)
            {
                stamped?.Add(g);
                continue;
            }
            if (stamped is null)
            {
                stamped = new List<ActiveEngines.ThrusterGroup>(groups.Count);
                for (var k = 0; k < i; k++)
                    stamped.Add(groups[k]);
            }
            stamped.Add(new ActiveEngines.ThrusterGroup(g.Thruster, g.FeedTankIndices, g.EnginePartIndices, g.EnginePushAxes)
            {
                EcRequiredForStep = g.Thruster.ElectricChargePerKg * g.Thruster.PropellantMassFlowKgPerSec
                    * (g.FuelThrottle ?? g.EffectiveThrottle ?? throttle) * deltaTime,
                EffectiveThrottle = g.EffectiveThrottle,
                FuelThrottle = g.FuelThrottle,
            });
        }
        return stamped ?? groups;
    }

    /// <summary>Reused per step for <see cref="EngineThrustFractions"/> (no per-step allocation).</summary>
    private readonly Dictionary<string, double> _engineThrustFractions = new(StringComparer.Ordinal);

    /// <summary>
    /// Thrust fraction (0..1) of every engine that burned this step: throttle × the engine's thrust limiter.
    /// Drives engine alternators, whose output is linear in thrust % (owner, measured in the original
    /// 2026-10-07). Engines not burning are absent (no output).
    /// </summary>
    private IReadOnlyDictionary<string, double> EngineThrustFractions(Periapsis.Sim.World.WorldVessel entry)
    {
        _engineThrustFractions.Clear();
        // plan 458: a running rotor engine's alternator makes its charge while the rotor spins (the rotor engines carry no ModuleEngines, so they are not in the burning set).
        foreach (var rotorEngine in _rotorEngineFractions)
            _engineThrustFractions[rotorEngine.Key] = rotorEngine.Value;
        // Plan 1484: the alternator of an engine with a rotor model follows the rotor's speed (the published module asks for charge by the normalised RPM), idling or not.
        foreach (var rotor in _engineRpm)
            _engineThrustFractions[rotor.Key] = rotor.Value;
        if (_burningEnginePartIds.Count == 0)
            return _engineThrustFractions;
        var throttle = System.Math.Clamp(_controls.Throttle, 0.0, 1.0);
        foreach (var id in _burningEnginePartIds)
        {
            if (_engineRpm.ContainsKey(id))
                continue;
            var limit = entry.ThrustLimits is { } limits && limits.TryGetValue(id, out var l) ? l : 1.0;
            // A spooled engine reports what it is actually delivering (plan 092); the rest follow the throttle.
            var fraction = _engineSpool.TryGetValue(id, out var output)
                ? output
                : throttle * System.Math.Clamp(limit, 0.0, 1.0);
            // Plan 369: a jet's alternator follows the thrust it really gives (the air's share; 0 flamed out or in vacuum), not the command.
            if (_jetThrustScale.TryGetValue(id, out var jetScale))
                fraction *= jetScale;
            _engineThrustFractions[id] = fraction;
        }
        return _engineThrustFractions;
    }

    /// <summary>Summed reaction-wheel torque capacity of the primary vessel, cached with the EC snapshot.</summary>
    private Data.Parts.ReactionWheelData.TorquePerAxis _ecWheelCapacity;

    /// <summary>
    /// Reaction-wheel use over the last physics step, 0..1: the largest per-axis ratio of applied wheel
    /// torque to capacity (plan 076). Zero when no torque was applied.
    /// </summary>
    private double WheelDemandFraction()
    {
        if (_ecWheelCapacity.IsZero || _railsWarpStep)
            return 0.0;
        // Plan 370: on rails (no flight session) the torque of the attitude-only step; it was 0 here, so a craft that turned under its wheels
        // in orbit drew no charge until something (a switch to a person and back) put it on physics again.
        var t = _flight?.LastReactionWheelTorqueBodyFrame ?? _railsWheelTorque;
        static double Ratio(double torque, double capacity) =>
            capacity > 0 ? System.Math.Abs(torque) / capacity : 0.0;
        var f = System.Math.Max(Ratio(t.X, _ecWheelCapacity.Pitch),
            System.Math.Max(Ratio(t.Y, _ecWheelCapacity.Yaw), Ratio(t.Z, _ecWheelCapacity.Roll)));
        return System.Math.Min(1.0, f);
    }
    private Vec3 _railsWheelTorque;

    /// <summary>Plan 1693 (harness readout): the reaction-wheel torque of the primary vessel's last step, body frame, N·m (physics or rails coast).</summary>
    public Vec3 LastWheelTorqueBody => _flight?.LastReactionWheelTorqueBodyFrame ?? _railsWheelTorque;

    /// <summary>Plan 1700 (harness readout): the RCS torque of the primary vessel's last physics step, body frame, N·m (zero on rails).</summary>
    public Vec3 LastRcsTorqueBody => _flight?.LastRcsTorqueBodyFrame ?? Vec3.Zero;

    /// <summary>Plan 1693 (harness readout): true when the primary vessel's last step ran in the physics flight (false on rails).</summary>
    public bool PrimaryInPhysics => _flight is { Mode: FlightMode.Physics };
    /// <summary>True during a rails-warp step (plan 1523): reaction wheels draw no charge.</summary>
    private bool _railsWarpStep;
    private int _ecSnapshotTankCount = -1;

    /// <summary>
    /// True when the primary vessel's part list or tank list is not the one the EC snapshot was built
    /// from. Reference and count checks only, so the per-step cost is constant.
    /// </summary>
    private bool EcStructureChanged(Periapsis.Sim.World.WorldVessel entry, ResourceInventory inv) =>
        !ReferenceEquals(entry.AssemblyParts, _ecSnapshotParts) || inv.Tanks.Count != _ecSnapshotTankCount;

    private static readonly IReadOnlyDictionary<string, SolarPanelEntry> EmptySolarPanelDict =
        new Dictionary<string, SolarPanelEntry>(StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<string, Data.Parts.GeneratorEntry> EmptyGeneratorDict =
        new Dictionary<string, Data.Parts.GeneratorEntry>(StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<string, Data.Parts.CommandModuleEntry> EmptyCommandModuleDict =
        new Dictionary<string, Data.Parts.CommandModuleEntry>(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, Data.Parts.WheelMotorEcEntry>? _wheelMotorEcByPartName;

    private IReadOnlyDictionary<string, double>? _electricEngineRatesByPartName;

    /// <summary>EC/s at full thrust per electric engine part name, built once on first use (plan 082).</summary>
    private IReadOnlyDictionary<string, double>? ElectricEngineRatesByPartName =>
        _electricEngineRatesByPartName ??= _partCatalogueByName is { Count: > 0 } catalogue
            ? DemoEngineModule.BuildElectricEngineRates(catalogue, _resourceDensities)
            : null;

    /// <summary>Rover wheel motor EC rates from the part catalogue, built once on first use (plan 076 carried into 077).</summary>
    private IReadOnlyDictionary<string, Data.Parts.WheelMotorEcEntry>? WheelMotorEcByPartName =>
        _wheelMotorEcByPartName ??= _partCatalogueByName is { Count: > 0 } catalogue
            ? Data.Parts.WheelMotorEcData.BuildByPartName(catalogue.Values.ToList())
            : null;

    /// <summary>
    /// Rover drive command magnitude this step, 0..1, for wheel-motor EC draw: |throttle| while the vessel
    /// is a drivable rover, else 0. Braking and steering alone draw nothing ([H], docs/22 §3.5 idleDrain = 0).
    /// </summary>
    private double DriveDemandFraction() =>
        _isDrivable ? System.Math.Clamp(System.Math.Abs(_controls.PitchRate + _controls.Throttle), 0.0, 1.0) : 0.0;

    private static readonly IReadOnlyDictionary<string, Data.Parts.ReactionWheelEcEntry> EmptyReactionWheelEcDict =
        new Dictionary<string, Data.Parts.ReactionWheelEcEntry>(StringComparer.Ordinal);

    /// <summary>Plan 1577: the shade of the primary vessel's panels, re-cast a few times a second (<see cref="SolarPanelShadeCache"/>).</summary>
    private readonly SolarPanelShadeCache _panelShade = new();

    /// <summary>Plan 1577: the primary vessel's panels that another part of the craft shades (panel instance id to the part in the way), as of the last electrical step.</summary>
    public IReadOnlyDictionary<string, string> ShadedPanels => _panelShade.Blocked;

    /// <summary>How many times the primary vessel's panel rays were cast (plan 1577; harness cost readout).</summary>
    public int PanelShadeMeasurements => _panelShade.Measurements;

    /// <summary>Plan 1677: the primary vessel's panels a part covers only in part, with the share of their face that sees the sun.</summary>
    public IReadOnlyDictionary<string, double> PartlyShadedPanels => _panelShade.Result.LitShare;

    private SolarPanelShade.ShadeResult UpdatePanelShade(Periapsis.Sim.World.WorldVessel entry, Vec3 sunDir, double deltaTime)
    {
        using var scope = Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ec.panel-shade");
        _lastSunBodyFrame = sunDir;
        return entry.AssemblyParts is { } parts && _ecSnapshot is { } snapshot
            ? _panelShade.Update(parts, snapshot.VariableGenerators, sunDir, deltaTime, _partExtentsByPartName, _launchClampPartNames, _partHullPoints, TrackedAngleOf,
                entry.DeployStates, _deployedHulls)
            : SolarPanelShade.Clear;
    }

    /// <summary>Plan 1703: the sun direction (body frame, to the sun) the panel shade was last cast with.</summary>
    private Vec3 _lastSunBodyFrame = Vec3.UnitZ;

    /// <summary>
    /// Plan 1703: the rays of the primary vessel's panels toward the sun, as the shade casts them at the last electrical step (the harness overlay draws them; no game
    /// system reads them). Empty when the craft has no panel or no electrical snapshot yet.
    /// </summary>
    public IReadOnlyList<SolarPanelShade.PanelRayFan> PanelShadeRays(double length)
    {
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { } parts || _ecSnapshot is not { } snapshot || snapshot.VariableGenerators.Count == 0)
            return Array.Empty<SolarPanelShade.PanelRayFan>();
        var shapes = SolarPanelShade.BuildShapes(parts, _partExtentsByPartName, _launchClampPartNames, _partHullPoints, entry.DeployStates, _deployedHulls);
        return SolarPanelShade.DebugRays(parts, snapshot.VariableGenerators, _lastSunBodyFrame, shapes, TrackedAngleOf, length);
    }

    /// <summary>Plan 1703: the sun direction in the primary vessel's body frame at the last electrical step (to the sun).</summary>
    public Vec3 SunDirectionBodyFrame => _lastSunBodyFrame;

    /// <summary>
    /// Plan 1703: the primary vessel's centre of mass in the body frame. The head poses the parts rebased to it (<see cref="SimPresentationAdapter"/>), so a body-frame point
    /// of the shade is drawn at its value minus this.
    /// </summary>
    public Vec3 PrimaryCentreOfMassBodyFrame =>
        World.Vessels[PrimaryVesselIndex].AssemblyParts is { } parts && parts.Count > 0
            ? CraftAssembly.AssemblyToBodyPosition(CraftAssembly.ComputeCom(parts))
            : Vec3.Zero;

    /// <summary>Plan 1695: the tracked angle of a primary-vessel panel, which turns its sun-catching surface about its pivot (0 before the panel tracking exists).</summary>
    private double TrackedAngleOf(string partInstanceId) => _panelTracking?.Get(partInstanceId) is { } t ? t.CurrentAngleRadians : 0.0;

    private ResourceInventory StepElectrical(ResourceInventory inventory, double deltaTime)
    {
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is null || entry.AssemblyParts.Count == 0)
            return inventory;
        // Step the pool on the inventory this step produced (after engine and RCS drain), never on
        // the world's copy from before the step: returning that copy refilled every tank the
        // engines and RCS had just drawn from (found in the plan 077 review — engines thrust with
        // full tanks, monopropellant never ran out).
        var inv = inventory;

        // Rebuild the snapshot when missing or when the structure changed (staging, decouple, dock, EVA).
        if (_ecSnapshot is null || EcStructureChanged(entry, inv))
            RebuildEcSnapshot();
        if (_ecSnapshot is null)
            return inventory;

        // Sun direction in body frame.
        Vec3 sunDir;
        Vec3 vesselPosition;
        int sunBodyId;
        if (_flight?.ActivePhysics is { } phys)
        {
            // PhysicsState.Position is relative to the dominant body; shadow, sun distance and sun
            // direction compare against world body positions, so convert (plan 076 review: in the
            // body frame the distance scale read ~5e8 and shadow was never found at physics speed).
            vesselPosition = World.BodyPositions.TryGetValue(phys.DominantBodyId, out var dominantPos)
                ? dominantPos + phys.Position
                : phys.Position;
            sunBodyId = FindSunBodyId();
            sunDir = ElectricalSystem.ComputeSunDirectionBodyFrame(
                World, vesselPosition,
                _attitude is { } a ? a.Orientation : Quat.Identity,
                sunBodyId);
        }
        else
        {
            vesselPosition = Vec3.Zero;
            sunBodyId = FindSunBodyId();
            sunDir = Vec3.UnitZ;
        }

        // Step panel tracking.
        var tracking = _panelTracking ?? PanelTrackingState.BuildInitial(_ecSnapshot, entry.AssemblyParts);

        // Resource converters (fuel cells, plan 195): burn their inputs, hand the charge to the pool.
        var converters = StepConverters(entry, inv, deltaTime, recordReadout: true, IsLandedForHarvest(PrimaryVesselIndex, entry), PrimaryVesselIndex);
        inv = converters.Inventory;

        // Step the pool.
        var shaded = UpdatePanelShade(entry, sunDir, deltaTime);
        var result = ElectricalSystem.StepPool(
            _ecSnapshot, inv, sunDir, tracking, deltaTime,
            World, vesselPosition, sunBodyId, entry.DeployStates, WheelDemandFraction(),
            shadedPanels: shaded.Blocked,
            panelLitShare: shaded.LitShare,
            engineThrustFractions: EngineThrustFractions(entry),
            driveDemandFraction: DriveDemandFraction(),
            drawSuspended: IsClampHeld,
            lightDrawRate: LightDrawRate(entry),
            hibernationSavingRate: HibernationSavingRate(entry),
            converterGenerationRate: converters.EcRate,
            converterDrawRate: converters.EcDrawRate,
            servoDrawRate: _servoDrawRate);

        _panelTracking = tracking;
        LastEcSunDirectionBody = sunDir;
        RecordSunView(vesselPosition, sunBodyId);
        RecordEcRates(result, deltaTime);
        SwitchOffLightsWhenEmpty(PrimaryVesselIndex, IsOutOfPower);
        return result.Inventory;
    }

    /// <summary>
    /// Find the sun body id (root body with no parent). Returns -1 when not found.
    /// </summary>
    private int FindSunBodyId()
    {
        foreach (var body in World.Bodies)
        {
            if (body.ParentId is null)
                return body.Id;
        }
        return -1;
    }

    /// <summary>Step EC on rails (warp, coasting, landed hold) and write the result back (plan 076 Block D).</summary>
    private void ApplyElectricalOnRails(double deltaTime)
    {
        if (UnlimitedPropellant)
            return;
        var railsInv = StepElectricalOnRails(deltaTime);
        if (railsInv is not null)
        {
            World.ReplaceInventory(PrimaryVesselIndex, railsInv);
            // Plan 076 Block E: track when the primary's EC was last advanced.
            World.SetLastEcAdvanceUt(PrimaryVesselIndex, World.UniversalTime);
        }
    }

    /// <summary>
    /// Step EC during rails/warp when no active physics is available.
    /// Uses the vessel's orbital position for sun direction computation.
    /// Plan 076 Block D.
    /// </summary>
    private ResourceInventory? StepElectricalOnRails(double deltaTime)
    {
        // Plan 327: the space-centre hub passes time with no vessel at all (a new game).
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return null;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is null || entry.AssemblyParts.Count == 0)
            return null;
        if (entry.Inventory is not ResourceInventory inv)
            return null;
        if (_ecSnapshot is null || EcStructureChanged(entry, inv))
            RebuildEcSnapshot();
        if (_ecSnapshot is null)
            return null;

        // Compute vessel position from orbital state.
        var vessel = entry.Vessel;
        var bodyId = vessel.DominantBodyId;
        if (!World.BodyPositions.TryGetValue(bodyId, out var bodyPos))
            return null;
        var body = World.Bodies.First(b => b.Id == bodyId);
        var rel = vessel.RelativeState(body.Mu);
        var vesselPosition = bodyPos + rel.Position;

        var sunBodyId = FindSunBodyId();
        if (sunBodyId < 0)
            return null;

        // Sun direction in the body frame, using the held attitude on rails (fixed panels keep their
        // angle; tracking panels turn toward the sun as in flight).
        var sunDir = ElectricalSystem.ComputeSunDirectionBodyFrame(
            World, vesselPosition, _attitude is { } att ? att.Orientation : Quat.Identity, sunBodyId);

        // Step panel tracking (assume on target during warp).
        var tracking = _panelTracking ?? PanelTrackingState.BuildInitial(_ecSnapshot, entry.AssemblyParts);

        // Plan 1141: a rails step of minutes (time warp) is worked in sub-steps of at most MaxEcCatchUpSubStepSeconds, each at the craft's and the bodies' places in the middle of it:
        // one sample of the sun at the end of the step made the whole step lit or dark (a craft that crossed the planet's shadow kept, or lost, a whole step's charge).
        var chunks = System.Math.Max(1, (int)System.Math.Ceiling(deltaTime / MaxEcCatchUpSubStepSeconds));
        var subDt = deltaTime / chunks;
        var endUt = World.UniversalTime;
        double totalGeneration = 0, totalDraw = 0;
        EcStepResult result = default;
        for (var k = 0; k < chunks; k++)
        {
            var stepSunDir = sunDir;
            var stepPosition = vesselPosition;
            double? shareOverride = null;
            double? scaleOverride = null;
            if (chunks > 1)
            {
                var midUt = endUt - deltaTime + (k + 0.5) * subDt;
                var positionsAt = BodyPropagator.ComputePositions(World.Bodies, midUt);
                stepPosition = (positionsAt.TryGetValue(bodyId, out var bpAt) ? bpAt : Vec3.Zero) + TwoBody.StateFromElements(body.Mu, vessel.Elements, midUt).Position;
                stepSunDir = ElectricalSystem.ComputeSunDirectionBodyFrame(World, stepPosition, _attitude is { } att2 ? att2.Orientation : Quat.Identity, sunBodyId);
                shareOverride = SunExposure.At(positionsAt, World.Bodies, stepPosition, sunBodyId);
                scaleOverride = ElectricalSystem.SunDistanceScaleAt(positionsAt, World.Bodies, stepPosition, sunBodyId);
            }
            var converters = StepConverters(entry, inv, subDt, recordReadout: k == chunks - 1, IsLandedForHarvest(PrimaryVesselIndex, entry), PrimaryVesselIndex);
            inv = converters.Inventory;
            var stepShade = UpdatePanelShade(entry, stepSunDir, subDt);
            result = ElectricalSystem.StepPool(
                _ecSnapshot, inv, stepSunDir, tracking, subDt,
                World, stepPosition, sunBodyId, entry.DeployStates, WheelDemandFraction(),
                shadedPanels: stepShade.Blocked,
                panelLitShare: stepShade.LitShare,
                shadowFactorOverride: shareOverride,
                distanceScaleOverride: scaleOverride,
                drawSuspended: IsClampHeld,
                lightDrawRate: LightDrawRate(entry),
                hibernationSavingRate: HibernationSavingRate(entry),
                converterGenerationRate: converters.EcRate,
                converterDrawRate: converters.EcDrawRate,
                servoDrawRate: _servoDrawRate);
            inv = result.Inventory;
            totalGeneration += result.TotalGeneration;
            totalDraw += result.TotalDraw;
            sunDir = stepSunDir;
        }
        if (chunks > 1)
            result = result with { TotalGeneration = totalGeneration, TotalDraw = totalDraw };

        _panelTracking = tracking;
        LastEcSunDirectionBody = sunDir;
        RecordSunView(vesselPosition, sunBodyId);
        RecordEcRates(result, deltaTime);
        SwitchOffLightsWhenEmpty(PrimaryVesselIndex, IsOutOfPower);
        return result.Inventory;
    }

    /// <summary>The primary vessel's EC snapshot (harness readouts; null before the first build).</summary>
    public EcPoolSnapshot? EcSnapshot => _ecSnapshot;

    /// <summary>Per-panel tracking angles of the primary vessel (harness readouts).</summary>
    public PanelTrackingState? EcPanelTracking => _panelTracking;

    /// <summary>Unit sun direction in the vessel body frame at the last electrical step (plan 076).</summary>
    public Vec3 LastEcSunDirectionBody { get; private set; }

    /// <summary>True when the last electrical step found the sun blocked by a body (plan 076).</summary>
    public bool LastEcInShadow { get; private set; }

    /// <summary>The body blocking the sun at the last electrical step, or null when it is in view (plan 077).</summary>
    public int? LastEcOccluderBodyId { get; private set; }

    /// <summary>Plan 1140: the share of the star's disc the vessel saw at the last electrical step, 0 (umbra) to 1 (full sun): the factor the panels were multiplied by.</summary>
    public double LastEcSunShare { get; private set; } = 1.0;

    /// <summary>Sun-distance scale at the last electrical step (1 at the home body's distance, plan 077).</summary>
    public double LastEcDistanceScale { get; private set; } = 1.0;

    private void RecordSunView(Vec3 vesselPosition, int sunBodyId)
    {
        LastEcOccluderBodyId = ElectricalSystem.FindOccluder(World, vesselPosition, sunBodyId);
        LastEcSunShare = SunExposure.At(World.BodyPositions, World.Bodies, vesselPosition, sunBodyId);
        LastEcInShadow = LastEcSunShare <= 0.0;
        LastEcDistanceScale = ElectricalSystem.SunDistanceScale(World, vesselPosition, sunBodyId);
    }

    /// <summary>
    /// How much sun a primary-vessel solar panel gets, for its part window (plan 077, owner 2026-10-08):
    /// its output as a fraction of rated (cosine to the sun × distance scale, so above 1 nearer the sun),
    /// and why it is zero when it is. Null for a part that is not a panel of the primary vessel, or before
    /// the first electrical step.
    /// </summary>
    public SolarPanelExposure? GetSolarPanelExposure(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex != PrimaryVesselIndex || _ecSnapshot is null || World.Vessels.Count <= vesselIndex)
            return null;
        foreach (var gen in _ecSnapshot.VariableGenerators)
        {
            if (gen.PartInstanceId != partInstanceId)
                continue;
            var entry = World.Vessels[vesselIndex];
            var retracted = gen.IsDeployable
                && DeployStateOf(entry, partInstanceId).Phase != Periapsis.Sim.Craft.DeployPhase.Extended;
            var normal = gen.NormalBodyFrame;
            if (gen.IsTracking && _panelTracking?.Get(partInstanceId) is { } t)
                normal = Quat.FromAxisAngle(gen.TrackingAxisBodyFrame, t.CurrentAngleRadians).Rotate(normal);
            var occluded = LastEcSunShare <= 0.0;
            var fraction = retracted ? 0.0
                : ElectricalSystem.PanelSunFraction(normal, LastEcSunDirectionBody, LastEcDistanceScale, occluded) * LastEcSunShare;
            var facingAway = !retracted && !occluded && Vec3.Dot(normal, LastEcSunDirectionBody) <= ElectricalSystem.Epsilon;
            // Plan 1577: another part of the craft is in the way (the panel faces the sun but a ray to it meets that part): no output, and the window names the part.
            string? blockedBy = null;
            var litShare = 1.0;
            if (!retracted && !occluded && !facingAway && _panelShade.Blocked.TryGetValue(partInstanceId, out var blockerId))
            {
                blockedBy = BlockerTitle(entry, blockerId);
                fraction = 0.0;
                litShare = 0.0;
            }
            // Plan 1677: a part covers the panel in part: it makes the share of its face that sees the sun. Plan 1695: the window names the part that covers most of it.
            else if (!retracted && !occluded && !facingAway && _panelShade.Result.LitShare.TryGetValue(partInstanceId, out var lit))
            {
                fraction *= lit;
                litShare = lit;
                if (_panelShade.Result.ShadedBy.TryGetValue(partInstanceId, out var shaderId))
                    blockedBy = BlockerTitle(entry, shaderId);
            }
            // Plan 245: what the panel makes now, the same product the EC step uses (chargeRate x sun fraction).
            return new SolarPanelExposure(fraction, retracted, LastEcOccluderBodyId, facingAway, gen.ChargeRate * fraction, blockedBy, litShare);
        }
        return null;
    }

    /// <summary>Plan 1577: the title of the part that shades a panel (its catalogue title, else its name); an empty text when the part is gone.</summary>
    private string BlockerTitle(Periapsis.Sim.World.WorldVessel entry, string blockerPartId)
    {
        if (entry.AssemblyParts is not { } parts)
            return string.Empty;
        for (var i = 0; i < parts.Count; i++)
        {
            if (!string.Equals(parts[i].PartInstanceId, blockerPartId, StringComparison.Ordinal))
                continue;
            var name = parts[i].PartName ?? string.Empty;
            return _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(name, out var def)
                ? PartNameResolver.ResolveDisplayName(def, Localization)
                : name;
        }
        return string.Empty;
    }

    /// <summary>
    /// Plan 245: the most electric charge a primary-vessel part can draw per second as a reaction wheel (full torque) or
    /// a rover drive motor (full drive), with what it is; null for a part that is neither. Constant draws (probe cores,
    /// lights) are pooled in the EC step; <see cref="GetPartPowerLines"/> (plan 394) lists them per part.
    /// </summary>
    public (string Kind, double MaxEcPerSecond)? GetElectricDrawMax(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex != PrimaryVesselIndex || _ecSnapshot is null)
            return null;
        foreach (var wheel in _ecSnapshot.VariableConsumers)
            if (wheel.PartInstanceId == partInstanceId)
                return ("Reaction wheel", wheel.MaxRate);
        foreach (var motor in _ecSnapshot.DriveMotors)
            if (motor.PartInstanceId == partInstanceId)
                return ("Drive motor", motor.MaxRate);
        return null;
    }

    /// <summary>
    /// The direction a primary-vessel solar panel faces in the vessel body frame, including its sun
    /// tracking turn: what the EC step computes generation from. The renderer turns the model's pivot
    /// to this so the picture matches the power (plan 077). Body frame, not camera-local: the vessel
    /// root's local frame IS the body frame, while the camera-local path mirrored left and right (two
    /// mirror-image 45° panels swapped facings, 2026-10-08). Null when not a primary panel.
    /// </summary>
    public Vec3? GetSolarPanelFacingBody(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex != PrimaryVesselIndex || _ecSnapshot is null)
            return null;
        foreach (var gen in _ecSnapshot.VariableGenerators)
        {
            if (gen.PartInstanceId != partInstanceId)
                continue;
            var normal = gen.NormalBodyFrame;
            if (gen.IsTracking && _panelTracking?.Get(partInstanceId) is { } t)
                normal = Quat.FromAxisAngle(gen.TrackingAxisBodyFrame, t.CurrentAngleRadians).Rotate(normal);
            return normal.Normalized;
        }
        return null;
    }

    private void RecordEcRates(EcStepResult result, double deltaTime)
    {
        IsEcDepleted = result.Depleted;
        if (deltaTime <= 0)
            return;
        LastEcGenerationRate = result.TotalGeneration / deltaTime;
        LastEcDrawRate = result.TotalDraw / deltaTime;
    }

    /// <summary>EC generation rate (EC/s) over the last electrical step, before clamping to the pool (plan 076).</summary>
    public double LastEcGenerationRate { get; private set; }

    /// <summary>EC draw rate (EC/s) over the last electrical step, before clamping to the pool (plan 076).</summary>
    public double LastEcDrawRate { get; private set; }

    /// <summary>
    /// True when the EC pool was fully depleted at the last electrical step (plan 076 Block C).
    /// When depleted, reaction wheels have no torque authority (draw goes to 0, proportional sharing
    /// gives every consumer a 0 fraction).
    /// </summary>
    public bool IsEcDepleted { get; private set; }

    /// <summary>
    /// True when the primary vessel HAS charge storage and it ran dry at the last electrical step: reaction
    /// wheels then give no torque and rover motors no drive (plan 076, owner 2026-10-07). A vessel with no
    /// storage at all is not "out of power" here — test fixtures and craft without an EC system keep their
    /// behaviour [H]. Enforced from the plan 077 review; until then nothing read the depletion flag.
    /// </summary>
    public bool IsOutOfPower => IsEcDepleted && _ecSnapshot is { TotalCapacity: > 0 };

    // ── Plan 076 Block E: per-vessel EC catch-up ────────────────────────────

    /// <summary>
    /// Integrate EC for a vessel from <paramref name="fromUt"/> to <paramref name="toUt"/> using
    /// sub-steps of at most <see cref="MaxEcCatchUpSubStepSeconds"/>. Uses the vessel's orbital
    /// position at each sub-step for sun direction, and computes body positions at each sub-step
    /// for accurate shadow and distance checks. Writes the resulting inventory back to the world.
    /// Plan 076 Block E.
    /// </summary>
    private void CatchUpEcForVessel(int vesselIndex, double fromUt, double toUt)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return;
        if (World.Vessels[vesselIndex].Kind == VesselKind.GroundFixture)
            return;
        if (toUt <= fromUt)
            return;

        var entry = World.Vessels[vesselIndex];
        if (entry.AssemblyParts is null || entry.AssemblyParts.Count == 0)
            return;
        if (entry.Inventory is not ResourceInventory inventory)
            return;

        // Build an EC snapshot for this vessel using the session's part catalogues.
        var snapshot = BuildEcSnapshotForVessel(entry);
        if (snapshot is null)
            return;

        var sunBodyId = FindSunBodyId();
        if (sunBodyId < 0)
            return;

        var body = World.Bodies.First(b => b.Id == entry.Vessel.DominantBodyId);
        var mu = body.Mu;
        var elements = entry.Vessel.Elements;
        var attitude = entry.Attitude ?? Quat.Identity;
        var tracking = PanelTrackingState.BuildInitial(snapshot, entry.AssemblyParts);
        if (entry.PanelAngles is { } savedAngles)
        {
            foreach (var gen in snapshot.VariableGenerators)
            {
                if (gen.IsTracking && savedAngles.TryGetValue(gen.PartInstanceId, out var savedAngle))
                    tracking.SetAngle(gen.PartInstanceId, savedAngle);
            }
        }
        var currentInventory = inventory;

        var remaining = toUt - fromUt;
        var currentUt = fromUt;
        var lastDepleted = false;
        var catchUpShade = SolarPanelShade.Clear;
        SolarPanelShade.Shapes? catchUpShapes = null;
        var catchUpShadeSun = Vec3.Zero;
        var catchUpShadeDone = false;

        while (remaining > 1e-9)
        {
            var subDt = System.Math.Min(remaining, MaxEcCatchUpSubStepSeconds);
            var subUt = currentUt + subDt;

            // Compute body positions at this sub-step UT for accurate shadow/distance.
            var bodyPositions = BodyPropagator.ComputePositions(World.Bodies, subUt);

            // Vessel position from orbital elements at sub-step UT.
            var relState = TwoBody.StateFromElements(mu, elements, subUt);
            var vesselPos = (bodyPositions.TryGetValue(entry.Vessel.DominantBodyId, out var bp) ? bp : Vec3.Zero) + relState.Position;

            // Sun direction in body frame.
            var sunDir = ElectricalSystem.ComputeSunDirectionBodyFrame(World, vesselPos, attitude, sunBodyId);

            // Plan 1577: part shade, cast again only when the sun has moved on the craft by about 2 degrees.
            if (!catchUpShadeDone || Vec3.Dot(catchUpShadeSun, sunDir) < System.Math.Cos(0.035))
            {
                if (snapshot.VariableGenerators.Count > 0 && entry.AssemblyParts.Count > 1 && (_partExtentsByPartName is not null || _partHullPoints is not null))
                {
                    catchUpShapes ??= SolarPanelShade.BuildShapes(entry.AssemblyParts, _partExtentsByPartName, _launchClampPartNames, _partHullPoints, entry.DeployStates, _deployedHulls);
                    catchUpShade = SolarPanelShade.Compute(entry.AssemblyParts, snapshot.VariableGenerators, sunDir, catchUpShapes);
                }
                catchUpShadeSun = sunDir;
                catchUpShadeDone = true;
            }

            // Shadow and distance from body positions at sub-step UT (override StepPool's world-based computation).
            var sunShare = SunExposure.At(bodyPositions, World.Bodies, vesselPos, sunBodyId);
            var distScale = ElectricalSystem.SunDistanceScaleAt(bodyPositions, World.Bodies, vesselPos, sunBodyId);

            // Plan 195: running fuel cells burn per sub-step, so a long jump stops when the fuel or the room does.
            var converters = StepConverters(entry, currentInventory, subDt, recordReadout: false, IsLandedForHarvest(vesselIndex, entry), vesselIndex, catchUp: true);
            currentInventory = converters.Inventory;

            var result = ElectricalSystem.StepPool(
                snapshot, currentInventory, sunDir, tracking, subDt,
                World, vesselPos, sunBodyId, entry.DeployStates,
                wheelDemandFraction: 0.0,
                shadowFactorOverride: sunShare,
                distanceScaleOverride: distScale,
                drawSuspended: vesselIndex == PrimaryVesselIndex && IsClampHeld,
                lightDrawRate: LightDrawRate(entry),
                hibernationSavingRate: HibernationSavingRate(entry),
                converterGenerationRate: converters.EcRate,
            converterDrawRate: converters.EcDrawRate,
                shadedPanels: catchUpShade.Blocked,
                panelLitShare: catchUpShade.LitShare);

            currentInventory = result.Inventory;
            lastDepleted = result.Depleted;
            currentUt = subUt;
            remaining -= subDt;
        }

        // Write the resulting inventory back to the world.
        World.ReplaceInventory(vesselIndex, currentInventory);
        World.SetLastEcAdvanceUt(vesselIndex, toUt);
        // Plan 121: lights go out when the pool ran dry (a vessel with no charge storage is not judged).
        SwitchOffLightsWhenEmpty(vesselIndex, lastDepleted && snapshot.TotalCapacity > 0);
    }

    /// <summary>
    /// Build an EC pool snapshot for a vessel (not necessarily the primary) using the session's
    /// part catalogues. Returns null when the vessel has no EC-relevant parts. Plan 076 Block E.
    /// </summary>
    private EcPoolSnapshot? BuildEcSnapshotForVessel(Periapsis.Sim.World.WorldVessel entry)
    {
        if (entry.AssemblyParts is null || entry.AssemblyParts.Count == 0)
            return null;
        if (entry.Inventory is not ResourceInventory inv)
            return null;

        var emptySolar = EmptySolarPanelDict;
        var emptyGen = EmptyGeneratorDict;
        var emptyCmd = EmptyCommandModuleDict;
        var emptyRw = EmptyReactionWheelEcDict;

        return ElectricalSystem.BuildSnapshot(
            entry.AssemblyParts,
            inv,
            SolarFor(entry.AssemblyParts),
            _generatorsByPartName ?? emptyGen,
            _commandModulesByPartName ?? emptyCmd,
            _reactionWheelEcByPartName ?? emptyRw,
            _alternatorsByPartName,
            _sasModulesByPartName,
            _activeRadiatorsByPartName,
            WheelMotorEcByPartName,
            ElectricEngineRatesByPartName,
            entry.BrokenParts);
    }

    /// <summary>
    /// Catch up all vessels' EC to the current world UT. Called before save and during periodic
    /// warp ticks. Skips vessels whose last-advanced UT is already current. Plan 076 Block E.
    /// </summary>
    private void CatchUpAllVesselsEc(double currentUt)
    {
        if (UnlimitedPropellant)
            return;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var entry = World.Vessels[i];
            if (entry.Kind == VesselKind.GroundFixture)
                continue;
            var lastUt = entry.LastEcAdvanceUt;
            if (lastUt is null)
            {
                // First time seeing this vessel — baseline at current UT (no catch-up).
                World.SetLastEcAdvanceUt(i, currentUt);
                continue;
            }
            if (currentUt <= lastUt.Value)
                continue;
            CatchUpEcForVessel(i, lastUt.Value, currentUt);
        }
    }

    /// <summary>
    /// Initialise per-vessel EC tracking on the first Step after construction or load.
    /// Sets the last-advanced UT for every vessel that doesn't already have one.
    /// Plan 076 Block E.
    /// </summary>
    private void InitialiseEcCatchUp()
    {
        if (_ecCatchUpInitialised)
            return;
        _ecCatchUpInitialised = true;
        var ut = World.UniversalTime;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (World.Vessels[i].LastEcAdvanceUt is null)
                World.SetLastEcAdvanceUt(i, ut);
        }
        _lastUnfocusedEcCatchUpUt = ut;
    }

    /// <summary>
    /// Called when the primary vessel changes (host switches focus to another vessel).
    /// Catches up the new primary from its last-advanced UT to the current UT.
    /// Plan 076 Block E.
    /// </summary>
    public void OnVesselSwitched()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        var entry = World.Vessels[PrimaryVesselIndex];
        var lastUt = entry.LastEcAdvanceUt;
        var currentUt = World.UniversalTime;
        if (lastUt is not null && currentUt > lastUt.Value)
            CatchUpEcForVessel(PrimaryVesselIndex, lastUt.Value, currentUt);
        else
            World.SetLastEcAdvanceUt(PrimaryVesselIndex, currentUt);
    }

    /// <summary>
    /// Plan 2371: the rails record of an unpacked piece. A radial or nearly radial state (a piece dropping straight down) has no conic, and
    /// <see cref="PhysicsState.ToRails"/> threw for it and ended the flight; this writes it with the smallest tangential nudge instead.
    /// </summary>
    private RailsVessel PieceRails(int index, PhysicsState phys, BodyRecord body) =>
        phys.ToRailsAllowingRadial(body.Mu, World.Vessels[index].Vessel.Name);

    private static bool CanFormRails(PhysicsState? phys)
    {
        if (phys is not { } state)
            return false;
        if (state.Velocity.SqrMagnitude == 0)
            return false;
        return Vec3.Cross(state.Position, state.Velocity).SqrMagnitude > 0;
    }

    private static Quat SeedAttitude(
        SimWorld world,
        PhysicsState? physicsOverride = null,
        bool padSpawn = false,
        Vec3? noseBodyFixed = null,
        Vec3? craftDownBody = null)
    {
        if (world.Vessels.Count == 0)
            return Quat.Identity;

        Vec3 position;
        Vec3 velocity;
        if (physicsOverride is { } phys)
        {
            position = phys.Position;
            velocity = phys.Velocity;
        }
        else
        {
            var vessel = world.Vessels[0].Vessel;
            var body = FindBody(world, vessel.DominantBodyId);
            var rel = vessel.RelativeState(body.Mu);
            position = rel.Position;
            velocity = rel.Velocity;
        }

        // A runway spawn stands the craft level on its own up, nose along the strip (plan 088).
        // Craft up is assembly +Y (body +Z), the axis a rocket stands on, unless its wheels, gear or
        // legs point elsewhere (craftDownBody; null when they agree with assembly -Y). Radial-out is
        // that up, and the craft's rolling direction (body -Y for a plane, whose nose is assembly +Z)
        // is the strip direction. See SurfaceSpawnAttitude. Taken before the pad branch because it is
        // still a zero-velocity surface spawn and would otherwise be stood on its tail like a rocket.
        if (noseBodyFixed is { } noseFixed && noseFixed.SqrMagnitude > 0 && position.SqrMagnitude > 0)
        {
            // CORRECTION (plan 219): the strip direction is body-fixed and position is inertial. They were compared
            // directly, which is right only while the body's rotation angle is 0 (every world used to start at UT 0).
            // A world created at the daylight UT spawned runway craft yawed off the strip, so they tipped over.
            var noseBody = FindBody(world, physicsOverride?.DominantBodyId ?? world.Vessels[0].Vessel.DominantBodyId);
            var nose = BodyFixedFrame.ToInertial(noseFixed, noseBody.RotationAngleAt(world.UniversalTime));
            var radialOut = position.Normalized;
            // Project any radial component out of the requested heading so the craft is exactly
            // level however the caller measured the strip's direction.
            var level = nose - radialOut * Vec3.Dot(nose, radialOut);
            if (level.SqrMagnitude > 1e-12)
                return SurfaceSpawnAttitude.Compute(radialOut, level, craftDownBody);
        }

        // Pad rest has a real ω×r, but the nose still points radial-out — not along
        // the ground track that LookRotation(velocity) would pick.
        if (padSpawn || velocity.SqrMagnitude == 0)
        {
            if (position.SqrMagnitude == 0)
                return Quat.Identity;
            return FlightControls.LookRotation(position, SurfaceSpawnAttitude.PadUpHint);
        }

        var upHint = position.SqrMagnitude > 0 ? position : Vec3.UnitY;
        return FlightControls.LookRotation(velocity, upHint);
    }

    private static BodyRecord FindBody(SimWorld world, int id)
    {
        // Plan 1556: indexed; the interface enumerator was an object made for every lookup, and a step looks bodies up many times.
        var bodies = world.Bodies;
        for (var i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].Id == id)
                return bodies[i];
        }

        throw new InvalidOperationException($"Unknown body id {id}.");
    }

    private static bool HasAnyEphemeris(IReadOnlyList<BodyRecord> bodies)
    {
        for (var i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].Ephemeris is not null)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Stock KSP PART <c>mass</c> is in tonnes; the sim uses kg throughout.
    /// Returns a new catalogue with <c>mass × 1000</c> on every definition.
    // ─── Plan 042: Facility collision seam ───────────────────────────────────
    // Everything crossing this seam is body-fixed (rotating) and in metres.
    // PhysicsState holds position/velocity in inertial axes; conversion happens
    // here at the boundary via BodyFixedFrame.FromInertial / ToInertial.

    /// <summary>
    /// Whether the facility collision tree is complete and ready to answer queries.
    /// When false, <see cref="ReportFacilityContacts"/> stores nothing — "not built yet"
    /// must not be treated as "no obstacle".
    /// </summary>
    public bool FacilityCollisionReady { get; set; }

    /// <summary>
    /// The active vessel's collision spheres in body-fixed (rotating) sim metres,
    /// for the current pose. Centres are relative to the vessel's centre of mass.
    /// Unity sweeps these against the facility collision layer each frame.
    /// Returns an empty list when no primary vessel exists or no parts are loaded.
    /// </summary>
    private IReadOnlyList<CraftAssemblyPart>? _collisionShapeParts;
    private IReadOnlyList<CollisionSphere>? _collisionShapeSpheres;

    public IReadOnlyList<CollisionSphere> GetVesselCollisionSpheres()
    {
        if (!TryPrimaryPhys(out var phys, out var body))
            return Array.Empty<CollisionSphere>();

        if (World.Vessels.Count <= PrimaryVesselIndex)
            return Array.Empty<CollisionSphere>();

        var entry = World.Vessels[PrimaryVesselIndex];
        var parts = entry.AssemblyParts;
        if (parts is null || parts.Count == 0)
            return Array.Empty<CollisionSphere>();

        // Pass the part-extent map — the same one MomentOfInertia uses. Without it the derivation
        // has no idea how big any part is and falls back to a single craft-sized sphere; with it,
        // each part gets a bounding sphere from its real DragCube.Extent.
        // Plan 401: derived once per part list (a list is replaced, never edited, when the craft changes).
        IReadOnlyList<CollisionSphere> spheres;
        if (ReferenceEquals(_collisionShapeParts, parts) && _collisionShapeSpheres is not null)
            spheres = _collisionShapeSpheres;
        else
        {
            (spheres, _) = VesselCollisionShape.Derive(parts, partExtentsByPartName: _partExtentsByPartName);
            _collisionShapeParts = parts;
            _collisionShapeSpheres = spheres;
        }
        // Plan 332: an extended panel, antenna or radiator carries colliders that follow its deploy state.
        return WithDeployableColliders(spheres, parts);
    }

    /// <summary>
    /// The spheres the presentation layer sweeps against facility and terrain colliders: every
    /// part except the wheels and legs (plan 068). Those meet the ground through the contact probe
    /// and their suspension; a leg's bounding sphere (r = 1.63 m on the large stock leg) reaches far
    /// below its foot, and sweeping it pushed a lander resting on its legs back up every step, so
    /// the legs flickered in and out of contact. Roofs, where wheels have no contact (Risk 7), are
    /// then held by the rigid parts. While the vessel rests on its suspension the rigid spheres are
    /// also trimmed so none reaches below the ground (see the body).
    /// </summary>
    public IReadOnlyList<CollisionSphere> GetFacilityCollisionSpheres()
    {
        var rigid = RigidCollisionSpheres();
        if (FacilitySweepFloor() is not { } floor || !TryPrimaryPhys(out var phys, out var body))
            return rigid;
        var up = phys.Position.Normalized;
        var shrunk = new List<CollisionSphere>(rigid.Count);
        foreach (var sphere in rigid)
        {
            var lowest = VesselCollisionShape.LowestPointAlong(sphere, EffectiveAttitude, up);
            var radius = lowest < floor ? sphere.RadiusMetres - (floor - lowest) : sphere.RadiusMetres;
            if (radius > 0.05)
                shrunk.Add(sphere with { RadiusMetres = radius });
        }

        return shrunk.Count > 0 ? shrunk : rigid;
    }

    /// <summary>
    /// Plan 737: the lowest height (m, along up, relative to the centre of mass; negative) a rigid part of a landed ground-contact vessel may reach in the
    /// facility sweep, or null when the vessel is not resting on its suspension. See <see cref="GetFacilityCollisionSpheres"/>.
    /// </summary>
    public double? FacilitySweepFloor()
    {
        if (!IsGroundContactVessel || !IsLanded || IsCrashed || !TryPrimaryPhys(out var phys, out var body)
            || phys.Position.SqrMagnitude == 0 || body.EquatorialRadius is not > 0)
            return null;

        // Resting on its suspension: no rigid sphere may reach lower than FacilitySweepGroundMargin
        // above the ground the wheels stand on. The spheres are bounding spheres, far fatter than
        // the part (a rover's fuel-tank body: r = 1.32 m, reaching 0.23 m below the ground under
        // a CoM held 1.03 m up), and at the runway threshold slab, whose top is at ground level,
        // that overhang hit its edge as a wall (reported in manual testing). Shrinking the radius
        // keeps walls and buildings solid; a body that really sinks is still caught by the
        // contact path's rigid-touch check, which uses the unshrunk spheres.
        var theta = body.RotationAngleAt(phys.UniversalTime);
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(BodyFixedFrame.FromInertial(phys.Position, theta));
        var height = phys.Position.Magnitude - SurfaceQuery.ContactRadius(body, ElevationSampler, lat, lon);
        return -(height - FacilitySweepGroundMargin);
    }

    private IReadOnlyList<CraftAssemblyPart>? _sweepSampleParts;
    private Vec3 _sweepSampleCom;
    private readonly Dictionary<string, (Vec3[] Points, double Radius)?> _sweepSamples = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 737: the narrow phase of the facility sweep. The sample spheres (centres in the assembly frame relative to the centre of mass, the convention of
    /// <see cref="CollisionSphere.CentreBodyMetres"/>) that cover the surface of a part's real box, so the sweep tests the part by its shape and not by its
    /// bounding sphere (up to 0.7 m beyond the hull). Built on first use per part and kept until the part list is replaced.
    /// </summary>
    public bool TryGetFacilitySweepSamples(string partInstanceId, out Vec3[] points, out double radius)
    {
        points = Array.Empty<Vec3>();
        radius = 0;
        var parts = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].AssemblyParts : null;
        if (parts is null || _partExtentsByPartName is null)
            return false;
        if (!ReferenceEquals(_sweepSampleParts, parts))
        {
            _sweepSamples.Clear();
            _sweepSampleParts = parts;
            _sweepSampleCom = CraftAssembly.ComputeCom(parts);
        }
        if (!_sweepSamples.TryGetValue(partInstanceId, out var cached))
        {
            cached = null;
            var com = _sweepSampleCom;
            foreach (var p in parts)
            {
                if (p.PartInstanceId != partInstanceId)
                    continue;
                if (p.PartName is { } name && Data.Parts.PartExtentKey.TryGet(_partExtentsByPartName, name, p.Variant, p.B9Key, out var cube))
                {
                    var rot = p.LocalPose.Rotation;
                    var centre = p.LocalPose.Position + rot.Rotate(p.Flipped(new Vec3(cube.Centre.X, cube.Centre.Y, cube.Centre.Z))) - com;
                    var half = new Vec3(cube.Extent.X * 0.5, cube.Extent.Y * 0.5, cube.Extent.Z * 0.5);
                    cached = PartSweepSamples.Build(centre, rot.Rotate(Vec3.UnitX), rot.Rotate(Vec3.UnitY), rot.Rotate(Vec3.UnitZ), half);
                }
                break;
            }
            _sweepSamples[partInstanceId] = cached;
        }
        if (cached is not { } c)
            return false;
        points = c.Points;
        radius = c.Radius;
        return true;
    }

    /// <summary>Clearance (m) the facility sweep keeps between a landed ground-contact vessel's rigid spheres and the ground.</summary>
    public const double FacilitySweepGroundMargin = 0.1;

    /// <summary>
    /// Every collision sphere except the wheels' and legs' (plan 068): those meet the ground through
    /// the contact probe, and a leg's bounding sphere (r = 1.63 m on the large stock leg) reaches far
    /// below its foot.
    /// </summary>
    private IReadOnlyList<CollisionSphere> RigidCollisionSpheres()
    {
        var spheres = GetVesselCollisionSpheres();
        if (_wheelParts is not { Count: > 0 } wheels)
            return spheres;
        var ids = new HashSet<string>(wheels.Select(w => w.PartInstanceId), StringComparer.Ordinal);
        var rigid = spheres.Where(s => s.PartInstanceId is null || !ids.Contains(s.PartInstanceId)).ToList();
        return rigid.Count > 0 ? rigid : spheres;
    }

    private IReadOnlyList<ObstacleContact>? _pendingFacilityContacts;

    // Plan 044: the supporting-surface radius reported by the probe's downward cast.
    // null = did not measure (probe not running — map view, geometry not built).
    // 0 = measured, nothing below (craft is in flight over terrain).
    // > 0 = measured, a facility surface is supporting the craft.
    private double? _pendingSupportRadius;
    private bool _supportReported;

    /// <summary>
    /// Report facility contacts measured by the presentation layer against last frame's pose
    /// (plan 042b Block 2). They are <b>stored, not applied</b>: <see cref="Step"/> consumes them at
    /// its head, ahead of <see cref="ApplySurfaceHold"/>, so the surface hold sees the corrected pose
    /// rather than overwriting it. All contacts must be in body-fixed (rotating) sim metres.
    ///
    /// <para>When <paramref name="collisionReady"/> is false, nothing is stored — "not built yet" is
    /// not "no obstacle". Reporting replaces any contacts not yet consumed, so a stale set is never
    /// applied twice.</para>
    /// </summary>
    public void ReportFacilityContacts(
        IReadOnlyList<ObstacleContact> contacts,
        bool collisionReady)
    {
        if (!collisionReady)
            return;

        _pendingFacilityContacts = contacts is { Count: > 0 } ? contacts : null;

        // "Measured, nothing touching" and "did not measure" are different answers, and only the
        // first one means the craft has left the surface it was resting on. The probe does not
        // measure at all in map view or before the collision geometry is built; treating that
        // silence as a departure would drop a roof-resting craft the moment the player pressed M.
        _facilityContactsReported = true;
    }

    /// <summary>
    /// Whether <see cref="ReportFacilityContacts"/> was called since the last step. Distinguishes a
    /// measured "nothing touching" from no measurement at all — see that method's remarks.
    /// </summary>
    private bool _facilityContactsReported;

    /// <summary>
    /// Report the supporting surface found by the probe's downward cast (plan 044 Block 2).
    /// Called every frame the probe runs. <paramref name="radiusMetres"/> is the body-fixed radius
    /// of the hit point, or null when nothing was below the craft.
    ///
    /// <para>Not calling this method at all (map view, geometry not built) leaves the recorded
    /// surface untouched — silence is not evidence of departure.</para>
    /// </summary>
    public void ReportSupportingSurface(double? radiusMetres)
    {
        _pendingSupportRadius = radiusMetres;
        _supportReported = true;
    }

    /// <summary>
    /// Apply and clear whatever <see cref="ReportFacilityContacts"/> last stored. Called once per
    /// <see cref="Step"/>, at its head. Clearing is unconditional: a contact measured against a pose
    /// the vessel has already left must not be reapplied on a later step.
    ///
    /// <para>The resolution works entirely in body-fixed frame. Velocity is body-relative
    /// (inertial minus surface co-rotation ω×r). Position and velocity are converted together.
    /// Corrections from multiple contacts are accumulated, not overwritten.</para>
    /// </summary>
    private void ConsumePendingFacilityContacts()
    {
        var contacts = _pendingFacilityContacts;
        var reported = _facilityContactsReported;
        _pendingFacilityContacts = null;
        _facilityContactsReported = false;

        // Plan 044: consume the support surface report. The resting surface is whatever the probe's
        // downward cast currently finds — no timer, no quiet-step counter. "Did not measure" (probe
        // not running) leaves the surface untouched; "measured, nothing there" clears it.
        var supportReported = _supportReported;
        var supportRadius = _pendingSupportRadius;
        _pendingSupportRadius = null;
        _supportReported = false;

        // A wreck is inert and pinned where it crashed (plan 062): its support cast starts inside the
        // surface it hit and sees nothing, which would drop a roof wreck to the terrain.
        if (supportReported && !IsCrashed)
        {
            _restingSurfaceRadiusMetres = supportRadius ?? 0.0;
        }

        // No contact measurement this step (map view, geometry not built, no craft) — skip contact
        // resolution. The support surface was already consumed above.
        if (!reported)
            return;

        if (contacts is null || contacts.Count == 0)
            return;

        // A crashed vessel is inert; the surface hold owns it. Landed is NOT excluded (042b Block 4):
        // a rover is landed by definition, and excluding it is what made rover collision unreachable.
        if (IsCrashed)
            return;

        if (!TryPrimaryPhys(out var phys, out var body))
            return;

        var thetaNow = body.RotationAngleAt(UniversalTime);

        var posBodyFixed = BodyFixedFrame.FromInertial(phys.Position, thetaNow);

        var surfaceVelocity = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod);
        var vRelativeInertial = phys.Velocity - surfaceVelocity;
        var vBodyFixed = BodyFixedFrame.FromInertial(vRelativeInertial, thetaNow);

        var localUp = posBodyFixed.Magnitude > 1e-9
            ? posBodyFixed.Normalized
            : Vec3.UnitZ;

        UpdateGroundedAndWheeledClassification();

        var tangentialOnly = _isDrivable;

        // Plan 442: a person outside who strikes a vessel or a building above the stumble speed goes limp (a fatal speed is the crash rule's below).
        if (PrimaryKind == Periapsis.Sim.World.VesselKind.Eva)
        {
            var evaClosing = 0.0;
            foreach (var c in contacts)
                evaClosing = System.Math.Max(evaClosing, -Vec3.Dot(vBodyFixed, c.NormalBodyFixed));
            EvaStruck(evaClosing, vBodyFixed, posBodyFixed, EffectiveAttitude.Rotate(Vec3.UnitZ), EvaRagdollSettings.StumbleSpeed);
        }

        var correctedPos = posBodyFixed;
        var correctedV = vBodyFixed;
        var anyCrash = false;
        var anyTouchdown = false;
        var touchdownSurfaceRadius = 0.0;

        // Plan 062: when part data is available, the cascade decides crash vs survival.
        // Run once per step on the contact with the highest closing speed, before the
        // per-contact scalar resolver loop.
        var useCascade = HasPartDataForImpact();
        if (useCascade && contacts.Count > 0)
        {
            // Find the contact with the highest closing speed.
            var bestIndex = 0;
            var bestClosingSpeed = 0.0;
            for (var ci = 0; ci < contacts.Count; ci++)
            {
                var cs = -Vec3.Dot(vBodyFixed, contacts[ci].NormalBodyFixed);
                if (cs > bestClosingSpeed)
                {
                    bestClosingSpeed = cs;
                    bestIndex = ci;
                }
            }

            if (bestClosingSpeed > 0)
            {
                var bestContact = contacts[bestIndex];
                var spheres = GetVesselCollisionSpheres();
                var angularVel = AngularVelocity;
                var impactResult = ResolveImpactCascade(
                    spheres, vBodyFixed, angularVel, bestContact.NormalBodyFixed,
                    ImpactFrame.BodyFixed);

                if (impactResult.Verdict == ImpactVerdict.Total)
                {
                    // Total: crash. Record the impact and skip the scalar resolver.
                    double totalMaxSpeed = 0;
                    foreach (var entry in impactResult.Destroyed)
                        if (entry.ClosingSpeed > totalMaxSpeed) totalMaxSpeed = entry.ClosingSpeed;
                    var msg = FormatImpactMessage(impactResult.Destroyed);
                    _lastImpact = (UniversalTime, totalMaxSpeed, impactResult.Destroyed, msg);
                    // The scalar loop below still applies the position correction; anyCrash
                    // makes the crashed branch after it run even when no contact pushed back.
                    anyCrash = true;
                }

                if (impactResult.Verdict == ImpactVerdict.Partial)
                {
                    // ApplyImpactResult formats the message before RemoveParts, then rebuilds flight.
                    // Pieces knocked off onto a roof rest on it; off a wall they drop to the terrain.
                    var upBodyFixed = posBodyFixed.SqrMagnitude > 0 ? posBodyFixed.Normalized : Vec3.UnitY;
                    var roofRadius = Vec3.Dot(bestContact.NormalBodyFixed, upBodyFixed) > 0.7
                        ? bestContact.PointBodyFixed.Magnitude
                        : 0.0;
                    ApplyImpactResult(impactResult, phys, body, previousUniversalTime: null, roofRadius);
                    anyTouchdown = true;
                    // Refresh phys from the rebuilt flight state for the scalar resolver loop.
                    if (TryPrimaryPhys(out var newPhys, out _))
                    {
                        phys = newPhys;
                        var newTheta = body.RotationAngleAt(newPhys.UniversalTime);
                        posBodyFixed = BodyFixedFrame.FromInertial(newPhys.Position, newTheta);
                        var newSurfaceVel = BodyFixedFrame.SurfaceVelocity(newPhys.Position, body.RotationPeriod);
                        vBodyFixed = BodyFixedFrame.FromInertial(newPhys.Velocity - newSurfaceVel, newTheta);
                        correctedPos = posBodyFixed;
                        correctedV = vBodyFixed;
                    }
                }
            }
        }

        foreach (var contact in contacts)
        {
            var stateBodyFixed = new PhysicsState(
                phys.DominantBodyId,
                correctedPos,
                correctedV,
                phys.UniversalTime,
                phys.Mass);

            var (corrected, outcome) = ObstacleContactResolution.Resolve(
                stateBodyFixed,
                contact,
                LandSpeedThresholdMetresPerSecond,
                localUp);

            if (outcome == ObstacleContactOutcome.None)
                continue;

            if (tangentialOnly)
            {
                var posCorrection = corrected.Position - stateBodyFixed.Position;
                var velCorrection = corrected.Velocity - stateBodyFixed.Velocity;
                correctedPos = stateBodyFixed.Position
                    + (posCorrection - localUp * Vec3.Dot(posCorrection, localUp));
                correctedV = stateBodyFixed.Velocity
                    + (velCorrection - localUp * Vec3.Dot(velCorrection, localUp));
            }
            else
            {
                correctedPos = corrected.Position;
                correctedV = corrected.Velocity;
            }

            if (outcome == ObstacleContactOutcome.Crashed)
                anyCrash = true;

            var normalDotUp = Vec3.Dot(contact.NormalBodyFixed, localUp);
            if (normalDotUp >= 0.866)
            {
                anyTouchdown = true;
                var r = contact.PointBodyFixed.Magnitude;
                if (r > touchdownSurfaceRadius)
                    touchdownSurfaceRadius = r;
            }
        }

        var posDelta = correctedPos - posBodyFixed;
        var velDelta = correctedV - vBodyFixed;
        if (!anyCrash && posDelta.SqrMagnitude < 1e-18 && velDelta.SqrMagnitude < 1e-18)
            return;

        var vRelativeInertialCorrected = BodyFixedFrame.ToInertial(correctedV, thetaNow);
        var vInertial = vRelativeInertialCorrected + surfaceVelocity;
        var posInertial = BodyFixedFrame.ToInertial(correctedPos, thetaNow);

        var correctedInertial = phys with
        {
            Position = posInertial,
            Velocity = vInertial,
        };

        if (anyCrash)
        {
            IsCrashed = true;
            IsLanded = false;
            ClearPadDeckLatch("crash (facility contact)");
            // A wreck on a roof stays on the roof; the crashed hold pins to the resting surface.
            // 0 (a wall or no up-facing contact) leaves it to the terrain, as before plan 062.
            _restingSurfaceRadiusMetres = touchdownSurfaceRadius;
            var name = _flight?.Name;
            _flight = FlightSession.FromPhysics(correctedInertial, _flight?.Policy, name)
                .WithAttitude(_attitude ?? _flight?.Attitude);
            return;
        }

        {
            var name = _flight?.Name;
            _flight = FlightSession.FromPhysics(correctedInertial, _flight?.Policy, name)
                .WithAttitude(_attitude ?? _flight?.Attitude);
        }

        if (anyTouchdown)
        {
            IsLanded = true;
            // Plan 099: the pad receiver box's top face is the deck plane the craft is already latched on.
            // Touching it is not a roof landing: keep the latch and do not record a facility surface.
            var onDeckFace = SpawnedOnPad && _standingOnPadDeck && IsInPadFootprint(correctedInertial)
                && System.Math.Abs(touchdownSurfaceRadius - PadBodyFixedPosition.Magnitude) <= PadDeckFacilityToleranceMetres;
            if (!onDeckFace)
            {
                ClearPadDeckLatch("facility touchdown");
                // The support query is cast from the pre-correction pose, which on the touchdown frame
                // already overlaps the surface it landed on, so it cannot see it and reports nothing.
                // Without this the surface hold would take a roof landing as a terrain landing and drop
                // the craft through the building on the same step. Later frames, pushed clear, are owned
                // by the support query again.
                if (touchdownSurfaceRadius > _restingSurfaceRadiusMetres)
                    _restingSurfaceRadiusMetres = touchdownSurfaceRadius;
            }
        }
    }

    private static readonly HashSet<string> EmptyIdSet = new(StringComparer.Ordinal);
    private IReadOnlyCollection<string> _chutesWaitingForSafeOpen = EmptyIdSet;

    /// <summary>
    /// Plan 119 §6: armed chutes on the primary that have the air pressure to open but are waiting for the flow to be
    /// safe for the canopy ("armed, waiting for safe"). A manually deployed chute never waits.
    /// </summary>
    public IReadOnlyCollection<string> ChutesWaitingForSafeOpen => _chutesWaitingForSafeOpen;

    /// <summary>
    /// Advance every chute on the primary vessel one step (plan 050) and return the drag cube each
    /// one flies with this step, keyed by part instance id; null when the vessel has no chutes.
    /// States of parts that have left the vessel are dropped.
    /// </summary>
    /// <summary>Plan 333: the primary's canopies that are opening or open this step; their drag acts along the airflow.</summary>
    private HashSet<string>? _flowAlignedChutes;

    private Dictionary<string, Data.Parts.DragCube>? StepParachutes(
        IReadOnlyList<CraftAssemblyPart> assemblyParts,
        IReadOnlyCollection<string>? activatedPartIds,
        Periapsis.Sim.Aero.AtmosphereSource? atmosphere,
        PhysicsState phys,
        double deltaTime,
        int vesselIndex = PrimaryVesselIndex,
        double? radarAltitudeMetres = null,
        bool? isLanded = null)
    {
        if (_parachuteDataByPartName is not { Count: > 0 } || _dragCubesByPartName is null)
            return null;
        // Plan 196: a person outside keeps their chute phase in the same record, stepped by StepEva. This loop sees no
        // chute part there and would write its empty result back over it.
        if (World.Vessels.Count > vesselIndex && World.Vessels[vesselIndex].Kind == VesselKind.Eva)
            return null;

        Dictionary<string, Data.Parts.DragCube>? overrides = null;
        // Chute state lives on the world vessel record (051). Step a fresh copy and write it back
        // whole, so the record never aliases a dictionary this method mutates; parts that have left
        // the vessel drop out because only present chutes are copied forward.
        // Any vessel (plan 067): the primary passes nothing extra; debris passes its own index,
        // its own height above ground and false for landed.
        var previous = World.Vessels.Count > vesselIndex
            ? World.Vessels[vesselIndex].ParachuteStates
            : null;
        Dictionary<string, Craft.ParachuteState>? next = null;
        double pressureAtm = 0, radarM = 0, surfaceSpeed = 0, recoveryKelvin = 0, dynamicPressurePa = 0;
        var inputsReady = false;
        List<string>? destroyed = null;
        HashSet<string>? waiting = null;
        HashSet<string>? aligned = null;

        for (var partIndex = 0; partIndex < assemblyParts.Count; partIndex++)
        {
            var part = assemblyParts[partIndex];
            if (!_parachuteDataByPartName.TryGetValue(part.PartName, out var module)
                || !Data.Parts.PartExtentKey.TryGetDragCubes(_dragCubesByPartName, part.PartName, part.B9Key, out var cubes))
                continue;

            if (!inputsReady)
            {
                // phys.Position/Velocity are relative to the dominant body's centre.
                pressureAtm = atmosphere is { } atm ? AmbientPressureAtm(atm, phys.Position.Magnitude) : 0;
                if (radarAltitudeMetres is double radar)
                    radarM = radar;
                else
                    TryGetPrimaryAltitudes(out radarM, out _);
                var body = FindBody(World, phys.DominantBodyId);
                surfaceSpeed = body.RotationPeriod is double period
                    ? (phys.Velocity - BodyFixedFrame.SurfaceVelocity(phys.Position, period)).Magnitude
                    : phys.Velocity.Magnitude;
                // Plan 119 §6: the recovery temperature here, which bounds what a canopy opened now could reach.
                if (atmosphere is { } rAtm)
                {
                    var ambient = AmbientKelvin(rAtm, phys, out var airDensity, out var rAlt);
                    var vAtm = (phys.Velocity - BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod)).Magnitude;
                    dynamicPressurePa = 0.5 * airDensity * vAtm * vAtm; // plan 693: the load a canopy opened now would take
                    recoveryKelvin = Thermal.PartThermalModel.RecoveryTemperature(ambient, vAtm,
                        PhysicsIntegrator.ComputeMach(rAtm, rAlt, vAtm),
                        _physicsConfig?.MachTemperatureScalar ?? 21.0, _physicsConfig?.MachTemperatureVelocityExponent ?? 0.75,
                        _physicsConfig?.MachTempLerpStartMach ?? Thermal.PartThermalModel.MachBandLow,
                        _physicsConfig?.MachTempLerpEndMach ?? Thermal.PartThermalModel.MachBandHigh,
                        _physicsConfig?.MachTempLerpExponent ?? 1.0);
                }
                inputsReady = true;
            }

            Craft.ParachuteState state = default;
            previous?.TryGetValue(part.PartInstanceId, out state);
            // Plan 693 [H]: the chute's safety here and now, from the dynamic pressure and the flow's heat; a staged chute waits for the level its Deploy Mode allows.
            var safety = Craft.ParachuteSafety.Classify(dynamicPressurePa, recoveryKelvin, module);
            state = Craft.ParachuteState.Step(
                state, module,
                isStaged: activatedPartIds?.Contains(part.PartInstanceId) ?? false,
                ambientPressureAtm: pressureAtm,
                heightAboveGroundMetres: radarM,
                isLanded: isLanded ?? IsLanded,
                isSplashed: vesselIndex == PrimaryVesselIndex && isLanded is null && IsSplashed,
                surfaceSpeedMetresPerSecond: surfaceSpeed,
                dt: deltaTime,
                safeToOpen: Craft.ParachuteSafety.Allows(state.Mode, safety));
            state = state with { Safety = safety };
            // Plan 693 [H]: a canopy that is out while the air load is past its limit is destroyed (the part stays, cut, as the heat burn does).
            if (state.IsOpen && dynamicPressurePa >= Craft.ParachuteSafety.MaxDynamicPressure(module))
            {
                state = state.ManualCut() with { Safety = safety };
                (destroyed ??= new List<string>()).Add(part.PartInstanceId);
            }
            if (state.Phase == Craft.ParachutePhase.Armed && pressureAtm >= module.MinAirPressureToOpen && !state.Forced)
                (waiting ??= new HashSet<string>(StringComparer.Ordinal)).Add(part.PartInstanceId);
            (next ??= new Dictionary<string, Craft.ParachuteState>(StringComparer.Ordinal))[part.PartInstanceId] = state;
            if (state.Phase is Craft.ParachutePhase.SemiDeploying or Craft.ParachutePhase.SemiDeployed
                or Craft.ParachutePhase.Deploying or Craft.ParachutePhase.Deployed)
                (aligned ??= new HashSet<string>(StringComparer.Ordinal)).Add(part.PartInstanceId);

            if (Aero.DragCubeBlend.ForParachuteState(state, cubes, Aero.DragCubeBlend.DeployedDragScale(part.PartName)) is { } cube)
                (overrides ??= new Dictionary<string, Data.Parts.DragCube>(StringComparer.Ordinal))[part.PartInstanceId] = cube;
        }

        // Plan 1556: nothing before and nothing now is no change; the write copies the whole vessel record.
        if (World.Vessels.Count > vesselIndex && !(next is null && previous is null))
            World.SetParachuteStates(vesselIndex, next);
        if (vesselIndex == PrimaryVesselIndex)
        {
            _chutesWaitingForSafeOpen = waiting ?? EmptyIdSet;
            _flowAlignedChutes = aligned;
            if (destroyed is not null)
                _lastOverheat = (UniversalTime, destroyed, Craft.ParachuteSafety.DestroyedMessage);
        }

        return overrides;
    }

    /// <summary>
    /// One vessel's cached deploy-state drag cubes (plan 111): valid while the part list and the deploy-state
    /// dictionary are the same references and nothing was moving when it was built.
    /// </summary>
    private readonly Dictionary<int, (IReadOnlyList<CraftAssemblyPart> Parts,
        IReadOnlyDictionary<string, Craft.DeployState>? States,
        Dictionary<string, Data.Parts.DragCube>? Cubes, bool Settled)> _deployCubeCache = new();

    /// <summary>
    /// The drag cube every deployable part of vessel <paramref name="vesselIndex"/> flies with (plan 111), keyed
    /// by part instance id, merged with <paramref name="chuteOverrides"/> (a chute's own override wins). Each
    /// part's fraction toward extended comes from its stored deploy state, else the launch default
    /// (<see cref="DeployStateOf"/>). Null when nothing resolves. Cached per part list and state dictionary, so
    /// a step with nothing moving allocates nothing when the vessel has no chutes.
    /// </summary>
    private IReadOnlyDictionary<string, Data.Parts.DragCube>? DeployCubeOverrides(
        int vesselIndex,
        IReadOnlyList<CraftAssemblyPart> assemblyParts,
        IReadOnlyDictionary<string, Data.Parts.DragCube>? chuteOverrides)
    {
        Dictionary<string, Data.Parts.DragCube>? deploy = null;
        if (_dragCubesByPartName is not null && World.Vessels.Count > vesselIndex)
        {
            var states = World.Vessels[vesselIndex].DeployStates;
            // Plan 474: what the cubes read of a part is its name, id and deploy state, never its pose or mass, so the lists of one lineage (a servo moved some parts, a burn changed the masses) share the answer.
            if (_deployCubeCache.TryGetValue(vesselIndex, out var cached)
                && (ReferenceEquals(cached.Parts, assemblyParts) || ReferenceEquals(PartListLineage.RootOf(cached.Parts), PartListLineage.RootOf(assemblyParts)))
                && ReferenceEquals(cached.States, states)
                && cached.Settled)
            {
                deploy = cached.Cubes;
            }
            else
            {
                var settled = true;
                foreach (var part in assemblyParts)
                {
                    if (part.PartName is null || !Data.Parts.PartExtentKey.TryGetDragCubes(_dragCubesByPartName, part.PartName, part.B9Key, out var cubes))
                        continue;
                    Craft.DeployState state;
                    if (states is not null && states.TryGetValue(part.PartInstanceId, out var stored))
                        state = stored;
                    else if (IsLegName(part.PartName))
                        state = Craft.CraftDeployStates.LaunchDefault(_wheelsByPartName![part.PartName]);
                    else
                        state = new Craft.DeployState(Craft.DeployPhase.Retracted, 0.0);
                    // Plan 193: a part with a generic open/close animation flies B..A by its animation position.
                    // Only those parts: A/B are common labels on parts that never animate.
                    var animate = IsAnimateGenericName(part.PartName);
                    var drill = IsAnimationGroupDeployPart(part.PartName); // plan 208: DEPLOY_B (stowed) to DEPLOY_A (deployed)
                    if (state.Phase is Craft.DeployPhase.Extending or Craft.DeployPhase.Retracting
                        && !(animate && !IsAnimateGenericToggleName(part.PartName) && !ExperimentOpensPart(part.PartName)))
                        settled = false;
                    var resolved = drill
                        ? Aero.DragCubeBlend.ForAnimationGroupFraction(cubes, state.FractionTowardExtended)
                        : animate
                            ? Aero.DragCubeBlend.ForAnimateGenericFraction(cubes, state.FractionTowardExtended)
                            : Aero.DragCubeBlend.ForDeployFraction(cubes, state.FractionTowardExtended);
                    if (resolved is { } cube)
                        (deploy ??= new Dictionary<string, Data.Parts.DragCube>(StringComparer.Ordinal))[part.PartInstanceId] = cube;
                }
                _deployCubeCache[vesselIndex] = (assemblyParts, states, deploy, settled);
            }
        }

        if (deploy is null)
            return chuteOverrides;
        if (chuteOverrides is null or { Count: 0 })
            return deploy;
        var merged = new Dictionary<string, Data.Parts.DragCube>(deploy, StringComparer.Ordinal);
        foreach (var (id, cube) in chuteOverrides)
            merged[id] = cube;
        return merged;
    }

    /// <summary>
    /// Plan 2066: the parts among <paramref name="overrides"/> whose cube is their packed or retracted one: a chute with no open fraction (stowed, armed, cut),
    /// a deployable with its phase retracted. Their drag is the hosted mod's alone (<see cref="Aero.VesselDragOcclusion.PackedOverrideParts"/>).
    /// </summary>
    private IReadOnlyCollection<string> PackedOverridePartIds(int vesselIndex, IReadOnlyDictionary<string, Data.Parts.DragCube> overrides)
    {
        var packed = new HashSet<string>(StringComparer.Ordinal);
        if (World.Vessels.Count <= vesselIndex)
            return packed;
        var vessel = World.Vessels[vesselIndex];
        foreach (var id in overrides.Keys)
        {
            if (vessel.ParachuteStates is { } chutes && chutes.TryGetValue(id, out var chute))
            {
                if (chute.DeployFraction <= 0.0)
                    packed.Add(id);
            }
            else if (vessel.DeployStates is { } deploys && deploys.TryGetValue(id, out var deploy) && deploy.Phase == Craft.DeployPhase.Retracted)
                packed.Add(id);
        }
        return packed;
    }

    /// <summary>
    /// The drag cube a deployable part of vessel <paramref name="vesselIndex"/> flies with right now (plan 111/193), or
    /// null when its state does not select one (no override: the ordinary label choice applies).
    /// </summary>
    public Data.Parts.DragCube? DeployDragCubeOf(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count
            || World.Vessels[vesselIndex].AssemblyParts is not { } parts)
            return null;
        var overrides = DeployCubeOverrides(vesselIndex, parts, null);
        return overrides is not null && overrides.TryGetValue(partInstanceId, out var cube) ? cube : null;
    }

    // ── Plan 072c: deploy state stepping ──

    /// <summary>
    /// Advance deploy state transitions for all deployable parts on the vessel (plan 072c).
    /// Panels extending/retracting, legs deploying/retracting.
    /// </summary>
    private void StepDeployStates(IReadOnlyList<CraftAssemblyPart> assemblyParts, double deltaTime, int vesselIndex = PrimaryVesselIndex)
    {
        if (vesselIndex == PrimaryVesselIndex)
            _deployMovingInStep = false;
        if (World.Vessels.Count <= vesselIndex)
            return;

        var entry = World.Vessels[vesselIndex];
        if (entry.DeployStates is null || entry.DeployStates.Count == 0)
            return;

        // [H] Transition time for deployables: 5 seconds for panels, 2 seconds for legs.
        const double PanelTransitionTime = 5.0;
        const double LegTransitionTime = 2.0;
        // [H] Plan 193: a bay, shield or heat shield takes 3 seconds for its full travel. The saved craft files carry
        // an animSpeed per instance but no part config gives a speed, so there is no data to read it from.
        const double AnimateGenericTransitionTime = 3.0;

        var changed = false;
        var newStates = new Dictionary<string, Craft.DeployState>(entry.DeployStates, StringComparer.Ordinal);

        foreach (var (partId, currentState) in entry.DeployStates)
        {
            // Only step if in a transitioning phase
            if (currentState.Phase is not (Craft.DeployPhase.Extending or Craft.DeployPhase.Retracting))
                continue;

            // Determine transition time based on part type
            var transitionTime = PanelTransitionTime;
            var frozen = false;
            foreach (var part in assemblyParts)
            {
                if (!string.Equals(part.PartInstanceId, partId, StringComparison.Ordinal))
                    continue;
                if (part.PartName is not null && IsAnimationGroupDeployPart(part.PartName))
                {
                    transitionTime = DrillTransitionSeconds; // plan 208 [H]
                }
                else if (part.PartName is not null && ExperimentOpensPart(part.PartName))
                {
                    // Plan 412: an experiment's doors or boom move for the experiment, whether or not the part has a toggle.
                    transitionTime = AnimateGenericTransitionTime;
                }
                else if (part.PartName is not null && IsAnimateGenericName(part.PartName))
                {
                    // A part with no toggle keeps the saved fraction it launched with (plan 193 M3).
                    frozen = !IsAnimateGenericToggleName(part.PartName);
                    transitionTime = AnimateGenericTransitionTime;
                }
                else if (part.PartName is not null && _wheelsByPartName is not null
                    && _wheelsByPartName.TryGetValue(part.PartName, out var spec)
                    && (spec.Kind == Data.Parts.WheelKind.Leg || spec.Deployable))
                {
                    transitionTime = LegTransitionTime;
                }
                break;
            }

            if (frozen)
                continue;

            var newState = Craft.DeployState.Step(currentState, deltaTime, transitionTime);
            if (newState.Phase != currentState.Phase || System.Math.Abs(newState.Progress - currentState.Progress) > 1e-12)
            {
                newStates[partId] = newState;
                changed = true;
            }
        }

        // Plan 1543: a clip in progress (or one that just ended) is drawn from the fraction of this step.
        if (changed && vesselIndex == PrimaryVesselIndex)
            _deployMovingInStep = true;

        if (changed)
            World.SetDeployStates(vesselIndex, newStates);
    }

    // ── Plan 062: per-part crash tolerance ──

    /// <summary>
    /// True when the primary vessel has assembly parts and a part catalogue is available,
    /// so the impact cascade can run (plan 062).
    /// </summary>
    private bool HasPartDataForImpact()
    {
        if (World.Vessels.Count <= PrimaryVesselIndex) return false;
        var entry = World.Vessels[PrimaryVesselIndex];
        return entry.AssemblyParts is { Count: > 0 } && _partCatalogueByName is not null;
    }

    /// <summary>
    /// Build the per-instance crash tolerance lookup for <see cref="ImpactResolution.Resolve"/>
    /// (plan 062). Maps each assembly part's instance id to its catalogue tolerance by joining
    /// on the part name (which is already the catalogue join key).
    /// </summary>
    private IReadOnlyDictionary<string, double> BuildToleranceByInstanceId(int vesselIndex = PrimaryVesselIndex)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        if (World.Vessels.Count <= vesselIndex) return result;
        var parts = World.Vessels[vesselIndex].AssemblyParts;
        if (parts is null || _crashToleranceByPartId is null) return result;

        var entry = World.Vessels[vesselIndex];
        foreach (var part in parts)
        {
            if (_crashToleranceByPartId.TryGetValue(part.PartName, out var tol))
                result[part.PartInstanceId] = tol;
            // Plan 332: an extended panel, antenna or radiator is fragile, whatever its part's crash tolerance.
            if (DeployableImpactTolerance(entry, part) is { } fragile)
                result[part.PartInstanceId] = result.TryGetValue(part.PartInstanceId, out var own) ? System.Math.Min(own, fragile) : fragile;
        }
        return result;
    }

    /// <summary>
    /// Build the per-instance dry mass lookup (plan 062) for <see cref="SimWorld.RemoveParts"/>
    /// and <see cref="SimWorld.DecouplerSplit"/>. Maps each assembly part's instance id to its
    /// catalogue dry mass (kg) by joining on the part name.
    /// </summary>
    private IReadOnlyDictionary<string, double>? BuildDryMassByInstanceId(int vesselIndex = PrimaryVesselIndex)
    {
        if (_dryMassByPartId is null) return null;
        if (World.Vessels.Count <= vesselIndex) return null;
        var parts = World.Vessels[vesselIndex].AssemblyParts;
        if (parts is null || parts.Count == 0) return null;

        RegisterBoundDryMass(parts); // plan 1390
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        var activated = World.Vessels[vesselIndex].ActivatedPartIds;
        foreach (var part in parts)
        {
            // Plan 697: a held asteroid weighs what it weighs (the catalogue's 150 t is a placeholder, docs/41 §1), so a split gives the piece its own mass.
            if (Periapsis.Sim.SpaceObjects.HeldAsteroid.IsRock(part) && part.MassKg is { } rockKg)
            {
                result[part.PartInstanceId] = rockKg;
                continue;
            }
            // Plan 1070: a released cradle is its own debris piece with its own mass, and is gone from the part it left.
            if ((part.CradleOnly is true || part.JettisonOnly is not null) && part.MassKg is { } cradleKg) // plan 1534: released objects too
            {
                result[part.PartInstanceId] = cradleKg;
                continue;
            }
            if (_dryMassByPartId.TryGetValue(part.BoundName, out var massKg) || _dryMassByPartId.TryGetValue(part.PartName, out massKg))
            {
                massKg -= LiveMassRefresh.ReleasedKg(part, CradleKgByPartName());
                // Plan 378: a closed fairing still carries its panels' mass; a deployed one has dropped it already.
                if (part.Fairing is not null && !(activated?.Contains(part.PartInstanceId) ?? false))
                    massKg += FairingShellMassKg(part);
                // Plan 471: the people seated in a part stay with it when the vessel splits.
                result[part.PartInstanceId] = massKg + part.CrewMassKg + part.ExternalMassKg; // plan 2119: what a mod's inventory added in flight goes with the part too
            }
        }
        return result;
    }

    /// <summary>
    /// Run the impact cascade (plan 062 §B) for the primary vessel.
    /// All inputs must be in the same frame. This method rotates sphere centres and angular
    /// velocity from their native frames into <paramref name="targetFrame"/>, which must match
    /// the frame of <paramref name="surfaceRelativeVelocity"/> and <paramref name="impactNormal"/>.
    /// </summary>
    /// <param name="spheres">Collision spheres in assembly frame (relative to CoM).</param>
    /// <param name="surfaceRelativeVelocity">Surface-relative velocity in <paramref name="targetFrame"/>.</param>
    /// <param name="angularVelocity">Angular velocity in body frame.</param>
    /// <param name="impactNormal">Impact normal in <paramref name="targetFrame"/>.</param>
    /// <param name="targetFrame">
    /// The frame that velocity and normal are expressed in. Spheres and angular velocity are
    /// rotated into this frame before the cascade runs.
    /// </param>
    private ImpactResult ResolveImpactCascade(
        IReadOnlyList<CollisionSphere> spheres,
        Vec3 surfaceRelativeVelocity,
        Vec3 angularVelocity,
        Vec3 impactNormal,
        ImpactFrame targetFrame)
    {
        var toleranceByInstanceId = BuildToleranceByInstanceId();
        var attitude = EffectiveAttitude;

        // Rotate sphere centres from assembly frame into the target frame.
        // Assembly → body frame: AssemblyToBodyPosition.
        // Body frame → inertial: attitude.Rotate.
        // Inertial → body-fixed: BodyFixedFrame.FromInertial (needs theta).
        var rotatedSpheres = new CollisionSphere[spheres.Count];
        var theta0 = 0.0;
        if (targetFrame != ImpactFrame.Inertial && TryPrimaryPhys(out var thetaPhys, out var thetaBody))
            theta0 = thetaBody.RotationAngleAt(thetaPhys.UniversalTime);
        Vec3 ToTargetFrame(Vec3 assemblyVector)
        {
            var inertial = attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(assemblyVector));
            return targetFrame == ImpactFrame.Inertial ? inertial : BodyFixedFrame.FromInertial(inertial, theta0);
        }

        // Plan 1721: a breakable deployable's sphere is the bounding sphere of its box, which can reach well past the box's faces (the Near
        // Future blanket arm's 13 m box: its sphere is 4.6 m longer along the pad's up), so the arm met the pad before it touched and broke.
        // The cascade meets such a part at its box's lowest point along the impact normal, the rule the pad rest, the hull and the ground
        // contact already use (plan 095). Other parts keep their spheres: a stock craft's cascade is tuned on them.
        var boxes = PrimaryPartBoxesByInstanceId();
        var normal = impactNormal.Normalized;
        var centreOfMass = boxes.Count > 0 ? MassOf(World.Vessels[PrimaryVesselIndex].AssemblyParts!).Com : Vec3.Zero;
        for (var i = 0; i < spheres.Count; i++)
        {
            var s = spheres[i];
            if (s.Narrowable && s.PartInstanceId is { } boxId && boxes.TryGetValue(boxId, out var box) && DeployableResistance(box.Part.PartName) is not null)
            {
                rotatedSpheres[i] = VesselCollisionShape.BoxLowestPoint(box.Part, box.Cube, centreOfMass, normal, ToTargetFrame);
                continue;
            }
            rotatedSpheres[i] = new CollisionSphere(ToTargetFrame(s.CentreBodyMetres), s.RadiusMetres, s.PartInstanceId);
        }

        // Rotate angular velocity from body frame into the target frame.
        Vec3 omega;
        if (targetFrame == ImpactFrame.Inertial)
            omega = attitude.Rotate(angularVelocity);
        else
        {
            var inertialOmega = attitude.Rotate(angularVelocity);
            var theta = 0.0;
            if (TryPrimaryPhys(out var phys, out var body))
                theta = body.RotationAngleAt(phys.UniversalTime);
            omega = BodyFixedFrame.FromInertial(inertialOmega, theta);
        }

        return ImpactResolution.Resolve(
            rotatedSpheres, surfaceRelativeVelocity, omega, impactNormal,
            toleranceByInstanceId);
    }

    /// <summary>Plan 1721: the primary vessel's parts that have a box, by instance id (<see cref="ResolveImpactCascade"/>).</summary>
    private Dictionary<string, (CraftAssemblyPart Part, Data.Parts.DragCube Cube)> PrimaryPartBoxesByInstanceId()
    {
        var boxes = new Dictionary<string, (CraftAssemblyPart Part, Data.Parts.DragCube Cube)>(StringComparer.Ordinal);
        if (World.Vessels.Count <= PrimaryVesselIndex || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { } parts || _partExtentsByPartName is null)
            return boxes;
        foreach (var p in parts)
        {
            if (p.PartName is { } name && Data.Parts.PartExtentKey.TryGet(_partExtentsByPartName, name, p.Variant, p.B9Key, out var cube))
                boxes[p.PartInstanceId] = (p, cube);
        }
        return boxes;
    }

    /// <summary>Frame convention for <see cref="ResolveImpactCascade"/>.</summary>
    private enum ImpactFrame { Inertial, BodyFixed }

    /// <summary>
    /// Apply the result of an impact cascade (plan 062). Returns true if the impact was handled
    /// (any verdict other than <see cref="ImpactVerdict.None"/>), false when nothing happened.
    /// </summary>
    private bool ApplyImpactResult(
        ImpactResult impactResult,
        PhysicsState phys,
        BodyRecord body,
        double? previousUniversalTime,
        double contactRadius = 0,
        double restRadius = 0,
        (PhysicsState Phys, AttitudeState Attitude)? arrival = null)
    {
        if (impactResult.Verdict == ImpactVerdict.None)
            return false;

        // Compute max closing speed for the impact record.
        double maxClosingSpeed = 0;
        foreach (var entry in impactResult.Destroyed)
        {
            if (entry.ClosingSpeed > maxClosingSpeed)
                maxClosingSpeed = entry.ClosingSpeed;
        }

        // Format the impact message BEFORE RemoveParts modifies the vessel's part list,
        // so part titles can still be looked up from the catalogue.
        var impactMessage = FormatImpactMessage(impactResult.Destroyed);

        // Plan 729: every verdict takes one path. The destroyed parts are removed (one explosion each), the overloaded joints break, the survivors
        // are pieces that fly on with their own velocity, and the controlled vessel is lost only when nothing of it is left. restRadius is the
        // CoM rest radius (surface + clearance, plan 065) for the pin of a lost vessel; without one, the surface under the craft plus its clearance.
        var pinRadius = restRadius > 0
            ? restRadius
            : TryContactRadius(phys, body, out var under, out var underIsPad)
                ? under + GroundClearance(phys, underIsPad)
                : phys.Position.Magnitude;
        var breakupStart = System.Diagnostics.Stopwatch.GetTimestamp();
        BreakUpOnImpact(impactResult, phys, body, previousUniversalTime, maxClosingSpeed, contactRadius, pinRadius, impactMessage, arrival);
        LastBreakupMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - breakupStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        BreakupCount++;
        return true;
    }

    /// <summary>
    /// Put vessel <paramref name="index"/> down on the surface below it and hold it there: the
    /// higher of the surface under it (terrain, or the pad deck over the pad: plan 087) and <paramref name="impactContactRadius"/>, the surface the
    /// primary hit (a roof or the pad deck, which the terrain query does not know about). Its CoM
    /// rests above that surface by the piece's own clearance, measured from its own parts and
    /// attitude (plan 065) - the same rule the primary rests by.
    /// </summary>
    private void HoldPieceOnSurface(int index, BodyRecord body, double impactContactRadius)
    {
        var vessel = World.Vessels[index].Vessel;
        var position = vessel.RelativeState(body.Mu).Position;
        if (position.SqrMagnitude == 0 || body.EquatorialRadius is not double R || R <= 0)
            return;
        var bodyFixed = BodyFixedFrame.FromInertial(position, body.RotationAngleAt(vessel.UniversalTime));
        var (lat, lon, _) = BodyFixedFrame.ToElevationSpherical(bodyFixed);
        var contact = SurfaceRadiusUnder(position, body, vessel.UniversalTime)
            ?? SurfaceQuery.ContactRadius(body, ElevationSampler, lat, lon);
        if (impactContactRadius > contact)
            contact = impactContactRadius;
        var entry = World.Vessels[index];
        // Plan 095: the piece rests on its part boxes, as everything does (PieceClearance).
        contact += PieceClearance(entry.AssemblyParts, entry.Attitude ?? Quat.Identity, position);
        World.SetLandedBodyFixed(index, bodyFixed.Normalized * contact);
        _unpacked.Remove(index);
    }

    /// <summary>
    /// Format an impact's destroyed-parts list for display (plan 062 §E). Part titles come from the
    /// catalogue through <see cref="PartNameResolver"/> (falling back to the part name, then the
    /// instance id); repeated parts collapse to "4 × title". Shows up to <paramref name="maxParts"/>
    /// distinct titles, then "+N more". Call it before the destroyed parts leave the vessel.
    /// </summary>
    public string FormatImpactMessage(IReadOnlyList<ImpactDestroyedEntry> destroyed, int maxParts = 3)
    {
        if (destroyed is null || destroyed.Count == 0)
            return "nothing broke";

        var parts = World.Vessels.Count > PrimaryVesselIndex
            ? World.Vessels[PrimaryVesselIndex].AssemblyParts
            : null;

        // Distinct labels in destruction order, with counts.
        var labels = new List<string>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in destroyed)
        {
            var label = entry.PartInstanceId;
            if (parts is not null && _partCatalogueByName is not null)
            {
                foreach (var p in parts)
                {
                    if (p.PartInstanceId == entry.PartInstanceId && p.PartName is not null
                        && _partCatalogueByName.TryGetValue(p.PartName, out var def))
                    {
                        label = PartNameResolver.ResolveDisplayName(def, Localization);
                        break;
                    }
                }
            }
            if (counts.TryGetValue(label, out var n))
                counts[label] = n + 1;
            else
            {
                counts[label] = 1;
                labels.Add(label);
            }
        }

        var sb = new System.Text.StringBuilder();
        var shown = 0;
        foreach (var label in labels)
        {
            if (shown >= maxParts) break;
            if (shown > 0) sb.Append(", ");
            if (counts[label] > 1) sb.Append(counts[label]).Append(" × ");
            sb.Append(label);
            shown++;
        }

        var more = labels.Count - shown;
        if (more > 0) sb.AppendFormat(" +{0} more", more);
        return sb.ToString();
    }

}

/// <summary>
/// A solar panel's sunlight for display (plan 077): <see cref="Fraction"/> of rated output (can exceed 1
/// nearer the sun), and the reason it is zero when it is — retracted, eclipsed by <see cref="OccluderBodyId"/>,
/// or turned away from the sun.
/// </summary>
public readonly record struct SolarPanelExposure(double Fraction, bool Retracted, int? OccluderBodyId, bool FacingAway,
    double EcPerSecond = 0.0, string? BlockedBy = null,
    /// <summary>Plan 1695: the share of the panel's face that sees the sun past the craft's own parts (0 when blocked, 1 when none is in the way); <see cref="BlockedBy"/> names the part in the way when it is below 1.</summary>
    double LitShare = 1.0);
