using System.IO;
using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

// 1.19.80: a packet minted in one expedition of this machine must never be read as belonging to the next one.
//
// The shape the suite never had: this machine as one client, a *real host* named by the roster that runs no build and
// therefore never answers (the seat every squad whose host has no plugin carries), and the other player as a second
// client whose packets reach this machine directly - and through the real transport queue (`SquadNet.TryAccept` ->
// `Drain`). The two machines count their own expeditions, so nothing here compares their counters: a peer in its own
// run 1 is a perfectly legal peer of a machine in run 2, and the acceptance below has to keep taking that.
//
// What it asserts is the negative: once this machine has moved to a new run, a row, a split or a hello minted in the
// run that just ended is refused - as the first packet after the reset, after six refusals spread over more than the
// released three seconds, when it was already queued before the reset, and when it is interleaved with packets of the
// current run. It also asserts the two ways that must keep working: a peer that had already moved on before this
// machine did, and the same figures arriving minted in the new run.
//
// Time is the suite's, not the wall clock's: `At` moves it, so "after three seconds" is a fact the assertions can state
// instead of an assumption the fixed `1f` used to hide.
internal static class CrossRunScenarios
{
    private const ulong Local = 0xA1UL;   // this machine (client)
    private const ulong PeerB = 0xB2UL;  // the other client
    private const ulong PeerC = 0xC3UL;  // a third seat that joins later
    private const ulong Host = 0xD4UL;   // the vanilla host: named by the roster, runs no build, never answers

    // The clock every handler is handed. Moved by `At`, so a refusal can be shown to survive the grace the released
    // recovery path allows (`HandshakePolicy.StaleGraceSeconds`).
    private static float _now = 1f;

