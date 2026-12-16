using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// 1.19.80 (task E): one figure only a player's own machine can state - how many distinct enemies that player's hitting
// pellets passed through, over that player's pellets that hit anything - plus, from task E2, the same pair for the
// weapons that really have one.
//
// Why a packet of its own. `SyncSnapshot` is read at an exact length on both ends, so a member appended to it - or a
// version bump - would make every row of this build unreadable to a peer that speaks the row format, and the row layout
// of an older build is off limits. The pair therefore rides beside the row in the same envelope, in a kind of its own:
// a peer that does not know the kind reads the header, answers `Unknown` and consumes the packet, exactly as a v8 peer
// answers the pack kinds (kind 3) and the host's scan-round grouping (kind 5). No row, no pack kind, no receipt and no
// greeting of this build changes shape, and a squad with no mod on the other end is sent nothing new: the gate that
// decides who may be spoken to is the same one the rows already go through.
//
// Who may send it: the machine whose own player the row describes, and nobody else. `Owner` is therefore always the
// sender itself, and a report that names anybody else is refused at the door - no machine can put a figure onto a
// another player's row. `SenderRun` is the sending machine's own run counter; the receiving side compares it with the
// counter its handshake already holds for that peer and never adopts it, so a report can neither establish, advance
// nor repair a run, and a pair minted in the sender's previous expedition cannot land in this one.
public struct PenetrationReport
{
    // The player this pair describes: always the sender.
    public ulong Owner;
    // Σ over that player's hitting pellets of how many *distinct* enemies each pellet touched. This total is the whole
    // row's, across every weapon, and it is the only figure a squad aggregate may add up: a share of a rate is not a
    // rate, so the settlement adds `Hits` and `Pellets` and divides once.
    public long Hits;
    // That player's pellets that hit anything. The denominator of the printed ratio.
    public long Pellets;
    // The sending machine's own run counter, compared and never adopted.
    public uint SenderRun;
    // 1 when the pair is a measurement. A zero is an absence and is refused rather than printed as a rate of zero.
    public byte Observed;
    // How many of the three slot bodies below carry a pair. Always 0..MaxSlots.
    public byte SlotCount;
    // Padding, so every field that follows is aligned the same way on every build.
    public ushort Reserved;
    // The per-weapon pairs, in a fixed 3-slot block. A slot this machine has no confirmed pair for is left at its
    // default and `SlotCount` counts only the ones that are filled, so the body has one size on every build and an
    // unknown weapon still costs nothing.
    public PenetrationSlot Slot1, Slot2, Slot3;

    public const long MaxFigure = 4294967296L;
    public const int MaxSlots = 3;

    // `Hits >= Pellets` is the invariant the collecting side maintains (`AddPenetration` throws on it): one hitting
    // pellet passes through one or more enemies, never fewer.
    public bool IsUsable
        => Owner != 0UL && Observed == 1 && Pellets > 0L && Hits >= Pellets && Hits <= MaxFigure && SenderRun != 0U
           && SlotCount <= MaxSlots;

    public bool SlotIsUsable(in PenetrationSlot slot)
        => slot.Observed == 1 && slot.Pellets > 0L && slot.Hits >= slot.Pellets && slot.Hits <= MaxFigure;
}

// One weapon's own pair. The identity is the pair the row itself is keyed by: the slot the weapon sat in, the game's
// archetype id for it, and - for a weapon the game exposes no id for (an EWC-managed one) - the gear category its
// damage records carry. A pair is only ever applied to the row's weapon that answers to the same identity, so the two
// weapons that share slot 1 across a run never inherit each other's figures.
public struct PenetrationSlot
{
    public byte Slot;          // the row's own slot numbering: 1 primary, 2 special, 3 class, 4 melee
    public byte Observed;      // 1 when this slot body carries a pair
    public ushort Reserved;
    public uint WeaponId;      // `WeaponCombatStats.ArchetypeId`
    public uint GearCategory;  // `WeaponCombatStats.GearCategoryId`, for the EWC-managed case
    public long Hits;
    public long Pellets;
}

// What this machine was told about another seat's own pairs, per described player, and per run of that player's machine.
//
// This is the receiving half only. Nothing here creates a row: an entry is keyed by a lookup this machine already has a
// cached row for, and every slot entry is additionally keyed by the identity of the weapon the row holds in that slot
// at the moment it arrives. A row that swapped its primary drops the primary pair it held - `NoteReceived` replaces the
// slot table rather than merging into it - so the pair of a weapon that is no longer equipped cannot be printed beside
// it. A slot nobody sent a pair for stays absent, and absence is drawn as a dash, never as a zero or as the row total.
public sealed class PenetrationReportInbox
{
    // At most one squad, so at most a few entries. Bounded so a peer that names lookups it never sent a row for cannot
    // grow this table without limit.
    private const int Capacity = 8;
    // The accepted report itself is the entry: its fixed three-slot body holds the validated weapon pairs, so a
    // duplicate or resend reuses that same shape instead of allocating dictionaries or a per-send entry object.
    private readonly Dictionary<ulong, PenetrationReport> _rows = new Dictionary<ulong, PenetrationReport>();

    public int Count => _rows.Count;

    public void Clear() => _rows.Clear();

    // A seat that left the roster takes its pairs with it: the next human in that slot must not inherit them.
    public bool Forget(ulong owner) => _rows.Remove(owner);

