---
type: program
title: "全球烽火：疯狂代理人 (Steam 发售级本地完整版)"
parent: none
status: active
---

# 全球烽火：疯狂代理人 — 架构统筹与研发总纲

## 1. 协作与升级链规则（CEO 授权架构师全权交付）

- **CEO（仅拍板四类非技术重大事项）**：方向性/战略性取舍、商业与资源投入（含 Scope 裁剪）、画面/审美/体感主观判断、不可逆高危业务/发版决定。
- **主控架构师（Winston / `bmad-agent-architect`）全权交付**：唯一技术对接与工程拍板人，对一切技术方案、架构拆解、Bug 修复、测试门禁、Git 基线及 `../docs/README.md (v1.1)` 既定需求落地负全责，**技术实现细节绝不打扰 CEO**。
- **团队分工矩阵（已接入 BMAD + Grok 多 Agent 工作流）**：
  1. **策划/需求与拆单**：`bmad-agent-analyst` (Mary) / `bmad-agent-pm` (John) / `bmad-agent-po` (Sofia)
  2. **模拟内核组（Sim-Core）**：确定性世界、经济采矿、战斗技能、卡牌、AI、寻路（`Assets/Scripts/` 核心目录）
  3. **联机同步组（Net-Fusion）**：Photon Fusion 2.1.4、`CommandRelay`、Tick 对齐、快照恢复、视野权威裁剪（`Assets/Scripts/Net/`）
  4. **操控与 UI/UX 组（RTS-UX）**：`bmad-agent-ux-designer` (Sally)、大厅/房间/选边、框选编队、HUD、战术手册风格界面（`Assets/Scripts/UI/`）
  5. **表现与视听组（Presentation-Audio）**：URP 低多边形/微卡通模型、动画、粒子反馈、音效与性能预算（`Assets/Scripts/Presentation/`、`Assets/Art/`）
  6. **质量与构建门禁组（QA-Release）**：`bmad-agent-dev` (Amelia) + `ci.sh` + `tools/harness` + 三平台打包与 Steam 上架前预备检查

## 2. 目标路线（聚焦本地完整可玩品质；Steam 发行与合规已按 2026-12-21 拍板暂缓）

> **CEO 2026-12-21 五项拍板口径（当前执行基准）**：
> 1. **暂缓外部发行与大版本升级**：暂缓接入 Steamworks SDK、商店发行/合规流程（见 `_bmad-output/standards/steam-release-checklist.md` 已标注 `[DEFERRED]`）及 Unity 6 引擎升级，维持 Unity `2022.3.62f1`。
> 2. **暂不做单人战役**：当前专注 1v1 联机/人机遭遇战闭环与可玩性打磨，不排单人战役剧情与关卡制作。
> 3. **`WorldSnapshot` 用途收敛**：`WorldSnapshot` 仅服务于联机断线重连、AI 托管接管与回放校验，不做重型单机存档体系。
> 4. **基础反作弊边界**：当前仅落实确定性锁步（含 `WorldChecksum` 心跳对账）与服务端/表现层战争迷雾视野裁剪，不引入重型第三方反作弊 SDK。
> 5. **美术与音频资产来源策略**：正式美术与音频优先采用 Gemini AI 生成资产与 CC0 / SIL-OFL-1.1 免费合规资源（素材包重抠仅作内部占位，严禁直接带入正式商用构建）。

| 阶段 | 核心目标 | 关键交付与退出条件 |
| :--- | :--- | :--- |
| **P2：基础整局与操控闭环** | 清理架构债务 + 真人 1v1 完整可玩局 | 拆分 `GameBootstrap`；修矿车无限往返、先查人口后扣费、HQ 秒败、建造落位、`EventBus` 线程安全；拆出 10Hz 真人模式（停用抢操作 AI）；支持大厅创建/加入/选边/准备/重开、框选/编队/攻击指令/建造预览 |
| **P3：阵营、卡牌与情报闭环** | 两国六卡三档情报 → 八国完整实装 | 先跑通中国/意大利 + 6 卡 + 3 档黑市情报服务端私有视图下发与盲测，再复用架构扩充其余 6 国被动与主动技能（消除逻辑层魔法数字硬编码） |
| **P4：联机健壮性与规模压测** | 可靠对战与断线可恢复 | 战争迷雾视野裁剪、基础锁步反作弊、周期位置校正、`WorldChecksum` 心跳对账、`WorldSnapshot` 联机重连/AI 托管/回放快照恢复（M3-3~M3-5）、40→100 单位与弱网压测 |
| **P5：视听品质与三平台就绪** | 达标 HD-2D 商业体验（暂缓 Steam SDK 与发行合规） | 严格受 `harness/visual-contract.json`（v3.0）与 `tools/harness/visual_gate.py` 门禁约束：**终局坚持等距 2D 精灵主角 + 3D URP 舞台光影/水体/特效，单位按 CEO 2026-12-20 拍板走全面商用焕新炫酷发光重涂风（阶段 2 采用 Gemini AI / CC0 / SIL-OFL-1.1 合规资源重绘 8 方向/序列帧与同视角步兵）；战场以方案 A 明快日光海岸为主并支持一键切暴雨雷电，单位配贴地实时投影、炮火点光源照亮湿地与装甲、后坐力轻震屏与高燃弹道特效，UI 保持与老版红警 2 原版右侧银灰钢甲×深海蓝指挥边栏基本一致**；先过 HD-2D 样板间验货再量产；完成 5 分钟 1v1 AI 新手教程与三平台真机性能达标（集显低画质 60FPS / 独显中画质 60FPS） |

