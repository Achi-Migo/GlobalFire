# Photon Fusion 接入指引（GlobalFire）

本文记录把 Photon Fusion 2.1.4 接入本工程、跑通 **M1（2 玩家 × 10 单位 × 仅移动指令）**
过程中验证过的架构决策、踩坑与根因。所有结论均来自本地双进程实测，不是文档推测。

---

## 1. 基本事实

- SDK：Photon Fusion 2.1.4（build 2500），通过 `.unitypackage` 导入，非 UPM。
- 关键程序集：`Fusion.Runtime`（预编译 DLL，含 `NetworkObject`/`NetworkBehaviour`/Rpc 运行时）、
  `Fusion.Unity`（asmdef 包装）、`Unity.Fusion.CodeGen`（IL Weaver）、`Photon.Realtime`。
- Unity：2022.3.62f1，脚本运行时 Mono（MonoBleedingEdge 6.13），后端 Mono JIT。
- AppId 不入库：运行时从环境变量 `PHOTON_APP_ID` 或 `photon_appid.txt` 读取，
  注入到 `PhotonAppSettings.Global.AppSettings.AppIdFusion`（见 `PhotonTransport.InjectAppId`）。
- 免费档 20 CCU，双进程测试占用 2 CCU。

---

## 2. 网络架构：单指令中继 + 场景对象

### 2.1 为什么不每单位一个 NetworkObject

100 个单位各自带 `NetworkObject` 同步 Transform，带宽会爆炸。本工程只同步**指令**、
不同步 Transform：玩法随机数仍由 Host 权威生成，Client 只发意图。

- `CommandRelay : NetworkBehaviour` 是全局唯一的指令汇聚点。
- 任意端调 `SendCommand` → `[Rpc] RpcSubmit`（RpcTargets.StateAuthority）上报 Host；
  Host 主线程轻量校验后调 `[Rpc] RpcBroadcast`（RpcTargets.All）全网广播；
  两端逻辑线程在 `World.Step()` 前用 `PumpNetworkCommands` 把**同一批已确认指令**
  经 `CommandExecutor` 应用到各自的确定性 `GameWorld`（详见 2.3）。
- 被 Host 拒绝的指令不广播，两端都不会执行；玩法随机数仍由确定性模拟在两端各自生成。

### 2.2 为什么用「场景对象」而不是 runner.Spawn

`NetworkRunner.Spawn` 走 `NetworkObjectProviderDefault` → `runner.Prefabs.GetId(guid)`，
要求 prefab 已注册进 `NetworkPrefabTable`，动态 `new GameObject` 会报：

```
Prefab CommandRelay (Fusion.NetworkObject) has not been added to the PrefabTable.
```

本工程的 relay 是生命周期与对局一致的单例，不需要动态生成，因此直接作为
**场景对象**放进 `Main.unity`：

- `SceneBuilder` 经 `NetworkSceneFactory.CreateCommandRelay` 在场景里建
  `NetworkObject + CommandRelay`。
- Runner 用当前活动场景 `SceneRef.FromIndex(activeScene.buildIndex)` 启动，
  `NetworkSceneManagerDefault.FindSceneToTakeOver` 接管已加载场景（不重载、不重启 Bootstrap），
  并由 `RegisterSceneObjects` 自动注册，**完全绕过 PrefabTable**。
- Host 端该对象 `HasStateAuthority=true`（玩家 0），Client 端是 proxy（玩家 1）。

> 工厂 `NetworkSceneFactory` 放在主程序集 GlobalFire 里，是因为 Editor asmdef
> 对预编译 DLL 的引用不传递，Editor 直接 `AddComponent<NetworkObject>()` 会报
> CS0234/CS0012。所有 Fusion 类型接触点收敛到主程序集。

### 2.3 权威校验 + 全网广播的双队列模型（Move/Train/Build 统一）

两端各跑一份**确定性** `GameWorld`（同种子、同输入序列结果一致）。要让两端收敛，
关键是让它们执行**完全相同的已确认指令序列**。`CommandRelay` 用两个队列实现：

