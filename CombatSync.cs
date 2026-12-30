using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using Player;
using SNetwork;

namespace HawChow.GTFOCombatPanel;

// The runtime half of the squad exchange: it turns the game's own slot list into a roster, hands the
// exchange the rows this machine measured, puts the packets the exchange asks for on the game's byte
// channel, and feeds the packets that come back in. Every decision - who may speak for whom, which run a
// packet belongs to, what a peer's row ends up saying - is made by `SquadExchange`, which has no reference
// to Unity, SNet or Harmony and is therefore asserted headlessly.
//
//   host   - reads every player's fire, damage and backpack itself, so it sends one row per slotted player
//            to every peer it may speak to. Its rows are authoritative for damage.
//   client - sends its own row, and only its own row, to every peer it may speak to, and shows the rows
//            the host sends it.
//   either - greets a peer on a cadence once that peer is known to run this build: either its lookup is
//            named in this machine's own configuration, or it has itself sent this machine one of these
//            packets. Nothing - a greeting included - is sent to a machine there is no evidence about. The
//            one exception is the bounded probe the `ShareWithEveryPlayer` default buys: at most
//            `SquadCapability.ProbeBudget` greetings over an expedition, no rows, because a machine that
//            runs no mod does not ignore these bytes - GTFO-API answers each unregistered event with one
//            `[Error]` line in that machine's own log (10225 of them for this event in one recorded run).
//
// Nothing a packet carries is ever written into the capture ledger. `CombatTracker.Store` holds only what
// this machine measured; a received snapshot is cached raw and a row is *projected* for display by cloning
// the local row and folding the cached figures into the clone. That is what stops a host's measured damage
// from being replaced by a client's estimate, stops the next real hit from being added on top of a figure
// that came off the wire, and stops a host that does not run this mod - and so sends nothing - from
// blanking a client's own row.
//
// The transport is `SquadNet`: the game's own byte channel, taken back in a prefix on
// `SNet_Replication.RecieveBytes`. `SquadNet.MaySend` is set here from the exchange's evidence, so the
// transport refuses on its own account anything the exchange should not have asked for, a greeting
// included.
internal static class CombatSync
{
    private static readonly SquadExchange Exchange = new SquadExchange();
    private static bool _armed;
    private static bool _wasMaster;
    private static bool _loggedUnarmed, _loggedSendError, _loggedOutbound;
    // Which peers answered with a protocol this build does not speak. One line per peer rather than one per
    // session: the session-wide latch named whichever peer replied first and then said nothing about the
    // rest, so a lobby where every peer was on an older build read as though only one of them was.
    private static readonly HashSet<ulong> Mismatched = new HashSet<ulong>();
    private static readonly HashSet<string> ReportedSync = new HashSet<string>();
    // Per-packet diagnostics are bounded per peer and per kind of packet (`SyncLogPolicy`): the recorded survival
    // session spent 243 of this mod's 634 lines on three shapes that repeat every couple of seconds for the whole
    // expedition (supply kinds 161, row 49, snapshot 33). Nothing about the wire changes; only the rate it is spoken at.
    private static readonly SyncLogPolicy Packets = new SyncLogPolicy();
    // 1.19.100: kind-7 accepted/refused totals since the last lobby or expedition reset. This is the whole kind-7
    // diagnostic: an enable line at arm and one summary at the existing flush points, never a line per packet and
    // never a player name or lookup.
    private static int _supplyAccepted, _supplyRefused;
    private static eGameStateName _lastState = eGameStateName.Lobby;
    // The level clock for the inbound diagnostic, and the two once-per-level lines it guards. A squad that
    // exchanges nothing looks identical, from either screen, to a build that cannot exchange anything, so
    // both facts are written down while the level is up rather than inferred afterwards. The clock, the two
    // latches and the evidence they are decided on (`Heard`) belong to one object and to one level: they
    // start on the tick a level begins and stop on the tick it ends, which is what stops a new level from
    // inheriting the previous one's clock - and therefore from being told it is 1416 s old and silent.
    private static readonly LevelDiagnosticClock LevelClock = new LevelDiagnosticClock();
    // Which direction is known to work: a peer is heard here the moment any packet of its arrives, and this
    // machine is known to be heard by it the moment it sends again after this machine sent it something.
    private static readonly Dictionary<ulong, int> Heard = new Dictionary<ulong, int>();
    private static readonly HashSet<ulong> SentTo = new HashSet<ulong>();
    private static readonly HashSet<ulong> Confirmed = new HashSet<ulong>();
    // Who this machine is allowed to start a conversation with. The list is the operator's: lookups of
    // players known to run this build, read from this plugin's own configuration file. Everything else is
    // learned the only way a machine without a mod cannot imitate - by the peer speaking first.
    private static ConfigEntry<string> _allowlistEntry;
    private static string _allowlistText;
    private static readonly List<ulong> Allowlist = new List<ulong>();
    // Whether this machine shares with the whole slot list. The default is on: the transport this build uses
    // is the one the rest of the scene broadcasts on, and a machine that runs no mod drops those bytes. Off
    // keeps the previous release's rule for an operator who wants a lobby of named machines only.
    private static ConfigEntry<bool> _shareEntry;
    private static bool _share = true;
    private static bool _shareApplied;
    // Guards `BindDiscoveryConfig` against being re-entered from the two appliers it calls.
    private static bool _binding;
    // The id of the expedition this machine is in, read from the game once per expedition and handed to the
    // exchange every tick while a level is up. Reading the IL2CPP static is not free and may throw while the
    // game is still loading it, so the value is cached here, cleared by `ResetExpedition`, and an empty or
    // failed read is retried at most once a second. The id is never logged.
    private const float SessionGuidRetrySeconds = 1f;
    private static string _sessionGuid;
    private static bool _sessionGuidRead;
    private static float _sessionGuidNextTry;

    private static int PrimarySlot => (int)InventorySlot.GearStandard;
    private static int SpecialSlot => (int)InventorySlot.GearSpecial;
    private static int ClassSlot => (int)InventorySlot.GearClass;
    private static int MeleeSlot => (int)InventorySlot.GearMelee;

    private static float Now
    {
        get { try { return UnityEngine.Time.realtimeSinceStartup; } catch { return 0f; } }
    }

    internal static bool HasSnapshot(ulong lookup) => Exchange.HasSnapshot(lookup);
    // 1.19.98: a delivered host v8 row is the trusted kill line for that owner; HawCore remote events
    // must never be added on top of it, nor overwrite it.
    internal static bool HasHostKillRow(ulong lookup) => Exchange.HasHostSnapshot(lookup);
    internal static uint Generation => Exchange.Generation;
    internal static uint GenerationOf(ulong lookup) => Exchange.GenerationOf(lookup);

    // True when the host of this session is known to run this mod: it answered a greeting, which is the
    // only evidence there is. This is a handshake only and does not mean this machine's own statistics
    // have arrived; the local damage fallbacks use `HostHasDamageForLocal` instead.
    internal static bool HostRunsMod => SNet.IsMaster || Exchange.HostAnswered;

