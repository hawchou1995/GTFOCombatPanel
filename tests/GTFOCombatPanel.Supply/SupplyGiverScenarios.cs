using System;
using System.Collections.Generic;
using System.IO;
using HawChow.GTFOCombatPanel;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// Regression cover for the ammo supply giver that is missing on a client: `pAmmoGive` names the receiver
// only and the authority relays it, so the giver has to come from the give the pack user's own machine
// made. Everything SupplyTracker decides is delegated to SupplyUse.cs and is asserted here - including which kind a
// giver-sourced heal was, on a client whose tracking rule only ever covers its own row; the native callbacks themselves
// (GiveAmmoRel/ReceiveAmmoGive/PickupAmmo/ReceiveAddHealth) can only be exercised in a live session, so the lines that
// wire the health kind are read as source in the last scenario.
internal static class SupplyGiverScenarios
{
    private const ulong Client = 0x2BUL;
    private const ulong Host = 0x11UL;
    private const ulong Mate = 0x3CUL;

    private static int _assertions;

    private static void Main()
    {
        try
        {
            SenderRule();
            SelfUseOnAClientIsCredited();
            OneGiveIsOneUse();
            AnotherPlayersGiveIsNeverClaimed();
            NestedAuthorityScopeWinsAndRetiresTheCopy();
            RecordsExpire();
            SenderIsOnlyAnAuthorityFallback();
            UnusableGivesAreRefused();
            LedgerStaysBounded();
            OverflowAndBackwardsReadings();
            HealthKindFollowsThePacketNotTheObserver();
            OneApplicationIsOnePack();
            MedicalCreditGoesToTheReceiver();
            ClientCreditsARemoteTeammateRow();
            AGiveFromElsewhereIsNotThisPacksHealth();
            AnUnattributableApplicationStillCloses();
            NestedAndThrowingApplicationsReleaseTheirBracket();
            AGroupApplicationIsOneItemAndOnePackPerReceiver();
            AnEmptyApplicationIsNoPack();
            AHealWithoutAnApplicationIsNeverAPack();
            ARemoteHealthPackIsCreditedWhenOneReceiverIsTheOnlyCandidate();
            ATwoReceiverChargeIsUnknownNotAnAoe();
            APackWithoutAFurtherCallbackStillSettles();
            AHealThatNeverFindsItsChargeIsNeverPaid();
            ASyringeWhosePatientWaitsIsNotPaidByANewPack();
            AHealBeforeTheFirstBaselineIsNeverPaidByIt();
            ABreakDropsWhatWaitedForTheOldItem();
            TwoAdjacentPacksDoNotShareCallbacks();
            AClosedChargeAndAnUnwritableRowWriteNothing();
            DisinfectionIsExcludedFromThePackCount();
            AnApplicationThatThrewIsNoPack();
            NativeUnitsFollowTheSlotCap();
            // 1.19.74: a zero this machine counted is a counted zero, and only then. The rule, the display it feeds and
            // the ledger facts it reads are exercised apart from the game; the roster read is asserted as source shape.
            MedicalCoverageScenarios.Run(Check);
            // The all-zero supply split: six local ammo/tool hook slots are required, verified once at the
            // run edge, sticky on gaps, and the frame refresh may not run reflection; medical coverage alone
            // never confirms the ammo/tool split.
            SupplyCoverageScenarios.Run(Check);
            // 1.19.20 network supply evidence: per-receiver/kind local ammo/tool bits, local medical contribution
            // from confirmed PackApplyResult.Applied receivers, and the host's independent no-medical negative.
            SupplyNetworkEvidenceScenarios.Run(Check);
            // 1.19.76: what one pack's plan is worth in the receiver's own units, and what is *not* a supply use at
            // all. The rules are driven here; the wiring that reaches them is asserted as source shape inside the
            // same scenario and, positively, on the built DLL by `DisinfectionWiringScenarios` below.
            SupplyEfficiencyScenarios.Run(Check);
            // 1.19.76 closure: the disinfection give's own bracket - a begin whose read threw publishes nothing and
            // leaves the same receiver's later medical measured, and a nested give restores exactly the outer one.
            DisinfectionBracketScenarios.Run(Check);
            // 1.19.76: the POSITIVE constraint on the shipped build. It reads the candidate DLL (`PANEL_DLL`) and
            // whitelists every call in EndDisinfection/BeginDisinfection and in the two installed slots, so the
            // deleted sample cannot be written back by any call - not merely by one banned name - and the heal's
            // guard still stands in front of the average.
            DisinfectionWiringScenarios.Run(Check);
            RemotePackFallbackScenarios.Run(Check);
            TheApplicationBracketIsWiredIntoTheTracker();
            TheHealthKindRuleIsWiredIntoTheTracker();
            // The registration itself: the pack bracket's finalizer has to reach Harmony's *finalizer* slot, not
            // its transpiler slot - the recorded Survival run's `resolved=2/4` and TargetParameterCountException.
            HarmonyPatchSlotScenarios.Run(Check);
            Console.WriteLine($"PASS {_assertions} supply giver assertions");
        }
        catch (Exception error)
        {
            Console.WriteLine(error.Message);
            Environment.Exit(1);
        }
    }

    // The delivery's sender is not a giver on a client, not the authority itself, and not a player who is
    // not in a slot.
    private static void SenderRule()
    {
        Check(!SupplyGiverRule.SenderAllowed(false, false, true), "a client never treats the master that forwarded the packet as the giver");
        Check(!SupplyGiverRule.SenderAllowed(true, true, true), "the authority never credits itself for an action it only performed or forwarded");
        Check(!SupplyGiverRule.SenderAllowed(true, false, false), "a sender that is not in a slot is not a player who could have opened a pack");
        Check(SupplyGiverRule.SenderAllowed(true, false, true), "the authority may read the asking client out of a delivery it did not forward");
    }

    // The reported defect: a remote pack user showed 47 own uses and no efficiency, because the packet
    // named only the receiver and the client had nothing else to go on.
    private static void SelfUseOnAClientIsCredited()
    {
        var ledger = new SupplyGiveLedger();
        var giver = new ImpactCounters();
        var receiver = new ImpactCounters();
        SupplySenderCandidate forwarded = new SupplySenderCandidate { Lookup = Host, Allowed = SupplyGiverRule.SenderAllowed(false, false, true) };

        Check(!ledger.TryResolve(Client, 0.5, 0.25, 0, 10.0, 0UL, forwarded, out ulong unknown, out SupplyGiverSource unknownSource)
              && unknown == 0UL && unknownSource == SupplyGiverSource.None,
            "a delivery this machine never gave resolves to no giver, so no efficiency can be credited");

        Check(ledger.Register(Client, Client, 0.5, 0.25, 0, 10.0), "the pack user's own machine records the give it made");
        Check(ledger.TryResolve(Client, 0.5, 0.25, 0, 10.05, 0UL, forwarded, out ulong resolved, out SupplyGiverSource source)
              && resolved == Client && source == SupplyGiverSource.Give,
            "the pickup the client applies to itself is matched back to that give instead of the forwarding host");

        var use = new SupplyUse();
        use.AddChange(100, 120, 20);   // standard: the full share arrived
        use.AddChange(30, 40, 20);     // special: half of the share fit
        Check(use.Record(giver), "the matched use is credited to the pack user");
        Check(use.RecordConsumption(receiver, SupplyPackKind.Ammo), "the benefiting player still earns the consumption credit");
        Check(giver.SupplyUses == 1 && Math.Abs(giver.SupplyEfficiency - 0.75) < 1e-9, "both channels of one give form one utilization sample");
        Check(receiver.SelfSupplyUses == 1 && receiver.SelfAmmoUses == 1 && receiver.SupplyUses == 0, "efficiency belongs to the giver, consumption to the receiver");
    }

    // One native give, one use: the record is claimed once, and a re-delivered or duplicated packet cannot
    // add a second sample.
    private static void OneGiveIsOneUse()
    {
        var ledger = new SupplyGiveLedger();
        SupplySenderCandidate none = default;
        Check(ledger.Register(Client, Client, 1, 0, 0, 20.0), "one ammo pack give is recorded");
        Check(ledger.TryResolve(Client, 1, 0, 0, 20.01, 0UL, none, out _, out SupplyGiverSource first) && first == SupplyGiverSource.Give,
            "its pickup is claimed once");
        Check(!ledger.TryResolve(Client, 1, 0, 0, 20.02, 0UL, none, out ulong again, out SupplyGiverSource second)
              && again == 0UL && second == SupplyGiverSource.None,
            "a second delivery with no remembered give of its own is never credited as the same use");

        var counters = new ImpactCounters();
        var use = new SupplyUse();
        use.AddChange(10, 35, 25);
        Check(use.Record(counters) && !use.Record(counters) && counters.SupplyUses == 1, "one use cannot be committed twice");
        var fittedNowhere = new SupplyUse();
        fittedNowhere.AddChange(50, 50, 25);
        Check(!fittedNowhere.RecordConsumption(new ImpactCounters(), SupplyPackKind.Ammo),
            "a use in which the receiver gained nothing claims no consumption (a full player)");

        var tool = new SupplyGiveLedger();
        Check(tool.Register(Mate, Client, 0, 0, 1, 30.0), "a tool refill is a give of its own");
        Check(tool.TryResolve(Client, 0, 0, 1, 30.01, 0UL, none, out ulong toolGiver, out _) && toolGiver == Mate,
            "a tool refill credits the player who opened the tool pack");
    }

    // Two pack users in the same squad: matching on the receiver alone would hand one player's give to the
    // other, so the three shares have to agree as well.
    private static void AnotherPlayersGiveIsNeverClaimed()
    {
        var ledger = new SupplyGiveLedger();
        SupplySenderCandidate none = default;
        Check(ledger.Register(Client, Client, 0.5, 0.25, 0, 40.0), "the client's own give is remembered");
        Check(!ledger.TryResolve(Client, 0.25, 0, 0, 40.05, 0UL, none, out ulong other, out SupplyGiverSource source)
              && other == 0UL && source == SupplyGiverSource.None,
            "a different give to the same player does not claim it and is not credited to the earlier pack user");
        Check(ledger.Count == 1, "the remembered give is still there for the delivery it actually belongs to");
        Check(!ledger.TryResolve(Mate, 0.5, 0.25, 0, 40.06, 0UL, none, out _, out _), "a give is only ever matched to the receiver it named");
    }

