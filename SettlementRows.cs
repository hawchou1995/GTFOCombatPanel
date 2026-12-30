using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// Result pages outlive the roster and its remote cache. Keep a detached projection for this run,
// not a pointer into either capture ledger. Late packets may enrich it; a missing row cannot erase it.
internal sealed class SettlementRows
{
    private readonly Dictionary<ulong, CombatPlayer> _rows = new();
    private uint _run;
    internal void Clear() { _rows.Clear(); _run = 0; }

    internal List<CombatPlayer> Update(IReadOnlyList<CombatPlayer> incoming, uint run)
    {
        if (_run != run) { _rows.Clear(); _run = run; }
        for (int i = 0; incoming != null && i < incoming.Count; i++)
        {
            CombatPlayer source = incoming[i];
            if (source == null) continue;
            CombatPlayer next = source.Clone();
            if (_rows.TryGetValue(source.Lookup, out CombatPlayer previous)) Retain(next, previous);
            next.ReconcileDamageLowerBound();
            _rows[source.Lookup] = next;
        }
        var result = new List<CombatPlayer>();
        foreach (CombatPlayer row in _rows.Values) result.Add(row.Clone());
        return result;
    }

    private static void Retain(CombatPlayer next, CombatPlayer previous)
    {
        RetainStats(next.Total, previous.Total);
        foreach (WeaponCombatStats old in previous.Weapons)
        {
            WeaponCombatStats weapon = next.Weapon(old.Slot, old.ArchetypeId, old.Name, old.GearCategoryId, old.NameAuthoritative);
            RetainStats(weapon.Counters, old.Counters);
        }
        ImpactCounters a = next.Impact, b = previous.Impact;
        if (a.Kills < b.Kills)
        {
            a.MinorKills = b.MinorKills; a.EliteKills = b.EliteKills; a.BossKills = b.BossKills;
            a.SleepingMinorKills = b.SleepingMinorKills; a.SleepingEliteKills = b.SleepingEliteKills; a.SleepingBossKills = b.SleepingBossKills;
            a.UnknownStateMinorKills = b.UnknownStateMinorKills; a.UnknownStateEliteKills = b.UnknownStateEliteKills; a.UnknownStateBossKills = b.UnknownStateBossKills;
        }
        if (a.MeleeKills < b.MeleeKills)
        { a.MeleeKills = b.MeleeKills; a.SleepingMeleeKills = b.SleepingMeleeKills; a.UnknownStateMeleeKills = b.UnknownStateMeleeKills; }
        if (a.ScoutKills < b.ScoutKills)
        { a.ScoutKills = b.ScoutKills; a.SleepingScoutKills = b.SleepingScoutKills; a.UnknownStateScoutKills = b.UnknownStateScoutKills; }
        a.MeleeKillsObserved |= b.MeleeKillsObserved; a.ScoutKillsObserved |= b.ScoutKillsObserved;
        if (Keep(b.ScoutDamage, b.ScoutDamageObserved, b.ScoutDamageEstimated, a.ScoutDamage, a.ScoutDamageObserved, a.ScoutDamageEstimated))
        { a.ScoutDamage = b.ScoutDamage; a.ScoutDamageObserved = b.ScoutDamageObserved; a.ScoutDamageEstimated = b.ScoutDamageEstimated; }
        a.Stagger = Math.Max(a.Stagger, b.Stagger); a.Revives = Math.Max(a.Revives, b.Revives);
        if (a.SupplyUses < b.SupplyUses) { a.SupplyUses = b.SupplyUses; a.SupplyEfficiencySum = b.SupplyEfficiencySum; }
        // 1.19.41: `ScanUses` is exact only on the machine that read the holder's scanner cooldown, so a row this
        // machine observed (`ScanUsesKnown`) is never maxed over by a figure it did not observe - an older build's
        // window count reaches this row through a snapshot and is not evidence. A row nobody observed keeps the
        // released rule (the larger reported figure wins) and takes the observation flag from the side that has it.
        if (!a.ScanUsesKnown
            && (a.ScanUses < b.ScanUses || a.ScanUses == b.ScanUses && a.ScanMarks < b.ScanMarks))
        {
            a.ScanUses = b.ScanUses; a.ScanFirstMarks = b.ScanFirstMarks; a.ScanMarks = b.ScanMarks;
            a.ScanEstimated = b.ScanEstimated; a.ScanUsesKnown = b.ScanUsesKnown;
        }
        // 1.19.34: the pack split moves as one block, like the glue triple. A side that never split its use (an older peer, a
        // row rebuilt from a v8 snapshot) must not be maxed field by field into a block that no longer adds up to its own
        // total, so one side's block is taken whole and the other is left alone. The larger total wins, because a split can
        // only describe packs it counted; when the side holding that pair has no split to go with it, the block is marked
        // unknown again rather than keeping kinds that describe fewer packs than the row prints.
        // An all-zero pair carries only a coverage proof, never an observed split: the live source decides
        // confirmation or withdrawal there instead of letting a previous snapshot resurrect the zeros.
        if ((a.SelfSupplyUses != 0 || b.SelfSupplyUses != 0) && b.SelfSupplyKindsKnown && (b.SelfSupplyUses > a.SelfSupplyUses
            || !a.SelfSupplyKindsKnown && b.SelfSupplyUses == a.SelfSupplyUses))
        {
            a.SelfSupplyUses = b.SelfSupplyUses; a.SelfAmmoUses = b.SelfAmmoUses;
            a.SelfToolUses = b.SelfToolUses; a.SelfMedicalUses = b.SelfMedicalUses;
            a.SelfSupplyKindsKnown = true;
            // Medical confirmation belongs to the selected count, not the discarded snapshot.
            // A retained count may be larger, but previous coverage cannot override a withdrawal on the live source.
            a.SelfMedicalComplete = a.SelfMedicalComplete && b.SelfMedicalComplete;
            a.SelfMedicalKnown = b.SelfMedicalKnown && (a.SelfMedicalComplete || b.SelfMedicalUses > 0);
        }
        else if (a.SelfSupplyKindsKnown && b.SelfSupplyUses > a.SelfSupplyUses)
        {
            a.SelfSupplyUses = b.SelfSupplyUses; a.SelfAmmoUses = b.SelfAmmoUses;
            a.SelfToolUses = 0; a.SelfMedicalUses = 0; a.SelfSupplyKindsKnown = false;
            // 1.19.41: the medical figure is dropped with the split it belonged to, so the flag that said "this
            // machine confirmed it" is dropped too. A confirmed flag beside a zeroed count is the fabricated zero
            // this release removes - the row now prints `?` for it instead.
            a.SelfMedicalKnown = false; a.SelfMedicalComplete = false;
        }
        else if (!a.SelfSupplyKindsKnown)
        {
            // 1.19.35 (review fix): an unsplit pair is one measurement, so one side is taken whole. Maxing the two fields apart
            // produced a pair no machine ever reported - (total 3, ammo 0) out of one side's (3, 3) and the other's (2, 0) -
            // and could hand on a pair whose ammo part is larger than its own total. The larger total wins, because a pair can
            // only describe the packs it counted; an equal total leaves the pair this run already settled alone, which is the
            // rule the glue triple uses below. An ammo part larger than its own total is impossible, so it is cut to the
            // total: the total is the figure the row prints and the one the split has to describe.
            // A freshly covered all-zero row has no observed split, but coverage establishes a medical zero.
            // Preserve only an unchanged, all-zero tuple from both snapshots; normalization or a larger retained
            // unsplit pair cannot borrow that coverage. The incoming coverage remains the authority on withdrawal.
            bool keepCoveredZero = a.SelfMedicalComplete
                && a.SelfSupplyUses == 0 && a.SelfAmmoUses == 0 && a.SelfToolUses == 0 && a.SelfMedicalUses == 0
                && b.SelfSupplyUses == 0 && b.SelfAmmoUses == 0 && b.SelfToolUses == 0 && b.SelfMedicalUses == 0;
            if (b.SelfSupplyUses > a.SelfSupplyUses)
            {
                a.SelfSupplyUses = b.SelfSupplyUses;
                a.SelfAmmoUses = b.SelfAmmoUses;
            }
            if (a.SelfAmmoUses > a.SelfSupplyUses) a.SelfAmmoUses = a.SelfSupplyUses;
            a.SelfToolUses = 0; a.SelfMedicalUses = 0;
            // An unsplit nonzero pair has no verified medical figure; the covered all-zero exception is independent.
            a.SelfMedicalKnown = keepCoveredZero; a.SelfMedicalComplete = keepCoveredZero;
        }
        a.Downs = Math.Max(a.Downs, b.Downs); a.FriendlyFireDeaths = Math.Max(a.FriendlyFireDeaths, b.FriendlyFireDeaths);
        a.LoneSurvivor = Math.Max(a.LoneSurvivor, b.LoneSurvivor); a.HealthLost = Math.Max(a.HealthLost, b.HealthLost);
        a.SentryShots = Math.Max(a.SentryShots, b.SentryShots); a.SentryHits = Math.Max(a.SentryHits, b.SentryHits);
        a.SentryDamage = Math.Max(a.SentryDamage, b.SentryDamage);
        a.MineDeployments = Math.Max(a.MineDeployments, b.MineDeployments); a.MinePickups = Math.Max(a.MinePickups, b.MinePickups);
        a.MineTriggers = Math.Max(a.MineTriggers, b.MineTriggers); a.MineDamage = Math.Max(a.MineDamage, b.MineDamage);
        // The glue triple moves as one block and its test is the shot count, the same test `CombatMerge.ApplyRemote`
        // and `SyncProtocol.Combine` use: a row that fired no glue has no usable sample, so a hit-only triple
        // - an enemy swinging at a glued door - can neither be spliced into the block nor replace it. Of two
        // blocks that did fire, the larger count wins and an equal one leaves what is already settled alone,
        // which is what keeps a late, smaller snapshot from shrinking a figure this run already reported.
        if (b.GlueShots > 0 && b.GlueShots > a.GlueShots)
        { a.GlueShots = b.GlueShots; a.GlueHits = b.GlueHits; a.GluedEnemies = b.GluedEnemies; }
        RetainSupplyView(a, b);
    }

