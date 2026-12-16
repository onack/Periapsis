// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// What the part models give a session (plan 420): the ladder boxes (plan 214), the hatches (plan 362) and the RCS thrusters with their directions resolved (plan 029). Each is a function of the part
/// catalogue and the install's models alone, so they do not belong to one session: <see cref="BootstrapData"/> builds them once, on threads of their own, while the player is still in the menu, and
/// every session of the install takes the same result. <see cref="Build"/> is also what <see cref="DemoFreePlaySession.Create"/> runs when it was not handed one. The part models the three read are
/// extracted once (<see cref="ModelExtractCache"/>); with <c>parallel</c> the three also run at once.
/// </summary>
/// <param name="Ladders">The climbable boxes by part name, or null (no install root, or the read failed).</param>
/// <param name="Airlocks">The hatches by part name, or null.</param>
/// <param name="Rcs">The RCS entries with their directions resolved where the models allow; unresolved entries stay omnidirectional.</param>
/// <param name="RcsFailure">Why the directions could not be resolved, or null.</param>
/// <param name="Robotics">Plan 432: the joint geometry (pivot, axis, moving and fixed meshes) of the hinges, pistons, rotation servos and rotors by part name, or null.</param>
/// <param name="MeshBoxes">Plan 490: the box round the drawn mesh of every engine and every part without a stored drag cube, by part name, or null (see <see cref="MeshBoxWanted"/>).</param>
/// <param name="HullPoints">Plan 541: the points of every part's drawn mesh the ground contact rests on (<see cref="PartHullPoints"/>), by part name, or null.</param>
public sealed record PartModelData(
    IReadOnlyDictionary<string, PartLadders>? Ladders,
    IReadOnlyDictionary<string, PartAirlock>? Airlocks,
    IReadOnlyDictionary<string, RcsData.RcsEntry>? Rcs,
    string? RcsFailure,
    IReadOnlyDictionary<string, Periapsis.Data.Robotics.RoboticJointGeometry>? Robotics = null,
    IReadOnlyDictionary<string, DragCube>? MeshBoxes = null,
    IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]>? HullPoints = null,
    IReadOnlyDictionary<string, SolarPanelEntry>? SolarPanels = null,
    IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]>? DeployedHulls = null)
{
    /// <summary>
    /// Plan 2095: the solar panel table with its panel fans and sun-catcher surfaces from the models (<see cref="PanelTransformFan.WithFans"/>, <see cref="SunCatcherSurface.WithSurfaces"/>) and the hull of every
    /// deployable part at its deployed end (<see cref="PartHullPoints.BuildDeployed"/>): what <see cref="DemoFreePlaySession.Create"/> computed serially after the catalogue; each is a function of the catalogue and the
    /// models alone, so the preload reads them beside the other model reads. Both are null together when the read failed (the session then computes them as it always did).
    /// </summary>
    internal static (IReadOnlyDictionary<string, SolarPanelEntry> Solar, IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]> Hulls) BuildDeployableGeometry(IReadOnlyList<PartDefinition> parts, string installRoot)
    {
        var solar = SolarPanelData.BuildByPartName(parts);
        solar = PanelTransformFan.WithFans(solar, parts, installRoot);
        solar = SunCatcherSurface.WithSurfaces(solar, parts, installRoot, DeployedSurfacePose.Of);
        var hulls = PartHullPoints.BuildDeployed(parts.Where(part => DeployAnimationData.TryParse(part, out _)).ToList(), installRoot, DeployedSurfacePose.Of);
        return (solar, hulls);
    }

    /// <summary>
    /// Plan 490: which parts get a box from their mesh for the ground and the inertia (<see cref="PartMeshBounds.MergeInto"/>): every engine (the table's cubes for the second-model Reliant, Swivel
    /// and Poodle are the first model's, 0.8 to 1.2 m short) and every part the table has no cube for (the NERV, the engine plates, the service modules). <paramref name="cubes"/> is the install's drag-cube table.
    /// </summary>
    public static Func<PartDefinition, bool> MeshBoxWanted(DragCubeSet? cubes)
    {
        var keys = cubes is null ? null : new HashSet<string>(Periapsis.Sim.Aero.VesselAeroSampler.ResolveByPartName(cubes).Keys, StringComparer.Ordinal);
        return part => PartStagingEligibility.IsEngine(part) || keys is null || (!keys.Contains(part.JoinKey) && part.TryGetDragCubes() is not { Count: > 0 });
    }

    /// <summary>Reads the part models of <paramref name="parts"/> from the install at <paramref name="installRoot"/> (null or empty: nothing can be resolved, as without the environment variable before).</summary>
    /// <param name="meshBoxWanted">Plan 490: which parts also get their mesh box read (null: none); see <see cref="MeshBoxWanted"/>.</param>
    /// <param name="meshBoxSource">Plan 1505: the same, asked for when the mesh boxes come to be read (the preload waits for the drag-cube table there, not before the other reads); used when <paramref name="meshBoxWanted"/> is null.</param>
    public static PartModelData Build(IReadOnlyList<PartDefinition> parts, string? installRoot, bool parallel, Func<PartDefinition, bool>? meshBoxWanted = null, Func<Func<PartDefinition, bool>?>? meshBoxSource = null)
    {
        var rcs = RcsData.BuildByPartName(parts);
        string? failure = null;
        IReadOnlyDictionary<string, PartLadders>? ladders = null;
        IReadOnlyDictionary<string, PartAirlock>? airlocks = null;
        IReadOnlyDictionary<string, Periapsis.Data.Robotics.RoboticJointGeometry>? robotics = null;
        IReadOnlyDictionary<string, DragCube>? meshBoxes = null;
        IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]>? hullPoints = null;
        (IReadOnlyDictionary<string, SolarPanelEntry> Solar, IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]> Hulls)? deployable = null;
        var phaseClock = System.Diagnostics.Stopwatch.StartNew();
        void Phase(string what)
        {
            var (reads, readMs) = ModelExtractCache.ReadStats;
            BootstrapData.Log?.Invoke($"[Periapsis] part models: {what} done at {phaseClock.ElapsedMilliseconds} ms ({reads} model files decoded so far, {readMs:0} thread-ms)");
        }
        ModelExtractCache.Begin();
        try
        {
            System.Threading.Tasks.Task<IReadOnlyDictionary<string, PartLadders>?>? laddersTask = null;
            System.Threading.Tasks.Task<IReadOnlyDictionary<string, PartAirlock>?>? airlocksTask = null;
            System.Threading.Tasks.Task<IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]>>? hullTask = null;
            System.Threading.Tasks.Task<(IReadOnlyDictionary<string, SolarPanelEntry> Solar, IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]> Hulls)?>? deployableTask = null;
            if (parallel && !string.IsNullOrEmpty(installRoot))
            {
                var hullRoot = installRoot;
                hullTask = System.Threading.Tasks.Task.Factory.StartNew(() => PartHullPoints.Build(parts, hullRoot, true), System.Threading.Tasks.TaskCreationOptions.LongRunning);
                deployableTask = System.Threading.Tasks.Task.Factory.StartNew<(IReadOnlyDictionary<string, SolarPanelEntry> Solar, IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]> Hulls)?>(() => TryBuildDeployableGeometry(parts, hullRoot), System.Threading.Tasks.TaskCreationOptions.LongRunning);
            }
            if (!string.IsNullOrEmpty(installRoot))
            {
                var root = installRoot;
                IReadOnlyDictionary<string, PartLadders>? BuildLadders()
                {
                    try
                    {
                        return LadderData.BuildByPartName(parts, root);
                    }
                    catch (Exception)
                    {
                        return null;
                    }
                }

                IReadOnlyDictionary<string, PartAirlock>? BuildAirlocks()
                {
                    try
                    {
                        return AirlockData.BuildByPartName(parts, root);
                    }
                    catch (Exception)
                    {
                        return null;
                    }
                }

                if (parallel)
                {
                    laddersTask = System.Threading.Tasks.Task.Factory.StartNew(BuildLadders, System.Threading.Tasks.TaskCreationOptions.LongRunning);
                    airlocksTask = System.Threading.Tasks.Task.Factory.StartNew(BuildAirlocks, System.Threading.Tasks.TaskCreationOptions.LongRunning);
                }
                else
                {
                    ladders = BuildLadders();
                    airlocks = BuildAirlocks();
                }
            }

            // Block 6 (plan 029): resolve RCS thruster directions from .mu models.
            if (!string.IsNullOrEmpty(installRoot) && rcs is { Count: > 0 })
            {
                try
                {
                    rcs = RcsData.ResolveDirections(rcs, installRoot);
                }
                catch (Exception ex)
                {
                    failure = $"{ex.GetType().Name}: {ex.Message}";
                    // Graceful fallback: directions remain empty, omnidirectional behaviour.
                }
            }
            else if (rcs is { Count: > 0 })
            {
                failure = $"RCS thruster directions not resolved: {DemoFreePlaySession.InstallRootEnvironmentVariable} is not set";
            }

            Phase("rcs directions");
            if (laddersTask is not null && airlocksTask is not null)
            {
                ladders = laddersTask.GetAwaiter().GetResult();
                airlocks = airlocksTask.GetAwaiter().GetResult();
            }
            Phase("ladders and hatches");

            // Plan 753: where the mounts of a node set (the engine plates', the rotors') stand, read from their models (13 parts) and handed to the definitions.
            if (!string.IsNullOrEmpty(installRoot))
            {
                try
                {
                    DynamicNodesData.ResolvePoints(parts, installRoot);
                }
                catch (Exception)
                {
                    // A part whose model cannot be read offers none of its set's nodes.
                }
            }

            Phase("dynamic nodes");
            // Plan 2373 C: the direction each engine pushes, from its thrust transforms (a canted motor does not push along its part +Y).
            if (!string.IsNullOrEmpty(installRoot))
            {
                try
                {
                    EngineThrustAxisData.Resolve(parts, installRoot);
                }
                catch (Exception)
                {
                    // An engine whose model cannot be read pushes along its part +Y.
                }
            }
            // Plans 1484 and 1531: the numbers an installed mod's modules take from the models (a wheel's radius and travel), read and handed to the definitions.
            if (!string.IsNullOrEmpty(installRoot))
            {
                try
                {
                    Periapsis.Data.Mods.ModPlugins.ResolvePartModels(parts, installRoot);
                }
                catch (Exception)
                {
                    // A wheel whose model cannot be read keeps the module's placeholder radius.
                }
            }

            Phase("wheel geometry");
            // Plan 432: the robotic joints (21 servo and rotor models). Read after the others, from the same extraction cache; 21 small models.
            if (!string.IsNullOrEmpty(installRoot))
            {
                try
                {
                    robotics = Periapsis.Data.Robotics.RoboticJointGeometry.BuildByPartName(parts, installRoot);
                }
                catch (Exception)
                {
                    robotics = null;
                }
            }

            Phase("robotics");
            // Plan 490: the mesh boxes of the parts that need one (about fifty models, mostly engines), from the same extraction cache.
            meshBoxWanted ??= meshBoxSource?.Invoke(); // plan 1505: the drag cubes are only waited for here, after everything that needs the catalogue alone
            if (!string.IsNullOrEmpty(installRoot) && meshBoxWanted is not null)
            {
                try
                {
                    meshBoxes = PartMeshBounds.Build(parts, meshBoxWanted, installRoot);
                }
                catch (Exception)
                {
                    meshBoxes = null;
                }
            }

            Phase("mesh boxes");
            // Plan 541: the hull points of every part model, from the same extraction cache (plan 1505: started first, on the thread pool's cores, while the reads above run).
            if (hullTask is not null)
            {
                try
                {
                    hullPoints = hullTask.GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                    hullPoints = null;
                }
            }
            else if (!string.IsNullOrEmpty(installRoot))
            {
                try
                {
                    hullPoints = PartHullPoints.Build(parts, installRoot, parallel);
                }
                catch (Exception)
                {
                    hullPoints = null;
                }
            }

            Phase("hull points");
            // Plan 2095: the solar table and the deployed hulls (a failure leaves both null: the session builds them itself, as before).
            if (!string.IsNullOrEmpty(installRoot))
                deployable = deployableTask is not null ? deployableTask.GetAwaiter().GetResult() : TryBuildDeployableGeometry(parts, installRoot);
        }
        finally
        {
            Phase("deployable geometry (end)");
            ModelExtractCache.End();
        }
        return new PartModelData(ladders, airlocks, rcs, failure, robotics, meshBoxes, hullPoints, deployable?.Solar, deployable?.Hulls);
    }

    private static (IReadOnlyDictionary<string, SolarPanelEntry> Solar, IReadOnlyDictionary<string, Periapsis.Data.Geometry.Vec3d[]> Hulls)? TryBuildDeployableGeometry(IReadOnlyList<PartDefinition> parts, string installRoot)
    {
        try
        {
            return BuildDeployableGeometry(parts, installRoot);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
