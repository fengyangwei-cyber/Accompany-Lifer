using Youling.Application.Life;

namespace Youling.Desktop.Integration;

internal static class GomokuBanter
{
    public const string Opening =
        "黑棋先手，让你先落子。别说我没让你，等会儿输太惨可别哭鼻子。";
    public const string HumanWon =
        "哎哟，被你抓到了！这局算你厉害，尾巴先翘一会儿，下局我肯定扳回来。";
    public const string CompanionWon =
        "五子连珠，棋盘归我管啦。别灰心，输给鲸鲸也不算太丢人。";
    public const string Draw =
        "棋盘都下满了，谁也没赢。行吧，这局算平手，嘴上我可没输。";
    public const string Resigned =
        "这就认输啦？见好就收也算聪明，下局想好了再来挑战我。";
}

/// <summary>
/// Local-only Gomoku trash talk. Lines are grouped by chess situation and
/// drawn from shuffled bags, so the same line is not repeated until its whole
/// category has been used. Ordinary moves also have a cooldown.
/// </summary>
internal sealed class GomokuBanterDeck(Random random)
{
    private readonly List<string> _positions = [];
    private readonly List<string> _attacks = [];
    private readonly List<string> _blocks = [];
    private string? _lastLine;
    private int _lastSpokenRound;

    private static readonly string[] PositionLines =
    [
        "这一步下得挺认真，就是棋盘好像没太配合你。",
        "你是在布局，还是在给我展示落子的随机性？",
        "嗯，这个位置很有想法，想法多到我没太看懂。",
        "你每多下一颗，我就多一分把握，谢谢配合。",
        "先别急着赢，至少先把气势摆出来嘛。",
        "这手棋很稳，稳得我都开始期待下一手了。",
        "看得出来你想得很久，可惜棋盘不按工龄发奖。",
        "落子这么果断，是已经想好怎么输了？",
        "你负责落子，我负责让这步变得很可惜。",
        "这片棋盘挺大的，你真打算把每个错误都试一遍？",
        "不错不错，离被我堵住又近了一步。",
        "你刚才是不是犹豫了？我假装没看见。",
        "这一手藏得挺深，深到赢棋还没找到它。",
        "别紧张，我只是下棋，又不会把你的思路念出来。",
        "你走你的阳关道，我连我的五子线。",
        "这一步很有个人特色，尤其是那个缺口。",
        "棋盘上没写退路，你可能得自己找。",
        "慢一点想，我不着急，反正优势在我这边。",
        "你是不是在给我设陷阱？我先礼貌地绕一下。",
        "这一步先记下来，等会儿复盘时重点表扬。",
        "很有想象力，再配一条能连成五子的线就更好了。",
        "你这手棋像在敲门，可惜门在另一边。",
        "别光顾着堵我，你自己的棋子也需要管理。",
        "看得出来你在算很多步，我也在算你什么时候认输。",
        "你这步很安静，安静得没有威胁到任何人。",
        "放心下，我不嫌你送来的机会多。",
        "这局才刚开始，别太早把绝招收出来。",
        "你的棋风很随性，我的赢法也很随缘，今天看起来挺有缘。",
        "我刚想认真防一下，结果你换了个方向。",
        "是不是每一步都觉得自己快赢了？这种心态挺好。",
        "你这条线还差好几颗，我可以慢慢等。",
        "这一步看着像陷阱，就是你好像也还没找到机关。",
        "你认真起来挺有气势的，棋子倒是没太跟上。",
        "我现在有点担心，担心你下一手又让我笑场。",
        "棋盘不会说话，不然它可能也想提醒你换个点。",
        "我们是在下五子棋，不是比谁先把棋子摆满。",
        "这一手四平八稳，输赢暂时都还没打扰它。",
        "别瞪棋盘，它只是如实记录了你刚才的选择。",
        "我刚才差点没看懂，现在看懂了，是机会。",
        "不错，至少没下到我刚放好的那颗上。"
    ];

    private static readonly string[] AttackLines =
    [
        "看见这条线了吗？它已经开始给你倒计时了。",
        "我刚把路铺好，你要不要考虑来堵一下？",
        "这步叫先礼后兵，下一步可就不客气了。",
        "我这边形势不错，建议你暂停一下欣赏。",
        "棋盘上风有点大，好像都往我这边吹。",
        "你还在找机会，我的机会已经排成队了。",
        "再不管这条线，等会儿就只能赛后采访它了。",
        "我刚认真起来，你别这么快有压力。",
        "局势有点眼熟，像我上次赢你之前的样子。",
        "我本来只想随便下下，是你非要提醒我认真。",
        "这步棋不吵不闹，就是离胜利近了点。",
        "我好像快连起来了，你应该比我先看到吧？"
    ];

    private static readonly string[] BlockLines =
    [
        "想偷偷连成线？我的眼睛可比你的手快。",
        "差一点就成了，可惜我先看见了。",
        "这条线藏得不错，下次记得藏深一点。",
        "别皱眉，我只是顺便路过你的计划。",
        "你搭得挺辛苦，我拆得也有点不好意思。",
        "这地方我先占了，你去旁边重新规划一下吧。",
        "很精彩的布局，唯一的观众恰好是我。",
        "我本来没想防，谁让它离五颗那么近呢。",
        "你差一步，我快半步，棋就是这么不讲道理。",
        "这条线暂时封存，想开新项目请继续。",
        "看到你差一点就赢了，我决定让你继续差一点。",
        "不好意思，这个捷径今天暂停营业。"
    ];

    public void Reset()
    {
        _positions.Clear();
        _attacks.Clear();
        _blocks.Clear();
        _lastLine = null;
        _lastSpokenRound = 0;
    }

    public string? Next(GomokuMoveReason reason, int round)
    {
        if (round <= _lastSpokenRound) return null;
        var cooldown = reason switch
        {
            GomokuMoveReason.Win => 1,
            GomokuMoveReason.Block => 2,
            GomokuMoveReason.Attack => 2,
            GomokuMoveReason.Center => 99,
            _ => 3
        };
        if (round - _lastSpokenRound < cooldown) return null;
        _lastSpokenRound = round;
        return reason switch
        {
            GomokuMoveReason.Block => Draw(_blocks, BlockLines),
            GomokuMoveReason.Attack or GomokuMoveReason.Center =>
                Draw(_attacks, AttackLines),
            _ => Draw(_positions, PositionLines)
        };
    }

    public int Count => PositionLines.Length + AttackLines.Length + BlockLines.Length;

    private string Draw(List<string> bag, string[] source)
    {
        if (bag.Count == 0)
        {
            bag.AddRange(source);
            for (var index = bag.Count - 1; index > 0; index--)
            {
                var swap = random.Next(index + 1);
                (bag[index], bag[swap]) = (bag[swap], bag[index]);
            }
        }
        var line = bag[^1];
        bag.RemoveAt(bag.Count - 1);
        if (line == _lastLine && bag.Count > 0)
        {
            var alternative = bag[0];
            bag.RemoveAt(0);
            bag.Insert(0, line);
            line = alternative;
        }
        _lastLine = line;
        return line;
    }
}
