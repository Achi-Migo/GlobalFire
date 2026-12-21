# GlobalFire 工程协作与架构规范

仅在 `GlobalFire` 工程工作。产品总纲与阶段路线见 `_bmad-output/program-globalfire/program-globalfire.md`，权威需求与验收基线见 `../docs/README.md` (v1.1) 与 `../docs/全球烽火-专家评审与执行路线.md`。

## 升级链规则（CEO 仅拍板重大方向/资源/审美，技术实现零打扰）

- **主控架构师（Winston）全权自主域（禁止向 CEO 请示或提问）**：一切技术架构拆解、代码重构、Bug 修复、数据表定义与校验、接口契约、测试用例设计、CI/门禁调优、Git 提交与基线锁定、工程排期与任务推进顺序，全部由架构师直接拍板并落地交付。
- **仅允许升级至 CEO 的四类决策**：
  1. **方向性 / 战略性决策**：核心玩法变更、产品定位调整、里程碑重大方向或发售范围取舍。
  2. **商业 / 资源类决策**：付费外部资产或第三方服务采购、预算/人力/成本投入。
  3. **画面 / 审美 / 体验主观类决策**：美术风格基调、UI 视觉风格、音效配乐基调、战斗手感与节奏偏好。
  4. **不可逆高危业务决策**：商业合规、密钥策略、对外正式发版拍板。

## 工程红线（自动门禁 + Git Hook 强制检查）

- **Git 与资产规范**：已启用 `.githooks/`（`pre-commit` / `pre-push`）。`Assets/` 下任何新增或变更资源/目录必须伴随 `.meta`；`Assets/Data/*.json` 必须与 `Assets/Resources/Data/*.json` 保持完全同步；严禁提交 Photon AppId / 密钥 / `Library/` / `Build/` / `Reports/`。
- **确定性与模拟隔离**：`GameWorld` 在逻辑线程按固定步长运行，使用 `DeterministicRandom` 与 `GameClock`。表现层（`GlobalFire.Presentation`）只读 `PresentationFrame`，UI（`GlobalFire.UI`）只读 `PresentationFrame` 与只读配置 `DataManager`，禁止持活动世界或触发模拟 RNG。
- **权威随机与数据驱动**：凡玩法随机判定（情报真假、卡牌反噬、阵营概率）只能在服务端/权威逻辑白名单文件执行，禁止客户端使用 `UnityEngine.Random` / `Random.Range`；禁止在脚本中写死单位/卡牌/经济战斗数值。
- **渲染与平台**：Unity `2022.3.62f1`（C#9 / URP），禁止 HDRP API 或未包含的内置着色器；跨平台构建（Linux / Windows / macOS）与对象池/材质复用受预算约束。
- **视觉与需求防漂移（自动门禁锁定）**：所有美术与 UI 变更受 `harness/visual-contract.json`（v3.0-commercial-hd2d）与 `tools/harness/visual_gate.py` 强制校验——**终局产品为「等距 2D 精灵主角 + 3D URP 舞台光影/水体/特效」类 3D 体验（不转全 3D 模型游戏）；按 CEO 2026-12-20 拍板，单位全面商用焕新（放开老红警 2 轮廓死锁，允许现代/科幻化重构与高饱和炫酷发光重涂）；地图/环境/天气/水面/弹道特效以方案 A 明快日光海岸为主并支持一键切暴雨雷电，单位用贴地实时投影 + 炮火点光源照亮湿地 + 后坐轻震 + 高燃弹道；UI 保持与老版红警 2 原版右侧银灰钢甲×深海蓝指挥边栏基本一致、仅做高清清晰度提升与微优化；素材包重抠图仅作样板间内部占位，阶段 2 须合规原创重绘 8 方向/序列帧并通过 QA 与 CEO 验收**。

## 工程执行铁律（工欲善其事，必先利其器）

- **工具调研与前置准备**：非简单任务严禁“上来就硬干”。先盘点并优先调用确定性、低成本的本地高效工具（`rg`/`fd`/`jq`/AST/LSP/Skill/MCP/CLI），明确工具链路与前置条件后再执行；简单指令与结构化检索尽量不靠大模型硬拼。
- **止损与全局 Review（2–3 次阈值）**：复杂问题连续尝试 **2–3 次未解决**，必须立即停止盲目试错，回退全局视角重新做根因分析、检查工具链盲区或换架构方案，再行推进。

## 常用验证与编排命令

- 静态与防漂移基线检查：`python3 -m tools.harness check && python3 -m tools.harness visual-check && python3 -m tools.harness selftest`
- 快速 CI（门禁 + EditMode + PlayMode）：`./ci.sh --fast`（原基线 111+5 必须保留，当前 121+6）
- 全量 CI（含三平台构建与 Linux 实跑）：`./ci.sh`
- 双进程云端联机验收：`python3 tools/net_check.py` / `python3 tools/net_check.py --mixed`
- 视觉回归截图与性能采集：`python3 -m tools.harness capture --run <id> --size 1280x720`
- 多 Agent 编排工作流：`/gf-architect-team <需求>`、`/gf-arch-review`
