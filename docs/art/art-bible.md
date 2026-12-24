# GlobalFire 正式美术圣经（Art Bible）· 红警2 经典模式 HD-2D

> 版本：art-bible v1.1-A2（2026-12-24，Phase A2：红警2 式 2:1 斜视角 + 厚重手绘预渲染质感，待用户审批） · 前版 v1.0 · 适用：Phase 1 `classic_ra2` 的 36 个盟军/苏军/中立定义 · 不包含第三阵营。
> 配套：逐定义规格单 [specs/](specs/README.md) · 制作简报 [production-brief.md](production-brief.md) · 管线说明 [pipeline.md](pipeline.md) · 机器可读规格 `art/spec_sheets.json`。
> 本文所有相机/尺度/光照数字均**实测自代码**（文件与行号见各节），改代码必须同步改本文和 `tools/art/blender/gf_master_lib.py`。

## 0. 美术方向（已拍板）与版本记录

- **方向**：原创的单位/建筑设计，其**轮廓、比例、可读性和配色语言**让人联想到红警2——盟军是干净的蓝灰钢、苏军是厚重的红褐装甲。
- **红线**：绝不复制、描摹、改绘红警2（Westwood/EA）原版的模型、精灵、图标、截图或音频；不把这些素材交给外包或 AI 工具作为输入。`harness/visual-anchors/ra2_originals/` 里的原版截图只供内部轮廓比对，**不得外发、不得作为 AI 参考图上传**。
- **取代旧记录**：`harness/visual-contract.json` 中 2026-12-20 的“允许现代/科幻化重构、高饱和发光重涂”记录，自 2026-12-24 起被本方向取代（见契约 `revisions[0]` 与 `doctrine.unitArtDirection`）。自发光只用于功能性灯光（指示灯、电弧、晶体），不做装饰性霓虹灯带。
- **Phase A2 修订（2026-12-24，待审批）**：用户否决 Phase A“干净扁平 CG”样张，要求更接近红警2 的厚重手绘质感，并把经典模式改为红警2 式斜视角。本版据此改写 §1 支柱 4、§2 相机、§2.1 密度、§3 步兵尺度、§5 光照、§7 轮廓；旧数值保留在“旧版（legacy_topdown）”列，原创模式 `globalfire_original` 仍用旧相机。
- 产品形态不变：等距 2D 精灵主角 + 3D URP 舞台光影（不转全 3D 模型游戏）；UI 侧边栏规范不受本文影响。

## 1. 风格支柱

1. **一眼可读**：默认缩放下（灰熊坦克在 1080p 约 60×110 像素）靠轮廓就能分清兵种、阵营和朝向。
2. **红警2 的“分量感”**：盟军轻快、方正、干净；苏军宽厚、粗犷、焊接感重。体量差距要夸张（天启 ≈ 1.25 倍主战坦克）。
3. **写实材质、克制配色**：PBR 金属/漆面/橡胶/混凝土，饱和度中等；高饱和只给阵营色与功能灯。
4. **手绘预渲染的厚重感（A2）**：Albedo 里**烘焙**形体明暗（左上暖主光 + 右侧冷补光）、AO/缝隙暗部、边缘磨损高光、底部污渍、深色描边和少量色阶化/锐化，像红警2 时代的预渲染精灵；法线 + MSTE 仍保留，URP 太阳只做补充（MSTE 金属/光滑度已在后处理里压低，避免二次高光）。
5. **动作有节奏**：循环动画无缝；单次动画有明确起止姿态；帧数与 fps 严格按规格单。

## 2. 相机与投影（实测）

