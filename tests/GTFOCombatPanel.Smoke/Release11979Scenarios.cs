using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

// 1.19.79: the seat a *modded host* healed counts the pack, and the host never counts one twice.
//
// 1.19.77 shipped the medical receipt for one case only - a client whose squad host runs no mod - and 1.19.78 fixed what
// that run had already accepted against a later answer. Both gates came from one wrong premise: that a host which answers
// with this build describes every seat itself. It measures every row, but it cannot describe a row *to its holder*: a
// snapshot about this machine is merged with `own = true` (`CombatMerge.ApplyRemote` guards `SelfSupplyUses` with `!own`)
// and a split about this machine's own row is refused at the door (`OnSupplyKinds`). A CLIENT therefore had no figure for
// the packs a modded host applied to it.
//
// What this file pins, and the shape each case really has:
//   * A→A  the pack's user healed itself: one pack on the row from the native bracket alone, no receipt owed
//          (`MedicalReceiptLedger.NoteApplied` refuses the pack's own user), and the number survives `SettlementRows`;
//   * B→A  a modded host applied a pack to a client: the host sends the receipt, the client takes it *while the host
//          answers*, and the client's row and settlement carry one pack - the giver's own row gains nothing;
//   * A→B  a client applied a pack to the modded host: **the host is never addressed** (the send gate in `Tick` skips the
//          squad's host) and **refuses a receipt about its own seat at the door** (`OnMedicalReceipt`), because the host
//          counts that pack on its own evidence path (`SupplyTracker.NoteRemotePack` -> `MedicalPackEvidence.Settle` ->
//          `Credit.Apply`). Its row is that native figure - one pack stays one, a second self-applied pack makes two;
//   * A→B between two CLIENTS while their host answered: the applying client's `NoteApplied` -> `Tick` -> encoded packet
//          -> the receiving client decodes, projects and settles one pack, and the applier's row stays zero;
//   * a giver that leaves does not take this seat's consumption with it (the inbound count is this seat's own), while a
//          receipt from a seat no longer on the roster is refused and a re-sent/late older count never re-counts;
//   * a receipt from another run and a duplicate add nothing, and the inbound table is bounded;
//   * an application whose owner is not this machine's own player (a bot's `ApplyPackBot` runs the same bracket) mints
//          no receipt at all.
//
// `CreditNative` below is a TEST helper: it performs the same `CreditSelfSupply(Medical)` write the production credit
// makes for a proven receiver, so an authoritative count can be present without Unity. It is not the game and not
// `MedicalPackEvidence`; the evidence path itself is only exercised in game.
internal static class Release11979Scenarios
{
    private const ulong Host = 0x61UL;         // the modded host
    private const ulong Guest = 0x62UL;        // a client that runs this build
    private const ulong Guest2 = 0x63UL;       // a second client
    private const ulong Bot = 0x64UL;          // a bot's application

