// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

// Plan 1642 (ADR-020): the members the load census listed for the alarm-clock mod, the toolbar wrapper, the click-through blocker and the stock
// alarm-clock disabler (modsigs of KerbalAlarmClock.dll, ToolbarControl.dll, ClickThroughBlocker.dll, StockAlarmClockDisabler.dll). Names and
// signatures are the mods' member references; behaviour is ours, labelled where guessed.

/// <summary>
/// The stock alarm clock's scenario. Periapsis has its own stock-style alarm clock (sim/Alarms); this object stands for it in the layer. A mod that
/// destroys it (the stock alarm-clock disabler's prefixes do) turns ours off: <see cref="PeriapsisDisabled"/> is what the head reads [P: the disabler's
/// documented purpose; the original's alarm clock then shows no button and fires no alarm].
/// </summary>
public class AlarmClockScenario : ScenarioModule
{
    private static AlarmClockScenario _instance;

    private static bool _started;

    public static AlarmClockScenario Instance => _instance;

    /// <summary>
    /// Not a loader literal: true once a scene started the stock alarm clock and a mod destroyed its scenario or its app (the engine's null test: a
    /// destroyed object compares equal to null).
    /// </summary>
    public static bool PeriapsisDisabled => _started && (_instance == null || KSP.UI.Screens.AlarmClockApp.Instance == null);

    /// <summary>The host: a fresh stock alarm clock for a new world.</summary>
    public static void PeriapsisReset()
    {
        _instance = new AlarmClockScenario();
        KSP.UI.Screens.AlarmClockApp.Instance = new KSP.UI.Screens.AlarmClockApp();
        _started = false;
    }

    /// <summary>
    /// The host, when a game scene starts: the stock alarm clock wakes, loads and starts its app; each is a patch point where a mod's recorded
    /// prefixes run (the disabler's targets are <c>OnAwake</c>, <c>OnLoad</c>, <c>OnSave</c> and the app's <c>OnAppInitialized</c>, measured) [P].
    /// </summary>
    public static void PeriapsisStartScene()
    {
        if (_instance == null && KSP.UI.Screens.AlarmClockApp.Instance == null && !_started)
            PeriapsisReset();
        _started = true;
        if (_instance != null)
        {
            _instance.OnAwake();
            if (_instance != null)
                _instance.OnLoad(new ConfigNode("SCENARIO"));
        }
        KSP.UI.Screens.AlarmClockApp.Instance?.OnAppInitialized();
    }

    public override void OnAwake() => PeriapsisRunPatchPoint(this, nameof(OnAwake), Array.Empty<object>());

    public override void OnLoad(ConfigNode node) => PeriapsisRunPatchPoint(this, nameof(OnLoad), new object[] { node });

    public override void OnSave(ConfigNode node) => PeriapsisRunPatchPoint(this, nameof(OnSave), new object[] { node });

    /// <summary>Not a loader literal: runs the recorded prefixes on a method of the stock alarm clock (the stand-in decides, plan 1636).</summary>
    internal static void PeriapsisRunPatchPoint(object instance, string method, object[] args)
    {
        var target = instance.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly);
        if (target != null && Periapsis.ModHost.Native.Game.GameHooks.RunPrefixes is { } run)
        {
            object result = null;
            run(target, instance, args, ref result);
        }
    }
}

namespace KSP.UI.Screens
{
    /// <summary>A stock application on the toolbar.</summary>
    public class UIApp : MonoBehaviour
    {
        private ApplicationLauncherButton _button;

        public ApplicationLauncherButton appLauncherButton => _button ??= new ApplicationLauncherButton();

        public virtual void OnAppInitialized()
        {
        }
    }

    /// <summary>The stock alarm clock's toolbar application (see <see cref="AlarmClockScenario"/>).</summary>
    public class AlarmClockApp : UIApp
    {
        public static AlarmClockApp Instance;

        public override void OnAppInitialized() => AlarmClockScenario.PeriapsisRunPatchPoint(this, nameof(OnAppInitialized), Array.Empty<object>());
    }

    /// <summary>The tracking station's screen (the alarm-clock mod jumps to a vessel there) [H: nothing happens].</summary>
    public class SpaceTracking : MonoBehaviour
    {
        public void SetVessel(Vessel v, bool keepFocusPos)
        {
        }
    }

}

namespace Contracts
{
    public partial class Contract
    {
        /// <summary>When the contract expires (UT; 0: none).</summary>
        public double DateDeadline { get; set; }

        /// <summary>One line about the contract (the mod's own synopsis).</summary>
        public string Synopsys => GetSynopsys();
    }
}

