using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// The component pointer is a pool slot, not a projectile ID. Each spawn owns a fresh sample.
internal sealed class ProjectileAccuracyLedger
{
    private sealed class Flight
    {
        internal ulong Token;
        internal CombatPlayer Player;
        internal WeaponCombatStats Weapon;
        internal readonly ShotSample Sample = new ShotSample();
        internal bool PenetrationCredited;
    }

    private readonly Dictionary<IntPtr, Flight> _flights = new Dictionary<IntPtr, Flight>();
    internal int Count => _flights.Count;
    internal const int Capacity = 16384;

    internal bool Spawn(IntPtr poolSlot, ulong token, CombatPlayer player, WeaponCombatStats weapon)
    {
        if (poolSlot == IntPtr.Zero || player == null || weapon == null) return false;
        if (_flights.TryGetValue(poolSlot, out Flight previous) && previous.Token == token) return false;
        if (!_flights.ContainsKey(poolSlot) && _flights.Count >= Capacity) return false;
        var flight = new Flight { Token = token, Player = player, Weapon = weapon };
        flight.Sample.BeginPellet();
        _flights[poolSlot] = flight;
        player.RecordAccuracy(weapon, 1, 0, 0);
        return true;
    }

    internal bool Hit(IntPtr poolSlot, ulong token, bool enemy, bool weakspot)
        => Hit(poolSlot, token, enemy, weakspot, IntPtr.Zero);

    internal bool Hit(IntPtr poolSlot, ulong token, bool enemy, bool weakspot, IntPtr enemyKey)
    {
        if (!enemy || !_flights.TryGetValue(poolSlot, out Flight flight) || flight.Token != token) return false;
        int hits = flight.Sample.Hits, weak = flight.Sample.WeakspotHits;
        int enemies = flight.Sample.PenetrationEnemyCount;
        flight.Sample.Contact(weakspot, enemyKey);
        int hitDelta = flight.Sample.Hits - hits, weakDelta = flight.Sample.WeakspotHits - weak;
        bool changed = false;
        if (hitDelta != 0 || weakDelta != 0)
        {
            flight.Player.AdjustAccuracy(flight.Weapon, 0, hitDelta, weakDelta);
            changed = true;
        }
        // 1.19.81: one projectile is one pellet. Its first proven distinct enemy contributes 1/1; later
        // distinct enemies only raise the numerator, after that 1/1 already exists. An unreadable key
        // blocks this projectile from any further credit; already-proven credits stay and are never revoked.
        int newEnemies = flight.Sample.PenetrationEnemyCount - enemies;
        if (newEnemies > 0 && flight.Sample.UnknownTargetPellets == 0)
        {
            if (!flight.PenetrationCredited)
            {
                flight.Player.Total.AddPenetration(newEnemies, 1);
                flight.Weapon.Counters.AddPenetration(newEnemies, 1);
                flight.PenetrationCredited = true;
            }
            else
            {
                flight.Player.Total.AddPenetration(newEnemies, 0);
                flight.Weapon.Counters.AddPenetration(newEnemies, 0);
            }
            changed = true;
        }
        return changed;
    }

    internal void Destroy(IntPtr poolSlot, ulong token)
    {
        if (_flights.TryGetValue(poolSlot, out Flight flight) && flight.Token == token) _flights.Remove(poolSlot);
    }

    internal void Reset() => _flights.Clear();
    internal static bool UseNativeCapture(bool projectileObserved) => !projectileObserved;
}
