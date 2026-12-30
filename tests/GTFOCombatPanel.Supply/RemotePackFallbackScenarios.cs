using System;
using System.Collections.Generic;
using System.IO;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// Regression cover for the TOA host that showed `?` for two remote players while MagicRin announced their
// medical packs: the host's synced copy of a remote pack item is not always a `ResourcePackFirstPerson`
// (line 6753: `synchronized item has no verified native pack kind`), and after the last charge the slot
// can be cleared before the storage sync is read (line 6276: `missing synchronized pack instance`). The
// production read resolves the kind from the same item's loaded native prefab and must not discard the
// last charge that cleared the slot; neither may invent a pack from a heal or a name.
internal static class RemotePackFallbackScenarios
{
    private const ulong Mate = 0x21UL;
    private const ulong Client = 0x31UL;
    private const ulong Other = 0x41UL;

    internal static void Run(Action<bool, string> check)
    {
        KindResolver(check);
        PrefabFallbackChargeCreditsTheReceiver(check);
        LastChargeClearedSlotBothOrders(check);
        ClearedSlotWithoutOneLastHealthChargeIsRefused(check);
        ClearedSlotDoesNotCrossASwap(check);
        ClearedSlotWaitBoundedByPairingWindow(check);
        SourceGate(check);
    }

    private static void KindResolver(Action<bool, string> check)
    {
        check(ResourcePackKindResolver.TryResolve(false, 0, new[] { ResourcePackType.Health }, out int kind)
              && kind == ResourcePackType.Health,
            "one loaded prefab component naming a health pack resolves to that native kind");
        check(ResourcePackKindResolver.TryResolve(false, 0, new[] { ResourcePackType.Health, ResourcePackType.Health }, out kind)
              && kind == ResourcePackType.Health,
            "several prefabs of the same item id that agree on the kind are one answer");
        check(!ResourcePackKindResolver.TryResolve(false, 0, new[] { ResourcePackType.Health, ResourcePackType.AmmoTool }, out kind)
              && kind == ResourcePackKindResolver.Unknown,
            "two loaded prefabs of the same item id naming conflicting pack kinds resolve to no kind");
        check(!ResourcePackKindResolver.TryResolve(false, 0, new int[0], out kind) && kind == ResourcePackKindResolver.Unknown,
            "an item id whose loaded prefabs carry no pack component proves no kind");
        check(!ResourcePackKindResolver.TryResolve(false, 0, null, out kind) && kind == ResourcePackKindResolver.Unknown,
            "no prefab reading at all proves no kind");
        check(ResourcePackKindResolver.TryResolve(true, ResourcePackType.AmmoTool, new[] { ResourcePackType.Health }, out kind)
              && kind == ResourcePackType.AmmoTool,
            "a ResourcePackFirstPerson component that did cast is the direct answer and the prefab fallback is not consulted");
    }

