using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

// Task E (1.19.80): the penetration pair a player's own machine states for its own row, and the fences that keep it
// there. What this file pins, and the shape each case really has:
//
//   * the wire: one packet of its own kind, framed by its own length, decoded back into the identical pair; a body that
//     names nobody, claims no measurement or says fewer enemies than hitting pellets is refused at both ends;
//   * an older peer: the kind is simply unknown to it, so the packet is consumed and nothing else changes - the row
//     layout is not touched, which is the whole reason the pair does not travel inside the snapshot;
//   * who may speak: the pair never creates a row (a peer with no cached row is refused), never states another player's
//     row, is never taken about this machine's own seat, and never establishes, advances or repairs a run - both run
//     numbers are compared against counters this machine already holds;
//   * ordering: inside one run the pair only moves forward, so a duplicate, a re-send and a reordered packet add
//     nothing, and a body from an earlier expedition of that peer is refused rather than merged;
//   * load: a peer that has not proved it runs this build is sent nothing at all, and the ledger's own figures are
//     untouched by anything that arrives.
internal static class PenetrationReportScenarios
{
    private const ulong Host = 0x71UL;
    private const ulong Guest = 0x72UL;
    private const ulong Guest2 = 0x73UL;

    internal static void RunInto(Action<bool, string> check)
    {
        // ---- 1. the wire ----
        var pair = new PenetrationReport { Owner = Guest, Hits = 9L, Pellets = 6L, SenderRun = 3U, Observed = 1 };
        byte[] packet = SquadPackets.PenetrationReportPacket(pair, 2U, SyncProtocol.Version);
        check(packet.Length == SquadPackets.PenetrationReportBytes && SquadPackets.PenetrationReportBytes > SquadPackets.HeaderBytes,
            "1.19.80/E wire: the pair rides in one packet of its own kind, its own length declared in the envelope");
        check(SquadPackets.FramedLength(packet, packet.Length + 11) == packet.Length,
            "1.19.80/E wire: a body carrying the API's pad is still framed by the kind it names, not by the buffer it sits in");
        SquadPacket parsed = SquadPackets.Parse(packet, packet.Length);
        check(parsed.Kind == SquadPacketKind.PenetrationReport && parsed.Penetration.Owner == Guest
              && parsed.Penetration.Hits == 9L && parsed.Penetration.Pellets == 6L && parsed.Penetration.SenderRun == 3U,
            "1.19.80/E wire: and decodes back into the identical pair, run number included");
        check(SquadPackets.Parse(SquadPackets.Snapshot(new SyncSnapshot { Owner = Guest }, 1U, SyncProtocol.Version),
                  SquadPackets.SnapshotBytes).Kind == SquadPacketKind.Snapshot,
            "1.19.80/E wire: the row packet is byte for byte the packet it always was - the pair did not enter the snapshot");
        check(!new PenetrationReport { Owner = Guest, Hits = 9L, Pellets = 6L, SenderRun = 3U, Observed = 0 }.IsUsable
              && !new PenetrationReport { Owner = Guest, Hits = 5L, Pellets = 6L, SenderRun = 3U, Observed = 1 }.IsUsable
              && !new PenetrationReport { Owner = 0UL, Hits = 9L, Pellets = 6L, SenderRun = 3U, Observed = 1 }.IsUsable
              && !new PenetrationReport { Owner = Guest, Hits = 9L, Pellets = 6L, SenderRun = 0U, Observed = 1 }.IsUsable,
            "1.19.80/E wire: an absence is never a figure - no measurement, fewer enemies than pellets, nobody named or no run is refused");

        // ---- 2. an older peer consumes it and nothing else changes ----
        check(SquadPackets.Parse(packet, packet.Length).IsOurs,
            "1.19.80/E compat: a packet of this kind is ours, so a peer that does not know it consumes it instead of handing"
            + " it to the game's replication layer - the same answer a v8 peer gives the pack kinds");

        // ---- 3. the inbox's ordering ----
        var box = new PenetrationReportInbox();
        check(box.NoteReceived(pair, NoSlot) && box.TryGet(Guest, out long h1, out long p1) && h1 == 9L && p1 == 6L,
            "1.19.80/E order: the first body is cached and answers its own pair");
        check(!box.NoteReceived(pair, NoSlot) && box.Count == 1,
            "1.19.80/E order: the same body again is a duplicate and adds nothing");
        check(!box.NoteReceived(new PenetrationReport { Owner = Guest, Hits = 8L, Pellets = 5L, SenderRun = 3U, Observed = 1 }, NoSlot),
            "1.19.80/E order: a smaller pellet count of the same run is an older packet, not a figure");
        check(!box.NoteReceived(new PenetrationReport { Owner = Guest, Hits = 40L, Pellets = 30L, SenderRun = 2U, Observed = 1 }, NoSlot),
            "1.19.80/E order: a lower run number is an expedition of that peer's that is over");
        check(box.NoteReceived(new PenetrationReport { Owner = Guest, Hits = 40L, Pellets = 30L, SenderRun = 4U, Observed = 1 }, NoSlot)
              && box.TryGet(Guest, out long h2, out long p2) && h2 == 40L && p2 == 30L,
            "1.19.80/E order: a later run of that peer replaces it rather than merging with it");

        // ---- 3b. one pair per weapon, keyed by the identity the row itself uses ----
        var slotBox = new PenetrationReportInbox();
        var primary = WithSlot(Guest, 9L, 6L, 1U, 1, 1111U, 7U, 5L, 3L);
        check(slotBox.NoteReceived(primary, Map(1U, 1111U, 7U))
              && slotBox.TryGetSlot(Guest, 1, 1111U, 7U, out long sh, out long sp) && sh == 5L && sp == 3L,
            "1.19.80/E2 slot: a weapon pair is cached against the weapon the row really holds in that slot");
        check(slotBox.TryGet(Guest, out long th, out long tp) && th == 9L && tp == 6L,
            "1.19.80/E2 slot: the row total stays the raw pair it arrived as - it is never rebuilt out of the weapon pairs");
        check(!slotBox.TryGetSlot(Guest, 1, 2222U, 9U, out _, out _),
            "1.19.80/E2 slot: and the same slot asked about another weapon answers nothing, so one gun never prints another's figures");
        slotBox.NoteReceived(WithSlot(Guest, 9L, 6L, 1U, 1, 2222U, 9U, 5L, 3L), Map(1U, 1111U, 7U));
        check(!slotBox.TryGetSlot(Guest, 1, 2222U, 9U, out _, out _) && !slotBox.TryGetSlot(Guest, 1, 1111U, 7U, out _, out _),
            "1.19.80/E2 slot: a body that names a weapon the row does not hold fills nothing and drops the pair that was there,"
            + " which is what keeps a swap from carrying the old gun's rate onto the new one");
        check(slotBox.TryGet(Guest, out long th2, out long tp2) && th2 == 9L && tp2 == 6L,
            "1.19.80/E2 slot: while the total it carried is still kept - the two questions are separate");

        // ---- 4. the door ----
        SquadExchange host = Exchange(Host, true, (Guest, false), (Guest2, false));
        host.OnHello(Guest, 1U, 1f, out _);
        CombatPlayer armed = Row(Guest);
        armed.Weapon(1, 1111U, "Rifle", 7U);
        host.OnSnapshot(Guest, host.GenerationOf(Guest), SyncProtocol.Capture(armed, 1, 2, 3, 4, 0d, false), 1f);
        check(host.HasSnapshot(Guest),
            "1.19.80/E door: the guest's own row is cached here, which is the only thing a pair may describe");
        uint guestRun = host.GenerationOf(Guest);
        check(!host.OnPenetrationReport(Host, guestRun, Pair(Host, 9L, 6L, 1U)).Accepted,
            "1.19.80/E door: a pair about this machine's own seat is refused - that row is measured here");
        check(!host.OnPenetrationReport(Guest, guestRun, Pair(Guest2, 9L, 6L, 1U)).Accepted,
            "1.19.80/E door: a machine may state only its own row, so a pair naming another player is refused");
        check(!host.OnPenetrationReport(Guest2, guestRun, Pair(Guest2, 9L, 6L, 1U)).Accepted,
            "1.19.80/E door: a peer this machine holds no cached row for is refused - a pair never creates a row");
        check(!host.OnPenetrationReport(Guest, guestRun + 1U, Pair(Guest, 9L, 6L, 1U)).Accepted,
            "1.19.80/E door: a pair naming another run than this machine's is refused, so an expedition that just ended"
            + " cannot land in this one");
        check(!host.OnPenetrationReport(Guest, guestRun, Pair(Guest, 9L, 6L, 5U)).Accepted,
            "1.19.80/E door: a pair naming a run of the sender's that this machine never heard is refused, and it cannot"
            + " establish one either");
        check(host.OnPenetrationReport(Guest, guestRun, Pair(Guest, 9L, 6L, guestRun)).Accepted
              && host.PenetrationInbox.TryGet(Guest, out long hk, out long pk) && hk == 9L && pk == 6L,
            "1.19.80/E door: with every fence satisfied the pair is cached against that seat");
        check(host.OnPenetrationReport(Guest, guestRun, WithSlot(Guest, 10L, 7L, guestRun, 1, 1111U, 7U, 5L, 3L)).Accepted
              && host.PenetrationInbox.TryGetSlot(Guest, 1, 1111U, 7U, out long dh, out long dp) && dh == 5L && dp == 3L,
            "1.19.80/E2 door: a weapon pair is taken when the cached row really holds that weapon in that slot");
        check(host.OnPenetrationReport(Guest, guestRun, WithSlot(Guest, 11L, 8L, guestRun, 1, 2222U, 9U, 6L, 4L)).Accepted
              && !host.PenetrationInbox.TryGetSlot(Guest, 1, 1111U, 7U, out _, out _)
              && !host.PenetrationInbox.TryGetSlot(Guest, 1, 2222U, 9U, out _, out _)
              && host.PenetrationInbox.TryGet(Guest, out long kh, out long kp) && kh == 11L && kp == 8L,
            "1.19.80/E2 door: a pair naming a weapon the row does not hold fills nothing and takes the old one with it,"
            + " while the row total it carried is kept");
        check(!host.OnPenetrationReport(Guest, guestRun, Pair(Guest, 8L, 5L, guestRun)).Accepted,
            "1.19.80/E door: and an older body arriving after it adds nothing");
        host.ResetForExpedition();
        check(host.PenetrationInbox.Count == 0,
            "1.19.80/E lifecycle: a new expedition empties the box with the rows it described");

        // ---- 5. the send side, its gate and the queue ----
        SquadExchange sender = Exchange(Guest, false, (Host, true));
        CombatPlayer own = Row(Guest);
        own.Total.RestorePenetration(9L, 6L, true);
        check(!HasPair(sender.Tick(10f, new List<CombatPlayer> { own }), Host),
            "1.19.80/E send: a peer that has not proved it runs this build is sent nothing new - no pair, and no row either");
        SquadDecision hello = sender.OnHello(Host, 1U, 1f, out _);
        List<SquadSend> after = sender.Tick(20f, new List<CombatPlayer> { own });
        SquadSend wire = FindPair(after, Host);
        check(hello.Accepted && HasPair(after, Host) && wire.Penetration.Owner == Guest && wire.Penetration.Hits == 9L
              && wire.Penetration.Pellets == 6L && wire.Penetration.SenderRun >= 1U
              && wire.Generation == sender.GenerationOf(Host),
            "1.19.80/E send: a proved peer is handed this machine's own pair, the envelope naming that peer's run and the"
            + " body naming this machine's own");
        CombatPlayer silent = Row(Guest);
        check(!HasPair(sender.Tick(30f, new List<CombatPlayer> { silent }), Host),
            "1.19.80/E send: a machine whose player has no measured pair sends nothing rather than a zero");

        // ---- 6. one real packet through the transport and the queue ----
        SquadExchange receiver = Exchange(Host, true, (Guest, false));
        receiver.OnHello(Guest, 1U, 1f, out _);
        receiver.OnSnapshot(Guest, receiver.GenerationOf(Guest), SyncProtocol.Capture(Row(Guest), 1, 2, 3, 4, 0d, false), 1f);
        uint run = receiver.GenerationOf(Guest);
        SquadNet.OnPenetrationReport = (peer, generation, body) => receiver.OnPenetrationReport(peer, generation, body);
        byte[] live = SquadPackets.PenetrationReportPacket(Pair(Guest, 12L, 8L, run), run, SyncProtocol.Version);
        SquadNet.TryAccept(live, (uint)live.Length, Guest);
        SquadNet.Drain();
        SquadNet.OnPenetrationReport = null;
        check(receiver.PenetrationInbox.TryGet(Guest, out long hr, out long pr) && hr == 12L && pr == 8L,
            "1.19.80/E queue: the encoded packet, the transport, the queue and the drain put the pair on that seat");

        // ---- 7. two clients, no host in the loop ----
        SquadExchange peerB = Exchange(Guest2, false, (Host, true), (Guest, false));
        peerB.OnHello(Guest, 1U, 1f, out _);
        peerB.OnSnapshot(Guest, peerB.GenerationOf(Guest), SyncProtocol.Capture(Row(Guest), 1, 2, 3, 4, 0d, false), 1f);
        uint peerRun = peerB.GenerationOf(Guest);
        SquadNet.OnPenetrationReport = (peer, generation, body) => peerB.OnPenetrationReport(peer, generation, body);
        byte[] direct = SquadPackets.PenetrationReportPacket(Pair(Guest, 20L, 14L, peerRun), peerRun, SyncProtocol.Version);
        SquadNet.TryAccept(direct, (uint)direct.Length, Guest);
        SquadNet.Drain();
        SquadNet.OnPenetrationReport = null;
        check(peerB.PenetrationInbox.TryGet(Guest, out long ch, out long cp) && ch == 20L && cp == 14L,
            "1.19.80/E2 wiring: two clients with no host between them - the packet reaches the other client and is cached there");

        // ---- 8. E3: the projection writes the pair onto the drawn row and nowhere else ----
        SquadExchange view = Exchange(Guest2, false, (Host, true), (Guest, false));
        view.OnHello(Guest, 1U, 1f, out _);
        CombatPlayer source = Row(Guest);
        source.Weapon(1, 1111U, "Rifle", 7U);
        source.Weapon(2, 2222U, "Pistol", 9U);
        view.OnSnapshot(Guest, view.GenerationOf(Guest), SyncProtocol.Capture(source, 1, 2, 3, 4, 0d, false), 1f);
        uint vrun = view.GenerationOf(Guest);
        SquadNet.OnPenetrationReport = (peer, generation, body) => view.OnPenetrationReport(peer, generation, body);
        byte[] live2 = SquadPackets.PenetrationReportPacket(
            WithSlots(Guest, 19L, 14L, vrun, (1, 1111U, 7U, 10L, 5L), (2, 2222U, 9U, 9L, 9L)), vrun, SyncProtocol.Version);
        SquadNet.TryAccept(live2, (uint)live2.Length, Guest);
        SquadNet.Drain();
        SquadNet.OnPenetrationReport = null;

        CombatPlayer ownRow = Row(Guest2);                   // this machine's own row: nothing measured, nothing received
        List<CombatPlayer> drawn = view.Project(new List<CombatPlayer> { ownRow }, Guest2, false);
        CombatPlayer peer = Find(drawn, Guest);
        check(peer != null && peer.Total.PenetrationObserved
              && peer.Total.PenetrationHits == 19L && peer.Total.PenetrationPellets == 14L,
            "1.19.80/E3 project: the drawn row carries the row total its own machine stated");
        check(Slot(peer, 1, 1111U, 7U, out long ph, out long pp) && ph == 10L && pp == 5L
              && Slot(peer, 2, 2222U, 9U, out long sh2, out long sp2) && sh2 == 9L && sp2 == 9L,
            "1.19.80/E3 project: and each weapon keeps its own rate - the rifle 10/5, the pistol 9/9, neither folded into the other");
        check(!ownRow.Total.PenetrationObserved && Find(drawn, Guest2) != null && Find(drawn, Guest2).Total.PenetrationHits == 0L,
            "1.19.80/E3 project: this machine's own row was not written - a peer's total never stands in for a local measurement");
        check(!Slot(peer, 3, 0U, 0U, out _, out _) && !Slot(peer, 4, 0U, 0U, out _, out _),
            "1.19.80/E3 project: slots nobody stated stay absent - the projection invents no weapon to hang a pair on");

        // A later body that carries no slot (the peer swapped its primary): the slot table is rebuilt, so neither gun's
        // old rate survives, and the row total it did carry is kept.
        view.OnPenetrationReport(Guest, vrun, WithSlot(Guest, 21L, 16L, vrun, 1, 3333U, 8U, 12L, 6L));
        List<CombatPlayer> swapped = view.Project(new List<CombatPlayer> { Row(Guest2) }, Guest2, false);
        CombatPlayer afterSwap = Find(swapped, Guest);
        check(afterSwap != null && afterSwap.Total.PenetrationHits == 21L
              && !Slot(afterSwap, 1, 1111U, 7U, out _, out _) && !Slot(afterSwap, 1, 3333U, 8U, out _, out _),
            "1.19.80/E3 project: after a swap neither the old nor the unheld weapon shows a rate, while the total stays");

        view.ResetForExpedition();
        List<CombatPlayer> cleared = view.Project(new List<CombatPlayer> { Row(Guest2) }, Guest2, false);
        CombatPlayer afterReset = Find(cleared, Guest);
        check(afterReset == null || !afterReset.Total.PenetrationObserved,
            "1.19.80/E3 lifecycle: a new expedition leaves nothing of the pair behind on the next drawn row");
        W7InboxScenarios(check);
        W7RowIdentityScenarios(check);
        TickRoundTripScenarios(check);
    }

