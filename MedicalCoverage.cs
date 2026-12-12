using System;

namespace HawChow.GTFOCombatPanel;

// 1.19.74: when a row's medical figure is a *counted* figure on this machine - its zero included.
//
// Why this exists. From 1.19.41 to 1.19.73 `ImpactCounters.SelfMedicalKnown` was only ever set inside the one
// write that credits a pack (`CreditSelfSupply(Medical)`), so the flag answered "this row was credited a medical
// pack here" while the cell asks "is this figure the whole count". The Survival run of 2026-12-03 16:58 (host,
// three bots, no client at all) is the recorded failure: Dauda 2 and Bishop 1 were known, and Hackett 0 and the
// host's own seat 0 printed `?` - `88.9% / 1 / 0 / ?` and `25.0% / 2 / 0 / ?` - although that machine opened
// every one of those packs inside its own bracket (`ResourcePackFirstPerson.ApplyPack` for its seat,
// `ApplyPackBot` for every bot it simulates, `PlayerAgent.GiveHealth` for the gives). A zero it had counted was
// printed as an absence.
//
// The answer is coverage, not a guess. A row's medical count is complete exactly when this machine saw every pack
// application of the run AND every give inside one AND every write to that row. Each fact below is one way the
// count would otherwise be short, which is why none of them may be assumed - the two failures this rule must not
// repeat are "a bot exists, so every run is known" and "the contract resolved 4/4, so the figure is exact":
//
//   Anchor            The run has to *begin* on this machine: the reset edge that raised it was the level's own
//                     `Generating` state. A mod loaded into a level already running, or a machine that walked into
//                     it, has no claim on the applications that ran before its first frame.
//   Authority         A pack is opened on the machine of the player who opened it (`ApplyPack`) or of the machine
//                     that simulates the bot (`ApplyPackBot`). Only the host runs all of those for its own seat
//                     and for every bot; a client's own row is written from packs other machines opened.
//   WholeRun          Host migration means the earlier applications were bracketed on the old host and never seen
//                     here, so "this machine is the host now" is not coverage of the run.
//   Roster            Another machine's player opens its packs on that machine. Its heals reach this one, its
//                     application does not: `MedicalPackEvidence` pairs such a spend best-effort and drops a
//                     conflict, so no row's zero is complete while one such seat exists. The roster is therefore a
//                     three-valued fact, never a boolean: *never read* (the slots are not open yet - a claim is not
//                     available, and the sample is not locked either), *all seats accounted* (every occupied seat is
//                     this machine's, or a bot the host simulates, and an empty entry is a legal empty seat), and
//                     *refused* (a seat from another machine, a seat nobody can name, or a read this machine could
//                     not take). A refusal is monotone: one gap in the run cannot be closed by a later frame that
//                     happens to look complete.
//   three entry pts   Both applications and the give have to be observed here. A build that could not patch one of
//                     them cannot claim this column, and the log says which one is missing.
//   no lost give      Each of these is a pack (or a give) this machine saw and could not account for: an application
//                     whose user could not be read, an application whose native call threw before it completed, a
//                     give that named somebody other than the pack's user, a give whose receiver or amount could not
//                     be read (or that threw) inside an open bracket, and a proven receiver whose row this machine
//                     could not write. Each one is a path where a pack or a give genuinely cannot be told apart from
//                     the count, so each one refuses the column. A giver-sourced heal with *no* bracket open is not
//                     on this list: a syringe or another mod's heal is not a known lost pack,
//                     and guessing a pack out of it would be exactly the 1319-uses defect again. It is counted
//                     (`PackApplyLedger.UnbracketedGives`) and printed as a diagnostic, never as a refusal.
//
// The facts are latched for one run and frozen when the run settles, so a lobby authority that changes after the
// expedition cannot rewrite what that expedition proved. Nothing here binds a game type: the runtime hands these
// facts in, so the rule - and the anchor's own state machine - are exercised without Unity.
public enum MedicalRosterEvidence
{
    // The slotted roster has not been readable yet in this run. No claim, and no refusal either: a level that is
    // still generating has no seats to read, and locking the run there would refuse a sample nobody failed.
    NeverRead = 0,
    // Every occupied seat of the roster is this machine's own, or a bot the host simulates; the empty entries are
    // legal empty seats. This is the only value that lets a zero be called a counted zero.
    AllSeatsAccounted = 1,
    // A seat belonging to another machine was in the roster. Its packs are opened there, so its heals here are
    // paired best-effort and no row's zero is the whole count.
    RemoteSeatSeen = 2,
    // An observation gap: a roster this machine could not take, kept or not, or an occupied seat it cannot name.
    Gap = 3,
}

