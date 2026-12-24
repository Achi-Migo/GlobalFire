# GlobalFire 自动驾驶开发进度（PROGRESS）

> 基线：`Achi-Migo/GlobalFire` main @ `d3de67da`，Unity 2022.3.62f1c1 / URP 12.1.15。
> 任务队列：`artifacts/autopilot/tasks.json`（GF-P1-01 … GF-P1-20）。
> 规则：每完成 1 个任务追加一节记录，写明改动文件、**实际执行**的验收命令与真实结果，然后执行一次 `git commit`（不推送）。
> 未实际运行的命令不得写成通过；需要 Unity / 许可证 / 真机 60 FPS / 主观美术签收而无法执行时，记入 `BLOCKERS.md`。

## 状态总览

| 任务 | Sprint | 标题 | 状态 | 完成时间 (IST) |
| --- | --- | --- | --- | --- |
| GF-P1-01 | 1 | 游戏模式开关：隔离原创 8 国/卡牌/信标 | done | 2026-12-24 07:34 |
| GF-P1-02 | 1 | 盟军/苏军阵营与电力数据结构 | done | 2026-12-24 07:37 |
| GF-P1-03 | 1 | 真实电力经济 | done | 2026-12-24 07:42 |
| GF-P1-04 | 1 | 矿区闭环 | done | 2026-12-24 07:47 |
| GF-P1-05 | 1 | MCV / 建造队列 / 放置 / 出售 / 科技前置 | pending | — |
| GF-P1-06 | 1 | Sprint 1 集成验收 | pending | — |
| GF-P1-07 | 2 | 盟军/苏军核心兵种与克制矩阵 | pending | — |
| GF-P1-08 | 2 | 战斗克制与工程师占领 | pending | — |
| GF-P1-09 | 2 | 黑幕与雷达电力联动 | pending | — |
| GF-P1-10 | 2 | 经典四页签侧边栏 | pending | — |
| GF-P1-11 | 2 | 全歼胜利条件 | pending | — |
| GF-P1-12 | 3 | 基地建设遭遇战 AI | pending | — |
| GF-P1-13 | 3 | 经典遭遇战地图 | pending | — |
| GF-P1-14 | 3 | 老兵 / 碾压 / 驻军 | pending | — |
| GF-P1-15 | 3 | 经典模式音效与提示事件 | pending | — |
| GF-P1-16 | 4 | HD-2D 8 方向动画资产规格与清单 | pending | — |
| GF-P1-17 | 4 | 原创 8 方向动画资源接入，替换 D4Pack | pending | — |
| GF-P1-18 | 4 | URP 地形 / 水体 / 光照 / 特效打磨 | pending | — |
| GF-P1-19 | 4 | 侧边栏与 HUD 视觉升级 | pending | — |
| GF-P1-20 | 4 | Phase 1 QA 总验收门 | pending | — |

---

## 记录模板（每个完成任务复制一节）

### GF-P1-XX · <任务标题>

- 状态：done
- 完成时间：YYYY-MM-DD HH:MM IST
- 提交：`<git commit 短哈希>` <提交信息>
- 改动文件：
  - `path/to/file` — <改动说明>
  - `path/to/file.meta` — <新增/修改，guid=xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx>
- 实测命令与结果：

  | 命令 | 退出码 | 结果摘要 |
  | --- | --- | --- |
  | `<任务 acceptance_commands 中的命令>` | 0 | <例如 EditMode 通过 N 项> |
  | `python3 -B tools/art/audit_deliverables.py` | 0 | AUDIT_RESULT: PASS |

- 重试次数：0 / 3
- 备注：<遗留事项、与 BLOCKERS.md 的关联>

### GF-P1-01 · 游戏模式开关：隔离原创 8 国/卡牌/信标，默认纯红警2经典模式

