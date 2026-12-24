# GlobalFire 自动驾驶阻塞记录（BLOCKERS）

> 以下情况必须如实记录，**不得编造“已测试通过”**：
> 1. 任务连续失败超过 3 次 → 任务标 `blocked`，记录复现命令与完整报错，回滚未提交改动后继续下一个无依赖任务。
> 2. 需要人工操作：缺少 Unity 2022.3.62f1c1 或许可证、无 Git 推送权限、外部素材授权不明、主观美术/手感拍板、真实硬件 60 FPS 验证。
> 3. `requires_unity: true` 的任务在没有 Unity 的环境中不能标 `done`；`manual_gate` 非空的任务在人工确认前不能最终标 `done`。

## 当前阻塞

| 任务 | 类型 | 状态 | 记录时间 (IST) |
| --- | --- | --- | --- |
| — | — | 暂无 | — |

类型取值：`unity_missing` / `license` / `push_permission` / `asset_license` / `manual_art_signoff` / `hardware_perf` / `test_failure_after_3_retries` / `other`

---

## 记录模板（每个阻塞复制一节）

### GF-P1-XX · <任务标题>

- 类型：<unity_missing / ...>
- 记录时间：YYYY-MM-DD HH:MM IST
- 任务状态：blocked（或 pending，等待人工）
- 阻塞原因：<简述>
- 复现命令：

  ```bash
  <实际执行的命令>
  ```

- 完整报错：

  ```text
  <原样粘贴输出，不删改>
  ```

- 已尝试次数：<n> / 3
- 需要的人工操作：<例如：安装并激活 Unity 2022.3.62f1c1 后重新运行 ./ci.sh --fast>
- 解除后处理：<重新执行哪些验收命令>