public partial class Orbit
{
    /// <summary>
    /// The true anomaly now, in radians (a field, as the mods bind it; refreshed with the mean anomaly by <see cref="PeriapsisRefreshAnomalies"/>)
    /// [P: the stand-in's radian convention for anomalies].
    /// </summary>
    public double trueAnomaly;

    /// <summary>The distance from the body's centre now (refreshed with <see cref="trueAnomaly"/>).</summary>
    public double radius;

    /// <summary>Not a loader literal: sets <see cref="trueAnomaly"/> and <see cref="radius"/> from <see cref="meanAnomaly"/>.</summary>
    public void PeriapsisRefreshAnomalies()
    {
        trueAnomaly = PeriapsisTrueFromMean(meanAnomaly);
        radius = semiMajorAxis * (1 - eccentricity * eccentricity) / (1 + eccentricity * Math.Cos(trueAnomaly));
    }

    /// <summary>The true anomaly of a direction given in the world's (Y-up) axes.</summary>
    public double GetTrueAnomalyOfZupVector(Vector3d vector) => TrueAnomalyFromVector(vector.xzy);

    private double PeriapsisTrueFromMean(double m)
    {
        var e = eccentricity;
        if (e >= 1)
            return m;
        var ea = m;
        for (var i = 0; i < 30; i++)
            ea -= (ea - e * Math.Sin(ea) - m) / (1 - e * Math.Cos(ea));
        return 2 * Math.Atan2(Math.Sqrt(1 + e) * Math.Sin(ea / 2), Math.Sqrt(1 - e) * Math.Cos(ea / 2));
    }
}

public partial class ManeuverNode
{
    /// <summary>The node's handle on the map (none is shown here).</summary>
    public ManeuverGizmo attachedGizmo;

    /// <summary>The burn frame's rotation [H: identity].</summary>
    public Quaternion nodeRotation = Quaternion.identity;
}

/// <summary>A vessel or body's orbit line (nothing draws it here).</summary>
public class OrbitRenderer : OrbitRendererBase
{
}

public partial class OrbitRendererBase
{
    public bool isFocused;
}

public partial class Vessel
{
    public OrbitRenderer orbitRenderer;

    public void AttachPatchedConicsSolver()
    {
    }

    public void DetachPatchedConicsSolver()
    {
    }
}

public partial class Part
{
    /// <summary>
    /// Plan 1761: a part event (KSP's <c>Part.SendEvent</c>, which TweakScale sends after it rescales a part). The layer has no part-event listeners yet, so
    /// the event goes to no one [H]; the rescale itself is applied by the mod before it is sent.
    /// </summary>
    public void SendEvent(string eventName, BaseEventDetails eventDetails, int options = 0)
    {
    }

    /// <summary>How a part is highlighted (values [P]).</summary>
    public enum HighlightType
    {
        Disabled = 0,
        OnMouseOver = 1,
        AlwaysOn = 2,
    }

    public HighlightType highlightType = HighlightType.OnMouseOver;

    /// <summary>Whether its highlight shows (nothing is drawn here) [H].</summary>
    public bool HighlightActive { get; private set; }

    public void SetHighlight(bool active, bool recursive) => HighlightActive = active;

    public void SetHighlightColor(Color color)
    {
    }

    public void SetHighlightDefault() => HighlightActive = false;

    /// <summary>Plan 1762: the joint that attaches the part to its parent (none until a joint is made; the stand-in makes none).</summary>
    public PartJoint attachJoint;

    /// <summary>Plan 1762: the renderers a highlight covers (none here: nothing is drawn through the stand-in [H]).</summary>
    public List<Renderer> HighlightRenderer { get; set; } = new List<Renderer>();

    /// <summary>Plan 1762: the part's model renderers are looked up again on the next use (none are cached by the stand-in).</summary>
    public void ResetModelRenderersCache()
    {
    }

    /// <summary>Plan 1762: whether a highlight also covers the part's children (kept; nothing is drawn here [H]).</summary>
    public bool RecurseHighlight { get; set; }

    /// <summary>Plan 1762: makes the part's attach joint (no PhysX joint is built by the stand-in [H]).</summary>
    public void CreateAttachJoint(AttachModes modes)
    {
    }

    /// <summary>Plan 1762: KAS sets a link target's highlight mode when its link state changes (kept; nothing is drawn here).</summary>
    public void SetHighlightType(HighlightType type) => highlightType = type;

    /// <summary>Plan 1752: the highlight colour a mod gives its part (Kerbal Planetary Base Systems' nuclear storage). Kept; nothing is drawn here [H].</summary>
    public Color highlightColor = Color.white;

    /// <summary>Plan 1752: a mod's highlight switch on its part (the same as <see cref="SetHighlight"/> without recursion).</summary>
    public void Highlight(bool active) => SetHighlight(active, false);

