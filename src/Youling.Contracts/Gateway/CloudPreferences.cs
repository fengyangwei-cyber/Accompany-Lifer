using System.Text.Json;

namespace Youling.Gateway.Protocol;

public sealed record CloudPreferences(bool Enabled = false, int DailyLimit = 50, int MonthlyLimit = 500,
    bool AllowVoice = false, bool AllowMemory = false, bool AllowSpeech = false)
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

public sealed class CloudUsageLedger(string file)
{
    public void Record(DateTime now, CloudPreferences policy, long input = 0, long output = 0, bool reserve = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var gate = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var day = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var totals = File.Exists(file) ? JsonSerializer.Deserialize<UsageTotals>(File.ReadAllText(file)) : null;
        if (totals == null || !totals.Date.StartsWith(day[..7], StringComparison.Ordinal))
            totals = new(day, 0, 0, 0, 0);
        if (totals.Date != day) totals = totals with { Date = day, Today = 0 };
        if (reserve && (totals.Today >= policy.DailyLimit || totals.Month >= policy.MonthlyLimit))
            throw new InvalidOperationException("今日或本月云端语音/对话额度已用完。");
        var increment = reserve ? 1 : 0;
        CloudPreferences.Write(file, JsonSerializer.SerializeToUtf8Bytes(new UsageTotals(day,
            totals.Today + increment, totals.Month + increment, totals.Input + input, totals.Output + output)));
    }
}
