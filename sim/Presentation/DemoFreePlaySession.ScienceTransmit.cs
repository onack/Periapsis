// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Science;
using Txt = Periapsis.Data.Localization.OwnText;
using Periapsis.Sim.Career;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Science;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Presentation;

/// <summary>One transmission under way (plan 405): the data is sent packet by packet from <see cref="AntennaPartId"/>; the data leaves its holder when the last packet is gone.</summary>
internal sealed class ScienceTransmitJob
{
    public string VesselName = "";
    public string SourcePartId = "";
    public int SourceModule;
    public string SubjectId = "";
    public string AntennaPartId = "";
    public int Packets;
    public int Sent;
    public double IntervalSeconds;
    public double ChargePerPacket;
    public double Timer;

    /// <summary>Plan 429: the link is gone (no connection): the packets wait, nothing is lost, and the transmission resumes with the link.</summary>
    public bool Paused;
    public string? PauseReason;
}

/// <summary>
/// Plan 405: transmitting science through antennas, recovering it with a vessel, a person boarding with data, and the lab (a deliberately small <c>[P]</c> model).
/// A transmission is a job (the vessel's name, the antenna's part id and the data's holder), so it survives the vessel changing place in the world list; it is
/// not saved (a save mid-transmission keeps the data in its holder and the transmission is simply not resumed).
/// </summary>
public sealed partial class DemoFreePlaySession
{
    private readonly List<ScienceTransmitJob> _scienceJobs = new();
    private double _scienceLastUt = double.NaN;
    private double _scienceLabAccumulator;

    /// <summary>Seconds of universal time between two passes of the lab step (the lab works in chunks; a coarser pass is cheaper under warp).</summary>
    public const double ScienceLabStepSeconds = 1.0;

    /// <summary>The results the last recovered vessel brought home (plan 405), as the events the ledger got; empty when none or when nothing was recovered.</summary>
    public IReadOnlyList<ScienceEvent> LastRecoveredScience { get; private set; } = Array.Empty<ScienceEvent>();

    /// <summary>The number of transmissions under way.</summary>
    public int ScienceTransmissionsInProgress => _scienceJobs.Count;

    // ---- antennas and the charge -------------------------------------------------------------------------------------------------------

    private (string PartId, DataTransmitterModule Module)? BestAntenna(WorldVessel entry, out string? why, string? onlyPartId = null)
    {
        why = "no antenna";
        (string, DataTransmitterModule)? best = null;
        if (entry.AssemblyParts is not { } parts)
            return null;
        foreach (var part in parts)
        {
            if (onlyPartId is not null && part.PartInstanceId != onlyPartId)
                continue;
            var modules = TransmitterModulesOf(part.PartName);
            if (modules.Count == 0)
                continue;
            if (IsAntennaName(part.PartName ?? "") && IsBroken(entry, part.PartInstanceId))
            {
                why = "the antenna is broken";
                continue;
            }
            if (IsDeployGatedAntenna(part.PartName ?? "") && !DeployStateOf(entry, part.PartInstanceId).IsExtended)
            {
                why = "the antenna is not extended";
                continue;
            }
            foreach (var m in modules)
            {
                if (m.PacketSizeMits <= 0 || m.PacketIntervalSeconds <= 0)
                    continue;
                if (best is not { } b || m.MitsPerSecond > b.Item2.MitsPerSecond + 1e-9
                    || (System.Math.Abs(m.MitsPerSecond - b.Item2.MitsPerSecond) <= 1e-9 && m.ResourcePerMit < b.Item2.ResourcePerMit))
                    best = (part.PartInstanceId, m);
            }
        }
        if (best is not null)
            why = null;
        return best;
    }

    private double PoolCharge(int vesselIndex) => World.Vessels[vesselIndex].Inventory?.PoolElectricCharge ?? 0.0;

    private bool TryDrawCharge(int vesselIndex, double units)
    {
        if (units <= 0)
            return true;
        var inv = World.Vessels[vesselIndex].Inventory;
        if (inv is null || inv.PoolElectricCharge + 1e-9 < units)
            return false;
        var tanks = inv.Tanks.ToArray();
        var remaining = units;
        for (var i = 0; i < tanks.Length && remaining > 1e-12; i++)
        {
            if (tanks[i].EcFlowMode != EcFlowMode.PoolOnly
                || !string.Equals(tanks[i].Definition.Name, ResourceDefinition.ElectricCharge.Name, StringComparison.Ordinal))
                continue;
            var (tank, drained) = tanks[i].TryDrain(remaining);
            tanks[i] = tank;
            remaining -= drained;
        }
        World.ReplaceInventory(vesselIndex, inv.WithTanks(tanks));
        return true;
    }

    // ---- transmit ----------------------------------------------------------------------------------------------------------------------