    /// <summary>Plan 1752: the resource transfer dialog a part opens. The stand-in opens no dialog, so there is nothing to check.</summary>
    public void CheckTransferDialog()
    {
    }
}

public partial class ProtoCrewMember
{
    public string displayName => name;
}

public partial class ModuleScienceConverter
{
    [KSPField]
    public int scienceCap = 500;

    [KSPField]
    public int scienceMultiplier = 5;

    /// <summary>Science a day for this much data [H: the layer runs no lab; 0].</summary>
    public double CalculateScienceRate(float data) => 0;
}

public partial class ModuleScienceLab
{
    [KSPField]
    public float dataStorage = 750;

    [KSPField(isPersistant = true)]
    public float dataStored;

    [KSPField(isPersistant = true)]
    public float storedScience;

    public ModuleScienceConverter Converter => part != null ? part.FindModuleImplementing<ModuleScienceConverter>() : null;
}

public partial class MapView
{
    /// <summary>The orbit lines' material (an instance field, as the alarm clock binds it; nothing is drawn with it here).</summary>
    public Material orbitLinesMaterial;

    /// <summary>Not a loader literal: the host makes the scene's map view object (findable by type) with its material.</summary>
    public static void PeriapsisCreate()
    {
        fetch = new GameObject("MapView").AddComponent<MapView>();
        fetch.orbitLinesMaterial = new Material(Shader.Find("Particles/Additive"));
    }
}

public partial class PauseMenu
{
    public static bool exists => false;
}

public partial class EditorLogic
{
    /// <summary>The craft's rotation in the editor [H: identity].</summary>
    public static Quaternion VesselRotation => Quaternion.identity;
}

public partial class FlightDriver
{
    /// <summary>Loading a vessel from a save is the host's (nothing happens) [H].</summary>
    public static void StartAndFocusVessel(Game game, int vesselIndex) =>
        Debug.Log("[FlightDriver] switch to vessel " + vesselIndex + " requested (the host switches vessels)");
}

public static partial class GamePersistence
{
    /// <summary>The host owns saves: nothing is loaded here [H].</summary>
    public static Game LoadGame(string saveFileName, string saveFolder, bool nullIfIncompatible, bool suppressIncompatibleMessage) => null;
}

public static partial class EnumExtensions
{
    /// <summary>An enum value's description attribute, else its name.</summary>
    public static string Description(this Enum e)
    {
        var field = e.GetType().GetField(e.ToString());
        var attr = field != null ? (System.ComponentModel.DescriptionAttribute)Attribute.GetCustomAttribute(field, typeof(System.ComponentModel.DescriptionAttribute)) : null;
        return attr?.Description ?? e.ToString();
    }
}

public static partial class GameObjectExtension
{
    public static void DestroyGameObject(this GameObject go)
    {
        if (go != null)
            UnityEngine.Object.Destroy(go);
    }

    /// <summary>Plan 1861: destroys the object now (Kopernicus's sun patch calls it by name, with the object as its one argument).</summary>
    public static void DestroyGameObjectImmediate(GameObject go)
    {
        if (go != null)
            UnityEngine.Object.DestroyImmediate(go);
    }
}

public partial class GameSettings
{
    /// <summary>The install's UI_VOLUME, 0.5 there [C] (plan 2027: was 1 [H]).</summary>
    public static float UI_VOLUME = GameSettingsValues.Float("UI_VOLUME", 0.5f);

    public static KeyBinding THROTTLE_CUTOFF = new KeyBinding();

    /// <summary>Plan 2365 (D): the stage key. RealChute's <c>RealChuteModule.get_PressedStage</c> reads it each frame; the stock default is Space [H].</summary>
    public static KeyBinding LAUNCH_STAGES = new KeyBinding(UnityEngine.KeyCode.Space);
}

public static partial class GameEvents
{
    public static EventVoid onGUIAdministrationFacilitySpawn = new EventVoid("onGUIAdministrationFacilitySpawn");
    public static EventVoid onGUIAdministrationFacilityDespawn = new EventVoid("onGUIAdministrationFacilityDespawn");
    public static EventVoid onGUIAstronautComplexSpawn = new EventVoid("onGUIAstronautComplexSpawn");
    public static EventVoid onGUIAstronautComplexDespawn = new EventVoid("onGUIAstronautComplexDespawn");
    public static EventVoid onGUIMissionControlSpawn = new EventVoid("onGUIMissionControlSpawn");
    public static EventVoid onGUIMissionControlDespawn = new EventVoid("onGUIMissionControlDespawn");
    public static EventVoid onUIScaleChange = new EventVoid("onUIScaleChange");
    // Plan 1752: raised by the editor's toolbar; the stand-ins do not raise it (no editor toolbar here).
    public static EventVoid onGUIEditorToolbarReady = new EventVoid("onGUIEditorToolbarReady");
}
