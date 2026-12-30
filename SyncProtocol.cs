using System;
using System.Runtime.InteropServices;
using System.Text;

namespace HawChow.GTFOCombatPanel;

// Which figures a snapshot carries, and which of them are estimates rather than observations. The
// flags travel with the numbers so a client prints exactly the same "~" and "—" the host would.
[Flags]
public enum SyncFlags : uint
{
    None = 0,
    EnemyDamageObserved = 1u << 0,
    EnemyDamageEstimated = 1u << 1,
    FriendlyFireObserved = 1u << 2,
    FriendlyFireEstimated = 1u << 3,
    AccuracyObserved = 1u << 4,
    AccuracyEstimated = 1u << 5,
    SquadDamageKnown = 1u << 6,
    StatisticsAvailable = 1u << 7,
    SupportRole = 1u << 8,
    ScanEstimated = 1u << 9,
    LoneSurvivorPresent = 1u << 10,
    PrimaryPresent = 1u << 11,
    PrimaryAccuracyObserved = 1u << 12,
    PrimaryAccuracyEstimated = 1u << 13,
    PrimaryDamageObserved = 1u << 14,
    PrimaryDamageEstimated = 1u << 15,
    PrimaryFriendlyFireObserved = 1u << 16,
    PrimaryFriendlyFireEstimated = 1u << 17,
    SpecialPresent = 1u << 18,
    SpecialAccuracyObserved = 1u << 19,
    SpecialAccuracyEstimated = 1u << 20,
    SpecialDamageObserved = 1u << 21,
    SpecialDamageEstimated = 1u << 22,
    SpecialFriendlyFireObserved = 1u << 23,
    SpecialFriendlyFireEstimated = 1u << 24,
    ClassPresent = 1u << 25,
    MeleePresent = 1u << 26,
    MeleeDamageObserved = 1u << 27,
    MeleeDamageEstimated = 1u << 28,
    MeleeKillsObserved = 1u << 29,
    ScoutKillsObserved = 1u << 30,
    // The squad total in this row adds up the rows *that host* could measure, which is not necessarily the
    // whole squad: a host that has no row for a slotted player, or a lobby whose host runs no mod at all,
    // sums only what it can see. The flag says so, so a receiving machine can print every share built on
    // that denominator as an estimate instead of as a measurement. Absent (the default) the total is the
    // whole squad as the sending host counted it.
    SquadDamagePartial = 1u << 31,
}
// The flags word is full: every bit of `SyncFlags` is spoken for, and a snapshot that needs a new one gets
// a second word rather than a renumbering. Only the two below are in it so far.
public enum SyncFlags2 : uint
{
    // The Scout row's damage, which only the machine that dealt the blow can count.
    ScoutDamageObserved = 1u << 0,
    ScoutDamageEstimated = 1u << 1,
    // 1.19.78: the scan count in this row is a *measurement* - the machine that wrote it read the holder's own scanner
    // cooldown, so the figure is exact, a zero in it is a counted zero, and nothing this machine estimated may stand
    // in its place. The bit is the only thing that may set `ImpactCounters.ScanUsesKnown` from a packet; a machine
    // that never read that cooldown cannot set it, and the exchange strips the bit from every row a host relays for
    // somebody else, so the second and third copies of one measurement can never claim to be measurements themselves.
    // A row without the bit keeps the released meaning of `ScanUses`: a figure somebody reported, never a proof.
    ScanUsesMeasured = 1u << 2,
}
// Everything a peer cannot work out on its own, as a struct a network serializer can copy field by
// field. Every member is a primitive: no strings, no collections, no game types. Names travel as
// packed UTF-8 words, so the whole file is exercised by the smoke suite without Unity.
public struct SyncSnapshot
{
    public const int NameWords = 6;                       // 24 UTF-8 bytes per weapon name
    public const int NameCapacity = NameWords * 4;

    public ulong Owner;
    public uint Flags;
    public uint Shots, Hits, WeakHits;
    public float EnemyDamage, FriendlyFire, SquadEnemyDamage;
    public uint KillMinor, KillElite, KillBoss, KillMelee, KillScout, Stagger, Revives, Downs, LoneSurvivor, FriendlyFireDeaths;
    public uint SupplyUses, ScanUses, ScanFirstMarks, ScanMarks;
    public float SupplyEfficiencySum;
    public uint SentryShots, SentryHits, MineDeployments, MinePickups, MineTriggers, GlueShots, GlueHits, GluedEnemies;
    public float SentryDamage, MineDamage, MeleeEnemyDamage;

    public uint PrimaryGearCategory, PrimaryArchetypeId, PrimaryShots, PrimaryHits, PrimaryWeakHits;
    public float PrimaryEnemyDamage, PrimaryFriendlyFire;
    public uint PrimaryName0, PrimaryName1, PrimaryName2, PrimaryName3, PrimaryName4, PrimaryName5;

    public uint SpecialGearCategory, SpecialArchetypeId, SpecialShots, SpecialHits, SpecialWeakHits;
    public float SpecialEnemyDamage, SpecialFriendlyFire;
    public uint SpecialName0, SpecialName1, SpecialName2, SpecialName3, SpecialName4, SpecialName5;

    // The two rows that carry a name but no counters of their own: the board prints them beside the two
    // weapon rows, and a client cannot name another player's gear well enough to fill them.
    public uint ClassArchetypeId;
    public uint ClassName0, ClassName1, ClassName2, ClassName3, ClassName4, ClassName5;
    public uint MeleeArchetypeId;
    public uint MeleeName0, MeleeName1, MeleeName2, MeleeName3, MeleeName4, MeleeName5;

    // ---- v7: the pre-death state of every kill, the player's own supply consumption, and the health the
    // player actually lost. They are appended after the v6 members on purpose: every v6 field keeps its
    // offset, so the only thing that changed about the wire is the length, which the envelope states and
    // which the receiver now checks exactly (SquadPackets.Parse, SyncProtocol.Decode).
    //
    // Sleeping kills: a kill is worth more when the target was never woken, and only the machine that saw
    // the killing blow knows which state it was in. "Awake" is the plain kill counter above; the figures
    // here are the sleeping part of the same tier, never an addition to it.
    public uint SleepingMinorKills, SleepingEliteKills, SleepingBossKills, SleepingMeleeKills, SleepingScoutKills;
    // Kills whose pre-death state could not be observed at all. Kept as their own figures so a receiver
    // never has to guess: "could not tell" is not "awake", and it is not "sleeping" either.
    public uint UnknownStateMinorKills, UnknownStateEliteKills, UnknownStateBossKills, UnknownStateMeleeKills, UnknownStateScoutKills;
    // The player's own supply consumption: total uses it actually consumed, and how many of those were
    // ammo packs. Only the machine that owns the backpack counts them, so they travel with - and are
    // merged like - the supply pair, never with the host-measured tool counters.
    public uint SelfSupplyUses, SelfAmmoUses;
    // Cumulative health this player actually lost. A zero means "no loss reported", which never erases a
    // figure somebody did report; see SyncProtocol.CombineAmount.
    public float HealthLost;

    // ---- v8: the damage that went into Scouts, which is the third field of that row. Appended after the
    // v7 members together with a second flags word, so every earlier field keeps its offset and the old
    // word keeps every bit it had; only the length changed, and the receiver checks that exactly.
    public uint Flags2;
    public float ScoutEnemyDamage;

    public bool Has(SyncFlags flag) => (Flags & (uint)flag) != 0;
    public void Set(SyncFlags flag, bool on)
    {
        if (on) Flags |= (uint)flag; else Flags &= ~(uint)flag;
    }

    public bool Has2(SyncFlags2 flag) => (Flags2 & (uint)flag) != 0;
    public void Set2(SyncFlags2 flag, bool on)
    {
        if (on) Flags2 |= (uint)flag; else Flags2 &= ~(uint)flag;
    }

    public void SetPrimaryName(string name)
    {
        var words = new[] { PrimaryName0, PrimaryName1, PrimaryName2, PrimaryName3, PrimaryName4, PrimaryName5 };
        SyncProtocol.PackName(name, words);
        PrimaryName0 = words[0]; PrimaryName1 = words[1]; PrimaryName2 = words[2];
        PrimaryName3 = words[3]; PrimaryName4 = words[4]; PrimaryName5 = words[5];
    }
    public string GetPrimaryName() => SyncProtocol.UnpackName(
        new[] { PrimaryName0, PrimaryName1, PrimaryName2, PrimaryName3, PrimaryName4, PrimaryName5 });

    public void SetSpecialName(string name)
    {
        var words = new[] { SpecialName0, SpecialName1, SpecialName2, SpecialName3, SpecialName4, SpecialName5 };
        SyncProtocol.PackName(name, words);
        SpecialName0 = words[0]; SpecialName1 = words[1]; SpecialName2 = words[2];
        SpecialName3 = words[3]; SpecialName4 = words[4]; SpecialName5 = words[5];
    }
    public string GetSpecialName() => SyncProtocol.UnpackName(
        new[] { SpecialName0, SpecialName1, SpecialName2, SpecialName3, SpecialName4, SpecialName5 });

    public void SetClassName(string name)
    {
        var words = new[] { ClassName0, ClassName1, ClassName2, ClassName3, ClassName4, ClassName5 };
        SyncProtocol.PackName(name, words);
        ClassName0 = words[0]; ClassName1 = words[1]; ClassName2 = words[2];
        ClassName3 = words[3]; ClassName4 = words[4]; ClassName5 = words[5];
    }
    public string GetClassName() => SyncProtocol.UnpackName(
        new[] { ClassName0, ClassName1, ClassName2, ClassName3, ClassName4, ClassName5 });

    public void SetMeleeName(string name)
    {
        var words = new[] { MeleeName0, MeleeName1, MeleeName2, MeleeName3, MeleeName4, MeleeName5 };
        SyncProtocol.PackName(name, words);
        MeleeName0 = words[0]; MeleeName1 = words[1]; MeleeName2 = words[2];
        MeleeName3 = words[3]; MeleeName4 = words[4]; MeleeName5 = words[5];
    }
    public string GetMeleeName() => SyncProtocol.UnpackName(
        new[] { MeleeName0, MeleeName1, MeleeName2, MeleeName3, MeleeName4, MeleeName5 });
}