    // True when authoritative enemy damage for this machine's own row is actually available: this machine is
    // the host and measures every blow itself, or the host has delivered damage for the local row through the
    // exchange. A host having answered a greeting (`HostRunsMod`) is only a handshake and does not by itself
    // mean this machine's own statistics arrived, so local fallbacks key off this gate instead.
    internal static bool HostHasDamageForLocal => SNet.IsMaster || Exchange.HasHostDamageForLocal;

    // The squad total the board divides by. A host that runs this mod states its own; a lobby whose host
    // runs none never will, so the total is then every row the exchange could actually reach - this
    // machine's own measurement plus each peer's own row - and it is an estimate, because a squadmate that
    // answered nothing is not in it. It is never a dash when there is something real to divide by, and
    // never presented as measured when it is not.
    //
    // W-final: the absence path must not project. A host answers null, and a client whose host has stated no
    // total while nobody answered answers null - both used to call `DisplayRows()` first, projecting the whole
    // store and every cached row only to throw the list away. The per-refresh callers keep using
    // `SquadTotalOf(rows)` on the list they already projected.
    internal static double? SquadTotal
    {
        get
        {
            if (SNet.IsMaster) return null;
            double? host = Exchange.SquadFromHost;
            if (!host.HasValue && !Exchange.AnyPeerAnswered) return null;
            double total = SquadDamageSum(DisplayRows());
            return host.HasValue ? Math.Max(host.Value, total) : total;
        }
    }

    // The same answer, from a squad list the caller has ALREADY projected. A client's board asks for this on
    // every refresh, and `SquadTotal` behind it would project the whole roster a second time for one
    // denominator - the client path that measures the least was paying for the most projections.
    internal static double? SquadTotalOf(IReadOnlyList<CombatPlayer> rows)
    {
        if (SNet.IsMaster) return null;
        double? host = Exchange.SquadFromHost;
        if (!host.HasValue && !Exchange.AnyPeerAnswered) return null;
        double total = SquadDamageSum(rows);
        return host.HasValue ? Math.Max(host.Value, total) : total;
    }

    private static double SquadDamageSum(IReadOnlyList<CombatPlayer> rows)
    {
        double total = 0;
        for (int index = 0; rows != null && index < rows.Count; index++)
        {
            CombatPlayer row = rows[index];
            if (row?.Total != null) total += Math.Max(0, row.Total.EnemyDamage);
        }
        return total;
    }

    internal static void Register()
    {
        if (_armed) return;
        _armed = true;
        try
        {
            // `Exchange.Report` is an `Action<string>`; the per-packet policy needs the bool `Line` returns, so the
            // exchange's own lines keep their existing exactly-once behaviour through a discard wrapper.
            Exchange.Report = text => { Line(text); };
            // 1.19.100: the three per-run capture delegates the exchange reads to build and project kind7 supply
            // evidence. They only read the trackers; a machine without capture hooks answers "not proven" rather
            // than inventing a zero.
            Exchange.ConfigureSupplyEvidence(SupplyTracker.LocalSupplyMask, SupplyTracker.LocalMedicalContribution, SupplyTracker.HostCanConfirmNoMedical);
            Plugin.Logger.LogInfo("[DIAG] squad sync supply evidence: enabled; kind=7 rides the same transport beside the rows; the exchange verifies the sender, role and run before filing; one accepted/refused summary is written per reset and no per-packet line is written.");
            SquadNet.OnHello = OnHello;
            SquadNet.OnSnapshot = OnSnapshot;
            SquadNet.OnProtocolMismatch = OnProtocolMismatch;
            // 1.19.34: the pack kinds that ride beside a row. A peer that does not send them leaves that row's kinds
            // unknown - this handler is never needed to keep reading the rows that peer does send.
            SquadNet.OnSupplyKinds = OnSupplyKinds;
            // 1.19.77: the medical receipt a peer sends about this machine's own seat. A peer that does not know the kind
            // never sends one, and every other packet keeps its meaning.
            SquadNet.OnMedicalReceipt = OnMedicalReceipt;
            // 1.19.78: the rounds a host grouped for a player's marks. A peer that does not know the kind never sends one,
            // and every other packet this build reads keeps its meaning.
            SquadNet.OnScanRoundEstimate = OnScanRoundEstimate;
            // 1.19.80: one player's own penetration pair, stated by the machine that owns that row. A peer that does not
            // know the kind never sends one, and every other packet this build reads keeps its meaning.
            SquadNet.OnPenetrationReport = OnPenetrationReport;
            // 1.19.100: one seat's supply evidence block, stated over its own kind beside the rows. A peer that does not
            // know the kind never sends one, and every other packet this build reads keeps its meaning.
            SquadNet.OnSupplyEvidence = OnSupplyEvidence;
            // 1.19.80: the run this machine is in, for the queue's own fence. A packet the channel accepted in one run is
            // dropped if it is still queued when this machine has moved to the next one; in-frame packets are unaffected,
            // because the two reads happen inside the same frame and see the same counter.
            SquadNet.LocalEpoch = () => Exchange.Generation;
            // The transport's own gate. It answers from the same evidence the exchange does and hands over the
            // greeting the exchange reserved, so a packet the exchange should never have asked for cannot reach
            // the wire by any other route; before the configuration is read the gate refuses everything, which is
            // the safe answer.
            SquadNet.MaySend = MayBeSpokenTo;
            BindDiscoveryConfig();
            // GTFO-API is the transport this build prefers: its free-sized event already carries a fixed
            // replicator key, a long magic and a version signature, which is why the rest of the scene can
            // broadcast on it. The game's own byte channel stays armed underneath for a machine that does not
            // run that API, so a squad is never silent merely because one half of it lacks the library.
            bool api = SquadNet.TryBindApi();
            Plugin.Logger.LogInfo("[DIAG] squad sync armed: sharing with "
                + (ShareMode
                    ? "every unproven player in the slot list through a bounded probe of "
                        + SquadCapability.ProbeBudget + " greeting(s) per expedition, and with named and proven players in full"
                    : "named and proven players only")
                + "; transport=" + (api ? "GTFO-API free-sized event" : "SNet.Core.SendBytes with a key+magic gate")
                + ". The greeting runs at its usual cadence (2s burst, 10s keep-alive) for a peer that may be greeted,"
                + " the host sends its squad rows each second and a client sends only its own measurements. Received"
                + " rows are queued for main-thread authority checks and display projection; snapshot Owner identifies"
                + " the player described, not the sender.");
        }
        catch (Exception error)
        {
            _armed = false;
            if (!_loggedUnarmed)
            {
                _loggedUnarmed = true;
                Plugin.Logger.LogWarning("squad sync could not be armed on this build and the panel keeps working from locally observed data only: " + error.GetType().Name + ": " + error.Message);
            }
        }
    }

