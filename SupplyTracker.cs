using System;
using System.Collections.Generic;
using Gear;
using Player;
using SNetwork;
using HarmonyLib;

namespace HawChow.GTFOCombatPanel;

// A supply use is a request/apply pair, not one call. The machine that opens the pack names the receiver
// and the three shares (`PlayerAgent.GiveAmmoRel`, whose first argument is the pack user), and the
// pickup that actually moves the numbers is applied later from the replicated `pAmmoGive`. That packet
// carries the receiver and the three shares and no giver at all - unlike `pAddHealthData`, which carries
// its `source` agent - and the authority relays it, so on a client the delivery's sender is the master
// that forwarded it. The giver is therefore remembered here, on the machine that made the give, and each
// delivered pickup is matched back to it. A delivery this machine cannot match is measured and its
// consumption is credited, but its efficiency is not invented: neither the forwarding host, nor the
// local player, nor a stale sender ever stands in for a giver.
internal static class SupplyTracker
{
    internal sealed class AmmoScope
    {
        internal AmmoScope Previous;
        internal AmmoScope Root;
        internal SNet_Player Giver;
        internal ulong Receiver;
        internal SNet_Player ReceiverOwner;
        internal IntPtr Storage;
        internal SupplyUse Use = new SupplyUse();
        internal bool Tool;
        // 1.19.20: which channel this scope touched, so a capture gap can withdraw only the kind it belongs to
        // when that is certain (Class = Tool, Standard/Special = Ammo); neither flag means unknown (both withdrawn).
        internal bool Ammo;
    }

    internal sealed class AmmoChange
    {
        internal AmmoScope Root;
        internal PlayerAmmoStorage Storage;
        internal AmmoType Type;
        internal double Before, Intended;
    }

    internal sealed class HealthChange
    {
        internal SNet_Player Giver;
        // 1.19.39: whether `pAddHealthData.source` resolved to a player agent at all. That is the fact that names the
        // kind; whether this machine tracks that player's row is what decides only where the efficiency is credited.
        internal bool SourceIsPlayer;
        internal SNet_Player Receiver;
        internal double Before, Intended;
        // 1.19.76: this heal was produced inside a disinfection give, so it is not a health-pack heal at all: the give
        // hands out no supply (it removes infection), and measuring its side effect as a heal would put a denominator
        // nobody asked for on the giver's row (and, inside a bracket, a 血包 on the receiver's).
        internal bool Disinfection;
    }

    // 1.19.76: one `PlayerAgent.GiveDisinfection` this thread is inside. The give is NOT a supply use and nothing is
    // measured around it (see `SupplyEfficiency`): it hands out no ammo, no tool and no health, and 1.19.75's sample
    // for it is deleted. What the scope is for is the one guard the medical figure needs - a heal that ever arrives
    // inside the give is not this application's health pack (`IsDisinfectionGive`).
    //
    // `Slot` is the frame this give published in this thread's `DisinfectionBracket`, so the pop, the nesting and the
    // "nothing is published until the give can name its receiver" rule live in one place
    // (`DisinfectionBracket.Enter`/`Release`) instead of in an assignment made before the reads that can throw.
    internal sealed class DisinfectionScope
    {
        internal DisinfectionBracket.Frame Slot;
        // The receiver the give landed on, read once so the guard compares lookups instead of objects. A give whose
        // receiver could not be named carries `null` and its frame answers for nobody.
        internal SNet_Player Receiver;
    }

    // The gives this machine made and has not seen applied yet, plus the player object each giver lookup
    // belongs to (the ledger itself stays plain numbers so its policy can be exercised without the game).
    private static readonly SupplyGiveLedger Gives = new SupplyGiveLedger();
    private static readonly Dictionary<ulong, SNet_Player> PackUsers = new Dictionary<ulong, SNet_Player>();
    // 1.19.20: the current roster by lookup (for the three network-evidence entry points) and the per-run proofs:
    // local ammo/tool observation by receiver/kind, local medical contribution by receiver, and the host's
    // independent no-medical negative evidence. All are pure managed ledgers reset with the run.
    private static readonly Dictionary<ulong, SNet_Player> RosterPlayers = new Dictionary<ulong, SNet_Player>();
    private static readonly LocalSupplyLedger LocalSupply = new LocalSupplyLedger();
    private static readonly LocalMedicalLedger LocalMedical = new LocalMedicalLedger();
    private static readonly HostMedicalNegative HostNegative = new HostMedicalNegative();
    private static bool _medicalHooksComplete;
    // 1.19.20: the slotted roster's lookups, read on the main thread once per in-level frame. The buffer is cleared
    // before every read and handed to `NoteRoster` synchronously only (it copies the lookups into its own sets and
    // keeps no reference), so the frame path allocates nothing and a stale list can never pose as this frame's
    // roster. A roster larger than the fixed bound simply leaves the extra seats unconfirmed.
    private const int RosterLookupLimit = 16;
    private static readonly List<ulong> RosterLookups = new List<ulong>(8);

    // 1.19.41: the medical pack count. A pack is consumed by the native *application* bracket - `ApplyPack()`
    // for a human, `ApplyPackBot(owner, receiver, item)` for a bot - and never by a heal arriving.
    // `ReceiveAddHealth` cannot tell a health pack from a syringe, a disinfection pack or another mod's
    // giver-sourced heal, which is why the recorded expedition counted 1319 "medical packs" against ~1114
    // units of health that could possibly have been lost. Heals keep their give/receive efficiency
    // measurement below; only the bracket count is a pack.
    private static readonly PackApplyLedger Packs = new PackApplyLedger();
    internal static PackApplyLedger Applications => Packs;
    // Every player this machine can turn a lookup back into a row: the pack's user and each receiver a bracket
    // named, and the receiver of a replicated heal on the evidence path below. Never used to pick a stand-in: a
    // lookup that is not here is a row this machine does not know.
    private static readonly Dictionary<ulong, SNet_Player> PackPlayers = new Dictionary<ulong, SNet_Player>();
    // The one credit rule, with its own record of which applications it already paid out.
    private static readonly MedicalPackCredit Credit = new MedicalPackCredit();
    // 1.19.73: the pack that was opened on ANOTHER machine, proved by a charge really spent from an item this
    // machine identified as a health pack on that player's own (synced) resource-pack slot. The heals from that
    // player pay into it; `MedicalPackEvidence` holds the rule and the bounds, and pays through `Credit`, which is
    // the same write the native bracket uses. A heal on its own is never a pack.
    private static readonly MedicalPackEvidence Remote = new MedicalPackEvidence(Credit, CandidateFor);

    [ThreadStatic] private static AmmoScope _ammo;
    // 1.19.75 closure: one bracket per thread, holding only the gives this thread is really inside. Frames are
    // published by `DisinfectionBracket.Enter` after the give's own reads returned, and popped by the finalizer that
    // receives the scope - so no assignment can leave a give standing on a begin that threw.
    [ThreadStatic] private static DisinfectionBracket _disinfection;
    private static readonly HashSet<string> Logged = new HashSet<string>();

    // This thread's bracket, created on first use: a `[ThreadStatic]` field with an initializer would only ever be
    // initialised for the first thread that touched it.
    private static DisinfectionBracket Brackets => _disinfection ??= new DisinfectionBracket();

    internal static void Reset() { _ammo = null; _disinfection = null; Gives.Clear(); PackUsers.Clear(); PackPlayers.Clear(); Credit.Clear(); Logged.Clear(); Packs.Clear(); Remote.Clear(); ResetCoverage(); }

    // Every give the pack user's own machine makes, in the order it makes them. This is the only place the
    // ammo path still knows who the pack belonged to.
    internal static void NoteGive(PlayerAgent receiver, PlayerAgent giver, float standard, float special, float tool)
    {
        try
        {
            if (GameStateManager.CurrentStateName != eGameStateName.InLevel) return;
            SNet_Player giverOwner = giver != null ? giver.Owner : null;
            if (giverOwner == null)
            {
                Note("ammo-give-null", "an ammo give arrived without a giver agent, so no giver can be named for it: its efficiency is not invented.");
                return;
            }
            SNet_Player receiverOwner = receiver != null ? receiver.Owner : null;
            if (receiverOwner == null) return;
            if (!CombatTracker.ShouldTrack(giverOwner) && !CombatTracker.ShouldTrack(receiverOwner)) return;
            if (!Gives.Register(giverOwner.Lookup, receiverOwner.Lookup, standard, special, tool, Now())) return;
            PackUsers[giverOwner.Lookup] = giverOwner;
            Note("ammo-give", $"an ammo give was recorded on the pack user's machine: giver={giverOwner.Lookup:X}, receiver={receiverOwner.Lookup:X}, shares={standard:0.###}/{special:0.###}/{tool:0.###}; the replicated pickup names only the receiver, so this pair is what will name the giver.");
        }
        catch (Exception error) { AmmoToolProof.NoteCaptureGap(); NoteSupplyGap(0UL, true, true); Note("ammo-give-error", "supply give capture skipped: " + error.Message); }
    }

    // 1.19.41: the native application bracket. `owner` is the pack user on this machine (`ApplyPack()` reads it
    // off the weapon instance, `ApplyPackBot(owner, receiver, item)` carries it as the first argument), and
    // `bot` says which entry point opened it. One bracket, however many receivers it heals, is one pack.
    // A bracket whose user could not be read is still opened and still *returned*: the finalizer pops exactly the
    // bracket the prefix pushed, so an unreadable owner can never leave a stale window open that the next heal -
    // or the next application - would be counted inside. It closes with no pack for any row.
    internal static PackBracket BeginApply(PlayerAgent owner, bool bot)
    {
        try
        {
            if (GameStateManager.CurrentStateName != eGameStateName.InLevel) return null;
            SNet_Player user = owner != null ? owner.Owner : null;
            if (user == null)
            {
                Note("pack-apply-unowned", "a pack was applied and the user could not be read; the bracket is still opened and closed, and it is credited as a pack of no row.");
                return Packs.Begin(0UL, bot);
            }
            if (CombatTracker.ShouldTrack(user)) PackUsers[user.Lookup] = user;
            PackPlayers[user.Lookup] = user;
            Note("pack-apply", "the pack application bracket fired for the first time: a pack is counted by this bracket, never by the heals that follow it.");
            return Packs.Begin(user.Lookup, bot);
        }
        catch (Exception error) { LocalMedical.NoteGap(0UL); HostNegative.NoteUnattributed(); Note("pack-apply-begin", "pack application skipped: " + error.Message); return null; }
    }

