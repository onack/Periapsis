// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

// Plan 1634: game types SystemHeat's modules name (modsigs). Our sim keeps its own heat; these give a mod the per-part flux record and the vessel's
// crew-skill summary it reads.

/// <summary>A part's thermal record for the step. The fluxes are zero [H: the stand-in does not run the game's thermal model].</summary>
public partial class PartThermalData
{
    public Part part;
    public double sunFlux;
    public double bodyFlux;
    public double convectionFlux;
    public double radiationFlux;
}

/// <summary>How a resource moves between parts. Names and order [H].</summary>
public enum ResourceTransferMode
{
    NONE = 0,
    PUMP = 1,
    LINE = 2,
}

/// <summary>A vessel's summary of what its crew and parts can do.</summary>
public class VesselValues
{
    /// <summary>The best value of a kind over the vessel's parts.</summary>
    public class PartValuesComparison<T>
    {
        private readonly T _value;

        public PartValuesComparison(T value) => _value = value;

        public T value => _value;
    }

    /// <summary>The best repair skill aboard: 0 [H: the stand-in crew carry no skill levels].</summary>
    public PartValuesComparison<int> RepairSkill = new PartValuesComparison<int>(0);

    /// <summary>Plan 2332 (E1, N2): the engines' power multiplier the solver reads and writes (neutral 1 [P]: a 0 zeroed every engine's finalThrust).</summary>
    public PartValuesComparison<float> EnginePower = new PartValuesComparison<float>(1f);

    /// <summary>Plan 2332 (E1, N2): the engines' fuel use multiplier (neutral 1 [P]: the solver treats a 0 as 1, as <see cref="EnginePower"/>).</summary>
    public PartValuesComparison<float> FuelUsage = new PartValuesComparison<float>(1f);

    /// <summary>Plan 2332 (E1, N2): the engines' heat production multiplier (neutral 1 [P], as <see cref="EnginePower"/>).</summary>
    public PartValuesComparison<float> HeatProduction = new PartValuesComparison<float>(1f);
}

public partial class Part
{
    /// <summary>Plan 1634 (SystemHeat): the part's thermal record (made with the part; fluxes zero).</summary>
    public PartThermalData ptd = new PartThermalData();
}

public partial class Vessel
{
    private VesselValues _values;

    /// <summary>Plan 1634 (SystemHeat): the vessel's summary.</summary>
    public VesselValues VesselValues => _values ??= new VesselValues();

    /// <summary>Plan 1634: the walking crew member's module when the vessel is one (none here: the stand-in has no walks [H]).</summary>
    public KerbalEVA evaController;
}