| 项 | 数值 | 来源 |
| --- | --- | --- |
| 投影预设 | 数据驱动：`gamemodes.json` 的 `cameraProjection`；`classic_ra2` = **`ra2_dimetric`**，`globalfire_original` = `legacy_topdown` | `Assets/Scripts/Presentation/Contracts/CameraProjection.cs` |
| 投影 | 正交（经典 CaptureStyle 0/1，默认） | `Assets/Scripts/UI/RtsCamera.cs` |
| 俯角 / 偏航（经典） | **30°（= asin(1/2)，地面正方形 → 2:1 菱形）/ 45°**，`Quaternion.Euler(30,45,0)`，镜头朝东北，看到物体的南面和西面 | CameraProjection.Ra2Dimetric |
| 俯角 / 偏航（旧版 legacy_topdown） | 56° / 0（朝正北） | CameraProjection.LegacyTopDown |
| 精灵朝向 | 四边形 billboard 直接取相机旋转，相机缺失时退回 `CameraProjection.Active.Rotation`；着色器把地面以下的顶点沿视线方向抬起（屏幕位置不变），避免低俯角下精灵下半截被地形遮挡 | `UnitSpriteRig.cs`、`GlobalFire_HD2D_UnitLit.shader` LiftBelowGround |
| 默认正交尺寸 | 经典 **112**（Style 0）/ 100（Style 1）；旧版 136 / 118 | CameraProjection.cs |
| 相机距离 | 斜视角：`30 + size / tan(pitch)`，远裁剪面随之动态加大；旧版公式不变 | RtsCamera.cs |
| 太阳 | 经典模式太阳偏航 +166°：默认晴天 Euler(48,-34) → (48,132)，光从西北高空来，画面上是**左上主光** | `TerrainView.cs` |
| 缩放范围 | orthographicSize 56（最大放大）… 1250（最远） | RtsCamera.cs L11 |
| 尺度 | 1 格 = 1 游戏米 = **12 Unity 世界单位**（`cellWorldSize: 12.0`） | `Assets/Data/buildings.json` L2 |
| 烘焙相机 | 正交、俯角 30°、偏航 45°（相机在西南方）、距离 30 m（只影响裁剪面）；`SPEC_VERSION gf-master-2` | `tools/art/blender/gf_master_lib.py` |
| 方向 | 方向 0 = 朝北（+Z / Blender +Y），**俯视顺时针**递增，与 `UnitSpriteDef.QuantizeDirection` 一致 | UnitSpriteDef.cs |

坐标换算：Blender (x, y, z) = Unity (x, z, y)；Blender 1 单位 = 1 游戏米。模型正面朝 Blender +Y。

> 透视风格（CaptureStyle 2–4，俯角 52°/42°/38°）只用于截图/展示模式，偏航跟随当前预设，精灵仍按 30°/45° 烘焙，透视误差可接受。旧版（56° 俯视）模式会用 30° 精灵显示，属已知取舍。
>
> 修正记录：旧版 `blender_hd2d_baker.py` 旋转相机枢轴时符号相反，会把东/西方向镜像；本次已改为与程序化代理和运行时一致（方向 4 = 朝东 = 画面向右）。

### 2.1 屏幕像素密度

屏幕每米像素 = 屏高 ÷ (2 × orthographicSize) × 12（经典 ortho 112；括号内为旧版 136）：

| 场景 | 每世界单位像素 | 每游戏米像素 |
| --- | --- | --- |
| 默认缩放 1280×720 | 3.21（2.65） | **38.6**（31.8） |
| 默认缩放 1920×1080 | 4.82（3.97） | **57.9**（47.6） |
| 最大放大 1920×1080（ortho 56） | 9.64 | **115.7** |

一格地面在 720p 下是 54.5 × 27.3 像素的 2:1 菱形（约为红警2 60×30 菱形的 0.9 倍）。

烘焙密度（单帧像素 ÷ 正交尺度，A2 因斜视角下物体更高而加大取景）：步兵 192/2.4 = 80 px/m；载具 256/4.2 = 61 px/m；1×1 建筑 320/3.2 = 100；2×2 建筑 320/6.4 = 50；3×3 建筑 640/9.6 = 67；4×4 建筑 640/12.8 = 50 px/m。默认缩放 720p 下都 ≥ 1.3 倍超采样（后处理按每帧 px/m 计算描边宽度）。

## 3. 尺度与单位尺寸

- 体积以 GF-P1-17 已接受的占位为基准（逐定义见规格单“体积”行，允许 ±10%）：步兵高约 0.86 m × **可读性放大 1.3（A2，红警2 式夸张步兵；四肢 ×1.3、头 ×1.22、武器 ×1.5 加粗）**、主战坦克约 1.26 × 2.3 × 0.82 m、天启/基地车约 1.25–1.3 倍。
- 建筑占地按 `footprint`（格），主体占满格子的 95%，四周留 2.5% 给地面接缝；**模型原点 = 占地中心地面**。
- 单位原点 = 车体/人体的地面中心；炮塔环中心必须在 x = y = 0（运行时炮塔层与车身共用枢轴，偏心炮塔暂不支持）。
- 帧内取景：正交尺度已按“16 方向 × 全部动画的并集”留足边距；模型任何姿态都不得超出取景框（烘焙后 bbox 碰边会被校验发现）。

## 4. 配色与阵营色

