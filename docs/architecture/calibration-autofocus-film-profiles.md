# 校准, 自动对焦, 胶片配置文件

> 当前校准设置写 schema 2、读取 1/2；胶片文件写 schema 7、读取 5/6/7。验证结果与剩余工作见[项目待办](../TODO.md)。

## Scope and non-responsibilities

本文覆盖扫描调试页和命令行共用的黑场校准、白场校准和自动对焦流程，也说明通道校准配置仓库、胶片配置文档服务和胶片配置工作区的职责，以及两端如何审核和保存候选结果。

本文不覆盖 USB 控制协议的帧格式、WinUI 布局细节、DNG 原生写入实现，也不声称这些流程已经有硬件端闭环测试覆盖。

## Functionality

扫描调试页的 `ScanDebugViewModel` 和命令行的 `AdjustmentCommands` 均在已连接的设备会话中调用 `IScanAdjustmentService`。共享实现 `ScanAdjustmentService` 校验操作所需的 ROI，准备参数和照明，调用对应算法，在返回结果前恢复临时改变的采集状态。界面负责弹窗、帧预览和候选审核，命令行负责终端提示、输出和可选的文件另存。

`ScanAdjustmentService.CalibrateAsync` 按 `ScanCalibrationMode` 调用 `ScanAutoCalibrationService` 的 `AutoBlackAdjustCandidateAsync`、`AutoWhiteAdjustCandidateAsync` 或 `AutoCalibrateCandidateAsync`。完整校准先确认并采集黑场，再以黑场候选为起点确认并采集白场。黑场流程提示用户遮盖传感器，采集基线后调节 ADC 偏移量和增益，探测偶数列和奇数列到 ADC1 和 ADC2 的映射，然后在最多 32 次粗调内采样暗帧。每一轮使用 `ScanCalibrationStatistics` 记录列均值、遮光区均值、偶数列均值、奇数列均值、有效均值、最小列均值、最大列均值、饱和比例和暗像素比例。

黑场偏移量的目标不是只看一个平均值。服务同时使用映射后的 ADC 均值和遮光均值，并用 `ChannelOffsetState` 保存前一次和更早一次的偏移、均值、误差和步长。这样能发现重复振荡，并回退到 `CalibrationAttempt` 历史中分数最低的快照。黑场达标后，`MatchBlackOutputSignalGainsAsync` 会继续匹配两个 ADC 的输出信号增益，避免只校准偏移而留下通道间暗场响应差。

白场流程继续使用通道映射和采样统计。它以白场目标值为中心调节 ADC 增益，`ChannelGainState` 和黑场偏移状态一样保存历史误差，用于减少来回振荡。算法返回的 `ScanAutoCalibrationCandidateResult` 包含原工作快照、候选参数、前后指标和验证结果。保存时 `CreateCandidateProfile` 将通过验证的参数与采集时的 ROI、黑位和白位组合为 `ScanChannelCalibrationProfile`。这些参考值后续会参与预览白位缩放和 DNG 黑位平面输出。

`ScanAdjustmentService.BuildFocusRequest` 根据左右焦点电机映射和机械参数把探测距离换算成步数。两台电机的机械参数必须匹配。扫描调试页使用编辑器中的预设或自定义参数和电机映射，`prism focus auto --profile film.json` 使用设备映射和 `Standard` 预设。共享的 `AutoFocusAsync` 检查左侧、右侧和整体三个 ROI 以及单次传输行数上限，再调用 `ScanAutoFocusService.AutoFocusAsync`。

对焦算法启用映射指定的两台电机，默认设备编号为 0 和 2。它先采集基线探针，再执行 Z 轴优化、倾斜平衡、第二次 Z 轴优化。Z 轴优化使用单向扫描，先移动到预加载位置，再按粗步长和细步长扫过窗口。每个探针都用 ROI 内的平均线剖面计算 Brenner 能量，输出 overall、left、right 和 tilt imbalance。倾斜平衡通过两个电机反向运动改变左右侧焦平面，选择绝对不平衡更小的方向继续。对焦结束后保留对焦位置，恢复临时切换的传感器参数和照明。

