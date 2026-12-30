using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// One slotted player as the transport describes it: the identity a packet is addressed to, the seat the
// row belongs in, and the flags that decide who may speak for whom.
public readonly struct SquadPeer
{
    public readonly ulong Lookup;
    public readonly int Slot;
    public readonly bool IsLocal;
    public readonly bool IsBot;
    public readonly bool IsMaster;

    public SquadPeer(ulong lookup, int slot, bool isLocal, bool isBot, bool isMaster)
    {
        Lookup = lookup; Slot = slot; IsLocal = isLocal; IsBot = isBot; IsMaster = isMaster;
    }

    // Only a human has a plugin on the other end that could answer.
    public bool IsHuman => !IsBot && Lookup != 0UL;
}

// 1.19.34: `SupplyKinds` carries the split of a row's own pack use, which travels beside the row rather than inside it so
// that a peer on the v8 protocol keeps reading every row this build sends.
public enum SquadSendKind { Hello, Snapshot, SupplyKinds, MedicalReceipt, ScanRoundEstimate, PenetrationReport, SupplyEvidence }

// One packet the exchange wants put on the wire this tick. The exchange never touches SNet itself, which
// is what lets the whole exchange be driven in memory by the headless suite.
public readonly struct SquadSend
{
    public readonly SquadSendKind Kind;
    public readonly ulong Target;
    public readonly SyncSnapshot Snapshot;
    // 1.19.34: set for `SupplyKinds` only, where the snapshot is default.
    public readonly SyncProtocol.SupplyKinds Kinds;
    // 1.19.77: set for `MedicalReceipt` only, where the snapshot and the kinds are default.
    public readonly MedicalReceipt Receipt;
    // 1.19.78: set for `ScanRoundEstimate` only, where the snapshot, the kinds and the receipt are default.
    public readonly ScanRoundEstimate Estimate;
    // 1.19.80: set for `PenetrationReport` only.
    public readonly PenetrationReport Penetration;
    // 1.19.100: set for `SupplyEvidence` only.
    public readonly SupplyEvidence Evidence;
    public readonly uint Generation;

    public SquadSend(SquadSendKind kind, ulong target, in SyncSnapshot snapshot, uint generation)
    {
        Kind = kind; Target = target; Snapshot = snapshot; Kinds = default; Receipt = default;
        Estimate = default; Generation = generation; Penetration = default; Evidence = default;
    }

    private SquadSend(SquadSendKind kind, ulong target, in SyncSnapshot snapshot, in SyncProtocol.SupplyKinds kinds, uint generation)
    {
        Kind = kind; Target = target; Snapshot = snapshot; Kinds = kinds; Receipt = default;
        Estimate = default; Generation = generation; Penetration = default; Evidence = default;
    }

    private SquadSend(SquadSendKind kind, ulong target, in MedicalReceipt receipt, uint generation)
    {
        Kind = kind; Target = target; Snapshot = default; Kinds = default; Receipt = receipt;
        Estimate = default; Generation = generation; Penetration = default; Evidence = default;
    }

    private SquadSend(SquadSendKind kind, ulong target, in ScanRoundEstimate estimate, uint generation)
    {
        Kind = kind; Target = target; Snapshot = default; Kinds = default; Receipt = default;
        Estimate = estimate; Generation = generation; Penetration = default; Evidence = default;
    }

    // 1.19.80: the pair body comes first for the same reason the receipt's and the grouping's do.
    private SquadSend(SquadSendKind kind, ulong target, in PenetrationReport report, uint generation)
    {
        Kind = kind; Target = target; Snapshot = default; Kinds = default; Receipt = default;
        Estimate = default; Penetration = report; Generation = generation; Evidence = default;
    }
    // 1.19.34: the kinds packet. A factory rather than an overload, so a caller that passes `default` for a body keeps
    // resolving to the snapshot constructor instead of becoming ambiguous.
    public static SquadSend OfSupplyKinds(ulong target, in SyncProtocol.SupplyKinds kinds, uint generation)
        => new SquadSend(SquadSendKind.SupplyKinds, target, default, kinds, generation);

    // 1.19.77: the medical receipt, addressed to the one seat it names.
    public static SquadSend OfMedicalReceipt(ulong target, in MedicalReceipt receipt, uint generation)
        => new SquadSend(SquadSendKind.MedicalReceipt, target, receipt, generation);

    // 1.19.78: the host's grouping of one player's scan rounds, addressed to one peer and about one player.
    public static SquadSend OfScanRoundEstimate(ulong target, in ScanRoundEstimate estimate, uint generation)
        => new SquadSend(SquadSendKind.ScanRoundEstimate, target, estimate, generation);

    // 1.19.80: this machine's own penetration pair, addressed to one peer and about this machine's own seat.
    public static SquadSend OfPenetrationReport(ulong target, in PenetrationReport report, uint generation)
        => new SquadSend(SquadSendKind.PenetrationReport, target, report, generation);

    // 1.19.100: the supply evidence block, addressed to one peer.
    private SquadSend(SquadSendKind kind, ulong target, in SupplyEvidence evidence, uint generation)
    {
        Kind = kind; Target = target; Snapshot = default; Kinds = default; Receipt = default;
        Estimate = default; Penetration = default; Generation = generation; Evidence = evidence;
    }

    // 1.19.100: one supply evidence block, addressed to one peer.
    public static SquadSend OfSupplyEvidence(ulong target, in SupplyEvidence evidence, uint generation)
        => new SquadSend(SquadSendKind.SupplyEvidence, target, evidence, generation);
}

// What the exchange decided about one received packet, with everything the diagnostic line needs: who it
// came from, which run it claimed, which run this machine is in, and why it was taken or refused.
public readonly struct SquadDecision
{
    public readonly bool Accepted;
    public readonly string Reason;
    public readonly ulong Peer;
    public readonly uint PeerGeneration;
    public readonly uint LocalGeneration;

    public SquadDecision(bool accepted, string reason, ulong peer, uint peerGeneration, uint localGeneration)
    {
        Accepted = accepted; Reason = reason; Peer = peer; PeerGeneration = peerGeneration; LocalGeneration = localGeneration;
    }

    public string Line(string what)
        => "[DIAG] squad sync " + what + ": " + (Accepted ? "accepted" : "refused")
            + "; peer=" + Peer + "; reason=" + Reason
            + "; peerGeneration=" + PeerGeneration + "; localGeneration=" + LocalGeneration + ";";
}

// The whole squad exchange, with no Unity, no SNet and no Harmony in sight: who may speak for whom, who
// has been heard from, which run a packet belongs to, what a peer's row says, and how this machine's own
// rows are projected for display.
//
// Nothing is put on the wire for a peer this machine has no evidence about - a hello included, because a
// hello is already a packet only this build can read, and because a machine that runs no mod is *not* silent
// about receiving one: GTFO-API answers every unregistered event with one `[Error]` line in that machine's own
// log, and a recorded run beside such a machine collected 10225 of them for this event. The evidence is
// `SquadCapability`: the operator named that player's lookup in the configuration, the peer itself sent this
// machine a packet of this build's protocol - which nothing but this build can produce, and which is therefore
// the discovery route that has to send nothing to find out - or, when this machine shares with its slot list,
// the `ProbeBudget` greetings an unproven peer is allowed and not one packet more. A bot, a stranger in the
// lobby and a peer on another protocol version are all met with silence.
//
// What the exchange does with a peer that *is* speaking to it:
//
//   * a host that runs this mod reads every player's fire, damage and backpack itself, so it sends one row
//     per slotted player to every peer that has proved it can read one - or that the operator named. Its rows
//     are authoritative for damage.
//   * a client sends its own row - and only its own row - to the same peers. That row is authoritative for
//     its aim, its supplies and its scans, which no other machine can count. The bounded probe state carries no
//     row at all: a peer that has not proved it runs this build has no handler for one.
//   * a lobby whose host runs no mod of its own exchanges between the clients only when one of them has
//     the other in its configuration or has already been spoken to by it. The vanilla host is probed a bounded
//     number of times and then left alone; it is never sent a row.
//
// Authority is decided by the roster, not by trust in the packet: a machine may describe any player if it
// is the host, and otherwise only the player whose identity it actually is. A row about somebody else from
// a peer that is not the host is dropped.
internal sealed partial class SquadExchange
{
    // One row per player per second. The result screens are static, so this only has to keep up with play.
    public const float SnapshotSeconds = 1f;

    private readonly HandshakePolicy Handshake = new HandshakePolicy();
    private readonly SnapshotCache Cache = new SnapshotCache();
    // The v8 handshake can still accept earlier figure data after a newer hello (and permits recovery).
    // A display-only witness is more conservative: never revive an older observed host run in this session.
    private uint _hostMedicalGeneration;
    private ulong _hostMedicalAuthority;
    // Same-expedition reentry intentionally permits the old host generation for normal rows.
    // Its auxiliary medical observation cannot safely recover a prior conflict or prove freshness.
    private uint _hostMedicalReentryFloor;
    private bool HostMedicalMayObserve(uint generation)
        => generation != 0U && (_hostMedicalReentryFloor == 0U
            || generation != _hostMedicalReentryFloor && SyncProtocol.IsNewerOrSame(generation, _hostMedicalReentryFloor));
    // The gate on this machine's own transmissions: a peer with no evidence here is sent nothing at all.
    private readonly SquadCapability Discovery = new SquadCapability();
    // 1.19.77: the medical packs this machine applied to another seat, and the ones a peer says it applied to this
    // machine's own seat. Independent of the capture store and of every other ledger: nothing here is ever written
    // into a row except through `Project`, which the display path calls on a clone. The two halves are run-fenced from
    // the *recipient's* counter (`MedicalReceiptLedger`), because the two machines count their own expeditions.
    private readonly MedicalReceiptLedger Receipts = new MedicalReceiptLedger();
    // 1.19.78: the rounds a host grouped for other players, as this machine was told them. Its own box, its own
    // lifecycle: nothing here is a measurement and nothing here touches a capture row.
    private readonly ScanRoundEstimateInbox ScanEstimates = new ScanRoundEstimateInbox();
    // 1.19.80: the penetration pair each peer stated for its own row. Its own box and its own lifecycle: nothing here is a
    // measurement, nothing here can create a row, and nothing here is read by a counter or a score.
    private readonly PenetrationReportInbox Penetrations = new PenetrationReportInbox();
    private readonly List<SquadPeer> Peers = new List<SquadPeer>();
    // The lookups the previous roster held, so a seat that changed hands is noticed and forgotten.
    private readonly List<ulong> Known = new List<ulong>();

    // ---- 1.19.100 (Supply-20): kind7 supply evidence, its outbound pacing and the projection helper ----
    // The ledger is fed only by OnSupplyEvidence, after the outer layer has verified sender, roster, role,
    // v8 hello, generation and recipient run. Project reads it as a pure function; nothing here is ever
    // written into a capture row, and no View* field is ever read back.
    private readonly SupplyEvidenceLedger _supplyEvidence = new SupplyEvidenceLedger();
    private Func<ulong, byte> _supplyLocalMask;
    private Func<ulong, long> _supplyLocalMedical;
    private Func<ulong, bool> _supplyHostNone;
    private bool _supplyConfigured;
    // Strictly monotonic for the process lifetime: a chain's revision is compared inside the receiver's
    // ledger, which may survive a sender-side reset, so it is never rewound.
    private uint _supplyRevision;
    private bool _supplyViewLatched;
    private bool _supplyStarted;
    private bool _supplyRosterKnown;
    private bool _supplyTainted;
    private bool _supplyComplete;
    private bool _supplyLocalPresent;
    private ulong[] _supplyMembers;
    private int _supplyMemberCount;
    private readonly ulong[] _supplyMemberScratch = new ulong[4];
    // Bound per machine: 1 self report + 4 giver contributions + 4 host summaries + slack.
    private const int MaxSupplyOutbound = 12;
    private const float SupplyResendSeconds = 3f;
    private struct SupplyOutbound
    {
        public byte Flags, Known;
        public ulong Owner;
        public uint Ammo, Tool, Medical, Revision;
        public float LastSent;
        public bool Emitted;
    }
    private readonly SupplyOutbound[] _supplyOut = new SupplyOutbound[MaxSupplyOutbound];
    private int _supplyOutCount;
    // Peers whose v8 hello was accepted at the generation recorded here. A kind7 packet may neither
    // establish a hello nor adopt a counter; a peer restarted at a new generation has to greet again.
    private readonly ulong[] _supplyHelloLookup = new ulong[8];
    private readonly uint[] _supplyHelloGeneration = new uint[8];

    // The lookup a client's master carries when the roster could not name one: "a vanilla host", which never answers and is
    // never a peer. It is named here because two other places have to tell it apart from a real authority - the display
    // path (which asks the estimate box for the authority it holds instead of answering the dash) and the roster rebuild
    // (which must not treat a frame of it as a change of hands).
    internal const ulong PlaceholderAuthority = 1UL;
    private ulong _local;
    private bool _localIsMaster;
    private uint _generation = 1;
    private float _nextSnapshot;
    private ulong _master;
    private double? _squadTotal;
    // Whether the total above covers only the rows the host could measure. It travels with the figure: a
    // host that cannot describe a slotted player says so, and the shares built on its total are then shown
    // as estimates rather than as the squad's measurement.
    private bool _squadTotalPartial;
    private int _primarySlot, _specialSlot, _classSlot, _meleeSlot;
    // How many human peers the last tick sent nothing to, so the diagnostic says it once per change
    // rather than once per frame.
    private int _withheldPeers = -1;
    // 1.19.82: the expedition this machine last recognised in the level - its non-empty session GUID, the host the roster
    // named and the local run counter at that moment. Kept across `ResetPeers` and `ResetForExpedition` (they reset the
    // association, not this record): a client that re-enters the *same* expedition has bumped its own run counter by
    // one, and the host it left behind will never send a counter this machine can accept until it rebinds the note
    // that host earned in the immediately previous run. `_expeditionGuid` is null until a non-empty GUID is observed.
    private string _expeditionGuid;
    private ulong _expeditionHost;
    private uint _expeditionGeneration;
    private bool _hasExpedition;
    // A same-GUID re-entry whose first roster frame held only the host or the local seat: the rebind stays
    // armed for this local run and is applied to the human peers the next real roster frame adds.
    private bool _resumeRebind;
    private ulong _resumeHost;
    private uint _resumeEpoch;

    // Same-number restart across expeditions: the previous run's last accepted figures per seat, kept only to
    // prove this run's stream has progressed, and the observations of this run used to establish that.
    private const int MaxLegacyPeers = 8;
    private struct LegacyFigure
    {
        public ulong Lookup;
        public uint Total, Ammo, Supply, Kills, Shots;
        public float Damage;
        public bool HasSplit;
        public uint SplitTotal, SplitAmmo, SplitTool, SplitMedical;
    }
    private struct LegacyObservation
    {
        public ulong Lookup;
        public uint Generation, Total, Ammo, Supply, Kills, Shots;
        public float Damage;
        public bool Established;
    }
    private readonly LegacyFigure[] _legacyFigures = new LegacyFigure[MaxLegacyPeers];
    private int _legacyFigureCount;
    private readonly LegacyObservation[] _legacyObservations = new LegacyObservation[MaxLegacyPeers];
    private int _legacyObservationCount;

    // 1.19.43: one late greeting for this expedition's host, from a client that has already spent its whole bounded
    // probe on it.
    //
    // The initial burst is spent inside the first seconds of an expedition, which is exactly when the host may still be
    // loading this build, and after that the loop below is silent for the rest of the run - a recorded session ended
    // with three greetings per peer and not one packet back, which is indistinguishable from a host that runs nothing.
    // This is the recovery, and it is deliberately narrow: a client only (a host owes nobody a greeting), this
    // expedition's host only (`SquadExchange._master` as the roster named it, never the placeholder a client without a
    // named host carries), asked for once and late, one packet per expedition (`SquadCapability.LateProbeBudget`),
    // handed over by the same wire gate as every other greeting, and never for data. The total a peer can ever cost is
    // therefore `ProbeBudget + LateProbeBudget` packets, and a host that runs no panel writes that many error lines at
    // most - not one per frame and not one per level.
    public const float LateHelloSeconds = 45f;
    private float _lateHelloDue = float.NaN;

    // A hello that arrived before the roster knew the player who sent it.
    //
    // The receive queue is drained on the main thread at the start of a tick and the roster is rebuilt from the
    // game's own slot list later in the same tick, so a player who joins and greets in one frame is judged
    // against the roster of the previous frame and refused as "not in this squad's roster" - the peer answers
    // on its own two-second cadence instead, and the row the pair would have exchanged in between is lost. The
    // packet is kept here for a bounded moment and re-judged by the caller right after it refreshes the roster:
    // the same policy, the same refusal for a sender that is still not in the squad, and no packet accepted
    // outside the roster this machine trusts.
    private struct DeferredHello { public ulong Sender; public uint Generation; public float ReceivedAt; }
    public const int MaxDeferredHellos = 8;
    // How long one of those hellos stays worth re-judging. It is the same order as the peer's own retry cadence,
    // so a hello that is kept longer would only duplicate what the peer already sends again.
    public const float DeferredHelloSeconds = 3f;
    private readonly List<DeferredHello> _deferred = new List<DeferredHello>();

    // How many hellos are waiting to be re-judged. Read by the headless suite and by the diagnostic line.
    public int DeferredHellos { get { return _deferred.Count; } }

