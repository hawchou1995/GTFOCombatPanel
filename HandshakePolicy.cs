using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// The hello/answer bookkeeping of the squad exchange, kept free of Unity and SNet so its cadence, its
// bounded retry, its staleness rules and its recovery are asserted headlessly.
//
// Three faults from the release before this one are answered here, each one a way the pair could go
// permanently silent:
//
//   * the first release remembered a peer the first time it sent a hello and then never spoke to it
//     again, so one hello lost in flight - or sent before the peer's plugin had finished loading -
//     meant the pair exchanged nothing for the rest of the session. Here a peer is retried on a
//     cadence until it answers and a peer that answers and then goes quiet is greeted afresh, so a
//     restart or a hot reload is picked up again within `SilenceSeconds`.
//   * the answer to a hello was sent once. A single lost answer - the case a busy lobby produces all
//     the time - left the asking side unanswered forever. `ShouldAnswer` is a rate limit, not a latch:
//     a repeated hello is answered again once the limit has passed, so the exchange still forms when
//     the first answer never arrives.
//   * the run counter was a one-way latch. A packet carrying an older counter than the one already
//     seen from that peer was refused for the rest of the session, which is the `refused a stale
//     snapshot` line the test log ends on: after it, nothing from that peer was ever accepted again.
//     A peer that keeps insisting on the same older counter is now taken at its word - it restarted
//     or hot reloaded, and its run counter really did begin again - after `StaleRepeats` refused
//     packets, or `StaleGraceSeconds` of refusing them, whichever comes first.
//
// The generation is the sender's run counter. It is bumped when a new expedition starts, so a packet
// still in flight from the previous run does not land in fresh counters - but only for as long as the
// sender is the same continuing session. The moment the sender insists otherwise, it is believed.
public sealed class HandshakePolicy
{
    // One hello every this many seconds until the peer answers.
    public const float RetrySeconds = 2f;
    // And no more than this many at that quick cadence before it drops to the keep-alive cadence.
    public const int MaxAttempts = 5;
    // How often a peer that has still not answered is greeted once the quick burst is spent. The greeting
    // never stops - see ShouldGreet.
    public const float KeepAliveSeconds = 10f;
    // The shortest gap between two answers to the same peer. It is what stops two peers that both
    // greet from answering each other in a loop, while still letting a lost answer be re-sent.
    public const float AnswerInterval = 1f;
    // A peer this quiet - although it had answered - is treated as new again: its restart, its reload
    // or its rejoin is greeted afresh instead of being written off for the session.
    public const float SilenceSeconds = 12f;
    // How many refused packets from one peer, or how long refusing them, before the older counter it
    // keeps sending is adopted as the peer's real one.
    public const int StaleRepeats = 3;
    public const float StaleGraceSeconds = 3f;

    private sealed class Peer
    {
        public int Attempts;
        public float NextTry;
        public float LastHeard = float.NegativeInfinity;
        public float LastAnswer = float.NegativeInfinity;
        public bool Answered;
        public bool EverAnswered;
        public uint Generation;
        public int StaleCount;
        // 1.19.80: the refusals of *figures*. Kept apart from the hello's, because a hello that keeps a peer reachable must
        // not reset the count a genuinely restarted peer is building up with its rows.
        public uint DataStaleGeneration;
        public int DataStaleCount;
        public float DataStaleSince;
    }

    private readonly Dictionary<ulong, Peer> _peers = new Dictionary<ulong, Peer>();

