// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using Periapsis.ModHost.Native.Engine;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Periapsis.ModHost.Native.Bundles;

/// <summary>
/// Plan 1622: a mod bundle's objects as stand-in engine objects. Game objects and their components become asset objects (outside the scene, behaviours
/// asleep: <see cref="AssetObjects"/>), children in the file's order; a script component's class is found by the assembly and class its script names (the
/// canvas UI stand-ins for <c>UnityEngine.UI.dll</c>, a loaded mod assembly otherwise); then each serialized field is written into the matching member
/// (the field itself for a mod's class; for a stand-in, the property the script reference names: <c>m_IsOn</c> to <c>isOn</c>) with references resolved
/// inside the file. Sprites carry their texture and rectangle; plan 1625: a texture's base level is decoded into its pixels (<see cref="BundleTextures"/>), which the provider publishes for the head to draw. What is not set: a serialized
/// event's persistent calls [H: none of the corpus prefabs' events is read by the mods' code paths we run], references into other files (null).
/// </summary>
public sealed class BundlePrefabs
{
    private readonly BundleFile _file;
    private readonly Dictionary<long, Object> _built = new();

    /// <summary>Script classes no loaded assembly provides (assembly:class), for the report.</summary>
    public List<string> MissingScripts { get; } = new();

    /// <summary>Serialized fields that found no member or could not be converted (type.field), for the report.</summary>
    public HashSet<string> UnsetFields { get; } = new();

    public int FieldsSet { get; private set; }

    private readonly BundleLinks _links;

    public BundlePrefabs(BundleFile file)
        : this(file, new BundleLinks(null))
    {
    }

    /// <summary>Plan 2037: <paramref name="externalFiles"/> finds the bundle a file id names, by its serialized node name (<see cref="BundleSiblings"/>).</summary>
    public BundlePrefabs(BundleFile file, Func<string, BundleFile?>? externalFiles)
        : this(file, new BundleLinks(externalFiles))
    {
    }

    private BundlePrefabs(BundleFile file, BundleLinks links)
    {
        _file = file;
        _links = links;
        _links.Loading.Add(file.SerializedName);
        try
        {
            Build();
        }
        finally
        {
            _links.Loading.Remove(file.SerializedName);
        }
    }

    /// <summary>
    /// The bundle's named assets: the AssetBundle object's container in its order, then the sprites and textures outside it (the engine's
    /// LoadAllAssets answers for every object of the file; plan 2037: SCANsat's toolbar sprites are not in its icon bundle's container).
    /// </summary>
    public List<KeyValuePair<string, Object>> Assets()
    {
        var list = new List<KeyValuePair<string, Object>>();
        var bundle = _file.Objects.FirstOrDefault(o => o.TypeName == "AssetBundle");
        if (bundle?.Fields["m_Container"] is List<object?> container)
            foreach (var entry in container.OfType<Dictionary<string, object?>>())
            {
                var name = entry["first"] as string ?? "";
                if (entry["second"] is Dictionary<string, object?> info && Resolve(info.GetValueOrDefault("asset")) is { } asset)
                    list.Add(new(name, asset));
            }
        foreach (var o in _file.Objects.Where(o => o.TypeName is "Sprite" or "Texture2D"))
        {
            if (ResolveLocal(o.PathId) is not { } made || list.Any(a => ReferenceEquals(a.Value, made)))
                continue;
            list.Add(new(o.Name, made));
        }
        return list;
    }

    /// <summary>Plan 2037: an object of this file by its path id (built the first time it is asked for).</summary>
    internal Object? ObjectAt(long pathId) => ResolveLocal(pathId);

    private static readonly HashSet<string> BaseFields = new()
    {
        "m_GameObject", "m_Enabled", "m_Script", "m_Name", "m_EditorHideFlags", "m_EditorClassIdentifier", "m_ObjectHideFlags",
        "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset",
    };

