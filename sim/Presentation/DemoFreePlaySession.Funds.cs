// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Parts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Save;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 415 (career step 02): funds in the session. The balance and its rules are <see cref="FundsAccount"/> (a career game only; sandbox and science have none, so every method here is a quiet
/// no-op or "nothing to pay" there), the costs are <see cref="CraftCostRules"/> over the install's part catalogue and resource unit costs, a launch charges the craft's cost, a recovery pays
/// back what the vessel is worth by its distance from the space centre (<see cref="RecoveryRules"/>) and ends in a <see cref="RecoverySummary"/> the head shows.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    private FundsAccount? _funds;
    private IReadOnlyList<RecoveredScienceLine> _pendingRecoveryScience = Array.Empty<RecoveredScienceLine>();
    private RecoveryFundsLines? _pendingRecoveryFunds;

    /// <summary>The game's funds (set by the head from <c>career.json</c> in a career game); null in sandbox and science, and in a session with no career state. Hiring spends from it too.</summary>
    public FundsAccount? Funds
    {
        get => _funds;
        set
        {
            _funds = value;
            if (value is not null)
                CrewFunds = value;
        }
    }

    /// <summary>The install's resource unit costs (set by the bootstrap), by resource name; null when none were read.</summary>
    public IReadOnlyDictionary<string, double>? ResourceUnitCosts { get; set; }

    /// <summary>True when this game has funds: a career game with a balance.</summary>
    public bool FundsActive => _funds is not null && GameModeRules.HasFunds(_gameMode);

    /// <summary>The part with this name from the install's catalogue, or null.</summary>
    public PartDefinition? PartDefinitionByName(string name) =>
        TechParts is { } catalogue && catalogue.TryGet(name, out var def) ? def
        : _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(name, out var own) ? own // plan 2119: a session without a tech catalogue knows its own parts
        : null;

    /// <summary>The cost of a craft file's text, or null when the text cannot be read as a craft or there is no part catalogue.</summary>
    public CraftCost? CostOfCraftText(string craftText)
    {
        if (TechParts is null)
            return null;
        try
        {
            // Plan 2363 D: the saved craft's tanks are read with the catalogue's kept-module table, as the draft's are.
            return CraftCostRules.OfCraftText(craftText, PartDefinitionByName, ResourceUnitCosts, TechParts is { } tech ? ModuleSupport.For(tech) : null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The cost of a craft file, or null when it cannot be read.</summary>
    public CraftCost? CostOfCraftFile(string path)
    {
        try
        {
            return CostOfCraftText(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The sentence refusing a launch that costs <paramref name="cost"/> when the funds are short, or null (always null with no funds).</summary>
    public string? LaunchFundsRefusal(CraftCost? cost)
    {
        if (!FundsActive || cost is null || _funds!.CanAfford(LaunchChargeOf(cost)))
            return null;
        return "Cannot launch: the craft costs " + FundsText(LaunchChargeOf(cost)) + " and only " + FundsText(_funds.Balance) + " is in hand.";
    }

    /// <summary>The same refusal for a craft file (null when the file cannot be read: the spawn reports its own failure).</summary>
    public string? LaunchFundsRefusalForCraftFile(string path) => FundsActive ? LaunchFundsRefusal(CostOfCraftFile(path)) : null;

    /// <summary>
    /// Takes the launch charge of the craft that has just spawned from <paramref name="craftPath"/> (a revert to launch charges nothing and does not come here). Posts a message with the charge.
    /// Returns the funds taken, 0 with no funds or when the file cannot be costed.
    /// </summary>
    public double ChargeLaunch(string craftPath)
    {
        if (!FundsActive)
            return 0.0;
        if (CostOfCraftFile(craftPath) is not { } cost || !_funds!.TryCharge(LaunchChargeOf(cost)))
        {
            _funds!.MarkLaunchFree();
            return 0.0;
        }
        var charge = LaunchChargeOf(cost);
        PostMessage(MessageCategory.Vessel, MessageSeverity.Info, Periapsis.Data.Localization.OwnText.Get("#PERI_msg_launch_cost", FundsText(charge)), Periapsis.Data.Localization.OwnText.Get("#PERI_msg_funds_in_hand", FundsText(_funds.Balance)), toast: true);
        // Plan 424: a strategy's discount on the launch has its price in reputation.
        Strategies?.SettleCharge(StrategyReasons.VesselRollout, cost.LaunchCharge);
        return charge;
    }

    /// <summary>The debug cheat: adds funds (a career game).</summary>
    public void AddFunds(double amount)
    {
        if (FundsActive && amount > 0.0)
            _funds!.Earn(amount, FundsReason.Cheat);
    }

    /// <summary>"12,345 funds".</summary>
    public static string FundsText(double amount) => Periapsis.Data.Localization.OwnText.Get("#PERI_mc_x_funds", amount.ToString("N0", CultureInfo.InvariantCulture));

    // ---- entry purchase -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// True when the part's entry cost is not asked: no funds, the difficulty bypasses the purchase after research, the part has no entry cost, it is in a start node (<c>[H]</c>: a game begins with
    /// those parts) or it was bought.
    /// </summary>
    public bool EntryPaid(PartDefinition part)
    {
        if (!FundsActive || _difficulty.BypassEntryPurchaseAfterResearch || (part.EntryCost ?? 0.0) <= 0.0 || Tech.IsPurchased(part.Name))
            return true;
        return TechTree is { } tree && !string.IsNullOrEmpty(part.TechRequired) && tree.StartNodes.Any(n => string.Equals(n.Id, part.TechRequired, StringComparison.Ordinal));
    }

    /// <summary>Why the part's entry cost cannot be paid now, or null when it can (the part must be researched, unpaid, and the funds enough).</summary>
    public string? EntryPurchaseRefusal(PartDefinition part)
    {
        if (!FundsActive)
            return "Entry costs are a career rule.";
        if (EntryPaid(part))
            return "Nothing to pay for this part.";
        if (PartAvailability.LockOf(part) is { NeedsEntryPurchase: false })
            return "Research its technology first.";
        var cost = EntryCostOf(part);
        return _funds!.CanAfford(cost) ? null : "Needs " + FundsText(cost) + "; " + FundsText(_funds.Balance) + " is in hand.";
    }

    /// <summary>Pays the part's entry cost and marks it bought (plan 407's hook). Returns null when it was paid, else why not.</summary>
    public string? TryPurchaseEntry(PartDefinition part)
    {
        if (EntryPurchaseRefusal(part) is { } refusal)
            return refusal;
        var cost = EntryCostOf(part);
        if (!_funds!.TrySpend(cost, FundsReason.EntryPurchase))
            return "Not enough funds.";
        Strategies?.SettleCharge(StrategyReasons.RnDPartPurchase, part.EntryCost ?? 0.0);
        Tech.MarkPurchased(part.Name);
        PostMessage(MessageCategory.Science, MessageSeverity.Good, Periapsis.Data.Localization.OwnText.Get("#PERI_msg_part_bought", PartDisplayName(part)), Periapsis.Data.Localization.OwnText.Get("#PERI_msg_part_bought_text", FundsText(cost), FundsText(_funds.Balance)));
        return null;
    }

    // ---- recovery -----------------------------------------------------------------------------------------------------------------------

    /// <summary>The last recovery's summary (plan 415), or null before the first one; the head shows it in a window.</summary>
    public RecoverySummary? LastRecovery { get; private set; }

    /// <summary>
    /// What recovering vessel <paramref name="index"/> would pay now: the funds lines only (a career game; null with no funds or an index out of range). The tracking station's confirm shows it.
    /// </summary>
    public RecoveryFundsLines? RecoveryPreview(int index)
    {
        if (!FundsActive || index < 0 || index >= World.Vessels.Count)
            return null;
        return FundsLinesFor(index);
    }

    private RecoveryFundsLines FundsLinesFor(int index)
    {
        var entry = World.Vessels[index];
        var cost = CraftCostRules.OfVessel(entry, PartDefinitionByName, ResourceUnitCosts);
        var body = FindBody(World, entry.Vessel.DominantBodyId);
        var radius = body.EquatorialRadius ?? 0.0;
        var distance = 0.0;
        if (TryVesselInertialPosition(index, out var inertial))
        {
            World.BodyPositions.TryGetValue(body.Id, out var centre);
            var bodyFixed = BodyFixedFrame.FromInertial(inertial - centre, body.RotationAngleAt(UniversalTime));
            distance = body.Id == PadBodyId ? RecoveryRules.SurfaceDistance(bodyFixed, PadBodyFixedPosition, radius) : RecoveryRules.HalfCircumference(radius);
        }
        // Plan 424: the recovery-transponder strategy raises the far-away share and lowers the share at the centre.
        var value = RecoveryRules.Value(cost, distance, radius, _funds!.Rewarded(1.0),
            Strategies?.ValueFactor(StrategyValueIds.RecoveryMaximumDelta) ?? 1.0, Strategies?.ValueFactor(StrategyValueIds.RecoveryMinimumDelta) ?? 1.0);
        return new RecoveryFundsLines(distance, value.Fraction, value.PartsRefund, value.ResourcesRefund);
    }

    /// <summary>
    /// Called by <see cref="RemoveVessel"/> for a recovery, before the vessel leaves the world: the science it brings goes to the ledger, and in a career game the funds it is worth are paid. The
    /// summary is finished by <see cref="FinishRecovery"/> once the crew have been credited.
    /// </summary>
    private void PrepareRecovery(int index, string name)
    {
        _pendingRecoveryScience = Array.Empty<RecoveredScienceLine>();
        _pendingRecoveryFunds = null;
        if (FundsActive)
        {
            var lines = FundsLinesFor(index);
            _pendingRecoveryFunds = lines;
            _funds!.Earn(lines.Total, FundsReason.Recovery);
            PostMessage(MessageCategory.Vessel, MessageSeverity.Good, Periapsis.Data.Localization.OwnText.Get("#PERI_msg_funds_recovered", FundsText(lines.Total)),
                Periapsis.Data.Localization.OwnText.Get("#PERI_msg_funds_recovered_text", name, FundsText(lines.PartsRefund + lines.ResourcesRefund), (lines.Fraction * 100.0).ToString("0.#", CultureInfo.InvariantCulture), (lines.DistanceMetres / 1000.0).ToString("N1", CultureInfo.InvariantCulture)));
            // Plan 477: no toast. The recovery summary window shows the same funds, so a toast beside it said it twice; the log keeps the message.
        }
        LastRecoveredScience = RecoverScience(World.Vessels[index], name);
    }

    private void FinishRecovery(string name, IReadOnlyList<RecoveredCrewLine> crew)
    {
        LastRecovery = new RecoverySummary(name, _pendingRecoveryFunds, _pendingRecoveryScience, crew, CrewExperienceEnabled, ScienceEnabled);
        _pendingRecoveryFunds = null;
        _pendingRecoveryScience = Array.Empty<RecoveredScienceLine>();
    }
}