    // 1.19.80: what one sender has told this machine about its own run counter, kept beyond the association state that
    // `Reset` clears.
    //
    // The counter is *that sender's* own, so it is never compared with this machine's run: a peer in its own run 1 is a
    // perfectly legal peer of a machine in run 3, and nothing here reads the local counter. What it does say is how far that
    // sender had got when this machine last believed it - and a packet claiming an *older* counter cannot belong to a later
    // expedition of anybody's. Keeping that fact across a lobby change, a new expedition and a change of host is the whole
    // of this release: those reset the association (who answered, when they were asked), not what that machine already said.
    //
    // W-final: one ledger per sender holds both halves - the newest note (`Highest` taken in `Epoch`, this machine's run)
    // and the numbers this machine already took *figures* at in runs of its own that have ended (`Past`). They used to sit
    // in two separate dictionaries, and evicting a sender from `_ended` removed only that half: a long session of seat
    // churn could grow `_past` past `MaxEvidence`, and the exited lookup coming back as a newcomer was still ruled by the
    // numbers its evicted ledger had left behind. Now there is one table bounded at `MaxEvidence` entries and eviction
    // drops the whole ledger; `Past` is a fixed ring inside it (never a `List` allocated per eviction), and eviction walks
    // the dictionary with its struct enumerator, preferring a seat that is not currently active.
    private sealed class Ledger
    {
        public uint Highest;
        // The run of *this* machine in which that counter was taken. A regression is only believable inside the run that saw
        // the counter that high; after this machine moved on, the same number is a packet of the run it left. An equal
        // number is the same case: it is taken only while this machine is still in the run named here. Nothing about "was
        // watched rising" is kept, because such a note outlives the run that earned it and would reopen the door for every
        // run after.
        public uint Epoch;
        // Adoption order: among equal candidates the least recently adopted ledger is evicted first (wraps harmlessly).
        public ulong Touched;
        // Numbers this machine already took figures at in runs of its own that have ended, oldest first, bounded at MaxPast.
        // Once a later run's number overwrote the note, the number of the run before was gone, and the released insistence
        // path (`StaleRepeats` / `StaleGraceSeconds`) then read a straggler repeating it as this peer's restart - adopted
        // it, and with it the row of the run this machine had left. Keeping these numbers is what makes "an older counter"
        // mean "an older counter, however often it is repeated". It says nothing about a number this machine has never seen
        // from that sender, which is the genuine restart the released path was written for.
        public readonly uint[] Past = new uint[MaxPast];
        public int PastCount;

        public bool HasPast(uint generation)
        {
            for (int index = 0; index < PastCount; index++)
                if (Past[index] == generation) return true;
            return false;
        }

        public void Remember(uint generation)
        {
            if (generation == 0U || HasPast(generation)) return;
            if (PastCount >= MaxPast)
            {
                Array.Copy(Past, 1, Past, 0, MaxPast - 1);
                PastCount--;
            }
            Past[PastCount++] = generation;
        }
    }

    public const int MaxEvidence = 16;
    public const int MaxPast = 8;

    private readonly Dictionary<ulong, Ledger> _ledgers = new Dictionary<ulong, Ledger>();
    private ulong _ledgerClock;

    private bool TryLedger(ulong lookup, out Ledger ledger)
    {
        if (lookup != 0UL && _ledgers.TryGetValue(lookup, out Ledger found)) { ledger = found; return true; }
        ledger = null;
        return false;
    }

    public int PeerCount { get { return _peers.Count; } }

    public int AnsweredCount
    {
        get { int count = 0; foreach (Peer peer in _peers.Values) if (peer.Answered) count++; return count; }
    }

    private Peer Entry(ulong lookup)
    {
        if (!_peers.TryGetValue(lookup, out Peer peer)) { peer = new Peer(); _peers[lookup] = peer; }
        return peer;
    }

    // True when a hello should be sent to this peer right now: immediately the first time, then on the
    // quick cadence, and never again once the peer has answered - until it falls silent for
    // `SilenceSeconds`, at which point it is treated as new and greeted again.
    //
    // The quick cadence is a burst, not a budget: after `MaxAttempts` the greeting does not stop, it
    // slows to `KeepAliveSeconds`. Stopping was this build's own invention and it is the failure this
    // release removes: a peer whose plugin was still loading during those ten seconds - the ordinary case
    // when one machine is in the level and the other is still on the loading screen - or whose greetings
    // were dropped, was then written off for the entire run. The two machines exchanged nothing, which
    // from either screen is indistinguishable from a build that cannot share at all.
    public bool ShouldGreet(ulong lookup, float now)
    {
        if (lookup == 0UL) return false;
        Peer peer = Entry(lookup);
        if (peer.Answered)
        {
            if (now - peer.LastHeard < SilenceSeconds) return false;
            peer.Answered = false;
            peer.Attempts = 0;
            peer.NextTry = now;
        }
        if (peer.Attempts > 0 && now < peer.NextTry) return false;
        float interval = peer.Attempts >= MaxAttempts ? KeepAliveSeconds : RetrySeconds;
        if (peer.Attempts < int.MaxValue) peer.Attempts++;
        peer.NextTry = now + interval;
        return true;
    }