胶片配置文件部分由 `Host Software/PRISM Utility.Core/Services/ScanCalibrationProfileRepository.cs`、`Host Software/PRISM Utility.Core/Services/ScanFilmProfileDocumentService.cs` 和 `Host Software/PRISM Utility.Core/Services/ScanFilmProfileWorkspace.cs` 组成。仓库初始化时优先读取 schema 1/2 current document，当前保存写 schema 2；缺失时迁移旧的 `ScanParameterSnapshot` 字典和 selected channel；future、malformed 或 payload 无效 document 不回退到 legacy。文档服务当前导出 schema 7，读取 schema 5/6/7并规范化到当前版本，拒绝 schema 8 及更高版本；解析 JSON 时先检查 `SchemaVersion`、`ProfileName`、`SavedAtUtc` 和 `ChannelProfiles`，再规范化已知 acquisition 字段并交给归一化逻辑。工作区维护当前草稿、基线草稿、脏标记和暂存导入；`ApplyStagedImportAsync` is draft-only，只更新内存 current/baseline、清除 staged state，并执行 zero calibration-repository writes。`SyncCalibrationLibraryAsync` 的新增/更新同步与经确认的 `ReplaceCalibrationLibraryAsync` 完整替换是独立显式操作。

## Key entry points

- `Host Software/PRISM Utility/ViewModels/ScanDebugViewModel.cs` 的 `RunAutoCalibrationAsync` 和 `AutoFocus` 负责界面命令、会话占用和结果展示。`ScanDebugViewModel.WhiteChannel.cs` 的 `GetCaptureSource` 提供当前白光源的参数和照明。
- `Host Software/PRISM Utility.Cli/AdjustmentCommands.cs` 的 `RunAsync` 对接 `focus auto` 和 `calibrate black|white|auto`，`SaveProfileAsync` 负责另存确认。
- `Host Software/PRISM Utility.Core/Contracts/Services/IScanAdjustmentService.cs` 和 `Host Software/PRISM Utility.Core/Services/ScanAdjustmentService.cs` 提供共享执行入口及临时采集状态的恢复逻辑。

下层算法与配置服务各自承担以下职责。

1. `Host Software/PRISM Utility.Core/Contracts/Services/IScanAutoCalibrationService.cs` 定义黑场、白场和完整自动校准入口。
2. `Host Software/PRISM Utility.Core/Services/ScanAutoCalibrationService.cs` 实现校准环路、通道映射、统计采集、偏移量和增益决策。
3. `Host Software/PRISM Utility.Core/Services/ScanAutoFocusService.cs` 实现焦点探针、Z 轴扫描、倾斜平衡和异常时停止焦点电机。
4. `Host Software/PRISM Utility.Core/Services/ScanCalibrationProfileRepository.cs` 负责本地通道配置的初始化、迁移、保存、清除、替换和选中通道持久化。
5. `Host Software/PRISM Utility.Core/Services/ScanFilmProfileDocumentService.cs` 负责 schema 5/6/7 JSON 的解析、旧版本兼容迁移、构建、验证和 schema 7 序列化。
6. `Host Software/PRISM Utility.Core/Services/ScanFilmProfileWorkspace.cs` 负责导入暂存、应用、导出补丁、导出后标记和草稿脏状态。

## Implementation mechanism

### 采集状态与确认顺序

| 调用端 | 参数与光源 | 物理目标确认 |
| --- | --- | --- |
| 扫描调试页 `SelectedSource` | 普通通道沿用设备当前状态。白光通道先应用当前光源对应的参数和照明。 | 通过 `RequestCalibrationPromptAsync` 显示当前阶段的准备提示。 |
| 命令行 `ConfigurePerTarget` | 提供 `--profile` 时按 `SelectedCalibrationChannel` 读取参数和 ROI，按设备 LED 映射生成照明。校准可省略配置，此时使用设备当前参数和默认 ROI。 | 每个阶段确认后才切换照明。黑场关灯，白场应用配置照明或恢复先前的现场照明。只在第一阶段应用起始参数，保留黑场产生的调整。 |

校准使用现场系统时钟。开始调整前，服务记录设备原始参数和照明。进入调整后，即使取消或失败，也会用 `CancellationToken.None` 分别尝试恢复参数和照明。恢复失败时保留操作和恢复异常，阻止候选进入审核或保存。命令行首次目标未确认时没有写入设备，无须恢复。

