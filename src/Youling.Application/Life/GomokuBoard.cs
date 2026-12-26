namespace Youling.Application.Life;

public enum GomokuStone { Empty = 0, Human = 1, Companion = 2 }

public enum GomokuMoveReason { Center, Win, Block, Attack, Position }

public readonly record struct GomokuPoint(int Row, int Col);

public sealed record GomokuMove(GomokuPoint Point, GomokuMoveReason Reason);

/// <summary>
/// Small, deterministic Gomoku engine for a 15×15 board. The companion uses
/// immediate-win/block checks plus open-line scoring; it never accesses UI or
/// network state.
/// </summary>
public sealed class GomokuBoard
{
    public const int Size = 15;
    private readonly int[,] _cells = new int[Size, Size];
    private readonly Random _random;

    public GomokuBoard(Random? random = null) => _random = random ?? new Random(20261226);

    public int Moves { get; private set; }
    public bool IsFull => Moves >= Size * Size;

    public GomokuStone At(int row, int col) =>
        InBounds(row, col) ? (GomokuStone)_cells[row, col] : GomokuStone.Empty;

    public bool Place(int row, int col, GomokuStone stone)
    {
        if (!InBounds(row, col) || stone == GomokuStone.Empty || _cells[row, col] != 0) return false;
        _cells[row, col] = (int)stone;
        Moves++;
        return true;
    }

    public bool HasFive(int row, int col)
    {
        var stone = At(row, col);
        if (stone == GomokuStone.Empty) return false;
        return CountLine(row, col, 1, 0, stone) >= 5 ||
               CountLine(row, col, 0, 1, stone) >= 5 ||
               CountLine(row, col, 1, 1, stone) >= 5 ||
               CountLine(row, col, 1, -1, stone) >= 5;
    }

    public GomokuMove ChooseCompanionMove()
    {
        if (Moves == 0) return new(new GomokuPoint(Size / 2, Size / 2), GomokuMoveReason.Center);
        var empties = EmptyPoints().ToArray();
        foreach (var point in empties)
            if (WouldFive(point.Row, point.Col, GomokuStone.Companion))
                return new(point, GomokuMoveReason.Win);

        GomokuPoint? block = null;
        foreach (var point in empties)
        {
            if (!WouldFive(point.Row, point.Col, GomokuStone.Human)) continue;
            if (block == null || Preference(point) > Preference(block.Value)) block = point;
        }
        if (block is { } forced) return new(forced, GomokuMoveReason.Block);

        var best = empties[0];
        var bestScore = double.MinValue;
        var bestAttack = false;
        foreach (var point in empties)
        {
            var attack = LineScore(point.Row, point.Col, GomokuStone.Companion);
            var defence = LineScore(point.Row, point.Col, GomokuStone.Human);
            var score = attack * 1.12 + defence * 1.03 + Preference(point) * .35 +
                        _random.NextDouble() * .05;
            if (score <= bestScore) continue;
            bestScore = score;
            best = point;
            bestAttack = attack >= 4_000;
        }
        return new(best, bestAttack ? GomokuMoveReason.Attack : GomokuMoveReason.Position);
    }

    private IEnumerable<GomokuPoint> EmptyPoints()
    {
        for (var row = 0; row < Size; row++)
            for (var col = 0; col < Size; col++)
                if (_cells[row, col] == 0) yield return new(row, col);
    }

    private static int Preference(GomokuPoint point) =>
        Math.Max(0, 14 - Math.Abs(point.Row - 7) - Math.Abs(point.Col - 7));

    private bool WouldFive(int row, int col, GomokuStone stone) =>
        CountWithCandidate(row, col, 1, 0, stone) >= 5 ||
        CountWithCandidate(row, col, 0, 1, stone) >= 5 ||
        CountWithCandidate(row, col, 1, 1, stone) >= 5 ||
        CountWithCandidate(row, col, 1, -1, stone) >= 5;

    private double LineScore(int row, int col, GomokuStone stone)
    {
        double total = 0;
        foreach (var (dr, dc) in new[] { (1, 0), (0, 1), (1, 1), (1, -1) })
        {
            var count = CountWithCandidate(row, col, dr, dc, stone);
            var open = OpenEndsWithCandidate(row, col, dr, dc, stone);
            total += count >= 5 ? 1_000_000
                : open == 2 ? count switch { 4 => 120_000, 3 => 12_000, 2 => 900, _ => 30 }
                : open == 1 ? count switch { 4 => 20_000, 3 => 1_800, 2 => 130, _ => 4 }
                : 0;
        }
        return total;
    }

    private int CountWithCandidate(int row, int col, int dr, int dc, GomokuStone stone)
    {
        var count = 1;
        for (var sign = -1; sign <= 1; sign += 2)
        {
            var r = row + dr * sign;
            var c = col + dc * sign;
            while (InBounds(r, c) && _cells[r, c] == (int)stone)
            {
                count++;
                r += dr * sign;
                c += dc * sign;
            }
        }
        return count;
    }

    private int OpenEndsWithCandidate(int row, int col, int dr, int dc, GomokuStone stone)
    {
        var open = 0;
        for (var sign = -1; sign <= 1; sign += 2)
        {
            var r = row + dr * sign;
            var c = col + dc * sign;
            while (InBounds(r, c) && _cells[r, c] == (int)stone)
            {
                r += dr * sign;
                c += dc * sign;
            }
            if (InBounds(r, c) && _cells[r, c] == 0) open++;
        }
        return open;
    }

    private int CountLine(int row, int col, int dr, int dc, GomokuStone stone)
    {
        var count = 1;
        for (var sign = -1; sign <= 1; sign += 2)
        {
            var r = row + dr * sign;
            var c = col + dc * sign;
            while (InBounds(r, c) && _cells[r, c] == (int)stone)
            {
                count++;
                r += dr * sign;
                c += dc * sign;
            }
        }
        return count;
    }

    private static bool InBounds(int row, int col) =>
        row is >= 0 and < Size && col is >= 0 and < Size;
}
