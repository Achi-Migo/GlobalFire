# 盟军工程师（ra2_allied_engineer）

> 自动生成：tools/art/gen_art_specs.py（改规格请改资产清单 / art_def_notes.py 后重新生成）。总规范见 [美术圣经](../art-bible.md)，交付流程见 [制作简报](../production-brief.md)。

| 项 | 规格 |
| --- | --- |
| 类别 / 阵营 | infantry / allies |
| 定位 | 占领/修理建筑 |
| 占地（格） | —（单位，无占地） |
| 体积（游戏米 x × y × 高） | 0.24 × 0.24 × 0.83（1 m = 1 格 = 12 Unity 单位；取自已接受的占位尺度，允许 ±10%） |
| 屏幕尺寸（像素，宽 × 深） | 默认缩放 1080p ≈ 11×11；720p ≈ 8×8；最大放大 1080p ≈ 28×28 |
| 枢轴 | 原点 (0,0,0) = 地面接触点（车体/人体中心投影）；精灵 pivot (0.5, 0.5) |
| 母版 | `art/masters/ra2_allied_engineer/ra2_allied_engineer_master.blend` |
| 输出 | `Assets/Art/Units/ra2_allied_engineer/` |
| 体积预算 | 单文件 ≤ 4 MiB；本定义全部图集合计 ≤ 2.0 MiB |

## 部件与动画

### body：8 方向，单帧 128 px，正交尺度 1.6 m（烘焙密度 80.0 px/m）

| 动画 | 帧数 | fps | 循环 | 必需 | 说明 |
| --- | --- | --- | --- | --- | --- |
| `idle` | 4 | 6 | 是 | ✔ | 待机（循环） |
| `walk` | 6 | 12 | 是 |  | 行走（循环，移动时播放） |
| `die` | 8 | 12 | 否 | ✔ | 死亡（单次，末帧保持） |

图集：`ra2_allied_engineer_body_<anim>_{Albedo|Normal|MSTE}.png` + `_meta.json`

## 挂点（GF_Attach 空物体）

烘焙时按方向投影写入 `<defId>_rig.json`（精灵平面坐标，Unity 世界单位）。灰模已放好初始位置，美术按造型调整，**不得删除或改名**。

- `ATT_body_overhead`

## 阵营色区域（MSTE.B = 255）

安全帽与工具包条带

## 可读性要点（默认缩放）

无枪管轮廓；黄色工具包是关键识别色

## 红警2 手感参考（文字描述，原创设计）

不持武器、背着工具包的技术兵，走路略弓背，动作谨慎。

> 只借“感觉”：轮廓比例、阵营配色语言、动作节奏。严禁复制、描摹或以原版模型/精灵/截图作为 AI 生成输入。
