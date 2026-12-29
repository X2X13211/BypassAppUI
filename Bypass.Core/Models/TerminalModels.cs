namespace AntigravityBypassUI.Core.Models;

public enum CliStatusTone
{
    Neutral,
    Positive,
    Warning
}

public enum CliStatusField
{
    Bypass,
    BackgroundService,
    AntigravityApp,
    AntigravityIde,
    AntigravityCli
}

public sealed record CliStatusUpdate(CliStatusField Field, string DisplayText, CliStatusTone Tone);

public enum CliAutoReplyKind
{
    CloseAntigravity,
    SavePath,
    DisableConflictingProxies,
    ApplyDoctorAutofix,
    PressEnter
}

public sealed record TerminalProcessingResult(
    IReadOnlyList<string> LogLines,
    IReadOnlyList<CliStatusUpdate> StatusUpdates,
    IReadOnlyList<CliAutoReplyKind> AutoReplies,
    bool MainMenuReady,
    bool SubMenuReady,
    bool PathInputPromptReady,
    bool ErrorModeTriggered);