// Pure rules of the exchange: what goes on the wire, what lands on the receiving side, and when the
// two sides are allowed to talk at all. No Unity, no IL2CPP, so every branch here is unit tested.
public static class SyncProtocol
{
    // Bumped whenever the struct changes shape or the envelope's layout moves. Peers exchange it in the
    // hello so a mismatched pair of builds stays silent instead of decoding each other's fields.
    //
    // 7: the pre-death state of every kill (sleeping / unknown), this player's own supply consumption and
    // its cumulative health lost travel with the row, and a host whose squad total covers only the rows it
    // could measure says so. A v6 peer is therefore refused by name (`VersionMismatch`) rather than being
    // read with the wrong length: its body is 304 bytes where this build reads 352.
    // 8: the damage that went into Scouts travels with the row. A v7 peer is refused by name
    // (`VersionMismatch`) rather than read with the wrong length: its body is 352 bytes where this build
    // reads 360.
    public const uint Version = 8;
    // The two packet kinds the envelope carries. They live here (rather than in the Unity-facing transport)
    // so the headless framing tests and the runtime sender agree on them by construction.
    //
    // 1.19.34 adds a third kind instead of growing the snapshot. The snapshot's length is checked exactly by every
    // build that reads it, so a v8 member appended to it - or a version bump - would make every packet of this
    // build unreadable to a v8 peer, which is the one thing a mixed lobby may not lose: their damage and their
    // settlement rows. The kinds therefore travel beside the snapshot, in a packet a v8 peer consumes and ignores
    // (its parser answers `Unknown`, and `IsOurs` keeps it away from the game). A v8 peer's rows keep arriving
    // without kinds, and they print as unknown - never as a zero.
    public const ushort KindHello = 1;
    public const ushort KindSnapshot = 2;
    public const ushort KindSupplyKinds = 3;
    // 1.19.77: the medical receipt that rides beside a row, in the same compatible envelope (see
    // `SyncProtocol.MedicalReceipt`). A v8 peer reads the header, does not know the kind, answers `Unknown` and
    // consumes it - exactly what a 1.19.34 build does with the pack kinds above - so no existing packet changes
    // shape, meaning or version.
    public const ushort KindMedicalReceipt = 4;
    // 1.19.78: the host's estimate of how many scan rounds one player's confirmed Bio Tracker marks came in, sent
    // beside the row a client is already handed (`SyncProtocol.ScanRoundEstimate`). A peer that knows kinds 1-4 and
    // not this one reads the header, answers `Unknown` and consumes it, exactly as a v8 peer answers kind 3 and kind
    // 4 - so no row, pack kind, receipt or greeting of this build changes shape or meaning. Kind 4 is not reused: a
    // receipt counts medical packs this machine applied, while this message carries a grouping of marks only the host
    // that received the confirmations can have formed.
    public const ushort KindScanRoundEstimate = 5;
    // 1.19.80 (task E): one player's own penetration pair - the enemies its hitting pellets passed through, over the
    // pellets that hit at all - sent beside that player's own row. Kind 6 is not kind 5: a grouping counts scan rounds a
    // host formed for somebody else, while this pair is stated by the machine that owns the row and by no other. A peer
    // that knows kinds 1-5 and not this one reads the header, answers `Unknown` and consumes it, so no existing packet
    // changes shape, meaning or version.
    public const ushort KindPenetrationReport = 6;
    // 1.20 (supply evidence): one small self-checking report beside the rows (see `SupplyEvidence`). The sender is the
    // transport sender, never a payload field. Kind 7 changes no existing packet: a peer that knows kinds 1..6 reads
    // the header, answers `Unknown` and consumes it, so Version stays 8 and kinds 1..6 keep their length and meaning.
    public const ushort KindSupplyEvidence = 7;
    // The snapshot is all primitives, so it goes on the wire as the bytes it already is. Its size is
    // asserted in the smoke suite, and every packet carries that size as a length, so a build that added
    // a member can never be read as though it had not.
    public static int SnapshotSize => Marshal.SizeOf<SyncSnapshot>();

    public static byte[] Encode(in SyncSnapshot snapshot)
    {
        var bytes = new byte[SnapshotSize];
        var copy = snapshot;
        MemoryMarshal.Write(bytes, ref copy);
        return bytes;
    }

    // Exact, not "at least": the envelope declares how many bytes of body it carries, and a body that is
    // not exactly one snapshot is a build that disagrees about the struct. Reading a longer body would
    // silently decode whichever fields happen to be first; reading a shorter one is already refused. A
    // caller that holds a bigger buffer says how much of it is the packet (SquadNet.TryAccept does).
    public static bool Decode(byte[] buffer, int offset, int count, out SyncSnapshot snapshot)
    {
        snapshot = default;
        if (buffer == null || count != SnapshotSize || offset < 0 || buffer.Length - offset < SnapshotSize) return false;
        snapshot = MemoryMarshal.Read<SyncSnapshot>(new ReadOnlySpan<byte>(buffer, offset, SnapshotSize));
        return true;
    }

    // ---------------------------------------------------------------- 1.19.34: the pack kinds, beside the row

    // The three pack kinds as the machine that owns the backpack counted them. This travels beside the snapshot
    // rather than inside it, because the snapshot's length is checked exactly by every build that reads it - and a
    // v8 peer must keep reading this build's rows.
    //
    // The block is self-checking on purpose: `IsUsable` refuses a block whose parts do not add up to its total, and
    // that is the shape in which a kind would otherwise be fabricated from somebody else's arithmetic.
    public struct SupplyKinds
    {
        public ulong Owner;
        public uint Total, Ammo, Tool, Medical;

        public bool IsUsable
        {
            get
            {
                if (Owner == 0UL) return false;
                // 1.19.35: a block of zeros is not a measurement. "This player consumed no packs" is an absence of a split, and a
                // block that says it would mark every row it lands on as *observed* - after which a pair that grows later would be
                // read beside two zeros that were never counted (review C5). The block is refused at both ends instead.
                if (Total == 0) return false;
                if (Ammo > Total || Tool > Total || Medical > Total) return false;
                return (ulong)Ammo + Tool + Medical == Total;
            }
        }
    }

    public static int SupplyKindsSize => Marshal.SizeOf<SupplyKinds>();

    public static byte[] EncodeSupplyKinds(in SupplyKinds kinds)
    {
        var bytes = new byte[SupplyKindsSize];
        var copy = kinds;
        MemoryMarshal.Write(bytes, ref copy);
        return bytes;
    }

    // Exact length, and the block has to add up before it is handed on: a body that decodes into a block which does
    // not sum is a build that disagrees with itself, not a measurement to print.
    public static bool DecodeSupplyKinds(byte[] buffer, int offset, int count, out SupplyKinds kinds)
    {
        kinds = default;
        if (buffer == null || count != SupplyKindsSize || offset < 0 || buffer.Length - offset < SupplyKindsSize) return false;
        kinds = MemoryMarshal.Read<SupplyKinds>(buffer.AsSpan(offset, SupplyKindsSize));
        return kinds.IsUsable;
    }

    // The kinds this machine may claim for a row it owns. `false` when it never split them - a row restored from a
    // snapshot, or one that only ever carried the v8 pair - because a packet of zeros is a claim that there were no
    // packs of those kinds, and an absence is not a zero.
    public static bool TryCaptureSupplyKinds(CombatPlayer player, out SupplyKinds kinds)
    {
        kinds = default;
        if (player == null || player.Lookup == 0UL) return false;
        ImpactCounters impact = player.Impact;
        if (impact == null || !impact.SelfSupplyKindsKnown) return false;
        long total = impact.SelfSupplyUses, ammo = impact.SelfAmmoUses, tool = impact.SelfToolUses, medical = impact.SelfMedicalUses;
        if (total < 0 || ammo < 0 || tool < 0 || medical < 0) return false;
        if (total == 0) return false;                          // no packs, no split: an absence is never published as a block of zeros
        if (total != ammo + tool + medical) return false;      // a row that does not add up is never published
        kinds = new SupplyKinds { Owner = player.Lookup, Total = Clamp(total), Ammo = Clamp(ammo), Tool = Clamp(tool), Medical = Clamp(medical) };
        return kinds.IsUsable;
    }

    // Write the owner's block onto a row that already holds exactly that pair. An exact match only: the block may add
    // the split to figures this machine already shows, and may never replace them with a different count from another
    // sender - so `SelfSupplyUses == SelfAmmoUses + SelfToolUses + SelfMedicalUses` holds on every row this is applied
    // to, and a row whose pair came from somebody else stays unknown instead of being assembled from two sources.
    public static bool ApplySupplyKinds(ImpactCounters impact, in SupplyKinds kinds, bool own)
    {
        if (impact == null || own || !kinds.IsUsable) return false;
        if (kinds.Total != impact.SelfSupplyUses || kinds.Ammo != impact.SelfAmmoUses) return false;
        impact.SelfToolUses = kinds.Tool;
        impact.SelfMedicalUses = kinds.Medical;
        // A peer split describes its numbers, not whole-run coverage.
        impact.SelfMedicalComplete = false;
        impact.SelfSupplyKindsKnown = true;
        return true;
    }

    // ---------------------------------------------------------------- 1.19.77: the medical receipt, beside the row

    // The packs one player applied to another, as the machine that applied them counted them (`MedicalReceipt`). It
    // travels in its own packet of the same envelope for the same reason the pack kinds do: this build's rows are read
    // at an exact length by every build that speaks v8, so a member appended to `SyncSnapshot` (or a version bump)
    // would make every packet of this build unreadable to a v8 peer. A v8 peer consumes an unknown kind and ignores it
    // (`SquadPackets.Parse`).
    //
    // The block is self-checking exactly like `SupplyKinds`: a receipt of nobody, of its own giver, or of zero packs is
    // refused at both ends, because "no pack" is an absence and an absence is never sent as a measurement.
    public static int MedicalReceiptSize => Marshal.SizeOf<MedicalReceipt>();

    public static byte[] EncodeMedicalReceipt(in MedicalReceipt receipt)
    {
        var bytes = new byte[MedicalReceiptSize];
        var copy = receipt;
        MemoryMarshal.Write(bytes, ref copy);
        return bytes;
    }

    // Exact length, and the block has to be usable before it is handed on: a body that decodes into a receipt this
    // build would refuse is a build that disagrees with itself, not a measurement to print.
    public static bool DecodeMedicalReceipt(byte[] buffer, int offset, int count, out MedicalReceipt receipt)
    {
        receipt = default;
        if (buffer == null || count != MedicalReceiptSize || offset < 0 || buffer.Length - offset < MedicalReceiptSize) return false;
        receipt = MemoryMarshal.Read<MedicalReceipt>(buffer.AsSpan(offset, MedicalReceiptSize));
        return receipt.IsUsable;
    }

    // ---------------------------------------------------------------- 1.19.78: the host's scan-round estimate, beside the row

    // How many scan rounds one player's confirmed Bio Tracker marks came in, as the host that received those
    // confirmations grouped them (`ScanRoundEstimate`). It travels in its own packet of the same envelope for exactly
    // the reason the two kinds above do: this build's rows are read at an exact length, so a member appended to
    // `SyncSnapshot` - or a version bump - would make every packet of this build unreadable to a peer that speaks the
    // row format. A peer that does not know kind 5 consumes the packet and ignores it.
    //
    // The block is self-checking like the receipt: a block that names nobody, a seed powered by no round, or a round
    // count of zero is refused at both ends, because "no round" is an absence and an absence is never sent as a figure.
    public static int ScanRoundEstimateSize => Marshal.SizeOf<ScanRoundEstimate>();

    public static byte[] EncodeScanRoundEstimate(in ScanRoundEstimate estimate)
    {
        var bytes = new byte[ScanRoundEstimateSize];
        var copy = estimate;
        MemoryMarshal.Write(bytes, ref copy);
        return bytes;
    }

    // Exact length, and the block has to be usable before it is handed on: a body that decodes into an estimate this
    // build would refuse is a build that disagrees with itself, not a grouping to print.
    public static bool DecodeScanRoundEstimate(byte[] buffer, int offset, int count, out ScanRoundEstimate estimate)
    {
        estimate = default;
        if (buffer == null || count != ScanRoundEstimateSize || offset < 0 || buffer.Length - offset < ScanRoundEstimateSize) return false;
        estimate = MemoryMarshal.Read<ScanRoundEstimate>(buffer.AsSpan(offset, ScanRoundEstimateSize));
        return estimate.IsUsable;
    }

    // ---------------------------------------------------------------- 1.19.80: one player's own penetration pair

    // The enemies one player's hitting pellets passed through, over that player's pellets that hit at all, as that
    // player's own machine counted them (`PenetrationReport`). It travels in its own packet of this envelope for the
    // reason kinds 3, 4 and 5 do: this build's rows are read at an exact length, so a member appended to `SyncSnapshot` -
    // or a version bump - would make every packet of this build unreadable to a peer that speaks the row format.
    //
    // The block is self-checking, and the pair has an invariant the sending side already maintains: a pellet that hits
    // passes through one enemy or more, so there are never fewer enemies than hitting pellets. A body that names nobody,
    // carries no measurement, or breaks that invariant is refused at both ends - an absence is never sent as a figure.
    public static int PenetrationReportSize => Marshal.SizeOf<PenetrationReport>();

    public static byte[] EncodePenetrationReport(in PenetrationReport report)
    {
        var bytes = new byte[PenetrationReportSize];
        var copy = report;
        MemoryMarshal.Write(bytes, ref copy);
        return bytes;
    }

    // Exact length, and the block has to be usable before it is handed on: a body that decodes into a pair this build
    // would refuse is a build that disagrees with itself, not a ratio to print.
    public static bool DecodePenetrationReport(byte[] buffer, int offset, int count, out PenetrationReport report)
    {
        report = default;
        if (buffer == null || count != PenetrationReportSize || offset < 0 || buffer.Length - offset < PenetrationReportSize) return false;
        report = MemoryMarshal.Read<PenetrationReport>(buffer.AsSpan(offset, PenetrationReportSize));
        return report.IsUsable;
    }
    // ---------------------------------------------------------------- 1.20: supply evidence (kind 7)

