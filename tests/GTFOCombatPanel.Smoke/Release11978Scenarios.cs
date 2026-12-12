using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

// 1.19.78: the activation count nobody but the host could form.
//
// A Bio Tracker activation is readable only on the machine that holds the scanner (`Gear.EnemyScanner.m_recharging`), and
// the grouping of one player's marks into rounds is formed only where that player's native tag confirmations arrive -
// the host. Before this release the figure therefore existed on exactly one screen. The recorded 2026-12-10 22:42 Toa
// session is that case end to end: the local seat was a client, the squad host was another machine, two teammates carried
// Bio Trackers, and both of their rows printed `扫描 — 次` beside 221/349 and 369/457 marks. The host had the grouping; it
// had no way to say it.
//
// This release adds two things and changes no existing meaning:
//
//   1. `SyncFlags2.ScanUsesMeasured` - a row states whether its scan count is a measurement read off the holder's own
//      cooldown. Only a row the holder's own machine wrote may carry it: `SquadExchange.OnSnapshot` clears the bit on
//      every row a host relays for somebody else, so a copy can never claim to be a measurement. With the bit, a counted
//      zero is a zero (`扫描 0 次`) and without it the same zero is an absence (`扫描 — 次`).
//   2. `KindScanRoundEstimate` - the host's grouping, in a packet of its own, so the client prints `~扫描 N 次` in the
//      slot it used to leave as a dash. It is marked as an estimate because it was formed on another machine, and it
//      yields to every measured figure.
//
// What must NOT change, and is asserted below:
//   * `ScanUses`, `ScanFirstMarks` and `ScanMarks` are untouched by the grouping, and nothing is derived from a mark total;
//   * a relayed row keeps its number but loses the claim of measurement;
//   * a grouping is taken only from this squad's host, only for a player on the roster, never for this machine's own row,
//     and never by a machine that is itself the host;
//   * F1 - two counters fence a grouping and neither is read from this machine's own: the envelope carries *the receiving
//     machine's* counter, echoed back by the sender exactly like a medical receipt's, and the body carries the *sender's*
//     own run (`ScanRoundEstimate.SenderRun`, in what was tail padding, so the body is still 16 bytes). The door requires
//     both strictly and adopts neither, so a grouping never establishes, advances or repairs any peer's counter
//     (`AcceptsFrom` is not asked on this path at all). The second half is what an envelope alone cannot do: when the host
//     begins a new run of its own this machine's counter does not move, so only the body keeps the previous host run's
//     late figure from standing in for the smaller one the new run has grouped;
//   * F2 - a grouping belongs to the authority that formed it and to the run it named, so a real change of host or a host
//     restart invalidates it, a seat that left takes its row with it, and the two cases that are not a change of authority
//     clear nothing: a roster read that came back empty, and the same host returning after one (`不二次清`). What the
//     panel reads is the display entry point, not the box's own count - a frame whose roster cannot name the host sends
//     the master through the placeholder, and the figure this machine accepted must still be readable through it;
//   * F3 - a measured figure and its provenance travel as one statement in both arrival orders, so a counted zero or a
//     smaller measured figure always wins over an older positive reported one, and the markers keep printing;
//   * a peer that does not know the kind consumes the packet and changes nothing;
//   * and with no grouping at all the row still prints exactly the dash it printed before this release.
internal static class Release11978Scenarios
{
    private const ulong Local = 0x60UL;        // the client that measures nothing for anybody else
    private const ulong Host = 0x61UL;         // the host that grouped the marks and runs this build
    private const ulong ScannerA = 0x62UL;     // a teammate carrying a Bio Tracker
    private const ulong ScannerB = 0x63UL;     // a second teammate carrying a Bio Tracker
    // (the vanilla host is the shape `ClientSquad` deliberately does not seat: a host that runs no mod sends nothing.)

