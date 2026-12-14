// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Localization;

namespace Periapsis.Sim.Contracts;

/// <summary>
/// The dictionary keys the contracts engine uses (plan 421). The project writes none of the words: titles, briefings, parameter lines and completion texts are the install's own localisation strings,
/// read at run time by key (<c>GameData/Squad/Localization/dictionary.cfg</c>), with the install's <c>&lt;&lt;n&gt;&gt;</c> placeholders filled from the arguments a contract stores. Which key goes with which
/// contract is read from the texts themselves (<c>docs/36</c> section 7); a test pins that every key resolves.
/// </summary>
public static class ContractTextKeys
{
    // ---- milestones (the Progression type) -----------------------------------------------------------------------------------------

    public const string LaunchTitle = "#autoLOC_278637";
    public const string LaunchParameter = "#autoLOC_284211";
    public const string LaunchSynopsis = "#autoLOC_284431";
    public const string LaunchComplete = "#autoLOC_284277";

    public const string SpaceTitle = "#autoLOC_278639";
    public const string SpaceParameter = "#autoLOC_284229";
    public const string SpaceSynopsis = "#autoLOC_284455";
    public const string SpaceComplete = "#autoLOC_284301";

    public const string OrbitTitle = "#autoLOC_278641";
    public const string OrbitParameter = "#autoLOC_284225";
    public const string OrbitSynopsis = "#autoLOC_284446";
    public const string OrbitComplete = "#autoLOC_284294";

    public const string ExploreTitle = "#autoLOC_278647";

    public const string FlybyParameter = "#autoLOC_284217";
    public const string FlybySynopsis = "#autoLOC_284437";
    public const string FlybyComplete = "#autoLOC_284283";

    public const string LandParameter = "#autoLOC_269752";
    public const string LandSynopsis = "#autoLOC_284441";
    public const string LandComplete = "#autoLOC_284287";

    public const string SplashParameter = "#autoLOC_284237";
    public const string SplashSynopsis = "#autoLOC_284466";
    public const string SplashComplete = "#autoLOC_284312";

    public const string ScienceMilestoneTitle = "#autoLOC_278643";
    public const string ScienceMilestoneParameter = "#autoLOC_284233";
    public const string ScienceMilestoneSynopsis = "#autoLOC_284462";
    public const string ScienceMilestoneComplete = "#autoLOC_284308";

    public const string FlagMilestoneParameter = "#autoLOC_284213";
    public const string FlagMilestoneSynopsis = "#autoLOC_284433";
    public const string FlagMilestoneComplete = "#autoLOC_284279";

    // ---- the flag contract ------------------------------------------------------------------------------------------------------------

    public const string FlagTitle = "#autoLOC_274001";
    public const string FlagSynopsis = "#autoLOC_273996";
    public const string FlagComplete = "#autoLOC_274006";
    public const string FlagParameter = "#autoLOC_270135";

    // ---- the science contract ---------------------------------------------------------------------------------------------------------

    public const string ScienceSpaceTitle = "#autoLOC_272443";
    public const string ScienceSpaceSynopsis = "#autoLOC_272432";
    public const string ScienceSpaceComplete = "#autoLOC_272451";
    public const string ScienceSpaceParameter = "#autoLOC_269461";
    public const string ScienceSurfaceTitle = "#autoLOC_272445";
    public const string ScienceSurfaceSynopsis = "#autoLOC_272436";
    public const string ScienceSurfaceComplete = "#autoLOC_272453";
    public const string ScienceSurfaceParameter = "#autoLOC_269463";

    // ---- the part test contract -------------------------------------------------------------------------------------------------------

    public const string TestTitle = "#autoLOC_6100005";
    public const string TestSynopsis = "#autoLOC_6100003";
    public const string TestParameter = "#autoLOC_6100001";
    public const string TestComplete = "#autoLOC_266348";
    public const string AltitudeRange = "#autoLOC_270224";
    public const string SpeedRange = "#autoLOC_270225";

    public const string TestAtLaunchSite = "#autoLOC_6100007";
    public const string TestFlying = "#autoLOC_6100009";
    public const string TestLanded = "#autoLOC_6100012";
    public const string TestOrbiting = "#autoLOC_6100014";
    public const string TestSplashed = "#autoLOC_6100016";
    public const string TestSubOrbital = "#autoLOC_6100018";
    public const string TestEscaping = "#autoLOC_6100020";

    // ---- the satellite contract -------------------------------------------------------------------------------------------------------