    // The one signal that can start a conversation between two machines that have never met is this
    // machine's own configuration, so it is read from the plugin's config file rather than invented. The
    // keys live under [Squad Sync] beside the panel's own; a file that has never been edited simply names
    // nobody, and the panel then shares with machines that spoke first and with none else.
    private static void BindDiscoveryConfig()
    {
        try
        {
            ConfigFile config = Plugin.Instance != null ? Plugin.Instance.Config : null;
            if (config == null)
            {
                Plugin.Logger.LogWarning("[DIAG] squad sync discovery: the configuration file is not reachable yet, so this"
                    + " machine shares with every player in its slot list through the bounded probe ("
                    + SquadCapability.ProbeBudget + " greeting(s) per expedition, no rows until a peer answers) and keeps no"
                    + " allowlist. A configuration failure must never be able to silence sharing, so the default is applied"
                    + " here rather than waited for.");
                _share = true;
                _shareApplied = true;
                Exchange.Capability.SetBroadcast(true);
                return;
            }
            // Sharing with the slot list is the default, and it is a *bounded probe*, not an open channel. The
            // bytes ride GTFO-API's own free-sized event, which is the transport StatDisplay and AccuracyTracker
            // share on - and a machine that does not run this build is not silent about receiving one: GTFO-API
            // looks the event name up in its own registry, finds nothing, and writes
            // `[Error : GTFO-API] [NetworkAPI]: <id> invoked an event <name> which isn't registered` into that
            // machine's BepInEx log once per packet. A recorded run beside such a machine produced 10225 of those
            // for this event. So the default buys an unproven peer `SquadCapability.ProbeBudget` greetings for the
            // whole expedition - never a row - and stops as soon as that is spent. Off restores the previous rule,
            // for a lobby the operator wants to keep to named machines only.
            _shareEntry = config.Bind("Squad Sync", "ShareWithEveryPlayer", true,
                "默认对本队每一名未证明身份的玩家做一次有上限的探测：每局最多 3 个问候包，之后在对方主动开口、换局或换座位之前一个包都不再发。"
                + " 数据包走 GTFO-API 自己的网络事件；实测表明没装本模组的机器并不会静默丢弃它，GTFO-API 每收到一个未注册事件就在对方机器的日志里打一行 Error"
                + "（一次实测中同一事件累积 10225 行），所以探测必须有上限，且行数据只发给已证明或 AllowlistedPeers 点名的玩家。"
                + " 设为 false 则完全不探测：只分享给 AllowlistedPeers 中点名的玩家，或主动向本机发过本模组协议数据包的玩家。");
            ApplyShareMode(true);
            _allowlistEntry = config.Bind("Squad Sync", "AllowlistedPeers", string.Empty,
                "已知运行 CombatPanel 的玩家的 SteamID64，逗号分隔。这里点名的玩家始终会被直接发送行数据，无论 ShareWithEveryPlayer 是什么："
                + " 未点名的玩家只有在 ShareWithEveryPlayer 为 true 时才会收到那几个有上限的问候包（每局最多 3 个），"
                + " 或者它自己主动向本机发过本模组协议数据包（一次问候也算一个）。"
                + " 数字必须是游戏大厅自己与该玩家关联的那个；不是纯十进制数的值会被忽略，而不是被乱猜。");
            ApplyAllowlist(true);
        }
        catch (Exception error)
        {
            Plugin.Logger.LogWarning("squad sync discovery: the share configuration could not be read, so this machine"
                + " keeps the previous values and the panel continues: " + error.GetType().Name + ": " + error.Message);
        }
    }

    // Re-read on every tick, but only re-applied when the text actually changed: the file can be edited
    // while the game runs, and a lookup added there has to take effect without a restart.
    private static void ApplyAllowlist(bool force)
    {
        if (_allowlistEntry == null)
        {
            if (!_binding) { _binding = true; try { BindDiscoveryConfig(); } finally { _binding = false; } }
            if (_allowlistEntry == null) return;
        }
        string text = _allowlistEntry.Value ?? string.Empty;
        if (!force && text == _allowlistText) return;
        _allowlistText = text;
        int accepted = SquadCapability.ParseAllowlist(text, Allowlist);
        Exchange.SetAllowlist(Allowlist);
        Plugin.Logger.LogInfo("[DIAG] squad sync discovery: " + accepted + " peer lookup(s) named in this machine's"
            + " configuration. A named peer is always sent this machine's rows. Every other peer is sent nothing until it"
            + " has itself sent this machine a packet of this build's protocol - except that ShareWithEveryPlayer buys an"
            + " unproven peer a bounded probe of " + SquadCapability.ProbeBudget + " greeting(s) per expedition, never a row."
            + " Nothing here proves who is online.");
    }

    // The share switch, re-read every tick for the same reason the allowlist is: the file can be edited
    // while the game runs, and a lobby the operator wants to keep to named machines has to be reachable
    // without a restart.
    private static void ApplyShareMode(bool force)
    {
        if (_shareEntry == null)
        {
            // The configuration was not reachable when this plugin armed - the file may not have existed yet, or
            // the plugin instance was still being built. Binding it here is what makes the switch and the list
            // usable for the rest of the session instead of leaving them permanently unavailable.
            if (!_binding) { _binding = true; try { BindDiscoveryConfig(); } finally { _binding = false; } }
            if (_shareEntry == null) return;
        }
        bool share = _shareEntry.Value;
        if (!force && share == _share && _shareApplied) return;
        _share = share;
        _shareApplied = true;
        Exchange.Capability.SetBroadcast(share);
        // The one place the switch's meaning is written down, and it is the honest one: on is a bounded probe,
        // not a broadcast. A peer that runs no mod is not silent - GTFO-API writes one `[Error]` line into that
        // peer's own log for every packet of this event it is handed (10225 of them in one recorded run) - so the
        // probe is capped at `SquadCapability.ProbeBudget` greetings per expedition and carries no row at all.
        Plugin.Logger.LogInfo(share
            ? "[DIAG] squad sync discovery: sharing with every player in this machine's slot list through a bounded probe of "
                + SquadCapability.ProbeBudget + " greeting(s) per expedition. An unproven peer receives no row, and after those"
                + " greetings it receives nothing at all until it answers, a new expedition starts or its seat changes hands."
                + " Named and proven players are always sent the rows. The probe is bounded because a machine that runs no mod"
                + " is not silent about these packets: GTFO-API writes one error line into its log for each one."
            : "[DIAG] squad sync discovery: sharing is restricted to players named in AllowlistedPeers, and to those that have"
                + " themselves sent this machine a packet of this build's protocol. Nothing at all - not a greeting and not a"
                + " row - is sent to an unproven peer, so no machine is handed a packet it has no handler for.");
    }

    // Whether this machine probes the slot list it shares with. Read by the arm diagnostic.
    internal static bool ShareMode => _shareApplied && _share;

