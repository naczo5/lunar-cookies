using System.IO;
using System.Text.Json;

namespace LunarCookies.Core;

public sealed class AppSettings
{
    public bool MinimizeToTray { get; set; } = true;
    public bool ExitWhenMinecraftCloses { get; set; } = true;
    public bool PopulateLunarAccountManager { get; set; }
    public bool AutoUnlockCosmetics { get; set; }
    public bool ShowCosmeticsTab { get; set; }
    public string LocaltsApiKey { get; set; } = "";
    public string RaveAltsApiKey { get; set; } = "";
}

public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const string LocaltsKeyPurpose = "AppSettings.LocaltsApiKey";
    private const string RaveAltsKeyPurpose = "AppSettings.RaveAltsApiKey";

    private readonly string _path;

    public AppSettingsStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LunarCookies")) {}

    internal AppSettingsStore(string dir)
    {
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), JsonOptions)
                             ?? new AppSettings();
                loaded.LocaltsApiKey = SecretProtection.Unprotect(loaded.LocaltsApiKey, LocaltsKeyPurpose);
                loaded.RaveAltsApiKey = SecretProtection.Unprotect(loaded.RaveAltsApiKey, RaveAltsKeyPurpose);
                return loaded;
            }
        }
        catch
        {
            // Fall back to safe defaults if the settings file is unavailable.
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        var persisted = new AppSettings
        {
            MinimizeToTray = settings.MinimizeToTray,
            ExitWhenMinecraftCloses = settings.ExitWhenMinecraftCloses,
            PopulateLunarAccountManager = settings.PopulateLunarAccountManager,
            AutoUnlockCosmetics = settings.AutoUnlockCosmetics,
            ShowCosmeticsTab = settings.ShowCosmeticsTab,
            LocaltsApiKey = SecretProtection.Protect(settings.LocaltsApiKey, LocaltsKeyPurpose),
            RaveAltsApiKey = SecretProtection.Protect(settings.RaveAltsApiKey, RaveAltsKeyPurpose)
        };
        string json = JsonSerializer.Serialize(persisted, JsonOptions);
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); } catch { }
            }
        }
    }
}
