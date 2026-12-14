// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Science;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 1611: experiment modules supplied from outside the sim (<see cref="ExternalModules.Provider"/>, the native mod DLL layer). For every part the
/// provider supplies, the session keeps one <see cref="IExternalPart"/>: each step mirrors the vessel into it and advances it, a run or reset of an
/// experiment module it owns goes to it, a result it files is copied into the part's <see cref="PartScienceState"/> (so review, take, store, transmit and
/// recovery work as for any part), and a result that left the session's state is dropped from it. Its saved state goes into the vessel's
/// <see cref="WorldVessel.ExternalModuleStates"/>. Plan 1612: not only the controlled vessel: every craft within <see cref="ExternalModules.LoadRangeMetres"/>
/// of it is loaded too (a vessel that leaves the range is unloaded, its state kept in its save); the modules' other events and actions are offered in
/// the part window and action groups (<see cref="AddExternalActions"/>). With no provider (the default) none of this runs.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    private sealed class ExternalHost
    {
        public required IExternalPart Part;
        public required string PartName;
        public required string VesselKey;
        public required string PartId;
        public readonly Dictionary<int, HashSet<string>> HandedOver = new();
        public readonly Dictionary<int, bool> WasDeployed = new();
        public string? LastSaved;
    }

    /// <summary>Plan 1612: the part-window id prefix of an external module's own event: <c>External:&lt;id&gt;</c>.</summary>
    public const string ActionExternalPrefix = "External:";

    private readonly Dictionary<string, ExternalHost> _externalHosts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _externalNone = new(StringComparer.Ordinal);
    private uint _externalFlightIds;

    /// <summary>Plan 1611: how many parts of loaded vessels have externally supplied modules now.</summary>
    public int ExternalPartCount => _externalHosts.Count;

    /// <summary>Plan 1612: how many parts of vessel <paramref name="vesselIndex"/> have externally supplied modules now.</summary>
    public int ExternalPartCountOf(int vesselIndex)
    {
        var key = vesselIndex >= 0 && vesselIndex < World.Vessels.Count ? ExternalVesselKey(vesselIndex) : null;
        return key is null ? 0 : _externalHosts.Values.Count(h => h.VesselKey == key);
    }

    /// <summary>Plan 1611: true when experiment module <paramref name="module"/> of <paramref name="partId"/> (controlled vessel) is run by an external provider.</summary>
    public bool IsExternalExperiment(string partId, int module) => IsExternalExperiment(PrimaryVesselIndex, partId, module);

    /// <summary>Plan 1612: true when experiment module <paramref name="module"/> of <paramref name="partId"/> on vessel <paramref name="vesselIndex"/> is run by an external provider.</summary>
    public bool IsExternalExperiment(int vesselIndex, string partId, int module) => HostOf(vesselIndex, partId) is { } h && h.Part.OwnsExperiment(module);

    /// <summary>The key a mod provider knows vessel <paramref name="index"/> by (its persistent id; plan 2133: the head tells two craft with the same part ids apart by it).</summary>
    public string ExternalVesselKey(int index) => World.Vessels[index].Pid is { Length: > 0 } pid ? pid : "#" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Plan 1799: the controlled vessel's mod wheel colliders this physics step (the provider's <see cref="IExternalModuleProvider.TakeWheelDrives"/>), with
    /// its key; null when the provider has none on it (the stock layer never does).
    /// </summary>
    private (string Key, IReadOnlyList<ExternalWheelDrive> Drives)? ExternalWheelDrives()
    {
        if (ExternalModules.Provider is not { } provider || World.Vessels.Count <= PrimaryVesselIndex)
            return null;
        var key = ExternalVesselKey(PrimaryVesselIndex);
        var drives = provider.TakeWheelDrives(key);
        return drives.Count == 0 ? null : (key, drives);
    }

    /// <summary>
    /// Plan 1799: the contact elements with the mod wheels' live values in place of the stock spec's: the radius and travel, the spring and damper, a
    /// drive torque curve that gives the mod's motor torque at the current throttle (the step multiplies the curve by the throttle), and brakes at the
    /// mod's brake torque. <paramref name="anyBrake"/> is set when a mod wheel brakes, so the step treats the brake as held. Returns the same array when no
    /// element is a mod wheel.
    /// </summary>
    private static ContactElement[] WithExternalWheels(ContactElement[] elements, IReadOnlyList<ExternalWheelDrive> drives, double throttle, out bool anyBrake)
    {
        anyBrake = false;
        ContactElement[]? result = null;
        for (var i = 0; i < elements.Length; i++)
        {
            ExternalWheelDrive? drive = null;
            foreach (var d in drives)
                if (d.PartId == elements[i].PartId)
                {
                    drive = d;
                    break;
                }
            if (drive is null)
                continue;
            var e = elements[i];
            var radius = drive.RadiusMetres > 0 ? drive.RadiusMetres : e.RadiusMetres;
            var travel = drive.TravelMetres > 0 ? drive.TravelMetres : e.TravelMetres;
            var brakeNm = System.Math.Max(0.0, drive.BrakeTorqueNm);
            var hasBrake = brakeNm > 0;
            anyBrake |= hasBrake;
            // The curve is in kN m and the step's force is curve * 1000 / radius, times the throttle: divide the mod's torque by the throttle so the
            // product is the mod's torque (the mod already decides what it applies at this throttle).
            var throttleAbs = System.Math.Abs(throttle);
            var motorKn = throttleAbs > 1e-6 ? System.Math.Abs(drive.MotorTorqueNm) / 1000.0 / throttleAbs : 0.0;
            result ??= (ContactElement[])elements.Clone();
            result[i] = e with
            {
                Kind = Data.Parts.WheelKind.Motorized,
                RadiusMetres = radius,
                TravelMetres = travel,
                SpringNPerMetre = drive.SpringNPerMetre,
                DamperNSecPerMetre = drive.DamperNSecPerMetre,
                HasBrakes = hasBrake,
                BrakeForceLimitNewtons = hasBrake ? brakeNm / radius : 0.0,
                DriveTorqueCurve = FlatCurve(motorKn),
            };
        }
        return result ?? elements;
    }

    private static Periapsis.Sim.Curves.HermiteCurve FlatCurve(double value) => new(new[]
    {
        new Periapsis.Sim.Curves.Keyframe(0.0, value, 0.0, 0.0, true),
        new Periapsis.Sim.Curves.Keyframe(1000.0, value, 0.0, 0.0, true),
    });

    /// <summary>Plan 1799: reports each mod wheel's ground contact and spin (the rolling speed along its heading over its radius) to the provider.</summary>
    private void ReportExternalWheels(string key, IReadOnlyList<ExternalWheelDrive> drives, ContactElement[] elements, ContactElementState[] states, GroundContactState next)
    {
        if (ExternalModules.Provider is not { } provider)
            return;
        var vesselVelocity = next.Attitude.Inverse.Rotate(next.Velocity);
        var contacts = new List<ExternalWheelContact>(drives.Count);
        for (var i = 0; i < elements.Length; i++)
        {
            var e = elements[i];
            var drive = drives.FirstOrDefault(d => d.PartId == e.PartId);
            if (drive is null)
                continue;
            var radius = drive.RadiusMetres > 0 ? drive.RadiusMetres : e.RadiusMetres;
            var rolling = Periapsis.Sim.Math.Vec3.Dot(vesselVelocity, e.ForwardVesselFrame) / radius;
            contacts.Add(new ExternalWheelContact(e.PartId, states[i].InContact, rolling * 60.0 / (2.0 * System.Math.PI)));
        }
        provider.ReportWheelContacts(key, contacts);
    }

    private static string HostKey(string vesselKey, string partId) => vesselKey + "|" + partId;

    /// <summary>
    /// Plan 2118: carries out the decouplings a mod asked for (a winch's hook let go). Each cut subtree leaves its vessel as a piece of its own through the
    /// same split a stage's decoupler makes; the hosts of its parts move to the piece's key (the parts stay the same objects: a winch's cable joint is
    /// anchored to them), and the provider is told the key so it renames its provisional vessel. A split that is refused is reported and the provider keeps
    /// its provisional vessel (the mod sees the part decoupled, the flight does not).
    /// </summary>
    private void ApplyExternalDecouples(IExternalModuleProvider provider)
    {
        foreach (var request in provider.TakeDecoupleRequests())
        {
            var from = -1;
            for (var i = 0; i < World.Vessels.Count && from < 0; i++)
                if (string.Equals(ExternalVesselKey(i), request.VesselKey, StringComparison.Ordinal))
                    from = i;
            var before = World.Vessels.Count;
            var error = from < 0 ? "the vessel is gone" : SplitAtParts(from, new[] { request.CutPartId }, withEjection: false);
            var piece = -1;
            for (var i = before; i < World.Vessels.Count && piece < 0; i++)
                if (World.Vessels[i].AssemblyParts is { } pieceParts && pieceParts.Any(p => string.Equals(p.PartInstanceId, request.CutPartId, StringComparison.Ordinal)))
                    piece = i;
            if (error is not null || piece < 0)
            {
                Console.Error.WriteLine("[external-modules] a mod's decoupling of part " + request.CutPartId + " was not carried out: " + (error ?? "no piece was made"));
                provider.ConfirmDecouple(request.ProvisionalKey, null);
                continue;
            }
            var newKey = ExternalVesselKey(piece);
            foreach (var id in request.PartIds)
                if (_externalHosts.Remove(HostKey(request.VesselKey, id), out var host))
                {
                    host.VesselKey = newKey;
                    _externalHosts[HostKey(newKey, id)] = host;
                }
            provider.ConfirmDecouple(request.ProvisionalKey, newKey);
        }
    }

    /// <summary>
    /// Plan 2120: carries out the couplings a mod asked for (a winch's hook reeled home): the piece's one part joins the host vessel's list at the pose it has
    /// (a part cut off keeps its place in the craft's frame, so it is back where it hung), its tanks and mass come with it, the piece's vessel goes, and the
    /// hosts of its part move to the host vessel's key. The provider is told whether it merged.
    /// </summary>
    private void ApplyExternalCouples(IExternalModuleProvider provider)
    {
        foreach (var request in provider.TakeCoupleRequests())
        {
            int host = -1, piece = -1;
            for (var i = 0; i < World.Vessels.Count; i++)
            {
                var key = ExternalVesselKey(i);
                if (string.Equals(key, request.HostKey, StringComparison.Ordinal))
                    host = i;
                else if (string.Equals(key, request.PieceKey, StringComparison.Ordinal))
                    piece = i;
            }
            var merged = request.PieceJoinPartId is { } pieceJoin && request.HostJoinPartId is { } hostJoin
                ? host >= 0 && piece >= 0 && MergeVesselsAtJoin(host, piece, hostJoin, pieceJoin) // plan 2123: two vessels coupled where they stand
                : host >= 0 && piece > host && MergePieceBack(host, piece);
            if (merged)
                foreach (var id in request.PartIds)
                    if (_externalHosts.Remove(HostKey(request.PieceKey, id), out var hostObject))
                    {
                        hostObject.VesselKey = request.HostKey;
                        _externalHosts[HostKey(request.HostKey, id)] = hostObject;
                    }
            provider.ConfirmCouple(request, merged);
        }
    }

    /// <summary>
    /// Plan 2120: puts the one part of vessel <paramref name="piece"/> back on vessel <paramref name="host"/> (the piece's part keeps the pose it had in the
    /// craft's frame), with its dry mass and tanks, and removes the piece. False (nothing changes) for a piece of more than one part.
    /// </summary>
    private bool MergePieceBack(int host, int piece)
    {
        var h = World.Vessels[host];
        var p = World.Vessels[piece];
        if (h.AssemblyParts is not { Count: > 0 } hostParts || p.AssemblyParts is not { Count: 1 } pieceParts)
            return false;
        var part = pieceParts[0];
        var fresh = new List<CraftAssemblyPart>(hostParts) { part };
        var dryKg = p.Inventory?.DryMassKg ?? part.MassKg ?? 0.0;
        CommitPartChange(host, fresh, dryKg, null, part.PartName, p.Inventory?.Tanks);
        RemoveVesselCore(piece);
        if (host == PrimaryVesselIndex && _flight is { Mode: FlightMode.Physics } fs)
        {
            var body = FindBody(World, fs.DominantBodyId);
            var newVessel = World.Vessels[host].Vessel;
            var newPhys = PhysicsState.FromRails(newVessel, body.Mu, PrimaryInventory?.TotalMassKg ?? 1.0);
            if (IsLanded && newPhys.Position.SqrMagnitude > 0)
                newPhys = newPhys with { Velocity = Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(newPhys.Position, body.RotationPeriod) };
            _flight = FlightSession.FromPhysics(newPhys, fs.Policy, fs.Name).WithAttitude(fs.Attitude ?? _attitude);
        }
        RecomputeThrusterFromActivated();
        return true;
    }

    /// <summary>
    /// Plan 2123: two vessels a mod coupled (a Kerbal Attachment System link in its docked mode) become one where they stand: the piece's parts join the host's at
    /// the poses they have now (the world's own dock merge, told to join the two named parts and to move nothing), with the piece's tanks, crew and per-part records,
    /// and the piece goes. False (nothing changes) when the piece is the controlled vessel, a part id is on both vessels, or a vessel has no parts.
    /// </summary>
    private bool MergeVesselsAtJoin(int host, int piece, string hostPartId, string piecePartId)
    {
        if (host == piece || piece == PrimaryVesselIndex || World.Vessels[host].AssemblyParts is not { Count: > 0 } hostParts || World.Vessels[piece].AssemblyParts is not { Count: > 0 } pieceParts)
            return false;
        var used = new HashSet<string>(hostParts.Select(x => x.PartInstanceId), StringComparer.Ordinal);
        if (pieceParts.Any(x => used.Contains(x.PartInstanceId)))
            return false;
        var body = FindBody(World, World.Vessels[host].Vessel.DominantBodyId);
        var oldCom = CraftAssembly.ComputeCom(hostParts);
        var result = World.TryDock(host, piece, 1e12, 1e12, hostPartId, piecePartId, PoseNow(host, body), PoseNow(piece, body));
        if (!result.Success)
            return false;
        LockRevertIfControlled(host); // plan 2301: a join onto the controlled vessel is a dock
        ShiftIndicesAfterRemoval(piece);
        var survivor = host > piece ? host - 1 : host;
        var entry = World.Vessels[survivor];
        // The craft stands on the ground at a body-fixed point that is its centre of mass: when the combined one is elsewhere the point moves with it.
        var delta = CraftAssembly.ComputeCom(entry.AssemblyParts!) - oldCom;
        if (delta.SqrMagnitude > 1e-18 && entry.LandedBodyFixed is not null)
        {
            var (position, attitude) = HeldPieceAt(survivor, body, UniversalTime);
            var moved = position + attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(delta));
            World.SetLandedBodyFixed(survivor, BodyFixedFrame.FromInertial(moved, body.RotationAngleAt(UniversalTime)));
        }
        _unpacked.Remove(survivor);
        if (survivor == PrimaryVesselIndex && _flight is { Mode: FlightMode.Physics } fs)
        {
            var newPhys = PhysicsState.FromRails(World.Vessels[survivor].Vessel, body.Mu, PrimaryInventory?.TotalMassKg ?? 1.0);
            if (IsLanded && newPhys.Position.SqrMagnitude > 0)
                newPhys = newPhys with { Velocity = Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(newPhys.Position, body.RotationPeriod) };
            _flight = FlightSession.FromPhysics(newPhys, fs.Policy, fs.Name).WithAttitude(fs.Attitude ?? _attitude);
        }
        RecomputeThrusterFromActivated();
        return true;
    }

    /// <summary>
    /// Plan 2332 (N2a): the lit engines whose DLL module reports a flameout, so the thruster gives no thrust for them (the spec reads it only when rebuilt).
    /// </summary>
    private readonly HashSet<string> _modFlamedOut = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 2332 (N): the mod's own ignition result stands. An engine the sim lit this step (its part in <paramref name="ignited"/>, not held) whose DLL module the
    /// mod shut down (no ignitions left, a refused ignition) leaves the controlled vessel's activated set, as a shutdown from the part window does, so
    /// it gives no thrust and the stage readout shows it off. Its status line is posted once, when it has one. A multi-mode part is left as it is (Outcome).
    /// Plan 2332 (N2a): a reported flameout gives no thrust until it clears; the part stays activated, and the thruster is rebuilt when a flameout starts or clears.
    /// </summary>
    private void DropEnginesTheModsShutDown(IReadOnlyCollection<string> ignited)
    {
        if (ignited.Count == 0 || _partCatalogueByName is null || World.Vessels.Count <= PrimaryVesselIndex)
            return;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.ActivatedPartIds is not { Count: > 0 } activated)
            return;
        List<(string PartId, string? Status)>? dropped = null;
        var flameChanged = false;
        foreach (var partId in ignited)
        {
            if (!activated.Contains(partId) || !_partCatalogueByName.TryGetValue(PartNameOf(entry, partId), out var definition) || EngineModes.TryReadMultiMode(definition, out _))
                continue;
            var flamedOut = false;
            foreach (var moduleIndex in SuppliedEngineIndicesOf(definition))
            {
                var state = ExternalModules.EngineStateOf(partId, moduleIndex);
                if (state is null)
                    continue;
                if (state.FlameOut)
                    flamedOut = true;
                if (state is { Ignited: false })
                {
                    (dropped ??= new()).Add((partId, state.Status));
                    break;
                }
            }
            if (flamedOut ? _modFlamedOut.Add(partId) : _modFlamedOut.Remove(partId))
                flameChanged = true;
        }
        if (dropped is null)
        {
            if (flameChanged)
                RecomputeThrusterFromActivated();
            return;
        }
        var next = new HashSet<string>(activated, StringComparer.Ordinal);
        foreach (var (partId, status) in dropped)
        {
            next.Remove(partId);
            if (!string.IsNullOrWhiteSpace(status) && status != "Nominal")
                PostMessage(MessageCategory.Vessel, MessageSeverity.Warning, PartTitleOf(PartNameOf(entry, partId)), status);
        }
        World.SetActivatedPartIds(PrimaryVesselIndex, next);
        RecomputeThrusterFromActivated();
        ExternalModules.MarkFlightStateChanged();
    }

    /// <summary>Plan 2332 (N): the config indices of a definition's supplied engine modules (the engine family prefix, not a stock module), read once per definition.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Data.Parts.PartDefinition, int[]> SuppliedEngineModuleIndices = new();

    private static int[] SuppliedEngineIndicesOf(Data.Parts.PartDefinition definition) =>
        SuppliedEngineModuleIndices.GetValue(definition, static d =>
        {
            var indices = new List<int>();
            var moduleIndex = -1;
            foreach (var child in d.SourceNode.Nodes)
            {
                if (!string.Equals(child.Name, "MODULE", StringComparison.Ordinal))
                    continue;
                moduleIndex++;
                var names = child.GetValues("name");
                if (names.Count == 0)
                    continue;
                var name = names[0].Trim();
                if (!EngineModuleNames.IsStock(name) && name.StartsWith(EngineModuleNames.FamilyPrefix, StringComparison.Ordinal))
                    indices.Add(moduleIndex);
            }
            return indices.ToArray();
        });

    /// <summary>Plan 2123: where vessel <paramref name="index"/> is now (the inertial position of its centre of mass and its attitude): the controlled one's physics, a vessel in physics, or a held or rails vessel's record.</summary>
    private (Vec3 Position, Quat Attitude) PoseNow(int index, BodyRecord body)
    {
        if (index == PrimaryVesselIndex && TryPrimaryPhys(out var primary, out _))
            return (primary.Position, EffectiveAttitude);
        if (_unpacked.TryGetValue(index, out var live))
            return (live.Position, World.Vessels[index].Attitude ?? Quat.Identity);
        return HeldPieceAt(index, body, UniversalTime);
    }

    private ExternalHost? HostOf(int vesselIndex, string partId)
    {
        if (ExternalModules.Provider is null || vesselIndex < 0 || vesselIndex >= World.Vessels.Count || partId is null)
            return null;
        EnsureExternalHosts();
        return _externalHosts.TryGetValue(HostKey(ExternalVesselKey(vesselIndex), partId), out var h) ? h : null;
    }

    private IExternalPart? ExternalExperiment(int vesselIndex, string partId, int module) =>
        HostOf(vesselIndex, partId) is { } h && h.Part.OwnsExperiment(module) ? h.Part : null;

    /// <summary>
    /// Plan 1612: the vessels whose external modules run: the controlled one, then every craft within the load range of it. Plan 1959: a person outside
    /// (a vessel of one <see cref="EvaPartName"/> part) is loaded the same way, so its stand-in kerbal part gets a host (KIS's inventory is on it).
    /// </summary>
    private List<int> LoadedExternalVessels()
    {
        var list = new List<int>();
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return list;
        list.Add(PrimaryVesselIndex);
        if (!TryVesselInertialPosition(PrimaryVesselIndex, out var here))
            return list;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (i == PrimaryVesselIndex || World.Vessels[i].Kind is not (VesselKind.Craft or VesselKind.Eva) || World.Vessels[i].AssemblyParts is null)
                continue;
            // Plan 2328: a person outside stays loaded at any distance. Beyond the load range a craft is an unloaded vessel the mirror hands to the provider,
            // but the mirror has no route for a kerbal, so its suit stopped draining (TAC reads the vessel from the loaded stand-in); one kerbal part is cheap.
            if (TryVesselInertialPosition(i, out var there) && ((there - here).Magnitude <= ExternalModules.LoadRangeMetres || World.Vessels[i].Kind == VesselKind.Eva))
                list.Add(i);
        }
        return list;
    }

    /// <summary>
    /// Plan 2244: whether the sim runs vessel <paramref name="index"/> on rails this step while it stays loaded for the mods. The controlled craft is on rails
    /// when it has no physics (the rails warp dropped it, <see cref="AdvanceRailsCheckingContact"/>); a neighbour is on rails when it is outside the physics
    /// bubble (<c>_unpacked</c>) and not held on the ground (a held craft is the ground's hold, the same as in physics for a mod).
    /// </summary>
    private bool IsOnRailsForExternal(int index)
    {
        // Plan 2247: TryPrimaryPhys is true on rails too (it reads the rails record into a state), so it cannot say the craft is in physics; the flight's mode does.
        if (index == PrimaryVesselIndex)
            return PrimaryPhysics is null;
        return World.Vessels[index].LandedBodyFixed is null && !_unpacked.ContainsKey(index);
    }

    /// <summary>Builds a host for each part of a loaded vessel the provider supplies; drops hosts of parts that left or whose vessel unloaded.</summary>
    private IExternalModuleProvider? _externalBodiesGivenTo;

    /// <summary>
    /// Plan 2223: a save resume makes the mod host's world while it scales the saved parts (<see cref="FlightResume.Apply"/>, before any step or craft
    /// file gives the bodies). The world's first tick runs the mods' start with the bodies it has; with none, the home body has no orbit parent, and
    /// Kopernicus's start walks the home body's reference chain forever (the 41 % "restoring the saved flight" hang). The bodies go first, as the hub
    /// and the editor give them. <see cref="EnsureExternalHosts"/> gives them again once the flight runs (the mirror follows).
    /// </summary>
    internal void SupplyExternalBodiesBeforeResume()
    {
        if (ExternalModules.Provider is { } provider)
            provider.SupplySceneBodies(ExternalBodiesOf(World, HomeBodyName));
    }

    private void EnsureExternalHosts()
    {
        if (ExternalModules.Provider is not { } provider || World.Vessels.Count <= PrimaryVesselIndex || _partCatalogueByName is null)
            return;
        if (!ReferenceEquals(_externalBodiesGivenTo, provider))
        {
            // Plan 1629: the bodies and the terrain before the first part is made, so a module reading its vessel's body in OnStart finds one (the
            // mirror follows each step).
            _externalBodiesGivenTo = provider;
            provider.BeginFlightSession();
            // Plan 1688: the whole system. The stand-in numbers bodies as the original does (flightGlobalsIndex), whatever order they come in; before,
            // only the star and the home body were given here, as the order given was the numbering.
            provider.SupplySceneBodies(ExternalBodiesOf(World, HomeBodyName));
            SupplyExternalTerrain(provider);
        }
        // Plan 2254: the hosts of parts that left go before any part is made. A resume replaces the vessels the session started with (FlightResume removes
        // them from the world first), and their stand-ins still held their flight ids: a saved part that names one of those ids (a mod's saved link names the
        // part by it) took a new id, and the link saved with it came back to nothing (a tow bar over a pad craft that carries one: KAS logged a failed joint).
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var index in LoadedExternalVessels())
        {
            if (World.Vessels[index].AssemblyParts is not { } presentParts)
                continue;
            var presentVesselKey = ExternalVesselKey(index);
            foreach (var p in presentParts)
                present.Add(HostKey(presentVesselKey, p.PartInstanceId));
        }
        DisposeGoneExternalHosts(present);
        var seededFlightIds = false;
        var batchOpen = false;
        foreach (var index in LoadedExternalVessels())
        {
            var entry = World.Vessels[index];
            if (entry.AssemblyParts is not { } parts)
                continue;
            var vesselKey = ExternalVesselKey(index);
            foreach (var p in parts)
            {
                var key = HostKey(vesselKey, p.PartInstanceId);
                if (_externalHosts.ContainsKey(key) || _externalNone.Contains(key))
                    continue;
                if (p.PartName is null || !_partCatalogueByName.TryGetValue(p.PartName, out var def))
                {
                    _externalNone.Add(key);
                    continue;
                }
                string? saved = null;
                entry.ExternalModuleStates?.TryGetValue(p.PartInstanceId, out saved);
                // A resumed part keeps the flight id it was saved with (a mod's saved link names it): the ids this session hands out start above all of them.
                if (!seededFlightIds)
                {
                    seededFlightIds = true;
                    foreach (var other in LoadedExternalVessels())
                        if (World.Vessels[other].ExternalModuleStates is { Count: > 0 } states)
                            foreach (var text in states.Values)
                                _externalFlightIds = System.Math.Max(_externalFlightIds, ExternalModules.SavedFlightId(text));
                }
                var request = new ExternalPartRequest(def, p.PartInstanceId, ++_externalFlightIds, saved, index == PrimaryVesselIndex && StandingOnPadDeck, InstallRootForExternal(),
                    ScienceExperiments, ScienceBodies, ExperimentModulesOf(p.PartName), vesselKey, VesselNameOf(index))
                {
                    CraftModules = p.KeptModules,
                    BodyShownNames = ShownBody, // plan 2353: a mod reads a body's shown name (its displayName)
                    DefinitionOf = DefinitionOf, // the items a saved container holds need their prefabs before it loads
                    // Plan 1659: the part tree, stage and fuel links (a mod's staging simulation reads them in flight as in the editor).
                    ParentPartId = p.ParentInstanceId,
                    Stage = p.Stage,
                    FuelLineTargetPartId = p.FuelLineTargetInstanceId,
                    CrossFeed = p.CrossFeed,
                    SurfaceAttached = IsSurfaceChild(p),
                    // Plan 1713: the nodes the craft names for each link (the explosive node of a decoupler is one of them).
                    AttachLinks = p.AttachLinks?.Select(l => (l.NodeKey, l.OtherInstanceId)).ToList(),
                    Eva = ExternalEvaOf(index), // plan 2119: a kerbal's crew record is on its part before its modules start
                };
                // Plan 1781: a part whose host cannot be made is reported once and left out. It was retried on every query before (each HostOf calls this
                // method), and each retry threw again: the flight's exception storm and its CPU-bound frames.
                IExternalPart? made = null;
                try
                {
                    if (!batchOpen)
                    {
                        batchOpen = true;
                        provider.BeginPartBatch();
                    }
                    made = provider.CreatePart(request);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine("[external-modules] part " + p.PartName + " (id " + p.PartInstanceId + ") was not made: " + e.GetType().Name + ": " + e.Message);
                }
                if (made is not null)
                    _externalHosts[key] = new ExternalHost { Part = made, PartName = p.PartName, VesselKey = vesselKey, PartId = p.PartInstanceId, LastSaved = saved };
                else
                    _externalNone.Add(key);
            }
        }
        if (batchOpen)
        {
            try
            {
                provider.EndPartBatch();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[external-modules] the parts' start was not finished: " + e.GetType().Name + ": " + e.Message);
            }
        }
    }

    /// <summary>Plan 2254: disposes the hosts (and the no-host marks) of parts that are not in <paramref name="present"/>.</summary>
    private void DisposeGoneExternalHosts(HashSet<string> present)
    {
        foreach (var gone in _externalHosts.Keys.Where(k => !present.Contains(k)).ToList())
        {
            _externalHosts[gone].Part.Dispose();
            _externalHosts.Remove(gone);
        }
        _externalNone.RemoveWhere(k => !present.Contains(k));
    }

    /// <summary>
    /// Plan 1850: true when the part's only link to its parent is a surface link (<c>srfN</c>), so the part sits on the parent's side, not on a stack node.
    /// A part with a stack link to its parent is a stack child; a root has no parent and is false.
    /// </summary>
    internal static bool IsSurfaceChild(CraftAssemblyPart part)
    {
        if (part.ParentInstanceId is not { } parent || part.AttachLinks is not { } links)
            return false;
        var surface = false;
        foreach (var link in links)
        {
            if (!string.Equals(link.OtherInstanceId, parent, StringComparison.Ordinal))
                continue;
            if (!link.IsSurface)
                return false;
            surface = true;
        }
        return surface;
    }

    // Plan 1763: the stack links of each vessel's parts, rebuilt only when the vessel's part list is a new object; the same list object is kept while its links are equal.
    private readonly Dictionary<int, (IReadOnlyList<CraftAssemblyPart> Parts, IReadOnlyList<ExternalPartLink> Links)> _partLinksByVessel = new();

    private IReadOnlyList<ExternalPartLink> PartLinksOf(int index)
    {
        if (World.Vessels[index].AssemblyParts is not { } parts)
            return Array.Empty<ExternalPartLink>();
        if (_partLinksByVessel.TryGetValue(index, out var cached) && ReferenceEquals(cached.Parts, parts))
            return cached.Links;
        var links = new List<ExternalPartLink>();
        foreach (var p in parts)
            if (p.AttachLinks is { } own)
                foreach (var link in own)
                    if (!link.IsSurface)
                        links.Add(new ExternalPartLink(p.PartInstanceId, link.NodeKey, link.OtherInstanceId));
        IReadOnlyList<ExternalPartLink> result = cached.Links is { } old && old.SequenceEqual(links) ? old : links;
        _partLinksByVessel[index] = (parts, result);
        return result;
    }

    // Plan 1763: the model objects the controlled vessel's parts' modules turned off, by part instance id (a comma-separated list of object names; a part
    // with none is absent). Changed only when a module changes a part's objects; the head hides them by name, as it hides the jettisoned objects.
    private readonly Dictionary<string, string> _hiddenModelObjects = new(StringComparer.Ordinal);

    /// <summary>Plan 1763: the model objects the controlled vessel's parts' modules have turned off, by part instance id (comma-separated names); read-only.</summary>
    public IReadOnlyDictionary<string, string> HiddenModelObjects => _hiddenModelObjects;

    /// <summary>
    /// Plan 1763: the hidden model objects for the vessel a snapshot is taken of. Only the controlled vessel's changes are taken, but the sets are kept by part instance id, so a vessel that
    /// stops being the controlled one (a craft its person left, a docked-away half) keeps the last set of each of its parts: the head draws what it drew a frame before, not the model's
    /// own state with every module-hidden object shown again. A part id another vessel does not carry is never read for it (the adapter looks parts up by id).
    /// </summary>
    private IReadOnlyDictionary<string, string>? HiddenObjectsOfVessel(int vesselIndex) =>
        _hiddenModelObjects.Count > 0 ? _hiddenModelObjects : null;

    private void TakeExternalHiddenObjects(IExternalModuleProvider provider)
    {
        var primaryKey = ExternalVesselKey(PrimaryVesselIndex);
        foreach (var change in provider.TakeHiddenObjectChanges())
        {
            if (change.VesselKey != primaryKey)
                continue;
            if (change.Names.Count == 0)
                _hiddenModelObjects.Remove(change.PartId);
            else
                _hiddenModelObjects[change.PartId] = string.Join(",", change.Names);
        }
    }

    private static string? InstallRootForExternal() =>
        InstallRootSetting is { Length: > 0 } root ? root : null;

    /// <summary>
    /// Plan 1683: the controlled vessel's inertia about each assembly axis in t·m² (the world's axes = the vessel frame for the layer), from the same centre of
    /// mass and scalar the dynamics use (<see cref="MassOf"/>). Read once per step, and only while a provider runs.
    /// </summary>
    private (double X, double Y, double Z) ExternalAxisInertiaTonnes()
    {
        if (World.Vessels[PrimaryVesselIndex].AssemblyParts is not { Count: > 0 } parts)
            return (_momentOfInertia / 1000.0, _momentOfInertia / 1000.0, _momentOfInertia / 1000.0);
        var (com, scalar) = MassOf(parts);
        var a = Periapsis.Sim.Physics.MomentOfInertia.PerAxis(parts, com, scalar);
        return (a.X / 1000.0, a.Y / 1000.0, a.Z / 1000.0);
    }

    /// <summary>Vessel <paramref name="index"/> as external modules see it, or null when it cannot be told.</summary>
    private ExternalVesselState? ExternalVesselView(int index, double warpRate, IReadOnlyList<ExternalBody> bodies)
    {
        if (!TryBodyFixedOf(index, out var body, out var bodyFixed) || !TryVesselInertialPosition(index, out var inertial))
            return null;
        World.BodyPositions.TryGetValue(body.Id, out var centre);
        var relative = inertial - centre;
        var primary = index == PrimaryVesselIndex;
        var landed = IsVesselLanded(index);
        var attitude = primary ? EffectiveAttitude : World.Vessels[index].Attitude ?? Periapsis.Sim.Math.Quat.Identity;
        var up = ExternalUpInVessel(attitude, relative);
        double seaLevel;
        if (primary && TryGetPrimaryAltitudes(out _, out var primarySea))
            seaLevel = primarySea;
        else
            seaLevel = relative.Magnitude - (body.EquatorialRadius ?? 0.0);
        var situation = primary ? PrimarySituation() : ClassifySituation(landed, body, PositionOf(index, body), false);
        var biome = BiomeOfVessel(index);
        var lapV = ExternalModLaps ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        var (lat, lon, _) = BodyFixedFrame.ToSpherical(bodyFixed);
        var poses = new List<ExternalPartPose>();
        foreach (var p in World.Vessels[index].AssemblyParts ?? Array.Empty<CraftAssemblyPart>())
        {
            var pos = p.LocalPose.Position;
            var rot = p.LocalPose.Rotation;
            poses.Add(new ExternalPartPose(p.PartInstanceId, p.PartName ?? "", pos.X, pos.Y, pos.Z, rot.X, rot.Y, rot.Z, rot.W));
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.view.poses", ref lapV);
        var key = ExternalVesselKey(index);
        var own = new List<ExternalResource>();
        var totals = new Dictionary<string, (double Amount, double Max)>(StringComparer.Ordinal);
        if (World.Vessels[index].Inventory is { } inventory)
            foreach (var t in inventory.Tanks)
            {
                totals.TryGetValue(t.Definition.Name, out var sum);
                totals[t.Definition.Name] = (sum.Amount + t.Amount, sum.Max + t.MaxAmount);
                if (t.OwnerPartInstanceId is { } owner && (_externalWholeVessels || _externalHosts.ContainsKey(HostKey(key, owner))))
                    own.Add(new ExternalResource(owner, t.Definition.Name, t.Amount, t.MaxAmount));
            }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.view.inventory", ref lapV);
        // Plan 1665: the air at the controlled vessel (the jet readout's _lastAir is cleared when no jet runs, so it is sampled here).
        var flow = primary && TryPrimaryPhys(out var flowPhys, out var flowBody)
            ? Periapsis.Sim.Resources.JetThrust.AirAt(flowPhys.Position, flowPhys.Velocity, PrimaryAtmosphere(), flowBody.RotationPeriod)
            : default;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.view.air", ref lapV);
        // Plan 1932: the parts of the view that scan the vessel are named apart (the same values, read before the constructor).
        var mapBiome = MapBiomeOf(index, body, biome);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.view.biome", ref lapV);
        var groundBelow = landed ? ExternalGroundBelowOrigin(index, attitude, relative, up) : double.NaN;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.view.ground", ref lapV);
        var inertia = primary ? ExternalAxisInertiaTonnes() : default;
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.view.inertia", ref lapV);
        var temps = ExternalPartTemperatures(index, key);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.view.temps", ref lapV);
        return new ExternalVesselState(body.Name ?? "", (body.AtmosphereTopAltitude ?? 0.0) > 0, body.AtmosphereTopAltitude ?? 0.0, situation, primary && StandingOnPadDeck,
            seaLevel, lat * DegreesPerRadian, lon * DegreesPerRadian, biome is { IsFacility: true } f ? f.Key : "", mapBiome)
        {
            VesselKey = ExternalVesselKey(index),
            VesselName = VesselNameOf(index),
            CommLink = ExternalCommLinkOf(index), // plan 2360
            Active = primary,
            UniversalTime = World.UniversalTime,
            WarpRate = warpRate,
            BodyRelativePosition = (relative.X, relative.Y, relative.Z),
            BodyRelativeVelocity = !landed && PositionOf(index, body) is { } moving ? (moving.Velocity.X, moving.Velocity.Y, moving.Velocity.Z) : null, // plan 1629
            // Plan 1665: the airflow (surface velocity, Mach, density) for a mod's aerodynamics; the controlled vessel only.
            SurfaceVelocity = primary && TryPrimaryPhys(out var air, out var airBody)
                && (air.Velocity - BodyFixedFrame.SurfaceVelocity(air.Position, airBody.RotationPeriod)) is { } sv ? (sv.X, sv.Y, sv.Z) : null,
            OnRails = IsOnRailsForExternal(index),
            Mach = flow.Mach,
            AirDensity = flow.Density,
            Parts = poses,
            PartLinks = PartLinksOf(index), // plan 1763
            Bodies = bodies,
            PartResources = own,
            ResourceTotals = totals.Select(kv => new ExternalResource("", kv.Key, kv.Value.Amount, kv.Value.Max)).ToList(),
            PartTemperatures = temps,
            ThermalFlowIn = primary ? _thermalFlowIn : null, // plan 2359 (slice B)
            PartSkinTemperatures = ExternalPartSkinTemperatures(index, key), // plan 2359 (slice E2)
            GroundBelowMetres = groundBelow,
            MainThrottle = primary ? _controls.Throttle : 0.0,
            WheelBrake = primary && _controls.Brake > 0.5, // plan 1799
            WheelSteer = primary ? System.Math.Clamp(_controls.YawRate + _controls.WheelSteer, -1.0, 1.0) : 0.0, // plan 1810: the stock wheels' steer command
            SurfaceCommand = primary ? (_controlSurfaces.LastCommand.X, _controlSurfaces.LastCommand.Y, _controlSurfaces.LastCommand.Z) : default, // plan 1681
            PlayerControls = primary ? ToAutopilotConvention(_pilotControls ?? _controls) : new ExternalAutopilotCommand(0, 0, 0, 0, 0, 0, 0), // plan 1680
            MomentOfInertia = inertia, // plan 1683: per axis (was the scalar on every axis)
            // Plan 1683; plan 1686: the original counts the stage last fired (one above the first stage before launch), ours the stage the next press
            // fires, so it is ours plus one. As ours the autopilot took the engines' stage for fired and dropped the boosters at lift-off.
            CurrentStage = primary ? CurrentStage + 1 : -1,
            // Plan 1680: an axial vector through the reflecting body-to-assembly map takes a sign: the autopilot's rate feedback was positive (it never braked)
            // until it was negated [C: measured with its attitude hold, plan 1680's harness].
            AngularVelocity = primary ? ExternalVesselState.AssemblyAngularVelocity(AngularVelocity) : default,
            CentreOfMassAssembly = primary && _externalCentreOfMassAssembly is { } comA ? (comA.X, comA.Y, comA.Z) : null, // plan 1682
            // Plan 2122: the centre of mass of the vessel's parts as they are in the list now (what a split places its pieces by), for every vessel: the controlled
            // vessel's own one above is the step's last and a split changes the parts in between, which moved the hook 0.3 m at Release.
            PartsCentreOfMassAssembly = World.Vessels[index].AssemblyParts is { Count: > 0 } framedParts && CraftAssembly.ComputeCom(framedParts) is var framedCom ? (framedCom.X, framedCom.Y, framedCom.Z) : null,
            StaticPressureKpa = primary ? PrimaryAmbientPressureAtm * 101.325 : 0.0, // plan 1622
            IgnitedParts = primary && WithoutHeldEngines(World.Vessels[index].ActivatedPartIds) is { } ignited ? ignited : Array.Empty<string>(),
            StarvedParts = primary && _starvedEnginePartIds is { } starved ? starved : Array.Empty<string>(), // plan 1686
            // Plan 2112: the engine mode of a multi-mode part (the dictionary is empty for a craft with none).
            SecondaryModeParts = World.Vessels[index].EngineModes is { Count: > 0 } modes ? modes.Where(kv => kv.Value).Select(kv => kv.Key).ToList() : Array.Empty<string>(),
            UpInVessel = up,
            Attitude = (attitude.X, attitude.Y, attitude.Z, attitude.W),
            Eva = ExternalEvaOf(index), // plan 2119
            Crew = ExternalCrewOf(index), // plan 2311 (slice B)
        };
    }

    /// <summary>
    /// Plan 2119: the person that vessel <paramref name="index"/> is, for a provider that gives their stand-in part a crew record and a walking state: the name, the
    /// trait from the roster's role, ladder (the vessel's hold), jetpack and helmet (the controlled person's switches; another person's are the start state, jetpack off
    /// and helmet on) and the propellant they carry. Null for a vessel that is not a person.
    /// </summary>
    private ExternalEvaState? ExternalEvaOf(int index)
    {
        var entry = World.Vessels[index];
        if (entry.Kind != VesselKind.Eva || entry.Crew?.Values.SelectMany(n => n).FirstOrDefault() is not { } name)
            return null;
        var trait = World.Roster.Find(name)?.Role.ToString() ?? "Pilot";
        var tank = entry.Inventory?.IndexOf(EvaPropellantName) ?? -1;
        var fuel = tank >= 0 ? entry.Inventory!.Tanks[tank].Amount : 0.0;
        var primary = index == PrimaryVesselIndex;
        var female = World.Roster.Find(name)?.Female == true;
        return new ExternalEvaState(name, trait, entry.EvaHold is not null, primary && RcsEnabled && fuel > 0, fuel, !primary || EvaHelmetOn, female);
    }

    /// <summary>The roster node a person's external-module state (a mod's inventory on the person's part) is kept in between two trips outside.</summary>
    private const string PersonExternalStateNode = "PERIAPSIS_EVA_MODULES";

    /// <summary>
    /// Plan 2119: a person boarding takes what a mod keeps on their stand-in part (KIS's inventory with its items) home to the roster, as their own items go
    /// (<see cref="KeepPersonInventory"/>); <see cref="SeedPersonExternalState"/> hands it back when they step out. The text is the part's saved state of the last step.
    /// </summary>
    private void KeepPersonExternalState(int vesselIndex, string crewName)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return;
        var entry = World.Vessels[vesselIndex];
        if (entry.AssemblyParts is not { Count: > 0 } parts || entry.ExternalModuleStates is not { } states || !states.TryGetValue(parts[0].PartInstanceId, out var text))
            return;
        var node = new Periapsis.Data.Config.ConfigNode(PersonExternalStateNode, new Periapsis.Data.Config.ConfigElement[]
        {
            new Periapsis.Data.Config.ConfigPair("state", ExternalModules.Format(new Dictionary<string, string> { ["state"] = text })),
        });
        World.Roster.Update(crewName, m => m.WithNode(node));
    }

    /// <summary>
    /// Plan 2119: the state <see cref="KeepPersonExternalState"/> kept goes to the new person's part (a provider's host reads it when it is made) and is taken from
    /// the roster at once, so a person who is lost outside does not come back with the items a second time.
    /// </summary>
    private void SeedPersonExternalState(int vesselIndex, string partId, string crewName)
    {
        if (World.Roster.Find(crewName)?.NodeOf(PersonExternalStateNode) is not { } node
            || ExternalModules.Parse(node.GetValues("state") is { Count: > 0 } v ? v[0] : null) is not { } map || !map.TryGetValue("state", out var text))
            return;
        World.SetExternalModuleStates(vesselIndex, new Dictionary<string, string>(StringComparer.Ordinal) { [partId] = text });
        World.Roster.Update(crewName, m => m.WithNode(new Periapsis.Data.Config.ConfigNode(PersonExternalStateNode)));
    }

    /// <summary>
    /// Plan 1616: the map biome under vessel <paramref name="index"/>, also when it stands on a facility (the facility is <c>LandedAt</c>). The original's
    /// biome map has a biome under the pad too, and DMagic's seismic handler names its subject from the map alone (its published source, <c>makeData</c>) [P];
    /// before, the stand-in read an empty biome on the pad.
    /// </summary>
    private string MapBiomeOf(int index, BodyRecord body, BiomeResult? biome)
    {
        if (biome is { IsFacility: false } b)
            return b.Name;
        if (_biomes is null || PositionOf(index, body) is not { } state)
            return "";
        return _biomes.AtInertialPosition(body.Id, state.Position, body.RotationAngleAt(UniversalTime))?.Name ?? "";
    }

    /// <summary>Plan 1615: the local up (radial from the body's centre) carried into the vessel's assembly frame through its attitude.</summary>
    private static (double X, double Y, double Z) ExternalUpInVessel(Periapsis.Sim.Math.Quat attitude, Periapsis.Sim.Math.Vec3 relative)
    {
        if (relative.Magnitude < 1e-9)
            return (0, 1, 0);
        var inBody = attitude.Inverse.Rotate(relative.Normalized);
        var a = Periapsis.Sim.Craft.CraftAssembly.BodyToAssemblyPosition(inBody).Normalized;
        return (a.X, a.Y, a.Z);
    }

    /// <summary>
    /// Plan 1616: how far below the assembly frame's origin (where the part poses are measured from), along the local up <paramref name="up"/> (assembly
    /// frame), the ground a landed vessel rests on lies: the plane through its lowest point, our contact boxes' clearance below the centre of mass (what the
    /// pad and terrain holds rest it on) [P]. Plan 1615 took our terrain contact radius under the centre of mass and measured it from the centre: on the pad
    /// that is the terrain under the deck, 6.3 m below a craft standing on the deck, and the provider measured it from the assembly origin.
    /// </summary>
    private double ExternalGroundBelowOrigin(int index, Periapsis.Sim.Math.Quat attitude, Periapsis.Sim.Math.Vec3 relative, (double X, double Y, double Z) up)
    {
        var parts = World.Vessels[index].AssemblyParts;
        if (parts is not { Count: > 0 } || relative.Magnitude < 1e-9)
            return double.NaN;
        var primary = index == PrimaryVesselIndex;
        var clearance = primary ? LowestPointBelowComMetres(relative.Normalized) : PieceClearance(parts, attitude, relative);
        var com = primary ? MassOf(parts).Com : Periapsis.Sim.Craft.CraftAssembly.ComputeCom(parts);
        return clearance - (com.X * up.X + com.Y * up.Y + com.Z * up.Z);
    }

    /// <summary>Plan 1612: the system's bodies for external modules (the root first), positions now (one list per step, shared by every vessel's view).</summary>
    private static IReadOnlyList<ExternalBody> ExternalBodiesOf(Periapsis.Sim.World.World world, string? home = null)
    {
        var list = new List<ExternalBody>();
        foreach (var b in world.Bodies.OrderBy(b => b.ParentId.HasValue ? 1 : 0))
        {
            var parent = b.ParentId is int pid ? world.Bodies.FirstOrDefault(x => x.Id == pid).Name : null;
            var e = b.Ephemeris?.Elements;
            world.BodyPositions.TryGetValue(b.Id, out var at);
            list.Add(new ExternalBody(b.Name ?? "", parent, b.EquatorialRadius ?? 0.0, b.Mu, b.RotationPeriod ?? 0.0, (b.AtmosphereTopAltitude ?? 0.0) > 0, b.AtmosphereTopAltitude ?? 0.0,
                e?.SemiMajorAxis ?? 0.0, e?.Eccentricity ?? 0.0, e?.InclinationDegrees ?? 0.0, e?.LongitudeOfAscendingNodeDegrees ?? 0.0, e?.ArgumentOfPeriapsisDegrees ?? 0.0,
                e?.MeanAnomaly ?? 0.0, e?.Epoch ?? 0.0, (at.X, at.Y, at.Z)) { Home = home is not null && string.Equals(b.Name, home, StringComparison.Ordinal), ShownName = b.ShownName });
        }
        return list;
    }

    private IExternalModuleProvider? _externalAtmosphereGivenTo;

    /// <summary>Plan 1625: the provider asks for every loaded vessel whole (<see cref="IExternalModuleProvider.WantsWholeVessels"/>), read each step.</summary>
    private bool _externalWholeVessels;

    /// <summary>Plan 1625: the loaded vessels whose vessel-level saved text was handed to the provider since they loaded.</summary>
    private readonly HashSet<string> _externalVesselStates = new(StringComparer.Ordinal);

    /// <summary>
    /// Plan 1629: our terrain for the external modules. The mirror's latitude and longitude are <see cref="BodyFixedFrame.ToSpherical"/>'s (longitude from
    /// +X towards +Y); the elevation maps are read in <see cref="BodyFixedFrame.ToElevationSpherical"/>'s (longitude from +Y towards +X), so the map's
    /// longitude is a quarter turn less the mirror's.
    /// Plan 1630: public, so the hub and the editor give the same terrain before their scene starts (SCANsat's big map in the space centre paints it).
    /// </summary>
    public void SupplyExternalTerrain(IExternalModuleProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (ElevationSampler is not { } sampler)
            return;
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var b in World.Bodies)
            if (b.Name is { } n && sampler.HasTerrain(b.Id))
                ids[n] = b.Id;
        const double rad = System.Math.PI / 180.0;
        provider.SupplyTerrain((body, latDeg, lonDeg) =>
            ids.TryGetValue(body ?? "", out var id) && sampler.TryGetElevationMetres(id, latDeg * rad, System.Math.PI / 2 - lonDeg * rad, out var h) ? h : null);
        // Plan 1685: the biome maps too (SCANsat's biome map read an empty stand-in map), in the same frame as the terrain.
        if (Biomes is not { } biomes)
            return;
        var mapIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var lists = new Dictionary<string, IReadOnlyList<ExternalBiome>>(StringComparer.Ordinal);
        foreach (var b in World.Bodies)
        {
            if (b.Name is not { } n || !biomes.Catalogue.TryGetMap(b.Id, out var map))
                continue;
            mapIds[n] = b.Id;
            var named = biomes.BiomesOf(b.Id);
            var list = new List<ExternalBiome>(map.Attributes.Count);
            for (var i = 0; i < map.Attributes.Count; i++)
            {
                var a = map.Attributes[i];
                list.Add(new ExternalBiome(a.Name, i < named.Count ? named[i].DisplayName : a.Name, a.R / 255f, a.G / 255f, a.B / 255f));
            }
            lists[n] = list;
        }
        provider.SupplyBiomes(
            body => lists.TryGetValue(body ?? "", out var l) ? l : null,
            (body, latDeg, lonDeg) => mapIds.TryGetValue(body ?? "", out var id)
                && biomes.Catalogue.Lookup(id, latDeg * rad, System.Math.PI / 2 - lonDeg * rad) is { } s ? s.AttributeIndex : null);
    }

    private IExternalModuleProvider? _externalLinksGivenTo; // plan 1760

    /// <summary>Plan 2169: false for the ticks of a rendered frame before its last (<see cref="StepFrame"/> sets it), so the mods' GUI pass runs once a frame under physics warp; true for any other step.</summary>
    private bool _externalGuiPassDue = true;

    /// <summary>
    /// Plan 1932: PERIAPSIS_MOD_LAPS=1 (with the frame profiler) gives the external-module step its own laps (<c>ext.*</c>), so the time the profile did not
    /// name is named. A lap is a no-op while the profiler is off (its mark is 0).
    /// </summary>
    private static readonly bool ExternalModLaps = System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_LAPS") == "1";

    /// <summary>One step of the external modules (after the science tick): mirror every loaded vessel, advance, copy their results in, drop what left, save.</summary>
    private void TickExternalModules(double seconds, double warpRate = 1.0)
    {
        _externalAutopilot = null; // plan 1680: a command lasts one step
        if (ExternalModules.Provider is not { } provider)
            return;
        RemovePendingEvaVessels(); // plan 2328
        // Plan 2080: a clock step of the space centre or the station is not a flight. The provider's flight step would enter the flight scene (its addons and
        // windows came back in the hub's warp), and the vessel's mod code does not run outside a flight, as in the original.
        if (ClockStepOutsideFlight)
        {
            _externalAero = null;
            _externalPartLoad = null;
            // Plan 2322: the craft beyond the load range keep their life support on the game clock while the space centre or the station passes time.
            provider.HoldWorkingFolder(() => TickClockOutsideFlight(provider, seconds, warpRate));
            return;
        }
        // Plan 1932: the whole step runs with the provider's working folder held (its calls nest in one folder change, not two per call).
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("ext.whole-step"))
            provider.HoldWorkingFolder(() => TickExternalModulesHeld(provider, seconds, warpRate));
    }

    /// <summary>
    /// Plan 2322: a clock step of the space centre or the station. The unloaded craft are mirrored as in a flight step, the provider's scene ticks on the
    /// game clock, and the changes the tick made to the craft's tanks are read back at once (a mirror after the tick finds them), so the sim holds the
    /// reduced amounts when the player goes back to a craft. The loaded craft are not stepped here (no flight).
    /// </summary>
    private void TickClockOutsideFlight(IExternalModuleProvider provider, double seconds, double warpRate)
    {
        MirrorUnloadedExternal(provider, seconds);
        provider.StepClock(seconds, UniversalTime, warpRate);
        MirrorUnloadedExternal(provider, 0.0, force: true);
        // Plan 2328: a person the clock step's mods killed leaves the craft now, not at the next flight step (the space centre and the station have no flight step).
        ApplyExternalCrewLosses(provider);
    }

    private void TickExternalModulesHeld(IExternalModuleProvider provider, double seconds, double warpRate)
    {
        var lap = ExternalModLaps ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        if (!ReferenceEquals(_externalLinksGivenTo, provider))
        {
            // Plan 1760: the flight's vessel links, once per provider (a mod's joint that joins two craft holds them here).
            _externalLinksGivenTo = provider;
            provider.SupplyVesselLinks(this);
        }
        if (!ReferenceEquals(_externalAtmosphereGivenTo, provider))
        {
            // Plan 1624: the bodies' air, once per provider (our models by body name).
            _externalAtmosphereGivenTo = provider;
            var byName = new Dictionary<string, Periapsis.Sim.Aero.AtmosphereSource>(StringComparer.Ordinal);
            if (_atmospheresByBodyId is { } atms)
                foreach (var b in World.Bodies)
                    if (b.Name is { } n && atms.TryGetValue(b.Id, out var a))
                        byName[n] = a;
            provider.SupplyAtmosphere((body, altitude) => byName.TryGetValue(body ?? "", out var a) ? ExternalSceneBodies.Sample(a, altitude) : null);
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.supply-once", ref lap);
        _externalHeatWatts = null;
        _externalWholeVessels = provider.WantsWholeVessels; // plan 1625
        var wantsSteps = provider.WantsFlightSteps; // plan 1642
        // Plan 1983: the hosts are brought up to date before the mirror. A craft that left the load range has its hosts disposed here, and the provider's
        // mirror then sees no DLL part of it (its guard skips a craft that still has one); mirrored first, the craft stayed loaded for a step.
        ApplyExternalDecouples(provider); // plan 2118
        ApplyExternalWorldChanges(provider); // plan 2119 (slice 4)
        ApplyExternalCouples(provider); // plan 2120
        EnsureExternalHosts();
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.ensure-hosts", ref lap);
        MirrorUnloadedExternal(provider, seconds);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.mirror-unloaded", ref lap);
        if (_externalHosts.Count == 0 && !_externalWholeVessels && !wantsSteps)
            return;
        var views = new List<(int Index, ExternalVesselState View)>();
        var bodies = ExternalBodiesOf(World, HomeBodyName);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.bodies", ref lap);
        foreach (var index in LoadedExternalVessels())
        {
            var key = ExternalVesselKey(index);
            // Plan 1642: a provider that wants the flight stepped (a mod that is only addons and scenarios) gets at least the controlled vessel.
            if ((_externalWholeVessels || _externalHosts.Values.Any(h => h.VesselKey == key) || (wantsSteps && index == PrimaryVesselIndex))
                && ExternalVesselView(index, warpRate, bodies) is { } view)
                views.Add((index, view));
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.views", ref lap); // includes the ext.view.* laps of ExternalVesselView
        if (views.Count == 0)
            return;
        // Plan 1625: a vessel stepped for the first time since it loaded gets its vessel-level modules' saved text first.
        foreach (var (index, view) in views)
            if (_externalVesselStates.Add(view.VesselKey))
            {
                string? savedVessel = null;
                World.Vessels[index].ExternalModuleStates?.TryGetValue(ExternalModules.VesselStateKey, out savedVessel);
                provider.LoadVesselState(view.VesselKey, savedVessel);
            }
        _externalVesselStates.RemoveWhere(k => !views.Any(v => v.View.VesselKey == k));
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.load-state", ref lap);
        // Plan 2093: the controlled vessel's parts are named to a hosted aerodynamics provider for this step only, so it writes each part's load for the stress pass.
        ExternalModules.AeroPartBuffer = StressAeroBufferForStep();
        try
        {
            provider.SetGuiPassDue(_externalGuiPassDue); // plan 2169: one GUI pass a rendered frame, not one a tick
            ExternalModules.MarkFlightStateChanged(); // plan 2332 (L2): the vessel states loaded above and the step below change what an engine reads
            provider.Step(seconds, views.Select(v => v.View).ToList());
            ExternalModules.MarkFlightStateChanged();
            // Plan 2332 (N): an engine the sim lit this step that the mod shut down (no ignitions left, a refused ignition, a flameout) leaves the activated set.
            DropEnginesTheModsShutDown(views.FirstOrDefault(v => v.Index == PrimaryVesselIndex).View?.IgnitedParts ?? Array.Empty<string>());
        }
        finally
        {
            ExternalModules.AeroPartBuffer = null;
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.provider-step", ref lap);
        ApplyExternalCrewLosses(provider); // plan 2311 (slice B)
        // Plan 1673: a hosted aerodynamics mod's load on the controlled vessel, for the next physics step (opt-in).
        _externalAero = null;
        if (ExternalModules.ReplaceAerodynamics)
            foreach (var (vesselIndex, view) in views)
                if (vesselIndex == PrimaryVesselIndex)
                    _externalAero = provider.TakeAeroForces(view.VesselKey);
        // Plan 1794: the forces the mods' bodies applied to the controlled vessel (a DLL engine's thrust), for the physics steps until the next external step.
        _externalPartLoad = null;
        foreach (var (vesselIndex, view) in views)
            if (vesselIndex == PrimaryVesselIndex)
                _externalPartLoad = provider.TakePartLoad(view.VesselKey);
            else
                ApplyExternalLoadToPiece(vesselIndex, provider.TakePartLoad(view.VesselKey), seconds);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.take-forces", ref lap);
        TakeExternalAutopilot(provider, views.FirstOrDefault(v => v.Index == PrimaryVesselIndex).View?.VesselKey); // plan 1680
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.take-autopilot", ref lap);
        TakeExternalHiddenObjects(provider); // plan 1763
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.take-hidden", ref lap);
        foreach (var (vesselIndex, view) in views)
        {
            Dictionary<string, string>? saves = null;
            foreach (var host in _externalHosts.Values.Where(h => h.VesselKey == view.VesselKey).ToList())
            {
                AddExternalTanks(vesselIndex, host.PartId, host.Part.TakeAddedResources());
                ApplyExternalResources(vesselIndex, host.PartId, host.Part.TakeResourceChanges());
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.host.resources", ref lap);
                // Plan 1614: the heat the modules added (AddThermalFlux) heats the part in our thermal model, as a port's InternalHeatKw does. Only the
                // controlled vessel has a thermal step (the others relax on rails), so only its parts take it.
                var heatKw = host.Part.TakeHeatKw();
                if (vesselIndex == PrimaryVesselIndex && System.Math.Abs(heatKw) > 1e-12)
                {
                    _externalHeatWatts ??= new Dictionary<string, double>(StringComparer.Ordinal);
                    _externalHeatWatts.TryGetValue(host.PartId, out var sofar);
                    _externalHeatWatts[host.PartId] = sofar + heatKw * 1000.0;
                }
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.host.heat", ref lap);
                SyncExternalScience(vesselIndex, host.PartId, host, view);
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.host.science", ref lap);
                var text = host.Part.SaveState();
                Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.host.save-state", ref lap);
                if (!string.Equals(text, host.LastSaved, StringComparison.Ordinal))
                {
                    host.LastSaved = text;
                    saves ??= World.Vessels[vesselIndex].ExternalModuleStates is { } cur ? new Dictionary<string, string>(cur, StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal);
                    saves[host.PartId] = text;
                }
            }
            var vesselText = provider.SaveVesselState(view.VesselKey); // plan 1625
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.vessel-save", ref lap);
            if (vesselText is not null)
            {
                var current = World.Vessels[vesselIndex].ExternalModuleStates;
                string? before = null;
                current?.TryGetValue(ExternalModules.VesselStateKey, out before);
                if (!string.Equals(before, vesselText, StringComparison.Ordinal))
                {
                    saves ??= current is { } cur ? new Dictionary<string, string>(cur, StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal);
                    saves[ExternalModules.VesselStateKey] = vesselText;
                }
            }
            if (saves is not null)
                World.SetExternalModuleStates(vesselIndex, saves);
            Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.set-states", ref lap);
        }
    }

    private void SyncExternalScience(int vesselIndex, string partId, ExternalHost host, ExternalVesselState view)
    {
        // Plan 1979: the port's list, then the modules a mod runs that the port does not list (DMagic's magnetometer): their indices follow the port's.
        var modules = ExperimentModulesOf(host.PartName);
        var count = System.Math.Max(modules.Count, host.Part.ExperimentCount);
        for (var k = 0; k < count; k++)
        {
            if (!host.Part.OwnsExperiment(k))
                continue;
            if (!host.HandedOver.TryGetValue(k, out var handed))
                host.HandedOver[k] = handed = new HashSet<string>(StringComparer.Ordinal);
            var state = ScienceStateOf(vesselIndex, partId);
            var held = state.Module(k);
            // A result we copied in that is no longer in the session's state left the part (taken, stored, transmitted, recovered): the module drops it.
            foreach (var subject in handed.ToList())
            {
                if (held.Data is { } d && string.Equals(d.SubjectId, subject, StringComparison.Ordinal))
                    continue;
                host.Part.Discard(k, subject);
                handed.Remove(subject);
            }
            var deployed = host.Part.Deployed(k);
            foreach (var r in host.Part.Held(k))
            {
                if (handed.Contains(r.SubjectId) || held.Data is not null)
                    continue;
                var data = ToScienceData(r, k < modules.Count ? modules[k].ExperimentId : "", view);
                SetScienceState(vesselIndex, partId, ScienceStateOf(vesselIndex, partId).WithModule(new ExperimentModuleState(k, true, false, data)));
                handed.Add(r.SubjectId);
                RaiseScience(ScienceEventKind.Collected, VesselNameOf(vesselIndex), partId, data, 0.0);
                PostMessage(Periapsis.Sim.Messages.MessageCategory.Science, Periapsis.Sim.Messages.MessageSeverity.Good, ExtText("#PERI_sci_recorded", data.Title),
                    ExtText("#PERI_sci_recorded_text", ExtText("#PERI_sci_note", ShownBody(data.BodyName), data.Situation.Words())), toast: true);
                held = ScienceStateOf(vesselIndex, partId).Module(k);
            }
            var had = host.WasDeployed.TryGetValue(k, out var was);
            if (!had || was != deployed)
            {
                host.WasDeployed[k] = deployed;
                if (had || deployed)
                    PlayExperimentAnimation(vesselIndex, partId, host.PartName, open: deployed, clipOwner: host.Part.ReplacesPortControls); // plan 1981
                if (!deployed && held.Data is null && held.Deployed)
                    SetScienceState(vesselIndex, partId, ScienceStateOf(vesselIndex, partId).WithModule(new ExperimentModuleState(k, false, false, null)));
            }
        }
    }

    /// <summary>
    /// Plan 1612: what an external part's modules moved: a change in the part itself goes to its own tanks, one in the pool is spread over the vessel's tanks
    /// of that resource in tank order (filling or draining each in turn) <c>[H]</c>.
    /// </summary>
    /// <summary>
    /// Plan 2360: the tanks an external part's modules gave it after the craft was built (the life-support mod's supplies on a pod in a flight the head
    /// boots straight into) join the part's own tanks, stage 0 and flowing to the whole vessel as a config tank does; a resource the part already holds is left.
    /// </summary>
    private void AddExternalTanks(int vesselIndex, string partId, IReadOnlyList<ExternalResource> added)
    {
        if (added.Count == 0 || World.Vessels[vesselIndex].Inventory is not { } inventory)
            return;
        var tanks = inventory.Tanks.ToList();
        var count = tanks.Count;
        foreach (var a in added)
        {
            if (tanks.Any(t => string.Equals(t.OwnerPartInstanceId, partId, StringComparison.Ordinal) && string.Equals(t.Definition.Name, a.Name, StringComparison.Ordinal)))
                continue;
            var density = _resourceDensities is not null && _resourceDensities.TryGetValue(a.Name, out var d) ? d : CraftResourceBuilder.DefaultUnknownDensity;
            tanks.Add(Periapsis.Sim.Resources.ResourceTank.Create(Periapsis.Sim.Resources.ResourceDefinition.Create(a.Name, density), System.Math.Clamp(a.Amount, 0.0, a.Max), a.Max, 0, ownerPartInstanceId: partId));
        }
        if (tanks.Count != count)
            World.ReplaceInventory(vesselIndex, inventory.WithTanks(tanks));
    }

    private void ApplyExternalResources(int vesselIndex, string partId, IReadOnlyList<ExternalResourceChange> changes)
    {
        if (changes.Count == 0 || World.Vessels[vesselIndex].Inventory is not { } inventory)
            return;
        var tanks = inventory.Tanks.ToArray();
        foreach (var c in changes)
        {
            var remaining = c.Delta;
            for (var i = 0; i < tanks.Length && System.Math.Abs(remaining) > 1e-12; i++)
            {
                var t = tanks[i];
                if (!string.Equals(t.Definition.Name, c.Name, StringComparison.Ordinal) || c.OwnPart && !string.Equals(t.OwnerPartInstanceId, partId, StringComparison.Ordinal))
                    continue;
                var room = remaining > 0 ? t.MaxAmount - t.Amount : -t.Amount;
                var applied = remaining > 0 ? System.Math.Min(remaining, room) : System.Math.Max(remaining, room);
                tanks[i] = t.WithAmount(t.Amount + applied);
                remaining -= applied;
            }
        }
        World.ReplaceInventory(vesselIndex, inventory.WithTanks(tanks));
    }

    /// <summary>Plan 1612: the part-window readouts of a part's external modules (label, value), or empty.</summary>
    public IReadOnlyList<(string Label, string Value)> ExternalReadouts(int vesselIndex, string partInstanceId) =>
        HostOf(vesselIndex, partInstanceId) is { } host ? host.Part.Readouts(vesselIndex == PrimaryVesselIndex) : Array.Empty<(string, string)>();

    /// <summary>Plan 1614: the part-window id prefix of an external module's editable field (slider or switch): <c>ExternalField:&lt;id&gt;</c>.</summary>
    public const string ActionExternalFieldPrefix = "ExternalField:";

    /// <summary>Plan 1614: heat (W) external modules put into the controlled vessel's parts in the last step (<see cref="IExternalPart.TakeHeatKw"/>).</summary>
    private Dictionary<string, double>? _externalHeatWatts;

    /// <summary>Plan 1673: the controlled vessel's load from a hosted aerodynamics mod after the last external step, or null (none, or the hook off).</summary>
    private ExternalAeroForces? _externalAero;

    /// <summary>Plan 1682: the controlled vessel's centre of mass (assembly frame) of the last physics step, for the external view.</summary>
    private Vec3? _externalCentreOfMassAssembly;

    /// <summary>Plan 1673: true when the last physics step flew the controlled vessel on a hosted mod's aerodynamics instead of ours.</summary>
    public bool ExternalAeroApplied => LastExternalAero is not null;

    /// <summary>Plan 1673: the hosted mod's load the last physics step flew on (CoM-relative body frame), or null when it flew on ours.</summary>
    public Aero.ExternalAeroLoad? LastExternalAero { get; private set; }

    /// <summary>
    /// Plan 1673: the hosted mod's load (<see cref="_externalAero"/>) in the CoM-relative body frame: force and position through the assembly-to-body map,
    /// the torque about the assembly origin negated after the map (the map is a reflection, and the mod took the cross product in the left-handed assembly
    /// frame), then moved to the centre of mass (<paramref name="centreOfMassAssembly"/>). Null when there is none or the hook is off.
    /// </summary>
    private Aero.ExternalAeroLoad? ExternalAeroLoadAbout(Vec3 centreOfMassAssembly)
    {
        _externalCentreOfMassAssembly = centreOfMassAssembly; // plan 1682: the next external step's vessel CoM
        if (!ExternalModules.ReplaceAerodynamics || _externalAero is not { } x)
            return null;
        var force = Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(new Vec3(x.ForceAssembly.X, x.ForceAssembly.Y, x.ForceAssembly.Z));
        var torqueOrigin = -Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(new Vec3(x.TorqueAssemblyAboutOrigin.X, x.TorqueAssemblyAboutOrigin.Y, x.TorqueAssemblyAboutOrigin.Z));
        var com = Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(centreOfMassAssembly);
        // Plan 2066: each part's share, in the same frame and about the same centre of mass as the vessel's total.
        Dictionary<string, Aero.ExternalPartAeroLoad>? parts = null;
        if (x.PartLoads is { Count: > 0 } partLoads)
        {
            parts = new Dictionary<string, Aero.ExternalPartAeroLoad>(partLoads.Count, StringComparer.Ordinal);
            foreach (var (id, share) in partLoads)
            {
                var partForce = Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(new Vec3(share.ForceAssembly.X, share.ForceAssembly.Y, share.ForceAssembly.Z));
                var partTorqueOrigin = -Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(new Vec3(share.TorqueAssemblyAboutOrigin.X, share.TorqueAssemblyAboutOrigin.Y, share.TorqueAssemblyAboutOrigin.Z));
                parts[id] = new Aero.ExternalPartAeroLoad(partForce, partTorqueOrigin - Vec3.Cross(com, partForce));
            }
        }
        return new Aero.ExternalAeroLoad(force, torqueOrigin - Vec3.Cross(com, force), x.DynamicPressurePa)
        {
            SurfaceAuthority = x.SurfaceAuthority is { } a ? new Vec3(a.Pitch, a.Yaw, a.Roll) : null, // plan 1682
            SurfaceTimeConstantSeconds = x.SurfaceTimeConstantSeconds,
            PartLoads = parts,
        };
    }

    /// <summary>
    /// Plan 2333: a hosted mod's force on a loaded vessel that is not the controlled one, flying free in the bubble (a fairing side the mod's decoupler
    /// pushes off right after it leaves): its speed changes by the force over the external step, divided by its mass, along the force as its attitude
    /// carries it. A piece that is not flying free (landed, on rails) takes no push. The force is the same assembly-frame load the controlled vessel flies with.
    /// </summary>
    private void ApplyExternalLoadToPiece(int index, ExternalPartLoad? load, double seconds)
    {
        if (load is not { } x || seconds <= 0 || index <= PrimaryVesselIndex || index >= World.Vessels.Count)
            return;
        var entry = World.Vessels[index];
        if (entry.Kind != VesselKind.Craft || entry.LandedBodyFixed is not null)
            return;
        var bodyForce = Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(new Vec3(x.ForceAssembly.X, x.ForceAssembly.Y, x.ForceAssembly.Z));
        var attitude = entry.Attitude ?? Quat.Identity;
        // The piece's mass: its parts' (with what a mod's modules add, ExternalMassKg) or its inventory's, whichever holds more.
        var partsKg = entry.AssemblyParts?.Sum(p => p.MassKg ?? 0.0) ?? 0.0;
        if (_unpacked.TryGetValue(index, out var phys))
        {
            var mass = System.Math.Max(System.Math.Max(phys.Mass, partsKg), 1e-3);
            _unpacked[index] = phys with { Velocity = phys.Velocity + attitude.Rotate(bodyForce) * (seconds / mass) };
        }
        else
        {
            // A piece on rails (in orbit the whole flight is): its state at its own time, the speed change, elements again.
            var body = FindBody(World, entry.Vessel.DominantBodyId);
            var railsMass = System.Math.Max(System.Math.Max(entry.Inventory?.TotalMassKg ?? 0.0, partsKg), 1e-3);
            var state = PhysicsState.FromRails(entry.Vessel, body.Mu, railsMass);
            // A piece at the ground (a side dropped on the pad) is not re-elementised: a state at the surface turned into elements and back is not exact,
            // and the sim does not slide a resting piece anyway.
            var ground = SurfaceRadiusUnder(state.Position, body, state.UniversalTime) ?? body.EquatorialRadius ?? 0.0;
            if (state.Position.Magnitude - ground < PiecePushMinHeightMetres)
                return;
            state = state with { Velocity = state.Velocity + attitude.Rotate(bodyForce) * (seconds / railsMass) };
            World.ReplaceVessel(index, state.ToRails(body.Mu, entry.Vessel.Name));
        }
        ExternalPiecePushes++;
    }

    /// <summary>Plan 2333: below this height above the ground a piece on rails takes no push from a mod's force [H].</summary>
    private const double PiecePushMinHeightMetres = 50.0;

    /// <summary>Plan 2333: how many times a hosted mod's force changed a free-flying piece's speed (<see cref="ApplyExternalLoadToPiece"/>).</summary>
    public int ExternalPiecePushes { get; private set; }

    /// <summary>Plan 1794: the controlled vessel's load from the hosted mods' bodies after the last external step, or null.</summary>
    private ExternalPartLoad? _externalPartLoad;

    /// <summary>Plan 1794: the hosted mods' body load the last physics step flew with (CoM-relative body frame), or null when none.</summary>
    public Aero.PartLoadBody? LastPartLoad { get; private set; }

    /// <summary>
    /// Plan 1794: the mods' body load (<see cref="_externalPartLoad"/>) in the CoM-relative body frame, the same frame conversion as
    /// <see cref="ExternalAeroLoadAbout"/>: force through the assembly-to-body map, the torque about the assembly origin negated after the map and moved to
    /// the centre of mass. Null when there is none.
    /// </summary>
    private Aero.PartLoadBody? PartLoadBodyAbout(Vec3 centreOfMassAssembly)
    {
        if (_externalPartLoad is not { } x)
            return null;
        var force = Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(new Vec3(x.ForceAssembly.X, x.ForceAssembly.Y, x.ForceAssembly.Z));
        var torqueOrigin = -Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(new Vec3(x.TorqueAssemblyAboutOrigin.X, x.TorqueAssemblyAboutOrigin.Y, x.TorqueAssemblyAboutOrigin.Z));
        var com = Periapsis.Sim.Craft.CraftAssembly.AssemblyToBodyPosition(centreOfMassAssembly);
        return new Aero.PartLoadBody(force, torqueOrigin - Vec3.Cross(com, force));
    }

    /// <summary>Plan 1614: the editable fields (sliders and switches) of a part's external modules, or empty.</summary>
    public IReadOnlyList<ExternalField> ExternalFields(int vesselIndex, string partInstanceId) =>
        HostOf(vesselIndex, partInstanceId) is { } host ? host.Part.Fields(vesselIndex == PrimaryVesselIndex) : Array.Empty<ExternalField>();

    /// <summary>
    /// Plan 1614: sets an external module's field from the part window: a slider to <paramref name="value"/>, a switch flipped (the window's button carries no
    /// value). Null when done, else why not.
    /// </summary>
    private string? ExecuteExternalField(int vesselIndex, string partInstanceId, string actionId, double value)
    {
        if (HostOf(vesselIndex, partInstanceId) is not { } host)
            return "no external module";
        var id = actionId.Substring(ActionExternalFieldPrefix.Length);
        var field = host.Part.Fields(vesselIndex == PrimaryVesselIndex).FirstOrDefault(f => f.Id == id);
        if (field is null)
            return "unknown field";
        return host.Part.SetField(id, field.Kind == ExternalFieldKind.Toggle ? (field.Value > 0.5 ? 0.0 : 1.0) : value);
    }

    /// <summary>Plan 1614: the switches of a part's external modules as part-window buttons ("Label: On"); a press flips one.</summary>
    private static void AddExternalToggles(List<PartAction> actions, ExternalHost host, bool controlled)
    {
        foreach (var f in host.Part.Fields(controlled))
            if (f.Kind == ExternalFieldKind.Toggle)
                actions.Add(new PartAction(ActionExternalFieldPrefix + f.Id, f.Label + ": " + f.Text, true, null));
    }

    /// <summary>
    /// Plan 2318: the player's switch of control from the primary craft to vessel <paramref name="toIndex"/>, handed to the provider before the switch moves
    /// anything (the mods' <c>onVesselSwitching</c>; a life-support mod reads the craft it leaves while its people are still aboard).
    /// </summary>
    private void NotifyExternalVesselSwitch(int toIndex)
    {
        if (ExternalModules.Provider is { } provider)
            provider.VesselSwitching(ExternalVesselKey(PrimaryVesselIndex), ExternalVesselKey(toIndex));
    }

    private double _externalUnloadedClock = double.PositiveInfinity;
    private string _externalUnloadedSignature = "";

    /// <summary>Plan 1614: how often (step seconds) the crafts beyond the load range are mirrored to the provider as unloaded vessels <c>[H]</c> (they move slowly or not at all).</summary>
    public const double ExternalUnloadedPeriodSeconds = 1.0;

    /// <summary>
    /// Plan 1614: every craft beyond the load range, with each part's definition and its external modules' saved state, handed to the provider as an unloaded
    /// vessel (once per <see cref="ExternalUnloadedPeriodSeconds"/>, and at once when which vessels are loaded changes).
    /// </summary>
    private void MirrorUnloadedExternal(IExternalModuleProvider provider, double seconds, bool force = false)
    {
        if (_partCatalogueByName is null)
            return;
        var lapU = ExternalModLaps ? Periapsis.Sim.Diagnostics.FrameProfiler.Mark() : 0;
        var loaded = LoadedExternalVessels();
        var signature = string.Join(",", loaded.Select(ExternalVesselKey));
        _externalUnloadedClock += seconds;
        if (!force && _externalUnloadedClock < ExternalUnloadedPeriodSeconds && signature == _externalUnloadedSignature)
            return;
        _externalUnloadedClock = 0;
        _externalUnloadedSignature = signature;
        var list = new List<ExternalUnloadedVessel>();
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var entry = World.Vessels[i];
            if (loaded.Contains(i) || entry.Kind != VesselKind.Craft || entry.AssemblyParts is not { } parts || !TryBodyFixedOf(i, out var body, out var bodyFixed))
                continue;
            var unloadedParts = new List<ExternalUnloadedPart>();
            // Plan 1626: each part's own tanks, as the vessel's inventory holds them (an unloaded vessel's saved parts carry their resources).
            var tanksByPart = new Dictionary<string, List<ExternalResource>>(StringComparer.Ordinal);
            if (entry.Inventory is { } inventory)
                foreach (var t in inventory.Tanks)
                    if (t.OwnerPartInstanceId is { } owner)
                    {
                        if (!tanksByPart.TryGetValue(owner, out var own))
                            tanksByPart[owner] = own = new List<ExternalResource>();
                        own.Add(new ExternalResource(owner, t.Definition.Name, t.Amount, t.MaxAmount));
                    }
            foreach (var p in parts)
            {
                if (p.PartName is null || !_partCatalogueByName.TryGetValue(p.PartName, out var def))
                    continue;
                string? saved = null;
                entry.ExternalModuleStates?.TryGetValue(p.PartInstanceId, out saved);
                unloadedParts.Add(new ExternalUnloadedPart(p.PartInstanceId, def, saved)
                {
                    Resources = tanksByPart.TryGetValue(p.PartInstanceId, out var res) ? res : Array.Empty<ExternalResource>(),
                    Crew = ExternalCrewOf(i, p.PartInstanceId), // plan 2311 (slice B)
                });
            }
            var (lat, lon, radius) = BodyFixedFrame.ToSpherical(bodyFixed);
            var situation = ClassifySituation(IsVesselLanded(i), body, PositionOf(i, body), false);
            string? vesselState = null;
            entry.ExternalModuleStates?.TryGetValue(ExternalModules.VesselStateKey, out vesselState);
            list.Add(new ExternalUnloadedVessel(ExternalVesselKey(i), VesselNameOf(i), body.Name ?? "", situation, lat * DegreesPerRadian, lon * DegreesPerRadian,
                radius - (body.EquatorialRadius ?? 0.0), unloadedParts) { SavedVesselState = vesselState });
        }
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.unloaded.build", ref lapU);
        provider.MirrorUnloaded(list);
        Periapsis.Sim.Diagnostics.FrameProfiler.Lap("ext.unloaded.provider", ref lapU);
        // Plan 2311 (slice B): what the mods changed in an unloaded craft's part resources (the difference, applied to the part's own tank).
        foreach (var change in provider.TakeUnloadedResourceChanges())
            for (var i = 0; i < World.Vessels.Count; i++)
                if (ExternalVesselKey(i) == change.VesselKey)
                {
                    ApplyExternalResources(i, change.PartId, new[] { new ExternalResourceChange(change.Name, change.Delta, true) });
                    break;
                }
    }

    /// <summary>
    /// Plan 2311 (slice B): the people aboard vessel <paramref name="index"/> (or aboard one of its parts, when <paramref name="partId"/> is given), with
    /// their trait (the roster's role). A person on EVA is not listed: their record is the vessel's <see cref="ExternalVesselState.Eva"/>.
    /// </summary>
    private IReadOnlyList<ExternalCrewMember> ExternalCrewOf(int index, string? partId = null)
    {
        var entry = World.Vessels[index];
        if (entry.Crew is not { Count: > 0 } crew || entry.Kind == VesselKind.Eva)
            return Array.Empty<ExternalCrewMember>();
        var list = new List<ExternalCrewMember>();
        foreach (var (seatPartId, names) in crew)
        {
            if (partId is not null && !string.Equals(seatPartId, partId, StringComparison.Ordinal))
                continue;
            foreach (var name in names)
                list.Add(new ExternalCrewMember(name, World.Roster.Find(name)?.Role.ToString() ?? "Pilot", seatPartId));
        }
        return list;
    }

    /// <summary>
    /// Plan 2311 (slice B): takes the people a mod removed from a loaded craft (killed, missing, or gone from every seat) off the craft and records the loss by the
    /// world's rule (<see cref="World.LoseCrewAboard"/>), as a crew loss of any other kind.
    /// </summary>
    private void ApplyExternalCrewLosses(IExternalModuleProvider provider)
    {
        // Plan 2333: a mod's change of a person's type (a hibernate sets Tourist, its return sets Crew) is the roster's type, as in the original.
        foreach (var change in provider.TakeCrewTypeChanges())
            World.Roster.Update(change.Name, m => m with { SaveType = change.Type });
        foreach (var loss in provider.TakeCrewLosses())
            // Plan 2318: a craft beyond the load range (unloaded) loses its people here too, from its own record in the sim.
            for (var i = 0; i < World.Vessels.Count; i++)
                if (ExternalVesselKey(i) == loss.VesselKey)
                {
                    if (World.LoseCrewAboard(i, loss.Name))
                    {
                        RecordCrewLoss(World.LastLostCrew, VesselNameOf(i));
                        // Plan 2328: an EVA vessel whose only person died is removed, as the original removes it (at the next external step, see
                        // RemovePendingEvaVessels: the views of this step still hold its index).
                        if (World.Vessels[i].Kind == VesselKind.Eva && World.Vessels[i].Crew is null)
                            _evaToRemove.Add(loss.VesselKey);
                    }
                    break;
                }
    }

    /// <summary>Plan 2328: the EVA vessels whose only person died, by vessel key, removed at the start of the next external step.</summary>
    private readonly List<string> _evaToRemove = new();

    /// <summary>
    /// Plan 2328: removes the EVA vessels queued by <see cref="ApplyExternalCrewLosses"/> that still have nobody aboard (the controlled one through the
    /// flight's controlled-vessel removal, the others as <see cref="RemoveVesselAt"/>). Runs before the step's vessel indices are read.
    /// </summary>
    private void RemovePendingEvaVessels()
    {
        if (_evaToRemove.Count == 0)
            return;
        var keys = _evaToRemove.ToList();
        _evaToRemove.Clear();
        foreach (var key in keys)
            for (var i = 0; i < World.Vessels.Count; i++)
            {
                if (ExternalVesselKey(i) != key)
                    continue;
                if (World.Vessels[i].Kind != VesselKind.Eva || World.Vessels[i].Crew is not null)
                    break;
                if (i == PrimaryVesselIndex)
                    RemoveControlledVessel();
                else
                    RemoveVesselAt(i);
                break;
            }
    }

    /// <summary>Plan 1614: our thermal model's temperature of each external part of the vessel (what the stand-in part's <c>temperature</c> reads).</summary>
    private IReadOnlyDictionary<string, double> ExternalPartTemperatures(int index, string vesselKey)
    {
        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        if (World.Vessels[index].PartTemperatures is { } temps)
            foreach (var (id, kelvin) in temps)
                if (_externalHosts.ContainsKey(HostKey(vesselKey, id)))
                    map[id] = kelvin;
        return map;
    }

    /// <summary>
    /// Plan 2359 (slice E2): the skin temperature of each external part of the vessel that has a skin node (<see cref="ExternalVesselState.PartSkinTemperatures"/>),
    /// or null when the vessel has none (no part is a two-node part).
    /// </summary>
    private IReadOnlyDictionary<string, double>? ExternalPartSkinTemperatures(int index, string vesselKey)
    {
        if (World.Vessels[index].PartSkinTemperatures is not { Count: > 0 } skins)
            return null;
        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (id, kelvin) in skins)
            if (_externalHosts.ContainsKey(HostKey(vesselKey, id)))
                map[id] = kelvin;
        return map.Count > 0 ? map : null;
    }

    /// <summary>Plan 2125: the on-screen messages the loaded mods have up now (a mod's hint to the player), oldest first; the head shows them. Empty with no mod.</summary>
    public IReadOnlyList<string> ExternalScreenMessages(int most = 3) =>
        ExternalModules.Provider is { } provider ? provider.ScreenMessages(most) : Array.Empty<string>();

    // ── Plan 1612: the modules' own events and actions ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Plan 1612: the part's external events as part-window buttons, after the session's own (science run, reset and review stay the session's). When the
    /// part's modules replace the port's, the port's duplicate controls (its deploy toggle and its module actions) are taken out first.
    /// </summary>
    private void AddExternalActions(List<PartAction> actions, int vesselIndex, string partInstanceId, bool isControlled)
    {
        if (HostOf(vesselIndex, partInstanceId) is not { } host)
            return;
        actions.RemoveAll(a => IsPortDuplicate(a.ActionId, host.Part));
        // Plan 2123: a person outside is shown the events marked for a person (KAS's attach and grab), each within its own reach.
        var byPerson = !isControlled && PrimaryKind == VesselKind.Eva && World.Vessels[vesselIndex].Kind == VesselKind.Craft;
        foreach (var e in host.Part.Events(isControlled, byPerson))
            if (!e.ScienceRole)
            {
                var reach = byPerson && e.ReachMetres > 0 ? ReachRefusal(vesselIndex, partInstanceId, e.ReachMetres) : null;
                // A part's own object away from it (KAS's cable connector hanging or lying on the ground) counts as the part: within reach of it is within reach.
                if (reach is not null && host.Part.ObjectGapFromPerson() is { } objectGap && objectGap - EvaMotion.RadiusMetres <= e.ReachMetres)
                    reach = null;
                actions.Add(new PartAction(ActionExternalPrefix + e.Id, e.Label, reach is null, reach));
            }
        AddExternalToggles(actions, host, isControlled);
    }

    /// <summary>Plan 1612: a part-window control of a module port that an external module of the same part offers itself (the deploy toggle, or a supplied module's port actions).</summary>
    private static bool IsPortDuplicate(string actionId, IExternalPart part)
    {
        if (string.Equals(actionId, ActionToggleAnimation, StringComparison.Ordinal))
            return part.ReplacesPortControls;
        if (!actionId.StartsWith(ActionModulePrefix, StringComparison.Ordinal))
            return false;
        var rest = actionId.Substring(ActionModulePrefix.Length);
        var colon = rest.LastIndexOf(':');
        return colon > 0 && part.SuppliesModule(rest.Substring(0, colon));
    }

    /// <summary>Plan 1612: true when the part's DLL runs MODULE <paramref name="moduleName"/> itself, so the port of it stays idle on that part.</summary>
    private bool SuppliedExternally(int vesselIndex, string partInstanceId, string moduleName) =>
        HostOf(vesselIndex, partInstanceId) is { } h && h.Part.SuppliesModule(moduleName);

    private string? ExecuteExternalAction(int vesselIndex, string partInstanceId, string actionId)
    {
        if (HostOf(vesselIndex, partInstanceId) is not { } host)
            return "no external module";
        return host.Part.Invoke(actionId.Substring(ActionExternalPrefix.Length));
    }

    /// <summary>
    /// Plan 1612: the action-group entries of external modules on vessel <paramref name="vesselIndex"/> in <paramref name="group"/>: each module action whose
    /// group (the craft's assignment for it, else its default) holds the group. Keyed as the original keys them (module, ordinal, action name).
    /// </summary>
    private IEnumerable<ActionGroupEntry> ExternalGroupEntries(int vesselIndex, ActionGroupFlags group)
    {
        if (ExternalModules.Provider is null || vesselIndex < 0 || vesselIndex >= World.Vessels.Count || World.Vessels[vesselIndex].AssemblyParts is not { } parts)
            yield break;
        var entry = World.Vessels[vesselIndex];
        foreach (var part in parts)
        {
            if (HostOf(vesselIndex, part.PartInstanceId) is not { } host)
                continue;
            ActionAssignments? assignments = null;
            entry.ActionAssignmentsByPart?.TryGetValue(part.PartInstanceId, out assignments);
            foreach (var c in host.Part.Actions())
            {
                if (c.ScienceRole)
                    continue; // the experiment's run and reset are the port's catalogued actions, already routed to the module
                var action = new CatalogueAction(new ActionKey(c.Module, c.ModuleOrdinal, c.Name), c.Label, PartActionKind.External, (ActionGroupFlags)c.DefaultGroups);
                if ((ActionCatalogue.Effective(action, assignments) & group) != 0)
                    yield return new ActionGroupEntry(part.PartInstanceId, part.PartName ?? "", action);
            }
        }
    }

    /// <summary>Plan 1612: true when a catalogued (port) action of the part is replaced by its external modules' own.</summary>
    private bool ReplacedByExternal(int vesselIndex, string partInstanceId, CatalogueAction a) =>
        HostOf(vesselIndex, partInstanceId) is { } h
        && (a.Kind == PartActionKind.AnimationToggle && h.Part.ReplacesPortControls || a.Kind == PartActionKind.ModuleBehaviour && h.Part.SuppliesModule(a.Key.Module));

    /// <summary>Plan 1612: fires an external action of an action group.</summary>
    private string? RunExternalGroupAction(int vesselIndex, ActionGroupEntry e, bool activate)
    {
        if (HostOf(vesselIndex, e.PartInstanceId) is not { } host)
            return null;
        foreach (var c in host.Part.Actions())
            if (c.Module == e.Action.Key.Module && c.ModuleOrdinal == e.Action.Key.Ordinal && c.Name == e.Action.Key.Action)
                return host.Part.Invoke(c.Id, activate);
        return null;
    }

    private static string ExtText(string key, params string[] args) => Periapsis.Data.Localization.OwnText.Get(key, args);

    /// <summary>A result of an external module as the session's science data: experiment, body and situation read from its subject id.</summary>
    private ScienceData ToScienceData(ExternalScienceResult r, string experimentId, ExternalVesselState view)
    {
        var id = r.SubjectId;
        var at = id.IndexOf('@');
        var experiment = at > 0 ? id[..at] : experimentId;
        var rest = at >= 0 ? id[(at + 1)..] : "";
        var body = view.BodyName;
        var situation = ScienceSituation.Landed;
        var found = false;
        foreach (ScienceSituation s in Enum.GetValues(typeof(ScienceSituation)))
        {
            var token = s.Token();
            var cut = rest.IndexOf(token, StringComparison.Ordinal);
            if (cut > 0)
            {
                body = rest[..cut];
                situation = s;
                found = true;
                break;
            }
        }
        if (!found && CurrentScienceSituation() is { } now)
            situation = now;
        var def = ScienceExperiments?.Find(experiment);
        var resultKey = def is not null ? ScienceResultText.Pick(def, new ScienceSubject(experiment, body, situation, null)) ?? "" : "";
        return new ScienceData(id, experiment, def?.Title ?? r.Title, r.Amount, r.LabBoost, r.TransmitScalar, resultKey, body, situation);
    }
}
