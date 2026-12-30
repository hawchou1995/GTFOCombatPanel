using System;
using System.Collections.Generic;
using System.Linq;
using HawChow.GTFOCombatPanel;

// 1.19.99 supplementary: a host's own confirmed medical pack count on a remote beneficiary must not be
// wiped by that beneficiary's ordinary client row. The host measures every seat itself: `MedicalPackCredit.Apply`
// (native bracket or the host-only remote-pack evidence path) writes `CreditSelfSupply(Medical)` into the
// capture row of the receiver. When a later ordinary snapshot from that seat replaces the total/ammo pair,
// `CombatMerge.ApplyRemote` drops the split on the projected clone, while `SquadExchange.Project` forced
// `HostMedicalObservedLowerBound` to 0 on the authority. The host-confirmed positive count then vanished
// from the cell and from settlement. The fix carries that same locally measured positive count in the
// independent witness field for remote rows only (same run, same person, max not sum).
internal static class HostMedicalProjectionScenarios
{
    private const ulong Host = 0x91, Guest = 0x92, Other = 0x93;
    private const char LowerBoundMark = '\u2265';

    private static SquadExchange HostOpen()
    {
        var ex = new SquadExchange();
        ex.Configure(Host, 1, 2, 3, 4);
        ex.SetRoster(new[]
        {
            new SquadPeer(Host, 0, true, false, true),
            new SquadPeer(Guest, 1, false, false, false),
            new SquadPeer(Other, 2, false, false, false),
        }, true);
        ex.OnHello(Guest, 1, 1f, out _);
        ex.OnHello(Other, 1, 1f, out _);
        return ex;
    }

