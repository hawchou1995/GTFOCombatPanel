using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

// Supply-20 relay: legacy v8 B -> new host A -> new client C, plus the identity, contradiction, round
// switch, late split, withdrawal and missing-measured-row edges. Only the real production doors are
// driven: Tick / OnHello / OnSnapshot / OnSupplyKinds / OnSupplyEvidence / Project.
internal static partial class Program
{
    private const ulong RelayA = 0x1001UL, RelayB = 0x2002UL, RelayC = 0x3003UL;

    private sealed class RelayNode
    {
        internal readonly ulong Lookup;
        internal bool Master;
        internal readonly SquadExchange Exchange = new SquadExchange();
        internal readonly Dictionary<ulong, byte> Masks = new Dictionary<ulong, byte>();
        internal readonly Dictionary<ulong, long> Medical = new Dictionary<ulong, long>();
        internal readonly HashSet<ulong> HostNone = new HashSet<ulong>();
        internal readonly List<CombatPlayer> Measured = new List<CombatPlayer>();

        internal RelayNode(ulong lookup, ulong[] owners, bool configureEvidence)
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

    private struct RelayBState
    {
        internal long Total, Ammo, Tool, Med;
        internal bool KindsKnown, HasView;
        internal byte Known;
        internal long ViewAmmo, ViewTool, ViewMed;
        internal string Cell;

        internal bool Same(in RelayBState other)
            => Total == other.Total && Ammo == other.Ammo && Tool == other.Tool && Med == other.Med
                && KindsKnown == other.KindsKnown && HasView == other.HasView && Known == other.Known
                && ViewAmmo == other.ViewAmmo && ViewTool == other.ViewTool && ViewMed == other.ViewMed;
    }

    private sealed class RelayRun
    {
        internal RelayNode A, B, C;
        internal readonly List<string> Log = new List<string>();
        internal int AToCSnapB, AToCKindsForB, AToCKind7ForB;
        internal int BToASnapB, BToAKindsB;
        internal bool BToASnapAccepted, BToAKindsAccepted;
        internal uint BSnapTotal, BSnapAmmo, BKindsTotal, BKindsAmmo, BKindsTool, BKindsMed;
        internal uint AToCKindsTotal, AToCKindsAmmo, AToCKindsTool, AToCKindsMed;
        internal bool SummarySeen;
        internal uint SummaryAmmo, SummaryTool, SummaryMed, SummaryKnown, SummaryFlags;
    }

    private static RelayRun RelaySetup(long bAmmo, long bTool, long bMedical, bool bKindsKnown,
        byte aMaskForB, long aMedicalForB, bool aHostNoneForB,
        long aMeasuredBAmmo, long aMeasuredBTool, long aMeasuredBMedical, bool aMeasuredBKindsKnown)
    {
        ulong[] owners = { RelayA, RelayB, RelayC };
        var run = new RelayRun
        {
            A = new RelayNode(RelayA, owners, true),
            B = new RelayNode(RelayB, owners, false),
            C = new RelayNode(RelayC, owners, true),
        };
        run.A.SetRoster(owners, RelayA);
        run.B.SetRoster(owners, RelayA);
        run.C.SetRoster(owners, RelayA);
        run.A.SetRow(RelayA, 0, 0, 0, false, false);
        run.A.SetRow(RelayB, aMeasuredBAmmo, aMeasuredBTool, aMeasuredBMedical, aMeasuredBKindsKnown, false);
        run.A.SetRow(RelayC, 0, 0, 0, false, false);
        run.B.SetRow(RelayB, bAmmo, bTool, bMedical, bKindsKnown, false);
        run.C.SetRow(RelayA, 0, 0, 0, false, false);
        run.C.SetRow(RelayB, 0, 0, 0, false, false);
        run.C.SetRow(RelayC, 0, 0, 0, false, false);
        run.A.Masks[RelayB] = aMaskForB;
        run.A.Medical[RelayB] = aMedicalForB;
        if (aHostNoneForB) run.A.HostNone.Add(RelayB);
        RelayLink(run, 0f);
        return run;
    }

