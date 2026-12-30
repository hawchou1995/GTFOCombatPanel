using System;
using HawChow.GTFOCombatPanel;

internal static partial class Program
{
    private const ulong LtHost = 0x9301UL, LtOwner = 0x9303UL;
    private sealed class LtCtx : ISnapshotCacheContext
    {
        public uint Epoch { get; set; } = 2u;
        public ulong Host { get; set; } = LtHost;
        public uint HostRun { get; set; } = 1u;
        public bool TrySenderNote(ulong s, out uint highest, out uint epoch) { highest = 1u; epoch = 1u; return true; }
        public SnapshotAuthority Authority(out ulong host, out uint hostRun) { host = Host; hostRun = HostRun; return SnapshotAuthority.RemoteHost; }
    }
    private static int _ltA, _ltF;
    private static void LtCheck(bool ok, string d) { _ltA++; if (!ok) _ltF++; Console.WriteLine((ok ? "CPLIFE-OK: " : "CPLIFE-FAIL: ") + d); }
    private static void LtLog(string d) => Console.WriteLine("CPLIFE-LOG: " + d);
    private static SyncProtocol.SupplyKinds LtK(ulong o, uint t, uint a, uint tool, uint med)
        => new SyncProtocol.SupplyKinds { Owner = o, Total = t, Ammo = a, Tool = tool, Medical = med };

    private static ResumeSquad LtPrior(int counts)
    {
        _resumeNow = 1f;
        var squad = ResumeSquad.Of(ResumeLocal, ResumeHost, ResumeHost, ResumePeer, ResumeOther);
        squad.Exchange.ResetForExpedition();
        squad.Seat();
        squad.Exchange.ObserveExpedition(ResumeSession);
        ResumeHello(ResumeHost, 3u);
        ResumeHello(ResumePeer, 2u);
        bool all = true;
        for (int k = 1; k <= counts; k++)
        {
            uint t = (uint)(k + 2), a = (uint)k;
            _resumeNow = 1f + k;
            ResumeSnapshot(ResumeHost, 3u, ResumePeer, t, a, 0u, 0u, false);
            bool h = squad.LastKind == "snapshot" && squad.LastAccepted;
            ResumeSnapshot(ResumePeer, 2u, ResumePeer, t, a, 2u, 0u);
            bool p = squad.LastKind == "snapshot" && squad.LastAccepted;
            ResumeKindsSend(ResumePeer, 2u, ResumePeer, t, a, 2u, 0u);
            bool s = squad.LastKind == "supply kinds" && squad.LastAccepted;
            string cell = ResumeCell(ResumeView(squad, ResumePeer));
            bool ok = h && p && s && cell == "— / " + a + " / 2 / ?";
            if (!ok) { all = false; LtCheck(false, "prior c=" + counts + " k=" + k + " h=" + h + " p=" + p + " s=" + s + " cell=" + cell); }
            if (k <= 2 || k == 16 || k == 19 || k >= counts - 1) LtLog("prior c=" + counts + " k=" + k + " pair=" + t + "/" + a + " cell=" + cell);
        }
        LtCheck(all, "prior c=" + counts + " all host rows + splits (tool 2, remote medical zero shown ?) rendered");
        return squad;
    }

