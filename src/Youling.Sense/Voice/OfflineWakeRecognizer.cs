using System.Globalization;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using Youling.Infrastructure.Windows.Ipc;

namespace Youling.Sense.Voice;

/// <summary>只接收内存里的单声道 PCM。Windows 桌面识别器不直接打开录音设备。</summary>
public sealed class OfflineWakeRecognizer : IDisposable
{
    private readonly SpeechRecognitionEngine _engine;
    private readonly Grammar _wake;
    private static readonly SpeechAudioFormatInfo Format =
        new(48000, AudioBitsPerSample.Sixteen, AudioChannel.Mono);

    public OfflineWakeRecognizer()
    {
        var culture = CultureInfo.GetCultureInfo("zh-CN");
        _engine = new SpeechRecognitionEngine(culture);
        try
        {
            var builder = new GrammarBuilder { Culture = culture };
            builder.Append(new Choices(DictationClient.OfflinePhrase, "在吗 鲸鲸"));
            _wake = new Grammar(builder) { Priority = 10 };
            _engine.LoadGrammar(_wake);
            // 提供普通中文作为竞争语法，避免把任意发音强制匹配成唯一唤醒词。
            _engine.LoadGrammar(new DictationGrammar());
            _engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(550);
            _engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(700);
        }
        catch { _engine.Dispose(); throw; }
    }

    public bool Matches(byte[] pcm, int length)
    {
        using var input = new MemoryStream(pcm, 0, length, writable: false);
        try
        {
            _engine.SetInputToAudioStream(input, Format);
            var result = _engine.Recognize(TimeSpan.FromSeconds(4));
            return result is { Confidence: >= 0.70f } && result.Grammar == _wake &&
                result.Text.Replace(" ", "") == DictationClient.OfflinePhrase;
        }
        finally { _engine.SetInputToNull(); }
    }

    public void Dispose() => _engine.Dispose();
}
