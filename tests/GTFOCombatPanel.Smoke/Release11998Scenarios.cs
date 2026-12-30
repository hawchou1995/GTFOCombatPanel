using System;
using System.Collections.Generic;
using System.IO;
using HawChow.GTFOCombatPanel;

// 1.19.98: one host-side death attribution shared with KillFeed through HawCore's Consumer.
internal static partial class Program
{
    private sealed class FakeHostKillConsumer
    {
        public bool HostKillCaptureActive { get; set; } = true;
        public readonly List<(IntPtr Enemy, ulong Attacker, byte Cause, sbyte Sleeping)> Hints = new();
        public Action<long, long, ushort, ulong, float, byte, bool, sbyte, bool> Callback;
        public int Subscriptions, Disposals;
        public bool ThrowOnSubscribe, ThrowOnHint;

        public IDisposable SubscribeHostKills(Action<long, long, ushort, ulong, float, byte, bool, sbyte, bool> callback)
        {
            if (ThrowOnSubscribe) throw new InvalidOperationException("subscribe failed");
            Subscriptions++;
            Callback = callback;
            return new FakeDisposable(() => Disposals++);
        }

        public void HintHostKill(IntPtr enemy, ulong attacker, byte cause, sbyte sleeping)
        {
            if (ThrowOnHint) throw new InvalidOperationException("hint failed");
            Hints.Add((enemy, attacker, cause, sleeping));
        }
    }

    private sealed class FakeDisposable : IDisposable
    {
        private readonly Action _dispose;
        public FakeDisposable(Action dispose) { _dispose = dispose; }
        public void Dispose() => _dispose();
    }

    private sealed class OldConsumer
    {
        public bool HostKillCaptureActive => true;
    }

    private sealed class ThrowingActiveConsumer
    {
        public bool HostKillCaptureActive => throw new InvalidOperationException("hot unloaded");
        public IDisposable SubscribeHostKills(Action<long, long, ushort, ulong, float, byte, bool, sbyte, bool> callback) => new FakeDisposable(() => { });
        public void HintHostKill(IntPtr enemy, ulong attacker, byte cause, sbyte sleeping) { }
    }

    private static void RunRelease11998Scenarios()
    {
        Console.WriteLine("---- 1.19.98: HawCore single host death attribution ----");
        Release11998Mapping();
        Release11998HostSingleEntry();
        Release11998SeqIdentityAndReuse();
        Release11998OrderingAndDedup();
        Release11998CheckpointAndReuse();
        Release11998V8KillAuthority();
        Release11998ClientViewAndV8Priority();
        Release11998ToggleHotUnloadAndFallback();
        Release11998SingleAwardEntry();
        Release11998VersionCarriers();
    }

    private static void Release11998Mapping()
    {
        Check(HostKillBridge.HostCause(DamageKind.Unknown) == 0 && HostKillBridge.HostCause(DamageKind.Bullet) == 1
            && HostKillBridge.HostCause(DamageKind.Melee) == 2 && HostKillBridge.HostCause(DamageKind.Explosion) == 3
            && HostKillBridge.HostCause(DamageKind.Fire) == 4 && HostKillBridge.HostCause(DamageKind.Push) == 5,
            "panel damage kinds map to HawCore cause 0-5");
        Check(HostKillBridge.PanelCause(0) == DamageKind.Unknown && HostKillBridge.PanelCause(1) == DamageKind.Bullet
            && HostKillBridge.PanelCause(2) == DamageKind.Melee && HostKillBridge.PanelCause(3) == DamageKind.Explosion
            && HostKillBridge.PanelCause(4) == DamageKind.Fire && HostKillBridge.PanelCause(5) == DamageKind.Push
            && HostKillBridge.PanelCause(6) == DamageKind.Bullet,
            "HawCore cause 0-6 maps back to the panel's existing cause paths");
        Check(HostKillBridge.HostSleeping(null) == -1 && HostKillBridge.HostSleeping(false) == 0
            && HostKillBridge.HostSleeping(true) == 1, "sleeping state maps to -1/0/1");
        Check(HostKillBridge.PanelSleeping(-1) == null && HostKillBridge.PanelSleeping(0) == false
            && HostKillBridge.PanelSleeping(1) == true, "HawCore sleeping -1/0/1 maps back to unknown/awake/asleep");
    }

