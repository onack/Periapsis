// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 742 (owner design decision, 2026-10-29): a rescue's stranded person floats alone outside, or sits in a crewed part that is not a cockpit and has a usable EVA hatch; never in a cockpit or capsule.
/// </summary>
public class Contracts742Tests
{
    private readonly ITestOutputHelper _output;

    public Contracts742Tests(ITestOutputHelper output) => _output = output;

    private static readonly string[] Orbited = { "Launch", "Space", "Orbit:Home" };

    private sealed class Host : IContractHost
    {
        public List<string> Outside { get; } = new();

        public List<(string Part, string Person)> Cabins { get; } = new();

        public bool SpawnStranded(string person, string body, double altitudeMetres)
        {
            Outside.Add(person);
            return true;
        }

        public void RemoveStranded(string person)
        {
        }

        public string? SpawnStrandedCabin(string vesselName, string partName, string person, string body, double altitudeMetres)
        {
            Cabins.Add((partName, person));
            return partName + "_" + Cabins.Count;
        }
    }

    private static readonly ContractPartOption[] Pool = { new("crewCabin", "Crew Cabin"), new("passengerCabin", "Passenger Cabin") };

    private static (int Outside, int Cabin) Sweep(bool withCabins, Action<Contract, Host>? each = null)
    {
        int outside = 0, cabin = 0;
        for (var seed = 1; seed <= 400; seed++)
        {
            var fx = new ContractFixture(seed, tune: t => t.OfferTarget = 40);
            var host = new Host();
            fx.Engine.Host = host;
            fx.Engine.World = () => fx.BuildWorld() with { RescueCabins = withCabins ? Pool : null };
            fx.WithProgress(Orbited);
            fx.Engine.RefreshOffers(fx.Ut, true);
            foreach (var offer in fx.Engine.Offered.Where(c => c.TypeName == ContractTypes.Recovery && c.Parameters.Count == 1 && c.Parameters[0].Kind == ParameterKind.RescuePerson).ToList())
            {
                var p = offer.Parameters[0];
                if (string.IsNullOrEmpty(p.PartName))
                    outside++;
                else
                {
                    cabin++;
                    Assert.Contains(Pool, o => o.PartName == p.PartName);
                }
                Assert.Null(fx.Engine.Accept(offer.Id, fx.Ut));
                each?.Invoke(offer, host);
            }
        }
        return (outside, cabin);
    }

    /// <summary>Without a cabin pool every rescue puts the person outside; with one, a rescue is outside or in a listed part and is placed that way.</summary>
    [Trait("Tier", "Slow")]
    [Fact]
    public void Without_a_cabin_pool_every_rescue_puts_the_person_outside_and_with_one_a_rescue_is_outside_or_in_a_listed_part()
    {
        var (outsideOnly, cabinOnly) = Sweep(false, (_, _) => { });
        Assert.True(outsideOnly > 20, $"outside {outsideOnly}");
        Assert.Equal(0, cabinOnly);
        var (outside, cabin) = Sweep(true);
        _output.WriteLine($"seeds 1..400: {outside} outside, {cabin} in a cabin");
        Assert.True(outside > 10 && cabin > 10, $"outside {outside}, cabin {cabin}");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_cabin_pool_of_the_install_never_holds_a_cockpit_and_every_part_has_an_eva_hatch()
    {
        if (Periapsis.Data.Tests.KspCorpus.InstallRoot is not { } root)
            return;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData"));
        var hatches = AirlockData.BuildByPartName(catalogue.Parts, root);
        var pool = catalogue.Parts.Where(p => DemoFreePlaySession.IsRescueCabin(p, hatches)).ToList();
        _output.WriteLine($"{pool.Count} of {catalogue.Parts.Count} parts: {string.Join(", ", pool.Select(p => p.Name))}");
        Assert.NotEmpty(pool);
        foreach (var part in pool)
        {
            Assert.True(PartCrewCapacity.Read(part) > 0, part.Name);
            Assert.True(hatches.ContainsKey(part.JoinKey), part.Name);
            Assert.DoesNotContain("cockpit", part.Name, StringComparison.OrdinalIgnoreCase);
        }
    }
}
