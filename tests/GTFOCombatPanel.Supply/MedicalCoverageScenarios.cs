using System;
using System.Collections.Generic;
using System.IO;
using HawChow.GTFOCombatPanel;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// 1.19.74: the recorded Survival run of 2026-12-03 16:58 (host, three bots, no client at all) put
// `88.9% / 1 / 0 / ?` beside a bot called Hackett and `25.0% / 2 / 0 / ?` beside the host's own seat, while the two
// bots that did receive a pack read `2` and `1` as known figures. That machine was the host, it opened every pack of
// the run inside its own bracket (`ResourcePackFirstPerson.ApplyPack` for its seat, `ApplyPackBot` for every bot it
// simulates), and it had counted those two rows none - so the `?` was an absence printed where the count was known.
// 1.19.41-1.19.73 set the row's `SelfMedicalKnown` only inside the credit itself, so the flag answered "was this row
// credited" instead of "is this figure the whole count".
//
// The review of the 1.19.74 candidate then found four ways the answer could still be claimed where it was not known,
// and this scenario is the regression cover for all four - each one driven through the shipped objects, never a copy:
//
//   the run's edge      a reset raised from `InLevel` (a mod loaded mid-run) is not the beginning of the run;
//   the roster          "read once, and never saw another machine's seat" is not "the roster was closed the whole run";
//   an interrupted pack a native throw in `PackApplyLedger.End` is an application the run cannot account for;
//   an unread give      a give whose receiver or amount could not be read is not nothing either;
//   the diagnostic      one line per change of answer, with the reason in the key, and one line when the run settles.
//
// It drives the same path the game drives: `MedicalRunAnchor` (begin / frame / roster / freeze) -> `PackApplyLedger` ->
// `MedicalPackCredit` -> `MedicalCoverage.Complete` -> `ImpactCounters.SetMedicalCoverage` -> `CombatStrings.SupplyCell`.
// The wiring that binds these to the native roster is asserted as source shape at the end, because `SupplyTracker`
// binds native types and cannot be linked here.
internal static class MedicalCoverageScenarios
{
    // The recorded run's four seats: the host's own, and the three bots it simulates.
    private const ulong Host = 0x11UL;
    private const ulong Dauda = 0x21UL;
    private const ulong Bishop = 0x22UL;
    private const ulong Hackett = 0x23UL;

    // A mutation of one fact of a run, by reference: a struct copy would have swallowed the change and left the
    // "refused" assertion passing on a complete run.
    private delegate void Refusal(ref MedicalCoverageFacts facts);

    internal static void Run(Action<bool, string> check)
    {
        TheRecordedRunIsCountedAndItsZeroesAreCounted(check);
        ALostRunCanNoLongerClaimItsZeroes(check);
        TheRunMustBeginOnItsOwnGeneration(check);
        ALostAuthorityRefusesTheRestOfTheRun(check);
        TheRosterIsMonotoneAndNotAssumed(check);
        AnInterruptedApplicationIsNotNothing(check);
        AnUnreadableGiveIsNotNothing(check);
        ALegalTreatmentIsNeverAPack(check);
        TheSettlementKeepsTheAnswerItSettledWith(check);
        EveryFactOfTheRuleRefusesOnItsOwn(check);
        TheWiring(check);
    }

