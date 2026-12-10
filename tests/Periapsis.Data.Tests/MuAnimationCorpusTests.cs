// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Model;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 054: every tag-2 animation chunk in the install decodes. The oracle is the structural walker
/// (<see cref="MuReader"/>), which consumes whole files byte-exact; the extractor's decode must find
/// the same number of chunks in every such file, with finite keys in time order.
/// </summary>
[Trait("Tier", "Install")]
public class MuAnimationCorpusTests
{
    private readonly ITestOutputHelper _out;
    public MuAnimationCorpusTests(ITestOutputHelper o) => _out = o;

    [InstallFact]
    public void Every_tag2_chunk_decodes_on_the_install()
    {
        var root = KspCorpus.InstallRootRequired;

        var files = Directory.GetFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories);
        int byteExact = 0, filesWithAnim = 0, chunks = 0, clips = 0, curves = 0, keys = 0;
        var failures = new System.Collections.Generic.List<string>();

        foreach (var f in files)
        {
            var walk = MuReader.ReadFile(f);
            if (!walk.ByteExact)
                continue;
            byteExact++;

            ModelExtract extract;
            try { extract = InstallCache.MuExtract(f); }
            catch (System.Exception ex) { failures.Add($"{Path.GetFileName(f)}: {ex.Message}"); continue; }

            if (extract.Animations.Count != walk.AnimationCount)
                failures.Add($"{Path.GetFileName(f)}: extractor {extract.Animations.Count} vs walker {walk.AnimationCount} chunks");
            if (walk.AnimationCount > 0) filesWithAnim++;
            chunks += extract.Animations.Count;

            foreach (var clip in extract.Animations.SelectMany(a => a.Clips))
            {
                clips++;
                foreach (var curve in clip.Curves)
                {
                    curves++;
                    keys += curve.Keys.Count;
                    for (var i = 0; i < curve.Keys.Count; i++)
                    {
                        var k = curve.Keys[i];
                        if (!float.IsFinite(k.Time) || !float.IsFinite(k.Value)
                            || (i > 0 && k.Time < curve.Keys[i - 1].Time))
                        {
                            failures.Add($"{Path.GetFileName(f)}: {clip.Name}/{curve.TargetPath}/{curve.Property} key {i} bad");
                            break;
                        }
                    }
                }
            }
        }

        _out.WriteLine($"{files.Length} .mu files, {byteExact} byte-exact under the walker");
        _out.WriteLine($"{filesWithAnim} files with tag 2: {chunks} chunks, {clips} clips, {curves} curves, {keys} keys");
        _out.WriteLine($"{failures.Count} failures");
        foreach (var x in failures.Take(20)) _out.WriteLine("  " + x);
        Assert.Empty(failures);
        Assert.True(chunks > 0, "the install has animated models; zero chunks means the decode is not wired");

        // Plan 054: shader index 9 decodes as main texture, normal map and cutoff (docs/02 §7.2). The
        // install has one such material; its texture indices must be in the file's table.
        int found = 0;
        foreach (var f in files)
        {
            if (!MuReader.ReadFile(f).ByteExact) continue;
            var m = InstallCache.MuExtract(f);
            foreach (var mat in m.Materials.Where(x => x.ShaderIndex == 9))
            {
                found++;
                var cutoff = mat.Properties.Single(p => p.Name == "_Cutoff").Floats![0];
                _out.WriteLine($"{Path.GetFileName(Path.GetDirectoryName(f))}/{mat.Name}: main={mat.MainTexIndex} cutoff={cutoff}");
                Assert.InRange(mat.MainTexIndex ?? -1, 0, m.TextureRefs.Count - 1);
                Assert.InRange(mat.Properties.Single(p => p.Name == "_BumpMap").TextureIndex ?? -1, 0, m.TextureRefs.Count - 1);
                Assert.InRange(cutoff, 0f, 1f);
            }
        }
        _out.WriteLine($"index-9 materials: {found}");
        Assert.True(found > 0);
    }
}
