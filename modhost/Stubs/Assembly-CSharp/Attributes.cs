// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;

// Plan 1610 (ADR-020): the attributes and enums a compiled mod's metadata names. Names and shapes (field or property) are loader literals
// from `docs/analysis-tools/modsigs` (attribute usages with their named arguments: on KSPEvent `active`, `externalToEVAOnly`, `guiActive`,
// `guiActiveEditor`, `guiActiveUnfocused` are fields and `guiName` a property; on KSPField `guiActive`, `isPersistant` fields and
// `guiName` a property). Enum values a mod compiles in are labelled with where they come from.

/// <summary>Marks a part module field that is read from the part config and, when persistent, saved.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public class KSPField : Attribute
{
    public bool isPersistant;
    public bool guiActive;
    public bool guiActiveEditor;
    // Plan 1621: named-argument kinds as the corpus compiles them (modsigs over 27 DLLs): guiUnits is a property (4 DLLs), guiActiveUnfocused and
    // unfocusedRange are fields. A mismatch made reading the attribute throw, and the field was silently left out of Fields (Near Future Propulsion).
    public bool guiActiveUnfocused;
    public float unfocusedRange;
    public string guiUnits { get; set; } = "";
    public string guiFormat = "";
    public string category = "";
    public bool advancedTweakable;
    public bool requireFullControl;
    public string groupName;
    public string groupDisplayName;
    public bool groupStartCollapsed;

    /// <summary>Plan 1634 (Firespitter's attribute blobs): the event's name (kept).</summary>
    public string name;

    public string guiName { get; set; }
}

/// <summary>Marks a part module method as a button (an event).</summary>
[AttributeUsage(AttributeTargets.Method)]
public class KSPEvent : Attribute
{
    public bool active = true;
    public bool guiActive;
    public bool guiActiveEditor;
    public bool guiActiveUnfocused;
    /// <summary>Plan 1871: the button shows uncommanded, while the part is not the focus (KAS's docking-mode toggle, KIS's container inventory
    /// button). Without this field reading the attribute throws and the method's button is lost from the part window.</summary>
    public bool guiActiveUncommand;
    /// <summary>Default [H]: the published reference names the field but not its default.</summary>
    public bool externalToEVAOnly = true;
    /// <summary>Default [H] (metres).</summary>
    public float unfocusedRange = 2f;
    public bool isDefault;
    public bool requireFullControl;
    public bool advancedTweakable;
    public string category = "";
    public string groupName;
    public string groupDisplayName;

    /// <summary>Plan 1634 (SystemHeat): whether the event's part-window group starts folded. Without it the attribute could not be read and the
    /// module's events were lost (the census's new named-argument check).</summary>
    public bool groupStartCollapsed;

    /// <summary>Plan 1634 (Firespitter's attribute blobs): the event's name (kept).</summary>
    public string name;

    public string guiName { get; set; }

    public string guiIcon { get; set; }
}

/// <summary>Marks a part module method as an action (bindable to an action group).</summary>
[AttributeUsage(AttributeTargets.Method)]
public class KSPAction : Attribute
{
    public KSPActionGroup actionGroup;
    public bool isPersistent = true;
    public bool advancedTweakable;
    public bool requireFullControl;

    public KSPAction()
    {
    }

    public KSPAction(string guiName) => this.guiName = guiName;

    public KSPAction(string guiName, KSPActionGroup actionGroup)
    {
        this.guiName = guiName;
        this.actionGroup = actionGroup;
    }

    /// <summary>Plan 1634: a field, as SystemHeat's attribute blobs set it (a named field argument; it was a property).</summary>
    public string guiName;
}

/// <summary>Action groups. Values [H] (flags in the order the published reference lists them).</summary>
[Flags]
public enum KSPActionGroup
{
    None = 0,
    Stage = 1,
    Gear = 2,
    Light = 4,
    RCS = 8,
    SAS = 16,
    Brakes = 32,
    Abort = 64,
    Custom01 = 128,
    Custom02 = 256,
    Custom03 = 512,
    Custom04 = 1024,
    Custom05 = 2048,
    Custom06 = 4096,
    Custom07 = 8192,
    Custom08 = 16384,
    Custom09 = 32768,
    Custom10 = 65536,
    REPLACEWITHDEFAULT = 131072,
}

/// <summary>How an action was triggered. Values [H].</summary>
public enum KSPActionType
{
    Toggle = 0,
    Activate = 1,
    Deactivate = 2,
}

/// <summary>The argument an action method receives.</summary>
public class KSPActionParam
{
    public KSPActionParam(KSPActionGroup group, KSPActionType type)
    {
        this.group = group;
        this.type = type;
    }

    public KSPActionGroup group { get; }

    public KSPActionType type { get; }

    public bool Cancel { get; set; }

    /// <summary>Plan 1634 (Firespitter): seconds before the action may fire again (kept).</summary>
    public float Cooldown { get; set; }
}

/// <summary>Marks a behaviour the game creates at a scene start.</summary>
[AttributeUsage(AttributeTargets.Class)]
public class KSPAddon : Attribute
{
    public readonly Startup startup;
    public readonly bool once;