    // On the authority the give and its application can be nested. The nested answer wins and the
    // remembered copy is retired, so a later packet cannot reuse it.
    private static void NestedAuthorityScopeWinsAndRetiresTheCopy()
    {
        var ledger = new SupplyGiveLedger();
        SupplySenderCandidate none = default;
        Check(ledger.Register(Host, Mate, 0.75, 0, 0, 50.0), "the authority records its own give");
        Check(ledger.TryResolve(Mate, 0.75, 0, 0, 50.0, Host, none, out ulong scoped, out SupplyGiverSource source)
              && scoped == Host && source == SupplyGiverSource.Scope,
            "the nested give that is still running names the giver");
        Check(ledger.Count == 0, "the remembered copy is retired with it");
        Check(!ledger.TryResolve(Mate, 0.75, 0, 0, 50.4, 0UL, none, out ulong later, out SupplyGiverSource laterSource)
              && later == 0UL && laterSource == SupplyGiverSource.None,
            "a later delivery cannot inherit the retired copy");
    }

    private static void RecordsExpire()
    {
        var ledger = new SupplyGiveLedger();
        SupplySenderCandidate none = default;
        Check(ledger.Register(Client, Client, 0.5, 0, 0, 60.0), "a give that is never applied is still remembered at first");
        Check(ledger.Register(Client, Client, 0.5, 0, 0, 60.0 + SupplyGiveLedger.MaxAgeSeconds + 0.01), "a stale record is pruned before the next one is kept");
        Check(ledger.Count == 1, "only the live record survives");
        Check(!ledger.TryResolve(Client, 0.5, 0, 0, 60.0 + 2 * SupplyGiveLedger.MaxAgeSeconds + 0.02, 0UL, none, out ulong expired, out SupplyGiverSource source)
              && expired == 0UL && source == SupplyGiverSource.None,
            "a delivery that arrives after the window is not credited from an old give");
    }

    private static void SenderIsOnlyAnAuthorityFallback()
    {
        var ledger = new SupplyGiveLedger();
        Check(ledger.TryResolve(Mate, 0.4, 0, 0, 70.0, 0UL, new SupplySenderCandidate { Lookup = Client, Allowed = true }, out ulong giver, out SupplyGiverSource source)
              && giver == Client && source == SupplyGiverSource.Sender,
            "the authority credits the client that asked for the give");
        Check(!ledger.TryResolve(Mate, 0.4, 0, 0, 70.1, 0UL, new SupplySenderCandidate { Lookup = Host, Allowed = false }, out _, out SupplyGiverSource refused)
              && refused == SupplyGiverSource.None,
            "a refused sender resolves to nothing rather than to the host");

        Check(ledger.Register(Client, Mate, 0.4, 0, 0, 70.2), "the authority also remembers a give it made itself");
        Check(ledger.TryResolve(Mate, 0.4, 0, 0, 70.3, 0UL, new SupplySenderCandidate { Lookup = Host, Allowed = true }, out ulong own, out SupplyGiverSource ownSource)
              && own == Client && ownSource == SupplyGiverSource.Give,
            "the give this machine made outranks a stale delivery sender");
    }

    private static void UnusableGivesAreRefused()
    {
        var ledger = new SupplyGiveLedger();
        Check(!ledger.Register(0UL, Client, 1, 0, 0, 80.0), "a give without a giver is never remembered");
        Check(!ledger.Register(Client, 0UL, 1, 0, 0, 80.0), "a give without a receiver is never remembered");
        Check(!ledger.Register(Client, Client, 0, 0, 0, 80.0), "a give that filled nothing is never remembered");
        Check(!ledger.Register(Client, Client, double.NaN, 0, 0, 80.0), "an unreadable share is never remembered");
        Check(!ledger.Register(Client, Client, -1, 0, 0, 80.0), "a negative share is never remembered");
        Check(!ledger.Register(Client, Client, 1, 0, 0, double.NaN), "a give without a clock reading is never remembered");
        Check(ledger.Count == 0, "nothing unusable is kept");
        Check(!ledger.TryResolve(0UL, 1, 0, 0, 80.0, 0UL, default, out _, out SupplyGiverSource source) && source == SupplyGiverSource.None,
            "a delivery without a receiver resolves to nothing");
        Check(!ledger.TryResolve(Client, 1, 0, 0, double.NaN, 0UL, default, out _, out _), "a delivery without a clock reading resolves to nothing");
        ledger.Clear();
        Check(ledger.Count == 0, "a new expedition clears the remembered gives");
    }

    private static void LedgerStaysBounded()
    {
        var ledger = new SupplyGiveLedger();
        for (int i = 0; i < SupplyGiveLedger.Capacity * 3; i++) ledger.Register(Client, Client, 1, 0, 0, 90.0 + i * 0.001);
        Check(ledger.Count == SupplyGiveLedger.Capacity, "the remembered gives never grow without bound");
        SupplySenderCandidate none = default;
        Check(ledger.TryResolve(Client, 1, 0, 0, 90.06, 0UL, none, out ulong giver, out _) && giver == Client, "the oldest live give is claimed first");
    }

    // Effective amount is what actually moved, never what the packet asked for: overflow is 0% of the
    // share it could not use, and a reading that went backwards invalidates the whole use.
    private static void OverflowAndBackwardsReadings()
    {
        var full = new ImpactCounters();
        var overflow = new SupplyUse();
        overflow.AddChange(100, 100, 20);
        Check(overflow.Record(full) && full.SupplyUses == 1 && full.SupplyEfficiency == 0,
            "a share that fitted nowhere is one 0% sample, because the documented contract counts overflow as zero rather than as no use");

        var part = new ImpactCounters();
        var partial = new SupplyUse();
        partial.AddChange(90, 95, 20);
        Check(partial.Record(part) && Math.Abs(part.SupplyEfficiency - 0.25) < 1e-9, "only the units that actually moved count as effective");

        var broken = new ImpactCounters();
        var backwards = new SupplyUse();
        backwards.AddChange(40, 60, 20);
        backwards.AddChange(70, 50, 20);
        Check(!backwards.Record(broken) && broken.SupplyUses == 0, "one unreadable channel invalidates the use instead of overstating it");

        var mean = new ImpactCounters();
        var once = new SupplyUse(); once.AddChange(0, 20, 20);
        var half = new SupplyUse(); half.AddChange(0, 10, 20);
        once.Record(mean); half.Record(mean);
        Check(mean.SupplyUses == 2 && Math.Abs(mean.SupplyEfficiency - 0.75) < 1e-9, "uses are averaged, not summed");
    }

    // The reported defect: on a client `CombatTracker.ShouldTrack` is `isInSlot && (isMaster || isLocal)`, so it is true
    // for the client's own row and for nobody else. `CompleteHealth` asked that test about the *giver* to decide the
    // pack's *kind*, so a teammate's health pack - a `pAddHealthData.source` that really does resolve to a
    // `PlayerAgent` - was counted as a pack of no name on the client, while the host called the same heal a medical
    // pack. One event, two answers. The kind rule's only input is what the packet said about its source, so the four
    // ownership cases a session produces are asserted against that one rule here: they cannot disagree any more.
    private static void HealthKindFollowsThePacketNotTheObserver()
    {
        // A client, a remote giver (host or teammate), the heal landing on the client's own row.
        var clientRow = new ImpactCounters();
        var teammateHeal = new SupplyUse();
        teammateHeal.AddChange(20.0, 50.0, 30.0);
        Check(teammateHeal.RecordHealthConsumption(clientRow, true),
            "a client counts the teammate's health pack it consumed");
        Check(clientRow.SelfSupplyUses == 1 && clientRow.SelfMedicalUses == 1 && clientRow.SelfAmmoUses == 0
              && clientRow.SelfToolUses == 0 && clientRow.SelfSupplyKindsKnown,
            "and the kind is the one the packet named: one medical pack whose split describes the total, not the `?` a client used to print for a giver outside its own row");

        // A client, its own giver: the ordinary path, which the fix must not disturb.
        var ownRow = new ImpactCounters();
        var ownHeal = new SupplyUse();
        ownHeal.AddChange(10.0, 40.0, 30.0);
        Check(ownHeal.RecordHealthConsumption(ownRow, true) && ownRow.SelfMedicalUses == 1 && ownRow.SelfSupplyKindsKnown,
            "the client's own health pack is still one medical pack with the split intact");

        // The authority, whose heal to a teammate also resolves to a player source: the same answer as the client.
        var hostRow = new ImpactCounters();
        var hostHeal = new SupplyUse();
        hostHeal.AddChange(5.0, 30.0, 30.0);
        Check(hostHeal.RecordHealthConsumption(hostRow, true) && hostRow.SelfMedicalUses == 1 && hostRow.SelfSupplyKindsKnown,
            "and the host answers the same way about the same heal, which is what makes the two machines agree at all");

        // The source resolved, but not to a player (a non-player healer): a use this machine really measured, of a kind
        // it cannot claim.
        var unnamedRow = new ImpactCounters();
        var nonPlayerHeal = new SupplyUse();
        nonPlayerHeal.AddChange(20.0, 50.0, 30.0);
        Check(nonPlayerHeal.RecordHealthConsumption(unnamedRow, false),
            "a heal whose source is not a player agent is a use this machine measured");
        Check(unnamedRow.SelfSupplyUses == 1 && unnamedRow.SelfMedicalUses == 0 && !unnamedRow.SelfSupplyKindsKnown,
            "so the total keeps it and no kind claims it: the unknown stays unknown instead of being promoted to a medical pack");
        string unnamedCell = CombatStrings.SupplyCell(CombatStrings.Placeholder, unnamedRow.SelfSupplyUses,
            unnamedRow.SelfAmmoUses, unnamedRow.SelfToolUses, unnamedRow.SelfMedicalUses, unnamedRow.SelfSupplyKindsKnown);
        Check(unnamedCell.EndsWith("/ 0 / " + CombatStrings.Unknown + " / " + CombatStrings.Unknown, StringComparison.Ordinal),
            "and the cell prints the ammo it knows (a counted zero) beside `?` for both kinds, never a zero that would claim no pack: " + unnamedCell);

        // A source that never resolved never reaches a measurement at all, so it consumes nothing.
        var unresolvedRow = new ImpactCounters();
        var unmeasured = new SupplyUse();
        Check(!unmeasured.RecordHealthConsumption(unresolvedRow, false) && unresolvedRow.SelfSupplyUses == 0
              && !unresolvedRow.SelfSupplyKindsKnown,
            "a heal whose source never resolved is not measured, so it counts no pack of any kind and fabricates no split");

        // One use, one pack: the second callback on the same use counts nothing, whichever answer it gave.
        Check(!nonPlayerHeal.RecordHealthConsumption(unnamedRow, false) && unnamedRow.SelfSupplyUses == 1,
            "one use is one pack: a repeated callback on an unnamed use cannot add a second");
        Check(!teammateHeal.RecordHealthConsumption(clientRow, true) && clientRow.SelfSupplyUses == 1,
            "and the same holds for a named one");

        // A row that counted both keeps the kind it can name and withdraws the split: the unknown is never written as 0.
        var mixedRow = new ImpactCounters();
        var named = new SupplyUse(); named.AddChange(10.0, 40.0, 30.0);
        var unnamed = new SupplyUse(); unnamed.AddChange(10.0, 40.0, 30.0);
        Check(named.RecordHealthConsumption(mixedRow, true) && unnamed.RecordHealthConsumption(mixedRow, false),
            "a row that saw a named heal and an unnamed one counts both");
        Check(mixedRow.SelfSupplyUses == 2 && mixedRow.SelfAmmoUses == 0 && mixedRow.SelfMedicalUses == 1
              && !mixedRow.SelfSupplyKindsKnown,
            "keeps the medical pack it can name and withdraws the split, instead of printing the unnamed pack as a zero of some kind: "
            + mixedRow.SelfSupplyUses + " uses beside " + mixedRow.SelfMedicalUses + " medical");
    }