| 用途 | 建议 sRGB | 说明 |
| --- | --- | --- |
| 盟军主体 | #8E99A3 / #A7B1BA（蓝灰钢） | 干净、偏冷、低饱和 |
| 苏军主体 | #85705F / #6E5444（红褐装甲） | 偏暖、粗粝，可带锈迹 |
| 中性暗部 | #38393B | 履带、机械缝、炮管 |
| 履带/轮胎 | #292A2B | 粗糙、低金属 |
| 玻璃/光学 | #4D8CB3 | 高光滑度，少量自发光 |
| 功能灯 | 盟军暖黄 #FFC04D · 苏军电蓝 #73BFFF · 维修绿 #59A659 | 只放在 MSTE.A 自发光 |

**阵营色规则（与 `GlobalFire_HD2D_UnitLit.shader` 一致）**：
- MSTE.B = 255 的像素被替换为 `_TeamColor × saturate(亮度 × 1.45 + 0.08)`；其余写 0。只允许 0/255 二值（抗锯齿边缘除外）。
- 遮罩区域的 Albedo 画**中性灰**（亮度 0.45–0.65），用明暗表现结构；不要在遮罩下画饱和色。
- 面积：步兵约占可见面积 15–25%（头盔/上衣），载具 8–15%（炮塔顶盖、前翼板），建筑 5–10%（屋顶外沿/旗帜）；中立民用建筑为 0。
- 位置必须在 16 个方向里都至少有一处可见。

## 5. 光照规则

- 引擎太阳：默认晴天海岸 `sunny_coast` 为 Unity `Euler(48, -34, 0)`、强度 1.38、色 (255,244,214)；其他天气 storm (54,-22)、overcast (52,-28)、dusk (32,-58)（`MapWeatherProfile.cs`）。
- 换算到世界：光线朝向 (-0.374, -0.743, 0.555)，即太阳位于**东南方高空（仰角约 48°）**——画面上是右前方。
- 经典模式（A2）太阳为 Euler(48,132)：光从西北高空来，画面上是左上方。
- **A2 起精灵烘焙手绘式明暗**（`tools/art/paint_post.py`，在烘焙后对每帧执行，`bake --no-paint` 可关）：视空间主光 (-0.67,0.63,0.40) 暖色 + 补光 (0.75,-0.10,0.65) 冷色、环境 0.32，顶面亮度归一到 1.08；AO（Cycles `gf_ao` AOV，距离 0.45 m，强度 0.8）；法线发散得到的缝隙暗部；饱和度 ×1.18；28 级色阶化；非锐化掩模；按 px/m 计算宽度的深色描边；MSTE 金属 ×0.45、光滑度 ×0.62。
- 母版材质（`masters/gf_kit.py`）额外带程序化手绘层：拉伸噪声笔触色差、Bevel 与几何法线差得到的边缘磨损高光、按高度 + 噪声的底部污渍。
- 母版里的 `GF_Sun` 已按上式对齐，只用于美术预览和阴影参考通道。

## 6. 材质、通道与法线约定

| 通道 | 格式 | 内容 |
| --- | --- | --- |
| Albedo | RGBA8，sRGB | 基础色 + 直通 Alpha（非预乘），透明处 RGB = 0 |
| Normal | RGB8，线性 | **视空间（相机空间）法线**：x 向右、y 向上、z 指向观察者；编码 n×0.5+0.5；背景 (128,128,255) |
| MSTE | RGBA8，线性 | R = Metallic，G = Smoothness（= 1 − Roughness），**B = TeamMask**，A = Emissive；背景 (0,0,0,1) |

- 精灵四边形永远正对相机，所以视空间法线 = 四边形切线空间法线，着色器直接 `UnpackNormal`；**不要**输出模型自身切线空间法线。
- 母版材质必须经过节点组 `GF_MasterSurface`（Base Color / Metallic / Smoothness / TeamMask / Emissive / Emission Color / Normal + Use Normal Input）。节点组同时驱动 Cycles AOV（`gf_albedo`、`gf_normal`、`gf_mst`、`gf_emit`、`gf_alpha`，A2 新增 `gf_ao` 供手绘后处理），烘焙器只读这些 AOV，所以美术可以自由使用贴图和程序纹理。
- 参考数值：漆面钢 M 0.45–0.6 / S 0.45–0.6；裸钢 M 0.8–0.9 / S 0.55–0.7；橡胶/履带 M 0.1 / S 0.25；混凝土 M 0 / S 0.2；玻璃 M 0.1 / S 0.9。
- 贴图：母版内贴图 ≤ 2048²，PNG（颜色 sRGB，数据线性）或 EXR；全部打包进 .blend 或放 `art/masters/<defId>/textures/`，不得外链绝对路径。

## 7. 轮廓与可读性（默认缩放）