    // ---- W7 review: same-run cumulative pairs never regress in either coordinate; duplicates allocate nothing ----
    private static void W7InboxScenarios(Action<bool, string> check)
    {
        PenetrationReportInbox.SlotIdentity identity = Map(1U, 1111U, 7U);

        var slotBox = new PenetrationReportInbox();
        check(slotBox.NoteReceived(WithSlot(Guest, 9L, 6L, 3U, 1, 1111U, 7U, 5L, 3L), identity)
              && slotBox.TryGetSlot(Guest, 1, 1111U, 7U, out long sh0, out long sp0) && sh0 == 5L && sp0 == 3L,
            "1.19.80/W7 inbox: baseline slot pair 5/3 is taken for the row's own weapon identity");
        check(!slotBox.NoteReceived(WithSlot(Guest, 9L, 6L, 3U, 1, 1111U, 7U, 3L, 2L), identity)
              && slotBox.TryGetSlot(Guest, 1, 1111U, 7U, out long sh1, out long sp1) && sh1 == 5L && sp1 == 3L
              && slotBox.TryGet(Guest, out long th1, out long tp1) && th1 == 9L && tp1 == 6L,
            "1.19.80/W7 inbox: unchanged total 9/6 with the same identity's slot going back 5/3 -> 3/2 is refused whole; no old/new mix");
        check(!slotBox.NoteReceived(WithSlot(Guest, 9L, 6L, 3U, 1, 1111U, 7U, 6L, 2L), identity)
              && slotBox.TryGetSlot(Guest, 1, 1111U, 7U, out long sh2, out long sp2) && sh2 == 5L && sp2 == 3L,
            "1.19.80/W7 inbox: a slot pair with more hits but fewer pellets (6/2 vs 5/3) is refused whole as well");

        var totalBox = new PenetrationReportInbox();
        check(totalBox.NoteReceived(Pair(Guest, 9L, 6L, 3U), NoSlot),
            "1.19.80/W7 inbox: baseline total 9/6 is taken");
        check(!totalBox.NoteReceived(Pair(Guest, 8L, 7L, 3U), NoSlot)
              && totalBox.TryGet(Guest, out long th2, out long tp2) && th2 == 9L && tp2 == 6L,
            "1.19.80/W7 inbox: 9/6 -> 8/7 (hits fall, pellets rise) is refused rather than keeping 9 hits with 7 pellets");
        check(totalBox.NoteReceived(Pair(Guest, 10L, 7L, 3U), NoSlot)
              && totalBox.TryGet(Guest, out long th3, out long tp3) && th3 == 10L && tp3 == 7L,
            "1.19.80/W7 inbox: a total whose hits and pellets both move forward (9/6 -> 10/7) is taken");

        var duplicateBox = new PenetrationReportInbox();
        var duplicate = WithSlot(Guest, 9L, 6L, 3U, 1, 1111U, 7U, 5L, 3L);
        check(duplicateBox.NoteReceived(duplicate, identity)
              && !duplicateBox.NoteReceived(duplicate, identity)
              && duplicateBox.TryGet(Guest, out long dh, out long dp) && dh == 9L && dp == 6L
              && duplicateBox.TryGetSlot(Guest, 1, 1111U, 7U, out long dsh, out long dsp) && dsh == 5L && dsp == 3L,
            "1.19.80/W7 inbox: the identical report again is not accepted and changes nothing");
        for (int index = 0; index < 512; index++) duplicateBox.NoteReceived(duplicate, identity);
        const int Calls = 512;
        long before = GC.GetAllocatedBytesForCurrentThread();
        int accepted = 0;
        for (int index = 0; index < Calls; index++)
            if (duplicateBox.NoteReceived(duplicate, identity)) accepted++;
        long after = GC.GetAllocatedBytesForCurrentThread();
        check(accepted == 0 && after == before && duplicateBox.Count == 1,
            "1.19.80/W7 inbox: warmed duplicate reports with a reused identity delegate allocate no bytes (before="
                + before + ", after=" + after + ", accepted=" + accepted + ", calls=" + Calls + ")");

        // Legal cases remain allowed: a swap, clearing to unknown, and a new run resetting the cumulative pair.
        var lifecycleBox = new PenetrationReportInbox();
        check(lifecycleBox.NoteReceived(WithSlot(Guest, 9L, 6L, 1U, 1, 1111U, 7U, 5L, 3L), identity),
            "1.19.80/W7 lifecycle: run 1 baseline");
        check(lifecycleBox.NoteReceived(WithSlot(Guest, 10L, 7L, 1U, 1, 2222U, 9U, 6L, 4L), Map(1U, 2222U, 9U))
              && !lifecycleBox.TryGetSlot(Guest, 1, 1111U, 7U, out _, out _)
              && lifecycleBox.TryGetSlot(Guest, 1, 2222U, 9U, out long swapH, out long swapP) && swapH == 6L && swapP == 4L,
            "1.19.80/W7 lifecycle: a legal weapon swap in the same run changes identity and is accepted as a whole");
        check(lifecycleBox.NoteReceived(Pair(Guest, 11L, 8L, 1U), NoSlot)
              && lifecycleBox.TryGet(Guest, out long clearH, out long clearP) && clearH == 11L && clearP == 8L
              && !lifecycleBox.TryGetSlot(Guest, 1, 2222U, 9U, out _, out _),
            "1.19.80/W7 lifecycle: a later body that states no slot clears the old slot to unknown while its forward total stays");
        check(lifecycleBox.NoteReceived(WithSlot(Guest, 3L, 2L, 2U, 1, 1111U, 7U, 2L, 1L), identity)
              && lifecycleBox.TryGet(Guest, out long runH, out long runP) && runH == 3L && runP == 2L
              && lifecycleBox.TryGetSlot(Guest, 1, 1111U, 7U, out long runSH, out long runSP) && runSH == 2L && runSP == 1L,
            "1.19.80/W7 lifecycle: a new run resets the cumulative total and slot even when smaller");
    }

