# CombatPanel 1.19.101

## 用途

CombatPanel 是独立的 GTFO 战斗统计面板，局内查看战斗数据，成功或失败结算查看队伍贡献。包依赖为 `BepInEx-BepInExPack_GTFO-3.2.4` 与 `HawChow-HawCore-1.3.25`；面板 DLL 最低要求 HawCore 1.3.24 及以上（`BepInDependency` 声明 `>=1.3.24`），分发清单依赖使用 1.3.25，未降低 DLL 的最低要求。EWC（ExtraWeaponCustomization）是可选集成，不是依赖。

源码仓库 [GitHub — hawchou1995/GTFOCombatPanel](https://github.com/hawchou1995/GTFOCombatPanel)

[青橘社区反馈](https://qingju.me) 与 [小黑盒开黑频道](https://chat.xiaoheihe.cn/in1wpsjd)

用模组包管理器搜索 `CombatPanel` 安装到 GTFO profile，会自动带上依赖。手动安装时先把 BepInEx 装进 GTFO 目录，再把包内 `BepInEx/plugins/GTFOCombatPanel/` 整个目录原样放进同一路径。需要共享统计的机器装好同一版本的 HawCore；CombatPanel 只是本机查看界面，队友不必安装。

## 功能详情

### 权威击杀共享

主机装有新版 HawCore 且与接收方完成握手时，战斗面板与击杀播报共用同一份击杀归属，主机与接收方都支持时才生效，同一个敌人只算一次击杀，不再各自记录造成重复或漏算。地雷、哨戒炮等能确认来源的击杀优先记到真正打出的玩家，只靠短时间猜测归属的爆炸不会误记给别人。客机已收到主机战斗面板发来的击杀数据时只以主机数据为准，不会把同一条击杀再加一遍。主机只装新版 HawCore 时，面板显示同源的击杀结果，但不会把本机估算当成权威数据发给队友。旧版或缺少新版 HawCore 时仍按原有方式统计，核心热重载或开关切换时自动回到原有统计，伤害、爆炸、工具和补给等其他统计不受影响。

### 后台共享与关闭面板

战斗统计的采集、账本、医疗结算与 Squad v8 收发由 HawCore 在后台统一运行，面板只负责界面。关闭面板、按 F8 隐藏或关闭模组界面都只关闭界面显示，不会停止后台采集、不会清除本局数据，也不会中断与队友的数据交换。再次打开界面时会读取最新设置并显示当前统计。面板 DLL 最低要求 HawCore 1.3.24 及以上（`BepInDependency` 声明 `>=1.3.24`），本轮分发清单依赖 `HawChow-HawCore-1.3.25`。联机补给次数按主机汇总、本机直报和医疗施用者凭据合并。旧版面板 1.19.99 保留原有显示能力；扩展的消耗分项和本机本轮医疗零次显示需使用当前面板 1.19.101，并与 HawCore 1.3.24 及以上配套，推荐 HawCore 1.3.25。HawCore 1.3.25 仍兼容旧版面板 1.19.99。建议参与共享的玩家都更新 HawCore。旧端仍能用原有 v8 交换，不能保证所有旧端提供新的零证明。核心热重载或内部接口不可用时仍按原有降级路径处理。同机混装已确认有风险，本机装了 CombatPanel 的，请将 HawCore 与 CombatPanel 同步更新，不要保留早于 1.19.99 的旧面板，以免它仍单独采集和发包。

### 局内 HUD

F8 显示或隐藏。默认列为玩家、伤害与占比、友伤、命中率、弱点率、总弹丸、命中、弱点、穿透率。伤害只含敌伤，占比按已观测队伍敌伤计算。`~` 表示估算或分母只覆盖已获得的数据，无观测显示 `—`，不按伤害反推命中或弱点。武器行占比使用该武器敌伤，玩家总伤可包含工具，因此两把枪占比之和不一定等于玩家总占比。

穿透率是每颗命中弹丸平均命中的不同敌数，同一颗弹丸同一敌人只计一次，空弹不进分母。无已证样本显示 `—`，绝不写 0，1.19.79 及更早的对端不发这条数据，其行按未知显示。可选的 EWC 实体弹丸如涡轮电浆枪同样按每枚弹丸首个有效不同敌人先出现时写 `1/1`，后续不同敌人只加分子写回玩家总计与对应武器。同一枚弹丸已入账 `1/1` 后再遇到未知键时，已入账结果保留不回撤，之后的新不同敌人不再计入。未知键先出现时该弹丸没有已证样本，之后即使出现可读敌人也不入账，穿透按此前已证样本为准。EWC 只在存在时经反射接线，无硬依赖。

![局内战斗面板](https://raw.githubusercontent.com/hawchou1995/HawChow-Mod-Assets/main/GTFOCombatPanel-panel-screenshot.png)

### 局外结算

成功与失败均显示固定布局的影响力矩阵，按综合评分降序排列，工具动作和工具统计只在结算显示。结算指标包括总伤害、硬直、击杀、救援、弱点率、命中率、补给效率、工具效率、独存、倒地、友伤、近战击杀与触手击杀。结算页的命中率与穿透率行一格两字段，原命中率在前、总穿透率在后，主副武器弹丸格在三个原数字后紧跟该槽自己那把枪的穿透率。穿透率只展示，不进评分。

击杀可分小怪、精英与 BOSS，基础价值分别为 0.5、1 与 1.5，分档称号只分解同一击杀评分，不重复加分。友伤伤害不超过容差（`scoring.json` 的 `FriendlyFireGrace`，默认 10，范围 0–1000）时按 0 计入评分，友伤致倒次数不受容差影响，照常计入，仍可能因此被评「敌我不分」。超过容差的伤害照旧按全队最大友伤归一惩罚。

炮台显示发射、有效命中和工具敌伤。绊雷显示工具部署、回收、触发及工具敌伤，消耗品野雷只归部署者总伤，不加入工具部署、触发或当前工具行。胶枪显示真实弹丸发射、命中和胶住敌人等已有统计。扫描仪持有者上报的实测次数优先，包括已确认的零次，没有实测次数时客机可以显示房主按确认标记分组的轮次估算，估算行带 `~`，两种来源都缺失时显示 `—`。首次标记和累计标记独立统计，候选目标不计入确认标记。近战只认近战伤害，Push 不算，触手击杀按游戏原生的 `IsScout` 身份判定。

沉睡是致死前明确观察的状态，无法判定保留未知，未知无额外加成，不冒充清醒或沉睡。弹药包、工具包和血包的使用次数归实际受益者，自用一次记给自己，给队友用一次只记给队友。主机汇总、本机直报和医疗施用者凭据合并计算，A 给 B 用只记在 B 名下。血包栏显示已确认的次数，记录完整并确认整局未用时显示 `0`，确实缺报的零值仍显示 `?`，普通回血不计作血包。消耗确认与补给效率分开显示，补给效率归施用者，按每次实际有效量除以应有量后取平均，医疗按受者的生命上限计算应有量，消毒剂不参与平均，也不会产生血包次数。多个来源指向同一笔消耗时不重复累加。失血只累计伤害回调中的实际生命损失，治疗不抵扣，上限变化本身不算失血。

![结算看板（历史版本截图，展示布局）](https://raw.githubusercontent.com/hawchou1995/HawChow-Mod-Assets/main/GTFOCombatPanel-settlement-success.png)

### 结算板的落位与字号

默认结算看板只看窗口分辨率。主机、客机、成功与失败共用同一条带，上沿为窗口高度的 25%，下沿为 80%，表格底对齐。720p、1080p、1440p 分别使用 8px、12px、16px 字号。标题、图标、等待提示与原生按钮的几何不决定表格的位置、字号或显隐，原生按钮仍按原方式响应点击。滚轮只滚动放不下的整行，玩家姓名行保持固定。F8 显示或隐藏看板。结算页按一次 F8 收起板子并恢复原版页面，再按一次交回自动判定，客机失败页量不到合适位置时保留原版页面并稍后重测，板旁鼠标开关也等提示真正画出来才出现。

想自己指定字号和位置时在 BepInEx 的 `.cfg` 里打开 `[Results] FixedLayout = true`，再用三个键指定，主机与客机、成功与失败共用。

- `FixedFontPixels`（默认 `18`）是实际屏幕像素字号，小数四舍五入到整数像素，有效范围 `1`–`240`，写 `5` 就是 5px，不会被抬到可读下限。
- `FixedAnchorX` 与 `FixedAnchorY`（默认 `0.5` / `0.8`）是表格底边中点的位置，两个值都是窗口尺寸的比例，左上角是 `(0,0)`，X 向右增大、Y 向下增大。表格从底边中点向上生长，人数或内容宽度变化时保持这个比例锚点，有效范围 `0`–`1`。
- 锚点是中点或边，所以 `FixedAnchorX = 1` 会让表格有一半在屏幕外并被拒绝，把 X 调回接近 `0.5` 即可。字号不在 `1`–`240`、锚点不在 `0`–`1`、窗口尺寸不可信、该字号量不出表格或矩形跑出屏幕时都不画板、不改配置值、也不隐藏原版块，只写一行诊断说明原因。固定模式按配置的字号和锚点正常绘制，不因重叠而变淡或挪动，滚轮和 F8 仍可用。

### 结算记录

每张成功或失败页写成一份 JSON 记录，主档存在游戏持久数据目录下的 `CombatPanel-results\`，文件名带毫秒时间、局次、Rundown 与关卡以及成败，旧插件目录里的历史记录首次使用时一次性导入。同时会在本模组 DLL 旁的 `Results\` 写一份同样内容的副本，方便直接找到或发给别人。两份内容一致，随同一块屏的数据一起刷新，写副本失败只影响副本，主档照常。已有同名文件不会被覆盖，重名自动加数字后缀，玩家删掉副本后不会自动重建。`Results\` 不参与历史导入，也不会被扫描或回填。本模组从不自动删除这些记录，只有玩家自己删除才会消失，升级和重装都不会动它们。

## 配置

评分配置位于游戏持久数据目录下的 `CombatPanel-config/scoring.json`（GTFO 即 `…\AppData\LocalLow\10 Chambers Collective\GTFO\CombatPanel-config\scoring.json`）。只在缺失时写入一次，插件目录里的旧副本首次使用时自动导入，此后以持久目录为准。手改过的配置不会被覆盖，也不会被安装或更新包换掉，写错的内容整份判为无效并保留上次有效值，缺失字段使用默认值。

```json
{
  "SleepingKillMultiplier": 2.0,
  "Titles": {
    "Damage": { "Title": "火力核心", "Description": "总伤害突出领先" },
    "MinorKills": { "Title": "杂兵清道夫", "Description": "小怪击杀贡献领先" },
    "EliteKills": { "Title": "精英猎手", "Description": "精英击杀贡献领先" },
    "BossKills": { "Title": "首领终结者", "Description": "BOSS 击杀贡献领先" },
    "TeamPillar": { "Title": "平平无奇", "Description": "没有突出领先的有效项目" }
  }
}
```

称号最多 16 字符，描述最多 96 字符，保留默认文字时随语言设置切换。`ZeroScore` 为旧配置保留项，本版不会绕过 top 规则强制授予零分称号。

分配顺序按总评分降序，同分按稳定玩家身份顺序，只取启用、权重非零、有有效数据且独占 top 的项目。并列与全零不产生领先，倒地和友伤要求真实负面最严重，按正向与负向实际贡献绝对值选最大候选，重复称号由排序靠前者先得，其余尝试下一候选。无候选时按名次收尾，第一名含并列第一拿「全能中坚」，其余拿中性称号「平平无奇」，这两句都不占位、可以重复。有单项独占的第一名仍拿那一项，不会被改判「全能中坚」，全队显示分都是 `0.0` 时一律中性。

默认权重为 `TotalDamage .95, Stagger 1.40, Kills .70, Revives .28, WeakspotRate .44, Accuracy .28, SupplyEfficiency .78, ToolEfficiency .80, LoneSurvivor 1.60, Downs .55, FriendlyFire .75, MeleeKills .55, ScoutKills .60`。评分限制在 0–100，无数据、失败独存、禁用项目不制造有效贡献。工具效率的评分来源仍为扫描首次标记，其他工具统计只是显示，不暗中增加权重。

BepInEx 配置文件为 `BepInEx/config/HawChow.GTFOCombatPanel.cfg`，升级时保留已有文件，新配置项在下一次游戏加载时自动补齐。主要节与键如下。

- `General` 节的 `Language`（默认 `zh`）与 `Density`（默认 `compact`）控制语言与紧凑度。
- `Panel` 节的 `ShowPanel`（`true`）、`ToggleKey`（`F8`）控制面板显隐与按键。F8 同时写回 `ShowPanel` 与 `ShowResultOverlay` 并永久保存。
- `Columns` 节的 `ShowDamage`、`ShowFriendlyFire`、`ShowAccuracy`、`ShowWeakspot`、`ShowProjectiles` 均默认 `true`，控制列开关。
- `Layout` 节的 `AnchorToFlashlight`（`true`）、`PositionX`（`-0.03`）、`PositionY`（`0.365`）、`OffsetX`（`0`）、`OffsetY`（`0`）、`FontSize`（`17`）、`PanelOpacity`（`0.28`）控制局内面板位置与底板浓淡。0 为完全透出游戏画面，1 为实心板，结算影响板不受 `PanelOpacity` 影响。
- `Results` 节的 `ShowResults`（`true`）、`ShowResultOverlay`（`true`）、`OffsetX`（`0`）、`OffsetY`（`0`）、`SuccessFontScale`（`1`）、`FailureFontScale`（`1`，范围 0.5–2.0）、`ShowImpactBoard`（`true`）、`ShowSuccessArtifacts`（`false`）、`ShowSuccessPlayerReports`（`false`）、`HideVanillaFailBlocks`（`true`）、`FixedLayout`（`false`）、`FixedFontPixels`（`18`）、`FixedAnchorX`（`0.5`）、`FixedAnchorY`（`0.8`）控制结算看板与固定模式。关掉 `ShowResultOverlay` 后结算页保持游戏原样，不再回退旧统计表。`SuccessFontScale` 与 `FailureFontScale` 是手动倍率，滚轮只滚动表格，不再改这两个键。
- `Scoring` 节的 `ScoringFile`（`true`）、`Weights`、`SupportToolNames`、`SupportExcludedTools`、`SupportOtherTools`（`true`）、`SupportRoleFirepowerBonus`（`1.15`）、`SupportRoleUtilityBonus`（`1.0`）、`SplitKillTiers`（`true`）、`KillMinorMaxHealth`（`120`）、`KillEliteMaxHealth`（`1000`）、`StaggerNeedsAttack`（`true`）控制评分回退与工具规则。`ScoringFile` 关闭或文件不可读时 `Weights` 生效。

`scoring.json` 还可配置 `Guidance`、`EnabledMetrics`、`MinorHealth`（`120`）、`EliteHealth`（`1000`）、`MinorKillWeight` / `EliteKillWeight` / `BossKillWeight`（默认 0.5、1、1.5，必须单调不减）、`SleepingMeleeKillMultiplier` / `SleepingScoutKillMultiplier`（默认 2，范围 1–10）、`FirepowerBonus`（默认 1.15，≤1.3）、`UtilityBonus`（默认 1.0，≤1.3）、`SupportToolNames[]`、`ExcludedTools[]`、`OtherToolsAreSupport`（默认 true）、`RescueFloor`（默认 2）、`AccuracyConfidencePellets`（默认 20）、`FriendlyFireGrace`（默认 10，范围 0–1000）、`Titles` 与 `Reasons`。

`.cfg` 与 `scoring.json` 都支持热重载，文件保存约 0.3 秒后在主线程自动生效，语言、紧凑度、列开关、字号位置、权重与工具规则立即重算，无需重启。Windows 的文件监听偶尔会漏事件，若改了配置没反应，再存一次即可。

## 限制

- 包依赖为 `BepInEx-BepInExPack_GTFO-3.2.4` 与 `HawChow-HawCore-1.3.25`；面板 DLL 最低要求 HawCore 1.3.24 及以上（`BepInDependency` 声明 `>=1.3.24`）。EWC 是可选集成，公共 DLL 始终带无程序集强引用的运行时弹丸桥接，无 EWC 也可加载，接口契约按已检查的 EWC 版本验证，不保证任意第三方改版行为。
- 多人快照协议为 `v8`，与旧协议明确不兼容，旧协议包会被拒收。
- 每台机器独立评分，不将本地权重强加给队友。快照传输观测数据，主机负责其可测的伤害，玩家本人提供其本机命中、补给和扫描。没有数据来源的字段仍可能为空，主机连 HawCore 都没有安装时，装了模组的客机之间只共享可观测子集，`~` 不表示完整全队实测。称号与综合评分同样由本机判定，两端 `scoring.json` 不同时同一局里各端可能看到不同的称号。
- 主机与接收方都支持新版击杀归属并完成握手时共享权威击杀，旧版主机或缺少新版核心时保留原有统计与本地估算，并非所有对局都生效。主机只装新版核心时面板显示同源击杀结果，但不会把本机估算当成权威数据发给队友。
- 结算板落位与字号、滚轮滚动以及扫描与补给归属的显示受游戏窗口、配置和原生回调影响；数据缺失或无法确认时按上述规则保留未知，不伪造计数。
