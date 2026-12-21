# 全球烽火 — 样板间（Vertical Slice）效果与实施计划

- **作者**：Winston（主控架构师 / `architect-lead`）
- **日期**：2026-12-20（v2.0 终版校准，同步 CEO 2026-12-20 全部拍板）
- **触发**：CEO 拍板「做样板间验证 + 终局确认 2D 等距游戏（类 3D 震撼体感）+ 全面商用焕新炫酷风 + 核心高燃三件套」
- **范围**：技术方案与实施契约文档。**采购 / 预算 / 外包等资源类决策已按 CEO 2026-12-20 拍板口径校准**，本文不再保留"阶段 2 转全 3D 模型"假设。
- **调研方式**：只读审计 + 方案校准。素材包仍隔离在 `Reports/scratch/pack-audit/`（**未解压进 `Assets/`**）；契约已同步升级为 `harness/visual-contract.json`（`v3.0-commercial-hd2d`），`golden` 画面门禁继续有效。
- **与既有评估的关系**：`_bmad-output/program-globalfire/tech-evaluation-art-assets/tech-evaluation-art-assets.md`（445 行）的「工程自有美术资产为 0」「程序化网格不能直接贴图」盘点仍然成立；**但其"转 3D 模型"路线假设已按 CEO 最新拍板正式废除，终局明确为 HD-2D（2D 精灵主角 + 3D URP 光影舞台）**。

---

## 0. 一页结论（CEO 级 · 已按 2026-12-20 拍板校准）

1. **素材包不能直接用，但可作样板间内部占位**：121 张 PNG 中 **66 张带 alpha 精灵 100% 存在内部抠图破洞**（中位数 10,080px），4 张地砖全部不平铺；**严禁直接使用包内 RGBA 与地砖**，只允许从完好的 `DarkBG` / `Raw_Sheets_2K` 重抠后作为样板间内部占位，**绝不进正式商用发布版**。
2. **单位美术路线已由 CEO 拍板改为「全面商用焕新 · 炫酷发光重涂风」**：放开老红警 2 原版轮廓死锁限制，允许现代/科幻化重构、高饱和金属与发光灯带（`harness/visual-contract.json` 已升级至 `v3.0-commercial-hd2d`）。素材包画风可作样板间内部风格验证占位；阶段 2 正式量产时按此方向**合规原创重绘全套 8 方向与序列帧**，从根上化解原版 IP 轮廓风险。
3. **UI 维持现有代码渲染**：包内三套侧边栏分辨率不足（437×964），现有 `HudRenderer.cs` 代码渲染的经典银灰钢甲×深海蓝右侧边栏已通过门禁，切片无需重做。
4. **地砖不可平铺，需替换**：包内 4 张地砖接缝比值 1.45–3.74 且烘焙了不可重复特征，不能平铺；需替换或采购真正可平铺的 PBR 地表套件。
5. **特效缺序列帧但黑底干净**：包内 6 张 `VFX/Textures_Additive/` 黑底干净，可加色叠加，接入 `BattleFeedback` 对象池并叠加**核心高燃三件套**（炮火实时点光源照亮湿地 + 后坐力轻震屏 + 冲击波环/光棱/导弹浓烟）。
6. **Editor 脚本安全但不入库**：`RA2AutoImporter.cs` 实际 37 行、0 危险 API，但全局 PPU=100 且关闭精灵 mipmap 不适合本工程，改用自写受控导入脚本。
7. **推荐终局路线（已校准）：HD-2D（等距 2D 精灵主角 + 3D URP 舞台光影/水体/特效）**：**彻底放弃"阶段 2 转成 3D 模型游戏"的旧方案**。样板间用 2D 卡片 + 水平镜像 + 贴地实时投影 + 实时点光源火光照明 + 后坐轻震屏 + 明快日光/暴雨雷暴一键切换，验证「2D 做出类 3D 真实震撼感」；阶段 2 攻关合规原创 **8 方向 + 完整序列帧 + 同视角步兵** 量产管线。
8. **样板间范围一句话**：做一个 **100m×100m、构图对齐海岸基地的「HD-2D 高燃切片」**，默认以 **明快日光海岸（Style A）** 为主，并支持一键切 **暴雨雷电强反光模式** 验收「火光照亮水洼与装甲」的类 3D 震撼体感。
9. **工期 / 预算（估算）**：约 **31 人日**（因将点光源照亮、后坐轻震提级到样板间，在原 29 人日基础上 +2 人日；1 人全职 ≈6 周 / 2 人并行 ≈3.5 周）；环境缺口采购仍以小额环境包为主，单位正式重绘预算留待样板间验收通过后在阶段 2 批复。
10. **最高风险（已重构管控）**：① 商用合规边界（已锁定「素材包仅内部占位、正式版合规原创重绘」）；② RGBA 抠图破洞误用（已禁用 RGBA、强制 DarkBG 重抠）；③ 2D 卡片与 3D 舞台的光影一致性（靠贴地投影 + 朝上受光 + 点光源照明地面解决，不依赖高风险通用法线强算）。

---

## 1. 素材包审计结论

### 1.1 审计方法与证据

| 项 | 事实 |
| :--- | :--- |
| 压缩包 | `upload/RA2_Unity_AAA_Ultimate_Pack.zip`，142,341,029 字节 |
| 解压后 | 137 MB，**142 个文件：121 PNG + 19 JPG + 1 md + 1 cs**（与自述一致） |
| 包内根路径 | **单一前缀 `Assets/RA2_AssetPack/`** —— 若在工程根目录解压会**直接污染 `Assets/`**。本次已隔离到 `Reports/scratch/pack-audit/` |
| 打包时间 | 全部文件时间戳集中在 **2026-12-19 16:12–16:22**（约 10 分钟内产出） |
| 许可 / 来源 | **无 LICENSE、无 provenance、无 credits、无 AI 模型披露**；PNG 无 EXIF、无 `tEXt`/`iTXt` 生成元数据块 |
| 量化审计 | ImageMagick + numpy 逐文件实测：尺寸、alpha 直方图、不透明/半透明包围盒、贴边裁切、内部破洞（4-连通泛洪）、接缝比值 |
| 目视审计 | `read_image` 逐类查看 + 联系表 + 品红底抠图检查 + A02 并排对照板 + 2×2 平铺与接缝特写 |
| 逐资产明细 | `_bmad-output/program-globalfire/vertical-slice-art/asset-audit-pack.csv`（140 行，含 width/height/has_alpha/opaque_pct/semi_pct/content_bbox/edge_clip/interior_hole_px/semi_overhang_px/bytes） |
| 审计证据图 | `Reports/scratch/audit/`：`combat_rgba.png`、`idle_rgba.png`、`buildings.png`、`support_ui.png`、`vfx.png`、`kv.png`、`a02_board.png`、`magenta_check.png`、`gi_check.png`、`seams.png`、`tile_*.png`、`wf_grid.png` |

### 1.2 逐类三档判定

| 类别 | 文件数 | 判定 | 说明 |
| :--- | :---: | :---: | :--- |
| `Sprites/Units_AAA_Combat_RGBA/` | 24 | **需返工（重抠 + 不可直接用）** | 抠图系统性损坏；烘焙炮口火焰/硝烟/地面阴影；单朝向；步兵视角错位；与 A02 冲突 |
| `Sprites/Units_AAA_Combat_DarkBG/` | 24 | **需返工（仅重抠）** | **图像本身完好**（906×765 / 908×765 整格未裁），是重抠的最佳来源。返工内容 = 抠图 |
| `Sprites/Units_Idle_RGBA/` | 24 | **需返工（重抠 + 造型不匹配）** | 抠图同样损坏；**且与 Combat 版是两套独立生成的模型，不能做 idle↔combat 状态切换** |
| `Sprites/Units_Support_RGBA/` | 6 | **需返工（重抠 + 造型违规）** | 抠图损坏；武装矿车/自爆卡车造型直接违反契约 |
| `Sprites/Buildings_RGBA/` | 12 | **需返工（重抠）** | 12 张里**画质最高、视角最一致**的一类；抠图边缘有破洞但主体完好；3 张贴边裁切 |
| `Sprites/Buildings_DarkBG/` | 12 | **需返工（仅重抠）** | 完好，重抠来源 |
| `VFX/Textures_Additive/` | 6 | **可直接用（有限）** | 黑底干净，可加色叠加；**但全是单帧静帧，无序列帧** |
| `UI/Panels_RGBA/` + `UI/Buttons_RGBA/` | 9 | **不可用（与契约冲突）** | 科幻全息风 + 分辨率不足 + 黑金红违反契约；现有代码 HUD 已满足契约 |
| `Textures/Terrain/` | 4 | **不可用（不平铺）** | 4 张全部有可见接缝 + 烘焙不可重复特征 + 非正方形非 2 的幂 |
| `Scenes/KeyVisuals_And_Loading/` | 7 | **参考用（画风不符）** | 6/7 是阴雨雷暴，与方案 A「明快日光」不同调；仅 `Scene_06_Isometric_JunglePrismDefense.jpg` 接近 |
| `Raw_Sheets_2K/` | 12 | **可直接用（最佳重抠来源）** | 2720×1530，主体完好，深海军蓝底（约 `#0a1020`），非纯黑，比 DarkBG 更适合抠图 |
| `Editor/RA2AutoImporter.cs` | 1 | **安全，但不建议入库** | 37 行，0 危险 API；参数不适合本工程（见 §1.5） |
| **整体缺失** | — | **缺失** | ① 8 方向朝向（全部单朝向）；② 任何动画/序列帧；③ 骨骼/网格；④ 许可与来源；⑤ 与 A02 同源的单位美术；⑥ 可平铺地表；⑦ 植被；⑧ 真正的水面 shader |

### 1.3 关键缺陷（带文件名与实测数据）

#### D-1 视角：车辆/建筑一致，步兵全部错位 —— **重大**

- **车辆与建筑**：约 **33–35° 俯角、约 48° 方位角**，彼此大致一致。
  - 实测方法：以 `Sprites/Buildings_RGBA/Common_WarFactory.png`（828×692）底座为正方形假设，取最左 / 最下 / 最右不透明点 **L=(12,450) B=(385,680) R=(812,470)**，得两前缘斜率 0.617 / 0.492 → **俯角 asin(√(0.617×0.492)) = 33.4°，方位 atan(√(0.617/0.492)) = 48.2°**（网格叠加证据：`Reports/scratch/audit/wf_grid.png`）。
  - 该数值**不是元数据，是从图像反推的估算**；精确标定必须进引擎实测（列入 S0）。
