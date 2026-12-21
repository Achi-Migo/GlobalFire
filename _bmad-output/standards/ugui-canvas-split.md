# UGUI Canvas 拆分与侧边栏动静分区规范

> 适用：GlobalFire（Unity 2022.3.62f1 / UGUI）。
> 视觉与 UI 风格权威来源：`harness/visual-contract.json`（v3.0-commercial-hd2d，`uiContract` 节）与
> `harness/visual-anchors/ui_sidebar/` 参考图；本文只规定**工程实现**层面的 Canvas 组织，不改变视觉结论。
> 日期：2026-12-21

## 1. 目标与原则

右侧指挥边栏（`uiContract.layout = right-vertical-classic-ra2-hd-sidebar`）是同屏常驻、高频刷新的区域：
资金/电力/兵力读数每 tick 变化，建造格随选中阵营与资源状态换图标换态。若整棵 UI 树挂在同一个 Canvas 下，
任何一个 `Graphic` 的 `SetDirty`（顶点重建、遮罩剔除重算）都会波及全树 Rebuild，造成整帧 UI 卡顿与
Draw call 暴涨。

核心原则（与 AGENTS.md「逻辑/表现分层」「表现层只读 `PresentationFrame`」一致）：

1. **动静分区**：按"变化频率"而非"视觉邻近"拆 Canvas。
2. **只读边界**：UI 层（`GlobalFire.UI`）只允许读 `PresentationFrame` 与只读配置 `DataManager`，
   禁止持活动 `GameWorld`、禁止触发模拟 RNG——Canvas 拆分不得成为绕开该红线的后门。
3. **可视契约优先**：任何拆分不得改变 `visual-contract.json` 锁定的版式、配色、区域构成
   （`requiredRegions` 六区必须齐备且位置不变）；golden 画面门禁（`tools/harness/golden`）是最终裁判。

## 2. 侧边栏动/静分区规范

按 `uiContract.requiredRegions` 与变化频率划分：

| 分区 | 内容 | 变化频率 | Canvas 归属 | 说明 |
| --- | --- | --- | --- | --- |
| 静区 A：金属外框与底图 | 拉丝银灰钢板外框、倒角、深海蓝底 | 几乎不变 | **Static Canvas**（`Canvas` 组件 `Static` 勾选或独立低频 Canvas） | 九宫格/切片贴图，一次构建长期复用 |
| 静区 B：分类页签与快捷按键底图 | 4 蓝光页签、金属按键造型 | 仅点击/选中态切换 | **Semi-Static Canvas** | 交互态变化才 Rebuild；建议用独立子 Canvas 隔离选中高亮 |
| 动区 C：读数与状态 | 资金、电力分段条、兵力计数、雷达框内动态元素 | 每 tick / 高频事件 | **Dynamic Canvas**（独立子 Canvas，`Pixel Tight` 关闭，`ReplayDBuffer` 不需要） | 唯一允许高频 `SetDirty` 的区域 |
| 动区 D：建造格内容 | 2 列建造格图标、价格、冷却/可用态 | 资源变化、选中切换 | 与 C 同 Canvas 或独立 `BuildGrid Canvas` | 若冷却进度条逐帧变化，冷却条单独再拆一层 |

规则：

- 每个分区一个 `Canvas`（子物体挂 `Canvas` + `CanvasRenderer` 即可，不需要 `CanvasGroup` 除非要做整体淡入淡出）。
- **子 Canvas 只隔离 Rebuild，不隔离 Draw call 合批**：同分区材质/图集一致时仍可合批；跨分区不要混用图集。
- 动区文本一律用 `Text`/`TextMeshPro` 的脏标记最小化：只在值真正变化时赋值（先比较再写），
  禁止每帧无条件 `text = ...`。
- 电力分段条（`vertical_segmented_power_meter`）用 N 个独立 `Image` 的启用/换色表达档位，
  不要逐帧改顶点色；档位不变时不触碰。

## 3. Canvas 拆分规则

1. **数量上限**：整局 UI 的 Canvas 总数 ≤ 6（静区 A、半静区 B、动区 C、建造格 D、全屏弹窗/结算、调试覆盖层）。
   超过即视为过度拆分，合回。
2. **拆分判据**（满足其一才拆）：
   - 子树更新频率与父 Canvas 相差一个数量级以上；
   - 子树有独立遮罩/裁剪（`RectMask2D` / `Mask`）且重建波及面大；
   - 子树需要独立排序层（`SortingOrder`）或独立相机渲染目标（如雷达小窗）。
3. **禁止**：
   - 禁止把整个边栏挂到根 Canvas 后又"临时"给某个读数加 `Canvas`——必须按上表归区；
   - 禁止用 `Canvas.enabled = false` 当隐藏手段来省 Rebuild（会触发整树重建），用 `GameObject.SetActive` 或 alpha；
   - 禁止在 `Update` 里遍历重建 UI（应事件驱动：`EventBus`/`PresentationFrame` 变化 → 定点更新）。
4. **Raycast**：动区 Canvas 的 `GraphicRaycaster` 只挂必要区域；静区底图 `Raycast Target` 全关。
5. **缩放**：边栏宽度比例受 `uiContract.sidebarWidthRatio = [0.15, 0.18]` 约束；
   缩放用 `CanvasScaler`（`ScaleWithScreenSize`，参考分辨率 1920×1080），禁止运行时改 `RectTransform.sizeDelta` 硬缩放。