    // One `PlayerAgent.GiveHealth(giverAgent, amountRel)` inside the bracket. The receiver is the agent the call
    // landed on, so the same receiver twice inside one application is one give, and one pack stays one pack
    // however many teammates it heals. Two things are never evidence for this pack: a give whose *named* giver is
    // somebody else (rejected and counted as a mismatch), and a give that arrives with no bracket open at all
    // (recorded as an unbracketed heal - a syringe or another mod - never as a pack).
    internal static void NoteHealthGive(PackBracket bracket, PlayerAgent receiver, PlayerAgent giver, float amountRel)
    {
        try
        {
            SNet_Player receiverOwner = receiver != null ? receiver.Owner : null;
            if (receiverOwner == null)
            {
                HostNegative.NoteUnattributed();
                LocalMedical.NoteGap(0UL);
                // 1.19.74 fix: a give that arrives inside an open bracket and cannot even be named is not nothing -
                // it may be this pack's health. It is counted as an unobserved give, so the run stops calling its
                // medical zero a counted zero instead of dropping the fact on the floor.
                if (bracket != null)
                {
                    Packs.NoteUnobservedGive();
                    Note("pack-give-unreadable", "a give arrived inside a pack application and this machine could not read its receiver: it is counted as an unobserved give, so the run's medical zero is no longer claimed as a count.");
                }
                return;
            }
            if (bracket == null)
            {
                if (Packs.NoteUnbracketedGive(receiverOwner.Lookup, amountRel))
                    Note("heal-without-application", "a giver-sourced heal arrived with no pack application open; it is measured for efficiency and never counted as a health pack.");
                // 1.19.20: an unbracketed giver-sourced heal is a potential medical treatment for this receiver
                // (never counted positive); the host's negative proof for them is withdrawn.
                HostNegative.ObservePotentialHeal(receiverOwner.Lookup);
                return;
            }
            // 1.19.76: a heal arriving inside a disinfection give would not be this application's health. The native
            // `GiveDisinfection` contains no heal at all (it calls `ModifyInfection` only - see `SupplyEfficiency`), so
            // this is a guard: if a heal ever does arrive inside one, it is counted as an excluded give - a number in the
            // ledger - instead of becoming the receiver's 血包 or a heal sample of a pack that carries no supply.
            if (IsDisinfectionGive(receiverOwner))
            {
                Packs.NoteExcludedGive(receiverOwner.Lookup, amountRel);
                HostNegative.ObservePotentialHeal(receiverOwner.Lookup);
                Note("disinfection-heal", "a heal arrived inside a disinfection give: it is counted as an excluded give and never as this application's health pack, and it is not measured as a heal either - a disinfection pack is not a supply use and enters no efficiency average.");
                return;
            }
            SNet_Player giverOwner = giver != null ? giver.Owner : null;
            // A named giver that is not the pack's user means this heal did not come from this application.
            bool giverAgrees = giverOwner == null || bracket.Owner == 0UL || giverOwner.Lookup == bracket.Owner;
            if (!Packs.NoteGive(bracket, receiverOwner.Lookup, amountRel, giverAgrees))
            {
                if (!giverAgrees) Note("pack-give-mismatch", "a give named a giver other than the pack's user, so it is not counted as this pack's health.");
                HostNegative.ObservePotentialHeal(receiverOwner.Lookup);
                HostNegative.NoteUnattributed();
                LocalMedical.NoteGap(0UL);
                return;
            }
            // The receiver's own row is what the pack is credited to when the bracket closes.
            PackPlayers[receiverOwner.Lookup] = receiverOwner;
        }
        catch (Exception error)
        {
            // 1.19.74 fix: an exception while capturing a give means this machine does not know what it saw. Inside an
            // open bracket that is an unobserved give, not a silent drop.
            if (bracket != null) Packs.NoteUnobservedGive();
            HostNegative.NoteUnattributed();
            LocalMedical.NoteGap(0UL);
            Note("pack-give", "pack give skipped: " + error.Message + (bracket != null
                ? "; it is counted as an unobserved give, so the run's medical zero is no longer claimed as a count"
                : string.Empty) + ".");
        }
    }

    // Disinfection shares the medical slot and its denominator and is not a health pack. It is recorded as an
    // exclusion, so the exclusion is a number in the ledger instead of a comment beside the patch.
    internal static void NoteExcludedGive(PlayerAgent receiver, float amountRel)
    {
        try
        {
            SNet_Player receiverOwner = receiver != null ? receiver.Owner : null;
            Packs.NoteExcludedGive(receiverOwner != null ? receiverOwner.Lookup : 0UL, amountRel);
            Note("pack-excluded", "a disinfection give reached the pack ledger: it is counted as an excluded give and never as a health pack.");
        }
        catch (Exception) { }
    }

    // The bracket closes. This is the production write: one successful application hands each proven receiver
    // exactly one medical pack on the receiver's own row, through `MedicalPackCredit` - the same function the test
    // suite exercises - and credits the player who applied it nothing. A→B therefore reads A = 0 / B = 1. The
    // item itself was consumed once, which is `Packs`; a pack that healed three teammates is one pack used and
    // three packs received, and the two figures are kept apart on purpose.
    internal static void EndApply(PackBracket bracket, Exception error)
    {
        if (bracket == null) return;
        try
        {
            PackApplyResult result = Packs.End(bracket, error);
            // 1.19.20: the local application-source contribution and the host's negative proof see every bracket
            // result (Applied, Empty, Invalid) before the legacy medical-coverage branch returns.
            LocalApplicationRole role = ApplicationRole(result);
            LocalMedical.Record(result, role);
            NoteHostNegativeApplication(result);
            if (result.Outcome != PackApplyOutcome.Applied)
            {
                Note("pack-apply-" + result.Outcome, "a pack application ended with outcome=" + result.Outcome
                    + (!ReferenceEquals(error, null) ? " (native error)" : string.Empty) + "; gives=" + result.Gives
                    + ", mismatches=" + result.Mismatches + ", unobservedGives=" + result.Unobserved
                    + (result.Outcome == PackApplyOutcome.Invalid && error != null
                        ? "; the application did not complete, so it is counted against the run's medical coverage as an invalid application"
                        : string.Empty)
                    + "; the pack is not counted and no efficiency is fabricated for it.");
                return;
            }
            int credited = Credit.Apply(result, CandidateFor);
            // 1.19.77: the half of this pack the receiving machine has to write itself. `MedicalPackCredit` above writes
            // the rows *this* machine holds; the receiver's own row lives on the receiver's machine, which never ran this
            // native application and therefore never opened a bracket of its own. What is handed on is the same proven
            // result and the same receivers, in a message that names this machine as the giver and each receiving seat as
            // the only row it may be counted on. Nothing is derived from a heal, a disinfection give is not in this result
            // at all (it is never bracketed as a pack - see `NoteHealthGive`), and a bot, this machine's own seat and the
            // pack's user are refused by the rule itself.
            NoteReceipts(result);
            Note("pack-apply-credited", "one pack application: gives=" + result.Gives + ", creditedReceivers=" + credited
                + ", skippedReceivers=" + Credit.LastSkipped + ", mismatchedGives=" + result.Mismatches
                + ", unobservedGives=" + result.Unobserved + ", duplicates=" + result.Duplicates
                + ", intendedRel=" + result.IntendedRel.ToString("0.####")
                + "; the pack's user is credited nothing and each receiver's own row gets one pack.");
        }
        catch (Exception captureError) { LocalMedical.NoteGap(0UL); HostNegative.NoteUnattributed(); Note("pack-apply-end", "pack application result skipped: " + captureError.Message); }
    }

    // 1.19.20: the actual role of the player that opened this local bracket. Only this machine's own player or a
    // bot the host simulates is a local source; an unnamed, mismatched or remote identity is never credited under
    // the host's name (and withdraws that result's contribution completeness conservatively).
    private static LocalApplicationRole ApplicationRole(PackApplyResult result)
    {
        if (result.Owner == 0UL || !TryKnownPlayer(result.Owner, out SNet_Player owner) || owner == null) return LocalApplicationRole.Invalid;
        if (owner.IsLocal) return result.Bot ? LocalApplicationRole.Invalid : LocalApplicationRole.LocalPlayer;
        if (owner.IsBot && SNet.IsMaster) return result.Bot ? LocalApplicationRole.SimulatedBot : LocalApplicationRole.Invalid;
        return LocalApplicationRole.Remote;
    }

    private static bool TryKnownPlayer(ulong lookup, out SNet_Player owner)
    {
        owner = null;
        if (lookup == 0UL) return false;
        try { if (RosterPlayers.TryGetValue(lookup, out owner) && owner != null) return true; }
        catch (Exception) { owner = null; }
        try { return PackPlayers.TryGetValue(lookup, out owner) && owner != null; }
        catch (Exception) { owner = null; return false; }
    }

    // 1.19.20: the three entry points resolve a receiver only from the current slotted roster read, never from a
    // remembered player of another level or a departed seat.
    private static bool RosterPlayer(ulong lookup, out SNet_Player owner)
    {
        owner = null;
        if (lookup == 0UL) return false;
        try { return RosterPlayers.TryGetValue(lookup, out owner) && owner != null; }
        catch (Exception) { owner = null; return false; }
    }

    // The host negative proof: a locally applied pack (even an invalid/mismatched one) is a known/potential medical
    // treatment for its named receivers; an unnamed or unattributable record withdraws everyone.
    private static void NoteHostNegativeApplication(PackApplyResult result)
    {
        try
        {
            if (result.Unobserved > 0 || result.Mismatches > 0) HostNegative.NoteUnattributed();
            if (result.Outcome == PackApplyOutcome.Empty) return;
            IReadOnlyList<ulong> receivers = result.Receivers;
            if (receivers == null || receivers.Count == 0)
            {
                if (result.Outcome == PackApplyOutcome.Invalid) HostNegative.NoteUnattributed();
                return;
            }
            bool any = false;
            for (int i = 0; i < receivers.Count; i++)
            {
                ulong receiver = receivers[i];
                if (receiver == 0UL) { HostNegative.NoteUnattributed(); continue; }
                HostNegative.NoteKnownMedical(receiver);
                any = true;
            }
            if (!any) HostNegative.NoteUnattributed();
        }
        catch (Exception) { HostNegative.NoteUnattributed(); }
    }

