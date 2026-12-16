using static PrismUtility.Core.Tests.FilmProfileContractSource;
using System.Xml.Linq;
using PRISM_Utility.Core.Models;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "FilmProfile")]
public sealed class FilmProfileLocalizationAccessibilityContractTests
{
    private const string WordJoiner = "\u2060";

    private static readonly string[] VisibleRenameResourceKeys =
    [
        "Shell_ScanDebug.Content",
        "Main_ScanDebugCardTitle.Text",
        "Main_ScanDebugCardText.Text",
        "Main_OpenScanDebugButton.Content",
        "ScanDebug_WorkstationTitle.Text",
        "ScanDebug_WorkstationTitle.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
        "ScanDebug_PageRoleDescription.Text",
        "ScanDebug_WorkstationDetailsIconButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
        "ScanDebug_WorkstationDetailsIconButton.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip"
    ];

    private static readonly (string Key, string English, string Chinese)[] RequiredTerminologyResources =
    [
        ("ScanDebug_FilmProfileWorkbenchLifecycleNewButton.Content", "New film profile", "新建胶片配置"),
        ("ScanDebug_FilmProfileWorkbenchLifecycleOpenJsonButton.Content", "Open configuration file", "打开配置文件"),
        ("ScanDebug_FilmProfileWorkbenchLifecycleValidateButton.Content", "Validate", "检查配置"),
        ("ScanDebug_FilmProfileWorkbenchLifecycleSaveJsonButton.Content", "Save configuration file", "保存配置文件"),
        ("ScanDebug_FilmProfileWorkbenchLifecycleSaveCalibrationLibraryButton.Content", "Save channel preset", "保存通道预设"),
        ("ScanDebug_FilmProfileWorkbenchLifecycleRemoveCalibrationLibraryButton.Content", "Remove channel preset", "移除通道预设"),
        ("ScanDebug_FilmProfileWorkbenchLifecycleApplyStagedButton.Content", "Apply staged profile", "应用暂存配置"),
        ("ScanDebug_FilmProfileWorkbenchLifecycleDiscardStagedButton.Content", "Discard staged profile", "丢弃暂存配置"),
        ("ScanDebug_FilmProfileWorkbenchStagedImportTitle.Text", "Staged import review", "暂存导入审查"),
        ("ScanDebug_FilmProfileWorkbenchStagedImportHelpText.Text", "Review the loaded configuration. Apply replaces the current configuration; Discard cancels this import.", "检查载入的配置。应用将替换当前配置；丢弃可取消此次导入。"),
        ("ScanDebug_FilmProfileWorkbenchImportError", "Import error", "导入错误"),
        ("ScanDebug_FilmProfileWorkbenchImportResultNoChannels", "No staged profile", "没有暂存配置"),
        ("ScanDebug_Runtime_FilmProfileImportDiscardConfirmationTitle", "Discard pending import result", "丢弃待处理导入结果"),
        ("ScanDebug_Runtime_FilmProfileImportDiscardConfirmationMessage", "The current import result, including any staged profile or import errors, will be discarded before creating a new film profile. Current workspace settings are unchanged until you confirm.", "新建配置会丢弃暂存配置或导入错误。取消则保留当前设置。"),
        ("ScanDebug_FilmProfileWorkbenchImportDiscardConfirmationTitle.Text", "Discard pending import result", "丢弃待处理导入结果"),
        ("ScanDebug_FilmProfileWorkbenchImportDiscardConfirmationMessage.Text", "The current import result, including any staged profile or import errors, will be discarded before creating a new film profile. Current workspace settings are unchanged until you confirm.", "新建配置会丢弃暂存配置或导入错误。取消则保留当前设置。"),
        ("ScanDebug_Runtime_FilmProfileImportReplacementConfirmationTitle", "Replace pending import result", "替换待处理导入结果"),
        ("ScanDebug_Runtime_FilmProfileImportReplacementConfirmationMessage", "Choosing another file will replace the current import result, including any staged profile or import errors. Canceling the file picker keeps the current import result.", "选择其他文件会替换暂存配置或导入错误。取消则保留当前结果。"),
        ("ScanDebug_Runtime_FilmProfileImportReplacementConfirmationOpenButton", "Open configuration file", "打开配置文件"),
        ("ScanDebug_FilmProfileWorkbenchImportReplacementConfirmationTitle.Text", "Replace pending import result", "替换待处理导入结果"),
        ("ScanDebug_FilmProfileWorkbenchImportReplacementConfirmationMessage.Text", "Choosing another file will replace the current import result, including any staged profile or import errors. Canceling the file picker keeps the current import result.", "选择其他文件会替换暂存配置或导入错误。取消则保留当前结果。"),
        ("ScanDebug_FilmProfileWorkbenchSectionMetadata.Text", "1. Profile metadata", "1. 配置元数据"),
        ("ScanDebug_FilmProfileWorkbenchSectionAcquisition.Text", "2. Acquisition setup", "2. 采集设置"),
        ("ScanDebug_FilmProfileWorkbenchSectionRecipe.Text", "3. Scan recipe", "3. 扫描配方"),
        ("ScanDebug_FilmProfileWorkbenchSectionChannelCalibration.Text", "4. Channel calibration", "4. 通道校准"),
        ("ScanDebug_FilmProfileWorkbenchSectionReviewStatus.Text", "5. Review and status", "5. 审查与状态"),
        ("ScanDebug_FilmProfileWorkbenchSectionBasicInfo.Text", "1. Basic info", "1. 基本信息"),
        ("ScanDebug_FilmProfileWorkbenchSectionAcquisitionPlan.Text", "2. Acquisition plan", "2. 采集计划"),
        ("ScanDebug_FilmProfileWorkbenchSectionChannelCalibrationSelector.Text", "3. Channel calibration", "3. 通道校准"),
        ("ScanDebug_FilmProfileWorkbenchSectionLiveCalibration.Text", "4. Live calibration", "4. 实时校准"),
        ("ScanDebug_FilmProfileWorkbenchSectionDeviceSettings.Text", "5. Device settings", "5. 设备设置"),
        ("ScanDebug_FilmProfileWorkbenchSectionEngineeringTools.Text", "6. Engineering tools", "6. 工程工具"),
        ("Scan_AlternateDirectionToggleSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Alternate motor direction each pass", "每轮交替电机方向"),
        ("ScanDebug_BasicInfoSection.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Output and color settings", "输出与色彩设置"),
        ("ScanDebug_AcquisitionPlanSection.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Acquisition plan section", "采集计划区域"),
        ("ScanDebug_ChannelCalibrationSection.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Channel calibration section", "通道校准区域"),
        ("ScanDebug_LiveCalibrationSection.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Live calibration section", "实时校准区域"),
        ("ScanDebug_DeviceSettingsSection.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Device settings section", "设备设置区域"),
        ("ScanDebug_EngineeringToolsSection.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Engineering tools section", "工程工具区域"),
        ("ScanDebug_FilmProfileWorkbenchLiveRuntimeDescription.Text", "Export an existing capture as a DNG image file.", "将已有采样导出为 DNG 图像文件。"),
        ("ScanDebug_FilmProfileWorkbenchLiveProgressLabel.Text", "Progress appears here while a scan is running.", "扫描运行时会在这里显示进度。"),
        ("ScanDebug_FilmProfileWorkbenchCurrentValidationTitle.Title", "Current profile validation", "当前配置验证"),
        ("ScanDebug_FilmProfileWorkbenchCurrentValidationTextTitle.Text", "Current profile validation", "当前配置验证"),
        ("ScanDebug_FilmProfileWorkbenchStagedValidationTitle.Text", "Staged import validation", "暂存导入验证"),
        ("ScanDebug_FilmProfileWorkbenchValidationNotRun", "Not validated", "尚未验证"),
        ("ScanDebug_FilmProfileWorkbenchValidationValid", "Parameter checks passed", "参数检查通过"),
        ("ScanDebug_FilmProfileWorkbenchValidationIssues", "{0} validation issue(s)", "{0} 个验证问题"),
        ("ScanDebug_FilmProfileWorkbenchOperationStatusTitle.Text", "Operation status", "操作状态"),
        ("ScanDebug_FilmProfileWorkbenchDeviceStatusTitle.Text", "Device status", "设备状态"),
        ("ScanDebug_FilmProfileWorkbenchOperationReady", "Ready", "就绪"),
        ("ScanDebug_FilmProfileWorkbenchOperationBusy", "Working...", "正在处理..."),
        ("ScanDebug_FilmProfileWorkbenchOperationSucceeded", "Operation completed", "操作已完成"),
        ("ScanDebug_FilmProfileWorkbenchOperationFailed", "Operation failed: {0}", "操作失败：{0}"),
        ("ScanDebug_FilmProfileWorkbenchOperationCanceled", "Operation canceled.", "操作已取消。"),
        ("ScanDebug_FilmProfileWorkbenchDeviceDisconnected", "Scanner disconnected", "扫描仪未连接"),
        ("ScanDebug_FilmProfileWorkbenchDeviceConnected", "Scanner connected", "扫描仪已连接"),
        ("ScanDebug_FilmProfileWorkbenchPersistenceScopeWorkspace", "Current workspace", "当前工作区"),
        ("ScanDebug_FilmProfileWorkbenchPersistenceScopeJson", "Configuration file", "配置文件"),
        ("ScanDebug_FilmProfileWorkbenchPersistenceScopeCalibrationLibrary", "Channel presets", "通道预设"),
        ("ScanDebug_FilmProfileWorkbenchPersistenceScopeUnsaved", "Unsaved changes", "未保存更改"),
        ("ScanDebug_FilmProfileWorkbenchChannelStatusReady", "{0}: ready", "{0}：就绪"),
        ("ScanDebug_FilmProfileWorkbenchChannelStatusMissingCalibration", "{0}: calibration missing", "{0}：缺少校准"),
        ("ScanDebug_FilmProfileWorkbenchChannelStatusEmpty", "{0}: empty", "{0}：为空"),
        ("ScanDebug_FilmProfileWorkbenchChannelStatusSavedAt", "{0}: saved at {1}", "{0}：保存于 {1}"),
        ("ScanDebug_FilmProfileWorkbenchPreviewEmptyTitle.Text", "No calibration preview", "暂无校准预览"),
        ("ScanDebug_FilmProfileWorkbenchPreviewEmptyDescription.Text", "Open or capture a profile to preview calibration data.", "打开或捕获配置后预览校准数据。"),
        ("ScanDebug_FilmProfileWorkbenchPreviewExpandCollapsed", "Show preview details", "显示预览详情"),
        ("ScanDebug_FilmProfileWorkbenchPreviewExpandExpanded", "Hide preview details", "隐藏预览详情"),
        ("ScanDebug_OpenPreviewButton.Content", "Open preview", "打开预览"),
        ("ScanDebug_OpenPreviewButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Open preview", "打开预览"),
        ("ScanDebug_BackToEditorButton.Content", "Back to editor", "返回编辑器"),
        ("ScanDebug_BackToEditorButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Back to editor", "返回编辑器"),
        ("ScanDebug_PreviewSplitter.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Resize preview", "调整预览大小"),
        ("ScanDebug_PreviewSplitter.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText", "Drag or use Left and Right arrow keys to resize the editor and preview panes.", "拖动或使用左右方向键调整编辑器和预览面板大小。"),
        ("ScanDebug_PreviewToolsSelector.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Observation tools", "观察工具"),
        ("ScanDebug_PreviewDisplayToolsButton.Text", "Display", "显示"),
        ("ScanDebug_OverlayToolsButton.Text", "Overlays", "叠加"),
        ("ScanDebug_ObservationSelectionButton.Text", "Range", "选区"),
        ("ScanDebug_ObservationCompareButton.Text", "Compare", "对照"),
        ("ScanDebug_PreviewGammaToggleSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Gamma", "伽马"),
        ("ScanDebug_PreviewGammaToggleSwitch.OnContent", "Gamma", "伽马"),
        ("ScanDebug_PreviewGammaToggleSwitch.OffContent", "Gamma", "伽马"),
        ("ScanDebug_PreviewGammaTextBox.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Preview gamma value", "预览伽马值"),
        ("ScanDebug_PreviewGammaTextBox.PlaceholderText", "e.g. 2.2", "例如 2.2"),
        ("ScanDebug_Runtime_StatusFilmProfileImportInvalid", "The selected film profile could not be staged. Review the file and try again.", "所选胶片配置无法暂存。请检查文件后重试。"),
        ("ScanDebug_Runtime_FilmProfileDirtyConfirmationTitle", "Unsaved film profile changes", "胶片配置有未保存更改"),
        ("ScanDebug_Runtime_FilmProfileDirtyConfirmationMessage", "Save or discard changes before opening another profile.", "打开其他配置前请保存或丢弃更改。"),
        ("ScanDebug_FilmProfileWorkbenchDirtyConfirmationTitle.Text", "Unsaved film profile changes", "胶片配置有未保存更改"),
        ("ScanDebug_FilmProfileWorkbenchDirtyConfirmationMessage.Text", "Save or discard changes before opening another profile.", "打开其他配置前请保存或丢弃更改。"),
        ("ScanDebug_Runtime_FilmProfileDirtyConfirmationStayButton", "Keep editing", "继续编辑"),
        ("ScanDebug_Runtime_FilmProfileDirtyConfirmationDiscardButton", "Discard changes", "丢弃更改"),
        ("ScanDebug_FilmProfileWorkbenchDirtyConfirmationStayButton.Content", "Keep editing", "继续编辑"),
        ("ScanDebug_FilmProfileWorkbenchDirtyConfirmationDiscardButton.Content", "Discard changes", "丢弃更改"),
        ("ScanDebug_FilmProfileWorkbenchJsonSavePrecise.Content", "Save configuration file", "保存配置文件"),
        ("ScanDebug_FilmProfileWorkbenchCalibrationLibrarySavePrecise.Content", "Save selected channel as a preset", "将所选通道保存为预设"),
        ("ScanDebug_FilmProfileWorkbenchCalibrationLibraryRemovePrecise.Content", "Remove the selected channel preset", "移除所选通道的预设"),
        ("Prototype_OpticalReferenceDetails.Header", "Black and white levels", "黑白参考值"),
        ("Prototype_OpticalReferenceDetails.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip", "These levels normalize the image. Use Black / white for ADC calibration.", "图像归一化使用的黑白值。ADC 校准请前往“黑白场”。"),
        ("Prototype_ChannelPresetDetails.Header", "Channel presets", "通道预设"),
        ("Prototype_ChannelPresetDetails.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip", "Save exposure, ADC, calibration regions and applied reference levels for reuse in other configurations.", "保存当前通道的曝光、ADC、校准区域和已更新的参考值，供其他方案复用。"),
        ("ScanDebug_ColumnSampleEditToggleSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Drag on the preview to select sample columns", "在预览图上拖动选择取样列"),
        ("ScanDebug_CurrentChannelReverseToggleSwitch.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Reverse this channel’s image rows when compositing", "合成时反转当前通道的图像行序"),
        ("ScanDebug_ClearManualReferenceLevelsButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Clear black and white levels from this channel", "清空当前通道的黑白参考值"),
        ("ScanDebug_RevertManualReferenceLevelsButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Revert unapplied black and white levels", "撤销未更新的黑白值"),
        ("Prototype_SaveChannelPreset.Content", "Save preset", "保存预设"),
        ("ScanDebug_ClearChannelButton.Content", "Remove preset…", "移除预设…"),
        ("ScanDebug_ChannelCalibrationRemoveConfirmationMessage", "Removing the local preset for {0} also resets its calibration regions to their defaults.", "移除 {0} 的本地预设后，当前通道的校准区域也会恢复默认值。"),
        ("ScanDebug_ManualReferenceClearMessage", "Clear this channel’s black and white reference levels?", "清除当前通道的黑白参考值？"),
        ("ScanDebug_CalibrationCopySourceComboBox.Header", "Source channel", "来源通道"),
        ("ScanDebug_CalibrationCopySourceComboBox.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Copy calibration source", "复制校准来源"),
        ("ScanDebug_CalibrationCopySourceComboBox.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText", "Choose the channel to copy settings from.", "选择要复制参数的来源通道。"),
        ("ScanDebug_CopyCalibrationProfileButton.Content", "Copy here", "复制到当前通道"),
        ("ScanDebug_CopyCalibrationProfileButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Copy calibration to selected channel", "复制校准到所选通道"),
        ("ScanDebug_CopyCalibrationProfileButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText", "Copy stages the settings on this channel. Choose Save preset to reuse them in other configurations.", "复制的参数只暂存到当前通道。选择“保存预设”后可跨方案复用。"),
        ("ScanDebug_CalibrationCopyHelperText.Text", "Copy stages the settings on this channel. Choose Save preset to reuse them in other configurations.", "复制的参数只暂存到当前通道。选择“保存预设”后可跨方案复用。"),
        ("ScanDebug_PendingCalibrationCandidateReviewTitle.Text", "Calibration results", "校准结果"),
        ("ScanDebug_PendingCalibrationCandidateReviewHelperText.Text", "Original settings restored. Apply the result to the device and editor, optionally saving a channel preset.", "设备已恢复原参数。应用后可将当前通道保存为预设。"),
        ("ScanDebug_PendingCalibrationSelectedChannelLabel.Text", "Captured channel", "采集通道"),
        ("ScanDebug_PendingCalibrationValidationLabel.Text", "Validation", "验证"),
        ("ScanDebug_PendingCalibrationAdcDifferenceLabel.Text", "ADC difference", "ADC 差异"),
        ("ScanDebug_PendingCalibrationBlackDeviationLabel.Text", "Black deviation", "黑电平偏差"),
        ("ScanDebug_PendingCalibrationSaturationLabel.Text", "Saturated pixels", "饱和像素"),
        ("ScanDebug_PendingCalibrationNoiseLabel.Text", "Noise", "噪声"),
        ("ScanDebug_PendingCalibrationAcceptDeviceOnlyButton.Content", "Apply", "应用"),
        ("ScanDebug_PendingCalibrationAcceptDeviceOnlyButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Apply calibration to the device and current channel", "将校准结果应用到设备和当前通道"),
        ("ScanDebug_PendingCalibrationAcceptAndSaveButton.Content", "Apply and save preset", "应用并保存预设"),
        ("ScanDebug_PendingCalibrationAcceptAndSaveButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Apply calibration and save the current channel preset", "应用校准结果并保存当前通道预设"),
        ("ScanDebug_PendingCalibrationCancelButton.Content", "Discard result", "放弃候选"),
        ("ScanDebug_PendingCalibrationCancelButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Discard the pending calibration result", "放弃本次校准候选"),
        ("ScanDebug_RoiEditToggleButton.Content", "Select on image", "在图上选区"),
        ("Prototype_ApplyAdcRanges.Content", "Apply", "应用范围"),
        ("Prototype_ReloadAdcRanges.Content", "Revert", "还原输入"),
        ("Prototype_ResetAdcRanges.Content", "Defaults", "恢复默认"),
        ("ScanDebug_ApplyFocusRoiButton.Content", "Apply", "应用范围"),
        ("ScanDebug_ReloadFocusRoiInputsButton.Content", "Revert", "还原输入"),
        ("ScanDebug_ResetFocusRoiButton.Content", "Defaults", "恢复默认"),
        ("ScanDebug_MotorAxisSelectorBar.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Motor axis", "运动轴"),
        ("ScanDebug_AdvancedAutofocusTitle.Text", "Search parameters", "搜索参数"),
        ("ScanDebug_AdvancedAutofocusExpander.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Advanced autofocus settings", "高级自动对焦设置"),
        ("ScanDebug_AdvancedAutofocusExpander.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText", "Adjust search bounds, step sizes, and iteration counts.", "调整搜索范围、步长和迭代次数。"),
        ("ScanDebug_AutofocusPresetComboBox.Header", "Autofocus preset", "自动对焦预设"),
        ("ScanDebug_AutofocusNote.Text", "Autofocus uses the saved motor mapping. Select Custom to edit search bounds.", "自动对焦使用已保存的电机映射；自定义预设可调整搜索边界。"),
        ("ScanDebug_AutofocusMaxTiltIterationsTextBox.Header", "Max tilt iterations", "最大倾斜迭代次数"),
        ("ScanDebug_AutofocusPresetComboBox.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText", "Quick, Standard or Fine presets set search ranges and iteration limits. Choose Custom to adjust them manually.", "快速、标准或精细预设会设置搜索范围与迭代次数；自定义可手动调整。"),
        ("ScanDebug_AutofocusMaxZIterationsTextBox.Header", "Max Z iterations", "最大 Z 迭代次数"),
        ("ScanDebug_FocusMappingTitle.Text", "Device focus motor mapping", "设备对焦电机映射"),
        ("ScanDebug_FocusMappingLeftMotorComboBox.Header", "Left focus motor", "左侧对焦电机"),
        ("ScanDebug_FocusMappingRightMotorComboBox.Header", "Right focus motor", "右侧对焦电机"),
        ("ScanDebug_SaveFocusMappingButton.Content", "Save focus mapping", "保存对焦映射"),
        ("Engineering_TestLeftMotor", "Test left motor", "测试左电机"),
        ("Engineering_TestRightMotor", "Test right motor", "测试右电机"),
        ("ScanDebug_QuickFocusButton.Content", "Quick focus", "快速对焦"),
        ("ScanDebug_FineFocusButton.Content", "Fine focus", "精细对焦"),
        ("ScanDebug_StopAllFocusButton.Content", "Stop all focus", "停止全部对焦"),
        ("ScanDebug_StopAllMotorsButton.Content", "Stop all motors", "停止全部电机"),
        ("ScanDebug_StopAllMotorsButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Stop all scanner motors", "停止全部扫描仪电机"),
        ("ScanDebug_MotionReadRequiredTextBlock.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Motion state read required", "需要读取运动状态"),
        ("ScanDebug_MotionReadRequiredRefreshButton.Content", "Read motion state", "读取运动状态"),
        ("ScanDebug_Runtime_MotionStateReadRequired", "Motion state is unknown. Read device motion state before starting another motion command.", "运动状态未知。启动其他运动命令前请读取设备运动状态。"),
        ("ScanDebug_Runtime_MotorRoleLeftFocus", "left focus motor", "左侧对焦电机"),
        ("ScanDebug_Runtime_MotorRoleRightFocus", "right focus motor", "右侧对焦电机"),
        ("ScanDebug_Runtime_MotorRoleScanTransport", "film transport motor", "胶片传送电机"),
        ("ScanDebug_Runtime_MotorRoleNone", "no configured semantic role", "没有已配置的语义角色"),
        ("ScanDebug_Runtime_MotorRoleSummary", "{0}: {1}", "{0}：{1}"),
        ("ScanDebug_Runtime_MotorMoveSummary", "Move estimate: {0}.\nDistance {1}\u00a0mm; estimated steps {2}.\nEstimated duration {3}\u00a0s; logical direction {4}.\nRaw direction {5}; physical direction unknown.", $"本次动作预计：{{0}}。\n移动距离 {{1}}\u00a0mm；预{WordJoiner}计{WordJoiner}步{WordJoiner}数 {{2}}。\n预计耗时 {{3}}\u00a0s；逻辑方向 {{4}}。\n原始方向 {{5}}；物理方向未知。"),
        ("ScanDebug_Runtime_MotorMoveSummaryInvalid", "{0}.\nRequested move is invalid: {1}", "{0}。\n请求移动无效：{1}"),
        ("ScanDebug_Runtime_MotorLogicalDirectionUnmapped", "unmapped", "未映射"),
        ("ScanDebug_Runtime_MotorLogicalDirectionFocusZPositive", "focus Z+", "对焦 Z+"),
        ("ScanDebug_Runtime_MotorLogicalDirectionFocusZNegative", "focus Z-", "对焦 Z-"),
        ("ScanDebug_Runtime_MotorLogicalDirectionTransport", "film transport {0}", "胶片传送 {0}"),
        ("ScanDebug_Runtime_MotorApplyConfigEffect", "Applies the device motor configuration to {0}, then reads motion state. Editor speed, distance, and direction fields are not sent by this command.", "将设备电机配置应用到 {0}，然后读取运动状态。此命令不会发送编辑器中的速度、距离和方向字段。"),
        ("ScanDebug_Runtime_StatusStopAllMotorsSucceeded", "All motor stop commands were dispatched for Motor1, Motor2, and Motor3. Hardware motion state was not verified; read motion state before resuming motion.", "已向 Motor1、Motor2 和 Motor3 派发全部电机停止命令。硬件运动状态尚未验证；恢复运动前请读取运动状态。"),
        ("ScanDebug_Runtime_StatusStopAllMotorsFailed", "Stop all motors failed: {0}", "停止全部电机失败：{0}"),
        ("ScanDebug_Runtime_StatusStopAllMotorsPartial", "Stop all motors completed with failures: {0}. Hardware motion state was not verified; read motion state before resuming motion.", "停止全部电机已完成但存在失败：{0}。硬件运动状态尚未验证；恢复运动前请读取运动状态。"),
        ("ScanDebug_Runtime_StatusStopAllMotorsQuarantined", "Global motor stop outcome is unknown. The command transaction remains quarantined. Unattempted motors: {0}. Hardware motion state was not verified; read motion state before resuming motion.", "全局电机停止结果未知。当前命令事务仍处于隔离状态。未尝试的电机：{0}。硬件运动状态尚未验证；恢复运动前请读取运动状态。"),
        ("ScanDebug_Runtime_AutofocusPresetQuick", "Quick", "快速"),
        ("ScanDebug_Runtime_AutofocusPresetStandard", "Standard", "标准"),
        ("ScanDebug_Runtime_AutofocusPresetFine", "Fine", "精细"),
        ("ScanDebug_Runtime_AutofocusPresetCustom", "Custom", "自定义"),
        ("ScanDebug_Runtime_ErrorAutofocusMappedMechanicsMismatch", "Mapped focus motors must use identical mechanics before autofocus can run.", "映射的对焦电机必须使用相同机械参数，才能运行自动对焦。"),
        ("ScanDebug_Runtime_FocusMappingDefaultStatus", "Default mapping: left Motor1, right Motor3.", "默认映射：左侧 Motor1，右侧 Motor3。"),
        ("ScanDebug_Runtime_FocusMappingSavedStatus", "Focus mapping saved.", "对焦映射已保存。"),
        ("ScanDebug_Runtime_ErrorFocusMappingDuplicateMotors", "Left and right focus motors must be different motors.", "左侧和右侧对焦电机必须不同。"),
        ("ScanDebug_Runtime_PendingCalibrationMetric", "{0} → {1}", "{0} → {1}"),
        ("ScanDebug_Runtime_PendingCalibrationValidationValid", "Valid", "有效"),
        ("ScanDebug_Runtime_PendingCalibrationValidationInvalid", "Invalid", "无效"),
        ("ScanDebug_Runtime_PendingCalibrationValidationWarning", "Valid with warning(s)", "有效但有警告"),
        ("ScanDebug_Runtime_PendingCalibrationValidationIssues", "Issues: {0}", "问题：{0}"),
        ("ScanDebug_Runtime_ChannelStatusSaved", "Calibration saved", "校准已保存"),
        ("ScanDebug_Runtime_ChannelStatusModified", "Calibration has unsaved changes", "校准有未保存更改"),
        ("ScanDebug_Runtime_ChannelStatusInvalid", "Parameters need correction", "参数待修正"),
        ("ScanDebug_Runtime_ChannelStatusMissing", "Missing calibration", "缺少校准"),
        ("ScanDebug_Runtime_ChannelStatusCopiedUnverified", "Copied; review needed", "已复制待检查"),
        ("ScanDebug_Runtime_ChannelStatusUnconfigured", "Missing calibration", "缺少校准"),
        ("ScanDebug_FilmProfileWorkbenchBasicMetadataTitle.Text", "Image output", "图像输出"),
        ("ScanDebug_FilmProfileWorkbenchBasicMetadataDescription.Text", "Output options belong to this configuration. The configuration name follows the file name.", "这些输出选项属于当前配置；配置名称由文件名确定。"),
        ("ScanDebug_FilmProfileWorkbenchBasicRecipeTitle.Text", "Color management", "色彩管理"),
        ("ScanDebug_FilmProfileWorkbenchBasicRecipeDescription.Text", "Output settings do not replace the selected channel's black / white calibration.", "这些输出设置不代替所选通道的黑白场校准。"),
        ("ScanDebug_FilmProfileWorkbenchBasicValidationTitle.Text", "Output & color check", "输出与色彩检查"),
        ("ScanDebug_FilmProfileWorkbenchBasicValidationDescription.Text", "Review field issues; choose a locatable item to jump to its editor.", "查看字段问题，选择可定位项可直接跳转修改。"),
        ("ScanDebug_FilmProfileWorkbenchBasicProfileNameTextBox.Header", "Profile name", "配置名称"),
        ("ScanDebug_FilmProfileWorkbenchBasicProfileNameTextBox.PlaceholderText", "e.g. 5207", "例如 5207"),
        ("ScanDebug_FilmProfileWorkbenchBasicColorManagementToggleSwitch.Header", "Use profile color management", "使用配置色彩管理"),
        ("ScanDebug_FilmProfileWorkbenchBasicColorManagementToggleSwitch.OnContent", "On", "开"),
        ("ScanDebug_FilmProfileWorkbenchBasicColorManagementToggleSwitch.OffContent", "Off", "关"),
        ("ScanDebug_FilmProfileWorkbenchBasicRedWavelengthTextBox.Header", "Red wavelength (nm)", "红色波长 (nm)"),
        ("ScanDebug_FilmProfileWorkbenchBasicGreenWavelengthTextBox.Header", "Green wavelength (nm)", "绿色波长 (nm)"),
        ("ScanDebug_FilmProfileWorkbenchBasicBlueWavelengthTextBox.Header", "Blue wavelength (nm)", "蓝色波长 (nm)"),
        ("ScanDebug_FilmProfileWorkbenchBasicOutputGammaTextBox.Header", "Output gamma", "输出伽马"),
        ("ScanDebug_FilmProfileWorkbenchBasicTargetWhitePointComboBox.Header", "Target white point", "目标白点"),
        ("ScanDebug_FilmProfileWorkbenchBasicTargetWhitePointD65ComboBoxItem.Content", "D65", "D65"),
        ("ScanDebug_FilmProfileWorkbenchBasicTargetWhitePointD50ComboBoxItem.Content", "D50", "D50"),
        ("ScanDebug_FilmProfileWorkbenchBasicTargetWhitePointManualComboBoxItem.Content", "Manual color temperature", "手动色温"),
        ("ScanDebug_FilmProfileWorkbenchBasicManualWhitePointColorTemperatureTextBox.Header", "Manual color temperature (K)", "手动色温 (K)"),
        ("ScanDebug_FilmProfileWorkbenchBasicProfileNameTextBox.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name", "Profile name", "配置名称"),
        ("Scan_Runtime_ProfileDngExportModeLinearRaw4", "Raw channel DNG", "原始通道 DNG"),
        ("Scan_Runtime_ProfileDngExportModeLinearRgbIrw", "RGB composite and auxiliary DNG", "RGB 合成及辅助通道 DNG"),
        ("Scan_Runtime_DngOutputPlan", "Exports {0} DNG file(s): {1}", "将导出 {0} 个 DNG：{1}"),
        ("Scan_Runtime_DngOutputMono", "{0} raw grayscale", "{0} 原始灰度"),
        ("ScanDebug_ProfileStateNoProfile", "Configuration not saved", "配置尚未保存"),
        ("ScanDebug_ProfileStateUnsaved", "Unsaved changes", "有未保存的修改"),
        ("ScanDebug_ProfileStateSaved", "Saved", "已保存"),
        ("ScanDebug_SaveHintIncomplete", "Save now and finish the remaining settings before scanning.", "可先保存，补全参数后再扫描。"),
        ("ScanDebug_SaveHintReady", "Save and continue to Scan.", "保存并前往扫描。"),
        ("ScanDebug_SaveHintBusy", "Save after the current operation finishes.", "当前操作完成后即可保存。"),
        ("PrototypeShell_ViewChanges.Content", "View changes", "查看修改"),
        ("ScanDebug_SaveScopeLibraryText.Text", "Channel preset: stores channel parameters for reuse in other configurations.", "通道预设：保存所选通道参数，供其他配置复用。"),
        ("ScanDebug_SaveScopeConfigurationText.Text", "Save a configuration at any stage. Check it before scanning.", "方案可随时保存，扫描前需通过检查。"),
        ("ScanDebug_SaveScopeDeviceText.Text", "Device: applied parameters are used for capture and calibration in the current session.", "设备：应用参数后用于当前会话的采样和校准。"),
        ("FilmProfile_Validation_NumberInvalid", "Enter a valid number for {0}.", "请为 {0} 输入有效数字。")
    ];

