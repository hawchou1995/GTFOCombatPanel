using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using HawChow.GTFOCombatPanel;

// Supply view 2.0: multi-person pack counts confirmed independently for ammo / tool / medical.
// A bit set in `SupplyKnownMask` means the whole run has evidence, so a zero prints as `0`;
// an unknown bit still prints a trusted positive as an integer (no >=) and only a zero is `?`.
// Every case is driven through the real board / settlement / archive chain.
internal static partial class Program
{
    private const byte SupplyAmmo = 1, SupplyTool = 2, SupplyMedical = 4;

    private static void RunSupplyView20Scenarios()
    {
        SupplyView20KnownMasks();
        SupplyView20GargantuaRows();
        SupplyView20EfficiencyAndScoreUnchanged();
        SupplyView20ResetCopyClone();
        SupplyView20SettlementRetainsAndWithdraws();
        SupplyView20SettlementBoundaries();
        SupplyView20SettlementRunSwitch();
        SupplyView20ArchiveMatchesBoard();
        SupplyView20LegacyContract();
    }

    private static ImpactCounters SupplyView20Counter(double effective, double intended, byte known, long ammo, long tool, long medical)
    {
        var counters = new ImpactCounters();
        if (intended > 0) counters.RecordSupply(effective, intended);
        counters.SetSupplyView(known, ammo, tool, medical);
        return counters;
    }

    private static string SupplyView20Cell(ImpactCounters counters)
    {
        var input = new ImpactInput { Name = "Seat", Lookup = 1, Counters = counters };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        return ImpactBoard.MetricFields(report.Entries[0], ImpactMetric.SupplyEfficiency, KillTier.Minor, false, true)[0];
    }

    private static string SupplyView20Expected(byte known, long ammo, long tool, long medical)
    {
        string Kind(byte flag, long value)
        {
            long count = value > 0 ? value : 0;
            return (flag != 0 || count > 0) ? count.ToString(CultureInfo.InvariantCulture) : "?";
        }
        return string.Join(" / ", "—", Kind((byte)(known & SupplyAmmo), ammo),
            Kind((byte)(known & SupplyTool), tool), Kind((byte)(known & SupplyMedical), medical));
    }

    // Every one of the eight known masks, on all-zero and mixed positive rows.
    private static void SupplyView20KnownMasks()
    {
        for (int mask = 0; mask < 8; mask++)
        {
            byte known = (byte)mask;
            string zero = SupplyView20Cell(SupplyView20Counter(0, 0, known, 0, 0, 0));
            Check(zero == SupplyView20Expected(known, 0, 0, 0), "mask " + mask + " zero row: " + zero);

            string mixed = SupplyView20Cell(SupplyView20Counter(0, 0, known, 3, 0, 2));
            Check(mixed == SupplyView20Expected(known, 3, 0, 2) && mixed.IndexOf('\u2265') >= 0 == false,
                "mask " + mask + " mixed row: " + mixed);

            string allPositive = SupplyView20Cell(SupplyView20Counter(0, 0, known, 1, 2, 3));
            Check(allPositive == SupplyView20Expected(known, 1, 2, 3) && allPositive.IndexOf('\u2265') >= 0 == false,
                "mask " + mask + " positive row: " + allPositive);
        }
        Check(SupplyView20Cell(SupplyView20Counter(0, 0, 7, 0, 0, 0)) == "— / 0 / 0 / 0",
            "all-zero supply view with full evidence still displays all four fields");
        Check(SupplyView20Cell(SupplyView20Counter(0, 0, 0, 0, 0, 0)) == "— / ? / ? / ?",
            "all-zero supply view without evidence prints ? for every kind");
        Check(SupplyView20Cell(SupplyView20Counter(0, 0, 0, 4, 0, 0)) == "— / 4 / ? / ?",
            "unknown ammo bit still prints a trusted positive integer");
        Check(SupplyView20Cell(SupplyView20Counter(0, 0, 5, 0, 0, 2)) == "— / 0 / ? / 2",
            "known ammo zero and positive unknown medical coexist");
    }

