# GlobalFire BMAD × Harness 协同约束

1. **权威任务板**：`harness/tasks.json` 为唯一依赖与独占写入范围（writeScopes）清单，BMAD Story 必须绑定对应任务 ID（P1.5：`V10`–`R21`；P5 视觉防漂移重制：`A00`–`A06`）。
2. **表现层隔离**：所有表现类归属 `GlobalFire.Presentation`（UI 归属 `GlobalFire.UI`），严格只读 `PresentationFrame`，禁止修改模拟 RNG、地图逻辑、经济、AI 或网络协议。
3. **视觉与 UI 防漂移铁律（2026-12-19 CEO 终版锁定，由 `harness/visual-contract.json` 与 `tools/harness/visual_gate.py` 强制门禁）**：
   - **作战单位 100% 不可替换原版轮廓**：地图、地表、天气、水面、光影与爆炸弹道特效可按《红警HBK08》2026 年 7–8 月 AI 渲染封面级写实水准全面升级；但**所有作战单位与标志建筑必须 1:1 锁定老版《红警 2 / 共和国之辉》经典轮廓与核心结构件**，只做“2D/老画质 → 2.5D 高清写实 PBR 重置”，**严禁替换单位造型、引入科幻机甲/陌生水晶塔或塑料手游质感**。
   - **禁止整图盲抽，强制先单兵对照验货**：必须按 `A01 → A02（原版 vs 1:1 高清重置并排对比 + CEO 签收）→ A03/A04/A06` 推进，任何未持 `sideBySideEvidence` 的单位严禁标记为验收通过或进入终版替换。
   - **CEO 终版拍板组合（2026-12-19 正式签收 A02）**：
     - **战场画面、单位与攻击特效（方案 A）**：明快午后日光次时代 2.5D 写实 PBR（老红警原版单位 1:1 高清重置 + 碧蓝海面/清晰日光阴影 + 锐利白青光棱束、金色炮口冲击波环、弧线导弹白烟；HBK08 暴风雨保留作可选恶劣天气地图预设）。
     - **UI 布局与材质（原版红警 2 经典高清保形右侧边栏）**：与老版红警 2 右侧指挥边栏基本保持一致、仅做清晰度提升与微优化——拉丝银灰钢甲立体倒角外框 + 深海蓝电光细边资金栏/方形雷达 + 经典金属快捷按键 + 左侧竖向绿→黄→红分段电力条 + 4 蓝光分类页签 + 2 列高清晰建造格（Unity 代码渲染纯中文带描边阴影零乱码，低画质集显 1080p 60FPS 为性能底线）。
   - **项目内固化 SHA-256 视觉母本**：
     - 机器契约：`harness/visual-contract.json`
     - 老红警原版单位锚点：`harness/visual-anchors/ra2_originals/`
     - CEO 签收方案 A 画面/单位/特效锚点：`harness/visual-anchors/approved_slices/`
     - CEO 签收经典红警 2 高清右侧边栏 UI 锚点：`harness/visual-anchors/ui_sidebar/classic_ra2_hd_sidebar_reference.jpg`
     - 可选暴风雨天气预设参考：`harness/visual-anchors/hbk08_atmosphere/`
4. **交付物映射**：BMAD 故事验收后，同步在 `harness/handoffs/<ID>.md` 落盘交接记录，并执行 `python3 -m tools.harness check && python3 -m tools.harness visual-check && python3 -m tools.harness selftest` 验证。
