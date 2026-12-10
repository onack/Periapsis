// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2027: the stand-in <c>GameSettings</c> fields take their values from the install's <c>settings.cfg</c> (the stock defaults where the file has no
/// such name). Kopernicus's terrain warning and the other mods read these fields; a field that disagrees with the file sends a mod down the wrong branch.
/// </summary>
public sealed class GameSettingsValuesTests
{
    /// <summary>The field fixes the first use of <c>GameSettings</c> makes: the install root must be set before that, or the fields keep the defaults.</summary>
    [ModuleInitializer]
    internal static void SetInstallRootForFieldDefaults()
    {
        if (Periapsis.ModHost.Native.Game.GameHooks.InstallRoot is null && StockInstall.Root is { Length: > 0 } root)
            Periapsis.ModHost.Native.Game.GameHooks.InstallRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    private const string SettingsText = """
        SETTINGS_FILE_VERSION = 1.3.0
        FRAMERATE_LIMIT = 120
        SHIP_VOLUME = 0.5
        KERBIN_TIME = True
        VERBOSE_DEBUG_LOG = False
        MAP_MAX_ORBIT_BEFORE_FORCE2D = 150
        PHYSICS_FRAME_DT_LIMIT = 0.04
        PAW_NUMERIC_SLIDERS = False
        SOUND_NORMALIZER_SKIPSAMPLES = 0
        SOME_TEXT = hello there
        TERRAIN
        {
            preset = Default
        }
        """;

    [Fact]
    public void Install_values_are_read_from_the_settings_file_text()
    {
        var file = ConfigNode.Parse(SettingsText);
        Assert.Equal(120, GameSettingsValues.Int(file, "FRAMERATE_LIMIT", 60));
        Assert.Equal(0.5f, GameSettingsValues.Float(file, "SHIP_VOLUME", 1f));
        Assert.True(GameSettingsValues.Bool(file, "KERBIN_TIME", false));
        Assert.False(GameSettingsValues.Bool(file, "VERBOSE_DEBUG_LOG", true));
        Assert.Equal(150, GameSettingsValues.Int(file, "MAP_MAX_ORBIT_BEFORE_FORCE2D", 10));
        Assert.Equal(0.04f, GameSettingsValues.Float(file, "PHYSICS_FRAME_DT_LIMIT", 1f), 6);
        Assert.Equal("hello there", GameSettingsValues.ValueOf(file, "SOME_TEXT"));
    }

    [Fact]
    public void A_missing_name_or_an_unreadable_value_takes_the_stock_default()
    {
        var file = ConfigNode.Parse(SettingsText);
        Assert.Equal(7, GameSettingsValues.Int(file, "NOT_IN_THE_FILE", 7));
        Assert.True(GameSettingsValues.Bool(file, "NOT_IN_THE_FILE", true));
        Assert.Equal(2.5f, GameSettingsValues.Float(file, "NOT_IN_THE_FILE", 2.5f));
        // A value of the wrong shape is not read as a number: the default stands.
        Assert.Equal(9, GameSettingsValues.Int(file, "SOME_TEXT", 9));
        Assert.Equal(3, GameSettingsValues.Int(file, "SHIP_VOLUME", 3)); // 0.5 is not an integer
        Assert.False(GameSettingsValues.Bool(file, "SHIP_VOLUME", false));
    }

    [Fact]
    public void Without_an_install_root_there_is_no_settings_node_and_every_read_is_the_default()
    {
        Assert.Null(GameSettingsValues.ReadInstallSettings(""));
        Assert.Null(GameSettingsValues.ReadInstallSettings(Path.Combine("no-such-install-2027", Guid.NewGuid().ToString("N"))));
        Assert.Null(GameSettingsValues.ValueOf(null, "FRAMERATE_LIMIT"));
        Assert.Equal(60, GameSettingsValues.Int(null, "FRAMERATE_LIMIT", 60));
        Assert.True(GameSettingsValues.Bool(null, "KERBIN_TIME", true));
    }

    [Fact]
    public void The_corpus_read_fields_are_declared_with_the_types_the_mods_bind_to()
    {
        // The field names and types the corpus mods read (modsigs over the mods' own metadata, plan 2027); a missing or re-typed one is a
        // MissingFieldException in the method that reads it.
        var expected = new (string Name, Type Type)[]
        {
            ("AUTOSTRUT_SYMMETRY", typeof(bool)), ("DELTAV_APP_ENABLED", typeof(bool)), ("DELTAV_CALCULATIONS_ENABLED", typeof(bool)),
            ("EXTENDED_BURNTIME", typeof(bool)), ("FI_LOG_TEMP_ERROR", typeof(bool)), ("KERBIN_TIME", typeof(bool)),
            ("LOG_MISSING_KEYS_TO_FILE", typeof(bool)), ("PAW_NUMERIC_SLIDERS", typeof(bool)), ("SHOW_TRANSLATION_KEYS_ON_SCREEN", typeof(bool)),
            ("SIMULATE_IN_BACKGROUND", typeof(bool)), ("SOUND_NORMALIZER_ENABLED", typeof(bool)), ("SURFACE_FX", typeof(bool)),
            ("VERBOSE_DEBUG_LOG", typeof(bool)), ("FRAMERATE_LIMIT", typeof(int)), ("MAP_MAX_ORBIT_BEFORE_FORCE2D", typeof(int)),
            ("SOUND_NORMALIZER_SKIPSAMPLES", typeof(int)), ("SYNC_VBL", typeof(int)), ("TEMPERATURE_GAUGES_MODE", typeof(int)),
            ("TERRAIN_SHADER_QUALITY", typeof(int)), ("MASTER_VOLUME", typeof(float)), ("PHYSICS_FRAME_DT_LIMIT", typeof(float)),
            ("SHIP_VOLUME", typeof(float)), ("SOUND_NORMALIZER_RESPONSIVENESS", typeof(float)), ("SOUND_NORMALIZER_THRESHOLD", typeof(float)),
            ("UI_SCALE", typeof(float)), ("UI_SCALE_APPS", typeof(float)), ("UI_VOLUME", typeof(float)), ("WARP_TO_MANNODE_MARGIN", typeof(float)),
            ("CAMERA_NEXT", typeof(KeyBinding)), ("HEADLIGHT_TOGGLE", typeof(KeyBinding)), ("MODIFIER_KEY", typeof(KeyBinding)),
            ("TAKE_SCREENSHOT", typeof(KeyBinding)), ("THROTTLE_CUTOFF", typeof(KeyBinding)), ("THROTTLE_DOWN", typeof(KeyBinding)),
            ("THROTTLE_UP", typeof(KeyBinding)), ("TRANSLATE_DOWN", typeof(KeyBinding)), ("TRANSLATE_UP", typeof(KeyBinding)),
            ("BRAKES", typeof(KeyBinding)), ("Editor_pitchDown", typeof(KeyBinding)), ("Editor_pitchUp", typeof(KeyBinding)),
            ("Editor_resetRotation", typeof(KeyBinding)), ("Editor_rollLeft", typeof(KeyBinding)), ("Editor_rollRight", typeof(KeyBinding)),
            ("Editor_toggleSymMethod", typeof(KeyBinding)), ("Editor_yawLeft", typeof(KeyBinding)), ("Editor_yawRight", typeof(KeyBinding)),
        };
        foreach (var (name, type) in expected)
        {
            var field = typeof(GameSettings).GetField(name, BindingFlags.Public | BindingFlags.Static);
            Assert.True(field is not null, $"GameSettings.{name} must be a public static field");
            Assert.True(field!.FieldType == type, $"GameSettings.{name} must be {type.Name}, is {field.FieldType.Name}");
        }
    }

    [InstallSettingsFact]
    public void Every_numeric_or_flag_field_that_the_install_names_holds_the_install_value()
    {
        var file = GameSettingsValues.ReadInstallSettings(StockInstall.Root!);
        Assert.NotNull(file);
        // The stand-in must have read an install: a field keeps its default when the type was first used with no install root (the module
        // initializer above sets the root before any test runs).
        Assert.NotNull(GameSettingsValues.Install);

        var checkedNames = new List<string>();
        foreach (var field in typeof(GameSettings).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType != typeof(bool) && field.FieldType != typeof(int) && field.FieldType != typeof(float))
                continue;
            var text = GameSettingsValues.ValueOf(file, field.Name);
            if (text is null)
                continue;
            var value = field.GetValue(null);
            if (field.FieldType == typeof(bool))
                Assert.True(bool.TryParse(text, out var b) && (bool)value! == b, $"GameSettings.{field.Name} is {value}, the install says {text}");
            else if (field.FieldType == typeof(int))
                Assert.True(int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && (int)value! == i,
                    $"GameSettings.{field.Name} is {value}, the install says {text}");
            else
                Assert.True(float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && Math.Abs((float)value! - f) < 1e-6f,
                    $"GameSettings.{field.Name} is {value}, the install says {text}");
            checkedNames.Add(field.Name);
        }
        // The install names more than these, and the corpus reads them: the check is not vacuous.
        Assert.True(checkedNames.Count >= 25, $"only {checkedNames.Count} fields were compared with the install");
        Assert.Contains("FRAMERATE_LIMIT", checkedNames);
        Assert.Contains("MAP_MAX_ORBIT_BEFORE_FORCE2D", checkedNames);
        Assert.Contains("TERRAIN_SHADER_QUALITY", checkedNames);
    }
}

/// <summary>
/// A fact that needs the install's <c>settings.cfg</c>. xunit 2.9.3 has no <c>Assert.Skip</c>, so the skip is decided at discovery: no install named by
/// <c>PERIAPSIS_KSP_INSTALL</c>, or an install with no <c>settings.cfg</c> (a stock Steam install has none), reports as Skipped, not as passed or failed.
/// </summary>
public sealed class InstallSettingsFactAttribute : FactAttribute
{
    public InstallSettingsFactAttribute()
    {
        if (StockInstall.Root is not { Length: > 0 } root)
            Skip = "no reference install; set PERIAPSIS_KSP_INSTALL to the install root";
        else if (!File.Exists(Path.Combine(root, "settings.cfg")))
            Skip = "the install has no settings.cfg (a stock Steam install has none)";
    }
}
