#if NET472
using System.IO;
using System.Net.Http;

namespace AntigravityBypassUI.Core.Compatibility
{
    internal static class FrameworkExtensions
    {
        public static bool Contains(this string source, string value, StringComparison comparisonType) =>
            source.IndexOf(value, comparisonType) >= 0;

        public static string Replace(this string source, string oldValue, string newValue, StringComparison comparisonType)
        {
            if (string.IsNullOrEmpty(oldValue) || comparisonType == StringComparison.Ordinal)
                return source.Replace(oldValue, newValue);

            var sb = new System.Text.StringBuilder(source.Length);
            var index = 0;
            while (true)
            {
                var found = source.IndexOf(oldValue, index, comparisonType);
                if (found < 0)
                {
                    sb.Append(source, index, source.Length - index);
                    break;
                }

                sb.Append(source, index, found - index);
                sb.Append(newValue);
                index = found + oldValue.Length;
            }

            return sb.ToString();
        }

        public static Task<Stream> ReadAsStreamAsync(this HttpContent content, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return content.ReadAsStreamAsync();
        }

        public static Task<string> ReadAsStringAsync(this HttpContent content, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return content.ReadAsStringAsync();
        }

        public static Task WriteAllTextAsync(string path, string contents, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            File.WriteAllText(path, contents);
            return Task.CompletedTask;
        }

        public static void KillProcessTree(this System.Diagnostics.Process process)
        {
            try
            {
                using var killer = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "taskkill.exe",
                    Arguments = $"/PID {process.Id} /T /F",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });
                killer?.WaitForExit(1500);
            }
            catch
            {
                // Ignore taskkill errors and fall back to Process.Kill
            }

            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }
}
#else
using System.IO;

namespace AntigravityBypassUI.Core.Compatibility
{
    internal static class FrameworkExtensions
    {
        public static Task WriteAllTextAsync(string path, string contents, CancellationToken ct) =>
            File.WriteAllTextAsync(path, contents, ct);

        public static void KillProcessTree(this System.Diagnostics.Process process) =>
            process.Kill(entireProcessTree: true);
    }
}
#endif
