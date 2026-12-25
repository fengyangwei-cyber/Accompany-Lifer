# B1：Sense 与 Guard 最小闭环提案

- 任务：B1
- 状态：实现与自动验证完成，待成员 A 评审共享契约和依赖方向
- 依赖：B0 能力租约协调器
- 协议版本：1
- 实现目录：`src/Youling.Sense`、`src/Youling.Infrastructure.Windows`、`src/Youling.Guard`、`tests/Youling.Sense.Tests`

## 1. 闭环范围

- Sense 默认以“无采集适配器注册、无活动租约、所有已注册能力停止”的状态启动。
- Sense 只为有效短时租约启动对应能力，并运行 100 ms 周期的租约过期扫描。
- Sense 提供当前用户范围的命名管道控制端点，接收 B0 控制消息、实际状态查询、健康探针和 Guard 紧急停止。
- Guard 提供紧急停止入口和进程监督；连续健康探针失败后强制终止目标 Sense 进程树。
- Guard 不采集屏幕或音频、不渲染界面、不调用模型。

当前仓库尚无 B2/B3 的真实采集适配器，因此 Sense 主程序只注册零个适配器，任何采集授权都会返回 `RejectedCaptureUnavailable`。这不是使用假适配器掩盖真实能力；假适配器只存在于自动化测试中。

## 2. 本地端点与来源边界

端点名由以下部分组成：

```text
Youling.Sense.Capability.v1.<当前用户 SID>.<命名空间后缀>
```

默认后缀是 `default`。测试使用随机后缀，避免并行测试或残留进程互相连接。

Sense 服务端和客户端都使用 `PipeOptions.CurrentUserOnly`：

- Windows 为服务端管道设置当前用户范围的安全描述符，其他用户无法用普通管道 API 连接。
- 客户端只接受同一用户创建的服务端实例，不能连接到其他用户伪造的同名端点。
- 端点名称包含 SID 只用于命名空间隔离，安全不依赖“别人猜不到名字”。
- Sense 单实例最多一条活动连接；非法用户、断开、半帧、超限帧和畸形消息只影响当前会话，不终止 Sense 主进程。
- 客户端声明 `TokenImpersonationLevel.Identification` 也不足以代替 ACL；来源判定由操作系统在连接建立时完成。

当前实现使用 `CapabilityPipeClient` 作为共享传输客户端，因此 `Youling.Guard` 新增了对 `Youling.Infrastructure.Windows` 的项目引用。该依赖方向需要在评审时决定是否同步更新架构图；它不引入 WPF、模型 SDK 或采集实现。

## 3. 帧协议与超时

每个管道帧由 4 字节小端正整数长度头加 JSON 载荷组成：

```text
[4 字节载荷长度][1..16384 字节 CapabilityProtocolMessage JSON]
```

读取顺序固定为先校验长度，再分配载荷：

- 0 长度、负长度或超过 `CapabilityProtocol.MaximumMessageBytes`：立即拒绝，不读入声称的载荷。
- 连接刚开始且读到 EOF：正常断开。
- 头或载荷只读到一部分：按畸形半帧关闭连接。
- JSON 深度最多 16；枚举必须是字符串，数值枚举被拒绝。
- 每个完整请求只产生一个响应，服务端不在客户端发送请求前写无请求帧，避免双工写背压死锁。
- 单次读写超时默认 5 秒；连接空闲超过该时间会断开。
- 普通命令处理也受该超时约束；已收到的撤销和紧急停止不因客户端超时而被取消。
- 能力租约最长为 5 秒。控制客户端需要发送 `HostHeartbeat` 维持管道会话，但心跳不会延长任何租约。

Sense 周期性产生本地 `CapabilityStateChanged`，但 IPC 采用显式 `CapabilityStateQuery`：

1. 客户端发送查询。
2. Sense 读取协调器和适配器的实际状态。
3. Sense 返回 `CapabilityStateQueryResult`，包含每项能力的当前 `CapabilitySnapshot`。

这样重连、丢帧或空闲期间都不会依赖一次性推送。控制中心不得把“最后一次期望状态”当成实际状态。

## 4. 紧急停止语义

`CapabilityEmergencyStopRequest` 是独立于普通撤销的安全命令：

