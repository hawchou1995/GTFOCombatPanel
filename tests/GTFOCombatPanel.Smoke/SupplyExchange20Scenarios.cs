using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

// Supply-20: end-to-end SquadExchange kind7 scenarios. Partial Program so the real
// tests/GTFOCombatPanel.Smoke/Program.cs supplies `Check(bool, string)`; the production
// Tick -> OnSupplyEvidence -> Project path is driven in memory with no Unity types.
internal static partial class Program
{
    private sealed class Supply20ExNode
    {
        internal readonly ulong Lookup;
        internal bool Master;
        internal readonly SquadExchange Exchange = new SquadExchange();
        internal readonly Dictionary<ulong, byte> Masks = new Dictionary<ulong, byte>();
        internal readonly Dictionary<ulong, long> Medical = new Dictionary<ulong, long>();
        internal readonly HashSet<ulong> HostNone = new HashSet<ulong>();
        internal readonly List<CombatPlayer> Measured = new List<CombatPlayer>();

        internal Supply20ExNode(ulong lookup, ulong[] owners, bool configureEvidence = true)
        {
            Lookup = lookup;
            Exchange.Configure(lookup, 1, 2, 3, 0);
            if (configureEvidence) Exchange.ConfigureSupplyEvidence(LocalMask, LocalMedical, HostNoneCheck);
            for (int index = 0; index < owners.Length; index++)
            {
                var row = new CombatPlayer(owners[index]) { DisplaySlot = index, Name = "P" + index, StatisticsAvailable = true };
                Measured.Add(row);
                Masks[owners[index]] = 0;
                Medical[owners[index]] = 0L;
            }
        }

        private byte LocalMask(ulong receiver) => Masks.TryGetValue(receiver, out byte value) ? value : (byte)0;
        private long LocalMedical(ulong receiver) => Medical.TryGetValue(receiver, out long value) ? value : 0L;
        private bool HostNoneCheck(ulong receiver) => HostNone.Contains(receiver);

        internal CombatPlayer Row(ulong owner)
        {
            for (int index = 0; index < Measured.Count; index++)
                if (Measured[index].Lookup == owner) return Measured[index];
            return null;
        }

        internal void SetRoster(ulong[] owners, ulong master)
        {
            var peers = new List<SquadPeer>(owners.Length);
            for (int index = 0; index < owners.Length; index++)
                peers.Add(new SquadPeer(owners[index], index, owners[index] == Lookup, false, owners[index] == master));
            Exchange.SetRoster(peers, Lookup == master);
            Master = Lookup == master;
        }

        internal void SetRow(ulong owner, long ammo, long tool, long medical, bool kindsKnown, bool medicalComplete)
        {
            ImpactCounters impact = Row(owner).Impact;
            impact.SelfAmmoUses = ammo;
            impact.SelfToolUses = tool;
            impact.SelfMedicalUses = medical;
            impact.SelfSupplyUses = ammo + tool + medical;
            impact.SelfSupplyKindsKnown = kindsKnown;
            impact.SelfMedicalComplete = medicalComplete;
            impact.SelfMedicalKnown = medicalComplete;
            impact.SelfMedicalCredited = medical > 0L;
            impact.HostMedicalObservedLowerBound = 0L;
        }
    }

    private sealed class Supply20ExWire
    {
        internal Supply20ExNode From;
        internal SquadSend Send;
        internal bool Accepted;
    }

    private const ulong Supply20H = 0x1001UL, Supply20B = 0x2002UL, Supply20C = 0x3003UL, Supply20D = 0x4004UL;

    private static void Supply20ExLink(Supply20ExNode[] nodes, float now)
    {
        for (int receiver = 0; receiver < nodes.Length; receiver++)
        {
            for (int sender = 0; sender < nodes.Length; sender++)
            {
                if (receiver == sender) continue;
                nodes[receiver].Exchange.OnHello(nodes[sender].Lookup, nodes[sender].Exchange.Generation, now, out _, false);
            }
        }
    }

