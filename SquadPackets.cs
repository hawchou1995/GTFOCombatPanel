using System;
using System.Text;

namespace HawChow.GTFOCombatPanel;

public enum SquadPacketKind
{
    // Not ours at all: hand the bytes straight back to the game.
    Foreign = 0,
    // Ours by key and magic, but unusable: the length, the version or the body is wrong. It is still
    // consumed, because letting a half-read packet fall through to the game's replication layer is what
    // makes the game look for a replicator that does not exist.
    Malformed,
    VersionMismatch,
    Hello,
    Snapshot,
    // 1.19.34: the pack kinds that ride beside a snapshot (see `SyncProtocol.SupplyKinds`).
    SupplyKinds,
    // 1.19.77: the medical receipt a peer sends about this machine's own seat (see `MedicalReceipt`).
    MedicalReceipt,
    // 1.19.78: the host's grouping of one player's scan rounds, sent beside the row a client already holds (see
    // `ScanRoundEstimate`).
    ScanRoundEstimate,
    // 1.19.80: one player's own penetration pair, sent by the machine that owns that row and by no other (see
    // `PenetrationReport`).
    PenetrationReport,
    // A packet of ours whose kind this build does not know (a newer build's extension). It is consumed, never handed
    // to the game, and never read as anything.
    Unknown,
    // 1.20 (supply evidence): one player's small self-checking supply report, in its own packet beside the rows (see
    // `SupplyEvidence` and `SyncProtocol.KindSupplyEvidence`). Declared after `Unknown` so every existing enum value
    // keeps its number; the internal kind stays separate from wire kind 7.
    SupplyEvidence
}

// One decoded squad packet.
public readonly struct SquadPacket
{
    public readonly SquadPacketKind Kind;
    public readonly ulong Sender;
    public readonly uint Generation;
    public readonly uint Version;
    public readonly SyncSnapshot Snapshot;
    // Set only for `SupplyKinds`; zero everywhere else.
    public readonly SyncProtocol.SupplyKinds Kinds;
    // 1.19.77: set only for `MedicalReceipt`; zero everywhere else.
    public readonly MedicalReceipt Receipt;
    // 1.19.78: set only for `ScanRoundEstimate`; zero everywhere else.
    public readonly ScanRoundEstimate ScanEstimate;
    // 1.19.80: set only for `PenetrationReport`; zero everywhere else.
    public readonly PenetrationReport Penetration;
    // 1.20: set only for `SupplyEvidence`; zero everywhere else.
    public readonly SupplyEvidence Evidence;

    internal SquadPacket(SquadPacketKind kind, ulong sender, uint generation, uint version, in SyncSnapshot snapshot)
    {
        Kind = kind; Sender = sender; Generation = generation; Version = version; Snapshot = snapshot; Kinds = default;
        Receipt = default; ScanEstimate = default; Penetration = default; Evidence = default;
    }

    internal SquadPacket(SquadPacketKind kind, ulong sender, uint generation, uint version, in SyncSnapshot snapshot, in SyncProtocol.SupplyKinds kinds)
    {
        Kind = kind; Sender = sender; Generation = generation; Version = version; Snapshot = snapshot; Kinds = kinds;
        Receipt = default; ScanEstimate = default; Penetration = default; Evidence = default;
    }
    // The receipt body comes first so this overload can never be confused with the snapshot one by a `default` argument.
    internal SquadPacket(in MedicalReceipt receipt, SquadPacketKind kind, ulong sender, uint generation, uint version)
    {
        Kind = kind; Sender = sender; Generation = generation; Version = version; Snapshot = default; Kinds = default;
        Receipt = receipt; ScanEstimate = default; Penetration = default; Evidence = default;
    }

    // The grouping body comes first for the same reason the receipt's does: a `default` argument can never pick it.
    internal SquadPacket(in ScanRoundEstimate estimate, SquadPacketKind kind, ulong sender, uint generation, uint version)
    {
        Kind = kind; Sender = sender; Generation = generation; Version = version; Snapshot = default; Kinds = default;
        Receipt = default; ScanEstimate = estimate; Penetration = default; Evidence = default;
    }
    // 1.19.80: the pair body comes first for the same reason the receipt's and the grouping's do: a `default` argument
    // can never pick this overload.
    internal SquadPacket(in PenetrationReport report, SquadPacketKind kind, ulong sender, uint generation, uint version)
    {
        Kind = kind; Sender = sender; Generation = generation; Version = version; Snapshot = default; Kinds = default;
        Receipt = default; ScanEstimate = default; Penetration = report; Evidence = default;
    }
    // 1.20: the evidence body comes first for the same reason as the other bodies, so a `default` argument can never
    // pick this overload.
    internal SquadPacket(in SupplyEvidence evidence, SquadPacketKind kind, ulong sender, uint generation, uint version)
    {
        Kind = kind; Sender = sender; Generation = generation; Version = version; Snapshot = default; Kinds = default;
        Receipt = default; ScanEstimate = default; Penetration = default; Evidence = evidence;
    }

    public bool IsOurs { get { return Kind != SquadPacketKind.Foreign; } }
}

