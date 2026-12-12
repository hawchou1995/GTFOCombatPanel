using System;
using System.Collections.Generic;
using System.Globalization;

namespace HawChow.GTFOCombatPanel;

// 1.19.62: the host's estimate of how many Bio Tracker scan rounds produced at least one confirmed mark.
//
// Why an estimate exists at all: an activation is only readable on the machine that holds the scanner
// (`Gear.EnemyScanner.m_recharging` / `m_rechargeStartTime`), and the host has no scanner instance for a guest's
// row, so a guest's activation count stays unknown on the host's board. Printing a number there would be
// inventing one, and it is exactly the figure this release must not invent. What the host does have is the native
// mark confirmations themselves: each carries the player the native validation attributed it to
// (`ScanValidationPatch` / `ScanExecutedPatch`) and the monotonic stamp taken when the mark was *received*
// (`ScanTagPipeline`'s `Event.Time`), not the time the main-thread drain got round to it.
//
// One cluster of marks is one round:
//   * marks whose capture stamps sit within `ClusterGap` of the previous mark in the cluster are one round, so a
//     sweep that marks five enemies still adds one;
//   * a mark further than `ClusterGap` from the last one opens the next round, so the same enemy marked again by
//     a later sweep adds one more;
//   * neither the number of marks nor elapsed time is ever turned into rounds. An expedition that stays silent
//     for a minute adds nothing, and a cooldown that rolled over unobserved adds nothing either.
//
// Why 2.0 s: one sweep tags its enemies in a single native pass, so its confirmations arrive in the same batch,
// microseconds apart - and a backlogged drain compares *capture* stamps, so a delayed drain cannot spread them.
// same two-second window as the first one's marks. 2.0 s therefore sits between "all marks of one sweep" and
// "the earliest possible second sweep": it never splits one sweep and never merges two.
//
// That is a grouping choice with a reason, not a measurement. The board nevertheless prints the grouping *in the
// activation-count slot* and as a plain count - `扫描 2 次` / `scan 2x`, the exact form a measured figure prints in -
// because the host's grouped estimate is meant to stand in that one position rather than beside it: no `~`, no 约,
// no `（估算）`/`est.`, no second `轮次` clause and no `扫描 — 次` still showing underneath. The distinction is kept
// where it belongs, in the comparison line below and in the once-per-player diagnostic, not on the settlement board.
//
// What this ledger is not: it never writes `ImpactCounters.ScanUses`, `ScanFirstMarks`, `ScanMarks` or
// `ScanEstimated`, it is never serialised into a packet, and nothing merges or scores it. It is a host-local side
// computation, so the online protocol, the snapshot layout and the scoring/title paths are untouched.
public sealed class ScanRoundEstimateLedger
{
    // The grouping threshold explained above. Two seconds.
    public const double ClusterGap = 2.0;
    // Rows are looked up by player lookup; a squad is four seats, so this is only a guard against a runaway
    // roster. A lookup past it simply gets no estimate rather than evicting somebody else's.
    public const int Capacity = 64;

    private sealed class Row
    {
        public double Last;
        public long Rounds;
        // Kept for the one settlement comparison line only. It is never read by `Credit` to decide a round.
        public long Marks;
    }

    private readonly Dictionary<ulong, Row> _rows = new Dictionary<ulong, Row>();
    private readonly object _gate = new object();

    // One confirmed mark of one player, stamped with the monotonic time it was *received*. Answers true only
    // when this mark opened a new round, which is the one moment a line is worth printing. The caller runs on the
    // main thread (the confirmation drain); the lock exists so a read from any other thread is safe, and the
    // capture thread never touches this ledger at all - it only enqueues values.
    public bool Credit(ulong lookup, double receivedAt)
    {
        if (lookup == 0 || !double.IsFinite(receivedAt)) return false;
        lock (_gate)
        {
            if (!_rows.TryGetValue(lookup, out Row row))
            {
                if (_rows.Count >= Capacity) return false;
                _rows[lookup] = new Row { Last = receivedAt, Rounds = 1, Marks = 1 };
                return true;
            }
            row.Marks++;
            // A later mark inside the window continues this round. The stamp only ever moves forward, so an
            // event that arrives out of order can never drag the window back and split the next round in two.
            if (receivedAt - row.Last <= ClusterGap)
            {
                if (receivedAt > row.Last) row.Last = receivedAt;
                return false;
            }
            row.Last = receivedAt;
            row.Rounds++;
            return true;
        }
    }