    // The four recorded Gargantua rows and the new remote medical evidence.
    private static void SupplyView20GargantuaRows()
    {
        var counters = new[]
        {
            SupplyView20Counter(100, 100, 3, 5, 0, 0),
            SupplyView20Counter(868, 1000, 3, 2, 0, 0),
            SupplyView20Counter(998, 1000, 3, 1, 0, 0),
            SupplyView20Counter(100, 100, 3, 1, 1, 0),
        };
        string[] expected = { "100.0% / 5 / 0 / ?", "86.8% / 2 / 0 / ?", "99.8% / 1 / 0 / ?", "100.0% / 1 / 1 / ?" };
        ImpactInput[] inputs = counters.Select((c, i) => new ImpactInput { Name = "G" + i, Lookup = (ulong)(i + 1), Counters = c }).ToArray();
        ImpactReport report = ImpactScoring.Evaluate(inputs, ImpactScoring.DefaultWeights, 1.0, 1.0);
        ImpactBoardLayout board = ImpactBoard.Build(report, true, true);
        int row = SupplyView20SupplyRow(board);
        for (int i = 0; i < counters.Length; i++)
        {
            ImpactEntry entry = report.Entries.Single(e => e.Name == "G" + i);
            int column = SupplyView20Column(report, entry);
            Check(board.Joined(row, column) == expected[i],
                "Gargantua row " + i + " real table cell: " + board.Joined(row, column));
        }

        // New remote communication proves medical for rows 0 and 2 only.
        counters[0].SetSupplyView(7, 5, 0, 0);
        counters[2].SetSupplyView(7, 1, 0, 0);
        report = ImpactScoring.Evaluate(inputs, ImpactScoring.DefaultWeights, 1.0, 1.0);
        board = ImpactBoard.Build(report, true, true);
        row = SupplyView20SupplyRow(board);
        string[] covered = { "100.0% / 5 / 0 / 0", "86.8% / 2 / 0 / ?", "99.8% / 1 / 0 / 0", "100.0% / 1 / 1 / ?" };
        for (int i = 0; i < counters.Length; i++)
        {
            ImpactEntry entry = report.Entries.Single(e => e.Name == "G" + i);
            int column = SupplyView20Column(report, entry);
            Check(board.Joined(row, column) == covered[i],
                "Gargantua row " + i + " after remote medical evidence: " + board.Joined(row, column));
        }
        Check(SupplyView20Cell(SupplyView20Counter(0, 0, 7, 1, 0, 0)) == "— / 1 / 0 / 0",
            "a row without an efficiency sample shows a dash while kind zeros stay visible");
        Check(SupplyView20Cell(SupplyView20Counter(0, 0, 3, 5, 0, 0)) == "— / 5 / 0 / ?",
            "a row without an efficiency sample keeps an uncovered medical zero unknown");
    }

    private static int SupplyView20SupplyRow(ImpactBoardLayout board)
    {
        for (int row = 0; row < board.Rows; row++)
            if (board.Metrics != null && board.Metrics[row] == ImpactMetric.SupplyEfficiency) return row;
        throw new InvalidOperationException("FAIL: supply row missing from board");
    }

    private static int SupplyView20Column(ImpactReport report, ImpactEntry entry)
    {
        for (int i = 0; i < report.Entries.Count; i++)
            if (ReferenceEquals(report.Entries[i].Input, entry.Input)) return i + 1;
        throw new InvalidOperationException("FAIL: entry column missing");
    }

