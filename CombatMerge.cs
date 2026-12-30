using System;
using System.Collections.Generic;

namespace HawChow.GTFOCombatPanel;

// How a squad row is displayed when two machines each measured half of it, and how the two machines
// exchange what the other cannot see.
//
// The one rule that shapes everything here is that the mod never edits a measurement. `CombatTracker.Store`
// holds only what this machine observed itself. A received snapshot is cached raw, and a row is *projected*
// for display by cloning the local row and merging the cached remote figures into the clone. So:
//
//   * an authoritative host figure can never be overwritten by a later client estimate, because nothing
//     written here survives into the capture store that the next measurement is added to - the previous
//     release merged into the store, which is exactly how a host's measured damage could be replaced by a
//     client's estimate and then have the next real hit added on top of the wrong base;
//   * the client's own exact hit rate survives, because a locally exact rate is never replaced by a peer's
//     estimate;
//   * an unobserved field never erases a measured one.
//
// The pure predicates at the top are the parts the headless suite asserts directly; `Project`/`ApplyRemote`
// are the same rules applied to a cloned row.
public static class CombatMerge
{
    // True when the local (this machine's) value is the exact one for that field and must survive.
    private static bool LocalExact(bool observed, bool estimated) => observed && !estimated;

    // Which side supplies the displayed enemy damage: the host applied the blow, so its number is the blow.
    // A host that never observed the field leaves the local figure alone.
    public static bool HostSuppliesDamage(bool hostObserved) => hostObserved;

    // Which side supplies the displayed hit rate: a locally exact rate is kept; otherwise the host's figure
    // is used when it carries one and the local figure is kept when it does not.
    public static bool HostSuppliesAccuracy(bool localObserved, bool localEstimated, bool hostObserved, bool hostEstimated)
    {
        if (LocalExact(localObserved, localEstimated)) return false;
        return hostObserved || hostEstimated;
    }

    // A counted impact figure. The host's non-zero figure wins because the host saw the event; a host zero
    // means it never saw one, which must never erase a count the local machine recorded.
    public static long MergeCount(long local, long host) => host != 0 ? host : local;

    // The larger of two observed figures. Used only at the scan boundary where one description measured the activation
    // count and the other counted the marks: there the fusion is "keep what was observed", never "the side that won the
    // count wins everything", because the machine that read the cooldown very often has no confirmations to count.
    private static long Peak(long local, long reported) => reported > local ? reported : local;

    // Whether a snapshot counted any kill at all. A kill total and the state split of those same kills
    // are one figure, so this is the question that decides whether a group may replace the one already
    // held: a snapshot that counted nothing never erases a figure another machine counted.
    public static bool KillGroupReported(in SyncSnapshot snap)
        => AnyFigure(snap.KillMinor, snap.KillElite, snap.KillBoss,
            snap.SleepingMinorKills, snap.SleepingEliteKills, snap.SleepingBossKills,
            snap.UnknownStateMinorKills, snap.UnknownStateEliteKills, snap.UnknownStateBossKills);

    public static bool AnyFigure(params long[] figures)
    {
        if (figures == null) return false;
        foreach (long figure in figures) if (figure != 0) return true;
        return false;
    }

    public static double MergeAmount(double local, bool localObserved, double host, bool hostObserved)
    {
        if (hostObserved && double.IsFinite(host)) return host;
        return double.IsFinite(local) ? local : 0;
    }

    // ---------------------------------------------------------------- display projection

    // 1.19.80: kept as the public entry the released builds exposed; it is the same clone the row itself owns, so a
    // caller that still asks this door gets a display row and never a second copy of the merge rules.
    public static CombatPlayer Project(CombatPlayer local) => local == null ? null : local.Clone();

    // The projection of a row lives on the row itself - `CombatPlayer.Clone` for callers that keep the rows,
    // `CloneInto` for the one refresh that owns them - so there is no second door into the capture store here.

