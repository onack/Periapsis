// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Data.Content;
using Periapsis.Testing;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// A part grabbed in the world with a click is carried by KIS's placement pointer. A click on the person's inventory window with it in the pointer is the window's
/// click: KIS's own slot handler stores the part (a Kerbal Attachment System part, a socket, here), and the pointer does not place it in the world (its press would
/// have been a placement click, "too far from target" from behind the window). Run through the mods' own DLLs (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KisCarryClickTests
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "KIS", "KAS" };

    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly ITestOutputHelper _out;

    public KisCarryClickTests(ITestOutputHelper output) => _out = output;

    private static bool PointerRunning(Type pointer) => pointer.GetProperty("isRunning", Static)?.GetValue(null) is true;

    [ModFact("KIS", "KAS")]
    public void A_click_on_the_persons_window_stores_the_part_the_pointer_carries() => StoreByClick("KAS.JS1", gHeld: false, holdFrames: 1);

    [ModFact("KIS", "KAS")]
    public void A_click_on_the_persons_window_with_one_more_cable_bracing_in_the_pack_makes_a_stack_of_two() => StoreByClick("KAS.PCB1", gHeld: true, holdFrames: 3, alreadyHeld: 1);

    [ModFact("KIS", "KAS")]
    public void A_second_click_at_once_on_the_same_slot_stores_one_cable_bracing() => StoreByClick("KAS.PCB1", gHeld: true, holdFrames: 1, secondClicks: 1);

    [ModFact("KIS", "KAS")]
    public void A_click_with_G_let_go_at_the_press_stores_one_cable_bracing() => StoreByClick("KAS.PCB1", gHeld: true, holdFrames: 3, gAtRelease: false);

    [ModFact("KIS", "KAS")]
    public void A_click_with_G_pressed_after_the_press_stores_one_cable_bracing() => StoreByClick("KAS.PCB1", gHeld: false, holdFrames: 3, gAtRelease: true);

    [ModFact("KIS", "KAS")]
    public void A_quick_click_with_G_held_stores_one_cable_bracing() => StoreByClick("KAS.PCB1", gHeld: true, holdFrames: 0);

    [ModFact("KIS", "KAS")]
    public void A_click_held_for_a_while_with_G_held_stores_one_cable_bracing() => StoreByClick("KAS.PCB1", gHeld: true, holdFrames: 15);

    // Plan 2218: three more rows of the same click were cut (a second click two frames later, G held for a one-frame click, the cable bracing with
    // no G): the rows above cover each input they varied.

    /// <summary>
    /// Grabs <paramref name="partName"/> from the ground into KIS's pointer and clicks the person's empty slot. Exactly one item must end in the inventory
    /// (a stack counts by its quantity) and the part on the ground must be consumed once.
    /// </summary>
    private void StoreByClick(string partName, bool gHeld, int holdFrames, bool? gAtRelease = null, int alreadyHeld = 0, int secondClicks = 0, int framesBetweenClicks = 0)
    {
        var root = ModTier.RootRequired(Needs);
        var data = InstallData.Read(root);
        var catalogue = data.Parts.OrThrow().Value!;
        PartDefinition? Lookup(string n) => catalogue.TryGet(n, out var d) ? d : null;
        var socket = Lookup(partName) ?? Lookup(partName.Replace('.', '_')) ?? throw new Exception("no " + partName + " in the catalogue");
        var heldKeys = gHeld ? new[] { "G" } : Array.Empty<string>();
        var releaseKeys = (gAtRelease ?? gHeld) ? new[] { "G" } : Array.Empty<string>();
        var itemName = partName.Replace('.', '_');
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content("KIS", "KAS"), CorpusCopy.Folders(new[] { "KIS", "KAS" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k == "Exception") exceptions.Add(string.Join(" | ", t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4))); },
        };
        ExternalModules.Provider = provider;
        try
        {
            var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-kiscarry-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var craftPath = Path.Combine(dir, "pod.craft");
            File.WriteAllText(craftPath, "ship = Carry\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = mk1pod_v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n");
            var session = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craftPath, Data = data, SpawnOnPad = true }).Session!;
            void Run(int steps)
            {
                for (var i = 0; i < steps; i++)
                {
                    session.Step(0.02);
                    provider.GuiPass();
                }
            }

            Run(10);
            session.EvaStartsOnLadder = false;
            Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
            Run(80);
            Assert.True(session.PersonUsesExternalInventory, "the person has no KIS backpack");
            var kerbal = provider.KisFlightKerbalId() ?? throw new Exception("no person with an inventory");
            var slot = provider.KisFlightGiveItem(kerbal, socket);
            for (var i = 0; i < alreadyHeld; i++)
                Assert.True(provider.KisFlightGiveItem(kerbal, socket) >= 0, "the extra " + partName + " was not added");
            _out.WriteLine("before the drop: " + string.Join(" ; ", provider.KisFlightItems(kerbal)) + "; count " + provider.KisFlightItemCount(kerbal, itemName));
            Assert.True(slot >= 0, provider.KisFlightGiveNote);
            Assert.Null(provider.KisFlightDrop(kerbal, slot, Lookup, out var dropInfo, out _));
            _out.WriteLine("after the drop: " + string.Join(" ; ", provider.KisFlightItems(kerbal)) + "; count " + provider.KisFlightItemCount(kerbal, itemName));
            Run(5);
            var ground = provider.KisFlightDroppedPart() ?? throw new Exception("nothing on the ground: " + dropInfo);
            if (alreadyHeld == 0)
                Assert.DoesNotContain(provider.KisFlightItems(kerbal), l => l.StartsWith(slot + "=", StringComparison.Ordinal));

            var kis = NativeModLoadContext.LiveAssembly("KIS")!;
            var pointer = kis.GetType("KIS.KISAddonPointer")!;
            var pickup = kis.GetType("KIS.KISAddonPickup")!;
            var addon = pickup.GetField("instance", Static)!.GetValue(null)!;
            Part? Dragged() => pickup.GetField("draggedPart", Static)!.GetValue(null) as Part;

            // KIS's own end of a grab click: the part is dropped into its placement pointer.
            provider.KisFlightOpenWindow(kerbal);
            Run(5);
            var window = provider.GuiWindows().Single(w => w.Owner.EndsWith("ModuleKISInventory", StringComparison.Ordinal) && !w.Screen);
            var drop = pickup.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .First(m => m.Name == "Drop" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(Part));
            drop.Invoke(addon, new object?[] { ground, null });
            Run(2);
            Assert.True(PointerRunning(pointer), "KIS's placement pointer did not start for the carried part");

            // The press is on an empty slot of the window (the window's own click): the pointer is stopped and the carried part is the dragged part again.
            var empty = window.Elements.Where(e => e.Width == 50 && e.Height == 50 && e.Kind == ExternalGuiKind.Box).OrderBy(e => e.Y).ThenBy(e => e.X).First();
            var x = window.X + empty.X + empty.Width / 2;
            var y = window.Y + empty.Y + empty.Height / 2;
            // The head's own order within a frame: the window layer's input first (a GUI event is handled where it arrives), then the frame's Input with the physical buttons.
            provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Press, "", x - window.X, y - window.Y, "", window.Id, window.Owner, 0));
            provider.Input(new ExternalKeyState(heldKeys, x, y, 0) { PointerOverUi = true, PressedMouseButtons = 1 });
            Assert.False(PointerRunning(pointer), "the press on the window went to KIS's placement pointer");
            Assert.Equal(ground, Dragged());
            Run(holdFrames);
            provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Press, "", x - window.X, y - window.Y, "up", window.Id, window.Owner, 0));
            provider.Input(new ExternalKeyState(releaseKeys, x, y, 0) { PointerOverUi = true, PressedMouseButtons = 0 });
            for (var again = 0; again < secondClicks; again++)
            {
                // A second click on the same slot before the next physics tick: the part is still in KIS's hand until its fixed update ends the drag.
                Run(framesBetweenClicks);
                provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Press, "", x - window.X, y - window.Y, "", window.Id, window.Owner, 0));
                provider.Input(new ExternalKeyState(heldKeys, x, y, 0) { PointerOverUi = true, PressedMouseButtons = 1 });
                Run(holdFrames);
                provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Press, "", x - window.X, y - window.Y, "up", window.Id, window.Owner, 0));
                provider.Input(new ExternalKeyState(releaseKeys, x, y, 0) { PointerOverUi = true, PressedMouseButtons = 0 });
            }
            Run(40);
            _out.WriteLine("person's items: " + string.Join(" ; ", provider.KisFlightItems(kerbal)) + "; count " + provider.KisFlightItemCount(kerbal, itemName));
            Assert.Contains(provider.KisFlightItems(kerbal), l => l.EndsWith(itemName, StringComparison.Ordinal));
            Assert.Equal(alreadyHeld + 1, provider.KisFlightItemCount(kerbal, itemName));
            Assert.True(ground == null, "the part on the ground was not consumed");
            foreach (var e in exceptions)
                _out.WriteLine("exception: " + e);
            Assert.Empty(exceptions);
        }
        finally
        {
            provider.Input(new ExternalKeyState(Array.Empty<string>(), 0, 0, 0));
            ExternalModules.Provider = null;
        }
    }
}
