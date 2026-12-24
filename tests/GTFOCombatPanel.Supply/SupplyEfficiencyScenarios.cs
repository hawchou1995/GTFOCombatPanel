using System;
using System.Collections.Generic;
using System.IO;
using HawChow.GTFOCombatPanel;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// 1.19.76: what a supply use's plan is worth in the receiver's own units - and what is NOT a supply use at all.
//
// The recorded 1.19.74 Survival run (2026-12-03 17:45:54) printed
//
//   supply utilization: medical, giver="A1pha", effective=5, intended=20, uses=1, mean=25.0%
//   one pack application: gives=1, ..., intendedRel=0.2
//
// for a squad whose player data says `"health": 25.0`. The native body of `ReceiveAddHealth` (RVA 0x16172F0 in this
// install) decodes the packet with the RECEIVER's `HealthMax` (`SNetwork.SFloat16.Get`) and clamps with
// `Mathf::Min(health + delta, HealthMax)`, so a 0.2 share on a 25-point pool is a 5-point plan and a real 5-point
// gain is 100%; 1.19.41-1.19.74 decoded the same share against a hard-coded 100 and could never score above 25%.
// The same body returns before writing anything when this machine is not the host, so no sample may be taken there.
//
// The native body of `GiveDisinfection` (RVA 0x1304950) builds `pInfection { amount = -amountRel, mode = Add,
// effect = DisinfectionPack }` and applies it with `Dam_PlayerDamageBase.ModifyInfection(data, true, true)` in that
// same call; `ModifyInfection` (RVA 0x1616490) adds the amount to `Infection` and clamps into 0..1. It contains no
// `AddHealth` and no health packet, so the give hands out no ammo, no tool and no health. 1.19.75 measured it anyway
// (its own `amountRel` as the plan, the infection drop as the delivery, `Record(scope.Giver, use, "disinfection")`);
// 1.19.76 deletes that measurement, and the cases below are the ones that would catch it coming back.
//
// `HealPlan`, `HealMeasurable`, `SupplyUse`, `ImpactCounters`, `PackApplyLedger` and `DisinfectionBracket` are the
// shipped rules; the native callbacks themselves cannot run without the game, so the wiring that reaches those rules
// is asserted as source shape in the last scenario (the same static-shape evidence the release suites use).
internal static class SupplyEfficiencyScenarios
{
    private const ulong Giver = 0x2BUL;
    private const ulong Patient = 0x3CUL;

    internal static void Run(Action<bool, string> check)
    {
        _check = check;
        try
        {
            AHealInTheReceiversOwnPool();
            AMaxHealthThatIsNotTheNativeOne();
            APlanThatCouldNotBeReadIsNoSample();
            ANonAuthoritativeMachineIsNoSample();
            ADisinfectionGiveIsExactlyOnePublishedScope();
            TwoPacksAreTwoSamplesWhateverTheirKind();
            ADisinfectionGiveCannotBecomeAHealthPack();
            AHealAfterTheGiveIsMeasuredNormally();
            MixedUsesAveragePerCall();
            TheRulesAreWiredIntoTheNativeCallbacks();
        }
        finally { _check = null; }
    }

    // ---- 1. the health pack: the plan in the receiver's own pool ----------------------------------------

    // The native decode of the recorded packet is `Get(25)` = 5 for a 0.2 share (`SFloat16` is one normalised value,
    // so the decode is the share times the receiver's own maximum). A real 5-point heal out of that 5 is 100%; the
    // same heal divided by the old 100-unit decode (20) is the 25.0% the recorded run printed.
    private static void AHealInTheReceiversOwnPool()
    {
        double plan = SupplyEfficiency.HealPlan(5.0);
        Check(Near(plan, 5.0), "the receiver's own decode of a 0.2 share on a 25-point pool is a 5-point plan");
        Check(Near(0.2 * 100.0, 20.0), "the 1.19.74 decode of the same share against the native 100-unit cap was 20");
        Check(Near(5.0 / 20.0, 0.25), "a real 5-point heal against that 20 is the recorded 25.0% - the figure 1.19.75 fixed");

        var counters = new ImpactCounters();
        Check(Use(20.0, 25.0, plan).Record(counters) && Near(counters.SupplyEfficiency, 1.0) && counters.SupplyUses == 1,
            "a zero-overflow pack now reads 100%: the receiver really gained exactly what the pack planned");

        var partial = new ImpactCounters();
        Check(Use(22.5, 25.0, plan).Record(partial) && Near(partial.SupplyEfficiency, 0.5),
            "a 2.5-point gain out of the same 5-point plan is 50%, so the ratio is the real delivery and not a constant");
    }