    private static void Release11998HostSingleEntry()
    {
        var consumer = new FakeHostKillConsumer();
        var awards = new List<(ushort Id, ulong Killer, float Health, byte Cause, bool Scout, sbyte Sleep, bool Remote)>();
        var bridge = new HostKillBridge(() => true, _ => false, null,
            (s, seq, id, killer, health, cause, scout, sleep, remote)
                => awards.Add((id, killer, health, cause, scout, sleep, remote)));
        bridge.Attach(consumer);
        Check(bridge.Subscribed && bridge.UnifiedHostActive && consumer.Subscriptions == 1,
            "host with live sink subscribes and enables the unified event path");
        Check(bridge.Active, "capture active reflects the Consumer property");

        var enemy = new IntPtr(0x1234);
        bridge.Hint(enemy, 42UL, HostKillBridge.CauseSentry, HostKillBridge.SleepUnknown);
        Check(consumer.Hints.Count == 1 && consumer.Hints[0].Enemy == enemy && consumer.Hints[0].Attacker == 42UL
            && consumer.Hints[0].Cause == 6 && consumer.Hints[0].Sleeping == -1,
            "reliable sentry attribution is hinted with the exact pointer, lookup, cause and sleeping");
        bridge.Hint(IntPtr.Zero, 42UL, HostKillBridge.CauseBullet, 0);
        bridge.Hint(enemy, 0UL, HostKillBridge.CauseBullet, 0);
        Check(consumer.Hints.Count == 1, "zero enemy or zero attacker is never hinted");

        consumer.Callback(100L, 1L, 7, 42UL, 45f, HostKillBridge.CauseMelee, true, HostKillBridge.SleepAsleep, false);
        Check(awards.Count == 1 && awards[0].Id == 7 && awards[0].Killer == 42UL && awards[0].Health == 45f
            && awards[0].Cause == 2 && awards[0].Scout && awards[0].Sleep == 1 && !awards[0].Remote,
            "host's own verified death reaches the single AwardKill entry with all fields intact");
        consumer.Callback(100L, 2L, 8, 42UL, 250f, HostKillBridge.CauseExplosion, false, HostKillBridge.SleepAwake, true);
        Check(awards.Count == 1, "the host never double-counts a remote-labelled event");
        bridge.Dispose();
        Check(consumer.Disposals == 1 && !bridge.Subscribed && !bridge.UnifiedHostActive,
            "disposing releases the subscription and restores legacy hooks");
    }

    private static void Release11998SeqIdentityAndReuse()
    {
        var consumer = new FakeHostKillConsumer();
        var awards = new List<(long Seq, ushort Id, bool Remote)>();
        var bridge = new HostKillBridge(() => true, _ => false, null,
            (s, seq, id, k, h, c, sc, sl, r) => awards.Add((seq, id, r)));
        bridge.Attach(consumer);

        consumer.Callback(10L, 1L, 7, 10UL, 50f, 1, false, 0, false);
        consumer.Callback(10L, 1L, 7, 10UL, 50f, 1, false, 0, false);
        consumer.Callback(10L, 1L, 8, 10UL, 50f, 1, false, 0, false);
        Check(awards.Count == 1, "same session token and seq is deduplicated even when globalId differs");

        // Pooled/respawned enemy reuses globalId 7 with a newer trustworthy seq: it is a new life.
        consumer.Callback(10L, 2L, 7, 10UL, 50f, 1, false, 0, false);
        consumer.Callback(10L, 3L, 7, 10UL, 50f, 1, false, 0, false);
        Check(awards.Count == 3 && awards[1].Seq == 2 && awards[2].Seq == 3 && awards[2].Id == 7,
            "different valid seq with the same globalId awards each new life");
        consumer.Callback(10L, 2L, 9, 10UL, 50f, 1, false, 0, false);
        Check(awards.Count == 3, "an older seq never re-enters after a newer one");

        consumer.Callback(10L, 4L, 0, 10UL, 50f, 1, false, 0, false);
        consumer.Callback(10L, 5L, 0, 10UL, 50f, 1, false, 0, false);
        Check(awards.Count == 5 && awards[3].Id == 0 && awards[4].Id == 0,
            "host-local zero globalId is legal and deduped by session/seq only");
        consumer.Callback(10L, 5L, 0, 10UL, 50f, 1, false, 0, false);
        Check(awards.Count == 5, "a repeated host-local zero seq is refused");
        bridge.Dispose();
    }

