// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Periapsis.Data.Parts;
using Periapsis.ModHost.Native;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

/// <summary>
/// The <c>kas-cable</c> scenario (plan 1762): the craft given by <c>-craft</c> (a KAS winch, the probe core and <c>KAS.W1</c>) stands on the pad, a second craft
/// (a probe core and <c>KAS.JS1</c>, the cable's port) is put on the ground about 4 m east of it, and the winch is linked to the port through KAS's own API
/// (<c>ILinkSource.LinkToTarget</c>, by reflection on the module objects the native layer built). One picture, <c>kas-cable.png</c>, of the two craft with the
/// link made. The rest length the flight holds is written to the log; a cable the head does not draw is reported as a gap, not a failure.
/// </summary>
public sealed partial class KasCableCheck
{
    public const string Scenario = "kas-cable";
    public const double LinkAtSeconds = 2.0;

    /// <summary>Plan 1877: the port is put this far east of the winch craft, past the rope's 4.22 m rest length, so the rope is stretched when it is linked.</summary>
    public const double PortMetres = 8.0;

    /// <summary>
    /// Plan 1877: the port is pulled out to <see cref="YankMetres"/> at this time. KAS's winch reels in only down to the cable length it had at the link
    /// (about the gap then), so a stretch comes from the craft moving apart, not from the winch: the rope then pulls the port back.
    /// </summary>
    public const double YankAtSeconds = 4.0;
    public const double YankMetres = 12.0;

    /// <summary>Plan 1877: the winch pays out (KAS <c>IWinchControl.ReleaseCable</c>) at this time; the port is then pulled out to <see cref="SecondYankMetres"/>, inside the new rope length.</summary>
    public const double ReleaseAtSeconds = 10.0;
    public const double SecondYankAtSeconds = 12.0;
    public const double SecondYankMetres = 20.0;

    /// <summary>Plan 1877: the winch reels in (KAS <c>IWinchControl.StretchCable</c>) at this time: the rope is shorter than the 20 m gap, and pulls the port back.</summary>
    public const double RetractAtSeconds = 16.0;

    /// <summary>The picture's time: 4 s, or <c>PERIAPSIS_KAS_SHOT_SECONDS</c> (plan 1770: a longer run shows whether the rope settles).</summary>
    public static readonly double ShotAtSeconds = double.TryParse(System.Environment.GetEnvironmentVariable("PERIAPSIS_KAS_SHOT_SECONDS"),
        NumberStyles.Float, CultureInfo.InvariantCulture, out var shot) && shot > LinkAtSeconds + 2.0 ? shot
        : Environment.GetEnvironmentVariable("PERIAPSIS_KAS_NEIGHBOUR") == "1" ? 60.0 // plan 2252: the switch, drift, pull back and round trip
        : Environment.GetEnvironmentVariable("PERIAPSIS_KAS_EVA") == "1" ? 36.0 : 20.0; // plan 2125: the person's walk with the connector takes longer

    /// <summary>
    /// Plan 2109 (<c>PERIAPSIS_KAS_WINDOW=1</c>): the winch's part-menu event "Open winches GUI" is pressed at <see cref="OpenWindowAtSeconds"/>, the window's
    /// "Release" button is clicked at <see cref="WindowReleaseAtSeconds"/>, and the picture (<c>kas-winch-window.png</c>) is taken at the shot time with the
    /// window up. The scripted pulls of plan 1877 are not run in this mode.
    /// </summary>
    public static readonly bool WindowMode = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_WINDOW") == "1";

    /// <summary>Plan 2124: the diameter KAS gives its cable (the pipe's cylinder is 0.035 m across), the limit for a drawn mod mesh with 10 % over.</summary>
    public const double KasCableDiameterMetres = 0.035;

    /// <summary>Plan 2124: the size of KAS's connector head model (the "head" mesh of its CommonConnector model, 0.119 x 0.119 x 0.150 m): its length, the limit for the thickness of a short mesh with 10 % over.</summary>
    public const double KasConnectorHeadMetres = 0.150;