- 状态：done
- 完成时间：2026-12-24 07:34 IST
- 提交：见本节所在提交（feat(mode): GF-P1-01 …）
- 改动文件：
  - `Assets/Data/gamemodes.json`、`Assets/Resources/Data/gamemodes.json` — 新增（逐字节一致）：`defaultMode=classic_ra2`；`classic_ra2` 关闭 cards/intel/beaconScoring/factionAbilities，`globalfire_original` 全开
  - `Assets/Data/gamemodes.json.meta`（guid=8fb7f6c858764fb29117f16f4fe525c2）、`Assets/Resources/Data/gamemodes.json.meta`（guid=ad6b62871184450481b03fb8d64e4e27）— 新增
  - `Assets/Scripts/Core/GameData.cs` — `GameModeIds`、`GameModeDef`、`GameModeTable`
  - `Assets/Scripts/Core/DataManager.cs` — 加载/校验 gamemodes.json，`GameModes`、`DefaultGameModeId`、`ResolveGameMode()`
  - `Assets/Scripts/GameWorld.cs` — `Mode`/`GameModeId`；新增 `GameWorld(data, seed, gameModeId)`，旧 2 参构造保持 `globalfire_original`（既有 240 项基线行为不变）；经典模式下不注册阵营被动/技能、HpBonus=0、人口不加成、采集倍率 1、造价取基础价、不按信标分数判胜
  - `Assets/Scripts/Cards/CardSystem.cs`、`Assets/Scripts/Intel/IntelSystem.cs`、`Assets/Scripts/Economy/EconomySystem.cs` — `Enabled` / `BeaconScoringEnabled` 开关（代码路径与数据均保留）
  - `Assets/Scripts/Net/CommandTypes.cs` — `MatchHandshake.GameModeId`（Normalized 默认 classic_ra2，参与 Equals/HashCode）
  - `Assets/Scripts/Net/CommandRelay.cs` — 握手 RPC 携带 gameModeId
  - `Assets/Scripts/Runtime/GameBootstrap.cs` — 握手写入数据默认模式，按握手模式建世界（实际开局默认 classic_ra2）
  - `Assets/Scripts/Net/WorldSnapshot.cs` — FormatVersion 2→3，序列化/恢复 GameModeId
  - `Assets/Scripts/Net/WorldChecksum.cs` — 校验和纳入 GameModeId
  - `Assets/Tests/EditMode/Ra2GameModeTests.cs`（+ .meta guid=a4405a6a2c30450e9aa17c4329c20a4d）— 8 项新测试
- 实测命令与结果：

  | 命令 | 退出码 | 结果摘要 |
  | --- | --- | --- |
  | `python3 -B tools/art/audit_deliverables.py --harness-check` | 0 | HARNESS_CHECK_CLEAN_CLONE: PASS（4 条本地专属证据 WARN，见 BLOCKERS ENV-01） |
  | `python3 -m tools.harness visual-check` | 0 | PASS 视觉防漂移契约通过 |
  | `python3 -m tools.harness selftest` | 0 | PASS（11 项） |
  | `./ci.sh --fast` | 0 | 架构门禁 PASS；EditMode 通过 248 项（基线 240 + 新增 8）；PlayMode 通过 8 项；覆盖率 65.05% |
  | `python3 -B tools/art/audit_deliverables.py` | 0 | AUDIT_RESULT: PASS (0 项跳过) |

- 重试次数：0 / 3
- 备注：验收命令 `python3 -m tools.harness check` 已按 BLOCKERS ENV-01 替换为干净克隆等价检查。已知小缺口：UI 侧 `GameWorld.GetFactionUnitCost(LocalFactionId…)` 的价格展示仍按阵营折扣计算（服务端经典模式按基础价扣费），留给 GF-P1-10 侧边栏改造统一。

### GF-P1-02 · 红警2 盟军/苏军阵营与电力数据结构

- 状态：done
- 完成时间：2026-12-24 07:37 IST
- 提交：见本节所在提交（feat(data): GF-P1-02 …）
- 改动文件：
  - `Assets/Data/factions.json`、`Assets/Resources/Data/factions.json` — 末尾追加 `allies` / `soviets`（`gameMode: classic_ra2`），原创 8 国条目逐字未改
  - `Assets/Data/power.json`、`Assets/Resources/Data/power.json` — 新增：低电阈值、生产减速曲线、雷达/防御最低供电比、17 个红警2建筑的发电/耗电（如盟军发电厂 +200、磁能反应炉 +150、矿厂 -50、雷达 -50、光棱塔/磁暴线圈 -75）
  - `Assets/Data/power.json.meta`（guid=4cee9c1f001f4c94b8782fc9669f7ae0）、`Assets/Resources/Data/power.json.meta`（guid=65daafb685014376aba72b5034396a2a）— 新增
  - `Assets/Scripts/Core/GameData.cs` — `FactionDef.gameMode`；`PowerCurvePoint` / `BuildingPowerDef` / `PowerSettings`（Find、ProductionMultiplier）
  - `Assets/Scripts/Core/DataManager.cs` — 带 gameMode 的阵营进入 `ModeFactions`（`Factions` 仍为原创 8 国，保持既有测试与 UI 不变）；加载并校验 power.json（`Power`）
  - `tools/autopilot/validate_ra2_data.py` — 新增：JSON 合法性、双目录逐字节同步、模式表、allies/soviets 恰好两个且原创 8 国不变、电力字段/曲线/side/category、每阵营有发电建筑、禁用阵营扫描