    private static void Release11998OrderingAndDedup()
    {
        var consumer = new FakeHostKillConsumer();
        int hostAwards = 0;
        var host = new HostKillBridge(() => true, _ => false, null, (s, seq, id, k, h, c, sc, sl, r) => hostAwards++);
        host.Attach(consumer);
        consumer.Callback(0L, 1L, 1, 10UL, 50f, 1, false, 0, false);
        consumer.Callback(10L, 0L, 2, 10UL, 50f, 1, false, 0, false);
        consumer.Callback(10L, -1L, 3, 10UL, 50f, 1, false, 0, false);
        Check(hostAwards == 0, "zero session token and non-positive seq are refused");

        // Invalid events must never consume seq: a valid event at the same seq still counts.
        consumer.Callback(10L, 1L, 0, 10UL, 50f, 1, false, 0, true);          // remote zero globalId on host
        consumer.Callback(10L, 1L, 1, 0UL, 50f, 1, false, 0, false);          // zero killer
        consumer.Callback(10L, 1L, 2, 10UL, float.NaN, 1, false, 0, true);
        consumer.Callback(10L, 1L, 3, 10UL, -5f, 1, false, 0, true);
        Check(hostAwards == 0, "remote zero id, zero killer and invalid payloads are refused on the host");
        consumer.Callback(10L, 1L, 4, 10UL, 50f, 1, false, 0, false);
        Check(hostAwards == 1, "refused host events do not consume the next valid seq");
        host.Dispose();

        var clientConsumer = new FakeHostKillConsumer();
        int clientAwards = 0;
        var client = new HostKillBridge(() => false, _ => false, null, (s, seq, id, k, h, c, sc, sl, r) => clientAwards++);
        client.Attach(clientConsumer);
        clientConsumer.Callback(20L, 1L, 1, 10UL, 50f, 1, false, 0, false);   // role mismatch: local event on client
        clientConsumer.Callback(20L, 1L, 0, 10UL, 50f, 1, false, 0, true);    // remote zero globalId
        clientConsumer.Callback(20L, 1L, 2, 10UL, float.PositiveInfinity, 1, false, 0, true);
        Check(clientAwards == 0 && client.ViewCount == 0, "role mismatch, remote zero id and invalid payloads build no view");
        clientConsumer.Callback(20L, 1L, 3, 10UL, 50f, 1, false, 0, true);
        Check(client.ViewCount == 1, "refused client events do not consume the next valid seq");
        client.Dispose();
    }

    private static void Release11998CheckpointAndReuse()
    {
        var consumer = new FakeHostKillConsumer();
        int awards = 0;
        var bridge = new HostKillBridge(() => true, _ => false, null, (s, seq, id, k, h, c, sc, sl, r) => awards++);
        bridge.Attach(consumer);
        consumer.Callback(100L, 10L, 5, 10UL, 50f, 1, false, 0, false);
        consumer.Callback(100L, 11L, 5, 10UL, 50f, 1, false, 0, false);
        consumer.Callback(100L, 11L, 5, 10UL, 50f, 1, false, 0, false);
        Check(awards == 2, "two distinct seq on a reused id are two lives, while a repeated seq is deduped");
        // Checkpoint / new expedition: session token changes and seq restarts, so the same global id is a new life.
        consumer.Callback(101L, 1L, 5, 10UL, 50f, 1, false, 0, false);
        Check(awards == 3, "a new session resets seq so a reused id is a new life");
        bridge.ResetRun();
        consumer.Callback(101L, 2L, 5, 10UL, 50f, 1, false, 0, false);
        Check(awards == 4, "expedition reset drops the attribution history");
        bridge.Dispose();
    }

