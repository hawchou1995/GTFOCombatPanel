using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SNetwork;
using HawChow.GTFOCombatPanel;

// Supply-20 transport wiring: the production `CombatSync` half of kind 7 supply evidence and the path from the
// serialized block to the board. The runtime half of `CombatSync` cannot be loaded here (Unity, SNet and Harmony
// are absent), so its wiring is asserted on the production source the way the rest of this suite checks code it
// cannot execute; everything else - packet bytes, parser, queue, event, ledger, projection, settlement, board,
// archive - is the shipped code driven headless. The exchange's own sender/role/generation door and its dedupe
// rules are covered by the exchange suite; this one checks the transport wiring and serialization to display.
internal static partial class Program
{
    private static void RunSupplyTransport20Scenarios()
    {
        SupplyTransport20Wiring();
        SupplyTransport20WireToCallback();
        SupplyTransport20HostZeroProofToDisplay();
        Console.WriteLine("SUPPLY-TRANSPORT-20-EVIDENCE: production CombatSync wiring (static source check) + kind 7 bytes -> "
            + "parser -> queue -> OnSupplyEvidence -> ledger -> projection -> SettlementRows -> ImpactBoard.");
    }

    // ---------------------------------------------------------------- production CombatSync source wiring
    private static void SupplyTransport20Wiring()
    {
        string root = SupplyTransport20Root();
        Check(root != null, "ST wiring: the production source root is reachable from this suite");
        if (root == null) return;
        string sync = SupplyTransport20Code(File.ReadAllText(Path.Combine(root, "CombatSync.cs")));
        string tracker = SupplyTransport20Code(File.ReadAllText(Path.Combine(root, "SupplyTracker.cs")));

        int register = sync.IndexOf("internal static void Register()", StringComparison.Ordinal);
        int bindConfig = sync.IndexOf("private static void BindDiscoveryConfig()", StringComparison.Ordinal);
        Check(register >= 0 && bindConfig > register, "ST wiring: Register and the method after it are locatable");
        string registerBody = register >= 0 && bindConfig > register ? sync.Substring(register, bindConfig - register) : string.Empty;

        // Registration: the new event and the three capture delegates are connected in Register(), in the same try
        // block as every old hook, and nowhere else - so the kind-7 wiring is armed, failed and reset exactly like
        // the old hooks, and no other method can install or remove it behind Register's back.
        Check(SupplyTransport20Count(sync, "SquadNet.OnSupplyEvidence = OnSupplyEvidence;") == 1
              && registerBody.Contains("SquadNet.OnSupplyEvidence = OnSupplyEvidence;"),
            "ST wiring: Register connects SquadNet.OnSupplyEvidence to the kind-7 receive handler exactly once");
        Check(registerBody.Contains("SquadNet.OnHello = OnHello;") && registerBody.Contains("SquadNet.OnSnapshot = OnSnapshot;")
              && registerBody.Contains("SquadNet.OnSupplyKinds = OnSupplyKinds;")
              && registerBody.Contains("SquadNet.OnMedicalReceipt = OnMedicalReceipt;")
              && registerBody.Contains("SquadNet.OnScanRoundEstimate = OnScanRoundEstimate;")
              && registerBody.Contains("SquadNet.OnPenetrationReport = OnPenetrationReport;"),
            "ST wiring: every old hook is still registered in the same place, so the new event shares their lifecycle");
        Check(!sync.Contains("SquadNet.OnSupplyEvidence = null") && !sync.Contains("SquadNet.OnSupplyEvidence +="),
            "ST wiring: nothing else subscribes to or clears the kind-7 event");
        Check(registerBody.Contains("if (_armed) return;") && sync.Contains("_armed = false;"),
            "ST wiring: the old arming guard and the failed-arm reset are unchanged");

        Check(registerBody.Contains("Exchange.ConfigureSupplyEvidence(SupplyTracker.LocalSupplyMask, SupplyTracker.LocalMedicalContribution, SupplyTracker.HostCanConfirmNoMedical);")
              && SupplyTransport20Count(sync, "ConfigureSupplyEvidence(") == 1,
            "ST wiring: Register hands the exchange the three per-run capture delegates by their production names");
        Check(tracker.Contains("internal static byte LocalSupplyMask(ulong receiver)")
              && tracker.Contains("internal static long LocalMedicalContribution(ulong receiver)")
              && tracker.Contains("internal static bool HostCanConfirmNoMedical(ulong receiver)"),
            "ST wiring: those three delegates exist with the agreed signatures");

        // Dispatch: kind 7 goes to SendSupplyEvidence and `continue`s before the snapshot fallback, so it can never
        // be put on the wire as a row; every old send branch remains untouched.
        const string dispatch = "if (send.Kind == SquadSendKind.SupplyEvidence) { SquadNet.SendSupplyEvidence(target, send.Evidence, send.Generation); continue; }";
        int dispatchAt = sync.IndexOf(dispatch, StringComparison.Ordinal);
        int snapshotAt = sync.IndexOf("SquadNet.SendSnapshot(target, send.Snapshot, send.Generation);", StringComparison.Ordinal);
        Check(dispatchAt >= 0 && snapshotAt > dispatchAt && SupplyTransport20Count(sync, dispatch) == 1
              && SupplyTransport20Count(sync, "SquadNet.SendSupplyEvidence(") == 1
              && SupplyTransport20Count(sync, "SquadNet.SendSnapshot(target, send.Snapshot, send.Generation);") == 1,
            "ST wiring: the send dispatch routes SupplyEvidence through SendSupplyEvidence and continues before SendSnapshot");
        Check(sync.Contains("if (send.Kind == SquadSendKind.Hello) { SquadNet.SendHello(target, local, send.Generation); continue; }")
              && sync.Contains("if (send.Kind == SquadSendKind.SupplyKinds) { SquadNet.SendSupplyKinds(target, send.Kinds, send.Generation); continue; }")
              && sync.Contains("if (send.Kind == SquadSendKind.MedicalReceipt) { SquadNet.SendMedicalReceipt(target, send.Receipt, send.Generation); continue; }")
              && sync.Contains("if (send.Kind == SquadSendKind.ScanRoundEstimate) { SquadNet.SendScanRoundEstimate(target, send.Estimate, send.Generation); continue; }")
              && sync.Contains("if (send.Kind == SquadSendKind.PenetrationReport) { SquadNet.SendPenetrationReport(target, send.Penetration, send.Generation); continue; }"),
            "ST wiring: the hello, kinds, receipt, estimate and penetration send branches are untouched");

        // Incoming: the handler hands the real sender, the envelope generation, the block and the clock to the
        // exchange and returns its decision. It does not answer a handshake, write a row or touch the legacy stats;
        // verification and filing stay in the exchange, and the transport sender is never replaced by a field.
        int handler = sync.IndexOf("private static void OnSupplyEvidence(ulong sender, uint generation, SupplyEvidence evidence)", StringComparison.Ordinal);
        Check(handler >= 0, "ST wiring: OnSupplyEvidence takes (ulong sender, uint generation, SupplyEvidence evidence)");
        string handlerBody = handler >= 0 ? SupplyTransport20Body(sync, handler) : string.Empty;
        Check(handlerBody.Length > 0
              && handlerBody.Contains("SquadDecision decision = Exchange.OnSupplyEvidence(sender, generation, evidence, Now);")
              && SupplyTransport20Count(sync, "Exchange.OnSupplyEvidence(") == 1,
            "ST wiring: the handler gives the transport sender and generation to Exchange.OnSupplyEvidence and keeps its SquadDecision");
        Check(!handlerBody.Contains("AcceptsFrom") && !handlerBody.Contains("OnHello") && !handlerBody.Contains("Handshake")
              && !handlerBody.Contains("NoteInbound") && !handlerBody.Contains("SendHello") && !handlerBody.Contains("SendSnapshot")
              && !handlerBody.Contains("SupplyEvidenceLedger") && !handlerBody.Contains("SetSupplyView") && !handlerBody.Contains("evidence.Owner"),
            "ST wiring: the handler neither mutates the handshake nor adopts a self-declared owner, writes a row or resolves a view");

        // Diagnostics: one enable line at arm and a bounded accepted/refused summary flushed with the existing packet
        // summary at the two resets; never one line per packet and never a player name or lookup.
        Check(registerBody.Contains("[DIAG] squad sync supply evidence: enabled")
              && SupplyTransport20Count(sync, "[DIAG] squad sync supply evidence: enabled") == 1,
            "ST wiring: arming writes one line saying kind-7 supply evidence is enabled");
        int flushAt = sync.IndexOf("private static void FlushPacketSummary(string where)", StringComparison.Ordinal);
        string flushBody = flushAt >= 0 ? SupplyTransport20Body(sync, flushAt) : string.Empty;
        int summaryAt = sync.IndexOf("private static void FlushSupplySummary(string where)", StringComparison.Ordinal);
        string summaryBody = summaryAt >= 0 ? SupplyTransport20Body(sync, summaryAt) : string.Empty;
        Check(flushBody.Contains("FlushSupplySummary(where);") && summaryBody.Length > 0
              && summaryBody.Contains("squad sync supply evidence summary (\" + where + \"): accepted=")
              && summaryBody.Contains("_supplyAccepted") && summaryBody.Contains("_supplyRefused")
              && summaryBody.Contains("_supplyAccepted = 0") && summaryBody.Contains("_supplyRefused = 0")
              && !summaryBody.Contains("peer=") && !summaryBody.Contains("Owner") && !summaryBody.Contains("peer=")
              && !handlerBody.Contains("Plugin.Logger") && !handlerBody.Contains("PacketLine(") && !handlerBody.Contains("peer="),
            "ST wiring: the kind-7 diagnostic is a bounded enable line plus an accepted/refused summary at the existing resets, with no per-packet line and no player name or lookup");
        Check(sync.Contains("FlushPacketSummary(\"expedition reset\");") && sync.Contains("FlushPacketSummary(\"new lobby\");"),
            "ST wiring: the summary rides the existing expedition-reset and new-lobby flush points");
    }

