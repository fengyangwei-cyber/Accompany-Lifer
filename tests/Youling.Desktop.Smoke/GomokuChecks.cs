using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class GomokuChecks
{
    public static int Run()
    {
        foreach (var phrase in new[]
                 {
                     "陪我下五子棋", "鲸鲸，来一盘五子棋吧！", "我们下盘五子棋",
                     "想不想和我杀一盘五子棋呀", "来玩一局五子棋游戏"
                 })
            if (!Youling.Desktop.MainWindow.WantsGomokuStart(phrase))
                throw new InvalidDataException("五子棋语音指令识别有误：" + phrase);
        if (!Youling.Desktop.MainWindow.WantsGomokuStop("不下了") ||
            Youling.Desktop.MainWindow.WantsGomokuStop("陪我下五子棋"))
            throw new InvalidDataException("五子棋退出指令识别有误");
        var spoken = new List<string>();
        var moments = new List<string>();
        var window = new Youling.Desktop.GomokuWindow("鲸鲸", spoken.Add,
            (title, _) =>
            {
                moments.Add(title);
                return Task.CompletedTask;
            });
        window.Show();
        window.RecordOpened();
        SynchronizationContext.SetSynchronizationContext(
            new DispatcherSynchronizationContext(window.Dispatcher));
        var move = window.TryHumanMoveAsync(7, 7);
        var frame = new DispatcherFrame();
        move.ContinueWith(_ => window.Dispatcher.BeginInvoke(
            new Action(() => frame.Continue = false)));
        Dispatcher.PushFrame(frame);
        if (!move.GetAwaiter().GetResult())
            throw new InvalidDataException("五子棋窗口不接受玩家的合法落子");
        window.UpdateLayout();
        if (spoken.Count != 1 || moments.Count < 2 ||
            !moments.Any(item => item.Contains("第 1 回合", StringComparison.Ordinal)))
            throw new InvalidDataException("五子棋没有语音回应或没有记录开局和回合");

        var deck = new Youling.Desktop.Integration.GomokuBanterDeck(new Random(42));
        deck.Reset();
        if (deck.Count < 60 ||
            deck.Next(Youling.Application.Life.GomokuMoveReason.Position, 1) != null ||
            deck.Next(Youling.Application.Life.GomokuMoveReason.Position, 2) != null ||
            deck.Next(Youling.Application.Life.GomokuMoveReason.Position, 3) == null)
            throw new InvalidDataException("普通落子的垃圾话没有按频率限制说话");
        deck.Reset();
        var round = 10;
        foreach (var (reason, count) in new[]
        {
            (Youling.Application.Life.GomokuMoveReason.Position, 40),
            (Youling.Application.Life.GomokuMoveReason.Attack, 12),
            (Youling.Application.Life.GomokuMoveReason.Block, 12)
        })
        {
            string? previous = null;
            var cycle = new HashSet<string>();
            for (var index = 0; index < count; index++)
            {
                var line = deck.Next(reason, round);
                round += 4;
                if (line == null || !cycle.Add(line))
                    throw new InvalidDataException("本地垃圾话池出现过早重复");
                previous = line;
            }
            var nextCycle = deck.Next(reason, round);
            round += 4;
            if (nextCycle == null || nextCycle == previous)
                throw new InvalidDataException("垃圾话池换轮时仍然重复上一句");
        }

        var width = (int)Math.Ceiling(window.ActualWidth);
        var height = (int)Math.Ceiling(window.ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var output = File.Create(Path.Combine(AppContext.BaseDirectory, "gomoku-check.png")))
            encoder.Save(output);
        window.Close();
        Console.WriteLine("Gomoku board, AI reply, banter voice and shared-memory checks passed.");
        return 0;
    }
}