    internal static void RunInto(Action<bool, string> check)
    {
        // ---- 1. the red: the recorded round, before any grouping arrives ----
        // The two scanner rows reached this client from the host (the two owners never answered its greetings), so their
        // marks are here and their activation count is not.
        ImpactEntry before = ScannerEntry("扫描员甲", uses: 0, usesKnown: false, firstMarks: 221, marks: 349);
        check(Cell(before) == "~扫描 — 次 / 首次 221 只 / 累计 349 只",
            "1.19.77 shape: a relayed scanner row prints its marks and leaves the activation count as the dash, exactly as the recorded Toa round did: " + Cell(before));

        // ---- 2. the green, over the production send -> wire -> receive path ----
        // The host is put into a *different* run from the client first, so the envelope of the packet can only read one
        // way: whatever counter it carries is the receiving machine's or the sending machine's, and the two now differ.
        ScanRoundEstimates.Reset();
        SquadExchange client = ClientSquad(Local, Host, ScannerA, ScannerB);
        MakeProven(client, Host, 1);
        SquadExchange host = HostSquad(Host, Local, ScannerA, ScannerB);
        host.ResetForExpedition();                       // the host is now in run 2, the client still in run 1
        host.OnHello(Local, client.Generation, 1f, out _);   // the client proved itself, so the host knows its run
        ScanRoundEstimates.Credit(true, false, false, ScannerA, 100.00);
        ScanRoundEstimates.Credit(true, false, false, ScannerA, 130.00);   // a second sweep: 2 rounds
        ScanRoundEstimates.Credit(true, false, false, ScannerB, 400.00);   // one round for the other scanner
        List<SquadSend> hostSends = host.Tick(10f, Rows(Host, Local, ScannerA, ScannerB));
        bool grouped = Find(hostSends, ScannerA, out SquadSend groupingA);
        check(host.Generation == 2u && client.Generation == 1u,
            "the two machines are deliberately in different runs before the packet is composed (host=" + host.Generation + ", client=" + client.Generation + ")");
        check(grouped && groupingA.Estimate.Owner == ScannerA && groupingA.Estimate.Rounds == 2,
            "F1: the host sends the grouping it formed for that player's confirmed marks, addressed to one peer");
        check(grouped && groupingA.Generation == 1u,
            "F1: the run in the envelope is the *receiving* machine's counter, never the sender's - the medical receipt's rule");
        // The packet itself, through the raw channel and the main-thread drain.
        DeliverGrouping(client, Grouping(client, ScannerA, 2), Host, 1);
        DeliverGrouping(client, Grouping(client, ScannerB, 1), Host, 1);
        check(client.ScanEstimateInbox.Count == 2, "two groupings from one host are held, one per described player");
        long toldA = Told(client, before.Counters, ScannerA);
        check(toldA == 2, "the client answers the grouping the host formed for that row: " + toldA);

        // What the settlement projection does with it: the figure fills the slot, marked as an estimate.
        ImpactEntry after = ScannerEntry("扫描员甲", uses: 0, usesKnown: false, firstMarks: 221, marks: 349);
        after.Input.ScanRoundsEstimated = toldA;
        after.Input.ScanRoundsEstimatedSecondHand = toldA > 0;
        check(Cell(after) == "~扫描 2 次 / 首次 221 只 / 累计 349 只",
            "and the cell prints the rounds in the slot it used to leave as a dash, marked as an estimate: " + Cell(after));

        // ---- 3. nothing derived from a mark total, nothing added to the counters ----
        check(after.Counters.ScanFirstMarks == 221 && after.Counters.ScanMarks == 349 && after.Counters.ScanUses == 0,
            "the grouping writes no counter: the first-mark figure, the cumulative figure and the activation count are exactly what they were");
        check(!after.Counters.ScanUsesKnown,
            "and it never makes an activation count measured - that bit belongs to the machine that read the cooldown");

        // A grouping is never a function of the marks: two rows with the same marks take different round counts, and a row
        // with no marks at all still takes the round count the host grouped for it.
        SquadExchange shape = ClientSquad(Local, Host, ScannerA);
        MakeProven(shape, Host, 1);
        DeliverGrouping(shape, Grouping(shape, ScannerA, 1), Host, 1);
        var noMarks = new ImpactCounters();
        check(Told(shape, noMarks, ScannerA) == 1,
            "a row with no marks at all still prints the rounds the host grouped - the figure is not recomputed from marks");

        // ---- 4. a measured figure always wins, a counted zero included ----
        var counted = new ImpactCounters { ScanUses = 0, ScanUsesKnown = true };
        check(Told(client, counted, ScannerA) == 0,
            "a row whose own machine read the cooldown keeps its own figure: a counted zero is never replaced by the host's grouping");
        var reported = new ImpactCounters { ScanUses = 2 };
        check(Told(client, reported, ScannerA) == 0,
            "and a positive count that player's machine reported wins over the grouping as well");
        ImpactEntry zero = ScannerEntry("Brav0", uses: 0, usesKnown: true, firstMarks: 2, marks: 4);
        check(Cell(zero) == "~扫描 0 次 / 首次 2 只 / 累计 4 只",
            "a counted zero prints as a zero, not as the dash: " + Cell(zero));
        check(Cell(ScannerEntry("Brav0", 0, true, 0, 0)) == "扫描 0 次 / 首次 0 只 / 累计 0 只",
            "and with no marks behind it the same counted zero prints without an estimate marker");

        // ---- 5. the measured bit travels, and a relay may not claim it ----
        CombatPlayer measuredRow = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        measuredRow.Impact.ScanUses = 4;
        measuredRow.Impact.ScanUsesKnown = true;
        measuredRow.Impact.ScanFirstMarks = 6;
        measuredRow.Impact.ScanMarks = 9;
        SyncSnapshot direct = SyncProtocol.Capture(measuredRow, 1, 2, 3, 4, 0, false);
        check(direct.Has2(SyncFlags2.ScanUsesMeasured), "a row this machine measured carries the measurement bit out");

        var rebuilt = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        SyncProtocol.Apply(rebuilt, direct, 1, 2, 3, 4);
        check(rebuilt.Impact.ScanUsesKnown && rebuilt.Impact.ScanUses == 4,
            "and a receiving machine restores both the count and the fact that it was measured");

        // The host relays that same row about ScannerA to a third machine. It arrives from the host, not from ScannerA.
        SquadExchange third = ClientSquad(0x65UL, Host, ScannerA);
        MakeProven(third, Host, 1);
        check(third.OnSnapshot(Host, 1, direct, 10f).Accepted,
            "the relayed row is accepted: it is a row about a player the roster holds, from the roster's host");
        CombatPlayer relayed = Find(third.Project(new List<CombatPlayer> { new CombatPlayer(ScannerA) { Name = "ScannerA" } }, 0x65UL, false), ScannerA);
        check(relayed != null && relayed.Impact.ScanUses == 4,
            "the relayed copy keeps the number that player's machine measured");
        check(relayed != null && !relayed.Impact.ScanUsesKnown,
            "but it may not claim to be a measurement: the bit is cleared for a row a host relays for somebody else");
        check(Cell(ScannerEntry("x", 4, false, 6, 9)) == "~扫描 4 次 / 首次 6 只 / 累计 9 只"
              || Cell(ScannerEntry("x", 4, false, 6, 9)) == "扫描 4 次 / 首次 6 只 / 累计 9 只",
            "and a reported count still prints its number, marker or not: " + Cell(ScannerEntry("x", 4, false, 6, 9)));

        // A direct row from the owner is the one shape that may restore the bit.
        SquadExchange ownerDirect = ClientSquad(0x66UL, Host, ScannerA);
        MakeProven(ownerDirect, ScannerA, 1);
        check(ownerDirect.OnSnapshot(ScannerA, 1, direct, 10f).Accepted,
            "a row about itself from the player's own machine is accepted");
        CombatPlayer own = Find(ownerDirect.Project(new List<CombatPlayer> { new CombatPlayer(ScannerA) { Name = "ScannerA" } }, 0x66UL, false), ScannerA);
        check(own != null && own.Impact.ScanUsesKnown && own.Impact.ScanUses == 4,
            "and that is the one route on which a scan count arrives measured");

        // ---- 6. identity: only the host, only for a roster member, never for this machine ----
        SquadExchange identity = ClientSquad(Local, Host, ScannerA, ScannerB);
        MakeProven(identity, Host, 1);
        MakeProven(identity, ScannerB, 1);
        uint identityRun = identity.Generation;
        check(!identity.OnScanRoundEstimate(ScannerB, identityRun, Grouping(identity, ScannerA, 5), 10f).Accepted,
            "a peer that is not the host may not group another player's marks");
        check(!identity.OnScanRoundEstimate(Host, identityRun, Grouping(identity, Local, 5), 10f).Accepted,
            "a grouping about this machine's own row is refused: this machine reads its own cooldown");
        check(!identity.OnScanRoundEstimate(Host, identityRun, Grouping(identity, 0x99UL, 5), 10f).Accepted,
            "a grouping about a player outside the roster is refused");
        check(!identity.OnScanRoundEstimate(Host, identityRun, Grouping(identity, ScannerA, 0), 10f).Accepted,
            "a grouping of zero rounds is refused: a round exists only because a mark was confirmed");
        check(!identity.OnScanRoundEstimate(Host, identityRun, Grouping(identity, ScannerA, ScanRoundEstimate.MaxRounds + 1), 10f).Accepted,
            "a grouping above the ceiling is refused rather than drawn");
        check(identity.ScanEstimateInbox.Count == 0, "none of those refusals touched the box");

        // A machine that is itself the host groups its own figures and takes nothing from a peer.
        SquadExchange asHost = HostSquad(Host, Local, ScannerA);
        MakeProven(asHost, ScannerA, 1);
        check(!asHost.OnScanRoundEstimate(Local, asHost.Generation, GroupingMinted(ScannerA, 4, 1), 10f).Accepted,
            "on the host no grouping is taken from a client: the host's own ledger is the figure");

        // ---- F1: the run fence is this machine's, and a grouping never moves anybody's counter ----
        // (a) a grouping may not be the packet that establishes a sender's run.
        SquadExchange unproven = ClientSquad(Local, Host, ScannerA);
        check(!unproven.OnScanRoundEstimate(Host, unproven.Generation, GroupingMinted(ScannerA, 3, 3), 10f).Accepted,
            "F1: a grouping from a peer whose own run counter this machine never heard is refused");
        check(unproven.GenerationOf(Host) == 0u,
            "F1: and it establishes nothing - the sender's counter is still unread after the refusal");
        // (b) a grouping may not advance or repair one either: hearing it leaves the counter exactly as it was.
        SquadExchange heard = ClientSquad(Local, Host, ScannerA);
        MakeProven(heard, Host, 5);
        check(heard.OnScanRoundEstimate(Host, heard.Generation, Grouping(heard, ScannerA, 3), 10f).Accepted,
            "F1: a grouping naming this machine's own current run is accepted once the sender's own counter is known");
        check(heard.GenerationOf(Host) == 5u,
            "F1: and the sender's counter is untouched by it - a grouping can neither advance nor repair one");
        // (c) the fence is strict equality on *this* machine's run: an older one is refused and changes nothing.
        check(!heard.OnScanRoundEstimate(Host, heard.Generation - 1u, Grouping(heard, ScannerB, 3), 10f).Accepted,
            "F1: a grouping naming any run but this machine's current one is refused, whichever run it claims");
        check(heard.ScanEstimateInbox.Rounds(ScannerB, Host) == 0, "F1: and the refused packet left the box alone");

        // A packet minted in the expedition that just ended: the receiver's own counter moved, so it names a dead run -
        // even though the sending host is the same machine and its own counter is unchanged.
        SquadExchange restarted = ClientSquad(Local, Host, ScannerA);
        MakeProven(restarted, Host, 2);
        uint oldRun = restarted.Generation;
        check(restarted.OnScanRoundEstimate(Host, oldRun, Grouping(restarted, ScannerA, 4), 10f).Accepted,
            "F1: a grouping naming the run this machine is in is accepted");
        restarted.ResetForExpedition();
        MakeProven(restarted, Host, 2);
        check(!restarted.OnScanRoundEstimate(Host, oldRun, Grouping(restarted, ScannerA, 9), 10f).Accepted,
            "F1: after a new expedition began, a grouping stamped with the run that just ended is refused");
        check(restarted.ScanEstimateInbox.Count == 0, "F1: and the new expedition emptied the box");

        // The same host, a new run of it: the grouping it sends is stamped with *this* machine's run, so it lands.
        check(restarted.OnScanRoundEstimate(Host, restarted.Generation, Grouping(restarted, ScannerA, 9), 10f).Accepted,
            "F1: once the same host groups marks in the new expedition, the packet naming this machine's run is taken");

        // ---- 7. duplicates and reordering inside one run of one host ----
        SquadExchange fence = ClientSquad(Local, Host, ScannerA);
        MakeProven(fence, Host, 1);
        uint fenceRun = fence.Generation;
        check(fence.OnScanRoundEstimate(Host, fenceRun, Grouping(fence, ScannerA, 3), 10f).Accepted,
            "a grouping from the host is accepted");
        check(!fence.OnScanRoundEstimate(Host, fenceRun, Grouping(fence, ScannerA, 3), 10f).Accepted,
            "the identical packet again adds nothing: the count is cumulative for the run");
        check(!fence.OnScanRoundEstimate(Host, fenceRun, Grouping(fence, ScannerA, 2), 10f).Accepted,
            "and an older, lower figure cannot walk it back");
        check(fence.ScanEstimateInbox.Rounds(ScannerA, Host) == 3, "the box still holds the highest figure it was told");
        check(fence.OnScanRoundEstimate(Host, fenceRun, Grouping(fence, ScannerA, 5), 10f).Accepted
              && fence.ScanEstimateInbox.Rounds(ScannerA, Host) == 5,
            "a later, larger figure replaces it rather than adding to it");

        // ---- F2: the grouping belongs to the authority that formed it ----
        // A seat that left takes its grouping with it.
        SquadExchange departed = ClientSquad(Local, Host, ScannerA, ScannerB);
        MakeProven(departed, Host, 1);
        DeliverGrouping(departed, Grouping(departed, ScannerA, 2), Host, departed.Generation);
        DeliverGrouping(departed, Grouping(departed, ScannerB, 4), Host, departed.Generation);
        check(departed.ScanEstimateInbox.Count == 2, "F2: two grouped rows are held before a seat departs");
        departed.SetRoster(new[]
        {
            new SquadPeer(Local, 0, true, false, false),
            new SquadPeer(Host, 1, false, false, true),
            new SquadPeer(ScannerB, 3, false, false, false),
        }, false);
        check(departed.ScanEstimateInbox.Rounds(ScannerA, Host) == 0,
            "F2: a seat that left takes its grouping with it - the next occupant cannot inherit it");
        check(departed.ScanEstimateInbox.Rounds(ScannerB, Host) == 4,
            "F2: and the rows of the seats that stayed are untouched");

        // A roster read that came back empty is not "everybody left", and the host that comes back after one is the same
        // authority - so the figure it really sent is not cleared twice by its own return.
        SquadExchange transient = ClientSquad(Local, Host, ScannerA);
        MakeProven(transient, Host, 1);
        DeliverGrouping(transient, Grouping(transient, ScannerA, 6), Host, transient.Generation);
        var probe = new ImpactCounters();
        check(transient.ReceivedScanRounds(probe, ScannerA) == 6,
            "F2: the panel reads the accepted figure before the roster is disturbed");
        transient.SetRoster(Array.Empty<SquadPeer>(), false);
        check(transient.ReceivedScanRounds(probe, ScannerA) == 6,
            "F2: an unreadable roster forgets nothing - the figure a peer really sent stays readable through the display entry point");
        transient.SetRoster(new[]
        {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(ScannerA, 2, false, false, false),
        }, false);
        check(transient.ReceivedScanRounds(probe, ScannerA) == 6,
            "F2: the same host returning after an unreadable frame is that same authority, so its figure is not cleared a second time");

        // A real change of hands does empty it: the grouping described what the previous host measured.
        SquadExchange migrated = ClientSquad(Local, Host, ScannerA);
        MakeProven(migrated, Host, 1);
        DeliverGrouping(migrated, Grouping(migrated, ScannerA, 6), Host, migrated.Generation);
        migrated.SetRoster(new[]
        {
            new SquadPeer(ScannerB, 0, false, false, true),   // ScannerB has taken the host's seat
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(Host, 2, false, false, false),
            new SquadPeer(ScannerA, 3, false, false, false),
        }, false);
        check(migrated.ScanEstimateInbox.Count == 0,
            "F2: a real change of host empties the box - that figure described what the previous authority measured");
        check(migrated.ReceivedScanRounds(probe, ScannerA) == 0,
            "F2: and nothing stands in for the new host's figure, through the display entry point as well");

        // Leaving the lobby empties it as well.
        SquadExchange cleared = ClientSquad(Local, Host, ScannerA);
        MakeProven(cleared, Host, 1);
        DeliverGrouping(cleared, Grouping(cleared, ScannerA, 2), Host, cleared.Generation);
        check(cleared.ScanEstimateInbox.Count == 1, "one grouped row is held before the session ends");
        cleared.ResetPeers();
        check(cleared.ScanEstimateInbox.Count == 0, "leaving the lobby forgets the groupings of the session that ended");

        // A host whose run counter this machine has never heard is sent nothing at all - there is no run to stamp.
        SquadExchange silent = HostSquad(Host, Local, ScannerA);
        ScanRoundEstimates.Reset();
        ScanRoundEstimates.Credit(true, false, false, ScannerA, 50.0);
        check(!Find(silent.Tick(10f, Rows(Host, Local, ScannerA)), ScannerA, out _),
            "F1: a host stamps the grouping with the receiver's run, so a peer whose counter it has not heard is sent no grouping");

        // ---- F3: the count's provenance and the mark evidence are two separate statements ----
        // The recorded shape, with the values this row really holds: the host relayed 9 activations and 221/349 marks for a
        // teammate whose own machine read its cooldown and counted 0 (or 2) activations and none of the confirmations. The
        // two descriptions therefore disagree about the numbers as well as about the provenance - which is exactly what an
        // assertion built from two copies of the same 12/30 could not see.
        SyncSnapshot hostRow = ScannerRow(9, known: false, firstMarks: 221, marks: 349);
        SyncSnapshot ownerZero = ScannerRow(0, known: true, firstMarks: 0, marks: 0);
        SyncSnapshot ownerTwo = ScannerRow(2, known: true, firstMarks: 12, marks: 30);
        check(!hostRow.Has2(SyncFlags2.ScanUsesMeasured) && ownerZero.Has2(SyncFlags2.ScanUsesMeasured)
              && hostRow.ScanFirstMarks != ownerZero.ScanFirstMarks,
            "F3: the two descriptions differ in provenance *and* in the marks they hold (221/349 against 0/0)");

        // The fold the cache performs (`SnapshotCache.Compose`), in both orders: the count comes from the measurement, the
        // marks keep what either side really observed.
        SyncSnapshot foldedA = SyncProtocol.Combine(hostRow, true, ownerZero, false);
        SyncSnapshot foldedB = SyncProtocol.Combine(ownerZero, true, hostRow, false);
        check(foldedA.ScanUses == 0 && foldedA.Has2(SyncFlags2.ScanUsesMeasured)
              && foldedB.ScanUses == 0 && foldedB.Has2(SyncFlags2.ScanUsesMeasured),
            "F3: whichever description arrives first, the measured zero is the count and it keeps its provenance: "
            + foldedA.ScanUses + "/" + foldedB.ScanUses);
        check(foldedA.ScanFirstMarks == 221 && foldedA.ScanMarks == 349
              && foldedB.ScanFirstMarks == 221 && foldedB.ScanMarks == 349,
            "F3: and the 221/349 the host counted are preserved instead of being erased by the 0/0 of the machine that"
            + " cannot see confirmations: " + foldedA.ScanFirstMarks + "/" + foldedA.ScanMarks + " and "
            + foldedB.ScanFirstMarks + "/" + foldedB.ScanMarks);
        check(!foldedA.Has(SyncFlags.ScanEstimated) && !foldedB.Has(SyncFlags.ScanEstimated),
            "F3: the marker follows the measured count, so neither order re-labels the row as an estimate");
        // A smaller measured figure wins as well, and the host's larger marks are still kept.
        SyncSnapshot foldedTwoA = SyncProtocol.Combine(hostRow, true, ownerTwo, false);
        SyncSnapshot foldedTwoB = SyncProtocol.Combine(ownerTwo, true, hostRow, false);
        check(foldedTwoA.ScanUses == 2 && foldedTwoB.ScanUses == 2
              && foldedTwoA.ScanFirstMarks == 221 && foldedTwoB.ScanFirstMarks == 221,
            "F3: a measured 2 replaces the reported 9 while the host's 221 first marks still stand: uses="
            + foldedTwoA.ScanUses + "/" + foldedTwoB.ScanUses + ", first=" + foldedTwoA.ScanFirstMarks + "/"
            + foldedTwoB.ScanFirstMarks);
        // And the owner's own larger evidence is kept in the other direction too: the rule is "keep what was observed",
        // not "the side that won the count wins the marks".
        SyncSnapshot hostThin = ScannerRow(9, known: false, firstMarks: 12, marks: 30);
        SyncSnapshot ownerWide = ScannerRow(2, known: true, firstMarks: 400, marks: 700);
        SyncSnapshot foldedWide = SyncProtocol.Combine(hostThin, true, ownerWide, false);
        check(foldedWide.ScanUses == 2 && foldedWide.ScanFirstMarks == 400 && foldedWide.ScanMarks == 700,
            "F3: and when the owner counted more marks than the host, that evidence is the one kept: "
            + foldedWide.ScanFirstMarks + "/" + foldedWide.ScanMarks);

        // The red this closes, executed here on the same two rows rather than asserted from memory. The released rule took
        // an incoming triple whole whenever it named a count (the owner's row is not the host's, so that is the whole
        // test), and set the provenance bit from the row that won it. On these very descriptions that keeps the reported 9
        // and stamps it with the owner's provenance, and in the other case drops the host's 221/349 for the owner's 12/30 -
        // which is precisely what the two assertions above refuse.
        long releasedUsesZeroCase = ownerZero.ScanUses != 0 ? ownerZero.ScanUses : hostRow.ScanUses;
        long releasedFirstTwoCase = ownerTwo.ScanUses != 0 ? ownerTwo.ScanFirstMarks : hostRow.ScanFirstMarks;
        check(releasedUsesZeroCase == 9 && releasedFirstTwoCase == 12,
            "F3: the released whole-triple rule, executed on these same rows, keeps the reported 9 (" + releasedUsesZeroCase
            + ") and drops the host's marks for the owner's 12 (" + releasedFirstTwoCase + ") - so the two assertions above"
            + " are the ones that turn red if the marks ever ride the count's provenance again");

        // The same two orders through `Apply` (restore one row from one description) and `ApplyRemote` (the display merge).
        var appliedA = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        SyncProtocol.Apply(appliedA, hostRow, 1, 2, 3, 4);
        check(appliedA.Impact.ScanUses == 9 && !appliedA.Impact.ScanUsesKnown && appliedA.Impact.ScanFirstMarks == 221,
            "F3: the reported description lands first, unmeasured, with its own marks");
        SyncProtocol.Apply(appliedA, ownerZero, 1, 2, 3, 4);
        check(appliedA.Impact.ScanUses == 0 && appliedA.Impact.ScanUsesKnown
              && appliedA.Impact.ScanFirstMarks == 221 && appliedA.Impact.ScanMarks == 349,
            "F3: then the measured zero takes the count without erasing the marks: uses=" + appliedA.Impact.ScanUses
            + ", first=" + appliedA.Impact.ScanFirstMarks + ", marks=" + appliedA.Impact.ScanMarks);
        var appliedB = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        SyncProtocol.Apply(appliedB, ownerZero, 1, 2, 3, 4);
        SyncProtocol.Apply(appliedB, hostRow, 1, 2, 3, 4);
        check(appliedB.Impact.ScanUses == 0 && appliedB.Impact.ScanUsesKnown
              && appliedB.Impact.ScanFirstMarks == 221 && appliedB.Impact.ScanMarks == 349,
            "F3: measured first, reported afterwards - the count stays the measurement and the marks still arrive: uses="
            + appliedB.Impact.ScanUses + ", first=" + appliedB.Impact.ScanFirstMarks);
        var mergedA = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        CombatMerge.ApplyRemote(mergedA, hostRow, 1, 2, 3, 4, Local);
        CombatMerge.ApplyRemote(mergedA, ownerZero, 1, 2, 3, 4, Local);
        var mergedB = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        CombatMerge.ApplyRemote(mergedB, ownerZero, 1, 2, 3, 4, Local);
        CombatMerge.ApplyRemote(mergedB, hostRow, 1, 2, 3, 4, Local);
        check(mergedA.Impact.ScanUses == 0 && mergedA.Impact.ScanUsesKnown && mergedA.Impact.ScanFirstMarks == 221
              && mergedB.Impact.ScanUses == 0 && mergedB.Impact.ScanUsesKnown && mergedB.Impact.ScanFirstMarks == 221,
            "F3: the display merge ends in the same place in both orders - measured count, marks kept: "
            + mergedA.Impact.ScanUses + "/" + mergedA.Impact.ScanFirstMarks + " and "
            + mergedB.Impact.ScanUses + "/" + mergedB.Impact.ScanFirstMarks);
        check(!mergedA.Impact.ScanEstimated && !mergedB.Impact.ScanEstimated && !appliedA.Impact.ScanEstimated
              && !appliedB.Impact.ScanEstimated,
            "F3: a measured count is never marked as an estimate in either order, so the cell keeps the plain number");

        // A later, older description must not re-label the measured count as an estimate.
        SyncSnapshot hostRowEstimated = ScannerRow(9, known: false, firstMarks: 221, marks: 349, estimated: true);
        var relabel = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        CombatMerge.ApplyRemote(relabel, ownerZero, 1, 2, 3, 4, Local);
        CombatMerge.ApplyRemote(relabel, hostRowEstimated, 1, 2, 3, 4, Local);
        check(relabel.Impact.ScanUses == 0 && relabel.Impact.ScanUsesKnown && !relabel.Impact.ScanEstimated,
            "F3: a later report cannot re-label a measured count as an estimate: uses=" + relabel.Impact.ScanUses
            + ", estimated=" + relabel.Impact.ScanEstimated);
        // A row nobody measured keeps the released union of the markers, so a count that really is an estimate still shows.
        var unmeasured = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        CombatMerge.ApplyRemote(unmeasured, hostRowEstimated, 1, 2, 3, 4, Local);
        check(unmeasured.Impact.ScanUses == 9 && !unmeasured.Impact.ScanUsesKnown && unmeasured.Impact.ScanEstimated,
            "F3: and a row nobody measured still prints its count as the estimate it is");
        // The released union itself, which has nothing to do with the new bit: two descriptions that *neither* measured the
        // count, so a marker this machine already holds has to survive a snapshot that does not carry one. That is 1.19.77's
        // `|=`, and assigning the incoming marker instead is what would take the `~` off a row that is still only an estimate
        // of its marks.
        SyncSnapshot estimatedMarks = ScannerRow(0, known: false, firstMarks: 221, marks: 349, estimated: true);
        SyncSnapshot plainMarks = ScannerRow(0, known: false, firstMarks: 240, marks: 380, estimated: false);
        check(estimatedMarks.Has(SyncFlags.ScanEstimated) && !plainMarks.Has(SyncFlags.ScanEstimated)
              && !estimatedMarks.Has2(SyncFlags2.ScanUsesMeasured) && !plainMarks.Has2(SyncFlags2.ScanUsesMeasured),
            "F3: both descriptions are unmeasured, and only the first carries the estimate marker");
        var union = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        CombatMerge.ApplyRemote(union, estimatedMarks, 1, 2, 3, 4, Local);
        check(union.Impact.ScanEstimated, "F3: the first description marks that row as an estimate");
        CombatMerge.ApplyRemote(union, plainMarks, 1, 2, 3, 4, Local);
        check(union.Impact.ScanEstimated,
            "F3 regression: a later unmeasured description that carries no marker does not take the estimate marker off -"
            + " the released union stands (1.19.77's `|=`)");
        check(union.Impact.ScanUses == 0 && !union.Impact.ScanUsesKnown,
            "F3: and neither description measured the count, so it stays a reported figure");

        // The production path end to end: both descriptions arrive through `OnSnapshot`, the cache folds them, the display
        // projection applies the folded row, and the board cell is built from what that projection holds.
        SquadExchange live = ClientSquad(Local, Host, ScannerA);
        MakeProven(live, Host, 1);
        MakeProven(live, ScannerA, 1);
        check(live.OnSnapshot(Host, 1, hostRow, 10f).Accepted,
            "F3: the host's relayed description of that player is accepted");
        check(live.OnSnapshot(ScannerA, 1, ownerZero, 10f).Accepted,
            "F3: and so is the owner's own row about itself");
        CombatPlayer liveRow = Find(live.Project(new List<CombatPlayer> { new CombatPlayer(ScannerA) { Name = "ScannerA" } }, Local, false), ScannerA);
        check(liveRow != null && liveRow.Impact.ScanUses == 0 && liveRow.Impact.ScanUsesKnown,
            "F3: the projected row carries the measured zero as its activation count");
        check(liveRow != null && liveRow.Impact.ScanFirstMarks == 221 && liveRow.Impact.ScanMarks == 349,
            "F3: and the marks the host counted, not the 0/0 of the machine that could not see them: "
            + (liveRow == null ? "no row" : liveRow.Impact.ScanFirstMarks + "/" + liveRow.Impact.ScanMarks));
        check(Cell(CountersEntry(liveRow, 0, false)) == "扫描 0 次 / 首次 221 只 / 累计 349 只",
            "F3: the board cell prints the counted zero with the kept marks: " + Cell(CountersEntry(liveRow, 0, false)));
        check(Cell(CountersEntry(liveRow, 4, true)) == Cell(CountersEntry(liveRow, 0, false)),
            "F3: and an estimate this machine was told is never written into that count - the cell is identical with and"
            + " without it: " + Cell(CountersEntry(liveRow, 4, true)));

        // The same production path with the two descriptions the other way round.
        SquadExchange liveReverse = ClientSquad(Local, Host, ScannerA);
        MakeProven(liveReverse, Host, 1);
        MakeProven(liveReverse, ScannerA, 1);
        check(liveReverse.OnSnapshot(ScannerA, 1, ownerZero, 10f).Accepted
              && liveReverse.OnSnapshot(Host, 1, hostRow, 10f).Accepted,
            "F3: the same two descriptions are accepted in the reverse order");
        CombatPlayer reverseRow = Find(liveReverse.Project(new List<CombatPlayer> { new CombatPlayer(ScannerA) { Name = "ScannerA" } }, Local, false), ScannerA);
        check(reverseRow != null && reverseRow.Impact.ScanUses == 0 && reverseRow.Impact.ScanUsesKnown
              && reverseRow.Impact.ScanFirstMarks == 221 && reverseRow.Impact.ScanMarks == 349,
            "F3: and the projection ends in the same place - measured count, marks kept: "
            + (reverseRow == null ? "no row" : reverseRow.Impact.ScanUses + ", " + reverseRow.Impact.ScanFirstMarks));
        // The two numbers that make this packet's shape checkable: the body is two 8-byte-aligned fields, and the envelope
        // is the same 16 bytes kinds 1-4 already use.
        check(SyncProtocol.ScanRoundEstimateSize == 16 && SquadPackets.ScanRoundEstimateBytes == 32,
            "the grouping's body is 16 bytes and its whole packet 32 (body + the 16-byte header kinds 1-4 share): "
            + SyncProtocol.ScanRoundEstimateSize + "/" + SquadPackets.ScanRoundEstimateBytes);

        // ---- 8. an older build consumes the packet and changes nothing ----
        byte[] framed = SquadPackets.ScanRoundEstimatePacket(GroupingMinted(ScannerA, 3, 1), 1, SyncProtocol.Version);
        check(SquadPackets.FramedLength(framed, framed.Length) == framed.Length,
            "a kind-5 packet frames itself by its own kind, so a build that does not know it still measures it");
        var unknown = (byte[])framed.Clone();
        unknown[6] = 9; unknown[7] = 0;   // a kind from a build that does not exist yet
        SquadPacket parsed = SquadPackets.Parse(unknown, unknown.Length);
        check(parsed.Kind == SquadPacketKind.Unknown && parsed.IsOurs,
            "an unknown kind of ours is consumed, never handed to the game");
        check(SquadPackets.Parse(framed, framed.Length).Kind == SquadPacketKind.ScanRoundEstimate,
            "the kind this build does know decodes into its own packet");

        // A body of the wrong size is a disagreement about the format, not a figure.
        byte[] truncated = new byte[framed.Length - 1];
        Array.Copy(framed, truncated, truncated.Length);
        check(SquadPackets.Parse(truncated, truncated.Length).Kind == SquadPacketKind.Malformed,
            "a short body is refused rather than decoded through the bytes that did arrive");

        // ---- 9. with no grouping the row is exactly what it was ----
        ImpactEntry untouched = ScannerEntry("P2", uses: 0, usesKnown: false, firstMarks: 369, marks: 457);
        check(Cell(untouched) == "~扫描 — 次 / 首次 369 只 / 累计 457 只",
            "a host that answered nothing sends nothing, and the row keeps the dash it printed before this release: " + Cell(untouched));
        check(Cell(ScannerEntry("none", 0, false, 0, 0)) == "扫描 — 次 / 首次 — 只 / 累计 — 只",
            "and a scanner with no evidence at all still prints the three labelled placeholders");

        // ---- F1: the host's own run, which the envelope cannot fence ----
        // The case the envelope alone cannot cover. The host begins a new run of its own; this machine's counter does not
        // move, so both figures name this machine's current expedition and only the body's own counter tells them apart.
        SquadExchange hostRun = ClientSquad(Local, Host, ScannerA);
        MakeProven(hostRun, Host, 1);
        uint guestRun = hostRun.Generation;
        var empty = new ImpactCounters();
        check(hostRun.OnScanRoundEstimate(Host, guestRun, GroupingMinted(ScannerA, 3, 1), 10f).Accepted,
            "F1: a grouping naming the host's current run and this machine's current run is accepted");
        check(hostRun.ReceivedScanRounds(empty, ScannerA) == 3, "and the panel reads it through the display entry point");
        // The host restarts: its hello begins run 2. This machine's own counter is untouched - a plain advance, no recovery.
        MakeProven(hostRun, Host, 2);
        check(hostRun.Generation == guestRun && hostRun.GenerationOf(Host) == 2u,
            "the host's counter advanced while this machine's own stayed where it was");
        check(hostRun.ReceivedScanRounds(empty, ScannerA) == 0,
            "F1: the figure grouped in the host's *previous* run stops being displayed the moment its new counter lands - no"
            + " packet has to arrive to end it, and the read is the one the panel performs: "
            + hostRun.ReceivedScanRounds(empty, ScannerA));
        check(hostRun.OnScanRoundEstimate(Host, guestRun, GroupingMinted(ScannerA, 2, 2), 10f).Accepted,
            "F1: the new run's own grouping is accepted - and it is *smaller*, which is the shape a restart produces");
        check(hostRun.ReceivedScanRounds(empty, ScannerA) == 2,
            "F1: the new run's figure replaced the previous run's rather than being merged with it");
        check(!hostRun.OnScanRoundEstimate(Host, guestRun, GroupingMinted(ScannerA, 9, 1), 10f).Accepted,
            "F1: a late grouping from the host's *previous* run is refused although its envelope names this machine's current run");
        check(hostRun.ReceivedScanRounds(empty, ScannerA) == 2,
            "F1: and the late packet did not overwrite the new run's smaller figure: " + hostRun.ReceivedScanRounds(empty, ScannerA));
        check(!hostRun.OnScanRoundEstimate(Host, guestRun, GroupingMinted(ScannerA, 9, 0), 10f).Accepted,
            "F1: a body that names no sender run at all is refused rather than read as this one's");
        // A restart the hello path *repairs* is the same fact seen from the other side: the box goes with the run it
        // described, so the panel falls back to the dash instead of a figure the restarted host never grouped.
        SquadExchange recovered = ClientSquad(Local, Host, ScannerA);
        MakeProven(recovered, Host, 4);
        check(recovered.OnScanRoundEstimate(Host, recovered.Generation, GroupingMinted(ScannerA, 5, 4), 10f).Accepted,
            "a grouping from a handshaked host is accepted");
        recovered.OnHello(Host, 1, 1f, out _);
        recovered.OnHello(Host, 1, 2f, out _);
        recovered.OnHello(Host, 1, 3f, out _);
        check(recovered.GenerationOf(Host) == 1u, "three stale hellos are adopted as the restarted host's own run");
        check(recovered.ReceivedScanRounds(new ImpactCounters(), ScannerA) == 0,
            "F1: a recovered host restart drops the groupings of the run it began again");

        // ---- F2: the panel keeps reading what it accepted, through the real display entry point ----
        // The frames in which the roster cannot name the host send the master through the placeholder. That is not a change
        // of hands, so the figure this machine accepted has to stay readable - `Inbox.Count` alone would not prove it,
        // because a read that asks the placeholder answers the dash.
        SquadExchange shown = ClientSquad(Local, Host, ScannerA);
        MakeProven(shown, Host, 1);
        DeliverGrouping(shown, Grouping(shown, ScannerA, 7), Host, shown.Generation);
        var held = new ImpactCounters();
        check(shown.ReceivedScanRounds(held, ScannerA) == 7, "F2: the panel reads the accepted figure through the display entry point");
        shown.SetRoster(Array.Empty<SquadPeer>(), false);
        check(shown.ReceivedScanRounds(held, ScannerA) == 7,
            "F2: the frames in which the slot list cannot be read keep the figure - the placeholder is not a change of hands");
        shown.SetRoster(new[]
        {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(ScannerA, 2, false, false, false),
        }, false);
        check(shown.ReceivedScanRounds(held, ScannerA) == 7,
            "F2: and the same host's return keeps it, through the display entry point as well");

        // ---- F1+F2 combination: a transient unknown must not resurrect what a confirmed new run already ended ----
        // The row is *dropped* when the host's new run is confirmed, not merely hidden by the read, so a counter this machine
        // later forgets (the frame whose slot list cannot be read resets the handshake) cannot make it visible again.
        SquadExchange cycle = ClientSquad(Local, Host, ScannerA);
        MakeProven(cycle, Host, 1);
        check(cycle.OnScanRoundEstimate(Host, cycle.Generation, GroupingMinted(ScannerA, 3, 1), 10f).Accepted,
            "F1/F2: a grouping from run 1 of the host is accepted");
        var cycleCounters = new ImpactCounters();
        check(cycle.ReceivedScanRounds(cycleCounters, ScannerA) == 3, "F1/F2: and the panel prints it");
        MakeProven(cycle, Host, 2);
        check(cycle.GenerationOf(Host) == 2u && cycle.ReceivedScanRounds(cycleCounters, ScannerA) == 0,
            "F1/F2: the host's new run ends it at once");
        check(cycle.ScanEstimateInbox.Count == 0,
            "F1/F2: the grouping is gone from the box, not merely hidden by the read - a counter this machine later forgets"
            + " cannot bring it back: held=" + cycle.ScanEstimateInbox.Count);
        cycle.SetRoster(Array.Empty<SquadPeer>(), false);
        check(cycle.GenerationOf(Host) == 0u, "F1/F2: that frame really did forget the host's counter");
        check(cycle.ReceivedScanRounds(cycleCounters, ScannerA) == 0,
            "F1/F2: and the ended figure does not come back while the counter is unknown: "
            + cycle.ReceivedScanRounds(cycleCounters, ScannerA));
        cycle.SetRoster(new[]
        {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(ScannerA, 2, false, false, false),
        }, false);
        check(cycle.GenerationOf(Host) == 0u && cycle.ReceivedScanRounds(cycleCounters, ScannerA) == 0,
            "F1/F2: and the same host's return changes nothing, because no counter has been confirmed yet");
        MakeProven(cycle, Host, 2);   // the host's own packet re-confirms the run it is really in
        check(cycle.ReceivedScanRounds(cycleCounters, ScannerA) == 0,
            "F1/F2: re-confirming run 2 still prints nothing - that run has grouped nothing here yet");
        check(cycle.OnScanRoundEstimate(Host, cycle.Generation, GroupingMinted(ScannerA, 2, 2), 10f).Accepted,
            "F1/F2: and the grouping formed in run 2 is accepted");
        check(cycle.ReceivedScanRounds(cycleCounters, ScannerA) == 2,
            "F1/F2: the panel then prints the new run's own figure, and only it: "
            + cycle.ReceivedScanRounds(cycleCounters, ScannerA));

        // The reverse order, which a guard built on "the counter changed" cannot see: the unreadable frame forgets the counter
        // *while* the run-1 row survives, and a *different* run is confirmed afterwards. The comparison is against what the
        // cached row remembers, so the stale figure still goes - and a second unreadable frame then has nothing to bring back.
        SquadExchange reverse = ClientSquad(Local, Host, ScannerA);
        MakeProven(reverse, Host, 1);
        check(reverse.OnScanRoundEstimate(Host, reverse.Generation, GroupingMinted(ScannerA, 3, 1), 10f).Accepted,
            "F1/F2 reverse: a grouping from run 1 is accepted");
        var reverseCounters = new ImpactCounters();
        check(reverse.ReceivedScanRounds(reverseCounters, ScannerA) == 3, "F1/F2 reverse: and the panel prints it");
        reverse.SetRoster(Array.Empty<SquadPeer>(), false);
        check(reverse.GenerationOf(Host) == 0u && reverse.ReceivedScanRounds(reverseCounters, ScannerA) == 3,
            "F1/F2 reverse: the unreadable frame forgets the counter but keeps the accepted figure (F2)");
        reverse.SetRoster(new[]
        {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(ScannerA, 2, false, false, false),
        }, false);
        check(reverse.GenerationOf(Host) == 0u && reverse.ReceivedScanRounds(reverseCounters, ScannerA) == 3,
            "F1/F2 reverse: and the same host's return alone confirms nothing");
        MakeProven(reverse, Host, 2);   // the real packet that confirms a run other than the cached one
        check(reverse.GenerationOf(Host) == 2u && reverse.ReceivedScanRounds(reverseCounters, ScannerA) == 0,
            "F1/F2 reverse: the confirmed new run drops the cached run-1 figure although no counter was known a frame earlier");
        check(reverse.ScanEstimateInbox.Count == 0,
            "F1/F2 reverse: and it is gone from the box, so a later unreadable frame cannot resurrect it");
        reverse.SetRoster(Array.Empty<SquadPeer>(), false);
        check(reverse.GenerationOf(Host) == 0u && reverse.ReceivedScanRounds(reverseCounters, ScannerA) == 0,
            "F1/F2 reverse: the second unreadable frame finds nothing to bring back: "
            + reverse.ReceivedScanRounds(reverseCounters, ScannerA));
        reverse.SetRoster(new[]
        {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(ScannerA, 2, false, false, false),
        }, false);
        MakeProven(reverse, Host, 2);
        check(reverse.OnScanRoundEstimate(Host, reverse.Generation, GroupingMinted(ScannerA, 4, 2), 10f).Accepted
              && reverse.ReceivedScanRounds(reverseCounters, ScannerA) == 4,
            "F1/F2 reverse: and run 2's own grouping is then what the panel prints");

        Console.WriteLine("SQUAD: SCAN_ROUND_ESTIMATE (the host's grouping of a player's confirmed Bio Tracker marks reaches a"
            + " client in a packet of its own kind, fenced by the receiving machine's own run, cached against the authority"
            + " that formed it; the cell prints it marked as an estimate where no measured count stands, never above one -"
            + " a counted zero included - and never derived from a mark total; a peer that does not know the kind consumes"
            + " the packet and draws exactly what it drew before)");
        Console.WriteLine("SQUAD: SCAN_USES_MEASURED (a row states whether its scan count is a measurement, and only a row the"
            + " holder's own machine wrote may say so - the exchange clears the bit at the door on every row a host relays"
            + " for somebody else, so a copy keeps the number and loses the claim; on both apply paths and in the cache fold"
            + " the bit follows the figure that survived it, so a measured zero or a smaller measured figure wins over an"
            + " older positive reported one in either arrival order)");
        Console.WriteLine("SQUAD: SCAN_ESTIMATE_FENCING (the run in a grouping's envelope is the receiver's own counter, a"
            + " grouping never establishes, advances or recovers a sender's; a real change of host, a lobby that ended and a"
            + " seat that left empty the box, while an unreadable roster and the same host returning clear nothing)"
            );
    }

