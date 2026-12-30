using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HawChow.GTFOCombatPanel;

// Medical-zero: a complete, current and self-consistent recorded pack split (positive total, the three
// kinds summing to it, the recorded Self* snapshot equal to the displayed View*) shows a recorded
// medical 0 as 0 - without upgrading the kind3 split into whole-run medical coverage: SupplyKnownMask,
// SelfMedicalComplete, SelfMedicalKnown, the wire blocks and the archive proof fields keep their
// released meanings. An explicit withdrawal (a known bit that was true and was cleared), a stale
// high-water, a conflict, an unsplit total-only row and an all-zero row without proof stay `?`.
internal static partial class Program
{
    private const string MzSep = " / ";

    private static void RunMedicalZeroScenarios()
    {
        MzRecordedZeroShowsZero();
        MzOneOneZero();
        MzPositiveStaysPositive();
        MzOldVersionAndUnpairedStayUnknown();
        MzConflictAndStaleStayUnknown();
        MzWithdrawalStaysUnknown();
        MzTaintStaysUnknown();
        MzAmmoToolCombination();
        MzBoundaries();
    }

    private static string MzCell(ImpactCounters counters)
    {
        var input = new ImpactInput { Name = "Seat", Lookup = 1, Counters = counters };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        return ImpactBoard.MetricFields(report.Entries[0], ImpactMetric.SupplyEfficiency, KillTier.Minor, false, true)[0];
    }

    private static int MzSupplyRow(ImpactBoardLayout board)
    {
        for (int row = 0; row < board.Rows; row++)
            if (board.Metrics != null && board.Metrics[row] == ImpactMetric.SupplyEfficiency) return row;
        throw new InvalidOperationException("FAIL: supply row missing from board");
    }

    private static string MzBoardCell(ImpactCounters counters, out ImpactBoardLayout board, out ImpactReport report)
    {
        var input = new ImpactInput { Name = "Seat", Lookup = 1, Counters = counters };
        report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        board = ImpactBoard.Build(report, true, true);
        return board.Joined(MzSupplyRow(board), 1);
    }

    private static void MzRecordedZeroShowsZero()
    {
        // The recorded machine shape: remote seat 10/0/0, 71.7% efficiency, kind3 split intact,
        // known mask 3 (ammo/tool only), no medical coverage, no host observation.
        RelayRun run = RelaySetup(10, 0, 0, true, 0, 0L, false, 0, 0, 0, false);
        for (int i = 0; i < 10; i++) run.B.Row(RelayB).Impact.RecordSupply(717, 1000);
        RelayPump(run, 1f);
        CombatPlayer row = RelayRow(run.C, RelayB);
        Check(row != null, "medical-zero: remote row reaches the client");
        ImpactCounters c = row.Impact;
        Check(c.SelfSupplyUses == 10 && c.SelfAmmoUses == 10 && c.SelfToolUses == 0 && c.SelfMedicalUses == 0
              && c.SelfSupplyKindsKnown && !c.SelfMedicalComplete && !c.SelfMedicalKnown
              && c.HostMedicalObservedLowerBound == 0,
            "medical-zero: recorded row facts match the machine (10/0/0, kindsKnown, no coverage)");
        Check(c.HasSupplyView && c.SupplyKnownMask == 3 && c.ViewAmmoUses == 10 && c.ViewToolUses == 0
              && c.ViewMedicalUses == 0,
            "medical-zero: view and actual known mask stay 10/0/0 mask=3 (got mask=" + c.SupplyKnownMask + ")");
        string cell = MzCell(c);
        Check(cell == "71.7%" + MzSep + "10" + MzSep + "0" + MzSep + "0",
            "medical-zero: recorded 10/0/0 shows the medical zero: " + cell);
        Check(c.SupplyKnownMask == 3 && !c.SelfMedicalComplete && !c.SelfMedicalKnown,
            "medical-zero: display does not upgrade SupplyKnownMask bit4 or coverage flags");
        Check(c.SupplyUses == 10 && Math.Abs(c.SupplyEfficiency - 0.717) < 1e-6,
            "medical-zero: efficiency and counts are unchanged (float wire sum)");

        // Board, settlement and archive agree; proof fields keep their released values.
        string boardCell = MzBoardCell(c, out ImpactBoardLayout board, out ImpactReport report);
        Check(boardCell == "71.7%" + MzSep + "10" + MzSep + "0" + MzSep + "0",
            "medical-zero: real board cell: " + boardCell);
        var settlement = new SettlementRows();
        ImpactCounters settled = settlement.Update(new[] { row }, 1).Single(r => r.Lookup == RelayB).Impact;
        Check(MzCell(settled) == "71.7%" + MzSep + "10" + MzSep + "0" + MzSep + "0"
              && settled.SupplyKnownMask == 3 && !settled.SelfMedicalComplete,
            "medical-zero: settlement row keeps the displayed zero and mask 3: " + MzCell(settled));
        string json = ResultsLog.Build(true, new DateTime(2026, 12, 30, 1, 12, 37, DateTimeKind.Utc), "1.19.101", board, report);
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            JsonElement player = doc.RootElement.GetProperty("players")[0];
            string archived = player.GetProperty(CombatStrings.SupplyRowLabel).GetString();
            Check(archived == boardCell, "medical-zero: archived cell equals the board cell: " + archived);
            JsonElement counters = player.GetProperty("counters");
            JsonElement view = counters.GetProperty("supplyView");
            Check(view.GetProperty("knownMask").GetInt32() == 3
                  && !view.GetProperty("medicalKnown").GetBoolean()
                  && view.GetProperty("medical").GetInt64() == 0
                  && view.GetProperty("ammo").GetInt64() == 10,
                "medical-zero: archive supplyView proof keeps knownMask=3 and medicalKnown=false");
            Check(counters.GetProperty("selfSupplyKindsKnown").GetBoolean()
                  && !counters.GetProperty("selfMedicalComplete").GetBoolean()
                  && !counters.GetProperty("selfMedicalKnown").GetBoolean()
                  && counters.GetProperty("selfSupplyUses").GetInt64() == 10
                  && counters.GetProperty("selfMedicalUses").GetInt64() == 0,
                "medical-zero: archive counters keep released proof meanings");
        }