    // Merge one cached remote snapshot into a *projected* row. `localLookup` is this machine's own player, so
    // a row that belongs to this machine keeps the support classification this machine derived from its own
    // scoring file, whatever role the sender happened to transmit.
    public static void ApplyRemote(CombatPlayer display, in SyncSnapshot snap,
        int primarySlot, int specialSlot, int classSlot, int meleeSlot, ulong localLookup)
    {
        if (display == null) return;
        // A snapshot about this machine's own row can never carry this machine's own counters back to it:
        // the sender's copy of them was built from what this machine broadcast in the first place. Damage
        // still comes through - the host applied the blows and it alone can say what they did - but aim,
        // supplies and scans on this row stay exactly what this machine measured, byte for byte.
        bool own = snap.Owner == localLookup;

        PlayerCombatStats total = display.Total;
        // An estimate never displaces an observation. A host that measured the blow keeps its figure when a
        // peer's health-loss estimate arrives, and that peer keeps nothing but the estimate until a measured
        // figure arrives from the machine that applied it.
        if (AcceptsDamage(total.EnemyDamageObserved, total.EnemyDamageEstimated,
                snap.Has(SyncFlags.EnemyDamageObserved), snap.Has(SyncFlags.EnemyDamageEstimated)))
            total.RestoreEnemyDamage(snap.EnemyDamage, snap.Has(SyncFlags.EnemyDamageObserved), snap.Has(SyncFlags.EnemyDamageEstimated));
        if (AcceptsDamage(total.FriendlyFireObserved, total.FriendlyFireEstimated,
                snap.Has(SyncFlags.FriendlyFireObserved), snap.Has(SyncFlags.FriendlyFireEstimated)))
            total.RestoreFriendlyFireDamage(snap.FriendlyFire, snap.Has(SyncFlags.FriendlyFireObserved), snap.Has(SyncFlags.FriendlyFireEstimated));
        if (!own)
            MergeAccuracy(total, snap.Shots, snap.Hits, snap.WeakHits,
                snap.Has(SyncFlags.AccuracyObserved), snap.Has(SyncFlags.AccuracyEstimated));

        display.StatisticsAvailable = display.StatisticsAvailable || snap.Has(SyncFlags.StatisticsAvailable);
        // Support is a local judgement about a local kit: never let a peer's bit overwrite this machine's own
        // classification of its own row.
        if (!own) display.SupportRole = display.SupportRole || snap.Has(SyncFlags.SupportRole);

        ImpactCounters impact = display.Impact;
        // The three tier totals and the asleep / unknown split of those same totals are one figure. Taking
        // a total from one machine and its split from another is how a cell ends up printing a subset
        // larger than the count in front of it, so the whole group moves together and only a snapshot that
        // counted at least one kill may replace a group this machine already holds.
        if (KillGroupReported(snap))
        {
            impact.MinorKills = snap.KillMinor;
            impact.EliteKills = snap.KillElite;
            impact.BossKills = snap.KillBoss;
            impact.SleepingMinorKills = snap.SleepingMinorKills;
            impact.SleepingEliteKills = snap.SleepingEliteKills;
            impact.SleepingBossKills = snap.SleepingBossKills;
            impact.UnknownStateMinorKills = snap.UnknownStateMinorKills;
            impact.UnknownStateEliteKills = snap.UnknownStateEliteKills;
            impact.UnknownStateBossKills = snap.UnknownStateBossKills;
        }
        if (snap.Has(SyncFlags.MeleeKillsObserved) || AnyFigure(snap.KillMelee, snap.SleepingMeleeKills, snap.UnknownStateMeleeKills))
        {
            impact.MeleeKills = snap.KillMelee;
            impact.MeleeKillsObserved = impact.MeleeKillsObserved || snap.Has(SyncFlags.MeleeKillsObserved);
            impact.SleepingMeleeKills = snap.SleepingMeleeKills;
            impact.UnknownStateMeleeKills = snap.UnknownStateMeleeKills;
        }
        if (snap.Has(SyncFlags.ScoutKillsObserved) || AnyFigure(snap.KillScout, snap.SleepingScoutKills, snap.UnknownStateScoutKills))
        {
            impact.ScoutKills = snap.KillScout;
            impact.ScoutKillsObserved = impact.ScoutKillsObserved || snap.Has(SyncFlags.ScoutKillsObserved);
            impact.SleepingScoutKills = snap.SleepingScoutKills;
            impact.UnknownStateScoutKills = snap.UnknownStateScoutKills;
        }
        // The Scout row's damage is a measurement this machine only has when it made the blow or when the
        // machine that did sent it. A row that reports the flag is taken whole - figure and marker together -
        // and a row that does not is left alone rather than read as zero.
        if (snap.Has2(SyncFlags2.ScoutDamageObserved))
        {
            impact.ScoutDamage = double.IsFinite(snap.ScoutEnemyDamage) && snap.ScoutEnemyDamage > 0 ? snap.ScoutEnemyDamage : 0;
            impact.ScoutDamageObserved = true;
            impact.ScoutDamageEstimated = snap.Has2(SyncFlags2.ScoutDamageEstimated);
        }
        impact.Stagger = MergeCount(impact.Stagger, snap.Stagger);
        impact.Revives = MergeCount(impact.Revives, snap.Revives);
        long downs = MergeCount(impact.Downs, snap.Downs);
        impact.Downs = downs > int.MaxValue ? int.MaxValue : (int)downs;
        long lone = MergeCount(impact.LoneSurvivor, snap.LoneSurvivor);
        impact.LoneSurvivor = lone > int.MaxValue ? int.MaxValue : (int)lone;
        long friendlyDeaths = MergeCount(impact.FriendlyFireDeaths, snap.FriendlyFireDeaths);
        impact.FriendlyFireDeaths = friendlyDeaths > int.MaxValue ? int.MaxValue : (int)friendlyDeaths;
        impact.SentryShots = MergeCount(impact.SentryShots, snap.SentryShots);
        impact.SentryHits = MergeCount(impact.SentryHits, snap.SentryHits);
        impact.SentryDamage = float.IsFinite(snap.SentryDamage) && snap.SentryDamage > 0 ? snap.SentryDamage : impact.SentryDamage;
        impact.MineDeployments = MergeCount(impact.MineDeployments, snap.MineDeployments);
        impact.MinePickups = MergeCount(impact.MinePickups, snap.MinePickups);
        impact.MineTriggers = MergeCount(impact.MineTriggers, snap.MineTriggers);
        impact.MineDamage = float.IsFinite(snap.MineDamage) && snap.MineDamage > 0 ? snap.MineDamage : impact.MineDamage;
        // The glue triple is one block, exactly as it is merged on the wire: shots are the test, because a
        // machine that fired no glue has no usable sample at all. An enemy swinging at a glued door leaves
        // hits without a launch, so a triple whose shots are zero is never taken - it would print
        // "shot 0 / hit N" over a row that measured its glue - and a triple that did fire is taken whole,
        // so one peer's shots are never assembled with another peer's hits. A snapshot about this machine's
        // own row cannot carry this machine's counters back to it either: the sender built its copy from
        // what this machine broadcast, so the block stays what this machine measured, byte for byte.
        if (!own && snap.GlueShots > 0)
        {
            impact.GlueShots = snap.GlueShots;
            impact.GlueHits = snap.GlueHits;
            impact.GluedEnemies = snap.GluedEnemies;
        }
        // 1.19.78: a measured figure is taken whole, never merged with one somebody reported. `MergeCount` keeps the larger
        // 1.19.78: the scan *count* is taken whole, never merged with one somebody reported - `MergeCount` keeps whichever
        // side reported anything, which is exactly what could print an old positive count under a claim that it had been
        // read off the holder's own cooldown. Both arrival orders end in the same place: a measured figure, a counted zero
        // included, replaces a reported one however large, and a reported row never replaces a measured one.
        //
        // The first and cumulative marks are evidence of their own and do not ride that gate. The machine that measured the
        // count is very often the one that counted no marks at all, and this row may already hold the marks the other side
        // counted - so at that boundary the observed figures are kept by their own magnitude instead of being dropped with
        // the count the branch refused. Every other pair keeps the released merge below.
        bool measuredScan = !own && snap.Has2(SyncFlags2.ScanUsesMeasured);
        bool measuredBoundary = !own && measuredScan != impact.ScanUsesKnown;
        if (measuredScan || (!own && !impact.ScanUsesKnown))
        {
            // 1.19.41: only a row whose scanner this machine cannot read is filled from a snapshot. Where the cooldown
            // was observed here the local figure is the authoritative one, so an older peer's (or an echo of this
            // machine's own broadcast) larger number cannot overwrite it.
            impact.ScanUses = measuredScan ? snap.ScanUses : MergeCount(impact.ScanUses, snap.ScanUses);
            if (measuredBoundary)
            {
                impact.ScanFirstMarks = Peak(impact.ScanFirstMarks, snap.ScanFirstMarks);
                impact.ScanMarks = Peak(impact.ScanMarks, snap.ScanMarks);
            }
            else
            {
                impact.ScanFirstMarks = MergeCount(impact.ScanFirstMarks, snap.ScanFirstMarks);
                impact.ScanMarks = MergeCount(impact.ScanMarks, snap.ScanMarks);
            }
            // The bit is set only here, only from a packet, and only on the packet whose count this block just took, so it
            // can never outlive the figure it describes.
            if (measuredScan) impact.ScanUsesKnown = true;
        }
        else if (measuredBoundary)
        {
            // The count was refused here - this machine read the cooldown itself - but the marks are not that figure's to
            // refuse: a machine that cannot count its own confirmations must not erase the ones the other side counted.
            impact.ScanFirstMarks = Peak(impact.ScanFirstMarks, snap.ScanFirstMarks);
            impact.ScanMarks = Peak(impact.ScanMarks, snap.ScanMarks);
        }
        // The supply pair moves together: the number of uses and the sum they average over are one figure.
        // Taking one without the other is how an incoming row could report a mean built from a denominator
        // the receiving machine never had.
        if (!own && snap.SupplyUses != 0)
        {
            impact.SupplyUses = snap.SupplyUses;
            impact.SupplyEfficiencySum = snap.SupplyEfficiencySum;
        }
        // 1.19.78: the estimate marker follows the count it describes and nothing else.
        //
        //   * an incoming *measured* row carries an exact count, so its marker replaces whatever this row held;
        //   * a row whose count this machine measured itself is never re-labelled, which is the other half of the fence
        //     above - a later report cannot turn a measurement into an estimate;
        //   * every other pair keeps the released union (`1.19.77`'s `|=`): neither side measured this count, so a `~`
        //     this machine or another peer established stays true whichever row it arrived on and whatever the newer
        //     snapshot says. Assigning here instead of OR-ing would drop the marker off a row that is still only an
        //     estimate of its marks.
        if (measuredScan)
        {
            impact.ScanEstimated = snap.Has(SyncFlags.ScanEstimated);
        }
        else if (!impact.ScanUsesKnown)
        {
            impact.ScanEstimated = impact.ScanEstimated || snap.Has(SyncFlags.ScanEstimated);
        }
        // v7: the state split of the kill counters, this player's own supply consumption and the health it
        // actually lost. The kill split follows the plain kill counters (a figure somebody counted travels and
        // a zero never erases one); the consumption pair belongs to the player's own machine, so a received
        // copy never overwrites the row of the machine that counted it; the health figure is an amount, and a
        // zero from a peer never erases one this machine or another peer reported.
        if (!own && snap.SelfSupplyUses != 0)
        {
            // 1.19.34: a split that no longer describes this pair is dropped rather than left standing beside it. The three
            // kinds always add up to the total they came with, and the split of the incoming pair arrives in its own packet
            // (`SquadExchange.Project` applies it after this call), so the row never prints a total of one count and kinds of
            // another.
            if (impact.SelfSupplyKindsKnown
                && (snap.SelfSupplyUses != impact.SelfSupplyUses || snap.SelfAmmoUses != impact.SelfAmmoUses))
            {
                impact.SelfToolUses = 0; impact.SelfMedicalUses = 0; impact.SelfSupplyKindsKnown = false;
                // 1.19.41: the medical figure goes with the split it belonged to, so the "confirmed" bit goes too.
                impact.SelfMedicalKnown = false; impact.SelfMedicalComplete = false;
            }
            impact.SelfMedicalComplete = false; // remote count does not establish whole-run coverage
            impact.SelfSupplyUses = snap.SelfSupplyUses;
            impact.SelfAmmoUses = snap.SelfAmmoUses;
        }
        if (own)
        {
            if (impact.HealthLost <= 0 && snap.HealthLost > 0 && float.IsFinite(snap.HealthLost)) impact.HealthLost = snap.HealthLost;
        }
        else if (snap.HealthLost > 0 && float.IsFinite(snap.HealthLost))
        {
            impact.HealthLost = snap.HealthLost;
        }

        MergeWeapon(display, snap, own, primarySlot, SyncFlags.PrimaryPresent,
            SyncFlags.PrimaryAccuracyObserved, SyncFlags.PrimaryAccuracyEstimated,
            SyncFlags.PrimaryDamageObserved, SyncFlags.PrimaryDamageEstimated,
            SyncFlags.PrimaryFriendlyFireObserved, SyncFlags.PrimaryFriendlyFireEstimated,
            snap.PrimaryArchetypeId, snap.PrimaryGearCategory, snap.GetPrimaryName(),
            snap.PrimaryShots, snap.PrimaryHits, snap.PrimaryWeakHits, snap.PrimaryEnemyDamage, snap.PrimaryFriendlyFire);

        MergeWeapon(display, snap, own, specialSlot, SyncFlags.SpecialPresent,
            SyncFlags.SpecialAccuracyObserved, SyncFlags.SpecialAccuracyEstimated,
            SyncFlags.SpecialDamageObserved, SyncFlags.SpecialDamageEstimated,
            SyncFlags.SpecialFriendlyFireObserved, SyncFlags.SpecialFriendlyFireEstimated,
            snap.SpecialArchetypeId, snap.SpecialGearCategory, snap.GetSpecialName(),
            snap.SpecialShots, snap.SpecialHits, snap.SpecialWeakHits, snap.SpecialEnemyDamage, snap.SpecialFriendlyFire);

        if (snap.Has(SyncFlags.ClassPresent)) display.Weapon(classSlot, snap.ClassArchetypeId, snap.GetClassName(), 0, true);
        if (snap.Has(SyncFlags.MeleePresent))
        {
            WeaponCombatStats melee = display.Weapon(meleeSlot, snap.MeleeArchetypeId, snap.GetMeleeName(), 0, true);
            if (AcceptsDamage(melee.Counters.EnemyDamageObserved, melee.Counters.EnemyDamageEstimated,
                    snap.Has(SyncFlags.MeleeDamageObserved), snap.Has(SyncFlags.MeleeDamageEstimated)))
                melee.Counters.RestoreEnemyDamage(snap.MeleeEnemyDamage,
                    snap.Has(SyncFlags.MeleeDamageObserved), snap.Has(SyncFlags.MeleeDamageEstimated));
        }
    }

