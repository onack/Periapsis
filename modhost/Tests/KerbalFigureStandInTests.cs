// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using System.Threading;
using Periapsis.Sim.World;
using UnityEngine;
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2190: the stand-in kerbal part carries the person's figure (its meshes and skin texture from the install's figure prefab), so KIS's portrait camera
/// (a camera that renders the part's model) draws the kerbal. Needs the install's data folder (<c>PERIAPSIS_MOD_CORPUS</c>, the KIS copy's install root).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class KerbalFigureStandInTests
{
    [KisCorpusFact]
    public void The_stand_in_kerbal_has_the_figures_meshes_with_a_skin_texture_and_keeps_its_bones()
    {
        var install = KasFromDllTests.ModRoot()!;
        var previous = NativeModuleProvider.KerbalFigureDataDirectory;
        try
        {
            NativeModuleProvider.KerbalFigureDataDirectory = Path.Combine(install, "KSP_x64_Data");
            var vessel = new GameObject("kerbal-vessel").AddComponent<Vessel>();
            var part = new GameObject("kerbalEVA").AddComponent<Part>();
            part.vessel = vessel;
            var eva = new ExternalEvaState("Jebediah Kerman", "Engineer", OnLadder: false, JetpackOn: false, Fuel: 5.0, Helmet: true, Female: false);

            // The figure is read on a worker: the steps that follow the first call pick it up when it has finished (a bounded wait).
            var deadline = DateTime.UtcNow.AddSeconds(120);
            var drawn = Array.Empty<MeshRenderer>();
            while (true)
            {
                NativeModuleProvider.ApplyEvaState(part, eva);
                drawn = part.transform.Find(NativeModuleProvider.KerbalFigureObjectName)?.GetComponentsInChildren<MeshRenderer>(true)
                    .Where(r => r.GetComponent<MeshFilter>()?.sharedMesh is { vertices.Length: > 0 }).ToArray() ?? drawn;
                if (drawn.Length > 0 || DateTime.UtcNow > deadline)
                    break;
                Thread.Sleep(50);
            }

            Assert.True(drawn.Length > 20, $"the figure has {drawn.Length} drawn meshes");
            Assert.Contains(drawn, r => r.sharedMaterial?.mainTexture is Texture2D { PeriapsisHasPixels: true });
            foreach (var name in NativeModuleProvider.KerbalBones.Select(b => b.Name))
                Assert.NotNull(part.transform.Find(name));

            // A second step adds no second figure.
            NativeModuleProvider.ApplyEvaState(part, eva);
            Assert.Single(part.transform.GetComponentsInChildren<Transform>(true), t => t.name == NativeModuleProvider.KerbalFigureObjectName);
        }
        finally
        {
            NativeModuleProvider.KerbalFigureDataDirectory = previous;
        }
    }
}