    private static void AMaxHealthThatIsNotTheNativeOne()
    {
        Check(Near(SupplyEfficiency.HealPlan(10.0), 10.0), "the same share on a 50-point pool is a 10-point plan");
        Check(Near(SupplyEfficiency.HealPlan(20.0), 20.0), "and on a 100-point pool the 20 the old decode assumed everywhere");
        Check(Near(SupplyEfficiency.HealPlan(19.98), 19.98),
            "a raised pool reads the same one-pack use by its own share, which is what `intendedRel` means");

        var small = new ImpactCounters();
        var large = new ImpactCounters();
        Use(20.0, 25.0, SupplyEfficiency.HealPlan(5.0)).Record(small);
        Use(40.0, 50.0, SupplyEfficiency.HealPlan(10.0)).Record(large);
        Check(Near(small.SupplyEfficiency, 1.0) && Near(large.SupplyEfficiency, 1.0),
            "two different receivers with two different pools both read 100% for one zero-overflow pack use");
    }

    private static void APlanThatCouldNotBeReadIsNoSample()
    {
        Check(double.IsNaN(SupplyEfficiency.HealPlan(double.NaN)) && double.IsNaN(SupplyEfficiency.HealPlan(0.0))
              && double.IsNaN(SupplyEfficiency.HealPlan(-0.2)) && double.IsNaN(SupplyEfficiency.HealPlan(double.PositiveInfinity)),
            "an unreadable, empty or negative plan yields no plan at all, so nothing can be divided by it");
        var row = new ImpactCounters();
        var use = Use(20.0, 20.0, SupplyEfficiency.HealPlan(double.NaN));
        Check(!use.Record(row) && row.SupplyUses == 0 && use.UnmeasuredFields == "intended",
            "and the use refuses to record: the run prints `?` rather than a 0% or a 100% nobody measured");
    }

    // The recorded candidate's second defect: only the host's `ReceiveAddHealth` writes. On any other machine the
    // packet changes nothing, so a before/after pair there is 0 because nothing happened - a fabricated 0%.
    private static void ANonAuthoritativeMachineIsNoSample()
    {
        Check(!SupplyEfficiency.HealMeasurable(false, 5.0, 20.0),
            "a machine that is not the host cannot measure a heal at all: its before/after pair is 0 for a reason that has nothing to do with the pack");
        Check(!SupplyEfficiency.HealMeasurable(false, 5.0, 20.0) && !SupplyEfficiency.HealMeasurable(true, double.NaN, 20.0)
              && !SupplyEfficiency.HealMeasurable(true, 5.0, double.NaN) && !SupplyEfficiency.HealMeasurable(true, 5.0, -1.0),
            "and neither can a host whose plan or before-read failed, so no fabricated 0 or 100 enters the mean");
        Check(SupplyEfficiency.HealMeasurable(true, 5.0, 20.0) && SupplyEfficiency.HealMeasurable(true, 5.0, 0.0),
            "the host may measure a readable heal, including one into an empty pool (which is a real 100%)");

        // The use a machine would have written if it had trusted that read: a 0-point change out of a 5-point plan.
        // Nothing in the shipped path builds it, and the rule above is what stops it.
        Check(!SupplyEfficiency.HealMeasurable(false, 5.0, 20.0),
            "so the 0.0/5.0 sample a client's unchanged mirror would produce is never created");
    }

    // ---- 2. the disinfection give: pure rule replay (the wiring is proved on the built DLL) -------------
    //
    // The cases below drive the shipped `DisinfectionBracket` and the shipped pack ledger as they are. They are RULE
    // REPLAY, not a wiring proof, and they are labelled as such: a counter nobody ever writes to is not evidence that
    // nothing writes to it. The proof that the shipped `BeginDisinfection`/`EndDisinfection`, the installing
    // prefix/finalizer and the healer's guard cannot produce a sample is `DisinfectionWiringScenarios`, which reads
    // those method bodies out of the candidate DLL.