    // ---- W7 review: row identity comes from the sender's own direct same-run row, and gear category follows config ----
    private static void W7RowIdentityScenarios(Action<bool, string> check)
    {
        // The merged cache row carries the host's relayed old primary identity, while the guest's own direct row
        // holds no primary at all. The pair's slot may only be validated against that own direct same-run copy.
        SquadExchange view = Exchange(Guest2, false, (Host, true), (Guest, false));
        view.OnHello(Host, 1U, 1f, out _);
        view.OnHello(Guest, 1U, 1f, out _);
        uint hostRun = view.GenerationOf(Host);
        uint guestRun = view.GenerationOf(Guest);
        CombatPlayer relayedOld = Row(Guest);
        relayedOld.Weapon(1, 1111U, "OldRifle", 7U);
        view.OnSnapshot(Host, hostRun, SyncProtocol.Capture(relayedOld, 1, 2, 3, 4, 0d, false), 2f);
        CombatPlayer directNow = Row(Guest);
        view.OnSnapshot(Guest, guestRun, SyncProtocol.Capture(directNow, 1, 2, 3, 4, 0d, false), 2f);
        bool accepted = view.OnPenetrationReport(Guest, view.Generation,
            WithSlot(Guest, 9L, 6L, guestRun, 1, 1111U, 7U, 5L, 3L)).Accepted;
        check(accepted
              && view.PenetrationInbox.TryGet(Guest, out long mh, out long mp) && mh == 9L && mp == 6L
              && !view.PenetrationInbox.TryGetSlot(Guest, 1, 1111U, 7U, out _, out _),
            "1.19.80/W7 row identity: only the guest's own direct same-run row validates a slot; the host-relayed old primary identity in the merged cache row cannot");

        // Configured primary/special slots are 3 and 1, while class sits in 2: the gear category belongs to the
        // configured role, never to whether the slot number happens to be 1 or 2.
        SquadExchange hostX = Exchange(Host, true, (Host, true), (Guest, false));
        SquadExchange guestX = Exchange(Guest, false, (Guest, false), (Host, true));
        hostX.Configure(Host, 3, 1, 2, 4);
        guestX.Configure(Guest, 3, 1, 2, 4);
        WireTo(hostX, 1f); Deliver(SquadPackets.Hello(Guest, 1U, SyncProtocol.Version), Guest);
        WireTo(guestX, 1f); Deliver(SquadPackets.Hello(Host, 1U, SyncProtocol.Version), Host);
        CombatPlayer customGuest = Row(Guest);
        WeaponCombatStats gun3 = customGuest.Weapon(3, 1111U, "Rifle", 7U);
        WeaponCombatStats gun1 = customGuest.Weapon(1, 2222U, "Special", 9U);
        WeaponCombatStats tool2 = customGuest.Weapon(2, 3333U, "ClassTool", 55U);
        customGuest.RecordAccuracy(gun3, 4, 3, 1);
        customGuest.RecordAccuracy(gun1, 2, 2, 0);
        customGuest.RecordAccuracy(tool2, 1, 1, 0);
        gun3.Counters.AddPenetration(3L, 1L);
        gun1.Counters.AddPenetration(2L, 2L);
        tool2.Counters.AddPenetration(4L, 2L);
        customGuest.Total.AddPenetration(9L, 5L);
        _wireNow = 10f;
        List<SquadSend> customSends = guestX.Tick(_wireNow, new List<CombatPlayer> { customGuest });
        SquadSend customPair = FindPair(customSends, Host);
        check(customPair.Kind == SquadSendKind.PenetrationReport
              && customPair.Penetration.SlotCount == 3
              && customPair.Penetration.Slot1.Slot == 3 && customPair.Penetration.Slot1.WeaponId == 1111U
              && customPair.Penetration.Slot1.GearCategory == 7U
              && customPair.Penetration.Slot2.Slot == 1 && customPair.Penetration.Slot2.WeaponId == 2222U
              && customPair.Penetration.Slot2.GearCategory == 9U
              && customPair.Penetration.Slot3.Slot == 2 && customPair.Penetration.Slot3.WeaponId == 3333U
              && customPair.Penetration.Slot3.GearCategory == 0U,
            "1.19.80/W7 configured slots: primary=3 and special=1 carry their gear category while class=2 carries none (no slot<=2 hardcode)");
        SendAll(customSends, Guest, Host, hostX);
        CombatPlayer customShown = Find(hostX.Project(new List<CombatPlayer> { Row(Host) }, Host, true), Guest);
        check(customShown != null && customShown.Total.PenetrationObserved
              && customShown.Total.PenetrationHits == 9L && customShown.Total.PenetrationPellets == 5L
              && Slot(customShown, 3, 1111U, 7U, out long cph, out long cpp) && cph == 3L && cpp == 1L
              && Slot(customShown, 1, 2222U, 9U, out long csh, out long csp) && csh == 2L && csp == 2L,
            "1.19.80/W7 configured slots: the custom primary/special pairs are accepted against the guest's own row and projected");
    }

