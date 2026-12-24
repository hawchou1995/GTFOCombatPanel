using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using HawChow.GTFOCombatPanel;

internal static partial class Program
{
    public class ReplayProjectile
    {
        public IntPtr Pointer { get; set; } = new IntPtr(101);
        public ushort PlayerIndex { get; set; } = 2;
        public ushort SyncID { get; set; } = 7;
        public ushort ShotIndex { get; set; } = 9;
        public string OwnerField = "source";
        public bool IsManaged { get; set; } = true;
        public ReplaySettings Settings;
    }
    public sealed class ReplaySettings { public ReplaySource CWC; }
    public sealed class ReplaySource : UnityEngine.Component
    {
        public ReplayOwner Owner;
        public ReplayWeapon Weapon;
    }
    public sealed class ReplayOwner { public Player.PlayerAgent Player; }
    public sealed class ReplayWeapon { public Gear.InventorySlot InventorySlot; }
    public sealed class ReplayTarget : Dam_EnemyDamageLimb
    {
        public bool Enemy { set { m_base = new Dam_EnemyDamageBase { Owner = value ? new object() : null }; } }
        public bool Weak { set { m_type = value ? eLimbDamageType.Weakspot : eLimbDamageType.Normal; } }
    }
    private static ReplayProjectile MakeProjectile(CombatPlayer player, WeaponCombatStats weapon)
        => new ReplayProjectile { Settings = new ReplaySettings { CWC = new ReplaySource {
            Owner = new ReplayOwner { Player = new Player.PlayerAgent { Owner = new SNetwork.SNet_Player { Stats = player } } },
            Weapon = new ReplayWeapon { InventorySlot = (Gear.InventorySlot)weapon.Slot },
            SourceItem = new Gear.ItemEquippable { Stats = weapon }
        } } };
    public static class ReplayProjectileApi
    {
        public delegate void ProjectileCallback(ReplayProjectile projectile);
        public delegate void ProjectileHitCallback(ReplayProjectile projectile, object target);
        public static event ProjectileCallback OnProjectileSpawned;
        public static event ProjectileHitCallback OnProjectileHit;
        public static event ProjectileHitCallback OnProjectilePostHit;
        public static event ProjectileCallback OnProjectileDestroyed;
        public static Action DuringDamage;
        public static void Spawn(ReplayProjectile p) => OnProjectileSpawned?.Invoke(p);
        public static void Hit(ReplayProjectile p, object t)
        {
            OnProjectileHit?.Invoke(p, t);
            DuringDamage?.Invoke();
            OnProjectilePostHit?.Invoke(p, t);
        }
        public static void Destroy(ReplayProjectile p) => OnProjectileDestroyed?.Invoke(p);
    }
    public static class IncompleteProjectileApi
    {
        public static event Action<object> OnProjectileSpawned;
        public static void Spawn(object p) => OnProjectileSpawned?.Invoke(p);
    }