public struct MedicalCoverageFacts
{
    // The run began on this machine: the reset edge that raised it was the level's own `Generating` state.
    public bool Anchored;
    // This machine is the host (and, at settlement, the host it was when the run settled).
    public bool Authority;
    // Anchored, host from that first frame, and never lost it inside the run.
    public bool WholeRun;
    public MedicalRosterEvidence Roster;
    public bool HumanApplication;
    public bool BotApplication;
    public bool HealthGive;
    // Applications this machine bracketed and credited to no row: its user could not be read.
    public long UnownedApplications;
    // Applications whose native call threw before it completed. The bracket saw them; the pack is not a pack.
    public long InterruptedApplications;
    // Gives inside a bracket that named somebody other than the pack's user.
    public long ReassignedGives;
    // Gives inside an open bracket whose receiver or amount could not be read, or whose capture threw.
    public long UnobservedGives;
    // Proven receivers whose row this machine could not write.
    public long SkippedReceivers;
    // Diagnostic only: giver-sourced heals with no bracket of this machine around them - a syringe, another mod.
    // Measured and reported, never a known lost pack, so never a refusal.
    public long UnclaimedGives;
}

public static class MedicalCoverage
{
    // True only when every row of this run that this machine never credited has a *counted* zero rather than an
    // unknown one.
    public static bool Complete(MedicalCoverageFacts facts)
    {
        return facts.Authority && facts.WholeRun && facts.Roster == MedicalRosterEvidence.AllSeatsAccounted
            && facts.HumanApplication && facts.BotApplication && facts.HealthGive
            && facts.UnownedApplications == 0 && facts.InterruptedApplications == 0
            && facts.ReassignedGives == 0 && facts.UnobservedGives == 0
            && facts.SkippedReceivers == 0;
    }

    // The first fact that refused, as a stable code and *without* the running counts: this is what a log line is
    // keyed on, so one refusal reason is one line and a second, different reason is not hidden behind it.
    public static string Reason(MedicalCoverageFacts facts)
    {
        // The run's edge first: a run this machine did not begin is not a run it can count, and the two ways that
        // happens are worth telling apart - the machine walked in (`run-not-anchored`) or it began here without
        // holding the host role for all of it (`host-gap`, which is also what a migration reads).
        if (!facts.WholeRun) return facts.Anchored ? "host-gap" : "run-not-anchored";
        if (!facts.Authority) return "not-the-host";
        if (facts.Roster != MedicalRosterEvidence.AllSeatsAccounted)
        {
            if (facts.Roster == MedicalRosterEvidence.RemoteSeatSeen) return "remote-seat";
            if (facts.Roster == MedicalRosterEvidence.Gap) return "roster-gap";
            return "roster-unread";
        }
        if (!facts.HumanApplication) return "human-apply-missing";
        if (!facts.BotApplication) return "bot-apply-missing";
        if (!facts.HealthGive) return "health-give-missing";
        if (facts.UnownedApplications != 0) return "unowned-applications";
        if (facts.InterruptedApplications != 0) return "interrupted-applications";
        if (facts.ReassignedGives != 0) return "reassigned-gives";
        if (facts.UnobservedGives != 0) return "unobserved-gives";
        if (facts.SkippedReceivers != 0) return "skipped-receivers";
        return "complete";
    }

    // The same answer with the counters, for the log line a reader reads once: the reason names the fact that
    // refused, the counts say how much of the run it covers, and every counter is printed whether or not it is the
    // one that refused, so a run can be diagnosed after the fact instead of only at the frame it flipped.
    public static string Describe(MedicalCoverageFacts facts)
    {
        string reason = Reason(facts);
        if (reason == "complete") return "complete";
        return reason
            + " (unowned=" + facts.UnownedApplications
            + ", interrupted=" + facts.InterruptedApplications
            + ", reassigned=" + facts.ReassignedGives
            + ", unobserved=" + facts.UnobservedGives
            + ", skipped=" + facts.SkippedReceivers
            + ", unclaimed=" + facts.UnclaimedGives + ")";
    }
}

// The run's own state machine: when it began, whose authority it began under, whether the roster ever closed, and
// the settlement freeze. It is plain data so the test suite drives exactly the object the game drives, instead of a
// copy of its rules; the game's roster read lives in `SupplyTracker` and only hands it the three counts below.
public sealed class MedicalRunAnchor
{
    private bool _begun, _fromGenerating, _masterAtStart, _authorityLost, _frozen;
    private MedicalRosterEvidence _roster = MedicalRosterEvidence.NeverRead;
    private MedicalCoverageFacts _settled;

