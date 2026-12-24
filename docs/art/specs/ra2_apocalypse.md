# 天启坦克（ra2_apocalypse）

> 自动生成：tools/art/gen_art_specs.py（改规格请改资产清单 / art_def_notes.py 后重新生成）。总规范见 [美术圣经](../art-bible.md)，交付流程见 [制作简报](../production-brief.md)。

| 项 | 规格 |
| --- | --- |
| 类别 / 阵营 | vehicle / soviets |
| 定位 | 苏军超重型坦克 |
| 占地（格） | —（单位，无占地） |
| 体积（游戏米 x × y × 高） | 1.57 × 2.88 × 0.82（1 m = 1 格 = 12 Unity 单位；取自已接受的占位尺度，允许 ±10%） |
| 屏幕尺寸（像素，斜视角包围盒宽 × 高） | 默认缩放 1080p ≈ 182×132；720p ≈ 121×88；最大放大 1080p ≈ 364×264 |
| 枢轴 | 原点 (0,0,0) = 地面接触点（车体/人体中心投影）；精灵 pivot (0.5, 0.5)；炮塔环中心必须位于 x=y=0 |
| 母版 | `art/masters/ra2_apocalypse/ra2_apocalypse_master.blend` |
| 输出 | `Assets/Art/Units/ra2_apocalypse/` |
| 体积预算 | 单文件 ≤ 4 MiB；本定义全部图集合计 ≤ 4.0 MiB |

## 部件与动画

### hull：16 方向，单帧 256 px，正交尺度 4.2 m（烘焙密度 61.0 px/m）

| 动画 | 帧数 | fps | 循环 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `idle` | 1 | 1 | 是 | ✔ | 待机（循环） |
| `move` | 2 | 10 | 是 |  | 行进（履带/轮胎循环） |

图集：`ra2_apocalypse_hull_<anim>_{Albedo|Normal|MSTE}.png` + `_meta.json`

### turret：16 方向，单帧 256 px，正交尺度 4.2 m（烘焙密度 61.0 px/m）

| 动画 | 帧数 | fps | 循环 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `idle` | 1 | 1 | 是 | ✔ | 待机（循环） |
| `fire` | 3 | 15 | 否 |  | 开火（单次） |

图集：`ra2_apocalypse_turret_<anim>_{Albedo|Normal|MSTE}.png` + `_meta.json`

## 挂点（GF_Attach 空物体）

烘焙时按方向投影写入 `<defId>_rig.json`（精灵平面坐标，Unity 世界单位）。灰模已放好初始位置，美术按造型调整，**不得删除或改名**。

- `ATT_hull_exhaust_0`
- `ATT_hull_fx_smoke_0`
- `ATT_hull_overhead`
- `ATT_hull_turret_mount`
- `ATT_turret_muzzle_0`
- `ATT_turret_muzzle_1`

## 阵营色区域（MSTE.B = 255）

炮塔侧面与车体前部

## 可读性要点（默认缩放）

双炮管与 1.25 倍体量必须在最远缩放下可辨

## 红警2 手感参考（文字描述，原创设计）

巨大的双管超重型坦克，双履带、厚重炮塔、两根并列主炮，是战场上最有压迫感的车辆。

> 只借“感觉”：轮廓比例、阵营配色语言、动作节奏。严禁复制、描摹或以原版模型/精灵/截图作为 AI 生成输入。
