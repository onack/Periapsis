// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;

// Plan 2027: the value source of the stand-in GameSettings fields. The game keeps its settings in the install's settings.cfg (root values, KSP's
// "NAME = value" lines); a mod reads them as fields and branches on them (Kopernicus's terrain warning, the flight readouts, the volume normaliser).
// A field takes the file's value when the install has the name, else the stock default written in its declaration (the reference install's
// settings.cfg, read as data). Read once, when the first field is used, from the install root the native host has set by then (PQSCache's preset
// list reads the same file the same way). Nothing here writes the file.
public static class GameSettingsValues
{
    private static readonly ConfigNode SettingsFile = ReadInstallSettings(Periapsis.ModHost.Native.Game.GameHooks.InstallRoot);

    /// <summary>The install root's <c>settings.cfg</c> as a node, or null when the root is empty or the file is missing.</summary>
    public static ConfigNode ReadInstallSettings(string installRoot)
    {
        if (string.IsNullOrEmpty(installRoot))
            return null;
        return ConfigNode.Load(Path.Combine(installRoot, "settings.cfg"));
    }

    /// <summary>The text of a settings name in a settings node, or null when the node or the name is missing.</summary>
    public static string ValueOf(ConfigNode settings, string name) => settings?.GetValue(name)?.Trim();

    public static bool Bool(ConfigNode settings, string name, bool fallback) =>
        ValueOf(settings, name) is { } text && bool.TryParse(text, out var value) ? value : fallback;

    public static int Int(ConfigNode settings, string name, int fallback) =>
        ValueOf(settings, name) is { } text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    public static float Float(ConfigNode settings, string name, float fallback) =>
        ValueOf(settings, name) is { } text && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    /// <summary>The install's settings node the fields read (null without an install root).</summary>
    public static ConfigNode Install => SettingsFile;

    public static bool Bool(string name, bool fallback) => Bool(SettingsFile, name, fallback);

    public static int Int(string name, int fallback) => Int(SettingsFile, name, fallback);

    public static float Float(string name, float fallback) => Float(SettingsFile, name, fallback);
}

// Plan 2027: the GameSettings fields the corpus mods read that no stand-in declared before (a read of one was a MissingFieldException in that method).
// Each takes the install's settings.cfg value, which is also its stock default here.
public partial class GameSettings
{
    /// <summary>KSPCommunityFixes' delta-v readouts and the extended burn time (the install's value [C]).</summary>
    public static bool EXTENDED_BURNTIME = GameSettingsValues.Bool("EXTENDED_BURNTIME", false);

    public static bool DELTAV_CALCULATIONS_ENABLED = GameSettingsValues.Bool("DELTAV_CALCULATIONS_ENABLED", true);

    public static bool DELTAV_APP_ENABLED = GameSettingsValues.Bool("DELTAV_APP_ENABLED", true);

    public static bool AUTOSTRUT_SYMMETRY = GameSettingsValues.Bool("AUTOSTRUT_SYMMETRY", true);

    public static bool FI_LOG_TEMP_ERROR = GameSettingsValues.Bool("FI_LOG_TEMP_ERROR", false);

    public static bool PAW_NUMERIC_SLIDERS = GameSettingsValues.Bool("PAW_NUMERIC_SLIDERS", false);

    public static bool SURFACE_FX = GameSettingsValues.Bool("SURFACE_FX", true);

    public static int TEMPERATURE_GAUGES_MODE = GameSettingsValues.Int("TEMPERATURE_GAUGES_MODE", 3);

    /// <summary>The master volume (0 to 1). The install's MASTER_VOLUME, 0 there [C]: the host plays no sound through it.</summary>
    public static float MASTER_VOLUME = GameSettingsValues.Float("MASTER_VOLUME", 0f);

    /// <summary>The physics frame's time limit, seconds [C: the install's value].</summary>
    public static float PHYSICS_FRAME_DT_LIMIT = GameSettingsValues.Float("PHYSICS_FRAME_DT_LIMIT", 0.04f);

    /// <summary>The volume normaliser (KSPCommunityFixes' override of the stock one) [C: the install's values].</summary>
    public static bool SOUND_NORMALIZER_ENABLED = GameSettingsValues.Bool("SOUND_NORMALIZER_ENABLED", true);

    public static float SOUND_NORMALIZER_THRESHOLD = GameSettingsValues.Float("SOUND_NORMALIZER_THRESHOLD", 1f);

    public static float SOUND_NORMALIZER_RESPONSIVENESS = GameSettingsValues.Float("SOUND_NORMALIZER_RESPONSIVENESS", 16f);

    public static int SOUND_NORMALIZER_SKIPSAMPLES = GameSettingsValues.Int("SOUND_NORMALIZER_SKIPSAMPLES", 0);

    /// <summary>Plan 2367: the light quality and the stock reflection probe's settings Deferred reads (the install's values; a read was a
    /// MissingFieldException in its scene-load and start methods).</summary>
    public static int LIGHT_QUALITY = GameSettingsValues.Int("LIGHT_QUALITY", 8);

    public static int REFLECTION_PROBE_REFRESH_MODE = GameSettingsValues.Int("REFLECTION_PROBE_REFRESH_MODE", 0);

    public static int REFLECTION_PROBE_TEXTURE_RESOLUTION = GameSettingsValues.Int("REFLECTION_PROBE_TEXTURE_RESOLUTION", 1);
}
