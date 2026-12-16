# Changelog 归档（不随发布包分发）

本文件是从包内 `Thunderstore/CHANGELOG.md` 移出的历史版本条目，原样保留，未改写。原因：Thunderstore 对包内 CHANGELOG.md 有 100,000 字节上限，包内文件只保留面向玩家的近期条目。本文档不随发布包分发。

> **归档范围说明（1.19.81）**：本文件收录 1.19.81–1.19.36 的技术条目，以及 1.17.12 及以前的条目。1.19.35–1.19.29 原本没有独立逐版条目；1.19.13–1.19.28 的已有条目保留在旧版 1.19.37 构建包中，其中 1.19.13–1.19.19 也可从 Git 历史的 `Thunderstore/CHANGELOG.md` 查到。

以下条目与包内文件中原有的顺序一致（从新到旧），覆盖版本 1.19.81 … 1.0.0，共 87 条。其中 1.19.81–1.19.36 的技术条目于 1.19.81 从包内文件移入，1.17.12 及以前的条目逐字取自更早移出前的包内文件。

## 1.19.81

- **本版一件事是修复 EWC 可选实体弹丸的穿透率漏采。** 1.19.80 的 `EwcProjectileBridge` / `ProjectileAccuracyLedger` 已跟踪 EWC 实体弹丸的命中，但只写回命中率与弱点，没有把逐敌写回玩家总计与装备行，导致 Survival 涡轮电浆枪（archetype 271，EWC 4.15.9）等实体弹丸武器的穿透率长期缺测（`—`）。
- **最小修法** 复用既有单次飞行生命周期（指针 + PlayerIndex/SyncID/ShotIndex 令牌）与开火时冻结的玩家/武器，不读取命中时的当前槽位。命中时把与原生同根的敌人实体主键 `enemy.Pointer`（`Dam_EnemyDamageBase`，不同肢体同一只，独立 IL 核对 EWC `Hitbox` 的 426、687、705、739 传的是 `Dam_EnemyDamageLimb`，真实链路为 limb → `m_base` → `Pointer` → 5 参 `Hit`）交给 `ShotSample` 去重。每枚弹丸首个有效不同敌人先出现时向玩家总计与那把枪各写 `1/1`（局内命中即显），后续不同敌人只加分子 `+1/0`（在 `1/1` 已存在之后，绝不由 `(1,0)` 独立产生 observed 且零分母）。
- **顺序与未知项保留** 同一枚弹丸已入账 `1/1` 后再出现未知键时，已入账的 `1/1` 保留、不回撤，但该弹丸之后的新不同敌人不再计入。未知键先出现时该弹丸没有已证样本，之后即使出现可读敌人也不入账，穿透按此前已证样本为准（没有则保留 `—`）。命中率与弱点仍按每颗弹丸去重照常计。墙/景物/友军/未认证目标与 DOT/爆炸伤害不计。普通非弹体路径不重复入账由源码文本断言检查，没有执行真实生产 `CombatTracker`。原有弱点/命中率去重、bot 主机所有权、跨局清理与 kind 6 同步不变。
- **验证** 新增真实桥路径回归（红→绿），覆盖换装后迟到、同弹同敌不同肢体、同弹多敌、重复回调、指针/ID 复用、迟到销毁、跨局重置、未知键、排除目标、bot 主机所有权、EWC 首个样本同步约束、无 EWC 绑定为空。`scripts\Verify.ps1` 在本机 Survival 档全绿，EWC API 契约门对 4.15.9 DLL 通过。可选桥不带 `ExtraWeaponCustomization` 程序集引用，真正未装 EWC 的档另行验证。**未实机、未装机、未部署、未发布**，bot 原生路径不在本版范围。本地三局实局来自已装 1.19.80，只证明缺测现状，不是本版实机验证。

## 1.19.80

- **本版两件事：局次栅栏（上一局的数据不再被念成这一局的），以及穿透率（局内 HUD 一栏 + 局外结算总计与主/副各自）。**
- **局次栅栏：上一局的行、拆分与 Hello 会被念成这一局的。** 局次栅栏过去只有「每台对端一份关联」（`HandshakePolicy._peers`），而 `Reset()` 在换大厅（`SquadExchange.ResetPeers`）、换局（`ResetForExpedition`）、换主机（`SetRoster` 的迁移分支）时把它整体清掉。清掉之后，该对端发来的**第一个包**被当成「本机第一次见到它」而采纳：上一局的行、拆分、Hello 由此进入新局的看板与结算（2026-12-15 Toa 的 5/3/0/2、38/30/6/2 等轮次）。
- **不比较双方代数。** 两台机器各数自己的远征，本机 run 7 与对端 run 1 是合法组合；"任意异号即错"的口径不成立，本版也不采用。本机自己的计数只用来区分「本局的证据」与「上一局留下的证据」。
- **改成每个发送者一条证据，跨局保留。** `HandshakePolicy` 新增 `Evidence { Highest, Epoch }`（`MaxEvidence = 16`，离队时随 `Forget` 清掉），另有一组与本机已结束局次绑定的旧号码留档（`MaxPast = 8`，同样只在座位真的离开时清）：最后一次按数字采纳该发送者的计数、本机当时处在哪一局、以及本机已结束局次里采纳过的那些号码。`Reset()` 只清**关联**（谁应答过、何时被问、当前用哪个计数），不清这些证据。
- **行与拆分只认三个来源**：该证据的计数（且是**同一局**）、更新的计数、或同一局内按原有「三次拒绝 / 三秒」坚持路径（真重启）；本机已结束局次里采纳过的号码，重复多少次、等多久都不再采纳。跨局的等值或更小值一律拒绝，且**没有**恢复路径——重置后的首包、重复任意次、超过三秒都不行。
- **Hello 只重建关联。** Hello 不再改动那条「图数」证据：更高的计数不改，等于或更低的也不改。因此对端计数没动时它仍然可达（医疗收据与扫描轮次的入站各自由本机 run 的严格栅栏把关），而任何问候都开不了图数之门。同一局内更小的 Hello 仍走「三次/三秒」并在采纳时清掉该座旧行（原 B5 行为保留）。
- **回退后的旧号留档（W4）。** 一次真实回退重启在同一局内被采纳（`Adopt`）时，被取代的更高计数记入永不采纳的号码（`_past`）：迟到的旧行、旧包以及旧问候（其号码数值上更高）都被拒绝，不能覆盖已确认的新代，也不能把对端翻回旧计数。真实回退本身仍按坚持路径恢复，恢复后新穿透样本可被接收。
- **有界账本（W-final）。** `HandshakePolicy` 的「最新注记」与「已结束局次号码」合并为每位发送者一份 `Ledger`（单表 ≤ `MaxEvidence`=16；`Past` 为固定 8 槽环）：淘汰整条移除两半（不再只删 `_ended` 而留下 `_past`），优先淘汰未在当前会话应答的席位、同级按最近采纳先出，且不再为淘汰拷贝整表 `List`。被逐出的 lookup 回来时是新人，它的首轮照常被接受，不再受残留旧号码控制。`CombatSync.SquadTotal` 的缺测路径（主机或无人应答）先判空再投影，不再先做无用的 `DisplayRows()`。
- **队列跨局不落地。** `SquadNet` 在入队时记下本机的局（`LocalEpoch`，由 `CombatSync` 接到 `Exchange.Generation`），主线程 `Drain` 时代数已变就丢弃该包；帧内包与握手、收据、扫描、在途有效包同帧同代，不受影响。局次在**两个接收入口一开始、解码之前**读取（`TryAccept` / `TryAcceptApiPayload`）。
- **过期判定先于副作用。** `OnHello` / `OnSnapshot` / `OnSupplyKinds` 的判定在前，`Heard` 只在采纳之后调用，被拒的迟到包不能刷新对方的存活状态。
- **穿透率：局内表格一栏，局外结算总计与主/副各自。** 每颗命中弹丸平均命中的不同敌数（`1.50×` 这类）。
  - **口径与去重**：分子 = Σ 每颗命中弹丸命中的**不同**敌人数（同一敌人的不同肢体按 `limb.m_base.Pointer` 只计一次；同一颗弹丸穿透多个敌人逐个计；跨弹丸同一敌人分别计），分母 = **有命中的弹丸数**（空弹不进分母），所以读数 ≥ `1.00×`。它与命中计数是两件事：一颗穿透两个敌人的弹丸在命中率里仍只是一颗命中弹丸；穿透率是在命中计数之上**再按敌人去重**的那一层。**与 StatDisplay 的关系**：StatDisplay 没有内建的「每颗弹丸命中不同敌数」指标；它的可配置比值（`AccShotType` 的 `Shot`/`Group`/`Full`，用户可自拼 `Full.Hit/Shot.Hit`）是两个计数域的比，其历史表去重是「同一发内同 stat 只计一次」，不是「同一弹丸同一敌去重」——本版口径与它不同，不声称等同。
  - **采集**：`ShotSample` 用敌人键在同一颗弹丸内去重（`Contact(weakspot, enemyKey)`；第 9、第 10 个不同目标不再被丢弃）；`CombatTracker` 只在「这一窗每一颗命中弹丸的目标都读得出来」时才把**原始分子分母**同时记进 `capture.Player.Total` 与属于这把枪的 `capture.Entry.Counters`（一次样本两处各记一次，互不叠加），`CopyFrom` / 结算缓存整块搬运它们；任何一颗目标未知就**整段不计**（混合样本只按完整已证的那一段，不拿读得出的部分去凑），显示 `—`，绝不用伤害次数或命中数来凑。
  - **局内**：`CombatStatsFormatter.HudFields` 在弹丸列后面追加一项，`CombatStrings.HudHeaderFields` 追加「穿透率 / Pierce」，`PanelBehaviour.BuildTable` 这两个调用点改用它；`Fields` / `ProjectileFields` / `HeaderFields` 本体未动。
  - **结算**：总计那一格是原命中率在前、总穿透率并列在后（`ImpactBoard` 的 `RateText` 一个字没动）；主/副「弹丸」行改用 `ImpactProjectileFields`，三个原数字之后紧跟该槽自己那把枪的穿透率；总计按 `Σ分子 / Σ分母` 加权（`3/1` 与 `3/3` → `6/4` = `1.50×`），不是若干已算成小数的行再平均；主/副以 `(slot, archetypeId)` 为键，同槽换装后旧枪保留自己那段、新枪从「未观测」起算。屏幕行名写全字段（中英、成功与失败两页一致）：`命中率 / 穿透率`、`主武器 · 弹丸 / 穿透率`、`副武器 · 弹丸 / 穿透率`（英文 `Hit rate / Pierce`、`Primary · pellets / Pierce`、`Secondary · pellets / Pierce`）。评分不变（穿透不进评分与称号）。
  - **远端同步（W4 修订）**：新包 kind 6（`PenetrationReport`，`PenetrationReport.cs`）跟在本人普通行之后发出（主机 `HostRows` 之后、客机本人快照之后，每名对端一份，复用同一 `own` 行与同一槽位选择），只发给已证明跑本版的对端；一行只能由描述本机自己那一行的机器直报（`Owner` 必须是发报人），信封带**收件人本局**的 run、正文 `senderRun` 必须严格等于本机握手记下的那个（只比较、不采纳，因此报告既不能建立也不能推进/恢复对端代数）；只写远端投影的克隆（`if (row.Lookup != self) ApplyPenetration(row)`），**从不写本机自己那一行**；收件箱 `PenetrationReportInbox` 有界（8 名发送者），按武器身份 `(slot, archetypeId, gearCategory)` 核对后整表替换，离队/换局/换大厅/换主清空。**接收与读取都核对缓存来源**：缓存里必须真有该发送者本人直报、且正好是该 run 的那一行（`SnapshotCache.TryGetFrom`）；只有主机转发的副本，或换了代/旧代的行，都不能给穿透样本作证——新 Hello 加旧的行也拼不出一个样本。对端换代或回退真实重启被确认时，旧穿透缓存立刻作废（`ConfirmSenderRun` / `ForgetRestartedRun`），新代样本随后正常到达并恢复显示。**旧端未知**：1.19.79 及更早的对端不发这张包，其行的穿透一律未知（屏幕 `—`、归档 `null` + `observed:false`），绝非 0。
  - **归档**：玩家块在 `counters` 之后新增 `penetration{ total / primary / secondary }`，每项 `hits / pellets / observed`，未观测写 `null` + `false`；`weapons[]` 每行追加 `penetrationHits / penetrationPellets / penetrationObserved`。**旧键与旧值一字未改**：键仍是 1.19.79 的本地化行名（`命中率` / `Hit rate`、`主武器 · 弹丸` / `Primary · pellets`、副武器同，与 1.19.79 一样随语言变），命中率旧值只写原百分比，主/副弹丸旧值只写原三元组（读不出时仍是单个 `—`）；新增键名不随语言变。屏幕上的新行名与多出来的 × 不进归档旧键（`ResultsLog.ArchivedCell`）。
  - **v8 边界**：`SyncSnapshot` 形状、拆分包、kind 1–5、协议版本 8 全部未变；新增的是 kind 6。线上没有远征标识，两台机器各自从 1 数起，所以「对端真的重启到一个本机已取过更大数字的计数」与「上一局的迟到包」在线上是同一个包，该对端要等自己的计数越过那个标记才会再被听见；两端都真实重启、号码因此撞上时同样按这条边界处理（不比较双方代数，也不假装能区分）；真实回退重启在同一局内被确认时，被取代的更高计数记入永不采纳的号码（`_past`），迟到的旧问候、旧行和旧包不能覆盖已确认的新代，也不能把对端翻回旧计数。旧端按原行为工作（含这条边界）。
- **验证。** 新增 `CrossRunScenarios`（真实无模组房主 + 两客机，`SquadPackets → TryAccept → Drain → Exchange → Project`，先红后绿；第二轮复核先红出「旧号码重复 3 次即恢复」并用留档修掉；W-final 追加 `> MaxEvidence` 发送者各两代的账本上限、活跃席位优先与「被逐出 lookup 回席按新人接受」断言）、`PenetrationScenarios`（采集、HUD 两个辅助、结算总计与主副、同槽换装、失测与晚到、真实归档 JSON：**每种语言先切语言再建板、各自一块板**，对照 1.19.79 的真实旧键旧值与 `null`，不共用一块板冒充双语）、`PenetrationReportScenarios`（kind 6 包形状、拒收与投影；以及 W4 的 `TickRoundTripScenarios`：按 `Tick` 真实返回顺序发包 → `TryAccept`/`Drain` → `Project`，覆盖首次、换武器、错代、仅主机转发、换代作废、第三局、离开、真实回退重启与新 Hello 不能覆盖新代）、`ProjectFrameScenarios`（同一次投影算分母）。`scripts\Verify.ps1` 在 Toa 档全绿：`VERIFY: PASS`、退出码 0；smoke、ConfigWatcher、Supply、Scan 四套与静态门全绿（不在文档抄录断言数，以当次日志为准）；编译只有既有的 `ResultsDisplay._hitFrame`（CS0414）与测试桩的 CS0649 警告。**未实机**；此前交接中的 8214 / 8223 等断言数是中间候选、已作废，以本档这一份为准。本版未装机、未打包、未发布、未启停游戏、未改任何档。

## 1.19.79

- **主机装了本模组时，被治的那一台机器现在数得到自己的血包（本版主题）。** 1.19.77 的医疗收据只在「客机 + 本队主机未以本版应答」时发包，1.19.78 又在房主应答后只拒新入账。两条门出自同一个错误前提：应答的房主会替每个座位描述它自己那一行。房主确实逐个测量每一行，但**无法把某一行描述给那一行的持有者**——关于本机的那一行会被 `SquadExchange.Project` 以 `own = true` 合并，`CombatMerge.ApplyRemote` 的 `SelfSupplyUses` 分支明确带 `!own`，`OnSupplyKinds` 又在门口拒收关于本机自己那一行的拆分。于是 mod 主机给客机打的血包，在客机那一行没有任何数字；反方向不缺：客机打给主机的包，主机由自己独有的证据路径计到。1.19.78 的 Survival 日志（r6 `?`、r8 `1`、四个 `Empty` 是弹药、无可用房主应答）是**另一件独立事实**，不是这条源码断链的归因：r6 的房主本来就没有应答，本版修的是可在测试里复现的发送/接收门。
- **发包不再看角色，收包不再看房主是否应答。** 收据只描述「某个远端玩家对**本机自己这一行**做了几次施用」，与房主是否应答无关。保留全部旧闸：`Giver` 必须是发报人、`Recipient` 必须是本机自己、两者不得相同、发送者必须在名册内、信封里放**收件人本局**的 run 且严格等于本机当前 run、发送只用已确证的对端 run、同局按 giver 取**较高累计**（重发/重复/乱序同一条消息）、空 roster 不清账、换局/换大厅/换人清账。
- **新增两条闸。** ①只有 `PackApplyResult.Owner` 等于本机玩家时才记账：`ApplyPackBot` 走同一条原生 bracket 而 `Owner` 是机器人，本机不得把机器人的施用以本玩家名义发出（`SquadExchange.NoteApplied`）。②**收据只在客机成立**：主机自己那行的 B→主机 由主机独有的证据路径 `SupplyTracker.NoteRemotePack` → `MedicalPackEvidence.Settle` → `Credit.Apply`（仅主机、giver 既非本机也非 bot）计到，所以主机**在门口拒收**关于自己座位的收据，本机也**不向已知主机发送**这类收据；一次施用只读一次，**主机的权威路径仍是 1**。客机照收（远端治疗路径被 `!SNet.IsMaster` 拒掉，只有收据能送到）。
- **离队不清已消费的包。** `SquadExchange.Prune` 原先把入站收据一起删掉：B→A 已证实、B 真离队、A 尚未结算时，A 自己那一行会从 1 跌回 0。现在只收回本机还欠该座的**出站**计数；**入站**保留（包已被本机消费，离队不能取消），同一 lookup 回到本局重发旧累计按最大值去重，换局/换大厅/换主仍由 `Clear()` 清两半。
- **不动**：权威计数仓不被写、不取别台机器的拆分拼自己那一行、补给效率与施用者口径不动、消毒与普通回血仍不产生收据（收据只由 `SupplyTracker.EndApply` 的原生 `Applied` 结果产生）、包形状与协议版本（8）与 1.19.77 完全一致。
- **混用 1.19.77/78**：旧端保留它自己的规则——旧受者仍按旧门槛决定收不收、旧主机也从不发这张包；新端的两条路径（新主机→旧客机、旧主机→新客机）按各自实际版本生效，因此结果取决于两端版本组合，不能一概而论；本版不改旧端的判定。
- **验证范围与容量。** 本版只在 **Survival 单档**跑完整套 `scripts\Verify.ps1`（smoke、ConfigWatcher、Supply、Scan 四套与静态门全绿；退出码 0），**未跑其余档、未实机**。**已证的正数都是「已观察到的数」**：只覆盖真实到达过的施用，不声明覆盖全部。入站账本上限 **8** 个不同 giver，到上限后**新的施用者被拒**，表不会无限增长（容量边界，非协议上限）。

## 1.19.78

- **客机上「扫描 N 次」不再是横杠（本版主题）。** 激活次数只有拿着扫描仪的那台机器读得到（`Gear.EnemyScanner.m_recharging`），而「一轮」的归组只在确认标记到达的地方——**主机**——形成（`ScanRoundEstimateLedger`）。所以这个数字过去只存在于一块屏幕上。12/10 22:42 那局 TOA 失败局（run 2、累计刷怪 1025）就是这条边界：本机（Brav0）是客机，主机是Host，扫描员甲与 P2 两行带着 `首次 221 / 累计 349` 与 `首次 369 / 累计 457`，次数一格却是 `~扫描 — 次`——**标记到了，次数没到**，因为会算的那台机器没有方式说出来；而两位扫描仪持有者的本机三次问候全无应答（`LogOutput.log:3148-3150`），所以他们自己测到的次数也没到本机。本版只加两处，形状都是「旧版照读」：
- **① 行的来源位：`SyncFlags2.ScanUsesMeasured`（`1u << 2`，第二个标志字的一位，包长不变）。** 它声明该行的 `ScanUses` 是不是**从持有者自己的冷却上读出来的实测**——这才能把「数到的零」（`扫描 0 次`）与「不知道」（`扫描 — 次`）分开。只有读过那次冷却的那台机器置位；`SquadExchange.OnSnapshot` 在**收包的唯一门口**把主机替别人转发的每一行清掉，所以一份实测的第二、第三份拷贝留住数字、失去主张。`SyncProtocol.Apply` 与 `CombatMerge.ApplyRemote` **只按这一位**还原 `ScanUsesKnown`，从不按数字。
- **② 独立包种类：`SyncProtocol.KindScanRoundEstimate` = 5**，body 是 `ScanRoundEstimate { ulong Owner; uint Rounds; uint SenderRun; }`（第三个字段填的正是前两个字段留下的尾部 padding，所以字节数一个没变），`Marshal.SizeOf` = **16 字节**，整包 16 + 16 = **32 字节**（`SquadPackets.ScanRoundEstimateBytes`，smoke 直接断言这两个数）。信封、key、magic、protocol version 与 kind 3/4 完全一致：不认识该 kind 的旧版本读到 `Unknown`、消费掉、不入游戏、不影响任何既有行（`SquadPackets.Parse` / `FramedLength`）。`SquadExchange.HostRows` 在主机本来就发的行节奏旁边带上本机账本对该玩家的数字，只发给**已证明跑本版**的对端，只带主机**真的有**的数（0 不发，超 `MaxRounds` 不发），且**绝不**用行上的标记总数反推轮次。
- **F1 · 局次栅栏（收件人自己的 run，不是发报人的）。** 与 1.19.77 的医疗收据同一条规则，理由也相同：两台机器各数自己的远征，发报人的 run 对收件人不成立，收件人唯一能判的只有**自己**的 run。所以：
  - **发送**只用**已确证的接收者 generation**（`SquadExchange.GenerationOf`），信封里放的是**它**；还没听到过它的 run 就不发，绝不拿本机 run 顶替。
  - **接收**要求**严格等于本机当前 run**（`OnScanRoundEstimate` 里 `generation != _generation` 直接拒），因此上一局开出的估算包在 rollover 之后必然被拒。
  - **另一半栅栏在正文里**：`SenderRun` 是发报人自己的 run，接收端要求它**严格等于**握手已记下的那个 peer run（只比较、绝不采纳）。**读侧再对一次**（`ScanRoundEstimateInbox.Display`）：权威已知而代数不同，旧值当帧失效、不必等新包；代数暂时未知（空名册把旧握手 reset 的那几帧）则保留同房主已接纳的值，不误伤。**并且旧代数的行在“新代数被确认”时直接从缓存删除**（`SquadExchange.ConfirmSenderRun` → `ScanRoundEstimateInbox.ForgetRunsExcept`，hello／行／split 三条共用入口调用）：判据是**缓存里那一行记着的 run**与新确认的代数不同，而不是握手的前值，所以“空名册先把代数忘成未知、之后才确认新代数”这个顺序同样清得掉；该 run 自己的行留着，没有任何要删的行时不分配临时列表（普通空名册帧的形态）。这一半是信封做不到的——主机自己换了一代，而客机的 run 没动，只靠信封就会把上一代 host 组出的、更大的数字当成这一局的，并压过新一代刚开始的较小值。所以旧包既进不来，也不会覆盖新估算。
  - **估算包不得建立、推进或恢复 sender generation**：这条路径**不走** `AcceptsFrom`，只做 `Handshake.Heard` + 要求 `Handshake.GenerationKnown(sender)`。一个 peer 的 run 只能由它自己的 hello/row/split 确立或修复，估算包既不能建立也不能触发 `ForgetRestartedRun`。
- **F2 · 估算属于算它的那个权限。** 缓存按 `(被描述玩家)` 存并记住**是哪个发送者**给的：真换主（名册点了另一个人是 host）直接清空——本机自己的 run 没变，没有任何计数器能充当这条栅栏；退房（`ResetPeers`）与换局（`ResetForExpedition`）清空；**所有者离队**（`Prune`）连带丢掉它那一行，后来坐这个位子的人不能继承。两件事**不算**换权限、因此**不清**：一是读不到 slot 列表那一帧返回的**空名册**（它会把 master 推到哨兵 `1UL`），二是**同一台主机**在这一帧之后回来——`ScanRoundEstimateInbox.Holds(master)` 认出这个权限，所以它真的发过的数字不会被它自己的回归清第二遍。显示端只向**当前** host 取数（`SquadExchange.ReceivedScanRounds`），所以即便有残留，也读不出来。
- **F3 · 实测与它的来源标志一起走，而标记证据不跟着一起走。** 旧行为是「数字用 `MergeCount` 取大、来源位另外按位或」——于是「主机报的正数 9」可以顶着「从冷却读出的实测」印出来。现在 `Apply`、`ApplyRemote`、`CachedRow` 的折叠（`SyncProtocol.Combine`）三处一致：**带来源位的行整条被采纳**（数到的 0 与更小的实测值都算），不带位的行永远不能盖掉一条实测；`ScanEstimated` 也跟着胜出的那一方走（实测不是估算），所以 `~` 不会贴到实测上，随后到的旧快照也不能把实测改口成估算；**两条都不带位的旧来源仍走 1.19.77 的并集（`|=`）**，后到的无标记快照不会把已建立的 `~` 抹掉。**首次/累计标记是另一件事**：读得到冷却的那台机器往往根本看不到确认标记（12/10 那局就是 `221/349` 对 `0/0`），所以在新实测边界（两份描述一个带来源位、一个不带）标记**按已观测值保留**（取较大者，两个方向都成立），不再随计数一起被整组换掉；两份都是旧快照、都不带新位时**完全保持原分支**，旧快照兼容与既有评分口径一个字节未改。
- **显示口径**：主机自己那块板仍印不带标记的裸数字（那里它是本机账本的归组）；从线上收到的同一格印 `~扫描 N 次`，因为那台机器上它确实是估算（`ImpactInput.ScanRoundsEstimatedSecondHand`）。估算**只**进显示输入，不写 `ScanUses`/`ScanFirstMarks`/`ScanMarks`、不进 `SyncSnapshot`、不进任何评分或标题规则。
- **验证**：`scripts\Verify.ps1`（`-GTFO_DIR` 指向 Toa 档）全档 PASS，smoke 断言数见该轮回执，未实机、未装机、未打包、未发布。