    // ---------------------------------------------------------------- kind 7 bytes -> parser -> queue -> event
    private static void SupplyTransport20WireToCallback()
    {
        SupplyTransport20ResetTransport();

        const ulong host = 0x7A10UL, client = 0x7A11UL;
        const uint hostRun = 11U, clientRun = 4U;
        var hostSummary = new SupplyEvidence
        {
            Owner = client, SenderRun = hostRun, RecipientRun = clientRun, Revision = 1U,
            Ammo = 5U, Tool = 0U, Medical = 0U, Known = 7, Flags = SupplyEvidence.FlagHostAggregate,
        };
        Check(hostSummary.IsUsable, "ST wire: the host summary used below is a usable kind-7 block");
        byte[] packet = SquadPackets.SupplyEvidencePacket(hostSummary, hostRun, SyncProtocol.Version);
        Check(packet != null && packet.Length == SquadPackets.SupplyEvidenceBytes && packet.Length == 50
              && SquadPackets.FramedLength(packet, packet.Length) == 50,
            "ST wire: a host summary is one 50-byte kind-7 packet (16-byte envelope + 34-byte Pack=1 body)");
        SquadPacket parsed = SquadPackets.Parse(packet, packet.Length);
        Check(parsed.Kind == SquadPacketKind.SupplyEvidence && parsed.IsOurs && parsed.Generation == hostRun
              && parsed.Evidence.Owner == client && parsed.Evidence.SenderRun == hostRun && parsed.Evidence.RecipientRun == clientRun
              && parsed.Evidence.Revision == 1U && parsed.Evidence.Ammo == 5U && parsed.Evidence.Tool == 0U
              && parsed.Evidence.Medical == 0U && parsed.Evidence.Known == 7 && parsed.Evidence.Flags == SupplyEvidence.FlagHostAggregate,
            "ST wire: the parser yields SupplyEvidence with every field intact");

        // The old v8 row and the hello keep their own shapes beside kind 7: nothing about the handshake or the rows moves.
        byte[] row = SquadPackets.Snapshot(new SyncSnapshot { Owner = client, EnemyDamage = 125f }, hostRun, SyncProtocol.Version);
        Check(SyncProtocol.Version == 8U && row.Length == SquadPackets.SnapshotBytes && row.Length == 376
              && SquadPackets.Parse(row, row.Length).Kind == SquadPacketKind.Snapshot
              && SquadPackets.Parse(row, row.Length).Snapshot.Owner == client,
            "ST wire: the v8 row is still 376 bytes and parses as a row beside kind 7");
        byte[] hello = SquadPackets.Hello(host, hostRun, SyncProtocol.Version);
        Check(hello.Length == SquadPackets.HelloBytes && hello.Length == 24
              && SquadPackets.Parse(hello, hello.Length).Kind == SquadPacketKind.Hello,
            "ST wire: the 24-byte hello handshake is untouched");

        int fired = 0; ulong seenSender = 0UL; uint seenGeneration = 0U; SupplyEvidence seenBody = default;
        SquadNet.OnSupplyEvidence = (sender, generation, evidence) =>
        {
            fired++; seenSender = sender; seenGeneration = generation; seenBody = evidence;
        };
        Check(SquadNet.TryAccept(packet, (uint)packet.Length, host), "ST wire: the kind-7 packet is claimed by the transport");
        SquadNet.Drain();
        Check(fired == 1 && seenSender == host && seenGeneration == hostRun
              && seenBody.Owner == client && seenBody.Known == 7 && seenBody.Flags == SupplyEvidence.FlagHostAggregate
              && seenBody.Medical == 0U && seenBody.Ammo == 5U && seenBody.Tool == 0U,
            "ST wire: Drain fires OnSupplyEvidence with the real transport sender, envelope generation and decoded block");

        // Unbinding behaves like the old hooks: nothing is delivered after the delegate is cleared.
        SquadNet.OnSupplyEvidence = null;
        Check(SquadNet.TryAccept(packet, (uint)packet.Length, host), "ST wire: another kind-7 packet is still consumed");
        SquadNet.Drain();
        Check(fired == 1 && SquadNet.QueuedCount == 0,
            "ST wire: clearing OnSupplyEvidence unbinds the kind-7 callback the same way as any old hook");

        // Sending: the production SendSupplyEvidence puts a kind-7 packet on the gate and the raw wire, never a row.
        var peer = new SNet_Player { Lookup = client, IsLocal = false };
        SquadPacketKind gated = SquadPacketKind.Foreign;
        SquadNet.MaySend = (lookup, kind) => { gated = kind; return SquadEvidence.Proven; };
        SquadNet.ResetRoutes();
        int before = SNet.Core.SendCount;
        SquadNet.SendSupplyEvidence(peer, hostSummary, hostRun);
        Check(SNet.Core.SendCount == before + 1 && SNet.Core.LastTarget == client && gated == SquadPacketKind.SupplyEvidence,
            "ST send: SendSupplyEvidence hands a kind-7 packet (not a snapshot) to the transport gate and the raw channel");

        SupplyTransport20ResetTransport();
    }