    // One independent self-checking report beside the rows (see `SupplyEvidence`). Its own kind and length keep the v8
    // snapshot and kinds 1..6 byte-for-byte untouched: a peer that does not know kind 7 consumes it as `Unknown`.
    public static int SupplyEvidenceSize => Marshal.SizeOf<SupplyEvidence>();

    // Fixed 34-byte body written at explicit little-endian offsets so no struct alignment padding can reach the wire:
    // Owner@0, SenderRun@8, RecipientRun@12, Revision@16, Ammo@20, Tool@24, Medical@28, Known@32, Flags@33.
    public static byte[] EncodeSupplyEvidence(in SupplyEvidence evidence)
    {
        var bytes = new byte[SupplyEvidenceSize];
        WriteEvidenceU64(bytes, 0, evidence.Owner);
        WriteEvidenceU32(bytes, 8, evidence.SenderRun);
        WriteEvidenceU32(bytes, 12, evidence.RecipientRun);
        WriteEvidenceU32(bytes, 16, evidence.Revision);
        WriteEvidenceU32(bytes, 20, evidence.Ammo);
        WriteEvidenceU32(bytes, 24, evidence.Tool);
        WriteEvidenceU32(bytes, 28, evidence.Medical);
        bytes[32] = evidence.Known;
        bytes[33] = evidence.Flags;
        return bytes;
    }

    // Exact length, and the block has to be usable before it is handed on: a body that decodes into evidence this build
    // would refuse is a build that disagrees with itself, not a measurement to print.
    public static bool DecodeSupplyEvidence(byte[] buffer, int offset, int count, out SupplyEvidence evidence)
    {
        evidence = default;
        if (buffer == null || count != SupplyEvidenceSize || offset < 0 || buffer.Length - offset < SupplyEvidenceSize) return false;
        evidence = new SupplyEvidence
        {
            Owner = ReadEvidenceU64(buffer, offset),
            SenderRun = ReadEvidenceU32(buffer, offset + 8),
            RecipientRun = ReadEvidenceU32(buffer, offset + 12),
            Revision = ReadEvidenceU32(buffer, offset + 16),
            Ammo = ReadEvidenceU32(buffer, offset + 20),
            Tool = ReadEvidenceU32(buffer, offset + 24),
            Medical = ReadEvidenceU32(buffer, offset + 28),
            Known = buffer[offset + 32],
            Flags = buffer[offset + 33],
        };
        if (!evidence.IsUsable) { evidence = default; return false; }
        return true;
    }

    private static void WriteEvidenceU32(byte[] buffer, int at, uint value)
    {
        buffer[at] = (byte)value; buffer[at + 1] = (byte)(value >> 8);
        buffer[at + 2] = (byte)(value >> 16); buffer[at + 3] = (byte)(value >> 24);
    }

    private static void WriteEvidenceU64(byte[] buffer, int at, ulong value)
    {
        WriteEvidenceU32(buffer, at, (uint)value);
        WriteEvidenceU32(buffer, at + 4, (uint)(value >> 32));
    }

    private static uint ReadEvidenceU32(byte[] buffer, int at)
        => (uint)buffer[at] | (uint)buffer[at + 1] << 8 | (uint)buffer[at + 2] << 16 | (uint)buffer[at + 3] << 24;

    private static ulong ReadEvidenceU64(byte[] buffer, int at)
        => (ulong)ReadEvidenceU32(buffer, at) | (ulong)ReadEvidenceU32(buffer, at + 4) << 32;

    // ---------------------------------------------------------------- names

    public static void PackName(string name, uint[] words)
    {
        if (words == null) return;
        for (int i = 0; i < words.Length; i++) words[i] = 0;
        if (string.IsNullOrEmpty(name)) return;
        int capacity = words.Length * 4;
        var buffer = new byte[capacity];
        var chars = name.ToCharArray();
        int length = 0;
        int index = 0;
        while (index < chars.Length)
        {
            // A surrogate pair is one code point: take both halves or neither, never half of a pair.
            int take = index + 1 < chars.Length && char.IsHighSurrogate(chars[index]) && char.IsLowSurrogate(chars[index + 1]) ? 2 : 1;
            int size = Encoding.UTF8.GetByteCount(chars, index, take);
            if (length + size > capacity) break;
            length += Encoding.UTF8.GetBytes(chars, index, take, buffer, length);
            index += take;
        }
        for (int i = 0; i < length; i++) words[i / 4] |= (uint)buffer[i] << ((i % 4) * 8);
    }

