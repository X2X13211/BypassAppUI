using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Services;

namespace AntigravityBypassUI.Services;

public sealed class MauiSettingsStore : ISettingsStore
{
    private readonly FileSettingsStore _fallback;

    public MauiSettingsStore()
    {
        var fallbackPath = Path.Combine(FileSystem.AppDataDirectory, "settings-fallback.json");
        _fallback = new FileSettingsStore(fallbackPath);
    }

    public string Get(string key, string defaultValue)
    {
        try
        {
            return Preferences.Default.Get(key, defaultValue);
        }
        catch
        {
            return _fallback.Get(key, defaultValue);
        }
    }

    public int GetInt(string key, int defaultValue)
    {
        try
        {
            return Preferences.Default.Get(key, defaultValue);
        }
        catch
        {
            return _fallback.GetInt(key, defaultValue);
        }
    }

    public void Set(string key, string value)
    {
        try
        {
            Preferences.Default.Set(key, value);
        }
        catch
        {
            _fallback.Set(key, value);
        }
    }

    public void SetInt(string key, int value)
    {
        try
        {
            Preferences.Default.Set(key, value);
        }
        catch
        {
            _fallback.SetInt(key, value);
        }
    }

    public void Remove(string key)
    {
        try
        {
            Preferences.Default.Remove(key);
        }
        catch
        {
            _fallback.Remove(key);
        }
    }
}
