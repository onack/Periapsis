// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 072: part info query for the action window. Built on demand — no per-frame cost when
/// no window is open.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>
    /// Build a read-only snapshot of one part on any loaded vessel. Returns null when the
    /// vessel index or part instance id is unknown. Read-only: works on non-controlled vessels too.
    /// </summary>
    public PartInfoSnapshot? GetPartInfo(int vesselIndex, string partInstanceId)
    {
        if (string.IsNullOrEmpty(partInstanceId))
            return null;
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return null;

        var entry = World.Vessels[vesselIndex];
        var asmParts = entry.AssemblyParts;
        if (asmParts is null || asmParts.Count == 0)
            return null;

        CraftAssemblyPart? asmPart = null;
        for (var i = 0; i < asmParts.Count; i++)
        {
            if (string.Equals(asmParts[i].PartInstanceId, partInstanceId, StringComparison.Ordinal))
            {
                asmPart = asmParts[i];
                break;
            }
        }
        if (asmPart is null)
            return null;

        var part = asmPart.Value;
        var partName = part.PartName ?? string.Empty;

        // Display name: the resolved catalogue title, falling back to the part name.
        var displayName = partName;
        // Stock titles are localisation keys; resolve them as the thermal readout does.
        if (_partCatalogueByName is not null && _partCatalogueByName.TryGetValue(partName, out var def))
            displayName = PartNameResolver.ResolveDisplayName(def, Localization);

        // Plan 358: a person outside is titled by their name.
        if (string.Equals(partName, EvaPartName, StringComparison.Ordinal) && !string.IsNullOrEmpty(entry.Vessel.Name))
            displayName = entry.Vessel.Name;

        // Tanks owned by this part.
        var tanks = BuildPartTanks(entry.Inventory, partInstanceId);

        // Temperature.
        double? tempK = null;
        double? tempLimitK = null;
        if (entry.PartTemperatures is { } temps && temps.TryGetValue(partInstanceId, out var t))
        {
            tempK = t;
            var keys = ThermalKeys(partName);
            tempLimitK = keys.LimitKelvin;
        }

        // Crew in this part.
        var crew = BuildPartCrew(entry.Crew, partInstanceId);

        // Engine info.
        var engine = BuildEngineInfo(part, entry.ActivatedPartIds, vesselIndex == PrimaryVesselIndex, entry.EngineModes);

        // Parachute phase.
        ParachutePhase? chutePhase = null;
        if (entry.ParachuteStates is { } chutes && chutes.TryGetValue(partInstanceId, out var ps))
            chutePhase = ps.Phase;

        // Part-type flags.
        var isDecoupler = _decouplerPartNames is not null && _decouplerPartNames.Contains(partName);
        var isDockingPort = DockingMagnet.IsDockingPort(partName);
        var isDeployablePanel = _solarPanelsByPartName is not null
            && _solarPanelsByPartName.TryGetValue(partName, out var solar)
            && solar.IsDeployable;
        var isLeg = _wheelsByPartName is not null
            && _wheelsByPartName.TryGetValue(partName, out var wheel)
            && (wheel.Kind == WheelKind.Leg || wheel.Deployable);

        return new PartInfoSnapshot(
            vesselIndex,
            partInstanceId,
            displayName,
            partName,
            tanks,
            tempK,
            tempLimitK,
            crew,
            engine,
            chutePhase,
            isDecoupler,
            isDockingPort,
            isDeployablePanel,
            isLeg,
            IsAntennaName(partName),
            IsRadiatorName(partName));
    }

    /// <summary>
    /// The index of the vessel that carries <paramref name="partInstanceId"/> now, or -1 when none does. A vessel's index moves when control changes
    /// (a crew member going outside makes the person the controlled vessel at index 0 and moves the craft), so a caller that holds a part id reads its index
    /// here rather than keeping the one it had.
    /// </summary>
    public int VesselIndexOfPart(string partInstanceId)
    {
        if (string.IsNullOrEmpty(partInstanceId))
            return -1;
        for (var i = 0; i < World.Vessels.Count; i++)
        {
            var parts = World.Vessels[i].AssemblyParts;
            if (parts is null)
                continue;
            for (var j = 0; j < parts.Count; j++)
                if (string.Equals(parts[j].PartInstanceId, partInstanceId, StringComparison.Ordinal))
                    return i;
        }
        return -1;
    }

    private static IReadOnlyList<PartTankInfo> BuildPartTanks(ResourceInventory? inventory, string partInstanceId)
    {
        if (inventory is null || inventory.Tanks.Count == 0)
            return Array.Empty<PartTankInfo>();

        var list = new List<PartTankInfo>();
        foreach (var tank in inventory.Tanks)
        {
            if (string.Equals(tank.OwnerPartInstanceId, partInstanceId, StringComparison.Ordinal))
                list.Add(new PartTankInfo(tank.Definition.Name, tank.Amount, tank.MaxAmount));
        }
        return list;
    }

    private static IReadOnlyList<string> BuildPartCrew(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? crew,
        string partInstanceId)
    {
        if (crew is null || crew.Count == 0)
            return Array.Empty<string>();
        if (crew.TryGetValue(partInstanceId, out var names))
            return names.ToArray();
        return Array.Empty<string>();
    }

    private PartEngineInfo? BuildEngineInfo(
        CraftAssemblyPart part,
        HashSet<string>? activatedPartIds,
        bool isControlledVessel,
        IReadOnlyDictionary<string, bool>? engineModes = null)
    {
        if (_partCatalogueByName is null)
            return null;
        if (!_partCatalogueByName.TryGetValue(part.PartName, out var def))
            return null;

        double maxThrustN = 0;
        bool isActive = false;
        var jetScale = 1.0;
        var isJet = false;

        // Stock engine.
        // Plan 2332 (G): a DLL engine the provider supplies is listed too (the flight part's engine state, EngineModuleNames.IsEngine).
        if (DemoEngineModule.TryParseEngine(def, part.PartInstanceId, ActiveEngines.IsSecondary(engineModes, part.PartInstanceId), out var stockSpec) && stockSpec is not null)
        {
            maxThrustN = stockSpec.Rescaled(part.EngineThrustFactor).MaxThrustNewtons; // plan 2059: a DLL module's rescale of the engine's thrust
            isJet = (stockSpec.UseVelCurve && stockSpec.VelCurve is not null) || (stockSpec.UseAtmCurve && stockSpec.AtmCurve is not null);
            if (isJet && isControlledVessel)
                jetScale = JetThrust.AirScale(new JetEngineTerm(1.0,
                    stockSpec.UseVelCurve ? stockSpec.VelCurve : null, stockSpec.UseAtmCurve ? stockSpec.AtmCurve : null,
                    stockSpec.FlowMultCap), new JetConditions(_lastAir.Mach, _lastAir.DensityRatio));
            isActive = activatedPartIds is not null && activatedPartIds.Contains(part.PartInstanceId);
        }
        // Demo engine.
        else if (DemoEngineModule.TryFindOnPart(def, out var demoSpec) && demoSpec.IspSeconds > 0)
        {
            maxThrustN = demoSpec.MassFlowKgPerSec * demoSpec.IspSeconds * SimpleThruster.StandardGravity;
            isActive = activatedPartIds is not null && activatedPartIds.Contains(part.PartInstanceId);
        }
        else
        {
            return null;
        }

        // Current thrust: if active, share of the vessel's total thrust.
        var currentThrustN = 0.0;
        // The live thruster belongs to the controlled vessel only; other vessels report 0.
        if (isActive && isControlledVessel && _thruster is not null)
        {
            var totalMaxThrust = 0.0;
            var entry = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex] : default;
            var asmParts = entry.AssemblyParts;
            var activated = entry.ActivatedPartIds;
            if (asmParts is not null && activated is not null)
            {
                foreach (var p in asmParts)
                {
                    if (!activated.Contains(p.PartInstanceId))
                        continue;
                    if (_partCatalogueByName.TryGetValue(p.PartName, out var pDef))
                    {
                        // Shares follow the limited thrust (plan 072b), as the thruster sums them.
                        var pLimit = GetThrustLimit(PrimaryVesselIndex, p.PartInstanceId);
                        if (DemoEngineModule.TryParseEngine(pDef, p.PartInstanceId, ActiveEngines.IsSecondary(engineModes, p.PartInstanceId), out var ss) && ss is not null)
                            totalMaxThrust += ss.Rescaled(p.EngineThrustFactor).MaxThrustNewtons * pLimit; // plan 2059: the rescaled thrust
                        else if (DemoEngineModule.TryFindOnPart(pDef, out var ds) && ds.IspSeconds > 0)
                            totalMaxThrust += ds.MassFlowKgPerSec * ds.IspSeconds * SimpleThruster.StandardGravity * pLimit;
                    }
                }
            }
            if (totalMaxThrust > 0)
                currentThrustN = _thruster.ThrustForceNewtons
                    * (maxThrustN * GetThrustLimit(PrimaryVesselIndex, part.PartInstanceId) / totalMaxThrust);
        }

        // A spooled engine delivers its output fraction of its own maximum (plan 092).
        if (isActive && isControlledVessel && EngineOutputFraction(part.PartInstanceId) is { } output)
            currentThrustN = maxThrustN * output;

        // Plan 368: a jet's actual thrust is its rated thrust times what the air gives it, not the rated figure. The share
        // branch above splits the thruster's own (already scaled) thrust; only the spool branch needs the factor.
        if (isActive && isControlledVessel && isJet && EngineOutputFraction(part.PartInstanceId) is not null)
            currentThrustN *= _jetFlamedOut.Contains(part.PartInstanceId) ? 0.0 : jetScale;

        // Plan 369: flamed out in thin air is the session's per-engine state (JetFlameout), shown at a commanded throttle.
        var airless = isActive && isControlledVessel && isJet && _controls.Throttle > 0.01 && _jetFlamedOut.Contains(part.PartInstanceId);
        var isFlamedOut = isActive && isControlledVessel && (IsStarved() || airless);

        var ecRate = DemoEngineModule.ElectricChargeRateAtFullThrust(def, _resourceDensities);
        var modeId = stockSpec is not null && EngineModes.IsMultiMode(def) ? stockSpec.EngineId : null;
        return new PartEngineInfo(maxThrustN, currentThrustN, isActive, isFlamedOut, ecRate, modeId, jetScale, isJet, airless, Periapsis.Data.Parts.PartInfoLines.GimbalRangeText(def));
    }

    private bool IsStarved()
    {
        if (_thruster is null) return false;
        if (PrimaryInventory is not { } inv) return false;

        if (_partCatalogueByName is not null && World.Vessels.Count > PrimaryVesselIndex)
        {
            var entry = World.Vessels[PrimaryVesselIndex];
            var activated = entry.ActivatedPartIds;
            var asmParts = entry.AssemblyParts;
            if (activated is { Count: > 0 } && asmParts is { Count: > 0 })
            {
                var groups = ActiveEngines.BuildThrusterGroups(
                    asmParts, activated, _partCatalogueByName, _decouplerPartNames, inv, _resourceDensities);
                if (groups.Count > 0)
                {
                    foreach (var group in groups)
                    {
                        if (ActiveEngines.IsGroupLive(group, inv))
                            return false;
                    }
                    return true;
                }
            }
        }

        return !inv.HasDrainablePropellant(_thruster.PropellantMix);
    }
}
