// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;

namespace Periapsis.Data.Scene;

/// <summary>Which nodes of a figure prefab are left out of the picture (plan 348): the prefab carries every pack and parachute variant, the headlamp flares, the physics proxies and the effect anchors.</summary>
public static class CrewFigureVisibility
{
    /// <summary>
    /// True when the node at <paramref name="path"/> (from the prefab root) and everything under it is not drawn. [H], our choice of what the figure wears: the figure's own
    /// jetpack (<c>model01/jetpack01</c>: the base and two tanks) stays, and every pack under <c>model/</c> (the parachute container, the storage packs, the cargo pack) is left out, being
    /// variants the original shows in states this head does not have; the headlamp flares are additive sprites, the collider proxy and the thruster effect anchors have nothing to draw.
    /// Shared by the head and the mod host's stand-in kerbal (plan 2190: a mod's portrait of the person draws the same figure).
    /// </summary>
    public static bool IsHidden(string path) =>
        path == "model" || path.StartsWith("model/", StringComparison.Ordinal)
        || path.EndsWith("headlamp", StringComparison.Ordinal) || path.Contains("/headlamp/", StringComparison.Ordinal)
        || path.EndsWith("jetpackColliderModel", StringComparison.Ordinal)
        || path.EndsWith("FXGroupHolder", StringComparison.Ordinal) || path.Contains("/FXGroupHolder/", StringComparison.Ordinal);

    /// <summary>
    /// True for the helmet and visor nodes (plan 395): drawn while the person's helmet is on, hidden while it is off. Not a visibility rule of the prefab (the
    /// helmet is drawn by <see cref="IsHidden"/>'s terms); the head and the mod host's stand-in kerbal switch them with the helmet state.
    /// </summary>
    public static bool IsHelmetPiece(string path) => path.EndsWith("helmet01/helmet", StringComparison.Ordinal) || path.EndsWith("helmet01/visor", StringComparison.Ordinal);
}
