// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// What a person outside is doing, as far as drawing them needs (plan 348): the state the session reads off its own step. Speeds are metres per second in the person's frame
/// (forward along the facing, right of the person, up), relative to the ground they stand on or the craft they hold.
/// </summary>
/// <param name="OnGround">Standing or walking on the surface.</param>
/// <param name="OnLadder">Holding a ladder.</param>
/// <param name="ClimbSpeed">Along the ladder, positive up.</param>
/// <param name="InWater">In the sea (the person's vessel is floating).</param>
/// <param name="Chute">The person's parachute phase (stowed when they have none open).</param>
/// <param name="ForwardSpeed">Along the facing.</param>
/// <param name="RightSpeed">To the person's right.</param>
/// <param name="UpSpeed">Along the person's up.</param>
/// <param name="TurnInput">The turn key, -1 (left) to 1 (right).</param>
/// <param name="JetpackThrust">A jetpack key is held with fuel left.</param>
/// <param name="PlantingFlag">A flag was planted within the length of the plant clip (<see cref="CrewClipTable.FlagPlantSeconds"/>).</param>
/// <param name="Jumping">In the air after a jump (plan 358): from leaving the ground by the jump key until touching it again.</param>
/// <param name="JetpackOn">The person's jetpack is switched on (plan 358), thrusting or not.</param>
/// <param name="Limp">Plan 442: thrown by a hard hit and tumbling with no control: the weightless pose, whatever else they are doing.</param>
public readonly record struct CrewMotion(
    bool OnGround = true,
    bool OnLadder = false,
    double ClimbSpeed = 0,
    bool InWater = false,
    ParachutePhase Chute = ParachutePhase.Stowed,
    double ForwardSpeed = 0,
    double RightSpeed = 0,
    double UpSpeed = 0,
    double TurnInput = 0,
    bool JetpackThrust = false,
    bool PlantingFlag = false,
    bool Jumping = false,
    bool JetpackOn = false,
    bool HelmetOn = true,
    (double R, double G, double B)? Lamp = null,
    bool Limp = false)
{
    /// <summary>A person standing still.</summary>
    public static CrewMotion Standing => new(OnGround: true);

    /// <summary>Speed along the ground, m/s.</summary>
    public double GroundSpeed => System.Math.Sqrt(ForwardSpeed * ForwardSpeed + RightSpeed * RightSpeed);

    /// <summary>True when a canopy is open (opening, half open or full) and the person is in the air.</summary>
    public bool ChuteOpen => !OnGround && Chute is ParachutePhase.SemiDeploying or ParachutePhase.SemiDeployed or ParachutePhase.Deploying or ParachutePhase.Deployed;
}

/// <summary>What the figure's animator is asked to play this frame.</summary>
/// <param name="Clip">The clip name (one of the figure's 86 legacy clips, docs/30 section 6.2).</param>
/// <param name="Loop">Cycle it, or play it once and hold the last pose.</param>
/// <param name="Speed">Playback rate (1 = the authored rate).</param>
/// <param name="FadeSeconds">The crossfade from the clip playing now when this one starts.</param>
/// <param name="Restart">Start the clip over even when it is already the one playing.</param>
public readonly record struct CrewClipRequest(string Clip, bool Loop, double Speed, double FadeSeconds, bool Restart = false);

