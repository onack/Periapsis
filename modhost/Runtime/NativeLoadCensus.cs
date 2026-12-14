// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text;

namespace Periapsis.ModHost.Native;

/// <summary>One DLL's row of the load census.</summary>
/// <param name="Dll">The file name.</param>
/// <param name="TypesDefined">Types the DLL defines (metadata rows, the module type excluded).</param>
/// <param name="TypesFailed">Of those, how many did not load.</param>
/// <param name="Methods">Non-generic methods with a body on the loaded types.</param>
/// <param name="MethodsFailed">Of those, how many the JIT could not compile (a member or type the stand-ins lack).</param>
/// <param name="StandInRefs">Member references into a stand-in assembly.</param>
/// <param name="StandInMissing">Of those, how many our stand-ins do not define.</param>
/// <param name="Addons">The DLL's addon classes and their start scene, as the attribute blob gives it.</param>
/// <param name="Scenarios">The DLL's scenario module classes.</param>
/// <param name="Error">Why the DLL itself did not load, or null.</param>
/// <param name="GameRefs">Plan 1621: type and member references into any game-side assembly (<c>Assembly-CSharp*</c>, <c>UnityEngine</c>,
/// <c>UnityEngine.*</c>), whether we stand in for that assembly or not.</param>
/// <param name="GameMissing">Of those, how many our stand-ins do not define (every reference into an assembly we do not stand in for counts).</param>
public sealed record NativeCensusRow(string Dll, int TypesDefined, int TypesFailed, int Methods, int MethodsFailed, int StandInRefs, int StandInMissing,
    IReadOnlyList<string> Addons, IReadOnlyList<string> Scenarios, string? Error, int GameRefs = 0, int GameMissing = 0);

/// <summary>A stand-in member (or type) some DLLs reference and the stand-ins lack.</summary>
/// <param name="Member">"<c>Assembly!Type::member(signature)</c>", or "<c>Assembly!Type</c>" for a missing type.</param>
/// <param name="Dlls">The DLLs that reference it.</param>
public sealed record NativeCensusMissing(string Member, IReadOnlyList<string> Dlls);

/// <summary>
/// Plan 1620: the broad load census of the native mod DLL layer. Every DLL of a corpus's <c>GameData</c> is loaded into one load context (as the original
/// loads all plugins into one domain [P]); for each it counts the types that load, the methods the JIT compiles (<see cref="RuntimeHelpers.PrepareMethod(RuntimeMethodHandle)"/>
/// compiles a body without running it, so a reference the stand-ins lack fails there, as it would the first time the game called it), and from the DLL's
/// own metadata (as <c>modsigs</c> reads it) every member reference into a stand-in assembly that our stand-ins do not define. A member counts as present
/// when a type of that name in the stand-in, or one of its base types, has a field (for a field reference), or a method/constructor/accessor of that name
/// whose parameter and return types print the same (for a method reference). Only metadata and our own assemblies are read; the mods' code is compiled,
/// never run.
/// </summary>
public static class NativeLoadCensus
{
    /// <summary>Plan 1621: the last run's game-side references per referenced assembly (summed over the DLLs): references, and of those missing.</summary>
    public static Dictionary<string, (int Refs, int Missing)> LastAssemblyCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Plan 1634: the last run's methods the JIT could not compile: "dll, type::method, why" (the census counted them; now it names them).</summary>
    public static List<string> LastFailedMethods { get; } = new();

    /// <summary>Plan 2332 slice J: the DLLs the last <see cref="Run"/> left out because they need a newer game (file, tab, the version).</summary>
    public static List<string> LastNotStarted { get; } = new();

    /// <summary>
    /// Plan 1635: the last run's overrides that do not match the stand-in they override, found from metadata before any type loads: "dll, type::method, why".
    /// A mod method that overrides (virtual, reusing its slot) a stand-in base method of the same name and parameter count must find that method virtual and
    /// at the same access; otherwise the runtime refuses the whole type (plan 1634 found <c>GetMessageComplete</c> only from the type-load reason).
    /// </summary>
    public static List<string> LastOverrideFaults { get; } = new();

    /// <summary>Plan 1635: the override faults of one DLL (see <see cref="LastOverrideFaults"/>). A base type chain is followed through the DLL's own types to
    /// the first stand-in type; a base in another mod DLL is not followed [P: missed, never misreported].</summary>
    public static IReadOnlyList<string> OverrideFaults(string dllPath)
    {
        var faults = new List<string>();
        using var pe = new PEReader(File.OpenRead(dllPath));
        if (!pe.HasMetadata)
            return faults;
        var md = pe.GetMetadataReader();
        foreach (var th in md.TypeDefinitions)
        {
            var td = md.GetTypeDefinition(th);
            var standIn = StandInBase(md, td, 0);
            if (standIn is null)
                continue;
            foreach (var mh in td.GetMethods())
            {
                var m = md.GetMethodDefinition(mh);
                var attrs = m.Attributes;
                if ((attrs & MethodAttributes.Virtual) == 0 || (attrs & MethodAttributes.NewSlot) != 0)
                    continue;
                var name = md.GetString(m.Name);
                var count = m.GetParameters().Count(p => md.GetParameter(p).SequenceNumber > 0);
                var candidates = new List<MethodInfo>();
                for (var t = standIn; t is not null; t = t.BaseType)
                    candidates.AddRange(t.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .Where(x => x.Name == name && x.GetParameters().Length == count));
                if (candidates.Count == 0)
                    continue; // nothing of that name to override: a missing member, which the reference count already reports
                if (!candidates.Any(c => c.IsVirtual && !c.IsFinal))
                {
                    faults.Add($"{TypeName(md, td)}::{name}\tdispatch: overrides {standIn.FullName}::{name}, which is not virtual in the stand-in (the type loads; a call through the base never reaches the mod)");
                    continue;
                }
                var access = attrs & MethodAttributes.MemberAccessMask;
                if (!candidates.Any(c => c.IsVirtual && !Narrower(access, c.Attributes & MethodAttributes.MemberAccessMask)))
                {
                    var theirs = candidates.First(c => c.IsVirtual).Attributes & MethodAttributes.MemberAccessMask;
                    faults.Add($"{TypeName(md, td)}::{name}\tload: {access} in the mod, {theirs} in the stand-in {standIn.FullName} (an override may not narrow access: the type will not load)");
                }
            }
        }
        return faults;
    }

    /// <summary>True when an override's access is narrower than the method it overrides (the runtime refuses that; widening is allowed). An override from
    /// another assembly of a protected-internal method is protected.</summary>
    private static bool Narrower(MethodAttributes ours, MethodAttributes theirs) =>
        !(theirs == MethodAttributes.FamORAssem && ours == MethodAttributes.Family) && (int)ours < (int)theirs;

