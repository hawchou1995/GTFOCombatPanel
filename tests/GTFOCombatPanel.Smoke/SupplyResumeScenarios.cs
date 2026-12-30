using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

// Supply-resume: a client that re-enters the SAME expedition it has just left moves its own run counter on by
// one while the host and the other clients still in that expedition keep theirs. ObserveExpedition used to
// re-anchor only the host's ledger note; the other human still on the roster kept its note fenced to the run
// this machine left, so its own row/split (equal generation, same expedition) were refused and its supply
// row printed `17 / ? / ?`. These scenarios drive the real receive path (SquadNet.TryAccept -> Drain -> the
// exchange callbacks as CombatSync wires them) and the real projection/settlement/board rendering, and they
// pin the boundary: a different expedition id, a host change, a generation gap, a departed seat or an
// unannounced old-generation packet never opens the same door.
internal static partial class Program
{
    private const ulong ResumeLocal = 0x8101UL, ResumeHost = 0x8202UL, ResumePeer = 0x8303UL, ResumeOther = 0x8404UL;
    private const string ResumeSession = "resume-same-expedition";
    private static float _resumeNow;

    private sealed class ResumeSquad
    {
        internal readonly SquadExchange Exchange = new SquadExchange();
        internal readonly List<CombatPlayer> Measured = new List<CombatPlayer>();
        internal ulong Local, Master;
        internal ulong[] Peers = Array.Empty<ulong>();
        internal bool LastAccepted;
        internal string LastKind = string.Empty;

        internal static ResumeSquad Of(ulong local, ulong master, params ulong[] peers)
        {
            var squad = new ResumeSquad { Local = local, Master = master, Peers = peers };
            squad.Exchange.Configure(local, 1, 2, 3, 0);
            squad.Exchange.ConfigureSupplyEvidence(
                receiver => (byte)(receiver == local ? 3 : 0), _ => 0L, _ => false);
            squad.Measured.Add(new CombatPlayer(local) { Name = "local", StatisticsAvailable = true });
            squad.Seat();
            ResumeWire(squad);
            return squad;
        }

        internal void Seat()
        {
            var roster = new List<SquadPeer> { new SquadPeer(Local, 0, true, false, Master == Local) };
            for (int index = 0; index < Peers.Length; index++)
            {
                if (Peers[index] == 0UL || Peers[index] == Local) continue;
                roster.Add(new SquadPeer(Peers[index], index + 1, false, false, Peers[index] == Master));
            }
            if (Master != 0UL && Master != Local && !roster.Exists(p => p.Lookup == Master))
                roster.Add(new SquadPeer(Master, roster.Count, false, false, true));
            Exchange.SetRoster(roster, Master == Local);
        }

        // The lobby edge and the first frame of the next level, then the expedition id is observed.
        internal void Reenter(string sessionGuid, bool observe = true)
        {
            Seat();
            Exchange.ResetPeers();
            Exchange.ResetForExpedition();
            Seat();
            if (observe && sessionGuid != null) Exchange.ObserveExpedition(sessionGuid);
            SquadNet.Drain();
        }
    }

    private static void ResumeWire(ResumeSquad squad)
    {
        SquadExchange exchange = squad.Exchange;
        SquadNet.OnHello = (sender, generation, owner) =>
        {
            SquadDecision decision = exchange.OnHello(sender, generation, _resumeNow, out _);
            squad.LastKind = "hello"; squad.LastAccepted = decision.Accepted;
        };
        SquadNet.OnSnapshot = (sender, generation, snapshot) =>
        {
            SquadDecision decision = exchange.OnSnapshot(sender, generation, snapshot, _resumeNow);
            squad.LastKind = "snapshot"; squad.LastAccepted = decision.Accepted;
        };
        SquadNet.OnSupplyKinds = (sender, generation, kinds) =>
        {
            SquadDecision decision = exchange.OnSupplyKinds(sender, generation, kinds, _resumeNow);
            squad.LastKind = "supply kinds"; squad.LastAccepted = decision.Accepted;
        };
        SquadNet.OnSupplyEvidence = (sender, generation, evidence) =>
        {
            SquadDecision decision = exchange.OnSupplyEvidence(sender, generation, evidence, _resumeNow);
            squad.LastKind = "supply evidence"; squad.LastAccepted = decision.Accepted;
        };
        SquadNet.OnProtocolMismatch = (sender, version) => { };
        SquadNet.LocalEpoch = () => exchange.Generation;
    }

