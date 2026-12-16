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

`profile validate` 检查文档是否可应用，CLI 会拒绝不完整的编辑草稿、超过 2 MiB 的档案和非法 UTF-8。`profile info` 展示迁移后的内容。支持 v5 至 v7 档案，迁移只在内存中进行。`scan --dry-run` 进一步检查本机 LED 映射、通道校准、颜色选项和行距计划，报告预计原始字节数。以上命令均不枚举或打开 USB 设备。样例只含 Blue 和 Green 校准，直接请求默认四路会因缺少 White 校准失败。示例选择单路 Blue，适合离线验证。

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
- `--settings` 可指定非打包版的 `LocalSettings.json`。默认读取 `%LOCALAPPDATA%\PRISM_Utility\ApplicationData\LocalSettings.json`，文件不存在时使用 Core 默认值。显式指定不存在的文件会报错。文件的各键值按桌面版规则存放序列化 JSON 字符串。使用 `{}` 可明确选用默认设置。CLI 不读取 MSIX 的独立设置存储，也不会写回设置、输入档案或校准库。
- 实际采集要提供 `--output`。每次在目标目录下创建唯一的 `scan_<UTC时间>_<ID>` 子目录，图像和 `manifest.json` 全部写入后一起发布。清单包括通道、方向、行数、时序和文件名。失败或取消时清理本次临时目录。
- `--format raw` 为默认值，逐次采集保存未经解码的原始数据。`png` 按桌面版设置合成 RGB 图像，需要 Red、Green、Blue 三路。`dng` 使用档案的 DNG 模式和设备几何设置，可生成多个文件。返回结果会列出文件名及 DNG 对齐诊断。

## 试扫描与直接采集

```powershell
& $prism capture trial --profile $sample --channels Blue --rows 16 --dry-run --json
```

`capture trial` 支持与 `scan` 相同的选项。去掉 `--dry-run` 并提供 `--output` 后会按档案切换照明和通道参数，实际读取图像，全程禁用走片。结束或取消时尝试恢复原来的 CCD 参数。预检结果和输出清单中的 `enableMotorTransport` 为 `false`。

试扫描、直接采集和正式扫描开始前都会检查三台电机。状态不完整、仍在运动或有待执行步数时，命令拒绝开始采集。连续采集会在每帧开始前重新检查。

以下两条命令会直接使用设备当前的 CCD 参数和照明，各帧保持原位。它们无需档案，不主动切换灯光或驱动电机。

```powershell
& $prism capture single --rows 16 --output '.\captures'
& $prism capture continuous --rows 16 --count 5 --format dng --output '.\captures'
```

直接采集默认保存 RAW，也可用 `--format dng` 保存单色 DNG。连续采集需要正整数帧数。每帧写完图像和清单后再读下一帧，取消或失败时保留已经完成的目录。

## 批量扫描

[示例任务文件](cli-batch.example.json)使用仓库自带的档案，先试扫两次 Blue，再试扫一次 Green 和 Blue。以下命令离线预检这三次采集。

```powershell
& $prism batch --file '.\docs\cli-batch.example.json' --dry-run --json
```

任务文件使用 UTF-8 JSON，最大 2 MiB。以下是使用自有档案的最小示例。

```json
{
  "version": 1,
  "jobs": [
    { "profile": "my-film.json", "channels": ["Blue"], "rows": 16, "repeat": 2, "trial": true }
  ]
}
```

- `profile` 必填，相对路径从任务文件所在目录解析。`channels` 和 `rows` 临时覆盖档案值。`format` 默认为 `raw`，也可选 `png` 或 `dng`。
- **省略 `trial` 或设为 `false` 会执行正式扫描并走片。** `repeat` 默认 1，所有任务合计最多 1,000 次。任务列表不能为空，未知或重复字段会导致预检失败。
- 实际运行用 `& $prism batch --file '.\jobs.json' --output '.\captures' --json`。程序先读取全部档案，再独占设备并用实时参数检查所有计划，随后按顺序执行。每次采集后尝试恢复原有 CCD 参数。
- 运行遇错即停，已完成的目录会保留。成功时 `result.completed` 列出每次采集的任务序号、重复序号和输出结果。执行某次采集或导出失败时，可从 `details.completed` 查到之前的结果。取消时以磁盘上的完整目录为准。

