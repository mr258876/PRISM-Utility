# 扫描工作流与设备控制

## Scope and non-responsibilities

本文说明主机端多 pass 扫描工作流、参数写入、照明控制、电机预备、扫描调用和 cleanup。主机实现来自 `Host Software/PRISM Utility.Core/Services/ScanWorkflowService.cs`、`Host Software/PRISM Utility.Core/Services/ScanParameterService.cs`、`Host Software/PRISM Utility.Core/Services/ScanIlluminationService.cs`、`Host Software/PRISM Utility.Core/Helpers/ScanTimingMath.cs`、`Host Software/PRISM Utility.Core/Models/ScanWorkflowModels.cs`、`Host Software/PRISM Utility.Core/Models/ScanDebugModels.cs` 和 `Host Software/PRISM Utility.Core/Services/ScanSessionService.cs`。

固件命令和 payload 含义只引用 RP2040 的 [CONTROL_INTERFACE.md](../../../100_Scanner_Firmware/Project_PRISM_RP2040/CONTROL_INTERFACE.md)。本文不复制固件内部实现，也不审查板 102 motion/illumination subordinate 协议。

## Functionality

`ScanWorkflowService.ExecuteAsync` 把一次用户层扫描拆成若干活动 pass。每个活动 pass 对应一个通道角色、一个 LED index、一个 CCD 参数 profile、一个电机方向和一次图像捕获。工作流可以启用或关闭 warm-up、自动照明和电机输片。

WinUI 和 [CLI](../cli.md) 通过 `ScanPreparationService` 共用通道投影、校准检查、照明配置与行距计划。CLI 先解析档案与临时覆盖值，在持有会话时按设备实际时钟和传输上限生成请求。正式扫描和试扫描都会检查电机状态。试扫描将 `EnableMotorTransport` 设为 `false`，跳过行距计算与运动准备，沿用通道照明和图像采集流程。`batch` 在同一会话中预检全部任务，每次采集后恢复原有 CCD 参数，逐次发布输出。

直接采集由 Core 的 `ScanCaptureService` 读取当前 CCD 参数，每帧检查电机均已空闲，再根据行数、传输模式和 RAW I/O 选择单次或分段读取。完整图像交给 CLI 的 `ScanOutput` 保存，写完再读下一帧。工程命令由 `ScanEngineeringService` 调用已有会话和参数服务，负责写入、读回核对和失败恢复。命令语法、交互确认、结果 JSON 与退出码由 CLI 处理。

工作流覆盖以下主机行为。

1. 请求校验，确认行数、连接状态、LED 数量、pass role 数量、参数 profile 数量、电机 id、最小 interval 和系统时钟。
2. 保存原始照明状态和目标电机状态。
3. 如果 `WarmUpEnabled` 为 true, 扫描前启用 warm-up；只有启用成功后才在 finally 中禁用。
4. 如需输片且电机未启用，先启用目标电机。
5. 在 pass loop 前应用一次请求级全局系统时钟；对每个活动 pass 只应用曝光和四个 ADC 通道参数、设置单通道照明、预备电机在 `EXPOSURE_SYNC` 时启动、运行扫描、等待电机完成、关闭照明，并按配置决定是否反向归位。
6. 在 finally 中禁用 workflow 拥有的 warm-up、停止 `activeMotion`、恢复照明、恢复本次临时启用的电机状态。

## Key entry points

