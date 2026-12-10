// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 387: a sim-driven Munsplorer ascent that logs, per phase, the delta-v the engines spent, the ideal and the losses.</summary>
[Trait("Tier", "Install")]
public class DvAudit387Tests
{
    private readonly ITestOutputHelper _out;
    public DvAudit387Tests(ITestOutputHelper o) => _out = o;
    private void W(string line)
    {
        _out.WriteLine(line);
        var f = Environment.GetEnvironmentVariable("DVAUDIT_LOG");
        if (!string.IsNullOrEmpty(f)) File.AppendAllText(f, line + Environment.NewLine);
    }

    private (double Dv, double Grav, double Drag, double MassLeft, double Seconds, double Apo, double Peri) FlyAscent(string root, string craftPath, double kickDeg, double kickAlt, bool verbose, out DemoFreePlaySession session, double sasKick = 0)
    {
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root),
            CraftPath = craftPath,
            RequestRunway = false,
            SpawnOnPad = true,
        });
        var s = result.Session;
        session = s;
        const double dt = 1.0 / 50.0;
        for (var i = 0; i < 50; i++) s.Step(dt);
        s.TryGetPrimaryRelativeState(out var st0, out var body);
        var east = st0.Velocity.Normalized;
        var omega = Vec3.Cross(st0.Position, st0.Velocity) / st0.Position.SqrMagnitude;
        double dvSpent = 0, dvGrav = 0, dvDrag = 0, t = 0, lastStage = -10, lastLog = -100, peakThrust = 0, lastThr = 0;
        var phase = "ascent";
        double phaseDv = 0, phaseGrav = 0, phaseDrag = 0, phaseStart = 0;
        double lastApo = 0, lastPeri = 0;
        var kicked = false;
        void EndPhase(string name)
        {
            if (verbose) W($"PHASE {name}: HUD total dV now {s.BuildFlightHudSnapshot()?.CraftTotalDeltaV:F1}; t {phaseStart:F0}-{t:F0}s dV engines {phaseDv:F1} (gravity {phaseGrav:F1}, drag residual {phaseDrag:F1}) mass {s.PrimaryInventory!.TotalMassKg:F0}");
            phaseDv = phaseGrav = phaseDrag = 0; phaseStart = t;
        }
        for (var i = 0; i < 60 * 50 * 10; i++)
        {
            s.TryGetPrimaryRelativeState(out var st, out _);
            var r = st.Position; var alt = r.Magnitude - 600_000.0;
            var up = r.Normalized;
            var v = st.Velocity;
            var vs = v - Vec3.Cross(omega, r);
            var hud = s.BuildFlightHudSnapshot();
            var apo = hud?.ApoapsisAltitudeMetres ?? 0;
            var peri = hud?.PeriapsisAltitudeMetres ?? 0;
            lastApo = apo; lastPeri = peri;
            double throttle = 1;
            Vec3 dir;
            var horiz = (east - up * Vec3.Dot(east, up)).Normalized;
            var vr = Vec3.Dot(v, up);
            var kickNow = false;
            if (phase == "ascent")
            {
                var pitch = alt < 250 ? 90.0 : System.Math.Min(88.0, 90.0 * (1 - System.Math.Pow(System.Math.Min(1.0, (alt - 250) / kickAlt), kickDeg)));
                if (sasKick > 0) pitch = alt < 250 || kicked ? 90.0 : 90.0 - sasKick;
                var pr = pitch * System.Math.PI / 180;
                dir = (up * System.Math.Sin(pr) + horiz * System.Math.Cos(pr)).Normalized;
                if (sasKick > 0 && alt >= 250 && !kicked) { kicked = true; kickNow = true; }
                if (apo >= 100_000 && alt > 0) { throttle = 0; EndPhase("ascent to apo 100 km"); phase = "coast"; }
            }
            else if (phase == "coast")
            {
                throttle = 0;
                dir = (v - up * vr).Normalized;
                if (vr < 60 && alt > 70_000) { EndPhase("coast"); phase = "circ"; }
            }
            else
            {
                var vh = v - up * vr;
                var need = System.Math.Sqrt(body.Mu / r.Magnitude) - vh.Magnitude;
                dir = (vh.Normalized + up * System.Math.Clamp(-vr / 80.0, -0.4, 0.4)).Normalized;
                throttle = need > 0 ? System.Math.Min(1.0, need / 15.0 + 0.05) : 0;
                if (peri >= 99_000 || need <= 0) { EndPhase("circularise"); break; }
            }
            var ax = s.ThrustAxisBody.Normalized;
            var cross = Vec3.Cross(ax, dir);
            var ang = System.Math.Atan2(cross.Magnitude, Vec3.Dot(ax, dir));
            var q = cross.SqrMagnitude < 1e-20 ? Quat.Identity : Quat.FromAxisAngle(cross, ang);
            if (sasKick <= 0 || phase != "ascent" || kickNow || !kicked)
                s.SetPrimaryAttitude(q);
            if (kickNow) { s.StabilityAssistEnabled = true; s.StabilityHoldMode = Periapsis.Sim.Physics.StabilityHoldMode.Prograde; kickNow = false; }
            var norm = lastThr > 0.02 ? s.AppliedThrustNewtons / lastThr : 0;
            if (throttle < 0.01) peakThrust = 0;
            peakThrust = System.Math.Max(peakThrust, norm);
            var stageNow = i == 10 || (t - lastStage > 1.5 && i > 20 && peakThrust > 0 && norm < 0.6 * peakThrust && throttle > 0.5 && lastThr > 0.5 && s.CurrentStage > 0);
            lastThr = throttle;
            if (stageNow) { lastStage = t; peakThrust = 0; if (verbose) W($"STAGE at t={t:F1} alt={alt:F0} mass={s.PrimaryInventory!.TotalMassKg:F0}"); }
            var m0 = s.PrimaryInventory!.TotalMassKg;
            s.SetControls(new FlightControls(throttle, q, 0, 0, 0, StageRequested: stageNow));
            var pBefore = s.PrimaryAmbientPressureAtm;
            s.Step(dt);
            var thr = s.AppliedThrustNewtons;
            var d = thr / m0 * dt;
            dvSpent += d; phaseDv += d;
            var g = body.Mu / r.SqrMagnitude;
            var vn = v.Magnitude;
            var gl = thr > 0 && vn > 1 ? g * (vr / vn) * dt : 0;
            dvGrav += gl; phaseGrav += gl;
            s.TryGetPrimaryRelativeState(out var stN, out _);
            var aRes = (stN.Velocity - v) / dt - r * (-body.Mu / (r.Magnitude * r.SqrMagnitude)) - dir * (thr / m0);
            var drag = -Vec3.Dot(aRes, v.Normalized) * dt;
            if (vn > 1 && alt < 70_000) { dvDrag += drag; phaseDrag += drag; }
            t += dt;
            if (verbose && t - lastLog >= 10)
            {
                lastLog = t;
                var eng = string.Join(" ", s.EngineReadouts().Where(e => e.Activated).Select(e => $"{e.PartName}:{e.ThrustNewtons / 1000:F0}kN"));
                var fpa = System.Math.Atan2(Vec3.Dot(vs, up), (vs - up * Vec3.Dot(vs, up)).Magnitude) * 180 / System.Math.PI;
                W($"pitch={hud?.PitchDegrees:F1} fpa={fpa:F1} aoa={s.LastAir.DensityRatio:F3} t={t:F0} alt={alt:F0} vs={vs.Magnitude:F0} v={vn:F0} apo={apo:F0} peri={peri:F0} p={pBefore:F3}atm m={s.PrimaryInventory!.TotalMassKg:F0} T={thr / 1000:F1}kN thr={throttle:F2} stage={s.CurrentStage} [{eng}]");
            }
        }
        return (dvSpent, dvGrav, dvDrag, s.PrimaryInventory!.TotalMassKg, t, lastApo, lastPeri);
    }

    [InstallFact]
    public void Munsplorer_ascent_costs_what_the_rocket_equation_and_the_stage_rows_say()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craftPath = Path.Combine(root, "Ships", "VAB", "PT Series Munsplorer.craft");
        Assert.True(File.Exists(craftPath), "missing in the install: " + craftPath);
        var r = FlyAscent(root, craftPath, 0.5, 45_000, true, out var s);
        W($"ASCENT engine dV {r.Dv:F0} (gravity {r.Grav:F0}, drag {r.Drag:F0}) time {r.Seconds:F0}s mass left {r.MassLeft:F0} apo {r.Apo:F0} peri {r.Peri:F0} HUD dV left {s.BuildFlightHudSnapshot()?.CraftTotalDeltaV:F0}");
        // an orbit above the atmosphere for well under the 3,400-3,700 m/s a stock-like ascent costs, and the drag stays modest
        Assert.InRange(r.Dv, 3000, 3500);
        Assert.InRange(r.Drag, -50, 250);
        Assert.True(r.Peri > 85_000, "the flown ascent must end in orbit");
        // the editor total of 6,820 (plan 471 weighed the pilot's 45 kg and read 6,769; plan 475's seat reduction takes it back to the original's 6,820) minus what was spent (plus the sea-level Isp shortfall of the first stage, under 5 %) is what the readout still shows
        var left = s.BuildFlightHudSnapshot()!.Value.CraftTotalDeltaV;
        Assert.InRange(6820 - left - r.Dv, 0, 0.06 * r.Dv + 200);
    }

    [InstallFact]
    public void Munsplorer_physics_warp_burn_keeps_dv_and_mass_consistent_and_a_long_warp_coast_drains_nothing()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craftPath = Path.Combine(root, "Ships", "VAB", "PT Series Munsplorer.craft");
        Assert.True(File.Exists(craftPath), "missing in the install: " + craftPath);

        // A long warp coast drains nothing.
        var coastResult = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root),
            CraftPath = craftPath,
            RequestRunway = false,
            SpawnOnPad = false,
            BodyId = FlightSessionBootstrap.HomeBodyId,
            AltitudeMetres = 100_000,
        });
        var coast = coastResult.Session;
        for (var i = 0; i < 50; i++) coast.Step(0.02);
        var before = coast.DescribeTankLevels().ToDictionary(t => t.OwnerPartInstanceId + t.Resource, t => t.Amount);
        var coastM0 = coast.PrimaryInventory!.TotalMassKg;
        for (var i = 0; i < 400; i++) coast.Step(30.0, 100.0);
        var coastM1 = coast.PrimaryInventory!.TotalMassKg;
        W($"WARP coast: UT advanced, mass {coastM0:F3} -> {coastM1:F3}");
        foreach (var tl in coast.DescribeTankLevels())
            if (System.Math.Abs(before[tl.OwnerPartInstanceId + tl.Resource] - tl.Amount) > 1e-6)
                W($"WARP drained {tl.PartName} {tl.Resource} {before[tl.OwnerPartInstanceId + tl.Resource]:F3} -> {tl.Amount:F3}");
        Assert.InRange(coastM1, coastM0 - 1e-6, coastM0 + 1e-6);

        foreach (var warp in new[] { 1.0, 2.0, 3.0, 4.0, 5.0 })
        {
            var result = FlightSessionBootstrap.Create(new FlightSessionRequest
            {
                InstallRoot = root,
                Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root),
                CraftPath = craftPath,
                RequestRunway = false,
                SpawnOnPad = false,
                BodyId = FlightSessionBootstrap.HomeBodyId,
                AltitudeMetres = 100_000,
            });
            var s = result.Session;
            for (var i = 0; i < 50; i++) s.Step(0.02);
            s.TryGetPrimaryRelativeState(out var a0, out var body);
            var m0 = s.PrimaryInventory!.TotalMassKg;
            double integral = 0, impulse = 0, simT = 0;
            var first = true;
            for (var i = 0; i < 2000 && simT < 40; i++)
            {
                s.TryGetPrimaryRelativeState(out var st, out _);
                var dir = st.Velocity.Normalized;
                var ax = s.ThrustAxisBody.Normalized;
                var cross = Vec3.Cross(ax, dir);
                var q = cross.SqrMagnitude < 1e-20 ? Quat.Identity : Quat.FromAxisAngle(cross, System.Math.Atan2(cross.Magnitude, Vec3.Dot(ax, dir)));
                s.SetPrimaryAttitude(q);
                var mm = s.PrimaryInventory!.TotalMassKg;
                s.SetControls(new FlightControls(1, q, 0, 0, 0, StageRequested: first));
                first = false;
                var dtStep = 0.02 * warp;
                s.Step(dtStep, warp);
                integral += s.AppliedThrustNewtons / mm * dtStep;
                impulse += s.AppliedThrustNewtons * dtStep;
                simT += dtStep;
            }
            s.TryGetPrimaryRelativeState(out var a1, out _);
            var m1 = s.PrimaryInventory!.TotalMassKg;
            // speed gain with the gravity-turning of the arc removed by comparing energy-equivalent speeds: the burn is short so |v| gain is close to the engine dV
            var dvObs = a1.Velocity.Magnitude - a0.Velocity.Magnitude;
            var ispEff = impulse / ((m0 - m1) * 9.80665);
            W($"WARPBURN warp {warp}: sim {simT:F1}s mass {m0:F0}->{m1:F0} integral(T/m) {integral:F2} observed speed gain {dvObs:F2} Isp from impulse/flow {ispEff:F1}s rocket-eq with that Isp {ispEff * 9.80665 * System.Math.Log(m0 / m1):F2}");
            Assert.InRange(dvObs, integral * 0.99, integral * 1.01);
        }
    }

    [InstallFact]
    public void Munsplorer_vacuum_stage_burns_match_the_editor_and_the_rocket_equation()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craftPath = Path.Combine(root, "Ships", "VAB", "PT Series Munsplorer.craft");
        Assert.True(File.Exists(craftPath), "missing in the install: " + craftPath);
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root),
            CraftPath = craftPath,
            RequestRunway = false,
            SpawnOnPad = false,
            BodyId = FlightSessionBootstrap.HomeBodyId,
            AltitudeMetres = 100_000,
        });
        var s = result.Session;
        const double dt = 1.0 / 50.0;
        for (var i = 0; i < 50; i++) s.Step(dt);
        var hud0 = s.BuildFlightHudSnapshot()!.Value;
        W($"orbit start: mass {s.PrimaryInventory!.TotalMassKg:F0} HUD total dV {hud0.CraftTotalDeltaV:F1} stage {s.CurrentStage}");
        foreach (var row in hud0.StageStack!)
            W($"  stack stage {row.Stage} engines {row.EngineCount} dV {row.DeltaVMetresPerSecond:F1}");
        double t = 0, dvStage = 0, dvAll = 0, mStart = s.PrimaryInventory!.TotalMassKg, lastStage = -10, peak = 0, flowIspNum = 0, flowIspDen = 0;
        var stack0 = hud0.StageStack!.ToDictionary(r => r.Stage, r => r.DeltaVMetresPerSecond);
        int segStage = s.CurrentStage;
        void Seg(string why)
        {
            var m1 = s.PrimaryInventory!.TotalMassKg;
            var ispEff = flowIspDen > 0 ? flowIspNum / flowIspDen : 0;
            W($"SEG ({why}) stage {segStage}: t {t:F0}s mass {mStart:F0}->{m1:F0} dV(int T/m) {dvStage:F1}; effective Isp (thrust/flow) {ispEff:F1}s; hand Isp*g0*ln(m0/m1) {ispEff * 9.80665 * System.Math.Log(mStart / m1):F1}");
            dvAll += dvStage; dvStage = 0; mStart = m1; flowIspNum = flowIspDen = 0; peak = 0;
        }
        for (var i = 0; i < 50 * 1500; i++)
        {
            s.TryGetPrimaryRelativeState(out var st, out var body);
            var r = st.Position; var up = r.Normalized; var v = st.Velocity;
            var dir = v.Normalized;
            var ax = s.ThrustAxisBody.Normalized;
            var cross = Vec3.Cross(ax, dir);
            var ang = System.Math.Atan2(cross.Magnitude, Vec3.Dot(ax, dir));
            var q = cross.SqrMagnitude < 1e-20 ? Quat.Identity : Quat.FromAxisAngle(cross, ang);
            s.SetPrimaryAttitude(q);
            peak = System.Math.Max(peak, s.AppliedThrustNewtons);
            var stageNow = t - lastStage > 1.0 && (s.AppliedThrustNewtons < 1.0 || s.AppliedThrustNewtons < 0.5 * peak) && s.CurrentStage > 0;
            if (stageNow)
            {
                Seg("before staging");
                lastStage = t;
                s.SetControls(new FlightControls(1, q, 0, 0, 0, StageRequested: true));
                s.Step(dt); t += dt;
                segStage = s.CurrentStage;
                mStart = s.PrimaryInventory!.TotalMassKg;
                continue;
            }
            if (s.CurrentStage == 0 && s.AppliedThrustNewtons < 1.0 && t - lastStage > 2) { Seg("end"); break; }
            var m0 = s.PrimaryInventory!.TotalMassKg;
            s.SetControls(new FlightControls(1, q, 0, 0, 0));
            s.Step(dt); t += dt;
            var thr = s.AppliedThrustNewtons;
            dvStage += thr / m0 * dt;
            var m1 = s.PrimaryInventory!.TotalMassKg;
            var flow = (m0 - m1) / dt;
            if (flow > 1e-6 && thr > 0) { flowIspNum += thr * dt; flowIspDen += flow * 9.80665 * dt; }
            if (i % 2500 == 0)
                W($"t={t:F0} m={m1:F0} T={thr / 1000:F1}kN flow={flow:F1}kg/s stage={s.CurrentStage} p={s.PrimaryAmbientPressureAtm:F4}");
        }
        W($"TOTAL integrated engine dV {dvAll:F1} (HUD at start {hud0.CraftTotalDeltaV:F1}); mass left {s.PrimaryInventory!.TotalMassKg:F0}");
        Assert.InRange(dvAll, hud0.CraftTotalDeltaV * 0.995, hud0.CraftTotalDeltaV * 1.005);
        Assert.InRange(hud0.CraftTotalDeltaV, 6700, 6900);
        foreach (var tl in s.DescribeTankLevels())
            if (tl.Amount > 0.01 && tl.Resource != "ElectricCharge") W($"stranded {tl.PartName} {tl.Resource} {tl.Amount:F1}/{tl.MaxAmount:F1} dropStage {tl.DropStage}");
    }

    // ---- full mission ----
    private sealed class Phase387
    {
        public string Name = "";
        public double Dv, Mass0, ThrustImpulse, PropMass, Grav;
        public int Stages;
    }

    /// <summary>One controlled interval: <paramref name="ctrl"/> returns the thrust direction (inertial), the throttle and whether the phase is over.</summary>
    private Phase387 RunPhase(DemoFreePlaySession s, string name, double idealDv, Func<Phase387, (Vec3 Dir, double Throttle, bool Done)> ctrl, double maxSeconds, double dt = 0.02)
    {
        var ph = new Phase387 { Name = name, Mass0 = s.PrimaryInventory!.TotalMassKg };
        double t = 0, peak = 0, lastStage = -10, lastThrottle = 0;
        var hudStart = s.BuildFlightHudSnapshot();
        var eng = new Dictionary<string, double>();
        while (t < maxSeconds)
        {
            var (dir, throttle, done) = ctrl(ph);
            if (done) break;
            var ax = s.ThrustAxisBody.Normalized;
            var cross = Vec3.Cross(ax, dir);
            var ang = System.Math.Atan2(cross.Magnitude, Vec3.Dot(ax, dir));
            var q = cross.SqrMagnitude < 1e-20 ? Quat.Identity : Quat.FromAxisAngle(cross, ang);
            s.SetPrimaryAttitude(q);
            var norm = lastThrottle > 0.02 ? s.AppliedThrustNewtons / lastThrottle : 0;
            if (throttle < 0.01) peak = 0;
            peak = System.Math.Max(peak, norm);
            var stageNow = t - lastStage > 1.5 && s.CurrentStage > 0 && throttle > 0.5 && lastThrottle > 0.5
                && ((s.AppliedThrustNewtons < 1.0 && t > 0.5) || (peak > 0 && norm < 0.6 * peak));
            lastThrottle = throttle;
            if (stageNow) { lastStage = t; peak = 0; ph.Stages++; }
            var m0 = s.PrimaryInventory!.TotalMassKg;
            s.TryGetPrimaryRelativeState(out var st, out var body);
            s.SetControls(new FlightControls(throttle, q, 0, 0, 0, StageRequested: stageNow));
            s.Step(dt);
            var thr = s.AppliedThrustNewtons;
            if (thr > 0)
            {
                ph.Dv += thr / m0 * dt;
                ph.ThrustImpulse += thr * dt;
                var m1 = s.PrimaryInventory!.TotalMassKg;
                if (!stageNow && m0 > m1) ph.PropMass += m0 - m1;
                foreach (var e in s.EngineReadouts().Where(e => e.Activated && e.ThrustNewtons > 0))
                    eng[e.PartName] = eng.GetValueOrDefault(e.PartName) + e.ThrustNewtons * dt;
                var r = st.Position; var vv = st.Velocity;
                if (vv.Magnitude > 1) ph.Grav += body.Mu / r.SqrMagnitude * (Vec3.Dot(vv, r.Normalized) / vv.Magnitude) * dt;
            }
            t += dt;
        }
        var hud = s.BuildFlightHudSnapshot();
        var ispEff = ph.PropMass > 0 ? ph.ThrustImpulse / (9.80665 * ph.PropMass) : 0;
        W($"MISSION {name,-26} t={t,6:F0}s ideal {idealDv,6:F0} | engine dV {ph.Dv,6:F0} | grav-loss est {ph.Grav,5:F0} | mass {ph.Mass0:F0}->{s.PrimaryInventory!.TotalMassKg:F0} | Isp eff {ispEff:F1}s | stages {ph.Stages} | HUD dV {hudStart?.CraftTotalDeltaV:F0}->{hud?.CraftTotalDeltaV:F0} | share " + string.Join(",", eng.Select(k => $"{k.Key}={k.Value / System.Math.Max(1, ph.ThrustImpulse):P0}")));
        return ph;
    }

    [InstallFact]
    public void Munsplorer_full_mission_audit()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craftPath = Path.Combine(root, "Ships", "VAB", "PT Series Munsplorer.craft");
        Assert.True(File.Exists(craftPath), "missing in the install: " + craftPath);
        var asc = FlyAscent(root, craftPath, 0.5, 45_000, true, out var s);
        W($"MISSION ascent+circ            engine dV {asc.Dv:F0}, gravity {asc.Grav:F0}, drag {asc.Drag:F0}; HUD dV left {s.BuildFlightHudSnapshot()?.CraftTotalDeltaV:F0}");
        RunPhase(s, "transfer burn (Kerbin)", 841, p0 =>
        {
            s.TryGetPrimaryRelativeState(out var st, out _);
            var apo = s.BuildFlightHudSnapshot()?.ApoapsisAltitudeMetres ?? 0;
            var done = apo >= 11_400_000;
            return (st.Velocity.Normalized, System.Math.Clamp((11_400_000 - apo) / 300_000.0, 0.05, 1.0), done);
        }, 600);
        W($"after transfer burn: apo {s.BuildFlightHudSnapshot()?.ApoapsisAltitudeMetres:F0} peri {s.BuildFlightHudSnapshot()?.PeriapsisAltitudeMetres:F0}");

        Assert.True(s.DebugSetCircularOrbit(6, 14_000, out var msg), msg);
        s.TryGetPrimaryRelativeState(out _, out var mun);
        var rMun = mun.EquatorialRadius!.Value;
        var omega = new Vec3(0, 0, 2 * System.Math.PI / mun.RotationPeriod!.Value);
        W($"{msg} mu {mun.Mu:E4} radius {rMun:F0} rotation period {mun.RotationPeriod}");
        RunPhase(s, "capture (equivalent burn)", 308, ph =>
        {
            s.TryGetPrimaryRelativeState(out var st, out _);
            return (st.Velocity.Normalized, ph.Dv >= 308 ? 0 : 1.0, ph.Dv >= 308);
        }, 600);
        Assert.True(s.DebugSetCircularOrbit(6, 14_000, out msg), msg);
        RunPhase(s, "deorbit (peri to 3 km)", 12, p0 =>
        {
            s.TryGetPrimaryRelativeState(out var st, out _);
            var peri = s.BuildFlightHudSnapshot()?.PeriapsisAltitudeMetres ?? 14_000;
            return (-st.Velocity.Normalized, peri <= 3_000 ? 0 : 0.1, peri <= 3_000);
        }, 300);
        {
            var tC = 0.0;
            while (tC < 3000)
            {
                var hud = s.BuildFlightHudSnapshot();
                if ((hud?.RadarAltitudeMetres ?? 1e9) < 6_000) break;
                s.SetControls(new FlightControls(0, s.CurrentControls.Attitude));
                s.Step(0.5); tC += 0.5;
            }
            W($"coasted {tC:F0}s to radar altitude {s.BuildFlightHudSnapshot()?.RadarAltitudeMetres:F0}");
        }
        var landed = false;
        RunPhase(s, "powered landing", 580, ph =>
        {
            s.TryGetPrimaryRelativeState(out var st, out var body);
            var r = st.Position; var up = r.Normalized;
            var vs = st.Velocity - Vec3.Cross(omega, r);
            var hud = s.BuildFlightHudSnapshot()!.Value;
            var h = System.Math.Max(0.5, hud.RadarAltitudeMetres - 2.0);
            var g = body.Mu / r.SqrMagnitude;
            var vr = Vec3.Dot(vs, up);
            var vh = vs - up * vr;
            var a = System.Math.Max(s.ThrustForceNewtons, 1) / s.PrimaryInventory!.TotalMassKg;
            if (hud.Situation == Periapsis.Sim.Presentation.VesselSituation.Landed || (h < 1.0 && vs.Magnitude < 3)) { landed = true; return (up, 0.0, true); }
            var speed = vs.Magnitude;
            var aDec = System.Math.Max(0.1, a - g * System.Math.Max(0, -vr) / System.Math.Max(speed, 1));
            var stopDist = speed * speed / (2 * aDec);
            if (vh.Magnitude > 4)
            {
                var burn = ph.Dv > 0.5 || stopDist > h * 0.85;
                return ((-vs).Normalized, burn ? 1.0 : 0.0, false);
            }
            var vtarget = h > 60 ? 12 + 0.12 * h : h > 15 ? 4 : 1.5;
            var thr = System.Math.Clamp((g + (-vr - vtarget)) / a, 0, 1);
            if (-vr < vtarget * 0.8 && h > 5) thr = 0;
            return (up, thr, false);
        }, 2500);
        W($"landed={landed} radar {s.BuildFlightHudSnapshot()?.RadarAltitudeMetres:F1} speed {s.BuildFlightHudSnapshot()?.SurfaceSpeedMetresPerSecond:F2}");
        W($"AFTER LANDING: HUD dV left {s.BuildFlightHudSnapshot()?.CraftTotalDeltaV:F0}, mass {s.PrimaryInventory!.TotalMassKg:F0}");
        foreach (var tl in s.DescribeTankLevels())
            if (tl.Amount > 0.01 && tl.Resource != "ElectricCharge") W($"  tank {tl.PartName} {tl.Resource} {tl.Amount:F1}/{tl.MaxAmount:F1} dropStage {tl.DropStage}");

        // ascent from the surface to a 14 km orbit
        for (var i = 0; i < 50; i++) { s.SetControls(new FlightControls(0, s.CurrentControls.Attitude)); s.Step(0.02); }
        s.TryGetPrimaryRelativeState(out var st0, out _);
        var east = Vec3.Cross(omega, st0.Position).Normalized;
        RunPhase(s, "surface to apo 16 km", 640, p1 =>
        {
            s.TryGetPrimaryRelativeState(out var st, out _);
            var up = st.Position.Normalized;
            var alt = st.Position.Magnitude - rMun;
            var horizDir = (east - up * Vec3.Dot(east, up)).Normalized;
            var pitch = alt < 60 ? 90.0 : System.Math.Max(0.0, 90.0 * (1 - System.Math.Sqrt(System.Math.Min(1.0, (alt - 60) / 9000.0))));
            var pr = pitch * System.Math.PI / 180;
            var apo = s.BuildFlightHudSnapshot()?.ApoapsisAltitudeMetres ?? 0;
            return ((up * System.Math.Sin(pr) + horizDir * System.Math.Cos(pr)).Normalized, 1.0, apo >= 16_000 && alt > 500);
        }, 600);
        {
            var tC = 0.0;
            while (tC < 3000)
            {
                s.TryGetPrimaryRelativeState(out var st, out _);
                if (Vec3.Dot(st.Velocity, st.Position.Normalized) < 2) break;
                s.SetControls(new FlightControls(0, s.CurrentControls.Attitude));
                s.Step(0.25); tC += 0.25;
            }
            W($"coasted {tC:F0}s to apoapsis, alt {(s.BuildFlightHudSnapshot()?.SeaLevelAltitudeMetres):F0}");
        }
        RunPhase(s, "Mun circularise", 0, p1 =>
        {
            s.TryGetPrimaryRelativeState(out var st, out var b);
            var up = st.Position.Normalized;
            var vr = Vec3.Dot(st.Velocity, up);
            var vh = st.Velocity - up * vr;
            var need = System.Math.Sqrt(b.Mu / st.Position.Magnitude) - vh.Magnitude;
            var peri = s.BuildFlightHudSnapshot()?.PeriapsisAltitudeMetres ?? 0;
            return ((vh.Normalized + up * System.Math.Clamp(-vr / 60.0, -0.4, 0.4)).Normalized, need > 0 ? System.Math.Min(1.0, need / 10.0 + 0.05) : 0, peri >= 10_000 || need <= 0);
        }, 600);
        Assert.InRange(s.BuildFlightHudSnapshot()!.Value.CraftTotalDeltaV, 500, 3000);
        W($"MUN ORBIT: apo {s.BuildFlightHudSnapshot()?.ApoapsisAltitudeMetres:F0} peri {s.BuildFlightHudSnapshot()?.PeriapsisAltitudeMetres:F0} HUD dV left {s.BuildFlightHudSnapshot()?.CraftTotalDeltaV:F0}");
    }
}