    // Handshakes: A<->B and A<->C only. C and B never exchange a hello.
    private static void RelayLink(RelayRun run, float now)
    {
        run.A.Exchange.OnHello(RelayB, run.B.Exchange.Generation, now, out _, false);
        run.A.Exchange.OnHello(RelayC, run.C.Exchange.Generation, now, out _, false);
        run.B.Exchange.OnHello(RelayA, run.A.Exchange.Generation, now, out _, false);
        run.C.Exchange.OnHello(RelayA, run.A.Exchange.Generation, now, out _, false);
    }

    private static SquadDecision RelayDeliver(RelayNode from, RelayNode target, SquadSend send, float now)
    {
        switch (send.Kind)
        {
            case SquadSendKind.Hello:
                return target.Exchange.OnHello(from.Lookup, send.Generation, now, out _, false);
            case SquadSendKind.Snapshot:
                return target.Exchange.OnSnapshot(from.Lookup, send.Generation, send.Snapshot, now);
            case SquadSendKind.SupplyKinds:
                return target.Exchange.OnSupplyKinds(from.Lookup, send.Generation, send.Kinds, now);
            case SquadSendKind.SupplyEvidence:
                return target.Exchange.OnSupplyEvidence(from.Lookup, send.Generation, send.Evidence, now);
            default:
                return new SquadDecision(false, "not delivered in repro", from.Lookup, send.Generation, 0U);
        }
    }

    private static void RelayPump(RelayRun run, float now)
    {
        // B only talks to A: legacy v8 hello / snapshot / kinds. No kind7 from B, nothing delivered to C.
        List<SquadSend> bSends = run.B.Exchange.Tick(now, run.B.Measured);
        for (int i = 0; i < bSends.Count; i++)
        {
            SquadSend send = bSends[i];
            if (send.Target != RelayA) continue;
            if (send.Kind != SquadSendKind.Hello && send.Kind != SquadSendKind.Snapshot && send.Kind != SquadSendKind.SupplyKinds) continue;
            SquadDecision decision = RelayDeliver(run.B, run.A, send, now);
            if (send.Kind == SquadSendKind.Snapshot && send.Snapshot.Owner == RelayB)
            {
                run.BToASnapB++;
                run.BToASnapAccepted = decision.Accepted;
                run.BSnapTotal = send.Snapshot.SelfSupplyUses;
                run.BSnapAmmo = send.Snapshot.SelfAmmoUses;
                run.Log.Add("B->A Snapshot owner=B total=" + run.BSnapTotal + " ammo=" + run.BSnapAmmo
                    + " accepted=" + decision.Accepted + " reason=" + decision.Reason);
            }
            else if (send.Kind == SquadSendKind.SupplyKinds && send.Kinds.Owner == RelayB)
            {
                run.BToAKindsB++;
                run.BToAKindsAccepted = decision.Accepted;
                run.BKindsTotal = send.Kinds.Total;
                run.BKindsAmmo = send.Kinds.Ammo;
                run.BKindsTool = send.Kinds.Tool;
                run.BKindsMed = send.Kinds.Medical;
                run.Log.Add("B->A SupplyKinds owner=B total=" + run.BKindsTotal + " a/t/m=" + run.BKindsAmmo + "/"
                    + run.BKindsTool + "/" + run.BKindsMed + " accepted=" + decision.Accepted + " reason=" + decision.Reason);
            }
            else
            {
                run.Log.Add("B->A " + send.Kind + " accepted=" + decision.Accepted + " reason=" + decision.Reason);
            }
        }
        RelayHostSend(run, now);
    }