| 队列 | 谁写 | 谁读 | 用途 |
|---|---|---|---|
| `_inbox` | 各端 RpcSubmit（Host 端回调） | Host 主线程 | 待权威校验的原始指令 |
| `_confirmed` | RpcBroadcast（全网回调） | 两端逻辑线程 | 已确认、确定性执行的指令 |

数据流（Move/Train/Build/Card 全走同一条）：

```
玩家输入(任一端)
  → SendCommand → RpcSubmit [RpcSources.All, RpcTargets.StateAuthority]
       Host 端按 RpcInfo.Source 重映射权威 PlayerId，入 _inbox
  → Host 主线程 ProcessHostInbox：CommandValidator 轻量校验（玩家号/越界/超频/未来tick）
       通过 → RpcBroadcast [RpcSources.StateAuthority, RpcTargets.All] 广播全网
       拒绝 → 不广播（两端都不执行）
  → 两端 RpcBroadcast 回调入 _confirmed
  → 两端逻辑线程 PumpNetworkCommands → DrainConfirmed → CommandExecutor.Execute
       资源门 TrySpend / UnitCap / Move 越权保护在此确定性兜底
```

要点：

- **Host 是唯一校验入口和单一事实来源**；Client 绝不直接改本地世界。
- **Host 自己的指令也走 RpcSubmit 本地回调再广播**，保证两端走同一条代码路径、
  同一序列，而不是 Host 特判直改（早期 M1 只有 Host 应用指令，Client 世界会分叉）。
- 硬门（资源/UnitCap/越权）放在两端都跑的 `CommandExecutor`，确定性判定；
  Host 主线程的 `CommandValidator` 只做无状态轻校验，避免主线程跨线程碰 `GameWorld`。
- 线程分工：Rpc 回调在 Fusion 线程写队列（`_queueLock` 串行化）；Host 校验与 Rpc
  发送在 Unity 主线程（Fusion Rpc 不能跨线程发）；逻辑线程只读 `_confirmed`。
- 主线程校验需要权威 tick 时，读逻辑线程每步发布的 `volatile _netTickSnapshot`，
  不直接跨线程访问 `World`。

输入层（`PlayerController` 右键移动、`HudRenderer` 造兵按钮）在联机时一律只
`relay.SendCommand(...)`，单机才直接调 `World`；选中单位按本地玩家号
`relay.LocalPlayerId` 过滤，不再硬编码玩家 0。

---

## 3. IL Weaver 织入

带 `[Networked]`/`[Rpc]` 的程序集必须被 Fusion 的 IL post-processor
（`Fusion.CodeGen.ILWeaverBindings`）织入，否则运行时抛：

```
Type GlobalFire.Net.CommandRelay has not been weaved.
Has the assembly GlobalFire been added to NetworkProjectConfig?
```

### 3.1 配置

`Assets/Photon/Fusion/Resources/NetworkProjectConfig.fusion` 的 `AssembliesToWeave`
必须包含本工程程序集名：

```json
"AssembliesToWeave": ["Assembly-CSharp", "Assembly-CSharp-firstpass", "GlobalFire"]
```

### 3.2 坑：改了配置但增量编译不重新织入

仅把程序集名加进配置，Unity 增量编译可能不重跑 post-processor，
`GlobalFire.dll` 里没有任何织入标记。**清掉 Bee 构建缓存强制全量织入**：

```bash
rm -rf Library/Bee Library/ScriptAssemblies
# 然后正常触发一次 Unity 编译
```

验证织入是否真的发生（标记在 #Strings 堆，ASCII 可查）：

```bash
strings Library/ScriptAssemblies/GlobalFire.dll | grep -c NetworkAssemblyWeaved   # 应为 1
strings Library/ScriptAssemblies/GlobalFire.dll | grep -c WeavedInvoker           # Rpc 织入，应为 1
```

---

## 4. 核心坑：InternalsVisibleTo 授权（自定义 asmdef 专属）

这是接入中最深的一个坑，表现为织入成功、连接成功，但 Client 一发 Rpc 就抛：

