using System;
using System.Collections.Generic;
using System.Linq;
using HawChow.GTFOCombatPanel;

// 1.19.97: the medical pack count is shown as the confirmed count, not as a lower bound.
//
// The two formatters that used to prefix a medical figure with `\u2265` now print the confirmed integer:
//   * `SupplyCellWithCoverage` prints the positive medical figure it already counted, and keeps `?` when
//     nothing was confirmed (a zero is only printed when the run's own coverage proves it);
//   * `SupplyCellWithHostObservation` prints the host's separately validated positive observation as the
//     integer it is, and still never adds it to the local/owner/receipt figures (witnesses can overlap, so
//     the stronger confirmed count is shown, never the sum).
//
// What must NOT change, and is asserted below:
//   * a covered zero is still a counted zero, and a missing proof is still `?` (never a fabricated zero);
//   * the ammo/tool fields of a row whose local split is missing stay `?`;
//   * repeated, duplicated and reordered receipts / host reports keep their existing dedup rules;
//   * the host-authority path and the client receipt path still never stack into one count;
//   * the archive still writes the same numeric keys and now renders the same integer cell as the board.
internal static class Release11997Scenarios
{
    private const ulong Host = 0x81, Guest = 0x82, Other = 0x83;
    private const char LowerBoundMark = '\u2265';