## 自动对焦与校准

```powershell
& $prism focus auto --profile $film
& $prism calibrate black --profile $film --yes
& $prism calibrate white --profile $film --yes
& $prism calibrate auto --profile $film --yes --save-profile '.\my-film-calibrated.json'
```

自动对焦使用 Standard 预设、设备对焦电机映射和档案所选通道的 ROI。对焦会移动电机。校准可省略档案，使用设备当前参数和默认 ROI。校准需要交互式终端及 `--yes`，仍须按提示逐次确认黑场和白场。未确认、重定向标准流或使用 `--json` 会返回 8。程序先恢复传感器参数和灯光，再返回校准候选值。对焦电机的位置会保留。

默认不保存校准结果。提供 `--profile` 和 `--save-profile` 后，终端会显示所选通道的候选参数、校准前后指标，并单独询问是否保存。确认后仅更新所选通道，另存为新档案。目标目录必须存在，不能覆盖已有文件。

## 工程调试

下列查询只读取设备状态。完整参数可用 `& $prism --help` 查看。

```powershell
& $prism motor status --motor 1 --json
& $prism led status --json
& $prism ccd read --json
```

手动修改会影响设备后续工作。启用、禁用、移动电机及写入 LED、CCD 参数都要求显式传入 `--yes`。停止电机和关灯无需确认，仍须取得设备独占权。要打断正在运行的命令，请在原终端按 Ctrl+C。

| 命令 | 参数和行为 |
| --- | --- |
| `motor status`、`motor enable`、`motor disable`、`motor stop` | `--motor` 使用 1 至 3，只有查询时可以省略以读取全部电机。 |
| `motor move` | 指定 `--motor`、正整数 `--steps`、`--direction forward` 或 `reverse`、至少 750 的 `--interval-ns`。正向对应 Dir1。电机须已启用且空闲，命令会等待运动完成，取消时尝试停机。 |
| `led set`、`led off` | 设置时 `--levels` 接受四个逗号分隔的 0 到 65535 整数。必填的 `--steady-mask` 和可选的 `--sync-mask` 为 0 到 15 的十进制掩码，不能重叠。启用同步时同时传入四个 `--pulse-clocks`，同步通道至少为 2。关灯无需参数。 |
| `ccd write` | 至少指定一项。曝光 `--exposure-ticks` 为 0 到 65535，时钟 `--clock-khz` 为 30000 到 200000，`--adc1-offset`、`--adc2-offset` 为 −255 到 255，`--adc1-gain`、`--adc2-gain` 为 0 到 63。未指定项保持当前值。 |

LED 和 CCD 参数写入后会读回核对，失败时尝试恢复。若提示恢复失败，请先检查设备当前状态。

## 脚本调用与日志

`--json` 在标准输出写入单个 JSON 对象，包含 `ok`、`command`、`exitCode` 和成功时的 `result` 或失败时的 `error`。验证失败还可提供 `details`。诊断写入标准错误，`--quiet` 关闭控制台日志。`--log-level` 支持 Debug、Info、Warning、Error、Critical，默认 Info。`--log-file` 启用滚动文件日志，文件上限为 10 MiB，保留 4 份备份。日志及其轮转备份路径不能与任务、档案、校准输出或设置文件重合。建议不同并发任务使用不同日志路径。

```powershell
$response = & $prism profile validate $sample --json --quiet | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw $response.error }
$response.result.channels
```

按 Ctrl+C 或指定 `--timeout <秒>` 会请求取消。清理设备会话和刷新日志可能需要额外时间。若取消时恢复 CCD 参数或停止电机失败，命令会报告设备错误，退出码为 6。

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
