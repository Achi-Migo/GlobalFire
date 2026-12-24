# 经典模式环境美术（Poly Haven CC0）

目标：经典（RA2 式 2:1 斜视角）对局地表做成"厚重、丰富、手绘预渲染感"的现代 3D 质感；单位不调色，保证跳出地面。
全部第三方素材来自 [Poly Haven](https://polyhaven.com/)（CC0 1.0），来源 / 作者 / 日期登记在 `art/provenance.json`（`manual:polyhaven-env:*`）。

## 素材
| 用途 | Poly Haven 资产 |
|---|---|
| 地表纹理 | rocky_terrain_02（草地 A）、leafy_grass（草地 B）、dirt_aerial_03（泥地）、coast_sand_01（沙滩）、aerial_rocks_04（碎石）、red_laterite_soil_stones（矿渍） |
| 天空 / 环境光 | kloofendal_48d_partly_cloudy_puresky（1K HDRI → 天空等距图 + 三色环境光） |
| 悬崖 / 岩石网格 | namaqualand_cliff_01、rock_face_02、namaqualand_boulder_02、boulder_01、rock_moss_set_01 |
| 树（预渲染精灵） | jacaranda_tree、island_tree_02、tree_small_02 |
| 杂物网格 | dead_tree_trunk、tree_stump_01、old_tyre、barrel_03、wooden_crate_01、old_military_crate、concrete_road_barrier |

## 流水线（全部可重跑，原始下载不入库）
```
python3 -B tools/art/fetch_polyhaven_env.py        # api.polyhaven.com 下载 1K/2K → art/environment/polyhaven/（.gitignore，仅 manifest.json 带 sha256 入库）
python3 -B tools/art/env_process_ground.py         # Kuwahara 手绘化 + 局部对比 + 统一色调 + 高度入 alpha → Env/Ground/*_albedoh.png / *_normal.png
python3 -B tools/art/env_build_props.py            # Blender：glTF 减面导出 FBX；树木 Cycles 30°/45° 正交烘焙精灵（反照率×AO、相机空间法线）
blender -b -P tools/art/blender/env/gf_env_sky.py  # HDRI → Env/Sky/sky_equirect.png + art/environment/sky_ambient.json
```

## 运行时
- `Assets/Scripts/Presentation/Terrain/ClassicEnvironment.cs`：纯函数（控制图、装饰散布 rotate180 对称、悬崖岩石布局，整数哈希确定性）+ 运行时构建（地表、水面、悬崖、装饰、矿石）。
- `TerrainView.ApplyClassicTerrain`：环境构建成功时隐藏原创模式舞台（毡面 / 道路 / 平台 / 点位标记），套用 HDRI 环境光 + 只作用于环境的调色 `_GFEnvGrade`；模板材质缺失时退回旧版。
- 着色器：`Assets/Art/Environment/Shaders/`（GF_Env_TerrainSplat 高度混合 6 层、GF_Env_Water 深度遮罩水面、GF_Env_PropLit、GF_Env_Sprite）。材质模板在 `Resources/Env/Materials`，保证进包。
- 预算：约 17 个网格对象 ≈ 2 万三角面，地表 1 个四边形 + 2 张 512² 控制图。
- 评审镜头：发货版命令行 `-gfenvcam x,z[,ortho]` 把主相机移到地图点（仅评审截图用）。