        // Reconnect / repeated delivery / repeated settlement are idempotent.
        RelayPump(run, 5f);
        RelayPump(run, 9f);
        CombatPlayer again = RelayRow(run.C, RelayB);
        Check(again != null && MzCell(again.Impact) == "71.7%" + MzSep + "10" + MzSep + "0" + MzSep + "0"
              && again.Impact.SupplyKnownMask == 3 && again.Impact.ViewAmmoUses == 10,
            "medical-zero: repeated relay/projection stays 71.7% / 10 / 0 / 0");
        ImpactCounters settledAgain = settlement.Update(new[] { again }, 1).Single(r => r.Lookup == RelayB).Impact;
        Check(MzCell(settledAgain) == "71.7%" + MzSep + "10" + MzSep + "0" + MzSep + "0"
              && settledAgain.SupplyKnownMask == 3 && settledAgain.ViewAmmoUses == 10,
            "medical-zero: repeated settlement stays 71.7% / 10 / 0 / 0");
    }

    private static void MzOneOneZero()
    {
        RelayRun run = RelaySetup(1, 1, 0, true, 0, 0L, false, 0, 0, 0, false);
        for (int i = 0; i < 2; i++) run.B.Row(RelayB).Impact.RecordSupply(100, 100);
        RelayPump(run, 1f);
        CombatPlayer row = RelayRow(run.C, RelayB);
        Check(row != null && row.Impact.SelfSupplyUses == 2 && row.Impact.SelfSupplyKindsKnown
              && row.Impact.SupplyKnownMask == 3 && row.Impact.ViewAmmoUses == 1 && row.Impact.ViewToolUses == 1
              && row.Impact.ViewMedicalUses == 0,
            "medical-zero 1/1/0: recorded split and view facts");
        string cell = MzCell(row.Impact);
        Check(cell == "100.0%" + MzSep + "1" + MzSep + "1" + MzSep + "0",
            "medical-zero 1/1/0: displays 100.0% / 1 / 1 / 0: " + cell);
        Check(row.Impact.SupplyKnownMask == 3 && !row.Impact.SelfMedicalComplete,
            "medical-zero 1/1/0: actual mask stays 3");
    }

    private static void MzPositiveStaysPositive()
    {
        RelayRun run = RelaySetup(1, 1, 2, true, 0, 0L, false, 0, 0, 0, false);
        RelayPump(run, 1f);
        CombatPlayer row = RelayRow(run.C, RelayB);
        Check(row != null && row.Impact.ViewMedicalUses == 2 && row.Impact.SupplyKnownMask == 3,
            "medical-zero positive: trusted positive medical 2 with mask 3");
        Check(MzCell(row.Impact) == "—" + MzSep + "1" + MzSep + "1" + MzSep + "2",
            "medical-zero positive: positive medical stays printed: " + MzCell(row.Impact));

        // Host-confirmed zero keeps printing 0 through the existing coverage bit.
        RelayRun covered = RelaySetup(1, 1, 0, true, 0, 0L, true, 0, 0, 0, false);
        RelayPump(covered, 1f);
        CombatPlayer c = RelayRow(covered.C, RelayB);
        Check(c != null && (c.Impact.SupplyKnownMask & 4) != 0 && c.Impact.ViewMedicalUses == 0
              && MzCell(c.Impact) == "—" + MzSep + "1" + MzSep + "1" + MzSep + "0",
            "medical-zero positive: host-confirmed zero unchanged: " + (c == null ? "(missing)" : MzCell(c.Impact)));
    }

    private static void MzOldVersionAndUnpairedStayUnknown()
    {
        // Old protocol: only the v8 pair (total 10 / ammo 10) and no kind3 split.
        RelayRun old = RelaySetup(10, 0, 0, false, 0, 0L, false, 0, 0, 0, false);
        for (int i = 0; i < 10; i++) old.B.Row(RelayB).Impact.RecordSupply(717, 1000);
        RelayPump(old, 1f);
        CombatPlayer row = RelayRow(old.C, RelayB);
        Check(row != null && row.Impact.SelfSupplyUses == 10 && row.Impact.SelfAmmoUses == 10
              && !row.Impact.SelfSupplyKindsKnown && row.Impact.HasSupplyView,
            "medical-zero old: total-only pair with no recorded split");
        string cell = MzCell(row.Impact);
        Check(cell == "71.7%" + MzSep + "10" + MzSep + "?" + MzSep + "?",
            "medical-zero old: total-only row keeps kinds unknown: " + cell);

        // Unpaired: the total/ammo pair and the split do not describe the same counts, so the split is
        // refused and nothing is inferred by subtraction.
        RelayRun unpaired = RelaySetup(10, 0, 0, false, 0, 0L, false, 0, 0, 0, false);
        unpaired.B.Row(RelayB).Impact.SelfAmmoUses = 1;
        RelayPump(unpaired, 1f);
        CombatPlayer u = RelayRow(unpaired.C, RelayB);
        Check(u != null && u.Impact.SelfSupplyUses == 10 && !u.Impact.SelfSupplyKindsKnown,
            "medical-zero unpaired: mismatched split stays refused");
        string ucell = MzCell(u.Impact);
        Check(ucell.EndsWith(MzSep + "1" + MzSep + "?" + MzSep + "?", StringComparison.Ordinal),
            "medical-zero unpaired: no subtraction into zeros: " + ucell);
    }

    private static void MzConflictAndStaleStayUnknown()
    {
        // Conflict: the recorded split says medical 1, the displayed view says medical 0. The two do
        // not match, so the displayed zero stays unknown.
        var conflict = new ImpactCounters();
        conflict.CreditSelfSupply(SupplyPackKind.Ammo);
        conflict.CreditSelfSupply(SupplyPackKind.Ammo);
        conflict.CreditSelfSupply(SupplyPackKind.Tool);
        conflict.CreditSelfSupply(SupplyPackKind.Medical);
        conflict.SetSupplyView(3, 2, 1, 0);
        Check(conflict.SelfSupplyUses == 4 && conflict.SelfSupplyKindsKnown && conflict.SupplyKnownMask == 3,
            "medical-zero conflict: setup recorded 2/1/1 with view 2/1/0");
        Check(MzCell(conflict) == "—" + MzSep + "2" + MzSep + "1" + MzSep + "?",
            "medical-zero conflict: mismatched view keeps medical unknown: " + MzCell(conflict));

        // Stale high-water kept by settlement above a lower complete count: the view no longer matches
        // the recorded split, so the kept zero cannot become known.
        var previous = new CombatPlayer(91);
        previous.Impact.SetSupplyView(3, 5, 0, 0);
        var rows = new SettlementRows();
        rows.Update(new[] { previous }, 5);
        var live = new CombatPlayer(91);
        live.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        live.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        live.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        live.Impact.SetSupplyView(3, 3, 0, 0);
        ImpactCounters retained = rows.Update(new[] { live }, 5).Single(r => r.Lookup == 91).Impact;
        Check(retained.HasSupplyView && retained.ViewAmmoUses == 5 && (retained.SupplyKnownMask & 1) == 0,
            "medical-zero stale: retained high-water clears the ammo known bit");
        Check(MzCell(retained) == "—" + MzSep + "5" + MzSep + "0" + MzSep + "?",
            "medical-zero stale: kept high-water does not print a derived medical zero: " + MzCell(retained));
    }

    private static void MzWithdrawalStaysUnknown()
    {
        // 7.withdrawn-medical-zero: host zero proof first confirms medical 0 (mask 7), then the proof
        // is withdrawn by the next host summary (mask 3). The complete recorded split stays 1/1/0, but
        // the explicitly withdrawn confirmation keeps the cell at `?`.
        RelayRun run = RelaySetup(1, 1, 0, true, 0, 0L, true, 0, 0, 0, false);
        RelayPump(run, 1f);
        CombatPlayer first = RelayRow(run.C, RelayB);
        Check(first != null && first.Impact.SupplyKnownMask == 7 && first.Impact.ViewMedicalUses == 0
              && MzCell(first.Impact) == "—" + MzSep + "1" + MzSep + "1" + MzSep + "0",
            "medical-zero withdrawal: confirmed zero first shows 0");
        run.A.HostNone.Remove(RelayB);
        run.AToCKind7ForB = 0;
        RelayHostSend(run, 2.2f);
        CombatPlayer second = RelayRow(run.C, RelayB);
        Check(second != null && second.Impact.SupplyKnownMask == 3 && second.Impact.ViewMedicalUses == 0
              && second.Impact.SelfSupplyKindsKnown && second.Impact.SelfSupplyUses == 2,
            "medical-zero withdrawal: known mask drops to 3 while the recorded split stays complete");
        Check(MzCell(second.Impact) == "—" + MzSep + "1" + MzSep + "1" + MzSep + "?",
            "medical-zero withdrawal: explicitly withdrawn medical zero returns to ?: " + MzCell(second.Impact));
        RelayPump(run, 5f);
        CombatPlayer third = RelayRow(run.C, RelayB);
        Check(third != null && third.Impact.SupplyKnownMask == 3
              && MzCell(third.Impact) == "—" + MzSep + "1" + MzSep + "1" + MzSep + "?",
            "medical-zero withdrawal: repeated relay does not resurrect the withdrawn zero: " + MzCell(third.Impact));
    }

    private static void MzTaintStaysUnknown()
    {
        // A confirmed medical zero whose evidence is invalidated by a host/role change (taint) stays
        // `?` even when the row itself still carries a complete, matching recorded split.
        RelayRun run = RelaySetup(1, 1, 0, true, 0, 0L, true, 0, 0, 0, false);
        RelayPump(run, 1f);
        CombatPlayer first = RelayRow(run.C, RelayB);
        Check(first != null && first.Impact.SupplyKnownMask == 7
              && MzCell(first.Impact) == "—" + MzSep + "1" + MzSep + "1" + MzSep + "0",
            "medical-zero taint: confirmed zero starts visible");
        run.C.SetRow(RelayB, 1, 1, 0, true, false);
        ulong[] owners = { RelayA, RelayB, RelayC };
        run.C.SetRoster(owners, RelayC);
        CombatPlayer after = RelayRow(run.C, RelayB);
        Check(after != null && after.Impact.SelfSupplyKindsKnown && after.Impact.SelfSupplyUses == 2
              && after.Impact.ViewAmmoUses == 1 && after.Impact.ViewToolUses == 1 && after.Impact.ViewMedicalUses == 0
              && (after.Impact.SupplyKnownMask & 4) == 0,
            "medical-zero taint: tainted projection keeps the complete split and clears the medical bit");
        Check(MzCell(after.Impact) == "—" + MzSep + "1" + MzSep + "1" + MzSep + "?",
            "medical-zero taint: invalidated confirmation stays unknown: " + MzCell(after.Impact));
    }

    private static void MzAmmoToolCombination()
    {
        // Scope contrast: this fix adds the medical-zero display projection only. The symmetric
        // combination - medical known, ammo/tool bits missing, recorded split 0/0/2 matching the
        // view - must keep ammo and tool at `?`, and the actual mask keeps only the medical bit.
        var counters = new ImpactCounters();
        counters.CreditSelfSupply(SupplyPackKind.Medical);
        counters.CreditSelfSupply(SupplyPackKind.Medical);
        counters.SetSupplyView(4, 0, 0, 2);
        Check(counters.SelfSupplyUses == 2 && counters.SelfSupplyKindsKnown && counters.SupplyKnownMask == 4,
            "medical-zero combo: recorded 0/0/2 with mask 4");
        Check(MzCell(counters) == "—" + MzSep + "?" + MzSep + "?" + MzSep + "2",
            "medical-zero combo: missing ammo/tool bits stay unknown: " + MzCell(counters));
        Check(counters.SupplyKnownMask == 4 && !counters.SelfMedicalComplete,
            "medical-zero combo: actual known mask stays 4");
        string boardCell = MzBoardCell(counters, out ImpactBoardLayout board, out ImpactReport report);
        var settlement = new SettlementRows();
        var comboPlayer = new CombatPlayer(92);
        comboPlayer.Impact.CopyFrom(counters);
        ImpactCounters settled = settlement.Update(new[] { comboPlayer }, 6)
            .Single(r => r.Lookup == 92).Impact;
        string json = ResultsLog.Build(true, new DateTime(2026, 12, 30, 1, 12, 37, DateTimeKind.Utc), "1.19.101", board, report);
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            string archived = doc.RootElement.GetProperty("players")[0].GetProperty(CombatStrings.SupplyRowLabel).GetString();
            Check(boardCell == "—" + MzSep + "?" + MzSep + "?" + MzSep + "2" && archived == boardCell
                  && MzCell(settled) == boardCell,
                "medical-zero combo: board, settlement and archive agree: " + boardCell + " / " + archived);
        }
    }

    private static void MzBoundaries()
    {
        // All-zero split without proof: no positive total, so no derived zero.
        var zero = new ImpactCounters();
        zero.SetSupplyView(0, 0, 0, 0);
        zero.SelfSupplyUses = 0; zero.SelfSupplyKindsKnown = true;
        Check(MzCell(zero) == "—" + MzSep + "?" + MzSep + "?" + MzSep + "?",
            "medical-zero boundary: all-zero without proof stays unknown: " + MzCell(zero));

        // Unsplits/kind-unknown with matching view values: nothing is derived.
        var unsplit = new ImpactCounters();
        unsplit.SelfSupplyUses = 3; unsplit.SelfAmmoUses = 3;
        unsplit.SetSupplyView(0, 3, 0, 0);
        Check(MzCell(unsplit) == "—" + MzSep + "3" + MzSep + "?" + MzSep + "?",
            "medical-zero boundary: unsplit recorded pair derives nothing: " + MzCell(unsplit));

        // Overflow-safe sum check: a split that overflows must not be treated as consistent.
        var overflow = new ImpactCounters();
        overflow.SelfSupplyUses = long.MaxValue; overflow.SelfAmmoUses = long.MaxValue;
        overflow.SelfToolUses = 1; overflow.SelfMedicalUses = 0; overflow.SelfSupplyKindsKnown = true;
        overflow.SetSupplyView(0, long.MaxValue, 1, 0);
        string over = MzCell(overflow);
        Check(over == "—" + MzSep + long.MaxValue + MzSep + "1" + MzSep + "?",
            "medical-zero boundary: overflowed split keeps the medical zero unknown: " + over);

        // View/snapshot disagreement on a zero kind: blocked.
        var mismatch = new ImpactCounters();
        mismatch.CreditSelfSupply(SupplyPackKind.Ammo);
        mismatch.CreditSelfSupply(SupplyPackKind.Ammo);
        mismatch.CreditSelfSupply(SupplyPackKind.Ammo);
        mismatch.SetSupplyView(3, 3, 1, 0);
        Check(MzCell(mismatch) == "—" + MzSep + "3" + MzSep + "1" + MzSep + "?",
            "medical-zero boundary: view/snapshot mismatch keeps medical unknown: " + MzCell(mismatch));
    }
}
