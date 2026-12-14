// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using UnityEngine.Events;
using UnityEngine.EventSystems;

// Plan 1621 (ADR-020): the canvas UI controls corpus DLLs bind to in UnityEngine.UI (modsigs over the 7 DLLs that reference the assembly: Dynamic
// Battery Storage, SystemHeat, SCANsat, SCANsat.Unity, B9PartSwitch, ContractConfigurator, ModuleManager). Fields stay fields where the DLLs bind fields
// (Toggle.graphic, Toggle.onValueChanged) and properties stay properties. Behaviour from the engine vendor's public script reference; nothing is drawn
// here: CanvasUiRecorder turns an active canvas into a window of the GUI model. Enum values are the script reference's order [P].
namespace UnityEngine.UI
{
    public enum CanvasUpdate
    {
        Prelayout = 0,
        Layout = 1,
        PostLayout = 2,
        PreRender = 3,
        LatePreRender = 4,
        MaxUpdateValue = 5,
    }

    public interface ICanvasElement
    {
        Transform transform { get; }

        void Rebuild(CanvasUpdate executing);

        void LayoutComplete();

        void GraphicUpdateComplete();

        bool IsDestroyed();
    }

    /// <summary>Something drawn on a canvas.</summary>
    public abstract partial class Graphic : UIBehaviour
    {
        public virtual Color color { get; set; } = Color.white;

        public bool raycastTarget { get; set; } = true;

        public RectTransform rectTransform => transform as RectTransform ?? gameObject?.AddComponent<RectTransform>();
    }

    public abstract class MaskableGraphic : Graphic
    {
        public bool maskable { get; set; } = true;
    }

    public partial class Text : MaskableGraphic
    {
        public string text { get; set; } = "";

        public Font font { get; set; }

        public int fontSize { get; set; } = 14;

        public FontStyle fontStyle { get; set; }

        public TextAnchor alignment { get; set; }

        public float lineSpacing { get; set; } = 1f;

        public bool supportRichText { get; set; } = true;

        public bool resizeTextForBestFit { get; set; }
    }

    public class Image : MaskableGraphic
    {
        public enum Type
        {
            Simple = 0,
            Sliced = 1,
            Tiled = 2,
            Filled = 3,
        }

        public Sprite sprite { get; set; }

        public Type type { get; set; }

        /// <summary>Whether a sliced image fills its middle (kept, not drawn).</summary>
        public bool fillCenter { get; set; } = true;

        public float fillAmount { get; set; } = 1f;

        public bool preserveAspect { get; set; }
    }

    public class RawImage : MaskableGraphic
    {
        public Texture texture { get; set; }

        public Rect uvRect { get; set; } = new Rect(0f, 0f, 1f, 1f);
    }

    public struct Navigation
    {
        public enum Mode
        {
            None = 0,
            Horizontal = 1,
            Vertical = 2,
            Automatic = 3,
            Explicit = 4,
        }

        public Mode mode { get; set; }

        public static Navigation defaultNavigation => new Navigation { mode = Mode.Automatic };
    }

    public struct SpriteState
    {
        public Sprite highlightedSprite { get; set; }

        public Sprite pressedSprite { get; set; }

        public Sprite selectedSprite { get; set; }

        public Sprite disabledSprite { get; set; }
    }

    /// <summary>A control the player can work.</summary>
    public class Selectable : UIBehaviour, IPointerDownHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public enum Transition
        {
            None = 0,
            ColorTint = 1,
            SpriteSwap = 2,
            Animation = 3,
        }

        private Graphic _target;

        public bool interactable { get; set; } = true;

        /// <summary>The control's tint colours (kept, not drawn).</summary>
        public ColorBlock colors { get; set; } = ColorBlock.defaultColorBlock;

        public Navigation navigation { get; set; } = Navigation.defaultNavigation;

        public SpriteState spriteState { get; set; }

        public Transition transition { get; set; } = Transition.ColorTint;

