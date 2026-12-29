using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;

namespace AntigravityBypassUI.Core.Diagnostics;

public static class ErrorFormatter
{
    public static string Format(Exception exception, string? context = null)
    {
        if (exception is AggregateException aggregate && aggregate.InnerExceptions.Count > 0)
            exception = aggregate.Flatten().InnerExceptions[0];

        var message = exception switch
        {
            OperationCanceledException => "Операция отменена или превышено время ожидания.",
            HttpRequestException httpEx => FormatHttpError(httpEx),
            UnauthorizedAccessException uaEx => FormatAccessError(uaEx),
            IOException ioEx when IsSharingOrLockViolation(ioEx) => FormatLockError(ioEx),
            InvalidDataException => "Повреждённый архив или некорректные данные ответа.",
            FileNotFoundException fnf => string.IsNullOrWhiteSpace(fnf.FileName)
                ? fnf.Message
                : $"Файл не найден: {fnf.FileName}",
            Win32Exception w32 => FormatWin32Error(w32),
            _ => string.IsNullOrWhiteSpace(exception.Message)
                ? exception.GetType().Name
                : exception.Message.Trim()
        };

        return string.IsNullOrWhiteSpace(context) ? message : $"{context}: {message}";
    }

    private static string FormatHttpError(HttpRequestException ex)
    {
        var msg = ex.Message ?? string.Empty;
        if (msg.Contains("403") || msg.Contains("429"))
            return "Превышен лимит запросов GitHub (403/429). Попробуйте чуть позже.";
        if (msg.Contains("404"))
            return "Ресурс или релиз не найден на сервере (404).";
        if (msg.Contains("SSL") || msg.Contains("TLS") || msg.Contains("trust") || msg.Contains("Authentication"))
            return $"Ошибка защищённого соединения TLS/SSL: {msg}";

        return $"Ошибка сети: {msg}";
    }

    private static string FormatAccessError(UnauthorizedAccessException ex)
    {
        if (ex.Message.IndexOf("WinDivert", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "Нет доступа к WinDivert64.sys — драйвер WinDivert занят или заблокирован. " +
                   "Запустите программу от имени администратора или остановите конфликтующий обход/VPN.";
        }

        return $"Отказано в доступе: {ex.Message}";
    }

    private static string FormatLockError(IOException ex)
    {
        if (ex.Message.IndexOf("WinDivert", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "Файл WinDivert64.sys заблокирован активным драйвером WinDivert. " +
                   "Остановите службу WinDivert (или перезагрузите ПК) и повторите попытку.";
        }

        return $"Файл занят другим процессом: {ex.Message}";
    }

    private static string FormatWin32Error(Win32Exception ex)
    {
        // ERROR_PROC_NOT_FOUND (127), ERROR_BAD_EXE_FORMAT (193), ERROR_ELEVATION_REQUIRED (740)
        return ex.NativeErrorCode switch
        {
            740 => "Требуются права администратора для запуска компонента.",
            2 => "Исполняемый файл не найден.",
            5 => "Отказано в доступе при запуске процесса (проверьте антивирус).",
            127 or 193 => $"Бинарный файл несовместим с текущей версией Windows: {ex.Message}",
            _ => string.IsNullOrWhiteSpace(ex.Message) ? $"Системная ошибка Win32 ({ex.NativeErrorCode})." : ex.Message
        };
    }

    public static bool IsSharingOrLockViolation(IOException ex)
    {
        var hr = ex.HResult & 0xFFFF;
        // ERROR_SHARING_VIOLATION (32), ERROR_LOCK_VIOLATION (33), ERROR_ACCESS_DENIED (5)
        return hr is 5 or 32 or 33;
    }
}
