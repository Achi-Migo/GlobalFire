# 正式美术管线：母版 .blend → 烘焙 → 序列图集 → 游戏

> 规范见 [art-bible.md](art-bible.md)；逐定义规格见 [specs/](specs/README.md)。所有命令在仓库根目录运行。

## 1. 环境

- Blender **4.3.2**（本机 `apt install blender`，Debian trixie 包 4.3.2+dfsg-2，已验证无头渲染）。其他机器可用官方 4.3.x 包，通过 `GF_BLENDER=/path/to/blender` 指定。
- Python 3 + Pillow + numpy（与 `atlas_packer.py` 相同）。
- 不需要 GPU：Cycles CPU、16 spp、固定种子、无降噪 → **确定性输出**（同一 Blender 版本与母版，图集 PNG 与 meta.json 的 sha256 可复现；已验证 ra2_grizzly 两次烘焙的 17 个文件（12 张图集 + 4 个 meta.json + rig.json）逐字节一致）。

## 2. 文件布局

| 路径 | 内容 | 入库 |
| --- | --- | --- |
| `tools/art/blender/gf_master_lib.py` | 相机/太阳/集合/GF_MasterSurface/AOV/合成器的唯一实现 | ✔ |
| `tools/art/blender/gf_make_master_template.py` | 生成母版模板 | ✔ |
| `tools/art/blender/gf_make_greybox_master.py` + `tools/art/art_greybox_spec.py` | 生成逐定义灰模母版 | ✔ |
| `tools/art/blender/gf_bake_master.py` | Blender 内烘焙（方向 × 动画帧 × 通道 + 挂点投影） | ✔ |
| `tools/art/art_pipeline.py` | 一键入口：template / greybox / bake（--wire 接入 Unity） | ✔ |
| `tools/art/validate_art.py` | 交付校验（已接入 audit_deliverables [F]） | ✔ |
| `tools/art/gen_art_specs.py` + `art_def_notes.py` | 生成 `art/spec_sheets.json` 与 `docs/art/specs/*.md` | ✔ |
| `tools/art/gen_provenance.py` | 生成/刷新 `art/provenance.json` | ✔ |
| `art/masters/_template/gf_master_template.blend` | 母版模板（约 100 KB） | ✔ |
| `art/masters/ra2_grizzly/…`、`art/masters/ra2_allied_power_plant/…` | 端到端示范的灰模母版 | ✔ |
| `build/art/masters/<defId>/<defId>_master.blend` | 其余 34 个灰模母版（每个约 110 KB） | ✘（`/build/` 已忽略，可随时重建） |
| `build/art/raw|frames|specs|logs/` | 中间产物（原始通道、单帧、shadow 参考帧、日志） | ✘ |
| `Assets/Art/Units/<defId>/` | 交付图集 + `_meta.json` + `<defId>_rig.json`（全部带 .meta） | ✔ |

> 为什么 34 个灰模母版不入库：灰模由脚本确定性生成，没必要入库；正式母版完成后放 `art/masters/<defId>/` 并走 Git LFS（§7）。

## 3. 命令

```bash
# 母版模板（相机 30°/45° 斜视角正交（A2；旧版 56°）、太阳、集合、GF_MasterSurface、AOV、合成器、GF_README）
python3 -B tools/art/art_pipeline.py template

# 灰模母版：单个（入库位置 art/masters）/ 全部（本地 build/art/masters）
python3 -B tools/art/art_pipeline.py greybox --def ra2_rhino
python3 -B tools/art/art_pipeline.py greybox --all --out build/art/masters

# 正式母版（Phase A：程序化 Blender 构建脚本 + CC0 材质包，见 §8）：单个 / 全部已有构建器的定义
python3 -B tools/art/art_pipeline.py master --def ra2_rhino
python3 -B tools/art/art_pipeline.py master --all

# 烘焙一个定义：全部部件 × 全部动画 × 全部方向 → Assets/Art/Units/<defId>/，--wire 写 .meta/Def/台账/来源/清单
python3 -B tools/art/art_pipeline.py bake --def ra2_grizzly --wire

# 烘焙全部有母版的定义（art/masters 优先，其次 build/art/masters）
python3 -B tools/art/art_pipeline.py bake --all --wire

# 只做检查、不碰 Assets/（冒烟：1/4 尺寸、4 spp）
python3 -B tools/art/art_pipeline.py bake --def ra2_gi --out /tmp/gf_gi --scale 0.25 --samples 4 --no-shadow

# 校验（发布前加 --strict）与审计
python3 -B tools/art/validate_art.py
python3 -B tools/art/audit_deliverables.py
```

