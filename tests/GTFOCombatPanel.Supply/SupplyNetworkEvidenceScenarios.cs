using System;
using System.Collections.Generic;
using System.IO;
using HawChow.GTFOCombatPanel;

namespace HawChow.GTFOCombatPanel.SupplyTests;

// 1.19.20 network supply evidence. The pure ledgers are the production rules compiled straight out of
// SupplyUse.cs; the native bindings in SupplyTracker/SupplyPatches cannot be linked here, so their wiring
// (and the before-any-early-return placement of the heal observation) is asserted as source shape.
internal static class SupplyNetworkEvidenceScenarios
{
    private const ulong Host = 0x11UL;
    private const ulong Client = 0x22UL;
    private const ulong Bot = 0x33UL;
    private const ulong Mate = 0x44UL;
    private const ulong Late = 0x55UL;

    internal static void Run(Action<bool, string> check)
    {
        LocalAmmoToolGuestAndHost(check);
        LocalAmmoToolGaps(check);
        LocalAmmoToolRosterAndRole(check);
        LocalAmmoToolResetAndFreeze(check);
        LocalMedicalContributionLedger(check);
        LocalMedicalCompleteness(check);
        HostNegativeProof(check);
        SourceWiring(check);
    }

    private static LocalSupplyLedger StartedSupply(bool master, params ulong[] start)
    {
        var ledger = new LocalSupplyLedger();
        ledger.Begin(master, true);
        ledger.NoteFrame(master);
        ledger.NoteRoster(true, false, start);
        return ledger;
    }

    private static LocalMedicalLedger StartedMedical(bool master)
    {
        var ledger = new LocalMedicalLedger();
        ledger.Begin(master, true);
        ledger.NoteFrame(master);
        return ledger;
    }

    private static HostMedicalNegative StartedHost(bool master, params ulong[] start)
    {
        var ledger = new HostMedicalNegative();
        ledger.Begin(master, true);
        ledger.NoteFrame(master);
        ledger.NoteHooks(true);
        ledger.NoteRoster(true, false, start);
        return ledger;
    }

    private static PackApplyResult Applied(long id, ulong owner, bool bot, params ulong[] receivers)
        => new PackApplyResult
        {
            Outcome = PackApplyOutcome.Applied,
            PackId = id,
            Owner = owner,
            Bot = bot,
            Gives = receivers.Length,
            Receivers = new List<ulong>(receivers),
        };

    // A client can confirm its own ammo/tool zero from the run's start (no host required, remote seats irrelevant);
    // the host covers its own seat and the bots it simulates; neither can vouch for a remote human.
    private static void LocalAmmoToolGuestAndHost(Action<bool, string> check)
    {
        LocalSupplyLedger guest = StartedSupply(false, Client, Host, Mate);
        check(guest.Mask(Client, true, false, true, false, true) == 3,
            "a client with a valid anchored run, complete hooks and no gap confirms its own Ammo and Tool bits even with other humans in the roster");
        check(guest.Mask(Client, true, false, true, false, false) == 0,
            "missing six-slot hooks withdraw both Ammo and Tool bits");
        check(guest.Mask(Mate, false, false, true, false, true) == 0,
            "a client never vouches for a remote human's ammo/tool stream");
        check(guest.Mask(Bot, false, true, true, false, true) == 0,
            "a client does not simulate bots and cannot vouch for one");

        LocalSupplyLedger host = StartedSupply(true, Host, Bot, Mate);
        check(host.Mask(Host, true, false, true, true, true) == 3
              && host.Mask(Bot, false, true, true, true, true) == 3,
            "the host covers its own seat and the bot it simulates");
        check(host.Mask(Mate, false, false, true, true, true) == 0,
            "the host does not vouch for a remote human's own observation");
    }