- **全部 10 个步兵**（GI、动员兵、海豹、谭雅、尤里、超时空军团兵、磁暴步兵、辐射工兵、火箭飞行兵、解放军）在 Combat 与 Idle 两套里**都是正面全身立绘**，与车辆/建筑视角完全不匹配。证据：`Reports/scratch/audit/combat_rgba.png`、`idle_rgba.png`、`gi_check.png`。
- 空中单位（黑鹰、基洛夫）与水面单位（航母、无畏、台风）俯角更低、更接近侧视，与地面车辆也不完全一致。

#### D-2 单朝向：全部 24+24+6 张只有 1 个朝向 —— **重大**

- 无任何 8 方向素材。全部车辆**车头朝左下**。
- **且与 CEO 已签收的 A02 板朝向相反**：A02 板（`a02_golden_slice_side_by_side_board.jpg`）里灰熊/犀牛/天启/矿车/光棱坦克**车头朝右**。直接混用会出现两种朝向。
- 包内 `DarkBG` 全部是 906×765 或 908×765 的**整格未裁**图，RGBA 是裁切版；无方向变体。

#### D-3 烘焙阴影与特效 —— **重大**

- Combat 版**把炮口火焰、硝烟、地面阴影全部烘焙进图里**。量化证据（半透明像素占比 / 半透明包围盒超出不透明轮廓的像素）：

| 文件 | 半透明占全图 | 半透明包围盒超出不透明轮廓 | 下部 40% 区域半透明占比 |
| :--- | :---: | :---: | :---: |
| `Units_AAA_Combat_RGBA/Allied_PrismTank.png` | **23.26%** | 1×29 | — |
| `Units_AAA_Combat_RGBA/Soviet_Desolator.png` | **22.48%** | 4×99 | — |
| `Units_AAA_Combat_RGBA/Allied_Tanya.png` | 21.44% | **130×61** | — |
| `Units_AAA_Combat_RGBA/Soviet_ApocalypseTank.png` | 20.80% | 47×73 | **36.7%** |
| `Units_AAA_Combat_RGBA/Soviet_Yuri.png` | 20.61% | **340×69** | — |
| `Units_AAA_Combat_RGBA/China_PLASoldier.png` | 19.29% | **260×58** | — |
| `Units_AAA_Combat_RGBA/Allied_GrizzlyTank.png` | 13.41% | 1×2 | **29.2%** |
| `Units_AAA_Combat_RGBA/Allied_GI.png` | 11.11% | 2×2 | 6.1% |
| 对比：`Units_Idle_RGBA/Allied_AircraftCarrier_Idle.png` | 2.63% | 1×5 | — |
| 对比：`Buildings_RGBA/Common_WarFactory.png` | 1.00% | 1×0 | 1.1% |

- Idle 版**同样烘焙了地面阴影**：`Units_Idle_RGBA/Allied_GrizzlyTank_Idle.png` 半透明包围盒超出不透明轮廓 **88×103 px**（左 88、下 103），即车体下方有一大片软阴影。
- **Idle 与 Combat 不是同一个模型**（无法做状态切换）。目视比对（`idle_rgba.png` vs `combat_rgba.png`）：超时空军团兵 Combat=重装甲外骨骼 / Idle=白色宇航服；IFV Combat=悍马 / Idle=方盒装甲车；基洛夫 Combat=无鲨齿 / Idle=有鲨齿涂装；光棱坦克两版炮塔结构不同。**这两套是独立生成的，不能当作同一单位的两个状态。**

#### D-4 抠图系统性损坏 —— **最高技术风险**

品红底检查（`Reports/scratch/audit/magenta_check.png`、`gi_check.png`）证实：**RGBA 版的抠图把主体的大面积深色区域误判为背景并删除**。

| 文件 | 下部 40% 区域：不透明 / 半透明 / 全透明 | 目视 |
| :--- | :---: | :--- |
| `Units_Idle_RGBA/Allied_GI_Idle.png` | **12.0% / 9.0% / 79.0%** | 裤腿、膝盖、靴子大面积镂空，**人形断成几截** |
| `Units_AAA_Combat_RGBA/Allied_GI.png` | **10.0% / 6.1% / 83.9%** | 腰带以下几乎全空，左靴基本消失 |
| `Units_Idle_RGBA/Soviet_Conscript_Idle.png` | 27.3% / 9.1% / 63.6% | 大衣下摆以下腿部全空，**只剩两只悬浮的靴子** |
| `Units_AAA_Combat_RGBA/Allied_GrizzlyTank.png` | 27.6% / **29.2%** / 43.2% | 整条履带总成半透明 |
| `Units_AAA_Combat_RGBA/Soviet_ApocalypseTank.png` | 18.0% / **36.7%** / 45.3% | 履带与下车体布满破洞 |
| `Units_Support_RGBA/Soviet_WarMiner.png` | 38.1% / 9.3% / 52.6% | 履带、下车体、钻头基座碎裂 |
| `Buildings_RGBA/Common_WarFactory.png` | 62.7% / 1.1% / 36.2% | 主体完好，仅底座边缘与天线有破洞 |

- `Sprites/` 共 102 张：其中 **36 张是 DarkBG（无 alpha 通道，主体完好）**，**66 张是 RGBA（带 alpha）**。
- **66 张带 alpha 的精灵中，0 张零内部破洞**（4-连通泛洪，与图像边界不连通的透明区域；破洞像素总计 702,996，**中位数 10,080px**）。破洞最多的：`China_PLASoldier.png` 48,296px、`Soviet_Desolator.png` 25,496px、`Soviet_V3RocketLauncher.png` 23,676px、`Soviet_TerrorDrone.png` 21,328px。
- **根因推断（未验证）**：RGBA 是从 DarkBG（深底）自动抠出来的，深色履带/轮胎/深色裤装被分类为背景。
- **重要反证**：**DarkBG 版与 `Raw_Sheets_2K/` 原始合集主体完好**（`Units_AAA_Combat_DarkBG/Allied_GrizzlyTank.png` 履带完整、渲染质量明显高于 RGBA 版；`Raw_Combat_Core.jpg` 六个主体全部完整，底色为深海军蓝而非纯黑）。→ **必须从 DarkBG / Raw_Sheets 重抠，包内 RGBA 一律不用。**
- **另需注意**：lead 描述的「GI_Idle 腿部白色残留」经实测**不是白边**——`Allied_GI_Idle.png` 不透明近白像素仅占 0.20%（阈值 235），实际是**透明破洞**在白底预览里显成白色。问题比「毛边」严重一个量级。

#### D-5 贴边裁切 —— **中**

共 **15 张**（Combat RGBA 11 张 + Idle RGBA 1 张 + Buildings RGBA 3 张）的**不透明像素触到图像边缘**（无抗锯齿、主体被裁断）：

- `Units_AAA_Combat_RGBA/Soviet_V3RocketLauncher.png` 右缘 **405px** 不透明
- `Units_AAA_Combat_RGBA/Soviet_FlakTrack.png` 左缘 **398px** 不透明
- `Units_AAA_Combat_RGBA/Allied_ChronoLegionnaire.png` 左缘 127px
- `Units_AAA_Combat_RGBA/Allied_MirageTank.png` 左缘 122px
- `Units_AAA_Combat_RGBA/Soviet_TerrorDrone.png` 左缘 73px + 下缘 1px
- `Buildings_RGBA/Allied_GrandCannon.png` 右缘 77px、`Common_OreRefinery.png` 左缘 76px、`Soviet_NuclearReactor.png` 上缘 168px
- `Units_Idle_RGBA/Soviet_KirovAirship_Idle.png` 下缘 47px
- 另有 `Buildings_RGBA/Common_ConstructionYard.png` 目视在右缘有一块**橙黑色异物碎片**（相邻格子残留）。

#### D-6 地砖不平铺 —— **重大**

| 文件 | 尺寸 | 左右接缝差 / 图内相邻列差 | 上下接缝差 / 图内相邻行差 | 判定 |
| :--- | :---: | :---: | :---: | :---: |
| `Terrain_MudGrass_Tile.png` | 425×629 | 21.19 / 11.50 = **1.84** | 20.67 / 12.33 = **1.68** | 不无缝 |
| `Terrain_OreGems_Tile.png` | 425×629 | 20.46 / 10.30 = **1.99** | 22.70 / 10.69 = **2.12** | 不无缝 |
| `Terrain_StormyOcean_Tile.png` | 424×629 | 13.39 / 6.23 = **2.15** | 31.40 / 8.40 = **3.74** | 不无缝 |
| `Terrain_UrbanRoad_Tile.png` | 424×629 | 16.09 / 10.21 = **1.58** | 15.42 / 10.65 = **1.45** | 不无缝 |

- 判定标准：比值 ≈1 才算无缝；实测 1.45–3.74。目视 2×2 平铺 **4 张全部有可见接缝**（`Reports/scratch/audit/seams.png`）。
- README 声称「无黑边无缝地砖 / 已自动配置 Repeat 平铺」——**未经验证且实测为假**。
- 尺寸 425×629 / 424×629：**非正方形、非 2 的幂**。
- **烘焙了不可重复的特征**：泥地有履带压痕 + 水洼；柏油路有**白色标线与路缘石**；海面有白沫浪花；矿地有**巨型金矿块与蓝水晶**。即使修好接缝，重复平铺也会像「壁纸」（4 次重复即明显，`Reports/scratch/audit/tile_MudGrass.png`）。

#### D-7 UI 与契约冲突 —— **重大**

| 文件 | 尺寸 | 与契约 `uiContract` 的冲突 |
| :--- | :---: | :--- |
| `UI/Panels_RGBA/UI_Sidebar_Allied.png` | 437×964 | 科幻全息风（圆形雷达环 + 2×4 槽位），非契约要求的「拉丝银灰钢甲 + 深海蓝电光细边 + 方形战术雷达 + 竖向电力条 + 4 蓝光页签 + 2 列建造格」 |
| `UI/Panels_RGBA/UI_Sidebar_Soviet.png` | 438×967 | 同上 |
| `UI/Panels_RGBA/UI_Sidebar_China_RepublicOfGlory.png` | 437×966 | **黑金红**，契约明令「禁止暗黑猩红或科幻魔改」 |
| `UI/Panels_RGBA/UI_TopResourceBar.png` | 890×370 | 仅为视觉参考 |
| `UI/Panels_RGBA/UI_DialogPopupFrame.png` | 677×431 | 全息弹窗框；现有 HUD 无弹窗系统 |
| `UI/Buttons_RGBA/UI_Btn_*.png` ×4 | 207–209 × 205–208 | 六边形金属徽章，非 RA2 方形 cameo |