    // The recorded failure, end to end: the host began on its own generation, it read a roster of one local seat and
    // three bots, and it bracketed three applications - two that healed Dauda, one that healed Bishop. The two rows it
    // healed keep 2 and 1; the two rows it never healed print the counted zeros they earned instead of `?`.
    private static void TheRecordedRunIsCountedAndItsZeroesAreCounted(Action<bool, string> check)
    {
        Trial run = Trial.Started();
        run.Rows[Hackett].CreditSelfSupply(SupplyPackKind.Ammo);
        run.Rows[Host].CreditSelfSupply(SupplyPackKind.Ammo);
        run.Rows[Host].CreditSelfSupply(SupplyPackKind.Ammo);
        run.Apply(Host, false, null, Dauda);
        run.Apply(Host, false, null, Dauda);
        run.Apply(Host, true, null, Bishop);

        MedicalCoverageFacts facts = run.Facts(true);
        check(MedicalCoverage.Complete(facts) && MedicalCoverage.Describe(facts) == "complete",
            "the recorded run is the covered case: anchored on its own generation, host throughout, a roster of this seat and three bots, every application and give bracketed here: " + MedicalCoverage.Describe(facts));
        check(run.Packs.Packs == 3 && run.Packs.UnobservedGives == 0 && run.Packs.InvalidBrackets == 0,
            "three applications were three packs and nothing was lost on the way (packs=" + run.Packs.Packs
            + ", invalid=" + run.Packs.InvalidBrackets + ", unobserved=" + run.Packs.UnobservedGives + ")");

        check(Cell(run, Hackett) == "88.9% / 1 / 0 / ?",
            "before the coverage is asked, the recorded row is the cell 1.19.73 shipped: " + Cell(run, Hackett));
        check(Cell(run, Host) == "88.9% / 2 / 0 / ?",
            "and the host's own seat reads as it was recorded: " + Cell(run, Host));

        run.Refresh(true);
        check(Cell(run, Dauda) == "88.9% / 0 / 0 / 2" && Cell(run, Bishop) == "88.9% / 0 / 0 / 1",
            "the two rows really healed keep their proven figures, unchanged and still known: " + Cell(run, Dauda)
            + " / " + Cell(run, Bishop));
        check(Cell(run, Hackett) == "88.9% / 1 / 0 / 0",
            "the row the machine counted no pack for prints its counted zero, not the absence: " + Cell(run, Hackett));
        check(Cell(run, Host) == "88.9% / 2 / 0 / 0",
            "and so does the host's own seat: " + Cell(run, Host));
        check(run.Rows[Hackett].SelfMedicalUses == 0 && run.Rows[Host].SelfMedicalUses == 0,
            "without inventing a pack for either of them: the figures are the zeroes this machine counted");
    }

    // Every way the recorded run can stop being covered, with the proven positives kept: Dauda 2 and Bishop 1 stay,
    // and the row this machine never healed goes back to `?` because its zero is no longer a count.
    private static void ALostRunCanNoLongerClaimItsZeroes(Action<bool, string> check)
    {
        Trial run = Trial.Started();
        run.Rows[Hackett].CreditSelfSupply(SupplyPackKind.Ammo);
        run.Apply(Host, false, null, Dauda);
        run.Apply(Host, false, null, Dauda);
        run.Apply(Host, true, null, Bishop);
        run.Refresh(true);
        check(Cell(run, Hackett) == "88.9% / 1 / 0 / 0",
            "the covered run prints its counted zero first: " + Cell(run, Hackett));

        // A seat from another machine arrives mid-run: its packs were opened there.
        run.Anchor.NoteRosterRead(5, true, false);
        run.Refresh(true);
        check(!run.Rows[Hackett].SelfMedicalKnown && Cell(run, Hackett) == "88.9% / 1 / 0 / ?",
            "one refusal is enough to put the `?` back: " + Cell(run, Hackett));
        check(Cell(run, Dauda) == "88.9% / 0 / 0 / 2" && Cell(run, Bishop) == "88.9% / 0 / 0 / 1",
            "while the rows this machine really credited keep their packs, because coverage is never the only evidence");
    }

    // A mod loaded into a level already running: `ExpeditionLifecycle.ShouldReset` raises the reset from `InLevel`, and
    // that is not the beginning of the run. The half-run machine may report what it saw and never the whole run.
    private static void TheRunMustBeginOnItsOwnGeneration(Action<bool, string> check)
    {
        Trial run = new Trial();
        run.Rows[Hackett].CreditSelfSupply(SupplyPackKind.Ammo);
        run.Anchor.Begin(true, fromGenerating: false);
        run.Anchor.NoteFrame(true);
        run.Anchor.NoteRosterRead(4, false, false);
        run.Apply(Host, false, null, Dauda);

        MedicalCoverageFacts facts = run.Facts(true);
        check(!facts.Anchored && !MedicalCoverage.Complete(facts) && MedicalCoverage.Reason(facts) == "run-not-anchored",
            "a run whose reset edge was `InLevel` is not anchored, however complete its own observation looks: "
            + MedicalCoverage.Describe(facts));
        run.Refresh(true);
        check(Cell(run, Hackett) == "88.9% / 1 / 0 / ?",
            "so a row it never healed keeps the absence: " + Cell(run, Hackett));
        check(Cell(run, Dauda) == "88.9% / 0 / 0 / 1",
            "and the pack it did prove is still written, because a credit is never withdrawn: " + Cell(run, Dauda));
    }