    private static SquadPeer[] Roster(ulong master) => new[] {
        new SquadPeer(Host,0,false,false,master==Host), new SquadPeer(Guest,1,true,false,false),
        new SquadPeer(Other,2,false,false,master==Other) };
    private static SquadExchange Open()
    {
        var ex=new SquadExchange(); ex.Configure(Guest,1,2,3,4); ex.SetRoster(Roster(Host),false);
        ex.OnHello(Host,1,1f,out _); ex.OnHello(Other,1,1f,out _); return ex;
    }
    private static SyncSnapshot Snap(ulong owner,uint total,uint ammo) => new SyncSnapshot { Owner=owner,SelfSupplyUses=total,SelfAmmoUses=ammo };
    private static SyncProtocol.SupplyKinds Kinds(ulong owner,uint total,uint ammo,uint med) => new SyncProtocol.SupplyKinds {
        Owner=owner,Total=total,Ammo=ammo,Tool=total-ammo-med,Medical=med };
    private static ImpactCounters Project(SquadExchange ex, CombatPlayer own, bool authority = false, ulong owner = Guest)
        => ex.Project(new[] { own }, Guest, authority).Single(r=>r.Lookup==owner).Impact;
    private static string Cell(ImpactCounters impact)
    {
        var input = new ImpactInput { Name = "Seat", Lookup = Guest, Counters = impact };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        return ImpactBoard.MetricFields(report.Entries[0], ImpactMetric.SupplyEfficiency, KillTier.Minor, false, true)[0];
    }
    private static string Archive(ImpactCounters impact)
    {
        var input = new ImpactInput { Name = "Seat", Lookup = Guest, Counters = impact };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        ImpactBoardLayout board = ImpactBoard.Build(report, true, true);
        return ResultsLog.Build(true, new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc), "1.19.97", board, report);
    }

    internal static void RunInto(Action<bool, string> check)
    {
        // ---- 1. the confirmed count is an integer, not a lower bound ----
        string confirmed = CombatStrings.SupplyCellWithCoverage("100%",13,11,0,2,true,false);
        check(confirmed.EndsWith("/ 11 / 0 / 2",StringComparison.Ordinal) && confirmed.IndexOf(LowerBoundMark) < 0,
            "an observed medical count prints as the confirmed integer, not as a lower bound: " + confirmed);
        check(CombatStrings.SupplyCellWithCoverage("100%",13,11,0,2,true,true).EndsWith("/ 11 / 0 / 2",StringComparison.Ordinal),
            "full coverage prints the same integer count");

        // ---- 2. a covered zero stays zero; a missing proof stays unknown ----
        check(CombatStrings.SupplyCellWithCoverage("100%",13,13,0,0,true,true).EndsWith("/ 13 / 0 / 0",StringComparison.Ordinal),
            "a covered zero is still a counted zero");
        check(CombatStrings.SupplyCellWithCoverage("100%",13,13,0,0,true,false).EndsWith("/ 13 / 0 / ?",StringComparison.Ordinal),
            "a missing medical proof is still unknown, never a fabricated zero");
        check(CombatStrings.SupplyCellWithCoverage("-",0,0,0,0,true,true).EndsWith("/ 0 / 0 / 0",StringComparison.Ordinal),
            "a fully covered empty supply row still prints its counted zeros");
        check(CombatStrings.SupplyCellWithCoverage("-",0,0,0,0,true,false) == "-",
            "an uncovered empty row invents nothing");
        check(CombatStrings.SupplyCellWithCoverage("100%",12,11,0,2,true,false).EndsWith("/ ? / ?",StringComparison.Ordinal),
            "a contradictory split still never prints a medical figure");

        // ---- 3. the host's separate observation prints as an integer and never adds to local figures ----
        string hostOnly = CombatStrings.SupplyCellWithHostObservation("100%",1,1,0,0,true,false,2);
        check(hostOnly.EndsWith("/ 1 / 0 / 2",StringComparison.Ordinal) && hostOnly.IndexOf(LowerBoundMark) < 0,
            "the host's confirmed medical count prints as an integer: " + hostOnly);
        string overlap = CombatStrings.SupplyCellWithHostObservation("100%",2,1,0,1,true,false,2);
        check(overlap.EndsWith("/ 1 / 0 / 2",StringComparison.Ordinal) && overlap.IndexOf(LowerBoundMark) < 0,
            "host observation and a local/receipt witness overlap: the stronger count is shown, never the sum: " + overlap);
        string strongerLocal = CombatStrings.SupplyCellWithHostObservation("100%",4,1,0,3,true,false,2);
        check(strongerLocal.EndsWith("/ 1 / 0 / 3",StringComparison.Ordinal) && strongerLocal.IndexOf(LowerBoundMark) < 0,
            "a stronger local confirmed count wins as an integer: " + strongerLocal);
        check(CombatStrings.SupplyCellWithHostObservation("100%",1,1,0,0,true,true,2).EndsWith("/ 1 / 0 / 0",StringComparison.Ordinal),
            "exact local coverage is still the answer, and its zero is not overridden by a witness");
        string noLocal = CombatStrings.SupplyCellWithHostObservation("-",0,0,0,0,false,false,2);
        check(noLocal.EndsWith("/ ? / ? / 2",StringComparison.Ordinal) && noLocal.IndexOf(LowerBoundMark) < 0,
            "with no local pack data the host count prints as an integer while ammo/tool stay unknown: " + noLocal);
        check(CombatStrings.SupplyCellWithHostObservation("100%",1,1,0,0,true,false,0).EndsWith("/ ?",StringComparison.Ordinal),
            "a host zero is still not proof");
        check(CombatStrings.SupplyCellWithHostObservation("-",0,0,0,0,false,false,0) == "-",
            "no observation still does not invent a zero");

        // ---- 4. the real projection path: host authority and client receipts never stack ----
        var ex = Open();
        var own = new CombatPlayer(Guest);
        own.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        var snap = Snap(Guest,3,1);
        var kinds = Kinds(Guest,3,1,2);
        check(ex.OnSnapshot(Host,1,snap,2f).Accepted && ex.OnSupplyKinds(Host,1,kinds,2f).Accepted,
            "the paired host observation is accepted");
        ImpactCounters projected = Project(ex, own);
        check(projected.HostMedicalObservedLowerBound == 2 && projected.SelfMedicalUses == 0
            && Cell(projected).EndsWith("/ 1 / 0 / 2",StringComparison.Ordinal) && Cell(projected).IndexOf(LowerBoundMark) < 0,
            "the client row shows the host's confirmed count as an integer: " + Cell(projected));
        check(ex.OnSupplyKinds(Host,1,kinds,2.1f).Accepted && Project(ex, own).HostMedicalObservedLowerBound == 2,
            "a repeated host report is idempotent");
        check(ex.OnMedicalReceipt(Host,ex.Generation,new MedicalReceipt { Giver=Host,Recipient=Guest,Count=1 },2.2f).Accepted,
            "the host's receipt is accepted on the client");
        projected = Project(ex, own);
        check(projected.SelfMedicalUses == 1 && projected.HostMedicalObservedLowerBound == 2
            && Cell(projected).EndsWith("/ 1 / 0 / 2",StringComparison.Ordinal),
            "the receipt and the host observation overlap and are not summed: " + Cell(projected));
        // B used one pack on itself and received one from A: B's confirmed total is 2, not 3 or 4.
        own.Impact.CreditSelfSupply(SupplyPackKind.Medical);
        projected = Project(ex, own);
        check(projected.SelfMedicalUses == 2 && projected.SelfSupplyUses == 3 && projected.HostMedicalObservedLowerBound == 2
            && Cell(projected).EndsWith("/ 1 / 0 / 2",StringComparison.Ordinal),
            "B's own use plus A's pack is 2, and the host witness does not add a third: " + Cell(projected));
        // A second giver's confirmed receipt raises the client's own count above the host witness.
        check(ex.OnMedicalReceipt(Other,ex.Generation,new MedicalReceipt { Giver=Other,Recipient=Guest,Count=1 },2.3f).Accepted,
            "a second giver's receipt is accepted");
        projected = Project(ex, own);
        check(projected.SelfMedicalUses == 3 && Cell(projected).EndsWith("/ 1 / 0 / 3",StringComparison.Ordinal)
            && Cell(projected).IndexOf(LowerBoundMark) < 0,
            "the stronger confirmed local count prints as an integer: " + Cell(projected));
        // Replay and reorder of the same receipts add nothing.
        check(!ex.OnMedicalReceipt(Host,ex.Generation,new MedicalReceipt { Giver=Host,Recipient=Guest,Count=1 },2.4f).Accepted
            && !ex.OnMedicalReceipt(Other,ex.Generation,new MedicalReceipt { Giver=Other,Recipient=Guest,Count=1 },2.5f).Accepted
            && Project(ex, own).SelfMedicalUses == 3,
            "replayed and out-of-order receipts keep their cumulative maximum");
        // A's own row (the giver) stays at zero: giving a pack to B is not a pack A consumed.
        var giverRow = new CombatPlayer(Host);
        giverRow.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        check(giverRow.Impact.SelfMedicalUses == 0 && Cell(giverRow.Impact).EndsWith("/ ?",StringComparison.Ordinal),
            "the giver's own row stays at zero packs and keeps its unproven medical zero unknown: " + Cell(giverRow.Impact));
        giverRow.Impact.SetMedicalCoverage(true);
        check(giverRow.Impact.SelfMedicalUses == 0 && Cell(giverRow.Impact).EndsWith("/ 0",StringComparison.Ordinal),
            "and a covered giver row prints its confirmed zero: " + Cell(giverRow.Impact));

        // ---- 5. the host-authority path shows its own confirmed count and takes no receipt ----
        var authority = Open();
        var hostOwn = new CombatPlayer(Guest);
        hostOwn.Impact.CreditSelfSupply(SupplyPackKind.Medical);
        hostOwn.Impact.CreditSelfSupply(SupplyPackKind.Medical);
        authority.OnSnapshot(Host,1,snap,3f);
        authority.OnSupplyKinds(Host,1,kinds,3f);
        ImpactCounters localAuthority = Project(authority, hostOwn, true);
        check(localAuthority.HostMedicalObservedLowerBound == 0 && localAuthority.SelfMedicalUses == 2
            && Cell(localAuthority).EndsWith("/ 2",StringComparison.Ordinal) && Cell(localAuthority).IndexOf(LowerBoundMark) < 0,
            "on the host, its own confirmed count is printed as an integer with no host witness and no receipt: " + Cell(localAuthority));

        // ---- 6. the archive writes the same integer cell and keeps the numeric keys ----
        var archivedCounters = new ImpactCounters();
        archivedCounters.CreditSelfSupply(SupplyPackKind.Ammo);
        archivedCounters.HostMedicalObservedLowerBound = 2;
        using var doc = System.Text.Json.JsonDocument.Parse(Archive(archivedCounters));
        var player = doc.RootElement.GetProperty("players")[0];
        var counters = player.GetProperty("counters");
        check(counters.GetProperty("hostMedicalObservedLowerBound").GetInt64() == 2
            && counters.GetProperty("selfMedicalUses").GetInt64() == 0,
            "the archive keeps its existing numeric keys and values");
        string archivedCell = player.GetProperty(CombatStrings.SupplyRowLabel).GetString();
        check(archivedCell.EndsWith("/ 2",StringComparison.Ordinal) && archivedCell.IndexOf(LowerBoundMark) < 0,
            "the archived cell matches the board's confirmed integer: " + archivedCell);

        // ---- 7. the settlement row keeps the same confirmed count and integer cell ----
        var settlement = new SettlementRows();
        var observed = own.Clone();
        observed.Impact.HostMedicalObservedLowerBound = 2;
        List<CombatPlayer> rows = settlement.Update(new[] { observed }, 1);
        check(rows[0].Impact.HostMedicalObservedLowerBound == 2
            && Cell(rows[0].Impact).EndsWith("/ 1 / 0 / 2",StringComparison.Ordinal),
            "the settlement page draws the same confirmed integer: " + Cell(rows[0].Impact));
    }
}