黑场粗调时会在开启 warm up 后等待稳定，再调用扫描会话采样固定行数。before/after metrics 只比较同样 warm-up-settled 的采样，避免把未稳定基线和稳定后的结果混用。统计结果经过 `ScanChannelMapping` 映射到 ADC1 和 ADC2，避免把偶数列和奇数列硬编码到某个 ADC。分数历史让服务在达到迭代上限、检测到振荡或下一步无法改善时，仍能回到实测最好的参数。

### 命令行校准与另存

```powershell
prism calibrate black --yes
prism calibrate white --profile film.json --yes
prism calibrate auto --profile film.json --save-profile calibrated.json --yes
```

校准要求交互终端和 `--yes`。标准输入、标准输出或标准错误被重定向时，以及指定 `--json` 时，命令会拒绝执行。每个实际目标仍须分别输入 `y` 或 `yes`。前两条例子只返回候选参数、前后指标和验证问题，结果中 `saved` 为 `false`。

第三条命令要求 `--profile` 和 `--save-profile` 同时出现。目标必须是已有目录中的新文件，不能指向设置文件。设备状态恢复后，`CreateCalibratedDraft` 复制原配置，仅更新选中通道的校准参数和保存时间。白光校准同步更新当前光源的配置，保留另一光源的校准结果。候选和新文档均通过验证后，终端显示候选、调整前后指标和目标路径，再单独询问是否保存。

明确同意后，`ScanFilmProfileFileService.WriteJsonAsync` 原子写入新的 schema 7 文件。即使目标在预检后出现也不会覆盖。成功时返回 `saved=true` 和 `savedProfile` 绝对路径。原配置文件和本地通道校准库始终不变。拒绝目标或保存提示返回退出码 8，写入失败返回 7。

### 对焦运动与胶片配置工作区

自动对焦服务把动作和观测分开。`MoveTiltAsync` 让两个焦点电机反向走相同步数，`MoveZAsync` 让两个电机同向走相同步数，`WaitForFocusMotorMotionCompleteEventsAsync` 优先等运动完成事件，遇到 `IOException` 时改为轮询 `GetMotionStateAsync`。每次采样失败都会抛出 `IOException`，外层 `catch` 会尝试停止两个焦点电机再继续抛出异常。

胶片配置工作区通过不可变快照发布状态。初始化使用 `SemaphoreSlim` 串行化，并只在工作区仍是默认干净状态时才用仓库内容水合。`UpdateIfUnchanged` 使用 `Interlocked.CompareExchange`，可以避免初始化读取期间覆盖用户已经捕获或暂存的草稿。导出时 `BuildExportDocument` 可以把当前选中通道的最新校准补丁临时写入导出文档，但不会在文件真正写成功前改变工作区状态。仓库自身按 SET-003 使用 schema 2 current document 保存 profile 字典、selected channel 和白光设置，同时接受 schema 1 兼容输入, document save 成功后才通过一个 `Volatile` snapshot 发布完整 generation。

## Control and data flow

```mermaid
flowchart TD
    UI[ScanDebugViewModel] --> CORE[ScanAdjustmentService]
    CLI[AdjustmentCommands] --> CORE
    CORE -->|AutoFocusAsync| AF[ScanAutoFocusService]
    AF --> PROBE[基线与 Z 轴优化] --> TILT[倾斜平衡与第二次 Z 轴优化]
    TILT --> FOCUS[恢复临时采集设置并保留对焦位置]
    CORE -->|CalibrateAsync| CAL[ScanAutoCalibrationService]
    CAL -->|Black / Auto| DARK[确认黑场并调整偏移和增益]
    CAL -->|White| LIGHT[确认白场并调整增益]
    DARK -->|Auto| LIGHT
    DARK -->|Black| RESTORED[恢复原始参数和照明]
    LIGHT --> RESTORED
    RESTORED -->|GUI| PENDING[PendingCalibrationResult]
    PENDING -->|Accept| ACCEPT[应用到设备]
    PENDING -->|Accept and Save| SAVE[应用到设备并保存捕获的通道]
    SAVE --> REPO[ScanCalibrationProfileRepository]
    PENDING -->|Restore / Cancel| DISCARD[结束审核]
    RESTORED -->|CLI| VALID[验证候选]
    VALID -->|默认| REPORT[只返回候选与指标]
    VALID -->|--save-profile| DRAFT[创建独立草稿并验证新文档]
    DRAFT --> REVIEW{确认另存}
    REVIEW -->|同意| FILE[ScanFilmProfileFileService 写入新文件]
    REVIEW -->|拒绝| STOP[退出码 8]
    REPO -->|初始化| WS[ScanFilmProfileWorkspace]
    WS -->|导出| DOC[ScanFilmProfileDocumentService]
```