| Entry point | 作用 | 关键边界 |
| --- | --- | --- |
| `ScanWorkflowService.ExecuteAsync(...)` | 多 pass 工作流入口 | 抛出异常给调用方，finally 做设备 cleanup |
| `ScanWorkflowService.RunScanAsync(...)` | 按行数和传输设置选择单段或分段扫描 | 调用 session 的扫描 API |
| `ScanParameterService.ApplyGlobalClockAsync(...)` | 在 pass loop 前写请求级全局 system clock | U32 SET_PARAM 后解析 echo 并比对 |
| `ScanParameterService.ApplyAsync(...)` | 每个 pass 依次写 exposure 和四个 ADC offset/gain 值 | 不拥有全局 clock；每个 U16 SET_PARAM 后解析 echo 并比对 |
| `ScanIlluminationService.ApplySingleChannelAsync(...)` | 只打开当前 pass 对应 LED | sync 和 steady 都未启用时回退到 steady 单灯 |
| `ScanIlluminationService.TurnOffAsync(...)` | 关闭 sync 和 steady illumination | pass 结束后调用 |
| `ScanIlluminationService.RestoreStateAsync(...)` | 恢复原始 levels、steady mask、sync mask、pulse clocks | finally 中使用 `CancellationToken.None` |
| `ScanTimingMath.ComputeMotorStepsPerPass(...)` | 根据行数、曝光、系统时钟和电机 interval 估算步数 | 至少返回 1 步 |
| `ScanSessionService.PrepareMotorOnExposureSyncAsync(...)` | 写 `0x57` prepare motion on sync | 清除旧 motion event 后发送命令 |
| `ScanSessionService.WaitForMotorMotionCompleteAsync(...)` | 等 `0x58` 事件，超时片段内轮询 motion state | 最终超时抛 `IOException` |

## Implementation mechanism

`ScanWorkflowRequest` 是工作流输入模型，包含 `Rows`、`WarmUpEnabled`、`LedLevels`、`PassChannelRoles`、`PassParameterProfiles`、`ScanMotorId`、方向策略、曝光和系统时钟。启用输片时 `ScanWorkflowTransportPlan.Resolve` 从执行快照的原始 `LinePitchInput` 重建计划；`LinePitchPlan`、`LinePitchPlanInput` 和请求级 `MotorIntervalNs` 仅为兼容字段，不能决定电机命令。每个 active pass 自己携带推导出的 interval 与 rounded steps。

活动 pass 由 `GetActivePassIndices` 从 `PassChannelRoles` 中筛选，角色为 `Unused` 的通道不扫描。`GetDirectionForPass` 按 active execution ordinal（不是有空洞的物理 pass index）决定交替方向。如果不交替，扫描后用该 pass 自己的 steps/interval 反向归位。

工作流 rows callback 在 producer 边界生成连续 delta：`StartRow` 和 `RowCount >= 0` 描述 `[StartRow, CompletedRows)`，payload 只包含该区间的行。每次 `ExecuteAsync` 使用一个串行 FIFO drain 交付已接受的 callback，consumer exception 仅记录且不会阻止后续通知；已关闭 pass 的迟到 producer callback 被拒绝。旧调用方仍可构造 `RowCount = -1` 的累计-prefix snapshot。

参数设置使用 hash API。`ScanWorkflowService` 先调用一次 `ScanParameterService.ApplyGlobalClockAsync` 写请求级全局 `prism.sys_clock_khz`，再进入 active pass loop。每个 pass 的 `ScanParameterService.ApplyAsync` 只对 `prism.exposure_ticks`、`prism.adc1.offset`、`prism.adc1.gain`、`prism.adc2.offset` 和 `prism.adc2.gain` 计算 FNV-1a hash 并调用 `BuildSetParamByHashCommand`。U16 和 U32 响应分别通过 `ParseU16ParamPayload` 和 `ParseU32ParamPayload` 验证 key hash、类型、长度和 echo 值。

照明设置先构造 `ScanFilmAcquisitionSettings`。`ApplySingleChannelAsync` 只给当前 LED 写入亮度，计算该 LED 的 sync mask 和 steady mask。如果两者都为 0，主机会把 steady mask 设成该 LED，确保采集时至少有当前通道照明。`TurnOffAsync` 先 `ConfigureExposureLightingAsync(0)`，再 `SetSteadyIlluminationAsync(0)`。

