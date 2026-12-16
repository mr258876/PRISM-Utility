# 日志、本地化和主题架构

## Scope and non-responsibilities

本文说明 PRISM Utility 的日志来源、输出位置与级别筛选，以及本地化、语言选择、主题和标题栏的更新机制。

本文说明哪些扫描和 USB 诊断可以在应用中查到。具体协议见[扫描协议与执行](scan-protocol-and-execution.md)。

## Functionality

### 日志从哪里来

[App](../../PRISM%20Utility/App.xaml.cs) 将 [PrismLogService](../../PRISM%20Utility.Core/Services/PrismLogService.cs) 注册为单例。Core 和 WinUI 通过 [IPrismLogger](../../PRISM%20Utility.Core/Contracts/Services/IPrismLogger.cs) 写入同一实例。日志面板通过 [IPrismLogService](../../PRISM%20Utility.Core/Contracts/Services/IPrismLogService.cs) 读取近期记录和订阅变更。关闭面板不会影响采集和文件写入。

[CLI](../../PRISM%20Utility.Cli/CliApplication.cs) 在自己的进程内创建 `PrismLogService` 并注册相同的两个接口。WinUI 和 CLI 共享日志格式和分级规则，各自维护近期记录。CLI 的 `--log-level` 默认是 `Info`，低于阈值的记录会在入队前跳过。WinUI 默认从 `Debug` 开始收集，面板筛选只改变显示。

| 级别 | 适用情况 | 常见来源 |
| --- | --- | --- |
| `Debug` | 导航耗时、USB 读写与 ACK 等排查细节 | `Navigation`、`Scan.Diagnostic` |
| `Info` | 任务开始、完成和输出成功 | `Scan.Workflow`、`Scan.Output` |
| `Warning` | 操作取消、配置回退、可恢复的清理异常 | `Scan.Calibration`、`Scan.Autofocus`、`App.Shutdown` |
| `Error` | 业务失败、USB 刷新失败、设置保存失败 | `Scan.Workflow`、`UsbDeviceCatalog`、`Settings.Persistence` |
| `Critical` | WinUI 未处理异常 | `WinUI.UnhandledException` |

调用方指定级别。[面板](../../PRISM%20Utility/Helpers/LogEntryPresentation.cs) 只本地化级别名称，语言和消息关键词不会改变级别。取消扫描时，工作流记录 `Warning`。更新页面状态和输出摘要不会再为同一段文字各写一条日志。

### 新增日志

在需要记录事件的服务中注入 `IPrismLogger`。写入时使用稳定的来源名称，将原始异常作为参数传入，便于查询堆栈和内部异常。`TryLog` 适合错误处理和清理路径，记录器异常不会覆盖原始错误。

```csharp
logger.Log(PrismLogLevel.Info, "Scan.Output", "Export completed.");
logger.TryLog(PrismLogLevel.Error, "Scan.Output", "Export failed.", exception);
```

[PrismLogContext.BeginRun](../../PRISM%20Utility.Core/Services/PrismLogContext.cs) 在当前异步调用链中建立运行 ID，作用域结束后恢复外层 ID。工作流及自动对焦、校准会复用上层 ID，独立调用会自行建立作用域。按 `[run=…]` 搜索可以关联一次操作的多轮采集。对于不传递执行上下文的后台回调，排队前保存 ID，写入时显式传给 `runId`。

### 本地化和主题

本地化使用 WinUI/Windows App SDK 的 `ResourceLoader`。`ResourceExtensions.GetLocalized` 和 `GetLocalizedOrFallback` 从 `ResourceLoader.GetString(resourceKey)` 读取字符串。缺失资源在 debug build 返回 `!!key!!`，release build 返回 key。带 fallback 的方法返回调用方传入的 fallback。

语言选择由 `LanguageSelectorService` 管理。它支持 `system`、`en-US` 和 `zh-CN`。`system` 会检查 `GlobalizationPreferences.Languages`，优先匹配 `zh` 或 `en`，否则回退 `en-US`。应用语言通过 `ApplicationLanguages.PrimaryLanguageOverride` 和 .NET `CultureInfo` 当前文化设置生效。

扫描运行消息本地化由 `ScanRuntimeMessageLocalizer` 完成。它把服务层英文状态字符串和部分正则形态映射到 `Scan_Runtime_` 或 `ScanDebug_Runtime_` 资源 key。未匹配文本原样返回。