    public static string UnpackName(uint[] words)
    {
        if (words == null || words.Length == 0) return string.Empty;
        var buffer = new byte[words.Length * 4];
        int length = 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            byte value = (byte)((words[i / 4] >> ((i % 4) * 8)) & 0xFF);
            if (value == 0) break;
            buffer[length++] = value;
        }
        return length == 0 ? string.Empty : Encoding.UTF8.GetString(buffer, 0, length);
    }

    // ---------------------------------------------------------------- capture

    // The slots that get their own weapon row on the board, passed in as plain ints so this file keeps
    // no reference to the game's enum.
    // `squadDamagePartial` says the total above covers only the rows this sender could measure. The
    // receiving side prints every share it builds on such a total as an estimate, so a host whose store is
    // missing a slotted player - a late joiner it has not tracked yet, a player whose row was pruned, or a
    // lobby whose host runs no mod at all - can never be mistaken for the whole squad's measurement.
    public static SyncSnapshot Capture(CombatPlayer player, int primarySlot, int specialSlot,
        int classSlot, int meleeSlot, double squadDamage, bool squadDamageKnown, bool squadDamagePartial = false)
    {
        var snap = new SyncSnapshot { Owner = player == null ? 0UL : player.Lookup };
        if (player == null) return snap;

        PlayerCombatStats total = player.Total;
        Capture(total, ref snap,
            SyncFlags.EnemyDamageObserved, SyncFlags.EnemyDamageEstimated,
            SyncFlags.FriendlyFireObserved, SyncFlags.FriendlyFireEstimated,
            SyncFlags.AccuracyObserved, SyncFlags.AccuracyEstimated);
        snap.EnemyDamage = (float)total.EnemyDamage;
        snap.FriendlyFire = (float)total.FriendlyFireDamage;
        snap.Shots = Clamp(total.ShotsFired);
        snap.Hits = Clamp(total.Hits);
        snap.WeakHits = Clamp(total.WeakspotHits);
        if (squadDamageKnown)
        {
            snap.SquadEnemyDamage = (float)squadDamage;
            snap.Set(SyncFlags.SquadDamageKnown, true);
            snap.Set(SyncFlags.SquadDamagePartial, squadDamagePartial);
        }
        snap.Set(SyncFlags.StatisticsAvailable, player.StatisticsAvailable);
        snap.Set(SyncFlags.SupportRole, player.SupportRole);

        ImpactCounters impact = player.Impact;
        snap.KillMinor = Clamp(impact.MinorKills);
        snap.KillElite = Clamp(impact.EliteKills);
        snap.KillBoss = Clamp(impact.BossKills);
        snap.KillMelee = Clamp(impact.MeleeKills);
        snap.KillScout = Clamp(impact.ScoutKills);
        snap.Set(SyncFlags.MeleeKillsObserved, impact.MeleeKillsObserved);
        snap.Set(SyncFlags.ScoutKillsObserved, impact.ScoutKillsObserved);
        snap.Stagger = Clamp(impact.Stagger);
        snap.Revives = Clamp(impact.Revives);
        snap.Downs = Clamp(impact.Downs);
        snap.LoneSurvivor = Clamp(impact.LoneSurvivor);
        snap.FriendlyFireDeaths = Clamp(impact.FriendlyFireDeaths);
        snap.SentryShots = Clamp(impact.SentryShots); snap.SentryHits = Clamp(impact.SentryHits);
        snap.SentryDamage = (float)impact.SentryDamage;
        snap.MineDeployments = Clamp(impact.MineDeployments); snap.MinePickups = Clamp(impact.MinePickups); snap.MineTriggers = Clamp(impact.MineTriggers);
        snap.MineDamage = (float)impact.MineDamage;
        snap.GlueShots = Clamp(impact.GlueShots); snap.GlueHits = Clamp(impact.GlueHits); snap.GluedEnemies = Clamp(impact.GluedEnemies);
        snap.SupplyUses = Clamp(impact.SupplyUses);
        snap.SupplyEfficiencySum = (float)impact.SupplyEfficiencySum;
        snap.ScanUses = Clamp(impact.ScanUses);
        snap.ScanFirstMarks = Clamp(impact.ScanFirstMarks);
        snap.ScanMarks = Clamp(impact.ScanMarks);
        // 1.19.78: the row states whether its scan count is a measurement this machine may trust. Only the machine
        // that read the holder's own cooldown sets it, and the exchange clears it on every row a host relays for
        // somebody else, so a copy of a measurement never arrives claiming to be one.
        snap.Set2(SyncFlags2.ScanUsesMeasured, impact.ScanUsesKnown);
        snap.Set(SyncFlags.ScanEstimated, impact.ScanEstimated);
        snap.Set(SyncFlags.LoneSurvivorPresent, true);
        // v7: the split of the kill counters above by the state the target was in before the killing blow,
        // this player's own supply consumption, and the health it actually lost.
        snap.SleepingMinorKills = Clamp(impact.SleepingMinorKills);
        snap.SleepingEliteKills = Clamp(impact.SleepingEliteKills);
        snap.SleepingBossKills = Clamp(impact.SleepingBossKills);
        snap.SleepingMeleeKills = Clamp(impact.SleepingMeleeKills);
        snap.SleepingScoutKills = Clamp(impact.SleepingScoutKills);
        snap.UnknownStateMinorKills = Clamp(impact.UnknownStateMinorKills);
        snap.UnknownStateEliteKills = Clamp(impact.UnknownStateEliteKills);
        snap.UnknownStateBossKills = Clamp(impact.UnknownStateBossKills);
        snap.UnknownStateMeleeKills = Clamp(impact.UnknownStateMeleeKills);
        snap.UnknownStateScoutKills = Clamp(impact.UnknownStateScoutKills);
        snap.SelfSupplyUses = Clamp(impact.SelfSupplyUses);
        snap.SelfAmmoUses = Clamp(impact.SelfAmmoUses);
        snap.HealthLost = PositiveFinite((float)impact.HealthLost);
        // The Scout row's damage. Zero is not a measurement here any more than it is for health lost, so the
        // observed flag is what carries "this machine counted it and the answer was nothing yet".
        snap.ScoutEnemyDamage = PositiveFinite((float)impact.ScoutDamage);
        snap.Set2(SyncFlags2.ScoutDamageObserved, impact.ScoutDamageObserved);
        snap.Set2(SyncFlags2.ScoutDamageEstimated, impact.ScoutDamageEstimated);

        WeaponCombatStats primary = SlotOf(player, primarySlot);
        if (primary != null)
        {
            snap.Set(SyncFlags.PrimaryPresent, true);
            snap.PrimaryArchetypeId = primary.ArchetypeId;
            snap.PrimaryGearCategory = primary.GearCategoryId;
            snap.PrimaryShots = Clamp(primary.Counters.ShotsFired);
            snap.PrimaryHits = Clamp(primary.Counters.Hits);
            snap.PrimaryWeakHits = Clamp(primary.Counters.WeakspotHits);
            snap.PrimaryEnemyDamage = (float)primary.Counters.EnemyDamage;
            snap.PrimaryFriendlyFire = (float)primary.Counters.FriendlyFireDamage;
            Capture(primary.Counters, ref snap,
                SyncFlags.PrimaryDamageObserved, SyncFlags.PrimaryDamageEstimated,
                SyncFlags.PrimaryFriendlyFireObserved, SyncFlags.PrimaryFriendlyFireEstimated,
                SyncFlags.PrimaryAccuracyObserved, SyncFlags.PrimaryAccuracyEstimated);
            snap.SetPrimaryName(primary.Name);
        }

        WeaponCombatStats special = SlotOf(player, specialSlot);
        if (special != null)
        {
            snap.Set(SyncFlags.SpecialPresent, true);
            snap.SpecialArchetypeId = special.ArchetypeId;
            snap.SpecialGearCategory = special.GearCategoryId;
            snap.SpecialShots = Clamp(special.Counters.ShotsFired);
            snap.SpecialHits = Clamp(special.Counters.Hits);
            snap.SpecialWeakHits = Clamp(special.Counters.WeakspotHits);
            snap.SpecialEnemyDamage = (float)special.Counters.EnemyDamage;
            snap.SpecialFriendlyFire = (float)special.Counters.FriendlyFireDamage;
            Capture(special.Counters, ref snap,
                SyncFlags.SpecialDamageObserved, SyncFlags.SpecialDamageEstimated,
                SyncFlags.SpecialFriendlyFireObserved, SyncFlags.SpecialFriendlyFireEstimated,
                SyncFlags.SpecialAccuracyObserved, SyncFlags.SpecialAccuracyEstimated);
            snap.SetSpecialName(special.Name);
        }

        WeaponCombatStats utility = SlotOf(player, classSlot);
        if (utility != null)
        {
            snap.Set(SyncFlags.ClassPresent, true);
            snap.ClassArchetypeId = utility.ArchetypeId;
            snap.SetClassName(utility.Name);
        }

        WeaponCombatStats melee = SlotOf(player, meleeSlot);
        if (melee != null)
        {
            snap.Set(SyncFlags.MeleePresent, true);
            snap.MeleeArchetypeId = melee.ArchetypeId;
            snap.SetMeleeName(melee.Name);
            snap.MeleeEnemyDamage = (float)melee.Counters.EnemyDamage;
            snap.Set(SyncFlags.MeleeDamageObserved, melee.Counters.EnemyDamageObserved);
            snap.Set(SyncFlags.MeleeDamageEstimated, melee.Counters.EnemyDamageEstimated);
        }

        return snap;
    }

    // ---------------------------------------------------------------- apply

    // Write a received snapshot onto the store. Every figure is restored, never added: the host's
    // snapshot is the whole truth about that player at that moment, and adding it to numbers this
    // machine happened to observe would double count the damage both of them saw.
    public static void Apply(CombatPlayer target, in SyncSnapshot snap, int primarySlot, int specialSlot, int classSlot, int meleeSlot)
    {
        if (target == null) return;

        PlayerCombatStats total = target.Total;
        Restore(total, snap.Shots, snap.Hits, snap.WeakHits,
            snap.Has(SyncFlags.AccuracyObserved), snap.Has(SyncFlags.AccuracyEstimated));
        Restore(total, snap.EnemyDamage,
            snap.Has(SyncFlags.EnemyDamageObserved), snap.Has(SyncFlags.EnemyDamageEstimated));
        RestoreFriendly(total, snap.FriendlyFire,
            snap.Has(SyncFlags.FriendlyFireObserved), snap.Has(SyncFlags.FriendlyFireEstimated));

        target.StatisticsAvailable = snap.Has(SyncFlags.StatisticsAvailable);
        target.SupportRole = snap.Has(SyncFlags.SupportRole);

        ImpactCounters impact = target.Impact;
        impact.MinorKills = snap.KillMinor;
        impact.EliteKills = snap.KillElite;
        impact.BossKills = snap.KillBoss;
        impact.MeleeKills = snap.KillMelee;
        impact.ScoutKills = snap.KillScout;
        impact.MeleeKillsObserved = snap.Has(SyncFlags.MeleeKillsObserved);
        impact.ScoutKillsObserved = snap.Has(SyncFlags.ScoutKillsObserved);
        impact.Stagger = snap.Stagger;
        impact.Revives = snap.Revives;
        impact.Downs = snap.Downs > int.MaxValue ? int.MaxValue : (int)snap.Downs;
        impact.LoneSurvivor = snap.LoneSurvivor > int.MaxValue ? int.MaxValue : (int)snap.LoneSurvivor;
        impact.FriendlyFireDeaths = snap.FriendlyFireDeaths > int.MaxValue ? int.MaxValue : (int)snap.FriendlyFireDeaths;
        impact.SentryShots = snap.SentryShots; impact.SentryHits = snap.SentryHits;
        impact.SentryDamage = PositiveFinite(snap.SentryDamage);
        impact.MineDeployments = snap.MineDeployments; impact.MinePickups = snap.MinePickups; impact.MineTriggers = snap.MineTriggers;
        impact.MineDamage = PositiveFinite(snap.MineDamage);
        impact.GlueShots = snap.GlueShots; impact.GlueHits = snap.GlueHits; impact.GluedEnemies = snap.GluedEnemies;
        impact.SupplyUses = snap.SupplyUses;
        impact.SupplyEfficiencySum = snap.SupplyEfficiencySum;
        // 1.19.41 + 1.19.78: a measured figure and the fact that it *is* measured travel as one statement, so they are
        // taken as one. `ScanUsesMeasured` is set only by the machine that read the holder's own cooldown, and a row that
        // carries it replaces whatever this row held - a counted zero included, and a figure smaller than the one already
        // there - because a measurement is exact and a reported count is not. A row without the bit never overwrites a
        // count this machine measured itself, so an older peer's window count, or an echo of this machine's own broadcast,
        // still cannot displace it. The marks travel either way: they are per-confirmation evidence, not a cooldown.
        bool measuredScan = snap.Has2(SyncFlags2.ScanUsesMeasured);
        // One side measured this count and this row has not: the boundary this release introduces, and the only place the
        // mark figures need anything beyond the released write below.
        bool measuredBoundary = measuredScan != impact.ScanUsesKnown;
        if (measuredScan || !impact.ScanUsesKnown)
        {
            impact.ScanUses = snap.ScanUses;
            impact.ScanEstimated = snap.Has(SyncFlags.ScanEstimated);
        }
        // A snapshot is the whole truth about the source it came from, and the first and cumulative marks are evidence of
        // their own: the machine that measured this count very often counted no marks at all, so at the measured boundary
        // the observed figures are kept rather than erased by the side that had nothing to say about them - in whichever
        // order the two descriptions arrive. Every other pair keeps writing the whole triple, as it always did.
        if (measuredBoundary)
        {
            impact.ScanFirstMarks = Peak(impact.ScanFirstMarks, snap.ScanFirstMarks);
            impact.ScanMarks = Peak(impact.ScanMarks, snap.ScanMarks);
        }
        else
        {
            impact.ScanFirstMarks = snap.ScanFirstMarks;
            impact.ScanMarks = snap.ScanMarks;
        }
        // The bit follows the figure that survived, never the other way round: it is set here only from a packet, and only
        // from the packet whose count this block just took.
        if (measuredScan) impact.ScanUsesKnown = true;
        // v7 fields, restored exactly like the counters above: a snapshot is the whole truth about that
        // player, so these are written, never added. "Could not tell" is restored as its own figure rather
        // than being folded into either the awake counters or the sleeping ones.
        impact.SleepingMinorKills = snap.SleepingMinorKills;
        impact.SleepingEliteKills = snap.SleepingEliteKills;
        impact.SleepingBossKills = snap.SleepingBossKills;
        impact.SleepingMeleeKills = snap.SleepingMeleeKills;
        impact.SleepingScoutKills = snap.SleepingScoutKills;
        impact.UnknownStateMinorKills = snap.UnknownStateMinorKills;
        impact.UnknownStateEliteKills = snap.UnknownStateEliteKills;
        impact.UnknownStateBossKills = snap.UnknownStateBossKills;
        impact.UnknownStateMeleeKills = snap.UnknownStateMeleeKills;
        impact.UnknownStateScoutKills = snap.UnknownStateScoutKills;
        // 1.19.34: `SyncProtocol.Apply` rebuilds a row from a v8 snapshot, which carries the pair and never the split, so a
        // split that no longer describes the pair being written is dropped here rather than left beside it.
        if (impact.SelfSupplyKindsKnown
            && (snap.SelfSupplyUses != impact.SelfSupplyUses || snap.SelfAmmoUses != impact.SelfAmmoUses))
        {
            impact.SelfToolUses = 0; impact.SelfMedicalUses = 0; impact.SelfSupplyKindsKnown = false;
            // 1.19.41: the split (and the medical figure in it) is dropped here, so the local "confirmed" bit goes with
            // it - a confirmed flag beside a zeroed count is exactly the fabricated zero this release removes.
            impact.SelfMedicalKnown = false; impact.SelfMedicalComplete = false;
        }
        impact.SelfSupplyUses = snap.SelfSupplyUses;
        impact.SelfAmmoUses = snap.SelfAmmoUses;
        impact.HealthLost = PositiveFinite(snap.HealthLost);
        impact.ScoutDamage = PositiveFinite(snap.ScoutEnemyDamage);
        impact.ScoutDamageObserved = snap.Has2(SyncFlags2.ScoutDamageObserved);
        impact.ScoutDamageEstimated = snap.Has2(SyncFlags2.ScoutDamageEstimated);
        if (snap.Has(SyncFlags.PrimaryPresent))
        {
            WeaponCombatStats weapon = target.Weapon(primarySlot, snap.PrimaryArchetypeId,
                snap.GetPrimaryName(), snap.PrimaryGearCategory, true);
            Restore(weapon.Counters, snap.PrimaryShots, snap.PrimaryHits, snap.PrimaryWeakHits,
                snap.Has(SyncFlags.PrimaryAccuracyObserved), snap.Has(SyncFlags.PrimaryAccuracyEstimated));
            Restore(weapon.Counters, snap.PrimaryEnemyDamage,
                snap.Has(SyncFlags.PrimaryDamageObserved), snap.Has(SyncFlags.PrimaryDamageEstimated));
            RestoreFriendly(weapon.Counters, snap.PrimaryFriendlyFire,
                snap.Has(SyncFlags.PrimaryFriendlyFireObserved), snap.Has(SyncFlags.PrimaryFriendlyFireEstimated));
        }

        if (snap.Has(SyncFlags.SpecialPresent))
        {
            WeaponCombatStats weapon = target.Weapon(specialSlot, snap.SpecialArchetypeId,
                snap.GetSpecialName(), snap.SpecialGearCategory, true);
            Restore(weapon.Counters, snap.SpecialShots, snap.SpecialHits, snap.SpecialWeakHits,
                snap.Has(SyncFlags.SpecialAccuracyObserved), snap.Has(SyncFlags.SpecialAccuracyEstimated));
            Restore(weapon.Counters, snap.SpecialEnemyDamage,
                snap.Has(SyncFlags.SpecialDamageObserved), snap.Has(SyncFlags.SpecialDamageEstimated));
            RestoreFriendly(weapon.Counters, snap.SpecialFriendlyFire,
                snap.Has(SyncFlags.SpecialFriendlyFireObserved), snap.Has(SyncFlags.SpecialFriendlyFireEstimated));
        }

        // The tool row carries a name only; the melee row carries both its name and the existing GearMelee
        // damage measurement so a client settlement board renders the same melee context as the host.
        if (snap.Has(SyncFlags.ClassPresent)) target.Weapon(classSlot, snap.ClassArchetypeId, snap.GetClassName(), 0, true);
        if (snap.Has(SyncFlags.MeleePresent))
        {
            WeaponCombatStats melee = target.Weapon(meleeSlot, snap.MeleeArchetypeId, snap.GetMeleeName(), 0, true);
            melee.Counters.RestoreEnemyDamage(snap.MeleeEnemyDamage,
                snap.Has(SyncFlags.MeleeDamageObserved), snap.Has(SyncFlags.MeleeDamageEstimated));
        }
    }
    // A snapshot is worth applying when it describes somebody else. Our own row is always the one
    // this machine measured itself: it is exact here and only an estimate on the host.
    public static bool Accepts(ulong localLookup, in SyncSnapshot snap)
        => snap.Owner != 0 && snap.Owner != localLookup;


    // Whether `candidate` is the same run as `current`, or a newer one. An older generation is a straggler
    // from a run that has already ended and must not be adopted over the one in hand.
    public static bool IsNewerOrSame(uint candidate, uint current)
        => candidate == current || unchecked(candidate - current) < 0x80000000u;

    // ---------------------------------------------------------------- combining two machines' rows

    // Two machines describe the same player with different eyes, and both descriptions are worth keeping:
    // the host applied every blow and read every backpack, so its damage and its counters are the blow; the
    // player's own machine fired the rays, so its hit rate, its supply uses and its scans are the exact
    // ones. `Combine` folds a second description of a row into the one already held for it, field by field,
    // so neither source can erase what the other alone could see.
    //
    // The rule per field group is: a figure that was observed beats one that was estimated; when both were
    // observed (or both estimated) the side that owns that field wins - the host for damage, the player's
    // own machine for aim, supply and scans; and when both sides are the same kind of source the newer one
    // wins, which is what makes applying the same packet twice land on the same numbers.
    public static SyncSnapshot Combine(in SyncSnapshot existing, bool existingIsHost,
        in SyncSnapshot incoming, bool incomingIsHost)
    {
        SyncSnapshot result = incoming;
        // Enemy damage and friendly fire: the host is the authority.
        Choose(existing.EnemyDamage, existing.Flags, SyncFlags.EnemyDamageObserved, SyncFlags.EnemyDamageEstimated, existingIsHost,
               incoming.EnemyDamage, incoming.Flags, SyncFlags.EnemyDamageObserved, SyncFlags.EnemyDamageEstimated, incomingIsHost, true,
               out float enemyDamage, out uint enemyFlags);
        result.EnemyDamage = enemyDamage;
        Choose(existing.FriendlyFire, existing.Flags, SyncFlags.FriendlyFireObserved, SyncFlags.FriendlyFireEstimated, existingIsHost,
               incoming.FriendlyFire, incoming.Flags, SyncFlags.FriendlyFireObserved, SyncFlags.FriendlyFireEstimated, incomingIsHost, true,
               out float friendlyFire, out uint friendlyFlags);
        result.FriendlyFire = friendlyFire;
        // Aim: whoever fired counted the rays, so the player's own machine is the authority.
        bool takeAccuracy = Choose(existing.Shots, existing.Flags, SyncFlags.AccuracyObserved, SyncFlags.AccuracyEstimated, existingIsHost,
               incoming.Shots, incoming.Flags, SyncFlags.AccuracyObserved, SyncFlags.AccuracyEstimated, incomingIsHost, false,
               out uint accuracyShots, out uint accuracyFlags);
        if (takeAccuracy) { result.Shots = accuracyShots; result.Hits = incoming.Hits; result.WeakHits = incoming.WeakHits; }
        else { result.Shots = existing.Shots; result.Hits = existing.Hits; result.WeakHits = existing.WeakHits; }
        result.Flags = (result.Flags & ~((uint)SyncFlags.AccuracyObserved | (uint)SyncFlags.AccuracyEstimated)) | accuracyFlags;

        MergeWeapon(existing, incoming, incomingIsHost, ref result, existingIsHost,
            SyncFlags.PrimaryPresent, SyncFlags.PrimaryAccuracyObserved, SyncFlags.PrimaryAccuracyEstimated,
            SyncFlags.PrimaryDamageObserved, SyncFlags.PrimaryDamageEstimated,
            SyncFlags.PrimaryFriendlyFireObserved, SyncFlags.PrimaryFriendlyFireEstimated);
        MergeWeapon(existing, incoming, incomingIsHost, ref result, existingIsHost,
            SyncFlags.SpecialPresent, SyncFlags.SpecialAccuracyObserved, SyncFlags.SpecialAccuracyEstimated,
            SyncFlags.SpecialDamageObserved, SyncFlags.SpecialDamageEstimated,
            SyncFlags.SpecialFriendlyFireObserved, SyncFlags.SpecialFriendlyFireEstimated);
        Choose(existing.MeleeEnemyDamage, existing.Flags, SyncFlags.MeleeDamageObserved, SyncFlags.MeleeDamageEstimated, existingIsHost,
               incoming.MeleeEnemyDamage, incoming.Flags, SyncFlags.MeleeDamageObserved, SyncFlags.MeleeDamageEstimated, incomingIsHost, true,
               out float meleeDamage, out uint meleeFlags);
        result.MeleeEnemyDamage = meleeDamage;
        result.Flags = (result.Flags & ~((uint)SyncFlags.MeleeDamageObserved | (uint)SyncFlags.MeleeDamageEstimated)) | meleeFlags;
        // Counters have no estimate flag: an impact either was counted or it was not, and a zero from one
        // side never erases a count the other side made. The tier totals and the state split of those same
        // kills are one block, taken whole from the side that holds it - the host's whenever the host
        // counted anything - so a cell can never print a subset larger than the count in front of it.
        bool takeIncomingTiers = TakesIncomingKills(existing, existingIsHost, incoming, incomingIsHost,
            CarriesTierKills(existing), CarriesTierKills(incoming));
        SyncSnapshot tierSource = takeIncomingTiers ? incoming : existing;
        result.KillMinor = tierSource.KillMinor;
        result.KillElite = tierSource.KillElite;
        result.KillBoss = tierSource.KillBoss;
        result.SleepingMinorKills = tierSource.SleepingMinorKills;
        result.SleepingEliteKills = tierSource.SleepingEliteKills;
        result.SleepingBossKills = tierSource.SleepingBossKills;
        result.UnknownStateMinorKills = tierSource.UnknownStateMinorKills;
        result.UnknownStateEliteKills = tierSource.UnknownStateEliteKills;
        result.UnknownStateBossKills = tierSource.UnknownStateBossKills;
        // The melee and Scout blocks each carry their own "observed" flag, and each split moves with the
        // block it belongs to.
        bool takeIncomingMelee = TakesIncomingFlaggedKills(existing, existingIsHost, incoming, incomingIsHost,
            SyncFlags.MeleeKillsObserved, CarriesMeleeKills(existing), CarriesMeleeKills(incoming));
        SyncSnapshot meleeSource = takeIncomingMelee ? incoming : existing;
        result.KillMelee = meleeSource.KillMelee;
        result.Set(SyncFlags.MeleeKillsObserved, meleeSource.Has(SyncFlags.MeleeKillsObserved));
        result.SleepingMeleeKills = meleeSource.SleepingMeleeKills;
        result.UnknownStateMeleeKills = meleeSource.UnknownStateMeleeKills;
        bool takeIncomingScout = TakesIncomingFlaggedKills(existing, existingIsHost, incoming, incomingIsHost,
            SyncFlags.ScoutKillsObserved, CarriesScoutKills(existing), CarriesScoutKills(incoming));
        SyncSnapshot scoutSource = takeIncomingScout ? incoming : existing;
        result.KillScout = scoutSource.KillScout;
        result.Set(SyncFlags.ScoutKillsObserved, scoutSource.Has(SyncFlags.ScoutKillsObserved));
        result.SleepingScoutKills = scoutSource.SleepingScoutKills;
        result.UnknownStateScoutKills = scoutSource.UnknownStateScoutKills;
        result.Stagger = CombineCount(existing.Stagger, incoming.Stagger);
        result.Revives = CombineCount(existing.Revives, incoming.Revives);
        result.Downs = CombineCount(existing.Downs, incoming.Downs);
        result.LoneSurvivor = CombineCount(existing.LoneSurvivor, incoming.LoneSurvivor);
        result.FriendlyFireDeaths = CombineCount(existing.FriendlyFireDeaths, incoming.FriendlyFireDeaths);
        result.SentryShots = CombineCount(existing.SentryShots, incoming.SentryShots);
        result.SentryHits = CombineCount(existing.SentryHits, incoming.SentryHits);
        result.MineDeployments = CombineCount(existing.MineDeployments, incoming.MineDeployments);
        result.MinePickups = CombineCount(existing.MinePickups, incoming.MinePickups);
        result.MineTriggers = CombineCount(existing.MineTriggers, incoming.MineTriggers);
        // The glue triple is one block for the same reason the kill tiers above are: three zeros mean "this
        // machine fired no glue", so the figures are taken whole from one side instead of pairing one
        // machine's shots with another machine's hits. The test is `GlueShots`, the same test `CombatMerge`
        // and the settlement handover use: a side whose shots are zero has no usable glue sample at all -
        // an enemy swinging at a glued door used to leave hits behind without a launch - so its triple is
        // never taken, even when its hits or glued enemies are not zero, and the block that was counted
        // survives untouched.
        bool takeIncomingGlue = incoming.GlueShots > 0;
        SyncSnapshot glueSource = takeIncomingGlue ? incoming : existing;
        result.GlueShots = glueSource.GlueShots;
        result.GlueHits = glueSource.GlueHits;
        result.GluedEnemies = glueSource.GluedEnemies;
        // v7: nothing is left to merge above - every state figure travelled with the block it belongs to,
        // so a sleeping or unreadable kill is never assembled from one machine's figure and printed on
        // another machine's total, and an unreadable one is never folded into an awake count.
        // Health actually lost: an amount, so a zero means "nothing was reported by this side" and never
        // erases a figure the other side reported. The host applied the damage, so its figure is the one
        // that survives a tie.
        result.HealthLost = CombineAmount(existing.HealthLost, existingIsHost, incoming.HealthLost, incomingIsHost);
        // The Scout row's damage follows the same rule as health lost: an amount where a zero means "this
        // side did not report it", and the host's figure surviving a tie because the host applied the blow.
        // Only the two bits of the second word that belong to this field move with it.
        Choose2(existing.ScoutEnemyDamage, existing.Flags2, SyncFlags2.ScoutDamageObserved, SyncFlags2.ScoutDamageEstimated, existingIsHost,
            incoming.ScoutEnemyDamage, incoming.Flags2, SyncFlags2.ScoutDamageObserved, SyncFlags2.ScoutDamageEstimated, incomingIsHost, true,
            out float scoutDamage, out uint scoutFlags);
        result.ScoutEnemyDamage = scoutDamage;
        result.Flags2 = (result.Flags2 & ~((uint)SyncFlags2.ScoutDamageObserved | (uint)SyncFlags2.ScoutDamageEstimated)) | scoutFlags;
        float oldSentryDamage = PositiveFinite(existing.SentryDamage), newSentryDamage = PositiveFinite(incoming.SentryDamage);
        float oldMineDamage = PositiveFinite(existing.MineDamage), newMineDamage = PositiveFinite(incoming.MineDamage);
        result.SentryDamage = newSentryDamage > 0 ? newSentryDamage : oldSentryDamage;
        result.MineDamage = newMineDamage > 0 ? newMineDamage : oldMineDamage;
        // Supplies and scans move as pairs: what the player's own machine counted is the exact figure, so it
        // wins whenever it has one; an absent pair never overwrites a pair that is already held.
        if (!(incoming.SupplyUses != 0 && (existing.SupplyUses == 0 || !incomingIsHost)))
        {
            result.SupplyUses = existing.SupplyUses;
            result.SupplyEfficiencySum = existing.SupplyEfficiencySum;
        }
        // The player's own consumption is a pair too, and only the owner can count it: total uses actually
        // consumed and how many of those were ammo packs. It follows the supply pair's rule - the owner's
        // figure wins, an absent pair never displaces a pair already held - and the two numbers never part.
        if (!(incoming.SelfSupplyUses != 0 && (existing.SelfSupplyUses == 0 || !incomingIsHost)))
        {
            result.SelfSupplyUses = existing.SelfSupplyUses;
            result.SelfAmmoUses = existing.SelfAmmoUses;
        }
        // 1.19.78: the scan *count* and its provenance are one statement, and a measurement outranks a reported count
        // outright - only the machine that read the holder's own cooldown can tell a counted zero from "nothing seen", and
        // only a measurement is exact. Two descriptions of the same kind keep the released rule: the player's own machine
        // over the host's, and an absent triple never displacing a held one. The marker follows the winner, so no row can
        // print a reported figure under a claim that it was read off the cooldown, and a measured zero is never read as an
        // absence.
        bool existingMeasured = existing.Has2(SyncFlags2.ScanUsesMeasured);
        bool incomingMeasured = incoming.Has2(SyncFlags2.ScanUsesMeasured);
        // One side measured the count and the other only reported it. That is the boundary this release introduces, and it
        // is the only place the mark figures need anything beyond the released branch below.
        bool provenanceDiffers = existingMeasured != incomingMeasured;
        bool takeIncomingScans = provenanceDiffers
            ? incomingMeasured
            : incoming.ScanUses != 0
                && ((existing.ScanUses == 0 && existing.ScanFirstMarks == 0 && existing.ScanMarks == 0) || !incomingIsHost);
        if (!takeIncomingScans)
        {
            result.ScanUses = existing.ScanUses;
            result.ScanFirstMarks = existing.ScanFirstMarks;
            result.ScanMarks = existing.ScanMarks;
            result.Set(SyncFlags.ScanEstimated, existing.Has(SyncFlags.ScanEstimated));
        }
        if (provenanceDiffers)
        {
            // The first and cumulative marks are evidence of their own, counted where the confirmations arrive. The machine
            // that measured the count is very often the one that counted no marks at all - its own scanner has no native
            // confirmations to watch - so carrying the marks along with the count's provenance would erase 221/349 in
            // favour of an owner's 0/0, and in the other order it would drop the owner's marks for the same reason. The
            // observed figures therefore stand by their own magnitude at this boundary, in either arrival order;
            // `ScanEstimated` was already decided above and still describes the count, never the marks.
            result.ScanFirstMarks = (uint)Peak(existing.ScanFirstMarks, incoming.ScanFirstMarks);
            result.ScanMarks = (uint)Peak(existing.ScanMarks, incoming.ScanMarks);
        }
        result.Set2(SyncFlags2.ScanUsesMeasured, takeIncomingScans ? incomingMeasured : existingMeasured);
        // The squad total is something only a host can add up, so whichever side carries it carries it. The
        // "partial" bit travels with the figure it qualifies and never on its own: a total that covers only
        // the rows its sender could measure is marked, whichever of the two descriptions it came from.
        if (!incoming.Has(SyncFlags.SquadDamageKnown) && existing.Has(SyncFlags.SquadDamageKnown))
        {
            result.SquadEnemyDamage = existing.SquadEnemyDamage;
            result.Set(SyncFlags.SquadDamageKnown, true);
            result.Set(SyncFlags.SquadDamagePartial, existing.Has(SyncFlags.SquadDamagePartial));
        }
        else if (incoming.Has(SyncFlags.SquadDamageKnown))
        {
            result.Set(SyncFlags.SquadDamagePartial, incoming.Has(SyncFlags.SquadDamagePartial));
        }
        // Everything that is simply present-or-absent is the union of the two descriptions.
        result.Set(SyncFlags.StatisticsAvailable, existing.Has(SyncFlags.StatisticsAvailable) || incoming.Has(SyncFlags.StatisticsAvailable));
        result.Set(SyncFlags.SupportRole, existing.Has(SyncFlags.SupportRole) || incoming.Has(SyncFlags.SupportRole));
        // The tool and melee rows travel as a name and an id; a description that names one is preferred to
        // one that does not, whichever machine it came from.
        CarryName(existing, incoming, incomingIsHost, ref result,
            SyncFlags.ClassPresent, existing.ClassName0, existing.ClassName1, existing.ClassName2, existing.ClassName3, existing.ClassName4, existing.ClassName5,
            existing.ClassArchetypeId, incoming.ClassName0, incoming.ClassName1, incoming.ClassName2, incoming.ClassName3, incoming.ClassName4, incoming.ClassName5,
            incoming.ClassArchetypeId);
        CarryName(existing, incoming, incomingIsHost, ref result,
            SyncFlags.MeleePresent, existing.MeleeName0, existing.MeleeName1, existing.MeleeName2, existing.MeleeName3, existing.MeleeName4, existing.MeleeName5,
            existing.MeleeArchetypeId, incoming.MeleeName0, incoming.MeleeName1, incoming.MeleeName2, incoming.MeleeName3, incoming.MeleeName4, incoming.MeleeName5,
            incoming.MeleeArchetypeId);
        return result;
    }

    // Whether a description holds any figure of a kill block. A row that counted nothing carries none of them,
    // which is not the same as a row whose every kill was awake: both leave an awake part of zero, but only the
    // second is a machine's answer about these kills.
    public static bool CarriesTierKills(in SyncSnapshot snap)
        => snap.KillMinor != 0 || snap.KillElite != 0 || snap.KillBoss != 0
            || snap.SleepingMinorKills != 0 || snap.SleepingEliteKills != 0 || snap.SleepingBossKills != 0
            || snap.UnknownStateMinorKills != 0 || snap.UnknownStateEliteKills != 0 || snap.UnknownStateBossKills != 0;

    public static bool CarriesMeleeKills(in SyncSnapshot snap)
        => snap.KillMelee != 0 || snap.SleepingMeleeKills != 0 || snap.UnknownStateMeleeKills != 0;

    public static bool CarriesScoutKills(in SyncSnapshot snap)
        => snap.KillScout != 0 || snap.SleepingScoutKills != 0 || snap.UnknownStateScoutKills != 0;

    // Which of two descriptions a kill block is taken from: the host's whenever that side holds any figure -
    // the host applied the blows and read the corpses - and the other side's otherwise, zeros and all. Two
    // descriptions from the same kind of source fall back to the newer one, which is what makes folding the
    // same packet in twice land on the same figures.
    private static bool TakesIncomingKills(in SyncSnapshot existing, bool existingIsHost, in SyncSnapshot incoming, bool incomingIsHost,
        bool existingHasFigures, bool incomingHasFigures)
        => existingIsHost != incomingIsHost
            ? incomingIsHost && incomingHasFigures || existingIsHost && !existingHasFigures
            : incomingHasFigures;

    // The same choice for a block that carries its own "observed" flag. The side that observed the kills is the
    // one whose figures are held, whichever side it is; when both did, the host's; when neither did, the block is
    // chosen like any other and the flag stays off, because neither machine claims to have seen it.
    private static bool TakesIncomingFlaggedKills(in SyncSnapshot existing, bool existingIsHost, in SyncSnapshot incoming, bool incomingIsHost,
        SyncFlags observed, bool existingHasFigures, bool incomingHasFigures)
    {
        bool existingObserved = existing.Has(observed), incomingObserved = incoming.Has(observed);
        if (existingObserved != incomingObserved) return incomingObserved;
        if (existingObserved) return incomingIsHost || !existingIsHost;
        return TakesIncomingKills(existing, existingIsHost, incoming, incomingIsHost, existingHasFigures, incomingHasFigures);
    }

    private static void MergeWeapon(in SyncSnapshot existing, in SyncSnapshot incoming, bool incomingIsHost, ref SyncSnapshot result, bool existingIsHost,
        SyncFlags present, SyncFlags accuracyObserved, SyncFlags accuracyEstimated,
        SyncFlags damageObserved, SyncFlags damageEstimated, SyncFlags friendlyObserved, SyncFlags friendlyEstimated)
    {
        if (!incoming.Has(present) && !existing.Has(present)) return;
        result.Set(present, true);
        if (!existing.Has(present)) return;                      // nothing to merge against
        bool primary = present == SyncFlags.PrimaryPresent;
        // Aim of one weapon: the player's own machine again.
        Choose(primary ? existing.PrimaryShots : existing.SpecialShots, existing.Flags, accuracyObserved, accuracyEstimated, existingIsHost,
               primary ? incoming.PrimaryShots : incoming.SpecialShots, incoming.Flags, accuracyObserved, accuracyEstimated, incomingIsHost, false,
               out uint shots, out uint accuracyFlags);
        if (primary) result.PrimaryShots = shots; else result.SpecialShots = shots;
        result.Flags = (result.Flags & ~((uint)accuracyObserved | (uint)accuracyEstimated)) | accuracyFlags;
        // Damage of one weapon: the host.
        Choose(primary ? existing.PrimaryEnemyDamage : existing.SpecialEnemyDamage, existing.Flags, damageObserved, damageEstimated, existingIsHost,
               primary ? incoming.PrimaryEnemyDamage : incoming.SpecialEnemyDamage, incoming.Flags, damageObserved, damageEstimated, incomingIsHost, true,
               out float damage, out uint damageFlags);
        if (primary) result.PrimaryEnemyDamage = damage; else result.SpecialEnemyDamage = damage;
        result.Flags = (result.Flags & ~((uint)damageObserved | (uint)damageEstimated)) | damageFlags;
        Choose(primary ? existing.PrimaryFriendlyFire : existing.SpecialFriendlyFire, existing.Flags, friendlyObserved, friendlyEstimated, existingIsHost,
               primary ? incoming.PrimaryFriendlyFire : incoming.SpecialFriendlyFire, incoming.Flags, friendlyObserved, friendlyEstimated, incomingIsHost, true,
               out float friendly, out uint friendlyFlags);
        if (primary) result.PrimaryFriendlyFire = friendly; else result.SpecialFriendlyFire = friendly;
        result.Flags = (result.Flags & ~((uint)friendlyObserved | (uint)friendlyEstimated)) | friendlyFlags;
        // The weapon's identity travels with it, and its name is never blanked by a description that has none.
        if (primary && string.IsNullOrEmpty(UnpackName(new[] { incoming.PrimaryName0, incoming.PrimaryName1, incoming.PrimaryName2, incoming.PrimaryName3, incoming.PrimaryName4, incoming.PrimaryName5 }))
            && !string.IsNullOrEmpty(UnpackName(new[] { existing.PrimaryName0, existing.PrimaryName1, existing.PrimaryName2, existing.PrimaryName3, existing.PrimaryName4, existing.PrimaryName5 })))
        {
            result.PrimaryName0 = existing.PrimaryName0; result.PrimaryName1 = existing.PrimaryName1; result.PrimaryName2 = existing.PrimaryName2;
            result.PrimaryName3 = existing.PrimaryName3; result.PrimaryName4 = existing.PrimaryName4; result.PrimaryName5 = existing.PrimaryName5;
            result.PrimaryArchetypeId = existing.PrimaryArchetypeId;
            result.PrimaryGearCategory = existing.PrimaryGearCategory;
        }
        if (!primary && string.IsNullOrEmpty(UnpackName(new[] { incoming.SpecialName0, incoming.SpecialName1, incoming.SpecialName2, incoming.SpecialName3, incoming.SpecialName4, incoming.SpecialName5 }))
            && !string.IsNullOrEmpty(UnpackName(new[] { existing.SpecialName0, existing.SpecialName1, existing.SpecialName2, existing.SpecialName3, existing.SpecialName4, existing.SpecialName5 })))
        {
            result.SpecialName0 = existing.SpecialName0; result.SpecialName1 = existing.SpecialName1; result.SpecialName2 = existing.SpecialName2;
            result.SpecialName3 = existing.SpecialName3; result.SpecialName4 = existing.SpecialName4; result.SpecialName5 = existing.SpecialName5;
            result.SpecialArchetypeId = existing.SpecialArchetypeId;
            result.SpecialGearCategory = existing.SpecialGearCategory;
        }
    }

    private static void CarryName(in SyncSnapshot existing, in SyncSnapshot incoming, bool incomingIsHost, ref SyncSnapshot result, SyncFlags present,
        uint existingName0, uint existingName1, uint existingName2, uint existingName3, uint existingName4, uint existingName5, uint existingId,
        uint incomingName0, uint incomingName1, uint incomingName2, uint incomingName3, uint incomingName4, uint incomingName5, uint incomingId)
    {
        if (incoming.Has(present) || !existing.Has(present)) return;
        result.Set(present, true);
        uint[] words = { existingName0, existingName1, existingName2, existingName3, existingName4, existingName5 };
        if (present == SyncFlags.ClassPresent)
        {
            result.ClassName0 = words[0]; result.ClassName1 = words[1]; result.ClassName2 = words[2];
            result.ClassName3 = words[3]; result.ClassName4 = words[4]; result.ClassName5 = words[5];
            result.ClassArchetypeId = existingId;
        }
        else
        {
            result.MeleeName0 = words[0]; result.MeleeName1 = words[1]; result.MeleeName2 = words[2];
            result.MeleeName3 = words[3]; result.MeleeName4 = words[4]; result.MeleeName5 = words[5];
            result.MeleeArchetypeId = existingId;
        }
    }

    // A counted figure: a count from one side is a count somebody made, and a zero never erases one.
    private static uint CombineCount(uint existing, uint incoming) => incoming == 0 ? existing : incoming;

    // The larger of two observed figures. Used only where the two descriptions of a row come from sources that measure
    // *different* things and one of them legitimately has nothing to contribute (the scan marks at the measured-count
    // boundary): there the fusion is "keep what was observed", never "the newer side wins", because the side that wins the
    // count is often the side that counted no marks at all.
    private static long Peak(long existing, long incoming) => incoming > existing ? incoming : existing;

    // A measured amount that carries no provenance bits of its own: a figure either was reported or it was
    // not, and the two descriptions of a row can each hold one. A zero never erases a figure somebody did
    // report - that is the same rule SentryDamage and MineDamage already follow - and when both sides hold
    // one the host's stands, because the host is the machine that applied the damage.
    private static float CombineAmount(float existing, bool existingIsHost, float incoming, bool incomingIsHost)
    {
        float held = PositiveFinite(existing), offered = PositiveFinite(incoming);
        if (offered <= 0) return held;
        if (held <= 0) return offered;
        return incomingIsHost || !existingIsHost ? offered : held;
    }

    // The one decision per measured field: which side's figure and which side's flags survive.
    private static bool Choose(float existingValue, uint existingFlags, SyncFlags existingObserved, SyncFlags existingEstimated, bool existingIsHost,
        float incomingValue, uint incomingFlags, SyncFlags incomingObserved, SyncFlags incomingEstimated, bool incomingIsHost, bool preferHostOnTie,
        out float value, out uint flags)
    {
        int existingRank = Rank(existingFlags, existingObserved, existingEstimated);
        int incomingRank = Rank(incomingFlags, incomingObserved, incomingEstimated);
        bool ours = incomingRank > existingRank
            || incomingRank == existingRank && incomingRank > 0
               && (existingIsHost == incomingIsHost ? true : preferHostOnTie == incomingIsHost);
        value = ours ? incomingValue : existingValue;
        flags = (ours ? incomingFlags : existingFlags) & ((uint)existingObserved | (uint)existingEstimated);
        return ours;
    }

    private static bool Choose(uint existingValue, uint existingFlags, SyncFlags existingObserved, SyncFlags existingEstimated, bool existingIsHost,
        uint incomingValue, uint incomingFlags, SyncFlags incomingObserved, SyncFlags incomingEstimated, bool incomingIsHost, bool preferHostOnTie,
        out uint value, out uint flags)
    {
        bool ours = Choose(existingValue, existingFlags, existingObserved, existingEstimated, existingIsHost,
            incomingValue, incomingFlags, incomingObserved, incomingEstimated, incomingIsHost, preferHostOnTie, out float chosen, out flags);
        value = (uint)chosen;
        return ours;
    }

    // How exact the figure behind a pair of flags is. `Observed` means the field carries a figure and
    // `Estimated` qualifies it, so a field with both is an estimate rather than a measurement - the same
    // reading `CombatMerge.Exactness` makes of a row's own flags.
    private static int Rank(uint flags, SyncFlags observed, SyncFlags estimated)
    {
        if ((flags & (uint)observed) == 0) return 0;
        return (flags & (uint)estimated) != 0 ? 1 : 2;
    }

    // The same decision against the second flags word. It exists rather than renumbering `SyncFlags`,
    // because every bit of that word is already spoken for and a v7 peer has to keep reading it as it was;
    // the two words are merged by the same rule, so an estimate never displaces a measurement.
    private static bool Choose2(float existingValue, uint existingFlags, SyncFlags2 existingObserved, SyncFlags2 existingEstimated, bool existingIsHost,
        float incomingValue, uint incomingFlags, SyncFlags2 incomingObserved, SyncFlags2 incomingEstimated, bool incomingIsHost, bool preferHostOnTie,
        out float value, out uint flags)
    {
        int existingRank = Rank2(existingFlags, existingObserved, existingEstimated);
        int incomingRank = Rank2(incomingFlags, incomingObserved, incomingEstimated);
        bool ours = incomingRank > existingRank
            || incomingRank == existingRank && incomingRank > 0
               && (existingIsHost == incomingIsHost ? true : preferHostOnTie == incomingIsHost);
        value = ours ? incomingValue : existingValue;
        flags = (ours ? incomingFlags : existingFlags) & ((uint)existingObserved | (uint)existingEstimated);
        return ours;
    }

    private static int Rank2(uint flags, SyncFlags2 observed, SyncFlags2 estimated)
    {
        if ((flags & (uint)observed) == 0) return 0;
        return (flags & (uint)estimated) == 0 ? 2 : 1;
    }

    internal static WeaponCombatStats SlotOf(CombatPlayer player, int slot)
    {
        WeaponCombatStats found = null;
        foreach (WeaponCombatStats weapon in player.Weapons)
        {
            if (weapon.Slot != slot) continue;
            if (found == null || weapon.ArchetypeId != 0) found = weapon;
            if (weapon.ArchetypeId != 0) break;
        }
        return found;
    }

    private static void Capture(PlayerCombatStats source, ref SyncSnapshot snap,
        SyncFlags damageObserved, SyncFlags damageEstimated,
        SyncFlags friendlyObserved, SyncFlags friendlyEstimated,
        SyncFlags accuracyObserved, SyncFlags accuracyEstimated)
    {
        snap.Set(damageObserved, source.EnemyDamageObserved);
        snap.Set(damageEstimated, source.EnemyDamageEstimated);
        snap.Set(friendlyObserved, source.FriendlyFireObserved);
        snap.Set(friendlyEstimated, source.FriendlyFireEstimated);
        snap.Set(accuracyObserved, source.AccuracyObserved);
        snap.Set(accuracyEstimated, source.AccuracyEstimated);
    }

    private static void Restore(PlayerCombatStats target, long shots, long hits, long weak,
        bool observed, bool estimated)
    {
        long fired = Math.Max(0, shots);
        long landed = Math.Max(0, Math.Min(hits, fired));
        target.RestoreAccuracy(fired, landed, Math.Max(0, Math.Min(weak, landed)), observed, estimated);
    }

    private static void Restore(PlayerCombatStats target, double amount, bool observed, bool estimated)
        => target.RestoreEnemyDamage(amount, observed, estimated);

    private static void RestoreFriendly(PlayerCombatStats target, double amount, bool observed, bool estimated)
        => target.RestoreFriendlyFireDamage(amount, observed, estimated);

    private static uint Clamp(long value) => value <= 0 ? 0u : value >= uint.MaxValue ? uint.MaxValue : (uint)value;
    private static float PositiveFinite(float value) => float.IsFinite(value) && value > 0 ? value : 0f;
}