    // 1.19.77: hand one proven application to the receipt ledger, so the receiving machines can write their own rows. A
    // failure here is a diagnostic and never a lost pack: this machine's own credit above already happened.
    private static void NoteReceipts(PackApplyResult result)
    {
        try
        {
            int noted = CombatSync.NoteMedicalPackApplied(result, ReceiptTarget);
            if (noted > 0)
                Note("pack-receipt", "the pack application was handed to the receipt channel: receivingSeats=" + noted
                    + "; each of them is told by the machine that applied the pack how many medical packs it has received in this run, and a bot, this machine's own seat and the pack's user are never addressed.");
        }
        catch (Exception error) { Note("pack-receipt-error", "the receipt capture was skipped once: " + error.Message); }
    }

    // The player facts the receipt rule asks about, read off the same players this file's hooks resolved. A lookup this
    // machine cannot name is nobody, and answers for no seat.
    private static MedicalReceiptTarget ReceiptTarget(ulong lookup)
    {
        if (lookup == 0UL || !PackPlayers.TryGetValue(lookup, out SNet_Player owner) || owner == null) return default;
        return new MedicalReceiptTarget { Known = true, InSlot = owner.IsInSlot, IsBot = owner.IsBot, IsLocal = owner.IsLocal };
    }

    // The row a proven receiver's pack is written to. The bracket already proved the receiver, so this only has to
    // answer two questions: is there a row for that lookup, and is the lookup still a slotted player? It is
    // deliberately not `ShouldTrack` - on a client that answers true for its own row only, which is why a client's
    // real application to a remote teammate was dropped instead of shown on that teammate's row. Nothing here
    // publishes a figure, attributes one to another machine, or credits the pack's user as a stand-in.
    private static MedicalRowCandidate CandidateFor(ulong lookup)
    {
        if (lookup == 0UL || !PackPlayers.TryGetValue(lookup, out SNet_Player owner)) return default;
        ImpactCounters row = null;
        try { row = CombatTracker.ObservePlayer(owner).Impact; }
        catch (Exception) { row = null; }
        return new MedicalRowCandidate { Known = row != null, InSlot = owner.IsInSlot, Row = row };
    }

    internal static AmmoScope BeginAmmo(PlayerAgent receiver, PlayerAgent giver)
    {
        Note("ammo-fire", "the ammo give hook fired for the first time: the receiver's pack is measured around the give.");
        return BeginAmmo(receiver?.Owner, giver?.Owner);
    }

    // 1.19.20: the existing `AmmoToolProof.NoteCaptureGap()` stays the legacy global proof; the same gap is also
    // attributed to the local supply ledger by receiver and kind when that is certain (unknown receiver => all).
    private static void NoteSupplyGap(ulong receiver, bool ammo, bool tool)
    {
        try { LocalSupply.NoteGap(receiver, ammo, tool); }
        catch (Exception) { LocalSupply.NoteGlobalGap(); }
    }

    private static void NoteScopeGap(AmmoScope scope)
    {
        try
        {
            if (scope == null) return;
            bool tool = scope.Tool, ammo = scope.Ammo;
            if (!tool && !ammo) { ammo = true; tool = true; }
            NoteSupplyGap(scope.Receiver, ammo, tool);
        }
        catch (Exception) { LocalSupply.NoteGlobalGap(); }
    }

    private static ulong LookupOf(SNet_Player player)
    {
        try { return player != null ? player.Lookup : 0UL; }
        catch (Exception) { return 0UL; }
    }

    private static ulong HealthReceiverLookup(Dam_PlayerDamageBase receiver)
    {
        try
        {
            PlayerAgent agent = receiver != null ? receiver.Owner : null;
            SNet_Player owner = agent != null ? agent.Owner : null;
            return owner != null ? owner.Lookup : 0UL;
        }
        catch (Exception) { return 0UL; }
    }

    private static AmmoScope BeginAmmo(SNet_Player receiver, SNet_Player giver)
    {
        try
        {
            if (GameStateManager.CurrentStateName != eGameStateName.InLevel || receiver == null ||
                (!CombatTracker.ShouldTrack(giver) && !CombatTracker.ShouldTrack(receiver))) return null;
            if (!PlayerBackpackManager.TryGetBackpack(receiver, out PlayerBackpack backpack) || backpack?.AmmoStorage == null)
            {
                AmmoToolProof.NoteCaptureGap();
                NoteSupplyGap(receiver.Lookup, true, true);
                Note("ammo-storage", "supply skipped: receiver ammo storage is unavailable.");
                return null;
            }
            var scope = new AmmoScope { Previous = _ammo, Giver = giver, Receiver = receiver.Lookup, ReceiverOwner = receiver, Storage = backpack.AmmoStorage.Pointer };
            scope.Root = _ammo != null && _ammo.Root.Giver?.Lookup == giver?.Lookup && _ammo.Root.Receiver == receiver.Lookup ? _ammo.Root : scope;
            _ammo = scope;
            return scope;
        }
        catch (Exception error) { AmmoToolProof.NoteCaptureGap(); NoteSupplyGap(LookupOf(receiver), true, true); Note("ammo-begin", "supply capture skipped: " + error.Message); return null; }
    }

    internal static AmmoScope BeginAmmoPacket(pAmmoGive data)
    {
        try
        {
            Note("ammo-packet-fire", "the ammo give packet callback fired for the first time: the receiver is explicit in the packet and the giver is the pack user this machine remembered, never the machine that forwarded the packet.");
            data.targetPlayer.GetPlayer(out SNet_Player receiver);
            if (receiver == null) { AmmoToolProof.NoteCaptureGap(); NoteSupplyGap(0UL, true, true); return null; }
            // A nested native callback - the authority applying the action it just performed - already named
            // the giver; that is the strongest answer and is never overridden by a remembered one.
            SNet_Player scoped = _ammo != null && _ammo.Root.Receiver == receiver.Lookup ? _ammo.Root.Giver : null;
            SNet_Player relayed = null;
            SupplySenderCandidate sender = default;
            if (SNet.IsMaster && ScanReceiveScopePatch.Depth > 0)
            {
                try
                {
                    if (SNet.Replication.TryGetLastSender(out SNet_Player last) && last != null)
                    {
                        relayed = last;
                        sender = new SupplySenderCandidate
                        {
                            Lookup = last.Lookup,
                            Allowed = SupplyGiverRule.SenderAllowed(true, last.IsLocal, last.IsInSlot),
                        };
                    }
                }
                catch (Exception) { }
            }
            Gives.TryResolve(receiver.Lookup, data.ammoStandardRel, data.ammoSpecialRel, data.ammoClassRel, Now(),
                scoped != null ? scoped.Lookup : 0UL, sender, out ulong giverLookup, out SupplyGiverSource source);
            SNet_Player giver = GiverFor(source, scoped, relayed, giverLookup);
            if (Gives.Count == 0) PackUsers.Clear();
            switch (source)
            {
                case SupplyGiverSource.Scope:
                    Note("ammo-giver-scope", "the ammo pickup was named by the nested give that is still running: the giver is the agent that call carried.");
                    break;
                case SupplyGiverSource.Give:
                    Note("ammo-giver-give", "the ammo pickup was named by the give this machine remembered, so a client credits the pack user instead of the master that forwarded the packet.");
                    break;
                case SupplyGiverSource.Sender:
                    Note("ammo-giver-sender", "the ammo pickup was named by the delivery sender on the authority machine, which is the player that asked for the give.");
                    break;
                default:
                    Note("ammo-giver-unknown", "an ammo pickup arrived that this machine never gave and cannot attribute: it is measured, its consumption is credited to the receiver, and no efficiency is fabricated for a giver that is not known here.");
                    break;
            }
            AmmoScope scope = BeginAmmo(receiver, giver);
            // An unattributed pickup that this machine does not track at all (a remote seat echoed to
            // this receive callback) is not a local capture failure; only a measured scope loses its
            // all-zero proof here. A storage/begin failure was already noted by BeginAmmo.
            if (scope != null && source == SupplyGiverSource.None) AmmoToolProof.NoteCaptureGap();
            if (scope != null && source == SupplyGiverSource.None) NoteSupplyGap(scope.Receiver, true, true);
            return scope;
        }
        catch (Exception error) { AmmoToolProof.NoteCaptureGap(); NoteSupplyGap(0UL, true, true); Note("ammo-packet", "supply packet skipped: " + error.Message); return null; }
    }

    private static SNet_Player GiverFor(SupplyGiverSource source, SNet_Player scoped, SNet_Player relayed, ulong lookup)
    {
        switch (source)
        {
            case SupplyGiverSource.Scope: return scoped;
            case SupplyGiverSource.Give: return PackUsers.TryGetValue(lookup, out SNet_Player remembered) ? remembered : null;
            case SupplyGiverSource.Sender: return relayed;
            default: return null;
        }
    }

    internal static AmmoChange CaptureAmmo(PlayerAmmoStorage storage, AmmoType type, float intended)
    {
        if (_ammo == null || storage == null || storage.Pointer != _ammo.Root.Storage || !(intended > 0)) return null;
        if (type != AmmoType.Standard && type != AmmoType.Special && type != AmmoType.Class) return null;
        try
        {
            var root = _ammo.Root;
            root.Tool |= type == AmmoType.Class;
            root.Ammo |= type != AmmoType.Class;
            return new AmmoChange { Root = root, Storage = storage, Type = type, Intended = intended, Before = AmmoTotal(storage, type) };
        }
        catch (Exception error)
        {
            AmmoToolProof.NoteCaptureGap();
            bool toolGap = type == AmmoType.Class;
            NoteSupplyGap(_ammo != null && _ammo.Root != null ? _ammo.Root.Receiver : 0UL, !toolGap, toolGap);
            _ammo.Root.Use.AddChange(double.NaN, 0, intended);
            Note("ammo-before", "supply read failed: " + error.Message);
            return null;
        }
    }