    // A tool-only gap must not pollute ammo and an ammo-only gap must not pollute tools; an indistinguishable or
    // unattributed gap withdraws both, and a gap of one receiver never touches another.
    private static void LocalAmmoToolGaps(Action<bool, string> check)
    {
        LocalSupplyLedger ledger = StartedSupply(true, Host, Bot);
        ledger.NoteGap(Host, false, true);
        check(ledger.Mask(Host, true, false, true, true, true) == 1,
            "a tool-only gap leaves the ammo bit and withdraws only Tool");
        check(ledger.Mask(Bot, false, true, true, true, true) == 3,
            "a gap attributed to one receiver does not pollute another");

        LocalSupplyLedger ammoOnly = StartedSupply(false, Client);
        ammoOnly.NoteGap(Client, true, false);
        check(ammoOnly.Mask(Client, true, false, true, false, true) == 2,
            "an ammo-only gap leaves the Tool bit and withdraws only Ammo");

        LocalSupplyLedger both = StartedSupply(false, Client);
        both.NoteGap(Client, true, true);
        check(both.Mask(Client, true, false, true, false, true) == 0,
            "an indistinguishable kind gap withdraws both bits");

        LocalSupplyLedger global = StartedSupply(true, Host, Bot);
        global.NoteGap(0UL, false, true);
        check(global.Mask(Host, true, false, true, true, true) == 0
              && global.Mask(Bot, false, true, true, true, true) == 0,
            "a gap whose receiver is unknown withdraws both kinds for everyone");
        global.Reset();
        global.Begin(true, true);
        global.NoteFrame(true);
        global.NoteRoster(true, false, new[] { Host, Bot });
        global.NoteGlobalGap();
        check(global.Mask(Host, true, false, true, true, true) == 0,
            "a global capture gap withdraws all bits");
    }

    // Continuous run from start, valid roster with no unreadable gap, role never changed; mid-join, a roster gap,
    // a missing seat or a role change removes the guarantee; Reset starts clean.
    private static void LocalAmmoToolRosterAndRole(Action<bool, string> check)
    {
        LocalSupplyLedger ledger = StartedSupply(false, Client);
        ledger.NoteRoster(true, false, new[] { Client, Late });
        check(ledger.Mask(Client, true, false, true, false, true) == 3,
            "the anchored client remains covered when a later seat appears");

        LocalSupplyLedger late = StartedSupply(false, Client);
        late.NoteRoster(true, false, new[] { Client });
        late.NoteRoster(true, false, new[] { Client, Late });
        check(late.Mask(Late, true, false, true, false, true) == 0,
            "a receiver absent from the first in-level roster (mid-join) is never assumed complete");

        LocalSupplyLedger gap = StartedSupply(false, Client);
        gap.NoteRoster(true, true, new[] { Client });
        check(gap.Mask(Client, true, false, true, false, true) == 0,
            "an unknown occupant in the roster withdraws the whole mask");

        LocalSupplyLedger unreadable = StartedSupply(false, Client);
        unreadable.NoteRoster(false, false, null);
        check(unreadable.Mask(Client, true, false, true, false, true) == 0,
            "an unreadable roster is a gap, never an assumption");

        LocalSupplyLedger left = StartedSupply(true, Host, Bot);
        left.NoteRoster(true, false, new[] { Host });
        check(left.Mask(Bot, false, true, true, true, true) == 0 && left.Mask(Host, true, false, true, true, true) == 3,
            "a simulated bot missing from a later readable roster is withdrawn; the host seat remains covered");

        LocalSupplyLedger role = StartedSupply(true, Host, Bot);
        role.NoteFrame(false);
        check(role.Mask(Host, true, false, true, false, true) == 0
              && role.Mask(Bot, false, true, true, false, true) == 0,
            "losing host inside the run withdraws every bit for the rest of the run");
        role.NoteFrame(true);
        check(role.Mask(Host, true, false, true, true, true) == 0,
            "regaining host cannot backfill the role change");

        LocalSupplyLedger clientRole = StartedSupply(false, Client);
        clientRole.NoteFrame(true);
        check(clientRole.Mask(Client, true, false, true, true, true) == 0,
            "a client that becomes host mid-run is also a role change");

        LocalSupplyLedger unanchored = new LocalSupplyLedger();
        unanchored.Begin(false, false);
        unanchored.NoteFrame(false);
        unanchored.NoteRoster(true, false, new[] { Client });
        check(unanchored.Mask(Client, true, false, true, false, true) == 0,
            "a run that did not begin on the level's own generation edge (mid-run load) is not anchored");
    }