    // ---- W4: the real send order, and the cached row behind a pair ------------------------------------------
    //
    // The pair used to leave BEFORE the row it describes, so a receiver holding no cached row for that seat yet
    // refused it: the first round and the first round after a weapon swap dropped the pair. It was also taken when
    // the receiver held only the host's relayed copy of the row, or a copy from another run. What follows drives the
    // production `Tick` and delivers the packets in the exact order it returned them, through the real transport
    // (`TryAccept` + `Drain`), then reads the board through `Project` and prints the total and both weapons.
    private static void TickRoundTripScenarios(Action<bool, string> check)
    {
        SquadExchange host = Exchange(Host, true, (Host, true), (Guest, false));
        SquadExchange guest = Exchange(Guest, false, (Guest, false), (Host, true));
        WireTo(host, 1f); Deliver(SquadPackets.Hello(Guest, 1U, SyncProtocol.Version), Guest);
        WireTo(guest, 1f); Deliver(SquadPackets.Hello(Host, 1U, SyncProtocol.Version), Host);

        // Guest's measured row: primary rifle slot 1 (6/4 = 1.50x), special pistol slot 2 (2/2 = 1.00x), total 8/6.
        CombatPlayer guestRow = MeasuredGuest(1111U, 7U, 6L, 4L, 2222U, 9U, 2L, 2L, 8L, 6L);
        CombatPlayer hostRow = MeasuredHost(3333U, 7U, 4L, 2L);

        _wireNow = 10f;
        List<SquadSend> round1 = guest.Tick(_wireNow, new List<CombatPlayer> { guestRow });
        int snapshotAt = -1, pairAt = -1, pairs = 0;
        for (int index = 0; index < round1.Count; index++)
        {
            if (round1[index].Target != Host) continue;
            if (round1[index].Kind == SquadSendKind.Snapshot) snapshotAt = index;
            if (round1[index].Kind == SquadSendKind.PenetrationReport) { pairAt = index; pairs++; }
        }
        check(snapshotAt >= 0 && pairAt > snapshotAt && pairs == 1,
            "1.19.80/W4 send order: the ordinary row leaves before the pair, one pair per peer (snapshot=" + snapshotAt
                + ", pair=" + pairAt + ", pairs=" + pairs + ")");
        int delivered = SendAll(round1, Guest, Host, host);
        long h1 = 0L, p1 = 0L;
        bool held1 = host.PenetrationInbox.TryGet(Guest, out h1, out p1);
        check(delivered >= 2 && held1 && h1 == 8L && p1 == 6L,
            "1.19.80/W4 first round: delivered in Tick's own order the row lands first and the pair right after it (hits="
                + h1 + ", pellets=" + p1 + ", delivered=" + delivered + ")");
        CombatPlayer shown = Find(host.Project(new List<CombatPlayer> { hostRow }, Host, true), Guest);
        check(shown != null && shown.Total.PenetrationObserved && shown.Total.PenetrationHits == 8L
              && shown.Total.PenetrationPellets == 6L && CombatStatsFormatter.PenetrationText(shown.Total) == "1.33×",
            "1.19.80/W4 first round: the host's board shows the peer's total pair ("
                + (shown == null ? "no row" : CombatStatsFormatter.PenetrationText(shown.Total)) + ")");
        check(Slot(shown, 1, 1111U, 7U, out long ph1, out long pp1) && ph1 == 6L && pp1 == 4L
              && Slot(shown, 2, 2222U, 9U, out long sh1, out long sp1) && sh1 == 2L && sp1 == 2L,
            "1.19.80/W4 first round: and each weapon shows its own pair - rifle 6/4 and pistol 2/2");

        // Host -> Guest: HostRows first, the host's own pair after it, shown on the client's board.
        List<SquadSend> hostRound = host.Tick(_wireNow, new List<CombatPlayer> { hostRow });
        int hostRowAt = -1, hostPairAt = -1;
        for (int index = 0; index < hostRound.Count; index++)
        {
            if (hostRound[index].Target != Guest) continue;
            if (hostRound[index].Kind == SquadSendKind.Snapshot) hostRowAt = index;
            if (hostRound[index].Kind == SquadSendKind.PenetrationReport) hostPairAt = index;
        }
        check(hostRowAt >= 0 && hostPairAt > hostRowAt,
            "1.19.80/W4 host direction: the host's rows leave before its own pair (" + hostRowAt + " < " + hostPairAt + ")");
        SendAll(hostRound, Host, Guest, guest);
        CombatPlayer hostOnGuest = Find(guest.Project(new List<CombatPlayer> { guestRow }, Guest, false), Host);
        check(hostOnGuest != null && hostOnGuest.Total.PenetrationObserved && hostOnGuest.Total.PenetrationHits == 4L
              && hostOnGuest.Total.PenetrationPellets == 2L
              && Slot(hostOnGuest, 1, 3333U, 7U, out long hh, out long hp) && hh == 4L && hp == 2L,
            "1.19.80/W4 host direction: the client's board shows the host's total and primary pair ("
                + (hostOnGuest == null ? "no row" : CombatStatsFormatter.PenetrationText(hostOnGuest.Total)) + ")");

        // ---- weapon swap: the new row and the new pair travel together again ----------------------------------
        CombatPlayer swappedRow = MeasuredGuest(4444U, 7U, 4L, 2L, 2222U, 9U, 4L, 2L, 8L, 6L);
        _wireNow += 2f;
        List<SquadSend> swapSends = guest.Tick(_wireNow, new List<CombatPlayer> { swappedRow });
        int swapRowAt = -1, swapPairAt = -1;
        for (int index = 0; index < swapSends.Count; index++)
        {
            if (swapSends[index].Target != Host) continue;
            if (swapSends[index].Kind == SquadSendKind.Snapshot) swapRowAt = index;
            if (swapSends[index].Kind == SquadSendKind.PenetrationReport) swapPairAt = index;
        }
        check(swapRowAt >= 0 && swapPairAt > swapRowAt,
            "1.19.80/W4 swap: the new row is sent before the new pair (" + swapRowAt + " < " + swapPairAt + ")");
        SendAll(swapSends, Guest, Host, host);
        CombatPlayer afterSwap = Find(host.Project(new List<CombatPlayer> { hostRow }, Host, true), Guest);
        check(afterSwap != null && afterSwap.Total.PenetrationObserved && afterSwap.Total.PenetrationHits == 8L
              && afterSwap.Total.PenetrationPellets == 6L
              && Slot(afterSwap, 1, 4444U, 7U, out long swh, out long swp) && swh == 4L && swp == 2L
              && !Slot(afterSwap, 1, 1111U, 7U, out _, out _)
              && Slot(afterSwap, 2, 2222U, 9U, out long swsh, out long swsp) && swsh == 4L && swsp == 2L,
            "1.19.80/W4 swap: the pair follows the new weapon and the swapped-out weapon keeps nothing");

        // ---- wrong run: neither the envelope's run nor the body's run may land or overwrite --------------------
        WireTo(host, _wireNow);
        Deliver(SquadPackets.PenetrationReportPacket(Pair(Guest, 40L, 20L, host.GenerationOf(Guest)),
            host.Generation + 1U, SyncProtocol.Version), Guest);
        Deliver(SquadPackets.PenetrationReportPacket(Pair(Guest, 40L, 20L, host.GenerationOf(Guest) + 1U),
            host.Generation, SyncProtocol.Version), Guest);
        CombatPlayer afterWrongRun = Find(host.Project(new List<CombatPlayer> { hostRow }, Host, true), Guest);
        check(host.PenetrationInbox.TryGet(Guest, out long wh, out long wp) && wh == 8L && wp == 6L
              && afterWrongRun != null && Slot(afterWrongRun, 1, 4444U, 7U, out long wsh, out long wsp)
              && wsh == 4L && wsp == 2L,
            "1.19.80/W4 wrong run: neither a pair naming another envelope run nor one naming another body run lands or overwrites");

        // ---- a cached row alone is not proof: the host's relayed copy cannot back the peer's own pair ----------
        SquadExchange relayView = Exchange(Guest2, false, (Host, true), (Guest, false));
        WireTo(relayView, _wireNow);
        Deliver(SquadPackets.Hello(Host, 1U, SyncProtocol.Version), Host);
        Deliver(SquadPackets.Hello(Guest, 1U, SyncProtocol.Version), Guest);
        byte[] relayedCopy = SquadPackets.Snapshot(SyncProtocol.Capture(guestRow, 1, 2, 3, 4, 0d, false), 1U, SyncProtocol.Version);
        WireTo(relayView, _wireNow);
        Deliver(relayedCopy, Host);
        check(relayView.HasSnapshot(Guest),
            "1.19.80/W4 relay: the view holds the host's relayed copy of the guest's row");
        byte[] guestPair = SquadPackets.PenetrationReportPacket(
            WithSlots(Guest, 8L, 6L, 1U, (1, 1111U, 7U, 6L, 4L), (2, 2222U, 9U, 2L, 2L)), relayView.Generation, SyncProtocol.Version);
        WireTo(relayView, _wireNow);
        Deliver(guestPair, Guest);
        check(!relayView.PenetrationInbox.TryGet(Guest, out _, out _),
            "1.19.80/W4 relay: with only the host's relayed copy cached, the guest's own pair is refused - a relay is not the row the sender stated");
        WireTo(relayView, _wireNow);
        Deliver(SquadPackets.Snapshot(SyncProtocol.Capture(guestRow, 1, 2, 3, 4, 0d, false), 1U, SyncProtocol.Version), Guest);
        WireTo(relayView, _wireNow);
        Deliver(guestPair, Guest);
        CombatPlayer relayShown = Find(relayView.Project(new List<CombatPlayer>(), Guest2, false), Guest);
        check(relayShown != null && relayShown.Total.PenetrationObserved && relayShown.Total.PenetrationHits == 8L
              && relayShown.Total.PenetrationPellets == 6L
              && Slot(relayShown, 1, 1111U, 7U, out long rh, out long rp) && rh == 6L && rp == 4L,
            "1.19.80/W4 relay: once the sender's own direct row for that run is cached, the same pair is taken and shown ("
                + (relayShown == null ? "no row" : relayShown.Total.PenetrationHits + "/" + relayShown.Total.PenetrationPellets
                    + " observed=" + relayShown.Total.PenetrationObserved + " rowGen=" + relayView.GenerationOf(Guest))
                + ", inbox=" + relayView.PenetrationInbox.Count + ")");

        // ---- the peer actually advances a run: the pair of the run before is dropped, not printed beside it ---
        guest.ResetForExpedition();
        _wireNow += 2f;
        // The host's own counter did not move; its next greeting (the semi-annual hello the exchange sends while
        // unanswered, or any hello at all) is what tells the moved-on client which run the host is still in.
        WireTo(guest, _wireNow);
        Deliver(SquadPackets.Hello(Host, host.Generation, SyncProtocol.Version), Host);
        SendAll(host.Tick(_wireNow, new List<CombatPlayer> { hostRow }), Host, Guest, guest);
        CombatPlayer run2Row = MeasuredGuest(1111U, 7U, 3L, 1L, 2222U, 9U, 3L, 3L, 6L, 4L);
        List<SquadSend> run2Sends = guest.Tick(_wireNow, new List<CombatPlayer> { run2Row });
        int run2RowAt = -1, run2PairAt = -1;
        for (int index = 0; index < run2Sends.Count; index++)
        {
            if (run2Sends[index].Target != Host) continue;
            if (run2Sends[index].Kind == SquadSendKind.Snapshot) run2RowAt = index;
            if (run2Sends[index].Kind == SquadSendKind.PenetrationReport) run2PairAt = index;
        }
        check(run2RowAt >= 0 && run2PairAt > run2RowAt,
            "1.19.80/W4 generation change: the new run's row is sent before its pair (" + run2RowAt + " < " + run2PairAt + ")");
        SendOne(run2Sends[run2RowAt], Guest, host);
        CombatPlayer afterGenChange = Find(host.Project(new List<CombatPlayer> { hostRow }, Host, true), Guest);
        check(afterGenChange != null && !afterGenChange.Total.PenetrationObserved,
            "1.19.80/W4 generation change: confirming the peer's new run drops the pair of the run before");
        SendOne(run2Sends[run2PairAt], Guest, host);
        CombatPlayer afterRun2 = Find(host.Project(new List<CombatPlayer> { hostRow }, Host, true), Guest);
        check(afterRun2 != null && afterRun2.Total.PenetrationObserved && afterRun2.Total.PenetrationHits == 6L
              && afterRun2.Total.PenetrationPellets == 4L
              && Slot(afterRun2, 1, 1111U, 7U, out long r2h, out long r2p) && r2h == 3L && r2p == 1L
              && Slot(afterRun2, 2, 2222U, 9U, out long r2sh, out long r2sp) && r2sh == 3L && r2sp == 3L,
            "1.19.80/W4 generation change: and the new run's own pair is taken and shown");

        // ---- this machine moves a run as well (third expedition), then the seat leaves ------------------------
        host.ResetForExpedition();
        check(host.PenetrationInbox.Count == 0 && host.CachedRows == 0,
            "1.19.80/W4 new expedition: this machine's own new run drops the cached rows and the pairs with them");
        guest.ResetForExpedition();
        _wireNow += 2f;
        SendAll(host.Tick(_wireNow, new List<CombatPlayer> { hostRow }), Host, Guest, guest);
        CombatPlayer run3Row = MeasuredGuest(1111U, 7U, 5L, 2L, 2222U, 9U, 2L, 2L, 7L, 4L);
        SendAll(guest.Tick(_wireNow, new List<CombatPlayer> { run3Row }), Guest, Host, host);
        CombatPlayer afterRun3 = Find(host.Project(new List<CombatPlayer> { hostRow }, Host, true), Guest);
        check(host.Generation == 2u && host.GenerationOf(Guest) == 3u
              && afterRun3 != null && afterRun3.Total.PenetrationObserved && afterRun3.Total.PenetrationHits == 7L
              && afterRun3.Total.PenetrationPellets == 4L
              && Slot(afterRun3, 1, 1111U, 7U, out long r3h, out long r3p) && r3h == 5L && r3p == 2L,
            "1.19.80/W4 third expedition: the pair is taken again in the new runs (host run=" + host.Generation
                + ", peer run=" + host.GenerationOf(Guest) + ")");

        host.SetRoster(new List<SquadPeer> { new SquadPeer(Host, 0, true, false, true) }, true);
        check(host.PenetrationInbox.Count == 0 && !host.HasSnapshot(Guest)
              && Find(host.Project(new List<CombatPlayer> { hostRow }, Host, true), Guest) == null,
            "1.19.80/W4 leave: a seat that left the roster takes its cached row and its pair with it");
        host.SetRoster(new List<SquadPeer>
        {
            new SquadPeer(Host, 0, true, false, true),
            new SquadPeer(Guest, 1, false, false, false)
        }, true);
        WireTo(host, _wireNow);
        Deliver(guestPair, Guest);
        check(!host.PenetrationInbox.TryGet(Guest, out _, out _),
            "1.19.80/W4 leave-and-return: the departed seat's old packet is refused for the returned lookup");

        // ---- genuine rollback restart: the old pair goes, the new (lower) run's pair comes back, and an old
        //      greeting of the superseded run cannot overwrite the confirmed new counter --------------------------
        SquadExchange hostB = Exchange(Host, true, (Host, true), (Guest, false));
        SquadExchange guestB = Exchange(Guest, false, (Guest, false), (Host, true));
        WireTo(hostB, 1f); Deliver(SquadPackets.Hello(Guest, 1U, SyncProtocol.Version), Guest);
        WireTo(guestB, 1f); Deliver(SquadPackets.Hello(Host, 1U, SyncProtocol.Version), Host);
        CombatPlayer hostRowB = MeasuredHost(3333U, 7U, 4L, 2L);
        CombatPlayer guestRowB = MeasuredGuest(1111U, 7U, 3L, 1L, 2222U, 9U, 2L, 2L, 5L, 3L);
        _wireNow = 10f;
        SendAll(guestB.Tick(_wireNow, new List<CombatPlayer> { guestRowB }), Guest, Host, hostB);
        // The peer moves on to runs 2 and 3, so the counter this machine confirmed is 3.
        for (int run = 2; run <= 3; run++)
        {
            guestB.ResetForExpedition();
            _wireNow += 2f;
            WireTo(guestB, _wireNow);
            Deliver(SquadPackets.Hello(Host, hostB.Generation, SyncProtocol.Version), Host);
            SendAll(hostB.Tick(_wireNow, new List<CombatPlayer> { hostRowB }), Host, Guest, guestB);
            CombatPlayer next = MeasuredGuest(1111U, 7U, 2L + run, run, 2222U, 9U, 2L, 2L, 4L + run, 2L + run);
            SendAll(guestB.Tick(_wireNow, new List<CombatPlayer> { next }), Guest, Host, hostB);
        }
        long bh = 0L, bp = 0L;
        bool heldB = hostB.PenetrationInbox.TryGet(Guest, out bh, out bp);
        check(hostB.FigureAnchorOf(Guest) == 3u && hostB.GenerationOf(Guest) == 3u && heldB && bh == 7L && bp == 5L,
            "1.19.80/W4 rollback setup: the host holds the peer at run 3 with its pair (anchor="
                + hostB.FigureAnchorOf(Guest) + ", hits=" + bh + ", pellets=" + bp + ")");
        // A genuine restart: the counter begins at 1 again, with its own new row and its own new pair (4/2).
        SquadExchange restarted = Exchange(Guest, false, (Host, true));
        _wireNow += 2f;
        WireTo(restarted, _wireNow);
        Deliver(SquadPackets.Hello(Host, 1U, SyncProtocol.Version), Host);
        CombatPlayer restartedRow = MeasuredGuest(5555U, 7U, 4L, 2L, 2222U, 9U, 2L, 2L, 4L, 2L);
        int recoveredAt = -1;
        for (int attempt = 0; attempt < HandshakePolicy.StaleRepeats && recoveredAt < 0; attempt++)
        {
            _wireNow += 2f;
            List<SquadSend> sends = restarted.Tick(_wireNow, new List<CombatPlayer> { restartedRow });
            for (int index = 0; index < sends.Count; index++)
            {
                if (sends[index].Target != Host) continue;
                SendOne(sends[index], Guest, hostB);
            }
            if (hostB.GenerationOf(Guest) == 1u
                && hostB.PenetrationInbox.TryGet(Guest, out long ah, out long ap) && ah == 4L && ap == 2L)
                recoveredAt = attempt + 1;
        }
        check(recoveredAt == HandshakePolicy.StaleRepeats && hostB.GenerationOf(Guest) == 1u
              && hostB.FigureAnchorOf(Guest) == 1u,
            "1.19.80/W4 rollback: the restarted peer's lower run is adopted on insistence (attempt=" + recoveredAt
                + ", run=" + hostB.GenerationOf(Guest) + ")");
        CombatPlayer afterRollback = Find(hostB.Project(new List<CombatPlayer> { hostRowB }, Host, true), Guest);
        check(afterRollback != null && afterRollback.Total.PenetrationObserved && afterRollback.Total.PenetrationHits == 4L
              && afterRollback.Total.PenetrationPellets == 2L
              && Slot(afterRollback, 1, 5555U, 7U, out long rbh, out long rbp) && rbh == 4L && rbp == 2L
              && !Slot(afterRollback, 1, 1111U, 7U, out _, out _),
            "1.19.80/W4 rollback: the lower run's own pair is shown after a genuine restart - the old higher run's pair is gone");
        // An old greeting of the superseded run (its number is numerically above the new one) must not reset the
        // confirmed new counter, and its old row and old pair cannot flip the peer back either.
        byte[] oldRow = SquadPackets.Snapshot(SyncProtocol.Capture(guestRowB, 1, 2, 3, 4, 0d, false), 3U, SyncProtocol.Version);
        WireTo(hostB, _wireNow);
        Deliver(SquadPackets.Hello(Guest, 3U, SyncProtocol.Version), Guest);
        WireTo(hostB, _wireNow);
        Deliver(oldRow, Guest);
        WireTo(hostB, _wireNow);
        Deliver(SquadPackets.PenetrationReportPacket(Pair(Guest, 70L, 10L, 3U), hostB.Generation, SyncProtocol.Version), Guest);
        CombatPlayer afterOld = Find(hostB.Project(new List<CombatPlayer> { hostRowB }, Host, true), Guest);
        check(hostB.GenerationOf(Guest) == 1u && hostB.FigureAnchorOf(Guest) == 1u && hostB.CachedRows == 1
              && hostB.PenetrationInbox.TryGet(Guest, out long oh, out long op) && oh == 4L && op == 2L
              && afterOld != null && afterOld.Total.PenetrationObserved && afterOld.Total.PenetrationHits == 4L
              && afterOld.Total.PenetrationPellets == 2L,
            "1.19.80/W4 rollback: the old greeting, old row and old pair of the superseded run are refused and the confirmed new run stands");

        SquadNet.OnHello = null;
        SquadNet.OnSnapshot = null;
        SquadNet.OnSupplyKinds = null;
        SquadNet.OnMedicalReceipt = null;
        SquadNet.OnScanRoundEstimate = null;
        SquadNet.OnPenetrationReport = null;
        SquadNet.OnProtocolMismatch = null;
        SquadNet.LocalEpoch = null;
        SquadNet.Drain();
    }

