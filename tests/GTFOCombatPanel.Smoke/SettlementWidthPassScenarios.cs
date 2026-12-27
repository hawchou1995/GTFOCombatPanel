using System;
using System.Linq;
using HawChow.GTFOCombatPanel;

internal static partial class Program
{
    private static void RunSettlementWidthPassScenarios()
    {
        string previous = CombatStrings.Language;
        try
        {
            foreach (string language in new[] { "zh_CN", "en_US" })
            {
                CombatStrings.Language = language;
                foreach (int count in new[] { 1, 4 })
                foreach (bool populated in new[] { false, true })
                {
                    ImpactInput[] inputs = Enumerable.Range(0, count).Select(i =>
                    {
                        var counters = new ImpactCounters();
                        var input = new ImpactInput { Name = "Synthetic " + i, Counters = counters,
                            PrimaryName = "Test Rifle", SecondaryName = "Test Shotgun", MeleeName = "Hammer", ToolName = "Scanner" };
                        if (populated)
                        {
                            input.EnemyDamage = 97.3 + 123.4 * i; input.EnemyDamageObserved = true;
                            input.ShotsFired = 30 + 5 * i; input.Hits = 19 + 3 * i; input.WeakspotHits = 7 + i;
                            counters.RecordSupply(10 + i, 100); counters.CreditSelfSupply(SupplyPackKind.Ammo);
                            for (int k = 0; k <= i; k++) { counters.CreditKill(KillTier.Minor); counters.CreditInterrupt(); }
                            if (i % 2 == 0) counters.CreditDown();
                        }
                        return input;
                    }).ToArray();
                    ImpactBoardLayout layout = ImpactBoard.Build(ImpactScoring.Evaluate(inputs, ImpactScoring.DefaultWeights, 1, 1), true, false);
                    const int font = 16;
                    int before = 0, after = 0; bool correctStyleRequest = true;
                    float NativeWidth(string text, int size, bool bold) => PanelGeometry.EstimateTextWidth(text, size) * (bold ? 1.1f : 0.9f) + 0.37f;
                    var pass = new SettlementWidthPass(font, (text, size, bold) => { after++; correctStyleRequest &= size == font && bold; return NativeWidth(text, size, bold); });
                    float[] oldWidths = new float[layout.ColumnCount], newWidths = new float[layout.ColumnCount];
                    for (int column = 0; column < layout.ColumnCount; column++)
                    for (int row = 0; row < layout.Rows; row++)
                    {
                        string text = layout.Joined(row, column);
                        float native = string.IsNullOrEmpty(text) ? 0f : NativeWidth(text, font, true);
                        if (!string.IsNullOrEmpty(text)) before++;
                        oldWidths[column] = Math.Max(oldWidths[column], Math.Max(native, PanelGeometry.EstimateTextWidth(text, font)));
                        newWidths[column] = Math.Max(newWidths[column], pass.Width(text));
                    }
                    Check(correctStyleRequest, "settlement cache uses only same-size normal+bold measurement, never HUD normal-only");
                    Check(oldWidths.SequenceEqual(newWidths), $"{language}/{count} players exact per-column measured widths");
                    float[] oldColumns = PanelGeometry.SettlementColumnWidths(layout.Columns, oldWidths, font);
                    float[] newColumns = PanelGeometry.SettlementColumnWidths(layout.Columns, newWidths, font);
                    Check(oldColumns.SequenceEqual(newColumns), $"{language}/{count} players exact equal-width settlement column geometry");
                    var oldGrid = PanelGeometry.Build(oldColumns.Select(w => new PanelColumnMetrics(new[]{w})).ToArray(), PanelGeometry.FieldGap(font, PanelDensity.Normal), font, layout.Rows, PanelDensity.Normal);
                    var newGrid = PanelGeometry.Build(newColumns.Select(w => new PanelColumnMetrics(new[]{w})).ToArray(), PanelGeometry.FieldGap(font, PanelDensity.Normal), font, layout.Rows, PanelDensity.Normal);
                    Check(oldGrid.Width == newGrid.Width && oldGrid.Height == newGrid.Height && oldGrid.CellWidths.SequenceEqual(newGrid.CellWidths), $"{language}/{count} players exact full grid geometry");
                    Console.WriteLine($"WIDTH PASS {language} players={count} populated={populated} rows={layout.Rows} columns={layout.ColumnCount} measuredCalls={before}->{after} CalcSizeCalls={before*2}->{after*2} GUIContentAllocations={before*2}->{after}");
                    Check(after < before, $"{language}/{count} players duplicate native measurement calls eliminated");
                }
            }
            int attempts = 0;
            var retry = new SettlementWidthPass(16, (text, size, bold) => ++attempts == 1 ? 0f : 100f);
            float fallback = retry.Width("A");
            Check(fallback == PanelGeometry.EstimateTextWidth("A", 16), "unavailable native width preserves estimate");
            Check(retry.Width("A") == 100f && retry.Width("A") == 100f && attempts == 2, "failed measurement retried once, successful identical text reused only in same pass");
            int invalidAttempts = 0;
            var invalid = new SettlementWidthPass(16, (text, size, bold) => ++invalidAttempts == 1 ? float.NaN : invalidAttempts == 2 ? float.PositiveInfinity : 120f);
            Check(invalid.Width("B") == PanelGeometry.EstimateTextWidth("B", 16), "NaN width not cached");
            Check(invalid.Width("B") == PanelGeometry.EstimateTextWidth("B", 16), "infinite width not cached");
            Check(invalid.Width("B") == 120f && invalid.Width("B") == 120f && invalidAttempts == 3, "valid width after nonfinite failures reusable");
            int thrownAttempts = 0;
            var throwing = new SettlementWidthPass(16, (text, size, bold) => ++thrownAttempts == 1 ? throw new InvalidOperationException("style getter failed") : 100f);
            bool threw = false; try { throwing.Width("C"); } catch (InvalidOperationException) { threw = true; }
            Check(threw && throwing.Width("C") == 100f && thrownAttempts == 2, "existing uncaught native exception propagation preserved, no cache poisoning");
            int nextAttempts = 0;
            var next = new SettlementWidthPass(16, (text, size, bold) => { nextAttempts++; return 200f; });
            Check(next.Width("A") == 200f && nextAttempts == 1, "next grid remeasures same text, same size, changed style");
            var otherFont = new SettlementWidthPass(32, (text, size, bold) => size * 10f);
            Check(otherFont.Width("A") == 320f, "changed font size gets a separate pass");
            Check(next.Width("") == 0 && next.Width(null) == 0 && nextAttempts == 1, "empty text performs no native measure");
            int ordinalAttempts = 0;
            var ordinal = new SettlementWidthPass(16, (text, size, bold) => { ordinalAttempts++; return 100; });
            ordinal.Width("a"); ordinal.Width("A"); ordinal.Width("a");
            Check(ordinalAttempts == 2, "ordinal exact text matching; distinct case not merged");
        }
        finally { CombatStrings.Language = previous; }
    }
}
