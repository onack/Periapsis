// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1730: the reference install the body tests read the stock data from (<c>PERIAPSIS_KSP_INSTALL</c>, the install root holding <c>KSP_x64_Data</c>).
/// Null when unset: an install test then returns at once, as the mod-corpus tests do without <c>PERIAPSIS_MOD_CORPUS</c>.
/// </summary>
internal static class StockInstall
{
    /// <summary>The install root, or null.</summary>
    /// The variable when set, else the reference install the other install-tier tests find (<see cref="Periapsis.Data.Tests.KspCorpus.RealInstallRoot"/>,
    /// the folder walk): the realism tests' <c>[ModFact(Set = "rss")]</c> gate checks only the realism set, so with the variable unset they threw here.
    public static string? Root => Environment.GetEnvironmentVariable("PERIAPSIS_KSP_INSTALL") is { Length: > 0 } root ? root : Periapsis.Data.Tests.KspCorpus.RealInstallRoot;
}