## 1.19.77

- **收到血包的那台机器数不到自己的血包（本版主题）。** 血包在**施用**的那台机器上计数：`SupplyTracker.EndApply` 关闭原生 bracket，`MedicalPackCredit.Apply` 给每个被证实的受者行写一个血包——而那是**开包人**的机器。受者自己的行在受者自己的机器上，那台机器从不执行别人的原生 `GiveHealth`，所以它自己的 bracket 从不触发。12/3 的 PE Pure 客户端（主机跑原版、未应答）就是这样：队友的 6 个血包只作为「别人屏幕上的数字」存在，受者自己那一格一直是 `?`。1.19.76 及以前**没有任何报文**把这件事从 A 送到 B，`SquadExchange.SendOwnTo` 只发 A 自己的 snapshot/kinds，B 的 `OnSupplyKinds` 拒收关于自己的转发块，所以这条链是断的。
- **修法：补一条最小的、可兼容的报文，不动任何既有包语义。** 新增第 4 种 kind（`SyncProtocol.KindMedicalReceipt`，body = `ulong giver + ulong recipient + uint count`），走与 `SupplyKinds`（1.19.34 的 kind 3）**完全相同**的信封与先例：key/magic/protocol version 全不变，不认识该 kind 的旧版本读到 `Unknown`、消费掉、不入游戏、不影响任何行（`SquadPackets.Parse`/`FramedLength`）。**尺寸按实测纠正**：body 是 `Marshal.SizeOf<MedicalReceipt>()` = **24 字节**（两个 8 字节 lookup + 一个 4 字节 count，按 8 字节对齐补到 24），整包是 16 + 24 = **40 字节**（`SquadPackets.MedicalReceiptBytes`；上一版此处写的「36 字节」是错的，smoke 现在直接断言 24/40 这两个数）。只在**原生施用被 bracket 证实**（`PackApplyOutcome.Applied`）时产生，受者必须是**已握手证明跑本版的远端真人**（`SquadEvidence.Proven`），且只在本机是客机、且本小队主机没有以本版应答时（`!_localIsMaster && !HostAnswered`）才发包、才计数——主机与「有 mod 主机」整条原逻辑一个字节未动。
- **跑数栅栏（closure 1：上一局的首包跨局）。** 两台机器各自数自己的远征，所以「发送者的 generation」对收件人**不成立**：上一版的收据信封带的是发报人自己的 run，于是一份在第 1 局开出、第 2 局才到的收据会被收件人的握手当成「发报人换了代数」而接受，把上一局的血包写进新局的格子。现在信封里那个数是**收件人本局的 run**，两端各一半：
  - **发送**只用**已确证的对端 generation**（`SquadExchange.GenerationOf` = 握手记下的该座自己的 run，`HandshakePolicy`）；还没听到过它的 run 就不发（没有可栅栏的数就不发），绝不退回用本机自己的 run 顶替。
  - **接收**要求**严格等于本机当前 run**（`OnMedicalReceipt` 里 `generation != _generation` 直接拒），因此上一局的收据在 rollover 之后必然被拒；`Project` 与 ledger 都不会看到它。
  - **不允许重标上一局的旧分**：`MedicalReceiptLedger` 的每个出站条目记住它是**对着对端哪个 run** 累计的，`TryOutbound` 在对端 run 变了之后拒绝发出（而不是把旧计数改挂到新 run 上）；下一份施用才开始新的一条（Count=1，新 run）。
  - **不允许用收据确立发送者的代数**：收据不再走 `AcceptsFrom`（它带的数不是发送者的 run），只做 `Heard` + 要求 `Handshake.GenerationKnown(sender)`。一个 peer 的 run 只能由它自己的 hello/row/split 确立或修复，收据既不能建立也不能触发「重启清理」（`ForgetRestartedRun`）。
  - 两台计数互相独立这件事被写进报文语义与测试：smoke 里 A 在第 2 局、B 在第 1 局时，收据必须带 1。
- **计数规则（幂等 + 不串人）。** 计数按 `(giver, recipient, 本机 run)` **累计**：同一次远征内取最大值，因此重发、重复、乱序都是同一条消息；不同 giver 各自一条、相加而非相互抵消；报文里的 `Recipient` 必须等于本机自己的 lookup，`Giver` 必须等于发报人，否则在 `SquadExchange.OnMedicalReceipt` 门口拒绝；`Count=0`、超过 4096、发给别人、本机自己给自己，一律拒绝。**不从 HP/治疗报文猜**（`ReceiveAddHealth` 同时承载针筒、消毒包与别的 mod 的持续治疗），**不记消毒**（消毒 give 从不作为 pack 进 bracket），**不记非 pack**，**不加重复的本机自用**（bot、本机自己、开包人本人在 `MedicalReceiptLedger.NoteApplied` 里被拒）。
- **隔离：投影写「自己行的克隆」，并把同一份投影发给其它客机（closure 3）。** 接收缓存独立（`MedicalReceiptLedger`），投影时（`SquadExchange.Project`，且只看 `row.Lookup == self`）用同一个写入口 `CreditSelfSupply(Medical)` 同时加 **receipt count 与相同的 `SelfSupplyUses`**，所以 `SelfSupplyUses == 弹药 + 工具 + 血包` 仍然成立、血包格子从 `?` 变成已计数；**权威计数仓（capture store）不被写**。上一版说「出站自己 snapshot 仍按本机测量值发」——那一句在本轮被纠正：B 收到两个 giver 各 1 之后，它发给**其它客机**的本机 snapshot/kinds 就是它**自己屏幕上的那一行**（`SquadExchange.ProjectOwn`：`CombatMerge.Project` 克隆 + 与本机显示同序的两步），因为「这个座位消耗了几个血包」是该座位自己的事实，而那几台机器既不在场、也不会为它跑原生 bracket；**本机测量的原始计数与补给效率一个字节不动**（`CreditSelfSupply` 不加 `SupplyUses`/`SupplyEfficiencySum`），接收端是**替换** `SelfSupplyUses`（`CombatMerge.ApplyRemote` 的 `!own` 分支）而不是相加，所以同一行发多少次都不会翻倍；split 与 row 出自同一个克隆，`total == ammo + tool + medical` 恒成立。
- **生命周期（closure 2：roster 瞬时空不算退队）。** 延迟结算由投影每帧完成（`CombatSync.DisplayRows` → `SettlementRows`），所以结算/存档拿到的是已经加上收据的行。`CombatSync.Roster` 在游戏自己的 slot 列表读不到时（`SNet.Slots` 为 null 或读抛异常，也就是网络正在关闭的那几帧）返回**空列表**，上一版把它当成「所有人都走了」，于是每帧 `Prune` 把每个座位的收据、握手、缓存行统统丢掉——刚收到的血包计数会凭空消失，而发报人不会再重复一份已经发过的计数。现在 `Prune` 只在 roster **确实报了人**时才退休座位（空 roster = 这一帧什么都不知道，什么都不忘），并且仍然**按 lookup 隔离**：只有那个不再名册里的座位被清（包括它的收据两半）。整体清空只发生在两个**已确认**的地方：新远征（`ResetForExpedition`）与新大厅/换边（`ResetPeers`）。座位换人后仍不继承上一个人的数字。
- **生命周期（closure 2：roster 瞬时空不算退队）。** 延迟结算由投影每帧完成（`CombatSync.DisplayRows` → `SettlementRows`），所以结算/存档拿到的是已经加上收据的行。`CombatSync.Roster` 在游戏自己的 slot 列表读不到时（`SNet.Slots` 为 null 或读抛异常，也就是网络正在关闭的那几帧）返回**空列表**，上一版把它当成「所有人都走了」，于是每帧 `Prune` 按座位把收据、握手、缓存行统统退休——刚收到的血包计数会凭空消失，而发报人不会再重复一份已经发过的计数。现在 `Prune` 只在 roster **确实报了人**时才退休座位（空 roster = 这一帧什么都不知道，谁都不退休），而且仍然**按 lookup 隔离**：只有那个不在一份「答得上话的 roster」里的座位被清（连同它的收据两半）。整体清空只发生在两个**已确认**的地方：新远征（`ResetForExpedition`）与新大厅/换边（`ResetPeers`）。**边界要说清**：空 roster 那一帧仍会让 `_master` 落到「原版主机」占位值，从而走 `SetRoster` 原有的换边清理（缓存行与握手被清），这一条是 1.19.60 起就有的行为、本轮没有动；收据两半是独立账本（按 lookup 存），不受它影响，实测 F2 里空 roster 之后 `Received()==2`、本机那一行仍画成 2。座位换人后仍不继承上一个人的数字。
- **1.19.77 收尾：主机「后来才应答」不再把本局已实收的血包从 HUD 上撤下。** 投影（`SquadExchange.Project`）原来用与发包同一条判断 `!_localIsAuthority && !HostAnswered` 决定要不要把收据加到本机自己那一行，于是本小队主机**在局中才**以本版应答时，此前已被收据证明的血包会从 HUD 上消失，而结算/存档取的仍是已经加上收据的那一份——屏幕与结算开始互相矛盾。现在投影只按一条条件计数：**本机不是权威**（`!localIsAuthority`），所以本局已经成功接受的计数留在那一行；`OnMedicalReceipt` 在原有全部身份门（roster、`Recipient` 必须是本机、`Giver` 必须是发报人、`IsUsable`）之后新增一条**主机门**：`HostAnswered` 之后**新入账一律拒绝**，本局已接受的保留，跑数栅栏与「收据不能确立发送者代数」两条原样不动。**发包侧一个字节没动**：仍是「客机 + 主机未以本版应答」才发收据与含收据的自己那一行，主机本体、主机一开始就应答的局、bot 与医疗效率全都不变，没有新增任何网络机制。smoke 的既有期望随语义更新（主机应答时到达的收据现在是拒收，而不是「收下但不显示」），并新增 8b 回归三件：late Hello 之后本机那一行的计数稳定、此后的收据被拒且不入账、`localIsAuthority` 传 `true` 时仍不加。
- **验证（本轮两档真实构建）与边界。** `pwsh -NoProfile -File .\scripts\Verify.ps1 -GTFO_DIR <该档根> -BuildOutputDirectory <全新 scratch>` 在**两档**（PE Pure、Survival，同一安装根下的两个档，路径不写进发布文件）上各跑到最后一行 **`VERIFY: PASS`**：插件 Release 构建、ScoutHookSafety、EWC API 契约（PE Pure 该档没有 EWC DLL → `EWC_API_CONTRACT: skipped`；Survival 档 EWC 事件/API 全部 PASS）、smoke、ConfigWatcher、Supply、Scan 四套全绿，以及全部静态门（含 `SQUAD_HELLO_ROSTER_RACE`/`SQUAD_PROBE_BUDGET_STATIC`）。产物 `GTFOCombatPanel.dll` 程序集/文件版本 `1.19.77.0`、839168 字节；两档各自独立构建，两次构建的字节数相同而 hash 不同（本工程跨目录构建不确定，产物 hash 不作为一致性判据，1.19.75 已记录同一现象；本轮的构建与测试结果只记在交付说明里，不写进发布文件）。**未实机**：本轮没有进游戏、没有动任何档的安装、没有打包/发布/启停游戏，结论来自两档真实构建 + 托管回归 + 变异红绿。**边界（保守方向）**：本机是主机、或本小队主机以本版应答时，收据不发、新入账也不收，而本局已经接受的计数留在那一行（主机自己量每个座位）；收据只对**已证明跑本版**的远端真人生效，未证明的 peer 一个字节都不发；对端的 run 尚未确证时收据发不出去（这份计数一直留在本机 ledger 里，等对端自己说话后才发）；一条在上一局累计、在新局才被确证的旧计数会被丢弃而不是重标（宁可少一条，也不把上一局的分挂到新局）。

## 1.19.76

- **消毒包不再进入补给效率（本版主题）。** 1.19.75 把每一次 `PlayerAgent.GiveDisinfection`（RVA 0x1304950）都当成一条补给样本：分母是 give 自己的 `amountRel`，分子是受者 `Damage.Infection` 在这次调用前后的下降，再用 `Record(scope.Giver, use, "disinfection")` 记在**给予者**行。这个分母不是一个补给交付：该原生方法体把 `pInfection { amount = -amountRel, mode = Add, effect = DisinfectionPack }` 在同一次调用里交给 `Dam_PlayerDamageBase.ModifyInfection(data, true, true)`（RVA 0x1616490，把量加到受者 `Infection` 后 clamp 到 0..1），方法体里**没有 `AddHealth`、没有治疗报文**——消毒交出的既不是弹药、也不是工具、也不是血量。把「移除的感染比例」和真正携带补给的包放进同一个**每调用平均**，会改变那些包本来挣到的数字：自用时给一行加上一条本不该有的样本，什么都没移除时还会写出 0%。
- **删掉的不只是那一条样本，还有只为它存在的测量。** `SupplyEfficiency.DisinfectionPlan`、`SupplyEfficiency.Removed`、`DisinfectionApplication`（含 `Begin`／`Complete`／`Closed`）、受者 `Damage.Infection` 的前后读、give scope 的 `Damage`／`Giver`／`Application` 字段、`EndDisinfection(scope, error)` 的 error 参数与关闭时报告移除量的诊断，全部移除。**结果**：一次消毒——自己用、给队友、给 bot、完全移除、部分移除、溢出（受者感染少于计划）、什么都没移除——对给予者与受者的**次数、总和、均值一点不加**，也不会写出 0%。弹药包、工具包、医疗包三条真实补给路径的算法与归属一个字节未改。
- **保留不变（逐条）。** ①`IsDisinfectionGive` 这个 guard 仍在：它由 `DisinfectionBracket` 回答，这次 give 内若有治疗到达，`CaptureHealth` 标记为 `Disinfection`、`CompleteHealth` 直接返回，于是那条治疗既不算这个开包窗口的血量、也不算该受者的血包，只记一条 `PackApplyLedger` 的 excluded 计数（诊断数字，不是效率样本）。②scope 的**异常与嵌套清理**保留：受者先读、后发布（`Brackets.Enter`），begin 抛错时 `Brackets.Release(null)` 什么都不留，finalizer 只弹自己那一帧（`Release` 仅在该帧位于栈顶时生效），嵌套 give 关闭只恢复外层那一帧——所以一次 throw 不会把该受者后续的治疗从医疗数字里过滤掉。③**后续医疗恢复**：give 结束后同一受者下一次有来源治疗照常计量（25 上限、0.2 份额、实回 5 点仍是 100%）。④**游戏原效果**：本版不向游戏写任何东西。
- **医疗算法不变。** `data.health.Get(receiver.HealthMax)`、`Mathf::Min(health + delta, HealthMax)`、只在主机采样（非主机读到 0 是假 0，不采样）、份额或前后值读不到就不记——与 1.19.75 完全一致，本版没有动。
- **测试：规则回放与「已构建 DLL 的正向约束」分开写。** 旧的 1.19.75 口径场景（消毒满额／部分／溢出／浪费 0%／一次施用一条／抛异常关闭／无给予者无受者／自用出样本）**删除**，因为那些行为正是本版移除的。剩下的行为用例都明确是**纯规则回放**（驱动生产规则文件与生产账本，不声称接线）：`ADisinfectionGiveIsExactlyOnePublishedScope`（自用/给队友/无受者三种，只发布并收回这一帧）、`TwoPacksAreTwoSamplesWhateverTheirKind`（医疗 100% + 弹药 44.4% = 2 条、均值是每调用平均，并算出 1.19.75 多写的那条 100% 会把均值从 X 抬到 Y）、`ADisinfectionGiveCannotBecomeAHealthPack`（生产 `PackApplyLedger`：窗口为空、`Packs=0`、`ExcludedGives=1`）、`AHealAfterTheGiveIsMeasuredNormally`（`HealPlan`/`HealMeasurable` + 生产均值：25 上限实回 5 = 100%）。**接线由新场景 `tests\GTFOCombatPanel.Supply\DisinfectionWiringScenarios.cs` 正向约束**：它用 `GTFO_DIR` 自带的 Mono.Cecil 读本次构建的 `GTFOCombatPanel.dll`（`Verify.ps1` 把 `PANEL_DLL` 指向刚编出来的 DLL），对 `SupplyTracker.EndDisinfection`、`SupplyTracker.BeginDisinfection`、`PackApplicationPatches.DisinfectionPrefix`／`DisinfectionFinalizer` 的**全部调用**做白名单（`EndDisinfection` 只允许 `DisinfectionBracket::Release` 与诊断，其它任何调用——`Record`、`SupplyUse::AddChange`、`get_Infection`、`DisinfectionApplication::*`——一律红），并要求 `Install` 仍把这两个具名槽绑在 `PlayerAgent.GiveDisinfection` 上、`CaptureHealth` 仍调 `IsDisinfectionGive`、`CompleteHealth` 里 `HealthChange.Disinfection` 的分支在**任何 Record/AddChange 之前**离开方法。这不是「禁一个 kind/变量名」，而是把方法体允许出现的调用集合钉死；`Verify.ps1` 的 `SUPPLY_DISINFECTION_OUT_OF_EFFICIENCY` 静态门保留为补充（改名后的源码形状检查）。
- **红/绿（可复算，全部在 scratch，不动正式源码）。** 门一旦生效：①把 `PANEL_DLL` 指向上一轮旧产物 `v11975\Survival\GTFOCombatPanel.dll`（1.19.75）→ 红，`EndDisinfection` 白名单列出 `Dam_PlayerDamageBase::get_Infection` + `DisinfectionApplication::Complete` + `SupplyUse::AddChange` + `SupplyTracker::Record`；②1.19.74 的 DLL → 红在「不存在 `EndDisinfection(DisinfectionScope)`」（那一版走 `ReceiveModifyInfection`）；③在 scratch 隔离副本里把那条样本写回 `EndDisinfection`（`Record(scope.Receiver, use, "disinfection")`）并单独构建 → 红，白名单列出 `SupplyUse::.ctor + SupplyUse::AddChange + SupplyTracker::Record`；④在隔离副本里删掉 `CompleteHealth` 守卫里的 `return;`（只读字段、不离开）→ 红在「block leaves the method」，并打印该块的 `ldstr ldstr call`。恢复正式源码后同一命令全绿。日志：`scratch\red-R1-old-11975.log`、`red-R2-old-11974.log`、`red-mutant-m1.log`、`red-mutant-m2.log`。
- **验证：** `pwsh scripts\Verify.ps1 -GTFO_DIR <Survival 档根> -BuildOutputDirectory <全新独立目录>` 在本机 Survival 档案上、用该档自己的 BepInEx core／IL2CPP interop 重编并跑完整回归（插件 Release 构建、ScoutHookSafety、EWC API 契约、smoke、ConfigWatcher、Supply、Scan，以及全部静态门）。Supply 套件里新的 DLL 级门在 `PANEL_DLL` 未设置或该档没有 Mono.Cecil 时打印 `DISINFECTION_WIRING: SKIP` 并跳过（与 interop 签名场景同一约定）。本版把 `SUPPLY_PLAN_UNITS` 拆成两件事：医疗单位仍然 PASS，消毒的度量门改名为 `SUPPLY_DISINFECTION_OUT_OF_EFFICIENCY`。本轮断言数与产物哈希见交付说明；本版只做源码与构建供审查：未安装到任何档、未打包、未发布、未启停游戏。
## 1.19.75