主题由 `ThemeSelectorService` 管理。它读取和保存 `AppBackgroundRequestedTheme`，把 `ElementTheme` 应用到 `App.MainWindow.Content` 的 root element，然后调用 `TitleBarHelper.UpdateTitleBar` 更新标题栏按钮颜色。`MainWindow` 构造时设置窗口图标和标题，系统主题变化时通过 `UISettings.ColorValuesChanged` 派发到 UI 线程并调用 `TitleBarHelper.ApplySystemThemeToCaptionButtons`。

## Key entry points

- `PrismLogSettingsService.InitializeAsync`，读取 console mirror 和 file log 开关。
- `PrismLogSettingsService.SetDebugConsoleEnabledAsync` 和 `SetFileLogEnabledAsync`，保存日志开关。
- `PrismLogService.Log` 写入带级别、来源、消息、运行 ID 和异常详情的记录。
- `PrismLogService.RecentEntries` 和 `EntryMirrored`，提供内存消费者入口。
- [LogViewModel](../../PRISM%20Utility/ViewModels/LogViewModel.cs) 的 `Activate` 和 `Deactivate` 管理订阅、快照和重新打开面板时的刷新。
- `ResourceExtensions.GetLocalized`、`GetLocalizedOrFallback`、`GetLocalizedFormat`、`GetLocalizedFormatOrFallback`，提供资源读取扩展方法。
- `ResourceExtensions.ResetResourceLoader`，语言切换后重建 resource loader。
- `ScanRuntimeMessageLocalizer.LocalizeScanViewStatus` 和 `LocalizeScanDebugStatus`，映射运行状态消息。
- `LanguageSelectorService.InitializeAsync`、`ApplyLanguageAsync`、`SetLanguageAsync`，加载、应用和保存语言。
- `ThemeSelectorService.InitializeAsync`、`SetThemeAsync`、`SetRequestedThemeAsync`，加载和应用主题。
- `TitleBarHelper.UpdateTitleBar` 和 `ApplySystemThemeToCaptionButtons`，更新标题栏颜色。
- `App.OnLaunched`，启动时应用语言、初始化日志设置并调用 activation。
- `ActivationService.InitializeAsync` 和 `StartupAsync`，分别负责启动阶段主题加载和主题应用。
- `NavigationTimingLogger.Write` 默认使用 `Debug`，缺少导航路由时使用 `Warning`。

## Implementation mechanism

记录使用本地时间，格式为 `[yyyy-MM-dd HH:mm:ss.fff] [级别] [来源] [run=运行ID] 消息`。没有运行 ID 时省略对应部分，异常详情另起一行。空白消息且没有异常时跳过。服务先保留近期记录，安排所选输出，再通过 `EntryMirrored` 通知订阅者。

| 位置 | 默认行为 | 范围和保留方式 |
| --- | --- | --- |
| 主窗口底部 → 日志 | 持续收集 | 当前进程最近 500 条。关闭面板后仍收集，重新打开从内存读取，重启后不从文件恢复 |
| 设置 → 工程调试 → 调试控制台 | 关闭 | 开启后对新条目调用 `Debug.WriteLine` 和 `Trace.WriteLine` |
| 设置 → 工程调试 → 本地日志文件 | 关闭 | 开启后异步追加新条目，不补写已有记录。按 UTF-8 字节数轮转，默认 10 MiB，保留最近 4 份备份 |

CLI 将命令结果或 JSON 写入标准输出，将 `EntryMirrored` 日志写入标准错误。`--quiet` 停止转发普通日志，失败信息仍可输出。指定 `--log-file` 时，CLI 将日志追加到该路径，沿用文件轮转规则，不改写 WinUI 的日志设置。

WinUI 默认文件在 `%LOCALAPPDATA%\PRISM_Utility\ApplicationData\Logs\DebugOutput.log`。[ApplicationDataPathResolver](../../PRISM%20Utility.Core/Helpers/ApplicationDataPathResolver.cs) 根据 [appsettings.json](../../PRISM%20Utility/appsettings.json) 中的 `LocalSettingsOptions.ApplicationDataFolder` 解析根目录。[PrismLogSettingsService](../../PRISM%20Utility.Core/Services/PrismLogSettingsService.cs) 初始化时读取 `DebugConsoleMirrorEnabled` 和 `DebugFileLogEnabled`，缺省值均为 `false`。更改开关时先保存本地设置，成功后更新服务属性。

