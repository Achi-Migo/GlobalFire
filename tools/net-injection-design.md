# 网络条件注入最小版设计（net-injection）

> 状态：纯设计文档，不改代码。2026-12-21。
> 目标：在双进程云端联机验收（`tools/net_check.py`）基础上，最小化注入
> 延迟/丢包/乱序三类网络条件，验证确定性内核与指令链路在恶劣网络下的
> 正确性（不分叉、不丢指令、late 可控）。

## 1. 现有链路盘点（注入点选型的依据）

```
Client 输入 → PlayerController/HUD → BattleView.Submit
  → GameBootstrap.SubmitIntent → CommandRelay.SendCommand
  → [Rpc] RpcSubmit（All → StateAuthority，Fusion 传输）
Host 主线程 → NetworkMatchBridge.ProcessHostInbox
  → CommandValidator.Validate → cmd.Tick = tick + ApplyDelayTicks(40)
  → CommandRelay.Broadcast → [Rpc] RpcBroadcast（StateAuthority → All）
两端逻辑线程 → NetworkMatchBridge.PumpCommands
  → CommandScheduler（盖章 tick 到期才执行）→ CommandExecutor → GameWorld
  → NET_CMD_APPLIED 日志（net_check.py 的判定锚点）
```

关键事实：
- `CommandScheduler.ApplyDelayTicks = 40`（4 秒模拟时间）已覆盖实测约 30 tick
  的两端到达差——**盖章机制本身就是抗延迟/乱序的**，注入的主要风险是
  「超过缓冲窗」与「丢包导致指令永不到达」。
- `RpcSubmit` 不信任客户端自报 PlayerId（以 Fusion `RpcInfo.Source` 为准），
  注入层不得伪造身份。
- `net_check.py` 的硬断言：每端 `NET_CMD_APPLIED` 合计 = 10（movetest）/14
  （mixed），且 Host/Client 的 tick 分布必须一致；`rejected/late` 必须为 0。
  注入丢包后这些断言要按注入参数放宽或换判定口径（见 §5）。
- `MOVE_PROBE` 已是一条独立的「注入→观测」链路（`-gfmovetest`），其
  `MOVE_PROBE offset/residual/frames` 度量的是表现层收敛，不是网络注入。

## 2. 注入点候选对比

### 候选 A：SendCommand 前置桩（应用层，推荐首选）

位置：`CommandRelay.SendCommand` 入口（或 `GameBootstrap.SubmitIntent`
联机分支）之前包一层 `NetConditionInjector`。

- 做法：指令不立即 `RpcSubmit`，而是进一个本地延迟队列；注入器按参数
  决定「延迟 N ms 后转发 / 直接丢弃 / 乱序重排后转发」。
- 优点：
  - 零 Photon 依赖，可在 EditMode 单测（与 `CommandScheduler` 测试同构）；
  - 只影响「本端发出」的指令，语义清晰：测的是「玩家指令上行链路」的耐受性；
  - 不触碰 Fusion 序列化/weaver，风险最低。
- 缺点：
  - 只覆盖上行（Client→Host）与 Host 本地回环，覆盖不了下行
    （Host→Client 的 RpcBroadcast）；
  - 延迟在应用层排队，不经过真实传输栈，测不出 Fusion 层重传/拥塞行为。

### 候选 B：Fusion 传输层模拟（传输层，二期）

位置：Fusion `NetworkRunner` 的传输配置或自定义 `INetworkSimulation`/
`ConnectionSettings` 扩展（Photon Fusion 2.1.4 支持 `SimulationSettings`
注入点，具体 API 以 `Assets/Photon/Fusion/Assemblies/Fusion.Runtime.dll`
实际导出为准，落地前需 spike 验证）。

- 做法：在 Runner 启动参数里挂模拟层，对出入站包做延迟/丢包/重复/乱序。
- 优点：覆盖全双工链路，最接近真实弱网；能测 Fusion 自身重传与
  tick 同步在丢包下的表现。
- 缺点：
  - Fusion 内部 API 面大，2.1.4 的注入钩子需要验证（可能是
    `NetworkRunner.Initialize` 前的 `SimulationSettings`，也可能要
    自定义 `ITransport` 包装）；
  - 丢包会连带影响心跳/场景同步，`net_check.py` 的 READY 判定
    （`[Photon] 已进入对局`）可能超时，需要加大 `--timeout` 与放宽判定；
  - 实现成本远高于候选 A。

### 结论

**最小版 = 候选 A**（应用层前置桩），二期再评估候选 B。理由：任务要求
「最小改动点」，且确定性内核的验证目标（不分叉、late 可控）在应用层
注入下即可达成；传输层注入留给真实弱网专项。

## 3. 参数化设计（候选 A）

新增 `Assets/Scripts/Net/NetConditionInjector.cs`（仅 `-gfnetinject` 启动
参数或环境变量激活，默认零开销直通）：

```
GF_NET_INJECT="delay_ms=120,jitter_ms=40,loss_pct=5,reorder_pct=2,dup_pct=0,seed=20261221"
```