    private static void LocalAmmoToolResetAndFreeze(Action<bool, string> check)
    {
        LocalSupplyLedger ledger = StartedSupply(false, Client);
        ledger.NoteGap(Client, true, true);
        check(ledger.Mask(Client, true, false, true, false, true) == 0, "gap withdraws before reset");
        ledger.Reset();
        check(ledger.Mask(Client, true, false, true, false, true) == 0, "Reset clears the run without assuming completeness");
        ledger.Begin(false, true);
        ledger.NoteFrame(false);
        ledger.NoteRoster(true, false, new[] { Client });
        check(ledger.Mask(Client, true, false, true, false, true) == 3,
            "a fresh run after Reset starts clean and can confirm again");

        LocalSupplyLedger frozen = StartedSupply(false, Client);
        frozen.Freeze();
        frozen.NoteFrame(true);
        frozen.NoteGap(Client, true, true);
        check(frozen.Mask(Client, true, false, true, false, true) == 3,
            "a settled run's answer is frozen against lobby authority changes and late gaps");
        frozen.Reset();
        check(frozen.Mask(Client, true, false, true, false, true) == 0, "Reset clears a frozen run");
    }

    private static void LocalMedicalContributionLedger(Action<bool, string> check)
    {
        LocalMedicalLedger ledger = StartedMedical(false);
        ledger.Record(Applied(1, Client, false, Mate, Mate), LocalApplicationRole.LocalPlayer);
        check(ledger.Contribution(Mate) == 1,
            "A applying to B records one pack for B, deduplicated once for the same beneficiary in one application");
        check(ledger.Contribution(Client) == 0, "applying to another credits the giver nothing");

        ledger.Record(Applied(2, Client, false, Client), LocalApplicationRole.LocalPlayer);
        check(ledger.Contribution(Client) == 1, "using a pack on oneself records one for oneself");

        ledger.Record(Applied(1, Client, false, Mate), LocalApplicationRole.LocalPlayer);
        check(ledger.Contribution(Mate) == 1, "replaying the same PackId does not add a second pack");

        ledger.Record(Applied(3, Client, false, Mate), LocalApplicationRole.LocalPlayer);
        check(ledger.Contribution(Mate) == 2, "a second real application accumulates to two for the same beneficiary");

        LocalMedicalLedger host = StartedMedical(true);
        host.Record(Applied(10, Bot, true, Mate), LocalApplicationRole.SimulatedBot);
        host.Record(Applied(11, Host, false, Host), LocalApplicationRole.LocalPlayer);
        check(host.Contribution(Mate) == 1 && host.Contribution(Host) == 1,
            "the host also records the real applications its simulated bots perform, plus its own seat");

        LocalMedicalLedger remote = StartedMedical(true);
        remote.Record(Applied(20, Mate, false, Mate), LocalApplicationRole.Remote);
        check(remote.Contribution(Mate) == 0,
            "a remote application is never counted under the local host's name");
        check(!remote.Complete(Mate, true, true),
            "a remote/identity-mismatched application withdraws contribution completeness for its receivers");

        LocalMedicalLedger invalid = StartedMedical(false);
        invalid.Record(new PackApplyResult { Outcome = PackApplyOutcome.Invalid, PackId = 30, Receivers = new List<ulong> { Mate } }, LocalApplicationRole.Invalid);
        check(invalid.Contribution(Mate) == 0 && !invalid.Complete(Mate, true, false),
            "an invalid application contributes nothing and withdraws that receiver's completeness");
        check(invalid.Complete(Client, true, false),
            "an invalid application naming only B does not withdraw an unrelated receiver A");

        LocalMedicalLedger invalidGlobal = StartedMedical(false);
        invalidGlobal.Record(new PackApplyResult { Outcome = PackApplyOutcome.Invalid, PackId = 31, Receivers = new List<ulong>() }, LocalApplicationRole.Invalid);
        check(!invalidGlobal.Complete(Client, true, false),
            "an invalid application with no attributed receiver withdraws everyone");

        LocalMedicalLedger unattributed = StartedMedical(false);
        unattributed.Record(Applied(40, Client, false, Mate), LocalApplicationRole.LocalPlayer);
        PackApplyResult mismatch = Applied(41, Client, false, Client);
        mismatch.Mismatches = 1;
        unattributed.Record(mismatch, LocalApplicationRole.LocalPlayer);
        check(unattributed.Contribution(Client) == 1 && !unattributed.Complete(Client, true, false) && !unattributed.Complete(Mate, true, false),
            "a mismatched giver inside an application is an unattributed record and withdraws everyone");

        LocalMedicalLedger unobserved = StartedMedical(false);
        PackApplyResult unobservedResult = Applied(50, Client, false, Mate);
        unobservedResult.Unobserved = 1;
        unobserved.Record(unobservedResult, LocalApplicationRole.LocalPlayer);
        check(!unobserved.Complete(Mate, true, false) && !unobserved.Complete(Client, true, false),
            "an unreadable give inside an application withdraws everyone");

        LocalMedicalLedger empty = StartedMedical(false);
        empty.Record(new PackApplyResult { Outcome = PackApplyOutcome.Empty, PackId = 60 }, LocalApplicationRole.LocalPlayer);
        check(empty.Contribution(Client) == 0 && empty.Complete(Client, true, false),
            "an empty application consumes no pack and leaves completeness intact");

        LocalMedicalLedger reset = StartedMedical(false);
        reset.Record(Applied(70, Client, false, Mate), LocalApplicationRole.LocalPlayer);
        reset.NoteGap(0UL);
        check(!reset.Complete(Mate, true, false), "a global medical gap withdraws completeness");
        reset.Reset();
        check(reset.Contribution(Mate) == 0 && !reset.Complete(Mate, true, false),
            "Reset clears both the contribution counts and completeness");
    }

