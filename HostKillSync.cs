using System;
using System.Collections.Generic;
using System.Reflection;

namespace HawChow.GTFOCombatPanel;

// 1.19.98: optional reflection bridge to HawCore's built-in single-death attribution.
// HawCore.HawCorePlugin.Current.Consumer exposes HostKillCaptureActive, HintHostKill and
// SubscribeHostKills. On a host where the capture sink is active, CombatPanel stops awarding kills
// from its own death hooks and uses the one host event instead - the same attribution KillFeed reads.
// On a client, a host-verified event becomes a same-source local view only when no trusted CombatPanel
// v8 kill row exists; it never writes into the local capture store, never travels back on v8, and
// never overwrites a host snapshot. Missing/old core, hot unload or any reflection fault falls back
// to the unchanged legacy hooks.
internal sealed class HostKillBridge : IDisposable
{
    internal const byte CauseUnknown = 0;
    internal const byte CauseBullet = 1;
    internal const byte CauseMelee = 2;
    internal const byte CauseExplosion = 3;
    internal const byte CauseFire = 4;
    internal const byte CausePush = 5;
    internal const byte CauseSentry = 6;
    internal const sbyte SleepUnknown = -1;
    internal const sbyte SleepAwake = 0;
    internal const sbyte SleepAsleep = 1;
    // Network identity is the trustworthy (sessionToken, seq) pair only. globalId is a pooled enemy
    // slot that can be reused by a later spawn inside the same session, so it never identifies a life.
    private const long DiscoverIntervalMs = 1000;


    private static readonly Type[] HintTypes = { typeof(IntPtr), typeof(ulong), typeof(byte), typeof(sbyte) };
    private static readonly Type[] SubscribeTypes = { typeof(Action<long, long, ushort, ulong, float, byte, bool, sbyte, bool>) };

    private readonly Func<bool> _isLocalHost;
    private readonly Func<ulong, bool> _hasHostKillRow;
    private readonly Func<float, KillTier> _classify;
    private readonly Action<long, long, ushort, ulong, float, byte, bool, sbyte, bool> _award;
    private readonly Action<string> _log;
    private readonly Func<object> _discover;

    private object _consumer;
    private PropertyInfo _activeProperty;
    private MethodInfo _hintMethod;
    private IDisposable _subscription;
    private long _lastProbeMs = long.MinValue;
    private bool _active, _subscribed;
    private long _sessionToken, _lastSeq;
    private readonly Dictionary<ulong, ImpactCounters> _view = new();

    internal HostKillBridge(Func<bool> isLocalHost, Func<ulong, bool> hasHostKillRow,
        Func<float, KillTier> classify, Action<long, long, ushort, ulong, float, byte, bool, sbyte, bool> award,
        Action<string> log = null, Func<object> discover = null)
    {
        _isLocalHost = isLocalHost ?? (() => false);
        _hasHostKillRow = hasHostKillRow ?? (_ => false);
        _classify = classify ?? (health => KillClassifier.Classify(health));
        _award = award;
        _log = log;
        _discover = discover;
    }

    // True only when this machine is the host, a compatible Consumer is subscribed, and HawCore's
    // capture sink is actually live. Legacy death hooks yield exactly while this is true.
    internal bool UnifiedHostActive => _isLocalHost() && _active && _subscribed;
    internal bool Subscribed => _subscribed;
    internal bool Active => _active;
    internal int ViewCount => _view.Count;

    internal static byte HostCause(DamageKind kind)
    {
        switch (kind)
        {
            case DamageKind.Bullet: return CauseBullet;
            case DamageKind.Melee: return CauseMelee;
            case DamageKind.Explosion: return CauseExplosion;
            case DamageKind.Fire: return CauseFire;
            case DamageKind.Push: return CausePush;
            default: return CauseUnknown;
        }
    }