```
MethodAccessException: Method `Fusion.NetworkBehaviourUtils.CheckInvokeRpc(
  Fusion.NetworkBehaviour)' is inaccessible from method `GlobalFire.Net.CommandRelay.RpcSubmit(...)'
```

### 4.1 根因

Weaver 给 `[Rpc]` 方法的调用点织入了对 `Fusion.Runtime` 内部
`NetworkBehaviourUtils.CheckInvokeRpc`（internal）的调用。`Fusion.Runtime.dll`
用 `InternalsVisibleTo` 只授权了 Fusion 自有程序集：

```
Fusion.Unity.Tests, Fusion.Unity.Editor, Unity.Fusion.CodeGen,
Fusion.Addons.Inspector.Editor, Fusion.Plugin, Fusion.Json, Fusion.Runtime.Tests
```

官方示例的游戏代码全部落在默认 `Assembly-CSharp`（Fusion 对默认程序集另有处理），
而本工程用了自定义 asmdef `GlobalFire`，不在授权名单内，JIT 访问检查失败。

### 4.2 为什么 IgnoresAccessChecksTo 行不通

社区常见做法是声明
`[assembly: IgnoresAccessChecksTo("Fusion.Runtime")]`。实测 **Unity 2022.3 的
Mono 6.13 JIT 不识别用户程序集上的该特性**（native runtime 无对应处理；
`unityjit-linux/System.Core.dll` 里出现的相关符号属于 DispatchProxy 基础设施，
不是全局访问检查器）。特性写进元数据后运行时照样抛 MethodAccessException。

### 4.3 解决：给 Fusion.Runtime.dll 注入 IVT

用标准 CLR 机制，直接给 `Fusion.Runtime.dll` 追加一条
`InternalsVisibleTo("GlobalFire")`。工程内已做成幂等、带完整性守卫的工具链：

```
tools/ivt/
├── PatchIvt.cs                      # Mono.Cecil 注入器源码（入库）
├── patch_fusion_ivt.sh              # 一键幂等脚本
└── backup/Fusion.Runtime.dll.2.1.4.orig   # 原始 DLL 备份
```

手动执行：

```bash
./tools/ivt/patch_fusion_ivt.sh
```

- 脚本自动定位 Unity 自带的 Mono + Mono.Cecil，写临时文件→校验类型完整与 IVT 存在
  →原子替换，失败自动回滚，**绝不原地写**（原地写遇文件句柄占用会把 DLL 截成 0 字节）。
- 幂等：已含授权则跳过，CI 里可安全重复调用。
- `ci.sh` 在所有 Unity 编译前自动执行该步骤（标题「Fusion InternalsVisibleTo 授权检查」），
  所以 SDK 重新导入/升级覆盖 DLL 后会被自动修复。

验证：

```bash
monodis --customattr Assets/Photon/Fusion/Assemblies/Fusion.Runtime.dll | grep GlobalFire
# 应看到 InternalsVisibleToAttribute ... ["GlobalFire"]
```

> 两个 DLL 都无强名称（PublicKey 为空），IVT 只需程序集名，无需 PublicKey。

---

## 5. 玩家编号：游戏槽位与 Fusion PlayerRef 解耦

Fusion Host 的 `PlayerRef.AsIndex` 从 **1** 起（Host=1，加入的 Client=2），
而玩法逻辑用 0/1。两套编号不能混用：

- 槽位：`CommandRelay.Spawned` 里 `IsHost ? 0 : 1`，缓存到 `LocalPlayerId`。
- Rpc 发送者识别：不信任 Client 自报的 playerId，Host 在 `RpcSubmit` 里用
  Fusion 注入的 `RpcInfo info`（末尾 `RpcInfo info = default` 参数，weaver 自动填充），
  按 `info.Source` 映射到游戏槽位，防冒充。

---

## 6. 固定区域 FixedRegion（否则 GameNotFound）

早期只在日志里打印 region，没真正写进 AppSettings，导致两端各自走 Photon
最优区，区域漂移时 Client 找不到房间：

```
Photon.Realtime.OperationException: Game does not exist (ErrorCode: 32758)
StartGame Failed: ShutdownReason=GameNotFound
```

国际版 AppId **没有 `cn` 区**（硬编码 "cn" 会被忽略）。修复：

- `PhotonConfig.Region` 默认改为有效区码 `asia`（新加坡，国内延迟友好），
  可用环境变量 `PHOTON_REGION` 覆盖，设 `best` 走最优区。
- `PhotonTransport.InjectAppId` 里真正赋值：
  `settings.AppSettings.FixedRegion = (region=="best") ? null : region;`
- Host/Client 必须同区，才能在同一云区发现房间。

---

## 7. 网络就绪门控（时序坑）

本地模拟默认 ~12x 加速，一局约 9 秒打完；而 Photon 云连接 + relay 注册要更久。
若不门控，模拟会在 relay 生成前结束，逻辑线程永远看到 `CommandRelay.Instance == null`。

`GameBootstrap` 逻辑线程在推进 `World.Step()` 前先过 `NetworkReady()`：

- Host：relay 激活 **且** `ConnectedPlayers >= 2`（等 Client 到齐）。
- Client：relay 激活即可。
- 门控开启时置静态 `NetworkGateOpen=true`，自检组件在这一帧一次性发指令
  （此刻双方单位远隔、未接战，能稳定凑齐 10 个存活单位）。

`ConnectedPlayers` 由 `CommandRelay.FixedUpdateNetwork` 在 Fusion 线程遍历
`Runner.ActivePlayers` 统计，写入 `volatile` 字段供逻辑线程读。

---

## 8. 跨线程模型

- Rpc 回调在 Fusion 网络线程写 `CommandRelay._inbox`；逻辑线程 `DrainInbox` 读。
  所有 inbox 访问用 `_inboxLock` 串行化。
- 逻辑线程**不直接访问 Fusion 对象**（`HasStateAuthority`/`ActivePlayers` 等非线程安全，
  跨线程读可能取到默认值）。需要的值在主线程/Fusion 线程缓存成普通字段或
  `volatile`（`IsHost`、`_instance`、`_connectedPlayers`）。
- 静态实例 `CommandRelay._instance` 用 `volatile`，保证逻辑线程能看到主线程 Spawned 的赋值。

---

## 9. 命令行保留字

`-host` / `-client` 是 Unity/Fusion Multi-Peer 的内置保留参数，直接用会被引擎拦截
（报 `-client option returns at least 2 parameters : <slave_index> <server_ip:server_port>`），
自定义参数根本不生效。本工程联机参数统一加 `gf` 前缀：

| 作用 | 参数 |
|---|---|
| 以 Host 启动 | `-gfhost` |
| 以 Client 启动 | `-gfclient` |
| 启用 Rpc 端到端自检 | `-gfrpctest` |

---

## 10. M1 端到端验收

双进程连真实 Photon 云（非本地假传输）。脚本 `/tmp/m1_test.sh` 等价于：

```bash
export PHOTON_APP_ID=<你的 AppId>
# Host（AutoPlay=true，逻辑线程运行）
./Build/Linux/GlobalFire.x86_64 -gfhost -gfrpctest -logFile /tmp/host.log &
sleep 18
# Client
./Build/Linux/GlobalFire.x86_64 -gfclient -gfrpctest -logFile /tmp/client.log &
```

通过判据（host 日志 / `runtime_trace.host.log`）：

```
[Photon] AppId 已注入 ... fixedRegion=asia
[Fusion] [Host] [Session] Joined Session=GlobalFireMatch ... Region=asia, Actor=1
[Relay] 就绪 gamePlayer=0 isHost=True authority=True
[Fusion] [Client] [Session] Joined Session ... PlayerCount=2      # 两端同房
NET_GATE_OPEN mode=Host players=2                                  # 2 玩家到齐才开模拟
[Relay] 收到来自 gamePlayer=1 (fusionActor=2) 的 Move 指令 ...      # 共 10 条
NET_CMD_APPLIED applied=10 rejected=0                              # 10 单位移动，0 拒绝
```

Client 侧：`[RpcTest] 门控开启，一次性发送 10 条 Move`。

trace 文件按角色分离：`runtime_trace.host.log` / `runtime_trace.client.log`
（双进程共用 persistentDataPath，不分离会互相清空）。

### 10.1 M2 验收：Move + Train + Build + Card 混合指令与双端一致性

`-gfrpctest` 自检在门控开启首帧由 Client 一次性发
`10 Move + 2 Train(rifle) + 1 Build(bunker) + 1 Card(french_salute)`（共 14 条）。
卡牌选 `french_salute`：耗战术点 200（初始 300），`judge_mode=pure_stat` 不掷骰，
双端确定性一致；`TryCast` 无论范围内是否有敌人都会扣战术点并写 `CastLog`，便于对账。
除了看 Host 校验，还要对比**两端各自的本地世界统计是否收敛一致**：

```
# Host（trace.host.log）
NET_HOST_ACCEPT accepted=14 rejected=0
NET_CMD_APPLIED applied=14 rejected=0
[RpcTest] Host 本地统计 玩家1: 战斗单位=12 建筑=2 战术点=100(基线300,期望100) CastLog=1(基线0)

