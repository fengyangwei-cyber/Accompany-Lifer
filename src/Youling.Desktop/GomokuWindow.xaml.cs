using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Youling.Application.Life;
using Youling.Desktop.Integration;
using Canvas = System.Windows.Controls.Canvas;
using Color = System.Windows.Media.Color;

namespace Youling.Desktop;

public partial class GomokuWindow : Window
{
    private const double GridMargin = 24;
    private const double Cell = 30;
    private const double StoneSize = 25;
    private readonly string _name;
    private readonly Action<string> _speak;
    private readonly Func<string, string, Task> _remember;
    private readonly GomokuBanterDeck _banter;
    private readonly CancellationTokenSource _session = new();
    private readonly Random _random = Random.Shared;
    private readonly SolidColorBrush _gridBrush = new(Color.FromRgb(111, 78, 45));
    private readonly SolidColorBrush _blackStone = new(Color.FromRgb(29, 41, 52));
    private readonly SolidColorBrush _whiteStone = new(Color.FromRgb(249, 250, 247));
    private GomokuBoard _board = new(Random.Shared);
    private bool _busy;
    private bool _finished;
    private bool _closed;
    private bool _recordedFinish;
    private int _round;
    private int _version;

    internal GomokuWindow(string name, Action<string> speak, Func<string, string, Task> remember)
    {
        InitializeComponent();
        _name = name;
        _speak = speak;
        _remember = remember;
        _banter = new GomokuBanterDeck(_random);
        Closed += (_, _) =>
        {
            if (!_finished && !_recordedFinish && _board.Moves > 0)
                _ = _remember("和鲸鲸下五子棋 · 这盘先收起来",
                    $"我们下了 {_board.Moves} 手，五子棋还没分出胜负就先收起来了。");
            _closed = true;
            _session.Cancel();
        };
        ResetBoard();
        Speech.Text = name + "：" + GomokuBanter.Opening;
    }

    internal void RecordOpened()
    {
        Status.Text = "你先手。轮到你落子了，点棋盘交叉点就行。";
        Say(GomokuBanter.Opening);
        Record("开局", "我找鲸鲸下一盘五子棋，我执黑棋先手。鲸鲸说：“" + GomokuBanter.Opening + "”");
    }

    private void ResetBoard()
    {
        _version++;
        _board = new GomokuBoard(_random);
        _banter.Reset();
        _round = 0;
        _busy = false;
        _finished = false;
        _recordedFinish = false;
        SurrenderButton.IsEnabled = true;
        BoardCanvas.Children.Clear();
        DrawGrid();
        Status.Text = "你先手。点棋盘交叉点落下黑棋。";
    }

    private void DrawGrid()
    {
        for (var index = 0; index < GomokuBoard.Size; index++)
        {
            var at = GridMargin + index * Cell;
            BoardCanvas.Children.Add(new Line
            {
                X1 = GridMargin, Y1 = at, X2 = GridMargin + 14 * Cell, Y2 = at,
                Stroke = _gridBrush, StrokeThickness = 1
            });
            BoardCanvas.Children.Add(new Line
            {
                X1 = at, Y1 = GridMargin, X2 = at, Y2 = GridMargin + 14 * Cell,
                Stroke = _gridBrush, StrokeThickness = 1
            });
        }
        foreach (var (row, col) in new[] { (3, 3), (3, 11), (7, 7), (11, 3), (11, 11) })
        {
            var dot = new Ellipse { Width = 6, Height = 6, Fill = _gridBrush };
            Position(dot, row, col, 6);
            BoardCanvas.Children.Add(dot);
        }
    }

    private void DrawStone(int row, int col, GomokuStone stone)
    {
        var piece = new Ellipse
        {
            Width = StoneSize, Height = StoneSize,
            Fill = stone == GomokuStone.Human ? _blackStone : _whiteStone,
            Stroke = stone == GomokuStone.Human
                ? new SolidColorBrush(Color.FromRgb(12, 21, 28))
                : new SolidColorBrush(Color.FromRgb(164, 181, 178)),
            StrokeThickness = 1
        };
        Position(piece, row, col, StoneSize);
        BoardCanvas.Children.Add(piece);
    }

    private static void Position(FrameworkElement element, int row, int col, double size)
    {
        Canvas.SetLeft(element, GridMargin + col * Cell - size / 2);
        Canvas.SetTop(element, GridMargin + row * Cell - size / 2);
    }