// The wire format of the squad channel, kept free of Unity, SNet and Harmony so every length and version
// rule is asserted headlessly. The one thing this used to get wrong is the length: the receive prefix is
// handed the packet's declared size as well as the backing array, and the array the game caches is at
// least as large as the packet - often larger. Every bound below is therefore taken from the declared
// length, and the array is only checked to be at least that long.
//
//   key(2) magic(4) kind(2) protocol(4) generation(4) | body
//
// The generation is the host's run counter: it is bumped when a new expedition starts, so a packet that
// was still in flight from the previous run cannot land in the new run's counters.
public static class SquadPackets
{
    // Above the range the replication layer assigns to itself, so no vanilla replicator answers to it.
    public const ushort Key = 0xFFFE;
    public const int HeaderBytes = 16;
    public const int HelloBodyBytes = 8;                       // the sender's own lookup
    public const int MaxPacketBytes = 4096;                   // a sanity bound, not a protocol limit
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("CMPL");

    public static int HelloBytes { get { return HeaderBytes + HelloBodyBytes; } }
    public static int SnapshotBytes { get { return HeaderBytes + SyncProtocol.SnapshotSize; } }

    // 1.19.34: `ulong owner + four counts`, one packet of its own (see `SyncProtocol.SupplyKinds`).
    public static int SupplyKindsBytes { get { return HeaderBytes + SyncProtocol.SupplyKindsSize; } }

    // 1.19.77: `ulong giver + ulong recipient + uint count`, one packet of its own (see `MedicalReceipt`).
    public static int MedicalReceiptBytes { get { return HeaderBytes + SyncProtocol.MedicalReceiptSize; } }

    // 1.19.78: `ulong owner + uint rounds`, one packet of its own (see `ScanRoundEstimate`).
    public static int ScanRoundEstimateBytes { get { return HeaderBytes + SyncProtocol.ScanRoundEstimateSize; } }
    // 1.19.80: `ulong owner + long hits + long pellets + uint run + byte observed`, one packet of its own (see
    // `SyncProtocol.PenetrationReportSize`).
    public static int PenetrationReportBytes { get { return HeaderBytes + SyncProtocol.PenetrationReportSize; } }
    // 1.20: fixed 34-byte supply evidence body (see `SupplyEvidence`), one packet of its own.
    public static int SupplyEvidenceBytes { get { return HeaderBytes + SyncProtocol.SupplyEvidenceSize; } }

    public static byte[] Hello(ulong sender, uint generation, uint version)
    {
        var packet = new byte[HelloBytes];
        WriteHeader(packet, SyncProtocol.KindHello, generation, version);
        WriteU64(packet, HeaderBytes, sender);
        return packet;
    }

    public static byte[] Snapshot(in SyncSnapshot snapshot, uint generation, uint version)
    {
        byte[] body = SyncProtocol.Encode(snapshot);
        var packet = new byte[HeaderBytes + body.Length];
        WriteHeader(packet, SyncProtocol.KindSnapshot, generation, version);
        Buffer.BlockCopy(body, 0, packet, HeaderBytes, body.Length);
        return packet;
    }

    // 1.19.34: the pack kinds, one packet beside the snapshot. Same envelope, same key and magic, same protocol
    // version - a v8 peer reads the header, does not know the kind, answers `Unknown` and consumes it.
    public static byte[] SupplyKinds(in SyncProtocol.SupplyKinds kinds, uint generation, uint version)
    {
        byte[] body = SyncProtocol.EncodeSupplyKinds(kinds);
        var packet = new byte[HeaderBytes + body.Length];
        WriteHeader(packet, SyncProtocol.KindSupplyKinds, generation, version);
        Buffer.BlockCopy(body, 0, packet, HeaderBytes, body.Length);
        return packet;
    }

