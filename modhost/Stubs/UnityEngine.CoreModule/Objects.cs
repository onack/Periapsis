// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections;
using System.Collections.Generic;
using Periapsis.ModHost.Native.Engine;

// Plan 1610 (ADR-020): the engine object model a compiled mod binds to. Every public name here is a loader literal (a mod DLL's type or
// member reference; docs/analysis-tools/modsigs). Behaviour follows the engine vendor's public script reference (objects, components,
// MonoBehaviour messages, coroutines); what it does not state is marked [H] at the point it is decided.
namespace UnityEngine
{
    /// <summary>Plan 1625: object flags (script reference values).</summary>
    [Flags]
    public enum HideFlags
    {
        None = 0,
        HideInHierarchy = 1,
        HideInInspector = 2,
        DontSaveInEditor = 4,
        NotEditable = 8,
        DontSaveInBuild = 16,
        DontUnloadUnusedAsset = 32,
        DontSave = 52,
        HideAndDontSave = 61,
    }

    /// <summary>Plan 1937: whether a message sent with <c>SendMessage</c> needs a receiver (script reference values).</summary>
    public enum SendMessageOptions
    {
        RequireReceiver = 0,
        DontRequireReceiver = 1,
    }

    /// <summary>Base of every engine object. A destroyed object compares equal to null (script reference: Object.operator ==).</summary>
    public partial class Object
    {
        private string _name = "";
        internal bool Destroyed;

        /// <summary>Plan 2024: the object was destroyed (its scene ended); a toolbar takes no button from a destroyed mod object.</summary>
        public bool PeriapsisDestroyed => Destroyed;
        // Plan 1701: the native handle the engine keeps for an object (KSPCommunityFixes reads it through reflection); no native object here.
        internal System.IntPtr m_CachedPtr;

        /// <summary>The object's name. Plan 1615: a component's name is its game object's (script reference), so a transform found by name is the object's.</summary>
        public virtual string name
        {
            get => _name;
            set => _name = value ?? "";
        }

        public static bool operator ==(Object x, Object y)
        {
            var xNull = x is null || x.Destroyed;
            var yNull = y is null || y.Destroyed;
            if (xNull || yNull)
                return xNull && yNull;
            return ReferenceEquals(x, y);
        }

        public static bool operator !=(Object x, Object y) => !(x == y);

        public static implicit operator bool(Object exists) => !(exists is null) && !exists.Destroyed;

        public override bool Equals(object other) => other is Object o ? this == o : other is null && Destroyed;

        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

        // Plan 1870: the engine's ToString reads the object's name (virtual: a component's is its game object's), not the field. A part
        // read the field and printed " (Part)" for every part, which MechJeb's fuel-flow simulation looks up by (KeyNotFoundException).
        public override string ToString() => name + " (" + GetType().Name + ")";

        public int GetInstanceID() => GetHashCode();

        /// <summary>Plan 1625: kept as set (3 corpus DLLs); the layer does not hide or save objects by it.</summary>
        public HideFlags hideFlags { get; set; }

        /// <summary>Destroys at the end of the current tick (script reference: "Actual object destruction is always delayed until after the current Update loop").</summary>
        public static void Destroy(Object obj) => EngineRuntime.Current.QueueDestroy(obj, 0f);

        public static void Destroy(Object obj, float t) => EngineRuntime.Current.QueueDestroy(obj, t);

        public static void DestroyImmediate(Object obj) => EngineRuntime.Current.DestroyNow(obj);

        /// <summary>Plan 1620: records the wish; the host keeps such an object when it changes scene (<see cref="PeriapsisKeptAcrossScenes"/>).</summary>
        public static void DontDestroyOnLoad(Object target)
        {
            if (target is null)
                return;
            target.PeriapsisKeptAcrossScenes = true;
            if (target is Component c && c.gameObject is { } go)
                go.PeriapsisKeptAcrossScenes = true;
        }

        /// <summary>Plan 1620 (not a loader literal): set by <see cref="DontDestroyOnLoad"/>.</summary>
        public bool PeriapsisKeptAcrossScenes { get; private set; }
    }

    /// <summary>A component attached to a <see cref="GameObject"/>.</summary>
    public partial class Component : Object
    {
        internal GameObject Owner;

        public GameObject gameObject => Owner;

        public override string name
        {
            get => Owner != null ? Owner.name : base.name;
            set
            {
                if (Owner != null)
                    Owner.name = value;
                else
                    base.name = value;
            }
        }

        public Transform transform => Owner?.transform;

        public string tag
        {
            get => Owner?.tag ?? "Untagged";
            set { if (Owner != null) Owner.tag = value; }
        }

        public T GetComponent<T>() => Owner == null ? default : Owner.GetComponent<T>();

        public Component GetComponent(Type type) => Owner?.GetComponent(type);

        /// <summary>Plan 1634 (RasterPropMonitor): a component by its type's name.</summary>
        public Component GetComponent(string type) => Owner?.GetComponent(type);

        public T[] GetComponents<T>() => Owner == null ? Array.Empty<T>() : Owner.GetComponents<T>();

        /// <summary>Plan 2367: every component of this object of that type (the object's list; RealFuels' engine glow reads it through the component).</summary>
        public Component[] GetComponents(Type type) => Owner == null ? Array.Empty<Component>() : Owner.GetComponents(type);

