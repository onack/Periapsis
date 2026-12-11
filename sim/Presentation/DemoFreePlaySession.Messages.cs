// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Crew;
using Periapsis.Sim.Messages;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 364: the game's message log and the session's posts to it. The log is kept per game by the head (<c>GameFolder.ReadMessages</c> and <c>WriteMessages</c>; the head loads it into
/// <see cref="Messages"/> with <see cref="MessageLog.ReplaceWith"/> and writes it when <see cref="MessageLog.Changed"/> fires). Posts are made where the event happens, so
/// every way a vessel or a person is lost, recovered or returned says so, whichever head is showing.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>The game's messages (plan 364). Anything may post to it; the career's contracts and the science tree are meant to.</summary>
    public MessageLog Messages { get; private set; } = new();

    /// <summary>
    /// Makes <paramref name="log"/> the session's log (plan 364): a head that keeps one log per game, shared by every window and written to the game's folder, hands it in so the
    /// session's posts land in it. Messages already posted to the session's own log are carried over.
    /// </summary>
    public void UseMessageLog(MessageLog log)
    {
        if (ReferenceEquals(log, Messages))
            return;
        foreach (var message in Messages.NewestFirst().Reverse())
            log.Post(message.UniversalTime, message.Category, message.Severity, message.Title, message.Body);
        Messages = log;
    }

    /// <summary>Posts a message stamped with the session's universal time. The hook for contracts and science: <c>PostMessage(MessageCategory.Contract, ...)</c>.</summary>
    public GameMessage PostMessage(MessageCategory category, MessageSeverity severity, string title, string body = "", bool toast = false)
    {
        var message = Messages.Post(World.UniversalTime, category, severity, title, body);
        // Plan 427: a career reward or penalty is also shown on the screen for a moment (the head drains the queue each frame).
        if (CareerToasts.Qualifies(_gameMode, category, severity, toast))
        {
            _careerToasts.Add(CareerToasts.Make(severity, title, body));
            if (_careerToasts.Count > MaxQueuedCareerToasts)
                _careerToasts.RemoveAt(0);
        }
        return message;
    }

    /// <summary>The game-message title of a refused load with parts the install does not hold (plan 663).</summary>
    public static string MissingPartsTitle => Periapsis.Data.Localization.OwnText.Get("#PERI_sim_missing_parts_title");

    /// <summary>
    /// Plan 2296: reads a craft file for an orbital spawn. A part the catalogue does not hold is refused (<see cref="RefuseCraftWithMissingParts"/> posts the message) and null is
    /// returned, so the caller changes nothing; nothing is stripped. The file itself is not touched.
    /// </summary>
    private Periapsis.Data.Craft.CraftDocument? ReadOrbitalCraftFile(string path, Periapsis.Data.Parts.PartCatalogue catalogue)
    {
        var craft = Periapsis.Data.Craft.CraftDocument.Parse(File.ReadAllText(path));
        return RefuseCraftWithMissingParts(Periapsis.Sim.Craft.CraftMissingParts.NamesMissing(craft, catalogue)) ? null : craft;
    }

    /// <summary>Plan 663: the modules of the part type <paramref name="partName"/> this build leaves inert (a third-party plugin's), empty for none or an unknown part.</summary>
    public IReadOnlyList<string> UnsupportedModulesOf(string partName) =>
        _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(partName, out var def) ? def.UnsupportedModules : Array.Empty<string>();

    private const int MaxQueuedCareerToasts = 8;
    private readonly List<CareerToast> _careerToasts = new();

    /// <summary>Plan 427: the career toasts posted since the last call, oldest first (the queue is emptied). The head shows them as one toast line, coloured by the worst severity among them.</summary>
    public IReadOnlyList<CareerToast> TakeCareerToasts()
    {
        if (_careerToasts.Count == 0)
            return Array.Empty<CareerToast>();
        var taken = _careerToasts.ToArray();
        _careerToasts.Clear();
        return taken;
    }

    public string DateText(double universalTime) => TrackingStationModel.FormatUniversalTime(universalTime);

    /// <summary>The names of the people lost, in the message's words, with the date a missing one returns when the mode sends them missing.</summary>
    private void PostCrewLost(IReadOnlyList<string> lost, string vessel)
    {
        var returnDate = World.MissingReturnUt is { } back ? DateText(back) : "";
        PostMessage(MessageCategory.Crew, MessageSeverity.Critical, MessageTexts.CrewLostTitle(lost, vessel),
            MessageTexts.CrewLostBody(lost, vessel, World.CrewReturnsAtOnce, returnDate));
    }

    /// <summary>The effective type of a vessel of the world is debris (a dropped stage: routine, no message).</summary>
    private bool IsDebrisVessel(int index)
    {
        var entry = World.Vessels[index];
        return VesselTypes.Effective(entry.Kind, entry.Vessel.Name, entry.TypeName) == VesselTypes.Debris;
    }
}