    // What the give really does, and all it still does: it publishes its own receiver's scope while the native call
    // runs and takes it back when it closes. These are the bracket's own answers (the shipped file), not a copy.
    private static void ADisinfectionGiveIsExactlyOnePublishedScope()
    {
        var bracket = new DisinfectionBracket();

        DisinfectionBracket.Frame self = bracket.Enter(Giver, null);
        Check(bracket.Inside(Giver) && ReferenceEquals(bracket.Top, self) && bracket.Depth == 1,
            "a give a player spends on himself publishes his own scope, and it is the only frame on this thread");
        Check(bracket.Release(self) && !bracket.Inside(Giver) && bracket.Depth == 0,
            "closing it takes that frame back, so no scope outlives the native call (1.19.75 wrote one sample here; the "
            + "DLL-level gate proves the shipped body has no call that could write one again)");

        DisinfectionBracket.Frame other = bracket.Enter(Patient, null);
        Check(bracket.Inside(Patient) && !bracket.Inside(Giver),
            "a give landed on a teammate keys the scope to that teammate and never to the giver");
        Check(bracket.Release(other) && bracket.Depth == 0 && !bracket.Inside(Patient),
            "and it is one frame again: the scope guards the call it brackets and nothing else");

        // A give whose receiver could not be named is still bracketed - the native call really ran - but its frame
        // answers for nobody, which is the shape the give takes when `PlayerAgent.Owner` is unreadable.
        DisinfectionBracket.Frame unnamed = bracket.Enter(0UL, null);
        Check(unnamed.Published && !bracket.Inside(0UL) && !bracket.Inside(Patient),
            "an unnameable give is bracketed and answers for nobody, so it can never filter somebody else's heal");
        Check(bracket.Release(unnamed) && bracket.Depth == 0,
            "and it closes like any other frame");
    }

    // Pure rule replay of the per-call average: the shipped `SupplyUse`/`ImpactCounters` turn one medical pack and one
    // ammunition pack into two samples and their mean. The third, 100% sample 1.19.75 added is worked through the same
    // shipped rule here, so the difference the deletion makes is on the record - the guarantee that no such sample can
    // be added is the DLL-level gate's, not this case's.
    private static void TwoPacksAreTwoSamplesWhateverTheirKind()
    {
        var row = new ImpactCounters();
        Use(20.0, 25.0, 5.0).Record(row);                    // one health pack: 100%
        var ammo = new SupplyUse();
        ammo.AddChange(100.0, 180.0, 180.0);                 // one ammo pack: 44.4%
        ammo.Record(row);
        double twoPacks = (1.0 + 80.0 / 180.0) / 2.0;
        Check(row.SupplyUses == 2 && Near(row.SupplyEfficiency, twoPacks),
            "a medical use and an ammunition use are two samples, and the mean is their per-call average");
        double withDisinfection = (1.0 + 80.0 / 180.0 + 1.0) / 3.0;
        Check(!Near(withDisinfection, twoPacks),
            "and the third 100% sample 1.19.75 wrote for a disinfection give would have moved that mean from "
            + twoPacks.ToString("0.####") + " to " + withDisinfection.ToString("0.####")
            + ": the deleted sample was not zero-weight in the average this row prints");
    }

    // The other half of the requirement, driven through the shipped `PackApplyLedger` - the counter the pack bracket
    // closes with: a disinfection give is handed to the exclusion counter, so the application window it arrived in
    // closes EMPTY. The receiver set is what decides `Packs`, and this give never enters it.
    private static void ADisinfectionGiveCannotBecomeAHealthPack()
    {
        var packs = new PackApplyLedger();
        PackBracket bracket = packs.Begin(Giver, false);
        packs.NoteExcludedGive(Patient, 0.2);
        PackApplyResult result = packs.End(bracket, null);
        Check(result.Outcome == PackApplyOutcome.Empty && result.Gives == 0 && packs.Packs == 0,
            "a disinfection give inside an application window is counted apart: the window stays empty and writes no pack");
        Check(packs.ExcludedGives == 1,
            "the exclusion is still one number in the ledger - diagnostic evidence, never a value in the efficiency average");
    }