    private static void LtNext(ResumeSquad squad, string guid, int k, string tag)
    {
        uint t = (uint)(k + 2), a = (uint)k;
        _resumeNow = 60f + k;
        SeqEnterOtherExpedition(squad, guid, 2u);
        LtCheck(squad.Exchange.Generation == 3u, tag + " next match local run 3");
        _resumeNow = 70f + k;
        SeqSnapshot(ResumeHost, 2u, ResumeRow(ResumePeer, t, a, 0u, 0u, false));
        LtCheck(squad.LastKind == "snapshot" && squad.LastAccepted, tag + " host row " + t + "/" + a + " accepted (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        ResumeEvidenceSend(ResumeHost, 2u, ResumeEvidence(ResumeOther, 2u, 3u, 1u, 5u, 4u, 0u, 7, SupplyEvidence.FlagHostAggregate));
        LtCheck(squad.LastAccepted, tag + " kind7 activates view");
        _resumeNow = 80f + k;
        ResumeHello(ResumePeer, 2u);
        SeqSnapshot(ResumePeer, 2u, SeqRow(ResumePeer, t, a, 0u, 0u, 40u, 38u, 20u, 3u, 300f));
        LtCheck(squad.LastKind == "snapshot" && squad.LastAccepted, tag + " stale owner row " + t + "/" + a + " accepted as evidence (" + squad.LastKind + "/" + squad.LastAccepted + ")");
        _resumeNow = 90f + k;
        ResumeKindsSend(ResumePeer, 2u, ResumePeer, t, a, 0u, 2u);
        bool acc = squad.LastAccepted; string cell = ResumeCell(ResumeView(squad, ResumePeer));
        LtLog(tag + " opposite legacy split " + t + "/" + a + " kind=" + squad.LastKind + " accepted=" + acc + " cell=" + cell);
        LtCheck(!acc && cell == "— / " + a + " / ? / ?", tag + " opposite 0/2 must be refused, cell=" + cell);
        ResumeClearWire();
    }

    private static void LtDouble()
    {
        var c1 = new LtCtx { HostRun = 1u }; var cache = new SnapshotCache(c1); int filled = 0;
        for (int i = 0; i < 16; i++)
        {
            uint t = (uint)(22 + i), a = (uint)(20 + i);
            if (cache.StoreSupplyKinds(LtOwner, 1u, LtK(LtOwner, t, a, 2u, 0u), false, false, true)) filled++;
            cache.Clear();
        }
        cache.Clear();
        LtCheck(filled == 16, "S2a 16 retired pairs filled slots=" + filled);
        c1.HostRun = 2u;
        bool h = cache.Store(LtOwner, 2u, SeqRow(LtOwner, 60u, 58u, 0u, 0u, 0u, 0u, 0u, 0u, 0f), true, false, LtHost);
        bool e = cache.Store(LtOwner, 1u, SeqRow(LtOwner, 60u, 58u, 0u, 0u, 40u, 38u, 20u, 3u, 300f), false, false, LtOwner);
        bool s = cache.StoreSupplyKinds(LtOwner, 1u, LtK(LtOwner, 60u, 58u, 1u, 1u), false, true, false);
        bool r = cache.TryGetSupplyKinds(LtOwner, out SyncProtocol.SupplyKinds held) && held.Total == 60u && held.Tool == 1u && held.Medical == 1u;
        LtCheck(h && e && s && r, "S2a retired saturation does not reject unrelated legacy split 60/58: h=" + h + " e=" + e + " s=" + s + " r=" + r);
    }

    private static void LtSaturation()
    {
        var c = new LtCtx { HostRun = 1u }; var cache = new SnapshotCache(c); int refused = 0;
        for (int r = 1; r <= 17; r++)
        {
            cache.Clear();
            cache.StoreSupplyKinds(LtOwner, 1u, LtK(LtOwner, 21u, 19u, 2u, 0u), false, false, true);
            cache.Clear();
            c.HostRun = (uint)r;
            bool h = cache.Store(LtOwner, (uint)r, SeqRow(LtOwner, 21u, 19u, 0u, 0u, 0u, 0u, 0u, 0u, 0f), true, false, LtHost);
            bool e = cache.Store(LtOwner, 1u, SeqRow(LtOwner, 21u, 19u, 0u, 0u, 40u, 38u, 20u, 3u, 300f), false, false, LtOwner);
            bool acc = cache.StoreSupplyKinds(LtOwner, 1u, LtK(LtOwner, 21u, 19u, 0u, 2u), false, true, false);
            if (!acc) refused++;
            if (!h || !e || acc) LtCheck(false, "S2b round " + r + " h=" + h + " e=" + e + " oppositeAccepted=" + acc);
        }
        LtCheck(refused == 17, "S2b 17 conflict rounds latched+refused=" + refused);
        cache.Clear(); c.HostRun = 100u;
        bool h1 = cache.Store(LtOwner, 100u, SeqRow(LtOwner, 70u, 68u, 0u, 0u, 0u, 0u, 0u, 0u, 0f), true, false, LtHost);
        bool e1 = cache.Store(LtOwner, 1u, SeqRow(LtOwner, 70u, 68u, 0u, 0u, 40u, 38u, 20u, 3u, 300f), false, false, LtOwner);
        bool a1 = cache.StoreSupplyKinds(LtOwner, 1u, LtK(LtOwner, 70u, 68u, 1u, 1u), false, true, false);
        LtLog("S2b after saturation: unrelated 70/68 h=" + h1 + " e=" + e1 + " accepted=" + a1);
        LtCheck(a1, "S2b saturation must not reject unrelated current-match legacy split 70/68: accepted=" + a1);
        cache.Clear(); c.HostRun = 101u;
        cache.Store(LtOwner, 101u, SeqRow(LtOwner, 72u, 70u, 0u, 0u, 0u, 0u, 0u, 0u, 0f), true, false, LtHost);
        cache.Store(LtOwner, 1u, SeqRow(LtOwner, 72u, 70u, 0u, 0u, 40u, 38u, 20u, 3u, 300f), false, false, LtOwner);
        bool a2 = cache.StoreSupplyKinds(LtOwner, 1u, LtK(LtOwner, 72u, 70u, 1u, 1u), false, true, false);
        LtCheck(a2, "S2b Clear must not carry saturation to unrelated 72/70: accepted=" + a2);
        var cc = new LtCtx { HostRun = 1u }; var fresh = new SnapshotCache(cc);
        bool hc = fresh.Store(LtOwner, 1u, SeqRow(LtOwner, 70u, 68u, 0u, 0u, 0u, 0u, 0u, 0u, 0f), true, false, LtHost);
        bool ec = fresh.Store(LtOwner, 1u, SeqRow(LtOwner, 70u, 68u, 0u, 0u, 40u, 38u, 20u, 3u, 300f), false, false, LtOwner);
        bool sc = fresh.StoreSupplyKinds(LtOwner, 1u, LtK(LtOwner, 70u, 68u, 1u, 1u), false, true, false);
        LtCheck(hc && ec && sc, "S2b control fresh cache accepts 70/68: h=" + hc + " e=" + ec + " s=" + sc);
    }

    private static void RunCacheLifetimeScenarios()
    {
        Console.WriteLine("---- cp-cache-lifetime: SnapshotCache retired-kind / conflict lifetime ----");
        ResumeSquad p2 = LtPrior(2);
        LtNext(p2, "cplife-next-1", 1, "S1 prior=2 target=pair_1(3/1):");
        ResumeSquad p20a = LtPrior(20);
        LtNext(p20a, "cplife-next-2", 16, "S1 prior=20 target=pair_16(18/16):");
        ResumeSquad p20b = LtPrior(20);
        LtNext(p20b, "cplife-next-3", 19, "S1 prior=20 target=pair_19(21/19):");
        LtDouble();
        LtSaturation();
        Console.WriteLine("CPLIFE-SUMMARY: assertions=" + _ltA + " failures=" + _ltF);
    }
}