耗时参考（本机 CPU）：ra2_grizzly 全套（hull idle/move + turret idle/fire，16 方向，112 次渲染）约 47 s；ra2_allied_power_plant 约 12 s；36 个灰模 1/4 尺寸冒烟烘焙全部通过。

## 4. 烘焙流程细节

1. `gf_bake_master.py` 校验母版 `gf_spec_version`、`gf_def_id`，以及每段动画的时间轴区间与帧数是否与资产清单一致（不一致直接失败）。
2. 重建相机（A2：俯角 30°、偏航 45° 的 2:1 斜视角正交，相机在西南方；按部件 orthoScale）与渲染设置，忽略母版里对 GF_Rig 的改动。
3. 只显示当前部件集合（hull / turret / body / building），对每个方向旋转 `GF_Root`（俯视顺时针），逐帧渲染。
4. 合成器把 AOV 除以覆盖率还原直通值：albedo 转 sRGB，normal / mst / emit / alpha / shadow 保持线性。
5. `art_pipeline.py` 组装交付单帧（Albedo RGBA、Normal RGB、MSTE RGBA），同部件全部动画共用一个紧致裁切 → `atlas_packer.pack_sequence_atlas` 打包，meta 追加 fps/loop/worldSize/pivotShift/来源。
6. `<defId>_rig.json`：世界尺寸、枢轴偏移、主动画、每方向挂点投影（精灵平面，Unity 世界单位）。
7. `--wire`：确定性 GUID（盐 `globalfire-hd2d-formal:`）写 .meta；改写 `Assets/Resources/HD2D/Defs/<defId>.asset`（保持原 GUID，UnitSpriteCatalog 不变）；登记 `harness/asset-ledger.json` 与 `art/provenance.json`；在资产清单写 `formalArt`。

## 5. 运行时现状与限制（交给程序侧）

- `UnitSpriteDef` 每个图层只能播放**一段**序列（Frames/Fps）。管线会烘焙并导入全部动画，但 Def 只接入“主动画”（步兵 walk/fly、车身 move、炮塔/建筑 idle），与 GF-P1-17 相同。按状态切换 idle/fire/die/build_up/damaged/destroyed 需要运行时扩展（已登记为 phase-2-art 任务）。
- 挂点只写进 `_rig.json`，运行时尚未读取（炮口闪光/烟雾仍按旧逻辑定位）。
- 炮塔层与车身共用枢轴：偏心炮塔需要运行时支持 LocalOffset 随车身朝向旋转。

## 6. 端到端示范（灰熊坦克 + 盟军发电厂）

- 母版：`art/masters/ra2_grizzly/ra2_grizzly_master.blend`、`art/masters/ra2_allied_power_plant/ra2_allied_power_plant_master.blend`（灰模）。
- 图集：`Assets/Art/Units/ra2_grizzly/`（hull idle/move、turret idle/fire）、`Assets/Art/Units/ra2_allied_power_plant/`（build_up/idle/damaged/destroyed）。
- 这两个定义原来的 GF-P1-17 程序化占位图集已删除以控制仓库体积；需要恢复时：
  `python3 -B tools/art/gen_ra2_procedural_sprites.py --only ra2_grizzly,ra2_allied_power_plant --report /tmp/r.json && python3 -B tools/art/wire_ra2_hd2d_assets.py --report /tmp/r.json`
- 实机截图（不入库）：`GFARTPROOF=1 python3 -m tools.harness capture --scene center --size 1920x1080`（`GFARTPROOF=1` 时 center 场景在地图中心放一辆灰熊、一座盟军发电厂，旁边是仍用程序化占位的犀牛和磁能反应炉作对照）。

## 7. Git LFS（2026-12-24 起）