    internal static void CompleteAmmo(AmmoChange change)
    {
        if (change == null) return;
        try { change.Root.Use.AddChange(change.Before, AmmoTotal(change.Storage, change.Type), change.Intended); }
        catch (Exception error)
        {
            AmmoToolProof.NoteCaptureGap();
            bool toolGap = change.Type == AmmoType.Class;
            NoteSupplyGap(change.Root != null ? change.Root.Receiver : 0UL, !toolGap, toolGap);
            change.Root.Use.AddChange(double.NaN, 0, change.Intended);
            Note("ammo-after", "supply read failed: " + error.Message);
        }
    }

    private static double AmmoTotal(PlayerAmmoStorage storage, AmmoType type)
    {
        double total = storage.GetAmmoInPack(type);
        if (type == AmmoType.Standard || type == AmmoType.Special)
            total += storage.GetClipAmmoFromSlot(PlayerAmmoStorage.GetSlotFromAmmoType(type));
        return total;
    }

    internal static void EndAmmo(AmmoScope scope, Exception error)
    {
        if (scope == null) return;
        if (ReferenceEquals(_ammo, scope)) _ammo = scope.Previous;
        // The native call being measured threw. That is a real capture failure even on a nested
        // scope (a throwing receive inside the send scope), so the all-zero proof is withdrawn
        // before any record is written.
        if (error != null) NoteScopeGap(scope);
        if (error != null) { AmmoToolProof.NoteCaptureGap(); return; }
        if (!ReferenceEquals(scope.Root, scope)) return; // Nested packet and sender are one use.
        try
        {
            // A measured scope that closed without a complete applied change (no PickupAmmo evidence,
            // a read that went backwards, or an unreadable share) proves nothing about consumption:
            // it is recorded as unobserved and must not let the run print an all-zero split.
            if (scope.Use.Unmeasured != SupplyUseGap.None) NoteScopeGap(scope);
            if (scope.Use.Unmeasured != SupplyUseGap.None) AmmoToolProof.NoteCaptureGap();
            Record(scope.Giver, scope.Use, scope.Tool ? "tool" : "ammo");
            // 1.19.34: the pack kind the scope observed is the kind the receiver is credited for - a pack that
            // touched the class channel is a tool pack, one that touched only Standard/Special is an ammo pack.
            if (CombatTracker.ShouldTrack(scope.ReceiverOwner))
                scope.Use.RecordConsumption(CombatTracker.ObservePlayer(scope.ReceiverOwner).Impact,
                    scope.Tool ? SupplyPackKind.Tool : SupplyPackKind.Ammo);
        }
        catch (Exception captureError) { AmmoToolProof.NoteCaptureGap(); NoteScopeGap(scope); Note("ammo-record", "supply result skipped: " + captureError.Message); }
    }

    internal static HealthChange CaptureHealth(Dam_PlayerDamageBase receiver, pAddHealthData data)
    {
        try
        {
            // 1.19.20: the host negative proof must see every ReceiveAddHealth that lands on a receiver, before
            // any early return below (state, disinfection guard, unresolved source or giver). A receiver that
            // cannot be named withdraws everyone rather than being treated as no heal.
            HostNegative.ObservePotentialHeal(HealthReceiverLookup(receiver));
            Note("health-fire", "the add health hook fired for the first time: a giver-sourced heal is measured around this callback.");
            if (GameStateManager.CurrentStateName != eGameStateName.InLevel || receiver == null) return null;
            PlayerAgent receiverAgent = receiver.Owner;
            SNet_Player receiverOwner = receiverAgent != null ? receiverAgent.Owner : null;
            // 1.19.76: a heal a disinfection give itself produced would not be a heal of this path at all - the give hands
            // out no supply. (`PlayerAgent.GiveDisinfection` contains no heal at all - see `SupplyEfficiency` - so this is
            // a guard, not a case this release counts on.) The give's scope is published by `BeginDisinfection` and popped
            // by `EndDisinfection`, and nothing is measured around it.
            if (IsDisinfectionGive(receiverOwner)) return new HealthChange { Disinfection = true };
            if (!data.source.TryGet(out var agent)) return null;
            var giver = agent?.TryCast<PlayerAgent>()?.Owner;
            // 1.19.39: the pack's kind is decided here, once, off the packet - a source that resolved to a player agent
            // is a health pack given by a player, and no later tracking test may overwrite that answer.
            bool sourceIsPlayer = giver != null;
            if (!CombatTracker.ShouldTrack(giver) && !CombatTracker.ShouldTrack(receiverOwner)) return null;
            // 1.19.75 (revised): `Dam_PlayerDamageBase.ReceiveAddHealth` (RVA 0x16172F0) is the write itself, and it is
            // the host's alone - its body returns first thing when the `SNet` master byte is clear. What it does there is
            // exactly this decode, on THIS damage object: `pkt.health.Get(this.HealthMax)`, then
            // `min(this.Health + delta, this.HealthMax)`, then a replicated set-health. So the plan is read with the
            // receiver's own maximum (no assumption that the giver's and the receiver's maxima agree, and not the
            // giver's relative `GiveHealth` argument either), and a machine that is not the host takes no sample at
            // all: it changed nothing here, so a 0% read on it would be fabricated.
            double intended = SupplyEfficiency.HealPlan(data.health.Get(receiver.HealthMax));
            double healthMax = receiver.HealthMax;
            double before = receiver.Health;
            if (!SupplyEfficiency.HealMeasurable(SNet.IsMaster, intended, before))
            {
                if (!SNet.IsMaster)
                    Note("health-not-authoritative", "an add-health packet arrived on a machine that is not the host: the native write is the host's own (it decodes `pkt.health.Get(receiver.HealthMax)`, clamps with `min(health + delta, HealthMax)` and replicates a set-health), so nothing changed here and no efficiency sample is taken - a 0% read on this machine would be a fabricated zero.");
                else
                    Note("health-scale-unreadable", "a heal's plan could not be read against the receiver's own health pool (plan=" + intended.ToString("0.###")
                        + ", healthMax=" + healthMax.ToString("0.###") + ", before=" + before.ToString("0.###") + "), so no efficiency is measured for it.");
                return null;
            }
            Note("health-scale", "a heal plan is decoded against the receiver's own health pool: healthMax=" + healthMax.ToString("0.###")
                + ", plan=" + intended.ToString("0.###") + ", relative=" + (healthMax > 0 ? (intended / healthMax).ToString("0.####") : "?")
                + "; the 1.19.74 decode read the same relative share against a hard-coded 100, which is the unit error this release fixes.");
            return new HealthChange { Giver = giver, SourceIsPlayer = sourceIsPlayer, Receiver = receiverOwner, Before = before, Intended = intended };
        }
        catch (Exception error) { Note("health-before", "medical supply skipped: " + error.Message); return null; }
    }

    internal static void CompleteHealth(Dam_PlayerDamageBase receiver, HealthChange change)
    {
        if (change == null) return;
        try
        {
            // 1.19.76: a heal arriving inside a disinfection give answers no question this ledger asks. It is not the
            // give's health (a disinfection give hands out none) and it is not a heal sample for that pack either - the
            // pack is not measured at all. This is a guard: nothing is credited and no health pack is claimed from it.
            if (change.Disinfection)
            {
                Note("disinfection-heal-complete", "the heal of a disinfection give was seen and is not measured as a medical supply use: a disinfection pack is not a supply use at all (it enters no efficiency average), so no heal denominator is invented for it and no health pack is claimed from it.");
                return;
            }
            var use = new SupplyUse();
            use.AddChange(change.Before, receiver.Health, change.Intended);
            // 1.19.41: a giver-sourced heal keeps its give/receive efficiency measurement - the intended units,
            // what actually moved, and the overflow that lowers the ratio - and nothing else. It is no longer
            // counted as a pack of any kind: `ReceiveAddHealth` is the channel medkits, syringes, disinfection
            // and other mods' heals all travel on, so calling it a health pack was the fabrication that turned
            // one expedition into 1319 "medical packs" against ~1114 units of health that could be lost at all.
            // The pack count comes from the native application bracket in `EndApply`.
            Record(change.Giver, use, "medical");
            // 1.19.73: the pack itself. A bracket of this machine is the first answer and `EndApply` already paid
            // it. When there is no bracket because the item was opened on *another* machine - an ordinary teammate
            // who runs no copy of this mod - the credential is that player's own resource-pack slot: an item this
            // machine identified as a health pack, one charge really spent from it, and this heal. That is what
            // `MedicalPackEvidence` decides. The heal alone is never a pack: `ReceiveAddHealth` is also how a
            // syringe another mod applies to a teammate travels (1.19.41).
            if (NoteRemotePack(change, use)) return;
            if (change.SourceIsPlayer && !Packs.Observed)
                Note("heal-without-application", "a giver-sourced heal reached this machine with no pack application bracket observed; it is measured for efficiency and no pack is claimed from it.");
        }
        catch (Exception error) { Note("health-after", "medical supply skipped: " + error.Message); }
    }

