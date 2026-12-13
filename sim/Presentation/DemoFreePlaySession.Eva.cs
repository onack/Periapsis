// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 071b: control switching, going outside, walking and jetpack flight, boarding and flags.
/// The primary is always vessel 0; switching control reorders the world (<see cref="World.World.MoveToFront"/>)
/// and remaps every per-index reference in one place, <see cref="RemapVesselIndices"/>.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>The part name of a person outside. A save literal (docs/01 §12.4.1), matched, not chosen.</summary>
    public const string EvaPartName = "kerbalEVA";

    /// <summary>The part name of a flag. A save literal (docs/01 §12.4.1, 98 of 98 flag vessels).</summary>
    public const string FlagPartName = "flag";

    /// <summary>
    /// The agency flag url (plan 350): the game's flag, which a craft and a planted flag use unless they name another. Lives on the world so a save carries it; setting it changes what the
    /// next frames draw. The default flag when none was set.
    /// </summary>
    public string AgencyFlag
    {
        get => string.IsNullOrWhiteSpace(World.AgencyFlag) ? Periapsis.Data.Scene.FlagCatalogue.DefaultUrl : World.AgencyFlag!;
        set => World.AgencyFlag = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>The resource a person outside carries. A resource-definition literal.</summary>
    public const string EvaPropellantName = "EVA Propellant";

    /// <summary>How close (between surfaces) a person must be to a part with a free seat to board it, m. [H]</summary>
    public const double BoardingDistanceMetres = 2.0;

    /// <summary>Largest speed relative to the vessel at which boarding is allowed, m/s. [H]</summary>
    public const double BoardingMaxRelativeSpeedMetresPerSecond = 2.5;

    /// <summary>Mass of a flag, kg. [H]</summary>
    public const double FlagMassKg = 10.0;

    /// <summary>
    /// Plan 122: the attitude of each vessel held on the ground by a control switch, in the body-fixed frame. A held
    /// vessel's world record keeps an inertial attitude, which the turning body leaves behind; control returns to it
    /// with this turned back to the body's angle at that time, so it comes back as it stood (a held craft left for a
    /// minute otherwise returns tilted by the body's rotation, about 0.017 degrees a second at the home body).
    /// </summary>
    private readonly Dictionary<int, Quat> _heldAttitudeBodyFixed = new();

    private (EvaInput Input, int Steps)? _evaInputOverride;
    private bool _evaOnGround;

    // Plan 358: the jump key was down at the last person step (a jump needs a fresh press), the person is in the air after a jump, and the craft's RCS switch while a person is outside is
    // the person's jetpack (kept here while control is on the person, so a craft's own RCS state comes back when they board).
    private bool _evaJumpHeld;
    private bool _evaJumping;
    private EvaJetpackRamp _evaRamp; // plan 575

    // Plan 442: the person is limp after a hard hit (tumbling, no control) until they have lain still for the recover time.
    private EvaRagdoll.State _evaRagdoll = EvaRagdoll.State.Standing;

    /// <summary>
    /// Plan 442: a landing needs this many times the install's stumble speed to throw a person: a jump's own landing (4.9 m/s on the home body) and a step down a metre
    /// are not a fall; a drop of about 2.5 m is. Hits on a vessel or a building use the stumble speed itself. [H] Tune here.
    /// </summary>
    public const double EvaLandingStumbleFactor = 2.0;

    /// <summary>Plan 442: the controlled person is limp (tumbling, no control until they have lain still and stand up).</summary>
    public bool EvaLimp => PrimaryKind == VesselKind.Eva && _evaRagdoll.Limp;

    /// <summary>Plan 442: the thresholds of the limp state, from the install's person part (<see cref="EvaRagdoll.Settings.Default"/> without one).</summary>
    public EvaRagdoll.Settings EvaRagdollSettings =>
        EvaSuit is { } suit ? new EvaRagdoll.Settings(suit.StumbleThreshold, suit.RecoverThreshold, suit.RecoverTime) : EvaRagdoll.Settings.Default;

    /// <summary>
    /// Plan 442: something struck the controlled person at <paramref name="closingSpeed"/> (m/s into the surface) with body-fixed velocity <paramref name="velocityBodyFixed"/>:
    /// above the stumble speed they go limp. Does nothing for a fatal speed (the crash rule owns that), when already limp, or when not a person outside.
    /// </summary>
    private void EvaStruck(double closingSpeed, Vec3 velocityBodyFixed, Vec3 positionBodyFixed, Vec3 facingBodyFixed, double triggerSpeed)
    {
        if (PrimaryKind != VesselKind.Eva || _evaRagdoll.Limp || EvaHeld || closingSpeed > EvaMotion.CrashSpeedMetresPerSecond)
            return;
        if (closingSpeed <= triggerSpeed)
            return;
        _evaRagdoll = EvaRagdoll.Begin(velocityBodyFixed, positionBodyFixed.Normalized, facingBodyFixed);
        _evaJumping = false;
    }

    /// <summary>Plan 388 (tests): the ground the person stands on, in place of the terrain.</summary>
    private IGroundProbe? _evaGroundProbeOverride;

    /// <summary>Plan 388 (tests): stand the controlled person on <paramref name="probe"/> (body-fixed) instead of the terrain; null restores the terrain.</summary>
    public void SetEvaGroundProbeOverride(IGroundProbe? probe) => _evaGroundProbeOverride = probe;
    private bool _craftRcsEnabled = true;
    /// <summary>Plan 542: the brake latch, stability assist and hold mode of each craft control left for a person, by vessel index (remapped with the others).</summary>
    private readonly Dictionary<int, (bool Brake, bool Assist, StabilityHoldMode Hold)> _craftSwitches = new();
    private double[]? _evaPackDuty;

    /// <summary>
    /// Plan 358: the controlled person's jetpack nozzles in their body frame (+X right, +Y up, +Z facing), the six that push along the three axes, drawn as RCS puffs by the heads
    /// (<see cref="RcsPuffRules"/>). A nozzle sits opposite the push. Placement on the figure's pack is our own [H].
    /// </summary>
    public static IReadOnlyList<FlightControls.RcsThruster> EvaPackThrusters { get; } = BuildEvaPackThrusters();

    /// <summary>Duty (0 to 1) of each of <see cref="EvaPackThrusters"/> at the last person step, or null while the jetpack is off or idle.</summary>
    public double[]? EvaPackDuty => PrimaryKind == VesselKind.Eva ? _evaPackDuty : null;

    private static IReadOnlyList<FlightControls.RcsThruster> BuildEvaPackThrusters()
    {
        FlightControls.RcsThruster Nozzle(Vec3 position, Vec3 push) => new(position, EvaMotion.JetpackThrustNewtons, 240.0, EvaPropellantName, push);
        return new[]
        {
            Nozzle(new Vec3(0.0, 0.10, -0.30), new Vec3(0, 0, 1)),   // push forward
            Nozzle(new Vec3(0.0, 0.10, 0.30), new Vec3(0, 0, -1)),   // push back
            // Plan 438: the body's +X is the person's left (the free-flight step thrusts along -Right), so a push right is along -X and its nozzle sits on the +X (left) side, and the reverse.
            Nozzle(new Vec3(0.30, 0.10, -0.10), new Vec3(-1, 0, 0)), // push right (key E)
            Nozzle(new Vec3(-0.30, 0.10, -0.10), new Vec3(1, 0, 0)), // push left (key Q)
            Nozzle(new Vec3(0.0, -0.30, -0.20), new Vec3(0, 1, 0)),  // push up
            Nozzle(new Vec3(0.0, 0.45, -0.20), new Vec3(0, -1, 0)),  // push down
        };
    }

    private static double[]? PackDuty(EvaInput input)
    {
        double F(double v) => System.Math.Clamp(v, 0.0, 1.0);
        var duty = new[] { F(input.Forward), F(-input.Forward), F(input.Right), F(-input.Right), F(input.Up), F(-input.Up) };
        return duty.Any(d => d > 0.0) ? duty : null;
    }

    // Plan 348: what the controlled person is doing, for drawing them (the clip table of CrewClipTable), set at the end of each person step.
    private CrewMotion _crewMotion = CrewMotion.Standing;
    private double? _flagPlantedUt;
    private int _flagPlantedVessel = -1;

    /// <summary>
    /// Plan 1561: seconds of universal time since the flag that is vessel <paramref name="vesselIndex"/> was planted in this session, or null for any other flag (one loaded from a save,
    /// one planted before this session): that flag is already standing. The head plays the flag's deployment clip from this age, so a flag planted a moment ago is seen mid-deployment.
    /// </summary>
    public double? FlagPlantAgeSeconds(int vesselIndex) =>
        vesselIndex == _flagPlantedVessel && _flagPlantedUt is { } at && UniversalTime - at >= 0 ? UniversalTime - at : null;

    /// <summary>
    /// Plan 348: what the person that is vessel <paramref name="vesselIndex"/> is doing, for choosing their animation clip (<see cref="CrewAnimationController"/>).
    /// The controlled person's is read off their last step (ground or air, the ladder, the chute phase, the speeds in their own frame, the turn key and the jetpack
    /// keys); any other person is still (on the ground when the world holds them there, else floating).
    /// </summary>
    public CrewMotion CrewMotionOf(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return CrewMotion.Standing;
        if (vesselIndex == PrimaryVesselIndex && PrimaryKind == VesselKind.Eva)
        {
            var planting = _flagPlantedUt is { } at && UniversalTime - at >= 0 && UniversalTime - at < CrewClipTable.FlagPlantSeconds;
            return _crewMotion with { PlantingFlag = planting && _evaOnGround, InWater = _evaSwimming, HelmetOn = HelmetOnOf(vesselIndex), Lamp = LampOf(vesselIndex) };
        }
        return new CrewMotion(OnGround: World.Vessels[vesselIndex].LandedBodyFixed is not null, HelmetOn: HelmetOnOf(vesselIndex), Lamp: LampOf(vesselIndex), Limp: _limpPersons.ContainsKey(vesselIndex));
    }

    /// <summary>Plan 411: a person's centre this far above the water plane or less, over deep water, floats instead of falling (m).</summary>
    public const double EvaSwimEnterHeightMetres = 0.6;

    /// <summary>Plan 411: ground within this far above the water plane over deep water is the water itself (a pier or hull sits higher) (m).</summary>
    public const double EvaSeaPlaneToleranceMetres = 0.3;

    /// <summary>Plan 411: the controlled person is floating in the sea.</summary>
    public bool EvaSwimming => PrimaryKind == VesselKind.Eva && _evaSwimming;

    /// <summary>The kind of the controlled vessel.</summary>
    public VesselKind PrimaryKind => World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].Kind : VesselKind.Craft;

    /// <summary>
    /// Height of the controlled person's centre above the surface under them (terrain or pad deck), measured
    /// at the start of the last step; null with nothing within reach. Standing, it is <see cref="EvaMotion.RadiusMetres"/>.
    /// </summary>
    public double? LastEvaClearanceMetres { get; private set; }

    /// <summary>True while the controlled person stands on the ground.</summary>
    public bool EvaOnGround => PrimaryKind == VesselKind.Eva && _evaOnGround;

    /// <summary>Harness seam: hold an EVA input for <paramref name="steps"/> steps, overriding the controls.</summary>
    public void SetEvaInputOverride(EvaInput input, int steps) => _evaInputOverride = steps > 0 ? (input, steps) : null;

    /// <summary>
    /// How many times control has moved to another vessel (plan 122). A host that watches for a change of
    /// controlled vessel cannot tell two copies of the same craft apart by name or part ids; this tells it.
    /// </summary>
    public int ControlSwitchCount { get; private set; }

    // ── Control switching ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Take control of vessel <paramref name="index"/> (plan 071b §13, plan 122): any vessel, wherever it is, on
    /// any body; not a flag or a released clamp. The vessel left behind is held where it stands if it was on the
    /// ground, keeps flying in the bubble if it is within <see cref="VesselActivationRanges.OrbitPackMetres"/> of the
    /// new primary on the same body, and otherwise goes to rails on its orbit. Returns null, or why not.
    /// </summary>
    public string? SwitchControlTo(int index)
    {
        // Plan 2300 (owner, 2026-12-11, the original): a switch to another vessel, going on EVA and boarding a different vessel all go through here, and each greys out
        // the revert options for the rest of the flight. A switch the game refuses changes nothing. (Plan 1160 lost the revert on a craft-to-craft switch only, and
        // a person going outside kept it; both are now the same lock.)
        var switchingVessel = index >= 0 && index < World.Vessels.Count && index != PrimaryVesselIndex;
        if (switchingVessel && SwitchRefusal(index) is null)
            NotifyExternalVesselSwitch(index); // plan 2318: the mods see the switch before anything moves
        // Plan 2333: an EVA vessel whose only person died in a crash is left behind by the switch and goes with it (the original has no such vessel); the crash
        // flag is read by the step that declared it, so the vessel is removed when control leaves it, not in that step.
        var leavingDeadEva = switchingVessel && _isCrashed && PrimaryKind == VesselKind.Eva && World.Vessels[PrimaryVesselIndex].Crew is null;
        var result = SwitchControlCore(index);
        if (result is null && switchingVessel)
            LockRevert();
        if (result is null && leavingDeadEva)
            RemoveVesselCore(PrimaryVesselIndex + 1); // the outgoing vessel is at the next index after the switch (RemoveVessel's rule)
        return result;
    }

    /// <summary>
    /// Plan 2300: the revert options (to launch and to the building) are greyed out for the rest of this flight. The record and what a revert puts back are kept, so the
    /// labels still read as they did; every revert path refuses while the lock holds (<see cref="ActiveRevertRefusal"/>).
    /// </summary>
    public void LockRevert() => World.SetRevertLocked(true);

    /// <summary>
    /// Plan 2301 (owner, 2026-12-11): a dock or an undock of the controlled vessel locks the revert exactly as a switch does. Called after a dock or undock
    /// succeeded; a vessel the player does not control (another pair in the world) changes nothing.
    /// </summary>
    private void LockRevertIfControlled(int vesselIndex)
    {
        if (vesselIndex == PrimaryVesselIndex)
            LockRevert();
    }

    /// <summary>Plan 2300: whether the revert options are greyed out for the rest of this flight.</summary>
    public bool RevertLocked => World.RevertLocked;

    /// <summary>Plan 2300: why the revert options are unavailable (the pause menu and the flight report show it as the tooltip), or null when a revert may go ahead.</summary>
    public string? ActiveRevertRefusal() => World.RevertLocked ? Txt.Get("#PERI_pause_revert_locked") : null;

    /// <summary>
    /// Plan 1160: the revert record and what a revert puts back are dropped (a flight loaded from a save that is not locked: its launched craft and the vessels it left are
    /// not kept, so a revert could not put them back); the pause menu then offers none.
    /// </summary>
    public void ForgetRevert()
    {
        World.SetRevert(null);
        _launchOthers = null;
        _launchStranded = null;
    }

    private string? SwitchControlCore(int index)
    {
        if (SwitchRefusal(index) is { } refusal)
            return refusal;
        if (!TryPrimaryPhys(out var phys, out var body))
            return "no primary";
        // Plan 122: the outgoing vessel stays in the bubble only when the new primary is on the same body and close
        // (PositionOf is null across bodies); anywhere else it goes to rails.
        var outgoingStaysInBubble = PositionOf(index, body) is { } t
            && (t.Position - phys.Position).Magnitude <= VesselActivationRanges.OrbitPackMetres;

        // Plan 214: control leaving a person who holds a ladder lets them go with the vessel's velocity.
        if (EvaHeld)
            ReleaseLadder();
        // The outgoing primary: its current state into the world, and held if it was standing.
        CommitFlightToWorld();
        CommitManoeuvrePlanToWorld(); // plan 371: the outgoing vessel's nodes go with its record
        World.SetAttitude(PrimaryVesselIndex, EffectiveAttitude);
        World.SetThrottle(PrimaryVesselIndex, _controls.Throttle);
        var outgoingAttitude = EffectiveAttitude;
        var outgoingKind = PrimaryKind;
        // Plan 462: a limp person stays limp (and in the bubble) when control leaves them, and a limp one control goes to is limp under control.
        EvaRagdoll.State? outgoingLimp = outgoingKind == VesselKind.Eva && _evaRagdoll.Limp ? _evaRagdoll : null;
        EvaRagdoll.State? incomingLimp = _limpPersons.TryGetValue(index, out var limpState) ? limpState : null;
        // Plan 494: a craft floating in the sea stays where it floats. Left to the bubble it became a loose piece that the ground rules put down on the water plane
        // (its lowest point at the surface), which shoved a capsule lying hatch-down up out of the water the moment its person went outside. Held at its floating
        // point, it keeps its depth and its attitude, and reads as splashed (the held vessel over deep water).
        var outgoingFloating = outgoingKind == VesselKind.Craft && _inWater && _waterSubmergedVolume > 0;
        var outgoingLanded = (IsLanded || _evaOnGround || outgoingFloating) && outgoingLimp is null;
        // Plan 586: a craft that is rolling over the ground keeps moving in the bubble (momentum, rolling resistance, brakes) instead of being frozen where it stood.
        var outgoingRolling = outgoingLanded && !outgoingFloating && outgoingKind == VesselKind.Craft && outgoingStaysInBubble
            && GroundSpeed(phys, body) > RollingStartSpeedMetresPerSecond;
        // Plan 607: a wheeled craft its crew steps out of keeps its wheel physics while the person is near (a rover on a slope rolls or stays by its brakes).
        var outgoingOnWheels = outgoingLanded && !outgoingFloating && outgoingKind == VesselKind.Craft && outgoingStaysInBubble
            && World.Vessels[index].Kind == VesselKind.Eva && HasWheelsForContact(World.Vessels[PrimaryVesselIndex])
            && PositionOf(index, body) is { } nearby && (nearby.Position - phys.Position).Magnitude < LeftCraftFullPhysicsMetres;
        if (outgoingOnWheels)
            outgoingRolling = true;
        if (outgoingRolling)
            outgoingLanded = false;
        var outgoingBodyFixed = BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime));
        var incoming = _unpacked.TryGetValue(index, out var unpacked) ? unpacked : (PhysicsState?)null;
        var incomingHeld = World.Vessels[index].LandedBodyFixed is not null;

        World.MoveToFront(index, out var remap);
        RemapVesselIndices(remap);
        _separating.Clear();
        _rolling.Remove(PrimaryVesselIndex); // the craft control goes to is flown again
        _leftBodies.Remove(PrimaryVesselIndex);
        _leftHeight.Remove(PrimaryVesselIndex);
        _leftWheelSnapshots.Remove(PrimaryVesselIndex);
        var outgoing = remap(PrimaryVesselIndex);
        if (outgoingKind == VesselKind.Craft)
            NoteOutgoingWheelStates(outgoing); // plan 632: its wheels as drawn, for as long as it is not the controlled one
        _unpacked.Remove(PrimaryVesselIndex);
        _limpPersons.Remove(PrimaryVesselIndex);
        if (outgoingLimp is { } carriedLimp && outgoingStaysInBubble)
            _limpPersons[outgoing] = carriedLimp;
        // Plan 122: a held vessel control returns to stands as it did when it was left, in the body's frame.
        if (incomingHeld && _heldAttitudeBodyFixed.Remove(PrimaryVesselIndex, out var standing))
        {
            var incomingBody = FindBody(World, World.Vessels[PrimaryVesselIndex].Vessel.DominantBodyId);
            var angle = incomingBody.RotationAngleAt(UniversalTime);
            World.SetAttitude(PrimaryVesselIndex, (Quat.FromAxisAngle(Vec3.UnitZ, angle) * standing).Normalized);
        }
        if (outgoingLanded)
        {
            World.SetLandedBodyFixed(outgoing, outgoingBodyFixed);
            _heldAttitudeBodyFixed[outgoing] =
                (Quat.FromAxisAngle(Vec3.UnitZ, -body.RotationAngleAt(phys.UniversalTime)) * outgoingAttitude).Normalized;
        }
        else if (outgoingStaysInBubble)
        {
            _unpacked[outgoing] = phys;
            if (outgoingRolling)
            {
                _rolling.Add(outgoing);
                if (outgoingOnWheels)
                    BeginLeftCraft(outgoing);
            }
        }
        else
            World.SetOnRails(outgoing, true); // its record is already the rails form (CommitFlightToWorld above)

        // The incoming primary: its state from the bubble when it was there, else from its record.
        // Plan 161: the held point is the truth for a standing craft; its rails record may be a circular
        // bookkeeping record (a surface state with no usable orbit), so restore from the body-fixed point.
        Vec3? incomingBodyFixed = incomingHeld ? World.Vessels[PrimaryVesselIndex].LandedBodyFixed : null;
        if (incomingHeld)
            World.SetLandedBodyFixed(PrimaryVesselIndex, null);
        // The launch site is the same for every vessel of this flight: keep the pad deck available.
        var spawnedOnPad = SpawnedOnPad;
        ApplyLoadedVesselState();
        SpawnedOnPad = spawnedOnPad;
        if (incoming is { } p)
        {
            _flight = FlightSession.FromPhysics(p, _flight?.Policy, World.Vessels[PrimaryVesselIndex].Vessel.Name)
                .WithAttitude(_attitude ?? new AttitudeState(EffectiveAttitude, Vec3.Zero));
        }
        else if (_flight is { Mode: FlightMode.Rails }
            && TryPositionPhysics(PrimaryVesselIndex, FindBody(World, World.Vessels[PrimaryVesselIndex].Vessel.DominantBodyId)) is { } fromRails)
        {
            // Plan 122: the incoming vessel's own body, not the old primary's: gravity, atmosphere and terrain follow it.
            _flight = FlightSession.FromPhysics(fromRails, null, World.Vessels[PrimaryVesselIndex].Vessel.Name)
                .WithAttitude(_attitude ?? new AttitudeState(EffectiveAttitude, Vec3.Zero));
        }
        if (incomingBodyFixed is { } heldPoint && PrimaryKind == VesselKind.Craft)
        {
            var heldBody = FindBody(World, World.Vessels[PrimaryVesselIndex].Vessel.DominantBodyId);
            var heldPosition = BodyFixedFrame.ToInertial(heldPoint, heldBody.RotationAngleAt(UniversalTime));
            var heldMass = World.Vessels[PrimaryVesselIndex].Inventory?.TotalMassKg ?? 1.0;
            _flight = FlightSession.FromPhysics(
                    new PhysicsState(heldBody.Id, heldPosition,
                        BodyFixedFrame.SurfaceVelocity(heldPosition, heldBody.RotationPeriod), UniversalTime,
                        heldMass > 0 ? heldMass : 1.0),
                    _flight?.Policy, World.Vessels[PrimaryVesselIndex].Vessel.Name)
                .WithAttitude(_attitude ?? new AttitudeState(EffectiveAttitude, Vec3.Zero));
        }
        ResetPrimaryCaches();
        IsLanded = incomingHeld && PrimaryKind == VesselKind.Craft;
        _evaOnGround = incomingHeld && PrimaryKind == VesselKind.Eva;
        // Plan 078, decision 1: released clamps are left behind when the player changes vessel.
        RemoveAllClampFixtures();
        ControlSwitchCount++;
        // Plan 358: the RCS switch is a person's jetpack while they are outside. A person stepping out in the air or in space starts with it on (as the original's does), on the
        // ground with it off (R switches it); a craft control returns to gets its own RCS state back.
        _evaJumping = false;
        _evaJumpHeld = false;
        _evaRagdoll = PrimaryKind == VesselKind.Eva && incomingLimp is { } resumedLimp ? resumedLimp : EvaRagdoll.State.Standing;
        if (outgoingKind == VesselKind.Craft && PrimaryKind == VesselKind.Eva)
        {
            _craftRcsEnabled = RcsEnabled;
            RcsEnabled = !_evaOnGround;
            // Plan 542: the brake latch and the stability assist are the craft's own state; the person has neither, and a B tap while outside must not become the craft's.
            _craftSwitches[outgoing] = (BrakeLatched, StabilityAssistEnabled, StabilityHoldMode);
            BrakeLatched = false;
        }
        else if (outgoingKind == VesselKind.Eva && PrimaryKind == VesselKind.Craft)
        {
            RcsEnabled = _craftRcsEnabled;
            // The boarded craft's own saved state; one with none keeps what it has (the latch the person cleared, assist as is).
            if (_craftSwitches.Remove(PrimaryVesselIndex, out var saved))
            {
                BrakeLatched = saved.Brake;
                StabilityAssistEnabled = saved.Assist;
                StabilityHoldMode = saved.Hold;
            }
        }
        AlignPersonToCamera();
        return null;
    }

    /// <summary>
    /// Plan 741: control that has just moved to a person who is outside (not holding a ladder, not limp) turns them to the camera by the plan 575 rule: on the ground the heading follows the
    /// camera's horizontal forward with the feet on the ground normal, elsewhere head along the camera's up and back to the camera. The camera does not move, so it ends behind them and
    /// forward walks away from it. No camera direction (headless, tests) leaves them as they were.
    /// </summary>
    private void AlignPersonToCamera()
    {
        if (PrimaryKind != VesselKind.Eva || EvaHeld || _evaRagdoll.Limp || EvaCameraForward is not { } camForward)
            return;
        if (!TryPrimaryPhys(out var phys, out _))
            return;
        var current = EffectiveAttitude;
        var up = phys.Position.Normalized;
        Quat aligned;
        if (IsLanded || _evaOnGround || EvaCameraUp is not { } camUp)
            aligned = FacingAttitude(up, FacingAlongCamera(up, camForward, current.Rotate(Vec3.UnitZ)));
        else
            aligned = FacingAttitudeAbout(camUp, camForward, current);
        SetPrimaryAttitudeKeepHold(aligned);
    }

    /// <summary>Every per-vessel-index reference the session keeps, moved by <paramref name="remap"/>.</summary>
    private void RemapVesselIndices(Func<int, int> remap)
    {
        RemapRolling(remap);
        RemapCrashPieces(remap); // plan 729
        var moved = _unpacked.ToDictionary(kv => remap(kv.Key), kv => kv.Value);
        _unpacked.Clear();
        foreach (var kv in moved)
            _unpacked[kv.Key] = kv.Value;
        if (_limpPersons.Count > 0)
        {
            var movedLimp = _limpPersons.ToDictionary(kv => remap(kv.Key), kv => kv.Value);
            _limpPersons.Clear();
            foreach (var kv in movedLimp)
                _limpPersons[kv.Key] = kv.Value;
        }
        if (_craftSwitches.Count > 0)
        {
            var movedSwitches = _craftSwitches.ToDictionary(kv => remap(kv.Key), kv => kv.Value);
            _craftSwitches.Clear();
            foreach (var kv in movedSwitches)
                _craftSwitches[kv.Key] = kv.Value;
        }
        var movedHeld = _heldAttitudeBodyFixed.ToDictionary(kv => remap(kv.Key), kv => kv.Value);
        _heldAttitudeBodyFixed.Clear();
        foreach (var kv in movedHeld)
            _heldAttitudeBodyFixed[kv.Key] = kv.Value;
        if (TargetVesselIndex is int target)
        {
            // Plan 123: a vessel that becomes the controlled one is no longer a target.
            var remapped = remap(target);
            TargetVesselIndex = remapped == PrimaryVesselIndex ? null : remapped;
        }
        if (_pendingAutoCaptureIndex is int capture)
            _pendingAutoCaptureIndex = remap(capture);
        _debrisOcclusion.Clear();
        VesselIndicesRemapped?.Invoke(remap);
    }

    /// <summary>Plan 567: raised after control moved or a vessel was removed, with the old-index to new-index map, so a head that keeps per-vessel-index state can follow it.</summary>
    public event Action<Func<int, int>>? VesselIndicesRemapped;

    /// <summary>Forget everything cached about the previous primary's shape and contact.</summary>
    private void ResetPrimaryCaches()
    {
        ResetContactState();
        _contactElements = null;
        _hullPoints = null;
        _hullStates = null;
        _hullBuiltFrom = null;
        _hullCache = null;
        _dragOcclusionParts = null;
        _dragOcclusion = null;
        _dragOcclusionState = null;
        _thermalReadouts = Array.Empty<PartThermalReadout>();
        _groundClearanceMetres = null;
        _restingSurfaceRadiusMetres = 0;
        _standingOnPadDeck = false;
        _holdAttitude = null;
        _pendingFacilityContacts = null;
        _facilityContactsReported = false;
        _pendingSupportRadius = null;
        _supportReported = false;
        _isCrashed = false;
    }

    /// <summary>Remove non-primary vessel <paramref name="index"/>, shifting every per-index reference after it.</summary>
    private void RemoveVesselAt(int index)
    {
        if (index <= PrimaryVesselIndex || index >= World.Vessels.Count)
            return;
        World.RemoveVessel(index);
        _unpacked.Remove(index);
        _rolling.Remove(index);
        _leftBodies.Remove(index);
        _leftHeight.Remove(index);
        _heldAttitudeBodyFixed.Remove(index);
        RemapVesselIndices(i => i > index ? i - 1 : i);
        if (TargetVesselIndex == index)
            TargetVesselIndex = null;
    }

    /// <summary>Position and velocity of vessel <paramref name="index"/> relative to <paramref name="body"/> (inertial).</summary>
    private (Vec3 Position, Vec3 Velocity)? PositionOf(int index, BodyRecord body)
    {
        if (index == PrimaryVesselIndex && TryPrimaryPhys(out var primary, out _))
            return (primary.Position, primary.Velocity);
        if (_unpacked.TryGetValue(index, out var p))
            return (p.Position, p.Velocity);
        var v = World.Vessels[index].Vessel;
        if (v.DominantBodyId != body.Id)
            return null;
        // Plan 323: a held vessel is where its body-fixed point is at the primary's time; its record is a step old (175 m/s of body rotation = metres).
        if (World.Vessels[index].LandedBodyFixed is not null && TryPrimaryPhys(out var heldRef, out _))
        {
            var (heldPosition, _) = HeldPieceAt(index, body, heldRef.UniversalTime);
            return (heldPosition, BodyFixedFrame.SurfaceVelocity(heldPosition, body.RotationPeriod));
        }
        var rel = v.RelativeState(body.Mu);
        return (rel.Position, rel.Velocity);
    }

    private PhysicsState? TryPositionPhysics(int index, BodyRecord body)
    {
        if (PositionOf(index, body) is not { } s)
            return null;
        var mass = World.Vessels[index].Inventory?.TotalMassKg ?? 1.0;
        return new PhysicsState(body.Id, s.Position, s.Velocity, UniversalTime, mass > 0 ? mass : 1.0);
    }

    // ── Going outside ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Plan 520: why <paramref name="crewName"/> cannot go outside now, or null: the check <see cref="GoEva"/> opens with, cheap, for the head to grey the EVA
    /// button (with this text as its tooltip) each time it is shown instead of reporting an error after the press.
    /// </summary>
    public string? EvaRefusal(string crewName)
    {
        if (PrimaryKind != VesselKind.Craft || IsCrashed)
            return ActionText.OnlyFromCrewed;
        // Plan 417: the astronaut complex's level decides whether crew may leave a vessel at all.
        if (EvaFacilityRefusal() is { } facilityRefusal)
            return facilityRefusal;
        var aboard = World.Vessels[PrimaryVesselIndex].Crew?.Values.Any(names => names.Contains(crewName)) == true;
        if (aboard && Roster.Find(crewName) is { Role: CrewRole.Tourist })
            return Txt.Get("#PERI_eva_tourist"); // plan 640: as in the original, a tourist is a passenger
        if (aboard && IsCrewUnconscious(crewName))
            return ActionText.Unconscious; // plan 668
        return aboard ? null : Txt.Get("#PERI_eva_not_aboard", crewName);
    }

    /// <summary>
    /// Plan 071b §7: <paramref name="crewName"/> leaves their seat and becomes a one-person vessel just
    /// outside their part, on the side away from the vessel's axis, with the vessel's velocity and a full
    /// jetpack; control moves to them. Returns null, or why not.
    /// </summary>
    public string? GoEva(string crewName)
    {
        if (EvaRefusal(crewName) is { } refusal)
            return refusal;
        if (!TryPrimaryPhys(out var phys, out var body))
            return "no primary";
        var entry = World.Vessels[PrimaryVesselIndex];
        var seat = entry.Crew?.FirstOrDefault(kv => kv.Value.Contains(crewName));
        if (seat is not { Key: not null } s)
            return Txt.Get("#PERI_eva_not_aboard", crewName);

        var attitude = EffectiveAttitude;
        var up = phys.Position.Normalized;
        // Plan 362: out of the part's own hatch when its model has one, facing outward along the hatch's axis.
        var exitBoxes = PartBoxesOfControlled();
        var airlockExit = AirlockExit(entry, s.Key, attitude, phys.Position, exitBoxes);
        // Plan 420: a part with a ladder next to its hatch (every stock pod and cockpit has one) puts the person out holding that ladder, as the original does; a part without one keeps the exit below.
        // Plan 1547 (owner: the person who steps out is aligned with the camera): a ladder holds the person to the rungs, facing them and with their head along the ladder, which is not the camera's
        // forward and up (a launched pod looked right by chance, a stranded cabin seen from anywhere did not). With a camera known the person takes the hatch exit below, aligned, and grabs the ladder
        // with the grab key.
        var ladderStart = EvaStartsOnLadder && !(EvaCameraForward is not null && EvaCameraBeforeLadder) ? LadderAtHatch(entry, s.Key, attitude, phys.Position, up) : null;
        Vec3 position;
        Vec3 faceAway;
        if (ladderStart is { } onLadder)
        {
            position = onLadder.Position;
            faceAway = onLadder.Facing * -1;
        }
        else if (airlockExit is { } hatch)
        {
            position = hatch.Position;
            faceAway = hatch.Outward;
        }
        else
        {
            // The fallback: beside the part's collision sphere, on the side away from the craft's middle, facing the part.
            var sphere = GetVesselCollisionSpheres().FirstOrDefault(c => c.PartInstanceId == s.Key);
            // Sphere centres are CoM-relative in the ASSEMBLY frame (stack axis +Y), not the body frame:
            // convert before applying the attitude, as LowestPointAlong does. Rotating them directly put a
            // pod that sits ahead of the CoM off to the side, and boarding it failed (reported in testing).
            var centre = sphere.RadiusMetres > 0
                ? attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(sphere.CentreBodyMetres))
                : Vec3.Zero;
            var radius = sphere.RadiusMetres > 0 ? sphere.RadiusMetres : 1.0;
            var side = centre - up * Vec3.Dot(centre, up);
            if (side.SqrMagnitude < 0.01)
            {
                side = attitude.Rotate(Vec3.UnitX);
                side -= up * Vec3.Dot(side, up);
                if (side.SqrMagnitude < 1e-6)
                    side = Vec3.Cross(up, Vec3.UnitZ);
            }
            side = side.Normalized;
            position = phys.Position + centre + side * (radius + EvaMotion.RadiusMetres + 0.2);
            faceAway = side * -1;
        }

        // Plan 1488: as in the original, a hatch that is blocked (against the ground, or by the craft's own parts) lets nobody out: they stay inside and are told.
        // Plan 2170: the parts are asked at the hatch itself, on every path (hatch exit, ladder start): the exit point above has already been slid out past any part in the way.
        if (HatchBlockerAt(entry, s.Key, attitude, exitBoxes) is not null
            || EvaExitBlocked(body, phys.UniversalTime, position, ladderStart is null && airlockExit is not null, phys.Position, exitBoxes))
        {
            PostMessage(MessageCategory.Crew, MessageSeverity.Warning, Txt.Get("#PERI_eva_hatch_title"), Txt.Get("#PERI_eva_hatch_text", crewName), toast: true);
            return ActionText.HatchObstructed;
        }

        // Plan 575 (owner choice): a person who steps out turns to the camera's heading, back to the camera, so forward moves away from it. A person put on a ladder keeps
        // the ladder's orientation (they face the rungs).
        if (ladderStart is null)
            faceAway = FacingAlongCamera(up, EvaCameraForward, faceAway);

        // Out of the seat.
        var remaining = entry.Crew!.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.Where(n => n != crewName).ToList());
        foreach (var empty in remaining.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList())
            remaining.Remove(empty);
        World.SetCrew(PrimaryVesselIndex, remaining.Count > 0 ? remaining : null);
        World.Roster.SetStatus(crewName, CrewStatus.Eva);

        // Standing up beside the vessel, facing it (on a ladder: up along its axis, facing the rungs).
        var evaAttitude = ladderStart is { } held ? held.Attitude : FacingAttitude(up, faceAway);
        // Plan 575 (owner: "the head is up and the feet down"): off the ground the person takes the camera's whole orientation, head along the camera's up and back to the camera,
        // so they look upright on screen however the craft is turned. On the ground they stand on the ground normal and only the heading follows the camera.
        if (ladderStart is null && !IsLanded && EvaCameraForward is { } camForward && EvaCameraUp is { } camUp)
            evaAttitude = FacingAttitudeAbout(camUp, camForward, evaAttitude);
        var partId = EvaPartName + "_" + System.Math.Abs(crewName.GetHashCode()).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var propellant = new ResourceDefinition(EvaPropellantName, EvaMotion.PropellantKgPerUnit);
        var inventory = new ResourceInventory(EvaMotion.DryMassKg, new[]
        {
            ResourceTank.Create(propellant, EvaMotion.PropellantCapacityUnits, EvaMotion.PropellantCapacityUnits,
                flowMode: ResourceFlowMode.NoFlow, ownerPartInstanceId: partId),
        });
        var evaPhys = new PhysicsState(body.Id, position, phys.Velocity, phys.UniversalTime, inventory.TotalMassKg);
        World.AddVessel(new WorldVessel(
            RailsFromPhysics(evaPhys, body, crewName),
            Inventory: inventory,
            PartNames: new[] { EvaPartName },
            Sit: IsLanded ? "LANDED" : entry.Sit,
            AssemblyParts: new[] { new CraftAssemblyPart(partId, EvaPartName, new Pose(Vec3.Zero, Quat.Identity), inventory.TotalMassKg) },
            Attitude: evaAttitude,
            OnRails: false,
            Crew: new Dictionary<string, IReadOnlyList<string>> { [partId] = new[] { crewName } },
            Kind: VesselKind.Eva));
        var index = World.Vessels.Count - 1;
        _unpacked[index] = evaPhys;
        // Plan 447 (inventory step 5): the person's own slots, from the roster or the start items.
        SeedPersonInventory(index, partId, crewName);
        SeedPersonExternalState(index, partId, crewName); // plan 2119: what a mod keeps on the person's part (KIS's items) comes out with them
        QueueExternalKitMigration(index, partId); // plan 2119 (slice 8): loose items of the stock slots move into the mod's inventory once it is live
        var leftFromGround = IsLanded;
        var switched = SwitchControlTo(index);
        if (switched is not null)
            return switched;
        if (ladderStart is { } start)
        {
            // Plan 420: the person is the controlled vessel now; they hold the ladder from the first step (the host is found by name and part, never by index).
            World.SetEvaHold(PrimaryVesselIndex, start.Hold);
            _evaOnGround = false;
            IsLanded = false;
        }
        // Plan 358: out of a craft standing on the ground the jetpack is off; out in the air or in space it is on.
        RcsEnabled = !leftFromGround;
        // Plan 395: a helmet the roster has off goes back on at once where the air is not breathable.
        EnforceHelmet(body, phys.Position.Magnitude);
        SetPrimaryAttitudeKeepHold(evaAttitude);
        if (body.Name is { Length: > 0 } exitBody)
            RecordCrewEvent(crewName, FlightEvents.ExitVessel, exitBody);
        LastCrewEvent = (UniversalTime, $"{crewName} went outside");
        return null;
    }

    /// <summary>
    /// Plan 1488: true when the person's sphere at <paramref name="position"/> (inertial) would stand in the ground (the terrain, a pad deck, a building top) or, for a hatch exit, inside
    /// the craft's own part boxes. A ladder start is on the hull by design, so only the ground is asked there.
    /// </summary>
    private bool EvaExitBlocked(BodyRecord body, double universalTime, Vec3 position, bool checkOwnParts, Vec3 vesselPosition, IReadOnlyList<PartBox> boxes)
    {
        var posBf = BodyFixedFrame.FromInertial(position, body.RotationAngleAt(universalTime));
        var up = posBf.Normalized;
        var probe = _evaGroundProbeOverride ?? EvaContactProbe(body);
        if (probe.TryCast(posBf + up * 3.0, up * -1, 3.0 + EvaMotion.RadiusMetres + 1.0, out var hit)
            && Vec3.Dot(posBf - hit.Point, hit.Normal.Normalized) < 0.0) // the person's centre would be under the surface
        {
            // Plan 1493: over deep water the "ground" the probe finds is only the sea-level plane (as in the person's step): the sea is not an obstruction, so a person may leave a floating craft.
            var overSea = body.EquatorialRadius is double seaRadius && seaRadius > 0 && ElevationSampler is { } seaSampler
                          && IsDeepWaterBelow(body, seaSampler, posBf, seaRadius)
                          && hit.Point.Magnitude <= seaRadius + EvaSeaPlaneToleranceMetres;
            if (!overSea)
                return true;
        }
        return checkOwnParts && DistanceToBoxes(position, vesselPosition, boxes) < EvaMotion.RadiusMetres * 0.9;
    }

    /// <summary>
    /// Plan 575: the direction the head's camera looks, in the inertial frame; the head sets it each frame. A person going outside faces along it (its part along the ground, or
    /// along the tangent plane in space). Null (headless, tests) keeps the hatch's outward direction.
    /// </summary>
    public Vec3? EvaCameraForward { get; set; }

    /// <summary>Plan 575: the camera's up in the inertial frame (set with <see cref="EvaCameraForward"/>); a person stepping out off the ground has their head along it.</summary>
    public Vec3? EvaCameraUp { get; set; }

    /// <summary>Plan 575: the attitude with +Y along <paramref name="up"/> and +Z along <paramref name="forward"/> (made perpendicular to up); <paramref name="fallback"/> when they are parallel.</summary>
    public static Quat FacingAttitudeAbout(Vec3 up, Vec3 forward, Quat fallback)
    {
        var u = up.Normalized;
        var flat = forward - u * Vec3.Dot(forward, u);
        return flat.SqrMagnitude < 1e-9 ? fallback : FacingAttitude(u, flat);
    }

    /// <summary>
    /// Plan 575: the way a person stepping out faces: <paramref name="cameraForward"/> without its part along <paramref name="up"/>, or <paramref name="fallback"/> when there is no
    /// camera direction or it points (nearly) along up and has no heading.
    /// </summary>
    public static Vec3 FacingAlongCamera(Vec3 up, Vec3? cameraForward, Vec3 fallback)
    {
        if (cameraForward is not { } cam)
            return fallback;
        var flat = cam - up * Vec3.Dot(cam, up);
        return flat.SqrMagnitude < 1e-6 * System.Math.Max(cam.SqrMagnitude, 1e-12) ? fallback : flat.Normalized;
    }

    /// <summary>The last EVA, boarding or flag event, for the HUD (plan 071c).</summary>
    public (double Time, string Message)? LastCrewEvent { get; private set; }

    private void SetPrimaryAttitudeKeepHold(Quat attitude)
    {
        var state = new AttitudeState(attitude.Normalized, Vec3.Zero);
        _attitude = state;
        _controls = _controls with { Attitude = state.Orientation };
        _flight = _flight?.WithAttitude(state);
        _holdAttitude = null;
    }

    private IReadOnlyDictionary<string, Periapsis.Data.Parts.PartAirlock>? _airlocksByPartName;

    /// <summary>The hatch of every part, by part name (plan 362); the loader fills it from the install's models, a test can set its own. Null means no part has one.</summary>
    public IReadOnlyDictionary<string, Periapsis.Data.Parts.PartAirlock>? AirlocksByPartName
    {
        get => _airlocksByPartName;
        set => _airlocksByPartName = value;
    }

    /// <summary>The distance past the hull's face a person's sphere is left at when they step out of a hatch, metres (the sphere's surface is this far from the box).</summary>
    public const double AirlockClearanceMetres = 0.05;

    /// <summary>
    /// Plan 362: where a person stepping out of part <paramref name="partId"/> of <paramref name="entry"/> is put, in the inertial frame, and the way they face: the part's hatch carried
    /// by the part's pose and the vessel's attitude, then moved out along its axis until the person's sphere stands just clear of every part box (<paramref name="boxes"/>, centre-relative
    /// and world-aligned at the attitude). Null when the part's model has no hatch.
    /// </summary>
    private (Vec3 Position, Vec3 Outward)? AirlockExit(WorldVessel entry, string partId, Quat attitude, Vec3 vesselPosition, IReadOnlyList<PartBox> boxes)
    {
        if (HatchPoint(entry, partId, attitude, vesselPosition) is not { } hatch)
            return null;
        var origin = hatch.Position;
        var outward = hatch.Outward;
        var clearance = EvaMotion.RadiusMetres + AirlockClearanceMetres;
        for (var t = 0.0; t <= 4.0; t += 0.02)
        {
            var point = origin + outward * t;
            if (DistanceToBoxes(point, vesselPosition, boxes) >= clearance)
                return (point, outward);
        }
        return (origin + outward * 4.0, outward);
    }

    /// <summary>
    /// Plan 362 (harness too): the hatch of part <paramref name="partId"/> of <paramref name="entry"/> in the inertial frame (its point on the hull and the unit way out), for a vessel at
    /// <paramref name="vesselPosition"/> with <paramref name="attitude"/>. Null when the part's model has no hatch.
    /// </summary>
    public (Vec3 Position, Vec3 Outward)? HatchPoint(WorldVessel entry, string partId, Quat attitude, Vec3 vesselPosition)
    {
        if (_airlocksByPartName is not { Count: > 0 } airlocks || entry.AssemblyParts is not { Count: > 0 } parts)
            return null;
        var matches = parts.Where(p => p.PartInstanceId == partId).ToList();
        if (matches.Count == 0)
            return null;
        var part = matches[0];
        if (part.PartName is null || !airlocks.TryGetValue(part.PartName.Replace('.', '_'), out var hatch))
            return null;
        var com = CraftAssembly.ComputeCom(parts);
        var partPosition = CraftAssembly.AssemblyToBodyPosition(part.LocalPose.Position - com);
        var partRotation = CraftAssembly.AssemblyToBodyOrientation(part.LocalPose.Rotation);
        var inVessel = partPosition + partRotation.Rotate(new Vec3(hatch.Position.X, hatch.Position.Y, hatch.Position.Z));
        var outwardInVessel = partRotation.Rotate(new Vec3(hatch.Outward.X, hatch.Outward.Y, hatch.Outward.Z)).Normalized;
        return (vesselPosition + attitude.Rotate(inVessel), attitude.Rotate(outwardInVessel).Normalized);
    }

    /// <summary>The distance from a point to the nearest part box (0 inside one), <paramref name="boxes"/> being centre-relative to <paramref name="vesselPosition"/>.</summary>
    public static double DistanceToBoxes(Vec3 point, Vec3 vesselPosition, IReadOnlyList<PartBox> boxes)
    {
        var nearest = double.PositiveInfinity;
        foreach (var pb in boxes)
        {
            var box = pb.Box.Translated(vesselPosition);
            var d = point - box.Centre;
            var local = new[] { Vec3.Dot(d, box.AxisX), Vec3.Dot(d, box.AxisY), Vec3.Dot(d, box.AxisZ) };
            var half = new[] { box.HalfExtents.X, box.HalfExtents.Y, box.HalfExtents.Z };
            var outside = 0.0;
            for (var i = 0; i < 3; i++)
            {
                var over = System.Math.Abs(local[i]) - half[i];
                if (over > 0)
                    outside += over * over;
            }
            nearest = System.Math.Min(nearest, System.Math.Sqrt(outside));
        }
        return nearest;
    }

    /// <summary>An inertial attitude whose +Y is <paramref name="up"/> and +Z faces along <paramref name="facing"/> (projected).</summary>
    private static Quat FacingAttitude(Vec3 up, Vec3 facing)
    {
        var a = EvaMotion.AlignUp(Quat.Identity, up);
        var current = a.Rotate(Vec3.UnitZ);
        var want = (facing - up * Vec3.Dot(facing, up));
        if (want.SqrMagnitude < 1e-9)
            return a;
        want = want.Normalized;
        var angle = System.Math.Atan2(Vec3.Dot(Vec3.Cross(current, want), up), Vec3.Dot(current, want));
        return (Quat.FromAxisAngle(up, angle) * a).Normalized;
    }

    // ── The step ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The EVA input this step: the harness override, else the flight controls.</summary>
    private EvaInput CurrentEvaInput()
    {
        if (_evaInputOverride is { } o)
        {
            _evaInputOverride = o.Steps > 1 ? (o.Input, o.Steps - 1) : null;
            return o.Input;
        }
        var c = _controls;
        return new EvaInput(
            Forward: _evaOnGround || _evaSwimming ? c.PitchRate : c.TranslateForward,
            Turn: c.YawRate,
            Right: c.TranslateRight,
            Up: c.TranslateUp,
            Pitch: _evaOnGround ? 0 : c.PitchRate,
            Roll: c.RollRate);
    }

    /// <summary>
    /// Plan 440: the ground under the person. With a facility collision world attached the paving is what the world says it is (its runway, pad and
    /// building tops, preferred within the usual tolerance) and anything else is the drawn terrain; the levelled-plane paving assumption of a craft with
    /// no site report would hold a person at paving height over the grass beside the runway, so one who ran off its edge ran on in the air.
    /// With no world (headless, map) it stays that assumption.
    /// </summary>
    private IGroundProbe EvaContactProbe(BodyRecord body)
    {
        if (NearestProbe()?.World is not { } world)
            return ContactProbe(body);
        return new PreferredGroundProbe(new Periapsis.Sim.Collision.WorldGroundProbe(world), ContactProbe(body, allowPavingAssumption: false), SiteSurfaceBelowTerrainToleranceMetres);
    }

    /// <summary>
    /// Plan 071b §8–9: one step of the controlled person. On the ground (within the clearance of the
    /// surface under them and not rising), walk in the body-fixed frame; otherwise fly free in the
    /// inertial frame. A landing faster than <see cref="EvaMotion.CrashSpeedMetresPerSecond"/> kills them.
    /// </summary>
    private void StepEva(double deltaTime)
    {
        _evaPackDuty = null;
        // Plan 214: a person holding a ladder moves with it; a step that ended the hold carries on as a free one.
        if (EvaHeld && StepEvaHeld(deltaTime))
            return;
        if (!TryPrimaryPhys(out var phys, out var body) || IsCrashed)
        {
            AdvanceRailsWithGround(new HashSet<int> { PrimaryVesselIndex }, deltaTime, RailsMaxStep);
            return;
        }
        var entry = World.Vessels[PrimaryVesselIndex];
        var input = CurrentEvaInput();
        var tankIndex = entry.Inventory?.IndexOf(EvaPropellantName) ?? -1;
        var propellant = tankIndex >= 0 ? entry.Inventory!.Tanks[tankIndex].Amount : 0;

        var ut0 = phys.UniversalTime;
        var ut1 = ut0 + deltaTime;
        var theta0 = body.RotationAngleAt(ut0);
        var theta1 = body.RotationAngleAt(ut1);
        var posBf = BodyFixedFrame.FromInertial(phys.Position, theta0);
        var up = posBf.Normalized;
        var velBf = BodyFixedFrame.FromInertial(phys.Velocity - BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod), theta0);
        var attBf = (Quat.FromAxisAngle(Vec3.UnitZ, -theta0) * EffectiveAttitude).Normalized;

        var probeReach = 2.0 + EvaMotion.RadiusMetres + 0.3;
        // Plan 1492: the parts of a craft near them are ground too (a roof, a tank top); a craft that moves carries them (its velocity in the body-fixed frame at the hit).
        var terrainProbe = _evaGroundProbeOverride ?? EvaContactProbe(body);
        PartSurfaceProbe? partProbe;
        bool grounded;
        GroundHit hit;
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("eva.ground-probe"))
        {
            partProbe = EvaPartProbe(terrainProbe, body, posBf, theta0);
            grounded = (partProbe ?? terrainProbe).TryCast(posBf + up * 2.0, up * -1, probeReach, out hit);
        }
        var carryBf = partProbe is { PlatformIndex: >= 0 } ? partProbe.PlatformVelocity : Vec3.Zero;
        var velRel = velBf - carryBf; // the person's velocity relative to what they stand on
        var height = grounded ? Vec3.Dot(posBf - hit.Point, hit.Normal.Normalized) : double.MaxValue;
        // Plan 156: the jetpack lifts off the ground only when its upward push beats gravity. Treating any up input as
        // flight dropped a standing person into the free-flight step, which has no ground: on the home body the pack
        // (3.5 m/s^2 against 9.8) sank them through the pad deck and the terrain.
        var surfaceGravity = body.Mu / posBf.SqrMagnitude;
        // Plan 358: the jetpack is the RCS switch (R); with it off the pack gives no lift, thrust or turning.
        var jetpackOn = RcsEnabled && propellant > 0;
        // Plan 395: the up key (Shift) is the run key on the ground, as the original binds both to one key. Plan 438: with the pack on it also lifts (both at once).
        if (input.Up > 0)
            input = input with { Run = EvaRunRatio };
        var jetpackLift = input.Up > 0 && jetpackOn
            ? EvaMotion.JetpackThrustNewtons * System.Math.Min(input.Up, 1.0) / EvaMotion.MassKg(propellant)
            : 0.0;
        // Plan 411: over deep water the ground the probe finds is only the sea-level plane (no pier, deck or hull above it): that is water, not a floor.
        var overSea = body.EquatorialRadius is double seaRadius && seaRadius > 0 && ElevationSampler is { } seaSampler
                      && IsDeepWaterBelow(body, seaSampler, posBf, seaRadius)
                      && (!grounded || hit.Point.Magnitude <= seaRadius + EvaSeaPlaneToleranceMetres);
        var onGround = grounded && !overSea && height <= EvaMotion.RadiusMetres + 0.05 && jetpackLift <= surfaceGravity
                       && Vec3.Dot(velRel, hit.Normal.Normalized) <= (_evaJumping ? 0.0 : 0.5);
        LastEvaClearanceMetres = grounded ? height : null;

        // Plan 358: a jump is a fresh press of the jump key while standing: the speed along up is added and the step runs as a free one (the ground step holds the person at their
        // clearance, so it cannot lift them). Holding the key does not bounce them on landing.
        var jumpPressed = input.Jump > 0 && !_evaJumpHeld;
        _evaJumpHeld = input.Jump > 0;
        var jumpSpeed = 0.0;
        if (onGround && jumpPressed)
        {
            jumpSpeed = EvaMotion.JumpSpeedMetresPerSecond(EvaMotion.MassKg(propellant));
            onGround = false;
            _evaJumping = true;
        }
        else if (!onGround && jumpPressed && !_evaJumping && !_evaRagdoll.Limp && !jetpackOn && surfaceGravity > 0.1 && partProbe is not null && partProbe.IsTouchingPart())
        {
            // Plan 1492: wedged between parts (a gap too narrow to stand in, so no ground): the jump key climbs out.
            jumpSpeed = EvaMotion.JumpSpeedMetresPerSecond(EvaMotion.MassKg(propellant));
            _evaJumping = true;
        }

        // Plan 411: a person over deep water, at the surface and not being lifted by the pack, floats and swims.
        var swimming = overSea && !onGround && jetpackLift <= surfaceGravity && posBf.Magnitude <= body.EquatorialRadius!.Value + EvaSwimEnterHeightMetres;
        _evaSwimming = swimming;

        // Plan 196: the chute's phase moves on (armed -> semi -> full, cut on the ground or in the sea) before the step flies it.
        var chuteState = StepEvaChute(entry, phys, body, velBf.Magnitude, deltaTime);
        EnforceHelmet(body, phys.Position.Magnitude);

        Vec3 position, velocity;
        Quat attitude;
        Vec3 moveBf = velBf;
        var packFired = EvaInput.None;
        var freeStep = false;
        // Plan 442: a landing hard enough (below the fatal speed, checked in the ground branch) throws them; the sea takes the limp state away.
        var settings = EvaRagdollSettings;
        if (swimming)
            _evaRagdoll = EvaRagdoll.State.Standing;
        else if (onGround && !_evaOnGround && !_evaRagdoll.Limp)
            EvaStruck(-Vec3.Dot(velRel, hit.Normal.Normalized), velBf, posBf, attBf.Rotate(Vec3.UnitZ), settings.StumbleSpeed * EvaLandingStumbleFactor);
        if (_evaRagdoll.Limp)
        {
            // No input is read: gravity, the ground and the spin move them until they have lain still long enough to stand up.
            var gravityLimp = up * -(body.Mu / posBf.SqrMagnitude);
            var limp = EvaRagdoll.Advance(_evaRagdoll, posBf, velBf, attBf, gravityLimp, grounded ? hit.Point : null, grounded ? hit.Normal : null, deltaTime, settings);
            _evaRagdoll = limp.State;
            position = BodyFixedFrame.ToInertial(limp.Position, theta1);
            velocity = BodyFixedFrame.ToInertial(limp.Velocity, theta1) + BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
            attitude = (Quat.FromAxisAngle(Vec3.UnitZ, theta1) * limp.Attitude).Normalized;
            moveBf = limp.Velocity;
            _evaOnGround = false;
            _evaJumping = false;
            IsLanded = limp.Touching;
        }
        else if (swimming)
        {
            var sw = EvaMotion.StepSwim(posBf, attBf, body.EquatorialRadius!.Value, input, deltaTime);
            position = BodyFixedFrame.ToInertial(sw.Position, theta1);
            velocity = BodyFixedFrame.ToInertial(sw.Velocity, theta1) + BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
            attitude = (Quat.FromAxisAngle(Vec3.UnitZ, theta1) * sw.Attitude).Normalized;
            moveBf = sw.Velocity;
            _evaOnGround = false;
            _evaJumping = false;
            IsLanded = false;
        }
        else if (onGround)
        {
            if (!_evaOnGround)
            {
                var closing = -Vec3.Dot(velRel, hit.Normal.Normalized);
                if (closing > EvaMotion.CrashSpeedMetresPerSecond)
                {
                    _lastImpact = (UniversalTime, closing, Array.Empty<ImpactDestroyedEntry>(), "landed too hard");
                    IsCrashed = true;
                    IsLanded = false;
                    _evaOnGround = false;
                    AdvanceRailsWithGround(new HashSet<int> { PrimaryVesselIndex }, deltaTime, RailsMaxStep);
                    return;
                }
            }
            var gravity = up * -(body.Mu / posBf.SqrMagnitude);
            // Plan 2304: the walk keys are relative to the camera (the head's heading, body-fixed here); the person turns to the walk, and the turn is the one the animation reads.
            var cameraBf = EvaCameraForward is { } cameraInertial ? BodyFixedFrame.FromInertial(cameraInertial, theta0) : (Vec3?)null;
            input = EvaMotion.WalkAlongCamera(input, attBf, hit.Normal, cameraBf);
            var g = EvaMotion.StepGround(posBf, velRel, attBf, hit.Point, hit.Normal, gravity, input, deltaTime);
            // Plan 1492: a craft that moves carries what stands on it (its part is where the ground was, one step later).
            var carried = g.Position + carryBf * deltaTime;
            position = BodyFixedFrame.ToInertial(carried, theta1);
            velocity = BodyFixedFrame.ToInertial(g.Velocity + carryBf, theta1) + BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
            attitude = (Quat.FromAxisAngle(Vec3.UnitZ, theta1) * g.Attitude).Normalized;
            moveBf = g.Velocity;
            _evaOnGround = true;
            _evaJumping = false;
            IsLanded = true;
        }
        else
        {
            var density = 0.0;
            if (_atmospheresByBodyId is { } atmospheres && atmospheres.TryGetValue(body.Id, out var atm))
                density = atm.SampleAltitude(atm.Altitude(phys.Position.Magnitude)).Density;
            var air = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod);
            var canopy = EvaCanopyForce(chuteState, EffectiveAttitude, body, phys.Position.Magnitude, density);
            // Plan 358: with the jetpack off nothing is fired and nothing turns them (an open canopy still steers); a jump's speed is added along the radial up.
            var freeInput = jetpackOn ? input : chuteState.IsOpen ? input with { Forward = 0, Right = 0, Up = 0 } : EvaInput.None;
            // Plan 575: a tap is a small push, a hold ramps up (the jetpack's own thrust only; an open canopy steers as it did).
            if (jetpackOn)
                freeInput = _evaRamp.Apply(freeInput, deltaTime);
            freeStep = true;
            var startVelocity = jumpSpeed > 0? phys.Velocity + phys.Position.Normalized * jumpSpeed : phys.Velocity;
            var f = EvaMotion.StepFree(phys.Position, startVelocity, EffectiveAttitude, propellant, body.Mu, freeInput, deltaTime, density, air, canopy);
            packFired = jetpackOn && f.PropellantUsedUnits > 0 ? freeInput : EvaInput.None;
            position = f.Position;
            velocity = f.Velocity;
            attitude = f.Attitude;
            if (tankIndex >= 0 && f.PropellantUsedUnits > 0)
            {
                var tanks = entry.Inventory!.Tanks.ToArray();
                tanks[tankIndex] = tanks[tankIndex] with { Amount = f.PropellantUnits };
                World.ReplaceInventory(PrimaryVesselIndex, entry.Inventory.WithTanks(tanks));
                propellant = f.PropellantUnits;
            }
            _evaOnGround = false;
            IsLanded = false;
        }

        if (!freeStep)
            _evaRamp = default;
        _evaPackDuty = PackDuty(packFired);
        var mass = EvaMotion.MassKg(propellant);
        var next = new PhysicsState(body.Id, position, velocity, ut1, mass);
        var state = new AttitudeState(attitude, Vec3.Zero);
        _flight = FlightSession.FromPhysics(next, _flight?.Policy, entry.Vessel.Name).WithAttitude(state);
        _attitude = state;
        _controls = _controls with { Attitude = attitude };

        // Plan 348: the person's own frame at the end of the step (facing +Z, up +Y; the right hand is facing x up, the frame being right-handed).
        var upBf = (BodyFixedFrame.FromInertial(position, body.RotationAngleAt(ut1))).Normalized;
        var facingBf = (Quat.FromAxisAngle(Vec3.UnitZ, -body.RotationAngleAt(ut1)) * attitude).Rotate(Vec3.UnitZ);
        facingBf = (facingBf - upBf * Vec3.Dot(facingBf, upBf)).Normalized;
        var rightBf = Vec3.Cross(facingBf, upBf);
        _crewMotion = new CrewMotion(
            OnGround: _evaOnGround, OnLadder: false, ClimbSpeed: 0, InWater: swimming, Chute: chuteState.Phase,
            ForwardSpeed: Vec3.Dot(moveBf, facingBf), RightSpeed: Vec3.Dot(moveBf, rightBf), UpSpeed: Vec3.Dot(moveBf, upBf),
            TurnInput: System.Math.Clamp(input.Turn, -1.0, 1.0),
            JetpackThrust: !_evaOnGround && jetpackOn && (input.Forward != 0 || input.Right != 0 || input.Up != 0),
            Jumping: _evaJumping && !_evaOnGround,
            JetpackOn: RcsEnabled,
            Limp: _evaRagdoll.Limp);

        var skip = MaintainNearbyPhysics(deltaTime);
        skip.Add(PrimaryVesselIndex);
        AdvanceRailsWithGround(skip, deltaTime, RailsMaxStep);
        CommitFlightToWorld();
    }

    // ── The person's own menu (plan 358) ──────────────────────────────────────────────────────

    /// <summary>Propellant the controlled person carries, units.</summary>
    public double EvaPropellantUnits
    {
        get
        {
            var inventory = PrimaryKind == VesselKind.Eva && PrimaryVesselIndex < World.Vessels.Count ? World.Vessels[PrimaryVesselIndex].Inventory : null;
            var tank = inventory?.IndexOf(EvaPropellantName) ?? -1;
            return tank >= 0 ? inventory!.Tanks[tank].Amount : 0.0;
        }
    }

    /// <summary>Plan 358: switches the controlled person's jetpack (the RCS switch). Turning it on needs propellant. Returns null, or why not.</summary>
    public string? ToggleEvaJetpack()
    {
        if (PrimaryKind != VesselKind.Eva)
            return ActionText.NotOutside;
        if (!RcsEnabled && !EvaHasItem(EvaJetpackItem))
            return ActionText.NoJetpack;
        if (!RcsEnabled && EvaPropellantUnits <= 0)
            return Txt.Get("#PERI_eva_no_propellant");
        RcsEnabled = !RcsEnabled;
        return null;
    }

    /// <summary>The actions of the controlled person's right-click menu: flag, helmet, parachute. Jetpack and lamp are keys only (plan 2176). Each carries why it cannot be used now. Board and the ladder are keys and prompts, not entries (plan 2167).</summary>
    private void AddEvaActions(List<PartAction> actions)
    {
        var plantWhy = EvaHeld ? Txt.Get("#PERI_eva_let_go_first") : !_evaOnGround ? Txt.Get("#PERI_eva_ground_only") : null;
        actions.Add(new PartAction(ActionEvaPlantFlag, Txt.Get("#PERI_eva_plant_flag"), plantWhy is null, plantWhy));
        var helmetWhy = EvaHelmetOn ? WhyCannotRemoveHelmet() : null;
        actions.Add(new PartAction(ActionEvaHelmet, Txt.Get(EvaHelmetOn ? "#PERI_eva_helmet_off" : "#PERI_eva_helmet_on"), helmetWhy is null, helmetWhy));
        var chuteOpen = EvaChuteState is { } s && (s.IsOpen || s.Phase == ParachutePhase.Armed);
        var chuteWhy = !chuteOpen && !EvaHasItem(EvaChuteItem) ? ActionText.NoChute : null;
        actions.Add(new PartAction(ActionEvaChute, Txt.Get(chuteOpen ? "#PERI_act_cut_chute" : "#PERI_eva_open_chute"), chuteWhy is null, chuteWhy));
    }

    // ── Boarding and flags ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Plan 071b §11: the controlled person climbs into the nearest part with a free seat on another
    /// craft, within <see cref="BoardingDistanceMetres"/> of its surface and slower relative to it than
    /// <see cref="BoardingMaxRelativeSpeedMetresPerSecond"/>. Their vessel is removed and control moves
    /// to the boarded craft. Returns null, or why not.
    /// </summary>
    public string? Board() => BoardInto(null, null);

    /// <summary>
    /// Plan 323: boards <paramref name="partId"/> of vessel <paramref name="vesselIndex"/> (the part window's Board button), under the same rules as <see cref="Board()"/>
    /// (a free seat, within <see cref="BoardingDistanceMetres"/>, slow enough). Returns null, or why not.
    /// </summary>
    public string? BoardPart(int vesselIndex, string partId) => BoardInto(vesselIndex, partId);

    /// <summary>
    /// Plan 323: null when the controlled person could board something right now (the nearest free seat in reach, slow enough: what the board key would do), else why not.
    /// Reads only; the flight screen shows its "Board" prompt while this is null.
    /// </summary>
    public string? WhyCannotBoard() => PrimaryKind != VesselKind.Eva ? ActionText.NotOutside : _evaRagdoll.Limp ? Txt.Get("#PERI_eva_knocked_out") : FindBoardTarget(null, null, out _, out var refused) ? null : refused;

    /// <summary>
    /// Plan 1561: the pole of a planted flag, half width and height above its foot, m. The install's flag prefab has one enabled collider, <c>flagpolecollider</c>, a capsule of radius 0.1 m and
    /// height 1.0 m (the cloth's box collider is disabled); the box here is that capsule's bounds. It was 0.05 m wide and 2.4 m tall (plan 388), taller than the pole drawn now.
    /// </summary>
    public const double FlagPoleHalfWidthMetres = 0.1, FlagPoleHeightMetres = 1.0;

    /// <summary>
    /// Plan 388: the collision boxes of <paramref name="parts"/> at <paramref name="attitude"/> (body frame, relative to the centre of mass): the parts' drag-cube boxes, and for a planted flag
    /// (a single <see cref="FlagPartName"/> part, which has no model extents) a pole box on its foot, along the vessel's up (+Y of its attitude). It was a 1 m sphere.
    /// </summary>
    private IReadOnlyList<PartBox> CollisionBoxesOf(IReadOnlyList<CraftAssemblyPart>? parts, Quat attitude)
    {
        if (parts is { Count: 1 } && string.Equals(parts[0].PartName, FlagPartName, StringComparison.Ordinal))
        {
            Vec3 Up(double h) => attitude.Rotate(new Vec3(0, h, 0));
            var id = parts[0].PartInstanceId;
            return new[]
            {
                new PartBox(id, new OrientedBox(Up(FlagPoleHeightMetres * 0.5), attitude.Rotate(Vec3.UnitX), attitude.Rotate(Vec3.UnitY), attitude.Rotate(Vec3.UnitZ),
                    new Vec3(FlagPoleHalfWidthMetres, FlagPoleHeightMetres * 0.5, FlagPoleHalfWidthMetres))),
            };
        }
        if (parts is null)
            return VesselCollisionShape.PartBoxes(parts, _partExtentsByPartName, attitude, CompoundPartIds(parts));

        // Plan 1538: the boxes of one part list at one attitude are the same wherever they are asked for in a step (the primary's, once for every piece in reach of it);
        // a few are kept, the lists are never edited. A new attitude or a new part list builds a new one.
        // Plan 2307: least recently used replacement. The primary's boxes are asked for by every piece in reach of it; first-in replacement evicted them
        // after every fourth piece and rebuilt the primary's 600 boxes each time.
        var clock = ++_collisionBoxMemoClock;
        for (var i = 0; i < _collisionBoxMemo.Length; i++)
        {
            var kept = _collisionBoxMemo[i];
            if (kept is not null && ReferenceEquals(kept.Parts, parts) && SameBits(kept.Attitude, attitude))
            {
                _collisionBoxMemoUsed[i] = clock;
                return kept.Boxes;
            }
        }
        var built = VesselCollisionShape.PartBoxes(parts, _partExtentsByPartName, attitude, CompoundPartIds(parts));
        var slot = 0;
        for (var i = 1; i < _collisionBoxMemo.Length; i++)
            if (_collisionBoxMemoUsed[i] < _collisionBoxMemoUsed[slot])
                slot = i;
        _collisionBoxMemo[slot] = new CollisionBoxesMemo(parts, attitude, built);
        _collisionBoxMemoUsed[slot] = clock;
        return built;
    }

    private sealed record CollisionBoxesMemo(IReadOnlyList<CraftAssemblyPart> Parts, Quat Attitude, IReadOnlyList<PartBox> Boxes);

    private readonly CollisionBoxesMemo?[] _collisionBoxMemo = new CollisionBoxesMemo?[4];
    private readonly long[] _collisionBoxMemoUsed = new long[4];
    private long _collisionBoxMemoClock;

    private static bool SameBits(Quat a, Quat b) =>
        BitConverter.DoubleToInt64Bits(a.X) == BitConverter.DoubleToInt64Bits(b.X)
        && BitConverter.DoubleToInt64Bits(a.Y) == BitConverter.DoubleToInt64Bits(b.Y)
        && BitConverter.DoubleToInt64Bits(a.Z) == BitConverter.DoubleToInt64Bits(b.Z)
        && BitConverter.DoubleToInt64Bits(a.W) == BitConverter.DoubleToInt64Bits(b.W);

    /// <summary>Plan 323: null when the controlled person could board this part now, else why not (the part window's Board button).</summary>
    public string? WhyCannotBoardPart(int vesselIndex, string partId) =>
        PrimaryKind != VesselKind.Eva ? ActionText.NotOutside : _evaRagdoll.Limp ? Txt.Get("#PERI_eva_knocked_out") : FindBoardTarget(vesselIndex, partId, out _, out var refused) ? null : refused;

    /// <summary>
    /// Plan 323 (harness): the part boxes the sim collides vessel <paramref name="vesselIndex"/> by, centre-relative to its centre of mass in the world-aligned frame at the
    /// vessel's attitude. Empty for a vessel with no parts or no extents.
    /// </summary>
    public IReadOnlyList<PartBox> PartBoxesOf(int vesselIndex)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return Array.Empty<PartBox>();
        var entry = World.Vessels[vesselIndex];
        return CollisionBoxesOf(entry.AssemblyParts, entry.Attitude ?? Quat.Identity);
    }

    /// <summary>
    /// Plan 362: the controlled vessel's part boxes at its attitude now (<see cref="EffectiveAttitude"/>). <see cref="PartBoxesOf"/> reads the world record's attitude, which for the
    /// controlled vessel is only written when control leaves it.
    /// </summary>
    public IReadOnlyList<PartBox> PartBoxesOfControlled()
    {
        var entry = World.Vessels[PrimaryVesselIndex];
        return VesselCollisionShape.PartBoxes(entry.AssemblyParts, _partExtentsByPartName, EffectiveAttitude, CompoundPartIds(entry.AssemblyParts));
    }

    /// <summary>Plan 464: one part of a craft that has crew seats, with its collision sphere (assembly frame, relative to the craft's centre of mass).</summary>
    private readonly record struct BoardSeat(string PartId, int Capacity, CollisionSphere Sphere);

    /// <summary>Plan 464: the seat parts of one craft, in assembly order. Built once per parts list (the list is replaced, never edited, when a craft changes).</summary>
    private sealed class BoardSeats
    {
        public int PartCount;
        public BoardSeat[] Seats = Array.Empty<BoardSeat>();
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CraftAssemblyPart>, BoardSeats> _boardSeatsCache = new();

    /// <summary>
    /// Plan 464: the seat parts of <paramref name="parts"/> with their spheres. The reference path (<paramref name="cached"/> false) re-derives every sphere and looks each part's
    /// sphere up by a linear search, as the boarding scan did before; the cached path derives once per parts list and keeps only the parts with a seat.
    /// </summary>
    private BoardSeat[] SeatsOf(IReadOnlyList<CraftAssemblyPart> parts, bool cached)
    {
        if (cached && _boardSeatsCache.TryGetValue(parts, out var hit) && hit.PartCount == parts.Count)
            return hit.Seats;
        var (spheres, _) = VesselCollisionShape.Derive(parts, partExtentsByPartName: _partExtentsByPartName);
        var com = CraftAssembly.ComputeCom(parts);
        Dictionary<string, CollisionSphere>? byId = null;
        if (cached)
        {
            byId = new Dictionary<string, CollisionSphere>(spheres.Count, StringComparer.Ordinal);
            foreach (var sp in spheres)
                if (sp.PartInstanceId is { } sid)
                    byId.TryAdd(sid, sp);
        }
        var seats = new List<BoardSeat>();
        foreach (var part in parts)
        {
            var capacity = CrewCapacityOf(part.PartName);
            if (capacity <= 0)
                continue;
            var partId = part.PartInstanceId;
            // The part's own collision sphere; a part without one (no extents) is a 1 m sphere at its origin. [H]
            var sphere = cached
                ? (byId!.TryGetValue(partId, out var found) ? found : default)
                : spheres.FirstOrDefault(c => c.PartInstanceId == partId);
            if (sphere.RadiusMetres <= 0)
                sphere = new CollisionSphere(part.LocalPose.Position - com, 1.0, partId);
            seats.Add(new BoardSeat(partId, capacity, sphere));
        }
        var result = seats.ToArray();
        if (cached)
        {
            _boardSeatsCache.Remove(parts);
            _boardSeatsCache.Add(parts, new BoardSeats { PartCount = parts.Count, Seats = result });
        }
        return result;
    }

    /// <summary>Plan 464 (equivalence test): <see cref="WhyCannotBoardPart"/> by the unoptimised scan, which re-derives every craft's spheres on each call.</summary>
    public string? WhyCannotBoardPartReference(int vesselIndex, string partId) =>
        PrimaryKind != VesselKind.Eva ? ActionText.NotOutside : _evaRagdoll.Limp ? Txt.Get("#PERI_eva_knocked_out") : FindBoardTarget(vesselIndex, partId, out _, out var refused, cached: false) ? null : refused;

    /// <summary>Plan 464 (equivalence test): <see cref="WhyCannotBoard"/> by the unoptimised scan.</summary>
    public string? WhyCannotBoardReference() =>
        PrimaryKind != VesselKind.Eva ? ActionText.NotOutside : _evaRagdoll.Limp ? Txt.Get("#PERI_eva_knocked_out") : FindBoardTarget(null, null, out _, out var refused, cached: false) ? null : refused;

    private bool FindBoardTarget(int? onlyVessel, string? onlyPart, out (int Vessel, string Part, double Distance) target, out string refused, bool cached = true)
    {
        target = default;
        refused = Txt.Get("#PERI_eva_no_seat_in_reach");
        if (!TryPrimaryPhys(out var phys, out var body))
        {
            refused = "no primary";
            return false;
        }
        (int Vessel, string Part, double Distance)? best = null;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            if (i == PrimaryVesselIndex || (onlyVessel is int only && i != only))
                continue;
            var v = World.Vessels[i];
            if (v.Kind != VesselKind.Craft || v.AssemblyParts is not { Count: > 0 } parts || PositionOf(i, body) is not { } state)
                continue;
            if ((state.Position - phys.Position).Magnitude > 200)
                continue;
            var attitude = v.Attitude ?? Quat.Identity;
            foreach (var seat in SeatsOf(parts, cached))
            {
                var partId = seat.PartId;
                if (onlyPart is not null && !string.Equals(partId, onlyPart, StringComparison.Ordinal))
                    continue;
                var sphere = seat.Sphere;
                var capacity = seat.Capacity;
                var aboard = v.Crew is { } crew && crew.TryGetValue(partId, out var names) ? names.Count : 0;
                if (capacity <= aboard)
                    continue;
                // Assembly frame → body frame → inertial, as in GoEva.
                var centre = state.Position + attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(sphere.CentreBodyMetres));
                var gap = (centre - phys.Position).Magnitude - sphere.RadiusMetres - EvaMotion.RadiusMetres;
                if (gap > BoardingDistanceMetres)
                    continue;
                if ((phys.Velocity - state.Velocity).Magnitude > BoardingMaxRelativeSpeedMetresPerSecond)
                {
                    refused = ActionText.TooFastRelative;
                    continue;
                }
                // Plan 511 (owner): carrying a result the craft already holds no longer stops boarding; MoveBoardingData discards the duplicates.
                if (best is null || gap < best.Value.Distance)
                    best = (i, partId, gap);
            }
        }
        if (best is not { } found)
            return false;
        target = found;
        return true;
    }

    private string? BoardInto(int? onlyVessel, string? onlyPart)
    {
        if (PrimaryKind != VesselKind.Eva)
            return ActionText.NotOutside;
        var self = World.Vessels[PrimaryVesselIndex];
        var name = self.Crew?.Values.SelectMany(n => n).FirstOrDefault();
        if (name is null)
            return Txt.Get("#PERI_eva_nobody_to_board");
        if (!FindBoardTarget(onlyVessel, onlyPart, out var b, out var refused))
            return refused;

        var target = World.Vessels[b.Vessel];
        var seated = target.Crew is { } existing
            ? existing.ToDictionary(kv => kv.Key, kv => kv.Value)
            : new Dictionary<string, IReadOnlyList<string>>();
        seated[b.Part] = (seated.TryGetValue(b.Part, out var already) ? already : Array.Empty<string>()).Append(name).ToList();
        World.SetCrew(b.Vessel, seated);
        // Plan 447: what the person carries goes home to the roster.
        KeepPersonInventory(PrimaryVesselIndex, name);
        KeepPersonExternalState(PrimaryVesselIndex, name); // plan 2119
        World.SetCrew(PrimaryVesselIndex, null);
        World.Roster.SetStatus(name, CrewStatus.Assigned);
        // Plan 405: what the person carries goes into the craft they board.
        MoveBoardingData(PrimaryVesselIndex, b.Vessel, b.Part);

        var switched = SwitchControlTo(b.Vessel);
        if (switched is not null)
            return switched;
        // The person's vessel is now the one control just left.
        for (var i = 1; i < World.Vessels.Count; i++)
        {
            if (World.Vessels[i].Kind == VesselKind.Eva && World.Vessels[i].Crew is null
                && World.Vessels[i].AssemblyParts?.FirstOrDefault().PartName == EvaPartName)
            {
                RemoveVesselAt(i);
                break;
            }
        }
        if (FindBody(World, World.Vessels[System.Math.Min(PrimaryVesselIndex, World.Vessels.Count - 1)].Vessel.DominantBodyId).Name is { Length: > 0 } boardBody)
            RecordCrewEvent(name, FlightEvents.BoardVessel, boardBody);
        LastCrewEvent = (UniversalTime, Txt.Get("#PERI_eva_boarded", name));
        return null;
    }

    /// <summary>
    /// Plan 071b §12: plant a flag called <paramref name="flagName"/> where the controlled person stands:
    /// a one-part vessel held on the ground, never controllable. Ground only. Returns null, or why not. Plan 350: the flag draws <paramref name="flagUrl"/>, else the agency flag
    /// (<see cref="AgencyFlag"/>), and carries <paramref name="plaqueText"/> (the original's <c>FlagSite</c> plaque).
    /// </summary>
    public string? PlantFlag(string flagName, string? flagUrl = null, string? plaqueText = null)
    {
        if (PrimaryKind != VesselKind.Eva || !_evaOnGround)
            return Txt.Get("#PERI_eva_standing_outside");
        // Plan 417: planting a flag is a level of the astronaut complex.
        if (FlagFacilityRefusal() is { } facilityRefusal)
            return facilityRefusal;
        if (!TryPrimaryPhys(out var phys, out var body))
            return "no primary";
        // Plan 627: a blank name is not a name: the default stands in.
        flagName = FlagNameOrDefault(flagName);
        if (plaqueText is { Length: > MaxPlaqueLength })
            plaqueText = plaqueText[..MaxPlaqueLength];
        var planter = World.Vessels[PrimaryVesselIndex].Crew?.Values.SelectMany(n => n).FirstOrDefault();
        var theta = body.RotationAngleAt(phys.UniversalTime);
        var attitude = EffectiveAttitude;
        // On the ground (the person's centre is their radius above it), one step in front of them.
        var up = phys.Position.Normalized;
        var facing = attitude.Rotate(Vec3.UnitZ);
        facing = (facing - up * Vec3.Dot(facing, up)).Normalized;
        var position = phys.Position + facing * 1.0 - up * EvaMotion.RadiusMetres;
        var partId = FlagPartName + "_" + World.Vessels.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var flagPhys = new PhysicsState(body.Id, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod),
            phys.UniversalTime, FlagMassKg);
        World.AddVessel(new WorldVessel(
            RailsFromPhysics(flagPhys, body, flagName),
            Inventory: new ResourceInventory(FlagMassKg),
            PartNames: new[] { FlagPartName },
            Sit: "LANDED",
            AssemblyParts: new[] { new CraftAssemblyPart(partId, FlagPartName, new Pose(Vec3.Zero, Quat.Identity), FlagMassKg, Flag: string.IsNullOrWhiteSpace(flagUrl) ? AgencyFlag : flagUrl!.Trim()) },
            Attitude: FacingAttitude(up, facing),
            OnRails: true,
            Kind: VesselKind.Flag,
            FlagPlanter: planter,
            PlaqueText: string.IsNullOrWhiteSpace(plaqueText) ? null : plaqueText!.Trim()));
        World.SetLandedBodyFixed(World.Vessels.Count - 1, BodyFixedFrame.FromInertial(position, theta));
        if (body.Name is { Length: > 0 } flagBody)
        {
            CreditFlag(PrimaryVesselIndex, flagBody);
            ContractsFlagPlanted(flagBody);
        }
        LastCrewEvent = (UniversalTime, $"flag '{flagName}' planted");
        _flagPlantedUt = UniversalTime;
        _flagPlantedVessel = World.Vessels.Count - 1;
        return null;
    }
}