    // Host migration: this machine was the host when the run began and stopped being it inside the run. The
    // applications of the first half were bracketed on the other machine, so the count is short by them.
    private static void ALostAuthorityRefusesTheRestOfTheRun(Action<bool, string> check)
    {
        Trial run = Trial.Started();
        run.Anchor.NoteFrame(false);
        MedicalCoverageFacts migrated = run.Facts(false);
        check(migrated.Anchored && !migrated.WholeRun && MedicalCoverage.Reason(migrated) == "host-gap",
            "losing the authority inside the run is permanent for that run: " + MedicalCoverage.Describe(migrated));

        // Even holding the authority again afterwards does not restore it: the applications in the gap are gone.
        run.Anchor.NoteFrame(true);
        MedicalCoverageFacts recovered = run.Facts(true);
        check(!MedicalCoverage.Complete(recovered) && MedicalCoverage.Reason(recovered) == "host-gap",
            "and the authority coming back later does not un-lose the applications that ran elsewhere: "
            + MedicalCoverage.Describe(recovered));
    }

    // The roster is three-valued, not a boolean: a level that has not opened its slots yet claims nothing and locks
    // nothing, while a roster that named a player and then stopped is a gap that stays a gap.
    private static void TheRosterIsMonotoneAndNotAssumed(Action<bool, string> check)
    {
        Trial quiet = new Trial();
        quiet.Anchor.Begin(true, fromGenerating: true);
        quiet.Anchor.NoteFrame(true);
        quiet.Anchor.NoteRosterRead(0, false, false);
        MedicalCoverageFacts unread = quiet.Facts(true);
        check(unread.Roster == MedicalRosterEvidence.NeverRead && MedicalCoverage.Reason(unread) == "roster-unread",
            "a roster the level has not opened yet gives no answer and is not counted as a gap: " + MedicalCoverage.Describe(unread));

        // ... and it is not a lock: the read that opens a moment later still lets the run be covered.
        quiet.Anchor.NoteRosterRead(4, false, false);
        check(MedicalCoverage.Complete(quiet.Facts(true)),
            "so the first frames of a run do not cost it its coverage - a sample is never locked out by a read that was not due");

        // A completed read, then a roster that names nobody: the read was lost, and a later full read cannot undo it.
        Trial lost = Trial.Started();
        lost.Anchor.NoteRosterRead(0, false, false);
        check(lost.Anchor.Roster == MedicalRosterEvidence.Gap && MedicalCoverage.Reason(lost.Facts(true)) == "roster-gap",
            "a roster that named this seat and three bots and then named nobody is an observation gap: " + MedicalCoverage.Describe(lost.Facts(true)));
        lost.Anchor.NoteRosterRead(4, false, false);
        check(lost.Anchor.Roster == MedicalRosterEvidence.Gap && !MedicalCoverage.Complete(lost.Facts(true)),
            "and one recovered frame afterwards does not make it globally known again: " + MedicalCoverage.Describe(lost.Facts(true)));

        // An occupied seat nobody can name is an unknown occupancy, not a legal empty seat.
        Trial unnamed = Trial.Started();
        unnamed.Anchor.NoteRosterRead(4, false, true);
        check(unnamed.Anchor.Roster == MedicalRosterEvidence.Gap && !MedicalCoverage.Complete(unnamed.Facts(true)),
            "an occupied seat that cannot be named refuses the run rather than being read as an empty one: "
            + MedicalCoverage.Describe(unnamed.Facts(true)));

        // A read that threw is a gap, and it stays one.
        Trial threw = Trial.Started();
        threw.Anchor.NoteRosterGap();
        threw.Anchor.NoteRosterRead(4, false, false);
        check(threw.Anchor.Roster == MedicalRosterEvidence.Gap && !MedicalCoverage.Complete(threw.Facts(true)),
            "a roster read that threw is a gap that a later successful read cannot close: "
            + MedicalCoverage.Describe(threw.Facts(true)));

        // A seat from another machine is the refusal the recorded run did not have.
        Trial remote = Trial.Started();
        remote.Anchor.NoteRosterRead(4, false, false);
        remote.Anchor.NoteRosterRead(4, true, false);
        check(remote.Anchor.Roster == MedicalRosterEvidence.RemoteSeatSeen && MedicalCoverage.Reason(remote.Facts(true)) == "remote-seat",
            "one seat belonging to another machine refuses the run for its whole length: " + MedicalCoverage.Describe(remote.Facts(true)));

        // The run's own clear empties the evidence with it, so the next expedition starts with none.
        remote.Anchor.Clear();
        check(remote.Anchor.Roster == MedicalRosterEvidence.NeverRead && !remote.Anchor.Frozen && !remote.Anchor.Anchored,
            "and the run's own clear empties the roster evidence with it, so the next expedition starts with none");
    }