    private void Build()
    {
        // 1. game objects
        foreach (var o in _file.Objects.Where(o => o.TypeName == "GameObject"))
        {
            var active = o.Fields.GetValueOrDefault("m_IsActive") is bool b ? b : true;
            var go = AssetObjects.NewGameObject(o.Name, active);
            if (o.Fields.GetValueOrDefault("m_Layer") is long layer)
                go.layer = (int)layer;
            _built[o.PathId] = go;
        }
        // 2. components, in each object's order
        var behaviours = new List<(BundleObject Source, Component Built)>();
        foreach (var o in _file.Objects.Where(o => o.TypeName == "GameObject"))
        {
            var go = (GameObject)_built[o.PathId];
            if (o.Fields.GetValueOrDefault("m_Component") is not List<object?> comps)
                continue;
            foreach (var entry in comps.OfType<Dictionary<string, object?>>())
            {
                // Plan 2064: a GameObject's m_Component is a list of pairs (first: the component's class id, second: the component reference). The reader
                // read a "component" key that is not there, so no component (and no child) of any prefab was attached.
                if (PathId(entry.GetValueOrDefault("second") ?? entry.GetValueOrDefault("component")) is not { } id || !_file.ByPathId.TryGetValue(id, out var source))
                    continue;
                var type = ComponentType(source);
                if (type is null)
                    continue;
                Component c;
                if (typeof(Transform).IsAssignableFrom(type))
                    c = AssetObjects.AddComponent(go, type);
                else
                    c = go.GetComponent(type) is { } existing && existing.GetType() == type && !_built.Values.Contains(existing)
                        ? existing // added already as another component's requirement
                        : AssetObjects.AddComponent(go, type);
                _built[id] = c;
                if (source.TypeName == "MonoBehaviour" || c is Behaviour)
                    behaviours.Add((source, c));
            }
        }
        // 3. hierarchy and transforms
        foreach (var o in _file.Objects.Where(o => o.TypeName is "Transform" or "RectTransform"))
        {
            if (!_built.TryGetValue(o.PathId, out var built) || built is not Transform t)
                continue;
            t.localPosition = V3(o.Fields.GetValueOrDefault("m_LocalPosition"));
            t.localRotation = Q(o.Fields.GetValueOrDefault("m_LocalRotation"));
            t.localScale = V3(o.Fields.GetValueOrDefault("m_LocalScale"));
            if (t is RectTransform rt)
            {
                rt.anchorMin = V2(o.Fields.GetValueOrDefault("m_AnchorMin"));
                rt.anchorMax = V2(o.Fields.GetValueOrDefault("m_AnchorMax"));
                rt.pivot = V2(o.Fields.GetValueOrDefault("m_Pivot"));
                rt.sizeDelta = V2(o.Fields.GetValueOrDefault("m_SizeDelta"));
                rt.anchoredPosition = V2(o.Fields.GetValueOrDefault("m_AnchoredPosition"));
            }
            if (o.Fields.GetValueOrDefault("m_Children") is List<object?> children)
                foreach (var child in children)
                    if (Resolve(child) is Transform ct)
                        ct.SetParent(t);
        }
        // 4. serialized fields (plan 1629: no event fires while they are read)
        var muted = UnityEngine.Events.UnityEventBase.PeriapsisMuted;
        UnityEngine.Events.UnityEventBase.PeriapsisMuted = true;
        try
        {
            foreach (var (source, c) in behaviours)
                Fill(source, c);
        }
        finally
        {
            UnityEngine.Events.UnityEventBase.PeriapsisMuted = muted;
        }
    }

    private Type? ComponentType(BundleObject o) => o.TypeName switch
    {
        "Transform" => typeof(Transform),
        "RectTransform" => typeof(RectTransform),
        "Canvas" => typeof(Canvas),
        "CanvasGroup" => typeof(CanvasGroup),
        "CanvasRenderer" => typeof(CanvasRenderer),
        "MonoBehaviour" => ScriptType(o),
        _ => null,
    };

    private Type? ScriptType(BundleObject o)
    {
        if (PathId(o.Fields.GetValueOrDefault("m_Script")) is not { } id || !_file.ByPathId.TryGetValue(id, out var script))
            return null;
        var asm = (script.Fields.GetValueOrDefault("m_AssemblyName") as string ?? "").Replace(".dll", "", StringComparison.OrdinalIgnoreCase);
        var ns = script.Fields.GetValueOrDefault("m_Namespace") as string ?? "";
        var cls = script.Fields.GetValueOrDefault("m_ClassName") as string ?? "";
        var full = ns.Length > 0 ? ns + "." + cls : cls;
        var type = FindType(asm, full);
        if (type is null)
            MissingScripts.Add(asm + ":" + full);
        return type;
    }

