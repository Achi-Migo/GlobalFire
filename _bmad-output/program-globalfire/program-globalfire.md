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

## 2. 目标路线（先在本地做到 Steam 发售品质，再接 Steamworks）

| 阶段 | 核心目标 | 关键交付与退出条件 |
| :--- | :--- | :--- |
| **P2：基础整局与操控闭环** | 清理架构债务 + 真人 1v1 完整可玩局 | 拆分 `GameBootstrap`；修矿车无限往返、先查人口后扣费、HQ 秒败、建造落位、`EventBus` 线程安全；拆出 10Hz 真人模式（停用抢操作 AI）；支持大厅创建/加入/选边/准备/重开、框选/编队/攻击指令/建造预览 |
| **P3：阵营、卡牌与情报闭环** | 两国六卡三档情报 → 八国完整实装 | 先跑通中国/意大利 + 6 卡 + 3 档黑市情报服务端私有视图下发与盲测，再复用架构扩充其余 6 国被动与主动技能（消除逻辑层魔法数字硬编码） |
| **P4：联机健壮性与规模压测** | 可靠对战与断线可恢复 | 战争迷雾服务端视野裁剪、周期位置校正、`WorldChecksum` 心跳对账、`WorldSnapshot` 快照恢复（M3-3~M3-5）、40→100 单位与弱网压测 |
| **P5：视听品质与三平台就绪** | 达标 Steam 产品级表现（不含上架接 SDK） | 严格受 `harness/visual-contract.json`（v3.0）与 `tools/harness/visual_gate.py` 门禁约束：**终局坚持等距 2D 精灵主角 + 3D URP 舞台光影/水体/特效，单位按 CEO 2026-12-20 拍板走全面商用焕新炫酷发光重涂风（阶段 2 合规原创重绘 8 方向/序列帧与同视角步兵）；战场以方案 A 明快日光海岸为主并支持一键切暴雨雷电，单位配贴地实时投影、炮火点光源照亮湿地与装甲、后坐力轻震屏与高燃弹道特效，UI 保持与老版红警 2 原版右侧银灰钢甲×深海蓝指挥边栏基本一致**；先过 HD-2D 样板间验货再量产；完成 5 分钟 1v1 AI 新手教程与三平台真机性能达标（集显低画质 60FPS / 独显中画质 60FPS）；预留平台接口，最后统一接入 Steamworks |

## 3. 不可妥协的工程红线

1. **逻辑与表现隔离**：逻辑线程独占确定性模拟（`GameClock` + `DeterministicRandom`），表现层只读 `PresentationFrame` 与只读静态配置，禁止直接持有或篡改活动 `GameWorld`。
2. **服务端随机权威**：凡涉及概率（情报真假、乌龙炮火、意大利卡壳等），必须在权威端用 `DeterministicRandom` 判定，禁止客户端 `UnityEngine.Random`。
3. **数据驱动与双份同步**：所有数值走 JSON（`Assets/Data/` 与 `Assets/Resources/Data/` 必须严格一致），禁止代码写死战斗/经济/卡牌数值。
4. **URP 与性能底线**：严禁 HDRP API；资源受控、对象池复用、`Update` 零每帧实例化材质。
5. **每次交付必须过门禁**：`./ci.sh --fast`（全量时 `./ci.sh`）、`.githooks/check_gates.py`、联机变更必过 `python3 tools/net_check.py --mixed`。

## 4. 当前进展快照（2026-12-21）

- **阶段状态**：P2 尾声。编队（Ctrl+数字）、攻击移动（A+左键）与 `WorldChecksum` 联机心跳已落地并双进程联机验证；`./ci.sh --fast` 全绿（EditMode 154 / PlayMode 8），联机校验和双端一致零漂移。
- **新增风险发现**：全维度完整性分析（见 `docs/全球烽火-全维度完整性分析-2026-12-21.md`）结论——工程内核与 CI 门禁约 90% 达发售级纪律，但属「技术 Demo 就绪」而非「商业产品就绪」；关键缺口为 i18n 硬编码（约 144 处中文）、Unity 2022.3 已 EOL、游戏状态序列化、崩溃遥测、版本/发布工程流程。
- **待 CEO 拍板决策（2 项）**：① EA（抢先体验）vs 一次性发售；② 是否做单人战役。二者决定存档/难度/教程与 roadmap 的投入范围。
- **下一步建议**：从「现在免费、以后付费」档启动——i18n 字符串外置 + 版本号规范（SemVer + git tag + CI 出包），纯增量、零架构风险。
