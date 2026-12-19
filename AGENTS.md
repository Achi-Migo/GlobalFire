# GlobalFire P1.5

仅在 GlobalFire 工程工作。按 harness/tasks.json 的 id 和独占范围领取任务；会话板 list/get/claim 后才编辑，交接写 harness/handoffs/ID.md（变更、验证、接口、风险），Lead 检查并标记完成。Lead 单写持久清单、共享契约、场景、项目配置，独占 Unity、CI、构建与网络运行；勿杀其他进程、删锁、提交、覆盖并发修改或存储凭据。新资源 .meta 属同一模块。只读其他模块；缺接口联系 Lead。检查当前技能与工具目录，按任务使用匹配工具。写前先读，文件查找 glob，内容 grep/read。无 Git，按摘要对比改动。

表现只读 PresentationFrame（纯值视图），主线程处理 Unity / HUD / 输入，不让美术随机消耗模拟 RNG，不更改地图、经济、AI 或协议。统一风格：原创低多边形战术桌游；灰绿地面、暖沙道路、石墨蓝黑面板、象牙文字、琥珀强调，蓝红队色；中文简明。场景特写优先。所有表现类在 GlobalFire.Presentation，UI 继续 GlobalFire.UI。Unity 2022.3 C#9，URP，避免额外包。

从工程根执行 python3 -m tools.harness doctor / tasks / check / baseline / diff / test / build / net / capture / verify / report。证据放 Reports/harness/<run-id>/。原始测试 111+5，必须保留；验收分别记录实际运行、静态检查、未测试。详见持久任务与交接。