    /// <summary>
    /// Plan 1628: the mod assemblies of the most recent load (<see cref="NativeModLoader.Load"/>). A bundle's script is looked up there first: with a
    /// second load in the process (a test after another, a new world) the same mod is in two load contexts, and a prefab built with the first context's
    /// class is not the class the second context's code asks for (SCANsat's big map found no window component of its own type and stayed blank).
    /// </summary>
    internal static IReadOnlyList<Assembly> CurrentModAssemblies { get; set; } = Array.Empty<Assembly>();

    /// <summary>A class by assembly simple name: the stand-in assemblies are found through our own references, a mod's in the current load first, then any load context.</summary>
    internal static Type? FindType(string assembly, string fullName)
    {
        if (assembly == "UnityEngine.UI")
            return typeof(UnityEngine.UI.Button).Assembly.GetType(fullName);
        foreach (var a in CurrentModAssemblies)
            if (string.Equals(a.GetName().Name, assembly, StringComparison.OrdinalIgnoreCase) && a.GetType(fullName) is { } own)
                return own;
        foreach (var ctx in AssemblyLoadContext.All)
            foreach (var a in ctx.Assemblies)
                if (string.Equals(a.GetName().Name, assembly, StringComparison.OrdinalIgnoreCase) && a.GetType(fullName) is { } t)
                    return t;
        return null;
    }

    private static long? PathId(object? pptr) =>
        pptr is Dictionary<string, object?> d && d.GetValueOrDefault("m_FileID") is long file && file == 0 && d.GetValueOrDefault("m_PathID") is long id && id != 0
            ? id
            : null;

    private Object? Resolve(object? pptr)
    {
        if (pptr is not Dictionary<string, object?> d || d.GetValueOrDefault("m_PathID") is not long pathId || pathId == 0)
            return null;
        // Plan 2037: a reference with a file id names an object of another file (the external that id numbers, read from its folder).
        return d.GetValueOrDefault("m_FileID") is long fileId && fileId != 0 ? ExternalResolve(fileId, pathId) : ResolveLocal(pathId);
    }

    /// <summary>Plan 2037: the object an external reference names, built by the file that holds it (null when that file is not beside this one).</summary>
    private Object? ExternalResolve(long fileId, long pathId) => ExternalOwner(fileId)?.ObjectAt(pathId);

    /// <summary>Plan 2039: the prefabs of the file an external id names (built the first time), or null when that file is not beside this one.</summary>
    private BundlePrefabs? ExternalOwner(long fileId)
    {
        if (fileId < 1 || fileId > _file.Externals.Count)
            return null;
        var path = _file.Externals[(int)fileId - 1].PathName;
        var name = path[(path.LastIndexOf('/') + 1)..];
        if (!_links.Built.TryGetValue(name, out var other))
        {
            BundleFile? bundle = null;
            if (!_links.Loading.Contains(name))
                bundle = _links.Find?.Invoke(name);
            other = bundle is null ? null : new BundlePrefabs(bundle, _links);
            _links.Built[name] = other;
        }
        return other;
    }

    private Object? ResolveLocal(long id)
    {
        if (_built.TryGetValue(id, out var hit))
            return hit;
        if (!_file.ByPathId.TryGetValue(id, out var o))
            return null;
        Object? made = o.TypeName switch
        {
            "Sprite" => SpriteOf(o),
            "Texture2D" => TextureOf(o),
            "Font" => new Font { name = o.Name },
            "Material" => new Material(Shader.Find("")) { name = o.Name },
            // Plan 1636: a shader by its name (the parsed form's name, which Shader.Find uses; RasterPropMonitor looks its shaders up by it) [P: the
            // engine's serialized shader layout]; nothing is compiled.
            "Shader" => Shader.Find(o.Fields.GetValueOrDefault("m_ParsedForm") is Dictionary<string, object?> pf && pf.GetValueOrDefault("m_Name") is string sn && sn.Length > 0 ? sn : o.Name),
            // Plan 2152: a compute shader is a named stand-in (no kernel is found, a dispatch does nothing): a mod that loads one by name gets an object,
            // not a null and a "could not find asset" warning, and takes its own path for the missing kernels.
            "ComputeShader" => new ComputeShader { name = o.Name },
            _ => null,
        };
        if (made is not null)
            _built[id] = made;
        return made;
    }

