# 灰熊坦克（ra2_grizzly）

> 自动生成：tools/art/gen_art_specs.py（改规格请改资产清单 / art_def_notes.py 后重新生成）。总规范见 [美术圣经](../art-bible.md)，交付流程见 [制作简报](../production-brief.md)。

| 项 | 规格 |
| --- | --- |
| 类别 / 阵营 | vehicle / allies |
| 定位 | 盟军主战坦克 |
| 占地（格） | —（单位，无占地） |
| 体积（游戏米 x × y × 高） | 1.26 × 2.3 × 0.82（1 m = 1 格 = 12 Unity 单位；取自已接受的占位尺度，允许 ±10%） |
| 屏幕尺寸（像素，斜视角包围盒宽 × 高） | 默认缩放 1080p ≈ 146×114；720p ≈ 97×76；最大放大 1080p ≈ 291×228 |
| 枢轴 | 原点 (0,0,0) = 地面接触点（车体/人体中心投影）；精灵 pivot (0.5, 0.5)；炮塔环中心必须位于 x=y=0 |
| 母版 | `art/masters/ra2_grizzly/ra2_grizzly_master.blend` |
| 输出 | `Assets/Art/Units/ra2_grizzly/` |
| 体积预算 | 单文件 ≤ 4 MiB；本定义全部图集合计 ≤ 4.0 MiB |

## 部件与动画

### hull：16 方向，单帧 256 px，正交尺度 4.2 m（烘焙密度 61.0 px/m）

| 动画 | 帧数 | fps | 循环 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `idle` | 1 | 1 | 是 | ✔ | 待机（循环） |
| `move` | 2 | 10 | 是 |  | 行进（履带/轮胎循环） |

图集：`ra2_grizzly_hull_<anim>_{Albedo|Normal|MSTE}.png` + `_meta.json`

### turret：16 方向，单帧 256 px，正交尺度 4.2 m（烘焙密度 61.0 px/m）

| 动画 | 帧数 | fps | 循环 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `idle` | 1 | 1 | 是 | ✔ | 待机（循环） |
| `fire` | 3 | 15 | 否 |  | 开火（单次） |

图集：`ra2_grizzly_turret_<anim>_{Albedo|Normal|MSTE}.png` + `_meta.json`

## 挂点（GF_Attach 空物体）

烘焙时按方向投影写入 `<defId>_rig.json`（精灵平面坐标，Unity 世界单位）。灰模已放好初始位置，美术按造型调整，**不得删除或改名**。

- `ATT_hull_exhaust_0`
- `ATT_hull_fx_smoke_0`
- `ATT_hull_overhead`
- `ATT_hull_turret_mount`
- `ATT_turret_muzzle_0`

## 阵营色区域（MSTE.B = 255）

炮塔顶盖与车体前翼板

## 可读性要点（默认缩放）

与犀牛同屏时：灰熊更窄更方正、炮塔更小；炮管方向在 16 方向下都清晰

## 红警2 手感参考（文字描述，原创设计）

方正、低矮、线条干净的中型坦克，蓝灰钢涂装，居中紧凑炮塔配一根中等长度主炮；轻快、利落。

> 只借“感觉”：轮廓比例、阵营配色语言、动作节奏。严禁复制、描摹或以原版模型/精灵/截图作为 AI 生成输入。
