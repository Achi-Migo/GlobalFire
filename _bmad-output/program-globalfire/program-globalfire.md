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

## 4. 当前进展快照（2026-12-22）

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
- **Phase 2A 已合入 `main`（`85e0953` + 本轮收口修复）**：
  - `85e0953` 迁移 HUD 至 5 层 UGUI Canvas（`UguiHudView.cs`）、可重绑键位配置（`InputBindingConfig.cs`）与 4 总线 `AudioService` + 9 个程序化 WAV 资源。
  - 补齐 `harness/asset-ledger.json`（35 条登记）、外置 `UguiHudView.cs` 14 处裸中文至 `Loc` JSON（UI 扫描归零），并修复 `CommandRelay.RpcChecksumReport` 回弹与 `NetworkMatchBridge` 延后消费 Bug。
- **最新验证结果（2026-12-22 18:24）**：
  - **快速 CI（`Reports/ci-20261222-182312` / `Reports/ci-latest.md`）**：**PASS**（8 PASS / 0 FAIL / 3 SKIP；架构门禁 PASS、golden/Texture 门禁 PASS、`check_asset_ledger.py` PASS、`harness check/visual-check/selftest` PASS）。
    - **EditMode**：**224 passed / 0 failed**；覆盖率 **67.83%**（`8800/12973` 行）。
    - **PlayMode**：**8 passed / 0 failed**。
    - **性能基线**：`10u=0.014ms`、`40u=0.135ms`、`pathfind_ms=12.534`、`100units_combat_step_ms=0.915`、`eventbus 2000x8=1.08ms`、`after_5000_ticks units=20 over=False`。
  - **Linux 构建（待本轮重打验证）**：上一轮 `ae88f39` 为 `PASS`（`Reports/build_result.txt`）。
  - **双进程联机验收（上一轮 `ae88f39` 基线，待本轮重跑验证 Host 校验和修复）**：
    - `net-move`（`Reports/net-move-srm2cuzw`）：双端 `applied=10 rejected=0 late=0 tick=43`，`MOVE_PROBE PASS`。
    - `net-mixed`（`Reports/net-mixed-y0t2nmd4`）：双端 `applied=14 rejected=0 late=0 tick=144`。
    - `net-inject`（`Reports/net-inject-20261222-171647.json`）：注入 `delay=11, reorder=3` 后双端 `applied=14 rejected=0 late=0 tick=228`。
- **下一步 / 待办**：
  1. 重建 Linux 包并实跑 `net_check.py`（`--mixed` + `--inject`）验证 `host_checksums` 与 `client_checksums` 双端严格对账。
  2. 执行 `capture --run p2a --size 1280x720` 视觉回归核验新 5 层 UGUI HUD。
  3. 执行全量 `./ci.sh`（三平台构建、独立性能基准与构建产物实跑），并关注 `after_5000_ticks` 自然终局验证。
  4. 推进 P5 视听与内容侧（正式合规美术/音频资产、新手教程与 8×8 平衡性收敛）；择机推送 `main` 至 `origin/main`。
