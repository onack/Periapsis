// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using UnityEngine;

// Plan 1615 (ADR-020): the stock toolbar a mod adds its button to (Near Future Electrical's reactor and capacitor windows, modsigs).
// Plan 1619: a working toolbar. The host makes it Ready once the scene's addons have started (and fires the ready event); every added button is kept
// with its callbacks and texture, the head shows it in its own tool rail, and a press runs onTrue/onFalse as a toggle. Member names are the ones
// the corpus's DLLs bind to (modsigs: Near Future Electrical, Dynamic Battery Storage, SystemHeat, SCANsat, Kerbal Actuators, Contract Configurator).
namespace KSP.UI
{
    /// <summary>The toolbar button's toggle (a mod reads it to see whether its button exists; nothing on it is read here).</summary>
    public partial class UIRadioButton : MonoBehaviour
    {
        /// <summary>Plan 1627: the button's sprites when on and off (SCANsat and Contract Configurator put their own; nothing draws them here [H]).</summary>
        public ButtonState stateTrue = new ButtonState();

        public ButtonState stateFalse = new ButtonState();
    }

    /// <summary>Plan 1627: one state's sprites.</summary>
    [System.Serializable]
    public class ButtonState
    {
        public string name;
        public Sprite normal;
        public Sprite highlight;
        public Sprite pressed;
        public Sprite disabled;
    }
}

namespace KSP.UI.Screens
{
    /// <summary>A toolbar button: its callbacks, texture and on/off state.</summary>
    public partial class ApplicationLauncherButton : MonoBehaviour
    {
        public KSP.UI.UIRadioButton toggleButton = new KSP.UI.UIRadioButton();

        /// <summary>Plan 1642: the callbacks are public fields, as the stock alarm-clock disabler binds them (it sets the stock clock's button's
        /// onTrue, onFalse, onHover, onHoverOut, onEnable and onDisable; modsigs).</summary>
        public Callback onTrue, onFalse, onHover, onHoverOut, onEnable, onDisable;

        internal Callback OnTrue { get => onTrue; set => onTrue = value; }
        internal Callback OnFalse { get => onFalse; set => onFalse = value; }
        internal Callback OnHover { get => onHover; set => onHover = value; }
        internal Callback OnHoverOut { get => onHoverOut; set => onHoverOut = value; }
        internal Callback OnEnable { get => onEnable; set => onEnable = value; }
        internal Callback OnDisable { get => onDisable; set => onDisable = value; }

        /// <summary>The texture (its database name is <c>Texture.name</c>).</summary>
        public Texture Texture { get; private set; }

        /// <summary>True while the button is on (its window open).</summary>
        public bool IsOn { get; private set; }

        /// <summary>The scenes it shows in, as the mod gave them (not read [H]).</summary>
        public ApplicationLauncher.AppScenes Scenes { get; internal set; }

        /// <summary>The type that added it (from its onTrue callback's target).</summary>
        public string Owner => OnTrue?.Target?.GetType().FullName ?? OnTrue?.Method.DeclaringType?.FullName ?? PeriapsisAddedBy?.GetName().Name ?? "";

        /// <summary>Plan 2360: the assembly that added a button with no callbacks (the life-support mod reads its button's toggle instead), for its owner and title.</summary>
        public System.Reflection.Assembly PeriapsisAddedBy { get; set; }

        /// <summary>Plan 2360: the toggle shows the button's state, as the original's does (a mod that reads <c>toggleButton.Value</c> draws its window from it).</summary>
        private void ShowStateOnToggle()
        {
            if (toggleButton != null)
                toggleButton.Value = IsOn;
        }

        public void SetTexture(Texture texture) => Texture = texture;

        /// <summary>Turns it on; <paramref name="makeCall"/> runs onTrue.</summary>
        public void SetTrue(bool makeCall = true)
        {
            IsOn = true;
            ShowStateOnToggle();
            if (makeCall)
                OnTrue?.Invoke();
        }

        /// <summary>Turns it off; <paramref name="makeCall"/> runs onFalse.</summary>
        public void SetFalse(bool makeCall = true)
        {
            IsOn = false;
            ShowStateOnToggle();
            PeriapsisOpenedByPress = false; // Plan 2053: the mod's own off ends a window the press opened (the press sets it again if one is still open)
            if (makeCall)
                OnFalse?.Invoke();
        }

