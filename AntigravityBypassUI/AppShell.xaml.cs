using AntigravityBypassUI.Core;

namespace AntigravityBypassUI;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        Title = AppMetadata.WindowTitle;
        MainShellContent.Title = AppMetadata.WindowTitle;
    }
}