下一条写入会使非空文件超过阈值时，服务先轮转文件。`DebugOutput.log.1` 是最新备份，`.4` 是最早备份。单条超长记录保持完整，允许超过阈值。

[LogPage](../../PRISM%20Utility/Views/LogPage.xaml.cs) 加载时激活 ViewModel，卸载时解除订阅。页面按文本和级别联合筛选，暂停跟随只停止自动滚动。“复制可见错误”复制筛选结果中的错误及严重错误。“清空日志”同时清除服务和页面的近期记录，包括筛选隐藏的条目，保留磁盘文件。

`ResourceExtensions` 用静态 `ResourceLoader` 和 `ResourceLoaderGate`。每次读取都在 lock 内调用 `ResourceLoader.GetString`。`ResetResourceLoader` 替换静态 loader，配合语言切换使用。`Host Software/PRISM Utility/Strings/en-us/Resources.resw` 和 `Host Software/PRISM Utility/Strings/zh-CN/Resources.resw` 都包含 `AppDisplayName`、`Settings_Theme.Text`、`Settings_Language.Text`、`Settings_Language_System`、`Settings_Language_English`、`Settings_Language_SimplifiedChinese`，也包含大量 `Scan_Runtime_` 和 `ScanDebug_Runtime_` key。

`LanguageSelectorService.SetLanguageAsync` 先 normalize 输入，再设置 `CurrentLanguage`、调用 `ApplyLanguage`、保存 `AppRequestedLanguage`，最后 `RefreshShellAsync`。`RefreshShellAsync` 将 `App.MainWindow.Content` 替换为新的 `ShellPage`，把标题设为 `"AppDisplayName".GetLocalized()`，重新应用主题，导航到 `SettingsViewModel`，然后激活窗口。

`ThemeSelectorService.LoadThemeFromSettingsAsync` 读取字符串并 `Enum.TryParse` 成 `ElementTheme`。保存时写入 `theme.ToString()`。`TitleBarHelper.UpdateTitleBar` 在 `ExtendsContentIntoTitleBar` 为 true 时，根据显式主题、系统背景或应用主题设置 caption button foreground、hover、pressed 和背景颜色。它还通过 `SendMessage` 触发标题栏刷新。

## Control and data flow

```mermaid
flowchart TD
    Core[Core 业务服务] --> Logger[IPrismLogger]
    UI[WinUI 与 ViewModel] --> Logger
    CLI[CLI 命令] --> Logger
    Logger --> Log[PrismLogService]
    Log --> Memory[RecentEntries]
    Log -->|启用调试输出| DebugTrace[Debug 与 Trace]
    Log -->|启用文件| FileLog[异步追加与轮转]
    Log -->|CLI 订阅 EntryMirrored| Stderr[标准错误]
    Log -->|WinUI 订阅 EntryMirrored| Dispatch[UI Dispatcher 合并刷新]
    Dispatch --> LogVm[LogViewModel]
    Memory -->|最新快照| LogVm
    LogVm --> Panel[LogPage 搜索与筛选]
    Core -->|onStatus 和进度| Status[UI 本地化显示]
```

[扫描执行器](../../PRISM%20Utility.Core/Services/ScanExecutionRunner.cs) 和 [工作流](../../PRISM%20Utility.Core/Services/ScanWorkflowService.cs) 在 Core 内部记录事件。自动对焦和校准的内部采集也走这条路径。保留 `onDiagnostic` 供其他调用方观察原始诊断，应用不再将它转发回日志服务。WinUI 仍使用 `onStatus` 和进度回调更新显示。

[共享图像输出服务](../../PRISM%20Utility.Core/Services/ScanImageOutputService.cs) 以 `Scan.Alignment` 为来源记录对齐诊断。保留可用图像时记为 `Warning`，无可用缓冲时记为 `Error`。预览、PNG 合成和 DNG 导出共用此规则。