- 正式美术二进制从这一版起走 **Git LFS**，规则在仓库根目录 `.gitattributes`：`*.blend`、`*.exr`、`*.hdr`、`*.psd`；`art/**` 下的 `png/jpg/jpeg/webp`（CC0 材质包、AI 概念图）；正式图集 `Assets/Art/Units/ra2_*/*.png`。旧占位图集（`Assets/Art/Units/HD2D_RA2/`、`D4Pack/` 等）**不**走 LFS，保持原样。
- **不改写历史**：没有执行 `git lfs migrate`。旧提交里的 .blend / 图集仍是普通 blob；从启用 LFS 的那次提交起，模板、两个示范母版和两组示范图集在 HEAD 上被重新规范化为 LFS 指针（`git add --renormalize`）。误入库的 `*.blend1` 备份已移出索引并加入 `.gitignore`。
- 本机设置（每个克隆做一次）：
  ```bash
  git lfs install --local      # 写 .git/hooks 的 LFS 钩子（pre-push 上传 LFS 对象）
  git lfs pull                 # 新克隆后取回 LFS 文件本体
  git lfs ls-files             # 查看哪些文件是 LFS
  ```
  如果用 `git config core.hooksPath .githooks` 启用仓库门禁钩子，`.githooks/pre-push` 已内置 `git lfs pre-push`，未装 git-lfs 时会拒绝推送。
