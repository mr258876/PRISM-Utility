# 原型布局迁入 WinUI 3

本次界面以已确认的 PRISM 工作台原型为参照：
https://prism-workbench-demo-258876.shirokonae.chatgpt.site

实现使用现有 WinUI 3 页面、ViewModel、扫描会话和原生输出服务。网页原型中的合成图像、虚拟设备和模拟文件不会进入桌面应用。

## 工作区与共用状态

主导航为调校、扫描、结果；日志和设置位于导航下方。应用默认进入调校。原有类型化导航和旧设备设置路由仍然保留，设备设置路由定位到同一个设置编辑器。

方案栏和任务条属于主窗口。调校与正式扫描使用各自的长期存活 ViewModel，窗口关闭时统一清理实际创建的实例。导航、关闭日志、关闭侧面板只改变可见界面。停止任务通过运行任务的原有取消命令执行。

| 内容 | 界面位置与行为 |
| --- | --- |
| 当前方案、保存状态、文件操作 | 共用方案栏；保存和导入继续使用实际方案服务 |
| 调校任务 | 曝光、黑白场、对焦、运动四个入口 |
| 图像采样 | 预览下方的公共控制；当前通道或明确指定的通道 |
| 正式扫描参数 | 扫描工作区，与临时试采样设置分开 |
| 已采集结果 | 结果工作区；预览和输出使用该次采集保存的来源 |
| 设备及应用配置 | 完整设置页，分类切换保留同一设备草稿 |
| 日志 | 主窗口底部停靠区域 |
| 修改、配置问题、导入检查 | 主窗口侧面板 |
| 连接与方案选择 | 依附入口的 Flyout |
| 丢弃未保存修改等决定 | 小型 ContentDialog |

## 调校与运动

曝光页统一编辑通道的 LED 亮度、曝光时间、ADC 增益与偏移。黑白场、对焦和运动需要调整曝光时跳转到同一编辑器。预览下的试采样可选单次、连续或送片，有独立的行数和通道。送片时沿用当前传送参数。正式计划的参与通道、行数、步距和方向在扫描页编辑。

任务 Tab 与当前编辑通道共用一条工具栏。R/G/B/W/IR 选择作用于调校会话中的通道参数和“当前通道”试采样，电机轴选择留在运动参数内。通道选择不会排成四个任务下的第二级页签。

黑白场将曝光摘要、校准方式、有效/遮光范围、校准操作和对应问题直接呈现在同一编辑区域。原来的“校准步骤”弹出菜单、“查看问题”切换页、“列采样”和“编辑校准范围”大折叠已移除。常用曝光参数与 ADC 输入直接排列；低频参考值和通道预设集中在曝光页。取样填入黑白参考与应用使用一套入口，重复的列采样保存按钮不再保留。

运动参数位于预览右侧，三轴状态紧接其下。紧凑状态行保留选轴、使能和单轴停止，并与参数编辑联动。协议没有绝对位置反馈，因此显示真实的运行状态和剩余步数，不显示原型中的模拟绝对位置。

已有 RAW 观察、ROI、黑白场校准、对焦、White 光源和工程操作继续使用既有设备命令。校准准备提示可在主窗口内处理，离开调校页不会丢失等待中的任务。

## 结果与输出

结果页和扫描页共享扫描服务，但结果页拥有独立的选中采集及预览投影。开始下一次扫描不会把旧结果的曝光、通道或校准来源改成当前编辑值。

结果历史保存在当前会话内。宽窄布局下均可通过采集时间、行数和通道区分历史记录。PNG/DNG 使用所选采集及其输出选项。调校页打开样张 DNG 输出面板时固定当时观察的采集，包括冻结画面和 A 基线；面板显示采集编号和通道。

## 验证与构建

完整发行构建继续使用仓库原有入口，并要求本地 Adobe DNG SDK 与原生桥：

```powershell
.\tools\build.ps1 -Test
```

界面编译检查可以单独运行，不打包或验证 DNG 原生桥：

```powershell
msbuild 'PRISM Utility/PrismUtility.csproj' /restore /m /p:Configuration=Debug /p:Platform=x64 /p:RequireNativeDngSdkBuild=false
msbuild 'PrismUtility.Core.Tests/PrismUtility.Core.Tests.csproj' /restore /m /p:Configuration=Debug /p:Platform=x64 /p:PlatformTarget=x64
dotnet test 'PrismUtility.Core.Tests/PrismUtility.Core.Tests.csproj' --no-build --no-restore -c Debug -p:Platform=x64 -p:PlatformTarget=x64
```

