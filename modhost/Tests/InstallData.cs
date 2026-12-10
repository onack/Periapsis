// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2218: the install data of a test, read the way a head preloads it (<c>BootstrapData.Fresh(root, parallel: true)</c>), which also reads the
/// part models' ladder boxes, hatches and RCS directions once for every session made from it. Data read serially leaves those to each session:
/// 16 to 20 s a session on the mod copy (1,485 parts), against 2 s with them read here.
/// Every read has finished when this returns, so what the reads depend on (the mod selection, the module provider) is what stood when the test asked,
/// exactly as with a serial read; a test may change them right after.
/// </summary>
internal static class InstallData
{
    public static BootstrapData Read(string root, string? partDatabasePath = null)
    {
        var data = BootstrapData.Fresh(root, parallel: true, partDatabasePath);
        _ = data.Configs;
        _ = data.Bodies;
        _ = data.Parts;
        _ = data.Densities;
        _ = data.UnitCosts;
        _ = data.Physics;
        _ = data.DragCubes;
        _ = data.Localization;
        _ = data.DefinitionsRead;
        _ = data.Abundance;
        _ = data.PartModels;
        _ = data.SurfaceObjects;
        return data;
    }
}