    // A (real host Tick) resends everything addressed to C; C receives through the real On... doors.
    private static void RelayHostSend(RelayRun run, float now)
    {
        List<SquadSend> aSends = run.A.Exchange.Tick(now, run.A.Measured);
        for (int i = 0; i < aSends.Count; i++)
        {
            SquadSend send = aSends[i];
            if (send.Target != RelayC) continue;
            if (send.Kind == SquadSendKind.Snapshot && send.Snapshot.Owner == RelayB)
            {
                run.AToCSnapB++;
                run.Log.Add("A->C Snapshot owner=B total=" + send.Snapshot.SelfSupplyUses + " ammo=" + send.Snapshot.SelfAmmoUses);
            }
            else if (send.Kind == SquadSendKind.SupplyKinds && send.Kinds.Owner == RelayB)
            {
                run.AToCKindsForB++;
                run.AToCKindsTotal = send.Kinds.Total;
                run.AToCKindsAmmo = send.Kinds.Ammo;
                run.AToCKindsTool = send.Kinds.Tool;
                run.AToCKindsMed = send.Kinds.Medical;
                run.Log.Add("A->C SupplyKinds owner=B total=" + send.Kinds.Total + " a/t/m=" + send.Kinds.Ammo + "/"
                    + send.Kinds.Tool + "/" + send.Kinds.Medical);
            }
            else if (send.Kind == SquadSendKind.SupplyEvidence && send.Evidence.Owner == RelayB)
            {
                run.AToCKind7ForB++;
                run.SummarySeen = true;
                run.SummaryAmmo = send.Evidence.Ammo;
                run.SummaryTool = send.Evidence.Tool;
                run.SummaryMed = send.Evidence.Medical;
                run.SummaryKnown = send.Evidence.Known;
                run.SummaryFlags = send.Evidence.Flags;
                run.Log.Add("A->C kind7 owner=B flags=" + send.Evidence.Flags + " known=" + send.Evidence.Known
                    + " a/t/m=" + send.Evidence.Ammo + "/" + send.Evidence.Tool + "/" + send.Evidence.Medical
                    + " rev=" + send.Evidence.Revision);
            }
            SquadDecision decision = RelayDeliver(run.A, run.C, send, now);
            if (send.Kind != SquadSendKind.Snapshot && send.Kind != SquadSendKind.SupplyKinds
                && !(send.Kind == SquadSendKind.SupplyEvidence && send.Evidence.Owner == RelayB))
                run.Log.Add("A->C " + send.Kind + " accepted=" + decision.Accepted + " reason=" + decision.Reason);
        }
    }

