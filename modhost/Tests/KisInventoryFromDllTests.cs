// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using UnityEngine;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>A test that needs the Kerbal Inventory System copy (<c>PERIAPSIS_MOD_CORPUS</c>, an install root holding <c>GameData/KIS/Plugins</c>); skipped without it.</summary>
public sealed class KisCorpusFactAttribute : FactAttribute
{
    public KisCorpusFactAttribute()
    {
        if (KasFromDllTests.ModRoot() is null)
            Skip = "no KIS copy; set PERIAPSIS_MOD_CORPUS to an install root with GameData/KAS/Plugins (the KIS DLLs are read from GameData/KIS)";
    }
}

/// <summary>
/// Plan 1871: a Kerbal Inventory System container opens its inventory from the part window's button. Before the stand-ins were completed the press
/// threw (the variant getter, the icon's material and variant calls, the crew seat field), and the window's method failed on every frame, so no
/// slot was drawn.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KisInventoryFromDllTests
{
    private readonly ITestOutputHelper _out;

    public KisInventoryFromDllTests(ITestOutputHelper output) => _out = output;

    [KisCorpusFact]
    public void Kis_container_opens_its_inventory_from_the_part_button_without_exceptions()
    {
        var root = KasFromDllTests.ModRoot()!;
        var gameData = Path.Combine(root, "GameData");
        var loader = NativeModLoader.Load(gameData, "KIS");
        var data = BootstrapData.Fresh(root, parallel: false);
        var world = new NativeWorld(null, null, ConfigDatabase.ForInstall(root));
        var exceptions = new List<string>();
        world.Runtime.LogSink = (kind, text) =>
        {
            if (kind == Periapsis.ModHost.Native.Engine.LogKind.Exception)
            {
                exceptions.Add(text);
                _out.WriteLine("  exception: " + text.Split('\n')[0].Trim());
            }
        };
        world.Mirror(new VesselView("Home", true, 70000, Vessel.Situations.PRELAUNCH, 70, 0, 0, "LaunchPad", ""));
        var once = new HashSet<Type>();
        loader.StartAddons(KSPAddon.Startup.Instantly, once);
        loader.StartAddons(KSPAddon.Startup.MainMenu, once);
        world.Tick(0.02);

        // KIS_Container2 has internal access, so the inventory opens with the probe's kerbal outside (KIS_Container1 has none and refuses).
        var definition = data.Parts.Value!.ByName["KIS_Container2"];
        var host = NativePartHost.Create(world, definition, n => loader.Resolve(n, force: true), 500, new List<(string, double)>(), PartModule.StartState.PreLaunch);
        world.Tick(0.02);
        var module = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
        Assert.False((bool)module.GetType().GetProperty("showGui")!.GetValue(module)!);

        module.Events["ToggleInventoryEvent"].Invoke();
        world.Tick(0.02);
        world.Tick(0.02);
        var shown = (bool)module.GetType().GetProperty("showGui")!.GetValue(module)!;
        _out.WriteLine($"showGui after the press: {shown}; exceptions while it opened: {exceptions.Count}");
        Assert.True(shown);
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 1934: KIS snapshots an item's prefab when the item is added (<c>PartNodeUtils.PartSnapshot</c>), and each module of the prefab goes through
    /// <c>CleanupFieldsInModule</c>. A module whose check throws is logged as "setup improperly ... Drop it!" and removed (the three warnings of plan 1931's
    /// run). This calls that check on each module of an item's prefab directly, so the exception that the caller's catch swallows is named.
    /// </summary>
    [KisCorpusFact]
    public void Kis_item_prefab_modules_pass_the_setup_check_without_an_exception()
    {
        var root = KasFromDllTests.ModRoot()!;
        var gameData = Path.Combine(root, "GameData");
        var loader = NativeModLoader.Load(gameData, "KIS");
        var data = BootstrapData.Fresh(root, parallel: false);
        var world = new NativeWorld(null, null, ConfigDatabase.ForInstall(root));
        var lines = new List<string>();
        world.Runtime.LogSink = (kind, text) =>
        {
            if (kind != Periapsis.ModHost.Native.Engine.LogKind.Info)
                lines.Add(kind + ": " + text.Split('\n')[0].Trim());
        };
        world.Mirror(new VesselView("Home", true, 70000, Vessel.Situations.PRELAUNCH, 70, 0, 0, "LaunchPad", ""));
        var once = new HashSet<Type>();
        loader.StartAddons(KSPAddon.Startup.Instantly, once);
        loader.StartAddons(KSPAddon.Startup.MainMenu, once);
        world.Tick(0.02);

        var definition = data.Parts.Value!.ByName["KIS_wrench"];
        var host = NativePartHost.Create(world, definition, n => loader.Resolve(n, force: true), 500, new List<(string, double)>(), PartModule.StartState.PreLaunch);
        world.Tick(0.02);
        var prefab = PartLoader.getPartInfoByName(definition.Name)?.partPrefab ?? PartLoader.getPartInfoByName(definition.Name.Replace('.', '_'))?.partPrefab;
        _out.WriteLine($"host part {host.Part.name}; prefab {(prefab is null ? "none" : prefab.name)}; modules {(prefab is null ? 0 : prefab.Modules.Count)}");
        Assert.NotNull(prefab);

        // KIS's own type, found in the loaded assembly (the test project does not reference the mod).
        var kis = NativeModLoadContext.LiveAssembly("KIS")!;
        var impl = kis.GetType("KISAPIv1.PartNodeUtilsImpl", throwOnError: true)!;
        var cleanup = impl.GetMethod("CleanupFieldsInModule", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance)!;
        var target = cleanup.IsStatic ? null : Activator.CreateInstance(impl);
        var failures = new List<string>();
        foreach (var module in prefab!.Modules.Cast<PartModule>().Where(m => m != null).ToList())
        {
            try
            {
                cleanup.Invoke(target, new object[] { module });
            }
            catch (System.Reflection.TargetInvocationException e)
            {
                var inner = e.InnerException ?? e;
                failures.Add($"{module.GetType().Name} on {prefab.name}: {inner.GetType().Name}: {inner.Message.Split('\n')[0]} at {NativeModuleProvider.FaultSite(inner)}");
            }
        }
        foreach (var f in failures)
            _out.WriteLine("  " + f);
        foreach (var l in lines.Where(l => l.Contains("setup improperly", StringComparison.Ordinal)))
            _out.WriteLine("  log: " + l);
        Assert.Empty(failures);
    }

    /// <summary>
    /// Plan 1959: a kerbal's stand-in part carries KIS's inventory module with invType 2 (the write <c>KISAddonConfig.UpdateEvaPrefab</c> makes), so the
    /// module is the kerbal's inventory that Drop and Equip are offered for (plan 1956). Built the way the provider builds a kerbal (the extra module node,
    /// the start hook), and it starts with no exception.
    /// </summary>
    [KisCorpusFact]
    public void Kis_kerbal_stand_in_has_an_inventory_of_type_2_without_exceptions()
    {
        var root = KasFromDllTests.ModRoot()!;
        var gameData = Path.Combine(root, "GameData");
        var loader = NativeModLoader.Load(gameData, "KIS");
        var data = BootstrapData.Fresh(root, parallel: false);
        var world = new NativeWorld(null, null, ConfigDatabase.ForInstall(root));
        var exceptions = new List<string>();
        world.Runtime.LogSink = (kind, text) =>
        {
            if (kind == Periapsis.ModHost.Native.Engine.LogKind.Exception)
                exceptions.Add(text);
        };
        world.Mirror(new VesselView("Home", true, 70000, Vessel.Situations.PRELAUNCH, 70, 0, 0, "LaunchPad", ""));
        var once = new HashSet<Type>();
        loader.StartAddons(KSPAddon.Startup.Instantly, once);
        loader.StartAddons(KSPAddon.Startup.MainMenu, once);
        world.Tick(0.02);

        Type? Resolve(string n) => loader.Resolve(n, force: true);
        var definition = data.Parts.Value!.ByName["kerbalEVA"];
        var host = NativePartHost.Create(world, definition, Resolve, 501, new List<(string, double)>(), PartModule.StartState.PreLaunch,
            null, null, null, NativeModuleProvider.KerbalExtraModules(definition, Resolve), NativeModuleProvider.KerbalBeforeStart(definition));
        world.Tick(0.02);
        var module = host.Modules.Select(x => x.Module).FirstOrDefault(m => m.GetType().Name == "ModuleKISInventory");
        Assert.NotNull(module);
        var invType = module!.GetType().GetField("invType", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(module);
        _out.WriteLine($"kerbal stand-in {host.Part.name}: ModuleKISInventory invType {invType} ({Convert.ToInt32(invType)}); exceptions while it started {exceptions.Count}");
        foreach (var e in exceptions)
            _out.WriteLine("  exception: " + string.Join("\n    ", e.Split('\n').Take(6)));        Assert.Equal(2, Convert.ToInt32(invType));
        Assert.Empty(exceptions);
    }

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private static object? Read(object target, string member) =>
        target.GetType().GetField(member, Any)?.GetValue(target) ?? target.GetType().GetProperty(member, Any)?.GetValue(target);

    /// <summary>Everything a kerbal stand-in needs, built as the provider builds one: the stock module as its stand-in class, the settings nodes, the crew hook.</summary>
    private sealed class KerbalFixture
    {
        public required NativeWorld World;
        public required NativeModLoader Loader;
        public required Periapsis.Data.Parts.PartDefinition Kerbal;
        public required Periapsis.Data.Parts.PartDefinition Wrench;
        public required string GameData;
        public readonly List<string> Exceptions = new();

        public Type? Resolve(string n) => n == "KerbalEVA" ? typeof(KerbalEVA) : Loader.Resolve(n, force: true);

        public static KerbalFixture Make()
        {
            var root = KasFromDllTests.ModRoot()!;
            var gameData = Path.Combine(root, "GameData");
            var loader = NativeModLoader.Load(gameData, "KIS");
            var data = BootstrapData.Fresh(root, parallel: false);
            var world = new NativeWorld(null, null, ConfigDatabase.ForInstall(root));
            var fixture = new KerbalFixture { World = world, Loader = loader, Kerbal = data.Parts.Value!.ByName["kerbalEVA"], Wrench = data.Parts.Value!.ByName["KIS_wrench"], GameData = gameData };
            world.Runtime.LogSink = (kind, text) =>
            {
                if (kind == Periapsis.ModHost.Native.Engine.LogKind.Exception)
                    fixture.Exceptions.Add(text);
            };
            world.Mirror(new VesselView("Home", true, 70000, Vessel.Situations.PRELAUNCH, 70, 0, 0, "LaunchPad", ""));
            var once = new HashSet<Type>();
            loader.StartAddons(KSPAddon.Startup.Instantly, once);
            loader.StartAddons(KSPAddon.Startup.MainMenu, once);
            world.Tick(0.02);
            // The wrench's host registers its prefab, the part the items are made from.
            NativePartHost.Create(world, fixture.Wrench, fixture.Resolve, 500, new List<(string, double)>(), PartModule.StartState.PreLaunch);
            world.Tick(0.02);
            return fixture;
        }

        public NativePartHost MakeKerbal(uint flightId, Periapsis.Sim.World.ExternalEvaState eva, IReadOnlyList<ConfigNode>? saved = null)
        {
            var host = NativePartHost.Create(World, Kerbal, Resolve, flightId, new List<(string, double)>(), PartModule.StartState.PreLaunch, saved, null, null,
                NativeModuleProvider.KerbalExtraModules(Kerbal, Resolve, node => NativeModuleProvider.KisSettingsNode(GameData, node)),
                NativeModuleProvider.KerbalBeforeStart(Kerbal, eva));
            World.Tick(0.02);
            return host;
        }
    }

    /// <summary>
    /// Plan 2119 slice 1: the kerbal's stand-in part has the pickup module KIS adds beside the inventory (without which the grab mode returns at once), both with the
    /// settings of the install's <c>EvaInventory</c> and <c>EvaPickup</c> nodes (2 x 4 slots, 110 L; 3 m reach, 1 t, no attaching of parts), and the crew record
    /// KIS's inventory start reads (its trait), and the stock module reports the person's state; nothing is thrown.
    /// </summary>
    [KisCorpusFact]
    public void Kis_kerbal_has_the_pickup_module_the_eva_settings_and_a_crew_record_without_exceptions()
    {
        var f = KerbalFixture.Make();
        var eva = new Periapsis.Sim.World.ExternalEvaState("Jebediah Kerman", "Engineer", OnLadder: false, JetpackOn: true, Fuel: 5.0);
        var host = f.MakeKerbal(501, eva);
        var modules = host.Modules.Select(x => x.Module).ToList();
        var pickup = modules.FirstOrDefault(m => m.GetType().Name == "ModuleKISPickup");
        var inventory = modules.First(m => m.GetType().Name == "ModuleKISInventory");
        Assert.NotNull(pickup);
        _out.WriteLine($"pickup: maxDistance {Read(pickup!, "maxDistance")}, grabMaxMass {Read(pickup!, "grabMaxMass")}, allowPartAttach {Read(pickup!, "allowPartAttach")}, "
            + $"allowStaticAttach {Read(pickup!, "allowStaticAttach")}; inventory: {Read(inventory, "slotsX")} x {Read(inventory, "slotsY")}, maxVolume {Read(inventory, "maxVolume")}, "
            + $"invType {Read(inventory, "invType")}, kerbalTrait {Read(inventory, "kerbalTrait")}; exceptions {f.Exceptions.Count}");
        Assert.Equal(3f, Convert.ToSingle(Read(pickup!, "maxDistance")), 3);
        Assert.Equal(1f, Convert.ToSingle(Read(pickup!, "grabMaxMass")), 3);
        Assert.False((bool)Read(pickup!, "allowPartAttach")!);
        Assert.False((bool)Read(pickup!, "allowStaticAttach")!);
        Assert.Equal(2, Convert.ToInt32(Read(inventory, "slotsX")));
        Assert.Equal(4, Convert.ToInt32(Read(inventory, "slotsY")));
        Assert.Equal(110f, Convert.ToSingle(Read(inventory, "maxVolume")), 3);
        Assert.Equal(2, Convert.ToInt32(Read(inventory, "invType")));
        // The start read the first crew member (IL of OnStart, invType 2) and took the trait from it.
        Assert.Equal("Engineer", Read(inventory, "kerbalTrait"));
        Assert.Equal("Jebediah Kerman", host.Part.protoModuleCrew.Single().name);
        Assert.True(host.Part.vessel.isEVA);
        // KIS's grab mode asks the active vessel for a pickup module through this call.
        Assert.Contains(host.Part.vessel.FindPartModulesImplementing<PartModule>(), m => m.GetType().Name == "ModuleKISPickup");
        Assert.Empty(f.Exceptions);
    }

    /// <summary>
    /// Plan 2119 slice 1: the kerbal's inventory with an item in it is saved with the part (<c>OnSave</c>) and a new stand-in made from that saved state has the
    /// item again with the same slot and quantity, as when a person steps out again after boarding.
    /// </summary>
    [KisCorpusFact]
    public void Kis_kerbal_items_come_back_from_the_saved_state_into_a_new_stand_in_part()
    {
        var f = KerbalFixture.Make();
        var eva = new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0);
        var first = f.MakeKerbal(501, eva);
        var inventory = first.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
        var prefab = PartLoader.getPartInfoByName("KIS_wrench")?.partPrefab ?? PartLoader.getPartInfoByName("KIS.wrench")?.partPrefab;
        Assert.NotNull(prefab);
        var add = inventory.GetType().GetMethod("AddItem", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Part), typeof(int), typeof(int) }, null)!;
        add.Invoke(inventory, new object[] { prefab!, 1, 0 });
        var items = (System.Collections.IDictionary)Read(inventory, "items")!;
        Assert.Single(items);
        var saved = first.Save();
        Assert.NotNull(saved);

        var second = f.MakeKerbal(502, eva, saved);
        var again = second.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
        var itemsAgain = (System.Collections.IDictionary)Read(again, "items")!;
        _out.WriteLine($"items after the restore: {itemsAgain.Count}; exceptions {f.Exceptions.Count}");
        Assert.Single(itemsAgain);
        Assert.True(itemsAgain.Contains(0));
        Assert.Equal(1, Convert.ToInt32(Read(itemsAgain[0]!, "quantity")));
        Assert.Equal(2, Convert.ToInt32(Read(again, "invType")));
        Assert.Empty(f.Exceptions);
    }

    /// <summary>
    /// Plan 2119 slice 4: KIS starts its placement pointer for an item only when a pickup module is in reach of the person's own root part, which it measures to the
    /// part's colliders: a person with no collider was never in reach, and the item in hand was never put down (the open placement click of plans 1970 and 1974).
    /// With the capsule the provider gives the person it is in reach.
    /// </summary>
    [KisCorpusFact]
    public void Kis_pickup_reaches_the_person_s_own_part_only_once_it_has_a_collider()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        Input.PeriapsisResetInput();
        InputLockManager.ClearControlLocks();
        var eva = new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0);
        NativePartHost? host = null;
        try
        {
            f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
            host = f.MakeKerbal(501, eva);
            FlightGlobals.fetch.activeVessel = host.Part.vessel;
            for (var i = 0; i < 3; i++)
                f.World.Tick(0.02);
            var inventory = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
            var pickup = KisPickupAddon(inventory);
            Assert.NotNull(pickup);
            var method = pickup!.GetType().GetMethod("GetActivePickupNearest", Any);
            Assert.NotNull(method);
            object? Nearest() => method!.Invoke(pickup, new object?[] { host.Part, false, false, null, null, null });

            Assert.Null(Nearest()); // no collider: the distance is KIS's large default
            NativeModuleProvider.GiveKerbalCollider(host.Part);
            Assert.NotNull(Nearest());
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            Input.PeriapsisResetInput();
            InputLockManager.ClearControlLocks();
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>
    /// The person's helmet, both ways it changes, with KIS's own code loaded: the part window's action (the sim's roster says off and the step's sync writes it to
    /// the model, raising <c>OnHelmetChanged</c>) and KIS's inventory button (a toggle on the module, reported to the host). A listener of KIS's own that answers the
    /// sync with a toggle of its own would be reported as the player's click and put the helmet back, so the helmet "stayed on". Each way flips the helmet and keeps it.
    /// </summary>
    [KisCorpusFact]
    public void Helmet_changes_by_the_part_window_and_by_the_kis_button_stay_as_asked_with_kis_loaded()
    {
        var f = KerbalFixture.Make();
        var previous = KerbalEVA.PeriapsisHelmetToggled;
        var reports = new List<bool>();
        NativePartHost? host = null;
        try
        {
            KerbalEVA.PeriapsisHelmetToggled = (_, on) => reports.Add(on);
            var eva = new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0, Helmet: true);
            host = f.MakeKerbal(501, eva);
            NativeModuleProvider.EnsureKerbalRig(host.Part);
            var module = host.Part.FindModuleImplementing<KerbalEVA>()!;
            for (var i = 0; i < 3; i++)
                f.World.Tick(0.02);
            Assert.True(module.PeriapsisHelmetOn);
            Assert.Empty(reports);

            // (a) The part window's action: the sim's value goes off, the step's sync writes it to the model. Nothing a mod does in answer is a player's toggle.
            for (var i = 0; i < 4; i++)
            {
                NativeModuleProvider.ApplyEvaState(host.Part, eva with { Helmet = false });
                f.World.Tick(0.02);
            }
            _out.WriteLine($"after the part window's action: model helmet {module.PeriapsisHelmetOn}, reports to the host [{string.Join(",", reports)}], exceptions {f.Exceptions.Count}");
            Assert.False(module.PeriapsisHelmetOn);
            Assert.Empty(reports);

            // (b) Back on by the sim, then KIS's button off (the module's toggle, as KIS calls it): reported once, the model stays off while the answer is awaited.
            for (var i = 0; i < 2; i++)
            {
                NativeModuleProvider.ApplyEvaState(host.Part, eva with { Helmet = true });
                f.World.Tick(0.02);
            }
            Assert.True(module.PeriapsisHelmetOn);
            module.ToggleHelmetAndNeckRing(false, false, true, false);
            module.PeriapsisHelmetPending = false; // the flight's answer
            Assert.Equal(new[] { false }, reports);
            NativeModuleProvider.ApplyEvaState(host.Part, eva with { Helmet = false }); // the sim took it off
            f.World.Tick(0.02);
            Assert.False(module.PeriapsisHelmetOn);
            Assert.Equal(new[] { false }, reports);

            // (c) The part window's action again, putting it on.
            for (var i = 0; i < 3; i++)
            {
                NativeModuleProvider.ApplyEvaState(host.Part, eva with { Helmet = true });
                f.World.Tick(0.02);
            }
            Assert.True(module.PeriapsisHelmetOn);
            Assert.Equal(new[] { false }, reports);
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            KerbalEVA.PeriapsisHelmetToggled = previous;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>Plan 2119 slice 2: the head's forwarded keys, as the stand-in input gets them (the neutral names the provider turns into the engine's keys).</summary>
    private static void Keys(params string[] neutral) => Input.PeriapsisKeys(neutral.Select(Input.KeyFromNeutral));

    /// <summary>KIS's pick-up addon of the copy of the DLL a module of this fixture came from (every <c>NativeModLoader.Load</c> in the process may load its own copy).</summary>
    private static object? KisPickupAddon(PartModule module)
    {
        var type = module.GetType().Assembly.GetType("KIS.KISAddonPickup");
        return type?.GetField("instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
    }

    /// <summary>
    /// Plan 2119 slice 2: with the keyboard forwarded KIS's own Update paths run for a person outside: the inventory key opens and closes the backpack's window
    /// with no press on a button, holding the grab key starts KIS's grab mode and letting go ends it, and the addons are not muted by an exception in the
    /// ticks that read the keys (before the keys were forwarded the pick-up addon threw on the string overloads ten frames in a row and was muted).
    /// </summary>
    [KisCorpusFact]
    public void Kis_reads_the_forwarded_keys_the_backpack_opens_on_its_key_and_the_grab_mode_follows_the_grab_key()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        Input.PeriapsisResetInput();
        InputLockManager.ClearControlLocks();
        var eva = new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0);
        NativePartHost? host = null;
        try
        {
            f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
            host = f.MakeKerbal(501, eva);
            FlightGlobals.fetch.activeVessel = host.Part.vessel;
            var inventory = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
            bool Open() => (bool)(inventory.GetType().GetProperty("showGui", Any)?.GetValue(inventory) ?? false);
            for (var i = 0; i < 3; i++)
                f.World.Tick(0.02);
            Assert.False(Open());

            // Tab: a tap opens the window, a second tap closes it. Each tap is a down in one tick and an up in the next.
            Keys("Tab");
            f.World.Tick(0.02);
            Keys();
            f.World.Tick(0.02);
            _out.WriteLine($"part state {host.Part.State}; active vessel is the kerbal {ReferenceEquals(FlightGlobals.ActiveVessel, host.Part.vessel)} isEVA {FlightGlobals.ActiveVessel?.isEVA}; "
                + $"planetarium camera enabled {PlanetariumCamera.fetch.enabled}; evaInventoryKey '{inventory.GetType().GetField("evaInventoryKey", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)}'; "
                + $"lock mask {InputLockManager.lockMask}; exceptions {f.Exceptions.Count}");
            foreach (var e in f.Exceptions)
                _out.WriteLine("  exception: " + string.Join("\n    ", e.Split('\n').Take(6)));
            Assert.True(Open());
            Keys("Tab");
            f.World.Tick(0.02);
            Keys();
            f.World.Tick(0.02);
            Assert.False(Open());

            // G held: grab mode on; released: off. The addon instance is KIS's own.
            var pickup = KisPickupAddon(inventory);
            Assert.NotNull(pickup);
            bool Grab() => (bool)pickup!.GetType().GetField("grabActive", Any)!.GetValue(pickup)!;
            Assert.False(Grab());
            Keys("G");
            f.World.Tick(0.02);
            f.World.Tick(0.02);
            _out.WriteLine($"grab mode after G down: {Grab()}; cursorMode {pickup!.GetType().GetField("cursorMode", Any)!.GetValue(pickup)}");
            Assert.True(Grab());
            Keys();
            f.World.Tick(0.02);
            f.World.Tick(0.02);
            Assert.False(Grab());

            // Many more ticks with keys going up and down: no exception, so no addon is muted (ten in a row would have done it).
            for (var i = 0; i < 24; i++)
            {
                Keys(i % 2 == 0 ? "H" : "Y");
                f.World.Tick(0.02);
            }
            Keys();
            f.World.Tick(0.02);
            Keys("G");
            f.World.Tick(0.02);
            f.World.Tick(0.02);
            Assert.True(Grab());
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            Input.PeriapsisResetInput();
            InputLockManager.ClearControlLocks();
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>
    /// Plan 2119 slice 6: the slot hotkeys and the right-hand key reach KIS's slot handler and hand handler for a person outside. A tap of the key of a slot with
    /// an item runs the item's shortcut action (KIS's own: the equip for a tool); the hand key with nothing in the hand says so on the screen (KIS's message).
    /// </summary>
    [KisCorpusFact]
    public void Kis_slot_hotkey_and_right_hand_key_reach_the_backpack_s_handlers()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        Input.PeriapsisResetInput();
        InputLockManager.ClearControlLocks();
        var eva = new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0);
        NativePartHost? host = null;
        try
        {
            f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
            host = f.MakeKerbal(501, eva);
            FlightGlobals.fetch.activeVessel = host.Part.vessel;
            for (var i = 0; i < 3; i++)
                f.World.Tick(0.02);
            var inventory = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
            var prefab = PartLoader.getPartInfoByName("KIS_wrench")?.partPrefab ?? PartLoader.getPartInfoByName("KIS.wrench")?.partPrefab;
            Assert.NotNull(prefab);
            var add = inventory.GetType().GetMethod("AddItem", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Part), typeof(int), typeof(int) }, null)!;
            add.Invoke(inventory, new object[] { prefab!, 1, 0 });
            var items = (System.Collections.IDictionary)Read(inventory, "items")!;
            var item = items[0]!;
            _out.WriteLine($"slot key names: {Read(inventory, "slotHotkey1")}; right hand '{Read(inventory, "evaRightHandKey")}'; shortcut action {Read(item, "shortcutAction")}");

            // The right-hand key with nothing in the hand: KIS tells the player so.
            var before = ModStateProbe.ScreenMessageCount;
            Keys("X");
            f.World.Tick(0.02);
            Keys();
            f.World.Tick(0.02);
            var said = ModStateProbe.ScreenMessagesFrom(before);
            _out.WriteLine("messages after the hand key: [" + string.Join(" | ", said) + "]; exceptions " + f.Exceptions.Count);
            Assert.Contains(said, m => m.Contains("equip", StringComparison.OrdinalIgnoreCase));

            // The slot-1 key, a tap: KIS runs the shortcut action of the item in slot 0.
            _out.WriteLine($"keyPressTime before {Read(inventory, "keyPressTime")}; keys {string.Join(", ", new[] { "evaInventoryKey", "slotHotkey1", "evaRightHandKey" }.Select(n => n + " '" + inventory.GetType().GetField(n, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) + "'"))}");
            Keys("Digit1");
            f.World.Tick(0.02);
            _out.WriteLine($"keyPressTime while down {Read(inventory, "keyPressTime")}");
            Keys();
            f.World.Tick(0.02);
            f.World.Tick(0.02);
            for (var i = 0; i < 6; i++)
                f.World.Tick(0.02);
            foreach (var e in f.Exceptions)
                _out.WriteLine("  exception: " + string.Join("\n    ", e.Split('\n').Take(6)));
            _out.WriteLine($"after the slot key: equipped {Read(item, "equipped")}; equipMode {Read(item, "equipMode")}; evaTransform {Read(item, "evaTransform")}; messages [{string.Join(" | ", ModStateProbe.ScreenMessagesFrom(before))}]");
            // Plan 2119 slice 7: the tap equips the item (the bone the item's alias names is found on the person, the hand's pose is the item's).
            Assert.True(Convert.ToBoolean(Read(item, "equipped")), "the slot key did not equip the item");
            Assert.Equal("bn_r_mid_a01", ((Transform)Read(item, "evaTransform")!).name);
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            Input.PeriapsisResetInput();
            InputLockManager.ClearControlLocks();
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>A person of <paramref name="trait"/> with the item <paramref name="partName"/> in slot 0 of the backpack, active and started (slice 7's equip tests).</summary>
    private (NativePartHost Host, PartModule Inventory, object Item) PersonWithItem(KerbalFixture f, string trait, string partName)
    {
        Input.PeriapsisResetInput();
        InputLockManager.ClearControlLocks();
        f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
        var host = f.MakeKerbal(501, new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", trait, OnLadder: false, JetpackOn: false, Fuel: 5.0));
        FlightGlobals.fetch.activeVessel = host.Part.vessel;
        for (var i = 0; i < 3; i++)
            f.World.Tick(0.02);
        var inventory = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
        var prefab = PartLoader.getPartInfoByName(partName)?.partPrefab;
        Assert.NotNull(prefab);
        inventory.GetType().GetMethod("AddItem", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Part), typeof(int), typeof(int) }, null)!
            .Invoke(inventory, new object[] { prefab!, 1, 0 });
        return (host, inventory, ((System.Collections.IDictionary)Read(inventory, "items")!)[0]!);
    }

    private static void TapSlot1(KerbalFixture f)
    {
        Keys("Digit1");
        f.World.Tick(0.02);
        Keys();
        for (var i = 0; i < 6; i++)
            f.World.Tick(0.02);
    }

    /// <summary>
    /// A person loaded from a save whose backpack holds an item saved as equipped has it in hand again once the part has started (KIS equips the items it read as
    /// equipped when the inventory starts, and reads them only while its type says it is a person's: the type is set before the saved node is loaded). Before the fix
    /// the type was set after the load, the item kept its saved flag and nothing was held (no hand object, no held part), so a tool did not work until it was put away
    /// and equipped again.
    /// </summary>
    [KisCorpusFact]
    public void Kis_item_saved_as_equipped_is_in_hand_after_the_person_loads()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        NativePartHost? host = null;
        try
        {
            Input.PeriapsisResetInput();
            InputLockManager.ClearControlLocks();
            f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
            var saved = new ConfigNode("MODULE");
            saved.AddValue("name", "ModuleKISInventory");
            var itemNode = saved.AddNode("ITEM");
            itemNode.AddValue("partName", "KIS_wrench");
            itemNode.AddValue("slot", "1");
            itemNode.AddValue("quantity", "1");
            itemNode.AddValue("equipped", "True");
            var partNode = itemNode.AddNode("PART");
            partNode.AddValue("name", "KIS_wrench");
            partNode.AddValue("uid", "0");
            host = f.MakeKerbal(501, new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0), new List<ConfigNode> { saved });
            FlightGlobals.fetch.activeVessel = host.Part.vessel;
            for (var i = 0; i < 8; i++)
                f.World.Tick(0.02);
            var inventory = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
            var item = ((System.Collections.IDictionary)Read(inventory, "items")!)[1]!;
            _out.WriteLine($"after the load: equipped {Read(item, "equipped")}; equippedGameObj {(Read(item, "equippedGameObj") == null ? "null" : "set")}; exceptions {f.Exceptions.Count}");
            Assert.True(Convert.ToBoolean(Read(item, "equipped")));
            Assert.NotNull(Read(item, "equippedGameObj") as GameObject);
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            Input.PeriapsisResetInput();
            InputLockManager.ClearControlLocks();
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>
    /// Plan 2119 slice 7: an item equipped by a tap of its slot key is held where the person's right hand is, and follows it when the head sends the hand's new pose
    /// (the distance from the hand's point under 0.05 m after a step); a second tap puts it away; the helmet transform is there for KIS's helmet item.
    /// </summary>
    [KisCorpusFact]
    public void Kis_equipped_tool_follows_the_right_hand_bone_and_a_second_tap_puts_it_away()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        NativePartHost? host = null;
        try
        {
            object item;
            (host, _, item) = PersonWithItem(f, "Engineer", "KIS_wrench");
            Assert.NotNull(host.Part.FindModuleImplementing<KerbalEVA>()!.helmetTransform);
            TapSlot1(f);
            Assert.True((bool)Read(item, "equipped")!, "the tap did not equip the wrench");
            var held = (GameObject)Read(item, "equippedGameObj")!;
            var hand = host.Part.transform.Find("bn_r_mid_a01");
            var module = Read(item, "prefabModule")!;
            var equipPos = (Vector3)Read(module, "equipPos")!;

            float DistanceFromHand() => (held.transform.position - hand.TransformPoint(equipPos)).magnitude;
            f.World.Tick(0.02);
            var atRest = DistanceFromHand();

            // The head sends the figure's right hand somewhere else, turned: the wrench goes with it.
            var turn = Quaternion.Euler(0f, 90f, 0f);
            Assert.Equal(1, NativeModuleProvider.ApplyBonePoses(host.Part, new[] { new Periapsis.Sim.World.ExternalBonePose("bn_r_mid_a01", (0.6, 0.1, 0.5), (turn.x, turn.y, turn.z, turn.w)) }));
            var before = held.transform.position;
            var beforeTurnRotation = held.transform.rotation;
            f.World.Tick(0.02);
            var moved = (held.transform.position - before).magnitude;
            var after = DistanceFromHand();
            _out.WriteLine($"wrench from the hand's point: {atRest:0.0000} m at rest, {after:0.0000} m after the hand moved; it moved {moved:0.000} m; hand at {hand.position}");
            Assert.True(atRest < 0.05f && after < 0.05f, "the equipped wrench is not at the hand");
            Assert.True(moved > 0.3f, "the wrench did not follow the hand");
            // Plan 2136: the held object's turn is the bone's own turn composed with the item's equipDir (the frame of the bone, as the head's figure gives it), not the bone's
            // position alone: 90 degrees about Y of the bone turns the wrench with it. Negative control: the rotation the object had before the bone turned is far from it.
            var equipDir = (Vector3)Read(module, "equipDir")!;
            var expected = hand.rotation * Quaternion.Euler(equipDir);
            var heldTurnDegrees = Quaternion.Angle(held.transform.rotation, expected);
            var turnedByBone = Quaternion.Angle(held.transform.rotation, beforeTurnRotation);
            _out.WriteLine($"held turn from bone*equipDir: {heldTurnDegrees:0.0} deg; turned by the bone {turnedByBone:0.0} deg");
            Assert.True(heldTurnDegrees < 1f, "the held wrench's turn is not the bone's turn times equipDir");
            Assert.True(turnedByBone > 45f, "the wrench did not turn with the bone");

            TapSlot1(f);
            Assert.False((bool)Read(item, "equipped")!, "the second tap did not put the wrench away");
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            Input.PeriapsisResetInput();
            InputLockManager.ClearControlLocks();
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>
    /// Plan 2119 slice 7: the wrench asks for the engineer's skill outside the sandbox (KIS's own gate, which reads the person's trait): a pilot's tap is refused with a
    /// message and nothing is equipped, an engineer's equips it. In the sandbox everybody may.
    /// </summary>
    [KisCorpusFact]
    public void Kis_wrench_is_refused_to_a_pilot_outside_the_sandbox_and_equipped_by_an_engineer()
    {
        var wasMode = HighLogic.CurrentGame.Mode;
        foreach (var (trait, mode, expectEquipped) in new[] { ("Pilot", global::Game.Modes.CAREER, false), ("Engineer", global::Game.Modes.CAREER, true), ("Pilot", global::Game.Modes.SANDBOX, true) })
        {
            var f = KerbalFixture.Make();
            var wasActive = FlightGlobals.fetch.activeVessel;
            NativePartHost? host = null;
            try
            {
                HighLogic.CurrentGame.Mode = mode;
                var before = ModStateProbe.ScreenMessageCount;
                object item;
                (host, _, item) = PersonWithItem(f, trait, "KIS_wrench");
                TapSlot1(f);
                var said = ModStateProbe.ScreenMessagesFrom(before);
                _out.WriteLine($"{trait} in {mode}: equipped {Read(item, "equipped")}; messages [{string.Join(" | ", said)}]; exceptions {f.Exceptions.Count}");
                Assert.Equal(expectEquipped, (bool)Read(item, "equipped")!);
                if (!expectEquipped)
                    Assert.Contains(said, m => m.Contains("RepairSkill", StringComparison.OrdinalIgnoreCase) || m.Contains("engineer", StringComparison.OrdinalIgnoreCase) || m.Contains("skill", StringComparison.OrdinalIgnoreCase));
                Assert.Empty(f.Exceptions);
            }
            finally
            {
                HighLogic.CurrentGame.Mode = wasMode;
                Input.PeriapsisResetInput();
                InputLockManager.ClearControlLocks();
                FlightGlobals.fetch.activeVessel = wasActive;
                if (host?.Part != null)
                    UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
            }
        }
    }

    /// <summary>
    /// Plan 2119 slice 8: what a person carried in the stock backpack is given to KIS's one by the flight (<c>GivePersonItem</c>): an item goes into the first free slot
    /// (a stock part with no KIS item module too), one that takes the contents over the volume cap is taken out again, and a full backpack takes none.
    /// </summary>
    [KisCorpusFact]
    public void Kis_backpack_takes_a_stock_item_into_the_first_free_slot_and_refuses_one_over_the_volume_cap_or_with_no_slot()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        NativePartHost? host = null;
        try
        {
            f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
            host = f.MakeKerbal(501, new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0));
            FlightGlobals.fetch.activeVessel = host.Part.vessel;
            var inventory = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
            var items = (System.Collections.IDictionary)Read(inventory, "items")!;
            var data = BootstrapData.Fresh(KasFromDllTests.ModRoot()!, parallel: false);
            // The box (a part KIS lets a person carry: its volume is not counted in a person's backpack) goes in; the radial drill's volume override (2637 L) is over the 110 L cap.
            Part Prefab(string name, uint flightId)
            {
                Assert.True(data.Parts.Value!.ByName.TryGetValue(name, out var definition), name + " is not in the catalogue");
                NativePartHost.Create(f.World, definition!, f.Resolve, flightId, new List<(string, double)>(), PartModule.StartState.PreLaunch);
                f.World.Tick(0.02);
                return PartLoader.getPartInfoByName(name)?.partPrefab ?? throw new InvalidOperationException("no prefab of " + name);
            }
            var prefab = Prefab("SEP_Box", 520);
            var drill = Prefab("RadialDrill", 521);

            Assert.True(NativeModuleProvider.AddToKisInventory(inventory, items, prefab));
            Assert.Single(items);
            Assert.True(items.Contains(0)); // the first free slot
            _out.WriteLine($"one box: slot 0, item volume {Read(items[0]!, "itemVolume")}, contents {Read(inventory, "totalContentsVolume")} of {Read(inventory, "maxVolume")} L; exceptions {f.Exceptions.Count}");

            // Over the volume cap: refused, and the contents and slots are as they were.
            Assert.False(NativeModuleProvider.AddToKisInventory(inventory, items, drill));
            Assert.Single(items);
            Assert.True(Convert.ToDouble(Read(inventory, "totalContentsVolume")) <= 110.0);

            // No free slot: fill all eight, a ninth is refused.
            while (items.Count < 8)
                Assert.True(NativeModuleProvider.AddToKisInventory(inventory, items, prefab!));
            Assert.False(NativeModuleProvider.AddToKisInventory(inventory, items, prefab!));
            Assert.Equal(8, items.Count);
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>
    /// Plan 2185: a stock or KIS part whose stand-in prefab has no drawn geometry of its own gets its model's box from the install (the drag cubes' extents), so KIS's
    /// own volume rule reads its volume rather than 0 L. The wrench (0.22 L by the box) goes into the backpack with that volume; a fuel tank (over 1,000 L by its
    /// box) is refused by the 110 L cap, where it was taken before with 0 L.
    /// </summary>
    [KisCorpusFact]
    public void Kis_backpack_gives_a_stock_part_with_no_drawn_mesh_its_model_volume_and_refuses_a_large_stock_tank()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        NativePartHost? host = null;
        try
        {
            f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
            host = f.MakeKerbal(541, new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0));
            FlightGlobals.fetch.activeVessel = host.Part.vessel;
            var inventory = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
            var items = (System.Collections.IDictionary)Read(inventory, "items")!;
            var data = BootstrapData.Fresh(KasFromDllTests.ModRoot()!, parallel: false);
            Part Prefab(string name, uint flightId)
            {
                Assert.True(data.Parts.Value!.ByName.TryGetValue(name, out var definition), name + " is not in the catalogue");
                NativePartHost.Create(f.World, definition!, f.Resolve, flightId, new List<(string, double)>(), PartModule.StartState.PreLaunch);
                f.World.Tick(0.02);
                return PartLoader.getPartInfoByName(name)?.partPrefab ?? throw new InvalidOperationException("no prefab of " + name);
            }
            var wrench = Prefab("KIS_wrench", 542);
            var tank = Prefab("fuelTank", 543);

            Assert.True(NativeModuleProvider.AddToKisInventory(inventory, items, wrench));
            Assert.Single(items);
            var volume = Convert.ToDouble(Read(items[0]!, "itemVolume"));
            _out.WriteLine($"wrench: item volume {volume:0.####} L, contents {Read(inventory, "totalContentsVolume")} of {Read(inventory, "maxVolume")} L; exceptions {f.Exceptions.Count}");
            Assert.True(volume > 0.1, "the wrench reads " + volume + " L");

            Assert.False(NativeModuleProvider.AddToKisInventory(inventory, items, tank));
            Assert.Single(items);
            Assert.True(Convert.ToDouble(Read(inventory, "totalContentsVolume")) <= 110.0);
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>
    /// Plan 2119 slice 6: the stock cargo containers carry KIS's inventory through the install's patch (<c>Patches/MM-StockParts.cfg</c>), with the patch's sizes,
    /// and an item put in one comes out into a person's backpack by KIS's own move.
    /// </summary>
    [KisCorpusFact]
    public void Kis_stock_cargo_containers_hold_the_patched_inventory_and_give_an_item_to_a_person()
    {
        foreach (var (partName, maxVolume, slotsX, slotsY) in new[] { ("cargoContainer", 650.0, 3, 4), ("CargoStorageUnit", 2500.0, 7, 5) })
        {
            var f = KerbalFixture.Make();
            var wasActive = FlightGlobals.fetch.activeVessel;
            NativePartHost? container = null;
            NativePartHost? person = null;
            try
            {
                f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
                var data = BootstrapData.Fresh(KasFromDllTests.ModRoot()!, parallel: false);
                Assert.True(data.Parts.Value!.ByName.TryGetValue(partName, out var definition), partName + " is not in the catalogue");
                container = NativePartHost.Create(f.World, definition!, f.Resolve, 510, new List<(string, double)>(), PartModule.StartState.PreLaunch);
                f.World.Tick(0.02);
                var held = container.Modules.Select(x => x.Module).Where(m => m.GetType().Name == "ModuleKISInventory").ToList();
                Assert.Single(held);
                var box = held[0];
                _out.WriteLine($"{partName}: maxVolume {Read(box, "maxVolume")}, slots {Read(box, "slotsX")} x {Read(box, "slotsY")}, invType {Read(box, "invType")}; exceptions {f.Exceptions.Count}");
                Assert.True(Math.Abs(Convert.ToDouble(Read(box, "maxVolume")) - maxVolume) < 1e-6);
                Assert.Equal(slotsX, Convert.ToInt32(Read(box, "slotsX")));
                Assert.Equal(slotsY, Convert.ToInt32(Read(box, "slotsY")));
                Assert.Equal("Container", Read(box, "invType")!.ToString());

                var prefab = PartLoader.getPartInfoByName("KIS_wrench")?.partPrefab ?? PartLoader.getPartInfoByName("KIS.wrench")?.partPrefab;
                Assert.NotNull(prefab);
                var add = box.GetType().GetMethod("AddItem", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Part), typeof(int), typeof(int) }, null)!;
                Assert.NotNull(add.Invoke(box, new object[] { prefab!, 1, 2 }));
                var items = (System.Collections.IDictionary)Read(box, "items")!;
                Assert.True(items.Contains(2));

                // A person's backpack: KIS's own move of the item to a slot of it (what the drop of a drag on an empty slot calls).
                var eva = new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0);
                person = f.MakeKerbal(511, eva);
                var pack = person.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
                var item = items[2]!;
                var move = item.GetType().GetMethod("OnMove", Any);
                var moveItem = box.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance).Where(m => m.Name == "MoveItem").ToList();
                _out.WriteLine("MoveItem: " + string.Join("; ", moveItem.Select(m => m.ToString())));
                Assert.NotEmpty(moveItem);
                var call = moveItem[0];
                call.Invoke(call.IsStatic ? null : box, call.IsStatic ? new object[] { item, pack, 1 } : new object[] { item, pack, 1 });
                f.World.Tick(0.02);
                var packItems = (System.Collections.IDictionary)Read(pack, "items")!;
                _out.WriteLine($"after the move: container {items.Count} item(s), backpack {packItems.Count}; exceptions {f.Exceptions.Count}");
                Assert.Empty(items);
                Assert.True(packItems.Contains(1));
                Assert.Empty(f.Exceptions);
            }
            finally
            {
                FlightGlobals.fetch.activeVessel = wasActive;
                if (container?.Part != null)
                    UnityEngine.Object.DestroyImmediate(container.Part.gameObject);
                if (person?.Part != null)
                    UnityEngine.Object.DestroyImmediate(person.Part.gameObject);
            }
        }
    }

    /// <summary>
    /// Plan 2131 (corrected by plan 2185): the KAS pylon is `carriable` (the install's patch), but KIS's volume rule (<c>VolumeAvailableFor</c>) counts the item's own
    /// volume against the 110 L cap even so. Plan 2131 saw it go in only because a stand-in prefab read 0 L; with its model's volume (325 L by the box, 1,332 L with
    /// its drawn meshes) KIS refuses it. The small wrench goes in and the radial drill (2,637 L override) is refused with the slots as they were.
    /// </summary>
    [KisCorpusFact]
    public void Kis_backpack_refuses_the_carriable_pylon_by_its_volume_and_still_takes_a_small_part_and_refuses_a_part_over_the_cap()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        NativePartHost? host = null;
        try
        {
            f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
            host = f.MakeKerbal(531, new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0));
            FlightGlobals.fetch.activeVessel = host.Part.vessel;
            var inventory = host.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
            var items = (System.Collections.IDictionary)Read(inventory, "items")!;
            var data = BootstrapData.Fresh(KasFromDllTests.ModRoot()!, parallel: false);
            Part Prefab(string name, uint flightId)
            {
                Assert.True(data.Parts.Value!.ByName.TryGetValue(name, out var definition), name + " is not in the catalogue");
                NativePartHost.Create(f.World, definition!, f.Resolve, flightId, new List<(string, double)>(), PartModule.StartState.PreLaunch);
                f.World.Tick(0.02);
                return PartLoader.getPartInfoByName(name)?.partPrefab ?? PartLoader.getPartInfoByName(name.Replace('.', '_'))?.partPrefab ?? throw new InvalidOperationException("no prefab of " + name);
            }
            var pylon = Prefab("KAS_PortPylon", 541);
            var drill = Prefab("RadialDrill", 542);
            var wrench = Prefab("KIS_wrench", 543);
            var pylonWent = NativeModuleProvider.AddToKisInventory(inventory, items, pylon);
            _out.WriteLine($"pylon: went {pylonWent}; contents {Read(inventory, "totalContentsVolume")} of {Read(inventory, "maxVolume")} L; slots {items.Count}");
            Assert.False(pylonWent);
            Assert.Empty(items);
            Assert.True(NativeModuleProvider.AddToKisInventory(inventory, items, wrench));
            Assert.Single(items);
            // Negative control: a part over the cap is still refused by the same call, with the slots as they were.
            Assert.False(NativeModuleProvider.AddToKisInventory(inventory, items, drill));
            Assert.Single(items);
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }

    /// <summary>
    /// Plan 2137: KIS's own volume rule (<c>ModuleKISInventory.VolumeAvailableFor(Part)</c>, non-public) refuses an item that would take a container over its cap, and
    /// every host path that adds an item asks it. A 2,637 L radial drill is refused by a 650 L cargo container (the SEQ-9's cap), a 400 L concrete base goes in,
    /// and the negative control is the bypass: a plain <c>AddItem</c> (what the host's paths called before the rule was asked) puts the drill in and the contents go
    /// to 2,637 L of 650 L, the owner's overfill.
    /// </summary>
    [KisCorpusFact]
    public void Kis_container_refuses_an_item_over_its_cap_by_kis_own_rule_and_the_bypass_shows_the_overfill()
    {
        var f = KerbalFixture.Make();
        var wasActive = FlightGlobals.fetch.activeVessel;
        NativePartHost? host = null;
        try
        {
            f.Loader.StartAddons(KSPAddon.Startup.Flight, new HashSet<Type>());
            host = f.MakeKerbal(501, new Periapsis.Sim.World.ExternalEvaState("Bob Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0));
            FlightGlobals.fetch.activeVessel = host.Part.vessel;
            var data = BootstrapData.Fresh(KasFromDllTests.ModRoot()!, parallel: false);
            Assert.True(data.Parts.Value!.ByName.TryGetValue("cargoContainer", out var containerDef), "cargoContainer is not in the catalogue");
            var container = NativePartHost.Create(f.World, containerDef!, f.Resolve, 710, new List<(string, double)>(), PartModule.StartState.PreLaunch);
            f.World.Tick(0.02);
            var inventory = container.Modules.Select(x => x.Module).First(m => m.GetType().Name == "ModuleKISInventory");
            var items = (System.Collections.IDictionary)Read(inventory, "items")!;
            // The items' prefabs exist once a part of each has been made (as the backpack test makes them).
            foreach (var (name, id) in new[] { ("RadialDrill", 711u), ("kis_concreteBase1", 712u) })
            {
                Assert.True(data.Parts.Value!.ByName.TryGetValue(name, out var itemDef), name + " is not in the catalogue");
                NativePartHost.Create(f.World, itemDef!, f.Resolve, id, new List<(string, double)>(), PartModule.StartState.PreLaunch);
                f.World.Tick(0.02);
            }
            var drill = PartLoader.getPartInfoByName("RadialDrill")?.partPrefab;
            var concrete = PartLoader.getPartInfoByName("kis_concreteBase1")?.partPrefab;
            Assert.NotNull(drill);
            Assert.NotNull(concrete);

            // KIS's own rule, asked as the host now asks it: the drill is refused, the base is taken.
            Assert.False(NativeModuleProvider.KisVolumeAllows(inventory, drill!));
            Assert.True(NativeModuleProvider.KisVolumeAllows(inventory, concrete!));
            _out.WriteLine($"KIS rule: drill {NativeModuleProvider.KisVolumeAllows(inventory, drill!)}, base {NativeModuleProvider.KisVolumeAllows(inventory, concrete!)}; cap {Read(inventory, "maxVolume")} L");

            // The host's add refuses the drill with the slots and contents as they were.
            Assert.False(NativeModuleProvider.AddToKisInventory(inventory, items, drill!));
            Assert.Empty(items);
            Assert.Equal(0.0, Convert.ToDouble(Read(inventory, "totalContentsVolume")), 6);
            Assert.True(NativeModuleProvider.AddToKisInventory(inventory, items, concrete!));
            Assert.Single(items);
            var kept = Convert.ToDouble(Read(inventory, "totalContentsVolume"));
            _out.WriteLine($"after the base: contents {kept} of {Read(inventory, "maxVolume")} L, slots {items.Count}");
            Assert.True(kept <= Convert.ToDouble(Read(inventory, "maxVolume")));

            // Negative control: the bypass (a plain AddItem, no rule asked) goes in and overfills the container.
            var add = inventory.GetType().GetMethod("AddItem", new[] { typeof(Part), typeof(int), typeof(int) })!;
            add.Invoke(inventory, new object[] { drill!, 1, -1 });
            inventory.GetType().GetMethod("RefreshContents")?.Invoke(inventory, null);
            var over = Convert.ToDouble(Read(inventory, "totalContentsVolume"));
            _out.WriteLine($"bypass AddItem(RadialDrill): contents {over} of {Read(inventory, "maxVolume")} L");
            Assert.True(over > Convert.ToDouble(Read(inventory, "maxVolume")), "the bypass should overfill (negative control)");
            Assert.Empty(f.Exceptions);
        }
        finally
        {
            FlightGlobals.fetch.activeVessel = wasActive;
            if (host?.Part != null)
                UnityEngine.Object.DestroyImmediate(host.Part.gameObject);
        }
    }
}