- 实测命令与结果：

  | 命令 | 退出码 | 结果摘要 |
  | --- | --- | --- |
  | `python3 -B tools/autopilot/validate_ra2_data.py` | 0 | RA2_DATA_RESULT: PASS（7 个数据文件） |
  | `python3 -B tools/art/audit_deliverables.py --harness-check` | 0 | HARNESS_CHECK_CLEAN_CLONE: PASS |
  | `python3 -m tools.harness visual-check` | 0 | PASS |
  | `python3 -m tools.harness selftest` | 0 | PASS |
  | `python3 -B tools/art/audit_deliverables.py` | 0 | AUDIT_RESULT: PASS |
  | `./ci.sh --fast`（额外回归，非本任务必需） | 0 | 架构门禁 PASS；EditMode 248 项通过；PlayMode 8 项通过 |

- 重试次数：0 / 3
- 备注：偏离目标文件清单之处：阵营条目通过 `gameMode` 字段与原创 8 国分表加载（避免既有“8 国”断言与选阵营 UI 被破坏）。power.json 中的 `ra2_*` 建筑 defId 将由 GF-P1-03/05 在 units.json 中落地。

### GF-P1-03 · 真实电力经济：发电厂、耗电、低电减速、雷达断电

- 状态：done
- 完成时间：2026-12-24 07:42 IST
- 提交：见本节所在提交（feat(power): GF-P1-03 …）
- 改动文件：
  - `Assets/Scripts/Economy/PowerSystem.cs`（+ .meta guid=ba1ea570efd4452a8f3c64eb92e22afa）— 新增：按存活建筑 + power.json 统计发电/耗电；低电判定、生产曲线倍率、雷达/防御供电判定；状态完全由存活单位推导（确定性，无需额外快照字段）
  - `Assets/Data/gamemodes.json`、`Assets/Resources/Data/gamemodes.json` — 新增 `classicPowerEnabled`（classic_ra2=true，globalfire_original=false）
  - `Assets/Scripts/Core/GameData.cs` — `GameModeDef.classicPowerEnabled`
  - `Assets/Scripts/GameWorld.cs` — `Power`；每帧开始刷新；生产队列按曲线减速；耗电防御低电停火
  - `Assets/Scripts/Net/WorldChecksum.cs` — 计入电力开关与每位玩家的发电/耗电
  - `Assets/Scripts/Presentation/Contracts/PresentationFrame.cs` — `PowerOutput/PowerDrain/ClassicPower/LowPower/RadarOnline`（在既有快照桥内采集，未新增 Presentation→GameWorld 引用文件）
  - `Assets/Scripts/UI/HudModel.cs` — 经典模式电力条按发电/耗电计算（原创模式仍按人口上限，行为不变）
  - `Assets/Tests/EditMode/Ra2PowerTests.cs`（+ .meta guid=be3e78fa870c43c69ad156f3b00fa676）— 5 项：数据加载、供电充足、不足（减速/雷达断电/防御停摆/表现帧/HUD）→ 恢复、原创模式不受影响、校验和与快照恢复一致
- 实测命令与结果：

  | 命令 | 退出码 | 结果摘要 |
  | --- | --- | --- |
  | `./ci.sh --fast`（第 1 次） | 1 | EditMode 252 通过 / 1 失败：`电力状态进入校验和且快照恢复一致`（测试世界中玩家 1 无单位 → 全灭判负、对局结束后 Step 不再推进；属测试搭建问题） |
  | `./ci.sh --fast`（第 2 次，测试为玩家 1 补建筑） | 0 | 架构门禁 PASS；EditMode 253 项通过；PlayMode 8 项通过 |
  | `python3 -B tools/art/audit_deliverables.py --harness-check` | 0 | HARNESS_CHECK_CLEAN_CLONE: PASS |
  | `python3 -m tools.harness visual-check` | 0 | PASS |
  | `python3 -m tools.harness selftest` | 0 | PASS |
  | `python3 -B tools/art/audit_deliverables.py` | 0 | AUDIT_RESULT: PASS |