- **补给效率的分母用错了单位（12/3 17:45:54 的 Survival 主机局，1.19.74）。** 该局日志只确证**一笔**医疗：`supply utilization: medical, giver="Brav0", effective=5, intended=20, uses=1, mean=25.0%` 与 `one pack application: gives=1, ..., intendedRel=0.2`，而该档玩家数据是 `"health": 25.0`，那次治疗真的回了 5 点。医疗包的「应有量」以前是 `data.health.Get(100f)`：`pAddHealthData.health` 是 `SNetwork.SFloat16`（interop `SNet_ASM.dll` 的 `float Get(float maxSize)`），一个**相对份额按最大值解码**的量，而 100 是原生槽位上限、不是受者本人。0.2 的份额于是被读成 20 点，5 ÷ 20 = 25%。根因不是配平，是**分子（真实血量变化）与分母（份额×100）不同单位**。上一条交付里「6 个医疗样本 + 2 个弹药样本 = 33.8%」的说法**已撤回**，而那一局自己的结算存档也不能替它作证：`CombatPanel-results-20261203-174554-638-r2-Survival Rundown 1.0_X2_E1 Reboot-success.json`（version=1.19.74，writtenAt=17:45:54，7591 B，SHA-256 `A27FFEF093E3374DE2DFA80E7EFA4EA9A34CB3644F4F78968560AEBEC247D811`）里 `"Brav0"` 那一行是 `selfSupplyUses=2, selfAmmoUses=2, selfMedicalUses=0, selfMedicalKnown=true`，格子写作 `33.8% / 2 / 0 / 0`，也就是这一行只消耗两项、没有收到任何血包；日志里则只有那**一条**给予者侧医疗样本。这两个数字**既不能证明、也不能否定**旧版声称的样本数——日志是 once-per-key 的，33.8% 只是这一行的结果均值、逐样本比值不进存档——所以**旧局到底有几条医疗样本、旧均值是多少，都不可重建**：旧版的「6+2」推断与那个旧均值一并撤回，本版不给出替代数字。
- **现在按受者自己的血量上限解码，而且只在主机采样。** 本机 RVA 0x16172F0 的原生 `Dam_PlayerDamageBase.ReceiveAddHealth` 先判主机（非主机直接返回，什么都不写），再 `pkt.health.Get(this.HealthMax)` 用**这个受者**的上限解码、加 `this.Health`、`Mathf::Min(sum, HealthMax)` 夹住、再复制一个 set-health。所以现在直接调 `data.health.Get(receiver.HealthMax)`（`SupplyEfficiency.HealPlan`，无 Unity 可测），不假设施予者与受者上限相同，也不把 `GiveHealth(giverAgent, amountRel)` 的原始相对量当解码血量。零溢出的血包 = 100%、只回一半 = 50%、真正溢出（计划 5 点、只缺 2.5 点）仍按实际下降扣成 50%。**非主机一律不采样**（`HealMeasurable`）：那里原生没有写，读到 0 是**假 0**，不是 0%；份额或前后值读不到也不记录，不编造 0 或 100%。弹药与工具路径一个字节未动（它们本来就是绝对发数：日志 `effective=180, intended=180`）。
- **消毒包改成按它自己那一次给药计，并正确归给给予者。** RVA 0x1304950 的 `PlayerAgent.GiveDisinfection(PlayerAgent giverAgent, float amountRel)` **自己**构造 `pInfection { amount = -amountRel, mode = Add, effect = DisinfectionPack }` 并在**同一次调用**里调 `Dam_PlayerDamageBase.ModifyInfection(data, true, true)`（0x1616490：`Add` 把 `amount` 加到受者的 `Infection` 上再 `Mathf::Clamp01` 写回）。只有网络回调 `ReceiveModifyInfection`（0x1617900）用 `(data, false, true)`——本机自用、喂 bot、给队友都不经过它，所以上一条交付把这个回调当窗口的做法对这几种用法**根本不会产生样本**。现在在 give 这一层读同一受者 `Damage.Infection` 的前后：分母是 give 自己的 `amountRel`（不是被夹过的 `Set` 目标，也不是受者的全部感染），一次施用最多一条样本（同一调用抛异常就关闭、不留待领账），记在**给予者**行（`Record(scope.Giver, use, "disinfection")`）。2 秒配对、认领账本、`Set`/`Add` 报文解码全部删除；消毒站（另一个 effect，不走这个调用）、针剂、无凭证消息都进不来。受益者的弹药/工具/血包计数一动不动。
- **「消毒包顺带回血」这个假设撤回。** 那个方法体里只有 `ModifyInfection` 和音效，没有 `AddHealth`、没有治疗报文：原生没有「消毒时回血」的依据。1.19.74 因为这条假设把「消毒包产生的治疗」在开包窗口与治疗回调两侧都排除了，现在只作为**防御性 guard** 保留，不再有任何数字声称它发生过。
- **1.19.75 closure（复核）：一次消毒 give 的 scope 只在它自己的读都返回之后才发布。** `BeginDisinfection` 以前先把 scope 挂到本线程的括号上，再去读 `scope.Damage.Infection`、构造 application；这两步任一抛错，前缀 catch 到之后交给 finalizer 的是 `null`，那个 scope 就永远没人弹出——从那一刻起 `IsDisinfectionGive` 对该受者一直答「在一个消毒 give 里」，`CompleteHealth` 对 `Disinfection` 变更直接返回，**同一受者本局后续每一次治疗都不再进医疗效率**（`NoteHealthGive` 里也会被记成 excluded give）。现在「发布」是括号自己的最后一步（`DisinfectionBracket.Enter`：读在未发布状态下跑，读抛错就把刚 capture 的那一帧收回，异常照原样抛给前缀），finalizer 只弹这个 scope 自己那一帧（`Release` 只在该帧正位于栈顶时才弹），所以嵌套 give 关闭时恢复的正是外层那一帧、绝不会把外层清掉，也绝不会弹掉别人的 scope。**范围没变**：分母与「只在主机采样」一个字节未动，`GiveDisinfection` 的消毒扣量未动，协议/合并/评分/显示/其它格子未动；**普通玩家来源的治疗照旧计在给予者效率上**（1.19.74 就是这样，本版没有把它改成「只有被证实为血包的给予才记效率」），受益者的血包数与新的消毒样本仍不被针剂污染（针剂在开包窗口里只进 excluded/unbracketed 计数，消毒样本只由 `GiveDisinfection` 自己的前后读产生）。**验证**：新增 `tests\GTFOCombatPanel.Supply\DisinfectionBracketScenarios.cs`，把 `DisinfectionBracket.cs` 原样编译进测试工程并按生产顺序驱动——读抛错的 begin 不留下任何 scope、该受者随后的治疗仍被记录（一条样本、100%）、嵌套 give 成功/失败两种都保留外层、乱序与重复关闭都不弹别人的帧、无受者的 give 不为任何人作答；红/绿在隔离副本里逐个变异（发布提前到读之前、去掉「只在栈顶才弹」、把生产读挪到发布之后）三处全部先红后绿；`Verify.ps1` 另加静态接线门 `SUPPLY_DISINFECTION_SCOPE`（源码形状，与上面的行为测试分开标注）。
- **验证：** `pwsh scripts\Verify.ps1 -GTFO_DIR <Survival 档根>` 在该档自己的 BepInEx core／IL2CPP interop 上重编并跑完整回归（插件 Release 构建、ScoutHookSafety、EWC API 契约、smoke、ConfigWatcher、Supply、Scan，加上全部静态门，其中重写了 `SUPPLY_PLAN_UNITS`），最后一行 `VERIFY: PASS`。**本版 closure 复核用同一命令重跑**（Survival 档，输出到全新 scratch 目录）：`VERIFY: PASS`（smoke、ConfigWatcher、Supply、Scan 四套全绿，静态门全部 PASS，含新增的 `SUPPLY_DISINFECTION_SCOPE: PASS`；Supply 上一轮为 424 条，本轮多出的 31 条是新增的 `DisinfectionBracketScenarios` 以及在档运行的 interop 签名场景）。Supply 套里三条新的生产共用回归：`tests\GTFOCombatPanel.Supply\SupplyEfficiencyScenarios.cs` 用**生产规则**（`HealPlan`／`HealMeasurable`／`DisinfectionPlan`／`Removed`／`DisinfectionApplication`、`SupplyUse.AddChange`、`ImpactCounters.RecordSupply`）驱动 25 上限 × 0.2 = 5 点、实回 5 → 100%、实回 2.5 → 50%、非主机与读不到一律无样本、消毒的满额/部分/溢出/完全浪费 0%、一次施用只一条、抛异常不留待领账、无给予者/无受者/无读数不成样本、自用（给予者=受者）也出样本、给予者得效率而受者计数不变，以及三条 hook 的源码形状；`InteropSignatureScenarios.cs` 用该档自己的 `Mono.Cecil.dll` 读 `Modules-ASM/SNet_ASM` 的真实元数据，断言 `GiveDisinfection(PlayerAgent, Single)`、`Damage : Dam_PlayerDamageBase`、`Infection : Single`、`ModifyInfection(pInfection, Boolean, Boolean)`、`ReceiveModifyInfection(pInfection)`（签名不同、不可互换）、`ReceiveAddHealth(pAddHealthData)`、`pAddHealthData { SFloat16 health; pAgent source; }`、`SFloat16.Get(Single)`，以及 `pInfection` 没有 source 字段和 `Add=1`／`DisinfectionPack=1`／`DisinfectionStation=2`。红/绿：隔离副本里每次只改一处后只跑 `dotnet run --project tests\GTFOCombatPanel.Supply`，四处变异全部先红后绿（见 review 报告）。
- **构建产物：** `GTFOCombatPanel.dll`，程序集／文件版本 `1.19.75.0`，833536 字节，SHA-256 `382450A8F4BA4D41E6BA69E74015E17D03E76D029149D3B3A42A686C73CE6E7A`（同一输出目录原地重编后长度与 SHA-256 不变；本工程跨目录构建不确定，跨目录 hash 不作为一致性判据）。本版只做源码与构建供审查：未安装到任何档、未打包、未发布、未启停游戏。
- **范围与边界。** 只改补给效率的度量与消毒包的归属：显示、布局、显隐、评分公式、同步协议与包格式、合并、机器人已知零、用户配置都没有改动；结算存档与 v8 快照字段不变；弹药与工具两条补给路径、以及 1.19.73 起「远端血包消耗数」的证据链（`MedicalPackEvidence`）都原样保留。**未实机复核**：本轮没有进游戏，结论来自 1.19.74 的 Survival 主机日志、该档二进制的 RVA 方法体（`ReceiveAddHealth` 0x16172F0、`GiveDisinfection` 0x1304950、`ModifyInfection` 0x1616490、`ReceiveModifyInfection` 0x1617900）、该档 interop 的签名/结构，以及托管回归。**边界（都是保守方向）**：非主机不采医疗样本（那里原生不写，效率不可测）；本机自用、喂 bot、给队友的消毒由 give 自己的调用测得，而队友在自己机器上给自己消毒时本机既看不到 give 也看不到写，不采样；`GiveDisinfection` 抛异常的那一次不采样、也不留给下一包；消毒站、针剂、别的模组的感染与治疗都不成样本。

## 1.19.74

- **本机能证明的「零个血包」不再显示成 `?`。** 12/3 16:58 的 Survival 主机局（四席＝主机本人 +3 个机器人，**没有任何远端客机**）结算写作 Dauda 血包 2、Bishop 1（两行 `known=true`），而 Hackett 与主机自己那一行是 `88.9% / 1 / 0 / ?` 与 `25.0% / 2 / 0 / ?`：这两行的医疗包确实是 0，但 1.19.41 起「已知」这个位只在**真正写上过一次血包**的瞬间被置真，于是本机亲手开过每一个包、亲手数出 0 的行，也被印成了「不知道」。根因是那个位回答的是「这一行被记过血包吗」，而格子问的是「这个数字是不是完整的计数」。
- **现在由「覆盖」回答，而不是由猜测回答。** 新增 `MedicalCoverage`（纯规则 + 运行时事实）：一行的医疗包计数只有在**本机看到这一局里每一个开包窗口、窗口里每一次给血、以及写进该行的每一次记账**时才是完整的。判据逐条列在规则里，任何一条不成立就退回 `?`：①本机是主机；②本机在**整局**都是主机（房主迁移后，之前的开包发生在旧主机上，本机没看到，`?` 保留；同理，本机不是从关卡自己的 `Generating` 边缘起手的「半局」也不能为之前的开包作证，`?` 保留）；③名册里**没有别的机器的席位**（远端玩家在自己机器上开包，本机只看到治疗、看不到开包窗口，`MedicalPackEvidence` 对这类消耗是「尽力配对、两名以上候选直接放弃」，所以只要有一个远端席位，所有本机没记过的行都不再声称零；中途加入的席位会把该局剩下的时间都退回 `?`）；④两个开包入口与给血回调都在本机装上（缺 hook 不冒充确定零）；⑤本机自己的开包窗口里没有采到异常——读不到开包者的窗口、原生调用中途抛异常的窗口、把血给了别人名义的 give、窗口里读不到接收者或量的 give、本机写不进的行，各自都算丢。**没有任何开包窗口认领的直接治疗**（针剂、别的模组、消毒包之类的治疗）不在这个名单上：它只作诊断计数与日志（`PackApplyLedger.UnbracketedGives`），不算一个包，也不拒绝这一格。
- **只动这一格，而且只动 0。** 已被本机记过血包的行永远是已知（`SelfMedicalCredited`，覆盖刷新不会撤销它）；没有任何包的行照旧印占位符 `—`；正数照旧；弹药／工具分项、效率、评分、同步协议、合并、其它任何格子都没改。答案每帧重算（`PanelBehaviour.Update` 里紧跟远程血包账本的 flush、在 `ObserveState` 取快照之前），所以结算页和 HUD 读到的是同一个答案，一局中途失去覆盖也会把 `?` 放回去。诊断行只写一次：`medical-coverage-complete` 或 `medical-coverage-refused: refused=<第一条不成立的事实>`。结算存档里 `selfMedicalKnown` 现在会为「覆盖成立且本机没记过血包」的行写 `true`（与 `selfMedicalUses: 0` 一起表示数出来的零）；`SelfMedicalCredited` 是本机状态，不进存档、不进 v8 快照。
- **旧局证据不支持的地方没有被补造。** 那一局的日志是 once-per-key 的，两个 `pack application` 行只说明「有过一次 1 give 的开包」和「有过一次 0 give 的空开包」，**不能**据此断定哪几个包是机器人开的、也不能断定某次漏记的正数；本版只把「本机数出来的 0」从 `?` 改回 `0`，不给任何行加数。
- **验证：** `scripts\\Verify.ps1 -GTFO_DIR <该档自己的 BepInEx 根目录>` 在本机 Survival 档案上、用该档自己的 BepInEx core 与 IL2CPP interop 重编并跑完整回归，结果 `VERIFY: PASS`（ScoutHookSafety、EWC 事件与 API 契约、smoke、ConfigWatcher、Supply、Scan 四套全绿，加上新增的静态门 `MEDICAL_COVERAGE_ZERO: PASS`）。新的 Supply 场景 `tests\\GTFOCombatPanel.Supply\\MedicalCoverageScenarios.cs` 用**生产三件套**（`MedicalCoverage.Complete` → `ImpactCounters.SetMedicalCoverage` → `CombatStrings.SupplyCell`）先把 1.19.73 的那一格原样复现成 `88.9% / 1 / 0 / ?`，再要求在覆盖成立时变成 `88.9% / 1 / 0 / 0`（且 `selfMedicalUses` 仍为 0，不补造），并逐条断言十项判据各自的拒绝理由、撤销后 `?` 回来、已记过的行不被撤销、`InvalidBrackets`／`Skipped`／`MismatchedGives`／`UnbracketedGives` 四个账本计数。红/绿（同一命令 `dotnet run --project tests\\GTFOCombatPanel.Supply`，在独立副本里每次只改一处）：①把 `SetMedicalCoverage` 退回空实现（＝1.19.73 的行为）→ 红在「the same row under proven coverage prints the counted zero … 88.9% / 1 / 0 / ?」；②把 `facts.NoRemoteSeat` 从规则里去掉 → 红在「a seat from another machine …（refused=remote-seat）」；③把 `facts.WholeRun` 去掉 → 红在「a machine that became the host mid-run …（refused=host-migrated）」。恢复后全绿。构建产物 `bin\\Release\\GTFOCombatPanel-Test-1.19.74.dll`（程序集 1.19.74.0，818176 字节，SHA-256 `C45A7E82362C245B111F2FEA153FC70EE59310CC6AAAEA32462B73D7E7CC4C97`；同一输出目录原地重编后 hash 不变），未安装、未启停游戏、未改 profile、未打包、未发布。**边界**：日志是 once-per-key 的，两个 `pack application` 行不能证明是哪个席位开的包，也不能证明那一局是否存在过漏记的正数；本版只把本机数出来的零改回 `0`，正数一律没有补造。真实主机局的结算页 `?` → `0` 只能在实局里复核（`medical-coverage-complete` 出现即表示该局覆盖成立）。

## 1.19.73

- **主机终于能记到普通队友用掉的血包，凭据是那个包自己真实少掉的一次份数。** 以前一个血包只有「打开它的那台机器」上的原生调用（`ResourcePackFirstPerson.ApplyPack`／`ApplyPackBot` 外面的计数窗口）能作证，而没装本模组的队友是在他自己机器上开包的，主机永远看不到那道调用，于是那一行结算格印 `?`。**单凭治疗不能补这一格**：`ReceiveAddHealth` 是医疗包、别的模组给队友打的针剂（如 `SyringeForTeammates` 的 `syncedDamage.AddHealth(..., local)`）、消毒包、资源站回血共用的通道，1.19.41 就是把它当成包，一局记出 1319 个「血包」。现在的证据链是：从**该玩家自己的同步背包**（`PlayerBackpackManager.TryGetBackpack`）读出资源包槽里**游戏自己的包物品**（`BackpackItem.Instance` → `Gear.ResourcePackFirstPerson`），由 `m_packType`（`eResourceContainerSpawnType.Health`）确认它就是血包，由 `PlayerAmmoStorage.ResourcePackAmmo.BulletsInPack` 给出剩余份数；**同一件物品**的这个数真的减少，才算一次真实消耗（首读只建基线，补充、换包、读不到、掉得离谱一律只重设基线，计次不看收到回调的次数）。这一次消耗与**同一名施予者**的有效治疗配对，落在**收到并消耗**该包的那一行，一次开包对范围内多人各记 1 这一条**已撤销**：配对**不跨代**（换物品、换包类型、补充、读不到、掉幅无法解释一律断代，并丢弃还在等消耗的治疗——否则持工具包给 A 打针、随后换医疗包给 B，A 会被 B 的包记账），且一次消耗在候选集**闭合**时才判定（窗口到期、同一玩家下一次消耗，或每帧的轻量 flush ——后者保证「最后没有任何新回调」也会结算），只有**唯一一个**接收者才 +1；两名以上接收者判为冲突并放弃整次、宁可留 `?`，因为远程主机没有权威的「施予者—包—目标」三元组，一份远端血包与另一名接收者的治疗可以同时是「包给 B、针剂给 A」。重复回调不重记，超时的治疗不会被后面某次消耗补记。本机自己开的包、本机模拟的机器人开的包、以及本机开包窗口内的治疗都不会在这里重复记（仍然只由原生窗口记一次）；接收者那一行照旧必须本机有资格发布。施予者仍然只拿补给效率，协议、合并、评分、其它格子都没动。读取方式与已装 ForgeCore 的 `ForgeUI.TeammateGearReading.PackOf`／`ReadPackKind` 读队友装备卡用的是同一组原生接口。**closure 复核（同一交付号）再补最后一处**：治疗只有在本机已读到该玩家**可读且确为血包**的基线时才进入候选或等待——还没有基线、槽里是别的包型、读失败（含读取过程中抛异常）一律不排队、不打印候选命中、也不计 `unmatched`；物品的第一次读取不继承任何等待；这条路径**只在主机生效**，客机数字与 1.19.72 完全一致；每帧只在 `ObserveState` 之前 flush 一次（同帧第二次只会读到已被同一帧 `Reset` 清空的账本）。
- **验证：** `scripts\\Verify.ps1` 在本机 Survival 档案上用该档自己的 BepInEx core／IL2CPP interop 重编并跑完整回归（插件构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套测试、EWC API 契约门）。Supply 套用**生产事件管线**（`MedicalPackEvidence.Observe`／`NoteHeal`／`Unreadable`／`Settle` → `MedicalPackCredit.Apply` → `CreditSelfSupply`，不是规则的副本）驱动本次评审的反例：首读只建基线、真消耗才开候选集、**工具包槽 → 打针给 A → 换医疗包 → 开给 B（A 不记、B 记 1）**、读不到（采样与生产读失败两条入口）、补充、同一物品换包类型、掉幅过大一律断代并丢弃等待、一份消耗两名接收者结算为冲突（两行都留未知、`conflicts` 计数）、相邻两份真包各自不混回调、无后续回调时靠 flush 结算、治疗早于消耗与晚于消耗两种先后、等不到消耗就过期、只有治疗没有消耗一律 0、本机没有该行或该行已离座只计 skip；closure 复核新增**读失败 → 治疗 → 新医疗包首快照 → 该包扣 1（本机没看到治疗，或只治疗 B）→ 该治疗不被记账、行留 `?`**，以及「无基线」和「槽里是别的包型」两种都不制造等待、随后读到血包也不补付。另加静态接线断言（`ReceiveAmmoSync` 按名解析并在**具名 postfix 槽**注册、`Plugin.cs` 在 `PatchAll` 之后安装、规则文件里不出现任何治疗回调、治疗门与首读不继承的源码形状、远程通路的主机专属门、每帧只 flush 一次）。红/绿（同一命令 `dotnet run --project tests\\GTFOCombatPanel.Supply`，每次只改一处）：①把「唯一候选」退回一包多记、②把断代里的 `Waiting.Clear()` 去掉、③把 `Settle` 改成空实现 → 分别红在「两名接收者仍被写数」「针剂患者被新包记账」「无后续回调不结算」；closure 复核再加三处：④去掉「治疗必须落在一个可读血包基线之下」的门（连同首读基线不继承等待的兜底）→ 红在「A 被这个包的首次消耗记账」，⑤让读取过程抛异常时保留旧状态 → 红在「三处读失败没有统一断代」，⑥把每帧 flush 改回两次 → 红在「同帧重复 flush」（⑤⑥ 是静态源码形状断言：这两处代码绑定原生类型，无法在无 Unity 的 harness 里执行）。每次恢复后全绿（259 条场景断言；Survival 档案带 0Harmony 时 272 条）。本版未装机、未打包、未上传、未发布，也没有实机复核——结论来自 1.19.72 的 Survival 主机日志（`pack application contract resolved=4/4` 与 `heal-without-application` 同时出现、`supply utilization: medical` 在测却没有包）与托管回归。

## 1.19.72

- 即使弹药包与工具包分项能对上总数，缺乏血包计数证据的零值也显示为 `?`。已确认和已收到的正数照常显示；不把资源站回血或普通治疗当成血包。
- 扫描诊断区分已测次数和行内估算，不再把估算标为实测；扫描计数及结算显示规则不变。

## 1.19.71

- 默认结算看板的高度范围与字号由分辨率统一决定，不因房主、客机、成功、失败或原生文字覆盖而挪动、缩字或拒画。统计与评分不变。

## 1.19.70

> 交付号：扫描次数修复 + 版本载体同步（`PluginInfo` 的程序集／文件版本、Loader 行、结算存档 `version` 字段、manifest、README 当前状态）。1.19.69 一节的说明原样保留，本号没有改写任何既有条目。

- **进入关卡时已经在冷却中的扫描器不再被记成 1 次扫描。** 1.19.69 的 Test 实机记录里，`ReadyToStartLevel -> InLevel` 之后第一帧就打印 `scan probe: "Brav0" tagging=False, detected=7, taggable=4`，紧接 `scan cooldown observed; activations=1, completions=0, repeats=0, unusable=0; first marks=0`（`LogOutput.log:24506, 24509-24510`；同目录 freeze-archive 的 r5 结算同样是 1/0/0，r4 同症状），而这一局真人没有扫过任何东西。根因在 `ScannerCooldownLedger`：它从 `_lastStart = NaN` 起步，第一次读到的 `m_recharging=true` 冷却没有任何可比对象，于是被当成一次「新开始」。现在**未见过的活动冷却先作基线、不计次**；只有相对已建立的基线成立的新原生开始才记一次——严格更晚的 `m_rechargeStartTime`，或在第一个已计次之前**先读到 idle** 之后出现的开始；同一个 start 重复、更早的 start、`m_recharging` 中途复位后回到同一个 start 都不重计；读不到的样本仍然是「未知」（不是 0，也不能冒充 idle）；首次 busy 但 start 读不到、随后同一次 busy 把 start 读回来的情形仍按基线处理、不当新扫描；而 `idle -> 新的原生冷却` 这条正常初次真扫的路径照旧计 1。真扫会一直累计（包括只扫队里已有标记的敌人：这条规则不看标记数，首次标记数不能成为扫描数的上限），机器人自身 action start 与远端「读不到冷却」的行为完全未变。
- **其余一个字节未动。** 显示／投影、布局、显隐、计分公式、同步与线协议、机器人估算与远端行数据、用户配置都没有改动；本号的源码差异只有 `ScannerCooldown.cs` 的这一条纯数值规则（外加无 Unity 测试与版本载体）。
- **验证：** `scripts\Verify.ps1` 在本机 Test 档上跑了一遍（该档自己的 BepInEx core／IL2CPP interop，构建产物写到本轮独立 scratch 目录）；`GTFOCombatPanel.Scan` 新增无 Unity 的生产 `ScanSession` 回放（新局首次 busy→0 且两列标记 0、idle→新 start=1、同 start／无数据／复位不重计、首次 busy 读不到 start 后读回不计、只扫重复敌人的真扫照计、bot 与远端行不变），并把旧的「首次 busy 即一次扫描」期望按新契约精确改掉；隔离副本里把规则退回 1.19.69 的写法后新用例即红。本版只做源码与构建供审查：未安装、未启停游戏、未打包、未发布。

## 1.19.69

> 交付号：在已 review 通过的 1.19.68 源码之上只递增补丁号并同步版本载体（`PluginInfo` 的程序集／文件版本、Loader 行、结算存档 `version` 字段、manifest、README 当前状态）。1.19.68 一节的实现说明原样保留，本号没有改写任何既有条目，也没有任何新的源码逻辑改动。

- **本号的实改是把「主机成功页 2K 屏脚」修复装到本机各档。** 2560x1440 主机成功页上，条带的脚只由窗口自己的下沿给出时，第一处放置已经把 2px 外伸吃到窗口边缘，而刷新后的候选仍按通用 2px 外伸判断、比之后闸门所用的同一条边缘（`Screen.height - 8`）多出 2px，于是每次重画都判成「放不下」，板子停在旧位置（实测 `boardBottom=1434` 对 `heldStripBottom=1432`，日志 7224-7225）。现在 `ResultVisibility.cs` 的 `ResultBoardHold.TryPlace` 多一个 `screenEdgeCeiling` 上限：给了它，板底不越过窗口自己的屏脚，且**无条件**按屏脚收，不依赖条带的脚读到哪个值（review F1 修的就是「只在脚已到/已过边缘时才收」那个更弱的版本）；`ResultsDisplay.cs` 只在**成功页且非客机**的两处放置传这个上限。客机页、失败页、以及条带落在实测按钮／实测页面元素上的情形，判据与算术完全没变。
- **其余一个字节未动。** 布局、显隐、F8 强制路径、闸门判据、计分公式、统计口径、协议、配置项与翻译都没有改动；每档构建产物与本号之前的已装 1.19.68 DLL 的差异只有这层屏脚上限与程序集／文件版本。
- **验证：** `scripts\Verify.ps1` 在本机 Test 档上跑了一遍（插件 Release 构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套测试、EWC API 契约门、静态接线门），最终一行 `VERIFY: PASS`；六个已装档各自用该档自己的 BepInEx core／IL2CPP interop 单独 Release 重编并跑 ScoutHookSafety 引用检查，逐档 0 失败。装机的每个 DLL 都由该档自己的 core／interop 产出，并按档回读程序集／文件版本（1.19.69.0）、长度与完整 SHA-256。本版只做了本地各档安装：未打包、未上传、未发布，也未启停游戏、未实机观察（屏脚修复的屏幕效果本轮仍未在游戏里看过）。

## 1.19.68

> 交付号：在已 review 通过的 1.19.67 源码之上只递增补丁号并同步版本载体（`PluginInfo` 的程序集／文件版本、Loader 行、结算存档 `version` 字段、manifest、README 当前状态）。1.19.67 一节的实现说明原样保留，本号没有改写任何既有条目。

- **只改评分文案的 `全能中坚` 一句。** 那句原写「综合评分全队第一，无单项领先」，而它就印在同一块板上：四人的记录里有人只救起 1 名队友却因评分下限 2 拿不到救援分，最终两人同分、谁也没有独占任何一行，句子却把其中一人说成「全队第一」。现在只陈述句子本身的意思——综合评分最高、没有拿到任何单项第一——唯一第一和完全同分都为真。改动只在 `Localization.cs`／`ScoringSettings.cs`／`defaults/scoring.json` 的这句与它的说明（中英双语），以及随行的回归用例。
- **结算渲染一个字节未动。** `ResultsDisplay`、`ResultBoardHold`、`PanelBehaviour`（含客机适配）、`ImpactBoard`／`ImpactMetrics` 的计分与统计代码本号没有任何改动：主机与客机的布局、显隐、F8 强制路径、闸门判据、计分公式与统计口径都由构建产物的归一化反编译比对证明与 1.19.67 已装 DLL 相同，差异只有这些文案常量、内嵌默认配置的版本标识与程序集版本。
- **验证：** `scripts\Verify.ps1` 在本机 Test 档上跑了一遍（插件 Release 构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套测试、EWC API 契约门、静态接线门），最终一行 `VERIFY: PASS`；其余每个已装档都按该档自己的 BepInEx core／IL2CPP interop 单独 Release 重编并跑 ScoutHookSafety 引用检查，逐档 0 失败。装机的每个 DLL 都由该档自己的 core／interop 产出并按档回读程序集／文件版本（1.19.68.0）、长度与完整 SHA-256。本版只做了本地各档安装，未打包、未上传、未发布，也未启停游戏。

## 1.19.67

> 交付号：在已 review 通过的 1.19.66 源码之上只递增补丁号并同步版本载体（`PluginInfo` 的程序集／文件版本、Loader 行、结算存档 `version` 字段、manifest、README 当前状态）。1.19.66 一节的实现说明原样保留，本号没有改写任何既有条目。

