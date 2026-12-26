namespace Youling.Desktop.Integration;

internal sealed record NeuralVoiceProfile(string Id, string DisplayName, string ApiVoice);

internal static class NeuralVoiceCatalog
{
    private static readonly NeuralVoiceProfile Female = new("stella-natural", "星晓 · 自然女声", "stella");
    private static readonly NeuralVoiceProfile Male = new("tide-natural", "海岚 · 沉稳男声", "tide");
    public static IReadOnlyList<NeuralVoiceProfile> Voices { get; } = [Female, Male];
    public static string[] Names => Voices.Select(voice => voice.DisplayName).ToArray();

    // Keep the original speaker of legacy pitch-shifted presets.
    public static NeuralVoiceProfile Resolve(string? selected) => selected switch
    {
        "tide-calm" or "tide-clear" or "潮汐 · 沉稳低语" or "晴川 · 清朗明快" => Male,
        "stella-warm" or "stella-lively" or "星语 · 温柔舒缓" or "星糖 · 元气轻快" => Female,
        _ => Voices.FirstOrDefault(v => v.Id == selected || v.DisplayName == selected || v.ApiVoice == selected) ?? Female
    };

    public static string Prepare(string text)
    {
        var clean = text.Trim();
        var lines = clean.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join("，", lines).Replace("，，", "，", StringComparison.Ordinal);
    }
}