```mermaid
flowchart TD
    SettingsPage[SettingsViewModel] --> Language[LanguageSelectorService]
    SettingsPage --> Theme[ThemeSelectorService]
    Language --> Resources[ResourceExtensions ResourceLoader]
    Language --> ShellRefresh[Replace ShellPage and navigate Settings]
    Theme --> RootTheme[FrameworkElement.RequestedTheme]
    Theme --> TitleBar[TitleBarHelper]
    MainWindow[MainWindow UISettings.ColorValuesChanged] --> TitleBar
```

启动路径是 `App.OnLaunched` 先调用 `ILanguageSelectorService.InitializeAsync` 和 `ApplyLanguageAsync`，再初始化 `IPrismLogSettingsService`，最后调用 `IActivationService.ActivateAsync`。`ActivationService.InitializeAsync` 调用 `_themeSelectorService.InitializeAsync` 加载主题，`StartupAsync` 调用 `_themeSelectorService.SetRequestedThemeAsync` 应用主题。设置页构造函数异步加载语言、日志、传输和色彩设置。用户切换语言时，服务刷新 culture、resource loader、Shell 和主题。用户切换主题时，服务立即修改 root requested theme 并保存设置。

## Dependencies

- `Host Software/PRISM Utility/App.xaml.cs` 注册日志、语言、主题和本地设置服务，并在启动时调用它们。
- `Host Software/PRISM Utility/ViewModels/SettingsViewModel.cs` 暴露日志开关、语言列表和主题命令。
- `Host Software/PRISM Utility.Core/Services/PrismLogSettingsService.cs` 依赖 `ILocalSettingsService`。
- `Host Software/PRISM Utility.Core/Services/PrismLogService.cs` 依赖 `IPrismLogSettingsService`，应用将 `LocalSettingsOptions.ApplicationDataFolder` 传给构造函数。
- `Host Software/PRISM Utility/Services/LanguageSelectorService.cs` 依赖 `ILocalSettingsService`、`IThemeSelectorService`、`ShellPage`、`SettingsViewModel` 和 navigation service。
- `Host Software/PRISM Utility/Services/ThemeSelectorService.cs` 依赖 `ILocalSettingsService`、`App.MainWindow` 和 `TitleBarHelper`。
- `Host Software/PRISM Utility/Helpers/ResourceExtensions.cs` 依赖 `Microsoft.Windows.ApplicationModel.Resources.ResourceLoader`。
- `Host Software/PRISM Utility/Helpers/ScanRuntimeMessageLocalizer.cs` 依赖 `ResourceExtensions` 的 string extension methods。
- `Host Software/PRISM Utility/Helpers/TitleBarHelper.cs` 依赖 WinUI theme、`UISettings`、`AppWindow.TitleBar` 和 user32 `SendMessage`。
- `Host Software/PRISM Utility/Helpers/NavigationTimingLogger.cs` 与 `ResourceExtensions` 在应用启动时获得同一个 `IPrismLogger`。
- `Host Software/PRISM Utility/Services/ActivationService.cs` 依赖 `IThemeSelectorService`，负责 activation 前加载主题和 activation 后应用主题。
- `Host Software/PRISM Utility/Strings/en-us/Resources.resw` 与 `Host Software/PRISM Utility/Strings/zh-CN/Resources.resw` 是当前资源文件。

## State and concurrency

`_recentEntriesGate` 保护内存列表，`_appendWorkGate` 保护待写任务和关闭状态。默认写入器按排队顺序串行追加文件。调用方可以通过 `FlushAsync` 等待调用时已接收的写入任务。`ShutdownAsync` 停止接收新文件写入并等待已接收的任务，后续调用仍可更新内存和通知订阅者。应用清理扫描器后给日志服务关闭预留 2 秒，超时仅结束调用方的等待。

`PrismLogSettingsService` 用 `_initializeGate` 保证只初始化一次。两个开关使用 `volatile` 字段，设置持久化成功后更新，后台写入时分别读取。

`ResourceExtensions` 对静态 `ResourceLoader` 的读取和重置使用同一 lock。`LanguageSelectorService` 的初始化也用 `_initializeGate`。语言切换后刷新 Shell 是较重操作，会替换 `App.MainWindow.Content` 并导航回 Settings。风险是正在进行的页面状态和订阅需要由各 ViewModel 生命周期自行处理，本文不声称 shell refresh 会保留所有页面状态。