    private static void ReplayDelayedProjectile(bool bridgeCompiled)
    {
        var player = new CombatPlayer(333);
        var plasma = player.Weapon(2, 777, "Turbo plasma");
        var switched = player.Weapon(1, 778, "Switched rifle");
        EwcProjectileBridge.ResetExpedition();
        var projectile = MakeProjectile(player, plasma);
        var capture = new FireCapture { Player = player, Entry = plasma };
        CombatTracker.ActiveFire = capture;
        bool fireOpen = true, inProjectileDamage = false;
        using var binding = EwcProjectileBridge.Bind(bridgeCompiled ? typeof(ReplayProjectileApi) : null);
        Plugin.Running = false;
        try
        {
            ReplayProjectileApi.Spawn(projectile);
            ReplayProjectileApi.Hit(projectile, new ReplayTarget { Enemy = true, Weak = false });
            Check(!capture.ProjectileObserved && plasma.Counters.ShotsFired == 0 && plasma.Counters.Hits == 0,
                "a parked EWC callback must not change counters while the panel is disabled");
        }
        finally { Plugin.Running = true; }
        ReplayProjectileApi.Spawn(projectile);
        fireOpen = false;
        CombatTracker.ActiveFire = new FireCapture { Player = player, Entry = switched };
        if (ProjectileAccuracyLedger.UseNativeCapture(capture.ProjectileObserved)) player.RecordAccuracy(plasma, 1, 0, 0, true);
        ReplayProjectileApi.DuringDamage = () => inProjectileDamage = EwcProjectileBridge.InProjectileHit;
        player.RecordDamage(plasma, 6932.2, false); // Damage cannot manufacture an accuracy contact.
        Check(plasma.Counters.Hits == 0, "damage alone does not fill projectile hits");
        ReplayProjectileApi.Hit(projectile, new ReplayTarget { Enemy = true, Weak = true });
        Console.WriteLine($"EWC_DELAYED_REPLAY: bridgeCompiled={bridgeCompiled}; fireOpen={fireOpen}; fired={plasma.Counters.ShotsFired}; hit={plasma.Counters.Hits}; weak={plasma.Counters.WeakspotHits}");
        Check(!fireOpen && plasma.Counters.ShotsFired == 1 && plasma.Counters.Hits == 1 && plasma.Counters.WeakspotHits == 1,
            "identified enemy projectile after EndFire must count exactly once, independently of damage");
        Check(switched.Counters.ShotsFired == 0 && switched.Counters.Hits == 0, "delayed projectile retains its original weapon after a swap");
        Check(inProjectileDamage && !EwcProjectileBridge.InProjectileHit, "production pre/post events isolate projectile damage from the newly active native fire scope");
        ReplayProjectileApi.Destroy(projectile);
        ReplayProjectileApi.Hit(projectile, new ReplayTarget { Enemy = true, Weak = true });
        Check(plasma.Counters.Hits == 1, "destroyed projectile cannot create further hits through the production bridge");
        ReplayProjectileApi.DuringDamage = null;
        CombatTracker.ActiveFire = null;
        EwcProjectileBridge.ResetExpedition();
    }

