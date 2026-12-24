# 正式美术制作简报（Production Brief）

> 面向：外包美术、内部美术，或使用 AI 3D 生成工具的工作流。日期：2026-12-24。
> 本文给出“交给谁、交什么、怎么验收、先做哪个、大概多少工时、谁来做的选项”。**本文不做任何采购或账号注册决定**，生产方与预算需要产品负责人拍板。

## 1. 交付方拿到什么（开工包）

| 内容 | 路径 |
| --- | --- |
| 美术圣经（方向、相机、尺度、配色、阵营色、光照、通道、命名） | `docs/art/art-bible.md` |
| 本定义的规格单（体积、像素、方向、动画帧数/fps、枢轴、挂点、阵营色区域、可读性、红警2 手感文字描述） | `docs/art/specs/<defId>.md` |
| 母版模板 | `art/masters/_template/gf_master_template.blend` |
| 本定义的灰模母版（正确尺度/占地/枢轴/炮塔拆分/挂点/占位动画） | `python3 -B tools/art/art_pipeline.py greybox --def <defId>` 生成到 `art/masters/<defId>/` |
| 当前游戏内占位效果截图（可选，用于对比可读性） | 由我们用 harness capture 生成 |

**不提供、也不得使用**：红警2 原版模型/精灵/图标/截图/音频，包括仓库里 `harness/visual-anchors/ra2_originals/` 的任何文件；素材包 `Assets/Art/Units/D4Pack`；授权不明的第三方素材。

## 2. 交付方必须交回什么

1. `art/masters/<defId>/<defId>_master.blend`：在灰模母版上建模（或替换灰模物体），保持：
   - 集合 `GF_Body/GF_Hull/GF_Turret/GF_Building`、根 `GF_Root`、部件根 `GF_Part_<part>`、挂点 `ATT_<part>_<name>` 不改名不删除；
   - 模型原点 = 地面中心，正面 +Y，1 单位 = 1 游戏米，体积在规格单的 ±10% 内；炮塔环中心 x = y = 0；
   - 所有材质经过 `GF_MasterSurface`，阵营色区域 TeamMask = 1，自发光只给功能灯；
   - 每段动画按时间轴 marker `<part>:<anim>` 与 `gf_anims` 的起点和帧数制作（不改帧数）；
   - 贴图打包进 .blend 或放 `art/masters/<defId>/textures/`（≤ 2048²，无绝对路径外链）。
2. 概念稿（原创）：每个定义 2–3 张轮廓/配色缩略图（PNG/JPG），供选型。
3. 来源登记表（我们填进 `art/provenance.json`）：作者/工作室、工具与版本、源文件清单、授权方式（雇佣作品或著作权转让）、是否使用 AI 工具（工具名、套餐、条款链接、核对日期、上传了哪些参考图）、日期。
4. 不需要交付 PNG：图集由我们用 `art_pipeline.py bake` 统一烘焙（保证投影/通道/命名一致）。如交付方自己试烘焙，命令相同。

## 3. 验收清单

自动（必须全部通过）：
- [ ] `python3 -B tools/art/art_pipeline.py bake --def <defId> --wire` 成功（母版版本、动画区间、帧数校验通过）
- [ ] `python3 -B tools/art/validate_art.py --def <defId>` 无错误；单定义图集体积不超过规格单预算（超出需说明）
- [ ] `python3 -B tools/art/audit_deliverables.py` 与 `./ci.sh --fast` 通过

人工（逐项打勾）：
- [ ] 轮廓：方向 0/4/8/12 缩到规格单 720p 尺寸仍可辨认兵种、阵营、朝向
- [ ] 原创性：无原版模型/图标/涂装复刻；概念稿与母版来源可追溯
- [ ] 阵营色：16 方向至少一处可见，遮罩区 Albedo 为中性灰
- [ ] 材质：无烘焙光照/投影；金属/光滑度合理；法线朝向正确（游戏内受光方向与太阳一致）
- [ ] 动画：循环无跳帧、单次动画起止姿态正确、build_up 末帧 = idle 首帧
- [ ] 实机：默认缩放 1080p 截图与相邻单位比例正确、贴地、炮塔对齐

## 4. 评审步骤