    // 1.19.41: one native pack application is one pack, however many teammates it heals. The recorded expedition
    // reported 1319 medical packs against ~1114 units of health that could possibly have been lost, because a
    // heal (`ReceiveAddHealth`) was counted as a pack. This is the shape that replaces it: a bracket, its gives,
    // and the receivers inside it deduplicated.
    private static void OneApplicationIsOnePack()
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(Client, false);
        Check(packs.NoteGive(bracket, Host, 0.2), "the first receiver of one application is one give");
        Check(packs.NoteGive(bracket, Mate, 0.2), "a second receiver is a second give of the same pack");
        Check(packs.NoteGive(bracket, 0x4DUL, 0.2), "a third receiver is a third give of the same pack");
        Check(!packs.NoteGive(bracket, Host, 0.2), "the same receiver inside one application is one give, not two");
        PackApplyResult result = packs.End(bracket, null);
        Check(result.Outcome == PackApplyOutcome.Applied, "an application that healed somebody is one applied pack");
        Check(packs.Packs == 1 && packs.GivesFor(Client) == 3 && packs.Duplicates == 1,
            "one pack, three receivers, one repeated give: the pack count is 1, not 3 (packs=" + packs.Packs + ", gives=" + packs.GivesFor(Client) + ", duplicates=" + packs.Duplicates + ")");
        Check(packs.PacksFor(Client) == 1 && packs.PacksFor(Host) == 0,
            "the item consumption is one application by the player who applied it; the packs it handed out are not his");
        Check(result.Receivers != null && result.Receivers.Count == 3, "the result names the three receivers it really healed");
        Check(Math.Abs(result.IntendedRel - 0.6) < 1e-9, "the application sums the relative amounts it really gave");
        Check(packs.ObservedBrackets == 1, "one application was observed, so a zero count on this machine would be a counted zero");
    }

    // 1.19.41 fix, the point of the review: the pack is credited to the player who was *healed*, exactly as the ammo
    // path credits the receiver of `GiveAmmoRel`. This exercises `MedicalPackCredit.Apply` - the function
    // `SupplyTracker.EndApply` calls - so the rule under test is the shipped one, not a parallel copy.
    private static void MedicalCreditGoesToTheReceiver()
    {
        var packs = new PackApplyLedger();
        var applier = new ImpactCounters();
        var receiver = new ImpactCounters();
        var rows = new Dictionary<ulong, ImpactCounters> { { Host, receiver } };
        var credit = new MedicalPackCredit();
        PackBracket bracket = packs.Begin(Client, false);
        packs.NoteGive(bracket, Host, 0.2);
        PackApplyResult applied = packs.End(bracket, null);

        Check(credit.Apply(applied, lookup => Candidate(rows, lookup)) == 1,
            "one applied pack credits exactly one receiver row");
        Check(applier.SelfSupplyUses == 0 && applier.SelfMedicalUses == 0 && !applier.SelfMedicalKnown,
            "the player who applied the pack is credited nothing: A giving B a medkit reads A = 0");
        Check(receiver.SelfSupplyUses == 1 && receiver.SelfMedicalUses == 1 && receiver.SelfMedicalKnown,
            "and B reads one medical pack, on a figure this machine proved");
        Check(credit.Apply(applied, lookup => Candidate(rows, lookup)) == 0
              && receiver.SelfSupplyUses == 1,
            "replaying the same result adds nothing: the same pack and the same receiver are one pack");

        PackBracket stranger = packs.Begin(Client, false);
        packs.NoteGive(stranger, Mate, 0.2);
        PackApplyResult unknownRow = packs.End(stranger, null);
        Check(credit.Apply(unknownRow, lookup => default(MedicalRowCandidate)) == 0 && applier.SelfSupplyUses == 0 && receiver.SelfSupplyUses == 1,
            "a receiver whose row this machine does not hold is skipped, never credited to the pack's user or to anyone else");
        Check(credit.LastSkipped == 1, "and the skip is counted, so the diagnostic can say a proven receiver was not shown");

        PackBracket empty = packs.Begin(Client, false);
        Check(credit.Apply(packs.End(empty, null), lookup => Candidate(rows, lookup)) == 0,
            "an application that healed nobody credits no medical pack anywhere");

        // The row that only saw ammo packs cannot claim "no medical pack" when this machine never confirmed one.
        string unconfirmed = CombatStrings.SupplyCell("50.0%", 1, 1, 0, 0, false, false);
        Check(unconfirmed.EndsWith("0 / " + CombatStrings.Unknown, StringComparison.Ordinal),
            "a row with ammo packs and no readable medical evidence prints `?` for the medical figure, never 0: " + unconfirmed);
        string confirmed = CombatStrings.SupplyCell("50.0%", 1, 1, 0, 0, false, true);
        Check(confirmed.EndsWith("0 / 0", StringComparison.Ordinal),
            "and a row whose medical packs this machine confirmed prints the counted zero: " + confirmed);
        Check(CombatStrings.SupplyCell("80.9%", 95, 81, 14, 0, true, false) == "80.9% / 81 / 14 / " + CombatStrings.Unknown,
            "a balanced ammo/tool split cannot prove zero medical receipts");
        Check(CombatStrings.SupplyCell("80.9%", 95, 81, 14, 0, true, true) == "80.9% / 81 / 14 / 0",
            "an explicitly confirmed zero remains zero with a complete split");
        Check(CombatStrings.SupplyCell("80.9%", 103, 81, 14, 8, true, false) == "80.9% / 81 / 14 / 8",
            "a positive medical receipt count from a coherent split remains visible without the local confirmation flag");
    }

    // The review's case: a client whose own pack healed a remote teammate. `ShouldTrack` is `isInSlot && (isMaster ||
    // isLocal)`, so it answers true for the client's own row only - gating the credit on it dropped the very row the
    // settlement shows for that teammate. The bracket proved the receiver; the row only has to exist and still belong
    // to a slotted player. Written through `MedicalPackCredit.Apply`, the function `SupplyTracker.CandidateFor` feeds.
    private static void ClientCreditsARemoteTeammateRow()
    {
        var packs = new PackApplyLedger();
        var clientRow = new ImpactCounters();
        var teammateRow = new ImpactCounters();
        var rows = new Dictionary<ulong, ImpactCounters> { { Client, clientRow }, { Mate, teammateRow } };
        var credit = new MedicalPackCredit();
        PackBracket bracket = packs.Begin(Client, false);   // the client is the pack user
        packs.NoteGive(bracket, Mate, 0.2);                 // ... and the teammate is the receiver
        PackApplyResult applied = packs.End(bracket, null);

        // The candidate a client builds for a remote teammate: a row exists and the lookup is in a slot. It is *not*
        // "trackable" here - that is the point.
        Check(credit.Apply(applied, lookup => Candidate(rows, lookup)) == 1 && teammateRow.SelfSupplyUses == 1,
            "a client's real application is written to the remote teammate's own row, which is the row the settlement shows");
        Check(clientRow.SelfSupplyUses == 0 && !clientRow.SelfMedicalKnown,
            "and the client's own row is not credited for a pack it gave away");

        // The same receiver after the seat is gone: the pack still happened, but there is no row to write now.
        var left = new ImpactCounters();
        var staleRows = new Dictionary<ulong, ImpactCounters> { { Mate, left } };
        PackBracket second = packs.Begin(Client, false);
        packs.NoteGive(second, Mate, 0.2);
        PackApplyResult afterSeat = packs.End(second, null);
        Check(credit.Apply(afterSeat, lookup => Candidate(staleRows, lookup, inSlot: false)) == 0
              && left.SelfSupplyUses == 0,
            "a lookup that no longer belongs to a slotted player is not written to, and nothing is re-attributed to another row");
    }

    // A give whose named giver is somebody other than the pack's user is not this pack's health. It is rejected at
    // the ledger (never a receiver, never a credited pack) and counted as a mismatch.
    private static void AGiveFromElsewhereIsNotThisPacksHealth()
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(Client, false);
        Check(!packs.NoteGive(bracket, Host, 0.2, giverAgrees: false), "a mismatching give is refused by the ledger");
        Check(bracket.Mismatches == 1 && bracket.Gives == 0 && bracket.Order.Count == 0, "and it is not a receiver of this pack");
        Check(packs.NoteGive(bracket, Mate, 0.2), "a give from the pack's own user is still counted");
        PackApplyResult applied = packs.End(bracket, null);
        Check(applied.Outcome == PackApplyOutcome.Applied && applied.Gives == 1 && applied.Mismatches == 1,
            "the pack is the one real give, and the mismatch travels with the result instead of being silently credited");
        Check(applied.Receivers.Count == 1 && applied.Receivers[0] == Mate, "only the agreeing receiver is credited");
        Check(packs.MismatchedGives == 1, "the ledger counts the refusal, so an exclusion is evidence rather than a comment");
    }

    // An application whose user could not be read must still close: the prefix returns a real bracket so the finalizer
    // pops exactly what it pushed. Otherwise the window stays open and the next heal - with no bracket of its own -
    // would be counted inside a pack nobody can name.
    private static void AnUnattributableApplicationStillCloses()
    {
        var packs = new PackApplyLedger();
        PackBracket anonymous = packs.Begin(0UL, true);
        Check(anonymous != null && ReferenceEquals(packs.Current, anonymous), "the unowned bracket is real and is the current one");
        Check(packs.NoteGive(anonymous, Host, 0.2), "a give inside it is seen (and deduplicated)");
        PackApplyResult result = packs.End(anonymous, null);
        Check(result.Outcome == PackApplyOutcome.Invalid && packs.Packs == 0, "closing it credits no pack to any row");
        Check(packs.Current == null, "and the stack is empty again: no window is left open for the next heal");

        Check(packs.NoteUnbracketedGive(Mate, 0.2) && packs.UnbracketedGives == 1 && packs.Packs == 0,
            "a heal that arrives with no bracket at all is an unbracketed heal, never a pack");
    }

    // Nested applications close in order, and an application that threw releases its bracket the same way.
    private static void NestedAndThrowingApplicationsReleaseTheirBracket()
    {
        var packs = new PackApplyLedger();
        PackBracket outer = packs.Begin(Client, false);
        PackBracket inner = packs.Begin(Host, false);
        Check(ReferenceEquals(packs.Current, inner) && packs.Depth == 2, "the innermost application is the one a give belongs to");
        Check(packs.NoteGive(inner, Mate, 0.2), "the give lands inside the inner application");
        PackApplyResult innerResult = packs.End(inner, null);
        Check(innerResult.Outcome == PackApplyOutcome.Applied && packs.PacksFor(Host) == 1 && packs.PacksFor(Client) == 0,
            "the inner pack is counted for its own user");
        Check(ReferenceEquals(packs.Current, outer), "closing the inner application returns to the outer one");

        PackApplyResult broken = packs.End(outer, new InvalidOperationException("native failed"));
        Check(broken.Outcome == PackApplyOutcome.Invalid && packs.Packs == 1, "an application that threw is no pack");
        Check(packs.Current == null && packs.Depth == 0, "and it leaves no bracket behind");
    }

    private static MedicalRowCandidate Candidate(Dictionary<ulong, ImpactCounters> rows, ulong lookup, bool inSlot = true)
    {
        if (!rows.TryGetValue(lookup, out ImpactCounters row)) return default;
        return new MedicalRowCandidate { Known = true, InSlot = inSlot, Row = row };
    }

    // The item and the received packs are two different questions: one pack used, one pack received by each of the
    // three teammates it healed - and one teammate given health twice in the same application is still one pack.
    private static void AGroupApplicationIsOneItemAndOnePackPerReceiver()
    {
        var packs = new PackApplyLedger();
        var rows = new Dictionary<ulong, ImpactCounters>
        {
            { Host, new ImpactCounters() },
            { Mate, new ImpactCounters() },
            { 0x4DUL, new ImpactCounters() },
        };
        var credit = new MedicalPackCredit();
        PackBracket bracket = packs.Begin(Client, false);
        packs.NoteGive(bracket, Host, 0.2);
        packs.NoteGive(bracket, Host, 0.2);
        packs.NoteGive(bracket, Mate, 0.2);
        packs.NoteGive(bracket, 0x4DUL, 0.2);
        PackApplyResult result = packs.End(bracket, null);
        Check(packs.Packs == 1, "a pack that heals three teammates is still one item consumed");
        Check(credit.Apply(result, lookup => Candidate(rows, lookup)) == 3,
            "each of the three receivers is credited one pack");
        Check(rows[Host].SelfMedicalUses == 1 && rows[Mate].SelfMedicalUses == 1 && rows[0x4DUL].SelfMedicalUses == 1,
            "the teammate given health twice inside the one application receives it once");
        Check(rows[Host].SelfSupplyUses == 1 && rows[Mate].SelfSupplyUses == 1 && rows[0x4DUL].SelfSupplyUses == 1,
            "and every receiver's own total grows by exactly one");
    }

    private static void AnEmptyApplicationIsNoPack()
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(Client, false);
        Check(packs.End(bracket, null).Outcome == PackApplyOutcome.Empty && packs.Packs == 0,
            "an application that healed nobody consumed nothing this machine can claim");
        Check(packs.ObservedBrackets == 1 && packs.EmptyBrackets == 1,
            "and the zero is a counted zero: the application was observed, it simply gave nobody health");

        var unowned = new PackApplyLedger();
        PackBracket anonymous = unowned.Begin(0UL, true);
        unowned.NoteGive(anonymous, Host, 0.2);
        Check(unowned.End(anonymous, null).Outcome == PackApplyOutcome.Invalid && unowned.Packs == 0,
            "an application whose user could not be read is credited to no row at all, instead of to a guessed one");
    }

    private static void AHealWithoutAnApplicationIsNeverAPack()
    {
        var packs = new PackApplyLedger();
        Check(packs.NoteUnbracketedGive(Host, 0.3), "a giver-sourced heal with no application window is still recorded");
        Check(packs.Packs == 0 && packs.UnbracketedGives == 1,
            "and it is never counted as a health pack: this is the bucket the 1319 recorded heals belong in");
        Check(!packs.NoteUnbracketedGive(0UL, 0.3) && !packs.NoteUnbracketedGive(Host, double.NaN) && !packs.NoteUnbracketedGive(Host, 0),
            "a heal without a receiver, without an amount or with a zero amount proves nothing");
    }

    // 1.19.73: the recorded Survival host. A teammate who runs no copy of this mod opens their health pack on their
    // own machine, so this machine never brackets it - and until this release that teammate's settlement cell printed
    // `?` beside a row of heals that were all measured. One more heal rule cannot answer it: `ReceiveAddHealth` is the
    // channel a syringe another mod applies to a teammate travels on too (`SyringeForTeammates`' `AddHealth(...,
    // local)`), which is exactly why the first attempt at this release was rejected for inferring the pack from the
    // heal. The credential is the charge that really left the pack in that player's own (synced) resource-pack slot -
    // the item, its `m_packType`, and `ResourcePackAmmo.BulletsInPack`.
    //
    // The second review of this release added two conditions the first cut did not model, and the cases below are built
    // around them:
    //   1. a charge and a heal are not a pair across a break. Changing the item, changing its kind, a refill, a sample
    //      this machine could not read and a drop no reading explains all sever the pairing, so a syringe's patient
    //      from a tool-pack slot can never be paid out of the health pack opened next.
    //   2. one charge and two giver-sourced heals is not an AOE pack - it can be a pack for B and a syringe for A - so
    //      the receiver is decided when the charge's candidate set closes, and only a set with exactly one distinct
    //      player is written. Two or more is dropped. The close is the shipped flush (`Settle`), which production calls
    //      every frame, so a case with no further callback at all still settles.
    //
    // These cases drive the shipped ledger and the shipped write (`MedicalPackEvidence` -> `MedicalPackCredit.Apply`
    // -> `CreditSelfSupply`), not a copy of a rule: what is asserted here is the code the game runs.
    private static void ARemoteHealthPackIsCreditedWhenOneReceiverIsTheOnlyCandidate()
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var openerRow = new ImpactCounters();
        var receiverRow = new ImpactCounters();
        rows[Mate] = (openerRow, true);
        rows[Client] = (receiverRow, true);
        var evidence = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));

        Check(evidence.Observe(Mate, Pack(1, 7u, 4, ResourcePackType.Health), 10.0) == PackReadingEvent.Baseline,
            "the first reading of a teammate's pack is only the baseline: a pack that was already open before this machine looked is never invented");
        Check(openerRow.SelfSupplyUses == 0 && !openerRow.SelfMedicalKnown, "and the baseline writes no pack to any row");
        Check(evidence.Observe(Mate, Pack(1, 7u, 3, ResourcePackType.Health), 20.0) == PackReadingEvent.SpentHealthPack,
            "one charge that really left an item this machine identified as a health pack is the credential");
        Check(receiverRow.SelfSupplyUses == 0,
            "and a credential is still not a pack: the charge only opens a candidate set, and nothing is written yet");
        Check(evidence.NoteHeal(Mate, Client, 20.05), "the heal that charge produced is taken by that set");
        Check(evidence.NoteHeal(Mate, Client, 20.06) && evidence.Duplicates == 1,
            "a repeated callback for the same receiver is one candidate, and the repetition is counted instead of being added");
        Check(receiverRow.SelfSupplyUses == 0, "still nothing written: the set has not closed");
        evidence.Settle(21.0);
        Check(receiverRow.SelfSupplyUses == 0,
            "a flush inside the pairing window decides nothing, because a second heal can still arrive and turn one candidate into a conflict");
        evidence.Settle(22.5);
        Check(receiverRow.SelfSupplyUses == 1 && receiverRow.SelfMedicalUses == 1 && receiverRow.SelfSupplyKindsKnown,
            "the flush that closes the set credits its only candidate, so the receiving row holds one pack and its split adds up");
        Check(openerRow.SelfSupplyUses == 0 && !openerRow.SelfMedicalKnown,
            "and the player who opened the pack is credited no pack: consumption belongs to the receiver, never to the user");
        Check(CombatStrings.SupplyCell("83.3%", receiverRow.SelfSupplyUses, receiverRow.SelfAmmoUses, receiverRow.SelfToolUses,
                receiverRow.SelfMedicalUses, receiverRow.SelfSupplyKindsKnown)
                .EndsWith(" / 0 / 0 / 1", StringComparison.Ordinal),
            "which is the figure the settlement cell prints instead of the `?` this report is about");
        Check(evidence.NoteHeal(Mate, Client, 23.0) && receiverRow.SelfMedicalUses == 1,
            "a heal that arrives after the set closed is a new candidate, never a second pack for the closed one");
        Check(evidence.Charges == 1 && evidence.Packs == 1 && evidence.Conflicts == 0,
            "one charge, one closed set with one receiver and one written pack - the counters the diagnostics print say exactly that");
    }
    // The second condition of the review: one charge and two different healed players. It is not written to both of
    // them (that would pay a syringe's patient out of somebody else's pack) and not guessed onto one of them.
    private static void ATwoReceiverChargeIsUnknownNotAnAoe()
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var first = new ImpactCounters();
        var second = new ImpactCounters();
        var user = new ImpactCounters();
        rows[Host] = (first, true);
        rows[Mate] = (second, true);
        rows[Client] = (user, true);
        var area = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        area.Observe(Client, Pack(9, 3u, 3, ResourcePackType.Health), 1.0);
        Check(area.Observe(Client, Pack(9, 3u, 2, ResourcePackType.Health), 2.0) == PackReadingEvent.SpentHealthPack,
            "one charge is one real consumption, whatever it later turns out to have healed");
        area.NoteHeal(Client, Host, 2.01);
        area.NoteHeal(Client, Mate, 2.02);
        Check(first.SelfMedicalUses == 0 && second.SelfMedicalUses == 0,
            "two giver-sourced heals inside one charge are two candidates, and neither row may be written before the set closes");
        area.Settle(4.5);
        Check(first.SelfMedicalUses == 0 && !first.SelfMedicalKnown && second.SelfMedicalUses == 0 && !second.SelfMedicalKnown,
            "the set closed with two distinct players, so the charge is a pack that went to somebody this machine cannot name: it is a conflict and both rows stay unknown");
        Check(user.SelfMedicalUses == 0, "and the player who opened it is still credited nothing");
        Check(area.Conflicts == 1 && area.Packs == 0,
            "the conflict is a number the diagnostic prints, not a silent loss, and no pack was written from it");
        Check(area.NoteHeal(Client, Host, 4.6) && first.SelfMedicalUses == 0,
            "a later heal does not revisit the dropped charge either: it becomes a new candidate and needs a charge of its own");
        area.Settle(7.0);
        Check(first.SelfMedicalUses == 0 && area.Unmatched == 1,
            "with no charge of its own it expires, which is the missing-charge direction the diagnostic names `unmatched`");
    }
    // The review's third condition: no further callback at all. The flush is what settles it, and production runs that
    // flush every frame from `PanelBehaviour.Update` (`SupplyTracker.SettleRemotePacks`), so the row is written without
    // any later heal or pack event to trigger it.
    private static void APackWithoutAFurtherCallbackStillSettles()
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var lateRow = new ImpactCounters();
        rows[Host] = (lateRow, true);
        rows[Mate] = (new ImpactCounters(), true);
        var order = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        order.Observe(Mate, Pack(21, 4u, 4, ResourcePackType.Health), 100.0);
        Check(order.NoteHeal(Mate, Host, 100.1) && order.WaitingOnCharge(Mate, Host),
            "a heal that arrives before its player's charge was observed is held, and named as waiting (the missing-charge direction)");
        Check(lateRow.SelfMedicalUses == 0, "it credits nothing on arrival");
        Check(order.Observe(Mate, Pack(21, 4u, 3, ResourcePackType.Health), 100.4) == PackReadingEvent.SpentHealthPack
              && lateRow.SelfMedicalUses == 0,
            "the charge that arrives after it is a real credential and takes the waiting heal as its candidate - and still writes nothing");
        order.Settle(102.6);
        Check(lateRow.SelfMedicalUses == 1 && lateRow.SelfMedicalKnown,
            "the flush closes the set with that one receiver after the last callback of the sequence, which is the case a rule that waits for another event would lose");
        Check(order.NoteHeal(Mate, Host, 102.7) && lateRow.SelfMedicalUses == 1,
            "and a heal that arrives after the set closed is not folded into it");
        order.Settle(105.5);
        Check(lateRow.SelfMedicalUses == 1 && order.Unmatched == 1,
            "it expires on its own instead of being paid by the next pack, which is why a stale heal cannot inflate the figure");
    }
    private static void AHealThatNeverFindsItsChargeIsNeverPaid()
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var staleRow = new ImpactCounters();
        rows[Host] = (staleRow, true);
        rows[Mate] = (new ImpactCounters(), true);
        var expired = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        expired.Observe(Mate, Pack(33, 5u, 4, ResourcePackType.Health), 200.0);
        expired.NoteHeal(Mate, Host, 200.1);
        Check(expired.Observe(Mate, Pack(33, 5u, 3, ResourcePackType.Health), 210.0) == PackReadingEvent.SpentHealthPack,
            "the charge is still a real consumption when it finally shows up");
        expired.Settle(213.0);
        Check(staleRow.SelfMedicalUses == 0 && expired.Charges == 1,
            "a heal whose charge only shows up ten seconds later is never paid: the pair is per player and bounded, not a running total");
        Check(expired.Unmatched == 1 && expired.Unpaired == 1,
            "the heal expired (missing charge) and the charge closed with no candidate (missing heal); both are counted, and neither writes a row");
    }
    // The counterexample of the review, end to end: one player's resource-pack slot holds a tool pack, a syringe is
    // given to A, the player then swaps to a health pack and opens it for B. A must not be paid out of B's charge.
    //
    // 1.19.73 fix (closure review): this case no longer even creates the wait. A heal is only held while this machine
    // holds a readable HEALTH-pack baseline for that player, and a tool pack is not one - so the syringe's heal is
    // refused on arrival (`NoteHeal` answers false, the caller prints no candidate line and keeps only the efficiency
    // measurement) instead of being queued and then dropped by the swap. A's row is what the review cares about either
    // way: it stays unknown, and the missing-charge counter is not charged for a wait that never existed.
    private static void ASyringeWhosePatientWaitsIsNotPaidByANewPack()
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var syringeRow = new ImpactCounters();
        var packRow = new ImpactCounters();
        var user = new ImpactCounters();
        rows[Host] = (syringeRow, true);
        rows[Mate] = (packRow, true);
        rows[Client] = (user, true);
        var churn = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        Check(churn.Observe(Client, Pack(70, 20u, 2, ResourcePackType.AmmoTool), 300.0) == PackReadingEvent.Baseline,
            "the player's resource-pack slot holds a tool pack, and this machine takes its baseline");
        Check(!churn.NoteHeal(Client, Host, 300.2) && !churn.WaitingOnCharge(Client, Host),
            "the slot holds no health pack, so the syringe's heal is refused instead of held: there is no charge of this slot that could ever pay it");
        Check(churn.Observe(Client, Pack(71, 21u, 3, ResourcePackType.Health), 301.0) == PackReadingEvent.Swapped,
            "the player swapped to a health pack, which is a different item and therefore a break");
        Check(!churn.WaitingOnCharge(Client, Host),
            "the swap severs the pairing, and the refused heal was never in it: the syringe's patient is not a candidate of the new pack");
        Check(churn.Observe(Client, Pack(71, 21u, 2, ResourcePackType.Health), 301.5) == PackReadingEvent.SpentHealthPack,
            "the health pack's own charge is still a real credential");
        Check(churn.NoteHeal(Client, Mate, 301.6), "and the pack's own heal is the only candidate of it");
        churn.Settle(304.0);
        Check(syringeRow.SelfMedicalUses == 0 && !syringeRow.SelfMedicalKnown,
            "A, who was healed by the syringe, is credited no pack: that is the miscount this fix removes");
        Check(packRow.SelfMedicalUses == 1 && packRow.SelfMedicalKnown,
            "B, who really received the health pack, is credited one");
        Check(user.SelfMedicalUses == 0, "and the player who opened the pack is credited nothing");
        Check(churn.Packs == 1 && churn.Conflicts == 0 && churn.Breaks >= 1 && churn.Unmatched == 0,
            "one pack written, no conflict, the swap still visible in the break counter - and nothing in the missing-charge counter, because no heal was ever queued to be dropped");
    }
    // The closure review's last reproducible gap, in the exact order it recorded: a read that fails, then a heal
    // naming A, then the FIRST snapshot of a new medical pack, then one charge of that pack - with no heal for it, or
    // with a heal for B only. A must not be paid out of it.
    //
    // Two holes were open and one rule closes both: `NoteHeal` held a heal with no baseline at all (or with another
    // kind in the slot), and the first baseline kept whatever was waiting, so that pack's first drop turned A into a
    // candidate of a pack A never received. A heal is now only held while this machine holds a readable HEALTH-pack
    // baseline for that player, and the baseline drops anything that was somehow still waiting.
    private static void AHealBeforeTheFirstBaselineIsNeverPaidByIt()
    {
        // (a) the failed read, then the heal, then the new pack's own first charge with no heal at all.
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var syringeRow = new ImpactCounters();
        var packRow = new ImpactCounters();
        rows[Host] = (syringeRow, true);
        rows[Mate] = (packRow, true);
        var evidence = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        evidence.Unreadable(Client, 10.0);
        Check(!evidence.NoteHeal(Client, Host, 10.1) && !evidence.WaitingOnCharge(Client, Host),
            "a heal that arrives with no readable pack baseline for its giver is refused instead of queued, so there is nothing left for a later pack to pay");
        Check(evidence.Observe(Client, Pack(200, 90u, 3, ResourcePackType.Health), 10.2) == PackReadingEvent.Baseline
              && syringeRow.SelfMedicalUses == 0 && !syringeRow.SelfMedicalKnown,
            "the new medical pack's first snapshot is only a baseline, and it inherits the refused heal: nothing is written");
        Check(evidence.Observe(Client, Pack(200, 90u, 2, ResourcePackType.Health), 10.5) == PackReadingEvent.SpentHealthPack,
            "the pack's first real charge is a credential like any other");
        evidence.Settle(13.0);
        Check(syringeRow.SelfMedicalUses == 0 && !syringeRow.SelfMedicalKnown,
            "and it credits A nothing: the pack healed nobody this machine saw, so that row stays `?` instead of taking the syringe's patient");
        Check(evidence.Packs == 0 && evidence.Unpaired == 1 && evidence.Unmatched == 0,
            "one charge with no candidate is unpaired, and no heal was waiting, so the missing-charge counter is 0 - the refusal is a documented answer, not a silent drop");
        Check(packRow.SelfMedicalUses == 0, "and the teammate whose row was never healed holds no pack either");

        // (b) the same, with the new pack's real heal: exactly B is credited, so the refusal above did not disable the
        // path or poison the pack that follows.
        var live = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var refusedRow = new ImpactCounters();
        var healedRow = new ImpactCounters();
        live[Host] = (refusedRow, true);
        live[Mate] = (healedRow, true);
        var recovered = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(live));
        recovered.Unreadable(Client, 20.0);
        Check(!recovered.NoteHeal(Client, Host, 20.1), "the heal without a baseline is refused here too");
        Check(recovered.Observe(Client, Pack(201, 91u, 3, ResourcePackType.Health), 20.2) == PackReadingEvent.Baseline,
            "the new medical pack is taken as the baseline");
        recovered.Observe(Client, Pack(201, 91u, 2, ResourcePackType.Health), 20.5);
        Check(recovered.NoteHeal(Client, Mate, 20.6), "the pack's own heal is taken as the candidate of its charge");
        recovered.Settle(23.0);
        Check(healedRow.SelfMedicalUses == 1 && healedRow.SelfMedicalKnown,
            "so B is credited the one pack that really reached them");
        Check(refusedRow.SelfMedicalUses == 0 && !refusedRow.SelfMedicalKnown && recovered.Packs == 1,
            "while A, whose heal was refused before any pack was readable, stays unknown: the review's sequence now ends without a fabricated pack");

        // (c) no baseline at all, and a baseline that is not a health pack: neither may create a wait, and neither may
        // hand its heal to the next pack this machine reads.
        var bareRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var bareRow = new ImpactCounters();
        bareRows[Host] = (bareRow, true);
        bareRows[Mate] = (new ImpactCounters(), true);
        var bare = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(bareRows));
        Check(!bare.NoteHeal(Client, Host, 30.0) && !bare.WaitingOnCharge(Client, Host),
            "a giver this machine has never read a pack for has no charge to wait for, so the heal is refused");
        Check(bare.Observe(Client, Pack(202, 92u, 2, ResourcePackType.AmmoWeapon), 30.1) == PackReadingEvent.Baseline,
            "an ammo pack in that slot is a baseline of its own");
        Check(!bare.NoteHeal(Client, Host, 30.2) && !bare.WaitingOnCharge(Client, Host),
            "and it is not a health pack, so a heal from that player is refused instead of waiting for a health pack that is not in the slot");
        Check(bare.Observe(Client, Pack(202, 92u, 1, ResourcePackType.AmmoWeapon), 30.5) == PackReadingEvent.SpentOtherPack,
            "a charge of it is a real consumption of another kind");
        bare.Settle(33.0);
        Check(bareRow.SelfMedicalUses == 0 && !bareRow.SelfMedicalKnown && bare.Charges == 0 && bare.Packs == 0,
            "and both refused heals stay out of the medical figure: a charge of another kind and a pack read later pay for neither of them");
    }


    // Every other way the pairing can end without a pack, each asserted with the heal it drops: a sample this machine
    // could not read, the same failure reported by the production read path, a refill, the same item changing kind, and
    // a drop no single application can explain.
    private static void ABreakDropsWhatWaitedForTheOldItem()
    {
        var unreadableRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var unreadableRow = new ImpactCounters();
        unreadableRows[Host] = (unreadableRow, true);
        unreadableRows[Mate] = (new ImpactCounters(), true);
        var sample = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(unreadableRows));
        sample.Observe(Mate, Pack(80, 30u, 3, ResourcePackType.Health), 400.0);
        sample.NoteHeal(Mate, Host, 400.1);
        Check(sample.Observe(Mate, new ResourcePackReading { Known = false }, 400.5) == PackReadingEvent.Unreadable,
            "a slot this machine could not read proves nothing at all");
        Check(!sample.WaitingOnCharge(Mate, Host),
            "and it ends the pairing: the heal that waited for the old reading cannot be paid by whatever is read next");
        Check(sample.Observe(Mate, Pack(80, 30u, 3, ResourcePackType.Health), 401.0) == PackReadingEvent.Baseline,
            "the next readable sample is a baseline again, never a comparison across the gap");
        sample.Observe(Mate, Pack(80, 30u, 2, ResourcePackType.Health), 401.5);
        sample.Settle(404.0);
        Check(unreadableRow.SelfMedicalUses == 0 && sample.Unmatched == 1,
            "so the charge that follows heals nobody this machine saw, and the dropped wait is counted instead of paid");

        var lookupRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var lookupRow = new ImpactCounters();
        lookupRows[Host] = (lookupRow, true);
        lookupRows[Mate] = (new ImpactCounters(), true);
        var failedRead = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(lookupRows));
        failedRead.Observe(Mate, Pack(81, 31u, 3, ResourcePackType.Health), 500.0);
        failedRead.NoteHeal(Mate, Host, 500.1);
        failedRead.Unreadable(Mate, 500.5);
        Check(!failedRead.WaitingOnCharge(Mate, Host),
            "a read that failed outside a sample is reported to the ledger as a break, not as silence - this is the call the production read path makes when its backpack or pack-item hop fails");
        failedRead.Observe(Mate, Pack(81, 31u, 3, ResourcePackType.Health), 500.9);
        failedRead.Observe(Mate, Pack(81, 31u, 2, ResourcePackType.Health), 501.2);
        failedRead.Settle(504.0);
        Check(lookupRow.SelfMedicalUses == 0 && failedRead.Unmatched == 1,
            "so the heal that waited on the unreadable pack is never paid by the next one");

        var refillRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var refillRow = new ImpactCounters();
        refillRows[Host] = (refillRow, true);
        refillRows[Mate] = (new ImpactCounters(), true);
        var refill = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(refillRows));
        refill.Observe(Mate, Pack(82, 32u, 3, ResourcePackType.Health), 600.0);
        refill.NoteHeal(Mate, Host, 600.1);
        Check(refill.Observe(Mate, Pack(82, 32u, 4, ResourcePackType.Health), 600.5) == PackReadingEvent.Refilled,
            "a refilled pack is read as a new baseline, not as a negative charge");
        Check(!refill.WaitingOnCharge(Mate, Host),
            "and the refill drops the wait too: a heal before a restock is not evidence about the pack that arrived after it");
        refill.Observe(Mate, Pack(82, 32u, 3, ResourcePackType.Health), 601.0);
        refill.Settle(604.0);
        Check(refillRow.SelfMedicalUses == 0 && refill.Unmatched == 1, "so nothing is paid out of the restocked item");

        var kindRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var kindRow = new ImpactCounters();
        kindRows[Host] = (kindRow, true);
        kindRows[Mate] = (new ImpactCounters(), true);
        var retyped = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(kindRows));
        retyped.Observe(Mate, Pack(83, 33u, 3, ResourcePackType.Health), 700.0);
        retyped.NoteHeal(Mate, Host, 700.1);
        Check(retyped.Observe(Mate, Pack(83, 33u, 3, ResourcePackType.AmmoTool), 700.5) == PackReadingEvent.Retyped,
            "the same item holding another pack kind is a break like a replacement, not a quiet relabel");
        Check(!retyped.WaitingOnCharge(Mate, Host) && kindRow.SelfMedicalUses == 0,
            "so a heal that waited for a health pack cannot be paid once the slot names a tool pack");

        var ambiguousRows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var ambiguousRow = new ImpactCounters();
        ambiguousRows[Host] = (ambiguousRow, true);
        ambiguousRows[Mate] = (new ImpactCounters(), true);
        var ambiguous = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(ambiguousRows));
        ambiguous.Observe(Mate, Pack(84, 34u, 20, ResourcePackType.Health), 800.0);
        ambiguous.NoteHeal(Mate, Host, 800.1);
        Check(ambiguous.Observe(Mate, Pack(84, 34u, 2, ResourcePackType.Health), 800.5) == PackReadingEvent.Ambiguous,
            "a drop no single application explains is refused as a credential instead of being read as eighteen packs");
        Check(!ambiguous.WaitingOnCharge(Mate, Host),
            "and it severs the pairing, so the heal that waited is dropped rather than handed to the next explained charge");
        ambiguous.Observe(Mate, Pack(84, 34u, 2, ResourcePackType.Health), 800.9);
        ambiguous.Observe(Mate, Pack(84, 34u, 1, ResourcePackType.Health), 801.2);
        ambiguous.Settle(804.0);
        Check(ambiguousRow.SelfMedicalUses == 0 && ambiguous.Unmatched == 1,
            "the explained charge that follows still pays nobody this machine saw");
    }
    // Two real packs, one after the other, must not share callbacks - and when the two cannot be told apart the answer
    // stays unknown instead of being counted twice or split in half.
    private static void TwoAdjacentPacksDoNotShareCallbacks()
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var firstRow = new ImpactCounters();
        var secondRow = new ImpactCounters();
        rows[Host] = (firstRow, true);
        rows[Mate] = (secondRow, true);
        rows[Client] = (new ImpactCounters(), true);
        var mixed = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        mixed.Observe(Client, Pack(100, 50u, 4, ResourcePackType.Health), 900.0);
        mixed.Observe(Client, Pack(100, 50u, 3, ResourcePackType.Health), 900.5);
        mixed.NoteHeal(Client, Host, 900.6);
        Check(mixed.NoteHeal(Client, Mate, 900.7),
            "a second, different receiver inside the same charge is taken as a candidate of it, not as a certainty");
        mixed.Observe(Client, Pack(100, 50u, 2, ResourcePackType.Health), 901.0);
        Check(firstRow.SelfMedicalUses == 0 && secondRow.SelfMedicalUses == 0,
            "the next charge closes the first set as it stands: two candidates, so it is dropped instead of being split between them");
        mixed.NoteHeal(Client, Mate, 901.1);
        mixed.Settle(904.0);
        Check(firstRow.SelfMedicalUses == 0 && !firstRow.SelfMedicalKnown,
            "the first pack stays unknown - the two callbacks cannot be told apart, and the conservative side is `?`, not a guess");
        Check(secondRow.SelfMedicalUses == 1 && secondRow.SelfMedicalKnown,
            "while the second pack's own heal is its only candidate and is credited to that row");
        Check(mixed.Conflicts == 1 && mixed.Packs == 1 && mixed.Charges == 2,
            "two charges, one conflict, one written pack: no callback was counted twice and none was moved to the other row");

        var told = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var leftRow = new ImpactCounters();
        var rightRow = new ImpactCounters();
        told[Host] = (leftRow, true);
        told[Mate] = (rightRow, true);
        told[Client] = (new ImpactCounters(), true);
        var apart = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(told));
        apart.Observe(Client, Pack(101, 51u, 4, ResourcePackType.Health), 910.0);
        apart.Observe(Client, Pack(101, 51u, 3, ResourcePackType.Health), 910.5);
        apart.NoteHeal(Client, Host, 910.6);
        apart.Observe(Client, Pack(101, 51u, 2, ResourcePackType.Health), 911.0);
        apart.NoteHeal(Client, Mate, 911.1);
        apart.Settle(914.0);
        Check(leftRow.SelfMedicalUses == 1 && rightRow.SelfMedicalUses == 1 && apart.Conflicts == 0 && apart.Packs == 2,
            "two adjacent packs that really do have one receiver each are two packs on two rows - the fix narrows the guess, it does not stop counting");
    }
    private static void AClosedChargeAndAnUnwritableRowWriteNothing()
    {
        var rows = new Dictionary<ulong, (ImpactCounters Row, bool InSlot)>();
        var heldRow = new ImpactCounters();
        rows[Host] = (heldRow, true);
        rows[Mate] = (new ImpactCounters(), false);
        var quiet = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        quiet.Observe(Mate, Pack(110, 60u, 3, ResourcePackType.Health), 1000.0);
        quiet.Observe(Mate, Pack(110, 60u, 2, ResourcePackType.Health), 1000.5);
        quiet.Settle(1003.0);
        Check(quiet.Unpaired == 1 && quiet.Packs == 0 && heldRow.SelfMedicalUses == 0,
            "a charge that healed nobody this machine saw is counted as unpaired and writes no row");

        quiet.Observe(Mate, Pack(110, 60u, 3, ResourcePackType.Health), 1005.0);
        quiet.Observe(Mate, Pack(110, 60u, 2, ResourcePackType.Health), 1005.5);
        Check(quiet.NoteHeal(Mate, Mate, 1005.7), "a receiver who left their slot is still a candidate of the charge");
        quiet.Settle(1008.0);
        Check(quiet.Skipped == 1 && quiet.Packs == 0 && heldRow.SelfMedicalUses == 0,
            "and the closed set is skipped and counted rather than written somewhere else");

        quiet.Observe(Mate, Pack(110, 60u, 3, ResourcePackType.Health), 1010.0);
        quiet.Observe(Mate, Pack(110, 60u, 2, ResourcePackType.Health), 1010.5);
        quiet.NoteHeal(Mate, 0x999UL, 1010.7);
        quiet.Settle(1013.5);
        Check(quiet.Skipped == 2 && quiet.Packs == 0,
            "a receiver this machine holds no row for is skipped the same way, so a figure that cannot be shown is a number in the diagnostic instead of a fabricated row");

        var guards = new MedicalPackEvidence(new MedicalPackCredit(), RowsOf(rows));
        Check(!guards.NoteHeal(0UL, Host, 1.0) && !guards.NoteHeal(Mate, 0UL, 1.0) && !guards.NoteHeal(Mate, Host, double.NaN),
            "a heal with no giver, no receiver or no clock is not a candidate of anything");
        Check(guards.Observe(0UL, Pack(1, 1u, 1, ResourcePackType.Health), 1.0) == PackReadingEvent.Unreadable
              && guards.Observe(Mate, Pack(1, 1u, -1, ResourcePackType.Health), 1.0) == PackReadingEvent.Unreadable,
            "and a sample nobody can attribute, or one with a negative charge count, is unreadable instead of being compared");
        guards.Settle(double.NaN);
        Check(guards.Packs == 0, "a flush with no clock writes nothing at all");
    }

    private static ResourcePackReading Pack(long item, uint itemId, int uses, int packType)
        => new ResourcePackReading { Known = true, Item = item, ItemId = itemId, Uses = uses, PackType = packType };

    private static Func<ulong, MedicalRowCandidate> RowsOf(Dictionary<ulong, (ImpactCounters Row, bool InSlot)> rows)
        => lookup => rows.TryGetValue(lookup, out (ImpactCounters Row, bool InSlot) entry)
            ? new MedicalRowCandidate { Known = true, InSlot = entry.InSlot, Row = entry.Row }
            : default;

    private static void DisinfectionIsExcludedFromThePackCount()
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(Client, false);
        packs.NoteExcludedGive(Host, 0.2);
        Check(packs.End(bracket, null).Outcome == PackApplyOutcome.Empty && packs.Packs == 0,
            "a disinfection give inside an application window is not a health pack and does not make the window one");
        Check(packs.ExcludedGives == 1, "the exclusion is a number in the ledger, so it is evidence and not a comment beside a patch");
    }

    private static void AnApplicationThatThrewIsNoPack()
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(Client, false);
        packs.NoteGive(bracket, Host, 0.2);
        Check(packs.End(bracket, new InvalidOperationException("native failed")).Outcome == PackApplyOutcome.Invalid && packs.Packs == 0,
            "an application that threw did not complete, so the gives it already saw do not become a pack");
    }

    private static void NativeUnitsFollowTheSlotCap()
    {
        Check(Math.Abs(PackApplyLedger.Units(0.2, 100) - 20) < 1e-9, "one original pack use at the native 100 cap is 20 units");
        Check(Math.Abs(PackApplyLedger.Units(0.0333, 600) - 19.98) < 1e-6,
            "the same 20 units at a raised 600 cap is a relative 0.0333, which is the `intended=3.331` the fixed report measured");
        Check(Math.Abs(PackApplyLedger.Relative(20, 600) - 1.0 / 30) < 1e-9, "the relation is invertible, which is what the efficiency scale relies on");
        Check(double.IsNaN(PackApplyLedger.Units(0.2, 0)) && double.IsNaN(PackApplyLedger.Units(double.NaN, 100))
              && double.IsNaN(PackApplyLedger.Relative(20, -1)),
            "an unreadable cap or amount yields no unit count instead of an invented one");
    }

    // The rule above only decides anything if the native path asks it. `SupplyTracker` and the reflection-installed
    // hooks bind game types and cannot be linked here, so their lines are read as source - the same static wiring
    // check the release suites use, with the comments stripped so a comment may still name a call this build must
    // not make.
    private static void TheApplicationBracketIsWiredIntoTheTracker()
    {
        string root = SourceRoot();
        if (root == null) return;
        string tracker = Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));
        string hooks = Code(File.ReadAllText(Path.Combine(root, "PackApplicationPatches.cs")));
        Check(tracker.Contains("if (!Packs.NoteGive(bracket, receiverOwner.Lookup, amountRel, giverAgrees))"),
            "a give inside the application window reaches the ledger, deduplicated by receiver and gated on the named giver");
        Check(tracker.Contains("bool giverAgrees = giverOwner == null || bracket.Owner == 0UL || giverOwner.Lookup == bracket.Owner;"),
            "a give whose named giver is known to be somebody else is refused instead of being credited as this pack's health");
        Check(tracker.Contains("int credited = Credit.Apply(result, CandidateFor);"),
            "the production write goes through the one credit rule the suite exercises, not a copy of it");
        Check(!tracker.Contains("PackUsers.TryGetValue(result.Owner") && tracker.Contains("private static MedicalRowCandidate CandidateFor(ulong lookup)"),
            "the pack's user is never credited: only the receivers' own rows are resolved, and a row this machine does not hold is skipped");
        // The review's gate, and its limit: the BRACKET's credit path must not ask whether this machine may *track*
        // that player. On a client `ShouldTrack` is true for its own row only, which dropped a real application to a
        // remote teammate. The 1.19.73 evidence path below is a different path with a different bound - it does ask
        // it about the RECEIVER - because that path exists to fill a row this machine publishes, and the two are
        // asserted apart so neither is read as the other.
        Check(!tracker.Contains("ShouldTrack(owner)"),
            "the bracket's own receiver resolution is not gated on ShouldTrack, so a client's real application still reaches the teammate's settlement row");
        Check(tracker.Contains("return new MedicalRowCandidate { Known = row != null, InSlot = owner.IsInSlot, Row = row };"),
            "what is required of a receiver row is only that it exists and belongs to a slotted player");
        // An application whose user could not be read still returns its bracket, so the finalizer can pop it.
        Check(tracker.Contains("return Packs.Begin(0UL, bot);"),
            "an unowned application returns the bracket it opened instead of leaving a stale window open");
        Check(tracker.Contains("if (Packs.NoteUnbracketedGive(receiverOwner.Lookup, amountRel))"),
            "a heal with no bracket open is recorded as an unbracketed heal, never as a pack");
        Check(tracker.Contains("Packs.NoteExcludedGive("),
            "disinfection is handed to the exclusion counter instead of the give counter");
        Check(hooks.Contains("SupplyTracker.BeginApply(") && hooks.Contains("SupplyTracker.EndApply("),
            "the bracket is opened and closed around the native application, bot entry point included");
        Check(hooks.Contains("nameof(ResourcePackFirstPerson.ApplyPackBot)") && hooks.Contains("nameof(PlayerAgent.GiveDisinfection)"),
            "both the bot application and the disinfection call are bound statically by name, so neither path is silently lost");
        // The interop exposes ApplyPackBot as a *static* method; a prefix that took `__instance` from it would be
        // patched onto an instance method and silently never run.
        Check(hooks.Contains("private static void ApplyPackBotPrefix(PlayerAgent ownerAgent, PlayerAgent receiverAgent, ref PackBracket __state)"),
            "the bot application prefix takes its arguments and no instance, which is what the static native signature has");
        Check(!hooks.Contains("TypeByName") && !hooks.Contains("GetField("),
            "nothing in the pack hooks is resolved by reflection: the type, the method and its parameters are all static");
        Check(!tracker.Contains("ShouldTrack(change.Giver)"),
            "the tracked-player test still decides only where efficiency is credited, never what the heal was");
    }

    private static void TheHealthKindRuleIsWiredIntoTheTracker()
    {
        string root = SourceRoot();
        if (root == null) return;
        string tracker = Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));
        Check(tracker.Contains("if (!data.source.TryGet(out var agent)) return null;"),
            "the tracker measures a heal only when the packet named a source agent at all, so a heal with no resolvable source never becomes a pack");
        Check(tracker.Contains("bool sourceIsPlayer = giver != null;"),
            "the tracker records whether the packet's source resolved to a player agent at all");
        Check(tracker.Contains("Record(change.Giver, use, \"medical\");"),
            "the heal keeps its give/receive efficiency measurement, which is the semantic this release must not lose");
        Check(!tracker.Contains("RecordHealthConsumption"),
            "and the unbounded `RecordHealthConsumption` form stays dead: `ReceiveAddHealth` on its own is not evidence of a pack");
        // 1.19.73: the pack that was opened on another machine. The credential is that player's own pack charge, so
        // the heal path has to hand the heal to the evidence ledger, the ledger has to pay through the one credit
        // rule, and the charge has to be READ off the synced backpack instead of inferred from a heal. This is the
        // path the recorded Survival host was missing.
        string evidence = Code(File.ReadAllText(Path.Combine(root, "MedicalPackEvidence.cs")));
        string hooks = Code(File.ReadAllText(Path.Combine(root, "SupplyPatches.cs")));
        string plugin = Code(File.ReadAllText(Path.GetFullPath(Path.Combine(root, "..", "core", "HawCore", "Plugin.cs"))));
        string runtime = Code(File.ReadAllText(Path.GetFullPath(Path.Combine(root, "..", "core", "HawCore", "Modules", "CombatSharing", "CombatSharingRuntime.cs"))));
        Check(tracker.Contains("if (NoteRemotePack(change, use)) return;"),
            "a heal this machine did not bracket is handed to the one evidence path, which answers whether it owns the heal");
        Check(tracker.Contains("if (giver.IsLocal || (SNet.IsMaster && giver.IsBot)) return false;"),
            "the pack this machine opened itself - its own seat, or a bot it simulates - is refused here: the native bracket is its count, and a second one would be a duplicate");
        Check(tracker.Contains("if (Packs.Current != null) return false;"),
            "and a heal that arrives inside a bracket of this machine is never credited beside that bracket");
        Check(tracker.Contains("if (!CombatTracker.ShouldTrack(receiver)) return false;"),
            "only a receiver row this machine publishes is written: the receiver's row, never the giver's");
        Check(!tracker.Contains("ShouldTrack(owner)"),
            "while the bracket's own credit path stays ungated on tracking, so a client's real application still reaches the teammate's row");
        Check(tracker.Contains("ResourcePackFirstPerson pack = item != null ? item.TryCast<ResourcePackFirstPerson>() : null;")
              && tracker.Contains("List<int> prefabKinds = pack == null ? LoadedPrefabKinds(slot.ItemID) : null;")
              && tracker.Contains("if (!ResourcePackKindResolver.TryResolve(pack != null, pack != null ? (int)pack.m_packType : 0, prefabKinds, out int packType))")
              && tracker.Contains("Note(\"pack-read-unverified-kind\", \"[MEDICAL TRACE] synchronized item has no verified native pack kind; no remote pack counted\");"),
            "the pack's kind is read off the game's own pack item, or when the synced instance has no ResourcePackFirstPerson component from the loaded prefabs of the same item id; a pack with no kind or conflicting kinds stays unreadable instead of being guessed");
        Check(tracker.Contains("PackType = packType,") && tracker.Contains("Uses = charges.BulletsInPack,"),
            "and the credential is the pair the game already keeps on that player's storage: the item's native pack kind and the charges left in it");
        Check(tracker.Contains("if (!Remote.NoteHeal(giver.Lookup, receiver.Lookup, Now()))")
              && tracker.Contains("\"pack-remote-unheld\""),
            "the heal is handed to the ledger the cases above drive, and a heal the ledger refuses prints the honest line (`pack-remote-unheld`) instead of a candidate one - and only handed either way: this callback writes no row");
        Check(evidence.Contains("_credit.Apply(payload, _rows);") && evidence.Contains("PackId = --_serial,"),
            "and the pack is written through `MedicalPackCredit.Apply` - the same function the native bracket pays through, not a parallel copy");
        Check(evidence.Contains("if (!ResourcePackType.IsHealthPack(reading.PackType))"),
            "only an identified health pack opens an application: an ammo pack or a tool refill is a real charge and no health pack");
        Check(evidence.Contains("int spent = row.Uses - reading.Uses;") && evidence.Contains("if (spent > MaxChargesPerReading)"),
            "the count comes from a drop of the charges on the same item, and an unexplained drop is refused instead of being read as many packs");
        Check(!evidence.Contains("AddHealth") && !evidence.Contains("ReceiveAddHealth") && !evidence.Contains("health.Get("),
            "and the rule never reads a heal amount as a pack: no heal callback or health packet is named in it at all");
        // 1.19.73 fix, from the review of the first cut: a pairing may not cross a break, a charge with two receivers may
        // not be written, and the close has to be executed on the frame even when no further callback arrives.
        Check(tracker.Contains("Remote.Unreadable(owner.Lookup, Now());") && tracker.Contains("Remote.Unreadable(lookup, Now());")
              && tracker.Contains("if (ownerLookup != 0UL) Remote.Unreadable(ownerLookup, Now());")
              && tracker.Contains("catch (Exception) { }"),
            "all three production read paths report a failed read to the ledger, including the one that threw (a hop that threw is a failed read, not stale state), so a pack this machine could not see severs the pairing instead of silently leaving it open");
        Check(evidence.Contains("private void Break(Giver row)") && evidence.Contains("row.Waiting.Clear();"),
            "and a break drops the heals that were waiting for the old item - the counterexample where a syringe's patient is paid by the next health pack");
        // 1.19.73 fix (closure review): the three conditions the last reproducible gap needed - a wait requires a
        // readable health pack, the first baseline inherits nothing, and the remote path is the host's alone.
        Check(evidence.Contains("if (!row.Seen || !ResourcePackType.IsHealthPack(row.PackType)) return false;"),
            "a heal is only ever held - as a candidate or as a wait - while this machine holds a readable health-pack baseline for that player: no baseline, another kind in the slot and a failed read all refuse it");
        Check(evidence.Contains("private void Baseline(Giver row, ResourcePackReading reading, double now)"),
            "and the first reading of an item is the baseline and drops whatever was still waiting, so a pack's first consumption can never inherit a heal seen before this machine read any pack at all");
        Check(tracker.Contains("if (!SNet.IsMaster) return false;"),
            "the remote evidence path is the host's own, so no client figure moves from 1.19.72 without being asked; the local bracket is untouched either way");
        Check(evidence.Contains("if (row.Item != reading.Item || row.ItemId != reading.ItemId)")
              && evidence.Contains("if (row.PackType != reading.PackType)")
              && evidence.Contains("if (reading.Uses > row.Uses)"),
            "a replaced item, a changed pack kind and a refill are breaks, not quiet baseline moves");
        Check(evidence.Contains("if (candidates == 1) { Pay(window.Order[0]); return; }") && evidence.Contains("Conflicts++;"),
            "a charge is written only when its candidate set closes with exactly one receiver, and two or more is a counted conflict instead of an AOE assumption");
        Check(evidence.Contains("if (row.Open != null) Decide(row, row.Open);"),
            "a new charge closes the previous set first, so two adjacent packs never share a callback");
        Check(tracker.Contains("Remote.Settle(Now());") && tracker.Contains("internal static void SettleRemotePacks()")
              && runtime.Contains("SupplyTracker.SettleRemotePacks();"),
            "and the close is a real call on the frame: `CombatSharingRuntime.Tick` flushes the ledger, so a sequence with no further callback still settles");
        Check(runtime.IndexOf("SupplyTracker.SettleRemotePacks();", StringComparison.Ordinal)
              == runtime.LastIndexOf("SupplyTracker.SettleRemotePacks();", StringComparison.Ordinal),
            "and it flushes once per frame: a second call with the same clock settles nothing, and the reset in that same frame empties the ledger the second call would have read");
        Check(tracker.Contains("\"pack-remote-credited\"") && tracker.Contains("\"pack-remote-conflict\"")
              && tracker.Contains("\"pack-remote-unmatched\"") && tracker.Contains("\"pack-remote-unpaired\"")
              && tracker.Contains("\"pack-remote-skipped\""),
            "the diagnostics distinguish a written pack, a conflict, a missing charge, a charge that healed nobody and a row this machine cannot write");
        Check(hooks.Contains("AccessTools.Method(typeof(PlayerBackpackManager), \"ReceiveAmmoSync\")"),
            "the charge edge is the game's own ammo storage sync, resolved by name so an interop drift is one diagnostic line");
        Check(hooks.Contains("harmony.Patch(target, postfix: new HarmonyMethod("),
            "and it is registered in the NAMED postfix slot - the shape whose positional form once put the pack bracket's finalizer into ApplyTranspilers");
        Check(hooks.Contains("SupplyTracker.ObserveResourcePack(data.PlayerLookup)"),
            "the sync hands exactly the player it names to the production reading");
        Check(runtime.Contains("PackChargePatches.Install(harmony);") && plugin.Contains("CombatSharingRuntime.Install(harmony);"),
            "and the core installs the pack-charge hooks from `HawCorePlugin.Load` through `CombatSharingRuntime.Install`, so a missing target degrades into a diagnostic instead of a failed load");
    }

    private static string Code(string text)
    {
        if (text == null) return string.Empty;
        var kept = new List<string>(text.Length / 40 + 8);
        foreach (string line in text.Split('\n'))
            if (!line.TrimStart().StartsWith("//", StringComparison.Ordinal)) kept.Add(line);
        return string.Join("\n", kept);
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GTFOCombatPanel.csproj"))) directory = directory.Parent;
        return directory != null ? directory.FullName : null;
    }

    private static void Check(bool condition, string description)
    {
        _assertions++;
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
    }
}