- **分辨率不足**：437×964 铺满 720p 高度需 2.24× 放大 → 模糊；1080p 需 3.36×。
- **现有实现已满足契约**：`HudRenderer.cs`（952 行）是纯 IMGUI 代码绘制，实拍 `harness/visual-golden/stage/base-1280x720-style3-cinematic.png` 已具备顶部资金条、方形雷达、快捷按钮、竖向电力条、4 蓝光页签、2 列建造格。**无需替换。**

#### D-8 特效：干净但无序列帧 —— **中**

- 黑底干净，可直接加色叠加：

| 文件 | 四角均值 | 边框最大亮度 | 非黑占比(>8) |
| :--- | :---: | :---: | :---: |
| `VFX_ExplosionFireball_Additive.png` | 1.2 | 4 | 66.0% |
| `VFX_MuzzleFlash_Additive.png` | 0.8 | 5 | 46.0% |
| `VFX_PrismLaserBeam_Additive.png` | 1.2 | 6 | 53.4% |
| `VFX_PsychicShockwave_Additive.png` | 2.3 | 8 | 54.0% |
| `VFX_RadiationBlast_Additive.png` | 0.8 | 5 | 66.3% |
| `VFX_TeslaLightningArc_Additive.png` | 0.8 | 5 | 66.0% |

- **全部是单帧静帧**；`Raw_VFX_Additive_Atlas.jpg` 也是同样 6 张，**包内没有任何序列帧**。
- 缺失特效：硝烟、碎片、曳光弹、弹壳、水花、命中火花、导弹尾迹。

#### D-9 与契约锚点的轮廓一致性（A02 并排对照）

以 `harness/visual-anchors/ra2_originals/*.png` 10 张原版为基准，逐个与包内对应资产并排（证据：`Reports/scratch/audit/a02_board.png`）：

| 契约锚点 | 包内文件 | 轮廓判定 | 具体差异 |
| :--- | :--- | :---: | :--- |
| `apocalypse_tank.png` | `Soviet_ApocalypseTank.png` | **概念相符、比例漂移** | 双管 + 导弹荚舱 + 红星都在；但包内车体更方更矮胖，原版更修长 |
| `rhino_tank.png` | `Soviet_RhinoTank.png` | **概念相符、比例漂移** | 单管 + 红星；但炮塔与车体比例与原版不同 |
| `grizzly_tank.png` | `Allied_GrizzlyTank.png` | **概念相符、比例漂移** | 原版炮塔扁平圆润，包内炮塔更高更方；包内多了蓝色发光灯与星徽 |
| `prism_tank.png` | `Allied_PrismTank.png` | **概念相符** | 碟形发射器在；但包内碟更大、蓝光更强 |
| `ifv.png` | `Allied_IFV.png` | **✗ 违规** | 原版是 6 轮 APC + 导弹发射塔；包内是**四轮现代悍马**。命中 `forbiddenDriftPatterns`「replacing classic RA2 tanks or buildings with generic sci-fi/modern vehicles」 |
| `chrono_legionnaire.png` | `Allied_ChronoLegionnaire.png` | **✗ 违规** | 包内是**全覆式外骨骼机甲**。契约 `rifle` 条目明令「禁止改成全覆式外骨骼科幻机甲或光剑战士」 |
| `war_miner.png` | `Soviet_WarMiner.png` | **✗ 违规** | 原版核心特征是「前端宽大采矿铲斗 + 中后部矿斗车厢（可见金矿石）」；包内是**钻头坦克，无矿斗**。契约 `miner` 明令「禁止去掉前置铲矿口或改成普通卡车/无人机」 |
| `chrono_miner.png` | `Allied_ChronoMiner.png` | **✗ 违规** | 原版是**六轮**矿车 + 黄色矿斗；包内是**履带**车 + 蓝色发光罐，无矿斗 |
| `prism_tower.png` | `Allied_PrismTower.png` | **✗ 违规** | 原版是**细长**塔身 + 顶部水晶；包内是**矮胖六角基座 + 大水晶**。命中 `forbiddenDriftPatterns`「replacing classic slender crystal-ring Prism Tower with generic fantasy/sci-fi monoliths」。（D6 未定，样板间不依赖） |
| `tesla_coil_ingame.png` | `Soviet_TeslaCoil.png` | **基本相符** | 契约要求「重钢底座 + 层叠环形铜钢电极线圈 + 顶部银色放电球」，包内三者都有；仅整体更臃肿 |

**A02 小结：10 个锚点里 0 个达到「100% 锁定原版轮廓」；4 个概念相符但比例漂移；5 个直接违规；1 个基本相符。**

#### D-10 与 CEO 已签收 A02 板的美术方向冲突 —— **决定性**

`harness/visual-anchors/approved_slices/a02_golden_slice_side_by_side_board.jpg`（CEO 2026-12-19 签收）右侧是**照片级写实 PBR 渲染**（橄榄绿/灰蓝军绿涂装、湿润地面、真实金属质感）。包内单位是**风格化游戏原画**（银蓝配色、发光灯、星徽、卡通化高光）。

- 涂装体系完全不同（A02：橄榄绿 + 红色阵营带；包内：银灰 + 蓝/红星徽）。
- 质感档位不同（A02 接近照片；包内接近手游立绘）。契约 `forbiddenDriftPatterns` 明确禁止「glossy plastic mobile-game shading or neon cyberpunk over-styling」。
- **朝向相反**（A02 朝右，包内朝左下）。
- **结论：包内单位不能替代 A02 已签收资产；用它做样板间等于把 CEO 已拍板的美术方向作废。**

### 1.4 与原契约的变更对照（已按 CEO 2026-12-20 拍板升级至 `v3.0-commercial-hd2d`）

| # | 原 v2.0 铁律条款 | 冲突事实 | **2026-12-20 拍板处置（已落地）** |
| :--- | :--- | :--- | :--- |
| C-1 | `unitsImmutable: true` / 禁现代科幻重构 | 包内 IFV/军团兵/矿车/光棱塔等与老红警造型不同 | **已解绑**：CEO 拍板「全面商用焕新」，契约升级 `v3.0-commercial-hd2d` 允许现代/科幻化重构；但素材包仍**仅作样板间内部占位** |
| C-2 | 原 `forbiddenDriftPatterns` 禁高饱和高亮重涂 | 包内单位为炫酷发光重涂风格 | **已放开**：CEO 明确选择「炫酷发光重涂风」，高亮金属与战车发光灯带转为正向设计语言 |
| C-3 | `approvalGateRule`（必须 1:1 原版对照） | 样板间阶段需先快速验手感 | **分阶段管控**：样板间允许 DarkBG 重抠占位；阶段 2 正式量产仍须过合规原创 8 方向/序列帧对照板与 CEO 验收 |
| C-4 | `uiContract`（经典 RA2 HD 银灰钢甲×深海蓝） | 包内三套侧边栏均为科幻全息风，黑金红冲突 | **继续锁定不变**：保持 `HudRenderer.cs` 代码渲染，不替换 UI |
| C-5 | 方案 A 明快日光为主基准 | 包内 7 张 KV 中 6 张为阴雨/雷暴 | **主基准不变 + 一键切暴雨**：平时以 `sunny_coast` 为主，样板间内置 `storm_thunder` 一键切换对比 |

### 1.5 Editor 脚本安全与质量审查

**审查对象**：`Assets/RA2_AssetPack/Editor/RA2AutoImporter.cs`

| 项 | 实测结果 |
| :--- | :--- |
| 实际行数 | **37 行**（README 与任务描述称 1257 行，**与事实不符**） |
| 类结构 | `public class RA2AutoImporter : AssetPostprocessor`，仅一个 `void OnPreprocessTexture()` |
| 网络访问 | **无**（无 `System.Net` / `HttpClient` / `WebRequest` / `UnityWebRequest`） |
| 文件读写 | **无**（无 `System.IO` / `File.*` / `Directory.*`） |
| 反射 / 动态执行 | **无**（无 `System.Reflection` / `Assembly` / `Activator` / `Type.GetType` / `Invoke`） |
| 进程 / 环境 | **无**（无 `Process` / `Environment` / `AppDomain` / `System.Diagnostics`） |
| 工程设置篡改 | **无**（无 `EditorPrefs` / `PlayerSettings` / `EditorApplication.OpenProject/Exit`） |
| 资产库写操作 | **无**（无 `AssetDatabase.CreateAsset/Move/Copy/Delete/ImportAsset`） |
| 菜单 / 自动启动 | **无**（无 `[MenuItem]` / `[InitializeOnLoad]`） |
| 作用域 | 第一行 `if (!assetPath.Contains("RA2_AssetPack")) return;` 限定只影响本包贴图 |
| **安全判定** | **通过（低风险）**。无网络、无文件写入、无反射、无工程设置改动，仅修改 `TextureImporter` 导入参数 |

**但质量不合格，建议不入库**，理由：

1. `importer.spritePixelsPerUnit = 100f` 全局统一 —— 包内各精灵世界尺寸完全不一致（一个 GI 与一艘航母同像素尺寸），必须**逐资产设定世界尺寸**。
2. `importer.mipmapEnabled = false` 用于精灵 —— 实机中精灵被缩小约 **9.5×**（860px 源 → 1280×720 下约 90px），**无 mipmap 会严重闪烁/摩尔纹**。
3. `spriteImportMode = Single` 且未设 `spriteBorder` —— UI 面板无法九宫格。
4. `TextureImporterCompression.CompressedHQ` 用于加色特效贴图 —— 黑边压缩伪影。
5. 未设 `filterMode` / `anisoLevel` / `alphaSource`；地形分支只设 `Repeat` + mipmap，未处理 425×629 的 NPOT。
6. `OnPreprocessTexture` 会对**本工程所有贴图**执行一次（虽 early-return），属无谓编辑器开销。

**处置建议**：**不把 `Editor/RA2AutoImporter.cs` 放进 `Assets/`**；在 `Assets/Editor/` 下自写受控导入脚本，参数由我们的资产清单（每资产 PPU / 世界尺寸 / mipmap / 压缩 / border）驱动，并纳入 code review。

### 1.6 与既有 tech-evaluation 的结论对比（路线是否改变）