    internal static sbyte HostSleeping(bool? sleeping)
        => sleeping == null ? SleepUnknown : sleeping.Value ? SleepAsleep : SleepAwake;

    internal static DamageKind PanelCause(byte cause)
    {
        switch (cause)
        {
            case CauseBullet:
            case CauseSentry:   // a sentry's shots travel the panel's bullet path
                return DamageKind.Bullet;
            case CauseMelee: return DamageKind.Melee;
            case CauseExplosion: return DamageKind.Explosion;
            case CauseFire: return DamageKind.Fire;
            case CausePush: return DamageKind.Push;
            default: return DamageKind.Unknown;
        }
    }

    internal static bool? PanelSleeping(sbyte sleeping)
        => sleeping == SleepAsleep ? true : sleeping == SleepAwake ? false : (bool?)null;

    // Probes the reflected Consumer once. Every failure is a silent degradation to the legacy path.
    internal void Attach(object consumer)
    {
        Detach();
        if (consumer == null) return;
        try
        {
            Type type = consumer.GetType();
            PropertyInfo active = type.GetProperty("HostKillCaptureActive", BindingFlags.Public | BindingFlags.Instance);
            MethodInfo hint = type.GetMethod("HintHostKill", BindingFlags.Public | BindingFlags.Instance, null, HintTypes, null);
            MethodInfo subscribe = type.GetMethod("SubscribeHostKills", BindingFlags.Public | BindingFlags.Instance, null, SubscribeTypes, null);
            if (active == null || active.PropertyType != typeof(bool) || !active.CanRead
                || hint == null || hint.ReturnType != typeof(void)
                || subscribe == null || !typeof(IDisposable).IsAssignableFrom(subscribe.ReturnType))
            {
                Log("HawCore has no built-in host kill API; CombatPanel keeps its existing death hooks.");
                return;
            }

            bool isActive = active.GetValue(consumer) is bool enabled && enabled;
            var subscription = subscribe.Invoke(consumer,
                new object[] { (Action<long, long, ushort, ulong, float, byte, bool, sbyte, bool>)OnHostKill }) as IDisposable;
            if (subscription == null)
            {
                Log("HawCore host kill subscription returned nothing; CombatPanel keeps its existing death hooks.");
                return;
            }
            _consumer = consumer;
            _activeProperty = active;
            _hintMethod = hint;
            _subscription = subscription;
            _subscribed = true;
            _active = isActive;
            Log($"HawCore host kill subscription active={isActive}; host death attribution follows the shared sink.");
        }
        catch (Exception error)
        {
            Detach();
            Log($"HawCore host kill attach failed ({error.Message}); CombatPanel keeps its existing death hooks.");
        }
    }

    // Called once per in-level frame: follows active/sink toggles and hot unload without re-attaching
    // on every frame. A changed Consumer instance (hot reload) is picked up through the discover hook.
    internal void Refresh()
    {
        if (_discover != null)
        {
            long now = Environment.TickCount64;
            if (_lastProbeMs == long.MinValue || now - _lastProbeMs >= DiscoverIntervalMs)
            {
                _lastProbeMs = now;
                object found = null;
                try { found = _discover(); } catch (Exception error) { Log($"HawCore re-probe failed ({error.Message})."); }
                if (found != null && !ReferenceEquals(found, _consumer)) Attach(found);
            }
        }
        if (_consumer == null) return;
        try
        {
            bool isActive = _activeProperty.GetValue(_consumer) is bool enabled && enabled;
            if (isActive != _active)
            {
                _active = isActive;
                Log($"HawCore host kill capture active={isActive}; CombatPanel switched between the unified sink and its legacy hooks.");
            }
        }
        catch (Exception error) { Fail("capture state refresh", error); }
    }

    // A new expedition starts a new attribution session. Keep the subscription, drop its history.
    internal void ResetRun()
    {
        ResetSeen();
        _lastProbeMs = long.MinValue;
    }