    private sealed class Supply20ExDelivery
    {
        internal Supply20ExNode From;
        internal SquadSend Send;
    }

    private static List<Supply20ExWire> Supply20ExPump(Supply20ExNode[] nodes, float now, bool deliver)
    {
        var wires = new List<Supply20ExWire>();
        var deliveries = new List<Supply20ExDelivery>();
        for (int index = 0; index < nodes.Length; index++)
        {
            List<SquadSend> sends = nodes[index].Exchange.Tick(now, nodes[index].Measured);
            for (int sendIndex = 0; sendIndex < sends.Count; sendIndex++)
            {
                SquadSend send = sends[sendIndex];
                if (send.Kind == SquadSendKind.SupplyEvidence)
                    wires.Add(new Supply20ExWire { From = nodes[index], Send = send });
                if (deliver && (send.Kind == SquadSendKind.SupplyEvidence || send.Kind == SquadSendKind.Snapshot
                    || send.Kind == SquadSendKind.SupplyKinds))
                    deliveries.Add(new Supply20ExDelivery { From = nodes[index], Send = send });
            }
        }
        if (deliver)
        {
            for (int index = 0; index < deliveries.Count; index++)
            {
                Supply20ExDelivery delivery = deliveries[index];
                Supply20ExNode target = null;
                for (int nodeIndex = 0; nodeIndex < nodes.Length; nodeIndex++)
                    if (nodes[nodeIndex].Lookup == delivery.Send.Target) target = nodes[nodeIndex];
                if (target == null) continue;
                if (delivery.Send.Kind == SquadSendKind.SupplyEvidence)
                {
                    bool accepted = target.Exchange.OnSupplyEvidence(delivery.From.Lookup, delivery.Send.Generation,
                        delivery.Send.Evidence, now).Accepted;
                    for (int wireIndex = 0; wireIndex < wires.Count; wireIndex++)
                        if (wires[wireIndex].From == delivery.From && wires[wireIndex].Send.Target == delivery.Send.Target
                            && wires[wireIndex].Send.Evidence.Revision == delivery.Send.Evidence.Revision)
                            wires[wireIndex].Accepted = accepted;
                }
                else if (delivery.Send.Kind == SquadSendKind.Snapshot)
                    target.Exchange.OnSnapshot(delivery.From.Lookup, delivery.Send.Generation, delivery.Send.Snapshot, now);
                else
                    target.Exchange.OnSupplyKinds(delivery.From.Lookup, delivery.Send.Generation, delivery.Send.Kinds, now);
            }
        }
        return wires;
    }

