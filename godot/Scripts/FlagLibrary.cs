// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;

namespace Periapsis.GodotHead;

/// <summary>
/// The flag images of the running game (plan 350, docs/31): the catalogue of the install's <c>Flags</c> folders and the user folder, and the
/// textures made from them. Configured once at boot (<see cref="Configure"/>) and read by every drawing path: part decals in flight and in the editor, the planted flag, the space
/// centre pole and the picker. A decal texture is in the Unity head's row order (the model coordinates were authored for it, see <see cref="TextureCache"/>); a preview
/// (the picker, the editor button) is in Godot's own top-first order. Files are read from the install at run time and never copied.
/// </summary>
public static class FlagLibrary
{
    private static readonly Dictionary<string, ImageTexture?> Decals = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageTexture?> Previews = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, FlagDecalData?> DecalData = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Resolved = new(StringComparer.Ordinal);
    private static FlagCatalogue _catalogue = FlagCatalogue.Scan(null, null);
    private static Action<string> _log = _ => { };

    /// <summary>Gives the agency flag url of the running game (set by the flight boot; null or empty means the default flag).</summary>
    public static Func<string?>? AgencyProvider { get; set; }

    /// <summary>The agency flag now, always a url that resolves (or the default).</summary>
    public static string Agency => UrlOrDefault(AgencyProvider?.Invoke());

    /// <summary>The catalogue; rescanned by <see cref="Configure"/> and <see cref="Rescan"/>.</summary>
    public static FlagCatalogue Catalogue => _catalogue;

    private static string? _gameData;
    private static string? _userFolder;

    /// <summary>The install's <c>GameData</c> folder this library was configured with (plan 426: the agency logos live in it too), or null.</summary>
    public static string? GameDataDirectory => _gameData;

    /// <summary>Points the library at the install's <c>GameData</c> folder and the user flags folder (either may be null) and forgets every cached texture.</summary>
    public static void Configure(string? gameDataDirectory, string? userFolder, Action<string>? log = null)
    {
        _gameData = gameDataDirectory;
        _userFolder = userFolder;
        if (log is not null)
            _log = log;
        Rescan();
    }

    /// <summary>Lists the folders again (the player may have put an image in the user folder) and drops the cached textures.</summary>
    public static void Rescan()
    {
        _catalogue = FlagCatalogue.Scan(_gameData, _userFolder);
        Decals.Clear();
        WhiteDecals.Clear();
        Previews.Clear();
        Cloths.Clear();
        Resolved.Clear();
    }

    /// <summary>The flag a url draws: itself when it resolves, else the default flag.</summary>
    public static string UrlOrDefault(string? url)
    {
        // Asked for every decal every frame, so the answer (a few file probes) is kept until the folders are scanned again.
        var key = url ?? "";
        if (!Resolved.TryGetValue(key, out var found))
        {
            found = _catalogue.UrlOrDefault(url);
            Resolved[key] = found;
        }
        return found;
    }

    /// <summary>The flag's name for a button or a plaque: the file name without folders.</summary>
    public static string DisplayName(string? url)
    {
        var clean = UrlOrDefault(url);
        var slash = clean.LastIndexOf('/');
        return slash >= 0 ? clean.Substring(slash + 1) : clean;
    }

    /// <summary>
    /// The texture for a model's own coordinates (Unity row order), or null when the url resolves to nothing readable. Its transparent pixels stay transparent (plan 2228:
    /// a craft's flag decal shows the part beneath where the flag is see-through, as the original does); <see cref="WhiteDecalTexture"/> is the picture over white.
    /// </summary>
    public static ImageTexture? DecalTexture(string? url)
    {
        var key = UrlOrDefault(url);
        if (Decals.TryGetValue(key, out var cached))
            return cached;
        ImageTexture? texture = null;
        if (_catalogue.Resolve(key) is { } path)
        {
            try
            {
                texture = TextureCacheFor().Load(path);
            }
            catch (Exception ex)
            {
                _log($"[Periapsis.Godot] flag '{key}' failed to load ({ex.Message})");
            }
        }
        Decals[key] = texture;
        return texture;
    }