    public bool TryGet(ulong lookup, out long rounds)
    {
        rounds = 0;
        if (lookup == 0) return false;
        lock (_gate)
        {
            if (!_rows.TryGetValue(lookup, out Row row) || row.Rounds <= 0) return false;
            rounds = row.Rounds;
            return true;
        }
    }

    public long Marks(ulong lookup)
    {
        lock (_gate) return _rows.TryGetValue(lookup, out Row row) ? row.Marks : 0;
    }

    public int Count { get { lock (_gate) return _rows.Count; } }

    public void Clear() { lock (_gate) _rows.Clear(); }

    // The display rule, beside the ledger it reads: a measured activation count this machine trusts ends the
    // estimate for that row. "Measured" is the holder's own readable cooldown (`ScanUsesKnown`, including a
    // *known zero*) or a positive count that player's machine reported - in both cases the owner's figure wins
    // even when it is smaller than the estimate this host had accumulated, and the estimate is simply not shown.
    // Only a row with no measured figure at all keeps the estimate, which is also why nothing ever needs to be
    // compared against an old estimate: the two figures never share a field.
    public long Display(ImpactCounters counters, ulong lookup)
    {
        if (counters == null) return 0;
        if (counters.ScanUsesKnown || counters.ScanUses > 0) return 0;
        return TryGet(lookup, out long rounds) ? rounds : 0;
    }
}

// The host's one live ledger, and the gate that decides whose mark may feed it.
//
// The gate is the whole eligibility rule of the feature and is written once, here, so it can be asserted
// directly: only the host estimates (`SNet.IsMaster`), only for another machine's human (`lookup != 0`,
// `!IsLocal`, `!IsBot`), and only from a confirmed native mark. An empty owner, a missing sender, this machine's
// own scanner, a bot and a client all estimate nothing at all - they simply leave the ledger untouched, which is
// what keeps every other row and every other machine's board exactly as it was.
public static class ScanRoundEstimates
{
    private static readonly ScanRoundEstimateLedger Live = new ScanRoundEstimateLedger();

    public static bool Credit(bool isMaster, bool isLocal, bool isBot, ulong lookup, double receivedAt)
        => isMaster && !isLocal && !isBot && Live.Credit(lookup, receivedAt);

    // The one gate a confirmed native mark passes before it may open a round, and the only entry the production
    // drain uses. `First` and `Repeat` both count: a sweep that marks enemies the squad already knows still cost a
    // real scan, so a second batch made entirely of old enemies - the case where neither the first-mark figure nor
    // the visible cumulative figure moves at all - is still the next round. Only `Rejected` counts nothing: the
    // radar was merely updating, or the session refused the mark, so no scan can be inferred from it.
    //
    // The gate deliberately never reads `ScanFirstMarks` or `ScanMarks`: those are totals, this is a count of
    // batches, and a rule that required either figure to rise would stop counting exactly the repeats above. It is
    // written as its own entry point so a caller can be asserted - and so a mutation that drops `ScanMark.Repeat`
    // fails a test instead of quietly shrinking the figure.
    public static bool CreditConfirmed(bool isMaster, bool isLocal, bool isBot, ulong lookup, ScanMark mark, double receivedAt)
        => mark != ScanMark.Rejected && Credit(isMaster, isLocal, isBot, lookup, receivedAt);

    // The figure the settlement board may print in the activation-count slot. 0 means "there is nothing to show",
    // never "the estimate is zero": a round exists only because at least one mark was confirmed.
    //
    // 1.19.62 (unreleased): `isMaster` is the caller's role read, taken at the moment the board is built. A machine
    // that is no longer the host - a host migration, a demotion, an unreadable interop role - answers 0 rather than
    // drawing a figure only the previous host could have grouped, so no board ever shows a stale estimate.
    public static long Display(ImpactCounters counters, ulong lookup, bool isMaster)
        => isMaster ? Live.Display(counters, lookup) : 0;


