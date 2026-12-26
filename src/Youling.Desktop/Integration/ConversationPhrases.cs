using System.Globalization;

namespace Youling.Desktop.Integration;

internal static class ConversationPhrases
{
    // Only publish stable boundaries while streaming. Never cut a grapheme in half.
    internal static List<string> Split(string text, bool complete = true)
    {
        var parts = new List<string>();
        int start = 0, length = 0;
        bool closing = false;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            int i = elements.ElementIndex;
            int end = i + elements.GetTextElement().Length;
            length++;
            bool boundary = closing || "。！？!?；…\n".Contains(text[i]) ||
                text[i] == '.' && (end == text.Length || char.IsWhiteSpace(text[end])) ||
                length >= 28 && "，、：,; ".Contains(text[i]) || length >= 58;
            if (!boundary || end == text.Length && !complete) continue;
            closing = end < text.Length && "。！？!?…’”」』）".Contains(text[end]);
            if (closing) continue;
            var phrase = text[start..end].Trim();
            if (phrase.Length > 0) parts.Add(phrase);
            start = end;
            length = 0;
        }
        if (complete && start < text.Length && text[start..].Trim() is { Length: > 0 } tail)
            parts.Add(tail);
        return parts;
    }
}
