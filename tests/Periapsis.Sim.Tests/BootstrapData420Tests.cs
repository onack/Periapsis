// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 420: the install-wide reads of a session bootstrap run on threads of their own (<see cref="BootstrapData"/>), the part models' ladders, hatches and RCS directions are read ahead
/// (<see cref="PartModelData"/>) and the models they share are extracted once (<see cref="ModelExtractCache"/>). None of that may change what a session is made of: the same install read
/// serially and at once must give the same catalogues, the same maps and the same session. The install-backed tests return early without one (the convention of the other bootstrap tests).
/// </summary>
[Trait("Tier", "Install")]
[Collection(SerialCollection.Name)] // reads the static ModelExtractCache's count, which every session being built changes
public class BootstrapData420Tests
{
    private static string? Root => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    private static string? KerbalX()
    {
        if (Root is not { } root)
            return null;
        var craft = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft");
        return File.Exists(craft) ? craft : null;
    }

    [InstallFact]
    public void Data_read_at_once_equals_data_read_one_after_another()
    {
        if (Root is not { } root)
            return;
        var serial = BootstrapData.Fresh(root, parallel: false);
        var parallel = BootstrapData.Fresh(root, parallel: true);
        Assert.False(serial.IsParallel);
        Assert.True(parallel.IsParallel);

        Assert.Equal(serial.Bodies.Value!.ConfigText, parallel.Bodies.Value!.ConfigText);
        Assert.Equal(serial.Bodies.Value.Bodies.Count, parallel.Bodies.Value.Bodies.Count);
        Assert.Equal(serial.Parts.Value!.Parts.Count, parallel.Parts.Value!.Parts.Count);
        Assert.Equal(serial.Parts.Value.Parts.Select(p => p.JoinKey), parallel.Parts.Value.Parts.Select(p => p.JoinKey));
        Assert.Equal(serial.Densities.Value!.OrderBy(kv => kv.Key), parallel.Densities.Value!.OrderBy(kv => kv.Key));
        Assert.Equal(serial.UnitCosts.Value!.OrderBy(kv => kv.Key), parallel.UnitCosts.Value!.OrderBy(kv => kv.Key));
        Assert.NotNull(serial.Physics.Value);
        Assert.NotNull(parallel.Physics.Value);
        Assert.Equal(serial.DragCubes.Value!.Parts.Count, parallel.DragCubes.Value!.Parts.Count);
        Assert.Equal(serial.Localization.Value is null, parallel.Localization.Value is null);
        var sd = serial.DefinitionsRead.Value!;
        var pd = parallel.DefinitionsRead.Value!;
        Assert.Equal(sd.TechTree!.EdgeCount, pd.TechTree!.EdgeCount);
        Assert.Equal(sd.TechTree.All.Select(n => n.Id), pd.TechTree.All.Select(n => n.Id));
        Assert.Equal(sd.BodyScience!.Keys.OrderBy(k => k), pd.BodyScience!.Keys.OrderBy(k => k));
        Assert.NotNull(pd.Experiments);
        Assert.NotNull(pd.Traits);
        Assert.Equal(serial.SurfaceObjects?.Count, parallel.SurfaceObjects?.Count);
        // Nothing but the surface objects (read on first use) and the part models (parallel data only) differs in kind.
        Assert.Null(serial.PartModels);
        Assert.NotNull(parallel.PartModels);
    }

