// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1629: ModuleManager's own DLL started through the layer (its "instantly" addon), and the timing manager's stored callbacks run at their stages.
/// What its loader does here, and what stops it, is printed and asserted.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModuleManagerLoaderTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ModuleManager.4.2.3.dll" };

    private readonly ITestOutputHelper _out;

    public ModuleManagerLoaderTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("ModuleManager.4.2.3.dll")]
    public void Timing_manager_runs_its_callbacks_at_their_stages_around_fixed_update()
    {
        var order = new List<string>();
        var runtime = Periapsis.ModHost.Native.Engine.EngineRuntime.Reset();
        TimingManager.UpdateAction early = () => order.Add("early");
        TimingManager.UpdateAction late = () => order.Add("late");
        TimingManager.FixedUpdateAdd(TimingManager.TimingStage.Early, early);
        TimingManager.FixedUpdateAdd(TimingManager.TimingStage.Late, late);
        var probe = new UnityEngine.GameObject("probe").AddComponent<FixedProbe>();
        probe.Order = order;
        runtime.Tick(0.02f); // Start
        order.Clear();
        runtime.Tick(0.02f);
        TimingManager.FixedUpdateRemove(TimingManager.TimingStage.Early, early);
        TimingManager.FixedUpdateRemove(TimingManager.TimingStage.Late, late);
        runtime.Tick(0.02f);
        Assert.Equal(new[] { "early", "fixed", "late", "fixed" }, order);
    }

    private sealed class FixedProbe : UnityEngine.MonoBehaviour
    {
        public List<string> Order = new();

        private void FixedUpdate() => Order.Add("fixed");
    }

    /// <summary>
    /// ModuleManager from its own DLL, in a small install of its own (it writes its logs, cache and patch files beside GameData, which must not be the shared
    /// corpus): its "instantly" addon starts with no exception on the main thread, adds its post-patch loader to the load screen, and starts its patching
    /// thread. Plan 1631: the thread runs to its end with 0 patches and no exception (the database root keeps an empty GameData child, see
    /// <c>UrlDir.children</c>; our sim applies the patches itself).
    /// </summary>
    [ModFact("ModuleManager.4.2.3.dll")]
    public void Module_manager_starts_through_the_layer_and_its_patching_thread_ends_cleanly()
    {
        var exceptions = new List<string>();
        // Plan 1630: one fixed folder, emptied at the start. The loaded DLL and ModuleManager's log thread keep their files open for the life of the test
        // process, so the delete at the end fails and a folder with a new name each run piled up (13 by slice 17); the next run removes or reuses it.
        var root = Path.Combine(CorpusCopy.RunRoot, "periapsis-modhost-mm");
        TryDelete(root);
        var gameData = Path.Combine(root, "GameData");
        Directory.CreateDirectory(Path.Combine(gameData, "TestMod"));
        File.Copy(Path.Combine(ModTier.RootRequired(Needs), "GameData", "ModuleManager.4.2.3.dll"), Path.Combine(gameData, "ModuleManager.4.2.3.dll"), overwrite: true);
        File.Copy(Path.Combine(ModTier.RootRequired(Needs), "Physics.cfg"), Path.Combine(root, "Physics.cfg"), overwrite: true); // ModuleManager reads it (every install has one)
        // ModuleManager reads the game assembly's file for its version (every install has it under KSP_x64_Data); the stand-in's own file takes its place.
        var managed = Path.Combine(root, "KSP_x64_Data", "Managed");
        Directory.CreateDirectory(managed);
        File.Copy(AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "Assembly-CSharp").Location, Path.Combine(managed, "Assembly-CSharp.dll"), overwrite: true);
        File.WriteAllText(Path.Combine(gameData, "TestMod", "part.cfg"), "PART\n{\n\tname = mmTestPart\n\tmass = 1\n}\n");
        var p = new NativeModuleProvider(root, new[] { "ModuleManager.4.2.3.dll" })
        {
            // Plan 1845: the stock system prefab is built from the install's sharedassets9.assets. This fake install has none, so the corpus install (read-only) stands in for it.
            StockDataInstallRoot = ModTier.RootRequired(Needs),
            Log = (k, t) =>
            {
                if (k is "Exception")
                    exceptions.Add(t.Replace("\n", " | "));
            },
        };
        using var roots = Periapsis.ModHost.Native.Game.ModWriteOverlay.Restoring(); // plan 1912: the roots are put back when the test ends
        Periapsis.ModHost.Native.Game.GameHooks.InstallRoot = root + Path.DirectorySeparatorChar; // the application root ModuleManager writes under
        try
        {
            ModBundleTests.SupplyBodies(p); // makes the world: the "instantly" addons start
            p.EnterScene(ExternalScene.MainMenu); // scene steps tick the runtime (the runner is a coroutine)
            var world = p.World!;
            // Plan 2001: this provider's own copy (its loader's), not the last copy of the name in any load context: a context an earlier class made
            // (ProceduralParts' copy of the same DLL) stays listed for the life of the process.
            var mm = p.Loader!.Assemblies.Single(a => a.GetName().Name == "ModuleManager");
            var mmType = mm.GetType("ModuleManager.ModuleManager")!;
            var runner = mmType.GetField("patchRunner", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                ?.GetValue(UnityEngine.Object.FindObjectOfType(mmType));
            string Status() => runner?.GetType().GetProperty("Status")?.GetValue(runner)?.ToString() ?? "";
            var done = -1;
            for (var i = 0; i < 500 && exceptions.Count == 0 && (done < 0 || i < done + 20); i++)
            {
                System.Threading.Thread.Sleep(20); // the patching runs on its own thread
                p.SceneStep(0.02);
                if (done < 0 && Status().Contains("patches applied", StringComparison.Ordinal))
                    done = i; // then 20 more frames for the post-patch loader
            }
            _out.WriteLine($"load screen loaders: {string.Join(", ", LoadingScreen.Instance.loaders.Select(l => l?.GetType().Name))}");
            _out.WriteLine($"patch runner status '{Status()}'");
            foreach (var l in world.Runtime.Log)
                _out.WriteLine($"{l.Kind}: {l.Text.Split('\n')[0]}");
            foreach (var e in exceptions)
                _out.WriteLine("exception: " + e);
            var mmLog = Path.Combine(root, "Logs", "ModuleManager", "ModuleManager.log");
            var logText = "";
            if (File.Exists(mmLog))
                using (var r = new StreamReader(new FileStream(mmLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                    logText = r.ReadToEnd();
            foreach (var line in logText.Split('\n').Take(60))
                _out.WriteLine("mm.log: " + line.TrimEnd());
            Assert.Contains(LoadingScreen.Instance.loaders, l => l?.GetType().Name == "PostPatchLoader");
            Assert.Contains(world.Runtime.Log, l => l.Text.Contains("Patching started on a new thread"));
            // Plan 1631: the patching thread runs to its end (the root's empty GameData child), applies nothing and throws nothing.
            Assert.Empty(exceptions);
            Assert.True(done >= 0, $"status '{Status()}'");
            Assert.Contains("0 patches applied", Status());
            Assert.Contains("Done patching", logText);
        }
        finally
        {
            ExternalModules.Provider = null;
            TryDelete(root);
        }
    }

    /// <summary>Removes the folder when nothing holds its files (the loaded DLL and the log thread's file stay held by this process: the next run reuses it).</summary>
    private static void TryDelete(string root)
    {
        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // held: the files are overwritten in place
        }
    }
}