- 重试次数：1 / 3
- 备注：红警2 建筑的单位定义尚未进入 units.json（GF-P1-05 落地），测试按 power.json 的 defId 克隆现有建筑定义临时注入。实际 classic_ra2 对局在 GF-P1-05 之前没有耗电建筑，电力条显示满格。侧边栏小地图断电黑屏的视觉呈现留给 GF-P1-09/19（状态已写入 PresentationFrame.RadarOnline）。

### GF-P1-04 · 矿区闭环：矿石/宝石矿、矿石再生、采矿车、矿石精炼厂

- 状态：done
- 完成时间：2026-12-24 07:47 IST
- 提交：见本节所在提交（feat(ore): GF-P1-04 …）
- 改动文件：
  - `Assets/Scripts/Economy/OreFieldSystem.cs`（+ .meta guid=b285727dc3664acdb7aef0fe08f14744）— 新增：矿石/宝石地块（容量、宝石价值倍率、确定性再生）、最近矿点查询、序列化
  - `Assets/Scripts/Economy/HarvesterSystem.cs`（+ .meta guid=9f2feff94aa14c3d9762afff58407333）— 新增：寻矿→采矿→回精炼厂→卸货入账状态机；精炼厂建成赠车；采矿车全灭且仍有精炼厂时按延迟补车；排序容器保证确定性；序列化
  - `Assets/Data/gameplay.json`、`Assets/Resources/Data/gameplay.json` — 新增 14 项矿区参数（harvesterDefId=miner、refineryDefIds、满载 1000、采集 200/s、卸货 500/s、宝石 ×2、矿石/宝石地块容量 1500/1000、矿石再生 3/s、宝石不再生、停靠距离 14、赠车 1、补车延迟 30s）
  - `Assets/Data/gamemodes.json`、`Assets/Resources/Data/gamemodes.json` — 新增 `oreEconomyEnabled` / `pointIncomeEnabled`（classic_ra2：采矿开、据点收入关）
  - `Assets/Scripts/Core/GameData.cs` — 对应的 GameplaySettings / GameModeDef 字段
  - `Assets/Scripts/Core/DataManager.cs` — 矿区参数校验
  - `Assets/Scripts/Economy/EconomySystem.cs` — `PointIncomeEnabled`：classic_ra2 下油井/扩张点不产出
  - `Assets/Scripts/GameWorld.cs` — 接入 Ore/Harvesters（采矿车走经典循环，原 miner 逻辑在原创模式不变）；矿区状态序列化与 FNV 摘要
  - `Assets/Scripts/Net/WorldSnapshot.cs` — FormatVersion 3→4，携带矿区/采矿车状态
  - `Assets/Scripts/Net/WorldChecksum.cs` — 计入矿区/采矿车状态摘要
  - `Assets/Scripts/MapBuilder.cs` — classic_ra2 下生成 180° 对称矿区（每方基地旁 3×3 矿石，中线两侧 3×3 宝石）
  - `Assets/Tests/EditMode/Ra2OreEconomyTests.cs`（+ .meta guid=e94f6237d45d4c96b459f67a93085d0c）— 6 项
- 实测命令与结果：

  | 命令 | 退出码 | 结果摘要 |
  | --- | --- | --- |
  | `python3 -B tools/art/audit_deliverables.py --harness-check` | 0 | HARNESS_CHECK_CLEAN_CLONE: PASS |
  | `python3 -m tools.harness visual-check` | 0 | PASS |
  | `python3 -m tools.harness selftest` | 0 | PASS |
  | `./ci.sh --fast` | 0 | 架构门禁 PASS（客户端 Random 违规 0）；EditMode 259 项通过；PlayMode 8 项通过；覆盖率 65.93% |
  | `python3 -B tools/art/audit_deliverables.py` | 0 | AUDIT_RESULT: PASS |
  | `python3 -B tools/autopilot/validate_ra2_data.py`（额外） | 0 | RA2_DATA_RESULT: PASS |

- 重试次数：0 / 3
- 备注：未改 NavigationGrid（矿点可通行，无需改栅格）。精炼厂单位定义在 GF-P1-05 前由测试临时注入；实际 classic_ra2 对局要等 GF-P1-05 的建造系统落地精炼厂后才会有采矿收入。地块使用 MapBuilder 中的相对坐标（与既有点位写法一致）；正式经典地图分布在 GF-P1-13 中处理。
- 时间更正：本文件前面各节的完成时间为估计值，已按 git 提交时间更正（GF-P1-01 07:34、GF-P1-02 07:37、GF-P1-03 07:42 IST）。
