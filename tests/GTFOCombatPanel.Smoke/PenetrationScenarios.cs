using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using HawChow.GTFOCombatPanel;

// 穿透率（每颗命中弹丸平均命中不同敌数）——采集语义、局内 HUD 的两个辅助，以及局外结算的总计与主/副各自。
// 全部断言都走真实生产类型（ShotSample / PlayerCombatStats / CombatStatsFormatter / CombatStrings），
// 不引入任何测试桩。
internal static partial class Program
{
    private static IntPtr Key(int v) => new IntPtr(v);

    private static void PenetrationScenarios()
    {
        // 1. 同弹同怪（同敌不同肢体）：只算 1
        {
            var s = new ShotSample();
            s.BeginPellet();
            s.Contact(false, Key(10));
            s.Contact(false, Key(10));
            Check(s.PenetrationEnemyCount == 1 && s.HitPellets == 1, "penetration/same-pellet-same-enemy");
            Check(s.Hits == 1, "penetration/same-pellet-same-enemy-hits");
        }

        // 2. 同弹多怪（穿透）
        {
            var s = new ShotSample();
            s.BeginPellet();
            s.Contact(false, Key(10));
            s.Contact(true, Key(11));
            Check(s.PenetrationEnemyCount == 2 && s.HitPellets == 1, "penetration/one-pellet-two-enemies");
            Check(s.WeakspotHits == 1, "penetration/weakspot-still-counted");
        }

        // 3. 跨弹同怪：分别计
        {
            var s = new ShotSample();
            s.BeginPellet(); s.Contact(false, Key(10));
            s.BeginPellet(); s.Contact(false, Key(10));
            Check(s.PenetrationEnemyCount == 2 && s.HitPellets == 2, "penetration/cross-pellet-same-enemy");
        }

        // 4. 空弹不进分母
        {
            var s = new ShotSample();
            s.BeginPellet();
            s.BeginPellet(); s.Contact(false, Key(10));
            Check(s.Fired == 2 && s.HitPellets == 1, "penetration/empty-pellet-not-in-denominator");
        }

        // 5. 不可归属
        {
            var s = new ShotSample();
            s.BeginPellet();
            s.Contact(false, IntPtr.Zero);
            Check(s.UnknownTargetPellets == 1 && s.PenetrationEnemyCount == 0, "penetration/unknown-target-flagged");
            Check(s.Hits == 1, "penetration/unknown-target-still-a-hit");
        }

        // 6. unknown 与 known 交错：缺测保留
        {
            var s = new ShotSample();
            s.BeginPellet();
            s.Contact(false, IntPtr.Zero);
            s.Contact(false, Key(10));
            Check(s.UnknownTargetPellets == 1, "penetration/interleaved-keeps-unknown");
            Check(s.PenetrationEnemyCount == 1, "penetration/interleaved-counts-known");
        }

        // 7. 未开弹丸的接触被丢弃（原语义）
        {
            var s = new ShotSample();
            s.Contact(false, Key(10));
            Check(s.Hits == 0 && s.Fired == 0, "penetration/contact-without-pellet-dropped");
        }

        // 8. 第 9、第 10 个不同目标不再被丢弃
        {
            var s = new ShotSample();
            s.BeginPellet();
            for (int i = 1; i <= 10; i++) s.Contact(false, Key(i));
            Check(s.PenetrationEnemyCount == 10 && s.UnknownTargetPellets == 0, "penetration/ninth-and-tenth-target");
        }

        // 9. 同弹重复 + 下一弹重置
        {
            var s = new ShotSample();
            s.BeginPellet();
            s.Contact(false, Key(1)); s.Contact(false, Key(1));
            s.Contact(false, Key(2)); s.Contact(false, Key(2));
            s.BeginPellet();
            s.Contact(false, Key(1));
            Check(s.PenetrationEnemyCount == 3 && s.HitPellets == 2, "penetration/dedupe-and-next-pellet-reset");
            Check(s.UnknownTargetPellets == 0, "penetration/next-pellet-unknown-cleared");
        }

        // 10. 混合有效/未知：不得显示完整值
        {
            var s = new ShotSample();
            s.BeginPellet();
            s.Contact(false, Key(1));
            s.Contact(false, IntPtr.Zero);
            Check(s.UnknownTargetPellets == 1 && s.HitPellets == 1, "penetration/mixed-valid-unknown-flagged");

            var p = new PlayerCombatStats();
            bool usable = s.UnknownTargetPellets == 0 && s.HitPellets > 0 && s.PenetrationEnemyCount >= s.HitPellets;
            if (usable) p.AddPenetration(s.PenetrationEnemyCount, s.HitPellets);
            Check(CombatStatsFormatter.PenetrationText(p) == "—", "penetration/mixed-valid-unknown-shows-dash");
        }

        // 11. 累计值 / 文本 / 约束
        {
            var p = new PlayerCombatStats();
            Check(CombatStatsFormatter.PenetrationText(p) == "—", "penetration/text-empty");
            p.AddPenetration(3, 2);
            p.AddPenetration(2, 1);
            Check(CombatStatsFormatter.PenetrationText(p) == "1.67×", "penetration/text-format");
            Check(p.PenetrationHits == 5 && p.PenetrationPellets == 3, "penetration/accumulated");

            bool threw = false;
            try { p.AddPenetration(1, 2); } catch (ArgumentOutOfRangeException) { threw = true; }
            Check(threw, "penetration/hits-must-cover-pellets");

            var copy = new PlayerCombatStats();
            copy.CopyFrom(p);
            Check(copy.PenetrationHits == 5 && copy.PenetrationPellets == 3 && copy.PenetrationObserved,
                "penetration/copyfrom-carries-values");
        }

        // 12. 旧命中率完全不受影响
        {
            var s = new ShotSample();
            s.BeginPellet(); s.Contact(false, Key(10)); s.Contact(false, Key(11)); s.Contact(false, Key(12));
            s.BeginPellet(); s.Contact(true, Key(10));
            Check(s.Hits == 2 && s.WeakspotHits == 1 && s.Fired == 2, "penetration/legacy-accuracy-unchanged");
            Check(s.PenetrationEnemyCount == 4 && s.HitPellets == 2, "penetration/ratio");
        }

        // 13. HUD 专用：表头 4 栏、其它列不变
        {
            var head = CombatStrings.HudHeaderFields(PanelColumn.Projectiles);
            Check(head.Length == 4, "penetration/hud-header-four-fields");
            Check(head[3] == "穿透率" || head[3] == "Pierce", "penetration/hud-header-label");
            var other = CombatStrings.HudHeaderFields(PanelColumn.Accuracy);
            Check(other.Length == 1, "penetration/hud-header-other-unchanged");
        }

        // 14. HUD 专用：弹丸列 4 项且第 4 项是穿透率；未知时仍 4 项且末项为 —
        {
            var p = new PlayerCombatStats();
            p.AddAccuracy(10, 5, 2);
            p.AddPenetration(6, 4);
            var fields = CombatStatsFormatter.HudFields(p, PanelColumn.Projectiles);
            Check(fields.Length == 4, "penetration/hud-fields-four");
            Check(fields[3] == "1.50×", "penetration/hud-fields-format");

            var unknown = new PlayerCombatStats();
            var blank = CombatStatsFormatter.HudFields(unknown, PanelColumn.Projectiles);
            Check(blank.Length == 2 && blank[1] == "—", "penetration/hud-fields-unknown-dash");

            var acc = CombatStatsFormatter.HudFields(p, PanelColumn.Accuracy);
            Check(acc.Length == 1, "penetration/hud-fields-other-unchanged");
        }

        // 15. 原三元组不变（HUD 之外的调用方仍拿 3 项/1 项）
        {
            var p = new PlayerCombatStats();
            p.AddAccuracy(10, 5, 2);
            p.AddPenetration(6, 4);
            Check(CombatStatsFormatter.ProjectileFields(p).Length == 3, "penetration/legacy-projectile-fields-unchanged");
            Check(CombatStrings.HeaderFields(PanelColumn.Projectiles).Length == 3, "penetration/legacy-header-unchanged");
        }
        PenetrationSettlementScenarios();
        PenetrationArchiveScenarios();
    }

