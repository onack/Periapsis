// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2002: MechJeb's <c>RunSimulation</c> throws a null reference in <c>BackgroundJob.StartJob</c> when a fuel-flow job finishes before
/// <c>StartJob</c> returns (its continuation clears <c>_task</c>). This measures how long one vacuum fuel-flow job of the stock Kerbal X flight
/// takes from start to completion, with the job's status, its exception, the stage count of its result and the vessel's part count. It drives the
/// vacuum branch of <c>MechJebModuleStageStats.RunSimulation</c> by reflection (Update, SetConditions, SetInitial, StartFuelFlowSimulationJob), the
/// same calls in the same order. Twenty runs. A job that is faulted, cancelled or empty points at the host's data; a normal result well under a
/// millisecond points at MechJeb's own race.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class MechJebFuelFlowJobTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" };

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const int Runs = 20;

    private static readonly string[] MechJebFolders = { "000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2" };

    private readonly ITestOutputHelper _out;

    public MechJebFuelFlowJobTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    /// <summary>One measured job: its wall time, the status it ended in, the exception (if any) and the size of its result.</summary>
    private sealed record JobRun(double Milliseconds, string Status, string? Error, int Stages, int Parts);

    [ModFact("000_Harmony", "000_ClickThroughBlocker", "001_ToolbarControl", "MechJeb2")]
    public void Vacuum_fuel_flow_job_of_the_kerbal_x_flight_completes_with_a_result()
    {
        var root = ModTier.RootRequired(Needs);
        var provider = CorpusCopy.Provider(MechJebFolders);
        Assert.True(provider.SuppliesModule("MechJebCore"));
        ExternalModules.Provider = provider;
        var session = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            CraftPath = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft"),
            Data = InstallData.Read(root),
            SpawnOnPad = true,
        }).Session!;
        for (var i = 0; i < 10; i++)
            session.Step(0.02); // the core's VesselState is filled by its first ticks

        var vessel = FlightGlobals.ActiveVessel;
        Assert.NotNull(vessel);
        var parts = vessel!.parts.Count;
        var core = provider.FlightModules("MechJebCore").Select(m => m.Module).FirstOrDefault(m => Submodule(m, "MechJebModuleStageStats") is not null);
        Assert.NotNull(core);
        var stats = Submodule(core!, "MechJebModuleStageStats")!;
        var vac = Member(stats, "_vesselManagerVac")!;

        // The stats' own simulation (started by the flight's ticks) must finish before the measured job starts.
        for (var i = 0; i < 500 && Call(stats, "SimulationIsRunning") is true; i++)
            session.Step(0.02);

        // RunSimulation's vacuum branch, once per flight: Build (when the vessel changed), then per job the rest below.
        Call(vac, "Build", vessel);
        _out.WriteLine($"Build parameter {vac.GetType().GetMethods(Any).First(m => m.Name == "Build").GetParameters()[0].ParameterType.FullName}, vessel {vessel.GetType().FullName}, parts {parts}");

        var runs = new List<JobRun>();
        for (var n = 0; n < Runs; n++)
            runs.Add(MeasureOne(stats, core!, vac, vessel, parts));

        foreach (var r in runs)
            _out.WriteLine($"run: {r.Milliseconds:F4} ms, status {r.Status}, stages {r.Stages}, parts {r.Parts}" + (r.Error is null ? string.Empty : ", error " + r.Error));
        var sorted = runs.Select(r => r.Milliseconds).OrderBy(x => x).ToArray();
        _out.WriteLine($"min {sorted[0]:F4} ms, median {(sorted[Runs / 2 - 1] + sorted[Runs / 2]) / 2:F4} ms, max {sorted[^1]:F4} ms over {Runs} jobs");

        Assert.All(runs, r => Assert.Null(r.Error));
        Assert.All(runs, r => Assert.Equal("RanToCompletion", r.Status));
        Assert.All(runs, r => Assert.True(r.Stages > 0, "the job's result has no stages"));
    }

    /// <summary>
    /// One vacuum job: the same setup RunSimulation makes (the conditions are vacuum: zero pressure, density and Mach), then the job's start. The
    /// clock runs from before the start until the job's task is seen finished. A task already cleared by its continuation before it is read is
    /// reported as finished now; its status is then inferred from <c>ResultReady</c> (true: completed).
    /// </summary>
    private JobRun MeasureOne(object stats, object core, object vac, Vessel vessel, int parts)
    {
        var watch = Stopwatch.StartNew();
        Exception? thrown = null;
        try
        {
            Call(vac, "Update");
            Call(vac, "SetConditions", 0.0, 0.0, 0.0);
            SetMember(vac, "DVLinearThrust", Member(stats, "DVLinearThrust"));
            var state = Member(core, "VesselState")!;
            Call(vac, "SetInitial", Convert.ToDouble(Member(state, "time"), CultureInfo.InvariantCulture),
                WorldToV3Rotated(vac, Member(state, "orbitalPosition")!),
                WorldToV3Rotated(vac, Member(state, "orbitalVelocity")!),
                WorldToV3Rotated(vac, Member(state, "forward")!));
            Call(vac, "StartFuelFlowSimulationJob");
        }
        catch (TargetInvocationException e)
        {
            thrown = e.InnerException ?? e;
        }
        catch (Exception e)
        {
            thrown = e;
        }

        var job = Member(vac, "FuelFlowSimulation");
        var task = job is null ? null : Member(job, "_task") as Task;
        string status;
        string? error = thrown is null ? null : thrown.GetType().Name + ": " + thrown.Message.Split('\n')[0];
        if (task is not null)
        {
            try
            {
                task.Wait(TimeSpan.FromSeconds(30));
            }
            catch (AggregateException)
            {
                // read below from the task's status and exception
            }
            watch.Stop();
            status = task.Status.ToString();
            if (task.Exception is { } ex)
                error ??= ex.InnerException?.GetType().Name + ": " + (ex.InnerException?.Message.Split('\n')[0] ?? ex.Message);
        }
        else
        {
            watch.Stop();
            var ready = job is not null && Member(job, "ResultReady") is true;
            status = thrown is not null ? "not started (thrown)" : ready ? "RanToCompletion (inferred: _task cleared, ResultReady)" : "Faulted or Canceled (_task cleared, ResultReady false)";
        }

        var segments = job is null ? null : Member(job, "Segments") as System.Collections.IList;
        return new JobRun(watch.Elapsed.TotalMilliseconds, status, error, segments?.Count ?? 0, parts);
    }

    private static object WorldToV3Rotated(object manager, object value)
    {
        var math = manager.GetType().Assembly.GetType("MechJebLibBindings.MathExtensions", true)!;
        var method = math.GetMethods(Any).First(m => m.Name == "WorldToV3Rotated" && m.GetParameters().Length == 1
            && m.GetParameters()[0].ParameterType.IsInstanceOfType(value));
        return method.Invoke(null, new[] { value })!;
    }

    /// <summary>The stage stats module of a core (a submodule of the core, found by its class name).</summary>
    private static object? Submodule(object owner, string typeName)
    {
        foreach (var f in owner.GetType().GetFields(Any))
        {
            var value = f.GetValue(owner);
            if (value is not null && value.GetType().Name == typeName)
                return value;
        }
        return null;
    }

    /// <summary>A field or property of the object or its base classes, or null.</summary>
    private static object? Member(object owner, string name)
    {
        for (var t = owner.GetType(); t is not null; t = t.BaseType)
        {
            var f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
            if (f is not null)
                return f.GetValue(owner);
            var p = t.GetProperty(name, Any | BindingFlags.DeclaredOnly);
            if (p is not null && p.GetIndexParameters().Length == 0)
                return p.GetValue(owner);
        }
        return null;
    }

    private static void SetMember(object owner, string name, object? value)
    {
        for (var t = owner.GetType(); t is not null; t = t.BaseType)
        {
            var f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
            if (f is not null)
            {
                f.SetValue(owner, value);
                return;
            }
        }
        throw new MissingFieldException(owner.GetType().FullName, name);
    }

    /// <summary>Calls the method of that name and argument count on the object or its base classes (the first overload of that arity).</summary>
    private static object? Call(object owner, string name, params object?[] args)
    {
        for (var t = owner.GetType(); t is not null; t = t.BaseType)
        {
            var m = t.GetMethods(Any | BindingFlags.DeclaredOnly).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == args.Length);
            if (m is not null)
                return m.Invoke(owner, args);
        }
        throw new MissingMethodException(owner.GetType().FullName, name);
    }
}