    private static void ResumeClearWire()
    {
        SquadNet.OnHello = null; SquadNet.OnSnapshot = null; SquadNet.OnSupplyKinds = null;
        SquadNet.OnSupplyEvidence = null; SquadNet.OnProtocolMismatch = null;
        SquadNet.LocalEpoch = null;
        SquadNet.Drain();
    }

    private static void ResumeDeliver(byte[] packet, ulong sender)
    {
        SquadNet.TryAccept(packet, (uint)packet.Length, sender);
        SquadNet.Drain();
    }

    private static void ResumeHello(ulong sender, uint generation)
        => ResumeDeliver(SquadPackets.Hello(sender, generation, SyncProtocol.Version), sender);

    private static SyncSnapshot ResumeRow(ulong owner, uint total, uint ammo, uint tool, uint medical, bool kindsKnown = true)
    {
        var row = new CombatPlayer(owner) { Name = "seat", StatisticsAvailable = true };
        row.Impact.SelfSupplyUses = total;
        row.Impact.SelfAmmoUses = ammo;
        row.Impact.SelfToolUses = tool;
        row.Impact.SelfMedicalUses = medical;
        row.Impact.SelfSupplyKindsKnown = kindsKnown;
        return SyncProtocol.Capture(row, 1, 2, 3, 0, total, true, false);
    }

    private static void ResumeSnapshot(ulong sender, uint generation, ulong owner, uint total, uint ammo, uint tool, uint medical, bool kindsKnown = true)
        => ResumeDeliver(SquadPackets.Snapshot(ResumeRow(owner, total, ammo, tool, medical, kindsKnown), generation, SyncProtocol.Version), sender);

    private static void ResumeKindsSend(ulong sender, uint generation, ulong owner, uint total, uint ammo, uint tool, uint medical)
        => ResumeDeliver(SquadPackets.SupplyKinds(
            new SyncProtocol.SupplyKinds { Owner = owner, Total = total, Ammo = ammo, Tool = tool, Medical = medical },
            generation, SyncProtocol.Version), sender);

    private static SupplyEvidence ResumeEvidence(ulong owner, uint senderRun, uint recipientRun, uint revision, uint ammo, uint tool, uint medical, byte known, byte flags)
        => new SupplyEvidence
        {
            Owner = owner, SenderRun = senderRun, RecipientRun = recipientRun, Revision = revision,
            Ammo = ammo, Tool = tool, Medical = medical, Known = known, Flags = flags,
        };

    private static void ResumeEvidenceSend(ulong sender, uint generation, in SupplyEvidence evidence)
    {
        byte[] packet = SquadPackets.SupplyEvidencePacket(evidence, generation, SyncProtocol.Version);
        if (packet != null) ResumeDeliver(packet, sender);
    }

    private static ImpactCounters ResumeView(ResumeSquad squad, ulong owner)
    {
        List<CombatPlayer> rows = squad.Exchange.Project(squad.Measured, squad.Local, false);
        for (int index = 0; index < rows.Count; index++)
            if (rows[index] != null && rows[index].Lookup == owner) return rows[index].Impact;
        return null;
    }

    private static string ResumeCell(ImpactCounters counters)
        => counters == null ? "<no row>" : CombatStrings.SupplyCellView("—", counters.SupplyKnownMask,
            counters.ViewAmmoUses, counters.ViewToolUses, counters.ViewMedicalUses);

    private static string ResumeBoardCell(ImpactCounters counters)
    {
        var input = new ImpactInput { Name = "Seat", Lookup = 1, Counters = counters };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        return ImpactBoard.MetricFields(report.Entries[0], ImpactMetric.SupplyEfficiency, KillTier.Minor, false, true)[0];
    }

    private static string ResumeSettledCell(ResumeSquad squad, ulong owner, uint run)
    {
        List<CombatPlayer> rows = squad.Exchange.Project(squad.Measured, squad.Local, false);
        List<CombatPlayer> settled = new SettlementRows().Update(rows, run);
        for (int index = 0; index < settled.Count; index++)
            if (settled[index].Lookup == owner) return ResumeCell(settled[index].Impact);
        return "<no settled row>";
    }

