// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1953: an IL token scan of KIS's inventory GUI (diagnostic). For each method declared on the inventory module and on the classes whose names say
/// they draw the inventory or its context menu, the call and member tokens of its body are resolved to names, and the ones that read the mouse button,
/// draw a window or button, or drop an item are printed. It shows how the item context menu is opened and whether it is a window of its own.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KisInventoryGuiIlTests
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "KIS", "KAS" };

    private readonly ITestOutputHelper _out;

    public KisInventoryGuiIlTests(ITestOutputHelper output) => _out = output;

    private static readonly string[] Interesting = { "get_button", "get_type", "get_current", "GUI.Window", "GUI.Button", "GUILayout.Button", "Drop", "Context",
        "GuiContextMenu", "get_mousePosition", "GUI.Label", "GUI.Toggle", "get_isMouse", "Use", "ShowContext", "GUI.Box", "GUIUtility",
        "Window", "BeginArea", "GUILayout.Begin", "GUI.Begin", "DrawTexture", "GetRect", "Button", "ToggleInventory", "get_showGui" };

    [ModFact("KIS", "KAS")]
    public void Kis_inventory_gui_methods_call_these_members()
    {
        var root = ModTier.RootRequired(Needs);
        var loader = NativeModLoader.Load(Path.Combine(root, "GameData"), "KIS");
        _ = loader;
        var kis = NativeModLoadContext.LiveAssembly("KIS")!;
        Type[] types;
        try { types = kis.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
        var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var t in types.Where(t => t.Name.Contains("Inventory", StringComparison.Ordinal) || t.Name.Contains("Context", StringComparison.Ordinal)
            || t.Name.Contains("Pickup", StringComparison.Ordinal) || t.Name.Contains("Item", StringComparison.Ordinal)).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            foreach (var m in t.GetMethods(flags).OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                byte[]? il;
                try { il = m.GetMethodBody()?.GetILAsByteArray(); }
                catch (Exception) { continue; }
                if (il is null)
                    continue;
                var hits = new SortedSet<string>(StringComparer.Ordinal);
                for (var i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] != 0x28 && il[i] != 0x6F && il[i] != 0x73 && il[i] != 0x80 && il[i] != 0x7C && il[i] != 0x7D && il[i] != 0x7E)
                        continue;
                    var token = BitConverter.ToInt32(il, i + 1);
                    if ((token >> 24) is not (0x06 or 0x0A or 0x2B or 0x04))
                        continue;
                    try
                    {
                        string? n = null;
                        if (il[i] is 0x80 or 0x7C or 0x7D or 0x7E)
                        {
                            var field = kis.ManifestModule.ResolveField(token)!;
                            n = "field " + (field.DeclaringType?.Name ?? "?") + "." + field.Name;
                        }
                        else if (kis.ManifestModule.ResolveMethod(token) is { } callee)
                        {
                            n = (callee.DeclaringType?.Name ?? "?") + "." + callee.Name;
                        }
                        if (n is not null && Interesting.Any(k => n.Contains(k, StringComparison.Ordinal)))
                            hits.Add(n);
                    }
                    catch (Exception) { }
                }
                if (hits.Count > 0)
                    _out.WriteLine(t.FullName + "." + m.Name + " -> " + string.Join(", ", hits));
            }
        }
    }

    /// <summary>Plan 1956 (diagnostic): the control flow of the named methods, one line an instruction, calls and fields by name, branches by target.</summary>
    [ModFact("KIS", "KAS")]
    public void Kis_method_control_flow()
    {
        var root = ModTier.RootRequired(Needs);
        _ = NativeModLoader.Load(Path.Combine(root, "GameData"), "KIS");
        var assemblyName = Environment.GetEnvironmentVariable("PERIAPSIS_IL_ASSEMBLY") ?? "KIS";
        var kis = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assemblyName)
            // a library KIS references (KSPDev_Utils) is loaded on first use: ask for it by the reference
            ?? Assembly.Load(NativeModLoadContext.LiveAssembly("KIS")!.GetReferencedAssemblies().First(r => r.Name!.StartsWith(assemblyName, StringComparison.Ordinal)));
        var wanted = (Environment.GetEnvironmentVariable("PERIAPSIS_IL_METHODS") ?? "ModuleKISInventory.GuiContextMenu").Split(',', StringSplitOptions.RemoveEmptyEntries);
        Type[] types;
        try { types = kis.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
        var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var t in types)
            foreach (var m in t.GetMethods(flags))
            {
                if (!wanted.Contains(t.Name + "." + m.Name))
                    continue;
                byte[]? il;
                try { il = m.GetMethodBody()?.GetILAsByteArray(); }
                catch (Exception e) { _out.WriteLine("== " + t.Name + "." + m.Name + " unreadable: " + e.GetType().Name); continue; }
                if (il is null)
                    continue;
                _out.WriteLine("== " + t.Name + "." + m.Name);
                var i = 0;
                while (i < il.Length)
                {
                    var at = i;
                    var op = il[i];
                    var len = 1;
                    var text = "";
                    if (op == 0xFE)
                    {
                        var op2 = il[i + 1];
                        len = 2 + op2 switch { 0x06 or 0x07 or 0x15 or 0x16 or 0x1C => 4, 0x09 or 0x0A or 0x0B or 0x0C or 0x0D or 0x0E => 2, 0x12 or 0x13 or 0x14 or 0x19 => 1, _ => 0 };
                        text = "prefix FE " + op2.ToString("X2");
                        i += len;
                        _out.WriteLine($"{at:X4} {text}");
                        continue;
                    }
                    int Tok() => BitConverter.ToInt32(il, i + 1);
                    string Member(int token)
                    {
                        try
                        {
                            if (kis.ManifestModule.ResolveMember(token) is { } mem)
                                return (mem.DeclaringType?.Name ?? "?") + "." + mem.Name;
                        }
                        catch (Exception) { }
                        try { return "token " + token.ToString("X8") + (kis.ManifestModule.ResolveString(token) is { } s ? " \"" + s + "\"" : ""); }
                        catch (Exception) { return "token " + token.ToString("X8"); }
                    }
                    if (op == 0x15) text = "ldc.i4 -1";
                    else if (op >= 0x16 && op <= 0x1E) text = "ldc.i4 " + (op - 0x16);
                    else if (op == 0x1F) { len = 2; text = "ldc.i4.s " + (sbyte)il[i + 1]; }
                    else if (op is >= 0x0E and <= 0x13 or 0xDE) { len = 2; text = "op " + op.ToString("X2") + " " + il[i + 1]; }
                    else if (op is 0x20 or 0x22) { len = 5; text = "ldc " + BitConverter.ToInt32(il, i + 1); }
                    else if (op is 0x21 or 0x23) { len = 9; text = "ldc8"; }
                    else if (op is 0x27 or 0x28 or 0x29 or 0x6F or 0x70 or 0x71 or 0x73 or 0x74 or 0x75 or 0x79 or >= 0x7B and <= 0x81 or 0x8C or 0x8D or 0x8F
                        or 0xA3 or 0xA4 or 0xA5 or 0xC2 or 0xC6 or 0xD0 or 0xDD)
                    {
                        len = 5;
                        var name = op switch { 0x28 => "call ", 0x6F => "callvirt ", 0x73 => "newobj ", 0x7B => "ldfld ", 0x7C => "ldflda ", 0x7D => "stfld ",
                            0x7E => "ldsfld ", 0x80 => "stsfld ", 0x7F => "ldsflda ", 0x74 => "castclass ", 0x75 => "isinst ", _ => "op " + op.ToString("X2") + " " };
                        text = name + Member(Tok());
                    }
                    else if (op == 0x72) { len = 5; text = "ldstr " + Member(Tok()); }
                    else if (op is >= 0x2B and <= 0x37) { len = 2; text = "br.s " + op.ToString("X2") + " -> " + (i + 2 + (sbyte)il[i + 1]).ToString("X4"); }
                    else if (op is >= 0x38 and <= 0x44) { len = 5; text = "br " + op.ToString("X2") + " -> " + (i + 5 + BitConverter.ToInt32(il, i + 1)).ToString("X4"); }
                    else if (op == 0x45) { var n = BitConverter.ToInt32(il, i + 1); len = 5 + 4 * n; text = "switch " + n; }
                    else text = "op " + op.ToString("X2");
                    i += len;
                    _out.WriteLine($"{at:X4} {text}");
                }
            }
    }

    /// <summary>
    /// Plan 1956 (diagnostic): the carried-item path. Every method of the inventory module, the item and the pick-up whose body names a member with
    /// Equip, Carr, Hand, Unequip or Eva, with all its call and field names (not filtered), so the menu's Equip and the carried slot's Drop are read from the IL.
    /// </summary>
    [ModFact("KIS", "KAS")]
    public void Kis_carried_item_path_calls()
    {
        var root = ModTier.RootRequired(Needs);
        _ = NativeModLoader.Load(Path.Combine(root, "GameData"), "KIS");
        var kis = NativeModLoadContext.LiveAssembly("KIS")!;
        Type[] types;
        try { types = kis.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
        var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var keys = new[] { "Equip", "Carr", "Hand", "Eva", "Drop", "Pickup", "Dragged" };
        foreach (var t in types.Where(t => t.Name is "ModuleKISInventory" or "KIS_Item" or "KISAddonPickup" or "KIS_Shared").OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            foreach (var m in t.GetMethods(flags).OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                byte[]? il;
                try { il = m.GetMethodBody()?.GetILAsByteArray(); }
                catch (Exception) { continue; }
                if (il is null)
                    continue;
                var names = new List<string>();
                for (var i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] != 0x28 && il[i] != 0x6F && il[i] != 0x73 && il[i] != 0x80 && il[i] != 0x7C && il[i] != 0x7D && il[i] != 0x7E)
                        continue;
                    var token = BitConverter.ToInt32(il, i + 1);
                    if ((token >> 24) is not (0x06 or 0x0A or 0x2B or 0x04))
                        continue;
                    try
                    {
                        if (il[i] is 0x80 or 0x7C or 0x7D or 0x7E)
                        {
                            var field = kis.ManifestModule.ResolveField(token)!;
                            names.Add("field " + (field.DeclaringType?.Name ?? "?") + "." + field.Name);
                        }
                        else if (kis.ManifestModule.ResolveMethod(token) is { } callee)
                            names.Add((callee.DeclaringType?.Name ?? "?") + "." + callee.Name);
                    }
                    catch (Exception) { }
                }
                if (names.Any(n => keys.Any(k => n.Contains(k, StringComparison.Ordinal))) || m.Name.Contains("Equip", StringComparison.Ordinal)
                    || m.Name.Contains("Gui", StringComparison.Ordinal))
                    _out.WriteLine(t.Name + "." + m.Name + " -> " + string.Join(", ", names.Distinct()));
            }
        }
    }

    /// <summary>
    /// Plan 1962 (diagnostic): every method and constructor of the KIS assembly that writes a field named <c>carriable</c> (the flag the item's Drop button
    /// needs: <c>GuiContextMenu</c> offers Drop only for a carriable item in a kerbal's inventory). Printed, not asserted.
    /// </summary>
    [ModFact("KIS", "KAS")]
    public void Kis_carriable_writers()
    {
        var root = ModTier.RootRequired(Needs);
        _ = NativeModLoader.Load(Path.Combine(root, "GameData"), "KIS");
        var kis = NativeModLoadContext.LiveAssembly("KIS")!;
        Type[] types;
        try { types = kis.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
        var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var t in types)
        {
            var bodies = t.GetMethods(flags).Cast<MethodBase>().Concat(t.GetConstructors(flags)).ToList();
            foreach (var m in bodies)
            {
                byte[]? il;
                try { il = m.GetMethodBody()?.GetILAsByteArray(); }
                catch (Exception) { continue; }
                if (il is null)
                    continue;
                for (var i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] is not (0x7D or 0x80))
                        continue;
                    try
                    {
                        var field = kis.ManifestModule.ResolveField(BitConverter.ToInt32(il, i + 1));
                        if (field is not null && field.Name == "carriable")
                            _out.WriteLine("carriable written in " + t.FullName + "." + (m.IsConstructor ? ".ctor" : m.Name) + " (" + field.DeclaringType?.Name + ")");
                    }
                    catch (Exception) { }
                }
            }
        }
    }

    /// <summary>
    /// Plan 1959 (diagnostic): where KIS writes an inventory's <c>invType</c> and where it names <c>ModuleKISInventory</c> (a string literal, or a call
    /// that adds a module). Every method and constructor of the KIS assembly is read from its IL. The writes are printed, and at least one is required:
    /// the kerbal's inventory is built by KIS's code (no config gives a kerbal one, plan 1958), so a write has to exist.
    /// </summary>
    [ModFact("KIS", "KAS")]
    public void Kis_invtype_writers()
    {
        var root = ModTier.RootRequired(Needs);
        _ = NativeModLoader.Load(Path.Combine(root, "GameData"), "KIS");
        var kis = NativeModLoadContext.LiveAssembly("KIS")!;
        Type[] types;
        try { types = kis.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
        var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var invTypeWriters = new SortedSet<string>(StringComparer.Ordinal);
        var namingMethods = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var t in types)
        {
            var bodies = t.GetMethods(flags).Cast<MethodBase>().Concat(t.GetConstructors(flags)).ToList();
            foreach (var m in bodies)
            {
                byte[]? il;
                try { il = m.GetMethodBody()?.GetILAsByteArray(); }
                catch (Exception) { continue; }
                if (il is null)
                    continue;
                var where = t.FullName + "." + (m.IsConstructor ? ".ctor" : m.Name);
                for (var i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] is not (0x7D or 0x80 or 0x72 or 0x28 or 0x73))
                        continue;
                    var token = BitConverter.ToInt32(il, i + 1);
                    try
                    {
                        if (il[i] is 0x7D or 0x80)
                        {
                            if ((token >> 24) is 0x04 or 0x0A && kis.ManifestModule.ResolveField(token) is { } field && field.Name == "invType")
                                invTypeWriters.Add(where + " (" + (il[i] == 0x7D ? "stfld" : "stsfld") + ")");
                        }
                        else if (il[i] == 0x72)
                        {
                            if ((token >> 24) == 0x70 && kis.ManifestModule.ResolveString(token) is { } s && s.Contains("ModuleKISInventory", StringComparison.Ordinal))
                                namingMethods.Add(where + " (ldstr \"" + s + "\")");
                        }
                        else if ((token >> 24) is 0x06 or 0x0A && kis.ManifestModule.ResolveMethod(token) is { } callee
                            && callee.Name is "AddModule" or "AddComponent" or "AddPartModule")
                            namingMethods.Add(where + " (" + callee.Name + ")");
                    }
                    catch (Exception) { }
                }
            }
        }
        foreach (var w in invTypeWriters)
            _out.WriteLine("invType written: " + w);
        foreach (var w in namingMethods)
            _out.WriteLine("module named or added: " + w);
        Assert.NotEmpty(invTypeWriters);
    }
}