    // Which weapon a row holds in one slot, for the identity check below. `false` means the row holds no weapon there,
    // and then no pair for that slot is taken at all.
    public delegate bool SlotIdentity(byte slot, out uint weaponId, out uint gearCategory);

    // True only when this body moved something forward. Inside one run both totals and both coordinates of any
    // already-held same-identity slot must stay non-decreasing; a regression in either refuses the whole body rather
    // than splicing hits from one packet with pellets from another. A duplicate changes nothing and returns false; a
    // new run resets totals and slots even when its figures are smaller, while an older run is refused as over.
    //
    // `identity` is asked per slot, so a body can only fill the slot of the weapon the row really holds there. A
    // legal weapon swap changes the identity and is taken as a whole; an absent or unidentifiable slot is dropped.
    public bool NoteReceived(in PenetrationReport report, SlotIdentity identity)
    {
        if (!report.IsUsable) return false;
        bool known = _rows.TryGetValue(report.Owner, out PenetrationReport held);
        if (known)
        {
            if (report.SenderRun < held.SenderRun) return false;
            if (report.SenderRun == held.SenderRun
                && (report.Hits < held.Hits || report.Pellets < held.Pellets)) return false;
        }
        else if (_rows.Count >= Capacity) return false;

        // Validate before writing. The slot table is rebuilt from this body every time, so a slot the sender no longer
        // fills (or fills with another weapon) is dropped rather than carried forward.
        PenetrationReport next = report;
        next.SlotCount = 0;
        bool sameRun = known && report.SenderRun == held.SenderRun;
        for (int index = 0; index < report.SlotCount; index++)
        {
            PenetrationSlot slot = SlotAt(report, index);
            if (!report.SlotIsUsable(slot)) continue;
            if (!identity(slot.Slot, out uint weaponId, out uint gearCategory)) continue;
            if (slot.WeaponId != weaponId || slot.GearCategory != gearCategory) continue;
            if (sameRun && TrySlot(held, slot.Slot, out PenetrationSlot before)
                && before.WeaponId == slot.WeaponId && before.GearCategory == slot.GearCategory
                && (slot.Hits < before.Hits || slot.Pellets < before.Pellets)) return false;
            StoreSlot(ref next, slot);
        }

        if (known && report.SenderRun == held.SenderRun && SameBody(held, next)) return false;
        _rows[report.Owner] = next;
        return true;
    }

    private static PenetrationSlot SlotAt(in PenetrationReport body, int index)
        => index == 0 ? body.Slot1 : index == 1 ? body.Slot2 : body.Slot3;

    private static bool TrySlot(in PenetrationReport body, byte slot, out PenetrationSlot found)
    {
        for (int index = 0; index < body.SlotCount; index++)
        {
            PenetrationSlot held = SlotAt(body, index);
            if (held.Slot != slot) continue;
            found = held;
            return true;
        }
        found = default;
        return false;
    }

    private static void StoreSlot(ref PenetrationReport body, in PenetrationSlot slot)
    {
        for (int index = 0; index < body.SlotCount; index++)
        {
            PenetrationSlot held = SlotAt(body, index);
            if (held.Slot != slot.Slot) continue;
            if (index == 0) body.Slot1 = slot;
            else if (index == 1) body.Slot2 = slot;
            else body.Slot3 = slot;
            return;
        }
        if (body.SlotCount == 0) body.Slot1 = slot;
        else if (body.SlotCount == 1) body.Slot2 = slot;
        else body.Slot3 = slot;
        body.SlotCount++;
    }

    private static bool SameBody(in PenetrationReport a, in PenetrationReport b)
    {
        if (a.Hits != b.Hits || a.Pellets != b.Pellets || a.SlotCount != b.SlotCount) return false;
        for (int index = 0; index < b.SlotCount; index++)
        {
            PenetrationSlot slot = SlotAt(b, index);
            if (!TrySlot(a, slot.Slot, out PenetrationSlot held)) return false;
            if (held.Observed != slot.Observed || held.WeaponId != slot.WeaponId
                || held.GearCategory != slot.GearCategory || held.Hits != slot.Hits || held.Pellets != slot.Pellets)
                return false;
        }
        return true;
    }

    // Which run of that peer's machine the held pair was counted in. The projection asks this so a pair from an
    // expedition this machine no longer holds a counter for is never printed beside today's row.
    public bool TryGetRun(ulong owner, out uint run)
    {
        if (_rows.TryGetValue(owner, out PenetrationReport held))
        {
            run = held.SenderRun;
            return true;
        }
        run = 0U;
        return false;
    }

    public bool TryGet(ulong owner, out long hits, out long pellets)
    {
        if (_rows.TryGetValue(owner, out PenetrationReport held))
        {
            hits = held.Hits;
            pellets = held.Pellets;
            return true;
        }
        hits = 0L;
        pellets = 0L;
        return false;
    }

    // One weapon's pair, and only when the identity still matches what the row holds: a caller that asks about the
    // weapon the row carried five minutes ago gets nothing rather than that weapon's old figures.
    public bool TryGetSlot(ulong owner, byte slot, uint weaponId, uint gearCategory, out long hits, out long pellets)
    {
        if (_rows.TryGetValue(owner, out PenetrationReport held)
            && TrySlot(held, slot, out PenetrationSlot found)
            && found.WeaponId == weaponId && found.GearCategory == gearCategory)
        {
            hits = found.Hits;
            pellets = found.Pellets;
            return true;
        }
        hits = 0L;
        pellets = 0L;
        return false;
    }
}