// Supply evidence (CMPL v8, kind 7): one independent small packet beside the rows, so no v8 snapshot or old kind 1..6
// changes shape or meaning. Explicit Pack=1 layout: Owner(8) SenderRun(4) RecipientRun(4) Revision(4) Ammo(4) Tool(4)
// Medical(4) Known(1) Flags(1) = 34 fixed bytes, no alignment padding. The wire body is written and read field by field
// at these offsets (SyncProtocol.EncodeSupplyEvidence/DecodeSupplyEvidence), so padding bytes can never be sent.
//
//   Known low 3 bits: 1 ammo / 2 tool / 4 medical are complete-known (zero included); an unset bit leaves its count as
//   a trusted positive lower bound. Known=0 with every count zero is the explicit withdrawal of an earlier claim.
//   Flags=0 self report, 1 host aggregate, 2 applier's cumulative medical contribution for this run to the beneficiary
//   named by Owner (positive, explicit zero, or a positive lower bound; Ammo/Tool must be 0, Known only 0 or 4). The
//   sender is the transport's real sender and is never self-declared in the payload.
//
// Bounds: Owner nonzero, SenderRun/RecipientRun/Revision nonzero, Known only low three bits, Flags 0..2, and each count
// at most MaxCount (4096, the same ceiling MedicalReceipt.MaxCount uses for one run's packs). Revision is the
// sender's own monotonic version, so its only bound is uint and zero is refused.
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct SupplyEvidence
{
    public ulong Owner;
    public uint SenderRun, RecipientRun, Revision, Ammo, Tool, Medical;
    public byte Known;
    public byte Flags;

    public const uint MaxCount = 4096;
    public const int KnownAmmo = 1, KnownTool = 2, KnownMedical = 4;
    public const int FlagSelf = 0, FlagHostAggregate = 1, FlagMedicalContribution = 2;

    public bool IsUsable
    {
        get
        {
            if (Owner == 0UL || SenderRun == 0U || RecipientRun == 0U || Revision == 0U) return false;
            if ((Known & ~(KnownAmmo | KnownTool | KnownMedical)) != 0) return false;
            if (Ammo > MaxCount || Tool > MaxCount || Medical > MaxCount) return false;
            switch (Flags)
            {
                case FlagSelf:
                case FlagHostAggregate:
                    // Known bits only promise whole-run completeness. A zero bit with a positive count is a trusted
                    // lower bound and travels; confirmed zeros and the all-zero withdrawal travel too.
                    return true;
                case FlagMedicalContribution:
                    // The applier names only the beneficiary. Known=0 is the explicit zero or a positive lower
                    // bound; Known=4 claims whole-run coverage. No other mask travels.
                    if (Ammo != 0U || Tool != 0U) return false;
                    return Known == 0 || Known == KnownMedical;
                default:
                    return false;
            }
        }
    }
}