    // Run 2 of the same expedition: the host (run 2) is on the roster and the peer (run 2) has already
    // stated its row and split, so both ledgers hold generation 2 in this machine's run 2.
    private static ResumeSquad ResumeRun2(uint hostRun = 2u, uint peerRun = 2u)
    {
        _resumeNow = 1f;
        var squad = ResumeSquad.Of(ResumeLocal, ResumeHost, ResumeHost, ResumePeer, ResumeOther);
        squad.Exchange.ResetForExpedition();              // local run 2
        squad.Seat();
        squad.Exchange.ObserveExpedition(ResumeSession);
        ResumeHello(ResumeHost, hostRun);
        ResumeSnapshot(ResumeHost, hostRun, ResumePeer, 19u, 17u, 0u, 0u, false);
        ResumeHello(ResumePeer, peerRun);
        ResumeSnapshot(ResumePeer, peerRun, ResumePeer, 19u, 17u, 0u, 2u);
        ResumeKindsSend(ResumePeer, peerRun, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "supply kinds" && squad.LastAccepted, "resume setup: the peer's run-2 split is taken in run 2");
        Check(ResumeCell(ResumeView(squad, ResumePeer)) == "— / 17 / 0 / 2",
            "resume setup: run-2 row renders its split: " + ResumeCell(ResumeView(squad, ResumePeer)));
        return squad;
    }

    private static ResumeSquad ResumeInSameExpedition(uint hostRun = 2u, uint peerRun = 2u)
    {
        ResumeSquad squad = ResumeRun2(hostRun, peerRun);
        squad.Reenter(ResumeSession);                    // same GUID, same host: local run 3
        Check(squad.Exchange.Generation == 3u, "resume setup: this machine re-entered the same expedition at run 3");
        return squad;
    }