    private static RelayBState RelayState(RelayNode node, string tag)
    {
        var state = new RelayBState { Cell = "(row missing)" };
        List<CombatPlayer> rows = node.Exchange.Project(node.Measured, node.Lookup, node.Master);
        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index] == null || rows[index].Lookup != RelayB) continue;
            ImpactCounters impact = rows[index].Impact;
            state.Total = impact.SelfSupplyUses;
            state.Ammo = impact.SelfAmmoUses;
            state.Tool = impact.SelfToolUses;
            state.Med = impact.SelfMedicalUses;
            state.KindsKnown = impact.SelfSupplyKindsKnown;
            state.HasView = impact.HasSupplyView;
            state.Known = impact.SupplyKnownMask;
            state.ViewAmmo = impact.ViewAmmoUses;
            state.ViewTool = impact.ViewToolUses;
            state.ViewMed = impact.ViewMedicalUses;
            state.Cell = state.HasView
                ? CombatStrings.SupplyCellView("100%", state.Known, state.ViewAmmo, state.ViewTool, state.ViewMed)
                : CombatStrings.SupplyCellWithCoverage("100%", state.Total, state.Ammo, state.Tool, state.Med, state.KindsKnown, false);
            Console.WriteLine("OBS " + tag + " B total=" + state.Total + " ammo=" + state.Ammo + " tool=" + state.Tool
                + " med=" + state.Med + " kindsKnown=" + state.KindsKnown + " | view has=" + state.HasView
                + " known=" + state.Known + " a/t/m=" + state.ViewAmmo + "/" + state.ViewTool + "/" + state.ViewMed
                + " cell=[" + state.Cell + "]");
            break;
        }
        return state;
    }

    private static CombatPlayer RelayRow(RelayNode node, ulong owner)
    {
        List<CombatPlayer> rows = node.Exchange.Project(node.Measured, node.Lookup, node.Master);
        for (int index = 0; index < rows.Count; index++)
            if (rows[index] != null && rows[index].Lookup == owner) return rows[index];
        return null;
    }

    private static void RunSupplyRelay20Scenarios()
    {
        // ---- 1. Main: old B (legacy 3 / 1/1/1, no kind7) -> new host A (local B row 0/incomplete,
        //         LocalMask(B) is 4 or 0, HostCanConfirmNoMedical(B)=false) -> new client C (B row 0/incomplete).
        for (int variant = 0; variant < 2; variant++)
        {
            byte mask = variant == 0 ? (byte)4 : (byte)0;
            string tag = "1.mask=" + mask;
            RelayRun run = RelaySetup(1, 1, 1, true, mask, 0L, false, 0, 0, 0, false);
            RelayPump(run, 1f);
            RelayBState first = RelayState(run.C, tag + ".cycle1");
            Console.WriteLine("OBS " + tag + " A->C snapB=" + run.AToCSnapB + " kindsB=" + run.AToCKindsForB
                + " kind7B=" + run.AToCKind7ForB + " summary(seen=" + run.SummarySeen + " flags=" + run.SummaryFlags
                + " known=" + run.SummaryKnown + " a/t/m=" + run.SummaryAmmo + "/" + run.SummaryTool + "/" + run.SummaryMed + ")");
            Console.WriteLine("LOG " + tag + " " + string.Join(" | ", run.Log));
            Check(run.BToASnapB > 0 && run.BToASnapAccepted && run.BSnapTotal == 3U && run.BSnapAmmo == 1U,
                tag + ": setup B legacy snapshot total=3/ammo=1 accepted by A");
            Check(run.BToAKindsB > 0 && run.BToAKindsAccepted && run.BKindsTotal == 3U && run.BKindsAmmo == 1U
                && run.BKindsTool == 1U && run.BKindsMed == 1U,
                tag + ": setup B legacy SupplyKinds 1/1/1 accepted by A");
            Check(run.AToCKindsForB > 0 && run.AToCKindsTotal == 3U && run.AToCKindsAmmo == 1U
                && run.AToCKindsTool == 1U && run.AToCKindsMed == 1U,
                tag + ": A forwards B legacy SupplyKinds (1/1/1) to C through real Tick matching outbound 3/1");
            Check(first.Total == 3 && first.Ammo == 1 && first.Tool == 1 && first.Med == 1 && first.KindsKnown,
                tag + ": C keeps B original total=3 and 1/1/1 breakdown");
            Check(first.HasView && first.ViewAmmo == 1 && first.ViewTool == 1 && first.ViewMed == 1,
                tag + ": C supply view keeps B 1/1/1 (hasView=" + first.HasView + " known=" + first.Known
                + " a/t/m=" + first.ViewAmmo + "/" + first.ViewTool + "/" + first.ViewMed + ")");
            RelayPump(run, 5f);
            RelayBState second = RelayState(run.C, tag + ".cycle2");
            Check(second.Same(in first), tag + ": repeating the relay a second time changes nothing");
        }

        // ---- 2a. Old B positive equals the host's independent observation (A measured row = same 1/1/1):
        //          values must be maxed, never duplicated.
        {
            const string tag = "2a.same-observation-measured";
            RelayRun run = RelaySetup(1, 1, 1, true, 4, 0L, false, 1, 1, 1, true);
            RelayPump(run, 1f);
            RelayBState first = RelayState(run.C, tag + ".cycle1");
            Check(first.Total == 3 && first.Ammo == 1 && first.Tool == 1 && first.Med == 1 && first.KindsKnown,
                tag + ": C keeps B 3 and 1/1/1 when host observation equals B positive");
            Check(first.HasView && first.ViewAmmo == 1 && first.ViewTool == 1 && first.ViewMed == 1,
                tag + ": C view shows 1/1/1 without double count (med=" + first.ViewMed + " total=" + first.Total + ")");
            Check(first.ViewMed != 2 && first.Total != 6, tag + ": equal positive is not added twice");
            RelayPump(run, 5f);
            RelayBState second = RelayState(run.C, tag + ".cycle2");
            Check(second.Same(in first), tag + ": repeat cycle 2 stable");
        }

        // ---- 2b. Host independent giver observation medical=1 (LocalMask(B)=4) equals B legacy medical=1.
        {
            const string tag = "2b.same-observation-giver";
            RelayRun run = RelaySetup(1, 1, 1, true, 4, 1L, false, 0, 0, 0, false);
            RelayPump(run, 1f);
            RelayBState first = RelayState(run.C, tag + ".cycle1");
            Check(first.ViewMed == 1, tag + ": host giver medical=1 equals B legacy 1 and is not doubled (got " + first.ViewMed + ")");
            Check(first.Tool == 1 && first.ViewTool == 1,
                tag + ": B legacy tool=1 breakdown reaches C (legacy=" + first.Tool + " view=" + first.ViewTool + ")");
            Check(first.ViewMed != 2, tag + ": giver observation and old split do not add up to 2 medical");
            RelayPump(run, 5f);
            RelayBState second = RelayState(run.C, tag + ".cycle2");
            Check(second.Same(in first), tag + ": repeat cycle 2 stable");
        }

        // ---- 3. B never used a medical pack (legacy 2 / 1/1/0); A has reliable independent medical zero
        //         (HostCanConfirmNoMedical(B)=true). A must forward the breakdown and the exact 0.
        {
            const string tag = "3.host-medical-zero";
            RelayRun run = RelaySetup(1, 1, 0, true, 0, 0L, true, 0, 0, 0, false);
            RelayPump(run, 1f);
            RelayBState first = RelayState(run.C, tag + ".cycle1");
            Check(run.BToASnapAccepted && run.BSnapTotal == 2U && run.BSnapAmmo == 1U,
                tag + ": setup B legacy snapshot total=2/ammo=1 accepted by A");
            Check(run.BToAKindsAccepted && run.BKindsAmmo == 1U && run.BKindsTool == 1U && run.BKindsMed == 0U,
                tag + ": setup B legacy SupplyKinds 1/1/0 accepted by A");
            Check(first.Total == 2 && first.Ammo == 1 && first.Tool == 1 && first.Med == 0 && first.KindsKnown,
                tag + ": C keeps B breakdown 1/1/0 after relay");
            Check(first.HasView && (first.Known & 4) != 0 && first.ViewMed == 0,
                tag + ": C shows exact medical 0 from host independent proof (hasView=" + first.HasView
                + " known=" + first.Known + " med=" + first.ViewMed + ")");
            Check(first.HasView && first.ViewAmmo == 1 && first.ViewTool == 1,
                tag + ": C view carries forwarded breakdown 1/1 (a/t=" + first.ViewAmmo + "/" + first.ViewTool + ")");
            Check(run.SummarySeen && run.SummaryAmmo == 1U && run.SummaryTool == 1U && run.SummaryMed == 0U,
                tag + ": A host summary carries B breakdown 1/1 and 0 (seen=" + run.SummarySeen + " flags=" + run.SummaryFlags
                + " known=" + run.SummaryKnown + " a/t/m=" + run.SummaryAmmo + "/" + run.SummaryTool + "/" + run.SummaryMed + ")");
            RelayPump(run, 5f);
            RelayBState second = RelayState(run.C, tag + ".cycle2");
            Check(second.Same(in first), tag + ": repeat cycle 2 stable");
        }

        // ---- 4a. Same total from two sources but different ammo: client-owned pair and split win together,
        //          the forwarded split matches the real outbound total/ammo, and no raw/outcome value moves.
        {
            const string tag = "4a.contradictory-same-total";
            RelayRun run = RelaySetup(1, 1, 1, true, 0, 0L, false, 2, 1, 0, true);
            run.A.Row(RelayB).Total.AddEnemyDamage(50);
            RelayPump(run, 1f);
            RelayBState first = RelayState(run.C, tag + ".cycle1");
            Check(first.Total == 3 && first.Ammo == 1 && first.Tool == 1 && first.Med == 1 && first.KindsKnown,
                tag + ": client-owned pair/kind wins and stays 3 / 1/1/1 on C");
            Check(run.AToCKindsForB > 0 && run.AToCKindsTotal == 3U && run.AToCKindsAmmo == 1U
                  && run.AToCKindsTool == 1U && run.AToCKindsMed == 1U,
                tag + ": forwarded split matches actual outbound total/ammo 3/1 (1/1/1)");
            ImpactCounters measuredB = run.A.Row(RelayB).Impact;
            Check(measuredB.SelfSupplyUses == 3 && measuredB.SelfAmmoUses == 2 && measuredB.SelfToolUses == 1
                  && measuredB.SelfMedicalUses == 0 && measuredB.SelfSupplyKindsKnown,
                tag + ": host raw measured row is not rewritten by forwarding");
            CombatPlayer cRow = RelayRow(run.C, RelayB);
            Check(cRow != null && Math.Abs(cRow.Total.EnemyDamage - 50) < 0.01
                  && Math.Abs(run.A.Row(RelayB).Total.EnemyDamage - 50) < 0.01,
                tag + ": forwarded damage stays 50");
            RelayPump(run, 5f);
            RelayBState second = RelayState(run.C, tag + ".cycle2");
            CombatPlayer cAgain = RelayRow(run.C, RelayB);
            Check(second.Same(in first) && cAgain != null && Math.Abs(cAgain.Total.EnemyDamage - 50) < 0.01,
                tag + ": repeat cycle neither doubles supply nor damage");
        }

        // ---- 4b. Same total and different ammo in the cached split: the cache's exact pairing refuses it,
        //          so nothing contradictory is forwarded and the row keeps its kinds unknown.
        {
            const string tag = "4b.mismatched-split-not-forwarded";
            RelayRun run = RelaySetup(1, 1, 1, true, 0, 0L, false, 0, 0, 0, false);
            uint bGen = run.B.Exchange.Generation;
            List<SquadSend> bSends = run.B.Exchange.Tick(0f, run.B.Measured);
            for (int index = 0; index < bSends.Count; index++)
            {
                SquadSend send = bSends[index];
                if (send.Target == RelayA && send.Kind == SquadSendKind.Snapshot && send.Snapshot.Owner == RelayB)
                    run.A.Exchange.OnSnapshot(RelayB, send.Generation, send.Snapshot, 0.5f);
            }
            var badSplit = new SyncProtocol.SupplyKinds { Owner = RelayB, Total = 3, Ammo = 2, Tool = 1, Medical = 0 };
            SquadDecision bad = run.A.Exchange.OnSupplyKinds(RelayB, bGen, badSplit, 0.5f);
            Check(bad.Accepted && badSplit.IsUsable,
                tag + ": the same-run mismatched split reaches the cache as a candidate");
            RelayHostSend(run, 1f);
            RelayBState first = RelayState(run.C, tag);
            Check(run.AToCSnapB == 1 && run.AToCKindsForB == 0,
                tag + ": no split is forwarded when its ammo does not match the outbound row (kinds=" + run.AToCKindsForB + ")");
            Check(first.Total == 3 && first.Ammo == 1 && !first.KindsKnown,
                tag + ": C keeps the paired row 3/1 with kinds unknown instead of a contradictory split");
        }

        // ---- 5. Round switch: the old round's cache/ledger is gone, the new round's values are relayed,
        //          and late packets of the old generation are refused and never forwarded.
        {
            const string tag = "5.round-switch-resend";
            RelayRun run = RelaySetup(1, 1, 1, true, 0, 0L, false, 0, 0, 0, false);
            RelayPump(run, 1f);
            uint oldGen = run.B.Exchange.Generation;
            run.A.Exchange.ResetForExpedition();
            run.B.Exchange.ResetForExpedition();
            run.C.Exchange.ResetForExpedition();
            Check(run.A.Exchange.Generation == 2 && run.B.Exchange.Generation == 2 && run.C.Exchange.Generation == 2,
                tag + ": a new round advances every machine's run counter");
            run.B.SetRow(RelayB, 2, 1, 1, true, false);
            RelayLink(run, 2f);
            run.AToCSnapB = 0; run.AToCKindsForB = 0; run.AToCKind7ForB = 0;
            RelayPump(run, 3f);
            RelayBState first = RelayState(run.C, tag + ".cycle1");
            Check(run.BToASnapAccepted && run.BSnapTotal == 4U && run.BSnapAmmo == 2U && run.BToAKindsAccepted,
                tag + ": the new round's legacy snapshot 4/2 and split are accepted");
            Check(first.Total == 4 && first.Ammo == 2 && first.Tool == 1 && first.Med == 1 && first.KindsKnown,
                tag + ": C shows the new round's 4 / 2/1/1");
            Check(run.AToCKindsForB > 0 && run.AToCKindsTotal == 4U && run.AToCKindsAmmo == 2U
                  && run.AToCKindsTool == 1U && run.AToCKindsMed == 1U,
                tag + ": the host forwards the new round's matching split");
            var staleSnap = new SyncSnapshot { Owner = RelayB, SelfSupplyUses = 3, SelfAmmoUses = 1 };
            var staleKinds = new SyncProtocol.SupplyKinds { Owner = RelayB, Total = 3, Ammo = 1, Tool = 1, Medical = 1 };
            Check(!run.A.Exchange.OnSnapshot(RelayB, oldGen, staleSnap, 4f).Accepted,
                tag + ": a late snapshot of the previous round is refused");
            Check(!run.A.Exchange.OnSupplyKinds(RelayB, oldGen, staleKinds, 4f).Accepted,
                tag + ": a late split of the previous round is refused");
            run.AToCSnapB = 0; run.AToCKindsForB = 0;
            RelayHostSend(run, 5f);
            Check(run.AToCSnapB > 0 && run.AToCKindsForB > 0 && run.AToCKindsTotal == 4U && run.AToCKindsAmmo == 2U,
                tag + ": the resend still carries only the new round's 4/2 and split");
            RelayBState second = RelayState(run.C, tag + ".cycle2");
            Check(second.Same(in first), tag + ": the stale packets leave C's new-round state unchanged");
        }

        // ---- 6. Late split: the new row 5/2 arrives alone, the old split (3/1) does not pair with it and is
        //          not forwarded; the matching split arriving later is forwarded and applies.
        {
            const string tag = "6.late-kind3";
            RelayRun run = RelaySetup(1, 1, 1, true, 0, 0L, false, 0, 0, 0, false);
            RelayPump(run, 1f);
            uint bGen = run.B.Exchange.Generation;
            var newer = new SyncSnapshot { Owner = RelayB, SelfSupplyUses = 5, SelfAmmoUses = 2 };
            Check(run.A.Exchange.OnSnapshot(RelayB, bGen, newer, 1.5f).Accepted,
                tag + ": the newer v8 row 5/2 is accepted");
            run.AToCSnapB = 0; run.AToCKindsForB = 0; run.AToCKind7ForB = 0;
            RelayHostSend(run, 2.2f);
            Check(run.AToCSnapB > 0 && run.AToCKindsForB == 0,
                tag + ": the new row 5/2 is forwarded alone while its split is still late");
            var lateKinds = new SyncProtocol.SupplyKinds { Owner = RelayB, Total = 5, Ammo = 2, Tool = 1, Medical = 2 };
            Check(lateKinds.IsUsable && run.A.Exchange.OnSupplyKinds(RelayB, bGen, lateKinds, 2.5f).Accepted,
                tag + ": the late matching split 5/2/1/2 is accepted");
            run.AToCSnapB = 0; run.AToCKindsForB = 0;
            RelayHostSend(run, 3.3f);
            Check(run.AToCSnapB > 0 && run.AToCKindsForB > 0 && run.AToCKindsTotal == 5U && run.AToCKindsAmmo == 2U
                  && run.AToCKindsTool == 1U && run.AToCKindsMed == 2U,
                tag + ": the late split is forwarded once it pairs with the outbound 5/2");
            RelayBState state = RelayState(run.C, tag);
            Check(state.Total == 5 && state.Ammo == 2 && state.Tool == 1 && state.Med == 2 && state.KindsKnown,
                tag + ": C ends at the paired 5 / 2/1/2");
        }

        // ---- 7. Withdrawn old zero: the host's independent no-medical proof is withdrawn, so the next
        //          summary must clear the old exact medical-zero bit while keeping known ammo/tool 1/1.
        {
            const string tag = "7.withdrawn-medical-zero";
            RelayRun run = RelaySetup(1, 1, 0, true, 0, 0L, true, 0, 0, 0, false);
            RelayPump(run, 1f);
            RelayBState first = RelayState(run.C, tag + ".cycle1");
            Check(first.Med == 0 && first.HasView && first.Known == 7 && first.ViewMed == 0,
                tag + ": host proof first makes B medical zero exact on C (known=" + first.Known + ")");
            run.A.HostNone.Remove(RelayB);
            run.AToCKind7ForB = 0;
            RelayHostSend(run, 2.2f);
            Console.WriteLine("OBS " + tag + " A->C kind7B=" + run.AToCKind7ForB + " summary flags=" + run.SummaryFlags
                + " known=" + run.SummaryKnown + " a/t/m=" + run.SummaryAmmo + "/" + run.SummaryTool + "/" + run.SummaryMed);
            Check(run.AToCKind7ForB > 0 && run.SummaryMed == 0U && (run.SummaryKnown & 4) == 0
                  && (run.SummaryKnown & 3) == 3,
                tag + ": the new host summary withdraws the old medical zero proof and keeps 1/1");
            RelayBState second = RelayState(run.C, tag + ".cycle2");
            Check(second.Total == 2 && second.Ammo == 1 && second.Tool == 1 && second.Med == 0
                  && second.Known == 3 && second.ViewMed == 0,
                tag + ": C keeps the positive 1/1/0 but drops the old exact medical bit (known=" + second.Known + ")");
        }

        // ---- 8. Real identity and permissions: only the host may relay another player's row or split,
        //          only the current host's summary is taken, and kind7 never establishes a handshake.
        {
            const string tag = "8.identity-permission";
            RelayRun run = RelaySetup(1, 1, 1, true, 0, 0L, false, 0, 0, 0, false);
            uint bGen = run.B.Exchange.Generation, cGen = run.C.Exchange.Generation;
            var kindsForB = new SyncProtocol.SupplyKinds { Owner = RelayB, Total = 3, Ammo = 1, Tool = 1, Medical = 1 };
            Check(kindsForB.IsUsable && !run.A.Exchange.OnSupplyKinds(RelayC, cGen, kindsForB, 0.5f).Accepted,
                tag + ": a non-host client cannot relay another player's split");
            var snapForB = new SyncSnapshot { Owner = RelayB, SelfSupplyUses = 3, SelfAmmoUses = 1 };
            Check(!run.A.Exchange.OnSnapshot(RelayC, cGen, snapForB, 0.5f).Accepted,
                tag + ": a non-host client cannot describe another player's row");
            var kindsForC = new SyncProtocol.SupplyKinds { Owner = RelayC, Total = 2, Ammo = 1, Tool = 1, Medical = 0 };
            Check(!run.A.Exchange.OnSupplyKinds(RelayB, bGen, kindsForC, 0.5f).Accepted,
                tag + ": the old client cannot speak for a third player's split");
            var clientSummary = new SupplyEvidence
            {
                Owner = RelayB, SenderRun = cGen, RecipientRun = run.A.Exchange.Generation, Revision = 1,
                Ammo = 1, Tool = 1, Medical = 0, Known = 3, Flags = SupplyEvidence.FlagHostAggregate,
            };
            Check(clientSummary.IsUsable && !run.A.Exchange.OnSupplyEvidence(RelayC, cGen, clientSummary, 0.5f).Accepted,
                tag + ": a client's host-summary block is refused");
            var early = new SupplyEvidence
            {
                Owner = RelayB, SenderRun = 1U, RecipientRun = 1U, Revision = 1,
                Ammo = 1, Tool = 1, Medical = 1, Known = 3, Flags = SupplyEvidence.FlagSelf,
            };
            var isolated = new RelayNode(RelayB, new[] { RelayA, RelayB, RelayC }, true);
            isolated.SetRoster(new[] { RelayA, RelayB, RelayC }, RelayA);
            Check(early.IsUsable && !isolated.Exchange.OnSupplyEvidence(RelayA, 1U, early, 0.5f).Accepted
                  && isolated.Exchange.GenerationOf(RelayA) == 0U,
                tag + ": a kind7 block cannot establish a handshake or a peer counter");
            RelayPump(run, 1f);
            Check(run.AToCKindsForB > 0 && RelayState(run.C, tag).KindsKnown,
                tag + ": C accepts the split relayed by the real host");
        }

        // ---- 9. Host holds no measured row for the beneficiary at all: the cached row and split are merged
        //          for real and relayed/summarised, without creating a measured row.
        {
            const string tag = "9.host-without-measured-row";
            RelayRun run = RelaySetup(1, 1, 1, true, 0, 0L, false, 0, 0, 0, false);
            run.A.Measured.RemoveAll(row => row.Lookup == RelayB);
            Check(run.A.Row(RelayB) == null, tag + ": the host starts with no measured row for B");
            RelayPump(run, 1f);
            RelayBState state = RelayState(run.C, tag + ".cycle1");
            Check(run.AToCSnapB > 0 && run.AToCKindsForB > 0 && run.AToCKind7ForB > 0,
                tag + ": the host merges the cached row and forwards snapshot, split and summary");
            Check(state.Total == 3 && state.Ammo == 1 && state.Tool == 1 && state.Med == 1 && state.KindsKnown
                  && state.HasView && state.ViewAmmo == 1 && state.ViewTool == 1 && state.ViewMed == 1,
                tag + ": C shows the merged 3 / 1/1/1");
            Check(run.A.Row(RelayB) == null, tag + ": no measured row is created by the relay");
        }
    }
}