    /// <summary>Textures decoded with pixels, and those left without (an unhandled format or missing stream bytes), for the report.</summary>
    public int TexturesDecoded { get; private set; }

    public int TexturesUndecoded { get; private set; }

    /// <summary>Plan 1625: a bundle texture with its base level decoded (<see cref="BundleTextures"/>); without pixels when its format is not handled.</summary>
    private Texture2D TextureOf(BundleObject o)
    {
        var t = new Texture2D
        {
            name = o.Name,
            width = (int)(o.Fields.GetValueOrDefault("m_Width") as long? ?? 0),
            height = (int)(o.Fields.GetValueOrDefault("m_Height") as long? ?? 0),
        };
        t.PeriapsisStoredBytes = BaseLevelBlocks(_file, o);
        // Plan 2269: the pixels are decoded when the texture is first read, not for every texture of the bundle when it is loaded. The counters count
        // the decodes that have run.
        var format = BundleTextures.FormatOf(o);
        var textureFormat = Enum.IsDefined(typeof(TextureFormat), format) ? (TextureFormat)format : TextureFormat.RGBA32;
        t.PeriapsisAdoptLazy(t.width, t.height, textureFormat, () =>
        {
            if (BundleTextures.Decode(_file, o) is { } d)
            {
                TexturesDecoded++;
                return d.Rgba;
            }
            TexturesUndecoded++;
            return null;
        });
        return t;
    }

    /// <summary>
    /// Plan 1919: a DXT1 or DXT5 texture's base level as the file stores it (its 4x4 blocks, without the mip chain that follows), or null for any other
    /// format. KSPTextureLoader's CPU path reads a map's raw data in that format; its size is the base level's (a DXT5 1024x1024 map is 1,048,576 bytes),
    /// and the file's bytes with the mips after it were the wrong size. Other formats keep the decoded pixels (the size the mod expects for those).
    /// </summary>
    private static byte[]? BaseLevelBlocks(BundleFile file, BundleObject o)
    {
        var format = BundleTextures.FormatOf(o);
        int blockBytes = format == (int)TextureFormat.DXT1 ? 8 : format == (int)TextureFormat.DXT5 ? 16 : 0;
        if (blockBytes == 0)
            return null;
        var w = (int)(o.Fields.GetValueOrDefault("m_Width") as long? ?? 0);
        var h = (int)(o.Fields.GetValueOrDefault("m_Height") as long? ?? 0);
        var stored = BundleTextures.StoredBytes(file, o);
        var baseSize = (long)((w + 3) / 4) * ((h + 3) / 4) * blockBytes;
        return stored is null || w <= 0 || h <= 0 || stored.Length < baseSize ? null : stored[..(int)baseSize];
    }

    private static float Num(object? v) => v switch
    {
        float f => f,
        double d => (float)d,
        long l => l,
        int i => i,
        _ => 0f,
    };

    /// <summary>Plan 2037: the atlas render-data entry of a packed sprite: the entry whose key is the sprite's <c>m_RenderDataKey</c>, or null.</summary>
    /// <remarks>Plan 2039: the atlas may sit in another file (SCANsat's large icons name scan_icons.scan's atlas through a file id 2); its entry, and the
    /// texture the entry names, are read in that file's context (<see cref="BundlePrefabs"/> of the owner), where its file ids mean its own externals.</remarks>
    private (BundlePrefabs Owner, Dictionary<string, object?> Entry)? AtlasEntry(BundleObject o)
    {
        if (o.Fields.GetValueOrDefault("m_SpriteAtlas") is not Dictionary<string, object?> ap || ap.GetValueOrDefault("m_PathID") is not long atlasId || atlasId == 0)
            return null;
        var owner = ap.GetValueOrDefault("m_FileID") is long fid && fid != 0 ? ExternalOwner(fid) : this;
        if (owner is null || !owner._file.ByPathId.TryGetValue(atlasId, out var atlas))
            return null;
        if (atlas.Fields.GetValueOrDefault("m_RenderDataMap") is not List<object?> map)
            return null;
        var key = o.Fields.GetValueOrDefault("m_RenderDataKey");
        foreach (var entry in map.OfType<Dictionary<string, object?>>())
            if (SameValue(entry.GetValueOrDefault("first"), key) && entry.GetValueOrDefault("second") is Dictionary<string, object?> value)
                return (owner, value);
        return null;
    }