    private static float _wireNow;

    private static void WireTo(SquadExchange exchange, float now)
    {
        _wireNow = now;
        SquadNet.OnHello = (sender, generation, owner) => exchange.OnHello(sender, generation, _wireNow, out _);
        SquadNet.OnSnapshot = (sender, generation, snapshot) => exchange.OnSnapshot(sender, generation, snapshot, _wireNow);
        SquadNet.OnSupplyKinds = (sender, generation, kinds) => exchange.OnSupplyKinds(sender, generation, kinds, _wireNow);
        SquadNet.OnMedicalReceipt = (sender, generation, receipt) => exchange.OnMedicalReceipt(sender, generation, receipt, _wireNow);
        SquadNet.OnScanRoundEstimate = (sender, generation, estimate) => exchange.OnScanRoundEstimate(sender, generation, estimate, _wireNow);
        SquadNet.OnProtocolMismatch = (sender, version) => exchange.OnPeerIncompatible(sender);
        SquadNet.OnPenetrationReport = (sender, generation, report) => exchange.OnPenetrationReport(sender, generation, report);
        SquadNet.LocalEpoch = () => exchange.Generation;
    }

    private static void Deliver(byte[] packet, ulong sender)
    {
        SquadNet.TryAccept(packet, (uint)packet.Length, sender);
        SquadNet.Drain();
    }