    public KSPAddon(Startup startup, bool once)
    {
        this.startup = startup;
        this.once = once;
    }

    /// <summary>
    /// When an addon starts. <c>MainMenu = 2</c> and <c>Flight = 7</c> are <c>[P]</c>: the constants DMagic.dll's attribute blobs hold
    /// (modsigs) on classes whose published source says MainMenu and Flight. Both equal the scene of that name (<see cref="GameScenes"/>), so
    /// the others are set to their scene's number too: <c>[H]</c>.
    /// </summary>
    public enum Startup
    {
        Instantly = -2,
        EveryScene = -1,
        MainMenu = 2,
        Settings = 3,
        Credits = 4,
        SpaceCentre = 5,
        EditorAny = 6,
        Flight = 7,
        TrackingStation = 8,
        PSystemSpawn = 9,
        EditorVAB = 6,
        EditorSPH = 6,
        // Plan 1620: the composite values. -4 and -5 are what the corpus compiled in (the load census, 5 addons in 4 DLLs); -4 is flight and editor [P] (the
        // windows that carry it show in both); -5 flight, editor and space centre [H]; -3 and -6 are not in the corpus [H]. Plan 1610's 100 to 103 were guesses
        // no DLL used.
        AllGameScenes = -3,
        FlightAndEditor = -4,
        FlightEditorAndKSC = -5,
        FlightAndKSC = -6,
    }
}

/// <summary>Marks a scenario module and the scenes it lives in.</summary>
[AttributeUsage(AttributeTargets.Class)]
public class KSPScenario : Attribute
{
    public KSPScenario(ScenarioCreationOptions createOptions, params GameScenes[] tgtScenes)
    {
        this.createOptions = createOptions;
        this.tgtScenes = tgtScenes;
    }

    public ScenarioCreationOptions createOptions { get; }

    public GameScenes[] tgtScenes { get; }
}

/// <summary>Which games a scenario is added to. <c>AddToAllGames = 126</c> is <c>[P]</c> (DMagic.dll's blob, source says AddToAllGames).</summary>
[Flags]
public enum ScenarioCreationOptions
{
    None = 0,
    AddToNewSandboxGames = 2,
    AddToNewScienceSandboxGames = 4,
    AddToNewCareerGames = 8,
    AddToExistingSandboxGames = 16,
    AddToExistingScienceSandboxGames = 32,
    AddToExistingCareerGames = 64,
    AddToAllGames = 126,
}

/// <summary>Scenes. <c>SPACECENTER = 5</c>, <c>EDITOR = 6</c>, <c>FLIGHT = 7</c>, <c>TRACKSTATION = 8</c> are <c>[P]</c> (DMagic.dll's KSPScenario blob, its source's scene list); the others <c>[H]</c>.</summary>
public enum GameScenes
{
    LOADING = 0,
    LOADINGBUFFER = 1,
    MAINMENU = 2,
    SETTINGS = 3,
    CREDITS = 4,
    SPACECENTER = 5,
    EDITOR = 6,
    FLIGHT = 7,
    TRACKSTATION = 8,
    PSYSTEM = 9,
    MISSIONBUILDER = 10,
}

/// <summary>Declares a plugin assembly's name and version.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public class KSPAssembly : Attribute
{
    public KSPAssembly(string name, int versionMajor, int versionMinor)
    {
        this.name = name;
        this.versionMajor = versionMajor;
        this.versionMinor = versionMinor;
    }

    /// <summary>Plan 1620: with a revision (7 corpus DLLs).</summary>
    public KSPAssembly(string name, int versionMajor, int versionMinor, int versionRevision) : this(name, versionMajor, versionMinor) => this.versionRevision = versionRevision;

    public int versionRevision { get; }

    public string name { get; }

    public int versionMajor { get; }

    public int versionMinor { get; }
}

/// <summary>Declares an assembly a plugin needs.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public class KSPAssemblyDependency : Attribute
{
    public KSPAssemblyDependency(string name, int versionMajor, int versionMinor)
    {
        this.name = name;
    }

    // Plan 2017: the four-argument form the corpus binds (KSPBurst's Burst package search, Kopernicus, KSPCommunityFixes, KSPTextureLoader, ROUtils).
    public KSPAssemblyDependency(string name, int versionMajor, int versionMinor, int versionPatch)
        : this(name, versionMajor, versionMinor)
    {
    }

    // Plan 2017: a field, as the game declares it. KSPBurst reads it with ldfld in its dependency scan (AssemblyUtil.HasKSPBurstDependency), which
    // a property does not satisfy: MissingFieldException, the next failure after the Reverse member was added.
    public readonly string name;
}

/// <summary>Plan 2365 (D): the equal-major form of the dependency attribute, which a corpus assembly's attribute scan (Kopernicus's parser) names by type.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public class KSPAssemblyDependencyEqualMajor : KSPAssemblyDependency
{
    public KSPAssemblyDependencyEqualMajor(string name, int versionMajor, int versionMinor)
        : base(name, versionMajor, versionMinor)
    {
    }
}
