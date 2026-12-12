using System;
using System.Collections.Generic;
using System.IO;
using HawChow.GTFOCombatPanel;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// 1.19.76: a disinfection give publishes a scope and nothing else - it is not a supply use - and the medical of the
// player it landed on has to survive a give that threw.
//
// `SupplyTracker.BeginDisinfection` brackets one `PlayerAgent.GiveDisinfection`, resolves the receiver the guard has
// to answer for, and publishes that frame; `EndDisinfection` is the finalizer that pops it. While such a scope is
// published, `IsDisinfectionGive` answers for that receiver, `CaptureHealth` returns the marked change and
// `CompleteHealth` measures nothing - a heal arriving inside a disinfection give is neither a heal sample nor a
// health pack. The give itself is measured by nothing at all: 1.19.75's per-give efficiency sample (the give's
// `amountRel` against the infection drop) is deleted, so this scope is a guard and only a guard.
//
// The earlier form (before the 1.19.75 closure) assigned the scope to this thread's bracket BEFORE the give's reads.
// A read that threw left the scope standing while the prefix that caught it handed the finalizer no state at all, so
// the pop never ran: from then on every later giver-sourced heal of that same player was filtered out of the medical
// figure, for the rest of the expedition. A give can also nest (a heal that itself spends a pack), so the pop has to
// restore exactly the frame it was opened inside instead of clearing whatever is on top.
//
// Both rules are `DisinfectionBracket` - no game types - which `SupplyTracker` holds per thread and calls
// (`Brackets.Enter` to publish, `Release` for the finalizer, `Inside` for the guard). The cases below drive that
// shipped file, and the last one asserts the wiring as source shape (labelled as such: the behaviour is above it,
// this only keeps the runtime from calling the rule differently).
internal static class DisinfectionBracketScenarios
{
    private const ulong Patient = 0x3CUL;
    private const ulong Other = 0x4DUL;

    private static Action<bool, string> _check;

    internal static void Run(Action<bool, string> check)
    {
        _check = check;
        try
        {
            ABeginThatThrewLeavesNoGiveStanding();
            TheSameReceiversNextHealIsStillMeasured();
            APublishedGiveIsTakenBackExactlyOnce();
            AnInnerBeginNeverClearsTheOuterGive();
            ACloseFromTheWrongFramePopsNothing();
            AGiveWithNoReadableReceiverShadowsNobody();
            AResetForgetsEveryGive();
            TheTrackerOpensAndClosesThroughThisBracket();
        }
        finally { _check = null; }
    }

    // The branch the review found, in the shape this release leaves it: whatever the give reads to name its receiver
    // throws inside the prefix. Nothing may be published, and the exception must still reach the caller exactly once.
    private static void ABeginThatThrewLeavesNoGiveStanding()
    {
        var bracket = new DisinfectionBracket();
        bool threw = false;
        try { bracket.Enter(Patient, () => throw new InvalidOperationException("receiver unreadable")); }
        catch (InvalidOperationException) { threw = true; }

        Check(threw, "the give's own read still fails through `Enter`, so the prefix sees the same exception and refuses the give as before");
        Check(bracket.Top == null && bracket.Depth == 0 && !bracket.Inside(Patient),
            "and a begin whose read threw publishes nothing at all: no scope of that give is left standing on this thread");
    }

    // The consequence the review reported: the same receiver's later medical stops being measured. Driven through
    // the shipped per-use average, because that is what `CompleteHealth` writes when the guard does NOT filter it.
    private static void TheSameReceiversNextHealIsStillMeasured()
    {
        var bracket = new DisinfectionBracket();
        try { bracket.Enter(Patient, () => throw new InvalidOperationException("receiver unreadable")); }
        catch (InvalidOperationException) { }

        bool filtered = bracket.Inside(Patient);
        var row = new ImpactCounters();
        SupplyUse heal = Use(20.0, 25.0, 5.0);
        bool measured = !filtered && heal.Record(row);
        Check(measured && row.SupplyUses == 1 && Near(row.SupplyEfficiency, 1.0),
            "so the next giver-sourced heal of that same player is measured again - one use at 100% of a 25-point pool - instead of being filtered out as part of a disinfection give");

        // The pre-fix shape, rebuilt by hand (publish first, then fail): this is the answer that removed the row's
        // medical, and it is what `Enter` can no longer produce.
        var leaked = new DisinfectionBracket();
        leaked.Publish(leaked.Capture(Patient));
        var skippedRow = new ImpactCounters();
        SupplyUse skipped = Use(20.0, 25.0, 5.0);
        bool recorded = !leaked.Inside(Patient) && skipped.Record(skippedRow);
        Check(leaked.Inside(Patient) && !recorded && skippedRow.SupplyUses == 0 && skippedRow.SupplyEfficiency == 0.0,
            "the shape this release removes, reproduced deliberately: with a published scope the guard answers for that receiver and the same heal records nothing at all");
    }