    // ---------------------------------------------------------------- host independent zero proof -> four rows -> board
    private static void SupplyTransport20HostZeroProofToDisplay()
    {
        SupplyTransport20ResetTransport();

        const ulong host = 0x8B01UL, mate1 = 0x8B02UL, mate2 = 0x8B03UL, oldPeer = 0x8B04UL;
        const uint hostRun = 21U, mateRun = 6U;
        ulong[] seats = { host, mate1, mate2, oldPeer };
        ulong[] members = { host, mate1, mate2, oldPeer };
        double[] effective = { 100, 868, 998, 100 };
        double[] intended = { 100, 1000, 1000, 100 };
        // The four recorded Gargantua rows: ammo / tool per seat; row 3 is the old client (no kind-7 extension).
        uint[] ammo = { 5U, 2U, 1U, 1U };
        uint[] tool = { 0U, 0U, 0U, 1U };

        // Host machine: a new host with the extension. Inbound kind 7 arrives over the real transport and feeds the
        // shipped ledger with the verified transport sender (the exchange's permission door is tested separately).
        var hostLedger = new SupplyEvidenceLedger();
        var hostSeen = new List<ulong>();
        SquadNet.OnSupplyEvidence = (sender, generation, evidence) =>
        {
            hostSeen.Add(sender);
            hostLedger.Accept(sender, SupplyTransport20Report(evidence));
        };

        // Both new clients state their own rows over the real kind-7 wire: ammo/tool whole-run known, medical unknown.
        ulong[] newClients = { mate1, mate2 };
        for (int index = 0; index < newClients.Length; index++)
        {
            ulong sender = newClients[index];
            int seat = index + 1;
            var self = new SupplyEvidence
            {
                Owner = sender, SenderRun = mateRun, RecipientRun = hostRun, Revision = 1U,
                Ammo = ammo[seat], Tool = tool[seat], Medical = 0U, Known = 3, Flags = SupplyEvidence.FlagSelf,
            };
            byte[] bytes = SquadPackets.SupplyEvidencePacket(self, mateRun, SyncProtocol.Version);
            Check(bytes != null && SquadNet.TryAccept(bytes, (uint)bytes.Length, sender),
                "ST host: new client " + index + " kind-7 self report is claimed and parsed");
            SquadNet.Drain();
        }
        Check(hostSeen.Count == 2 && hostSeen[0] == mate1 && hostSeen[1] == mate2,
            "ST host: both new clients' blocks reach the host through the real parser, queue and event, by their transport sender");

        // The old client sends no kind 7 at all: only its v8 row and old pack kinds. The legacy split pairs
        // with that exact row through the production cache; it is a positive ammo/tool witness and a zero
        // split block is an absence, never a medical zero proof.
        var legacyCache = new SnapshotCache();
        SyncSnapshot oldRow = new SyncSnapshot { Owner = oldPeer, SelfSupplyUses = 2U, SelfAmmoUses = 1U };
        var oldSplit = new SyncProtocol.SupplyKinds { Owner = oldPeer, Total = 2U, Ammo = 1U, Tool = 1U, Medical = 0U };
        Check(legacyCache.Store(oldPeer, 1U, oldRow, false, false, oldPeer)
              && oldSplit.IsUsable && legacyCache.StoreSupplyKinds(oldPeer, 1U, oldSplit, false, true, false)
              && !new SyncProtocol.SupplyKinds { Owner = oldPeer }.IsUsable,
            "ST host: the old client contributes only its old positive split, and old zero receipts cannot become a proof");
        var oldShown = new CombatPlayer(oldPeer);
        CombatMerge.ApplyRemote(oldShown, oldRow, 1, 2, 3, 0, host);
        Check(legacyCache.TryApplySupplyKinds(oldPeer, oldShown.Impact, false)
              && oldShown.Impact.SelfSupplyUses == 2U && oldShown.Impact.SelfAmmoUses == 1U
              && oldShown.Impact.SelfToolUses == 1U && oldShown.Impact.SelfMedicalUses == 0U
              && oldShown.Impact.SelfSupplyKindsKnown && !oldShown.Impact.SelfMedicalComplete,
            "ST host: the cached old split fills the exact paired row without claiming medical completeness");

        SupplyEvidenceLedger.Result[] hostResults = new SupplyEvidenceLedger.Result[4];
        for (int index = 0; index < seats.Length; index++)
        {
            SupplyEvidenceLedger.Query query = Supply20Query(seats[index], host, host, true, members, true);
            query.LocalAmmo = ammo[index];
            query.LocalTool = tool[index];
            query.LocalMedical = 0U;
            query.LocalKnown = 3;
            query.LocalGiverMedical = 0U;
            query.LocalGiverCovered = false;
            // The host's independent negative proof exists only for its own seat and mate2; mate1 and the old
            // client have no proof, so their medical zero stays unknown.
            query.HostCanConfirmNoMedical = index == 0 || index == 2;
            hostResults[index] = hostLedger.Project(query);
        }
        Check(hostResults[0].Known == 7 && hostResults[0].Ammo == 5U && hostResults[0].Tool == 0U && hostResults[0].Medical == 0U
              && hostResults[1].Known == 3 && hostResults[1].Ammo == 2U && hostResults[1].Tool == 0U && hostResults[1].Medical == 0U
              && hostResults[2].Known == 7 && hostResults[2].Ammo == 1U && hostResults[2].Tool == 0U && hostResults[2].Medical == 0U
              && hostResults[3].Known == 3 && hostResults[3].Ammo == 1U && hostResults[3].Tool == 1U && hostResults[3].Medical == 0U,
            "ST host: the independent zero proof marks only its two proven seats medical-exact; the other two stay unknown");

        SupplyEvidenceLedger.Query noProof = Supply20Query(mate2, host, host, true, members, true);
        noProof.LocalAmmo = 1U;
        noProof.LocalTool = 0U;
        noProof.LocalKnown = 3;
        SupplyEvidenceLedger.Result unproven = hostLedger.Project(noProof);
        Check(unproven.Known == 3 && unproven.Medical == 0U,
            "ST host: without the independent proof the same zero carries no medical bit and stays a question mark");

        // Host summaries cross the real kind-7 wire to a new client (mate1). The host states only what it projected:
        // the old client's summary must not claim a medical bit the host never proved.
        var clientLedger = new SupplyEvidenceLedger();
        int delivered = 0;
        SquadNet.OnSupplyEvidence = (sender, generation, evidence) =>
        {
            if (clientLedger.Accept(sender, SupplyTransport20Report(evidence))) delivered++;
        };
        uint revision = 0U;
        byte[] oldPeerSummary = null;
        for (int index = 0; index < seats.Length; index++)
        {
            var summary = new SupplyEvidence
            {
                Owner = seats[index], SenderRun = hostRun, RecipientRun = mateRun, Revision = ++revision,
                Ammo = hostResults[index].Ammo, Tool = hostResults[index].Tool, Medical = hostResults[index].Medical,
                Known = hostResults[index].Known, Flags = SupplyEvidence.FlagHostAggregate,
            };
            byte[] bytes = SquadPackets.SupplyEvidencePacket(summary, hostRun, SyncProtocol.Version);
            Check(bytes != null && SquadNet.TryAccept(bytes, (uint)bytes.Length, host),
                "ST client: host summary " + index + " is claimed and parsed by the transport");
            SquadNet.Drain();
            if (seats[index] == oldPeer) oldPeerSummary = bytes;
        }
        Check(delivered == 4,
            "ST client: all four host summaries cross the real wire and are accepted by the new client's ledger");
        SquadPacket oldSummary = SquadPackets.Parse(oldPeerSummary, oldPeerSummary.Length);
        Check(oldSummary.Kind == SquadPacketKind.SupplyEvidence
              && oldSummary.Evidence.Known == 3 && (oldSummary.Evidence.Known & SupplyEvidenceLedger.KnownMedical) == 0
              && oldSummary.Evidence.Ammo == 1U && oldSummary.Evidence.Tool == 1U && oldSummary.Evidence.Medical == 0U,
            "ST client: the host's block for the old client never claims a medical confirmation it cannot prove");

        // The new client projects the same four rows from its own ledger: the host summaries prove the two zeros
        // and nothing else.
        SupplyEvidenceLedger.Result[] shown = new SupplyEvidenceLedger.Result[4];
        for (int index = 0; index < seats.Length; index++)
        {
            SupplyEvidenceLedger.Query query = Supply20Query(seats[index], mate1, host, false, members, true);
            query.LocalAmmo = ammo[index];
            query.LocalTool = tool[index];
            query.LocalMedical = 0U;
            query.LocalKnown = 3;
            query.LocalGiverMedical = 0U;
            query.LocalGiverCovered = false;
            query.HostCanConfirmNoMedical = false;
            shown[index] = clientLedger.Project(query);
        }
        Check(shown[0].Known == 7 && shown[0].Ammo == 5U && shown[0].Medical == 0U
              && shown[1].Known == 3 && shown[1].Ammo == 2U && shown[1].Medical == 0U
              && shown[2].Known == 7 && shown[2].Ammo == 1U && shown[2].Medical == 0U
              && shown[3].Known == 3 && shown[3].Ammo == 1U && shown[3].Tool == 1U && shown[3].Medical == 0U,
            "ST client: the new client's projection agrees with the host's for all four seats and fabricates nothing for the old client");

        // Serialization to display: the projected result is handed to the shipped supply view, carried through the
        // real SettlementRows, drawn by the real ImpactBoard and printed by SupplyCellView, then archived.
        var settlement = new SettlementRows();
        var measured = new CombatPlayer[4];
        for (int index = 0; index < seats.Length; index++)
        {
            measured[index] = new CombatPlayer(seats[index]) { Name = "G" + index, DisplaySlot = index };
            measured[index].Impact.RecordSupply(effective[index], intended[index]);
            measured[index].Impact.SetSupplyView(shown[index].Known, shown[index].Ammo, shown[index].Tool, shown[index].Medical);
        }
        List<CombatPlayer> settledRows = settlement.Update(measured, 12);
        ImpactInput[] inputs = new ImpactInput[seats.Length];
        for (int index = 0; index < seats.Length; index++)
        {
            CombatPlayer settled = settledRows.Single(row => row.Lookup == seats[index]);
            inputs[index] = new ImpactInput { Name = "G" + index, Lookup = seats[index], Counters = settled.Impact };
        }
        ImpactReport report = ImpactScoring.Evaluate(inputs, ImpactScoring.DefaultWeights, 1.0, 1.0);
        ImpactBoardLayout board = ImpactBoard.Build(report, true, true);
        int supplyRow = SupplyView20SupplyRow(board);
        string[] efficiency = { "100.0%", "86.8%", "99.8%", "100.0%" };
        string[] expected = { "100.0% / 5 / 0 / 0", "86.8% / 2 / 0 / ?", "99.8% / 1 / 0 / 0", "100.0% / 1 / 1 / ?" };
        for (int index = 0; index < seats.Length; index++)
        {
            ImpactEntry entry = report.Entries.Single(e => e.Name == "G" + index);
            int column = SupplyView20Column(report, entry);
            Check(board.Joined(supplyRow, column) == expected[index],
                "ST display: Gargantua row " + index + " on the real settlement board: " + board.Joined(supplyRow, column));
            string cell = CombatStrings.SupplyCellView(efficiency[index], shown[index].Known, shown[index].Ammo, shown[index].Tool, shown[index].Medical);
            Check(cell == expected[index], "ST display: SupplyCellView prints the same four fields for row " + index + ": " + cell);
        }
        string json = ResultsLog.Build(true, new DateTime(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc), "1.20.0", board, report);
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            JsonElement players = doc.RootElement.GetProperty("players");
            Check(players.GetArrayLength() == seats.Length, "ST display: the archive writes all four player rows");
            for (int index = 0; index < seats.Length; index++)
            {
                JsonElement player = default;
                bool found = false;
                for (int entry = 0; entry < players.GetArrayLength() && !found; entry++)
                {
                    if (players[entry].GetProperty("name").GetString() != "G" + index) continue;
                    player = players[entry];
                    found = true;
                }
                Check(found, "ST display: archived row G" + index + " is present");
                if (!found) continue;
                JsonElement view = player.GetProperty("counters").GetProperty("supplyView");
                byte knownMask = (byte)view.GetProperty("knownMask").GetInt32();
                Check(player.GetProperty(CombatStrings.SupplyRowLabel).GetString() == expected[index]
                      && knownMask == shown[index].Known
                      && view.GetProperty("medicalKnown").GetBoolean() == ((shown[index].Known & SupplyEvidenceLedger.KnownMedical) != 0),
                    "ST display: the archived row " + index + " matches the board cell and the projected knowledge bits");
            }
        }

