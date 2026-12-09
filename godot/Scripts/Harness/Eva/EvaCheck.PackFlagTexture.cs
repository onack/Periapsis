// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using Godot;

namespace Periapsis.GodotHead;

/// <summary>
/// Plan 2205: which picture the pack's flag patch carries. The step <c>packFlagTexture</c> compares the patch's albedo with the agency flag's own picture
/// (<see cref="FlagLibrary.DecalTexture"/> of <see cref="FlagLibrary.Agency"/>, the same cached object the planted flag uses) and with the prefab's placeholder
/// (the mesh's own surface material). Pictures are compared by a hash of their pixels, so a copy of the agency flag counts as the agency flag too.
/// </summary>
public sealed partial class EvaCheck
{
    private void PackFlagTextureStep()
    {
        var decal = Figure()?.PackFlagDecal;
        if (decal is null || !GodotObject.IsInstanceValid(decal))
        {
            Step("packFlagTexture", new Dictionary<string, object?> { ["patchFound"] = false }, false);
            return;
        }
        var agencyUrl = FlagLibrary.Agency;
        var expected = FlagLibrary.DecalTexture(agencyUrl);
        var painted = decal.MaterialOverride as StandardMaterial3D;
        var albedo = painted?.AlbedoTexture;
        var placeholder = (decal.Mesh?.SurfaceGetMaterial(0) as StandardMaterial3D)?.AlbedoTexture;
        var agencyHash = HashOfPicture(expected);
        var albedoHash = HashOfPicture(albedo);
        var placeholderHash = HashOfPicture(placeholder);
        var sameObject = albedo is not null && ReferenceEquals(albedo, expected);
        var samePixels = agencyHash is not null && agencyHash == albedoHash;
        var differsFromPlaceholder = placeholderHash is not null && placeholderHash != albedoHash;
        Step("packFlagTexture", new Dictionary<string, object?>
        {
            ["patchFound"] = true,
            ["agencyFlagUrl"] = agencyUrl,
            ["overrideIsStandardMaterial"] = painted is not null,
            ["surfaceCount"] = decal.Mesh?.GetSurfaceCount() ?? 0,
            ["albedoIsAgencyFlagObject"] = sameObject,
            ["albedoPixelsEqualAgencyFlag"] = samePixels,
            ["albedoDiffersFromPlaceholder"] = differsFromPlaceholder,
            ["albedoPicture"] = albedoHash,
            ["agencyFlagPicture"] = agencyHash,
            ["placeholderPicture"] = placeholderHash,
            ["placeholderPath"] = placeholder?.ResourcePath,
        }, painted is not null && samePixels && differsFromPlaceholder);
    }

    /// <summary>A short hash of a picture's pixels and size, or null when there is no picture.</summary>
    private static string? HashOfPicture(Texture2D? texture)
    {
        if (texture is null)
            return null;
        var image = texture.GetImage();
        if (image is null)
            return "no-image";
        var digest = Convert.ToHexString(SHA256.HashData(image.GetData()))[..16];
        return $"{digest} {image.GetWidth()}x{image.GetHeight()} {image.GetFormat()}";
    }
}