    // ---------------------------------------------------------------- the machines

    // A client in a squad whose host runs this build: the first peer named is that host, and the roster is what makes it
    // the authority - a grouping or a row about another player is taken from the roster's host, never from a flag.
    private static SquadExchange ClientSquad(ulong local, ulong host, params ulong[] others)
    {
        var roster = new List<SquadPeer>
        {
            new SquadPeer(host, 0, false, false, true),
            new SquadPeer(local, 1, true, false, false),
        };
        for (int index = 0; index < others.Length; index++)
            roster.Add(new SquadPeer(others[index], index + 2, others[index] == local, false, false));
        var exchange = new SquadExchange();
        exchange.Configure(local, 1, 2, 3, 4);
        exchange.SetRoster(roster, false);
        return exchange;
    }

    private static SquadExchange HostSquad(ulong local, params ulong[] peers)
    {
        var roster = new List<SquadPeer> { new SquadPeer(local, 0, true, false, true) };
        for (int index = 0; index < peers.Length; index++)
            roster.Add(new SquadPeer(peers[index], index + 1, peers[index] == local, false, false));
        var exchange = new SquadExchange();
        exchange.Configure(local, 1, 2, 3, 4);
        exchange.SetRoster(roster, true);
        return exchange;
    }

    // A hello from that peer, which is what makes it a peer this machine speaks to and what establishes its run counter.
    private static void MakeProven(SquadExchange exchange, ulong peer, uint generation)
        => exchange.OnHello(peer, generation, 1f, out _);