    // The transport's gate. Read from the main thread only, where every send of this mod is decided.
    //
    // It is `SquadCapability.MayPutOnWire` rather than the evidence question, because the greeting that spends a
    // peer's bounded probe is decided a moment before it is put on the wire: asking only "is there evidence" made
    // the transport refuse that very packet (the budget was already reserved out, so the evidence answered
    // "nothing"), and an unproven peer was handed one packet fewer than `ProbeBudget` while the exchange counted it
    // as sent. The packet's kind travels with the question, so the gate hands over the reserved greeting and still
    // refuses a row or a pack-kind block for a peer that has only been probed. The answer is that evidence, because
    // the transport then has to spend a probe credit on exactly one physical packet - `ProbeBudget` is what the other
    // machine's log pays for, and it pays per packet, not per logical send.
    private static SquadEvidence MayBeSpokenTo(ulong lookup, SquadPacketKind kind)
    {
        try { return Exchange.Capability.MayPutOnWire(lookup, kind); }
        catch (Exception) { return SquadEvidence.Nothing; }
    }
    // A new expedition starts from zero everywhere, so the figures held for other players describe the
    // previous run and must go, and the run counter moves so that a straggler from the old run is refused.
    internal static void ResetExpedition()
    {
        FlushPacketSummary("expedition reset");
        Heard.Clear(); SentTo.Clear(); Confirmed.Clear(); Mismatched.Clear(); ReportedSync.Clear();
        // The level clock and its two latches describe the expedition that just ended, so they go with the
        // evidence: the next level starts its own clock whether or not a lobby and a generation ran between.
        LevelClock.Forget();
        // A new expedition has a new session id, so the cached one from the previous run must not be reused.
        _sessionGuid = null;
        _sessionGuidRead = false;
        _sessionGuidNextTry = 0f;
        SquadNet.ResetRoutes();
        Exchange.Configure(OwnLookup(), PrimarySlot, SpecialSlot, ClassSlot, MeleeSlot);
        Exchange.ResetForExpedition();
    }

    internal static void Tick(eGameStateName state, float now)
    {
        // Draining first, and unconditionally: the receive prefix runs on the replication layer's own thread
        // and only parks a decoded packet, so the main thread is where every handler that reads game state
        // must run - and a packet must be taken out of the queue even before the exchange is armed.
        SquadNet.Drain();
        // The API transport is bound as soon as its assembly is loaded, which may be after this plugin's own
        // load. `TryBindApi` throttles itself, so a machine that never loads it pays one lookup a second.
        if (!SquadNet.ApiBound) SquadNet.TryBindApi();
        if (!_armed) return;
        try
        {
            bool master = SNet.IsMaster;
            if (master != _wasMaster)
            {
                _wasMaster = master;
                Plugin.Logger.LogInfo(master
                    ? "[DIAG] squad sync: this machine is the host now, so every row is measured here and a received row is only ever merged into a projection."
                    : "[DIAG] squad sync: authority moved to another player; the rows this machine did not measure itself are cleared and the new host is greeted afresh until it speaks.");
            }
            // The phase this tick belongs to, and the level clock with it. The clock restarts on the tick a level
            // begins and stops on the tick it ends, so the two lines it guards describe this level and never the
            // one before it. That is exactly what a lobby and a generation between two levels used to leave
            // behind: the old build only ever restarted the clock on the `InLevel` branch and only ever cleared
            // it on a branch that branch had already returned past, so the first frame of a new level reported
            // the previous level's age - "1416s in the level" - and the two latches behaved the other way round,
            // printing once per session instead of once per level.
            LevelPhase phase = PhaseOf(state);
            if (LevelClock.Enter(phase, now))
            {
                // The level clock restarted, so the evidence it is decided on restarts with it. `Heard` is "who
                // has been heard from inside this level", and a peer heard in the lobby before it is not a peer
                // heard in it. Only this per-level figure is dropped here: `SentTo` and `Confirmed` are the
                // session's evidence that a direction works at all, and the lobby's own reset above owns them.
                Heard.Clear();
            }
            if (state != _lastState)
            {
                _lastState = state;
                if (state == eGameStateName.Lobby || state == eGameStateName.NoLobby)
                {
                    // The lobby that just ended owns the packet lines printed inside it, so its counts are said here,
                    // before the peers and their states are dropped with the rest of that lobby's evidence.
                    FlushPacketSummary("new lobby");
                    Heard.Clear(); SentTo.Clear(); Confirmed.Clear();
                    // Which transport each peer answered on described the lobby that just ended, so every peer is
                    // back to "unknown" and the next packet goes out both ways until it answers again.
                    SquadNet.ResetRoutes();
                    // A peer that went incompatible inside the old lobby proves itself again in the new one, so the
                    // once-per-peer latch has to go with the evidence: otherwise a rejoin is never re-marked and the
                    // exchange keeps greeting a machine that cannot read a packet of this build.
                    Mismatched.Clear();
                    Exchange.ResetPeers();
                }
            }
            // A lobby, a generation and every other state that is neither a level nor a result page own no exchange
            // work. The clock has already been told what this tick was, above - which is the whole of the fix.
            if (phase == LevelPhase.Outside) return;
            ulong local = OwnLookup();
            if (local == 0UL) return;
            Exchange.Configure(local, PrimarySlot, SpecialSlot, ClassSlot, MeleeSlot);
            Exchange.SetRoster(Roster(local), master);
            // The expedition this tick belongs to is recorded before any received packet is handled, so a row
            // sent for another run is not taken for this one. Only a level has a session to observe; the id is
            // cached by `SessionGuid` and a failed read leaves the previous value (none) in place.
            if (state == eGameStateName.InLevel)
            {
                string sessionGuid = SessionGuid(now);
                if (sessionGuid != null)
                {
                    try { Exchange.ObserveExpedition(sessionGuid); }
                    catch (Exception error) { Plugin.Logger.LogWarning("squad sync expedition observe failed once and was skipped: " + error.Message); }
                }
            }
            // The roster this tick now trusts is the one the deferred hellos are judged against. A hello can reach
            // this machine in the same frame the player who sent it was slotted, and it was refused a moment ago by
            // the roster of the previous frame ("the sender is not in this squad's roster"); it is re-judged here,
            // before anything is sent, so the peer is answered on this tick instead of on its next two-second
            // cadence. `SquadExchange.OnHello` is the same policy as the arriving path: a sender that is still not
            // in this squad is refused again, and a hello older than the retry window is dropped.
            RetryDeferredHellos();
            // A lookup or a switch changed in the file while the game runs takes effect here, without a restart.
            ApplyShareMode(false);
            ApplyAllowlist(false);

            // One line each way, once per level. Together they say whether the exchange is running at all and
            // in which direction it is still blind, which is the pair of facts every "nothing is shared"
            // report has to be answered with and neither of which can be read off a screenshot. Both latches
            // now live in the level clock, so they are spent again on every level instead of once per session,
            // and the inbound one is measured from *this* level's first frame rather than from a clock a lobby
            // and a generation may have carried over from the level before it.

            int rows = 0;
            ulong firstRowPeer = 0UL;
            foreach (SquadSend send in Exchange.Tick(now, CombatTracker.Store.Snapshot()))
            {
                if (!TryPlayer(send.Target, out SNet_Player target) || target == null) continue;
                SentTo.Add(send.Target);
                if (send.Kind == SquadSendKind.Hello) { SquadNet.SendHello(target, local, send.Generation); continue; }
                if (send.Kind == SquadSendKind.SupplyKinds) { SquadNet.SendSupplyKinds(target, send.Kinds, send.Generation); continue; }
                if (send.Kind == SquadSendKind.MedicalReceipt) { SquadNet.SendMedicalReceipt(target, send.Receipt, send.Generation); continue; }
                if (send.Kind == SquadSendKind.ScanRoundEstimate) { SquadNet.SendScanRoundEstimate(target, send.Estimate, send.Generation); continue; }
                if (send.Kind == SquadSendKind.PenetrationReport) { SquadNet.SendPenetrationReport(target, send.Penetration, send.Generation); continue; }
                if (send.Kind == SquadSendKind.SupplyEvidence) { SquadNet.SendSupplyEvidence(target, send.Evidence, send.Generation); continue; }
                SquadNet.SendSnapshot(target, send.Snapshot, send.Generation);
                rows++;
                if (firstRowPeer == 0UL) firstRowPeer = send.Target;
            }
            if (rows > 0 && LevelClock.OutboundOwed)
            {
                LevelClock.OutboundWritten();
                Plugin.Logger.LogInfo($"[DIAG] squad sync outbound: {rows} row(s) put on the wire; firstTarget={firstRowPeer}; {Exchange.EverAnsweredPeers} of {Exchange.HumanPeers} human peer(s) have proved they run this build, {Exchange.WithheldPeers} are being sent nothing at all, sharing={(ShareMode ? "a bounded probe of " + SquadCapability.ProbeBudget + " greeting(s) per expedition for every unproven player, plus full rows to named and proven players" : "named and proven players only")}, receivedButUnusable={SquadNet.UnusablePackets}. This send receipt alone does not prove remote acceptance.");
            }
            if (LevelClock.NoInboundOwed(now, Exchange.HumanPeers, Heard.Count))
            {
                Plugin.Logger.LogWarning($"[DIAG] squad sync inbound: {LevelClock.Seconds(now):0}s since this level began, with {Exchange.HumanPeers} human peer(s) in the roster and not one packet from any of them handled in this level, so no other player's row can appear on this screen. Outbound sharing is {(ShareMode ? "on for the whole slot list, but bounded: an unproven peer gets at most " + SquadCapability.ProbeBudget + " greeting(s) per expedition and no row" : "restricted to named and proven players")} and {Exchange.WithheldPeers} peer(s) are being sent nothing; receivedButUnusable={SquadNet.UnusablePackets} counts packets of this build's protocol that reached this machine and could not be decoded - it counts nothing else, so a zero there says no packet was undecodable, never that none arrived, and this line is decided by the per-level count above. If this machine is probing and still hears nothing, the two builds are not reaching each other's transport - read the armed line above for which transport this machine uses - or a peer answered with another protocol version and was then left alone on purpose, or the peer's probe budget is spent and it is silent until it answers or a new expedition starts. A peer that runs no mod answers each of those few packets with one GTFO-API error line in its own log, which is why the probe is bounded rather than open.");
            }
        }
        catch (Exception error)
        {
            Plugin.Logger.LogWarning("squad sync tick failed once and was skipped: " + error.Message);
        }
    }