    // ---- 局外结算（每人总计 / 主副各自 / 合并 / 归档） --------------------------------
    private static void PenetrationSettlementScenarios()
    {
        // 16. 总计按原始分子分母汇总：3/1 与 2/2 → 5/3 = 1.67×，绝不是 (3.00 + 1.00) / 2 = 2.00×
        var squad = new CombatPlayer(501) { Name = "gunner", DisplaySlot = 1 };
        var rifle = squad.Weapon(1, 1001, "rifle");
        var shotgun = squad.Weapon(2, 1002, "shotgun");
        squad.RecordAccuracy(rifle, 4, 3, 1);
        squad.RecordAccuracy(shotgun, 2, 2, 0);
        rifle.Counters.AddPenetration(3, 1);
        shotgun.Counters.AddPenetration(2, 2);
        squad.Total.AddPenetration(3, 1);
        squad.Total.AddPenetration(2, 2);
        Check(CombatStatsFormatter.PenetrationText(squad.Total) == "1.67×",
            "settlement/total-is-raw-numerator-over-denominator: " + CombatStatsFormatter.PenetrationText(squad.Total));

        // 17. 主/副各自：两把枪的数字互不相加、互不覆盖
        Check(CombatStatsFormatter.PenetrationText(rifle.Counters) == "3.00×"
            && CombatStatsFormatter.PenetrationText(shotgun.Counters) == "1.00×",
            "settlement/per-slot-keeps-its-own-sample");

        // 18. 同槽换装：旧枪保留它自己那段，新枪从"未观测"起算，两支永远不会拼在一起
        var swapped = new CombatPlayer(502);
        var oldGun = swapped.Weapon(1, 2001, "old");
        oldGun.Counters.AddPenetration(4, 2);
        var newGun = swapped.Weapon(1, 2002, "new");
        // 新枪打过一发却没有可归属的弹丸目标：它是一行"已使用但穿透未观测"的枪，正好用来证明两支样本不会被拼到一起。
        swapped.RecordAccuracy(newGun, 2, 1, 0);
        Check(!ReferenceEquals(oldGun, newGun)
            && CombatStatsFormatter.PenetrationText(oldGun.Counters) == "2.00×"
            && CombatStatsFormatter.PenetrationText(newGun.Counters) == "—",
            "settlement/hot-swap-keeps-each-weapon-own-sample");
        var slotInput = ImpactInput.From("swapper", null, null, false);
        slotInput.AttachSlotWeapons(swapped.Weapons, oldGun, null, 1, 2);
        string slotState = slotInput.SlotWeapons.Count
            + ":" + (slotInput.SlotWeapons.Count > 0 ? slotInput.SlotWeapons[0].PenetrationHits + "/" + slotInput.SlotWeapons[0].PenetrationPellets + "/" + slotInput.SlotWeapons[0].PenetrationObserved : "-")
            + ":" + (slotInput.SlotWeapons.Count > 1 ? slotInput.SlotWeapons[1].PenetrationHits + "/" + slotInput.SlotWeapons[1].PenetrationObserved : "-");
        Check(slotInput.SlotWeapons.Count == 2
            && slotInput.SlotWeapons[0].PenetrationObserved
            && slotInput.SlotWeapons[0].PenetrationHits == 4
            && !slotInput.SlotWeapons[1].PenetrationObserved
            && slotInput.SlotWeapons[1].PenetrationHits == null,
            "settlement/archive-rows-carry-each-weapon-own-sample: " + slotState);

        // 19. 结算克隆与延迟刷新：样本整块搬运，数到的弹丸更多的赢，晚到的更小样本不能缩，未观测的不能抹
        var cache = new SettlementRows();
        var first = new CombatPlayer(503);
        first.Total.AddPenetration(9, 2);
        cache.Update(new[] { first }, 7);
        var later = new CombatPlayer(503);
        later.Total.AddPenetration(6, 6);
        var merged = cache.Update(new[] { later }, 7).Single();
        Check(merged.Total.PenetrationHits == 6 && merged.Total.PenetrationPellets == 6,
            "settlement/the-sample-that-counted-more-pellets-wins-as-one-block: "
                + merged.Total.PenetrationHits + "/" + merged.Total.PenetrationPellets);
        var stale = new CombatPlayer(503);
        stale.Total.AddPenetration(8, 1);
        var kept = cache.Update(new[] { stale }, 7).Single();
        Check(kept.Total.PenetrationHits == 6 && kept.Total.PenetrationPellets == 6,
            "settlement/a-late-smaller-sample-cannot-shrink-the-settled-pair");
        var blind = cache.Update(new[] { new CombatPlayer(503) }, 7).Single();
        Check(blind.Total.PenetrationObserved && blind.Total.PenetrationPellets == 6,
            "settlement/an-unobserved-late-row-cannot-erase-the-settled-pair");
        var fresh = cache.Update(new[] { new CombatPlayer(503) }, 8).Single();
        Check(!fresh.Total.PenetrationObserved, "settlement/a-new-expedition-starts-with-no-pierce-sample");

        // 20. 结算页：总命中率那一格并排多一个 ×，原命中率一个字都没动；弹丸格后面多一栏
        var input = ImpactInput.From(squad.Name, squad.Total, squad.Impact, false, rifle.Counters, shotgun.Counters);
        var report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1, 1);
        var entry = report.Entries[0];
        string[] accuracy = ImpactBoard.MetricFields(entry, ImpactMetric.Accuracy, KillTier.Minor, false, true);
        Check(accuracy.Length == 2 && accuracy[1] == "1.67×",
            "settlement/board-prints-total-pierce-beside-hit-rate: " + string.Join("/", accuracy));
        Check(accuracy[0] == CombatStatsFormatter.AccuracyText(squad.Total),
            "settlement/original-hit-rate-cell-is-unchanged: " + accuracy[0]);
        string[] pellets = ImpactBoard.ImpactProjectileFields(rifle.Counters);
        Check(pellets.Length == 4 && pellets[3] == "3.00×",
            "settlement/board-prints-slot-pierce-after-pellets: " + string.Join("/", pellets));
        Check(CombatStatsFormatter.ProjectileFields(rifle.Counters).Length == 3,
            "settlement/the-released-pellet-triple-is-untouched");
        var melee = new PlayerCombatStats(); melee.AddAccuracy(0, 0, 0);
        Check(ImpactBoard.ImpactProjectileFields(melee)[3] == "—"
            && ImpactBoard.ImpactProjectileFields(null)[0] == "—",
            "settlement/a-non-projectile-slot-shows-a-dash-not-a-zero");