    // Only a host with a live sink hints attribution, and only for damage this machine reliably
    // measured (the tool/mine/sentry paths that call RememberAttacker). Local estimates are never
    // promoted into host authority by a client.
    internal void Hint(IntPtr enemy, ulong attacker, byte cause, sbyte sleeping)
    {
        if (!UnifiedHostActive || enemy == IntPtr.Zero || attacker == 0UL) return;
        try { _hintMethod.Invoke(_consumer, new object[] { enemy, attacker, cause, sleeping }); }
        catch (Exception error) { Fail("host kill hint", error); }
    }

    // One ordered, deduplicated callback for every host-verified death. (sessionToken, seq) is the
    // identity: a reused globalId with a newer seq is a new life, never a duplicate of an old corpse.
    internal void OnHostKill(long sessionToken, long seq, ushort globalId, ulong killerLookup,
        float maxHealth, byte cause, bool isScout, sbyte sleeping, bool remote)
    {
        try
        {
            if (sessionToken == 0 || seq <= 0) return;
            if (sessionToken != _sessionToken)
            {
                ResetSeen();
                _sessionToken = sessionToken;
            }
            if (seq <= _lastSeq) return;

            bool localHost = _isLocalHost();
            if (remote)
            {
                // A client with host CombatPanel v8 kill rows already has the host's answer on screen.
                // Never add a second copy, and never let a view overwrite that snapshot.
                if (localHost || killerLookup == 0UL) return;
                if (globalId == 0) return;           // A remote zero id is never trusted.
                if (!float.IsFinite(maxHealth) || maxHealth < 0f) return;
                _lastSeq = seq;
                if (_hasHostKillRow(killerLookup)) return;
                if (!_view.TryGetValue(killerLookup, out ImpactCounters counters))
                {
                    counters = new ImpactCounters();
                    _view.Add(killerLookup, counters);
                }
                KillClassifier.Credit(counters, _classify(maxHealth), PanelCause(cause), isScout, PanelSleeping(sleeping));
                return;
            }
            if (!localHost || !_subscribed || !_active || killerLookup == 0UL) return;
            if (!float.IsFinite(maxHealth) || maxHealth < 0f) return;
            // A host-local death may legitimately have no network id; token and seq are its identity.
            _lastSeq = seq;
            _award?.Invoke(sessionToken, seq, globalId, killerLookup, maxHealth, cause, isScout, sleeping, remote);
        }
        catch (Exception error) { Fail("host kill event", error); }
    }

    // Overlay a same-source local view onto projected rows. It touches only the detached display
    // rows, never the capture store, never the outbound v8 snapshot, and never a row the host spoke for.
    internal void ApplyView(IReadOnlyList<CombatPlayer> rows)
    {
        if (_view.Count == 0 || rows == null || _isLocalHost()) return;
        try
        {
            for (int index = 0; index < rows.Count; index++)
            {
                CombatPlayer row = rows[index];
                if (row == null || !_view.TryGetValue(row.Lookup, out ImpactCounters counters)) continue;
                if (_hasHostKillRow(row.Lookup)) continue;
                row.Impact.MergeKillsFrom(counters);
            }
        }
        catch (Exception error) { Log($"host kill view could not be applied ({error.Message})."); }
    }

    public void Dispose()
    {
        Detach();
    }

    private void Fail(string stage, Exception error)
    {
        Detach();
        Log($"HawCore host kill {stage} failed ({error.Message}); CombatPanel fell back to its existing death hooks.");
    }

    private void Detach()
    {
        try { _subscription?.Dispose(); } catch { }
        _subscription = null;
        _consumer = null;
        _activeProperty = null;
        _hintMethod = null;
        _active = false;
        _subscribed = false;
        ResetSeen();
    }

    private void ResetSeen()
    {
        _sessionToken = 0;
        _lastSeq = 0;
        _view.Clear();
    }

    private void Log(string message) => _log?.Invoke("[HawCore] " + message);
}
