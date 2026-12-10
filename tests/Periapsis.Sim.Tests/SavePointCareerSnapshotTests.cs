// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 814: a save point keeps a copy of the game's career state and messages, and loading it puts both back (a contract completed after a quicksave is active again after a quickload).</summary>
public class SavePointCareerSnapshotTests
{
    private static CareerState StateWith(ContractState state, double funds)
    {
        var career = new CareerState { Funds = funds };
        career.Contracts = new ContractBook();
        career.Contracts.Contracts.Add(new Contract { Id = 1, State = state, TypeName = ContractTypes.Survey, Body = "Home" });
        return career;
    }

    [Fact]
    public void Restoring_a_save_point_brings_back_the_contract_funds_and_messages_it_was_written_with()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-814-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Snap", "Career");
            Assert.True(folder.WriteCareer(slug, StateWith(ContractState.Active, 100_000)));
            var log = new MessageLog();
            log.Post(10.0, MessageCategory.Contract, MessageSeverity.Info, "Accepted");
            Assert.True(folder.WriteMessages(slug, log));
            folder.WriteSavePoint(slug, GameFolder.QuicksaveName, "GAME\n{\n}\n", new GameSave(10.0, 0, "Flight"));

            // The contract is completed (and paid) and a message says so; then the player quickloads.
            Assert.True(folder.WriteCareer(slug, StateWith(ContractState.Completed, 150_000)));
            log.Post(20.0, MessageCategory.Contract, MessageSeverity.Info, "Completed");
            Assert.True(folder.WriteMessages(slug, log));
            Assert.Equal(ContractState.Completed, folder.ReadCareer(slug).Contracts!.Contracts.Single().State);

            Assert.True(folder.RestoreSavePointCareer(slug, GameFolder.QuicksaveName));
            var restored = folder.ReadCareer(slug);
            Assert.Equal(ContractState.Active, restored.Contracts!.Contracts.Single().State);
            Assert.True(System.Math.Abs(restored.Funds - 100_000) < 1e-6);
            Assert.Equal(1, folder.ReadMessages(slug).Count);

            // Deleting a save point deletes its career copies.
            folder.WriteSavePoint(slug, "mine", "GAME\n{\n}\n", new GameSave(1.0, 0, "Flight"));
            Assert.True(folder.RestoreSavePointCareer(slug, "mine"));
            folder.DeleteSavePoint(slug, "mine");
            Assert.False(folder.RestoreSavePointCareer(slug, "mine"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_save_point_written_before_the_snapshot_existed_leaves_the_career_files_alone()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-814-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Old", "Career");
            Assert.True(folder.WriteCareer(slug, StateWith(ContractState.Completed, 150_000)));
            Assert.False(folder.RestoreSavePointCareer(slug, "never-written"));
            Assert.True(System.Math.Abs(folder.ReadCareer(slug).Funds - 150_000) < 1e-6);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

}
