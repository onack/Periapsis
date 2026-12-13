// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Tests;

namespace Periapsis.Testing;

/// <summary>
/// Plan 759: a test of the install tier. Reports as skipped (not passed) when no reference install is found,
/// so a run without an install says what it did not run. Use it with <c>[Trait("Tier", "Install")]</c> on the class;
/// the quick tier is <c>dotnet test Periapsis.sln --filter "Tier!=Install&amp;Tier!=Slow"</c>.
/// </summary>
/// <remarks>
/// xunit 2.9.3 has no <c>Assert.Skip</c> (that arrived with xunit v3), so the skip is decided at discovery: the attribute
/// sets <see cref="FactAttribute.Skip"/> when <see cref="KspCorpus.Present"/> is false.
/// </remarks>
public sealed class InstallFactAttribute : FactAttribute
{
    public InstallFactAttribute()
    {
        if (!KspCorpus.Present)
            Skip = InstallTier.SkipReason;
    }
}

/// <summary>The <c>[Theory]</c> counterpart of <see cref="InstallFactAttribute"/>.</summary>
public sealed class InstallTheoryAttribute : TheoryAttribute
{
    public InstallTheoryAttribute()
    {
        if (!KspCorpus.Present)
            Skip = InstallTier.SkipReason;
    }
}

internal static class InstallTier
{
    internal const string SkipReason =
        "no reference install found; set PERIAPSIS_KSP_INSTALL to the install root to run the install tier";
}