    // `PackApplyLedger.End(bracket, error)` used to set `Invalid` and count nothing, so an application whose native call
    // threw was neither a pack nor a lost pack. It is a lost application now, and the run may no longer claim its zero.
    private static void AnInterruptedApplicationIsNotNothing(Action<bool, string> check)
    {
        Trial run = Trial.Started();
        run.Rows[Hackett].CreditSelfSupply(SupplyPackKind.Ammo);
        PackApplyResult thrown = run.Apply(Host, false, new InvalidOperationException("native apply threw"), Dauda);
        check(thrown.Outcome == PackApplyOutcome.Invalid && run.Packs.InterruptedBrackets == 1
              && run.Packs.InvalidBrackets == 1 && run.Packs.Packs == 0,
            "an application whose native call threw is invalid, is not a pack, and is counted as an interrupted application (it used to be counted nowhere): interrupted="
            + run.Packs.InterruptedBrackets + ", packs=" + run.Packs.Packs);
        MedicalCoverageFacts facts = run.Facts(true);
        check(!MedicalCoverage.Complete(facts) && MedicalCoverage.Reason(facts) == "interrupted-applications",
            "so the run that holds one cannot call its medical zero a counted zero: " + MedicalCoverage.Describe(facts));
        run.Refresh(true);
        check(Cell(run, Hackett) == "88.9% / 1 / 0 / ?",
            "the row it never healed keeps `?`: " + Cell(run, Hackett));

        // An application whose user could not be read is the other invalid kind, counted apart from this one.
        PackBracket unowned = run.Packs.Begin(0UL, true);
        run.Packs.NoteGive(unowned, Dauda, 0.2);
        run.Packs.End(unowned, null);
        check(run.Packs.UnownedBrackets == 1 && run.Packs.InterruptedBrackets == 1 && run.Packs.InvalidBrackets == 2,
            "an application whose user could not be read and one that was interrupted are both invalid and both counted apart: unowned="
            + run.Packs.UnownedBrackets + ", interrupted=" + run.Packs.InterruptedBrackets);
    }

    // `NoteHealthGive` dropped a give whose receiver could not be read and swallowed an exception. Both are gives this
    // machine saw inside an open bracket and cannot account for, so neither may be silent.
    private static void AnUnreadableGiveIsNotNothing(Action<bool, string> check)
    {
        Trial run = Trial.Started();
        PackBracket bracket = run.Packs.Begin(Host, false);
        check(!run.Packs.NoteGive(bracket, 0UL, 0.2) && !run.Packs.NoteGive(bracket, Dauda, double.NaN),
            "a give that names no receiver and a give whose amount is not a finite fraction are both refused");
        check(bracket.Unobserved == 2 && run.Packs.UnobservedGives == 2,
            "and both are counted as unobserved gives, on the bracket and over the run (they used to be dropped silently)");
        run.Packs.End(bracket, null);
        MedicalCoverageFacts facts = run.Facts(true);
        check(!MedicalCoverage.Complete(facts) && MedicalCoverage.Reason(facts) == "unobserved-gives",
            "so a bracket the hook could not read refuses the column instead of leaving it looking complete: "
            + MedicalCoverage.Describe(facts));
        check(run.Packs.Packs == 0 && run.Packs.EmptyBrackets == 1,
            "and no pack is invented out of it: the bracket is empty");
    }