电机设置在扫描前用 `PrepareMotorOnExposureSyncAsync` 发送 `0x57`，让固件在下一次有效 `EXPOSURE_SYNC` 周期启动运动。主机的 motion complete 来源是 `ScanAckChannel` 路由的 `0x58` 事件，也可在等待片段超时时用 `GetMotionStateAsync` 兜底确认 motor idle。

## Control and data flow

```mermaid
flowchart TD
    Request[ScanWorkflowRequest]
    Validate[ValidateRequest]
    Snapshot[读取原始照明和电机状态]
    WarmUp[按请求启用 warm-up]
    PassLoop[遍历 active pass]
    Params[ScanParameterService.ApplyAsync]
    Light[ScanIlluminationService.ApplySingleChannelAsync]
    MotorPrep[PrepareMotorOnExposureSyncAsync]
    Scan[RunScanAsync]
    WaitMotor[WaitForMotorMotionCompleteAsync]
    TurnOff[TurnOffAsync]
    ReturnMotor[MoveMotorStepsAndWaitForCompletionAsync]
    Capture[ScanPassCapture]
    Result[ScanWorkflowResult]
    Cleanup[finally cleanup]

    Request --> Validate --> Snapshot --> WarmUp --> PassLoop
    PassLoop --> Params --> Light --> MotorPrep --> Scan
    Scan --> Capture --> WaitMotor --> TurnOff
    TurnOff --> ReturnMotor --> PassLoop
    PassLoop --> Result
    PassLoop --> Cleanup
    Cleanup --> Result
```

```mermaid
sequenceDiagram
    participant Workflow as ScanWorkflowService
    participant Params as ScanParameterService
    participant Light as ScanIlluminationService
    participant Session as IScanSessionService
    participant Runner as ScanExecutionRunner
    participant Ack as ScanAckChannel

    Workflow->>Session: GetIlluminationStateAsync, GetMotionStateAsync
    Workflow->>Session: SetWarmUpEnabledAsync true when requested
    Workflow->>Session: SetMotorEnabledAsync when needed
    Workflow->>Params: ApplyGlobalClockAsync request system clock
    Params->>Session: SET_PARAM prism.sys_clock_khz, verify echoed U32
    loop active pass
        Workflow->>Params: ApplyAsync pass exposure and ADC profile
        Params->>Session: SET_PARAM exposure + 4 ADC values, verify echoed U16
        Workflow->>Light: ApplySingleChannelAsync
        Light->>Session: levels, pulse clocks, steady mask, sync mask
        Workflow->>Session: PrepareMotorOnExposureSyncAsync
        Workflow->>Runner: StartScanAsync or StartSegmentedScanAsync
        Runner->>Ack: SET_SCAN_LINES -> START_SCAN -> done ACK
        Runner-->>Workflow: image bytes
        Workflow->>Session: WaitForMotorMotionCompleteAsync
        Workflow->>Light: TurnOffAsync
        Workflow->>Session: optional return move
    end
    Workflow->>Session: SetWarmUpEnabledAsync false in finally when owned
    Workflow->>Light: RestoreStateAsync in finally
    Workflow->>Session: StopMotorAsync and restore motor enable in finally
```

`RunScanAsync` 根据 `rows > session.SingleTransferMaxRows` 和传输设置决定路径。如果当前设置不是 raw multi-buffer 的 full start read path，超出单次行数时调用 `StartSegmentedScanAsync`。否则直接调用 `StartScanAsync`。这让上层多 pass 不需要知道 619C 单次传输上限。

## Dependencies

| Dependency | 用途 |
| --- | --- |
| `IScanSessionService` | 统一承载参数、照明、电机和扫描命令 |
| `IScanParameterService` | 参数 parse、display、load、apply |
| `IScanIlluminationService` | 保存、应用、关闭、恢复照明状态 |
| `IScanTransferSettingsService` | 决定大行数时使用分段还是 full start read path |
| `ScanTimingMath` | 曝光时间、行时间、电机步数和速度换算 |
| `ScanDebugConstants` | 通道数量、最小系统时钟、最小电机 interval、payload 长度 |
| RP2040 control interface reference | 参数 API、照明命令、motion 命令和 motion complete event 的公开语义 |

