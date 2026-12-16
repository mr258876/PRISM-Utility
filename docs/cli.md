# PRISM 命令行工具

`prism.exe` 面向 Windows x64，使用 .NET 8 运行时。它和 WinUI 共用 Core 的设备会话、扫描准备、校准、对焦、图像处理和日志。运行 CLI 不会启动 WinUI。

## 构建和离线试用

以下 PowerShell 命令从仓库的 `Host Software` 目录执行。使用仓库 `global.json` 指定的 .NET SDK。只做离线检查或输出 RAW、PNG 时可以单独发布 CLI。

```powershell
dotnet publish 'PRISM Utility.Cli' -c Release -r win-x64 --self-contained false -o '.artifacts/cli/win-x64'
$prism = '.\.artifacts\cli\win-x64\prism.exe'
$sample = '.\PrismUtility.Core.Tests\Fixtures\FilmProfile\5207-v5.json'
& $prism --help
& $prism profile validate $sample --json
& $prism profile info $sample
& $prism scan --profile $sample --channels Blue --rows 16 --dry-run --json
```

使用 DNG 时，先按[项目构建说明](../README.md#build)准备 C++ 工具链和 Adobe DNG SDK，运行 `.\tools\build.ps1 -Configuration Release`，再执行上面的发布命令。CLI 项目会复制同配置的 `DngSdkWarpper\x64\Release\DngSdkWarpper.dll`。也可用 `-p:NativeDngSdkDllPath=<绝对路径>` 指定 x64 库。部署时复制整个发布目录。实际 DNG 扫描前会检查动态库和两个导出函数。

`profile validate` 检查文档是否能导入，`profile info` 展示迁移后的内容。支持 v5 至 v7 档案，迁移只在内存中进行。`scan --dry-run` 进一步检查本机 LED 映射、通道校准、颜色选项和行距计划，报告预计原始字节数。以上命令均不枚举或打开 USB 设备。样例只含 Blue 和 Green 校准，直接请求默认四路会因缺少 White 校准失败。示例选择单路 Blue，适合离线验证。

离线预检用首个启用通道的参数估算时序，不验证实时设备限制、写入权限或原生 DLL。实际扫描在持有会话时读取传感器参数，按实时系统时钟、曝光和传输上限生成计划，启动前再核对一次时钟。两次结果可能不同。

## 连接和扫描

```powershell
& $prism device list --json
& $prism device info
& $prism device status
```

`device list` 只枚举 PRISM 的两个 USB 功能。枚举成功但没找到完整的设备时，`scannerPresent` 为 `false`，退出码为 0。`info` 连接后读取传感器参数和单次传输行数上限，`status` 查询当前灯光、电机状态。支持一台扫描仪。连接操作与同版本 WinUI、其他 CLI 进程共享 USB 独占锁。若设备被占用，先在持有设备的进程中断开连接。

以下命令会实际控制设备。换成与设备、胶片和校准通道匹配的档案，确认预检结果后再执行。

```powershell
$film = '.\my-film.json'
& $prism scan --profile $film --format dng --dry-run
& $prism scan --profile $film --format dng --output '.\captures' --json --log-file '.\logs\scan.log'
```

- `--profile` 指定胶片档案。可通过 `--channels Red,Green,Blue` 临时选择通道，候选值为 Red、Green、Blue、IR、White。采集顺序由设备映射决定。可用 `--rows 128` 临时指定行数。
- `--settings` 可指定非打包版的 `LocalSettings.json`。默认读取 `%LOCALAPPDATA%\PRISM_Utility\ApplicationData\LocalSettings.json`，文件不存在时使用 Core 默认值。显式指定不存在的文件会报错。文件的各键值按桌面版规则存放序列化 JSON 字符串。使用 `{}` 可明确选用默认设置。CLI 不读取 MSIX 的独立设置存储，也不会写回设置、档案或校准库。
- 实际采集要提供 `--output`。每次在目标目录下创建唯一的 `scan_<UTC时间>_<ID>` 子目录，图像和 `manifest.json` 全部写入后一起发布。清单包括通道、方向、行数、时序和文件名。失败或取消时清理本次临时目录。
- `--format raw` 为默认值，逐次采集保存未经解码的原始数据。`png` 按桌面版设置合成 RGB 图像，需要 Red、Green、Blue 三路。`dng` 使用档案的 DNG 模式和设备几何设置，可生成多个文件。返回结果会列出文件名及 DNG 对齐诊断。

## 自动对焦与校准

```powershell
& $prism focus auto --profile $film
& $prism calibrate black --profile $film --yes
& $prism calibrate white --profile $film --yes
& $prism calibrate auto --profile $film --yes
```

自动对焦使用 Standard 预设、设备对焦电机映射和档案所选通道的 ROI。对焦会移动电机。校准可省略档案，使用设备当前参数和默认 ROI。校准需要交互式终端及 `--yes`，仍须按提示逐次确认黑场和白场。未确认、重定向标准流或使用 `--json` 会返回 8。结果仅提供校准候选值。退出时程序尝试恢复原有传感器参数和灯光。

## 脚本调用与日志

`--json` 在标准输出写入单个 JSON 对象，包含 `ok`、`command`、`exitCode` 和成功时的 `result` 或失败时的 `error`。验证失败还可提供 `details`。诊断写入标准错误，`--quiet` 关闭控制台日志。`--log-level` 支持 Debug、Info、Warning、Error、Critical，默认 Info。`--log-file` 启用滚动文件日志，文件上限为 10 MiB，保留 4 份备份。建议不同并发任务使用不同日志路径。

```powershell
$response = & $prism profile validate $sample --json --quiet | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw $response.error }
$response.result.channels
```

按 Ctrl+C 或指定 `--timeout <秒>` 会请求取消。清理设备会话和刷新日志可能需要额外时间。

| 退出码 | 含义 |
| --- | --- |
| 0 | 成功 |
| 1 | 其他错误 |
| 2 | 命令、选项或参数错误 |
| 3 | 未检测到扫描仪或连接时设备消失 |
| 4 | 设备被其他 PRISM 进程占用 |
| 5 | 档案、设置或扫描计划无效 |
| 6 | 设备通信、采集、对焦、校准或恢复失败 |
| 7 | 无法准备或写入输出，包括缺失 DNG 库 |
| 8 | 需要人工确认 |
| 130 | 用户取消或超时 |

## 验证

单独运行 `dotnet test 'PrismUtility.Cli.Tests' -p:Platform=x64` 可测试离线命令、模拟设备会话、文件发布、退出码及清理。完整构建和回归通过 `.\tools\build.ps1 -Test` 运行。测试不要求连接扫描仪，实机运动、光路与采集质量仍需在设备上验收。