PageMapping: ScanDebug page command -> ScanDebugViewModel -> ScanAdjustmentService -> ScanAutoCalibrationService and ScanAutoFocusService

扫描调试页在设备恢复后才发布 `PendingCalibrationResult`。审核时检查通道、工作区和设备上下文是否仍然有效。Accept 将候选应用到设备，Accept and Save 还将采集时的通道配置写入 `ScanCalibrationProfileRepository`。Restore 和 Cancel 只结束审核，不再写设备或仓库。

ServiceCoverage: ScanFilmProfileWorkspace

## Dependencies

1. 校准和自动对焦都依赖 `IScanSessionService` 执行扫描、运动、warm up 和停止动作。
2. 校准和自动对焦都依赖 `IScanImageDecoder` 从行缓冲区提取 16 位样本。
3. 校准依赖 `IScanParameterService` 把快照写回设备参数。
4. 配置仓库依赖 `IScanCalibrationProfileStorage` 读写当前和旧版本地配置。
5. 文档服务依赖 Newtonsoft JSON 解析 schema 5/6/7 文档并序列化当前 schema 7 文档。
6. 工作区依赖仓库和文档服务，使用 `TimeProvider` 在导出时写入新的 `SavedAtUtc`。
7. 共享调整服务通过 `IScanIlluminationService` 切换与恢复照明。命令行另存依赖 `IScanFilmProfileDocumentService` 和 `ScanFilmProfileFileService`，无需创建 GUI 工作区。

## State and concurrency

`ScanCalibrationProfileRepository` 有两个门。`_initializeGate` 保证初始化只执行一次，`_writeGate` 保证保存、清除、替换和选中通道写入不会交错。快照通过复制字典返回，调用者拿到的是一致视图，不会直接修改仓库内部字典。current document 存在时优先于 retained legacy keys；legacy migration 只在 current document 缺失时运行。future、malformed 或 payload 无效 document 会让 repository 保持空 state, 不从 legacy keys 生成 stale fallback。

`ScanFilmProfileWorkspace` 用 `Volatile.Read` 发布当前快照，用 `Interlocked.Exchange` 更新普通状态，用 `Interlocked.CompareExchange` 保护初始化水合。脏状态不是单独计数器，而是由当前草稿和基线草稿的内容比较得出。暂存导入失败或 pre-cancelled Apply 时，工作区保留 staged state；独立的校准库同步或替换失败也不会修改 staged state。

校准服务本身按一个会话串行执行。它会记录最佳快照和最近误差，但这些状态只在一次校准调用内部存在。自动对焦也按一次调用维护当前探针，不把运动状态存进共享单例。

## Error handling

校准取消通过 `OperationCanceledException` 传播，用户取消黑场提示会直接中止。采样失败、无法继续改善偏移量、黑场或白场无法收敛都会抛出 `IOException`。黑场 finally 会尽量关闭 warm up，即使关闭失败也不掩盖原始失败。完整自动校准在发布 pending review candidate 前先恢复 original parameters 和 illumination。review-time Restore 和 Cancel 因此只是 no-additional-device-apply 的 state-only terminal transitions, 不再对设备执行额外 apply，也不写 repository；真实设备上的 restoration quality 仍需要 `NEEDS_DEVICE_VALIDATION`。

自动对焦在移动前校验 ROI 和采样行数。开始电机操作后若发生异常，`TryStopFocusMotorsAsync` 会分别尝试停止映射指定的两台电机，并保留原始故障信息。采集设置的恢复由外层 `ScanAdjustmentService` 负责。

