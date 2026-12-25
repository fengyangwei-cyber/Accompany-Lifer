using System.Text;

namespace Youling.Desktop.Integration;

/// <summary>
/// 把流式回复切成适合快速开口的短语；保留原文，只决定何时提前送去合成。
/// </summary>
internal sealed class StreamingTextChunker
{
    private readonly StringBuilder _pending = new();
    private int _fedLength;

    public IReadOnlyList<string> Feed(string cumulative)
    {
        if (cumulative.Length <= _fedLength) return [];
        _pending.Append(cumulative[_fedLength..]);
        _fedLength = cumulative.Length;
        return Drain(final: false);
    }

    public IReadOnlyList<string> Complete(string final)
    {
        var chunks = new List<string>(Feed(final));
        var tail = _pending.ToString().Trim();
        _pending.Clear();
        if (tail.Length > 0) chunks.Add(tail);
        return chunks;
    }

    private List<string> Drain(bool final)
    {
        var result = new List<string>();
        while (_pending.Length > 0)
        {
            var text = _pending.ToString();
            var boundary = FindBoundary(text, final);
            if (boundary <= 0) break;
            var chunk = text[..boundary].Trim();
            _pending.Remove(0, boundary);
            if (chunk.Length > 0) result.Add(chunk);
        }
        return result;
    }

    private static int FindBoundary(string text, bool final)
    {
        if (final) return text.Length;
        var plainLength = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (!char.IsWhiteSpace(character)) plainLength++;
            if (character is '。' or '！' or '？' or '；' or '!' or '?' or ';' or '\n' && plainLength >= 2)
                return index + 1;
            if (character is '，' or ',' or '、' or '：' or ':' && plainLength >= 3)
                return index + 1;
            if (plainLength >= 32)
                return char.IsWhiteSpace(character) ? index + 1 : Math.Min(32, text.Length);
        }
        return 0;
    }
}