    private static void Release11998V8KillAuthority()
    {
        const ulong Host = 0x81UL, Guest = 0x82UL, Other = 0x83UL;
        var exchange = new SquadExchange();
        exchange.Configure(Guest, 1, 2, 3, 4);
        exchange.SetRoster(new[] {
            new SquadPeer(Host, 0, false, false, true),
            new SquadPeer(Guest, 1, true, false, false),
            new SquadPeer(Other, 2, false, false, false) }, false);
        exchange.OnHello(Host, 1, 1f, out _);

        var consumer = new FakeHostKillConsumer();
        int awards = 0;
        var bridge = new HostKillBridge(() => false, lookup => exchange.HasHostSnapshot(lookup), null,
            (s, seq, id, k, h, c, sc, sl, r) => awards++);
        bridge.Attach(consumer);

        var capture = new CombatPlayer(Guest) { Name = "Guest" };
        Check(!exchange.HasHostSnapshot(Guest), "a missing host row is not a kill authority");

        // Host v8 row with damage only, no kill fields: it must not suppress the shared kill view.
        var damageOnly = new SyncSnapshot { Owner = Guest, EnemyDamage = 4321f };
        damageOnly.Set(SyncFlags.EnemyDamageObserved, true);
        Check(exchange.OnSnapshot(Host, 1, damageOnly, 1.5f).Accepted, "host damage-only snapshot is accepted");
        Check(!exchange.HasHostSnapshot(Guest), "a host snapshot carrying only damage is not a kill authority");
        consumer.Callback(300L, 1L, 11, Guest, 45f, HostKillBridge.CauseBullet, false, 0, true);
        var projected = exchange.Project(new[] { capture }, Guest, false).Find(r => r.Lookup == Guest);
        bridge.ApplyView(new[] { projected });
        Check(awards == 0 && projected.Impact.MinorKills == 1 && capture.Impact.MinorKills == 0,
            "damage-only host row lets the remote view appear on the display row without touching the store");
        Check(SyncProtocol.Capture(capture, 1, 2, 3, 4, 4321f, true).KillMinor == 0,
            "the remote view never enters the outbound v8 kill fields");

        // Repeated projection of the same frame's rebuilt row must not double the view.
        var repeated = exchange.Project(new[] { capture }, Guest, false).Find(r => r.Lookup == Guest);
        bridge.ApplyView(new[] { repeated });
        Check(repeated.Impact.MinorKills == 1, "a repeated projection starts from the capture row, so the view is not doubled");

        // A late authoritative v8 kill row takes over: the view must step aside, including on repeat.
        var authoritative = new SyncSnapshot { Owner = Guest, EnemyDamage = 4321f, KillMinor = 4, KillMelee = 1 };
        authoritative.Set(SyncFlags.EnemyDamageObserved, true);
        Check(exchange.OnSnapshot(Host, 2, authoritative, 2.5f).Accepted, "late authoritative host kill row is accepted");
        Check(exchange.HasHostSnapshot(Guest), "a host v8 row with kill figures is an authority");
        var late = exchange.Project(new[] { capture }, Guest, false).Find(r => r.Lookup == Guest);
        bridge.ApplyView(new[] { late });
        Check(late.Impact.MinorKills == 4 && late.Impact.MeleeKills == 1,
            "a late authoritative v8 kill row is never doubled by earlier remote events");
        bridge.ApplyView(new[] { late });
        Check(late.Impact.MinorKills == 4 && late.Impact.MeleeKills == 1,
            "repeated application over an authoritative host row stays unchanged");
        consumer.Callback(300L, 2L, 12, Guest, 45f, HostKillBridge.CauseBullet, false, 0, true);
        Check(bridge.ViewCount == 1, "remote events arriving after an authoritative host row do not feed the view");
        // An explicit observed-kill flag with zero figures is still the host's answer about kills.
        var observedEmpty = new SyncSnapshot { Owner = Guest, EnemyDamage = 4321f };
        observedEmpty.Set(SyncFlags.EnemyDamageObserved, true);
        observedEmpty.Set(SyncFlags.MeleeKillsObserved, true);
        Check(exchange.OnSnapshot(Host, 3, observedEmpty, 3.5f).Accepted && exchange.HasHostSnapshot(Guest),
            "an explicit observed-kill flag is an authority even when its kill figures are zero");
        var emptyAuthoritative = exchange.Project(new[] { capture }, Guest, false).Find(r => r.Lookup == Guest);
        bridge.ApplyView(new[] { emptyAuthoritative });
        Check(emptyAuthoritative.Impact.MinorKills == 0 && emptyAuthoritative.Impact.MeleeKills == 0,
            "an empty observed-kill answer suppresses the remote view instead of adding to it");
        bridge.Dispose();
    }