配置文件解析返回结构化验证结果，不把所有错误都转成异常。空 JSON、格式错误、未来 schema、缺少必需字段和无效时间戳会返回不可应用结果。仓库写入失败时，测试证明已发布状态不会被失败写入污染；current document 读取失败或 schema 不匹配时也不会回读 legacy 产生 stale fallback。工作区 Apply 在没有 staged import 时返回 `NoStagedImport`；pre-cancelled token 返回 `Canceled` 并保留 staged state；否则同步更新内存 current/baseline、清除 staged state 并返回 `Applied`。Apply 不捕获普通异常，也不访问 repository；校准库同步/替换的 `Canceled` 或 `Failed` 结果属于独立显式操作。

## Test coverage

当前测试项目是 `Host Software/PrismUtility.Core.Tests/PrismUtility.Core.Tests.csproj`，目标框架是 `net8.0-windows10.0.19041.0`，使用 xUnit、Microsoft.NET.Test.Sdk 和 coverlet。与本页最相关的覆盖如下。

| 区域 | 代表性测试文件 | 覆盖点 |
| --- | --- | --- |
| 共享调整服务 | `Host Software/PrismUtility.Core.Tests/ScanAdjustmentServiceTests.cs`, `Host Software/PrismUtility.Core.Tests/ScanDebugWhiteCaptureTests.cs` | 对焦映射、白光源隔离、参数验证和设备状态恢复。 |
| 命令行 | `Host Software/PrismUtility.Cli.Tests/AdjustmentCommandsTests.cs` | 物理目标逐次确认、拒绝与取消时的恢复、默认不保存、候选验证、另存确认和拒绝覆盖。 |
| 胶片配置仓库 | `Host Software/PrismUtility.Core.Tests/ScanCalibrationProfileRepositoryTests.cs` | 初始化归一化、旧配置迁移、快照不可变、保存失败不污染状态、取消不写入。 |
| SET-003 校准仓库 | `Host Software/PrismUtility.Core.Tests/Set003CalibrationProfileRepositoryTests.cs` | schema 1/2 兼容输入、schema 2 保存、legacy-only migration、future/malformed 无 stale fallback、save-before-publish 和完整 generation snapshot；白光兼容另见 `WhiteChannelPersistenceTests.cs`。 |
| 胶片配置兼容行为 | `Host Software/PrismUtility.Core.Tests/ScanCalibrationProfileRepositoryCharacterizationTests.cs` | 角色名 trim 和大小写、黑位小于白位、旧格式迁移后的 ROI 默认值。 |
| 文档服务 | `Host Software/PrismUtility.Core.Tests/ScanFilmProfileDocumentServiceTests.cs`, `Host Software/PrismUtility.Core.Tests/ScanFilmProfileSchemaV6Tests.cs` | schema 5/6 兼容输入与当前 schema 7 归一化、大小写和重复字段契约、无效通道、确定性序列化、稳定验证顺序；schema 7 白光兼容另见 `WhiteChannelPersistenceTests.cs`。 |
| 工作区 | `Host Software/PrismUtility.Core.Tests/ScanFilmProfileWorkspaceTests.cs` | 暂存和丢弃零写入、draft-only Apply 成功/预取消/无暂存、独立校准库同步与确认替换、初始化并发、读取期间突变保护、导出补丁和时间戳。 |
| ScanDebug 胶片档案 workspace | `Host Software/PrismUtility.Core.Tests/FilmProfileSourceContractTests.cs`, `Host Software/PrismUtility.Core.Tests/FilmProfileLocalizationAccessibilityContractTests.cs`, `Host Software/PrismUtility.Core.Tests/ScanDebugFilmProfileOrchestrationSourceTests.cs` | ScanDebug 的 JSON New/Open/Validate/Save、staged review Apply/Discard、current/staged validation、dirty-state 投影和本地化/accessibility source contracts。 |
| 校准状态与候选审查 | `Host Software/PrismUtility.Core.Tests/ScanDebugCalibrationStatusTests.cs`, `Host Software/PrismUtility.Core.Tests/Cal001AutoCalibrationAndFocusTests.cs` | 覆盖 pending candidate review、Accept / Accept and Save / Restore / Cancel、prompt-before-baseline、warm-up-settled before/after metrics、restoration source contracts 和 CAL-001 fake service 算法边界。 |

校准测试通过可控服务验证算法与候选状态；真实照明、设备恢复、物理焦点运动和校准质量需要设备验证。当前测试结果见[项目待办](../TODO.md)，CAL-002 的未归一化 Brenner 语义独立跟踪。