`MainWindow.Settings_ColorValuesChanged` 注释说明回调来自非 UI 线程，所以用 dispatcher queue `TryEnqueue` 回到当前 app 线程。源码没有检查 `TryEnqueue` 返回值。

## Error handling

文件追加失败、关闭后拒绝追加、订阅者抛出异常时，服务通过 `ReportDiagnostic` 报告，默认调用 `Debugger.Log`。这类错误不会再次进入日志服务。单个订阅者失败不影响其他订阅者。文件写入失败后对应任务仍可结束，因此 `FlushAsync` 完成只表明等待已结束，无法证明每条消息都写入成功。

`ResourceExtensions` 在资源缺失或加载异常时使用回退文本，并记录 `UI.Resources` 警告。每次重置资源加载器前，同一个键只报告一次，避免日志页本身缺少资源导致循环刷新。

`LanguageSelectorService.NormalizeLanguageTag` 对未知 language tag 回退 `en-US`。SET-005 后, `SettingsViewModel.OnSelectedLanguageChanged` 不再直接 fire and forget 调用 `SetLanguageAsync`; 它通过 `SettingsSaveCoordinator` 排队保存, latest failure 先写 `Settings.Persistence` diagnostic, 再经 UI dispatcher rollback language state 并显示既有 Settings persistence InfoBar。

`ThemeSelectorService.SetThemeAsync` 也没有本地 catch。SET-005 后, `SettingsViewModel.SwitchThemeCommand` await coordinator-backed operation result, failure 走同一 diagnostic、rollback 和 InfoBar 路径。debug、transfer 和 color settings 也使用同一 per-scope result model。

`App.App_UnhandledException` 调用 [UnhandledExceptionReporter.Report](../../PRISM%20Utility.Core/Services/UnhandledExceptionReporter.cs)，仅当调用日志服务抛出异常时才尝试 `Debug` 和 `Trace`。处理器没有设置 `Handled`，进程异常退出前的文件写入也没有保证。

## Test coverage

[PrismLogServiceTests](../../PrismUtility.Core.Tests/PrismLogServiceTests.cs) 覆盖五级日志、运行 ID、文件开关和轮转。[CoreServiceLoggingTests](../../PrismUtility.Core.Tests/CoreServiceLoggingTests.cs) 和 [ScanOperationLoggingTests](../../PrismUtility.Core.Tests/ScanOperationLoggingTests.cs) 验证设置、USB、扫描、校准和异常隔离。

[LogViewModelTests](../../PrismUtility.Core.Tests/LogViewModelTests.cs) 覆盖按级别显示、批量刷新、联合筛选、复制可见错误、重新订阅和清空后忽略已排队的通知。

[Log001DebugOutputMirrorLifecycleTests](../../PrismUtility.Core.Tests/Log001DebugOutputMirrorLifecycleTests.cs) 检查顺序追加、写入失败、等待范围、重复关闭、超时、同线程重入和扫描器先于日志服务关闭的顺序。[Log002DebugOutputMirrorTests](../../PrismUtility.Core.Tests/Log002DebugOutputMirrorTests.cs) 检查通知次序、订阅者异常隔离和诊断回调失败。SET-002 覆盖设置和日志的路径解析，SET-005 覆盖设置保存及错误反馈，APP-001 覆盖顶层异常报告。当前结果见[项目待办](../TODO.md)。

项目质量门应在发布前补充应用 UI smoke，至少覆盖日志开关、语言切换、主题切换和顶层异常呈现。文档验证流程覆盖本文件结构、Mermaid、本地链接和源码路径，并用 `MissingServiceCoverage` self-test 约束服务覆盖标记。

## Known issues and solutions

Issue-ID: LOGGING-LOCALIZATION-THEME-001

LOG-001 已关闭。服务在通知订阅者前跟踪待写任务。重复调用 `ShutdownAsync` 共用同一次关闭操作，同线程诊断回调重入时会跳过等待以避免死锁。

Issue-ID: LOGGING-LOCALIZATION-THEME-002

LOG-002 已关闭。`EntryMirrored` 的订阅者和异常报告回调即使抛出异常，也不会中断后续订阅者的通知。持久化行为由 LOG-001 单独跟踪。

Issue-ID: LOGGING-LOCALIZATION-THEME-003

