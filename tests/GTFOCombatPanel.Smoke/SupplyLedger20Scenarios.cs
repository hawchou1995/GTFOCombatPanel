using System;
using HawChow.GTFOCombatPanel;

// Supply-20: per-player supply evidence ledger scenarios. Partial Program so the real
// tests/GTFOCombatPanel.Smoke/Program.cs supplies `Check(bool, string)` and calls
// `RunSupplyLedger20Scenarios()` from Main. The `SupplyEvidence` struct used here is the
// shipped v8 kind7 DTO from SyncProtocol.cs (34-byte Pack=1 body).
internal static partial class Program
{
    private static SupplyEvidenceLedger.Report Supply20Report(ulong owner, uint revision, byte flags, uint ammo, uint tool, uint medical, byte known)
        => new SupplyEvidenceLedger.Report { Owner = owner, Revision = revision, Flags = flags, Ammo = ammo, Tool = tool, Medical = medical, Known = known };

    private static SupplyEvidenceLedger.Query Supply20Query(ulong owner, ulong local, ulong host, bool isHost, ulong[] members, bool complete)
        => new SupplyEvidenceLedger.Query { Owner = owner, Local = local, Host = host, IsHost = isHost, Complete = complete, Members = members };

    public static void RunSupplyLedger20Scenarios()
    {
        const ulong A = 0xA1UL, B = 0xB2UL, C = 0xC3UL, D = 0xD4UL, H = 0xE5UL;
        ulong[] abc = { A, B, C };
        ulong[] abcd = { A, B, C, D };

        // ---- A -> B plus B's self-use plus a second giver: max vs giver sum, no double count.
        var one = new SupplyEvidenceLedger();
        Check(one.Accept(A, Supply20Report(B, 1, 2, 0, 0, 2, 4)), "giver A reports 2 to B, known");
        Check(one.Accept(C, Supply20Report(B, 1, 2, 0, 0, 1, 4)), "giver C reports 1 to B, known");
        var q = Supply20Query(B, B, H, false, abc, true);
        q.LocalAmmo = 1; q.LocalMedical = 1; q.LocalKnown = 1;      // local measured lower bound: ammo 1, medical 1 (self-use)
        q.LocalGiverMedical = 1; q.LocalGiverCovered = true;        // local machine's own contribution to B: 1 self-use, covered
        var r = one.Project(q);
        Check(r.Medical == 4 && (r.Known & 4) != 0, "A->B: self-use 1 + givers 2 + 1 = 4 exact, witness 1 not added on top");
        Check(r.Ammo == 1 && (r.Known & 1) != 0 && (r.Known & 2) == 0, "ammo exact from local baseline, unconfirmed tool is 0 unknown");

        q.LocalMedical = 9;                                          // higher local witness contradicts the covered giver sum
        r = one.Project(q);
        Check(r.Medical == 9 && (r.Known & 4) == 0, "higher witness conflicts with coverage: high-water 9 stays, not confirmed");
        q.LocalMedical = 1;

        // A self-use witnessed by A's own local baseline is maxed, not summed with A's Flags2 self report.
        var self = new SupplyEvidenceLedger();
        self.Accept(A, Supply20Report(A, 1, 2, 0, 0, 3, 4));
        var sq = Supply20Query(A, A, H, false, new[] { A }, true);
        sq.LocalMedical = 3; sq.LocalKnown = 4; sq.LocalGiverMedical = 3; sq.LocalGiverCovered = true;
        r = self.Project(sq);
        Check(r.Medical == 3 && (r.Known & 4) != 0, "self-use: measured and giver report of the same 3 count once");

        // ---- Partial reports without host evidence keep the figure unknown.
        var two = new SupplyEvidenceLedger();
        two.Accept(A, Supply20Report(B, 1, 2, 0, 0, 2, 0));           // positive, not whole-run confirmed
        q = Supply20Query(B, B, H, false, abc, true);
        q.LocalGiverCovered = false;
        r = two.Project(q);
        Check(r.Medical == 2 && (r.Known & 4) == 0, "partial giver report keeps positive 2, medical stays unknown");
        q.Complete = false;
        r = two.Project(q);
        Check(r.Medical == 2 && (r.Known & 4) == 0, "incomplete run has no giver coverage");
        Check(two.Accept(H, Supply20Report(B, 1, 1, 2, 0, 2, 4)), "host summary arrives after beneficiary self-report was lost");
        q = Supply20Query(B, B, H, false, abc, false);
        q.LocalGiverCovered = false;
        r = two.Project(q);
        Check(r.Medical == 2 && (r.Known & 4) != 0, "host summary confirms medical when self coverage is incomplete");

        // ---- Whole-run zero from every source vs missing one report.
        var zero = new SupplyEvidenceLedger();
        Check(zero.Accept(A, Supply20Report(D, 1, 2, 0, 0, 0, 4)), "giver A zero contribution confirmed");
        Check(zero.Accept(B, Supply20Report(D, 1, 2, 0, 0, 0, 4)), "giver B zero contribution confirmed");
        Check(zero.Accept(C, Supply20Report(D, 1, 2, 0, 0, 0, 4)), "giver C zero contribution confirmed");
        Check(zero.Accept(D, Supply20Report(D, 1, 2, 0, 0, 0, 4)), "beneficiary D's own contribution report is zero confirmed");
        q = Supply20Query(D, A, H, false, abcd, true);
        q.LocalGiverCovered = true;                                  // local machine is A; its own contribution to D is covered zero
        r = zero.Project(q);
        Check(r.Medical == 0 && (r.Known & 4) != 0, "all four sources covered: zero medical is confirmed");
        q.LocalGiverCovered = false;
        r = zero.Project(q);
        Check(r.Medical == 0 && (r.Known & 4) == 0, "local source uncovered: zero medical stays unknown");
        q.LocalGiverCovered = true;

        var partialZero = new SupplyEvidenceLedger();
        partialZero.Accept(A, Supply20Report(D, 1, 2, 0, 0, 0, 4));
        partialZero.Accept(B, Supply20Report(D, 1, 2, 0, 0, 0, 4));
        partialZero.Accept(C, Supply20Report(D, 1, 2, 0, 0, 0, 4));   // D missing
        q = Supply20Query(D, A, H, false, abcd, true);
        q.LocalGiverCovered = true;
        r = partialZero.Project(q);
        Check(r.Medical == 0 && (r.Known & 4) == 0, "missing one member's zero report leaves unknown, never fabricated zero");

        // ---- Host's independent zero proof.
        var hostZero = new SupplyEvidenceLedger();
        q = Supply20Query(B, H, H, true, abc, true);
        q.HostCanConfirmNoMedical = true;
        r = hostZero.Project(q);
        Check(r.Medical == 0 && (r.Known & 4) != 0, "host independent proof confirms zero medical");
        q.IsHost = false;
        r = hostZero.Project(q);
        Check((r.Known & 4) == 0, "a client cannot use the host's zero proof");
        hostZero.Accept(A, Supply20Report(B, 1, 2, 0, 0, 1, 0));
        q = Supply20Query(B, H, H, true, abc, true);
        q.HostCanConfirmNoMedical = true;
        r = hostZero.Project(q);
        Check(r.Medical == 1 && (r.Known & 4) == 0, "host zero proof is void once any evidence reports a positive");

        // ---- Multiple openers overlap and duplicate sources.
        var multi = new SupplyEvidenceLedger();
        Check(multi.Accept(A, Supply20Report(B, 1, 2, 0, 0, 2, 4)), "opener A first cumulative 2");
        Check(multi.Accept(A, Supply20Report(B, 2, 2, 0, 0, 2, 4)), "opener A re-states 2 at revision 2");
        Check(multi.Accept(C, Supply20Report(B, 1, 2, 0, 0, 2, 4)), "opener C cumulative 2");
        Check(multi.Accept(B, Supply20Report(B, 1, 0, 1, 0, 4, 4)), "beneficiary self-report 4 medical, known");
        q = Supply20Query(B, B, H, false, abc, true);
        q.LocalGiverCovered = true;
        r = multi.Project(q);
        Check(r.Medical == 4 && (r.Known & 4) != 0, "overlapping openers 2 + 2 = 4, self-report 4 maxed not summed to 8");
        q.LocalGiverCovered = false;
        r = multi.Project(q);
        Check(r.Medical == 4 && (r.Known & 4) != 0, "beneficiary self-report known bit confirms 4 without coverage");

        // ---- Owner mismatch and malformed reports.
        var bad = new SupplyEvidenceLedger();
        Check(!bad.Accept(A, Supply20Report(B, 1, 0, 1, 0, 0, 1)), "self-report naming another owner is refused");
        Check(bad.Accept(A, Supply20Report(A, 1, 0, 1, 0, 0, 1)), "self-report naming itself is accepted");
        bad.Clear();
        Check(!bad.Accept(B, Supply20Report(B, 1, 2, 1, 0, 0, 4)), "giver channel cannot carry ammo");
        Check(!bad.Accept(B, Supply20Report(B, 1, 2, 0, 1, 0, 4)), "giver channel cannot carry tool");
        Check(!bad.Accept(B, Supply20Report(B, 1, 2, 0, 0, 1, 1)), "giver channel Known must be 0 or 4");
        Check(!bad.Accept(B, Supply20Report(B, 1, 3, 0, 0, 0, 0)), "unknown flags value refused");
        Check(!bad.Accept(B, Supply20Report(B, 1, 0, 0, 0, 0, 8)), "unknown Known bit refused");
        Check(!bad.Accept(B, Supply20Report(0, 1, 0, 0, 0, 0, 0)), "owner zero refused");
        Check(!bad.Accept(0, Supply20Report(B, 1, 0, 0, 0, 0, 0)), "sender zero refused");
        Check(!bad.Accept(B, Supply20Report(B, 0, 0, 1, 0, 0, 0)), "revision 0 refused");
        Check(bad.ChainCount == 0, "refused reports allocate no chain");

        // ---- Duplicate / out-of-order / regression / boundaries.
        var rev = new SupplyEvidenceLedger();
        Check(rev.Accept(B, Supply20Report(B, 2, 0, 1, 0, 1, 1)), "first report at revision 2 accepted");
        Check(!rev.Accept(B, Supply20Report(B, 2, 0, 1, 0, 1, 1)), "duplicate revision refused");
        Check(!rev.Accept(B, Supply20Report(B, 1, 0, 2, 0, 1, 1)), "older revision refused");
        Check(!rev.Accept(B, Supply20Report(B, 3, 0, 0, 0, 1, 1)), "smaller ammo at newer revision refused as regression");
        Check(!rev.Accept(B, Supply20Report(B, 3, 0, 1, 0, 0, 1)), "smaller medical at newer revision refused as regression");
        Check(rev.Accept(B, Supply20Report(B, 3, 0, 1, 0, 2, 1)), "monotone newer revision accepted");
        Check(rev.Accept(B, Supply20Report(B, 4, 0, 1, 0, SupplyEvidenceLedger.MaxCount, 1)), "MaxCount accepted");
        Check(!rev.Accept(B, Supply20Report(B, 5, 0, 1, 0, SupplyEvidenceLedger.MaxCount + 1, 1)), "MaxCount + 1 refused");
        Check(!rev.Accept(B, Supply20Report(B, 6, 0, uint.MaxValue, 1, 2, 1)), "uint.MaxValue refused");
        Check(rev.Accept(B, Supply20Report(B, uint.MaxValue, 0, 1, 0, SupplyEvidenceLedger.MaxCount, 1)), "uint.MaxValue revision accepted as the last one");
        Check(!rev.Accept(B, Supply20Report(B, uint.MaxValue, 0, 1, 0, SupplyEvidenceLedger.MaxCount, 1)), "nothing can follow the last revision");
        q = Supply20Query(B, B, H, false, null, false);
        q.LocalAmmo = 1; q.LocalMedical = 1; q.LocalKnown = 1;
        r = rev.Project(q);
        Check(r.Ammo == 1 && r.Medical == SupplyEvidenceLedger.MaxCount && r.Known == 1, "self-report high-water survives smaller local baseline");
        q.LocalAmmo = 0; q.LocalMedical = 0; q.LocalKnown = 0;
        r = rev.Project(q);
        Check(r.Ammo == 1 && r.Medical == SupplyEvidenceLedger.MaxCount, "late smaller local values never pull the high-water back");
        // Old kind3 zero blocks stay absence at the production split gate, and the legacy channel numbers
        // are never written into the ledger directly.
        var zeroKinds = new SyncProtocol.SupplyKinds { Owner = B };
        var zeroCache = new SnapshotCache();
        Check(!zeroKinds.IsUsable && !zeroCache.StoreSupplyKinds(B, 1U, zeroKinds, false, true, false),
            "legacy zero blocks stay absence on the production cache path");
        Check(!rev.Accept(A, Supply20Report(B, 1, 3, 3, 1, 2, 0)) && !rev.Accept(A, Supply20Report(B, 1, 4, 0, 0, 2, 0)),
            "legacy channel numbers never enter the ledger directly");

        // ---- Withdrawal to Known=0.
        var wd = new SupplyEvidenceLedger();
        Check(wd.Accept(B, Supply20Report(B, 1, 0, 2, 0, 0, 7)), "owner confirms ammo 2 / tool 0 / medical 0");
        q = Supply20Query(B, B, H, false, null, false);
        q.LocalKnown = 7; q.LocalAmmo = 2;
        r = wd.Project(q);
        Check(r.Ammo == 2 && r.Tool == 0 && r.Medical == 0 && r.Known == 7, "owner Known=7 confirms zero for tool and medical");
        Check(wd.Accept(B, Supply20Report(B, 2, 0, 0, 0, 0, 0)), "withdrawal to Known=0 accepted even with smaller counts");
        q.LocalKnown = 0; q.LocalAmmo = 0;
        r = wd.Project(q);
        Check(r.Ammo == 2 && r.Known == 0, "withdrawal clears every confirmation but keeps positive high-water");
        Check(!wd.Accept(B, Supply20Report(B, 2, 0, 2, 0, 0, 0)), "duplicate withdrawal revision refused");
        Check(wd.Accept(B, Supply20Report(B, 3, 0, 2, 0, 0, 1)), "re-confirmation after withdrawal accepted");
        r = wd.Project(q);
        Check(r.Ammo == 2 && (r.Known & 1) != 0 && (r.Known & 4) == 0, "only the re-confirmed category is exact");

        // ---- Host migration: stale summary ignored, forgotten summary never resurrects.
        var mig = new SupplyEvidenceLedger();
        Check(mig.Accept(H, Supply20Report(B, 1, 1, 2, 0, 3, 7)), "old host summary for B accepted");
        q = Supply20Query(B, C, H, false, abc, false);
        r = mig.Project(q);
        Check(r.Ammo == 2 && r.Medical == 3 && r.Known == 7, "client uses the current host's summary");
        q.Host = D;
        r = mig.Project(q);
        Check(r.Ammo == 0 && r.Medical == 0 && r.Known == 0, "summary from a former host is ignored once host changed");
        Check(mig.Forget(H), "forget old host drops its chains");
        q.Host = H;
        r = mig.Project(q);
        Check(r.Ammo == 0 && r.Known == 0, "forgotten old host confirmation never resurrects");
        Check(!mig.Forget(0), "forget zero is a no-op");

        // ---- Forget / Clear / new run.
        var life = new SupplyEvidenceLedger();
        life.Accept(B, Supply20Report(B, 1, 0, 1, 0, 0, 1));
        life.Accept(A, Supply20Report(B, 1, 2, 0, 0, 2, 4));
        Check(life.Forget(B), "forget removes chains sent by and about B");
        Check(life.ChainCount == 0, "no chain outlives the replaced member");
        life.Accept(B, Supply20Report(B, 1, 0, 1, 0, 0, 1));
        life.Clear();
        Check(life.ChainCount == 0, "clear resets every chain");
        Check(life.Accept(B, Supply20Report(B, 1, 0, 3, 0, 0, 1)), "new run restarts revision at 1");
        q = Supply20Query(B, B, H, false, null, false);
        r = life.Project(q);
        Check(r.Ammo == 3 && (r.Known & 1) != 0, "new-run report is projected after clear");
        Check(!life.Accept(B, Supply20Report(B, 1, 0, 3, 0, 0, 1)), "duplicate in the new run still refused");

        // ---- Host never adds back its own summary; host observation is the local baseline.
        var host = new SupplyEvidenceLedger();
        Check(host.Accept(H, Supply20Report(B, 1, 1, 2, 0, 2, 7)), "host summary is stored");
        q = Supply20Query(B, H, H, true, null, false);
        r = host.Project(q);
        Check(r.Ammo == 0 && r.Medical == 0 && r.Known == 0, "host ignores the summary it itself sent");
        q.LocalAmmo = 2; q.LocalMedical = 2; q.LocalKnown = 7;
        r = host.Project(q);
        Check(r.Ammo == 2 && r.Medical == 2 && r.Known == 7, "host projects from its own measurement of the remote row");

        // ---- Legacy kind3/kind4 witnesses are never written into the ledger directly: the production path
        //      pairs an old split through the cache with its exact row, and the merged baseline is a max.
        var legacy = new SupplyEvidenceLedger();
        var legacyCache = new SnapshotCache();
        var legacyRow = new SyncSnapshot { Owner = B, SelfSupplyUses = 3U, SelfAmmoUses = 1U };
        var legacySplit = new SyncProtocol.SupplyKinds { Owner = B, Total = 3, Ammo = 1, Tool = 2, Medical = 0 };
        Check(legacyCache.Store(B, 1U, legacyRow, false, false, A)
              && legacyCache.StoreSupplyKinds(B, 1U, legacySplit, false, true, false)
              && !legacyCache.StoreSupplyKinds(B, 0U, legacySplit, false, true, false),
            "legacy kind3 split is stored through the production cache path and an older run is refused");
        var legacyShown = new CombatPlayer(B);
        CombatMerge.ApplyRemote(legacyShown, legacyRow, 1, 2, 3, 0, C);
        Check(legacyCache.TryApplySupplyKinds(B, legacyShown.Impact, false)
              && legacyShown.Impact.SelfSupplyUses == 3 && legacyShown.Impact.SelfToolUses == 2
              && legacyShown.Impact.SelfMedicalUses == 0 && legacyShown.Impact.SelfSupplyKindsKnown
              && !legacyShown.Impact.SelfMedicalComplete,
            "the old split pairs only with its exact row and never claims whole-run medical coverage");
        Check(legacy.Accept(B, Supply20Report(B, 1, 0, 3, 0, 2, 0)), "self-report accepted beside the cache-paired split");
        q = Supply20Query(B, C, H, false, abc, false);
        q.LocalAmmo = (uint)legacyShown.Impact.SelfSupplyUses;
        q.LocalTool = (uint)legacyShown.Impact.SelfToolUses;
        q.LocalMedical = 2U;
        r = legacy.Project(q);
        Check(r.Ammo == 3 && r.Tool == 2 && r.Medical == 2 && r.Known == 0,
            "cached old split + self-report max per category: 3/2/2, never summed");

        // ---- Roster integrity gates giver coverage.
        var roster = new SupplyEvidenceLedger();
        roster.Accept(A, Supply20Report(B, 1, 2, 0, 0, 2, 4));
        roster.Accept(B, Supply20Report(B, 1, 2, 0, 0, 1, 4));
        q = Supply20Query(B, B, H, false, new[] { A, B }, true);
        q.LocalGiverCovered = true;
        r = roster.Project(q);
        Check(r.Medical == 3 && (r.Known & 4) != 0, "verified roster A+B with local coverage confirms 2 + 1 = 3");
        q.Members = abcd;
        r = roster.Project(q);
        Check(r.Medical == 3 && (r.Known & 4) == 0, "members without reports (mid-run join / roster change) cannot confirm");
        q.Members = new[] { B };
        r = roster.Project(q);
        Check(r.Medical == 3 && (r.Known & 4) == 0, "stray giver outside the verified roster blocks coverage");
        q.Members = new[] { A, B, B };
        r = roster.Project(q);
        Check(r.Medical == 3 && (r.Known & 4) == 0, "duplicate member in roster blocks coverage");
        q.Members = new[] { A, B };
        q.LocalGiverCovered = false;
        r = roster.Project(q);
        Check(r.Medical == 3 && (r.Known & 4) == 0, "uncovered local contribution blocks coverage");
        q.Complete = false;
        r = roster.Project(q);
        Check(r.Medical == 3 && (r.Known & 4) == 0, "incomplete run blocks coverage even with every report");
        q.Complete = true;
        q.LocalGiverCovered = true;
        q.LocalGiverMedical = SupplyEvidenceLedger.MaxCount;
        r = roster.Project(q);
        Check(r.Medical == 2 + SupplyEvidenceLedger.MaxCount && (r.Known & 4) != 0,
            "local giver count above the same-source chain changes the exact sum to 2 + MaxCount");

        // ---- Single-player path: no roster, nothing but the local baseline.
        var solo = new SupplyEvidenceLedger();
        q = Supply20Query(B, B, B, true, null, false);
        q.LocalAmmo = 5; q.LocalTool = 1; q.LocalMedical = 2; q.LocalKnown = 7;
        r = solo.Project(q);
        Check(r.Ammo == 5 && r.Tool == 1 && r.Medical == 2 && r.Known == 7, "solo original path: local baseline passes through unchanged");

        // ---- Empty / zero owner.
        r = solo.Project(default);
        Check(r.Ammo == 0 && r.Tool == 0 && r.Medical == 0 && r.Known == 0, "projection of nobody is empty");

        // ---- v8 kind7 DTO shape maps straight onto the ledger report.
        var dto = new SupplyEvidence { Owner = B, SenderRun = 7, RecipientRun = 9, Revision = 1, Ammo = 0, Tool = 0, Medical = 2, Known = 4, Flags = 2 };
        Check(dto.IsUsable, "kind7 dto usable");
        var fromDto = new SupplyEvidenceLedger();
        Check(fromDto.Accept(A, Supply20Report(dto.Owner, dto.Revision, dto.Flags, dto.Ammo, dto.Tool, dto.Medical, dto.Known)), "kind7 dto maps onto the ledger report");
        q = Supply20Query(B, B, H, false, new[] { A, B }, true);
        q.LocalGiverCovered = true;
        r = fromDto.Project(q);
        Check(r.Medical == 2 && (r.Known & 4) != 0, "dto-driven giver report covers with the local zero source");

        // ---- shipped codec <-> ledger consistency: Known=0 positives, 4096 ceiling, low mask, withdrawal.
        var lowerDto = new SupplyEvidence { Owner = B, SenderRun = 7, RecipientRun = 9, Revision = 2, Ammo = 3, Tool = 1, Medical = 2, Known = 0, Flags = 0 };
        Check(lowerDto.IsUsable, "kind7 dto accepts Flags=0 Known=0 with trusted positive counts");
        Check(SupplyEvidence.MaxCount == SupplyEvidenceLedger.MaxCount && SupplyEvidence.MaxCount == 4096U,
            "kind7 wire and ledger share the 4096 ceiling");
        byte[] lowerWire = SyncProtocol.EncodeSupplyEvidence(lowerDto);
        Check(lowerWire.Length == SyncProtocol.SupplyEvidenceSize && lowerWire.Length == 34,
            "kind7 dto encodes to the fixed 34-byte body with no padding");
        Check(SyncProtocol.DecodeSupplyEvidence(lowerWire, 0, lowerWire.Length, out SupplyEvidence lowerDecoded)
              && lowerDecoded.Owner == lowerDto.Owner && lowerDecoded.Ammo == 3U && lowerDecoded.Tool == 1U
              && lowerDecoded.Medical == 2U && lowerDecoded.Known == 0 && lowerDecoded.Flags == 0,
            "kind7 dto round-trips every field through the real codec");
        var lowerLedger = new SupplyEvidenceLedger();
        Check(lowerLedger.Accept(B, Supply20Report(lowerDecoded.Owner, lowerDecoded.Revision, lowerDecoded.Flags,
                lowerDecoded.Ammo, lowerDecoded.Tool, lowerDecoded.Medical, lowerDecoded.Known)),
            "decoded Flags=0 Known=0 positive lower bound is accepted by the real ledger");
        var giverDto = new SupplyEvidence { Owner = B, SenderRun = 7, RecipientRun = 9, Revision = 1, Ammo = 0, Tool = 0, Medical = 2, Known = 0, Flags = 2 };
        Check(giverDto.IsUsable, "kind7 dto accepts Flags=2 Known=0 with a positive medical lower bound");
        Check(lowerLedger.Accept(A, Supply20Report(giverDto.Owner, giverDto.Revision, giverDto.Flags,
                giverDto.Ammo, giverDto.Tool, giverDto.Medical, giverDto.Known)),
            "Flags=2 Known=0 positive contribution maps onto the ledger report");
        var wdDto = new SupplyEvidence { Owner = B, SenderRun = 7, RecipientRun = 9, Revision = 3, Ammo = 0, Tool = 0, Medical = 0, Known = 0, Flags = 0 };
        byte[] wdBody = SyncProtocol.EncodeSupplyEvidence(wdDto);
        Check(SyncProtocol.DecodeSupplyEvidence(wdBody, 0, wdBody.Length, out SupplyEvidence wdDecoded)
              && wdDecoded.Known == 0 && wdDecoded.Revision == 3 && wdDecoded.IsUsable,
            "kind7 dto Known=0 all-zero withdrawal round-trips through the real codec");
        var maxDto = new SupplyEvidence
        {
            Owner = B, SenderRun = 7, RecipientRun = 9, Revision = 1,
            Ammo = 4096, Tool = 4096, Medical = 4096, Known = 7, Flags = 1
        };
        var overDto = maxDto;
        overDto.Ammo = 4097;
        Check(maxDto.IsUsable && !overDto.IsUsable, "kind7 dto accepts 4096 and refuses 4097");
        Check(lowerLedger.Accept(A, Supply20Report(maxDto.Owner, maxDto.Revision, maxDto.Flags,
                maxDto.Ammo, maxDto.Tool, maxDto.Medical, maxDto.Known))
              && !lowerLedger.Accept(A, Supply20Report(overDto.Owner, 2, overDto.Flags,
                overDto.Ammo, overDto.Tool, overDto.Medical, overDto.Known)),
            "ledger accepts 4096 and refuses 4097 exactly like the wire DTO");
        var maskDto = new SupplyEvidence { Owner = B, SenderRun = 7, RecipientRun = 9, Revision = 1, Ammo = 1, Known = 8, Flags = 0 };
        Check(!maskDto.IsUsable && !lowerLedger.Accept(A, Supply20Report(maskDto.Owner, maskDto.Revision, maskDto.Flags,
                maskDto.Ammo, maskDto.Tool, maskDto.Medical, maskDto.Known)),
            "kind7 dto and ledger both refuse Known bits above the low three");
    }
}
