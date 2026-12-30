using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// 1.19.73: what this machine can read of one player's resource pack, taken from that player's own (synced)
// backpack. `Known` is false whenever any hop of that read failed; nothing is guessed in that case.
//
// `Item`/`ItemId` are the item's identity (the native instance pointer plus the game-data id), so a charge count
// is only ever compared with the count of *the same item*: an emptied pack that is replaced by a full one changes
// the identity, and that is a new baseline instead of a consumption.
public struct ResourcePackReading
{
    public bool Known;
    public long Item;
    public uint ItemId;
    // `PlayerAmmoStorage.ResourcePackAmmo.BulletsInPack`: the charges that are really left in the item now.
    public int Uses;
    // `Gear.ResourcePackFirstPerson.m_packType` (or, when the synced instance has no such component, the
    // same kind read from the loaded prefabs of the same item id through `ResourcePackKindResolver`), as
    // the interop enum's own number. Never an item name or a hard-coded id.
    public int PackType;
    // The slot no longer holds an item instance (the last charge cleared it), while `Uses` is still the
    // player's readable resource-pack charge count. Only a 1 -> 0 drop on an identified health pack opens
    // a charge; every other cleared sample is a break.
    public bool SlotCleared;
}

// What one reading proved. Nothing here is a pack; `SpentHealthPack` is the only value that is a consumption
// credential, and even that one only opens a candidate set - it is not a pack either.
public enum PackReadingEvent
{
    Unreadable = 0,
    Baseline = 1,
    Unchanged = 2,
    // A charge of a pack that is not a health pack (an ammo pack, a tool refill). A real consumption, but never
    // a health pack and never the thing this release counts.
    SpentOtherPack = 3,
    // One or more charges of an identified health pack were really spent.
    SpentHealthPack = 4,
    Refilled = 5,
    Swapped = 6,
    // A drop this ledger refuses to read as a consumption (more charges than one reading can honestly explain).
    Ambiguous = 7,
    // The same item, restocked with a pack of another kind: a kind change, which is a break like a replacement.
    Retyped = 8,
}

// The numbers are the installed interop's own (`BepInEx/interop/Modules-ASM.dll`, `eResourceContainerSpawnType`):
// Health = 0, AmmoWeapon = 1, AmmoTool = 2, CommoditySmall = 3, ..., Disinfection = 9. They are named here so the
// ledger can be exercised without Unity; nothing else in the plugin depends on the numeric order.
//
// When the synced instance is not `ResourcePackFirstPerson` (a third-person/pickup copy or another mod's
// object), `SupplyTracker` reads the same item id's loaded prefabs through `ItemSpawnManager` and hands the
// `m_packType` of every `ResourcePackPickup`/`ResourcePackFirstPerson` component it finds here through
// `ResourcePackKindResolver`. One distinct kind is evidence; none or two conflicting kinds are not.
public static class ResourcePackType
{
    public const int Health = 0;
    public const int AmmoWeapon = 1;
    public const int AmmoTool = 2;
    public const int Disinfection = 9;

    public static bool IsHealthPack(int packType) => packType == Health;
}

// 1.19.99: the kind of a pack item whose synchronized instance does not cast to `ResourcePackFirstPerson`.
// The game's loaded prefabs of the same item id are asked for their native pack components; one distinct
// kind is evidence, zero or two conflicting kinds are not. No item name, path or id table is consulted.
public static class ResourcePackKindResolver
{
    public const int Unknown = -1;

    public static bool TryResolve(bool hasDirectKind, int directKind, IReadOnlyList<int> prefabKinds, out int packType)
    {
        packType = Unknown;
        if (hasDirectKind)
        {
            packType = directKind;
            return true;
        }
        if (prefabKinds == null) return false;
        int found = Unknown;
        for (int index = 0; index < prefabKinds.Count; index++)
        {
            int kind = prefabKinds[index];
            if (kind < 0) continue;
            if (found == Unknown) { found = kind; continue; }
            if (found != kind) { packType = Unknown; return false; }
        }
        if (found == Unknown) return false;
        packType = found;
        return true;
    }
}