    private static void Release11998ClientViewAndV8Priority()
    {
        var consumer = new FakeHostKillConsumer();
        var hostRows = new HashSet<ulong>();
        int awards = 0;
        var bridge = new HostKillBridge(() => false, lookup => hostRows.Contains(lookup), null,
            (s, seq, id, k, h, c, sc, sl, r) => awards++);
        bridge.Attach(consumer);
        var enemy = new IntPtr(0x77);
        bridge.Hint(enemy, 10UL, HostKillBridge.CauseBullet, 0);
        Check(consumer.Hints.Count == 0, "a client never hints its own estimate into host authority");

        ulong killer = 10UL;
        consumer.Callback(200L, 1L, 1, killer, 60f, HostKillBridge.CauseMelee, true, HostKillBridge.SleepAsleep, true);
        consumer.Callback(200L, 2L, 2, killer, 1200f, HostKillBridge.CauseSentry, true, HostKillBridge.SleepUnknown, true);
        consumer.Callback(200L, 3L, 3, killer, 500f, HostKillBridge.CauseBullet, false, HostKillBridge.SleepAwake, true);
        Check(awards == 0 && bridge.ViewCount == 1, "host-verified remote events build a view, never a local award");
        var row = new CombatPlayer(killer) { Name = "Killer" };
        row.RecordDamage(null, 321, false);
        row.Impact.Stagger = 9;
        bridge.ApplyView(new[] { row });
        Check(row.Impact.MinorKills == 1 && row.Impact.SleepingMinorKills == 1
            && row.Impact.MeleeKills == 1 && row.Impact.SleepingMeleeKills == 1 && row.Impact.MeleeKillsObserved
            && row.Impact.BossKills == 1 && row.Impact.UnknownStateBossKills == 1
            && row.Impact.EliteKills == 1 && row.Impact.AwakeKills >= 1
            && row.Impact.ScoutKills == 2 && row.Impact.UnknownStateScoutKills == 1,
            "the view keeps existing thresholds, sleeping, melee and Scout subsets");
        Check(row.Total.EnemyDamage == 321 && row.Impact.Stagger == 9,
            "the view never touches damage, stagger or other unrelated counters");

        // Host v8 kill row arrives: it is authoritative, so the view must stop and must not be added twice.
        hostRows.Add(killer);
        var v8Row = new CombatPlayer(killer) { Name = "Killer" };
        v8Row.Impact.MinorKills = 7;
        bridge.ApplyView(new[] { v8Row });
        Check(v8Row.Impact.MinorKills == 7 && v8Row.Impact.MeleeKills == 0,
            "a trusted host v8 kill row is never overwritten or doubled by the view");
        consumer.Callback(200L, 4L, 4, killer, 60f, HostKillBridge.CauseMelee, false, 0, true);
        Check(bridge.ViewCount == 1, "remote events stop feeding the view once host v8 rows are trusted");
        consumer.Callback(200L, 5L, 5, killer, 60f, HostKillBridge.CauseBullet, false, 0, false);
        Check(awards == 0, "a client never awards a host-local event");
        bridge.Dispose();
    }

