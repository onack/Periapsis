// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using UnityEngine;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2131: a stock container's pylon dragged out over the world lies on the ground as a free item (a one-part Debris vessel of the session). With KIS and KAS loaded it must be an ordinary part
/// of the flight to KIS: a flight part with the item's module, and KIS's own release path (the one a grab and a drop into the backpack end in) takes it into the person's backpack and the world
/// part is consumed. Run through the mods' own DLLs (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KisGroundItemTests
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "KIS", "KAS" };

    private readonly ITestOutputHelper _out;

    public KisGroundItemTests(ITestOutputHelper output) => _out = output;

    private const string Craft =
        "ship = Stock Container\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod_v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n"
        + "PART\n{\n\tpart = cargoContainer_101\n\tpos = 0,-1.2,0\n\trot = 0,0,0,1\n\tistg = 0\n"
        + "\tMODULE\n\t{\n\t\tname = ModuleInventoryPart\n\t\tSTOREDPARTS\n\t\t{\n\t\t\tSTOREDPART\n\t\t\t{\n\t\t\t\tslotIndex = 0\n\t\t\t\tpartName = KAS.PortPylon\n\t\t\t\tquantity = 1\n\t\t\t\tstackCapacity = 1\n\t\t\t}\n\t\t}\n\t}\n}\n\n";

    [ModFact("KIS", "KAS")]
    public void The_pylon_dropped_out_of_a_stock_container_is_a_part_KIS_takes_into_the_backpack()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(root, new[] { "KIS", "KAS" })
        {
            Log = (k, t) =>
            {
                if (k == "Exception")
                {
                    exceptions.Add(t);
                    _out.WriteLine("  exception: " + string.Join(" | ", t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4)));
                }
            },
        };
        ExternalModules.Provider = provider;
        try
        {
            var data = InstallData.Read(root);
            var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-2131-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var craftPath = Path.Combine(dir, "stock-container.craft");
            File.WriteAllText(craftPath, Craft);
            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craftPath, Data = data, SpawnOnPad = true }).Session!;
            void Run(int steps)
            {
                for (var i = 0; i < steps; i++)
                    session.Step(0.02);
            }
            Run(10);
            session.EvaStartsOnLadder = false;
            Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
            Run(80);
            Assert.True(session.EvaOnGround, "the person is not on the ground");
            Assert.True(session.PersonUsesExternalInventory, "the person has no KIS backpack");

            var craft = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Craft && session.World.Vessels[i].AssemblyParts!.Any(p => p.PartName == "cargoContainer"));
            var container = session.World.Vessels[craft].AssemblyParts!.First(p => p.PartName == "cargoContainer").PartInstanceId;
            Assert.Null(session.PlaceEvaNearPart(craft, container));
            var row = session.InventoryRowOf(craft, container)!;
            var slot = row.Cells.FirstOrDefault(c => c.PartName is not null).Index;
            _out.WriteLine("container cells: " + string.Join(", ", row.Cells.Select(c => c.PartName ?? "-")));
            Assert.Contains(row.Cells, c => c.PartName is not null);

            // The drop over the world: the pylon lies on the ground in front of the person.
            Assert.Null(session.ExecuteAction(craft, container, DemoFreePlaySession.ActionInvPlace + craft + ":" + container + ":" + slot));
            Run(30);
            Assert.Equal(1, session.WorldItemCount);
            var item = Enumerable.Range(1, session.World.Vessels.Count - 1).First(i => session.IsWorldItem(i));
            var itemPart = session.World.Vessels[item].AssemblyParts![0];
            var flightPart = provider.FlightPartsOfVessels().FirstOrDefault(p => p.PartId == itemPart.PartInstanceId);
            _out.WriteLine($"item {itemPart.PartName} {itemPart.PartInstanceId}: flight part {(flightPart.Part is null ? "none" : flightPart.Part.name + " with modules " + string.Join(",", flightPart.Part.Modules.Cast<PartModule>().Select(m => m.GetType().Name)))}");
            // To KIS it is an ordinary part of the flight: a stand-in part with its module (KAS's link target) and KIS's own item module.
            Assert.NotNull(flightPart.Part);
            Assert.Contains(flightPart.Part.Modules.Cast<PartModule>(), m => m.GetType().Name == "KASLinkTargetBase");

            // KIS's release path (what ends a grab with a drop on the backpack) takes it into the person's backpack, and the world part is consumed.
            var kerbal = provider.KisFlightKerbalId();
            Assert.NotNull(kerbal);
            var before = provider.KisFlightItems(kerbal!).Count;
            var person = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Eva);
            var personKgBefore = session.World.Vessels[person].Inventory!.DryMassKg;
            Assert.NotNull(provider.KisFlightPickBack(kerbal!, out _, "no-such-part")); // negative control: a part that is not in the flight is not taken
            var refused = provider.KisFlightPickBack(kerbal!, out var info, itemPart.PartInstanceId);
            _out.WriteLine("pick back: " + (refused ?? "taken") + "; " + info);
            Assert.Null(refused);
            Run(200);
            var after = provider.KisFlightItems(kerbal!);
            _out.WriteLine("backpack: [" + string.Join(", ", after) + "]; exceptions " + exceptions.Count);
            Assert.Equal(before + 1, after.Count);
            // A person carrying the item weighs it (kilograms; the backpack's contents are added to the person's dry mass).
            Assert.True(session.World.Vessels[person].Inventory!.DryMassKg > personKgBefore + 1.0, $"the person weighs {personKgBefore} kg before and {session.World.Vessels[person].Inventory!.DryMassKg} kg carrying the item");
            Assert.Contains(after, l => l.EndsWith("=KAS_PortPylon", StringComparison.Ordinal) || l.EndsWith("=KAS.PortPylon", StringComparison.Ordinal));
            Assert.Empty(exceptions);
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>
    /// KIS's attach mode on the ground (a click with the pointer over the terrain and an item in hand) makes the part where the pointer stood, lands its vessel and joins
    /// the part to the world; it never places the vessel again as a drop does. The part was left in the stand-in alone and the item that left the backpack vanished.
    /// It must be a part the flight holds, near the pointer and at rest on the surface.
    /// </summary>
    [ModFact("KIS", "KAS")]
    public void An_item_attached_to_the_ground_by_KIS_is_a_part_the_flight_holds_at_the_pointer_and_stays_there()
    {
        var root = ModTier.RootRequired(Needs);
        var data = InstallData.Read(root);
        var catalogue = data.Parts.OrThrow().Value!;
        var baseDefinition = catalogue.TryGet("kis_concreteBase1", out var b) ? b! : throw new Exception("no kis_concreteBase1");
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content("KIS", "KAS"), CorpusCopy.Folders(new[] { "KIS", "KAS" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(string.Join(" | ", t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4))); },
        };
        ExternalModules.Provider = provider;
        try
        {
            var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-kisstatic-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var craftPath = Path.Combine(dir, "pod.craft");
            File.WriteAllText(craftPath, "ship = Static\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = mk1pod_v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n"
                + "PART\n{\n\tpart = cargoContainer_101\n\tpos = 0,-1.2,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n");
            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craftPath, Data = data, SpawnOnPad = true }).Session!;
            void Run(int steps)
            {
                for (var i = 0; i < steps; i++)
                    session.Step(0.02);
            }
            Run(10);
            session.EvaStartsOnLadder = false;
            Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
            Run(80);
            var kerbal = provider.KisFlightKerbalId() ?? throw new Exception("no person with an inventory");
            // The base is too big for the backpack: it lies in the cargo container (the owner's save keeps it there).
            var container = provider.FlightPartsOfVessels().First(p => p.Part != null && p.Part.name.StartsWith("cargoContainer", StringComparison.Ordinal)).PartId;
            var slot = provider.KisFlightGiveItem(container, baseDefinition);
            Assert.True(slot >= 0, provider.KisFlightGiveNote);
            var ground = provider.KisFlightGroundPointNear(kerbal, 1.6f) ?? throw new Exception("no ground point near the person");

            Assert.Null(provider.KisFlightStaticAttach(container, slot, new Vector3(ground.X, ground.Y, ground.Z), Quaternion.identity));
            Run(30);
            _out.WriteLine("made parts: " + string.Join(" ; ", provider.KisFlightMadeParts()));
            var person = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == VesselKind.Eva);
            var anchors = Enumerable.Range(0, session.World.Vessels.Count).Where(i => session.World.Vessels[i].AssemblyParts is { } ps && ps.Any(p => p.PartName == "kis_concreteBase1")).ToList();
            Assert.Single(anchors);
            Assert.True(session.TryVesselInertialPosition(person, out var personAt));
            Assert.True(session.TryVesselInertialPosition(anchors[0], out var anchorAt));
            var apart = (anchorAt - personAt).Magnitude;
            _out.WriteLine($"anchor {apart:0.000} m from the person");
            Assert.InRange(apart, 0.5, 3.0);
            Assert.DoesNotContain(provider.KisFlightItems(container), l => l.StartsWith(slot + "=", StringComparison.Ordinal));
            Assert.Contains(provider.FlightPartsOfVessels(), p => p.Part != null && p.Part.name.Replace('.', '_') == "kis_concreteBase1");
            // It stays where it was put: a static part, not sliding or falling.
            Run(300);
            // (the inertial frame turns with the planet: the person, standing on the ground, is the reference)
            Assert.True(session.TryVesselInertialPosition(person, out var personLater));
            Assert.True(session.TryVesselInertialPosition(anchors[0], out var later));
            var apartLater = (later - personLater).Magnitude;
            Assert.True(System.Math.Abs(apartLater - apart) < 0.1, $"the anchor was {apart:0.000} m from the person and is {apartLater:0.000} m 6 s later");
            // The part the flight holds now (its own host for the vessel the sim made) is still one KIS attached to the ground: KIS's grab and detach read that from the item's module,
            // and a fresh module said it was free, so the base could not be picked up again.
            var anchorId = provider.FlightPartsOfVessels().First(p => p.Part != null && p.Part.name.Replace('.', '_') == "kis_concreteBase1").PartId;
            _out.WriteLine("hold: " + provider.KisFlightPartHold(anchorId));
            Assert.StartsWith("staticAttached True", provider.KisFlightPartHold(anchorId));
            Assert.Empty(exceptions);
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }

    /// <summary>A flight container holds an item from a saved craft: the same fresh-session prefab need as the editor's (the item's icon model).</summary>
    [ModFact("KIS", "KAS")]
    public void A_flight_container_holding_a_saved_item_opens_its_window_in_a_fresh_session_with_the_items_volume()
    {
        var root = ModTier.RootRequired(Needs);
        var data = InstallData.Read(root);
        var catalogue = data.Parts.OrThrow().Value!;
        var container = catalogue.TryGet("cargoContainer", out var c) ? c! : throw new Exception("no cargoContainer");
        var item = catalogue.TryGet("kis_concreteBase1", out var b) ? b! : throw new Exception("no kis_concreteBase1");
        // A craft is saved by one session (the editor puts the item in) ...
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
        _out.WriteLine(craftText);
        // ... and flown by another (a fresh world: the item's part was never built there).
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content("KIS", "KAS"), CorpusCopy.Folders(new[] { "KIS", "KAS" }, out var pluginRoot2), pluginRoot2)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(string.Join(" | ", t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4))); },
        };
        ExternalModules.Provider = provider;
        try
        {
            var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-kisitem-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var craftPath = Path.Combine(dir, "held.craft");
            File.WriteAllText(craftPath, craftText);
            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craftPath, Data = data, SpawnOnPad = true }).Session!;
            for (var i = 0; i < 10; i++)
                session.Step(0.02);
            var part = provider.FlightPartsOfVessels().First(p => p.Part.name.StartsWith("cargoContainer", StringComparison.Ordinal));
            var held = provider.KisFlightItems(part.PartId);
            _out.WriteLine("held: " + string.Join(", ", held));
            Assert.Contains(held, l => l.EndsWith("concreteBase1", StringComparison.Ordinal));
            provider.KisFlightOpenWindow(part.PartId);
            for (var i = 0; i < 5; i++)
                session.Step(0.02);
            var window = provider.GuiWindows().FirstOrDefault(w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal) && w.Id != Periapsis.ModHost.Native.Gui.GuiRecorder.ScreenWindowId);
            var text = window is null ? "" : string.Join(" | ", window.Elements.Select(e => e.Text).Where(t => !string.IsNullOrEmpty(t)));
            _out.WriteLine("window: " + text);
            foreach (var e in exceptions)
                _out.WriteLine("exception: " + e);
            Assert.Empty(exceptions);
            Assert.NotNull(window);
            var volume = double.Parse(System.Text.RegularExpressions.Regex.Match(text, @"Volume: (\d+) L").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(volume, 380, 420);
            // The window shows the part's mass with its contents (the container's 150 kg and the item's 300 kg) and its cost with them (the container's 600, the item's 300),
            // the editor's numbers (negative control: without the per-step mass update the flight read "Mass: 150 kg").
            Assert.Contains("Mass: 450 kg", text);
            Assert.Contains("Cost: √ 900.00", text);
            // The vessel in the sim weighs the item: the same craft without it is 300 kg lighter (kilograms, ResourceInventory).
            var withItemKg = session.PrimaryInventory!.DryMassKg;
            var emptyPath = Path.Combine(dir, "empty.craft");
            File.WriteAllText(emptyPath, craftText.Substring(0, craftText.IndexOf("\tpart = cargoContainer_101", StringComparison.Ordinal)) + "\tpart = cargoContainer_101\n\tpos = 0,-1.2,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n");
            var empty = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = emptyPath, Data = data, SpawnOnPad = true }).Session!;
            Assert.Equal(300.0, withItemKg - empty.PrimaryInventory!.DryMassKg, 1);
        }
        finally
        {
            ExternalModules.Provider = null;
        }
    }
}