- **主机失败页的结算板不再被自己挤出可用条带。** 那一页把板放进条带时用的是通用 `BoardSlack=2`，而条带底本身已经是「原生按钮顶 − 净空」；最后一道放行闸门只容忍 `+0.5`，于是板底比闸门高 1.5px，交付前抓到的 2560x1440 实机日志里是 49 次拒收、0 次绘制。现在主机失败页在三个生产放置点（首放、站立板重拟合、首测落位）改用 `ResultBoardHold.PlacementSlack(hostFailure, slack)`：主机失败页取 0，板底等于页面自己测到的条带底；成功页与客机失败页仍用原来的 2px，客机 `MoveStandingFailureBoard`、固定布局、F8 强制路径、迟到控件保护与闸门判据本身一个字符未改。
- **补充的回归把这条规则钉住。** 新增 `HostFailurePlacementSlackScenarios`：用生产函数复现旧几何（`TryPlace(..., 2f)` 板底 1124.667 → `ResultHostFailureBand.Allows` 为假）、新几何（0 slack → 1122.667 → 真），并钉住条带／按钮顶同步漂移、迟到按钮仍然拒收、闸门容差未被放宽、客机路径仍用裸 `BoardSlack`、三处接线各出现一次。
- **验证：** 完整的 `scripts\Verify.ps1` 在本机 Test 档上跑了一遍（插件 Release 构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套全绿、EWC API 契约门跳过（该档未装 EWC）、12 项静态接线门），最终一行 `VERIFY: PASS`；其余每个已装档都按该档自己的 BepInEx core／IL2CPP interop 单独 Release 重编并跑 ScoutHookSafety 引用检查，逐档 0 失败。装机的每个 DLL 都是该档自己的 core／interop 产出的那一份，装完按档回读程序集／文件版本（1.19.67.0）、长度（792064）与完整 SHA-256，与该档构建记录一一相等。本版只做了本地已装档的安装，未打包、未上传、未发布，也未启停游戏。

## 1.19.66

> 1.19.65 是同一轮被 review 拦下的源码（余额只降不升，会把「旧 20 估满、实际 20→13」里的 7 丢掉并锁住余下的 13）。本号是那份源码的交付载体：规则补上了「可归属实测撤回未被证实的估算」，并补了客机伤害入口对未决 spawn 的消费。**未打包、未上传、未发布**，也没有实机日志。

- **客机自己打出的有效敌伤，改成一整只敌怪共用一份「余血余额」。** 主机没回应本包协议时，本机看不到自己这一击的结果（实机日志那行是 `healthBefore=20.0 / healthAfter=20.0 / dam=4.3`，只是一次有界采样，不是单笔 34）。以前 `NoteLocalOutgoing` 每一笔只按**被打中那条肢体**当时的血量封顶，EWC 成对事件的残差更是没有上限，于是同一只怪被霰弹连打五颗、每颗携带 6.8（理论 34）时能记到 34。现在新增 `EnemyHealthBudget`：**一只敌怪实例一份余额**（`Dam_EnemyDamageBase`，这只怪所有肢体共用的那个对象），所有肢体、所有武器都从这一份里支出。
- **四种情形按同一套规则算：** 25/30 血被 30 打死只记 **25**（不读 HealthMax、不按单肢体、不做理论溢出）；同一次调用里真掉 7 就记 **7**（实测血差优先于武器携带值）；20 血挨理论 34 只记 **20**；同步从 25 掉到 18（已包含前面那 7）之后，下一笔最多记 **18**，不是 `18 - 7 = 11`。
- **估错了能撤回：只有「这一击前后血量真的变了」才算证据。** 旧 20 被估满成 20、随后同一只怪真的从 20 掉到 13 时，本机会把那笔**未被这次读数证实的 20 撤回**（总伤害、武器分项、Scout 分项同时回退），只记下真实的 **7**，并把余下的 **13** 留给后续——不再是「7 丢掉、13 锁住」。撤回只针对**估算**：本机自己在一次调用里量到的血差是确证值，永不撤回；也不会把「别人打掉的」或「落后/更高的旧快照」当成校正依据——没有归属的血量变化只把余额对齐，既不记账也不撤账。
- **账怎么对齐：** 读到的血量比本机预测的余额低，说明有别的东西（队友、DOT、主机记账）消耗了它——余额**跟着下调但不记账**，同一事件不会被扣两次，也不把别人打的血算到本机头上；读到的血量不低于余额（落后或更高的旧快照）既不返还额度、也不撤回记录。血量为 0 或读数是坏数 → 关池，尸体不再记账；不同敌人各自一份；同一指针换了占用者、或敌人本身 `Setup` 重新生成 → 重开。没有证据的「复活重开池」**没有**加，也没有新增任何原生 Hook。
- **客机伤害入口先结清未决的 spawn。** 敌人 `Setup` 那一刻若还读不到它的伤害基类，那条 spawn 会一直挂着；现在客机侧的两个伤害入口（本机自打、EWC 成对事件）在碰到这把指针之前先把它消费掉，所以复用同一伤害/归属指针的新敌人不会继承上一个占用者的已花余额、死亡范围与原生残差。同一个 spawn 只会被消费一次（第二次调用什么都不做）。
- **EWC 的爆炸／破片／燃烧成对事件走同一份余额。** 客机侧原来只用「实际血差残差」记账、没有上限；现在这份残差也只是从同一只怪的余额里支出，DOT + 爆炸 + 子弹打在同一只怪上不会再超过它本来能掉的血；成对事件自己的前后血差同时是允许校正的依据。主机侧分支一个字节没动（那里残差是测量值），`DamageCreditLedger` 仍然只管「同一事件别记两次」；`EwcBridge.cs` 仍在 `#if EWC_PRESENT` 之外（本包不定义该符号），所以那条 `NoteEwcDamage` 入口在交付构建里依旧不可达，不会与成对事件重复记账。
- **没动的部分：** 主机权威、合并与「观测优先于估算」、命中／弱点／击杀／评分公式、协议与包格式、配置项、其他模组路径、局内 HUD 与结算板布局全部保持原样。
- **估算限制（照实写）：** 没有主机权威时，「别人的伤害」「同步变化」和「本机低估」在观测上是同一件事，所以它们只做余额对齐，永不记账、也永不撤回；能撤回的只有本机自己估算过、且被同一只怪的实测读数否定的那部分。撤回会把已经显示过的数字改小（20 → 7），这是有意的：宁可事后订正，也不把不存在的血算成击杀与评分。实机只留下一条 `before=20 after=20 dam=4.3` 的有界采样，没有单笔 34 的现场记录。
- **验证：** `scripts\Verify.ps1` 在本机 Survival 档案上用该档自己的 BepInEx core／IL2CPP interop 重编并跑完整回归（插件构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套测试、EWC API 契约门，以及本轮新增的接线门）；smoke 新增 1.19.66 的回归场景（旧 20 估满 → 实测 20→13 撤回 20、只记 7、余 13；EWC residual 由 `DamageObservation.Uncredited` 生成并与原生记账混跑；未决 spawn 只消费一次）。把撤回关掉（`WithdrawUnsupported` 直接返回 0）时这些回归会红。本版未装机、未打包、未上传、未发布，也未启停游戏。

## 1.19.64

- **每名拿扫描仪的玩家，扫描格三项都写全了。** 以前「累计标记」和「首次标记」数字一样时，累计那一格会被整段省掉——看板上 Dauda 那一行就只剩「扫描 N 次 / 首次 N 只」。现在不管两个数是否相等、是否为 0，都写成三项：中文 `扫描 2 次 / 首次 7 只 / 累计 7 只`，英文 `scan 2x / first 7 / cumulative 7`；可信的 0 就是 0（`扫描 0 次 / 首次 0 只 / 累计 0 只`），不会因为「是 0」被吞掉。看板中英文与结算归档读的是同一份格子文本，所以文件和屏幕上一致。
- **真没量到的格子写带标签的占位，不再折成一个 `扫描 —`。** 一台机器对这一行完全没有证据时，三项各留自己的占位（`扫描 — 次 / 首次 — 只 / 累计 — 只`），你能看出缺的是哪一项，而不是整格只剩一个破折号。
- **同一个枪位里用过好几把枪时，看板会告诉你还有别的。** 结算表每个枪位只画一行，所以一局里在同一个位子上换过枪（本机 Survival r3 的副武器位实际开过 `收束器霰弹枪`、`HEL步枪`、`战斗霰弹枪`）时，以前屏幕上只出现其中一把，另外几把的伤害只体现在「总伤害」里，看不见、也不知道有。现在那种情况下枪名后面会加一句 `（另有 2 把）` / ` (+2 more)`，并且**结算归档**里给这个位子的每一把实测武器各写一条自己的记录（`weapons` 块，含 `shown` 标出表上画的是哪一把；没观测到的数字写 `null` 而不是 0，伤害与命中率的估算各带自己的标志）。数字一个都没有被改：格子里的伤害还是表上那把枪自己的，总伤害/占比、评分、称号、协议全部照旧；**没有**把差额反推给某一把枪，也没有把几把枪加成一个数。只有一个位子只放一把枪的常见情况，名字和归档逐字符不变。
- **扫描对比日志把两个数分开写。** 那条 `[DIAG] scan rounds (host estimate vs measured)` 以前用 `marks=` 写的是「首次标记」的数，读起来像累计总数；现在写成 `firstMarks=…; cumulativeMarks=…`，两个数各自标明，数值本身和估算口径都没变。
- **没动的部分：** 主机为「没装模组的远端真人」估算的扫描批次照旧填在「扫描 次」这一格，写法不变（不加 `~`／约／（估算），也不再另列「轮次」）；已有的 `~` 估算标记、评分与称号文案模板、局内 HUD、协议与包格式、标记记账与权重、非扫描仪的工具格全部保持原样；远端玩家的数字仍只在主机侧旁算，不进协议。
- **验证：** `scripts\Verify.ps1` 在本机 Survival 档案上用该档自己的 BepInEx core／IL2CPP interop 重编并跑完整回归（插件构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套测试、EWC API 契约门）。本版未装机、未打包、未上传、未发布，也未启停游戏。

## 1.19.63

- **交付号（本轮只改版本载体，不改实现）。** 1.19.62 是已 review 并修复的源码——那一轮的最终验收签名是 `CombatTracker` 的 `Spawns.Begin` 带 `Generating`、`CreditBotScan` 先 `Drain`、`ResultSettlementChrome` 的 `figureRight` 扣掉预留的 key hint，验收候选 DLL 的 SHA-256 为 `F04202D8B1380B9847BC2686CEBF681E21E79F064389D3585C7901450E5BA0EB`。为了让交付构建能和对过的构建区分开，本轮只把 `PluginInfo`（程序集版本、文件版本）/Loader 行/存档 `version` 字段/manifest/README 同步为 **1.19.63**，实现、评分权重、协议与包格式、配置、布局与测试逻辑均未改动；1.19.62 的 DLL 与 scratch 中间物保留，未删未改。
- **验证：** `scripts\Verify.ps1` 在本机 Survival 档案上用该档自己的 BepInEx core／IL2CPP interop 重编并跑完整回归（插件构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套测试、EWC API 契约门），逐项 `VERIFY: PASS`。本版未装机、未打包、未上传、未发布，也未启停游戏。

## 1.19.62

- **主机那一行「扫描次数」不再对没装模组的远端真人显示 `—`。** 客机那一行没有可读的扫描仪冷却，主机看板上一直是 `—`。现在按这名玩家**已确认的原生标记批次**估算，并把这个数**直接填进原来那个位置**：中文 `扫描 2 次`、英文 `scan 2x`，与实测一格同形——不加 `~`、不加「约」、不写「（估算）」，也不再另列「轮次」或同时保留「扫描 — 次」。真实读数优先：持有者自己读到的冷却（含已知的 0）或该玩家自报的正数一律覆盖它，即使更小；没有任何证据的行仍是 `—`；本机不再是房主时不显示上一个房主算出的旧值。其余扫描格（本人实测、bot 的 `~扫描 N 次`、只有标记没有读数的行）逐字符未变。
- **第二次扫描只标到老怪，也算一次。** 一批的判据是**时间**而不是「标到了新怪」：一批确认的收包时间离上一批超过 2.0 s 就开下一批。所以「标到的全是小队已知的敌人、首次标记和可见累计都没涨」仍然算一次真实扫描；标记总数与首次/累计增量都不参与这个判断。雷达刷新、会话拒绝的标记不计数。

## 1.19.61

- **客机结算页的板不再压住「正在等待厅主」那行字。** 客机的失败页上，主机那边「返回大厅」按钮的位置换成了一行等待提示；以前模组量的是另一个更靠下的框，于是板盖在提示上，而且每次重画都被自己的检查判成「压住页脚」，只能按 F8 看到一帧。现在板以上面两样东西里更靠上的那一个为准——这个页面上「返回大厅」按钮自己摆放的位置，和那行提示真正画出来的字形；两样都量不到就保留原版页面、过一会儿再量，不再拿屏幕底边或别的控件凑一条边界，F8 也不会。主机页、成功页、固定布局与评分没有变。

## 1.19.60

- **局内 HUD 不会再多出两个「空白队友」。** 上一版里，如果队里有人没装本模组，你中途给他贴一个医疗包，他就会突然出现在你的局内表里：武器全是「—」、击杀全是 0、连名字都没有——因为「收到过你的补给」被当成了「有统计」。现在表里只会出现三类行：你自己、本局真的把数据发给你的队友、以及主机测到的座位（bot 也算）。谁在名单里、握手成没成功、你给他贴过几个包、数字是不是全 0、行上有没有名字，都不再决定这一行出不出现。你贴出去的包本身照旧记在对方名下，晚到的可信数据会正常合上去；真实的 0 还是 0，读不到的仍然是「—」或「?」。
- **客机结算页的表格不再「先大后小跳一下」。** 客机页原先在揭示动画还没画完时就先摆一版表（626 px 条带、12 px 字），动画停下后条带只剩 534 px，于是同一张表被重排成 10 px 字、整体下移 123 px。现在客机页要等这一页自己的揭示动画给出答复（或这一页根本没有揭示动画，且它的几何已经连续两次量到同一个值）并且下界真的是页面上量到的控件，才落第一版表——首版就是终版，不会再自动缩一次。没有加任何「帧数」「预算」或「字号上限」，主机页、固定模式、F8、滚轮、原版回退与迟到控件保护都没有变。
- **客机失败页的板不再压住「任务失败」标题。** 客机失败页的上界原来是一个固定的窗口留边（1440p 上 32 px），而同一张页面的兜底路径用的是标题实测底边（488.33 px）——同一页两个说法，严格路径那张表底对齐墙、向上生长，于是会盖住标题的下半截 40~90 px。现在两条路径都从「活着的任务失败标题底边」出发，更靠下、真实存在的交互控件仍会继续收紧，页面下沿只做封顶。代价是客机失败页的条带变短、字号随之变小，和主机页从此一致。
- **结算 JSON：每名玩家只有一个「补给效率 / 弹药包 / 工具包 / 血包」键。** 以前同一个格子会再写一遍旧的三格键（`补给效率 / 本人 / 弹药`，英文 `Supply efficiency / self / ammo`），它的第 2 格是「本人总次数」，和新格第 2 格「弹药包」不是同一个量，读文件的人无从分辨该按哪种形状解读。旧键已从新写的文件里移除，**你之前用旧键写的脚本请改读 `counters`**：总数是 `counters.selfSupplyUses`，拆分是 `counters.selfAmmoUses` / `selfToolUses` / `selfMedicalUses`，旁边还有 `selfSupplyKindsKnown` / `selfMedicalKnown` 两个「是否真的测到」的标志——和旧键引用的是同一份测量，只是以数字而不是文案给出。已经存在的旧文件不会被改写，旧键在**历史文件**里照旧在。
- **验证：** 本版只做上述定点修正，未改协议、握手、收包门、评分权重与配置。`scripts\Verify.ps1` 在本机 Survival 档案上用该档自己的 BepInEx core／IL2CPP interop 重编并跑完整回归（插件构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套测试、EWC API 契约门），逐项 `VERIFY: PASS`。**本版未装机、未打包、未上传、未发布，也未做任何实机复核**——上面的数字都来自日志/归档与托管测试，不是实机截图。

## 1.19.59

- **交付号（本轮只改版本载体，不改实现）。** 1.19.58 的独立 review 五项定点修正（`ResultVanillaHold` 的移动半边改为「第一次真正移动时才捕获、且幂等」；视觉半边在类型上不持有任何 raycast/interactable，块里长出控件就 `GiveBack`；只回滚真正被取走/改写的状态，视觉半边不再记录也不写 `active`，且不 `AddComponent`；已取走的块不重复测量，但每帧仍问一次 `HasButton`；`ResultPointerFrameCache` 每帧只采样一次指针，`PollWheel` 在 `WheelApplies` 之前 `EnsurePointer`）此前已经写进源码，版本号却仍停在 **1.19.58**，导致「已审构建」与「交付构建」无法区分。本轮只把 `PluginInfo`/程序集版本/文件版本/Loader 行/存档 `version` 字段/manifest/README 同步为 **1.19.59**，实现、评分、协议、配置、布局与测试逻辑均未改动；1.19.58 的 DLL 与 scratch 中间物保留，未删未改。
- **验证：** `scripts\\Verify.ps1` 在本机每一个已安装档位上用该档自己的 BepInEx core／IL2CPP interop 隔离重编并跑完整回归（插件构建、ScoutHookSafety 引用检查、smoke／ConfigWatcher／Supply／Scan 四套测试、EWC API 契约门），逐档 `VERIFY: PASS`；未安装、未打包、未上传、未启停游戏。

## 1.19.58

- **A（review）：混合根的分支再问一次「下面有没有注册控件」。** 1.19.57 的 `HideSafeBranches` 只用 `CarriesAction(node, page, succeeded)` 拒绝分支，而那个问题问的是**这个节点本身**是不是动作；于是「自身是带 Renderer 的贴图、子孙里挂着已注册 `CM_Item`」的分支会被判成可证视觉并被移走——正好是玩家要按的那个控件的载体。现在在它旁边并列第二个独立问题 `LiveActionIn(node, page)`（子树里有没有页面注册表里的条目），注册表或子树读不出来时答 **true**（保守：读不到就只能原地不动）。两问都在 `Hidden.TryGetValue` 记录**之前**、更在移动/关闭之前。
- **测试。** `Release11957Scenarios` 的 `HideSafeBranches` 顺序断言扩到 `SharedOrRoot → CarriesAction → LiveActionIn → InsideDecorationBlock → ProvenVisual → 记录 → 移动/关闭`，并新增「装饰分支挂着注册孙节点 vs 未注册的可证视觉兄弟」两个用例（用生产的 `ResultVanillaClassify.Of`/`Hideable`/`ResultVanillaHidePolicy.IsLiveAction` 回答）与 `LiveActionIn` 的不可读保守性断言；未跳过任何既有断言。
- **回归：** 版本号 `PluginInfo`/程序集/文件版本/Loader 行/存档 `version`/manifest/README 同步 **1.19.58**（1.19.57 的 DLL 与 scratch 中间物保留，未删未改）；`scripts\Verify.ps1` 在 Test 与 Survival 两个档案上分别执行，未安装、未打包、未上传。评分、表格、HUD、固定布局、客机失败几何均未改动。

## 1.19.57

- **A（review 1）：装饰块的「是同一个节点」比较终于可能为真。** 1.19.56 的 `InsideDecorationBlock` 沿祖先链走，拿每一层 `transform.TryCast<Component>()` 的指针直接和 `m_artifactInfo_text`／`m_ArtifactInventoryDisplay` 等原生字段比——同一 GameObject 上的文字组件、显示组件与 Transform 是三个不同的原生对象，这个比较**永远**为假，于是没有任何节点被判为「在装饰块里」，分类器的 `Visual` 分支形同不存在。现在 `SameNode` 把双方对齐到同一个锚点：先比 `transform.Pointer`，再比 `gameObject.Pointer`；块身份不再读 `_page`／`_succeeded` 缓存（`ResetPlacement` 会在扫描与隐藏的同一帧把它清空），而是由调用方把**活页面**传进来，扫描用页面自己的类型判成功/失败页。哪一块算装饰还由玩家三个开关决定（新增 `ResultVanillaBlockPolicy.IsDecoration`）：只有本模组**真要移走**的块才是装饰块；玩家要求可见的块（`ShowSuccessArtifacts`／`ShowSuccessPlayerReports` 打开、`HideVanillaFailBlocks` 关闭）留在分类器之外，保持 1.19.54 的 fail-safe（其 `active` 的 `CM_Item` 仍是墙），板子绕开玩家要看的东西。绘制路径取页面也改成 `LivePage`（`_page` 为空时回落到活着的成功/失败页），F8 关闭后照旧不画。
- **A（review 2）：分类与计划的四个顺序错误。** `Registered` 现在**优先**于 `ContainerRoot`／`VisualOnly`（注册是页面自己的话，外观只是它长什么样）；装饰块内既不是根本身、又不真的渲染东西的节点判 `Unknown`（是墙、永不隐藏），`Unknown` 的根本身**不再**返回 `WholeBlock`（1.19.56 会把这样一块整块移走）；`HasButton` 含子孙，所以计划改由 `RootKindOf` 只问**根本身**的 Button／注册／渲染，混合根因此回到 `SafeBranches` 而不是整棵 `Nothing`；`RegisteredInPage` 的注册表读不出来（`m_allItems == null`）现在答**已注册**——1.19.56 在这里返回 false，与它自己上一行的注释相反，等于把一整块「读不到的控件」判成可隐藏。混合根只移走可证的三类分支：在页面已声明的块内（`InsideDecorationBlock`，同级图标不会再被误认）、不含任何可派发/可拿指针的动作（`CarriesAction`）、且子树里真有渲染物（`ProvenVisual`）——按钮本体与可能迟到的按钮都不动，位置与 active 在移动前记录，`RestoreHidden` 原样放回。
- **D（早板，review 3）：同一页的早板不再被每次 retry 清掉。** `Refresh` 过去对同一页的每一次 retry 都先 `ResetPlacement()` + `RestoreHidden()`，把正在显示的 `_grid`／`_content`／`_placed` 与滚轮用的 plate 一起清空：页面一直拿不出成熟板需要的真实信息时，表在 retry 节奏上反复消失再重画，任何一次重测被拒就只剩原版页。现在 `ResultEarlyBoardPolicy.KeepsStanding`（生产函数，`EarlyBoardStanding` 读页面自己的对象）判定「早板仍站在**同一页**上、本帧还没有成熟信息」时**不清、不 restore**；测量仍在同一节奏上跑，成熟时由同一次 `Fit` 一次性覆盖并清 `_earlyBoard`，日志每页一行 `early-board-kept` 说明为什么保留。换了页面（同一页对象被下一局复用，按落位记录的指针判）照旧从头开始；F8/开关关闭时照旧立即不画并复位。
- **测试（review 4）：** 1.19.55/1.19.43 里针对 `CarriesAction` 旧顺序的过时断言改为断言**新版有效 guard 顺序**（`SharedOrRoot` → `PlanOfBlock`/`HideSafeBranches` → 移动/关闭），未跳过任何断言；新增 `Release11957Scenarios`：不同 Transform/Component 指针的同一节点相等、不同节点不等（`SameNode` 的规则由源码级断言守住），`IsDecoration` 的三开关矩阵，`Of`/`PlanForBlock` 的顺序（Registered 优先、Unknown 不是 WholeBlock、混合根是 SafeBranches），`RegisteredInPage` 不可读注册表答已注册，`KeepsStanding` 的同页/换页/无内容矩阵，以及 `Refresh` 的保留路径与绘制路径的接线检查。
- **回归：** 版本号 `PluginInfo`/程序集/文件版本/Loader 行/存档 `version`/manifest/README 同步 **1.19.57**（1.19.55、1.19.56 的 DLL 与中间物保留在 scratch，未删未改）；验证由 `scripts\Verify.ps1` 在 Test 与 Survival 两个档案上分别执行，未安装、未打包、未上传。评分权重与公式、表格行列与内容、局内 HUD、固定布局、客机失败页固定几何与可信墙均未改动。

## 1.19.56