/// <summary>
/// The table behind <see cref="CrewAnimationController"/> (plan 348): which of the figure's clips plays in which state, the playback rates, the crossfade times and the thresholds.
/// <b>All of it is <c>[H]</c></b> (docs/30 open question 5): the install holds the clips and nothing that says when each plays. Names are from the clip names (docs/30 section 6.2) and
/// public knowledge of how the original's crew looks and moves, and the speeds are measured from the clips themselves: the planted foot's slide against the body in the clip's stance phase
/// (<c>wkC_forward</c> 0.64 m/s, <c>wkC_run</c> 1.62 m/s, <c>CrewFigure348Tests.Locomotion_clips_walk_at_the_speeds_the_table_plays_them_at</c>), because the clips carry no root motion. The person's own speed is the sim's 2 m/s walk
/// (<see cref="Periapsis.Sim.Physics.EvaMotion.WalkSpeedMetresPerSecond"/>), which is the run clip at 1.2 times its rate.
/// </summary>
public static class CrewClipTable
{
    public const string Idle = "idle";
    public const string Walk = "wkC_forward";
    public const string Run = "wkC_run";
    public const string WalkBackwards = "wkC_backwards";
    public const string SideRight = "wkC_sideRight";
    public const string SideLeft = "wkC_sideLeft";
    public const string TurnLeft = "leftTurn";
    public const string TurnRight = "rightTurn";
    public const string LadderGrab = "ladder_grab";
    public const string LadderIdle = "ladder_idle";
    public const string LadderUp = "ladder_up";
    public const string LadderDown = "ladder_down";
    public const string SwimIdle = "swim_idle";
    public const string SwimForward = "swim_forward";
    public const string Float = "suspended";
    public const string FloatJetpack = "jp_suspended";
    public const string ChuteOpening = "chute_accelerate";
    public const string ChuteIdle = "chute_idle";
    public const string ChuteLeft = "chute_leftTurn";
    public const string ChuteRight = "chute_rightTurn";
    public const string FlagPlant = "flag_plant";

    /// <summary>
    /// Plan 2303: the stand-up from lying on the back (the install's <c>stUp_back</c>, male 2.4583 s, female 2.125 s; docs/30 section 6.2). Played once when a limp person
    /// comes to rest and stands, holding its last pose until it ends. <c>stUp_front</c> (the same length, face down) is the other: the ragdoll's lie is not in
    /// <see cref="CrewMotion"/>, so the back clip is the one used (<b>[H]</b>, plan 2303 Outcome).
    /// </summary>
    public const string GetUpBack = "stUp_back";

    /// <summary>The face-down stand-up (install <c>stUp_front</c>); not played yet, see <see cref="GetUpBack"/>.</summary>
    public const string GetUpFront = "stUp_front";

    public const string JumpStillStart = "jumpStill_start";
    public const string JumpStillEnd = "jumpStill_end";
    public const string JumpForwardStart = "jump_forward_start";
    public const string JumpForwardEnd = "jump_forward_end";
    public const string OpenJetpack = "openJetpack";
    public const string CloseJetpack = "closeJetpack";

    /// <summary>The prefix of the jetpack variant of a clip (plan 358): with the jetpack on, <c>jp_idle</c> is the idle, <c>jp_wkC_forward</c> the walk, <c>jp_jumpStill_start</c> the jump, and so on.</summary>
    public const string JetpackPrefix = "jp_";

    /// <summary>Idle variants played in turn after a long stand (the clip names differ by sex for one of them, so both spellings are listed; a missing clip is skipped).</summary>
    public static readonly string[] IdleFidgets = { "idle_a", "idle_b", "idle_c", "idle_d", "idle_f", "idle_e", "idle_g", "idle_i" };

    /// <summary>Ground speed the walk clip's feet slide at, m/s (measured).</summary>
    public const double WalkClipSpeed = 0.64;

    /// <summary>Ground speed the run clip's feet slide at, m/s (measured).</summary>
    public const double RunClipSpeed = 1.62;

    /// <summary>Below this a person is standing, m/s.</summary>
    public const double StandingSpeed = 0.15;

    /// <summary>From this ground speed the run clip replaces the walk clip, m/s.</summary>
    public const double RunFromSpeed = 1.0;

    /// <summary>Slowest and fastest rate a walking clip is played at.</summary>
    public const double MinRate = 0.5, MaxRate = 2.0;

    /// <summary>Seconds of standing still before the first idle variant, and between variants.</summary>
    public const double IdleFidgetAfterSeconds = 8.0;

    /// <summary>The turn key counts as held above this.</summary>
    public const double TurnThreshold = 0.3;

    /// <summary>A ladder speed above this is climbing, m/s.</summary>
    public const double ClimbingSpeed = 0.1;

    /// <summary>The length of <see cref="FlagPlant"/>, seconds (the clip's own length, docs/30 section 6.2).</summary>
    public const double FlagPlantSeconds = 7.4583;

    public const double FadeGround = 0.2;
    public const double FadeLadder = 0.15;
    public const double FadeAir = 0.35;
    public const double FadeChute = 0.4;
    public const double FadeFidget = 0.4;
}