    private static byte[] Encode(SquadSend send, ulong sender)
    {
        switch (send.Kind)
        {
            case SquadSendKind.Hello: return SquadPackets.Hello(sender, send.Generation, SyncProtocol.Version);
            case SquadSendKind.Snapshot: return SquadPackets.Snapshot(send.Snapshot, send.Generation, SyncProtocol.Version);
            case SquadSendKind.SupplyKinds: return SquadPackets.SupplyKinds(send.Kinds, send.Generation, SyncProtocol.Version);
            case SquadSendKind.PenetrationReport: return SquadPackets.PenetrationReportPacket(send.Penetration, send.Generation, SyncProtocol.Version);
            default: return null;
        }
    }

    private static bool SendOne(SquadSend send, ulong sender, SquadExchange receiver)
    {
        byte[] packet = Encode(send, sender);
        if (packet == null) return false;
        WireTo(receiver, _wireNow);
        Deliver(packet, sender);
        return true;
    }

    private static int SendAll(List<SquadSend> sends, ulong sender, ulong target, SquadExchange receiver)
    {
        int delivered = 0;
        for (int index = 0; sends != null && index < sends.Count; index++)
        {
            if (sends[index].Target != target) continue;
            if (SendOne(sends[index], sender, receiver)) delivered++;
        }
        return delivered;
    }

