using System.Text.RegularExpressions;
using Youling.Application.Expressions;
using Youling.Application.Life;

namespace Youling.Desktop;

public partial class MainWindow
{
    private GomokuWindow? _gomoku;

    private static readonly Regex GomokuStartIntent = new(
        @"^(?:鲸鲸)?(?:想不想|要不要|能)?(?:陪我|和我|跟我|我们|一起|来|来玩|玩|下|杀)*(?:(?:一)?(?:局|盘|个))?五子棋(?:游戏)?(?:吧|呀|啊|吗)?$",
        RegexOptions.Compiled);
    private static readonly Regex GomokuStopIntent = new(
        @"^(?:不下了|不下棋了|不玩五子棋了|不下五子棋了|结束五子棋|退出五子棋|结束下棋)$",
        RegexOptions.Compiled);

    internal static bool WantsGomokuStart(string message) =>
        GomokuStartIntent.IsMatch(Regex.Replace(message.Trim(), @"[\s，,。！？!?~～]", ""));

    internal static bool WantsGomokuStop(string message) =>
        GomokuStopIntent.IsMatch(Regex.Replace(message.Trim(), @"[\s，,。！？!?~～]", ""));

    private void OpenGomoku()
    {
        if (_closed) return;
        if (_gomoku != null)
        {
            if (_gomoku.WindowState == System.Windows.WindowState.Minimized)
                _gomoku.WindowState = System.Windows.WindowState.Normal;
            _gomoku.Activate();
            return;
        }
        var game = new GomokuWindow(_preferences.Name,
            line =>
            {
                if (_closed) return;
                ShowReply(_preferences.Name, line);
                SpeakCompanionReply(line, live: true);
            },
            (title, moment) => RememberSharedMomentAsync(title, moment, "game:gomoku"));
        _gomoku = game;
        game.Closed += (_, _) =>
        {
            if (ReferenceEquals(_gomoku, game)) _gomoku = null;
        };
        game.Show();
        game.Activate();
        game.RecordOpened();
    }

    private async Task<bool> TryRespondGomokuAsync(string message, int current, bool live)
    {
        if (_gomoku != null && WantsGomokuStop(message))
        {
            _gomoku.Close();
            const string stopped = "好，这盘先收起来。棋盘我替你摆好，下次想下再叫我。";
            ShowReply(_preferences.Name, stopped);
            Pose(PetExpression.Happy, PetMotionCue.Settle);
            SpeakCompanionReply(stopped, live);
            await RememberInteractionAsync("我先不和鲸鲸下五子棋了", CancellationToken.None,
                stopped, "和鲸鲸下五子棋 · 收棋盘", "game:gomoku:stop");
            return true;
        }
        if (!WantsGomokuStart(message)) return false;
        if (_gomoku != null)
        {
            _gomoku.Activate();
            const string waiting = "棋盘还摆着呢，别想溜。轮到你落子了。";
            ShowReply(_preferences.Name, waiting);
            SpeakCompanionReply(waiting, live);
            return true;
        }
        OpenGomoku();
        return true;
    }
}