| 既有评估结论 | 是否仍成立 | 本次新证据 |
| :--- | :---: | :--- |
| 工程自有美术资产为 0（`Assets/Art/{Units,Terrain,Feedback}` 只有 `README.txt`） | ✅ 仍成立 | 本次复核 `Assets/Art/` 仍只有 3 个 `README.txt` |
| 单位不能只换贴图（UV 硬编码到色板、零骨骼零动画） | ✅ 仍成立 | `TokenMesh.cs:324-343` / `UnitPool.cs:24-28` 未变 |
| A02 是 AI 生成的 2D 写实渲染图，不是可进引擎的 3D 资产 | ✅ 仍成立 | `a02_golden_slice_side_by_side_board.jpg` 未变 |
| 推荐「单位外包 3D + 环境采购现成包」 | ❌ **已废除** | CEO 2026-12-20 明确终局不做 3D 游戏，锁定为 **HD-2D（等距 2D 精灵 + 3D URP 舞台光影）**，阶段 2 为合规原创 8 方向/序列帧 2D 产线 |
| R5「不存在 golden 图像差异门禁」 | ❌ **已过期** | `tools/harness/golden.py` + `harness/visual-golden/golden.json` 已落地，2026-12-20 全量 CI PASS |
| R7「无任何性能实测证据」 | ⚠️ **部分过期** | 已有 llvmpipe 基线：`fps=54.32 p50=18.06ms p95=20.96ms p99=22.92ms gc0=13 materials=47 poolPeak=62`（1280×720，40 单位可见）。**仍无 GPU 实测** |
| D7「是否新建 golden 门禁」 | ✅ 已拍板 | 已建成 |

---

## 2. 核心技术路线决策（已按 CEO 2026-12-20 终局定位重编）

### 2.1 终局锁定路线：**HD-2D（等距 2D 精灵主角 + 3D URP 舞台光影/水体/特效）**

> **重大路线修正**：CEO 明确终局产品定位为 **「2D 游戏，但具备类 3D 真实、震撼、炫酷、燃的体验」**，不转为全 3D 模型游戏。因此废除原草稿「阶段 2 转成 3D 模型游戏」的方案，阶段 2 改为攻关 **「合规原创 8 方向 + 完整序列帧 + 同视角等距步兵」** 的终局 2D 精灵产线（后台制作管线是否借助 3D 渲染出 2D 序列帧由美术产线自行选择，进游戏运行态一律是高清 2D 精灵）。

| 维度 | 样板间阶段（v1 验证） | 终局阶段 2（量产形态） | 为什么能做到「类 3D 真实震撼」 |
| :--- | :--- | :--- | :--- |
| **舞台底座** | 3D URP 透视（38°/FOV30）、PBR 地表、海岸水面、雨丝与积水反射 | 同架构扩展至全地图与四套天气 | 3D 透视视差 + 真实高光/湿地反射，天生有三维纵深 |
| **单位主体** | Pack DarkBG 重抠 **单朝向占位 + 水平镜像** | **合规原创 8 方向（或底盘/炮塔分离）+ 开火/受击/死亡序列帧** | 炫酷发光重涂风 + 统一 33–38° 等距视角 |
| **投影与受光** | `SpriteLit`（世界法线朝上）+ 贴地影子 quad + **开火/爆炸实时点光源照亮湿地与装甲** | 同套实时光影管线（可选单车验证法线增强） | 去掉死黑底影子，火光照亮积水与邻车，消除贴纸感 |
| **打击燃感** | **核心高燃三件套**：火光照明 + 后坐力轻震屏 + 金色冲击波环/光棱/导弹浓烟 | 补充序列帧爆炸/碎片/弹坑 + 50%/25% 战损 | 拳拳到肉的物理反馈与大场面视听冲击 |
| **步兵视角** | 暂不放包内正面立绘（保留程序化占位） | **等距俯视 8 方向步兵序列帧**（统一 35–38°） | 彻底消除正面立绘与等距载具穿帮 |

**核心架构优势**：
- 卡片与未来多朝向序列帧共用 `UnitPool.Rent(id, defId, ownerId) → Transform` 接口（`UnitPool.cs:22`），阶段 2 替换只换 `SpriteUnit` 贴图与帧驱动，零架构返工。
- 2D 精灵每单位仅一个 quad，在集显与低端机下拥有远超复杂 3D 模型的同屏百单位性能冗余，把 GPU 预算留给**动态光影、水洼反射与高张力特效**。

### 2.2 硬问题逐条回答

#### Q1：45° 等距精灵如何与透视相机（35–40°）匹配？相机 yaw 固定 0° 是否够用？

**实测前提**：

- 精灵侧：建筑底座反推 **俯角 ≈33–35°、方位 ≈48°**（§1.3 D-1；估算值，需进引擎标定）。
- 相机侧（`Assets/Scripts/UI/RtsCamera.cs`）：style0/1 正交俯角 **56°**（`:13` `const float Pitch = 56f`）；style2 透视 **52°** / FOV 34（`:143`）；style3 透视 **42°** / FOV 30（`:143`）。
- master 锚点：约 **35–40° 透视**。
- **结论：现有 4 个 style 没有一个匹配 master。** 最接近的 style3（42°）仍偏高 2–7°。

**方案**：

1. **新增 `GFSTYLE=4`：透视、俯角 38°、FOV 30**（D5 待 CEO 确认；本文按 master 的 35–40° 取中值 38°）。
2. **卡片用「竖直 billboard + 底部锚点贴地」**（第一版，最省）。俯角差 3–5° 导致的接地误差 ≈ 精灵屏幕高度 × sin(5°) ≈ 40px × 0.087 ≈ **3.5px**，在 80px 尺寸下不可见。
3. 若后续要更精确，升级为**「贴地斜面卡片」**（卡片绕相机右轴后仰，使卡片平面与精灵成像平面重合），列为优化项，不进切片 v1。
4. **相机 yaw 固定 0° 够用**：master 本身就是固定 yaw 的单视角画面；RA2 的 RTS 相机本来就不旋转。`RtsCamera.cs:15` `Rotation = Quaternion.Euler(Pitch, 0, 0)` 已是固定 yaw。
   - **但代价是**：固定 yaw 下，精灵的 48° 方位角**永远只能表达「朝左下」这一个朝向**（见 Q2）。
5. **必须一并修的相机缺陷**：透视模式下 `RtsCamera.Apply()`（`:139-149`）用固定 `halfView`（style2=104 / style3=78），而 `Update()` 的滚轮缩放只改 `Cam.orthographicSize`（`:123`）——**透视模式当前无法缩放**；`HudLift`（`:53`）在透视下也用了失效的 `orthographicSize`。做 GFSTYLE=4 时必须一并修。

#### Q2：单朝向精灵如何处理单位转向？

**事实**：包内 24+24+6 张全部单朝向（车头朝左下）；A02 已签收资产单朝向（车头朝右）；`PresentationFrame.UnitView`（`Contracts/PresentationFrame.cs:9-17`）只有 `Position` / `Velocity`，**没有朝向字段**。

| 方案 | 代价 | 效果 | 判定 |
| :--- | :--- | :--- | :---: |
| A. 不处理（永远朝左下） | 0 | 部队向右/向上移动时朝向明显错误 | ❌ 切片都不用 |
| B. **水平镜像（2 朝向：左下 / 右下）** | 极低（翻转 UV 的 u） | 左右移动正确；上下移动仍错。镜像会翻转高光方向与不对称涂装（星徽对称、旗帜/文字不对称） | ✅ **切片默认** |
| C. B + 上下移动时加轻微绕 Y 轴伪旋转（±20°） | 低 | 上下移动时车体看似略微转向 | ✅ 切片可选增强 |
| D. 8 方向精灵（AI 重新生成或 3D 渲染） | 高；AI 生成 8 方向一致性差（包内 idle/combat 已证明同单位两次生成都不一致） | 正确 | 阶段 2 |
| E. 3D 模型 + 实时渲染 | 最高 | 完全正确 | 阶段 2 |

**推荐**：切片用 **B（镜像）+ 朝向滞回**。

- 朝向来源：在表现层用 `UnitView.Velocity` 推（取最近一次非零速度的 x 分量符号），并做 **0.15–0.25s 滞回**，避免抖动。**不要改 `PresentationFrame`**（表现层只读契约）。
- 阵营 2（`ownerId==1`）当前在 `UnitPool.cs:51` 用 `Quaternion.Euler(0,180,0)` 翻面，卡片方案下改为 UV 镜像。
- **8 方向列入阶段 2 采购缺口**（§7），并作为 §8 决策点。

#### Q3：精灵如何参与光照与阴影？用什么材质？

**问题**：Combat 版烘焙了炮口火焰/硝烟/地面阴影（半透明占 10–23%）；Idle 版烘焙了地面阴影（`Allied_GrizzlyTank_Idle.png` 半透明包围盒超出不透明轮廓 88×103px）。直接用会与实时特效/阴影**双份叠加**。

**方案**：

1. **本体用 Idle 源（或重抠后的干净版本），不用 Combat 源。** 炮口火焰/爆炸由 `BattleFeedback` 实时叠加（用包内 6 张加色贴图），避免「精灵自带火焰 + 实时火焰」双份。
   - **注意**：包内 Idle 与 Combat 是两套独立模型（§1.3 D-3），**不能做 idle↔combat 状态切换**。切片不做状态切换。
2. **地面阴影：彻底去掉烘焙阴影，改用实时投影贴片。**
   - 做法：从精灵 alpha 生成剪影贴图 → 渲染成一张**贴地的「影子 quad」**，随太阳方向偏移、按相机俯角压扁、边缘高斯模糊。master 的阴影是柔和方向阴影（太阳在右上、影子落左下）。
   - **不让竖直卡片参与 ShadowMap**：38° 俯角下竖直卡片的投影会变成一条细长条，形状错误。
   - 卡片本体 `shadowCastingMode = Off`、`receiveShadows = On`（让建筑/云影能压暗单位）。
3. **材质与高燃实时光源：自写 `SpriteLit` shader + 实时点光源火光交互**，理由：