/// <summary>
/// Chooses the clip for a person outside from their <see cref="CrewMotion"/> (plan 348). The rules, in order: a flag being planted; a canopy open; a ladder held (the grab clip once, then
/// climb or hold); the sea (swim); the ground (walk or run by speed, backwards, sideways, turn on the spot, idle with a variant after a long stand); otherwise floating (the jetpack pose
/// while a jetpack key is held). A clip the figure lacks is skipped through <c>lengthOf</c> returning 0 for it. Pure and deterministic: the same motions and times give the same requests.
/// </summary>
public sealed class CrewAnimationController
{
    private readonly Func<string, double> _lengthOf;
    private string? _oneShot;
    private double _oneShotRemaining;
    private double _oneShotFade;
    private bool _wasOnLadder;
    private bool _wasChuteOpen;
    private bool _wasPlanting;
    private bool _wasLimp;
    private bool _wasJumping;
    private bool _jumpForward;
    private bool _landing;
    private bool? _packState;
    private double _idleSeconds;
    private int _fidget;
    private string _last = CrewClipTable.Idle;

    /// <param name="lengthOf">The figure's clip length by name, seconds; 0 (or less) for a clip it does not have.</param>
    public CrewAnimationController(Func<string, double> lengthOf)
    {
        _lengthOf = lengthOf;
    }

    /// <summary>The clip chosen last.</summary>
    public string LastClip => _last;

    /// <summary>Advances by <paramref name="deltaSeconds"/> and returns what to play.</summary>
    public CrewClipRequest Update(in CrewMotion motion, double deltaSeconds)
    {
        var dt = System.Math.Max(deltaSeconds, 0.0);
        var request = Choose(motion, dt);
        _last = request.Clip;
        return request;
    }