// 1.19.73: the resource pack that was opened on ANOTHER machine.
//
// Why one more heal rule cannot answer this (the reason the first attempt at this release was rejected):
// `Dam_PlayerDamageBase.ReceiveAddHealth` - the native `Dam_SyncedDamageBase.AddHealth(amount, source)` channel -
// is what every giver-sourced heal travels on. A medkit uses it, and so does a syringe that another mod applies to
// a teammate (`SyringeForTeammates`' `syncedDamage.AddHealth(..., local)`), a disinfection pack, a resource locker
// and every other trickle heal. "A player healed somebody" therefore never names a pack; 1.19.41 counted those and
// one expedition reported 1319 medical packs against ~1114 units of health that could have been lost at all.
//
// The credential is the item itself. Every machine holds a synced copy of every player's backpack
// (`PlayerBackpackManager.TryGetBackpack`), that copy's resource-pack slot carries the game's own pack item
// (`BackpackItem.Instance` cast to `Gear.ResourcePackFirstPerson`), the item names its kind in `m_packType`, and
// `PlayerAmmoStorage.ResourcePackAmmo.BulletsInPack` is how many charges it has left. The installed ForgeCore mod
// reads exactly that trio off a *teammate's* backpack (`ForgeUI.TeammateGearReading.PackOf` / `ReadPackKind`),
// which is the proof that this machine can read it off somebody else's pack and not only off its own.
//
// TWO questions, answered apart (the second one is what the second review of this release found wrong):
//
//   how many charges were spent   one, per real drop of `BulletsInPack` on one identified health-pack item. This is
//                                 a fact this machine read; it is the credential, and it is never a pack on its own.
//   who received that charge      NOT knowable in general. A pack that was opened for a group heals several
//                                 teammates, and a syringe from the same player heals one - and both arrive as the
//                                 same giver-sourced heal. There is no native triple on the host that names the
//                                 opener, the pack and the receiver of one application: `ApplyPack` calls
//                                 `GiveHealth` per receiver *on the opener's machine*, and that per-receiver call is
//                                 not replicated as a triple. So a charge whose window holds two distinct healed
//                                 players is a conflict, and a conflict is dropped - it is never written as "both of
//                                 them" (that is exactly the AOE assumption that would pay a syringe's patient out of
//                                 somebody else's pack) and never written as "one of them" (a guess). Only a window
//                                 that closes with exactly one distinct candidate writes one pack, to that one row.
//
// That is why nothing is written on the heal callback either. A charge opens a candidate set; heals join it; the set
// closes when the window expires or when the same player spends the next charge, and only then is it decided. The
// close is executed by `Settle`, which production calls every frame (`SupplyTracker.SettleRemotePacks` from
// `PanelBehaviour.Update`) and whose result the settlement page therefore always sees - a window with no further
// event must still be settled, so the flush is a real call in the frame, not a note in this comment.
//
// The bounds, each of which is a way this could otherwise be a fabrication:
//
//   identified item   only `m_packType == Health` opens a candidate set. An ammo pack, a tool refill and a
//                     disinfection pack are real consumptions of the same slot (`SpentOtherPack`) and are never
//                     counted here, and a pack item whose kind cannot be read is not counted either.
//   real charge       the credit needs a *drop* of `BulletsInPack` on the same item. The first reading of an item
//                     is the baseline and counts nothing.
//   one generation    only "same item, same kind, no increase, not unreadable, not an unexplained drop, not a charge
//                     of another kind" continues a pairing. Everything else is a break: the open set, the heals
//                     still waiting for a charge and the item's own state are dropped and the next reading is a
//                     baseline. Without that, a player who injects A out of a tool-pack slot and then opens a health
//                     pack for B would have A paid out of B's charge - the counterexample this review recorded.
//   not local         the player who spent the charge is neither this machine's own seat nor a bot this machine
//                     simulates. Those are bracketed here by `PackApplicationPatches` and crediting the
//                     replicated heal beside that bracket would count one pack twice.
//   not inside one   no application of this machine is open around the heal, for the same reason.
//   counted row       the receiver's row is one this machine publishes (`CombatTracker.ShouldTrack`): the host
//                     publishes every slotted player, a client only itself.
//   benefit           the heal really moved the receiver's health. A pack opened on a full player consumed the
//                     item and benefited nobody, exactly like a full ammo or tool pack.
//   one receiver      the candidate set closes with exactly one distinct player. Two or more is a conflict and is
//                     dropped (counted in `Conflicts`), zero is a charge that healed nobody this machine saw
//                     (`Unpaired`). The pair is per player and inside `PairSeconds`, oldest first, because the
//                     ammo-storage sync and the replicated heal travel as separate packets.
//   a wait needs a    a heal is only ever held - as a candidate of an open charge or as a wait for one - while this
//   readable pack     machine holds a readable health-pack baseline for that player (`Seen`, and its kind is
//                     `Health`). A heal that arrives before that player's slot was ever read, while the slot is known
//                     to hold another kind, or across a failed read, is refused (`NoteHeal` answers false, so the
//                     caller prints no candidate line either). Queuing it instead would let the first charge of
//                     whatever pack this machine reads next pay for it - the counterexample the closure review
//                     recorded (a syringe's patient credited from a health pack that was never theirs).
//   a baseline is new the first reading of an item inherits nothing: whatever was still waiting when it was taken was
//                     seen while this machine had read no item at all, so no charge of this item can be theirs. It is
//                     counted in `Unmatched` and dropped by `Baseline`, not turned into candidates of this item's
//                     first consumption.
// Nothing here binds a game type: the whole rule - including the write into the receiving row, which is
// `MedicalPackCredit.Apply`, the same function the native bracket pays through - is exercised without Unity.
public sealed class MedicalPackEvidence
{
    // How long a heal waits for its charge, and how long one spent charge keeps collecting candidates, in seconds.
    public const double PairSeconds = 2.0;
    // More charges than this in one reading is not a consumption this ledger can honestly explain.
    public const int MaxChargesPerReading = 8;
    public const int MaxWaiting = 6;
    // Past this many distinct candidates the answer is a conflict anyway; the extra ones are not recorded.
    public const int MaxCandidates = 8;
    public const int MaxGivers = 8;