1. Sense 在进入命令处理前锁存紧急状态。
2. 对每条活动租约执行停采；对没有租约但仍在工作的已注册适配器做防御性关闭。
3. 只有适配器实际停止后，状态才报告 `IsEnabled=false`。
4. 任一适配器仍报告运行，确认结果为 `CaptureStopFailed`，`IsCaptureStillActive=true`；协调器保留关联并继续重试。
5. 紧急状态会拒绝后续授权和续约，只有重新启动 Sense 进程才能解除。
6. 撤销、健康探针和状态查询仍可使用，以便观察停止是否成功。

Guard 入口：

```powershell
dotnet run --project .\src\Youling.Guard -- --emergency-stop
```

退出码：

- `0`：Sense 已确认停止，或之前已经全部停止。
- `2`：无法连接 Sense 或没有收到确认。
- `3`：Sense 返回仍有采集活动，或拒绝了紧急命令。

该命令是 B1 的确定性紧急入口。最终用户使用的全局快捷键、按键组合和用户可见安全文案由 A0/A3 决定，B/Guard 提供可绑定的入口实现，不在本轮擅自发明产品快捷键。

## 5. 健康探针与进程监督

`SenseHealthProbe` 只检查 Sense 是否能处理协议消息，并返回：

- `Ready`：Sense 可响应，租约与紧急状态按正常流程判断；
- `EmergencyStopped`：Sense 可响应，但紧急停止已锁存；
- 版本或字段错误：明确返回对应拒绝状态。

健康探针不携带采集数据、不启动适配器、不续约。

Guard 可监督一个现有进程：

```powershell
dotnet run --project .\src\Youling.Guard -- --supervise-pid <sense-pid>
```

默认每 1 秒探测一次，连续 3 次失败后调用 `Process.Kill(entireProcessTree: true)` 并等待退出。目标自然退出时，监督器返回 `TargetExited`，不会连带终止 Guard 或调用它的桌面宿主。B1 没有让 Sense 自动发现 Guard PID；启动和退出编排由后续进程宿主负责。

## 6. 隐私与错误处理

- IPC 只承载控制消息、实际状态、停止原因码和健康状态，不承载屏幕帧、音频、OCR、聊天内容或模型输出。
- 管道名、用户 SID、畸形载荷和异常原文不写入日志。
- 畸形帧只关闭当前连接，Sense 进程继续等待下一条连接。
- Guard 无法确认停止时必须返回非零退出码，不能显示成功。
- Guard 的终止失败只返回结果码，不记录可能包含本机路径的异常文本。
- 所有测试使用假采集器、合成控制消息或系统 `ping.exe`/`cmd.exe` 子进程，不使用用户屏幕、麦克风、录音或聊天数据。

## 7. A3 联调接口

成员 A 的控制中心或 Capability Broker 可按以下顺序接入：

1. 用 `CapabilityPipeNames.CreateCurrentUserCapabilityPipe()` 取得端点名。
2. 用 `CapabilityPipeClient.ConnectAsync()` 建立当前用户连接。
3. 用户授权后发送 `CapabilityLeaseGrant`，并在租约到期前发送显式 `CapabilityLeaseRenewal`。
4. 在管道空闲超时前发送 `HostHeartbeat`；它不负责续约。
5. 用户关闭能力时发送 `CapabilityLeaseRevoke`，收到成功确认后再显示“已停”。
6. 通过 `CapabilityStateQuery` 获取真实状态；连接重建后先查询，不根据按钮状态猜测。
7. Desktop 卡死或退出时停止续约，由 Sense 到期扫描停采。

Desktop 当前仍引用成员 A 的旧骨架代码；按照目录边界，B1 没有进入 `Youling.Desktop` 接线。

## 8. 最小可重复验证

```powershell
dotnet test .\tests\Youling.Sense.Tests\Youling.Sense.Tests.csproj --configuration Release
```

测试使用真实 Windows 命名管道验证：

- 当前用户端点的授权、心跳、撤销和实际状态查询闭环；
- 协议版本错误得到明确拒绝；
- Guard 紧急停止停掉租约、锁存安全状态并阻止新授权；
- 适配器停止失败时紧急确认如实报告仍在采集；
- 帧往返、超限长度在分配载荷前拒绝、空连接与半帧区分；
- Guard 健康失败后强制终止真实子进程树；
- 目标进程自然退出时监督器返回，不终止调用进程。

尚未覆盖不同 Windows 用户之间的跨账户连接尝试；该边界依赖操作系统 `CurrentUserOnly` ACL，发布前应在独立测试账户和 CI 专用 Windows 主机上补一次真实权限回归。
