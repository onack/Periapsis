// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

public sealed partial class DemoFreePlaySession
{
    private IReadOnlyList<CraftAssemblyPart>? _jetParts;
    private bool _jetResult;
    private bool _wheelMotorResult;

    /// <summary>
    /// Plan 360: whether the primary vessel has an air-breathing jet engine (an engine part whose propellants include intake air: the turbojets and turbofans). Recomputed when the part
    /// list is replaced (staging, docking), so a jet that is decoupled stops counting.
    /// </summary>
    public bool PrimaryHasJetEngine
    {
        get
        {
            var parts = World.Vessels.Count > PrimaryVesselIndex ? World.Vessels[PrimaryVesselIndex].AssemblyParts : null;
            if (!ReferenceEquals(parts, _jetParts))
            {
                _jetParts = parts;
                _jetResult = false;
                _wheelMotorResult = false;
                if (parts is not null)
                {
                    foreach (var part in parts)
                    {
                        if (part.PartName is null || _partCatalogueByName is null || !_partCatalogueByName.TryGetValue(part.PartName, out var def))
                            continue;
                        foreach (var node in def.SourceNode.Nodes)
                        {
                            if (string.Equals(node.Name, "MODULE", System.StringComparison.Ordinal)
                                && node.GetValues("name") is { Count: > 0 } names
                                && (names[0] == "ModuleWheelMotor" || names[0] == "ModuleWheelMotorSteering"))
                                _wheelMotorResult = true;
                        }
                        if (DemoEngineModule.TryParseDefinitionEngine(def, false, out var spec) && spec is not null // plan 2361 (C): a supplied jet counts too
                            && spec.Propellants.Any(p => p.Name == IntakeAir.ResourceName))
                            _jetResult = true;
                    }
                }
            }
            return _jetResult;
        }
    }

    /// <summary>Plan 360: whether the primary vessel has a powered (motor-driven) wheel; unpowered landing gear does not count. Recomputed with <see cref="PrimaryHasJetEngine"/>.</summary>
    public bool PrimaryHasPoweredWheels
    {
        get
        {
            _ = PrimaryHasJetEngine;
            return _wheelMotorResult;
        }
    }

    /// <summary>
    /// Plan 360: whether the primary craft is a plane for the control layout (<see cref="Periapsis.Data.Settings.PlaneControlLayoutRules.IsPlane"/>): vessel type Plane, or a jet engine with no powered
    /// wheels. Read live, so it follows a type change, a switch of vessel and a staged-off jet.
    /// </summary>
    public bool PrimaryIsPlane
    {
        get
        {
            if (World.Vessels.Count <= PrimaryVesselIndex)
                return false;
            var entry = World.Vessels[PrimaryVesselIndex];
            if (entry.Kind != VesselKind.Craft)
                return false;
            // Plan 708: the vessel type alone decides (Plane = plane layout, every other type = rocket layout); the launch site gave it.
            return Periapsis.Data.Settings.PlaneControlLayoutRules.IsPlane(VesselTypes.Canonical(entry.TypeName));
        }
    }
}