    private static void ReplayEwcDll(string dll)
    {
        using var stream = File.OpenRead(dll);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        bool bridgeCompiled = false;
        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);
            if (metadata.GetString(type.Namespace) == "HawChow.GTFOCombatPanel"
                && metadata.GetString(type.Name) == "EwcProjectileBridge") bridgeCompiled = true;
        }
        // This is a headless replay selected by the DLL's real compiled route, not execution inside GTFO.
        ReplayDelayedProjectile(bridgeCompiled);
        Console.WriteLine("EWC_DLL_ROUTE_REPLAY: PASS");
    }

    private static Dam_EnemyDamageBase EnemyEntity(IntPtr key)
        => new Dam_EnemyDamageBase { Owner = new object(), Pointer = key };

    private static ReplayTarget EnemyLimb(Dam_EnemyDamageBase enemy, bool weak = false)
        => new ReplayTarget { m_base = enemy, m_type = weak ? eLimbDamageType.Weakspot : eLimbDamageType.Normal };

    private static ReplayProjectile ProjectileFor(CombatPlayer player, WeaponCombatStats weapon,
        IntPtr pointer, ushort playerIndex = 2, ushort syncId = 7, ushort shotIndex = 9)
    {
        var projectile = MakeProjectile(player, weapon);
        projectile.Pointer = pointer;
        projectile.PlayerIndex = playerIndex;
        projectile.SyncID = syncId;
        projectile.ShotIndex = shotIndex;
        return projectile;
    }

    // Independent stronger dedup proof: two limbs of ONE enemy carry distinct non-zero limb
    // pointers (0x1001, 0x1002) but share the enemy root pointer (0x2001). The bridge must key
    // penetration on the enemy root, so the second limb dedups (stays 1/1); a second enemy root
    // (0x2002) only raises the numerator (2/1). Duplicate weakspot callbacks stay accurate.
    private static void ReplayProjectileLimbPointerDedup()
    {
        var player = new CombatPlayer(1206);
        var plasma = player.Weapon(2, 281, "Limb-key plasma");
        EwcProjectileBridge.ResetExpedition();
        using var binding = EwcProjectileBridge.Bind(typeof(ReplayProjectileApi));
        var enemyRootA = new Dam_EnemyDamageBase { Owner = new object(), Pointer = new IntPtr(0x2001) };
        var enemyRootB = new Dam_EnemyDamageBase { Owner = new object(), Pointer = new IntPtr(0x2002) };
        var limbA1 = new ReplayTarget { m_base = enemyRootA, m_type = eLimbDamageType.Normal, Pointer = new IntPtr(0x1001) };
        var limbA2 = new ReplayTarget { m_base = enemyRootA, m_type = eLimbDamageType.Weakspot, Pointer = new IntPtr(0x1002) };
        var limbB1 = new ReplayTarget { m_base = enemyRootB, m_type = eLimbDamageType.Normal, Pointer = new IntPtr(0x1003) };
        var projectile = ProjectileFor(player, plasma, new IntPtr(0x3001));
        ReplayProjectileApi.Spawn(projectile);
        Check(plasma.Counters.ShotsFired == 1 && plasma.Counters.Hits == 0,
            "limb dedup fixture spawns one fired pellet without a hit");

        ReplayProjectileApi.Hit(projectile, limbA1);
        Check(player.Total.PenetrationObserved && player.Total.PenetrationHits == 1 && player.Total.PenetrationPellets == 1
            && plasma.Counters.PenetrationObserved && plasma.Counters.PenetrationHits == 1 && plasma.Counters.PenetrationPellets == 1,
            "limb dedup: first limb 0x1001 of enemy root 0x2001 contributes 1/1 to total and frozen weapon row");
        Check(plasma.Counters.Hits == 1 && plasma.Counters.WeakspotHits == 0,
            "limb dedup: first limb records one hit and no weakspot");

        ReplayProjectileApi.Hit(projectile, limbA2);
        Check(player.Total.PenetrationHits == 1 && player.Total.PenetrationPellets == 1
            && plasma.Counters.PenetrationHits == 1 && plasma.Counters.PenetrationPellets == 1,
            "limb dedup: second limb 0x1002 sharing enemy root 0x2001 must not count as a second enemy (stays 1/1)");
        Check(plasma.Counters.Hits == 1 && plasma.Counters.WeakspotHits == 1,
            "limb dedup: duplicate weakspot callback on the same enemy upgrades weakspot once");

        ReplayProjectileApi.Hit(projectile, limbA2);
        ReplayProjectileApi.Hit(projectile, limbA1);
        Check(plasma.Counters.Hits == 1 && plasma.Counters.WeakspotHits == 1
            && player.Total.PenetrationHits == 1 && player.Total.PenetrationPellets == 1
            && plasma.Counters.PenetrationHits == 1 && plasma.Counters.PenetrationPellets == 1,
            "limb dedup: repeated weakspot/body callbacks across both limbs keep hit, weakspot and penetration accurate");

        ReplayProjectileApi.Hit(projectile, limbB1);
        Check(player.Total.PenetrationHits == 2 && player.Total.PenetrationPellets == 1
            && plasma.Counters.PenetrationHits == 2 && plasma.Counters.PenetrationPellets == 1
            && plasma.Counters.Hits == 1 && plasma.Counters.WeakspotHits == 1,
            "limb dedup: distinct enemy root 0x2002 raises numerator to 2/1 while hit and weakspot stay 1/1");

        ReplayProjectileApi.Destroy(projectile);
        CombatTracker.ActiveFire = null;
        EwcProjectileBridge.ResetExpedition();
    }

    // 1.19.81 regression: the real optional bridge path must write per-enemy penetration into BOTH the
    // player's total and the frozen weapon row, live on each hit, using the native enemy entity key.
    private static void ReplayProjectilePenetration()
    {
        var player = new CombatPlayer(1201);
        var plasma = player.Weapon(2, 271, "Turbo plasma");
        var hel = player.Weapon(2, 272, "HEL rifle");
        EwcProjectileBridge.ResetExpedition();
        using var binding = EwcProjectileBridge.Bind(typeof(ReplayProjectileApi));
        var enemyA = EnemyEntity(new IntPtr(5001));
        var enemyB = EnemyEntity(new IntPtr(5002));
        var enemyC = EnemyEntity(new IntPtr(5003));
        var projectile = ProjectileFor(player, plasma, new IntPtr(601));

        ReplayProjectileApi.Spawn(projectile);
        Check(plasma.Counters.ShotsFired == 1 && plasma.Counters.Hits == 0,
            "projectile spawn records one fired pellet without inventing a hit");
        Check(!player.Total.PenetrationObserved && !plasma.Counters.PenetrationObserved,
            "projectile spawn alone leaves penetration unmeasured, never observed with zero pellets");

        ReplayProjectileApi.Hit(projectile, EnemyLimb(enemyA));
        Check(player.Total.PenetrationObserved && player.Total.PenetrationHits == 1 && player.Total.PenetrationPellets == 1,
            "first valid enemy of a projectile contributes 1/1 to the player total immediately");
        Check(plasma.Counters.PenetrationObserved && plasma.Counters.PenetrationHits == 1 && plasma.Counters.PenetrationPellets == 1,
            "first valid enemy of a projectile contributes 1/1 to the frozen weapon row immediately");
        Check(CombatStatsFormatter.PenetrationText(plasma.Counters) == "1.00×",
            "in-run HUD reads the projectile penetration sample on the same hit, before destroy");
        Check(!hel.Counters.PenetrationObserved && hel.Counters.PenetrationHits == 0,
            "a same-slot weapon that did not fire is not credited");

        ReplayProjectileApi.Hit(projectile, EnemyLimb(enemyA, true));
        Check(player.Total.PenetrationHits == 1 && player.Total.PenetrationPellets == 1
            && plasma.Counters.PenetrationHits == 1 && plasma.Counters.PenetrationPellets == 1,
            "same enemy through a different limb (same m_base key) counts once for penetration");
        Check(plasma.Counters.Hits == 1 && plasma.Counters.WeakspotHits == 1,
            "same projectile keeps one hit and upgrades its weakspot once");

        ReplayProjectileApi.Hit(projectile, EnemyLimb(enemyB));
        Check(player.Total.PenetrationHits == 2 && player.Total.PenetrationPellets == 1,
            "second distinct enemy of the same projectile adds numerator only to the total");
        Check(plasma.Counters.PenetrationHits == 2 && plasma.Counters.PenetrationPellets == 1
            && CombatStatsFormatter.PenetrationText(plasma.Counters) == "2.00×",
            "second distinct enemy adds numerator only to the weapon row and HUD shows it live");

        ReplayProjectileApi.Hit(projectile, EnemyLimb(enemyB));
        ReplayProjectileApi.Hit(projectile, EnemyLimb(enemyB, true));
        Check(player.Total.PenetrationHits == 2 && player.Total.PenetrationPellets == 1
            && plasma.Counters.PenetrationHits == 2 && plasma.Counters.PenetrationPellets == 1
            && plasma.Counters.Hits == 1 && plasma.Counters.WeakspotHits == 1,
            "duplicate callback/re-entry for the same enemy adds neither hit nor penetration");

        // Swap the active fire/held weapon after spawn: the late hit still belongs to the spawn-time row.
        CombatTracker.ActiveFire = new FireCapture { Player = player, Entry = hel };
        ReplayProjectileApi.Hit(projectile, EnemyLimb(enemyC));
        Check(player.Total.PenetrationHits == 3 && player.Total.PenetrationPellets == 1
            && plasma.Counters.PenetrationHits == 3 && plasma.Counters.PenetrationPellets == 1,
            "a delayed projectile hit after a weapon swap keeps the spawn-time player and weapon");
        Check(!hel.Counters.PenetrationObserved && hel.Counters.PenetrationHits == 0 && hel.Counters.ShotsFired == 0,
            "a swapped-in same-slot weapon row stays untouched by the old projectile");
        Check(plasma.Counters.Hits == 1 && plasma.Counters.WeakspotHits == 1,
            "penetration does not disturb hit-rate dedup on a delayed projectile");

        ReplayProjectileApi.Destroy(projectile);
        ReplayProjectileApi.Hit(projectile, EnemyLimb(EnemyEntity(new IntPtr(5004))));
        Check(player.Total.PenetrationHits == 3 && player.Total.PenetrationPellets == 1 && plasma.Counters.Hits == 1,
            "a late hit after destroy cannot add hit or penetration");

        var helProjectile = ProjectileFor(player, hel, new IntPtr(602));
        ReplayProjectileApi.Spawn(helProjectile);
        ReplayProjectileApi.Hit(helProjectile, EnemyLimb(enemyA));
        Check(hel.Counters.PenetrationObserved && hel.Counters.PenetrationHits == 1 && hel.Counters.PenetrationPellets == 1,
            "a projectile fired after the swap credits the new weapon row");
        Check(plasma.Counters.PenetrationHits == 3 && plasma.Counters.PenetrationPellets == 1,
            "the previous weapon row keeps its own projectile sample");
        Check(player.Total.PenetrationHits == 4 && player.Total.PenetrationPellets == 2,
            "the player total adds every projectile sample without merging weapon rows");
        var report = new PenetrationReport
        {
            Owner = player.Lookup, Hits = player.Total.PenetrationHits, Pellets = player.Total.PenetrationPellets,
            SenderRun = 1U, Observed = 1
        };
        Check(report.IsUsable && report.Hits >= report.Pellets && report.Pellets > 0,
            "the projectile-produced pair satisfies the sync report invariants");
        ReplayProjectileApi.Destroy(helProjectile);
        CombatTracker.ActiveFire = null;
        EwcProjectileBridge.ResetExpedition();
    }

    // Missing keys, non-enemy targets and DOT/explosion-like damage never fabricate penetration; an
    // unreadable enemy key still counts a hit for hit rate, blocks this projectile from any further
    // penetration credit, and never revokes credits already proven for it.
    private static void ReplayProjectileUnknownAndExcluded()
    {
        var player = new CombatPlayer(1202);
        var plasma = player.Weapon(2, 271, "Turbo plasma");
        EwcProjectileBridge.ResetExpedition();
        using var binding = EwcProjectileBridge.Bind(typeof(ReplayProjectileApi));
        var projectile = ProjectileFor(player, plasma, new IntPtr(611));
        ReplayProjectileApi.Spawn(projectile);
        ReplayProjectileApi.Hit(projectile, null);
        ReplayProjectileApi.Hit(projectile, new UnityEngine.Component());
        ReplayProjectileApi.Hit(projectile, new Dam_StaticEnemyDamage { Owner = new object(), Pointer = new IntPtr(7001) });
        ReplayProjectileApi.Hit(projectile, new Dam_EnemyDamageBase { Owner = null, Pointer = new IntPtr(7002) });
        Check(plasma.Counters.Hits == 0 && !player.Total.PenetrationObserved && !plasma.Counters.PenetrationObserved,
            "wall, scenery, friendly and unowned targets never count as enemy hit or penetration");
        Check(player.Total.PenetrationHits == 0 && player.Total.PenetrationPellets == 0
            && plasma.Counters.PenetrationHits == 0 && plasma.Counters.PenetrationPellets == 0,
            "excluded impacts never create an observed zero-denominator pair");

        ReplayProjectileApi.Hit(projectile, EnemyLimb(new Dam_EnemyDamageBase { Owner = new object(), Pointer = IntPtr.Zero }));
        Check(plasma.Counters.Hits == 1 && player.Total.Hits == 1,
            "an enemy with an unreadable key still counts its hit for hit rate");
        Check(!player.Total.PenetrationObserved && !plasma.Counters.PenetrationObserved
            && player.Total.PenetrationHits == 0 && player.Total.PenetrationPellets == 0
            && plasma.Counters.PenetrationHits == 0 && plasma.Counters.PenetrationPellets == 0,
            "an unreadable enemy key leaves penetration unmeasured, never an observed zero-pellet sample");
        ReplayProjectileApi.Hit(projectile, EnemyLimb(EnemyEntity(new IntPtr(7003))));
        Check(!player.Total.PenetrationObserved && !plasma.Counters.PenetrationObserved,
            "an unknown target keeps that flight's penetration conservative (no partial guess)");
        ReplayProjectileApi.Destroy(projectile);

        var validThenUnknown = ProjectileFor(player, plasma, new IntPtr(612));
        ReplayProjectileApi.Spawn(validThenUnknown);
        ReplayProjectileApi.Hit(validThenUnknown, EnemyLimb(EnemyEntity(new IntPtr(7004))));
        ReplayProjectileApi.Hit(validThenUnknown, EnemyLimb(new Dam_EnemyDamageBase { Owner = new object(), Pointer = IntPtr.Zero }));
        Check(player.Total.PenetrationHits == 1 && player.Total.PenetrationPellets == 1
            && player.Total.PenetrationHits >= player.Total.PenetrationPellets,
            "an unreadable target after a proven enemy neither invents a target nor breaks hits >= pellets");
        Check(plasma.Counters.Hits == 2,
            "accuracy still counts each projectile once regardless of penetration evidence");
        ReplayProjectileApi.Destroy(validThenUnknown);
        EwcProjectileBridge.ResetExpedition();
    }

    // Pool slot/ID reuse, stale callbacks, missed destroy and expedition reset keep fresh flight samples.
    private static void ReplayProjectileReuseAndReset()
    {
        var player = new CombatPlayer(1203);
        var plasma = player.Weapon(2, 271, "Turbo plasma");
        EwcProjectileBridge.ResetExpedition();
        using var binding = EwcProjectileBridge.Bind(typeof(ReplayProjectileApi));
        IntPtr slot = new IntPtr(888);

        var first = ProjectileFor(player, plasma, slot, 2, 1, 1);
        ReplayProjectileApi.Spawn(first);
        ReplayProjectileApi.Hit(first, EnemyLimb(EnemyEntity(new IntPtr(8001))));
        Check(player.Total.PenetrationHits == 1 && player.Total.PenetrationPellets == 1,
            "first flight on a pooled slot credits its first enemy");
        ReplayProjectileApi.Destroy(first);

        var second = ProjectileFor(player, plasma, slot, 2, 1, 1);
        ReplayProjectileApi.Spawn(second);
        ReplayProjectileApi.Hit(second, EnemyLimb(EnemyEntity(new IntPtr(8002))));
        Check(player.Total.PenetrationHits == 2 && player.Total.PenetrationPellets == 2
            && plasma.Counters.PenetrationHits == 2 && plasma.Counters.PenetrationPellets == 2,
            "the same pointer and IDs reused after destroy get a fresh projectile sample");

        var third = ProjectileFor(player, plasma, slot, 2, 2, 1);
        ReplayProjectileApi.Spawn(third);
        var staleHit = ProjectileFor(player, plasma, slot, 2, 1, 1);
        ReplayProjectileApi.Hit(staleHit, EnemyLimb(EnemyEntity(new IntPtr(8003))));
        Check(player.Total.PenetrationHits == 2 && player.Total.PenetrationPellets == 2,
            "a stale token cannot hit a replacement flight on the same pooled slot");
        ReplayProjectileApi.Hit(third, EnemyLimb(EnemyEntity(new IntPtr(8004))));
        Check(player.Total.PenetrationHits == 3 && player.Total.PenetrationPellets == 3,
            "a missed-destroy replacement flight gets its own 1/1 first enemy");
        var staleDestroy = ProjectileFor(player, plasma, slot, 2, 1, 1);
        ReplayProjectileApi.Destroy(staleDestroy);
        ReplayProjectileApi.Hit(third, EnemyLimb(EnemyEntity(new IntPtr(8005))));
        Check(player.Total.PenetrationHits == 4 && player.Total.PenetrationPellets == 3,
            "a stale destroy token cannot retire the replacement flight");

        EwcProjectileBridge.ResetExpedition();
        ReplayProjectileApi.Hit(third, EnemyLimb(EnemyEntity(new IntPtr(8006))));
        Check(player.Total.PenetrationHits == 4 && player.Total.PenetrationPellets == 3,
            "expedition reset drops the in-flight projectile so its late hit adds nothing");

        var next = new CombatPlayer(1204);
        var nextGun = next.Weapon(2, 271, "Turbo plasma");
        var nextFlight = ProjectileFor(next, nextGun, slot, 2, 1, 1);
        ReplayProjectileApi.Spawn(nextFlight);
        ReplayProjectileApi.Hit(nextFlight, EnemyLimb(EnemyEntity(new IntPtr(8007))));
        Check(next.Total.PenetrationHits == 1 && next.Total.PenetrationPellets == 1
            && nextGun.Counters.PenetrationHits == 1 && nextGun.Counters.PenetrationPellets == 1,
            "the next expedition starts from a clean projectile sample");
        Check(player.Total.PenetrationHits == 4 && player.Total.PenetrationPellets == 3,
            "the previous expedition's row is not rewritten by the next run");
        ReplayProjectileApi.Destroy(nextFlight);
        EwcProjectileBridge.ResetExpedition();
    }

    // Bot ownership stays with the host, and the ordinary native path keeps its own single accounting.
    private static void ReplayProjectileOwnershipAndNativeBoundary()
    {
        var player = new CombatPlayer(1205);
        var plasma = player.Weapon(2, 271, "Turbo plasma");
        EwcProjectileBridge.ResetExpedition();
        using var binding = EwcProjectileBridge.Bind(typeof(ReplayProjectileApi));
        bool previousMaster = SNetwork.SNet.IsMaster;
        try
        {
            SNetwork.SNet.IsMaster = true;
            var remote = ProjectileFor(player, plasma, new IntPtr(621), 1, 1, 1);
            remote.Settings.CWC.Owner.Player.Owner.IsLocal = false;
            remote.Settings.CWC.Owner.Player.Owner.IsBot = false;
            ReplayProjectileApi.Spawn(remote);
            ReplayProjectileApi.Hit(remote, EnemyLimb(EnemyEntity(new IntPtr(9001))));
            Check(plasma.Counters.ShotsFired == 0 && !player.Total.PenetrationObserved && !plasma.Counters.PenetrationObserved,
                "a remote human's projectile is not tracked on this machine");

            var bot = ProjectileFor(player, plasma, new IntPtr(622), 1, 1, 1);
            bot.Settings.CWC.Owner.Player.Owner.IsLocal = false;
            bot.Settings.CWC.Owner.Player.Owner.IsBot = true;
            ReplayProjectileApi.Spawn(bot);
            ReplayProjectileApi.Hit(bot, EnemyLimb(EnemyEntity(new IntPtr(9002))));
            Check(plasma.Counters.ShotsFired == 1 && plasma.Counters.PenetrationHits == 1 && plasma.Counters.PenetrationPellets == 1,
                "the host owns its bots' projectile accuracy and penetration");
            ReplayProjectileApi.Destroy(bot);

            SNetwork.SNet.IsMaster = false;
            var botOnClient = ProjectileFor(player, plasma, new IntPtr(623), 1, 1, 1);
            botOnClient.Settings.CWC.Owner.Player.Owner.IsLocal = false;
            botOnClient.Settings.CWC.Owner.Player.Owner.IsBot = true;
            ReplayProjectileApi.Spawn(botOnClient);
            ReplayProjectileApi.Hit(botOnClient, EnemyLimb(EnemyEntity(new IntPtr(9003))));
            Check(plasma.Counters.ShotsFired == 1 && plasma.Counters.PenetrationHits == 1 && plasma.Counters.PenetrationPellets == 1,
                "a client never owns bot projectile figures");
        }
        finally
        {
            SNetwork.SNet.IsMaster = previousMaster;
            EwcProjectileBridge.ResetExpedition();
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "CombatTracker.cs"))) directory = directory.Parent;
        if (directory == null) throw new InvalidOperationException("plugin source directory was not found");
        string tracker = File.ReadAllText(Path.Combine(directory.FullName, "CombatTracker.cs"));
        string bridge = File.ReadAllText(Path.Combine(directory.FullName, "EwcProjectileBridge.cs"));
        string ledger = File.ReadAllText(Path.Combine(directory.FullName, "ProjectileAccuracyLedger.cs"));
        string damageBridge = File.ReadAllText(Path.Combine(directory.FullName, "EwcDamageBridge.cs"));
        int nativeGate = tracker.IndexOf("if (!ProjectileAccuracyLedger.UseNativeCapture(capture.ProjectileObserved))", StringComparison.Ordinal);
        int nativePenetration = tracker.IndexOf("capture.Player.Total.AddPenetration", StringComparison.Ordinal);
        Check(nativeGate > 0 && nativePenetration > nativeGate,
            "the native fire scope returns before penetration accounting when a projectile owns the capture");
        Check(tracker.Contains("ActiveFire.ProjectileObserved || EwcProjectileBridge.InProjectileHit"),
            "native limb hits skip projectile damage through the pre/post hit guard");
        Check(bridge.Contains("IntPtr enemyKey = isEnemy ? enemy.Pointer : IntPtr.Zero;"),
            "the bridge passes the enemy base pointer (native entity key), not a limb or a guessed key");
        Check(ledger.Contains("flight.Player.Total.AddPenetration(newEnemies, 1);")
            && ledger.Contains("flight.Weapon.Counters.AddPenetration(newEnemies, 1);")
            && ledger.Contains("flight.Player.Total.AddPenetration(newEnemies, 0);")
            && ledger.Contains("flight.Weapon.Counters.AddPenetration(newEnemies, 0);"),
            "projectile penetration credits 1/1 first, then numerator-only distinct enemies, to total and weapon");
        Check(!damageBridge.Contains("AddPenetration") && !damageBridge.Contains("ProjectileAccuracyLedger"),
            "EWC DOT/explosive damage never writes projectile penetration");
    }

    private static void RunEwcProjectileScenarios()
    {
        ReplayDelayedProjectile(true);
        var player = new CombatPlayer(77);
        var weapon = player.Weapon(2, 200, "EWC projectile");
        var ledger = new ProjectileAccuracyLedger();
        IntPtr pointer = new IntPtr(444);
        Check(!ledger.Hit(pointer, 0, true, true), "orphan hit cannot invent a projectile");
        Check(!ledger.Spawn(IntPtr.Zero, 0, player, weapon), "missing component identity is rejected");
        Check(!ledger.Spawn(pointer, 0, null, weapon), "missing owner is rejected");
        Check(!ledger.Spawn(pointer, 0, player, null), "missing weapon is rejected");
        Check(ledger.Spawn(pointer, 0, player, weapon), "zero EWC SyncID/ShotIndex is a valid new lifecycle");
        Check(!ledger.Spawn(pointer, 0, player, weapon), "duplicate spawn is idempotent");
        Check(!ledger.Hit(pointer, 0, false, true) && weapon.Counters.Hits == 0, "wall or scenery cannot count as an enemy or weakspot");
        Check(ledger.Hit(pointer, 0, true, false), "first body contact counts one hit");
        Check(!ledger.Hit(pointer, 0, true, false), "duplicate callback does not count twice");
        Check(ledger.Hit(pointer, 0, true, true), "same projectile penetrating another target can upgrade its weakspot once");
        Check(!ledger.Hit(pointer, 0, true, true), "multiple weak targets still represent one fired projectile");
        Check(weapon.Counters.ShotsFired == 1 && weapon.Counters.Hits == 1 && weapon.Counters.WeakspotHits == 1,
            "multi-target and repeated callbacks preserve weak <= hit <= fired");
        ledger.Destroy(pointer, 1);
        Check(ledger.Count == 1, "stale destroy token cannot retire the current flight");
        ledger.Destroy(pointer, 0);
        Check(!ledger.Hit(pointer, 0, true, true), "post-destroy callback is ignored");
        Check(ledger.Spawn(pointer, 0, player, weapon), "pool slot and zero IDs can be reused after destruction");
        Check(ledger.Hit(pointer, 0, true, false) && weapon.Counters.Hits == 2, "pool reuse gets a fresh pellet gate");
        Check(ledger.Spawn(pointer, 2, player, weapon), "new IDs replace a missed-destroy pool lifecycle");
        Check(!ledger.Hit(pointer, 0, true, true), "stale previous identity cannot hit the replacement flight");
        ledger.Reset();
        Check(ledger.Count == 0 && !ledger.Hit(pointer, 2, true, true), "expedition reset releases all identities and attribution");
        var ray = new ShotSample(); ray.BeginPellet(); ray.Contact(true);
        if (ProjectileAccuracyLedger.UseNativeCapture(false)) player.RecordAccuracy(weapon, ray.Fired, ray.Hits, ray.WeakspotHits);
        Check(weapon.Counters.ShotsFired == 4 && weapon.Counters.Hits == 3, "ordinary ray keeps its existing single native accounting");
        Check(!ProjectileAccuracyLedger.UseNativeCapture(true), "projectile-owned capture cannot also hand over ammo/rays");
        Check(OptionalProjectileEvents.Bind(null, _ => { }, (_, _) => { }, _ => { }) == null, "EWC absence is a no-op");
        int callbacks = 0;
        try { OptionalProjectileEvents.Bind(typeof(IncompleteProjectileApi), _ => callbacks++, (_, _) => { }, _ => { }); }
        catch (MissingMemberException) { }
        IncompleteProjectileApi.Spawn(new object());
        Check(callbacks == 0, "incompatible API rolls back a partially subscribed stream");
        using (var binding = OptionalProjectileEvents.Bind(typeof(ReplayProjectileApi), _ => callbacks++, (_, _) => { }, _ => { }))
            ReplayProjectileApi.Spawn(new ReplayProjectile());
        ReplayProjectileApi.Spawn(new ReplayProjectile());
        Check(callbacks == 1, "runtime callback signature binds and disposal unsubscribes");
        var p = new ReplayProjectile();
        Check(OptionalProjectileEvents.Identity(p, out IntPtr actual, out ulong token) && actual == p.Pointer
            && token == ((2UL << 32) | (7UL << 16) | 9UL), "identity reads public EWC-shaped properties without an assembly reference");
        Check((string)OptionalProjectileEvents.Read(p, "OwnerField") == "source", "runtime reader handles public CWC-style fields");
        Check(!OptionalProjectileEvents.Identity(new object(), out _, out _), "unknown projectile schema is rejected, not guessed");
        Check(EwcProjectileBridge.Bind(null) == null, "the optional bridge binds to nothing without EWC, no hard dependency");
        ReplayProjectileLimbPointerDedup();
        ReplayProjectilePenetration();
        ReplayProjectileUnknownAndExcluded();
        ReplayProjectileReuseAndReset();
        ReplayProjectileOwnershipAndNativeBoundary();
    }
}