    // Keeps one hello for the bounded retry above. A repeated hello from the same peer for the same run replaces
    // the timestamp instead of adding an entry, so a peer that keeps greeting cannot grow the list.
    internal void DeferHello(ulong sender, uint generation, float now)
    {
        if (sender == 0UL || sender == _local) return;
        for (int index = 0; index < _deferred.Count; index++)
        {
            if (_deferred[index].Sender != sender || _deferred[index].Generation != generation) continue;
            DeferredHello repeated = _deferred[index];
            repeated.ReceivedAt = now;
            _deferred[index] = repeated;
            return;
        }
        if (_deferred.Count >= MaxDeferredHellos) _deferred.RemoveAt(0);
        _deferred.Add(new DeferredHello { Sender = sender, Generation = generation, ReceivedAt = now });
    }

    // The oldest hello still worth re-judging, removed from the list. False once nothing is left or everything
    // left is older than `DeferredHelloSeconds`.
    internal bool TryTakeDeferredHello(float now, out ulong sender, out uint generation)
    {
        sender = 0UL; generation = 0U;
        while (_deferred.Count > 0)
        {
            DeferredHello next = _deferred[0];
            _deferred.RemoveAt(0);
            if (now - next.ReceivedAt > DeferredHelloSeconds) continue;
            sender = next.Sender; generation = next.Generation;
            return true;
        }
        return false;
    }

    // Every accepted and refused packet is published here. The runtime points it at the BepInEx logger; the
    // headless suite records it and asserts on the exact fields.
    public Action<string> Report = _ => { };

    public uint Generation => _generation;
    public int CachedRows => Cache.Count;
    public IReadOnlyList<SquadPeer> Roster => Peers;
    public double? SquadFromHost => _squadTotal;

    // The evidence this machine holds about who runs this build. Read-only for the display and for the
    // transport's own belt-and-braces gate; the exchange is what feeds it.
    public SquadCapability Capability => Discovery;

    // The configured list of players known to run this build, re-applied whenever the file is re-read.
    // It is local configuration: a new lobby clears what was learned in the old one, not this.
    internal void SetAllowlist(IEnumerable<ulong> lookups) => Discovery.SetAllowlist(lookups);

    // How many human peers this machine is deliberately not speaking to, for the diagnostic line.
    public int WithheldPeers { get { return _withheldPeers; } }

    // True when the host's total covers only the rows that host could measure, so every share divided by it
    // is an estimate. A total that is absent answers false: there is nothing to qualify.
    public bool SquadFromHostPartial => _squadTotal.HasValue && _squadTotalPartial;

    // True only when the host of this squad has answered this machine. A host that runs this mod always
    // does; one that runs no mod never can, and that is the whole evidence there is for telling the two
    // apart.
    public bool HostAnswered => _master != 0UL && Handshake.IsAnswered(_master);

    // Whether any human peer at all has answered, host or not. A lobby whose host runs nothing still has
    // this machine's own row and the rows of the clients that did answer, which is a total worth dividing
    // by - as an estimate - rather than nothing at all.
    public bool AnyPeerAnswered
    {
        get
        {
            foreach (SquadPeer peer in Peers)
                if (peer.IsHuman && !peer.IsLocal && Handshake.IsAnswered(peer.Lookup)) return true;
            return false;
        }
    }

    internal void Configure(ulong local, int primarySlot, int specialSlot, int classSlot, int meleeSlot)
    {
        _local = local;
        _primarySlot = primarySlot; _specialSlot = specialSlot; _classSlot = classSlot; _meleeSlot = meleeSlot;
    }

    internal bool HasSnapshot(ulong lookup) => Cache.Has(lookup);

    // 1.19.98: whether the current host has delivered a CombatPanel v8 row with an authoritative kill
    // block for this owner. A row carrying only damage or empty kill fields has said nothing about
    // kills, so a HawCore remote event must not be suppressed by such a snapshot's mere presence.
    internal bool HasHostSnapshot(ulong lookup)
    {
        if (_localIsMaster || _master == 0UL || _master == PlaceholderAuthority) return false;
        uint hostRun = GenerationOf(_master);
        if (hostRun == 0U || !Cache.TryGetFrom(lookup, true, hostRun, out SyncSnapshot row)) return false;
        return SyncProtocol.CarriesTierKills(row) || SyncProtocol.CarriesMeleeKills(row)
            || SyncProtocol.CarriesScoutKills(row)
            || row.Has(SyncFlags.MeleeKillsObserved) || row.Has(SyncFlags.ScoutKillsObserved);
    }
    internal uint GenerationOf(ulong lookup) => Handshake.GenerationOf(lookup);
    // 1.19.80: the highest counter this machine ever took *figures* from that sender, kept across the resets a lobby, a new
    // expedition and a change of host perform. Read by the suite and by nothing in the display path.
    internal uint FigureAnchorOf(ulong lookup) => Handshake.HighestOf(lookup);

    // 1.19.82: called after every successful `SetRoster` in the real level with the expedition's session GUID. A
    // non-empty GUID is remembered together with the host the roster named and this machine's run counter; the record
    // is kept across `ResetPeers` and `ResetForExpedition`, neither of which touches it.
    //
    // One case has to act: a CLIENT that re-enters the expedition it has just left. The local run counter moved on by
    // exactly one in `ResetForExpedition`, while the host - which never changed expedition - keeps sending the row it
    // already sent, at its own counter that this machine took in the run it left. The ledger note of that old run
    // fences every packet from that host, so the re-entered expedition would stay silent until the host's counter
    // rose above the note - which it never does inside the same expedition. Only when the remembered record is the
    // immediately preceding generation, names the same non-empty expedition GUID, the same non-zero host (never the
    // vanilla-host placeholder) and this machine is now a client, is the host's note re-anchored to the current
    // generation (`HandshakePolicy.RebindEpoch`). Every other case - another expedition, another host, the host's own
    // re-entry, a gap of more than one generation - leaves the ledger as it was; the existing fence and local epoch
    // stand.
    internal void ObserveExpedition(string sessionGuid)
    {
        if (string.IsNullOrEmpty(sessionGuid)) return;
        // An unreadable roster frame (placeholder authority) or an empty frame proves nothing about which
        // expedition this is; it must not overwrite the recorded host/run and consume the same-expedition
        // receipt that the first real frame still needs.
        if (_master == PlaceholderAuthority || _master == 0UL || (!_localIsMaster && Peers.Count == 0))
            return;
        if (_hasExpedition
            && _expeditionGuid == sessionGuid
            && _expeditionHost != 0UL
            && _expeditionHost == _master
            && _master != PlaceholderAuthority
            && !_localIsMaster
            && _expeditionGeneration != 0U
            && _expeditionGeneration == unchecked(_generation - 1U))
        {
            // Do not restore the previous display observations. Legacy data may rebind to this
            // local epoch, but the same host generation has no event freshness/coverage proof.
            // Wait for a genuinely newer host generation or a genuinely new expedition/authority.
            uint previousHostRun = Handshake.HighestOf(_master);
            if (previousHostRun != 0U)
            {
                _hostMedicalReentryFloor = previousHostRun;
                Cache.ClearHostMedicalObservations(false);
            }
            Handshake.RebindEpoch(_master, _expeditionGeneration, _generation);
            // The same re-entry leaves every other human still on the roster in this same expedition at
            // its own unchanged counter too: its rows and splits are this expedition's, not the run
            // this machine left, so the note each of them earned in the immediately preceding run is
            // re-anchored under the same constraints (same GUID, same host, client, next generation,
            // current human roster). A roster frame that arrives with only the host is completed by the
            // next real frame, which re-runs this rebind for the peers it adds.
            _resumeRebind = true;
            _resumeHost = _master;
            _resumeEpoch = _generation;
            RebindCurrentPeers(_expeditionGeneration, _generation);
        }
        else if (_resumeRebind && (sessionGuid != _expeditionGuid || _master != _resumeHost || _generation != _resumeEpoch))
            _resumeRebind = false;
        _expeditionGuid = sessionGuid;
        _expeditionHost = _master;
        _expeditionGeneration = _generation;
        _hasExpedition = true;
    }

    private void RebindCurrentPeers(uint oldEpoch, uint newEpoch)
    {
        for (int index = 0; index < Peers.Count; index++)
        {
            SquadPeer peer = Peers[index];
            if (!peer.IsHuman || peer.IsLocal) continue;
            Handshake.RebindEpoch(peer.Lookup, oldEpoch, newEpoch);
        }
    }

    // 1.19.82: true only when the current host has been accepted as the authority of this machine's own row in this
    // run and that row carries an authoritative, valid enemy-damage figure measured by that host.
    //   * accepted   the host copy is the one the receive door wrote (`OnSnapshot` files a host row under `fromHost`
    //                only after `Handshake.AcceptsFrom` and `Cache.Store` took it; `SetRoster` and
    //                `ResetForExpedition` clear the cache whenever the authority or the run changes);
    //   * this run   the copy is filed under the host's own run counter (`OnSnapshot` stores it at the generation the
    //                host packet carried), so it is read at the counter this machine's handshake has accepted from the
    //                host (`GenerationOf(_master)`) - the local run counter is this machine's own and never compares
    //                equal to the host's after a rejoin; the cache is cleared on every reset and host change;
    //   * authority  `CombatMerge.ApplyRemote`'s own rule for the local row (`own = true`): the host supplies enemy
    //                damage exactly when its snapshot carries `EnemyDamageObserved` and not `EnemyDamageEstimated`;
    //   * valid      the figure is finite and positive - an absent or zero figure is not a damage figure.
    // A row the host merely relayed about somebody else, or this machine's own copy of its row, never answers here.
    internal bool HasHostDamageForLocal
    {
        get
        {
            if (_local == 0UL || _localIsMaster || _master == 0UL || _master == PlaceholderAuthority) return false;
            if (_generation == 0U) return false;
            uint hostRun = GenerationOf(_master);
            if (hostRun == 0U) return false;
            if (!Cache.TryGetFrom(_local, true, hostRun, out SyncSnapshot row)) return false;
            if (!CombatMerge.HostSuppliesDamage(row.Has(SyncFlags.EnemyDamageObserved))) return false;
            if (row.Has(SyncFlags.EnemyDamageEstimated)) return false;
            return float.IsFinite(row.EnemyDamage) && row.EnemyDamage > 0f;
        }
    }

    // A new expedition: every figure held for another player describes the run that just ended, and the run
    // counter moves so that a packet still in flight from it cannot land in the new one's counters.
    internal void ResetForExpedition()
    {
        // 1.19.77: a receipt counts a pack of the run that just ended. Both halves - what this machine owed another seat
        // and what a peer said it applied here - go with the cached rows, the handshake and the probe.
        CaptureLegacyFigures();
        ResetLegacyObservations();
        _resumeRebind = false;
        Receipts.Clear();
        ScanEstimates.Clear();
        Penetrations.Clear();
        Cache.Clear();
        _hostMedicalGeneration = 0;
        _hostMedicalReentryFloor = 0;
        _squadTotal = null; _squadTotalPartial = false;
        Handshake.Reset();
        // A peer that never answered is probed again: the machine on the other end may only now have finished
        // loading this build, and `ProbeBudget` packets per expedition is still bounded. The one late greeting goes with
        // the run it was asked in: the next expedition earns its own clock and its own reservation.
        Discovery.ResetProbes();
        _lateHelloDue = float.NaN;
        // A hello that was waiting to be re-judged describes the run that just ended: the roster is rebuilt for the
        // new one, so a packet kept from before it must never be re-judged against that new roster - the peer may not
        // even be in this expedition, and a hello is answered only for the session that received it.
        _deferred.Clear();
        ResetSupplyLifecycle();
        unchecked { _generation++; }
        if (_generation == 0) _generation = 1;
        Report("[DIAG] squad sync run counter: this machine's run is now generation=" + _generation
            + "; every figure held for another player described the run that just ended and has been dropped.");
    }

    // The lobby was left, or this machine's role in it changed: who answered, how often they were asked,
    // which run they were in and every row they described all belong to the session that just ended.
    internal void ResetPeers()
    {
        CaptureLegacyFigures();
        ResetLegacyObservations();
        _resumeRebind = false;
        // 1.19.77: the receipts describe the session that just ended, exactly like the rows and the handshakes above.
        Receipts.Clear();
        ScanEstimates.Clear();
        Penetrations.Clear();
        Cache.Clear();
        _hostMedicalGeneration = 0;
        _hostMedicalReentryFloor = 0;
        _squadTotal = null; _squadTotalPartial = false;
        Handshake.Reset();
        Known.Clear();
        _nextSnapshot = 0f;
        // Who proved it runs this build belongs to the session that just ended. The configured list stays:
        // it names machines, not a lobby.
        Discovery.ResetEvidence();
        _withheldPeers = -1;
        // The late greeting is the session's as well: a new lobby is a new host to reach.
        _lateHelloDue = float.NaN;
        // A hello waiting for the roster is about the lobby that just ended, so it goes with it.
        _deferred.Clear();
        ResetSupplyLifecycle();
        Report("[DIAG] squad sync peers cleared: the lobby, the session or this machine's role in it changed, so every peer is fresh again.");
    }

    // The roster is rebuilt from the game's own slot list every frame. A peer that left is forgotten; the
    // host changing hands invalidates everything the previous host said.
    internal void SetRoster(IEnumerable<SquadPeer> peers, bool localIsMaster)
    {
        Peers.Clear();
        ulong master = 0;
        if (peers != null)
        {
            foreach (SquadPeer peer in peers)
            {
                if (peer.Lookup == 0UL) continue;
                Peers.Add(peer);
                if (peer.IsMaster) master = peer.Lookup;
            }
        }
        if (_local != 0UL && localIsMaster) master = _local;
        // A client whose roster does not name a master still has one: the vanilla host, which never answers.
        // Nothing is ever cached for it, but authority has to know that somebody else is the host.
        if (!localIsMaster && master == 0) master = PlaceholderAuthority;
        // A temporarily unreadable/unnamed roster is not a genuine new host. It may clear visible
        // row data, but must not erase a contradiction and allow the same host/run to reappear as known.
        bool newMedicalAuthority = master != 0UL && master != PlaceholderAuthority && master != _hostMedicalAuthority;
        if (newMedicalAuthority)
        {
            _hostMedicalAuthority = master;
            _hostMedicalGeneration = 0;
            _hostMedicalReentryFloor = 0;
            Cache.ClearHostMedicalObservations(true);
        }
        // 1.19.100: a genuine change of hands or of this machine's role clears every supply evidence chain
        // and outbound revision state of the previous authority; a placeholder frame (unreadable roster) is
        // only handled as a roster gap by UpdateSupplyRoster, so the next real host change still clears.
        bool supplyReset = _supplyStarted && (localIsMaster != _localIsMaster
            || (master != _master && master != 0UL && master != PlaceholderAuthority));
        if (master != _master)
        {
            _master = master;
            // 1.19.78: a grouping the previous authority sent described rows that authority measured, and it is dropped
            // with them. This machine's own run is unchanged by a migration, so no run counter can fence them.
            //
            // Two cases are deliberately not a migration. A roster read that came back empty is the frame in which the
            // slot list cannot be read: it clears nothing here, and the figure a peer really sent stays. And a master
            // that comes back to the authority whose rows this box already holds - the case an unreadable frame produces,
            // because it sends the master through the placeholder `1UL` - is that same authority returning, so its figure
            // is not cleared a second time by its own return (`ScanRoundEstimateInbox.Holds`). Only a real change of
            // hands, a lobby that ended or a seat that left empties it.
            if (Peers.Count > 0 && !ScanEstimates.Holds(master)) ScanEstimates.Clear();
            CaptureLegacyFigures();
            Cache.Clear(!newMedicalAuthority);
            // 1.19.80: a pair describes a row the previous authority's rows replaced, and the handshake is reset just below,
            // so it is dropped with them rather than waiting for a row of the same lookup to come back.
            Penetrations.Clear();
            _squadTotal = null; _squadTotalPartial = false;
            Handshake.Reset();
            Report("[DIAG] squad sync authority: this machine is " + (localIsMaster ? "the host" : "a client")
                + ", and the host is peer=" + master + "; every row the previous authority described has been dropped.");
        }
        if (supplyReset) TaintSupplyState();
        _localIsMaster = localIsMaster;
        Prune();
        if (_resumeRebind)
        {
            if (_generation != _resumeEpoch || _localIsMaster || _master != _resumeHost
                || _master == 0UL || _master == PlaceholderAuthority)
                _resumeRebind = false;
            else RebindCurrentPeers(unchecked(_resumeEpoch - 1U), _resumeEpoch);
        }
        UpdateSupplyRoster(supplyReset);
    }

