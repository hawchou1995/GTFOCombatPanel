using System;
using System.Reflection;
using System.Runtime.InteropServices;
using HawChow.GTFOCombatPanel;
using SNetwork;

// Supply evidence wire (CMPL v8, kind 7): an independent small packet beside the v8 rows. Every assertion drives the
// shipped encoder/decoder, the shipped parser/framer and the shipped transport receive/send paths; nothing here
// changes or relaxes the v8 snapshot or the old kinds 1..6.
internal static partial class Program
{
    private static SupplyEvidence SupplyEvidenceSample(ulong owner = 0x502UL)
        => new SupplyEvidence
        {
            Owner = owner, SenderRun = 5U, RecipientRun = 7U, Revision = 2U,
            Ammo = 3U, Tool = 0U, Medical = 1U, Known = 5, Flags = 0
        };

    private static SupplyEvidence SupplyMedicalContribution(ulong owner, uint medical, byte known = 4)
        => new SupplyEvidence
        {
            Owner = owner, SenderRun = 5U, RecipientRun = 7U, Revision = 3U,
            Ammo = 0U, Tool = 0U, Medical = medical, Known = known, Flags = 2
        };

    private static byte[] SupplyWithU32(byte[] packet, int at, uint value)
    {
        var copy = (byte[])packet.Clone();
        for (int index = 0; index < 4; index++) copy[at + index] = (byte)(value >> (8 * index));
        return copy;
    }

    private static uint SupplyAt(byte[] packet, int at)
    {
        uint value = 0;
        for (int index = 0; index < 4; index++) value |= (uint)packet[at + index] << (8 * index);
        return value;
    }

