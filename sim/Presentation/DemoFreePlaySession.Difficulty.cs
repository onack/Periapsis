// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;

namespace Periapsis.Sim.Presentation;

/// <summary>Plan 402 (career step 01): the game's difficulty options, applied to the rules that read one today.</summary>
public sealed partial class DemoFreePlaySession
{
    private GameDifficulty _difficulty = DifficultyPresets.ForMode(null);

    /// <summary>
    /// The game's difficulty (<c>game.json</c>'s <c>difficulty</c>; every permission on and Normal's values when the game stores none). A host sets it with <see cref="GameMode"/> once
    /// the session exists. Setting it applies what a rule reads now: the crew respawn timer and whether missing crews return (the world), and the aerodynamic heating scale. The
    /// revert and quicksave permissions are read by the host through <see cref="Difficulty"/>; the other options are stored for the career steps that own them.
    /// </summary>
    public GameDifficulty Difficulty
    {
        get => _difficulty;
        set
        {
            _difficulty = value ?? DifficultyPresets.ForMode(null);
            World.CrewRespawnDelaySeconds = _difficulty.RespawnTimerSeconds;
            World.MissingCrewsRespawn = _difficulty.MissingCrewsRespawn;
            Periapsis.Sim.World.ExternalModules.MissingCrewsRespawn = _difficulty.MissingCrewsRespawn; // plan 2312: the hosted mods read the same option
            // Plan 429: the network follows the option again (a hand-set CommNetEnabled is dropped) and starts from a fresh solve.
            _commNetEnabledOverride = null;
            ResetCommNetState();
            // Plan 402 with plan 406: the difficulty's science reward scales every point the ledger banks.
            if (RealScienceLedger is { } ledger)
                ledger.RewardMultiplier = _difficulty.ScienceGainMultiplier;
        }
    }

    /// <summary>Hours a missing person is away under this game's difficulty; infinite when missing crews never return (the tracking station's terminate text).</summary>
    public double CrewRespawnHours => World.MissingCrewsRespawn ? World.CrewRespawnDelaySeconds / 3600.0 : double.PositiveInfinity;

    /// <summary>The multiplier on aerodynamic heating (the difficulty's re-entry heating; 1 = unchanged).</summary>
    public double ReentryHeatScale => _difficulty.ReentryHeatScale;

    /// <summary>The multiplier on ore abundance (plan 684; 1 = unchanged).</summary>
    public double ResourceAbundanceMultiplier => System.Math.Max(0.0, _difficulty.ResourceAbundance);
}