1. **概念**：交付方交 2–3 个缩略图 → 产品负责人选一个（主观审美，按 AGENTS.md 属于需拍板事项）。
2. **灰模体积确认**：在灰模母版上粗模 → 我们烘焙进游戏截图 → 确认比例与可读性。
3. **模型 + 贴图**：完成母版 → 自动校验 → 实机截图 + 方向对照板。
4. **动画**：完成全部动画 → 校验 → 实机录屏/截图。
5. **签收**：美术负责人初审 → 产品负责人签收 → 填 `approvedBy/approvedAt`、`stage: final`，清单改 `status: produced / shippable: true`，最后用 `validate_art.py --strict` 过发布门禁。

## 5. 制作顺序（核心循环优先）

| 批次 | 定义 | 理由 |
| --- | --- | --- |
| P0 核心循环 | ra2_mcv、ra2_construction_yard、ra2_allied_power_plant、ra2_tesla_reactor、ra2_allied_refinery、ra2_soviet_refinery、ra2_chrono_miner、ra2_war_miner | 开局 → 电力 → 采矿闭环，每局必见 |
| P1 基础作战 | ra2_allied_barracks、ra2_soviet_barracks、ra2_allied_war_factory、ra2_soviet_war_factory、ra2_gi、ra2_conscript、ra2_grizzly、ra2_rhino、ra2_allied_engineer、ra2_soviet_engineer | 出兵与主战单位 |
| P2 防御与情报 | ra2_pillbox、ra2_sentry_gun、ra2_prism_tower、ra2_tesla_coil、ra2_allied_radar、ra2_soviet_radar、ra2_allied_service_depot、ra2_soviet_service_depot | 中期基地 |
| P3 进阶单位 | ra2_ifv、ra2_flak_trooper、ra2_rocketeer、ra2_tanya、ra2_mirage、ra2_apocalypse、ra2_v3、ra2_allied_battle_lab、ra2_soviet_battle_lab | 科技树后段 |
| P4 中立 | ra2_civilian_building | 地图点缀 |
| 并行 | 侧边栏建造图标（cameo）：当前 `Assets/Resources/HD2D/Cameos` 由 D4Pack 截取、不可商用，需要随每个定义一起重做（可直接从正式母版渲染） | 发布前必须替换 |

## 6. 工时估算（每个定义，人工小时，经验区间）

| 类别 | 建模 | 贴图/材质 | 动画 | 合计 | 数量 | 小计（中值） |
| --- | --- | --- | --- | --- | --- | --- |
| 步兵（8 方向，3–6 段动画，需骨骼） | 6–10 | 4–6 | 10–16 | 20–32 | 7 | ≈ 182 h |
| 载具（16 方向，车身 + 可选炮塔） | 8–14 | 6–8 | 2–4 | 16–26 | 9 | ≈ 189 h |
| 小型建筑（1×1、2×2） | 10–16 | 6–10 | 6–10 | 22–36 | 11 | ≈ 319 h |
| 大型建筑（3×3、4×4） | 16–26 | 8–14 | 8–14 | 32–54 | 9 | ≈ 387 h |
| 建造图标（35 个） | — | — | — | 0.5–1 / 个 | 35 | ≈ 26 h |
| **合计** | | | | | | **≈ 1,100 h（约 6.5 人月）** |

- 不含概念设计与返工（建议另加 20–30%）。
- AI 3D 生成可以把“建模”压到 1–3 小时出初稿，但拓扑清理、按圣经调材质和阵营色遮罩、拆炮塔、对齐尺度、动画仍需人工：经验上总工时约为纯人工的 50–70%。
- 管线侧（我们）：每个定义烘焙 + 接入 + 校验约 0.5 h（脚本化）。

## 7. 谁来做母版：选项（仅供决策，未采购、未注册）

| 选项 | 优点 | 风险/成本 | 授权要点 |
| --- | --- | --- | --- |
| A. 内部美术 | 风格最统一、沟通成本低 | 需要招人或占用现有人手；约 6.5 人月 | 雇佣作品，著作权归项目 |
| B. 外包（工作室/自由职业者，按定义计价） | 可并行、快 | 需要签合同写明著作权转让与原创保证；按 P0→P4 分批验收 | 合同必须含：原创声明、禁止使用原版素材、著作权转让、源文件交付 |
| C. AI 3D 生成 + 人工清理 | 初稿快、成本低 | 输出需大量清理才能满足圣经；风格一致性需要统一的原创概念图驱动 | 见下表；**只能上传自有原创的概念图**，不得上传原版截图 |

