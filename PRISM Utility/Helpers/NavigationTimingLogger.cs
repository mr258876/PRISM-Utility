using PRISM_Utility.Core.Contracts.Services;

namespace PRISM_Utility.Helpers;

internal static class NavigationTimingLogger
{
    internal static IPrismLogger? Logger { get; set; }

    public static void Write(string message, PrismLogLevel level = PrismLogLevel.Debug)
        => Logger.TryLog(level, "Navigation", message);
}