    // The estimate the ledger accumulated for one player, whatever that row's measured figure says. Used by the
    // one live diagnostic line and by the settlement comparison, which both want the host's own number.
    public static bool TryRounds(ulong lookup, out long rounds) => Live.TryGet(lookup, out rounds);

    public static int Count { get { return Live.Count; } }

    public static void Reset() { Live.Clear(); }
}

// The one comparison line per player and expedition, written when the settlement board is saved. It exists so a
// host can judge the estimate against the figure the player's own machine reported - especially at settlement,
// when that figure has finally arrived. Deliberately restrained: no line per enemy, no line per repaint, and a
// line is printed again only when the numbers on it really changed.
public static class ScanRoundComparison
{
    private static readonly Dictionary<ulong, string> Written = new Dictionary<ulong, string>();
    private static uint _run;
    private static bool _started;

    public static void Reset() { Written.Clear(); _run = 0; _started = false; }

    // One line per player this host estimated, or none at all when it estimated nobody.
    //
    // 1.19.62 (review finding): the figure on this line is the ledger's own number (`TryRounds`), never the board's
    // answer. The board refuses the estimate as soon as a row has a measured figure of its own, and that refusal is
    // exactly what this line must not inherit: the case the line exists for is "the owner's own figure has finally
    // arrived", and asking the board (`Display` / the old `LedgerFigure`) made the line disappear in precisely that
    // case - `ScanUsesKnown || ScanUses > 0` answers 0, so the one comparison a host cannot make any other way was
    // never written. The board still prints the measured figure first; only this diagnostic reads the grouped count
    // independently of it.
    //
    // `isMaster` is the same role the board uses. A machine that is no longer the host (host migration, a demotion,
    // an unreadable role) prints no line rather than the previous host's figure, and it leaves the per-run latch
    // alone - so a machine that becomes host again does not re-print a line it already wrote.
    public static List<string> Lines(ImpactReport report, uint run, bool isMaster)
    {
        var lines = new List<string>();
        if (report == null || !isMaster) return lines;
        if (!_started || _run != run) { Written.Clear(); _run = run; _started = true; }
        for (int index = 0; index < report.Entries.Count; index++)
        {
            ImpactEntry entry = report.Entries[index];
            if (entry == null || entry.Input == null) continue;
            // The ledger's accumulated figure for that player, whatever the row's measured figure says. 0 means the
            // host grouped nothing for this row, which is the only reason to print nothing.
            long estimate = ScanRoundEstimates.TryRounds(entry.Input.Lookup, out long grouped) ? grouped : 0;
            if (estimate <= 0) continue;
            string measured = Measured(entry.Counters);
            // 1.19.64: the line used to print `marks=` with the first-mark figure behind it, which read as if it were
            // the cumulative total. Both figures are printed now, each under its own name, and neither number changes:
            // the two counts are the ones the board draws, and the estimate above is untouched.
            string line = "[DIAG] scan rounds (host estimate vs row): " + Label(entry.Name) + "; estimate="
                + Count(estimate) + "; measured=" + measured + ReportedEstimate(entry.Counters)
                + "; firstMarks=" + Count(FirstMarks(entry.Counters)) + "; cumulativeMarks=" + Count(CumulativeMarks(entry.Counters))
                + "; the host estimate groups confirmed marks; a row estimate is not a measured activation count.";
            if (Written.TryGetValue(entry.Input.Lookup, out string previous)
                && string.Equals(previous, line, StringComparison.Ordinal)) continue;
            Written[entry.Input.Lookup] = line;
            lines.Add(line);
        }
        return lines;
    }

    // The row's measured activation figure as the line prints it: the holder's readable cooldown including a
    // counted zero, a positive count that player's machine reported, or the dash that says nothing measured it.
    private static string Measured(ImpactCounters counters)
    {
        if (counters == null || counters.ScanEstimated) return "— (unknown)";
        if (counters.ScanUsesKnown) return Count(counters.ScanUses) + " (holder's own cooldown)";
        if (counters.ScanUses > 0) return Count(counters.ScanUses) + " (owner-reported)";
        return "— (unknown)";
    }