    // A syringe, another mod's heal and a disinfection pack are not a known lost pack. They are measured, reported and
    // never counted - and they do not take a counted zero away either, which is what a naive "any heal without a
    // bracket refuses the run" rule would do to every run that used a syringe.
    private static void ALegalTreatmentIsNeverAPack(Action<bool, string> check)
    {
        Trial run = Trial.Started();
        run.Rows[Dauda].CreditSelfSupply(SupplyPackKind.Ammo);
        run.Packs.NoteUnbracketedGive(Dauda, 0.35);      // a syringe
        run.Packs.NoteExcludedGive(Dauda, 0.2);          // disinfection: the same slot, not a pack
        run.Apply(Host, false, null, Bishop);

        MedicalCoverageFacts facts = run.Facts(true);
        check(run.Packs.Packs == 1 && run.Packs.UnbracketedGives == 1 && run.Packs.ExcludedGives == 1,
            "the legal treatment is measured as a heal and an exclusion, and only the bracketed application is a pack: packs="
            + run.Packs.Packs + ", unbracketed=" + run.Packs.UnbracketedGives + ", excluded=" + run.Packs.ExcludedGives);
        check(facts.UnclaimedGives == 1 && MedicalCoverage.Complete(facts),
            "and it is a diagnostic, not a refusal: an unbracketed heal is not a known lost pack (" + MedicalCoverage.Describe(facts) + ")");
        check(Cell(run, Dauda) == "88.9% / 1 / 0 / ?",
            "before the coverage is asked, the treated row is the cell 1.19.73 shipped: " + Cell(run, Dauda));

        run.Refresh(true);
        check(Cell(run, Dauda) == "88.9% / 1 / 0 / 0" && run.Rows[Dauda].SelfMedicalUses == 0,
            "a syringe and a disinfection pack are not a health pack, and they do not take the counted zero away: " + Cell(run, Dauda));
        check(Cell(run, Bishop) == "88.9% / 0 / 0 / 1",
            "and the row the pack really healed keeps its one pack: " + Cell(run, Bishop));
    }

    // The settlement writes the run's answer down for good: the lobby authority of the next screen is not evidence
    // about the expedition that just ended.
    private static void TheSettlementKeepsTheAnswerItSettledWith(Action<bool, string> check)
    {
        Trial run = Trial.Started();
        run.Apply(Host, false, null, Dauda);
        MedicalCoverageFacts settled = run.Facts(true);
        run.Anchor.Freeze(settled);

        // After the results screen: another machine is the host of the lobby now, and a seat has joined it.
        run.Anchor.NoteFrame(false);
        run.Anchor.NoteRosterRead(5, true, false);
        MedicalCoverageFacts after = run.Facts(false);
        check(run.Anchor.Frozen && after.Authority == settled.Authority && after.WholeRun == settled.WholeRun
              && after.Roster == settled.Roster && MedicalCoverage.Complete(after),
            "the settled run keeps the facts it settled with, whatever the lobby says afterwards: " + MedicalCoverage.Describe(after));
        check(after.UnownedApplications == settled.UnownedApplications && after.UnclaimedGives == settled.UnclaimedGives,
            "counters included: a lobby cannot add to, or take away from, an expedition that is over");

        Trial next = new Trial();
        next.Anchor.Begin(true, fromGenerating: true);
        check(!next.Anchor.Frozen && next.Anchor.Roster == MedicalRosterEvidence.NeverRead,
            "and the next expedition begins with its own empty anchor, not with the frozen answer of the last one");
    }

