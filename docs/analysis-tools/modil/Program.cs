// modil: method-body walk of one compiled mod DLL (plan 1921). Reads the DLL's metadata and IL bytes with System.Reflection.Metadata; it never
// loads the DLL and never decompiles. Each instruction is printed with its operand resolved to names (member, type, string literal).
// Usage:
//   modil <dll> --type <substring>   dump every method of the types whose full name contains the substring (IL, one instruction a line)
//   modil <dll> --refs <substring>   list the methods (Type::Method) with an operand whose resolved name contains the substring
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

if (args.Length < 3) { Console.Error.WriteLine("usage: modil <dll> --type <substring> | --refs <substring>"); return 1; }
var mode = args[1];
var needle = args[2];

var opcodes = new Dictionary<int, OpCode>();
foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
{
    var oc = (OpCode)f.GetValue(null)!;
    opcodes[(ushort)oc.Value] = oc;
}

using var pe = new PEReader(File.OpenRead(args[0]));
var md = pe.GetMetadataReader();

string TypeName(TypeDefinitionHandle h)
{
    var td = md.GetTypeDefinition(h);
    var name = md.GetString(td.Name);
    var ns = md.GetString(td.Namespace);
    if (td.IsNested) return TypeName(td.GetDeclaringType()) + "/" + name;
    return ns.Length > 0 ? ns + "." + name : name;
}

string RefTypeName(TypeReferenceHandle h)
{
    var tr = md.GetTypeReference(h);
    var name = md.GetString(tr.Name);
    if (tr.ResolutionScope.Kind == HandleKind.TypeReference) return RefTypeName((TypeReferenceHandle)tr.ResolutionScope) + "/" + name;
    var ns = md.GetString(tr.Namespace);
    return ns.Length > 0 ? ns + "." + name : name;
}

string ParentName(EntityHandle h) => h.Kind switch
{
    HandleKind.TypeDefinition => TypeName((TypeDefinitionHandle)h),
    HandleKind.TypeReference => RefTypeName((TypeReferenceHandle)h),
    HandleKind.TypeSpecification => SpecName((TypeSpecificationHandle)h),
    HandleKind.ModuleReference => "module",
    _ => h.Kind.ToString(),
};

string Resolve(int token)
{
    var h = MetadataTokens.EntityHandle(token);
    switch (h.Kind)
    {
        case HandleKind.MethodDefinition:
        {
            var m = md.GetMethodDefinition((MethodDefinitionHandle)h);
            return TypeName(m.GetDeclaringType()) + "::" + md.GetString(m.Name);
        }
        case HandleKind.MemberReference:
        {
            var mr = md.GetMemberReference((MemberReferenceHandle)h);
            var name = ParentName(mr.Parent) + "::" + md.GetString(mr.Name);
            // Plan 2365: a field reference carries its declared type (FIELD sig 0x06), which a MissingFieldException matches on as well as the name.
            var sig = md.GetBlobBytes(mr.Signature);
            if (sig.Length > 1 && sig[0] == 0x06)
            {
                int sp = 1;
                try { name += " : " + ReadType(sig, ref sp); } catch (Exception) { }
            }
            return name;
        }
        case HandleKind.FieldDefinition:
        {
            var f = md.GetFieldDefinition((FieldDefinitionHandle)h);
            return TypeName(f.GetDeclaringType()) + "::" + md.GetString(f.Name);
        }
        case HandleKind.MethodSpecification:
        {
            var ms = md.GetMethodSpecification((MethodSpecificationHandle)h);
            var inner = Resolve(MetadataTokens.GetToken(ms.Method));
            var blob = md.GetBlobBytes(ms.Signature);
            int p = 1; // 0x0A GENERICINST
            int count = ReadCompressed(blob, ref p);
            var args = new List<string>();
            for (int i = 0; i < count; i++) args.Add(ReadType(blob, ref p));
            return inner + "<" + string.Join(", ", args) + ">";
        }
        case HandleKind.TypeDefinition: return TypeName((TypeDefinitionHandle)h);
        case HandleKind.TypeReference: return RefTypeName((TypeReferenceHandle)h);
        case HandleKind.TypeSpecification: return ParentName(h);
        case HandleKind.StandaloneSignature: return "sig";
        default: return h.Kind + "#" + token.ToString("X8");
    }
}

// Plan 1934: a TypeSpec decoded to its type name (a generic instance such as List<string>, or an array), so a stand-in's field can be matched by type.
string SpecName(TypeSpecificationHandle h)
{
    var blob = md.GetBlobBytes(md.GetTypeSpecification(h).Signature);
    int p = 0;
    try { return ReadType(blob, ref p); }
    catch (Exception) { return "spec<" + Convert.ToHexString(blob) + ">"; }
}

