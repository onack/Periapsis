// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2274: a mod's ZipStorer copy takes code page 437 in a static field, which .NET 8 refuses until the code-pages provider is registered
/// ("No data is available for encoding 437", a TypeInitializationException). <see cref="NativeHostStartup.Begin"/> registers it.
/// </summary>
public class NativeHostStartupTests
{
    /// <summary>The shape of a mod's ZipStorer static: the code page is read by the type initialiser.</summary>
    private static class ZipStorerLike
    {
        public static readonly Encoding Cp437 = Encoding.GetEncoding(437);
    }

    [Fact]
    public void ModStyleCodePage437UseWorksAfterStartup()
    {
        NativeHostStartup.Begin();

        // U+00E9 (e acute) is 0x82 in code page 437; the type initialiser that reads the encoding must not throw.
        var bytes = ZipStorerLike.Cp437.GetBytes("é");
        Assert.Equal(new byte[] { 0x82 }, bytes);
        Assert.Equal("é", ZipStorerLike.Cp437.GetString(bytes));
    }

    [Fact]
    public void BeginIsIdempotent()
    {
        NativeHostStartup.Begin();
        NativeHostStartup.Begin();

        Assert.Equal(437, Encoding.GetEncoding(437).CodePage);
    }
}
