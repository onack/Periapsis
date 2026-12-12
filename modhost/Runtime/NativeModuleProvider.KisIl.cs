// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using System.Text;

namespace Periapsis.ModHost.Native;

public sealed partial class NativeModuleProvider
{
    /// <summary>
    /// Opt-in reader (plan 2139): the IL of one method of a loaded mod's own DLL, one instruction a line (offset, opcode, the resolved operand, and the target
    /// of a branch), for working out how a mod decides something. Reads the mod's assembly only; nothing is run. Unknown opcodes stop the listing. No scenario
    /// calls it by default; a harness scenario that wants a listing calls it directly.
    /// </summary>
    public string KisFlightIl(string typeName, string methodName, string assemblyName = "KIS")
    {
        // Plan 2317: any loaded assembly by its simple name (the TAC probe reads TacLifeSupport's methods the same way).
        var asm = NativeModLoadContext.LiveAssembly(assemblyName);
        var type = asm?.GetType(typeName, throwOnError: false);
        if (type is null)
            return "no type " + typeName;
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var methods = type.GetMethods(all).Where(m => m.Name == methodName).ToList();
        // A coroutine's body is the MoveNext of its compiler-made nested type (<Name>d__N).
        if (methods.Count == 0)
            foreach (var nested in type.GetNestedTypes(all))
                if (nested.Name.Contains("<" + methodName + ">", System.StringComparison.Ordinal))
                    methods.AddRange(nested.GetMethods(all).Where(m => m.Name == "MoveNext"));
        if (methods.Count == 0)
            return $"no method {methodName} on {typeName}; methods: " + string.Join(", ", type.GetMethods(all).Select(m => m.Name).Distinct());
        var sb = new StringBuilder();
        foreach (var method in methods)
        {
            sb.AppendLine($"== {typeName}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})");
            var body = method.GetMethodBody();
            if (body is null)
            {
                sb.AppendLine("(no body)");
                continue;
            }
            var il = body.GetILAsByteArray() ?? System.Array.Empty<byte>();
            var module = method.Module;
            var i = 0;
            while (i < il.Length)
            {
                var at = i;
                int op = il[i++];
                if (op == 0xFE)
                {
                    if (i >= il.Length)
                        break;
                    op = 0xFE00 | il[i++];
                }
                var (name, kind) = OpcodeInfo(op);
                if (name is null)
                {
                    sb.AppendLine($"{at:X4}: unknown opcode 0x{op:X} (listing stops)");
                    break;
                }
                var operand = "";
                var next = i;
                switch (kind)
                {
                    case 'n': break;
                    case 'b': // short branch
                        {
                            var target = i + 1 + (sbyte)il[i];
                            i += 1;
                            next = i;
                            operand = $"-> {target:X4}";
                            break;
                        }
                    case 'B': // long branch
                        {
                            var rel = System.BitConverter.ToInt32(il, i);
                            i += 4;
                            next = i;
                            operand = $"-> {i + rel:X4}";
                            break;
                        }
                    case 'S': // switch
                        {
                            var count = System.BitConverter.ToInt32(il, i);
                            i += 4 + 4 * count;
                            next = i;
                            operand = $"switch {count} targets";
                            break;
                        }
                    case 't': // token
                        {
                            var token = System.BitConverter.ToInt32(il, i);
                            i += 4;
                            next = i;
                            operand = ResolveToken(module, token);
                            break;
                        }
                    case '1': i += 1; next = i; operand = il[i - 1].ToString(); break;
                    case '2': i += 2; next = i; operand = System.BitConverter.ToUInt16(il, i - 2).ToString(); break;
                    case '4': i += 4; next = i; operand = System.BitConverter.ToInt32(il, i - 4).ToString(); break;
                    case '8': i += 8; next = i; break;
                }
                sb.AppendLine($"{at:X4}: {name} {operand}".TrimEnd());
            }
        }
        return sb.ToString();
    }

    private static string ResolveToken(Module module, int token)
    {
        try
        {
            if (module.ResolveMember(token, null, null) is { } member)
                return member.DeclaringType?.Name + "::" + member.Name;
        }
        catch (System.Exception)
        {
            // Not a member token (a type, a string, a signature): show the token.
        }
        try
        {
            return "\"" + module.ResolveString(token) + "\"";
        }
        catch (System.Exception)
        {
            return "token 0x" + token.ToString("X8");
        }
    }