## State and concurrency

工作流状态主要是局部变量。`originalIllumination` 和 `originalMotorState` 是 cleanup 依据。`activeMotion` 表示已经发出运动准备或归位命令但还未确认 idle。`warmUpEnabledForWorkflow` 表示本次工作流成功启用了 warm-up，finally 只在这个条件成立时禁用。`enabledMotorForWorkflow` 表示本次工作流临时启用了扫描电机，finally 只在这个条件成立时恢复禁用。

进度回调分两层。`ScanWorkflowProgress` 汇报 pass、总 pass、LED、方向和阶段。字节进度回调把单 pass 的 transferred bytes 映射到工作流总字节数。行可用回调在 producer 边界截取 detached delta slice，并通过每次 `ExecuteAsync` 的单一 FIFO drain 投递；只调度一个 drain，consumer exception 被隔离并写入 Debug 输出，不会阻止后续通知。

取消使用调用方传入的 `CancellationToken`。pass 开头调用 `ct.ThrowIfCancellationRequested`。参数、照明、电机和扫描调用也透传同一个 token。finally 的设备恢复使用 `CancellationToken.None`，这是主机端恢复策略，不代表固件会忽略已经到达的 stop 或 restore 命令。

行可用回调携带服务解析的 direction、steps 和 interval。`ScanDebugViewModel` 只合并与当前完成行严格连续、长度与 metadata 一致的 delta；stale、gap 或 malformed 通知在修改 buffer 前被拒绝，未设置 delta metadata 的旧构造器 snapshot 仍按累计完成行 prefix 兼容。callback closure 绑定到 preview generation；结束、取消、失败和 no-data 成功路径均先失效 generation，延迟 callback/dispatcher apply 成为 no-op。预览在锁内深拷贝每个 pass buffer，锁外构造结果。行数必须为正，且 `rows * BytesPerLine` 必须可表示为 host `byte[]`；`ScanRowCountValidation` 在 workflow、runner、protocol SET_SCAN_LINES 与 v6 acquisition profile 处执行。`MaxRows=137` 只是单段传输边界，不是总扫描上限。

## Error handling

请求校验失败会在扫描开始前抛 `ArgumentException`、`ArgumentOutOfRangeException` 或 `InvalidOperationException`。参数 SET_PARAM 失败会抛 `IOException`，包括 status 非 OK、payload 类型不符、长度不符或 echo 值不一致。照明和电机命令经 `ScanSessionService.SendControlCommandAndEnsureOkAsync` 校验 status 和 payload 长度。

单个 pass 的扫描结果如果 `Success` 为 false 或 `ImageBytes` 为 null，工作流抛出 `IOException`，消息包含 pass 序号和底层扫描失败消息。电机等待先读 motion complete event。如果每 500 ms 片段内没有事件，会查询 motion state，看到目标 motor `Running = false` 且 `RemainingSteps = 0` 时也视为完成。最终超时消息包含 steps、interval、预估 travel time、timeout 和最后一次观测状态。

cleanup 先处理 workflow 拥有的 warm-up：disable 返回失败或抛异常时将错误加入 `cleanupFailures`，并通过 `ReportCleanupDiagnostic` 安全报告。之后即使前一步失败，仍依次尝试停止活跃电机并等待 idle、恢复原始照明、恢复临时启用电机的禁用状态。所有清理错误都会收集；清理完成后如有失败，则以 `AggregateException` 向调用方报告，并保留 `primaryFailure`（若有）。因此扫描采集本身成功也可能因设备清理失败而报告工作流失败。

## Test coverage