    // Every fact of the rule, refused one at a time: each is a way the count could be short, so none is implied by a
    // bot in the roster, by a resolved contract, or by a machine that happens to be the host right now.
    private static void EveryFactOfTheRuleRefusesOnItsOwn(Action<bool, string> check)
    {
        MedicalRunAnchor anchor = new MedicalRunAnchor();
        anchor.Begin(true, fromGenerating: true);
        anchor.NoteFrame(true);
        anchor.NoteRosterRead(4, false, false);
        MedicalCoverageFacts complete = anchor.Facts(true, true, true, true, 0, 0, 0, 0, 0, 0);
        check(MedicalCoverage.Complete(complete) && MedicalCoverage.Describe(complete) == "complete",
            "a host that began on its own generation, ran every application of the run, with no other machine's seat and nothing lost, has complete medical coverage");

        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.Authority = false, "not-the-host",
            "a client's own row is written from packs other machines opened, so it never claims a counted zero");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.WholeRun = false, "host-gap",
            "a machine that became the host mid-run never saw the applications of the run it inherited");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => { f.Anchored = false; f.WholeRun = false; }, "run-not-anchored",
            "and a machine that walked into a running level has no claim on the run at all");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.Roster = MedicalRosterEvidence.RemoteSeatSeen, "remote-seat",
            "a seat from another machine opens its packs there, so no row's zero is complete while that seat exists");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.Roster = MedicalRosterEvidence.NeverRead, "roster-unread",
            "and a roster this machine never read is not a roster it closed");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.Roster = MedicalRosterEvidence.Gap, "roster-gap",
            "and one lost read inside the run is a gap the run cannot close again");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.HumanApplication = false, "human-apply-missing",
            "a missing `ApplyPack` cannot claim the column");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.BotApplication = false, "bot-apply-missing",
            "and neither can a missing `ApplyPackBot`, which is the entry point every bot's pack travels");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.HealthGive = false, "health-give-missing",
            "and a missing `GiveHealth` leaves every bracket empty for the wrong reason");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.UnownedApplications = 1, "unowned-applications",
            "an application whose user could not be read is credited to no row, so a zero is no longer a count");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.InterruptedApplications = 1, "interrupted-applications",
            "an application whose native call threw may have consumed the item, so its zero is no longer a count");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.ReassignedGives = 1, "reassigned-gives",
            "a give that named somebody other than the pack's user is a give this count does not hold");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.UnobservedGives = 1, "unobserved-gives",
            "a give inside a bracket that could not be read is a give this count does not hold");
        Refuses(check, complete, (ref MedicalCoverageFacts f) => f.SkippedReceivers = 1, "skipped-receivers",
            "a proven receiver whose row this machine could not write is one pack short");

        // The one fact that is *not* a refusal: a giver-sourced heal with no bracket is a syringe, another mod or a
        // direct heal far more often than it is a pack, and saying so must not change the answer.
        MedicalCoverageFacts unclaimed = complete;
        unclaimed.UnclaimedGives = 7;
        check(MedicalCoverage.Complete(unclaimed) && MedicalCoverage.Reason(unclaimed) == "complete"
              && MedicalCoverage.Describe(unclaimed) == "complete",
            "a giver-sourced heal no bracket of this machine claimed is a diagnostic, never a refusal: guessing a pack out of one is the 1319-uses defect");
    }

    // The wiring. The rule is worth nothing unless the frame asks it, the run latches it, and the rows take its answer.
    private static void TheWiring(Action<bool, string> check)
    {
        string root = SourceRoot();
        if (root == null) return;
        string tracker = Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));
        string runtime = Code(File.ReadAllText(Path.GetFullPath(Path.Combine(root, "..", "core", "HawCore", "Modules", "CombatSharing", "CombatSharingRuntime.cs"))));
        string counters = Code(File.ReadAllText(Path.Combine(root, "ImpactMetrics.cs")));
        string coverage = Code(File.ReadAllText(Path.Combine(root, "MedicalCoverage.cs")));
        string combat = Code(File.ReadAllText(Path.Combine(root, "CombatTracker.cs")));
        string packs = Code(File.ReadAllText(Path.Combine(root, "PackApplication.cs")));

        check(coverage.Contains("facts.Authority && facts.WholeRun && facts.Roster == MedicalRosterEvidence.AllSeatsAccounted"),
            "the rule requires the whole run and a roster whose every occupied seat is accounted for - not a boolean 'no remote seat was seen once'");
        check(coverage.Contains("&& facts.UnownedApplications == 0 && facts.InterruptedApplications == 0")
              && coverage.Contains("&& facts.ReassignedGives == 0 && facts.UnobservedGives == 0")
              && coverage.Contains("&& facts.SkippedReceivers == 0;"),
            "and it refuses on all five lost facts, the interrupted application and the unread give included");
        check(!coverage.Contains("facts.UnclaimedGives == 0"),
            "while an unbracketed heal stays a diagnostic and never refuses the column");
        check(coverage.Contains("public void NoteRosterRead(int namedSeats, bool remoteSeat, bool unknownSeat)")
              && coverage.Contains("if (namedSeats == 0)") && coverage.Contains("Merge(MedicalRosterEvidence.Gap);"),
            "the roster state machine is the pure anchor's, so the game and this suite drive one implementation");
        check(coverage.Contains("public void Freeze(MedicalCoverageFacts facts)") && coverage.Contains("if (_frozen) return _settled;"),
            "and the settlement freeze is the anchor's too");

        check(tracker.Contains("private static readonly MedicalRunAnchor Anchor = new MedicalRunAnchor();"),
            "the tracker holds one anchor per run");
        check(tracker.Contains("internal static void BeginMedicalRun(bool isMaster, bool fromGenerating)")
              && tracker.Contains("Anchor.Begin(isMaster, fromGenerating);")
              && tracker.Contains("VerifyAmmoToolHooks();"),
            "the run's edge starts the anchor and is the one low-frequency place the ammo/tool hook proof is verified");
        check(combat.Contains("SupplyTracker.BeginMedicalRun(SNet.IsMaster, state == eGameStateName.Generating);"),
            "and that edge reads `Generating` the way `Spawns.Begin` does, so a mod loaded mid-run is never anchored to the run");
        check(tracker.Contains("Anchor.NoteFrame(master);") && tracker.Contains("ReadRosterEvidence();"),
            "every in-level frame hands in the authority and one roster read");
        check(tracker.Contains("if (owner.Lookup == 0UL) { unknown = true; continue; }")
              && tracker.Contains("if (owner.IsLocal || owner.IsBot) { named++; continue; }"),
            "an occupied seat nobody can name is unknown occupancy, and only this seat or a simulated bot is accounted for");
        check(tracker.Contains("Anchor.NoteRosterRead(named, remote, unknown);"),
            "the read is classified by the anchor, so the merging stays monotone");
        check(tracker.Contains("Anchor.NoteRosterGap();"),
            "a read that threw is a gap, not an assumption");
        check(tracker.Contains("if (Anchor.Frozen) return Anchor.Settled;") && tracker.Contains("Anchor.Freeze(facts);"),
            "the settled run's facts are returned instead of a live read");
        check(tracker.Contains("Packs.UnownedBrackets,") && tracker.Contains("Packs.InterruptedBrackets,")
              && tracker.Contains("Packs.MismatchedGives,") && tracker.Contains("Packs.UnobservedGives,")
              && tracker.Contains("Credit.Skipped,") && tracker.Contains("Packs.UnbracketedGives);"),
            "every fact of the rule is read off the ledger that observed it");
        check(tracker.Contains("PackApplicationPatches.HumanApplyInstalled,")
              && tracker.Contains("PackApplicationPatches.BotApplyInstalled,")
              && tracker.Contains("PackApplicationPatches.HealthGiveInstalled,"),
            "and the three entry points off the install result");
        check(tracker.Contains("Packs.NoteUnobservedGive();") && packs.Contains("public void NoteUnobservedGive() { _unobservedGives++; }"),
            "a give the hook could not read is counted, not dropped");

        check(tracker.Contains("if (!_coverageLoggedAny || covered != _coverageLoggedCovered")
              && tracker.Contains("Note(\"medical-coverage-refused-\" + reason,"),
            "the refusal is one line per change of answer, keyed on the reason, so no string is built on an unchanged frame");
        check(tracker.Contains("if (Anchor.Frozen && !_coverageFinalLogged)") && tracker.Contains("Note(\"medical-coverage-final\","),
            "and the run writes one final line when it settles, so the reason survives the frame that flipped");

        check(packs.Contains("if (error != null) { tally.InterruptedBrackets++; result.Outcome = PackApplyOutcome.Invalid; return result; }"),
            "`End` counts an application whose native call threw as invalid instead of counting nothing");
        check(packs.Contains("tally.UnreadableBrackets++")
              && packs.Contains("public long InvalidBrackets { get { return UnownedBrackets + InterruptedBrackets; } }"),
            "and the two invalid kinds stay counted apart while the aggregate stays the fact the rule reads");

        check(tracker.Contains("bool covered = MedicalCoverage.Complete(facts);") && tracker.Contains("player?.Impact?.SetMedicalCoverage(covered);"),
            "the production refresh asks the pure rule and writes its answer onto every row this machine holds");
        int refresh = runtime.IndexOf("SupplyTracker.RefreshMedicalCoverage();", StringComparison.Ordinal);
        check(refresh >= 0 && refresh < runtime.IndexOf("CombatTracker.ObserveState(state);", StringComparison.Ordinal),
            "the sharing runtime calls it before `ObserveState` snapshots the settlement rows, so the page and the HUD read one answer");
        check(refresh >= 0 && refresh == runtime.LastIndexOf("SupplyTracker.RefreshMedicalCoverage();", StringComparison.Ordinal),
            "once per frame, like the remote ledger's own flush beside it");
        check(counters.Contains("public void SetMedicalCoverage(bool covered) { SelfMedicalComplete = covered; SelfMedicalKnown = SelfMedicalCredited || covered; }"),
            "the answer is the sticky credit or this frame's coverage, so a credited row is never withdrawn by a refresh");
        check(!tracker.Contains("IsBot) return true") && !coverage.Contains("IsBot"),
            "and no rule anywhere reads 'there is a bot, so the figure is known'");
    }

    // One run: the anchor, the ledgers and the four rows of the recorded expedition, driven exactly as the game drives
    // them. The candidate rule is the production one - a row exists and still belongs to a slotted player.
    private sealed class Trial
    {
        internal readonly MedicalRunAnchor Anchor = new MedicalRunAnchor();
        internal readonly PackApplyLedger Packs = new PackApplyLedger();
        internal readonly MedicalPackCredit Credit = new MedicalPackCredit();
        internal readonly Dictionary<ulong, ImpactCounters> Rows = new Dictionary<ulong, ImpactCounters>();

        internal Trial()
        {
            foreach (ulong lookup in new[] { Host, Dauda, Bishop, Hackett }) Rows[lookup] = new ImpactCounters();
        }

        // The recorded run's beginning: the host waited for the level, and its first roster read is its own seat plus
        // the three bots it simulates.
        internal static Trial Started()
        {
            var run = new Trial();
            run.Anchor.Begin(true, fromGenerating: true);
            run.Anchor.NoteFrame(true);
            run.Anchor.NoteRosterRead(4, false, false);
            return run;
        }

        // The production assembly of the facts: the same argument list `SupplyTracker.CoverageFacts` hands in.
        internal MedicalCoverageFacts Facts(bool isMaster)
            => Anchor.Facts(isMaster, true, true, true,
                Packs.UnownedBrackets, Packs.InterruptedBrackets, Packs.MismatchedGives, Packs.UnobservedGives,
                Credit.Skipped, Packs.UnbracketedGives);

        internal void Refresh(bool isMaster)
        {
            bool covered = MedicalCoverage.Complete(Facts(isMaster));
            foreach (ImpactCounters row in Rows.Values) row.SetMedicalCoverage(covered);
        }

        internal PackApplyResult Apply(ulong owner, bool bot, Exception error, params ulong[] receivers)
        {
            PackBracket bracket = Packs.Begin(owner, bot);
            foreach (ulong receiver in receivers) Packs.NoteGive(bracket, receiver, 0.2);
            PackApplyResult result = Packs.End(bracket, error);
            Credit.Apply(result, Candidate);
            return result;
        }

        private MedicalRowCandidate Candidate(ulong lookup)
        {
            return Rows.TryGetValue(lookup, out ImpactCounters row)
                ? new MedicalRowCandidate { Known = true, InSlot = true, Row = row }
                : default(MedicalRowCandidate);
        }
    }

    // The cell the board prints: `efficiency / ammo / tool / medical`. The efficiency figure is fixed here because this
    // scenario is about the medical field, not about the efficiency measurement.
    private static string Cell(Trial run, ulong lookup)
    {
        ImpactCounters row = run.Rows[lookup];
        return CombatStrings.SupplyCell("88.9%", row.SelfSupplyUses, row.SelfAmmoUses, row.SelfToolUses,
            row.SelfMedicalUses, row.SelfSupplyKindsKnown, row.SelfMedicalKnown);
    }

    private static void Refuses(Action<bool, string> check, MedicalCoverageFacts complete,
        Refusal remove, string described, string why)
    {
        // A struct is copied, so each refusal is asked of a run that is complete in every other fact - and the copy is
        // the one the refusal mutates.
        MedicalCoverageFacts facts = complete;
        remove(ref facts);
        check(!MedicalCoverage.Complete(facts) && MedicalCoverage.Reason(facts) == described,
            why + " (refused=" + MedicalCoverage.Describe(facts) + ")");
    }

    // Comments are stripped before a source rule is read: a rule read out of a comment is not a rule.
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