    // One grouping minted by the host in the run this machine already holds for it. `GroupingMinted` is for the cases the
    // body's own counter is about - a sender this machine has not handshaked with yet, a machine that is itself the host,
    // and a bare packet built for the framing assertions.
    private static ScanRoundEstimate Grouping(SquadExchange seen, ulong owner, uint rounds)
        => GroupingMinted(owner, rounds, seen.GenerationOf(Host));

    private static ScanRoundEstimate GroupingMinted(ulong owner, uint rounds, uint senderRun)
        => new ScanRoundEstimate { Owner = owner, Rounds = rounds, SenderRun = senderRun };

    // The production receive path: the encoded packet, the raw channel's accept, and the main-thread drain.
    private static void DeliverGrouping(SquadExchange receiver, in ScanRoundEstimate estimate, ulong sender, uint generation)
    {
        float now = 10f;
        SquadNet.OnScanRoundEstimate = (peer, run, body) => receiver.OnScanRoundEstimate(peer, run, body, now);
        byte[] packet = SquadPackets.ScanRoundEstimatePacket(estimate, generation, SyncProtocol.Version);
        SquadNet.TryAccept(packet, (uint)packet.Length, sender);
        SquadNet.Drain();
        SquadNet.OnScanRoundEstimate = null;
    }

