// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Periapsis.ModHost.Native;

/// <summary>
/// Plan 2258: compiles the loaded mods' methods on a background thread, once their assemblies are loaded, so the first scene start on the main thread
/// (the mods' Awake, Start and first Updates, and the methods they call) does not wait for the JIT. A modded hub entry compiled about 1,500 methods on the
/// main thread in its one frame (measured 1,511 to 1,521 in the baseline, 644 to 727 with this). Nothing runs: <see cref="RuntimeHelpers.PrepareMethod(RuntimeMethodHandle)"/>
/// only compiles, so the mods' results are the same. Generic definitions, abstract and bodiless methods are skipped; a method that cannot be prepared is skipped.
/// <c>PERIAPSIS_MOD_JIT_WARMUP=0</c> turns it off. <see cref="Stop"/> asks the thread to end and waits a few seconds (a compile running at exit crashes the runtime's teardown).
/// </summary>
public static class ModMethodWarmUp
{
    private static int _started;
    private static volatile bool _stop;
    private static Thread? _thread;

    /// <summary>Methods prepared and the milliseconds it took, once done (-1 while running or off).</summary>
    public static int Methods { get; private set; } = -1;
    public static double Milliseconds { get; private set; } = -1;

    /// <summary>Starts the warm-up over <paramref name="assemblies"/> (the loaded mods' assemblies); once only per process.</summary>
    public static void Start(IEnumerable<Assembly> assemblies)
    {
        if (System.Environment.GetEnvironmentVariable("PERIAPSIS_MOD_JIT_WARMUP") == "0" || Interlocked.Exchange(ref _started, 1) != 0)
            return;
        var list = assemblies.ToArray();
        var thread = new Thread(() => Run(list)) { IsBackground = true, Name = "mod-jit-warmup", Priority = ThreadPriority.BelowNormal };
        _thread = thread;
        thread.Start();
    }

    /// <summary>Asks the warm-up to stop and waits for it (a few seconds at most: each compile is short).</summary>
    public static void Stop()
    {
        _stop = true;
        var thread = _thread;
        if (thread is not null && thread.IsAlive)
            thread.Join(TimeSpan.FromSeconds(5));
    }

    private static void Run(Assembly[] assemblies)
    {
        var watch = Stopwatch.StartNew();
        var methods = 0;
        foreach (var assembly in assemblies)
        {
            if (_stop)
                break;
            Type?[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = e.Types;
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var type in types)
            {
                if (_stop)
                    break;
                if (type is null || type.ContainsGenericParameters)
                    continue;
                methods += PrepareAll(type);
            }
        }
        Methods = methods;
        Milliseconds = watch.Elapsed.TotalMilliseconds;
    }

    private static int PrepareAll(Type type)
    {
        var count = 0;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        MethodBase[] members;
        try
        {
            members = type.GetConstructors(flags).Cast<MethodBase>().Concat(type.GetMethods(flags)).ToArray();
        }
        catch (Exception)
        {
            return 0;
        }
        foreach (var member in members)
        {
            if (_stop)
                break;
            if (member.IsAbstract || member.ContainsGenericParameters || member.DeclaringType is { ContainsGenericParameters: true })
                continue;
            try
            {
                RuntimeHelpers.PrepareMethod(member.MethodHandle);
                count++;
            }
            catch (Exception)
            {
                // A method that cannot be prepared (a bodiless or interop method) is left to the runtime, as before.
            }
        }
        return count;
    }
}