    private static readonly Dictionary<string, ImageTexture?> WhiteDecals = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The picture for a model's own coordinates (Unity row order) over opaque white cloth (plan 388): the planted flag and the space centre pole, which carry a white cloth
    /// under the image. Null when the url resolves to nothing readable.
    /// </summary>
    public static ImageTexture? WhiteDecalTexture(string? url)
    {
        var key = UrlOrDefault(url);
        if (!WhiteDecals.TryGetValue(key, out var cloth))
        {
            cloth = OverWhite(DecalTexture(key));
            WhiteDecals[key] = cloth;
        }
        return cloth;
    }

    /// <summary>The picture of a flag as it reads (top row first), for buttons and the picker; null when it cannot be read.</summary>
    public static ImageTexture? PreviewTexture(string? url)
    {
        var key = UrlOrDefault(url);
        if (Previews.TryGetValue(key, out var cached))
            return cached;
        ImageTexture? texture = null;
        if (_catalogue.Resolve(key) is { } path)
        {
            try
            {
                var image = Image.LoadFromFile(path);
                if (image is not null && image.GetWidth() > 0)
                    texture = ImageTexture.CreateFromImage(image);
            }
            catch (Exception ex)
            {
                _log($"[Periapsis.Godot] flag '{key}' preview failed ({ex.Message})");
            }
        }
        Previews[key] = texture;
        return texture;
    }

    private static readonly Dictionary<string, ImageTexture?> Cloths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The flag picture on a white cloth (plan 388): the image's transparent parts show the white cloth under it, as the original's flags do, instead of being cut out. Top row first,
    /// for the planted flag's quads; null when the flag cannot be read.
    /// </summary>
    public static ImageTexture? ClothTexture(string? url)
    {
        var key = UrlOrDefault(url);
        if (!Cloths.TryGetValue(key, out var cloth))
        {
            cloth = OverWhite(PreviewTexture(key));
            Cloths[key] = cloth;
        }
        return cloth;
    }