托管回归结果及失败分类见[项目待办](../TODO.md)。真实 scanner、真实照明、真实焦点运动、物理 warm-up、restoration quality、calibration quality 和硬件 smoke 仍需设备验证，不能写成通过。CAL-002 仍保持独立：自动对焦 sharpness 当前按未归一化 Brenner 能量记录，managed tests 只是锁定这个当前行为，不关闭或改变 CAL-002。

`ScanDebugViewModel` 仍拥有 film profile workspace subscription、external snapshot projection、`NewFilmProfile`、`ValidateFilmProfile`、`SaveFilmProfileJson`、`LoadFilmProfileJson`、`ApplyStagedFilmProfileImport`、`DiscardStagedFilmProfileImport`、`SynchronizeFilmProfileDraftFromInputs`、`RefreshFilmProfileWorkspaceProjection`、`ApplyDraftToFields`、current/staged validation issue projection 和 dirty-state projection。胶片档案与 VM-002 测试保护这些现有契约；测试覆盖不代表职责已拆分。CAL-001 的托管算法覆盖与 DNG-001 的原生验证均不依赖先完成 ViewModel 拆分。

## Known issues and solutions

Issue-ID: CAL-AF-PROFILE-001

CAL-001 的托管算法测试缺口已关闭。可控 `IScanSessionService` 和 `IScanImageDecoder` fake 覆盖黑场和白场收敛、黑白振荡最佳采样回退、ROI/宽度边界、扫描失败、取消、焦点 motion timeout、warm-up cleanup、0/2 号焦点电机各路径停止，以及未归一化 Brenner 指标。候选审查测试覆盖 Accept、Accept and Save、Restore、Cancel 的 managed/source contract 行为；当前结果见[项目待办](../TODO.md)。物理 scanner smoke、照明/恢复实测和校准质量仍待设备验证。

Issue-ID: CAL-AF-PROFILE-002

自动对焦当前 sharpness 返回未归一化 Brenner 能量，代码中保留了归一化版本的注释。文档按当前行为记录，不把它描述成归一化指标。解决方向是先用测试锁定目标指标，再决定是否恢复方差归一化。

Issue-ID: CAL-AF-PROFILE-003

工作区导出补丁只在有选中通道时写入导出文档。没有选中通道时不会把临时补丁落到任何角色。调用者需要先确保 `SelectedCalibrationChannel` 代表用户当前正在调校的通道。

Registry links: CAL-AF-PROFILE-001 -> [CAL-001](issues-and-remediation.md#cal-001); CAL-AF-PROFILE-002 -> [CAL-002](issues-and-remediation.md#cal-002); CAL-AF-PROFILE-003 -> [CAL-003](issues-and-remediation.md#cal-003).

## Related source

`Host Software/PRISM Utility.Core/Contracts/Services/IScanAdjustmentService.cs`

`Host Software/PRISM Utility.Core/Services/ScanAdjustmentService.cs`

`Host Software/PRISM Utility.Core/Models/ScanAdjustmentModels.cs`

`Host Software/PRISM Utility/ViewModels/ScanDebugViewModel.cs`

`Host Software/PRISM Utility.Cli/AdjustmentCommands.cs`

`Host Software/PRISM Utility.Core/Services/ScanFilmProfileFileService.cs`

`Host Software/PRISM Utility.Core/Services/ScanAutoCalibrationService.cs`

`Host Software/PRISM Utility.Core/Services/ScanAutoFocusService.cs`

`Host Software/PRISM Utility.Core/Models/ScanDebugModels.cs`

`Host Software/PRISM Utility.Core/Services/ScanCalibrationProfileRepository.cs`

`Host Software/PRISM Utility.Core/Services/ScanFilmProfileDocumentService.cs`

`Host Software/PRISM Utility.Core/Services/ScanFilmProfileWorkspace.cs`

`Host Software/PRISM Utility.Core/Models/ScanFilmProfileWorkspaceModels.cs`

`Host Software/PrismUtility.Core.Tests/ScanCalibrationProfileRepositoryTests.cs`

`Host Software/PrismUtility.Core.Tests/ScanFilmProfileDocumentServiceTests.cs`

`Host Software/PrismUtility.Core.Tests/ScanFilmProfileWorkspaceTests.cs`