    private static void Release11998ToggleHotUnloadAndFallback()
    {
        var consumer = new FakeHostKillConsumer();
        var bridge = new HostKillBridge(() => true, _ => false, null, (s, seq, id, k, h, c, sc, sl, r) => { });
        bridge.Attach(new OldConsumer());
        Check(!bridge.Subscribed && !bridge.UnifiedHostActive,
            "a core without the three members degrades to legacy death hooks");

        bridge.Attach(consumer);
        Check(bridge.UnifiedHostActive, "the compatible core takes over the unified path");
        consumer.HostKillCaptureActive = false;
        bridge.Refresh();
        Check(!bridge.UnifiedHostActive && bridge.Subscribed,
            "switching the host sink off restores legacy hooks without dropping the subscription");
        consumer.HostKillCaptureActive = true;
        bridge.Refresh();
        Check(bridge.UnifiedHostActive, "switching the host sink back on restores the single entry");
        consumer.ThrowOnHint = true;
        bridge.Hint(new IntPtr(1), 10UL, 3, -1);
        Check(!bridge.Subscribed && consumer.Disposals == 1 && !bridge.UnifiedHostActive,
            "a thrown hint unsubscribes and falls back cleanly");

        bridge.Attach(new ThrowingActiveConsumer());
        Check(!bridge.Subscribed, "a Consumer whose active property throws falls back to legacy hooks");
        bridge.Attach(new FakeHostKillConsumer { ThrowOnSubscribe = true });
        Check(!bridge.Subscribed, "a throwing SubscribeHostKills falls back without an exception escaping");
        bridge.Dispose();
        var first = new FakeHostKillConsumer();
        var second = new FakeHostKillConsumer();
        object current = first;
        var discoverBridge = new HostKillBridge(() => true, _ => false, null,
            (s, seq, id, k, h, c, sc, sl, r) => { }, null, () => current);
        discoverBridge.Refresh();
        Check(discoverBridge.Subscribed && first.Subscriptions == 1,
            "the discover hook attaches the live Consumer on the first refresh");
        current = second;
        discoverBridge.ResetRun();
        discoverBridge.Refresh();
        Check(second.Subscriptions == 1 && first.Disposals == 1 && discoverBridge.Subscribed,
            "a hot-replaced Consumer takes over and releases the old subscription");
        discoverBridge.Dispose();
    }

    private static void Release11998SingleAwardEntry()
    {
        string tracker = ProductionText("CombatTracker.cs");
        Check(tracker.Contains("HostKills"), "CombatTracker must wire the host kill bridge");
        Check(tracker.Contains("UnifiedHostActive"), "legacy death hooks must yield to the unified host event");
        Check(tracker.Contains("HostKills.Refresh()"), "the bridge must follow sink toggles and hot unload");
        Check(ProductionText("HawCoreLink.cs").Contains("DiscoverConsumer"), "HawCoreLink must expose the reflected Consumer");
        Check(ProductionText("CombatSync.cs").Contains("ApplyView(rows)"), "client view must be applied to projected rows only");
        Check(tracker.Contains("if (mineBlast && mineOwner != 0UL)"), "mine hint uses the known core owner");
        Check(!tracker.Contains("HostKills.Hint(enemy, attackerLookup"),
            "the 3-second recent-attack lookup is never hinted as host authority");
        Check(ProductionText("HawCoreLink.cs").Contains("HawCorePluginType"),
            "the bridge must reuse the reflected HawCore Consumer for hot-swappable host kill attribution");
    }

    private static void Release11998VersionCarriers()
    {
        string info = ProductionText("PluginInfo.cs");
        const string carrier = "internal const string Version = \"";
        int at = info.IndexOf(carrier, StringComparison.Ordinal);
        string version = at < 0 ? string.Empty
            : info.Substring(at + carrier.Length, info.IndexOf('"', at + carrier.Length) - at - carrier.Length);
        Check(version == "1.19.101", "this release's carrier is its own patch number: " + version);
        Check(ProductionText(Path.Combine("Thunderstore", "manifest.json")).Contains("\"version_number\": \"1.19.101\""),
            "Thunderstore manifest must be 1.19.101");
        Check(ProductionText(Path.Combine("Thunderstore", "CHANGELOG.md")).Contains("## 1.19.101"),
            "changelog must document 1.19.101");
        Check(ProductionText("README.md").Contains("源码版本为 **1.19.101**"),
            "README must document 1.19.101");
    }
}
