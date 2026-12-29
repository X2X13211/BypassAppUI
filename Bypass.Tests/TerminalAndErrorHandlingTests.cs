using System.ComponentModel;
using System.Net.Http;
using AntigravityBypassUI.Core.Diagnostics;
using AntigravityBypassUI.Core.Models;
using AntigravityBypassUI.Core.Services;

namespace Bypass.Tests;

public sealed class TerminalAndErrorHandlingTests
{
    [Fact]
    public void TerminalOutputProcessor_ParsesStatusBoxAndAutoRepliesAndMenu()
    {
        var processor = new TerminalOutputProcessor();
        var chunk = """
            ╭─ Текущий статус ────────────────────╮
            │  Обход             ✓ Включён        │
            │  Фоновая служба    ✓ Работает · 0   │
            │  Antigravity       ✓ Настроено      │
            │  Antigravity IDE   ✗ Не настроено   │
            │  Antigravity CLI   ✓ Настроено      │
            ╰─────────────────────────────────────╯
            [1] Отключить/удалить неработающие прокси
            ✓ Готово — обход включён
            Выберите действие [0-7]:
            """.Replace("\r\n", "\n");

        var result = processor.ProcessChunk(chunk);

        Assert.True(result.MainMenuReady);
        Assert.Contains(result.AutoReplies, r => r == CliAutoReplyKind.DisableConflictingProxies);
        Assert.Contains(result.LogLines, l => l.Contains("✓ Готово"));

        var bypass = result.StatusUpdates.Single(s => s.Field == CliStatusField.Bypass);
        Assert.Equal("Включён", bypass.DisplayText);
        Assert.Equal(CliStatusTone.Positive, bypass.Tone);

        var ide = result.StatusUpdates.Single(s => s.Field == CliStatusField.AntigravityIde);
        Assert.Equal(CliStatusTone.Warning, ide.Tone);
    }

    [Fact]
    public void TerminalOutputProcessor_StripsBrailleSpinnerAndDetectsErrorMode()
    {
        var processor = new TerminalOutputProcessor();
        var res = processor.ProcessChunk("⠋ Ошибка: не удалось применить NRPT\nДетали ошибки: access denied\n");

        Assert.True(res.ErrorModeTriggered);
        Assert.True(processor.ErrorLogMode);
        Assert.Equal(2, res.LogLines.Count);
        Assert.DoesNotContain('⠋', res.LogLines[0]);
    }

    [Fact]
    public void ErrorFormatter_ProducesFriendlyRussianMessages()
    {
        var winDivertEx = new UnauthorizedAccessException("Access to the path 'WinDivert64.sys' is denied.");
        var formattedWinDivert = ErrorFormatter.Format(winDivertEx);
        Assert.Contains("WinDivert", formattedWinDivert);
        Assert.Contains("администратора", formattedWinDivert);

        var rateLimitEx = new HttpRequestException("Response status code does not indicate success: 403 (Forbidden).");
        Assert.Contains("403/429", ErrorFormatter.Format(rateLimitEx));

        var elevationEx = new Win32Exception(740);
        Assert.Contains("администратора", ErrorFormatter.Format(elevationEx));

        var timeoutEx = new OperationCanceledException();
        Assert.Contains("отменена", ErrorFormatter.Format(timeoutEx));
    }

    [Fact]
    public void FileSettingsStoreAndLogger_PersistAndRecoverSafely()
    {
        using var temp = new TempDirectoryScope();
        var settingsPath = temp.SubPath("settings.json");
        var store = new FileSettingsStore(settingsPath);

        store.Set("ZapretStrategyName", "general (ALT)");
        store.SetInt("AppThemePalette", 1);

        var reloaded = new FileSettingsStore(settingsPath);
        Assert.Equal("general (ALT)", reloaded.Get("ZapretStrategyName", "Авто"));
        Assert.Equal(1, reloaded.GetInt("AppThemePalette", 0));

        reloaded.Remove("ZapretStrategyName");
        Assert.Equal("Авто", new FileSettingsStore(settingsPath).Get("ZapretStrategyName", "Авто"));

        var logDir = temp.SubPath("logs");
        var logger = new FileAppLogger(logDir);
        logger.Error("Test", "Smoke error", new InvalidOperationException("Boom"));
        Assert.True(File.Exists(logger.LogFilePath));
        Assert.Contains("Smoke error", File.ReadAllText(logger.LogFilePath));
    }

    [Fact]
    public void AntigravityLocator_ValidatesDirectoryCorrectly()
    {
        using var temp = new TempDirectoryScope();
        var invalidDir = temp.SubPath("NotAntigravity");
        Directory.CreateDirectory(invalidDir);
        Assert.False(AntigravityLocator.IsValidFolder(invalidDir));

        var validDir = temp.SubPath("Antigravity");
        Directory.CreateDirectory(validDir);
        File.WriteAllText(Path.Combine(validDir, "Antigravity.exe"), "stub");
        Assert.True(AntigravityLocator.IsValidFolder(validDir));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BypassProcessService_RunsProcessCapturesOutputAndHandlesMissingExe(bool forceStandardPipes)
    {
        using var svc = new BypassProcessService(new NullAppLogger());
        await Assert.ThrowsAsync<FileNotFoundException>(() => svc.StartAsync(@"C:\NonExistent\missing_bypass.exe"));

        var output = string.Empty;
        var outputLock = new object();
        var exitedTcs = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        svc.OutputReceived += chunk => { lock (outputLock) output += chunk; };
        svc.ProcessExited += code => exitedTcs.TrySetResult(code);

        var cmdExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        await svc.StartAsync(cmdExe, "/c echo BYPASS_FUNCTIONAL_OK", forceStandardPipes);

        var completed = await Task.WhenAny(exitedTcs.Task, Task.Delay(5000));
        Assert.Equal(exitedTcs.Task, completed);
        Assert.Equal(0, await exitedTcs.Task);
        lock (outputLock)
        {
            Assert.Contains("BYPASS_FUNCTIONAL_OK", output);
        }
    }
}
