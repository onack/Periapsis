// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Reflection;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Diagnostics: which MechJeb methods the ascent and node classes call that plan or create a manoeuvre node (a scan of the loaded DLL's method bodies:
/// the call and new-object tokens of each method, resolved to their names). It prints the calls to delta-v, circularise and node members, so a
/// node's source can be traced to the method that makes it.
/// </summary>
[Collection("NativeWorld")]
public sealed class MechJebAscentNodeCallsTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" };

    private readonly ITestOutputHelper _out;

    public MechJebAscentNodeCallsTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2")]
    public void Ascent_and_node_classes_call_these_manoeuvre_members()
    {
        var provider = CorpusCopy.Provider(new[] { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" });
        Assert.True(provider.SuppliesModule("MechJebCore"));
        var asms = provider.Loader?.Assemblies ?? new List<Assembly>();
        var names = new[] { "Circular", "DeltaV", "Maneuver", "Node", "Periapsis", "Apoapsis", "Hohmann", "Ellipse", "Transfer" };
        foreach (var asm in asms)
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException) { continue; }
            foreach (var t in types)
            {
                if (!(t.Name.Contains("Ascent", StringComparison.Ordinal) || t.Name.Contains("NodeExecutor", StringComparison.Ordinal)
                    || t.Name.Contains("Maneuver", StringComparison.Ordinal) || t.Name.Contains("Circular", StringComparison.Ordinal)))
                    continue;
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    byte[]? il;
                    try { il = m.GetMethodBody()?.GetILAsByteArray(); }
                    catch (Exception) { continue; }
                    if (il is null)
                        continue;
                    var hits = new HashSet<string>(StringComparer.Ordinal);
                    for (var i = 0; i + 4 < il.Length; i++)
                    {
                        if (il[i] != 0x28 && il[i] != 0x6F && il[i] != 0x73)
                            continue;
                        var token = BitConverter.ToInt32(il, i + 1);
                        if ((token >> 24) is not (0x06 or 0x0A or 0x2B))
                            continue;
                        try
                        {
                            var callee = asm.ManifestModule.ResolveMethod(token);
                            if (callee is null)
                                continue;
                            var n = callee.DeclaringType?.Name + "." + callee.Name;
                            if (names.Any(k => n.Contains(k, StringComparison.Ordinal)))
                                hits.Add(n);
                        }
                        catch (Exception) { }
                    }
                    if (hits.Count > 0)
                        _out.WriteLine(t.FullName + "." + m.Name + " -> " + string.Join(", ", hits.OrderBy(s => s, StringComparer.Ordinal)));
                }
            }
        }
    }

    private static readonly Dictionary<int, System.Reflection.Emit.OpCode> OpTable = BuildOpTable();

    private static Dictionary<int, System.Reflection.Emit.OpCode> BuildOpTable()
    {
        var d = new Dictionary<int, System.Reflection.Emit.OpCode>();
        foreach (var f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var oc = (System.Reflection.Emit.OpCode)f.GetValue(null)!;
            d[(ushort)oc.Value] = oc;
        }
        return d;
    }

    /// <summary>Plan 1906: the methods of the node chain whose IL is dumped (the caller, its callees, and the node placement).</summary>
    private static readonly string[] DumpedMethods =
    {
        "DriveCircularizationBurn", "PlaceManeuverNode", "DeltaVToManeuverNodeCoordinates", "PerturbedOrbit", "DeltaVToChangeInclination",
        "DeltaVToCircularize", "NextApoapsisTime", "NormalPlus", "RadialPlus", "OrbitNormal",
    };

    /// <summary>Plan 1906: the full IL of MechJeb's node chain (<see cref="DumpedMethods"/>), one instruction a line, with each token resolved.</summary>
    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2")]
    public void Drive_circularisation_burn_il_with_operands()
    {
        var provider = CorpusCopy.Provider(new[] { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" });
        Assert.True(provider.SuppliesModule("MechJebCore"));
        var asms = provider.Loader?.Assemblies ?? new List<Assembly>();
        var found = 0;
        foreach (var asm in asms)
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException) { continue; }
            foreach (var t in types)
            {
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!DumpedMethods.Contains(m.Name))
                        continue;
                    found++;
                    var body = m.GetMethodBody();
                    _out.WriteLine("== " + t.FullName + "." + m.Name + " (" + m.GetParameters().Length + " params, " + (body?.LocalVariables.Count ?? 0) + " locals)");
                    if (body is null)
                        continue;
                    foreach (var lv in body.LocalVariables)
                        _out.WriteLine("  local " + lv.LocalIndex + ": " + lv.LocalType.FullName);
                    foreach (var p in m.GetParameters())
                        _out.WriteLine("  param " + p.Position + ": " + p.ParameterType.FullName + " " + p.Name);
                    DumpIl(body.GetILAsByteArray() ?? Array.Empty<byte>(), m.Module, _out);
                }
            }
        }
        Assert.True(found > 0, "DriveCircularizationBurn not found in the loaded MechJeb assemblies");
    }

    private static void DumpIl(byte[] il, Module mod, ITestOutputHelper o)
    {
        var i = 0;
        while (i < il.Length)
        {
            var start = i;
            int key = il[i];
            i++;
            if (key == 0xFE)
            {
                key = 0xFE00 | il[i];
                i++;
            }
            if (!OpTable.TryGetValue(key, out var oc))
            {
                o.WriteLine("IL_" + start.ToString("X4") + " ?? " + key.ToString("X"));
                break;
            }
            var operand = string.Empty;
            switch (oc.OperandType)
            {
                case System.Reflection.Emit.OperandType.InlineNone:
                    break;
                case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
                    operand = "IL_" + (i + 1 + (sbyte)il[i]).ToString("X4");
                    i += 1;
                    break;
                case System.Reflection.Emit.OperandType.ShortInlineI:
                    operand = ((sbyte)il[i]).ToString();
                    i += 1;
                    break;
                case System.Reflection.Emit.OperandType.ShortInlineVar:
                    operand = il[i].ToString();
                    i += 1;
                    break;
                case System.Reflection.Emit.OperandType.InlineVar:
                    operand = BitConverter.ToUInt16(il, i).ToString();
                    i += 2;
                    break;
                case System.Reflection.Emit.OperandType.ShortInlineR:
                    operand = BitConverter.ToSingle(il, i).ToString(CultureInfo.InvariantCulture);
                    i += 4;
                    break;
                case System.Reflection.Emit.OperandType.InlineR:
                case System.Reflection.Emit.OperandType.InlineI8:
                    operand = (oc.OperandType == System.Reflection.Emit.OperandType.InlineR
                        ? BitConverter.ToDouble(il, i).ToString(CultureInfo.InvariantCulture)
                        : BitConverter.ToInt64(il, i).ToString(CultureInfo.InvariantCulture));
                    i += 8;
                    break;
                case System.Reflection.Emit.OperandType.InlineBrTarget:
                    operand = "IL_" + (i + 4 + BitConverter.ToInt32(il, i)).ToString("X4");
                    i += 4;
                    break;
                case System.Reflection.Emit.OperandType.InlineSwitch:
                {
                    var n = BitConverter.ToInt32(il, i);
                    i += 4 + 4 * n;
                    operand = "switch[" + n + "]";
                    break;
                }
                case System.Reflection.Emit.OperandType.InlineI:
                    operand = BitConverter.ToInt32(il, i).ToString(CultureInfo.InvariantCulture);
                    i += 4;
                    break;
                default:
                {
                    var tok = BitConverter.ToInt32(il, i);
                    i += 4;
                    operand = ResolveToken(mod, tok, oc.OperandType);
                    break;
                }
            }
            o.WriteLine("IL_" + start.ToString("X4") + " " + oc.Name + " " + operand);
        }
    }

    private static string ResolveToken(Module mod, int tok, System.Reflection.Emit.OperandType kind)
    {
        try
        {
            switch (kind)
            {
                case System.Reflection.Emit.OperandType.InlineString:
                    return "\"" + mod.ResolveString(tok) + "\"";
                case System.Reflection.Emit.OperandType.InlineField:
                {
                    var f = mod.ResolveField(tok)!;
                    return (f.DeclaringType?.Name ?? "?") + "." + f.Name + " : " + f.FieldType.Name;
                }
                case System.Reflection.Emit.OperandType.InlineMethod:
                {
                    var mb = mod.ResolveMethod(tok)!;
                    var ps = string.Join(",", mb.GetParameters().Select(p => p.ParameterType.Name));
                    var rt = mb is MethodInfo mi ? mi.ReturnType.Name : "ctor";
                    return (mb.DeclaringType?.FullName ?? "?") + "::" + mb.Name + "(" + ps + ") -> " + rt;
                }
                case System.Reflection.Emit.OperandType.InlineType:
                    return "type " + mod.ResolveType(tok).FullName;
                case System.Reflection.Emit.OperandType.InlineSig:
                    return "sig 0x" + tok.ToString("X8");
                default:
                {
                    var mem = mod.ResolveMember(tok);
                    return "member " + (mem?.DeclaringType?.Name ?? "?") + "." + (mem?.Name ?? "?");
                }
            }
        }
        catch (Exception e)
        {
            return "tok 0x" + tok.ToString("X8") + " (" + e.GetType().Name + ")";
        }
    }
}