    // Pure rule replay of the recovery: what the guard lets through is measured exactly as 1.19.75 measured it - the
    // plan is the decoded delta (`HealPlan`), the machine has to be the host whose write it is (`HealMeasurable`), and
    // the ratio is the production average. That the guard is still wired in front of this path is asserted on the built
    // DLL (`DisinfectionWiringScenarios`: `CaptureHealth` calls it, and `CompleteHealth` reads the mark before any
    // `Record`), not by re-implementing the guard here.
    private static void AHealAfterTheGiveIsMeasuredNormally()
    {
        double plan = SupplyEfficiency.HealPlan(5.0);
        Check(SupplyEfficiency.HealMeasurable(true, plan, 20.0),
            "a 25-point receiver at 20 with a 5-point plan is measurable on the host - the path a heal takes once the give is over");
        var row = new ImpactCounters();
        Check(Use(20.0, 25.0, plan).Record(row) && row.SupplyUses == 1 && Near(row.SupplyEfficiency, 1.0),
            "and it is one sample at 100%: the recovery the guard must not break, since the guard only ever answers inside the give");
        Check(!SupplyEfficiency.HealMeasurable(true, plan, double.NaN),
            "while a heal this machine cannot read still measures nothing, so the recovery never invents a sample either");
    }

    // ---- 3. the average is per call, whatever the kind --------------------------------------------------

    private static void MixedUsesAveragePerCall()
    {
        var row = new ImpactCounters();
        Use(20.0, 25.0, 5.0).Record(row);                                   // one full heal: 100%
        var ammo = new SupplyUse();
        ammo.AddChange(100.0, 180.0, 180.0);                                // one ammo pack: 44.4%
        ammo.Record(row);
        Check(row.SupplyUses == 2, "two packs of two kinds are two samples");
        Check(Near(row.SupplyEfficiency, (1.0 + 80.0 / 180.0) / 2.0),
            "and the mean is the per-call average of those two ratios, not a ratio of summed units - and no third kind is in it");
    }

    // ---- 4. wiring: the native callbacks have to reach these rules --------------------------------------