| 选项 | 判定 | 理由 |
| :--- | :---: | :--- |
| Unlit | ❌ | 颜色恒定，无法响应天气（暴雨/黄昏）、阴影与炮火点光源；没有 3D 空间融入感 |
| 通用 Laigter 法线 + URP Lit | ⚠️ 不作为默认 | 预渲染 2D 图已自带明暗高光，通用算法反推法线在侧光与点光源下易出现假高光或打架 |
| **自写 `SpriteLit` + 实时点光源** | ✅ **CEO 拍板锁定** | **世界空间法线固定朝上 `float3(0,1,0)`**，让精灵与地面统一接受太阳主光、建筑阴影、雨夜闪电与**开火/爆炸实时橙蓝 Point Light** 照亮；同时**保留贴图自身高饱和炫酷明暗与发光灯带（`_Emission`）** |

   - `SpriteLit` 关键点：`_BaseMap` = 精灵；`_BaseColor` = 阵营染色 × 环境 tint；法线 = `float3(0,1,0)`（世界空间，确保能被 URP 附加 Point Light 照亮）；`AlphaTest` 阈值 0.5；`_Emission` 通道驱动战车发光灯带配合全局 Bloom。
   - **高燃三件套联动**：`GlobalFireURP.asset` 已启用附加光（`m_AdditionalLightsRenderingMode: 1`，每物体上限 4 盏）。`BattleFeedback` 对象池扩展轻量化 `PointLight` 池（上限 4–8 盏，寿命 0.08–0.15s），坦克开火、炮弹命中或电弧释放时瞬间点亮湿润地表水洼与周围单位；同步触发 **0.08s 表现层开火后坐力位移** 与 **RtsCamera 轻度震屏**（严格限制在表现层，绝不改 `PresentationFrame` 或触发模拟 RNG）。
4. **排序 / 穿插**：
   - 卡片走**不透明队列 + AlphaTest（0.5）+ `ZWrite On`** → 深度正确、**无透明排序问题**。边缘锯齿用 **alpha-to-coverage**（MSAA 开启时）缓解。
   - **不要用半透明混合**做本体（会引出排序 bug 与穿插）。
   - 精灵自带的半透明烟/火**单独拆成「特效卡片」走透明队列**，与本体分开。

#### Q4：步兵立绘视角与等距单位不一致怎么解决？

**事实**：包内全部 10 个步兵在 Combat 与 Idle 两套里**都是正面全身立绘**（§1.3 D-1），与车辆/建筑的 33–35° 3/4 俯视完全不匹配。

**方案**：

- **切片不解决。** 切片场景**只放车辆与建筑**（pack 车辆/建筑视角一致），步兵沿用现有 `TokenMesh` 程序化方块占位（`UnitPool.cs:24-28` 的 `_ => "rifle"` 兜底），并在验收报告里**明确标注「步兵视角问题未验证」**。
- 阶段 2 解法（**已按 CEO 终局 2D 方向拍板**）：

| 方案 | 成本 | 一致性 | IP 风险 |
| :--- | :--- | :--- | :--- |
| ① AI 图生图直接抽卡生成 8 方向等距步兵 | 低 | 差（包内 idle/combat 已证明同单位两次生成都不一致） | 中 |
| ② **后台高精度等距渲染导出 8 方向 2D 序列帧** | 中高 | 极佳（全身比例、动作、38° 俯角完全锁死统一） | **极低（合规原创设计）** |
| ③ 原版 RA2 精灵放大 + AI 超分 | 低 | 好 | **最高** |

**锁定方向 ②**：步兵与全部单位在阶段 2 统一走「**合规原创商用焕新设计 → 固定 35–38° 俯角批量渲染导出 8 方向与开火/行进/阵亡 2D 序列帧**」产线（运行态仍然是轻量化 HD-2D 精灵，而非玩家视角的 3D 模型）。

#### Q5：地表贴图如何平铺、如何避免接缝、是否需要自研混合 shader？

**事实**：包内 4 张地砖**全部不平铺**（比值 1.45–3.74；目视 2×2 全部有接缝），且烘焙了不可重复特征，尺寸 425×629 非正方形非 2 的幂（§1.3 D-6）。→ **不能作为可平铺地表材质**，只能当单块地皮贴花或参考图。

**方案**：

1. **切片地表来源**：采购 1 套**真正可平铺**的 PBR 地表套件（沙地 / 草地 / 混凝土 / 沥青，1024² 或 2048²，含 BaseColor + Normal + ARM + Height），或先用现有 `TerrainTextures.cs`（256² 程序化）顶。
2. **是否自研混合 shader**：
   - master 的地表是「混凝土场坪 / 沙地 / 草地」**硬边过渡**（无软混合）→ **切片 v1 只做硬边**（按多边形切换材质），**不需要高度混合**。
   - 边缘用**噪声扰动的 alpha 贴花**做过渡（不需要 Height 图）。
   - 若阶段 2 要做沙→草软过渡，需**高度混合（height-based blend）**，前提是有 Height 图 —— 现有 `TerrainTextures.cs` **只有 BaseColor + Normal，缺 ARM 与 Height**（tech-evaluation §1.3 已记录）。
3. **避免接缝与重复感**：
   - 只用真正可平铺的贴图（接缝比值 ≈1）。
   - 一个地表材质一个 tiling 比例。
   - **38° 透视下 tiling 重复感比接缝更致命**：用**两级 tiling（近景细 + 远景粗）+ 宏观颜色噪声**打散重复。包内泥地贴图重复 4 次就已经像「壁纸」（`Reports/scratch/audit/tile_MudGrass.png`）。
   - 包内 4 张地砖若要救：需做 **边缘镜像混合（offset + cross-fade）** 修接缝，再**抹掉烘焙特征**（路标线、浪花、宝石）——成本高于重新采购，**不推荐**。

#### Q6：UI 侧边栏如何替换？

**结论：不替换，保持现有 `HudRenderer.cs` 代码渲染 HUD。**

理由（§1.3 D-7）：

1. 契约 `uiContract` 锁定「老红警 2 原版右侧银灰钢甲×深海蓝」，参考锚点 `classic_ra2_hd_sidebar_reference.jpg`（221×720）。
2. 现有实现**已经逐条对上契约**：`HudRenderer.cs`（952 行）纯 IMGUI 代码绘制；实拍 `harness/visual-golden/stage/base-1280x720-style3-cinematic.png` 可见顶部资金条、方形战术雷达、快捷按钮、竖向电力条、4 蓝光页签、2 列建造格、战术卡牌区。
3. 包内三套侧边栏是**科幻全息风**，黑金红那套**直接违反**契约「禁止暗黑猩红或科幻魔改」。
4. **分辨率不足**：437×964 铺满 720p 需 2.24×、1080p 需 3.36× 放大 → 模糊。
5. 包内 4 枚按钮是六边形金属徽章，不是 RA2 方形 cameo。

**唯一可用**：`UI_TopResourceBar.png`（890×370）作视觉参考（不直接用）；`UI_DialogPopupFrame.png` 作弹窗参考，但现有 HUD 无弹窗系统 → 切片不做。

**切片 UI 工作量 = 0。**

#### Q7：特效贴图如何接入现有反馈系统（`BattleFeedback.cs`）？

**现有能力**（`Assets/Scripts/Presentation/Feedback/BattleFeedback.cs`，1448 行）：`_quadMesh` / `_ringMesh` / `_sphereMesh`、`_matAdditive` / `_matAlpha` / `_matBeamAdditive`、`MaterialPropertyBlock`（`_mpb`）、HDR 颜色常量（`PrismOuterHdr` / `CannonFlashHdr` / `FireballHotHdr` 等）、对象池、`CreateFxMaterial(name, additive, queueOffset)`、`ResolveShader()`（URP/Unlit 优先）。

**接入方案（改动很小）**：

1. 6 张贴图黑底干净（边框最大亮度 4–8，四角均值 0.8–2.3）→ **直接用 Additive**。
2. 新增 `CreateFxMaterial` 的贴图变体：`_BaseMap` = 贴图、`_BaseColor` = 现有 HDR 颜色常量、`Blend = Additive`、`wrapMode = Clamp`。每张贴图一个 `Material`（6 个），或打成 atlas + UV 偏移（省材质，代价是 UV 计算）。
3. 复用现有 `_quadMesh` + 池化 renderer + `MaterialPropertyBlock` 设置每实例颜色/透明度。
4. **贴图导入参数（自写导入脚本，不用包内 `RA2AutoImporter.cs`）**：`sRGBTexture=true`、`mipmapEnabled=false`（加色贴图黑边渗色）、`Compression=Uncompressed` 或 BC7、`alphaSource=None`、`wrapMode=Clamp`、`filterMode=Bilinear`、`npotScale=None`。

**关键缺口与应对**：

- **6 张全是单帧静帧，包内无任何序列帧**（`Raw_VFX_Additive_Atlas.jpg` 也是同样 6 张）。所以只能做「单帧 + 补间」：

| 特效 | 可行做法 | 效果 |
| :--- | :--- | :--- |
| 爆炸火球 | 单帧 + 缩放 0.6→1.4 + 淡出 + 随机旋转 | 可用，不如 flipbook 有力 |
| 炮口火焰 | 单帧 + 0.08s 闪烁 | 可用 |
| 光棱束 | 单帧 + UV 滚动 / 抖动 | 可用（束状贴图适合滚动） |
| 磁暴闪电链 | 单帧 + UV 抖动 + 随机翻转 | 可用 |
| 辐射冲击 / 心灵控制波 | 单帧 + 扩散缩放 + 淡出 | 可用 |

- **缺失特效**：硝烟、碎片、曳光弹、弹壳、水花、命中火花、导弹尾迹。切片用现有程序化特效顶（`_ringMesh` 可做冲击波环、`_sphereMesh` 可做火球），**阶段 2 采购 flipbook 包**。

---

## 3. 样板间范围

### 3.1 核心设计决策：做「master 复刻切片」

**问题**：golden 门禁里的「与终极目标锚点的距离」当前读数 SSIM **0.159–0.171** / RMSE 0.267–0.290 / PHASH 93–115（`Reports/golden/golden-first-verify/REPORT.md`）。这个数字**目前没有意义**——因为实拍与 master 的**构图完全不同**（实拍是俯视绿色草地 + 方块单位；master 是海岸基地 + 棕榈 + 海浪 + 银灰边栏）。构图不同的两张图，SSIM 必然接近 0，且**无法通过改进画面来收敛**。

**方案**：把样板间做成一个**构图刻意对齐 `style_A_sunlit_battlefield_master.jpg` 的 100m×100m 小场景**，让这个读数变成**可收敛的验收指标**。这是整个计划里性价比最高的一步。

**master 的画面要素**（实测自 `style_A_sunlit_battlefield_master.jpg`，1280×720）：

