// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 1539: the words of the part window's action list that many places share (the reason a command is greyed on a craft the player does not
/// control; a person outside gets no such row at all, plan 2178). Read per call so a language change shows at once; equality checks against them must use the
/// property, never a literal.
/// </summary>
public static class ActionText
{
    /// <summary>The greyed-out reason on a vessel that is not the controlled one.</summary>
    public static string NotControlled => OwnText.Get("#PERI_act_not_controlled");

    /// <summary>Plan 1557: the reasons a science, repair or inventory action is refused that tests and other files compare with (properties, never literals).</summary>
    public static string TooFar => OwnText.Get("#PERI_ref_too_far");

    /// <summary>The experiment already holds a result.</summary>
    public static string HoldsResult => OwnText.Get("#PERI_ref_holds_result");

    /// <summary>The experiment was used and must be reset before it runs again.</summary>
    public static string ResetFirst => OwnText.Get("#PERI_ref_reset_first");

    /// <summary>The action needs a person outside.</summary>
    public static string NeedsPersonOutside => OwnText.Get("#PERI_ref_needs_person_outside");

    /// <summary>The lab's storage is full.</summary>
    public static string NotEnoughRoom => OwnText.Get("#PERI_ref_not_enough_room");

    /// <summary>No data to act on.</summary>
    public static string NoData => OwnText.Get("#PERI_ref_no_data");

    /// <summary>Nothing carried to store.</summary>
    public static string NothingCarried => OwnText.Get("#PERI_ref_nothing_carried");

    /// <summary>The person is not outside.</summary>
    public static string NotOutside => OwnText.Get("#PERI_ref_not_outside");

    /// <summary>The person carries no jetpack.</summary>
    public static string NoJetpack => OwnText.Get("#PERI_eva_no_jetpack");

    /// <summary>The person carries no parachute.</summary>
    public static string NoChute => OwnText.Get("#PERI_eva_no_chute");

    /// <summary>The boarding or ladder grab refused because the person moves too fast relative to the vessel.</summary>
    public static string TooFastRelative => OwnText.Get("#PERI_eva_too_fast");

    /// <summary>Stepping out refused: the hatch is blocked.</summary>
    public static string HatchObstructed => OwnText.Get("#PERI_eva_hatch_obstructed");

    /// <summary>Stepping out refused: the crew member is unconscious.</summary>
    public static string Unconscious => OwnText.Get("#PERI_eva_unconscious");

    /// <summary>Stepping out refused: the vessel is not a crewed craft.</summary>
    public static string OnlyFromCrewed => OwnText.Get("#PERI_eva_only_crewed");

    /// <summary>The label of a deploy action on a deployable of the given kind (<c>panel</c>, <c>antenna</c>, <c>radiator</c>, <c>leg</c>, <c>gear</c>, <c>drill</c>).</summary>
    public static string Deploy(string noun) => noun switch
    {
        "panel" => OwnText.Get("#PERI_act_deploy_panel"),
        "antenna" => OwnText.Get("#PERI_act_deploy_antenna"),
        "radiator" => OwnText.Get("#PERI_act_deploy_radiator"),
        "leg" => OwnText.Get("#PERI_act_deploy_leg"),
        "gear" => OwnText.Get("#PERI_act_deploy_gear"),
        _ => OwnText.Get("#PERI_act_deploy_drill"),
    };

    /// <summary>The label of a retract action on a deployable of the given kind.</summary>
    public static string Retract(string noun) => noun switch
    {
        "panel" => OwnText.Get("#PERI_act_retract_panel"),
        "antenna" => OwnText.Get("#PERI_act_retract_antenna"),
        "radiator" => OwnText.Get("#PERI_act_retract_radiator"),
        "leg" => OwnText.Get("#PERI_act_retract_leg"),
        "gear" => OwnText.Get("#PERI_act_retract_gear"),
        _ => OwnText.Get("#PERI_act_retract_drill"),
    };
}