    // 1.19.73: one heal this machine did not bracket, handed to the one evidence ledger. Returns whether the
    // evidence path owns this heal - it is now a candidate receiver of a charge this machine read, or it is waiting
    // for one - so the caller does not also print the unbracketed line for a heal something else is deciding about.
    //
    // Every bound that needs the game lives here; the rule itself (`MedicalPackEvidence`) takes plain numbers and
    // writes through `MedicalPackCredit`, so the shipped decision and the tested decision are the same code.
    //
    // 1.19.73 fix (review of the first cut of this release): nothing is credited from this callback. One charge and
    // two giver-sourced heals is not an AOE pack - it can be a pack for one teammate and a syringe another mod
    // applied to another - and this machine holds no native triple naming the pack's real target, so the heal is
    // held as a candidate and the charge's candidate set decides at its close (`SettleRemotePacks`): exactly one
    // distinct receiver is written, two or more is a conflict and no row is written.
    private static bool NoteRemotePack(HealthChange change, SupplyUse use)
    {
        try
        {
            SNet_Player giver = change.Giver;
            SNet_Player receiver = change.Receiver;
            // A heal whose source is not a player - a resource locker, regeneration, a revive, another mod's
            // trickle - names nobody who could have opened a pack.
            if (!change.SourceIsPlayer || giver == null || receiver == null) return false;
            // 1.19.73 fix (closure review): this path belongs to the HOST, and only to the host. On a client
            // `ShouldTrack` already holds only that client's own row, so the one heal this path could ever hand on
            // there is a remote player's pack given to this machine's own seat - a pack 1.19.72 scored from the native
            // bracket alone. Refusing here keeps every client figure of that release exactly as it was instead of
            // adding to it without being asked; the local bracket is untouched either way.
            if (!SNet.IsMaster) return false;
            // The pack this machine opened itself: its own seat, or a bot it simulates. `PackApplicationPatches`
            // brackets both and `EndApply` is that count; the replicated heal must never add a second one beside it.
            if (giver.IsLocal || (SNet.IsMaster && giver.IsBot)) return false;
            if (Packs.Current != null) return false;
            // Only a row this machine publishes is written: the host publishes every slotted player, a client itself.
            if (!CombatTracker.ShouldTrack(receiver)) return false;
            // A pack opened on a full player moved nothing and benefited nobody, exactly like a full ammo pack.
            if (!double.IsFinite(use.Effective) || !(use.Effective > 0)) return false;
            // The row the credit may land on, resolved exactly as the bracket resolves its receivers.
            PackPlayers[receiver.Lookup] = receiver;
            // Read that player's pack again at the heal edge: the ammo-storage sync and this heal travel as separate
            // packets, so either of the two can be the one that shows the spent charge first. A read that fails here
            // ends that player's pairing (`Remote.Unreadable`), and `NoteHeal` then refuses this heal on its own: the
            // two answers are one rule, not two.
            ObserveResourcePack(giver);
            if (!Remote.NoteHeal(giver.Lookup, receiver.Lookup, Now()))
            {
                // 1.19.73 fix (closure review): this machine holds no readable HEALTH-pack baseline for that player -
                // no baseline yet, another kind in the slot, or a read that just failed - so the heal is not held at
                // all. It keeps the efficiency measurement `Record` already made, no pack is claimed from it, and the
                // first charge of whatever pack is read next cannot be asked to pay for it. No candidate line is
                // printed here: the truthful one is the caller's own `heal-without-application`.
                Note("pack-remote-unheld", "a giver-sourced heal from another machine was not held as a pack candidate: this machine holds no readable health-pack baseline for that player (nothing read yet, another pack kind in the slot, or a failed read), so nothing waits for a charge and no later pack can be asked to pay for this heal.");
                return false;
            }
            if (Remote.WaitingOnCharge(giver.Lookup, receiver.Lookup))
                Note("pack-remote-pending", "a giver-sourced heal from another machine's pack is waiting for that player's resource-pack charge (missing charge): nothing is credited, and if no charge is observed inside the pairing window this heal expires instead of being paid by a later pack.");
            else
                Note("pack-remote-candidate", "a giver-sourced heal from another machine was held as a candidate receiver of a health-pack charge this machine read. One pack is written only when that charge's candidate set closes with exactly one distinct receiver; two or more candidates are a conflict and no row is written, and the close is executed by every frame's flush, not by a later callback.");
            return true;
        }
        catch (Exception error)
        {
            Note("pack-remote-note", "the replicated pack was skipped: " + error.Message);
            return false;
        }
    }

    // ---- 1.19.76: the disinfection give's scope (a guard, not a measurement) ---------------------------
    //
    // `PlayerAgent.GiveDisinfection(PlayerAgent giverAgent, float amountRel)` (RVA 0x1304950) spends a pack and
    // applies the write itself in the same call: `pInfection { amount = -amountRel, mode = Add, effect =
    // DisinfectionPack }` handed to `Dam_PlayerDamageBase.ModifyInfection(data, true, true)` (RVA 0x1616490), which
    // adds it to the receiver's own `Infection` and clamps into 0..1. The body contains no heal - no `AddHealth`,
    // no health packet - so the give hands out no ammo, no tool and no health: it is not a supply use.
    //
    // 1.19.76 therefore measures nothing around it. 1.19.75 built one sample per give (its own `amountRel` as the
    // plan, the receiver's infection drop as the delivery) and wrote it with
    // `Record(scope.Giver, use, "disinfection")`, which put a ratio of an infection removal into the same per-use
    // average as the packs that really carry supply - on the giver's row even when the give was spent on himself,
    // and as a 0% when nothing was removed. That sample is deleted, together with everything that only served it:
    // `SupplyEfficiency.DisinfectionPlan`/`Removed`/`DisinfectionApplication`, the receiver's `Damage.Infection`
    // before/after reads, and the `Damage`/`Giver`/`Application` fields of the scope. A disinfection give now adds
    // no use, no intended sum and no mean for anybody - full removal, partial removal, overflow, or nothing removed
    // - and it writes no 0%.
    //
    // What it still publishes is its scope, and one reader uses it: `IsDisinfectionGive` below. A heal that arrives
    // inside the give is not this application's health pack (`CaptureHealth` marks the change, `CompleteHealth`
    // measures nothing), so a disinfection give can never be counted as a 血包 on the receiver's row either. The
    // game's own effect is untouched: nothing in this file writes to the game.
    internal static DisinfectionScope BeginDisinfection(PlayerAgent receiver)
    {
        DisinfectionScope scope = null;
        try
        {
            if (GameStateManager.CurrentStateName != eGameStateName.InLevel || receiver == null) return null;
            scope = new DisinfectionScope();
            // The one read left is the receiver the guard has to answer for, and it happens before anything is
            // published: a give this machine cannot name (`null`, or a lookup of `0`) leaves a frame that answers for
            // nobody, and an exception while resolving it is caught below with nothing standing.
            scope.Receiver = receiver.Owner;
            // Nothing is read for this give any more, so the frame is published as the last step of `Enter` with no
            // read at all - the same one sequence 1.19.75 used, with the measurement taken out of it.
            scope.Slot = Brackets.Enter(scope.Receiver != null ? scope.Receiver.Lookup : 0UL, null);
            Note("disinfection-give", "a disinfection give was bracketed: it applies its own infection write (amount=-amountRel, mode=Add, effect=DisinfectionPack, ModifyInfection in the same call) and is not a supply use, so no efficiency sample is taken for it, no health pack is claimed from it, and the scope exists only so a heal arriving inside it can never be counted as this application's health.");
            return scope;
        }
        catch (Exception error)
        {
            // A begin that threw still leaves nothing standing: `Release` pops only while this give's own frame is
            // the one on top, so an outer give's scope survives and nothing filters the receiver's later medical.
            Brackets.Release(scope != null ? scope.Slot : null);
            Note("disinfection-begin", "disinfection scope skipped: " + error.Message);
            return null;
        }
    }

    // The call returned (or threw). The only thing left is to take this give's own frame back: nothing is measured,
    // nothing is credited, and nothing is left pending.
    internal static void EndDisinfection(DisinfectionScope scope)
    {
        if (scope == null) return;
        // 1.19.75 closure, kept: the pop asks the bracket for this give's own frame, and the bracket releases it only
        // while it is the one on top. A nested give therefore restores exactly the scope it was opened inside, and a
        // stale frame can never take an outer give's place away.
        DisinfectionBracket bracket = _disinfection;
        if (bracket != null) bracket.Release(scope.Slot);
    }

    // Is this thread inside a disinfection give for that receiver? A heal arriving inside one belongs to the give and
    // never to a health pack on the receiver's row. `GiveDisinfection` itself contains no heal, so this is a guard
    // rather than a case this release counts on - and it is answered by this thread's bracket, which only answers
    // with a give that is really open, so a begin that threw cannot filter a later heal of the same receiver either
    // (that leak is what `DisinfectionBracket.Enter` exists to prevent). It is the only reader of a give's scope
    // now: the pack itself is not measured at all (1.19.76).
    private static bool IsDisinfectionGive(SNet_Player receiver)
    {
        if (receiver == null || receiver.Lookup == 0UL) return false;
        DisinfectionBracket bracket = _disinfection;
        return bracket != null && bracket.Inside(receiver.Lookup);
    }

