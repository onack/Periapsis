// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;

namespace Periapsis.Data.Tests;

public class LocalizationDictionaryTests
{
    private const string Fixture = """
        Localization
        {
        	en-us
        	{
        		#autoLOC_1 = Hello
        		#autoLOC_2 = Value <<1>> and <<2>>
        		#autoLOC_3 = Line one\nLine two
        		#autoLOC_4 = Said \"hi\"
        		#autoLOC_5 = Gender <<g:2,1>> stays
        	}
        	fr-fr
        	{
        		#autoLOC_1 = Bonjour
        	}
        }
        """;

    [Fact]
    public void A_mods_own_LOC_key_resolves_like_an_autoLOC_key()
    {
        var dict = LocalizationDictionary.Load("Localization\n{\n\ten-us\n\t{\n\t\t#LOC_CTT_start = Start\n\t}\n}\n");
        Assert.True(LocalizationDictionary.IsAutoLocReference("#LOC_CTT_start"));
        Assert.Equal("Start", dict.Resolve("en-us", "#LOC_CTT_start"));
    }

    [Fact]
    public void Lookup_existing_key()
    {
        var dict = LocalizationDictionary.Load(Fixture);
        Assert.True(dict.TryLookup("en-us", "#autoLOC_1", out var v));
        Assert.Equal("Hello", v);
        Assert.Equal("Hello", dict.Lookup("en-us", "#autoLOC_1"));
    }

    [Fact]
    public void Missing_key_returns_key_as_fallback()
    {
        var dict = LocalizationDictionary.Load(Fixture);
        Assert.False(dict.KeyExists("en-us", "#autoLOC_missing"));
        Assert.False(dict.TryLookup("en-us", "#autoLOC_missing", out var v));
        Assert.Equal("#autoLOC_missing", v);
        Assert.Null(dict.Lookup("en-us", "#autoLOC_missing"));
    }

    [Fact]
    public void Escapes_n_quote_and_unicode_are_decoded()
    {
        var dict = LocalizationDictionary.Load(Fixture);
        Assert.True(dict.TryLookup("en-us", "#autoLOC_3", out var v));
        Assert.Equal("Line one\nLine two", v);
        Assert.Contains('\n', v);
        Assert.Equal("Said \"hi\"", dict.Lookup("en-us", "#autoLOC_4"));
        Assert.Equal("A", LocalizationDictionary.Unescape("\\u0041"));
    }

    [Fact]
    public void Multiple_languages_use_requested_only()
    {
        var dict = LocalizationDictionary.Load(Fixture);
        Assert.Equal("Hello", dict.Lookup("en-us", "#autoLOC_1"));
        Assert.Equal("Bonjour", dict.Lookup("fr-fr", "#autoLOC_1"));
        Assert.Equal("Value <<1>> and <<2>>", dict.Lookup("fr-fr", "#autoLOC_2")); // plan 1461: not in fr-fr, so the en-us text
        Assert.Null(dict.Lookup("fr-fr", "#autoLOC_99")); // in neither
    }

    [Fact]
    public void Format_fills_placeholders_and_leaves_grammar_tags_and_missing_args()
    {
        Assert.Equal("Value A", LocalizationDictionary.Format("Value <<1>>", "A"));
        Assert.Equal("Value A and B", LocalizationDictionary.Format("Value <<1>> and <<2>>", "A", "B"));
        Assert.Equal("Gender <<g:2,1>> stays", LocalizationDictionary.Format("Gender <<g:2,1>> stays", "X", "Y"));
        Assert.Equal("Need <<2>>", LocalizationDictionary.Format("Need <<2>>", "only1"));
    }

    [Fact]
    public void Resolve_autoLOC_and_plain()
    {
        var dict = LocalizationDictionary.Load(Fixture);
        Assert.Equal("Hello", dict.Resolve("en-us", "#autoLOC_1"));
        Assert.Equal("Value A and B", dict.Resolve("en-us", "#autoLOC_2", "A", "B"));
        Assert.Equal("Hello", dict.Resolve("en-us", "Hello"));
        Assert.Equal("Hi A", dict.Resolve("en-us", "Hi <<1>>", "A"));
        Assert.Equal("#autoLOC_missing", dict.Resolve("en-us", "#autoLOC_missing"));
    }

    [Fact]
    public void Corner_brackets_in_a_value_come_back_as_braces()
    {
        // A mod's file cannot hold braces, so it writes a composite-format placeholder with corner brackets (U+FF62, U+FF63) and formats the text it is given.
        var dict = LocalizationDictionary.Load("Localization { en-us { #tag_re = Reynolds: ｢0:E2｣ \n #tag_plain = Mach: <<1>> } }");
        var text = dict.Resolve("en-us", "#tag_re");
        Assert.Equal("Reynolds: {0:E2}", text);
        Assert.Equal("Reynolds: 2.14E+001", string.Format(System.Globalization.CultureInfo.InvariantCulture, text, 21.4));
        Assert.Equal("Mach: 2", dict.Resolve("en-us", "#tag_plain", "2")); // a value without them is unchanged
    }

}
