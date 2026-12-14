// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Reflection;

// Plan 1635: the runtime patching library, as a stand-in that records patches and applies none.
//
// Why: a patch rewrites a method's machine code at run time. The methods the corpus's patches target are the game's own, and in this layer those are
// our stand-ins: patching them would replace our code with a mod's fix for code that is not there, and the real library's native detours crashed the
// test host outright (an internal runtime error while Contract Configurator's patcher ran, measured). So the layer answers the library's names, finds
// the patch classes the way the library does (attributes on the mod's classes), records each target and its prefix/postfix, and leaves the target as
// it is. A mod that needs its patch to run for behaviour is reported (GameHooks-free: the record is public on Harmony.PeriapsisPatches) [P: the
// library's attribute form as its public documentation describes it].
namespace HarmonyLib
{
    /// <summary>A patch class or method's target: a type, a method name, and argument types.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public class HarmonyPatch : Attribute
    {
        public Type declaringType;
        public string methodName;
        public Type[] argumentTypes;

        public HarmonyPatch()
        {
        }

        public HarmonyPatch(Type declaringType) => this.declaringType = declaringType;

        public HarmonyPatch(string methodName) => this.methodName = methodName;

        public HarmonyPatch(string methodName, Type[] argumentTypes)
        {
            this.methodName = methodName;
            this.argumentTypes = argumentTypes;
        }

        public HarmonyPatch(Type declaringType, string methodName)
        {
            this.declaringType = declaringType;
            this.methodName = methodName;
        }

        /// <summary>Plan 1646: argument types only (the click-through blocker's patches).</summary>
        public HarmonyPatch(Type[] argumentTypes) => this.argumentTypes = argumentTypes;

        /// <summary>A type, a method name and argument types (the background-simulation mod's patches).</summary>
        public HarmonyPatch(Type declaringType, string methodName, Type[] argumentTypes)
        {
            this.declaringType = declaringType;
            this.methodName = methodName;
            this.argumentTypes = argumentTypes;
        }
    }

    /// <summary>A patch method for <see cref="Harmony.Patch"/>: the method, or a type and a method name on it.</summary>
    public class HarmonyMethod
    {
        public MethodInfo method;

        public HarmonyMethod()
        {
        }

        public HarmonyMethod(MethodInfo method) => this.method = method;

        public HarmonyMethod(Type methodType, string methodName, Type[] argumentTypes = null) =>
            method = methodType == null || methodName == null ? null : AccessTools.Method(methodType, methodName, argumentTypes);
    }