    private static string ReportedEstimate(ImpactCounters counters)
        => counters?.ScanEstimated == true && counters.ScanUses > 0 ? "; rowEstimate=" + Count(counters.ScanUses) : string.Empty;

    // 1.19.64: the two mark figures the board draws, kept apart by name so no diagnostic can present one as the
    // other again. Neither value is computed here: they are the row's own counters, exactly as the cells read them.
    private static long FirstMarks(ImpactCounters counters)
        => counters == null ? 0 : counters.ScanFirstMarks;

    private static long CumulativeMarks(ImpactCounters counters)
        => counters == null ? 0 : counters.ScanMarks;

    private static string Count(long value)
        => (value < 0 ? 0 : value).ToString(CultureInfo.InvariantCulture);

    private static string Label(string name) => string.IsNullOrEmpty(name) ? "(unnamed)" : name;
}

// 1.19.78: the host's grouping, as the message that carries it between machines.
//
// The grouping itself is formed only where the confirmations arrive (`ScanRoundEstimateLedger`, host-local). A client
// cannot form it: it never receives another player's native tag confirmations, and it never reads that player's scanner
// cooldown. Before this build the figure therefore existed on exactly one screen - the host's - and every other machine
// printed `扫描 — 次` beside marks it did have, which is what the recorded 2026-12-10 22:42 Toa session shows: two Bio
// Tracker rows carrying 221/349 and 369/457 marks and no activation count at all, on a client whose host was the only
// machine that could have grouped them.
//
// This body carries one fact and nothing else: "in run `SenderRun` of this host, `Rounds` scan rounds were grouped for
// the player named `Owner`". It is never derived from a mark total - `ScanFirstMarks` and `ScanMarks` say how many
// enemies were marked, never in how many batches - and it is never written into `ScanUses`, `ScanFirstMarks`, `ScanMarks`
// or `ScanEstimated`. The receiving side keeps it in its own box (`ScanRoundEstimateInbox`), and the board reads it only
// in the one position a second-hand figure may stand, marked as an estimate.
public struct ScanRoundEstimate
{
    // The player the grouping describes. A lookup of zero names nobody.
    public ulong Owner;
    // How many rounds that player's confirmed marks came in, as the sending host grouped them. Cumulative for the run,
    // never a delta, so a duplicated, late or reordered packet adds nothing.
    public uint Rounds;
    // Which run of the *sending* host formed this grouping. It fills the four bytes the two fields above left as tail
    // padding, so the body is still 16 bytes and no packet shape changes. The receiving machine compares it with the
    // sender's own counter as its handshake already holds it - strictly, never adopting it - which is what keeps a
    // grouping minted in the host's previous run from landing in this one when *this* machine's run never moved: the
    // envelope's counter fences this machine's expedition, and this field fences the sender's.
    public uint SenderRun;

    // One round exists only because at least one mark was confirmed, so a zero is not a figure. The ceiling bounds what a
    // peer's packet may cost the receiving machine's projection; it is not a protocol limit. A body that names no sender
    // run is refused as well: a host's counter starts at one and never returns to zero (`ResetForExpedition`), so a zero
    // there is not a run this build ever mints - it is a body that did not carry one.
    public const uint MaxRounds = 65535;

    public bool IsUsable => Owner != 0UL && Rounds != 0U && Rounds <= MaxRounds && SenderRun != 0U;
}