    /// <summary>A copy of <paramref name="texture"/> with every pixel blended over opaque white (an image with no transparency comes back the same picture). Null stays null.</summary>
    public static ImageTexture? OverWhite(ImageTexture? texture)
    {
        if (texture is null)
            return null;
        var image = texture.GetImage();
        if (image is null || image.IsCompressed())
            return texture;
        image.Convert(Image.Format.Rgba8);
        var data = image.GetData();
        for (var i = 0; i + 3 < data.Length; i += 4)
        {
            var a = data[i + 3];
            if (a == 255)
                continue;
            for (var c = 0; c < 3; c++)
                data[i + c] = (byte)((data[i + c] * a + 255 * (255 - a) + 127) / 255);
            data[i + 3] = 255;
        }
        return ImageTexture.CreateFromImage(Image.CreateFromData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, data));
    }

    private static TextureCache? _textures;

    private static TextureCache TextureCacheFor() => _textures ??= new TextureCache(_log);

    /// <summary>The decal quad names of a part definition (cached), or null when the part has no <c>FlagDecal</c> module.</summary>
    public static FlagDecalData? DecalsOf(PartDefinition definition)
    {
        if (!DecalData.TryGetValue(definition.Name, out var data))
        {
            data = FlagDecalData.ReadPart(definition);
            DecalData[definition.Name] = data;
        }
        return data;
    }

    /// <summary>
    /// Paints <paramref name="url"/> on every flag decal mesh under <paramref name="root"/>: the mesh instances of the objects the quad names point at (an object, or one of its
    /// descendants, found by the name the model file gave it, case-insensitively); <paramref name="shown"/> false hides them, <paramref name="mirrored"/> flips the picture.
    /// <paramref name="overWhite"/> paints the picture over opaque white cloth (the planted flag, the pole; plan 388) instead of cutting its transparent parts out. Each gets a
    /// material of its own, a copy of the quad's own with the albedo replaced, so the part template's shared materials are never touched. Returns how many mesh instances were painted.
    /// </summary>
    public static int PaintDecals(Node root, IReadOnlyList<string> quadNames, string? url, bool shown = true, bool mirrored = false, bool overWhite = false)
    {
        var texture = overWhite ? WhiteDecalTexture(url) : DecalTexture(url);
        if (texture is null)
            return 0;
        var painted = 0;
        foreach (var mesh in DecalMeshes(root, quadNames))
        {
            mesh.Visible = shown;
            PaintMeshWith(mesh, texture, mirrored, overWhite);
            painted++;
        }
        return painted;
    }

    /// <summary>
    /// Paints <paramref name="url"/> on one mesh that is not named by a quad (plan 2181: the flag patch on a person's pack, whose prefab mesh is an unnamed piece). Same material rules as
    /// <see cref="PaintDecals"/>; the mesh's visibility is left as it is. Returns false when the url has no readable picture.
    /// </summary>
    public static bool PaintMesh(MeshInstance3D mesh, string? url, bool mirrored = false)
    {
        var texture = DecalTexture(url);
        if (texture is null)
            return false;
        PaintMeshWith(mesh, texture, mirrored, overWhite: false);
        return true;
    }

    private static void PaintMeshWith(MeshInstance3D mesh, ImageTexture texture, bool mirrored, bool overWhite)
    {
        var source = mesh.MaterialOverride as StandardMaterial3D
            ?? mesh.Mesh?.SurfaceGetMaterial(0) as StandardMaterial3D;
        var material = source is not null ? (StandardMaterial3D)source.Duplicate() : new StandardMaterial3D { Roughness = 0.8f };
        material.AlbedoTexture = texture;
        material.AlbedoColor = Colors.White;
        // Plan 2228: the picture's transparent parts are cut out (the part beneath shows through), as a cut-out flag is; a picture over white cloth is opaque.
        if (overWhite)
            material.Transparency = BaseMaterial3D.TransparencyEnum.Disabled;
        else
        {
            material.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            material.AlphaScissorThreshold = 0.5f;
        }
        // A mirrored decal reads right to left: the horizontal texture coordinate runs backwards.
        material.Uv1Scale = new Vector3(mirrored ? -1f : 1f, 1f, 1f);
        material.Uv1Offset = new Vector3(mirrored ? 1f : 0f, 0f, 0f);
        mesh.MaterialOverride = material;
    }

    /// <summary>The mesh instances of the objects <paramref name="quadNames"/> name under <paramref name="root"/> (what <see cref="PaintDecals"/> paints).</summary>
    public static List<MeshInstance3D> DecalMeshes(Node root, IReadOnlyList<string> quadNames)
    {
        var meshes = new List<MeshInstance3D>();
        foreach (var node in Walk(root))
        {
            if (node is Node3D holder && MatchesQuad(holder, quadNames))
                meshes.AddRange(MeshesUnder(holder));
        }
        return meshes;
    }

    private static bool MatchesQuad(Node3D node, IReadOnlyList<string> quadNames)
    {
        var name = node.HasMeta(ModelBuilder.ModelNodeNameMeta) ? node.GetMeta(ModelBuilder.ModelNodeNameMeta).AsString() : node.Name.ToString();
        foreach (var quad in quadNames)
        {
            if (string.Equals(name, quad, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static IEnumerable<MeshInstance3D> MeshesUnder(Node3D holder)
    {
        foreach (var child in holder.GetChildren())
        {
            if (child is MeshInstance3D mesh)
                yield return mesh;
            else if (child is Node3D deeper && !deeper.HasMeta(ModelBuilder.ModelNodeNameMeta))
            {
                foreach (var m in MeshesUnder(deeper))
                    yield return m;
            }
        }
    }

    private static IEnumerable<Node> Walk(Node node)
    {
        yield return node;
        foreach (var child in node.GetChildren())
        {
            foreach (var deeper in Walk(child))
                yield return deeper;
        }
    }

    /// <summary>The folder user flags live in, for the picker's hint, or null.</summary>
    public static string? UserFolder => _userFolder;

    /// <summary>Creates the user folder if it does not exist (so the player can drop images in it) and returns whether it exists after.</summary>
    public static bool EnsureUserFolder()
    {
        if (string.IsNullOrEmpty(_userFolder))
            return false;
        try
        {
            Directory.CreateDirectory(_userFolder);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