    private CrewClipRequest Choose(in CrewMotion m, double dt)
    {
        if (_oneShot is not null)
        {
            _oneShotRemaining -= dt;
            if (_oneShotRemaining <= 0.0)
            {
                _oneShot = null;
                _landing = false;
            }
        }

        // Plan 442: limp after a hard hit: the loose pose of floating (no clip carries a ragdoll), nothing else plays until they stand up.
        if (m.Limp)
        {
            _wasLimp = true;
            _oneShot = null;
            _landing = false;
            _idleSeconds = 0.0;
            return new CrewClipRequest(Pick(CrewClipTable.Float, CrewClipTable.FloatJetpack), true, 1.0, CrewClipTable.FadeAir);
        }

        // Plan 2303: the limp state ends when they have lain still long enough: the stand-up plays once, and it blocks every other clip until it ends.
        if (_wasLimp)
        {
            _wasLimp = false;
            if (Has(CrewClipTable.GetUpBack))
                StartOneShot(CrewClipTable.GetUpBack, CrewClipTable.FadeGround);
        }
        if (_oneShot == CrewClipTable.GetUpBack)
            return OneShot();

        // A flag planted: the plant clip once.
        if (m.PlantingFlag && !_wasPlanting && Has(CrewClipTable.FlagPlant))
            StartOneShot(CrewClipTable.FlagPlant, CrewClipTable.FadeGround);
        _wasPlanting = m.PlantingFlag;
        if (m.PlantingFlag && m.OnGround && _oneShot == CrewClipTable.FlagPlant)
            return OneShot();
        if (_oneShot == CrewClipTable.FlagPlant && (!m.PlantingFlag || !m.OnGround))
            _oneShot = null;

        // A canopy: the opening clip once, then hang, turning with the turn key.
        if (m.ChuteOpen)
        {
            if (!_wasChuteOpen && Has(CrewClipTable.ChuteOpening))
                StartOneShot(CrewClipTable.ChuteOpening, CrewClipTable.FadeChute);
            _wasChuteOpen = true;
            _wasOnLadder = false;
            if (_oneShot is not null)
                return OneShot();
            if (m.TurnInput > CrewClipTable.TurnThreshold && Has(CrewClipTable.ChuteRight))
                return new CrewClipRequest(CrewClipTable.ChuteRight, false, 1.0, CrewClipTable.FadeChute);
            if (m.TurnInput < -CrewClipTable.TurnThreshold && Has(CrewClipTable.ChuteLeft))
                return new CrewClipRequest(CrewClipTable.ChuteLeft, false, 1.0, CrewClipTable.FadeChute);
            return new CrewClipRequest(Pick(CrewClipTable.ChuteIdle, CrewClipTable.Float), true, 1.0, CrewClipTable.FadeChute);
        }
        _wasChuteOpen = false;

        // A ladder: grab, then climb or hold.
        if (m.OnLadder)
        {
            if (!_wasOnLadder && Has(CrewClipTable.LadderGrab))
                StartOneShot(CrewClipTable.LadderGrab, CrewClipTable.FadeLadder);
            _wasOnLadder = true;
            _idleSeconds = 0.0;
            if (_oneShot is not null && _oneShot != CrewClipTable.FlagPlant)
                return OneShot();
            if (m.ClimbSpeed > CrewClipTable.ClimbingSpeed)
                return new CrewClipRequest(Pick(CrewClipTable.LadderUp, CrewClipTable.LadderIdle), true, 1.0, CrewClipTable.FadeLadder);
            if (m.ClimbSpeed < -CrewClipTable.ClimbingSpeed)
                return new CrewClipRequest(Pick(CrewClipTable.LadderDown, CrewClipTable.LadderIdle), true, 1.0, CrewClipTable.FadeLadder);
            return new CrewClipRequest(Pick(CrewClipTable.LadderIdle, CrewClipTable.Idle), true, 1.0, CrewClipTable.FadeLadder);
        }
        if (_wasOnLadder)
        {
            _wasOnLadder = false;
            if (_oneShot == CrewClipTable.LadderGrab)
                _oneShot = null;
        }

        if (m.InWater)
        {
            _idleSeconds = 0.0;
            return m.GroundSpeed > CrewClipTable.StandingSpeed
                ? new CrewClipRequest(Pick(CrewClipTable.SwimForward, CrewClipTable.SwimIdle), true, 1.0, CrewClipTable.FadeAir)
                : new CrewClipRequest(Pick(CrewClipTable.SwimIdle, CrewClipTable.Idle), true, 1.0, CrewClipTable.FadeAir);
        }

        // Plan 358: in the air after a jump: the start clip once, its last pose held until they land, then the end clip once (the forward pair when they were moving).
        if (m.Jumping && !m.OnGround && !m.JetpackThrust)
        {
            if (!_wasJumping)
            {
                _wasJumping = true;
                _jumpForward = m.GroundSpeed > CrewClipTable.StandingSpeed;
            }
            _idleSeconds = 0.0;
            _oneShot = null;
            _landing = false;
            return new CrewClipRequest(Pick(Jp(m, _jumpForward ? CrewClipTable.JumpForwardStart : CrewClipTable.JumpStillStart), CrewClipTable.Float), false, 1.0, CrewClipTable.FadeAir);
        }
        if (_wasJumping)
        {
            _wasJumping = false;
            var end = Jp(m, _jumpForward ? CrewClipTable.JumpForwardEnd : CrewClipTable.JumpStillEnd);
            if (m.OnGround && Has(end))
            {
                StartOneShot(end, CrewClipTable.FadeGround);
                _landing = true;
            }
        }

        // Plan 358: the jetpack switched on or off while standing: the open or close clip once.
        var packChanged = _packState is { } before && before != m.JetpackOn;
        _packState = m.JetpackOn;
        if (packChanged && m.OnGround && !_landing)
        {
            var clip = m.JetpackOn ? CrewClipTable.OpenJetpack : CrewClipTable.CloseJetpack;
            if (Has(clip))
                StartOneShot(clip, CrewClipTable.FadeGround);
        }

        if (m.OnGround)
            return Ground(m, dt);

        _idleSeconds = 0.0;
        return new CrewClipRequest(
            m.JetpackThrust || m.JetpackOn ? Pick(CrewClipTable.FloatJetpack, CrewClipTable.Float) : Pick(CrewClipTable.Float, CrewClipTable.FloatJetpack),
            true, 1.0, CrewClipTable.FadeAir);
    }