    private static void LocalMedicalCompleteness(Action<bool, string> check)
    {
        LocalMedicalLedger client = StartedMedical(false);
        check(client.Complete(Mate, true, false),
            "a client's local application-source contribution is complete from the anchored start without being host and with other humans present");
        check(client.Contribution(Mate) == 0 && client.Complete(Mate, true, false),
            "zero local contribution is complete when the application hooks and attribution coverage hold");
        check(!client.Complete(Mate, false, false),
            "missing application hooks withdraw the medical contribution bit");
        client.NoteFrame(true);
        check(!client.Complete(Mate, true, true),
            "a role change withdraws the contribution completeness for the rest of the run");

        LocalMedicalLedger unanchored = new LocalMedicalLedger();
        unanchored.Begin(false, false);
        check(!unanchored.Complete(Mate, true, false),
            "a mid-run load is not anchored and cannot claim contribution completeness");

        LocalMedicalLedger frozen = StartedMedical(true);
        frozen.Freeze();
        frozen.NoteFrame(false);
        check(frozen.Complete(Mate, true, false),
            "a settled run's contribution completeness is frozen against lobby role changes");
        frozen.NoteGap(Mate);
        check(frozen.Complete(Mate, true, false), "a gap observed after freezing cannot rewrite the settled answer");
        frozen.Reset();
        check(!frozen.Complete(Mate, true, true), "Reset clears the frozen medical ledger");

        LocalMedicalLedger host = StartedMedical(true);
        host.NoteFrame(false);
        check(!host.Complete(Host, true, false), "the host losing authority withdraws its contribution completeness");
    }