    internal static void RunInto(Action<bool, string> check)
    {
        // ---- 1. A→A: the native bracket is the only witness, and it is enough - to the settlement ----
        SquadExchange solo = Exchange(Guest, false, (Host, true));
        MakeProven(solo, Guest, 1);
        PackApplyResult self = ApplyNative(Guest, Guest);
        check(self.Outcome == PackApplyOutcome.Applied && solo.NoteApplied(self, TargetOf(Guest)) == 0,
            "1.19.79/A-A: a pack a player applied to itself is counted by the native bracket and is owed no receipt"
            + " (the ledger refuses the pack's own user), so no second one can ever arrive for it");
        CombatPlayer soloRow = Legend(Guest);
        CreditNative(soloRow, self);
        List<CombatPlayer> soloShown = solo.Project(new List<CombatPlayer> { soloRow }, Guest, false);
        check(CountOf(soloShown, Guest) == 1 && solo.ReceivedReceipts == 0,
            "1.19.79/A-A: the native write alone puts exactly one pack on the row, with no receipt involved");
        List<CombatPlayer> soloSettled = new SettlementRows().Update(soloShown, 7);
        check(CountOf(soloSettled, Guest) == 1,
            "1.19.79/A-A: and the settlement keeps that one pack - the number survives the board");

        // ---- 2. B→A: the modded host is the only machine that saw the give ----
        SquadExchange host = Exchange(Host, true, (Guest, false), (Guest2, false));
        MakeProven(host, Guest, 1);
        PackApplyResult toGuest = ApplyNative(Host, Guest);
        check(host.RoleIsMaster && host.NoteApplied(toGuest, TargetOf(Guest)) == 1,
            "1.19.79/B-A: the host owes the seat it healed exactly one receipt");
        SquadSend wire = FindSend(host.Tick(10f, new List<CombatPlayer> { Row(Host) }), Guest);
        check(wire.Receipt.Count == 1 && wire.Receipt.Giver == Host && wire.Receipt.Recipient == Guest,
            "1.19.79/B-A: and it puts it on the wire, naming itself as the giver and that seat as the only receiver");
        check(wire.Generation == 1, "1.19.79/B-A: the envelope names the receiving seat's own run, not the host's");

        // The client's side: it answers to a host that runs this build, and the receipt is still taken.
        SquadExchange guest = Exchange(Guest, false, (Host, true), (Guest2, false));
        guest.OnHello(Host, 1, 9f, out _);
        check(guest.HostAnswered, "1.19.79/B-A: the host answered with this build");
        Deliver(wire.Receipt, Host, guest, wire.Generation);
        CombatPlayer own = Legend(Guest);
        List<CombatPlayer> shown = guest.Project(new List<CombatPlayer> { own }, Guest, false);
        CombatPlayer shownOwn = Find(shown, Guest);
        check(guest.ReceivedReceipts == 1 && shownOwn != null
              && shownOwn.Impact.SelfSupplyUses == 1 && shownOwn.Impact.SelfMedicalUses == 1
              && shownOwn.Impact.SelfMedicalKnown && shownOwn.Impact.SelfSupplyKindsKnown,
            "1.19.79/B-A: the client's own row carries the pack in both figures although the host answered");
        check(own.Impact.SelfSupplyUses == 0,
            "1.19.79/B-A: and the capture store still holds exactly what this machine measured (nothing)");
        check(CountOf(host.Project(new List<CombatPlayer> { Legend(Host) }, Host, true), Host) == 0,
            "1.19.79/B-A: the giver's own row gains nothing - it applied that pack, it did not receive it");
        List<CombatPlayer> guestSettled = new SettlementRows().Update(shown, 7);
        check(CountOf(guestSettled, Guest) == 1,
            "1.19.79/B-A: and the client's settlement prints that one pack");

        // ---- 3. A→B: the host is never addressed, and refuses one handed to it anyway ----
        //
        // The host counts the packs a client applies to its own seat on its own evidence path
        // (`SupplyTracker.NoteRemotePack` -> `MedicalPackEvidence.Settle` -> `Credit.Apply`), so a receipt about that
        // seat could only repeat a pack it already measured: it is neither sent to a known host nor taken by one.
        SquadExchange giverClient = Exchange(Guest, false, (Host, true));
        MakeProven(giverClient, Host, 1);
        PackApplyResult toHost = ApplyNative(Guest, Host);
        check(giverClient.NoteApplied(toHost, TargetOf(Host)) == 1,
            "1.19.79/A-B: the client's ledger records the pack it applied to the host");
        check(!HasReceipt(giverClient.Tick(10f, new List<CombatPlayer> { Row(Guest) }), Host),
            "1.19.79/A-B: but it is never addressed to the squad's host - that seat measures itself, so the packet could"
            + " only be refused");
        Deliver(new MedicalReceipt { Giver = Guest, Recipient = Host, Count = 1 }, Guest, host, host.GenerationOf(Guest));
        check(host.ReceivedReceipts == 0,
            "1.19.79/A-B: the host refuses a receipt about its own seat at the door");
        CombatPlayer hostOwn = Legend(Host);
        CreditNative(hostOwn, ApplyNative(Guest, Host));
        check(CountOf(host.Project(new List<CombatPlayer> { hostOwn }, Host, true), Host) == 1,
            "1.19.79/A-B: the host's row holds the one pack its own evidence path counted - the refused receipt added nothing");
        CreditNative(hostOwn, ApplyNative(Host, Host));
        List<CombatPlayer> hostShown = host.Project(new List<CombatPlayer> { hostOwn }, Host, true);
        check(CountOf(hostShown, Host) == 2,
            "1.19.79/A-B: a second pack (the host's own) makes two - the first is neither lost nor doubled");
        check(CountOf(new SettlementRows().Update(hostShown, 7), Host) == 2,
            "1.19.79/A-B: and the settlement keeps those two");

        // ---- 4. the two sources are disjoint on the machine that has neither: self + a peer's pack is exactly two ----
        SquadExchange clientSelf = Exchange(Guest, false, (Host, true), (Guest2, false));
        MakeProven(clientSelf, Guest2, 1);
        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 1 }, Guest2, clientSelf,
            clientSelf.GenerationOf(Guest2));
        CombatPlayer clientRow = Legend(Guest);
        PackApplyResult selfPack = ApplyNative(Guest, Guest);
        check(selfPack.Receivers.Count == 1 && selfPack.Receivers[0] == Guest,
            "1.19.79/mixed: the bracket proves this client's own receiver for a pack it applied to itself");
        CreditNative(clientRow, selfPack);
        List<CombatPlayer> mixed = clientSelf.Project(new List<CombatPlayer> { clientRow }, Guest, false);
        CombatPlayer mixedRow = Find(mixed, Guest);
        check(mixedRow.Impact.SelfSupplyUses == 2 && mixedRow.Impact.SelfMedicalUses == 2,
            "1.19.79/mixed: on a client one native self-application plus one peer's receipt is exactly two packs -"
            + " neither source can describe the other");

        // ---- 5. an old count, an older run and a duplicate add nothing (receiver: a client) ----
        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 1 }, Guest2, clientSelf, 99);
        check(clientSelf.ReceivedReceipts == 1,
            "1.19.79/fence: a receipt that names another run is refused, so the count is unchanged");
        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 1 }, Guest2, clientSelf,
            clientSelf.GenerationOf(Guest2));
        check(clientSelf.ReceivedReceipts == 1,
            "1.19.79/fence: the same count again is a duplicate - the highest count per giver wins inside one run");
        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 3 }, Guest2, clientSelf,
            clientSelf.GenerationOf(Guest2));
        check(clientSelf.ReceivedReceipts == 3,
            "1.19.79/fence: a later, higher count replaces it");

        // ---- 6. an application whose owner is not this machine's player is nobody's receipt ----
        SquadExchange bystander = Exchange(Guest, false, (Host, true), (Bot, false));
        MakeProven(bystander, Host, 1);
        PackApplyResult botApplied = ApplyNative(Bot, Host);
        check(botApplied.Outcome == PackApplyOutcome.Applied && botApplied.Owner == Bot
              && bystander.NoteApplied(botApplied, TargetOf(Host)) == 0,
            "1.19.79/bot: a bot's ApplyPackBot runs the same native bracket, and this machine mints no receipt saying"
            + " *this player* applied it");
        check(!HasReceipt(bystander.Tick(10f, new List<CombatPlayer> { Row(Guest) }), Host),
            "1.19.79/bot: so nothing of it reaches the wire");

        // ---- 7. a host with nothing to say puts no receipt on the wire ----
        SquadExchange quietHost = Exchange(Host, true, (Guest, false));
        MakeProven(quietHost, Guest, 1);
        check(!HasReceipt(quietHost.Tick(10f, new List<CombatPlayer> { Row(Host) }), Guest),
            "1.19.79: a host that applied nothing sends no receipt at all - an absence is never published");

        // ---- 8. a giver who leaves does not take this seat's consumption with it ----
        //
        // `Prune` used to call `Receipts.Forget(lookup)`, which dropped the *inbound* entry as well: B→A proved, B leaves,
        // A has not settled yet - and A's own row fell back to zero. A pack B applied to A was consumed by A; B's seat
        // leaving the squad cannot un-consume it.
        SquadExchange seatGone = Exchange(Guest, false, (Host, true), (Guest2, false));
        MakeProven(seatGone, Guest2, 1);
        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 1 }, Guest2, seatGone,
            seatGone.GenerationOf(Guest2));
        CombatPlayer selfRow = Legend(Guest);
        check(Find(seatGone.Project(new List<CombatPlayer> { selfRow }, Guest, false), Guest).Impact.SelfMedicalUses == 1,
            "1.19.79/departure: the pack that seat applied to this machine is on this machine's own row");
        // A roster that answered no longer holds that seat: a real departure, not an empty read.
        seatGone.SetRoster(new[]
        {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Guest, 1, true, false, false),
        }, false);
        check(seatGone.ReceivedReceipts == 1
              && Find(seatGone.Project(new List<CombatPlayer> { selfRow }, Guest, false), Guest).Impact.SelfMedicalUses == 1,
            "1.19.79/departure: and it stays counted after that seat leaves - a consumed pack is not a claim about the giver");
        List<CombatPlayer> departedShown = seatGone.Project(new List<CombatPlayer> { selfRow }, Guest, false);
        check(CountOf(new SettlementRows().Update(departedShown, 7), Guest) == 1,
            "1.19.79/departure: and the first settlement after that departure still prints that one pack");
        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 2 }, Guest2, seatGone, 1);
        check(seatGone.ReceivedReceipts == 1,
            "1.19.79/departure: while a receipt from that seat is refused at the door now that it is off the roster");
        // The same lookup returns and re-sends its old cumulative count: a maximum, never a sum.
        seatGone.SetRoster(new[]
        {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Guest, 1, true, false, false),
            new SquadPeer(Guest2, 2, false, false, false),
        }, false);
        MakeProven(seatGone, Guest2, 1);

        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 1 }, Guest2, seatGone, 1);
        check(seatGone.ReceivedReceipts == 1,
            "1.19.79/departure: the returning seat's re-sent cumulative count is not added a second time");
        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 3 }, Guest2, seatGone, 1);
        check(seatGone.ReceivedReceipts == 3,
            "1.19.79/departure: a larger cumulative count from that seat replaces the old one");
        Deliver(new MedicalReceipt { Giver = Guest2, Recipient = Guest, Count = 1 }, Guest2, seatGone, 1);
        check(seatGone.ReceivedReceipts == 3,
            "1.19.79/departure: and an older cumulative count that arrives late never lowers the one this machine holds");
        // A confirmed new expedition still clears the whole ledger - that is the run fence, not a departure.
        seatGone.ResetForExpedition();
        check(seatGone.ReceivedReceipts == 0,
            "1.19.79/departure: a confirmed new expedition still starts the ledger from zero");

        // ---- 10. the inbound half is bounded: a seat beyond the ceiling is refused, never grown ----
        //
        // Keeping a departed giver's count (`Forget` above) means the inbound table can outlive the roster entry, so the
        // ceiling is what keeps a long run with churn bounded. A squad holds four seats, so this is headroom, not a
        // protocol limit: the ninth distinct giver is refused rather than stored.
        var bounded = new MedicalReceiptLedger();
        int accepted = 0;
        for (ulong giver = 1; giver <= MedicalReceiptLedger.MaxEntries + 1; giver++)
            if (bounded.NoteReceived(new MedicalReceipt { Giver = giver, Recipient = 0x77UL, Count = 1 }, giver, 0x77UL, 1))
                accepted++;
        check(accepted == MedicalReceiptLedger.MaxEntries && bounded.Received() == MedicalReceiptLedger.MaxEntries,
            "1.19.79/bound: the inbound ledger holds at most " + MedicalReceiptLedger.MaxEntries + " givers"
            + " (accepted " + accepted + ") - a giver beyond that is refused instead of growing the table");

        // ---- 11. client → client while the host answered: the whole wire, not a constructed receipt ----
        SquadExchange applier = Exchange(Guest, false, (Host, true), (Guest2, false));
        MakeProven(applier, Guest2, 1);
        applier.OnHello(Host, 1, 9f, out _);
        check(applier.HostAnswered, "1.19.79/C-C: the applying client's squad host answered with this build");
        PackApplyResult toPeer = ApplyNative(Guest, Guest2);
        check(applier.NoteApplied(toPeer, TargetOf(Guest2)) == 1,
            "1.19.79/C-C: the client owes the peer it healed one receipt, host answered or not");
        SquadSend peerWire = FindSend(applier.Tick(10f, new List<CombatPlayer> { Row(Guest) }), Guest2);
        check(peerWire.Receipt.Count == 1 && peerWire.Receipt.Recipient == Guest2
              && peerWire.Generation == applier.GenerationOf(Guest2),
            "1.19.79/C-C: and the packet it produces is addressed to that peer, naming that peer's own run");
        SquadExchange receiverClient = Exchange(Guest2, false, (Host, true), (Guest, false));
        MakeProven(receiverClient, Guest, 1);
        receiverClient.OnHello(Host, 1, 9f, out _);
        Deliver(peerWire.Receipt, Guest, receiverClient, peerWire.Generation);
        CombatPlayer peerRow = Legend(Guest2);
        List<CombatPlayer> peerShown = receiverClient.Project(new List<CombatPlayer> { peerRow }, Guest2, false);
        check(CountOf(peerShown, Guest2) == 1 && peerRow.Impact.SelfSupplyUses == 0,
            "1.19.79/C-C: the receiving client decodes it, projects one pack onto its own row, and leaves the capture store alone");
        check(CountOf(new SettlementRows().Update(peerShown, 7), Guest2) == 1,
            "1.19.79/C-C: and its settlement prints that one pack");
        CombatPlayer applierRow = Legend(Guest);
        check(CountOf(applier.Project(new List<CombatPlayer> { applierRow }, Guest, false), Guest) == 0,
            "1.19.79/C-C: while the applying client's own row gains nothing - it applied that pack, it did not receive it");
    }

    // ---------------------------------------------------------------- the machines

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

    private static void MakeProven(SquadExchange exchange, ulong peer, uint generation)
        => exchange.OnHello(peer, generation, 1f, out _);

    private static PackApplyResult ApplyNative(ulong giving, ulong receiver)
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(giving, false);
        packs.NoteGive(bracket, receiver, 0.2);
        return packs.End(bracket, null);
    }

    // The write the production credit performs for a proven receiver, reproduced here so the mixed case adds a native
    // figure the way `SupplyTracker.EndApply` does instead of assuming one.
    private static void CreditNative(CombatPlayer row, in PackApplyResult result)
    {
        for (int index = 0; index < result.Receivers.Count; index++)
            if (result.Receivers[index] == row.Lookup) row.Impact.CreditSelfSupply(SupplyPackKind.Medical);
    }

    private static Func<ulong, MedicalReceiptTarget> TargetOf(ulong seat)
        => lookup => new MedicalReceiptTarget { Known = lookup == seat, InSlot = lookup == seat };

    private static void Deliver(in MedicalReceipt receipt, ulong sender, SquadExchange receiver, uint generation)
    {
        float now = 10f;
        SquadNet.OnMedicalReceipt = (peer, run, body) => receiver.OnMedicalReceipt(peer, run, body, now);
        byte[] packet = SquadPackets.MedicalReceiptPacket(receipt, generation, SyncProtocol.Version);
        SquadNet.TryAccept(packet, (uint)packet.Length, sender);
        SquadNet.Drain();
        SquadNet.OnMedicalReceipt = null;
    }

    private static CombatPlayer Row(ulong lookup)
    {
        var row = new CombatPlayer(lookup) { Name = "Seat" };
        row.Impact.RecordSupply(30, 100);
        return row;
    }
    private static long CountOf(List<CombatPlayer> rows, ulong lookup)
    {
        CombatPlayer row = Find(rows, lookup);
        return row == null ? -1 : row.Impact.SelfMedicalUses;
    }


    // The capture row for a seat that consumed nothing yet: what `SupplyRow` above is for the other sections, without the
    // pack of its own that would move the figures this file asserts on.
    private static CombatPlayer Legend(ulong lookup) => new CombatPlayer(lookup) { Name = "Seat" };

    private static SquadSend FindSend(List<SquadSend> sends, ulong target)
    {
        for (int index = 0; sends != null && index < sends.Count; index++)
            if (sends[index].Kind == SquadSendKind.MedicalReceipt && sends[index].Target == target) return sends[index];
        return default;
    }

    private static bool HasReceipt(List<SquadSend> sends, ulong target) => FindSend(sends, target).Receipt.Count > 0;

    private static CombatPlayer Find(List<CombatPlayer> rows, ulong lookup)
    {
        if (rows == null) return null;
        foreach (CombatPlayer row in rows) if (row != null && row.Lookup == lookup) return row;
        return null;
    }
}