    /// <summary>Plan 2037: two decoded values equal (dictionaries by their entries, lists by their items, byte arrays by their bytes).</summary>
    private static bool SameValue(object? a, object? b) => (a, b) switch
    {
        (Dictionary<string, object?> x, Dictionary<string, object?> y) => x.Count == y.Count && x.All(kv => y.TryGetValue(kv.Key, out var v) && SameValue(kv.Value, v)),
        (List<object?> x, List<object?> y) => x.Count == y.Count && x.Zip(y).All(p => SameValue(p.First, p.Second)),
        (byte[] x, byte[] y) => x.AsSpan().SequenceEqual(y),
        _ => Equals(a, b),
    };

    private static Rect RectOf(Dictionary<string, object?> r) =>
        new(Num(r.GetValueOrDefault("x")), Num(r.GetValueOrDefault("y")), Num(r.GetValueOrDefault("width")), Num(r.GetValueOrDefault("height")));

    /// <summary>
    /// Plan 1624: a sprite with its texture (the render data's <c>texture</c> reference) and its rectangle on it (<c>m_Rect</c>), so a canvas image names the
    /// texture and the part drawn [P: the field names are the bundle's type tree]. The texture has no pixels [H].
    /// </summary>
    private Sprite SpriteOf(BundleObject o)
    {
        var rd = o.Fields.GetValueOrDefault("m_RD") as Dictionary<string, object?>;
        // Plan 2037: a sprite packed into a sprite atlas has no texture of its own (m_RD.texture is null): its picture is the atlas texture, at the
        // rectangle the atlas's render-data map gives for the sprite's key (SCANsat's toolbar icons are packed in scan_icons.scan's UI_Sprite atlas).
        if (PathId(rd?.GetValueOrDefault("texture")) is null && AtlasEntry(o) is { } atlasHit)
        {
            var (owner, packed) = atlasHit;
            var atlasTexture = owner.Resolve(packed.GetValueOrDefault("texture")) as Texture2D;
            var packedRect = packed.GetValueOrDefault("textureRect") as Dictionary<string, object?>;
            var drawn = packedRect is null ? new Rect(0f, 0f, atlasTexture?.width ?? 0, atlasTexture?.height ?? 0) : RectOf(packedRect);
            var packedSprite = Sprite.Create(atlasTexture ?? new Texture2D { name = o.Name }, drawn, new Vector2(0.5f, 0.5f));
            packedSprite.name = o.Name;
            return packedSprite;
        }
        var tex = Resolve(rd?.GetValueOrDefault("texture")) as Texture2D;
        var rect = o.Fields.GetValueOrDefault("m_Rect") as Dictionary<string, object?>;
        var r = rect is null ? new Rect(0f, 0f, tex?.width ?? 0, tex?.height ?? 0)
            : new Rect(Num(rect.GetValueOrDefault("x")), Num(rect.GetValueOrDefault("y")), Num(rect.GetValueOrDefault("width")), Num(rect.GetValueOrDefault("height")));
        var s = Sprite.Create(tex ?? new Texture2D { name = o.Name }, r, new Vector2(0.5f, 0.5f));
        s.name = o.Name;
        return s;
    }

    // ---- fields ----------------------------------------------------------------------------------------------------------------------

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private void Fill(BundleObject source, Component c)
    {
        if (c is Behaviour bh && source.Fields.GetValueOrDefault("m_Enabled") is bool enabled)
            bh.enabled = enabled;
        if (c is UnityEngine.UI.Text text && source.Fields.GetValueOrDefault("m_FontData") is Dictionary<string, object?> font)
            foreach (var (k, v) in font)
                SetMember(c, k, v);
        if (c is UnityEngine.UI.Dropdown dd && source.Fields.GetValueOrDefault("m_Options") is Dictionary<string, object?> opts &&
            opts.GetValueOrDefault("m_Options") is List<object?> list)
        {
            dd.options = list.OfType<Dictionary<string, object?>>()
                .Select(x => new UnityEngine.UI.Dropdown.OptionData(x.GetValueOrDefault("m_Text") as string ?? "") { image = Resolve(x.GetValueOrDefault("m_Image")) as Sprite })
                .ToList();
            FieldsSet++;
        }
        foreach (var (k, v) in source.Fields)
            if (!BaseFields.Contains(k) && k != "m_FontData" && !(c is UnityEngine.UI.Dropdown && k == "m_Options"))
                SetMember(c, k, v);
    }

