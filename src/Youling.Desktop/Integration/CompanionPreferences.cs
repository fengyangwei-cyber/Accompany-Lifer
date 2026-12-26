using System.IO;
using System.Text.Json;

namespace Youling.Desktop.Integration;

internal sealed record CompanionPreferences(
    string Name = "小绒", int Coat = 0, int Interval = 30,
    bool ReadAloud = false, int Volume = 65, int Rate = 0, string Voice = "",
    bool AllowDictation = true, bool UseModel = true, bool ShowPetInput = false,
    bool AllowComputerControl = false, bool AllowAutonomousScreen = false)
{
    private static readonly string FileName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Youling", "companion.json");

    public static CompanionPreferences Load()
    {
        try
        {
            if (!File.Exists(FileName)) return new();
            var p = JsonSerializer.Deserialize<CompanionPreferences>(File.ReadAllText(FileName));
            if (p is { Name.Length: > 0 and <= 10, Coat: >= 0 and <= 2, Interval: 0 or 30 or 60,
                Volume: >= 0 and <= 100, Rate: >= -5 and <= 5, Voice: not null } &&
                p.Name.All(char.IsLetterOrDigit)) return p;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new(AllowDictation: false, UseModel: false);
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        var temp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, FileName, true);
    }
}