    private static void HostNegativeProof(Action<bool, string> check)
    {
        HostMedicalNegative host = StartedHost(true, Host, Bot, Mate);
        check(host.CanConfirm(Host, true, true) && host.CanConfirm(Bot, true, true) && host.CanConfirm(Mate, true, true),
            "the host can confirm no medical for every player present from the start, including a remote human (other humans do not negate this independent negative)");
        host.ObservePotentialHeal(Mate);
        check(!host.CanConfirm(Mate, true, true) && host.CanConfirm(Host, true, true),
            "any observed potential heal for B withdraws B's negative proof only");

        HostMedicalNegative unnamed = StartedHost(true, Host, Bot, Mate);
        unnamed.ObservePotentialHeal(0UL);
        check(!unnamed.CanConfirm(Host, true, true) && !unnamed.CanConfirm(Bot, true, true),
            "a potential heal whose receiver cannot be named withdraws everyone (never treated as not happening)");

        HostMedicalNegative known = StartedHost(true, Host, Bot);
        known.NoteKnownMedical(Bot);
        check(!known.CanConfirm(Bot, true, true) && known.CanConfirm(Host, true, true),
            "a locally known medical pack for a bot withdraws that bot only");

        HostMedicalNegative unattributed = StartedHost(true, Host, Bot);
        unattributed.NoteUnattributed();
        check(!unattributed.CanConfirm(Host, true, true) && !unattributed.CanConfirm(Bot, true, true),
            "an unattributed medical record withdraws everyone");

        HostMedicalNegative noHooks = StartedHost(true, Host);
        noHooks.NoteHooks(false);
        check(!noHooks.CanConfirm(Host, true, true),
            "missing medical application/ReceiveAddHealth hooks withdraws the negative proof");

        HostMedicalNegative client = StartedHost(false, Client);
        check(!client.CanConfirm(Client, true, false), "a client cannot provide the host's negative proof");

        HostMedicalNegative migrated = StartedHost(true, Host);
        migrated.NoteFrame(false);
        check(!migrated.CanConfirm(Host, true, false), "losing host withdraws the negative proof");
        migrated.NoteFrame(true);
        check(!migrated.CanConfirm(Host, true, true), "regaining host cannot backfill the lost host frame");

        HostMedicalNegative unanchored = new HostMedicalNegative();
        unanchored.Begin(true, false);
        unanchored.NoteFrame(true);
        unanchored.NoteHooks(true);
        unanchored.NoteRoster(true, false, new[] { Host });
        check(!unanchored.CanConfirm(Host, true, true), "a run not started on the generation edge cannot claim the negative proof");

        HostMedicalNegative rosterGap = StartedHost(true, Host, Mate);
        rosterGap.NoteRoster(true, true, new[] { Host, Mate });
        check(!rosterGap.CanConfirm(Host, true, true) && !rosterGap.CanConfirm(Mate, true, true),
            "an unreadable/unknown roster entry withdraws every negative proof");
        HostMedicalNegative rosterLost = StartedHost(true, Host, Mate);
        rosterLost.NoteRoster(false, false, null);
        check(!rosterLost.CanConfirm(Host, true, true), "a later unreadable roster withdraws the negative proof");

        HostMedicalNegative firstUnreadable = new HostMedicalNegative();
        firstUnreadable.Begin(true, true);
        firstUnreadable.NoteFrame(true);
        firstUnreadable.NoteHooks(true);
        firstUnreadable.NoteRoster(false, false, null);
        check(!firstUnreadable.CanConfirm(Host, true, true), "a first in-level roster that could not be read never proves start presence");

        HostMedicalNegative late = StartedHost(true, Host);
        late.NoteRoster(true, false, new[] { Host, Late });
        check(!late.CanConfirm(Late, true, true) && late.CanConfirm(Host, true, true),
            "a player who joined after the start roster has no negative proof of their own");

        HostMedicalNegative left = StartedHost(true, Host, Bot);
        left.NoteRoster(true, false, new[] { Host });
        check(!left.CanConfirm(Bot, true, true) && left.CanConfirm(Host, true, true),
            "a player missing from a later roster loses the negative proof");

        HostMedicalNegative outOfSlot = StartedHost(true, Host);
        check(!outOfSlot.CanConfirm(Host, false, true), "a receiver no longer in a slot cannot be confirmed");

        HostMedicalNegative frozen = StartedHost(true, Host, Mate);
        frozen.Freeze();
        frozen.ObservePotentialHeal(Mate);
        frozen.NoteFrame(false);
        check(frozen.CanConfirm(Mate, true, true) && frozen.CanConfirm(Host, true, true),
            "the settled negative proof is frozen against lobby changes and post-settlement events");
        frozen.Reset();
        check(!frozen.CanConfirm(Mate, true, true), "Reset clears the host negative proof");
    }

