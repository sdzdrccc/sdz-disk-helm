namespace SdzDiskHelm.Windows.Apps;

/// <summary>
/// Store 应用的显示名在清单里多是 ms-resource 资源引用，直接读只能拿到英文包名。
/// 这里维护常用应用的中文名，覆盖 Windows 自带的那批；表里没有的仍用英文名。
/// </summary>
internal static class StoreAppNames
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.WindowsCalculator"] = "计算器",
        ["Microsoft.WindowsNotepad"] = "记事本",
        ["Microsoft.Paint"] = "画图",
        ["Microsoft.MSPaint"] = "画图",
        ["Microsoft.Windows.Photos"] = "照片",
        ["Microsoft.WindowsCamera"] = "相机",
        ["Microsoft.WindowsSoundRecorder"] = "录音机",
        ["Microsoft.WindowsAlarms"] = "闹钟和时钟",
        ["Microsoft.WindowsMaps"] = "地图",
        ["Microsoft.BingNews"] = "资讯",
        ["Microsoft.BingWeather"] = "MSN 天气",
        ["Microsoft.ZuneMusic"] = "媒体播放器",
        ["Microsoft.ZuneVideo"] = "电影和电视",
        ["Microsoft.GamingApp"] = "Xbox",
        ["Microsoft.XboxApp"] = "Xbox 控制台小帮手",
        ["Microsoft.XboxGamingOverlay"] = "Xbox Game Bar",
        ["Microsoft.MicrosoftSolitaireCollection"] = "微软纸牌",
        ["Microsoft.MicrosoftStickyNotes"] = "便笺",
        ["Microsoft.Todos"] = "Microsoft To Do",
        ["Microsoft.YourPhone"] = "手机连接",
        ["Microsoft.PowerAutomateDesktop"] = "Power Automate",
        ["Microsoft.Microsoft3DViewer"] = "3D 查看器",
        ["Microsoft.MixedReality.Portal"] = "混合现实门户",
        ["Microsoft.GetHelp"] = "获取帮助",
        ["MicrosoftCorporationII.QuickAssist"] = "快速助手",
        ["Microsoft.SkypeApp"] = "Skype",
        ["Microsoft.WindowsStore"] = "Microsoft Store",
        ["Microsoft.StorePurchaseApp"] = "Store 购买应用",
        ["Microsoft.SecHealthUI"] = "Windows 安全中心",
        ["Microsoft.WindowsTerminal"] = "Windows 终端",
        ["Microsoft.ScreenSketch"] = "截图工具",
        ["Microsoft.WindowsFeedbackHub"] = "反馈中心",
        ["Microsoft.DesktopAppInstaller"] = "应用安装程序",
        ["Microsoft.WindowsCommunicationsApps"] = "邮件和日历",
        ["Microsoft.Windows.DevHome"] = "开发主页",
        ["Microsoft.Windows.CloudExperienceHost"] = "Windows 云体验主机",
        ["Microsoft.AV1VideoExtension"] = "AV1 视频扩展",
        ["Microsoft.HEIFImageExtension"] = "HEIF 图像扩展",
        ["Microsoft.HEVCVideoExtension"] = "HEVC 视频扩展",
        ["Microsoft.VP9VideoExtensions"] = "VP9 视频扩展",
        ["Microsoft.WebMediaExtensions"] = "Web 媒体扩展",
        ["Microsoft.WebpImageExtension"] = "Webp 图像扩展",
        ["Microsoft.MPEG2VideoExtension"] = "MPEG-2 视频扩展",
        ["Microsoft.RawImageExtension"] = "原始图像扩展",
    };

    public static bool TryGet(string packageName, out string name) => Map.TryGetValue(packageName, out name!);
}