    private static void MergeAccuracy(PlayerCombatStats target, long hostShots, long hostHits, long hostWeak,
        bool hostObserved, bool hostEstimated)
    {
        if (target == null) return;
        if (!HostSuppliesAccuracy(target.AccuracyObserved, target.AccuracyEstimated, hostObserved, hostEstimated)) return;
        target.RestoreAccuracy(hostShots, hostHits, hostWeak, hostObserved, hostEstimated);
    }

    private static void MergeWeapon(CombatPlayer display, in SyncSnapshot snap, bool own, int slot, SyncFlags present,
        SyncFlags accuracyObserved, SyncFlags accuracyEstimated,
        SyncFlags damageObserved, SyncFlags damageEstimated,
        SyncFlags friendlyObserved, SyncFlags friendlyEstimated,
        uint archetypeId, uint gearCategoryId, string name,
        long shots, long hits, long weak, double damage, double friendly)
    {
        if (!snap.Has(present)) return;
        WeaponCombatStats weapon = display.Weapon(slot, archetypeId, name, gearCategoryId, true);
        if (weapon == null) return;
        PlayerCombatStats counters = weapon.Counters;
        if (AcceptsDamage(counters.EnemyDamageObserved, counters.EnemyDamageEstimated,
                snap.Has(damageObserved), snap.Has(damageEstimated)))
            counters.RestoreEnemyDamage(damage, snap.Has(damageObserved), snap.Has(damageEstimated));
        if (AcceptsDamage(counters.FriendlyFireObserved, counters.FriendlyFireEstimated,
                snap.Has(friendlyObserved), snap.Has(friendlyEstimated)))
            counters.RestoreFriendlyFireDamage(friendly, snap.Has(friendlyObserved), snap.Has(friendlyEstimated));
        if (!own) MergeAccuracy(counters, shots, hits, weak, snap.Has(accuracyObserved), snap.Has(accuracyEstimated));
    }

    // Whether an incoming figure may replace the one already held: only when it is more exact than what is
    // there. Equal precision never displaces a measurement this machine already holds.
    private static bool AcceptsDamage(bool localPresent, bool localEstimated, bool incomingPresent, bool incomingEstimated)
        => Exactness(incomingPresent, incomingEstimated) > Exactness(localPresent, localEstimated);

