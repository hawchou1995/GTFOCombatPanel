using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

// Supplementary RED probes (cp-supply-sequence): same-number restart of P in a different-GUID expedition.
// They reuse the existing ResumeSquad/ResumeFieldRun2/ResumeRow wire helpers and the scenario shape of
// ResumeScenario_DifferentGuidSameNumber, and only observe through the real SquadNet -> SquadExchange ->
// Project / SupplyCellView / board / settlement path. Nothing here changes production code.
internal static partial class Program
{
    private static int _cpseqAssertions;
    private static int _cpseqFailures;

    private static void SeqCheck(bool condition, string description)
    {
        _cpseqAssertions++;
        if (!condition) _cpseqFailures++;
        Console.WriteLine((condition ? "CPSEQ-OK: " : "CPSEQ-FAIL: ") + description);
    }

    private static void SeqLog(string text) => Console.WriteLine("CPSEQ-LOG: " + text);

    // A v8 row carrying the given supply pair/split and the given combat figures (accuracy + kills + damage).
    private static SyncSnapshot SeqRow(ulong owner, uint total, uint ammo, uint tool, uint medical,
        uint shots, uint hits, uint weak, uint kills, float damage)
    {
        var row = new CombatPlayer(owner) { Name = "seat", StatisticsAvailable = true };
        row.Impact.SelfSupplyUses = total;
        row.Impact.SelfAmmoUses = ammo;
        row.Impact.SelfToolUses = tool;
        row.Impact.SelfMedicalUses = medical;
        row.Impact.SelfSupplyKindsKnown = true;
        row.Impact.MinorKills = kills;
        row.Total.AddAccuracy(shots, hits, weak);
        row.Total.AddEnemyDamage(damage);
        return SyncProtocol.Capture(row, 1, 2, 3, 0, total, true, false);
    }

    private static void SeqSnapshot(ulong sender, uint generation, in SyncSnapshot row)
        => ResumeDeliver(SquadPackets.Snapshot(row, generation, SyncProtocol.Version), sender);

    private static CombatPlayer SeqFindPlayer(ResumeSquad squad, ulong owner)
        => ResumeFind(squad.Exchange.Project(squad.Measured, squad.Local, false), owner);

    private static string SeqPlayerFigures(CombatPlayer player)
    {
        if (player == null) return "<no row>";
        return "shots=" + player.Total.ShotsFired + " hits=" + player.Total.Hits + " weak=" + player.Total.WeakspotHits
            + " accuracy=" + CombatStatsFormatter.AccuracyText(player.Total) + " kills=" + player.Impact.MinorKills
            + " damage=" + player.Total.EnemyDamage.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
            + " supply=" + ResumeCell(player.Impact);
    }

    // Leave the run-2 field setup: host left (Prune forgets its ledger), local enters another expedition at
    // run 3, host returns as the same player at a fresh counter, Q advanced to 3; P still to greet at 2.
    private static void SeqEnterOtherExpedition(ResumeSquad squad, string guid, uint hostRun)
    {
        squad.Peers = new[] { ResumePeer, ResumeOther };
        squad.Master = 0UL;
        squad.Seat();
        squad.Exchange.ResetPeers();
        squad.Exchange.ResetForExpedition();
        squad.Master = ResumeHost;
        squad.Peers = new[] { ResumeHost, ResumePeer, ResumeOther };
        squad.Seat();
        squad.Exchange.ObserveExpedition(guid);
        SquadNet.Drain();
        ResumeHello(ResumeHost, hostRun);
    }