    /// <summary>Plan 2124: twice the farthest vertex's distance from the line through the two farthest vertices (the mesh's axis): its thickness.</summary>
    internal static (double Thickness, double Length) CrossSection(float[] vertices)
    {
        var n = vertices.Length / 3;
        (int A, int B) axis = (0, 1);
        var best = -1.0;
        for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n; j++)
            {
                var d = Sq(vertices, i, j);
                if (d > best)
                {
                    best = d;
                    axis = (i, j);
                }
            }
        double ax = vertices[3 * axis.B] - vertices[3 * axis.A], ay = vertices[3 * axis.B + 1] - vertices[3 * axis.A + 1], az = vertices[3 * axis.B + 2] - vertices[3 * axis.A + 2];
        var len = Math.Sqrt(ax * ax + ay * ay + az * az);
        if (len < 1e-9)
            return (0.0, 0.0);
        // The axis is refined to run between the centres of the two ends (a long thin mesh's farthest pair of vertices is off its axis by a ring's width).
        double dx0 = ax / len, dy0 = ay / len, dz0 = az / len;
        double cAx = 0, cAy = 0, cAz = 0, cBx = 0, cBy = 0, cBz = 0;
        int nA = 0, nB = 0;
        for (var i = 0; i < n; i++)
        {
            var along = (vertices[3 * i] - vertices[3 * axis.A]) * dx0 + (vertices[3 * i + 1] - vertices[3 * axis.A + 1]) * dy0 + (vertices[3 * i + 2] - vertices[3 * axis.A + 2]) * dz0;
            if (along < len * 0.5)
            {
                cAx += vertices[3 * i]; cAy += vertices[3 * i + 1]; cAz += vertices[3 * i + 2]; nA++;
            }
            else
            {
                cBx += vertices[3 * i]; cBy += vertices[3 * i + 1]; cBz += vertices[3 * i + 2]; nB++;
            }
        }
        if (nA > 0 && nB > 0)
        {
            double rx = cBx / nB - cAx / nA, ry = cBy / nB - cAy / nA, rz = cBz / nB - cAz / nA;
            var rl = Math.Sqrt(rx * rx + ry * ry + rz * rz);
            if (rl > 1e-9)
                (dx0, dy0, dz0) = (rx / rl, ry / rl, rz / rl);
        }
        // Two directions across the axis; the mesh's extent along each.
        var (u0, u1, u2) = Math.Abs(dx0) < 0.9 ? (0.0, -dz0, dy0) : (dz0, 0.0, -dx0);
        var ul = Math.Sqrt(u0 * u0 + u1 * u1 + u2 * u2);
        (u0, u1, u2) = (u0 / ul, u1 / ul, u2 / ul);
        var (w0, w1, w2) = (dy0 * u2 - dz0 * u1, dz0 * u0 - dx0 * u2, dx0 * u1 - dy0 * u0);
        double uMin = double.MaxValue, uMax = double.MinValue, wMin = double.MaxValue, wMax = double.MinValue;
        for (var i = 0; i < n; i++)
        {
            double x = vertices[3 * i], y = vertices[3 * i + 1], z = vertices[3 * i + 2];
            var pu = x * u0 + y * u1 + z * u2;
            var pw = x * w0 + y * w1 + z * w2;
            uMin = Math.Min(uMin, pu);
            uMax = Math.Max(uMax, pu);
            wMin = Math.Min(wMin, pw);
            wMax = Math.Max(wMax, pw);
        }
        return (Math.Max(uMax - uMin, wMax - wMin), len);
    }

    private static double Sq(float[] v, int i, int j)
    {
        double dx = v[3 * i] - v[3 * j], dy = v[3 * i + 1] - v[3 * j + 1], dz = v[3 * i + 2] - v[3 * j + 2];
        return dx * dx + dy * dy + dz * dz;
    }

    /// <summary>
    /// Plan 2118 (<c>PERIAPSIS_KAS_HOOK=1</c>, with the window mode): the craft already carries a grappling hook on the winch's node (KAS linked the winch to it
    /// when the craft loaded), so no port craft is added and no link is made; the window's Release then lets the hook hang on the cable. The log says how
    /// many vessels there are, how far the hook is from the winch and what the cable is.
    /// </summary>
    public static readonly bool HookMode = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_HOOK") == "1";

    /// <summary>
    /// Plan 2126 (<c>PERIAPSIS_KAS_STRUT=1</c>): the craft given by <c>-craft</c> carries a telescopic joint (<c>KAS_TJ1</c>); the port craft stands
    /// <see cref="StrutPortMetres"/> east of it and the joint is linked to the port through KAS's API. At <see cref="YankAtSeconds"/> the port's held point is
    /// moved to <see cref="StrutYankMetres"/>: a rigid strut pulls it back to its length, so the separation read at the picture's time is the strut's, and the log
    /// line <c>kas-strut: HOLDS</c> or <c>FAILS</c> compares it with the link's rest length. <c>PERIAPSIS_KAS_STRUT_NOLINK=1</c> is the negative control: no link is
    /// made, the separation stays at the yank's and the check says FAILS.
    /// </summary>
    public static readonly bool StrutMode = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_STRUT") == "1";
    /// <summary>The port's distance (<c>PERIAPSIS_KAS_STRUT_PORT</c> overrides it: the tow bar links only inside 0.78 to 1.68 m and 60 degrees of its axis).</summary>
    /// <remarks>Plan 2234: the tow bar's default is 2.0 m: its anchor sits about 0.7 m from the pad's origin now (the bar stands out from the tank's side).</remarks>
    public static readonly double StrutPortMetres = double.TryParse(Environment.GetEnvironmentVariable("PERIAPSIS_KAS_STRUT_PORT"), NumberStyles.Float, CultureInfo.InvariantCulture, out var port) && port > 0
        ? port : Environment.GetEnvironmentVariable("PERIAPSIS_KAS_STRUT_PART")?.Trim() == "KAS_TB60" ? 2.0 : 1.3;
    public const double StrutYankMetres = 3.0;

    /// <summary>
    /// Plan 2245 (<c>PERIAPSIS_KAS_ORBIT=1</c>, with the round trip): the winch pair is in a circular orbit, not on the pad. The controlled craft
    /// (<see cref="WriteOrbitWinchCraft"/>) is spawned by the harness with <c>-site orbit</c>; the port is added in the same orbit <see cref="OrbitPortMetres"/>
    /// ahead of it along the track (<see cref="AddOrbitPort"/>), so the pair is linked in orbit and can go on rails together. A strut (the tow bar, the
    /// telescopic joint) is refused in orbit: KAS checks the port's angle to the strut's axis, which the along-track port does not meet (plan 2245 run 4).
    /// The pad's pulls and held point do not apply in orbit: the scripted pulls are skipped and the drift stands in for the yank.
    /// </summary>
    public static readonly bool OrbitMode = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_ORBIT") == "1";

    /// <summary>
    /// Plan 2251b: the strut's port in orbit sits across the track (along the orbit normal), perpendicular to the strut, which hangs along the track.
    /// <c>PERIAPSIS_KAS_ORBIT_TRACK=1</c> puts it ahead along the track instead (plan 2249's layout, which KAS refuses: the port is on the strut's line).
    /// </summary>
    public static readonly bool AcrossTrack = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_ORBIT_TRACK") != "1";

    /// <summary>Plan 2245: the port's distance in orbit: inside the winch's 4.22 m rope, so the rope is slack at the link and taut once the drift passes it.</summary>
    public const double OrbitPortMetres = 4.0;

    /// <summary>Plan 2249: the port's distance in orbit: the strut's (<see cref="StrutPortMetres"/>) with <c>PERIAPSIS_KAS_STRUT=1</c>, else the winch's.</summary>
    public static double OrbitPortDistance => StrutMode ? StrutPortMetres : OrbitPortMetres;

    /// <summary>Plan 2249: the drift's target in orbit: the strut's yank length with a strut, else the winch's.</summary>
    public static double OrbitDriftMetres => StrutMode ? StrutYankMetres : YankMetres;

    /// <summary>Plan 2245: a probe core with the winch (<c>KAS_W1</c>) hung 1 m below it, the winch's cable source in the orbit pair.</summary>
    public static string WriteOrbitWinchCraft(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var path = Path.Combine(outDir, "kas-orbit-winch.craft");
        File.WriteAllText(path, "ship = KAS Orbit Winch\nversion = periapsis-kas-cable\ntype = VAB\n\n"
            + "PART\n{\n\tpart = probeCoreCube_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n"
            + "PART\n{\n\tpart = KAS_W1_101\n\tpos = 0,-1,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n");
        return path;
    }

    /// <summary>
    /// Plan 2249: a probe core with the strut (<see cref="StrutPart"/>, the telescopic joint by default) hung 1 m below it, the orbit strut pair's craft.
    /// <c>PERIAPSIS_KAS_ORBIT_STRUT_ROT</c> (a quaternion x,y,z,w) turns the strut about the core, for the angle experiment: the default is the
    /// pad craft's unturned strut.
    /// </summary>
    public static string WriteOrbitStrutCraft(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var path = Path.Combine(outDir, "kas-orbit-strut.craft");
        var rot = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_ORBIT_STRUT_ROT")?.Trim();
        if (string.IsNullOrEmpty(rot))
            rot = "0,0,0,1";
        File.WriteAllText(path, "ship = KAS Orbit Strut\nversion = periapsis-kas-cable\ntype = VAB\n\n"
            + "PART\n{\n\tpart = probeCoreCube_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n"
            + "PART\n{\n\tpart = " + StrutPart + "_101\n\tpos = 0,-1,0\n\trot = " + rot + "\n\tistg = 0\n}\n\n");
        return path;
    }

    /// <summary>
    /// Plan 2245: the port in the controlled craft's orbit. Its mean anomaly is the controlled craft's now (its elements' mean anomaly advanced by the mean
    /// motion to the universal time) plus <see cref="StrutPortMetres"/> of arc, so the two craft keep that separation on rails (both are Kepler orbits of
    /// the same size and shape). The port is added at the current universal time, so its epoch is now.
    /// </summary>
    private void AddOrbitPort(string path)
    {
        var world = _session.World;
        var primary = world.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Vessel;
        var elements = primary.Elements;
        var bodyId = primary.DominantBodyId;
        var body = world.Bodies.First(b => b.Id == bodyId);
        var radius = body.EquatorialRadius ?? 0.0;
        var a = elements.SemiMajorAxis;
        var n = Math.Sqrt(body.Mu / (a * a * a));
        var meanNow = elements.MeanAnomaly + n * (_session.UniversalTime - elements.Epoch);
        var meanDeg = (meanNow + OrbitPortDistance / a) * 180.0 / Math.PI;
        var index = StrutMode && AcrossTrack
            ? _session.TryAddOrbitalVesselAcrossTrack(path, _catalogue!, _densities, bodyId, StrutPortMetres)
            : _session.TryAddOrbitalVessel(path, _catalogue!, _densities, bodyId, a - radius, meanDeg);
        if (index < 0)
        {
            _log("[Periapsis.Godot] kas-orbit: the port craft was not added in orbit");
            return;
        }
        _portIndex = index;
        _log($"[Periapsis.Godot] kas-orbit: port added in orbit at {a - radius:F0} m altitude, mean anomaly {meanDeg:F6} deg (controlled craft {(meanNow * 180.0 / Math.PI):F6} deg); "
            + $"separation {SeparationOf(DemoFreePlaySession.PrimaryVesselIndex, index):F4} m; vessels {world.Vessels.Count}");
    }

    private double SeparationOf(int a, int b) => (PositionOf(a) - PositionOf(b)).Magnitude;

    /// <summary>
    /// Plan 2219: the part the strut mode links. <c>KAS_TJ1</c> (default) is the telescopic joint on the <c>-craft</c>; <c>KAS_TB60</c> is the tow bar. The
    /// tow bar links only inside 0.78 to 1.68 m and with each end within 60 degrees of its axis, so <see cref="WriteTowBarPad"/> writes the pad craft with
    /// the bar turned to face the port (the native test's geometry) instead of the <c>-craft</c>'s hanging bar, whose axis points away from the port.
    /// </summary>
    public static readonly string StrutPart = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERIAPSIS_KAS_STRUT_PART"))
        ? "KAS_TJ1" : Environment.GetEnvironmentVariable("PERIAPSIS_KAS_STRUT_PART")!.Trim();
    public static bool TowBarMode => StrutMode && StrutPart == "KAS_TB60";

    /// <summary>The tow bar's rotation in the pad craft: turned about the craft's Z axis so its axis lies along the craft's X, toward the port (east).</summary>
    private const string TowBarFacingRot = "0,0,-0.7071,0.7071";


    /// <summary>
    /// Plan 2234: writes the pad craft for the tow bar case. The first craft (plan 2219: a lone probe core with the bar hung 1 m below it) tipped over on the
    /// pad, which is an unstable build and not a sim bug. This one stands on a wide base: a flat 1.25 m tank (<c>fuelTankSmallFlat</c>, its bottom disc on the
    /// pad), the probe core on the tank's top node, and the tow bar on the tank's side (radial) node, turned to face east where the port stands. The bar's
    /// centre of mass sits about 0.45 m east of the centre, inside the tank's 0.625 m radius. The tank's origin is the craft's origin.
    /// </summary>
    public static string WriteTowBarPad(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var path = Path.Combine(outDir, "kas-towbar-pad.craft");
        File.WriteAllText(path, "ship = KAS Tow Pad\nversion = periapsis-kas-cable\ntype = VAB\n\n"
            + "PART\n{\n\tpart = fuelTankSmallFlat_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n"
            + "PART\n{\n\tpart = probeCoreCube_101\n\tpos = 0,0.597,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n"
            + "PART\n{\n\tpart = KAS_TB60_102\n\tpos = 0.665,0,0\n\trot = " + TowBarFacingRot + "\n\tistg = 0\n}\n\n");
        return path;
    }

    private void LinkStrut()
    {
        if (ExternalModules.Provider is not NativeModuleProvider || Environment.GetEnvironmentVariable("PERIAPSIS_KAS_STRUT_NOLINK") == "1")
        {
            _log("[Periapsis.Godot] kas-strut: no link made (negative control or no provider)");
            return;
        }
        var linked = TryLinkStrut(logRefusals: true);
        _log("[Periapsis.Godot] kas-strut: LinkToTarget returned " + linked);
    }

    /// <summary>
    /// Asks KAS to link the strut's source part to the port (through its API), for each port the flight has. With <paramref name="logRefusals"/> a refusal is logged
    /// with KAS's own reason and the two parts' places (the angle and length checks read them); the tow bar's sweep asks without the log of each try.
    /// </summary>
    private bool TryLinkStrut(bool logRefusals)
    {
        if (ExternalModules.Provider is not NativeModuleProvider provider)
            return false;
        var source = provider.FlightModules("KASLinkSourceInteractive").FirstOrDefault();
        if (source.Module is null)
            return false;
        foreach (var port in provider.FlightModules("KASLinkTargetBase").Where(m => m.Vessel != source.Vessel))
        {
            var sourceIface = Iface(source.Module, "ILinkSource");
            var actorType = sourceIface.Assembly.GetType("KASAPIv2.LinkActorType")!;
            var linked = (bool)sourceIface.GetMethod("LinkToTarget", new[] { actorType, Iface(port.Module, "ILinkTarget") })!.Invoke(source.Module, new[] { Enum.Parse(actorType, "API"), port.Module })!;
            if (linked)
            {
                if (logRefusals)
                    _log($"[Periapsis.Godot] kas-strut: accepted; source part {PlaceOf(source.Module)}; target part {PlaceOf(port.Module)}; vessels {_session.World.Vessels.Count}");
                return true;
            }
            if (!logRefusals)
                continue;
            // Why KAS said no: its own checks, which the refusal text is read from, and the two parts' places.
            var reason = KasRefusalReasons(source.Module, port.Module, logCandidates: true);
            static string Place(object module) => PlaceOf(module);
            // Plan 2245: the two link types and the vessels' situations (the orbit pair's port is refused where the pad's is not).
            string Typed(object module)
            {
                try
                {
                    return LinkTypeOf(module) is { } type ? "\"" + type + "\"" : "null";
                }
                catch (Exception ex)
                {
                    return "unreadable (" + ex.GetType().Name + ")";
                }
            }
            var situation = $"vessel 0 held {(_session.World.Vessels[0].LandedBodyFixed is not null ? 1 : 0)}, vessel {(port.Vessel == source.Vessel ? "same" : "other")} held {(_session.World.Vessels.Count > 1 && _session.World.Vessels[1].LandedBodyFixed is not null ? 1 : 0)}";
            // Plan 2249: the sim's two positions: the session's (PositionOf) and the snapshot's (the record of each vessel, which the head's origin uses).
            var recordGap = _session.World.Vessels.Count > 1 ? (SimPresentationAdapter.VesselInertialPosition(_session.World, _session.World.Vessels[1].Vessel) - SimPresentationAdapter.VesselInertialPosition(_session.World, _session.World.Vessels[0].Vessel)).Magnitude : double.NaN;
            // The frame the head draws (CaptureFrame) and the scene position the vessel roots take (GodotFrames.Position).
            var frame = _session.CaptureFrame();
            var snapGap = frame.Vessels.Count > 1 ? (frame.Vessels[1].CameraLocalPositionExact - frame.Vessels[0].CameraLocalPositionExact).Magnitude : double.NaN;
            var sceneGap = frame.Vessels.Count > 1 ? (GodotFrames.Position(frame.Vessels[1]) - GodotFrames.Position(frame.Vessels[0])).Length() : float.NaN;
            situation += $"; sim separation {SeparationOf(0, 1):F3} m, record separation {recordGap:F3} m, snapshot separation {snapGap:F3} m, scene separation {sceneGap:F3} m, primary in physics {(_session.FlightMode == FlightMode.Physics ? 1 : 0)}";
            // Plan 2249: where the port lies in the controlled craft's own axes (sim inertial): the craft's up (Y) and forward (Z) dot the port's offset.
            if (_portIndex > 0 && _session.World.Vessels[0].Vessel is { } controlled)
            {
                var mu = _session.World.Bodies.First(b => b.Id == controlled.DominantBodyId).Mu;
                var rel0 = controlled.RelativeState(mu);
                var q = FlightControls.LookRotation(rel0.Velocity, rel0.Position);
                var off = PositionOf(_portIndex) - PositionOf(0);
                var n = off.Magnitude;
                var dotY = Periapsis.Sim.Math.Vec3.Dot(off,q.Rotate(Periapsis.Sim.Math.Vec3.UnitY)) / n;
                var dotZ = Periapsis.Sim.Math.Vec3.Dot(off,q.Rotate(Periapsis.Sim.Math.Vec3.UnitZ)) / n;
                var dotX = Periapsis.Sim.Math.Vec3.Dot(off,q.Rotate(Periapsis.Sim.Math.Vec3.UnitX)) / n;
                situation += $"; port offset {n:F3} m in the craft's axes: X {dotX:F3}, Y (up) {dotY:F3}, Z (forward) {dotZ:F3}";
            }
            _log($"[Periapsis.Godot] kas-strut: refused by KAS: {reason}; source part {Place(source.Module)}; target part {Place(port.Module)}; link types source {Typed(source.Module)} target {Typed(port.Module)}; {situation}");
        }
        return false;
    }

    /// <summary>
    /// Plan 2257: KAS's own link checks of a source module against a port, as text: <c>CheckBasicLinkConditions</c> (the reasons that fail, empty when none)
    /// and the four flags of <c>CheckCanLinkTo</c>, one at a time. Called through the source's type; a check that throws is reported with its exception. Used
    /// by the strut's refusal log and by the save and resume logs (the restored ends are checked the way a new link is).
    /// </summary>
    internal string KasRefusalReasons(object sourceModule, object portModule, bool logCandidates)
    {
        var candidates = sourceModule.GetType().GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Concat(sourceModule.GetType().GetInterfaces().SelectMany(i => i.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)))
            .Where(m => m.Name.Contains("CanLink", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("Check", StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .ToList();
        if (logCandidates)
            _log("[Periapsis.Godot] kas-strut: KAS methods named Check/CanLink: " + string.Join("; ", candidates.Select(m => m.DeclaringType?.Name + "." + m.Name + "(" + string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name)) + ") -> " + m.ReturnType.Name)));
        string Call(string name, object?[] args)
        {
            var m = candidates.FirstOrDefault(c => c.Name == name && c.GetParameters().Length == args.Length);
            if (m is null)
                return $"{name}: no such method";
            try
            {
                return $"{name} -> {Describe(m.Invoke(sourceModule, args))}";
            }
            catch (TargetInvocationException ex)
            {
                return $"{name} threw {ex.InnerException?.GetType().FullName}: {ex.InnerException?.Message}";
            }
        }
        // Plan 2231: KAS's own check is CheckBasicLinkConditions(ILinkTarget, bool) -> string[] (the reasons that fail, empty when none), which is the refusal's
        // text; CheckCanLinkTo has four flags. Plan 2249: the four flags one at a time, to see which check says no (the reason list above is empty).
        var reason = Call("CheckBasicLinkConditions", new object?[] { portModule, true }) + "; "
            + Call("CheckCanLinkTo", new object?[] { portModule, true, true, true });
        var flagged = new[] { (false, false, false), (true, false, false), (false, true, false), (false, false, true), (true, true, false), (true, false, true), (false, true, true) }
            .Select(f => $"({(f.Item1 ? 1 : 0)}{(f.Item2 ? 1 : 0)}{(f.Item3 ? 1 : 0)}) " + Call("CheckCanLinkTo", new object?[] { portModule, f.Item1, f.Item2, f.Item3 }));
        return reason + "; flags " + string.Join(", ", flagged);
    }

    /// <summary>Plan 2249: a KAS module's transform (position, up, forward), as text for the log.</summary>
    private static string PlaceOf(object module)
    {
        var t = module.GetType().GetProperty("transform")?.GetValue(module);
        string P(string n) => t?.GetType().GetProperty(n)?.GetValue(t)?.ToString() ?? "?";
        // The part's own transform and its vessel's transform, for the frame the host gives KAS.
        static object? Member(object? o, string name) => o is null ? null : o.GetType().GetProperty(name)?.GetValue(o) ?? o.GetType().GetField(name)?.GetValue(o);
        static string Pos(object? o) => Member(Member(o, "transform"), "position")?.ToString() ?? "?";
        var part = Member(module, "part");
        var vessel = Member(part, "vessel");
        return $"{P("position")} up {P("up")} fwd {P("forward")}; part at {Pos(part)}; vessel at {Pos(vessel)}";
    }

    /// <summary>
    /// Plan 2231: a value a mod returned, as text for the log: its type, and its public fields and properties (two levels down), so an object whose
    /// <c>ToString</c> is empty still says what it holds. A string or a number is its own text.
    /// </summary>
    internal static string Describe(object? value, int depth = 0)
    {
        if (value is null)
            return "null";
        var type = value.GetType();
        if (value is string s)
            return "\"" + s + "\"";
        if (type.IsPrimitive || type.IsEnum || value is decimal)
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "?";
        if (depth >= 2)
            return type.FullName + " (not expanded)";
        if (value is System.Collections.IEnumerable items)
        {
            var parts = new List<string>();
            foreach (var item in items)
            {
                if (parts.Count == 8)
                {
                    parts.Add("...");
                    break;
                }
                parts.Add(Describe(item, depth + 1));
            }
            return type.FullName + " [" + string.Join(", ", parts) + "]";
        }
        var members = new List<string>();
        foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            members.Add(f.Name + "=" + Member(() => f.GetValue(value), depth));
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.CanRead))
            members.Add(p.Name + "=" + Member(() => p.GetValue(value), depth));
        var text = type.FullName + " {" + string.Join(", ", members) + "}";
        return value.ToString() is { } str && str.Length > 0 && !str.StartsWith(type.FullName ?? "", StringComparison.Ordinal)
            ? text + " ToString \"" + str + "\"" : text;
    }

    private static string Member(Func<object?> read, int depth)
    {
        try
        {
            return Describe(read(), depth + 1);
        }
        catch (Exception ex)
        {
            return "unreadable (" + ex.GetType().Name + ")";
        }
    }

    private void FindWinch()
    {
        if (ExternalModules.Provider is not NativeModuleProvider provider)
            return;
        _winch = provider.FlightModules("KASLinkWinch").FirstOrDefault().Module;
        _log($"[Periapsis.Godot] kas-hook: winch {(_winch is null ? "missing" : "found")}, vessels {_session.World.Vessels.Count}");
    }
    public const double OpenWindowAtSeconds = 3.0;
    public const double WindowReleaseAtSeconds = 5.0;
    private bool _windowOpened, _windowReleased, _strutRead;

    private double _nextTrace;
    private double _nextLean;
    private bool _aimWaitLogged;
    private double _lastSecondMark = -1;
    private int _lastSecondRecomputes;

    private readonly DemoFreePlaySession _session;
    private readonly PartCatalogue? _catalogue;
    private readonly IReadOnlyDictionary<string, double>? _densities;
    private readonly string _outDir;
    private readonly Action<string> _saveShot;
    private readonly Action<string> _log;
    private readonly Action _finish;
    private readonly Func<(int Drawn, int Builds)>? _heads;
    private readonly Action? _frame;
    private bool _added, _linked, _shot, _idleMarked, _yanked, _released, _secondYanked, _retracted;
    private object? _winch;
    private int _portIndex = -1;
    private (int Drawn, int Builds) _idleStart;
    private int _idleRecomputes;

    public KasCableCheck(DemoFreePlaySession session, PartCatalogue? catalogue, IReadOnlyDictionary<string, double>? densities, string outDir,
        Action<string> saveShot, Action<string> log, Action finish, Func<(int Drawn, int Builds)>? heads = null, Action? frame = null)
    {
        _frame = frame;
        _session = session;
        _catalogue = catalogue;
        _densities = densities;
        _outDir = outDir;
        _saveShot = saveShot;
        _log = log;
        _finish = finish;
        _heads = heads;
    }

    public static bool IsScenario(string? scenario) => string.Equals(scenario, Scenario, StringComparison.OrdinalIgnoreCase);

    /// <summary>Called once a frame before the session steps; the simulated time is the harness's.</summary>
    public void DriveBeforeStep(double simSeconds)
    {
        if (EvaMode)
        {
            DriveEva(simSeconds); // plan 2125: a person takes the winch's connector, walks and plugs it into the socket on the other craft
            return;
        }
        // Plan 2254: a resumed run starts with the pair the save holds (nothing is added or linked).
        if (ResumeMode && !_added)
            StartResumed(simSeconds);
        if (ResumeMode && _linked && !_resumeLogged && simSeconds >= 1.0) // the resumed parts are made by the first steps
            LogResumed(simSeconds);
        // Plan 2233: the tow bar's port is added at TowBarPortAddSeconds, as the native test adds it (see that constant).
        if (!_added && simSeconds >= (TowBarMode ? TowBarPortAddSeconds : 1.0))
        {
            _added = true;
            if (!HookMode)
                AddPort();
        }
        // Plan 2219: the tow bar's port is turned about the pad until KAS accepts the link (see AimTowBar); that sweep sets the link itself.
        if (_added && !_linked && TowBarMode && StrutMode && _aim < 3)
            AimTowBar(simSeconds);
        if (_added && !_linked && !TowBarMode && simSeconds >= (OrbitMode ? OrbitLinkAtSeconds : LinkAtSeconds))
        {
            _linked = true;
            _linkedAt = simSeconds;
            if (HookMode)
                FindWinch();
            else if (StrutMode)
                LinkStrut();
            else
                Link();
            if (OrbitMode)
            {
                // Plan 2245: no pad pulls in orbit (the port's held point is a pad point); the drift after the round trip is the pull.
                _yanked = _released = _secondYanked = _retracted = true;
            }
        }
        // Plan 2254: the save is written after the link and before the pull (PERIAPSIS_KAS_SAVE=1); the run ends there.
        if (SaveMode && _linked && !_saved && simSeconds >= _linkedAt + SaveAfterLinkSeconds)
            SaveLinkedFlight(simSeconds);
        // Plan 1765: the head's builds and the provider's recomputes over the second before the picture: a link that is still must build nothing.
        // Plan 1765: the picture is framed on the two craft (the flight camera would show the pad from afar); set each frame from the link on.
        if (_linked && !_shot)
            _frame?.Invoke();
        // Plan 1877: the port is pulled out (stretching the rope), the winch pays out, the port is pulled out again, then the winch reels in.
        if (WindowMode)
            DriveWindow(simSeconds);
        if (HookMode && ExtendMode && _windowReleased)
            DriveExtend(simSeconds);
        // Plan 2219: the pull comes two seconds after the link, and no earlier than YankAtSeconds (the tow bar's sweep links after 1 s).
        if (!WindowMode && _linked && !_yanked && simSeconds >= Math.Max(YankAtSeconds, _linkedAt + 2.0))
        {
            _yanked = true;
            MovePort(StrutMode ? StrutYankMetres : YankMetres);
        }
        if (NeighbourMode)
            DriveNeighbour(simSeconds);
        if ((StrutMode || OrbitMode) && RoundTripMode && _linked)
            DriveRoundTrip(simSeconds);
        // Plan 2245: once the round trip is over, the port drifts out in orbit to the strut's yank length: the stretched link is what puts the pair back into physics.
        // Plan 2252: the neighbour run drifts the port itself (DriveNeighbour), before the round trip.
        if (OrbitMode && !NeighbourMode && RoundTripMode && _linked && _roundTripPhase == 4 && !_drifted)
        {
            _drifted = true;
            _driftAt = simSeconds;
            DriftPortInOrbit();
        }
        if (OrbitMode && _drifted && simSeconds >= _nextDriftLog)
        {
            _nextDriftLog = simSeconds + 0.5;
            _log($"[Periapsis.Godot] kas-drift: t {simSeconds:F1} s, {LinkState()}, held {(_session.World.Vessels[0].LandedBodyFixed is not null ? 1 : 0)}{(_session.World.Vessels[1].LandedBodyFixed is not null ? 1 : 0)}, primary {(_session.PrimaryPhysics is null ? "rails" : "physics")}");
        }
        if (StrutMode && _linked && !_shot && simSeconds >= ShotAtSeconds - 0.5 && !_strutRead)
        {
            _strutRead = true;
            var rest = _session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength : double.NaN;
            var apart = Separation();
            var holds = _session.VesselLinks.Count > 0 && Math.Abs(apart - rest) < 0.75; // the link measures between its anchors, the separation between the craft's centres
            _log($"[Periapsis.Godot] kas-strut: {(holds ? "HOLDS" : "FAILS")}: apart {apart.ToString("F3", CultureInfo.InvariantCulture)} m, link rest {rest.ToString("F3", CultureInfo.InvariantCulture)} m, yanked to {StrutYankMetres:F1} m, links {_session.VesselLinks.Count}");
        }
        if (!WindowMode && !StrutMode && _linked && !_released && simSeconds >= ReleaseAtSeconds)
        {
            _released = true;
            WinchCall("ReleaseCable");
        }
        // Two seconds after the release, so the longer rest has taken effect (run 5 pulled the port out in the same tick and the old rest pulled it back).
        if (!WindowMode && !StrutMode && _released && !_secondYanked && simSeconds >= SecondYankAtSeconds)
        {
            _secondYanked = true;
            MovePort(SecondYankMetres);
        }
        if (!WindowMode && !StrutMode && _linked && !_retracted && simSeconds >= RetractAtSeconds)
        {
            _retracted = true;
            WinchCall("StretchCable");
        }
        // Plan 2234: the tow bar's lean, every 0.5 s: the craft's up (the sim's Z axis, which reads 1 against the pad's inertial radial at spawn) against
        // that radial (the body-fixed radial reads 15 degrees on an unmoved craft, so it is not used). X and Y are logged too.
        if (TowBarMode && StrutMode && !_shot && simSeconds >= _nextLean && _session.World.Vessels.Count > 0)
        {
            _nextLean = simSeconds + 0.5;
            var body = _session.World.Vessels[0].Vessel.DominantBodyId;
            if (_session.World.BodyPositions.TryGetValue(body, out var centre))
            {
                var radial = (PositionOf(0) - centre).Normalized;
                var att = _session.EffectiveAttitude;
                var ux = Vec3.Dot(att.Rotate(Vec3.UnitX), radial);
                var uy = Vec3.Dot(att.Rotate(Vec3.UnitY), radial);
                var uz = Vec3.Dot(att.Rotate(Vec3.UnitZ), radial);
                _log($"[Periapsis.Godot] kas-lean: t {simSeconds:F2} s, up Z tilt {Math.Acos(Math.Min(1.0, Math.Abs(uz))) * 180 / Math.PI:F2} deg (dot {uz:F5}), X dot {ux:F4}, Y dot {uy:F4} (inertial radial)");
            }
        }
        // Plan 1877 trace (PERIAPSIS_KAS_TRACE=1): every 0.25 s, the primary's mode, its physics speed, held flags and the separation.
        if (_linked && !_shot && Environment.GetEnvironmentVariable("PERIAPSIS_KAS_TRACE") == "1" && simSeconds >= _nextTrace)
        {
            _nextTrace = simSeconds + 0.25;
            var phys = _session.PrimaryPhysics;
            _log($"[Periapsis.Godot] kas-trace: t {simSeconds:F2} s, primary {(phys is null ? "rails" : "physics")}, speed {(phys is { } p ? p.Velocity.Magnitude.ToString("F4", CultureInfo.InvariantCulture) : "-")} m/s"
                + $", landed {(_session.IsLanded ? 1 : 0)}, held {(_session.World.Vessels[0].LandedBodyFixed is not null ? 1 : 0)}{(_session.World.Vessels[1].LandedBodyFixed is not null ? 1 : 0)}"
                + $", rest {(_session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength.ToString("F4", CultureInfo.InvariantCulture) : "NaN")}, apart {Separation():F4} m");
        }
        if (_linked && !_idleMarked && simSeconds >= ShotAtSeconds - 1.0)
        {
            _idleMarked = true;
            _idleStart = _heads?.Invoke() ?? (-1, -1);
            _idleRecomputes = (ExternalModules.Provider as NativeModuleProvider)?.RenderRecomputes ?? -1;
        }
        // Plan 1770: the provider's recomputes and the head's builds per second of the link (at rest and while moving).
        if (_linked && !_shot && ExternalModules.Provider is NativeModuleProvider perSecond && simSeconds >= _lastSecondMark + 1.0)
        {
            var total = perSecond.RenderRecomputes;
            // Plan 1785: the link's count and rest length, how far each craft moved in the second, their separation and which craft is held on the surface.
            var moved0 = MovedSince(0);
            var moved1 = MovedSince(1);
            if (HookMode && _lastSecondMark >= 0)
                _log($"[Periapsis.Godot] kas-hook: t {simSeconds:F1} s, vessels {_session.World.Vessels.Count}, session links {_session.VesselLinks.Count}, rest "
                    + (_session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength.ToString("F3", CultureInfo.InvariantCulture) : "NaN")
                    + $" m, hook {(_session.World.Vessels.Count > 1 ? Separation().ToString("F3", CultureInfo.InvariantCulture) : "-")} m from the winch craft");
            else if (_lastSecondMark >= 0 && _session.World.Vessels.Count > 1)
                _log($"[Periapsis.Godot] kas-cable: t {simSeconds:F1} s, recomputes in the last second {total - _lastSecondRecomputes}, head builds {_heads?.Invoke().Builds ?? -1}"
                    + $", session links {_session.VesselLinks.Count}, rest "
                    + (_session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength.ToString("F4", CultureInfo.InvariantCulture) : "NaN")
                    + $" m, vessel 0 moved {moved0:F4} m, vessel 1 moved {moved1:F4} m, apart {Separation():F3} m"
                    + $", held {(_session.World.Vessels[0].LandedBodyFixed is not null ? 1 : 0)}{(_session.World.Vessels[1].LandedBodyFixed is not null ? 1 : 0)}");
            _lastSecondMark = Math.Floor(simSeconds);
            _lastSecondRecomputes = total;
        }
        if (_linked && !_shot && simSeconds >= ShotAtSeconds)
        {
            _shot = true;
            Directory.CreateDirectory(_outDir);
            _saveShot(Path.Combine(_outDir, WindowMode ? "kas-winch-window.png" : "kas-cable.png"));
            _log($"[Periapsis.Godot] kas-cable: picture taken, vessels {_session.World.Vessels.Count}, session links {_session.VesselLinks.Count}");
            LogRenderObjects();
            _finish();
        }
    }

    /// <summary>Writes the port craft and puts it on the ground beside the controlled one (the session's own loader, by reflection).</summary>
    /// <summary>
    /// Plan 2244 (<c>PERIAPSIS_KAS_ROUNDTRIP=1</c>, with the strut mode): after the pull, the controlled craft goes onto rails (rails warp at
    /// <see cref="RoundTripWarp"/>), stays there <see cref="RoundTripRailsGameSeconds"/> of game time, and comes back to physics at 1x. The link state (the
    /// session's links, the host's joints, the joints it broke) is logged at each phase, so a link that survives the trip reads as HOLDS at the picture.
    /// </summary>
    public static readonly bool RoundTripMode = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_ROUNDTRIP") == "1";
    public const double RoundTripAtSeconds = 8.0;
    public const double RoundTripWarp = 100.0;
    public const double RoundTripRailsGameSeconds = 60.0;
    private int _roundTripPhase;
    private double _roundTripStartUt;
    /// <summary>Plan 2245: how long the round trip waits at 1x for physics to come back before it says the craft stayed on rails.</summary>
    public const double RoundTripPhysicsWaitSeconds = 15.0;
    private double _roundTripBackAt = -1;

    /// <summary>Plan 2245: the orbit pair is linked this late (the port's link type is read a few seconds after it is built; at 2 s KAS refused it).</summary>
    /// <remarks>Plan 2249: <c>PERIAPSIS_KAS_ORBIT_LINK_S</c> overrides it (the link time experiment).</remarks>
    public static readonly double OrbitLinkAtSeconds = double.TryParse(Environment.GetEnvironmentVariable("PERIAPSIS_KAS_ORBIT_LINK_S"), NumberStyles.Float, CultureInfo.InvariantCulture, out var linkAt) && linkAt > 0
        ? linkAt : 6.0;
    private bool _drifted;
    private double _driftAt = -1, _nextDriftLog;

    /// <summary>
    /// Plan 2252 (<c>PERIAPSIS_KAS_NEIGHBOUR=1</c>, with the orbit pair and <c>PERIAPSIS_KAS_ROUNDTRIP=1</c>): the winch pair is two neighbours, not the
    /// controlled craft. A third craft is added in the orbit (<see cref="NeighbourThirdMetres"/> ahead of the winch), control moves to it, the port is drifted
    /// out, the pair pulls back toward rest with no craft of the pair controlled, and only then does the round trip (rails warp, back to 1x) start.
    /// </summary>
    public static readonly bool NeighbourMode = OrbitMode && Environment.GetEnvironmentVariable("PERIAPSIS_KAS_NEIGHBOUR") == "1";
    /// <summary>Plan 2252: the third craft's distance ahead of the winch along the track (m): inside the load range and the unpack range of the pair.</summary>
    public const double NeighbourThirdMetres = 150.0;
    /// <summary>Plan 2252: control moves to the third craft this long after the link.</summary>
    public const double NeighbourSwitchAfterSeconds = 3.0;
    /// <summary>Plan 2252: the port drifts out this long after the switch.</summary>
    public const double NeighbourDriftAfterSeconds = 3.0;
    /// <summary>Plan 2252: the pull back is measured this long after the drift (the rope draws the port back to rest by then).</summary>
    public const double NeighbourPullBackSeconds = 10.0;
    private bool _switched, _pulledBack, _holdsLogged;
    private double _switchedAt = -1, _holdsAt = -1;

    /// <summary>
    /// Plan 2245: moves the port along the orbit until it is <see cref="StrutYankMetres"/> from the controlled craft (its elements' mean anomaly advanced, the
    /// same semi-major axis, so the pair stays in one orbit). The rope is stretched by the drift, which takes the controlled craft into physics
    /// (<c>VesselLinkStretchedFor</c>), so the link is measured on the physics side after the rails trip.
    /// </summary>
    private void DriftPortInOrbit()
    {
        if (_portIndex < 0)
            return;
        var world = _session.World;
        var port = world.Vessels[_portIndex].Vessel;
        var el = port.Elements;
        var a = el.SemiMajorAxis;
        var body = world.Bodies.First(b => b.Id == port.DominantBodyId);
        var n = Math.Sqrt(body.Mu / (a * a * a));
        var now = _session.UniversalTime;
        var meanNow = el.MeanAnomaly + n * (now - el.Epoch);
        var gap = SeparationOf(_pairA, _portIndex);
        if (StrutMode && AcrossTrack)
        {
            // Plan 2251b: across the track, along the orbit normal, at the port's own velocity: the stretch is the normal's, the orbit stays the controlled craft's.
            var portRel = port.RelativeState(body.Mu);
            var normal = Vec3.Cross(portRel.Position, portRel.Velocity).Normalized;
            var offsetPosition = portRel.Position + normal * (OrbitDriftMetres - gap);
            var state = new Periapsis.Sim.Orbit.StateVector(offsetPosition, portRel.Velocity);
            var elements = Periapsis.Sim.Orbit.TwoBody.ElementsFromState(body.Mu, state, now, port.DominantBodyId);
            world.ReplaceVessel(_portIndex, new Periapsis.Sim.Vessel.RailsVessel(port.DominantBodyId, elements, now, port.Name));
        }
        else
        {
            var moved = el with { MeanAnomaly = meanNow + (OrbitDriftMetres - gap) / a, Epoch = now };
            world.ReplaceVessel(_portIndex, new Periapsis.Sim.Vessel.RailsVessel(port.DominantBodyId, moved, now, port.Name));
        }
        // Plan 2247: the port is in physics (the rope keeps it there), and its physics state would ignore the record moved above: its next unpack reads the record.
        _session.ForgetNeighbourPhysics(_portIndex);
        var keys = $"winch key {_session.ExternalVesselKey(_pairA)[^6..]}, port key {_session.ExternalVesselKey(_portIndex)[^6..]}";
        _log($"[Periapsis.Godot] kas-drift: {keys}; pack changes so far: {string.Join("; ", (ExternalModules.Provider as NativeModuleProvider)?.PackChangeLog ?? new List<string>())}");
        _log($"[Periapsis.Godot] kas-drift: port moved along the orbit from {gap:F3} m to {OrbitDriftMetres:F1} m apart; links {_session.VesselLinks.Count}, "
            + $"rest {(_session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength.ToString("F3", CultureInfo.InvariantCulture) : "NaN")} m");
    }

    /// <summary>The warp the harness steps this frame at while the round trip is on rails (null: 1x, the default).</summary>
    public double? Rate => RoundTripMode && (_roundTripPhase == 1 || _roundTripPhase == 2) ? RoundTripWarp : null;

    private string LinkState()
    {
        var host = ExternalModules.Provider as NativeModuleProvider;
        var rest = _session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength : double.NaN;
        return $"ut {_session.UniversalTime:F1}, mode {_session.FlightMode}, session links {_session.VesselLinks.Count} (rest {rest:F3} m), "
            + $"host joints {host?.LinkJoints().Count ?? -1}, joints broken {host?.JointsBroken ?? -1}, apart {(_session.World.Vessels.Count > 1 ? Separation() : double.NaN):F3} m, "
            + $"pack sent {host?.PackMessagesSent ?? -1}, unpack sent {host?.UnpackMessagesSent ?? -1}";
    }

    private void DriveRoundTrip(double simSeconds)
    {
        if (_roundTripPhase == 0 && simSeconds >= Math.Max(RoundTripAtSeconds, _linkedAt + 2.0) && _yanked && (!NeighbourMode || _pulledBack))
        {
            var clamped = _session.ClampWarpRate(RoundTripWarp);
            _roundTripStartUt = _session.UniversalTime;
            _roundTripPhase = 1;
            _log($"[Periapsis.Godot] kas-roundtrip: to rails at {RoundTripWarp:F0}x (clamp grants {clamped:F0}x): {LinkState()}");
        }
        else if (_roundTripPhase == 1 && _session.FlightMode == FlightMode.Rails)
        {
            _roundTripPhase = 2;
            _log($"[Periapsis.Godot] kas-roundtrip: on rails: {LinkState()}");
        }
        else if (_roundTripPhase == 2 && _session.UniversalTime - _roundTripStartUt >= RoundTripRailsGameSeconds)
        {
            _roundTripPhase = 3;
            _log($"[Periapsis.Godot] kas-roundtrip: back to 1x after {RoundTripRailsGameSeconds:F0} s on rails: {LinkState()}");
        }
        else if (_roundTripPhase == 3 && _session.FlightMode == FlightMode.Physics)
        {
            _roundTripPhase = 4;
            _log($"[Periapsis.Godot] kas-roundtrip: in physics again: {LinkState()}");
        }
        else if (_roundTripPhase == 3 && _roundTripBackAt < 0)
            _roundTripBackAt = simSeconds;
        else if (_roundTripPhase == 3 && simSeconds - _roundTripBackAt >= RoundTripPhysicsWaitSeconds)
        {
            // Plan 2245: a craft in orbit at 1x can stay on rails (nothing asks for physics); the run says so and ends the round trip here.
            _roundTripPhase = 4;
            _log($"[Periapsis.Godot] kas-roundtrip: still on rails {RoundTripPhysicsWaitSeconds:F0} s after the warp dropped to 1x: {LinkState()}");
        }
    }

    /// <summary>
    /// Plan 2252: the neighbour run. The third craft is added and control moves to it (the pair's indices follow the switch), the port is drifted out,
    /// and the pull back is logged; the holds check follows the round trip (phase 4) five seconds on.
    /// </summary>
    private void DriveNeighbour(double simSeconds)
    {
        if (!_linked || !_yanked)
            return;
        if (!_switched && simSeconds >= _linkedAt + NeighbourSwitchAfterSeconds)
        {
            _switched = true;
            _switchedAt = simSeconds;
            var third = AddOrbitNeighbour();
            if (third < 0)
            {
                _log("[Periapsis.Godot] kas-neighbour: the third craft was not added in orbit");
                return;
            }
            var winchPid = _session.World.Vessels[_pairA].Pid;
            var portPid = _session.World.Vessels[_portIndex].Pid;
            var refusal = _session.SwitchControlTo(third);
            _pairA = IndexOfPid(winchPid);
            _pairB = IndexOfPid(portPid);
            _portIndex = _pairB;
            _log($"[Periapsis.Godot] kas-neighbour: control switched to the third craft (index {third}): {(refusal ?? "accepted")}; winch index {_pairA}, port index {_pairB}, "
                + $"controlled craft {(_session.PrimaryPhysics is null ? "rails" : "physics")}, {LinkState()}");
        }
        if (_switched && !_drifted && simSeconds >= _switchedAt + NeighbourDriftAfterSeconds)
        {
            _drifted = true;
            _driftAt = simSeconds;
            DriftPortInOrbit();
        }
        if (_drifted && !_pulledBack && simSeconds >= _driftAt + NeighbourPullBackSeconds)
        {
            _pulledBack = true;
            _log($"[Periapsis.Godot] kas-neighbour: {NeighbourPullBackSeconds:F0} s after the drift: {LinkState()}, controlled craft {(_session.PrimaryPhysics is null ? "rails" : "physics")}");
        }
        if (_roundTripPhase == 4 && _holdsAt < 0)
            _holdsAt = simSeconds;
        if (_holdsAt >= 0 && !_holdsLogged && simSeconds >= _holdsAt + 5.0)
        {
            _holdsLogged = true;
            var rest = _session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength : double.NaN;
            var apart = Separation();
            var holds = _session.VesselLinks.Count > 0 && Math.Abs(apart - rest) < 0.75; // the link measures between its anchors, the separation between the craft's centres
            _log($"[Periapsis.Godot] kas-neighbour: {(holds ? "HOLDS" : "FAILS")} 5 s after the round trip: apart {apart.ToString("F3", CultureInfo.InvariantCulture)} m, "
                + $"link rest {rest.ToString("F3", CultureInfo.InvariantCulture)} m, {LinkState()}");
        }
    }

    /// <summary>Plan 2252: a probe core (the third craft) in the winch pair's orbit, <see cref="NeighbourThirdMetres"/> ahead of the winch. Its index, or -1.</summary>
    private int AddOrbitNeighbour()
    {
        if (_catalogue is null)
            return -1;
        Directory.CreateDirectory(_outDir);
        var path = Path.Combine(_outDir, "kas-orbit-third.craft");
        File.WriteAllText(path, "ship = KAS Orbit Third\nversion = periapsis-kas-cable\ntype = VAB\n\nPART\n{\n\tpart = probeCoreCube_200\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n");
        var world = _session.World;
        var winch = world.Vessels[_pairA].Vessel;
        var elements = winch.Elements;
        var bodyId = winch.DominantBodyId;
        var body = world.Bodies.First(b => b.Id == bodyId);
        var radius = body.EquatorialRadius ?? 0.0;
        var a = elements.SemiMajorAxis;
        var n = Math.Sqrt(body.Mu / (a * a * a));
        var meanNow = elements.MeanAnomaly + n * (_session.UniversalTime - elements.Epoch);
        var meanDeg = (meanNow + NeighbourThirdMetres / a) * 180.0 / Math.PI;
        var index = _session.TryAddOrbitalVessel(path, _catalogue, _densities, bodyId, a - radius, meanDeg);
        _log($"[Periapsis.Godot] kas-neighbour: third craft added in orbit at index {index}, {NeighbourThirdMetres:F0} m ahead of the winch; vessels {world.Vessels.Count}");
        return index;
    }

    private void AddPort(double? metres = null)
    {
        if (_catalogue is null)
        {
            _log("[Periapsis.Godot] kas-cable: no part catalogue; the port craft is not added");
            return;
        }
        Directory.CreateDirectory(_outDir);
        var path = Path.Combine(_outDir, "kas-port.craft");
        var text = new StringBuilder("ship = KAS Port\nversion = periapsis-kas-cable\ntype = VAB\n\n");
        foreach (var (part, pos) in new[] { ("probeCoreCube_200", "0,0,0"), (EvaMode && Environment.GetEnvironmentVariable("PERIAPSIS_KAS_EVA_PART") == "KAS_RTS1" ? "KAS_PortPylon_201" : "KAS_JS1_201", "0,-1,0") })
            text.Append("PART\n{\n\tpart = " + part + "\n\tpos = " + pos + "\n\trot = 0,0,0,1\n\tistg = 0\n}\n\n");
        File.WriteAllText(path, text.ToString());
        if (OrbitMode)
        {
            AddOrbitPort(path); // plan 2245: the port goes into the controlled craft's orbit, not onto the pad
            return;
        }

        var beside = PointEast(metres ?? (StrutMode ? StrutPortMetres : PortMetres));
        var body = _session.World.Bodies.First(b => b.Id == _session.PadBodyId);
        var load = typeof(DemoFreePlaySession).GetMethod("TryAddCraftFromFile", BindingFlags.NonPublic | BindingFlags.Static)!;
        object?[] args = { _session.World, body, beside, true, 0.0, path, _catalogue, _densities, null, 0.0, null, _session.Localization, null, null };
        var added = (bool)load.Invoke(null, args)!;
        if (added)
        {
            _portIndex = _session.World.Vessels.Count - 1;
            _session.World.SetLandedBodyFixed(_portIndex, beside);
        }
        _log($"[Periapsis.Godot] kas-cable: port craft added on the ground: {added}; vessels {_session.World.Vessels.Count}");
    }

    /// <summary>Plan 1765: the render objects the provider holds (count, owner, shape, extent) and the head's draw counts, with the idle second's counts.</summary>
    private void LogRenderObjects()
    {
        if (ExternalModules.Provider is not NativeModuleProvider provider)
            return;
        var objects = provider.RenderObjects();
        _log($"[Periapsis.Godot] kas-cable: render objects {objects.Count}, recomputes {provider.RenderRecomputes}"
            + (_idleMarked ? $" (idle second: recomputes {_idleRecomputes} -> {provider.RenderRecomputes}, head builds/drawn {_idleStart.Builds}/{_idleStart.Drawn} -> "
                + (_heads?.Invoke() is { } now ? $"{now.Builds}/{now.Drawn}" : "n/a") + ")" : ""));
        foreach (var o in objects) // Plan 1783: every object (it was the first eight), so a count can be explained record by record
        {
            var n = o.Vertices.Length / 3;
            var min = new double[] { double.MaxValue, double.MaxValue, double.MaxValue };
            var max = new double[] { double.MinValue, double.MinValue, double.MinValue };
            for (var i = 0; i < n; i++)
                for (var k = 0; k < 3; k++)
                {
                    min[k] = Math.Min(min[k], o.Vertices[3 * i + k]);
                    max[k] = Math.Max(max[k], o.Vertices[3 * i + k]);
                }
            if (!o.IsLine && n > 1)
            {
                // Plan 2124: the drawn mesh's cross-section: the farthest pair of vertices is its axis, the farthest vertex from that axis its radius. A
                // KAS cable is 35 mm across; a primitive cube (KAS's invisible interaction collider) is about 0.8 m by the same measure.
                var (thickness, length) = CrossSection(o.Vertices);
                // A long mesh is a cable (35 mm); a short one is KAS's head model or a joint sphere (up to the head's 0.15 m, which no cube of 1 m is).
                var (limit, what) = length > 0.5 ? (KasCableDiameterMetres, "cable") : (KasConnectorHeadMetres, "connector head");
                _log($"[Periapsis.Godot] kas-cable: mesh {length:F3} m long, cross-section {thickness:F3} m across (KAS's {what}: at most {limit * 1.1:F3} m) -> "
                    + (thickness <= limit * 1.1 ? "ok" : $"FAIL: a drawn mod mesh is thicker than KAS's {what}"));
            }
            _log($"[Periapsis.Godot] kas-cable:   {(o.IsLine ? "line" : "mesh")} part {o.PartId} active {o.Active} points {n} triangles {(o.Triangles?.Length ?? 0) / 3} "
                + $"box ({min[0]:F2},{min[1]:F2},{min[2]:F2})..({max[0]:F2},{max[1]:F2},{max[2]:F2}) colour {o.Colour[0]:F2},{o.Colour[1]:F2},{o.Colour[2]:F2} "
                + $"texture {o.TexturePath ?? "none"} uvs {o.Uvs?.Length / 2 ?? 0}");
        }
    }

    /// <summary>Plan 1785: the inertial position of vessel <paramref name="index"/> now (zero when it is not there).</summary>
    private Vec3 PositionOf(int index) => _session.TryVesselInertialPosition(index, out var p) ? p : Vec3.Zero;

    private readonly Vec3[] _markPositions = { Vec3.Zero, Vec3.Zero };

    /// <summary>Plan 1785: how far vessel <paramref name="index"/> moved since the last mark (metres); the mark moves to now.</summary>
    private double MovedSince(int index)
    {
        var now = PositionOf(index);
        var moved = (now - _markPositions[index]).Magnitude;
        _markPositions[index] = now;
        return moved;
    }

    /// <summary>Plan 1785: the distance between the two craft now (metres).</summary>
    private double Separation() => NeighbourMode ? SeparationOf(_pairA, _pairB) : (PositionOf(0) - PositionOf(1)).Magnitude;

    /// <summary>Plan 2252: the winch pair's indices (the winch and the port) in the world now: the neighbour run's switch moves them.</summary>
    private int _pairA = DemoFreePlaySession.PrimaryVesselIndex, _pairB = 1;

    private int IndexOfPid(string? pid)
    {
        for (var i = 0; i < _session.World.Vessels.Count; i++)
            if (pid is not null && _session.World.Vessels[i].Pid == pid)
                return i;
        return -1;
    }

    /// <summary>Links the winch's cable to the port's cable target through KAS's API (LinkToTarget with the API actor).</summary>
    private void Link()
    {
        if (ExternalModules.Provider is not NativeModuleProvider provider)
        {
            _log("[Periapsis.Godot] kas-cable: no native module provider (set PERIAPSIS_MODHOST_NATIVE=1 and PERIAPSIS_MODHOST_NATIVE_MODS=KAS)");
            return;
        }
        // The winch is the KAS winch module; the port is the target module that takes a cable (its link type is the cable one).
        var winch = provider.FlightModules("KASLinkWinch").FirstOrDefault();
        var port = provider.FlightModules("KASLinkTargetBase").Where(m => LinkTypeOf(m.Module) == "MdCable").FirstOrDefault();
        if (winch.Module is null || port.Module is null)
        {
            _log($"[Periapsis.Godot] kas-cable: winch {(winch.Module is null ? "missing" : "found")}, cable port {(port.Module is null ? "missing" : "found")}");
            return;
        }
        _winch = winch.Module;
        var source = Iface(winch.Module, "ILinkSource");
        var target = Iface(port.Module, "ILinkTarget");
        var actorType = source.Assembly.GetType("KASAPIv2.LinkActorType")!;
        var api = Enum.Parse(actorType, "API");
        var linked = source.GetMethod("LinkToTarget", new[] { actorType, target })!.Invoke(winch.Module, new[] { api, port.Module });
        // Plan 1785: the session makes the link from the joint in its next physics step (SyncVesselLinks), so the count here is 0 by design; the
        // per-second lines after the link show the link (plan 1785 run: one link, rest 4.22 m, from the first second).
        _log("[Periapsis.Godot] kas-cable: LinkToTarget returned " + Convert.ToString(linked, CultureInfo.InvariantCulture)
            + "; session links before the next step " + _session.VesselLinks.Count);
    }

    /// <summary>
    /// Plan 1877: the body-fixed point <paramref name="metres"/> from the pad along the port's bearing (east when no aim has turned it), raised by the controlled
    /// craft's aft clearance as the session raises its own pad craft. Plan 2219: the bearing is turned about the pad's vertical by <see cref="_portBearing"/>.
    /// </summary>
    private Vec3 PointEast(double metres)
    {
        var pad = _session.PadBodyFixedPosition;
        var east = Vec3.Cross(Vec3.UnitZ, pad).Normalized;
        var north = Vec3.Cross(pad.Normalized, east);
        var dir = east * Math.Cos(_portBearing) + north * Math.Sin(_portBearing);
        return (pad + dir * metres).Normalized * (pad.Magnitude + _session.AftClearance);
    }

    /// <summary>Plan 2219: the port's bearing from the pad (radians, from east toward north about the pad's vertical); zero is east.</summary>
    private double _portBearing;
    /// <summary>Plan 2219: a stand-in transform's vector (position or axis) as x, y, z: the stand-in names its components in lower case.</summary>
    private static (double X, double Y, double Z) Vec(object transform, string property)
    {
        var v = transform.GetType().GetProperty(property)?.GetValue(transform);
        if (v is null)
            return (0, 0, 0);
        double Get(string n)
        {
            var t = v.GetType();
            var raw = t.GetField(n)?.GetValue(v) ?? t.GetField(n.ToLowerInvariant())?.GetValue(v)
                ?? t.GetProperty(n)?.GetValue(v) ?? t.GetProperty(n.ToLowerInvariant())?.GetValue(v) ?? 0.0;
            return Convert.ToDouble(raw, CultureInfo.InvariantCulture);
        }
        return (Get("X"), Get("Y"), Get("Z"));
    }
    /// <summary>Plan 2219: the aim's state: 0 not started, 1 trying a bearing, 3 done (linked or given up).</summary>
    private int _aim;
    private int _aimIndex;
    private double _aimAt;
    /// <summary>Plan 2219: the simulated time the link step was taken (the pull follows it by two seconds).</summary>
    private double _linkedAt;

    /// <summary>Plan 2219: the bearings tried in turn (12 steps of 30 degrees from east, settled for a second each).</summary>
    private const int AimSteps = 12;
    private const double AimStepRadians = 30.0 * Math.PI / 180.0;
    /// <summary>
    /// Plan 2233: the settle before each try is short: with 1.0 s the first try came at about 1.2 s and KAS refused it (the craft is tipped by then); with 0.2 s
    /// the first try (about 0.8 s into the flight) was accepted. The attitude at 1.2 s was not measured.
    /// </summary>
    private const double AimSettleSeconds = 0.2;
    /// <summary>
    /// Plan 2233: the tow bar's port is added this many seconds into the flight, as the native test adds it. Later, the sim's pad craft with the bar below its core
    /// has tipped on the pad (attitude dynamics: 77 degrees from the pad's radial about 2.5 s into the flight, measured in the head), and KAS refuses every bearing.
    /// </summary>
    public const double TowBarPortAddSeconds = 0.2;

    /// <summary>
    /// Plan 2219: the tow bar's port is turned about the pad's vertical until KAS accepts the link. The bar links only within 60 degrees of its axis at each end,
    /// and the harness does not know the pad craft's heading in the stand-in's frame (a trial turn of the port did not come back as a plain rotation of the
    /// stand-in's bearing), so each bearing is tried in turn: the port is moved, the harness waits <see cref="AimSettleSeconds"/> so the transforms follow, and
    /// KAS's own <c>LinkToTarget</c> decides. The first accepted bearing is kept; a failed try leaves nothing linked. When none is accepted the link is
    /// recorded as refused (the strut check then says FAILS, with the log of every try).
    /// </summary>
    private void AimTowBar(double simSeconds)
    {
        if (_aim == 0)
        {
            if (simSeconds < TowBarPortAddSeconds || ExternalModules.Provider is not NativeModuleProvider provider)
                return;
            var bar = provider.FlightModules("KASLinkSourceInteractive").FirstOrDefault();
            var port = provider.FlightModules("KASLinkTargetBase").FirstOrDefault(m => m.Vessel != bar.Vessel);
            if (bar.Module is null || port.Module is null)
            {
                // the native host builds a part's modules a few frames after the craft lands: wait for them (logged once, with the counts)
                if (!_aimWaitLogged)
                {
                    _aimWaitLogged = true;
                    _log($"[Periapsis.Godot] kas-aim: waiting for modules at {simSeconds:F2} s: bar {(bar.Module is null ? "none" : "found")}, port {(port.Module is null ? "none" : "found")}, source modules {provider.FlightModules("KASLinkSourceInteractive").Count()}, target modules {provider.FlightModules("KASLinkTargetBase").Count()}, vessels {_session.World.Vessels.Count}");
                }
                return;
            }
            // The heights of the two nodes as the stand-in has them (the bar is hung level with the port's node, see TowBarDropMetres).
            var barP = Vec(bar.Module.GetType().GetProperty("transform")!.GetValue(bar.Module)!, "position");
            var portP = Vec(port.Module.GetType().GetProperty("transform")!.GetValue(port.Module)!, "position");
            _aim = 1;
            _aimIndex = 0;
            _portBearing = 0;
            MovePort(StrutPortMetres);
            _aimAt = simSeconds;
            _log($"[Periapsis.Godot] kas-aim: bar node {barP.Y:F2} m, port node {portP.Y:F2} m above the pad's frame origin");
            return;
        }
        if (_aim != 1 || simSeconds < _aimAt + AimSettleSeconds)
            return;
        // The stand-in's places after the settle: the port's node should move with the turn, and the bar's axis is what KAS checks.
        if (ExternalModules.Provider is NativeModuleProvider at)
        {
            var bar = at.FlightModules("KASLinkSourceInteractive").FirstOrDefault();
            var port = at.FlightModules("KASLinkTargetBase").FirstOrDefault(m => m.Vessel != bar.Vessel);
            if (bar.Module is not null && port.Module is not null)
            {
                var barT = bar.Module.GetType().GetProperty("transform")!.GetValue(bar.Module)!;
                var portT = port.Module.GetType().GetProperty("transform")!.GetValue(port.Module)!;
                var p = Vec(portT, "position");
                var b = Vec(barT, "position");
                var u = Vec(barT, "up");
                _log($"[Periapsis.Godot] kas-aim: try {_aimIndex} places: bar {b.X:F2},{b.Y:F2},{b.Z:F2} axis {u.X:F2},{u.Y:F2},{u.Z:F2}; port {p.X:F2},{p.Y:F2},{p.Z:F2}");
                // Plan 2231: the sim's own vector from the pad craft to the port (inertial, shown in the stand-in's axes: Y and Z swapped) against the stand-in's.
                var simPad = PositionOf(0);
                var simPort = PositionOf(_portIndex);
                var sd = simPort - simPad;
                var stand = (p.X - b.X, p.Y - b.Y, p.Z - b.Z);
                _log($"[Periapsis.Godot] kas-aim: try {_aimIndex} sim pad->port {sd.X:F3},{sd.Z:F3},{sd.Y:F3} (stand-in axes) {sd.Magnitude:F3} m; stand-in bar->port {stand.Item1:F3},{stand.Item2:F3},{stand.Item3:F3} {Math.Sqrt(stand.Item1 * stand.Item1 + stand.Item2 * stand.Item2 + stand.Item3 * stand.Item3):F3} m");
            }
        }
        var accepted = TryLinkStrut(logRefusals: _aimIndex == 0);
        _log($"[Periapsis.Godot] kas-aim: try {_aimIndex} at {_portBearing * 180 / Math.PI:F0} deg from east: KAS {(accepted ? "accepts" : "refuses")} the link");
        if (accepted)
        {
            _aim = 3;
            _linked = true;
            _linkedAt = simSeconds;
            return;
        }
        _aimIndex++;
        if (_aimIndex >= AimSteps)
        {
            _aim = 3;
            _linked = true; // no bearing was accepted: the strut check below reports the missing link
            _linkedAt = simSeconds;
            _log("[Periapsis.Godot] kas-aim: no bearing accepted; the link is not made");
            return;
        }
        _portBearing = _aimIndex * AimStepRadians;
        MovePort(StrutPortMetres);
        _aimAt = simSeconds;
    }

    /// <summary>Plan 1877: moves the port's held point to <paramref name="metres"/> east of the pad (a pull on the port, as a drift would do).</summary>
    private void MovePort(double metres)
    {
        if (_portIndex < 0)
            return;
        _session.World.SetLandedBodyFixed(_portIndex, PointEast(metres));
        _log($"[Periapsis.Godot] kas-cable: port moved to {metres:F1} m east of the pad; rest {(_session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength.ToString("F4", CultureInfo.InvariantCulture) : "NaN")} m");
    }

    /// <summary>Plan 2109: the part menu's "Open winches GUI", then a click on the window's "Release" button, and a log line for each step.</summary>
    private void DriveWindow(double simSeconds)
    {
        if (_winch is null || ExternalModules.Provider is not NativeModuleProvider provider)
            return;
        if (!_windowOpened && simSeconds >= OpenWindowAtSeconds)
        {
            _windowOpened = true;
            // The part module's event list and the event by name, by reflection (the module is the native layer's own object).
            var events = _winch.GetType().GetField("Events")?.GetValue(_winch) ?? _winch.GetType().GetProperty("Events")?.GetValue(_winch);
            var item = events?.GetType().GetProperty("Item", new[] { typeof(string) })?.GetValue(events, new object[] { "OpenGuiEvent" });
            item?.GetType().GetMethod("Invoke", Type.EmptyTypes)?.Invoke(item, null);
            _log($"[Periapsis.Godot] kas-window: OpenGuiEvent pressed ({(item is null ? "event not found" : "found")})");
        }
        if (_windowOpened && !_windowReleased && simSeconds >= WindowReleaseAtSeconds)
        {
            _windowReleased = true;
            var window = provider.GuiWindows().FirstOrDefault(w => w.Owner.Contains("ControllerWinchRemote", StringComparison.Ordinal));
            _log($"[Periapsis.Godot] kas-window: window {(window is null ? "not drawn" : "drawn: '" + window.Title + "', " + window.Elements.Count + " elements")}");
            var release = window?.Elements.FirstOrDefault(e => e.Text == "Release");
            if (release is not null)
            {
                provider.GuiInput(new ExternalGuiInput(ExternalGuiInputKind.Click, release.Key));
                _log("[Periapsis.Godot] kas-window: Release clicked in the window");
            }
        }
    }

    /// <summary>
    /// Plan 2120 (<c>PERIAPSIS_KAS_EXTEND=1</c>, with the hook mode): after the Release the winch reels in to nothing (part-menu "Retract cable"), then pays out
    /// again ("Extend cable"). Pictures at the stops (<c>kas-hook-*.png</c>); the log gives the vessel count, the hook's distance and the cable length each second.
    /// </summary>
    public static readonly bool ExtendMode = Environment.GetEnvironmentVariable("PERIAPSIS_KAS_EXTEND") == "1";
    private int _extendStep;

    private void DriveExtend(double simSeconds)
    {
        if (_winch is null)
            return;
        var steps = new (double At, string Event, string Shot)[]
        {
            (8.0, "ToggleRetractCableEvent", "kas-hook-released.png"),
            (20.0, "", "kas-hook-mid.png"),
            (32.0, "", "kas-hook-retracted.png"), // 50 m at about 2 m/s ends before this
            (32.5, "ToggleExtendCableEvent", ""),
            (35.5, "", "kas-hook-extended.png"),
        };
        if (_extendStep >= steps.Length || simSeconds < steps[_extendStep].At)
            return;
        var (_, ev, shot) = steps[_extendStep++];
        if (shot != "")
        {
            Directory.CreateDirectory(_outDir);
            _saveShot(Path.Combine(_outDir, shot));
            _log($"[Periapsis.Godot] kas-hook: picture {shot}, vessels {_session.World.Vessels.Count}, hook {(_session.World.Vessels.Count > 1 ? Separation().ToString("F3", CultureInfo.InvariantCulture) : "-")} m from the winch craft");
        }
        if (ev != "")
        {
            var events = _winch.GetType().GetField("Events")?.GetValue(_winch) ?? _winch.GetType().GetProperty("Events")?.GetValue(_winch);
            var item = events?.GetType().GetProperty("Item", new[] { typeof(string) })?.GetValue(events, new object[] { ev });
            item?.GetType().GetMethod("Invoke", Type.EmptyTypes)?.Invoke(item, null);
            _log($"[Periapsis.Godot] kas-hook: {ev} pressed ({(item is null ? "event not found" : "found")})");
        }
    }

    /// <summary>Plan 1877: one KAS winch call (<c>IWinchControl</c>, by reflection), logged with the rest length it leaves.</summary>
    private void WinchCall(string method)
    {
        if (_winch is null)
            return;
        Iface(_winch, "IWinchControl").GetMethod(method)!.Invoke(_winch, null);
        _log($"[Periapsis.Godot] kas-cable: winch {method} called; rest {(_session.VesselLinks.Count > 0 ? _session.VesselLinks[0].Tether.RestLength.ToString("F4", CultureInfo.InvariantCulture) : "NaN")} m");
    }

    /// <summary>The link type a KAS peer is configured for (<c>MdCable</c>, <c>MdHose</c>, ...), read through its interface.</summary>
    private static string? LinkTypeOf(object module) => (string?)Iface(module, "ILinkPeer").GetProperty("cfgLinkType")!.GetValue(module);

    private static Type Iface(object module, string name) => module.GetType().GetInterfaces().First(i => i.Name == name);
}
