// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2363 (C): a mod load that throws is visible. <see cref="NativeModuleProvider.LoaderFailure"/> keeps the exception, the provider runs on an empty
/// loader (every <c>SuppliesModule</c> answers false) and the load is not retried. No install is read: the load is the test's own faulted task.
/// </summary>
[Collection("NativeWorld")]
public sealed class NativeModuleProviderLoaderTests
{
    /// <summary>A provider over an empty install folder (no GameData folders): nothing to load, so a load result is only the test's seam.</summary>
    private static NativeModuleProvider EmptyInstallProvider()
    {
        var install = Path.Combine(CorpusCopy.RunRoot, "periapsis-2363c-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(install, "GameData"));
        return new NativeModuleProvider(install, Array.Empty<string>());
    }

    /// <summary>A load that throws makes the provider keep an empty loader: the failure is recorded, nothing is supplied, and it stays that way.</summary>
    [Fact]
    public void A_load_that_throws_is_recorded_and_the_provider_runs_without_the_mods()
    {
        var provider = EmptyInstallProvider();
        provider.UseLoaderLoadForTest(Task.FromException<NativeModLoader>(new InvalidOperationException("seam: the mod load threw")));

        Assert.Null(provider.LoaderFailure);
        Assert.False(provider.SuppliesModule("ModuleEnginesX"));
        Assert.Equal("InvalidOperationException: seam: the mod load threw", provider.LoaderFailure);

        // The failure is kept, not retried: the same answer on the next query, and the loader is the empty one.
        Assert.False(provider.SuppliesModule("ModuleEnginesX"));
        Assert.Equal("InvalidOperationException: seam: the mod load threw", provider.LoaderFailure);
        Assert.NotNull(provider.Loader);
        Assert.Empty(provider.Loader!.Assemblies);
    }

    /// <summary>A load that succeeds leaves <see cref="NativeModuleProvider.LoaderFailure"/> null.</summary>
    [Fact]
    public void A_load_that_succeeds_records_no_failure()
    {
        var provider = EmptyInstallProvider();
        provider.UseLoaderLoadForTest(Task.FromResult(new NativeModLoader()));

        Assert.False(provider.SuppliesModule("ModuleEnginesX"));
        Assert.Null(provider.LoaderFailure);
    }
}
