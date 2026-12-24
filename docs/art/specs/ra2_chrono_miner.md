# 超时空采矿车（ra2_chrono_miner）

> 自动生成：tools/art/gen_art_specs.py（改规格请改资产清单 / art_def_notes.py 后重新生成）。总规范见 [美术圣经](../art-bible.md)，交付流程见 [制作简报](../production-brief.md)。

| 项 | 规格 |
| --- | --- |
| 类别 / 阵营 | vehicle / allies |
| 定位 | 盟军采矿车（瞬移回矿场） |
| 占地（格） | —（单位，无占地） |
| 体积（游戏米 x × y × 高） | 1.38 × 2.53 × 1.18（1 m = 1 格 = 12 Unity 单位；取自已接受的占位尺度，允许 ±10%） |
| 屏幕尺寸（像素，斜视角包围盒宽 × 高） | 默认缩放 1080p ≈ 160×139；720p ≈ 107×93；最大放大 1080p ≈ 320×278 |
| 枢轴 | 原点 (0,0,0) = 地面接触点（车体/人体中心投影）；精灵 pivot (0.5, 0.5) |
| 母版 | `art/masters/ra2_chrono_miner/ra2_chrono_miner_master.blend` |
| 输出 | `Assets/Art/Units/ra2_chrono_miner/` |
| 体积预算 | 单文件 ≤ 4 MiB；本定义全部图集合计 ≤ 4.0 MiB |

## 部件与动画

### hull：16 方向，单帧 256 px，正交尺度 4.2 m（烘焙密度 61.0 px/m）

| 动画 | 帧数 | fps | 循环 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `idle` | 1 | 1 | 是 | ✔ | 待机（循环） |
| `move` | 2 | 10 | 是 |  | 行进（履带/轮胎循环） |
| `harvest` | 4 | 10 | 是 |  | 采矿（循环） |

图集：`ra2_chrono_miner_hull_<anim>_{Albedo|Normal|MSTE}.png` + `_meta.json`

## 挂点（GF_Attach 空物体）

烘焙时按方向投影写入 `<defId>_rig.json`（精灵平面坐标，Unity 世界单位）。灰模已放好初始位置，美术按造型调整，**不得删除或改名**。

- `ATT_hull_dock`
- `ATT_hull_exhaust_0`
- `ATT_hull_fx_smoke_0`
- `ATT_hull_overhead`

## 阵营色区域（MSTE.B = 255）

驾驶舱两侧与货斗边沿

## 可读性要点（默认缩放）

蓝色发光环（MSTE.A 自发光）是唯一高亮；货斗满/空不做区分

## 红警2 手感参考（文字描述，原创设计）

厚实的方盒采矿车，车顶有发光的超时空装置环，科技感但仍是工业车辆。

> 只借“感觉”：轮廓比例、阵营配色语言、动作节奏。严禁复制、描摹或以原版模型/精灵/截图作为 AI 生成输入。
