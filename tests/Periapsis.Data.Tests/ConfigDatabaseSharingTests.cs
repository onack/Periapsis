// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Xunit;

namespace Periapsis.Data.Tests;

public sealed class ConfigDatabaseSharingTests
{
    [Fact]
    public void Callers_asking_at_once_share_one_build()
    {
        var root = Path.Combine(TestTemp.Root, "cfgdb-" + Guid.NewGuid().ToString("N"));
        var gameData = Path.Combine(root, "GameData");
        Directory.CreateDirectory(Path.Combine(gameData, "Mod"));
        for (var i = 0; i < 300; i++)
            File.WriteAllText(Path.Combine(gameData, "Mod", $"p{i}.cfg"), $"PART\n{{\n  name = part{i}\n  mass = 1\n}}\n");
        try
        {
            const int callers = 8;
            using var gate = new Barrier(callers);
            var results = new ConfigDatabase[callers];
            var threads = Enumerable.Range(0, callers).Select(n => new Thread(() =>
            {
                gate.SignalAndWait();
                results[n] = ConfigDatabase.ForInstall(root);
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());

            Assert.Equal(1, ConfigDatabase.BuildsMadeFor(root));
            Assert.All(results, r => Assert.Same(results[0], r));
            Assert.Same(results[0], ConfigDatabase.ForInstall(root));
            Assert.Equal(1, ConfigDatabase.BuildsMadeFor(root));
        }
        finally
        {
            TestTemp.TryDelete(root);
        }
    }
}