事实: `App_UnhandledException` 已把顶层异常送入 reporter，reporter 尝试记录 `Critical`，出错时回退到 Debug 和 Trace，且不会向外抛出。APP-001 的 live WinUI controlled-event smoke 仍待独立运行验证。建议: 后续如果需要用户可见 fatal error 或 handled 策略，应单独设计并验证。

Issue-ID: LOGGING-LOCALIZATION-THEME-004

事实: 语言切换会替换 Shell，并导航到 Settings。建议: 把此行为视为完整 shell refresh，记录用户状态丢失风险。不要把它描述为轻量热替换。

Issue-ID: LOGGING-LOCALIZATION-THEME-005

事实: SET-005 已关闭。`SettingsViewModel` 对语言和多个设置保存不再使用未观察 fire and forget 属性回调；owner-scoped `SettingsSaveCoordinator` 管理 language、theme、debug、transfer 和 color 五个 family 以及 restore/default 命令。latest failure 先写 mirror diagnostic, 再经 UI dispatcher rollback 并显示既有 Settings persistence InfoBar。错误 InfoBar 的实际渲染和可访问性仍待 WinUI 验证。建议: 新增 setting family 时接入同一 coordinator 和 per-scope error model。

Issue-ID: LOGGING-LOCALIZATION-THEME-006

事实: `MainWindow.Settings_ColorValuesChanged` 忽略 `dispatcherQueue.TryEnqueue` 返回值。建议: 如果标题栏颜色一致性成为问题，应记录派发失败路径或在窗口关闭期间忽略。

Issue-ID: LOGGING-LOCALIZATION-THEME-007

事实: 启动时主题不是只由 `App.OnLaunched` 直接完成；`ActivationService.InitializeAsync` 加载主题，`ActivationService.StartupAsync` 应用主题。建议: 后续改启动顺序时把 activation 服务纳入验证范围。

Issue-ID: LOGGING-LOCALIZATION-THEME-008

LOG-006 的导航、USB 和关闭诊断已接入统一入口。日志服务自身出错或关闭后的应急输出使用调试器，避免递归记录。启用 `PRISM_VISUAL_QA` 时，验收工具仍保留独立的 `native-diagnostics.log`。

Registry links: LOGGING-LOCALIZATION-THEME-001 -> [LOG-001](issues-and-remediation.md#log-001); LOGGING-LOCALIZATION-THEME-002 -> [LOG-002](issues-and-remediation.md#log-002); LOGGING-LOCALIZATION-THEME-003 -> [APP-001](issues-and-remediation.md#app-001); LOGGING-LOCALIZATION-THEME-004 -> [LOG-004](issues-and-remediation.md#log-004); LOGGING-LOCALIZATION-THEME-005 -> [SET-005](issues-and-remediation.md#set-005); LOGGING-LOCALIZATION-THEME-006 -> [LOG-003](issues-and-remediation.md#log-003); LOGGING-LOCALIZATION-THEME-007 -> [LOG-005](issues-and-remediation.md#log-005); LOGGING-LOCALIZATION-THEME-008 -> [LOG-006](issues-and-remediation.md#log-006).

## Related source

- `Host Software/PRISM Utility.Core/Services/PrismLogSettingsService.cs`
- `Host Software/PRISM Utility.Core/Services/PrismLogService.cs`
- `Host Software/PRISM Utility/Services/LanguageSelectorService.cs`
- `Host Software/PRISM Utility/Services/ThemeSelectorService.cs`
- `Host Software/PRISM Utility/Helpers/ResourceExtensions.cs`
- `Host Software/PRISM Utility/Helpers/ScanRuntimeMessageLocalizer.cs`
- `Host Software/PRISM Utility/Helpers/TitleBarHelper.cs`
- `Host Software/PRISM Utility/MainWindow.xaml.cs`
- `Host Software/PRISM Utility/App.xaml.cs`
- `Host Software/PRISM Utility/Services/ActivationService.cs`
- `Host Software/PRISM Utility/ViewModels/SettingsViewModel.cs`
- `Host Software/PRISM Utility/Helpers/NavigationTimingLogger.cs`
- `Host Software/PRISM Utility/Strings/en-us/Resources.resw`
- `Host Software/PRISM Utility/Strings/zh-CN/Resources.resw`