    // Whether a hello that just arrived should be answered now. Deliberately not "once": the answer is
    // what tells the other side this machine speaks the protocol, and a single answer lost in a busy
    // lobby used to end the exchange before it began.
    public bool ShouldAnswer(ulong lookup, float now)
    {
        if (lookup == 0UL) return false;
        Peer peer = Entry(lookup);
        if (now - peer.LastAnswer < AnswerInterval) return false;
        peer.LastAnswer = now;
        return true;
    }

    // A packet arrived from this peer, whatever it carried and whether or not it was accepted: the peer
    // exists, it speaks the protocol, and it is talking to this machine right now.
    public void Heard(ulong lookup, float now)
    {
        if (lookup == 0UL) return;
        Peer peer = Entry(lookup);
        peer.Answered = true;
        peer.EverAnswered = true;
        peer.Attempts = 0;
        peer.NextTry = now;
        peer.LastHeard = now;
    }

    public void MarkAnswered(ulong lookup) => Heard(lookup, 0f);

    public bool IsAnswered(ulong lookup) => lookup != 0UL && _peers.TryGetValue(lookup, out Peer peer) && peer.Answered;
    // Whether this peer has *ever* been heard from in this session, whatever it has done since. This, not
    // `IsAnswered`, is the gate on sending: a peer proved it runs this mod once, and a machine that can
    // still receive has to keep being sent to even after its own uplink has been quiet for longer than
    // `SilenceSeconds`. Gating the relay on `IsAnswered` meant a guest whose own packets were lost for
    // twelve seconds silently stopped being sent the host's rows - a second way this build could go
    // silent for a whole run while both machines were perfectly able to talk.
    public bool EverAnswered(ulong lookup) => lookup != 0UL && _peers.TryGetValue(lookup, out Peer peer) && peer.EverAnswered;
    // A peer that is no longer in the squad: its counter, its answer, how far a refusal had got and the numbers of the
    // runs it had here all go, so the player who later sits in that seat is greeted as the newcomer it is - a lookup is a
    // player, and a different player inherits neither figure nor history.
    public void Forget(ulong lookup)
    {
        if (lookup == 0UL) return;
        _peers.Remove(lookup);
        _ledgers.Remove(lookup);
    }

    // Whether a packet from this sender belongs to the run this machine is in.
    //
    // Two questions, kept apart on purpose:
    //
    //   * the *association* - is this peer the machine it was, has it answered, which counter is it working with. A hello may
    //     re-establish that at any time, exactly as before: the receipts and the scan-round grouping are fenced by this
    //     machine's own run in their own handlers, and a peer whose counter has not moved is an ordinary peer of this
    //     machine, not a straggler;
    //   * the *figures* a row or a split carries. Those may only come from a run of this machine that has already seen that
    //     sender at that counter: inside one run the released behaviour is kept (a peer that really restarted is believed
    //     after `StaleRepeats` refusals or `StaleGraceSeconds`), and across a run of this machine only a counter that has
    //     moved *on* is taken. Nothing compares this machine's counter with the sender's - the two are counted
    //     independently, and a peer in its own run 1 is a legal peer of a machine in run 7.
    //
    // The second half is what a late row of the run this machine has left cannot pass: as the first packet after a reset,
    // as one of three, or after three seconds. The boundary is honest: a peer that genuinely restarted to a counter this
    // machine has already seen *above* can only be heard again once its own counter passes that mark, because without an
    // expedition identifier on the wire the two cases are the same packet.
    public bool AcceptsFrom(ulong lookup, uint generation, float now) => AcceptsFrom(lookup, generation, now, out _);

    public bool AcceptsFrom(ulong lookup, uint generation, float now, out bool recovered)
        => AcceptsFrom(lookup, generation, now, 0u, true, out recovered);

    // `epoch` is the run of this machine; 0 means "the caller has no epoch notion" and keeps the released behaviour.
    public bool AcceptsFrom(ulong lookup, uint generation, float now, uint epoch, out bool recovered)
        => AcceptsFrom(lookup, generation, now, epoch, true, out recovered);