// 1.19.100 (Supply-20): per-player supply evidence ledger.
//
// Every machine keeps what it was told about each squad member's whole-run pack consumption (ammo, tool,
// medical). Reports arrive through the outer SquadExchange layer, which has already verified the sender's
// identity (roster member, self / host role, sender and recipient generation, packet pacing) and has gated
// the v8 kind7 block with `IsUsable`. This ledger owns the rest:
//
//   * isolation   one chain per (sender, flags, owner). Flags 0 is the owner's own self report, Flags 1 is the
//                 current host's summary about that owner, Flags 2 is a giver's machine-cumulative medical
//                 count applied to that owner. Only the owner may send Flags 0; only the host's Flags 1 is
//                 read by the projection, and the host never feeds its own Flags 1 back in.
//   * ordering    inside the current generation (the outer layer clears or forgets on a new run / lost
//                 handshake / role or roster replacement) a chain accepts only a strictly larger Revision.
//                 A non-withdrawal packet whose counts are smaller than the chain's high-water is a
//                 suspicious regression and is refused. A Known=0 packet is a withdrawal: it clears that
//                 chain's confirmation bits without pulling the positive high-water back to zero.
//   * merge       every positive witness of a category (local measurement, beneficiary self report, host summary)
//                 is the same cumulative figure seen from different places: max, never sum. Medical giver chains
//                 (Flags 2) are one cumulative count per source (max inside the source) and different sources add
//                 up; that sum is then maxed against the witnesses, so overlapping counts never double.
//   * exactness   Result.Known bit 1/2/4 says the returned count is the complete whole-run figure including
//                 zero. A category is exact when a witness that claims whole-run known (Known bit set of the
//                 owner self report / host summary / local baseline) states the winning value, or - for
//                 medical - every verified human source has a covering Flags 2 report (the local machine's
//                 own contribution included) and no witness is higher, or the host itself proves zero. A
//                 zero without one of those proofs is returned with its bit clear: the caller prints '?'.
//
// Nothing here binds a game type or reads a game object; the whole rule is plain arrays and runs headless.
internal sealed class SupplyEvidenceLedger
{
    public const byte KnownAmmo = 1, KnownTool = 2, KnownMedical = 4, KnownAll = 7;
    public const byte FlagSelfReport = 0, FlagHostSummary = 1, FlagMedicalGiver = 2;