    // The game's session id for the expedition in progress, or null while it has not been read yet. The
    // IL2CPP static is read at most once per expedition, and an empty read or an exception is retried no
    // more than once a second. Failure is silent and never throws out to the tick.
    private static string SessionGuid(float now)
    {
        if (!_sessionGuidRead && now >= _sessionGuidNextTry)
        {
            _sessionGuidNextTry = now + SessionGuidRetrySeconds;
            try
            {
                string guid = RundownManager.SessionGUID;
                if (!string.IsNullOrEmpty(guid))
                {
                    _sessionGuid = guid;
                    _sessionGuidRead = true;
                }
            }
            catch (Exception) { }
        }
        return _sessionGuid;
    }

    // The squad as the game's own slot list describes it, which is the only authority this mod trusts.
    private static List<SquadPeer> Roster(ulong local)
    {
        var peers = new List<SquadPeer>();
        try
        {
            SNet_PlayerSlotManager slots = SNet.Slots;
            if (slots == null || slots.SlottedPlayers == null) return peers;
            foreach (SNet_Player player in slots.SlottedPlayers)
            {
                if (player == null) continue;
                peers.Add(new SquadPeer(player.Lookup, player.PlayerSlotIndex(), player.Lookup == local, player.IsBot, player.IsMaster));
            }
        }
        catch (Exception error)
        {
            Plugin.Logger?.LogWarning("the squad roster could not be read this frame: " + error.Message);
        }
        return peers;
    }

    // ---------------------------------------------------------------- the packets that come back

    private static void OnHello(ulong sender, uint generation, ulong owner)
    {
        try
        {
            if (owner != sender)
            {
                Plugin.Logger.LogWarning($"[DIAG] squad sync hello: refused; peer={sender}; claimedOwner={owner}; reason=hello identity does not match transport sender;");
                return;
            }
            AnswerHello(sender, generation, true);
        }
        catch (Exception error)
        {
            Plugin.Logger.LogWarning("squad sync hello could not be answered: " + error.Message);
        }
    }

    // One hello, judged against the exchange's own roster and answered when its policy says so. It is the same
    // call for the packet as it arrives and for the one that is re-judged after the roster was refreshed; the
    // only difference is `deferrable`, which is false on the retry so a second refusal ends the matter instead of
    // parking the packet again.
    private static void AnswerHello(ulong sender, uint generation, bool deferrable)
    {
        SquadDecision decision = Exchange.OnHello(sender, generation, Now, out bool answer, deferrable);
        if (decision.Accepted) Note(sender);
        if (!answer) return;
        if (!TryPlayer(sender, out SNet_Player peer) || peer == null) return;
        SquadNet.SendHello(peer, OwnLookup(), Exchange.Generation);
        SentTo.Add(sender);
    }

    // The hellos that arrived a frame before the roster held their sender, re-judged against the roster this tick
    // refreshed. Bounded by the exchange's own list and by its retry window, so this can never become a second
    // packet path: every one of them goes through the same `OnHello` the arriving packet uses.
    private static void RetryDeferredHellos()
    {
        try
        {
            for (int attempt = 0; attempt < SquadExchange.MaxDeferredHellos; attempt++)
            {
                if (!Exchange.TryTakeDeferredHello(Now, out ulong sender, out uint generation)) return;
                AnswerHello(sender, generation, false);
            }
        }
        catch (Exception error)
        {
            Plugin.Logger?.LogWarning("a hello waiting for the roster could not be re-judged: " + error.Message);
        }
    }