- **Unity / harness**：它们只读工作区文件，LFS 文件在本机已检出为真实内容，行为不变。没有执行 `git lfs pull` 的克隆只有约 130 字节的指针文件，Unity 会把图集导入成坏图——CI 机器必须先 `git lfs pull`（或 actions/checkout 的 `lfs: true`）。
- **GitHub 免费额度**（2026-12-24 查自 [GitHub Docs：Git LFS billing](https://docs.github.com/en/billing/concepts/product-billing/git-lfs)）：GitHub Free / Pro 账号每月含 **10 GiB 存储 + 10 GiB 下载带宽**（Team / Enterprise Cloud 各 250 GiB）。超出后按用量计费；预算设为 $0 时不扣费，但当月 LFS 被锁。每次推送修改过的 LFS 文件都会按**整文件**再计一次存储；克隆/CI 拉取计带宽（fork 计在上游仓库）。单个版本的 36 个正式定义（图集 + 母版 + 材质包）预计 0.2–0.4 GiB，远低于额度，但频繁重烘焙并推送会累积存储，建议成批推送、CI 缓存 LFS。


## 8. Phase A 正式母版（2026-12-24，等待用户批准）

- 范围：6 个样板 ra2_gi、ra2_grizzly、ra2_allied_power_plant（盟军）；ra2_conscript、ra2_rhino、ra2_tesla_reactor（苏军）。造型是原创设计，只借鉴 RA2 的轮廓和配色语言（盟军蓝灰钢，苏军红褐工业装甲），不描摹、不复制任何 Westwood/EA 素材。
- 母版构建：`tools/art/blender/masters/`。
  - `gf_kit.py`：调色板、材质（CC0 贴图细节、锈蚀遮罩、AO、焦痕噪声、自发光开关、Bevel）、网格工具、`Master` 脚手架（沿用 `art_greybox_spec.build_spec` 的部件/方向/帧/时间轴）。
  - `gf_tanks.py` / `gf_infantry.py` / `gf_buildings.py`：坦克、步兵（刚体分层骨骼）和建筑。
  - 入口 `gf_build_master.py`，由 `art_pipeline.py master` 调用。
- 所有材质都经过 GF_MasterSurface 写 AOV。阵营色只来自 TeamMask，不烘进 Albedo。动画用常量关键帧；网格切换用 hide_render 关键帧；`gf_emit_off` / `gf_char` 对象属性控制自发光和焦痕。
- 贴图：`art/materials/cc0/`（`kit.json` 登记来源页面与 CC0 核实）。母版里用相对路径 `//../../materials/cc0/...`，克隆后 `git lfs pull` 即可重新烘焙。
- 概念图：`art/concepts/<defId>_concept.jpg`（AI 生成，只作造型参考，不进游戏；提示词与条款见 `art/concepts/README.md`）。
- 来源：`art/provenance.json` 中的 `formal:<defId>`（作者、AI 工具及条款链接/核对日期、源文件、第三方输入 `manual:cc0:<kit>`）。
- 车辆没有 die 序列：按美术圣经，车辆死亡用运行时特效。建筑另有 build_up / damaged / destroyed。
- 删除的占位：`Assets/Art/Units/HD2D_RA2/{ra2_gi,ra2_conscript,ra2_rhino,ra2_tesla_reactor}`（台账与来源已同步移除）。`GFARTPROOF=1` 的 center 场景现在会再放 3 个 GI 和 3 个动员兵。
- 重建全部：
  ```bash
  for d in ra2_gi ra2_grizzly ra2_allied_power_plant ra2_conscript ra2_rhino ra2_tesla_reactor; do
    python3 -B tools/art/art_pipeline.py master --def $d && python3 -B tools/art/art_pipeline.py bake --def $d --wire
  done
  python3 -B tools/art/gen_provenance.py && python3 -B tools/art/validate_art.py
  ```

## 9. Phase A2：红警2 式斜视角 + 手绘预渲染质感（2026-12-24，等待用户批准）

- 相机：经典模式改用 `ra2_dimetric` 预设（俯角 30° = asin(1/2)、偏航 45°、正交 112 / HD 100），由 `gamemodes.json` 的 `cameraProjection` 选择；`globalfire_original` 仍是 `legacy_topdown`（56° / 0 / 136 / 118）。代码：`Presentation/Contracts/CameraProjection.cs`、`UI/RtsCamera.cs`、`GlobalFire_HD2D_UnitLit.shader`（LiftBelowGround）、`TerrainView.cs`（太阳偏航 +166°）。测试：`Tests/EditMode/Visual/CameraProjectionTests.cs`。
- 烘焙相机同步为 30°/45°（`gf_master_lib.py` `SPEC_VERSION = "gf-master-2"`，旧母版需重建）；新增 `gf_ao` AOV 与合成器 `ao` 通道。
- 手绘后处理 `tools/art/paint_post.py`：`bake` 默认对每帧执行（`--no-paint` 关闭），参数集中在 `STYLE` 字典（形体明暗、AO、缝隙、饱和、色阶化、锐化、描边、MSTE 压低），详见美术圣经 §5。
- 母版材质手绘层：`masters/gf_kit.py` `make_mat(paint=…, edge=…, grime=…)`；调色板加饱和（盟军蓝钢 #7487A0、苏军红褐 #8C503C）；步兵可读性放大 1.3；坦克加宽加粗；犀牛炮塔低分段铸造块面；磁暴反应堆线圈加粗。
- 取景：清单里步兵 orthoScale ×1.5 / 单帧 192，建筑 orthoScale ×4/3 / 单帧 ×1.25（斜视角下物体在画面里更高）；载具不变 256 / 4.2。规格单由 `gen_art_specs.py` 重新生成。
- 展示场景：harness `showcase` 场景（classic_ra2，六个样板放在地图中心，盟军在画面左、苏军在画面右），也是美术 golden 的候选场景；`center` + `GFARTPROOF=1` 保持同样内容。
- 概念图：`art/concepts/<defId>_concept_a2.jpg`（AI 生成，斜视角，仅文字提示词，无参考图）。

## 10. Phase A3：AI 图生3D 母版（2026-12-24 试验，灰熊坦克 + 盟军发电厂）

- 路线：AI 概念图（文字提示）→ Microsoft TRELLIS（MIT，HF Space 匿名）→ GLB → `masters/gf_ai_mesh.py` 清理 → 斜视角烘焙。源文件与授权见 `art/ai3d/README.md`。
- `gf_ai_mesh.py`：按 `art/ai3d/<defId>/ai3d.json` 转正面到 +Y、缩放到规格（载具按车体长、建筑按占地 95%）、原点落地；保留 GLB 贴图作 Albedo（全局 gamma 0.75 提亮），按色相把蓝色涂装提成 TeamMask（遮罩下改中性灰，材质内二值化），建筑暖黄窗灯提成自发光；处理后贴图写 `art/masters/<defId>/textures/`。
  - 载具：面中心高于 `zCut` 的面切成炮塔，炮塔里 `y > barrelStart` 的面再切成炮管并用 PCA 压平（TRELLIS 把炮管抬高了约 24°），炮塔中心移到 x=y=0，车体切口用暗色椭圆盘封口。hull move 只有 1.2 cm 颠簸（履带是贴图，不滚动）。turret fire = 炮管后坐 + 炮口焰。
  - 建筑：build_up 为整体 Z 向升起；idle/damaged 为窗灯脉动/闪烁 + 焦痕；destroyed 压到 30% 高度、焦黑、关阵营色和灯。
- 命令：`art_pipeline.py master --def <id>`（有 ai3d.json 时自动用 gf_ai_mesh）；`bake --def <id> --wire --paint-style ai3d`（轻量后处理预设 `paint_post.STYLE_AI3D`：主光 0.35、缝隙 0.5、无色阶、弱锐化，保留 AO/描边；A2 默认预设不变）。两次烘焙图集逐字节一致（已验证）。
- 已知限制：每个模型一次性生成，拆件靠高度阈值，需要逐个调 ai3d.json；匿名 ZeroGPU 额度只够 2–3 次生成；步兵需要骨骼绑定和动作，这条路线还不能直接出步兵动画。