    private static CombatPlayer MeasuredGuest(uint primaryId, uint primaryGear, long primaryHits, long primaryPellets,
        uint secondaryId, uint secondaryGear, long secondaryHits, long secondaryPellets, long totalHits, long totalPellets)
    {
        var row = Row(Guest);
        WeaponCombatStats primary = row.Weapon(1, primaryId, "Rifle", primaryGear);
        WeaponCombatStats secondary = row.Weapon(2, secondaryId, "Special", secondaryGear);
        row.RecordAccuracy(primary, 4, 3, 1);
        row.RecordAccuracy(secondary, 2, 2, 0);
        primary.Counters.AddPenetration(primaryHits, primaryPellets);
        secondary.Counters.AddPenetration(secondaryHits, secondaryPellets);
        row.Total.AddPenetration(totalHits, totalPellets);
        return row;
    }

    private static CombatPlayer MeasuredHost(uint primaryId, uint primaryGear, long hits, long pellets)
    {
        var row = Row(Host);
        WeaponCombatStats primary = row.Weapon(1, primaryId, "Rifle", primaryGear);
        row.RecordAccuracy(primary, 2, 2, 0);
        primary.Counters.AddPenetration(hits, pellets);
        row.Total.AddPenetration(hits, pellets);
        return row;
    }