    // How exact a figure is. `Observed` on a row in this codebase means "this field has a figure in it", and
    // `Estimated` is the qualifier that says where the figure came from - so a figure that carries both is an
    // estimate, not a measurement, and that distinction is the whole of this method.
    public static int Exactness(bool present, bool estimated) => !present ? 0 : estimated ? 1 : 2;

    // What the host sends about a peer it cannot fully observe itself. It keeps its own measured damage -
    // the host applied every blow and its figure is the authoritative one - and takes from the client only
    // the three things only the client can count exactly: its hit rate, its supply uses and its scans.
    public static SyncSnapshot PreferClientOwned(in SyncSnapshot hostRow, in SyncSnapshot clientRow)
    {
        SyncSnapshot merged = hostRow;
        // The client's own rate is exact: only it counted its rays. The host's copy of that row is built from
        // the shot count the client broadcast, which is an estimate.
        if (clientRow.Has(SyncFlags.AccuracyObserved))
        {
            merged.Shots = clientRow.Shots; merged.Hits = clientRow.Hits; merged.WeakHits = clientRow.WeakHits;
            merged.Set(SyncFlags.AccuracyObserved, true);
            merged.Set(SyncFlags.AccuracyEstimated, clientRow.Has(SyncFlags.AccuracyEstimated));
        }
        if (clientRow.ScanUses != 0 || clientRow.ScanFirstMarks != 0 || clientRow.ScanMarks != 0)
        {
            merged.ScanUses = clientRow.ScanUses; merged.ScanFirstMarks = clientRow.ScanFirstMarks; merged.ScanMarks = clientRow.ScanMarks;
            merged.Set(SyncFlags.ScanEstimated, clientRow.Has(SyncFlags.ScanEstimated));
        }
        if (clientRow.SupplyUses != 0)
        {
            merged.SupplyUses = clientRow.SupplyUses; merged.SupplyEfficiencySum = clientRow.SupplyEfficiencySum;
        }
        // The v7 pair the host cannot count for anybody else: what that player actually consumed and how
        // much of it was ammo. It is folded in with the supply pair above and for the same reason.
        if (clientRow.SelfSupplyUses != 0)
        {
            merged.SelfSupplyUses = clientRow.SelfSupplyUses; merged.SelfAmmoUses = clientRow.SelfAmmoUses;
        }
        return merged;
    }
}

// Explicit, side-effect-free view of the owning exchange's handshake for the cache. It answers only what
// the cache needs to decide whether a sender's handshake note belongs to this local run and which host
// row is current; a cache constructed without it keeps the released behaviour unchanged.
internal enum SnapshotAuthority { Unknown, LocalHost, RemoteHost }

internal interface ISnapshotCacheContext
{
    uint Epoch { get; }
    bool TrySenderNote(ulong sender, out uint highest, out uint epoch);
    SnapshotAuthority Authority(out ulong host, out uint hostRun);
}

// The raw snapshots this machine has received, kept apart from the capture store. Nothing here is ever
// added to the ledger; a projection reads it and that is all. Two machines can describe the same player -
// the host, which applied the blow, and the player's own machine, which fired the ray - so a second
// description of a row is folded into the one already held field by field (`SyncProtocol.Combine`)
// instead of displacing it. A row from a run older than the one already held is refused here rather than
// being handed to a projection.
public sealed class SnapshotCache
{
    // The run counter is kept per source: the host and the player's own machine count their expeditions
    // independently, so a counter from one of them says nothing about the other's packets.
    private struct Row
    {
        // Keep each source's latest cumulative row separately. A merged snapshot has field-level
        // provenance, so one "last sender" bit cannot safely describe all of its fields.
        public SyncSnapshot HostSnapshot, PeerSnapshot, Snapshot;
        public uint HostGeneration, PeerGeneration;
        public ulong HostSnapshotSender;
        public bool HasHost, HasPeer;
    }
    private readonly Dictionary<ulong, Row> _rows = new Dictionary<ulong, Row>();
    private readonly ISnapshotCacheContext _context;
    // Cross-run same-number peers are supply evidence only: never a peer row, so Compose, accuracy,
    // damage and every other statistic stay on the current host's confirmed record.
    private struct LegacySupplyEvidence
    {
        public uint Total, Ammo, SenderGeneration;
        public ulong Host;
        public uint HostRun;
    }
    private readonly Dictionary<ulong, LegacySupplyEvidence> _legacySupply = new Dictionary<ulong, LegacySupplyEvidence>();
    // Retired splits are kept per owner and local epoch: only the run being confirmed and the immediately
    // preceding run are needed, and one player's history can never crowd another's out. Each bucket is
    // bounded; overflow fails closed for that owner's legacy split only, never for the team or process.
    private struct RetiredKinds { public uint Tool, Medical; public bool Ambiguous; }
    private sealed class RetiredOwner
    {
        public uint Epoch, PreviousEpoch;
        public Dictionary<(uint Total, uint Ammo), RetiredKinds> Current =
            new Dictionary<(uint Total, uint Ammo), RetiredKinds>();
        public Dictionary<(uint Total, uint Ammo), RetiredKinds> Previous =
            new Dictionary<(uint Total, uint Ammo), RetiredKinds>();
        public bool CurrentOverflow, PreviousOverflow;
    }
    internal const int RetiredPairsPerOwnerEpoch = 128;
    internal const int RetiredOwnerLimit = 16;
    private readonly Dictionary<ulong, RetiredOwner> _retired = new Dictionary<ulong, RetiredOwner>();
    public SnapshotCache() { }
    internal SnapshotCache(ISnapshotCacheContext context) { _context = context; }
    // Separate display witness: a current host's own paired positive medical claim, not the owner's
    // consumption pair. Keep it independent from _kinds, whose owner's block may replace a relay.
    private struct HostMedicalRow
    {
        public SyncProtocol.SupplyKinds Kinds;
        public uint Generation;
        public ulong Sender;
    }
    private readonly Dictionary<ulong, HostMedicalRow> _hostMedical = new Dictionary<ulong, HostMedicalRow>();
    // The old v8 pair has no sequence number. Once two balanced splits disagree for the same pair,
    // no later pair change proves which split was current. Latch the owner's ambiguity for this host/run.
    // Keep tombstones separate from the ephemeral rows, including through departure/cache recovery.
    internal const int HostMedicalConflictLimit = 16;
    private readonly HashSet<(ulong Sender, ulong Owner, uint Generation)> _hostMedicalConflicts = new();
    private bool _hostMedicalConflictSaturated;
    // The squad total one host has described, kept as one figure with the run counter it came from.
    // Reading it out of whichever cached row happened to be visited last made the same player's share
    // depend on dictionary order, because every row carries that owner's copy of a different snapshot.
    private double _squadTotal;
    private uint _squadGeneration;
    private bool _squadPartial, _hasSquadTotal;

    public int Count { get { return _rows.Count; } }

    public bool Has(ulong owner) => owner != 0UL && _rows.ContainsKey(owner);

