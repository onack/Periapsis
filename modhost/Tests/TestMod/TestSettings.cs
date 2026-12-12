// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.ModHost.TestMod
{
    /// <summary>
    /// Plan 2311 slice C: a settings page with one bool, one integer range, one float range and one text field, the way a mod declares them
    /// (<c>GameParameters.CustomParameterNode</c> with UI attributes). The fields' defaults are the values the tests reset to.
    /// </summary>
    public class TestSettingsParams : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("Fixture switch", toolTip = "A switch for the fixture.")]
        public bool enabledFlag = true;

        [GameParameters.CustomIntParameterUI("Fixture count", minValue = 1, maxValue = 9, stepSize = 2, toolTip = "An integer range.")]
        public int count = 3;

        [GameParameters.CustomFloatParameterUI("Fixture rate", minValue = 0.5f, maxValue = 2f, stepCount = 4, toolTip = "A float range.")]
        public float rate = 1f;

        [GameParameters.CustomStringParameterUI("Fixture note", lines = 2, toolTip = "A text field.")]
        public string note = "hello";

        /// <summary>A field with no UI attribute: the mod's own state, not shown on the page.</summary>
        public int hidden = 42;

        public override string Title => "Fixture settings";
        public override string Section => "Fixture";
        public override int SectionOrder => 3;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override bool HasPresets => false;
    }
}