    // The recorded shape: local 3, host 2, peer 2 in the same expedition, host relay 19/17 first and
    // then the peer's own split 17/0/2, with no fresh hello needed for the v8 row and split.
    private static void ResumeScenario_ReentryHostFirst()
    {
        ResumeSquad squad = ResumeInSameExpedition();
        _resumeNow = 20f;
        ResumeSnapshot(ResumeHost, 2u, ResumePeer, 19u, 17u, 0u, 0u, false);
        Check(squad.LastAccepted, "reentry host first: the host at run 2 still describes the peer after the same-GUID rebind");
        Check(ResumeCell(ResumeView(squad, ResumePeer)) == "— / 17 / ? / ?",
            "reentry host first: the host's pair without a split prints 17/?/?: " + ResumeCell(ResumeView(squad, ResumePeer)));

        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "snapshot" && squad.LastAccepted,
            "reentry host first: the peer's own row at run 2 is taken in run 3 without a fresh hello");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "supply kinds" && squad.LastAccepted,
            "reentry host first: the peer's own split 17/0/2 at run 2 is taken in run 3 without a fresh hello");
        ImpactCounters view = ResumeView(squad, ResumePeer);
        Check(view != null && view.HasSupplyView && view.SupplyKnownMask == 3 && view.ViewAmmoUses == 17
              && view.ViewToolUses == 0 && view.ViewMedicalUses == 2,
            "reentry host first: SetSupplyView carries the owner's 17/0/2: " + ResumeCell(view));
        Check(ResumeCell(view) == "— / 17 / 0 / 2", "reentry host first: SupplyCellView prints — / 17 / 0 / 2");
        Check(ResumeBoardCell(view) == "— / 17 / 0 / 2", "reentry host first: the board's rendered cell is — / 17 / 0 / 2: " + ResumeBoardCell(view));
        Check(ResumeSettledCell(squad, ResumePeer, 3u) == "— / 17 / 0 / 2",
            "reentry host first: the settlement row draws — / 17 / 0 / 2: " + ResumeSettledCell(squad, ResumePeer, 3u));

        // A later host relay must not displace the owner's pair or split.
        _resumeNow = 21f;
        ResumeSnapshot(ResumeHost, 2u, ResumePeer, 19u, 17u, 0u, 0u, false);
        ResumeKindsSend(ResumeHost, 2u, ResumePeer, 19u, 17u, 0u, 0u);
        ImpactCounters again = ResumeView(squad, ResumePeer);
        Check(again != null && again.SupplyKnownMask == 3 && again.ViewAmmoUses == 17 && again.ViewToolUses == 0
              && again.ViewMedicalUses == 2,
            "reentry host first: a later host relay keeps the owner's 17/0/2: " + ResumeCell(again));
        ResumeClearWire();
    }

    // Reverse arrival order: the owner's own row and split arrive first, the host relay afterwards.
    private static void ResumeScenario_ReentryOwnerFirst()
    {
        ResumeSquad squad = ResumeInSameExpedition();
        _resumeNow = 30f;
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "snapshot" && squad.LastAccepted, "reentry owner first: the peer's own row is taken first");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "supply kinds" && squad.LastAccepted, "reentry owner first: the peer's own split is taken first");
        ResumeSnapshot(ResumeHost, 2u, ResumePeer, 19u, 17u, 0u, 0u, false);
        ResumeKindsSend(ResumeHost, 2u, ResumePeer, 19u, 17u, 0u, 0u);
        ImpactCounters view = ResumeView(squad, ResumePeer);
        Check(view != null && view.HasSupplyView && view.SupplyKnownMask == 3 && view.ViewAmmoUses == 17
              && view.ViewToolUses == 0 && view.ViewMedicalUses == 2,
            "reentry owner first: the later host relay keeps the owner's 17/0/2: " + ResumeCell(view));
        Check(ResumeSettledCell(squad, ResumePeer, 3u) == "— / 17 / 0 / 2",
            "reentry owner first: settlement draws — / 17 / 0 / 2: " + ResumeSettledCell(squad, ResumePeer, 3u));
        ResumeClearWire();
    }

    // Host at its own run 4 while local re-enters at 3 and the peer stays at 2: the two machines' counters
    // are independent and never paired across each other, in either arrival order.
    private static void ResumeScenario_ReentryIndependentCounters()
    {
        foreach (bool hostFirst in new[] { true, false })
        {
            ResumeSquad squad = ResumeInSameExpedition(4u, 2u);
            _resumeNow = 40f;
            if (hostFirst)
            {
                ResumeSnapshot(ResumeHost, 4u, ResumePeer, 19u, 17u, 0u, 0u, false);
                ResumeKindsSend(ResumeHost, 4u, ResumePeer, 19u, 17u, 0u, 0u);
            }
            ResumeSnapshot(ResumePeer, 2u, ResumePeer, 21u, 19u, 0u, 2u);
            ResumeKindsSend(ResumePeer, 2u, ResumePeer, 21u, 19u, 0u, 2u);
            if (!hostFirst)
            {
                ResumeSnapshot(ResumeHost, 4u, ResumePeer, 19u, 17u, 0u, 0u, false);
                ResumeKindsSend(ResumeHost, 4u, ResumePeer, 19u, 17u, 0u, 0u);
            }
            ImpactCounters view = ResumeView(squad, ResumePeer);
            Check(view != null && view.HasSupplyView && view.SupplyKnownMask == 3 && view.ViewAmmoUses == 19
                  && view.ViewToolUses == 0 && view.ViewMedicalUses == 2,
                (hostFirst ? "host(4) first: " : "owner(2) first: ") + "counters stay per machine: " + ResumeCell(view));
            ResumeClearWire();
        }
    }

    // Owner split arrives before the owner's own row, after the host relay; duplicate row is idempotent.
    private static void ResumeScenario_ReentrySplitBeforeRow()
    {
        ResumeSquad squad = ResumeInSameExpedition();
        _resumeNow = 50f;
        ResumeSnapshot(ResumeHost, 2u, ResumePeer, 19u, 17u, 0u, 0u, false);
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "supply kinds" && squad.LastAccepted, "split before row: the owner's split is taken first");
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "snapshot" && squad.LastAccepted, "split before row: the owner's row afterwards is taken");
        Check(ResumeCell(ResumeView(squad, ResumePeer)) == "— / 17 / 0 / 2",
            "split before row: row and split still pair: " + ResumeCell(ResumeView(squad, ResumePeer)));
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastAccepted && ResumeCell(ResumeView(squad, ResumePeer)) == "— / 17 / 0 / 2",
            "split before row: a duplicate owner row is idempotent: " + ResumeCell(ResumeView(squad, ResumePeer)));
        ResumeClearWire();
    }

    // The local machine's own row is measured here: a host relayed split about it without a paired positive
    // host medical observation is refused, and the local counters stay as measured.
    private static void ResumeScenario_LocalOwnRowRefusal()
    {
        ResumeSquad squad = ResumeInSameExpedition();
        _resumeNow = 55f;
        ResumeKindsSend(ResumeHost, 2u, ResumeLocal, 5u, 3u, 0u, 2u);
        Check(squad.LastKind == "supply kinds" && !squad.LastAccepted,
            "local own row: a host split about this machine's own row without a paired medical observation is refused");
        CombatPlayer local = ResumeFind(squad.Exchange.Project(squad.Measured, squad.Local, false), ResumeLocal);
        Check(local != null && local.Impact.SelfSupplyUses == 0 && local.Impact.SelfAmmoUses == 0,
            "local own row: the refused host split never wrote this machine's counters");
        ResumeClearWire();
    }

    private static void ResumeScenario_ProtectionsHold()
    {
        // (a) A different non-empty expedition id with a delayed old-generation hello plus old row/split:
        // no rebind happens, so the old-generation data stays refused in the new run.
        ResumeSquad otherGuid = ResumeRun2();
        otherGuid.Reenter("resume-other-expedition");
        Check(otherGuid.Exchange.Generation == 3u, "protection: different-GUID setup enters run 3");
        _resumeNow = 60f;
        ResumeHello(ResumePeer, 2u);
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(otherGuid.LastKind == "snapshot" && !otherGuid.LastAccepted,
            "protection: a different expedition id + old hello + old row keeps the old generation refused");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(!otherGuid.LastAccepted, "protection: a different expedition id + old hello + old split keeps the old generation refused");
        Check(ResumeView(otherGuid, ResumePeer) == null,
            "protection: the different-GUID old row created no cached row: " + ResumeCell(ResumeView(otherGuid, ResumePeer)));
        ResumeClearWire();

        // (b) Host change with the same expedition id: the rebind condition (same host) fails, so the new
        // run refuses the old generation even with a delayed old hello and old statistics.
        ResumeSquad migrated = ResumeRun2();
        _resumeNow = 61f;
        migrated.Master = ResumeOther;
        migrated.Seat();                                  // authority moved to ResumeOther
        migrated.Reenter(ResumeSession);
        Check(migrated.Exchange.Generation == 3u && migrated.Exchange.RoleIsMaster == false,
            "protection: host change keeps this machine a client at run 3");
        ResumeHello(ResumePeer, 2u);
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(!migrated.LastAccepted, "protection: host change + old hello + old row refuses the old generation");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(!migrated.LastAccepted, "protection: host change + old hello + old split refuses the old generation");
        ResumeHello(ResumeHost, 2u);
        ResumeSnapshot(ResumeHost, 2u, ResumeLocal, 8u, 5u, 2u, 1u);
        Check(!migrated.LastAccepted, "protection: after a host change the old host cannot describe this machine's row");
        ResumeEvidenceSend(ResumeHost, 2u, ResumeEvidence(ResumeLocal, 2u, 3u, 1u, 8u, 5u, 2u, 7, SupplyEvidence.FlagHostAggregate));
        Check(!migrated.LastAccepted, "protection: after a host change the old host's aggregate is refused");
        ResumeClearWire();

        // (c) Same GUID and host but not the immediately preceding generation (two resets without an observe
        // in between): no rebind, old generation stays refused.
        ResumeSquad gap = ResumeRun2();
        _resumeNow = 62f;
        gap.Reenter(null, observe: false);
        gap.Reenter(null, observe: false);                // local run 4 without observing the expedition id
        Check(gap.Exchange.Generation == 4u, "protection: gap setup moves this machine two runs on");
        gap.Exchange.ObserveExpedition(ResumeSession);
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(!gap.LastAccepted, "protection: same GUID/host but a generation gap does not rebind the peer");
        ResumeClearWire();

        // (d) Same GUID and host but the peer is no longer on the roster at re-entry: no rebind.
        ResumeSquad departed = ResumeRun2();
        _resumeNow = 63f;
        departed.Peers = new[] { ResumeHost, ResumeOther };
        departed.Reenter(ResumeSession);
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(!departed.LastAccepted, "protection: a departed seat is not rebound at re-entry");
        ResumeClearWire();

        // (e) A genuinely new expedition (different GUID) where the peer advanced to run 3 is taken as
        // before; its old run-2 data and an old hello at run 2 cannot reopen the abandoned number.
        ResumeSquad advanced = ResumeRun2();
        _resumeNow = 64f;
        advanced.Reenter("resume-new-expedition");
        Check(advanced.Exchange.Generation == 3u, "protection: new expedition moves this machine to run 3");
        ResumeHello(ResumePeer, 3u);
        ResumeSnapshot(ResumePeer, 3u, ResumePeer, 21u, 19u, 0u, 2u);
        Check(advanced.LastAccepted, "protection: a peer at generation 3 in a new expedition is accepted as before");
        ResumeKindsSend(ResumePeer, 3u, ResumePeer, 21u, 19u, 0u, 2u);
        Check(advanced.LastAccepted, "protection: the peer's run-3 split is accepted");
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(!advanced.LastAccepted, "protection: the old run-2 row stays refused after the peer moved to 3");
        ResumeHello(ResumePeer, 2u);
        Check(!advanced.LastAccepted, "protection: a greeting at the abandoned run-2 number does not reopen it");
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(!advanced.LastAccepted && ResumeCell(ResumeView(advanced, ResumePeer)) == "— / 19 / 0 / 2",
            "protection: the abandoned run-2 row never displaces run 3: " + ResumeCell(ResumeView(advanced, ResumePeer)));
        ResumeClearWire();

        // (f) Same GUID and host in a new run again (4) with the peer still at 2 and no fresh observe of a
        // new run: number 2 is not blacklisted by the first re-entry, and is refused again without rebind.
        ResumeSquad twice = ResumeRun2();
        twice.Reenter(ResumeSession);
        _resumeNow = 65f;
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(twice.LastAccepted, "protection: first re-entry takes the peer's run-2 row");
        twice.Reenter(null, observe: false);
        twice.Exchange.ObserveExpedition("resume-new-expedition");
        _resumeNow = 66f;
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 25u, 22u, 0u, 3u);
        Check(!twice.LastAccepted, "protection: in a different expedition the run-3 number 2 stays refused");
        ResumeClearWire();

        // (g) Impersonation: a rebound non-host peer still cannot state another seat, nor send a kind-7 self
        // report naming another seat.
        ResumeSquad spoof = ResumeInSameExpedition();
        _resumeNow = 67f;
        ResumeSnapshot(ResumePeer, 2u, ResumeOther, 19u, 17u, 0u, 2u);
        Check(!spoof.LastAccepted, "protection: a rebound peer cannot state another player's row");
        ResumeEvidenceSend(ResumePeer, 2u, ResumeEvidence(ResumeOther, 2u, 3u, 1u, 19u, 17u, 2u, 7, SupplyEvidence.FlagSelf));
        Check(!spoof.LastAccepted, "protection: a kind-7 self report naming another owner is refused");
        ResumeClearWire();

        // (h) Self packets and the solo path are unchanged.
        ResumeSquad self = ResumeSquad.Of(ResumeLocal, ResumeHost, ResumeHost, ResumePeer, ResumeOther);
        self.Exchange.ResetForExpedition();
        _resumeNow = 68f;
        ResumeHello(ResumeLocal, 2u);
        Check(!self.LastAccepted, "protection: this machine's own echoed hello is refused");
        ResumeSnapshot(ResumeLocal, 2u, ResumeLocal, 4u, 2u, 1u, 1u);
        Check(!self.LastAccepted, "protection: this machine's own echoed row is refused");
        ResumeEvidenceSend(ResumeLocal, 2u, ResumeEvidence(ResumeLocal, 2u, 2u, 1u, 2u, 1u, 1u, 7, SupplyEvidence.FlagSelf));
        Check(!self.LastAccepted, "protection: this machine's own echoed kind-7 report is refused");
        ResumeClearWire();

        _resumeNow = 69f;
        var solo = new ResumeSquad { Local = ResumeLocal, Master = ResumeLocal, Peers = Array.Empty<ulong>() };
        solo.Exchange.Configure(ResumeLocal, 1, 2, 3, 0);
        var soloRow = new CombatPlayer(ResumeLocal) { Name = "solo" };
        soloRow.Impact.SelfSupplyUses = 3; soloRow.Impact.SelfAmmoUses = 2; soloRow.Impact.SelfToolUses = 1;
        soloRow.Impact.SelfSupplyKindsKnown = true;
        solo.Measured.Add(soloRow);
        solo.Seat();
        List<CombatPlayer> soloRows = solo.Exchange.Project(solo.Measured, ResumeLocal, true);
        Check(soloRows.Count == 1 && soloRows[0].Impact.SelfSupplyUses == 3 && soloRows[0].Impact.SelfAmmoUses == 2
              && !soloRows[0].Impact.HasSupplyView,
            "solo: one measured row projects unchanged and writes no supply view without kind-7 wiring");
        ResumeClearWire();
    }

    private static CombatPlayer ResumeFind(IReadOnlyList<CombatPlayer> rows, ulong lookup)
    {
        for (int index = 0; index < rows.Count; index++)
            if (rows[index] != null && rows[index].Lookup == lookup) return rows[index];
        return null;
    }

    // Different-GUID, same-number restart of a peer: prior run local2 / host3 / P2 / Q2 with P's own row
    // and split accepted; host leaves (Prune); local enters another expedition at run 3; host returns as
    // the same player at its own new run 2, Q advances to 3, P restarts and still reports 2.
    private static ResumeSquad ResumeFieldRun2(uint peerTotal, uint peerAmmo, uint peerTool, uint peerMedical)
    {
        _resumeNow = 1f;
        var squad = ResumeSquad.Of(ResumeLocal, ResumeHost, ResumeHost, ResumePeer, ResumeOther);
        squad.Exchange.ResetForExpedition();              // local run 2
        squad.Seat();
        squad.Exchange.ObserveExpedition(ResumeSession);
        ResumeHello(ResumeHost, 3u);
        ResumeSnapshot(ResumeHost, 3u, ResumePeer, peerTotal, peerAmmo, 0u, 0u, false);
        ResumeHello(ResumePeer, 2u);
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, peerTotal, peerAmmo, peerTool, peerMedical);
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, peerTotal, peerAmmo, peerTool, peerMedical);
        Check(squad.LastKind == "supply kinds" && squad.LastAccepted, "field setup: P's run-2 split is taken");
        Check(ResumeCell(ResumeView(squad, ResumePeer)) == "— / " + peerAmmo + " / " + peerTool + " / " + peerMedical,
            "field setup: P's run-2 cell renders its split: " + ResumeCell(ResumeView(squad, ResumePeer)));
        return squad;
    }

    private static void ResumeScenario_DifferentGuidSameNumber()
    {
        ResumeSquad squad = ResumeFieldRun2(17u, 15u, 0u, 2u);
        _resumeNow = 10f;
        squad.Peers = new[] { ResumePeer, ResumeOther };
        squad.Master = 0UL;                               // host left: Prune forgets its ledger
        squad.Seat();
        squad.Exchange.ResetPeers();
        squad.Exchange.ResetForExpedition();
        squad.Master = ResumeHost;
        squad.Peers = new[] { ResumeHost, ResumePeer, ResumeOther };
        squad.Seat();
        squad.Exchange.ObserveExpedition("resume-other-expedition-legacy");
        SquadNet.Drain();
        Check(squad.Exchange.Generation == 3u, "legacy: local enters another expedition at run 3");
        _resumeNow = 11f;
        ResumeHello(ResumeHost, 2u);                        // same player, new counter 2
        ResumeSnapshot(ResumeHost, 2u, ResumePeer, 19u, 17u, 0u, 0u, false);   // current host accepted P
        ResumeHello(ResumeOther, 3u);
        ResumeSnapshot(ResumeOther, 3u, ResumeOther, 5u, 4u, 1u, 0u);
        ResumeHello(ResumePeer, 2u);                       // P restarted, same number 2
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "snapshot" && squad.LastAccepted,
            "legacy: P's own current-run row is taken after host row, hello and independent progress");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(squad.LastKind == "supply kinds" && squad.LastAccepted, "legacy: P's complete split is taken");
        ResumeEvidenceSend(ResumeHost, 2u, ResumeEvidence(ResumeOther, 2u, 3u, 1u, 5u, 4u, 0u, 7, SupplyEvidence.FlagHostAggregate));
        Check(squad.LastAccepted, "legacy: another seat's kind7 activates the supply view without P sending kind7");
        ImpactCounters view = ResumeView(squad, ResumePeer);
        Check(view != null && view.HasSupplyView && view.SupplyKnownMask == 3 && view.ViewAmmoUses == 17
              && view.ViewToolUses == 0 && view.ViewMedicalUses == 2,
            "legacy: P shows 17/0/2 from the recovered legacy split: " + ResumeCell(view));
        Check(ResumeCell(view) == "— / 17 / 0 / 2", "legacy: SupplyCellView prints — / 17 / 0 / 2: " + ResumeCell(view));
        Check(ResumeBoardCell(view) == "— / 17 / 0 / 2", "legacy: board cell prints — / 17 / 0 / 2: " + ResumeBoardCell(view));
        Check(ResumeSettledCell(squad, ResumePeer, 3u) == "— / 17 / 0 / 2",
            "legacy: settlement row prints — / 17 / 0 / 2: " + ResumeSettledCell(squad, ResumePeer, 3u));
        // An old replayed packet with the same 19/17 pair but reversed tool/medical cannot alter the new run.
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 2u, 0u);
        Check(!squad.LastAccepted, "legacy: a conflicting old split with reversed tool/medical is refused");
        ImpactCounters after = ResumeView(squad, ResumePeer);
        Check(ResumeCell(after) == "— / 17 / 0 / 2", "legacy: the old reversed packet cannot change the new run: " + ResumeCell(after));
        ResumeClearWire();

        // Same pair as the old run with no progress at all: host row + hello + same total is not enough.
        ResumeSquad same = ResumeFieldRun2(19u, 17u, 0u, 2u);
        _resumeNow = 12f;
        same.Peers = new[] { ResumePeer, ResumeOther };
        same.Master = 0UL;
        same.Seat();
        same.Exchange.ResetPeers();
        same.Exchange.ResetForExpedition();
        same.Master = ResumeHost;
        same.Peers = new[] { ResumeHost, ResumePeer, ResumeOther };
        same.Seat();
        same.Exchange.ObserveExpedition("resume-other-expedition-same");
        SquadNet.Drain();
        ResumeHello(ResumeHost, 2u);
        ResumeSnapshot(ResumeHost, 2u, ResumePeer, 19u, 17u, 0u, 0u, false);
        ResumeHello(ResumePeer, 2u);
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 2u, 0u);
        Check(!same.LastAccepted, "legacy: an old reversed split on the same pair is refused without progress");
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(!same.LastAccepted, "legacy: one hello and the same total alone never reopen the old number");
        ResumeEvidenceSend(ResumeHost, 2u, ResumeEvidence(ResumeOther, 2u, 3u, 1u, 1u, 1u, 0u, 7, SupplyEvidence.FlagHostAggregate));
        ImpactCounters unknown = ResumeView(same, ResumePeer);
        Check(ResumeCell(unknown) == "— / 17 / ? / ?",
            "legacy: insufficient evidence keeps P's kinds unknown: " + ResumeCell(unknown));
        ResumeClearWire();
    }

    private static void ResumeScenario_RosterFramesIncomplete()
    {
        // Same GUID re-entry interrupted by an empty / placeholder roster frame before the real roster.
        ResumeSquad empty = ResumeRun2();
        _resumeNow = 70f;
        empty.Seat();
        empty.Exchange.ResetPeers();
        empty.Exchange.ResetForExpedition();
        empty.Exchange.SetRoster(Array.Empty<SquadPeer>(), false);   // unreadable frame -> placeholder master
        empty.Exchange.ObserveExpedition(ResumeSession);
        empty.Seat();
        empty.Exchange.ObserveExpedition(ResumeSession);
        SquadNet.Drain();
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(empty.LastKind == "snapshot" && empty.LastAccepted,
            "roster frames: an empty placeholder frame does not consume the same-GUID recovery");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(empty.LastAccepted && ResumeCell(ResumeView(empty, ResumePeer)) == "— / 17 / 0 / 2",
            "roster frames: the split still lands after the empty frame: " + ResumeCell(ResumeView(empty, ResumePeer)));
        ResumeClearWire();

        // First roster frame holds only the host; P is filled in on the next frame.
        ResumeSquad hostOnly = ResumeRun2();
        _resumeNow = 71f;
        hostOnly.Seat();
        hostOnly.Exchange.ResetPeers();
        hostOnly.Exchange.ResetForExpedition();
        hostOnly.Peers = new[] { ResumeHost };
        hostOnly.Seat();
        hostOnly.Exchange.ObserveExpedition(ResumeSession);
        SquadNet.Drain();
        hostOnly.Peers = new[] { ResumeHost, ResumePeer, ResumeOther };
        hostOnly.Seat();
        hostOnly.Exchange.ObserveExpedition(ResumeSession);
        SquadNet.Drain();
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(hostOnly.LastKind == "snapshot" && hostOnly.LastAccepted,
            "roster frames: a host-only first frame still rebinds the peer the next frame adds");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        Check(hostOnly.LastAccepted && ResumeCell(ResumeView(hostOnly, ResumePeer)) == "— / 17 / 0 / 2",
            "roster frames: host-only first frame still renders P's split: " + ResumeCell(ResumeView(hostOnly, ResumePeer)));
        ResumeClearWire();
    }

    private static void RunSupplyResumeScenarios()
    {
        ResumeScenario_ReentryHostFirst();
        ResumeScenario_ReentryOwnerFirst();
        ResumeScenario_ReentryIndependentCounters();
        ResumeScenario_ReentrySplitBeforeRow();
        ResumeScenario_LocalOwnRowRefusal();
        ResumeScenario_ProtectionsHold();
        ResumeScenario_DifferentGuidSameNumber();
        ResumeScenario_RosterFramesIncomplete();
        Console.WriteLine("SUPPLY-RESUME: same-expedition re-entry rebinds the host and the other human seats still on the roster (same GUID, same host, client, next generation), host-first and owner-first keep 17/0/2, while another GUID, a host change, a generation gap, a departed seat and an old-generation greeting stay refused. Empty or host-only roster frames do not consume the same-GUID recovery; a different-GUID same-number restart recovers P's display-only split only with the current host's accepted row, a qualified same-gen hello and independent progress.");
    }
}
