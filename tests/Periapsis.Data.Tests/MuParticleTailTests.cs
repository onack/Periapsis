// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Model;

namespace Periapsis.Data.Tests;

/// <summary>
/// Every stock .mu file is byte-exact (702 of 702) after the emitter, close-marker and box-collider (tag 6) rules. The residual
/// decouplerRadialHDM/model.mu was the walker not reading tag 6 (plan 1401); the first version of this test named it
/// "decouplerRadialHDM.mu", a file name that does not exist (every stock model is model.mu), so it failed from the start.
/// </summary>
[Trait("Tier", "Install")]
public class MuStockExactnessTests
{
    [InstallFact]
    public void Stock_models_are_all_byte_exact()
    {
        var root = KspCorpus.InstallRootRequired;
        var files = Directory.GetFiles(Path.Combine(root, "GameData"), "*.mu", SearchOption.AllDirectories);
        var failed = files.Select(f => (Path: f, Result: MuReader.ReadFile(f))).Where(x => !x.Result.ByteExact)
            .Select(x => $"{Path.GetRelativePath(root, x.Path).Replace('\\', '/')} ({x.Result.Error})").ToList();
        Assert.True(failed.Count == 0, $"{failed.Count} of {files.Length} failed: {string.Join("; ", failed)}");
    }
}

/// <summary>
/// docs/02 §8.8.4 and §8.9.1 (plan 1389): the particle emitter chunk is 294 bytes with its tag (not 298), so a model that ends its
/// object tree with an emitter and goes straight to the material table reads exactly; and tag 1 closes an object, so a long run of
/// siblings is not a deep tree.
/// </summary>
public class MuParticleTailTests
{
    private static void Str(BinaryWriter w, string s)
    {
        w.Write((byte)s.Length);
        w.Write(Encoding.ASCII.GetBytes(s));
    }

    private static void Header(BinaryWriter w)
    {
        w.Write(MuReader.Magic);
        w.Write(4u);
        Str(w, "Fx");
    }

    private static void ObjectStart(BinaryWriter w, string name)
    {
        Str(w, name);
        for (var i = 0; i < 3; i++) w.Write(0f);
        w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
        for (var i = 0; i < 3; i++) w.Write(1f);
        w.Write(24u);
        Str(w, "Untagged");
        w.Write(0u);
    }

    private static void Emitter(BinaryWriter w, int count)
    {
        w.Write(31u);
        w.Write(new byte[MuParticleEmitter.PayloadBytes - 4]);
        w.Write(count);
    }

    private static void Tables(BinaryWriter w)
    {
        w.Write(10u);
        w.Write(1u);
        Str(w, "m");
        Str(w, "KSP/Particles/Additive");
        w.Write(0u);
        w.Write(12u);
        w.Write(0u);
    }