    // Same ceiling as `MedicalReceipt.MaxCount`: a bound on what one peer packet may cost, not a protocol limit.
    public const uint MaxCount = 4096;

    // 4 senders * 4 owners * 3 wire flags, plus slack.
    public const int MaxChains = 80;

    // One kind7 report, minus the generation fields the outer layer already compared.
    public struct Report
    {
        public ulong Owner;
        public uint Revision, Ammo, Tool, Medical;
        public byte Known, Flags;
    }

    // What this machine already knows about one owner row, handed in every time the row is projected.
    public struct Query
    {
        public ulong Owner;             // whose consumed packs to resolve
        public ulong Local;             // this machine's player lookup
        public ulong Host;              // lookup of the current host (sender of Flags 1); 0 when unknown
        public bool IsHost;             // this machine is the current host
        public bool Complete;           // verified roster held for the whole run: no mid-run join, no roster change
        public ulong[] Members;         // verified human members (host + all humans, no bots); null on the solo path
        public uint LocalAmmo, LocalTool, LocalMedical;   // this machine's own measured lower bound for Owner
        public byte LocalKnown;         // bits this machine itself confirms whole-run (incl. zero)
        public uint LocalGiverMedical;  // cumulative medical packs this machine applied to Owner
        public bool LocalGiverCovered;  // this machine's own contribution count is whole-run confirmed
        public bool HostCanConfirmNoMedical; // host only: host's independent proof that Owner received zero
    }