        // 20b. 评分不变：同一名玩家清掉穿透样本后，评分与评价逐字相同——穿透不进评分。
        var noPierce = new CombatPlayer(501) { Name = "gunner", DisplaySlot = 1 };
        var plainRifle = noPierce.Weapon(1, 1001, "rifle");
        var plainShotgun = noPierce.Weapon(2, 1002, "shotgun");
        noPierce.RecordAccuracy(plainRifle, 4, 3, 1);
        noPierce.RecordAccuracy(plainShotgun, 2, 2, 0);
        var scoredWith = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1, 1).Entries[0];
        var scoredWithout = ImpactScoring.Evaluate(new[]
        {
            ImpactInput.From(noPierce.Name, noPierce.Total, noPierce.Impact, false, plainRifle.Counters, plainShotgun.Counters)
        }, ImpactScoring.DefaultWeights, 1, 1).Entries[0];
        Check(scoredWith.Score == scoredWithout.Score && scoredWith.Rating == scoredWithout.Rating,
            "settlement/pierce-never-moves-the-score: " + scoredWith.Score + " vs " + scoredWithout.Score);

        // 21. 失败页与成功页同样显示，行数与列数一行不差；真实结算页的行名在中英两种语言、成功与失败两种
        //     页面上都写出穿透率/Pierce。每种语言都先切语言再建板，各自一块板——中英不能共用同一块板再换语言，
        //     那样板上的行名在换语言之前就已定型。归档也在同一语言下写：旧键仍是 1.19.79 的旧行名，旧值仍是旧写法。
        string previousLanguage = CombatStrings.Language;
        try
        {
            foreach (string language in new[] { "zh", "en" })
            {
                CombatStrings.Language = language;
                string pierce = language == "zh" ? "穿透率" : "Pierce";
                foreach (bool succeeded in new[] { true, false })
                {
                    string where = language + "/" + (succeeded ? "success" : "failure");
                    ImpactBoardLayout built = ImpactBoard.Build(report, true, succeeded);
                    Check(built.Rows == ImpactBoard.RowCount(true) && built.ColumnCount == 2,
                        "settlement/the-board-holds-the-same-shape-on-both-outcomes: " + where);
                    int accuracyRow = -1;
                    for (int row = 0; row < built.Rows; row++)
                        if (built.Metrics != null && built.Metrics[row] == ImpactMetric.Accuracy) accuracyRow = row;
                    Check(accuracyRow > 0, "settlement/the-hit-rate-row-carries-its-metric: " + where);
                    Check(built.Joined(accuracyRow, 0).Contains(pierce) && built.Cell(accuracyRow, 1).Length == 2
                        && built.Cell(accuracyRow, 1)[1] == "1.67×",
                        "settlement/hit-rate-label-names-pierce-and-the-cell-shows-it (" + where + "): "
                            + built.Joined(accuracyRow, 0) + " = " + built.Joined(accuracyRow, 1));
                    Check(built.Joined((int)ImpactRowKind.PrimaryPellets, 0).Contains(pierce)
                        && built.Cell((int)ImpactRowKind.PrimaryPellets, 1).Length == 4
                        && built.Cell((int)ImpactRowKind.PrimaryPellets, 1)[3] == "3.00×",
                        "settlement/primary-pellets-label-names-pierce-and-the-cell-shows-it (" + where + "): "
                            + built.Joined((int)ImpactRowKind.PrimaryPellets, 0));
                    Check(built.Joined((int)ImpactRowKind.SecondaryPellets, 0).Contains(pierce)
                        && built.Cell((int)ImpactRowKind.SecondaryPellets, 1).Length == 4
                        && built.Cell((int)ImpactRowKind.SecondaryPellets, 1)[3] == "1.00×",
                        "settlement/secondary-pellets-label-names-pierce-and-the-cell-shows-it (" + where + "): "
                            + built.Joined((int)ImpactRowKind.SecondaryPellets, 0));
                    string archived = ResultsLog.Build(succeeded, new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc),
                        "1.19.80", built, report);
                    Check(TryParseJson(archived, out JsonElement archivedRoot)
                        && archivedRoot.GetProperty("players")[0].TryGetProperty(CombatStrings.ReleasedAccuracyLabel, out JsonElement legacyHitRate)
                        && legacyHitRate.GetString() == accuracy[0]
                        && archivedRoot.GetProperty("players")[0].TryGetProperty(CombatStrings.ReleasedPelletsLabel(true), out JsonElement legacyPrimary)
                        && legacyPrimary.GetString() == "4 / 3 / 1"
                        && archivedRoot.GetProperty("players")[0].TryGetProperty(CombatStrings.ReleasedPelletsLabel(false), out JsonElement legacySecondary)
                        && legacySecondary.GetString() == "2 / 2 / 0",
                        "settlement/archive-keeps-the-released-hit-rate-and-pellet-rows (" + where + ")");
                }
            }
        }
        finally { CombatStrings.Language = previousLanguage; }

        // 23. 裸分数版本的格式规则：未观测 / 分母 0 一律 —，不猜
        Check(CombatStatsFormatter.PenetrationText(5, 3, true) == "1.67×"
            && CombatStatsFormatter.PenetrationText(0, 0, true) == "—"
            && CombatStatsFormatter.PenetrationText(5, 3, false) == "—",
            "settlement/the-format-rule-refuses-an-unknown-sample");

    }

    // 结算归档的真实 JSON：旧键与旧值仍是 1.19.79 的写法，新增的穿透三件是数字或 null（未观测绝不写 0）。
    // 每种语言都先切语言、再建板、再写文件，各自一块板——中英不能共用同一块板再换语言，那样板上的行名早已定型。
    private static void PenetrationArchiveScenarios()
    {
        var player = new CombatPlayer(601) { Name = "gunner", DisplaySlot = 1 };
        var primary = player.Weapon(1, 3001, "rifle");
        var secondary = player.Weapon(2, 3002, "shotgun");
        player.RecordAccuracy(primary, 4, 3, 1);
        player.RecordAccuracy(secondary, 2, 2, 0);
        primary.Counters.AddPenetration(3, 1);
        secondary.Counters.AddPenetration(3, 3);
        player.Total.AddPenetration(3, 1);
        player.Total.AddPenetration(3, 3);
        Check(CombatStatsFormatter.PenetrationText(player.Total) == "1.50×",
            "archive/total-is-weighted-by-numerator-and-denominator: " + CombatStatsFormatter.PenetrationText(player.Total));

        var input = ImpactInput.From(player.Name, player.Total, player.Impact, false, primary.Counters, secondary.Counters);
        var report = ImpactScoring.Evaluate(new[] { input }, ImpactScoring.DefaultWeights, 1, 1);
        var written = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

        string previous = CombatStrings.Language;
        try
        {
            foreach (string language in new[] { "zh", "en" })
            {
                CombatStrings.Language = language;
                ImpactBoardLayout board = ImpactBoard.Build(report, true, true);
                string file = ResultsLog.Build(true, written, "1.19.80", board, report);
                bool parsed = TryParseJson(file, out JsonElement root);
                Check(parsed, "archive/both-languages-write-real-json: " + language);
                if (!parsed) continue;
                JsonElement row = root.GetProperty("players")[0];
                string where = language;

                // 1.19.79 的真实旧键与旧值：键仍是旧行名，命中率只写原百分比，主/副弹丸只写原三元组。
                string hitRateKey = language == "zh" ? "命中率" : "Hit rate";
                string primaryKey = language == "zh" ? "主武器 · 弹丸" : "Primary · pellets";
                string secondaryKey = language == "zh" ? "副武器 · 弹丸" : "Secondary · pellets";
                bool hasHitRate = row.TryGetProperty(hitRateKey, out JsonElement hitRate);
                bool hasPrimary = row.TryGetProperty(primaryKey, out JsonElement primaryCell);
                bool hasSecondary = row.TryGetProperty(secondaryKey, out JsonElement secondaryCell);
                Check(hasHitRate && hitRate.GetString() == "83.3%" && hitRate.GetString().IndexOf("×", StringComparison.Ordinal) < 0,
                    "archive/the-released-hit-rate-key-keeps-its-percentage-only-value (" + where + "): " + (hasHitRate ? hitRate.GetString() : "missing"));
                Check(hasPrimary && primaryCell.GetString() == "4 / 3 / 1",
                    "archive/the-released-primary-pellet-key-keeps-its-triple (" + where + "): " + (hasPrimary ? primaryCell.GetString() : "missing"));
                Check(hasSecondary && secondaryCell.GetString() == "2 / 2 / 0",
                    "archive/the-released-secondary-pellet-key-keeps-its-triple (" + where + "): " + (hasSecondary ? secondaryCell.GetString() : "missing"));
                // 板面这一格的新写法（多一栏穿透率）与屏幕上的新行名都不进旧键：归档与 1.19.79 同一个键同一个值。
                int accuracyRow = -1;
                for (int index = 0; index < board.Rows; index++)
                    if (board.Metrics != null && board.Metrics[index] == ImpactMetric.Accuracy) accuracyRow = index;
                string boardHitRateLabel = accuracyRow >= 0 ? board.Joined(accuracyRow, 0) : string.Empty;
                string boardHitRateValue = accuracyRow >= 0 ? board.Joined(accuracyRow, 1) : string.Empty;
                string boardPrimaryLabel = board.Joined((int)ImpactRowKind.PrimaryPellets, 0);
                string boardPrimaryValue = board.Joined((int)ImpactRowKind.PrimaryPellets, 1);
                Check(boardHitRateLabel.Contains(language == "zh" ? "穿透率" : "Pierce") && boardHitRateValue.Contains("×")
                    && boardHitRateValue != hitRate.GetString()
                    && boardPrimaryLabel != primaryKey && boardPrimaryValue != primaryCell.GetString()
                    && !row.TryGetProperty(boardHitRateLabel, out _) && !row.TryGetProperty(boardPrimaryLabel, out _),
                    "archive/the-screen-pierce-labels-and-cells-never-become-archive-keys (" + where + "): "
                        + boardHitRateLabel + " = " + boardHitRateValue + " | " + boardPrimaryLabel + " = " + boardPrimaryValue);

                // 原有键一个不少，类型照旧。
                Check(row.GetProperty("place").GetInt32() == 1
                    && row.GetProperty("score").ValueKind == JsonValueKind.Number
                    && row.TryGetProperty("counters", out JsonElement counters)
                    && counters.GetProperty("selfSupplyUses").ValueKind == JsonValueKind.Number
                    && row.GetProperty("nameCell").GetString().Length > 0,
                    "archive/every-key-it-had-is-still-there (" + where + ")");

                // 新增的穿透键：数字或 null，未观测绝不写 0。
                JsonElement total = row.GetProperty("penetration").GetProperty("total");
                Check(total.GetProperty("hits").GetInt64() == 6 && total.GetProperty("pellets").GetInt64() == 4
                    && total.GetProperty("observed").GetBoolean(),
                    "archive/the-total-pair-is-written-as-numbers (" + where + ")");
                JsonElement primarySample = row.GetProperty("penetration").GetProperty("primary");
                Check(primarySample.GetProperty("hits").GetInt64() == 3 && primarySample.GetProperty("pellets").GetInt64() == 1,
                    "archive/the-primary-pair-is-its-own-sample (" + where + ")");
                JsonElement secondarySample = row.GetProperty("penetration").GetProperty("secondary");
                Check(secondarySample.GetProperty("hits").GetInt64() == 3 && secondarySample.GetProperty("pellets").GetInt64() == 3,
                    "archive/the-secondary-pair-is-its-own-sample (" + where + ")");

                // 未观测的玩家：旧键仍是单个 —，新键是 null + false，绝不写假的 0。
                var bare = ImpactScoring.Evaluate(new[] { new ImpactInput { Name = "unknown" } }, ImpactScoring.DefaultWeights, 1, 1);
                string bareFile = ResultsLog.Build(true, written, "1.19.80", ImpactBoard.Build(bare, true, true), bare);
                bool bareParsed = TryParseJson(bareFile, out JsonElement bareRoot);
                Check(bareParsed, "archive/an-unmeasured-player-still-writes-real-json (" + where + ")");
                if (bareParsed)
                {
                    JsonElement bareRow = bareRoot.GetProperty("players")[0];
                    Check(bareRow.GetProperty(hitRateKey).GetString() == "—"
                        && bareRow.GetProperty(primaryKey).GetString() == "—"
                        && bareRow.GetProperty(secondaryKey).GetString() == "—",
                        "archive/an-unmeasured-row-keeps-the-dash-in-the-released-keys (" + where + ")");
                    JsonElement bareTotal = bareRow.GetProperty("penetration").GetProperty("total");
                    Check(bareTotal.GetProperty("hits").ValueKind == JsonValueKind.Null
                        && bareTotal.GetProperty("pellets").ValueKind == JsonValueKind.Null
                        && !bareTotal.GetProperty("observed").GetBoolean(),
                        "archive/an-unobserved-sample-is-null-not-zero (" + where + ")");
                }

                // 同槽换装的两把枪：原有的三个弹丸键原样是数字，新三件紧挨着它们；没量到目标的枪写 null。
                var swapped = new CombatPlayer(602);
                var oldGun = swapped.Weapon(1, 3101, "old");
                oldGun.Counters.AddPenetration(4, 2);
                var newGun = swapped.Weapon(1, 3102, "new");
                swapped.RecordAccuracy(newGun, 2, 1, 0);
                var slotInput = ImpactInput.From("swapper", null, null, false);
                slotInput.AttachSlotWeapons(swapped.Weapons, oldGun, null, 1, 2);
                var slotReport = ImpactScoring.Evaluate(new[] { slotInput }, ImpactScoring.DefaultWeights, 1, 1);
                string slotFile = ResultsLog.Build(true, written, "1.19.80", ImpactBoard.Build(slotReport, true, true), slotReport);
                bool slotParsed = TryParseJson(slotFile, out JsonElement slotRoot);
                Check(slotParsed, "archive/the-slot-rows-still-write-real-json (" + where + ")");
                if (!slotParsed) continue;
                JsonElement weapons = slotRoot.GetProperty("players")[0].GetProperty("weapons");
                JsonElement oldRow = default, newRow = default;
                foreach (JsonElement weaponRow in weapons.EnumerateArray())
                {
                    if (weaponRow.GetProperty("name").GetString() == "old") oldRow = weaponRow;
                    else newRow = weaponRow;
                }
                Check(oldRow.GetProperty("penetrationHits").GetInt64() == 4
                    && oldRow.GetProperty("penetrationPellets").GetInt64() == 2
                    && oldRow.GetProperty("penetrationObserved").GetBoolean()
                    && oldRow.TryGetProperty("shots", out _) && oldRow.TryGetProperty("hits", out _)
                    && oldRow.TryGetProperty("weakspots", out _),
                    "archive/the-new-keys-ride-beside-the-released-pellet-keys (" + where + ")");
                Check(newRow.GetProperty("shots").GetInt64() == 2 && newRow.GetProperty("hits").GetInt64() == 1
                    && newRow.GetProperty("weakspots").GetInt64() == 0,
                    "archive/the-released-pellet-triple-is-still-a-number-triple (" + where + ")");
                Check(newRow.GetProperty("penetrationHits").ValueKind == JsonValueKind.Null
                    && newRow.GetProperty("penetrationPellets").ValueKind == JsonValueKind.Null
                    && !newRow.GetProperty("penetrationObserved").GetBoolean(),
                    "archive/a-slot-weapon-that-never-measured-a-target-writes-null (" + where + ")");
            }
        }
        finally { CombatStrings.Language = previous; }
    }

    private static bool TryParseJson(string text, out JsonElement root)
    {
        root = default;
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            root = document.RootElement.Clone();
            return true;
        }
        catch (JsonException) { return false; }
    }
}
