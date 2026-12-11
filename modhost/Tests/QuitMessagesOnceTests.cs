// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.ModHost.Native.Engine;
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2279: the quit messages (<c>OnApplicationQuit</c>, <c>OnDisable</c>, <c>OnDestroy</c>) reach a behaviour once. Unity sends each once; the stand-in
/// sent the quit again at every head exit and at the destroy that followed, so FAR's renderer was disposed twice (NullReferenceException at each
/// craft's removal) and its MainThread read a second quit as its shutdown (no settings saved after it).
/// </summary>
[Collection("NativeWorld")]
public sealed class QuitMessagesOnceTests
{
    /// <summary>Counts each quit message it receives.</summary>
    private sealed class Counted : MonoBehaviour
    {
        public int Quit, Disable, DestroyCalls;

        private void OnApplicationQuit() => Quit++;

        private void OnDisable() => Disable++;

        private void OnDestroy() => DestroyCalls++;
    }

    [Fact]
    public void DisableAllTwiceSendsEachQuitMessageOnce()
    {
        var runtime = EngineRuntime.Current;
        var b = new GameObject("quit-once-twice").AddComponent<Counted>();
        runtime.Tick(0.02f);
        runtime.Tick(0.02f);

        runtime.DisableAll();
        runtime.DisableAll();

        Assert.Equal(1, b.Quit);
        Assert.Equal(1, b.Disable);
        Assert.Equal(1, b.DestroyCalls);
    }

    [Fact]
    public void DestroyAfterQuitDoesNotSendOnDestroyAgain()
    {
        var runtime = EngineRuntime.Current;
        var go = new GameObject("quit-then-destroy");
        var b = go.AddComponent<Counted>();
        runtime.Tick(0.02f);
        runtime.Tick(0.02f);

        runtime.DisableAll();
        runtime.DestroyNow(go);

        Assert.Equal(1, b.DestroyCalls);
        Assert.Equal(1, b.Disable);
    }
}