    private static SquadExchange ClientOpen()
    {
        var ex = new SquadExchange();
        ex.Configure(Guest, 1, 2, 3, 4);
        ex.SetRoster(new[]
        {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Guest, 1, true, false, false),
            new SquadPeer(Other, 2, false, false, false),
        }, false);
        ex.OnHello(Host, 1, 1f, out _);
        ex.OnHello(Other, 1, 1f, out _);
        return ex;
    }

    private static SyncSnapshot Snap(ulong owner, uint total, uint ammo) => new SyncSnapshot
    {
        Owner = owner, SelfSupplyUses = total, SelfAmmoUses = ammo
    };

    private static SyncProtocol.SupplyKinds Kinds(ulong owner, uint total, uint ammo, uint med) =>
        new SyncProtocol.SupplyKinds { Owner = owner, Total = total, Ammo = ammo, Tool = total - ammo - med, Medical = med };

    private static CombatPlayer Projected(SquadExchange ex, IReadOnlyList<CombatPlayer> measured, ulong local, bool authority, ulong owner)
        => ex.Project(measured, local, authority).Single(row => row.Lookup == owner);

    private static ImpactCounters Impact(SquadExchange ex, IReadOnlyList<CombatPlayer> measured, ulong local, bool authority, ulong owner)
        => Projected(ex, measured, local, authority, owner).Impact;

    private static string Cell(ImpactCounters impact, ulong owner)
    {
        var input = new ImpactInput { Name = "Seat", Lookup = owner, Counters = impact };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        return ImpactBoard.MetricFields(report.Entries[0], ImpactMetric.SupplyEfficiency, KillTier.Minor, false, true)[0];
    }

    internal static void RunInto(Action<bool, string> check)
    {
        HostOrdinaryRowDoesNotEraseConfirmedCount(check);
        InsufficientOrMissingSplitDoesNotEraseConfirmedCount(check);
        DuplicateAndBidirectionalCountsStaySingle(check);
        ClientOnlyObservationPathIsUnchanged(check);
        NewExpeditionDoesNotCarryHostConfirmedCount(check);
    }

    // The red path: host confirms one medical pack on the remote beneficiary, then the beneficiary's ordinary
    // ammo-only snapshot changes the total/ammo pair and leaves no split for it.
    private static void HostOrdinaryRowDoesNotEraseConfirmedCount(Action<bool, string> check)
    {
        SquadExchange ex = HostOpen();
        var guest = new CombatPlayer(Guest);
        guest.Impact.CreditSelfSupply(SupplyPackKind.Medical);
        check(guest.Impact.SelfMedicalCredited && guest.Impact.SelfMedicalUses == 1 && guest.Impact.SelfSupplyKindsKnown,
            "host evidence path credits one confirmed medical pack to the remote beneficiary's capture row");
        check(ex.OnSnapshot(Guest, 1, Snap(Guest, 2, 2), 2f).Accepted,
            "the host receives the beneficiary's ordinary ammo-only row");
        CombatPlayer shown = Projected(ex, new[] { guest }, Host, true, Guest);
        ImpactCounters impact = shown.Impact;
        check(impact.HostMedicalObservedLowerBound == 1,
            "the locally host-confirmed count survives the ordinary remote row: " + impact.HostMedicalObservedLowerBound);
        check(impact.SelfSupplyUses == 2 && impact.SelfAmmoUses == 2 && impact.SelfMedicalUses == 0
              && impact.SelfToolUses == 0 && !impact.SelfSupplyKindsKnown && !impact.SelfMedicalComplete,
            "the ordinary row keeps its own fields and no split or zero is fabricated");
        string cell = Cell(impact, Guest);
        check(cell.EndsWith("/ 1", StringComparison.Ordinal) && cell.IndexOf(LowerBoundMark) < 0,
            "the host's confirmed count prints as an integer, not a lower bound: " + cell);
        check(guest.Impact.SelfMedicalUses == 1 && guest.Impact.SelfSupplyUses == 1 && guest.Impact.SelfSupplyKindsKnown,
            "the host capture store still holds its own measurement untouched");
        ImpactCounters repeated = Impact(ex, new[] { guest }, Host, true, Guest);
        check(repeated.HostMedicalObservedLowerBound == 1 && repeated.SelfMedicalUses == 0
              && Cell(repeated, Guest).EndsWith("/ 1", StringComparison.Ordinal),
            "repeating the projection neither loses nor doubles the host-confirmed count");

        var settlement = new SettlementRows();
        ImpactCounters settled = settlement.Update(new[] { shown }, ex.Generation).Single(row => row.Lookup == Guest).Impact;
        check(settled.HostMedicalObservedLowerBound == 1 && Cell(settled, Guest).EndsWith("/ 1", StringComparison.Ordinal),
            "the settlement row keeps the confirmed integer: " + Cell(settled, Guest));
        ImpactCounters settledAgain = settlement.Update(new[] { Projected(ex, new[] { guest }, Host, true, Guest) }, ex.Generation)
            .Single(row => row.Lookup == Guest).Impact;
        check(settledAgain.HostMedicalObservedLowerBound == 1 && Cell(settledAgain, Guest).EndsWith("/ 1", StringComparison.Ordinal),
            "a later settlement refresh keeps the same confirmed count without summing it again");
    }

    private static void InsufficientOrMissingSplitDoesNotEraseConfirmedCount(Action<bool, string> check)
    {
        SquadExchange ex = HostOpen();
        var guest = new CombatPlayer(Guest);
        guest.Impact.CreditSelfSupply(SupplyPackKind.Medical);
        check(ex.OnSnapshot(Guest, 1, Snap(Guest, 2, 2), 2f).Accepted, "ordinary row accepted");

        check(ex.OnSupplyKinds(Guest, 1, Kinds(Guest, 2, 2, 0), 2.1f).Accepted,
            "the beneficiary's valid balanced split reports fewer medical packs than the host confirmed");
        ImpactCounters impact = Impact(ex, new[] { guest }, Host, true, Guest);
        check(impact.SelfSupplyKindsKnown && impact.SelfMedicalUses == 0 && impact.SelfAmmoUses == 2
              && impact.HostMedicalObservedLowerBound == 1,
            "an insufficient beneficiary split does not overwrite the host-confirmed positive count");
        string cell = Cell(impact, Guest);
        check(cell.EndsWith("/ 2 / 0 / 1", StringComparison.Ordinal) && cell.IndexOf(LowerBoundMark) < 0,
            "the stronger host-confirmed count is printed: " + cell);

        check(ex.OnSnapshot(Guest, 1, Snap(Guest, 5, 1), 2.2f).Accepted,
            "a newer pair arrives with no split describing it");
        impact = Impact(ex, new[] { guest }, Host, true, Guest);
        check(impact.SelfSupplyUses == 5 && impact.SelfAmmoUses == 1 && !impact.SelfSupplyKindsKnown
              && impact.HostMedicalObservedLowerBound == 1,
            "the missing split drops only the split and keeps the host-confirmed count");
        cell = Cell(impact, Guest);
        check(cell.EndsWith("/ 1 / ? / 1", StringComparison.Ordinal) && cell.IndexOf(LowerBoundMark) < 0,
            "the missing split leaves ammo/tool unknown beside the confirmed host count: " + cell);
    }

    private static void DuplicateAndBidirectionalCountsStaySingle(Action<bool, string> check)
    {
        SquadExchange ex = HostOpen();
        var guest = new CombatPlayer(Guest);
        guest.Impact.CreditSelfSupply(SupplyPackKind.Medical); // A (the host) gives B one pack
        guest.Impact.CreditSelfSupply(SupplyPackKind.Medical); // B uses one pack on itself
        check(guest.Impact.SelfMedicalUses == 2 && guest.Impact.SelfSupplyUses == 2 && guest.Impact.SelfSupplyKindsKnown,
            "both a pack given to B and one B used on itself are credited to B");
        var giver = new CombatPlayer(Host);
        giver.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        check(ex.OnSnapshot(Guest, 1, Snap(Guest, 2, 2), 2f).Accepted, "beneficiary's ordinary row accepted");
        List<CombatPlayer> rows = ex.Project(new[] { giver, guest }, Host, true);
        ImpactCounters beneficiary = rows.Single(row => row.Lookup == Guest).Impact;
        ImpactCounters giverImpact = rows.Single(row => row.Lookup == Host).Impact;
        check(beneficiary.HostMedicalObservedLowerBound == 2 && beneficiary.SelfMedicalUses == 0
              && beneficiary.SelfSupplyUses == 2 && beneficiary.SelfAmmoUses == 2 && !beneficiary.SelfSupplyKindsKnown,
            "both confirmed packs count for B across B's ordinary row without doubling");
        string cell = Cell(beneficiary, Guest);
        check(cell.EndsWith("/ 2", StringComparison.Ordinal) && cell.IndexOf(LowerBoundMark) < 0,
            "the confirmed integer is drawn once: " + cell);
        check(giverImpact.SelfMedicalUses == 0 && giverImpact.HostMedicalObservedLowerBound == 0,
            "the giver's own row is not credited with B's packs");

        check(ex.OnSupplyKinds(Guest, 1, Kinds(Guest, 2, 2, 0), 2.2f).Accepted
              && ex.OnSupplyKinds(Guest, 1, Kinds(Guest, 2, 2, 0), 2.3f).Accepted,
            "the same split reported twice is cached, not accumulated");
        ImpactCounters duplicate = Impact(ex, new[] { giver, guest }, Host, true, Guest);
        check(duplicate.SelfMedicalUses == 0 && duplicate.HostMedicalObservedLowerBound == 2
              && Cell(duplicate, Guest).EndsWith("/ 2 / 0 / 2", StringComparison.Ordinal),
            "a duplicated split and repeated projection do not add the host count again: " + Cell(duplicate, Guest));

        check(ex.OnSnapshot(Guest, 1, Snap(Guest, 7, 1), 2.4f).Accepted, "beneficiary's newer row accepted");
        check(ex.OnSupplyKinds(Guest, 1, Kinds(Guest, 7, 1, 4), 2.4f).Accepted,
            "the beneficiary reports a valid split with more medical packs than the host confirmed");
        ImpactCounters stronger = Impact(ex, new[] { giver, guest }, Host, true, Guest);
        check(stronger.SelfMedicalUses == 4 && stronger.SelfSupplyKindsKnown && stronger.SelfSupplyUses == 7
              && stronger.SelfAmmoUses == 1 && stronger.SelfToolUses == 2 && stronger.HostMedicalObservedLowerBound == 2,
            "a beneficiary split with more packs stays intact and is not overwritten by the smaller host count");
        cell = Cell(stronger, Guest);
        check(cell.EndsWith("/ 1 / 2 / 4", StringComparison.Ordinal) && cell.IndexOf(LowerBoundMark) < 0,
            "the stronger beneficiary split is displayed, never summed with the host witness: " + cell);

        var uncle = new CombatPlayer(Other);
        check(ex.OnSnapshot(Other, 1, Snap(Other, 2, 2), 2.5f).Accepted, "uncredited beneficiary ordinary row accepted");
        ImpactCounters clean = Impact(ex, new[] { uncle }, Host, true, Other);
        check(clean.HostMedicalObservedLowerBound == 0 && !clean.SelfSupplyKindsKnown && clean.SelfMedicalUses == 0
              && !Cell(clean, Other).EndsWith("/ 1", StringComparison.Ordinal),
            "an uncredited host row invents no host-confirmed medical count: " + Cell(clean, Other));
    }

    private static void ClientOnlyObservationPathIsUnchanged(Action<bool, string> check)
    {
        SquadExchange ex = ClientOpen();
        var own = new CombatPlayer(Guest);
        own.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        check(ex.OnSnapshot(Host, 1, Snap(Guest, 3, 1), 2f).Accepted
              && ex.OnSupplyKinds(Host, 1, Kinds(Guest, 3, 1, 2), 2f).Accepted,
            "the host reports its paired positive observation to the client");
        ImpactCounters clientOwn = Impact(ex, new[] { own }, Guest, false, Guest);
        check(clientOwn.HostMedicalObservedLowerBound == 2 && clientOwn.SelfSupplyUses == 1 && clientOwn.SelfMedicalUses == 0,
            "the client's existing independent host-observation path is unchanged");
        check(Cell(clientOwn, Guest).EndsWith("/ 1 / 0 / 2", StringComparison.Ordinal),
            "the client cell is unchanged: " + Cell(clientOwn, Guest));

        var remoteMeasured = new CombatPlayer(Other);
        remoteMeasured.Impact.CreditSelfSupply(SupplyPackKind.Medical);
        check(ex.OnSnapshot(Host, 1, Snap(Other, 2, 2), 3f).Accepted,
            "the host reports another client's ordinary row to this client");
        ImpactCounters clientRemote = Impact(ex, new[] { remoteMeasured }, Guest, false, Other);
        check(clientRemote.HostMedicalObservedLowerBound == 0 && !clientRemote.SelfSupplyKindsKnown
              && clientRemote.SelfMedicalUses == 0 && clientRemote.SelfSupplyUses == 2 && clientRemote.SelfAmmoUses == 2,
            "a client never turns a local capture row into a host witness");
        string clientRemoteCell = Cell(clientRemote, Other);
        check(!clientRemoteCell.EndsWith("/ 1", StringComparison.Ordinal)
              && clientRemoteCell.IndexOf(LowerBoundMark) < 0,
            "the client's remote row does not print an invented host-confirmed count: " + clientRemoteCell);
    }

    private static void NewExpeditionDoesNotCarryHostConfirmedCount(Action<bool, string> check)
    {
        SquadExchange ex = HostOpen();
        var firstRow = new CombatPlayer(Guest);
        firstRow.Impact.CreditSelfSupply(SupplyPackKind.Medical);
        check(ex.OnSnapshot(Guest, 1, Snap(Guest, 2, 2), 2f).Accepted
              && Impact(ex, new[] { firstRow }, Host, true, Guest).HostMedicalObservedLowerBound == 1,
            "the first expedition shows the host-confirmed count");

        ex.ResetForExpedition();
        check(ex.Generation == 2, "the new expedition advances the host run counter");
        var resetRow = new CombatPlayer(Guest); // the capture store is cleared with the new expedition
        ImpactCounters noCarry = Impact(ex, new[] { resetRow }, Host, true, Guest);
        check(noCarry.HostMedicalObservedLowerBound == 0 && noCarry.SelfMedicalUses == 0,
            "the previous expedition's host-confirmed count does not carry into the new expedition");
        resetRow.Impact.CreditSelfSupply(SupplyPackKind.Medical);
        ImpactCounters fresh = Impact(ex, new[] { resetRow }, Host, true, Guest);
        check(fresh.HostMedicalObservedLowerBound == 1 && Cell(fresh, Guest).EndsWith("/ 0 / 0 / 1", StringComparison.Ordinal),
            "a new host-confirmed pack in the new expedition starts at one: " + Cell(fresh, Guest));
    }
}
