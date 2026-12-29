#if NET472
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

namespace AntigravityBypassUI.Core.Compatibility
{
    internal static class NetFxPolyfills
    {
        private static int _tlsInitialized;

        public static void EnsureTls12Enabled()
        {
            if (System.Threading.Interlocked.Exchange(ref _tlsInitialized, 1) != 0)
                return;

            try
            {
                ServicePointManager.SecurityProtocol |=
                    SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            }
            catch
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                }
                catch
                {
                    // Ignore on restricted environments.
                }
            }
        }
    }
}

namespace AntigravityBypassUI.Core
{
    public static class PlatformCompat
    {
        public static bool IsWindows() => true;
        public static bool IsMacOS() => false;
        public static bool IsMacCatalyst() => false;
        public static bool IsLinux() => false;

        public static bool IsWindows7OrOlder()
        {
            var v = Environment.OSVersion.Version;
            return v.Major < 6 || (v.Major == 6 && v.Minor <= 1);
        }

        public static string GetArchitectureLabel() =>
            Environment.Is64BitProcess ? "X64" : "X86";

        public static string GetArchitectureToken() =>
            Environment.Is64BitProcess ? "x64" : "x86";
    }
}
#else
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AntigravityBypassUI.Core.Compatibility
{
    internal static class NetFxPolyfills
    {
        public static void EnsureTls12Enabled() { }
    }
}

namespace AntigravityBypassUI.Core
{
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

        public static bool IsWindows7OrOlder() =>
            OperatingSystem.IsWindows() && Environment.OSVersion.Version < new Version(6, 2);

        public static string GetArchitectureLabel() =>
            RuntimeInformation.ProcessArchitecture.ToString();

        public static string GetArchitectureToken() =>
            RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
    }
}
#endif
