namespace Youling.Desktop.Integration;

internal sealed record NeuralVoiceProfile(string Id, string DisplayName, string ApiVoice,
    float PitchFactor, double Speed);

internal static class NeuralVoiceCatalog
{
    public static IReadOnlyList<NeuralVoiceProfile> Voices { get; } =
    [
        new("stella-warm", "星语 · 温柔舒缓", "stella", .97f, .97),
        new("stella-natural", "星晓 · 自然女声", "stella", 1f, 1d),
        new("stella-lively", "星糖 · 元气轻快", "stella", 1.08f, 1.07),
        new("tide-calm", "潮汐 · 沉稳低语", "tide", .95f, .97),
        new("tide-natural", "海岚 · 沉稳男声", "tide", 1f, 1d),
        new("tide-clear", "晴川 · 清朗明快", "tide", 1.06f, 1.04)
    ];

    public static string[] Names => Voices.Select(voice => voice.DisplayName).ToArray();

    public static NeuralVoiceProfile Resolve(string? selected) =>
        Voices.FirstOrDefault(voice => selected is not null &&
            (voice.DisplayName == selected || voice.Id == selected)) ?? Voices[1];

    public static string Prepare(string text)
    {
        var clean = text.Trim();
        var lines = clean.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join("，", lines).Replace("，，", "，", StringComparison.Ordinal);
    }
}