## 3. 不可妥协的工程红线

1. **逻辑与表现隔离**：逻辑线程独占确定性模拟（`GameClock` + `DeterministicRandom`），表现层只读 `PresentationFrame` 与只读静态配置，禁止直接持有或篡改活动 `GameWorld`。
2. **服务端随机权威**：凡涉及概率（情报真假、乌龙炮火、意大利卡壳等），必须在权威端用 `DeterministicRandom` 判定，禁止客户端 `UnityEngine.Random`。
3. **数据驱动与双份同步**：所有数值走 JSON（`Assets/Data/` 与 `Assets/Resources/Data/` 必须严格一致），禁止代码写死战斗/经济/卡牌数值。
4. **URP 与性能底线**：严禁 HDRP API；资源受控、对象池复用、`Update` 零每帧实例化材质。
5. **每次交付必须过门禁**：`./ci.sh --fast`（全量时 `./ci.sh`）、`.githooks/check_gates.py`、联机变更必过 `python3 tools/net_check.py --mixed`。

## 4. 当前进展快照（2026-12-23）

- **CEO 2026-12-21 五项拍板已落盘**（`d9a38a9`）：
  1. 暂缓 Steam 发行/商店合规与 Unity 6 升级（维持 Unity `2022.3.62f1`）。
  2. 暂不做单人战役，聚焦 1v1 联机/人机遭遇战闭环。
  3. `WorldSnapshot` 仅服务联机断线重连、AI 托管与回放。
  4. 基础反作弊仅做确定性锁步（含 `WorldChecksum` 心跳）+ 表现层迷雾裁剪。
  5. 美术与音频采用 Gemini AI + CC0 / SIL-OFL-1.1 免费合规资源。
- **Phase 0 已全部收口合入 `main`**：
  - `1d748a7` 修复 `Main.unity` 脏构建、URP 质量档、僵尸包与 CI 冷启动。
  - `fa38840` 外置 i18n 字符串（`zh-CN` / `en-US`）与 SIL-OFL 字体。
  - `8372f12` 修复模拟内核矿车/溅射/经济缺陷并消除寻路 GC。
  - `a0ec04d` 跨线程安全加固、`GameBootstrap` 拆分 `MatchSessionRunner`、Photon 回调加固、`MoveBatch` 批量指令与 RTS 输入冲突修复。
- **Phase 1 已合入 `main`（至 `ae88f39`）**：
  - `b152735` 数据驱动 8 国阵营、`ISkill`、卡牌 `castRange`、3 档情报与 `buildTime` 建造队列。
  - `8df344c` 主机对局握手同步、`SkirmishAiDirector` 指令化与 `NetConditionInjector`。
  - `803d158` `PresentationFrame` 纯化、战争迷雾裁剪、`PlacementRules`、`TelemetryService` 与 8×8 平衡模拟器（`BalanceSimulator.cs`）。
  - `af73cc2` `WorldSnapshot` 序列化、子系统校验和及断线重连/AI 托管。
  - `ae88f39` 修复 `MoveProbe` 战争迷雾裁剪并让 `net_check.py` 对 Player 日志异常判失败。
- **Phase 2A 已合入并收口至 `main`（`85e0953` → `b7f50f1` → `dcd7cf0` → `2d28dcb` → `885ce1c`）**：
  - `85e0953` 迁移 HUD 至 5 层 UGUI Canvas（`UguiHudView.cs`）、可重绑键位配置（`InputBindingConfig.cs`）与 4 总线 `AudioService` + 9 个程序化 WAV 资源。
  - `b7f50f1` 补齐 `harness/asset-ledger.json`（35 条登记）、外置 `UguiHudView.cs` 14 处裸中文至 `Loc` JSON（UI 扫描归零），并修复 `CommandRelay.RpcChecksumReport` 回弹与 `NetworkMatchBridge` 延后消费 Bug（双进程 `net-inject` tick `100..800` 双端 8/8 一致）。
  - `dcd7cf0` 修复结算标题 `ResOutcome` 裁剪、提升左下信息框对比度，并更新 `capture.py`/`test_cli.py` 适配中国阵营步枪兵 `$51`。
  - `2d28dcb` 修复 3 项 UGUI 视觉回归（得分/建造进度条 `anchorMax`、战术/情报电光蓝可用高亮、雷达白色视口框），落地双键位预设（默认 `ClassicRa2` / 一键切换 `ModernRts`，均零冲突）与 14 项自定义键位弹窗。
  - `885ce1c` 刷新 4 张 golden 锁定基线（`style0~style3`）。