    // A peer that is no longer slotted is dropped from the bookkeeping, so a player who later sits in that
    // seat is greeted as the newcomer it is rather than inheriting the previous occupant's run counter.
    //
    // 1.19.77: only a roster that answered can retire a seat. `CombatSync.Roster` answers with an empty list for the
    // frames in which the game's own slot list cannot be read (`SNet.Slots` null, or the read throwing - the frames in
    // which the network is closing), and treating that as "everybody left" threw away figures those peers had really
    // produced: the medical receipts a peer proved it applied to this seat are the clearest of them, because no later
    // packet repeats a count that was already sent. An empty roster is therefore "nothing is known this frame" and the
    // bookkeeping is left exactly as it was; the departures that are real are the ones a roster that holds somebody
    // reports, and the two confirmed clears - a new expedition (`ResetForExpedition`) and a new lobby or role
    // (`ResetPeers`) - are what empties everything.
    private void Prune()
    {
        if (Peers.Count == 0) return;
        bool removedCachedRow = false;
        for (int index = Known.Count - 1; index >= 0; index--)
        {
            ulong lookup = Known[index];
            bool present = false;
            foreach (SquadPeer peer in Peers) if (peer.Lookup == lookup) { present = true; break; }
            if (present) continue;
            Known.RemoveAt(index);
            Handshake.Forget(lookup);
            // The seat's next occupant is a stranger again: it proves itself or it is not spoken to.
            Discovery.Forget(lookup);
            bool hadCachedRow = Cache.Has(lookup);
            Cache.Remove(lookup);
            // 1.19.79: a seat that left is owed no receipt any more - that count was addressed to a player who is gone -
            // but what it told this machine about this machine's own seat stays: a pack it applied here was consumed
            // here, and a departure cannot un-consume it. A later occupant is a different lookup and inherits neither
            // figure; the ledger's own `Forget` carries the rest of the rule.
            Receipts.Forget(lookup);
            // 1.19.78: a seat that left carries no grouping into the expedition either - a later occupant must not inherit it.
            ScanEstimates.Forget(lookup);
            // 1.19.80: a pair describes one seat's own row, so it leaves with that seat.
            Penetrations.Forget(lookup);
            // 1.19.100: a departed or replaced seat carries no supply evidence chain: nothing it said and nothing
            // said about it can come back for a later occupant of the same lookup.
            _supplyEvidence.Forget(lookup);
            ForgetSupplyOutboundOwner(lookup);
            ForgetSupplyHello(lookup);
            removedCachedRow |= hadCachedRow;
            Report("[DIAG] squad roster departed: lookup=" + lookup + "; cachedRowRemoved="
                + hadCachedRow.ToString().ToLowerInvariant() + "; handshake state removed.");
        }
        if (removedCachedRow)
        {
            if (Cache.TryGetSquadTotal(out double remainingSquadTotal, out bool remainingPartial))
            {
                _squadTotal = remainingSquadTotal;
                _squadTotalPartial = remainingPartial;
            }
            else _squadTotal = null;
        }
        foreach (SquadPeer peer in Peers)
        {
            bool known = false;
            foreach (ulong lookup in Known) if (lookup == peer.Lookup) { known = true; break; }
            if (!known) Known.Add(peer.Lookup);
        }
    }

    private bool TryPeer(ulong lookup, out SquadPeer peer)
    {
        foreach (SquadPeer candidate in Peers)
        {
            if (candidate.Lookup != lookup) continue;
            peer = candidate;
            return true;
        }
        peer = default;
        return false;
    }

    // ---------------------------------------------------------------- what goes out

    // The packets this machine wants sent right now: a greeting to every peer it may greet and has not heard
    // from, and rows only to the peers that proved they can read them. A peer this machine holds no evidence
    // about appears in neither list - not even for a hello, because a hello is already a packet only this build
    // can read and a machine that runs no mod answers each one with an `[Error]` line in its own log. An
    // unproven peer that this machine shares with gets exactly its bounded probe: `ProbeBudget` greetings, no
    // rows, and then silence. The greeting cadence is only asked about peers that pass the gate, so the retry
    // budget is spent on machines that can answer rather than on a stranger.
    internal List<SquadSend> Tick(float now, IReadOnlyList<CombatPlayer> measured)
    {
        var sends = new List<SquadSend>();
        int withheld = 0, probing = 0;
        foreach (SquadPeer peer in Peers)
        {
            if (!peer.IsHuman || peer.IsLocal) continue;
            SquadEvidence evidence = Discovery.EvidenceOf(peer.Lookup);
            if (evidence == SquadEvidence.Nothing) { withheld++; continue; }
            if (evidence == SquadEvidence.Probe) probing++;
            if (!Handshake.ShouldGreet(peer.Lookup, now)) continue;
            // A greeting for an unproven peer costs one of the few packets that peer will ever be handed, and the
            // cost is charged *here*, where the packet is asked for: this is what bounds the queue itself, so a
            // decider that never reaches the transport still cannot probe a peer forever. The transport's gate
            // (`SquadCapability.MayPutOnWire`) then hands the reserved packet over - a gate that asked the
            // evidence alone refused exactly the greeting that had spent the last reservation, which is how an
            // unproven peer came to be handed two of the three. The line is written once, on the packet that
            // spends the last one, so a level's log carries one line per silent peer instead of one per frame.
            if (evidence == SquadEvidence.Probe && Discovery.NoteProbeSent(peer.Lookup))
                Report("[DIAG] squad sync discovery: peer=" + peer.Lookup + " has now been sent all "
                    + SquadCapability.ProbeBudget + " greeting packet(s) this machine sends it without proof; it is"
                    + " sent nothing more - no greeting and no row - until it answers, a new expedition starts or its"
                    + " seat changes hands. Each of those packets is one error line in that machine's own GTFO-API log"
                    + " when it runs no mod, which is why the probe is bounded.");
            sends.Add(new SquadSend(SquadSendKind.Hello, peer.Lookup, default(SyncSnapshot), _generation));
        }
        if (withheld != _withheldPeers)
        {
            _withheldPeers = withheld;
            // Written only when the roster holds a human peer: "0 of 0 human peer(s)" described nobody and read
            // like a fault of this machine's own, which is exactly the misleading line this replaces.
            if (HumanPeers > 0)
                Report("[DIAG] squad sync discovery: " + withheld + " of " + HumanPeers
                    + " human peer(s) are being sent nothing at all - no hello, no row - while " + probing
                    + " are inside the bounded probe of " + SquadCapability.ProbeBudget + " greeting packet(s) each and"
                    + " receive no row until they answer. A peer is spoken to when its lookup is named in"
                    + " AllowlistedPeers, or after it has itself sent this machine a packet of this build's protocol; a"
                    + " machine that runs no mod never produces one, and answers every packet it does receive with one"
                    + " GTFO-API error line in its own log, which is why the probe is bounded rather than open.");
        }
        // 1.19.43: the one late greeting, for this expedition's host only, from a client only.
        //
        // `EvidenceOf` answers `Nothing` for a peer whose bounded probe is spent, and that test is asked *before*
        // `ShouldGreet` in the loop above - deliberately, because the budget is what keeps an unmodded machine's log
        // short. The recovery therefore cannot ride that loop: it is asked here, once, against this exchange's own
        // knowledge of who the host is and of how long the expedition has run. The physical side is unchanged - the
        // packet is handed to the transport only through `SquadCapability.MayPutOnWire`, which counts it against
        // `LateProbeBudget` and pays for exactly one packet - so what a peer can cost stays bounded, and a send that
        // never reaches the transport spends the reservation rather than buying another attempt.
        if (LateHelloDue(now) && ClientHost(out ulong lateHost) && !Handshake.IsAnswered(lateHost)
            && Discovery.ProbesSent(lateHost) >= SquadCapability.ProbeBudget && Discovery.NoteLateProbe(lateHost))
        {
            sends.Add(new SquadSend(SquadSendKind.Hello, lateHost, default(SyncSnapshot), _generation));
            Report("[DIAG] squad sync discovery: host=" + lateHost + " has still not answered although this machine's"
                + " bounded probe for it was spent at the start of this expedition, so one late greeting is sent to it"
                + " now - the " + SquadCapability.LateProbeBudget + " late greeting a host costs per expedition. It is one"
                + " packet on this build's own channel rotation, it carries no row, and nothing else changes: an unproven"
                + " peer is still sent no data, the total a host can ever cost stays "
                + (SquadCapability.ProbeBudget + SquadCapability.LateProbeBudget) + " packets, and an answer - not this"
                + " greeting - is what makes it a peer this machine can read. This machine's own log can say only that no"
                + " usable host data has arrived; it cannot say which build the host runs.");
        }
        if (now < _nextSnapshot) return sends;
        _nextSnapshot = now + SnapshotSeconds;
        // 1.19.79: whether a medical receipt may travel at all on this tick. It used to travel only from a client whose
        // host had not answered, because a host that runs this build was assumed to describe every seat itself. It does
        // not describe a seat to *that seat*: a row about this machine is merged with `own = true` and a split about this
        // machine's own row is refused at the door, so the machine that opened the pack is the only witness of what it
        // put on somebody else's row - on either role, and whatever the host answers. What keeps it bounded is unchanged:
        // only a peer that proved it runs this build is addressed, only the run that peer itself confirmed is named, and
        // only a count this machine really owes travels.
        bool receiptsMayTravel = Receipts.OutboundRecipients > 0;
        // 1.19.77: the row this machine sends is the row it draws for itself. A medical pack another machine applied to
        // this seat is this seat's own consumption, so it belongs on the row this machine owns - and the other clients,
        // which were not there when it was applied and run no native bracket for it, can only learn it from here. The
        // receipt half is written into a *clone* (`CombatPlayer.Clone`), so the capture store keeps exactly what this
        // machine measured, and the split beside the row comes from the same clone, which is what keeps
        // `total == ammo + tool + medical` true for every pair this build sends.
        //
        // 1.19.79: on the HOST the receipt half stays out of its own row, exactly as in 1.19.78. A host already counts
        // the packs other players apply to its own seat through its own evidence path (`SupplyTracker.NoteRemotePack` ->
        // `MedicalPackEvidence.Settle` -> `Credit.Apply`, which runs only on the host and only for a giver that is
        // neither local nor a bot), so adding the receipt on top would print two packs for one application. The receipt
        // exists for the machine that was *not* there - a client, whose `ShouldTrack` holds only its own row and whose
        // remote-heal path is refused by that same `!SNet.IsMaster` gate.
        CombatPlayer own = ProjectOwn(Find(measured, _local), _localIsMaster ? 0 : Receipts.Received());
        foreach (SquadPeer peer in Peers)
        {
            if (!peer.IsHuman || peer.IsLocal) continue;
            // Rows go only to a machine that has already said it can read this protocol: proof from the peer
            // itself, or the operator's own list. The bounded probe never carries a row - an unproven peer has no
            // handler for one. The receiver still decides what it will take (the sender must be in its roster, and
            // a row about somebody else is only taken from its host).
            if (!CarriesRows(Discovery.EvidenceOf(peer.Lookup))) continue;
            // 1.19.79: what this machine applied to *that* peer's own seat, beside the row it may also send. It travels
            // from a client and from a host, whatever the squad's host answered, and only to a peer that proved it runs
            // this build by sending this machine a packet of it. The body names the pair it counts, so no other receiver
            // can ever be handed it, and it does not depend on this machine holding a row of its own.
            //
            // This block is asked BEFORE the role branch on purpose: a host measures every row it relays, but a relayed
            // row cannot carry "what I applied to *your* seat" - that is the one figure only this machine knows, and the
            // earlier shape (`HostRows(...); continue;`) put it after a `continue` and never sent it to anybody.
            //
            // The run in the envelope is *that peer's* run counter, not this machine's (`MedicalReceiptLedger`): the two
            // machines count their own expeditions, so the only number the receiving side can fence the receipt against
            // is its own - and this machine stamps the one it has confirmed from the peer's own packets. A peer whose
            // counter has not been heard yet has nothing to stamp, so no receipt is sent to it at all, and a count
            // accrued against another of its runs is refused rather than relabelled with this one.
            // A receipt is never addressed to the seat this roster names as the host: that machine counts what is
            // applied to it on its own evidence path, so the packet could only be refused there (see `OnMedicalReceipt`).
            if (receiptsMayTravel && Discovery.EvidenceOf(peer.Lookup) == SquadEvidence.Proven
                && !peer.IsMaster && peer.Lookup != _master)
            {
                uint peerRun = GenerationOf(peer.Lookup);
                if (Receipts.TryOutbound(_local, peer.Lookup, peerRun, out MedicalReceipt receipt))
                    sends.Add(SquadSend.OfMedicalReceipt(peer.Lookup, receipt, peerRun));
            }
            if (_localIsMaster)
            {
                // Every row this host measured, that peer's own included.
                HostRows(measured, peer.Lookup, sends);
            }
            else if (own != null)
            {
                // A host already sent this peer its own row in `HostRows`; a client sends no squad total, because only the
                // host can add the four columns up and a share of a total this machine guessed at would be a lie printed as
                // a percentage.
                sends.Add(new SquadSend(SquadSendKind.Snapshot, peer.Lookup,
                    SyncProtocol.Capture(own, _primarySlot, _specialSlot, _classSlot, _meleeSlot, 0, false), _generation));
                // 1.19.34: the split of this row's own pack use, beside it. Only the machine that owns the backpack can say
                // which kind a pack was, so this is the one packet a peer may send for its own row and no other.
                if (SyncProtocol.TryCaptureSupplyKinds(own, out SyncProtocol.SupplyKinds kinds))
                    sends.Add(SquadSend.OfSupplyKinds(peer.Lookup, kinds, _generation));
            }
            // 1.19.80 (W4): this machine's own player's penetration pair follows the ordinary row it already sends that
            // peer for its own seat - after `HostRows` on a host, after the own snapshot on a client - and is minted from
            // that same projected row and the same slot selection (`CapturePairs` asks `SyncProtocol.SlotOf` for exactly
            // the slots the snapshot above captured). It used to travel BEFORE the row, which a receiver holding no
            // cached row for that seat yet had to refuse, so the first round and the round after a weapon swap dropped
            // the pair; now the row has been sent first in the same order the receiver drains them. Only the machine
            // that owns the row counts those pellets, so no relay can carry it; it is addressed only to a peer that
            // proved it runs this build, and a row this machine did not have (`own == null`) sends no pair either.
            //
            // The run in the envelope is *that peer's* counter, the receipt's rule, because it is the only run the
            // receiving side can fence against. The body names this machine's own run (`SenderRun`), which the receiver
            // compares with the counter it already holds for this peer and never adopts.
            if (own != null && Discovery.EvidenceOf(peer.Lookup) == SquadEvidence.Proven)
            {
                uint pairRun = GenerationOf(peer.Lookup);
                if (pairRun != 0U && own.Total.PenetrationObserved && own.Total.PenetrationPellets > 0L
                    && own.Total.PenetrationHits >= own.Total.PenetrationPellets
                    && own.Total.PenetrationHits <= PenetrationReport.MaxFigure)
                    sends.Add(SquadSend.OfPenetrationReport(peer.Lookup, CapturePairs(own, _local, _generation), pairRun));
            }
        }
        // 1.19.100: supply evidence rides the same one-second snapshot cadence, after the rows and receipts
        // above; disabled unless the integrator connected the capture delegates, so old tests see no new sends.
        AppendSupplyEvidenceSends(measured, sends, now);
        return sends;
    }

    // 1.19.80: this machine's own pairs - the row total, plus one per firing slot that really carries a confirmed pair. The
    // slots are the ones this exchange is configured with, and the weapon in each is chosen by `SyncProtocol.SlotOf` - the very
    // function the snapshot beside it uses - so the pair and the row can never describe two different guns, and a row that
    // swapped its primary mid-run reports the one it holds now rather than the first weapons the store happens to remember. A
    // slot with no confirmed pair is left out entirely: an unknown weapon costs nothing instead of being folded into another
    // weapon's figure. Only the configured primary and special slots carry a gear category in the row format; class and melee
    // carry zero there, so the weapon id alone decides the match.
    private PenetrationReport CapturePairs(CombatPlayer self, ulong owner, uint run)
    {
        var report = new PenetrationReport
        {
            Owner = owner, Hits = self.Total.PenetrationHits, Pellets = self.Total.PenetrationPellets,
            SenderRun = run, Observed = 1,
        };
        for (int index = 0; index < PenetrationReport.MaxSlots && report.SlotCount < PenetrationReport.MaxSlots; index++)
        {
            int slotNumber = index == 0 ? _primarySlot : index == 1 ? _specialSlot : _classSlot;
            WeaponCombatStats weapon = SyncProtocol.SlotOf(self, slotNumber);
            if (weapon == null) continue;
            PlayerCombatStats counters = weapon.Counters;
            if (!counters.PenetrationObserved || counters.PenetrationPellets <= 0L) continue;
            if (counters.PenetrationHits < counters.PenetrationPellets || counters.PenetrationHits > PenetrationReport.MaxFigure) continue;
            var slot = new PenetrationSlot
            {
                Slot = (byte)slotNumber, Observed = 1, WeaponId = weapon.ArchetypeId,
                GearCategory = slotNumber == _primarySlot || slotNumber == _specialSlot ? weapon.GearCategoryId : 0U,
                Hits = counters.PenetrationHits, Pellets = counters.PenetrationPellets,
            };
            if (report.SlotCount == 0) report.Slot1 = slot;
            else if (report.SlotCount == 1) report.Slot2 = slot;
            else report.Slot3 = slot;
            report.SlotCount++;
        }
        return report;
    }

    // 1.19.80 (W7): which weapon the row that peer's own machine stated in that same run holds in one slot, read from
    // the exact same-side same-run snapshot `TryOwnRow` proved - never from the merged cache row, where a host's relayed
    // old identity could stand in for this player's own. Asked by the configured slot number, so a profile whose primary
    // is not slot 1 is matched by the same rule the snapshot used to fill that field.
    private bool RowIdentity(in SyncSnapshot row, byte slot, out uint weaponId, out uint gearCategory)
    {
        weaponId = 0U;
        gearCategory = 0U;
        int number = slot;
        if (number == _primarySlot) { weaponId = row.PrimaryArchetypeId; gearCategory = row.PrimaryGearCategory; }
        else if (number == _specialSlot) { weaponId = row.SpecialArchetypeId; gearCategory = row.SpecialGearCategory; }
        else if (number == _classSlot) { weaponId = row.ClassArchetypeId; }
        else if (number == _meleeSlot) { weaponId = row.MeleeArchetypeId; }
        else return false;
        return (weaponId | gearCategory) != 0U;
    }