    private static List<CombatPlayer> Rows(params ulong[] lookups)
    {
        var rows = new List<CombatPlayer>();
        foreach (ulong lookup in lookups) rows.Add(new CombatPlayer(lookup) { Name = lookup.ToString() });
        return rows;
    }

    // The first grouping a tick composed for one described player, if it composed one.
    private static bool Find(List<SquadSend> sends, ulong owner, out SquadSend found)
    {
        foreach (SquadSend send in sends)
            if (send.Kind == SquadSendKind.ScanRoundEstimate && send.Estimate.Owner == owner) { found = send; return true; }
        found = default;
        return false;
    }

    private static CombatPlayer Find(List<CombatPlayer> rows, ulong lookup)
    {
        if (rows == null) return null;
        foreach (CombatPlayer row in rows) if (row != null && row.Lookup == lookup) return row;
        return null;
    }

    // One scanner's row as the settlement board sees it: the marks it really counted, and whatever the activation count
    // is - a measured figure, a reported one, or nothing at all.
    private static ImpactEntry ScannerEntry(string name, long uses, bool usesKnown, long firstMarks, long marks)
    {
        var input = new ImpactInput { Name = name, ToolName = "Bio Tracker" };
        input.Counters.ScanUses = uses;
        input.Counters.ScanUsesKnown = usesKnown;
        input.Counters.ScanFirstMarks = firstMarks;
        input.Counters.ScanMarks = marks;
        input.Counters.ScanEstimated = firstMarks > 0 || marks > 0;
        return new ImpactEntry(input, null, null, 0, 1, ImpactRating.Scan, (int)ImpactMetric.ToolEfficiency);
    }