    // 1.19.73: the credential itself. `ResourcePackReading` is read off that player's own (synced) backpack, so it
    // is the item the game really has in their resource-pack slot - the same trio the installed ForgeCore mod reads
    // for a teammate's gear card (`ForgeUI.TeammateGearReading.PackOf`/`ReadPackKind`): the pack item's
    // `m_packType`, the item's identity, and `PlayerAmmoStorage.ResourcePackAmmo.BulletsInPack` as the charges that
    // are left. Nothing is written to the game, and an unreadable hop is reported to the ledger as a break instead of
    // being read as "no change" (review of the first cut: silence here let a heal that waited on the old item be paid
    // by whatever this machine read next).
    internal static void ObserveResourcePack(SNet_Player owner)
    {
        try
        {
            if (GameStateManager.CurrentStateName != eGameStateName.InLevel || owner == null) return;
            // This machine's own seat and the bots it simulates are bracketed here, so their charges are never
            // evidence this path may spend.
            if (owner.IsLocal || (SNet.IsMaster && owner.IsBot)) return;
            if (!TryReadResourcePack(owner, out ResourcePackReading reading))
            {
                // 1.19.73 fix: a failed read is not silence. The ledger drops this player's baseline, its open
                // candidate set and the heals that were waiting for a charge, so nothing crosses the gap.
                Remote.Unreadable(owner.Lookup, Now());
                Note("pack-remote-unreadable", "a player's resource pack could not be read on this machine (no backpack, no pack item, or not the game's own pack item), so its charges prove nothing here and the pairing was severed; a heal that was waiting cannot be paid by the next pack this machine reads.");
                return;
            }
            PackReadingEvent observed = Remote.Observe(owner.Lookup, reading, Now());
            if (reading.SlotCleared && observed == PackReadingEvent.SpentHealthPack)
                Note("pack-remote-charge-cleared", "a health pack's last charge cleared the slot after its readable count dropped from 1 to 0; the baseline was kept for that last charge and it can be paired with one receiver, never with a swapped item or a zero.");
            if (observed == PackReadingEvent.SpentHealthPack)
                Note("pack-remote-charge", "a health pack charge was really spent on another machine: charges=" + Remote.Charges + ", credited=" + Remote.Packs + ", conflicts=" + Remote.Conflicts + ", unpaired=" + Remote.Unpaired + ", unmatched=" + Remote.Unmatched + ", skipped=" + Remote.Skipped + ", duplicates=" + Remote.Duplicates + ", breaks=" + Remote.Breaks + "; the row is written when this charge's candidate set closes (the pairing window, the next charge, or a frame's flush), and only if exactly one receiver is in it.");
            else if (observed == PackReadingEvent.SpentOtherPack)
                Note("pack-remote-other", "a charge of a resource pack that is not a health pack was spent on another machine; it is not counted as one, which is what keeps an ammo pack or a tool refill out of the medical figure, and it severed the pairing so a heal that waited for a health pack cannot be paid here.");
            else if (observed == PackReadingEvent.Ambiguous)
                Note("pack-remote-ambiguous", "a resource pack's charge count dropped by more than one application can explain, so it is read as a baseline, no pack is claimed from it, and the heals that waited for a charge were dropped.");
            else if (observed == PackReadingEvent.Refilled)
                Note("pack-remote-refilled", "another machine's resource-pack slot was refilled: the wait for the old pack is dropped, because a heal before a refill is not evidence about the pack that arrived after it.");
            else if (observed == PackReadingEvent.Swapped)
                Note("pack-remote-swapped", "another machine's resource-pack slot now holds a different item: the previous item's candidate set was closed and the heals still waiting for it were dropped, so a syringe's patient from a tool-pack slot can never be paid by the health pack opened next.");
            else if (observed == PackReadingEvent.Retyped)
                Note("pack-remote-retyped", "the item in another machine's resource-pack slot changed kind (the same item, another pack type): the pairing was severed for the same reason a replacement is.");
            else if (observed == PackReadingEvent.Unreadable)
                Note("pack-remote-sample-unreadable", "[MEDICAL TRACE] a resource pack sample could not be read (the slot holds no item while its readable charge count does not explain a last charge, or the count is unreadable); the pairing was severed and no remote pack was counted.");
        }
        catch (Exception error)
        {
            // 1.19.73 fix (closure review): a hop that threw is the same failed read as a hop that answered false, and
            // it must not leave the old baseline standing. The ledger is told here too, so "the read failed" cannot
            // mean "the old state is still true" on this path and "the pairing is severed" on the other.
            ulong ownerLookup = 0UL;
            try { if (owner != null) ownerLookup = owner.Lookup; } catch (Exception) { }
            if (ownerLookup != 0UL) Remote.Unreadable(ownerLookup, Now());
            Note("pack-remote-observe", "the resource pack reading was skipped: " + error.Message + "; a read that threw is a failed read, so that player's baseline and any heal waiting on it were dropped" + (ownerLookup == 0UL ? " - and the player could not even be named, so nothing could be reported to the ledger" : string.Empty) + ".");
        }
    }

    // The same reading, keyed the way a storage sync names its owner (`pAmmoStorageData.PlayerLookup`).
    internal static void ObserveResourcePack(ulong lookup)
    {
        if (lookup == 0UL) return;
        try
        {
            if (!PlayerBackpackManager.TryGetBackpack(lookup, out PlayerBackpack backpack) || backpack?.Owner == null)
            {
                // 1.19.73 fix: the sync fired for a player this machine cannot resolve yet. That is a break for that
                // player, not silence - see `Remote.Unreadable`.
                Remote.Unreadable(lookup, Now());
                Note("pack-remote-lookup-unreadable", "a storage sync named a player whose backpack this machine cannot resolve, so that player's pack baseline and any heal waiting on it were dropped instead of being carried onto the next reading.");
                return;
            }
            ObserveResourcePack(backpack.Owner);
        }
        catch (Exception error)
        {
            // The same unification: whatever threw inside this overload or inside the reading it delegates to is a
            // failed read for the player this sync named, so it severs the pairing instead of keeping the old state.
            Remote.Unreadable(lookup, Now());
            Note("pack-remote-lookup", "the resource pack reading was skipped: " + error.Message + "; a read that threw is a failed read, so that player's baseline and any heal waiting on it were dropped.");
        }
    }

    // 1.19.73: the maturity flush. A charge's candidate set can only be decided once it can no longer grow, and the
    // case this exists for is the one with *no further callback at all*: the last heal of an expedition must still be
    // settled. Production calls this from `PanelBehaviour.Update` once per frame, before `CombatTracker.ObserveState`
    // snapshots the settlement rows, so the page always sees a set that has already matured and a window is never left
    // open to be discovered as ambiguous later - nor carried into the next expedition (`SupplyTracker.Reset` clears it).
    internal static void SettleRemotePacks()
    {
        try
        {
            long credited = Remote.Packs, conflicts = Remote.Conflicts, unpaired = Remote.Unpaired, unmatched = Remote.Unmatched, skipped = Remote.Skipped;
            Remote.Settle(Now());
            if (Remote.Packs != credited)
                Note("pack-remote-credited", "a health-pack charge that was spent on another machine closed with exactly one receiver: that row is credited one pack (packs=" + Remote.Packs + ", skipped=" + Remote.Skipped + "), and the player who opened it keeps only the efficiency this machine always measured.");
            if (Remote.Conflicts != conflicts)
                Note("pack-remote-conflict", "a health-pack charge that was spent on another machine closed with more than one candidate receiver, so it is dropped instead of being written to all of them or guessed onto one: a pack for B and a syringe for A travel the same heal channel, and this machine holds no native target triple to tell them apart (conflicts=" + Remote.Conflicts + ").");
            if (Remote.Unpaired != unpaired)
                Note("pack-remote-unpaired", "a health-pack charge that was spent on another machine closed with no heal this machine saw, so nothing is claimed from it (unpaired=" + Remote.Unpaired + ").");
            if (Remote.Unmatched != unmatched)
                Note("pack-remote-unmatched", "a giver-sourced heal from another machine never met a charge inside the pairing window and expired (missing charge, unmatched=" + Remote.Unmatched + "); it was not paid by a later pack.");
            if (Remote.Skipped != skipped)
                Note("pack-remote-skipped", "a closed charge named a receiver whose row this machine does not hold or no longer holds in a slot, so it is counted and not written anywhere else (skipped=" + Remote.Skipped + ").");
        }
        catch (Exception error) { Note("pack-remote-settle", "the pack maturity flush was skipped: " + error.Message); }
    }

    // ---- 1.19.74: the medical column's coverage ---------------------------------------------------------
    //
    // `MedicalCoverage` decides whether a row's medical figure is a complete count, and its rule - with the run's own
    // anchor and roster state machine (`MedicalRunAnchor`) - is pure. This is the only place the game's own facts are
    // read for it, and there are three of them:
    //
    //   the run's edge      `BeginMedicalRun` is called from the same `CombatTracker.ObserveState` reset edge that
    //                       starts the round, with the same reading `SquadSpawns.Begin` takes: only a reset raised by
    //                       `Generating` means this machine was waiting for the level, so only then did the run begin
    //                       here. A mod loaded into a level already running gets a reset raised from `InLevel`, and it
    //                       may report its own observation but never the whole run.
    //   the authority       every in-level frame hands in whose host this machine is right now. Losing it inside the
    //                       run is permanent for that run: the applications before the migration were bracketed on the
    //                       other machine.
    //   the roster          read once per in-level frame and merged monotonically. A `null` entry is a legal empty
    //                       seat; a seat that is neither this machine's nor a bot the host simulates refuses the run; a
    //                       seat nobody can name, a roster that names nobody after one that did, and a read that threw
    //                       are gaps. A gap is never withdrawn by a later frame that happens to look complete, which is
    //                       what "the roster resolved once, so the row is exact" got wrong.
    //
    // The roster is only read while the level is up - a seat that arrives after the expedition has ended cannot have
    // healed anybody in it - and a level that has not opened its slots yet is not a gap: it simply gives no answer yet,
    // so a run is never locked out of its own coverage by a read that was not due.
    private static readonly MedicalRunAnchor Anchor = new MedicalRunAnchor();

    // The diagnostic's own state, so a refusal is one line per *change of answer* instead of one line per frame with
    // the reason hidden behind the first one (`Note` deduplicates by key, and a per-frame string built before that
    // call was the cost). The run's answer is written once more when it settles, which is what a reader needs when the
    // expedition is over and the frame that flipped is long gone.
    private static bool _coverageLoggedAny, _coverageLoggedCovered, _coverageFinalLogged;
    private static string _coverageLoggedReason = string.Empty;
    // Per-run proof for the local ammo/tool capture path: the six `SupplyPatches` slots are verified
    // once at the run's own edge, and any capture gap observed in the run is sticky until Reset.
    private static readonly SupplyCaptureProof AmmoToolProof = new SupplyCaptureProof();

    // The expedition's own edge. Called from `CombatTracker.ObserveState` right where the run resets.
    internal static void BeginMedicalRun(bool isMaster, bool fromGenerating)
    {
        Anchor.Begin(isMaster, fromGenerating);
        LocalSupply.Begin(isMaster, fromGenerating);
        LocalMedical.Begin(isMaster, fromGenerating);
        HostNegative.Begin(isMaster, fromGenerating);
        VerifyAmmoToolHooks();
    }

    private static void ResetCoverage()
    {
        Anchor.Clear();
        AmmoToolProof.Reset();
        LocalSupply.Reset();
        LocalMedical.Reset();
        HostNegative.Reset();
        RosterPlayers.Clear();
        _medicalHooksComplete = false;
        _coverageLoggedAny = _coverageLoggedCovered = _coverageFinalLogged = false;
        _coverageLoggedReason = string.Empty;
    }

