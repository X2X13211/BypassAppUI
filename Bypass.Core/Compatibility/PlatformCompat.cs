using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AntigravityBypassUI.Core;

public static class PlatformCompat
{
    [SupportedOSPlatformGuard("windows")]
    public static bool IsWindows() => OperatingSystem.IsWindows();

    [SupportedOSPlatformGuard("macos")]
    public static bool IsMacOS() => OperatingSystem.IsMacOS();

    [SupportedOSPlatformGuard("maccatalyst")]
    public static bool IsMacCatalyst() => OperatingSystem.IsMacCatalyst();

    [SupportedOSPlatformGuard("linux")]
    public static bool IsLinux() => OperatingSystem.IsLinux();

    public static string GetArchitectureLabel() =>
        RuntimeInformation.ProcessArchitecture.ToString();

    public static string GetArchitectureToken() =>
        RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
}