    private struct Heal
    {
        public ulong Receiver;
        public double At;
    }

    // The candidate receivers of one spent charge. Distinct players, in the order they healed. The set is closed -
    // and only then read - when the window expires or the same player spends the next charge; two candidates inside
    // it can never both be credited.
    private sealed class Window
    {
        public double OpenedAt;
        public long Generation;
        public readonly List<ulong> Order = new List<ulong>();

        // A receiver already in the set is one candidate, not two. A candidate past the bound is still a conflict,
        // so it need not be stored: two is already more than one.
        public bool Add(ulong receiver)
        {
            for (int index = 0; index < Order.Count; index++)
                if (Order[index] == receiver) return false;
            if (Order.Count < MaxCandidates) Order.Add(receiver);
            return true;
        }
    }

    private sealed class Giver
    {
        public bool Seen;
        public long Item;
        public uint ItemId;
        public int PackType;
        public int Uses;
        public double LastSeen;
        // Which readable item the state above belongs to. Every break starts a new generation; nothing crosses it.
        public long Generation;
        // The charge whose candidate set is still open.
        public Window Open;
        // Heals seen from this player with no charge to pay them yet, oldest first.
        public readonly List<Heal> Waiting = new List<Heal>();
        // The last charge is waiting for its cleared-slot 0: the slot is empty while the readable count still says
        // one (the inventory clear can arrive before the storage sync). The wait starts at `ClearedAt` and is bounded
        // by `PairSeconds`; a repeated empty-slot message does not renew it.
        public bool ClearedWaiting;
        public double ClearedAt;
    }
    // The write into a row: the same object the native bracket pays through, so one pack on a row looks the same
    // whichever machine opened it. Negative serials are this path's own key space - the bracket's `PackBracket.Id`
    // is positive - so the shared replay guard can never confuse one for the other.
    private readonly MedicalPackCredit _credit;
    private readonly Func<ulong, MedicalRowCandidate> _rows;
    private readonly Dictionary<ulong, Giver> _givers = new Dictionary<ulong, Giver>();
    private long _serial;

    public MedicalPackEvidence(MedicalPackCredit credit, Func<ulong, MedicalRowCandidate> rows)
    {
        _credit = credit;
        _rows = rows;
    }

    // Charges this machine proved were spent from an identified health pack.
    public long Charges { get; private set; }
    // Packs written to a receiving row through `MedicalPackCredit`.
    public long Packs { get; private set; }
    // Heals that had a charge but whose row this machine does not hold, or does not hold in a slot. Never retried
    // onto another row.
    public long Skipped { get; private set; }
    // The same receiver offered twice inside one set - one candidate, and the fact that a callback repeated.
    public long Duplicates { get; private set; }
    // Candidate sets that closed with more than one distinct receiver: a pack went to somebody, and this machine
    // cannot say who. Nothing was written for them.
    public long Conflicts { get; private set; }
    // Heals that never met a charge inside their own half of the pairing window (the missing-charge direction).
    public long Unmatched { get; private set; }
    // Charges that closed with no heal at all (the missing-heal direction).
    public long Unpaired { get; private set; }
    // Pairings that ended because the item, its kind or the read itself changed. Every one of them dropped a
    // candidate set, a waiting heal, or both; the count is what makes the conservative drop visible.
    public long Breaks { get; private set; }