    // One read of the slotted roster, handed to the anchor as the three counts it can reason about. A refusal already
    // latched in this run is not re-read by the anchor; the new ledgers still see every frame's answer (complete,
    // unreadable or unknown) so an earlier frame can never paper over a gap.
    private static void ReadRosterEvidence()
    {
        bool anchorNeedsRead = Anchor.Roster != MedicalRosterEvidence.RemoteSeatSeen && Anchor.Roster != MedicalRosterEvidence.Gap;
        if (SNet.Current == null || SNet.Slots?.SlottedPlayers == null)
        {
            // Not opened yet, or not readable at all. `NoteRosterRead(0, ...)` claims nothing, and the anchor only
            // counts it as a gap when a read that did open came before it. The new ledgers treat it as a gap, and the
            // cached roster is dropped first: an unreadable read never hands the previous frame's lookups to them.
            RosterPlayers.Clear();
            if (anchorNeedsRead) Anchor.NoteRosterRead(0, false, false);
            LocalSupply.NoteRoster(false, false, null);
            HostNegative.NoteRoster(false, false, null);
            return;
        }
        int named = 0;
        bool remote = false, unknown = false;
        // Rebuilt from this frame's own slotted players only (no wrapper of a departed seat or an earlier level is
        // kept) and filled into the reused main-thread buffer instead of allocating a list every frame. `NoteRoster`
        // copies what it reads and keeps no reference to the buffer.
        RosterPlayers.Clear();
        RosterLookups.Clear();
        foreach (SNet_Player owner in SNet.Slots.SlottedPlayers)
        {
            if (owner != null && owner.Lookup != 0UL)
            {
                RosterPlayers[owner.Lookup] = owner;
                if (RosterLookups.Count < RosterLookupLimit) RosterLookups.Add(owner.Lookup);
            }
            // A `null` entry is a legal empty seat; this machine's own seat and every bot the host simulates are
            // accounted for whatever their lookup is; a seat of another machine is a refusal; and a seat that is
            // occupied but cannot be named at all is an *unknown* occupancy, which is neither of those.
            if (owner == null) continue;                                // a legal empty seat
            if (owner.IsLocal || owner.IsBot) { named++; continue; }     // this machine's seat, or a simulated bot
            if (owner.Lookup == 0UL) { unknown = true; continue; }       // occupied, and nobody this machine can name
            named++;
            remote = true;
        }
        if (anchorNeedsRead) Anchor.NoteRosterRead(named, remote, unknown);
        LocalSupply.NoteRoster(true, unknown, RosterLookups);
        HostNegative.NoteRoster(true, unknown, RosterLookups);
    }

    internal static MedicalCoverageFacts CoverageFacts()
    {
        // A run that has settled keeps the answer it settled with: the lobby authority of the next screen is not
        // evidence about the expedition that just ended.
        if (Anchor.Frozen) return Anchor.Settled;
        bool master;
        try
        {
            master = SNet.IsMaster;
            if (GameStateManager.CurrentStateName == eGameStateName.InLevel)
            {
                Anchor.NoteFrame(master);
                LocalSupply.NoteFrame(master);
                LocalMedical.NoteFrame(master);
                HostNegative.NoteFrame(master);
                ReadRosterEvidence();
            }
        }
        catch (Exception error)
        {
            // A fact this machine could not read is never assumed: the authority is not claimed and the roster read is
            // recorded as a gap, so the answer is "no coverage" (which prints `?`) instead of an assumption.
            Anchor.NoteRosterGap();
            LocalSupply.NoteGlobalGap();
            LocalMedical.NoteGap(0UL);
            HostNegative.NoteUnattributed();
            Note("pack-coverage-read", "the medical coverage facts could not be read on this frame: " + error.Message
                + "; the roster read is counted as a gap and the authority is not claimed, so every row this machine did not credit keeps its `?` for the rest of the run.");
            master = false;
        }
        MedicalCoverageFacts facts = Anchor.Facts(master,
            PackApplicationPatches.HumanApplyInstalled,
            PackApplicationPatches.BotApplyInstalled,
            PackApplicationPatches.HealthGiveInstalled,
            Packs.UnownedBrackets,
            Packs.InterruptedBrackets,
            Packs.MismatchedGives,
            Packs.UnobservedGives,
            Credit.Skipped,
            Packs.UnbracketedGives);
        if (!Anchor.Frozen && IsSettlementState())
        {
            Anchor.Freeze(facts);
            LocalSupply.Freeze();
            LocalMedical.Freeze();
            HostNegative.Freeze();
        }
        return Anchor.Frozen ? Anchor.Settled : facts;
    }

    private static bool IsSettlementState()
    {
        try
        {
            eGameStateName state = GameStateManager.CurrentStateName;
            return state == eGameStateName.ExpeditionSuccess || state == eGameStateName.ExpeditionFail;
        }
        catch (Exception) { return false; }
    }

    // 1.19.20: the cached roster wrappers are native IL2CPP players of the level they were read in. A disconnect
    // back to the lobby never runs the run-edge reset, so once the game is outside both the level and its
    // settlement screen the roster is dropped instead of letting the entry points answer for departed seats. The
    // settlement frames keep the last in-level roster, because the settled answers are read from it.
    private static void DropDepartedRoster()
    {
        if (RosterPlayers.Count == 0) return;
        try
        {
            eGameStateName state = GameStateManager.CurrentStateName;
            if (state == eGameStateName.InLevel || IsSettlementState()) return;
        }
        catch (Exception) { }
        RosterPlayers.Clear();
    }

    // The flush's own neighbour, called from `PanelBehaviour.Update` on the frame right after `SettleRemotePacks` and
    // before `CombatTracker.ObserveState` snapshots the settlement rows, so the page and the HUD print the same answer.
    // It never writes a figure and never withdraws a pack this machine credited - it only answers whether a row's
    // medical zero is a counted zero (`MedicalCoverage`) or an absence (`?`), and it can answer `?` again when the run
    // stops being covered (a seat from another machine joins, the host migrates, a give inside a bracket could not be
    // read). A giver-sourced heal with no bracket at all is *not* on that list: it is a syringe
    // or another mod's heal, and it is reported as a diagnostic without withdrawing the answer.
    internal static void RefreshMedicalCoverage()
    {
        MedicalCoverageFacts facts = CoverageFacts();
        bool covered = MedicalCoverage.Complete(facts);
        // Cached per-run proof; the frame path only reads fields, never runs reflection or allocates.
        bool zeroKinds = covered && AmmoToolProof.Complete;
        DropDepartedRoster();
        try
        {
            foreach (CombatPlayer player in CombatTracker.Store.Players)
            {
                player?.Impact?.SetMedicalCoverage(covered);
                player?.Impact?.SetZeroSupplyKindsCoverage(zeroKinds);
            }
        }
        catch (Exception error)
        {
            AmmoToolProof.NoteCaptureGap();
            LocalSupply.NoteGlobalGap();
            LocalMedical.NoteGap(0UL);
            HostNegative.NoteUnattributed();
            Note("pack-coverage-refresh", "the medical coverage refresh was skipped: " + error.Message + "; every row this machine did not credit itself keeps its `?`.");
            return;
        }
        NoteCoverageChange(facts, covered);
    }

    // The local ammo/tool hooks are verified once per run at the run's own edge, off the frame path.
    // `SupplyPatches` must register all six slots on their own native targets: GiveAmmoRel's
    // Prefix+Finalizer, ReceiveAmmoGive's Prefix+Finalizer, and PickupAmmo's Prefix+Postfix. Each
    // entry must be that patch class's own method, not merely some method on the same class; a
    // prefix without its closing finalizer (or a pickup prefix without its postfix) cannot confirm
    // an all-zero split.
    private static void VerifyAmmoToolHooks()
    {
        SupplyPatchSlot slots = SupplyPatchSlot.None;
        try
        {
            slots |= SupplyPatchSlots(typeof(PlayerAgent), nameof(PlayerAgent.GiveAmmoRel), typeof(SupplyAmmoSenderPatch),
                SupplyPatchSlot.SenderPrefix, SupplyPatchSlot.None, SupplyPatchSlot.SenderFinalizer);
            slots |= SupplyPatchSlots(typeof(PlayerBackpackManager), nameof(PlayerBackpackManager.ReceiveAmmoGive), typeof(SupplyAmmoReceiverPatch),
                SupplyPatchSlot.ReceiverPrefix, SupplyPatchSlot.None, SupplyPatchSlot.ReceiverFinalizer);
            slots |= SupplyPatchSlots(typeof(PlayerAmmoStorage), nameof(PlayerAmmoStorage.PickupAmmo), typeof(SupplyNativeAmmoPatch),
                SupplyPatchSlot.PickupPrefix, SupplyPatchSlot.PickupPostfix, SupplyPatchSlot.None);
        }
        catch (Exception) { slots = SupplyPatchSlot.None; }
        AmmoToolProof.Verify(slots);
        // 1.19.20: the host negative proof relies on the heal entry point (`SupplyMedicalHookProbe`) and on all
        // three application/give entry points: without them a locally applied pack could go unseen and the run
        // would call its medical zero proven. All four flags are read once here, at the run edge.
        _medicalHooksComplete = SupplyMedicalHookProbe.Installed()
            && PackApplicationPatches.HumanApplyInstalled && PackApplicationPatches.BotApplyInstalled
            && PackApplicationPatches.HealthGiveInstalled;
        HostNegative.NoteHooks(_medicalHooksComplete);
        Note("ammo-hooks", "local ammo/tool capture hooks verified at the run edge: slots=" + slots
            + "; complete=" + AmmoToolProof.HooksComplete + "; checked once for this run.");
    }

    private static SupplyPatchSlot SupplyPatchSlots(Type target, string method, Type patch,
        SupplyPatchSlot prefix, SupplyPatchSlot postfix, SupplyPatchSlot finalizer)
    {
        System.Reflection.MethodInfo info = AccessTools.Method(target, method);
        HarmonyLib.Patches patches = info != null ? Harmony.GetPatchInfo(info) : null;
        if (patches == null) return SupplyPatchSlot.None;
        SupplyPatchSlot slots = SupplyPatchSlot.None;
        if (HasPatch(patches.Prefixes, patch, "Prefix")) slots |= prefix;
        if (HasPatch(patches.Postfixes, patch, "Postfix")) slots |= postfix;
        if (HasPatch(patches.Finalizers, patch, "Finalizer")) slots |= finalizer;
        return slots;
    }

    private static bool HasPatch(System.Collections.Generic.IReadOnlyList<HarmonyLib.Patch> entries, Type patch, string method)
    {
        if (entries == null) return false;
        for (int index = 0; index < entries.Count; index++)
        {
            System.Reflection.MethodInfo info = entries[index]?.PatchMethod;
            if (info != null && info.DeclaringType == patch && info.Name == method) return true;
        }
        return false;
    }

