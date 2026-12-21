# GlobalFire BMAD × Harness 协同约束

1. **权威任务板**：`harness/tasks.json` 为唯一依赖与独占写入范围（writeScopes）清单，BMAD Story 必须绑定对应任务 ID（P1.5：`V10`–`R21`；P5 视觉防漂移重制：`A00`–`A06`）。
2. **表现层隔离**：所有表现类归属 `GlobalFire.Presentation`（UI 归属 `GlobalFire.UI`），严格只读 `PresentationFrame`，禁止修改模拟 RNG、地图逻辑、经济、AI 或网络协议。
3. **视觉与 UI 防漂移铁律（2026-12-20 CEO 终版校准，由 `harness/visual-contract.json` v3.0 与 `tools/harness/visual_gate.py` 强制门禁）**：
   - **终局产品形态与商用焕新授权**：终局为 **2D 等距游戏 + 3D URP 光影/水体/粒子舞台**（不转全 3D 模型游戏）。经 CEO 2026-12-20 拍板，放开老版《红警 2》轮廓死锁限制，单位与建筑允许采用**全面商用焕新 · 炫酷发光重涂风**（现代/科幻化重构、高饱和金属与发光灯带）；同时必须严格保持统一 33–38° 等距视角、真实贴地投影与实时点光源火光交互，严禁退回损坏 RGBA 抠图或烘焙死黑阴影。
   - **样板间占位与阶段 2 合规重绘边界**：`upload/` 素材包重抠图仅作样板间内部效果验证占位，严禁直接进正式商用版；阶段 2 量产必须具备合规原创 8 方向与序列帧验收对照板并经 QA 与 CEO 确认。
   - **CEO 终版拍板组合（2026-12-20 校准）**：
     - **战场画面、光影与高燃演出**：以方案 A（明快午后日光海岸 + 碧蓝海面）为主基准，支持一键切 `storm_thunder` 暴雨雷暴强反光模式；样板间同步交付核心高燃三件套（炮火实时点光源照亮湿地与装甲 + 后坐力轻震屏 + 金色冲击波环/白青光棱束/弧线导弹浓烟）。
     - **UI 布局与材质（原版红警 2 经典高清保形右侧边栏）**：与老版红警 2 右侧指挥边栏基本保持一致、仅做清晰度提升与微优化——拉丝银灰钢甲立体倒角外框 + 深海蓝电光细边资金栏/方形雷达 + 经典金属快捷按键 + 左侧竖向绿→黄→红分段电力条 + 4 蓝光分类页签 + 2 列高清晰建造格（Unity 代码渲染纯中文带描边阴影零乱码，低画质集显 1080p 60FPS 为性能底线）。
   - **项目内固化 SHA-256 视觉母本**：
     - 机器契约：`harness/visual-contract.json`
     - 老红警原版单位锚点：`harness/visual-anchors/ra2_originals/`
     - CEO 签收方案 A 画面/单位/特效锚点：`harness/visual-anchors/approved_slices/`
     - CEO 签收经典红警 2 高清右侧边栏 UI 锚点：`harness/visual-anchors/ui_sidebar/classic_ra2_hd_sidebar_reference.jpg`
     - 可选暴风雨天气预设参考：`harness/visual-anchors/hbk08_atmosphere/`
4. **交付物映射**：BMAD 故事验收后，同步在 `harness/handoffs/<ID>.md` 落盘交接记录，并执行 `python3 -m tools.harness check && python3 -m tools.harness visual-check && python3 -m tools.harness selftest` 验证。