    private static PenetrationReport Pair(ulong owner, long hits, long pellets, uint run)
        => new PenetrationReport { Owner = owner, Hits = hits, Pellets = pellets, SenderRun = run, Observed = 1 };

    // A row total plus one weapon pair in slot 1: the shape the sender mints for a player who fired a gun.
    private static PenetrationReport WithSlot(ulong owner, long hits, long pellets, uint run,
        byte slot, uint weaponId, uint gearCategory, long slotHits, long slotPellets)
    {
        var report = Pair(owner, hits, pellets, run);
        report.SlotCount = 1;
        report.Slot1 = new PenetrationSlot
        {
            Slot = slot, Observed = 1, WeaponId = weaponId, GearCategory = gearCategory,
            Hits = slotHits, Pellets = slotPellets,
        };
        return report;
    }

    // "This row holds nothing anywhere" - the identity a total-only body is judged against.
    private static readonly PenetrationReportInbox.SlotIdentity NoSlot =
        (byte slot, out uint weaponId, out uint gearCategory) => { weaponId = 0U; gearCategory = 0U; return false; };

    // "This row holds that one weapon in that one slot", which is what the exchange asks the cached row for.
    private static PenetrationReportInbox.SlotIdentity Map(uint slot, uint weaponId, uint gearCategory)
        => (byte asked, out uint id, out uint gear) =>
        {
            id = weaponId;
            gear = gearCategory;
            return asked == (byte)slot;
        };

    // A body carrying two weapon pairs - the shape a player who fired both a rifle and a pistol mints.
    private static PenetrationReport WithSlots(ulong owner, long hits, long pellets, uint run,
        (byte Slot, uint Id, uint Gear, long Hits, long Pellets) a, (byte Slot, uint Id, uint Gear, long Hits, long Pellets) b)
    {
        var report = Pair(owner, hits, pellets, run);
        report.SlotCount = 2;
        report.Slot1 = new PenetrationSlot { Slot = a.Slot, Observed = 1, WeaponId = a.Id, GearCategory = a.Gear, Hits = a.Hits, Pellets = a.Pellets };
        report.Slot2 = new PenetrationSlot { Slot = b.Slot, Observed = 1, WeaponId = b.Id, GearCategory = b.Gear, Hits = b.Hits, Pellets = b.Pellets };
        return report;
    }

    // The pair one *drawn* row prints for one weapon, through the same reader the HUD would use.
    private static bool Slot(CombatPlayer row, byte slot, uint weaponId, uint gearCategory, out long hits, out long pellets)
    {
        hits = 0L;
        pellets = 0L;
        if (row == null) return false;
        foreach (WeaponCombatStats weapon in row.Weapons)
        {
            if (weapon.Slot != slot) continue;
            if (weapon.ArchetypeId != weaponId || weapon.GearCategoryId != gearCategory) continue;
            hits = weapon.Counters.PenetrationHits;
            pellets = weapon.Counters.PenetrationPellets;
            return weapon.Counters.PenetrationObserved && pellets > 0L;
        }
        return false;
    }

    private static CombatPlayer Find(List<CombatPlayer> rows, ulong lookup)
    {
        for (int index = 0; rows != null && index < rows.Count; index++)
            if (rows[index] != null && rows[index].Lookup == lookup) return rows[index];
        return null;
    }

    private static SquadExchange Exchange(ulong local, bool localIsMaster, params (ulong Lookup, bool IsMaster)[] peers)
    {
        var roster = new List<SquadPeer>();
        for (int index = 0; index < peers.Length; index++)
            roster.Add(new SquadPeer(peers[index].Lookup, index, peers[index].Lookup == local, false, peers[index].IsMaster));
        var exchange = new SquadExchange();
        exchange.Configure(local, 1, 2, 3, 4);
        exchange.SetRoster(roster, localIsMaster);
        return exchange;
    }

    private static CombatPlayer Row(ulong lookup) => new CombatPlayer(lookup) { Name = "Seat" };

    private static bool HasPair(List<SquadSend> sends, ulong target) => FindPair(sends, target).Penetration.Owner != 0UL;

    private static SquadSend FindPair(List<SquadSend> sends, ulong target)
    {
        for (int index = 0; sends != null && index < sends.Count; index++)
            if (sends[index].Kind == SquadSendKind.PenetrationReport && sends[index].Target == target) return sends[index];
        return default;
    }
}