    // View fields are display-only: they never change the raw counts, efficiency or score.
    private static void SupplyView20EfficiencyAndScoreUnchanged()
    {
        var plain = new ImpactCounters();
        plain.RecordSupply(868, 1000);
        plain.CreditSelfSupply(SupplyPackKind.Ammo);
        plain.CreditSelfSupply(SupplyPackKind.Tool);
        var viewed = new ImpactCounters();
        viewed.CopyFrom(plain);
        viewed.SetSupplyView(7, 9, 4, 2);
        Check(viewed.SupplyUses == plain.SupplyUses && viewed.SupplyEfficiencySum == plain.SupplyEfficiencySum
              && viewed.SelfSupplyUses == plain.SelfSupplyUses && viewed.SelfAmmoUses == plain.SelfAmmoUses
              && viewed.SelfToolUses == plain.SelfToolUses && viewed.SelfMedicalUses == plain.SelfMedicalUses
              && viewed.SelfSupplyKindsKnown == plain.SelfSupplyKindsKnown && viewed.SelfMedicalKnown == plain.SelfMedicalKnown
              && viewed.SelfMedicalComplete == plain.SelfMedicalComplete
              && viewed.HostMedicalObservedLowerBound == plain.HostMedicalObservedLowerBound,
            "SetSupplyView leaves every existing raw counter untouched");

        var other = new ImpactCounters();
        other.RecordSupply(100, 100);
        other.CreditSelfSupply(SupplyPackKind.Ammo);
        var otherViewed = new ImpactCounters();
        otherViewed.CopyFrom(other);
        otherViewed.SetSupplyView(3, 2, 0, 0);
        ImpactReport a = ImpactScoring.Evaluate(new[]
        {
            new ImpactInput { Name = "A", Counters = plain }, new ImpactInput { Name = "B", Counters = other }
        }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        ImpactReport b = ImpactScoring.Evaluate(new[]
        {
            new ImpactInput { Name = "A", Counters = viewed }, new ImpactInput { Name = "B", Counters = otherViewed }
        }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        Check(a.Entries.Count == b.Entries.Count, "both reports have the same rows");
        for (int i = 0; i < a.Entries.Count; i++)
        {
            Check(a.Entries[i].Score == b.Entries[i].Score && a.Entries[i].Rank == b.Entries[i].Rank
                  && a.Entries[i].Rating == b.Entries[i].Rating
                  && a.Entries[i].Raw[(int)ImpactMetric.SupplyEfficiency] == b.Entries[i].Raw[(int)ImpactMetric.SupplyEfficiency],
                "supply view does not move score, rank, title or efficiency for " + a.Entries[i].Name);
        }
        Check(SupplyView20Cell(viewed) == "86.8% / 9 / 4 / 2",
            "the cell prints exactly the projected values, never sums them with the raw counters: " + SupplyView20Cell(viewed));
        viewed.SetSupplyView(7, 9, 4, 2);
        Check(SupplyView20Cell(viewed) == "86.8% / 9 / 4 / 2",
            "repeating SetSupplyView is idempotent, not additive");
    }

    private static void SupplyView20ResetCopyClone()
    {
        var counters = new ImpactCounters();
        counters.RecordSupply(100, 100);
        counters.CreditSelfSupply(SupplyPackKind.Ammo);
        counters.SetSupplyView(7, 5, 2, 1);
        var copy = new ImpactCounters();
        copy.CopyFrom(counters);
        Check(copy.HasSupplyView && copy.SupplyKnownMask == 7 && copy.ViewAmmoUses == 5
              && copy.ViewToolUses == 2 && copy.ViewMedicalUses == 1,
            "CopyFrom carries the supply view");
        counters.ClearSupplyView();
        Check(!counters.HasSupplyView && counters.SupplyKnownMask == 0
              && counters.ViewAmmoUses == 0 && counters.ViewToolUses == 0 && counters.ViewMedicalUses == 0,
            "ClearSupplyView removes only the supply view");
        Check(counters.SupplyUses == 1 && counters.SelfSupplyUses == 1 && counters.SelfAmmoUses == 1,
            "ClearSupplyView keeps the raw counters");
        Check(SupplyView20Cell(counters) == "100.0% / 1 / 0 / ?",
            "after ClearSupplyView the original 1.19.99 cell returns: " + SupplyView20Cell(counters));

        var original = new CombatPlayer(41);
        original.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        original.Impact.SetSupplyView(3, 5, 0, 0);
        CombatPlayer clone = original.Clone();
        Check(clone.Impact.HasSupplyView && clone.Impact.SupplyKnownMask == 3
              && clone.Impact.ViewAmmoUses == 5 && clone.Impact.ViewToolUses == 0,
            "CombatPlayer.Clone carries the supply view");
        clone.Impact.SetSupplyView(0, 0, 0, 0);
        Check(original.Impact.HasSupplyView && original.Impact.SupplyKnownMask == 3
              && original.Impact.ViewAmmoUses == 5,
            "editing the clone's supply view never changes the source row");

        counters.SetSupplyView(7, 5, 2, 1);
        counters.Reset();
        Check(!counters.HasSupplyView && counters.SupplyKnownMask == 0
              && counters.ViewAmmoUses == 0 && counters.ViewToolUses == 0 && counters.ViewMedicalUses == 0,
            "Reset clears the supply view");
    }

    private static void SupplyView20SettlementRetainsAndWithdraws()
    {
        var projected = new CombatPlayer(51);
        projected.Impact.RecordSupply(100, 100);
        projected.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        projected.Impact.SetSupplyView(3, 5, 0, 0);
        var rows = new SettlementRows();
        ImpactCounters first = rows.Update(new[] { projected }, 7).Single(r => r.Lookup == 51).Impact;
        Check(first.HasSupplyView && first.SupplyKnownMask == 3 && first.ViewAmmoUses == 5
              && first.ViewToolUses == 0 && first.ViewMedicalUses == 0,
            "settlement keeps the projected supply view");
        Check(SupplyView20Cell(first) == "100.0% / 5 / 0 / ?",
            "settlement draws the projected cell: " + SupplyView20Cell(first));

        ImpactCounters repeated = rows.Update(new[] { projected }, 7).Single(r => r.Lookup == 51).Impact;
        Check(repeated.HasSupplyView && repeated.SupplyKnownMask == 3 && repeated.ViewAmmoUses == 5
              && repeated.ViewToolUses == 0 && SupplyView20Cell(repeated) == "100.0% / 5 / 0 / ?",
            "same-run repeated settlement neither loses nor doubles the projected cell");

        var older = projected.Clone();
        older.Impact.SetSupplyView(7, 0, 0, 0);
        ImpactCounters kept = rows.Update(new[] { older }, 7).Single(r => r.Lookup == 51).Impact;
        Check(kept.HasSupplyView && kept.ViewAmmoUses == 5 && SupplyView20Cell(kept) == "100.0% / 5 / 0 / 0",
            "a trusted projected positive is retained over a later zero: " + SupplyView20Cell(kept));

        var legacy = new CombatPlayer(51);
        legacy.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        legacy.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        ImpactCounters survived = rows.Update(new[] { legacy }, 7).Single(r => r.Lookup == 51).Impact;
        Check(survived.HasSupplyView && survived.ViewAmmoUses == 5 && SupplyView20Cell(survived) == "100.0% / 5 / 0 / ?"
              && (survived.SupplyKnownMask & SupplyMedical) == 0,
            "an older row without a supply view keeps the trusted positive and drops the stale medical zero proof: " + SupplyView20Cell(survived));

        // Old confirmed zeros must not override a new withdrawal: medical known -> unknown.
        var confirmed = new CombatPlayer(52);
        confirmed.Impact.SetSupplyView(7, 2, 0, 0);
        var withdrawRows = new SettlementRows();
        ImpactCounters before = withdrawRows.Update(new[] { confirmed }, 11).Single(r => r.Lookup == 52).Impact;
        Check(SupplyView20Cell(before) == "— / 2 / 0 / 0", "confirmed zero starts visible: " + SupplyView20Cell(before));
        var withdrawn = confirmed.Clone();
        withdrawn.Impact.SetSupplyView(3, 2, 0, 0);
        ImpactCounters after = withdrawRows.Update(new[] { withdrawn }, 11).Single(r => r.Lookup == 52).Impact;
        Check(after.HasSupplyView && (after.SupplyKnownMask & SupplyMedical) == 0
              && SupplyView20Cell(after) == "— / 2 / 0 / ?",
            "new withdrawal overrides an old confirmed zero: " + SupplyView20Cell(after));
        var withdrawnBoth = confirmed.Clone();
        withdrawnBoth.Impact.SetSupplyView(0, 2, 0, 0);
        ImpactCounters allUnknown = withdrawRows.Update(new[] { withdrawnBoth }, 11).Single(r => r.Lookup == 52).Impact;
        Check((allUnknown.SupplyKnownMask & 7) == 0 && SupplyView20Cell(allUnknown) == "— / 2 / ? / ?",
            "a withdrawn zero hides old known bits for every kind: " + SupplyView20Cell(allUnknown));

        // Same-run rows without a view keep the old 1.19.99 cell.
        var plainPlayer = new CombatPlayer(53);
        plainPlayer.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        plainPlayer.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        var plainRows = new SettlementRows();
        ImpactCounters plain = plainRows.Update(new[] { plainPlayer }, 12).Single(r => r.Lookup == 53).Impact;
        Check(!plain.HasSupplyView && SupplyView20Cell(plain) == "— / 2 / 0 / ?",
            "a settlement row without a projection keeps the released cell: " + SupplyView20Cell(plain));
    }

    // Boundary cases for the settlement merge.
    private static void SupplyView20SettlementBoundaries()
    {
        // An older confirmed zero cannot resurrect when the new projection explicitly withdraws it.
        var confirmedZero = new CombatPlayer(54);
        confirmedZero.Impact.SetSupplyView(7, 0, 0, 0);
        var zeroRows = new SettlementRows();
        ImpactCounters zeroBefore = zeroRows.Update(new[] { confirmedZero }, 13).Single(r => r.Lookup == 54).Impact;
        Check(SupplyView20Cell(zeroBefore) == "— / 0 / 0 / 0", "confirmed zeros start visible: " + SupplyView20Cell(zeroBefore));
        var withdrawnAll = confirmedZero.Clone();
        withdrawnAll.Impact.SetSupplyView(0, 0, 0, 0);
        ImpactCounters zeroAfter = zeroRows.Update(new[] { withdrawnAll }, 13).Single(r => r.Lookup == 54).Impact;
        Check(zeroAfter.HasSupplyView && zeroAfter.SupplyKnownMask == 0 && SupplyView20Cell(zeroAfter) == "— / ? / ? / ?",
            "an explicit Known=0 withdrawal keeps old confirmed zeros from resurrecting: " + SupplyView20Cell(zeroAfter));
        var withdrawnMedical = confirmedZero.Clone();
        withdrawnMedical.Impact.SetSupplyView(3, 0, 0, 0);
        ImpactCounters medicalAfter = zeroRows.Update(new[] { withdrawnMedical }, 13).Single(r => r.Lookup == 54).Impact;
        Check((medicalAfter.SupplyKnownMask & SupplyMedical) == 0 && SupplyView20Cell(medicalAfter) == "— / 0 / 0 / ?",
            "a partial withdrawal of the old medical zero proof holds: " + SupplyView20Cell(medicalAfter));

        // A live row that falls back to legacy-only data keeps its real positives visible; old view zeros
        // cannot cover them and stale zero proofs are not carried back verbatim.
        var zeroView = new CombatPlayer(55);
        zeroView.Impact.SetSupplyView(7, 0, 0, 0);
        var fallbackRows = new SettlementRows();
        fallbackRows.Update(new[] { zeroView }, 14);
        var legacyPositive = new CombatPlayer(55);
        legacyPositive.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        legacyPositive.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        ImpactCounters fallback = fallbackRows.Update(new[] { legacyPositive }, 14).Single(r => r.Lookup == 55).Impact;
        Check(fallback.HasSupplyView && fallback.ViewAmmoUses == 2 && SupplyView20Cell(fallback) == "— / 2 / 0 / 0",
            "a real legacy positive is not covered by an old view zero; 1.19.101 displays the live split's recorded medical zero: " + SupplyView20Cell(fallback));
        Check((fallback.SupplyKnownMask & SupplyMedical) == 0,
            "the old medical zero proof is not carried back when the live row cannot prove it");
        Check((fallback.SupplyKnownMask & (SupplyAmmo | SupplyTool)) == (SupplyAmmo | SupplyTool),
            "the live legacy split still proves its own ammo and tool counts");

        var zeroViewHost = new CombatPlayer(56);
        zeroViewHost.Impact.SetSupplyView(7, 0, 0, 0);
        var hostRows = new SettlementRows();
        hostRows.Update(new[] { zeroViewHost }, 15);
        var legacyHost = new CombatPlayer(56);
        legacyHost.Impact.HostMedicalObservedLowerBound = 3;
        ImpactCounters fallbackHost = hostRows.Update(new[] { legacyHost }, 15).Single(r => r.Lookup == 56).Impact;
        Check(fallbackHost.HasSupplyView && fallbackHost.ViewMedicalUses == 3
              && SupplyView20Cell(fallbackHost) == "— / ? / ? / 3",
            "a live host medical observation is not covered by an old view zero: " + SupplyView20Cell(fallbackHost));
        Check((fallbackHost.SupplyKnownMask & SupplyMedical) == 0,
            "an old medical zero proof is not carried back over a live host observation");

        // A retained trusted positive high-water above a new complete count is kept, but that kind may no
        // longer claim completeness and cannot be rewritten down to the lower count.
        var highWater = new CombatPlayer(57);
        highWater.Impact.SetSupplyView(0, 5, 0, 0);
        var highRows = new SettlementRows();
        ImpactCounters firstHigh = highRows.Update(new[] { highWater }, 16).Single(r => r.Lookup == 57).Impact;
        Check(SupplyView20Cell(firstHigh) == "— / 5 / ? / ?", "trusted positive starts visible: " + SupplyView20Cell(firstHigh));
        var lowerComplete = highWater.Clone();
        lowerComplete.Impact.SetSupplyView(3, 3, 0, 0);
        ImpactCounters retained = highRows.Update(new[] { lowerComplete }, 16).Single(r => r.Lookup == 57).Impact;
        Check(retained.ViewAmmoUses == 5 && (retained.SupplyKnownMask & SupplyAmmo) == 0
              && (retained.SupplyKnownMask & SupplyTool) != 0
              && SupplyView20Cell(retained) == "— / 5 / 0 / ?",
            "kept high-water above a lower complete count drops only that kind's completeness: " + SupplyView20Cell(retained));

        var highMedical = new CombatPlayer(58);
        highMedical.Impact.SetSupplyView(0, 0, 0, 2);
        var highMedRows = new SettlementRows();
        highMedRows.Update(new[] { highMedical }, 17);
        var lowerMed = highMedical.Clone();
        lowerMed.Impact.SetSupplyView(SupplyMedical, 0, 0, 1);
        ImpactCounters medRetained = highMedRows.Update(new[] { lowerMed }, 17).Single(r => r.Lookup == 58).Impact;
        Check(medRetained.ViewMedicalUses == 2 && (medRetained.SupplyKnownMask & SupplyMedical) == 0
              && SupplyView20Cell(medRetained) == "— / ? / ? / 2",
            "a retained medical high-water is kept and cannot claim the lower complete count: " + SupplyView20Cell(medRetained));
    }

    private static void SupplyView20SettlementRunSwitch()
    {
        var rows = new SettlementRows();
        var projected = new CombatPlayer(61);
        projected.Impact.RecordSupply(100, 100);
        projected.Impact.SetSupplyView(7, 4, 1, 0);
        ImpactCounters firstRun = rows.Update(new[] { projected }, 21).Single(r => r.Lookup == 61).Impact;
        Check(firstRun.HasSupplyView && firstRun.ViewAmmoUses == 4, "run 21 holds the projected view");

        var nextRun = new CombatPlayer(61);
        nextRun.Impact.CreditSelfSupply(SupplyPackKind.Ammo);
        ImpactCounters second = rows.Update(new[] { nextRun }, 22).Single(r => r.Lookup == 61).Impact;
        Check(!second.HasSupplyView && second.ViewAmmoUses == 0 && SupplyView20Cell(second) == "— / 1 / 0 / ?",
            "a new run never inherits the previous run's supply view: " + SupplyView20Cell(second));

        var fresh = new CombatPlayer(62);
        fresh.Impact.SetSupplyView(3, 1, 0, 0);
        ImpactCounters third = rows.Update(new[] { fresh }, 22).Single(r => r.Lookup == 62).Impact;
        Check(third.HasSupplyView && third.SupplyKnownMask == 3 && SupplyView20Cell(third) == "— / 1 / 0 / ?",
            "the new run shows only its own projection");
        rows.Clear();
        Check(rows.Update(new[] { fresh }, 22).Single(r => r.Lookup == 62).Impact.HasSupplyView,
            "Clear then Update rebuilds the row from the live projection");
    }

    private static void SupplyView20ArchiveMatchesBoard()
    {
        var counters = new ImpactCounters();
        counters.RecordSupply(100, 100);
        counters.CreditSelfSupply(SupplyPackKind.Ammo);
        counters.SetSupplyView(3, 5, 0, 0);
        var input = new ImpactInput { Name = "Archive", Lookup = 71, Counters = counters };
        ImpactReport report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        ImpactBoardLayout board = ImpactBoard.Build(report, true, true);
        string json = ResultsLog.Build(true, new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc), "1.19.99", board, report);
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            JsonElement player = doc.RootElement.GetProperty("players")[0];
            int row = SupplyView20SupplyRow(board);
            string shown = board.Joined(row, 1);
            Check(shown == "100.0% / 5 / 0 / ?" && player.GetProperty(CombatStrings.SupplyRowLabel).GetString() == shown,
                "the archived cell equals the real table cell: " + shown);
            JsonElement countersJson = player.GetProperty("counters");
            JsonElement view = countersJson.GetProperty("supplyView");
            Check(view.GetProperty("hasEvidence").GetBoolean()
                  && view.GetProperty("ammo").GetInt64() == 5 && view.GetProperty("tool").GetInt64() == 0
                  && view.GetProperty("medical").GetInt64() == 0
                  && view.GetProperty("ammoKnown").GetBoolean() && view.GetProperty("toolKnown").GetBoolean()
                  && !view.GetProperty("medicalKnown").GetBoolean()
                  && view.GetProperty("knownMask").GetInt32() == 3,
                "the archive writes the projected values and per-kind known state");
            Check(countersJson.GetProperty("selfSupplyUses").GetInt64() == 1
                  && countersJson.GetProperty("selfAmmoUses").GetInt64() == 1
                  && countersJson.GetProperty("selfToolUses").GetInt64() == 0
                  && countersJson.GetProperty("selfMedicalUses").GetInt64() == 0
                  && countersJson.GetProperty("selfSupplyKindsKnown").GetBoolean()
                  && !countersJson.GetProperty("selfMedicalKnown").GetBoolean(),
                "existing archive keys keep their released meanings");
        }

        counters.SetSupplyView(7, 5, 0, 0);
        report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        board = ImpactBoard.Build(report, true, true);
        json = ResultsLog.Build(true, new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc), "1.19.99", board, report);
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            JsonElement player = doc.RootElement.GetProperty("players")[0];
            string shown = board.Joined(SupplyView20SupplyRow(board), 1);
            JsonElement view = player.GetProperty("counters").GetProperty("supplyView");
            Check(shown == "100.0% / 5 / 0 / 0" && player.GetProperty(CombatStrings.SupplyRowLabel).GetString() == shown
                  && view.GetProperty("medicalKnown").GetBoolean() && view.GetProperty("medical").GetInt64() == 0,
                "the archive and table both show the newly proven medical zero");
        }

        // A withdrawn bit returns to `?` on the board and in the archive, while the value stays recorded.
        counters.SetSupplyView(3, 5, 0, 0);
        report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        board = ImpactBoard.Build(report, true, true);
        json = ResultsLog.Build(true, new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc), "1.19.99", board, report);
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            JsonElement player = doc.RootElement.GetProperty("players")[0];
            string shown = board.Joined(SupplyView20SupplyRow(board), 1);
            JsonElement view = player.GetProperty("counters").GetProperty("supplyView");
            Check(shown == "100.0% / 5 / 0 / ?" && player.GetProperty(CombatStrings.SupplyRowLabel).GetString() == shown
                  && !view.GetProperty("medicalKnown").GetBoolean() && view.GetProperty("medical").GetInt64() == 0
                  && view.GetProperty("knownMask").GetInt32() == 3,
                "a withdrawn medical zero returns to unknown on the table and in the archive: " + shown);
        }

        // A row with no projection writes none of the new keys: old readers see the old file.
        var legacy = new ImpactCounters();
        legacy.RecordSupply(100, 100);
        legacy.CreditSelfSupply(SupplyPackKind.Ammo);
        var legacyInput = new ImpactInput { Name = "Legacy", Lookup = 72, Counters = legacy };
        ImpactReport legacyReport = ImpactScoring.Evaluate(new[] { legacyInput }, ImpactScoring.DefaultWeights, 1.0, 1.0);
        ImpactBoardLayout legacyBoard = ImpactBoard.Build(legacyReport, true, true);
        string legacyJson = ResultsLog.Build(true, new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc), "1.19.99", legacyBoard, legacyReport);
        Check(legacyJson.IndexOf("\"supplyView\"", StringComparison.Ordinal) < 0 && legacyJson.IndexOf("hasEvidence", StringComparison.Ordinal) < 0,
            "a row without a projection writes no supplyView block at all");
        using (JsonDocument doc = JsonDocument.Parse(legacyJson))
        {
            JsonElement player = doc.RootElement.GetProperty("players")[0];
            Check(player.GetProperty(CombatStrings.SupplyRowLabel).GetString() == legacyBoard.Joined(SupplyView20SupplyRow(legacyBoard), 1),
                "legacy archive cell matches the legacy table unchanged");
        }
    }

    private static void SupplyView20LegacyContract()
    {
        Check(CombatStrings.SupplyCell("100%", 4, 2) == "100% / 4 / 2",
            "released three-field SupplyCell overload is unchanged");
        Check(CombatStrings.SupplyCell("100%", 13, 11, 0, 2, true).EndsWith("/ 11 / 0 / 2", StringComparison.Ordinal),
            "released seven-argument SupplyCell overload is unchanged");
        Check(CombatStrings.SupplyCellWithCoverage("100%", 13, 13, 0, 0, true, false).EndsWith("/ 13 / 0 / ?", StringComparison.Ordinal),
            "released coverage formatter is unchanged");

        var legacy = new ImpactCounters();
        legacy.CreditSelfSupply(SupplyPackKind.Ammo);
        legacy.CreditSelfSupply(SupplyPackKind.Ammo);
        Check(!legacy.HasSupplyView && SupplyView20Cell(legacy) == "— / 2 / 0 / ?",
            "single-player row without a view keeps the original cell: " + SupplyView20Cell(legacy));

        var efficiencyOnly = new ImpactCounters();
        efficiencyOnly.RecordSupply(100, 100);
        Check(!efficiencyOnly.HasSupplyView && SupplyView20Cell(efficiencyOnly) == "100.0%",
            "efficiency-only row without a view keeps the original cell: " + SupplyView20Cell(efficiencyOnly));

        var unknownProtocol = new ImpactCounters();
        unknownProtocol.RecordSupply(936, 1000);
        unknownProtocol.SelfSupplyUses = 58;
        unknownProtocol.SelfAmmoUses = 47;
        unknownProtocol.SelfSupplyKindsKnown = false;
        Check(!unknownProtocol.HasSupplyView && SupplyView20Cell(unknownProtocol) == "93.6% / 47 / ? / ?",
            "v8-style unsplit row without a view keeps its unknown kinds: " + SupplyView20Cell(unknownProtocol));

        var empty = new ImpactCounters();
        Check(SupplyView20Cell(empty) == "—", "an untouched row without a view still prints a single dash");
    }
}