    // ---------------------------------------------------------------- 1: held host 1/1 relay vs owner 19/17 split
    private static void SeqScenario_HeldRelayBlocksOwnerSplit(uint hostRun)
    {
        string tag = "cpseq1 hostRun=" + hostRun + " P=2: ";
        ResumeSquad squad = ResumeFieldRun2(19u, 17u, 0u, 2u);     // previous run holds P at 19/17/0/2
        _resumeNow = 20f;
        SeqEnterOtherExpedition(squad, "cpseq-other-expedition-1", hostRun);
        SeqCheck(squad.Exchange.Generation == 3u, tag + "local enters another expedition at run 3");

        // This run: the host accepted P at total=1 ammo=1 and relayed that 1/1/0/0 row and split.
        SeqSnapshot(ResumeHost, hostRun, ResumeRow(ResumePeer, 1u, 1u, 0u, 0u, false));
        SeqCheck(squad.LastKind == "snapshot" && squad.LastAccepted,
            tag + "host's current-run 1/1 row for P accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeKindsSend(ResumeHost, hostRun, ResumePeer, 1u, 1u, 0u, 0u);
        SeqCheck(squad.LastKind == "supply kinds" && squad.LastAccepted,
            tag + "host's relayed 1/1/0/0 split accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeEvidenceSend(ResumeHost, hostRun, ResumeEvidence(ResumeOther, hostRun, 3u, 1u, 5u, 4u, 0u, 7, SupplyEvidence.FlagHostAggregate));
        SeqCheck(squad.LastAccepted, tag + "another seat's kind7 activates the supply view");
        SeqLog(tag + "after host 1/1 relay + kind7: " + SeqPlayerFigures(SeqFindPlayer(squad, ResumePeer)));

        // Progress: host and P's own row reach 19/17; P's own complete split 17/0/2 arrives.
        _resumeNow = 21f;
        SeqSnapshot(ResumeHost, hostRun, ResumeRow(ResumePeer, 19u, 17u, 0u, 0u, false));
        SeqCheck(squad.LastKind == "snapshot" && squad.LastAccepted,
            tag + "host's 19/17 row for P accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        SeqLog(tag + "after host 19/17 row: " + SeqPlayerFigures(SeqFindPlayer(squad, ResumePeer)));
        ResumeHello(ResumePeer, 2u);
        SeqSnapshot(ResumePeer, 2u, ResumeRow(ResumePeer, 19u, 17u, 0u, 2u));
        SeqCheck(squad.LastKind == "snapshot" && squad.LastAccepted,
            tag + "P's own 19/17 row accepted on same-number restart (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        SeqCheck(squad.LastKind == "supply kinds" && squad.LastAccepted,
            tag + "P's own complete split 17/0/2 accepted after the host's earlier 1/1 relay"
            + " (held 1/1 relay must not block the owner's progressed split) (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ImpactCounters view = ResumeView(squad, ResumePeer);
        SeqLog(tag + "after P 19/17/0/2 split attempt: " + SeqPlayerFigures(SeqFindPlayer(squad, ResumePeer)));
        SeqCheck(view != null && view.HasSupplyView && view.SupplyKnownMask == 3 && view.ViewAmmoUses == 17
            && view.ViewToolUses == 0 && view.ViewMedicalUses == 2 && ResumeCell(view) == "— / 17 / 0 / 2",
            tag + "supply view shows — / 17 / 0 / 2: " + ResumeCell(view));
        SeqCheck(ResumeBoardCell(view) == "— / 17 / 0 / 2",
            tag + "board cell shows — / 17 / 0 / 2: " + (view == null ? "<no view>" : ResumeBoardCell(view)));
        SeqCheck(ResumeSettledCell(squad, ResumePeer, 3u) == "— / 17 / 0 / 2",
            tag + "settlement cell shows — / 17 / 0 / 2: " + ResumeSettledCell(squad, ResumePeer, 3u));

        // The next progress 21/19 must update the same row and split again.
        _resumeNow = 22f;
        SeqSnapshot(ResumeHost, hostRun, ResumeRow(ResumePeer, 21u, 19u, 0u, 0u, false));
        SeqSnapshot(ResumePeer, 2u, ResumeRow(ResumePeer, 21u, 19u, 0u, 2u));
        SeqCheck(squad.LastKind == "snapshot" && squad.LastAccepted,
            tag + "P's own 21/19 row accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 21u, 19u, 0u, 2u);
        SeqCheck(squad.LastKind == "supply kinds" && squad.LastAccepted,
            tag + "P's own complete split 19/0/2 at 21/19 accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ImpactCounters later = ResumeView(squad, ResumePeer);
        SeqLog(tag + "after P 21/19/0/2 split attempt: " + SeqPlayerFigures(SeqFindPlayer(squad, ResumePeer)));
        SeqCheck(later != null && later.SupplyKnownMask == 3 && later.ViewAmmoUses == 19 && later.ViewToolUses == 0
            && later.ViewMedicalUses == 2 && ResumeCell(later) == "— / 19 / 0 / 2",
            tag + "supply view updates to — / 19 / 0 / 2: " + ResumeCell(later));
        // A repeated split at the progressed pair is idempotent, and a late row of the old pair cannot walk
        // the row or the split back to the previous pair.
        _resumeNow = 23f;
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 21u, 19u, 0u, 2u);
        SeqCheck(squad.LastKind == "supply kinds" && squad.LastAccepted
            && ResumeCell(ResumeView(squad, ResumePeer)) == "— / 19 / 0 / 2",
            tag + "a repeated 21/19/0/2 split is idempotent: " + ResumeCell(ResumeView(squad, ResumePeer)));
        SeqSnapshot(ResumePeer, 2u, ResumeRow(ResumePeer, 19u, 17u, 0u, 2u));
        SeqCheck(squad.LastKind == "snapshot" && !squad.LastAccepted
            && ResumeCell(ResumeView(squad, ResumePeer)) == "— / 19 / 0 / 2",
            tag + "a late old-pair row after 21/19 is refused and cannot walk the row back: "
            + (squad.LastKind + "/" + squad.LastAccepted) + " " + ResumeCell(ResumeView(squad, ResumePeer)));
        ResumeClearWire();
    }

    // ---------------------------------------------------------------- 2: whole-row Cache.Store of old same-number row
    private static void SeqScenario_OldRowPollutesCombatFields()
    {
        string tag = "cpseq2 hostRun=2 P=2: ";
        ResumeSquad squad = ResumeFieldRun2(19u, 17u, 0u, 2u);     // previous run: P 19/17/0/2
        _resumeNow = 30f;
        // Previous run's P row, same 19/17 pair, but its own older combat figures on record.
        SeqSnapshot(ResumePeer, 2u, SeqRow(ResumePeer, 19u, 17u, 0u, 2u, 200u, 100u, 60u, 5u, 900f));
        SeqLog(tag + "previous-run P row: " + SeqPlayerFigures(SeqFindPlayer(squad, ResumePeer)));
        SeqEnterOtherExpedition(squad, "cpseq-other-expedition-2", 2u);
        SeqCheck(squad.Exchange.Generation == 3u, tag + "local enters another expedition at run 3");

        // This run: host accepted P at 1/1 first, then both rows progress to 19/17.
        SeqSnapshot(ResumeHost, 2u, ResumeRow(ResumePeer, 1u, 1u, 0u, 0u, false));
        SeqSnapshot(ResumeHost, 2u, ResumeRow(ResumePeer, 19u, 17u, 0u, 0u, false));
        SeqCheck(squad.LastKind == "snapshot" && squad.LastAccepted,
            tag + "host's progressed 19/17 row for P accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeHello(ResumePeer, 2u);
        // P's own current-run row: same 19/17 pair, new combat figures (95% accuracy, 3 kills, 300 damage).
        SeqSnapshot(ResumePeer, 2u, SeqRow(ResumePeer, 19u, 17u, 0u, 2u, 40u, 38u, 20u, 3u, 300f));
        SeqCheck(squad.LastKind == "snapshot" && squad.LastAccepted,
            tag + "P's current-run row at 19/17 accepted on same-number restart (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        SeqCheck(squad.LastKind == "supply kinds" && squad.LastAccepted,
            tag + "P's current-run split 17/0/2 accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        CombatPlayer before = SeqFindPlayer(squad, ResumePeer);
        SeqLog(tag + "new run confirmed: " + SeqPlayerFigures(before));
        // The peer's own row did not pass the handshake: it may pair its supply split with the current
        // host-confirmed row, but it cannot decide any combat figure. The host-confirmed row carries none.
        SeqCheck(before != null && before.Total.ShotsFired == 0 && before.Total.Hits == 0
            && before.Total.WeakspotHits == 0 && before.Impact.MinorKills == 0
            && Math.Abs(before.Total.EnemyDamage) < 0.01,
            tag + "unhandshaken same-number row supplies no combat figures; host-confirmed record stands: " + SeqPlayerFigures(before));
        SeqCheck(ResumeCell(before == null ? null : before.Impact) == "— / 17 / 0 / 2",
            tag + "host-confirmed pair still pairs the owner split: " + ResumeCell(before == null ? null : before.Impact));

        // A late row from the previous run at the same number 2: same 19/17 pair, old combat figures.
        // It is indistinguishable from a repeat at the cache boundary, so it may be repeated as supply
        // evidence; what it can never do is change any displayed combat figure.
        _resumeNow = 31f;
        SeqSnapshot(ResumePeer, 2u, SeqRow(ResumePeer, 19u, 17u, 0u, 2u, 200u, 100u, 60u, 5u, 900f));
        CombatPlayer after = SeqFindPlayer(squad, ResumePeer);
        SeqLog(tag + "after late old row: " + SeqPlayerFigures(after));
        SeqCheck(after != null && before != null && after.Total.ShotsFired == before.Total.ShotsFired
            && after.Total.Hits == before.Total.Hits && after.Total.WeakspotHits == before.Total.WeakspotHits
            && after.Impact.MinorKills == before.Impact.MinorKills
            && Math.Abs(after.Total.EnemyDamage - before.Total.EnemyDamage) < 0.01,
            tag + "late old same-number row changes no combat figure: " + SeqPlayerFigures(after));
        SeqCheck(after != null && after.Total.ShotsFired == 0 && after.Total.Hits == 0
            && after.Impact.MinorKills == 0 && Math.Abs(after.Total.EnemyDamage) < 0.01,
            tag + "accuracy/kills/damage remain the confirmed host record after the late old row: " + SeqPlayerFigures(after));
        SeqCheck(ResumeCell(after == null ? null : after.Impact) == "— / 17 / 0 / 2",
            tag + "supply cell stays — / 17 / 0 / 2: " + ResumeCell(after == null ? null : after.Impact));
        ResumeClearWire();
    }

    // Run-2 field setup with P's own row and split accepted; a medical zero is legal here (only the
    // display of a remote zero is unconfirmed, which ResumeFieldRun2's cell assertion would trip on).
    private static ResumeSquad SeqPriorRun(uint peerTotal, uint peerAmmo, uint peerTool, uint peerMedical)
    {
        _resumeNow = 1f;
        var squad = ResumeSquad.Of(ResumeLocal, ResumeHost, ResumeHost, ResumePeer, ResumeOther);
        squad.Exchange.ResetForExpedition();
        squad.Seat();
        squad.Exchange.ObserveExpedition(ResumeSession);
        ResumeHello(ResumeHost, 3u);
        ResumeSnapshot(ResumeHost, 3u, ResumePeer, peerTotal, peerAmmo, 0u, 0u, false);
        ResumeHello(ResumePeer, 2u);
        ResumeSnapshot(ResumePeer, 2u, ResumePeer, peerTotal, peerAmmo, peerTool, peerMedical);
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, peerTotal, peerAmmo, peerTool, peerMedical);
        SeqCheck(squad.LastKind == "supply kinds" && squad.LastAccepted,
            "cpseq3 prior run: P's " + peerTotal + "/" + peerAmmo + "/" + peerTool + "/" + peerMedical + " split accepted");
        return squad;
    }

    // ---------------------------------------------------------------- 3: previous run's same pair, old split late
    private static void SeqScenario_LateOldSplitNotPreferred()
    {
        string tag = "cpseq3 hostRun=2 P=2: ";
        ResumeSquad squad = SeqPriorRun(19u, 17u, 2u, 0u);        // previous run: P 19/17 tool2 medical0
        _resumeNow = 40f;
        SeqEnterOtherExpedition(squad, "cpseq-other-expedition-3", 2u);
        SeqCheck(squad.Exchange.Generation == 3u, tag + "local enters another expedition at run 3");

        // This run starts at 1/1 with a host relayed split, and another seat activates the view.
        SeqSnapshot(ResumeHost, 2u, ResumeRow(ResumePeer, 1u, 1u, 0u, 0u, false));
        ResumeKindsSend(ResumeHost, 2u, ResumePeer, 1u, 1u, 0u, 0u);
        SeqCheck(squad.LastKind == "supply kinds" && squad.LastAccepted,
            tag + "host's current-run 1/1/0/0 split accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeEvidenceSend(ResumeHost, 2u, ResumeEvidence(ResumeOther, 2u, 3u, 1u, 5u, 4u, 0u, 7, SupplyEvidence.FlagHostAggregate));
        SeqCheck(squad.LastAccepted, tag + "another seat's kind7 activates the supply view");

        // Progress to 19/17: P's own complete split is 17 ammo / 0 tool / 2 medical.
        _resumeNow = 41f;
        SeqSnapshot(ResumeHost, 2u, ResumeRow(ResumePeer, 19u, 17u, 0u, 0u, false));
        ResumeHello(ResumePeer, 2u);
        SeqSnapshot(ResumePeer, 2u, ResumeRow(ResumePeer, 19u, 17u, 0u, 2u));
        SeqCheck(squad.LastKind == "snapshot" && squad.LastAccepted,
            tag + "P's own 19/17 row accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        // The previous run left a real split 19/17/2/0 on the same pair. A fresh opposite candidate cannot
        // be proven to belong to this run, so it is kept unknown rather than guessed.
        SeqCheck(squad.LastKind == "supply kinds" && !squad.LastAccepted,
            tag + "unprovable opposite split 19/17/0/2 is refused and kept unknown ("
            + squad.LastKind + "/" + squad.LastAccepted + ")");
        ImpactCounters view = ResumeView(squad, ResumePeer);
        SeqLog(tag + "after P 19/17/0/2 split attempt: " + SeqPlayerFigures(SeqFindPlayer(squad, ResumePeer)));
        SeqCheck(view != null && view.SupplyKnownMask == 0 && ResumeCell(view) == "— / 17 / ? / ?",
            tag + "supply view stays unknown rather than guessing a split: " + ResumeCell(view));

        // The previous run's split 19/17/2/0 arrives late: it must never restore the old value either.
        _resumeNow = 42f;
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 2u, 0u);
        SeqCheck(squad.LastKind == "supply kinds" && !squad.LastAccepted,
            tag + "late previous-run opposite split 19/17/2/0 is refused, not restored ("
            + squad.LastKind + "/" + squad.LastAccepted + ")");
        ImpactCounters after = ResumeView(squad, ResumePeer);
        SeqLog(tag + "after late old split 19/17/2/0: " + SeqPlayerFigures(SeqFindPlayer(squad, ResumePeer)));
        SeqCheck(ResumeCell(after) == "— / 17 / ? / ?",
            tag + "supply view stays unknown after the late previous-run split, never restored by old value: " + ResumeCell(after));
        ResumeClearWire();
    }

    // ---------------------------------------------------------------- 4: a single historical split has no authority
    private static void SeqScenario_SingleSplitHasNoAuthority()
    {
        string tag = "cpseq4 hostRun=2 P=2: ";
        ResumeSquad squad = SeqPriorRun(19u, 17u, 0u, 2u);
        _resumeNow = 50f;
        SeqEnterOtherExpedition(squad, "cpseq-other-expedition-4", 2u);
        SeqSnapshot(ResumeHost, 2u, ResumeRow(ResumePeer, 1u, 1u, 0u, 0u, false));
        ResumeEvidenceSend(ResumeHost, 2u, ResumeEvidence(ResumeOther, 2u, 3u, 1u, 5u, 4u, 0u, 7, SupplyEvidence.FlagHostAggregate));
        _resumeNow = 51f;
        SeqSnapshot(ResumeHost, 2u, ResumeRow(ResumePeer, 19u, 17u, 0u, 0u, false));
        ResumeHello(ResumePeer, 2u);
        // No accepted same-run row from P itself: one historical split must not obtain current authority.
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, 19u, 17u, 0u, 2u);
        SeqCheck(squad.LastKind == "supply kinds" && !squad.LastAccepted,
            tag + "a single historical split with no current-run peer row has no authority ("
            + squad.LastKind + "/" + squad.LastAccepted + ")");
        SeqCheck(ResumeCell(ResumeView(squad, ResumePeer)) == "— / 17 / ? / ?",
            tag + "supply view keeps the split unknown: " + ResumeCell(ResumeView(squad, ResumePeer)));
        ResumeClearWire();
    }

    private static void RunSupplySequenceScenarios()
    {
        SeqScenario_HeldRelayBlocksOwnerSplit(2u);     // host and P on the same counter 2
        SeqScenario_HeldRelayBlocksOwnerSplit(4u);     // host at 4, P at 2: different counters
        SeqScenario_OldRowPollutesCombatFields();
        SeqScenario_LateOldSplitNotPreferred();
        SeqScenario_SingleSplitHasNoAuthority();
        Console.WriteLine("CPSEQ-SUMMARY: assertions=" + _cpseqAssertions + " failures=" + _cpseqFailures);
        if (_cpseqFailures > 0)
            throw new InvalidOperationException("FAIL: cp-supply-sequence supplementary RED probes failed: " + _cpseqFailures + " of " + _cpseqAssertions);
    }
}