    public const string SatelliteEquatorialTitle = "#autoLOC_279920";
    public const string SatellitePolarTitle = "#autoLOC_279922";
    public const string SatelliteSpecificTitle = "#autoLOC_279970";
    public const string SatelliteEquatorialSynopsis = "#autoLOC_280015";
    public const string SatellitePolarSynopsis = "#autoLOC_280017";
    public const string SatelliteSpecificSynopsis = "#autoLOC_280065";
    public const string SatelliteEquatorialComplete = "#autoLOC_280077";
    public const string SatellitePolarComplete = "#autoLOC_280079";
    public const string SatelliteSpecificComplete = "#autoLOC_280127";
    public const string SatelliteOrbitParameter = "#autoLOC_284852";
    public const string SatellitePartParameter = "#autoLOC_7001088";
    public const string DeviationReasonable = "#autoLOC_284817";
    public const string DeviationMarginal = "#autoLOC_284820";
    public const string DeviationMinimal = "#autoLOC_284823";
    public const string ApoapsisLine = "#autoLOC_277907";
    public const string PeriapsisLine = "#autoLOC_277915";

    // ---- the rescue contract ----------------------------------------------------------------------------------------------------------

    public const string RescueTitle = "#autoLOC_6100055";
    public const string RescueSynopsis = "#autoLOC_6100062";
    public const string RescueParameter = "#autoLOC_274219";
    public const string RescueComplete = "#autoLOC_274398";
    public const string RescueLost = "#autoLOC_274433";
    public const string RescueExpired = "#autoLOC_274459";

    // ---- plan 609: part and compound recovery -----------------------------------------------------------------------------------------

    /// <summary>"Recover &lt;&lt;1&gt;&gt; from the surface of &lt;&lt;2&gt;&gt;."</summary>
    public const string RecoverSurfaceTitle = "#autoLOC_6100056";

    /// <summary>"Recover &lt;&lt;1&gt;&gt; from orbit of &lt;&lt;2&gt;&gt;."</summary>
    public const string RecoverOrbitTitle = "#autoLOC_6100057";

    /// <summary>"&lt;&lt;1&gt;&gt; left &lt;&lt;2&gt;&gt; on the surface of &lt;&lt;3&gt;&gt;. Recover it on &lt;&lt;4&gt;&gt; without damaging it too much."</summary>
    public const string RecoverSurfaceSynopsis = "#autoLOC_6100064";

    /// <summary>"&lt;&lt;1&gt;&gt; left &lt;&lt;2&gt;&gt; in orbit around &lt;&lt;3&gt;&gt;. Recover it on &lt;&lt;4&gt;&gt; without damaging it too much."</summary>
    public const string RecoverOrbitSynopsis = "#autoLOC_6100065";

    /// <summary>"Rescue &lt;&lt;1&gt;&gt;, who is stranded in orbit around... with valuable data. Return them and what is left of their vessel" (the compound line; <c>[H]</c>: orbit only).</summary>
    public const string CompoundOrbitSynopsis = "#autoLOC_6100068";

    /// <summary>"Recover &lt;&lt;1&gt;&gt; on &lt;&lt;2&gt;&gt;": the parameter line of the part.</summary>
    public const string RecoverParameter = "#autoLOC_274236";

    /// <summary>"Good job! &lt;&lt;1&gt;&gt; has been recovered in one piece and is being analyzed as we speak."</summary>
    public const string RecoverComplete = "#autoLOC_274401";

    // ---- plan 426: survey, station, base and tour -------------------------------------------------------------------------------------

    public const string SurveyTitleOne = "#autoLOC_281262";
    public const string SurveyTitleMany = "#autoLOC_281264";
    public const string SurveySynopsisOne = "#autoLOC_281275";
    public const string SurveySynopsisMany = "#autoLOC_281280";
    public const string SurveyComplete = "#autoLOC_281285";
    public const string SurveySite = "#autoLOC_285739";

    /// <summary>A title made of two keys joined by a plus: "Build a new orbital station" and "around &lt;&lt;1&gt;&gt;.".</summary>
    public const string StationTitle = "#autoLOC_7001020+#autoLOC_7001022";
    public const string StationSynopsis = "#autoLOC_7001072";
    public const string StationComplete = "#autoLOC_7001074";
    public const string StationWord = "#autoLOC_7001017";
    public const string BuildParameter = "#autoLOC_7001085";
    public const string CapabilityAntenna = "#autoLOC_7001075";
    public const string CapabilityDock = "#autoLOC_7001076";
    public const string CapabilityPower = "#autoLOC_7001077";
    public const string JoinOne = "#autoLOC_7001081";
    public const string JoinTwo = "#autoLOC_7001082";
    public const string JoinThree = "#autoLOC_7001083";

