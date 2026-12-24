# GlobalFire · 红警2 经典模式 HD-2D 原创资产规格（GF-P1-16）

> 机器可读清单：`tools/art/hd2d_ra2_asset_manifest.json`（由 `python3 -B tools/art/verify_hd2d_pipeline.py` 第 7 项校验）。
> 范围：Phase 1 `classic_ra2` 的盟军 / 苏军单位与建筑（含中立可驻军民用建筑），共 36 个定义。不包含第三阵营。
> 本文档只定义规格、命名和管线；目前**没有**任何资源产出，清单中每一项都是 `status: spec_only`、`shippable: false`。

## 1. 来源与授权红线

- 交付资源必须来自**项目原创 3D 母版**，经 `tools/art/blender_hd2d_baker.py` 烘焙、`tools/art/atlas_packer.py` 打包，并登记进 `harness/asset-ledger.json`（`status: original`、`license: project-owned-*`）。
- 禁止作为交付素材：`Assets/Art/Units/D4Pack`（素材包重抠图，只是样板间占位，不可商用）；红警2 原版提取素材（SHP / VXL / MIX 及其截图、描摹）；任何授权不明的第三方素材。
- `harness/visual-anchors/ra2_originals/` 只用于轮廓与可读性比对，不得进入交付资源。
- 视觉方向以 `harness/visual-contract.json`（v3.0-commercial-hd2d）为准：等距 2D 精灵主角 + 3D URP 舞台光影；精灵里不烘焙阴影和地板，阴影由运行时贴地投影负责。

## 2. 相机与锚点

| 项 | 规格 |
| --- | --- |
| 投影 | 正交（Orthographic） |
| 俯角 | 56°（与 BattleFeedback 默认相机一致）；SliceMode 预览 38° |
| 方向 0 | 正北（+Z），顺时针递增，与 Unity `FacingAngle` 和 `UnitSpriteDef.ComputeFrameUV` 量化规则一致 |
| 锚点 | 模型原点 = 地面接触点 = 帧中心，归一化 pivot (0.5, 0.5) |
| 防抖 | 同一 `{defId}/{part}/{anim}` 的全部方向和帧共用一个紧致包围盒（`compute_shared_tight_bbox`），锚点不随帧跳动 |

## 3. 通道与阵营色

| 通道 | 格式 | 内容 |
| --- | --- | --- |
| Albedo | RGBA8 | 纯基础色 + Alpha，不含烘焙光照和阴影 |
| Normal | RGB8 | 法线，供 URP ForwardLit 实时受光（炮火点光源照亮） |
| MSTE | RGBA8 | R = Metallic，G = Smoothness，**B = TeamMask**，A = Emissive |

阵营色：可着色区域在 MSTE.B 写 255，其余写 0；Albedo 里对应区域保持中性灰，由着色器用玩家色乘亮度来替换。

## 4. 各类资产规格

| 类别 | 部件 | 方向 | 单帧尺寸 | 正交尺度 | 动画（帧数 @ fps） |
| --- | --- | --- | --- | --- | --- |
| 步兵 | body | 8 | 128 px | 1.6 | idle 4@6（循环）、walk 6@12（循环，火箭飞行兵为 fly）、fire 4@12（有武器时）、die 8@12；美国大兵另有 deploy 6@12、deployed_fire 4@12 |
| 载具 | hull | 16 | 256 px | 4.2 | idle 1、move 2@10（履带/轮胎循环）；无炮塔的武装载具加 fire 3@15；基地车加 deploy 8@12；矿车加 harvest 4@10 |
| 载具 | turret（灰熊、犀牛、天启、幻影、多功能步兵车） | 16 | 256 px | 4.2 | idle 1、fire 3@15（后坐） |
| 建筑 | building | 1 | 按占地 256 或 512 px | 2.4 × 最大边格数 | build_up 12@12、idle 4@6（运转循环）、damaged 4@6、offline 1（耗电建筑和防御：断电）、fire 4@12（无炮塔的防御）、destroyed 1（废墟） |
| 建筑 | turret（哨戒炮、光棱塔） | 16 | 256 px | 4.2 | idle 1、fire 3@15 |
| 民用建筑 | building | 1 | 256 px | 4.8 | idle 1、garrisoned 2@4（驻军时窗口闪烁）、damaged 1、destroyed 1 |

必需动画：步兵 idle + die；载具 idle；建筑 idle + damaged + destroyed。完整逐项清单见 JSON。

## 5. 命名

| 对象 | 模板 | 示例 |
| --- | --- | --- |
| 单帧（烘焙输出） | `{channel}_{anim}_d{dir:02}_f{frame:02}.png` | `albedo_walk_d03_f05.png` |
| 旧版单帧（无动画） | `{channel}_{dir:02}.png` | `albedo_07.png` |
| 序列图集 | `{defId}_{part}_{anim}_{Channel}.png`（Channel = Albedo / Normal / MSTE） | `ra2_gi_body_walk_Albedo.png` |
| 图集元数据 | `{defId}_{part}_{anim}_meta.json` | `ra2_rhino_turret_fire_meta.json` |
| 输出目录 | `Assets/Art/Units/{defId}/`（每个文件都要配 .meta） | `Assets/Art/Units/ra2_gi/` |

## 6. 序列图集布局

- 单元序号 `index = dir × frames + frame`，从左上角按行优先排列。
- 列数取最接近 √(单元数) 的 2 的幂；图集宽高各自向上取 2 的幂，上限 4096。单元可以不是正方形，`meta.json` 的 `frameAspect` 记录原始宽高比，播放端据此还原。
- 打包后照常执行 `harness/texture-policy.json` 门禁：POT、透明边缘、体积上限 4 MB。

## 7. 管线命令

```bash
# 1) 在原创 .blend 母版上烘焙一段动画（Blender 无头模式）
blender --background ra2_gi.blend --python tools/art/blender_hd2d_baker.py -- \
  --unit ra2_gi --part body --dirs 8 --size 128 --ortho-scale 1.6 \
  --anim walk --frames 6 --frame-start 1 \
  --out build/hd2d_frames/ra2_gi_body --pack Assets/Art/Units/ra2_gi --cell-size 128

# 2) 只打包已有单帧
python3 -B tools/art/atlas_packer.py --input-dir build/hd2d_frames/ra2_gi_body \
  --out-dir Assets/Art/Units/ra2_gi --unit ra2_gi --part body --dirs 8 \
  --anim walk --frames 6 --cell-size 128 --validate

# 3) 不需要 Unity / Blender 的校验
python3 -B tools/art/atlas_packer.py --smoke-test --out-dir /tmp/gf_smoke_atlas
python3 -B tools/art/atlas_packer.py --smoke-test --anim walk --frames 6 --dirs 8 --out-dir /tmp/gf_seq
python3 -B tools/art/verify_hd2d_pipeline.py
```

## 8. 规模与验收

- 36 个定义、163 段序列图集，每个通道约 2,900 帧（数字以校验脚本输出为准）。
- 资源产出后，对应清单项改为 `status: produced`；要改成 `shippable: true`，必须先登记资产台账，并通过 QA 和人工美术验收（GF-P1-17 / GF-P1-20 的人工门禁）。
