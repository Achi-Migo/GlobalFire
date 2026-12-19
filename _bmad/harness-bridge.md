# GlobalFire BMAD × Harness 协同约束

1. **权威任务板**：`harness/tasks.json` 为唯一依赖与独占写入范围（writeScopes）清单，BMAD Story 必须绑定对应任务 ID（V10/V11/V12/V14/Q10/I20/R21）。
2. **表现层隔离**：所有表现类归属 `GlobalFire.Presentation`（UI 归属 `GlobalFire.UI`），严格只读 `PresentationFrame`，禁止修改模拟 RNG、地图逻辑、经济、AI 或网络协议。
3. **风格规范**：原创低多边形战术桌游（灰绿地面、暖沙道路、石墨蓝黑面板、象牙文字、琥珀强调、蓝红队色、中文简明）。
4. **交付物映射**：BMAD 故事验收后，同步在 `harness/handoffs/<ID>.md` 落盘交接记录，并执行 `python3 -m tools.harness check` 验证。