    // Each source sends a cumulative row, so replace that source's previous copy and recombine the two
    // originals. Re-merging a previously merged row with a new packet loses which source won each field;
    // an equal-precision client update could then masquerade as the host and erase host damage.
    public bool Store(ulong owner, uint generation, in SyncSnapshot snapshot, bool fromHost, bool recovered)
        => Store(owner, generation, snapshot, fromHost, recovered, 0UL);

    internal bool Store(ulong owner, uint generation, in SyncSnapshot snapshot, bool fromHost, bool recovered, ulong sender)
    {
        if (owner == 0UL) return false;
        if (!fromHost && IsStaleSameNumber(sender, out uint highest, out uint senderEpoch, out uint currentEpoch))
        {
            // A sender whose ledger note belongs to the run this machine just left is never stored as a
            // normal peer: only this run's host-confirmed pair may accept it, as independent supply evidence.
            if (senderEpoch == 0U || senderEpoch != unchecked(currentEpoch - 1U) || highest != generation)
                return false;
            return StoreLegacySupplyEvidence(owner, generation, snapshot, sender);
        }
        SyncSnapshot incoming = snapshot;
        if (_rows.TryGetValue(owner, out Row existing))
        {
            uint previous = fromHost ? existing.HostGeneration : existing.PeerGeneration;
            bool had = fromHost ? existing.HasHost : existing.HasPeer;
            if (had && !recovered && !SyncProtocol.IsNewerOrSame(generation, previous)) return false;

            // A sender restart starts a new run; do not retain either source's figures from the old run.
            if (had && recovered) existing = default;
            if (fromHost)
            {
                // An observation is attached only to the exact host pair and run. Do not revive it if a
                // later snapshot moves away from that pair and then happens to repeat it.
                if (_hostMedical.TryGetValue(owner, out HostMedicalRow observed)
                    && (recovered || observed.Sender != sender || observed.Generation != generation || !MedicalPairMatches(incoming, observed.Kinds)))
                    _hostMedical.Remove(owner);
                existing.HostSnapshot = incoming;
                existing.HostGeneration = generation;
                existing.HostSnapshotSender = sender;
                existing.HasHost = true;
            }
            else
            {
                existing.PeerSnapshot = incoming;
                existing.PeerGeneration = generation;
                existing.HasPeer = true;
            }
            existing.Snapshot = Compose(existing);
            _rows[owner] = existing;
            RevalidateKinds(owner);
            if (fromHost) RevalidateLegacySupply(owner, sender, generation, recovered, incoming);
            ObserveSquadTotal(incoming, generation, fromHost, recovered);
            return true;
        }

        var row = new Row();
        if (fromHost)
        {
            row.HostSnapshot = incoming;
            row.HostGeneration = generation;
            row.HostSnapshotSender = sender;
            row.HasHost = true;
        }
        else
        {
            row.PeerSnapshot = incoming;
            row.PeerGeneration = generation;
            row.HasPeer = true;
        }
        row.Snapshot = Compose(row);
        _rows[owner] = row;
        RevalidateKinds(owner);
        if (fromHost) RevalidateLegacySupply(owner, sender, generation, recovered, incoming);
        ObserveSquadTotal(incoming, generation, fromHost, recovered);
        return true;
    }

    // Side-effect-free: asks the owning exchange's explicit handshake view whether this sender's note
    // exists and belongs to a different local run.
    private bool IsStaleSameNumber(ulong sender, out uint highest, out uint senderEpoch, out uint currentEpoch)
    {
        highest = 0U; senderEpoch = 0U; currentEpoch = 0U;
        if (_context == null || sender == 0UL) return false;
        currentEpoch = _context.Epoch;
        if (currentEpoch == 0U) return false;
        if (!_context.TrySenderNote(sender, out highest, out senderEpoch)) return false;
        return senderEpoch != currentEpoch;
    }

    private bool StoreLegacySupplyEvidence(ulong owner, uint generation, in SyncSnapshot snapshot, ulong sender)
    {
        if (_context == null || sender == 0UL || sender != owner || snapshot.Owner != owner) return false;
        if (_context.Authority(out ulong host, out uint hostRun) != SnapshotAuthority.RemoteHost) return false;
        if (host == 0UL || hostRun == 0U || host == owner) return false;
        if (!TryHostRowPair(owner, host, hostRun, out SyncSnapshot hostRow)) return false;
        if (hostRow.SelfSupplyUses == 0U || snapshot.SelfSupplyUses != hostRow.SelfSupplyUses
            || snapshot.SelfAmmoUses != hostRow.SelfAmmoUses) return false;
        _legacySupply[owner] = new LegacySupplyEvidence
        {
            Total = snapshot.SelfSupplyUses, Ammo = snapshot.SelfAmmoUses,
            SenderGeneration = generation, Host = host, HostRun = hostRun,
        };
        return true;
    }

    private bool TryHostRowPair(ulong owner, ulong host, uint hostRun, out SyncSnapshot hostRow)
    {
        hostRow = default;
        if (owner == 0UL || host == 0UL || hostRun == 0U || !_rows.TryGetValue(owner, out Row row)) return false;
        if (!row.HasHost || row.HostSnapshotSender != host || row.HostGeneration != hostRun) return false;
        if (row.HostSnapshot.Owner != owner) return false;
        hostRow = row.HostSnapshot;
        return true;
    }

    private bool TryTrustedPair(ulong owner, out uint total, out uint ammo)
    {
        total = 0U; ammo = 0U;
        if (!_rows.TryGetValue(owner, out Row row)) return false;
        SyncSnapshot effective = row.Snapshot;
        if (effective.Owner != owner || effective.SelfSupplyUses == 0U) return false;
        total = effective.SelfSupplyUses; ammo = effective.SelfAmmoUses;
        return true;
    }

    // The effective pair moved on: a split describing the old pair is retired rather than left to block
    // or be paired with the new one.
    private void RevalidateKinds(ulong owner)
    {
        if (_context == null || !_kinds.TryGetValue(owner, out SupplyKindsRow held) || !held.Has) return;
        if (!TryTrustedPair(owner, out uint total, out uint ammo)) return;
        if (held.Block.Total != total || held.Block.Ammo != ammo)
        {
            _kinds.Remove(owner);
            RetireKinds(owner, held);
        }
    }

    private RetiredOwner RetiredOwnerFor(ulong owner, uint epoch, bool create)
    {
        if (owner == 0UL || epoch == 0U) return null;
        if (_retired.TryGetValue(owner, out RetiredOwner existing))
        {
            AdvanceRetired(existing, epoch);
            return existing;
        }
        if (!create) return null;
        if (_retired.Count >= RetiredOwnerLimit)
        {
            PruneRetiredOwners(epoch);
            if (_retired.Count >= RetiredOwnerLimit)
            {
                ulong victim = 0UL; uint victimEpoch = uint.MaxValue; bool found = false;
                foreach (KeyValuePair<ulong, RetiredOwner> pair in _retired)
                {
                    if (!found || pair.Value.Epoch < victimEpoch)
                    {
                        found = true; victim = pair.Key; victimEpoch = pair.Value.Epoch;
                    }
                }
                if (found) _retired.Remove(victim);
            }
        }
        var created = new RetiredOwner { Epoch = epoch };
        _retired[owner] = created;
        return created;
    }