    public void Clear()
    {
        _givers.Clear();
        _serial = 0;
        Charges = Packs = Skipped = Duplicates = Conflicts = Unmatched = Unpaired = Breaks = 0;
    }

    // One reading of one player's resource pack. The first reading of an item, a refill, a replacement, a kind
    // change, an unreadable sample and an unexplained drop all break the pairing; a drop on an identified health
    // pack opens a candidate set - it is still not a pack.
    public PackReadingEvent Observe(ulong giver, ResourcePackReading reading, double now)
    {
        if (giver == 0UL || !double.IsFinite(now)) return PackReadingEvent.Unreadable;
        Giver row = Row(giver);
        Mature(row, now);
        if (!reading.Known || reading.Uses < 0)
        {
            // A sample this machine could not read proves nothing, and it also ends the pairing: the state it would
            // have continued described an item that is no longer being read, so a heal that waited for a charge
            // cannot be paid out of whatever appears next.
            Break(row);
            return PackReadingEvent.Unreadable;
        }
        if (!reading.SlotCleared && row.ClearedWaiting) row.ClearedWaiting = false;
        if (reading.SlotCleared)
        {
            // 1.19.99: the last charge of a pack clears its slot. Only a known health pack that had exactly one
            // charge left and whose readable storage count is now zero is that last charge; a cleared slot with no
            // baseline, another kind, another count or an unchanged count proves nothing and breaks the pairing.
            if (!row.Seen || reading.Uses > row.Uses) { Break(row); return PackReadingEvent.Unreadable; }
            if (reading.Uses == row.Uses)
            {
                // A cleared slot whose readable count did not move proves no new consumption. A health pack whose
                // last charge is still pending (1 -> 0 with the inventory clear arriving before the storage sync)
                // keeps its baseline so that zero can still be read as this pack's last charge, but only inside the
                // existing PairSeconds wait opened at the first empty-slot reading; a repeated empty-slot message
                // does not renew it. A zero already counted stays counted; every other cleared sample breaks.
                if (row.Uses == 0) return PackReadingEvent.Unchanged;
                if (row.Uses == 1 && ResourcePackType.IsHealthPack(row.PackType))
                {
                    if (!row.ClearedWaiting) { row.ClearedWaiting = true; row.ClearedAt = now; }
                    row.LastSeen = now;
                    return PackReadingEvent.Unchanged;
                }
                Break(row);
                return PackReadingEvent.Unreadable;
            }
            if (reading.Uses != 0 || row.Uses != 1)
            {
                bool tooMany = row.Uses - reading.Uses > MaxChargesPerReading;
                Break(row);
                return tooMany ? PackReadingEvent.Ambiguous : PackReadingEvent.Unreadable;
            }
            row.ClearedWaiting = false;
            row.Uses = 0;
            row.LastSeen = now;
            if (!ResourcePackType.IsHealthPack(row.PackType))
            {
                Break(row);
                return PackReadingEvent.SpentOtherPack;
            }
            Charges += 1;
            OpenCharge(row, now);
            return PackReadingEvent.SpentHealthPack;
        }
        if (!row.Seen)
        {
            // 1.19.73 fix (closure review): the first reading of an item is a baseline and nothing else - and it is
            // also the end of anything that was waiting, because such a heal was seen while this machine had read no
            // item at all, so no charge of this item can be the one it waited for (`Baseline` drops it).
            Baseline(row, reading, now);
            return PackReadingEvent.Baseline;
        }
        if (row.Item != reading.Item || row.ItemId != reading.ItemId)
        {
            Break(row);
            Baseline(row, reading, now);
            return PackReadingEvent.Swapped;
        }
        if (row.PackType != reading.PackType)
        {
            // Same item, another kind: the slot now holds a pack that is not the one this state described.
            Break(row);
            Baseline(row, reading, now);
            return PackReadingEvent.Retyped;
        }
        if (reading.Uses > row.Uses)
        {
            Break(row);
            Baseline(row, reading, now);
            return PackReadingEvent.Refilled;
        }
        if (reading.Uses == row.Uses)
        {
            row.LastSeen = now;
            return PackReadingEvent.Unchanged;
        }
        int spent = row.Uses - reading.Uses;
        row.Uses = reading.Uses;
        row.LastSeen = now;
        if (spent > MaxChargesPerReading)
        {
            // A drop this large is not one application's charges; the count is left as it is read and the pairing
            // this state described is over.
            Break(row);
            return PackReadingEvent.Ambiguous;
        }
        if (!ResourcePackType.IsHealthPack(reading.PackType))
        {
            // A real charge of a pack that is not a health pack. The slot holds no health pack now, so nothing that
            // waited for one may be paid by a health pack that arrives later.
            Break(row);
            return PackReadingEvent.SpentOtherPack;
        }
        Charges += spent;
        OpenCharge(row, now);
        return PackReadingEvent.SpentHealthPack;
    }