| 区域 | 内容 |
| :--- | :--- |
| 左上 / 中部 | 混凝土基地场坪（带黄线与围栏）、建造厂、战车工厂、发电厂、矿石精炼厂、爱国者/光棱防御 |
| 右上 | **沙滩 + 碧蓝海面 + 白色浪花带** |
| 全场 | **棕榈树、灌木、乔木、岩石**（植被占比很高） |
| 地面 | 沙地 / 草地 / 混凝土 三态硬边过渡 |
| 单位 | 约 8 个车辆 + 若干步兵，**屏幕上每个约 80px** |
| 光影 | **柔和方向阴影**（太阳在右上，影子落左下） |
| 右侧 | **银灰钢甲 × 深海蓝边栏**（资金条 / 方形雷达 / 快捷按钮 / 电力条 / 4 蓝光页签 / 2 列建造格） |

### 3.2 场景规格

- **尺寸**：**100m×100m**（master 在 1280×720 下可见地面约 90m×60m，100×100 足够填满一帧并留出缩放余量）。
- **相机**：新增 `GFSTYLE=4`（透视、俯角 38°、FOV 30），**D5 待 CEO 确认**。
- **构图**：镜头初始位置刻意对齐 master（基地场坪在左上、海在右上、边栏在右）。

### 3.3 进场资产清单

| 类别 | 资产 | 来源 | 状态 |
| :--- | :--- | :--- | :---: |
| 地表 | 混凝土场坪 | 采购 PBR 套件 / 现有 `TerrainTextures.ConcretePad` | 缺口 |
| 地表 | 沙地 | 采购 PBR 套件 | **缺口** |
| 地表 | 草地 | 采购 PBR 套件 / 现有 `TerrainTextures.GrassDirt` | 缺口 |
| 地表 | 沥青路（带黄线） | 采购 PBR 套件 / 现有 `TerrainTextures.RoadAsphalt` | 缺口 |
| 水面 | 海面（法线滚动 + 浪花带 + 岸线） | 采购 URP 水面 shader 或自写 | **缺口（整类缺失）** |
| 植被 | 棕榈 ×6–10 | 采购植被包 | **缺口（整类缺失）** |
| 植被 | 灌木 / 乔木 ×20–40 | 采购植被包 | **缺口** |
| 建筑 | 建造厂 `Common_ConstructionYard` | pack DarkBG 重抠 | 占位 |
| 建筑 | 战车工厂 `Common_WarFactory` | pack DarkBG 重抠 | 占位 |
| 建筑 | 矿石精炼厂 `Common_OreRefinery` | pack DarkBG 重抠 | 占位 |
| 建筑 | 核电站 `Soviet_NuclearReactor` | pack DarkBG 重抠 | 占位 |
| 建筑 | 防御 ×2–3（**不用光棱塔/碉堡**，D6 未定） | pack DarkBG 重抠（`Allied_PatriotMissile` / `Soviet_TeslaCoil`） | 占位 |
| 单位 | 灰熊 ×2、犀牛 ×2、天启 ×1 | pack DarkBG 重抠 或 新购 A02 级 | 占位 / **缺口** |
| 单位 | 采矿车 ×1 | pack DarkBG 重抠（**造型违规，仅占位**） | 占位 |
| 单位 | 步兵 ×4 | **现有 `TokenMesh` 程序化方块**（视角问题不解决） | 占位 |
| 特效 | 炮口火焰 / 爆炸 / 光棱束 / 闪电链 | pack VFX 6 张 | 可直接用 |
| 特效 | 冲击波环 / 曳光 / 烟 | 现有 `BattleFeedback` 程序化 | 已有 |
| UI | 银灰钢甲边栏 | **现有 `HudRenderer.cs`，不改** | 已有 |
| 天气 | `sunny_coast` 预设 | 现有 `MapWeatherProfile` | 已有 |

### 3.4 占位资产（明确标注「不进量产」）

1. **pack DarkBG 重抠的车辆/建筑** —— 视角一致、画质够用，但**与 A02 已签收方向冲突且 5 项违规**（§1.3 D-9/D-10）。**必须**在 A02 板上标注「占位，非最终美术」。
2. **现有 `TokenMesh` 程序化步兵** —— 保持现状，标注「步兵视角问题未验证」。
3. **现有 `TerrainTextures` 256² 程序化地表** —— 若采购延迟可顶，标注「分辨率不足」。

### 3.5 仍需采购的缺口

| 缺口 | 必要性 | 说明 |
| :--- | :---: | :--- |
| **可平铺 PBR 地表套件**（沙/草/混凝土/沥青，1024²+，含 Height） | **必须** | 包内 4 张地砖不可用；现有 256² 程序化贴图分辨率不足 |
| **植被包**（棕榈/灌木/乔木） | **必须** | master 里植被占比很高；工程**整类缺失**（tech-evaluation §1.4） |
| **水面 shader**（URP 兼容） | **必须** | 工程**整类缺失**（tech-evaluation §1.5）；master 右上角是海 |
| **A02 级单位精灵**（灰熊/犀牛，2–3 个） | 强烈建议 | 用来验证「master 画风可达」；pack 单位与 A02 不同源 |
| 特效 flipbook 包（爆炸/烟/火序列帧） | 建议 | pack 只有 6 张单帧 |
| 8 方向朝向（每单位 8 张） | 阶段 2 | 切片接受镜像 2 朝向 |
| 步兵等距精灵或 3D 模型 | 阶段 2 | 切片不放步兵 |

### 3.6 如何用最少资产最大化验证「能否达到 master 画风」

1. **只验证 master 的 6 个视觉杠杆**（占比从高到低）：① 地表材质与光影；② 植被；③ 水面；④ 建筑与单位的**光影统一**（不是造型）；⑤ 特效；⑥ UI（已有，0 成本）。
2. **不验证**：造型保真（那是 A02 的事）、转向、动画、步兵、天气、海军/空军。
3. **单位只用 2–3 种、总数 ≤10**，建筑只用 4–5 种 —— master 上它们本来就只有 80px。
4. **构图对齐 master** → 让 golden 的「与 master 距离」读数变成真指标（§5）。
5. **所有切片内容挂在一个开关后（`GFSLICE=1` / `GFSTYLE=4`）**，关掉即回到现有画面，**现有 4 张 golden 不受影响**（§4 回退点）。

---

## 4. 实施步骤与工期

> **全部工期 / 人日均为估算**，依据：现有代码结构（`UnitPool` / `TerrainView` / `BattleFeedback` / `HudRenderer` / `RtsCamera`）、tech-evaluation 的阶段划分、以及本次资产审计的工作量判断。**实际排期须在 S0 结束后按实测重估。**

| 步 | 内容 | 交付物 | 估算人日 | 独立验证方式 | 回退点 |
| :--- | :--- | :--- | :---: | :--- | :--- |
| **S0** | 立项与门禁准备：契约升级为 `v3.0-commercial-hd2d`、新增 `GFSTYLE=4`（透视 38°/FOV30）、修复透视缩放与 `HudLift`、新增 `GFSLICE` 与 `-gfvisual slice` 场景、`capture.py` 支持 `slice` | ① `GFSTYLE=4` 可实拍；② `slice` 场景可抓图；③ 现有 4 张 golden 仍 PASS；④ EditMode/PlayMode/visual-check 全绿 | **2** | `python3 -m tools.harness check && ./ci.sh --fast` | 新增内容全在 `GFSTYLE=4` / `GFSLICE` 开关后；关掉 = 现状 |
| **S1** | 精灵管线：重抠工具链（DarkBG/Raw_Sheets → 干净 alpha）、批量处理 ~10 个占位资产、`SpriteUnit` 渲染组件（卡片 + 镜像 + 阵营染色 + 接地锚点） | 10 个占位资产干净 alpha + 卡片能上屏 | **4** | 品红底逐张目视 + 实拍 | 保留 `TokenMesh` 路径，`GFSLICE=0` 即回退 |
| **S2** | 阴影：影子贴片（alpha 剪影 → 地面投影 quad，随太阳偏移 + 俯角压扁 + 模糊） | 阴影方向/软硬与日光/暴雨预设对齐 | **2** | 实拍目视 | 关掉贴片 = 无阴影（现状） |
| **S3** | `SpriteLit` shader + **高燃点光源池**：法线朝上、AlphaTest、`_Emission` 发光灯带、开火/爆炸 0.1s PointLight 池照亮湿地与装甲 | 精灵响应主光/阴影/暴雨闪电/炮火点光源 | **3** | 切换日光与暴雨预设并观察开火地面反照 | 回退到 URP/Unlit |
| **S4** | 地表：硬边多态（混凝土/沙/草/沥青）+ 边缘噪声贴花 + 两级 tiling 打散重复 | 地表与海岸构图一致 | **4** | 实拍 + 接缝比值验证 | 保留 `TerrainTextures` 路径 |
| **S5** | 水面：海面（法线滚动 + 浪花带 + 岸线 + 湿沙反光） | 右上角海面 | **2** | 实拍 | 无水面 = 现状 |
| **S6** | 植被：棕榈/灌木/乔木（billboard 或简单 mesh）+ 实例化 | 植被铺满 | **3** | 实拍 + 性能 | 无植被 = 现状 |
| **S7** | 高燃特效与打击震感接入：6 张加色贴图接 `BattleFeedback` + **0.08s 后坐力位移 + RtsCamera 轻度震屏** | 炮口火焰/冲击波环/光棱束/导弹烟 + 后坐震感上屏 | **3** | 实拍 + 实机录制对比 | 现有程序化特效保留，震屏开关可控 |
| **S8** | 场景搭建、日光/暴雨一键切换与构图对齐 | 100m×100m 海岸样板间，支持一键切 `storm_thunder` | **3** | 双模式实拍验货 | — |
| **S9** | 门禁与验收：锁定 slice golden、产出三联板与性能读数 | 验收报告 | **3** | `golden verify` + `ci.sh` | — |
| **S10** | 文档更新与 CEO 实机验货汇报 | 本文档更新 + 汇报材料 | **2** | — | — |
| | **合计** | | **≈31 人日** | | |

**日历估算**：1 人全职 ≈ **6 周**；2 人并行 ≈ **3–3.5 周**。

**关键前置**：`tools/harness/capture.py` 的 `SCENES` 是固定元组（`capture.py:15`），`golden.lock()` 会 `require(scene in capture.SCENES)`（`golden.py:204`）。新增 `slice` 场景**必须改 `tools/harness/capture.py` 与 `Assets/Scripts/Runtime/VisualRun.cs`**（新增 scene 分支并输出 `VISUAL_READY scene=slice ... hud=1` 与 `VISUAL_INPUT` 坐标）。**本次任务为只读，未做此改动**；属 S0，需 lead 授权后由 Winston 落地。