    private static void OnSnapshot(ulong sender, uint generation, SyncSnapshot snapshot)
    {
        try
        {
            SquadDecision decision = Exchange.OnSnapshot(sender, generation, snapshot, Now);
            if (decision.Accepted) Note(sender);
            // One line per peer, per owner and per state, not one per packet (`SyncLogPolicy`). N3: the row's *owner* is
            // the line's own object key, never part of the state - the state is normalised (digits collapse, because a
            // reason quotes generations and packet counts), so an identity kept there would fold four players behind one
            // peer into one line. With the owner as the object, the first row of a second player keeps its own line.
            PacketLine("row", sender, snapshot.Owner, decision, text =>
                text.Append("owner=").Append(snapshot.Owner).Append("; peerGeneration=").Append(generation)
                    .Append("; localGeneration=").Append(Exchange.Generation).Append(';'));
        }
        catch (Exception error) { FailLine("row", "snapshot", error); }
    }


    // 1.19.34: the pack kinds a peer sent for its own row. Nothing is measured here and nothing is credited: the block is
    // handed to the exchange, which stores it against that player and applies it only where it describes the pair the row
    // already carries.
    private static void OnSupplyKinds(ulong sender, uint generation, SyncProtocol.SupplyKinds kinds)
    {
        try
        {
            SquadDecision decision = Exchange.OnSupplyKinds(sender, generation, kinds, Now);
            if (decision.Accepted) Note(sender);
            // The pack's own split is not a per-packet event: one line per peer, per owner and per state, the counts in
            // it, and a counted-then-summarised repeat (`SyncLogPolicy`). N3: the pack's owner is the object key, not
            // part of the normalised state, so the first split of a second player behind the same peer keeps its own
            // line. Totals, counters and the reason are unchanged.
            PacketLine("supply kinds", sender, kinds.Owner, decision, text =>
                text.Append("owner=").Append(kinds.Owner).Append("; total=").Append(kinds.Total).Append("; ammo=").Append(kinds.Ammo)
                    .Append("; tool=").Append(kinds.Tool).Append("; medical=").Append(kinds.Medical).Append("; reason=").Append(decision.Reason)
                    .Append("; peerGeneration=").Append(generation).Append("; localGeneration=").Append(Exchange.Generation).Append(';'));
        }
        catch (Exception error) { FailLine("supply kinds", "supply kinds", error); }
    }

    // 1.19.77: the medical packs a peer applied to this machine's own seat. Nothing is written here: the receipt is
    // cached against the peer, and `Project` is the only reader - it adds the count to the row this machine draws for
    // itself, and to no other row. The line is one per peer and per state (`SyncLogPolicy`), never one per packet.
    //
    // `receiptRun` is the run the receipt names, which for this kind is *this machine's* own counter echoed back by the
    // sender (`SquadExchange.OnMedicalReceipt`), not the sender's - the two machines count their own expeditions, and the
    // line says so rather than printing a `peerGeneration` that would be read as the sender's.
    private static void OnMedicalReceipt(ulong sender, uint generation, MedicalReceipt receipt)
    {
        try
        {
            SquadDecision decision = Exchange.OnMedicalReceipt(sender, generation, receipt, Now);
            if (decision.Accepted) Note(sender);
            PacketLine("medical receipt", sender, receipt.Recipient, decision, text =>
                text.Append("giver=").Append(receipt.Giver).Append("; recipient=").Append(receipt.Recipient).Append("; packs=").Append(receipt.Count)
                    .Append("; receivedHere=").Append(Exchange.ReceivedReceipts).Append("; reason=").Append(decision.Reason)
                    .Append("; receiptRun=").Append(generation).Append("; localGeneration=").Append(Exchange.Generation).Append(';'));
        }
        catch (Exception error) { FailLine("medical receipt", "medical receipt", error); }
    }

    // 1.19.77: one native pack application this machine bracketed, handed the receivers it proved. `SupplyTracker`
    // calls this from `EndApply`; the rule itself (`MedicalReceiptLedger.NoteApplied`) takes plain numbers, so the
    // shipped decision and the tested decision are the same code.
    internal static int NoteMedicalPackApplied(in PackApplyResult result, Func<ulong, MedicalReceiptTarget> target)
    {
        try { return Exchange.NoteApplied(result, target); }
        catch (Exception error) { Plugin.Logger?.LogWarning("squad sync medical receipt capture was skipped once: " + error.Message); return 0; }
    }

    // 1.19.78: the rounds a host grouped for one player's confirmed Bio Tracker marks. Nothing is written here either:
    // the grouping is cached against the player it describes, and the settlement board is the only reader - it stands in
    // the activation-count slot only where no measured count exists, and it is printed as the estimate it is.
    //
    // `generation` is *this machine's* own run counter, echoed back by the host that grouped the marks; the exchange
    // refuses a grouping that names any other run, and the line prints both numbers so a refusal says which run it
    // claimed. The message carries no counter of the sender's to adopt, so it can neither establish nor repair one.
    private static void OnScanRoundEstimate(ulong sender, uint generation, ScanRoundEstimate estimate)
    {
        try
        {
            SquadDecision decision = Exchange.OnScanRoundEstimate(sender, generation, estimate, Now);
            if (decision.Accepted) Note(sender);
            PacketLine("scan estimate", sender, estimate.Owner, decision, text =>
                text.Append("owner=").Append(estimate.Owner).Append("; rounds=").Append(estimate.Rounds)
                    .Append("; held=").Append(Exchange.ScanEstimateInbox.Count).Append("; run=").Append(generation).Append("; reason=").Append(decision.Reason).Append(';'));
        }
        catch (Exception error) { FailLine("scan estimate", "scan estimate", error); }
    }

    // 1.19.80 (task E): one player's own penetration pair, stated by that player's machine and by no other. `generation` is
    // *this* machine's own run counter echoed back by the sender; the body carries the sender's own run (`SenderRun`), which
    // the exchange compares with the counter it already holds for that peer and never adopts. Nothing here creates a row and
    // nothing here moves a counter: a refused pair leaves every row exactly as it was.
    private static void OnPenetrationReport(ulong sender, uint generation, PenetrationReport report)
    {
        try
        {
            SquadDecision decision = Exchange.OnPenetrationReport(sender, generation, report);
            if (decision.Accepted) Note(sender);
            PacketLine("penetration", sender, report.Owner, decision, text =>
                text.Append("owner=").Append(report.Owner).Append("; hits=").Append(report.Hits).Append("; pellets=").Append(report.Pellets)
                    .Append("; slots=").Append(report.SlotCount).Append("; observed=").Append(report.Observed)
                    .Append("; held=").Append(Exchange.PenetrationInbox.Count).Append("; senderRun=").Append(report.SenderRun)
                    .Append("; run=").Append(generation).Append("; reason=").Append(decision.Reason).Append(';'));
        }
        catch (Exception error) { FailLine("penetration", "penetration", error); }
    }