    private static void AdvanceRetired(RetiredOwner bucket, uint epoch)
    {
        if (bucket == null || bucket.Epoch == epoch) return;
        if (bucket.Epoch != 0U && epoch == unchecked(bucket.Epoch + 1U))
        {
            bucket.PreviousEpoch = bucket.Epoch;
            bucket.Previous = bucket.Current;
            bucket.PreviousOverflow = bucket.CurrentOverflow;
        }
        else
        {
            bucket.PreviousEpoch = 0U;
            bucket.Previous = new Dictionary<(uint Total, uint Ammo), RetiredKinds>();
            bucket.PreviousOverflow = false;
        }
        bucket.Epoch = epoch;
        bucket.Current = new Dictionary<(uint Total, uint Ammo), RetiredKinds>();
        bucket.CurrentOverflow = false;
    }

    private void PruneRetiredOwners(uint epoch)
    {
        if (_retired.Count == 0 || epoch == 0U) return;
        var drop = new List<ulong>();
        foreach (KeyValuePair<ulong, RetiredOwner> pair in _retired)
        {
            AdvanceRetired(pair.Value, epoch);
            if (pair.Value.Current.Count == 0 && pair.Value.Previous.Count == 0
                && !pair.Value.CurrentOverflow && !pair.Value.PreviousOverflow)
                drop.Add(pair.Key);
        }
        for (int index = 0; index < drop.Count; index++) _retired.Remove(drop[index]);
    }

    private void RetireKinds(ulong owner, in SupplyKindsRow held)
    {
        if (_context == null || !held.Has || held.Block.Owner != owner || held.Block.Total == 0U) return;
        RetiredOwner bucket = RetiredOwnerFor(owner, _context.Epoch, true);
        if (bucket == null) return;
        var key = (held.Block.Total, held.Block.Ammo);
        if (!bucket.Current.TryGetValue(key, out RetiredKinds prior))
        {
            if (bucket.Current.Count >= RetiredPairsPerOwnerEpoch)
            {
                // Keep the failure observable for this owner only; silent eviction would reopen replay.
                bucket.CurrentOverflow = true;
                return;
            }
        }
        bucket.Current[key] = new RetiredKinds
        {
            Tool = held.Block.Tool, Medical = held.Block.Medical, Ambiguous = prior.Ambiguous,
        };
    }

    private bool RetiredConflict(ulong owner, uint total, uint ammo, uint tool, uint medical)
    {
        if (_context == null) return false;
        uint epoch = _context.Epoch;
        if (epoch == 0U || !_retired.TryGetValue(owner, out RetiredOwner bucket)) return false;
        AdvanceRetired(bucket, epoch);
        if (bucket.CurrentOverflow || bucket.PreviousOverflow) return true;
        var key = (total, ammo);
        if (bucket.Current.TryGetValue(key, out RetiredKinds current))
        {
            if (current.Ambiguous) return true;
            if (current.Tool == tool && current.Medical == medical) return false;
            current.Ambiguous = true;
            bucket.Current[key] = current;
            return true;
        }
        if (bucket.Previous.TryGetValue(key, out RetiredKinds previous))
        {
            if (previous.Ambiguous) return true;
            if (previous.Tool == tool && previous.Medical == medical) return false;
            previous.Ambiguous = true;
            bucket.Previous[key] = previous;
            return true;
        }
        return false;
    }

    private void RevalidateLegacySupply(ulong owner, ulong sender, uint generation, bool recovered, in SyncSnapshot hostRow)
    {
        if (!_legacySupply.TryGetValue(owner, out LegacySupplyEvidence evidence)) return;
        if (recovered || evidence.Host != sender || evidence.HostRun != generation
            || evidence.Total != hostRow.SelfSupplyUses || evidence.Ammo != hostRow.SelfAmmoUses)
            _legacySupply.Remove(owner);
    }

    private static SyncSnapshot Compose(in Row row)
    {
        if (row.HasHost && row.HasPeer)
            return SyncProtocol.Combine(row.HostSnapshot, true, row.PeerSnapshot, false);
        return row.HasHost ? row.HostSnapshot : row.PeerSnapshot;
    }

    public bool TryGet(ulong owner, out SyncSnapshot snapshot)
    {
        if (_rows.TryGetValue(owner, out Row row)) { snapshot = row.Snapshot; return true; }
        snapshot = default;
        return false;
    }

    // 1.19.80 (W4): one source's own copy at exactly that run counter, or nothing. A merged row says which fields won
    // a fold, not which machine stated the row, so "this machine holds a row for that player" (`TryGet` / `Has`) cannot
    // answer "the player's own machine sent this row in this run": a caller that needs that asks for the source's
    // side and the generation together. `fromHost` is the same bit `Store` filed the row under (`OnSnapshot`'s
    // `fromHost`: the roster's host, or the sender this roster names as host for its own rows).
    public bool TryGetFrom(ulong owner, bool fromHost, uint generation, out SyncSnapshot snapshot)
    {
        snapshot = default;
        if (owner == 0UL || !_rows.TryGetValue(owner, out Row row)) return false;
        if (fromHost)
        {
            if (!row.HasHost || row.HostGeneration != generation) return false;
            snapshot = row.HostSnapshot;
            return true;
        }
        if (!row.HasPeer || row.PeerGeneration != generation) return false;
        snapshot = row.PeerSnapshot;
        return true;
    }

    // The current host's own copy for one owner at exactly that host run and sender.
    internal bool TryGetHost(ulong owner, ulong sender, uint generation, out SyncSnapshot snapshot)
    {
        snapshot = default;
        if (owner == 0UL || sender == 0UL || !_rows.TryGetValue(owner, out Row row)) return false;
        if (!row.HasHost || row.HostGeneration != generation || row.HostSnapshotSender != sender) return false;
        snapshot = row.HostSnapshot;
        return true;
    }

    // The newest squad total a host has described, if one has, and whether that total covers the whole
    // squad or only the rows the host could measure. The second answer is what lets every share built on
    // the figure be printed as an estimate instead of being mistaken for the squad's measurement.
    public bool TryGetSquadTotal(out double total) => TryGetSquadTotal(out total, out _);

    public bool TryGetSquadTotal(out double total, out bool partial)
    {
        total = _squadTotal;
        partial = _squadPartial;
        return _hasSquadTotal;
    }

