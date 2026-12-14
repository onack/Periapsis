// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Math;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Commnet steps 03 and 04 in the session: the link graph between the craft and the ground stations, solved on a time step, with the line of sight past every body, and the debug readout
/// of the current link. Nothing reads the result yet (control and science are steps 05 and 06): <see cref="CommNetEnabled"/> only decides whether the session keeps solving on its own.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>The network is solved at most this often in game time (commnet roadmap rule 4); on rails a warp step is one solve.</summary>
    public const double CommNetUpdateSeconds = 1.0;

    private CommNetSolution? _commNetSolution;
    private double _commNetUt = double.NaN;
    private int _commNetVesselCount = -1;
    private readonly OcclusionMemory _commNetMemory = new();

    private readonly ConnectionWatcher _commNetWatcher = new();
    private bool? _commNetEnabledOverride;

    /// <summary>
    /// Whether the network is on: the game's option (<c>difficulty.commNet.enabled</c>, off by default and for every game saved before it existed; plan 429, commnet step 08), unless a test or
    /// the harness set it by hand, which stands until the difficulty is set again. On, the session solves the network by itself every <see cref="CommNetUpdateSeconds"/> of game time and its
    /// effects apply (control, transmission, the overlay); off, the game is exactly as before (commnet roadmap rule 3); the debug readout solves on demand regardless.
    /// </summary>
    public bool CommNetEnabled
    {
        get => _commNetEnabledOverride ?? _difficulty.CommNet.Enabled;
        set
        {
            _commNetEnabledOverride = value;
            ResetCommNetState();
        }
    }

    /// <summary>The game's network options (the difficulty's block).</summary>
    public CommNetOptions CommNetOptionsNow => _difficulty.CommNet;

    private void ResetCommNetState()
    {
        _commNetSolution = null;
        _commNetUt = double.NaN;
        _commNetWatcher.Clear();
        _commNetMemory.Clear();
        _plasmaBlackout = false;
    }

    private bool _plasmaBlackout;

    /// <summary>Plan 661: the active vessel's radio link is cut by re-entry plasma (the option is on and the plasma level is past <see cref="PlasmaBlackoutRules.OnLevel"/>, held down to <see cref="PlasmaBlackoutRules.OffLevel"/>). Updated by each network solve.</summary>
    public bool PlasmaBlackoutActive => _plasmaBlackout;

    /// <summary>A test or harness hook: when set, this is the plasma level the blackout reads instead of the flight's own (<see cref="PrimaryAeroFx"/>); null reads the flight.</summary>
    public Func<double>? PlasmaLevelOverride { get; set; }

    private void UpdatePlasmaBlackout()
    {
        var optionOn = _difficulty.CommNet.PlasmaBlackout;
        var level = !optionOn ? 0.0 : PlasmaLevelOverride is { } over ? over() : PrimaryAeroFx(out _).Plasma;
        var next = PlasmaBlackoutRules.Next(optionOn, _plasmaBlackout, level);
        if (next == _plasmaBlackout)
            return;
        _plasmaBlackout = next;
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        if (next)
            PostMessage(Periapsis.Sim.Messages.MessageCategory.Vessel, Periapsis.Sim.Messages.MessageSeverity.Warning, Periapsis.Data.Localization.OwnText.Get("#PERI_msg_blackout", VesselNameOf(PrimaryVesselIndex)), Periapsis.Data.Localization.OwnText.Get("#PERI_msg_blackout_text"));
        else
            PostMessage(Periapsis.Sim.Messages.MessageCategory.Vessel, Periapsis.Sim.Messages.MessageSeverity.Good, Periapsis.Data.Localization.OwnText.Get("#PERI_msg_blackout_over", VesselNameOf(PrimaryVesselIndex)), Periapsis.Data.Localization.OwnText.Get("#PERI_msg_blackout_over_text"));
    }

    /// <summary>The node id of vessel <paramref name="vesselIndex"/> in a solution.</summary>
    public static string CommNetNodeId(int vesselIndex) => "vessel-" + vesselIndex.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Plan 2360: vessel <paramref name="vesselIndex"/>'s link as external modules see it. With the network off every craft is connected straight home at full
    /// signal (the original's rule when the network is off); on, the last solve's connection (null when the vessel is not a node of it).
    /// </summary>
    internal ExternalCommLink? ExternalCommLinkOf(int vesselIndex)
    {
        if (World.Vessels[vesselIndex].Kind != VesselKind.Craft)
            return null;
        if (!CommNetEnabled)
            return new ExternalCommLink(true, 1.0, "", true);
        var solution = CommNetNow();
        if (solution.Of(CommNetNodeId(vesselIndex)) is not { } c)
            return null;
        if (!c.Connected || c.Path.Count < 2)
            return new ExternalCommLink(false, 0.0, "", false);
        var next = c.Path[1];
        var home = false;
        foreach (var n in solution.Nodes)
            if (n.Id == next)
            {
                home = n.IsStation;
                break;
            }
        return new ExternalCommLink(true, c.SignalStrength, solution.NameOf(next), home);
    }

    private void TickCommNet()
    {
        if (CommNetEnabled)
            RefreshCommNet();
    }

    /// <summary>The network at the current time: the last solve when it is less than <see cref="CommNetUpdateSeconds"/> old, else a new one.</summary>
    public CommNetSolution CommNetNow()
    {
        RefreshCommNet();
        return _commNetSolution ?? CommNetSolution.Empty;
    }

    /// <summary>The connection of vessel <paramref name="vesselIndex"/> at the current time, or null when that vessel is not a node (no active antenna, a person, a flag, debris).</summary>
    public CommConnection? CommNetConnectionOf(int vesselIndex) => CommNetNow().Of(CommNetNodeId(vesselIndex));

    private void RefreshCommNet()
    {
        var ut = UniversalTime;
        var count = World.Vessels.Count;
        // Plan 1578: on rails warp a head's every frame is a new solve (the jump is over a second); one every 0.1 s of real time keeps the links as current as a person can follow.
        if (_commNetSolution is not null && count == _commNetVesselCount && ut >= _commNetUt && (ut - _commNetUt < CommNetUpdateSeconds || !RailsUpkeepDue(_lastCommNetRealClock)))
            return;
        _lastCommNetRealClock = _railsRealClock;
        var rewound = ut < _commNetUt;
        if (rewound)
        {
            _commNetMemory.Clear();
            _commNetWatcher.Clear();
        }
        var vesselsChanged = _commNetSolution is not null && count != _commNetVesselCount;
        _commNetUt = ut;
        _commNetVesselCount = count;
        UpdatePlasmaBlackout();
        _commNetSolution = CommNetwork.Solve(BuildCommNodes(ut), BuildCommOccluders(), CommNetTuning.Current, _commNetMemory);
        // Node ids are vessel indices: when the list changed, the old ids mean other vessels, so the held states start over (a vessel's first sight raises no event).
        if (vesselsChanged)
            _commNetWatcher.Clear();
        PostConnectionChanges(_commNetWatcher.Update(_commNetSolution, CommNetTuning.Current.ConnectionHoldSolves));
    }

    /// <summary>The spheres the line-of-sight test uses: every body at its radius times the difficulty's occlusion multiplier (the atmosphere one for a body with an atmosphere).</summary>
    public IReadOnlyList<CommOccluder> CommNetOccluders => BuildCommOccluders();

    private IReadOnlyList<CommOccluder> BuildCommOccluders()
    {
        var options = _difficulty.CommNet;
        var list = new List<CommOccluder>();
        foreach (var body in World.Bodies)
        {
            if (body.EquatorialRadius is not { } radius || !World.BodyPositions.TryGetValue(body.Id, out var centre))
                continue;
            // Plan 429: the difficulty's occlusion multipliers scale the radius a body blocks with (one for a body with an atmosphere, one for a vacuum body).
            // Plan 565: a body with an atmosphere always blocks at least its own surface (radius) and the multiplier scales the air above it (radius + top x multiplier, [H]); scaling the whole
            // radius by 0.75 let a link run through the planet between a pad craft and a ground station on the far side.
            var blocking = body.AtmosphereTopAltitude is > 0 and var top
                ? radius + top * System.Math.Max(0.0, options.OcclusionAtmosphere)
                : radius * System.Math.Max(0.0, options.OcclusionVacuum);
            // Plan 2353: the name is shown text only (the overlay's "blocked by"); Id is the identity.
            list.Add(new CommOccluder(body.Id, string.IsNullOrEmpty(body.ShownName) ? "body " + body.Id.ToString(CultureInfo.InvariantCulture) : body.ShownName!, centre, blocking));
        }
        return list;
    }

    /// <summary>Position of vessel <paramref name="index"/> in the world's common frame (its body's centre plus its inertial offset).</summary>
    private bool TryCommNetPosition(int index, out Vec3 position)
    {
        position = Vec3.Zero;
        var entry = World.Vessels[index];
        Bodies.BodyRecord body;
        (Vec3 Position, Vec3 Velocity)? relative;
        if (index == PrimaryVesselIndex && TryPrimaryPhys(out var phys, out body))
            relative = (phys.Position, phys.Velocity);
        else
        {
            body = FindBody(World, entry.Vessel.DominantBodyId);
            relative = PositionOf(index, body);
        }
        if (relative is not { } r || !World.BodyPositions.TryGetValue(body.Id, out var centre))
            return false;
        position = centre + r.Position;
        return true;
    }

    private IReadOnlyList<CommNode> BuildCommNodes(double ut)
    {
        var nodes = new List<CommNode>();
        var options = _difficulty.CommNet;
        var stationPower = DsnPowerRules.StationPower(DsnPowerNow, System.Math.Max(0.0, options.DsnMultiplier)) ?? 0.0;
        foreach (var station in GroundStations.Active(options.ExtraGroundStations))
        {
            var body = World.Bodies.FirstOrDefault(b => b.Id == station.BodyId);
            if (body.EquatorialRadius is null || !World.BodyPositions.TryGetValue(body.Id, out var centre))
                continue;
            nodes.Add(CommNode.Station("station-" + station.Id, string.IsNullOrEmpty(station.Name) ? station.Id : station.Name, station.IsHome,
                centre + station.InertialPosition(body, ut), stationPower));
        }
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var entry = World.Vessels[i];
            if (entry.Kind != VesselKind.Craft || IsDebrisName(entry.Vessel.Name) || string.Equals(VesselTypes.Canonical(entry.TypeName), VesselTypes.Debris, StringComparison.Ordinal))
                continue;
            var summary = AntennaSummaryOf(i);
            var rangeFactor = System.Math.Max(0.0, options.RangeMultiplier);
            var best = summary.BestCombinedMetres * rangeFactor;
            if (best <= 0.0 || !TryCommNetPosition(i, out var position))
                continue;
            var relay = summary.HasRelay ? summary.Relay.CombinedMetres * rangeFactor : 0.0;
            // Plan 661: a craft in re-entry plasma stays a node (it keeps its connection state and its messages) with no power, so it links with nothing.
            if (_plasmaBlackout && i == PrimaryVesselIndex)
                best = relay = 0.0;
            nodes.Add(CommNode.Vessel(CommNetNodeId(i), string.IsNullOrEmpty(entry.Vessel.Name) ? "vessel " + i.ToString(CultureInfo.InvariantCulture) : entry.Vessel.Name!,
                position, best, relay));
        }
        return nodes;
    }

    /// <summary>
    /// The debug lines of the network for vessel <paramref name="vesselIndex"/> (commnet steps 03 and 04): its path to home with hops and signal, or why it has none (the body that blocks
    /// its nearest link), the other vessels' state, and a note when the deep space network's power is not recorded (then no craft can reach a station).
    /// </summary>
    public IReadOnlyList<string> CommNetLinkReadout(int vesselIndex)
    {
        var lines = new List<string>();
        var solution = CommNetNow();
        var id = CommNetNodeId(vesselIndex);
        lines.Add("Link: " + (solution.Of(id) is null ? "this vessel is not a network node (no active antenna)" : solution.DescribePath(id)));
        if (DsnPowerNow is null)
            lines.Add("  no DSN power is recorded, so no vessel can reach a station");
        if (solution.Of(id) is { Connected: false, GroupId: > 0 } alone)
        {
            var mates = solution.Connections.Where(c => c.GroupId == alone.GroupId && c.NodeId != id).Select(c => solution.NameOf(c.NodeId)).ToList();
            if (mates.Count > 0)
                lines.Add("  linked locally with " + string.Join(", ", mates));
        }
        var others = solution.Connections.Where(c => c.NodeId != id).Select(c => solution.NameOf(c.NodeId) + (c.Connected ? " " + (c.SignalStrength * 100.0).ToString("F0", CultureInfo.InvariantCulture) + "%" : " no connection")).ToList();
        lines.Add("Network: " + solution.Connections.Count.ToString(CultureInfo.InvariantCulture) + " vessels, " + solution.ConnectedCount.ToString(CultureInfo.InvariantCulture)
            + " connected, " + solution.Links.Count.ToString(CultureInfo.InvariantCulture) + " links, " + solution.Blocked.Count.ToString(CultureInfo.InvariantCulture) + " blocked by a body"
            + (others.Count > 0 ? " (" + string.Join(", ", others) + ")" : ""));
        return lines;
    }
}