    public struct Result
    {
        public uint Ammo, Tool, Medical;
        public byte Known;              // bit1/2/4: the count is the exact whole-run figure; clear with 0 means unknown
        public byte Withdrawn;          // display-only: known bits that were true and were explicitly withdrawn
    }

    private struct Chain
    {
        public ulong Sender, Owner;
        public byte Flags, Known;
        public uint Revision, Ammo, Tool, Medical;
    }

    // One latch per owner (at most four seats; slack for replaced lookups): a known bit that was true and
    // was then cleared (explicit withdrawal, forgotten chain, host/roster taint) never becomes a derived zero.
    private const int MaxWithdrawnOwners = 16;
    private readonly Chain[] _chains = new Chain[MaxChains];
    private readonly ulong[] _withdrawnOwner = new ulong[MaxWithdrawnOwners];
    private readonly byte[] _withdrawnMask = new byte[MaxWithdrawnOwners];
    private int _count;

    public int ChainCount => _count;

    private void LatchWithdrawn(ulong owner, byte bits)
    {
        bits &= KnownAll;
        if (owner == 0UL || bits == 0) return;
        int free = -1;
        for (int i = 0; i < MaxWithdrawnOwners; i++)
        {
            if (_withdrawnOwner[i] == owner) { _withdrawnMask[i] |= bits; return; }
            if (free < 0 && _withdrawnOwner[i] == 0UL) free = i;
        }
        if (free < 0) free = 0;
        _withdrawnOwner[free] = owner;
        _withdrawnMask[free] = bits;
    }

    private byte WithdrawnOf(ulong owner)
    {
        if (owner == 0UL) return 0;
        for (int i = 0; i < MaxWithdrawnOwners; i++)
            if (_withdrawnOwner[i] == owner) return _withdrawnMask[i];
        return 0;
    }

    private void ClearWithdrawn()
    {
        Array.Clear(_withdrawnOwner, 0, _withdrawnOwner.Length);
        Array.Clear(_withdrawnMask, 0, _withdrawnMask.Length);
    }

    // ---------------------------------------------------------------- inbound kind7 report

    // `sender` is the verified player lookup of the machine that sent the kind7 block; `report.Flags`
    // says which role it speaks in.
    public bool Accept(ulong sender, in Report report)
    {
        if (sender == 0UL || report.Owner == 0UL) return false;
        if (report.Flags > FlagMedicalGiver) return false;
        if (report.Ammo > MaxCount || report.Tool > MaxCount || report.Medical > MaxCount) return false;
        if (report.Flags == FlagMedicalGiver)
        {
            if (report.Ammo != 0 || report.Tool != 0) return false;
            if (report.Known != 0 && report.Known != KnownMedical) return false;
        }
        else
        {
            if ((report.Known & ~KnownAll) != 0) return false;
            // A self report describes the sender's own row only; claiming somebody else's is an owner mismatch.
            if (report.Flags == FlagSelfReport && sender != report.Owner) return false;
        }

        int index = Find(sender, report.Flags, report.Owner);
        if (index < 0) return Insert(sender, in report);

        Chain held = _chains[index];
        if (report.Revision <= held.Revision) return false;       // duplicate or out-of-order within the generation
        // Known=0 is a withdrawal: it may carry smaller counts to retract a confirmation. Anything else
        // that reports fewer packs than the chain already stated is a suspicious regression and is refused.
        if (report.Known != 0 && (report.Ammo < held.Ammo || report.Tool < held.Tool || report.Medical < held.Medical))
            return false;

        // A known bit that was true and is cleared by this newer report was explicitly withdrawn: latch it
        // for display only, so a complete recorded split cannot turn it back into a derived zero.
        LatchWithdrawn(report.Owner, (byte)(held.Known & ~report.Known));
        held.Revision = report.Revision;
        if (report.Ammo > held.Ammo) held.Ammo = report.Ammo;
        if (report.Tool > held.Tool) held.Tool = report.Tool;
        if (report.Medical > held.Medical) held.Medical = report.Medical;
        held.Known = report.Known;
        _chains[index] = held;
        return true;
    }

    private bool Insert(ulong sender, in Report report)
    {
        if (report.Revision == 0U || _count >= MaxChains) return false;
        _chains[_count++] = new Chain
        {
            Sender = sender, Owner = report.Owner, Flags = report.Flags, Known = report.Known,
            Revision = report.Revision, Ammo = report.Ammo, Tool = report.Tool, Medical = report.Medical,
        };
        return true;
    }

    // ---------------------------------------------------------------- lifetime

    // Drops every chain sent by or about `peer`: a member replaced in a seat, a departed member, an old host
    // after migration. Nothing the peer said - or that was said about the peer - can come back.
    public bool Forget(ulong peer)
    {
        if (peer == 0UL) return false;
        bool removed = false;
        for (int i = 0; i < _count; )
        {
            if (_chains[i].Sender == peer || _chains[i].Owner == peer)
            {
                LatchWithdrawn(_chains[i].Owner, _chains[i].Known);
                _count--;
                _chains[i] = _chains[_count];
                _chains[_count] = default;
                removed = true;
                continue;
            }
            i++;
        }
        return removed;
    }

    // New run / lobby / role: every chain goes, so a previous run's confirmations cannot survive.
    // The withdrawal latches go with them: a fresh run starts from no history at all.
    public void Clear()
    {
        Array.Clear(_chains, 0, _chains.Length);
        _count = 0;
        ClearWithdrawn();
    }

    // Host migration, role/roster change or host restart: every chain goes and every confirmation it held
    // is latched as withdrawn, so a later complete split cannot resurrect an invalidated zero.
    public void WithdrawAndClear()
    {
        for (int i = 0; i < _count; i++) LatchWithdrawn(_chains[i].Owner, _chains[i].Known);
        Array.Clear(_chains, 0, _chains.Length);
        _count = 0;
    }

    // ---------------------------------------------------------------- the one projection

    // Resolves one owner's three counts and their exactness mask from the local baseline, the accepted
    // chains and the roster integrity the caller provided. Pure: calling it never changes the ledger.
    public Result Project(in Query q)
    {
        Result result = default;
        if (q.Owner == 0UL) return result;

        uint ammo = q.LocalAmmo, tool = q.LocalTool, medical = q.LocalMedical;
        byte localKnown = (byte)(q.LocalKnown & KnownAll);

        bool hasKnownAmmo = (localKnown & KnownAmmo) != 0;
        bool hasKnownTool = (localKnown & KnownTool) != 0;
        bool hasKnownMedical = (localKnown & KnownMedical) != 0;
        uint knownAmmo = ammo, knownTool = tool, knownMedical = medical;

        ulong giverSum = 0;
        uint localChainMedical = 0;
        bool strayGiver = false;

        for (int i = 0; i < _count; i++)
        {
            Chain c = _chains[i];
            if (c.Owner != q.Owner) continue;
            if (c.Flags == FlagMedicalGiver)
            {
                if (c.Sender == q.Local)
                {
                    // Same source as the caller's own contribution: one cumulative count, maxed below.
                    if (c.Medical > localChainMedical) localChainMedical = c.Medical;
                    continue;
                }
                giverSum += c.Medical;
                // A giver outside the verified roster means the roster changed under the run: no coverage.
                if (q.Members != null && !Contains(q.Members, c.Sender)) strayGiver = true;
                continue;
            }
            if (c.Flags == FlagHostSummary)
            {
                // The host never adds its own summary back, and only the current host's summary is used; a
                // former host's packet stays in its chain but stops being evidence the moment Host changes.
                if (q.IsHost && c.Sender == q.Local) continue;
                if (c.Sender != q.Host) continue;
            }

            // Self report and host summary: the same cumulative figure seen elsewhere -> max.
            if (c.Ammo > ammo) ammo = c.Ammo;
            if (c.Tool > tool) tool = c.Tool;
            if (c.Medical > medical) medical = c.Medical;
            if ((c.Known & KnownAmmo) != 0 && (!hasKnownAmmo || c.Ammo > knownAmmo)) { hasKnownAmmo = true; knownAmmo = c.Ammo; }
            if ((c.Known & KnownTool) != 0 && (!hasKnownTool || c.Tool > knownTool)) { hasKnownTool = true; knownTool = c.Tool; }
            if ((c.Known & KnownMedical) != 0 && (!hasKnownMedical || c.Medical > knownMedical)) { hasKnownMedical = true; knownMedical = c.Medical; }
        }

        uint localGiver = q.LocalGiverMedical > localChainMedical ? q.LocalGiverMedical : localChainMedical;
        giverSum += localGiver;
        ulong giverTotal = giverSum > uint.MaxValue ? uint.MaxValue : giverSum;
        uint witnessMedical = medical;
        if (giverTotal > medical) medical = (uint)giverTotal;

        // Medical whole-run proof from every source's Flags 2 report; only exact when no witness is higher.
        if (CoverageHolds(q, strayGiver) && giverTotal >= witnessMedical)
        {
            hasKnownMedical = true;
            knownMedical = medical;
        }
        // Host's independent zero proof: valid only on the host and only while no evidence has a positive.
        if (q.IsHost && q.HostCanConfirmNoMedical && medical == 0U)
        {
            hasKnownMedical = true;
            knownMedical = 0U;
        }

        result.Ammo = ammo;
        result.Tool = tool;
        result.Medical = medical;
        byte known = 0;
        if (hasKnownAmmo && knownAmmo == ammo) known |= KnownAmmo;
        if (hasKnownTool && knownTool == tool) known |= KnownTool;
        if (hasKnownMedical && knownMedical == medical) known |= KnownMedical;
        result.Known = known;
        result.Withdrawn = WithdrawnOf(q.Owner);
        return result;
    }

    private bool CoverageHolds(in Query q, bool strayGiver)
    {
        if (!q.Complete || strayGiver || q.Members == null) return false;
        int length = q.Members.Length;
        if (length < 1 || length > 4) return false;               // GTFO holds four seats; anything else is not a roster
        bool localListed = false;
        for (int i = 0; i < length; i++)
        {
            ulong member = q.Members[i];
            if (member == 0UL) return false;
            for (int j = 0; j < i; j++)
                if (q.Members[j] == member) return false;         // a malformed roster proves nothing
            if (member == q.Local)
            {
                localListed = true;
                if (!q.LocalGiverCovered) return false;           // the local source must be covered too
                continue;
            }
            int index = Find(member, FlagMedicalGiver, q.Owner);
            if (index < 0 || (_chains[index].Known & KnownMedical) == 0) return false;
        }
        return localListed;
    }

    private int Find(ulong sender, byte flags, ulong owner)
    {
        for (int i = 0; i < _count; i++)
        {
            Chain c = _chains[i];
            if (c.Sender == sender && c.Flags == flags && c.Owner == owner) return i;
        }
        return -1;
    }

    private static bool Contains(ulong[] members, ulong who)
    {
        for (int i = 0; i < members.Length; i++)
            if (members[i] == who) return true;
        return false;
    }
}