- **HD-2D 表现层精修与默认化收口已合入 `main`（`91c0b50` → `2dd22c7`，2026-12-23）**：
  - 使用边缘感知测地线去底 + 冷蓝灰地台剥离算法重生成全部 15 套 D4 图集（`hq` 同步校准为 `38.0` 贴合场坪），修复底座阴影残影与墙体透空问题，并经用户确认将 HD-2D 切换为全局默认（保留 `-gfnohd2d` / `GFHD2D=0` 回退开关；未注册单位如油井/信标自动回退 3D 模型）。
  - 完成 `A06` 阶段独立 QA 子 Agent 代码/画面盲测与修复：修正 `HD2D_UnitQuad` 切线手性（`tangent.w = -1f` 对齐 OpenGL `+Y` 法线）、`UseHd2dSprites` 运行时开关生效性、对象池 UV 复位、`Camera.main` 循环外缓存及 `UnitSpriteRigTests` 复用断言，并重锁 4 套 golden 基线（`style0~style3`）。
  - 全部 51 张新增贴图已登记至 `harness/asset-ledger.json`（45 张 `D4Pack` 标为 `placeholder` / `shippable: false`，6 张 `SampleTank` 标为 `original`）。
- **阻断项修复已合入并推送 `origin/main`（`2666668`，2026-12-23）**：
  - 扩张点不可达、地堡停火、眩晕失效、主机训练/建造校验、生产改走权威队列等已核实阻断项已关闭。
  - 该提交之后的全量 CI / 三平台构建尚未重跑；最近一次全量 CI 仍是 `Reports/ci-20261223-151204`（当时 EditMode 227）。
- **红警界面与功能布局对齐（工作区已落地，尚未提交，2026-12-23）**：
  - 对局 HUD 收成原版红警 2 功能布局：左侧战场全屏，右侧指挥栏承担资金、雷达、维修/出售/选项、建筑/单位/战术/情报页签、两列建造格、电力条，以及底部暂停与倍速。
  - 卡牌、情报、信标得分改入侧栏；主基地不再进入建造格；`emergency_repair` 不再占情报格。
  - 新增权威 `Repair` / `Sell` 指令。维修/出售数值来自 `gameplay.json` 的 `repairHpPerSecond`、`repairCostPerHp`、`sellRefundRatio`；主基地不可出售；维修状态进入 `WorldChecksum` 与 `WorldSnapshot`（快照格式升至 v2）。
  - 本批不做战场海岸美术、单位重绘、D4Pack 替换与重连。golden 基线待画面确认后再重锁。
- **最新验证结果（2026-12-23 18:05，针对当前工作区）**：
  - **快速 CI（`Reports/ci-20261223-175833` / `Reports/ci-latest.md`）**：**PASS（8 PASS / 0 FAIL / 3 SKIP）**。
    - 显示 / Fusion IVT / 架构门禁 / golden 基线完整性 / Texture 门禁：全部 **PASS**。
    - **EditMode**：**240 passed / 0 failed**；覆盖率 **67.18%**（`9151/13621` 行）。
    - **PlayMode**：**8 passed / 0 failed**。
    - 性能基准、三平台构建、Linux 实跑：`--fast` 跳过。
  - **界面、采集与联机回归**：
    - `tools.harness check` / `visual-check` / `selftest`（11/11）：全部 **PASS**。
    - `tools.harness capture --run ui-ra2-layout --size 1280x720`：`base`/`move`/`center`/`production`/`end`/`perf`/`normal`/`input`/`slice` 全部 **PASS**。
    - `tools/net_check.py --mixed`：**PASS**（`applied=14 rejected=0 late=0 RpcTest=(12, 2, 100, 1)`）。
  - **上一轮全量基线（2026-12-23 15:15，早于 `2666668` 与本批 HUD）**：
    - 全量 CI `Reports/ci-20261223-151204`：**PASS（13/13）**；EditMode 227；PlayMode 8；三平台构建与 Linux 实跑通过。
    - A06 采集与联机记录见 `harness/handoffs/A06.md`。Xvfb `llvmpipe` 不能外推真机 1080p 60FPS。
- **下一步 / 待办**：
  1. 确认 `ui-ra2-layout` 侧栏画面后，再决定是否重锁 golden，并将本批 HUD / 维修出售提交入库。
  2. 对本批工作区重跑全量 `./ci.sh`（含三平台构建与 Linux 实跑）。
  3. 真机硬件 GPU 桌面端实测 1080p 60FPS 流畅度与操控体感，复核达标后关闭 `harness/tasks.json` 的 `A06`。
  4. 推进 Wave 3 玩法收敛（基于 `Reports/balance_*.json` 继续调优 8×8 平衡、补齐 5 分钟 1v1 AI 新手引导与大厅/设置体验打磨）。
  5. 推进 Wave 4 正式商用视听资产替换（用 Gemini AI / CC0 合规多方向序列帧替换 `D4Pack` 内部占位贴图，并补齐油井/信标及剩余单位与扩展 9 单位配置）。
  6. 本地 `main` 已与 `origin/main` 对齐（`2666668`）；本批 HUD 改动仍只在工作区。