# Client（trace.client.log）
NET_CMD_APPLIED applied=14 rejected=0
[RpcTest] Client 发送混合指令：Move=10 Train=2 Build=1 Card=1(french_salute)（…tactical=300 castLog=0）
[RpcTest] Client 本地统计 玩家1: 战斗单位=12 建筑=2 战术点=100(基线300,期望100) CastLog=1(基线0)
```

数学一致性：基线 10 战斗单位 + 2 训练 = 12；基线 1 建筑（HQ）+ 1 bunker = 2；
战术点 300 − 卡牌 200 = 100；CastLog 0 → 1。两端统计完全相等即证明广播模型让
确定性世界收敛、无分叉。被资源门/UnitCap/战术点拒绝的指令只会出现在 Host 的
`NET_CMD_REJECT`，且不会广播，两端都不执行。

### 10.2 真人输入手验：xdotool 真实点击驱动 Rpc（无自检）

为证明联网输入不是只在自检脚本里成立，用 Xvfb + xdotool 对**真实 IMGUI 按钮**
做点击，且启动时**不带** `-gfrpctest`（场景里没有自检组件，指令只能来自点击）。

- 窗口在 Xvfb 下忽略 `-screen-width`，实际铺满 1920×1080；造兵按钮按
  `HudRenderer.DrawControls` 的 IMGUI 矩形定位（步枪兵 `Rect(110, H-50, 72, 32)`，
  1080p 下中心约 `(146,1046)`）。
- 无完整窗口管理器，`windowactivate` 报 `_NET_ACTIVE_WINDOW` 不支持，改用
  `xdotool windowraise` 置顶 + `mousemove --window <wid> x y` + `click 1`。
- 门控一开立即点（约 tick 500 前），否则 ~tick 830 beacon score 对局结束、
  `Model.IsOver` 会禁用按钮。

实测（点 Client 窗口步枪兵按钮，3 次中 2 次在对局结束前生效）：

```
# 两日志 RpcTest 计数均为 0 —— 确认无自检
[Relay] 收到来自 gamePlayer=1 (fusionActor=-1) 的 Train 指令 tick=0（inbox=1）   # ×2
NET_HOST_ACCEPT accepted=1 rejected=0      # Host 两次
NET_CMD_APPLIED applied=1 rejected=0       # Host 与 Client 各自两次
# 两端最终 TICK 完全一致：
Host:   TICK tick=800 ... alive=9v12 res0=840
Client: TICK tick=800 ... alive=9v12 res0=840
```

`applied` 而非 `rejected` 反证 `TrySpend` 扣费成功；两端 `alive` 收敛证明真人点击
同样走完整 Rpc→广播→双端确定性执行链路。

> 历史点击记录中的 `fusionActor=-1` 原因未证实。2026-12-14 起按有效 Fusion 来源映射，来源无效则拒收，不采信自报身份。新版本自检通过，HUD 点击须另测。

---

## 11. 关键文件清单

| 文件 | 职责 |
|---|---|
| `Assets/Scripts/Net/PhotonConfig.cs` | AppId/区域本地配置，不入库 |
| `Assets/Scripts/Net/PhotonTransport.cs` | Runner 启动、AppId+FixedRegion 注入、接管当前场景 |
| `Assets/Scripts/Net/CommandRelay.cs` | 场景 NetworkObject，双队列（inbox/confirmed）、RpcSubmit 上报 + RpcBroadcast 广播、线程安全、玩家计数 |
| `Assets/Scripts/Net/NetworkSceneFactory.cs` | 在主程序集创建 relay 场景对象，隔离 Editor 的 DLL 引用问题 |
| `Assets/Scripts/Net/NetRpcSelfTest.cs` | `-gfrpctest` 自检，门控开启后发 Move+Train+Build+Card 并对比双端单位/建筑/战术点/CastLog |
| `Assets/Scripts/Net/SessionStateMachine.cs` | Session 状态机 + `CommandValidator` + `CommandExecutor` |
| `Assets/Scripts/Net/WorldChecksum.cs` | 确定性世界校验和（FNV-1a），漂移检测与重连恢复无损比对 |
| `Assets/Tests/EditMode/WorldChecksumTests.cs` | checksum 单测：同输入一致、生命/资源/RNG/占点变化可检出 |
| `Assets/UI/PlayerController.cs` | 选中/右键移动，联机时只发 PlayerCommand、按本地玩家号过滤 |
| `Assets/UI/HudRenderer.cs` | 造兵按钮，联机时走 relay 发 Train、单机直调 World |
| `Assets/Editor/SceneBuilder.cs` | 程序化建 Main.unity，含 relay 场景对象 |
| `Assets/Scripts/Runtime/GameBootstrap.cs` | CLI 解析、网络门控、主线程 `ProcessHostInbox` 校验广播 + 双端 `PumpNetworkCommands` 执行 |
| `tools/ivt/patch_fusion_ivt.sh` | IVT 幂等注入（CI 自动调用） |
| `ci.sh` | 编译前自动 IVT 授权 |

---

## 12. 确定性校验和与断线重连设计（M3，进行中）

### 12.1 为什么重连需要校验和

双端各跑一份确定性 `GameWorld`，靠"同种子 + 同已确认指令序列"保持一致。断线重连有两种恢复路径，
都需要一个能精确判断"两端世界是否相同"的工具：

- **指令重放**：新客户端从某 tick 起补放缺失指令。重放后必须验证结果与 Host 一致。
- **快照恢复**：Client 进程重启、本地世界已丢，直接接收 Host 的权威整体状态。恢复后必须验证无损。

`WorldChecksum.Compute(world)` 就是这个验证原语：把整个世界的可变状态折叠成一个 32 位整数，
两端在同一逻辑 tick 算出的值必须相等。

### 12.2 WorldChecksum 的确定性约束（`Assets/Scripts/Net/WorldChecksum.cs`）

- 纯 FNV-1a 整数运算；**float 先取 IEEE-754 原始位**再折叠（显式布局联合体重解释），
  不做浮点求和，规避跨平台舍入差异。
- 字典（资源/战术点/分数）按 key 排序后折叠；点位按 `Id` 排序；单位按列表顺序
  （只 Add 不 Remove，顺序即 spawn 顺序，双端确定一致）。
- **两个随机源都纳入**：`World.ServerRng`（情报/卡牌）与 `Combat.Rng`（战斗），
  各自 `Snapshot()` 取 `_s0,_s1` 折叠。漏了 RNG 就发现不了"单位相同但随机流已分叉"。
- 覆盖：tick、双 RNG、每个单位的全部玩法字段（生命/位置/速度/状态/目标/移动令/冷却/
  眩晕减速/矿车携带量）、资源、战术点、分数、占点归属/进度/摧毁、终局状态。
- 不接触任何 Photon 类型，可在 EditMode 直接单测。
- 踩坑：折叠器是 `struct`，辅助方法必须 `ref Hasher` 传参，否则按值传递、修改落在副本上，
  RNG/经济字段会静默不参与哈希——已由"资源消耗能被检出""随机流推进能被检出"两个用例固化防回归。

单测（`WorldChecksumTests`，按程序集发现）：同种子双世界在抽样 tick 一致、
纯函数稳定、生命/资源/RNG/占点任一变化都能检出。2026-12-14 EditMode 111 项全过，其中校验和 6 项、调度器 4 项。

### 12.3 重连的分阶段拆解与现状

| 阶段 | 内容 | 状态 |
|---|---|---|
| M3-1 校验和 | `WorldChecksum` + 6 项单测 | ✅ 已完成并绿 |
| M3-2 tick 对齐 | `CommandScheduler`：Host 校验后把 `cmd.Tick` 盖章为「当前权威 tick + 40」，两端仅在本地 `World.Tick >= 盖章值` 时按入队顺序执行 | 已通过正常网络两种样例；弱网未验 |
| M3-3 心跳对账 | Host 周期性广播 `(tick, checksum)`，Client 到该 tick 比对，不等即上报漂移并请求快照 | ⏳ 依赖 M3-2 |
| M3-4 快照捕获/恢复 | `WorldSnapshot` 序列化完整玩法状态（tick、双 RNG、全部单位、经济、占点、终局），新进程反序列化重建，恢复后用 checksum 验真 | ⏳ 待做（RNG 已支持 Snapshot/Restore） |
| M3-5 连接生命周期 | 实现 `INetworkRunnerCallbacks`（`OnPlayerLeft`/`OnDisconnectedFromServer`/`OnUserSimulationMessage`），掉线检测 + 重连后拉快照 | ⏳ 待做 |

关键架构事实：Rpc 是**异步到达**的，两端本地 tick 并不相同——实测同一条指令 Host 在
tick 35 应用、Client 在 tick 6 应用。M3-2 降低了这种风险：Host 校验通过后把 `cmd.Tick`
盖章成「当前权威 tick + `CommandScheduler.ApplyDelayTicks`(40)」再广播，两端只在本地
`World.Tick >= 盖章值` 时执行，两端按时收到时可在同一逻辑帧生效。40 tick × 0.1s = 4 秒
模拟时间（逻辑线程约 8ms/步，墙钟约 0.3 秒），覆盖实测约 30 tick 的到达差。

实现要点：

- **盖章必须在校验之后**。`CommandValidator` 有「指令不能来自未来 tick(+2)」规则，
  若先盖章会被自己误杀。
- `cmd` 是 `for` 循环中从列表取出的局部副本，盖章改的是副本，`Broadcast` 发出的正是盖章值。
- 调度器按**写指针压缩**维持顺序，不用倒序 `RemoveAt`——同一 tick 上的多条指令
  （如先 Move 后 Train）顺序不能颠倒。
- 迟到指令（本地 tick 已越过盖章值）**仍然执行并记 `late`**，不丢弃：丢弃会让两端
  静默分叉，执行至少留下日志证据。`late>0` 说明缓冲偏小。
- 校验和心跳（M3-3）现在才有意义：两端处在可对齐的 tick 语义上。

`PhotonTransport` 目前未实现任何 `INetworkRunnerCallbacks`，M3-5 需补齐。

> 正式恢复时需保留未过期的授权情报；路径缓存仅在回放证明重算等价后才可省略。全量校验和适用于同输入回放，不用于比较不同玩家的私有视图。

### 12.4 首批实测（2026-12-14）

以[首批验收记录](../../docs/全球烽火-首批验收记录.md)为准。前文第 10 节为历史样例；现使用 `python3 tools/net_check.py` 或加 `--mixed`，不再依赖临时脚本。仅 `-gfmovetest` 启用 10 Hz 开阔地、每 10 tick 位置采样与客户端 Transform 插值。固定 40 tick 在此模式约 4 秒，不能用加速局墙钟延迟评价真人操作。尚未验证正式局的状态恢复。