    // 1.19.100: one supply evidence block a peer stated about a seat - its own row (Flags=0), the current host's
    // summary about that seat (Flags=1), or a giver's cumulative medical contribution (Flags=2). Nothing is decided
    // or written here: the exchange verifies the real transport sender against the roster, the current role and
    // both run counters before it files the block in its supply ledger, and nothing here answers a handshake or
    // credits a pack count. The accounting is a pair of totals flushed with the packet summary, never one line per
    // packet, and no player name or lookup is in it.
    private static void OnSupplyEvidence(ulong sender, uint generation, SupplyEvidence evidence)
    {
        try
        {
            SquadDecision decision = Exchange.OnSupplyEvidence(sender, generation, evidence, Now);
            if (decision.Accepted) { Note(sender); _supplyAccepted++; }
            else _supplyRefused++;
        }
        catch (Exception error) { FailLine("supply evidence", "supply evidence", error); }
    }

    // What this machine was told the squad's current host grouped for one player, or 0 when it was told nothing. The
    // settlement board asks this only for a row that carries no measured count of its own, on a machine that is not the
    // host - the host groups its own figures locally (`ScanRoundEstimates`). The box is asked for one authority only, so a
    // grouping the roster's previous host formed answers 0 rather than standing in for this one.
    internal static long ReceivedScanRounds(ImpactCounters counters, ulong owner)
    {
        try { return Exchange.ReceivedScanRounds(counters, owner); }
        catch (Exception) { return 0L; }
    }

    private static void OnProtocolMismatch(ulong senderLookup, uint version)
    {
        // One line per peer, not one per session: a session-wide latch named whichever peer answered first and
        // said nothing about the rest, which is why a session whose every peer was on an older build produced
        // one mismatch line next to a diagnostic saying no peer had been heard at all.
        if (!Mismatched.Add(senderLookup)) return;
        // A peer that speaks another protocol is not a mod machine this build can talk to: every packet
        // already put on the wire for it was unreadable, so the exchange stops sending and says so.
        Exchange.OnPeerIncompatible(senderLookup);
        Plugin.Logger.LogWarning($"[DIAG] squad sync peer {senderLookup} speaks protocol {version} and this build speaks {SyncProtocol.Version}: the two stay silent rather than decoding each other's fields; one of them has to be updated. This line is written once per peer.");
    }

    // Which direction is known to work. One line for the first packet heard from a peer - that direction is
    // usable - and one more when a peer speaks again after this machine sent it something, which is the only
    // evidence there is that this machine can be heard at all.
    private static void Note(ulong peer)
    {
        Heard.TryGetValue(peer, out int count);
        Heard[peer] = count + 1;
        if (count == 0)
            Plugin.Logger.LogInfo($"[DIAG] squad sync direction: peer={peer} can be heard here; this is the first packet of its that arrived, so the peer-to-this-machine direction works.");
        if (count > 0 && SentTo.Contains(peer) && Confirmed.Add(peer))
        {
            if (!_loggedOutbound)
            {
                _loggedOutbound = true;
                Plugin.Logger.LogInfo($"[DIAG] squad sync direction: peer={peer} heard this machine; it sent packet {count + 1} after this machine sent it one, so the outbound direction works too.");
            }
        }
    }

    // ---------------------------------------------------------------- display rows

    // Every row the display may draw: this machine's own measurements, each projected through the cached
    // remote rows. The capture store is read, never written.
    //
    // 1.19.60: the authority half of that projection is asked here, where it can actually be read. `SNet.IsMaster`
    // throwing for a frame - the same frame in which a roster read fails, i.e. the network is closed - must not quietly
    // turn a host into a client for that frame and take its whole squad off its own screen, so the exchange's own record
    // of the last role it was told is the fallback. Nothing else about this method changed: one `return`, no catch, and
    // no branch that answers with the raw capture store.
    internal static List<CombatPlayer> DisplayRows()
        => Finish(Exchange.Project(CombatTracker.Store.Snapshot(), OwnLookup(), LocalIsAuthority()));

    // The in-level refresh's own rows. The frame is explicit and static because the board is the one caller that
    // rebuilds this list on every poll and drops it before the next one; the rows it gets back are valid only until
    // this method runs again. Nothing that outlives a poll may call it - a retained settlement, an outbound packet
    // or a nested read keeps calling `DisplayRows()`, which still returns its own detached copy per row.
    private static readonly SquadExchange.ProjectionFrame HudFrame = new SquadExchange.ProjectionFrame();

    internal static List<CombatPlayer> DisplayRowsForHud()
    {
        HudFrame.Begin();
        return Finish(Exchange.Project(CombatTracker.Store.Snapshot(), OwnLookup(), LocalIsAuthority(), HudFrame));
    }

    // One post-projection pass for both entry points, so a reused row and a detached row can never disagree about
    // the lower bound or about the estimate marker.
    private static List<CombatPlayer> Finish(List<CombatPlayer> rows)
    {
        foreach (CombatPlayer row in rows) row?.ReconcileDamageLowerBound();
        // A share is only a measurement when the denominator is the squad's. Three denominators are not: a
        // host total that says it covers only the rows that host could measure, the sum of the rows this
        // machine happened to reach, and this machine's own store when it is the host and a slotted player has
        // no damage figure in it yet. Each of those makes every share on the screen an estimate, which the
        // panel prints with its own marker, so a partial denominator is never read as the whole squad.
        bool estimated = SharesAreEstimated(rows);
        for (int index = 0; index < rows.Count; index++)
            if (rows[index] != null && rows[index].Total != null) rows[index].Total.SquadDamageEstimated = estimated;
        CombatTracker.HostKills.ApplyView(rows);
        return rows;
    }

    private static bool SharesAreEstimated(List<CombatPlayer> rows)
    {
        foreach (CombatPlayer row in rows)
            if (row.Total.EnemyDamageEstimated) return true;
        if (SNet.IsMaster) return !CoversRoster(rows);
        if (Exchange.SquadFromHost.HasValue) return Exchange.SquadFromHostPartial;
        return Exchange.AnyPeerAnswered;
    }

    // Whether every slotted player this machine knows of has a row here at all. Row presence, for the same
    // reason the host's own total is marked on presence: a seat with no row is exactly the one the sum cannot
    // include, while a seat whose row exists but has no figure yet contributed nothing so far. A roster entry
    // with no lookup cannot be described at all, so it is not a gap.
    private static bool CoversRoster(List<CombatPlayer> rows)
    {
        bool any = false;
        foreach (SquadPeer peer in Exchange.Roster)
        {
            if (peer.Lookup == 0UL) continue;
            any = true;
            if (FindRow(rows, peer.Lookup) == null) return false;
        }
        return any;
    }

