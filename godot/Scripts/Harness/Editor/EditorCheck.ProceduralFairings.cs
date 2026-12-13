// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// <c>editor-part-mods -mods-fairings</c> (native mod layer on, <c>PERIAPSIS_MODHOST_NATIVE_MODS</c> naming ProceduralFairings, ROUtils and
/// KSPCommunityFixes, an install with <c>GameData/ProceduralFairings</c>). A craft of a fairing base, a tank and a probe core on it and two fairing sides
/// on the base is loaded into the editor; the sides' meshes the mod built around the payload are read from the provider and from the drawn holders.
/// The craft is launched and staged twice (the sides, then the base's decoupler); the vessel count is written after each press.
/// Pictures: <c>editor-fairings-*.png</c>, <c>flight-fairings-*.png</c>.
/// </summary>
public sealed partial class EditorCheck
{
    private const string FairingHarnessCraft = "ship = Fairing Harness\nversion = periapsis-test\ntype = VAB\n\n"
        + "PART\n{\n\tpart = KzResizableFairingBase_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tlink = fuelTank_200\n\tlink = KzProcFairingSide1_300\n\tlink = KzProcFairingSide1_400\n"
        + "\tattN = top,fuelTank_200_0|0.5|0\n\tattN = connect01,KzProcFairingSide1_300_0.625|0.28125|0\n\tattN = connect02,KzProcFairingSide1_400_-0.625|0.28125|0\n}\n\n"
        + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,1.4375,0\n\trot = 0,0,0,1\n\tlink = probeCoreOcto.v2_500\n\tattN = top,probeCoreOcto.v2_500_0|0.9375|0\n\tattN = bottom,KzResizableFairingBase_100_0|-0.9375|0\n}\n\n"
        + "PART\n{\n\tpart = KzProcFairingSide1_300\n\tpos = 0.625,0.28125,0\n\trot = 0,0,0,1\n\tsym = KzProcFairingSide1_400\n\tistg = 1\n\tattN = connect,KzResizableFairingBase_100_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = KzProcFairingSide1_400\n\tpos = -0.625,0.28125,0\n\trot = 0,1,0,0\n\tsym = KzProcFairingSide1_300\n\tistg = 1\n\tattN = connect,KzResizableFairingBase_100_0|0|0\n}\n\n"
        + "PART\n{\n\tpart = probeCoreOcto.v2_500\n\tpos = 0,2.5620818,0\n\trot = 0,0,0,1\n\tattN = bottom,fuelTank_200_0|-0.1870818|0\n}\n\n";

    private void AddProcFairingsScript()
    {
        var report = new Dictionary<string, object?>();
        _report["procFairings"] = report;
        Do(() =>
        {
            var native = ExternalModules.Provider as Periapsis.ModHost.Native.NativeModuleProvider;
            report["layerOn"] = native is not null;
            report["failures"] = native?.Loader?.Failures.Select(f => f.Assembly + " " + f.Type + ": " + f.Reason).ToArray() ?? System.Array.Empty<string>();
            var path = Path.Combine(_outDir, "fairing-harness.craft");
            File.WriteAllText(path, FairingHarnessCraft);
            Editor.Clear();
            Check(Editor.LoadFile(path), "the fairing craft loads into the editor");
        });
        Wait(2.0); // the provider takes the craft a little after the rebuild; the sides' meshes are applied then
        Do(() =>
        {
            var entries = Editor.Draft.Entries;
            report["entries"] = entries.Count;
            var sides = new List<string>();
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].PartName != "KzProcFairingSide1")
                    continue;
                var meshes = ExternalModules.Provider?.EditorGeneratedMeshes(entries[i].EntryId);
                var vertices = meshes?.Sum(g => g.Positions.Length / 3) ?? 0;
                var drawn = Editor.Scene.MeshesOf(i).Select(m => $"{m.Name} {m.Mesh?.GetFaces().Length ?? 0} face points").ToArray();
                sides.Add($"{entries[i].EntryId}: provider {vertices} vertices; bounds {BoundsText(i)}; drawn {string.Join(", ", drawn)}");
                Check(vertices > 88, $"side {entries[i].EntryId} is drawn with the mesh the mod built ({vertices} vertices; the model file's has 88)");
            }
            report["sides"] = sides.ToArray();
            Check(sides.Count == 2, "the craft has two fairing sides");
            Editor.Scene.Camera.ClearFreeView();
            Editor.Scene.Camera.Distance = 11.0; // close enough that the two sides fill the picture
        });
        Wait(0.5);
        Do(() => Shot("editor-fairings-placed.png"));
        Do(() =>
        {
            Editor.Scene.Camera.ClearFreeView();
            Editor.TopBar.LaunchButton!.EmitSignal(Godot.BaseButton.SignalName.Pressed);
        });
        Add(() => Flight is { HubActive: false } && Flight.Session!.VesselCount >= 1 && _stepSeconds > 6.0);
        Do(() =>
        {
            report["vesselsOnPad"] = Flight!.Session!.VesselCount;
            report["massOnPadKg"] = Flight.Session.PrimaryPhysics?.Mass ?? double.NaN;
            Flight.FlightCamera!.Distance = 9.0;
            Shot("flight-fairings-pad.png");
            // The sides are pushed off where nothing holds them: the craft goes to a 100 km orbit first (a side dropped on the pad rests where it lands).
            Check(Flight.Session.DebugSetCircularOrbit(FlightSessionBootstrap.HomeBodyId, 100_000, out var orbitNote), "the craft goes to orbit: " + orbitNote);
        });
        Wait(2.0);
        Do(() =>
        {
            Flight!.FlightCamera!.Distance = 9.0;
            Shot("flight-fairings-orbit.png");
            Flight.Session!.SetControls(Flight.Session.CurrentControls with { StageRequested = true });
        });
        Wait(1.5);
        Do(() =>
        {
            report["vesselsAfterSides"] = Flight!.Session!.VesselCount;
            report["piecePushes"] = Flight.Session.ExternalPiecePushes;
            Check(Flight.Session.VesselCount == 3, $"the two sides leave as vessels of their own ({Flight.Session.VesselCount} vessels)");
            Check(Flight.Session.ExternalPiecePushes >= 2, $"the mod's decoupler pushed both sides ({Flight.Session.ExternalPiecePushes} pushes)");
            Flight.FlightCamera!.Distance = 14.0;
            Shot("flight-fairings-sides-off.png");
            Flight.Session.SetControls(Flight.Session.CurrentControls with { StageRequested = true });
        });
        Wait(2.0);
        Do(() =>
        {
            report["vesselsAfterBase"] = Flight!.Session!.VesselCount;
            Check(Flight.Session.VesselCount == 4, $"the base's decoupler separates the payload ({Flight.Session.VesselCount} vessels)");
            Shot("flight-fairings-base-off.png");
        });
    }
}