    public bool AcceptsFrom(ulong lookup, uint generation, float now, uint epoch, bool isData, out bool recovered)
    {
        recovered = false;
        if (lookup == 0UL) return false;
        Peer peer = Entry(lookup);
        bool known = TryLedger(lookup, out Ledger seen) && seen.Highest != 0U;
        bool sameRun = known && (epoch == 0U || seen.Epoch == epoch);
        // First packet ever taken from that sender (no note to fence against yet), or a counter that really moved on:
        // a row or a split adopts the new figure and re-anchors the note to this run; a hello only moves the
        // association - it must never open the door to figures or mark a number "already taken". 1.19.80 (W4): a
        // number this machine already took figures at and left behind - a run of its own that ended, or a higher
        // counter a genuine rollback replaced (see `Adopt`) - is never believed again merely for being numerically
        // above the counter now held; a delayed row, or an old greeting that would set the peer's counter back to
        // it, is refused here, so a restarted peer's confirmed new counter stands.
        if (!known || IsNewer(generation, seen.Highest))
        {
            if (TakenInAnEndedRun(lookup, generation)) return false;
            if (isData) Adopt(lookup, peer, generation, epoch);
            else { peer.Generation = generation; peer.StaleCount = 0; }
            return true;
        }
        // The same number while this machine is still in the run that took it (an ordinary repeated row, or a hello of
        // that same run), or a hello at/below the note re-establishing the association only (receipts and the scan
        // grouping carry their own fences): accept without touching the note about figures. Once this machine has moved
        // on, the same number is a packet of the run it left - it was taken there, and having once been watched rising
        // is no licence for every run after that.
        if ((generation == seen.Highest && sameRun) || (!isData && !sameRun))
        {
            peer.Generation = generation;
            peer.StaleCount = 0;
            return true;
        }
        if (!sameRun) return false;
        // A number this machine already took figures at in a run of its own that has ended is never taken again - not
        // after `StaleRepeats` packets, not after `StaleGraceSeconds`, not ever. Without this the released insistence
        // path adopted it and the row of the run this machine had left with it. A number it has never seen from that
        // sender keeps the released path, which is the restart that path was written for.
        if (TakenInAnEndedRun(lookup, generation)) return false;
        if (peer.DataStaleCount == 0 || peer.DataStaleGeneration != generation)
        {
            peer.DataStaleGeneration = generation;
            peer.DataStaleSince = now;
            peer.DataStaleCount = 0;
        }
        peer.DataStaleCount++;
        if (peer.DataStaleCount >= StaleRepeats || now - peer.DataStaleSince >= StaleGraceSeconds)
        {
            // Inside the run that saw the higher counter this is a genuine restart: the released insistence path.
            Adopt(lookup, peer, generation, epoch);
            recovered = true;
            return true;
        }
        return false;
    }

    // The newest counter this machine ever accepted *figures* at, or 0 when it never took any from that sender.
    // Read-only view of the note for a caller that needs to know in which local run a figure was taken.
    internal bool TryNote(ulong lookup, out uint highest, out uint epoch)
    {
        if (TryLedger(lookup, out Ledger seen) && seen.Highest != 0U)
        {
            highest = seen.Highest; epoch = seen.Epoch;
            return true;
        }
        highest = 0U; epoch = 0U;
        return false;
    }
    public uint HighestOf(ulong lookup) => TryLedger(lookup, out Ledger seen) ? seen.Highest : 0u;
    // 1.19.82: a client that re-enters the *same* expedition keeps its host and the rows that host already sent, but this
    // machine's own run counter has moved on by one. The note the host earned in the run just left is the immediate
    // predecessor of the current run, so it is the same expedition from the sender's side and is re-anchored to the
    // new run; nothing else is touched - not `Past`, which keeps the numbers this machine already took figures at, and
    // not any other sender. A note from any run other than `oldEpoch`, or for a host whose ledger holds no figure, is
    // left exactly as it was and stays fenced by the ordinary rule.
    internal void RebindEpoch(ulong host, uint oldEpoch, uint newEpoch)
    {
        if (oldEpoch == 0U || oldEpoch == newEpoch) return;
        if (!TryLedger(host, out Ledger seen)) return;
        if (seen.Highest == 0U || seen.Epoch != oldEpoch) return;
        seen.Epoch = newEpoch;
    }