    public bool Begun { get { return _begun; } }
    // The run began where the level did (`Generating`), so every application of it happened on this machine.
    public bool Anchored { get { return _begun && _fromGenerating; } }
    public bool AuthorityLost { get { return _authorityLost; } }
    public MedicalRosterEvidence Roster { get { return _roster; } }
    public bool Frozen { get { return _frozen; } }
    public MedicalCoverageFacts Settled { get { return _settled; } }

    public void Clear()
    {
        _begun = _fromGenerating = _masterAtStart = _authorityLost = _frozen = false;
        _roster = MedicalRosterEvidence.NeverRead;
        _settled = default;
    }

    // The expedition's reset edge, with the same reading `SquadSpawns.Begin` takes: `fromGenerating` is which state
    // raised it. A reset raised from `InLevel` is this machine walking into a level already running - a mod loaded
    // mid-run - and it is not the beginning of that run.
    public void Begin(bool isMaster, bool fromGenerating)
    {
        _begun = true;
        _fromGenerating = fromGenerating;
        _masterAtStart = isMaster;
        _authorityLost = false;
        _roster = MedicalRosterEvidence.NeverRead;
        _frozen = false;
        _settled = default;
    }

    // One in-level frame: whose authority this machine holds right now. Losing it inside the run is a refusal for
    // the rest of the run - the applications that ran before the migration were bracketed on the other machine.
    public void NoteFrame(bool isMaster)
    {
        if (_begun && !isMaster) _authorityLost = true;
    }

    // One read of the slotted roster: how many occupied seats it names, whether any of them belongs to another
    // machine, and whether an occupied seat could not be named at all. `namedSeats == 0` with nothing refused yet is
    // a roster that has not opened (a level still generating) - no claim, no refusal. After a read that did open, a
    // roster that names nobody is a read this machine lost, which is a gap.
    public void NoteRosterRead(int namedSeats, bool remoteSeat, bool unknownSeat)
    {
        if (remoteSeat) { Merge(MedicalRosterEvidence.RemoteSeatSeen); return; }
        if (unknownSeat) { Merge(MedicalRosterEvidence.Gap); return; }
        if (namedSeats == 0)
        {
            if (_roster != MedicalRosterEvidence.NeverRead) Merge(MedicalRosterEvidence.Gap);
            return;
        }
        Merge(MedicalRosterEvidence.AllSeatsAccounted);
    }

    // A roster read this machine could not take at all - an exception out of the slots, a null list mid-level.
    public void NoteRosterGap() { Merge(MedicalRosterEvidence.Gap); }

    // Monotone, with the two refusals sticky: a frame that looks complete after one that did not cannot withdraw
    // the gap, and the refusal with the more information (which seat, or which read) is the one kept.
    private void Merge(MedicalRosterEvidence read)
    {
        switch (read)
        {
            case MedicalRosterEvidence.NeverRead:
                return;
            case MedicalRosterEvidence.AllSeatsAccounted:
                if (_roster == MedicalRosterEvidence.NeverRead) _roster = MedicalRosterEvidence.AllSeatsAccounted;
                return;
            case MedicalRosterEvidence.RemoteSeatSeen:
                if (_roster != MedicalRosterEvidence.Gap) _roster = MedicalRosterEvidence.RemoteSeatSeen;
                return;
            case MedicalRosterEvidence.Gap:
                _roster = MedicalRosterEvidence.Gap;
                return;
        }
    }

    // The facts of the run as this machine can prove them right now, or - once the run has settled - exactly the
    // facts it settled with, so a lobby authority that changes afterwards cannot rewrite the expedition.
    public MedicalCoverageFacts Facts(bool isMaster, bool humanApplication, bool botApplication, bool healthGive,
        long unownedApplications, long interruptedApplications, long reassignedGives,
        long unobservedGives, long skippedReceivers, long unclaimedGives)
    {
        if (_frozen) return _settled;
        return new MedicalCoverageFacts
        {
            Anchored = Anchored,
            Authority = isMaster,
            WholeRun = Anchored && _masterAtStart && !_authorityLost,
            Roster = _roster,
            HumanApplication = humanApplication,
            BotApplication = botApplication,
            HealthGive = healthGive,
            UnownedApplications = unownedApplications,
            InterruptedApplications = interruptedApplications,
            ReassignedGives = reassignedGives,
            UnobservedGives = unobservedGives,
            SkippedReceivers = skippedReceivers,
            UnclaimedGives = unclaimedGives,
        };
    }

    // The settlement edge writes the run's answer down for good. `MedicalCoverage.Complete` of these facts is the
    // answer the settlement page's rows were given, whatever happens in the lobby afterwards.
    public void Freeze(MedicalCoverageFacts facts)
    {
        _frozen = true;
        _settled = facts;
    }
}
