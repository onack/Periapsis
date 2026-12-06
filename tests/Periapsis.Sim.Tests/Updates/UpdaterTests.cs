// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json;
using Periapsis.Data.Settings;
using Periapsis.Sim.Diagnostics;
using Periapsis.Sim.Updates;
using Xunit;

namespace Periapsis.Sim.Tests.Updates;

/// <summary>Plan 718: version ordering, channel and platform selection, checksums, the HTTP client's token rule, unpacking, the swap, rollback and the settings.</summary>
public sealed class UpdaterTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-718-" + Guid.NewGuid().ToString("N"));

    public UpdaterTests() => Directory.CreateDirectory(_root);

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

    // ---- versions ------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("v2026.10.25.3", 2026, 10, 25, 3)]
    [InlineData("v2026.10.25.3-a1b2c3d", 2026, 10, 25, 3)]
    [InlineData("2026.10.25.3 (a1b2c3d)", 2026, 10, 25, 3)]
    [InlineData("2026.1.5.12", 2026, 1, 5, 12)]
    public void Parses_tags_and_display_strings(string text, int y, int m, int d, int n)
    {
        Assert.True(UpdateVersion.TryParse(text, out var v));
        Assert.Equal(new UpdateVersion(y, m, d, n), v);
    }

    [Theory]
    [InlineData("dev")]
    [InlineData("")]
    [InlineData("v2026.13.01.1")]
    [InlineData("release-5")]
    public void Rejects_what_is_not_a_calendar_version(string text) => Assert.False(UpdateVersion.TryParse(text, out _));

    [Fact]
    public void Orders_by_date_then_the_count_of_that_day_and_ignores_the_hash()
    {
        UpdateVersion.TryParse("2026.10.25.3", out var a);
        UpdateVersion.TryParse("2026.10.25.10", out var b);
        UpdateVersion.TryParse("2026.11.01.1", out var c);
        UpdateVersion.TryParse("v2026.10.25.3-ffffff", out var a2);
        Assert.True(a < b && b < c);
        Assert.True(a == a2);
        Assert.Equal("2026.01.05.12", new UpdateVersion(2026, 1, 5, 12).ToString());
    }

    [Theory]
    [InlineData("v2026.11.12.3", true)]
    [InlineData("v2026.1.5.12", true)]
    [InlineData("v2026.11.12.3-upscalers", false)]
    [InlineData("v2026.11.12.3-a1b2c3d", false)]
    [InlineData("v2026.11.12.3 (x)", false)]
    [InlineData("exp-upscalers-2026.11.12.3", false)]
    [InlineData("2026.11.12.3", false)]
    [InlineData("v2026.13.12.3", false)]
    [InlineData("", false)]
    public void A_release_tag_is_only_a_plain_calendar_version(string tag, bool plain) =>
        Assert.Equal(plain, UpdateVersion.TryParseTag(tag, out _));

    [Theory]
    [InlineData(UpdateChannel.Stable)]
    [InlineData(UpdateChannel.Dev)]
    public void Suffixed_and_experimental_tags_are_never_offered_but_plain_ones_are(UpdateChannel channel)
    {
        var json = Releases(
            Rel("v2026.12.01.1-upscalers", false, true, true),
            Rel("exp-upscalers-2026.12.02.1", false, true, true),
            Rel("v2026.11.20.1-a1b2c3d", false, false, true),
            Rel("v2026.11.03.1", false, false, true),
            Rel("v2026.11.05.2", false, false, true),
            Rel("v2026.11.04.1", false, false, true));
        var offer = ReleaseSelector.Select(json, channel, UpdatePlatform.Windows, "2026.10.01.1 (abc)");
        Assert.Equal("2026.11.05.2", offer!.Version.ToString());
        Assert.Null(ReleaseSelector.Select(Releases(Rel("v2026.12.01.1-upscalers", false, true, true), Rel("exp-x-2026.12.02.1", false, true, true)),
            channel, UpdatePlatform.Windows, "2026.10.01.1 (abc)"));
    }

    [Fact]
    public void A_developer_or_dirty_build_is_never_updated()
    {
        Assert.True(UpdateVersion.IsUpdatable("2026.10.25.3 (a1b2c3d)"));
        Assert.False(UpdateVersion.IsUpdatable("dev"));
        Assert.False(UpdateVersion.IsUpdatable("2026.10.25.3 (a1b2c3d-dirty)"));
        Assert.Null(ReleaseSelector.Select(Releases(Rel("v2030.01.01.1", false, false, true)), UpdateChannel.Dev, UpdatePlatform.Windows, "dev"));
    }

    // ---- selection -----------------------------------------------------------------------------------------------------------------

    private static string Rel(string tag, bool draft, bool prerelease, bool assets, string? notes = "Notes") =>
        JsonConvert.SerializeObject(new
        {
            tag_name = tag, name = "Periapsis " + tag, draft, prerelease, body = notes, html_url = "https://example.test/" + tag,
            assets = assets
                ? new object[]
                {
                    new { name = "periapsis-" + tag.TrimStart('v') + "-windows.zip", url = "https://api.test/a/" + tag + "/win", size = 100 },
                    new { name = "periapsis-" + tag.TrimStart('v') + "-linux.tar.gz", url = "https://api.test/a/" + tag + "/lin", size = 200 },
                    new { name = "periapsis-" + tag.TrimStart('v') + "-macos.zip", url = "https://api.test/a/" + tag + "/mac", size = 300 },
                    new { name = "SHA256SUMS", url = "https://api.test/a/" + tag + "/sums", size = 10 },
                }
                : Array.Empty<object>(),
        });

    private static string Releases(params string[] releases) => "[" + string.Join(",", releases) + "]";

    [Fact]
    public void Stable_ignores_prereleases_and_drafts_dev_takes_prereleases_but_not_drafts()
    {
        var json = Releases(Rel("v2026.11.10.1", false, true, true), Rel("v2026.11.20.1", true, false, true), Rel("v2026.11.03.1", false, false, true));
        var stable = ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.Windows, "2026.10.01.1 (abc)");
        var dev = ReleaseSelector.Select(json, UpdateChannel.Dev, UpdatePlatform.Windows, "2026.10.01.1 (abc)");
        Assert.Equal("2026.11.03.1", stable!.Version.ToString());
        Assert.False(stable.Prerelease);
        Assert.Equal("2026.11.10.1", dev!.Version.ToString());
        Assert.True(dev.Prerelease);
    }

    [Fact]
    public void The_highest_version_wins_not_the_first_listed()
    {
        var json = Releases(Rel("v2026.11.03.1", false, false, true), Rel("v2026.11.03.2", false, false, true), Rel("v2026.10.30.9", false, false, true));
        Assert.Equal("2026.11.03.2", ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.Linux, "2026.10.01.1 (abc)")!.Version.ToString());
    }

    [Fact]
    public void Equal_and_older_releases_offer_nothing()
    {
        var json = Releases(Rel("v2026.11.03.1", false, false, true));
        Assert.Null(ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.Windows, "2026.11.03.1 (abc)"));
        Assert.Null(ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.Windows, "2026.12.01.1 (abc)"));
    }

    [Fact]
    public void A_release_without_an_archive_for_the_platform_does_not_count_and_assets_are_picked_per_platform()
    {
        var json = Releases(Rel("v2026.11.03.1", false, false, true), Rel("v2026.11.09.1", false, false, false));
        Assert.Equal("2026.11.03.1", ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.MacOS, "2026.10.01.1 (abc)")!.Version.ToString());
        Assert.EndsWith("-macos.zip", ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.MacOS, "2026.10.01.1 (abc)")!.AssetName);
        Assert.EndsWith("-linux.tar.gz", ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.Linux, "2026.10.01.1 (abc)")!.AssetName);
        Assert.Equal("https://api.test/a/v2026.11.03.1/sums", ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.Windows, "2026.10.01.1 (abc)")!.ChecksumsUrl);
    }

    [Fact]
    public void Malformed_json_and_empty_lists_offer_nothing()
    {
        Assert.Null(ReleaseSelector.Select("not json", UpdateChannel.Dev, UpdatePlatform.Windows, "2026.10.01.1 (abc)"));
        Assert.Null(ReleaseSelector.Select("{\"message\":\"Not Found\"}", UpdateChannel.Dev, UpdatePlatform.Windows, "2026.10.01.1 (abc)"));
        Assert.Null(ReleaseSelector.Select("[]", UpdateChannel.Dev, UpdatePlatform.Windows, "2026.10.01.1 (abc)"));
        Assert.Null(ReleaseSelector.Select(null, UpdateChannel.Dev, UpdatePlatform.Windows, "2026.10.01.1 (abc)"));
    }

    [Fact]
    public void Long_notes_are_cut()
    {
        var json = Releases(Rel("v2026.11.03.1", false, false, true, new string('x', 5000)));
        Assert.True(ReleaseSelector.Select(json, UpdateChannel.Stable, UpdatePlatform.Windows, "2026.10.01.1 (abc)")!.Notes.Length <= ReleaseSelector.MaxNotesLength + 3);
    }

    // ---- checksums -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Checksum_file_lines_are_found_by_name_and_files_are_verified()
    {
        var file = Path.Combine(_root, "a.zip");
        File.WriteAllText(file, "hello");
        var hash = Checksums.Sha256Hex(file);
        Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", hash);
        var sums = hash + "  a.zip\n" + new string('0', 64) + " *b.zip\n";
        Assert.Equal(hash, Checksums.Find(sums, "a.zip"));
        Assert.Equal(new string('0', 64), Checksums.Find(sums, "b.zip"));
        Assert.Null(Checksums.Find(sums, "c.zip"));
        Assert.True(Checksums.Matches(file, hash.ToUpperInvariant()));
        Assert.False(Checksums.Matches(file, new string('1', 64)));
    }

    // ---- the HTTP client -----------------------------------------------------------------------------------------------------------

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

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    [Fact]
    public async Task Without_a_token_the_request_is_anonymous_and_with_one_it_is_a_bearer_token_on_the_api_host_only()
    {
        var anon = new StubHandler { Respond = _ => Json("[]") };
        using (var client = new UpdateClient("https://api.test", null, "Periapsis/test", anon))
        {
            Assert.False(client.HasToken);
            var result = await client.CheckAsync("o/r", UpdateChannel.Stable, UpdatePlatform.Windows, "2026.10.01.1 (abc)", CancellationToken.None);
            Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        }
        Assert.Null(anon.Requests[0].Headers.Authorization);
        Assert.Contains("Periapsis/test", anon.Requests[0].Headers.UserAgent.ToString());

        var tokened = new StubHandler
        {
            Respond = request => request.RequestUri!.Host == "api.test"
                ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://storage.test/file") } }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) },
        };
        var dest = Path.Combine(_root, "dl", "x.bin");
        using (var client = new UpdateClient("https://api.test", "github_pat_abcdefghijklmnopqrstuvwxyz", "Periapsis/test", tokened))
        {
            Assert.True(client.HasToken);
            await client.DownloadAssetAsync("https://api.test/asset/1", dest, 3, null, CancellationToken.None);
        }
        Assert.Equal("Bearer", tokened.Requests[0].Headers.Authorization!.Scheme);
        Assert.Null(tokened.Requests[1].Headers.Authorization);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(dest));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task An_http_error_is_a_failed_check_never_an_exception_and_never_mentions_the_token(int code)
    {
        var handler = new StubHandler { Respond = _ => new HttpResponseMessage((HttpStatusCode)code) };
        using var client = new UpdateClient("https://api.test", "github_pat_abcdefghijklmnopqrstuvwxyz", "Periapsis/test", handler);
        var result = await client.CheckAsync("o/r", UpdateChannel.Dev, UpdatePlatform.Linux, "2026.10.01.1 (abc)", CancellationToken.None);
        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.DoesNotContain("github_pat_", result.Message);
    }

    [Fact]
    public async Task A_download_of_the_wrong_size_is_deleted()
    {
        var handler = new StubHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2 }) } };
        using var client = new UpdateClient("https://api.test", null, "Periapsis/test", handler);
        var dest = Path.Combine(_root, "dl", "short.bin");
        await Assert.ThrowsAsync<UpdateException>(() => client.DownloadAssetAsync("https://api.test/a", dest, 5, null, CancellationToken.None));
        Assert.False(File.Exists(dest));
    }

    [Fact]
    public void The_repository_slug_is_read_from_a_github_address()
    {
        Assert.Equal("onack/Periapsis", UpdateClient.RepositorySlug("https://github.com/onack/Periapsis"));
        Assert.Equal("onack/Periapsis", UpdateClient.RepositorySlug("https://github.com/onack/Periapsis.git"));
        Assert.Null(UpdateClient.RepositorySlug("https://example.com/onack/Periapsis"));
        Assert.Null(UpdateClient.RepositorySlug("nonsense"));
    }

    [Fact]
    public void The_build_token_and_anything_shaped_like_one_is_scrubbed_from_reports()
    {
        var scrubbed = BugReport.ScrubPaths("auth github_pat_11ABCDEFG0abcdefghijklmnopqrstuvwxyz and ghp_abcdefghijklmnopqrstuvwxyz0123 end");
        Assert.DoesNotContain("github_pat_", scrubbed);
        Assert.DoesNotContain("ghp_", scrubbed);
        Assert.Contains("<token>", scrubbed);
    }

    // ---- stage, swap, apply ----------------------------------------------------------------------------------------------------------

    private string MakeBuild(string name, string version, string platform = "windows", bool exe = true)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        if (exe)
            File.WriteAllText(Path.Combine(dir, "Periapsis.exe"), "exe " + version);
        File.WriteAllText(Path.Combine(dir, "data", "lib.dll"), "lib " + version);
        File.WriteAllText(Path.Combine(dir, UpdateManifest.FileName), JsonConvert.SerializeObject(new UpdateManifest { Version = version, Platform = platform }));
        return dir;
    }

    private string Zip(string dir, string name)
    {
        var zip = Path.Combine(_root, name);
        ZipFile.CreateFromDirectory(dir, zip);
        return zip;
    }

    [Fact]
    public void Stage_unpacks_and_checks_the_manifest_the_platform_and_the_executable()
    {
        var zip = Zip(MakeBuild("src1", "2026.11.03.1"), "ok.zip");
        var staged = UpdateInstaller.Stage(zip, Path.Combine(_root, "staged1"), UpdatePlatform.Windows, new UpdateVersion(2026, 11, 3, 1));
        Assert.True(File.Exists(Path.Combine(staged.StagedPath, "Periapsis.exe")));

        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(zip, Path.Combine(_root, "staged2"), UpdatePlatform.Windows, new UpdateVersion(2026, 11, 3, 2)));
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(zip, Path.Combine(_root, "staged3"), UpdatePlatform.Linux, new UpdateVersion(2026, 11, 3, 1)));
        var wrongPlatform = Zip(MakeBuild("src2", "2026.11.03.1", platform: "linux"), "linux.zip");
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(wrongPlatform, Path.Combine(_root, "staged4"), UpdatePlatform.Windows, new UpdateVersion(2026, 11, 3, 1)));
        var noExe = Zip(MakeBuild("src3", "2026.11.03.1", exe: false), "noexe.zip");
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(noExe, Path.Combine(_root, "staged5"), UpdatePlatform.Windows, new UpdateVersion(2026, 11, 3, 1)));
        var notAZip = Path.Combine(_root, "bad.zip");
        File.WriteAllText(notAZip, "not a zip");
        Assert.Throws<UpdateException>(() => UpdateInstaller.Stage(notAZip, Path.Combine(_root, "staged6"), UpdatePlatform.Windows, new UpdateVersion(2026, 11, 3, 1)));
    }

    [Fact]
    public void Swap_puts_the_new_build_in_place_and_keeps_exactly_one_previous_build()
    {
        var install = MakeBuild("install", "2026.10.01.1");
        var first = MakeBuild("new1", "2026.11.03.1");
        var backupRoot = Path.Combine(_root, "backup");
        UpdateInstaller.Swap(install, first, backupRoot, "2026.10.01.1", attempts: 1, waitMilliseconds: 1);
        Assert.Equal("lib 2026.11.03.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
        Assert.False(Directory.Exists(first));
        Assert.Equal("lib 2026.10.01.1", File.ReadAllText(Path.Combine(backupRoot, "2026.10.01.1", "install", "data", "lib.dll")));

        var second = MakeBuild("new2", "2026.11.10.1");
        UpdateInstaller.Swap(install, second, backupRoot, "2026.11.03.1", attempts: 1, waitMilliseconds: 1);
        Assert.Equal("lib 2026.11.10.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
        var kept = Directory.GetDirectories(backupRoot);
        Assert.Single(kept);
        Assert.Equal("2026.11.03.1", Path.GetFileName(kept[0]));
        Assert.Equal("2026.11.03.1", UpdateInstaller.FindBackup(backupRoot, "install")!.Value.Label);
    }

    [Fact]
    public void A_swap_that_cannot_move_the_new_build_leaves_the_install_as_it_was()
    {
        var install = MakeBuild("install", "2026.10.01.1");
        var missing = Path.Combine(_root, "does-not-exist");
        var backupRoot = Path.Combine(_root, "backup");
        Assert.ThrowsAny<Exception>(() => UpdateInstaller.Swap(install, missing, backupRoot, "2026.10.01.1", attempts: 1, waitMilliseconds: 1));
        Assert.Equal("lib 2026.10.01.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
    }

    [Fact]
    public void Apply_swaps_writes_the_result_and_a_restore_brings_the_old_build_back()
    {
        var install = MakeBuild("install", "2026.10.01.1");
        var staged = MakeBuild("staged", "2026.11.03.1");
        var updates = Path.Combine(_root, "Updates");
        var request = new UpdateApplyRequest
        {
            InstallUnit = install, NewUnit = staged, BackupRoot = Path.Combine(updates, "backup"), FromVersion = "2026.10.01.1", ToVersion = "2026.11.03.1",
            Platform = UpdatePlatform.Windows, UpdatesRoot = updates,
        };
        var launched = new List<string>();
        var result = UpdateApplier.Apply(request, exe =>
        {
            launched.Add(exe);
            return null;
        });
        Assert.Equal(UpdateResult.Ok, result.Result);
        Assert.Equal(new[] { Path.Combine(install, "Periapsis.exe") }, launched);
        Assert.Equal("lib 2026.11.03.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
        Assert.Equal(UpdateResult.Ok, UpdateResult.Load(updates)!.Result);

        var back = UpdateInstaller.FindBackup(request.BackupRoot, "install")!.Value;
        var restore = new UpdateApplyRequest
        {
            InstallUnit = install, NewUnit = back.Unit, BackupRoot = request.BackupRoot, FromVersion = "2026.11.03.1", ToVersion = back.Label,
            Platform = UpdatePlatform.Windows, UpdatesRoot = updates, Restore = true,
        };
        UpdateApplier.Apply(restore, _ => null);
        Assert.Equal("lib 2026.10.01.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
        Assert.Equal("2026.11.03.1", UpdateInstaller.FindBackup(request.BackupRoot, "install")!.Value.Label);
    }

    [Fact]
    public void Apply_with_a_missing_new_build_fails_cleanly_and_starts_the_old_one()
    {
        var install = MakeBuild("install", "2026.10.01.1");
        var updates = Path.Combine(_root, "Updates");
        var request = new UpdateApplyRequest
        {
            InstallUnit = install, NewUnit = Path.Combine(_root, "gone"), BackupRoot = Path.Combine(updates, "backup"), FromVersion = "2026.10.01.1", ToVersion = "2026.11.03.1",
            Platform = UpdatePlatform.Windows, UpdatesRoot = updates,
        };
        var launched = new List<string>();
        var result = UpdateApplier.Apply(request, exe =>
        {
            launched.Add(exe);
            return null;
        });
        Assert.NotEqual(UpdateResult.Ok, result.Result);
        Assert.Equal("lib 2026.10.01.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
        Assert.Single(launched);
    }

    private static void HeldFolder(string from, string to) => throw new IOException("held by a scanner");

    [Fact]
    public void A_swap_whose_backup_cannot_be_filed_still_counts_as_done_and_the_old_build_is_findable()
    {
        var install = MakeBuild("install", "2026.10.01.1");
        var staged = MakeBuild("staged", "2026.11.03.1");
        var backupRoot = Path.Combine(_root, "backup");
        var filed = UpdateInstaller.Swap(install, staged, backupRoot, "2026.10.01.1", 2, 1, HeldFolder);
        Assert.False(filed);
        Assert.Equal("lib 2026.11.03.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
        var backup = UpdateInstaller.FindBackup(backupRoot, "install");
        Assert.NotNull(backup);
        Assert.Equal("lib 2026.10.01.1", File.ReadAllText(Path.Combine(backup!.Value.Unit, "data", "lib.dll")));
    }

    [Fact]
    public void Apply_starts_the_game_and_writes_the_result_when_filing_the_backup_failed_or_the_swap_threw()
    {
        var install = MakeBuild("install", "2026.10.01.1");
        var staged = MakeBuild("staged", "2026.11.03.1");
        var updates = Path.Combine(_root, "Updates");
        var request = new UpdateApplyRequest
        {
            InstallUnit = install, NewUnit = staged, BackupRoot = Path.Combine(updates, "backup"), FromVersion = "2026.10.01.1", ToVersion = "2026.11.03.1",
            Platform = UpdatePlatform.Windows, UpdatesRoot = updates,
        };
        var launched = new List<string>();
        var result = UpdateApplier.Apply(request, exe =>
        {
            launched.Add(exe);
            return null;
        }, null, (i, n, b, l) => UpdateInstaller.Swap(i, n, b, l, 2, 1, HeldFolder));
        Assert.Equal(UpdateResult.Ok, result.Result);
        Assert.Equal(UpdateResult.Ok, UpdateResult.Load(updates)!.Result);
        Assert.Single(launched);

        // An unexpected (not UpdateException) failure: Failed is recorded and the installed build is started.
        launched.Clear();
        var failed = UpdateApplier.Apply(request, exe =>
        {
            launched.Add(exe);
            return null;
        }, null, (i, n, b, l) => throw new InvalidOperationException("boom"));
        Assert.Equal(UpdateResult.Failed, failed.Result);
        Assert.Contains("boom", UpdateResult.Load(updates)!.Message);
        Assert.Single(launched);

        // A launch that throws never escapes either.
        var thrown = UpdateApplier.Apply(request, _ => throw new InvalidOperationException("no start"), null, (i, n, b, l) => true);
        Assert.Equal(UpdateResult.Ok, thrown.Result);
    }

    [Fact]
    public void A_later_swap_with_a_leftover_swap_folder_keeps_one_previous_build_and_loses_nothing()
    {
        var install = MakeBuild("install", "2026.10.01.1");
        var backupRoot = Path.Combine(_root, "backup");
        Assert.False(UpdateInstaller.Swap(install, MakeBuild("new1", "2026.11.03.1"), backupRoot, "2026.10.01.1", 2, 1, HeldFolder));

        // The next swap fails to file again: the leftover is set aside, the new old build is the one in _swap.
        Assert.False(UpdateInstaller.Swap(install, MakeBuild("new2", "2026.11.10.1"), backupRoot, "2026.11.03.1", 2, 1, HeldFolder));
        Assert.Equal("lib 2026.11.10.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
        Assert.Single(Directory.GetDirectories(backupRoot));
        Assert.Equal("lib 2026.11.03.1", File.ReadAllText(Path.Combine(UpdateInstaller.FindBackup(backupRoot, "install")!.Value.Unit, "data", "lib.dll")));

        // A normal swap then files properly and exactly one labelled previous build remains.
        Assert.True(UpdateInstaller.Swap(install, MakeBuild("new3", "2026.11.17.1"), backupRoot, "2026.11.10.1", 1, 1));
        var kept = Directory.GetDirectories(backupRoot);
        Assert.Single(kept);
        Assert.Equal("2026.11.10.1", Path.GetFileName(kept[0]));

        // A restore taken from a leftover _swap build works: the unit lives in the folder the swap sets aside.
        Assert.False(UpdateInstaller.Swap(install, MakeBuild("new4", "2026.11.24.1"), backupRoot, "2026.11.17.1", 2, 1, HeldFolder));
        var back = UpdateInstaller.FindBackup(backupRoot, "install")!.Value;
        Assert.True(UpdateInstaller.Swap(install, back.Unit, backupRoot, "2026.11.24.1", 1, 1));
        Assert.Equal("lib 2026.11.17.1", File.ReadAllText(Path.Combine(install, "data", "lib.dll")));
    }

    [Fact]
    public void The_install_unit_is_the_folder_or_the_macos_bundle()
    {
        Assert.Equal(Path.GetFullPath(Path.Combine(_root, "g")), UpdateInstaller.InstallUnitOf(Path.Combine(_root, "g", "Periapsis.exe"), UpdatePlatform.Windows));
        var app = Path.Combine(_root, "Apps", "Periapsis.app");
        Assert.Equal(Path.GetFullPath(app), UpdateInstaller.InstallUnitOf(Path.Combine(app, "Contents", "MacOS", "Periapsis"), UpdatePlatform.MacOS));
        Assert.Null(UpdateInstaller.InstallUnitOf(Path.Combine(_root, "x", "Periapsis"), UpdatePlatform.MacOS));
    }

    // ---- settings --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Update_settings_default_to_on_stable_and_round_trip_through_the_head_section()
    {
        var def = UpdateSettings.FromHead(null);
        Assert.True(def.CheckAtStart);
        Assert.False(def.DevChannel);
        Assert.True(def.CheckDue(DateTime.UtcNow));

        var now = new DateTime(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);
        var set = def.WithDevChannel(true).WithCheckAtStart(false).WithDeclined("2026.11.03.1").WithLastCheck(now);
        var head = set.ToHead(HeadSettings.Empty.With("other", "kept"));
        var back = UpdateSettings.FromHead(head);
        Assert.True(back.DevChannel);
        Assert.False(back.CheckAtStart);
        Assert.Equal("2026.11.03.1", back.DeclinedVersion);
        Assert.Equal(now, back.LastCheckUtc);
        Assert.Equal("kept", head.Get("other"));
        Assert.False(back.CheckDue(now.AddDays(1)));

        var on = back.WithCheckAtStart(true);
        Assert.False(on.CheckDue(now.AddHours(11)));
        Assert.True(on.CheckDue(now.AddHours(13)));
    }
}