        SupplyTransport20ResetTransport();
    }

    // ---------------------------------------------------------------- helpers
    private static SupplyEvidenceLedger.Report SupplyTransport20Report(in SupplyEvidence evidence)
        => new SupplyEvidenceLedger.Report
        {
            Owner = evidence.Owner, Revision = evidence.Revision, Flags = evidence.Flags,
            Ammo = evidence.Ammo, Tool = evidence.Tool, Medical = evidence.Medical, Known = evidence.Known,
        };

    private static void SupplyTransport20ResetTransport()
    {
        SquadNet.MaySend = null;
        SquadNet.OnSupplyEvidence = null;
        SquadNet.OnProtocolMismatch = null;
        SquadNet.LocalEpoch = null;
        SquadNet.SetReceiving(false);
        SquadNet.SetReceiving(true);
        SquadNet.Drain();
        SquadNet.ResetRoutes();
    }

    private static string SupplyTransport20Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GTFOCombatPanel.csproj"))) directory = directory.Parent;
        return directory != null ? directory.FullName : null;
    }

    // The source with every comment removed, so a wiring assertion cannot be satisfied by the prose around the code.
    private static string SupplyTransport20Code(string source)
    {
        var text = new System.Text.StringBuilder(source.Length);
        bool line = false, block = false;
        for (int index = 0; index < source.Length; index++)
        {
            char current = source[index];
            char next = index + 1 < source.Length ? source[index + 1] : '\0';
            if (line)
            {
                if (current == '\n') { line = false; text.Append(current); }
                continue;
            }
            if (block)
            {
                if (current == '*' && next == '/') { block = false; index++; }
                continue;
            }
            if (current == '/' && next == '/') { line = true; index++; continue; }
            if (current == '/' && next == '*') { block = true; index++; continue; }
            text.Append(current);
        }
        return text.ToString();
    }

    private static int SupplyTransport20Count(string source, string needle)
    {
        int count = 0, at = -1;
        while ((at = source.IndexOf(needle, at + 1, StringComparison.Ordinal)) >= 0) count++;
        return count;
    }

    // The brace-matched body of the method whose signature starts at `signatureIndex`, with string literals kept
    // out of the brace count.
    private static string SupplyTransport20Body(string source, int signatureIndex)
    {
        int open = source.IndexOf('{', signatureIndex);
        if (open < 0) return string.Empty;
        int depth = 0;
        char quote = '\0';
        bool escaped = false;
        for (int index = open; index < source.Length; index++)
        {
            char current = source[index];
            if (quote != '\0')
            {
                if (escaped) { escaped = false; continue; }
                if (current == '\\' && quote != '\'') { escaped = true; continue; }
                if (current == quote) quote = '\0';
                continue;
            }
            if (current == '"' || current == '\'') { quote = current; continue; }
            if (current == '{') depth++;
            else if (current == '}')
            {
                depth--;
                if (depth == 0) return source.Substring(open, index - open + 1);
            }
        }
        return string.Empty;
    }
}
