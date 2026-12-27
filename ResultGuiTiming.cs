using System;
using System.Diagnostics;
using System.Globalization;

namespace HawChow.GTFOCombatPanel;

// Main-thread-only diagnostic: first 300 frames after entering a result screen, max 3 slow repaints.
// Timings are inclusive (e.g. Save and Grid are included inside Refresh). No IO or strings on the fast path.
internal enum ResultGuiPhase { Refresh, PrepareResolution, Save, Grid, Draw, Chrome, ChromeFinish, Table, Report, Board, Content, GridCells, Count }
internal static class ResultGuiTiming
{
    private const int FrameLimit = 300, ReportLimit = 3;
    private const double MillisecondThreshold = 20;
    private static readonly long[] Elapsed = new long[(int)ResultGuiPhase.Count];
    private static bool _result, _active;
    private static int _firstFrame, _frame, _lastReportFrame = -1, _reports;
    private static long _start;

    internal static void Begin(bool result, int frame)
    {
        _active = false;
        if (!result) { _result = false; return; }
        if (!_result) { _result = true; _firstFrame = frame; _reports = 0; _lastReportFrame = -1; }
        if (_reports >= ReportLimit || unchecked((uint)(frame - _firstFrame)) >= FrameLimit || _lastReportFrame == frame) return;
        _frame = frame;
        Array.Clear(Elapsed, 0, Elapsed.Length);
        _start = Stopwatch.GetTimestamp();
        _active = true;
    }

    internal static Scope Measure(ResultGuiPhase phase) => _active ? new Scope(phase, Stopwatch.GetTimestamp()) : default;
    internal readonly struct Scope : IDisposable
    {
        private readonly ResultGuiPhase _phase;
        private readonly long _started;
        internal Scope(ResultGuiPhase phase, long started) { _phase = phase; _started = started; }
        public void Dispose()
        {
            if (_started != 0 && _active) Elapsed[(int)_phase] += Stopwatch.GetTimestamp() - _started;
        }
    }

    internal static string Finish() => !_active ? null : CompleteAt(Stopwatch.GetTimestamp());
    private static readonly Func<string> FinishReader = Finish;
    internal static void FinishSafely(Action<string> report)
    {
        if (_active) ReportSafely(FinishReader, report);
    }
    // Shared completion boundary, exercised with both a failing formatter and a failing sink.
    internal static void ReportSafely(Func<string> finish, Action<string> report)
    {
        try
        {
            string message = finish();
            if (message != null) report(message);
        }
        catch
        {
            // Timing/logging must never replace a game's repaint outcome, even if the sink itself fails.
            _active = false;
        }
    }
    // Internal split exposes the same timing policy to the deterministic offline test without sleeping.
    internal static long StartTimestamp => _start;
    internal static string CompleteAt(long finished)
    {
        if (!_active) return null;
        _active = false;
        double total = Ms(finished - _start);
        if (total < MillisecondThreshold) return null;
        _reports++;
        _lastReportFrame = _frame;
        string[] stages = new string[Elapsed.Length];
        for (int i = 0; i < Elapsed.Length; i++) stages[i] = ((ResultGuiPhase)i).ToString() + "=" + Ms(Elapsed[i]).ToString("F2", CultureInfo.InvariantCulture);
        return "[RESULT PERF] frame=" + _frame + " total=" + total.ToString("F2", CultureInfo.InvariantCulture)
            + "ms inclusive: " + string.Join(", ", stages);
    }
    private static double Ms(long ticks) => ticks * (1000.0 / Stopwatch.Frequency);
}