    private CrewClipRequest Ground(in CrewMotion m, double dt)
    {
        var turning = System.Math.Abs(m.TurnInput) > CrewClipTable.TurnThreshold;
        var speed = m.GroundSpeed;
        if (_landing && _oneShot is not null)
            return OneShot();
        if (_oneShot is not null && _oneShot != CrewClipTable.FlagPlant && speed <= CrewClipTable.StandingSpeed && !turning)
            return OneShot();
        _oneShot = _oneShot == CrewClipTable.FlagPlant ? _oneShot : null;

        if (speed > CrewClipTable.StandingSpeed)
        {
            _idleSeconds = 0.0;
            var forward = System.Math.Abs(m.ForwardSpeed) >= System.Math.Abs(m.RightSpeed);
            if (forward && m.ForwardSpeed > 0)
            {
                if (speed >= CrewClipTable.RunFromSpeed)
                    return new CrewClipRequest(m.JetpackOn ? Pick(Jp(m, CrewClipTable.Walk), CrewClipTable.Run) : Pick(CrewClipTable.Run, CrewClipTable.Walk), true, Rate(speed, m.JetpackOn ? CrewClipTable.WalkClipSpeed : CrewClipTable.RunClipSpeed), CrewClipTable.FadeGround);
                return new CrewClipRequest(Pick(Jp(m, CrewClipTable.Walk), CrewClipTable.Idle), true, Rate(speed, CrewClipTable.WalkClipSpeed), CrewClipTable.FadeGround);
            }
            if (forward)
                return new CrewClipRequest(Pick(Jp(m, CrewClipTable.WalkBackwards), CrewClipTable.Walk), true, Rate(speed, CrewClipTable.WalkClipSpeed), CrewClipTable.FadeGround);
            return new CrewClipRequest(
                m.RightSpeed > 0 ? Pick(Jp(m, CrewClipTable.SideRight), CrewClipTable.Walk) : Pick(Jp(m, CrewClipTable.SideLeft), CrewClipTable.Walk),
                true, Rate(speed, CrewClipTable.WalkClipSpeed), CrewClipTable.FadeGround);
        }

        if (turning)
        {
            _idleSeconds = 0.0;
            return new CrewClipRequest(m.TurnInput > 0 ? Pick(Jp(m, CrewClipTable.TurnRight), CrewClipTable.Idle) : Pick(Jp(m, CrewClipTable.TurnLeft), CrewClipTable.Idle), true, 1.0, CrewClipTable.FadeGround);
        }

        _idleSeconds += dt;
        if (m.JetpackOn && Has(CrewClipTable.JetpackPrefix + CrewClipTable.Idle))
            return new CrewClipRequest(CrewClipTable.JetpackPrefix + CrewClipTable.Idle, true, 1.0, CrewClipTable.FadeGround);
        if (_idleSeconds >= CrewClipTable.IdleFidgetAfterSeconds)
        {
            // The next variant the figure has, once; the stand then starts counting again.
            for (var tries = 0; tries < CrewClipTable.IdleFidgets.Length; tries++)
            {
                var name = CrewClipTable.IdleFidgets[_fidget++ % CrewClipTable.IdleFidgets.Length];
                if (Has(name))
                {
                    _idleSeconds = 0.0;
                    StartOneShot(name, CrewClipTable.FadeFidget);
                    return OneShot();
                }
            }
            _idleSeconds = 0.0;
        }
        return new CrewClipRequest(Pick(CrewClipTable.Idle, CrewClipTable.Float), true, 1.0, CrewClipTable.FadeGround);
    }

    private static double Rate(double speed, double clipSpeed) =>
        System.Math.Clamp(speed / clipSpeed, CrewClipTable.MinRate, CrewClipTable.MaxRate);

    private bool Has(string clip) => _lengthOf(clip) > 0.0;

    /// <summary>The jetpack variant of <paramref name="clip"/> while the jetpack is on and the figure has it, else the clip itself (plan 358).</summary>
    private string Jp(in CrewMotion m, string clip) => m.JetpackOn && Has(CrewClipTable.JetpackPrefix + clip) ? CrewClipTable.JetpackPrefix + clip : clip;

    /// <summary>The preferred clip, else the fallback, else the idle clip (which every figure has).</summary>
    private string Pick(string preferred, string fallback) => Has(preferred) ? preferred : Has(fallback) ? fallback : CrewClipTable.Idle;

    private void StartOneShot(string clip, double fade)
    {
        _oneShot = clip;
        _oneShotRemaining = _lengthOf(clip);
        _oneShotFade = fade;
    }

    private CrewClipRequest OneShot() => new(_oneShot!, false, 1.0, _oneShotFade);
}