`Host Software/PrismUtility.Core.Tests/ScanWorkflowServiceTests.cs` 覆盖工作流请求校验、active pass、参数和照明调用、分段扫描选择、电机方向、warm-up ownership 和 cleanup，以及 delta byte volume、producer buffer ownership、FIFO delivery、消费者异常隔离和 late producer 拒绝。`Host Software/PrismUtility.Core.Tests/ScanDebugCalibrationStatusTests.cs` 覆盖 ViewModel 的连续 delta merge、stale/gap/malformed 原子拒绝、legacy prefix 兼容和 preview generation lifecycle。SCAN-006 focused tests 与 independent harness 覆盖 false inert、enable before first capture、success/cancel/capture-failure cleanup、enable failure abort、cleanup failure 聚合报告、throwing diagnostic observer isolation 和 resume。`Host Software/PrismUtility.Core.Tests/ScanTimingMathTests.cs` 覆盖曝光和电机换算。`Host Software/PrismUtility.Core.Tests/ScanSessionServiceUsbRefreshTests.cs` 覆盖 session 在 USB 刷新下的连接边界。

本文档的可执行检查由 `Host Software/docs/architecture/validate-docs.ps1` 的 Partial 模式负责。它验证标准章节、Mermaid、本地链接和源码路径。`-SelfTest MissingProtocolStep` 用于确认协议文档缺少 `SET_SCAN_LINES -> START_SCAN -> done ACK` 时会失败。

## Known issues and solutions

Issue-ID: SCAN-WORKFLOW-001

已关闭事实：`ScanWorkflowRequest.WarmUpEnabled` 现在由 `ScanWorkflowService.ExecuteAsync` 读取。true 请求在第一帧 capture 前调用 `SetWarmUpEnabledAsync(true, ct)`，成功后在 `finally` 用 `CancellationToken.None` 调用 disable。disable 失败既记录 guarded diagnostic，也加入最终聚合错误；不能把设备清理失败的 workflow 报为成功。false 请求不发 warm-up 命令。

Issue-ID: SCAN-WORKFLOW-002

已关闭事实：`ScanWorkflowRequest`、`ScanWorkflowResult`、protocol payload 和 core timing 路径使用 `MotorIntervalNs` 或 `intervalNs`。UI 输入输出通过 `ScanMotorIntervalText` 在边界执行 checked whole-microsecond conversion；非 UI `Us` aliases 不应回归。

Issue-ID: SCAN-WORKFLOW-003

已验证事实：warm-up、motor stop/idle、illumination 和 motor restore 的 cleanup diagnostics 均使用 `ReportCleanupDiagnostic`，其 try/catch 隔离诊断消费者异常，避免它掩盖真实清理错误。设备清理失败本身仍按上文聚合报告。SCAN-005 的该实现缺口已关闭；普通扫描状态/进度回调的隔离仍由 SCAN-003 单独跟踪。

Registry links: SCAN-WORKFLOW-001 -> [SCAN-006](issues-and-remediation.md#scan-006); SCAN-WORKFLOW-002 -> [SCAN-007](issues-and-remediation.md#scan-007); SCAN-WORKFLOW-003 -> [SCAN-005](issues-and-remediation.md#scan-005); cleanup motor wait sizing risk -> [SCAN-008](issues-and-remediation.md#scan-008).

## Related source

- `Host Software/PRISM Utility.Core/Services/ScanWorkflowService.cs`
- `Host Software/PRISM Utility.Core/Services/ScanParameterService.cs`
- `Host Software/PRISM Utility.Core/Services/ScanIlluminationService.cs`
- `Host Software/PRISM Utility.Core/Helpers/ScanTimingMath.cs`
- `Host Software/PRISM Utility.Core/Models/ScanWorkflowModels.cs`
- `Host Software/PRISM Utility.Core/Models/ScanDebugModels.cs`
- `Host Software/PRISM Utility.Core/Services/ScanSessionService.cs`
- [RP2040 CONTROL_INTERFACE.md](../../../100_Scanner_Firmware/Project_PRISM_RP2040/CONTROL_INTERFACE.md)
