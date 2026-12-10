// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the facility divergence report and skinned mesh renderer (docs/17 §7.2, §14 §7.19.9).
/// </summary>
[Trait("Tier", "Install")]
public class FacilityDivergenceTests
{
    // DemoFreePlaySession.StockPad* (sim/Presentation/DemoFreePlaySession.cs), duplicated here rather than
    // referenced because Periapsis.Data.Tests does not depend on Periapsis.Sim — these are the actual
    // hand-transcribed constants the divergence report exists to check, not placeholders.
    private const double StockPadLatitudeDegrees = -0.096910;
    private const double StockPadLongitudeDegrees = -74.557674;
    private const double StockPadHeightAbovePlateauMetres = 24.835;

    [InstallFact]
    public void DivergenceReport_SeparationIsSaneAgainstRealStockConstants()
    {
        // Regression guard for the SceneStaticObjectPlacement magnitude-band bug: with the wrong band
        // (mag < 10000, rather than docs/17 §3.1's 1e4..1e7), the site instance found was not KSC at all
        // and produced a ~1,362 km separation — bigger than the home body's own radius. With the correct
        // band the measured separation against the real StockPad* constants is ~447 m. Assert an order-of-
        // magnitude ceiling well below the old bug's result, not the exact figure (docs/00 decision 10:
        // coordinates are measured, not asserted against a copied number).
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var bytes = File.ReadAllBytes(path);
        var sf = SerializedFile.Parse(bytes);

        // The divergence report can be built from the 0C1973EC direction vector.
        var report = FacilityDivergenceReport.Build(
            sf, 600000.0, StockPadLatitudeDegrees, StockPadLongitudeDegrees, StockPadHeightAbovePlateauMetres);
        Assert.NotNull(report);

        Assert.True(double.IsFinite(report.SeparationMetres));
        Assert.True(report.SeparationMetres >= 0);
        Assert.True(report.SeparationMetres < 50_000,
            $"separation {report.SeparationMetres} m is an order of magnitude too large — " +
            "the site instance found is probably not KSC (see the magnitude-band bug this guards against)");
    }

    [InstallFact]
    public void StaticObjectPlacement_MagnitudeBandMatchesSpec()
    {
        // docs/17 §3.1's oracle: a real surface direction vector's magnitude lands in [1e4, 1e7] metres
        // (it is a planetary-radius-scale position, not a small unit vector). KSC's own vector,
        // (157000, -1000, -570000), has magnitude 591,227.5 and must be found by name.
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var bytes = File.ReadAllBytes(path);
        var sf = SerializedFile.Parse(bytes);

        var placements = SceneStaticObjectPlacement.ReadAll(sf);
        var ksc = placements.FirstOrDefault(p => p.Name == "KSC" && p.DirectionVector.HasValue);
        Assert.NotNull(ksc);

        var v = ksc!.DirectionVector!.Value;
        double mag = Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y + (double)v.Z * v.Z);
        Assert.InRange(mag, 1e4, 1e7);
    }

    [InstallFact]
    public void SkinnedMeshRenderer_Found()
    {
        // SkinnedMeshRenderer (classId 137) objects exist in the corpus (docs/14 §7.19.9).
        // The 12 facility ones are in sharedassets9.assets.
        // Note: the full parse requires the Renderer shared prefix which is not yet implemented.
        // classId 137 (SkinnedMeshRenderer) objects exist in the corpus; this just confirms the objects are present.
        var dataDir = KspCorpus.KspDataDirectoryRequired;

        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var bytes = File.ReadAllBytes(path);
        var sf = SerializedFile.Parse(bytes);

        int total = 0;
        foreach (var (obj, _) in sf.EnumerateByClassId(137))
            total++;

        // There should be at least 12 classId 137 objects (the facility cohort)
        Assert.True(total >= 12, $"expected >=12 classId 137 objects, got {total}");
    }
}