        /// <summary>
        /// Plan 1633: calls the method of that name on every behaviour of this object (script reference: SendMessage) (B9PartSwitch). A method with no
        /// parameters is called; one that takes parameters is skipped [P]. An exception is logged by the engine's guard.
        /// </summary>
        public void SendMessage(string methodName)
        {
            if (Owner == null || string.IsNullOrEmpty(methodName))
                return;
            using var culture = EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the behaviours (a guard each would change the culture twice)
            foreach (var b in Owner.GetComponents<MonoBehaviour>())
            {
                var m = b?.GetType().GetMethod(methodName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                if (m != null)
                    EngineRuntime.Current.Guard(() => m.Invoke(b, null));
            }
        }

        /// <summary>Plan 2332 (E1): the no-argument form with an options flag (the fuel mod's configuration change sends it): the same call as <see cref="SendMessage(string)"/>.</summary>
        public void SendMessage(string methodName, SendMessageOptions options) => SendMessage(methodName);

        /// <summary>
        /// Plan 1937: calls the method of that name with one argument on every behaviour of this object whose method takes that argument's type (KIS's
        /// <c>OnKISAction</c>, sent by <c>KIS_Shared.SendKISMessage</c>). A behaviour with no such method is skipped. <paramref name="options"/>
        /// <see cref="SendMessageOptions.RequireReceiver"/> with no receiver at all is an error in the log, as the engine's is [H].
        /// </summary>
        /// <summary>Plan 2332 (E2): the one-argument form without options (RealChute sends it): the engine's default needs a receiver.</summary>
        public void SendMessage(string methodName, object value) => SendMessage(methodName, value, SendMessageOptions.RequireReceiver);

        public void SendMessage(string methodName, object value, SendMessageOptions options)
        {
            if (Owner == null || string.IsNullOrEmpty(methodName))
                return;
            var receivers = 0;
            using var culture = EngineRuntime.EnterModCulturePass(); // Plan 1968: one pass for the behaviours
            foreach (var b in Owner.GetComponents<MonoBehaviour>())
            {
                if (b == null)
                    continue;
                foreach (var m in b.GetType().GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                {
                    if (m.Name != methodName || m.GetParameters() is not { Length: 1 } ps || (value != null && !ps[0].ParameterType.IsInstanceOfType(value)))
                        continue;
                    receivers++;
                    EngineRuntime.Current.Guard(() => m.Invoke(b, new[] { value }));
                }
            }
            if (receivers == 0 && options == SendMessageOptions.RequireReceiver)
                Debug.LogError($"SendMessage {methodName}: no receiver on {Owner.name}");
        }

        public T GetComponentInChildren<T>() => Owner == null ? default : Owner.GetComponentInChildren<T>();

        public T[] GetComponentsInChildren<T>() => Owner == null ? Array.Empty<T>() : Owner.GetComponentsInChildren<T>();

        public T[] GetComponentsInChildren<T>(bool includeInactive) => GetComponentsInChildren<T>();

        /// <summary>The overload that fills a list the caller owns (cleared first, then the children's components of the type).</summary>
        public void GetComponentsInChildren<T>(bool includeInactive, List<T> results)
        {
            if (results == null)
                return;
            results.Clear();
            results.AddRange(GetComponentsInChildren<T>(includeInactive));
        }

        /// <summary>Plan 2340: the list-filling overload without the inactive flag (the hangar extender).</summary>
        public void GetComponentsInChildren<T>(List<T> results) => GetComponentsInChildren(false, results);

        /// <summary>Plan 1628: by type (SCANsat).</summary>
        public Component[] GetComponentsInChildren(Type type, bool includeInactive) =>
            Array.FindAll(GetComponentsInChildren<Component>(), c => type != null && type.IsInstanceOfType(c));

        public Component[] GetComponentsInChildren(Type type) => GetComponentsInChildren(type, false);

        public T GetComponentInParent<T>() => Owner == null ? default : Owner.GetComponentInParent<T>();
    }

    /// <summary>A component that can be enabled and disabled.</summary>
    public class Behaviour : Component
    {
        private bool _enabled = true;

        public bool enabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        public bool isActiveAndEnabled => _enabled && Owner != null && Owner.activeInHierarchy;
    }

    /// <summary>
    /// A scripted behaviour. The runtime (<see cref="EngineRuntime"/>) sends the messages by name: <c>Awake</c> when the component is
    /// added, <c>Start</c> before its first <c>Update</c>, <c>FixedUpdate</c> per physics tick, <c>Update</c> per frame, <c>OnDestroy</c> on
    /// destruction. Coroutines resume after <c>Update</c> (script reference: "Order of execution for event functions").
    /// </summary>
    public class MonoBehaviour : Behaviour
    {
        /// <summary>Plan 1944 (host only): the frame messages this object's type has, kept on the object (<see cref="EngineRuntime"/> reads them in each loop of a tick).</summary>
        internal MessageCache.MessageFlags PeriapsisFlags;

        /// <summary>
        /// Plan 2092 (host only): the runtime that sent this object its <c>Start</c> (null before it, and after that runtime destroyed it). A copy of the
        /// object starts without it (<c>Object.Instantiate</c> clears it on the field copy).
        /// </summary>
        internal EngineRuntime PeriapsisStartedIn;

        /// <summary>
        /// Plan 2092 (host only): how many entries the runtimes' failure tables and muted-instance sets hold for this object (a message of it threw; a
        /// message of it is muted). Zero means no table holds one, so a send does not ask them. A copy starts at zero.
        /// </summary>
        internal int PeriapsisFailingEntries, PeriapsisMutedEntries;

        /// <summary>
        /// Plan 2279 (host only): the quit messages (<c>OnApplicationQuit</c>, <c>OnDisable</c>, <c>OnDestroy</c>) were sent to this object by
        /// the runtime's DisableAll. Set once; a second quit or a later destroy sends it nothing (Unity sends each once).
        /// </summary>
        internal bool PeriapsisQuitNotified;

        public bool useGUILayout { get; set; } = true;

        public Coroutine StartCoroutine(IEnumerator routine) => EngineRuntime.Current.StartCoroutine(this, routine, null);

        public Coroutine StartCoroutine(string methodName) => StartCoroutine(methodName, null);

        /// <summary>Starts the coroutine method <paramref name="methodName"/> of this object (one or no argument), so it can be stopped by name.</summary>
        public Coroutine StartCoroutine(string methodName, object value)
        {
            var routine = MessageCache.InvokeCoroutineMethod(this, methodName, value);
            return routine == null ? null : EngineRuntime.Current.StartCoroutine(this, routine, methodName);
        }

        public void StopCoroutine(string methodName) => EngineRuntime.Current.StopCoroutines(this, methodName, null);

        public void StopCoroutine(IEnumerator routine) => EngineRuntime.Current.StopCoroutines(this, null, routine);

        public void StopCoroutine(Coroutine routine)
        {
            if (routine != null)
                EngineRuntime.Current.StopCoroutines(this, null, routine.Routine);
        }

        public void StopAllCoroutines() => EngineRuntime.Current.StopCoroutines(this, null, null);

        public void Invoke(string methodName, float time) => EngineRuntime.Current.Schedule(this, methodName, time);

        public void CancelInvoke() => EngineRuntime.Current.CancelScheduled(this, null);

        public void CancelInvoke(string methodName) => EngineRuntime.Current.CancelScheduled(this, methodName);

        /// <summary>Plan 1628: calls the method after <paramref name="time"/> seconds, then every <paramref name="repeatRate"/> seconds until cancelled.</summary>
        public void InvokeRepeating(string methodName, float time, float repeatRate) => EngineRuntime.Current.ScheduleRepeating(this, methodName, time, repeatRate);

        public static void print(object message) => Debug.Log(message);
    }

    /// <summary>A scene object: a name, a transform and a list of components.</summary>
    public sealed partial class GameObject : Object
    {
        private readonly List<Component> _components = new List<Component>();

        /// <summary>
        /// Plan 1941: counts every change to what objects hold (an object made or dropped, a component added or detached). A cache of the objects that
        /// carry a component (the root canvases) is valid while this is unchanged.
        /// </summary>
        public static int ComponentVersion;
        private bool _active = true;

        /// <summary>
        /// Plan 1770: made by a mod's own code (<c>GameObject.CreatePrimitive</c>), not loaded with a part's model. The native provider reads the
        /// mesh objects it draws from these only: a part's own model is drawn by the head already, so a copy of it from here would be drawn twice.
        /// </summary>
        public bool PeriapsisModMade
        {
            get => _modMade;
            set
            {
                if (_modMade == value)
                    return;
                _modMade = value;
                ModMadeVersion++;
            }
        }

        private bool _modMade;

        /// <summary>Plan 2092: counts every change of an object's <see cref="PeriapsisModMade"/>; a kept answer that read the flag is valid while it is unchanged.</summary>
        public static int ModMadeVersion;

        public GameObject() : this("New Game Object")
        {
        }

        public GameObject(string name) : this(name, asset: false)
        {
        }

        /// <summary>Plan 1622: an asset object (a bundle prefab) is not in the scene: not found by name, never ticked, its behaviours never woken.</summary>
        internal GameObject(string name, bool asset)
        {
            this.name = name;
            var t = new Transform();
            t.Owner = this;
            _components.Add(t);
            ComponentVersion++;
            transform = t;
            PeriapsisIsAsset = asset;
            if (!asset)
                EngineRuntime.Current.Register(this);
        }

        /// <summary>Plan 1622 (not a loader literal): a bundle prefab, not a scene object.</summary>
        public bool PeriapsisIsAsset { get; }

        public GameObject(string name, params Type[] components) : this(name)
        {
            foreach (var type in components)
                AddComponent(type);
        }

        public Transform transform { get; private set; }

        public GameObject gameObject => this;

        public int layer { get; set; }

        public string tag { get; set; } = "Untagged";

        public bool activeSelf => _active;

        public bool activeInHierarchy
        {
            get
            {
                // Plan 2085: the answer is kept while no object was reparented and no object's own active state changed (both counters, and the answer,
                // in one 64-bit field so a read on another thread sees a whole stamp). The walk up the parents ran for every behaviour in each tick loop
                // and every renderer in each render read: thousands a tick with the 55 mods on.
                var stamp = ActiveStamp(Transform.ParentVersion, ActiveVersion);
                var kept = _activeKept;
                if ((kept & ~1L) == stamp)
                    return (kept & 1L) != 0;
                var value = WalkActive();
                _activeKept = stamp | (value ? 1L : 0L);
                return value;
            }
        }

        // Plan 2085: 0 is never a stamp (ActiveStamp sets bit 63), so a new object walks on its first read.
        private long _activeKept;

        private static long ActiveStamp(int parentVersion, int activeVersion) =>
            long.MinValue | ((long)(parentVersion & 0x3FFFFFFF) << 32) | ((long)(uint)activeVersion << 1 & 0xFFFFFFFEL);

        private bool WalkActive()
        {
            // Plan 1784: a walk longer than any real hierarchy is a parent cycle the cycle guards did not see (the walk never ends and the main thread spins).
            // The object is reported once, and treated as inactive so the frame goes on.
            var depth = 0;
            for (var t = transform; t != null; t = t.parent)
            {
                if (!t.gameObject._active)
                    return false;
                if (++depth > MaxHierarchyDepth)
                {
                    ReportDeepHierarchy(this);
                    return false;
                }
            }
            return true;
        }

        /// <summary>Plan 1784: the deepest hierarchy the parent walks follow before they name a cycle.</summary>
        public const int MaxHierarchyDepth = 512;

        private static bool _deepHierarchyReported;

        private static void ReportDeepHierarchy(GameObject go)
        {
            if (_deepHierarchyReported)
                return;
            _deepHierarchyReported = true;
            Debug.LogError("Hierarchy of " + go.name + " is deeper than " + MaxHierarchyDepth + " (a parent cycle): treated as inactive");
        }

        /// <summary>Plan 1622: activating an object wakes the behaviours under it that were added while it was inactive (script reference: Awake runs when an inactive object is activated).</summary>
        public void SetActive(bool value)
        {
            var was = _active;
            _active = value;
            if (was != value)
            {
                ActiveVersion++;
                ActiveStateChanged?.Invoke(this); // plan 1763: a host's tracker of the model objects a module turned off
            }
            if (value && !was && !PeriapsisIsAsset)
                EngineRuntime.Current.Activated(this);
        }

        /// <summary>
        /// Plan 2085: counts every change of any object's own active state. With <see cref="Transform.ParentVersion"/> unchanged too, an object's
        /// <see cref="activeInHierarchy"/> is what it was, so a reader may keep it.
        /// </summary>
        public static int ActiveVersion;

        /// <summary>Plan 1763: called when an object's own active state changes (set by the host; null when no host tracks it).</summary>
        public static Action<GameObject> ActiveStateChanged;

        internal IReadOnlyList<Component> Components => _components;

        public T AddComponent<T>() where T : Component => (T)AddComponent(typeof(T));

        /// <summary>Adds a component; a behaviour gets <c>Awake</c> at once (script reference: Awake "is called when the script instance is being loaded").</summary>
        public Component AddComponent(Type componentType)
        {
            // Plan 1621: adding a RectTransform replaces the object's Transform (script reference: a UI object's transform is its RectTransform).
            if (typeof(Transform).IsAssignableFrom(componentType))
                return ReplaceTransform(componentType);
            foreach (RequireComponent r in componentType.GetCustomAttributes(typeof(RequireComponent), true))
                foreach (var need in new[] { r.m_Type0, r.m_Type1 })
                    if (need != null && GetComponent(need) == null)
                        AddComponent(need);
            var c = (Component)Activator.CreateInstance(componentType, nonPublic: true);
            c.Owner = this;
            c.name = name;
            _components.Add(c);
            ComponentVersion++;
            if (!PeriapsisIsAsset)
                EngineRuntime.Current.Attached(c);
            return c;
        }

        internal void Detach(Component c)
        {
            _components.Remove(c);
            ComponentVersion++;
        }

        /// <summary>Plan 1621: takes a copied component (Instantiate); plan 1622: the caller wakes it once the whole copy is built (<see cref="EngineRuntime.Attached"/>).</summary>
        internal void AdoptClone(Component c)
        {
            _components.Add(c);
            ComponentVersion++;
        }

        private Transform ReplaceTransform(Type type)
        {
            if (type.IsInstanceOfType(transform))
                return transform;
            var old = transform;
            var t = (Transform)Activator.CreateInstance(type, nonPublic: true);
            t.Owner = this;
            t.localPosition = old.localPosition;
            t.localRotation = old.localRotation;
            t.localScale = old.localScale;
            var parent = old.parent;
            var children = new List<Transform>();
            foreach (Transform child in old)
                children.Add(child);
            old.SetParent(null);
            t.SetParent(parent);
            foreach (var child in children)
                child.SetParent(t);
            _components[_components.IndexOf(old)] = t;
            ComponentVersion++;
            transform = t;
            return t;
        }

        public T GetComponent<T>()
        {
            foreach (var c in _components)
                if (!c.Destroyed && c is T t)
                    return t;
            return default;
        }

        /// <summary>
        /// Plan 1851: the engine's search that reports whether a component is there (Kopernicus's <c>DestroyComponent</c> calls it before it destroys
        /// a camera's wireframe; a missing method threw MissingMethodException in ShadowMan's OnDestroy).
        /// </summary>
        public bool TryGetComponent<T>(out T component) where T : class
        {
            component = GetComponent<T>();
            return component != null;
        }

        public Component GetComponent(Type type)
        {
            foreach (var c in _components)
                if (!c.Destroyed && type.IsInstanceOfType(c))
                    return c;
            return null;
        }

        /// <summary>Plan 1634: a component whose type (or a base type) has that name.</summary>
        public Component GetComponent(string type)
        {
            foreach (var c in _components)
                if (!c.Destroyed)
                    for (var t = c.GetType(); t != null; t = t.BaseType)
                        if (t.Name == type)
                            return c;
            return null;
        }

        public T[] GetComponents<T>()
        {
            var list = new List<T>();
            foreach (var c in _components)
                if (!c.Destroyed && c is T t)
                    list.Add(t);
            return list.ToArray();
        }

        /// <summary>Plan 1895: every component of this object whose type is <paramref name="type"/> (a neutral null here broke Kopernicus's GameObjectWalk, which iterates the array).</summary>
        public Component[] GetComponents(Type type)
        {
            var list = new List<Component>();
            foreach (var c in _components)
                if (!c.Destroyed && type.IsInstanceOfType(c))
                    list.Add(c);
            return list.ToArray();
        }

        public T GetComponentInChildren<T>()
        {
            var all = GetComponentsInChildren<T>();
            return all.Length > 0 ? all[0] : default;
        }

        /// <summary>This object's components, then its children's, depth first.</summary>
        public T[] GetComponentsInChildren<T>()
        {
            var list = new List<T>();
            Collect(transform, list);
            return list.ToArray();
        }

        public T[] GetComponentsInChildren<T>(bool includeInactive) => GetComponentsInChildren<T>();

        /// <summary>Plan 1901: the non-generic overload (KIS's icon model reads its renderers by type): this object's and its children's components of the type.</summary>
        public Component[] GetComponentsInChildren(Type type) =>
            Array.FindAll(GetComponentsInChildren<Component>(), c => type != null && type.IsInstanceOfType(c));

        /// <summary>The overload that fills a list the caller owns (cleared first, then the children's components of the type).</summary>
        public void GetComponentsInChildren<T>(bool includeInactive, List<T> results)
        {
            if (results == null)
                return;
            results.Clear();
            results.AddRange(GetComponentsInChildren<T>(includeInactive));
        }

        private static void Collect<T>(Transform t, List<T> list)
        {
            foreach (var c in t.gameObject._components)
                if (!c.Destroyed && c is T x)
                    list.Add(x);
            for (var i = 0; i < t.childCount; i++)
                Collect(t.GetChild(i), list);
        }

        public T GetComponentInParent<T>()
        {
            for (var t = transform; t != null; t = t.parent)
            {
                var c = t.gameObject.GetComponent<T>();
                if (c != null)
                    return c;
            }
            return default;
        }

        public static GameObject Find(string name) => EngineRuntime.Current.FindObject(name);

        /// <summary>Plan 1630: a primitive's object (SmokeScreen). Plan 1765: it carries the primitive's shape (<see cref="PrimitiveMeshes"/>) [H: tessellation].</summary>
        public static GameObject CreatePrimitive(PrimitiveType type)
        {
            var go = new GameObject(type.ToString()) { PeriapsisModMade = true };
            // Plan 1762: a primitive carries the mesh parts Unity gives it, so a mod that sets its material (KAS's pipe) finds the renderer.
            go.AddComponent<MeshFilter>().sharedMesh = PrimitiveMeshes.Build(type);
            go.AddComponent<MeshRenderer>();
            return go;
        }
    }

    /// <summary>A position, rotation and scale in a parent/child hierarchy. Local values only; world values compose the parents.</summary>
    public partial class Transform : Component, IEnumerable
    {
        /// <summary>Plan 1761: the engine's change flag (set when the transform moves; TweakScale's model scaling sets it false after it applies a scale). Kept, not driven.</summary>
        public bool hasChanged { get; set; }

        /// <summary>Plan 1751 (Kerbal Attachment System): moves and turns the transform at once (world space).</summary>
        /// <summary>Plan 1762: whether this transform is <paramref name="parent"/> or below it in the hierarchy.</summary>
        public bool IsChildOf(Transform parent)
        {
            for (var t = this; t != null; t = t.parent)
                if (ReferenceEquals(t, parent))
                    return true;
            return false;
        }

        public void SetPositionAndRotation(Vector3 pos, Quaternion rot)
        {
            position = pos;
            rotation = rot;
        }

        private readonly List<Transform> _children = new List<Transform>();
        private Transform _parent;

        private Vector3 _localPosition;
        private Quaternion _localRotation = Quaternion.identity;
        private Vector3 _localScale = Vector3.one;

        /// <summary>
        /// Plan 1948: counts every change to this transform's own local values (position, rotation, scale) or its parent. A reader that caches what it
        /// computed from a chain of transforms compares these counts (<c>RenderObjects</c> skips a renderer whose chain did not change).
        /// </summary>
        public int Revision { get; private set; }

        /// <summary>Plan 1948: counts the changes to <see cref="localScale"/> alone (a read in a part's frame cancels the part's own position and turn, not its scale).</summary>
        public int ScaleRevision { get; private set; }

        public Vector3 localPosition
        {
            get => _localPosition;
            set { _localPosition = value; Revision++; }
        }

        public Quaternion localRotation
        {
            get => _localRotation;
            set { _localRotation = value; Revision++; }
        }

        public Vector3 localScale
        {
            get => _localScale;
            set { _localScale = value; Revision++; ScaleRevision++; }
        }

        /// <summary>Plan 1758: the scale in the world (the product of the local scales up the parents; no rotation is folded in [H]).</summary>
        public Vector3 lossyScale
        {
            get
            {
                var s = localScale;
                for (var p = _parent; p != null; p = p._parent)
                    s = Vector3.Scale(s, p.localScale);
                return s;
            }
        }

        public Vector3 localEulerAngles
        {
            get => localRotation.eulerAngles;
            set => localRotation = Quaternion.Euler(value);
        }

        /// <summary>
        /// Plan 2085: counts every reparent of any transform. With <see cref="GameObject.ComponentVersion"/> unchanged too, the component a walk up the
        /// parents finds (<c>GetComponentInParent</c>) is the one it found before, so a reader may keep it.
        /// </summary>
        public static int ParentVersion;

        public Transform parent
        {
            get => _parent;
            set => SetParent(value);
        }

        public void SetParent(Transform p)
        {
            // Plan 1659: a parent that is this transform or one of its descendants would make a cycle, and every walk up the hierarchy
            // (activeInHierarchy, root, a world position) then never ends: the aerodynamics mod's flight never finished a frame [C: the main thread stayed
            // in the first Start check after the mod's vessel module started]. The engine refuses such a parent with an error [P]; so does this.
            // Plan 1660: the aerodynamics mod's vessel module adds a component to its own object and parents that component's transform to the module's
            // transform, which is the same transform [C: the refused call's frames name FARVesselAero.OnStart and both ends are the vessel object; its
            // published source adds the component to its own object]. So plan 1659's "vessel under its own child" was a parent set to itself, not a
            // stand-in vessel placed differently; it is a no-op here, quietly [H: what the engine does for it]. A descendant still makes a cycle and is refused.
            if (ReferenceEquals(p, this))
                return;
            for (var t = p; t != null; t = t._parent)
                if (ReferenceEquals(t, this))
                {
                    // Plan 1660: the error names the would-be parent and the calling frames, so the mod's reason can be traced from its log.
                    Debug.LogError("Cannot set the parent of " + name + " to its own child or itself (a cycle): parent " + p.name + "\n" +
                        CallerFrames());
                    return;
                }
            SetParentKeeping(p, worldPositionStays: true);
        }

        /// <summary>
        /// Plan 1770: reparents, keeping the world position, rotation and scale when <paramref name="worldPositionStays"/> is set (the engine's
        /// default for <c>SetParent(p)</c> and the <c>parent</c> property). The local values were kept before, so an object placed in world space and
        /// then parented (KAS's cable renderer places its cylinder and renderer root, then parents them) landed in the wrong place: the cable's
        /// cylinder was centred on the port and ran past the winch.
        /// </summary>
        // Plan 1781: the cycle guard of SetParent(p) covers this overload too. A mod that parents with SetParent(p, false) to one of its own
        // descendants made a cycle the guard never saw, and the next Tick's activeInHierarchy walk never ended (the main thread stuck in
        // EngineRuntime.Tick -> Live, 100 % CPU, the flight frozen after the loading frames).
        public void SetParent(Transform p, bool worldPositionStays)
        {
            if (ReferenceEquals(p, this))
                return;
            for (var t = p; t != null; t = t._parent)
                if (ReferenceEquals(t, this))
                {
                    Debug.LogError("Cannot set the parent of " + name + " to its own child or itself (a cycle): parent " + p.name + "\n" + CallerFrames());
                    return;
                }
            SetParentKeeping(p, worldPositionStays);
        }

        private void SetParentKeeping(Transform p, bool worldPositionStays)
        {
            var worldPos = worldPositionStays ? position : default;
            var worldRot = worldPositionStays ? rotation : default;
            var worldScale = worldPositionStays ? lossyScale : default;
            var previousParent = _parent;
            _parent?._children.Remove(this);
            _parent = p;
            Revision++; // Plan 1948: a reparent changes the chain a read depends on
            if (!ReferenceEquals(previousParent, p))
                ParentVersion++; // plan 2085: a parent set to the one it already was changes no chain
            p?._children.Add(this);
            if (!worldPositionStays)
                return;
            if (p == null)
            {
                localPosition = worldPos;
                localRotation = worldRot;
                localScale = worldScale;
                return;
            }
            localPosition = p.InverseTransformPoint(worldPos);
            localRotation = Quaternion.Inverse(p.rotation) * worldRot;
            var ps = p.lossyScale;
            localScale = new Vector3(Div(worldScale.x, ps.x), Div(worldScale.y, ps.y), Div(worldScale.z, ps.z));
        }

        private static string CallerFrames()
        {
            var lines = new System.Diagnostics.StackTrace(2).ToString().Split('\n');
            return string.Join("\n", lines, 0, Math.Min(8, lines.Length));
        }

        public Transform root
        {
            get
            {
                var t = this;
                while (t._parent != null)
                    t = t._parent;
                return t;
            }
        }

        public int childCount => _children.Count;

        public Transform GetChild(int index) => _children[index];

        /// <summary>Plan 1627 (SCANsat.Unity): moves this to the end of its parent's children (drawn last, on top).</summary>
        public void SetAsLastSibling()
        {
            if (_parent is null)
                return;
            _parent._children.Remove(this);
            _parent._children.Add(this);
        }

        /// <summary>Plan 1635 (Contract Configurator): moves this to the front of its parent's children.</summary>
        public void SetAsFirstSibling() => SetSiblingIndex(0);

        /// <summary>Plan 1635 (Contract Configurator): moves this to a place among its parent's children (clamped).</summary>
        public void SetSiblingIndex(int index)
        {
            if (_parent is null)
                return;
            _parent._children.Remove(this);
            _parent._children.Insert(System.Math.Max(0, System.Math.Min(index, _parent._children.Count)), this);
        }

        public IEnumerator GetEnumerator() => _children.GetEnumerator();

        /// <summary>A child by name, or a path of names separated by '/'.</summary>
        public Transform Find(string n)
        {
            var t = this;
            foreach (var part in n.Split('/'))
            {
                Transform next = null;
                foreach (var c in t._children)
                    if (c.name == part || c.gameObject.name == part)
                    {
                        next = c;
                        break;
                    }
                if (next == null)
                    return null;
                t = next;
            }
            return t;
        }

        public Quaternion rotation
        {
            get => _parent == null ? localRotation : _parent.rotation * localRotation;
            set => localRotation = _parent == null ? value : Quaternion.Inverse(_parent.rotation) * value;
        }

        public Vector3 position
        {
            get => _parent == null ? localPosition : _parent.TransformPoint(localPosition);
            set => localPosition = _parent == null ? value : _parent.InverseTransformPoint(value);
        }

        public Vector3 forward
        {
            get => rotation * Vector3.forward;
            set => rotation = Quaternion.LookRotation(value); // plan 1648: the setter (script reference: looks along the vector, world up)
        }

        public Vector3 up => rotation * Vector3.up;

        public Vector3 right => rotation * Vector3.right;

        public Vector3 TransformPoint(Vector3 p) => position + rotation * Vector3.Scale(localScale, p);

        public Vector3 InverseTransformPoint(Vector3 p)
        {
            var local = Quaternion.Inverse(rotation) * (p - position);
            return new Vector3(Div(local.x, localScale.x), Div(local.y, localScale.y), Div(local.z, localScale.z));
        }

        private static float Div(float a, float b) => Math.Abs(b) < 1e-12f ? 0f : a / b;

        public Vector3 TransformDirection(Vector3 d) => rotation * d;

        /// <summary>Plan 1633: a vector to world space, scaled and turned, not moved (script reference) (ReStock).</summary>
        public Vector3 TransformVector(Vector3 v) => rotation * Vector3.Scale(ScaleProduct(), v);

        /// <summary>Plan 1630: the same by components (SmokeScreen).</summary>
        public Vector3 TransformDirection(float x, float y, float z) => TransformDirection(new Vector3(x, y, z));

        /// <summary>Plan 1630: a move along the object's own axes (<see cref="Space.Self"/>) or the world's.</summary>
        public void Translate(Vector3 translation, Space relativeTo)
        {
            if (relativeTo == Space.World)
                position += translation;
            else
                Translate(translation);
        }

        public Vector3 InverseTransformDirection(Vector3 d) => Quaternion.Inverse(rotation) * d;

        /// <summary>Plan 1648 (the aerodynamics mod): a world vector to local space, turned and unscaled, not moved (script reference).</summary>
        public Vector3 InverseTransformVector(Vector3 v)
        {
            var s = ScaleProduct();
            var l = Quaternion.Inverse(rotation) * v;
            return new Vector3(Math.Abs(s.x) < 1e-12f ? 0f : l.x / s.x, Math.Abs(s.y) < 1e-12f ? 0f : l.y / s.y, Math.Abs(s.z) < 1e-12f ? 0f : l.z / s.z);
        }

        public void Rotate(Vector3 eulers) => localRotation = localRotation * Quaternion.Euler(eulers);

        public void Rotate(float x, float y, float z) => Rotate(new Vector3(x, y, z));

        public void Translate(Vector3 translation) => localPosition += rotation * translation;

        /// <summary>Plan 1761: moves the transform along a vector in the frame of <paramref name="relativeTo"/> (TweakScale moves a part's surface-attached parts with it).</summary>
        public void Translate(Vector3 translation, Transform relativeTo)
        {
            var world = relativeTo != null ? relativeTo.rotation * translation : translation;
            position += world;
        }

        /// <summary>Plan 1626: the same by components (2 corpus DLLs).</summary>
        public void Translate(float x, float y, float z) => Translate(new Vector3(x, y, z));

        /// <summary>Plan 1626: a turn of <paramref name="angle"/> degrees about a local axis (2 corpus DLLs).</summary>
        public void Rotate(Vector3 axis, float angle) => localRotation = localRotation * Quaternion.AngleAxis(angle, axis);

        /// <summary>Plan 1634 (SystemHeat): the same about a local or a world axis.</summary>
        public void Rotate(Vector3 axis, float angle, Space relativeTo)
        {
            if (relativeTo == Space.Self)
                Rotate(axis, angle);
            else
                rotation = Quaternion.AngleAxis(angle, axis) * rotation;
        }

        /// <summary>Plan 1626: turns the transform so its forward points at <paramref name="worldPosition"/> (3 corpus DLLs).</summary>
        public void LookAt(Vector3 worldPosition, Vector3 worldUp)
        {
            var d = worldPosition - position;
            if (d.sqrMagnitude > 1e-12f)
                rotation = Quaternion.LookRotation(d, worldUp);
        }

        public void LookAt(Vector3 worldPosition) => LookAt(worldPosition, Vector3.up);

        public void LookAt(Transform target) => LookAt(target.position, Vector3.up);

        /// <summary>Plan 1629: the same with an up vector (2 corpus DLLs).</summary>
        public void LookAt(Transform target, Vector3 worldUp) => LookAt(target.position, worldUp);

        /// <summary>Plan 1629: the local-to-world matrix (rotation, scale and position) [P: the script reference's TRS].</summary>
        public Matrix4x4 localToWorldMatrix => Matrix4x4.TRS(position, rotation, ScaleProduct());

        /// <summary>Plan 1634 (RasterPropMonitor): the inverse of <see cref="localToWorldMatrix"/>: scale back, turn back, move back [P].</summary>
        public Matrix4x4 worldToLocalMatrix
        {
            get
            {
                var s = ScaleProduct();
                var inv = new Vector3(System.Math.Abs(s.x) < 1e-12f ? 0f : 1f / s.x, System.Math.Abs(s.y) < 1e-12f ? 0f : 1f / s.y, System.Math.Abs(s.z) < 1e-12f ? 0f : 1f / s.z);
                return Matrix4x4.Scale(inv) * Matrix4x4.Rotate(Quaternion.Inverse(rotation)) * Matrix4x4.Translate(-position);
            }
        }

        private Vector3 ScaleProduct()
        {
            var s = localScale;
            for (var p = parent; p != null; p = p.parent)
                s = Vector3.Scale(s, p.localScale);
            return s;
        }
    }

    /// <summary>Plan 1633: an object told before it is serialized and after it is read (B9PartSwitch implements it). The stand-in serializes nothing, so it is never called [P].</summary>
    public interface ISerializationCallbackReceiver
    {
        void OnBeforeSerialize();

        void OnAfterDeserialize();
    }

    /// <summary>The handle a started coroutine returns.</summary>
    public sealed class Coroutine : YieldInstruction
    {
        internal Coroutine(IEnumerator routine) => Routine = routine;

        internal IEnumerator Routine { get; }
    }

    /// <summary>Base of the objects a coroutine yields to wait.</summary>
    public class YieldInstruction
    {
    }

    /// <summary>Resumes the coroutine after <c>seconds</c> of scaled game time.</summary>
    public sealed class WaitForSeconds : YieldInstruction
    {
        public WaitForSeconds(float seconds) => Seconds = seconds;

        internal float Seconds { get; }
    }

    /// <summary>Resumes the coroutine after the next physics tick.</summary>
    public sealed class WaitForFixedUpdate : YieldInstruction
    {
    }

    /// <summary>Resumes the coroutine at the end of the frame (here: the next tick, [H]).</summary>
    public sealed class WaitForEndOfFrame : YieldInstruction
    {
    }

    /// <summary>The engine's clock, as the runtime last advanced it.</summary>
    public static class Time
    {
        public static float deltaTime => EngineRuntime.Current.DeltaTime;

        /// <summary>Plan 1762: whether the engine is inside its fixed step. The runtime does not run a fixed step apart from its own ticks [H]: false.</summary>
        public static bool inFixedTimeStep => false;

        public static float fixedDeltaTime
        {
            get => EngineRuntime.Current.FixedDeltaTime;
            set => EngineRuntime.Current.FixedDeltaTime = value;
        }

        public static float time => (float)EngineRuntime.Current.Time;

        public static float timeScale { get; set; } = 1f;

        /// <summary>Plan 1642 (the alarm-clock mod): time not scaled by <see cref="timeScale"/> [H: the runtime's clock].</summary>
        public static float unscaledTime => (float)EngineRuntime.Current.Time;

        /// <summary>Plan 1642: the frame's delta not scaled [H: the runtime's delta].</summary>
        public static float unscaledDeltaTime => EngineRuntime.Current.DeltaTime;

        public static int frameCount => EngineRuntime.Current.FrameCount;

        /// <summary>Plan 1615: seconds since the scene loaded; the runtime's clock starts with the stand-in world, which stands for the flight scene [H].</summary>
        public static float timeSinceLevelLoad => (float)EngineRuntime.Current.Time;

        /// <summary>Plan 1625: the time of the last physics tick (the runtime's clock) [H: same as <see cref="time"/>].</summary>
        public static float fixedTime => (float)EngineRuntime.Current.Time;

        /// <summary>Plan 1625: real seconds since the process started.</summary>
        public static float realtimeSinceStartup => PeriapsisRealtime?.Invoke() ?? (float)(DateTime.Now - ProcessStart).TotalSeconds;

        /// <summary>Plan 2085: the process's start, read once (the process object and its start time were fetched on every read before).</summary>
        private static readonly DateTime ProcessStart = System.Diagnostics.Process.GetCurrentProcess().StartTime;

        /// <summary>
        /// Plan 1629 (not a loader literal): a test's clock for <see cref="realtimeSinceStartup"/> (a run faster than real time: SCANsat scans at most once a
        /// real second). Null: the wall clock.
        /// </summary>
        public static Func<float> PeriapsisRealtime;
    }

    /// <summary>The log. Messages go to <see cref="EngineRuntime.Log"/>.</summary>
    public static partial class Debug
    {
        public static void Log(object message) => Info(message);

        public static void LogWarning(object message) => EngineRuntime.Current.Write(LogKind.Warning, message);

        public static void LogError(object message) => EngineRuntime.Current.Write(LogKind.Error, message);

        public static void LogException(Exception exception) => EngineRuntime.Current.Write(LogKind.Error, exception);

        /// <summary>Plan 1628: the default logger (ModuleManager swaps its handler). Its lines reach this log.</summary>
        public static ILogger unityLogger { get; } = new Logger(new RuntimeLogHandler());

        /// <summary>Plan 1757: the logger a mod reads (TweakScale's log class reads it in its static constructor; the stand-in lacked it, so every call threw).</summary>
        public static ILogger logger => unityLogger;

        // Plan 1620: the overloads with a context object (7, 5 and 3 corpus DLLs); the context is not shown.
        public static void Log(object message, Object context) => Info(message);

        public static void LogWarning(object message, Object context) => LogWarning(message);

        public static void LogError(object message, Object context) => LogError(message);

        public static void LogFormat(string format, params object[] args) => Info(string.Format(format, args));

        /// <summary>
        /// Plan 1815: an Info line. With the mod log option on (<see cref="EngineRuntime.ModInfoLines"/>) it is prefixed with the name of the assembly that
        /// logged it, as <c>[Name] text</c>; otherwise the text is kept as it was.
        /// </summary>
        private static void Info(object message)
        {
            var text = EngineRuntime.ModInfoLines ? "[" + LoggingAssemblyName() + "] " + message : message;
            EngineRuntime.Current.Write(LogKind.Info, text);
        }

        /// <summary>
        /// Plan 1815: the name of the first frame's assembly that is not an engine stand-in, so a mod that logs through a stand-in (print, a helper of the
        /// object model) is named by its own assembly. Stand-in assemblies are the engine's names, the system's and this host's runtime.
        /// </summary>
        private static string LoggingAssemblyName()
        {
            foreach (var frame in new System.Diagnostics.StackTrace(1, false).GetFrames() ?? System.Array.Empty<System.Diagnostics.StackFrame>())
            {
                var name = frame.GetMethod()?.DeclaringType?.Assembly.GetName().Name;
                if (name is null || IsStandIn(name))
                    continue;
                return name;
            }
            return "unknown";
        }

        private static bool IsStandIn(string name) =>
            name.StartsWith("UnityEngine", System.StringComparison.Ordinal) || name.StartsWith("Unity.", System.StringComparison.Ordinal)
            || name.StartsWith("Assembly-CSharp", System.StringComparison.Ordinal) || name.StartsWith("System", System.StringComparison.Ordinal)
            || name is "mscorlib" or "netstandard" or "0Harmony" or "FrameworkShims" or "Periapsis.ModHost.Native";

        public static void LogWarningFormat(string format, params object[] args) => LogWarning(string.Format(format, args));

        public static void LogErrorFormat(string format, params object[] args) => LogError(string.Format(format, args));
    }

    /// <summary>How a clip behaves at its end. Values [H]: the script reference names them; the numbers are not published there.</summary>
    public enum WrapMode
    {
        Default = 0,
        Once = 1,
        Clamp = 1,
        Loop = 2,
        PingPong = 4,
        ClampForever = 8,
    }
}
