// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.ModHost.Native.Game;
using Periapsis.Testing;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1631: the restricted binary-formatter stand-in ([MS-NRBF] primitives and primitive arrays only). Round trips, the byte layout of a one-dimensional
/// array against the published format, and refusal of every record that names a type.
/// </summary>
[Collection("NativeWorld")]
public sealed class RestrictedBinaryFormatTests
{
    /// <summary>The marker folder these tests (the whole modtest set) are pinned to (plan 2335): every <c>[ModFact]</c> in this class names the same one.</summary>
    internal static readonly string[] Needs = { "DMagicOrbitalScience" };

    private static object RoundTrip(object value)
    {
        using var ms = new MemoryStream();
        RestrictedBinaryFormat.Write(ms, value);
        ms.Position = 0;
        var back = RestrictedBinaryFormat.Read(ms);
        Assert.Equal(ms.Length, ms.Position); // the whole message is consumed
        return back;
    }

    [Fact]
    public void Primitive_arrays_round_trip()
    {
        var bytes = new byte[] { 0, 1, 2, 250, 255 };
        Assert.Equal(bytes, (byte[])RoundTrip(bytes));
        var grid = new short[3, 4];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 4; j++)
                grid[i, j] = (short)(i * 100 - j * 7);
        Assert.Equal(grid, (short[,])RoundTrip(grid));
        var floats = new float[2, 2] { { 1.5f, -2f }, { 0f, 3.25f } };
        Assert.Equal(floats, (float[,])RoundTrip(floats));
        Assert.Equal(42, (int)RoundTrip(42));
        Assert.Equal(new[] { true, false }, (bool[])RoundTrip(new[] { true, false }));
    }

    [Fact]
    public void A_byte_array_is_written_as_the_published_single_primitive_array_record()
    {
        using var ms = new MemoryStream();
        RestrictedBinaryFormat.Write(ms, new byte[] { 7, 8 });
        // Header (0, root 1, header -1, version 1.0), ArraySinglePrimitive (15, id 1, length 2, Byte = 2), the items, MessageEnd (11).
        var expected = new byte[] { 0, 1, 0, 0, 0, 255, 255, 255, 255, 1, 0, 0, 0, 0, 0, 0, 0, 15, 1, 0, 0, 0, 2, 0, 0, 0, 2, 7, 8, 11 };
        Assert.Equal(expected, ms.ToArray());
    }

    /// <summary>A stream whose record names a class (here <c>System.Diagnostics.Process</c>, in a SystemClassWithMembersAndTypes record) is refused before anything is made.</summary>
    [Fact]
    public void A_stream_naming_an_unlisted_type_is_refused()
    {
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        w.Write((byte)0);
        w.Write(1);
        w.Write(-1);
        w.Write(1);
        w.Write(0);
        w.Write((byte)4); // SystemClassWithMembersAndTypes
        w.Write(1);
        w.Write("System.Diagnostics.Process"); // length-prefixed string, as the format writes it
        w.Write(0);
        w.Write((byte)11);
        w.Flush();
        ms.Position = 0;
        var e = Assert.Throws<NotSupportedException>(() => RestrictedBinaryFormat.Read(ms));
        Assert.Contains("record type 4", e.Message);

        // A library record, a class with an id and an object array are refused the same way.
        foreach (var record in new byte[] { 12, 5, 1, 16, 6 })
        {
            using var m2 = new MemoryStream(new byte[] { 0, 1, 0, 0, 0, 255, 255, 255, 255, 1, 0, 0, 0, 0, 0, 0, 0, record, 1, 0, 0, 0, 11 });
            Assert.Throws<NotSupportedException>(() => RestrictedBinaryFormat.Read(m2));
        }

        // An array of an item type other than a primitive, and a primitive code outside the list (18 = String), are refused.
        using var m3 = new MemoryStream(new byte[] { 0, 1, 0, 0, 0, 255, 255, 255, 255, 1, 0, 0, 0, 0, 0, 0, 0, 7, 1, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 4, 11 });
        Assert.Throws<NotSupportedException>(() => RestrictedBinaryFormat.Read(m3));
        using var m4 = new MemoryStream(new byte[] { 0, 1, 0, 0, 0, 255, 255, 255, 255, 1, 0, 0, 0, 0, 0, 0, 0, 15, 1, 0, 0, 0, 1, 0, 0, 0, 18, 0, 11 });
        Assert.Throws<NotSupportedException>(() => RestrictedBinaryFormat.Read(m4));

        // A forged length longer than the stream is refused before the array is made.
        using var m5 = new MemoryStream(new byte[] { 0, 1, 0, 0, 0, 255, 255, 255, 255, 1, 0, 0, 0, 0, 0, 0, 0, 15, 1, 0, 0, 0, 255, 255, 255, 127, 2, 11 });
        Assert.Throws<NotSupportedException>(() => RestrictedBinaryFormat.Read(m5));
    }

    /// <summary>
    /// The DLLs the rewriter changes across the corpus. Plan 1640: the corpus grows, so the count is not pinned and the three known rewrites must stay among
    /// those rewritten. Plan 1635 redirects the application domain too (ModuleManager and Contract Configurator name it); plans 1750 and 1768 point the
    /// UnityEngine module names and the Assembly location calls at the stand-in as well. So a DLL can carry several redirected references; each rewritten
    /// DLL must carry at least one (the count of 1 this test used to pin is stale since plan 1635).
    /// </summary>
    [ModFact("DMagicOrbitalScience", Set = "modtest")]
    [Trait("Tier", "Install")]
    public void Known_rewrites_are_among_the_corpus_rewrites()
    {
        var gameData = Path.Combine(ModTier.RootRequiredIn("modtest", Needs), "GameData");
        var dlls = Directory.GetFiles(gameData, "*.dll", SearchOption.AllDirectories);
        var rewritten = dlls.Select(d => (Name: Path.GetFileName(d), Bytes: ModAssemblyRewriter.Rewrite(d, out var n), Count: n)).Where(r => r.Bytes is not null).ToList();
        Assert.True(dlls.Length >= 27, "corpus DLLs: " + dlls.Length);
        Assert.Subset(rewritten.Select(r => r.Name).ToHashSet(), new HashSet<string> { "ContractConfigurator.dll", "ModuleManager.4.2.3.dll", "SCANsat.dll" });
        Assert.All(rewritten, r => Assert.True(r.Count >= 1, r.Name + " has no redirected reference"));
    }

    [Fact]
    public void A_graph_that_is_not_primitive_is_not_written()
    {
        using var ms = new MemoryStream();
        Assert.Throws<NotSupportedException>(() => RestrictedBinaryFormat.Write(ms, new object[] { 1 }));
        Assert.Throws<NotSupportedException>(() => RestrictedBinaryFormat.Write(ms, "text"));
        Assert.Throws<NotSupportedException>(() => RestrictedBinaryFormat.Write(ms, new List<int>()));
    }
}