// Signature blob helpers (ECMA-335 II.23.2): compressed unsigned integers and the type forms a generic instantiation uses.
static int ReadCompressed(byte[] b, ref int p)
{
    byte first = b[p];
    if ((first & 0x80) == 0) { p += 1; return first; }
    if ((first & 0xC0) == 0x80) { int v = ((first & 0x3F) << 8) | b[p + 1]; p += 2; return v; }
    int v4 = ((first & 0x1F) << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];
    p += 4;
    return v4;
}

string ReadType(byte[] b, ref int p)
{
    byte el = b[p++];
    switch (el)
    {
        case 0x02: return "bool";
        case 0x03: return "char";
        case 0x08: return "int32";
        case 0x09: return "uint32";
        case 0x0A: return "int64";
        case 0x0E: return "string";
        case 0x1C: return "object";
        case 0x11:
        case 0x12:
        {
            int v = ReadCompressed(b, ref p);
            int tag = v & 3, row = v >> 2;
            int tableId = tag == 0 ? 0x02 : tag == 1 ? 0x01 : 0x1B;
            return Resolve((tableId << 24) | row);
        }
        case 0x1D: return ReadType(b, ref p) + "[]";
        case 0x13: return "!" + ReadCompressed(b, ref p);
        case 0x1E: return "!!" + ReadCompressed(b, ref p);
        case 0x15:
        {
            var inner = ReadType(b, ref p);
            int n = ReadCompressed(b, ref p);
            var a = new List<string>();
            for (int i = 0; i < n; i++) a.Add(ReadType(b, ref p));
            return inner + "<" + string.Join(", ", a) + ">";
        }
        default: return "el" + el.ToString("X2");
    }
}

string Operand(int token) =>(token >> 24) == 0x70
    ? "\"" + md.GetUserString(MetadataTokens.UserStringHandle(token & 0xFFFFFF)) + "\""
    : Resolve(token);

void Walk(MethodDefinitionHandle mh, string typeName, Action<string>? sink, StreamWriter? w)
{
    var m = md.GetMethodDefinition(mh);
    if (m.RelativeVirtualAddress == 0) return;
    var body = pe.GetMethodBody(m.RelativeVirtualAddress);
    var il = body.GetILBytes()!;
    var header = $"{typeName}::{md.GetString(m.Name)} (il {il.Length} bytes)";
    var lines = new List<string>();
    int pos = 0;
    while (pos < il.Length)
    {
        int at = pos;
        int code = il[pos++];
        if (code == 0xFE) code = 0xFE00 | il[pos++];
        if (!opcodes.TryGetValue(code, out var oc)) { lines.Add($"  {at:X4}: ?{code:X}"); break; }
        string operand = "";
        switch (oc.OperandType)
        {
            case OperandType.InlineNone: break;
            case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar:
                operand = il[pos].ToString(); pos += 1; break;
            case OperandType.InlineVar: operand = BitConverter.ToUInt16(il, pos).ToString(); pos += 2; break;
            case OperandType.InlineI: case OperandType.InlineBrTarget: operand = BitConverter.ToInt32(il, pos).ToString(); pos += 4; break;
            // Plan 2236: float and double constants are printed (the portrait camera's pose is in ldc.r4 operands).
            case OperandType.ShortInlineR: operand = BitConverter.ToSingle(il, pos).ToString("R"); pos += 4; break;
            case OperandType.InlineR: operand = BitConverter.ToDouble(il, pos).ToString("R"); pos += 8; break;
            case OperandType.InlineI8: pos += 8; break;
            case OperandType.InlineSwitch:
            {
                int n = BitConverter.ToInt32(il, pos); pos += 4 + 4 * n; operand = "switch" + n; break;
            }
            case OperandType.InlineMethod: case OperandType.InlineField: case OperandType.InlineType: case OperandType.InlineTok:
            case OperandType.InlineSig: case OperandType.InlineString:
            {
                int tok = BitConverter.ToInt32(il, pos); pos += 4;
                operand = Operand(tok);
                break;
            }
            default: pos += 0; break;
        }
        lines.Add($"  {at:X4}: {oc.Name} {operand}".TrimEnd());
    }
    if (w is not null)
    {
        w.WriteLine(header);
        foreach (var l in lines) w.WriteLine(l);
    }
    if (sink is not null && lines.Count > 0)
        foreach (var l in lines) sink(header + " | " + l);
}