    // One charge is one application: a later charge by the same player closes this set first, so two adjacent
    // packs never share a callback. The heals that arrived before this charge was observed belong to it.
    private void OpenCharge(Giver row, double now)
    {
        if (row.Open != null) Decide(row, row.Open);
        var window = new Window { OpenedAt = now, Generation = row.Generation };
        for (int index = 0; index < row.Waiting.Count; index++) window.Add(row.Waiting[index].Receiver);
        row.Waiting.Clear();
        row.Open = window;
    }

    // One giver-sourced heal that this machine did not bracket. Returns whether the evidence path owns the heal - it
    // is now a candidate of an open charge, or it is waiting for one - so the caller does not also print the
    // unbracketed line for a heal something else is deciding about. Nothing is written here in either case: the
    // receiving row is written when the candidate set closes and only one candidate is in it.
    //
    // 1.19.73 fix (closure review): a heal is only ever taken while this machine holds a readable HEALTH-pack baseline
    // for that player. A heal that arrives before that player's slot was ever read, while the slot is known to hold
    // another kind, or after a failed read is refused here - `false`, so the caller prints no candidate line either -
    // instead of being queued. Queued, it would be paid by the first charge of whatever pack this machine reads next,
    // which is exactly the counterexample the review recorded: heal A out of a syringe, then a health pack's own first
    // consumption, and A is credited a pack it never received. `Unmatched` is not charged for a refusal: nothing ever
    // waited.
    public bool NoteHeal(ulong giver, ulong receiver, double now)
    {
        if (giver == 0UL || receiver == 0UL || !double.IsFinite(now)) return false;
        Giver row = Row(giver);
        Mature(row, now);
        // The one fact both branches below share. An open set can only exist after a health-pack reading, so this is
        // not a narrowing of that case - it is the same condition stated once, for the case where no charge has been
        // read yet.
        if (!row.Seen || !ResourcePackType.IsHealthPack(row.PackType)) return false;
        if (row.Open != null)
        {
            // Two distinct healed players inside one charge is not evidence for both (see the header): the set
            // keeps them and `Decide` drops the set. The same receiver twice is one candidate.
            if (!row.Open.Add(receiver)) Duplicates++;
            return true;
        }
        for (int index = 0; index < row.Waiting.Count; index++)
        {
            if (row.Waiting[index].Receiver != receiver) continue;
            // The same receiver healed twice before any charge was seen is one candidate, not two: the charges are
            // what say how many packs there were.
            Duplicates++;
            return true;
        }
        if (row.Waiting.Count >= MaxWaiting)
        {
            Unmatched++;
            row.Waiting.RemoveAt(0);
        }
        row.Waiting.Add(new Heal { Receiver = receiver, At = now });
        return true;
    }

    // A read of that player's pack failed outside a sample (no backpack, no pack item, a slot this build cannot
    // read). The ledger has to hear about it: silence would let a heal that waited on the old item be paid by the
    // next pack this machine happens to read.
    public void Unreadable(ulong giver, double now)
    {
        if (giver == 0UL || !double.IsFinite(now)) return;
        Giver row = Row(giver);
        Mature(row, now);
        Break(row);
    }

    // The lightweight maturity pass production runs every frame and before the settlement page is read. A candidate
    // set that has been open for longer than the pairing window can no longer grow, so this is the moment it is
    // decided - including the case where no further callback ever arrives.
    public void Settle(double now)
    {
        if (!double.IsFinite(now) || _givers.Count == 0) return;
        foreach (KeyValuePair<ulong, Giver> entry in _givers) Mature(entry.Value, now);
    }