    private static void APublishedGiveIsTakenBackExactlyOnce()
    {
        var bracket = new DisinfectionBracket();
        DisinfectionBracket.Frame frame = bracket.Enter(Patient, () => { });
        Check(frame != null && frame.Published && frame.Receiver == Patient && bracket.Top == frame && bracket.Inside(Patient),
            "a give whose read returned is published, and the guard answers for its receiver while the native call runs");
        Check(bracket.Release(frame) && !bracket.Inside(Patient) && bracket.Top == null && bracket.Depth == 0,
            "the finalizer takes exactly that frame back, so the guard stops answering the moment the give is over");
        Check(!bracket.Release(frame) && !bracket.Inside(Patient) && bracket.Depth == 0,
            "and closing the same scope twice pops nothing else: no frame of another give is ever released by it");
        DisinfectionBracket.Frame again = bracket.Capture(Other);
        Check(bracket.Publish(again) && !bracket.Publish(again) && bracket.Depth == 1 && bracket.Inside(Other),
            "a frame cannot be published twice, so one capture can never become two stacked scopes");
        Check(!bracket.Publish(null) && !bracket.Release(null) && bracket.Depth == 1,
            "a null frame is neither published nor released");
        Check(bracket.Release(again) && bracket.Depth == 0, "and the frame released here is the one this case published");
    }

    // A nested give is the case where "pop the top" is not enough: the inner frame must be the one taken back, and
    // the outer give's scope must survive exactly as it was found - whether the inner begin succeeded or threw.
    private static void AnInnerBeginNeverClearsTheOuterGive()
    {
        var bracket = new DisinfectionBracket();
        DisinfectionBracket.Frame outer = bracket.Enter(Patient, () => { });

        try { bracket.Enter(Other, () => throw new InvalidOperationException("inner infection unreadable")); }
        catch (InvalidOperationException) { }
        Check(bracket.Inside(Patient) && !bracket.Inside(Other) && ReferenceEquals(bracket.Top, outer) && bracket.Depth == 1,
            "an inner begin that threw is taken back without clearing the outer give: the outer patient is still inside one give, the failed inner receiver is not");

        DisinfectionBracket.Frame inner = bracket.Enter(Other, () => { });
        Check(bracket.Inside(Other) && bracket.Inside(Patient) && ReferenceEquals(bracket.Top, inner) && bracket.Depth == 2,
            "a nested give that did open is inside both gives while it runs, and the innermost frame is the one on top");
        Check(bracket.Release(inner) && bracket.Inside(Patient) && !bracket.Inside(Other) && ReferenceEquals(bracket.Top, outer),
            "closing it restores exactly the outer give, so the outer patient's give is never ended by somebody else's finalizer");
        Check(bracket.Release(outer) && bracket.Depth == 0,
            "and the outer give then closes on its own finalizer");
    }

    private static void ACloseFromTheWrongFramePopsNothing()
    {
        var bracket = new DisinfectionBracket();
        DisinfectionBracket.Frame outer = bracket.Enter(Patient, () => { });
        DisinfectionBracket.Frame inner = bracket.Enter(Other, () => { });
        Check(!bracket.Release(outer) && bracket.Depth == 2 && bracket.Inside(Patient) && bracket.Inside(Other),
            "an out-of-order close (the outer scope's finalizer while an inner give is still open) pops nothing: the stack is never rewound past a give that is still running");
        Check(bracket.Release(inner) && !bracket.Release(inner) && bracket.Depth == 1 && bracket.Inside(Patient),
            "the inner frame is popped once and cannot be popped a second time");
        Check(bracket.Release(outer) && bracket.Depth == 0 && !bracket.Inside(Patient),
            "and the outer frame still closes normally afterwards");
    }