    // Supply view 2.0: the live projection is authoritative for which kinds have full-run evidence, so a
    // fresh withdrawal (a cleared mask bit) is never overruled by an older confirmed zero. A trusted
    // positive already settled this run is kept over a later zero; if that kept high-water exceeds the
    // live complete count its known bit is cleared so it cannot claim that lower count's completeness.
    private static void RetainSupplyView(ImpactCounters a, ImpactCounters b)
    {
        if (!a.HasSupplyView)
        {
            if (!b.HasSupplyView) return;
            // A row that fell back to legacy-only data owns its evidence: old zero proofs are dropped and
            // old positives are retained beside the live legacy positives, never used to cover them.
            byte mask = 0;
            if (a.SelfSupplyKindsKnown && a.SelfAmmoUses + a.SelfToolUses + a.SelfMedicalUses == a.SelfSupplyUses) mask |= 3;
            if (a.SelfMedicalComplete) mask |= 4;
            a.SetSupplyView(mask, Math.Max(b.ViewAmmoUses, a.SelfAmmoUses),
                Math.Max(b.ViewToolUses, a.SelfToolUses),
                Math.Max(b.ViewMedicalUses, Math.Max(a.SelfMedicalUses, a.HostMedicalObservedLowerBound)),
                b.SupplyWithdrawnMask);
            return;
        }
        if (!b.HasSupplyView) return;
        // A withdrawal or invalidated confirmation carried by either snapshot stays latched for display.
        a.SupplyWithdrawnMask |= b.SupplyWithdrawnMask;
        if (b.ViewAmmoUses > a.ViewAmmoUses) { a.ViewAmmoUses = b.ViewAmmoUses; a.SupplyWithdrawnMask |= (byte)(a.SupplyKnownMask & 1); a.SupplyKnownMask &= 6; }
        if (b.ViewToolUses > a.ViewToolUses) { a.ViewToolUses = b.ViewToolUses; a.SupplyWithdrawnMask |= (byte)(a.SupplyKnownMask & 2); a.SupplyKnownMask &= 5; }
        if (b.ViewMedicalUses > a.ViewMedicalUses) { a.ViewMedicalUses = b.ViewMedicalUses; a.SupplyWithdrawnMask |= (byte)(a.SupplyKnownMask & 4); a.SupplyKnownMask &= 3; }
    }