    public const string BaseTitle = "#autoLOC_7001080";
    public const string BaseSynopsis = "#autoLOC_278438";
    public const string BaseComplete = "#autoLOC_278446";
    public const string OutpostWord = "#autoLOC_7001078";

    // Plan 783: the install's own texts for expanding a station or an outpost, and the mobile outpost's line.
    /// <summary>"Expand station "&lt;&lt;1&gt;&gt;"" (the name).</summary>
    public const string ExpandStationTitle = "#autoLOC_7001019";

    /// <summary>"We need to build up our infrastructure around &lt;&lt;1&gt;&gt; ... by expanding the station "&lt;&lt;2&gt;&gt;"" (body, name).</summary>
    public const string ExpandStationSynopsis = "#autoLOC_280652";

    /// <summary>"You have finished constructing the necessary additions on the station "&lt;&lt;1&gt;&gt;"" (name).</summary>
    public const string ExpandStationComplete = "#autoLOC_280660";

    /// <summary>"Expand surface outpost "&lt;&lt;1&gt;&gt;" on &lt;&lt;2&gt;&gt;." (name, body).</summary>
    public const string ExpandBaseTitle = "#autoLOC_7001079";

    /// <summary>"We need to build up our infrastructure on &lt;&lt;1&gt;&gt; ... by expanding the outpost "&lt;&lt;2&gt;&gt;"" (body, name).</summary>
    public const string ExpandBaseSynopsis = "#autoLOC_278436";

    /// <summary>"You have finished constructing the necessary additions on the surface outpost "&lt;&lt;1&gt;&gt;"" (name).</summary>
    public const string ExpandBaseComplete = "#autoLOC_278444";

    /// <summary>"Ensure that the &lt;&lt;1&gt;&gt; &lt;&lt;2&gt;&gt;" (the vessel word, what it must be able to do): the expansion's parameter line.</summary>
    public const string EnsureParameter = "#autoLOC_7001086";

    /// <summary>"The outpost must be on motorized wheels."</summary>
    public const string MotorizedLine = "#autoLOC_7001018";

    // ---- plan 790: asteroid recovery (ARM) and mapping (Sentinel) texts, all the install's ----

    public const string ArmLandTitle = "#autoLOC_278134";
    public const string ArmOrbitTitle = "#autoLOC_278136";
    public const string ArmLandSynopsis = "#autoLOC_278155";
    public const string ArmOrbitSynopsis = "#autoLOC_278162";
    public const string ArmComplete = "#autoLOC_278189";
    public const string ArmParameter = "#autoLOC_282739";
    public const string ScanTitle = "#autoLOC_6002308";
    public const string ScanClassTitle = "#autoLOC_6002305";
    public const string ScanAround = "#autoLOC_6002304";
    public const string ScanSynopsis = "#autoLOC_6002309";
    public const string ScanComplete = "#autoLOC_6002311";

    // ---- plan 1120: ARM's solar ejection, Sentinel's inclination and eccentricity variants, the comet contracts, all the install's ----

    /// <summary>"Eject a Class X asteroid out of the solar system." (title and line).</summary>
    public const string ArmEjectTitle = "#autoLOC_278139";
    public const string ArmEjectSynopsis = "#autoLOC_278175";
    public const string ArmEjectComplete = "#autoLOC_278195";
    public const string ScanEccentricityTitle = "#autoLOC_6002306";
    public const string ScanInclinationTitle = "#autoLOC_6002307";
    public const string CometDetectTitle = "#autoLOC_6011147";
    public const string CometDetectSynopsis = "#autoLOC_6011146";
    public const string CometDetectParameter = "#autoLOC_6011148";
    public const string CometDetectComplete = "#autoLOC_8003398";
    public const string CometSampleTitle = "#autoLOC_8012043";
    public const string CometSampleSynopsis = "#autoLOC_8012044";
    public const string CometSampleParameter = "#autoLOC_8012045";
    public const string CometSampleComplete = "#autoLOC_8012046";
    public const string CometShortHint = "#autoLOC_8012047";
    public const string CometIntermediateHint = "#autoLOC_8012048";
    public const string CometLongHint = "#autoLOC_8012049";

    public const string ResourceParameter = "#autoLOC_284677";
    public const string CrewParameter = "#autoLOC_6001095";