    /// <summary>Null when <paramref name="data"/> can start transmitting from vessel <paramref name="vesselIndex"/> now, else why not (plan 405).</summary>
    public string? TransmitRefusal(int vesselIndex, ScienceData data, string? antennaPartId = null)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return "no such vessel";
        var entry = World.Vessels[vesselIndex];
        if (ScienceLink.Refusal(VesselNameOf(vesselIndex)) is { } noLink)
            return noLink;
        if (BestAntenna(entry, out var why, antennaPartId) is not { } antenna)
            return why;
        if (!ScienceTransmission.Cost(data.Amount, antenna.Module).IsPossible)
            return "the antenna cannot send";
        if (entry.Inventory is null || entry.Inventory.PoolElectricChargeCapacity <= ElectricalSystem.Epsilon)
            return "no electric charge";
        foreach (var job in _scienceJobs)
            if (job.SubjectId == data.SubjectId && job.VesselName == VesselNameOf(vesselIndex))
                return "already transmitting";
        return null;
    }

    /// <summary>
    /// Starts transmitting <paramref name="data"/>, held in module <paramref name="module"/> (or a container, <see cref="ScienceDialogRequest.ContainerModule"/>) of a part
    /// (plan 405). The best antenna sends it packet by packet, each packet costing its charge; the data leaves its holder with the last packet. Returns null, or why not.
    /// </summary>
    public string? StartTransmission(int vesselIndex, string partId, int module, ScienceData data, string? antennaPartId = null)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], partId, out var part))
            return "no such part";
        if (ActorFor(vesselIndex, part.PartName) is not (ScienceActor.Inside or ScienceActor.Self))
            return ActionText.NotControlled;
        if (TransmitRefusal(vesselIndex, data, antennaPartId) is { } refusal)
            return refusal;
        var entry = World.Vessels[vesselIndex];
        var antenna = BestAntenna(entry, out _, antennaPartId)!.Value;
        var cost = ScienceTransmission.Cost(data.Amount, antenna.Module);
        _scienceJobs.Add(new ScienceTransmitJob
        {
            VesselName = VesselNameOf(vesselIndex),
            SourcePartId = partId,
            SourceModule = module,
            SubjectId = data.SubjectId,
            AntennaPartId = antenna.PartId,
            Packets = cost.Packets,
            IntervalSeconds = antenna.Module.PacketIntervalSeconds,
            ChargePerPacket = antenna.Module.PacketResourceCost,
        });
        PostMessage(MessageCategory.Science, MessageSeverity.Info, Txt.Get("#PERI_sc_tx_title", data.Title),
            Txt.Get("#PERI_sc_tx_body", cost.Packets.ToString(CultureInfo.InvariantCulture), cost.ChargeUnits.ToString("0.#", CultureInfo.InvariantCulture)));
        return null;
    }

    private int VesselIndexNamed(string name, string partId)
    {
        for (var i = 0; i < World.Vessels.Count; i++)
            if (string.Equals(VesselNameOf(i), name, StringComparison.Ordinal) && TryFindPart(World.Vessels[i], partId, out _))
                return i;
        return -1;
    }

    private static int IndexOfSubject(IReadOnlyList<ScienceData> list, string subjectId)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i].SubjectId, subjectId, StringComparison.Ordinal))
                return i;
        return -1;
    }

    /// <summary>The data a job sends, from its holder, or null when it is no longer there.</summary>
    private ScienceData? JobData(int vesselIndex, ScienceTransmitJob job)
    {
        var state = ScienceStateOf(vesselIndex, job.SourcePartId);
        if (job.SourceModule == LabSourceModule)
            return LabScienceAsData(state);
        if (job.SourceModule == ScienceDialogRequest.ContainerModule)
        {
            var at = IndexOfSubject(state.Stored, job.SubjectId);
            return at < 0 ? null : state.Stored[at];
        }
        var held = state.Module(job.SourceModule).Data;
        return held is not null && held.SubjectId == job.SubjectId ? held : null;
    }

    private void TickTransmissions(double dt)
    {
        for (var j = _scienceJobs.Count - 1; j >= 0; j--)
        {
            var job = _scienceJobs[j];
            var vi = VesselIndexNamed(job.VesselName, job.AntennaPartId);
            if (vi < 0 || !TryFindPart(World.Vessels[vi], job.SourcePartId, out var sourcePart) || JobData(vi, job) is not { } data)
            {
                _scienceJobs.RemoveAt(j);
                continue;
            }
            // Plan 773: one antenna sends one result at a time; a later one waits until the earlier ones of the same antenna are done (the queue of "Transmit all").
            if (WaitsForEarlierJob(j))
                continue;
            // Plan 429 (commnet step 06): with the network on, the packets go out only while there is a connection, at the antenna's rate times the signal; a lost link pauses the
            // transmission (nothing is lost) and a regained one resumes it. With the network off the link is the always-available one and this changes nothing.
            if (ScienceLink.Refusal(job.VesselName) is { } linkRefusal)
            {
                if (!job.Paused)
                    PostMessage(MessageCategory.Science, MessageSeverity.Warning, Txt.Get("#PERI_sc_tx_pause_title", data.Title), Txt.Get("#PERI_sc_tx_pause_body", linkRefusal));
                job.Paused = true;
                job.PauseReason = linkRefusal;
                continue;
            }
            if (job.Paused)
            {
                job.Paused = false;
                job.PauseReason = null;
                PostMessage(MessageCategory.Science, MessageSeverity.Info, Txt.Get("#PERI_sc_tx_resume_title", data.Title), Txt.Get("#PERI_sc_tx_resume_body", job.Sent.ToString(CultureInfo.InvariantCulture),
                    job.Packets.ToString(CultureInfo.InvariantCulture)));
            }
            // Plan 712 (owner design, 2026-10-28): the data is sent continuously, finer than the antenna's packets. Timer is the seconds of data sent (at the full rate), the charge is drawn
            // every step in proportion to it (ChargePerPacket per IntervalSeconds), and the whole is Packets x IntervalSeconds of data and Packets x ChargePerPacket of charge, as the original's.
            // A weak signal slows the data (and so the drain) but does not change the totals. When the pool cannot pay a step, what it has is drawn, the data it paid for is sent, and the
            // transmission is cancelled (plan 703), possibly mid-packet.
            var total = job.Packets * job.IntervalSeconds;
            var advance = System.Math.Min(dt * ScienceLink.RateScale(job.VesselName), total - job.Timer);
            var cancelled = false;
            if (advance > 0)
            {
                var perSecond = job.ChargePerPacket / job.IntervalSeconds;
                var cost = advance * perSecond;
                if (!TryDrawCharge(vi, cost))
                {
                    var have = PoolCharge(vi);
                    if (have > 1e-12)
                        TryDrawCharge(vi, have);
                    job.Timer += perSecond > 0 ? System.Math.Max(0.0, have) / perSecond : 0.0;
                    job.Sent = (int)System.Math.Floor(job.Timer / job.IntervalSeconds + 1e-9);
                    _scienceJobs.RemoveAt(j);
                    CancelTransmission(vi, job, sourcePart.PartName, data);
                    DropQueuedAfter(j, job);
                    cancelled = true;
                }
                else
                {
                    job.Timer += advance;
                    job.Sent = (int)System.Math.Floor(job.Timer / job.IntervalSeconds + 1e-9);
                }
            }
            if (cancelled)
                continue;
            if (job.Timer < total - 1e-9)
                continue;
            job.Sent = job.Packets;
            _scienceJobs.RemoveAt(j);
            CompleteTransmission(vi, job, sourcePart.PartName, data);
        }
    }

    private bool WaitsForEarlierJob(int index)
    {
        var job = _scienceJobs[index];
        for (var i = 0; i < index; i++)
            if (_scienceJobs[i].VesselName == job.VesselName && _scienceJobs[i].AntennaPartId == job.AntennaPartId)
                return true;
        return false;
    }

    /// <summary>Plan 773: the charge ran out under <paramref name="cancelled"/>; the results queued behind it on the same antenna are not started (they stay where they are) and one message says how many.</summary>
    private void DropQueuedAfter(int from, ScienceTransmitJob cancelled)
    {
        var dropped = 0;
        for (var k = _scienceJobs.Count - 1; k >= from; k--)
        {
            var other = _scienceJobs[k];
            if (other.VesselName != cancelled.VesselName || other.AntennaPartId != cancelled.AntennaPartId || other.Timer > 0)
                continue;
            _scienceJobs.RemoveAt(k);
            dropped++;
        }
        if (dropped > 0)
            PostMessage(MessageCategory.Science, MessageSeverity.Warning, Txt.Get("#PERI_sc_txall_stopped"),
                Txt.Get(dropped == 1 ? "#PERI_sc_txall_stopped_one" : "#PERI_sc_txall_stopped_n", dropped.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Plan 773: true when a result's transmission would carry nothing at all (a sample: <c>xmitDataScalar</c> 0 and no lab boost <c>[H]</c>), so "Transmit all" leaves it aboard.</summary>
    private static bool IsSample(ScienceData d) => d.TransmitScalar <= 1e-9 && d.LabBoost <= 1e-9;

    private List<(string PartId, int Module, ScienceData Data)> ResultsAboard(int vesselIndex)
    {
        var list = new List<(string, int, ScienceData)>();
        if (World.Vessels[vesselIndex].AssemblyParts is not { } parts)
            return list;
        foreach (var p in parts)
        {
            var state = ScienceStateOf(vesselIndex, p.PartInstanceId);
            foreach (var e in state.Experiments)
                if (e.Data is { } held)
                    list.Add((p.PartInstanceId, e.Module, held));
            foreach (var s in state.Stored)
                list.Add((p.PartInstanceId, ScienceDialogRequest.ContainerModule, s));
        }
        return list;
    }

    /// <summary>Why the antenna's "Transmit all" cannot run now, or null (plan 773: needs a result that can be sent, and the antenna ready).</summary>
    public string? TransmitAllRefusal(int vesselIndex, string antennaPartId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count || !TryFindPart(World.Vessels[vesselIndex], antennaPartId, out var antennaPart))
            return "no such part";
        if (ActorFor(vesselIndex, antennaPart.PartName) != ScienceActor.Inside)
            return ActionText.NotControlled;
        var results = ResultsAboard(vesselIndex);
        if (results.Count == 0)
            return "no science aboard";
        string? first = null;
        var sendable = 0;
        foreach (var r in results)
        {
            if (IsSample(r.Data))
                continue;
            sendable++;
            var why = TransmitRefusal(vesselIndex, r.Data, antennaPartId);
            if (why is null)
                return null;
            first ??= why;
        }
        return sendable == 0 ? "only samples aboard" : first;
    }

    /// <summary>
    /// Plan 773 (our own addition: the original has no antenna action that sends everything): queues every result aboard the vessel through the antenna
    /// <paramref name="antennaPartId"/>, one after the other, each by the usual rules (a charge per packet, cancelled when the charge runs out). A sample is left aboard and a message names
    /// what was skipped. Returns null, or why nothing was queued.
    /// </summary>
    public string? TransmitAll(int vesselIndex, string antennaPartId)
    {
        if (TransmitAllRefusal(vesselIndex, antennaPartId) is { } refusal)
            return refusal;
        var started = 0;
        var samples = 0;
        var refused = 0;
        foreach (var r in ResultsAboard(vesselIndex))
        {
            if (IsSample(r.Data))
                samples++;
            else if (StartTransmission(vesselIndex, r.PartId, r.Module, r.Data, antennaPartId) is null)
                started++;
            else
                refused++;
        }
        if (samples > 0 || refused > 0)
            PostMessage(MessageCategory.Science, MessageSeverity.Info, Txt.Get("#PERI_sc_txall_title"),
                Txt.Get("#PERI_sc_txall_queued", started.ToString(CultureInfo.InvariantCulture))
                + (samples > 0 ? ", " + Txt.Get("#PERI_sc_txall_skipped", samples.ToString(CultureInfo.InvariantCulture)) : "")
                + (refused > 0 ? ", " + Txt.Get("#PERI_sc_txall_left", refused.ToString(CultureInfo.InvariantCulture)) : ""));
        return null;
    }

    /// <summary>What "Transmit all" would cost and lose (plan 793): the head asks before sending when either warning is set.</summary>
    public sealed record TransmitAllAssessment(int SendableResults, int WorthLessSent, double ScienceIfSent, double ScienceIfRecovered, double ChargeNeeded, double ChargeAvailable)
    {
        /// <summary>True when some result is worth less transmitted than recovered.</summary>
        public bool ValueWarning => WorthLessSent > 0;

        /// <summary>True when the antenna's charge will not last for everything (the pool holds less than the packets cost).</summary>
        public bool ChargeWarning => ChargeNeeded > ChargeAvailable + 1e-9;

        /// <summary>The question's text (plan 793; the original's "Warning!" dialog asks the same before sending data worth less), or null when nothing needs asking.</summary>
        public string? Message
        {
            get
            {
                if (!ValueWarning && !ChargeWarning)
                    return null;
                var inv = CultureInfo.InvariantCulture;
                var lines = new List<string>();
                if (ValueWarning)
                    lines.Add(WorthLessSent.ToString(inv) + (WorthLessSent == 1 ? " result is" : " results are") + " worth less transmitted than recovered ("
                        + ScienceIfSent.ToString("0.#", inv) + " science sent, " + ScienceIfRecovered.ToString("0.#", inv) + " if brought home).");
                if (ChargeWarning)
                    lines.Add("The antenna's charge will not last: sending needs " + ChargeNeeded.ToString("0.#", inv) + " EC and the vessel has "
                        + ChargeAvailable.ToString("0.#", inv) + " EC. Data not sent when it runs out is kept.");
                return string.Join("\n\n", lines);
            }
        }
    }

    /// <summary>Plan 793: what "Transmit all" through the antenna would send, what that is worth against recovering it, and the charge it needs against the pool. Null when it cannot run.</summary>
    public TransmitAllAssessment? AssessTransmitAll(int vesselIndex, string antennaPartId)
    {
        if (TransmitAllRefusal(vesselIndex, antennaPartId) is not null)
            return null;
        var entry = World.Vessels[vesselIndex];
        if (BestAntenna(entry, out _, antennaPartId) is not { } antenna)
            return null;
        var count = 0;
        var worse = 0;
        double sent = 0, recovered = 0, charge = 0;
        foreach (var r in ResultsAboard(vesselIndex))
        {
            if (IsSample(r.Data) || TransmitRefusal(vesselIndex, r.Data, antennaPartId) is not null)
                continue;
            count++;
            charge += ScienceTransmission.Cost(r.Data.Amount, antenna.Module).ChargeUnits;
            if (ScienceExperiments?.Find(r.Data.ExperimentId) is not { } def)
                continue;
            var tx = ScienceValueEstimate.Transmitted(def, ScienceBodies, r.Data.BodyName, r.Data.Situation, r.Data.TransmitScalar, r.Data.LabBoost);
            var rec = ScienceValueEstimate.Recovered(def, ScienceBodies, r.Data.BodyName, r.Data.Situation);
            sent += tx;
            recovered += rec;
            if (tx < rec - 1e-9)
                worse++;
        }
        return new TransmitAllAssessment(count, worse, sent, recovered, charge, PoolCharge(vesselIndex));
    }

    /// <summary>True while a transmission goes out through the antenna (plan 793: the part window then offers Cancel in place of "Transmit all").</summary>
    public bool IsTransmittingThrough(int vesselIndex, string antennaPartId)
    {
        if (vesselIndex < 0 || vesselIndex >= World.Vessels.Count)
            return false;
        var name = VesselNameOf(vesselIndex);
        foreach (var job in _scienceJobs)
            if (job.VesselName == name && job.AntennaPartId == antennaPartId)
                return true;
        return false;
    }

    /// <summary>
    /// Plan 793: stops the queue through the antenna. The packets already sent stay sent (the one under way banks its sent share, as when the charge runs out); the results not started
    /// stay where they are. Returns null, or why nothing was cancelled.
    /// </summary>
    public string? CancelTransmitAll(int vesselIndex, string antennaPartId)
    {
        if (!IsTransmittingThrough(vesselIndex, antennaPartId))
            return "not transmitting";
        var name = VesselNameOf(vesselIndex);
        var waiting = 0;
        for (var j = 0; j < _scienceJobs.Count;)
        {
            var job = _scienceJobs[j];
            if (job.VesselName != name || job.AntennaPartId != antennaPartId)
            {
                j++;
                continue;
            }
            _scienceJobs.RemoveAt(j);
            if (job.Timer > 1e-9 && JobData(vesselIndex, job) is { } data && TryFindPart(World.Vessels[vesselIndex], job.SourcePartId, out var source))
                CancelTransmission(vesselIndex, job, source.PartName, data, "Cancelled");
            else
                waiting++;
        }
        if (waiting > 0)
            PostMessage(MessageCategory.Science, MessageSeverity.Info, Txt.Get("#PERI_sc_tx_cancel_title"),
                Txt.Get(waiting == 1 ? "#PERI_sc_tx_cancel_one" : "#PERI_sc_tx_cancel_n", waiting.ToString(CultureInfo.InvariantCulture)));
        return null;
    }

    /// <summary>
    /// Plan 703 (the original's behaviour, owner): the charge ran out mid-transmission. The packets already sent are banked as a partial transmission (their share of the data and of the value)
    /// and the rest of the data stays in its holder; nothing is sent when no packet got out. A message says so.
    /// </summary>
    private void CancelTransmission(int vesselIndex, ScienceTransmitJob job, string? sourcePartName, ScienceData data, string reason = "Out of electric charge")
    {
        // Plan 712: the share is of the data actually sent (the seconds sent over the whole), not of whole packets.
        var total = job.Packets * job.IntervalSeconds;
        var fraction = total > 0 ? System.Math.Clamp(job.Timer / total, 0.0, 1.0) : 0.0;
        if (job.SourceModule == LabSourceModule)
        {
            CancelLabTransmission(vesselIndex, job, data, fraction, reason);
            return;
        }
        if (fraction > 1e-9)
        {
            var sentPart = data with { Amount = data.Amount * fraction };
            var remaining = data with { Amount = data.Amount * (1.0 - fraction) };
            var state = ScienceStateOf(vesselIndex, job.SourcePartId);
            if (job.SourceModule == ScienceDialogRequest.ContainerModule)
            {
                var list = state.Stored.ToList();
                list[IndexOfSubject(list, job.SubjectId)] = remaining;
                SetScienceState(vesselIndex, job.SourcePartId, state.WithStored(list));
            }
            else if (job.SourceModule < ExperimentModulesOf(sourcePartName).Count)
                SetScienceState(vesselIndex, job.SourcePartId, state.WithModule(state.Module(job.SourceModule) with { Data = remaining }));
            var value = ScienceExperiments?.Find(data.ExperimentId) is { } def
                ? ScienceValueEstimate.Transmitted(def, ScienceBodies, data.BodyName, data.Situation, data.TransmitScalar, data.LabBoost) * fraction
                : 0.0;
            RaiseScience(ScienceEventKind.Transmitted, job.VesselName, job.SourcePartId, sentPart, value);
        }
        PostMessage(MessageCategory.Science, MessageSeverity.Warning, Txt.Get("#PERI_sc_tx_cancel_for", data.Title),
            Txt.Get(job.Sent > 0 ? "#PERI_sc_tx_cancel_rest" : "#PERI_sc_tx_cancel_kept", reason, job.Sent.ToString(CultureInfo.InvariantCulture), job.Packets.ToString(CultureInfo.InvariantCulture)));
    }

    private void CompleteTransmission(int vesselIndex, ScienceTransmitJob job, string? sourcePartName, ScienceData data)
    {
        if (job.SourceModule == LabSourceModule)
        {
            CompleteLabTransmission(vesselIndex, job, data);
            return;
        }
        var state = ScienceStateOf(vesselIndex, job.SourcePartId);
        if (job.SourceModule == ScienceDialogRequest.ContainerModule)
        {
            var rest = state.Stored.ToList();
            rest.RemoveAt(IndexOfSubject(rest, job.SubjectId));
            SetScienceState(vesselIndex, job.SourcePartId, state.WithStored(rest));
        }
        else if (job.SourceModule < ExperimentModulesOf(sourcePartName).Count)
        {
            SetScienceState(vesselIndex, job.SourcePartId, state.WithModule(AfterDataLeft(ExperimentModulesOf(sourcePartName)[job.SourceModule], job.SourceModule)));
        }
        var value = ScienceExperiments?.Find(data.ExperimentId) is { } def
            ? ScienceValueEstimate.Transmitted(def, ScienceBodies, data.BodyName, data.Situation, data.TransmitScalar, data.LabBoost)
            : 0.0;
        RaiseScience(ScienceEventKind.Transmitted, job.VesselName, job.SourcePartId, data, value);
        PostMessage(MessageCategory.Science, MessageSeverity.Good, Txt.Get("#PERI_sc_tx_done_title", data.Title),
            Txt.Get("#PERI_sc_tx_done_body", data.Amount.ToString("0.#", CultureInfo.InvariantCulture), ShownBody(data.BodyName), data.Situation.Words()));
    }

    /// <summary>The line the part window shows for a transmission under way from or by this part, or null.</summary>
    private string? TransmissionStatusText(int vesselIndex, string partId)
    {
        var name = VesselNameOf(vesselIndex);
        foreach (var job in _scienceJobs)
        {
            if (job.VesselName != name || (job.SourcePartId != partId && job.AntennaPartId != partId))
                continue;
            return job.Paused
                ? Txt.Get("#PERI_sc_tx_status_paused", job.SubjectId, job.Sent.ToString(CultureInfo.InvariantCulture), job.Packets.ToString(CultureInfo.InvariantCulture), job.PauseReason ?? "")
                : Txt.Get("#PERI_sc_tx_status", job.SubjectId, job.Sent.ToString(CultureInfo.InvariantCulture), job.Packets.ToString(CultureInfo.InvariantCulture));
        }
        return null;
    }

    // ---- recovery ----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A vessel is recovered (plan 405): every result its parts hold (experiment modules and containers) and the science its labs stored are handed to the ledger once
    /// each, and one message lists them. Called by <see cref="RemoveVessel"/> before the vessel leaves the world.
    /// </summary>
    private IReadOnlyList<ScienceEvent> RecoverScience(WorldVessel entry, string vesselName)
    {
        var events = new List<ScienceEvent>();
        if (entry.ScienceStates is not { } map)
            return events;
        foreach (var (partId, text) in map)
        {
            if (ScienceStateCodec.Parse(text) is not { } state)
                continue;
            foreach (var d in state.AllData())
            {
                var value = ScienceExperiments?.Find(d.ExperimentId) is { } def ? ScienceValueEstimate.Recovered(def, ScienceBodies, d.BodyName, d.Situation) : 0.0;
                var ev = new ScienceEvent(ScienceEventKind.Recovered, World.UniversalTime, vesselName, partId, d.SubjectId, d.ExperimentId, d.BodyName, d.Situation, d.Amount, value, 1.0, d.Source);
                events.Add(ev);
            }
            if (state.Lab is { StoredScience: > 1e-9 } lab)
                events.Add(new ScienceEvent(ScienceEventKind.LabRecovered, World.UniversalTime, vesselName, partId, "", "", "", ScienceSituation.Landed, 0.0, lab.StoredScience));
        }
        // Plan 408: a scientist aboard raises what the vessel brings home (the install's VesselScienceReturn).
        var scientistFactor = ScientistReturnFactor(entry);
        var realLedger = RealScienceLedger;
        var savedMultiplier = realLedger?.RewardMultiplier ?? 1.0;
        if (realLedger is not null)
            realLedger.RewardMultiplier = savedMultiplier * scientistFactor;
        // Plan 415: the points each result brought (the ledger's own amounts) go into the recovery summary, in the order the results were recorded.
        var gains = new Queue<ScienceGain>();
        void OnGain(ScienceGain g) => gains.Enqueue(g);
        if (realLedger is not null)
            realLedger.Gained += OnGain;
        var lines = new List<RecoveredScienceLine>();
        try
        {
            foreach (var ev in events)
            {
                var before = gains.Count;
                ScienceLedger.Record(ev);
                ScienceEventRaised?.Invoke(ev);
                if (ev.Kind is ScienceEventKind.Recovered or ScienceEventKind.LabRecovered)
                {
                    var points = gains.Count > before && gains.Peek().SubjectId == ev.SubjectId ? gains.Dequeue().Points : 0.0;
                    gains.Clear();
                    var title = ev.Kind == ScienceEventKind.LabRecovered ? "Lab science" : ScienceExperiments?.Find(ev.ExperimentId)?.Title ?? ev.ExperimentId;
                    var where = ev.Kind == ScienceEventKind.LabRecovered ? "" : RecoveredScienceLine.WhereWords(ev.Situation, Periapsis.Sim.Science.ScienceLedger.BiomeOf(ev.SubjectId, ev.BodyName, ev.Situation), ShownBody(ev.BodyName));
                    lines.Add(new RecoveredScienceLine(title, points, where));
                }
            }
        }
        finally
        {
            if (realLedger is not null)
            {
                realLedger.Gained -= OnGain;
                realLedger.RewardMultiplier = savedMultiplier;
            }
        }
        _pendingRecoveryScience = lines;
        if (events.Count > 0)
        {
            var mits = events.Where(e => e.Kind == ScienceEventKind.Recovered).Sum(e => e.DataMits);
            PostMessage(MessageCategory.Science, MessageSeverity.Good, Txt.Get("#PERI_sc_rec_title", vesselName),
                Txt.Get("#PERI_sc_rec_body", events.Count(e => e.Kind == ScienceEventKind.Recovered).ToString(CultureInfo.InvariantCulture), mits.ToString("0.#", CultureInfo.InvariantCulture)));
        }
        return events;
    }

    /// <summary>
    /// A person boards a craft (plan 405): what they carry (their container and any result still in their own experiments) goes into the container the boarded part has, else
    /// the first container of the craft, else the boarded part itself. <c>[H]</c>: no data says where it goes; a pod's own container is the natural place.
    /// </summary>
    private void MoveBoardingData(int personVessel, int craftVessel, string boardedPart)
    {
        var person = World.Vessels[personVessel];
        if (person.ScienceStates is not { Count: > 0 } map)
            return;
        var carried = new List<ScienceData>();
        foreach (var text in map.Values)
            if (ScienceStateCodec.Parse(text) is { } state)
                carried.AddRange(state.AllData());
        World.SetScienceStates(personVessel, null);
        if (carried.Count == 0)
            return;
        // Plan 511 (owner): results the craft already holds (or that repeat inside what is carried) are discarded; boarding always succeeds.
        var fresh = new List<ScienceData>();
        var discarded = 0;
        foreach (var d in carried)
        {
            if (HeldSubject(craftVessel, d.SubjectId) is not null || fresh.Any(f => string.Equals(f.SubjectId, d.SubjectId, StringComparison.Ordinal)))
                discarded++;
            else
                fresh.Add(d);
        }
        carried = fresh;
        PostDuplicatesDiscarded(discarded);
        if (carried.Count == 0)
            return;
        var craft = World.Vessels[craftVessel];
        var target = boardedPart;
        if (!TryFindPart(craft, boardedPart, out var boarded) || ContainerModulesOf(boarded.PartName).Count == 0)
        {
            foreach (var p in craft.AssemblyParts ?? Array.Empty<CraftAssemblyPart>())
            {
                if (ContainerModulesOf(p.PartName).Count > 0)
                {
                    target = p.PartInstanceId;
                    break;
                }
            }
        }
        var held = ScienceStateOf(craftVessel, target);
        SetScienceState(craftVessel, target, held.WithStored(held.Stored.Concat(carried).ToList()));
    }

    // ---- the lab ------------------------------------------------------------------------------------------------------------------------

    private string? LabCannotRun(int vesselIndex, string partId, ScienceLabModule lab)
    {
        var entry = World.Vessels[vesselIndex];
        var crew = entry.Crew is { } c && c.TryGetValue(partId, out var names) ? names.Count : 0;
        if (crew < lab.CrewsRequired)
            return Txt.Get("#PERI_sc_lab_need_crew", lab.CrewsRequired.ToString(CultureInfo.InvariantCulture));
        if (_scienceJobs.Any(j => j.SourceModule == LabSourceModule && j.SourcePartId == partId))
            return Txt.Get("#PERI_sc_lab_sending");
        if (ScientistLevelsIn(entry, partId).Count == 0)
            return Txt.Get("#PERI_sc_lab_need_scientist"); // plan 791 [P] (wiki): only scientists research; every level counts, level 0 too
        var held = ScienceStateOf(vesselIndex, partId);
        if (!held.Stored.Any(d => IsPendingResearch(held, d)))
            return Txt.Get("#PERI_sc_lab_no_data");
        if (held.Lab is { } l && TryFindPart(entry, partId, out var labPart) && TryLabOf(labPart.PartName, out _, out var cap) && cap is not null && l.StoredScience >= cap.ScienceCap - 1e-9)
            return Txt.Get("#PERI_sc_lab_full"); // plan 791 [P] (wiki): research stops at 500 stored science until it is sent
        if (entry.Inventory is null || entry.Inventory.PoolElectricCharge <= ElectricalSystem.Epsilon)
            return Txt.Get("#PERI_sc_no_ec");
        return null;
    }

    /// <summary>Starts or stops a lab's research (plan 405). Returns null, or why not.</summary>
    public string? ToggleLab(int vesselIndex, string partId)
    {
        if (vesselIndex != PrimaryVesselIndex || !TryFindPart(World.Vessels[vesselIndex], partId, out var part) || !TryLabOf(part.PartName, out var lab, out var converter) || converter is null)
            return Txt.Get("#PERI_sc_no_lab");
        var state = ScienceStateOf(vesselIndex, partId);
        var running = state.Lab?.Running ?? false;
        if (!running && LabCannotRun(vesselIndex, partId, lab) is { } why)
            return why;
        SetScienceState(vesselIndex, partId, state.WithLab((state.Lab ?? new LabState(false, 0.0, 0.0)) with { Running = !running }));
        return null;
    }

    private (string LabPartId, string? Why)? LabTargetFor(int vesselIndex, string sourcePartId, ScienceData data, string? onlyLab = null)
    {
        if (vesselIndex != PrimaryVesselIndex || PrimaryKind != VesselKind.Craft || World.Vessels[vesselIndex].AssemblyParts is not { } parts)
            return null;
        string? firstWhy = null;
        foreach (var p in parts)
        {
            if (!TryLabOf(p.PartName, out _, out _) || p.PartInstanceId == sourcePartId || onlyLab is not null && p.PartInstanceId != onlyLab)
                continue;
            // Plan 791 [P] (wiki): a lab takes each unique result once; data that does not fit whole is refused.
            var held = ScienceStateOf(vesselIndex, p.PartInstanceId);
            if (held.Lab?.Has(data.SubjectId) == true || held.Stored.Any(h => string.Equals(h.SubjectId, data.SubjectId, StringComparison.Ordinal)))
            {
                firstWhy ??= "this lab already has that result";
                continue;
            }
            var why = ContainerCannotTake(vesselIndex, p.PartInstanceId, LabDataOf(vesselIndex, data), null, true);
            if (why is null)
                return (p.PartInstanceId, null);
            firstWhy ??= why;
        }
        return firstWhy is null ? null : ("", firstWhy);
    }

    private string? FileIntoLab(int vesselIndex, string partId, int module, int dataIndex, ScienceData data, string? onlyLab = null)
    {
        if (LabTargetFor(vesselIndex, partId, data, onlyLab) is not { Why: null } target)
            return LabTargetFor(vesselIndex, partId, data, onlyLab)?.Why ?? Txt.Get("#PERI_sc_no_lab");
        var source = ScienceStateOf(vesselIndex, partId);
        if (module == ScienceDialogRequest.ContainerModule)
        {
            var rest = source.Stored.ToList();
            rest.RemoveAt(dataIndex);
            SetScienceState(vesselIndex, partId, source.WithStored(rest));
        }
        else
        {
            TryFindPart(World.Vessels[vesselIndex], partId, out var part);
            SetScienceState(vesselIndex, partId, source.WithModule(AfterDataLeft(ExperimentModulesOf(part.PartName)[module], module)));
        }
        AddToContainer(vesselIndex, target.LabPartId, LabDataOf(vesselIndex, data));
        var labState = ScienceStateOf(vesselIndex, target.LabPartId);
        var current = labState.Lab ?? new LabState(false, 0.0, 0.0);
        SetScienceState(vesselIndex, target.LabPartId, labState.WithLab(current with { Researched = (current.Researched ?? Array.Empty<string>()).Append(data.SubjectId).ToList() }));
        return null;
    }

    private string? LabStatusText(int vesselIndex, string partId)
    {
        if (!TryFindPart(World.Vessels[vesselIndex], partId, out var part) || !TryLabOf(part.PartName, out var lab, out var converter) || converter is null)
            return null;
        var state = ScienceStateOf(vesselIndex, partId);
        var pending = state.Stored.Count(d => IsPendingResearch(state, d));
        var running = state.Lab?.Running ?? false;
        var pendingData = state.Stored.Where(d => IsPendingResearch(state, d)).Sum(d => d.Amount * (1.0 - d.LabBoost));
        var rate = ScienceLabRules.SciencePerDay(pendingData, ScientistLevelsIn(World.Vessels[vesselIndex], partId));
        var reason = running ? null : LabCannotRun(vesselIndex, partId, lab);
        return ScienceLabRules.StatusText(running, pending, state.Stored.Sum(d => d.Amount), lab.DataStorage, state.Lab?.StoredScience ?? 0.0, converter.ScienceCap, rate, reason);
    }

    private void TickLabs(double dt)
    {
        _scienceLabAccumulator += dt;
        if (_scienceLabAccumulator < ScienceLabStepSeconds)
            return;
        var step = _scienceLabAccumulator;
        _scienceLabAccumulator = 0.0;
        for (var vi = 0; vi < World.Vessels.Count; vi++)
        {
            if (World.Vessels[vi].ScienceStates is not { } map)
                continue;
            foreach (var partId in map.Keys.ToList())
            {
                if (ScienceStateOf(vi, partId) is not { Lab.Running: true } state || !TryFindPart(World.Vessels[vi], partId, out var part)
                    || !TryLabOf(part.PartName, out var lab, out var converter) || converter is null)
                    continue;
                StepLab(vi, partId, part.PartName, state, lab, converter, step);
            }
        }
    }

    private void StepLab(int vi, string partId, string? partName, PartScienceState state, ScienceLabModule lab, ScienceConverterModule converter, double dt)
    {
        var entry = World.Vessels[vi];
        var crew = entry.Crew is { } c && c.TryGetValue(partId, out var names) ? names.Count : 0;
        var labState = state.Lab!;
        if (crew < lab.CrewsRequired || labState.StoredScience >= converter.ScienceCap - 1e-9)
        {
            SetScienceState(vi, partId, state.WithLab(labState with { Running = false }));
            return;
        }
        var levels = ScientistLevelsIn(entry, partId);
        if (levels.Count == 0)
        {
            SetScienceState(vi, partId, state.WithLab(labState with { Running = false }));
            return;
        }
        // Plan 791 [P] (wiki): research draws a flat 5 EC/s whatever the crew, and nothing while the vessel is unloaded (here: not the one being flown).
        // A lab with less charge than it needs works the share it can pay for.
        var loaded = vi == PrimaryVesselIndex;
        var need = loaded ? ScienceLabRules.ResearchChargePerSecond * dt : 0.0;
        var available = entry.Inventory?.PoolElectricCharge ?? 0.0;
        var share = need <= 0 ? 1.0 : System.Math.Min(1.0, available / need);
        if (share <= 1e-6)
        {
            SetScienceState(vi, partId, state.WithLab(labState with { Running = false }));
            return;
        }
        var stored = state.Stored.ToList();
        var pending = 0.0;
        foreach (var d in stored)
            if (IsPendingResearch(state, d))
                pending += d.Amount * (1.0 - d.LabBoost);
        // The data used is a share of what is left (the data decays); the science it gives is 5 per data, to the 500 cap.
        var wanted = ScienceLabRules.DataUsed(pending, levels, dt * share);
        var room = (converter.ScienceCap - labState.StoredScience) / ScienceLabRules.SciencePerData;
        var used = System.Math.Min(wanted, System.Math.Max(0.0, room));
        var timeShare = wanted <= 1e-12 ? 1.0 : used / wanted; // a step that hits the cap pays for the part of it worked
        var fraction = pending <= 1e-12 ? 0.0 : used / pending;
        var science = labState.StoredScience;
        for (var i = 0; i < stored.Count; i++)
        {
            var d = stored[i];
            if (!IsPendingResearch(state, d))
                continue;
            var remaining = d.Amount * (1.0 - d.LabBoost) * (1.0 - fraction);
            var spentNow = d.Amount * (1.0 - d.LabBoost) - remaining;
            var finished = remaining < LabFinishedDataLeft;
            if (finished)
                spentNow += remaining; // what is left of a nearly used-up result goes with it
            var gain = System.Math.Min(converter.ScienceCap - science, ScienceLabRules.ScienceFor(spentNow));
            science += gain;
            stored[i] = d with { LabBoost = finished ? 1.0 : 1.0 - remaining / System.Math.Max(d.Amount, 1e-9) };
            if (finished)
                RaiseScience(ScienceEventKind.LabProcessed, VesselNameOf(vi), partId, stored[i], gain);
        }
        if (need > 0)
            TryDrawCharge(vi, need * share * timeShare);
        var stillPending = stored.Any(d => IsPendingResearch(state, d) && d.LabBoost < 1.0 - 1e-9);
        var running = stillPending && science < converter.ScienceCap - 1e-9;
        SetScienceState(vi, partId, state.WithStored(stored).WithLab(labState with { Running = running, StoredScience = science, ProgressMits = labState.ProgressMits + used }));
    }

    /// <summary>A result with less data than this left counts as used up (the data decays and never quite reaches zero).</summary>
    private const double LabFinishedDataLeft = 0.01;

    /// <summary>True when <paramref name="d"/> was filed into this lab for research and still has data left.</summary>
    private static bool IsPendingResearch(PartScienceState labState, ScienceData d) =>
        labState.Lab?.Has(d.SubjectId) == true && d.LabBoost < 1.0 - 1e-9;

    // ---- the tick ----------------------------------------------------------------------------------------------------------------------

    /// <summary>Advances transmissions and labs by the universal time that passed since the last call (plan 405). Cheap when nothing is going on.</summary>
    private void TickScience()
    {
        var ut = World.UniversalTime;
        if (double.IsNaN(_scienceLastUt))
        {
            _scienceLastUt = ut;
            return;
        }
        var dt = ut - _scienceLastUt;
        _scienceLastUt = ut;
        if (dt <= 0)
            return;
        if (_scienceJobs.Count > 0)
            using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("science.transmissions"))
                TickTransmissions(dt);
        using (Periapsis.Sim.Diagnostics.FrameProfiler.Begin("science.labs"))
            TickLabs(dt);
    }
}
