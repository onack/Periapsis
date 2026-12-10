// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Model;

namespace Periapsis.Data.Tests;

public class MuTextureTableTests
{
    [Fact]
    public void Eof_scan_extracts_texture_table()
    {
        // Minimal synthetic file: magic + version + name + filler + tag 12 table ending at EOF.
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuTextureTableReader.Magic);
            w.Write((uint)5);
            WriteNetString(w, "TestModel");
            // Fake object tree bytes (not a valid tree — force eof-scan).
            w.Write(new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07 });
            // Tag 12 texture table
            w.Write((uint)12);
            w.Write((uint)2);
            WriteNetString(w, "albedo.mbm");
            w.Write((uint)0);
            WriteNetString(w, "normal.png");
            w.Write((uint)1);
        }

        var result = MuTextureTableReader.Read(ms.ToArray());
        Assert.True(result.Success, result.Error);
        Assert.Equal(2, result.Entries.Count);
        Assert.Equal("albedo.mbm", result.Entries[0].FileName);
        Assert.Equal(0u, result.Entries[0].Trailer);
        Assert.Equal("normal.png", result.Entries[1].FileName);
        Assert.Equal(1u, result.Entries[1].Trailer);
        Assert.Equal("eof-scan", result.Method);
    }

    [Fact]
    public void Empty_texture_table_at_eof_and_bad_magic_is_rejected()
    {
        // Merged from Rejects_bad_magic.
        var badMagic = new byte[] { 1, 2, 3, 4, 0, 0, 0, 0 };
        var rejected = MuTextureTableReader.Read(badMagic);
        Assert.False(rejected.Success);
        Assert.Contains("magic", rejected.Error, StringComparison.OrdinalIgnoreCase);

        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(MuTextureTableReader.Magic);
            w.Write((uint)4);
            WriteNetString(w, "Empty");
            w.Write((uint)12);
            w.Write((uint)0);
        }

        var result = MuTextureTableReader.Read(ms.ToArray());
        Assert.True(result.Success, result.Error);
        Assert.Empty(result.Entries);
    }

    /// <summary>.NET BinaryWriter 7-bit length-prefixed string (docs/02 §2).</summary>
    private static void WriteNetString(BinaryWriter w, string s)
    {
        var bytes = Encoding.ASCII.GetBytes(s);
        Write7BitEncodedInt(w, bytes.Length);
        w.Write(bytes);
    }

    private static void Write7BitEncodedInt(BinaryWriter w, int value)
    {
        var v = (uint)value;
        while (v >= 0x80)
        {
            w.Write((byte)(v | 0x80));
            v >>= 7;
        }

        w.Write((byte)v);
    }
}
