// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// What a KIS container holds is part of the craft's mass, in flight too: an item a person takes out of a container of a craft (or puts into it) while the craft flies
/// changes the craft's sim mass by the item's, and the person who carries it weighs it. The mass is part of the flight's mass, centre of mass and inertia, not only the
/// window's text. Run through the mods' own DLLs (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KisLiveCargoMassTests
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "KIS", "KAS" };

    private readonly ITestOutputHelper _out;

    public KisLiveCargoMassTests(ITestOutputHelper output) => _out = output;

    [ModFact("KIS", "KAS")]
    public void An_item_taken_out_of_a_container_on_EVA_lightens_the_craft_and_weighs_on_the_person_and_back()
    {
        var root = ModTier.RootRequired(Needs);
        var data = InstallData.Read(root);
        var catalogue = data.Parts.OrThrow().Value!;
        var container = catalogue.TryGet("cargoContainer", out var c) ? c! : throw new Exception("no cargoContainer");
        var item = catalogue.TryGet("kis_concreteBase1", out var b) ? b! : throw new Exception("no kis_concreteBase1");
        // The craft is saved by one session (the editor puts the item in) ...
        IReadOnlyList<Periapsis.Data.Config.ConfigNode>? kept;
        {
            var first = new NativeModuleProvider(CorpusCopy.Content("KIS", "KAS"), CorpusCopy.Folders(new[] { "KIS", "KAS" }, out var pluginRoot), pluginRoot);
            ExternalModules.Provider = first;
            first.EnterScene(ExternalScene.Editor);
            ((IExternalModuleProvider)first).SupplyEditorCraft(new ExternalEditorCraft("T", false, new[] { new ExternalEditorCraftPart("e0", container, -1, null) }));
            kept = ExternalModules.EditorPutIntoInventory("e0", item, null, out var err);
            Assert.True(kept is not null, "refused: " + err);
            ExternalModules.Provider = null;
        }
        var modules = string.Concat(kept!.Where(n => n.Name == "MODULE").Select(n => Periapsis.Data.Config.ConfigWriter.WriteToString(new Periapsis.Data.Config.ConfigFile(new Periapsis.Data.Config.ConfigElement[] { n }))));
        var craftText = "ship = Held Item\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod_v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n"
            + "PART\n{\n\tpart = cargoContainer_101\n\tpos = 0,-1.2,0\n\trot = 0,0,0,1\n\tistg = 0\n" + modules + "}\n\n";
        // ... and flown by another.
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content("KIS", "KAS"), CorpusCopy.Folders(new[] { "KIS", "KAS" }, out var pluginRoot2), pluginRoot2)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(string.Join(" | ", t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4))); },
        };
        ExternalModules.Provider = provider;
        try
        {
            var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-kiscargo-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var craftPath = Path.Combine(dir, "held.craft");
            File.WriteAllText(craftPath, craftText);
            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craftPath, Data = data, SpawnOnPad = true }).Session!;
            void Run(int steps)
            {
                for (var i = 0; i < steps; i++)
                    session.Step(0.02);
            }
            int CraftIndex() => Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft
                && session.World.Vessels[i].AssemblyParts!.Any(p => p.PartName == "cargoContainer"));
            int PersonIndex() => Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Eva);
            double CraftKg() => session.World.Vessels[CraftIndex()].Inventory!.DryMassKg;
            double PartsKg() => session.World.Vessels[CraftIndex()].AssemblyParts!.Sum(p => p.MassKg ?? 0.0);
            double ContainerKg() => session.World.Vessels[CraftIndex()].AssemblyParts!.First(p => p.PartName == "cargoContainer").MassKg ?? 0.0;
            // The craft's centre of mass along the stack (the container hangs below the pod), from the part masses and poses the physics reads.
            double ComY()
            {
                var parts = session.World.Vessels[CraftIndex()].AssemblyParts!;
                var total = parts.Sum(p => p.MassKg ?? 0.0);
                return parts.Sum(p => (p.MassKg ?? 0.0) * p.LocalPose.Position.Y) / total;
            }
            double PersonKg() => session.World.Vessels[PersonIndex()].Inventory!.DryMassKg;

            Run(10);
            var containerId = provider.FlightPartsOfVessels().First(p => p.Part.name.StartsWith("cargoContainer", StringComparison.Ordinal)).PartId;
            Assert.Contains(provider.KisFlightItems(containerId), l => l.EndsWith("concreteBase1", StringComparison.Ordinal));
            var full = CraftKg();
            var fullParts = PartsKg();
            Run(10);
            Assert.Equal(full, CraftKg(), 6); // negative control: nothing happens to the mass while nothing is taken
            session.EvaStartsOnLadder = false;
            Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
            Run(80);
            Assert.True(session.PersonUsesExternalInventory, "the person has no KIS backpack");
            Assert.Equal(full, CraftKg(), 1); // the person's leaving takes the crew mass off the craft's seat part, not the cargo: the craft is controlled by nobody now
            var fullAfterEva = CraftKg();
            var fullContainerAfterEva = ContainerKg();
            var personBare = PersonKg();
            var kerbal = provider.KisFlightKerbalId();
            Assert.NotNull(kerbal);
            _out.WriteLine($"craft {fullAfterEva:0.0} kg (parts {PartsKg():0.0}), container {fullContainerAfterEva:0.0} kg, person {personBare:0.0} kg");

            // The person takes the item out of the container (KIS's own drop) and the craft is 300 kg lighter, in its inventory and in its part, the centre of mass follows.
            Run(1);
            var comBefore = ComY();
            var slot = int.Parse(provider.KisFlightItems(containerId).First(l => l.EndsWith("concreteBase1", StringComparison.Ordinal)).Split('=')[0], System.Globalization.CultureInfo.InvariantCulture);
            var refused = provider.KisFlightDrop(containerId, slot, n => catalogue.TryGet(n, out var d) ? d : null, out var info, out _);
            _out.WriteLine("drop: " + (refused ?? "dropped") + "; " + info);
            Assert.Null(refused);
            Run(5);
            _out.WriteLine($"after the drop: craft {CraftKg():0.0} kg, container {ContainerKg():0.0} kg, person {PersonKg():0.0} kg");
            Assert.Equal(fullAfterEva - 300.0, CraftKg(), 1);
            Assert.Equal(fullContainerAfterEva - 300.0, ContainerKg(), 1);
            Assert.Equal(PartsKg(), CraftKg() - (fullAfterEva - fullParts), 1); // the parts and the inventory agree
            var comAfter = ComY();
            Assert.True(System.Math.Abs(comAfter - comBefore) > 1e-3, $"the centre of mass did not move when the cargo left ({comBefore} to {comAfter})");

            // The person takes it into the backpack: the person weighs it, the craft stays light.
            var pick = provider.KisFlightPickBack(kerbal!, out var pickInfo);
            _out.WriteLine("pick back into the backpack: " + (pick ?? "taken") + "; " + pickInfo);
            Assert.Null(pick);
            Run(200);
            _out.WriteLine($"carrying: craft {CraftKg():0.0} kg, person {PersonKg():0.0} kg, backpack [{string.Join(", ", provider.KisFlightItems(kerbal!))}]");
            Assert.Equal(personBare + 300.0, PersonKg(), 1);
            Assert.Equal(fullAfterEva - 300.0, CraftKg(), 1);

            // It goes back: out of the backpack and into the container, the person is light again and the craft has its weight back.
            var backpackSlot = int.Parse(provider.KisFlightItems(kerbal!).First(l => l.EndsWith("concreteBase1", StringComparison.Ordinal)).Split('=')[0], System.Globalization.CultureInfo.InvariantCulture);
            var dropped = provider.KisFlightDrop(kerbal!, backpackSlot, n => catalogue.TryGet(n, out var d) ? d : null, out var dropInfo, out _);
            _out.WriteLine("drop from the backpack: " + (dropped ?? "dropped") + "; " + dropInfo);
            Assert.Null(dropped);
            Run(5);
            Assert.Equal(personBare, PersonKg(), 1);
            var putBack = provider.KisFlightPickBack(containerId, out var putInfo);
            _out.WriteLine("put into the container: " + (putBack ?? "taken") + "; " + putInfo);
            Assert.Null(putBack);
            Run(200);
            _out.WriteLine($"stored again: craft {CraftKg():0.0} kg, container {ContainerKg():0.0} kg, person {PersonKg():0.0} kg");
            Assert.Equal(fullAfterEva, CraftKg(), 1);
            Assert.Equal(fullContainerAfterEva, ContainerKg(), 1);
            Assert.Equal(personBare, PersonKg(), 1);
            foreach (var e in exceptions)
                _out.WriteLine("exception: " + e);
            Assert.Empty(exceptions);
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }
}