- **C（review 2/3/10）：坐标换算回到 1.19.54 的「只翻 Y」。** `Camera.WorldToScreenPoint` 答的本来就是**窗口像素**（左下原点、含 `pixelRect` 偏移），1.19.55 又按 `pixelWidth/Screen.width` + `pixelRect.x/y` 换了一次，等于把已经是窗口点的投影再搬一遍。现在 `ResultPointerViewport.TryWindow` 只做 `y = Screen.height - y`，视口矩形不再参与算术；`space=direct`（相机渲染整窗或 Overlay）与 `space=unproven`（RT / 元数据读失败）只决定**能证明多少**：不可证明时仍按 1.19.54 的翻转回答并把 `unproven` 写进日志，不再把整页矩形判成不可测（那会让扫描丢掉页面自己的控件）。
- **A（review 1/4/5/11）：扫描与隐藏共用同一个分类器。** 新增 `ResultVanillaClassify`/`VanillaNodeFacts`：`Action`（子树里有 `UnityEngine.UI.Button`，或 `CM_Item` 在 `m_allItems` 里被页面派发）→ 永远保护、永远是墙；`Visual`（Renderer/CanvasRenderer 且子树无 Button）→ 在**本页已知的装饰块**里可隐藏、且不算墙；`Unknown` → 是墙、不隐藏（fail-safe）。装饰块按原生字段认（成功页 `m_ArtifactInventoryDisplay`/`m_artifactInfo_text`/`m_checkpointUsage`/`m_playerReports[]`/`m_playerReportAligns[]`，失败页同名前两个），不看文字、不看坐标、不看中文。`AddControl` 因此不再把装饰当墙（不再出现「扫描把该藏的东西当墙 → 板永不画」的固定点），`Hide` 用 `PlanOfBlock`（`ResultVanillaClassify.PlanForBlock`）决定：整块无动作→照旧整块让位；混合→只让位不带动作的分支；根本身是控件→原地不动。`active` 单独不再等于按钮，所以 `artifact summary` 这类「根本身是文字/贴图」的块终于能被玩家的开关藏掉。
- **B/失败页（review 7/8/9）：标题间距只加一次；重测不丢滚动。** 失败页带顶的锚点改为「屏幕留边与活着的任务失败标题底边中更深者」，`MessageGap` 不再在这里加（`ResultsBounds.TryResolve` 自己加本页 clearance）——1.19.55 的 `350 + 16 + clearance` 双扣在首次落位/F8/fallback 三条路径上都不会再出现；客机分支与「等待文字」稳定下界一字未动。`ResetPlacement` 现在**先**捕获旧 page 与旧行数再清缓存，`sameScrollPage` 才可能为真，同一页的重测保留玩家滚动位置与版式（此前 `_page` 已置空，`sameScrollPage` 恒 false，每次重测都跳回表头）。
- **D（review 6/12）：早板不再卡死在 noninteractive。** `Refresh` 的「已落位就短路」对早板失效（`&& !_earlyBoard`），重测按既有 retry 节奏进行，早板在原地继续画（`ResetPlacement` 不碰 `_holdValid`），成熟条件成立时由同一条放置路径一次性提交并清 `_earlyBoard`；另新增「没有可证 footer」的早板入口（`success-early-entry-nofooter`）——`reveal 3/3` 仍无 footer、或根本没有 footer 的成功页现在会画全数据，而不是永远等按钮/等 F8。日志逐行写明 `revealFinished/completed/nativeFooterVisible/buttonMeasured/room/floor`，并声明不是「页面已结算」。
- **E（review 9）：** 2,873/895 那两族仍按真实 page/局代各记一次（`HeadingReports` + `ForgetPage` 归属），同页反复 refresh 不再放大；`RestoreHidden` 的恢复行只在真有块被放回时写。
- **回归：** 版本号 `PluginInfo`/manifest/程序集/Loader/存档/README 同步 **1.19.56**（1.19.55 的 DLL 保留在 scratch，未删未改）；验证由 `scripts\Verify.ps1` 在 Test 与 Survival 两个档案上分别执行，未安装、未打包、未上传。

## 1.19.55

- **成功页：有真实统计就尽早上板，且只读（D）。** 记录的 2026-11-23 四局里，每一页的第一次自动落位都被拒（`strip-refused` / `no-placement`），板子只能等第二次量测或 F8。根因两条，都在同一页里自我激化：`Refresh` 用「上一块板落在哪一页」（`_holdPage`，只有**成功**落位才写）回答「这是不是新页面」，于是一块还没放上的板每帧都被当成新页面，跑 `ForgetPage` 丢掉揭示闩、放行门、重试节拍、strict-miss 预算与每页行预算，再从头量页面（`strictRefusals=1 of 60`）；`ResetPlacement` 每帧清掉两阶段栏宽（`_widthProbe`），于是「先记宽度、下一帧再解析条带」的第二阶段永远到不了。现在「新页面」由 `_attachedPage`（真正附着过的页）回答，两阶段栏宽随页丢弃而不随 repaint 丢弃。并新增 `ResultEarlyBoardPolicy`：页面活着、本机持有真实结算行、完成区本帧量到、交互扫描完成且不压控件、条带装得下这张表的可读下限 → 立即画一块**早期板**（`_hitValid=false`，滚轮与点击仍归页面；`HidesVanilla` 让早期板**不藏任何原版块**），页面自己证明边界后由成熟板在同一条放置路径上替换（`_earlyBoard = early` 只由本帧测量决定，不看指针、按键与帧数）。早期板不被 `_drawnFloorCompletion`（已绘下限）与 host 的 `ResultSuccessBandProofPolicy` 撤下——那两条是**成熟板**的门。客机失败页的可信墙（`ResultClientWallGate` 两帧同墙）与固定模式契约一字未动。
- **同一页不再自激，日志不再刷屏（E）。** 记录里 `success completion parts (1 of at most 3 this page)` 2,873 行、`success board released after the game's sector BlinkIn routines completed` 895 行、`settlement refreshed` 112 行，全部来自上面那条每帧 `ForgetPage`（它同时清掉 `_completionPartLines` 与 `_completionPartSignature`）；释放行现在另有每页一次的行预算，两个复位留在 `ForgetPage` 里（本轮编辑一度误删，已修回）。推送归档与 `_strictMisses` 不再被每帧清零。
- **切换按钮：提交留真实净空，冲突按深度判（B）。** 记录的 r5 里 toggle 右沿 746 与原生按钮左沿 744 有 2 px 重叠，r3 的 393..461 与 447..462 逐帧进出重叠，于是 32 次 `paused` / 30 次 `released`，每次都把按钮从玩家指针下拿走三帧。现在 `CommitClearance`（12 px × scale，下限 8）在提交时就留出真实间隙（`TryToggle` 的 `clearance` 参数，障碍间距同步用 `ToggleGap + clearance`），`Conflicts` 增加 `tolerance`（`ConflictTolerance`，8 px × scale，下限 6）且只在**两轴都深于**容差时才算冲突——一个像素的相切与原生按钮自己的待机呼吸都不再撤掉命中。提交的位置依旧不动、不重测（`placements=1`、`Revisions=0`），原版点击不被吞（`PointerOverNative` 与 press claim 未改）。
- **指针、实测矩形与绘制同一个栅格（C）。** `WorldToScreenPoint` 答的是**相机自己的视口像素**，而本模组所有矩形与命中都是窗口像素；只有相机渲染整个窗口时两者同格。新增 `ResultPointerViewport` / `ResultPointerSpace.TryWindow`：按相机 `pixelWidth/pixelHeight` 与 `pixelRect` 把投影换算成窗口像素（`Whole` 即恒等，既有分辨率一字不变），相机不可证（`targetTexture`、读值失败、非法矩形）时回落到**已标注**的物理鼠标而不是猜一个格。页面光标、`TryScreenRect`、`TryTextRect` 三处同时走这一个换算，指针、控件矩形与画出来的板不可能分家。另加每页每窗口一行 `settlement space`：窗口、相机栅格/视口、`Event.current.mousePosition`、采样到的页面指针、物理鼠标与已提交的 toggle 矩形并排写出——这是能定位「点击落在按钮旁边」的观测，**不是**对该现象的结论（本轮不能进游戏，1280x960 现场未被验证）。
- **原版块：混合层级按分支让位，并补还原诊断（A）。** `CM_Item` 不自动等于可点的动作：结算页会把**未注册且已关闭**的 `CM_Item` 挂在装饰块里，把它们都当成动作就是 `artifact summary` 明明配了 `HideVanillaFailBlocks=true` 却留在页面上的原因（7442/13753/20050/24656）。`ResultVanillaHidePolicy`/`LiveAction` 只把「页面能派发（`m_allItems` 已注册）或此刻能拿指针（`activeInHierarchy`）」算动作；整块无动作→照旧整块让位；混合层级→`HideSafeBranches` 只让位不带动作的分支（先记录位置与 active 再动）；带动作的分支一行不动，整块都带动作→留在原地（1.19.43 的答案）。`RestoreHidden` 现在写一行 `restored=N,refused=M`：记录里只有「挪走」一行、没有「放回」一行，A 的对称恢复此前无法从日志证明。
- **版本号。** `PluginInfo`、程序集/文件版本、Loader 行、结算存档 `version`、manifest 与 README 同为 **1.19.55**；候选 DLL 由本轮 `scripts\Verify.ps1 -BuildOutputDirectory <dir>` 输出（本地生成，未打包、未上传、未安装）。
- 以上不改变评分权重与公式、表格行列与内容、局内 HUD、装备列、补给归属、同步协议字段；失败页客机固定几何与可信墙、固定模式（`[Results] FixedLayout`）契约不变。

## 1.19.54

- **`FitBoard` 的入参统一为「正文高度」，标题只扣一次。** 这个函数成功页与失败页共用，而它的 `room` 参数在 1.19.50 里就是「表格可以用的高度」——两个严格调用点（首放与重排）传的是 `room - header`，只有 fail-open 的重拟合传整条带高。1.19.53 又在函数内部无条件 `room - ChromeHeader()`，于是**成功页与失败页都被扣了两次**。两张记录的失败页因为自动目标字号已经封顶，双扣在它们身上**看不出来**（1080 仍 12 px/582、1440 仍 16 px/773）；真正吃亏的是搜索成为约束的短带——同一条 426 px 的下带，正文 384 px 给出 8 px，双扣后的 342 px 只给 7 px。现在函数内部**不再扣**（参数改名 `bodyRoom`），扣减只发生在拿到完整带高的那个调用点，且**只在成功页**（失败页与 1.19.50 逐字等价）。
- **各调用点的实参（可核对）**：`TryFit`（两页）与重排路径仍是 `tableRoom = room - header`（1.19.50 原样）；`TrySmallerGrid` 的 fail-open 重拟合：成功页 `body = room - header`，失败页 `body = room`。
- **失败页两个分辨率回到记录的数值，并注明双扣在它们身上是被目标字号掩盖的**：1080（带 24..842 → 正文 776）→ 12 px、30 行、板面 582 px（记录 `330x582`）；1440（带 32..1121 → 正文 1036）→ 16 px、30 行、板面 773 px（记录 `433x773`）；这两页双扣后仍是同号（测试断言“被掩盖”），所以契约不能靠这两页推断，短带上的 8→7 px 才是它的红绿证据。
- **自动目标只封顶、不会把短带抬回 12 px（已核实）**：`if (autoTarget > 0 && fitted > autoTarget) fitted = autoTarget;` 是 `>` 钳位，`ResultsScroll.FontFor(8, 1f) == 8`；玩家自己的 `SuccessFontScale` 仍在其上叠加（8×1.5=12）。因此 426 px 下带（正文 384）给出 **8 px、30/30 行、板面 360+42=402 ≤ 426**，不再只显示一部分；真装不下的带仍按整行裁切 + 滚轮，固定字号 `FixedFontPixels` 不受影响。
- **版本号。** `PluginInfo`、程序集/文件版本、Loader 行、结算存档 `version` 与 manifest 同为 **1.19.54**；候选 DLL 由本轮 `scripts\Verify.ps1` 输出到指定目录（本地生成，未打包、未上传，安装由后续独立步骤完成）。
- 以上不改变评分权重与公式、表格行列与内容、局内 HUD、装备列、补给归属、同步协议字段与固定模式；失败页除「不再被双扣」外一行未动。

## 1.19.53

- **成功页的条带真的从「已绘下限」开始挂，而不只是日志里写着 349。** 1.19.52 把 `completion` 抬到了已绘的 333，但最终解析条带的那一行仍用 `IconRowBottom()` 的布局边 233 作锚点 → 条带还是 249；于是「成功页区域」那行写 349、上屏前的安全检查按 349 判、板子却按 249 放，每一帧都被自己撤掉。现在两处**共用同一个纯生产判定** `ResultSuccessBandAnchor.Resolve`：只有**本帧真的量到了图标行**才取 `max(图标边, 已绘底)`，`LastTrusted`/未知绝不冒充当前可测；首放、保持与成功兜底走同一条。
- **上屏前的检查改判真正的板面。** 那条检查以前拿条带的顶边当代理；现在判的是 `ResultChromeLayout.BoardOf(origin, metrics)` 得到的**含标题的板面**（`board.Y`），间距仍是同一个 `MessageGap`——底对齐的板子本来就站在条带顶边之下，拿条带顶边判会把一块什么都不压的板子判掉。
- **栏宽不再被隐式 `min(宽, 屏宽−48)` 截断（F6）。** 用拟合量到的真实宽度，按 `TryPlace` 自己的居中算式与 `ResultsPlacement` 的同一处 clamp 落位，栏和板只可能一致。
- **拟合先扣掉标题再搜字号，短带也能整表显示。** 以前搜索把整条带当作表格的盒子，而放置要求「板面+标题」都进带；实测那条 426 px 的下段因此答出 9 px（405+42 > 426）被放置拒绝，少显示的行只能滚。现在搜索用「带 − 标题」，同一条 426 px 带给出 **8 px、30/30 整表可见**（360+42=402 ≤ 426）。可读下限（6 px）与整数字号契约不变，玩家显式 `SuccessFontScale`/`FixedFontPixels` 不受影响；真的装不下时仍按整行裁切、滚轮到底。
- **版本号。** `PluginInfo`、程序集/文件版本、Loader 行、结算存档 `version` 与 manifest 同为 **1.19.53**；候选 DLL 由本轮 `scripts\Verify.ps1` 输出到指定目录（本地生成，未打包、未上传，安装由后续独立步骤完成）。
- 以上不改变评分权重与公式、表格行列与内容、局内 HUD、装备列、补给归属、同步协议字段与固定模式；失败页那条链与 1.19.52 完全一致。

## 1.19.52

- **成功页条带不再挂到已绘制内容的上方（F1）。** 结算条带的上界以前取「完成分区的**布局**边」：只要某个分区还有子物体没被切换开，就按它的容器矩形算。实机那一页读数是 `sectorHeader own=233 … complete=true`、`sectorIconMain own=198 visual=333 hidden=14 drawn=6 complete=false` —— 图标那一块**已经画了 6 个子物体、画到 333**，容器却只到 198，于是条带挂在 233+16=249，板子的顶边和整块板面（238..424）正好压在页面**已经画出来**的「主要/精英」上。现在成功页额外取 `max(布局边, 已绘像素边)`，其中「已绘」只认：在页面上、已激活、量到过、至少画出一个子物体、alpha 可见、下沿是有限数。它只是**下限**，不是「完成」的声明（该分区在日志里继续是 `complete=false`）；空容器不会被重新启用（不会把 275 px 空白又拉回来），NaN / 未激活 / 没画过的一律不计。站着的板子同样受这条约束：如果分区在板子放下之后又画得更深，`BoardStillSafe` 会把它撤下来（原版页面保留），F8 走同一条检查。
- **栏宽改成「板子自己的宽度」，并且真的量出来（F2/F6）。** 1.19.51 只在严格路径传栏宽，fail-open 兜底（`FallbackPlacement`）和页面移动后的重测都没传；而首帧没有板宽时还会退回页脚按钮的宽度——那描述的是按钮（440 px），不是 330 px 的表。现在栏宽只来自两处：板子**已经站住的那个矩形**，或者**拟合真的为这一页量到的宽度**。首次落板因此改成**有界两阶段**：拟合先量出这张表的实际宽度、记下、这一帧**不提交也不绘制**（原版页面保留，一行 `result board measured its own column`），下一帧用这张表的栏宽重新解析条带再落板；每页最多 2 次。失败页与固定模式一个字节都没动（缺省参数=「未知＝每个控件都算墙」），未知时仍是保守的旧行为。
- **表格宽度变了就重新对中，不画一帧错板（F4）。** 数据刷新带来更宽的表时，1.19.51 保留旧的 X 只把宽度往右长。现在在提交前用同一套底对齐放置重新算 X/宽度，落不进自己的条带就保持页面上已有的那张表；提交的矩形随后照旧由每帧的 `BoardStillSafe` 连同 X/宽度和所有实测控件做相交判定，所以既不会画出错位的板，也不会来回撤。
- **上段装不下整表时，改用页脚上方那段真的空出来的带（F5）。** 跨中间的真控件不能被盖住，但它也不是页面的尽头：当上段装不下整张表、而扫描量到的下方净空在**同一字号**下能多显示行时，板子改站在下方那段（主机、成功页专属；下界仍是真页脚，两个边界都是页面自己量的）。判定只比行数、不把高度硬塞进带里；两段都不够就照旧用滚轮。
- **说明与归因（不改行为）。** 1.19.50 的日志**没有**记录 y=455 那个交互是谁、横向有多宽；截图左侧那条强化剂/artifact 提示只是**候选**，不是观测事实。上面的 F1 与本条的修法都不依赖它的身份：横向不在板子那一栏就不参与条带，真的跨栏就按 F5 走下方净空，两种读法都由测试实跑。上一版 CHANGELOG/README 里「唯一的东西就是强化剂提示」的说法已按此更正。
- **关于「4 px 字号」。** 复核报告里提到的 4 px 是**算术**上 190 px 带 ÷ 30 行的结果（`ResultsBandFit.FontForBand` 确实答 4），生产里不会发生：可读下限是 6 px，`FitBoard` 保留可读字号、板面裁切、其余行走滚轮（1.19.50 日志 L4812/L4813 原文就是这么写的）。本轮**没有**改任何字号规则或评分规则。
- **版本号。** `PluginInfo`、程序集/文件版本、Loader 行、结算存档 `version` 与 manifest 同为 **1.19.52**；候选 DLL 由本轮 `scripts\Verify.ps1` 输出到指定目录（本地生成，未打包、未上传，安装由后续独立步骤完成）。
- 以上不改变评分权重与公式、表格行列与内容、局内 HUD、装备列、补给归属、同步协议字段与固定模式；失败页那条链与 1.19.51 完全一致。

## 1.19.51

- **1080p 成功结算页不再只显示到「工具」那一行（板面被压成八行）。** 结算板的可用高度由「完成分区下沿」到「本机真正能看到的页脚」之间那条带决定，但下界以前取的是条带里**最靠上的那个交互控件**，完全不看它横向站在哪里。实机那一页完成分区结束在 249、「返回大厅」按钮在 973，真实可用高度是 717 px，而条带只拿到 249..439 = 190 px：条带里有一个**上沿在 455** 的交互被当成了整幅页面的下界。1.19.50 的日志没有记录它是谁、横向有多宽（截图左侧那条强化剂/artifact 提示只是候选之一，见 1.19.52 的说明），所以 1.19.51 只改算法、不猜控件：控件矩形与板子那一栏没有交集就不参与条带，有交集就照旧是墙。板子照旧保留 30 行、12 px 字号（日志写「填满 190 px 条带的 284%」），真正裁切它的板面只有 186 px，正好八行。
- **下界只看「真正和板子同一栏」的控件。** 现在条带的下界（以及控件跨过锚点、把条带上沿往下推的那一步）多问一句横向：这个控件和板子自己那一栏有没有交集。没有交集的控件不参与条带，但**仍然留在每一帧的遮挡检查里** —— 真正和板子矩形相交的控件照旧让这一帧不画板、保留原版页面（fail-closed，不是「假定完成」、不是「可以忽略已绘内容」）。
- **成功页那一行现在写清楚「板面高度 / 真正看到的行数」，并且点名是谁卡住了条带。** 以前只有「540 px、占条带 284%」，读起来像 30 行都画出来了；现在同一行补上 `rows shown 8 of 30 in a 186px plate under the 42px header`（第一行行号与行距一并写出），「成功页区域」那一行补上 `boardColumn=(left..right)`、`besideColumn=N`（被横向关系请出条带的控件个数）和 `wallControl=pressable Button 'name' rect=(x,y,wxh)`（真正给出下界的那个交互的身份与矩形）。记录的那一页这三项一项都没有，所以「455 上站着什么」只能靠截图猜 —— 下一份日志不会再有这个漏洞。
- **不按名字、不按分辨率、也不猜是哪一件控件。** 判定只有几何：控件矩形与板子那一栏的横向交集。栏宽取板子自己的宽度（已经放过板时）并上本页自己的居中页脚控件（页脚按钮的实测矩形，只取并集、只会让请出的控件更少）；两者都读不到时这条规则**不生效**，条带与本轮之前完全一致。客机上页脚读不到时同样回到旧行为。
- **版本号。** `PluginInfo`、程序集/文件版本、Loader 行、结算存档 `version` 与 manifest 同为 **1.19.51**；候选 DLL 由本轮 `scripts\Verify.ps1` 输出到指定目录（本地生成，未打包、未上传，安装由后续独立步骤完成）。
- 以上不改变评分权重与公式、表格行列与内容、局内 HUD、装备列、补给归属、同步协议字段与固定模式；失败页那条链一个字都没动（`ScanFooterControls` 的栏宽参数缺省即「未知＝每个控件都算墙」，失败页调用方不传它）。

## 1.19.50

- **换局/改分辨率后，保守落点不再被上一局的行坐标带偏。** 面板把「本局量到的装备列每一行」当作障碍物来挑位置，但那个列表以前只在**读到新数据时**才清空；新关卡、配置重载或分辨率变化之后、下一次读数之前，列表里还是上一张地图（分辨率变化时甚至是上一个窗口的像素坐标）的矩形，于是表格会被一个已经不存在的列推来推去，日志里的「known row(s)」也算的是旧数据。现在这个列表跟着「一轮」清空，同一轮内的保留几何照旧有效。
- **保守落点的 `margin=` 现在写它真正拿到的边距。** 以前这一格写死常量 24，而窄窗或高表实际只拿到更小的值（例如 1440 高窗口里的 1400 px 表只拿到 20，600 px 宽的窗口把 24 全部用掉）；现在这一格和真正放表用的是同一处计算，日志不会再描述一个表格从未拥有的边距。
- **「量不到」的那一族日志，现在保证每个原因的第一条都写得出来。** 这一类按语义去重、每轮每个原因只写一次，但以前的条数上限是 8，而合法原因一共 10 个：一轮里先写了锚点缺失、装备列只读到一部分和几种植落点答案之后，最后那条「这一帧什么都没画、原因是表格比窗口还大」可能被挤掉。现在上限就是这份固定词表的大小，且词表外的键一律不算数，重复抑制照样有界（一轮最多 10 行）。
- **版本号。** 1.19.49 是只做过托管验证的评审构建，从未打包也从未发布；本轮修订升为 **1.19.50**，`PluginInfo`、程序集/文件版本、Loader 行、结算存档 `version` 与 manifest 同号。候选 DLL 位于 `artifacts/candidates/1.19.50/GTFOCombatPanel.dll`。
- 以上不改变评分权重与公式、表格行列、局内统计口径、补给归属计数与同步协议字段；落点仍只在「没有证明」时启用，`AnchorToFlashlight=false` 的手动落位完全不受影响。

## 1.19.49

- **量不到装备列时，面板改落在窗口右侧。** 以前这种情况把表格画在**屏幕左边缘**（实测那一帧是 2560×1440 上的 `(24,526)`），离它本该对齐的装备列有一千八百多像素，等于把表格挪到了屏幕另一边。现在所有保守候选都右对齐到窗口自己的右边距，跟自动锚定的正式落位保持同一条边；表格宽度随内容变化时（实测 459 / 479 / 471 / 482 px）只动左边缘，右边不动。检查仍然只有一条：不压住**本帧真的量到**的行，没读到的那几行不声称已避开，覆盖面积照旧打印在日志里。
- **这类「量不到」的诊断不再刷 Warning。** 自动锚点还没量到、装备列只读到一部分、没有可用落点、保守落位、以及唯一那种「表格比窗口还大所以画不下」的情形都改成 `[Info]`；读取真的抛异常时仍是 Warning 并带上异常消息。日志级别没有整体下调，重试、恢复与真实出错的诊断都保留。
- **同一处缺失只写一行。** 以前同一件「量不到」会跟着表宽、落点坐标、窗口尺寸、重试次数的变化反复打印（记录里同一件事写了四行）；现在按语义去重：同一个原因每轮只写一次，只有新的关卡、配置重载或分辨率变化才重新算一轮。恢复成自动落位时仍有它自己的那一行。
- **F8 不再重复打印「原版块原地不动」这类说明。** 结算页上描述页面本身的诊断（例如 `artifact summary` 这一块带着可按控件，所以不隐藏），以前每按一次 F8 就再写一遍（同一句 268 B 写了 14 次、3,766 B）；现在每页只写一次。F8 的显隐回执、布局和点击行为没有改动。
- **版本号回到真实。** 本地载体此前是「1.19.40 标签、1.19.48 行为」的构建，无法区分两次不同的修复；1.19.49 起 `PluginInfo`、程序集/文件版本、Loader 加载行、结算存档里的 `version` 与 Thunderstore manifest 全部同号。
- 以上不改变评分权重与公式、表格行列、局内统计口径、补给归属计数与同步协议字段；`AnchorToFlashlight=false` 的手动落位仍完全按配置，不看这些保守候选。

## 1.19.40