    // The heal this machine is still waiting to decide about, for the diagnostic line.
    public bool WaitingOnCharge(ulong giver, ulong receiver)
    {
        if (!_givers.TryGetValue(giver, out Giver row)) return false;
        for (int index = 0; index < row.Waiting.Count; index++)
            if (row.Waiting[index].Receiver == receiver) return true;
        return false;
    }

    // The candidate set closes. Exactly one distinct receiver is the only shape this machine can attribute to the
    // charge; two or more is a pack that went to somebody this machine cannot name, and is dropped instead of being
    // written to all of them (an AOE assumption) or to one of them (a guess).
    private void Decide(Giver row, Window window)
    {
        if (ReferenceEquals(row.Open, window)) row.Open = null;
        if (window == null) return;
        int candidates = window.Order.Count;
        if (candidates == 1) { Pay(window.Order[0]); return; }
        if (candidates == 0) { Unpaired++; return; }
        Conflicts++;
    }

    private bool Pay(ulong receiver)
    {
        if (receiver == 0UL || _rows == null || _credit == null) { Skipped++; return false; }
        var payload = new PackApplyResult
        {
            Outcome = PackApplyOutcome.Applied,
            PackId = --_serial,
            Receivers = new ulong[] { receiver },
        };
        int credited = _credit.Apply(payload, _rows);
        if (credited <= 0) { Skipped++; return false; }
        Packs += credited;
        return true;
    }

    // 1.19.73: one edge, one generation. Anything that is not "the same item, the same kind, a real drop" ends the
    // pairing here: the open candidate set is decided as it stands (it can no longer grow), and the heals still
    // waiting for a charge are dropped - their charge, if one comes, belongs to a different item or kind.
    private void Break(Giver row)
    {
        if (row.Open != null) Decide(row, row.Open);
        row.Generation++;
        Breaks++;
        Unmatched += row.Waiting.Count;
        row.Waiting.Clear();
        row.Seen = false;
        row.ClearedWaiting = false;
    }

    // 1.19.73 fix (closure review): the first reading of an item inherits nothing. A heal that was still waiting when
    // it was taken was seen while this machine had read no item at all (a break empties the list before it gets here),
    // so no charge of this item can be the one it waited for: it is counted in the missing-charge direction and
    // dropped here instead of becoming a candidate of this item's first consumption. The refusal in `NoteHeal` is what
    // keeps such a heal out in the first place; this is the same fact kept as an invariant of the ledger itself.
    private void Baseline(Giver row, ResourcePackReading reading, double now)
    {
        if (row.Waiting.Count > 0)
        {
            Unmatched += row.Waiting.Count;
            row.Waiting.Clear();
        }
        row.Seen = true;
        row.Item = reading.Item;
        row.ItemId = reading.ItemId;
        row.PackType = reading.PackType;
        row.Uses = reading.Uses;
        row.LastSeen = now;
        row.ClearedWaiting = false;
    }

    private void Mature(Giver row, double now)
    {
        if (row.ClearedWaiting && !(now - row.ClearedAt <= PairSeconds)) Break(row);
        if (row.Open != null && !(now - row.Open.OpenedAt <= PairSeconds)) Decide(row, row.Open);
        for (int index = row.Waiting.Count - 1; index >= 0; index--)
            if (!(now - row.Waiting[index].At <= PairSeconds))
            {
                Unmatched++;
                row.Waiting.RemoveAt(index);
            }
    }

    private Giver Row(ulong giver)
    {
        if (_givers.TryGetValue(giver, out Giver row)) return row;
        if (_givers.Count >= MaxGivers) DropStalest();
        row = new Giver();
        _givers[giver] = row;
        return row;
    }

    private void DropStalest()
    {
        ulong stalest = 0UL;
        double oldest = double.PositiveInfinity;
        foreach (KeyValuePair<ulong, Giver> entry in _givers)
        {
            if (!(entry.Value.LastSeen <= oldest)) continue;
            oldest = entry.Value.LastSeen;
            stalest = entry.Key;
        }
        if (stalest != 0UL)
        {
            // A pairing this machine gave up on is a break like any other: never carried onto another player.
            Break(_givers[stalest]);
            _givers.Remove(stalest);
        }
    }
}