## 4. Rebuild 预算

官方 uGUI Profiler 要点（摘要自 Unity 2022.3 手册）：

- 参考页：*UI 和 UI Details Profiler*（docs.unity3d.com/2022.3/Documentation/Manual/ProfilerUI.html）、
  *Unity UI* 手册（…/Manual/com.unity.ugui.html）、*Canvas* 组件页（…/Manual/class-Canvas.html）、
  Unity 官方 *Unity UI performance optimization tips*（unity.com/how-to/unity-ui-optimization-tips）。
- uGUI 的渲染成本集中在 **Batching**：UI 元素要收集进 batch 才能以尽量少的 draw call 绘制，
  而 batch 生成昂贵，因此只在必要时才重建（脏标记驱动）。
- **Rebuild 触发源**：`Graphic` 脏（文本/颜色/sprite/位置变化）、transform 变化、`CanvasScaler` 变化、
  遮罩变化、`LayoutRebuilder`（`VerticalLayoutGroup` 等）连锁；任何一个脏元素都会让它所在 Canvas
  的整批元素参与重算——这就是"改一个文本拖慢整屏 UI"的根因。
- Profiler 的 UI / UI Details 模块按 Canvas 列出 batch 数与耗时（`Self Batch Count`、`Draw Call` 等列），
  可定位哪个 Canvas/元素是重建热点；嵌套 Canvas 可隔离脏传播（官方 Canvas 文档明确支持 nested canvases）。
- 官方建议：减少脏 `Graphic` 数量、拆分 Canvas 隔离脏传播、避免嵌套 `Mask`、慎用 `Layout` 组件、
  高频更新元素单独成 Canvas。

本项目预算（逻辑层 60FPS = 16.7ms/帧，UI 只占表现层一小部分）：

| 指标 | 预算 | 测量方式 |
| --- | --- | --- |
| 边栏整树 rebuild（含读数刷新） | ≤ 2ms / 帧 | uGUI Profiler / `Canvas.SendWillRenderCanvases` 标记 |
| 动区 C 单独 rebuild | ≤ 0.8ms / 帧 | 同上，按 Canvas 分组 |
| UI Draw call（边栏 + 顶栏 + 雷达） | ≤ 40 | Profiler Batching 页 / `Canvas` 统计 |
| 每 tick 由读数变化触发的 `SetDirty` 次数 | ≤ 24（6 区 × 4 读数上限） | 代码评审 + Profiler |

超预算处理顺序：先查"无条件赋值"→ 再查 Layout 连锁 → 最后才考虑再拆 Canvas。

## 5. 与 visual-contract 的关系

- `harness/visual-contract.json` 是**视觉与版式**的唯一权威（区域构成、配色、参考图 SHA-256 锁定）。
  本文是**工程实现**规范：在不动视觉结论的前提下，规定这些区域如何组织成 Canvas。
- 任何 Canvas 重构的验收 = `./ci.sh` 全绿 + `python3 -m tools.harness visual-check` 通过 +
  golden 画面门禁（`tools/harness/golden verify`）无漂移。画面变了而契约没改 → 门禁会拦。
- 若重构确实需要调整版式（例如动区换布局），必须先改 `visual-contract.json` 并走 golden 重新锁定流程，
  再改 UI 代码；禁止"先改代码后补契约"。
- `uiContract.forbidGarbledSmallLabels = true`：动区文本更新不得引入小字号乱码路径
  （字体图集缺失时的 fallback 渲染也要过 golden 截图检查）。

## 6. 检查清单（评审用）

- [ ] 边栏六区（`requiredRegions`）齐备且与参考图版式一致
- [ ] 动/静分区按第 2 节表格归区，无跨区混挂
- [ ] Canvas 总数 ≤ 6，每个子 Canvas 能说出拆分判据
- [ ] 无 `Update` 内无条件 UI 赋值；读数先比较再写
- [ ] Rebuild 预算四项指标有 Profiler 证据（提交前自测一次）
- [ ] `visual-check` 与 golden 门禁通过

## 附录 A：运行时性能度量（AppTiming 替代方案）

Unity 官方 `AppTiming`（应用启动耗时度量）**没有面向 2022.3 的 UPM 包**
（`com.unity.performance.app-timing` / `com.unity.app-timing` 在 Unity registry 均不存在，
最新官方通道为 6000.x 的独立包，不兼容本工程）。本工程改用以下替代方案：

- **逻辑层基准**：`com.unity.test-framework.performance@3.0.3` 的 `[Test, Performance]` 约定
  （`Assets/Tests/EditMode/PerfBenchmarks.cs`），CI 全量模式采集，阈值门禁见 `ci.sh` 3.5 节。
- **引擎级耗时**：`UnityEngine.Profiling.ProfilerRecorder` API（2020.2+ 内置，无需包）：
  ```csharp
  using UnityEngine.Profiling;
  // 录制指定 ProfilerMarker / 自定义计数器，Editor 与 Player 均可用
  var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Canvas.RenderOverlays");
  // 采样：recorder.LastValue / Sum / Count / Min / Max
  ```
  自定义标记用 `ProfilerMarker` + `ProfilerMarker.AutoScope`，可在 CI 无头模式下以
  `-logFile` 日志或 `ProfilerDriver` 采集。
- **UI Rebuild 热点**：Profiler 的 UI / UI Details 模块（见第 4 节），或
  `Canvas.willRenderCanvases` 回调内手工计时作为兜底。