    [InstallFact]
    public void A_session_from_preloaded_data_equals_one_from_serial_reads()
    {
        if (Root is not { } root || KerbalX() is not { } craft)
            return;
        // The same elevation catalogue for both: parsing it is the slow part and it is not what is under test.
        var elevation = BodyElevationCatalogForTests.Shared(root);
        FlightSessionBootstrapResult Build(BootstrapData? data) => FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = craft, SpawnOnPad = true, ElevationCatalog = elevation, Data = data,
        });
        var serial = Build(null);
        var parallel = Build(BootstrapData.Fresh(root, parallel: true));

        Assert.Equal(serial.PartCatalogue!.Parts.Count, parallel.PartCatalogue!.Parts.Count);
        Assert.Equal(serial.StockBodiesConfigText, parallel.StockBodiesConfigText);
        Assert.Equal(serial.Session.World.Vessels.Count, parallel.Session.World.Vessels.Count);
        Assert.Equal(serial.Session.World.Vessels[0].AssemblyParts!.Count, parallel.Session.World.Vessels[0].AssemblyParts!.Count);
        Assert.Equal(serial.Session.LaddersByPartName!.Keys.OrderBy(k => k, StringComparer.Ordinal), parallel.Session.LaddersByPartName!.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(serial.Session.AirlocksByPartName!.Keys.OrderBy(k => k, StringComparer.Ordinal), parallel.Session.AirlocksByPartName!.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(serial.Session.RcsResolutionFailure, parallel.Session.RcsResolutionFailure);
        Assert.Equal(serial.Session.TechTree!.EdgeCount, parallel.Session.TechTree!.EdgeCount);
        Assert.NotNull(parallel.Session.ScienceExperiments);
        Assert.NotNull(parallel.Session.CrewTraitCatalogue);
        Assert.NotNull(parallel.Session.ResourceAbundance);
        Assert.NotNull(parallel.Session.ResourceUnitCosts);
        Assert.Equal(serial.Session.PadBodyFixedPosition, parallel.Session.PadBodyFixedPosition);
    }

    [InstallFact]
    public void Preload_is_kept_and_shared_until_reset()
    {
        if (Root is not { } root)
            return;
        BootstrapData.Reset();
        Assert.False(BootstrapData.IsPreloaded(root));
        var first = BootstrapData.Preload(root);
        Assert.True(BootstrapData.IsPreloaded(root));
        Assert.Same(first, BootstrapData.Preload(root));
        BootstrapData.Reset();
        Assert.False(BootstrapData.IsPreloaded(root));
    }

    [InstallFact]
    public void The_extract_cache_shares_one_extraction_while_a_build_runs_and_forgets_it_after()
    {
        if (Root is not { } root)
            return;
        var path = Path.Combine(root, "GameData", "Squad", "Parts", "Command", "mk1pod_v2", "Mk1Pod_v2.mu");
        if (!File.Exists(path))
            return;
        Assert.Equal(0, ModelExtractCache.Count);
        // Outside a build nothing is kept: two reads, two objects, an empty cache.
        var plainA = ModelExtractCache.ExtractFile(path);
        var plainB = ModelExtractCache.ExtractFile(path);
        Assert.NotSame(plainA, plainB);
        Assert.Equal(0, ModelExtractCache.Count);

        ModelExtractCache.Begin();
        try
        {
            var a = ModelExtractCache.ExtractFile(path);
            var b = ModelExtractCache.ExtractFile(path);
            Assert.Same(a, b);
            Assert.True(ModelExtractCache.Count >= 1);
            // Two builds at once share it; the first to finish does not empty it under the other.
            ModelExtractCache.Begin();
            ModelExtractCache.End();
            Assert.Same(a, ModelExtractCache.ExtractFile(path));
        }
        finally
        {
            ModelExtractCache.End();
        }
        Assert.Equal(0, ModelExtractCache.Count);

        // Merged from The_extract_cache_reads_a_model_that_changed_on_disk_again: the same bytes under a later write time are a different file, read again.
        var source = Root is { } r ? Path.Combine(r, "GameData", "Squad", "Parts", "Command", "mk1pod_v2", "Mk1Pod_v2.mu") : null;
        if (source is null || !File.Exists(source))
            return;
        var copy = Path.Combine(TestTemp.Root, "periapsis-extract-" + Guid.NewGuid().ToString("N") + ".mu");
        File.Copy(source, copy);
        try
        {
            ModelExtractCache.Begin();
            try
            {
                var first = ModelExtractCache.ExtractFile(copy);
                File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(copy).AddMinutes(5));
                var second = ModelExtractCache.ExtractFile(copy);
                Assert.NotSame(first, second);
            }
            finally
            {
                ModelExtractCache.End();
            }
        }
        finally
        {
            File.Delete(copy);
        }
    }

    private static void AssertSameSolarTable(IReadOnlyDictionary<string, SolarPanelEntry> expected, IReadOnlyDictionary<string, SolarPanelEntry> actual)
    {
        Assert.Equal(expected.Keys.OrderBy(k => k, StringComparer.Ordinal), actual.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (name, entry) in expected)
        {
            var other = actual[name];
            Assert.Equal(entry.GenerationRate, other.GenerationRate);
            Assert.Equal(entry.IsDeployable, other.IsDeployable);
            Assert.Equal(entry.IsTracking, other.IsTracking);
            Assert.Equal(entry.IsRetractable, other.IsRetractable);
            Assert.Equal(entry.PivotPoint, other.PivotPoint);
            Assert.Equal(entry.PanelForwards ?? Array.Empty<(double, double, double)>(), other.PanelForwards ?? Array.Empty<(double, double, double)>());
            Assert.Equal(entry.SunSamples ?? Array.Empty<(double, double, double)>(), other.SunSamples ?? Array.Empty<(double, double, double)>());
        }
    }

    /// <summary>
    /// Plan 2095: the solar panel table (fans and surfaces) and the deployed hulls the preload reads beside the other model reads are what the session built serially after the catalogue.
    /// Merged with Part_models_read_at_once_equal_those_read_one_after_another: the ladders, airlocks and RCS of the serial and the parallel model reads also agree.
    /// </summary>
    [InstallFact]
    public void Deployable_geometry_read_ahead_equals_the_serial_build()
    {
        if (Root is not { } root)
            return;
        var parts = BootstrapData.Fresh(root, parallel: false).Parts.Value!.Parts;
        var solar = SolarPanelData.BuildByPartName(parts);
        solar = PanelTransformFan.WithFans(solar, parts, root);
        solar = SunCatcherSurface.WithSurfaces(solar, parts, root, DeployedSurfacePose.Of);
        var hulls = PartHullPoints.BuildDeployed(parts.Where(part => DeployAnimationData.TryParse(part, out _)).ToList(), root, DeployedSurfacePose.Of);
        Assert.NotEmpty(hulls);

        var serialModels = PartModelData.Build(parts, root, parallel: false);
        var parallelModels = PartModelData.Build(parts, root, parallel: true);
        foreach (var models in new[] { serialModels, parallelModels })
        {
            Assert.NotNull(models.SolarPanels);
            Assert.NotNull(models.DeployedHulls);
            AssertSameSolarTable(solar, models.SolarPanels!);
            Assert.Equal(hulls.Keys.OrderBy(k => k, StringComparer.Ordinal), models.DeployedHulls!.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (var (name, points) in hulls)
                Assert.Equal(points, models.DeployedHulls[name]);
        }

        var serial = serialModels;
        var parallel = parallelModels;
        Assert.NotNull(serial.Ladders);
        Assert.Equal(serial.Ladders!.Keys.OrderBy(k => k, StringComparer.Ordinal), parallel.Ladders!.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (name, ladders) in serial.Ladders)
        {
            Assert.Equal(ladders.Boxes.Count, parallel.Ladders[name].Boxes.Count);
            for (var i = 0; i < ladders.Boxes.Count; i++)
                Assert.Equal(ladders.Boxes[i], parallel.Ladders[name].Boxes[i]);
        }
        Assert.Equal(serial.Airlocks!.Keys.OrderBy(k => k, StringComparer.Ordinal), parallel.Airlocks!.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (name, airlock) in serial.Airlocks)
            Assert.Equal(airlock, parallel.Airlocks[name]);
        Assert.Equal(serial.Rcs!.Count, parallel.Rcs!.Count);
        foreach (var (name, entry) in serial.Rcs)
            Assert.Equal(entry.Directions?.Count, parallel.Rcs[name].Directions?.Count);
        Assert.Equal(serial.RcsFailure, parallel.RcsFailure);
        // The stock install has ladders and hatches: a read that found none would be a broken comparison.
        Assert.True(serial.Ladders.Count >= 20);
        Assert.True(serial.Airlocks.Count >= 10);
    }

    /// <summary>Plan 2095: the sampler built on the read-ahead thread answers as the one built on first use.</summary>
    [InstallFact]
    public void An_elevation_catalogue_read_with_its_sampler_answers_as_one_whose_sampler_is_built_on_use()
    {
        if (Root is not { } root)
            return;
        var lazy = Periapsis.Data.Scene.BodyElevationCatalog.Load(root);
        var ahead = ElevationPrefetch.LoadWithSampler(root, null, null);
        Assert.NotNull(lazy);
        Assert.NotNull(ahead);
        var a = lazy!.Sampler;
        var b = ahead!.Sampler;
        Assert.Same(b, ahead.Sampler);
        var rng = new Random(2095);
        var compared = 0;
        foreach (var bodyId in new[] { 4, 5, 7, 9, 15, 16 })
        {
            for (var i = 0; i < 400; i++)
            {
                var lat = (rng.NextDouble() - 0.5) * System.Math.PI;
                var lon = (rng.NextDouble() - 0.5) * 2 * System.Math.PI;
                var okA = a.TryGetElevationMetres(bodyId, lat, lon, out var heightA);
                var okB = b.TryGetElevationMetres(bodyId, lat, lon, out var heightB);
                Assert.Equal(okA, okB);
                Assert.Equal(heightA, heightB);
                compared++;
            }
        }
        Assert.Equal(2400, compared);
    }

    /// <summary>Plan 2095: a replay hands the informational lines over in one call, in order, then the warnings one by one.</summary>
    [Fact]
    public void A_replay_batches_the_infos_into_one_call_and_keeps_every_line_and_warning()
    {
        var read = new BootstrapRead<string>("x", new[] { "a", "b", "c" }, new[] { "w1", "w2" }, null);
        var infos = new List<string>();
        var warns = new List<string>();
        read.Replay(infos.Add, warns.Add);
        Assert.Equal(new[] { "a\nb\nc" }, infos);
        Assert.Equal(new[] { "w1", "w2" }, warns);

        infos.Clear();
        warns.Clear();
        new BootstrapRead<string>("x", new[] { "only" }, Array.Empty<string>(), null).Replay(infos.Add, warns.Add);
        Assert.Equal(new[] { "only" }, infos);
        Assert.Empty(warns);

        infos.Clear();
        new BootstrapRead<string>("x", Array.Empty<string>(), Array.Empty<string>(), null).Replay(infos.Add, warns.Add);
        Assert.Empty(infos);
    }

    [InstallFact]
    public void A_read_that_fails_is_reported_not_thrown_until_asked_for()
    {
        // An install root with no GameData and no data directory: the reads fail or find nothing, and each says so in its own result.
        var empty = Path.Combine(TestTemp.Root, "periapsis-nodata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(empty);
        try
        {
            var data = BootstrapData.Fresh(empty, parallel: true);
            Assert.Null(data.Bodies.Value);
            Assert.NotNull(data.Bodies.Error);
            Assert.Null(data.Parts.Value);
            Assert.Contains(data.Parts.Warnings, w => w.Contains("GameData not found", StringComparison.Ordinal));
            Assert.Null(data.Physics.Value);
            Assert.Single(data.Physics.Warnings);
            Assert.Null(data.PartModels);
            Assert.ThrowsAny<Exception>(() => data.Bodies.OrThrow());
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }
}

/// <summary>One elevation catalogue per test run (its parse is the slow part of a session build).</summary>
internal static class BodyElevationCatalogForTests
{
    private static Periapsis.Data.Scene.BodyElevationCatalog? _shared;
    private static readonly object Gate = new();

    public static Periapsis.Data.Scene.BodyElevationCatalog? Shared(string root)
    {
        lock (Gate)
            return _shared ??= Periapsis.Data.Scene.BodyElevationCatalog.Load(root);
    }
}
