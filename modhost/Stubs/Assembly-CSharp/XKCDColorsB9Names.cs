// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using UnityEngine;

// Plan 2367 slice E: the colour names B9PartSwitch's colour parser looks up. Its ColorParser reads every static Color property of XKCDColors
// (and of UnityEngine.Color) into a dictionary, and a part-switch subtype that names a colour missing from it throws "Could not value parse as
// color" and raises the fatal-error dialog (the realism set's Diana run named Ocean; OliveDrab and MediumGrey are the other names of that list).

public static partial class XKCDColors
{
    /// <summary>Plan 2367: the public xkcd colour survey's value for its name [H: the game's class uses the survey's hex code].</summary>
    public static Color Ocean => H(0x017b92);

    /// <summary>Plan 2367: the public xkcd colour survey's value for its name [H].</summary>
    public static Color OliveDrab => H(0x6f7632);

    /// <summary>Plan 2367: the public xkcd colour survey's value for its name [H].</summary>
    public static Color MediumGrey => H(0x7d7f7c);
}