    // 1.19.77: this machine's own row as the other seats are told about it. When nothing was received from anybody it is
    // the capture row itself, byte for byte. Otherwise it is a clone built by the same two steps the display path uses for
    // this row - the merge of the cached description of it, then the packs a peer proved this seat received - so the wire
    // carries exactly the figures this machine draws for itself, the store is never written, and no figure that came off
    // the wire is added on top of a measurement.
    private CombatPlayer ProjectOwn(CombatPlayer own, long received)
    {
        if (own == null || received <= 0) return own;
        CombatPlayer projected = own.Clone();
        if (Cache.TryGet(own.Lookup, out SyncSnapshot selfRow))
            CombatMerge.ApplyRemote(projected, selfRow, _primarySlot, _specialSlot, _classSlot, _meleeSlot, own.Lookup);
        MedicalReceiptLedger.Project(projected.Impact, received);
        return projected;
    }

    // Whether a peer in this state may be handed a row. Only a peer that proved it runs this build, or one the
    // operator named, has a handler for these bytes; the bounded probe state has none by definition.
    private static bool CarriesRows(SquadEvidence evidence)
        => evidence == SquadEvidence.Proven || evidence == SquadEvidence.Allowlisted;

    // Whether the one late greeting is due. The clock starts on the first tick of an expedition and the greeting is
    // asked for `LateHelloSeconds` later, far enough after the entry burst that it cannot be spent while the host is
    // still loading the level. Once the reservation exists (`SquadCapability.NoteLateProbe`) this answers true on every
    // later tick, and the reservation - not this clock - is what keeps it to one packet: a tick that arrives early costs
    // nothing and a tick that arrives late cannot lose the greeting.
    private bool LateHelloDue(float now)
    {
        if (!float.IsFinite(now)) return false;
        if (float.IsNaN(_lateHelloDue)) _lateHelloDue = now + LateHelloSeconds;
        return now >= _lateHelloDue;
    }

    // This expedition's host, when this machine is a client and that host is a real peer the roster named. The
    // placeholder master a client without a named host carries (`1UL`, "the vanilla host") is not a peer here and is
    // never greeted by this path: nothing is known about it, which is exactly what the roster said.
    private bool ClientHost(out ulong host)
    {
        host = 0UL;
        if (_localIsMaster || _master == 0UL || _master == _local) return false;
        if (!TryPeer(_master, out SquadPeer peer)) return false;
        if (!peer.IsHuman || peer.IsLocal) return false;
        host = _master;
        return true;
    }

    // For the diagnostic lines only: how many human peers the roster holds, and how many of them have
    // proved they run this mod. A machine that is in a level with human peers and has never heard from one
    // of them cannot be sharing anything, and that has to be visible in the log rather than inferred.
    public int HumanPeers
    {
        get { int count = 0; foreach (SquadPeer peer in Peers) if (peer.IsHuman && !peer.IsLocal) count++; return count; }
    }

    public int EverAnsweredPeers
    {
        get { int count = 0; foreach (SquadPeer peer in Peers) if (peer.IsHuman && !peer.IsLocal && Handshake.EverAnswered(peer.Lookup)) count++; return count; }
    }

    // Every row a host can describe, each one addressed to `target`. A peer's own row carries what that peer
    // measured about itself, which the host only has second hand, so the peer's exact aim, supplies and scans
    // are folded into what the host sends on about it.
    private void HostRows(IReadOnlyList<CombatPlayer> measured, ulong target, List<SquadSend> sends)
    {
        double total = 0;
        for (int index = 0; measured != null && index < measured.Count; index++)
            total += Math.Max(0, measured[index].Total.EnemyDamage);
        // A total that adds up only the rows this host holds is a *partial* squad total: a slotted player this
        // machine has no row for - a client still loading, one whose row was pruned when its slot changed - is
        // not in it. Sending that figure as the squad's measurement is how a client ends up dividing real
        // damage by a denominator short of the squad it is describing. It is still sent, because it is the only
        // total there is, but it is marked, and the receiving side prints every share built on it as an
        // estimate.
        bool partial = !RosterCoversAll(measured);
        foreach (SquadPeer peer in Peers)
        {
            // Every slotted player this host can name goes out, bots included. `IsHuman` answers "can this
            // peer be talked TO on this channel", which is why the recipient loop in `Tick` uses it - but it
            // is the wrong question for whose row is worth sending. A bot never answers and never runs this
            // mod, while the host measures its damage, staggers, kills and revives exactly as it measures a
            // human's; a client can measure none of that for itself. Sending only the human rows is why a
            // client showed the host and itself and nobody else. A roster entry with no lookup cannot be
            // described at all, and the receiver refuses `Owner == 0` anyway, so that is all that is skipped.
            if (peer.Lookup == 0UL) continue;
            CombatPlayer row = Find(measured, peer.Lookup);
            bool cached = Cache.TryGet(peer.Lookup, out SyncSnapshot fromPeer);
            SyncSnapshot snapshot;
            if (row == null)
            {
                // The host measured no row for this seat, only what the player itself reported: relay that
                // cached description rather than dropping the seat from the squad's rows.
                if (!cached) continue;
                snapshot = fromPeer;
                snapshot.SquadEnemyDamage = (float)total;
                snapshot.Set(SyncFlags.SquadDamageKnown, true);
                snapshot.Set(SyncFlags.SquadDamagePartial, partial);
            }
            else
            {
                snapshot = SyncProtocol.Capture(row, _primarySlot, _specialSlot, _classSlot, _meleeSlot, total, true, partial);
                if (cached) snapshot = CombatMerge.PreferClientOwned(snapshot, fromPeer);
            }
            sends.Add(new SquadSend(SquadSendKind.Snapshot, target, snapshot, _generation));
            // 1.19.78: the grouping this host formed for that player's confirmed marks, beside the row. Only a figure it
            // really has goes out, the packet is addressed to one peer, and a client that cannot read the kind keeps the
            // dash it printed before. Nothing is derived from the mark figures on the row.
            //
            // Two counters travel, and each fences one side. The envelope carries *that peer's* counter, not this
            // machine's, exactly as the medical receipt's does: a grouping is minted for the expedition the receiver is
            // in, so a peer whose counter this machine has never heard is sent no grouping at all - the envelope's run is
            // the only one the receiver can judge, and guessing it is how a stale figure would enter. The body carries
            // *this* machine's own run (`SenderRun`): when the host starts a new run of its own, the receiver's counter
            // does not move, so the envelope alone could not tell a grouping of the previous host run from this one's.
            uint targetRun = GenerationOf(target);
            if (targetRun != 0U && ScanRoundEstimates.TryRounds(peer.Lookup, out long groupedRounds) && groupedRounds > 0
                && groupedRounds <= ScanRoundEstimate.MaxRounds)
            {
                sends.Add(SquadSend.OfScanRoundEstimate(target, new ScanRoundEstimate
                {
                    Owner = peer.Lookup,
                    Rounds = (uint)groupedRounds,
                    SenderRun = _generation,
                }, targetRun));
            }
            // 1.19.34: the split of the row's own pack use, beside the row. 1.19.35: this is sent for *every* row the host forwards,
            // not only its own. The host counts each slotted player's packs itself - it is the machine that applies the give and the
            // heal to that player's receiver - so `TryCaptureSupplyKinds` answers for their rows as well, and a client that is not
            // connected to that player has no other way to show their kinds (review C2). The block keeps the described player as its
            // owner; the receiver accepts it from the host only for a player on its own roster, keeps the owner's own block as the
            // authority if that ever arrives, and applies it only to the exact pair the row already holds.
            if (TryForwardSupplyKinds(row, peer.Lookup, snapshot, out SyncProtocol.SupplyKinds kinds))
                sends.Add(SquadSend.OfSupplyKinds(target, kinds, _generation));
        }
    }

    // Whether this machine holds a row for every player on the roster. Row presence, not "somebody already
    // dealt damage": a seat with no row here is exactly the one the total cannot include, while a seat whose
    // row exists but carries no figure yet genuinely contributed nothing so far - marking the whole board as an
    // estimate until the last player's first shot would be a marker with no meaning. A roster entry with no
    // lookup cannot be described by anybody, so it is not a gap either.
    private bool RosterCoversAll(IReadOnlyList<CombatPlayer> measured)
    {
        foreach (SquadPeer peer in Peers)
        {
            if (peer.Lookup == 0UL) continue;
            if (Find(measured, peer.Lookup) == null) return false;
        }
        return true;
    }

    private static CombatPlayer Find(IReadOnlyList<CombatPlayer> rows, ulong lookup)
    {
        for (int index = 0; rows != null && index < rows.Count; index++)
            if (rows[index] != null && rows[index].Lookup == lookup) return rows[index];
        return null;
    }

    // The row a supply decision is read from: the measured row merged with this run's cached description and
    // the split the cache paired with it, exactly as `Project` does. Always a clone - the capture store is
    // never written. The host's own measured positive medical is kept aside as a witness so a remote
    // snapshot can neither erase it nor have it added twice.
    private CombatPlayer SupplyMergedRow(CombatPlayer measuredRow, ulong owner, out long localMedical)
    {
        CombatPlayer merged = measuredRow != null
            ? measuredRow.Clone()
            : new CombatPlayer(owner) { DisplaySlot = int.MaxValue, Name = string.Empty, StatisticsAvailable = true };
        localMedical = owner != _local && merged.Impact.SelfMedicalCredited && merged.Impact.SelfMedicalUses > 0
            ? merged.Impact.SelfMedicalUses : 0;
        if (Cache.TryGet(owner, out SyncSnapshot snapshot))
            CombatMerge.ApplyRemote(merged, snapshot, _primarySlot, _specialSlot, _classSlot, _meleeSlot, _local);
        Cache.TryApplySupplyKinds(owner, merged.Impact, owner == _local);
        return merged;
    }