    /// <summary>The library's reflection helpers (by their documented behaviour: every member of any visibility, instance or static, declared or inherited).</summary>
    public static class AccessTools
    {
        private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>A type by its full name, from any loaded assembly; null when none.</summary>
        public static Type TypeByName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            var t = Type.GetType(name, false);
            if (t != null)
                return t;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    t = a.GetType(name, false) ?? Array.Find(a.GetTypes(), x => x.Name == name);
                }
                catch (ReflectionTypeLoadException e)
                {
                    t = Array.Find(e.Types, x => x != null && (x.FullName == name || x.Name == name));
                }
                if (t != null)
                    return t;
            }
            return null;
        }

        public static MethodInfo Method(Type type, string name, Type[] parameters = null, Type[] generics = null)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                MethodInfo m;
                try
                {
                    m = parameters != null
                        ? t.GetMethod(name, All | BindingFlags.DeclaredOnly, null, parameters, null)
                        : t.GetMethod(name, All | BindingFlags.DeclaredOnly);
                }
                catch (AmbiguousMatchException)
                {
                    m = Array.Find(t.GetMethods(All | BindingFlags.DeclaredOnly), x => x.Name == name);
                }
                if (m != null)
                    return generics != null && m.IsGenericMethodDefinition ? m.MakeGenericMethod(generics) : m;
            }
            return null;
        }

        public static FieldInfo Field(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
                if (t.GetField(name, All | BindingFlags.DeclaredOnly) is { } f)
                    return f;
            return null;
        }
    }

    /// <summary>Plan 1646: marks a patch class's method that lists its targets (recorded as a patch class with no single target; not applied).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public class HarmonyTargetMethods : Attribute
    {
    }

    /// <summary>Marks a patch class's method that runs before the target.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public class HarmonyPrefix : Attribute
    {
    }

    /// <summary>Marks a patch class's method that runs after the target.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public class HarmonyPostfix : Attribute
    {
    }

    /// <summary>Plan 1837: marks a patch method that rewrites the target's instructions (Kopernicus's Injector names the attribute). Recorded, not applied.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public class HarmonyTranspiler : Attribute
    {
    }

    /// <summary>One recorded patch: the patching id, the target and the patch method.</summary>
    public sealed class PeriapsisPatchRecord
    {
        public string Id { get; internal set; }
        public string Target { get; internal set; }
        public string Kind { get; internal set; }
        public string Patch { get; internal set; }
        public bool TargetFound { get; internal set; }

        /// <summary>Plan 1636: the target as resolved (null when not found) and the patch method.</summary>
        public MethodBase TargetMethod { get; internal set; }

        public MethodInfo PatchMethod { get; internal set; }

        public override string ToString() => $"{Id}: {Kind} {Patch} on {Target}{(TargetFound ? "" : " (target not found)")}";
    }

    /// <summary>A patcher, by id. <see cref="PatchAll()"/> records the calling assembly's patch classes and applies none.</summary>
    public class Harmony
    {
        private static readonly List<PeriapsisPatchRecord> Records = new List<PeriapsisPatchRecord>();

        /// <summary>Plan 1635: every patch recorded in this process (not applied).</summary>
        public static IReadOnlyList<PeriapsisPatchRecord> PeriapsisPatches
        {
            get
            {
                lock (Records)
                    return Records.ToArray();
            }
        }

        public string Id { get; }

        public Harmony(string id) => Id = id ?? "";

        /// <summary>Records the patch classes of the assembly that called it.</summary>
        public void PatchAll() => PatchAll(Assembly.GetCallingAssembly());

        /// <summary>Plan 1835: removes the records of one patcher id (the instance's own id when none is given; modsigs: <c>Harmony::UnpatchAll(String)</c>, an instance method). Nothing was applied, so nothing is restored.</summary>
        public void UnpatchAll(string harmonyID)
        {
            var id = harmonyID ?? Id;
            lock (Records)
                Records.RemoveAll(r => r.Id == id);
        }

        /// <summary>A patch by method (the background-simulation mod's runtime patches): recorded like an attribute patch, nothing applied. Returns null (no replacement).</summary>
        public MethodInfo Patch(MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
        {
            void Add(string kind, HarmonyMethod hm)
            {
                if (hm?.method == null)
                    return;
                lock (Records)
                    Records.Add(new PeriapsisPatchRecord
                    {
                        Id = Id,
                        Target = (original?.DeclaringType?.FullName ?? "?") + "::" + (original?.Name ?? "?"),
                        Kind = kind,
                        Patch = hm.method.DeclaringType?.FullName + "::" + hm.method.Name,
                        TargetFound = original != null,
                        TargetMethod = original,
                        PatchMethod = hm.method,
                    });
            }
            Add("prefix", prefix);
            Add("postfix", postfix);
            Add("transpiler", transpiler);
            Add("finalizer", finalizer);
            return null;
        }

        /// <summary>Plan 2016: the library's class processor for one patch class (the Harmony 2.x name a newer mod calls). Records; applies nothing.</summary>
        public PatchClassProcessor CreateClassProcessor(Type type) => new PatchClassProcessor(this, type);

        public void PatchAll(Assembly assembly)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = Array.FindAll(e.Types, t => t != null);
            }
            RecordTypes(types);
        }

        /// <summary>Plan 2016: records the patch methods of each type in <paramref name="types"/> under this patcher's id (split out of <see cref="PatchAll(Assembly)"/> so a class processor records one class the same way).</summary>
        internal void RecordTypes(Type[] types)
        {
            foreach (var t in types)
            {
                HarmonyPatch[] onClass;
                try
                {
                    onClass = (HarmonyPatch[])t.GetCustomAttributes(typeof(HarmonyPatch), false);
                }
                catch (Exception)
                {
                    continue;
                }
                if (onClass.Length == 0)
                    continue;
                var classDeclaring = Array.Find(onClass, a => a.declaringType != null)?.declaringType;
                var className = Array.Find(onClass, a => a.methodName != null)?.methodName;
                var classArgs = Array.Find(onClass, a => a.argumentTypes != null)?.argumentTypes;
                foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    string kind = null;
                    if (m.IsDefined(typeof(HarmonyPrefix), false) || m.Name == "Prefix")
                        kind = "prefix";
                    else if (m.IsDefined(typeof(HarmonyPostfix), false) || m.Name == "Postfix")
                        kind = "postfix";
                    if (kind == null)
                        continue;
                    // Plan 1636: a patch method's own attribute adds to its class's (Contract Configurator names the target method there).
                    HarmonyPatch[] onMethod;
                    try
                    {
                        onMethod = (HarmonyPatch[])m.GetCustomAttributes(typeof(HarmonyPatch), false);
                    }
                    catch (Exception)
                    {
                        onMethod = Array.Empty<HarmonyPatch>();
                    }
                    var declaring = Array.Find(onMethod, a => a.declaringType != null)?.declaringType ?? classDeclaring;
                    var name = Array.Find(onMethod, a => a.methodName != null)?.methodName ?? className;
                    var args = Array.Find(onMethod, a => a.argumentTypes != null)?.argumentTypes ?? classArgs;
                    var found = false;
                    MethodBase target = null;
                    if (declaring != null && name != null)
                    {
                        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                        try
                        {
                            target = args != null ? declaring.GetMethod(name, all, null, args, null) : declaring.GetMethod(name, all);
                            found = target != null || declaring.GetProperty(name, all) != null;
                        }
                        catch (AmbiguousMatchException)
                        {
                            found = true;
                        }
                    }
                    lock (Records)
                        Records.Add(new PeriapsisPatchRecord
                        {
                            Id = Id,
                            Target = (declaring?.FullName ?? "?") + "::" + (name ?? "?"),
                            Kind = kind,
                            Patch = t.FullName + "::" + m.Name,
                            TargetFound = found,
                            TargetMethod = target,
                            PatchMethod = m,
                        });
                }
            }
        }

        /// <summary>
        /// Plan 1636: runs the recorded prefixes of <paramref name="target"/>, for the few stand-in methods that call this on entry (a patch point:
        /// the stand-in decides, never the patch). Arguments bind as the library documents it: by the target's parameter names, <c>__instance</c>,
        /// and <c>__result</c> by reference. Returns false when a prefix says to skip the original; <paramref name="result"/> then holds its result.
        /// Why only there: Contract Configurator hands its own contracts to the contract system through a prefix on contract generation; without it
        /// nothing it builds is ever offered. Everything else stays recorded only (plan 1635's decision).
        /// </summary>
        public static bool PeriapsisRunPrefixes(MethodBase target, object instance, object[] args, ref object result)
        {
            PeriapsisPatchRecord[] list;
            lock (Records)
                list = Records.FindAll(r => r.Kind == "prefix" && r.TargetMethod == target && r.PatchMethod != null).ToArray();
            var run = true;
            var names = target.GetParameters();
            foreach (var r in list)
            {
                var ps = r.PatchMethod.GetParameters();
                var values = new object[ps.Length];
                var resultAt = -1;
                for (var i = 0; i < ps.Length; i++)
                {
                    var p = ps[i];
                    if (p.Name == "__result")
                    {
                        values[i] = result;
                        resultAt = i;
                    }
                    else if (p.Name == "__instance")
                        values[i] = instance;
                    else
                    {
                        var at = Array.FindIndex(names, n => n.Name == p.Name);
                        values[i] = at >= 0 && at < args.Length ? args[at] : null;
                    }
                }
                var ret = r.PatchMethod.Invoke(null, values);
                if (resultAt >= 0)
                    result = values[resultAt];
                if (ret is bool b && !b)
                    run = false;
            }
            return run;
        }
    }

    /// <summary>
    /// Plan 2016: the library's per-class patcher (<c>Harmony.CreateClassProcessor(Type)</c>, public in the 2.2 library's signature: modsigs on the
    /// install's 0Harmony.dll gives <c>PatchClassProcessor CreateClassProcessor(Type)</c> and <c>List&lt;MethodInfo&gt; Patch()</c>). A mod that
    /// binds to it (Kopernicus's newer injector patches its classes this way) must find it here, or its <c>Awake</c> stops at the first call. Like
    /// <see cref="Harmony.PatchAll()"/>, <see cref="Patch"/> records the class's patch methods and applies none, so it returns no replacements.
    /// </summary>
    public sealed class PatchClassProcessor
    {
        private readonly Harmony _instance;
        private readonly Type _containerType;

        public PatchClassProcessor(Harmony instance, Type containerType)
        {
            _instance = instance;
            _containerType = containerType;
        }

        /// <summary>Records the patch methods of the class. Returns the replacement methods the library would return: none, nothing is applied.</summary>
        public List<MethodInfo> Patch()
        {
            _instance.RecordTypes(new[] { _containerType });
            return new List<MethodInfo>();
        }
    }
}
