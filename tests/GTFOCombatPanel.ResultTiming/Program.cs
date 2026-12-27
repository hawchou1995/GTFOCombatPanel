using System;
using System.Diagnostics;
using HawChow.GTFOCombatPanel;
static void Check(bool good, string label) { if (!good) throw new Exception(label); Console.WriteLine("PASS " + label); }
static string Finish(double ms) => ResultGuiTiming.CompleteAt(ResultGuiTiming.StartTimestamp + (long)(ms * Stopwatch.Frequency / 1000));
ResultGuiTiming.Begin(false, 1);
Check(ResultGuiTiming.Finish() == null, "not result: no report");
ResultGuiTiming.Begin(true, 10);
Check(Finish(19) == null, "subthreshold fast repaint stays silent");
ResultGuiTiming.Begin(true, 11);
using (ResultGuiTiming.Measure(ResultGuiPhase.Refresh)) { using (ResultGuiTiming.Measure(ResultGuiPhase.Save)) { } }
string report = Finish(94);
Check(report.Contains("frame=11") && report.Contains("total=94.00ms") && report.Contains("Save=") && report.Contains("Refresh="), "slow repaint captures inclusive phases");
ResultGuiTiming.Begin(true, 11);
Check(Finish(99) == null, "duplicate same-frame repaint does not print twice");
ResultGuiTiming.Begin(true, 12);
Check(Finish(94) != null, "second report");
ResultGuiTiming.Begin(true, 13);
Check(Finish(94) != null, "third report");
ResultGuiTiming.Begin(true, 14);
Check(Finish(94) == null, "bounded three-record budget");
ResultGuiTiming.Begin(false, 15);
ResultGuiTiming.Begin(true, 16);
Check(Finish(94) != null, "new result episode resets budget");
ResultGuiTiming.Begin(true, 316);
Check(Finish(94) == null, "300 engine frame budget");
ResultGuiTiming.Begin(false, 317);
ResultGuiTiming.Begin(true, 318);
Check(Finish(94) != null, "third episode resets expired frame window");
ResultGuiTiming.Begin(false, 319);
// Separate sink-first invocation proves the old implementation fails both failure modes independently.
if (args.Length > 0 && args[0] == "--logger-first")
{
    ResultGuiTiming.Begin(false, 319);
    ResultGuiTiming.Begin(true, 320);
    ResultGuiTiming.ReportSafely(() => Finish(94), _ => throw new InvalidOperationException("logger failed"));
    Check(ResultGuiTiming.Finish() == null, "logger failure cannot escape or leave timing active");
    return;
}
// Force each end-of-repaint diagnostic failure deterministically through the production boundary.
ResultGuiTiming.Begin(true, 320);
ResultGuiTiming.ReportSafely(() => throw new InvalidOperationException("formatter failed"), _ => throw new Exception("sink must not run"));
Check(ResultGuiTiming.Finish() == null, "formatter failure cannot escape or leave timing active");
ResultGuiTiming.Begin(true, 321);
ResultGuiTiming.ReportSafely(() => Finish(94), _ => throw new InvalidOperationException("logger failed"));
Check(ResultGuiTiming.Finish() == null, "logger failure cannot escape result repaint");
ResultGuiTiming.Begin(false, 322);
ResultGuiTiming.Begin(true, 323);
string next = null;
ResultGuiTiming.ReportSafely(() => Finish(94), report => next = report);
Check(next != null && next.Contains("frame=323"), "later successful repaint unaffected after failed formatter/logger");
var sw = Stopwatch.StartNew();
for (int i=0;i<1000000;i++) {ResultGuiTiming.Begin(false,0);using var scope=ResultGuiTiming.Measure(ResultGuiPhase.Grid);ResultGuiTiming.Finish();}
sw.Stop(); Console.WriteLine($"Managed no-result policy: {sw.Elapsed.TotalMilliseconds:F2}ms / 1,000,000 iterations; excludes Unity state read.");
