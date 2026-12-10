// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts.Modules;
using Periapsis.Data.Science;
using Periapsis.Sim.Math;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Save;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Plan 1445: the antenna feed rule in the session (the installed mod's <see cref="IFeedModel"/>, plan 1533): which extended reflector each feed part of a vessel looks at, and the range it adds to the feed's transmitter.
/// The vessel's antenna summary (<see cref="AntennaSummaryOf"/>) and so every link of the network use the raised power; the part window's feed rows read the same result.
/// </summary>
public sealed partial class DemoFreePlaySession
{
    private readonly Dictionary<string, AntennaFeedPartModel?> _feedModels = new(StringComparer.Ordinal);

    // Per vessel: the result for one list of parts and one deploy-state map (replaced, not edited, when they change).
    private readonly Dictionary<int, (object? Parts, object? Deploy, IReadOnlyDictionary<string, FeedHit> Hits)> _feedHits = new();

    private AntennaFeedPartModel? FeedModelOf(string? partName)
    {
        if (partName is null || _partCatalogueByName is null || !_partCatalogueByName.TryGetValue(partName, out var definition))
            return null;
        if (_feedModels.TryGetValue(partName, out var cached))
            return cached;
        AntennaFeedPartModel? model = null;
        if (InstallRootSetting is { Length: > 0 } root)
            model = FeedModels.Resolve(definition, root);
        _feedModels[partName] = model;
        return model;
    }

    /// <summary>What each feed part of vessel <paramref name="vesselIndex"/> sees: part instance id to the reflector it uses (feeds with none in line are absent).</summary>
    public IReadOnlyDictionary<string, FeedHit> AntennaFeedHitsOf(int vesselIndex)
    {
        var none = new Dictionary<string, FeedHit>(0);
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || World.Vessels[vesselIndex].AssemblyParts is not { } parts)
            return none;
        var entry = World.Vessels[vesselIndex];
        if (_feedHits.TryGetValue(vesselIndex, out var cached) && ReferenceEquals(cached.Parts, parts) && ReferenceEquals(cached.Deploy, entry.DeployStates))
            return cached.Hits;

        var feeds = new List<FeedSource>();
        var dishes = new List<DishSource>();
        foreach (var part in parts)
        {
            if (FeedModelOf(part.PartName) is not { } model)
                continue;
            var deployable = IsAntennaName(part.PartName ?? "");
            var extended = !deployable || DeployStateOf(entry, part.PartInstanceId).IsExtended && !IsBroken(entry, part.PartInstanceId);
            if (!extended)
                continue;
            Vec3 Point(Vec3 local) => part.LocalPose.Position + part.LocalPose.Rotation.Rotate(part.Flipped(local));
            Vec3 Axis(Vec3 local) => part.LocalPose.Rotation.Rotate(part.Flipped(local));
            if (model.Feed is { } feed)
                feeds.Add(new FeedSource(part.PartInstanceId, Point(feed.Position), Axis(feed.Direction), feed.Scale, feed.RayDistance));
            if (model.Dish is { } dish)
            {
                var tris = new Vec3[dish.Triangles.Count];
                for (var i = 0; i < tris.Length; i++)
                    tris[i] = Point(dish.Triangles[i]);
                dishes.Add(new DishSource(part.PartInstanceId, TitleOf(part.PartName), dish.AddedRange, tris));
            }
        }
        var hits = new Dictionary<string, FeedHit>(StringComparer.Ordinal);
        if (dishes.Count > 0)
            foreach (var feed in feeds)
                if (FeedModels.Cast(feed, dishes) is { } hit)
                    hits[feed.PartId] = hit;
        _feedHits[vesselIndex] = (parts, entry.DeployStates, hits);
        return hits;
    }

    private string TitleOf(string? partName) =>
        partName is not null && _partCatalogueByName is not null && _partCatalogueByName.TryGetValue(partName, out var definition) && !string.IsNullOrEmpty(definition.Title) ? definition.Title! : partName ?? "";

    /// <summary>The transmitter modules of an antenna part with the feed bonus on the feed's first transmitter (published rule: the part's one feedable transmitter).</summary>
    private IReadOnlyList<DataTransmitterModule> WithFeedBonus(IReadOnlyList<DataTransmitterModule> modules, string partInstanceId, IReadOnlyDictionary<string, FeedHit> hits)
    {
        if (modules.Count == 0 || !hits.TryGetValue(partInstanceId, out var hit) || hit.BonusMetres <= 0)
            return modules;
        var raised = new List<DataTransmitterModule>(modules);
        raised[0] = raised[0] with { AntennaPower = raised[0].AntennaPower + hit.BonusMetres };
        return raised;
    }

    private AntennaFeedReadout? FeedReadoutOf(int vesselIndex, string partInstanceId, string? partName)
    {
        if (FeedModelOf(partName) is not { Feed: { } feed })
            return null;
        return AntennaFeedHitsOf(vesselIndex).TryGetValue(partInstanceId, out var hit)
            ? new AntennaFeedReadout(hit.BonusMetres, hit.ReflectorTitle, feed.Scale * 100.0)
            : new AntennaFeedReadout(0.0, null, feed.Scale * 100.0);
    }
}