        public Vector3 GetAnchor() => GetAnchorUR();

        public Vector3 GetAnchorUL() => ToolbarAnchor(left: true);

        public Vector3 GetAnchorUR() => ToolbarAnchor(left: false);

        /// <summary>
        /// Plan 2033: the button's own corner on the head's screen (y up, canvas units), so a mod that places its window by its button places it at the
        /// rail's button. Before the head reports the button, the old guess near the top right of a 1920 x 1080 screen [H].
        /// </summary>
        private Vector3 ToolbarAnchor(bool left)
        {
            if (PeriapsisScreenRect is not Rect r)
                return new Vector3(1860, 1020, 0);
            var point = new Vector3(left ? r.xMin : r.xMax, Screen.height - r.yMin, 0);
            Periapsis.ModHost.Native.Gui.CanvasUiRecorder.SetToolbarAnchor(point.x, point.y, new Rect(r.xMin, Screen.height - r.yMax, r.width, r.height), Owner);
            return point;
        }

        /// <summary>Plan 2033: the button's rectangle on the head's screen (top-down pixels), given by the head through the provider; null until the head has laid it out.</summary>
        public Rect? PeriapsisScreenRect { get; set; }

        /// <summary>A press: off to on runs onTrue, on to off runs onFalse.</summary>
        public void Press()
        {
            if (IsOn)
                SetFalse(true);
            else
                SetTrue(true);
            onLeftClick?.Invoke();
        }

        /// <summary>Plan 1620: the pointer entered (onHover) or left (onHoverOut) the button.</summary>
        public void Hover(bool over)
        {
            IsHovering = over;
            if (over)
                OnHover?.Invoke();
            else
                OnHoverOut?.Invoke();
        }

        /// <summary>Plan 1620: the button went away with its toolbar (a scene change): onDisable runs [P].</summary>
        internal void RemovedWithToolbar() => OnDisable?.Invoke();

        /// <summary>Plan 1646: a mod greys its button out (the toolbar wrapper, the readout mods); <paramref name="makeCall"/> runs onDisable [P].</summary>
        public void Disable(bool makeCall = true)
        {
            IsEnabled = false;
            if (makeCall)
                OnDisable?.Invoke();
        }

        /// <summary>Plan 1646: the button is usable again; <paramref name="makeCall"/> runs onEnable [P].</summary>
        public void Enable(bool makeCall = true)
        {
            IsEnabled = true;
            if (makeCall)
                OnEnable?.Invoke();
        }

        /// <summary>Plan 1646: false while a mod has greyed the button out (the head still lists it [H]).</summary>
        public bool IsEnabled { get; private set; } = true;

        /// <summary>Plan 1646: true while the pointer is over the button (set by <see cref="Hover"/>).</summary>
        public bool IsHovering { get; private set; }

        /// <summary>Plan 1646: click callbacks the toolbar wrapper sets; a press runs onLeftClick after the toggle [P]; nothing raises a right click here [H].</summary>
        public Callback onLeftClick;

        /// <summary>Plan 1652 (not a loader literal): kept from the scene before and not yet added again by its mod.</summary>
        internal bool PeriapsisKept { get; set; }

        /// <summary>Plan 2053 (not a loader literal): a press ran onTrue, the mod left the button off, and its window is open: the rail shows the button on
        /// until a press closes that window (the host's toggle; the mod's state is unchanged). Cleared by a press that closes it and by the mod's SetTrue.</summary>
        public bool PeriapsisOpenedByPress { get; set; }

        public Callback onRightClick;
    }

    /// <summary>The toolbar.</summary>
    public partial class ApplicationLauncher : MonoBehaviour
    {
        /// <summary>The scenes a button shows in (flags [H]: only "never" and "all" are defined; a mod's compiled constant passes through as its number and is not read).</summary>
        [System.Flags]
        public enum AppScenes
        {
            NEVER = 0,
            ALWAYS = 1023,
        }

        private static ApplicationLauncher _instance = new ApplicationLauncher();

        /// <summary>Plan 1627 (host side, not a loader literal): the toolbar in every scene, the menu included.</summary>
        public static ApplicationLauncher PeriapsisCurrent => _instance;