    // Only a host can add up a squad, so only a host row may move this figure. An older run counter is
    // a straggler and never replaces a newer total; a restart (recovered) resets the counter and is
    // therefore taken as newer than whatever the previous run left behind.
    private void ObserveSquadTotal(in SyncSnapshot snapshot, uint generation, bool fromHost, bool recovered)
    {
        if (!fromHost || !snapshot.Has(SyncFlags.SquadDamageKnown)) return;
        if (_hasSquadTotal && !recovered && !SyncProtocol.IsNewerOrSame(generation, _squadGeneration)) return;
        _squadTotal = snapshot.SquadEnemyDamage;
        _squadPartial = snapshot.Has(SyncFlags.SquadDamagePartial);
        _squadGeneration = generation;
        _hasSquadTotal = true;
    }
    // 1.19.34: the pack kinds a row's owner sent beside its snapshot, kept per owner with the run counter it came from.
    // They are never merged with another source: only the machine that owns the backpack counts these, so there is
    // exactly one owner per row, and a straggler from an older run is refused exactly like a row would be.
    //
    // 1.19.35: there are two senders after all, and they are not equals. A client that is not connected to another client can still
    // be told that client's split by the host, which relays the block it observed as that player's receiver (review C2); the owner's
    // own block, when it arrives, is the authority and replaces a relayed one whatever the counters say, because the two counters
    // belong to two different machines. `FromOwner` is what keeps them apart.
    //
    // 1.19.35 fix: *which* cached row a block describes is a second, separate question, and `FromOwner` cannot answer it. The two
    // slots of a row are the two senders of a row - the host's copy and the player's own machine - and `Store` decides which one a
    // packet goes to from the sender's `fromHost` bit alone. An owner that happens to *be* the host therefore writes its row into
    // the host slot, and its own split has to fill in that same row instead of the empty peer slot beside it. `HostSlot` carries
    // that bit: it is the sender's `fromHost`, recorded beside the block exactly as `Store` recorded it beside the row.
    private struct SupplyKindsRow
    {
        public SyncProtocol.SupplyKinds Block;
        public uint Generation;
        public bool Has;
        public bool FromOwner;
        // The slot the block's own sender writes its rows to (`Store`'s `fromHost`), not the slot the owner's rows would go to if
        // the owner were someone else. A relayed block comes from the host and describes the host's copy; an owner's own block
        // comes from the owner's machine and describes that machine's copy - the host's, when the owner is the host.
        public bool HostSlot;
        // A same-number historical owner split bound to the current host row, not to its own run's slot.
        public bool BoundToHost;
        public uint SenderGeneration;
        public ulong Host;
        public uint HostRun;
    }
    private readonly Dictionary<ulong, SupplyKindsRow> _kinds = new Dictionary<ulong, SupplyKindsRow>();

    public bool StoreSupplyKinds(ulong owner, uint generation, in SyncProtocol.SupplyKinds kinds, bool recovered,
        bool fromOwner = true, bool senderIsHost = false)
    {
        if (owner == 0UL || !kinds.IsUsable) return false;
        if (_context != null && fromOwner && !senderIsHost
            && IsStaleSameNumber(owner, out uint highest, out uint senderEpoch, out uint currentEpoch))
        {
            // A same-number restart from an earlier run is not a normal peer split: it may only fill the
            // pair the current host confirmed, backed by that run's independent supply evidence, never
            // overwrite a confirmed same-pair split, and never replay a contradictory old one.
            if (senderEpoch == 0U || senderEpoch != unchecked(currentEpoch - 1U) || highest != generation) return false;
            if (_context.Authority(out ulong host, out uint hostRun) != SnapshotAuthority.RemoteHost
                || host == 0UL || hostRun == 0U || host == owner) return false;
            if (!TryHostRowPair(owner, host, hostRun, out SyncSnapshot hostRow)) return false;
            if (hostRow.SelfSupplyUses != kinds.Total || hostRow.SelfAmmoUses != kinds.Ammo) return false;
            if (!_legacySupply.TryGetValue(owner, out LegacySupplyEvidence evidence)
                || evidence.Host != host || evidence.HostRun != hostRun
                || evidence.Total != kinds.Total || evidence.Ammo != kinds.Ammo) return false;
            if (RetiredConflict(owner, kinds.Total, kinds.Ammo, kinds.Tool, kinds.Medical)) return false;
            _kinds.TryGetValue(owner, out SupplyKindsRow held);
            if (held.Has && held.Block.Total == kinds.Total && held.Block.Ammo == kinds.Ammo
                && (held.Block.Tool != kinds.Tool || held.Block.Medical != kinds.Medical))
                return false;
            if (held.Has && held.BoundToHost && !recovered
                && !SyncProtocol.IsNewerOrSame(generation, held.SenderGeneration)) return false;
            if (held.Has) RetireKinds(owner, held);
            _kinds[owner] = new SupplyKindsRow
            {
                Block = kinds, Generation = hostRun, Has = true, FromOwner = true, HostSlot = true,
                BoundToHost = true, SenderGeneration = generation, Host = host, HostRun = hostRun,
            };
            return true;
        }
        if (_kinds.TryGetValue(owner, out SupplyKindsRow existing) && existing.Has)
        {
            // A confirmed same-pair owner split cannot be overwritten by a contradictory candidate.
            if (_context != null && existing.FromOwner && existing.Block.Total == kinds.Total && existing.Block.Ammo == kinds.Ammo
                && (existing.Block.Tool != kinds.Tool || existing.Block.Medical != kinds.Medical))
                return false;
            // The machine that counted the packs answers for them: its block replaces a relayed one unconditionally.
            if (fromOwner && !existing.FromOwner)
            {
                _kinds[owner] = new SupplyKindsRow { Block = kinds, Generation = generation, Has = true, FromOwner = true, HostSlot = senderIsHost };
                return true;
            }
            // A relay never displaces the owner's own block; and within one sender the run counter still has to be new enough.
            if (existing.FromOwner && !fromOwner) return false;
            if (!recovered && !SyncProtocol.IsNewerOrSame(generation, existing.Generation)) return false;
        }
        _kinds[owner] = new SupplyKindsRow { Block = kinds, Generation = generation, Has = true, FromOwner = fromOwner, HostSlot = senderIsHost };
        return true;
    }

    private static bool MedicalPairMatches(in SyncSnapshot row, in SyncProtocol.SupplyKinds kinds)
        => row.Owner == kinds.Owner && row.SelfSupplyUses == kinds.Total && row.SelfAmmoUses == kinds.Ammo;

    // Called only after SquadExchange has verified the actual current roster host and its run fence.
    // No pending guesses: an out-of-order block can be repeated on the next normal snapshot cadence.
    internal bool StoreHostMedicalKinds(ulong sender, ulong owner, uint generation, in SyncProtocol.SupplyKinds kinds)
    {
        if (sender == 0UL || owner == 0UL || generation == 0U || kinds.Owner != owner || !kinds.IsUsable
            || kinds.Medical > MedicalReceipt.MaxCount || !_rows.TryGetValue(owner, out Row row)
            || !row.HasHost || row.HostSnapshotSender != sender || row.HostGeneration != generation
            || !MedicalPairMatches(row.HostSnapshot, kinds)) return false;
        var conflictKey = (sender, owner, generation);
        if (_hostMedicalConflictSaturated || _hostMedicalConflicts.Contains(conflictKey)) return false;
        if (_hostMedical.TryGetValue(owner, out HostMedicalRow prior) && prior.Generation == generation && prior.Sender == sender
            && prior.Kinds.Total == kinds.Total && prior.Kinds.Ammo == kinds.Ammo
            && prior.Kinds.Medical != kinds.Medical)
        {
            _hostMedical.Remove(owner);
            if (_hostMedicalConflicts.Count < HostMedicalConflictLimit) _hostMedicalConflicts.Add(conflictKey);
            else
            {
                // Unbounded seat churn cannot grow tombstones or evict an unresolved contradiction.
                // Saturation fails closed for ALL host observations until the next genuine scope.
                _hostMedicalConflictSaturated = true;
                _hostMedical.Clear();
            }
            return false;
        }
        _hostMedical[owner] = new HostMedicalRow { Kinds = kinds, Generation = generation, Sender = sender };
        return kinds.Medical > 0;
    }