AI 3D 工具当前条款（2026-12-24 网页核对；条款随时可能变，下单前必须再核对，并把核对结果写进 provenance）：

| 工具 | 免费版 | 付费版 | 公开价格（核对时） | 来源 |
| --- | --- | --- | --- | --- |
| Meshy | 生成物按 **CC BY 4.0** 授权：可商用但必须署名“Model created with Meshy – CC BY 4.0 License” | 资产私有、归用户所有，可不署名 | Pro $20/月（按年 $12/月） | [Meshy 商用说明](https://help.meshy.ai/en/articles/16102098-can-i-use-meshy-assets-commercially)、[价格](https://www.meshy.ai/pricing) |
| Tripo | Tripo 保留免费用户输入与输出的全部权利（ToS 5.2.1），**不可商用** | 用户拥有输出的全部权利，可商用（ToS 5.2.2），且不用于训练 | Pro $20/月（按年计费 $240/年） | [Tripo 商用说明](https://www.tripo3d.ai/help/privacy-policy/how-to-use-tripo-models-commercially)、[价格](https://www.tripo3d.ai/pricing) |
| Hyper3D Rodin（Deemos） | 第三方汇总称免费输出仅限个人非商用（官方“Copyright License”页这次没能抓取到，必须到官方页核对） | 价格页显示付费档含 “Commercial license included” | Creator $30/月（$280/年）、Business $120/月 | [价格](https://hyper3d.ai/pricing)、[官方法律中心](https://hyper3d.ai/legal)、[价格说明](https://hyper3d.ai/blog/how-much-do-hyper3d-plans-cost)、[第三方条款汇总（非官方）](https://rodin3ds.com/terms/) |

共同注意：三家都声明上传的参考图如果侵犯他人版权（如游戏原画、商标角色），即使付费也可能不能商用——所以输入只能是我们自己画的原创概念图；生成时的套餐决定授权，免费期生成的模型不要拿来交付；部分司法辖区对纯 AI 生成内容的著作权保护尚不明确，建议所有 AI 初稿都经过实质性人工修改，并在 provenance 记录。

## 8. 仓库体积（量产前必须解决）

- 本次提交后仓库跟踪文件约 100 MiB（含两套示范图集约 7 MiB），已到项目自设的 100 MiB 软上限（`validate_art.py` 的 REPO_LIMIT_MIB）。GitHub 的硬限制是单文件 100 MB、仓库建议 1 GB 以内，所以目前不会被拒收，但二进制图集每次重烘都会让历史永久变大、克隆变慢。
- 36 个定义的正式图集按规格单预算合计约 108 MiB；正式母版（带贴图的 .blend）每个通常 10–100 MB。
- 结论：**正式美术量产前应该换存储方式**，可选：Git LFS 跟踪 `Assets/Art/Units/**/*.png` 与 `art/masters/**/*.blend`（GitHub LFS 有存储/流量配额，超出要付费）；或母版放独立美术仓库/网盘，主仓库只放烘焙图集；或降低单帧尺寸/动画帧数（会牺牲清晰度）。这一项涉及成本，需要产品负责人决定。

## 9. 当前已具备的前置条件（2026-12-24）

- [x] 美术方向拍板并写入视觉契约（取代 12-20 的科幻化记录）
- [x] 美术圣经、36 份规格单、母版模板、36 个灰模母版生成器（2 个入库示范）
- [x] 母版 → 图集 → Unity 一键管线（确定性），交付校验 + 审计接入，来源登记 schema 与全量条目
- [x] 端到端示范：灰熊坦克 + 盟军发电厂，从灰模母版烘焙进游戏并通过 `./ci.sh --fast`
- [ ] 选定生产方与预算（需要你决定）
- [ ] 仓库存储方式（LFS / 独立仓库，需要你决定）
- [ ] 每批次的美术签收（需要你）
- [ ] 运行时按状态切换动画、读取挂点（程序任务，已排进 phase-2-art）