        /// <summary>
        /// The toolbar. Plan 1627: null in the main menu, which has no toolbar (SCANsat's resource loader waits for it, so its settings and palettes,
        /// loaded by its menu addon, come first) [P: the original's menu has no toolbar].
        /// </summary>
        public static ApplicationLauncher Instance => HighLogic.LoadedScene == GameScenes.MAINMENU ? null : _instance;

        /// <summary>True once the host made the toolbar (plan 1619). Static (a mod loads it with a static field load; an instance field gave an invalid program).</summary>
        public static bool Ready;

        /// <summary>
        /// A template button (SCANsat reads it; never used to draw). Plan 1627: a real object with the toggle and an <c>Image</c> (SCANsat copies the
        /// prefab's state sprites and background sprite into its own buttons; all null here, as no stock sprite is loaded [H]).
        /// </summary>
        public ApplicationLauncherButton listItemPrefab = MakePrefab();

        private static ApplicationLauncherButton MakePrefab()
        {
            var go = new GameObject("AppLauncherButtonPrefab");
            go.AddComponent<UnityEngine.UI.Image>();
            var button = go.AddComponent<ApplicationLauncherButton>();
            button.toggleButton = go.AddComponent<KSP.UI.UIRadioButton>();
            return button;
        }

        private readonly List<ApplicationLauncherButton> _buttons = new List<ApplicationLauncherButton>();

        /// <summary>The mods' buttons, in the order they were added.</summary>
        public IReadOnlyList<ApplicationLauncherButton> Buttons => _buttons;

        public ApplicationLauncherButton AddModApplication(Callback onTrue, Callback onFalse, Callback onHover, Callback onHoverOut, Callback onEnable,
            Callback onDisable, AppScenes visibleInScenes, Texture texture)
        {
            Debug.Log($"[toolbar] AddModApplication owner={onTrue?.Target?.GetType().FullName ?? onTrue?.Method.DeclaringType?.FullName} scenes={(int)visibleInScenes} texture='{texture?.name}' {texture?.width}x{texture?.height}");
            // Plan 2024: a destroyed mod object adds nothing to the toolbar. Its scene has ended, and its button would outlive it: its OnDisable (which
            // unsubscribes it from the ready event) can stop before it does, so the ready event still reaches it. It gets a button of its own, not listed.
            if (onTrue?.Target is UnityEngine.Object { PeriapsisDestroyed: true })
                return new ApplicationLauncherButton { OnTrue = onTrue, OnFalse = onFalse, OnHover = onHover, OnHoverOut = onHoverOut, OnEnable = onEnable, OnDisable = onDisable, Scenes = visibleInScenes };
            // Plan 1652: a mod that adds again the button it kept across the scene change gets the kept one back (one button, as in the original).
            // Plan 2024: and so does a mod that adds a button whose callback is already on the toolbar: a mod's button is held once, whatever its
            // addon did before (a second addon instance for the same callback must not add a second button).
            for (var i = 0; i < _buttons.Count; i++)
                if (onTrue is not null && Equals(_buttons[i].OnTrue, onTrue))
                {
                    _buttons[i].PeriapsisKept = false;
                    _buttons[i].SetTexture(texture);
                    return _buttons[i];
                }
            var button = new ApplicationLauncherButton
            {
                OnTrue = onTrue,
                OnFalse = onFalse,
                OnHover = onHover,
                OnHoverOut = onHoverOut,
                OnEnable = onEnable,
                OnDisable = onDisable,
                Scenes = visibleInScenes,
            };
            button.SetTexture(texture);
            _buttons.Add(button);
            onEnable?.Invoke();
            return button;
        }

        public void RemoveModApplication(ApplicationLauncherButton button) => _buttons.Remove(button);

        /// <summary>Only one of these is on at a time (SCANsat): accepted, not enforced [H].</summary>
        public void EnableMutuallyExclusive(ApplicationLauncherButton button)
        {
        }

        /// <summary>Plan 1646: the toolbar wrapper takes a button out of the exclusive set again: accepted, not enforced [H].</summary>
        public void DisableMutuallyExclusive(ApplicationLauncherButton button)
        {
        }

        /// <summary>Makes a fresh, not-ready toolbar (a new host world).</summary>
        public static void ResetForHost()
        {
            _instance = new ApplicationLauncher();
            Ready = false;
            // A world's addons subscribe afresh; handlers of an earlier world's addons would add their buttons to this toolbar.
            GameEvents.onGUIApplicationLauncherReady = new EventVoid("onGUIApplicationLauncherReady");
            GameEvents.onGUIApplicationLauncherDestroyed = new EventVoid("onGUIApplicationLauncherDestroyed");
        }