    [Fact]
    public void ResourceFiles_AreValidXmlAndHaveNoDuplicateDataNames()
    {
        foreach (var culture in new[] { "en-us", "zh-CN" })
        {
            var document = ReadResourceDocument(culture);
            var duplicates = document
                .Descendants("data")
                .Select(element => element.Attribute("name")?.Value)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .GroupBy(name => name, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();

            Assert.Empty(duplicates);
        }
    }

    [Fact]
    public void ScanDebugDisplayRenameBaseline_CurrentRouteResourceNamesArePaired()
    {
        var xaml = ReadAppText("Views", "ScanDebugPage.xaml");
        var shell = ReadAppText("Views", "ShellPage.xaml");
        var main = ReadAppText("Views", "MainPage.xaml");
        var english = ReadResourceNames("en-us");
        var chinese = ReadResourceNames("zh-CN");
        var requiredKeys = VisibleRenameResourceKeys.Concat(new[]
        {
            "ScanDebug_SaveJsonButton.Content",
            "ScanDebug_LoadJsonButton.Content",
            "ScanDebug_FilmProfileWorkspaceSummaryTitle.Text",
            "ScanDebug_FilmProfileWorkspaceSummaryHelpText.Text",
            "ScanDebug_FilmProfileWorkspaceNameLabel.Text",
            "ScanDebug_FilmProfileWorkspaceDirtyLabel.Text",
            "ScanDebug_FilmProfileWorkspaceValidationLabel.Text"
        }).ToArray();

        Assert.Contains("helpers:NavigationHelper.NavigateTo=\"ScanDebug\"", shell, StringComparison.Ordinal);
        Assert.Contains("Main_ScanDebugCardTitle", main, StringComparison.Ordinal);
        Assert.Contains("ScanDebug_WorkstationTitle", xaml, StringComparison.Ordinal);
        foreach (var key in requiredKeys)
        {
            Assert.Contains(key, english);
            Assert.Contains(key, chinese);
        }
    }

    [Fact]
    public void FilmProfileAndCalibrationVisibleTerminology_ReplacesScanDebuggingOnlyInShellMainAndPageCopy()
    {
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Equal("Tune", english["Shell_ScanDebug.Content"]);
        Assert.Equal("调校", chinese["Shell_ScanDebug.Content"]);
        Assert.Equal("Film Profile and Calibration", english["Main_ScanDebugCardTitle.Text"]);
        Assert.Equal("胶片配置与校准", chinese["Main_ScanDebugCardTitle.Text"]);
        Assert.Equal("Open Film Profile and Calibration", english["Main_OpenScanDebugButton.Content"]);
        Assert.Equal("进入胶片配置与校准", chinese["Main_OpenScanDebugButton.Content"]);
        Assert.Equal("Film calibration", english["ScanDebug_WorkstationTitle.Text"]);
        Assert.Equal("Edit film configurations, calibrate channels and preview captures.", english["ScanDebug_WorkstationTitle.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip"]);
        Assert.Equal("编辑胶片配置、校准通道并预览采样。", chinese["ScanDebug_WorkstationTitle.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip"]);
        Assert.Equal("胶片配置与校准", chinese["ScanDebug_WorkstationTitle.Text"]);

        foreach (var key in VisibleRenameResourceKeys)
        {
            Assert.DoesNotContain("Scan Debug", english[key], StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("扫描调试", chinese[key], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FilmProfileAndCalibrationTerminologyFoundation_HasRequiredPairedKeysAndPlaceholders()
    {
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        foreach (var (key, expectedEnglish, expectedChinese) in RequiredTerminologyResources)
        {
            Assert.True(english.TryGetValue(key, out var englishValue), $"Missing en-us resource: {key}");
            Assert.True(chinese.TryGetValue(key, out var chineseValue), $"Missing zh-CN resource: {key}");
            Assert.Equal(expectedEnglish, englishValue);
            Assert.Equal(expectedChinese, chineseValue);
            Assert.Equal(GetPlaceholderIndexes(englishValue), GetPlaceholderIndexes(chineseValue));
        }
    }

    [Fact]
    public void ScanDebugRuntimeLimitChineseCopy_UsesCompactSemanticCurrentPhrase()
    {
        var chinese = ReadResources("zh-CN");

        Assert.Equal("{0}：{1} ~ {2}", chinese["ScanDebug_Runtime_LimitBounded"]);
        Assert.Equal("{0}：{1} ~ {2}；需为整数", chinese["ScanDebug_Runtime_LimitBoundedInvalidInteger"]);
        Assert.Equal("{0}：{1} ~ {2}；{3} 超范围", chinese["ScanDebug_Runtime_LimitBoundedCurrentOutOfRange"]);
        Assert.Equal("{0}：{1} ~ {2}；{3}", chinese["ScanDebug_Runtime_LimitBoundedCurrent"]);
        Assert.DoesNotContain("当前", chinese["ScanDebug_Runtime_LimitBoundedCurrent"], StringComparison.Ordinal);
        Assert.DoesNotContain("当前", chinese["ScanDebug_Runtime_LimitBoundedCurrentOutOfRange"], StringComparison.Ordinal);
        Assert.DoesNotContain("现值", chinese["ScanDebug_Runtime_LimitBoundedCurrent"], StringComparison.Ordinal);
        Assert.DoesNotContain("现值", chinese["ScanDebug_Runtime_LimitBoundedCurrentOutOfRange"], StringComparison.Ordinal);
        Assert.DoesNotContain("值：", chinese["ScanDebug_Runtime_LimitBoundedCurrent"], StringComparison.Ordinal);
        Assert.DoesNotContain("值：", chinese["ScanDebug_Runtime_LimitBoundedCurrentOutOfRange"], StringComparison.Ordinal);
    }

    [Fact]
    public void ScanDebugMotorMoveChineseCopy_KeepsStepPhrasesTogetherForConstrainedVisuals()
    {
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Contains($"预{WordJoiner}计{WordJoiner}步{WordJoiner}数", chinese["ScanDebug_Runtime_MotorMoveSummary"], StringComparison.Ordinal);
        Assert.Contains($"步{WordJoiner}数必须", chinese["ScanDebug_Runtime_ErrorMotorStepsPositive"], StringComparison.Ordinal);
        Assert.Contains("{1}\u00a0mm", english["ScanDebug_Runtime_MotorMoveSummary"], StringComparison.Ordinal);
        Assert.Contains("{3}\u00a0s", english["ScanDebug_Runtime_MotorMoveSummary"], StringComparison.Ordinal);
        Assert.Contains("{1}\u00a0mm", chinese["ScanDebug_Runtime_MotorMoveSummary"], StringComparison.Ordinal);
        Assert.Contains("{3}\u00a0s", chinese["ScanDebug_Runtime_MotorMoveSummary"], StringComparison.Ordinal);
        Assert.Contains("physical direction unknown", english["ScanDebug_Runtime_MotorMoveSummary"], StringComparison.Ordinal);
        Assert.Contains("物理方向未知", chinese["ScanDebug_Runtime_MotorMoveSummary"], StringComparison.Ordinal);
        Assert.DoesNotContain("预计步数", chinese["ScanDebug_Runtime_MotorMoveSummary"], StringComparison.Ordinal);
        Assert.DoesNotContain("步数必须", chinese["ScanDebug_Runtime_ErrorMotorStepsPositive"], StringComparison.Ordinal);
    }

    [Fact]
    public void Stage01V_ChannelDetailAndShortStates_HavePairedActionableResources()
    {
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");
        foreach (var (key, expectedEnglish, expectedChinese) in new[]
        {
            ("ScanDebug_BwReturnToParametersButton.Content", "Return to parameters", "返回参数"),
            ("ScanDebug_BwLocalInputStatus.Text", "Local input not applied", "本地输入未应用"),
            ("ScanDebug_BwMissingProfileText.Text", "Missing channel profile", "缺少通道档案"),
            ("ScanDebug_BwConfigureChannelButton.Content", "Configure this channel", "配置当前通道"),
            ("ScanDebug_BwConfigureChannelButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText", "Open the current channel's preset and parameters.", "打开当前通道的预设和参数。"),
            ("ScanDebug_BwDiscardInputTitle", "Discard local black / white input?", "放弃本地黑白值输入？"),
            ("ScanDebug_BwDiscardInputMessage", "Switching channels discards unapplied black / white input. Keep editing or discard this local input?", "切换通道将丢弃未应用的黑白值输入。继续编辑还是放弃本地输入？")
        })
        {
            Assert.Equal(expectedEnglish, english[key]);
            Assert.Equal(expectedChinese, chinese[key]);
            Assert.Equal(GetPlaceholderIndexes(english[key]), GetPlaceholderIndexes(chinese[key]));
        }
        Assert.Equal("{0}–{1} · {2}\u00a0px", english["ScanDebug_BwRoiRange"]);
        Assert.Equal("{0}–{1} · {2}\u00a0px", chinese["ScanDebug_BwRoiRange"]);
    }

    [Fact]
    public void Todo2_FilmProfileDiscardConfirmation_UsesExistingLocalizedResourcesInThePageDialog()
    {
        var page = ReadAppText("Views", "ScanDebugPage.xaml.cs");
        var viewModel = ReadAppText("ViewModels", "ScanDebugViewModel.cs");

        foreach (var key in new[]
        {
            "ScanDebug_Runtime_FilmProfileDirtyConfirmationTitle",
            "ScanDebug_Runtime_FilmProfileDirtyConfirmationMessage",
            "ScanDebug_Runtime_FilmProfileDirtyConfirmationDiscardButton",
            "ScanDebug_Runtime_FilmProfileDirtyConfirmationStayButton"
        })
        {
            Assert.Contains(key, viewModel, StringComparison.Ordinal);
        }

        Assert.Contains("private async void OnFilmProfileDiscardConfirmationRequested", page, StringComparison.Ordinal);
        Assert.Contains("new ContentDialog", page, StringComparison.Ordinal);
        Assert.Contains("Title = e.TitleResourceKey.GetLocalized()", page, StringComparison.Ordinal);
        Assert.Contains("Content = e.MessageResourceKey.GetLocalized()", page, StringComparison.Ordinal);
        Assert.Contains("PrimaryButtonText = e.PrimaryButtonResourceKey.GetLocalized()", page, StringComparison.Ordinal);
        Assert.Contains("CloseButtonText = e.CloseButtonResourceKey.GetLocalized()", page, StringComparison.Ordinal);
    }

    [Fact]
    public void FilmProfileRuntimeAndWorkspaceKeys_HaveCultureParityAndMatchingPlaceholders()
    {
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");
        var englishKeys = GetFilmProfileResourceKeys(english.Keys).ToArray();
        var chineseKeys = GetFilmProfileResourceKeys(chinese.Keys).ToArray();

        Assert.NotEmpty(englishKeys);
        Assert.Empty(englishKeys.Except(chineseKeys, StringComparer.Ordinal));
        Assert.Empty(chineseKeys.Except(englishKeys, StringComparer.Ordinal));

        foreach (var key in englishKeys)
            Assert.Equal(GetPlaceholderIndexes(english[key]), GetPlaceholderIndexes(chinese[key]));
    }

    [Fact]
    public void ScanDebugUids_HaveResourcesInBothCultures()
    {
        var english = ReadResourceNames("en-us");
        var chinese = ReadResourceNames("zh-CN");

        foreach (var uid in GetScanDebugXamlUids())
        {
            Assert.Contains(english, key => key.StartsWith(uid + ".", StringComparison.Ordinal));
            Assert.Contains(chinese, key => key.StartsWith(uid + ".", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void ScanDebugWorkbenchReviewAction_RuntimeAndUidCopyStayPairedInBothLocales()
    {
        foreach (var culture in new[] { "en-us", "zh-CN" })
        {
            var resources = ReadResources(culture);

            Assert.Equal(resources["ScanDebug_WorkbenchReviewButton.Content"], resources["ScanDebug_WorkbenchReviewAction"]);
            Assert.Equal(resources["ScanDebug_WorkbenchPendingReviewButton.Content"], resources["ScanDebug_WorkbenchPendingReviewAction"]);
        }
    }

    [Fact]
    public void ScanDebugStopButton_UsesScanOnlyCopyDistinctFromStopAllMotors()
    {
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Equal("Stop Scan", english["ScanDebug_StopButton.Content"]);
        Assert.Equal("停止采集", chinese["ScanDebug_StopButton.Content"]);
        Assert.Equal("Stop all motors", english["ScanDebug_StopAllMotorsButton.Content"]);
        Assert.Equal("停止全部电机", chinese["ScanDebug_StopAllMotorsButton.Content"]);
        Assert.NotEqual(english["ScanDebug_StopButton.Content"], english["ScanDebug_StopAllMotorsButton.Content"]);
        Assert.NotEqual(chinese["ScanDebug_StopButton.Content"], chinese["ScanDebug_StopAllMotorsButton.Content"]);
    }

    [Fact]
    public void Stage01ZoomButtons_HavePairedLocalizedTooltipsAndAutomationNames()
    {
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        foreach (var (uid, expectedEnglish, expectedChinese) in new[]
        {
            ("ScanDebug_ZoomOutButton", "Zoom out", "缩小预览"),
            ("ScanDebug_ZoomInButton", "Zoom in", "放大预览")
        })
        {
            var tooltipKey = $"{uid}.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip";
            var nameKey = $"{uid}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name";

            Assert.Equal(expectedEnglish, english[tooltipKey]);
            Assert.Equal(expectedEnglish, english[nameKey]);
            Assert.Equal(expectedChinese, chinese[tooltipKey]);
            Assert.Equal(expectedChinese, chinese[nameKey]);
        }
    }

    [Fact]
    public void ScanDebugStopDisabledReason_HasSpecificNoScanCopyInBothLocales()
    {
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Equal("No scan is running to stop.", english["ScanDebug_DisabledReasonNoActiveScan"]);
        Assert.Equal("当前没有正在进行的采集。", chinese["ScanDebug_DisabledReasonNoActiveScan"]);
        Assert.NotEqual(english["ScanDebug_DisabledReasonUnavailable"], english["ScanDebug_DisabledReasonNoActiveScan"]);
        Assert.NotEqual(chinese["ScanDebug_DisabledReasonUnavailable"], chinese["ScanDebug_DisabledReasonNoActiveScan"]);
    }

    [Fact]
    public void ScanDebugCurrentValidationTitleUids_SeparateTextBlockTextResourcesFromInfoBarTitleResources()
    {
        const string infoBarUid = "ScanDebug_BasicInformationValidationTitle";
        const string legacyGlobalInfoBarUid = "ScanDebug_FilmProfileWorkbenchCurrentValidationTitle";
        const string textBlockUid = "ScanDebug_FilmProfileWorkbenchCurrentValidationTextTitle";
        var xaml = ReadAppText("Views", "ScanDebugPage.xaml");

        Assert.Equal(1, CountOccurrences(xaml, $"<TextBlock x:Uid=\"{textBlockUid}\""));
        Assert.DoesNotContain($"<TextBlock x:Uid=\"{infoBarUid}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain($"x:Uid=\"{infoBarUid}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.BasicCurrentFilmProfileValidationIssueCountText", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain($"x:Uid=\"{legacyGlobalInfoBarUid}\"", xaml, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(xaml, "ItemsSource=\"{x:Bind ViewModel.CurrentFilmProfileValidationIssueDisplays, Mode=OneWay}\""));
        Assert.Equal(0, CountOccurrences(xaml, "ItemsSource=\"{x:Bind ViewModel.BasicCurrentFilmProfileValidationIssueDisplays, Mode=OneWay}\""));
        Assert.DoesNotContain("AcquisitionCurrentFilmProfileValidationIssueScrollViewer", xaml, StringComparison.Ordinal);

        foreach (var (culture, expectedGlobalTitle, expectedLocalTitle) in new[]
        {
            ("en-us", "Current profile validation", "Output & color check"),
            ("zh-CN", "当前配置验证", "输出与色彩检查")
        })
        {
            var resources = ReadResources(culture);
            var names = resources.Keys.ToHashSet(StringComparer.Ordinal);

            Assert.True(resources.TryGetValue($"{textBlockUid}.Text", out var textBlockTitle), $"Missing {culture} TextBlock title resource.");
            Assert.Equal(expectedGlobalTitle, textBlockTitle);
            Assert.DoesNotContain($"{textBlockUid}.Title", names);

            Assert.True(resources.TryGetValue($"{infoBarUid}.Title", out var infoBarTitle), $"Missing {culture} InfoBar title resource.");
            Assert.Equal(expectedLocalTitle, infoBarTitle);
            Assert.DoesNotContain($"{infoBarUid}.Text", names);
        }
    }

    [Fact]
    public void RuntimeMessageKeys_HaveResourcesInBothCultures()
    {
        var runtimeKeys = ExtractRuntimeMessageKeys(
            ReadAppText("ViewModels", "ScanDebugViewModel.cs"),
            ReadAppText("ViewModels", "ScanViewModel.cs"),
            ReadCoreText("Services", "ScanFilmProfileDocumentService.cs"),
            ReadCoreText("Services", "ScanFilmProfileDocumentNormalization.cs"),
            ReadCoreText("Models", "ScanFilmProfileDraft.cs"));
        var english = ReadResourceNames("en-us");
        var chinese = ReadResourceNames("zh-CN");
        var englishResources = ReadResources("en-us");
        var chineseResources = ReadResources("zh-CN");

        foreach (var key in runtimeKeys)
        {
            var resourceKey = key.Replace('.', '_');
            Assert.Contains(resourceKey, english);
            Assert.Contains(resourceKey, chinese);
        }

        foreach (var key in new[]
        {
            "ScanDebug_Runtime_StatusFilmProfileExported",
            "ScanDebug_Runtime_StatusFilmProfileExportCanceled",
            "ScanDebug_Runtime_StatusFilmProfileInvalid",
            "ScanDebug_Runtime_StatusFilmProfileInvalidWithSummary",
            "ScanDebug_Runtime_StatusSaveFilmProfileFailed",
            "ScanDebug_Runtime_StatusLoadFilmProfileCanceled",
            "ScanDebug_Runtime_StatusFilmProfileLoaded",
            "ScanDebug_Runtime_StatusFilmProfileStaged",
            "ScanDebug_Runtime_StatusFilmProfileApplied",
            "ScanDebug_Runtime_StatusFilmProfileImportInvalid",
            "ScanDebug_Runtime_StatusLoadFilmProfileFailed"
        })
        {
            Assert.Contains(key, english);
            Assert.Contains(key, chinese);
        }

        Assert.DoesNotContain("loaded", englishResources["ScanDebug_Runtime_StatusFilmProfileStaged"], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("applied", englishResources["ScanDebug_Runtime_StatusFilmProfileStaged"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("staged", englishResources["ScanDebug_Runtime_StatusFilmProfileStaged"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("loaded in the editor", englishResources["ScanDebug_Runtime_StatusFilmProfileApplied"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("已载入编辑器", chineseResources["ScanDebug_Runtime_StatusFilmProfileApplied"], StringComparison.Ordinal);
        Assert.Empty(GetPlaceholderIndexes(englishResources["ScanDebug_Runtime_StatusFilmProfileImportInvalid"]));
        Assert.Empty(GetPlaceholderIndexes(chineseResources["ScanDebug_Runtime_StatusFilmProfileImportInvalid"]));

        Assert.Equal(
            GetPlaceholderIndexes(englishResources["ScanDebug_Runtime_StatusFilmProfileInvalidWithSummary"]),
            GetPlaceholderIndexes(chineseResources["ScanDebug_Runtime_StatusFilmProfileInvalidWithSummary"]));
    }

    [Fact]
    public void ValidationCodesAndFields_HaveRuntimeMappingsAndResources()
    {
        var validationModel = ReadCoreText("Models", "ScanFilmProfileDraft.cs");
        var presenter = ReadAppText("Helpers", "FilmProfileValidationTextPresenter.cs");
        var english = ReadResourceNames("en-us");
        var chinese = ReadResourceNames("zh-CN");
        var codes = ExtractEnumNames(validationModel, "ScanFilmProfileValidationCode");
        var expectedValidationResourceKeys = new[]
        {
            "FilmProfile_Validation_DocumentMissing",
            "FilmProfile_Validation_ChannelProfilesMissing",
            "FilmProfile_Validation_MalformedJson",
            "FilmProfile_Validation_SchemaVersionMissing",
            "FilmProfile_Validation_SchemaVersionUnsupported",
            "FilmProfile_Validation_ProfileNameMissing",
            "FilmProfile_Validation_ProfileNameInvalid",
            "FilmProfile_Validation_SavedAtUtcInvalid",
            "FilmProfile_Validation_ChannelRoleInvalid",
            "FilmProfile_Validation_ChannelParametersInvalid",
            "FilmProfile_Validation_ChannelRoleDuplicate",
            "FilmProfile_Validation_NoValidChannelProfiles",
            "FilmProfile_Validation_ColorManagementInvalid",
            "FilmProfile_Validation_AlignmentModeInvalid",
            "FilmProfile_Validation_DngExportModeInvalid",
            "FilmProfile_Validation_AcquisitionInputInvalid",
            "FilmProfile_Validation_RoiInputInvalid",
            "FilmProfile_Validation_ScanRecipeInputInvalid",
            "FilmProfile_Validation_GenericInputInvalid"
        };

        Assert.Equal(16, codes.Length);
        foreach (var key in expectedValidationResourceKeys)
        {
            Assert.Contains(key, english);
            Assert.Contains(key, chinese);
        }

        Assert.Contains("GetValidationIssueText", presenter, StringComparison.Ordinal);
        Assert.Contains("ToResourceKey", presenter, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidationPresenter_UsesLocalizedGenericFallbackForUnknownKeys()
    {
        var presenter = ReadAppText("Helpers", "FilmProfileValidationTextPresenter.cs");
        var english = ReadResourceNames("en-us");
        var chinese = ReadResourceNames("zh-CN");

        Assert.Contains("FilmProfile_Validation_GenericInputInvalid", presenter, StringComparison.Ordinal);
        Assert.Contains("GetLocalizedOrFallback", presenter, StringComparison.Ordinal);
        Assert.DoesNotContain("resourceKey.GetLocalized()", presenter, StringComparison.Ordinal);
        Assert.DoesNotContain("resourceKey.GetLocalizedFormat(", presenter, StringComparison.Ordinal);
        Assert.Contains("FilmProfile_Validation_GenericInputInvalid", english);
        Assert.Contains("FilmProfile_Validation_GenericInputInvalid", chinese);
    }

    [Fact]
    public void ScanDebugValidationSummary_UsesLocalizedRuntimeIssues()
    {
        var scanDebugSource = ReadAppText("ViewModels", "ScanDebugViewModel.cs");

        Assert.Contains("FilmProfileValidationTextPresenter.GetValidationIssueText", scanDebugSource, StringComparison.Ordinal);
        Assert.Contains("FilmProfileValidationSummary", scanDebugSource, StringComparison.Ordinal);
        Assert.DoesNotContain("FilmProfileValidationIssues.Select(issue => issue.MessageKey)", scanDebugSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Todo4CjkConfirmationCopy_IsConciseAndRuntimeXamlCopiesStaySynchronized()
    {
        var chinese = ReadResources("zh-CN");

        Assert.Equal(
            "选择其他文件会替换暂存配置或导入错误。取消则保留当前结果。",
            chinese["ScanDebug_Runtime_FilmProfileImportReplacementConfirmationMessage"]);
        Assert.Equal(
            chinese["ScanDebug_Runtime_FilmProfileImportReplacementConfirmationMessage"],
            chinese["ScanDebug_FilmProfileWorkbenchImportReplacementConfirmationMessage.Text"]);
        Assert.DoesNotContain("文件选择器", chinese["ScanDebug_Runtime_FilmProfileImportReplacementConfirmationMessage"], StringComparison.Ordinal);

        Assert.Equal(
            "新建配置会丢弃暂存配置或导入错误。取消则保留当前设置。",
            chinese["ScanDebug_Runtime_FilmProfileImportDiscardConfirmationMessage"]);
        Assert.Equal(
            chinese["ScanDebug_Runtime_FilmProfileImportDiscardConfirmationMessage"],
            chinese["ScanDebug_FilmProfileWorkbenchImportDiscardConfirmationMessage.Text"]);
        Assert.DoesNotContain("确认前", chinese["ScanDebug_Runtime_FilmProfileImportDiscardConfirmationMessage"], StringComparison.Ordinal);
    }

    [Fact]
    public void Todo4StagedValidValidationInfoBar_UsesLocalizedNonEmptyMessage()
    {
        var scanDebugSource = ReadAppText("ViewModels", "ScanDebugViewModel.cs");
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Equal("Parameter checks passed", english["ScanDebug_FilmProfileWorkbenchValidationValid"]);
        Assert.Equal("参数检查通过", chinese["ScanDebug_FilmProfileWorkbenchValidationValid"]);
        Assert.Contains("public string StagedFilmProfileImportValidationSummary =>", scanDebugSource, StringComparison.Ordinal);
        Assert.Contains("StagedFilmProfileImportValidationIssues.Count == 0", scanDebugSource, StringComparison.Ordinal);
        Assert.Contains("\"ScanDebug_FilmProfileWorkbenchValidationValid\".GetLocalized()", scanDebugSource, StringComparison.Ordinal);
        Assert.Contains("FormatFilmProfileValidationIssues(StagedFilmProfileImportValidationIssues)", scanDebugSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Todo4InvalidImportHighDpiValidationCopy_IsConciseAndUsesFriendlyFieldNames()
    {
        const string key = "FilmProfile_Validation_ChannelParametersInvalid";
        var scanDebugSource = ReadAppText("ViewModels", "ScanDebugViewModel.cs");
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Equal("Correct the selected channel calibration parameters.", english[key]);
        foreach (var code in english.Keys.Where(key => key.StartsWith("FilmProfile_Validation_", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain("before saving", english[code], StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("保存前", chinese[code], StringComparison.Ordinal);
            Assert.DoesNotContain("保存或应用", chinese[code], StringComparison.Ordinal);
        }
        Assert.Equal("请修正通道校准参数。", chinese[key]);
        Assert.Equal(GetPlaceholderIndexes(english[key]), GetPlaceholderIndexes(chinese[key]));
        Assert.DoesNotContain("保存前", chinese[key], StringComparison.Ordinal);
        Assert.DoesNotContain("所选", chinese[key], StringComparison.Ordinal);
        Assert.Contains("$\"{FilmProfileValidationTextPresenter.GetFieldDisplayName(issue.FieldPath)}: {FilmProfileValidationTextPresenter.GetValidationIssueText(issue)}\"", scanDebugSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Todo19RoiIssueDisplay_UsesLocalizedMessagesWithTechnicalPathSecondary()
    {
        var xaml = ReadAppText("Views", "ScanDebugPage.xaml");
        var viewModel = ReadAppText("ViewModels", "ScanDebugViewModel.cs");
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Contains("ItemsSource=\"{x:Bind ViewModel.WorkbenchAdcRoiValidationIssueDisplays, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{x:Bind ViewModel.FocusRoiValidationIssueDisplays, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{x:Bind ViewModel.ImageReferenceRoiValidationIssueDisplays, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        var template = Assert.Single(XDocument.Parse(xaml).Descendants(), element =>
            (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "PrototypeRoiIssueTemplate");
        var issueButton = Assert.Single(template.Descendants(), element => element.Name.LocalName == "Button");
        Assert.Equal("{Binding DataContext.NavigateToRoiIssueCommand, ElementName=ScanDebugRootGrid}", (string?)issueButton.Attribute("Command"));
        Assert.Equal("{Binding Issue}", (string?)issueButton.Attribute("CommandParameter"));
        Assert.Equal("{Binding AutomationId}", (string?)issueButton.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{Binding AutomationName}", (string?)issueButton.Attribute("AutomationProperties.Name"));
        Assert.Equal("{Binding TechnicalPath}", (string?)issueButton.Attribute("AutomationProperties.HelpText"));
        Assert.Equal("{Binding TechnicalPath}", (string?)issueButton.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{Binding Message}", (string?)Assert.Single(template.Descendants(), element => element.Name.LocalName == "TextBlock").Attribute("Text"));
        Assert.Contains("=> BuildRoiValidationIssueDisplays(BuildWorkbenchAdcRoiValidationIssues());",
            ReadAppText("ViewModels", "ScanDebugViewModel.PrototypeWorkbench.cs"), StringComparison.Ordinal);
        Assert.Contains("AutomationId = FormatRoiIssueAutomationId(issue)", viewModel, StringComparison.Ordinal);
        Assert.Contains("if (!TryResolveRoiEditorTarget(issue, out var target, out var selection))", viewModel, StringComparison.Ordinal);
        Assert.DoesNotContain("ItemsSource=\"{x:Bind ViewModel.AdcRoiValidationIssues, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ItemsSource=\"{x:Bind ViewModel.FocusRoiValidationIssues, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ItemsSource=\"{x:Bind ViewModel.ImageReferenceRoiValidationIssues, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("AutomationProperties.Name=\"{Binding FieldPath}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("$\"{issue.Owner}.{issue.FieldPath}: {issue.Code}\"", viewModel, StringComparison.Ordinal);

        foreach (var key in RequiredRoiIssueResourceKeys())
        {
            Assert.True(english.TryGetValue(key, out var englishValue), $"Missing en-US resource {key}");
            Assert.True(chinese.TryGetValue(key, out var chineseValue), $"Missing zh-CN resource {key}");
            Assert.False(string.IsNullOrWhiteSpace(englishValue), $"Empty en-US resource {key}");
            Assert.False(string.IsNullOrWhiteSpace(chineseValue), $"Empty zh-CN resource {key}");
        }

        foreach (var value in GetVisibleRoiIssueValues(english, chinese))
        {
            Assert.DoesNotContain("EffectiveRange", value, StringComparison.Ordinal);
            Assert.DoesNotContain("ColumnRange", value, StringComparison.Ordinal);
            Assert.DoesNotContain("FocusLeftRange", value, StringComparison.Ordinal);
            Assert.DoesNotContain("OutOfBounds", value, StringComparison.Ordinal);
            Assert.DoesNotContain("TooNarrow", value, StringComparison.Ordinal);
        }

        Assert.Equal("Set the active and shield ranges used for black/white calibration.", english["ScanDebug_AdcRoiEditorHelpText.Text"]);
        Assert.Equal("设置黑白场校准使用的有效区和遮光区。", chinese["ScanDebug_AdcRoiEditorHelpText.Text"]);
        Assert.Equal("Set the overall, left and right ranges used for autofocus.", english["ScanDebug_FocusRoiEditorHelpText.Text"]);
        Assert.Equal("设置自动对焦使用的整体、左侧和右侧范围。", chinese["ScanDebug_FocusRoiEditorHelpText.Text"]);
        Assert.Equal("ROI 已修改，尚未应用。\n请点击“应用 ROI”。", chinese["ScanDebug_Runtime_RoiRangeChanged"]);
        Assert.Equal("{0} - {1}\n{2}", chinese["ScanDebug_Runtime_RoiIssueMessage"]);
        Assert.Equal(GetPlaceholderIndexes(english["ScanDebug_Runtime_RoiIssueMessage"]), GetPlaceholderIndexes(chinese["ScanDebug_Runtime_RoiIssueMessage"]));
        Assert.DoesNotContain("并且", chinese["ScanDebug_AdcRoiEditorHelpText.Text"], StringComparison.Ordinal);
        Assert.DoesNotContain("可编辑文本", chinese["ScanDebug_FocusRoiEditorHelpText.Text"], StringComparison.Ordinal);
        Assert.DoesNotContain("提交", chinese["ScanDebug_Runtime_RoiRangeChanged"], StringComparison.Ordinal);
        Assert.Contains("active and shield", english["ScanDebug_AdcRoiEditorHelpText.Text"], StringComparison.Ordinal);
        Assert.Contains("黑白场校准", chinese["ScanDebug_AdcRoiEditorHelpText.Text"], StringComparison.Ordinal);
        Assert.Contains("overall, left and right", english["ScanDebug_FocusRoiEditorHelpText.Text"], StringComparison.Ordinal);
        Assert.Contains("自动对焦", chinese["ScanDebug_FocusRoiEditorHelpText.Text"], StringComparison.Ordinal);
    }

    [Fact]
    public void Stage01ScanDebugMotorSurface_UsesPersistentRunBarStopAndVisibleReadRequiredBindings()
    {
        var xaml = ReadAppText("Views", "ScanDebugPage.xaml");
        var page = ReadAppText("Views", "ScanDebugPage.xaml.cs");
        var axisLabels = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "UpdateMotorAxisLabels");
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Contains("x:Uid=\"ScanDebug_StopAllMotorsButton\"", xaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AutomationId=\"StopAllMotorsButton\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Command=\"{x:Bind ViewModel.StopAllMotorsCommand}\"", xaml, StringComparison.Ordinal);
        var document = XDocument.Parse(xaml);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var run = Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Name") == "WorkbenchRunBar");
        var stop = Assert.Single(run.Descendants(), element => (string?)element.Attribute(x + "Uid") == "ScanDebug_StopAllMotorsButton");
        var content = Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Name") == "WorkbenchContentSplitGrid");
        Assert.DoesNotContain(stop.Ancestors(), element => element.Name.LocalName is "ScrollViewer" or "Flyout");
        Assert.Same(run.Parent, content.Parent);
        Assert.True((int?)run.Attribute("Grid.Row") < (int?)content.Attribute("Grid.Row"),
            "Stop all motors must remain in the non-scrolling run bar above the editor and preview.");
        Assert.Contains("ScanDebug_StopAllMotorsButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText", english.Keys);
        Assert.Contains("ScanDebug_StopAllMotorsButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText", chinese.Keys);
        Assert.Contains("AutomationProperties.HelpText=\"{x:Bind ViewModel.StopDisabledReasonText, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ToolTipService.ToolTip=\"{x:Bind ViewModel.StopDisabledReasonText, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.Equal("No scan is running to stop.", english["ScanDebug_DisabledReasonNoActiveScan"]);
        Assert.Equal("当前没有正在进行的采集。", chinese["ScanDebug_DisabledReasonNoActiveScan"]);

        Assert.Contains("x:Uid=\"ScanDebug_MotionReadRequiredTextBlock\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{x:Bind ViewModel.MotionStateReadRequiredText, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Visibility=\"{x:Bind ViewModel.MotionStateReadRequiredVisibility, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Uid=\"ScanDebug_RefreshMotionButton\"", xaml, StringComparison.Ordinal);

        foreach (var property in new[]
        {
            "Motor1MoveSummaryText",
            "Motor2MoveSummaryText",
            "Motor3MoveSummaryText",
            "Motor1ApplyConfigEffectText",
            "Motor2ApplyConfigEffectText",
            "Motor3ApplyConfigEffectText"
        })
        {
            Assert.Contains(property, xaml, StringComparison.Ordinal);
        }

        foreach (var motorNumber in new[] { 1, 2, 3 })
        {
            Assert.Contains($"ViewModel.Motor{motorNumber}RoleText", axisLabels, StringComparison.Ordinal);
            Assert.Equal($"Move M{motorNumber}", english[$"ScanDebug_Motor{motorNumber}MoveButton.Content"]);
            Assert.Equal($"移动 M{motorNumber}", chinese[$"ScanDebug_Motor{motorNumber}MoveButton.Content"]);
            Assert.Contains($"M{motorNumber}", english[$"ScanDebug_Motor{motorNumber}ApplyConfigButton.Content"], StringComparison.Ordinal);
            Assert.Contains($"M{motorNumber}", chinese[$"ScanDebug_Motor{motorNumber}ApplyConfigButton.Content"], StringComparison.Ordinal);
            Assert.Contains($"AutomationProperties.HelpText=\"{{x:Bind ViewModel.Motor{motorNumber}DisplayStatusText, Mode=OneWay}}\"", xaml, StringComparison.Ordinal);
            Assert.Contains($"Text=\"{{x:Bind ViewModel.Motor{motorNumber}MoveValue, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}}\"", xaml, StringComparison.Ordinal);
            Assert.Contains($"Text=\"{{x:Bind ViewModel.Motor{motorNumber}SpeedValue, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}}\"", xaml, StringComparison.Ordinal);
            Assert.Contains($"ItemsSource=\"{{x:Bind ViewModel.Motor{motorNumber}MoveDirectionOptions, Mode=OneWay}}\"", xaml, StringComparison.Ordinal);
            Assert.Contains($"SelectedValuePath=\"Token\" SelectedValue=\"{{x:Bind ViewModel.Motor{motorNumber}MoveDirection, Mode=TwoWay}}\"", xaml, StringComparison.Ordinal);
            Assert.Contains($"SelectedItem=\"{{x:Bind ViewModel.Motor{motorNumber}MoveUnit, Mode=TwoWay}}\"", xaml, StringComparison.Ordinal);
        }
        Assert.Contains("PrototypeMotor1Select, PrototypeMotor2Select, PrototypeMotor3Select", axisLabels, StringComparison.Ordinal);
        Assert.Contains("SelectedMotorLabel.Text = roles[index];", axisLabels, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName(selectors[index], label);", axisLabels, StringComparison.Ordinal);
        Assert.Contains("ToolTipService.SetToolTip(selectors[index], label);", axisLabels, StringComparison.Ordinal);

        Assert.Equal("{0}.\nRequested move is invalid: {1}", english["ScanDebug_Runtime_MotorMoveSummaryInvalid"]);
        Assert.Equal("{0}。\n请求移动无效：{1}", chinese["ScanDebug_Runtime_MotorMoveSummaryInvalid"]);
    }

    [Fact]
    public void Todo8EmptyNameFallback_IsPresentationOnlyAndResourcesStayPaired()
    {
        var scanDebugSource = ReadAppText("ViewModels", "ScanDebugViewModel.cs");
        var xaml = ReadAppText("Views", "ScanDebugPage.xaml");
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Equal("Untitled profile", english["ScanDebug_Runtime_FilmProfileUntitled"]);
        Assert.Equal("未命名胶片配置", chinese["ScanDebug_Runtime_FilmProfileUntitled"]);
        var presentation = scanDebugSource[scanDebugSource.IndexOf("public string CurrentProfileNameText =>", StringComparison.Ordinal)
            ..scanDebugSource.IndexOf("private static string GetFilmProfileDisplayName", StringComparison.Ordinal)];
        Assert.Contains("string.IsNullOrWhiteSpace(FilmProfileFileName)", presentation, StringComparison.Ordinal);
        Assert.Contains("? \"ScanDebug_Runtime_FilmProfileUntitled\".GetLocalized()", presentation, StringComparison.Ordinal);
        Assert.Contains(": FilmProfileFileName;", presentation, StringComparison.Ordinal);
        Assert.DoesNotContain("FilmProfileName = \"ScanDebug_Runtime_FilmProfileUntitled\".GetLocalized()", scanDebugSource, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"{x:Bind ViewModel.FilmProfileName, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{x:Bind ViewModel.CurrentProfileNameText, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Todo8_ProfileNameInvalidWarningCopy_DescribesUntitledFallbackWithoutBlockingSave()
    {
        const string key = "FilmProfile_Validation_ProfileNameInvalid";
        var english = ReadResources("en-us");
        var chinese = ReadResources("zh-CN");

        Assert.Equal("Profile name is empty; the UI shows Untitled until you name it.", english[key]);
        Assert.Equal("配置名称为空；命名前界面会显示未命名。", chinese[key]);
        Assert.Equal(GetPlaceholderIndexes(english[key]), GetPlaceholderIndexes(chinese[key]));
        Assert.DoesNotContain("before saving", english[key], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("non-empty", english[key], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("保存前", chinese[key], StringComparison.Ordinal);
        Assert.DoesNotContain("非空", chinese[key], StringComparison.Ordinal);
    }

    [Fact]
    public void ScanDebugJsonActions_HaveLocalizedButtonResources()
    {
        var xaml = ReadAppText("Views", "ScanDebugPage.xaml");
        var document = XDocument.Parse(xaml);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var english = ReadResourceNames("en-us");
        var chinese = ReadResourceNames("zh-CN");

        foreach (var (uid, command) in new[]
        {
            ("ScanDebug_ConfigurationFileNewItem", "NewFilmProfileCommand"),
            ("ScanDebug_ConfigurationFileOpenItem", "LoadFilmProfileJsonCommand"),
            ("ScanDebug_ConfigurationFileSaveItem", "SaveFilmProfileJsonCommand")
        })
        {
            var item = Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Uid") == uid);
            Assert.Equal("MenuFlyoutItem", item.Name.LocalName);
            Assert.Equal($"{{x:Bind ViewModel.{command}}}", (string?)item.Attribute("Command"));
            Assert.Null(item.Attribute("Click"));
            foreach (var suffix in new[] { ".Text", ".[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name" })
            {
                Assert.Contains(uid + suffix, english);
                Assert.Contains(uid + suffix, chinese);
            }
        }

        const string saveUid = "ScanDebug_SaveCurrentConfigurationButton";
        var save = Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Uid") == saveUid);
        Assert.Equal("Button", save.Name.LocalName);
        Assert.Equal("{x:Bind ViewModel.SaveFilmProfileJsonCommand}", (string?)save.Attribute("Command"));
        const string automationPrefix = ".[using:Microsoft.UI.Xaml.Automation]AutomationProperties.";
        foreach (var culture in new[] { "en-us", "zh-CN" })
        {
            var resources = ReadResources(culture);
            var label = resources[saveUid + ".Content"];
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.Equal(label, resources[saveUid + automationPrefix + "Name"]);
            Assert.Equal(label, resources["ScanDebug_ConfigurationFileSaveItem.Text"]);
            Assert.Equal(label, resources["ScanDebug_ConfigurationFileSaveItem" + automationPrefix + "Name"]);
            Assert.Equal(label, resources["PrototypeShell_SaveProfile.Content"]);
            Assert.False(string.IsNullOrWhiteSpace(resources[saveUid + automationPrefix + "HelpText"]));
        }

        foreach (var key in new[]
        {
            "ScanDebug_FilmProfileWorkbenchLifecycleApplyStagedButton.Content",
            "ScanDebug_FilmProfileWorkbenchLifecycleDiscardStagedButton.Content",
            "ScanDebug_FilmProfileWorkbenchLifecycleApplyStagedButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
            "ScanDebug_FilmProfileWorkbenchLifecycleDiscardStagedButton.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name"
        })
        {
            Assert.Contains(key[..key.IndexOf('.')], xaml, StringComparison.Ordinal);
            Assert.Contains(key, english);
            Assert.Contains(key, chinese);
        }
    }
    private static string[] RequiredRoiIssueResourceKeys()
    {
        var fixedKeys = new[]
        {
            "ScanDebug_Runtime_RoiIssueMessage",
            "ScanDebug_Runtime_RoiIssueStatusFormat",
            "ScanDebug_Runtime_RoiIssueTechnicalPath",
            "ScanDebug_Runtime_RoiIssueAutomationName",
            "ScanDebug_Runtime_RoiIssueOwner_Unknown",
            "ScanDebug_Runtime_RoiIssueField_EffectiveRange",
            "ScanDebug_Runtime_RoiIssueField_ShieldRange",
            "ScanDebug_Runtime_RoiIssueField_FocusLeftRange",
            "ScanDebug_Runtime_RoiIssueField_FocusRightRange",
            "ScanDebug_Runtime_RoiIssueField_FocusOverallRange",
            "ScanDebug_Runtime_RoiIssueField_ColumnRange",
            "ScanDebug_Runtime_RoiIssueField_RoiSelection",
            "ScanDebug_Runtime_RoiIssueField_RoiSettings",
            "ScanDebug_Runtime_RoiIssueField_Unknown",
            "ScanDebug_Runtime_RoiIssueCode_Unknown"
        };
        var ownerKeys = Enum.GetNames<ScanRoiOperationOwner>().Select(owner => $"ScanDebug_Runtime_RoiIssueOwner_{owner}");
        var codeKeys = Enum.GetNames<ScanRoiValidationCode>().Select(code => $"ScanDebug_Runtime_RoiIssueCode_{code}");
        return fixedKeys.Concat(ownerKeys).Concat(codeKeys).Distinct(StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<string> GetVisibleRoiIssueValues(params Dictionary<string, string>[] resources)
    {
        foreach (var resourceSet in resources)
        {
            foreach (var key in RequiredRoiIssueResourceKeys())
            {
                if (key == "ScanDebug_Runtime_RoiIssueTechnicalPath" || key == "ScanDebug_Runtime_RoiIssueAutomationName")
                    continue;

                yield return resourceSet[key];
            }
        }
    }

    private static int CountOccurrences(string source, string value)
        => source.Split(value, StringSplitOptions.None).Length - 1;
}
