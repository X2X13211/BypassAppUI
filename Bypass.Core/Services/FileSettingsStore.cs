using System.Globalization;
using AntigravityBypassUI.Core.Abstractions;
using AntigravityBypassUI.Core.Compatibility;

namespace AntigravityBypassUI.Core.Services;

public sealed class FileSettingsStore : ISettingsStore
{
    private readonly string _settingsPath;
    private readonly object _sync = new();
    private Dictionary<string, string> _values;

    public FileSettingsStore(string? settingsFilePath = null)
    {
        _settingsPath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AntigravityBypassUI",
                "BypassWin7",
                "settings.json")
            : settingsFilePath!;

        _values = LoadSafe();
    }

    public string Get(string key, string defaultValue)
    {
        lock (_sync)
        {
            return _values.TryGetValue(key, out var val) ? val : defaultValue;
        }
    }

    public int GetInt(string key, int defaultValue)
    {
        lock (_sync)
        {
            return _values.TryGetValue(key, out var raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : defaultValue;
        }
    }

    public void Set(string key, string value)
    {
        lock (_sync)
        {
            _values[key] = value;
            SaveSafe();
        }
    }

    public void SetInt(string key, int value) =>
        Set(key, value.ToString(CultureInfo.InvariantCulture));

    public void Remove(string key)
    {
        lock (_sync)
        {
            if (_values.Remove(key))
                SaveSafe();
        }
    }

    private Dictionary<string, string> LoadSafe()
    {
        try
        {
            if (!File.Exists(_settingsPath))
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            return JsonCodec.DeserializeStringMap(File.ReadAllText(_settingsPath));
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveSafe()
    {
        try
        {
            var dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var tmp = _settingsPath + ".tmp";
            File.WriteAllText(tmp, JsonCodec.SerializeStringMap(_values));
            if (File.Exists(_settingsPath))
                File.Delete(_settingsPath);
            File.Move(tmp, _settingsPath);
        }
        catch
        {
            // Ignore settings persistence failures on locked/read-only locations.
        }
    }
}