| 参数 | 类型 | 语义 | 默认 |
|---|---|---|---|
| `delay_ms` | int | 固定上行延迟（指令在注入队列停留） | 0 |
| `jitter_ms` | int | 延迟抖动幅度（0..jitter 均匀分布） | 0 |
| `loss_pct` | int | 丢包率 0-100，命中即丢弃并记日志 | 0 |
| `reorder_pct` | int | 乱序率：与下一条指令交换概率 0-100 | 0 |
| `dup_pct` | int | 重复率：复制上一条指令再发的概率 0-100 | 0 |
| `seed` | ulong | 注入 RNG 种子（**独立于玩法 DeterministicRandom**） | 固定值 |

实现要点：
- 注入 RNG 用 `System.Random`（或自实现 xorshift），**严禁**复用
  `DeterministicRandom`/`GameWorld.ServerRng`——注入是表现/传输层 Concern，
  进玩法 RNG 会破坏确定性红线。
- 指令仍走原 `RpcSubmit` 路径，注入器只决定「何时发/发不发/发几遍」。
- 每条被注入的指令打日志 `NET_INJECT kind=... action=delay|drop|reorder|dup
  ms=... seq=...`，供 net_check.py 对账。
- Host 本地回环指令（HostMode=SourceIsHostPlayer）同样过注入器，保证
  双端视角对称。

## 4. 与确定性内核的兼容性断言方案

注入不改变「两端由同一逻辑帧、同一顺序执行同一指令」的不变量，断言分三层：

1. **世界校验和（已有）**：`WorldChecksum.Compute` 双端一致
   （`WorldChecksumTests` 已覆盖同种子同输入；联机版靠 net_check 的
   tick 分布一致间接保证）。注入后追加：对局结束时双端各跑一次校验和
   比对（需在 `-gfnetinject` 模式下输出 `NET_CHECKSUM host=... client=...`）。
2. **指令对账（扩展 net_check）**：
   - 发出数 = 注入器 `NET_INJECT action!=drop` 计数 + 丢弃数 = 原始发出数；
   - Host `NET_HOST_ACCEPT accepted` = 两端 `NET_CMD_APPLIED applied` 之和
     （丢包除外：applied 合计 = accepted − 丢失数，丢失数由注入日志给出）；
   - `late` 允许 >0 但必须 < 注入延迟折算的 tick 数上限
     （`delay_ms + jitter_ms` / 100ms × 安全系数 2），超过即 FAIL——
     这是「缓冲窗（ApplyDelayTicks=40）是否够用」的直接度量。
3. **乱序/重复耐受**：
   - 乱序：同一 tick 内指令顺序由注入器决定，但 `CommandScheduler` 按
     入队顺序执行且盖章 tick 相同 → 断言「执行顺序 = Host 广播顺序」
     （RpcBroadcast 单通道保序，Fusion 保证）；
   - 重复：重复指令被 `CommandValidator`/`CommandExecutor` 幂等消化
     （如 Train 扣资源第二次应失败或重复训练被 UnitCap 挡住），
     断言 `rejected` 增加但 `applied` 不产生双重效果（校验和不变）。

## 5. net_check.py 调用方式扩展

```
python3 tools/net_check.py --inject "delay_ms=120,jitter_ms=40,loss_pct=5"
python3 tools/net_check.py --inject "delay_ms=300" --timeout 240   # 大延迟需更长超时
```

改动点（最小）：
- `run()` 里给两个子进程 env 注入 `GF_NET_INJECT=<args.inject>`；
- `check()` 增加注入模式分支：
  - 解析 `NET_INJECT` 日志行统计 drop/dup/reorder；
  - `expected` 从固定 10/14 改为 `accepted − dropped`（两端各自对账）；
  - `late` 断言从 `==0` 放宽为 `<= ceil((delay+jitter)/100)*2 + 2`；
  - Host/Client tick 分布一致性断言保留（这是确定性核心，不放宽）；
- 新增 `--inject-report` 输出注入统计 JSON（drop 率实测 vs 设定、
  late 峰值），写 `Reports/net-inject-<ts>.json`，语义同 perf.baseline
  软门禁：首跑记录，超实测基线 ×2 警告。

## 6. 落地顺序（最小版 → 完整版）

1. **M1（本次设计对应）**：`NetConditionInjector` + 环境变量激活 +
   `NET_INJECT` 日志；net_check `--inject` 透传与对账放宽。预计改动
   3 个文件（新增 1、修改 2），不动 Photon/Fusion。
2. **M2**：校验和双端比对日志 `NET_CHECKSUM`，注入模式下 net_check
   增加校验和一致断言。
3. **M3（二期评估）**：Fusion 传输层注入 spike（候选 B），覆盖下行链路；
   若 2.1.4 无可用钩子则放弃，维持应用层方案 + 真实弱网人工专项。

## 7. 风险与边界

- 注入丢包若发生在 `RpcBroadcast` 之后（Host→Client），候选 A 覆盖不到
  ——这是已知边界，M3 解决；最小版文档化该限制。
- `loss_pct` 过高（>30%）会使 `net_check` 的 READY/超时判定失效，
  注入模式建议 loss ≤ 10%、delay ≤ 500ms。
- 注入器必须在 `BattleView.Reset()`/对局重启时清空队列，避免跨局串指令。
- 不引入任何新第三方依赖；不改 `CommandScheduler`/`CommandExecutor`/
  `GameWorld`（确定性内核零接触）。