if (mode == "--type")
{
    var stdout = new StreamWriter(Console.OpenStandardOutput());
    foreach (var th in md.TypeDefinitions)
    {
        var name = TypeName(th);
        if (!name.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
        foreach (var mh in md.GetTypeDefinition(th).GetMethods())
            Walk(mh, name, null, stdout);
    }
    stdout.Flush();
    return 0;
}
// Plan 2024: --attrs <substring>: the custom attributes of the types whose full name contains the substring, each with its blob in hex
// (ECMA-335 II.23.3: prolog 0x0001, the fixed arguments in constructor order, then the named count). The blob is read; nothing is loaded or run.
static string AttrArgs(byte[] blob) => Convert.ToHexString(blob);
if (mode == "--attrs")
{
    var stdoutA = new StreamWriter(Console.OpenStandardOutput());
    foreach (var th in md.TypeDefinitions)
    {
        var name = TypeName(th);
        if (!name.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
        foreach (var ah in md.GetTypeDefinition(th).GetCustomAttributes())
        {
            var ca = md.GetCustomAttribute(ah);
            stdoutA.WriteLine($"{name}  [{Resolve(MetadataTokens.GetToken(ca.Constructor))}] {AttrArgs(md.GetBlobBytes(ca.Value))}");
        }
    }
    stdoutA.Flush();
    return 0;
}
if (mode == "--refs")
{
    var hits = new SortedSet<string>(StringComparer.Ordinal);
    foreach (var th in md.TypeDefinitions)
    {
        var name = TypeName(th);
        foreach (var mh in md.GetTypeDefinition(th).GetMethods())
        {
            var mname = name + "::" + md.GetString(md.GetMethodDefinition(mh).Name);
            Walk(mh, name, s =>
            {
                if (s.Contains(needle, StringComparison.OrdinalIgnoreCase)) hits.Add(s.Substring(s.IndexOf(" | ", StringComparison.Ordinal) + 3).Length > 0 ? mname + "  :: " + s.Substring(s.IndexOf(" | ", StringComparison.Ordinal) + 3) : mname);
            }, null);
        }
    }
    foreach (var h in hits) Console.WriteLine(h);
    return 0;
}
// Plan 2367: --sigs <substring> prints every member reference whose "Owner::Member" contains the substring, with its full signature (--refs prints only
// the names, and a missing member's exception names the signature the call needs).
if (mode == "--sigs")
{
    var sigs = new SortedSet<string>(StringComparer.Ordinal);
    var types = new SigTypes();
    foreach (var mrh in md.MemberReferences)
    {
        var mr = md.GetMemberReference(mrh);
        var owner = mr.Parent.Kind == HandleKind.TypeReference ? types.GetTypeFromReference(md, (TypeReferenceHandle)mr.Parent, 0) : mr.Parent.Kind.ToString();
        var member = md.GetString(mr.Name);
        var full = owner + "::" + member;
        if (!full.Contains(needle, StringComparison.OrdinalIgnoreCase))
            continue;
        if (mr.GetKind() == MemberReferenceKind.Method)
        {
            var sig = mr.DecodeMethodSignature(types, null);
            sigs.Add(sig.ReturnType + " " + full + "(" + string.Join(", ", sig.ParameterTypes) + ")");
        }
        else
        {
            sigs.Add("field " + mr.DecodeFieldSignature(types, null) + " " + full);
        }
    }
    foreach (var s in sigs) Console.WriteLine(s);
    return 0;
}
Console.Error.WriteLine("unknown mode " + mode);
return 1;

// Plan 2367: the signature decoder of --sigs (names only; generic parameters as !n / !!n).
sealed class SigTypes : ISignatureTypeProvider<string, object?>
{
    public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', Math.Max(0, shape.Rank - 1)) + "]";
    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(", ", typeArguments) + ">";
    public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
    public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
    public string GetPinnedType(string elementType) => elementType;
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
    {
        PrimitiveTypeCode.Boolean => "System.Boolean",
        PrimitiveTypeCode.Char => "System.Char",
        PrimitiveTypeCode.SByte => "System.SByte",
        PrimitiveTypeCode.Byte => "System.Byte",
        PrimitiveTypeCode.Int16 => "System.Int16",
        PrimitiveTypeCode.UInt16 => "System.UInt16",
        PrimitiveTypeCode.Int32 => "System.Int32",
        PrimitiveTypeCode.UInt32 => "System.UInt32",
        PrimitiveTypeCode.Int64 => "System.Int64",
        PrimitiveTypeCode.UInt64 => "System.UInt64",
        PrimitiveTypeCode.Single => "System.Single",
        PrimitiveTypeCode.Double => "System.Double",
        PrimitiveTypeCode.String => "System.String",
        PrimitiveTypeCode.Object => "System.Object",
        PrimitiveTypeCode.Void => "System.Void",
        PrimitiveTypeCode.IntPtr => "System.IntPtr",
        PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
        _ => typeCode.ToString(),
    };
    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var td = reader.GetTypeDefinition(handle);
        var ns = td.Namespace.IsNil ? "" : reader.GetString(td.Namespace) + ".";
        return ns + reader.GetString(td.Name);
    }
    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var tr = reader.GetTypeReference(handle);
        var ns = tr.Namespace.IsNil ? "" : reader.GetString(tr.Namespace) + ".";
        return ns + reader.GetString(tr.Name);
    }
    public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
}