**全局回退点**：所有切片内容挂 `GFSLICE=1` + `GFSTYLE=4` 双开关；任一步失败只需关开关，**零代码删除**，现有 4 张 golden 与 `./ci.sh` 不受影响。

---

## 5. 验收标准

### 5.1 golden 门禁（必须接）

| 项 | 判据 | 说明 |
| :--- | :--- | :--- |
| 现有 4 张 golden | **必须保持 PASS**（SSIM ≥ 0.99 / RMSE ≤ 0.02） | `base-1280x720-style{0,1,2,3}`。切片不得影响它们 |
| 新增 slice golden | 锁定 `slice-1280x720-style4-master`，回归 **SSIM ≥ 0.99 / RMSE ≤ 0.02** | 用 `python3 -m tools.harness golden lock --id slice-1280x720-style4-master --scene slice --size 1280x720 --style 4 --approve-by ceo --anchor harness/visual-anchors/approved_slices/style_A_sunlit_battlefield_master.jpg` |
| 三联板证据 | `Reports/golden/<run>/slice-1280x720-style4-master/triptych.png` 必须落盘（批准图 \| 实拍 \| 差异） | `golden.py:103-110` 自动产出 |
| 与 master 距离 | **SSIM ≥ 0.35 / RMSE ≤ 0.22**（**估算目标，需在 S8 后按实测校准**） | 当前基线 SSIM 0.159–0.171 / RMSE 0.267–0.290。**不设更高**：2D 精灵与 AI master 的像素级分布不可能一致；构图对齐后 SSIM 0.35 已是显著改善 |
| 静态完整性 | `python3 -m tools.harness golden check` PASS | — |
| 全量 CI | `./ci.sh` PASS（当前基线 10/10） | — |

> **关于「与 master 的距离」的诚实说明**：`golden.py:149-153` 明确写了该读数「仅供收敛参考，不参与判红」。本文把它**升级为切片的核心验收指标**，前提是构图对齐 master（§3.1）。若构图不对齐，该读数无意义，**不应作为验收依据**。

### 5.2 A02 并排对照（必须）

| 项 | 判据 |
| :--- | :--- |
| 覆盖面 | 切片**实际进场**的每个单位与建筑，都要有【原版 vs 切片用图】并排板 |
| 通过判据 | ① CEO 一眼识别确认；② QA 反漂移审查**无 `forbiddenDriftPatterns` 命中**；③ 证据文件落盘 |
| 占位标注 | 使用 pack 占位资产时，板上**必须**标注「占位，非最终美术，不作 A02 证据」 |
| 已知违规 | §1.3 D-9 的 5 项（IFV / 超时空军团兵 / 武装矿车 / 超时空矿车 / 光棱塔）**不得进场**，或进场前先过 CEO 特批 |
| 不通过判据 | 任一进场资产命中 `forbiddenDriftPatterns` 且未获 CEO 特批 |

### 5.3 性能基线

**当前基线（llvmpipe 软件渲染，1280×720，`perf` 场景，40 单位可见）**：
`fps=54.32  p50=18.06ms  p95=20.96ms  p99=22.92ms  gc0=13  materials=47  poolPeak=62`

| 项 | 判据 |
| :--- | :--- |
| FPS | slice 场景 ≥ **46 FPS**（当前 54.32 的 85%） |
| p95 帧时间 | ≤ **25 ms** |
| 材质数 | ≤ **67**（当前 47，+20） |
| GC0 增量 | ≤ **+5**（当前 13） |
| **GPU 实测** | **无。当前只有 llvmpipe 软件渲染，`gpu=llvmpipe (LLVM 19.1.7, 256 bits)`。集显 1080p 60FPS / 独显 60FPS 均未验证**（tech-evaluation R7） |
| 明确标注 | 上述所有数字**只在 llvmpipe 下成立**，不能外推到真实 GPU。切片不得宣称性能达标，只宣称「相对当前基线无显著退化」 |

### 5.4 通过 / 不通过总判据

**通过**（全部满足）：

1. 现有 4 张 golden 全部 PASS，`golden check` PASS，`./ci.sh` PASS。
2. slice golden 锁定后回归 PASS，三联板落盘。
3. 与 master 距离达到 §5.1 目标（或 S8 后校准的目标）。
4. A02 并排板齐全，无未特批的 `forbiddenDriftPatterns` 命中。
5. 性能不低于 §5.3 基线。
6. 切片可一键回退（`GFSLICE=0` 后画面与当前基线一致）。

**不通过**（任一触发）：

1. 任一现有 golden FAIL，或 `./ci.sh` FAIL。
2. slice golden 回归超阈值。
3. 与 master 距离**未改善**（低于当前 0.171）——说明构图对齐失败，须返工 S8。
4. A02 板出现未特批的 `forbiddenDriftPatterns` 命中。
5. 性能低于 §5.3 基线。
6. 无法一键回退。

---

## 6. 风险与应对

| # | 风险 | 等级 | 证据 | 应对 |
| :--- | :--- | :---: | :--- | :--- |
| **R1** | **IP / 合规**：包内**无 LICENSE、无 provenance、无 AI 模型披露**；PNG 无 EXIF/文本元数据；题材是 **EA 未授权的 Red Alert 2**（单位名、阵营名、造型）+ 第三方同人 mod「共和国之辉」；仓库已有 10 张 EA 原版精灵（`harness/visual-anchors/ra2_originals/`） | **最高** | `unzip -l` 全包仅 1 个 `.md`、无许可文件；`identify -verbose` 无生成元数据 | **在 IP 尽调结论出来前，切片只做环境/地表/植被/水面/特效**（低 IP 风险）；单位用**现有程序化方块 + 明确标注的占位**。这是唯一可能让全部美术投入归零的风险 |
| **R2** | **RGBA 抠图系统性损坏**：所有车辆履带/轮胎、全部步兵下半身被大面积抠穿 | **最高（技术）** | 66 张带 alpha 的精灵中 **0 张零内部破洞**（中位数 10,080px）；`Allied_GI_Idle.png` 下部 40% 区域仅 12.0% 不透明；`Reports/scratch/audit/magenta_check.png` | **一律不用包内 RGBA**；从 `DarkBG` / `Raw_Sheets_2K` 重抠；重抠后逐张品红底目视 + 破洞量化复核（阈值：内部破洞 ≤ 0.5% 像素） |
| **R3** | **pack 单位与 CEO 已签收 A02 不是同一套美术**，且 5 项直接违规 | **高** | §1.3 D-9 / D-10；`Reports/scratch/audit/a02_board.png` | 切片用 pack 资产**只作占位**，板上标注；最终单位美术另做；CEO 若要转正须走完整 A02 流程 |
| R4 | **单朝向**：全部资产 1 个朝向，且与 A02 朝向相反 | 高 | §1.3 D-2 | 切片用镜像 2 朝向 + 滞回；8 方向列入阶段 2 采购；CEO 决策点 §8-D5 |
| R5 | **视角不一致**：车辆/建筑 33–35° 一致，但全部 10 个步兵是正面立绘；空中/水面单位俯角更低 | 高 | §1.3 D-1；`combat_rgba.png` | 切片不放步兵；阶段 2 用 3D 步兵 |
| R6 | **烘焙阴影/特效**：Combat 版半透明占 10–23%，Idle 版烘焙地面阴影 | 高 | §1.3 D-3 | 用 Idle 源重抠（去阴影）；实时投影贴片；特效由 `BattleFeedback` 叠加 |
| R7 | **地砖不平铺 + 烘焙特征** | 高 | §1.3 D-6；`Reports/scratch/audit/seams.png` | 不使用；采购可平铺套件；两级 tiling 打散重复 |
| R8 | **AI 素材细节不稳定**：同单位两次生成（idle/combat）造型不同；15 张贴边裁切；建造厂右缘有异物碎片 | 中 | §1.3 D-3 / D-5 | 逐资产人工复核；重抠时统一从同一源（DarkBG 或 Raw_Sheets）取；不使用贴边裁切的 RGBA |
| R9 | **Editor 脚本**：37 行，0 危险 API，但参数不适合本工程 | 低（安全）/ 中（质量） | §1.5 | **不入库**；自写受控导入脚本，参数由资产清单驱动 |
| R10 | **素材包许可与可商用性**：无许可文件、无来源链条、无 AI 模型披露 | **高** | `unzip -l` / `identify -verbose` | 在 CEO 拍板 D1 前，**不将包内任何文件提交进 git**；切片期间只放在 `Reports/scratch/` |
| R11 | **精灵缩放与 LOD**：860px 源在 1280×720 下被缩小约 9.5×；包内 `RA2AutoImporter.cs` 给精灵关 mipmap → 严重闪烁/摩尔纹 | 中 | `RA2AutoImporter.cs:21`；实测尺寸 | 自写导入脚本：`mipmapEnabled=true`（精灵）、`anisoLevel` 适中；远景用低分辨率副本 |
| R12 | **透视相机下精灵穿插/遮挡排序** | 中 | 竖直卡片在 38° 俯角下会互相穿插 | 卡片走**不透明队列 + AlphaTest 0.5 + ZWrite On**（深度正确、无透明排序）；边缘用 alpha-to-coverage；**不用半透明混合做本体** |
| R13 | **透视模式无缩放**：`RtsCamera.Apply()` 用固定 `halfView`，滚轮只改 `orthographicSize` | 中 | `RtsCamera.cs:123,139-149` | S0 一并修 |
| R14 | **无朝向字段**：`PresentationFrame.UnitView` 只有 `Position`/`Velocity` | 低 | `PresentationFrame.cs:9-17` | 表现层用 `Velocity` 推朝向 + 滞回；**不改契约结构** |
| R15 | **GPU 性能未验证**：只有 llvmpipe | 中 | `gpu=llvmpipe (LLVM 19.1.7, 256 bits)` | 切片只承诺「相对当前基线无退化」；真实 GPU 基线列入阶段 2 前置 |
| R16 | **与既有评估的路线冲突**：tech-evaluation 推荐「单位外包 3D」 | 低 | tech-evaluation §5.1 | 本文 §1.6 已列对比；样板间用 2D **不推翻**该结论，只是把 3D 推迟到阶段 2 |

---

## 7. 预算与采购清单

> **所有金额均为「估算 / 待询价」，本次未联网核实任何供应商报价或资产包价格。** 下列数字仅用于让 CEO 判断量级，**不可作为采购依据**。