    private static void SourceWiring(Action<bool, string> check)
    {
        string root = SourceRoot();
        if (root == null) return;
        string tracker = Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));
        string hooks = Code(File.ReadAllText(Path.Combine(root, "SupplyPatches.cs")));
        string use = Code(File.ReadAllText(Path.Combine(root, "SupplyUse.cs")));

        check(tracker.Contains("internal static byte LocalSupplyMask(ulong receiver)")
              && tracker.Contains("internal static long LocalMedicalContribution(ulong receiver)")
              && tracker.Contains("internal static bool HostCanConfirmNoMedical(ulong receiver)"),
            "SupplyTracker exposes the three production network-evidence entry points with the exact signatures");
        check(tracker.Contains("LocalSupply.Mask(receiver,") && tracker.Contains("AmmoToolProof.HooksComplete"),
            "the ammo/tool mask reads the existing six-slot hook proof's HooksComplete and per-receiver local ledger");
        check(tracker.Contains("LocalMedical.Complete(receiver,") && tracker.Contains("LocalMedical.Contribution(receiver)"),
            "the mask bit2 and contribution query read the pure medical ledger");
        check(tracker.Contains("HostNegative.CanConfirm(receiver,"),
            "HostCanConfirmNoMedical reads the pure host-negative state machine");

        check(tracker.Contains("private static readonly LocalSupplyLedger LocalSupply = new LocalSupplyLedger();")
              && tracker.Contains("private static readonly LocalMedicalLedger LocalMedical = new LocalMedicalLedger();")
              && tracker.Contains("private static readonly HostMedicalNegative HostNegative = new HostMedicalNegative();"),
            "the tracker holds one ledger per run for the three new proofs");

        int reset = tracker.IndexOf("private static void ResetCoverage()", StringComparison.Ordinal);
        int begin = tracker.IndexOf("internal static void BeginMedicalRun(", StringComparison.Ordinal);
        int roster = tracker.IndexOf("private static void ReadRosterEvidence()", StringComparison.Ordinal);
        check(begin >= 0 && reset > begin && roster > reset, "BeginMedicalRun, ResetCoverage and ReadRosterEvidence are locatable");
        if (reset >= 0 && roster > reset)
        {
            string resetBody = tracker.Substring(reset, roster - reset);
            check(resetBody.Contains("LocalSupply.Reset();") && resetBody.Contains("LocalMedical.Reset();")
                  && resetBody.Contains("HostNegative.Reset();"),
                "ResetCoverage clears all three ledgers (Reset must clear the run)");
        }
        if (begin >= 0 && reset > begin)
        {
            string beginBody = tracker.Substring(begin, reset - begin);
            check(beginBody.Contains("LocalSupply.Begin(isMaster, fromGenerating);")
                  && beginBody.Contains("LocalMedical.Begin(isMaster, fromGenerating);")
                  && beginBody.Contains("HostNegative.Begin(isMaster, fromGenerating);"),
                "BeginMedicalRun starts the three ledgers on the run's own edge with the edge's authority and anchor");
        }

        check(tracker.Contains("LocalSupply.NoteFrame(master);") && tracker.Contains("LocalMedical.NoteFrame(master);")
              && tracker.Contains("HostNegative.NoteFrame(master);"),
            "every in-level frame hands the current authority to all three ledgers");
        check(tracker.Contains("LocalSupply.NoteRoster(") && tracker.Contains("HostNegative.NoteRoster("),
            "the roster read is handed to the local supply and host-negative ledgers");
        check(tracker.Contains("LocalSupply.Freeze();") && tracker.Contains("LocalMedical.Freeze();")
              && tracker.Contains("HostNegative.Freeze();"),
            "settlement freezes the new answers with the run anchor");

        int endApply = tracker.IndexOf("internal static void EndApply(", StringComparison.Ordinal);
        int receipts = tracker.IndexOf("private static void NoteReceipts(", StringComparison.Ordinal);
        check(endApply >= 0 && receipts > endApply, "EndApply and its end boundary are locatable");
        if (endApply >= 0 && receipts > endApply)
        {
            string endBody = tracker.Substring(endApply, receipts - endApply);
            check(CountOf(endBody, "LocalMedical.Record(result, role);") == 1
                  && endBody.Contains("LocalApplicationRole role = ApplicationRole(result);"),
                "the local medical contribution is recorded exactly once from the local PackApplyResult in EndApply");
            check(endBody.Contains("owner.IsLocal") && endBody.Contains("owner.IsBot && SNet.IsMaster"),
                "the application role is verified against the actual player role (local player, or host-simulated bot)");
            int recordAt = tracker.IndexOf("LocalMedical.Record(result, role);", StringComparison.Ordinal);
            int outcomeReturn = tracker.IndexOf("if (result.Outcome != PackApplyOutcome.Applied)", StringComparison.Ordinal);
            check(recordAt > endApply && outcomeReturn > recordAt,
                "the record call sees Invalid/Empty/Applied results, not only the credited Applied branch");
            check(!tracker.Contains("PackUsers.TryGetValue(result.Owner"),
                "the application-role check does not reuse the old giver lookup shape");
        }
        check(CountOf(tracker, "LocalMedical.Record(") == 1,
            "LocalMedical.Record is called only from EndApply (never from heals, remote evidence or receipts)");
        check(tracker.Contains("HostNegative.ObservePotentialHeal(")
              && tracker.Contains("HostNegative.NoteKnownMedical(")
              && tracker.Contains("HostNegative.NoteUnattributed()"),
            "the host negative proof observes potential heals, known local medical and unattributed records");

        int capture = tracker.IndexOf("internal static HealthChange CaptureHealth(", StringComparison.Ordinal);
        int complete = tracker.IndexOf("internal static void CompleteHealth(", StringComparison.Ordinal);
        if (capture >= 0 && complete > capture)
        {
            string captureBody = tracker.Substring(capture, complete - capture);
            int observeAt = captureBody.IndexOf("HostNegative.ObservePotentialHeal(", StringComparison.Ordinal);
            int stateGate = captureBody.IndexOf("if (GameStateManager.CurrentStateName != eGameStateName.InLevel || receiver == null) return null;", StringComparison.Ordinal);
            int sourceGate = captureBody.IndexOf("if (!data.source.TryGet(out var agent)) return null;", StringComparison.Ordinal);
            int disinfection = captureBody.IndexOf("if (IsDisinfectionGive(receiverOwner))", StringComparison.Ordinal);
            check(observeAt >= 0 && stateGate > observeAt && sourceGate > observeAt && disinfection > observeAt,
                "CaptureHealth records a potential heal for the receiver before EVERY early return (state, disinfection, source unresolved)");
        }

        check(tracker.Contains("LocalSupply.NoteGap(")
              && tracker.Contains("bool toolGap = type == AmmoType.Class;") && tracker.Contains("root.Ammo |= type != AmmoType.Class;")
              && tracker.Contains("internal bool Ammo;"),
            "ammo/tool gaps are attributed per receiver and kind (Class channel = tool, Standard/Special = ammo), with unknown scope gaps withdrawing both");
        check(tracker.Contains("AmmoToolProof.Reset();") && tracker.Contains("bool zeroKinds = covered && AmmoToolProof.Complete;")
              && tracker.Contains("private static readonly SupplyCaptureProof AmmoToolProof = new SupplyCaptureProof();"),
            "the old single-player six-slot proof and its all-zero split remain intact");

        check(hooks.Contains("internal static class SupplyMedicalHookProbe")
              && hooks.Contains("typeof(SupplyMedicalReceiverPatch)")
              && hooks.Contains("\"Prefix\"") && hooks.Contains("\"Postfix\"")
              && hooks.Contains("AccessTools.Method(typeof(Dam_PlayerDamageBase), nameof(Dam_PlayerDamageBase.ReceiveAddHealth))"),
            "SupplyPatches probes the ReceiveAddHealth prefix+postfix slots of SupplyMedicalReceiverPatch for the run-edge hook proof");
        check(tracker.Contains("_medicalHooksComplete = SupplyMedicalHookProbe.Installed()")
              && tracker.Contains("&& PackApplicationPatches.HumanApplyInstalled && PackApplicationPatches.BotApplyInstalled")
              && tracker.Contains("&& PackApplicationPatches.HealthGiveInstalled;")
              && tracker.Contains("HostNegative.NoteHooks(_medicalHooksComplete);"),
            "the medical hook probe runs once in VerifyAmmoToolHooks, requires the three application/give entry points too, and feeds the host negative proof");
        check(use.Contains("public sealed class LocalSupplyLedger")
              && use.Contains("public sealed class LocalMedicalLedger")
              && use.Contains("public sealed class HostMedicalNegative"),
            "the three pure ledgers live in SupplyUse.cs (no new project dependency)");

        int rosterStart = tracker.IndexOf("private static void ReadRosterEvidence()", StringComparison.Ordinal);
        int rosterEnd = tracker.IndexOf("internal static MedicalCoverageFacts CoverageFacts()", StringComparison.Ordinal);
        string rosterBody = rosterStart >= 0 && rosterEnd > rosterStart ? tracker.Substring(rosterStart, rosterEnd - rosterStart) : string.Empty;
        check(rosterBody.Contains("RosterLookups.Clear();") && rosterBody.Contains("RosterLookups.Add(owner.Lookup);")
              && !rosterBody.Contains("new List<ulong>")
              && tracker.Contains("private static readonly List<ulong> RosterLookups = new List<ulong>(8);"),
            "the roster lookups are read into one reused bounded main-thread buffer instead of a list allocated every frame");
        check(CountOf(rosterBody, "RosterPlayers.Clear();") >= 2 && rosterBody.Contains("LocalSupply.NoteRoster(false, false, null);")
              && rosterBody.Contains("HostNegative.NoteRoster(false, false, null);") && rosterBody.Contains("RosterPlayers[owner.Lookup] = owner;"),
            "the cached roster is rebuilt from the current slotted players on every read and dropped when the roster is unreadable, so a stale wrapper or old lookup list never poses as the current roster");
        check(tracker.Contains("private static bool RosterPlayer(ulong lookup, out SNet_Player owner)")
              && CountOf(tracker, "RosterPlayer(receiver, out SNet_Player owner)") == 2
              && tracker.Contains("private static void DropDepartedRoster()") && tracker.Contains("DropDepartedRoster();")
              && tracker.Contains("state == eGameStateName.InLevel || IsSettlementState()"),
            "the three entry points resolve a receiver only from the current roster, and the roster is dropped once the game leaves the level and its settlement screen");
    }

    // ---- plumbing ----
    private static int CountOf(string text, string needle)
    {
        int count = 0, at = 0;
        while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { count++; at += needle.Length; }
        return count;
    }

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
