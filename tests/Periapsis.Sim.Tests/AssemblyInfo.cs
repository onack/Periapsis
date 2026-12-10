// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2218: the test classes run in parallel (xUnit's default, one collection per class); run serially the suite
/// took 75 minutes. A class that changes process-wide state other classes read (it redirects <c>Console.Out</c> /
/// <c>Console.Error</c>, or sets a static of <c>sim/</c> or <c>data/</c>) carries <c>[Collection(SerialCollection.Name)]</c>:
/// xUnit runs such a collection alone, after the parallel ones, so nothing else is running while its tests are.
/// A new test that sets a static joins it (and still puts the old value back, see AGENTS.md).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SerialCollection
{
    public const string Name = "Serial";
}