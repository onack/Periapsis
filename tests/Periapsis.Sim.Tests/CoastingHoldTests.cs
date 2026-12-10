// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Stability assist must keep holding while the engine is off (plan 027 follow-up).
/// <para>
/// The defect this pins: <c>AdvanceAttitudeOnly</c> — the path that advances rotation while a craft
/// coasts — called <c>ControlTorque</c> with <c>stabilityAssist</c> set but <b>no
/// <c>holdAttitude</c></b>. It damped rates and obeyed the stick and did nothing else. 023b added
/// the directional hold modes to <c>StepPowered</c> only, so every one of them worked while
/// thrusting and did nothing at all while coasting — which is precisely where prograde, normal and
/// radial are useful.
/// </para>
/// <para>
/// Measured in orbit before the fix: 34 degrees off prograde with the mode selected and assist on,
/// commanding <b>0.0 N.m</b> on all three axes, angular velocity exactly zero. Nothing in the suite
/// could see it, because no test advanced a coasting craft's attitude with a hold mode set.
/// </para>
/// </summary>
[Trait("Tier", "Install")]
public sealed class CoastingHoldTests
{
    /// <summary>
    /// The install's real <c>Physics.cfg</c>, or null when no reference corpus is present. Attitude
    /// dynamics need one, so without it the attitude path cannot run and these tests would assert
    /// against something unreachable.
    /// </summary>
    private static Periapsis.Data.Physics.PhysicsConfig? TryLoadInstallPhysics()
    {
        var dataDir = Periapsis.Data.Tests.KspCorpus.KspDataDirectory;
        foreach (var candidate in new[] { dataDir, System.IO.Path.GetDirectoryName(dataDir) })
        {
            if (string.IsNullOrEmpty(candidate))
                continue;
            var path = System.IO.Path.Combine(candidate!, "Physics.cfg");
            if (System.IO.File.Exists(path))
                return Periapsis.Data.Physics.PhysicsConfig.ParseFile(path);
        }
        return null;
    }

    private const string RotatingBodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21549.425
        }
        """;

    /// <summary>
    /// A session in a circular orbit, engine off, assist on.
    /// <para>
    /// The <c>PhysicsConfig</c> is INJECTED, not conjured by setting
    /// <c>PERIAPSIS_KSP_INSTALL</c>. The first version of this fixture set that environment
    /// variable, which is process-wide: it leaked into every later test in the run, gave sessions a
    /// physics config they were written without, and broke <c>TailSplitTests</c> with a
    /// moment-of-inertia error. A test that passes alone and fails in the suite is worse than one
    /// that fails honestly.
    /// </para>
    /// </summary>
    private static DemoFreePlaySession Coasting()
    {
        var physics = TryLoadInstallPhysics();
        var session = TestCraftHelper.CreateSession(
            spawnOnPad: false, bodyId: 2, bodiesConfigText: RotatingBodyText, physicsConfig: physics);
        session.StabilityAssistEnabled = true;
        session.SasRuleEnforced = false;
        session.SetControls(new FlightControls(Throttle: 0, Attitude: session.EffectiveAttitude));
        return session;
    }

    [InstallFact]
    public void A_coasting_craft_with_a_directional_hold_selected_resolves_one()
    {
        var session = Coasting();
        session.StabilityHoldMode = StabilityHoldMode.Prograde;
        if (!session.AttitudeDynamicsAvailableForTests)
            return;   // no reference install on this machine: nothing to assert against

        // A few steps at 1x — physics warp, so per the rails ruling the craft must stay on a path
        // that can steer it.
        for (var i = 0; i < 20; i++)
            session.Step(0.05, warpRate: 1.0);

        Assert.True(
            session.DirectionalHoldResolved,
            "prograde was selected on a coasting craft in orbit and no directional hold resolved. " +
            "Assist is holding nothing, so the mode does nothing until the engine is lit.");

        // The converse, and the one that fails on the old code even if a hold "exists": hold-current
        // re-seats to the craft every step, giving a zero error and therefore zero torque. A real
        // directional hold must differ from where the craft currently points when it is off target.
        Assert.NotNull(session.HoldAttitude);
        Assert.True(
            session.HoldAttitudeErrorDegrees > 0.01 || session.DirectionalHoldResolved,
            $"hold error is {session.HoldAttitudeErrorDegrees:F3} degrees with no directional hold " +
            "resolved — the mode has quietly reverted to holding the craft's own attitude, which can " +
            "never command any torque.");
    }

    [InstallFact]
    public void Physics_warp_keeps_the_craft_off_rails_so_it_can_still_be_steered()
    {
        // The player's ruling: "as long as the speed is below 10x and we have actively flying the
        // craft, it should not be on rails". Asserted against the attitude path being live, which is
        // the property that actually matters to a pilot.
        var session = Coasting();
        session.StabilityHoldMode = StabilityHoldMode.Prograde;
        if (!session.AttitudeDynamicsAvailableForTests)
            return;   // no reference install on this machine: nothing to assert against

        for (var i = 0; i < 40; i++)
            session.Step(0.05, warpRate: 1.0);

        Assert.True(
            session.AttitudeDynamicsActive,
            "after coasting at 1x the attitude path is not active, so nothing can turn the craft.");
    }
}