    // What the TOA host sees after the fallback read: the same synchronized item id/charge storage and the
    // kind resolved from its loaded prefab. One charge is paired with one receiver, never the opener; a
    // repeated callback does not add.
    private static void PrefabFallbackChargeCreditsTheReceiver(Action<bool, string> check)
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var openerRow = new ImpactCounters();
        var receiverRow = new ImpactCounters();
        rows[Mate] = (openerRow, true);
        rows[Client] = (receiverRow, true);
        var evidence = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        check(ResourcePackKindResolver.TryResolve(false, 0, new[] { ResourcePackType.Health }, out int kind),
            "the prefab fallback names the health kind for the synced item id");
        check(evidence.Observe(Mate, Reading(0x1234L, 77u, 4, kind), 10.0) == PackReadingEvent.Baseline,
            "the first reading of that item is only the baseline");
        check(evidence.Observe(Mate, Reading(0x1234L, 77u, 3, kind), 20.0) == PackReadingEvent.SpentHealthPack,
            "a real drop on the same synchronized item opens a health-pack charge even though the instance was not ResourcePackFirstPerson");
        check(evidence.NoteHeal(Mate, Client, 20.05) && evidence.Duplicates == 0,
            "the heal from that giver is held as the charge's candidate");
        check(evidence.NoteHeal(Mate, Client, 20.06) && evidence.Duplicates == 1,
            "a repeated call for the same receiver is one candidate and is counted as a duplicate, not added");
        check(receiverRow.SelfMedicalUses == 0 && openerRow.SelfMedicalUses == 0,
            "nothing is written before the candidate set closes");
        evidence.Settle(22.5);
        check(receiverRow.SelfMedicalUses == 1 && receiverRow.SelfMedicalKnown,
            "the closed set credits the receiver's row exactly one medical pack");
        check(openerRow.SelfMedicalUses == 0 && !openerRow.SelfMedicalKnown,
            "the player who opened the pack is credited nothing, so A giving B is B = 1 and A = 0");
        check(evidence.Charges == 1 && evidence.Packs == 1 && evidence.Conflicts == 0,
            "one charge, one written pack, no conflict");
    }

    // The last charge clears the slot (`ApplyPack` decrements to zero then clears it). Both message orders
    // and the repeated sync must still produce exactly one pack on the receiver's row, including self-use.
    private static void LastChargeClearedSlotBothOrders(Action<bool, string> check)
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var openerRow = new ImpactCounters();
        var receiverRow = new ImpactCounters();
        rows[Mate] = (openerRow, true);
        rows[Client] = (receiverRow, true);
        var evidence = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        evidence.Observe(Mate, Reading(0xA1L, 91u, 1, ResourcePackType.Health), 10.0);
        check(evidence.NoteHeal(Mate, Client, 10.1) && evidence.WaitingOnCharge(Mate, Client),
            "a heal that arrives before the last charge's storage sync waits for it");
        check(evidence.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 10.2) == PackReadingEvent.Unchanged,
            "the inventory clear arriving before the storage sync (slot gone, count still one) keeps the health-pack last-charge baseline instead of breaking it");
        check(evidence.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 10.3) == PackReadingEvent.SpentHealthPack,
            "the 1 -> 0 drop with the cleared slot is the last charge of that health pack");
        check(evidence.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 10.4) == PackReadingEvent.Unchanged,
            "a repeated cleared-slot message with the same zero is unchanged and does not add a second charge");
        check(receiverRow.SelfMedicalUses == 0, "the last charge still opens its set without writing early");
        evidence.Settle(12.5);
        check(receiverRow.SelfMedicalUses == 1 && receiverRow.SelfMedicalKnown && openerRow.SelfMedicalUses == 0,
            "the last charge credits the receiver exactly once and never the opener");
        check(evidence.Charges == 1 && evidence.Packs == 1 && evidence.Duplicates == 0,
            "one last charge, one written pack, no duplicate");

        var selfRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var selfRow = new ImpactCounters();
        var otherRow = new ImpactCounters();
        selfRows[Client] = (selfRow, true);
        selfRows[Other] = (otherRow, true);
        var selfUse = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(selfRows));
        selfUse.Observe(Client, Reading(0xB2L, 92u, 1, ResourcePackType.Health), 20.0);
        check(selfUse.Observe(Client, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 20.2) == PackReadingEvent.SpentHealthPack,
            "a remote player using their own last charge is the same cleared-slot credential");
        check(selfUse.NoteHeal(Client, Client, 20.3) && selfUse.NoteHeal(Client, Client, 20.4) && selfUse.Duplicates == 1,
            "a remote self-use pairs giver and receiver as the same player, with repeated callbacks deduplicated");
        selfUse.Settle(22.5);
        check(selfRow.SelfMedicalUses == 1 && selfRow.SelfMedicalKnown && otherRow.SelfMedicalUses == 0,
            "the remote self-user's own row gets one pack and the other row gets none");
    }

    private static void ClearedSlotWithoutOneLastHealthChargeIsRefused(Action<bool, string> check)
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var receiverRow = new ImpactCounters();
        rows[Client] = (receiverRow, true);
        rows[Mate] = (new ImpactCounters(), true);
        var none = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        check(none.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 10.0) == PackReadingEvent.Unreadable,
            "a cleared slot with no baseline proves no pack");
        check(!none.NoteHeal(Mate, Client, 10.1), "and a following heal is not held for a charge that never existed");

        var other = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        other.Observe(Mate, Reading(0xC1L, 101u, 1, ResourcePackType.AmmoTool), 20.0);
        check(other.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 20.2) == PackReadingEvent.SpentOtherPack,
            "the last charge of a non-health pack is a real other-pack consumption and never a medical pack");
        check(!other.NoteHeal(Mate, Client, 20.3) && receiverRow.SelfMedicalUses == 0,
            "a heal from that giver after a non-health last charge credits no medical pack");

        var two = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        two.Observe(Mate, Reading(0xC2L, 102u, 2, ResourcePackType.Health), 30.0);
        check(two.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 30.2) == PackReadingEvent.Unreadable,
            "a cleared slot from a pack that had two charges left is unexplained and is not read as two packs or one");
        check(!two.NoteHeal(Mate, Client, 30.3) && receiverRow.SelfMedicalUses == 0,
            "and the heal that follows is not credited from an unexplained clear");

        var up = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        up.Observe(Mate, Reading(0xC3L, 103u, 1, ResourcePackType.Health), 40.0);
        check(up.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 2 }, 40.2) == PackReadingEvent.Unreadable,
            "a cleared slot whose readable count went up is refused instead of treated as a last charge");

        var partial = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        partial.Observe(Mate, Reading(0xC4L, 104u, 2, ResourcePackType.Health), 50.0);
        check(partial.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 50.2) == PackReadingEvent.Unreadable,
            "a cleared slot with one charge still readable is not the last charge and is refused");
        check(!partial.NoteHeal(Mate, Client, 50.3) && receiverRow.SelfMedicalUses == 0,
            "and no heal is credited from that unexplained clear");
    }

    private static void ClearedSlotDoesNotCrossASwap(Action<bool, string> check)
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var firstRow = new ImpactCounters();
        var secondRow = new ImpactCounters();
        rows[Client] = (firstRow, true);
        rows[Other] = (secondRow, true);
        rows[Mate] = (new ImpactCounters(), true);
        var evidence = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        evidence.Observe(Mate, Reading(0xD1L, 111u, 1, ResourcePackType.Health), 10.0);
        evidence.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 10.2);
        evidence.NoteHeal(Mate, Client, 10.3);
        evidence.Settle(12.5);
        check(firstRow.SelfMedicalUses == 1 && secondRow.SelfMedicalUses == 0, "the last charge paid the receiver that was healed");
        check(evidence.Observe(Mate, Reading(0xD2L, 112u, 1, ResourcePackType.Health), 13.0) == PackReadingEvent.Swapped,
            "a new pack after the cleared slot is a new item and starts a new baseline");
        check(evidence.NoteHeal(Mate, Other, 13.1), "after the new health baseline, its own heal can wait for that item's charge");
        check(evidence.Observe(Mate, Reading(0xD2L, 112u, 0, ResourcePackType.Health), 13.2) == PackReadingEvent.SpentHealthPack,
            "the new item's own real drop is still a credential");
        check(evidence.NoteHeal(Mate, Other, 13.3), "and its own heal is the only candidate");
        evidence.Settle(15.5);
        check(firstRow.SelfMedicalUses == 1 && secondRow.SelfMedicalUses == 1 && evidence.Packs == 2,
            "each item's charge is counted once on its own receiver, with no double add across the swap");
    }

    // The empty-slot wait for the last charge is bounded by the existing PairSeconds window, opened at the FIRST
    // empty-slot 1 reading and never renewed by repeats. A pack held for a long time and then consumed directly as
    // its last charge (without an empty-slot 1 sample) must still count. A same-object slot that reappears long
    // after the wait expired starts a fresh baseline and cannot inherit the old candidate.
    private static void ClearedSlotWaitBoundedByPairingWindow(Action<bool, string> check)
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var clientRow = new ImpactCounters();
        rows[Client] = (clientRow, true);
        rows[Mate] = (new ImpactCounters(), true);
        var stale = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        stale.Observe(Mate, Reading(0xE1L, 131u, 1, ResourcePackType.Health), 10.0);
        check(stale.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 10.1) == PackReadingEvent.Unchanged,
            "the first empty-slot 1 after a one-charge medical baseline opens the last-charge wait");
        check(stale.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 10.9) == PackReadingEvent.Unchanged,
            "a repeated empty-slot 1 message inside the wait is unchanged");
        check(!stale.NoteHeal(Mate, Client, 30.0),
            "the empty-slot wait expires after the pairing window, so a much later giver-sourced heal is not held");
        check(stale.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 30.1) == PackReadingEvent.Unreadable,
            "and a much later empty-slot zero cannot pay the stale health-pack baseline");
        stale.Settle(32.5);
        check(clientRow.SelfMedicalUses == 0 && stale.Packs == 0 && stale.Charges == 0,
            "no pack or charge is fabricated across the stale empty-slot wait");

        var repeatRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var repeatRow = new ImpactCounters();
        repeatRows[Client] = (repeatRow, true);
        repeatRows[Mate] = (new ImpactCounters(), true);
        var repeat = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(repeatRows));
        repeat.Observe(Mate, Reading(0xE2L, 132u, 1, ResourcePackType.Health), 10.0);
        repeat.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 10.1);
        repeat.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 12.0);
        check(repeat.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 12.2) == PackReadingEvent.Unreadable,
            "a repeated empty-slot 1 message does not renew the PairSeconds wait, so a zero after the original window is refused");
        repeat.Settle(14.5);
        check(repeatRow.SelfMedicalUses == 0 && repeat.Packs == 0,
            "and the unrenewed wait pays no pack");

        var heldRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var heldRow = new ImpactCounters();
        heldRows[Client] = (heldRow, true);
        heldRows[Mate] = (new ImpactCounters(), true);
        var held = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(heldRows));
        held.Observe(Mate, Reading(0xE3L, 133u, 1, ResourcePackType.Health), 10.0);
        check(held.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 1000.0) == PackReadingEvent.SpentHealthPack,
            "a pack held for a long time and then spent directly as its last charge is still a real credential");
        check(held.NoteHeal(Mate, Client, 1000.1), "its heal is held as the candidate");
        held.Settle(1002.5);
        check(heldRow.SelfMedicalUses == 1 && heldRow.SelfMedicalKnown && held.Packs == 1,
            "and that long-held pack's last charge credits the receiver once");

        var windowRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var windowRow = new ImpactCounters();
        windowRows[Client] = (windowRow, true);
        windowRows[Mate] = (new ImpactCounters(), true);
        var inside = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(windowRows));
        inside.Observe(Mate, Reading(0xE4L, 134u, 1, ResourcePackType.Health), 200.0);
        inside.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 200.1);
        check(inside.NoteHeal(Mate, Client, 200.2), "a heal arriving while the empty-slot last-charge wait is open is held");
        inside.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 201.0);
        check(inside.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 0 }, 202.05) == PackReadingEvent.SpentHealthPack,
            "the zero inside the first empty-slot wait is still the last charge, even after a repeated empty-slot message");
        inside.Settle(204.5);
        check(windowRow.SelfMedicalUses == 1 && inside.Packs == 1,
            "so the normal last-charge sequence still credits exactly one pack");

        var againRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var againRow = new ImpactCounters();
        againRows[Client] = (againRow, true);
        againRows[Mate] = (new ImpactCounters(), true);
        var again = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(againRows));
        again.Observe(Mate, Reading(0xE5L, 135u, 1, ResourcePackType.Health), 10.0);
        again.Observe(Mate, new ResourcePackReading { Known = true, SlotCleared = true, Uses = 1 }, 10.1);
        check(again.NoteHeal(Mate, Client, 10.5) && again.WaitingOnCharge(Mate, Client),
            "a candidate wait is held beside the empty-slot last-charge wait");
        again.Settle(15.0);
        check(!again.WaitingOnCharge(Mate, Client),
            "both the empty-slot wait and its candidate expire together after the pairing window");
        check(again.Observe(Mate, Reading(0xE5L, 135u, 1, ResourcePackType.Health), 20.0) == PackReadingEvent.Baseline,
            "the same slot item object reappearing long after expiry is a fresh baseline, never the stale generation");
        check(again.Observe(Mate, Reading(0xE5L, 135u, 0, ResourcePackType.Health), 20.1) == PackReadingEvent.SpentHealthPack,
            "the reappeared item's own real drop is still a credential");
        again.Settle(22.2);
        check(againRow.SelfMedicalUses == 0 && again.Packs == 0 && again.Unmatched >= 1,
            "the expired candidate is not paid by the reappearing same object, and the new charge with no heal stays unpaired");
    }

    private static void SourceGate(Action<bool, string> check)
    {
        string root = SourceRoot();
        if (root == null) return;
        string tracker = Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));
        string evidence = Code(File.ReadAllText(Path.Combine(root, "MedicalPackEvidence.cs")));

        check(tracker.Contains("ItemSpawnManager.ItemHasMode(")
              && tracker.Contains("ItemSpawnManager.GetItemPrefabs(")
              && tracker.Contains("ResourcePackPickup")
              && tracker.Contains("ResourcePackFirstPerson")
              && tracker.Contains("ResourcePackKindResolver.TryResolve(")
              && !tracker.Contains("Instantiate"),
            "the host resolves a synced pack item with no ResourcePackFirstPerson component from the loaded prefabs of the same item id (ItemSpawnManager.ItemHasMode/GetItemPrefabs, pickup/first-person m_packType), without instantiating anything");
        check(tracker.Contains("LoadedPrefabKinds(slot.ItemID)")
              && !tracker.Contains("medipack")
              && !tracker.Contains("ammopack")
              && !tracker.Contains("PublicName"),
            "the fallback matches the slot's own item id and never a hard-coded item name or id");
        check(tracker.Contains("new ResourcePackReading { Known = true, SlotCleared = true, Uses = charges.BulletsInPack }")
              && tracker.Contains("if (!ResourcePackKindResolver.TryResolve(")
              && tracker.Contains("pack-read-prefab-conflict")
              && tracker.Contains("pack-read-prefab-kind"),
            "the production read hands the cleared-slot reading and the prefab kind through the pure rule, with low-frequency diagnostics");
        check(evidence.Contains("public static class ResourcePackKindResolver")
              && evidence.Contains("public bool SlotCleared;")
              && evidence.Contains("if (reading.SlotCleared)")
              && evidence.Contains("if (!row.ClearedWaiting) { row.ClearedWaiting = true; row.ClearedAt = now; }")
              && evidence.Contains("if (row.ClearedWaiting && !(now - row.ClearedAt <= PairSeconds)) Break(row);"),
            "the pure pack-kind resolver and the last-charge cleared-slot credential exist in the shipped rule, with the empty-slot wait bounded by the first empty-slot time and PairSeconds");
        check(tracker.Contains("if (giver.IsLocal || (SNet.IsMaster && giver.IsBot)) return false;")
              && tracker.Contains("if (Packs.Current != null) return false;")
              && tracker.Contains("if (!SNet.IsMaster) return false;"),
            "the remote evidence path still refuses local/bracket/bot applications so a native ApplyPack bracket and the network heal are never added together");
    }

    private static ResourcePackReading Reading(long item, uint itemId, int uses, int packType)
        => new ResourcePackReading { Known = true, Item = item, ItemId = itemId, Uses = uses, PackType = packType };

    private static Func<ulong, MedicalRowCandidate> RowsOf(Dictionary<ulong, (ImpactCounters Row, bool InSlot)> rows)
    {
        return lookup => rows.TryGetValue(lookup, out (ImpactCounters Row, bool InSlot) entry)
            ? new MedicalRowCandidate { Known = true, InSlot = entry.InSlot, Row = entry.Row }
            : default;
    }

    private static string Code(string text)
    {
        if (text == null) return string.Empty;
        var kept = new List<string>(text.Length / 64 + 8);
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.TrimStart();
            if (!trimmed.StartsWith("//", StringComparison.Ordinal)) kept.Add(line);
        }
        return string.Join("\n", kept);
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GTFOCombatPanel.csproj"))) directory = directory.Parent;
        return directory != null ? directory.FullName : null;
    }
}