    // The split forwarded beside a host's row: only the split the cache paired with the exact row and run
    // that produced `snapshot`, and only when it describes the totals `snapshot` actually carries.
    private bool TryForwardSupplyKinds(CombatPlayer measuredRow, ulong owner, in SyncSnapshot snapshot, out SyncProtocol.SupplyKinds kinds)
    {
        kinds = default;
        if (snapshot.Owner != owner) return false;
        CombatPlayer merged = SupplyMergedRow(measuredRow, owner, out _);
        if (!SyncProtocol.TryCaptureSupplyKinds(merged, out kinds)) return false;
        if (kinds.Owner != owner || kinds.Total != snapshot.SelfSupplyUses || kinds.Ammo != snapshot.SelfAmmoUses)
        {
            kinds = default;
            return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- same-number restart across runs (display only)

    private static uint LegacyKills(in SyncSnapshot s)
        => unchecked(s.KillMinor + s.KillElite + s.KillBoss + s.KillMelee + s.KillScout);

    private static uint LegacyShots(in SyncSnapshot s)
        => unchecked(s.PrimaryShots + s.SpecialShots);

    private void ResetLegacyObservations()
    {
        Array.Clear(_legacyObservations, 0, _legacyObservations.Length);
        _legacyObservationCount = 0;
    }

    private int FindLegacyFigure(ulong lookup)
    {
        for (int index = 0; index < _legacyFigureCount; index++)
            if (_legacyFigures[index].Lookup == lookup) return index;
        return -1;
    }

    private int FindLegacyObservation(ulong lookup)
    {
        for (int index = 0; index < _legacyObservationCount; index++)
        {
            LegacyObservation obs = _legacyObservations[index];
            if (obs.Lookup == lookup && obs.Generation == _generation) return index;
        }
        return -1;
    }

    private static bool LegacyProgressed(uint total, uint ammo, uint supply, uint kills, uint shots, float damage, in SyncSnapshot s)
    {
        if (s.SelfSupplyUses > total && s.SelfAmmoUses >= ammo) return true;
        if (s.SelfSupplyUses >= total && s.SelfAmmoUses > ammo) return true;
        if (s.SupplyUses > supply && s.SelfSupplyUses >= total) return true;
        if (LegacyKills(s) > kills) return true;
        if (LegacyShots(s) > shots) return true;
        return s.EnemyDamage > damage + 0.01f;
    }

    // Remember what the previous run last accepted for each seat, before the cache is cleared. These figures
    // are never displayed again; they are only compared with this run's figures to prove a fresh stream.
    private void CaptureLegacyFigures()
    {
        foreach (ulong owner in Cache.Owners)
        {
            if (owner == 0UL || !Cache.TryGet(owner, out SyncSnapshot snap)) continue;
            int slot = FindLegacyFigure(owner);
            if (slot < 0)
            {
                if (_legacyFigureCount >= MaxLegacyPeers) continue;
                slot = _legacyFigureCount++;
                _legacyFigures[slot] = default;
                _legacyFigures[slot].Lookup = owner;
            }
            LegacyFigure figure = _legacyFigures[slot];
            figure.Total = snap.SelfSupplyUses; figure.Ammo = snap.SelfAmmoUses;
            figure.Supply = snap.SupplyUses; figure.Kills = LegacyKills(snap);
            figure.Shots = LegacyShots(snap); figure.Damage = snap.EnemyDamage;
            if (Cache.TryGetSupplyKinds(owner, out SyncProtocol.SupplyKinds kinds))
            {
                figure.HasSplit = true; figure.SplitTotal = kinds.Total; figure.SplitAmmo = kinds.Ammo;
                figure.SplitTool = kinds.Tool; figure.SplitMedical = kinds.Medical;
            }
            _legacyFigures[slot] = figure;
        }
    }

    private void NoteLegacyObservation(ulong owner, in SyncSnapshot snap)
    {
        if (owner == 0UL) return;
        int slot = FindLegacyObservation(owner);
        bool established = false;
        if (slot >= 0)
        {
            LegacyObservation prior = _legacyObservations[slot];
            if (prior.Established || LegacyProgressed(prior.Total, prior.Ammo, prior.Supply, prior.Kills, prior.Shots, prior.Damage, snap))
                established = true;
        }
        int figureIndex = FindLegacyFigure(owner);
        if (figureIndex >= 0)
        {
            LegacyFigure figure = _legacyFigures[figureIndex];
            if (figure.HasSplit || figure.Total != 0U || figure.Ammo != 0U || figure.Supply != 0U
                || figure.Kills != 0U || figure.Shots != 0U || figure.Damage > 0f)
                if (LegacyProgressed(figure.Total, figure.Ammo, figure.Supply, figure.Kills, figure.Shots, figure.Damage, snap))
                    established = true;
        }
        if (slot < 0)
        {
            if (_legacyObservationCount >= MaxLegacyPeers) return;
            slot = _legacyObservationCount++;
            _legacyObservations[slot] = default;
        }
        LegacyObservation obs = slot >= 0 && _legacyObservations[slot].Lookup == owner ? _legacyObservations[slot] : default;
        obs.Lookup = owner; obs.Generation = _generation;
        obs.Total = snap.SelfSupplyUses; obs.Ammo = snap.SelfAmmoUses; obs.Supply = snap.SupplyUses;
        obs.Kills = LegacyKills(snap); obs.Shots = LegacyShots(snap); obs.Damage = snap.EnemyDamage;
        obs.Established = established || obs.Established;
        _legacyObservations[slot] = obs;
    }

    private void MarkLegacyEstablished(ulong owner)
    {
        if (owner == 0UL) return;
        int slot = FindLegacyObservation(owner);
        if (slot < 0)
        {
            if (_legacyObservationCount >= MaxLegacyPeers) return;
            slot = _legacyObservationCount++;
            _legacyObservations[slot] = default;
        }
        LegacyObservation obs = _legacyObservations[slot];
        obs.Lookup = owner; obs.Generation = _generation; obs.Established = true;
        _legacyObservations[slot] = obs;
    }

    private bool LegacyEstablished(ulong owner)
    {
        int slot = FindLegacyObservation(owner);
        return slot >= 0 && _legacyObservations[slot].Established;
    }

    // A restarted peer whose own counter happened to land on the number this machine already took in the
    // run it just left: display-only supply recovery needs the peer's qualified same-generation hello this
    // run, the current host's accepted current-generation row for that peer, and independent progress that
    // distinguishes this run's stream from a replayed old packet.
    private bool LegacyResumePreconditions(ulong peer, uint generation, out SyncSnapshot hostRow)
    {
        hostRow = default;
        if (_localIsMaster || _master == 0UL || _master == PlaceholderAuthority) return false;
        if (peer == 0UL || peer == _local || peer == _master) return false;
        if (!TryPeer(peer, out SquadPeer member) || !member.IsHuman) return false;
        if (!HasSupplyHello(peer, generation)) return false;
        if (!Handshake.TryNote(peer, out uint highest, out uint epoch)) return false;
        if (highest != generation || epoch == 0U || epoch != unchecked(_generation - 1U)) return false;
        if (!Handshake.IsAnswered(_master) || !Handshake.GenerationKnown(_master)) return false;
        uint hostRun = Handshake.GenerationOf(_master);
        if (hostRun == 0U || !Cache.TryGetHost(peer, _master, hostRun, out hostRow)) return false;
        if (hostRow.Owner != peer) return false;
        return hostRow.SelfSupplyUses != 0U || hostRow.SelfAmmoUses != 0U;
    }

    private bool TryLegacyResumeSnapshot(ulong sender, uint generation, in SyncSnapshot snapshot, bool fromHost, out SquadDecision decision)
    {
        decision = default;
        if (fromHost || snapshot.Owner != sender) return false;
        if (!LegacyResumePreconditions(sender, generation, out SyncSnapshot hostRow)) return false;
        if (snapshot.SelfSupplyUses != hostRow.SelfSupplyUses || snapshot.SelfAmmoUses != hostRow.SelfAmmoUses) return false;
        NoteLegacyObservation(sender, snapshot);
        if (!LegacyEstablished(sender)) return false;
        if (!Cache.Store(sender, generation, snapshot, false, false, sender)) return false;
        decision = Accept("snapshot", "same-number restart: the current host accepted this run's row and independent progress proves the new run; stored for display only", sender, generation);
        return true;
    }

    private bool TryLegacyResumeKinds(ulong sender, uint generation, in SyncProtocol.SupplyKinds kinds, bool fromOwner, bool fromHost, out SquadDecision decision)
    {
        decision = default;
        if (!fromOwner || fromHost || kinds.Owner != sender || !kinds.IsUsable) return false;
        if (!LegacyResumePreconditions(sender, generation, out SyncSnapshot hostRow)) return false;
        if (kinds.Total != hostRow.SelfSupplyUses || kinds.Ammo != hostRow.SelfAmmoUses) return false;
        if (Cache.TryGetFrom(sender, false, generation, out SyncSnapshot ownRow)
            && (ownRow.SelfSupplyUses != kinds.Total || ownRow.SelfAmmoUses != kinds.Ammo)) return false;
        int figureIndex = FindLegacyFigure(sender);
        if (figureIndex >= 0)
        {
            LegacyFigure figure = _legacyFigures[figureIndex];
            if (figure.HasSplit && figure.SplitTotal == kinds.Total && figure.SplitAmmo == kinds.Ammo
                && (figure.SplitTool != kinds.Tool || figure.SplitMedical != kinds.Medical)) return false;
        }
        if (Cache.TryGetSupplyKinds(sender, out SyncProtocol.SupplyKinds held)
            && (held.Total != kinds.Total || held.Ammo != kinds.Ammo || held.Tool != kinds.Tool || held.Medical != kinds.Medical))
            return false;
        if (!LegacyEstablished(sender)) return false;
        if (!Cache.StoreSupplyKinds(sender, generation, kinds, false, true, false)) return false;
        decision = Accept("supply kinds", "same-number restart: the split matches the current host's row and the independently established current run; display only", sender, generation);
        return true;
    }

    // ---------------------------------------------------------------- what comes in

    // A peer offering the protocol. Accepting it is what puts the pair in touch; the answer is a hello back,
    // and it is re-sent on a cadence, because the first answer is exactly the packet a busy lobby drops.
    internal SquadDecision OnHello(ulong sender, uint generation, float now, out bool answer, bool deferrable = true)
    {
        answer = false;
        if (sender == 0UL || sender == _local)
            return Refuse("hello", "a hello from nobody, or an echo of this machine's own packet", sender, generation);
        if (!TryPeer(sender, out _))
        {
            // Arriving a frame before the roster knew this player is not the same as not being in the squad: the
            // packet is kept for the bounded retry the caller runs right after it refreshes the roster, and it is
            // re-judged there by this very method. The refusal stands for now, and a sender that is still outside
            // the roster when it is re-judged is refused again and dropped.
            if (deferrable) DeferHello(sender, generation, now);
            return Refuse("hello", "the sender is not in this squad's roster", sender, generation);
        }
        // This packet is itself the evidence: only a machine running this build can produce one, and nothing
        // was sent to this peer to find that out. It is recorded before the run counter is judged, because a
        // stale generation still proves what the sender is, and it is what lets this machine answer at all.
        if (Discovery.NoteInbound(sender))
            Report("[DIAG] squad sync discovery: peer=" + sender + " proved it runs this build by sending this machine a hello;"
                + " it may now be answered and sent to, without this machine having probed for it.");
        if (!Handshake.AcceptsFrom(sender, generation, now, _generation, false, out bool recovered))
            return Refuse("hello", Handshake.DescribeStale(sender), sender, generation);
        // 1.19.80: the same order here, so a refused hello cannot keep a peer's liveness - and with it the send path -
        // fresh either.
        Handshake.Heard(sender, now);
        ConfirmSenderRun(sender);
        // 1.19.35: one place does the cleanup a restart needs, because three packets can consume that recovery and all three must
        // leave the cache in the same state (`ForgetRestartedRun`).
        if (recovered) ForgetRestartedRun(sender);
        NoteSupplyHello(sender, generation);
        answer = Handshake.ShouldAnswer(sender, now);
        return Accept("hello", recovered
            ? "the sender restarted, its stale cached row was cleared, and its run counter is adopted"
            : "the peer speaks this protocol and is answered", sender, generation);
    }

    // 1.19.35: a peer restarted, so the run counter this machine held for it began again and every figure the *previous* run left
    // behind has to go with the counter. The recovery itself is granted once by `Handshake.AcceptsFrom`, and three packet kinds can be
    // the one that consumes it - a hello, a row, and the split packet. A hello did this inline and a row does it inside
    // `SnapshotCache.Store`; the split packet did not, and that is the defect review C1 found: the counter was adopted while the old
    // rows stayed cached, so the restarted peer's rows were then refused as "older than the one already held" for as long as its
    // counter stayed below the old one - a whole run of rows from that player, silenced by one split packet.
    //
    // The host's restart invalidates every row (they were all described by it); any other peer's restart invalidates only its own.
    private void ForgetRestartedRun(ulong sender)
    {
        bool remoteHostRestarted = sender == _master && sender != _local;
        if (remoteHostRestarted)
        {
            // An earlier recovered counter cannot erase the stricter observation high-water scope.
            Cache.Clear(true);
            _squadTotal = null; _squadTotalPartial = false;
            // 1.19.78: the groupings this host sent described the marks it received in the run whose counter it just began
            // again, so they go with that run. The receive door refuses a grouping naming the host's previous run anyway
            // (`OnScanRoundEstimate`) - that is the fence that holds when the host merely advances without a recovery - and
            // this is the same fact seen from the other side, so no figure outlives the run that grouped it.
            ScanEstimates.Clear();
            // 1.19.80: and so does every penetration pair a peer stated for its own row of that run.
            Penetrations.Clear();
            // 1.19.100: a restarted host begins a new run of its own; every chain it fed, its summaries and
            // the whole-run roster proof go with it, and no old zero may be re-confirmed by its new run.
            TaintSupplyState();
        }
        else
        {
            Cache.Remove(sender);
            // 1.19.80 (W4): the penetration pair that peer stated for its own row was counted in the run it just
            // restarted out of, so it leaves with the row it was printed beside; the restarted peer's own new pair
            // is then taken in the new run instead of being refused as older than the one left behind.
            Penetrations.Forget(sender);
            // 1.19.100: the restarted peer's supply chains and the evidence about its seat described its old run.
            ForgetSupplyPeer(sender);
            if (Cache.TryGetSquadTotal(out double remainingTotal, out bool remainingPartial))
            {
                _squadTotal = remainingTotal;
                _squadTotalPartial = remainingPartial;
            }
            else _squadTotal = null;
        }
        Report("[DIAG] squad sync cache cleared before accepting run recovery: peer=" + sender
            + "; hostRestart=" + remoteHostRestarted.ToString().ToLowerInvariant() + "; affectedRow="
            + (remoteHostRestarted ? "all host snapshots" : "the restarted peer") + ".");
    }

    // 1.19.78: a peer's own run counter changed under this machine's eyes, so every grouping that sender formed in the run it
    // 1.19.78: this sender has just been confirmed to be in a new run of its own, so every grouping it formed in another
    // run goes now. The display cannot make that judgement by itself: a roster frame that cannot name the host resets the
    // handshake to "unknown", and an unknown counter is deliberately not allowed to invalidate an accepted figure (the
    // temporary-empty-roster rule) - so a stale row would come back the moment the counter was forgotten.
    //
    // The comparison is therefore against what each cached row remembers (`ScanRoundEstimateInbox.ForgetRunsExcept`), not
    // against a counter read before the call: an unreadable frame can forget the counter *while* a stale row survives, and
    // a guard built on "the counter changed" misses exactly that order. A row of the confirmed run itself, and a caller
    // with no counter at all, both leave the box untouched.
    //
    // One place for the three packet kinds that carry a sender's counter (hello, row, split), so no path can adopt a new run
    // while leaving another run's groupings standing.
    private void ConfirmSenderRun(ulong sender)
    {
        uint confirmed = GenerationOf(sender);
        if (confirmed == 0U) return;
        if (!_localIsMaster && sender == _master && confirmed != _hostMedicalGeneration)
        {
            bool genuinelyNew = _hostMedicalGeneration == 0U || SyncProtocol.IsNewerOrSame(confirmed, _hostMedicalGeneration);
            Cache.ClearHostMedicalObservations(genuinelyNew);
            if (genuinelyNew) _hostMedicalGeneration = confirmed;
        }
        ScanEstimates.ForgetRunsExcept(sender, confirmed);
        // 1.19.80 (W4): a penetration pair describes the run the peer's own machine stated it in. Once this machine
        // holds that peer at a different run - it advanced, or a genuine rollback was taken at its word - the pair
        // belongs to the run before and goes with it, so a restarted peer's own new pair is taken in its new run
        // instead of being refused as older than the pair left behind.
        if (Penetrations.TryGetRun(sender, out uint pairRun) && pairRun != confirmed) Penetrations.Forget(sender);
    }

    // A row from a peer. Who may speak for whom is decided from the roster and nothing else.
    internal SquadDecision OnSnapshot(ulong sender, uint generation, in SyncSnapshot snapshot, float now)
    {
        if (sender == 0UL || sender == _local)
            return Refuse("snapshot", "a row from nobody, or an echo of this machine's own packet", sender, generation);
        if (!TryPeer(sender, out SquadPeer peer))
            return Refuse("snapshot", "the sender is not in this squad's roster", sender, generation);
        // Same evidence as a hello, and recorded before the body is judged: a row that speaks for the wrong
        // run, or for a player this machine cannot accept, still came from a machine running this build.
        if (Discovery.NoteInbound(sender))
            Report("[DIAG] squad sync discovery: peer=" + sender + " proved it runs this build by sending this machine a row;"
                + " it may now be answered and sent to, without this machine having probed for it.");
        if (snapshot.Owner == 0UL)
            return Refuse("snapshot", "the row describes no player", sender, generation);
        if (!TryPeer(snapshot.Owner, out _))
            return Refuse("snapshot", "the row describes a player outside the current squad roster", sender, generation);
        // Who may describe another player: the host, or the machine this roster names as the host. The roster
        // is the authority here - a peer's own `IsMaster` flag is only one way of saying it - and a host whose
        // flag did not say so had every row about a third player refused while its rows about itself went
        // through, which reads on screen as one client seeing itself and the host and nobody else.
        bool fromHost = peer.IsMaster || (sender == _master && sender != _local);
        if (!fromHost && snapshot.Owner != sender)
            return Refuse("snapshot", "a row about another player from a peer that is not the host", sender, generation);
        if (!Handshake.AcceptsFrom(sender, generation, now, _generation, true, out bool recovered))
        {
            if (TryLegacyResumeSnapshot(sender, generation, snapshot, fromHost, out SquadDecision legacyRow)) return legacyRow;
            return Refuse("snapshot", Handshake.DescribeStale(sender), sender, generation);
        }
        // 1.19.80: the fence decides first, the liveness note follows it - a row of a run this machine has left is not
        // evidence that its sender may still be written to.
        Handshake.Heard(sender, now);
        ConfirmSenderRun(sender);
        // 1.19.78: a row a host relays for another player may not claim that player's measurement. The bit is cleared
        // here, at the one door every received row passes through, so the only row that can say `ScanUsesMeasured` is the
        // one the holder's own machine wrote - and a third machine that receives the relay a moment later sees a reported
        // figure, which is exactly what it is.
        SyncSnapshot received = snapshot;
        if (received.Owner != sender) received.Set2(SyncFlags2.ScanUsesMeasured, false);
        if (!Cache.Store(received.Owner, generation, received, fromHost, recovered, sender))
            return Refuse("snapshot", "a row from an older run than the one already held for that player", sender, generation);
        if (fromHost && received.Owner != sender && received.Owner != _local)
            NoteLegacyObservation(received.Owner, received);
        // The total and its "covers only what this host could measure" bit always move together, so a share
        // divided by a partial denominator is printed as the estimate it is.
        if (fromHost && snapshot.Has(SyncFlags.SquadDamageKnown))
        {
            _squadTotal = snapshot.SquadEnemyDamage;
            _squadTotalPartial = snapshot.Has(SyncFlags.SquadDamagePartial);
        }
        return Accept("snapshot", (recovered
            ? "the sender restarted and its run counter began again, so the counter it insists on is adopted"
            : "the row is cached for display")
            + (snapshot.Owner == _local ? "; it describes this machine's own row, which keeps its own exact counters" : ""),
            sender, generation);
    }

    // The peer answered with a protocol this build does not speak. It runs a build, so it is not a
    // stranger - but nothing this machine sends can be read by it, so every packet to it stops. Without
    // this, a mixed lobby kept putting both a hello and a row per second on the wire for a machine that
    // had already said it could not decode either.
    // 1.19.34: one player's split of their own pack use, sent beside that player's row. It is accepted from the machine that owns
    // the row, and - 1.19.35 - from the host relaying the split it counted as that player's receiver, which is the only way a client
    // that is not connected to that player can show their kinds (`HostRows` sends it, and a block about another player is only taken
    // from the host, exactly like a row about another player). Only this run is accepted, it is kept against the described owner,
    // and it is applied only where it describes the pair the row already holds.
    //
    // 1.19.35 (review C1): this is a third way into the handshake, and a recovery consumed here has to clean up exactly like a
    // recovery consumed by a hello. `AcceptsFrom` adopts the restarted peer's counter once, and while the old run's rows stayed in
    // the cache, every new row from that peer was refused as "older than the one already held" for as long as its counter stayed
    // below the old one - a split packet that happened to be the third stale packet could therefore silence the peer for a whole run.
    internal SquadDecision OnSupplyKinds(ulong sender, uint generation, in SyncProtocol.SupplyKinds kinds, float now)
    {
        if (sender == 0UL || sender == _local)
            return Refuse("supply kinds", "a split from nobody, or an echo of this machine's own packet", sender, generation);
        if (!TryPeer(sender, out SquadPeer peer))
            return Refuse("supply kinds", "the sender is not in this squad's roster", sender, generation);
        // This does not let the host overwrite an owned consumption pair. A positive, paired claim
        // from the actual current roster host is a separate lower-bound witness only.
        bool own = kinds.Owner == _local;
        bool currentHost = !_localIsMaster && sender == _master && peer.IsMaster;
        if (own && !currentHost)
            return Refuse("supply kinds", "the split describes this machine's own row, which this machine measures itself", sender, generation);
        bool fromOwner = kinds.Owner == sender;
        // Who may describe whose packs: the owner, or the machine this roster names as the host - the same authority rule a row
        // about another player already goes through (`OnSnapshot`). A non-host peer can never speak for somebody else.
        // The same predicate `OnSnapshot` uses for this sender's rows, and it is passed on with the block: the row a split
        // describes is the row this sender's own packets were written into, which is the host slot when the sender *is* the host
        // (1.19.35 fix - an owner that is also the host was filling in a peer slot that never held its row).
        bool fromHost = peer.IsMaster || (sender == _master && sender != _local);
        if (!fromOwner && !fromHost)
            return Refuse("supply kinds", "a split of another player's packs from a peer that does not own them", sender, generation);
        if (!TryPeer(kinds.Owner, out _))
            return Refuse("supply kinds", "the split describes a player outside the current squad roster", sender, generation);
        if (!kinds.IsUsable)
            return Refuse("supply kinds", "the split does not add up to the total it claims", sender, generation);
        if (own)
        {
            // An owned-row witness may neither establish nor move a handshake. The matching host
            // snapshot already proved the party, sender, run and owner in the ordinary receive path.
            bool observed = currentHost && generation == _hostMedicalGeneration && generation == GenerationOf(sender)
                && HostMedicalMayObserve(generation) && Cache.StoreHostMedicalKinds(sender, kinds.Owner, generation, kinds);
            return observed
                ? Accept("supply kinds", "a paired current-host medical observation is cached for display only; owned counters are unchanged", sender, generation)
                : Refuse("supply kinds", "this owned row has no paired positive host medical observation", sender, generation);
        }
        if (Discovery.NoteInbound(sender))
            Report("[DIAG] squad sync discovery: peer=" + sender + " proved it runs this build by sending this machine a split of a pack use.");
        if (!Handshake.AcceptsFrom(sender, generation, now, _generation, true, out bool recovered))
        {
            if (TryLegacyResumeKinds(sender, generation, kinds, fromOwner, fromHost, out SquadDecision legacyKinds)) return legacyKinds;
            return Refuse("supply kinds", Handshake.DescribeStale(sender), sender, generation);
        }
        // 1.19.80: a refused packet is not evidence that its sender is alive for this machine's send path. The liveness
        // note is written only once the fence has taken the packet, so a straggler cannot keep a peer's route warm.
        Handshake.Heard(sender, now);
        ConfirmSenderRun(sender);
        if (recovered) ForgetRestartedRun(sender);
        if (currentHost && generation == _hostMedicalGeneration && HostMedicalMayObserve(generation))
            Cache.StoreHostMedicalKinds(sender, kinds.Owner, generation, kinds);
        if (!Cache.StoreSupplyKinds(kinds.Owner, generation, kinds, recovered, fromOwner, fromHost))
            return Refuse("supply kinds", "a split from an older run than the one already held for that player", sender, generation);
        return Accept("supply kinds", fromOwner
            ? "the split is cached and fills in that row's pack kinds"
            : "the host's split for that player is cached; the player's own block replaces it when it arrives", sender, generation);
    }

    // 1.19.77: the medical receipt a peer sent about this machine's own seat.
    //
    // It is the only packet of this build that says something about a row this machine owns but did not measure, and it
    // is accepted from one sender and about one seat only: the peer has to be in this squad's roster, the receipt has to
    // name this machine's own lookup (`Recipient`) and to name that same peer as the giver (`Giver`). A receipt for
    // somebody else, or one peer speaking for another's application, is refused at the door, so no seat can ever be
    // handed a count that belongs to a different player.
    //
    // The run, and the reason this packet is not read like the other three: the number in its envelope is *this
    // machine's* run counter, echoed back by the peer that applied the pack, not the sender's own (`MedicalReceiptLedger`).
    // The two machines count their own expeditions, so a sender's counter says nothing about this one, and the only run a
    // receiving side can fence a message against is its own. Hence two refusals that no other kind has:
    //
    //   * the run it names must be this machine's current run, exactly. A receipt minted in the expedition that just
    //     ended carries that run's counter and lands here after the counter has moved, which is the crossing this closes;
    //   * the sender's own counter must already be one this machine has heard from its own packets. A receipt may not be
    //     the packet that establishes (or repairs) a sender's run, so it cannot be used to talk this machine into
    //     adopting a counter of somebody else's choosing - and a restarted sender's rows are cleaned up by the packet that
    //     really does say so (a hello, a row or a split), never by this one.
    //
    // 1.19.79, the two roles this machine can hold, which the older notes ran together:
    //
    //   * AS A SENDER a host is a giver like any other: it announces what it applied to a *client's* seat, and that client
    //     counts it (a row about this machine is merged with `own = true` and never takes supply figures from a received
    //     snapshot, so the receipt is the only witness). A receipt is never addressed to a known host - the send gate in
    //     `Tick` skips that seat.
    //   * AS A RECEIVER a client takes the receipt whatever the squad's host answered (`1.19.77` refused it, assuming an
    //     answering host describes this seat; it cannot). A HOST refuses a receipt about its own seat outright - the gate
    //     below - because it counts those packs itself (`SupplyTracker.NoteRemotePack` -> … -> `Credit.Apply`).
    //
    // What is accepted is cached against that giver for this run: the highest count wins inside one run (a duplicate, a
    // re-send and a reordered packet are the same message), and the entry this machine still holds from an earlier run of
    // its own is replaced rather than merged. `Project` is the only reader.
    internal SquadDecision OnMedicalReceipt(ulong sender, uint generation, in MedicalReceipt receipt, float now)
    {
        if (sender == 0UL || sender == _local)
            return Refuse("medical receipt", "a receipt from nobody, or an echo of this machine's own packet", sender, generation);
        if (!TryPeer(sender, out _))
            return Refuse("medical receipt", "the sender is not in this squad's roster", sender, generation);
        if (receipt.Recipient != _local)
            return Refuse("medical receipt", "the receipt describes a seat other than this machine's own", sender, generation);
        if (receipt.Giver != sender)
            return Refuse("medical receipt", "the receipt names a giver other than the peer that sent it", sender, generation);
        if (!receipt.IsUsable)
            return Refuse("medical receipt", "the receipt names nobody or no pack", sender, generation);
        // 1.19.79: no gate on the squad's host *answering*, and one new gate on this machine *being* that host.
        //
        // `1.19.77` refused every new receipt once the host answered, on the assumption that such a host describes this
        // seat itself. That assumption was wrong for a CLIENT (a row about this machine is merged with `own = true`, which
        // never takes supply figures from a received snapshot, and `OnSupplyKinds` refuses a split about this machine's
        // own row), so a client now takes the receipt whatever the host answered.
        //
        // The HOST is the mirror case and keeps `1.19.78`'s answer: it already counts the packs another player applied to
        // its own seat on its own evidence path (`SupplyTracker.NoteRemotePack` -> `MedicalPackEvidence.Settle` ->
        // `Credit.Apply`, host-only, giver neither local nor bot), so an inbound receipt about its own seat could only
        // repeat a pack it measured itself. It is refused at the door rather than accepted and ignored, so what this
        // ledger holds is always a figure this machine could not measure.
        if (_localIsMaster)
            return Refuse("medical receipt", "this machine is the squad's host: it counts the packs applied to its own seat"
                + " on its own evidence path, so a receipt for that seat could only repeat one of them", sender, generation);
        if (Discovery.NoteInbound(sender))
            Report("[DIAG] squad sync discovery: peer=" + sender + " proved it runs this build by sending this machine a medical receipt.");
        Handshake.Heard(sender, now);
        // The fence's receiving half, strict equality: this machine's own current run, nothing else.
        if (generation != _generation)
            return Refuse("medical receipt", "the receipt names run " + generation + " while this machine is in run "
                + _generation + ", so it described an expedition that is not this one", sender, generation);
        if (!Handshake.GenerationKnown(sender))
            return Refuse("medical receipt", "this machine has not heard that peer's own run counter yet, and a receipt may not be the packet that establishes one", sender, generation);
        // Within this machine's one run the ledger keeps the highest count it was told, so a packet that arrives twice,
        // late or out of order adds nothing new.
        if (!Receipts.NoteReceived(receipt, sender, _local, _generation))
            return Refuse("medical receipt", "a receipt this machine already holds for this run", sender, generation);
        return Accept("medical receipt", "the packs this peer applied to this machine's own seat are cached for run " + _generation
            + "; they reach the row this machine draws for itself", sender, generation);
    }

    // 1.19.78: the host's grouping of one player's scan rounds.
    //
    // It comes from the host and only from the host. The identities are the same ones `OnSnapshot` uses: the sender must
    // be on the roster, and only the machine this roster names as the host (or one whose own flag says it is) may
    // describe *another* player. A non-host peer describing somebody else is refused, so a client can never seed a
    // grouping for a third seat.
    //
    // The run it is fenced by is *this machine's* own, echoed back by the sender - `MedicalReceiptLedger`'s rule, for the
    // same reason: the two machines count their own expeditions, so a sender's counter says nothing about this one, and
    // the only run a receiving side can fence a message against is its own. Hence the two refusals no row-shaped packet
    // needs: the run it names must be this machine's current one exactly, and the sender's own counter must already be
    // one this machine has heard from that peer's own packets, because a grouping may not be the packet that establishes
    // (or repairs) a counter of somebody else's choosing.
    //
    // Nothing here is a measurement and nothing here is compared with one: the figure lands in its own box
    // (`ScanRoundEstimateInbox`) and the board only prints it where no measured count stands. A grouping is never derived
    // from a mark total, and no matter what it says, `ScanUses`, `ScanFirstMarks` and `ScanMarks` stay exactly what they
    // were - so a packet that never arrives costs the row the figure it printed before, not a wrong one.
    internal SquadDecision OnScanRoundEstimate(ulong sender, uint generation, in ScanRoundEstimate estimate, float now)
    {
        if (sender == 0UL || sender == _local)
            return Refuse("scan estimate", "a grouping from nobody, or an echo of this machine's own packet", sender, generation);
        if (!TryPeer(sender, out SquadPeer peer))
            return Refuse("scan estimate", "the sender is not in this squad's roster", sender, generation);
        if (!estimate.IsUsable)
            return Refuse("scan estimate", "the grouping names nobody or no round", sender, generation);
        if (!TryPeer(estimate.Owner, out _))
            return Refuse("scan estimate", "the grouping describes a player outside the current squad roster", sender, generation);
        if (estimate.Owner == _local)
            return Refuse("scan estimate", "the grouping describes this machine's own row, which this machine measures itself", sender, generation);
        // Who may group somebody else's marks: the same two answers a row about another player already goes through - the
        // roster's host, or a peer whose own master flag says so. A client describing a third seat is refused here.
        bool fromHost = peer.IsMaster || (sender == _master && sender != _local);
        if (!fromHost)
            return Refuse("scan estimate", "a grouping about another player from a peer that is not the host", sender, generation);
        if (_localIsMaster)
            return Refuse("scan estimate", "this machine is the host, so it groups the marks it receives itself and takes no grouping from a peer", sender, generation);
        if (Discovery.NoteInbound(sender))
            Report("[DIAG] squad sync discovery: peer=" + sender + " proved it runs this build by sending this machine a scan-round grouping.");
        Handshake.Heard(sender, now);
        // The fence is *this machine's* own current run, strict equality - the medical receipt's rule, and for the same
        // reason: the sender echoed back the counter it was handed, so a grouping minted in the expedition that just ended
        // names a run this machine is no longer in.
        //
        // And a grouping can never move anybody's counter. The body does carry the sender's own run (`SenderRun`), but it is
        // only ever *verified* against the baseline this machine already holds from that peer's own packets - it is never
        // adopted as one - and `AcceptsFrom` is deliberately not asked here, so a grouping can neither establish, advance
        // nor recover a sender's run. A restarted peer's rows are cleaned up by the packet that really says so (a hello, a
        // row or a split), never by this one.
        if (generation != _generation)
            return Refuse("scan estimate", "the grouping names run " + generation + " while this machine is in run "
                + _generation + ", so it described an expedition that is not this one", sender, generation);
        if (!Handshake.GenerationKnown(sender))
            return Refuse("scan estimate", "this machine has not heard that peer's own run counter yet, and a grouping may not be the packet that establishes one", sender, generation);
        // The sender's own run, strictly: the body names the run of the host that grouped the marks, and this machine
        // compares it with the counter its handshake already holds for that peer. It is a comparison and nothing else -
        // no number is adopted here - so a grouping can neither establish, advance nor repair a sender's run.
        //
        // This is the half the envelope cannot supply. When the host begins a new run of its own, *this* machine's counter
        // does not move, so an envelope-only fence would read a grouping minted in the host's previous run as this one's,
        // and - being the larger of the two figures - it would stand in for what the new run has grouped so far.
        if (estimate.SenderRun != GenerationOf(sender))
            return Refuse("scan estimate", "the grouping names run " + estimate.SenderRun + " of this host while this machine already"
                + " saw run " + GenerationOf(sender) + " from it, so it was grouped in an expedition of the host's that is not this one",
                sender, generation);
        // Inside one run of this host the highest figure wins, so a duplicate, a re-send and a reordered packet are the
        // same message; a row this host grouped in another of its runs is replaced rather than merged, because that figure
        // described marks of a run that is over.
        if (!ScanEstimates.NoteReceived(estimate, sender, _local))
            return Refuse("scan estimate", "a grouping this machine already holds at least as large, from this host, for this run", sender, generation);
        return Accept("scan estimate", "the rounds this host grouped for owner=" + estimate.Owner + " are cached for display only;"
            + " no counter, no mark figure and no score reads them", sender, generation);
    }

    // 1.19.77: one native application this machine bracketed, handed the receivers it proved. `SupplyTracker.EndApply`
    // calls this with the players its own hooks resolved, so the rule and the game's facts are one function each.
    //
    // The counter each count is accrued against is this exchange's own record of *that receiving seat's* run
    // (`Handshake.GenerationOf`), which is the number the receipt sent to it will name. Answering `0` - a seat whose own
    // packets have not been heard yet - still counts the pack, and `TryOutbound` will not spend it until the seat's
    // counter is known.
    // 1.19.80 (W4): whether one cached row is the copy the owner's own machine stated. `SnapshotCache.Store` files a
    // row under the host side whenever its sender is the roster's host (`OnSnapshot`'s `fromHost`), so a relay or a
    // host's copy of another player's row lives on the other side of the same cache entry and can never answer for
    // that player. The side is computed with exactly the rule `OnSnapshot` used for the owner's own packets.
    private bool OwnCopySide(ulong owner)
        => TryPeer(owner, out SquadPeer peer) && (peer.IsMaster || (owner == _master && owner != _local));

    // True only when the cached row for that seat is the copy its own machine stated in exactly that run. A cache
    // entry for the seat is not enough: it may hold only a host's relayed copy, or a copy from another run.
    private bool HasOwnRow(ulong owner, uint run) => TryOwnRow(owner, run, out _);

    // The exact same-side same-run row that peer's own machine stated for itself, read before any merge with a relayed
    // host copy. Used both to admit a pair and to validate its slot identities against this same snapshot.
    private bool TryOwnRow(ulong owner, uint run, out SyncSnapshot row)
    {
        row = default;
        return run != 0U && Cache.TryGetFrom(owner, OwnCopySide(owner), run, out row);
    }

    // 1.19.80: one player's own penetration pair, stated by that player's machine and by no other.
    //
    // The door is deliberately the narrowest in this file, because the figure is a claim about a row this machine also draws.
    // A pair is taken only when all of these hold:
    //   * it is not this machine's own seat - that row is measured here, and a peer's copy of it is not a measurement;
    //   * the sender is on this squad's roster and the body describes the sender itself, so no machine can state somebody
    //     else's row;
    //   * this machine holds the row that peer's own machine stated for itself in exactly the run the body names - a
    //     pair never creates a row, and a relayed copy or another run's copy is not that row;
    //   * the envelope names *this* machine's run, and the body names the sender's own run as this machine already heard it
    //     from that peer's own packets. Both are comparisons: nothing here is adopted as a counter, so a pair can neither
    //     establish, advance nor repair a handshake, and a pair minted in the sender's previous expedition cannot land in this
    //     one;
    //   * the pair moves forward (`PenetrationReportInbox.NoteReceived`), so an older, duplicated, reordered or
    //     self-contradicting body adds nothing.
    internal SquadDecision OnPenetrationReport(ulong sender, uint generation, in PenetrationReport report)
    {
        if (sender == 0UL || sender == _local)
            return Refuse("penetration", "a pair from nobody, or an echo of this machine's own packet", sender, generation);
        if (!TryPeer(sender, out _))
            return Refuse("penetration", "the sender is not in this squad's roster", sender, generation);
        if (report.Owner != sender)
            return Refuse("penetration", "the pair describes a seat other than the one it came from, and a machine may state only its own row", sender, generation);
        if (!report.IsUsable)
            return Refuse("penetration", "the pair names nobody, carries no measurement, or says fewer enemies than hitting pellets", sender, generation);
        if (generation != _generation)
            return Refuse("penetration", "the pair names run " + generation + " while this machine is in run " + _generation
                + ", so it described an expedition that is not this one", sender, generation);
        if (!Handshake.GenerationKnown(sender))
            return Refuse("penetration", "this machine has not heard that peer's own run counter yet, and a pair may not be the packet that establishes one", sender, generation);
        if (report.SenderRun != GenerationOf(sender))
            return Refuse("penetration", "the pair names run " + report.SenderRun + " of that peer while this machine already saw run "
                + GenerationOf(sender) + " from it, so it was counted in an expedition of the peer's that is not this one", sender, generation);
        // 1.19.80 (W4): holding any cached row for that seat is not proof either - the entry may hold only the host's
        // relayed copy, or a copy from another run. The pair travels beside the row that peer's own machine stated for
        // itself in that run, and only with that exact copy behind it is it taken.
        if (!TryOwnRow(sender, report.SenderRun, out SyncSnapshot ownRow))
            return Refuse("penetration", "this machine holds no row that peer itself stated in run " + report.SenderRun
                + ", and a relayed row or another run's copy cannot stand in for it", sender, generation);
        if (!Penetrations.NoteReceived(report,
                (byte slot, out uint weaponId, out uint gearCategory) => RowIdentity(ownRow, slot, out weaponId, out gearCategory)))
            return Refuse("penetration", "a pair this machine already holds at least as large, for that peer and this run", sender, generation);
        return Accept("penetration", "the pair this peer stated for its own row is cached for display only; no counter, mark figure, supply total or score reads it", sender, generation);
    }
    internal int NoteApplied(in PackApplyResult result, Func<ulong, MedicalReceiptTarget> target)
    {
        // 1.19.79: only this machine's own player may be named as the giver. `ApplyPackBot` runs the same native bracket
        // with the bot as the application's owner, so without this gate this machine would mint receipts saying *this
        // player* applied packs the game applied through a bot - a number nobody can check and nobody owns. A bracket
        // whose owner cannot be read (0) is equally not this player's.
        if (_local == 0UL || result.Owner != _local) return 0;
        return Receipts.NoteApplied(result, target, GenerationOf);
    }

    // For the headless suite and the diagnostic lines: the receipt ledger itself and the two figures it answers with.
    public MedicalReceiptLedger ReceiptLedger => Receipts;

    // For the headless suite and the display path: the rounds a host grouped for other players, as this machine was told
    // them. Display input only - no counter, mark figure, score or capture row reads it.
    public ScanRoundEstimateInbox ScanEstimateInbox => ScanEstimates;

    // 1.19.80: the penetration pair each peer stated for its own row, as this machine was told it. Display input only - no
    // counter, mark figure, supply total or score reads it, and no entry here can create a row.
    public PenetrationReportInbox PenetrationInbox => Penetrations;

    // What the settlement board asks for one row: the rounds the squad's *current* host grouped for that player, or 0
    // when it grouped nothing, when this machine was told nothing, or when the only grouping it holds was formed by an
    // authority the roster no longer names.
    //
    // The authority is supplied here rather than by the caller, so no display path can ask the box about a host the
    // roster has already replaced. One case needs the box itself: a roster read that cannot name the host - the frames in
    // which the game's own slot list is unreadable, and in which the master therefore travels through the placeholder -
    // is not a change of hands, and the figure this machine already accepted was formed by the authority it holds. So the
    // placeholder asks the box for that authority instead of answering the dash, and the panel keeps the figure it had
    // rather than dropping it for as long as the slot list stays unreadable. A real change of host empties the box, so
    // this fallback can only ever name the authority that was already accepted.
    internal long ReceivedScanRounds(ImpactCounters counters, ulong owner)
    {
        ulong authority = _master;
        if (authority == PlaceholderAuthority) authority = ScanEstimates.Authority();
        return ScanEstimates.Display(counters, owner, authority, GenerationOf(authority));
    }
    public long ReceivedReceipts => Receipts.Received();
    internal void OnPeerIncompatible(ulong sender)
    {
        if (sender == 0UL) return;
        if (!Discovery.NoteIncompatible(sender)) return;
        Report("[DIAG] squad sync discovery: peer=" + sender + " speaks another protocol version, so nothing further is"
            + " sent to it - not a hello and not a row - until it comes back speaking this build's protocol.");
    }
    private SquadDecision Accept(string what, string reason, ulong sender, uint generation)
        => Publish(what, new SquadDecision(true, reason, sender, generation, _generation));

    private SquadDecision Refuse(string what, string reason, ulong sender, uint generation)
        => Publish(what, new SquadDecision(false, reason, sender, generation, _generation));

    private SquadDecision Publish(string what, SquadDecision decision)
    {
        try { Report(decision.Line(what)); }
        catch (Exception) { /* a diagnostic sink must never take the exchange down with it */ }
        return decision;
    }

    // ---------------------------------------------------------------- display rows

    // Every row the display may draw: this machine's own measurements, each projected through the cached
    // rows, plus a row for a player this machine never measured but a host described. The capture store is
    // read, never written, so a later measurement can never be added on top of a figure that came off the
    // wire, and a figure that came off the wire can never be added into the ledger.
    //
    // 1.19.60: a row in the capture store is not by itself a row the public statistics may draw. The store also
    // holds the receiver of this machine's own medkit (`SupplyTracker.CandidateFor`), which is the right place
    // for that credit and the wrong reason to put a player on the board: on the recorded client page two seats
    // that run no mod stood there with a bare row and no figure in it. `SquadRowEligibility` answers that
    // question from evidence alone - this machine's own row, a row this run really received, or a seat this
    // machine is the authority for - and the credit stays in the store either way, so a qualified row that
    // arrives later merges on top of it.
    internal bool RoleIsMaster => _localIsMaster;

    // The two-argument form answers with this exchange's own record of the role, which is what `SetRoster` was last told.
    // An explicitly scoped temporary for the in-level refresh: the rows inside it are valid ONLY until that
    // refresh runs again. Anything that outlives a frame - a retained settlement, an outbound packet, a nested
    // read - must keep calling `Project(...)`, which still returns its own detached copy. There is no global
    // switch and no default-off branch: the caller either owns a frame or it does not.
    internal sealed class ProjectionFrame
    {
        private readonly List<CombatPlayer> _owned = new List<CombatPlayer>(8);
        private readonly List<CombatPlayer> _rows = new List<CombatPlayer>(8);

        internal ulong Generation { get; private set; }

        // The list handed back by the frame-scoped Project; cleared on Begin so no row from an earlier refresh survives.
        internal List<CombatPlayer> Rows => _rows;

        internal void Begin()
        {
            Generation++;
            _rows.Clear();
        }

        // The row object for slot `index`, created on first use and reused afterwards.
        internal CombatPlayer Own(int index)
        {
            while (_owned.Count <= index) _owned.Add(null);
            return _owned[index];
        }

        internal void Owned(int index, CombatPlayer row)
        {
            while (_owned.Count <= index) _owned.Add(null);
            _owned[index] = row;
        }
    }

    internal List<CombatPlayer> Project(IReadOnlyList<CombatPlayer> measured, ulong local)
        => Project(measured, local, _localIsMaster);

    // `localIsAuthority` is the live answer to "is this machine the host of this session", passed in by the caller
    // because only the caller can read it (this class is Unity-free). 1.19.60: that answer must not come from the
    // roster alone. `_localIsMaster` is written by `SetRoster`, so a host whose roster read throws for a few frames -
    // the exact frames in which the network is closed - would be read as a client and would drop every seat it
    // measured itself, which is "the host loses its squad because the network went away". The production call site
    // therefore asks the live fact and falls back to this exchange's own record, and the rule below is unchanged:
    // a seat is drawn when this machine measured it as the authority, or when this run received its row, or when it
    // is this machine's own row.
    //
    // `local` is the caller's reading of this machine's own lookup. A reading that came back as 0 - `SNet.LocalPlayer`
    // throwing for a frame - must not make this machine's own row look like somebody else's, so `_local` (the lookup
    // this exchange was configured with, the same one `Find(measured, _local)` uses) is the fallback for that and
    // nothing else: no row is admitted by it that the rule would otherwise have refused.
    internal List<CombatPlayer> Project(IReadOnlyList<CombatPlayer> measured, ulong local, bool localIsAuthority)
        => Project(measured, local, localIsAuthority, null);

    // `frame` is the in-level refresh's own scratch; null keeps the detached-copy contract every other caller
    // relies on (retained settlements, outbound packets, nested reads).
    internal List<CombatPlayer> Project(IReadOnlyList<CombatPlayer> measured, ulong local, bool localIsAuthority, ProjectionFrame frame)
    {
        ulong self = local != 0UL ? local : _local;
        List<CombatPlayer> rows = frame == null ? new List<CombatPlayer>() : frame.Rows;
        for (int index = 0; measured != null && index < measured.Count; index++)
        {
            CombatPlayer capture = measured[index];
            if (capture == null) continue;
            if (!SquadRowEligibility.Draws(capture.Lookup == self, Cache.Has(capture.Lookup), localIsAuthority)) continue;
            CombatPlayer display = frame == null
                ? capture.Clone()
                : capture.CloneInto(frame.Own(rows.Count));
            if (frame != null) frame.Owned(rows.Count, display);
            if (display != null) rows.Add(display);
        }
        foreach (ulong owner in Cache.Owners)
        {
            if (Contains(rows, owner)) continue;
            rows.Add(new CombatPlayer(owner) { DisplaySlot = int.MaxValue, Name = string.Empty, StatisticsAvailable = true });
        }

        // 1.19.77: the medical packs a peer applied to this machine's own seat. They reach the row this machine draws
        // for itself and nothing else - `MedicalReceiptLedger.Project` writes the row *clone*, never the capture store,
        // and the row grows by the same amount in its total and in its medical part, so the split still describes the
        // total it is printed beside.
        //
        // 1.19.79: only a CLIENT adds that count, and the authority does not - the same rule as the send path above, for
        // the same reason. A host has already measured the packs another player applied to its own seat on its own
        // evidence path (`SupplyTracker.NoteRemotePack` -> `MedicalPackEvidence.Settle` -> `Credit.Apply`, host-only, giver
        // neither local nor bot), so stacking the receipt there would make one application read as two. What 1.19.79
        // changes for the receipt is who may SEND and when it is TAKEN - a host is now a giver like any other, and a
        // receipt arrives whether the squad's host answered - not whose row may count it.
        long received = localIsAuthority ? 0 : Receipts.Received();
        foreach (CombatPlayer row in rows)
        {
            // 1.19.99: on the authority this machine measured every seat itself (`MedicalPackCredit.Apply` ->
            // `CreditSelfSupply(Medical)`). Keep that positive count before a remote ordinary row drops the
            // split below; it is carried only in the independent witness field, never in the pair's own fields.
            long localMedical = localIsAuthority && row.Lookup != self && row.Lookup != 0UL
                && row.Impact.SelfMedicalCredited && row.Impact.SelfMedicalUses > 0
                ? row.Impact.SelfMedicalUses : 0;
            if (Cache.TryGet(row.Lookup, out SyncSnapshot snapshot))
                CombatMerge.ApplyRemote(row, snapshot, _primarySlot, _specialSlot, _classSlot, _meleeSlot, self);
            // 1.19.80: the penetration pairs that peer stated for itself, written into this *projected* row and nowhere else.
            // `row` is a clone (`CombatMerge.Project`), so the capture store, the wire and this machine's own row never see it;
            // `row.Lookup != self` keeps the local row on its own measurement even if a peer echoed a copy of it.
            if (row.Lookup != self) ApplyPenetration(row);
            // 1.19.34: the split sent beside that row. It fills in the kinds only where the pair the row now holds is exactly the
            // pair the split describes, so a row is never assembled out of two machines' counts; a row whose pair came from
            // somewhere else keeps its kinds unknown, which is what the cell prints as `?`. 1.19.35: the cache also checks that the
            // block describes the *run* that row came from, so a split left over from the previous expedition cannot attach its
            // kinds to a new row that happens to hold the same total/ammo pair (review C4).
            Cache.TryApplySupplyKinds(row.Lookup, row.Impact, row.Lookup == self);
            // 1.19.77: and this machine's own row also carries what a peer proved it applied to this seat.
            if (received > 0 && row.Lookup == self) MedicalReceiptLedger.Project(row.Impact, received);
            // Never add a host total to locally/peer-observed packs; witnesses can overlap. The formatter
            // chooses the stronger bound without mutating the measured pair. A migration/reset clears the cache.
            // 1.19.99: the authority keeps the positive count it measured for a remote seat when a client
            // snapshot wipes the split; this machine's own row still reports no separate witness.
            if (localIsAuthority)
                row.Impact.HostMedicalObservedLowerBound = localMedical;
            else
                row.Impact.HostMedicalObservedLowerBound = GenerationOf(_master) != _hostMedicalGeneration
                    || !HostMedicalMayObserve(_hostMedicalGeneration)
                    ? 0 : Cache.HostMedicalLowerBound(_master, row.Lookup, _hostMedicalGeneration);
            // 1.19.100: kind7 evidence and local capture masks projected onto this clone only. The capture row
            // stays untouched, old legacy fields are read as witnesses and never rewritten, and no View* field
            // is read back into any counter or outgoing packet.
            ApplySupplyEvidenceProjection(row, self, localIsAuthority);
        }
        return rows;
    }

    // 1.19.80: the receiving half of the penetration pair, applied to a row this machine *draws* and to nothing else.
    //
    // Three refusals keep it honest:
    //   * the row must not be this machine's own (checked by the caller) - that row prints what this machine measured;
    //   * the pair must have been counted in the run this machine currently holds for that peer (`TryGetRun` against
    //     `GenerationOf`), so an expedition that ended, or a handshake that a restart replaced, cannot lend yesterday's rate
    //     to today's row;
    //   * a slot is written only on the weapon that clone really holds there and under that identity (`TryGetSlot`), so a
    //     weapon the peer no longer carries leaves its slot absent - the projection never invents a weapon to hang a pair on.
    // A row that was never told anything keeps whatever its own machine measured, and a peer's total never overwrites this
    // machine's own row because that row is skipped above.
    private void ApplyPenetration(CombatPlayer row)
    {
        if (row == null || row.Lookup == 0UL) return;
        if (!Penetrations.TryGetRun(row.Lookup, out uint run) || run != GenerationOf(row.Lookup)) return;
        // 1.19.80 (W4): read-time check. The pair is printed only beside the row that player's own machine stated in
        // that same run: a cache entry holding only the host's relayed copy, or a copy of another run, cannot stand
        // in for it, and the peer's own newer row invalidates the pair the same way a confirmation does.
        if (!HasOwnRow(row.Lookup, run)) return;
        if (Penetrations.TryGet(row.Lookup, out long hits, out long pellets))
            row.Total.RestorePenetration(hits, pellets, true);
        foreach (WeaponCombatStats weapon in row.Weapons)
        {
            if (weapon == null) continue;
            if (!Penetrations.TryGetSlot(row.Lookup, (byte)weapon.Slot, weapon.ArchetypeId, weapon.GearCategoryId,
                    out long slotHits, out long slotPellets)) continue;
            weapon.Counters.RestorePenetration(slotHits, slotPellets, true);
        }
    }

    private static bool Contains(List<CombatPlayer> rows, ulong lookup)
    {
        for (int index = 0; index < rows.Count; index++) if (rows[index].Lookup == lookup) return true;
        return false;
    }

    // ---------------------------------------------------------------- 1.19.100: Supply-20 exchange

    // The three capture delegates are connected once by CombatSync at initialization. When none is connected
    // the exchange keeps the pre-1.19.100 behaviour exactly: no kind7 packet is emitted and Project never
    // writes the supply view, so old headless tests and old pure callers are untouched.
    internal void ConfigureSupplyEvidence(Func<ulong, byte> localMask, Func<ulong, long> localMedical, Func<ulong, bool> hostNone)
    {
        _supplyLocalMask = localMask;
        _supplyLocalMedical = localMedical;
        _supplyHostNone = hostNone;
        _supplyConfigured = localMask != null || localMedical != null || hostNone != null;
    }

    private void ResetSupplyLifecycle()
    {
        _supplyEvidence.Clear();
        _supplyOutCount = 0;
        ClearSupplyHello();
        _supplyStarted = false;
        _supplyRosterKnown = false;
        _supplyTainted = false;
        _supplyComplete = false;
        _supplyMembers = null;
        _supplyMemberCount = 0;
        _supplyLocalPresent = false;
    }

    // A change of host, role, restart or roster invalidates every chain and every whole-run claim: old zeros
    // cannot survive it, and the local view will be explicitly rewritten with known=0 and the known positives.
    private void TaintSupplyState()
    {
        _supplyEvidence.WithdrawAndClear();
        _supplyOutCount = 0;
        ClearSupplyHello();
        _supplyTainted = true;
        _supplyRosterKnown = false;
        _supplyComplete = false;
        _supplyMembers = null;
        _supplyMemberCount = 0;
        _supplyLocalPresent = false;
    }

    private void ForgetSupplyPeer(ulong lookup)
    {
        if (lookup == 0UL) return;
        _supplyEvidence.Forget(lookup);
        ForgetSupplyOutboundOwner(lookup);
        ForgetSupplyHello(lookup);
        _supplyTainted = true;
        _supplyComplete = false;
    }

    private void ForgetSupplyOutboundOwner(ulong owner)
    {
        if (owner == 0UL) return;
        for (int index = _supplyOutCount - 1; index >= 0; index--)
        {
            if (_supplyOut[index].Owner != owner) continue;
            _supplyOutCount--;
            _supplyOut[index] = _supplyOut[_supplyOutCount];
            _supplyOut[_supplyOutCount] = default;
        }
    }

    private void ClearSupplyHello()
    {
        Array.Clear(_supplyHelloLookup, 0, _supplyHelloLookup.Length);
        Array.Clear(_supplyHelloGeneration, 0, _supplyHelloGeneration.Length);
    }

    private void ForgetSupplyHello(ulong lookup)
    {
        if (lookup == 0UL) return;
        for (int index = 0; index < _supplyHelloLookup.Length; index++)
        {
            if (_supplyHelloLookup[index] != lookup) continue;
            _supplyHelloLookup[index] = 0UL;
            _supplyHelloGeneration[index] = 0U;
        }
    }

    private void NoteSupplyHello(ulong lookup, uint generation)
    {
        if (lookup == 0UL || generation == 0U) return;
        int free = -1;
        for (int index = 0; index < _supplyHelloLookup.Length; index++)
        {
            if (_supplyHelloLookup[index] == lookup)
            {
                _supplyHelloGeneration[index] = generation;
                return;
            }
            if (free < 0 && _supplyHelloLookup[index] == 0UL) free = index;
        }
        if (free < 0) free = 0;
        _supplyHelloLookup[free] = lookup;
        _supplyHelloGeneration[free] = generation;
    }

    private bool HasSupplyHello(ulong lookup, uint generation)
    {
        if (lookup == 0UL || generation == 0U) return false;
        for (int index = 0; index < _supplyHelloLookup.Length; index++)
            if (_supplyHelloLookup[index] == lookup) return _supplyHelloGeneration[index] == generation;
        return false;
    }

    private bool PeerListed(ulong lookup)
    {
        for (int index = 0; index < Peers.Count; index++) if (Peers[index].Lookup == lookup) return true;
        return false;
    }

    // Rebuilds the verified human roster summary only when it actually changes (never per frame). The first
    // non-empty roster after a run/session reset establishes it; any later membership change, unreadable frame
    // or role/host change permanently taints whole-run coverage for the rest of that run.
    private void UpdateSupplyRoster(bool sessionReset)
    {
        _supplyStarted = true;
        int humanCount = 0;
        bool localFound = false;
        bool malformed = false;
        for (int index = 0; index < Peers.Count; index++)
        {
            SquadPeer peer = Peers[index];
            if (!peer.IsHuman) continue;
            if (peer.Lookup == _local) localFound = true;
            for (int seen = 0; seen < humanCount && seen < 4; seen++)
                if (_supplyMemberScratch[seen] == peer.Lookup) malformed = true;
            if (humanCount < 4) _supplyMemberScratch[humanCount] = peer.Lookup;
            humanCount++;
        }
        if (humanCount > 4) malformed = true;
        if (Peers.Count == 0 || malformed || humanCount == 0)
        {
            if (_supplyRosterKnown)
            {
                _supplyEvidence.WithdrawAndClear();
                _supplyOutCount = 0;
                _supplyTainted = true;
                _supplyRosterKnown = false;
                _supplyComplete = false;
                _supplyMembers = null;
                _supplyMemberCount = 0;
            }
            else _supplyComplete = false;
            return;
        }
        bool changed = !_supplyRosterKnown || _supplyMemberCount != humanCount;
        if (!changed)
        {
            for (int index = 0; index < humanCount; index++)
            {
                ulong lookup = _supplyMemberScratch[index];
                bool found = false;
                for (int seen = 0; seen < _supplyMemberCount; seen++)
                    if (_supplyMembers[seen] == lookup) { found = true; break; }
                if (!found) { changed = true; break; }
            }
        }
        if (changed)
        {
            if (_supplyRosterKnown)
            {
                _supplyTainted = true;
                _supplyEvidence.WithdrawAndClear();
                _supplyOutCount = 0;
            }
            ulong[] members = new ulong[humanCount];
            for (int index = 0; index < humanCount; index++) members[index] = _supplyMemberScratch[index];
            _supplyMembers = members;
            _supplyMemberCount = humanCount;
            _supplyRosterKnown = true;
        }
        bool localListed = _local != 0UL && localFound;
        if (_supplyLocalPresent && !localListed)
        {
            // This machine's own seat/role left the roster: withdraw everything and stay tainted this run.
            TaintSupplyState();
            return;
        }
        _supplyLocalPresent = localListed;
        _supplyComplete = !_supplyTainted;
    }

    // ---------------------------------------------------------------- kind7 receive door

    // Every condition is checked against the real transport sender and the handshake state already earned by
    // a v8 hello: this door never calls `AcceptsFrom`, `Heard`, `NoteInbound` or any other handshake mutation,
    // so a supply block can neither establish nor repair a peer's identity, run counter or role. Sender run
    // and this machine's run are independent counters: `generation`/`SenderRun` must be the run this machine
    // already heard from that peer, while `RecipientRun` must be this machine's own current run.
    internal SquadDecision OnSupplyEvidence(ulong sender, uint generation, in SupplyEvidence evidence, float now)
    {
        if (sender == 0UL || sender == _local)
            return Refuse("supply evidence", "a report from nobody, or an echo of this machine's own packet", sender, generation);
        if (!TryPeer(sender, out SquadPeer peer) || !peer.IsHuman)
            return Refuse("supply evidence", "the sender is not a human peer in this squad's roster", sender, generation);
        if (!evidence.IsUsable)
            return Refuse("supply evidence", "the block names no usable owner, run, revision or flags", sender, generation);
        if (!TryPeer(evidence.Owner, out _))
            return Refuse("supply evidence", "the block describes a player outside the current squad roster", sender, generation);
        if (!HasSupplyHello(sender, generation))
            return Refuse("supply evidence", "the sender has not passed a v8 hello at this generation, and a supply block may not establish one", sender, generation);
        if (!Handshake.IsAnswered(sender) || !Handshake.GenerationKnown(sender))
            return Refuse("supply evidence", "the sender's run has not been answered by this machine", sender, generation);
        uint heldSenderRun = GenerationOf(sender);
        if (heldSenderRun == 0U || heldSenderRun != generation || evidence.SenderRun != generation)
            return Refuse("supply evidence", "the block names run " + evidence.SenderRun + " or envelope run " + generation
                + " while this machine holds run " + heldSenderRun + " for that peer", sender, generation);
        if (evidence.RecipientRun != _generation)
            return Refuse("supply evidence", "the block is addressed to run " + evidence.RecipientRun
                + " while this machine is in run " + _generation, sender, generation);
        if (evidence.Flags == SupplyEvidence.FlagSelf)
        {
            if (sender != evidence.Owner)
                return Refuse("supply evidence", "a self report may describe only its sender's own row", sender, generation);
        }
        else if (evidence.Flags == SupplyEvidence.FlagHostAggregate)
        {
            if (_localIsMaster || sender != _master || !peer.IsMaster)
                return Refuse("supply evidence", "only the current host's summary is accepted, and the host never feeds its own summary back", sender, generation);
        }
        // Flags == FlagMedicalContribution: the sender is the applier; Owner may be any roster member, including
        // the sender itself (self-use) and a host-simulated bot's seat named by the host's own source.
        var report = new SupplyEvidenceLedger.Report
        {
            Owner = evidence.Owner, Revision = evidence.Revision, Ammo = evidence.Ammo, Tool = evidence.Tool,
            Medical = evidence.Medical, Known = evidence.Known, Flags = evidence.Flags,
        };
        if (!_supplyEvidence.Accept(sender, report))
            return Refuse("supply evidence", "a report this machine already holds at least as new, a regressed or a contradictory block", sender, generation);
        _supplyViewLatched = true;
        if (evidence.Flags == SupplyEvidence.FlagSelf && evidence.Owner == sender)
            MarkLegacyEstablished(sender);
        return Accept("supply evidence", "owner=" + evidence.Owner + "; flags=" + evidence.Flags + "; known=" + evidence.Known
            + "; revision=" + evidence.Revision + "; filed in the supply evidence ledger", sender, generation);
    }

    // ---------------------------------------------------------------- kind7 outbound + projection

    private readonly ulong[] _supplyTargetScratch = new ulong[4];
    private readonly uint[] _supplyTargetRunScratch = new uint[4];

    private static uint SupplyClamp(long value)
        => value <= 0L ? 0U : value >= uint.MaxValue ? uint.MaxValue : (uint)value;

    private static uint SupplyWireCount(long value)
        => value <= 0L ? 0U : value >= SupplyEvidence.MaxCount ? SupplyEvidence.MaxCount : (uint)value;

    private uint NextSupplyRevision()
    {
        uint next = unchecked(++_supplyRevision);
        if (next == 0U) next = unchecked(++_supplyRevision);
        return next;
    }

    private bool SupplyTargetEligible(ulong target, out uint run)
    {
        run = 0U;
        if (target == 0UL || target == _local) return false;
        if (!TryPeer(target, out SquadPeer peer) || !peer.IsHuman || peer.IsLocal) return false;
        if (Discovery.EvidenceOf(target) != SquadEvidence.Proven) return false;
        if (!Handshake.IsAnswered(target) || !Handshake.GenerationKnown(target)) return false;
        run = GenerationOf(target);
        return run != 0U;
    }

    private int CollectSupplyTargets(byte flags, ulong owner)
    {
        int count = 0;
        for (int index = 0; index < Peers.Count && count < 4; index++)
        {
            SquadPeer peer = Peers[index];
            if (!peer.IsHuman || peer.IsLocal) continue;
            ulong target = peer.Lookup;
            if (flags == SupplyEvidence.FlagMedicalContribution && target != _master && target != owner) continue;
            if (!SupplyTargetEligible(target, out uint run)) continue;
            bool duplicate = false;
            for (int seen = 0; seen < count; seen++) if (_supplyTargetScratch[seen] == target) { duplicate = true; break; }
            if (duplicate) continue;
            _supplyTargetScratch[count] = target;
            _supplyTargetRunScratch[count] = run;
            count++;
        }
        return count;
    }

    // Incremental send with a bounded low-frequency resend on the snapshot cadence. A chain is only touched
    // when at least one eligible answered human target exists; content changes send immediately (next 1 s
    // boundary), unchanged content is resent at most once per `SupplyResendSeconds`, and a chain that lost all
    // evidence sends an explicit Known=0 withdrawal so an old confirmation cannot stay sticky.
    private void EmitSupplyEvidence(byte flags, ulong owner, bool present, byte known, uint ammo, uint tool, uint medical,
        float now, List<SquadSend> sends)
    {
        int index = -1;
        for (int seen = 0; seen < _supplyOutCount; seen++)
        {
            if (_supplyOut[seen].Flags != flags || _supplyOut[seen].Owner != owner) continue;
            index = seen;
            break;
        }
        SupplyOutbound held = index >= 0 ? _supplyOut[index] : default;
        byte sendKnown = 0;
        uint sendAmmo = 0U, sendTool = 0U, sendMedical = 0U;
        if (present)
        {
            sendKnown = known; sendAmmo = ammo; sendTool = tool; sendMedical = medical;
        }
        else if (!held.Emitted) return;
        bool changed = !held.Emitted || held.Known != sendKnown || held.Ammo != sendAmmo
            || held.Tool != sendTool || held.Medical != sendMedical;
        if (!changed && now - held.LastSent < SupplyResendSeconds) return;
        int targets = CollectSupplyTargets(flags, owner);
        if (targets == 0) return;
        uint revision = NextSupplyRevision();
        int emitted = 0;
        for (int targetIndex = 0; targetIndex < targets; targetIndex++)
        {
            var evidence = new SupplyEvidence
            {
                Owner = owner, SenderRun = _generation, RecipientRun = _supplyTargetRunScratch[targetIndex],
                Revision = revision, Ammo = sendAmmo, Tool = sendTool, Medical = sendMedical, Known = sendKnown, Flags = flags,
            };
            if (!evidence.IsUsable) continue;
            sends.Add(SquadSend.OfSupplyEvidence(_supplyTargetScratch[targetIndex], evidence, _generation));
            emitted++;
        }
        if (emitted == 0) return;
        if (index < 0)
        {
            if (_supplyOutCount >= MaxSupplyOutbound) return;
            index = _supplyOutCount++;
        }
        _supplyOut[index] = new SupplyOutbound
        {
            Flags = flags, Owner = owner, Known = sendKnown, Ammo = sendAmmo, Tool = sendTool, Medical = sendMedical,
            Revision = revision, LastSent = now, Emitted = true,
        };
    }

    private void AppendSupplyEvidenceSends(IReadOnlyList<CombatPlayer> measured, List<SquadSend> sends, float now)
    {
        if (!_supplyConfigured || _local == 0UL) return;
        if (!_localIsMaster)
        {
            CombatPlayer own = Find(measured, _local);
            if (own != null)
            {
                long total = Math.Max(0L, own.Impact.SelfSupplyUses);
                long ammoUses = Math.Max(0L, own.Impact.SelfAmmoUses);
                long toolUses = Math.Max(0L, own.Impact.SelfToolUses);
                long medicalUses = Math.Max(0L, own.Impact.SelfMedicalUses);
                uint ammo = SupplyWireCount(ammoUses), tool = SupplyWireCount(toolUses), medical = SupplyWireCount(medicalUses);
                byte legacy = 0;
                if (own.Impact.SelfSupplyKindsKnown && ammoUses + toolUses + medicalUses == total) legacy |= 3;
                if (own.Impact.SelfMedicalComplete) legacy |= 4;
                byte known;
                if (_supplyLocalMask != null)
                {
                    byte mask = _supplyLocalMask(_local);
                    known = (byte)((mask & 3) | (legacy & 4));
                }
                else known = legacy;
                bool present = known != 0 || ammo != 0U || tool != 0U || medical != 0U;
                EmitSupplyEvidence(SupplyEvidence.FlagSelf, _local, present, known, ammo, tool, medical, now, sends);
            }
        }
        for (int index = 0; index < Peers.Count; index++) EmitLocalGiver(Peers[index].Lookup, now, sends);
        if (!PeerListed(_local)) EmitLocalGiver(_local, now, sends);
        if (_localIsMaster)
        {
            for (int index = 0; index < Peers.Count; index++) EmitHostSummaryOwner(Peers[index].Lookup, measured, now, sends);
            if (!PeerListed(_local)) EmitHostSummaryOwner(_local, measured, now, sends);
        }
    }

    private void EmitLocalGiver(ulong owner, float now, List<SquadSend> sends)
    {
        if (owner == 0UL) return;
        if (_localIsMaster && owner == _local) return;   // the host's own self-use is counted locally, once
        byte mask = _supplyLocalMask != null ? _supplyLocalMask(owner) : (byte)0;
        long raw = _supplyLocalMedical != null ? _supplyLocalMedical(owner) : 0L;
        uint count = SupplyWireCount(raw);
        bool covered = (mask & 4) != 0;
        bool present = covered || count != 0U;
        byte known = covered ? (byte)SupplyEvidence.KnownMedical : (byte)0;
        EmitSupplyEvidence(SupplyEvidence.FlagMedicalContribution, owner, present, known, 0U, 0U, count, now, sends);
    }

    private void EmitHostSummaryOwner(ulong owner, IReadOnlyList<CombatPlayer> measured, float now, List<SquadSend> sends)
    {
        if (owner == 0UL) return;
        CombatPlayer merged = SupplyMergedRow(Find(measured, owner), owner, out long localMedical);
        merged.Impact.HostMedicalObservedLowerBound = localMedical;
        var query = BuildSupplyQuery(merged, owner, _local, true, out _, out _);
        var resolved = _supplyEvidence.Project(query);
        bool present = resolved.Known != 0 || resolved.Ammo != 0U || resolved.Tool != 0U || resolved.Medical != 0U;
        EmitSupplyEvidence(SupplyEvidence.FlagHostAggregate, owner, present, resolved.Known, resolved.Ammo, resolved.Tool,
            resolved.Medical, now, sends);
    }

    // Builds the ledger query for one row from the clone on screen plus the capture delegates. The old row
    // fields are witnesses only: an intact old kind3 split supplies exact non-medical bits, old receipt
    // and host lower bound are positive medical witnesses, and old kind3 medical zero never claims coverage.
    private SupplyEvidenceLedger.Query BuildSupplyQuery(CombatPlayer row, ulong owner, ulong self, bool localIsAuthority,
        out byte mask, out long giverCount)
    {
        var query = new SupplyEvidenceLedger.Query
        {
            Owner = owner, Local = self, Host = _master == PlaceholderAuthority ? 0UL : _master,
            IsHost = localIsAuthority, Complete = _supplyComplete, Members = _supplyMembers,
        };
        uint ammo = 0U, tool = 0U, medical = 0U;
        byte localKnown = 0;
        if (row != null && row.Impact != null)
        {
            ImpactCounters impact = row.Impact;
            long total = Math.Max(0L, impact.SelfSupplyUses);
            long ammoUses = Math.Max(0L, impact.SelfAmmoUses);
            long toolUses = Math.Max(0L, impact.SelfToolUses);
            long medicalUses = Math.Max(0L, impact.SelfMedicalUses);
            ammo = SupplyClamp(ammoUses);
            tool = SupplyClamp(toolUses);
            medical = SupplyClamp(medicalUses);
            if (impact.SelfSupplyKindsKnown && ammoUses + toolUses + medicalUses == total) localKnown |= 3;
            if (impact.SelfMedicalComplete) localKnown |= 4;
            long hostLower = Math.Max(0L, impact.HostMedicalObservedLowerBound);
            if (hostLower > 0L && SupplyClamp(hostLower) > medical)
            {
                medical = SupplyClamp(hostLower);
                localKnown = (byte)(localKnown & ~4);   // a positive lower bound is never whole-run proof
            }
        }
        mask = _supplyLocalMask != null ? _supplyLocalMask(owner) : (byte)0;
        if (_supplyLocalMask != null)
        {
            byte observed = (byte)(mask & 3);
            // On this machine's own row the capture mask is authoritative for ammo/tool completeness, including
            // a withdrawn bit; on a remote row it adds to any legacy split the old protocol already proved.
            if (owner == self) localKnown = (byte)((localKnown & ~3) | observed);
            else localKnown |= observed;
        }
        // mask bit 4 is this machine as a giver source, never personal medical coverage.
        giverCount = 0L;
        if (_supplyLocalMedical != null)
        {
            long value = _supplyLocalMedical(owner);
            if (value > 0L) giverCount = value;
        }
        query.LocalAmmo = ammo;
        query.LocalTool = tool;
        query.LocalMedical = medical;
        query.LocalKnown = (byte)(localKnown & SupplyEvidenceLedger.KnownAll);
        query.LocalGiverMedical = SupplyClamp(giverCount);
        query.LocalGiverCovered = (mask & 4) != 0;
        query.HostCanConfirmNoMedical = localIsAuthority && _supplyHostNone != null && _supplyHostNone(owner);
        return query;
    }

    private void ApplySupplyEvidenceProjection(CombatPlayer row, ulong self, bool localIsAuthority)
    {
        if (row == null || row.Lookup == 0UL) return;
        var query = BuildSupplyQuery(row, row.Lookup, self, localIsAuthority, out byte mask, out long giverCount);
        bool newEvidence = _supplyEvidence.ChainCount > 0 || mask != 0 || giverCount > 0L || query.HostCanConfirmNoMedical;
        if (newEvidence) _supplyViewLatched = true;
        if (!_supplyViewLatched) return;
        var resolved = _supplyEvidence.Project(query);
        row.Impact.SetSupplyView(resolved.Known, resolved.Ammo, resolved.Tool, resolved.Medical, resolved.Withdrawn);
    }
}

// ---------------------------------------------------------------------------------------------------
// 1.19.60: which rows the public statistics may draw
// ---------------------------------------------------------------------------------------------------
//
// The recorded 2026-11-24 client session (a squad whose host runs no mod) put two bare rows on the level HUD
// halfway through the run: a weapon column of dashes, a kill column of zeros, no name, and - in the archive -
// one and five medical packs. They were the two seats that run no mod, and the only thing that had ever opened
// a row for them was this machine's own medkit: `SupplyTracker.CandidateFor` writes the receiver's credit into
// the capture store on purpose (a client's real application to a remote teammate must reach that teammate's
// row), and every row in that store was projected onto the board.
//
// The rule below is about evidence and nothing else. A row may be drawn when
//
//   own          this machine measures it itself (`lookup == local`), always;
//   described    this run received a row for it through the exchange - the receiver-side gate already refused
//                everything that is not the player's own row or the authoritative host's description of a
//                slotted player, so a cached row *is* qualified evidence, and a host's description of a
//                teammate who runs no mod, or of a bot, arrives this way;
//   authority    this machine is the host of this session and measured the seat itself, which is how a bot's
//                row and a slotted player's row exist on the authority at all.
//
// and *not* when the seat is still in the roster (a seat that left keeps no row here; a seat that stayed and
// was never measured gets none either), what a handshake answered, whether this machine happened to apply one
// medkit or five to that seat, whether every figure in the row is zero, or whether the row already has a name.
// Those are facts about this machine's own bookkeeping, never about the player's statistics, and a row admitted
// or refused by one of them is a row the player cannot account for.
//
// The receiver's raw supply ledger is untouched: the credit stays in the capture store exactly where it was
// written, so a qualified row for that seat that arrives later merges on top of it, a real zero on a drawn row
// stays a zero, and an unknown stays unknown. Nothing here deletes a figure or turns absence into a zero.
public static class SquadRowEligibility
{
    public static bool Draws(bool ownRow, bool describedByThisRun, bool measuredByThisAuthority)
        => ownRow || describedByThisRun || measuredByThisAuthority;
}