    private static string TypeName(MetadataReader md, TypeDefinition td)
    {
        var ns = md.GetString(td.Namespace);
        var n = md.GetString(td.Name);
        return ns.Length > 0 ? ns + "." + n : n;
    }

    /// <summary>The first stand-in type on a type's base chain (through the same DLL's types), or null.</summary>
    private static Type? StandInBase(MetadataReader md, TypeDefinition td, int depth)
    {
        if (depth > 32 || td.BaseType.IsNil)
            return null;
        switch (td.BaseType.Kind)
        {
            case HandleKind.TypeDefinition:
                return StandInBase(md, md.GetTypeDefinition((TypeDefinitionHandle)td.BaseType), depth + 1);
            case HandleKind.TypeReference:
                var (asm, name) = ReferenceName(md, (TypeReferenceHandle)td.BaseType);
                return asm is not null && NativeModLoadContext.StandIns.TryGetValue(asm, out var sa) ? sa.GetType(name, false) : null;
            default:
                return null; // a generic instantiation as a base: not followed
        }
    }

    private static (string? Assembly, string Name) ReferenceName(MetadataReader md, TypeReferenceHandle h)
    {
        var tr = md.GetTypeReference(h);
        var ns = md.GetString(tr.Namespace);
        var n = md.GetString(tr.Name);
        var own = ns.Length > 0 ? ns + "." + n : n;
        switch (tr.ResolutionScope.Kind)
        {
            case HandleKind.AssemblyReference:
                return (md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)tr.ResolutionScope).Name), own);
            case HandleKind.TypeReference:
                var (asm, outer) = ReferenceName(md, (TypeReferenceHandle)tr.ResolutionScope);
                return (asm, outer + "+" + n);
            default:
                return (null, own);
        }
    }

    /// <summary>Plan 1621: whether an assembly name is game-side (the game's own or the engine's), whether or not we stand in for it.</summary>
    public static bool GameSide(string assembly) =>
        NativeModLoadContext.StandIns.ContainsKey(assembly) || assembly.StartsWith("Assembly-CSharp", StringComparison.OrdinalIgnoreCase)
        || string.Equals(assembly, "UnityEngine", StringComparison.OrdinalIgnoreCase) || assembly.StartsWith("UnityEngine.", StringComparison.OrdinalIgnoreCase);

    /// <summary>The census of every DLL under <paramref name="gameData"/> (any depth). <paramref name="missing"/>: the missing members, most-referenced first.</summary>
    public static IReadOnlyList<NativeCensusRow> Run(string gameData, out IReadOnlyList<NativeCensusMissing> missing)
    {
        // Plan 1912: the census loads each DLL and runs its type initialisers, so a protected corpus is read through the run's overlay (a copy of its
        // GameData entries), never in place: the mods' static constructors write their settings beside their DLLs.
        var install = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameData)));
        if (install is not null && Periapsis.ModHost.Native.Game.ModWriteOverlay.IsProtected(install))
            gameData = Path.Combine(Periapsis.ModHost.Native.Game.ModWriteOverlay.Seed(install, Directory.GetFileSystemEntries(gameData).Select(Path.GetFileName).Where(n => n is not null).Select(n => n!)), "GameData");
        var dlls = Directory.GetFiles(gameData, "*.dll", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        // Plan 2332 slice J: a DLL that needs a newer game is not started by the original's loader nor by the host (NeedsNewerGame), so it is not loaded
        // here either: the burst mod's "*.zRetooled.dll" copies share their assembly name with the plain copies and failed with FileLoadException.
        LastNotStarted.Clear();
        foreach (var (path, needs) in NativeModLoader.NeedsNewerGame(dlls))
        {
            dlls.Remove(path);
            LastNotStarted.Add(Path.GetFileName(path) + "\tneeds game version " + needs);
        }
        var bySimple = dlls.GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var context = new NativeModLoadContext("modhost-census", bySimple);
        var rows = new List<NativeCensusRow>();
        var missingBy = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        LastAssemblyCounts.Clear();
        LastFailedMethods.Clear();
        LastOverrideFaults.Clear();
        foreach (var path in dlls)
        {
            var file = Path.GetFileName(path);
            // Plan 1634: a kind reference counts only for a stand-in type that exists (a missing type is already one missing reference).
            var all = StandInReferences(path, out var defined, out var addons, out var scenarios)
                .Where(r => r.Member is not ("[valuetype]" or "[class]") || (NativeModLoadContext.StandIns.TryGetValue(r.Assembly, out var sa) && (sa.GetType(r.Type, false) ?? (r.Assembly == "UnityEngine" ? ModAssemblyRewriter.ForwardedType(r.Type) : null)) is not null)).ToList();
            // The stand-in measure of plan 1620 (references into assemblies we stand in for) and, plan 1621, the game-side measure (every game assembly).
            var refs = all.Where(r => NativeModLoadContext.StandIns.ContainsKey(r.Assembly)).ToList();
            var absent = 0;
            var gameAbsent = 0;
            foreach (var r in all)
            {
                var present = Present(r);
                LastAssemblyCounts.TryGetValue(r.Assembly, out var c);
                LastAssemblyCounts[r.Assembly] = (c.Refs + 1, c.Missing + (present ? 0 : 1));
                if (!present)
                {
                    gameAbsent++;
                    if (NativeModLoadContext.StandIns.ContainsKey(r.Assembly))
                        absent++;
                    (missingBy.TryGetValue(r.Key, out var set) ? set : missingBy[r.Key] = new SortedSet<string>(StringComparer.OrdinalIgnoreCase)).Add(file);
                }
            }
            foreach (var fault in OverrideFaults(path))
                LastOverrideFaults.Add(file + "\t" + fault);
            Assembly asm;
            try
            {
                asm = context.LoadMod(path); // plan 1635: as the runtime loads it (with the framework redirects of ModAssemblyRewriter)
            }
            catch (Exception e)
            {
                rows.Add(new NativeCensusRow(file, defined, defined, 0, 0, refs.Count, absent, addons, scenarios, e.GetType().Name + ": " + e.Message, all.Count, gameAbsent));
                continue;
            }
            Type?[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = e.Types;
                // Plan 1634: why types did not load, once per reason.
                foreach (var why in e.LoaderExceptions.Where(x => x is not null).Select(x => x!.Message).Distinct())
                    LastFailedMethods.Add($"{file}\t(type load)\t{why}");
            }
            catch (Exception e)
            {
                rows.Add(new NativeCensusRow(file, defined, defined, 0, 0, refs.Count, absent, addons, scenarios, e.GetType().Name + ": " + e.Message, all.Count, gameAbsent));
                continue;
            }
            var loaded = types.Count(t => t is not null);
            int methods = 0, failed = 0;
            foreach (var t in types)
            {
                if (t is null || t.ContainsGenericParameters)
                    continue;
                MethodBase[] ms;
                try
                {
                    ms = t.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Cast<MethodBase>()
                        .Concat(t.GetConstructors(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)).ToArray();
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (var m in ms)
                {
                    if (m.IsAbstract || m.ContainsGenericParameters || (m.MethodImplementationFlags & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL
                        || (m.Attributes & MethodAttributes.PinvokeImpl) != 0 || (m.MethodImplementationFlags & MethodImplAttributes.InternalCall) != 0)
                        continue;
                    methods++;
                    try
                    {
                        // A method's local variable types are resolved here (a local of a missing type fails as the JIT would).
                        if (m.GetMethodBody() is null)
                        {
                            methods--;
                            continue;
                        }
                        RuntimeHelpers.PrepareMethod(m.MethodHandle);
                    }
                    catch (Exception e)
                    {
                        failed++;
                        LastFailedMethods.Add($"{file}\t{t.FullName}::{m.Name}\t{e.GetType().Name}: {e.Message}");
                    }
                }
            }
            rows.Add(new NativeCensusRow(file, defined, defined - loaded, methods, failed, refs.Count, absent, addons, scenarios, null, all.Count, gameAbsent));
        }
        missing = missingBy.Select(kv => new NativeCensusMissing(kv.Key, kv.Value.ToList())).OrderByDescending(m => m.Dlls.Count).ThenBy(m => m.Member, StringComparer.Ordinal).ToList();
        return rows;
    }

    /// <summary>The census as text: one line per DLL, the totals with their denominators, then the <paramref name="top"/> missing members.</summary>
    public static string Format(IReadOnlyList<NativeCensusRow> rows, IReadOnlyList<NativeCensusMissing> missing, int top = 40)
    {
        var sb = new StringBuilder();
        sb.AppendLine("dll\ttypes ok/defined\tmethods ok/compiled\tstand-in refs present/total\tgame refs present/total\taddons\tscenarios\terror");
        foreach (var r in rows)
            sb.AppendLine($"{r.Dll}\t{r.TypesDefined - r.TypesFailed}/{r.TypesDefined}\t{r.Methods - r.MethodsFailed}/{r.Methods}\t{r.StandInRefs - r.StandInMissing}/{r.StandInRefs}\t{r.GameRefs - r.GameMissing}/{r.GameRefs}\t{string.Join(" ", r.Addons)}\t{string.Join(" ", r.Scenarios)}\t{r.Error}");
        sb.AppendLine($"TOTAL dlls loaded {rows.Count(r => r.Error is null)}/{rows.Count}; types {rows.Sum(r => r.TypesDefined - r.TypesFailed)}/{rows.Sum(r => r.TypesDefined)}; " +
            $"methods {rows.Sum(r => r.Methods - r.MethodsFailed)}/{rows.Sum(r => r.Methods)}; stand-in refs {rows.Sum(r => r.StandInRefs - r.StandInMissing)}/{rows.Sum(r => r.StandInRefs)}; " +
            $"game refs {rows.Sum(r => r.GameRefs - r.GameMissing)}/{rows.Sum(r => r.GameRefs)}; distinct missing {missing.Count}");
        foreach (var (name, (total, absent)) in LastAssemblyCounts.OrderByDescending(p => p.Value.Refs).ThenBy(p => p.Key, StringComparer.Ordinal))
            sb.AppendLine($"ASSEMBLY\t{name}\t{(NativeModLoadContext.StandIns.ContainsKey(name) ? "stand-in" : "none")}\t{total - absent}/{total}");
        foreach (var f in LastOverrideFaults.Take(top))
            sb.AppendLine("OVERRIDE\t" + f);
        foreach (var f in LastFailedMethods.Take(top))
            sb.AppendLine("UNCOMPILED\t" + f);
        foreach (var m in missing.Take(top))
            sb.AppendLine($"MISSING\t{m.Dlls.Count}\t{m.Member}\t{string.Join(",", m.Dlls)}");
        return sb.ToString();
    }

    /// <summary>A member reference into a stand-in: assembly, type (reflection name), member name, kind, and its printed signature.</summary>
    /// <param name="Static">Plan 1634: true for a static member, false for an instance one, null when the metadata does not say (a field the IL never
    /// touches). The census used to compare names and signatures only, so a static stand-in for an instance member (or the other way) counted as present.</param>
    /// <param name="BaseOf">Plan 1634: set for a base-type reference: the mod calls a member of this core-library type (generic definition name) on a value
    /// of <see cref="Type"/>, so the stand-in must derive from it or implement it (the <c>BaseEventList</c>-as-<c>List</c> case of plan 1633).</param>
    public sealed record Ref(string Assembly, string Type, string? Member, bool Field, string? Signature, int Arity, bool? Static = null, string? BaseOf = null)
    {
        public string Key => BaseOf is not null ? $"{Assembly}!{Type} : base {BaseOf}"
            : Member is null ? $"{Assembly}!{Type}" : $"{Assembly}!{Type}::{Member}{Signature}{(Static == true ? " [static]" : "")}";
    }

    public static List<Ref> StandInReferences(string path, out int typesDefined, out List<string> addons, out List<string> scenarios)
    {
        using var pe = new PEReader(File.OpenRead(path));
        var md = pe.GetMetadataReader();
        var names = new Names(md);
        typesDefined = Math.Max(0, md.TypeDefinitions.Count - 1);
        var list = new List<Ref>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var h in md.TypeReferences)
        {
            var (asm, name) = names.Ref(h);
            if (asm is not null && GameSide(asm) && seen.Add(asm + "!" + name))
                list.Add(new Ref(asm, name, null, false, null, 0));
        }
        var il = IlScan.Run(pe, md, names);
        foreach (var h in md.MemberReferences)
        {
            if (MemberRef(md, names, il, h) is { } r && seen.Add(r.Key))
                list.Add(r);
        }
        // Plan 1634: a stand-in that is a class where the mod's signatures say value type (or the other way) fails the type load, whatever its members.
        foreach (var (asm, type, vt) in names.Kinds)
        {
            var r = new Ref(asm, type, vt ? "[valuetype]" : "[class]", false, null, 0);
            if (seen.Add(r.Key))
                list.Add(r);
        }
        foreach (var (asm, type, core) in il.BaseUses)
        {
            var r = new Ref(asm, type, null, false, null, 0, null, core);
            if (seen.Add(r.Key))
                list.Add(r);
        }
        // Plan 1634: the named arguments of game-side attributes (a field or property the attribute must have, or reading the attribute throws and the
        // member it marks is lost: SystemHeat's events were, for want of KSPEvent.groupStartCollapsed). Checked by name and kind.
        foreach (var ch in md.CustomAttributes)
        {
            var ca = md.GetCustomAttribute(ch);
            if (ca.Constructor.Kind != HandleKind.MemberReference)
                continue;
            var ctor = md.GetMemberReference((MemberReferenceHandle)ca.Constructor);
            if (ctor.Parent.Kind != HandleKind.TypeReference)
                continue;
            var (attrAsm, attrType) = names.Ref((TypeReferenceHandle)ctor.Parent);
            if (attrAsm is null || !GameSide(attrAsm))
                continue;
            CustomAttributeValue<string> value;
            try
            {
                value = ca.DecodeValue(names);
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var arg in value.NamedArguments)
            {
                // The argument's type as the blob names it (an enum by its serialized name: the part before the first comma).
                var type = (arg.Type ?? "").Split(',')[0].Trim();
                var r = new Ref(attrAsm, attrType, arg.Name, arg.Kind == CustomAttributeNamedArgumentKind.Field, " [named] : " + type, 0);
                if (seen.Add(r.Key))
                    list.Add(r);
            }
        }
        addons = new List<string>();
        scenarios = new List<string>();
        foreach (var th in md.TypeDefinitions)
        {
            var td = md.GetTypeDefinition(th);
            foreach (var ch in td.GetCustomAttributes())
            {
                var ca = md.GetCustomAttribute(ch);
                if (ca.Constructor.Kind != HandleKind.MemberReference)
                    continue;
                var ctor = md.GetMemberReference((MemberReferenceHandle)ca.Constructor);
                if (ctor.Parent.Kind != HandleKind.TypeReference)
                    continue;
                var (_, attr) = names.Ref((TypeReferenceHandle)ctor.Parent);
                if (attr is not ("KSPAddon" or "KSPScenario"))
                    continue;
                var blob = md.GetBlobReader(ca.Value);
                blob.ReadUInt16(); // prolog
                var value = blob.ReadInt32(); // KSPAddon: the startup; KSPScenario: the creation options
                if (attr == "KSPAddon")
                    addons.Add($"{md.GetString(td.Name)}@{(KSPAddon.Startup)value}");
                else
                    scenarios.Add(md.GetString(td.Name));
            }
        }
        return list;
    }

    /// <summary>Plan 1701: a member reference as a <see cref="Ref"/>, or null when it is not into a game-side assembly.</summary>
    private static Ref? MemberRef(MetadataReader md, Names names, IlScan il, MemberReferenceHandle h)
    {
        var mr = md.GetMemberReference(h);
        string? asm;
        string type;
        if (mr.Parent.Kind == HandleKind.TypeReference)
            (asm, type) = names.Ref((TypeReferenceHandle)mr.Parent);
        else if (mr.Parent.Kind == HandleKind.TypeSpecification)
        {
            var spec = md.GetTypeSpecification((TypeSpecificationHandle)mr.Parent);
            var blob = md.GetBlobReader(spec.Signature);
            if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
                return null;
            blob.ReadCompressedInteger(); // class or value type
            var handle = blob.ReadTypeHandle();
            if (handle.Kind != HandleKind.TypeReference)
                return null;
            (asm, type) = names.Ref((TypeReferenceHandle)handle);
        }
        else
            return null;
        if (asm is null || !GameSide(asm))
            return null;
        var member = md.GetString(mr.Name);
        if (mr.GetKind() == MemberReferenceKind.Field)
            return new Ref(asm, type, member, true, " : " + mr.DecodeFieldSignature(names, null), 0, il.FieldStatic.TryGetValue(h, out var st) ? st : null);
        var s = mr.DecodeMethodSignature(names, null);
        return new Ref(asm, type, member, false, $"({string.Join(", ", s.ParameterTypes)}) : {s.ReturnType}", s.GenericParameterCount, !s.Header.IsInstance);
    }

    /// <summary>Plan 1701: a type reference as a <see cref="Ref"/>, or null when it is not into a game-side assembly.</summary>
    private static Ref? TypeRef(MetadataReader md, Names names, TypeReferenceHandle h)
    {
        var (asm, name) = names.Ref(h);
        return asm is not null && GameSide(asm) ? new Ref(asm, name, null, false, null, 0) : null;
    }

    /// <summary>
    /// Plan 1701: a method's game-side references, one per <see cref="MethodGap"/>. Every method body of a DLL is listed with the references its IL
    /// names that the stand-ins lack, by the census's own <see cref="Present"/> test. Tokens only, never the body.
    /// </summary>
    public sealed record MethodGap(string Method, IReadOnlyList<Ref> Missing);

    /// <summary>
    /// Plan 1701: every method body of a DLL with the game-side member and type references its IL names that the stand-ins lack (a method with none is
    /// not blocked by a stand-in). <paramref name="methods"/> is the number of method bodies read; the caller counts the blocked ones.
    /// </summary>
    public static IReadOnlyList<MethodGap> MethodGaps(string path, out int methods)
    {
        using var pe = new PEReader(File.OpenRead(path));
        var md = pe.GetMetadataReader();
        var names = new Names(md);
        var il = IlScan.Run(pe, md, names);
        var gaps = new List<MethodGap>();
        methods = 0;
        // The game-side types of this DLL by reflection name: a signature (a local, a parameter, the return) names a type by that name.
        var gameTypes = new Dictionary<string, Ref>(StringComparer.Ordinal);
        foreach (var th in md.TypeReferences)
            if (TypeRef(md, names, th) is { } tr)
                gameTypes.TryAdd(TypeKey(tr.Type), tr);
        foreach (var mh in md.MethodDefinitions)
        {
            var def = md.GetMethodDefinition(mh);
            if (def.RelativeVirtualAddress == 0)
                continue;
            methods++;
            var missing = new List<Ref>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Check(Ref? r)
            {
                if (r is not null && !Present(r) && seen.Add(r.Key))
                    missing.Add(r);
            }
            foreach (var token in IlTokens(pe, def))
            {
                switch (token.Kind)
                {
                    case HandleKind.MemberReference:
                        var mref = (MemberReferenceHandle)token;
                        Check(MemberRef(md, names, il, mref));
                        // A member's signature names the types it loads with it (a parameter of a game-side type).
                        var mr = md.GetMemberReference(mref);
                        var mrSig = new List<string>();
                        if (mr.GetKind() == MemberReferenceKind.Field)
                            mrSig.Add(mr.DecodeFieldSignature(names, null));
                        else
                        {
                            var ms = mr.DecodeMethodSignature(names, null);
                            mrSig.AddRange(ms.ParameterTypes);
                            mrSig.Add(ms.ReturnType);
                        }
                        foreach (var s in mrSig)
                            if (gameTypes.TryGetValue(TypeKey(s), out var st))
                                Check(st);
                        break;
                    case HandleKind.TypeReference:
                        Check(TypeRef(md, names, (TypeReferenceHandle)token));
                        break;
                    case HandleKind.TypeSpecification:
                        // An array or a generic instance of a game-side type (newarr, ldelema, castclass on a T[]).
                        if (gameTypes.TryGetValue(TypeKey(md.GetTypeSpecification((TypeSpecificationHandle)token).DecodeSignature(names, null)), out var ts))
                            Check(ts);
                        break;
                    // A generic method call names its method through a specification (GetComponent of a type argument).
                    case HandleKind.MethodSpecification:
                        var spec = md.GetMethodSpecification((MethodSpecificationHandle)token).Method;
                        if (spec.Kind == HandleKind.MemberReference)
                            Check(MemberRef(md, names, il, (MemberReferenceHandle)spec));
                        break;
                }
            }
            // The types a signature names (the parameters, the return, the locals) load with the method too.
            var sigTypes = new List<string>();
            var msig = def.DecodeSignature(names, null);
            sigTypes.Add(msig.ReturnType);
            sigTypes.AddRange(msig.ParameterTypes);
            var body = def.RelativeVirtualAddress != 0 ? pe.GetMethodBody(def.RelativeVirtualAddress) : null;
            if (body is not null && !body.LocalSignature.IsNil)
                sigTypes.AddRange(md.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(names, null));
            foreach (var s in sigTypes)
                if (gameTypes.TryGetValue(TypeKey(s), out var tr))
                    Check(tr);
            if (missing.Count > 0)
            {
                // The census's name: namespace, then the outer types joined by '+' (a nested type has no namespace of its own).
                var owner = md.GetTypeDefinition(def.GetDeclaringType());
                var chain = new List<string> { md.GetString(owner.Name) };
                for (var outer = owner.GetDeclaringType(); !outer.IsNil; outer = owner.GetDeclaringType())
                {
                    owner = md.GetTypeDefinition(outer);
                    chain.Insert(0, md.GetString(owner.Name));
                }
                var ns = md.GetString(owner.Namespace);
                gaps.Add(new MethodGap($"{(ns.Length > 0 ? ns + "." : "")}{string.Join("+", chain)}::{md.GetString(def.Name)}", missing));
            }
        }
        return gaps;
    }

    /// <summary>Plan 1701: a signature's type name without its generic arguments, array, pointer or reference marks, to match a type reference's name.</summary>
    private static string TypeKey(string s)
    {
        var end = s.IndexOfAny(new[] { '<', '`', '[', '&', '*' });
        return (end < 0 ? s : s[..end]).Trim();
    }

    /// <summary>Plan 1701: the entity of every token operand (method, field, type, ldtoken) of a method body, in IL order; the same walk as the member lookup of MemberBefore.</summary>
    private static List<EntityHandle> IlTokens(PEReader pe, MethodDefinition def)
    {
        var tokens = new List<EntityHandle>();
        var reader = pe.GetMethodBody(def.RelativeVirtualAddress).GetILReader();
        while (reader.RemainingBytes > 0)
        {
            ushort value = reader.ReadByte();
            if (value == 0xFE)
                value = (ushort)(0xFE00 | reader.ReadByte());
            if (!IlCodes.TryGetValue(value, out var op))
                break;
            var token = 0;
            switch (op.OperandType)
            {
                case System.Reflection.Emit.OperandType.InlineNone:
                    break;
                case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
                case System.Reflection.Emit.OperandType.ShortInlineI:
                case System.Reflection.Emit.OperandType.ShortInlineVar:
                    reader.ReadByte();
                    break;
                case System.Reflection.Emit.OperandType.InlineVar:
                    reader.ReadUInt16();
                    break;
                case System.Reflection.Emit.OperandType.InlineI8:
                case System.Reflection.Emit.OperandType.InlineR:
                    reader.ReadInt64();
                    break;
                case System.Reflection.Emit.OperandType.InlineSwitch:
                    var n = reader.ReadInt32();
                    for (var i = 0; i < n; i++)
                        reader.ReadInt32();
                    break;
                case System.Reflection.Emit.OperandType.InlineMethod:
                case System.Reflection.Emit.OperandType.InlineField:
                case System.Reflection.Emit.OperandType.InlineTok:
                case System.Reflection.Emit.OperandType.InlineType:
                    token = reader.ReadInt32();
                    break;
                default:
                    reader.ReadInt32();
                    break;
            }
            if (token != 0)
                tokens.Add(MetadataTokens.EntityHandle(token));
        }
        return tokens;
    }

    private static bool Present(Ref r)
    {
        if (!NativeModLoadContext.StandIns.TryGetValue(r.Assembly, out var asm))
            return false;
        // Plan 1750: a name the monolithic "UnityEngine" reference forwards to a module assembly is present where that module defines it.
        var type = asm.GetType(r.Type, false) ?? (r.Assembly == "UnityEngine" ? ModAssemblyRewriter.ForwardedType(r.Type) : null);
        if (type is null)
            return false;
        if (r.BaseOf is not null)
            return DerivesFrom(type, r.BaseOf);
        if (r.Member is null)
            return true;
        if (r.Member is "[valuetype]" or "[class]")
            return type.IsValueType == (r.Member == "[valuetype]");
        const BindingFlags All = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        if (r.Signature?.StartsWith(" [named] : ", StringComparison.Ordinal) == true)
        {
            var want = r.Signature.Substring(" [named] : ".Length);
            for (var t = type; t is not null; t = t.BaseType)
                if (r.Field ? t.GetField(r.Member, All) is { IsStatic: false } f && Print(f.FieldType) == want
                    : t.GetProperty(r.Member, All) is { CanWrite: true } p && Print(p.PropertyType) == want)
                    return true;
            return false;
        }
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (r.Field)
            {
                // Plan 1634: a field reference resolves on the class it names only, not on a base class (SystemHeat's harvesters threw "field not found"
                // for a field the stand-ins declared on the base; the census had counted it present) [C].
                return t.GetField(r.Member, All) is { } f && " : " + Print(f.FieldType) == r.Signature && (r.Static is null || r.Static == f.IsStatic);
            }
            IEnumerable<MethodBase> candidates = r.Member is ".ctor" or ".cctor" ? t.GetConstructors(All) : t.GetMethods(All).Where(m => m.Name == r.Member);
            foreach (var m in candidates)
            {
                var ret = m is MethodInfo mi ? Print(mi.ReturnType) : "System.Void";
                if (m.IsGenericMethodDefinition != (r.Arity > 0) || (r.Static is { } s && s != m.IsStatic))
                    continue;
                if ($"({string.Join(", ", m.GetParameters().Select(p => Print(p.ParameterType)))}) : {ret}" == r.Signature)
                    return true;
            }
        }
        return false;
    }

    /// <summary>Plan 1634: whether <paramref name="type"/> derives from, or implements, the core type whose generic definition prints as <paramref name="core"/>.</summary>
    private static bool DerivesFrom(Type type, string core)
    {
        static string Def(Type t) => (t.IsGenericType ? t.GetGenericTypeDefinition() : t).FullName ?? t.Name;
        for (var t = type; t is not null; t = t.BaseType)
            if (Def(t) == core)
                return true;
        // A type that is an enum or a value type gets its core members by the runtime's own rules.
        if (core is "System.Object" || (core is "System.ValueType" && type.IsValueType) || (core is "System.Enum" && type.IsEnum))
            return true;
        try
        {
            return type.GetInterfaces().Any(i => Def(i) == core);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Plan 1634: one pass over every method body of a DLL. It records which field references are read or written statically (<c>ldsfld</c> and kin) or on an
    /// instance, and the calls into a core-library type made on a value whose static type is a game-side type: the receiver is found only where it is plain
    /// (the instruction just before the call's simple arguments is a call, a field load or a local load whose type the metadata gives) [P: a receiver built
    /// by a longer expression is missed, never misattributed].
    /// </summary>
    internal sealed class IlScan
    {
        public Dictionary<MemberReferenceHandle, bool> FieldStatic { get; } = new();
        public HashSet<(string Assembly, string Type, string Core)> BaseUses { get; } = new();

        private static readonly Dictionary<ushort, System.Reflection.Emit.OpCode> Codes = typeof(System.Reflection.Emit.OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)!)
            .ToDictionary(o => unchecked((ushort)o.Value));

        public static IlScan Run(PEReader pe, MetadataReader md, Names names)
        {
            var scan = new IlScan();
            var gameTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var h in md.TypeReferences)
            {
                var (asm, name) = names.Ref(h);
                if (asm is not null && GameSide(asm))
                    gameTypes.TryAdd(name, asm);
            }
            foreach (var mh in md.MethodDefinitions)
            {
                var def = md.GetMethodDefinition(mh);
                if (def.RelativeVirtualAddress == 0)
                    continue;
                try
                {
                    scan.Body(pe.GetMethodBody(def.RelativeVirtualAddress), md, names, gameTypes);
                }
                catch (Exception)
                {
                    // A body the reader cannot decode is skipped (the JIT pass reports it).
                }
            }
            return scan;
        }

        private void Body(MethodBodyBlock body, MetadataReader md, Names names, Dictionary<string, string> gameTypes)
        {
            ImmutableArray<string> locals = default;
            if (!body.LocalSignature.IsNil)
                locals = md.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(names, null);
            var reader = body.GetILReader();
            // The instructions so far: the opcode and its token or local index (-1 when neither).
            var seen = new List<(System.Reflection.Emit.OpCode Op, int Operand)>();
            while (reader.RemainingBytes > 0)
            {
                ushort value = reader.ReadByte();
                if (value == 0xFE)
                    value = (ushort)(0xFE00 | reader.ReadByte());
                if (!Codes.TryGetValue(value, out var op))
                    return;
                var operand = -1;
                switch (op.OperandType)
                {
                    case System.Reflection.Emit.OperandType.InlineNone:
                        operand = ShortLocal(op);
                        break;
                    case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
                    case System.Reflection.Emit.OperandType.ShortInlineI:
                        reader.ReadByte();
                        break;
                    case System.Reflection.Emit.OperandType.ShortInlineVar:
                        operand = reader.ReadByte();
                        break;
                    case System.Reflection.Emit.OperandType.InlineVar:
                        operand = reader.ReadUInt16();
                        break;
                    case System.Reflection.Emit.OperandType.InlineI8:
                    case System.Reflection.Emit.OperandType.InlineR:
                        reader.ReadInt64();
                        break;
                    case System.Reflection.Emit.OperandType.ShortInlineR:
                    case System.Reflection.Emit.OperandType.InlineBrTarget:
                    case System.Reflection.Emit.OperandType.InlineI:
                    case System.Reflection.Emit.OperandType.InlineSig:
                    case System.Reflection.Emit.OperandType.InlineString:
                        reader.ReadInt32();
                        break;
                    case System.Reflection.Emit.OperandType.InlineSwitch:
                        var n = reader.ReadInt32();
                        for (var i = 0; i < n; i++)
                            reader.ReadInt32();
                        break;
                    default: // field, method, type, token
                        operand = reader.ReadInt32();
                        break;
                }
                if (op.OperandType == System.Reflection.Emit.OperandType.InlineField && (operand >> 24) == 0x0A)
                {
                    var h = MetadataTokens.MemberReferenceHandle(operand & 0xFFFFFF);
                    var isStatic = op.Value == System.Reflection.Emit.OpCodes.Ldsfld.Value || op.Value == System.Reflection.Emit.OpCodes.Ldsflda.Value
                        || op.Value == System.Reflection.Emit.OpCodes.Stsfld.Value;
                    FieldStatic[h] = isStatic;
                }
                if ((op.Value == System.Reflection.Emit.OpCodes.Call.Value || op.Value == System.Reflection.Emit.OpCodes.Callvirt.Value) && (operand >> 24) == 0x0A)
                    CoreCall(md, names, gameTypes, locals, seen, MetadataTokens.MemberReferenceHandle(operand & 0xFFFFFF));
                seen.Add((op, operand));
            }
        }

        private static int ShortLocal(System.Reflection.Emit.OpCode op) =>
            op.Value == System.Reflection.Emit.OpCodes.Ldloc_0.Value ? 0 : op.Value == System.Reflection.Emit.OpCodes.Ldloc_1.Value ? 1
            : op.Value == System.Reflection.Emit.OpCodes.Ldloc_2.Value ? 2 : op.Value == System.Reflection.Emit.OpCodes.Ldloc_3.Value ? 3 : -1;

        private void CoreCall(MetadataReader md, Names names, Dictionary<string, string> gameTypes, ImmutableArray<string> locals,
            List<(System.Reflection.Emit.OpCode Op, int Operand)> seen, MemberReferenceHandle h)
        {
            var mr = md.GetMemberReference(h);
            string? asm;
            string type;
            if (mr.Parent.Kind == HandleKind.TypeReference)
                (asm, type) = names.Ref((TypeReferenceHandle)mr.Parent);
            else if (mr.Parent.Kind == HandleKind.TypeSpecification)
            {
                var blob = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)mr.Parent).Signature);
                if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
                    return;
                blob.ReadCompressedInteger();
                var th = blob.ReadTypeHandle();
                if (th.Kind != HandleKind.TypeReference)
                    return;
                (asm, type) = names.Ref((TypeReferenceHandle)th);
            }
            else
                return;
            // Plan 1638: a call into a game-side type on a value of another game-side type is checked too: the mod's compiler saw the receiver derive from
            // the declaring type (the vessel computer's IsReady on the database, declared on its loading-system base; a stand-in that did not derive crashed
            // the runtime with an access violation, which no member count found).
            if (asm is null)
                return;
            var sig = mr.DecodeMethodSignature(names, null);
            if (!sig.Header.IsInstance)
                return;
            // The arguments must each be one plain push; the receiver is the instruction before them.
            var at = seen.Count - 1 - sig.ParameterTypes.Length;
            if (at < 0)
                return;
            for (var i = at + 1; i < seen.Count; i++)
                if (!PlainPush(seen[i].Op))
                    return;
            var receiver = ReceiverType(md, names, locals, seen[at]);
            if (receiver is null || !gameTypes.TryGetValue(receiver, out var receiverAsm) || receiver == type)
                return;
            BaseUses.Add((receiverAsm, receiver, type));
        }

        private static bool PlainPush(System.Reflection.Emit.OpCode op)
        {
            var name = op.Name ?? "";
            return name.StartsWith("ldarg", StringComparison.Ordinal) || name.StartsWith("ldloc", StringComparison.Ordinal)
                || name.StartsWith("ldc.", StringComparison.Ordinal) || name is "ldstr" or "ldnull";
        }

        private static string? ReceiverType(MetadataReader md, Names names, ImmutableArray<string> locals, (System.Reflection.Emit.OpCode Op, int Operand) at)
        {
            var name = at.Op.Name ?? "";
            if (name.StartsWith("ldloc", StringComparison.Ordinal) && !name.StartsWith("ldloca", StringComparison.Ordinal))
                return !locals.IsDefault && at.Operand >= 0 && at.Operand < locals.Length ? locals[at.Operand] : null;
            if ((name is "call" or "callvirt" or "ldfld" or "ldsfld") && (at.Operand >> 24) == 0x0A)
            {
                var mr = md.GetMemberReference(MetadataTokens.MemberReferenceHandle(at.Operand & 0xFFFFFF));
                return mr.GetKind() == MemberReferenceKind.Field ? mr.DecodeFieldSignature(names, null) : mr.DecodeMethodSignature(names, null).ReturnType;
            }
            return null;
        }
    }

    /// <summary>
    /// Plan 1634: the member reference (call or field load) at or before an IL offset of a compiled method, by name: where a mod's null reference came
    /// from, located mechanically from the exception's frame (the method's instructions are walked for their opcodes and tokens only; nothing else of the
    /// body is printed). Null when the method has no body or no such reference.
    /// </summary>
    public static string? MemberBefore(MethodBase method, int ilOffset) => MemberBefore(method, ilOffset, null);

    /// <summary>
    /// Plan 1639: every member, type and string token a compiled method names, in IL order (the same walk as <see cref="MemberBefore(MethodBase, int)"/>, over
    /// the whole method): what a mod's method reads, to find which stand-in member steers it. Tokens only, never the body as source.
    /// </summary>
    public static IReadOnlyList<string> MembersUsed(MethodBase method)
    {
        var all = new List<string>();
        MemberBefore(method, int.MaxValue - 1, all);
        return all;
    }

    /// <summary>Plan 1647: <see cref="MembersUsed"/> with each token's IL offset (to place a reported throw offset among the tokens).</summary>
    public static IReadOnlyList<string> MembersUsedWithOffsets(MethodBase method)
    {
        var all = new List<string>();
        MemberBefore(method, int.MaxValue - 1, all, true);
        return all;
    }

    private static string? MemberBefore(MethodBase method, int ilOffset, List<string>? all, bool offsets = false)
    {
        var path = method.Module.Assembly.Location is { Length: > 0 } loc ? loc : GameHooksPath(method.Module.Assembly);
        if (path is null || ilOffset < 0)
            return null;
        using var pe = new PEReader(File.OpenRead(path));
        var md = pe.GetMetadataReader();
        var def = md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(method.MetadataToken & 0xFFFFFF));
        if (def.RelativeVirtualAddress == 0)
            return null;
        var reader = pe.GetMethodBody(def.RelativeVirtualAddress).GetILReader();
        var names = new Names(md);
        string? last = null;
        while (reader.RemainingBytes > 0 && reader.Offset <= ilOffset)
        {
            var at = reader.Offset;
            ushort value = reader.ReadByte();
            if (value == 0xFE)
                value = (ushort)(0xFE00 | reader.ReadByte());
            if (!IlCodes.TryGetValue(value, out var op))
                return last;
            var token = 0;
            switch (op.OperandType)
            {
                case System.Reflection.Emit.OperandType.InlineNone:
                    break;
                case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
                case System.Reflection.Emit.OperandType.ShortInlineI:
                case System.Reflection.Emit.OperandType.ShortInlineVar:
                    reader.ReadByte();
                    break;
                case System.Reflection.Emit.OperandType.InlineVar:
                    reader.ReadUInt16();
                    break;
                case System.Reflection.Emit.OperandType.InlineI8:
                case System.Reflection.Emit.OperandType.InlineR:
                    reader.ReadInt64();
                    break;
                case System.Reflection.Emit.OperandType.InlineSwitch:
                    var n = reader.ReadInt32();
                    for (var i = 0; i < n; i++)
                        reader.ReadInt32();
                    break;
                case System.Reflection.Emit.OperandType.InlineMethod:
                case System.Reflection.Emit.OperandType.InlineField:
                case System.Reflection.Emit.OperandType.InlineTok: // plan 1635: a type named by ldtoken (typeof), castclass, isinst or newarr
                case System.Reflection.Emit.OperandType.InlineType:
                    token = reader.ReadInt32();
                    break;
                case System.Reflection.Emit.OperandType.InlineString when all is not null:
                    all.Add((offsets ? at + ":" : "") + "\"" + md.GetUserString(MetadataTokens.UserStringHandle(reader.ReadInt32() & 0xFFFFFF)) + "\"");
                    break;
                default:
                    reader.ReadInt32();
                    break;
            }
            if (token == 0)
                continue;
            var h = MetadataTokens.EntityHandle(token);
            last = h.Kind switch
            {
                HandleKind.TypeReference => "(type) " + names.Ref((TypeReferenceHandle)h).Name,
                HandleKind.TypeSpecification => "(type) " + md.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(names, null),
                HandleKind.TypeDefinition => "(own type) " + md.GetString(md.GetTypeDefinition((TypeDefinitionHandle)h).Name),
                HandleKind.MemberReference => Describe(md, names, (MemberReferenceHandle)h),
                HandleKind.MethodDefinition => "(own) " + md.GetString(md.GetMethodDefinition((MethodDefinitionHandle)h).Name),
                HandleKind.FieldDefinition => "(own field) " + md.GetString(md.GetFieldDefinition((FieldDefinitionHandle)h).Name),
                _ => last,
            };
            if (last is not null)
                all?.Add(offsets ? at + ":" + last : last);
        }
        return last;
    }

    private static string? GameHooksPath(Assembly asm) => Periapsis.ModHost.Native.Game.GameHooks.AssemblyPaths.TryGetValue(asm, out var p) ? p : null;

    private static string Describe(MetadataReader md, Names names, MemberReferenceHandle h)
    {
        var mr = md.GetMemberReference(h);
        var parent = mr.Parent.Kind switch
        {
            HandleKind.TypeReference => names.Ref((TypeReferenceHandle)mr.Parent).Name,
            HandleKind.TypeSpecification => md.GetTypeSpecification((TypeSpecificationHandle)mr.Parent).DecodeSignature(names, null),
            _ => "?",
        };
        return parent + "::" + md.GetString(mr.Name);
    }

    private static readonly Dictionary<ushort, System.Reflection.Emit.OpCode> IlCodes = typeof(System.Reflection.Emit.OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)!)
        .ToDictionary(o => unchecked((ushort)o.Value));

    /// <summary>A reflection type printed as <see cref="Names"/> prints a signature type.</summary>
    internal static string Print(Type t)
    {
        if (t.IsGenericParameter)
            return (t.DeclaringMethod is not null ? "!!" : "!") + t.GenericParameterPosition;
        if (t.IsByRef)
            return Print(t.GetElementType()!) + "&";
        if (t.IsPointer)
            return Print(t.GetElementType()!) + "*";
        if (t.IsArray)
            return Print(t.GetElementType()!) + (t.GetArrayRank() == 1 ? "[]" : "[" + new string(',', t.GetArrayRank() - 1) + "]");
        // Plan 1634: a generic type named inside its own definition (a parameter of type NativeArray<T> in NativeArray<T>) is the definition itself; it
        // prints with its parameters, as the signature does.
        if (t.IsGenericType)
            return (t.GetGenericTypeDefinition().FullName ?? t.Name) + "<" + string.Join(", ", t.GetGenericArguments().Select(Print)) + ">";
        return (t.FullName ?? t.Name);
    }

    /// <summary>Prints signature types with reflection's names (nested types joined with '+').</summary>
    internal sealed class Names : ISignatureTypeProvider<string, object?>, ICustomAttributeTypeProvider<string>
    {
        private readonly MetadataReader _md;

        public Names(MetadataReader md) => _md = md;

        /// <summary>The assembly a type reference resolves to (null for one in this DLL) and its reflection name.</summary>
        public (string? Assembly, string Name) Ref(TypeReferenceHandle h)
        {
            var tr = _md.GetTypeReference(h);
            var name = _md.GetString(tr.Name);
            var ns = _md.GetString(tr.Namespace);
            if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                var (asm, outer) = Ref((TypeReferenceHandle)tr.ResolutionScope);
                return (asm, outer + "+" + name);
            }
            var full = ns.Length == 0 ? name : ns + "." + name;
            return tr.ResolutionScope.Kind == HandleKind.AssemblyReference
                ? (_md.GetString(_md.GetAssemblyReference((AssemblyReferenceHandle)tr.ResolutionScope).Name), full)
                : (null, full);
        }

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
        {
            PrimitiveTypeCode.Boolean => "System.Boolean",
            PrimitiveTypeCode.Byte => "System.Byte",
            PrimitiveTypeCode.SByte => "System.SByte",
            PrimitiveTypeCode.Char => "System.Char",
            PrimitiveTypeCode.Int16 => "System.Int16",
            PrimitiveTypeCode.UInt16 => "System.UInt16",
            PrimitiveTypeCode.Int32 => "System.Int32",
            PrimitiveTypeCode.UInt32 => "System.UInt32",
            PrimitiveTypeCode.Int64 => "System.Int64",
            PrimitiveTypeCode.UInt64 => "System.UInt64",
            PrimitiveTypeCode.Single => "System.Single",
            PrimitiveTypeCode.Double => "System.Double",
            PrimitiveTypeCode.IntPtr => "System.IntPtr",
            PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
            PrimitiveTypeCode.Object => "System.Object",
            PrimitiveTypeCode.String => "System.String",
            PrimitiveTypeCode.TypedReference => "System.TypedReference",
            _ => "System.Void",
        };

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var td = reader.GetTypeDefinition(handle);
            var name = reader.GetString(td.Name);
            if (td.GetDeclaringType() is { IsNil: false } outer)
                return GetTypeFromDefinition(reader, outer, rawTypeKind) + "+" + name;
            var ns = reader.GetString(td.Namespace);
            return ns.Length == 0 ? name : ns + "." + name;
        }

        /// <summary>Plan 1634: every game-side type a signature names, with whether the signature says value type (true) or class (false).</summary>
        public HashSet<(string Assembly, string Name, bool ValueType)> Kinds { get; } = new();

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var (asm, name) = Ref(handle);
            if (asm is not null && GameSide(asm) && rawTypeKind is (byte)SignatureTypeKind.ValueType or (byte)SignatureTypeKind.Class)
                Kinds.Add((asm, name, rawTypeKind == (byte)SignatureTypeKind.ValueType));
            return name;
        }

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetSystemType() => "System.Type";

        public bool IsSystemType(string type) => type == "System.Type";

        public string GetTypeFromSerializedName(string name) => name;

        /// <summary>A game enum's underlying type is not in the mod's metadata: 32-bit [H] (every game enum the stand-ins declare is).</summary>
        public PrimitiveTypeCode GetUnderlyingEnumType(string type) => PrimitiveTypeCode.Int32;

        public string GetSZArrayType(string elementType) => elementType + "[]";

        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";

        public string GetByReferenceType(string elementType) => elementType + "&";

        public string GetPointerType(string elementType) => elementType + "*";

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(", ", typeArguments) + ">";

        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;

        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;

        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;

        public string GetPinnedType(string elementType) => elementType;
    }
}