`.github/workflows/winui-workbench.yml` 在 Windows 上执行这组 XAML/绑定编译和 managed 回归检查，保存构建与测试日志。页面类型测试夹具使用同样的 UI 编译配置；正式应用的 `RequireNativeDngSdkBuild` 默认要求保持不变。

界面构造与渲染还通过现有 `PRISM_VISUAL_QA` 条件编译入口单独检查。每次运行使用独立进程、隔离的本地设置和离线空状态：调校检查曝光、黑白场、对焦、运动的宽窄布局，并滚动检查参考值、校准操作和三轴状态；扫描检查未连接状态；结果检查没有采集记录的空状态；设置等待默认设备设置加载完成后，依次切换八个分类。通过原生 `RenderTargetBitmap` 保存界面与整个主窗口，检查进程存活、页面已加载和非零渲染尺寸。每个进程只启动指定工作区，结束时只清理它启动的进程。验证入口不进入普通发行构建，不填入模拟结果、不连接扫描仪，也不保存方案。

```powershell
msbuild 'PRISM Utility/PrismUtility.csproj' /restore /m /p:Configuration=Debug /p:Platform=x64 /p:RequireNativeDngSdkBuild=false /p:PrismVisualQa=true
python tools/run-prototype-workspace-smoke.py --executable 'PRISM Utility/bin/x64/Debug/net8.0-windows10.0.19041.0/win-x64/PrismUtility.exe' --page ScanDebug --output-directory .artifacts/native-ui
python tools/run-prototype-workspace-smoke.py --executable 'PRISM Utility/bin/x64/Debug/net8.0-windows10.0.19041.0/win-x64/PrismUtility.exe' --page Scan --output-directory .artifacts/native-ui-scan
python tools/run-prototype-workspace-smoke.py --executable 'PRISM Utility/bin/x64/Debug/net8.0-windows10.0.19041.0/win-x64/PrismUtility.exe' --page Results --output-directory .artifacts/native-ui-results
python tools/run-prototype-workspace-smoke.py --executable 'PRISM Utility/bin/x64/Debug/net8.0-windows10.0.19041.0/win-x64/PrismUtility.exe' --page Settings --output-directory .artifacts/native-ui-settings
```

每次启动和每个请求的默认超时为 45 秒。CI 分别保留四个工作区的截图、请求/状态 JSON、异常诊断和独立设置；某个工作区失败后仍会检查其余工作区。截图检查覆盖真实 XAML 构造和资源加载，不能替代硬件验收。

CI 在启动这些进程前使用 `tools/prepare-visual-qa-display.py` 将一次性 Windows runner 桌面扩展到驱动支持的至少 1280×960 模式，为页面及窗口边框留出空间，并记录原始/实际桌面和最大窗口尺寸。它通过 Win32 API 动态切换模式，不写显示配置注册表。这样可实际达到调校 977×640 DIP 的宽窗口视口，避免默认 1024×768 桌面截住窗口；页面尺寸要求和截图检查保持不变。

离线界面检查与 managed 测试无法验证扫描仪运动、拔插恢复或最终 DNG 文件。设备验收应覆盖以下实际流程：

1. 在曝光页切换到 G，试采样后确认实际光源和采样通道；修改试采样行数后确认正式扫描计划未改变。
2. 采样或扫描运行时切换到设置、结果和日志，确认任务继续且全局停止可用。
3. 修改已有方案，保存、另存或放弃；从已有方案直接扫描，并核对顶栏方案与执行参数。
4. 单轴使能、正负向移动、读回与停止；确认三轴状态对应真实设备反馈。
5. 先采集一组结果，再改曝光开始下一组。选择旧结果输出，检查来源与实际文件。在调校页将 A 设为基线，再采 B，切回 A 导出，核对 DNG 中的通道、行数和曝光。
6. 修改设备草稿后切换设置分类，再离开设置，检查保存、放弃和继续编辑。
7. 在窄窗口、深浅主题、高对比度和键盘导航下检查公共任务条、侧面板、焦点与文本。
