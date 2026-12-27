using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// 1.19.77: the medical pack's missing half-wire.
//
// A pack is counted on the machine that *applies* it: `SupplyTracker.EndApply` closes the native bracket and
// `MedicalPackCredit.Apply` writes one medical pack onto each proven receiver's row - on the pack user's machine.
// That is the whole story for the user's own screen and for the host, which measures every seat itself. It is not
// the whole story for the receiver: a client who opened the pack cannot write the receiver's row on the receiver's
// machine, and the receiver never runs that machine's native `GiveHealth`, so its own bracket never fires. The
// receiver's own row - the row its own HUD draws and its own settlement writes - therefore counted no pack at all,
// and the recorded 1.19.76 PE Pure session shows exactly that: a teammate's six medical packs existed only as a
// figure on somebody else's screen while the receiving seat's own cell kept `?`.
//
// This type is the message that closes the gap, and it deliberately carries one fact and nothing else: "the player
// named `Giver` has applied `Count` medical packs to the player named `Recipient` in this run". `Count` is cumulative
// for that pair of players in that run, which is what makes a repeated, duplicated or reordered packet harmless: the
// receiver keeps the highest count it was told, per giver, and adds the givers up. Two givers therefore never cancel
// each other (each has its own entry), and no receipt can ever be counted on a seat other than the one it names
// (`Recipient` has to be this machine's own lookup).
//
// What it is *not*: it is not derived from a heal packet (`ReceiveAddHealth` is also how a syringe, a disinfection
// pack and another mod's trickle travel), it is not a guess from a resource-pack slot, and it does not exist for a
// bot. It is produced only from a native application this machine bracketed and the ledger already accepted
// (`PackApplyOutcome.Applied`), so a disinfection give - which `SupplyTracker` never brackets as a supply use - and
// every non-pack heal are excluded by construction rather than by a rule repeated here.
//
// Nothing here binds a game type, so the whole rule is exercised without Unity.
public struct MedicalReceipt
{
    // The player who applied the pack: the identity of the machine that sends the message.
    public ulong Giver;
    // The player the pack healed: the identity of the machine that reads it, and the only row it may be written to.
    public ulong Recipient;
    // Medical packs `Giver` applied to `Recipient` so far in this run. Cumulative, never a delta.
    public uint Count;

    // A squad holds four seats, so a run holds a few dozen packs at most. The ceiling is a bound on what a peer's
    // packet can cost the receiving machine's projection loop, not a protocol limit: a receipt above it is refused
    // as unusable instead of being drawn as an absurd row.
    public const uint MaxCount = 4096;

    // A receipt of nobody, a receipt addressed to its own giver (a pack this machine applied to itself is already its
    // own native bracket here - see `MedicalReceiptLedger.NoteApplied`), and a count of zero are all refused: "no
    // pack" is an absence, and an absence is never published as a receipt.
    public bool IsUsable
    {
        get
        {
            if (Giver == 0UL || Recipient == 0UL) return false;
            if (Giver == Recipient) return false;
            return Count != 0 && Count <= MaxCount;
        }
    }
}

// What this machine knows about one receiver of an application it just bracketed. `SupplyTracker` answers it from the
// players its own hooks resolved; nothing here reads the game.
public struct MedicalReceiptTarget
{
    public bool Known;
    public bool InSlot;
    public bool IsBot;
    public bool IsLocal;
}

// The receipt at both ends of the wire, kept in one object because they are one rule seen twice:
//
//   outbound   what this machine applied to whom, per recipient, for the run (`NoteApplied`, `TryOutbound`)
//   inbound    what a peer told this machine it applied to this machine's own seat (`NoteReceived`, `Received`)
//
// They are separate dictionaries on purpose: an outbound count is this machine's own measurement and an inbound count
// is a peer's statement. Neither can be read as the other, and neither is ever written into the capture store - the
// inbound count reaches a row only through `Project`, which the display path calls on a *clone*.
//
// 1.19.77 fence: the two machines count their own expeditions, and neither counter says anything about the other's.
// The number the envelope carries for this packet is therefore the run of the seat the receipt is *addressed to* -
// the sender stamps the recipient's counter it has confirmed, the recipient accepts only its own current one - which is
// what makes a packet minted in the run that just ended unable to land in the new one. The other half of the same rule
// is on the sending side: a count accrued against one of the recipient's runs is never re-labelled with another
// (`TryOutbound`, `NoteApplied`).
public sealed class MedicalReceiptLedger
{
    // A squad is four seats. The ceiling leaves room for a seat that changed hands during the run and keeps a machine
    // from growing either dictionary without bound on a peer's say-so.
    public const int MaxEntries = 8;

