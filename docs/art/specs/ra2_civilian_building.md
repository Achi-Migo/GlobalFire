# 民用建筑（可驻军）（ra2_civilian_building）

> 自动生成：tools/art/gen_art_specs.py（改规格请改资产清单 / art_def_notes.py 后重新生成）。总规范见 [美术圣经](../art-bible.md)，交付流程见 [制作简报](../production-brief.md)。

| 项 | 规格 |
| --- | --- |
| 类别 / 阵营 | building / both |
| 定位 | 中立建筑，步兵可进驻 |
| 占地（格） | [2, 2] |
| 体积（游戏米 x × y × 高） | 1.9 × 1.9 × 1.11（1 m = 1 格 = 12 Unity 单位；取自已接受的占位尺度，允许 ±10%） |
| 屏幕尺寸（像素，斜视角包围盒宽 × 高） | 默认缩放 1080p ≈ 155×133；720p ≈ 104×89；最大放大 1080p ≈ 311×267 |
| 枢轴 | 原点 (0,0,0) = 地面接触点（占地中心）；精灵 pivot (0.5, 0.5) |
| 母版 | `art/masters/ra2_civilian_building/ra2_civilian_building_master.blend` |
| 输出 | `Assets/Art/Units/ra2_civilian_building/` |
| 体积预算 | 单文件 ≤ 4 MiB；本定义全部图集合计 ≤ 2.0 MiB |

## 部件与动画

### building：1 方向，单帧 320 px，正交尺度 6.4 m（烘焙密度 50.0 px/m）

| 动画 | 帧数 | fps | 循环 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `idle` | 1 | 1 | 是 | ✔ | 待机（循环） |
| `garrisoned` | 2 | 4 | 是 |  | 驻军（窗口枪火闪烁） |
| `damaged` | 1 | 1 | 是 | ✔ | 受损循环（HP<50%） |
| `destroyed` | 1 | 1 | 是 | ✔ | 废墟（静止） |

图集：`ra2_civilian_building_building_<anim>_{Albedo|Normal|MSTE}.png` + `_meta.json`

## 挂点（GF_Attach 空物体）

烘焙时按方向投影写入 `<defId>_rig.json`（精灵平面坐标，Unity 世界单位）。灰模已放好初始位置，美术按造型调整，**不得删除或改名**。

- `ATT_building_fx_fire_0`
- `ATT_building_fx_smoke_0`
- `ATT_building_fx_smoke_1`
- `ATT_building_garrison_window_0`
- `ATT_building_garrison_window_1`
- `ATT_building_overhead`

## 阵营色区域（MSTE.B = 255）

无（中立；驻军后由运行时显示占领方标记）

## 可读性要点（默认缩放）

窗户位置与 ATT_building_garrison_window_* 对应

## 红警2 手感参考（文字描述，原创设计）

两层左右的普通城镇楼房，平屋顶或坡屋顶，正面有一排窗户；驻军时窗口闪烁枪火。

> 只借“感觉”：轮廓比例、阵营配色语言、动作节奏。严禁复制、描摹或以原版模型/精灵/截图作为 AI 生成输入。
