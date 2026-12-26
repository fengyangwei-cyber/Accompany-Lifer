using Youling.Application.Life;

namespace Youling.Tests.Life;

public sealed class GomokuBoardTests
{
    [Fact]
    public void CompanionTakesCenterWhenOpening()
    {
        var move = new GomokuBoard().ChooseCompanionMove();
        Assert.Equal(new GomokuPoint(7, 7), move.Point);
        Assert.Equal(GomokuMoveReason.Center, move.Reason);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(1, -1)]
    public void FiveStonesInAnyLineWin(int dr, int dc)
    {
        var board = new GomokuBoard();
        var row = dr == 1 && dc == -1 ? 3 : 5;
        var col = dr == 1 && dc == -1 ? 9 : 5;
        for (var index = 0; index < 5; index++)
            Assert.True(board.Place(row + dr * index, col + dc * index, GomokuStone.Human));
        Assert.True(board.HasFive(row + dr * 2, col + dc * 2));
        Assert.False(board.HasFive(0, 0));
    }

    [Fact]
    public void CompanionBlocksAnImmediateFour()
    {
        var board = new GomokuBoard(new Random(7));
        for (var col = 4; col <= 7; col++) board.Place(7, col, GomokuStone.Human);
        board.Place(5, 5, GomokuStone.Companion);
        var move = board.ChooseCompanionMove();
        Assert.Equal(GomokuMoveReason.Block, move.Reason);
        Assert.Equal(7, move.Point.Row);
        Assert.Contains(move.Point.Col, new[] { 3, 8 });
    }

    [Fact]
    public void CompanionTakesItsOwnWinBeforeEverythingElse()
    {
        var board = new GomokuBoard(new Random(8));
        for (var col = 4; col <= 7; col++) board.Place(9, col, GomokuStone.Companion);
        for (var col = 4; col <= 7; col++) board.Place(3, col, GomokuStone.Human);
        var move = board.ChooseCompanionMove();
        Assert.Equal(GomokuMoveReason.Win, move.Reason);
        Assert.Equal(9, move.Point.Row);
        Assert.Contains(move.Point.Col, new[] { 3, 8 });
    }

    [Fact]
    public void OccupiedCellsCannotBeReplaced()
    {
        var board = new GomokuBoard();
        Assert.True(board.Place(7, 7, GomokuStone.Human));
        Assert.False(board.Place(7, 7, GomokuStone.Companion));
        Assert.Equal(GomokuStone.Human, board.At(7, 7));
        Assert.Equal(1, board.Moves);
    }
}