    private static CombatPlayer FindRow(List<CombatPlayer> rows, ulong lookup)
    {
        for (int index = 0; rows != null && index < rows.Count; index++)
        {
            CombatPlayer row = rows[index];
            if (row != null && row.Lookup == lookup) return row;
        }
        return null;
    }

    // The raw row this machine would put on the wire about itself: the original capture, never the display
    // projection, so what a client reports back is its own measurement and nothing a host merely told it.
    internal static bool TryOwnMeasurement(out CombatPlayer own) => CombatTracker.Store.TryGet(OwnLookup(), out own) && own != null;

    // ---------------------------------------------------------------- helpers

    // The game's own state name, mapped onto the three phases the level diagnostic knows about. A result page
    // is its own phase rather than part of "outside": the exchange keeps ticking there, so a row can still go
    // out on it, and the figures it quotes are the level that produced it.
    private static LevelPhase PhaseOf(eGameStateName state)
    {
        if (state == eGameStateName.InLevel) return LevelPhase.InLevel;
        if (state == eGameStateName.ExpeditionSuccess || state == eGameStateName.ExpeditionFail) return LevelPhase.Result;
        return LevelPhase.Outside;
    }

    // Answers whether the line really reached the log: `false` when this session's own exact-text set already holds it
    // or its 256-line cap is spent. N2: the per-packet policy counts a line only after this answer is `true`.
    private static bool Line(string text)
    {
        if (ReportedSync.Count >= 256 || !ReportedSync.Add(text)) return false;
        try { Plugin.Logger.LogInfo(text); }
        catch (Exception error) { if (!_loggedSendError) { _loggedSendError = true; Plugin.Logger?.LogWarning("a squad diagnostic line could not be written: " + error.Message); } }
        return true;
    }

    // One per-packet diagnostic, decided by `SyncLogPolicy` and counted only when it was really written (N2).
    //
    // `owner` is the identity the line is about (the row's owner, the pack's owner) and stays the object key, never part
    // of the state (`N3`): the policy normalises the state - digits collapse, because a reason quotes generations and packet
    // counts - and folding an identity into that would merge every player behind one peer into a single line.
    //
    // The line is assembled *after* the policy has said it will be written. A packet is judged once or twice a second per
    // peer for a whole expedition and the policy answers "no" to nearly all of them (one recorded run counted 316 `row`
    // and 315 `supply kinds` lines it held back), so formatting the fields first and dropping the text would be work done
    // only to be thrown away. `fields` writes the tail of the line on the line's own builder; the text it produces is
    // exactly the text this release has always written.
    private static void PacketLine(string kind, ulong peer, ulong owner, SquadDecision decision, Action<StringBuilder> fields)
    {
        SyncLogPolicy.Ticket ticket = Packets.Reserve(kind, peer, ObjectKey(owner), decision.Accepted + ";" + decision.Reason, !decision.Accepted);
        if (!ticket.Valid) return;
        var text = new StringBuilder(192);
        text.Append("[DIAG] squad sync ").Append(kind).Append(": accepted=").Append(decision.Accepted).Append("; peer=").Append(peer).Append("; ");
        fields(text);
        if (Line(text.ToString())) Packets.Commit(ticket);
        else Packets.Cancel(ticket);
    }

    // N4: an exception that repeats once per packet used to print itself per packet. First occurrence always prints,
    // then every doubling of the count, and the total is in the packet summary as well. One rule for the four packet
    // kinds, so the wording and the bucketing cannot drift apart between them.
    private static void FailLine(string kind, string what, Exception error)
    {
        if (!Packets.Error(kind, error.Message, out int occurrences)) return;
        Plugin.Logger.LogWarning("squad sync " + what + " could not be applied (" + occurrences + " time(s) so far): " + Short(error.Message));
    }

    // The stable, un-normalised identity a line is about. Decimal and invariant, because this is a key rather than a
    // number a reader compares: two owners that differ at all are two objects, whatever the surrounding culture is.
    private static string ObjectKey(ulong owner) => "owner:" + owner.ToString(CultureInfo.InvariantCulture);

    // An exception message in the few words a log line can afford, with its variable parts collapsed: two failures of the
    // same kind read the same even when the text they carry has changed (`N4`).
    private static string Short(string message)
        => SyncLogPolicy.Normalize(message ?? string.Empty);

    // What the per-packet throttle held back, as one line, and the state that produced it dropped with the run it
    // belonged to. The totals stay recomputable from the log alone: every suppressed line is one counted packet, and
    // this line is where the count is spent rather than a packet that never arrived.
    private static void FlushPacketSummary(string where)
    {
        string summary = Packets.Summary();
        Packets.Reset();
        if (!string.IsNullOrEmpty(summary))
        {
            try { Plugin.Logger.LogInfo("[DIAG] squad sync packet log summary (" + where + "): " + summary + "; each suppressed line is one packet of this build's protocol, so packet counts are unchanged."); }
            catch (Exception error) { if (!_loggedSendError) { _loggedSendError = true; Plugin.Logger?.LogWarning("a squad diagnostic line could not be written: " + error.Message); } }
        }
        FlushSupplySummary(where);
    }

    // 1.19.100: the kind-7 accepted/refused totals since the last reset, as one line. No player name or lookup is in
    // it: it says whether the extension is enabled and whether blocks are arriving, and nothing that would repeat
    // for a whole expedition.
    private static void FlushSupplySummary(string where)
    {
        if (_supplyAccepted == 0 && _supplyRefused == 0) return;
        try { Plugin.Logger.LogInfo("[DIAG] squad sync supply evidence summary (" + where + "): accepted=" + _supplyAccepted + "; refused=" + _supplyRefused + "; no per-packet lines are written for kind 7."); }
        catch (Exception error) { if (!_loggedSendError) { _loggedSendError = true; Plugin.Logger?.LogWarning("a squad diagnostic line could not be written: " + error.Message); } }
        _supplyAccepted = 0;
        _supplyRefused = 0;
    }

    private static ulong OwnLookup()
    {
        try
        {
            SNet_Player local = SNet.LocalPlayer;
            return local == null ? 0UL : local.Lookup;
        }
        catch { return 0UL; }
    }

    // 1.19.60: is this machine the host of this session, asked where the answer lives. The live fact is `SNet.IsMaster`;
    // a frame in which that read throws is a frame in which the roster read throws too, and answering "client" there
    // would take every seat this machine measured itself off its own screen - the host losing its squad because the
    // network went away, which is the one thing the row rule may never do. The fallback is therefore the exchange's own
    // record of the last role it was told, which is the same fact `SetRoster` was handed on the last tick that could
    // read it. A client never gains rows this way: its record says client, and only a row this run received is added.
    private static bool LocalIsAuthority()
    {
        try { return SNet.IsMaster; }
        catch { return Exchange.RoleIsMaster; }
    }

    private static bool TryPlayer(ulong lookup, out SNet_Player player)
    {
        try { return SNet.TryGetPlayer(lookup, out player) && player != null; }
        catch { player = null; return false; }
    }
}