    public const string TourTitle = "#autoLOC_283467";
    public const string TourSynopsis = "#autoLOC_7000001";
    public const string TourReturnParameter = "#autoLOC_7000004";
    public const string TourComplete = "#autoLOC_7000006";
    public const string TourLost = "#autoLOC_7000007";
    public const string TourExpired = "#autoLOC_7000008";
    public const string LandOn = "#autoLOC_269752";

    /// <summary>Plan 636: "Suborbital spaceflight on &lt;&lt;1&gt;&gt;", the tour stop that only has to reach space.</summary>
    public const string SuborbitalOf = "#autoLOC_283272";
    public const string FlybyOf = "#autoLOC_284217";
    public const string OrbitOf = "#autoLOC_284225";
    public const string TourSights = "#autoLOC_282101";

    // ---- screens and messages (plan 422) ----------------------------------------------------------------------------------------------

    public const string ContractComplete = "#autoLOC_267072";
    public const string ContractFailed = "#autoLOC_267092";
    public const string ContractExpired = "#autoLOC_267084";
    public const string ContractCancelled = "#autoLOC_266201";
    public const string ParameterComplete = "#autoLOC_268165";
    public const string ParameterFailed = "#autoLOC_268204";
    public const string CompletedLine = "#autoLOC_266348";
    public const string FailedLine = "#autoLOC_266339";
    public const string ExpiredLine = "#autoLOC_266330";
    public const string CancelledLine = "#autoLOC_266312";
    public const string OfferedLine = "#autoLOC_6002414";
    public const string WithdrawnLine = "#autoLOC_6002415";
    public const string AcceptedLine = "#autoLOC_6002416";

    // ---- the Mission Control screen (plan 422) ----------------------------------------------------------------------------------------

    public const string AllContracts = "#autoLOC_900692";
    public const string AcceptButton = "#autoLOC_900693";
    public const string AvailableTab = "#autoLOC_900694";
    public const string ArchivedTab = "#autoLOC_900695";
    public const string CompletedTab = "#autoLOC_900696";
    public const string ActiveTab = "#autoLOC_900697";
    public const string FailedTab = "#autoLOC_900698";
    public const string CancelledTab = "#autoLOC_900699";
    public const string DeclineButton = "#autoLOC_900700";
    public const string CancelButton = "#autoLOC_7001222";
    public const string Briefing = "#autoLOC_266514";
    public const string Objectives = "#autoLOC_266553";
    public const string RewardsHeading = "#autoLOC_266566";
    public const string DeadlineLabel = "#autoLOC_266530";
    public const string ExpiresLabel = "#autoLOC_266526";
    public const string RewardAdvance = "#autoLOC_266649";
    public const string RewardCompletion = "#autoLOC_266651";
    public const string RewardFailure = "#autoLOC_266653";
    public const string RewardDecline = "#autoLOC_266656";
    public const string NoActive = "#autoLOC_7003279";
    public const string NoOffered = "#autoLOC_7003280";
    public const string NoArchived = "#autoLOC_7003281";
    public const string AcceptedToast = "#autoLOC_467303";

    /// <summary>Every key above, for the test that checks they resolve.</summary>
    public static IEnumerable<string> All()
    {
        foreach (var field in typeof(ContractTextKeys).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (field.IsLiteral && field.GetRawConstantValue() is string key)
            {
                // A title of two keys joined by a plus (plan 426) is two keys.
                foreach (var part in key.Split('+'))
                    yield return part;
            }
        }
    }
}

/// <summary>Renders the install's contract texts (plan 421): a key and its arguments in, the player's language out; a key the dictionary lacks shows as the key and is listed in <see cref="Missing"/>.</summary>
public sealed class ContractTexts
{
    private static string Language => LocalizationDictionary.ActiveLanguage;

    private static readonly Regex Possessive = new(@"<<(\d+)\^n>>", RegexOptions.Compiled);
    private static readonly Regex Counted = new(@"<<n:(\d+)>>", RegexOptions.Compiled);
    private static readonly Regex ObjectPronoun = new(@"<<P:\d+>>", RegexOptions.Compiled);
    private static readonly Regex SubjectPronoun = new(@"<<p:\d+>>", RegexOptions.Compiled);
    private static readonly Regex PossessivePronoun = new(@"<<o:\d+>>", RegexOptions.Compiled);
    private static readonly Regex Choice = new(@"<<n:(\d+)\[([^\]]*)\]>>", RegexOptions.Compiled);
    private static readonly Regex ArticleTag = new(@"<<a:(\d+)>>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@" {2,}", RegexOptions.Compiled);

    private readonly LocalizationDictionary? _dictionary;
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);

