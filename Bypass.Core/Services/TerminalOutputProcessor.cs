using System.Text;
using System.Text.RegularExpressions;
using AntigravityBypassUI.Core.Compatibility;
using AntigravityBypassUI.Core.Models;

namespace AntigravityBypassUI.Core.Services;

public sealed class TerminalOutputProcessor
{
    private static readonly Regex CleanElapsedSuffixRegex = new(@"\d+:\d{2}$", RegexOptions.Compiled);
    private static readonly Regex TimerSuffixRegex = new(@"\s+\d+\s?(?:с|сек|s)$", RegexOptions.Compiled);

    private readonly StringBuilder _incomingLineBuffer = new();
    private readonly Queue<string> _recentKeys = new();
    private readonly HashSet<string> _recentKeySet = new();

    private bool _inStatusBox;
    private bool _closePromptAnswered;
    private bool _savePathPromptAnswered;
    private bool _proxyPromptAnswered;
    private bool _autofixPromptAnswered;
    private DateTime _lastEnterSentUtc = DateTime.MinValue;

    public bool InPathsSubMenu { get; set; }
    public bool ErrorLogMode { get; set; }
    public DateTime LastOutputUtc { get; private set; } = DateTime.UtcNow;

    public void Reset()
    {
        _incomingLineBuffer.Clear();
        _inStatusBox = false;
        _closePromptAnswered = false;
        _savePathPromptAnswered = false;
        _proxyPromptAnswered = false;
        _autofixPromptAnswered = false;
        InPathsSubMenu = false;
        LastOutputUtc = DateTime.UtcNow;
        ClearRecentKeys();
    }

    public void ResetPathSavePrompt() => _savePathPromptAnswered = false;

    public void ClearRecentKeys()
    {
        _recentKeys.Clear();
        _recentKeySet.Clear();
    }

    public TerminalProcessingResult ProcessChunk(string chunk)
    {
        LastOutputUtc = DateTime.UtcNow;

        var logLines = new List<string>();
        var statusUpdates = new List<CliStatusUpdate>();
        var autoReplies = new List<CliAutoReplyKind>();
        var errorModeTriggered = false;

        _incomingLineBuffer.Append(chunk);
        var content = _incomingLineBuffer.ToString();
        var cleanContent = StripSpinner(content);

        if (cleanContent.Contains("Закрыть Antigravity", StringComparison.OrdinalIgnoreCase) && !_closePromptAnswered)
        {
            _closePromptAnswered = true;
            autoReplies.Add(CliAutoReplyKind.CloseAntigravity);
        }

        if (cleanContent.Contains("Сохранить путь", StringComparison.OrdinalIgnoreCase) && !_savePathPromptAnswered)
        {
            _savePathPromptAnswered = true;
            autoReplies.Add(CliAutoReplyKind.SavePath);
        }

        if (cleanContent.Contains("Отключить/удалить неработающие прокси", StringComparison.OrdinalIgnoreCase) && !_proxyPromptAnswered)
        {
            _proxyPromptAnswered = true;
            autoReplies.Add(CliAutoReplyKind.DisableConflictingProxies);
        }

        if (cleanContent.Contains("Применить указанные исправления", StringComparison.OrdinalIgnoreCase) && !_autofixPromptAnswered)
        {
            _autofixPromptAnswered = true;
            autoReplies.Add(CliAutoReplyKind.ApplyDoctorAutofix);
        }

        var subMenuReady = cleanContent.Contains("Выберите действие [0-2]", StringComparison.OrdinalIgnoreCase);
        var mainMenuReady = !subMenuReady
            && (cleanContent.Contains("Выберите действие [0-7]", StringComparison.OrdinalIgnoreCase)
                || cleanContent.Contains("Выберите действие:", StringComparison.OrdinalIgnoreCase));
        var pathPromptReady = cleanContent.Contains("Путь к папке или файлу Antigravity", StringComparison.OrdinalIgnoreCase);

        var lastNewline = content.LastIndexOf('\n');
        if (lastNewline >= 0)
        {
            var completePart = content.Substring(0, lastNewline);
            _incomingLineBuffer.Clear();
            if (lastNewline + 1 < content.Length)
                _incomingLineBuffer.Append(content.Substring(lastNewline + 1));

            foreach (var rawLine in completePart.Split('\n'))
            {
                if (HandleLine(rawLine, logLines, statusUpdates, autoReplies))
                    errorModeTriggered = true;
            }
        }

        if (subMenuReady || mainMenuReady || pathPromptReady)
        {
            _incomingLineBuffer.Clear();
            if (mainMenuReady)
            {
                _closePromptAnswered = false;
                _savePathPromptAnswered = false;
                _proxyPromptAnswered = false;
                _autofixPromptAnswered = false;
            }

            return new TerminalProcessingResult(logLines, statusUpdates, autoReplies, mainMenuReady, subMenuReady, pathPromptReady, errorModeTriggered);
        }

        var tail = StripSpinner(_incomingLineBuffer.ToString());
        if (!string.IsNullOrEmpty(tail) && tail.Contains("Нажмите Enter", StringComparison.OrdinalIgnoreCase))
        {
            _incomingLineBuffer.Clear();
            if ((DateTime.UtcNow - _lastEnterSentUtc).TotalMilliseconds > 1200)
            {
                _lastEnterSentUtc = DateTime.UtcNow;
                autoReplies.Add(CliAutoReplyKind.PressEnter);
            }
        }

        return new TerminalProcessingResult(logLines, statusUpdates, autoReplies, false, false, false, errorModeTriggered);
    }

