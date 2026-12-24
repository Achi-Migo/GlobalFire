# GlobalFire 自动驾驶开发进度（PROGRESS）

> 基线：`Achi-Migo/GlobalFire` main @ `d3de67da`，Unity 2022.3.62f1c1 / URP 12.1.15。
> 任务队列：`artifacts/autopilot/tasks.json`（GF-P1-01 … GF-P1-20）。
> 规则：每完成 1 个任务追加一节记录，写明改动文件、**实际执行**的验收命令与真实结果，然后执行一次 `git commit`（不推送）。
> 未实际运行的命令不得写成通过；需要 Unity / 许可证 / 真机 60 FPS / 主观美术签收而无法执行时，记入 `BLOCKERS.md`。

## 状态总览

| 任务 | Sprint | 标题 | 状态 | 完成时间 (IST) |
| --- | --- | --- | --- | --- |
| GF-P1-01 | 1 | 游戏模式开关：隔离原创 8 国/卡牌/信标 | pending | — |
| GF-P1-02 | 1 | 盟军/苏军阵营与电力数据结构 | pending | — |
| GF-P1-03 | 1 | 真实电力经济 | pending | — |
| GF-P1-04 | 1 | 矿区闭环 | pending | — |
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