    private static void TheRulesAreWiredIntoTheNativeCallbacks()
    {
        string root = SourceRoot();
        Check(root != null, "the production sources are locatable from this test's output folder");
        if (root == null) return;
        string tracker = Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));
        string hooks = Code(File.ReadAllText(Path.Combine(root, "SupplyPatches.cs")));
        string packHooks = Code(File.ReadAllText(Path.Combine(root, "PackApplicationPatches.cs")));
        string rule = Code(File.ReadAllText(Path.Combine(root, "SupplyEfficiency.cs")));

        // The health side: the native decode is the receiver's, and only the host measures. Untouched by 1.19.76.
        Check(tracker.Contains("double intended = SupplyEfficiency.HealPlan(data.health.Get(receiver.HealthMax));"),
            "the heal is decoded with the receiver's own HealthMax - the same `Get(max)` the native body calls - and through the tested rule");
        Check(!tracker.Contains("data.health.Get(1f)") && !tracker.Contains("data.health.Get(100f)"),
            "neither the share-times-max form nor the hard-coded 100-unit decode is left: the plan is the decoded delta itself");
        Check(tracker.Contains("if (!SupplyEfficiency.HealMeasurable(SNet.IsMaster, intended, before))")
              && tracker.Contains("\"health-not-authoritative\""),
            "a machine that is not the host takes no sample at all - the native write is the host's, so a 0% there would be fabricated");
        Check(!tracker.Contains("HealPlan(amountRel") && !tracker.Contains("HealPlan(share")
              && !tracker.Contains("HealPlan(receiver.HealthMax"),
            "the plan comes from the decoded delta, not from the giver's relative `GiveHealth` argument and not from a bare maximum");

        // The disinfection side, 1.19.76: the give publishes a scope and nothing else. Every line that could write a
        // sample for it is gone, so a later edit that puts one back fails here as well as in `Verify.ps1`.
        Check(!tracker.Contains("DisinfectionApplication") && !tracker.Contains("DisinfectionPlan")
              && !tracker.Contains("SupplyEfficiency.Removed") && !tracker.Contains(".Infection"),
            "nothing reads the receiver's infection any more: the plan/delivery rules and the application object are gone from the tracker");
        Check(!tracker.Contains("Record(scope.Giver, use, \"disinfection\")") && !tracker.Contains("use.AddChange(0.0"),
            "and no sample is written for a give: no `Record` on the giver's row, no zero-before/removed-after change, and no `disinfection` supply kind");
        Check(tracker.Contains("internal static DisinfectionScope BeginDisinfection(PlayerAgent receiver)")
              && tracker.Contains("scope.Receiver = receiver.Owner;")
              && tracker.Contains("scope.Slot = Brackets.Enter(scope.Receiver != null ? scope.Receiver.Lookup : 0UL, null);"),
            "the give still publishes its scope, and only after the one read it needs - the receiver the guard answers for");
        Check(tracker.Contains("internal static void EndDisinfection(DisinfectionScope scope)")
              && tracker.Contains("if (bracket != null) bracket.Release(scope.Slot);"),
            "and the finalizer only pops that give's own frame: nothing is measured, credited or left pending there");
        Check(tracker.Contains("if (IsDisinfectionGive(receiverOwner)) return new HealthChange { Disinfection = true };")
              && tracker.Contains("if (change.Disinfection)"),
            "the guard is still consulted on both halves of the heal, so a heal inside a give is neither measured nor claimed as a pack");
        Check(tracker.Contains("Packs.NoteExcludedGive(receiverOwner.Lookup, amountRel);"),
            "and a heal inside a give is still counted as an excluded give - a ledger number, never an efficiency sample");

        // The hooks: one attribute patch for the heal, and the give's scope on the named-slot installer.
        Check(hooks.Contains("nameof(Dam_PlayerDamageBase.ReceiveAddHealth)") && hooks.Contains("SupplyTracker.CaptureHealth(")
              && hooks.Contains("SupplyTracker.CompleteHealth("),
            "the heal is measured around `ReceiveAddHealth`, the write itself");
        Check(packHooks.Contains("nameof(PlayerAgent.GiveDisinfection)")
              && packHooks.Contains("__state = SupplyTracker.BeginDisinfection(__instance);")
              && packHooks.Contains("SupplyTracker.EndDisinfection(__state);")
              && packHooks.Contains("nameof(DisinfectionFinalizer)"),
            "the disinfection give is still bracketed by the pack application installer, through that installer's named slots");
        Check(!hooks.Contains("nameof(PlayerAgent.GiveDisinfection)") && !hooks.Contains("SupplyDisinfectionGivePatch")
              && !hooks.Contains("nameof(Dam_PlayerDamageBase.ReceiveModifyInfection)"),
            "no second attribute patch rides on `GiveDisinfection`, and the network callback no local give reaches is not patched either");
        Check(!packHooks.Contains("pInfection") && !hooks.Contains("pInfection"),
            "neither hook builds, decodes or writes a packet: every read is an argument or a field the call is already inside");

        // The rules themselves: the medical half stays, the disinfection half is gone.
        Check(rule.Contains("public static double HealPlan(double decodedDelta)")
              && rule.Contains("public static bool HealMeasurable(bool authoritative, double plan, double before)"),
            "the rules these scenarios drive are the shipped ones, not a copy");
        Check(!rule.Contains("DisinfectionPlan") && !rule.Contains("Removed(") && !rule.Contains("DisinfectionApplication")
              && !rule.Contains("Tolerance"),
            "and no disinfection rule is left in the shipped rule file: there is no function that could turn an infection removal into a ratio");
        Check(!rule.Contains("health.Set(") && !rule.Contains("ModifyInfection(") && !rule.Contains("GiveDisinfection("),
            "and nothing in the rules calls into the game at all: they are plain numbers, so the shipped path is the tested path");
    }

    // ---- helpers -----------------------------------------------------------------------------------------

    private static Action<bool, string> _check;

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
