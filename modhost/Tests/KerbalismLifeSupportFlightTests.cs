// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Text.RegularExpressions;
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// The background-simulation mod's crew life support (rules <c>eating</c>, <c>drinking</c>, <c>breathing</c> of its default profile) on a lone
/// <c>mk1pod.v2</c> with one crew member, run from the mod's own DLL. Expected figures are read from the profile (<c>KerbalismConfig/Profiles/Default.cfg</c>),
/// not typed in. Install tier: skipped without a corpus that holds the mod (<c>PERIAPSIS_MOD_CORPUS</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KerbalismLifeSupportFlightTests : IDisposable
{
    private const string Craft = "ship = LS Pod\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTankSmallFlat_200\n}\n"
        + "PART\n{\n\tpart = fuelTankSmallFlat_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n\tlink = liquidEngine_v2_300\n}\n"
        + "PART\n{\n\tpart = liquidEngine_v2_300\n\tpos = 0,-3.3,0\n\trot = 0,0,0,1\n\tattN = top,fuelTankSmallFlat_200_0|0|0\n}\n";

    /// <summary>The pod with a stock fixed surface antenna (<c>SurfAntenna</c>) on its side, so the mod has a transmitter to send data home with.</summary>
    private const string AntennaCraft = "ship = LS Pod Antenna\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTankSmallFlat_200\n\tlink = SurfAntenna_400\n}\n"
        + "PART\n{\n\tpart = fuelTankSmallFlat_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n\tlink = liquidEngine_v2_300\n}\n"
        + "PART\n{\n\tpart = liquidEngine_v2_300\n\tpos = 0,-3.3,0\n\trot = 0,0,0,1\n\tattN = top,fuelTankSmallFlat_200_0|0|0\n}\n"
        + "PART\n{\n\tpart = SurfAntenna_400\n\tpos = 0.6,0,0\n\trot = 0,0,-0.7071068,0.7071068\n\tsrfN = srfAttach,mk1pod.v2_100\n}\n";

    /// <summary>
    /// Exceptions allowed in the flight's first second: none (plan 2360 slice 0: the process controllers' first-tick throw is gone since the flight's
    /// vessels are in the saved flight state when the mod's scenario loads).
    /// </summary>
    internal const int FirstSecondExceptions = 0;

    private readonly ITestOutputHelper _out;

    private readonly Func<string, IReadOnlyList<string>, IEnumerable<string>>? _savedListSource;

    /// <summary>The database is built with the mods' run-time list names, as the head builds it (the profile's <c>NEEDS[ProfileDefault]</c> patches).</summary>
    public KerbalismLifeSupportFlightTests(ITestOutputHelper o)
    {
        _out = o;
        _savedListSource = Periapsis.Data.Patch.Dialect.ModListAdditions.Source;
        Periapsis.Data.Patch.Dialect.ModListAdditions.Source = NativeModListNames.Names;
    }

    public void Dispose()
    {
        ExternalModules.Provider = null;
        Periapsis.Data.Patch.Dialect.ModListAdditions.Source = _savedListSource;
    }

    /// <summary>A number of a rule of the mod's default profile (<c>Rule { name = ... key = value }</c>).</summary>
    internal static double RuleValue(string rule, string key)
    {
        var path = Path.Combine(ModTier.Root("Kerbalism", "KerbalismConfig")!, "GameData", "KerbalismConfig", "Profiles", "Default.cfg");
        var text = File.ReadAllText(path);
        var block = Regex.Match(text, @"Rule\s*\{\s*name\s*=\s*" + Regex.Escape(rule) + @"\s*\n(.*?)\n\s*\}", RegexOptions.Singleline);
        Assert.True(block.Success, "rule " + rule + " is in the profile");
        var m = Regex.Match(block.Groups[1].Value, @"^\s*" + key + @"\s*=\s*([0-9.E+\-]+)", RegexOptions.Multiline);
        Assert.True(m.Success, key + " is in rule " + rule);
        return double.Parse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static void Within(double tolerance, double actual, double expected) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance, $"{actual:G9} is not within {tolerance:G6} of the expected {expected:G9}");

    internal static double Sum(DemoFreePlaySession s, string resource) =>
        s.World.Vessels[0].Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    internal static int CrewAboard(DemoFreePlaySession s) =>
        s.World.Vessels[0].Crew is { } crew ? crew.Values.Sum(n => n.Count) : 0;

    private static void Empty(DemoFreePlaySession s, string resource)
    {
        var inv = s.World.Vessels[0].Inventory!;
        s.World.ReplaceInventory(0, inv.WithTanks(inv.Tanks.Select(t => t.Definition.Name == resource ? t.WithAmount(0) : t).ToArray()));
    }

    /// <summary>
    /// The pod with the mod's provider, crewed from the roster on the pad after the space centre, as a launch has it; then, when <paramref name="orbit"/>,
    /// placed in a circular orbit and crewed again. The flight's exceptions are collected (first line and first frame).
    /// </summary>
    internal static (NativeModuleProvider Provider, DemoFreePlaySession Session, List<string> Exceptions) Fly(ITestOutputHelper? output, bool orbit = true, double altitudeMetres = 100_000, string craftText = Craft)
    {
        var provider = CorpusCopy.Provider(KerbalismFromDllTests.Mods);
        var exceptions = new List<string>();
        provider.Log = (k, t) =>
        {
            if (k != "Exception")
                return;
            var lines = t.Split('\n');
            if (exceptions.Count < 5)
                output?.WriteLine("  [exception] " + string.Join("\n      ", lines.Take(10)));
            exceptions.Add(lines[0].Trim() + " @ " + (lines.Skip(1).FirstOrDefault(l => l.Contains(" at ", StringComparison.Ordinal))?.Trim() ?? ""));
        };
        ExternalModules.Provider = provider;
        // The player passes the space centre before a flight: the mod's scenario starts there and gives crewed command parts their supplies (on the prefab).
        KerbalismFromDllTests.SupplyBodies(provider);
        provider.EnterScene(ExternalScene.SpaceCentre);
        var root = ModTier.Root("Kerbalism", "KerbalismConfig")!;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-kerbalism-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craft, craftText);
        var data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        // A launch starts on the pad: the mod takes a person it first meets away from the pad for a rescue (not simulated, no supplies used) and clears
        // that mark when it sees them on the pad.
        s.CrewPrimaryFromRoster();
        for (var i = 0; i < 10; i++)
            s.Step(0.1);
        if (orbit)
        {
            Assert.True(s.TrySpawnSingleCraftOrbital(craft, data.Parts.OrThrow().Value!, data.Densities.OrThrow().Value, altitudeMetres), "the craft is put in orbit");
            s.CrewPrimaryFromRoster();
        }
        Assert.Equal(1, CrewAboard(s));
        return (provider, s, exceptions);
    }

    /// <summary>The mod's own record of a rule's problem value for each person it knows (its database), for the test's output.</summary>
    private static string RuleProblem(string rule)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var parts = new List<string>();
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "Kerbalism"))
            if (asm.GetType("KERBALISM.DB")?.GetField("kerbals", all)?.GetValue(null) is System.Collections.IDictionary kerbals)
                foreach (System.Collections.DictionaryEntry k in kerbals)
                    if (k.Value!.GetType().GetField("rules", all)?.GetValue(k.Value) is System.Collections.IDictionary rules && rules.Contains(rule))
                        parts.Add(k.Key + "=" + rules[rule]!.GetType().GetField("problem", all)?.GetValue(rules[rule]));
        return string.Join(", ", parts);
    }

    private const System.Reflection.BindingFlags AllMembers = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    /// <summary>A member of the mod's object by name (field or property), for reading its own records.</summary>
    private static object? Member(object o, string name) =>
        o.GetType().GetProperty(name, AllMembers) is { } p ? p.GetValue(o) : o.GetType().GetField(name, AllMembers)?.GetValue(o);

    /// <summary>The mod's own record of the vessel with this id (its database).</summary>
    private static object VesselRecord(Guid id)
    {
        var asm = NativeModLoadContext.LiveAssembly("Kerbalism")!;
        var vessels = (System.Collections.IDictionary)asm.GetType("KERBALISM.DB")!.GetField("vessels", AllMembers)!.GetValue(null)!;
        foreach (System.Collections.DictionaryEntry v in vessels)
            if (Member(v.Value!, "VesselId") is Guid g && g == id)
                return v.Value!;
        throw new Xunit.Sdk.XunitException("the mod has no record of the vessel " + id);
    }

    /// <summary>The crewed pod after a minute in orbit: the mod's record of it and the pod's module names.</summary>
    private (DemoFreePlaySession Session, object Record, List<string> Modules, List<string> Exceptions) OrbitMinute(string craftText = Craft)
    {
        var (_, s, exceptions) = Fly(_out, craftText: craftText);
        for (var i = 0; i < 120; i++)
            s.Step(0.5, 1.0);
        var vessel = FlightGlobals.ActiveVessel!;
        var modules = vessel.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Select(m => m.GetType().Name).ToList();
        _out.WriteLine("modules: " + string.Join(",", modules));
        return (s, VesselRecord(vessel.id), modules, exceptions);
    }

    /// <summary>
    /// Plan 2360 slice 6: the mod works out the radiation where the craft is. In low orbit inside the home world's magnetic field it is above the pad's
    /// (where the air shields) and below a belt's, and the crew member's radiation rule accumulates it.
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Radiation_in_low_orbit_is_above_the_pads_and_the_crew_accumulates_it()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (_, record, _, exceptions) = OrbitMinute();
        Report(exceptions);
        var rad = (double)Member(record, "EnvRadiation")!;
        _out.WriteLine($"radiation {rad:E3} rad/s, magnetosphere {Member(record, "EnvMagnetosphere")}, inner belt {Member(record, "EnvInnerBelt")}; crew {RuleProblem("radiation")}");
        Assert.True((bool)Member(record, "EnvMagnetosphere")!, "low orbit is inside the magnetic field");
        Assert.False((bool)Member(record, "EnvInnerBelt")!, "100 km is below the inner belt");
        Assert.InRange(rad, 1e-7, 1e-4);
        Assert.Matches(@"=\d", RuleProblem("radiation"));
        Assert.DoesNotMatch(@"=0(,|$)", RuleProblem("radiation"));
    }

    /// <summary>Plan 2360 slice 7: the mod's own comms read the sim's link (the network is off here, so the pod is linked straight home).</summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Comms_the_pod_is_linked_home()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (_, record, _, exceptions) = OrbitMinute();
        Report(exceptions);
        var conn = Member(record, "Connection")!;
        _out.WriteLine($"comms: status {Member(conn, "Status")}, linked {Member(conn, "Linked")}, rate {Member(conn, "DataRate")}, antenna {Member(conn, "HasActiveAntenna")}, powered {Member(conn, "powered")}, target '{Member(conn, "target_name")}'");
        Assert.True((bool)Member(conn, "powered")!, "the pod has charge for its antenna");
        Assert.True((bool)Member(conn, "Linked")!, "the pod is linked");
        // The mod names a first hop home "direct" by the stock hop type's value (the stand-in's HopType.Home).
        Assert.Equal("direct_link", Member(conn, "Status")!.ToString());
    }

    /// <summary>Plan 2360 slice 8: the mod's science: the pod carries its experiment and drive modules, and the drive has room.</summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Science_the_pod_carries_the_mods_experiment_and_drive()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (_, record, modules, exceptions) = OrbitMinute();
        Report(exceptions);
        Assert.Contains("Experiment", modules);
        Assert.Contains("HardDrive", modules);
        Assert.True((double)Member(record, "DrivesCapacity")! > 0, "the drive has room");
        Assert.DoesNotContain(exceptions, e => e.Contains("Experiment", StringComparison.Ordinal) || e.Contains("Drive", StringComparison.Ordinal));
    }

    /// <summary>
    /// Plan 2360 slice 8: the pod's experiments are started (the mod's own <c>Toggle</c>, what its button calls) and run for two minutes in orbit; at least one
    /// records data on the pod's drive (a file or a sample in the drive's lists).
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Science_an_experiment_records_its_data_on_the_drive()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (s, _, _, exceptions) = OrbitMinute();
        var vessel = FlightGlobals.ActiveVessel!;
        var experiments = vessel.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.GetType().Name == "Experiment").ToList();
        Assert.NotEmpty(experiments);
        foreach (var e in experiments)
            e.GetType().GetMethod("Toggle", AllMembers, null, new[] { typeof(bool) }, null)!.Invoke(e, new object[] { false });
        for (var i = 0; i < 240; i++)
            s.Step(0.5, 1.0);
        Report(exceptions);
        foreach (var e in experiments)
            _out.WriteLine($"experiment {Member(e, "experiment_id")}: state {Member(e, "State")}, status {Member(e, "status")}, issue '{Member(e, "issue")}'");
        var stored = 0;
        foreach (var hd in vessel.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.GetType().Name == "HardDrive"))
            foreach (var f in hd.GetType().GetFields(AllMembers).Where(f => f.FieldType.Name == "Drive"))
                if (f.GetValue(hd) is { } drive)
                {
                    var files = Member(drive, "files") as System.Collections.ICollection;
                    var samples = Member(drive, "samples") as System.Collections.ICollection;
                    _out.WriteLine($"drive {f.Name}: {files?.Count ?? -1} files, {samples?.Count ?? -1} samples");
                    stored += (files?.Count ?? 0) + (samples?.Count ?? 0);
                }
        Assert.True(stored > 0, "an experiment's data is on the drive");
    }

    /// <summary>Plan 2360 slice 9: the mod's reliability: the pod's components carry its reliability modules and nothing has failed in a minute.</summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Reliability_the_pods_components_are_tracked_and_none_fails_in_a_minute()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (_, record, modules, exceptions) = OrbitMinute();
        Report(exceptions);
        Assert.Contains("Reliability", modules);
        Assert.False((bool)Member(record, "Malfunction")!, "no malfunction");
        Assert.False((bool)Member(record, "Critical")!, "no critical failure");
        Assert.DoesNotContain(exceptions, e => e.Contains("Reliability", StringComparison.Ordinal));
    }

    /// <summary>
    /// The pod with a surface antenna has a transmitter (the stock transmitter runs beside the mod's modules), a data rate above 0 and a direct link; with
    /// its experiments on for 600 s the data is sent home as it is recorded: the drive's stored data stays near zero, where the pod without an antenna
    /// keeps the whole result (0.2 MB, <see cref="Science_an_experiment_records_its_data_on_the_drive"/>).
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Comms_with_an_antenna_the_experiments_data_is_sent_home()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (s, record, _, exceptions) = OrbitMinute(AntennaCraft);
        var vessel = FlightGlobals.ActiveVessel!;
        var conn = Member(record, "Connection")!;
        _out.WriteLine($"comms: status {Member(conn, "Status")}, rate {Member(conn, "DataRate")}, antenna {Member(conn, "HasActiveAntenna")}");
        Assert.True((bool)Member(conn, "HasActiveAntenna")!, "the antenna is a transmitter");
        Assert.True(Convert.ToDouble(Member(conn, "DataRate")!, CultureInfo.InvariantCulture) > 0, "the data rate is above 0");
        Assert.Equal("direct_link", Member(conn, "Status")!.ToString());
        foreach (var e in vessel.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.GetType().Name == "Experiment"))
            e.GetType().GetMethod("Toggle", AllMembers, null, new[] { typeof(bool) }, null)!.Invoke(e, new object[] { false });
        double maxStored = 0, sending = 0;
        for (var i = 0; i < 600; i++)
        {
            s.Step(1.0, 10.0);
            foreach (var f in DriveFiles(vessel))
            {
                maxStored = Math.Max(maxStored, Convert.ToDouble(Member(f, "size")!, CultureInfo.InvariantCulture));
                sending = Math.Max(sending, Convert.ToDouble(Member(f, "transmitRate")!, CultureInfo.InvariantCulture));
            }
        }
        Report(exceptions);
        // The mod's Harmony patches are recorded, not applied (the stand-in patcher): listed so a reader can see none of them is what the link, the
        // transmission or the failures here depend on.
        var harmony = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("HarmonyLib.Harmony")).FirstOrDefault(t => t?.GetProperty("PeriapsisPatches") is not null);
        if (harmony?.GetProperty("PeriapsisPatches")!.GetValue(null) is System.Collections.IEnumerable records)
            foreach (var r in records)
                if (r!.ToString()!.Contains("KERBALISM", StringComparison.OrdinalIgnoreCase))
                    _out.WriteLine("recorded patch " + r);
        _out.WriteLine($"600 s: most stored {maxStored:G4} MB, highest send rate {sending:G4} MB/s, files left {DriveFiles(vessel).Count}");
        Assert.True(sending > 0, "a file was sent");
        Assert.True(maxStored < 0.01, $"{maxStored} MB stayed on the drive");
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// The mod's part failures over a long flight: the pod in orbit under warp for about two years (6 h steps). The reaction wheel (the shortest
    /// mean time between failures of the pod's components, 36,288,000 s) fails, the mod's record shows the malfunction, and nothing throws.
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Reliability_over_two_years_of_warp_a_component_fails()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (s, _, _, exceptions) = OrbitMinute();
        var vessel = FlightGlobals.ActiveVessel!;
        for (var i = 0; i < 3000; i++)
            s.Step(21600.0, 100000.0);
        var broken = vessel.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.GetType().Name == "Reliability" && (bool)Member(m, "broken")!)
            .Select(m => Member(m, "type")!.ToString()).ToList();
        Report(exceptions);
        _out.WriteLine($"after {s.World.UniversalTime / 86400 / 365:F2} years of 365 d: broken {string.Join(",", broken)}");
        Assert.True((bool)Member(VesselRecord(vessel.id), "Malfunction")!, "the record shows a malfunction");
        Assert.NotEmpty(broken);
        Assert.Empty(exceptions);
    }

    /// <summary>The files on the vessel's drives (the mod's own records).</summary>
    private static List<object> DriveFiles(Vessel vessel)
    {
        var list = new List<object>();
        foreach (var hd in vessel.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.GetType().Name == "HardDrive"))
            foreach (var f in hd.GetType().GetFields(AllMembers).Where(f => f.FieldType.Name == "Drive"))
                if (f.GetValue(hd) is { } drive && Member(drive, "files") is System.Collections.IDictionary files)
                    foreach (System.Collections.DictionaryEntry fe in files)
                        list.Add(fe.Value!);
        return list;
    }

    private void Report(List<string> exceptions)
    {
        foreach (var g in exceptions.GroupBy(e => e))
            _out.WriteLine($"{g.Count()} x {g.Key}");
    }

    /// <summary>
    /// A crewed pod in orbit for 600 s: the mod's vessel step runs every tick with no exception after the first second, and the person stays aboard.
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void A_crewed_pod_in_orbit_runs_the_mods_step_without_exceptions()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (p, s, exceptions) = Fly(_out);
        var warm = exceptions.Count;
        for (var i = 0; i < 1200; i++)
            s.Step(0.5, 1.0);
        Report(exceptions);
        Assert.Contains(p.Scenarios, sc => sc.GetType().Name == "Kerbalism");
        Assert.True(warm <= FirstSecondExceptions, $"{warm} exceptions in the first second");
        Assert.Equal(warm, exceptions.Count);
        Assert.Equal(1, CrewAboard(s));
    }

    /// <summary>
    /// Plan 2360 slice 2: the pod carries the profile's supplies (gated on the run-time name <c>ProfileDefault</c>, given on the prefab by the mod's
    /// scenario), and one person over a home-world day in orbit uses the profile's Food, Water and Oxygen (within 10 %).
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void One_crew_member_eats_drinks_and_breathes_at_the_profiles_rates_in_orbit()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (_, s, exceptions) = Fly(_out);
        var warm = exceptions.Count;
        var food0 = Sum(s, "Food");
        var water0 = Sum(s, "Water");
        var oxygen0 = Sum(s, "Oxygen");
        _out.WriteLine($"aboard: food {food0}, water {water0}, oxygen {oxygen0}");
        Assert.True(food0 > 0 && water0 > 0 && oxygen0 > 0, "the pod carries Food, Water and Oxygen");
        // One day of the home world (two meals, four drinks) and a minute: the mod's meal clock starts at its first evaluation of the vessel, a step or
        // two after the placement, so a window of exactly 6 h ends just before the second meal.
        const double seconds = 6 * 3600 + 60;
        for (var i = 0; i < (int)(seconds / 2); i++)
            s.Step(2.0, 100.0);
        var food = food0 - Sum(s, "Food");
        var water = water0 - Sum(s, "Water");
        var oxygen = oxygen0 - Sum(s, "Oxygen");
        var expectedFood = Math.Floor(seconds / RuleValue("eating", "interval")) * RuleValue("eating", "rate");
        var expectedWater = Math.Floor(seconds / RuleValue("drinking", "interval")) * RuleValue("drinking", "rate");
        var expectedOxygen = seconds * RuleValue("breathing", "rate");
        Report(exceptions);
        _out.WriteLine($"over {seconds} s: food {food:G6} (expected {expectedFood:G6}), water {water:G6} ({expectedWater:G6}), oxygen {oxygen:G6} ({expectedOxygen:G6}); crew {CrewAboard(s)}");
        Within(0.10 * expectedFood, food, expectedFood);
        Within(0.10 * expectedWater, water, expectedWater);
        Within(0.10 * expectedOxygen, oxygen, expectedOxygen);
        Assert.Equal(1, CrewAboard(s));
        Assert.True(warm <= FirstSecondExceptions, $"{warm} exceptions in the first second");
        Assert.Equal(warm, exceptions.Count);
    }

    /// <summary>
    /// Plan 2360 slice 4: the crewed pod left in orbit while the player flies another craft 90 degrees round the orbit (out of the load range, so the pod
    /// is unloaded) uses the profile's supplies under 1,000x warp, and the sim has the reduced amounts when the player switches back.
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void An_unloaded_crewed_pod_uses_its_supplies_under_warp()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (_, s, exceptions) = Fly(_out);
        for (var i = 0; i < 10; i++)
            s.Step(0.5, 1.0);
        var root = ModTier.Root("Kerbalism", "KerbalismConfig")!;
        var data = InstallData.Read(root);
        var a = s.World.Vessels[0].Pid!;
        var craft = Path.Combine(CorpusCopy.RunRoot, "periapsis-kerbalism-b-" + Guid.NewGuid().ToString("N") + ".craft");
        File.WriteAllText(craft, Craft);
        var b = s.TryAddOrbitalVessel(craft, data.Parts.OrThrow().Value!, data.Densities.OrThrow().Value, s.World.Vessels[0].Vessel.DominantBodyId, 100_000.0, 90.0);
        Assert.True(b > 0, "a second craft is put in orbit");
        var oxygen0 = PodSum(s, a, "Oxygen");
        var food0 = PodSum(s, a, "Food");
        var water0 = PodSum(s, a, "Water");
        Assert.Null(s.SwitchControlTo(b));
        const double seconds = 6 * 3600 + 60;
        for (var i = 0; i < (int)(seconds / 20); i++)
            s.Step(20.0, 1000.0);
        var bIndex = s.World.Vessels.Select((v, i) => (v, i)).First(x => x.v.Pid == a).i;
        Assert.Null(s.SwitchControlTo(bIndex));
        var oxygen = oxygen0 - PodSum(s, a, "Oxygen");
        var food = food0 - PodSum(s, a, "Food");
        var water = water0 - PodSum(s, a, "Water");
        var expectedOxygen = seconds * RuleValue("breathing", "rate");
        var expectedFood = Math.Floor(seconds / RuleValue("eating", "interval")) * RuleValue("eating", "rate");
        var expectedWater = Math.Floor(seconds / RuleValue("drinking", "interval")) * RuleValue("drinking", "rate");
        Report(exceptions);
        _out.WriteLine($"unloaded {seconds} s at 1000x: food {food:G6} (expected {expectedFood:G6}), water {water:G6} ({expectedWater:G6}), oxygen {oxygen:G6} ({expectedOxygen:G6})");
        Within(0.10 * expectedOxygen, oxygen, expectedOxygen);
        Within(0.10 * expectedFood, food, expectedFood);
        Within(0.10 * expectedWater, water, expectedWater);
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 2360 slice 4: a save and resume keeps the supplies and the mod's state (its scenario), and the person goes on breathing at the profile's rate.
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void A_save_and_resume_keeps_the_supplies_and_the_crew_goes_on_breathing()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (p, s, exceptions) = Fly(_out);
        for (var i = 0; i < 300; i++)
            s.Step(1.0, 1.0);
        var food = Sum(s, "Food");
        var water = Sum(s, "Water");
        var oxygen = Sum(s, "Oxygen");
        var states = s.World.Vessels[0].ExternalModuleStates;
        var saveText = s.World.ToFlightSaveText();
        var scenarios = p.SaveScenarios();
        Assert.NotNull(scenarios);
        Assert.Contains("Kerbalism", scenarios!, StringComparison.Ordinal);

        ExternalModules.Provider = null;
        var q = CorpusCopy.Provider(KerbalismFromDllTests.Mods);
        var again = new List<string>();
        q.Log = (k, t) =>
        {
            if (k == "Exception")
                again.Add(t.Split('\n')[0] + " @ " + (t.Split('\n').Skip(1).FirstOrDefault(l => l.Contains(" at ", StringComparison.Ordinal))?.Trim() ?? ""));
        };
        q.LoadScenarios(scenarios);
        ExternalModules.Provider = q;
        KerbalismFromDllTests.SupplyBodies(q);
        var root = ModTier.Root("Kerbalism", "KerbalismConfig")!;
        var data = InstallData.Read(root);
        var craft = Path.Combine(CorpusCopy.RunRoot, "periapsis-kerbalism-resume-" + Guid.NewGuid().ToString("N") + ".craft");
        File.WriteAllText(craft, Craft);
        var t = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = data, SpawnOnPad = true }).Session!;
        FlightResume.Apply(t, saveText, data.Parts.Value);
        if (states is not null)
            t.World.SetExternalModuleStates(0, states);
        _out.WriteLine($"saved: food {food:G9} water {water:G9} oxygen {oxygen:G9}; resumed: {Sum(t, "Food"):G9} {Sum(t, "Water"):G9} {Sum(t, "Oxygen"):G9}");
        Assert.Equal(food, Sum(t, "Food"), 6);
        Assert.Equal(water, Sum(t, "Water"), 6);
        Assert.Equal(oxygen, Sum(t, "Oxygen"), 6);
        Assert.Equal(1, CrewAboard(t));
        for (var i = 0; i < 600; i++)
            t.Step(1.0, 1.0);
        var used = oxygen - Sum(t, "Oxygen");
        var expected = 600 * RuleValue("breathing", "rate");
        foreach (var e in again.GroupBy(e => e))
            _out.WriteLine($"{e.Count()} x {e.Key}");
        _out.WriteLine($"after resume: oxygen used in 600 s {used:G6} (expected {expected:G6}); crew {CrewAboard(t)}");
        Within(0.10 * expected, used, expected);
        Assert.Equal(1, CrewAboard(t));
        Assert.Empty(exceptions);
        // The resumed flight's first tick met the vessel once as unloaded and read its habitat's air from the part snapshots, which now carry the
        // part's resources: no exception at all.
        Assert.Empty(again);
    }

    private static double PodSum(DemoFreePlaySession s, string pid, string resource) =>
        s.World.Vessels.First(v => v.Pid == pid).Inventory!.Tanks.Where(t => t.Definition.Name == resource).Sum(t => t.Amount);

    /// <summary>Negative control: on the pad the air is breathable (the breathing rule's <c>non_breathable</c> modifier is 0), so no Oxygen is used.</summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void On_the_pad_the_crew_breathes_the_air_and_uses_no_oxygen()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (_, s, _) = Fly(_out, orbit: false);
        var oxygen0 = Sum(s, "Oxygen");
        for (var i = 0; i < 600; i++)
            s.Step(1.0, 1.0);
        var used = oxygen0 - Sum(s, "Oxygen");
        _out.WriteLine($"pad, 600 s: oxygen {oxygen0:G6} -> {Sum(s, "Oxygen"):G6}; orbit would use {600 * RuleValue("breathing", "rate"):G6}");
        Assert.True(oxygen0 > 0, "the pod carries Oxygen");
        Assert.True(Math.Abs(used) < 1e-6, $"{used:G6} Oxygen used on the pad");
        Assert.Equal(1, CrewAboard(s));
    }

    /// <summary>
    /// With the Oxygen gone the person suffocates as the profile says: the breathing rule's problem grows by <c>degeneration</c> a second (about 180 s to
    /// its fatal threshold of 1, scaled by the person's variance), and the mod kills them; the session takes them off the craft as a crew loss.
    /// </summary>
    [ModFact("Kerbalism", "KerbalismConfig")]
    public void Without_oxygen_the_crew_member_dies_after_about_three_minutes()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument(string.Join(",", KerbalismFromDllTests.Mods)));
        var (_, s, _) = Fly(_out);
        s.Step(1.0, 1.0);
        // The mod's resource cache puts back, once, an amount that changed outside it (its next sync writes the old total into the pod), so the tank is
        // emptied again after that step.
        Empty(s, "Oxygen");
        s.Step(1.0, 1.0);
        Empty(s, "Oxygen");
        var expected = 1.0 / RuleValue("breathing", "degeneration");
        double? died = null;
        for (var t = 1; t <= 900 && died is null; t++)
        {
            s.Step(1.0, 1.0);
            if (CrewAboard(s) == 0)
                died = t;
        }
        _out.WriteLine($"oxygen now {Sum(s, "Oxygen"):G6}; breathing problem {RuleProblem("breathing")}");
        _out.WriteLine($"oxygen emptied: crew lost after {died?.ToString(CultureInfo.InvariantCulture) ?? "never"} s (profile: {expected:G4} s at variance 0); loss {s.LastCrewLoss?.Names.FirstOrDefault()}");
        Assert.Equal(0.0, Sum(s, "Oxygen"), 9);
        Assert.NotNull(died);
        Assert.InRange(died!.Value, 0.5 * expected, 1.5 * expected);
        Assert.NotNull(s.LastCrewLoss);
    }
}
