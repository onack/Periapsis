// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Corpus-backed tests for <see cref="AtmosphereReader"/> (docs/16-atmosphere-data.md draft 2).
/// These run against the read-only reference install located by <see cref="KspCorpus"/>; when no install
/// is present they return early rather than failing, since the corpus is a machine-local prerequisite.
/// Every assertion below is stated with its denominator — 17 CelestialBody instances, 5 of them
/// atmosphere-bearing — per the project's own standard.
/// </summary>
[Trait("Tier", "Install")]
public class AtmosphereReaderTests
{
    private static IReadOnlyList<AtmosphereSurveyEntry>? Survey()
    {
        var dataDirectory = KspCorpus.KspDataDirectory;
        if (dataDirectory == null)
            return null;

        var sf = SerializedFile.Parse(File.ReadAllBytes(Path.Combine(dataDirectory, "sharedassets9.assets")));
        return AtmosphereReader.Survey(sf);
    }

    /// <summary>
    /// The presence test's exact breakdown: 17 bodies → 5 atmosphere-bearing, 11 with no curve pair at
    /// all (N=0, N2=1), and 1 — <c>Sun</c> — with a populated temperature curve but Unity's default
    /// single-keyframe second curve. Object size is not what separates them: <c>Sun</c>'s object is far
    /// larger than the 11 empty ones and would pass any size heuristic.
    /// </summary>
    [InstallFact]
    public void Survey_SplitsCorpusFiveElevenAndSun()
    {
        var survey = Survey();
        if (survey == null)
            return;

        Assert.Equal(17, survey.Count);

        var bearing = survey.Where(e => e.HasAtmosphere).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "Duna", "Eve", "Jool", "Kerbin", "Laythe" }, bearing);

        var sun = Assert.Single(survey, e => e.Name == "Sun");
        Assert.False(sun.HasAtmosphere);
        Assert.True(sun.TemperatureKeyframeCount > 0,
            "Sun carries a genuinely populated temperature curve — it is N2, not N, that excludes it.");
        Assert.Equal(1, sun.SecondCurveKeyframeCount);
        Assert.Null(sun.Data);

        var trulyEmpty = survey.Where(e => !e.HasAtmosphere && e.Name != "Sun").ToList();
        Assert.Equal(11, trulyEmpty.Count);
        Assert.All(trulyEmpty, e =>
        {
            Assert.Equal(0, e.TemperatureKeyframeCount);
            Assert.Equal(1, e.SecondCurveKeyframeCount);
            Assert.Null(e.Data);
        });
    }

    /// <summary>
    /// docs/16 §4's cross-checked sea-level pressures, to every digit the published sources state.
    /// This is the anchor field: if the group-A/group-B offset split were wrong, none of these would land.
    /// </summary>
    [InstallFact]
    public void SeaLevelPressure_MatchesPublishedFigure_OnEveryAtmosphereBody()
    {
        var survey = Survey();
        if (survey == null)
            return;

        var rows = new (string Body, double KPa, int Offset)[]
        {
            ("Kerbin", 101.325, 400),
            ("Eve", 506.625, 396),
            ("Duna", 6.755, 396),
            ("Jool", 1519.875, 396),
            ("Laythe", 60.795, 400),
        };
        foreach (var (body, expectedKPa, expectedOffset) in rows)
        {
            var data = Assert.Single(survey, e => e.Name == body).Data;
            Assert.NotNull(data);

            // Stored as a double holding a float-precision authored value; compare at float precision.
            Assert.Equal(expectedKPa, data!.SeaLevelPressureKPa, 3);
            Assert.Equal(expectedOffset, data.SeaLevelPressureOffset);
        }
    }

    /// <summary>docs/16 §4.1: three physically coherent compositions across the five bodies.</summary>
    [InstallFact]
    public void Composition_MatchesSpec_OnEveryAtmosphereBody()
    {
        var survey = Survey();
        if (survey == null)
            return;

        var rows = new (string Body, double MolarMass, double Gamma)[]
        {
            ("Kerbin", 0.0289644, 1.4),
            ("Laythe", 0.0289644, 1.4),
            ("Eve", 0.043, 1.2),
            ("Duna", 0.043, 1.2),
            ("Jool", 0.0022, 1.43),
        };
        foreach (var (body, molarMass, gamma) in rows)
        {
            var data = Assert.Single(survey, e => e.Name == body).Data;
            Assert.NotNull(data);
            Assert.Equal(molarMass, data!.MeanMolarMass, 7);
            Assert.Equal(gamma, data.AdiabaticIndex, 5);
        }
    }

    /// <summary>docs/16 §3.3: keyframe counts, sea-level temperature and atmosphere depth, all five bodies.</summary>
    [InstallTheory]
    [InlineData("Kerbin", 9, 288.15, 70000f)]
    [InlineData("Eve", 6, 420.0, 90000f)]
    [InlineData("Jool", 7, 200.0, 200000f)]
    public void TemperatureCurve_MatchesSpecShape(string body, int keyframeCount, double seaLevelT, float depth)
    {
        var survey = Survey();
        if (survey == null)
            return;

        var data = Assert.Single(survey, e => e.Name == body).Data;
        Assert.NotNull(data);

        Assert.Equal(keyframeCount, data!.TemperatureCurve.Count);
        Assert.Equal(seaLevelT, data.SeaLevelTemperatureK, 3);
        Assert.Equal(depth, data.AtmosphereDepthMetres);

        // docs/16 §3.3: the curve's last keyframe time and the standalone atmosphereDepth field agree.
        Assert.Equal(depth, data.TemperatureCurve[^1].Time);

        // docs/16 §3.1: the weight fields are the constants that made the 28-byte stride visible.
        Assert.All(data.TemperatureCurve, k =>
        {
            Assert.Equal(0, k.WeightedMode);
            Assert.Equal(1f / 3f, k.InWeight, 6);
            Assert.Equal(1f / 3f, k.OutWeight, 6);
        });

        // docs/16 §3.1: exact consumption — the trailer lands on Unity's documented defaults.
        Assert.Equal(2, data.PreInfinity);
        Assert.Equal(2, data.PostInfinity);
        Assert.Equal(4, data.RotationOrder);
        Assert.Equal(0, data.CurveTrailingInt);

        // docs/16 §6 question 2: the six leading int32s are constant across the corpus.
        Assert.Equal(new[] { 0, 0, 0, 0, 1, 0 }, data.LeadingInts);
    }

    /// <summary>docs/16 §3.2's full home-body table, altitude and temperature, keyframe by keyframe.</summary>
    [InstallFact]
    public void HomeBody_ReproducesSpecTable()
    {
        var survey = Survey();
        if (survey == null)
            return;

        var data = Assert.Single(survey, e => e.Name == "Kerbin").Data;
        Assert.NotNull(data);

        var expected = new (float Altitude, float Temperature)[]
        {
            (0f, 288.15f),
            (8815.22f, 216.65f),
            (16050.39f, 216.65f),
            (25729.23f, 228.65f),
            (37879.44f, 270.65f),
            (41129.24f, 270.65f),
            (57440.13f, 214.65f),
            (68797.88f, 186.946f),
            (70000f, 186.946f),
        };

        Assert.Equal(expected.Length, data!.TemperatureCurve.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Altitude, data.TemperatureCurve[i].Time, 2);
            Assert.Equal(expected[i].Temperature, data.TemperatureCurve[i].Value, 3);
        }
    }

    /// <summary>
    /// The second curve is read for byte-consistency only. docs/16 §5 draft 2's narrowing is the
    /// observable fact asserted here: all five bodies' second curve ends at exactly <c>time = 90</c>,
    /// independently of <c>atmosphereDepth</c> — which is what refutes "keyed by altitude in metres".
    /// No claim is made about what the curve means.
    /// </summary>
    [InstallFact]
    public void SecondCurve_EndsAtNinetyOnAllFiveBodies()
    {
        var survey = Survey();
        if (survey == null)
            return;

        var bearing = survey.Where(e => e.HasAtmosphere).ToList();
        Assert.Equal(5, bearing.Count);
        Assert.All(bearing, e =>
        {
            var second = e.Data!.SecondCurve;
            Assert.True(second.Count > 1);
            Assert.Equal(0f, second[0].Time);
            Assert.Equal(90f, second[^1].Time);
        });
    }

    /// <summary>
    /// docs/16 §5.5: the eighth <c>AnimationCurve</c> is a stored pressure profile. Keyframe counts, the domain
    /// (0 … <c>atmosphereDepth</c>), the final value 0, strictly increasing times and non-increasing values hold
    /// on 5 of 5 bodies; <c>value[0]</c> equals the scalar sea-level pressure on 4 of 5, with <c>Jool</c> at
    /// exactly 10/3 of it (§6 Q7, unexplained).
    /// </summary>
    [InstallTheory]
    [InlineData("Kerbin", 21, 101.325, 70000f)]
    [InlineData("Eve", 9, 506.625, 90000f)]
    [InlineData("Jool", 7, 5066.25, 200000f)]
    public void PressureCurve_MatchesSpecShape(string body, int keyframeCount, double firstValueKPa, float depth)
    {
        var survey = Survey();
        if (survey == null)
            return;

        var data = Assert.Single(survey, e => e.Name == body).Data;
        Assert.NotNull(data);
        var curve = data!.PressureCurve;
        Assert.NotNull(curve);

        Assert.Equal(keyframeCount, curve!.Count);
        Assert.Equal(0f, curve[0].Time);
        Assert.Equal(depth, curve[^1].Time);
        Assert.Equal(firstValueKPa, curve[0].Value, 3);
        Assert.Equal(0f, curve[^1].Value);

        for (var i = 1; i < curve.Count; i++)
        {
            Assert.True(curve[i].Time > curve[i - 1].Time, $"{body}: times not strictly increasing at {i}");
            Assert.True(curve[i].Value <= curve[i - 1].Value, $"{body}: value rose at {i}");
        }

        Assert.All(curve, k =>
        {
            Assert.Equal(0, k.WeightedMode);
            Assert.Equal(1f / 3f, k.InWeight, 6);
            Assert.Equal(1f / 3f, k.OutWeight, 6);
        });

        var shared = data.PressureCurveKeyframes();
        Assert.NotNull(shared);
        Assert.Equal(keyframeCount, shared!.Count);
    }

    /// <summary>docs/16 §5.5: `Kerbin`'s curve, keyframe by keyframe on altitude and pressure (the full table).</summary>
    [InstallFact]
    public void HomeBody_PressureCurve_ReproducesSpecTable()
    {
        var survey = Survey();
        if (survey == null)
            return;

        var curve = Assert.Single(survey, e => e.Name == "Kerbin").Data!.PressureCurve!;
        var expected = new (double H, double P)[]
        {
            (0, 101.325), (1241.03, 84.0292), (2439.59, 69.6814), (3597.11, 57.78), (4714.94, 47.9086),
            (5794.41, 39.7215), (6836.79, 32.9317), (7843.33, 27.3011), (8815.22, 22.6321), (10786.42, 15.3684),
            (12101.40, 11.8731), (13417.05, 9.1728), (16678.47, 4.84226), (21143.10, 2.0501),
            (26977.92, 0.690593), (33593.82, 0.220173), (42081.87, 0.0576847), (49312.13, 0.0175379),
            (56669.95, 0.00459182), (62300.84, 0.00149707), (70000, 0),
        };

        Assert.Equal(expected.Length, curve.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].H, curve[i].Time, tolerance: 0.01);
            Assert.Equal(expected[i].P, curve[i].Value, tolerance: Math.Max(expected[i].P * 1e-5, 1e-9));
        }
    }

    /// <summary>The scalar and the curve agree at altitude zero on four bodies; `Jool` is 10/3 (docs/16 §6 Q7).</summary>
    [InstallFact]
    public void PressureCurve_StartsAtScalarSeaLevelPressure_ExceptJool()
    {
        var survey = Survey();
        if (survey == null)
            return;

        foreach (var entry in survey.Where(e => e.HasAtmosphere))
        {
            var data = entry.Data!;
            var ratio = data.PressureCurve![0].Value / data.SeaLevelPressureKPa;
            Assert.Equal(entry.Name == "Jool" ? 10.0 / 3.0 : 1.0, ratio, 4);
        }
    }
}
