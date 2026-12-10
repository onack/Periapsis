// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json;
using Periapsis.Data.Settings;
using Periapsis.Sim.Updates;
using Xunit;

namespace Periapsis.Sim.Tests.Updates;

/// <summary>Plan 1602: experimental channels. Ids and tags, <c>channel.json</c>, the release list per channel, what the picker shows, what choosing a row does, the manifest's channel and the settings.</summary>
public sealed class UpdateChannelTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-1602-" + Guid.NewGuid().ToString("N"));

    public UpdateChannelTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // ---- ids and tags ----------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("exp-upscalers-2026.11.12.3", "upscalers", 2026, 11, 12, 3)]
    [InlineData("exp-pr-1234-2026.1.5.12", "pr-1234", 2026, 1, 5, 12)]
    public void An_experimental_tag_names_its_channel_and_its_calendar_version(string tag, string id, int y, int m, int d, int n)
    {
        Assert.True(UpdateChannelId.TryParseTag(tag, out var parsed, out var version));
        Assert.Equal(id, parsed);
        Assert.Equal(new UpdateVersion(y, m, d, n), version);
        Assert.Equal(tag.Replace("2026.1.5", "2026.01.05").Replace("2026.11.12", "2026.11.12"), UpdateChannelId.TagFor(id, version));
    }

    [Theory]
    [InlineData("v2026.11.12.3")]
    [InlineData("exp-upscalers")]
    [InlineData("exp-stable-2026.11.12.3")]
    [InlineData("exp-upscalers-2026.13.12.3")]
    [InlineData("exp-upscalers-2026.11.12.3-x")]
    [InlineData("")]
    public void Any_other_tag_is_not_an_experimental_release(string tag) => Assert.False(UpdateChannelId.TryParseTag(tag, out _, out _));

    [Theory]
    [InlineData("exp-upscalers-2026.11.12.3")]
    public void An_experimental_tag_is_not_accepted_by_the_plain_tag_rule_nor_by_the_lenient_pattern_of_older_builds(string tag)
    {
        Assert.False(UpdateVersion.TryParseTag(tag, out _));
        // The pattern builds already out there use (UpdateVersion.TryParse) anchors at the start: "exp-" is not a version, so they skip the release as "no parsable tag".
        Assert.False(UpdateVersion.TryParse(tag, out _));
    }

    [Theory]
    [InlineData("upscalers", true)]
    [InlineData("pr-1234", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData("-x", false)]
    [InlineData("a-very-long-channel-name-that-goes-on-and-on", false)]
    public void An_experimental_id_is_lower_case_letters_digits_and_hyphens_and_not_reserved(string id, bool ok) => Assert.Equal(ok, UpdateChannelId.IsExperimental(id));

    [Fact]
    public void A_typed_code_is_trimmed_and_lower_cased_and_a_reserved_name_is_not_a_code()
    {
        Assert.Equal("upscalers", UpdateChannelId.FromCode("  UpScalers "));
        Assert.Null(UpdateChannelId.FromCode("stable"));
        Assert.Null(UpdateChannelId.FromCode("dev"));
        Assert.Null(UpdateChannelId.FromCode(""));
        Assert.Null(UpdateChannelId.FromCode("no spaces"));
        Assert.Equal("stable", UpdateChannelId.Normalize("???"));
        Assert.Equal("dev", UpdateChannelId.Normalize(" DEV "));
    }

    // ---- channel.json ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Channel_info_reads_every_field_and_listed_defaults_to_false()
    {
        var info = ChannelInfo.Parse("{\"id\":\"upscalers\",\"title\":\"Upscalers (XeSS, DLSS)\",\"description\":\"d\",\"engine\":\"custom\",\"notes\":\"n\",\"ended\":true,\"successor\":\"dev\",\"listed\":true}")!;
        Assert.Equal("upscalers", info.Id);
        Assert.Equal("Upscalers (XeSS, DLSS)", info.Title);
        Assert.Equal("d", info.Description);
        Assert.Equal("custom", info.Engine);
        Assert.Equal("n", info.Notes);
        Assert.True(info.Ended);
        Assert.Equal("dev", info.Successor);
        Assert.True(info.Listed);

        var minimal = ChannelInfo.Parse("{\"id\":\"pr-7\"}")!;
        Assert.Equal("pr-7", minimal.Title);
        Assert.False(minimal.Listed);
        Assert.False(minimal.Ended);
        Assert.Equal("stable", minimal.Successor);
    }

    [Theory]
    [InlineData("{\"id\":\"x\",\"listed\":\"true\"}")]
    [InlineData("{\"id\":\"x\",\"listed\":null}")]
    public void Only_a_json_true_lists_a_channel(string json) => Assert.False(ChannelInfo.Parse(json)!.Listed);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{}")]
    [InlineData("{\"id\":\"stable\"}")]
    [InlineData("{\"id\":\"Bad Id\"}")]
    public void A_bad_channel_file_gives_nothing(string? json) => Assert.Null(ChannelInfo.Parse(json));

    [Fact]
    public void Channel_info_text_is_capped_and_stripped_of_control_characters_and_a_successor_is_only_stable_or_dev()
    {
        var long400 = new string('a', 5000);
        var info = ChannelInfo.Parse("{\"id\":\"x\",\"title\":\"" + new string('t', 200) + "\",\"description\":\"" + long400.Substring(0, 900) + "\",\"notes\":\"a\\u0007b\",\"successor\":\"upscalers\"}")!;
        Assert.True(info.Title.Length <= ChannelInfo.MaxTitle + 3);
        Assert.True(info.Description.Length <= ChannelInfo.MaxDescription + 3);
        Assert.Equal("ab", info.Notes);
        Assert.Equal("stable", info.Successor);
        Assert.Null(ChannelInfo.Parse("{\"id\":\"x\",\"notes\":\"" + new string('z', ChannelInfo.MaxFileLength) + "\"}"));
    }

    // ---- the release list ------------------------------------------------------------------------------------------------------------

    private static object Asset(string name, string url, long size = 100) => new { name, url, size };

    private static object Release(string tag, bool prerelease, string published = "2026-11-12T10:00:00Z", bool draft = false, bool windows = true, bool channelFile = true, string? body = null)
    {
        var assets = new List<object>();
        if (windows)
            assets.Add(Asset("periapsis-" + tag.Replace("v", "") + "-windows.zip", "https://api.test/a/" + tag + "/win", 4_194_304));
        assets.Add(Asset("periapsis-" + tag.Replace("v", "") + "-linux.tar.gz", "https://api.test/a/" + tag + "/lin"));
        assets.Add(Asset("SHA256SUMS", "https://api.test/a/" + tag + "/sums"));
        if (channelFile)
            assets.Add(Asset("channel.json", "https://api.test/a/" + tag + "/channel"));
        return new { tag_name = tag, name = "Periapsis " + tag, draft, prerelease, published_at = published, body = body ?? "notes " + tag, html_url = "https://example.test/" + tag, assets };
    }

    private static string Releases(params object[] releases) => JsonConvert.SerializeObject(releases);

    [Fact]
    public void The_newest_release_of_each_experimental_channel_is_listed_by_calendar_version()
    {
        var json = Releases(
            Release("exp-upscalers-2026.11.10.1", true, "2026-11-10T09:00:00Z"),
            Release("exp-upscalers-2026.11.12.2", true, "2026-11-12T09:00:00Z"),
            Release("exp-upscalers-2026.11.12.10", true, "2026-11-12T12:00:00Z"),
            Release("exp-pr-12-2026.11.11.1", true, "2026-11-11T09:00:00Z"));
        var channels = ReleaseSelector.ListChannels(json, UpdatePlatform.Windows);
        Assert.Equal(new[] { "upscalers", "pr-12" }, channels.Select(c => c.Id).ToArray());
        Assert.Equal("2026.11.12.10", channels[0].Version.ToString());
        Assert.Equal("exp-upscalers-2026.11.12.10", channels[0].Tag);
        Assert.Equal(new DateTime(2026, 11, 12, 12, 0, 0, DateTimeKind.Utc), channels[0].PublishedUtc);
        Assert.True(channels[0].AvailableForPlatform);
        Assert.Equal(4_194_304, channels[0].AssetSize);
        Assert.Equal("https://api.test/a/exp-upscalers-2026.11.12.10/sums", channels[0].ChecksumsUrl);
        Assert.Equal("https://api.test/a/exp-upscalers-2026.11.12.10/channel", channels[0].ChannelJsonUrl);
        Assert.Null(channels[0].Info);
    }

    [Fact]
    public void Drafts_non_prereleases_plain_tags_and_reserved_ids_are_not_channels()
    {
        var json = Releases(
            Release("exp-a-2026.11.12.1", true, draft: true),
            Release("exp-b-2026.11.12.1", false),
            Release("v2026.11.12.1", true),
            Release("v2026.11.12.2-upscalers", true),
            Release("exp-stable-2026.11.12.1", true),
            Release("exp-dev-2026.11.12.1", true),
            Release("exp-ok-2026.11.12.1", true));
        Assert.Equal(new[] { "ok" }, ReleaseSelector.ListChannels(json, UpdatePlatform.Windows).Select(c => c.Id).ToArray());
    }

    [Fact]
    public void A_release_without_an_archive_for_the_platform_is_still_listed_but_unavailable()
    {
        var json = Releases(Release("exp-xess-2026.11.12.1", true, windows: false));
        var onWindows = ReleaseSelector.ListChannels(json, UpdatePlatform.Windows).Single();
        Assert.False(onWindows.AvailableForPlatform);
        Assert.Null(onWindows.ToOffer());
        Assert.True(ReleaseSelector.ListChannels(json, UpdatePlatform.Linux).Single().AvailableForPlatform);
        Assert.Null(ReleaseSelector.ForChannel(json, "xess", UpdatePlatform.Windows));
        Assert.NotNull(ReleaseSelector.ForChannel(json, "xess", UpdatePlatform.Linux));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("{\"message\":\"Not Found\"}")]
    public void A_malformed_or_empty_release_list_has_no_channels(string? json) => Assert.Empty(ReleaseSelector.ListChannels(json, UpdatePlatform.Windows));

    [Theory]
    [InlineData(UpdateChannel.Stable)]
    [InlineData(UpdateChannel.Dev)]
    public void Stable_and_dev_never_see_an_experimental_release(UpdateChannel channel)
    {
        var json = Releases(Release("exp-upscalers-2030.01.01.1", true), Release("v2026.11.03.1", channel == UpdateChannel.Dev));
        var offer = ReleaseSelector.Latest(json, channel, UpdatePlatform.Windows)!;
        Assert.Equal("2026.11.03.1", offer.Version.ToString());
        Assert.Equal(channel == UpdateChannel.Dev ? "dev" : "stable", offer.Channel);
    }

    [Fact]
    public void Choosing_a_channel_asks_for_its_newest_release_whatever_the_running_build_is()
    {
        var json = Releases(
            Release("v2026.12.01.1", true),
            Release("v2026.10.01.1", false),
            Release("v2026.09.01.1", false),
            Release("exp-upscalers-2026.11.12.3", true));
        var stable = ReleaseSelector.ForChannel(json, "stable", UpdatePlatform.Windows)!;
        Assert.Equal("2026.10.01.1", stable.Version.ToString());
        Assert.Equal("stable", stable.Channel);
        Assert.Equal("2026.12.01.1", ReleaseSelector.ForChannel(json, "dev", UpdatePlatform.Windows)!.Version.ToString());
        var exp = ReleaseSelector.ForChannel(json, "upscalers", UpdatePlatform.Windows)!;
        Assert.Equal("upscalers", exp.Channel);
        Assert.Equal("exp-upscalers-2026.11.12.3", exp.Tag);
        Assert.True(exp.Prerelease);
        Assert.Equal("https://api.test/a/exp-upscalers-2026.11.12.3/win", exp.AssetUrl);
        Assert.Null(ReleaseSelector.ForChannel(json, "nope", UpdatePlatform.Windows));
    }

    // ---- what the picker lists -------------------------------------------------------------------------------------------------------

    private static ChannelListing ListingWith(params (string Tag, string? InfoJson)[] channels)
    {
        var json = Releases(channels.Select(c => Release(c.Tag, true)).Concat(new[] { Release("v2026.10.01.1", false), Release("v2026.11.01.1", true) }).ToArray());
        var listing = new ChannelListing(
            ReleaseSelector.Latest(json, UpdateChannel.Stable, UpdatePlatform.Windows), ReleaseSelector.Latest(json, UpdateChannel.Dev, UpdatePlatform.Windows), ReleaseSelector.ListChannels(json, UpdatePlatform.Windows));
        foreach (var (tag, infoJson) in channels)
        {
            UpdateChannelId.TryParseTag(tag, out var id, out _);
            listing = listing.WithChannel(listing.Channel(id)!.WithInfo(ChannelInfo.Parse(infoJson)));
        }
        return listing;
    }

    [Fact]
    public void The_picker_lists_stable_dev_and_the_channels_that_asked_to_be_listed_and_hides_the_rest()
    {
        var listing = ListingWith(
            ("exp-upscalers-2026.11.12.3", "{\"id\":\"upscalers\",\"title\":\"Upscalers\",\"listed\":true}"),
            ("exp-pr-1234-2026.11.12.1", "{\"id\":\"pr-1234\",\"title\":\"PR 1234\",\"listed\":false}"),
            ("exp-noinfo-2026.11.12.1", null),
            ("exp-badinfo-2026.11.12.1", "{\"id\":\"other\"}"));
        var rows = listing.Rows("stable");
        Assert.Equal(new[] { "stable", "dev", "upscalers" }, rows.Select(r => r.Id).ToArray());
        Assert.Equal(ChannelRowKind.Stable, rows[0].Kind);
        Assert.Equal(ChannelRowKind.Dev, rows[1].Kind);
        Assert.Equal("Upscalers", rows[2].Title);
        Assert.True(rows[0].Current);
        Assert.False(rows[1].Current);
        Assert.Equal("2026.10.01.1", rows[0].Version.ToString());
        Assert.Equal("2026.11.01.1", rows[1].Version.ToString());
    }

    [Fact]
    public void A_code_finds_an_unlisted_channel_and_shows_it_as_a_row_but_a_wrong_code_finds_nothing()
    {
        var listing = ListingWith(("exp-pr-1234-2026.11.12.1", "{\"id\":\"pr-1234\",\"title\":\"PR 1234\"}"), ("exp-upscalers-2026.11.12.3", "{\"id\":\"upscalers\",\"listed\":true}"));
        Assert.Equal(new[] { "stable", "dev", "upscalers" }, listing.Rows("stable").Select(r => r.Id).ToArray());
        Assert.Equal("pr-1234", listing.Find("  PR-1234 ")!.Id);
        Assert.Null(listing.Find("pr-9999"));
        Assert.Null(listing.Find("stable"));
        Assert.Null(listing.Find("bad code"));
        var withCode = listing.Rows("stable", "pr-1234");
        Assert.Contains(withCode, r => r.Id == "pr-1234" && r.Title == "PR 1234" && r.Kind == ChannelRowKind.Experimental);
        Assert.Equal(4, withCode.Count);

        // The channel a player follows is shown even when it is not listed.
        var followed = ListingWith(("exp-pr-1234-2026.11.12.1", "{\"id\":\"pr-1234\"}"));
        var row = followed.Rows("pr-1234").Single(r => r.Id == "pr-1234");
        Assert.True(row.Current);
        Assert.DoesNotContain(followed.Rows("stable"), r => r.Id == "pr-1234");
    }

    [Fact]
    public void An_ended_channel_and_one_with_no_archive_for_this_system_are_flagged_in_their_rows()
    {
        var json = Releases(Release("exp-old-2026.11.01.1", true), Release("exp-win-2026.11.02.1", true, windows: false));
        var listing = new ChannelListing(null, null, ReleaseSelector.ListChannels(json, UpdatePlatform.Windows));
        listing = listing.WithChannel(listing.Channel("old")!.WithInfo(ChannelInfo.Parse("{\"id\":\"old\",\"listed\":true,\"ended\":true}")));
        listing = listing.WithChannel(listing.Channel("win")!.WithInfo(ChannelInfo.Parse("{\"id\":\"win\",\"listed\":true}")));
        var rows = listing.Rows("stable");
        Assert.True(rows.Single(r => r.Id == "old").Ended);
        Assert.True(rows.Single(r => r.Id == "old").Available);
        var win = rows.Single(r => r.Id == "win");
        Assert.False(win.Available);
        Assert.Null(win.Offer);
        Assert.False(rows.Single(r => r.Id == "stable").Available);
    }

    [Theory]
    [InlineData("", "stable", "stable", ChannelSwitchKind.None)]
    [InlineData("", "stable", "dev", ChannelSwitchKind.Preference)]
    [InlineData("", "stable", "upscalers", ChannelSwitchKind.Install)]
    [InlineData("upscalers", "upscalers", "upscalers", ChannelSwitchKind.None)]
    [InlineData("upscalers", "upscalers", "stable", ChannelSwitchKind.Install)]
    [InlineData("upscalers", "stable", "upscalers", ChannelSwitchKind.Preference)]
    public void Choosing_a_row_installs_only_when_the_build_changes_channel(string installed, string followed, string target, ChannelSwitchKind expected) =>
        Assert.Equal(expected, ChannelListing.Decide(installed, followed, target));

    // ---- the client: one request, channel.json, ended and gone ----------------------------------------------------------------------------

    private sealed class StubHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();

        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Respond(request));
        }
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static Func<HttpRequestMessage, HttpResponseMessage> Server(string releases, Dictionary<string, string> channelFiles) => request =>
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/releases", StringComparison.Ordinal))
            return Ok(releases);
        foreach (var (tag, text) in channelFiles)
        {
            if (path == "/a/" + tag + "/channel")
                return Ok(text);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    };

    [Fact]
    public async Task A_check_asks_for_thirty_releases_once_and_fetches_the_channel_files_it_lists()
    {
        var releases = Releases(Release("v2026.10.01.1", false), Release("exp-upscalers-2026.11.12.3", true), Release("exp-hidden-2026.11.12.1", true));
        var handler = new StubHandler
        {
            Respond = Server(releases, new Dictionary<string, string>
            {
                ["exp-upscalers-2026.11.12.3"] = "{\"id\":\"upscalers\",\"title\":\"Upscalers\",\"listed\":true}",
                ["exp-hidden-2026.11.12.1"] = "{\"id\":\"hidden\"}",
            }),
        };
        using var client = new UpdateClient("https://api.test", "github_pat_abcdefghijklmnopqrstuvwxyz", "Periapsis/test", handler);
        var result = await client.CheckAsync("o/r", "stable", UpdatePlatform.Windows, "2026.09.01.1 (abc)", CancellationToken.None);
        Assert.Equal(UpdateCheckStatus.Offer, result.Status);
        Assert.Equal("2026.10.01.1", result.Offer!.Version.ToString());
        Assert.Single(handler.Requests, r => r.RequestUri!.AbsolutePath.EndsWith("/releases", StringComparison.Ordinal));
        Assert.Contains("per_page=30", handler.Requests[0].RequestUri!.Query);
        Assert.Equal(new[] { "stable", "dev", "upscalers" }, result.Listing!.Rows("stable").Select(r => r.Id).ToArray());
        Assert.Equal("Upscalers", result.Listing.Channel("upscalers")!.Title);
        Assert.False(result.Listing.Channel("hidden")!.Listed);
        // The token rides on every request to the API host, and nowhere else.
        Assert.All(handler.Requests, r => Assert.Equal("Bearer", r.Headers.Authorization!.Scheme));
    }

    [Fact]
    public async Task A_bad_or_missing_channel_file_keeps_the_row_and_the_rest_of_the_list()
    {
        var releases = Releases(Release("exp-bad-2026.11.12.1", true), Release("exp-gone-2026.11.12.2", true), Release("exp-ok-2026.11.12.3", true));
        var handler = new StubHandler
        {
            Respond = Server(releases, new Dictionary<string, string>
            {
                ["exp-bad-2026.11.12.1"] = "this is not json",
                ["exp-ok-2026.11.12.3"] = "{\"id\":\"ok\",\"listed\":true}",
            }),
        };
        using var client = new UpdateClient("https://api.test", null, "Periapsis/test", handler);
        var result = await client.CheckAsync("o/r", "stable", UpdatePlatform.Windows, "2026.09.01.1 (abc)", CancellationToken.None);
        Assert.Equal(3, result.Listing!.Channels.Count);
        Assert.Null(result.Listing.Channel("bad")!.Info);
        Assert.Null(result.Listing.Channel("gone")!.Info);
        Assert.Equal(new[] { "stable", "dev", "ok" }, result.Listing.Rows("stable").Select(r => r.Id).ToArray());
    }

    [Fact]
    public async Task Only_a_few_channel_files_are_fetched_at_a_check_the_followed_one_first_and_a_code_fetches_the_rest_on_demand()
    {
        var items = Enumerable.Range(1, 12).Select(i => Release("exp-c" + i + "-2026.11." + (i + 10) + ".1", true, "2026-11-" + (i + 10) + "T00:00:00Z")).ToArray();
        var files = Enumerable.Range(1, 12).ToDictionary(i => "exp-c" + i + "-2026.11." + (i + 10) + ".1", i => "{\"id\":\"c" + i + "\",\"listed\":true}");
        var handler = new StubHandler { Respond = Server(Releases(items), files) };
        using var client = new UpdateClient("https://api.test", null, "Periapsis/test", handler);
        var result = await client.CheckAsync("o/r", "c1", UpdatePlatform.Windows, "2026.09.01.1 (abc)", CancellationToken.None);
        var fetched = handler.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/channel", StringComparison.Ordinal));
        Assert.Equal(UpdateClient.MaxChannelInfoFetches, fetched);
        Assert.NotNull(result.Listing!.Channel("c1")!.Info);
        var unfetched = result.Listing.Channels.First(c => c.Info is null);
        var loaded = await client.FetchChannelInfoAsync(unfetched, CancellationToken.None);
        Assert.NotNull(loaded.Info);
        Assert.Equal(unfetched.Id, loaded.Info!.Id);
    }

    [Fact]
    public async Task A_player_on_an_experimental_channel_is_offered_its_newer_build_only()
    {
        var releases = Releases(Release("exp-upscalers-2026.11.12.3", true), Release("v2026.12.01.1", false));
        var handler = new StubHandler { Respond = Server(releases, new Dictionary<string, string> { ["exp-upscalers-2026.11.12.3"] = "{\"id\":\"upscalers\",\"listed\":true}" }) };
        using var client = new UpdateClient("https://api.test", null, "Periapsis/test", handler);
        var newer = await client.CheckAsync("o/r", "upscalers", UpdatePlatform.Windows, "2026.11.01.1 (abc)", CancellationToken.None);
        Assert.Equal(UpdateCheckStatus.Offer, newer.Status);
        Assert.Equal("upscalers", newer.Offer!.Channel);
        Assert.Equal("2026.11.12.3", newer.Offer.Version.ToString());
        Assert.Null(newer.End);
        var same = await client.CheckAsync("o/r", "upscalers", UpdatePlatform.Windows, "2026.11.12.3 (abc)", CancellationToken.None);
        Assert.Equal(UpdateCheckStatus.UpToDate, same.Status);
        Assert.Null(same.End);
    }

    [Theory]
    [InlineData("{\"id\":\"upscalers\",\"ended\":true}", "stable", ChannelEndKind.Ended)]
    [InlineData("{\"id\":\"upscalers\",\"ended\":true,\"successor\":\"dev\"}", "dev", ChannelEndKind.Ended)]
    public async Task An_ended_channel_offers_its_successor_ignoring_newer(string channelJson, string successor, ChannelEndKind kind)
    {
        var releases = Releases(Release("exp-upscalers-2026.11.12.3", true), Release("v2026.10.01.1", false), Release("v2026.11.01.1", true));
        var handler = new StubHandler { Respond = Server(releases, new Dictionary<string, string> { ["exp-upscalers-2026.11.12.3"] = channelJson }) };
        using var client = new UpdateClient("https://api.test", null, "Periapsis/test", handler);
        var result = await client.CheckAsync("o/r", "upscalers", UpdatePlatform.Windows, "2026.11.12.3 (abc)", CancellationToken.None);
        Assert.Equal(UpdateCheckStatus.Offer, result.Status);
        Assert.Equal(new ChannelEnd("upscalers", kind, successor), result.End);
        Assert.Equal(successor, result.Offer!.Channel);
        Assert.Equal(successor == "dev" ? "2026.11.01.1" : "2026.10.01.1", result.Offer.Version.ToString());
    }

    [Fact]
    public async Task A_channel_that_vanished_from_the_list_is_treated_like_an_ended_one_but_an_error_reply_is_not()
    {
        var releases = Releases(Release("v2026.10.01.1", false));
        var handler = new StubHandler { Respond = Server(releases, new()) };
        using var client = new UpdateClient("https://api.test", null, "Periapsis/test", handler);
        var gone = await client.CheckAsync("o/r", "upscalers", UpdatePlatform.Windows, "2026.11.12.3 (abc)", CancellationToken.None);
        Assert.Equal(ChannelEndKind.Gone, gone.End!.Kind);
        Assert.Equal("stable", gone.Offer!.Channel);

        var notAList = new StubHandler { Respond = _ => Ok("{\"message\":\"API rate limit\"}") };
        using var other = new UpdateClient("https://api.test", null, "Periapsis/test", notAList);
        var result = await other.CheckAsync("o/r", "upscalers", UpdatePlatform.Windows, "2026.11.12.3 (abc)", CancellationToken.None);
        Assert.Null(result.End);
    }

    [Fact]
    public async Task The_stable_and_dev_check_is_the_same_as_before_and_ignores_experimental_releases()
    {
        var releases = Releases(Release("exp-upscalers-2030.01.01.1", true), Release("v2026.11.03.1", false));
        var handler = new StubHandler { Respond = Server(releases, new()) };
        using var client = new UpdateClient("https://api.test", null, "Periapsis/test", handler);
        foreach (var channel in new[] { UpdateChannel.Stable, UpdateChannel.Dev })
        {
            var result = await client.CheckAsync("o/r", channel, UpdatePlatform.Windows, "2026.10.01.1 (abc)", CancellationToken.None);
            Assert.Equal("2026.11.03.1", result.Offer!.Version.ToString());
            Assert.Null(result.End);
        }
    }

    // ---- the manifest's channel --------------------------------------------------------------------------------------------------------

    private string MakeZip(string name, string version, string channel)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        File.WriteAllText(Path.Combine(dir, "Periapsis.exe"), "exe " + version);
        File.WriteAllText(Path.Combine(dir, UpdateManifest.FileName), JsonConvert.SerializeObject(new UpdateManifest { Version = version, Platform = "windows", Channel = channel }));
        var zip = Path.Combine(_root, name + ".zip");
        ZipFile.CreateFromDirectory(dir, zip);
        return zip;
    }

    [Fact]
    public void Staging_refuses_an_archive_whose_manifest_belongs_to_another_channel()
    {
        var v = new UpdateVersion(2026, 11, 12, 3);
        var channelBuild = MakeZip("chan", "2026.11.12.3", "upscalers");
        var weeklyBuild = MakeZip("weekly", "2026.11.12.3", "");
        Assert.True(File.Exists(Path.Combine(UpdateInstaller.Stage(channelBuild, Path.Combine(_root, "s1"), UpdatePlatform.Windows, v, "upscalers").StagedPath, "Periapsis.exe")));
        Assert.NotNull(UpdateInstaller.Stage(weeklyBuild, Path.Combine(_root, "s2"), UpdatePlatform.Windows, v, "stable"));
        Assert.NotNull(UpdateInstaller.Stage(weeklyBuild, Path.Combine(_root, "s3"), UpdatePlatform.Windows, v, "dev"));
        Assert.NotNull(UpdateInstaller.Stage(weeklyBuild, Path.Combine(_root, "s4"), UpdatePlatform.Windows, v));
        // A channel build offered as Stable, a weekly build offered as a channel, and one channel's build offered as another.
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(channelBuild, Path.Combine(_root, "s5"), UpdatePlatform.Windows, v, "stable"));
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(channelBuild, Path.Combine(_root, "s6"), UpdatePlatform.Windows, v, "dev"));
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(weeklyBuild, Path.Combine(_root, "s7"), UpdatePlatform.Windows, v, "upscalers"));
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(channelBuild, Path.Combine(_root, "s8"), UpdatePlatform.Windows, v, "pr-1"));
    }

    [Fact]
    public void A_manifest_without_a_channel_field_reads_as_an_ordinary_build_and_the_kept_build_can_say_its_channel()
    {
        var old = JsonConvert.DeserializeObject<UpdateManifest>("{\"version\":\"2026.11.03.1\",\"platform\":\"windows\"}")!;
        Assert.Equal("", old.Channel);
        var unit = Path.Combine(_root, "kept");
        Directory.CreateDirectory(unit);
        Assert.Null(UpdateInstaller.ReadManifestChannel(unit));
        File.WriteAllText(Path.Combine(unit, UpdateManifest.FileName), "{\"version\":\"2026.11.12.3\",\"platform\":\"windows\",\"channel\":\"upscalers\"}");
        Assert.Equal("upscalers", UpdateInstaller.ReadManifestChannel(unit));
        File.WriteAllText(Path.Combine(unit, UpdateManifest.FileName), "{\"version\":\"2026.11.12.3\",\"platform\":\"windows\"}");
        Assert.Equal("", UpdateInstaller.ReadManifestChannel(unit));
        File.WriteAllText(Path.Combine(unit, UpdateManifest.FileName), "garbage");
        Assert.Null(UpdateInstaller.ReadManifestChannel(unit));
    }

    // ---- settings --------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null, "stable")]
    [InlineData("", "stable")]
    [InlineData("dev", "dev")]
    [InlineData("DEV", "dev")]
    [InlineData("upscalers", "upscalers")]
    [InlineData("pr-1234", "pr-1234")]
    [InlineData("not a channel!", "stable")]
    public void A_stored_channel_reads_as_itself_and_a_hand_edited_nonsense_value_reads_as_stable(string? stored, string expected)
    {
        var head = stored is null ? HeadSettings.Empty : HeadSettings.Empty.With("updates.channel", stored);
        Assert.Equal(expected, UpdateSettings.FromHead(head).Channel);
    }

    [Fact]
    public void The_two_release_lines_read_exactly_as_before_and_an_experimental_channel_round_trips_with_other_keys_kept()
    {
        Assert.True(UpdateSettings.FromHead(HeadSettings.Empty.With("updates.channel", "dev")).DevChannel);
        Assert.False(UpdateSettings.FromHead(HeadSettings.Empty.With("updates.channel", "stable")).DevChannel);
        Assert.Equal("dev", UpdateSettings.FromHead(null).WithDevChannel(true).ToHead(null).Get("updates.channel"));

        var set = UpdateSettings.FromHead(null).WithChannel("upscalers").WithCheckAtStart(false);
        Assert.True(set.ExperimentalChannel);
        Assert.False(set.DevChannel);
        var head = set.ToHead(HeadSettings.Empty.With("other", "kept"));
        Assert.Equal("upscalers", head.Get("updates.channel"));
        Assert.Equal("kept", head.Get("other"));
        var back = UpdateSettings.FromHead(head);
        Assert.Equal("upscalers", back.Channel);
        Assert.False(back.CheckAtStart);
        Assert.Equal("stable", back.WithChannel("???").Channel);
    }

    [Fact]
    public void Changing_the_channel_clears_the_declined_version_and_choosing_the_same_one_keeps_it()
    {
        var declined = UpdateSettings.FromHead(null).WithChannel("dev").WithDeclined("2026.11.03.1");
        Assert.Equal("2026.11.03.1", declined.WithChannel("dev").DeclinedVersion);
        Assert.Equal("", declined.WithChannel("upscalers").DeclinedVersion);
        Assert.Equal("", declined.WithDevChannel(false).DeclinedVersion);
        Assert.Equal("2026.11.03.1", declined.WithLastCheck(DateTime.UtcNow).DeclinedVersion);
    }
}