    /// <summary>Text's font data names differ from its properties (script reference: Text.supportRichText, Text.resizeTextForBestFit).</summary>
    private static readonly Dictionary<string, string> Renames = new()
    {
        ["m_RichText"] = "supportRichText", ["m_BestFit"] = "resizeTextForBestFit", ["m_OnClick"] = "onClick", ["m_TextComponent"] = "textComponent",
    };

    private void SetMember(object target, string field, object? value)
    {
        var type = target.GetType();
        var names = new List<string> { field };
        if (Renames.TryGetValue(field, out var renamed))
            names.Add(renamed);
        if (field.StartsWith("m_", StringComparison.Ordinal) && field.Length > 2)
            names.Add(char.ToLowerInvariant(field[2]) + field[3..]);
        foreach (var n in names)
        {
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                if (t.GetField(n, Any | BindingFlags.DeclaredOnly) is { } f && !f.IsInitOnly && !f.IsLiteral)
                {
                    if (typeof(UnityEngine.Events.UnityEventBase).IsAssignableFrom(f.FieldType))
                    {
                        AddPersistentCalls(f.GetValue(target) as UnityEngine.Events.UnityEventBase, value); // plan 1629
                        return;
                    }
                    if (TryConvert(value, f.FieldType, out var cv))
                    {
                        f.SetValue(target, cv);
                        FieldsSet++;
                        return;
                    }
                }
                if (t.GetProperty(n, Any | BindingFlags.DeclaredOnly) is { CanWrite: true } p && p.GetIndexParameters().Length == 0)
                {
                    if (typeof(UnityEngine.Events.UnityEventBase).IsAssignableFrom(p.PropertyType))
                    {
                        if (p.CanRead)
                            AddPersistentCalls(p.GetValue(target) as UnityEngine.Events.UnityEventBase, value); // plan 1629
                        return;
                    }
                    if (TryConvert(value, p.PropertyType, out var cv))
                    {
                        try
                        {
                            p.SetValue(target, cv);
                            FieldsSet++;
                            return;
                        }
                        catch (TargetInvocationException)
                        {
                            break;
                        }
                    }
                }
            }
        }
        UnsetFields.Add(type.Name + "." + field);
    }

    /// <summary>Plan 1629: listeners wired in the prefab's events (a toggle's or button's <c>m_PersistentCalls</c>).</summary>
    public int PersistentCallsWired { get; private set; }

    /// <summary>
    /// Plan 1629: a serialized event's listeners: <c>m_PersistentCalls.m_Calls</c>, each with <c>m_Target</c>, <c>m_MethodName</c>, <c>m_Mode</c>,
    /// <c>m_Arguments</c> and <c>m_CallState</c> (0: off) [P: the bundle's type tree names them; the meaning of the modes from the script reference's
    /// PersistentListenerMode]. SCANsat's tool strip opens its windows only through these.
    /// </summary>
    private void AddPersistentCalls(UnityEngine.Events.UnityEventBase? ev, object? value)
    {
        if (ev is null || value is not Dictionary<string, object?> d || d.GetValueOrDefault("m_PersistentCalls") is not Dictionary<string, object?> pc ||
            pc.GetValueOrDefault("m_Calls") is not List<object?> calls)
            return;
        foreach (var call in calls.OfType<Dictionary<string, object?>>())
        {
            if (call.GetValueOrDefault("m_CallState") is long state && state == 0)
                continue;
            var target = Resolve(call.GetValueOrDefault("m_Target"));
            var method = call.GetValueOrDefault("m_MethodName") as string;
            if (target is null || string.IsNullOrEmpty(method))
                continue;
            var mode = (int)(call.GetValueOrDefault("m_Mode") as long? ?? 1);
            var a = call.GetValueOrDefault("m_Arguments") as Dictionary<string, object?>;
            object? arg = mode switch
            {
                2 => Resolve(a?.GetValueOrDefault("m_ObjectArgument")),
                3 => (int)(a?.GetValueOrDefault("m_IntArgument") as long? ?? 0),
                4 => F(a ?? new Dictionary<string, object?>(), "m_FloatArgument"),
                5 => a?.GetValueOrDefault("m_StringArgument") as string ?? "",
                6 => a?.GetValueOrDefault("m_BoolArgument") is bool b ? b : a?.GetValueOrDefault("m_BoolArgument") is long lb && lb != 0,
                _ => null,
            };
            ev.PeriapsisPersistent.Add(new UnityEngine.Events.PeriapsisPersistentCall { Target = target, Method = method, Mode = mode, Argument = arg });
            PersistentCallsWired++;
        }
    }

    private bool TryConvert(object? value, Type target, out object? result)
    {
        result = null;
        try
        {
            if (typeof(Object).IsAssignableFrom(target))
            {
                var r = Resolve(value);
                if (r is null || target.IsInstanceOfType(r))
                {
                    result = r;
                    return true;
                }
                if (r is GameObject g && typeof(Component).IsAssignableFrom(target))
                {
                    result = g.GetComponent(target);
                    return true;
                }
                if (r is Component comp && target == typeof(GameObject))
                {
                    result = comp.gameObject;
                    return true;
                }
                return false;
            }
            if (value is null)
                return !target.IsValueType;
            if (target.IsEnum)
            {
                result = Enum.ToObject(target, Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture));
                return true;
            }
            if (target == typeof(string))
            {
                result = value as string;
                return value is string;
            }
            if (target == typeof(bool))
            {
                result = value is bool b ? b : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture) != 0;
                return true;
            }
            if (target.IsPrimitive)
            {
                result = Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }
            if (value is Dictionary<string, object?> d)
            {
                if (target == typeof(Color))
                {
                    result = new Color(F(d, "r"), F(d, "g"), F(d, "b"), F(d, "a"));
                    return true;
                }
                if (target == typeof(Vector2))
                {
                    result = V2(d);
                    return true;
                }
                if (target == typeof(Vector3))
                {
                    result = V3(d);
                    return true;
                }
                if (target == typeof(Quaternion))
                {
                    result = Q(d);
                    return true;
                }
                if (target == typeof(Rect))
                {
                    result = new Rect(F(d, "x"), F(d, "y"), F(d, "width"), F(d, "height"));
                    return true;
                }
                if (target == typeof(RectOffset))
                {
                    result = new RectOffset((int)F(d, "m_Left"), (int)F(d, "m_Right"), (int)F(d, "m_Top"), (int)F(d, "m_Bottom"));
                    return true;
                }
                if (target.IsClass && !target.IsAbstract && target.GetConstructor(Type.EmptyTypes) is not null ||
                    target.IsValueType && !target.IsPrimitive)
                {
                    var obj = Activator.CreateInstance(target)!;
                    foreach (var (k, v) in d)
                        SetMember(obj, k, v);
                    result = obj;
                    return true;
                }
                return false;
            }
            if (value is IList items && (target.IsArray || typeof(IList).IsAssignableFrom(target) && target.IsGenericType))
            {
                var element = target.IsArray ? target.GetElementType()! : target.GetGenericArguments()[0];
                var converted = new List<object?>();
                foreach (var item in items)
                {
                    if (!TryConvert(item, element, out var ci))
                        return false;
                    converted.Add(ci);
                }
                if (target.IsArray)
                {
                    var arr = Array.CreateInstance(element, converted.Count);
                    for (var i = 0; i < converted.Count; i++)
                        arr.SetValue(converted[i], i);
                    result = arr;
                }
                else
                {
                    var l = (IList)Activator.CreateInstance(target)!;
                    foreach (var ci in converted)
                        l.Add(ci);
                    result = l;
                }
                return true;
            }
        }
        catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException or ArgumentException or MissingMethodException)
        {
            return false;
        }
        return false;
    }

    private static float F(Dictionary<string, object?> d, string k) =>
        d.GetValueOrDefault(k) switch { float f => f, double x => (float)x, long l => l, _ => 0f };

    private static float F(object? o, string k) => o is Dictionary<string, object?> d ? F(d, k) : 0f;

    private static Vector2 V2(object? o) => new(F(o, "x"), F(o, "y"));

    private static Vector3 V3(object? o) => new(F(o, "x"), F(o, "y"), F(o, "z"));

    private static Quaternion Q(object? o) => o is Dictionary<string, object?> ? new Quaternion(F(o, "x"), F(o, "y"), F(o, "z"), F(o, "w")) : Quaternion.identity;
}