    // 1.19.77: the medical receipt, one packet beside the row. Same envelope, same key, magic and protocol version -
    // a peer that knows kind 3 but not kind 4 reads the header, answers `Unknown` and consumes it, so no row, no pack
    // kind and no other packet of this build changes shape or meaning.
    public static byte[] MedicalReceiptPacket(in MedicalReceipt receipt, uint generation, uint version)
    {
        byte[] body = SyncProtocol.EncodeMedicalReceipt(receipt);
        var packet = new byte[HeaderBytes + body.Length];
        WriteHeader(packet, SyncProtocol.KindMedicalReceipt, generation, version);
        Buffer.BlockCopy(body, 0, packet, HeaderBytes, body.Length);
        return packet;
    }

    // 1.19.78: the host's grouping, one packet beside the row. Same envelope, same key, magic and protocol version - a
    // peer that knows kinds 1-4 but not kind 5 reads the header, answers `Unknown` and consumes it, so no row, pack kind,
    // receipt or greeting of this build changes shape or meaning.
    public static byte[] ScanRoundEstimatePacket(in ScanRoundEstimate estimate, uint generation, uint version)
    {
        byte[] body = SyncProtocol.EncodeScanRoundEstimate(estimate);
        var packet = new byte[HeaderBytes + body.Length];
        WriteHeader(packet, SyncProtocol.KindScanRoundEstimate, generation, version);
        Buffer.BlockCopy(body, 0, packet, HeaderBytes, body.Length);
        return packet;
    }
    // 1.19.80: one player's own penetration pair, one packet beside that player's row. Same envelope, same key, magic
    // and protocol version - a peer that knows kinds 1-5 but not kind 6 reads the header, answers `Unknown` and consumes
    // it, so no row, pack kind, receipt or greeting of this build changes shape or meaning.
    public static byte[] PenetrationReportPacket(in PenetrationReport report, uint generation, uint version)
    {
        byte[] body = SyncProtocol.EncodePenetrationReport(report);
        var packet = new byte[HeaderBytes + body.Length];
        WriteHeader(packet, SyncProtocol.KindPenetrationReport, generation, version);
        Buffer.BlockCopy(body, 0, packet, HeaderBytes, body.Length);
        return packet;
    }
    // 1.20: one small supply evidence report, one packet beside the rows. Same envelope, key, magic and protocol
    // version - a peer that knows kinds 1..6 reads the header, answers `Unknown` and consumes it. Fail closed: an
    // unusable body or a header generation different from SenderRun builds nothing (null) and never reaches the wire.
    public static byte[] SupplyEvidencePacket(in SupplyEvidence evidence, uint generation, uint version)
    {
        if (!evidence.IsUsable || generation != evidence.SenderRun) return null;
        byte[] body = SyncProtocol.EncodeSupplyEvidence(evidence);
        var packet = new byte[HeaderBytes + body.Length];
        WriteHeader(packet, SyncProtocol.KindSupplyEvidence, generation, version);
        Buffer.BlockCopy(body, 0, packet, HeaderBytes, body.Length);
        return packet;
    }

