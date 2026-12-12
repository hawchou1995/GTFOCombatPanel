using System;
using System.Collections.Generic;
using System.Text.Json;
using HawChow.GTFOCombatPanel;

// 1.19.77: the medical pack the receiving machine could not count.
//
// A pack is counted where it is *applied*: `SupplyTracker.EndApply` closes the native bracket and
// `MedicalPackCredit.Apply` writes one medical pack onto every proven receiver's row - on the pack user's machine. On
// a client, that row is a copy this machine holds for a teammate; the teammate's own row lives on the teammate's
// machine, which never runs this machine's native `GiveHealth`, so its own bracket never fires and its own cell kept
// `?`. The recorded 1.19.76 PE Pure session (2026-12-03, a client whose host runs no mod) is exactly that: the six
// medical packs of a teammate existed only as a figure on somebody else's screen.
//
// This release adds the missing direction and nothing else: the machine that applied a proven native pack tells the
// receiving seat, in a packet of its own kind, how many medical packs it has received from that giver in this run.
// `MedicalReceiptLedger.NoteApplied` collects it from the same `PackApplyResult` the credit uses, `SquadExchange.Tick`
// puts it on the wire beside this machine's own row, and the receiving machine's `Project` adds it to the row it draws
// for itself - a clone, so the capture store is untouched.
//
// The red of the release is the first case below: without the receipt the receiving seat's own row carries no pack at
// all, and its supply cell cannot print a medical figure. The green is the same case after one real packet has
// travelled the production receive path.
//
// What must NOT change, and is asserted below:
//   * the same receipt delivered twice, late or out of order adds nothing new (the count is cumulative per
//     giver/recipient/run, so the highest count wins inside one run of the *receiving* machine);
//   * two givers add up and neither can cancel the other;
//   * a receipt for another seat, or one peer speaking for another player's application, is refused;
//   * a bot, this machine's own seat, a pack the user applied to himself and a disinfection give (which is never
//     bracketed as a pack) produce no receipt at all;
//   * on a host, and in a squad whose host answers with this build, no receipt travels; one that arrives after that
//     answer is refused, while the packs the same run accepted before it stay on this machine's own row - a late answer
//     cannot take back a figure the settlement keeps (8b);
//   * a seat that a roster that answered no longer holds, a new expedition and a new lobby forget the receipts of the
//     run that ended - while a roster read that came back *empty* forgets nothing (F2);
//   * a receipt names the run of the seat it is addressed to, exactly, so the previous run's pack cannot land in this
//     one and a count accrued in another of that seat's runs is never relabelled (F1);
//   * a build that does not know the kind consumes the packet and changes nothing (the kind-3 precedent);
//   * a seat that received a pack tells the other clients about that row and its split, and neither figure this machine
//     measured itself moves (F3);
//   * and the 1.19.77 pseudo-fix is gone: a teammate's own split still prints a positive medical figure, but it does
//     not make that figure `SelfMedicalKnown` - the cell always printed it, and the flag is not manufactured from a
//     relayed block.
internal static class Release11977Scenarios
{
    private const ulong Local = 0x57UL;        // this machine: the receiver of the pack
    private const ulong Giver = 0x58UL;        // the teammate whose machine applied it
    private const ulong Giver2 = 0x59UL;       // a second teammate
    private const ulong Other = 0x5AUL;        // a third seat that must never be credited
    private const ulong VanillaHost = 0x5BUL;  // a host that runs no mod and therefore never answers
    private const ulong ModHost = 0x5CUL;      // a host that runs this build and answers

