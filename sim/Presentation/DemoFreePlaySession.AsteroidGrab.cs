// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.SpaceObjects;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>What a held asteroid reads out for the part window and the harness (plan 697).</summary>
/// <param name="Name">The rock's name.</param>
/// <param name="SizeClass">0..8.</param>
/// <param name="MassTonnes">The rock's mass now.</param>
/// <param name="ThresholdTonnes">The non-ore mass; drilling stops there.</param>
/// <param name="OreTonnes">The ore the rock still holds.</param>
/// <param name="RadiusMetres">The rock's radius.</param>
public sealed record HeldRockInfo(string Name, int SizeClass, double MassTonnes, double ThresholdTonnes, double OreTonnes, double RadiusMetres);

/// <summary>What an asteroid drill reads out right now (plan 697).</summary>
/// <param name="On">The drill is switched on.</param>
/// <param name="Deployed">Its animation group has finished deploying.</param>
/// <param name="HoldsRock">The vessel holds an asteroid.</param>
/// <param name="Fraction">The output fraction of the last step.</param>
/// <param name="OrePerSecond">Ore units a second now.</param>
/// <param name="Stop">Why it makes less than it could, or null.</param>
public readonly record struct AsteroidDrillStatus(bool On, bool Deployed, bool HoldsRock, double Fraction, double OrePerSecond, string? Stop);