    // The whole decision, from raw bytes to a decoded packet. `length` is what the network layer declared;
    // `buffer` may be longer. Nothing past `length` is ever read.
    public static SquadPacket Parse(byte[] buffer, int length)
    {
        if (buffer == null) return new SquadPacket(SquadPacketKind.Foreign, 0, 0, 0, default);
        if (length < 6 || length > MaxPacketBytes || buffer.Length < length) return new SquadPacket(SquadPacketKind.Foreign, 0, 0, 0, default);
        // Own key and magic first: a packet that is not ours is never touched, so another mod's channel
        // and the game's own traffic pass through exactly as before.
        if (ReadU16(buffer, 0) != Key) return new SquadPacket(SquadPacketKind.Foreign, 0, 0, 0, default);
        for (int index = 0; index < Magic.Length; index++)
            if (buffer[2 + index] != Magic[index]) return new SquadPacket(SquadPacketKind.Foreign, 0, 0, 0, default);
        if (length < HeaderBytes) return new SquadPacket(SquadPacketKind.Malformed, 0, 0, 0, default);

        ushort kind = ReadU16(buffer, 6);
        uint protocol = ReadU32(buffer, 8);
        uint generation = ReadU32(buffer, 12);
        if (protocol != SyncProtocol.Version) return new SquadPacket(SquadPacketKind.VersionMismatch, 0, generation, protocol, default);
        switch (kind)
        {
            case SyncProtocol.KindHello:
                // Exactly one body, not at least one: the envelope states how many bytes it carries, and a hello
                // that carries anything else is a build that disagrees about the format. It is consumed either
                // way (Kind != Foreign), so a malformed packet of ours never falls through to the game.
                if (length != HelloBytes) return new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
                return new SquadPacket(SquadPacketKind.Hello, ReadU64(buffer, HeaderBytes), generation, protocol, default);
            case SyncProtocol.KindSnapshot:
                // The length the packet declares is what the network layer actually received; the backing array
                // may be larger, so the body is that declared remainder and nothing else. A body of any other
                // size is refused rather than decoded through the first N bytes of whatever it holds.
                if (length - HeaderBytes != SyncProtocol.SnapshotSize)
                    return new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
                return SyncProtocol.Decode(buffer, HeaderBytes, length - HeaderBytes, out SyncSnapshot snapshot)
                    ? new SquadPacket(SquadPacketKind.Snapshot, 0, generation, protocol, snapshot)
                    : new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
            case SyncProtocol.KindSupplyKinds:
                // The same exact-length rule as the snapshot: one body, and a body that does not decode into a block
                // which adds up is a build that disagrees with itself. Either way the packet is consumed.
                if (length - HeaderBytes != SyncProtocol.SupplyKindsSize)
                    return new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
                return SyncProtocol.DecodeSupplyKinds(buffer, HeaderBytes, length - HeaderBytes, out SyncProtocol.SupplyKinds kinds)
                    ? new SquadPacket(SquadPacketKind.SupplyKinds, 0, generation, protocol, default, kinds)
                    : new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
            case SyncProtocol.KindMedicalReceipt:
                // The same exact-length rule once more. A body that does not decode into a receipt this build would
                // accept is a disagreement about the format, and the packet is consumed either way.
                if (length - HeaderBytes != SyncProtocol.MedicalReceiptSize)
                    return new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
                return SyncProtocol.DecodeMedicalReceipt(buffer, HeaderBytes, length - HeaderBytes, out MedicalReceipt receipt)
                    ? new SquadPacket(receipt, SquadPacketKind.MedicalReceipt, 0, generation, protocol)
                    : new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
            case SyncProtocol.KindScanRoundEstimate:
                // The same exact-length rule again. A body that does not decode into a grouping this build would accept is
                // a disagreement about the format, and the packet is consumed either way.
                if (length - HeaderBytes != SyncProtocol.ScanRoundEstimateSize)
                    return new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
                return SyncProtocol.DecodeScanRoundEstimate(buffer, HeaderBytes, length - HeaderBytes, out ScanRoundEstimate grouping)
                    ? new SquadPacket(grouping, SquadPacketKind.ScanRoundEstimate, 0, generation, protocol)
                    : new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
            case SyncProtocol.KindPenetrationReport:
                // The same exact-length rule again. A body that does not decode into a pair this build would accept is
                // a disagreement about the format, and the packet is consumed either way.
                if (length - HeaderBytes != SyncProtocol.PenetrationReportSize)
                    return new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
                return SyncProtocol.DecodePenetrationReport(buffer, HeaderBytes, length - HeaderBytes, out PenetrationReport pair)
                    ? new SquadPacket(pair, SquadPacketKind.PenetrationReport, 0, generation, protocol)
                    : new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
            case SyncProtocol.KindSupplyEvidence:
                // The same exact-length and self-checking rule as kinds 3-6, plus the header generation must equal the
                // payload's SenderRun: a relayed or re-stamped packet is refused as Malformed and consumed either way.
                if (length - HeaderBytes != SyncProtocol.SupplyEvidenceSize)
                    return new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
                if (!SyncProtocol.DecodeSupplyEvidence(buffer, HeaderBytes, length - HeaderBytes, out SupplyEvidence evidence)
                    || evidence.SenderRun != generation)
                    return new SquadPacket(SquadPacketKind.Malformed, 0, generation, protocol, default);
                return new SquadPacket(evidence, SquadPacketKind.SupplyEvidence, 0, generation, protocol);
            default:
                return new SquadPacket(SquadPacketKind.Unknown, 0, generation, protocol, default);
        }
    }