- 眯眼测试：把烘焙出的方向 0/4/8/12 缩到规格单“720p 屏幕尺寸”，黑白剪影仍能认出兵种。
- 关键结构最小尺寸：炮管直径 ≥ 0.08 m、步兵武器 ≥ 0.05 m（720p 下约 2–3 像素）；比这更细的细节只做材质，不做几何。
- A2：烘焙后处理给每帧加 1 像素级深色描边（宽度 = round(每米像素 / 40)，暗化到 0.28）和半透明外圈，保证在泥地/草地上轮廓清楚。
- 同类区分靠体量和剪影（灰熊 vs 犀牛、动员兵 vs 美国大兵），而不是只靠颜色。
- 主体与地形明度差 ≥ 20%（泥地 #6B5B45 左右）；阵营色区域与主体明度差 ≥ 10%。
- 炮塔/炮管朝向必须在 16 个方向都清楚；车辆前后要能分辨（车头灯/驾驶舱/排气）。

## 8. 受损状态

| 类别 | 表现 |
| --- | --- |
| 步兵 / 载具 | 不出受损精灵；运行时着色器按 HP 压暗（最低 0.58 倍）+ 在 `ATT_*_fx_smoke_0` 挂点出烟火特效 |
| 建筑 | `damaged`（HP < 50%）循环：裂缝、焦痕、断裂构件、灯光减弱；`destroyed`：废墟静帧，高度 ≤ 原来的 35%，无阵营色 |
| 断电 | `offline`：熄灭全部自发光、天线/风扇停转 |
| 建造 | `build_up`：12 帧自下而上，第 0 帧只剩地基，末帧与 idle 第 0 帧完全一致 |

## 9. 阴影与接触阴影

- 精灵不含地面、阴影捕捉面或投影（Albedo Alpha 外全透明；A2 描边外圈是 Alpha 96 的深色像素，不算投影）。
- 运行时由舞台做贴地实时投影（GF-P1-18 日光软阴影），所以模型底部轮廓要准确（履带、地基贴地）。
- 烘焙器额外输出 `shadow_*` 参考帧（阴影捕捉面，按太阳方向）放在 `build/art/frames/`，只用于评审接触感和调整运行时阴影，不进入游戏图集。

## 10. 动画

- 时间轴区间：每段动画在母版时间轴上占 `frames` 帧，起点用 marker `<part>:<anim>` 标记，场景属性 `gf_anims` 记录 start/frames/fps/step（默认 1 时间轴帧 = 1 精灵帧）。
- 每个物体一个 Action，命名 `GF_<defId>_<objectName>`；常量或线性插值都可以，烘焙只采样整帧。
- 循环动画首尾相接（末帧到首帧不跳）；单次动画末帧即保持姿态。
- 帧数/fps 以规格单为准（例：步兵 walk 6 帧 @12，载具炮塔 fire 3 帧 @15，建筑 build_up 12 帧 @12）。

## 11. 命名与目录

| 对象 | 规则 | 示例 |
| --- | --- | --- |
| 母版 | `art/masters/<defId>/<defId>_master.blend` | `art/masters/ra2_rhino/ra2_rhino_master.blend` |
| 部件集合 | `GF_Body` / `GF_Hull` / `GF_Turret` / `GF_Building` | — |
| 部件根 | `GF_Part_<part>`（父级 `GF_Root`） | `GF_Part_turret` |
| 网格物体 | `<part>_<描述>`，小写下划线 | `turret_barrel_main` |
| 挂点 | `ATT_<part>_<name>`（`muzzle_N`、`exhaust_N`、`fx_smoke_N`、`fx_fire_N`、`overhead`、`exit`、`dock`、`turret_mount`、`garrison_window_N`） | `ATT_turret_muzzle_0` |
| 序列图集 | `<defId>_<part>_<anim>_{Albedo,Normal,MSTE}.png` + `_meta.json` | `ra2_grizzly_turret_fire_MSTE.png` |
| 绑定信息 | `<defId>_rig.json`（世界尺寸、枢轴偏移、每方向挂点） | `ra2_grizzly_rig.json` |
| 输出目录 | `Assets/Art/Units/<defId>/`（全部带 .meta） | — |

## 12. 校验与验收

- 自动：`python3 -B tools/art/validate_art.py`（发布前加 `--strict`），并已接入 `tools/art/audit_deliverables.py` 第 [F] 项。
- 人工：默认缩放实机截图 + 方向 0/4/8/12 对照板 → 美术负责人 → 产品负责人（你）签收；签收后在 `art/provenance.json` 填 `approvedBy/approvedAt`、`stage: final`，清单改 `status: produced`、`shippable: true`。