/// <summary>
/// Plan 697 (docs/41 §3.3, §6.1, §6.2, §9): an asteroid has a body to touch, a grabbing unit grabs it as it grabs a vessel, a drill mines it, and a release gives it back.
/// <list type="bullet">
/// <item><b>Collision.</b> A rock stays on its fixed rails (it never leaves them, it is not unpacked); the craft in physics is pushed out of it as out of the convex hull of the rock's drawn shape (plan 711, <see cref="RockCollider"/>, scaled to the class radius
/// <see cref="SpaceObjectRules.Radius"/>) by the hull-against-part-boxes test (a sphere of that radius stood a craft off a flat rock by up to half the radius, plan 697) [H]. The rock is immovable here: its mass is orders over the craft's
/// (2 to 1,100 t against a few), and the momentum it would take is the grab's, below.</item>
/// <item><b>Grab.</b> The deepest part box the rock touches is an armed, unlatched grabbing unit that faces the rock squarely (<c>captureMinFwdDot</c>) and closes slowly enough (<c>captureMaxRvel</c>):
/// the rock then joins the vessel by the dock-style union of plan 606 as a <c>PotatoRoid</c> part (<see cref="HeldAsteroid"/>) hanging under the claw, its mass from <c>currentMass</c>, its inventory the rock's mass as dry mass,
/// so the craft's mass, centre of mass and inertia are those of the pair and the momentum is conserved by the merge.</item>
/// <item><b>Release.</b> The plan 606 release cuts the claw-to-rock edge; the piece that leaves is the rock alone, which becomes an asteroid vessel again (its identity and module state from the part), on the orbit
/// it was let go on, tracked.</item>
/// <item><b>Drill.</b> <c>ModuleAsteroidDrill</c> (<see cref="AsteroidDrillSystem"/>): while switched on, deployed and the vessel holds a rock, ore goes into the ore tanks and the rock's mass falls to its threshold.</item>
/// </list>
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>The action id that starts or stops an asteroid drill (plan 697).</summary>
    public const string ActionToggleAsteroidDrill = "ToggleAsteroidDrill";

    /// <summary>The mass (kg) a rock counts for in a contact so that the craft takes all of the push [H]: the rock is a fixed body here.</summary>
    private const double RockContactMassKg = 1e18;

    private (int RockIndex, string ClawId)? _pendingRockGrab;
    private IReadOnlyDictionary<string, AsteroidDrillEntry?>? _asteroidDrillsByPartName;
    private readonly Dictionary<string, double> _pendingRockMassTonnes = new(StringComparer.Ordinal);
    private AsteroidDrillStatus _lastAsteroidDrill;

    /// <summary>How many times a craft's part has touched an asteroid this session (the contacts the push resolved).</summary>
    public int RockContactCount { get; private set; }

    /// <summary>The part of the controlled craft that touched a rock last and the closing speed (m/s) along the contact normal; null before the first (harness).</summary>
    public (string PartId, double ClosingMetresPerSecond)? LastRockContact { get; private set; }

    // ── Collision and capture ───────────────────────────────────────────────────────────

    /// <summary>
    /// Each asteroid on the controlled craft's body that is within reach of it is a fixed sphere: the craft's part boxes are pushed out of it and a grabbing unit that meets the rock squarely and slowly latches
    /// (queued, done at the end of the step as plan 606's latch is).
    /// </summary>
    private void ResolveRockContacts(BodyRecord body)
    {
        if (_flight?.ActivePhysics is not { } primary || World.Vessels.Count <= PrimaryVesselIndex || _partExtentsByPartName is null)
            return;
        var entry = World.Vessels[PrimaryVesselIndex];
        if (entry.AssemblyParts is not { Count: > 0 } parts)
            return;
        List<(int Index, AsteroidState Rock)>? rocks = null;
        for (var i = PrimaryVesselIndex + 1; i < World.Vessels.Count; i++)
        {
            var e = World.Vessels[i];
            if (e.Kind == VesselKind.SpaceObject && e.SpaceObject is { } r && e.Vessel.DominantBodyId == body.Id)
                (rocks ??= new List<(int, AsteroidState)>()).Add((i, r));
        }
        if (rocks is null)
            return;

        var attitude = EffectiveAttitude;
        var reach = CollisionReach(parts);
        IReadOnlyList<PartBox>? boxes = null;
        var changed = false;
        foreach (var (index, rock) in rocks)
        {
            var radius = rock.RadiusMetres;
            var state = TwoBody.StateFromElements(body.Mu, World.Vessels[index].Vessel.Elements, primary.UniversalTime);
            if ((state.Position - primary.Position).Magnitude >= radius + reach)
                continue;
            boxes ??= CollisionBoxesOf(parts, attitude);
            if (boxes.Count == 0)
                return;
            var rockState = new PhysicsState(body.Id, state.Position, state.Velocity, primary.UniversalTime, RockContactMassKg);
            if (!VesselPartCollision.TryHullAgainstBoxes(rockState, RockCollider.For(rock.ShapeSeed), radius, primary, boxes,
                    out _, out _, out var positionChange, out var velocityChange, out var partId, out var normal))
                continue;
            RockContactCount++;
            var relative = state.Velocity - primary.Velocity;
            LastRockContact = (partId ?? "", -Vec3.Dot(primary.Velocity - state.Velocity, normal));
            if (partId is not null)
                NoteRockContact(index, rock, entry, partId, boxes, attitude, primary, state, relative);
            primary = primary with { Position = primary.Position + positionChange, Velocity = primary.Velocity + velocityChange };
            changed = true;
        }
        if (changed)
            _flight = FlightSession.FromPhysics(primary, _flight.Policy, _flight.Name).WithAttitude(_flight.Attitude ?? _attitude);
    }

    private void NoteRockContact(int rockIndex, AsteroidState rock, WorldVessel entry, string partId, IReadOnlyList<PartBox> boxes, Quat attitude,
        in PhysicsState primary, StateVector rockState, Vec3 relativeVelocity)
    {
        if (UniversalTime < _grappleCooldownUntilUt || _pendingRockGrab is not null || _pendingGrapple is not null)
            return;
        if (!TryFindPart(entry, partId, out var claw) || GrappleSpecOfName(claw.PartName) is not { } spec)
            return;
        if (entry.DockedNames is { } names && names.ContainsKey(partId))
            return; // already holds something
        Vec3? centre = null;
        foreach (var b in boxes)
            if (string.Equals(b.PartInstanceId, partId, StringComparison.Ordinal))
            {
                centre = b.Box.Centre;
                break;
            }
        if (centre is not { } c)
            return;
        var toRock = rockState.Position - (primary.Position + c);
        if (toRock.SqrMagnitude < 1e-12)
            return;
        var facing = Vec3.Dot(GrappleCapture.WorldOut(claw, attitude), toRock.Normalized);
        var armed = AnimateGenericDeploy.IsArmed(DeployStateOf(entry, partId));
        var closing = relativeVelocity.Magnitude;
        if (!GrappleCapture.CanLatch(spec, armed, 0.0, facing, closing))
            return;
        _pendingRockGrab = (rockIndex, partId);
        LastGrappleClosingSpeed = closing;
        LastGrappleFacingDot = facing;
    }

    /// <summary>The rock joins the craft (the end of the step in which a claw touched it squarely and slowly).</summary>
    private void ProcessPendingRockGrab()
    {
        if (_pendingRockGrab is not { } g)
            return;
        _pendingRockGrab = null;
        TryGrabAsteroid(g.RockIndex, g.ClawId);
    }

    /// <summary>
    /// Makes asteroid <paramref name="rockIndex"/> part of the controlled vessel under the grabbing unit <paramref name="clawId"/>. Public for the harness and tests; a flight reaches it through a touch.
    /// Null on success, or why not.
    /// </summary>
    public string? TryGrabAsteroid(int rockIndex, string clawId)
    {
        if (rockIndex <= PrimaryVesselIndex || rockIndex >= World.Vessels.Count || World.Vessels[rockIndex].SpaceObject is not { } rock)
            return Txt.Get("#PERI_ag_not_asteroid");
        if (!IsGrappleUnit(PrimaryVesselIndex, clawId))
            return Txt.Get("#PERI_ag_not_grabber");
        var original = World.Vessels[rockIndex];

        World.SetAttitude(PrimaryVesselIndex, EffectiveAttitude);
        if (_flight?.ActivePhysics is { } live)
        {
            var body = FindBody(World, live.DominantBodyId);
            World.ReplaceVessel(PrimaryVesselIndex, RailsFromPhysics(live, body, _flight.Name));
        }

        // The rock's fixed elements put it where it is at the craft's own time: at a lagging time the pair would be joined metres apart (2 km/s a second).
        var craftRails = World.Vessels[PrimaryVesselIndex].Vessel;
        World.ReplaceVessel(rockIndex, new RailsVessel(original.Vessel.DominantBodyId, original.Vessel.Elements, craftRails.UniversalTime, original.Vessel.Name));
        var held = HeldAsteroid.Hold(rock, UniversalTime);
        var part = HeldAsteroid.PartFor(held);
        World.ReplaceAssemblyParts(rockIndex, new[] { part });
        World.ReplaceInventory(rockIndex, new ResourceInventory(part.MassKg ?? 0.0, Array.Empty<ResourceTank>(), 0));
        World.SetAttitude(rockIndex, Quat.Identity);
        var result = World.TryDock(PrimaryVesselIndex, rockIndex, held.RadiusMetres + 100.0, 1e9, clawId, part.PartInstanceId);
        if (!result.Success)
        {
            World.ReplaceEntry(rockIndex, original);
            LastGrappleEvent = Txt.Get("#PERI_ag_could_not_why", result.Reason ?? "");
            return result.Reason ?? Txt.Get("#PERI_ag_could_not");
        }

        if (TargetVesselIndex is int t)
        {
            if (t == rockIndex)
            {
                TargetVesselIndex = null;
                if (ViewMode == FlightViewMode.Docking)
                    ViewMode = FlightViewMode.Auto;
            }
            else if (t > rockIndex)
                TargetVesselIndex = t - 1;
        }
        _unpacked.Clear();
        _separating.Clear();
        _primaryInventoryMerged = true;
        LockRevertIfControlled(PrimaryVesselIndex); // plan 2301: taking a rock into the claw is a dock
        GrappleLatchCount++;
        LastGrappleEvent = Txt.Get(rock.IsComet ? "#PERI_ag_grabbed_comet" : "#PERI_ag_grabbed_asteroid");
        SyncPhysicsAfterDock();
        WakeSpaceObjects();
        return null;
    }

    /// <summary>
    /// After a split that made <paramref name="firstNewIndex"/> onwards: a piece that is nothing but a held rock is an asteroid again (its own vessel, tracked, on the orbit it was let go on).
    /// </summary>
    private void ConvertReleasedRocks(int firstNewIndex)
    {
        for (var i = System.Math.Max(firstNewIndex, PrimaryVesselIndex + 1); i < World.Vessels.Count; i++)
        {
            var piece = World.Vessels[i];
            if (piece.Kind == VesselKind.SpaceObject || piece.AssemblyParts is not { Count: 1 } list || !HeldAsteroid.TryRead(list[0], out var held))
                continue;
            var released = HeldAsteroid.ToAsteroid(held, piece.Vessel.Elements);
            World.ReplaceEntry(i, AsteroidEntry(released, piece.Vessel.UniversalTime));
            LastGrappleEvent = Txt.Get(held.IsComet ? "#PERI_ag_released_comet" : "#PERI_ag_released_asteroid");
            // (a release's own event text may overwrite this one)
            WakeSpaceObjects();
        }
    }

    // ── What a craft holds ──────────────────────────────────────────────────────────────

    /// <summary>The asteroids vessel <paramref name="vesselIndex"/> holds, each with the part that carries it.</summary>
    public IReadOnlyList<(string PartId, HeldRockInfo Rock)> HeldAsteroidsOf(int vesselIndex)
    {
        var list = new List<(string, HeldRockInfo)>();
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return list;
        foreach (var p in HeldAsteroid.Rocks(World.Vessels[vesselIndex].AssemblyParts))
        {
            if (!HeldAsteroid.TryRead(p, out var r))
                continue;
            var tonnes = _pendingRockMassTonnes.TryGetValue(p.PartInstanceId, out var pending) ? pending : r.CurrentMassTonnes;
            list.Add((p.PartInstanceId, new HeldRockInfo(r.Name, r.SizeClass, tonnes, r.MassThresholdTonnes, System.Math.Max(0.0, tonnes - r.MassThresholdTonnes), r.RadiusMetres)));
        }
        return list;
    }

    // ── The drill ───────────────────────────────────────────────────────────────────────

    private IReadOnlyDictionary<string, AsteroidDrillEntry?> AsteroidDrillsByPartName
    {
        get
        {
            if (_asteroidDrillsByPartName is not null)
                return _asteroidDrillsByPartName;
            var dict = new Dictionary<string, AsteroidDrillEntry?>(StringComparer.Ordinal);
            if (_partCatalogueByName is not null)
                foreach (var kvp in _partCatalogueByName)
                    if (AsteroidDrillData.ReadPart(kvp.Value) is { } drill)
                        dict[kvp.Key] = drill;
            return _asteroidDrillsByPartName = dict;
        }
    }

    /// <summary>True when the part carries an asteroid drill module.</summary>
    public bool IsAsteroidDrillPart(string? partName) =>
        partName is not null && AsteroidDrillsByPartName.ContainsKey(partName);

    /// <summary>Whether the asteroid drill of a part is switched on.</summary>
    public bool IsAsteroidDrillOn(int vesselIndex, string partInstanceId) =>
        IsKeyOn(vesselIndex, partInstanceId is null ? null : ConverterKey.AsteroidDrill(partInstanceId));

    /// <summary>Starts or stops an asteroid drill. Null on success, or why not; a drill that is stowed, empty-handed or out of charge makes nothing until it can.</summary>
    public string? SetAsteroidDrill(int vesselIndex, string partInstanceId, bool on)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return Txt.Get("#PERI_sc_invalid_vessel");
        var entry = World.Vessels[vesselIndex];
        if (!TryFindPart(entry, partInstanceId, out var part) || !IsAsteroidDrillPart(part.PartName))
            return Txt.Get("#PERI_ag_not_drill");
        SetSwitchKey(vesselIndex, ConverterKey.AsteroidDrill(partInstanceId), on);
        return null;
    }

    /// <summary>What the asteroid drill of a part reads out now, or null for a part that has none.</summary>
    public AsteroidDrillStatus? GetAsteroidDrillStatus(int vesselIndex, string partInstanceId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return null;
        var entry = World.Vessels[vesselIndex];
        if (!TryFindPart(entry, partInstanceId, out var part) || !IsAsteroidDrillPart(part.PartName))
            return null;
        var on = IsAsteroidDrillOn(vesselIndex, partInstanceId);
        var deployed = !IsAnimationGroupDeployPart(part.PartName) || IsDeployedState(entry, partInstanceId);
        var holds = HeldAsteroid.FindRock(entry.AssemblyParts) is not null;
        if (vesselIndex == PrimaryVesselIndex && on && _lastAsteroidDrill.On)
            return _lastAsteroidDrill with { On = on, Deployed = deployed, HoldsRock = holds };
        return new AsteroidDrillStatus(on, deployed, holds, 0.0, 0.0, null);
    }

    /// <summary>
    /// The primary vessel's switched-on asteroid drills as harvester runs on the held rock (called by <see cref="StepConverters"/>, plan 1385), with the rock's part id and state. The new mass of the rock is
    /// kept in <see cref="_pendingRockMassTonnes"/> and written to its part at the next <see cref="RefreshLiveMass"/>, so the part list is not replaced inside an electrical step.
    /// </summary>
    private IReadOnlyList<HarvesterRun> AsteroidDrillRuns(WorldVessel entry, ResourceInventory inventory, out string? rockId, out HeldRock? heldRock)
    {
        rockId = null;
        heldRock = null;
        if (entry.ConverterStates is not { Count: > 0 } states || entry.AssemblyParts is not { } parts || _partCatalogueByName is null)
            return Array.Empty<HarvesterRun>();
        List<(string Id, AsteroidDrillEntry Drill)>? running = null;
        foreach (var p in parts)
        {
            if (p.PartName is { } name && AsteroidDrillsByPartName.TryGetValue(name, out var drill) && drill is not null
                && states.TryGetValue(ConverterKey.AsteroidDrill(p.PartInstanceId), out var on) && on
                && (!IsAnimationGroupDeployPart(name) || IsDeployedState(entry, p.PartInstanceId)))
                (running ??= new List<(string, AsteroidDrillEntry)>()).Add((p.PartInstanceId, drill));
        }
        if (running is null)
            return Array.Empty<HarvesterRun>();
        var rockPart = HeldAsteroid.FindRock(parts);
        if (rockPart is not { } rp || !HeldAsteroid.TryRead(rp, out var rock))
        {
            _lastAsteroidDrill = new AsteroidDrillStatus(true, true, false, 0.0, 0.0, "no asteroid detected"); // the original's text
            return Array.Empty<HarvesterRun>();
        }
        if (_pendingRockMassTonnes.TryGetValue(rp.PartInstanceId, out var pendingMass))
            rock = rock with { CurrentMassTonnes = pendingMass };

        // Plan 1385: the rock drill is the surface drill's run with the rock as its source; the step, the heat and T x m are the shared ones.
        var runs = new List<HarvesterRun>(running.Count);
        foreach (var (id, drill) in running)
            if (AsteroidDrillSystem.ToRun(id, rp.PartInstanceId, inventory, rock, drill, 1.0, CrewFactor(entry, drill.Specialist)) is { } run)
                runs.Add(run);
        if (runs.Count == 0)
        {
            _lastAsteroidDrill = new AsteroidDrillStatus(true, true, true, 0.0, 0.0, AsteroidDrillSystem.NoOreTank);
            return Array.Empty<HarvesterRun>();
        }
        rockId = rp.PartInstanceId;
        heldRock = rock;
        _lastAsteroidDrill = new AsteroidDrillStatus(true, true, true, 0.0, 0.0, null);
        return runs;
    }

    /// <summary>Books what the shared step dug on the rock: its mass and the vessel's dry mass fall, the status readout follows the last drill (<see cref="AsteroidDrillRuns"/>).</summary>
    private ResourceInventory FinishAsteroidDrills(ConverterStepResult result, IReadOnlyList<HarvesterRun> asteroidRuns, string rockId, HeldRock rock, double deltaTime)
    {
        var inv = result.Inventory;
        var last = new AsteroidDrillStatus(true, true, true, 0.0, 0.0, null);
        var dug = 0.0;
        foreach (var run in asteroidRuns)
        {
            var outcome = result.Harvests is { } h && h.TryGetValue(run.Key!, out var o) ? o : default;
            var fraction = result.ModuleFractions is { } mf && mf.TryGetValue(run.Key!, out var f) ? f : 0.0;
            dug += outcome.Units;
            last = new AsteroidDrillStatus(true, true, true, fraction, deltaTime > 0 ? outcome.Units / deltaTime : 0.0, AsteroidDrillSystem.StopText(outcome.Limit));
        }
        var booked = AsteroidDrillSystem.TakeFromRock(inv, rock, dug);
        _pendingRockMassTonnes[rockId] = booked.RockMassTonnes;
        _lastAsteroidDrill = last;
        return booked.Inventory;
    }

    /// <summary>Writes the rock mass the drills took to the primary vessel's rock part (new part list, the centre of mass follows). True when the list changed.</summary>
    private bool ApplyPendingRockMass()
    {
        if (_pendingRockMassTonnes.Count == 0 || World.Vessels.Count <= PrimaryVesselIndex || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { } old)
        {
            _pendingRockMassTonnes.Clear();
            return false;
        }
        var fresh = new List<CraftAssemblyPart>(old.Count);
        var any = false;
        foreach (var p in old)
        {
            if (_pendingRockMassTonnes.TryGetValue(p.PartInstanceId, out var tonnes) && HeldAsteroid.IsRock(p)
                && System.Math.Abs((p.MassKg ?? 0.0) - tonnes * 1000.0) > 1e-6)
            {
                fresh.Add(HeldAsteroid.WithMassTonnes(p, tonnes));
                any = true;
            }
            else
                fresh.Add(p);
        }
        _pendingRockMassTonnes.Clear();
        if (!any)
            return false;
        PartListLineage.DerivedByMass(fresh, old);
        CommitFreshPrimaryParts(old, fresh);
        return true;
    }

    // ── Break-up of a held comet in air (plan 1091) ─────────────────────────────────────

    private readonly Dictionary<string, double> _cometPressureSeconds = new(StringComparer.Ordinal);

    /// <summary>How many held comets have broken up this session (harness).</summary>
    public int CometBreakupCount { get; private set; }

    /// <summary>
    /// Every step in air: a held comet that has been under at least <see cref="CometBreakup.PressureKPa"/> for its safe time breaks up (<see cref="BreakUpHeldComet"/>).
    /// A step under less pressure restarts the count.
    /// </summary>
    private void StepCometBreakup(double dynamicPressureKPa, double deltaTime)
    {
        if (World.Vessels.Count <= PrimaryVesselIndex)
            return;
        List<string>? due = null;
        foreach (var part in HeldAsteroid.Rocks(World.Vessels[PrimaryVesselIndex].AssemblyParts))
        {
            if (!HeldAsteroid.TryRead(part, out var rock) || !rock.IsComet)
                continue;
            if (dynamicPressureKPa < CometBreakup.PressureKPa)
            {
                _cometPressureSeconds.Remove(part.PartInstanceId);
                continue;
            }
            _cometPressureSeconds.TryGetValue(part.PartInstanceId, out var t);
            t += deltaTime;
            _cometPressureSeconds[part.PartInstanceId] = t;
            if (t >= CometBreakup.SafeTimeSeconds(rock.Seed))
                (due ??= new List<string>()).Add(part.PartInstanceId);
        }
        if (due is null)
            return;
        foreach (var id in due)
            BreakUpHeldComet(id);
    }

    /// <summary>
    /// Plan 1091: lets go of the comet held as part <paramref name="rockPartId"/> and breaks it into pieces on orbits about the craft's body. Null on success, or why not. Public for the harness and tests.
    /// </summary>
    public string? BreakUpHeldComet(string rockPartId)
    {
        _cometPressureSeconds.Remove(rockPartId);
        if (World.Vessels.Count <= PrimaryVesselIndex || World.Vessels[PrimaryVesselIndex].AssemblyParts is not { } parts)
            return Txt.Get("#PERI_ag_no_craft");
        CraftAssemblyPart? found = null;
        foreach (var p in parts)
            if (p.PartInstanceId == rockPartId)
                found = p;
        if (found is not { } rockPart || !HeldAsteroid.TryRead(rockPart, out var rock) || !rock.IsComet || rockPart.ParentInstanceId is not { } clawId)
            return Txt.Get("#PERI_ag_not_held_comet");
        var firstNew = World.Vessels.Count;
        var error = ExecuteAction(PrimaryVesselIndex, clawId, ActionGrappleRelease);
        if (error is not null)
            return error;
        var index = -1;
        for (var i = PrimaryVesselIndex + 1; i < World.Vessels.Count; i++)
            if (World.Vessels[i].SpaceObject is { IsComet: true } c && c.Pid == rock.Pid)
                index = i;
        if (index < 0)
            return Txt.Get("#PERI_ag_comet_stayed");
        var entry = World.Vessels[index];
        var parent = (AsteroidState)entry.SpaceObject!;
        var body = FindBody(World, entry.Vessel.DominantBodyId);
        var state = TwoBody.StateFromElements(body.Mu, parent.Orbit, entry.Vessel.UniversalTime);
        var pieces = CometBreakup.Fragments(parent, state.Position, state.Velocity, body.Mu, body.Id, entry.Vessel.UniversalTime, parent.ShapeSeed);
        World.ReplaceEntry(index, AsteroidEntry(pieces[0], entry.Vessel.UniversalTime));
        for (var i = 1; i < pieces.Count; i++)
            World.AddVessel(AsteroidEntry(pieces[i], entry.Vessel.UniversalTime));
        CometBreakupCount++;
        LastGrappleEvent = Txt.Get("#PERI_ag_broke_event");
        PostMessage(MessageCategory.Vessel, MessageSeverity.Warning, Txt.Get("#PERI_ag_broke_title"), Txt.Get("#PERI_ag_broke_body", pieces.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        WakeSpaceObjects();
        return null;
    }
}