    // One description of that scanner's row, as a packet carries it: the activation count with its provenance, and the
    // first and cumulative marks. `SyncProtocol.Capture` writes the measurement bit from `ScanUsesKnown`, so a `known`
    // row is exactly what the holder's own machine mints and a `!known` row is what a host relays.
    private static SyncSnapshot ScannerRow(long uses, bool known, long firstMarks, long marks, bool estimated = false)
    {
        var row = new CombatPlayer(ScannerA) { Name = "ScannerA" };
        row.Impact.ScanUses = uses;
        row.Impact.ScanUsesKnown = known;
        row.Impact.ScanFirstMarks = firstMarks;
        row.Impact.ScanMarks = marks;
        row.Impact.ScanEstimated = estimated;
        return SyncProtocol.Capture(row, 1, 2, 3, 4, 0, false);
    }

    // The settlement projection as the board reads it: the row's own scan counters, plus whatever rounds this machine was
    // told (0 when it was told nothing). This is the mapping `ResultsDisplay` performs before the cell is drawn.
    private static ImpactEntry CountersEntry(CombatPlayer row, long rounds, bool secondHand)
    {
        var input = new ImpactInput { Name = row?.Name ?? string.Empty, ToolName = "Bio Tracker" };
        if (row != null)
        {
            input.Counters.ScanUses = row.Impact.ScanUses;
            input.Counters.ScanUsesKnown = row.Impact.ScanUsesKnown;
            input.Counters.ScanFirstMarks = row.Impact.ScanFirstMarks;
            input.Counters.ScanMarks = row.Impact.ScanMarks;
            input.Counters.ScanEstimated = row.Impact.ScanEstimated;
        }
        input.ScanRoundsEstimated = rounds;
        input.ScanRoundsEstimatedSecondHand = secondHand;
        return new ImpactEntry(input, null, null, 0, 1, ImpactRating.Scan, (int)ImpactMetric.ToolEfficiency);
    }

    // The one rule the board and the settlement projection both ask: may this row print a figure it was told, and which.
    private static long Told(SquadExchange exchange, ImpactCounters counters, ulong owner)
        => exchange.ReceivedScanRounds(counters, owner);

    private static string Cell(ImpactEntry entry)
        => ImpactBoard.MetricFields(entry, ImpactMetric.ToolEfficiency, KillTier.Minor, false, true)[0];
}