    // `pInfection` carries no source, so a give whose receiver could not be named is measured or not - but it may
    // never answer for somebody else's heal, which is why the frame compares a receiver lookup of `0` to nobody.
    private static void AGiveWithNoReadableReceiverShadowsNobody()
    {
        var bracket = new DisinfectionBracket();
        DisinfectionBracket.Frame unnamed = bracket.Enter(0UL, () => { });
        Check(unnamed.Published && bracket.Depth == 1,
            "a give this machine cannot name is still bracketed, so its own measurement is unaffected");
        Check(!bracket.Inside(0UL) && !bracket.Inside(Patient) && !bracket.Inside(Other),
            "but its frame answers for nobody: it can never stand in for another player's disinfection give");
        bracket.Release(unnamed);
        Check(!bracket.Inside(Patient) && bracket.Depth == 0, "and it releases like any other frame");
    }

    private static void AResetForgetsEveryGive()
    {
        var bracket = new DisinfectionBracket();
        DisinfectionBracket.Frame outer = bracket.Enter(Patient, () => { });
        bracket.Clear();
        Check(bracket.Top == null && bracket.Depth == 0 && !bracket.Inside(Patient),
            "the expedition reset forgets every give of this thread, so no scope survives into the next run");
        Check(!bracket.Release(outer) && !bracket.Inside(Patient),
            "and a scope that still reaches its finalizer afterwards releases nothing and answers for nobody");
    }

    // SOURCE SHAPE, NOT BEHAVIOUR: the cases above drive the shipped rule; this one only keeps the runtime from
    // reaching it differently, and keeps the deleted measurement from being written back. `SupplyTracker` binds game
    // types and cannot be linked here.
    private static void TheTrackerOpensAndClosesThroughThisBracket()
    {
        string root = SourceRoot();
        Check(root != null, "the production sources are locatable from this test's output folder");
        if (root == null) return;
        string tracker = Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));
        string rule = Code(File.ReadAllText(Path.Combine(root, "DisinfectionBracket.cs")));

        Check(!tracker.Contains("_disinfection = scope;") && !tracker.Contains("DisinfectionScope Previous"),
            "the early assignment of the scope and the scope-chained stack it needed are both gone (the ammo bracket keeps its own `Previous`, which is a different scope)");
        int readAt = tracker.IndexOf("scope.Receiver = receiver.Owner;", StringComparison.Ordinal);
        int enterAt = tracker.IndexOf("scope.Slot = Brackets.Enter(", StringComparison.Ordinal);
        Check(readAt >= 0 && enterAt > readAt,
            "the one read the give has left - the receiver the guard answers for - runs BEFORE the frame is published, so a give this machine cannot name never answers for anybody");
        Check(tracker.Contains("Brackets.Release(scope != null ? scope.Slot : null);"),
            "a throw while naming the receiver is still taken back exactly, from the scope this begin built");
        Check(tracker.Contains("internal static void EndDisinfection(DisinfectionScope scope)")
              && tracker.Contains("if (bracket != null) bracket.Release(scope.Slot);"),
            "the finalizer pops this give's own frame, so a begin that never published one releases nothing");
        Check(!tracker.Contains("Record(scope.Giver, use, \"disinfection\")") && !tracker.Contains("use.AddChange(0.0"),
            "and nothing is measured, credited or left pending there: 1.19.75's per-give sample can never be written back");
        Check(tracker.Contains("return bracket != null && bracket.Inside(receiver.Lookup);"),
            "and the guard asks the bracket, so a begin that threw no longer filters the receiver's later medical");
        Check(tracker.Contains("private static DisinfectionBracket Brackets => _disinfection ??= new DisinfectionBracket();"),
            "the bracket is per thread and created on first use, which a `[ThreadStatic]` initializer could not do");
        Check(rule.Contains("public Frame Enter(ulong receiver, Action read)")
              && rule.Contains("public bool Publish(Frame frame)")
              && rule.Contains("public bool Release(Frame frame)")
              && rule.Contains("if (!ReferenceEquals(_top, frame)) return false;")
              && rule.Contains("public bool Inside(ulong receiver)"),
            "the rule these cases drive is the shipped file, not a copy of it");
    }

    // ---- helpers -----------------------------------------------------------------------------------------

    private static void Check(bool condition, string message)
    {
        Action<bool, string> check = _check;
        if (check == null) throw new InvalidOperationException("no check sink");
        check(condition, message);
    }

    private static SupplyUse Use(double before, double after, double intended)
    {
        var use = new SupplyUse();
        use.AddChange(before, after, intended);
        return use;
    }

    private static bool Near(double actual, double expected) => Math.Abs(actual - expected) < 0.000001;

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
}
