// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1636: RasterPropMonitor's prop modules in an internal space. A cockpit's INTERNAL (the B9 M27's, whose props carry the mod's modules) is built
/// on a stand-in part of the active vessel in flight; the modules start and run, and what they made is recorded: the module count by class, and each
/// screen module's render texture.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class RasterPropMonitorTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "000_Harmony", "B9_Aerospace", "JSI" };

    private readonly ITestOutputHelper _out;

    public RasterPropMonitorTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        ExternalModules.Provider = null;
        Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisExceptionListener = null;
    }

    [ModFact("000_Harmony", "B9_Aerospace", "JSI")]
    public void Prop_modules_of_an_internal_space_start_and_run()
    {
        var exceptions = new List<string>();
        var located = new List<string>();
        var p = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "000_Harmony", "B9_Aerospace", "JSI" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is "Exception")
                {
                    var lines = t.Split('\n');
                    exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0])));
                }
                else if (k is "Error" or "Warning")
                    _out.WriteLine("log " + k + ": " + string.Join(" | ", t.Split('\n').Take(2)));
            },
        };
        Periapsis.ModHost.Native.Engine.EngineRuntime.PeriapsisExceptionListener = e =>
        {
            var f = new System.Diagnostics.StackTrace(e).GetFrame(0);
            if (f?.GetMethod() is { } m)
                located.Add(m.DeclaringType?.Name + "." + m.Name + " @IL " + f.GetILOffset() + ": " + NativeLoadCensus.MemberBefore(m, f.GetILOffset()));
        };
        ExternalModules.Provider = p;
        ModBundleTests.SupplyBodies(p);
        p.EnterScene(ExternalScene.Flight);
        var world = p.World!;
        var part = new UnityEngine.GameObject("B9_Cockpit_M27").AddComponent<Part>();
        var vessel = world.VesselFor("rpm-test", "Cockpit"); // a vessel the flight has claimed (it gets the mods' vessel modules)
        part.vessel = vessel;
        vessel.parts.Add(part);
        vessel.PeriapsisRefreshRoot(); // plan 1857: a claimed vessel is loaded once its root part exists (the flight refreshes it when it adds parts)
        FlightGlobals.fetch.activeVessel = vessel;
        // Plan 1639: the cockpit has power (the M27's own battery: 100 units of electric charge [H: the amount]); a screen of a depleted vessel stays dark.
        var ec = new ConfigNode("RESOURCE");
        ec.AddValue("name", "ElectricCharge");
        ec.AddValue("amount", "100");
        ec.AddValue("maxAmount", "100");
        Assert.NotNull(part.AddResource(ec));
        // The mod's compatibility patch gives every part with an internal space its computer module (its modules.cfg); the cockpit here is bare, so the
        // test adds it as that patch would.
        // Plan 2001: this provider's own copy of the mod (its loader's), not the first copy of the name in any load context: a census or an earlier
        // provider's copy stays listed for the life of the process, and its own RPMGlobals never learnt this world's system resources.
        var computer = p.Loader!.Assemblies.Single(a => a.GetName().Name == "RasterPropMonitor")
            .GetType("JSI.RasterPropMonitorComputer")!;
        Assert.NotNull(part.AddModule(computer, "RasterPropMonitorComputer"));
        // A flight step gives the vessel its orbit around the home body and makes it the current body; this test's hand-made vessel gets both here,
        // before its modules start. Plan 1644: the vessel computer's start runs its first variable update, which read the current body (null before:
        // it threw there, and its update never ran again).
        var homeBody = FlightGlobals.fetch.bodies.First(b => b.bodyName == "Homeworld");
        vessel.mainBody = homeBody;
        if (vessel.orbit is { } orb)
            orb.referenceBody = homeBody;
        FlightGlobals.currentMainBody = homeBody;
        world.Tick(0.02); // the vessel's modules start first (the mod's vessel computer registers there), as they long have in a flight before the cabin
        var space = p.BuildInternalSpace(part, "B9_Cockpit_M27_Internal");
        Assert.NotNull(space);
        p.EnterIva(part); // plan 1639: the player is in the pod (the screens update only then)
        // Plan 1644: exceptions the mod catches itself are seen when thrown, with the member before the throw.
        var caught = new List<string>();
        void FirstChance(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs a)
        {
            // The throwing frame, and the mod's first frame on the stack when the throw is in a stand-in it called.
            var trace = new System.Diagnostics.StackTrace(a.Exception);
            var frame = trace.GetFrame(0);
            var mine = trace.GetFrames().FirstOrDefault(f => f.GetMethod()?.DeclaringType?.Assembly.GetName().Name == "RasterPropMonitor");
            if (frame?.GetMethod() is { } m0 && m0.Name == "InstantiateHandler" && Environment.GetEnvironmentVariable("PERIAPSIS_RPM_TOKENS") == "1" && caught.Count == 0)
                _out.WriteLine("first handler throw from: " + Environment.StackTrace);
            if (frame?.GetMethod() is { } m && mine?.GetMethod() is { } mm)
                lock (caught)
                    caught.Add(a.Exception.GetType().Name + (a.Exception.GetType() == typeof(Exception) ? " '" + a.Exception.Message + "'" : "") + " in " + m.DeclaringType?.Name + "." + m.Name + " (mod frame " + mm.DeclaringType?.Name + "." + mm.Name
                        + " @IL " + mine.GetILOffset() + ": " + NativeLoadCensus.MemberBefore(mm, mine.GetILOffset()) + ")");
        }
        AppDomain.CurrentDomain.FirstChanceException += FirstChance;
        // Plan 1644: 150 frames. The vessel computer's first update after its start comes 60 frames later (its countdown starts at 60 [C: measured,
        // 59 after the first frame]); plan 1639's 60 frames ended just before it, which read as a vessel that never updated.
        for (var i = 0; i < 150; i++)
        {
            Planetarium.fetch.time += 0.02; // the vessel computer updates when the clock moves (a flight step moves it)
            world.Tick(0.02);
        }
        AppDomain.CurrentDomain.FirstChanceException -= FirstChance;
        foreach (var g in caught.GroupBy(x => x))
            _out.WriteLine($"thrown x{g.Count()}: {g.Key}");
        if (Environment.GetEnvironmentVariable("PERIAPSIS_RPM_TOKENS") == "1")
        {
            // Diagnostic (plan 1644): the member tokens of the screen methods that read the depleted flag, and of the vessel computer's methods.
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly;
            _out.WriteLine("offsets InstantiateHandler: " + string.Join(" ", NativeLoadCensus.MembersUsedWithOffsets(computer.Assembly.GetType("JSI.MonitorPage")!.GetMethod("InstantiateHandler", all)!)));
            foreach (var t in computer.Assembly.GetTypes().Where(t => typeof(InternalModule).IsAssignableFrom(t)))
                _out.WriteLine($"handler type {t.Name}: Configure {(t.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).FirstOrDefault(x => x.Name == "Configure") is { } cm ?string.Join(",", cm.GetParameters().Select(q => q.ParameterType.Name)) : "none")}");
            foreach (var tn in new[] { "JSI.RasterPropMonitor", "JSI.RPMVesselComputer", "JSI.RasterPropMonitorComputer", "JSI.JUtil", "JSI.TextRenderer", "JSI.MonitorPage" })
                foreach (var mi in computer.Assembly.GetType(tn)!.GetMethods(all))
                    _out.WriteLine($"tokens {tn}.{mi.Name}: " + string.Join(" ", NativeLoadCensus.MembersUsed(mi)));
            _out.WriteLine("vessel modules: " + string.Join(", ", vessel.GetComponents<UnityEngine.Component>().Select(c => c.GetType().Name)));
            var vc = NativeWorld.VesselModuleOf(vessel, "RPMVesselComputer")!;
            foreach (var f in vc.GetType().GetFields(all))
                if (f.FieldType.IsPrimitive || f.FieldType == typeof(string) || f.Name is "resources")
                    _out.WriteLine($"vc field {f.Name} = {f.GetValue(f.IsStatic ? null : vc)}");
            foreach (var name in new[] { "IsActiveVessel", "UpdateCheck", "IsInIVA" })
                if (vc.GetType().GetMethod(name, all) is { } mi && mi.GetParameters().Length == 0)
                    _out.WriteLine($"vc {name}() = {mi.Invoke(mi.IsStatic ? null : vc, null)}");
            _out.WriteLine("vc countdown " + vc.GetType().GetField("dataUpdateCountdown", all)!.GetValue(vc) + " rate " + vc.GetType().GetField("refreshDataRate", all)!.GetValue(vc));
            for (var k = 0; k < 5; k++)
            {
                Planetarium.fetch.time += 0.02;
                world.Tick(0.02);
                _out.WriteLine("vc tick " + k + ": lastUTC " + vc.GetType().GetField("lastUTC", all)!.GetValue(vc) + " countdown " + vc.GetType().GetField("dataUpdateCountdown", all)!.GetValue(vc));
            }
            _out.WriteLine("vc after one tick with countdown 0: lastUTC " + vc.GetType().GetField("lastUTC", all)!.GetValue(vc) + "; go active " + vessel.gameObject.activeInHierarchy);
            _out.WriteLine("vc enabled " + vc.enabled + "; active vessel " + (FlightGlobals.ActiveVessel == vessel) + "; flight " + HighLogic.LoadedSceneIsFlight
                + "; its vessel " + (((VesselModule)vc).vessel == vessel) + " null " + (((VesselModule)vc).vessel == null) + "; time " + Planetarium.fetch.time + " / " + Planetarium.GetUniversalTime());
            try
            {
                vc.GetType().GetMethod("Update", all)!.Invoke(vc, null);
                _out.WriteLine("vc Update by hand: lastUTC " + vc.GetType().GetField("lastUTC", all)!.GetValue(vc) + " timeToUpdate " + vc.GetType().GetField("timeToUpdate", all)!.GetValue(vc));
                foreach (var step in new[] { "UpdateVariables", "FetchPerPartData", "FetchPerModuleData", "FetchAltitudes", "FetchVesselData", "FetchTargetData" })
                    try
                    {
                        vc.GetType().GetMethod(step, all)!.Invoke(vc, null);
                        _out.WriteLine("vc " + step + " ok");
                    }
                    catch (System.Reflection.TargetInvocationException e)
                    {
                        var f0 = new System.Diagnostics.StackTrace(e.InnerException!).GetFrame(0)!;
                        _out.WriteLine("vc " + step + " threw " + e.InnerException!.GetType().Name + " in " + f0.GetMethod()!.Name + " @IL " + f0.GetILOffset() + ": "
                            + NativeLoadCensus.MemberBefore(f0.GetMethod()!, f0.GetILOffset()));
                    }
                _out.WriteLine("vc Update by hand: lastUTC " + vc.GetType().GetField("lastUTC", all)!.GetValue(vc));
            }
            catch (System.Reflection.TargetInvocationException e)
            {
                _out.WriteLine("vc Update threw " + e.InnerException);
            }
        }
        // Plan 1639: the mod learnt the system's resources (its SYSR_ names, from its loader's instance post-load routine) and the player reads as in the pod.
        var glob = computer.Assembly.GetType("JSI.RPMGlobals")!;
        var sysr = ((System.Collections.ICollection)glob.GetField("systemNamedResources", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!.GetValue(null)!).Count;
        var inPod = computer.Assembly.GetType("JSI.JUtil")!.GetMethod("UserIsInPod", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, new object[] { part });
        var first = space!.props.SelectMany(x => x.internalModules).First(m => m.GetType().Name == "RasterPropMonitor");
        string State(string n) => first.GetType().GetField(n, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(first)?.ToString() ?? "?";
        _out.WriteLine($"system resources known {sysr}; user in pod {inPod}; screen depleted {State("resourceDepleted")}, first frame {State("firstRenderComplete")}");
        Assert.True(sysr > 0);
        Assert.Equal(true, inPod);

        var modules = space!.props.SelectMany(x => x.internalModules).ToList();
        _out.WriteLine($"props {space.props.Count}, with a model {space.props.Count(x => x.hasModel)}; modules {modules.Count}");
        foreach (var g in modules.GroupBy(m => m.GetType().FullName).OrderByDescending(g => g.Count()))
            _out.WriteLine($"module {g.Key} x{g.Count()}");
        var screens = 0;
        foreach (var m in modules.Where(m => m.GetType().Name == "RasterPropMonitor"))
            foreach (var f in m.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
                if (f.FieldType == typeof(UnityEngine.RenderTexture) && f.GetValue(m) is UnityEngine.RenderTexture rt)
                {
                    screens++;
                    _out.WriteLine($"screen {m.internalProp.propName}: {f.Name} {rt.width}x{rt.height}");
                }
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        foreach (var l in located.Distinct())
            _out.WriteLine("located: " + l);
        _out.WriteLine($"exceptions: {exceptions.Count}; screens with a render texture {screens}");
        Assert.Equal(77, space.props.Count);
        Assert.Equal(77, space.props.Count(x => x.hasModel));
        Assert.Equal(261, modules.Count);
        Assert.Equal(8, screens); // each screen module made its 640 x 640 render texture
        Assert.Empty(exceptions);

        // Plan 1644: the first frame. The screen has power, has drawn, and its texture holds the picture (the clear, then its text through the font).
        Assert.Equal("False", State("resourceDepleted"));
        Assert.Equal("True", State("firstRenderComplete"));
        var tex = (UnityEngine.RenderTexture)first.GetType().GetField("screenTexture", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!.GetValue(first)!;
        var px = tex.PeriapsisPixels;
        var background = px[0];
        var lit = px.Count(c => Math.Abs(c.r - background.r) + Math.Abs(c.g - background.g) + Math.Abs(c.b - background.b) > 60);
        var colours = px.Select(c => (c.r, c.g, c.b)).Distinct().Count();
        _out.WriteLine($"screen {first.internalProp.propName} {tex.width}x{tex.height}: version {tex.PeriapsisVersion}, background {background.r},{background.g},{background.b}; {lit} of {px.Length} pixels differ from it; {colours} colours; triangles drawn {UnityEngine.SoftRaster.Triangles} of meshes {UnityEngine.SoftRaster.Meshes} ({UnityEngine.SoftRaster.MeshesWithoutTarget} without a target)");
        var page = first.GetType().GetField("activePage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(first);
        _out.WriteLine("active page text: " + page?.GetType().GetProperty("ProcessedText")?.GetValue(page)?.ToString()?.Replace('\n', '|'));
        Assert.True(tex.PeriapsisVersion > 0, "the screen was drawn into");
        // The default page's text is layout tags only (no glyph), so its frame is the clear and the page's background bars. Plan 1647: the handler
        // set-up no longer throws (128 null references before: the module base had no Configure).
        Assert.DoesNotContain(caught, c => c.Contains("InstantiateHandler", StringComparison.Ordinal));
        var png = Path.Combine(CorpusCopy.RunRoot, "periapsis-1644-rpm-screen.png"); // plan 1997: the test temp root, not the system temp (AGENTS)
        var copy = new UnityEngine.Texture2D(tex.width, tex.height);
        copy.SetPixels32(px);
        File.WriteAllBytes(png, UnityEngine.ImageConversion.EncodeToPNG(copy));
        _out.WriteLine("screen picture: " + png);

        // Plan 1647: every page, and a page with text made active through the mod's own page button.
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var pages = ((System.Collections.IEnumerable)first.GetType().GetField("pages", any)!.GetValue(first)!).Cast<object>().ToList();
        string Text(object pg) => pg.GetType().GetProperty("ProcessedText", any)?.GetValue(pg)?.ToString() ?? "";
        string Name(object pg) => pg.GetType().GetField("name", any)?.GetValue(pg)?.ToString() ?? "";
        foreach (var pg in pages)
            _out.WriteLine($"page {Name(pg)}: background {pg.GetType().GetField("background", any)?.GetValue(pg)}; handler {pg.GetType().GetField("backgroundHandlerMethod", any)?.GetValue(pg) is not null}; text letters {Text(pg).Count(char.IsLetter)}");
        foreach (var mi in first.GetType().GetMethods(any).Where(x => x.Name is "PageButtonClick" or "GlobalButtonClick"))
            _out.WriteLine("button method " + mi.Name + "(" + string.Join(",", mi.GetParameters().Select(q => q.ParameterType.Name)) + ")");
        string Raw(object pg) => pg.GetType().GetField("text", any)?.GetValue(pg)?.ToString() ?? "";
        foreach (var pg in pages.Take(6))
            _out.WriteLine($"page {Name(pg)} raw: " + Raw(pg).Replace('\n', '|')[..Math.Min(300, Raw(pg).Length)]);
        foreach (var target in new[] { "menuFlight", "navball" })
        {
            var pg = pages.First(x => Name(x) == target);
            first.GetType().GetMethod("PageButtonClick", any)!.Invoke(first, new[] { pg });
            caught.Clear();
            AppDomain.CurrentDomain.FirstChanceException += FirstChance;
            for (var i = 0; i < 30; i++)
            {
                Planetarium.fetch.time += 0.02;
                world.Tick(0.02);
            }
            AppDomain.CurrentDomain.FirstChanceException -= FirstChance;
            foreach (var g in caught.GroupBy(x => x))
                _out.WriteLine($"  thrown on {target} x{g.Count()}: {g.Key}");
            var shown = first.GetType().GetField("activePage", any)!.GetValue(first);
            var p2 = tex.PeriapsisPixels;
            var bg2 = p2[0];
            var lit2 = p2.Count(c => Math.Abs(c.r - bg2.r) + Math.Abs(c.g - bg2.g) + Math.Abs(c.b - bg2.b) > 60);
            _out.WriteLine($"after clicking {target}: active {Name(shown!)}; text letters {Text(shown!).Count(char.IsLetter)}: {Text(shown!).Replace('\n', '|')[..Math.Min(200, Text(shown!).Length)]}");
            _out.WriteLine($"  version {tex.PeriapsisVersion}; {lit2} of {p2.Length} pixels differ from {bg2.r},{bg2.g},{bg2.b}; triangles {UnityEngine.SoftRaster.Triangles}, meshes {UnityEngine.SoftRaster.Meshes}, blits {UnityEngine.SoftRaster.Blits}");
            var tr = first.GetType().GetField("textRenderer", any)!.GetValue(first);
            if (tr is not null)
            {
                _out.WriteLine($"  text renderer: chars {((System.Collections.ICollection?)tr.GetType().GetField("fontCharacters", any)?.GetValue(tr))?.Count}");
                foreach (var fr in ((System.Collections.IEnumerable)tr.GetType().GetField("fontRenderer", any)!.GetValue(tr)!).Cast<object>())
                {
                    var mesh = fr.GetType().GetField("mesh", any)?.GetValue(fr) as UnityEngine.Mesh;
                    var mat = fr.GetType().GetField("fontMaterial", any)?.GetValue(fr) as UnityEngine.Material;
                    var verts = fr.GetType().GetField("vertices", any)?.GetValue(fr) as System.Collections.ICollection;
                    _out.WriteLine($"  font renderer: mesh verts {mesh?.vertexCount}, list verts {verts?.Count}, material {mat?.shader?.name}, texture {mat?.mainTexture?.width}x{mat?.mainTexture?.height}");
                }
            }
            var c2 = new UnityEngine.Texture2D(tex.width, tex.height);
            c2.SetPixels32(p2);
            File.WriteAllBytes(Path.Combine(Path.GetTempPath(), $"periapsis-1647-rpm-{target}.png"), UnityEngine.ImageConversion.EncodeToPNG(c2));
            if (target == "menuFlight")
            {
                // Plan 1647: the menu page's text is drawn in glyphs from the screen font (a 4-bit palette PNG, now read) over its background
                // texture: the font knows its characters, its mesh has vertices, and the picture is more than one colour.
                Assert.Equal("menuFlight", Name(shown!));
                Assert.True(UnityEngine.SoftRaster.Triangles > 0, "glyph triangles were drawn");
                Assert.True(UnityEngine.SoftRaster.Blits > 0, "the page background was drawn");
                Assert.True(lit2 > 1000, "the picture has content: " + lit2);
            }
        }
    }
}