    private void Adopt(ulong lookup, Peer peer, uint generation, uint epoch)
    {
        peer.Generation = generation;
        peer.StaleCount = 0;
        peer.DataStaleCount = 0;
        bool held = TryLedger(lookup, out Ledger ledger);
        bool had = held && ledger.Highest != 0U;
        // The note is about to hold a new number. The one it held was taken in the run named by `ledger.Epoch`, so if this
        // is a later run of this machine, that number belongs to an expedition that has ended and is kept as one.
        if (had && ledger.Epoch != epoch) ledger.Remember(ledger.Highest);
        // 1.19.80 (W4): and inside one run of this machine when a genuine restart is believed on a lower counter: the
        // higher number was really taken figures at and is now left behind, so it is kept as a number never to adopt
        // again. A delayed packet - a row, or an old greeting that would otherwise overwrite the restarted peer's
        // confirmed new counter - can then not flip that peer back onto its old figures.
        if (had && ledger.Epoch == epoch && IsNewer(ledger.Highest, generation)) ledger.Remember(ledger.Highest);
        if (!held)
        {
            // W-final: one table for both halves, bounded at MaxEvidence; the victim loses its newest note and its past
            // numbers together, and an inactive seat is preferred as the victim.
            if (_ledgers.Count >= MaxEvidence) EvictOne();
            ledger = new Ledger();
            _ledgers[lookup] = ledger;
        }
        ledger.Touched = ++_ledgerClock;
        if (!had || ledger.Highest != generation)
        {
            ledger.Highest = generation;
            ledger.Epoch = epoch;
        }
    }

    private bool TakenInAnEndedRun(ulong lookup, uint generation)
        => generation != 0U && TryLedger(lookup, out Ledger ledger) && ledger.HasPast(generation);

    // A seat is active while the association table still holds a peer this machine has heard: that note is the one the
    // session is using right now, so eviction passes it over while an inactive ledger exists.
    private bool IsActiveSeat(ulong lookup) => _peers.TryGetValue(lookup, out Peer peer) && peer.EverAnswered;

    // Bounded on purpose: this is one ledger per sender and a squad is four seats, so only a long session of seat churn
    // reaches `MaxEvidence`. A ledger of an active seat is evicted only when every ledger belongs to one; among equal
    // candidates the least recently adopted ledger goes first. The dictionary's own struct enumerator is walked, so the
    // eviction allocates nothing per key, and removing the ledger drops both the newest note and the past numbers - a
    // lookup that comes back later is the newcomer it is, not a seat still governed by numbers left in a side table.
    private void EvictOne()
    {
        bool found = false, haveInactive = false;
        ulong victim = 0UL, victimTouched = 0UL;
        foreach (KeyValuePair<ulong, Ledger> pair in _ledgers)
        {
            bool active = IsActiveSeat(pair.Key);
            if (!found)
            {
                found = true;
                haveInactive = !active;
                victim = pair.Key;
                victimTouched = pair.Value.Touched;
            }
            else if (haveInactive)
            {
                if (!active && pair.Value.Touched < victimTouched)
                {
                    victim = pair.Key;
                    victimTouched = pair.Value.Touched;
                }
            }
            else if (!active || pair.Value.Touched < victimTouched)
            {
                haveInactive = haveInactive || !active;
                victim = pair.Key;
                victimTouched = pair.Value.Touched;
            }
        }
        if (found) _ledgers.Remove(victim);
    }

    public bool GenerationKnown(ulong lookup) => _peers.TryGetValue(lookup, out Peer peer) && peer.Generation != 0;

    public uint GenerationOf(ulong lookup) => _peers.TryGetValue(lookup, out Peer peer) ? peer.Generation : 0u;

    // Why a packet was refused, for the diagnostic line: the counter it carried, the highest this machine ever took
    // figures at from that sender, and how far the refusal of *figures* has got (a hello's refusals are not this line's).
    public string DescribeStale(ulong lookup)
    {
        if (!_peers.TryGetValue(lookup, out Peer peer)) return "the sender is unknown here";
        uint refused = peer.DataStaleCount > 0 ? peer.DataStaleGeneration : peer.Generation;
        int count = peer.DataStaleCount > 0 ? peer.DataStaleCount : peer.StaleCount;
        return "it carries generation " + refused + " while this machine already saw " + HighestOf(lookup)
            + " from it (refusal " + count + " of " + StaleRepeats + ")";
    }

    // A lobby, session or host transition forgets the *association*: who answered, how often they were asked, which
    // counter this machine is currently working with, and how far a refusal had got. It does not forget what each sender had
    // reached (`_ledgers`): that is a fact about that machine, not about this lobby, and a straggler from a run this machine
    // has left has to stay recognisable as one.
    public void Reset() => _peers.Clear();

    private static bool IsNewer(uint candidate, uint current)
        => candidate != current && unchecked(candidate - current) < 0x80000000u;
}
