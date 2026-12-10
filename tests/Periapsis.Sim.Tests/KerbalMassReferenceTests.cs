// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Units;
using Periapsis.Data.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Kerbal mass against the owner's reference (the original game's wiki, owner observation 2026-12-10): a crew member in an EVA suit with no jetpack and no
/// parachute weighs 45.0 kg; with both, 94 kg. Seated in a part, the crew member adds 45 kg to it. Every number is read from the install's <c>Physics.cfg</c>
/// or a part's config, not typed here, except the owner's 45 and 94 that the assertions check against.
/// </summary>
[Trait("Tier", "Install")]
public class KerbalMassReferenceTests
{
    private readonly ITestOutputHelper _out;
    public KerbalMassReferenceTests(ITestOutputHelper o) => _out = o;

    [InstallFact]
    public void The_install_splits_the_eva_person_into_the_45_kg_kerbal_and_49_kg_of_jetpack_and_parachute()
    {
        var root = KspCorpus.InstallRootRequired;
        var cfg = PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg"));
        var kerbalKg = MassUnits.TonnesToKg(cfg.KerbalCrewMassTonnes);
        var evaKg = MassUnits.TonnesToKg(cfg.PerCommandSeatReductionTonnes);
        _out.WriteLine($"Physics.cfg kerbalCrewMass {kerbalKg:F1} kg, perCommandSeatReduction {evaKg:F1} kg (kerbal, parachute and jetpack), perSeatReduction {MassUnits.TonnesToKg(cfg.PerSeatReductionTonnes):F1} kg");

        // Owner's reference: 45.0 kg bare, 94 kg with parachute and jetpack.
        Assert.Equal(45.0, kerbalKg, 6);
        Assert.Equal(94.0, evaKg, 6);
        Assert.Equal(49.0, evaKg - kerbalKg, 6);

        // Our EVA person (no jetpack or parachute can be taken off it, so it is always the 94 kg one): dry mass, the propellant on top.
        Assert.Equal(evaKg, EvaMotion.DryMassKg, 6);
        _out.WriteLine($"EvaMotion.DryMassKg {EvaMotion.DryMassKg:F1} kg; jetpack propellant on top {EvaMotion.PropellantCapacityUnits * EvaMotion.PropellantKgPerUnit:F1} kg when full");
    }

    [InstallFact]
    public void Seated_in_a_pod_a_crew_cabin_or_a_lab_each_person_adds_the_45_kg_kerbal_mass_and_a_full_part_weighs_its_config_mass()
    {
        var root = KspCorpus.InstallRootRequired;
        var cfg = PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg"));
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var unitKg = MassUnits.TonnesToKg(cfg.KerbalCrewMassTonnes);
        var seatKg = MassUnits.TonnesToKg(cfg.PerSeatReductionTonnes);

        foreach (var name in new[] { "Mark1Cockpit", "mk1-3pod", "crewCabin", "Large_Crewed_Lab" })
        {
            Assert.True(catalogue.TryGet(name, out var def), $"the install has part {name}");
            var seats = PartCrewCapacity.Read(def);
            var configKg = MassUnits.PartMassKg(def) ?? 0.0;
            Assert.True(seats > 0 && configKg > 0, $"{name}: {seats} seats, {configKg} kg in config");

            // The sim's rule (plan 475): every seat takes perSeatReduction off the config mass; each person adds kerbalCrewMass back.
            var reductionKg = MassUnits.TonnesToKg(PartCrewCapacity.SeatReductionTonnes(def, cfg.PerSeatReductionTonnes));
            var empty = configKg - reductionKg;
            var full = empty + seats * unitKg;
            _out.WriteLine($"{name}: {seats} seat(s), config {configKg:F1} kg; empty {empty:F1} kg, full {full:F1} kg, one person adds {unitKg:F1} kg");
            Assert.Equal(configKg, full, 6);
            Assert.Equal(unitKg, (full - empty) / seats, 6);
        }
    }
}