// What a client was told about the host's grouping, per described player, and which host told it.
//
// This is the receiving half only. Nothing here is ever a measurement, nothing here is ever added to a capture store,
// and a figure taken from it is printed as an estimate because that is what it is: a number formed on another machine.
// It yields to every measured figure - the holder's own cooldown or a count that player's machine reported - because
// both say more than a grouping of somebody else's confirmations can.
//
// Three fences hold a grouping inside the expedition *and* the run and authority that formed it, and none of them
// depends on a number this machine cannot read:
//
//   * the run in the envelope of a grouping is *this machine's* own run counter, echoed back by the host that grouped
//     the marks (`SquadExchange.OnScanRoundEstimate`, `MedicalReceiptLedger`'s rule). The door refuses anything that
//     names another run, so a packet minted in the expedition that just ended cannot land in this one;
//   * the body names the *sender's* run (`ScanRoundEstimate.SenderRun`), and the door requires it to equal the counter
//     this machine's handshake already holds for that sender - strictly, adopting nothing. That is the half the envelope
//     cannot cover: when the host starts a new run of its own, this machine's counter does not move, so an envelope-only
//     fence would let a grouping minted in the host's previous run land in the new one and, being the larger figure,
//     overwrite what the new run has grouped so far;
//   * every row remembers the sender that grouped it and the run it named. A grouping is a statement about what *that*
//     authority measured in *that* run, so a row one host formed is never read for another and never read across the
//     sender's runs: the exchange only ever asks for the current host's rows, and a real change of authority empties the
//     box.
//
// A grouping is never the packet that establishes, advances or repairs any peer's counter - neither this machine's nor
// the sender's: `AcceptsFrom` is not asked on this path at all.
//
// Inside one run of one sender the highest figure wins, which is what makes a duplicate, a re-send and a reordered packet
// the same message; a row from another run of the same sender is replaced rather than merged; and the whole box is
// emptied when this machine's own run, its authority or the session changes.
public sealed class ScanRoundEstimateInbox
{
    // A squad is four seats. The ceiling keeps a machine from growing the box on a peer's say-so.
    public const int MaxEntries = 8;

    private struct Entry
    {
        public uint Rounds;
        public ulong Sender;
        // The run of the sender this figure was grouped in. A row from a later run of the same host replaces it instead of
        // being merged with it, and the display never reads across the change.
        public uint SenderRun;
    }

    private readonly Dictionary<ulong, Entry> _rows = new Dictionary<ulong, Entry>();

    // One estimate from one sender. The identity gates - the sender is this squad's host, the owner is on the roster and
    // is not this machine itself - belong to the exchange, because only it holds the roster and the authority; what is
    // repeated here is the last guard, so no caller can seed the box with a grouping about nobody:
    //
    //   * an unusable body is refused (`IsUsable`), because "no round" is an absence;
    //   * a row another sender grouped is replaced rather than merged, because that figure described what the other
    //     authority measured;
    //   * a row the same sender grouped in another of *its* runs is replaced for the same reason: it described marks of a
    //     run that is over;
    //   * inside one run of one sender the highest figure wins, which is what makes a duplicate, a re-send and a
    //     reordered packet the same message.
    //
    // Answers true only when the box really changed, so a refused packet is never reported as an accepted one.
    public bool NoteReceived(in ScanRoundEstimate estimate, ulong sender, ulong local)
    {
        if (sender == 0UL || local == 0UL || sender == local) return false;
        if (!estimate.IsUsable) return false;
        if (estimate.Owner == local) return false;
        if (_rows.TryGetValue(estimate.Owner, out Entry held))
        {
            if (held.Sender != sender || held.SenderRun != estimate.SenderRun || held.Rounds < estimate.Rounds)
            {
                _rows[estimate.Owner] = new Entry { Rounds = estimate.Rounds, Sender = sender, SenderRun = estimate.SenderRun };
                return true;
            }
            return false;
        }
        if (_rows.Count >= MaxEntries) return false;
        _rows[estimate.Owner] = new Entry { Rounds = estimate.Rounds, Sender = sender, SenderRun = estimate.SenderRun };
        return true;
    }

    // The figure one sender grouped for one player, or 0 when that sender grouped nothing for it. A row another
    // authority formed answers 0, because it described what that authority measured and not this one.
    public long Rounds(ulong owner, ulong sender)
        => owner != 0UL && sender != 0UL && _rows.TryGetValue(owner, out Entry held) && held.Sender == sender
            ? held.Rounds : 0L;