    private static bool Supply20ExView(Supply20ExNode node, ulong owner, out byte known, out long ammo, out long tool, out long medical)
    {
        List<CombatPlayer> rows = node.Exchange.Project(node.Measured, node.Lookup, node.Master);
        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index] == null || rows[index].Lookup != owner) continue;
            ImpactCounters impact = rows[index].Impact;
            known = impact.SupplyKnownMask;
            ammo = impact.ViewAmmoUses;
            tool = impact.ViewToolUses;
            medical = impact.ViewMedicalUses;
            return impact.HasSupplyView;
        }
        known = 0; ammo = 0L; tool = 0L; medical = 0L;
        return false;
    }

    // Gargantua 5/0, 2/0, 1/0, 1/1 with every giver covered; host measures every row, clients measure own.
    private static Supply20ExNode[] Supply20ExGargantua(bool allGiversCovered, bool hostZeroProof)
    {
        ulong[] owners = { Supply20H, Supply20B, Supply20C, Supply20D };
        var nodes = new[]
        {
            new Supply20ExNode(Supply20H, owners),
            new Supply20ExNode(Supply20B, owners),
            new Supply20ExNode(Supply20C, owners),
            new Supply20ExNode(Supply20D, owners),
        };
        for (int index = 0; index < nodes.Length; index++) nodes[index].SetRoster(owners, Supply20H);
        // Host measures all four rows (ammo/tool split known, medical not complete in multiplayer).
        nodes[0].SetRow(Supply20H, 5, 0, 0, true, false);
        nodes[0].SetRow(Supply20B, 2, 0, 0, true, false);
        nodes[0].SetRow(Supply20C, 1, 0, 0, true, false);
        nodes[0].SetRow(Supply20D, 1, 1, 0, true, false);
        // Each client measures only its own row; other rows stay zero unknown locally.
        nodes[1].SetRow(Supply20B, 2, 0, 0, true, false);
        nodes[2].SetRow(Supply20C, 1, 0, 0, true, false);
        nodes[3].SetRow(Supply20D, 1, 1, 0, true, false);
        for (int index = 0; index < nodes.Length; index++)
        {
            for (int ownerIndex = 0; ownerIndex < owners.Length; ownerIndex++)
            {
                ulong owner = owners[ownerIndex];
                bool covered = allGiversCovered || !(owner == Supply20D && nodes[index].Lookup == Supply20C);
                if (nodes[index].Lookup == Supply20H) nodes[index].Masks[owner] = (byte)(3 | (covered ? 4 : 0));
                else nodes[index].Masks[owner] = (byte)((owner == nodes[index].Lookup ? 3 : 0) | (covered ? 4 : 0));
            }
        }
        if (hostZeroProof && nodes[0].HostNone != null) nodes[0].HostNone.Add(Supply20D);
        Supply20ExLink(nodes, 0f);
        return nodes;
    }

    private static void Supply20ExPumpUntil(float startNow, Supply20ExNode[] nodes, int cycles)
    {
        float now = startNow;
        for (int cycle = 0; cycle < cycles; cycle++)
        {
            Supply20ExPump(nodes, now, true);
            now += 1f;
        }
    }



    private static void RunSupplyExchange20Scenarios()
    {
        const byte Ammo = 1, Tool = 2, Med = 4;

        // ---- 1. Gargantua rows through the real Tick -> OnSupplyEvidence -> Project path, all givers covered.
        ulong[] owners = { Supply20H, Supply20B, Supply20C, Supply20D };
        Supply20ExNode[] net = Supply20ExGargantua(true, false);
        Supply20ExPumpUntil(0f, net, 2);
        for (int index = 0; index < net.Length; index++)
        {
            Check(Supply20ExView(net[index], Supply20H, out byte hk, out long ha, out long ht, out long hm),
                "gargantua host row projected on node " + index);
            Check(hk == 7 && ha == 5 && ht == 0 && hm == 0, "gargantua H 5/0/0 exact on node " + index + " got " + hk + "/" + ha + "/" + ht + "/" + hm);
            Check(Supply20ExView(net[index], Supply20B, out byte bk, out long ba, out long bt, out long bm)
                && bk == 7 && ba == 2 && bt == 0 && bm == 0, "gargantua B 2/0/0 exact on node " + index);
            Check(Supply20ExView(net[index], Supply20C, out byte ck, out long ca, out long ct, out long cm)
                && ck == 7 && ca == 1 && ct == 0 && cm == 0, "gargantua C 1/0/0 exact on node " + index);
            Check(Supply20ExView(net[index], Supply20D, out byte dk, out long da, out long dt, out long dm)
                && dk == 7 && da == 1 && dt == 1 && dm == 0, "gargantua D 1/1/0 exact on node " + index);
        }

        // ---- 2. One giver's medical coverage for D missing: only D medical stays unknown; host proof turns it 0.
        Supply20ExNode[] partial = Supply20ExGargantua(false, false);
        Supply20ExPumpUntil(0f, partial, 2);
        Check(Supply20ExView(partial[0], Supply20B, out byte pbk, out long pba, out long pbt, out long pbm)
            && pbk == 7 && pba == 2 && pbt == 0 && pbm == 0, "partial coverage still confirms B row zero");
        Check(Supply20ExView(partial[0], Supply20D, out byte pdk, out long pda, out long pdt, out long pdm)
            && (pdk & Med) == 0 && pda == 1 && pdt == 1 && pdm == 0, "missing C coverage leaves D medical unknown, not zero");
        Check(Supply20ExView(partial[1], Supply20D, out byte pd2k, out long pd2a, out long pd2t, out long pd2m)
            && (pd2k & Med) == 0 && pd2a == 1 && pd2t == 1 && pd2m == 0, "client also keeps D medical unknown without proof");
        partial[0].HostNone.Add(Supply20D);
        Supply20ExPumpUntil(2f, partial, 2);
        Check(Supply20ExView(partial[0], Supply20D, out byte hzk, out long hza, out long hzt, out long hzm)
            && hzk == 7 && hza == 1 && hzt == 1 && hzm == 0, "host independent zero proof confirms D medical zero");
        Check(Supply20ExView(partial[1], Supply20D, out byte hz2k, out long hz2a, out long hz2t, out long hz2m)
            && hz2k == 7 && hz2a == 1 && hz2t == 1 && hz2m == 0, "host summary carries the confirmed zero to a client");

        // ---- 3. Different givers to B + B self-use + an old receipt witness: giver sum maxed, never added twice.
        Supply20ExNode[] gifts = Supply20ExGargantua(true, false);
        gifts[0].Medical[Supply20B] = 2L;      // host gave B two
        gifts[1].Medical[Supply20B] = 1L;      // B self-use one
        gifts[2].Medical[Supply20B] = 1L;      // C gave B one
        gifts[3].Medical[Supply20B] = 0L;      // D gave B none (covered zero)
        // Old receipt witness: both host observation and B's own row already count two; must not be summed with givers.
        gifts[0].Row(Supply20B).Impact.SelfMedicalUses = 2L;
        gifts[0].Row(Supply20B).Impact.SelfSupplyUses = 4L;
        gifts[1].Row(Supply20B).Impact.SelfMedicalUses = 2L;
        gifts[1].Row(Supply20B).Impact.SelfSupplyUses = 4L;
        Supply20ExPumpUntil(0f, gifts, 3);
        Check(Supply20ExView(gifts[0], Supply20B, out byte g0k, out _, out _, out long g0m) && g0m == 4 && (g0k & Med) != 0,
            "host: 2 + 1 + 1 = 4 exact, old receipt 2 maxed not added");
        Check(Supply20ExView(gifts[1], Supply20B, out byte g1k, out _, out _, out long g1m) && g1m == 4 && (g1k & Med) != 0,
            "beneficiary B: 4 exact, no double count with self/receipt");
        Check(Supply20ExView(gifts[2], Supply20B, out _, out _, out _, out long g2m) && g2m == 4,
            "third party C sees B medical 4 through host summary");
        // A positive receipt witness higher than the giver sum is preserved as lower bound, never exact by itself.
        gifts[0].Row(Supply20B).Impact.SelfMedicalUses = 9L;
        gifts[1].Row(Supply20B).Impact.SelfMedicalUses = 9L;
        Supply20ExPumpUntil(3f, gifts, 2);
        Check(Supply20ExView(gifts[1], Supply20B, out byte g1bk, out _, out _, out long g1bm) && g1bm == 9 && (g1bk & Med) == 0,
            "conflicting higher witness keeps positive 9 but clears exact medical bit");

        // ---- 4. Direct receive door: sender/role/generation/recipient/order/duplicates/regressions/withdrawal.
        var direct = new[]
        {
            new Supply20ExNode(Supply20H, owners), new Supply20ExNode(Supply20B, owners),
            new Supply20ExNode(Supply20C, owners), new Supply20ExNode(Supply20D, owners),
        };
        for (int index = 0; index < direct.Length; index++) direct[index].SetRoster(owners, Supply20H);
        Supply20ExLink(direct, 0f);
        SquadExchange door = direct[1].Exchange;
        uint genH = direct[0].Exchange.Generation, genB = direct[1].Exchange.Generation, genC = direct[2].Exchange.Generation;
        SupplyEvidence hostSummary = new SupplyEvidence
        {
            Owner = Supply20B, SenderRun = genH, RecipientRun = genB, Revision = 10,
            Ammo = 2, Tool = 0, Medical = 0, Known = 7, Flags = SupplyEvidence.FlagHostAggregate,
        };
        Check(door.OnSupplyEvidence(Supply20H, genH, hostSummary, 0f).Accepted, "host summary accepted from answered hello host");
        Check(!door.OnSupplyEvidence(Supply20H, genH, hostSummary, 0f).Accepted, "duplicate revision refused");
        SupplyEvidence older = hostSummary; older.Revision = 9;
        Check(!door.OnSupplyEvidence(Supply20H, genH, older, 0f).Accepted, "older revision refused");
        SupplyEvidence regressed = hostSummary; regressed.Revision = 11; regressed.Ammo = 1;
        Check(!door.OnSupplyEvidence(Supply20H, genH, regressed, 0f).Accepted, "smaller count at newer revision refused as regression");
        SupplyEvidence higher = hostSummary; higher.Revision = 11; higher.Ammo = 3;
        Check(door.OnSupplyEvidence(Supply20H, genH, higher, 0f).Accepted, "monotone higher revision accepted");
        SupplyEvidence wrongRole = hostSummary; wrongRole.Revision = 12; wrongRole.Flags = SupplyEvidence.FlagSelf;
        Check(!door.OnSupplyEvidence(Supply20H, genH, wrongRole, 0f).Accepted, "self report from a different owner refused");
        SupplyEvidence clientAsHost = hostSummary; clientAsHost.Revision = 12; clientAsHost.SenderRun = genC;
        Check(!door.OnSupplyEvidence(Supply20C, genC, clientAsHost, 0f).Accepted, "host summary from a non-host client refused");
        SupplyEvidence oldGen = hostSummary; oldGen.Revision = 12; oldGen.SenderRun = genH - 1; oldGen.RecipientRun = genB;
        Check(!door.OnSupplyEvidence(Supply20H, genH, oldGen, 0f).Accepted, "body SenderRun mismatching envelope/handshake refused");
        Check(!door.OnSupplyEvidence(Supply20H, genH - 1, hostSummary, 0f).Accepted, "stale envelope generation refused");
        SupplyEvidence wrongRecipient = hostSummary; wrongRecipient.Revision = 12; wrongRecipient.RecipientRun = genB + 1;
        Check(!door.OnSupplyEvidence(Supply20H, genH, wrongRecipient, 0f).Accepted, "recipient run mismatch refused");
        SupplyEvidence self = new SupplyEvidence
        {
            Owner = Supply20B, SenderRun = genB, RecipientRun = genB, Revision = 1,
            Ammo = 1, Tool = 0, Medical = 1, Known = 3, Flags = SupplyEvidence.FlagSelf,
        };
        Check(direct[0].Exchange.OnSupplyEvidence(Supply20B, genB, self, 0f).Accepted, "owner self report accepted");
        SupplyEvidence spoof = self; spoof.Revision = 2; spoof.Owner = Supply20C;
        Check(!direct[0].Exchange.OnSupplyEvidence(Supply20B, genB, spoof, 0f).Accepted, "self report naming another owner refused");
        SupplyEvidence giver = new SupplyEvidence
        {
            Owner = Supply20B, SenderRun = genC, RecipientRun = genB, Revision = 1,
            Ammo = 0, Tool = 0, Medical = 2, Known = 0, Flags = SupplyEvidence.FlagMedicalContribution,
        };
        Check(door.OnSupplyEvidence(Supply20C, genC, giver, 0f).Accepted, "giver positive lower bound with Known=0 accepted");
        SupplyEvidence giverBad = giver; giverBad.Revision = 2; giverBad.Ammo = 1;
        Check(!door.OnSupplyEvidence(Supply20C, genC, giverBad, 0f).Accepted, "giver block carrying ammo refused");
        SupplyEvidence giverWithdraw = giver; giverWithdraw.Revision = 2; giverWithdraw.Medical = 0; giverWithdraw.Known = 0;
        Check(door.OnSupplyEvidence(Supply20C, genC, giverWithdraw, 0f).Accepted, "giver withdrawal Known=0 accepted");
        Check(Supply20ExView(direct[1], Supply20B, out byte wk, out _, out _, out long wm)
            && wm == 2 && (wk & Med) == 0, "withdrawal keeps positive high-water 2 and clears medical exact bit");
        SupplyEvidence echo = hostSummary; echo.Revision = 20;
        Check(!direct[0].Exchange.OnSupplyEvidence(Supply20H, genH, echo, 0f).Accepted, "echo of own packet refused on sender");
        var isolated = new Supply20ExNode(Supply20B, owners);
        isolated.SetRoster(owners, Supply20H);
        Check(!isolated.Exchange.OnSupplyEvidence(Supply20H, genH, hostSummary, 0f).Accepted, "kind7 before v8 hello refused");
        Check(isolated.Exchange.GenerationOf(Supply20H) == 0U, "refused kind7 cannot establish a peer counter or handshake");
        uint otherRun = genH + 5U;
        isolated.Exchange.OnHello(Supply20H, otherRun, 0f, out _, false);
        SupplyEvidence crossRun = hostSummary;
        crossRun.SenderRun = otherRun; crossRun.Revision = 50;
        Check(isolated.Exchange.OnSupplyEvidence(Supply20H, otherRun, crossRun, 0f).Accepted,
            "sender run differs from receiver run and is accepted against the answered hello run");

        // ---- 5. Host migration / new roster change / role loss withdraw old zero, never resurrect it.
        Supply20ExNode[] migrated = Supply20ExGargantua(true, false);
        Supply20ExPumpUntil(0f, migrated, 2);
        Check(Supply20ExView(migrated[1], Supply20D, out byte preK, out _, out _, out long preM) && preK == 7 && preM == 0,
            "before migration D medical zero exact");
        for (int index = 0; index < migrated.Length; index++) migrated[index].SetRoster(owners, Supply20C);
        Check(Supply20ExView(migrated[1], Supply20B, out byte postK, out long postA, out long postT, out long postM)
            && (postK & Med) == 0 && postA == 2 && postT == 0 && postM == 0,
            "host migration withdraws own-row medical zero, keeps known ammo/tool positives");
        Supply20ExLink(migrated, 5f);
        Supply20ExPumpUntil(5f, migrated, 3);
        Check(Supply20ExView(migrated[1], Supply20D, out byte reK, out _, out _, out _) && (reK & Med) == 0,
            "re-link after host migration cannot revive old confirmed zero");
        SupplyEvidence oldHostSummary = new SupplyEvidence
        {
            Owner = Supply20B, SenderRun = genH, RecipientRun = migrated[1].Exchange.Generation, Revision = 77,
            Ammo = 5, Tool = 0, Medical = 0, Known = 7, Flags = SupplyEvidence.FlagHostAggregate,
        };
        Check(!migrated[1].Exchange.OnSupplyEvidence(Supply20H, genH, oldHostSummary, 9f).Accepted,
            "old host summary refused after authority migrated to the new host");
        // New expedition clears and re-establishes; old run packet refused; new run can prove zero again.
        for (int index = 0; index < migrated.Length; index++) migrated[index].Exchange.ResetForExpedition();
        migrated[2].Masks[Supply20H] = 7; migrated[2].Masks[Supply20B] = 7;
        migrated[2].Masks[Supply20C] = 7; migrated[2].Masks[Supply20D] = 7;
        migrated[2].SetRow(Supply20H, 5, 0, 0, true, false);
        migrated[2].SetRow(Supply20B, 2, 0, 0, true, false);
        migrated[2].SetRow(Supply20C, 1, 0, 0, true, false);
        migrated[2].SetRow(Supply20D, 1, 1, 0, true, false);
        for (int index = 0; index < migrated.Length; index++) migrated[index].SetRoster(owners, Supply20C);
        Supply20ExLink(migrated, 20f);
        Supply20ExPumpUntil(20f, migrated, 3);
        Check(Supply20ExView(migrated[1], Supply20D, out byte newK, out long newA, out long newT, out long newM)
            && newK == 7 && newA == 1 && newT == 1 && newM == 0, "new expedition re-confirms fresh evidence after reset");
        SupplyEvidence staleEvidence = new SupplyEvidence
        {
            Owner = Supply20D, SenderRun = genH, RecipientRun = genB, Revision = 99,
            Ammo = 9, Tool = 0, Medical = 0, Known = 7, Flags = SupplyEvidence.FlagHostAggregate,
        };
        Check(!migrated[1].Exchange.OnSupplyEvidence(Supply20H, genH, staleEvidence, 21f).Accepted,
            "packet of previous run refused after generation advance");

        // Roster membership change (D leaves then returns) withdraws zeros and stays tainted.
        ulong[] three = { Supply20H, Supply20B, Supply20C };
        for (int index = 0; index < migrated.Length; index++) migrated[index].SetRoster(three, Supply20C);
        Check(Supply20ExView(migrated[1], Supply20C, out byte leaveK, out _, out _, out _) && (leaveK & Med) == 0,
            "roster change withdraws previously confirmed medical zero");
        for (int index = 0; index < migrated.Length; index++) migrated[index].SetRoster(owners, Supply20C);
        Supply20ExLink(migrated, 25f);
        Supply20ExPumpUntil(25f, migrated, 3);
        Check(Supply20ExView(migrated[0], Supply20C, out byte backK, out _, out _, out _) && (backK & Med) == 0,
            "member rejoin cannot resurrect old zero in the same run");

        // Role/seat loss on B: capture mask withdrawn; explicit known=0 view retains known positives.
        Supply20ExNode[] lost = Supply20ExGargantua(true, false);
        Supply20ExPumpUntil(0f, lost, 2);
        for (int index = 0; index < owners.Length; index++) lost[1].Masks[owners[index]] = 0;
        lost[1].SetRoster(three, Supply20H);
        Check(Supply20ExView(lost[1], Supply20B, out byte lostK, out long lostA, out long lostT, out long lostM)
            && lostK == 0 && lostA == 2 && lostT == 0 && lostM == 0,
            "local seat loss withdraws known mask but keeps measured positive ammo");

        // ---- 6. Incremental send + bounded resend + withdrawal not sticky.
        ulong[] pairOwners = { Supply20H, Supply20B };
        var pair = new[] { new Supply20ExNode(Supply20H, pairOwners), new Supply20ExNode(Supply20B, pairOwners) };
        for (int index = 0; index < pair.Length; index++)
        {
            pair[index].SetRoster(pairOwners, Supply20H);
            pair[index].Masks[Supply20H] = 7; pair[index].Masks[Supply20B] = 7;
        }
        pair[0].SetRow(Supply20H, 1, 0, 0, true, false);
        pair[0].SetRow(Supply20B, 0, 0, 0, true, false);
        pair[1].SetRow(Supply20B, 0, 0, 0, true, false);
        pair[1].SetRow(Supply20H, 0, 0, 0, true, false);
        Supply20ExLink(pair, 0f);
        List<Supply20ExWire> first = Supply20ExPump(pair, 0f, true);
        Check(first.Count > 0, "initial snapshot emits bounded supply evidence");
        Check(Supply20ExPump(pair, 0.5f, true).Count == 0, "no supply evidence between snapshot boundaries");
        Supply20ExPump(pair, 1.1f, true);
        Check(Supply20ExPump(pair, 2.2f, true).Count == 0, "unchanged evidence is not repeated every second");
        List<Supply20ExWire> resent = Supply20ExPump(pair, 5.3f, true);
        Check(resent.Count > 0 && resent.Count <= 8, "unchanged evidence resent at bounded low frequency");
        for (int index = 0; index < resent.Count; index++)
            Check(resent[index].Send.Evidence.Revision > 0U && resent[index].Accepted, "resend uses a fresh accepted revision");
        // B self-use becomes one (covered), then coverage withdrawn while positive stays: Known=0 positive lower bound.
        pair[1].Medical[Supply20B] = 1L;
        Supply20ExPump(pair, 6.4f, true);
        Supply20ExPump(pair, 7.5f, true);
        Check(Supply20ExView(pair[0], Supply20B, out byte upK, out _, out _, out long upM) && upM == 1 && (upK & Med) != 0,
            "incremental giver positive reaches host and confirms");
        pair[1].Masks[Supply20B] = 0;
        Supply20ExPump(pair, 8.6f, true);
        Supply20ExPump(pair, 9.7f, true);
        Check(Supply20ExView(pair[0], Supply20B, out byte downK, out _, out _, out long downM) && downM == 1 && (downK & Med) == 0,
            "withdrawn giver coverage clears exact bit but keeps positive high-water");

        // ---- 7. Old endpoint / legacy compatibility.
        var legacyNode = new Supply20ExNode(Supply20B, owners, false);
        legacyNode.SetRoster(owners, Supply20H);
        legacyNode.SetRow(Supply20B, 2, 0, 0, true, false);
        int legacySupplySends = 0;
        List<SquadSend> legacySends = legacyNode.Exchange.Tick(0f, legacyNode.Measured);
        for (int index = 0; index < legacySends.Count; index++)
            if (legacySends[index].Kind == SquadSendKind.SupplyEvidence) legacySupplySends++;
        Check(legacySupplySends == 0, "old pure exchange without delegates emits no kind7 packet");
        List<CombatPlayer> legacyRows = legacyNode.Exchange.Project(legacyNode.Measured, legacyNode.Lookup, legacyNode.Master);
        Check(legacyRows[0].Impact.HasSupplyView == false, "old pure exchange projection never writes the supply view");
        Check(legacyRows[0].Impact.SelfAmmoUses == 2 && legacyRows[0].Impact.SelfSupplyUses == 2
            && legacyRows[0].Impact.SelfSupplyKindsKnown, "old capture fields stay byte-for-byte after projection");

        // Old kind3 split with medical 0 is not whole-run medical coverage; its ammo/tool split still survives.
        var legacySplitNode = new Supply20ExNode(Supply20H, new[] { Supply20H });
        legacySplitNode.SetRoster(new[] { Supply20H }, Supply20H);
        legacySplitNode.Masks[Supply20H] = 3; // local ammo/tool observation complete; bit 4 (giver) absent
        legacySplitNode.SetRow(Supply20H, 2, 0, 0, true, false);
        Supply20ExView(legacySplitNode, Supply20H, out byte splitK, out long splitA, out long splitT, out long splitM);
        Check((splitK & Med) == 0 && splitM == 0 && splitA == 2 && splitT == 0 && (splitK & Ammo) != 0 && (splitK & Tool) != 0,
            "legacy kind3 medical zero is never read as coverage; legacy ammo/tool split preserved");

        // A remote row carrying an old peer's positive split keeps its known non-medical split under the new view.
        var remoteNode = new Supply20ExNode(Supply20H, new[] { Supply20H, Supply20B, Supply20C });
        ulong[] remoteOwners = { Supply20H, Supply20B, Supply20C };
        remoteNode.SetRoster(remoteOwners, Supply20H);
        remoteNode.Masks[Supply20C] = 3;
        remoteNode.SetRow(Supply20B, 0, 0, 0, false, false);
        remoteNode.SetRow(Supply20C, 5, 0, 0, true, false);
        Supply20ExView(remoteNode, Supply20C, out byte remK, out long remA, out long remT, out long remM);
        Check((remK & Ammo) != 0 && (remK & Tool) != 0 && (remK & Med) == 0 && remA == 5 && remT == 0 && remM == 0,
            "old positive split on a remote row keeps its known non-medical fields under the new projection");
    }
}