    private struct Entry
    {
        public uint Count;
        // Outbound: the run of the *recipient* this machine's count was accrued against, so it is never re-labelled
        // into another of that player's runs. Inbound: this machine's own run, as the peer echoed it back.
        public uint Generation;
    }

    // recipient -> how many medical packs this machine applied to that player in this run.
    private readonly Dictionary<ulong, Entry> _outbound = new Dictionary<ulong, Entry>();
    // giver -> the highest cumulative count that giver stated for this machine's own seat, and the run it said it in.
    private readonly Dictionary<ulong, Entry> _inbound = new Dictionary<ulong, Entry>();

    // ---------------------------------------------------------------- outbound: this machine applied a pack

    // One successful native application, handed the receivers `PackApplyLedger` proved. A receipt is recorded for
    // every proven receiver that is a *remote human still in a slot* - the one seat this machine cannot write itself.
    // A bot, this machine's own seat and the pack user are refused, and so is a receiver whose player this machine
    // cannot resolve: the message is addressed to a player, and a lookup nobody can name is nobody.
    //
    // `recipientRun` answers the run counter this machine has confirmed for a receiving seat (`SquadExchange` answers it
    // from the handshake). The count is accrued against exactly that run: a seat this machine has seen start a new run
    // begins a new count at one, because the figure from the previous run described packs that run, and re-labelling it
    // with the new one would count somebody else's run on that player's row. A run this machine has not heard yet
    // answers `0`; the pack is still counted, and `TryOutbound` simply will not spend it until the seat's own counter is
    // known - a receipt with nothing to fence it by is not sent.
    //
    // Returns how many receipts were recorded (one per receiving seat), never how many rows were written here.
    public int NoteApplied(in PackApplyResult result, Func<ulong, MedicalReceiptTarget> target, Func<ulong, uint> recipientRun)
    {
        if (result.Outcome != PackApplyOutcome.Applied || target == null || recipientRun == null) return 0;
        IReadOnlyList<ulong> receivers = result.Receivers;
        if (receivers == null) return 0;
        int noted = 0;
        var seen = new HashSet<ulong>();
        for (int index = 0; index < receivers.Count; index++)
        {
            ulong receiver = receivers[index];
            if (receiver == 0UL || receiver == result.Owner || !seen.Add(receiver)) continue;
            MedicalReceiptTarget row = target(receiver);
            // The bracket already proved the health was given; what this asks is only whether the receiving seat is one
            // this machine may address: a resolved player, still slotted, not a bot, and not this machine itself.
            if (!row.Known || !row.InSlot || row.IsBot || row.IsLocal) continue;
            uint run = recipientRun(receiver);
            if (_outbound.TryGetValue(receiver, out Entry held))
            {
                if (held.Generation != run)
                {
                    // That seat is in a different run than the one this count was accrued in, so the old figure belongs
                    // to a run that ended there. It is dropped rather than relabelled: this pack is the first of the new
                    // count.
                    _outbound[receiver] = new Entry { Count = 1, Generation = run };
                    noted++;
                    continue;
                }
                if (held.Count >= MedicalReceipt.MaxCount) continue;
                held.Count++;
                _outbound[receiver] = held;
                noted++;
                continue;
            }
            if (_outbound.Count >= MaxEntries) continue;
            _outbound[receiver] = new Entry { Count = 1, Generation = run };
            noted++;
        }
        return noted;
    }

    // What this machine may tell that recipient now, if anything. The body carries no run counter of its own: the
    // envelope carries the *recipient's* run, which is the only counter that side can judge it by.
    //
    // Two refusals here, both of them the sending half of the fence above:
    //
    //   * `recipientRun` of zero - this machine has not confirmed that seat's own run counter yet, so there is no run to
    //     name and the packet would have to be labelled with this machine's own number, which is a different run;
    //   * a count accrued against another of that seat's runs - re-labelling it would put the previous run's packs on the
    //     new run's row.
    public bool TryOutbound(ulong giver, ulong recipient, uint recipientRun, out MedicalReceipt receipt)
    {
        receipt = default;
        if (giver == 0UL || recipient == 0UL) return false;
        if (!_outbound.TryGetValue(recipient, out Entry held) || held.Count == 0) return false;
        if (recipientRun == 0U || held.Generation != recipientRun) return false;
        receipt = new MedicalReceipt { Giver = giver, Recipient = recipient, Count = held.Count };
        return receipt.IsUsable;
    }

    public int OutboundRecipients => _outbound.Count;

    public uint OutboundTo(ulong recipient)
        => recipient != 0UL && _outbound.TryGetValue(recipient, out Entry held) ? held.Count : 0U;