    // The same figure, judged against the run this machine has *established* for that sender. `senderRun` of 0 means "that
    // peer's counter is not known right now" - a handshake a roster frame could not rebuild, or one a temporary empty
    // roster reset - and an unknown counter never invalidates a figure that was really accepted. A counter that *is*
    // known and differs from the one the figure was grouped in ends it immediately: the same machine, a different
    // expedition of it, and waiting for its next packet to say so is what would let a stale number sit on the board.
    // This is the read side of the fence `OnScanRoundEstimate` applies at the door.
    public long Rounds(ulong owner, ulong sender, uint senderRun)
    {
        if (owner == 0UL || sender == 0UL) return 0L;
        if (!_rows.TryGetValue(owner, out Entry held) || held.Sender != sender) return 0L;
        if (senderRun != 0U && held.SenderRun != senderRun) return 0L;
        return held.Rounds;
    }

    // The authority whose rows this box holds, or 0 when it holds none of them or when its rows came from more than one
    // sender.
    //
    // `SquadExchange.ReceivedScanRounds` asks it for the frames in which a roster read cannot name the host and the master
    // therefore travels through the placeholder: the figure this machine already accepted was formed by the authority it
    // holds, and such a frame is not a change of hands, so the panel keeps reading that figure instead of falling back to
    // the dash for as long as the slot list stays unreadable.
    public ulong Authority()
    {
        ulong authority = 0UL;
        foreach (Entry entry in _rows.Values)
        {
            if (authority == 0UL) { authority = entry.Sender; continue; }
            if (authority != entry.Sender) return 0UL;
        }
        return authority;
    }

    // Whether this box holds any row the given authority grouped. `SquadExchange.SetRoster` asks it before it empties the
    // box on a change of authority: a roster read that cannot name the host for a frame sends the master through the
    // placeholder, so the host that comes back afterwards is the same authority - and the figure it really sent is kept,
    // rather than cleared a second time by its own return.
    public bool Holds(ulong sender)
    {
        if (sender == 0UL) return false;
        foreach (Entry entry in _rows.Values) if (entry.Sender == sender) return true;
        return false;
    }

    // The display rule, written beside the box it reads and gated exactly like the host's own ledger: a measured figure
    // this machine holds ends the second-hand one for that row. "Measured" is the holder's own cooldown
    // (`ScanUsesKnown`, a counted zero included) or a positive count that player's machine reported; in both cases the
    // owner's own figure wins, even when it is smaller than the grouping the host sent.
    //
    // The run is part of the gate: a figure grouped in a run this machine no longer holds that host in is not printed at
    // all, so a host's restart drops the old number on the frame its own counter lands rather than on the frame its next
    // grouping arrives.
    public long Display(ImpactCounters counters, ulong owner, ulong sender, uint senderRun)
    {
        if (counters == null) return 0;
        if (counters.ScanUsesKnown || counters.ScanUses > 0) return 0;
        return Rounds(owner, sender, senderRun);
    }

    // A seat that left carries nothing into the expedition: the grouping described a player who is no longer slotted, so a
    // later occupant of that seat must not inherit it.
    public void Forget(ulong owner) { if (owner != 0UL) _rows.Remove(owner); }

    // Every row one sender grouped in a run *other* than `run` goes. That sender has just been confirmed to be in `run`,
    // so any figure it grouped elsewhere describes an expedition that is over, and one it grouped in `run` itself is
    // exactly what must stay.
    //
    // The comparison is against what each row remembers, not against a counter the caller happened to hold a frame earlier:
    // a roster frame that cannot name the host resets the handshake to "unknown", which is the very state in which the
    // display deliberately keeps an accepted figure - so a row that is stale has to be *removed*, and the only place that
    // can be decided is here, where the new run is finally confirmed. Nothing is allocated when there is nothing to drop,
    // which is the ordinary empty-roster frame's shape.
    public void ForgetRunsExcept(ulong sender, uint run)
    {
        if (sender == 0UL || run == 0U) return;
        List<ulong> stale = null;
        foreach (KeyValuePair<ulong, Entry> row in _rows)
        {
            if (row.Value.Sender != sender || row.Value.SenderRun == run) continue;
            if (stale == null) stale = new List<ulong>();
            stale.Add(row.Key);
        }
        if (stale == null) return;
        for (int index = 0; index < stale.Count; index++) _rows.Remove(stale[index]);
    }

    // What the exchange and the diagnostic line read: how many players this machine was told about.
    public int Count { get { return _rows.Count; } }

    public void Clear() { _rows.Clear(); }
}