    internal static void RunInto(Action<bool, string> check)
    {
        At(1f);

        // ---- 1. the squad: two clients and a host that never answers ----
        Squad squad = Squad.Of(Local, Host, PeerB);
        SquadExchange x = squad.Exchange;
        check(x.Generation == 1u && x.Roster.Count == 3 && squad.IsClient,
            "the squad is this machine and one other client behind a named host (roster=" + x.Roster.Count
            + ", local run=" + x.Generation + ")");
        Deliver(SquadPackets.Hello(PeerB, 1, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.SupplyKinds(SplitOf(PeerB, 5, 3, 0, 2), 1, SyncProtocol.Version), PeerB);
        check(x.CachedRows == 1, "the peer's run-1 row is cached while this machine is in run 1");
        check(x.GenerationOf(Host) == 0u && !x.HasSnapshot(Host),
            "the named vanilla host answers nothing and nothing is attributed to it (run=" + x.GenerationOf(Host) + ")");
        CombatPlayer seen = Find(Project(squad, PeerB), PeerB);
        check(seen != null && Math.Abs(seen.Total.EnemyDamage - 500.0) < 0.01
              && seen.Impact.SelfToolUses == 0 && seen.Impact.SelfMedicalUses == 2,
            "and the projection shows its damage and the pack kinds its split filled in, as the recorded round did");

        // ---- 2. lobby, then a new expedition ----
        squad.Reset();
        check(x.Generation == 2u && x.CachedRows == 0, "the reset moved this machine to run 2 and dropped the cached row");

        // ---- 3. the late packets of the run that just ended ----
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        check(x.CachedRows == 0, "a row minted in the previous run is refused as the first packet after the reset");
        check(Find(Project(squad, PeerB), PeerB) == null, "and the new run's projection has no row for that peer");
        int hellos = 0;
        for (int i = 0; i < 12; i++) if (x.OnHello(PeerB, 1, 1f + i * 0.1f, out _).Accepted) hellos++;
        // A hello carries no figures: it may keep the peer reachable for the receipts and the scan grouping, but it must not
        // re-anchor the note that decides whether rows are taken.
        check(x.FigureAnchorOf(PeerB) == 1u, "12 hellos of the previous run leave the figure anchor where it was (highest="
            + x.FigureAnchorOf(PeerB) + ", accepted as association=" + hellos + ")");
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        check(x.CachedRows == 0, "and the row behind those hellos is still refused (" + x.CachedRows + " cached)");

        // ---- 4. the split of the run that just ended: the door's own answer, and the queue's ----
        // A split writes no row of its own, so `CachedRows` alone cannot say whether it was refused: the decision is asked
        // directly here, and then the same packet is put through the real queue to show nothing lands behind it either.
        SquadDecision splitRefusal = x.OnSupplyKinds(PeerB, 1, SplitOf(PeerB, 5, 3, 0, 2), _now);
        check(!splitRefusal.Accepted,
            "the door refuses the previous run's split outright, and says so: " + splitRefusal.Reason);
        Deliver(SquadPackets.SupplyKinds(SplitOf(PeerB, 5, 3, 0, 2), 1, SyncProtocol.Version), PeerB);
        check(x.CachedRows == 0, "the same split through the queue adds no row either (" + x.CachedRows + " cached)");

        // ---- 5. more than three seconds, and more than three packets ----
        // The released recovery path is "the sender insists for `StaleRepeats` packets or `StaleGraceSeconds`". Both are
        // crossed here on purpose, with the clock actually moved: a packet of the run this machine left has to stay
        // refused after them, which a fixed `now` could not show.
        float began = _now;
        for (int i = 0; i < 6; i++)
        {
            At(began + 0.7f * (i + 1));
            Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        }
        check(_now - began >= HandshakePolicy.StaleGraceSeconds && x.CachedRows == 0,
            "six packets over " + (_now - began).ToString("0.0") + " s (the released grace is "
            + HandshakePolicy.StaleGraceSeconds.ToString("0") + " s) leave the previous run's row refused");
        check(x.FigureAnchorOf(PeerB) == 1u, "and no refusal moved the anchor (anchor=" + x.FigureAnchorOf(PeerB) + ")");

        // ---- 6. the peer's own new run, and the old row interleaved with it ----
        check(x.OnHello(PeerB, 2, _now, out _).Accepted, "the peer's own new run is taken when it really appears");
        check(x.GenerationOf(PeerB) == 2u, "the peer's own new run is adopted when it really appears");
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 120.0, 5, 3, 9, 9, kindsKnown: false), 2, SyncProtocol.Version), PeerB);
        check(x.CachedRows == 1, "a row of the peer's new run is accepted");
        Deliver(SquadPackets.SupplyKinds(SplitOf(PeerB, 5, 3, 0, 2), 2, SyncProtocol.Version), PeerB);
        CombatPlayer current = Find(Project(squad, PeerB), PeerB);
        check(current != null && current.Impact.SelfToolUses == 0 && current.Impact.SelfMedicalUses == 2,
            "the same numbers minted in the new run are taken, and that split fills the row in (tool="
            + (current == null ? "no row" : current.Impact.SelfToolUses.ToString()) + ", medical="
            + (current == null ? "no row" : current.Impact.SelfMedicalUses.ToString()) + ")");
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        CombatPlayer interleaved = Find(Project(squad, PeerB), PeerB);
        check(x.CachedRows == 1 && interleaved != null && Math.Abs(interleaved.Total.EnemyDamage - 120.0) < 0.01,
            "and the old row interleaved with it does not overwrite the current one: "
            + (interleaved == null ? "no row" : interleaved.Total.EnemyDamage.ToString("0.0")));

        // ---- 7. already queued before the reset, from a sender never seen before ----
        // Isolates the queue's own fence from everything the handshake knows: this peer has no counter here at all, so
        // only the run the queue recorded can refuse its packet - and a packet minted after the move has to arrive.
        Squad queued = Squad.Of(Local, Host, PeerB, PeerC);
        Deliver(SquadPackets.Hello(PeerB, 1, SyncProtocol.Version), PeerB);
        byte[] parked = SquadPackets.Snapshot(RowOf(PeerC, 777.0, 0, 0, 0, 0), 1, SyncProtocol.Version);
        check(SquadNet.TryAccept(parked, (uint)parked.Length, PeerC), "a packet from a never-seen peer is queued while this machine is still in run 1");
        queued.Reset();
        SquadNet.Drain();
        check(queued.Exchange.CachedRows == 0 && queued.Exchange.FigureAnchorOf(PeerC) == 0u
              && queued.Exchange.GenerationOf(PeerC) == 0u,
            "it does not land after the reset, and the sender is still unknown here (cached="
            + queued.Exchange.CachedRows + ", anchor=" + queued.Exchange.FigureAnchorOf(PeerC) + ")");
        Deliver(SquadPackets.Snapshot(RowOf(PeerC, 90.0, 0, 0, 0, 0), 1, SyncProtocol.Version), PeerC);
        check(queued.Exchange.CachedRows == 1, "while the same peer's packet minted after the move is delivered ("
            + queued.Exchange.CachedRows + " cached)");

        // ---- 8. counters are per machine: a never-seen peer with a lower number is legal ----
        Squad legal = Squad.Of(Local, Host, PeerB);
        legal.Reset();
        Deliver(SquadPackets.Hello(PeerB, 1, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 120.0, 1, 1, 0, 0), 1, SyncProtocol.Version), PeerB);
        check(legal.Exchange.CachedRows == 1 && legal.Exchange.Generation == 2u && legal.Exchange.GenerationOf(PeerB) == 1u,
            "a peer in its own run 1 is accepted while this machine is in run 2 (local=" + legal.Exchange.Generation
            + ", peer=" + legal.Exchange.GenerationOf(PeerB) + ")");

        // ---- 9. a seat that joins mid-run, and a momentary empty roster ----
        Squad join = Squad.Of(Local, 0UL, PeerB);
        Deliver(SquadPackets.Hello(PeerB, 3, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 50.0, 1, 1, 0, 0), 3, SyncProtocol.Version), PeerB);
        join.Seat(PeerB, PeerC);
        Deliver(SquadPackets.Hello(PeerC, 9, SyncProtocol.Version), PeerC);
        Deliver(SquadPackets.Snapshot(RowOf(PeerC, 90.0, 2, 2, 0, 0), 9, SyncProtocol.Version), PeerC);
        check(join.Exchange.CachedRows == 2, "a seat that joins mid-run with its own counter is accepted ("
            + join.Exchange.CachedRows + " rows)");
        join.Exchange.SetRoster(Array.Empty<SquadPeer>(), false);   // the frame whose slot list cannot be read
        join.Seat(PeerB, PeerC);
        check(join.Exchange.CachedRows == 2, "an unreadable frame and the same roster back again drop nothing");
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 60.0, 2, 2, 0, 0), 3, SyncProtocol.Version), PeerB);
        check(join.Exchange.CachedRows == 2, "and a same-run row from that peer is still taken");

        // ---- 10. migration: a change of authority is not a change of expedition ----
        Squad mig = Squad.Of(Local, 0UL, PeerB);
        Deliver(SquadPackets.Hello(PeerB, 4, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 70.0, 1, 1, 0, 0), 4, SyncProtocol.Version), PeerB);
        mig.Master = PeerB;   // PeerB now runs the session
        mig.Seat(PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 80.0, 2, 2, 0, 0), 4, SyncProtocol.Version), PeerB);
        CombatPlayer after = Find(Project(mig, PeerB), PeerB);
        check(mig.Exchange.CachedRows == 1 && after != null && Math.Abs(after.Total.EnemyDamage - 80.0) < 0.01,
            "a legitimate row of the same run is still taken after the host changed hands");

        // ---- 11. a genuine restart inside this run still recovers ----
        Squad restart = Squad.Of(Local, 0UL, PeerB);
        Deliver(SquadPackets.Hello(PeerB, 6, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 40.0, 1, 1, 0, 0), 6, SyncProtocol.Version), PeerB);
        int accepted = 0;
        for (int i = 0; i < 4; i++)
            accepted += restart.Exchange.OnHello(PeerB, 1, _now + i, out _).Accepted ? 1 : 0;
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 10.0, 1, 1, 0, 0), 1, SyncProtocol.Version), PeerB);
        check(accepted > 0 && restart.Exchange.GenerationOf(PeerB) == 1u,
            "a peer that restarted *inside* this run is taken at its word again (" + accepted + " hello(s), run="
            + restart.Exchange.GenerationOf(PeerB) + ")");
        check(restart.Exchange.CachedRows == 1, "and its pre-restart row was cleared before the new one landed");

        // ---- 12. the two packet kinds of 1.19.77/1.19.78, across the reset ----
        // PeerB really is the host here, because a grouping about another player is only taken from the roster's host.
        Squad kinds = Squad.Of(Local, PeerB, PeerC);
        Deliver(SquadPackets.Hello(PeerB, 1, SyncProtocol.Version), PeerB);
        var receipt = new MedicalReceipt { Giver = PeerB, Recipient = Local, Count = 2 };
        // Minted in run 1, and re-delivered after the reset as *these bytes*: an envelope rebuilt after the move would
        // carry the new run and prove nothing about a packet that was already in flight.
        byte[] receiptBytes = SquadPackets.MedicalReceiptPacket(receipt, kinds.Exchange.Generation, SyncProtocol.Version);
        var estimate = new ScanRoundEstimate { Owner = PeerC, Rounds = 3, SenderRun = 1 };
        byte[] estimateBytes = SquadPackets.ScanRoundEstimatePacket(estimate, kinds.Exchange.Generation, SyncProtocol.Version);
        Deliver(receiptBytes, PeerB);
        Deliver(estimateBytes, PeerB);
        check(kinds.Exchange.ReceivedReceipts == 2 && kinds.Exchange.ScanEstimateInbox.Count == 1,
            "the receipt and the grouping of this run are taken: receipts=" + kinds.Exchange.ReceivedReceipts
            + ", groupings=" + kinds.Exchange.ScanEstimateInbox.Count);
        kinds.Reset();
        Deliver(receiptBytes, PeerB);
        Deliver(estimateBytes, PeerB);
        check(kinds.Exchange.ReceivedReceipts == 0 && kinds.Exchange.ScanEstimateInbox.Count == 0,
            "the very bytes minted before the reset are refused after it: receipts=" + kinds.Exchange.ReceivedReceipts
            + ", groupings=" + kinds.Exchange.ScanEstimateInbox.Count);
        // And the door is not bricked: the same two packets minted in the run this machine is in are taken.
        Deliver(SquadPackets.Hello(PeerB, 2, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.MedicalReceiptPacket(receipt, kinds.Exchange.Generation, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.ScanRoundEstimatePacket(
            new ScanRoundEstimate { Owner = PeerC, Rounds = 4, SenderRun = 2 }, kinds.Exchange.Generation, SyncProtocol.Version), PeerB);
        check(kinds.Exchange.ReceivedReceipts == 2 && kinds.Exchange.ScanEstimateInbox.Count == 1,
            "while the same two packets minted in this run are taken: receipts=" + kinds.Exchange.ReceivedReceipts
            + ", groupings=" + kinds.Exchange.ScanEstimateInbox.Count);

        // ---- 13. the peer that moved on before this machine did ----
        // The host leaves for a new expedition first, this machine follows: the counter this machine holds was watched
        // moving, so the equal number that arrives after the reset is that peer's *current* run, not a straggler.
        Squad early = Squad.Of(Local, Host, PeerB);
        Deliver(SquadPackets.Hello(PeerB, 1, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 300.0, 1, 1, 0, 0), 1, SyncProtocol.Version), PeerB);
        check(early.Exchange.OnHello(PeerB, 2, _now, out _).Accepted,
            "the peer's own new run is taken while this machine is still in the one before it");
        early.Reset();
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 30.0, 1, 1, 0, 0), 2, SyncProtocol.Version), PeerB);
        CombatPlayer moved = Find(Project(early, PeerB), PeerB);
        check(early.Exchange.CachedRows == 1 && moved != null && Math.Abs(moved.Total.EnemyDamage - 30.0) < 0.01,
            "and its packet after the reset is not mistaken for the run this machine left: "
            + (moved == null ? "no row" : moved.Total.EnemyDamage.ToString("0.0")));
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 300.0, 1, 1, 0, 0), 1, SyncProtocol.Version), PeerB);
        CombatPlayer stale = Find(Project(early, PeerB), PeerB);
        check(stale != null && Math.Abs(stale.Total.EnemyDamage - 30.0) < 0.01,
            "while the run it left is still refused by that same peer");

        // ---- 14. the number of the run this machine left, insisted on inside the new one ----
        // The note about a sender holds one number, and a later run overwrites it. That is not the same as forgetting the
        // run before: the released recovery path believes a number after `StaleRepeats` packets or `StaleGraceSeconds`,
        // and a straggler that keeps insisting could walk straight back through it and take the current row with it.
        // What is watched here is the counter already confirmed for that peer and the row the current run holds.
        Squad insist = Squad.Of(Local, Host, PeerB);
        Deliver(SquadPackets.Hello(PeerB, 1, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        insist.Reset();
        Deliver(SquadPackets.Hello(PeerB, 2, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 120.0, 5, 3, 9, 9), 2, SyncProtocol.Version), PeerB);
        float insistFrom = _now;
        for (int i = 0; i < 12; i++)
        {
            At(insistFrom + 0.35f * (i + 1));
            Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        }
        CombatPlayer kept = Find(Project(insist, PeerB), PeerB);
        check(_now - insistFrom > HandshakePolicy.StaleGraceSeconds && insist.Exchange.GenerationOf(PeerB) == 2u
              && kept != null && Math.Abs(kept.Total.EnemyDamage - 120.0) < 0.01,
            "12 packets of the run this machine left, spread over " + (_now - insistFrom).ToString("0.0")
            + " s, change neither the counter confirmed for that peer nor the current row (run="
            + insist.Exchange.GenerationOf(PeerB) + ", damage="
            + (kept == null ? "no row" : kept.Total.EnemyDamage.ToString("0.0")) + ")");
        // A frame whose slot list cannot be read, and a change of hands, are not a new expedition either: neither may
        // re-open the number the run this machine left used.
        insist.Exchange.SetRoster(Array.Empty<SquadPeer>(), false);
        insist.Seat();
        insist.Master = PeerB;
        insist.Seat();
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 120.0, 5, 3, 9, 9), 2, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        CombatPlayer held = Find(Project(insist, PeerB), PeerB);
        check(insist.Exchange.GenerationOf(PeerB) == 2u && insist.Exchange.CachedRows == 1
              && held != null && Math.Abs(held.Total.EnemyDamage - 120.0) < 0.01,
            "and an unreadable roster frame or a change of host does not re-open it: its own run is still taken, the"
            + " old number still is not (run=" + insist.Exchange.GenerationOf(PeerB) + ", cached="
            + insist.Exchange.CachedRows + ")");

        // ---- 15. the queue records the run before it decodes anything ----
        // A reset cannot run inside one receive call, but reading the run at the end of the call is a promise the
        // transport does not have to keep: what the fence needs is the run the packet was *received* in.
        string net = Source("SquadNet.cs");
        int rawEntry = net.IndexOf("internal static bool TryAccept(", StringComparison.Ordinal);
        int apiEntry = net.IndexOf("internal static bool TryAcceptApiPayload(", StringComparison.Ordinal);
        int rawEpoch = rawEntry < 0 ? -1 : net.IndexOf("LocalEpoch()", rawEntry, StringComparison.Ordinal);
        int apiEpoch = apiEntry < 0 ? -1 : net.IndexOf("LocalEpoch()", apiEntry, StringComparison.Ordinal);
        int rawParse = rawEntry < 0 ? -1 : net.IndexOf("SquadPackets.Parse(", rawEntry, StringComparison.Ordinal);
        int apiParse = apiEntry < 0 ? -1 : net.IndexOf("SquadPackets.FramedLength(", apiEntry, StringComparison.Ordinal);
        check(rawEntry > 0 && rawEpoch > rawEntry && rawParse > rawEpoch
              && apiEntry > 0 && apiEpoch > apiEntry && apiParse > apiEpoch,
            "both receiving doors read this machine's run before they decode the packet (raw entry=" + rawEntry
            + ", run=" + rawEpoch + ", parse=" + rawParse + "; api entry=" + apiEntry + ", run=" + apiEpoch
            + ", framed=" + apiParse + ")");
        // ---- 16. a counter this machine once watched move on is not a licence for every run after that ----
        // A1: the peer's run 1 is taken. A2: its run 2 is taken as a *current* row. A3: the very same run-2 packet arrives
        // again. That packet belongs to A2, and taking it in A3 would put the row of an expedition this machine has left
        // back on the board - so the fact that its counter was once seen rising proves nothing about the run it is in now.
        Squad twice = Squad.Of(Local, Host, PeerB);
        Deliver(SquadPackets.Hello(PeerB, 1, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        twice.Reset();
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 120.0, 5, 3, 9, 9), 2, SyncProtocol.Version), PeerB);
        check(twice.Exchange.CachedRows == 1 && twice.Exchange.GenerationOf(PeerB) == 2u,
            "the peer's run-2 row is taken as current in the run this machine moved to (run="
            + twice.Exchange.GenerationOf(PeerB) + ")");
        twice.Reset();
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 120.0, 5, 3, 9, 9), 2, SyncProtocol.Version), PeerB);
        check(twice.Exchange.CachedRows == 0,
            "and the same packet of that run is not taken a second time in the run after it (cached="
            + twice.Exchange.CachedRows + ")");
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 60.0, 5, 3, 9, 9), 3, SyncProtocol.Version), PeerB);
        check(twice.Exchange.CachedRows == 1 && twice.Exchange.GenerationOf(PeerB) == 3u,
            "while the peer's next run is taken as soon as it really appears (run=" + twice.Exchange.GenerationOf(PeerB) + ")");

        // The same rule when the announcement was early: the peer's run-2 hello arrives while this machine is still in A1,
        // its data is taken in A2, and in A3 that data must be refused - a hello may state which run the peer is in, but it
        // may not move the note that decides which figures are taken.
        Squad earlyData = Squad.Of(Local, Host, PeerB);
        Deliver(SquadPackets.Hello(PeerB, 1, SyncProtocol.Version), PeerB);
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 500.0, 5, 3, 9, 9), 1, SyncProtocol.Version), PeerB);
        check(earlyData.Exchange.OnHello(PeerB, 2, _now, out _).Accepted,
            "the peer's next run is announced while this machine is still in the one before it");
        earlyData.Reset();
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 120.0, 5, 3, 9, 9), 2, SyncProtocol.Version), PeerB);
        check(earlyData.Exchange.CachedRows == 1, "its data of that run is taken in the run this machine moved to");
        earlyData.Reset();
        Deliver(SquadPackets.Snapshot(RowOf(PeerB, 120.0, 5, 3, 9, 9), 2, SyncProtocol.Version), PeerB);
        check(earlyData.Exchange.CachedRows == 0,
            "and the same data arriving again in the run after that is refused (cached="
            + earlyData.Exchange.CachedRows + ")");

        // ---- 16b. the bounded ledger table: > MaxEvidence senders with two runs each ----------------------------
        // Every sender reaches run 2 in a later run of this machine, so each ledger holds a newest note AND one past
        // number. With more senders than `MaxEvidence` the whole ledger is evicted: the evicted lookup comes back as
        // a newcomer (no side table of past numbers stays behind to refuse its first run), the oldest inactive
        // ledger goes first, and a seat this machine has heard is passed over while an inactive ledger exists.
        var bounded = new HandshakePolicy();
        const ulong boundedBase = 0x500UL;
        int boundedBad = 0;
        for (int seat = 0; seat < HandshakePolicy.MaxEvidence; seat++)
        {
            ulong lookup = boundedBase + (ulong)seat;
            bounded.AcceptsFrom(lookup, 1u, 1f, 1u, true, out _);   // run 1 in epoch 1: the newest note
            bounded.AcceptsFrom(lookup, 2u, 2f, 2u, true, out _);   // run 2 in epoch 2: run 1 goes into Past
            if (bounded.HighestOf(lookup) != 2u) boundedBad++;
        }
        check(boundedBad == 0,
            "ledger: " + HandshakePolicy.MaxEvidence + " senders with two runs each are all held (bad=" + boundedBad + ")");
        bounded.Reset();                       // forgets associations, keeps ledgers: every seat currently inactive
        bounded.Heard(boundedBase, 3f);        // the oldest ledger belongs to a seat heard in this session (active)
        ulong boundedNewcomer = boundedBase + 0x40UL;
        bounded.AcceptsFrom(boundedNewcomer, 1u, 4f, 1u, true, out _);
        check(bounded.HighestOf(boundedBase) == 2u && bounded.HighestOf(boundedNewcomer) == 1u
              && bounded.HighestOf(boundedBase + 1UL) == 0u && bounded.HighestOf(boundedBase + 2UL) == 2u,
            "ledger: eviction passes over the active seat and drops the oldest inactive ledger as a whole (active="
                + bounded.HighestOf(boundedBase) + ", evicted=" + bounded.HighestOf(boundedBase + 1UL)
                + ", newcomer=" + bounded.HighestOf(boundedNewcomer) + ")");
        // The evicted lookup returns as the newcomer it is: its own first run is accepted again, because the past
        // number that had been left in the old side table went with the ledger.
        check(bounded.AcceptsFrom(boundedBase + 1UL, 1u, 5f, 1u, true, out _)
              && bounded.HighestOf(boundedBase + 1UL) == 1u && bounded.HighestOf(boundedBase + 2UL) == 0u,
            "ledger: the evicted lookup returns as a newcomer and its first run is accepted (highest="
                + bounded.HighestOf(boundedBase + 1UL) + "); the next oldest ledger makes room (highest="
                + bounded.HighestOf(boundedBase + 2UL) + ")");
        // Inside a kept ledger a past number is still refused however often it insists (same machine run).
        bool boundedPastAccepted = false;
        for (int attempt = 0; attempt < HandshakePolicy.StaleRepeats + 2; attempt++)
            if (bounded.AcceptsFrom(boundedBase, 1u, 7f + attempt, 2u, true, out _)) boundedPastAccepted = true;
        check(!boundedPastAccepted && bounded.HighestOf(boundedBase) == 2u,
            "ledger: inside a kept ledger a past number is refused however often it insists (highest="
                + bounded.HighestOf(boundedBase) + ")");

        // ---- 17. the suite leaves the transport as it found it ----
        SquadNet.OnHello = null;
        SquadNet.OnSnapshot = null;
        SquadNet.OnSupplyKinds = null;
        SquadNet.OnMedicalReceipt = null;
        SquadNet.OnScanRoundEstimate = null;
        SquadNet.OnProtocolMismatch = null;
        SquadNet.LocalEpoch = null;
        SquadNet.Drain();
        check(SquadNet.QueuedCount == 0, "every callback is cleared and the queue is empty (" + SquadNet.QueuedCount + " queued)");

        Console.WriteLine("SQUAD: CROSS_RUN_ISOLATION (a row, a split or a hello minted in an expedition this machine has"
            + " left is refused as the first packet after the reset, after six packets spread over more than the released"
            + " grace, when it was queued before the reset from a sender never seen before, and when it is interleaved"
            + " with current packets - and the same bytes of the receipt and the grouping are refused too; the two"
            + " machines' counters stay independent, a seat that joins mid-run and a change of authority are taken, a peer"
            + " that had already moved on is not mistaken for a straggler, and a peer that really restarted inside this run"
            + " is still believed)");
    }

    // ---------------------------------------------------------------- the machines

    private static void At(float now) { _now = now; }
    // The production source, for the two assertions that are about the order of statements rather than a behaviour.
    private static string Source(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GTFOCombatPanel.csproj"))) directory = directory.Parent;
        if (directory == null) throw new InvalidOperationException("The plugin source directory could not be found from " + AppContext.BaseDirectory);
        string path = Path.Combine(directory.FullName, name);
        if (!File.Exists(path)) throw new FileNotFoundException("Production source is missing", path);
        return File.ReadAllText(path);
    }



    // One machine: its own lookup, the host the roster names (0 = the roster names none, which is the vanilla host the
    // placeholder stands for) and the other seats.
    private sealed class Squad
    {
        internal SquadExchange Exchange;
        internal ulong Local;
        internal ulong Master;
        internal ulong[] Peers = Array.Empty<ulong>();

        internal bool IsClient { get { return Master != Local; } }

        internal static Squad Of(ulong local, ulong master, params ulong[] peers)
        {
            var squad = new Squad { Exchange = new SquadExchange(), Local = local, Master = master, Peers = peers };
            squad.Exchange.Configure(local, 1, 2, 3, 4);
            squad.Seat();
            Wire(squad.Exchange);
            return squad;
        }

        // The roster is rebuilt from the game's own slot list every frame; this is one of those frames.
        internal void Seat(params ulong[] peers)
        {
            if (peers != null && peers.Length > 0) Peers = peers;
            var others = new List<ulong>(Peers ?? Array.Empty<ulong>());
            // The host is a seat of its own even though no packet from it is ever expected: the roster naming it is what
            // tells the exchange this machine is a client, and it is the seat every squad whose host runs no build has.
            if (Master != 0UL && Master != Local && !others.Contains(Master)) others.Add(Master);
            var roster = new List<SquadPeer> { new SquadPeer(Local, 0, true, false, Master == Local) };
            for (int index = 0; index < others.Count; index++)
                roster.Add(new SquadPeer(others[index], index + 1, false, false, others[index] == Master));
            Exchange.SetRoster(roster, Master == Local);
        }

        // The lobby, then the new expedition, in the order the runtime performs them.
        internal void Reset()
        {
            Seat();
            Exchange.ResetPeers();
            Exchange.ResetForExpedition();
            SquadNet.Drain();   // anything the reset itself queued is judged against the new run
        }
    }

    private static void Wire(SquadExchange exchange)
    {
        SquadNet.OnHello = (sender, generation, owner) => exchange.OnHello(sender, generation, _now, out _);
        SquadNet.OnSnapshot = (sender, generation, snapshot) => exchange.OnSnapshot(sender, generation, snapshot, _now);
        SquadNet.OnSupplyKinds = (sender, generation, kinds) => exchange.OnSupplyKinds(sender, generation, kinds, _now);
        SquadNet.OnMedicalReceipt = (sender, generation, receipt) => exchange.OnMedicalReceipt(sender, generation, receipt, _now);
        SquadNet.OnScanRoundEstimate = (sender, generation, estimate) => exchange.OnScanRoundEstimate(sender, generation, estimate, _now);
        SquadNet.LocalEpoch = () => exchange.Generation;   // the queue's own cross-run fence, exactly as the runtime wires it
    }

    // One trip through the real transport: the encoded packet, the channel's accept, and the main-thread drain.
    private static void Deliver(byte[] packet, ulong sender)
    {
        SquadNet.TryAccept(packet, (uint)packet.Length, sender);
        SquadNet.Drain();
    }

    internal static SyncSnapshot RowOf(ulong owner, double damage, long supplyUses, long ammo, long tool, long medical,
        bool kindsKnown = true)
    {
        var row = new CombatPlayer(owner) { Name = "seat" };
        row.Total.RestoreEnemyDamage(damage, true, false);
        row.Impact.SupplyUses = supplyUses;
        row.Impact.SupplyEfficiencySum = 1.0;
        row.Impact.SelfSupplyUses = supplyUses;
        row.Impact.SelfAmmoUses = ammo;
        row.Impact.SelfToolUses = tool;
        row.Impact.SelfMedicalUses = medical;
        row.Impact.SelfSupplyKindsKnown = kindsKnown;
        row.Impact.SelfMedicalKnown = kindsKnown;
        return SyncProtocol.Capture(row, 1, 2, 3, 4, 0, false);
    }

    internal static SyncProtocol.SupplyKinds SplitOf(ulong owner, uint total, uint ammo, uint tool, uint medical)
        => new SyncProtocol.SupplyKinds { Owner = owner, Total = total, Ammo = ammo, Tool = tool, Medical = medical };

    private static List<CombatPlayer> Project(Squad squad, ulong owner)
        => squad.Exchange.Project(new List<CombatPlayer> { new CombatPlayer(owner) { Name = "seat" } },
            Local, squad.Master == Local);

    private static CombatPlayer Find(List<CombatPlayer> rows, ulong lookup)
    {
        foreach (CombatPlayer row in rows) if (row != null && row.Lookup == lookup) return row;
        return null;
    }
}