    public TerminalProcessingResult FlushRemaining()
    {
        if (_incomingLineBuffer.Length == 0)
            return new TerminalProcessingResult(Array.Empty<string>(), Array.Empty<CliStatusUpdate>(), Array.Empty<CliAutoReplyKind>(), false, false, false, false);

        var remaining = _incomingLineBuffer.ToString();
        _incomingLineBuffer.Clear();

        var logLines = new List<string>();
        var statusUpdates = new List<CliStatusUpdate>();
        var autoReplies = new List<CliAutoReplyKind>();
        var err = HandleLine(remaining, logLines, statusUpdates, autoReplies);
        return new TerminalProcessingResult(logLines, statusUpdates, autoReplies, false, false, false, err);
    }

    private bool HandleLine(
        string rawLine,
        List<string> logLines,
        List<CliStatusUpdate> statusUpdates,
        List<CliAutoReplyKind> autoReplies)
    {
        var trimmed = StripSpinner(rawLine).Trim();

        if (trimmed.StartsWith("╭", StringComparison.Ordinal))
        {
            if (trimmed.Contains("Текущий статус", StringComparison.OrdinalIgnoreCase))
                _inStatusBox = true;
            return false;
        }

        if (trimmed.StartsWith("╰", StringComparison.Ordinal)
            || trimmed.StartsWith("┌", StringComparison.Ordinal)
            || trimmed.StartsWith("└", StringComparison.Ordinal)
            || trimmed.StartsWith("├", StringComparison.Ordinal)
            || trimmed.StartsWith("─", StringComparison.Ordinal))
        {
            if (trimmed.StartsWith("╰", StringComparison.Ordinal))
                _inStatusBox = false;
            return false;
        }

        if (trimmed.StartsWith("│", StringComparison.Ordinal) || trimmed.EndsWith("│", StringComparison.Ordinal))
        {
            var inner = trimmed.Trim('│', ' ');
            if (!string.IsNullOrEmpty(inner))
                TryParseStatusField(inner, statusUpdates);
            return false;
        }

        if (_inStatusBox)
        {
            TryParseStatusField(trimmed, statusUpdates);
            return false;
        }

        if (IsMenuOrBannerLine(trimmed))
            return false;

        if (trimmed.StartsWith("[1]", StringComparison.Ordinal) && trimmed.Contains("Закрыть Antigravity", StringComparison.OrdinalIgnoreCase))
        {
            if (!_closePromptAnswered)
            {
                _closePromptAnswered = true;
                autoReplies.Add(CliAutoReplyKind.CloseAntigravity);
            }
            return false;
        }

        if (trimmed.StartsWith("[1]", StringComparison.Ordinal) && trimmed.Contains("Сохранить путь", StringComparison.OrdinalIgnoreCase))
        {
            if (!_savePathPromptAnswered)
            {
                _savePathPromptAnswered = true;
                autoReplies.Add(CliAutoReplyKind.SavePath);
            }
            return false;
        }

        if (trimmed.StartsWith("[0]", StringComparison.Ordinal)
            && (trimmed.Contains("Отмена", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("Оставить как есть", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("Пропустить", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (trimmed.StartsWith("[1]", StringComparison.Ordinal)
            && (trimmed.Contains("Отключить/удалить неработающие прокси", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("Применить указанные исправления", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (trimmed.StartsWith("Введите", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("нажмите Enter", StringComparison.OrdinalIgnoreCase))
            return false;

        if (trimmed.Contains("Нажмите Enter", StringComparison.OrdinalIgnoreCase))
        {
            if ((DateTime.UtcNow - _lastEnterSentUtc).TotalMilliseconds > 1200)
            {
                _lastEnterSentUtc = DateTime.UtcNow;
                autoReplies.Add(CliAutoReplyKind.PressEnter);
            }
            return false;
        }

        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Equals("Неверный выбор.", StringComparison.OrdinalIgnoreCase))
            return false;

        var triggeredErrorMode = false;
        if (IsErrorOrProblemLine(trimmed))
        {
            ErrorLogMode = true;
            triggeredErrorMode = true;
        }

        var normalized = TimerSuffixRegex.Replace(trimmed, string.Empty);
        if (_recentKeySet.Contains(normalized))
            return triggeredErrorMode;

        RememberKey(normalized);

        if (ErrorLogMode || (InPathsSubMenu && (trimmed.Contains("Сохранённые пути", StringComparison.OrdinalIgnoreCase) || char.IsDigit(trimmed[0]))))
        {
            logLines.Add(trimmed);
            return triggeredErrorMode;
        }

        if (ShouldShowInMinimalLog(trimmed))
        {
            var cleanLine = CleanElapsedSuffixRegex.Replace(trimmed, string.Empty).Trim();
            logLines.Add(cleanLine);
        }

        return triggeredErrorMode;
    }

    public static string StripSpinner(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c >= '\u2800' && c <= '\u28FF')
                continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private void RememberKey(string key)
    {
        if (!_recentKeySet.Add(key))
            return;

        _recentKeys.Enqueue(key);
        while (_recentKeys.Count > 80)
        {
            _recentKeySet.Remove(_recentKeys.Dequeue());
        }
    }

    private static void TryParseStatusField(string line, List<CliStatusUpdate> updates)
    {
        if (TryExtractStatusValue(line, "Обход", out var bypassVal))
            updates.Add(BuildStatusUpdate(CliStatusField.Bypass, bypassVal));
        else if (TryExtractStatusValue(line, "Фоновая служба", out var serviceVal))
            updates.Add(BuildStatusUpdate(CliStatusField.BackgroundService, serviceVal));
        else if (TryExtractStatusValue(line, "Antigravity IDE", out var ideVal))
            updates.Add(BuildStatusUpdate(CliStatusField.AntigravityIde, ideVal));
        else if (TryExtractStatusValue(line, "Antigravity CLI", out var cliVal))
            updates.Add(BuildStatusUpdate(CliStatusField.AntigravityCli, cliVal));
        else if (TryExtractStatusValue(line, "Antigravity", out var appVal))
            updates.Add(BuildStatusUpdate(CliStatusField.AntigravityApp, appVal));
    }

    private static bool TryExtractStatusValue(string line, string key, out string value)
    {
        value = string.Empty;
        if (!line.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            return false;

        if (line.Length > key.Length && char.IsLetterOrDigit(line[key.Length]))
            return false;

        value = line.Substring(key.Length).Trim();
        return !string.IsNullOrEmpty(value);
    }

    private static CliStatusUpdate BuildStatusUpdate(CliStatusField field, string value)
    {
        var cleaned = value.TrimStart('✓', '✔', '✗', '✕', '×', '–', '—', '-', ' ');
        var dotIdx = cleaned.IndexOf(" · ", StringComparison.Ordinal);
        if (dotIdx > 0)
            cleaned = cleaned.Substring(0, dotIdx).Trim();

        var display = string.IsNullOrEmpty(cleaned) ? value : cleaned;
        var isWarning = value.Contains("✗")
            || value.Contains("✕")
            || value.Contains("Отключ", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Не ", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Ошиб", StringComparison.OrdinalIgnoreCase);

        var isPositive = !isWarning && (value.Contains("✓")
            || value.Contains("✔")
            || value.Contains("Включ", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Работает", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Настроено", StringComparison.OrdinalIgnoreCase));

        var tone = isPositive
            ? CliStatusTone.Positive
            : isWarning
                ? CliStatusTone.Warning
                : CliStatusTone.Neutral;

        return new CliStatusUpdate(field, display, tone);
    }

    private static bool IsErrorOrProblemLine(string line)
    {
        if (line.Contains("Проблем не найдено", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Критических проблем обхода не обнаружено", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Antigravity сейчас открыт", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Обнаружены неработающие локальные прокси", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return line.Contains("✗")
            || line.Contains("Ошибка", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Не удалось", StringComparison.OrdinalIgnoreCase)
            || line.Contains("неисправ", StringComparison.OrdinalIgnoreCase)
            || line.Contains("заблокирован", StringComparison.OrdinalIgnoreCase)
            || line.Contains("нет связи", StringComparison.OrdinalIgnoreCase)
            || line.Contains("недоступ", StringComparison.OrdinalIgnoreCase)
            || line.Contains("error", StringComparison.OrdinalIgnoreCase)
            || line.Contains("failed", StringComparison.OrdinalIgnoreCase)
            || line.Contains("panic", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("!", StringComparison.Ordinal);
    }

    private static bool ShouldShowInMinimalLog(string line) =>
        line.StartsWith("✓ Готово", StringComparison.OrdinalIgnoreCase)
        || line.Contains("Готово —", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("✓ Проблем не найдено", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("✓ Критических проблем", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("✓ Серверы Antigravity", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("✓ Веб-сервисы", StringComparison.OrdinalIgnoreCase)
        || line.Contains("Очищено неработающих настроек прокси", StringComparison.OrdinalIgnoreCase)
        || line.Contains("Резервная копия настроек прокси", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("Диагностика сохранена", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("Путь сохранён", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("Путь удалён", StringComparison.OrdinalIgnoreCase)
        || line.Contains(":\\", StringComparison.Ordinal);

    private static bool IsMenuOrBannerLine(string trimmed)
    {
        if (trimmed.StartsWith("ANTIGRAVITY BYPASS RUSSIA", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Открытая утилита обхода блокировок", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Выберите действие", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed.Length >= 3 && trimmed[0] == '[' && char.IsDigit(trimmed[1]) && trimmed[2] == ']')
        {
            var rest = trimmed.Substring(3).Trim();
            return rest.StartsWith("Включить обход", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Настроить только", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Пути к Antigravity", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Проверить подключение", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Отключить обход", StringComparison.OrdinalIgnoreCase)
                || rest.StartsWith("Сохранить диагностику", StringComparison.OrdinalIgnoreCase)
                || rest.Equals("Выход", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