    private static bool Keep(double old, bool oldObserved, bool oldEstimated, double value, bool observed, bool estimated)
    {
        int prior = CombatMerge.Exactness(oldObserved, oldEstimated), current = CombatMerge.Exactness(observed, estimated);
        return prior > current || prior == current && old > value;
    }

    private static void RetainStats(PlayerCombatStats next, PlayerCombatStats previous)
    {
        if (Keep(previous.EnemyDamage, previous.EnemyDamageObserved, previous.EnemyDamageEstimated,
            next.EnemyDamage, next.EnemyDamageObserved, next.EnemyDamageEstimated))
            next.RestoreEnemyDamage(previous.EnemyDamage, previous.EnemyDamageObserved, previous.EnemyDamageEstimated);
        if (Keep(previous.FriendlyFireDamage, previous.FriendlyFireObserved, previous.FriendlyFireEstimated,
            next.FriendlyFireDamage, next.FriendlyFireObserved, next.FriendlyFireEstimated))
            next.RestoreFriendlyFireDamage(previous.FriendlyFireDamage, previous.FriendlyFireObserved, previous.FriendlyFireEstimated);
        int old = CombatMerge.Exactness(previous.AccuracyObserved, previous.AccuracyEstimated);
        int current = CombatMerge.Exactness(next.AccuracyObserved, next.AccuracyEstimated);
        if (old > current || old == current && (previous.ShotsFired > next.ShotsFired ||
            previous.ShotsFired == next.ShotsFired && previous.Hits > next.Hits))
            next.RestoreAccuracy(previous.ShotsFired, previous.Hits, previous.WeakspotHits, previous.AccuracyObserved, previous.AccuracyEstimated);
        // 穿透样本整块随行——分子只和它自己那次统计的分母配对，所以合并出来的行不会把一台机器的
        // hits 接到另一台机器的 pellets 上（混代拼接）。两个都观测过时，数到的弹丸更多的那个赢，因为它才能
        // 描述自己数过的那段；相等则保留本次运行已经落定的数字，规则和上面的胶枪三元组一致。没人观测过的行
        // 保留它的"缺测"，不会被一个 0 顶掉。
        if (previous.PenetrationObserved
            && (!next.PenetrationObserved || previous.PenetrationPellets >= next.PenetrationPellets))
            next.RestorePenetration(previous.PenetrationHits, previous.PenetrationPellets, true);
    }
}