    /// <summary>The name and operand kind of an opcode (kinds: n none, b short branch, B long branch, S switch, t token, 1/2/4/8 an immediate of that size).</summary>
    private static (string? Name, char Kind) OpcodeInfo(int op) => op switch
    {
        0x00 => ("nop", 'n'),
        0x01 => ("break", 'n'),
        >= 0x02 and <= 0x05 => ("ldarg." + (op - 2), 'n'),
        >= 0x06 and <= 0x09 => ("ldloc." + (op - 6), 'n'),
        >= 0x0A and <= 0x0D => ("stloc." + (op - 0x0A), 'n'),
        0x0E => ("ldarg.s", '1'),
        0x0F => ("ldarga.s", '1'),
        0x10 => ("starg.s", '1'),
        0x11 => ("ldloc.s", '1'),
        0x12 => ("ldloca.s", '1'),
        0x13 => ("stloc.s", '1'),
        0x14 => ("ldnull", 'n'),
        0x15 => ("ldc.i4.m1", 'n'),
        >= 0x16 and <= 0x1E => ("ldc.i4." + (op - 0x16), 'n'),
        0x1F => ("ldc.i4.s", '1'),
        0x20 => ("ldc.i4", '4'),
        0x21 => ("ldc.i8", '8'),
        0x22 => ("ldc.r4", '4'),
        0x23 => ("ldc.r8", '8'),
        0x25 => ("dup", 'n'),
        0x26 => ("pop", 'n'),
        0x27 => ("jmp", 't'),
        0x28 => ("call", 't'),
        0x29 => ("calli", 't'),
        0x2A => ("ret", 'n'),
        >= 0x2B and <= 0x37 => (ShortBranchName(op), 'b'),
        0x38 => ("br", 'B'),
        0x39 => ("brfalse", 'B'),
        0x3A => ("brtrue", 'B'),
        >= 0x3B and <= 0x44 => (LongBranchName(op), 'B'),
        0x45 => ("switch", 'S'),
        >= 0x46 and <= 0x6E => ("op_" + op.ToString("X2"), 'n'),
        0x6F => ("callvirt", 't'),
        0x70 => ("cpobj", 't'),
        0x71 => ("ldobj", 't'),
        0x72 => ("ldstr", 't'),
        0x73 => ("newobj", 't'),
        0x74 => ("castclass", 't'),
        0x75 => ("isinst", 't'),
        0x76 => ("conv.r.un", 'n'),
        0x79 => ("unbox", 't'),
        0x7A => ("throw", 'n'),
        0x7B => ("ldfld", 't'),
        0x7C => ("ldflda", 't'),
        0x7D => ("stfld", 't'),
        0x7E => ("ldsfld", 't'),
        0x7F => ("ldsflda", 't'),
        0x80 => ("stsfld", 't'),
        0x81 => ("stobj", 't'),
        >= 0x82 and <= 0x8B => ("op_" + op.ToString("X2"), 'n'),
        0x8C => ("box", 't'),
        0x8D => ("newarr", 't'),
        0x8E => ("ldlen", 'n'),
        0x8F => ("ldelema", 't'),
        >= 0x90 and <= 0xA2 => ("op_" + op.ToString("X2"), 'n'),
        0xA3 => ("ldelem", 't'),
        0xA4 => ("stelem", 't'),
        0xA5 => ("unbox.any", 't'),
        >= 0xB3 and <= 0xB6 => ("op_" + op.ToString("X2"), 'n'),
        0xC2 => ("refanyval", 't'),
        0xC3 => ("ckfinite", 'n'),
        0xC6 => ("mkrefany", 't'),
        0xD0 => ("ldtoken", 't'),
        >= 0xD1 and <= 0xDB => ("op_" + op.ToString("X2"), 'n'),
        0xDF or 0xE0 => ("op_" + op.ToString("X2"), 'n'),
        0xDC => ("endfinally", 'n'),
        0xDD => ("leave", 'B'),
        0xDE => ("leave.s", 'b'),
        0xFE00 => (null, 'n'),
        0xFE09 => ("ldarg", '2'),
        0xFE0A => ("ldarga", '2'),
        0xFE0B => ("starg", '2'),
        0xFE0C => ("ldloc", '2'),
        0xFE0D => ("ldloca", '2'),
        0xFE0E => ("stloc", '2'),
        0xFE0F => ("localloc", 'n'),
        0xFE15 => ("initobj", 't'),
        0xFE16 => ("constrained.", 't'),
        0xFE1C => ("sizeof", 't'),
        0xFE01 => ("ceq", 'n'),
        0xFE02 => ("cgt", 'n'),
        0xFE03 => ("cgt.un", 'n'),
        0xFE04 => ("clt", 'n'),
        0xFE05 => ("clt.un", 'n'),
        0xFE13 => ("volatile.", 'n'),
        0xFE14 => ("tail.", 'n'),
        0xFE06 => ("ldftn", 't'),
        0xFE07 => ("ldvirtftn", 't'),
        _ => (null, 'n'),
    };

    private static string ShortBranchName(int op) => op switch
    {
        0x2B => "br.s",
        0x2C => "brfalse.s",
        0x2D => "brtrue.s",
        0x2E => "beq.s",
        0x2F => "bge.s",
        0x30 => "bgt.s",
        0x31 => "ble.s",
        0x32 => "blt.s",
        0x33 => "bne.un.s",
        0x34 => "bge.un.s",
        0x35 => "bgt.un.s",
        0x36 => "ble.un.s",
        _ => "blt.un.s",
    };

    private static string LongBranchName(int op) => op switch
    {
        0x3B => "beq",
        0x3C => "bge",
        0x3D => "bgt",
        0x3E => "ble",
        0x3F => "blt",
        0x40 => "bne.un",
        0x41 => "bge.un",
        0x42 => "bgt.un",
        0x43 => "ble.un",
        _ => "blt.un",
    };
}