- **结算板可以自己定死字号和位置（新功能）。** 打开 `[Results] FixedLayout` 后，用 `FixedFontPixels` 给**实际屏幕像素**字号（`1`–`240`，写 `5` 就是 5px，小数四舍五入到整数像素），用 `FixedAnchorX` / `FixedAnchorY` 给表格**底边中点**在窗口里的比例位置（左上角是 `(0,0)`，X 向右、Y 向下；`0.5 / 0.8` 即水平居中、底边中点落在窗口高度 80% 处）。成功页与失败页共用这组值，不受页面条带、滚轮缩放和位移键影响；开关关着时这几个键一个字节都不读。给的数字不会被悄悄改成别的值：明显不合规（字号不在 `1`–`240`、锚点不在 `0`–`1`、矩形跑出屏幕、该字号量不出表格）就不画板、原版页原样保留，并写一行 `fixed-layout-*` 诊断说明原因。
- **固定模式压到按钮也不再整块消失。** 它每帧做一次真实矩形相交检查（按钮上沿留 6px 净空），压在一个真正可按的控件上时**照样画板**，只是降到 0.55 不透明度减少遮挡；X 错开不算冲突，重叠消失立刻回到 1.0。扫描证据不足时同样画板（0.55），并且**原版块不隐藏**。`F8` 强制出板与配置热重载在固定模式下一样有效：保存配置后下一帧就按新字号/新锚点重排，不用重开页面。
- **客机失败页的下界改用真正量到的那行提示文字。** 那行不可点击的「等待厅主」提示文字的上沿就是这条带的下界墙，与主机页拿「返回大厅」按钮上沿做下界同一性质；页面自带的固定几何只做封顶，不再被当成「量到了墙」。一堵墙都量不到时保留原版页并有界重测，不拿帧数或超时替玩家下结论，`F8` 仍然可以立刻出板。
- **本机把远端队友救起来不再漏记。** 以前这种救援配对不上施救者，于是这一次救援次数丢掉。现在按「被救目标 + 施救者」配对记账，并保留短暂的完成宽限：重复完成不会记两次，施救者中途换人时旧记录也不会抢功。**只影响救援次数的采集归属，评分权重与门禁不变。**
- 以上不改变评分权重与公式、表格行列、局内统计口径、补给归属计数与同步协议字段。

## 1.19.39

- **结算板按真实可见内容定尺。**
  - 成功页在内容测量完整时，取图标与题注的可见底边作上沿；测量不完整时退回容器边。可用条带变高后，字号按同一高度优先搜索重新拟合。
- **原生 BlinkIn 目标逐个记账。** 单个目标中止不再等同整页动画结束；其余目标仍在运行时不提前落板，动画全部完成才按内容边落位。
- **动画无进展时有界兜底。** 停滞按真实秒与游戏自身的 `BlinkDuration` 判定；兜底布局以 `reveal-unobservable` 明确标记后显示并继续重测，不把超时当成动画完成。
- **失败页保护晚到的原生控件。** 未量到页脚墙时不按窗口比例猜条带；量到按钮后板子停在按钮上方；晚到的控件仍会触发撤板重测。
- **装备名清理。** 按 24 字节同步容量截断后残留的富文本片段（如尾部 `<`、`</c`）只在可证明开标签或容量截断时清理，普通含 `<` 的名字原样保留。
- **联机诊断有界。** 每个队友每类事件的首次、状态变化与异常都保留；重复的接收诊断按计数合并，并在结算前输出汇总；异常文本按桶计数，保留首例与总数。
- 以上不改变评分权重、表格行列、局内统计口径、补给归属计数与同步协议字段。

## 1.19.38

- **结算板第一次出现就是最终位置和大小。**
  - 成功页：等原生分区图标动画（BlinkIn）真正播完再首次落位，用的是游戏自己的协程完成信号，不是帧数或透明度近似；板子上边界改为「图标容器底边」与「真正画出来的图标/题注像素底边」取更深者，所以「主要／精英」那行题注不再被板子压住。
  - 失败页（客机）：不再把「连续两帧什么都没扫到」当成页面已经定稿。只有真的量到可交互控件才按严格路径落位；一直量不到时，在既有 60 次拒收预算之后用同一套几何兜底出板，并在日志里明写这是 fail-open，而不是声称页面已定稿。
  - 超时兜底也不再绕过原生动画门；只有账本已不可能完成或玩家按 F8 时才立即出板，并记一条 `reveal-unobservable`。
- **补给分项次数按「被谁消耗」记账。** 弹药包/工具包/血包落在接收并消耗该包的那一行（含机器人）；补给效率仍按给予者统计。医疗包的种类由治疗包自身的来源判定，不再因为本机追踪范围被降级成「未知」。
- **联机探测有界。** 对未证明安装本模组的队友，每局最多 3 个问候包（两条兼容通道合计 3 个物理包），之后静默，直到对方主动发来数据、换局或换座位；行数据只发给已证明或白名单内的队友。
- **日志收敛。** 结算就绪门、失败页 pending、reveal 未就绪、账本跳过目标等诊断都改为每页只写一次，不再有逐帧重复行。

## 1.19.37

- **本机玩家自己的失血恒为 0。** 伤害底座的补丁只挂在基类上，而玩家身上的实际类型是子类 `Dam_PlayerDamageLocal`，它对基类的 `Receive*` 全部做了 override，于是基类上的 detour 在本机永远不执行。改为按「基类 + 本机子类」两个声明来源分别挂载，并按方法本身去重，同一水位不会被记两次。
- **主机失败页被自己的量测撤板。** 主机失败页上全部控件都是 inactive 时，「页脚按钮本帧被量到」是唯一的严格放行证明，于是页面自己量出的条带被 `no-footer-unproofed` 撤回，只能靠 F8。改为把这一形状写成策略：没有 active 且与板重叠的控件、扫描完整、上界来自本页标题锚点且下界来自本页量到的文字/控件，就允许按页面自己的条带落板；真的被控件压住仍然 defer。

## 1.19.36

- **失血少记第一刀。** 水位原本只对「先有水位、随后下降」的读数记分，而某个底座在本机第一次被看见时看到的往往正是命中它的那一刀。改为在伤害入口前缀里用游戏自己的 `Health` / `HealthMax` 播种水位。
- **结算补给列改回四格。** `补给效率 / 弹药包 / 工具包 / 血包`，一位玩家一行；三分类真的成立时才打印具体次数，否则第 3、4 格写 `?`，余数为零才写 `0 / 0`。

## 1.17.12
- Fixes a client that could see only the host and itself. `SquadExchange.HostRows` filtered the rows it described with `IsHuman`, which answers whether a peer can be *addressed* on this channel - the right question for the recipient loop, the wrong one for whose row is worth sending. A bot never answers and runs no plugin, but the host measures its damage, staggers, kills and revives exactly as it measures a human's, and a client can measure none of that for itself, so a bot's row had no source anywhere. Every slotted player with a lookup is now described to every human peer; the recipient filter in `Tick` is unchanged, so nothing is ever addressed to a bot.
- Regression under the shipped parser and queue: a headless host with one client and one bot now asserts the client receives the bot's row carrying the host's figure. It fails on the previous rule with `FAIL: B8: and it sees the bot's row as the host measured it - a seat no client can measure for itself, and the row the host never used to put on the wire`, and passes now. 1109 -> 1112 assertions.
- The client log behind this build showed one outbound row and inbound rows for only the host or the client itself, never a third owner. Player identifiers are omitted from public release notes.
- Not published.


## 1.17.11
- Fixes an EWC integration build regression: `EWC_DIR` now follows the selected `GTFO_DIR` profile. When EWC is present, Verify requires the optional bridge reference so the API callbacks cannot silently compile out; EWC remains optional at runtime and is not added to package dependencies.
- Highlights a unique highest rescue count with the existing gold tone even below `RescueFloor`; the scoring threshold and score calculation are unchanged. A tie remains unhighlighted.
- Regression tests cover a one-rescue leader below the scoring floor, rendered cell tint, tied maximums, and the target-profile EWC assembly reference.
- An EWC that is installed but older than the accuracy API used to be fatal: arming the bridge fails when the JIT resolves EWC's own types, and that failure landed on the caller, leaving `EwcBridge` a broken type initialiser so every later call into it threw as well. Arming now happens inside the same guard as the plugin-list check, so an unusable EWC is only an unarmed bridge: `Present` goes false and the mod behaves exactly as it does when EWC is absent, with their weapons measured from this machine's own rays again.
- EWC support is documented as optional and version-bound: the bridge is written against the decompiled signatures of **EWC 4.13.4**, and builds below 4.13.4 will most likely not work. That case is now harmless - the bridge stays unarmed and the mod runs as if EWC were absent - and both READMEs say so.
- The package no longer ships the two PNG screenshots; both READMEs already reference them from the `HawChow-Mod-Assets` GitHub host, so the archive is down to six members: `manifest.json`, `README.md`, `CHANGELOG.md`, `icon.png`, `scoring.json` and the plugin DLL.
- Live confirmation on the Gale profile, host run under 1.17.11: the turbo plasma gun is recognised as EWC-owned (`firing window: class=BulletWeapon, ewcOwned=true, weapon=涡轮电浆枪`), its accuracy row opens with `EWC accuracy levels at first sight` and then climbs through `EWC row measured from EWC's own cumulative totals`, and the settlement reads `副武器 · 弹丸 378 / 197 / 34` where 1.17.10 recorded 164 fired / 0 hit. Rescue attribution on the same run matches the log exactly - Dauda credited twice, Bishop once, the other two zero.
- **Published to Thunderstore** as `HawChow-CombatPanel-1.17.11` (team `HawChow`, community `GTFO`, category `客户端模组`) on 2026-10-17 09:57:16 UTC. The uploaded archive is byte-identical to the local build: SHA-256 `5AF81A7ABAAC2996F983AC78E55B938EE2396369E089B7F169FFCB943A17F4F9`, 281,382 bytes, six members, single dependency `BepInEx-BepInExPack_GTFO-3.2.3`. Note: the `CHANGELOG.md` inside the uploaded archive still ends with `Not published.` - that text was fixed when the ZIP was built and cannot be edited afterwards; this local file carries the correction, exactly as it did for 1.16.2.


## 1.17.10
- Rescue counts are now attributed from the replicated reviver/target state and credited only on the downed player's successful-recovery callback; unsuccessful or unresolved attempts are not guessed.
- Host-side tracking includes slotted bot owners when the game exposes their PlayerAgent/SNet_Player mapping. A fresh gameplay run is still needed to confirm bot attribution on this build.
- Uses positional Harmony binding for the single SyncReviverState payload. Added host/client roster-boundary regression assertions.
- Verification: 1104 combat-panel assertions and 9 production watcher assertions passed; Release build had zero warnings/errors. Not published.


## 1.17.9
- 修复收包队列丢弃网络发送者 ID：快照解码的 Sender 为 0，旧版却把它当成底层发送者，导致握手正常而全队统计全部被拒绝。队列现保存 RecieveBytes 的 messagerID，快照 Owner 仍只表示统计对象，不用于猜测发送者。
- 保持协议 v3、来源权限检查、幂等显示投影及本地评分；握手声明不得覆盖网络身份。快照日志增加 owner，发送日志不再声称只有应答者收到数据。
- 原多机拓扑回归改为经过生产收包队列；新增入口回归取得修前失败、修后通过证据，覆盖独立局次、旧包拒绝、主机重启恢复、双向统计、越权拒绝以及成功/失败结算归档。1080 条统计断言 + 9 条 watcher 断言通过。
- 更正历史 1.17.4 的确定性措辞：握手/前缀属于假设和健壮性改动，不是本次已证实根因。新版真人双端联机尚未验证。本版未发布。

## 1.17.8
- **仅文档修正，模组行为与 1.17.7 完全相同**：已发布版本的页面文字没法单独改（`/edit/` 路由在新旧两站都是 404，改 listing 只能走 API token），所以把 1.17.7 段落里的"未发布"更正为已发布，并补上发布记录（线上包 SHA256 `1A2F954A3C966FA218E1C26236A6B4822583E70AEBC42BCA70A9D5517F103DA2`，与本地构建逐字节一致；`1.17.2`–`1.17.6` 从未单独发布，内容都在 1.17.7 里）。
- 代码差异：**零**。唯一变化是 `PluginInfo.Version` 这个字符串本身（它会出现在启动日志与结算 JSON 的 `version` 字段），逻辑与断言数（1023）不变。若你本机已装 1.17.7，可以不必更新。
## 1.17.7
- **弹丸类武器的命中率不再恒为 100%**：`ProjectileAPI.OnProjectileHit` 的第二个参数（这发弹丸打到了什么）此前被丢掉，于是打墙、打地板、打天花板都算一发命中——实机上 #1 的涡轮电浆枪是 `529 发 / 529 命中`、#2 是 `92 / 92`，两人都精确 100%，还把本人的总命中率一起抬到 `~82.5%`。现在只有落在**敌人**身上的弹丸算命中，并沿用伤害路径同一套"景物不算目标"的规则（容器锁、门锁一律不算），规则落在 `EwcReconcile.ProjectileHitCounts`，无头断言覆盖。
- 命中另有第二条独立来源：伤害记录（`Dam_EnemyDamageBase`）本来就只认敌人，所以这次收紧**不会**让 EWC 弹丸武器丢命中，只去掉误计。口径上与 StatDisplay 不同（它的 `EWCWrapper.AddHitCallback_Unsafe` 同样忽略该参数），这是刻意做得更准。
- 断言 1019 → **1023**。**已发布到 Thunderstore**（1.17.7，线上包 SHA256 `1A2F954A3C966FA218E1C26236A6B4822583E70AEBC42BCA70A9D5517F103DA2`，与本地构建字节一致；1.17.2–1.17.6 未单独发布，内容都包含在本版里）。

## 1.17.6
- **EWC 武器不再"整段让位"（本轮主线）**：`CombatTracker.BeginFire` 原先是**无条件**跳过 EWC 管理的武器（`if (EwcBridge.IsEwcWeapon(weapon)) return null;`），于是这些行的唯一来源只有 EWC 自己；一旦 EWC 对某个 (玩家, 槽位) 从不报数，那行就**只能**是 `0/0/0`，与"有没有开枪"无关。现在改为**条件让位**：EWC 报过该槽位才让位（它的累计总量是基准），从未报过则按本机看得见的 ray 自己计（`EwcBridge.NoteObserved`），再由 `EwcReconcile` 的 `max` 与 EWC 后来的总量对账——`Applied` 记住已经交出去的部分，同一发不会数两次。**看得见才算**：EWC 武器常常不走本模组的 ray 路径，这种情形**不**按弹药消耗估造数字（那会写出假的"0% 命中率"），只留一条 `EWC weapon fired without a ray this build can see` 并**不计**。
- **EWC 的补充流现在真的会落表**：`FireShotAPI` 的开火、`ProjectileAPI` 与伤害记录带来的命中，以前只是"记在桥上"、等 EWC 的精度回调来交表；EWC 不回调就永远不落表。现在只要 EWC 没报过该行，这些观测在**第二次**开火之后交表（等一拍是为了不与"EWC 先报开火、再报同一发的命中"的时序打架；观测是累计的，所以一发都不会丢），并标 `~`。
- **爆炸归属的登记面扩大**：此前只有 EWC 的开火会登记"最近一次攻击"，于是实机日志里出现过 `explosive damage of 19.3 arrived with no attack in the last 3s` 这种被丢弃的爆炸伤害。现在**每一次被计入的开火**都登记（本机、机器人、远端玩家的 `PlayerInventorySynced` 同步计数），3 秒窗口与"没有可归属对象就不计"的规则不变。
- **结算板与存档的武器名不再漂移**：同一个 `(槽位, 武器 id)` 行，被动读背包会**改写**名字——那一局归档写 `HEL左轮手枪`、稍后重画的板写 `手枪`，数字一样名字不一样。现在名字只由**真正命名了这把武器**的来源设定（真正开火的那把武器，或对该行有权威的机器/快照），一旦锁定就不再被被动探针改写；占位名（`GearStandard`）仍会被第一个真名替换。归档与屏幕因此一致。
- 断言 1009 → **1019**（5 条 `EwcReconcile.FallbackHandover`：EWC 报过就不兜底、沉默行交出自己的观测、同一批观测不重复交、第二批只交增量、命中不超过开火；5 条武器名锁定：占位不锁、真名锁、锁后被动不改、换枪仍可改名、`Clone()` 投影带着锁）。本版**未发布**。
## 1.17.5

- **补齐 EWC 的三套补充流**（本轮主线）：EWC 的 `AccuracyAPI` 并不覆盖它管理的每一把武器，而 StatDisplay 读的是**四套**。现在按他们的口径全部订阅：`FireShotAPI.PreShotFired`（开火，取 `data.owner.Owner.Lookup` 与 `data.shotInfo.CWC.Weapon.InventorySlot`）、`ProjectileAPI.OnProjectileHit`（命中，取 `cwc.Owner.Player.Owner.Lookup`）、`DamageAPI.PreLocalDOTDamage` / `PreLocalExplosiveDamage` / `PreLocalShrapnelDamage`（伤害，取 `cwc.slot`，并用 `MasterHasMod` 同款守卫：只有"主机没装本模组"的本机才自记）。
- **原版爆炸伤害此前完全没有钩子**（一个真实的覆盖缺口）：`ReceiveExplosionDamage` 补上（此前只有 Bullet/Melee/Fire/Push）。爆炸载荷**没有 owner 字段**（编译器证明了：`pExplosionDamageData` 没有 `source`），所以归属走"最近一次攻击"缓存（StatDisplay 的 `_cache` 同款做法），缓存里没有可归属的攻击就**不计**而不是猜给某个人。涡轮电浆枪那一行为什么空，本版给的是**定性手段**（见下条判别日志），不是结论。
- **防重复计数**：`EwcReconcile.Resolve` 现在把"观测到的开火数"也纳入 `max` 对账——同一发被 EWC 精度 API 和 `FireShotAPI` 都报到时只算一次，只被其中一方报到时仍然入表。新增两条断言覆盖（纯流来源的武器能报数与命中；被精度 API 覆盖的武器不会被第二来源翻倍）。
- **判别日志**：`BeginFire` 首次遇到每个武器类时打印 `class=…, ewcOwned=…, weapon=…`。这条是为了把"这把武器的开火数为什么没有"一次定性：要么它的 `Fire` 根本不在本模组钩的四个类里（覆写 `Fire` 的子类），要么进了窗口而数据缺在别处。
- **同一会话的第二局失败此前不落盘（真实缺陷，日志与磁盘同时证明）**：`ResultsSaver` 的"每块结算屏一份"闩锁只认 **page 指针**，而游戏把结算页实例留满整个会话——同一会话的第二局失败拿到的是**同一个 page 对象**，于是被判成重复而**静默跳过**：不写文件，也不打日志。证据在 `Survival new` 那局的日志里：两块失败屏（`failure strip` / `failure board placed` 各两次、`New expedition: counters reset` 两次），磁盘上却只有一个 `CombatPanel-results-20261017-091527.json`，并且它与截图那局根本不是同一局（截图里 #1 Brav0 总伤害 1,939.7，那个文件里是 146.0）。现在键改为 **page 指针 + 本机局次计数器**（`CombatSync.Generation`，每局开局自增）：同一块屏反复重测仍然只写一次，同一会话的第二局拿到自己的文件，`settlement saved` 日志同时带上 `run N`。顺带修掉 `_loggedDraw` 的整会话闩锁（`influence board …` 那行因此在本会话第二局里没出现），现在按每块结算屏各报一次。
- 断言 1002 → **1009**（新增 `SettlementArchive` 的 5 条：首屏写、同屏重测不重写、同页换局写、换页写、`Forget` 后可写）。本版**未发布**。（1.17.4 的传输与结算页修复已在你 `Survival new` 的主机实测通过：局内 5 行、结算 4 人、`boardOverlapsLobbyButton=false`。）

## 1.17.4

- **修复「局内客机只看到自己」的第二个根因：数据发送曾经依赖对方的应答。** 朋友的客机日志（1.17.1，测试 profile 路径已脱敏）给出了确凿事实：`authority` 行说明它**认得主机**，但整局**没有任何一条收包记录**（无 `accepted/refused`、无 `direction` 行），局内表 `3 columns x 2 rows`（只有自己），结算板 `(1 players)`。上版的发送门槛是「只发给应答过的 peer」——于是只要那条**反向链路**不通（招呼丢包、对端读条中被错过、或别的模组的前缀吃掉包），数据就永远不来。现在**不再有任何门槛**：每个人类 peer 每秒都收到行，应答交换只保留为诊断与「对方装了模组」的证据。这与现成实现（StatDisplay 的 `SenderMode.OtherPlayers`）一致：它们也是不问、直接发。
- **`RecieveBytes` 前缀提高优先级**：朋友机上这个方法有 **4 个前缀**（GTFO-API、AWO replicator、AddEvents、DamageSync）。任何一个前缀返回 false 或抛异常，都会把它后面的人挡掉，而我此前可能排在最后。现在 `[HarmonyPriority(Priority.High)]`，先读自己的包。
- **快照缓存的第二道锁不再永久拒绝重启的对端**（真实缺陷）：`HandshakePolicy` 有「对端坚持旧序号就采信」的自愈规则，但 `SnapshotCache` 是另一道独立的序号锁、**没有**这条规则——于是对端重开游戏/热重载后，握手已采信新序号，行仍被缓存**永久拒收**，两台机器此后整局不再共享。现在缓存接受握手的判定（`recovered`），并且恢复时**不与上一局的行做字段合并**（那是两次不同的远征，合并会把上一局的数字带进来）。B5 场景正是在新发送规则下暴露了这一点，现已修复并有断言。
- **结算页不再压住主机那个「送所有囚犯回大厅」按钮**：该按钮是**原版** `m_btnGoToLobby`（只是主机才有），而本模组此前在此页**量不到它**时就退回「铺到屏幕底部 − 8」，于是盖住按钮。现在 (1) 板子的下边界改为**量不到按钮时也不超过窗口的 0.66**（实测最靠下的页面页脚是窗口的 0.705，720 高窗口的那个是 0.83，0.66 对它们全部安全）；(2) 不再只量两个已知字段，而是**遍历页面上所有按钮**取最高的一条边，因此自定义/主客不同的结算页也自适应；(3) `BuildGrid` 本来就会按给定高度缩放，量到更短的条带后板子会自己缩小而不是越界。
- 断言 1001 → **1002**（含 B2/B3 按新发送规则改写、B5 恢复断言现在真正生效、B6 旧规则回放的口径说明）。本版**未发布**；真实联机仍需再跑一次核对（日志见下）。

## 1.17.3

- **修复「主机装了模组、结算能共享、局内看不到别人」的根因（本版主线）**：上一版的交换层是我自己加的一层，规则是「对没应答过的 peer 每 2 秒打一次招呼，**最多 5 次**，然后整局不再理它」。那 10 秒里如果对端还在读条（一人在关卡、另一人在加载界面，正是这个场景），或者招呼丢包，该 peer 就被**永久写死**——两台机器整局一个包都不交换，屏幕上看和「这模组根本不能共享」一模一样。改为**招呼只降速、不停止**：前 10 秒走 2 秒节奏，之后每 10 秒一次，同一局内仍然找得到对方。
- **「是否发数据」不再挂在「最近有没有声音」上**：一个 peer 只要本局**证明过**自己装了模组（`EverAnswered`），就持续收到行，即使它自己的上行静默超过 12 秒（`SilenceSeconds`）。旧规则会在静默超时后清掉应答标记，主机于是**悄悄停止**转发——而那台客机明明还能收。新的场景 B7 覆盖这一点，并且是可区分的：客机静默 30 秒后，主机**新产生**的数值必须到达（断言 500；旧规则下停发，缓存里只剩 400，会失败）。
- **主客判定放宽**：收到「关于第三名玩家的行」时，除了 peer 自身的 `IsMaster`，也接受「本机 roster 认定的主机」。主机标志读不到时，旧逻辑会把关于别人的行全部拒掉，表现为「只看得见自己和主机」。
- **两条可定性日志（每局各一条）**：`squad sync outbound:` 说明本机到底有没有在发、发给谁、几个 peer 已证明装了模组；`squad sync inbound:` 在「关卡内 20 秒、roster 里有人类 peer、却一个包都没收到」时告警。下一次联机不必再靠猜。
- **与现成实现的关系（本轮补读）**：StatDisplay 走 `Dinorush.OptionalNetworking` 的 `SenderMode.OtherPlayers`，是**点对点的事件增量**，没有握手；本模组的底层传输与 GTFO-API 的 `NetworkAPI` 一致（`SendBytes(quality, channel, player)` + `RecieveBytes` 前缀，逐行核对过）。差别在我上面自己加的「握手 / 转发 / 每秒整行」这层——本版修的就是这层的病。约束未变：本模组仍只依赖 BepInEx，不能引入 OptionalNetworking 这类前置。
- 断言 998 → **1001**。本版**未发布**；真实联机复现仍未做（等客机日志）。

## 1.17.2

