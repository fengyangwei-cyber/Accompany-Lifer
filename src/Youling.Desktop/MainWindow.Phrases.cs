using System.Windows;
using Youling.Desktop.Integration;

namespace Youling.Desktop;

public partial class MainWindow
{
    private List<string> _phrases = [];
    private int _shown;
    private long _nextPhrase;
    private bool _streamingPhrases;
    private bool _speakingNow;
    private bool Presenting => _streamingPhrases || _shown < _phrases.Count;

    private void ResetPhrases()
    {
        _shown = 0;
        _nextPhrase = 0;
        _phrases = [];
        _streamingPhrases = false;
    }

    private void PresentReply(string text, bool completed, bool streaming)
    {
        if (!_streamingPhrases || !streaming) ResetPhrases();
        _streamingPhrases = streaming && !completed;
        _phrases = ConversationPhrases.Split(text, completed || !streaming);
        // Preserve the full body for history, manual playback and follow-up questions.
        bool separate = completed && _phrases.Count is > 1 and <= 12 &&
            !text.Contains('\n') && !text.Contains("://") && !text.Contains('\\');
        ReplyPhrases.ItemsSource = separate ? _phrases : null;
        ReplyPhrases.Visibility = separate ? Visibility.Visible : Visibility.Collapsed;
        ReplyBody.Visibility = separate ? Visibility.Collapsed : Visibility.Visible;
        if (_petProbe == null) { ResetPhrases(); return; }
        if (!completed && !streaming)
        {
            ResetPhrases();
            _petProbe.ShowNote(text);
            _dismissAt = 0;
            return;
        }
        // Show the growing first phrase even before the first stable punctuation.
        if (_streamingPhrases && _shown == 0 && _phrases.Count == 0)
        {
            _petProbe.ShowNote(text);
            _dismissAt = 0;
            return;
        }
        AdvancePhrase();
        if (completed && _shown >= _phrases.Count) _dismissAt = Environment.TickCount64 + 18000;
    }

    private static int PhraseDuration(string text, bool spoken) => spoken
        ? Math.Clamp(100 + text.Length * 145, 650, 8500)
        : Math.Clamp(420 + text.Length * 150, 1450, 12500);

    private void AdvancePhrase()
    {
        if (_closed || _shown >= _phrases.Count) return;
        if (_petProbe == null) { ResetPhrases(); return; }
        long now = Environment.TickCount64;
        if (_shown > 0 && (now < _nextPhrase || _prompt != null && !_speakingNow)) return;
        var line = _phrases[_shown++];
        _petProbe.ShowNote(line);
        _nextPhrase = now + PhraseDuration(line, _prompt != null);
        _dismissAt = _nextPhrase + 14000;
    }
}