        /// <summary>
        /// Plan 1620: the host leaves a scene: the toolbar is torn down (unreadifying and destroyed fire, every button's onDisable runs [P]) and a fresh,
        /// not-ready toolbar takes its place; subscribers are kept (a mod that stays across scenes adds its button again on the next ready event).
        /// </summary>
        public static void EndScene(GameScenes next)
        {
            if (Ready)
            {
                GameEvents.onGUIApplicationLauncherUnreadifying.Fire(next);
                GameEvents.onGUIApplicationLauncherDestroyed.Fire();
            }
            var kept = new ApplicationLauncher();
            foreach (var b in _instance._buttons.ToArray())
            {
                // Plan 1652: a button whose callbacks outlive the scene (static, or on an object kept across scenes) stays, as the original's toolbar keeps
                // its buttons [P: its public modding reference; the aerodynamics mod adds its one button for space centre, flight and both editors (flags 27)
                // once and never again, so with every button torn down it had none after the first scene, C: measured]. Plan 2289: it stays in every scene,
                // not only the ones its flags show it in: the stock toolbar shows a button in its scenes and keeps it otherwise, and a mod that adds its
                // button once (FAR, from a once addon that removes its ready handler after the first add) never adds it again. The head lists the buttons
                // of the current scene only (ToolbarButtons). Others go as before (plan 1642: the autopilot adds a new one when its kept reference is gone).
                // Plan 2360: a button with no callbacks (added through AddApplication, read through its toggle) has no object to go with; it stays too
                // (the life-support mod adds its button once, from a static launcher, and never again).
                if (OutlivesScene(b.OnTrue) || (b.OnTrue is null && b.PeriapsisAddedBy is not null))
                {
                    b.PeriapsisKept = true;
                    if (!ShownIn(b.Scenes, next))
                        b.SetFalse(false); // hidden in this scene: its press state does not carry into the scenes that show it
                    kept._buttons.Add(b);
                    continue;
                }
                b.RemovedWithToolbar();
                // Plan 1642: the button is destroyed with its toolbar, so a mod's null test on the button it kept reads true and it adds a new one in
                // the next scene [P: the original's buttons are scene objects]. The autopilot kept its editor button and never made a flight one.
                UnityEngine.Object.DestroyImmediate(b);
            }
            _instance = kept;
            Ready = false;
        }

        /// <summary>
        /// Plan 1652: the scene flags of a button (space centre 1, flight 2, map 4, editors 8 and 16, tracking station 32 [P: the public modding reference;
        /// the aerodynamics mod's 27 = space centre, flight and both editors agrees]). A scene with no flag here (the menu) shows none.
        /// </summary>
        private static bool ShownIn(AppScenes scenes, GameScenes next)
        {
            var s = (int)scenes;
            return next switch
            {
                GameScenes.SPACECENTER => (s & 1) != 0,
                GameScenes.FLIGHT => (s & 2) != 0,
                GameScenes.EDITOR => (s & (8 | 16)) != 0,
                GameScenes.TRACKSTATION => (s & 32) != 0,
                _ => false,
            };
        }

        /// <summary>
        /// Plan 1652: a callback outlives the scene when it is static or on an object kept across scenes. Plan 2289: a behaviour of a kept game object
        /// (a once addon's object is kept with DontDestroyOnLoad, which marks the object, not the behaviour) counts as kept.
        /// </summary>
        private static bool OutlivesScene(Callback cb) =>
            cb is not null && (cb.Target is null
                || cb.Target is UnityEngine.Object { PeriapsisKeptAcrossScenes: true }
                || cb.Target is UnityEngine.Component { gameObject: { PeriapsisKeptAcrossScenes: true } });

        /// <summary>Plan 2289: whether a button with these scene flags is shown in <paramref name="next"/> (the head lists only those).</summary>
        public static bool ShownInScene(AppScenes scenes, GameScenes next) => ShownIn(scenes, next);

        /// <summary>The host: the toolbar is up. Sets <see cref="Ready"/> and fires the ready event once [H: after the scene's addons started].</summary>
        public static void MakeReady()
        {
            if (Ready)
                return;
            Ready = true;
            GameEvents.onGUIApplicationLauncherReady.Fire();
        }
    }
}