- **修复 EWC 武器命中率恒为空（本版主线）**：ExtraWeaponCustomization 的 `AccuracyManager.InitShot` 在开火时发一次回调（带开火数），`AddHit` 在弹丸命中时**另发一次**回调，而那次 `Count = 0`。旧实现按「每次回调 = 一发完整结果」读，`fired <= 0` 直接 return，于是命中增量被整段丢弃——开出枪数、永远 0 命中，这正是「EWC 武器命中率显示 `—`」的原因。本版改读 EWC 自身的**累计**统计（`WeaponAccuracy.Shots` / `FullShots` 的 `Count/Hits/Crits`，回调触发前已累加），不再依赖增量的形状；`CancelShot` 发的负增量同样被消费（撤销是一笔更正，不是噪声）。规则抽成不引用 Unity 的 `EwcReconcile`，逐字段无头断言。
- **计数契约补一条能吃负增量的入口**：`PlayerCombatStats.AddAccuracy` 会拒绝 `(0,1,1)`（命中数大于开火数），这正是这条流量此前根本无法落表的原因；新增 `AdjustAccuracy` 走有符号增量，累计值夹取到非负、弱点 ≤ 命中。
- **EWC 三层锁定**：EWC 同时维护 pellet / group / 整发三层，旧实现每次回调取「最大的那层」，可能把 A 层的开火数与 B 层的命中数拼在一起。现在每把武器在第一次回调时选定一层（开火数更宽的那层）并**保持**，分子分母永远同源。
- **本地观测不再重复计数**：主机没装本模组时，客机看不到自己打出的命中（游戏不会把本机的伤害回送本机）。此类观测改为按 (玩家, 槽位) 记账，用 `max` 与 EWC 的累计值对账：只补 EWC 没数到的，且不超过 EWC 报的开火数——**只填缺，不会翻倍**。顺带修掉两处：弱点此前用 `Dam_EnemyDamageBase` 转 `Dam_EnemyDamageLimb` 读取（类型根本不对，永远读不到），现按记录里的 `limbID` 查 `DamageLimbs[id].m_type`；补记此前只按玩家存放，换枪会错配到下一把武器，现按槽位归属。
- **无模组主机的客机重新看到自己的伤害**：新增本地输出端钩子（`Dam_EnemyDamageLimb.BulletDamage` / `MeleeDamage` 前缀），取 `min(这一击的伤害, 剩余生命)` 作为本机这一击实际打出的伤害，标 `~`（估算）。主机侧、以及主机已装本模组的客机都**不**走这条路（伤害记录路径已经覆盖），所以不会重复计数；由此客机在自己那行重新拿到伤害、占比与击杀归属。
- **无模组主机时的小队占比不再恒为 `—`**：主机从不提供总数时，改用本机行 + 所有已应答 peer 的自己那行求和，并标 `~`（没应答的对端不在里面，所以是估算而非测量）。
- **可诊断性**：EWC 回调在任何提前返回之前都会打印三层的累计值与本次增量，`Count = 0` 的回调一定会出现在日志里，不再无声丢弃。
- 断言 981 → **995**。本版**未发布**到 Thunderstore。验证边界写清楚：EWC 修复由「EWC 自身反编译语义 + 无头断言」支撑，**尚未**在装了 EWC 的 Survival 武器（沙鹰）上做实机复现；无模组主机的客机伤害兜底同样待实机联机确认。

## 1.17.1

- **局内面板底板可调**：新增 `[Layout] PanelOpacity`（默认 **0.28**），控制局内表格自己那块深色底板有多浓：`0` = 完全透出游戏画面，`1` = 实心板。旧的 0.48 写死在代码里，看起来像一块黑板，所以默认值下调并交给配置。边框描边按同一比例缩放（沿用 0.22/0.48 的旧比例），所以底板变淡时不会只剩一圈轮廓。改文件或热重载**下一帧**生效（每帧重读，不缓存）。
- 结算影响板**不受**这个键影响，继续用它自己已确认的底板值；启动与热重载日志都带 `panelOpacity=` 便于确认改没改到。
- 981 条面板断言通过（新增 7 条覆盖默认值、0..1 夹取、非数字回落、结算板不受影响、边框比例）。**已发布到 Thunderstore**；作者实机初步测试通过，多人联机反馈待补。

## 1.17.0

- **多人交换重写**：交换逻辑从 SNet 里拆出来，成为不引用 Unity/IL2CPP 的 `SquadExchange`，无头测试用内存伪传输真实驱动它。收到的包永不写入采集账本：显示行 = 本机行克隆 + 缓存快照投影。
- **每台机器都向每个 peer 打招呼**（每 2 秒一次，未应答者每局最多 5 次）。因此「无模组主机 + 多台模组客机」时客机之间能直接互相看见；无模组主机不会被塞行，也只在有界次数内被打招呼。
- **应答从「只答一次」改为按节奏反复答**：第一个应答被网络丢掉不再等于整局沉默。证据：B6 场景下旧规则应答 1 次（应答丢失即无法修复），本版应答 2 次并在 1.25 秒内完成配对（≈ 0.6 个重试间隔）。
- **运行序号自愈**：对端重开游戏/热重载后序号回退时，旧版永久拒绝（Test 配置日志的最后一行就是 `refused a stale snapshot`）。现在同一个更旧序号被拒 3 次或持续 3 秒后即采信，并把两侧序号写进日志。证据：旧规则 30 个 tick 全部拒绝；本版第 3 个包接受。
- **同序号双源按字段合并**：主机行是伤害权威，本人行是命中/供给/扫描权威；估计值永不覆盖实测值；本机自己那一行的精确计数不会被对端回声改写（与远端快照逐字节比对断言）。
- **可诊断性**：每个接受/拒绝都输出 `squad sync <hello|snapshot>: accepted|refused; peer=…; reason=…; peerGeneration=…; localGeneration=…`，并另有方向可用性行（「对端能被听到」/「本机被对端听到」）；接收前缀、队列排水与每个 handler 都有异常护栏。
- **上一轮遗留开关**：成功页红水晶（artifact）块与囚犯报告块的显示开关默认关闭，配置说明含「建议关闭显示以免影响观感」；`ShowImpactBoard=false` 时结算影响板完全不渲染；F8 在结算页切换影响板。
- 974 条面板断言通过（含 B1–B6 三种多人拓扑与自愈/抗丢包场景）。本版**未发布**到 Thunderstore。

## 1.16.2

- 修复成功页永久等待：1.16.1 的 TMP alpha、renderer 可见性与预制体枚举门槛不匹配游戏实际的启停式 Blink。现在从 `CM_ExpeditionSectorIcon.BlinkIn` 登记游戏真正展示的节点，再观察 `CoroutineManager.SetActiveBlink` 的 `MoveNext` 自然结束；图标背景、骷髅及可见名称全部完成后放出看板，无超时提前放行。
- 旧动画回调不能完成新动画；同页 F8 不清掉完成状态，换页/重新启用成功页会清理。本轮不改失败页布局，不改评分或扫描。
- 增加 `success native reveal: completed=N/M` 与 `F8 visibility` 状态日志，避免仅记录首次等待而无法判断后续阻塞条件。
- 920 条面板回归、9 条真实文件监听回归、隔离 IL2CPP 原生 Blink 探针通过（先 ready=False，后 completed=2/2，配置切换保留完成状态）。完整成功结算画面和实体 F8 尚未实测。
- 1.16.2 已发布到 Thunderstore；保留已有配置与历史包。

## 1.16.1

- **失败页显示锁存**：原日志先记录 850×517 的板子放在 483..1000，随后按钮边界变化使条带变为 483..998，逐帧重新判定又把板子隐藏。现在首次放置后保留本页布局与不透明度，不再随标题透明度或悬浮几何消失；若按钮确实上移，只上提板子避让。
- **恢复成功页出现时机**：删除超时与“已停止变化”提前放行；不再把 `m_sectorHeader` 当成分区名称。读取每个已清理分区的 `m_title` 与实际 SpriteRenderer，要求文字网格已生成且可见，图标达到游戏 `Setup` / `SetupIcon` 传入的目标透明度，再锁存本页就绪状态。F8 重开不会重新等待。
- **F8 即时响应**：下一 Repaint 即刷新显隐，不再等待 0.25 秒统计刷新；以当前配置为切换起点，不再在离开关卡时强制重新显示。F8 两项配置合并保存且不触发布局重建，文件监听按实际内容过滤自身保存回声，仍接收外部 cfg/JSON 改动。
- **局内介绍截图**：替换为本次提供的 754×671 图片；公共图片资源已更新，包内也保留副本。未发布新模组版本。
- **扫描 `~` 的口径未变**：当前机器人扫描按 `BotTag` 时间窗口合并回调，因此保留估算标记；能确定扫描机器人是谁，不等于计次路径已精确。
- 验证：本机 interop Release 构建 0 警告 / 0 错误，907 条面板回归 + 9 条真实文件监听回归。游戏内淡入顺序、各分区显示状态与 F8 实际手感仍待实测。

## 1.16.0

- **同步层不再回写采集账本。** `CombatSync` 收到快照后**只**放进独立的 `SnapshotCache`，本机实测账本 `CombatTracker.Store` 一个字段都不动；显示路径改为 `CombatSync.DisplayRows()`，把本机行**克隆**后按字段合并远端数据（`CombatMerge.Project` + `CombatMerge.ApplyRemote`）。主机的实测伤害不会被客机的估算顶掉；客机自己实测的命中率不会被主机的估算覆盖；未观测的字段绝不会把已测量值清零；**重复注入同一份快照不会把伤害二次累加**（合并是覆盖）。`PanelBehaviour.Refresh` 与 `ResultsDisplay.BuildReport` 都改走 `DisplayRows()`。
- **客机不再用「看到的掉血」估全队总量。** `EnemySetHealthPatch`、`ObserveSetHealth`、`_damageFromHealth` 已整体删除。主机没装本模组时，客机的伤害/份额显示 `—`（而不是一个带 `~` 的半精度近似值）；一旦装了模组的主机开口，它的实测总数立刻接管（`CombatSync.SquadTotal`）。**本机行不会被自己的快照覆盖**：主机发来的本机行只补上只有主机能给的权威伤害，本机精确命中率原样保留。
- **扫描效率对两条生物追踪器都计数。** 每个 scanner 带**自己**的揭示账本（`CombatTracker.Ledger` 里 `new ScanReveals()`），队伍共用账本降级为诊断；`ScanSession.Observe` 改成「一次揭示本身就是一次扫描」——新揭示一定记 1 次首标，且一定补记 1 次扫描次数，所以该行再也不会出现「有首标、分母是 0」或者「两个人都在扫却都是 0」。
- **权重：硬直 > 救援，火力类上调但不过分。** 十项默认权重 `1.2,1.8,0.9,0.35,0.55,0.35,1.0,1.1,0.6,0.7`（顺序：总伤害、硬直阻止、击杀、救援、弱点率、命中率、补给效率、扫描效率、单人存活、阵亡）：`Stagger 1.2 → 1.8`、`TotalDamage 1.1 → 1.2`（火力类现高于其余每一项权重）、`Revives 1.0 → 0.35`、`SupplyEfficiency 1.3 → 1.0`。救援下限仍为 2 次。`SupportRoleFirepowerBonus` 默认 `1.25 → 1.15` 且只作用于**总伤害与硬直阻止**，`SupportRoleUtilityBonus` 默认 `1.0`，两者都硬夹在 `1.3` 上限。
- **辅助武器判定：胶枪 / C-Foam / 生物追踪仪 / 开锁器算辅助；哨戒炮与绊雷排除。** `SupportExcludedTools`（`Sentry,哨戒炮,哨戒,Tripmine,Mine,绊雷,地雷`）优先，`SupportOtherTools` 默认 true（其余非空工具算辅助）。
- **可编辑评分文件 `CombatPanel-config/scoring.json`（与 DLL 同目录，绝不裸放）。** 十项权重、启用的指标、小怪/精英血量上限、`RescueFloor`、`AccuracyConfidencePellets`、两个倍率、辅助工具规则都在里面。只在缺失时创建一次；文件非法时**保留上一次有效配置并回落 `.cfg`**，**绝不覆盖用户文件**；写入是原子的。**每个客户端用自己的 JSON 算自己的分，主机只同步原始计数。** `.cfg` 的 `Weights` 降级为回退值。
- **热重载覆盖 .cfg 与 scoring.json。** `ConfigWatcher.Watch(ConfigFile, string extraFile)` 现在开两个 watcher（`.cfg` 一个、评分文件所在目录一个），共用一个 300 ms 去抖标志，重载在主线程执行；配置变化作废看板缓存并重测，普通计数更新保持已锁定字号与位置。
- **成功页两个开关改成肯定式、默认关闭。** 旧的两个反方向开关已删除，替换为 `Results/ShowSuccessArtifacts`（默认 **false = 隐藏**：红晶体/神器栏、总结行、检查点消耗）与 `Results/ShowSuccessPlayerReports`（默认 **false = 隐藏**：四张囚犯报告卡及其锚点）。两个 `.cfg` 描述里都含提示 **「建议关闭显示以免影响观感」**。开关打开时每一块都精确还原（记录原始 localPosition + activeSelf）。
- **结算影响板开关 `Results/ShowImpactBoard`。** 关掉后影响板**整块不画**，页面回到原版样子——**没有旧统计表回落**（`PrepareStatistics` 已删除）。判定集中在纯函数 `OverlayPolicy.Draws(showResults, showOverlay, showBoard, toggled)`：三个开关加 F8 状态必须同时成立。
- **F8 切换后写回 `.cfg` 永久保存。** `ToggleKey`（默认 F8）按下时同时翻转局内表与结算板（同一个 overlay），并经纯函数 `TogglePolicy.Apply(bool)` 决定写 `ShowPanel` + `ShowResultOverlay` 两个值，然后 `Config.Save()`；下一帧生效。局内与结算页行为一致。
- **失败页与成功页共用同一条安全区，且失败页看板绝不因亚像素误差消失。** 成功页测到的完成块底边被 `FailureAlignment.RememberCompletion` 记住（同窗口尺寸才复用），失败页把自己的 `m_missionFailed_text` 底边移到那条线上（`AlignHeading`），然后用与成功页完全相同的 `ResultsRegion.Resolve` / `ResultsPlacement.TryFitBetween` 规则放板子，底部取 `min(strip.Bottom, Screen.height-8)`，即永远在 `m_btnGoToLobby` / `m_btnRestartCheckpoint` 之上。`TryFitBetween` 新增 `slack`（`BoardSlack = 2f`，远小于条带留出的 16px 间隙）；差一点点时**把板子上提到底边**而不是丢弃；`HudTable.BuildGrid` 末尾加有界循环，保证返回的网格真的不超过被要求的高度（旧代码靠 `FitFactor` 比例 + 字号取整，会溢出零点几像素，正是"看板被判没地方"的成因）。只有条带真的塌缩才不画，并写日志。
- **指标区「总伤害」行现在带百分比占比**：单元格写成 `1234.5 (23.4%)`（占比量不到时只写伤害本身）；占比仍沿用 `~` 估算标记。
- **三档击杀权重可配置。** 击杀档位（小怪 / 精英 / boss）的相对价值原本硬编码在代码里（`ImpactCounters.WeightedKills` 的 `0.5 * 小怪 + 1.0 * 精英 + 1.5 * boss`，即 1 : 2 : 3）；现在搬到 `scoring.json` 的 `MinorKillWeight` / `EliteKillWeight` / `BossKillWeight`（默认 0.5 / 1 / 1.5，必须单调不减，即 小怪 ≤ 精英 ≤ boss，否则文件判非法）。`Weights` 里的 `Kills` 仍是**整行权重**，三档值是其**内部**的相对价值，两者相乘；默认比例与旧构建逐位一致，既有分数不变。评分文件关闭或不可读时回落到 `.cfg` 的同名三个条目，再缺失则用发布默认。
- **本机已验证**：主工程构建 0 警告 / 0 错误；无头断言 704 → **879**（新增逐字段合并不累加 / 不清零 / 本机精确率存活、双 scanner 首标各自计数、成功页完成等待不被落位重试清零、失败页条带 2px 容差与上提而非丢弃、`PanelGeometry.Build`→`FitFactor`→重建后高度不超预算、开关默认关与 `OverlayPolicy.Draws` 四门与门、F8 写回、`FailureAlignment` 的锚点复用与对齐、板体与大厅按钮不相交、`ScoringFiles` 目录名与文件名）；打包 `VERIFY: PASS`（`artifacts/GTFOCombatPanel-1.16.0.zip`）；新 DLL 与 `CombatPanel-config/scoring.json` 已装入 r2modman `Test` 配置且 DLL 哈希与构建产物一致。
- **实机回报后修掉的两个显示 bug（2026-10-16 晚，按现场日志定位）。** ① 成功页看板完全不显示、F8 也无效：`ResetPlacement()` 每次都把 `_successHoldPage` 清零，而 `_placed` 为 false 时 `Refresh` 每帧重试，于是 `CompletionReady` 的 4 秒兜底与 0.5 秒"已停止变化"两条退路永远无法到期（该页分区元素带非全不透明 Graphic，`opaque` 恒 false）→ 死锁。现在 `ResetPlacement()` 不再清 `_successHoldPage`，新增 `ResetCompletionHold()` 只在页面真的换了或离开结算页时调用，且"藏原版区块"移到所有关卡判断之后、只在 `_placed` 为真时执行（没画板子的帧不再藏原版内容）。② 失败页看板只在鼠标划过 `任务失败` 时出现：实测条带 518 高、网格 518.5 高，`Draw()` 的 `top+height > bottom` 判只差不到 1 像素就把整块丢掉，鼠标移动让按钮 Renderer 边界动一两像素才凑够。详见 `reports/release-1.16.0.md` 第四节。

- **待实机确认**：4 人联机下「主机装模组 / 主机未装模组 / 装了模组的客机」三条路径；成功页看板是否真在分区图标淡入后出现；失败页看板是否稳定出现且不再依赖鼠标悬浮；失败页与成功页完成块底边对齐、板子不遮挡按钮的真机观感。本机没有本次多人场景日志可依据。

## 1.15.13

- **主机→客机的队伍数据同步真的通了。** 上一次失败的真因：`SNet.SetupCustomData<A>` 只认 IL2CPP 元数据里已经存在的类型，而模组自定义 struct 没有指针存储（`Il2CppClassPointerStore`1` 抛 `TypeInitializationException`），所以一条也发不出去。现在改走游戏自己的**裸字节通道**——也就是 GTFO-API 0.5.1 的 `NetworkAPI` 与 Hikaria Core 背后那套做法：发送用 `SNet.Core.SendBytes(字节, 质量, 频道, 目标)`；接收在 `SNet_Replication.RecieveBytes` 上挂一个 Harmony 前缀，前两字节是复制层分发的 key，本模组用一个没人占用的 key（`0xFFFE`）加魔数 `CMPL` 认出自己的包并就地吞掉，别的包原样放行。**依然只依赖 BepInEx**，没有引入任何第三方库。每个包带协议版本（v2），版本不同的两端保持沉默，而不是互解字段。
- **客机也把自己的精确数据回传主机。** 主机看别人那一行只能估，客机对自己那一行是实测：现在客机把自己那一行发回去，谁的实测谁说话（`Accepts` 拒绝针对本机 lookup 的快照，本机行永远不会被覆盖）。
- **主机没装模组时，客机给全队伤害一个近似值。** 主机是唯一施加伤害的机器，客机只能看到敌人被同步后的新血量；于是客机把「看到的掉血」累加为全队总伤害，自己那一行的占比不再是 `—`，而是带 `~` 的近似值（`~52.2%`）。一旦装了模组的主机开口，它的实测总数立刻接管。血量是半精度相对值（`SFloat16`），按该敌人最大血量还原；掉血大于该敌人整条血量（重置/复活）不计入。
- 回归断言 695 → **704**（新增线路往返、包长与近似标记的断言）。

## 1.15.12

- **评价下面多了一行说明，把称号背后的数字写出来。** 此前「评价」只有四个字，看不出凭什么给的。现在紧贴「评价」下面新增一行「说明」，逐人写出这句称号是拿什么换来的，例如 `伤害 95.4，占全队 52.2%`、`扫描 6 次，首次标记 2 只`、`打断敌人攻击 3 次`、`补给 1 次，有效 62.0%`、`阵亡 1 次`；零分玩家写 `本局没有任何计分贡献`。这一行跟着**称号**走，而不是跟着权重最高的指标走，所以它永远不会解释一个此人并没有戴上的称号；量不到的项按本表约定写 `—`，估算项沿用 `~`。整块因此由 24 行变 25 行（拆开击杀等级时 27 行）。
- **看板出现的时机对齐页面自己的淡入。** 失败页的看板一直是等自己的「任务失败」标题起来之后才渲染；成功页此前只等「量得到分区」，而对象一存在就能量到，于是表格仍在页面淡入过程中先出现。现在成功页也等「已清理分区」与它首个分区图标**真正可见**（已激活且不透明度到 1）才落位，与图标同时出现。等待有上限（4 秒）；期间若这一块已停止变化（例如某个说明文字本来就是暗的），也按就绪处理，所以不会把看板拖住。
- **看板出现后不再缩放。** 结果页的轮询每 0.25 秒重刷一次，看板因此此前每帧都重新测量、重建网格，玩家正读着表格时字号会跟着页面动画跳。现在一个结算页只测量一次：位置与字号定下来就冻结，只有换页（成功↔失败）才重新测量。
- 回归断言 **695**（本次新增 15 条：紧跟「评价」的那一行本身，以及它对伤害、扫描、硬直、三种击杀、补给、阵亡、零分与「量不到」各自写出的句子）。

## 1.15.11

- **成功页看板不再抢在分区图标之前出现。** 此前分区那几项还量不到时，看板会先按「历史比例」的兜底位置画出来，等图标加载完再跳到位——看起来就是表格先冒出来、页面随后才齐。现在**量到分区之前先不画**，量到的那一帧直接落在最终位置，与图标同时出现且全程不移动。等待是有上限的（2.5 秒）：万一某个版本永远给不出可测量的分区，看板也会在片刻后按兜底位置出现，而不是干脆不显示。
- 回归断言保持 **678**。

## 1.15.10

- **结算看板用满剩余空间，字号不再偏小。** 此前表格只按「能塞进那条带子」缩，从不长大，四周空着一大片。现在先在常规字号下建一次，若高度只占了带子的九成以下，就按剩余高度重建更大的字号（上限 2.5 倍），左右各留 24 px 边距；网格自身的缩放兜底仍在，所以「长大」永远不会把表格顶到图标或按钮上。
- 回归断言保持 **678**。

## 1.15.9

- **成功页落位：地标改量「连同子物体」。** 1.15.8 的相机兜底让测量真的成了（实机 `completion=373, lobbyButton=1309, boardTop=389`），但 373 比肉眼所见浅了一百多像素——`已清理分区` 的图标**下面的文字**是子物体，只量本体取不到它的底边，看板于是仍然压住图标与那行字。现在 `Bottom()` 把该元素**及其所有子渲染器**都投影一遍取最深底边，子物体走同一套合理性校验（投到画面外、大得离谱的照样丢弃）。
- **对局档案收进一个文件夹**：`…\plugins\GTFOCombatPanel\CombatPanel-results\CombatPanel-results-<时间戳>.json`，不再直接散在插件目录里。
- 回归断言保持 **678**。

## 1.15.8

- **成功页地标测不到的根因修掉了：缺相机时的兜底。** 1.15.7 已经让成功页那段测量真的跑起来了（实机日志终于出现 `success region: …`），但两个地标都报 `unmeasurable` —— `已清理分区` 的分区白框/标题/四个分区图标是**世界空间物体、上方没有 Canvas**，而 `CM_PageBase.Camera` 在页面刚接上的那几帧还是 null，`TryScreenRect` 于是直接判「测不到」，看板退回屏高比例（`boardTop=230`），正好压住那排图标。现在相机缺失会去**找**：先 `Camera.main`，再取任意启用中的相机；仍然没有才放弃。矩形是否合理的校验一条没放宽，投到画面外或大得离谱的测量照旧被丢弃。
- 回归断言保持 **678**。

## 1.15.7

- **新增：每局结算数据自动存到本地，就在本模组 DLL 的同目录。** 每张结算页（成功／失败）写一份 `CombatPanel-results-<yyyyMMdd-HHmmss>.json`：版本、写入时间、结果、每位玩家的名次／名字／分数，以及看板上**逐行原样**的内容（含 `—` 与 `~` 标记）——不重算、不筛选，免得过些时候翻文件时把「没测到」误当成 0。
- 落盘目录取**程序集真实加载路径**：手装是 `BepInEx\plugins\GTFOCombatPanel\`，r2modman 管理下就是 `…\HawChow-CombatPanel\GTFOCombatPanel\`；都读不到才退回 `BepInEx\plugins\<模组名>`。目录与文件名各打一条日志。
- 一张结算页只写一次（以页面实例为键，重复落位、重复绘制都不会重复写）；写失败只打一条 warning，面板照常绘制。
- 回归断言保持 **678**。

## 1.15.6

- **成功结算页的看板落位修好了（根因，不是调坐标）。** `NeedsAttach()` 此前只看「页面在不在」，不区分**成功页还是失败页**；而成功页的位置只在准备阶段量一次，失败页却是每帧重算的。于是「先失败、后成功」时，看板带着失败页的坐标（实机日志 `boardTop=506`）画在成功页上，正好压住 `已清理分区` 的分区图标。现在两处一起改：**换一种结果页必定重挂**（记住上次落位是为哪种页面算的），并且**成功页的可用带子每帧重新测量**——页面本身会把完成分区与按钮动画淡入，某一帧量到的位置不该被带到另一帧。
- 落位规则不变：看板顶边在完成分区实测底边之下、底边不超过送大厅按钮顶边，空间不够时缩字号，绝不向上钳制去压图标。
- 回归断言保持 **678**。

## 1.15.5

- **打容器锁、门锁这类环境物件不再算成命中（也不再算成伤害）。** 实测：沙鹰的命中已经计上了，但 `Dam_EnemyDamageBase` 的子类里有一个 `Dam_StaticEnemyDamage` / `Dam_StaticEnemyDamageLimb`——容器锁、门锁这类静态可破坏物走的正是它，于是朝锁开枪被当成了「打中敌人」。现在两条同时判定：目标若是静态破坏物类型，或它的 `EnemyAgent Owner` 为空（场景物件身后没有敌人），这条记录整条跳过，伤害与命中一起不计。
- **非模组武器的命中计算不受影响。** 补命中那条路径的前提仍是「这次子弹伤害没有被任何射击窗口覆盖」——原版武器走 `Fire` → 射线 → 命中，永远有窗口，因此一次都不会进入新分支；它们仍旧只由射线路径计数。
- 回归断言保持 **678**。

## 1.15.4

- **沙鹰的命中补齐：普通命中与弱点命中分开。** 弱点不靠算法猜——伤害钩子拿到的就是那一根肢体（`Dam_EnemyDamageLimb` 派生自 `Dam_EnemyDamageBase`），`m_type == eLimbDamageType.Weakspot` 直接给出答案，本模组的 `OnEnemyLimbHit` 早就在用同一字段。现在从伤害事件补命中时顺手读出这个标志，普通命中与弱点命中分别入账，折进下一次 accuracy 更新时各自按「这一次实际用掉的命中数」夹住，装不下的留到下一次。弱点命中永远不会多于命中数。
- 回归断言保持 **678**。

## 1.15.3

- **沙鹰的命中改从游戏自己的伤害管线取。** 实测：EWC 公开的两条流（`AccuracyAPI` 三层、`ProjectileAPI`）对这把枪都不吐命中（`shots=1 fired/0 hit, groups=1/0, full=1/0`），所以任何只依赖 EWC 公开接口的做法都拿不到它，StatDisplay 的写法同理。但它的伤害本模组测得到（`副武器·伤害` 492.0），说明伤害走的是游戏自己的 `ReceiveBulletDamage`。现在：EWC 只负责「打了几发」（它对沙鹰的发射数是准的），**命中由伤害事件补**——没有被射击窗口覆盖的那次子弹伤害记一次命中，折进下一次 accuracy 更新；每次更新按 EWC 报的发射数夹住，命中永远不会多于发射。
- **队伍同步这条通道干净关停。** 实测拿到真因：`SNet.SetupCustomData<A>` 会为 A 构造 IL2CPP 指针存储，而托管 struct 没有——抛 `TypeInitializationException: Il2CppClassPointerStore`1`。即模组自定义类型**根本不可能**从这个入口发出（要另做裸字节通道）。既然做不到，就不再注册，也不再在日志与文档里留一句打不通的承诺；日志改为一行说明，所有行仍是本机观测。
- 回归断言保持 **678**。