        public Graphic targetGraphic
        {
            get => _target ??= GetComponent<Graphic>();
            set => _target = value;
        }

        public Image image
        {
            get => targetGraphic as Image;
            set => targetGraphic = value;
        }

        public bool IsInteractable() => interactable && isActiveAndEnabled;

        public virtual void OnPointerDown(PointerEventData eventData)
        {
        }

        public virtual void OnPointerEnter(PointerEventData eventData)
        {
        }

        public virtual void OnPointerExit(PointerEventData eventData)
        {
        }
    }

    public class Button : Selectable, IPointerClickHandler
    {
        public class ButtonClickedEvent : UnityEvent
        {
        }

        public ButtonClickedEvent onClick { get; set; } = new ButtonClickedEvent();

        public virtual void OnPointerClick(PointerEventData eventData)
        {
            if (IsInteractable())
                onClick.Invoke();
        }
    }

    public class Toggle : Selectable, IPointerClickHandler
    {
        public class ToggleEvent : UnityEvent<bool>
        {
        }

        private bool _isOn;
        private ToggleGroup _group;

        /// <summary>How the check mark appears (kept, not animated).</summary>
        public enum ToggleTransition
        {
            None = 0,
            Fade = 1,
        }

        public ToggleTransition toggleTransition = ToggleTransition.Fade;

        public Graphic graphic;
        public ToggleEvent onValueChanged = new ToggleEvent();

        public ToggleGroup group
        {
            get => _group;
            set
            {
                _group = value;
                value?.RegisterToggle(this);
            }
        }

        public bool isOn
        {
            get => _isOn;
            set => Set(value, true);
        }

        public void SetIsOnWithoutNotify(bool value) => Set(value, false);

        private void Set(bool value, bool notify)
        {
            if (_isOn == value)
                return;
            _isOn = value;
            // Plan 1629: the group turns the others off only while this toggle and the group are active [P: the UI package's Toggle.Set]. SCANsat's colour
            // page, inactive, sets its toggles while it is built; every set turned the others off and their listeners ran before their objects had woken.
            if (value && _group != null && isActiveAndEnabled && _group.isActiveAndEnabled)
                _group.NotifyOn(this);
            if (notify)
                onValueChanged.Invoke(value);
        }

        public virtual void OnPointerClick(PointerEventData eventData)
        {
            if (IsInteractable())
                isOn = !isOn;
        }
    }

    public class ToggleGroup : UIBehaviour
    {
        private readonly List<Toggle> _toggles = new List<Toggle>();

        public bool allowSwitchOff { get; set; }

        public void RegisterToggle(Toggle toggle)
        {
            if (toggle != null && !_toggles.Contains(toggle))
                _toggles.Add(toggle);
        }

        public void UnregisterToggle(Toggle toggle) => _toggles.Remove(toggle);

        internal void NotifyOn(Toggle on)
        {
            foreach (var t in _toggles)
                if (t != on && t.isOn)
                    t.isOn = false;
        }

        public void SetAllTogglesOff(bool sendCallback)
        {
            foreach (var t in _toggles)
                if (sendCallback)
                    t.isOn = false;
                else
                    t.SetIsOnWithoutNotify(false);
        }
    }

    public class Slider : Selectable
    {
        public enum Direction
        {
            LeftToRight = 0,
            RightToLeft = 1,
            BottomToTop = 2,
            TopToBottom = 3,
        }

        public class SliderEvent : UnityEvent<float>
        {
        }

        private float _value;

        public float minValue { get; set; }

        public float maxValue { get; set; } = 1f;

        public bool wholeNumbers { get; set; }

        public Direction direction { get; set; }

        public SliderEvent onValueChanged { get; set; } = new SliderEvent();

        public float value
        {
            get => _value;
            set => Set(value, true);
        }

        public float normalizedValue
        {
            get => Mathf.Approximately(minValue, maxValue) ? 0f : Mathf.Clamp01((value - minValue) / (maxValue - minValue));
            set => this.value = Mathf.Lerp(minValue, maxValue, value);
        }

        public void SetValueWithoutNotify(float input) => Set(input, false);

        private void Set(float input, bool notify)
        {
            var v = Mathf.Clamp(input, Mathf.Min(minValue, maxValue), Mathf.Max(minValue, maxValue));
            if (wholeNumbers)
                v = Mathf.Round(v);
            if (Mathf.Approximately(v, _value))
                return;
            _value = v;
            if (notify)
                onValueChanged.Invoke(v);
        }
    }

    public class Scrollbar : Selectable
    {
        public float value { get; set; }

        public float size { get; set; } = 0.2f;

        public RectTransform handleRect { get; set; }

        /// <summary>Plan 1641 (texture-loader mod): which way the handle grows.</summary>
        public enum Direction
        {
            LeftToRight = 0,
            RightToLeft = 1,
            BottomToTop = 2,
            TopToBottom = 3,
        }

        public Direction direction { get; set; }
    }

    public class ScrollRect : UIBehaviour, IScrollHandler
    {
        /// <summary>Scrolling feel (kept, not used by the layout).</summary>
        public float decelerationRate { get; set; } = 0.135f;

        public float elasticity { get; set; } = 0.1f;

        public bool inertia { get; set; } = true;

        /// <summary>Plan 1641: how the content moves past its edges (kept, not used by the layout).</summary>
        public enum MovementType
        {
            Unrestricted = 0,
            Elastic = 1,
            Clamped = 2,
        }

        /// <summary>Plan 1641: when a scroll bar shows (kept, not used by the layout).</summary>
        public enum ScrollbarVisibility
        {
            Permanent = 0,
            AutoHide = 1,
            AutoHideAndExpandViewport = 2,
        }

        public MovementType movementType { get; set; } = MovementType.Elastic;

        public Scrollbar horizontalScrollbar { get; set; }

        public ScrollbarVisibility verticalScrollbarVisibility { get; set; }

        public ScrollbarVisibility horizontalScrollbarVisibility { get; set; }

        public float verticalScrollbarSpacing { get; set; }

        public float horizontalScrollbarSpacing { get; set; }

        public RectTransform content { get; set; }

        public RectTransform viewport { get; set; }

        public bool horizontal { get; set; } = true;

        public bool vertical { get; set; } = true;

        public float scrollSensitivity { get; set; } = 1f;

        public float horizontalNormalizedPosition { get; set; }

        public float verticalNormalizedPosition { get; set; } = 1f;

        public Scrollbar verticalScrollbar { get; set; }

        public virtual void OnScroll(PointerEventData data)
        {
        }
    }

    public class InputField : Selectable
    {
        public enum ContentType
        {
            Standard = 0,
            Autocorrected = 1,
            IntegerNumber = 2,
            DecimalNumber = 3,
            Alphanumeric = 4,
            Name = 5,
            EmailAddress = 6,
            Password = 7,
            Pin = 8,
            Custom = 9,
        }

        public enum CharacterValidation
        {
            None = 0,
            Integer = 1,
            Decimal = 2,
            Alphanumeric = 3,
            Name = 4,
            EmailAddress = 5,
        }

        public class OnChangeEvent : UnityEvent<string>
        {
        }

        public class SubmitEvent : UnityEvent<string>
        {
        }

        private string _text = "";

        public ContentType contentType { get; set; }

        public CharacterValidation characterValidation { get; set; }

        public int characterLimit { get; set; }

        public int caretWidth { get; set; } = 1;

        public float caretBlinkRate { get; set; } = 0.85f;

        public Color selectionColor { get; set; } = new Color(0.66f, 0.81f, 1f, 0.75f);

        public bool isFocused { get; internal set; }

        public bool readOnly { get; set; }

        public Text textComponent { get; set; }

        public OnChangeEvent onValueChanged { get; set; } = new OnChangeEvent();

        public SubmitEvent onEndEdit { get; set; } = new SubmitEvent();

        public string text
        {
            get => _text;
            set => Set(value, true);
        }

        public void SetTextWithoutNotify(string input) => Set(input, false);

        private void Set(string input, bool notify)
        {
            input ??= "";
            if (characterLimit > 0 && input.Length > characterLimit)
                input = input.Substring(0, characterLimit);
            if (input == _text)
                return;
            _text = input;
            if (textComponent != null)
                textComponent.text = input;
            if (notify)
                onValueChanged.Invoke(input);
        }
    }

    public class Dropdown : Selectable
    {
        public class OptionData
        {
            public OptionData()
            {
            }

            public OptionData(string text) => this.text = text;

            public string text { get; set; }

            public Sprite image { get; set; }
        }

        public class DropdownEvent : UnityEvent<int>
        {
        }

        private int _value;

        public List<OptionData> options { get; set; } = new List<OptionData>();

        public DropdownEvent onValueChanged { get; set; } = new DropdownEvent();

        public int value
        {
            get => _value;
            set => Set(value, true);
        }

        public void SetValueWithoutNotify(int input) => Set(input, false);

        private void Set(int input, bool notify)
        {
            input = Mathf.Clamp(input, 0, Mathf.Max(0, options.Count - 1));
            if (input == _value)
                return;
            _value = input;
            if (notify)
                onValueChanged.Invoke(input);
        }

        public void AddOptions(List<string> options)
        {
            foreach (var o in options)
                this.options.Add(new OptionData(o));
        }

        public void ClearOptions()
        {
            options.Clear();
            _value = 0;
        }

        public void RefreshShownValue()
        {
        }
    }

    public class LayoutElement : UIBehaviour
    {
        public float minWidth { get; set; } = -1f;

        public float minHeight { get; set; } = -1f;

        public float preferredWidth { get; set; } = -1f;

        public float preferredHeight { get; set; } = -1f;

        public float flexibleWidth { get; set; } = -1f;

        public float flexibleHeight { get; set; } = -1f;

        public bool ignoreLayout { get; set; }
    }

    public abstract class LayoutGroup : UIBehaviour
    {
        public RectOffset padding { get; set; } = new RectOffset();

        public TextAnchor childAlignment { get; set; }
    }

    public abstract class HorizontalOrVerticalLayoutGroup : LayoutGroup
    {
        public float spacing { get; set; }

        public bool childForceExpandWidth { get; set; } = true;

        public bool childForceExpandHeight { get; set; } = true;

        // Plan 2042: the engine's defaults are on (a group sizes its children unless the prefab says otherwise).
        public bool childControlWidth { get; set; } = true;

        public bool childControlHeight { get; set; } = true;
    }

    public class VerticalLayoutGroup : HorizontalOrVerticalLayoutGroup
    {
    }

    public class HorizontalLayoutGroup : HorizontalOrVerticalLayoutGroup
    {
    }

    public class ContentSizeFitter : UIBehaviour
    {
        public enum FitMode
        {
            Unconstrained = 0,
            MinSize = 1,
            PreferredSize = 2,
        }

        public FitMode horizontalFit { get; set; }

        public FitMode verticalFit { get; set; }
    }

    public static class LayoutRebuilder
    {
        public static void ForceRebuildLayoutImmediate(RectTransform layoutRoot)
        {
        }

        public static void MarkLayoutForRebuild(RectTransform rect)
        {
        }
    }

    public class RectMask2D : UIBehaviour
    {
        public RectTransform rectTransform => transform as RectTransform;
    }

    /// <summary>Plan 1624: a mask by the object's graphic (the recorder clips to the object's rectangle [P: its graphic's shape is not read]).</summary>
    public class Mask : UIBehaviour
    {
        public bool showMaskGraphic { get; set; } = true;

        public RectTransform rectTransform => transform as RectTransform;
    }
}