    public ContractTexts(LocalizationDictionary? dictionary) => _dictionary = dictionary;

    /// <summary>
    /// Plan 2351: the name a player reads for a body whose internal name a contract argument holds (a planet pack's display name), or null to keep the
    /// argument. Only the text changes: a stored contract keeps the internal name, which is its identity.
    /// </summary>
    public System.Func<string, string?>? BodyShownName { get; set; }

    /// <summary>Texts that show their keys (no dictionary): tests and games with an unreadable dictionary.</summary>
    public static ContractTexts Plain { get; } = new(null);

    public IReadOnlyCollection<string> Missing => _missing;

    public bool HasDictionary => _dictionary is not null;

    /// <summary>Plan 1579: the dictionary's text for <paramref name="key"/> in the active language, as written (placeholders not filled), or null.</summary>
    public string? Template(string key) => _dictionary is not null && _dictionary.TryLookup(Language, key, out var template) ? template : null;

    /// <summary>
    /// An argument that is itself a dictionary key (a request's part description) is looked up; one written <c>@key|a,b</c> is the text of <c>key</c> with the arguments <c>a</c> and <c>b</c> (a situation phrase
    /// with its body); anything else is used as it is.
    /// </summary>
    /// <summary>The text of an argument as stored in a contract (<see cref="Argument"/>): a plain string as it is, an <c>@key|args</c> token or a dictionary key rendered (plan 426: screens show a waypoint's name this way).</summary>
    public string Text(string argument) => Argument(argument);

    private string Argument(string a)
    {
        if (a.Length > 1 && a[0] == '@')
        {
            var bar = a.IndexOf('|');
            var key = bar < 0 ? a.Substring(1) : a.Substring(1, bar - 1);
            var rest = bar < 0 ? "" : a.Substring(bar + 1);
            return Render(key, rest.Length == 0 ? null : rest.Split(','));
        }
        if (_dictionary is not null && LocalizationDictionary.IsAutoLocReference(a))
        {
            // A key written with a leading space keeps it ("these<<1>>" reads "these observational").
            var rendered = Render(a.Trim(), null);
            return a[0] == ' ' ? " " + rendered : rendered;
        }
        if (BodyShownName?.Invoke(a) is { Length: > 0 } shown)
            return shown;
        return a;
    }

    /// <summary>The text of <paramref name="key"/> with <paramref name="args"/> filled in (<c>&lt;&lt;1&gt;&gt;</c> is the first).</summary>
    public string Render(string key, IReadOnlyList<string>? args = null)
    {
        if (string.IsNullOrEmpty(key))
            return "";
        if (key[0] == '=')
            return key[1..]; // plan 1399: a Contract Configurator text, already resolved: not a dictionary key
        if (key.IndexOf('+') > 0 && key[0] == '#')
            return string.Join(" ", key.Split('+').Select(part => Render(part, args)));
        var list = args is null ? Array.Empty<string>() : args.Select(Argument).ToArray();
        if (_dictionary is null || !_dictionary.TryLookup(Language, key, out var template))
        {
            if (_dictionary is not null)
                _missing.Add(key);
            return list.Length == 0 ? key : key + " (" + string.Join(", ", list) + ")";
        }
        template = Choice.Replace(template, m =>
        {
            var index = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - 1;
            var options = m.Groups[2].Value.Split('/');
            var n = index >= 0 && index < list.Length && int.TryParse(list[index], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 1;
            // One (or none) is the first form, two or more the last: "has/has/have", "destination/destinations/destinations", "a VIP/tourists" all read right under this rule.
            var pick = n <= 1 ? 0 : options.Length - 1;
            return options[pick].Replace("%d", n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        });
        template = ArticleTag.Replace(template, m =>
        {
            var index = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - 1;
            var word = index >= 0 && index < list.Length ? list[index] : "";
            return word.Length > 0 && "aeiouAEIOU".IndexOf(word[0]) >= 0 ? "an " + word : "a " + word;
        });
        template = Possessive.Replace(template, "<<$1>>");
        template = Counted.Replace(template, "<<$1>>");
        template = ObjectPronoun.Replace(template, "them");
        template = SubjectPronoun.Replace(template, "they");
        template = PossessivePronoun.Replace(template, "their");
        return Spaces.Replace(LocalizationDictionary.Format(template, list), " ");
    }
}