    // How many bytes the envelope in `buffer` actually occupies, as the envelope itself states it: the key,
    // the magic and the kind decide it, never the caller's buffer.
    //
    // This exists for the one caller that cannot be told a packet's length. GTFO-API hands its free-sized
    // handler `packetData.Length - HeaderSize` (NetworkAPI_Impl.HandlePacket), where `packetData` is the
    // array the game's replication layer cached - the same array that is at least as long as the packet and
    // often longer, which is why the raw byte channel is read against the declared `size` and never against
    // `buffer.Length`. A payload carrying that pad has to be read as the packet the envelope names, or every
    // packet of ours arriving over GTFO-API is refused as `Malformed` and the two machines exchange nothing:
    // the padded body is not exactly one snapshot, so the exact-length rule that protects the struct fails
    // on a pad rather than on a disagreement about the format.
    //
    // The pad itself is never read. Zero means "no complete header of ours here", and the caller then parses
    // what it was handed, which stays `Malformed` and still counts as a packet of ours.
    public static int FramedLength(byte[] buffer, int available)
    {
        if (buffer == null) return 0;
        if (available < 0 || available > buffer.Length) available = buffer.Length;
        if (available < HeaderBytes) return 0;
        if (ReadU16(buffer, 0) != Key) return 0;
        for (int index = 0; index < Magic.Length; index++)
            if (buffer[2 + index] != Magic[index]) return 0;
        // A header that names a kind the payload cannot hold in full is not a framed packet: zero is
        // returned so the caller parses what it has and the packet is reported as `Malformed`, which is what
        // a truncated packet is - never read as if the missing bytes had arrived.
        int framed;
        switch (ReadU16(buffer, 6))
        {
            case SyncProtocol.KindHello: framed = HelloBytes; break;
            case SyncProtocol.KindSnapshot: framed = SnapshotBytes; break;
            // 1.19.34: the pack kinds ride in their own packet, so a build that does not know the kind still frames it
            // when it can, and one that does not know it at all answers `Unknown` and consumes it (see `Parse`).
            case SyncProtocol.KindSupplyKinds: framed = SupplyKindsBytes; break;
            case SyncProtocol.KindMedicalReceipt: framed = MedicalReceiptBytes; break;
            // 1.19.78: the host's grouping of one player's confirmed marks, framed by its own kind so a build that does
            // not know it still measures the packet and answers `Unknown`.
            case SyncProtocol.KindScanRoundEstimate: framed = ScanRoundEstimateBytes; break;
            // 1.19.80: one player's own penetration pair, framed by its own kind for the same reason.
            case SyncProtocol.KindPenetrationReport: framed = PenetrationReportBytes; break;
            // 1.20: supply evidence is framed by its own kind and length for the same reason.
            case SyncProtocol.KindSupplyEvidence: framed = SupplyEvidenceBytes; break;
            default: return 0;
        }
        return available >= framed ? framed : 0;
    }

    private static void WriteHeader(byte[] packet, ushort kind, uint generation, uint version)
    {
        WriteU16(packet, 0, Key);
        for (int index = 0; index < Magic.Length; index++) packet[2 + index] = Magic[index];
        WriteU16(packet, 6, kind);
        WriteU32(packet, 8, version);
        WriteU32(packet, 12, generation);
    }

    private static void WriteU16(byte[] buffer, int at, ushort value)
    {
        buffer[at] = (byte)value; buffer[at + 1] = (byte)(value >> 8);
    }

    private static void WriteU32(byte[] buffer, int at, uint value)
    {
        for (int index = 0; index < 4; index++) buffer[at + index] = (byte)(value >> (8 * index));
    }

    private static void WriteU64(byte[] buffer, int at, ulong value)
    {
        for (int index = 0; index < 8; index++) buffer[at + index] = (byte)(value >> (8 * index));
    }

    private static ushort ReadU16(byte[] buffer, int at) => (ushort)(buffer[at] | buffer[at + 1] << 8);

    private static uint ReadU32(byte[] buffer, int at)
    {
        uint value = 0;
        for (int index = 0; index < 4; index++) value |= (uint)buffer[at + index] << (8 * index);
        return value;
    }

    private static ulong ReadU64(byte[] buffer, int at)
    {
        ulong value = 0;
        for (int index = 0; index < 8; index++) value |= (ulong)buffer[at + index] << (8 * index);
        return value;
    }
}
