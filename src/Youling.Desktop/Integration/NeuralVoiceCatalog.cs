namespace Youling.Desktop.Integration;

internal sealed record NeuralVoiceProfile(string Id, string DisplayName);

internal static class NeuralVoiceCatalog
{
    public static IReadOnlyList<NeuralVoiceProfile> Voices { get; } =
    [
        new("stella", "Stella · 温暖女声"),
        new("tide", "Tide · 沉稳男声")
    ];

    public static string[] Names => Voices.Select(voice => voice.DisplayName).ToArray();

    public static NeuralVoiceProfile Resolve(string? selected) =>
        Voices.FirstOrDefault(voice => selected is not null &&
            (voice.DisplayName == selected || voice.Id == selected)) ?? Voices[0];

    public static string Prepare(string text)
    {
        var clean = text.Trim();
        var lines = clean.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join("，", lines).Replace("，，", "，", StringComparison.Ordinal);
    }
}