    // 1.19.74 fix: the diagnostic is keyed on the *answer*, and the message is only built when the answer changed.
    // The refusal's reason is part of the key, so a second, different reason is its own line instead of being swallowed
    // by the first one - and `Describe` (the counters) is only reached inside that branch.
    private static void NoteCoverageChange(MedicalCoverageFacts facts, bool covered)
    {
        string reason = covered ? "complete" : MedicalCoverage.Reason(facts);
        if (!_coverageLoggedAny || covered != _coverageLoggedCovered
            || !string.Equals(reason, _coverageLoggedReason, StringComparison.Ordinal))
        {
            _coverageLoggedAny = true;
            _coverageLoggedCovered = covered;
            _coverageLoggedReason = reason;
            if (covered)
                Note("medical-coverage-complete", "the medical figure of every row of this run is a counted figure here: this machine was the host for the whole run, it began on the level's own generation, it brackets both pack applications and the give, no other machine has a seat in this roster, and no application, give or write of the run was lost - so a row no pack healed prints a counted 0 instead of `?`, and a row this machine credited a pack to keeps that count.");
            else
                Note("medical-coverage-refused-" + reason, "the medical figure stays `?` on every row this machine did not credit a pack itself: refused="
                    + MedicalCoverage.Describe(facts)
                    + "; a zero is only printed where this machine proved it saw every pack application of the run, so a run that began elsewhere, migrated its host, lost the roster, is missing an entry point or lost an application/give keeps the absence instead of claiming a count.");
        }
        // The run's own summary, once, when the expedition has settled: the state at the edge it settled on, plus every
        // counter, is what makes "why is this cell still `?`" answerable after the fact.
        if (Anchor.Frozen && !_coverageFinalLogged)
        {
            _coverageFinalLogged = true;
            Note("medical-coverage-final", "the expedition settled with the medical column covered=" + (covered ? "true" : "false")
                + ", refused=" + MedicalCoverage.Describe(facts)
                + ", anchored=" + facts.Anchored + ", authority=" + facts.Authority + ", roster=" + facts.Roster
                + ", entryPoints=" + facts.HumanApplication + "/" + facts.BotApplication + "/" + facts.HealthGive
                + ", unclaimedGives=" + facts.UnclaimedGives
                + " (a giver-sourced heal with no bracket of this machine - a syringe, another mod's trickle, a direct heal - is measured and reported, never counted as a pack and never a refusal)"
                + "; this is the answer the settlement rows were written with, and the lobby's authority afterwards cannot change it.");
        }
    }

    private static bool TryReadResourcePack(SNet_Player owner, out ResourcePackReading reading)
    {
        reading = default;
        if (!PlayerBackpackManager.TryGetBackpack(owner, out PlayerBackpack backpack) || backpack?.AmmoStorage == null) { Note("pack-read-missing-backpack", "[MEDICAL TRACE] missing backpack/storage; no remote pack counted"); return false; }
        InventorySlotAmmo charges = backpack.AmmoStorage.ResourcePackAmmo;
        if (charges == null) { Note("pack-read-missing-charges", "[MEDICAL TRACE] missing pack charges; no remote pack counted"); return false; }
        if (!backpack.TryGetBackpackItem(InventorySlot.ResourcePack, out BackpackItem slot) || slot == null)
        {
            // 1.19.99: the last charge clears the slot while the player's resource-pack charge count stays readable.
            // The pure ledger accepts only a 1 -> 0 drop on its own identified health pack as that last charge.
            reading = new ResourcePackReading { Known = true, SlotCleared = true, Uses = charges.BulletsInPack };
            return true;
        }
        var item = slot.Instance;
        ResourcePackFirstPerson pack = item != null ? item.TryCast<ResourcePackFirstPerson>() : null;
        List<int> prefabKinds = pack == null ? LoadedPrefabKinds(slot.ItemID) : null;
        if (!ResourcePackKindResolver.TryResolve(pack != null, pack != null ? (int)pack.m_packType : 0, prefabKinds, out int packType))
        {
            if (prefabKinds != null && prefabKinds.Count > 1)
                Note("pack-read-prefab-conflict", "[MEDICAL TRACE] the loaded prefabs of this item id name more than one native pack kind; no remote pack counted from a conflicting kind.");
            Note("pack-read-unverified-kind", "[MEDICAL TRACE] synchronized item has no verified native pack kind; no remote pack counted");
            return false;
        }
        if (pack == null)
            Note("pack-read-prefab-kind", "[MEDICAL TRACE] synchronized pack instance has no first-person component; its kind was resolved from the loaded prefabs of the same item id (m_packType agrees), so its charges can be paired with one receiver.");
        reading = new ResourcePackReading
        {
            Known = true,
            Item = item != null ? item.Pointer.ToInt64() : slot.Pointer.ToInt64(),
            ItemId = slot.ItemID,
            Uses = charges.BulletsInPack,
            PackType = packType,
        };
        return true;
    }

    // 1.19.99: the same item's loaded prefabs, not a name/path/id table and never instantiated. Both the pickup
    // and first-person prefab components carry the game's serialized `m_packType`; a conflict resolves to no kind.
    private static List<int> LoadedPrefabKinds(uint itemId)
    {
        var kinds = new List<int>();
        if (itemId == 0u) return kinds;
        CollectPrefabKinds(itemId, ItemMode.Pickup, kinds);
        CollectPrefabKinds(itemId, ItemMode.FirstPerson, kinds);
        return kinds;
    }

    private static void CollectPrefabKinds(uint itemId, ItemMode mode, List<int> kinds)
    {
        try
        {
            if (!ItemSpawnManager.ItemHasMode(itemId, mode)) return;
            Il2CppSystem.Collections.Generic.List<UnityEngine.GameObject> prefabs = ItemSpawnManager.GetItemPrefabs(itemId, mode);
            if (prefabs == null) return;
            for (int index = 0; index < prefabs.Count; index++)
            {
                UnityEngine.GameObject prefab = prefabs[index];
                if (prefab == null) continue;
                ResourcePackPickup pickup = prefab.GetComponent<ResourcePackPickup>();
                if (pickup == null) pickup = prefab.GetComponentInChildren<ResourcePackPickup>(includeInactive: true);
                if (pickup != null) kinds.Add((int)pickup.m_packType);
                ResourcePackFirstPerson pack = prefab.GetComponent<ResourcePackFirstPerson>();
                if (pack == null) pack = prefab.GetComponentInChildren<ResourcePackFirstPerson>(includeInactive: true);
                if (pack != null) kinds.Add((int)pack.m_packType);
            }
        }
        catch (Exception) { }
    }

    // 1.19.20 network supply evidence. The three production entry points read only cached per-run state; the frame
    // path does no reflection, and Reset/BeginMedicalRun own the lifecycle of every ledger below. A receiver is
    // resolved only from the current roster read (`RosterPlayers`), never a remembered player from another level.
    internal static byte LocalSupplyMask(ulong receiver)
    {
        if (receiver == 0UL) return 0;
        try
        {
            bool master = SNet.IsMaster;
            bool known = RosterPlayer(receiver, out SNet_Player owner);
            bool inSlot = known && owner.IsInSlot;
            bool isLocal = known && owner.IsLocal;
            bool isBot = known && owner.IsBot;
            byte mask = LocalSupply.Mask(receiver, isLocal, isBot, inSlot, master, AmmoToolProof.HooksComplete);
            if (known && inSlot && LocalMedical.Complete(receiver, _medicalHooksComplete, master))
                mask |= LocalSupplyBits.Medical;
            return mask;
        }
        catch (Exception)
        {
            LocalSupply.NoteGlobalGap();
            LocalMedical.NoteGap(0UL);
            HostNegative.NoteUnattributed();
            return 0;
        }
    }

    internal static long LocalMedicalContribution(ulong receiver)
    {
        try { return receiver != 0UL ? LocalMedical.Contribution(receiver) : 0L; }
        catch (Exception) { LocalMedical.NoteGap(0UL); return 0L; }
    }

    internal static bool HostCanConfirmNoMedical(ulong receiver)
    {
        if (receiver == 0UL) return false;
        try
        {
            bool master = SNet.IsMaster;
            bool known = RosterPlayer(receiver, out SNet_Player owner);
            bool inSlot = known && owner.IsInSlot;
            return HostNegative.CanConfirm(receiver, inSlot, master);
        }
        catch (Exception) { HostNegative.NoteUnattributed(); return false; }
    }

    private static void Record(SNet_Player giver, SupplyUse use, string kind)
    {
        if (!CombatTracker.ShouldTrack(giver)) return;
        var player = CombatTracker.ObservePlayer(giver);
        if (!use.Record(player.Impact))
        {
            // 1.19.38: the refusal names the half of the measurement that is missing, and refuses to invent the
            // other one. `missing=` is `SupplyUse.UnmeasuredFields`: a before-read that threw (`before`), an
            // after-read that threw or went backwards (`after`), a share that never arrived (`intended`), and a
            // scope that closed without one applied change (`applied`) are four different lines now, where the
            // recorded expedition printed the same sentence for all of them. No number is filled in either way.
            Note(kind + "-unobserved", kind + " supply use was not measured completely; missing=" + use.UnmeasuredFields
                + "; changes=" + use.Changes + "; invalid=" + use.Invalid + "; no efficiency was fabricated.");
            return;
        }
        Note(kind + "-credited", $"supply utilization: {kind}, giver={player.Name}, effective={use.Effective:0.###}, intended={use.Intended:0.###}, uses={player.Impact.SupplyUses}, mean={player.Impact.SupplyEfficiency:P1}; packet pickups excluded.");
    }

    private static double Now()
    {
        try { return UnityEngine.Time.realtimeSinceStartup; }
        catch (Exception) { return 0.0; }
    }

    private static void Note(string key, string message)
    {
        if (Logged.Add(key)) Plugin.Logger?.LogInfo("[DIAG] " + message);
    }

    // The reflection-installed pack hooks report their failures through the same once-per-key channel, so a
    // broken entry point is one diagnostic line and never a per-frame error.
    internal static void NoteDiagnostic(string key, Exception error)
        => Note(key, "a native pack hook was skipped: " + (error != null ? error.Message : "unknown error"));
}