    internal static void RunInto(Action<bool, string> check)
    {
        // ---- 1. the red: a client whose host runs nothing counts no pack it did not apply itself ----
        SquadExchange receiving = ClientSquad(Local, Giver, Giver2, Other);
        MakeProven(receiving, Giver, 1);
        var measured = new List<CombatPlayer>();
        CombatPlayer mine = SupplyRow(Local);
        measured.Add(mine);
        List<CombatPlayer> before = receiving.Project(measured, Local, false);
        check(Find(before, Local) != null && Find(before, Local).Impact.SelfSupplyUses == 0
              && Find(before, Local).Impact.SelfMedicalUses == 0 && !Find(before, Local).Impact.SelfMedicalKnown,
            "1.19.76 shape: the receiving seat's own row holds no pack at all, because the pack was applied on somebody else's machine");
        check(SupplyCellText(Find(before, Local)) == "30.0%",
            "and its supply cell cannot print a medical figure: " + CellOf(before, Local));


        // The two machines count their own expeditions, so this one is already in its second run while the receiving
        // seat is in its first: the only number that can go into the receipt is the *receiving* seat's.
        SquadExchange giving = ClientSquad(Giver, Local, Other);
        giving.ResetForExpedition();
        MakeProven(giving, Local, 1);
        check(giving.Generation == 2 && giving.GenerationOf(Local) == 1,
            "the machine that applies the pack is in run 2 and heard the receiving seat say it is in run 1");
        PackApplyResult applied = ApplyNative(giving: Giver, receiver: Local);
        check(applied.Outcome == PackApplyOutcome.Applied && applied.Receivers.Count == 1 && applied.Receivers[0] == Local,
            "a native application the bracket accepted proves exactly one receiver");
        int noted = giving.NoteApplied(applied, TargetOf(Local));
        check(noted == 1 && giving.ReceiptLedger.OutboundTo(Local) == 1,
            "the machine that applied it owes that seat one receipt");

        List<SquadSend> sends = giving.Tick(10f, new List<CombatPlayer> { SupplyRow(Giver) });
        SquadSend wire = FindSend(sends, Local);
        MedicalReceipt receipt = wire.Receipt;
        check(receipt.Giver == Giver && receipt.Recipient == Local && receipt.Count == 1,
            "and asks for one receipt naming this machine's own seat and this machine as the giver");
        check(wire.Generation == 1 && wire.Generation == receiving.Generation,
            "the packet names the receiving seat's own run (1) and not the sender's (2): the two counters never meet");

        Deliver(receipt, Giver, receiving, wire.Generation);
        check(receiving.ReceivedReceipts == 1, "the receiving machine cached one pack from that giver");

        List<CombatPlayer> after = receiving.Project(measured, Local, false);
        CombatPlayer selfRow = Find(after, Local);
        check(selfRow != null && selfRow.Impact.SelfSupplyUses == 1 && selfRow.Impact.SelfMedicalUses == 1
              && selfRow.Impact.SelfMedicalKnown && selfRow.Impact.SelfSupplyKindsKnown,
            "its own row now carries the pack in both figures - the total and the medical part - and the medical figure is a counted one");
        check(SupplyCellText(selfRow) == "30.0% / 0 / 0 / 1",
            "so the cell prints the medical count beside the efficiency: " + SupplyCellText(selfRow));
        check(mine.Impact.SelfSupplyUses == 0 && mine.Impact.SelfMedicalUses == 0 && !mine.Impact.SelfMedicalKnown,
            "and the capture store was not written: the receipt reached the display clone only");

        // ---- 3. it survives the settlement and the archive ----
        var settlement = new SettlementRows();
        List<CombatPlayer> shown = settlement.Update(after, 7);
        CombatPlayer shownSelf = Find(shown, Local);
        check(shownSelf != null && shownSelf.Impact.SelfMedicalUses == 1 && shownSelf.Impact.SelfMedicalKnown,
            "the settlement row keeps the pack and the fact it was counted");
        check(SupplyCellText(shownSelf) == "30.0% / 0 / 0 / 1", "and the results page draws the same cell");

        string json = Archive(shownSelf);
        using var document = JsonDocument.Parse(json);
        JsonElement player = document.RootElement.GetProperty("players")[0];
        JsonElement counters = player.GetProperty("counters");
        check(counters.GetProperty("selfMedicalUses").GetInt64() == 1 && counters.GetProperty("selfMedicalKnown").GetBoolean(),
            "the archive writes one medical pack with `selfMedicalKnown: true` beside it");

        // ---- 4. the cumulative count: a duplicate, an old count and a reorder add nothing ----
        Deliver(receipt, Giver, receiving);
        Deliver(receipt, Giver, receiving);
        check(receiving.ReceivedReceipts == 1, "the same packet delivered three times is still one pack");
        check(CountOf(receiving.Project(measured, Local, false), Local) == 1, "and the row still holds one");

        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 3 }, Giver, receiving);
        check(receiving.ReceivedReceipts == 3, "a later packet that names three packs replaces the one it held");
        Deliver(receipt, Giver, receiving);
        check(receiving.ReceivedReceipts == 3, "and the one-pack packet arriving after it changes nothing (out of order)");
        check(SupplyCellText(Find(receiving.Project(measured, Local, false), Local)) == "30.0% / 0 / 0 / 3",
            "the cell prints the three the giver counted");

        // ---- 5. two givers add up, and a third seat is never credited ----
        MakeProven(receiving, Giver2, 1);
        Deliver(new MedicalReceipt { Giver = Giver2, Recipient = Local, Count = 2 }, Giver2, receiving);
        check(receiving.ReceivedReceipts == 5 && receiving.ReceiptLedger.Givers == 2,
            "two givers add up (3 + 2) instead of cancelling each other");
        check(receiving.ReceiptLedger.ReceivedFrom(Other) == 0, "and the third seat has no receipt of its own");

        SquadDecision wrongSeat = receiving.OnMedicalReceipt(Giver2, receiving.Generation,
            new MedicalReceipt { Giver = Giver2, Recipient = Other, Count = 9 }, 11f);
        check(!wrongSeat.Accepted && receiving.ReceivedReceipts == 5,
            "a receipt addressed to another seat is refused and counts nothing");
        SquadDecision wrongGiver = receiving.OnMedicalReceipt(Giver2, receiving.Generation,
            new MedicalReceipt { Giver = Other, Recipient = Local, Count = 9 }, 11f);
        check(!wrongGiver.Accepted && receiving.ReceivedReceipts == 5,
            "a peer speaking for another player's application is refused too");
        SquadDecision zero = receiving.OnMedicalReceipt(Giver2, receiving.Generation,
            new MedicalReceipt { Giver = Giver2, Recipient = Local, Count = 0 }, 11f);
        check(!zero.Accepted && receiving.ReceivedReceipts == 5, "a receipt of no pack is not a measurement");
        SquadDecision self = receiving.OnMedicalReceipt(Local, receiving.Generation,
            new MedicalReceipt { Giver = Local, Recipient = Local, Count = 9 }, 11f);
        check(!self.Accepted && receiving.ReceivedReceipts == 5, "and this machine's own seat is never its own giver");
        SquadDecision unknownSender = receiving.OnMedicalReceipt(Other, receiving.Generation,
            new MedicalReceipt { Giver = Other, Recipient = Local, Count = 9 }, 11f);
        check(!unknownSender.Accepted && receiving.ReceivedReceipts == 5,
            "and a peer whose own run counter this machine never heard cannot hand itself one with a receipt");

        // ---- 6. the run fence: only this machine's own current run is accepted ----
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 1 }, Giver, receiving, generation: 3);
        check(receiving.ReceiptLedger.ReceivedFrom(Giver) == 3,
            "a receipt naming a run this machine is not in is refused, and the entry it holds is untouched");
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 8 }, Giver, receiving, generation: 0);
        check(receiving.ReceiptLedger.ReceivedFrom(Giver) == 3,
            "a receipt that names no run at all is refused for the same reason");
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 8 }, Giver, receiving, generation: 1);
        check(receiving.ReceiptLedger.ReceivedFrom(Giver) == 8,
            "and the same packet stamped with this machine's own run is accepted, highest count wins");

        // ---- 7. what may not produce a receipt: a bot, this machine's own seat, the pack's user ----
        var giverExchange = ClientSquad(Giver, Local, Other);
        MakeProven(giverExchange, Local, 1);
        check(giverExchange.NoteApplied(applied, lookup => new MedicalReceiptTarget { Known = true, InSlot = true, IsBot = true }) == 0,
            "a bot's row is never addressed: a bot has no machine to count on");
        check(giverExchange.NoteApplied(applied, lookup => new MedicalReceiptTarget { Known = true, InSlot = true, IsLocal = true }) == 0,
            "this machine's own seat is never addressed: its own bracket already counted it");
        check(giverExchange.NoteApplied(applied, lookup => default) == 0,
            "and a receiver this machine cannot resolve is nobody");
        check(giverExchange.ReceiptLedger.OutboundRecipients == 0, "so nothing is owed to anybody");

        PackApplyResult empty = EmptyApplication(Giver);
        check(empty.Outcome != PackApplyOutcome.Applied && giverExchange.NoteApplied(empty, TargetOf(Local)) == 0,
            "an application that healed nobody is no pack and no receipt");
        PackApplyResult interrupted = InterruptedApplication(Giver, Local);
        check(interrupted.Outcome == PackApplyOutcome.Invalid && giverExchange.NoteApplied(interrupted, TargetOf(Local)) == 0,
            "and an application the native call did not complete is no receipt either");

        // ---- 8. 1.19.79: the host is a giver like any other - it is the only machine that saw the give ----
        //
        // 1.19.78 asserted the opposite here ("a host sends no receipt: it measures every seat itself"). It does measure
        // every seat, but not *to* that seat: a row about this machine is merged with `own = true` and a split about it is
        // refused, so the seat a modded host healed had no figure anywhere.
        SquadExchange asHost = ClientSquad(Giver, Local, Other);
        asHost.SetRoster(new[]
        {
            new SquadPeer(Giver, 0, true, false, true),
            new SquadPeer(Local, 1, false, false, false),
            new SquadPeer(Other, 2, false, false, false),
        }, true);
        // The greeting comes after the roster: a change of hands resets the handshake, exactly as it does in a run.
        MakeProven(asHost, Local, 1);
        check(asHost.RoleIsMaster && asHost.NoteApplied(applied, TargetOf(Local)) == 1,
            "8: a host that applied the pack owes the seat it healed one receipt - no relay of its own can fill that seat's row");
        List<SquadSend> hostSends = asHost.Tick(10f, new List<CombatPlayer> { SupplyRow(Giver) });
        check(HasReceipt(hostSends, Local),
            "8: so a host puts that receipt on the wire (1.19.78 put none there at all)");
        // The same tick has to carry the relayed row as well: the receipt is an addition in front of the role branch, not a
        // replacement for it - the defect this release fixes was a host that produced rows and no receipt at all.
        bool hostShip = false, hostReceipt = false;
        for (int index = 0; index < hostSends.Count; index++)
        {
            if (hostSends[index].Target != Local) continue;
            if (hostSends[index].Kind == SquadSendKind.Snapshot) hostShip = true;
            if (hostSends[index].Kind == SquadSendKind.MedicalReceipt) hostReceipt = true;
        }
        check(asHost.RoleIsMaster && hostShip && hostReceipt,
            "8: one host tick produces both the relayed row and the receipt - the receipt send is asked before the role"
            + " branch, so no `continue` can eat it");
        check(asHost.ReceivedReceipts == 0
              && CountOf(asHost.Project(new List<CombatPlayer> { SupplyRow(Giver) }, Giver, true), Giver) == 0,
            "8: while its own row counts nothing from the receipt half - it applied that pack, it did not receive it");

        // A bot's application runs the same native bracket and names the bot as its owner: this machine may not mint a
        // receipt that says *this player* applied it.
        PackApplyResult botApplied = ApplyNative(Other, Local);
        check(botApplied.Outcome == PackApplyOutcome.Applied
              && asHost.NoteApplied(botApplied, TargetOf(Local)) == 0,
            "8: an application whose owner is not this machine's own player is never sent as this player's receipt");

        SquadExchange answered = ClientSquad(Local, Giver, Other);
        answered.SetRoster(new[]
        {
            new SquadPeer(ModHost, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(Giver, 2, false, false, false),
        }, false);
        answered.OnHello(ModHost, 1, 9f, out _);
        check(answered.HostAnswered, "the host of this squad answered with this build");
        // The sender's own run counter has to be one this machine already heard: a receipt may not be the packet that
        // establishes it (this build's own hello is).
        answered.OnHello(Giver, 1, 9.5f, out _);
        SquadDecision besideAnsweringHost = answered.OnMedicalReceipt(Giver, answered.Generation,
            new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 4 }, 10f);
        check(besideAnsweringHost.Accepted && answered.ReceivedReceipts == 4,
            "8b: a receipt from a peer that healed this seat is taken even while the squad's host answers:"
            + " that host's relay cannot fill this machine's own row");
        check(CountOf(answered.Project(measured, Local, false), Local) == 4,
            "8b: so the four packs appear on the row this machine draws for itself");
        SquadExchange answeringGiver = ClientSquad(Giver, Local, Other);
        answeringGiver.SetRoster(new[]
        {
            new SquadPeer(ModHost, 0, false, false, true),
            new SquadPeer(Giver, 1, true, false, false),
            new SquadPeer(Local, 2, false, false, false),
        }, false);
        answeringGiver.OnHello(ModHost, 1, 9f, out _);
        // The seat this machine healed has to have told this machine its own run, or there is no run to name in the
        // envelope and nothing is sent (`MedicalReceiptLedger.TryOutbound`).
        MakeProven(answeringGiver, Local, 1);
        check(answeringGiver.NoteApplied(applied, TargetOf(Local)) == 1
              && HasReceipt(answeringGiver.Tick(10f, new List<CombatPlayer> { SupplyRow(Giver) }), Local),
            "8b: and a client beside an answering host still tells the seat it healed");

        // ---- 8c. the late answer: what the run accepted stays, and later receipts are still the only witness ----
        SquadExchange late = ModHostSquad(Local, Giver, Other);
        MakeProven(late, Giver, 1);
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 2 }, Giver, late);
        check(!late.HostAnswered && late.ReceivedReceipts == 2
              && CountOf(late.Project(measured, Local, false), Local) == 2,
            "8c: while the host has not answered, the two packs a peer applied to this seat are counted on its own row");
        late.OnHello(ModHost, 1, 12f, out _);
        check(late.HostAnswered && late.ReceivedReceipts == 2,
            "8c: the late hello answers this squad and takes none of the count back - the settlement keeps it, so the HUD does too");
        check(CountOf(late.Project(measured, Local, false), Local) == 2,
            "8c: and the row this machine draws for itself is unchanged by that answer");
        SquadDecision afterAnswer = late.OnMedicalReceipt(Giver, late.Generation,
            new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 5 }, 13f);
        check(afterAnswer.Accepted && late.ReceivedReceipts == 5
              && CountOf(late.Project(measured, Local, false), Local) == 5,
            "8c: a receipt that arrives *after* the answer is still taken: the host that answered measures this seat, not this seat's row");
        SquadDecision replayed = late.OnMedicalReceipt(Giver, late.Generation,
            new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 5 }, 13.1f);
        check(!replayed.Accepted && late.ReceivedReceipts == 5,
            "8c: and the same count again is a duplicate - the highest count per giver wins inside one run");
        check(CountOf(late.Project(measured, Local, true), Local) == 0,
            "8c: and the live authority reading adds nothing to its own row, whatever the ledger holds - a host counts the"
            + " packs another player applied to it on its own evidence path, so stacking the receipt there would read as two");
        check(late.ReceivedReceipts == 5 && mine.Impact.SelfSupplyUses == 0,
            "8c: with the capture store still holding exactly what this machine measured");

        // ---- 9. a seat that leaves, a reset and a new lobby ----
        SquadExchange leaving = ClientSquad(Local, Giver, Other);
        MakeProven(leaving, Giver, 1);
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 2 }, Giver, leaving);
        check(CountOf(leaving.Project(measured, Local, false), Local) == 2, "two packs are on the row while that giver is here");
        leaving.SetRoster(new[]
        {
            new SquadPeer(VanillaHost, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(Other, 2, false, false, false),
        }, false);
        check(leaving.ReceivedReceipts == 2 && CountOf(leaving.Project(measured, Local, false), Local) == 2,
            "1.19.79: when that seat leaves, the packs it applied to this seat stay counted - they were consumed here and the"
            + " row is this machine's own; only what this machine owed that seat goes with it");
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 2 }, Giver, leaving);
        check(leaving.ReceivedReceipts == 2,
            "and a receipt from a seat that is no longer on the roster is refused at the door");
        leaving.ResetForExpedition();
        check(leaving.ReceivedReceipts == 0, "and a new expedition starts from zero");
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 2 }, Giver, leaving);
        leaving.ResetPeers();
        check(leaving.ReceivedReceipts == 0, "as does a new lobby");

        // ---- 10. the wire: a peer that does not know the kind consumes it and changes nothing ----
        byte[] packet = SquadPackets.MedicalReceiptPacket(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 2 },
            1, SyncProtocol.Version);
        check(packet.Length == SquadPackets.MedicalReceiptBytes && SquadPackets.MedicalReceiptBytes == SquadPackets.HeaderBytes + SyncProtocol.MedicalReceiptSize,
            "the receipt is one packet of the same envelope: " + packet.Length + " bytes");
        check(SyncProtocol.MedicalReceiptSize == 24 && SquadPackets.MedicalReceiptBytes == 40,
            "measured, not claimed: the body is 24 bytes (two lookups and a count, padded to the 8-byte alignment) and the"
            + " whole packet is 16 + 24 = " + SquadPackets.MedicalReceiptBytes + " bytes");
        check(SquadPackets.Parse(packet, packet.Length).Generation == 1,
            "the envelope carries the run the receipt names, which is the receiving seat's own");
        check(SquadPackets.Parse(packet, packet.Length).Kind == SquadPacketKind.MedicalReceipt,
            "this build reads it as a receipt");
        check(SquadPackets.FramedLength(packet, packet.Length) == packet.Length,
            "and frames it when a transport cannot state its length");
        byte[] unknown = (byte[])packet.Clone();
        unknown[6] = 0x63; unknown[7] = 0x00;   // a kind no build of this line knows
        SquadPacket foreignKind = SquadPackets.Parse(unknown, unknown.Length);
        check(foreignKind.Kind == SquadPacketKind.Unknown && foreignKind.IsOurs,
            "a build that does not know the kind consumes the packet instead of handing it to the game");
        check(SquadPackets.Parse(BumpVersion(packet), packet.Length).Kind == SquadPacketKind.VersionMismatch,
            "and another protocol version is refused by name, exactly like every other packet of this build");

        // ---- 11. the 1.19.77 pseudo-fix is gone: the split fills the figures in, and proves no known state ----
        SquadExchange split = ClientSquad(Local, Giver, Other);
        var mate = new CombatPlayer(Giver);
        mate.Impact.SelfSupplyUses = 27; mate.Impact.SelfAmmoUses = 6;
        mate.Impact.RecordSupply(30, 100);
        split.OnSnapshot(Giver, 1, SyncProtocol.Capture(mate, 1, 2, 3, 4, 0, false), 10f);
        check(split.OnSupplyKinds(Giver, 1,
                new SyncProtocol.SupplyKinds { Owner = Giver, Total = 27, Ammo = 6, Tool = 15, Medical = 6 }, 10.1f).Accepted,
            "a teammate's own split still arrives and fills that row in");
        CombatPlayer mateRow = Find(split.Project(new List<CombatPlayer>(), Local, false), Giver);
        check(mateRow != null && mateRow.Impact.SelfMedicalUses == 6 && mateRow.Impact.SelfSupplyKindsKnown,
            "its medical part is on the row");
        check(mateRow != null && SupplyCellText(mateRow) == "30.0% / 6 / 15 / 6",
            "and the cell prints it, as it always did: " + (mateRow == null ? "no row" : SupplyCellText(mateRow)));
        check(mateRow != null && !mateRow.Impact.SelfMedicalKnown,
            "but the block does not turn the figure into a *known* one: the cell never needed the flag for a positive count, and a relayed block proves nothing");

        // ================================================================ the three regressions of the fence

        // ---- F1. a receipt minted in the run that just ended cannot land in the new one ----
        // Both machines are in run 1 and B's receipt is on its way when B starts a new expedition. The packet then names
        // B's run 1 while B is in run 2, and run 1's pack is not this run's pack.
        SquadExchange fenceGiver = ClientSquad(Giver, Local, Other);
        MakeProven(fenceGiver, Local, 1);
        PackApplyResult fenceApplied = ApplyNative(giving: Giver, receiver: Local);
        check(fenceGiver.NoteApplied(fenceApplied, TargetOf(Local)) == 1, "F1: one proven application is one owed receipt");
        SquadSend inFlight = FindSend(fenceGiver.Tick(10f, new List<CombatPlayer> { SupplyRow(Giver) }), Local);
        check(inFlight.Receipt.Count == 1 && inFlight.Generation == 1,
            "F1: the packet names the receiving seat's run 1, which is the run the pack was counted in");

        SquadExchange fenceReceiver = ClientSquad(Local, Giver, Other);
        MakeProven(fenceReceiver, Giver, 1);
        Deliver(inFlight.Receipt, Giver, fenceReceiver, inFlight.Generation);
        check(fenceReceiver.ReceivedReceipts == 1, "F1: delivered inside its own run, it counts its one pack");

        fenceReceiver.ResetForExpedition();
        // The sender's own counter is confirmed again by its own hello - the receipt is not allowed to do that, so the
        // refusal below is the run fence and nothing else.
        MakeProven(fenceReceiver, Giver, 1);
        check(fenceReceiver.Generation == 2 && fenceReceiver.ReceivedReceipts == 0,
            "F1: the next expedition moves this machine's counter to 2 and starts it from zero");
        Deliver(inFlight.Receipt, Giver, fenceReceiver, inFlight.Generation);
        check(fenceReceiver.ReceivedReceipts == 0 && CountOf(fenceReceiver.Project(measured, Local, false), Local) == 0,
            "F1: the same packet arriving after the rollover is refused - the previous run's pack never reaches this run's row");

        // The sending half of the same fence, on the machine that applied the pack.
        check(!fenceGiver.ReceiptLedger.TryOutbound(Giver, Local, fenceGiver.GenerationOf(Local) + 1, out MedicalReceipt relabelled)
              && relabelled.Count == 0,
            "F1: a count accrued in the receiving seat's run 1 is refused rather than relabelled with its run 2");
        fenceGiver.OnHello(Local, 2, 20f, out _);
        check(fenceGiver.GenerationOf(Local) == 2,
            "F1: the seat's new run is adopted only from its own packet, never from a receipt");
        fenceGiver.NoteApplied(fenceApplied, TargetOf(Local));
        SquadSend nextRun = FindSend(fenceGiver.Tick(11f, new List<CombatPlayer> { SupplyRow(Giver) }), Local);
        check(nextRun.Generation == 2 && nextRun.Receipt.Count == 1,
            "F1: the pack applied after the rollover is a count of one named for run 2, and the previous run's figure is not carried over");
        Deliver(nextRun.Receipt, Giver, fenceReceiver, nextRun.Generation);
        check(fenceReceiver.ReceivedReceipts == 1, "F1: and that one is accepted by the machine that is now in run 2");

        // ---- F2. a frame whose roster read came back empty is not a squad that left ----
        // `CombatSync.Roster` answers with an empty list when the game's own slot list cannot be read, and that frame used
        // to drop every receipt this machine held for the seats that were still sitting in the squad.
        SquadExchange transient = ClientSquad(Local, Giver, Giver2, Other);
        MakeProven(transient, Giver, 1);
        MakeProven(transient, Giver2, 1);
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 1 }, Giver, transient);
        Deliver(new MedicalReceipt { Giver = Giver2, Recipient = Local, Count = 1 }, Giver2, transient);
        check(transient.ReceivedReceipts == 2 && transient.ReceiptLedger.Givers == 2,
            "F2: one pack from each of two givers is two packs on this seat");
        transient.SetRoster(Array.Empty<SquadPeer>(), false);
        check(transient.ReceivedReceipts == 2 && CountOf(transient.Project(measured, Local, false), Local) == 2,
            "F2: an empty roster read drops neither the count nor the row it is drawn on");
        transient.SetRoster(new[]
        {
            new SquadPeer(VanillaHost, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(Giver, 2, false, false, false),
            new SquadPeer(Giver2, 3, false, false, false),
            new SquadPeer(Other, 4, false, false, false),
        }, false);
        check(transient.ReceivedReceipts == 2,
            "F2: and the roster that comes back finds the same two packs - nothing was double counted in between");
        transient.SetRoster(new[]
        {
            new SquadPeer(VanillaHost, 0, false, false, true),
            new SquadPeer(Local, 1, true, false, false),
            new SquadPeer(Giver2, 2, false, false, false),
            new SquadPeer(Other, 3, false, false, false),
        }, false);
        check(transient.ReceiptLedger.ReceivedFrom(Giver) == 1 && transient.ReceivedReceipts == 2,
            "1.19.79 F2: a seat a roster that answered no longer holds keeps what it applied to this seat - the count belongs to"
            + " the seat that consumed the pack; only what this machine owed that seat is forgotten");
        transient.ResetForExpedition();
        check(transient.ReceivedReceipts == 0, "F2: while the confirmed new expedition is what clears the rest");

        // ---- F3. the receiving seat tells the other clients what it now holds, and moves nothing it measured ----
        SquadExchange relay = ClientSquad(Local, Giver, Giver2, Other);
        MakeProven(relay, Giver, 1);
        MakeProven(relay, Giver2, 1);
        MakeProven(relay, Other, 1);
        CombatPlayer ownRow = SupplyRow(Local);                 // 30 of 100 recorded: 30.0%, and no pack of its own yet
        ownRow.Impact.CreditSelfSupply(SupplyPackKind.Ammo);     // one ammo pack of its own, split known
        Deliver(new MedicalReceipt { Giver = Giver, Recipient = Local, Count = 1 }, Giver, relay);
        Deliver(new MedicalReceipt { Giver = Giver2, Recipient = Local, Count = 1 }, Giver2, relay);
        SyncSnapshot relayRow = default;
        SyncProtocol.SupplyKinds relayKinds = default;
        bool sawRow = false, sawKinds = false;
        foreach (SquadSend send in relay.Tick(10f, new List<CombatPlayer> { ownRow }))
        {
            if (send.Target != Other) continue;
            if (send.Kind == SquadSendKind.Snapshot) { relayRow = send.Snapshot; sawRow = true; }
            else if (send.Kind == SquadSendKind.SupplyKinds) { relayKinds = send.Kinds; sawKinds = true; }
        }
        check(sawRow && relayRow.Owner == Local && relayRow.SelfSupplyUses == 3 && relayRow.SelfAmmoUses == 1,
            "F3: the row this seat sends a third client carries its own pack beside the two it received");
        check(sawKinds && relayKinds.Owner == Local && relayKinds.Total == 3 && relayKinds.Ammo == 1
              && relayKinds.Tool == 0 && relayKinds.Medical == 2 && relayKinds.IsUsable,
            "F3: and the split beside it adds up to that same total: 1 ammo + 0 tools + 2 medical");
        check(ownRow.Impact.SelfSupplyUses == 1 && ownRow.Impact.SelfMedicalUses == 0 && !ownRow.Impact.SelfMedicalKnown,
            "F3: the capture store is untouched - the projection wrote a clone");
        check(ownRow.Impact.SupplyUses == 1 && Math.Abs(ownRow.Impact.SupplyEfficiency - 0.3) < 0.0001,
            "F3: and the efficiency figure and the sample it averages over are exactly what this machine measured");

        SquadExchange viewer = ClientSquad(Other, Local, Giver, Giver2);
        MakeProven(viewer, Local, 1);
        for (int pass = 0; pass < 2; pass++)
        {
            viewer.OnSnapshot(Local, relay.Generation, relayRow, 10f + pass);
            viewer.OnSupplyKinds(Local, relay.Generation, relayKinds, 10.1f + pass);
        }
        CombatPlayer asSeen = Find(viewer.Project(new List<CombatPlayer>(), Other, false), Local);
        check(asSeen != null && asSeen.Impact.SelfSupplyUses == 3 && asSeen.Impact.SelfMedicalUses == 2
              && asSeen.Impact.SelfSupplyKindsKnown,
            "F3: the third client shows the same three packs, two of them medical, after receiving the pair twice");
        check(asSeen != null && SupplyCellText(asSeen) == "30.0% / 1 / 0 / 2",
            "F3: with this seat's own efficiency and the packs it counted: " + (asSeen == null ? "no row" : SupplyCellText(asSeen)));
        check(SupplyCellText(Find(relay.Project(new List<CombatPlayer> { ownRow }, Local, false), Local)) == "30.0% / 1 / 0 / 2",
            "F3: and this machine's own screen draws the identical cell from the identical figures");
        Console.WriteLine("SQUAD: MEDICAL_RECEIPT (the machine that applied a proven native pack tells the receiving seat how many"
            + " packs it received; the receiver's own row counts them through the display clone only, and the count then"
            + " travels on to the other clients with that row and its split; an old build consumes the kind and changes"
            + " nothing; a host, or a host that runs this build, sends no receipt - while the packs a run accepted while the"
            + " host was silent stay on that seat's own row after a late answer and no new receipt is taken)");
        Console.WriteLine("SQUAD: MEDICAL_RECEIPT_FENCE (the packet names the *receiving* seat's run, exactly, so a receipt minted"
            + " in the expedition that just ended cannot land in the new one and a count accrued in another of that seat's"
            + " runs is refused instead of relabelled; a receipt cannot establish a sender's run either; a roster read that"
            + " came back empty forgets nothing, while a departed seat and a confirmed new run or lobby still clear theirs)");
    }

    // ---------------------------------------------------------------- the machines

    private static SquadExchange ClientSquad(ulong local, params ulong[] peers)
    {
        var roster = new List<SquadPeer> { new SquadPeer(VanillaHost, 0, false, false, true) };
        for (int index = 0; index < peers.Length; index++)
            roster.Add(new SquadPeer(peers[index], index + 1, peers[index] == local, false, false));
        var exchange = new SquadExchange();
        exchange.Configure(local, 1, 2, 3, 4);
        exchange.SetRoster(roster, false);
        return exchange;
    }

    // The same client, in a squad whose *host* runs this build. `ClientSquad` seats a host that runs nothing, so this is
    // the one shape in which a receipt can be accepted here and that host can still answer afterwards.
    private static SquadExchange ModHostSquad(ulong local, params ulong[] peers)
    {
        var roster = new List<SquadPeer> { new SquadPeer(ModHost, 0, false, false, true) };
        for (int index = 0; index < peers.Length; index++)
            roster.Add(new SquadPeer(peers[index], index + 1, peers[index] == local, false, false));
        var exchange = new SquadExchange();
        exchange.Configure(local, 1, 2, 3, 4);
        exchange.SetRoster(roster, false);
        return exchange;
    }

    // A peer that sent this machine a packet of this build has proved it runs it, which is the evidence the send gate
    // and the receipt both ask for.
    private static void MakeProven(SquadExchange exchange, ulong peer, uint generation)
        => exchange.OnHello(peer, generation, 1f, out _);

    // One native application of a health pack, counted by the production ledger: the bracket opens, one give lands on the
    // receiver, and the bracket closes without an error.
    private static PackApplyResult ApplyNative(ulong giving, ulong receiver)
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(giving, false);
        packs.NoteGive(bracket, receiver, 0.2);
        return packs.End(bracket, null);
    }

    private static PackApplyResult EmptyApplication(ulong giving)
    {
        var packs = new PackApplyLedger();
        return packs.End(packs.Begin(giving, false), null);
    }

    private static PackApplyResult InterruptedApplication(ulong giving, ulong receiver)
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(giving, false);
        packs.NoteGive(bracket, receiver, 0.2);
        return packs.End(bracket, new InvalidOperationException("the native call threw"));
    }

    private static Func<ulong, MedicalReceiptTarget> TargetOf(ulong seat)
        => lookup => new MedicalReceiptTarget { Known = lookup == seat, InSlot = lookup == seat };

    // The production receive path: the encoded packet, the raw channel's accept, and the main-thread drain.
    private static void Deliver(in MedicalReceipt receipt, ulong sender, SquadExchange receiver, uint generation = 1)
    {
        float now = 10f;
        SquadNet.OnMedicalReceipt = (peer, run, body) => receiver.OnMedicalReceipt(peer, run, body, now);
        byte[] packet = SquadPackets.MedicalReceiptPacket(receipt, generation, SyncProtocol.Version);
        SquadNet.TryAccept(packet, (uint)packet.Length, sender);
        SquadNet.Drain();
        SquadNet.OnMedicalReceipt = null;
    }

    private static byte[] BumpVersion(byte[] packet)
    {
        byte[] copy = (byte[])packet.Clone();
        uint version = SyncProtocol.Version + 1;
        for (int index = 0; index < 4; index++) copy[8 + index] = (byte)(version >> (8 * index));
        return copy;
    }

    // ---------------------------------------------------------------- rows and cells

    private static CombatPlayer SupplyRow(ulong lookup)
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

    // The whole packet the receipt travels in, so a test delivers the run the sender actually stamped instead of assuming
    // one - that stamp is the fence.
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

    private static string CellOf(List<CombatPlayer> rows, ulong lookup) => SupplyCellText(Find(rows, lookup));

    private static string SupplyCellText(CombatPlayer row)
    {
        if (row == null) return "no row";
        var input = new ImpactInput { Name = row.Name ?? string.Empty, Lookup = row.Lookup, Counters = row.Impact };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        return ImpactBoard.MetricFields(report.Entries[0], ImpactMetric.SupplyEfficiency, KillTier.Minor, false, true)[0];
    }

    private static string Archive(CombatPlayer row)
    {
        var input = new ImpactInput { Name = row.Name ?? string.Empty, Lookup = row.Lookup, Counters = row.Impact };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        ImpactBoardLayout board = ImpactBoard.Build(report, true, true);
        return ResultsLog.Build(true, new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc), "1.19.77", board, report);
    }
}
