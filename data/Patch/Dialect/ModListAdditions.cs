// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Patch.Dialect;

/// <summary>
/// Plan 2200: the names that a mod adds to ModuleManager's mod list at run time. ModuleManager calls a public static parameterless
/// <c>ModuleManagerAddToModList</c> of every loaded mod assembly before it patches; the names it returns are present for the patches' <c>:NEEDS</c> gates.
/// KSP-Recall returns its <c>KSPRECALL-*</c> flags this way (computed from the KSP version and its own checks), so a gate on one of them is open only when
/// the mod's own code says so. The data layer cannot run a mod's code, so the native host (modhost) sets <see cref="Source"/> when native mods are on.
/// </summary>
public static class ModListAdditions
{
    /// <summary>
    /// Gives the names added to the mod list for the mod folders <c>folders</c> (their names under <c>gameDataRoot</c>, stock folders left out). Null, the
    /// default, adds none, so a build without the native host keeps the folder and DLL names it always had.
    /// </summary>
    public static Func<string, IReadOnlyList<string>, IEnumerable<string>>? Source { get; set; }
}