    [Fact]
    public void Emitter_as_last_chunk_then_material_table_is_byte_exact()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            Header(w);
            ObjectStart(w, "root");
            Emitter(w, 3);
            Tables(w);
        }

        var res = MuReader.Read(ms.ToArray());
        Assert.True(res.ByteExact, res.Error);
        Assert.Equal(1, res.ParticleEmitterCount);
        Assert.Equal(1, res.MaterialCount);

        // The same emitter followed by a close marker is byte-exact too.
        using var closed = new MemoryStream();
        using (var w = new BinaryWriter(closed, Encoding.ASCII, leaveOpen: true))
        {
            Header(w);
            ObjectStart(w, "root");
            Emitter(w, 3);
            w.Write(1u); // close marker
            Tables(w);
        }

        var closedRes = MuReader.Read(closed.ToArray());
        Assert.True(closedRes.ByteExact, closedRes.Error);
        Assert.Equal(1, closedRes.ParticleEmitterCount);
    }

    [Fact]
    public void Emitter_payload_decodes_to_the_field_order_of_the_format()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms))
        {
            w.Write((byte)1);               // emit
            w.Write(7);                     // shape
            w.Write(1f); w.Write(2f); w.Write(3f);   // shape3D
            w.Write(4f); w.Write(5f);       // shape2D
            w.Write(6f);                    // shape1D
            w.Write(0.1f); w.Write(0.2f); w.Write(0.3f); w.Write(0.4f); // colour
            w.Write((byte)1);               // world space
            w.Write(0.5f); w.Write(0.6f);   // size
            w.Write(0.7f); w.Write(0.8f);   // energy
            w.Write(100); w.Write(200);     // emission
            for (var i = 0; i < 9; i++) w.Write((float)(10 + i)); // world, local, random velocity
            w.Write(1.5f); w.Write(2.5f); w.Write(3.5f);          // emitter-velocity scale, angular, random angular
            w.Write((byte)1); w.Write((byte)1);                   // random rotation, animate colour
            for (var i = 0; i < 20; i++) w.Write((float)i);       // colour animation
            for (var i = 0; i < 6; i++) w.Write(30f + i);         // rotation axes
            w.Write(4.5f);                                        // size grow
            for (var i = 0; i < 6; i++) w.Write(40f + i);         // random force, force
            w.Write(0.9f);                                        // damping
            w.Write((byte)0); w.Write((byte)1);                   // cast, receive shadows
            w.Write(1.1f); w.Write(1.2f); w.Write(1.3f);          // length scale, velocity scale, max size
            w.Write(2);                                           // render mode
            w.Write(4); w.Write(5); w.Write(6);                   // uv tiles x, y, cycles
            w.Write(9);                                           // count
        }

        var bytes = ms.ToArray();
        Assert.Equal(MuParticleEmitter.PayloadBytes, bytes.Length);
        var e = MuParticleEmitter.Read(new MuBinaryReader(bytes));
        Assert.True(e.Emit);
        Assert.Equal(7, e.Shape);
        Assert.Equal(new[] { 1f, 2f, 3f }, e.Shape3D);
        Assert.Equal(6f, e.Shape1D);
        Assert.True(e.WorldSpace);
        Assert.Equal(0.6f, e.SizeMax);
        Assert.Equal(200, e.EmissionMax);
        Assert.Equal(new[] { 13f, 14f, 15f }, e.LocalVelocity);
        Assert.Equal(3.5f, e.RandomAngularVelocity);
        Assert.Equal(19f, e.ColorAnimation[19]);
        Assert.Equal(4.5f, e.SizeGrow);
        Assert.Equal(0.9f, e.Damping);
        Assert.False(e.CastShadows);
        Assert.True(e.ReceiveShadows);
        Assert.Equal(2, e.RenderMode);
        Assert.Equal(6, e.UvCycles);
        Assert.Equal(9, e.Count);
    }

    [Fact]
    public void Extractor_keeps_the_emitter_on_its_object()
    {
        // Plan 1444: the head draws the emitters, so the extract carries each one on the object it was authored on (the root here; the child has none).
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            Header(w);
            ObjectStart(w, "root");
            Emitter(w, 3);
            w.Write(0u);
            ObjectStart(w, "child");
            w.Write(1u);
            w.Write(1u);
            Tables(w);
        }

        var extract = MuMeshExtractor.Extract(ms.ToArray());
        Assert.NotNull(extract.RootObject);
        Assert.NotNull(extract.RootObject!.ParticleEmitter);
        Assert.Equal(3, extract.RootObject.ParticleEmitter!.Count);
        Assert.Single(extract.RootObject.Children);
        Assert.Null(extract.RootObject.Children[0].ParticleEmitter);
        Assert.NotNull(extract.RootObject.WithRotation(new float[] { 0, 0, 0, 1 }).ParticleEmitter);
    }

    [Fact]
    public void A_long_run_of_closed_siblings_is_not_a_deep_tree()
    {
        // 400 siblings, each a tag-0 child that closes with tag 1, under one root. The reader used to nest each one in the
        // previous (tag 1 carried on instead of ending the object) and failed at depth 256.
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            Header(w);
            ObjectStart(w, "root");
            for (var i = 0; i < 400; i++)
            {
                w.Write(0u);
                ObjectStart(w, "c" + i);
                w.Write(1u);
            }
            w.Write(1u);
            Tables(w);
        }

        var res = MuReader.Read(ms.ToArray());
        Assert.True(res.ByteExact, res.Error);
        Assert.Equal(401, res.ObjectCount);

        // A genuinely deep tree (100 nested objects) still reads within the limit.
        using var deep = new MemoryStream();
        using (var w = new BinaryWriter(deep, Encoding.ASCII, leaveOpen: true))
        {
            Header(w);
            ObjectStart(w, "root");
            for (var i = 0; i < 100; i++)
            {
                w.Write(0u);
                ObjectStart(w, "d" + i);
            }
            for (var i = 0; i < 101; i++)
                w.Write(1u);
            Tables(w);
        }

        var deepRes = MuReader.Read(deep.ToArray());
        Assert.True(deepRes.ByteExact, deepRes.Error);
        Assert.Equal(101, deepRes.ObjectCount);
    }
}