    public void ClearHostMedicalObservations() => ClearHostMedicalObservations(true);

    internal void ClearHostMedicalObservations(bool resetConflicts)
    {
        _hostMedical.Clear();
        if (!resetConflicts) return;
        _hostMedicalConflicts.Clear();
        _hostMedicalConflictSaturated = false;
    }

    internal long HostMedicalLowerBound(ulong sender, ulong owner, uint generation)
    {
        if (sender == 0UL || generation == 0U || _hostMedicalConflictSaturated
            || _hostMedicalConflicts.Contains((sender, owner, generation))
            || !_hostMedical.TryGetValue(owner, out HostMedicalRow observed)
            || observed.Sender != sender || observed.Generation != generation
            || !_rows.TryGetValue(owner, out Row row) || !row.HasHost || row.HostSnapshotSender != sender
            || row.HostGeneration != generation || !MedicalPairMatches(row.HostSnapshot, observed.Kinds)) return 0;
        return observed.Kinds.Medical;
    }

    public bool TryGetSupplyKinds(ulong owner, out SyncProtocol.SupplyKinds kinds)
    {
        kinds = default;
        if (owner == 0UL || !_kinds.TryGetValue(owner, out SupplyKindsRow row) || !row.Has) return false;
        if (_context != null)
        {
            SnapshotAuthority authority = _context.Authority(out ulong host, out uint hostRun);
            if (authority == SnapshotAuthority.Unknown) return false;
            if (!TryTrustedPair(owner, out uint total, out uint ammo)) return false;
            if (row.Block.Total != total || row.Block.Ammo != ammo)
            {
                // The effective pair moved on: the old split no longer describes the row and must not block
                // a fresh one; it is retired rather than kept beside the new pair.
                _kinds.Remove(owner);
                RetireKinds(owner, row);
                return false;
            }
            if (row.BoundToHost && (authority != SnapshotAuthority.RemoteHost || row.Host != host || row.HostRun != hostRun))
            {
                _kinds.Remove(owner);
                RetireKinds(owner, row);
                return false;
            }
        }
        kinds = row.Block;
        return true;
    }

    // 1.19.35: the split may only fill in a row it describes. The block carries the run counter of the machine that sent it, and
    // the row carries the counter of the source it came from, so the two have to be the *same* run: a block left over from the
    // previous expedition could otherwise attach itself to a new row that happens to hold the same total/ammo pair and print
    // kinds that run never had (review C4). Comparing against the old block's counter - all `StoreSupplyKinds` did - cannot see
    // that, because the row is a different object.
    //
    // The slot is the one `Store` wrote the block's own sender's rows to (`HostSlot`), never inferred a second time here. 1.19.35
    // fix: this method used to read `FromOwner` as if it answered that question, so a split sent by an owner that is also the host
    // was looked for in the peer slot the owner's row was never written to, and that row printed `?` for kinds it had counted.
    // The other side is tried only when the sender's own side holds nothing for that run - and never both, so a row that answers
    // on either side is still counted once.
    public bool TryApplySupplyKinds(ulong owner, ImpactCounters impact, bool own)
    {
        if (owner == 0UL || impact == null) return false;
        if (!_kinds.TryGetValue(owner, out SupplyKindsRow kinds) || !kinds.Has) return false;
        if (_context != null && kinds.BoundToHost)
        {
            if (_context.Authority(out ulong host, out uint hostRun) != SnapshotAuthority.RemoteHost
                || kinds.Host != host || kinds.HostRun != hostRun) return false;
        }
        if (!_rows.TryGetValue(owner, out Row row)) return false;
        if (TryApplyToSlot(row, kinds, kinds.HostSlot, impact, own)) return true;
        return TryApplyToSlot(row, kinds, !kinds.HostSlot, impact, own);
    }

    // One side, and only one: the slot has to hold a row from the block's own run, and `ApplySupplyKinds` then refuses unless that
    // row's total/ammo pair is exactly the pair the block splits. The caller stops at the first side that answers, so a pair both
    // sides happen to hold cannot be split twice.
    private static bool TryApplyToSlot(in Row row, in SupplyKindsRow kinds, bool hostSlot, ImpactCounters impact, bool own)
    {
        uint rowGeneration = hostSlot ? row.HostGeneration : row.PeerGeneration;
        bool rowHeld = hostSlot ? row.HasHost : row.HasPeer;
        if (!rowHeld || rowGeneration != kinds.Generation) return false;
        return SyncProtocol.ApplySupplyKinds(impact, kinds.Block, own);
    }

    public void Remove(ulong owner)
    {
        if (owner == 0UL) return;
        _rows.Remove(owner);
        _kinds.Remove(owner);
        _hostMedical.Remove(owner);
        _legacySupply.Remove(owner);
        _retired.Remove(owner);
    }
    public void Clear() => Clear(false);
    internal void Clear(bool preserveMedicalConflicts)
    {
        if (_context != null)
        {
            uint epoch = _context.Epoch;
            PruneRetiredOwners(epoch);
            foreach (KeyValuePair<ulong, SupplyKindsRow> pair in _kinds) RetireKinds(pair.Key, pair.Value);
        }
        _rows.Clear(); _kinds.Clear(); _legacySupply.Clear();
        ClearHostMedicalObservations(!preserveMedicalConflicts);
        _hasSquadTotal = false; _squadTotal = 0; _squadPartial = false; _squadGeneration = 0;
    }
    public IEnumerable<ulong> Owners { get { foreach (ulong owner in _rows.Keys) yield return owner; } }
}

// Connection only: SquadExchange's field initializer constructs its cache with the public default
// signature, so this partial part supplies the explicit, side-effect-free handshake/run view there.
internal sealed partial class SquadExchange
{
    public SquadExchange()
    {
        Cache = new SnapshotCache(new CacheContext(this));
    }

    private sealed class CacheContext : ISnapshotCacheContext
    {
        private readonly SquadExchange _owner;
        public CacheContext(SquadExchange owner) { _owner = owner; }
        public uint Epoch => _owner._generation;
        public bool TrySenderNote(ulong sender, out uint highest, out uint epoch)
            => _owner.Handshake.TryNote(sender, out highest, out epoch);
        public SnapshotAuthority Authority(out ulong host, out uint hostRun)
        {
            host = 0UL; hostRun = 0U;
            if (_owner._localIsMaster) return SnapshotAuthority.LocalHost;
            ulong master = _owner._master;
            if (master == 0UL || master == PlaceholderAuthority) return SnapshotAuthority.Unknown;
            uint run = _owner.Handshake.GenerationOf(master);
            if (run == 0U) return SnapshotAuthority.Unknown;
            host = master; hostRun = run;
            return SnapshotAuthority.RemoteHost;
        }
    }
}
