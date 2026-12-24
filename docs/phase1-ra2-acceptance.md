# Phase 1 红警2经典模式验收报告（GF-P1-20）

- 生成时间：2026-12-24 05:48 IST；验收基于本地提交 45c616f + 本任务改动（ci.sh 自然终局实跑固定为原创模式）
- 环境：Linux 容器，Unity 2022.3.62f1c1（中国版），xvfb + llvmpipe 软件渲染。**不是目标硬件**，以下帧率仅供参考，不能当作真机结果。
- 结论：所有能自动化的检查都通过，只有 golden 画面门禁失败，原因是锁定图需要重新人工批准。真机 60 FPS、主观美术和手感签收、golden 重新批准这三项需要人工完成。所以 Phase 1 总验收门暂时**不能标为通过**（任务状态 blocked）。

## 1. 自动化检查结果

| 检查 | 命令 | 退出码 | 结果 |
| --- | --- | --- | --- |
| 全量 CI | `./ci.sh` | 1 | 13 项中 12 项 PASS（含架构门禁、golden 基线完整性、Texture 门禁、EditMode 333、PlayMode 8、覆盖率 67.97%、性能基准、三平台构建、发货版实跑、自然终局）；**golden 画面门禁 FAIL**（见 §3）。报告：Reports/ci-20261224-054319 |
| 视觉截图 | `python3 -m tools.harness capture --run autopilot-final --size 1280x720` | 0 | 12/12 场景 PASS（经典 base/move/center/production/end/perf/normal/input/slice + 原创 legacy-input/legacy-end/legacy-normal） |
| 审计 | `python3 -B tools/art/audit_deliverables.py` | 0 | AUDIT_RESULT: PASS（零 Yuri、Presentation 隔离、.meta/GUID、Data 同步） |
| 审计（harness） | `python3 -B tools/art/audit_deliverables.py --harness-check` | 0 | HARNESS_CHECK_CLEAN_CLONE: PASS（ENV-01 既有 WARN） |
| 视觉契约 | `python3 -m tools.harness visual-check` | 0 | PASS（46 类单位契约） |
| harness 自测 | `python3 -m tools.harness selftest` | 0 | PASS（11 项） |
| golden 基线完整性 | `python3 -m tools.harness golden-check` | 0 | PASS（4 张锁定图存在且哈希一致；不做重新渲染比对） |

## 2. 性能（非目标硬件）

- EditMode 性能基准（ci.sh，阈值 +15%）：PASS。deterministic_random_100k 均值 0.185 ms（基线 0.326 ms）；gameworld_step_40u 均值 1.285 ms（基线 2.545 ms）。
- 实机 perf 场景（llvmpipe 软件渲染，1280x720，60 秒）：fps=22.34，p50=42.73 ms，p95=51.77 ms，p99=101.59 ms，gc0=1，材质数 95→95（无泄漏），池峰值 42。软件渲染不代表 GPU 真机，**60 FPS 目标未验证**。

## 3. golden 画面门禁失败（需要人工重新批准）

- `harness/visual-golden/golden.json` 的 4 张锁定图（base 场景 style0–3，approvedBy=ceo，2026-12-23）拍的是 Phase 1 之前的原创模式开局：HQ + 坦克/步兵、$800、原创侧边栏。
- Phase 1 把默认模式改成了红警2经典：MCV 开局、$10000、四页签经典侧边栏、新的程序化图集、经典地图舞台。现在的 base 场景渲染和锁定图差别很大（ssim 0.44–0.64，阈值 ≥0.99）。差异图：Reports/golden/ci-20261224-054319/*/triptych.png（仓库外副本：/workspace/globalfire-review/golden-drift/）。
- 锁定图的 lock 命令要求填写批准人，属于人工拍板，自动驾驶不能代为批准。人工可选：①用 `python3 -m tools.harness.golden lock --id … --from … --approve-by <你>` 把经典模式的新渲染锁定为新基线；②让 golden 门禁按原创模式（`-gfmode globalfire_original`）渲染比对。

## 4. 可玩性确认

- classic_ra2 从 MCV 展开到全歼胜利：由 EditMode 集成测试覆盖（核心循环 MCV → 电厂 → 精炼厂/采矿 → 兵营/战车工厂，GF-P1-06；全歼判胜，GF-P1-11）；截图 normal 场景中双方 AI 展开 MCV、建基地、出兵（60 秒时存活 4v5）；end 场景是脚本化的全歼结算画面。实时自动跑的经典对局在 120 秒窗口内不会自然结束（第一次全量 CI 的 trace：模拟 420 秒时存活 28v22，仍在进行），所以**完整自然对局打到全歼需要人工试玩确认**。
- globalfire_original 仍可进入：legacy-input / legacy-end / legacy-normal 三个截图场景 PASS；ci.sh 发货版实跑（`-gfmode globalfire_original`）在 tick=1367 自然结束（GAME_ENDED winner=1 reason=beacon_score）。

## 5. 人工签收（待办）

1. 真机 60 FPS：在目标 GPU 机器上跑 perf 场景或正常对局，记录 fps / p95。
2. 主观美术与手感：程序化代理图集是占位美术（用户 2026-12-24 10:01 IST 已接受为占位）；侧边栏/HUD 风格、地图舞台观感、操作手感需要人工签收。
3. golden 锁定图重新批准（§3）。
4. 人工试玩一局完整经典对局（MCV → 全歼）。
