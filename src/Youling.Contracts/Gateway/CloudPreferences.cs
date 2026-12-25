using System.Text.Json;

namespace Youling.Gateway.Protocol;

public sealed record CloudPreferences(bool Enabled = false, int DailyLimit = 50, int MonthlyLimit = 500,
    bool AllowVoice = false, bool AllowMemory = false)
{
    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Youling");
    public static string KeyFile => Path.Combine(DirectoryPath, "deepseek.dpapi");
    public static string SettingsFile => Path.Combine(DirectoryPath, "cloud.json");
    public static string UsageFile => Path.Combine(DirectoryPath, "usage.json");
    public static CloudPreferences Load()
    {
        try
        {
            if (File.Exists(SettingsFile) && JsonSerializer.Deserialize<CloudPreferences>(File.ReadAllText(SettingsFile))
                is { DailyLimit: >= 1 and <= 10000, MonthlyLimit: >= 1 and <= 100000 } p) return p;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }

    public static void Write(string path, byte[] data)
    {
        Directory.CreateDirectory(DirectoryPath);
        var temp = path + Guid.NewGuid().ToString("N");
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, true);
    }
}

public sealed record UsageTotals(string Date, int Today, int Month, long Input, long Output);
