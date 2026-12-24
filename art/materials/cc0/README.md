# CC0 材质包（正式美术共享材质）

由 `python3 -B tools/art/fetch_cc0_kit.py` 从 Poly Haven / ambientCG 公开 API 下载（无账号、无付费），只保留 1K JPG；
`kit.json` 记录每个文件的来源 URL、许可证、sha256 与下载日期，`--check` 校验本地文件。全部文件走 Git LFS。

| kit | 来源 | 用途 |
| --- | --- | --- |
| painted_steel | Poly Haven `blue_metal_plate` | 盟军漆面钢（去饱和后按阵营色调着色） |
| worn_steel | Poly Haven `metal_plate_02` | 裸钢、炮管、机械件 |
| soviet_armor | Poly Haven `rusty_metal_02` | 苏军装甲的锈点/剥落遮罩（底色由母版给红褐） |
| corrugated | Poly Haven `corrugated_iron_02` | 建筑波纹钢板 |
| rubber | ambientCG `Rubber004` | 履带、轮胎 |
| concrete | ambientCG `Concrete034` | 地基、混凝土墙体 |
| diamond_plate | ambientCG `DiamondPlate008C` | 防滑钢板（车体顶板、建筑平台） |

许可证：全部为 **CC0 1.0 Universal**（[Poly Haven License](https://polyhaven.com/license)、[ambientCG License](https://docs.ambientcg.com/license/)；2026-12-24 逐个资产页核实标注 CC0），可商用、无需署名。

玻璃、自发光（功能灯、电弧）、布料不用外部贴图，由 `tools/art/blender/masters/gf_kit.py` 程序化节点生成（无第三方输入）。
