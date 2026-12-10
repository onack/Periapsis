// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 1494: what the session reads, at the start of each frame, to choose between the high and the low physics rate (<see cref="PhysicsRateSelector"/> decides,
/// <see cref="PhysicsRateGovernor"/> adds the hysteresis). Everything here is cheap and per frame: a few flags and one distance loop over the vessels that are
/// already unpacked; the height above the ground is looked up four times a second at most.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>How often the height above the ground is looked up for the near-surface reason, sim seconds.</summary>
    private const double RateSurfaceCheckSeconds = 0.25;

    private double _rateLastThrottle = double.NaN;
    private double _rateLastSpoolSum = double.NaN;
    private int _rateSeenStagingSerial = -1;
    private int _rateSeenVesselCount = -1;
    private double _rateSurfaceCheckUt = double.NegativeInfinity;
    private bool _rateNearSurface;

    private void ResetRateTracking()
    {
        _rateLastThrottle = double.NaN;
        _rateLastSpoolSum = double.NaN;
        _rateSeenStagingSerial = -1;
        _rateSeenVesselCount = -1;
        _rateSurfaceCheckUt = double.NegativeInfinity;
        _rateNearSurface = false;
        _servoMovedInStep = false;
        _rotorSpinningInStep = false;
        _deployMovingInStep = false;
    }

    private PhysicsRateInputs ReadPhysicsRateInputs()
    {
        var controls = _controls;
        var steering = System.Math.Abs(controls.PitchRate) + System.Math.Abs(controls.YawRate) + System.Math.Abs(controls.RollRate)
            + System.Math.Abs(controls.TranslateRight) + System.Math.Abs(controls.TranslateUp) + System.Math.Abs(controls.TranslateForward)
            + System.Math.Abs(controls.WheelSteer) + System.Math.Abs(controls.Brake) > 1e-9;

        // A throttle that moved, or an engine whose output is still moving: the sum of the spool outputs changes while any engine spools.
        var spoolSum = 0.0;
        foreach (var output in _engineSpool.Values)
            spoolSum += output;
        var engineChanging = !double.IsNaN(_rateLastThrottle)
            && (System.Math.Abs(controls.Throttle - _rateLastThrottle) > 1e-9 || System.Math.Abs(spoolSum - _rateLastSpoolSum) > 1e-9);
        _rateLastThrottle = controls.Throttle;
        _rateLastSpoolSum = spoolSum;

        // A stage press (even one not yet consumed), or a vessel list that changed (a decoupling, a part removed, a person out).
        var vesselCount = World.Vessels.Count;
        var stageEvent = controls.StageRequested
            || (_rateSeenStagingSerial >= 0 && StagingSerial != _rateSeenStagingSerial)
            || (_rateSeenVesselCount >= 0 && vesselCount != _rateSeenVesselCount);
        _rateSeenStagingSerial = StagingSerial;
        _rateSeenVesselCount = vesselCount;

        var surface = IsLanded || IsSplashed || _contactSummary.LoadedContactCount > 0 || _contactSummary.HullContactCount > 0;
        var rcs = (steering && RcsFiringDemanded()) || AnyRcsFiring(LastRcsTorqueFiringThrusters) || AnyRcsFiring(LastRcsTranslationFiringThrusters);

        var nearest = double.PositiveInfinity;
        var nearSurface = false;
        if (TryGetPrimaryRelativeState(out var self, out _))
        {
            foreach (var other in _unpacked.Values)
            {
                var distance = (other.Position - self.Position).Magnitude;
                if (distance < nearest)
                    nearest = distance;
            }
            if (!surface)
            {
                // The height above the ground, a few times a second: a descent that reaches it within a few seconds is already at the high rate.
                if (UniversalTime - _rateSurfaceCheckUt >= RateSurfaceCheckSeconds || UniversalTime < _rateSurfaceCheckUt)
                {
                    _rateSurfaceCheckUt = UniversalTime;
                    var radius = self.Position.Magnitude;
                    _rateNearSurface = radius > 0.0 && TryGetPrimaryAltitudes(out var radar, out _)
                        && PhysicsRateSelector.IsNearSurface(radar, Periapsis.Sim.Math.Vec3.Dot(self.Velocity, self.Position) / radius);
                }
                nearSurface = _rateNearSurface;
            }
        }

        return new PhysicsRateInputs(
            SurfaceContact: surface,
            NearSurface: nearSurface,
            NearestCraftMetres: nearest,
            InAtmosphere: PrimaryInsideAtmosphere(),
            RcsFiring: rcs,
            StageEvent: stageEvent,
            PlayerInput: steering,
            EngineChanging: engineChanging,
            HoverActive: HoverEngineActive(),
            RoboticsMoving: _servoMovedInStep || _rotorSpinningInStep,
            PartAnimating: _deployMovingInStep,
            // Plan 1696: an engine that gave thrust in the last step (the flag the burn's own readouts read; one comparison, no part scan).
            ThrustActive: IsThrusting,
            // Plan 2247: a rope to another vessel keeps both in physics (the rope acts only between two ends in physics). Plan 2252: so does a rope between two neighbours in the load range.
            LinkedToVessel: LinkKeepsPhysics());
    }

    private static bool AnyRcsFiring(double[]? duty)
    {
        if (duty is null)
            return false;
        foreach (var d in duty)
        {
            if (d > 1e-9)
                return true;
        }
        return false;
    }
}
