using System.Runtime.InteropServices;

namespace AntigravityBypassUI.Launcher;

internal static class Win32MessageBox
{
    private const uint MbOk = 0x00000000;
    private const uint MbIconError = 0x00000010;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    public static void ShowError(string message, string title = "Bypass — Ошибка запуска")
    {
        try
        {
            MessageBoxW(IntPtr.Zero, message, title, MbOk | MbIconError);
        }
        catch
        {
            // Ignore UI errors if desktop session is unavailable.
        }
    }
}