    private static void RunSupplyEvidenceWireScenarios()
    {
        const ulong host = 0xA1UL, guest = 0xA2UL, other = 0xA3UL;
        // Keep a clean queue and route memory: this entry may be called first in Main or beside the other suites.
        SquadNet.MaySend = null;
        SquadNet.OnSupplyEvidence = null;
        SquadNet.OnProtocolMismatch = null;
        SquadNet.LocalEpoch = null;
        SquadNet.SetReceiving(false);
        SquadNet.SetReceiving(true);
        SquadNet.Drain();
        SquadNet.ResetRoutes();


        // ---- 1. protocol constants and layout: old v8 world byte-for-byte unchanged ----
        Check(SyncProtocol.Version == 8U, "SE constants: CMPL Version stays 8 (kind 7 does not bump the protocol)");
        Check(SyncProtocol.KindHello == 1 && SyncProtocol.KindSnapshot == 2 && SyncProtocol.KindSupplyKinds == 3
              && SyncProtocol.KindMedicalReceipt == 4 && SyncProtocol.KindScanRoundEstimate == 5
              && SyncProtocol.KindPenetrationReport == 6 && SyncProtocol.KindSupplyEvidence == 7,
            "SE constants: old kinds 1..6 are not renumbered and supply evidence is the new independent kind 7");
        Check(SquadPackets.HeaderBytes == 16 && SquadPackets.HelloBytes == 24 && SquadPackets.SnapshotBytes == 376
              && SquadPackets.SupplyKindsBytes == 16 + SyncProtocol.SupplyKindsSize
              && SquadPackets.MedicalReceiptBytes == 16 + SyncProtocol.MedicalReceiptSize
              && SquadPackets.ScanRoundEstimateBytes == 16 + SyncProtocol.ScanRoundEstimateSize
              && SquadPackets.PenetrationReportBytes == 16 + SyncProtocol.PenetrationReportSize
              && SquadPackets.SupplyEvidenceBytes == 16 + SyncProtocol.SupplyEvidenceSize,
            "SE constants: every old packet size and the v8 row size (376) are unchanged; kind 7 declares its own length");
        Check(SyncProtocol.SupplyEvidenceSize == Marshal.SizeOf<SupplyEvidence>() && SyncProtocol.SupplyEvidenceSize == 34,
            "SE layout: SupplyEvidenceSize is the native size of the Pack=1 struct and is 34 bytes (no alignment padding)");
        Check((int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.Owner)) == 0
              && (int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.SenderRun)) == 8
              && (int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.RecipientRun)) == 12
              && (int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.Revision)) == 16
              && (int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.Ammo)) == 20
              && (int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.Tool)) == 24
              && (int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.Medical)) == 28
              && (int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.Known)) == 32
              && (int)Marshal.OffsetOf<SupplyEvidence>(nameof(SupplyEvidence.Flags)) == 33,
            "SE layout: field order is Owner, SenderRun, RecipientRun, Revision, Ammo, Tool, Medical, Known, Flags (Pack=1)");
        Check((int)SquadPacketKind.Foreign == 0 && (int)SquadPacketKind.Malformed == 1 && (int)SquadPacketKind.VersionMismatch == 2
              && (int)SquadPacketKind.Hello == 3 && (int)SquadPacketKind.Snapshot == 4 && (int)SquadPacketKind.SupplyKinds == 5
              && (int)SquadPacketKind.MedicalReceipt == 6 && (int)SquadPacketKind.ScanRoundEstimate == 7
              && (int)SquadPacketKind.PenetrationReport == 8 && (int)SquadPacketKind.Unknown == 9
              && (int)SquadPacketKind.SupplyEvidence == 10 && (int)SquadPacketKind.SupplyEvidence != (int)SquadPacketKind.Unknown,
            "SE enum: existing SquadPacketKind numeric values (Unknown stays 9) are unchanged; SupplyEvidence is appended after Unknown and stays separate from wire kind 7");

        // ---- 2. struct usability: what may cross the wire ----
        SupplyEvidence self = SupplyEvidenceSample();
        Check(self.IsUsable, "SE usable: a self report with mixed known bits and a positive unknown lower bound is usable");
        Check(new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U,
            Ammo = 4U, Tool = 0U, Medical = 0U, Known = 7, Flags = 1
        }.IsUsable, "SE usable: host aggregation (Flags=1) is usable and counts may be zero when known");
        SupplyEvidence withdrawal = default;
        withdrawal.Owner = guest; withdrawal.SenderRun = 1U; withdrawal.RecipientRun = 2U; withdrawal.Revision = 9U;
        Check(withdrawal.Known == 0 && withdrawal.Ammo == 0U && withdrawal.Tool == 0U && withdrawal.Medical == 0U && withdrawal.Flags == 0
              && withdrawal.IsUsable,
            "SE usable: Known=0 all-zero self report is accepted deliberately, as the withdrawal of a previous claim");
        Check(new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 2U,
            Ammo = 0U, Tool = 0U, Medical = 0U, Known = 0, Flags = 1
        }.IsUsable, "SE usable: host aggregation may withdraw the same way (Flags=1, Known=0, all counts zero)");
        Check(new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 2U,
            Ammo = 0U, Tool = 0U, Medical = 0U, Known = 0, Flags = 0
        }.IsUsable, "SE usable: Known=0 with all-zero counts is the withdrawal form");
        Check(new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 3U,
            Ammo = 0U, Tool = 0U, Medical = 0U, Known = 7, Flags = 0
        }.IsUsable, "SE usable: confirmed zero (Known=7, every count zero) is still usable");
        Check(new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 3U,
            Ammo = 2U, Tool = 1U, Medical = 3U, Known = 0, Flags = 0
        }.IsUsable && new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 3U,
            Ammo = 2U, Tool = 1U, Medical = 3U, Known = 0, Flags = 1
        }.IsUsable,
            "SE usable: Known=0 with trusted positive counts is a usable lower bound for Flags=0 and Flags=1");
        Check(SupplyMedicalContribution(guest, 2U).IsUsable,
            "SE usable: Flags=2 applier contribution with Known=4 and a positive medical count is usable");
        Check(SupplyMedicalContribution(guest, 0U, 0).IsUsable,
            "SE usable: Flags=2 with Known=0 and explicit zero medical is usable (zero contribution / withdrawal)");
        Check(SupplyMedicalContribution(guest, 2U, 0).IsUsable,
            "SE usable: Flags=2 with Known=0 and a positive medical count is a usable lower bound");
        Check(SupplyMedicalContribution(guest, 0U, 4).IsUsable,
            "SE usable: Flags=2 with Known=4 and explicit zero medical is usable");
        Check(new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U,
            Ammo = SupplyEvidence.MaxCount, Tool = SupplyEvidence.MaxCount, Medical = SupplyEvidence.MaxCount,
            Known = 7, Flags = 0
        }.IsUsable, "SE usable: each count at the ceiling (4096 = MedicalReceipt.MaxCount) is accepted");

        Check(!new SupplyEvidence
        {
            Owner = 0UL, SenderRun = 1U, RecipientRun = 2U, Revision = 1U, Known = 7, Flags = 0
        }.IsUsable, "SE usable: Owner 0 is refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 0U, RecipientRun = 2U, Revision = 1U, Known = 7, Flags = 0
        }.IsUsable, "SE usable: SenderRun 0 is refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 0U, Revision = 1U, Known = 7, Flags = 0
        }.IsUsable, "SE usable: RecipientRun 0 is refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 0U, Known = 7, Flags = 0
        }.IsUsable, "SE usable: Revision 0 is refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U, Ammo = 1U, Known = 0x08, Flags = 0
        }.IsUsable && !new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U, Ammo = 1U, Known = 0x11, Flags = 0
        }.IsUsable, "SE usable: any Known bit above the low three is refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U, Ammo = 1U, Known = 1, Flags = 3
        }.IsUsable && !new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U, Ammo = 1U, Known = 1, Flags = 255
        }.IsUsable, "SE usable: Flags outside 0..2 is refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U, Ammo = SupplyEvidence.MaxCount + 1U, Known = 1, Flags = 0
        }.IsUsable && !new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U, Tool = uint.MaxValue, Known = 2, Flags = 0
        }.IsUsable && !new SupplyEvidence
        {
            Owner = guest, SenderRun = 1U, RecipientRun = 2U, Revision = 1U, Medical = SupplyEvidence.MaxCount + 1U, Known = 4, Flags = 0
        }.IsUsable, "SE usable: counts above 4096 (including uint.MaxValue) are refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 5U, RecipientRun = 7U, Revision = 3U, Ammo = 1U, Medical = 1U, Known = 4, Flags = 2
        }.IsUsable, "SE usable: Flags=2 with a non-zero Ammo is refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 5U, RecipientRun = 7U, Revision = 3U, Tool = 1U, Medical = 1U, Known = 4, Flags = 2
        }.IsUsable, "SE usable: Flags=2 with a non-zero Tool is refused");
        Check(!new SupplyEvidence
        {
            Owner = guest, SenderRun = 5U, RecipientRun = 7U, Revision = 3U, Medical = 1U, Known = 1, Flags = 2
        }.IsUsable && !new SupplyEvidence
        {
            Owner = guest, SenderRun = 5U, RecipientRun = 7U, Revision = 3U, Medical = 1U, Known = 2, Flags = 2
        }.IsUsable && !new SupplyEvidence
        {
            Owner = guest, SenderRun = 5U, RecipientRun = 7U, Revision = 3U, Medical = 1U, Known = 5, Flags = 2
        }.IsUsable && !new SupplyEvidence
        {
            Owner = guest, SenderRun = 5U, RecipientRun = 7U, Revision = 3U, Medical = 1U, Known = 7, Flags = 2
        }.IsUsable, "SE usable: Flags=2 allows Known only 0 or 4");
        Check(!SupplyMedicalContribution(guest, SupplyEvidence.MaxCount + 1U).IsUsable,
            "SE usable: Flags=2 medical contribution above 4096 is refused");

        // ---- 3. EncodeSupplyEvidence / DecodeSupplyEvidence: exact, self-checking ----
        var mixed = new SupplyEvidence
        {
            Owner = guest, SenderRun = 11U, RecipientRun = 13U, Revision = 4U,
            Ammo = 2U, Tool = 6U, Medical = 0U, Known = 1, Flags = 0
        };
        byte[] body = SyncProtocol.EncodeSupplyEvidence(mixed);
        Check(body != null && body.Length == SyncProtocol.SupplyEvidenceSize && body.Length == 34,
            "SE codec: EncodeSupplyEvidence emits exactly SupplyEvidenceSize (34) bytes, never the padded struct size");
        Check(body[0] == (byte)guest && body[8] == 11 && body[12] == 13 && body[16] == 4
              && body[20] == 2 && body[24] == 6 && body[28] == 0 && body[32] == 1 && body[33] == 0,
            "SE codec: fields sit at fixed little-endian offsets (Owner@0, SenderRun@8, ..., Known@32, Flags@33) with no padding");
        Check(SyncProtocol.DecodeSupplyEvidence(body, 0, body.Length, out SupplyEvidence round)
              && round.Owner == guest && round.SenderRun == 11U && round.RecipientRun == 13U && round.Revision == 4U
              && round.Ammo == 2U && round.Tool == 6U && round.Medical == 0U && round.Known == 1 && round.Flags == 0,
            "SE codec: decode returns every field identically, including an unconfirmed positive lower bound (Tool=6, Known=1)");
        Check(!SyncProtocol.DecodeSupplyEvidence(body, 0, body.Length - 1, out _)
              && !SyncProtocol.DecodeSupplyEvidence(body, 0, body.Length + 1, out _)
              && !SyncProtocol.DecodeSupplyEvidence(null, 0, body.Length, out _)
              && !SyncProtocol.DecodeSupplyEvidence(body, -1, body.Length, out _)
              && !SyncProtocol.DecodeSupplyEvidence(body, 1, body.Length, out _)
              && !SyncProtocol.DecodeSupplyEvidence(new byte[body.Length - 1], 0, body.Length, out _),
            "SE codec: null, wrong count, negative/out-of-range offset or short buffer are all refused");
        byte[] invalidBody = SyncProtocol.EncodeSupplyEvidence(new SupplyEvidence
        {
            Owner = guest, SenderRun = 11U, RecipientRun = 13U, Revision = 4U, Ammo = 2U, Known = 0x80, Flags = 0
        });
        Check(!SyncProtocol.DecodeSupplyEvidence(invalidBody, 0, invalidBody.Length, out SupplyEvidence refused)
              && refused.Owner == 0UL && refused.SenderRun == 0U,
            "SE codec: a body that decodes into an unusable struct is refused and leaves the output defaulted");

        // ---- 4. packet framing and parse: one independent kind, exact body, header generation == SenderRun ----
        SupplyEvidence sample = SupplyEvidenceSample(guest);
        byte[] packet = SquadPackets.SupplyEvidencePacket(sample, sample.SenderRun, SyncProtocol.Version);
        Check(packet != null && packet.Length == SquadPackets.SupplyEvidenceBytes && packet.Length == 50,
            "SE wire: SupplyEvidencePacket emits one 50-byte packet (16-byte envelope + 34-byte body)");
        Check(BitConverter.ToUInt16(packet, 0) == SquadPackets.Key
              && packet[2] == (byte)'C' && packet[3] == (byte)'M' && packet[4] == (byte)'P' && packet[5] == (byte)'L'
              && BitConverter.ToUInt16(packet, 6) == 7 && BitConverter.ToUInt32(packet, 8) == SyncProtocol.Version
              && BitConverter.ToUInt32(packet, 12) == sample.SenderRun,
            "SE wire: envelope carries key FFFE, magic CMPL, kind 7, protocol 8, generation = SenderRun");
        Check(SquadPackets.FramedLength(packet, packet.Length) == packet.Length
              && SquadPackets.FramedLength(packet, packet.Length + 17) == packet.Length,
            "SE framer: FramedLength states the kind-7 length, with or without API pad");
        Check(SquadPackets.FramedLength(packet, packet.Length - 1) == 0
              && SquadPackets.FramedLength(new byte[] { 0, 1, 2 }, 3) == 0,
            "SE framer: a truncated kind-7 header is not framed and a short foreign buffer is not framed");
        SquadPacket decoded = SquadPackets.Parse(packet, packet.Length);
        Check(decoded.Kind == SquadPacketKind.SupplyEvidence && decoded.IsOurs && decoded.Sender == 0UL
              && decoded.Generation == sample.SenderRun && decoded.Version == SyncProtocol.Version
              && decoded.Evidence.Owner == sample.Owner && decoded.Evidence.SenderRun == sample.SenderRun
              && decoded.Evidence.RecipientRun == sample.RecipientRun && decoded.Evidence.Revision == sample.Revision
              && decoded.Evidence.Ammo == sample.Ammo && decoded.Evidence.Tool == sample.Tool
              && decoded.Evidence.Medical == sample.Medical && decoded.Evidence.Known == sample.Known
              && decoded.Evidence.Flags == sample.Flags,
            "SE wire: Parse returns SupplyEvidence, IsOurs, no payload sender, and every field identical");
        Check(decoded.Snapshot.Owner == 0UL && decoded.Kinds.Owner == 0UL && decoded.Receipt.Giver == 0UL
              && decoded.ScanEstimate.Owner == 0UL && decoded.Penetration.Owner == 0UL,
            "SE wire: the old body slots stay zero on a SupplyEvidence packet");
        Check(SquadPackets.Parse(packet, packet.Length - 1).Kind == SquadPacketKind.Malformed
              && SquadPackets.Parse(Padded(packet, 1), packet.Length + 1).Kind == SquadPacketKind.Malformed
              && SquadPackets.Parse(Padded(packet, 64), packet.Length + 64).Kind == SquadPacketKind.Malformed,
            "SE wire: a short, long or padded kind-7 body is Malformed (exact-length rule, still consumed)");
        byte[] mismatched = SupplyWithU32(packet, 12, sample.SenderRun + 1U);
        Check(SquadPackets.Parse(mismatched, mismatched.Length).Kind == SquadPacketKind.Malformed,
            "SE wire: header generation different from the payload SenderRun is Malformed");
        byte[] corruptOwner = (byte[])packet.Clone();
        for (int index = 16; index < 24; index++) corruptOwner[index] = 0;
        byte[] corruptKnown = (byte[])packet.Clone();
        corruptKnown[16 + 32] = 0x40;
        byte[] corruptCount = SupplyWithU32(packet, 16 + 20, SupplyEvidence.MaxCount + 1U);
        Check(SquadPackets.Parse(corruptOwner, corruptOwner.Length).Kind == SquadPacketKind.Malformed
              && SquadPackets.Parse(corruptKnown, corruptKnown.Length).Kind == SquadPacketKind.Malformed
              && SquadPackets.Parse(corruptCount, corruptCount.Length).Kind == SquadPacketKind.Malformed,
            "SE wire: a body with Owner 0, an unknown Known bit or an out-of-range count is Malformed");
        byte[] wrongProtocol = SupplyWithU32(packet, 8, SyncProtocol.Version - 1U);
        Check(SquadPackets.Parse(wrongProtocol, wrongProtocol.Length).Kind == SquadPacketKind.VersionMismatch
              && SquadPackets.FramedLength(wrongProtocol, wrongProtocol.Length) == packet.Length,
            "SE wire: kind 7 with another protocol is refused by name (VersionMismatch), still framed by kind");
        Check(SquadPackets.Parse(new byte[SquadPackets.HeaderBytes], SquadPackets.HeaderBytes).Kind != SquadPacketKind.SupplyEvidence
              && SquadPackets.Parse(null, 0).Kind == SquadPacketKind.Foreign
              && SquadPackets.Parse(packet, 0).Kind == SquadPacketKind.Foreign,
            "SE wire: header-only/null/zero-length input never yields SupplyEvidence");

        // ---- 5. sender-side packet builder fails closed ----
        Check(SquadPackets.SupplyEvidencePacket(sample, sample.SenderRun + 1U, SyncProtocol.Version) == null,
            "SE build: generation different from SenderRun builds nothing");
        Check(SquadPackets.SupplyEvidencePacket(default, 0U, SyncProtocol.Version) == null
              && SquadPackets.SupplyEvidencePacket(new SupplyEvidence { Owner = guest, SenderRun = 5U, RecipientRun = 7U, Flags = 0 }, 5U, SyncProtocol.Version) == null,
            "SE build: unusable evidence (zero revision / zero SenderRun or RecipientRun) builds nothing");
        byte[] medicalPacket = SquadPackets.SupplyEvidencePacket(SupplyMedicalContribution(guest, 2U), 5U, SyncProtocol.Version);
        SquadPacket parsedMedical = SquadPackets.Parse(medicalPacket, medicalPacket.Length);
        Check(medicalPacket != null && parsedMedical.Kind == SquadPacketKind.SupplyEvidence
              && parsedMedical.Evidence.Flags == 2 && parsedMedical.Evidence.Owner == guest
              && parsedMedical.Evidence.Medical == 2U && parsedMedical.Evidence.SenderRun == 5U,
            "SE build: a Flags=2 applier contribution names only the beneficiary Owner; sender is not in the payload");
        byte[] zeroPacket = SquadPackets.SupplyEvidencePacket(withdrawal, withdrawal.SenderRun, SyncProtocol.Version);
        SquadPacket parsedZero = SquadPackets.Parse(zeroPacket, zeroPacket.Length);
        Check(zeroPacket != null && parsedZero.Kind == SquadPacketKind.SupplyEvidence
              && parsedZero.Evidence.Known == 0 && parsedZero.Evidence.Ammo == 0U && parsedZero.Evidence.Tool == 0U
              && parsedZero.Evidence.Medical == 0U && parsedZero.Evidence.Revision == 9U,
            "SE build: Known=0 all-zero withdrawal still survives the wire with its revision");

        // ---- 6. old kinds 1..6 and unknown extension kinds are untouched ----
        byte[] hello = SquadPackets.Hello(host, 3U, SyncProtocol.Version);
        byte[] row = SquadPackets.Snapshot(new SyncSnapshot { Owner = guest }, 3U, SyncProtocol.Version);
        byte[] kindsPacket = SquadPackets.SupplyKinds(new SyncProtocol.SupplyKinds { Owner = guest, Total = 2U, Ammo = 1U, Tool = 1U }, 3U, SyncProtocol.Version);
        byte[] receiptPacket = SquadPackets.MedicalReceiptPacket(new MedicalReceipt { Giver = host, Recipient = guest, Count = 2U }, 3U, SyncProtocol.Version);
        byte[] scanPacket = SquadPackets.ScanRoundEstimatePacket(new ScanRoundEstimate { Owner = guest, Rounds = 3U, SenderRun = 3U }, 3U, SyncProtocol.Version);
        byte[] pairPacket = SquadPackets.PenetrationReportPacket(new PenetrationReport { Owner = guest, Hits = 4L, Pellets = 2L, SenderRun = 3U, Observed = 1 }, 3U, SyncProtocol.Version);
        Check(SquadPackets.Parse(hello, hello.Length).Kind == SquadPacketKind.Hello
              && SquadPackets.Parse(row, row.Length).Kind == SquadPacketKind.Snapshot
              && SquadPackets.Parse(kindsPacket, kindsPacket.Length).Kind == SquadPacketKind.SupplyKinds
              && SquadPackets.Parse(receiptPacket, receiptPacket.Length).Kind == SquadPacketKind.MedicalReceipt
              && SquadPackets.Parse(scanPacket, scanPacket.Length).Kind == SquadPacketKind.ScanRoundEstimate
              && SquadPackets.Parse(pairPacket, pairPacket.Length).Kind == SquadPacketKind.PenetrationReport
              && SquadPackets.FramedLength(row, row.Length) == SquadPackets.SnapshotBytes
              && SquadPackets.FramedLength(kindsPacket, kindsPacket.Length) == SquadPackets.SupplyKindsBytes,
            "SE compat: old messages 1..6 still frame and parse exactly as their own kinds");
        byte[] unknown = (byte[])hello.Clone();
        unknown[6] = 8; unknown[7] = 0;
        SquadPacket unknownPacket = SquadPackets.Parse(Padded(unknown, 9), unknown.Length);
        Check(unknownPacket.Kind == SquadPacketKind.Unknown && unknownPacket.IsOurs
              && SquadPackets.FramedLength(unknown, unknown.Length) == 0,
            "SE compat: an unknown future kind is still framed as unknown (0), parsed Unknown, consumed, never a row");

        // ---- 7. receive path: raw channel, API channel, queue, drain callback, epoch fence, reset ----
        ulong firedSender = 0, firedGeneration = 0, mismatchSender = 0, mismatchVersion = 0;
        int fired = 0, mismatches = 0;
        SupplyEvidence firedBody = default;
        SquadNet.OnSupplyEvidence = (sender, generation, evidence) => { fired++; firedSender = sender; firedGeneration = generation; firedBody = evidence; };
        SquadNet.OnProtocolMismatch = (sender, version) => { mismatches++; mismatchSender = sender; mismatchVersion = version; };

        Check(typeof(SquadNet).GetField("OnSupplyEvidence", BindingFlags.Static | BindingFlags.NonPublic)?.FieldType
              == typeof(Action<ulong, uint, SupplyEvidence>),
            "SE receive: OnSupplyEvidence is declared internal static Action<ulong,uint,SupplyEvidence>, like OnSupplyKinds");
        MethodInfo sendEvidence = typeof(SquadNet).GetMethod("SendSupplyEvidence", BindingFlags.Static | BindingFlags.NonPublic);
        Check(sendEvidence != null && sendEvidence.ReturnType == typeof(void)
              && sendEvidence.GetParameters().Length == 3
              && sendEvidence.GetParameters()[0].ParameterType == typeof(SNet_Player)
              && sendEvidence.GetParameters()[1].ParameterType == typeof(SupplyEvidence).MakeByRefType()
              && sendEvidence.GetParameters()[2].ParameterType == typeof(uint),
            "SE send: SendSupplyEvidence(SNet_Player, in SupplyEvidence, uint) exists with the specified signature");

        int unusableBefore = SquadNet.UnusablePackets;
        // Raw path: declared size governs; the larger cached backing array is never read.
        Check(SquadNet.TryAccept(Padded(packet, 32), (uint)packet.Length, guest),
            "SE raw: a kind-7 packet on the game's byte channel is claimed (consumed)");
        Check(SquadNet.QueuedCount == 1,
            "SE raw: accepting enqueues exactly one packet before Drain");
        Check(fired == 0, "SE raw: the callback fires on Drain, not on the network thread");
        SquadNet.Drain();
        Check(SquadNet.QueuedCount == 0 && fired == 1 && firedSender == guest && firedGeneration == sample.SenderRun
              && firedBody.Owner == guest && firedBody.Revision == sample.Revision && firedBody.Known == sample.Known
              && firedBody.Flags == 0 && SquadNet.UnusablePackets == unusableBefore,
            "SE raw: Drain fires OnSupplyEvidence with transport sender, header generation and decoded evidence");
        Check(SquadNet.RouteOf(guest) == false,
            "SE raw: a decoded kind-7 raw packet teaches the raw route, exactly like the old kinds");

        // Raw path: a Flags=2 contribution states Owner = beneficiary while the sender is the transport sender.
        fired = 0; firedSender = 0; firedBody = default;
        byte[] contribution = SquadPackets.SupplyEvidencePacket(SupplyMedicalContribution(guest, 3U), 5U, SyncProtocol.Version);
        Check(SquadNet.TryAccept(contribution, (uint)contribution.Length, host), "SE raw: the applier's contribution packet is claimed");
        SquadNet.Drain();
        Check(fired == 1 && firedSender == host && firedBody.Owner == guest && firedBody.Flags == 2
              && firedBody.Medical == 3U && firedBody.Known == 4 && firedBody.SenderRun == 5U,
            "SE raw: callback sender is the real transport sender, never the payload Owner or a self-declared sender");
        Check(SquadNet.RouteOf(host) == false, "SE raw: the applier's own packet teaches the applier's raw route");

        // Raw path: truncated / malformed / wrong-generation packets are consumed, counted unusable, deliver nothing.
        fired = 0;
        byte[] cut = new byte[packet.Length - 5];
        Buffer.BlockCopy(packet, 0, cut, 0, cut.Length);
        int unusableCut = SquadNet.UnusablePackets;
        Check(SquadNet.TryAccept(cut, (uint)cut.Length, other), "SE raw: a truncated kind-7 packet is still ours and consumed");
        SquadNet.Drain();
        Check(fired == 0 && SquadNet.UnusablePackets == unusableCut + 1 && SquadNet.RouteOf(other) == null,
            "SE raw: a truncated kind-7 packet delivers no callback, counts unusable and teaches no route");
        Check(SquadNet.TryAccept(mismatched, (uint)mismatched.Length, other) && SquadNet.TryAccept(corruptOwner, (uint)corruptOwner.Length, other)
              && SquadNet.TryAccept(corruptKnown, (uint)corruptKnown.Length, other) && SquadNet.TryAccept(corruptCount, (uint)corruptCount.Length, other),
            "SE raw: generation mismatch and forged bodies are claimed (never handed to the game)");
        SquadNet.Drain();
        Check(fired == 0 && SquadNet.UnusablePackets == unusableCut + 5 && SquadNet.RouteOf(other) == null,
            "SE raw: forged and mismatched kind-7 bodies fire no callback and teach no route");

        // Raw path: wrong protocol version reports mismatch and never fires the evidence callback.
        Check(SquadNet.TryAccept(wrongProtocol, (uint)wrongProtocol.Length, other), "SE raw: a kind-7 packet with protocol 7 is consumed");
        SquadNet.Drain();
        Check(mismatches == 1 && mismatchSender == other && mismatchVersion == SyncProtocol.Version - 1U && fired == 0,
            "SE raw: VersionMismatch reaches OnProtocolMismatch and never OnSupplyEvidence");
        Check(SquadNet.RouteOf(other) == null, "SE raw: a VersionMismatch teaches no route");

        // Raw path: epoch fence - queued in one run, drained in the next, never delivered.
        uint epoch = 41U;
        SquadNet.LocalEpoch = () => epoch;
        int firedBeforeEpoch = fired;
        Check(SquadNet.TryAccept(packet, (uint)packet.Length, host), "SE raw: a kind-7 packet is accepted inside run 41");
        epoch = 42U;
        SquadNet.Drain();
        Check(fired == firedBeforeEpoch && SquadNet.QueuedCount == 0,
            "SE raw: Drain after the local epoch moved from 41 to 42 drops the queued evidence packet");
        SquadNet.LocalEpoch = null;

        // Reset: the queue is bounded and SetReceiving(false) discards pending evidence packets.
        for (int index = 0; index < SquadNet.MaxQueue + 9; index++) SquadNet.TryAccept(packet, (uint)packet.Length, host);
        Check(SquadNet.QueuedCount == SquadNet.MaxQueue,
            "SE queue: evidence packets obey the existing 256-entry bound (oldest dropped), never unbounded growth");
        SquadNet.SetReceiving(false);
        Check(SquadNet.QueuedCount == 0, "SE reset: SetReceiving(false) discards pending evidence packets");
        fired = 0;
        SquadNet.Drain();
        Check(fired == 0, "SE reset: after discarding, Drain fires nothing");
        SquadNet.SetReceiving(true);

        // Queue capacity test above left route state intact; forget routes before the API path.
        SquadNet.ResetRoutes();
        fired = 0; firedSender = 0; firedGeneration = 0; firedBody = default;

        // API path: GTFO-API hands a padded payload; FramedLength names kind 7's length and the pad is never read.
        byte[] apiPayload = Padded(packet, 48);
        Check(SquadPackets.FramedLength(apiPayload, apiPayload.Length) == SquadPackets.SupplyEvidenceBytes,
            "SE api: FramedLength reads a padded kind-7 payload as its 50-byte frame");
        Check(SquadNet.TryAcceptApiPayload(guest, apiPayload, apiPayload.Length),
            "SE api: a padded kind-7 payload is claimed as ours");
        Check(SquadNet.QueuedCount == 1, "SE api: accepting enqueues exactly one evidence packet");
        SquadNet.Drain();
        Check(SquadNet.QueuedCount == 0 && fired == 1 && firedSender == guest && firedGeneration == sample.SenderRun
              && firedBody.Owner == guest && firedBody.Ammo == sample.Ammo && firedBody.Tool == sample.Tool
              && firedBody.Medical == sample.Medical && firedBody.Known == sample.Known
              && SquadNet.RouteOf(guest) == true && SquadNet.UnusablePackets == unusableBefore + 5,
            "SE api: Drain fires OnSupplyEvidence with the identical evidence and teaches the API route");
        // API path: Flags=2 contribution with a pad - transport sender stays the real sender.
        fired = 0; firedSender = 0; firedBody = default;
        byte[] apiContribution = Padded(contribution, 23);
        Check(SquadNet.TryAcceptApiPayload(host, apiContribution, apiContribution.Length), "SE api: padded applier contribution is ours");
        SquadNet.Drain();
        Check(fired == 1 && firedSender == host && firedBody.Owner == guest && firedBody.Flags == 2 && firedBody.Medical == 3U,
            "SE api: callback sender is the transport sender, Owner remains the beneficiary");
        // API path: truncated payload (available shorter than frame) -> Malformed consumed, no callback, no route.
        SquadNet.ResetRoutes();
        fired = 0;
        int unusableApi = SquadNet.UnusablePackets;
        byte[] apiCut = new byte[packet.Length - 1];
        Buffer.BlockCopy(packet, 0, apiCut, 0, apiCut.Length);
        Check(SquadNet.TryAcceptApiPayload(other, apiCut, apiCut.Length),
            "SE api: a truncated kind-7 payload is still consumed, never handed to the game");
        SquadNet.Drain();
        Check(fired == 0 && SquadNet.UnusablePackets == unusableApi + 1 && SquadNet.RouteOf(other) == null,
            "SE api: truncated kind-7 payload delivers nothing, counts unusable and teaches no route");
        // API path: forged padded body and version mismatch.
        byte[] apiForged = Padded(corruptKnown, 19);
        Check(SquadNet.TryAcceptApiPayload(other, apiForged, apiForged.Length), "SE api: padded forged kind-7 body is consumed");
        SquadNet.Drain();
        Check(fired == 0 && SquadNet.UnusablePackets == unusableApi + 2 && SquadNet.RouteOf(other) == null,
            "SE api: forged kind-7 body is Malformed over API as well");
        int mismatchesApi = mismatches;
        byte[] apiWrong = Padded(wrongProtocol, 11);
        Check(SquadNet.TryAcceptApiPayload(other, apiWrong, apiWrong.Length), "SE api: protocol-7 kind-7 payload is consumed");
        SquadNet.Drain();
        Check(mismatches == mismatchesApi + 1 && mismatchSender == other && fired == 0,
            "SE api: VersionMismatch over API reaches OnProtocolMismatch only");
        // API path: a raw-looking declared length that hides the rest of the packet stays malformed.
        Check(SquadNet.TryAcceptApiPayload(other, Padded(packet, 20), SquadPackets.HeaderBytes + SyncProtocol.SupplyEvidenceSize - 4),
            "SE api: payload declared shorter than its kind-7 body is consumed");
        // ---- 8. send side: gate, version stamp, raw/API routing, limits ----
        var capability = new SquadCapability();
        capability.SetBroadcast(true);
        SquadNet.MaySend = capability.MayPutOnWire;
        Check(SquadNet.TryBindApi() && SquadNet.ApiBound,
            "SE send: the API transport binds in this scenario so both routes are real (managed double)");
        GTFO.API.NetworkAPI.Reset();
        SquadNet.ResetRoutes();
        SNet_Player unproven = new SNet_Player { Lookup = 0xB1UL, IsLocal = false };
        int rawBefore = SNet.Core.SendCount, apiBefore = GTFO.API.NetworkAPI.Sends;
        SquadNet.SendSupplyEvidence(unproven, sample, sample.SenderRun);
        Check(SNet.Core.SendCount == rawBefore && GTFO.API.NetworkAPI.Sends == apiBefore,
            "SE send gate: an unproven peer gets no kind-7 packet, even while broadcast probing is on (probe buys greetings only)");

        ulong provedId = 0xB2UL;
        SNet_Player proved = new SNet_Player { Lookup = provedId, IsLocal = false };
        capability.NoteInbound(provedId);
        capability.NoteIncompatible(provedId);
        SquadNet.SendSupplyEvidence(proved, sample, sample.SenderRun);
        Check(SNet.Core.SendCount == rawBefore && GTFO.API.NetworkAPI.Sends == apiBefore,
            "SE send gate: a peer whose handshake proved another protocol version is sent no kind-7 packet");
        capability.ResetEvidence();
        capability.SetBroadcast(true);

        // Gate refusals: no gate, a refusing gate, and a throwing gate all mean not a byte.
        SquadNet.MaySend = null;
        SquadNet.SendSupplyEvidence(proved, sample, sample.SenderRun);
        Check(SNet.Core.SendCount == rawBefore && GTFO.API.NetworkAPI.Sends == apiBefore,
            "SE send gate: no gate wired refuses every kind-7 packet");
        SquadPacketKind seenKind = SquadPacketKind.Foreign;
        SquadNet.MaySend = (lookup, kind) => { seenKind = kind; return SquadEvidence.Nothing; };
        SquadNet.SendSupplyEvidence(proved, sample, sample.SenderRun);
        Check(seenKind == SquadPacketKind.SupplyEvidence && SNet.Core.SendCount == rawBefore && GTFO.API.NetworkAPI.Sends == apiBefore,
            "SE send gate: the transport asks the gate with SupplyEvidence and obeys a refusal");
        SquadNet.MaySend = (_, __) => throw new InvalidOperationException("gate fault");
        bool gateThrew = false;
        try { SquadNet.SendSupplyEvidence(proved, sample, sample.SenderRun); } catch (Exception) { gateThrew = true; }
        Check(!gateThrew && SNet.Core.SendCount == rawBefore && GTFO.API.NetworkAPI.Sends == apiBefore,
            "SE send gate: a throwing gate is read as refusal and nothing reaches either transport");
        SquadNet.MaySend = (_, __) => SquadEvidence.Proven;
        SquadNet.SendSupplyEvidence(proved, default, 0U);
        SquadNet.SendSupplyEvidence(proved, sample, sample.SenderRun + 1U);
        SquadNet.SendSupplyEvidence(proved, new SupplyEvidence { Owner = provedId, SenderRun = 5U, RecipientRun = 7U, Revision = 1U, Ammo = SupplyEvidence.MaxCount + 1U, Known = 1, Flags = 0 }, 5U);
        Check(SNet.Core.SendCount == rawBefore && GTFO.API.NetworkAPI.Sends == apiBefore,
            "SE send: unusable evidence or a generation different from SenderRun puts nothing on either transport");
        bool nullThrew = false;
        try { SquadNet.SendSupplyEvidence(null, sample, sample.SenderRun); } catch (Exception) { nullThrew = true; }
        Check(!nullThrew && SNet.Core.SendCount == rawBefore && GTFO.API.NetworkAPI.Sends == apiBefore,
            "SE send: a null target is a no-op");

        // Real capability gate, with routes learned from real incoming kind-7 packets.
        capability.ResetEvidence();
        SquadNet.MaySend = capability.MayPutOnWire;
        capability.NoteInbound(provedId);
        SquadNet.TryAccept(packet, (uint)packet.Length, provedId);
        SquadNet.Drain();
        Check(SquadNet.RouteOf(provedId) == false, "SE send setup: proved peer's raw route learned from its kind-7 packet");
        GTFO.API.NetworkAPI.Reset();
        rawBefore = SNet.Core.SendCount;
        SquadNet.SendSupplyEvidence(proved, sample, sample.SenderRun);
        Check(SNet.Core.SendCount == rawBefore + 1 && SNet.Core.LastTarget == provedId && GTFO.API.NetworkAPI.Sends == 0,
            "SE send raw: a proved peer known on the raw channel receives the kind-7 packet once, on raw only");

        ulong apiPeerId = 0xB3UL;
        SNet_Player apiPeer = new SNet_Player { Lookup = apiPeerId, IsLocal = false };
        capability.NoteInbound(apiPeerId);
        SquadNet.TryAcceptApiPayload(apiPeerId, Padded(packet, 9), packet.Length + 9);
        SquadNet.Drain();
        Check(SquadNet.RouteOf(apiPeerId) == true, "SE send setup: proved peer's API route learned from its kind-7 payload");
        GTFO.API.NetworkAPI.Reset();
        rawBefore = SNet.Core.SendCount;
        SquadNet.SendSupplyEvidence(apiPeer, sample, sample.SenderRun);
        Check(GTFO.API.NetworkAPI.Sends == 1 && GTFO.API.NetworkAPI.LastTarget == apiPeerId
              && GTFO.API.NetworkAPI.LastEvent == "CombatPanelSquad" && SNet.Core.SendCount == rawBefore,
            "SE send api: a proved peer known on GTFO-API receives the kind-7 packet once, on API only");

        ulong freshId = 0xB4UL;
        SNet_Player fresh = new SNet_Player { Lookup = freshId, IsLocal = false };
        capability.NoteInbound(freshId);
        SquadNet.ResetRoutes();
        GTFO.API.NetworkAPI.Reset();
        rawBefore = SNet.Core.SendCount;
        SquadNet.SendSupplyEvidence(fresh, sample, sample.SenderRun);
        Check(GTFO.API.NetworkAPI.Sends == 1 && SNet.Core.SendCount == rawBefore + 1 && SNet.Core.LastTarget == freshId,
            "SE send: a proved peer with no known route gets the existing two-way probe (one raw, one API)");

        // Reset: route memory cleared, callback null, queue empty, no stray state left for the rest of the suite.
        SquadNet.ResetRoutes();
        Check(SquadNet.RouteOf(apiPeerId) == null && SquadNet.RouteOf(provedId) == null && SquadNet.RouteOf(freshId) == null,
            "SE reset: ResetRoutes forgets every route learned from kind-7 packets");
        SquadNet.OnSupplyEvidence = null;
        SquadNet.OnProtocolMismatch = null;
        SquadNet.MaySend = null;
        SquadNet.LocalEpoch = null;
        SquadNet.SetReceiving(false);
        SquadNet.SetReceiving(true);
        SquadNet.Drain();
        Check(SquadNet.QueuedCount == 0, "SE reset: transport queue is empty after cleanup");

        // ---- 9. real codec <-> ledger consistency: ceiling, low mask, withdrawal, DTO mapping ----
        Check(SupplyEvidence.MaxCount == 4096U && SupplyEvidenceLedger.MaxCount == SupplyEvidence.MaxCount,
            "SE ledger: wire DTO and ledger share the 4096 count ceiling");
        var ledger = new SupplyEvidenceLedger();
        var lowerBound = new SupplyEvidence
        {
            Owner = guest, SenderRun = 11U, RecipientRun = 13U, Revision = 1U,
            Ammo = 2U, Tool = 3U, Medical = 1U, Known = 0, Flags = 0
        };
        byte[] lowerBody = SyncProtocol.EncodeSupplyEvidence(lowerBound);
        Check(SyncProtocol.DecodeSupplyEvidence(lowerBody, 0, lowerBody.Length, out SupplyEvidence lowerDecoded)
              && lowerDecoded.IsUsable && lowerDecoded.Known == 0 && lowerDecoded.Ammo == 2U
              && lowerDecoded.Tool == 3U && lowerDecoded.Medical == 1U,
            "SE ledger: a Flags=0 Known=0 positive lower bound round-trips through the real codec");
        Check(ledger.Accept(guest, new SupplyEvidenceLedger.Report
        {
            Owner = lowerDecoded.Owner, Revision = lowerDecoded.Revision, Flags = lowerDecoded.Flags,
            Ammo = lowerDecoded.Ammo, Tool = lowerDecoded.Tool, Medical = lowerDecoded.Medical, Known = lowerDecoded.Known
        }), "SE ledger: the decoded lower bound is accepted by the real ledger");
        SupplyEvidenceLedger.Result lowerResult = ledger.Project(new SupplyEvidenceLedger.Query { Owner = guest, Local = guest });
        Check(lowerResult.Ammo == 2U && lowerResult.Tool == 3U && lowerResult.Medical == 1U && lowerResult.Known == 0,
            "SE ledger: Known=0 positive counts stay positive with no exact bit");

        ledger.Clear();
        var giver = new SupplyEvidence
        {
            Owner = guest, SenderRun = 5U, RecipientRun = 7U, Revision = 1U,
            Ammo = 0U, Tool = 0U, Medical = 2U, Known = 0, Flags = 2
        };
        byte[] giverPacket = SquadPackets.SupplyEvidencePacket(giver, giver.SenderRun, SyncProtocol.Version);
        SquadPacket giverParsed = giverPacket == null ? default : SquadPackets.Parse(giverPacket, giverPacket.Length);
        Check(giverPacket != null && giverParsed.Kind == SquadPacketKind.SupplyEvidence
              && giverParsed.Evidence.Known == 0 && giverParsed.Evidence.Medical == 2U,
            "SE ledger: Flags=2 Known=0 positive medical contribution survives packet build and parse");
        Check(ledger.Accept(host, new SupplyEvidenceLedger.Report
        {
            Owner = giverParsed.Evidence.Owner, Revision = giverParsed.Evidence.Revision, Flags = giverParsed.Evidence.Flags,
            Ammo = giverParsed.Evidence.Ammo, Tool = giverParsed.Evidence.Tool,
            Medical = giverParsed.Evidence.Medical, Known = giverParsed.Evidence.Known
        }), "SE ledger: the decoded giver contribution is accepted by the real ledger");
        SupplyEvidenceLedger.Result giverResult = ledger.Project(new SupplyEvidenceLedger.Query
        {
            Owner = guest, Local = host, Host = host, Complete = false, Members = new[] { host }
        });
        Check(giverResult.Medical == 2U && (giverResult.Known & 4) == 0,
            "SE ledger: Known=0 giver contribution adds as positive but is not exact without full coverage");

        var withdrawalLedger = new SupplyEvidenceLedger();
        Check(withdrawalLedger.Accept(guest, new SupplyEvidenceLedger.Report
        {
            Owner = guest, Revision = 1U, Flags = 0, Ammo = 2U, Known = 7
        }), "SE ledger: initial confirmed ammo 2 accepted");
        Check(withdrawalLedger.Accept(guest, new SupplyEvidenceLedger.Report
        {
            Owner = guest, Revision = 2U, Flags = 0, Ammo = 0U, Known = 0
        }), "SE ledger: Known=0 all-zero withdrawal accepted through the same DTO mapping");
        SupplyEvidenceLedger.Result withdrawalResult = withdrawalLedger.Project(new SupplyEvidenceLedger.Query { Owner = guest, Local = guest });
        Check(withdrawalResult.Ammo == 2U && withdrawalResult.Known == 0,
            "SE ledger: withdrawal clears exactness and keeps the positive high-water");

        var ceilingLedger = new SupplyEvidenceLedger();
        var maxDto = new SupplyEvidence
        {
            Owner = guest, SenderRun = 7U, RecipientRun = 9U, Revision = 1U,
            Ammo = SupplyEvidence.MaxCount, Tool = SupplyEvidence.MaxCount, Medical = SupplyEvidence.MaxCount,
            Known = 7, Flags = 1
        };
        var overDto = maxDto;
        overDto.Ammo = SupplyEvidence.MaxCount + 1U;
        var maskDto = new SupplyEvidence
        {
            Owner = guest, SenderRun = 7U, RecipientRun = 9U, Revision = 1U,
            Ammo = 1U, Known = 8, Flags = 0
        };
        Check(maxDto.IsUsable && !overDto.IsUsable && !maskDto.IsUsable
              && SquadPackets.SupplyEvidencePacket(maxDto, maxDto.SenderRun, SyncProtocol.Version) != null
              && SquadPackets.SupplyEvidencePacket(overDto, overDto.SenderRun, SyncProtocol.Version) == null
              && SquadPackets.SupplyEvidencePacket(maskDto, maskDto.SenderRun, SyncProtocol.Version) == null,
            "SE ledger: kind7 DTO packet builder accepts 4096 and refuses 4097 and out-of-mask Known");
        Check(ceilingLedger.Accept(guest, new SupplyEvidenceLedger.Report
        {
            Owner = maxDto.Owner, Revision = maxDto.Revision, Flags = maxDto.Flags,
            Ammo = maxDto.Ammo, Tool = maxDto.Tool, Medical = maxDto.Medical, Known = maxDto.Known
        })
              && !ceilingLedger.Accept(guest, new SupplyEvidenceLedger.Report
        {
            Owner = overDto.Owner, Revision = 2U, Flags = overDto.Flags,
            Ammo = overDto.Ammo, Tool = overDto.Tool, Medical = overDto.Medical, Known = overDto.Known
        })
              && !ceilingLedger.Accept(guest, new SupplyEvidenceLedger.Report
        {
            Owner = maskDto.Owner, Revision = 2U, Flags = maskDto.Flags,
            Ammo = maskDto.Ammo, Tool = maskDto.Tool, Medical = maskDto.Medical, Known = maskDto.Known
        }),
            "SE ledger: ledger accepts 4096 and refuses 4097 and out-of-mask Known exactly like the wire DTO");

        Console.WriteLine("SUPPLY-EVIDENCE-WIRE-EVIDENCE: kind 7 round-trips raw/API (managed boundary doubles), 34-byte Pack=1 body, old kinds/v8 untouched, old baseline parser ignores kind 7.");
    }
}