| # | 项目 | 必要性 | 估算区间 | 备注 |
| :--- | :--- | :---: | :---: | :--- |
| P1 | **A02 级单位精灵**（灰熊 / 犀牛，2–3 个，单朝向，干净 alpha，俯角锁定 33–35°） | 强烈建议 | ¥3,000–8,000 | AI 生成 + 人工修图；或外包精绘。**这是「master 画风可达」命题的关键变量** |
| P2 | **可平铺 PBR 地表套件**（沙 / 草 / 混凝土 / 沥青，1024²–2048²，含 BaseColor+Normal+ARM+Height） | **必须** | ¥0–2,000 | Unity Asset Store 常见价位区间（未核实）。必须验证可平铺性（接缝比值 ≈1） |
| P3 | **植被包**（棕榈 / 灌木 / 乔木） | **必须** | ¥0–1,500 | 注意许可与实例化性能（未核实） |
| P4 | **URP 水面 shader**（URP 12.1.15 兼容） | **必须** | ¥0–1,000 | 需实测集显性能（未核实） |
| P5 | 特效 flipbook 包（爆炸 / 烟 / 火 序列帧） | 建议 | ¥0–1,500 | 包内只有 6 张单帧（未核实） |
| P6 | 精灵重抠图（本地 rembg/SAM，0 成本；或外包精抠 10–20 张） | **必须** | ¥0–3,000 | 本地方案 0 成本但需人工复核；外包更稳（未核实） |
| | **合计估算区间** | | **¥4,000–17,000** | |
| | **推荐先批「切片最小包」** | | **¥5,000–8,000** | P1 + P2 + P3 + P4 的低端区间 + P6 本地方案 |

**采购前置条件（必须在付款前满足）**：

1. **IP 尽调结论**（§8-D1）。在结论出来前，**只采购 P2/P3/P4/P5（环境类，IP 风险低）**，**不采购 P1（单位类）**。
2. **许可条款核实**：商用许可、是否允许修改、是否允许随游戏分发。
3. **可平铺性实测**：P2 到货后立即跑接缝比值测试（§1.3 D-6 方法），不达标即退。
4. **URP 兼容实测**：P4 必须在 Unity 2022.3.62f1 + URP 12.1.15 下跑通。

---

## 8. CEO 已拍板决策记录（2026-12-20 锁定）

| # | 决策项 | CEO 最终拍板结果 | 工程执行约束 |
| :--- | :--- | :--- | :--- |
| **D1** | **终局产品形态** | **终局就是 2D 等距游戏（类 3D 震撼体感）** | 废除"阶段 2 转全 3D 模型"假设；阶段 2 锁定为合规原创 **8 方向 + 序列帧 + 同视角步兵** HD-2D 精灵产线 |
| **D2** | **单位风格与契约** | **全面商用焕新 · 炫酷发光重涂风** | `harness/visual-contract.json` 已升级至 `v3.0-commercial-hd2d`，放开老红警 2 原版轮廓死锁，允许现代/科幻化重构与高饱和金属发光灯带 |
| **D3** | **样板间氛围基调** | **明快日光海岸为主 + 一键切暴雨雷电** | 默认 `sunny_coast` 对齐海岸基地；支持切 `storm_thunder` 暴雨强反光模式验证湿润水面与炮火倒影 |
| **D4** | **2D 类 3D 立体方案** | **贴地实时投影 + 实时点光源火光交互** | 去掉死黑底；开火/爆炸实时点光源照亮湿地与周围装甲（优先于高风险通用法线强算） |
| **D5** | **样板间高燃演化项** | **核心高燃三件套全部进样板间** | ① 火光照亮地面与水洼；② 开火后坐力与轻度震屏；③ 冲击波环、光棱束与导弹浓烟 |
| **D6** | **样板间节奏与 IP 边界** | **先做占位速验，阶段 2 合规原创重绘** | 素材包无损深底重抠 + 水平镜像仅作样板间内部占位验证，**绝不进正式发布版**；过关后启动阶段 2 合规 8 方向/序列帧重绘 |
| **D7** | **相机俯角** | **38° 透视 / FOV 30°（`GFSTYLE=4`）** | 落在 35–40° 区间内，且同步修复透视缩放与 `HudLift` |
| **D8** | **包内 Editor 脚本** | **不入库** | 保持工作区干净，采用自写受控导入脚本 |
| **D9** | **UI 侧边栏** | **维持现有 `HudRenderer.cs` 代码渲染** | 保持经典银灰钢甲×深海蓝高清右侧边栏不变 |

---

## 附录 A — 逐资产审计表

`_bmad-output/program-globalfire/vertical-slice-art/asset-audit-pack.csv`（140 行：121 PNG + 19 JPG）

字段：`file, width, height, has_alpha, opaque_pct, semi_pct, content_bbox, edge_clip, interior_hole_px, semi_overhang_px, bytes`

- `opaque_pct` / `semi_pct`：不透明（α≥250）/ 半透明（5<α<250）像素占全图比例
- `content_bbox`：可见内容（α>8）包围盒 `x0,y0,x1,y1`
- `edge_clip`：不透明像素触到图像边缘的边与像素数（`L/R/T/B`，`-` 表示无）→ **疑似被裁断**
- `interior_hole_px`：与图像边界不连通的透明像素数（4-连通泛洪，2× 降采样 ×4 还原）→ **真实内部破洞**
- `semi_overhang_px`：半透明包围盒超出不透明包围盒的像素（`dx×dy`）→ **烘焙烟/火/阴影的量化指标**

---

## 附录 B — 本次实际读取 / 查看的文件清单

**素材包**（`Reports/scratch/pack-audit/Assets/RA2_AssetPack/`）：
- `README.md`（全文）
- `Editor/RA2AutoImporter.cs`（全文 37 行）
- 全部 121 张 PNG + 19 张 JPG：**尺寸/色彩空间/通道/位深**（`identify`）、**alpha 直方图**、**包围盒**、**贴边裁切**、**内部破洞**、**接缝比值**（numpy + ImageMagick）
- 目视（`read_image`）：`Units_AAA_Combat_RGBA/Allied_GrizzlyTank.png`、`Units_Idle_RGBA/Allied_GI_Idle.png`、`Units_AAA_Combat_RGBA/Allied_GI.png`、`Buildings_RGBA/Common_WarFactory.png`、`Units_AAA_Combat_DarkBG/Allied_GrizzlyTank.png`、`Raw_Sheets_2K/Raw_Combat_Core.jpg`、`Raw_Sheets_2K/Raw_VFX_Additive_Atlas.jpg`
- 联系表：`Reports/scratch/audit/{combat_rgba,idle_rgba,buildings,support_ui,vfx,kv}.png`
- 检查板：`Reports/scratch/audit/{magenta_check,gi_check,a02_board,seams,wf_grid}.png`、`tile_*.png`、`t2x2_*.png`、`seam_*.png`

**工程**（只读）：
- `harness/visual-contract.json`（全文）
- `harness/visual-golden/golden.json`（全文）+ `harness/visual-golden/stage/*.png`（4 张，目视 style3）
- `harness/visual-anchors/approved_slices/{style_A_sunlit_battlefield_master.jpg, a02_golden_slice_side_by_side_board.jpg}`（目视）
- `harness/visual-anchors/ui_sidebar/classic_ra2_hd_sidebar_reference.jpg`（目视）
- `harness/visual-anchors/ra2_originals/*.png`（10 张，A02 并排对照）
- `harness/handoffs/A02.md`
- `tools/harness/golden.py`（全文 275 行）、`tools/harness/capture.py`（全文 131 行）
- `Assets/Scripts/Runtime/VisualRun.cs`（全文 118 行）
- `Assets/Scripts/UI/RtsCamera.cs`（全文 158 行）
- `Assets/Scripts/Presentation/Units/UnitPool.cs`（全文 231 行）
- `Assets/Scripts/Presentation/Units/TokenMesh.cs`（方法签名与结构）
- `Assets/Scripts/Presentation/Terrain/TerrainView.cs`（结构、材质/Shader/Volume/雨/水面引用）
- `Assets/Scripts/Presentation/Terrain/TerrainTextures.cs`（字段声明）
- `Assets/Scripts/Presentation/Feedback/BattleFeedback.cs`（结构、材质、网格、HDR 常量、方法签名）
- `Assets/Scripts/UI/HudRenderer.cs`（颜色常量与绘制方法签名）
- `Assets/Scripts/Presentation/Contracts/PresentationFrame.cs`（`UnitView` / `PointView` / `IntelBlipView` 结构）
- `Assets/Art/{Units,Terrain,Feedback}/`（确认只有 `README.txt`）
- `Reports/golden/golden-first-verify/REPORT.md`
- `Reports/` 下的 `VISUAL_PERF` 基线读数
- `_bmad-output/program-globalfire/tech-evaluation-art-assets/tech-evaluation-art-assets.md`（全文 445 行）

**未读取 / 未验证（显式标注）**：
- 精灵的**精确俯角/方位角**只有 `Common_WarFactory.png` 做了手工网格量测（33.4° / 48.2°）；其余资产为目视推断，**未逐一标定**。
- **未验证**包内任何贴图在 Unity 2022.3.62f1 + URP 12.1.15 下的实际导入与渲染效果。
- **未验证**任何供应商报价、资产包价格、工期行情（§7 全部为估算）。
- **未做**任何 IP 法律尽调（§6 R1 仅为技术风险提示，**不构成法律意见**）。
- **未联网**检索任何外部资料。

---

## 附录 C — 与既有文档的关系

| 文档 | 关系 |
| :--- | :--- |
| `_bmad-output/program-globalfire/tech-evaluation-art-assets/tech-evaluation-art-assets.md` | 本文**不推翻**其资产盘点与差距分级；仅修订其「单位外包 3D」的路线建议（§1.6、§2.1），并更新其已过期的 R5（golden 门禁已建成）与 R7（已有 llvmpipe 基线） |
| `harness/visual-contract.json` | **未修改**。冲突单列于 §1.4，处理建议为「契约不动 + 占位标注 + 转正需走 A02」 |
| `harness/handoffs/A02.md` | CEO 已签收的 A02 板是本文 §1.3 D-10 的对照基准；本文建议**不因 pack 而作废 A02** |
| `tools/harness/golden.py` | 本文 §5.1 的验收机制直接复用；需 S0 扩展 `capture.SCENES` 以支持 `slice` 场景（**本次未改**） |