    private async void Board_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(BoardCanvas);
        var col = (int)Math.Round((point.X - GridMargin) / Cell);
        var row = (int)Math.Round((point.Y - GridMargin) / Cell);
        if (row is < 0 or >= GomokuBoard.Size || col is < 0 or >= GomokuBoard.Size ||
            Math.Abs(point.X - (GridMargin + col * Cell)) > Cell * .46 ||
            Math.Abs(point.Y - (GridMargin + row * Cell)) > Cell * .46) return;
        await TryHumanMoveAsync(row, col);
    }

    internal async Task<bool> TryHumanMoveAsync(int row, int col)
    {
        if (_busy || _finished || _closed || !_board.Place(row, col, GomokuStone.Human)) return false;
        var version = _version;
        DrawStone(row, col, GomokuStone.Human);
        var humanAt = Coordinate(row, col);
        if (_board.HasFive(row, col))
        {
            _round++;
            Finish("我赢了", GomokuBanter.HumanWon, false,
                $"第 {_round} 回合，我在 {humanAt} 落下黑棋并连成五子。鲸鲸说：“{GomokuBanter.HumanWon}”");
            return true;
        }
        if (_board.IsFull)
        {
            _round++;
            Finish("平局", GomokuBanter.Draw, false,
                $"下到棋盘下满，我和鲸鲸平局。鲸鲸说：“{GomokuBanter.Draw}”");
            return true;
        }

        _busy = true;
        Status.Text = _name + "正托着下巴算棋，先别偷偷再点一颗。";
        try { await Task.Delay(430, _session.Token); }
        catch (OperationCanceledException) { return false; }
        if (_closed || version != _version) return false;
        if (_finished) { _busy = false; return true; }

        var move = _board.ChooseCompanionMove();
        _board.Place(move.Point.Row, move.Point.Col, GomokuStone.Companion);
        DrawStone(move.Point.Row, move.Point.Col, GomokuStone.Companion);
        var companionAt = Coordinate(move.Point.Row, move.Point.Col);
        _round++;
        _busy = false;
        if (_board.HasFive(move.Point.Row, move.Point.Col))
        {
            Finish("鲸鲸赢了", GomokuBanter.CompanionWon, true,
                $"第 {_round} 回合，我下在 {humanAt}，鲸鲸下在 {companionAt} 并连成五子。鲸鲸说：“{GomokuBanter.CompanionWon}”");
            return true;
        }
        if (_board.IsFull)
        {
            Finish("平局", GomokuBanter.Draw, false,
                $"第 {_round} 回合后棋盘下满，我和鲸鲸平局。鲸鲸说：“{GomokuBanter.Draw}”");
            return true;
        }

        Status.Text = $"你下 {humanAt}，{_name}下 {companionAt}。轮到你继续想。";
        var banter = _banter.Next(move.Reason, _round);
        if (banter != null)
        {
            Say(banter);
            Record($"第 {_round} 回合",
                $"我下黑棋 {humanAt}，鲸鲸下白棋 {companionAt}。鲸鲸说：“{banter}”");
        }
        else
        {
            Record($"第 {_round} 回合",
                $"我下黑棋 {humanAt}，鲸鲸安静地下到白棋 {companionAt}，这回合没有插嘴。");
        }
        return true;
    }

    private void Finish(string title, string line, bool companionWon, string moment)
    {
        _finished = true;
        _recordedFinish = true;
        _busy = false;
        SurrenderButton.IsEnabled = false;
        Say(line);
        Status.Text = companionWon ? "鲸鲸连成五子，赢了这一局。点“再来一局”扳回来。"
            : title == "平局" ? "棋盘满了，这局平手。"
            : "你连成五子，赢了鲸鲸！点“再来一局”继续。";
        Record(title, moment);
    }

    private void Say(string line, bool speak = true)
    {
        Speech.Text = _name + "：" + line;
        if (speak) _speak(line);
    }

    private void Record(string title, string moment)
    {
        if (_closed) return;
        _ = _remember("和鲸鲸下五子棋 · " + title, moment);
    }

    private static string Coordinate(int row, int col) =>
        ((char)('A' + col)).ToString() + (row + 1).ToString();

    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        if (_closed) return;
        ResetBoard();
        RecordOpened();
    }

    private void Surrender_Click(object sender, RoutedEventArgs e)
    {
        if (_finished || _closed) return;
        Finish("我认输了", GomokuBanter.Resigned, false,
            $"下了 {_board.Moves} 手后我认输了。鲸鲸说：“{GomokuBanter.Resigned}”");
    }
}