## 1.15.2

- **沙鹰（EWC 弹丸类武器）的命中终于有数了。** 1.15.1 只在 EWC 的 `AccuracyAPI` 上取数，实测这把枪三层全为 0（`shots=1 fired/0 hit, groups=1/0, full=1/0`），说明 EWC 的精度系统没有覆盖它——Dinorush 的 StatDisplay 对这种情况另挂了 `ProjectileAPI.OnProjectileHit`。现在照做：EWC 精度不计的命中改从它自己的弹丸回调取，折进该玩家的下一次 accuracy 更新，按「这一次更新打出的弹丸数」夹住，装不下的留到下一次。数字仍是 EWC 自己的，不编造。
- **队伍同步那条改成「失败必须说清原因」。** 实测日志里一直有 `squad sync is unavailable on this build … Exception has been thrown by the target of an invocation.`，即 1.14.0 的客机同步**从未生效**（它按设计降级，不污染任何数字）。现在注册失败会把异常类型、消息与内部异常一并打进日志；查明之前这项能力**仍是关闭的**，`DATA-AVAILABILITY.md` 第六节已按此标注。
- 回归断言保持 **678**。

## 1.15.1

- **扫描行的名字改回「扫描效率」。** 值仍然是「首次标记数/扫描次数」两个数（如 `~2/6`），只是指标名按你的要求回到「扫描效率」。
- **EWC 武器的命中按 EWC 的三层计数取最宽那一层。** 上一版只读了 `FullShots`（逐次射击）这一层，实测沙鹰仍是 `9/0/0`；EWC 实际同时维护逐弹丸 `Shots`、逐组 `Groups`、逐次 `FullShots` 三层，命中记在哪一层取决于武器怎么做的。现在按「哪层有内容就用哪层」取值，并把三层原始数字打一条日志（`[DIAG] EWC accuracy levels: …`），下次现场能直接看出沙鹰的命中落在哪一层。
- 回归断言保持 **678**。


## 1.15.0

- **名字显示全名，不再截断到六个字符。** 只剥掉游戏自己会解释的 TextMeshPro 标记（与 1.13.1 同一条规则），其余全部保留；列宽按实测文字自适应，长名字不再被切掉半截。
- **扫描行改为「首次标记数/扫描次数」。** 两个数一起显示，例如 `5/2`：斜杠前是这个人的扫描仪**首次揭示**的敌人数，斜杠后是他总共扫了几次。机器人扫描取不到归属时整对前面带 `~`；一次都没扫过仍然显示 `—`。
- **模组／EWC 武器的命中拿不到，按 Dinorush 的 StatDisplay 那套接好了。** 原版武器每次开火的射线会经过 `Weapon.CastWeaponRay`，插件从那里逐弹丸计数；EWC 接管的武器不走这条路径，于是「发射数」靠弹药消耗兜底算了出来，「命中数」却因为**没有被射线开出的弹丸编号而被整条丢弃**（`ShotSample.Contact` 开头那句 `if (_pellet < 0) return;`），表现就是截图上的 `37 / 0 / 0` → `0.0%`。现在照 StatDisplay 的三步走：① 运行时用插件列表字符串判断 EWC 在不在（`IL2CPPChainloader.Instance.Plugins.ContainsKey("Dinorush.ExtraWeaponCustomization")`）；② 用 `weapon.GetComponent<CustomWeaponComponent>() != null` 认出 EWC 武器，本模组**主动不碰**它们（`BeginFire` 直接返回），避免和 EWC 自己重复计数；③ 订阅 EWC 自己的 `EWC.API.Accuracy.AccuracyAPI.OnAccuracyUpdate`，它每次射击直接给出「打了几发弹丸 / 命中几个肢体 / 其中几个弱点」（`WeaponDelta.FullShots`），落到和原版武器同一行，**精确、不带 `~`**。所有碰 EWC 类型的成员都标了 `[MethodImpl(NoInlining)]`：EWC 不在时它的程序集根本不会被解析，`EwcBridge.cs` 整个用 `EWC_PRESENT` 编译掉，行为与之前完全一致。运行时依赖仍只有 BepInEx。
- 兜底仍然保留：万一某把枪的射线本机看不到而 EWC 又没接管它，改由**射击窗口**补开第一个弹丸（窗口本身证明这一枪打了），这一行会带 `~`，不伪装成实测值。
- `[DIAG] Fire captured` 现在带上武器名、武器类、射线数、命中数、弹药消耗，以及是否走了兜底估算，下次现场一眼可定位。
- 回归断言 665 → **678**。


## 1.14.0

- **客机现在能看到全队的真实数据——前提是两端都装本模组。** 主机是唯一同时看得到每个人开火、背包与伤害的机器，它把每位玩家的一份快照发给回应过握手的对端；客机照旧精确测自己那一行，并用主机发来的数字填满其余各行。**只让主机单方面装模组做不到**：快照是模组自定义数据，没装模组的一端既没有解析器也注册不了这个类型，收不到、也解不开。
- **握手由主机发起、客机只应答。** 主机每 2 秒给尚未表态的槽位各发一次 `Hello`（带协议版本号），应答过的对端才进入收件名单，那之后不会再被打扰。客机从不主动开口，所以**主机没装模组时整个大厅一条包都不会发**，客机行为与 1.13.1 完全一致。
- **本机那一行永远不被覆盖。** 收到关于自己的快照直接丢弃：这一行在本机是实测，在主机只是估算。
- **快照是覆盖写入，不是累加。** 主机那一份代表"这名玩家此刻的全部事实"，累加会把两台机器都看到的伤害算两遍。未观测的项照旧落到 `—`，不会因为同步反而变成 0。
- **全队伤害占比在客机上从 `—` 变成真实百分比**：主机把全队总伤害随快照一起发出，客机不必再用自己那一列去除以全队。
- 快照还带主/副武器的 archetype id 与名称（工具、近战两格只带名称），所以客机结算看板上的装备名与主机一致，而不是退化成 `GearStandard` 这类槽位名。
- **降级与自检。** 自定义数据类型注册失败、或对端协议版本对不上时，只打一条 warning 并退回 1.13.1 的行为；首次握手、首个对端、首次收发各有一条 `[DIAG] squad sync …` 日志，实机一眼可判。
- 回归断言 633 → **665**（新增 32 条：快照编解码、覆盖式写入不累加、未观测不留 0、本机行拒收、UTF-8 名称跨包与码点边界截断、capture→apply→capture 往返一致）。


## 1.13.1

- **名字里的富文本标记不再被当成名字打印。** 玩家名允许带 TextMeshPro 标记，实机日志里就有一个 `<#fa0>"<#0ff>Brav0<#f00>"`。表格绘制时 `richText` 是关的，于是「取前六个文本元素」的截断把标记切出一截前缀，结算看板第三名此前显示的就是裸的 `<#fa0>`。现在先剥掉可识别的标记（`<#rrggbb>`、`<color=…>`／`</color>`、`<b>`、`<i>`、`<size=…>`、`<sprite …>`、`<br>` 等），再按可见文本元素截到六个：同一个名字现在是 `"Brav0`。不成对的 `<` 仍按字面保留；名字全部由标记组成时输出空串，不会再让 `SubstringByTextElements` 抛异常。
- 回归断言 627 → **633**（新增六条名字用例，覆盖实机那名玩家、成对颜色标记、`<br>` 不能拆行、只由标记组成的名字、字面尖括号与未识别标记）。


## 1.13.0

- **结算看板的安全区域改成量出来的。** 成功页不再用「屏高 × 0.16」这个固定分数，而是读页面自己的两块地标：**完成分区**（分区底板、分区标题、四个分区图示）与**送回大厅按钮**，看板落在两者之间那条带里。两侧都读不到时才退回原来的分数，并且仍然只让开页面顶部，不会盖在量出来的元素上。字号与行距随这条带的高度缩放（渲染网格最多缩到 0.45 倍），因此 1920×1440、2560×1440、1280×720 下四个人的数据都在，不靠裁掉第三/第四名来腾地方。日志 `[DIAG] success region: completion=…, lobbyButton=…, boardTop=…, room=…`。
- **战斗数据按真正开火的那把枪归属。** 游戏给每一条子弹与近战伤害记录都带上开火武器的 `gearCategoryId`，插件现在用它把伤害、命中与友伤落到那把枪上，而不是落到「此刻手里拿着什么」。改枪之后才落地的穿透弹与延迟弹丸因此不会再算到新换的武器上。副作用是命中率与友伤也一起归位，因为三者走同一条伤害入口。
- **模组武器（含 EWC）不依赖任何第三方模组即可归属。** EWC（`Dinorush.ExtraWeaponCustomization`）的武器可能不暴露自己的 archetype id，插件改为用 `ItemEquippable.GearCategoryData.persistentID` 与伤害记录里的 gear category 配对；一个 category 在本机对应多把枪时**不做猜测**，退回「手里拿的那把」。这样运行时依赖仍然只有 BepInEx 本体。原先预留的 `PelletHitLedger` 已删除：它需要一个原版数据里不存在的「子发射稳定 ID」，在只依赖 BepInEx 的前提下没有任何数据能喂给它。
- **评分重新校准。** 救援队友权重 1.5 → 1.0，弱点率 0.7 → 0.55，命中率 0.6 → 0.35，其余不变，顺序与团队贡献优先的设计不变。仅救援 1 人的玩家因此不会再拿到最高名次，也拿不到「妙手回春」；救援次数达到门限（默认 2）后照常计分并在数据行里如实显示。
- **命中率带上置信度。** 命中率按「已发射弹丸数 ÷ 20」折算，最多 1 倍：3 发全中不再压过 100 发 80%。同一发射量下命中率越高得分仍不倒退（50%、60%、70%、80%、90% 五个档位已断言单调）。
- **旧默认权重自动迁移。** 配置文件里还留着 1.12.1 那组默认值（`1.1,1.2,0.9,1.5,0.7,0.6,1.4,1.3,0.9,0.7`）时，加载时自动换成新的默认值并打一条日志；任何手改过的权重原样保留。
- **扫描行改名「首次标记」并按次数计分。** 结算看板该行此前显示「首次揭示数 ÷ 扫描次数」的比值，现在直接显示**首次揭示的敌人数**（尝试次数只作展示），因为它比比值更直白也更难被重复扫描稀释。
- **未观察到的数据不再显示成 0。** 命中率、弱点率、伤害、友伤、弹丸数在没有任何观测时一律显示 `—`；只有「确实观测到、结果就是 0」才显示 `0`。新增 `DATA-AVAILABILITY.md`，逐项写明姓名、装备、命中率、敌人伤害、友伤、队友统计与全队伤害占比在「主机装了本模组 / 主机没装」两种情况下的来源、准确度与限制。
- Thunderstore 图标换成 1254×1254 粉色角色图。
- 回归断言 454 → **627**，Release 构建 0 警告 0 错误。仍未实战验证：成功页安全区域在真实转场中的落点、EWC 武器在实战中的 gear category 归属、客机面板内容、失败页淡入透明度同步。


## 1.12.1

- **机器人扫描的归属改成精确取值。** 1.12.0 靠“标记中心一米内唯一携带追踪仪的机器人”猜归属，而四人局里三个机器人都带追踪仪，实机必然失败（现场日志：`bot tag observed but no unique nearby bot bio-tracker owner resolved`，四人扫描效率全为 `—`）。反编译确认 `EnemyScanner.BotTag` 是静态方法，全游戏只有**一个**调用者：机器人自己的 `Player.PlayerBotActionUseEnemyScanner.UpdateStateScan()` 实例方法，它的 `m_agent` 就是该机器人。插件现在钩这个实例方法，在它执行期间发布 owner、返回即清除，静态 `BotTag` 因此拿到确定的那一个机器人；只有读不到时才退回原来的近距离规则。未归属时的诊断也会打印候选数与最近距离，成功时打印归属来源。
- **失败页的“单人存活”不再偷偷计分。** 这一行在失败页显示 `—`，但评分此前仍把它的权重算进总分；现在失败页显示与评分一起关闭，口径一致，不会再出现“看不见的加分”。
- **补给链路补上可观测性。** 弹药给予、弹药包回调、回血三条入口首次触发各打一条日志；此前一次补给都没发生时日志完全安静，无法区分“没人补给”和“读不到数值被跳过”。
- 454 条回归断言通过，Release 构建 0 警告 0 错误。真实对局仍需确认新的归属钩子在实战中命中（日志 `[DIAG] bot scan action observed` 与 `[DIAG] bot tag credited`）。

## 1.12.0

- **扫描效率只认首次揭示。** 全队共享一本揭示账本：某个敌人第一次被扫上生物追踪仪的那一次扫描记一分，之后无论谁再扫同一个敌人，都只增加扫描次数、不再增加揭示数。重复标记别人的目标不再刷分，扫描效率（首次揭示数 ÷ 扫描次数）只会被重复扫描拉低。
- **近战推击打断攻击计入硬直。** 推击在游戏里走自己的链路（`PushDamage` → `ReceivePushDamage`），从不经过近战伤害入口，也不造成伤害，因此钩子改在推击入口、在游戏处理推击之前读取敌人当时的攻击状态：打断正在进行或正在蓄力的攻击就记一次硬直。同一帧内同一敌人的重复上报只记一次；致死反应与无攻击状态一律不计。
- **硬直按“被打断的攻击次数”计**，不再累加伤害数值。
- **补给效率改成每次使用的有效量 ÷ 应有量的平均值**，记在使用者名下；自己给自己用同样计入，拾取不计入分母，溢出按 0% 计。旧的“相对量 ÷ 拾取容量”口径及其补丁已删除。
- **零分玩家固定“战地游客”。** 显示分正好是 0.0 的玩家拿到固定且可重复的负面称号；其他并列玩家仍然各自拿到不同称号。
- **击杀分类用完整文字标注**：小怪击杀 / 精英击杀 / BOSS击杀，结算表始终分行。
- **默认权重改为团队贡献优先**：总伤害 1.1、硬直 1.2、击杀 0.9、救援队友 1.5、弱点命中率 0.7、命中率 0.6、补给效率 1.4、扫描效率 1.3、单人存活 0.9、阵亡 0.7（越少越好）。配置文件里仍可改成任意十个非负数。
- **结算底板更透明**：底板 0.50、行带 0.020、分隔线 0.12。
- 450 条回归断言通过，Release 构建 0 警告 0 错误。真实对局的验证边界：推击在实战中的实际触发、跨玩家重复标记的去重、原生字体创建、失败页淡入同步仍需进游戏确认；仓库里的模型预览不是游戏截图。
## 1.11.1

- Fix the silent failure-board suppression path: unavailable title geometry now uses a logged screen-space fallback rather than skipping the entire table. Known hidden headings still wait, and known heading alpha is preserved. Add stage diagnostics for visibility, measurement, missing counters and fit failures.
- Bypass `Font.CreateDynamicFontFromOSFont`, whose current local Interop helper calls a missing Font constructor. Create the Font through its existing default constructor and invoke `Internal_CreateDynamicFont` directly.
- 414 regression assertions pass. Local installation hashes are checked separately from packaging. Actual rendered results and font creation remain gameplay checks.

## 1.11.0

- Reworked settlement readability: a dark plate, alternating rows, section rules, stronger names and scores, left-aligned descriptive cells and a shared right edge for numeric cells. Multi-value cells use measured ` / ` separators; the HUD retains field slots.
- Scores use podium colours only, with no gold/silver/bronze words. Kill tiers are labelled in both merged and split modes; fresh configurations default to split tiers. Existing configuration is preserved.
- Failure placement uses the menu camera and visible TextMeshPro heading. The board follows heading alpha and stays below its rendered bounds; negative offsets cannot move it over the heading. Insufficient room is not resolved by covering the heading.
- Human bio-tracker accounting uses one tag-attempt edge ledger and one enemy-instance identity set, sampled around `UpdateTagProgress` and by the frame observer. Passive radar growth is not a scan attempt.
- Bot scanning listens to `BotTag` only, not `BotGetScanResult`. It accepts only a unique nearby bot carrying a tracker and groups callback bursts using tag duration. Attribution/timing are still estimates, shown with `~`; unresolved events remain unavailable.
- 404 regression assertions pass. Actual rendered transitions and the one-human/three-bot scan case remain unverified in gameplay. Model preview is not a game screenshot.

## 1.10.0

- **The top three rows of the board are the player's place and name, the score and the sentence.** The old layout wrote the name twice: once on a rank strip and once on a row of its own. The duplicate is gone, the score moved up from the bottom of the block to the second row and the sentence to the third, so the four gear slots and the two weapons' figures follow straight after and the descriptive block is one row shorter (thirteen fixed rows, a separator and the ten metrics: 24 rows, 26 with the kill tiers split).
- **No two players wear the same sentence.** The evaluation now runs from the top of the board down: a player takes the sentence of the metric they lead the squad in outright that they contributed most to, and when somebody above them already wears it they step down their own list to the next one still free. A player who leads nothing ends up with a sentence of their own rather than sharing the neutral title with everyone else.
- **The result pages' own blocks are really gone this time.** Switching a block off is not enough: both pages animate their content in over several seconds and switch it back on as they go, which is why the artifact inventory kept coming back. The blocks are therefore also moved right out of the page, and the whole thing is re-applied on every frame the page is up rather than once per poll. `Results/ShowSuccessArtifacts`（默认 false = 隐藏）与 `Results/HideVanillaFailBlocks` still put them back, and this is the same problem and the same workaround that StatDisplay documents.
- **The failure board keeps clear of the failure message.** The message is measured through the camera that renders the page and the board is placed in whichever of the two gaps it leaves is the larger, so the board no longer lands on top of it. If it cannot be measured the board falls back to the place it has always used, and `Results/OffsetY` still nudges it either way.
- **A stagger is an interrupt and only an interrupt.** The row now needs the enemy's attack to be under way and not yet finished, and it will not count a kill: the hit reacts that report a death are rejected, and so is any blow that takes the last of the enemy's health, because a corpse that stopped moving was not interrupted. When the enemy's own attack state cannot be read the row stays empty rather than counting hits that interrupted nothing. `Scoring/StaggerNeedsAttack` turns the attack requirement back off.
## 1.9.0

- **The result screens are now an influence board.** Success and failure no longer print the plain per-weapon table; they print a board whose rows are fields and whose columns are players, ordered by a composite score out of 100. Each player gets a place, a sentence, the four gear slots they carried, both weapons' damage/share, hit/weakspot and pellet figures, and then the ten scored metrics below.
- **Ten metrics, each with a weight and a gold star.** Total damage (1.5), stagger interrupts (1.4), kills (1.3), revives (1.2), weakspot rate (1.0), hit rate (0.8), supply efficiency (0.9), scan efficiency (0.9), lone survivor (1.0) and deaths (0.8, reverse). The squad's outright leader in a metric has its cell tinted gold; a tie tints nobody. The score row is coloured gold, silver, copper, then plain white.
- **Kills are graded from the enemy's own maximum health**, so a modded enemy is graded by what it is rather than by a name list that would go stale: below `Scoring/KillMinorMaxHealth` (120) is a minor kill, below `Scoring/KillEliteMaxHealth` (1000) an elite, above it a boss. A boss is worth three minors and an elite two, and `Scoring/SplitKillTiers` prints the three classes on their own rows instead of one merged row.
- **A sentence per player**, taken from the metric they contributed most to and only when they lead the squad in it outright; a player who leads nothing is the squad's `团队中坚`.
- **Support kits are lifted.** A player whose class tool matches `Scoring/SupportToolNames` (bio tracker, glue gun, lock melter, C-foam) gets `Scoring/SupportRoleFirepowerBonus` (1.25) on the fighting metrics and `Scoring/SupportRoleUtilityBonus` (1.25) on the support ones. Set either to 1.0 to switch it off.
- **The vanilla blocks the board replaces are switched off in place**, one at a time and each in its own guard: the artifact inventory, the four prisoner report cards and the checkpoint usage on the success screen, the artifact inventory on the failure screen. `Results/ShowSuccessArtifacts`（默认 false = 隐藏）与 `Results/HideVanillaFailBlocks` put them back without recompiling. Nothing inside a report card is ever repositioned and no vanilla text object is ever written into.
- **Six new Harmony hooks** feed the metrics the damage and accuracy patches could not already reach: `ProcessReceivedDamage` (stagger), `InstantDead` and `EnemyAgent.OnDead` (kills, both feeding one de-duplicated ledger), `Interact_Revive.TriggerInteractionAction` (revives), `PlayerAgent.GiveAmmoRel` (supply handed out) and `ResourcePackPickup.OnInteractionPickUp` (the capacity it came from). Who is still standing, who is the last one standing and what the bio tracker has revealed are polled from the per-frame state observer instead, so no patch is spent on a signal that only ever needs comparing with its own previous value.
- Every hook logs the first time it fires, and every one that cannot read its input logs once and skips itself rather than throwing into the game. The two assumptions that only the real game can settle -- whether the bio tracker's blip array clears between sweeps, and whether a resource pack's capacity is the same unit as the relative amounts a player hands out -- are guarded so a build where they do not hold shows a dash instead of a wrong score.
- The in-level HUD table is untouched: same columns, same headers, same share arithmetic, same name colouring and right alignment, same `—` placeholder, same position under the flashlight icon.

## 1.8.2

- **Narrower columns.** The space surrounding every cell was cut by more than a third: the whitespace between two neighbouring columns went from 1.067em to 0.625em. That figure is the padding of both cells plus the gap between them (`PaddingFactor` 0.45 → 0.27, `GapFactor` 0.55 → 0.30), and the whole table follows it at every density.
- The four column floors whose header is the widest thing they hold came down with it: friendly fire 3.4 → 2.65em, accuracy and weakspot 4.6 → 3.05em, damage/share 7.0 → 6.0em (3.5 → 3.0em per field). A floor is only a minimum — a column still grows to whatever its widest cell measures — so a lower floor can never truncate a value; it only stops the column reserving room its header never used.
- The `总弹丸 命中 弱点` triplet keeps the spacing that was called "about right": its field gap factor is still exactly `0.60` and its column floor is still `6.8em`, and the suite asserts both of its distances are identical to 1.8.1 to within 1e-4.
- Nothing else moved: same columns, same headers, same share arithmetic, same name colouring and right alignment, same results layout, same `—` placeholder.
## 1.8.1

- **No slashes in the panel.** The merged columns are no longer held apart by a drawn `/`: the fields sit side by side, separated by a gap that is a fraction of the glyph size. `伤害/占比` and `总弹丸/命中/弱点` became `伤害 占比` and `总弹丸 命中 弱点`, so both merged columns are narrower and the table takes less of the screen.
- The result blocks follow, so no `/` appears anywhere in the mod's text any more.

## 1.8.0

- Merged columns are split into measured field slots: the damage/share figures and the pellet triple each keep one right edge per field from row to row, instead of the whole group being pushed around by the widest value.
- The pellet header qualifies "total" only, which is two characters narrower.

## 1.7.0

- Placed against the native flashlight icon: its screen rectangle is measured through the HUD's own camera until it holds still, then frozen, so the table sits next to the gear column and stops swaying with the view.

## 1.6.0

- Default position moved to a right-edge anchored fraction.

## 1.5.0

- The table moved to IMGUI in window pixels: rendered, immobile, and always fully on screen.

## 1.4.0

- Placed inside the game's HUD hierarchy. It rendered, but inherited the HUD's parallax and its right-hand columns were clipped by the screen edge.

## 1.3.0

- A canvas owned by the mod. It was sized correctly but produced no pixels at all.

## 1.2.0

- Parented into the HUD hierarchy and positioned through a screen-to-local conversion on the wrong camera. The table was displaced and skewed.

## 1.1.0

- Standalone build: player damage, friendly-fire loss, projectile accuracy and weakspot rate, per player and per weapon.

## 1.0.0

- Initial local build.