    // ---------------------------------------------------------------- inbound: a peer applied a pack to this seat

    // One receipt from one peer. Everything the message may not say is refused here, once:
    //
    //   * it must name this machine's own seat - a receipt addressed to anybody else would put a pack on a row this
    //     machine does not measure, which is how one receiver's packs would land on another's (`Recipient`);
    //   * it must come from the player it names as the giver - a peer may speak for its own applications and for nobody
    //     else's (`Giver == sender`);
    //   * a count of zero, or one above `MaxCount`, is not a measurement (`IsUsable`);
    //   * and the run it names is this machine's own (`run`, which the caller has already compared with its current run
    //     at the door - a packet from the run that ended cannot reach this method);
    //   * inside one run the highest count wins (a duplicate, a re-send and a reordered packet are the same message),
    //     and an entry left over from an earlier run of this machine is replaced rather than merged: it described packs
    //     of a run that is over.
    public bool NoteReceived(in MedicalReceipt receipt, ulong sender, ulong local, uint run)
    {
        if (local == 0UL || sender == 0UL || sender == local) return false;
        if (!receipt.IsUsable) return false;
        if (receipt.Recipient != local) return false;
        if (receipt.Giver != sender) return false;
        if (_inbound.TryGetValue(sender, out Entry held))
        {
            if (run == held.Generation)
            {
                if (receipt.Count <= held.Count) return false;
                held.Count = receipt.Count;
                _inbound[sender] = held;
                return true;
            }
            _inbound[sender] = new Entry { Count = receipt.Count, Generation = run };
            return true;
        }
        if (_inbound.Count >= MaxEntries) return false;
        _inbound[sender] = new Entry { Count = receipt.Count, Generation = run };
        return true;
    }

    // How many medical packs this machine's own seat has been told it received, summed over the givers. Each giver
    // contributes at most one entry, so two givers add up and neither can reduce the other's figure.
    public long Received()
    {
        long total = 0;
        foreach (Entry entry in _inbound.Values) total += entry.Count;
        return total;
    }

    public uint ReceivedFrom(ulong giver)
        => giver != 0UL && _inbound.TryGetValue(giver, out Entry held) ? held.Count : 0U;

    public int Givers => _inbound.Count;

    // ---------------------------------------------------------------- lifetime

    // A seat that left the squad: what this machine still OWED it goes, because that count was addressed to a player who
    // is no longer in this expedition and `TryOutbound` must not spend it on a later occupant of the seat.
    //
    // What that seat TOLD this machine about this machine's own seat stays (1.19.79). The two halves are not the same
    // fact: an outbound count is a claim about a receiver that still has to be delivered, while an inbound count is "N
    // packs this player applied to me, and I consumed them". The pack was consumed; the giver's seat leaving the squad
    // cannot un-consume it, and the row is this machine's own - dropping the entry made a proved pack fall back to zero on
    // the HUD and in the settlement of anybody who had not settled yet. A later occupant of that seat is a different
    // lookup and inherits nothing, and the same lookup returning inside this run can only re-state its cumulative count:
    // the highest wins, so a re-send is never added twice.
    //
    // One lookup at a time, and only for a seat a roster that actually answered said is gone: a frame whose roster read
    // came back empty is not a squad that left, and `SquadExchange.Prune` never calls this for one. `Clear()` - a confirmed
    // new expedition, a new lobby or a new role - is the fence that drops both halves, because then the run itself ended.
    public bool Forget(ulong owner)
    {
        if (owner == 0UL) return false;
        return _outbound.Remove(owner);
    }

    public void Clear()
    {
        _outbound.Clear();
        _inbound.Clear();
    }

    // ---------------------------------------------------------------- the one projection

    // The inbound count, added to the row this machine draws for its own seat - a *clone* made by
    // `CombatMerge.Project`, never the capture store. A received pack is a pack this player consumed, so the total and
    // the medical part grow by the same amount: `CreditSelfSupply(Medical)` is the write the native bracket pays
    // through, which keeps `SelfSupplyUses == SelfAmmoUses + SelfToolUses + SelfMedicalUses` true and makes the
    // medical figure a counted one instead of the `?` an unmeasured kind prints.
    //
    // Returns how many packs were added (0 when there is nothing to add).
    public static int Project(ImpactCounters own, long count)
    {
        if (own == null || count <= 0) return 0;
        long room = Math.Min(count, MedicalReceipt.MaxCount);
        own.SelfMedicalComplete = false; // a peer receipt is evidence of a witnessed use, not full coverage
        for (long index = 0; index < room; index++) own.CreditSelfSupply(SupplyPackKind.Medical);
        return (int)room;
    }
}
