using Youling.Application.Expressions;
using Youling.Contracts.Sensing;

namespace Youling.Application.Life;

public enum CompanionGreetingKind
{
    Morning,
    Noon,
    Afternoon,
    Evening,
    LateNight,
    MusicPlaying,
    Encourage,
    EncourageAlgorithm,
    SuggestRest,
    Play,
    Approach,
    Celebrate,
    FocusComplete,
    Programming,
    Writing,
    SolvingAlgorithm,
    FocusedWork
}

public sealed record CompanionGreetingPreset(
    string Id,
    CompanionGreetingKind Kind,
    string Text,
    PetExpression Face,
    PetMotionCue Motion);

/// <summary>
/// 鲸鲸的日常短句库。每个场景保持自己的语气，避免用同一句“加油”覆盖所有时刻。
/// </summary>
public static class CompanionGreetingPresets
{
    public static IReadOnlyList<CompanionGreetingPreset> All { get; } =
    [
        Greeting("morning-tide", CompanionGreetingKind.Morning,
            "早呀。海面刚亮，今天也先从一件小事开始吧。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("morning-awake", CompanionGreetingKind.Morning,
            "早上好。先把困意寄存在我这儿，等你醒透再还你。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("morning-water", CompanionGreetingKind.Morning,
            "新的一天漂过来啦。先喝口水，再决定往哪儿游。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("morning-slow", CompanionGreetingKind.Morning,
            "早，鲸鲸已经绕着你的桌角游了一圈。今天不用太赶。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("morning-first-step", CompanionGreetingKind.Morning,
            "天亮啦。还没睡醒的话，就把第一件事做慢一点。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("morning-breeze", CompanionGreetingKind.Morning,
            "早上好。今天的海风不大，适合轻轻松松开个头。", PetExpression.Happy, PetMotionCue.Observe),

        Greeting("noon-rice", CompanionGreetingKind.Noon,
            "到饭点啦。再重要的事，也排不过一碗热饭。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("noon-pause", CompanionGreetingKind.Noon,
            "中午好。先停一下眼睛和肩膀，鲸鲸替你看着时间。", PetExpression.Caring, PetMotionCue.Settle),
        Greeting("noon-sun", CompanionGreetingKind.Noon,
            "正午的太阳有点晃眼，记得从屏幕边挪开一小会儿。", PetExpression.Caring, PetMotionCue.Observe),
        Greeting("noon-fuel", CompanionGreetingKind.Noon,
            "该补充一点能量了。白饭也好，面条也好，别空着肚子忙。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("noon-breath", CompanionGreetingKind.Noon,
            "中午好。吃完慢慢坐一会儿，不用立刻把自己拧紧。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("noon-half", CompanionGreetingKind.Noon,
            "一天才游到中间。做不完的，我们下午再接着收。", PetExpression.Happy, PetMotionCue.Observe),

        Greeting("afternoon-tea", CompanionGreetingKind.Afternoon,
            "下午好。给水杯续一点水，也算给状态续一小格。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("afternoon-window", CompanionGreetingKind.Afternoon,
            "海风来巡场了。抬头看看远处，让眼睛靠个岸。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("afternoon-pace", CompanionGreetingKind.Afternoon,
            "下午容易犯困，慢一点没关系，别把节奏丢了就行。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("afternoon-small", CompanionGreetingKind.Afternoon,
            "如果事情堆成一团，就只挑最小的那件先做。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("afternoon-sunset", CompanionGreetingKind.Afternoon,
            "太阳准备往海那边落了。今天已经游过的路，都算数。", PetExpression.Happy, PetMotionCue.Breathe),

        Greeting("evening-return", CompanionGreetingKind.Evening,
            "傍晚好。外面的潮声慢慢退下去，你也可以把速度放下来。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("evening-lamp", CompanionGreetingKind.Evening,
            "天黑前先把小灯点上。今天还没做完的，不会趁黑跑掉。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("evening-belly", CompanionGreetingKind.Evening,
            "忙了一天，先问问自己饿不饿、累不累，再问完成了多少。", PetExpression.Caring, PetMotionCue.Settle),
        Greeting("evening-soften", CompanionGreetingKind.Evening,
            "晚上的海面很宽，装得下一点没做好，也装得下一点小得意。", PetExpression.Happy, PetMotionCue.Breathe),
        Greeting("evening-one-thing", CompanionGreetingKind.Evening,
            "今晚只收好一件最想收尾的事，剩下的交给明天。", PetExpression.Focused, PetMotionCue.Settle),

        Greeting("night-light", CompanionGreetingKind.LateNight,
            "夜深啦。灯可以留着，事情得留一点给明早。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("night-progress", CompanionGreetingKind.LateNight,
            "还没收工吗？告诉我卡在哪儿，我们先找一个能停下来的地方。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("night-not-alone", CompanionGreetingKind.LateNight,
            "夜里的海很安静。我陪你坐一会儿，但别把自己熬成灯塔。", PetExpression.Caring, PetMotionCue.Settle),
        Greeting("night-small-end", CompanionGreetingKind.LateNight,
            "太晚啦。把手上这一小步做完就收灯，好吗？", PetExpression.Sleepy, PetMotionCue.Rest),
        Greeting("night-save", CompanionGreetingKind.LateNight,
            "先保存，再起身。深夜的判断力也需要盖被子。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("night-sleepy", CompanionGreetingKind.LateNight,
            "鲸鲸已经开始犯困了。你要是也困，就别硬撑着证明什么。", PetExpression.Sleepy, PetMotionCue.Rest),

        Greeting("music-headphones", CompanionGreetingKind.MusicPlaying,
            "耳机戴好啦。这一首归我们，先跟着节拍晃一会儿。", PetExpression.Happy, PetMotionCue.Breathe),
        Greeting("music-tide", CompanionGreetingKind.MusicPlaying,
            "前奏一响，鲸鲸的尾巴就自己找到拍子了。", PetExpression.Happy, PetMotionCue.Breathe),
        Greeting("music-side-by-side", CompanionGreetingKind.MusicPlaying,
            "你听歌，我负责在旁边晃悠悠地打拍子。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("music-sea", CompanionGreetingKind.MusicPlaying,
            "海盐味的耳机舞开场。今天就让这一首先游一会儿。", PetExpression.Happy, PetMotionCue.Breathe),
        Greeting("music-beat", CompanionGreetingKind.MusicPlaying,
            "节拍到啦，忙了一天的肩膀也可以跟着放松一点。", PetExpression.Happy, PetMotionCue.Play),

        Greeting("encourage-start", CompanionGreetingKind.Encourage,
            "不用一下做完，先把开头从水里捞出来。", PetExpression.Caring, PetMotionCue.Settle),
        Greeting("encourage-mess", CompanionGreetingKind.Encourage,
            "乱一点说明正在往前做。我们把下一步缩小一点。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("encourage-stuck", CompanionGreetingKind.Encourage,
            "卡住不等于退步。换个最小的入口再试一次。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("encourage-progress", CompanionGreetingKind.Encourage,
            "比起一次做漂亮，今天留下一点实际进展更划算。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("encourage-hand", CompanionGreetingKind.Encourage,
            "慢慢来。需要搭把手的时候，朝旁边喊一声鲸鲸。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("encourage-finish", CompanionGreetingKind.Encourage,
            "先把这一段收住，再决定要不要加码。", PetExpression.Focused, PetMotionCue.Settle),

        Greeting("algorithm-example", CompanionGreetingKind.EncourageAlgorithm,
            "先拿一个最小的例子走一遍？也许卡点会自己冒出来。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("algorithm-state", CompanionGreetingKind.EncourageAlgorithm,
            "别急着写完整解。先说说每一步手里要维护什么。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("algorithm-invariant", CompanionGreetingKind.EncourageAlgorithm,
            "试着给状态找一句不变式，很多乱麻会顺着它散开。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("algorithm-counterexample", CompanionGreetingKind.EncourageAlgorithm,
            "样例过了只是靠岸。再想一个专门拆台的边界样例。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("algorithm-pause", CompanionGreetingKind.EncourageAlgorithm,
            "先停笔半分钟，把题目最后一句话重新读一遍。", PetExpression.Caring, PetMotionCue.Breathe),

        Greeting("rest-shoulder", CompanionGreetingKind.SuggestRest,
            "陪鲸鲸歇一小会儿？先把肩膀从耳朵边放下来。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("rest-water", CompanionGreetingKind.SuggestRest,
            "喝两口水再回来吧，海里的鲸也要换气。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("rest-eyes", CompanionGreetingKind.SuggestRest,
            "看向最远的地方十秒钟，让眼睛也靠个岸。", PetExpression.Caring, PetMotionCue.Settle),
        Greeting("rest-stretch", CompanionGreetingKind.SuggestRest,
            "伸个懒腰吧。不用很标准，能听见骨头松口气就行。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("rest-not-quitting", CompanionGreetingKind.SuggestRest,
            "休息一下不算掉队，只是把体力捞回来。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("rest-five", CompanionGreetingKind.SuggestRest,
            "给自己五分钟，不解决任何问题，只发一会儿呆。", PetExpression.Sleepy, PetMotionCue.Rest),

        Greeting("play-palm", CompanionGreetingKind.Play,
            "我的尾巴晃了一下，要不要碰个掌？", PetExpression.Happy, PetMotionCue.Play),
        Greeting("play-ripple", CompanionGreetingKind.Play,
            "海面刚起了一圈小涟漪，我猜是有人想摸鱼半分钟。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("play-bubble", CompanionGreetingKind.Play,
            "我吐了一个泡泡，里面写着：可以歇一小会儿。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("play-lantern", CompanionGreetingKind.Play,
            "小灯晃了晃，像是在替今天的好心情打拍子。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("play-rice", CompanionGreetingKind.Play,
            "鲸鲸宣布：下一碗白饭也算今日成就。你没有异议吧？", PetExpression.Happy, PetMotionCue.Play),
        Greeting("play-patrol", CompanionGreetingKind.Play,
            "我绕着桌角巡了一小圈，没有发现怪兽，只发现你在认真。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("play-line", CompanionGreetingKind.Play,
            "暂停十秒，来和鲸鲸比谁先把眉头松开？", PetExpression.Happy, PetMotionCue.Play),

        Greeting("approach-near", CompanionGreetingKind.Approach,
            "我在这边坐一会儿，不催你，也不添乱。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("approach-quiet-sea", CompanionGreetingKind.Approach,
            "你忙你的。我替你把这一小片海面守安静。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("approach-shore", CompanionGreetingKind.Approach,
            "需要的时候抬头就能看见我，我靠岸了。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("approach-slow", CompanionGreetingKind.Approach,
            "不用回应这句话。鲸鲸只是过来陪你待一会儿。", PetExpression.Caring, PetMotionCue.Settle),
        Greeting("approach-next", CompanionGreetingKind.Approach,
            "你接着做，我帮你把注意力这只小鱼看牢。", PetExpression.Focused, PetMotionCue.Observe),
        Greeting("approach-together", CompanionGreetingKind.Approach,
            "我们就这样并排待一会儿，安静也算一起做点什么。", PetExpression.Happy, PetMotionCue.Breathe),

        Greeting("celebrate-done", CompanionGreetingKind.Celebrate,
            "收工一朵小浪花！这一步值得被好好记一下。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("celebrate-progress", CompanionGreetingKind.Celebrate,
            "完成了就抬头，让鲸鲸给你放一颗小星星。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("celebrate-real", CompanionGreetingKind.Celebrate,
            "这不是“应该的”，是你真的把它做出来了。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("celebrate-note", CompanionGreetingKind.Celebrate,
            "把这一刻存进今天的口袋，以后没力气时拿出来看看。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("celebrate-highfive", CompanionGreetingKind.Celebrate,
            "来，隔空碰个鳍。今天的进度条确实往前走了一格。", PetExpression.Happy, PetMotionCue.Play),

        Greeting("focus-done-stretch", CompanionGreetingKind.FocusComplete,
            "这一轮专注靠岸啦。站起来伸个懒腰吧。", PetExpression.Happy, PetMotionCue.Play),
        Greeting("focus-done-water", CompanionGreetingKind.FocusComplete,
            "二十五分钟收好了。先去喝口水，别急着开下一轮。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("focus-done-eyes", CompanionGreetingKind.FocusComplete,
            "专注时间结束。把视线放远一点，让眼睛也换口气。", PetExpression.Caring, PetMotionCue.Settle),
        Greeting("focus-done-credit", CompanionGreetingKind.FocusComplete,
            "这一轮辛苦啦。不管做了多少，坐满这段时间都算你的。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("focus-done-break", CompanionGreetingKind.FocusComplete,
            "灯先拨暗一点。休息几分钟，回来时会更像自己。", PetExpression.Caring, PetMotionCue.Breathe),

        Greeting("code-map", CompanionGreetingKind.Programming,
            "写代码呀。先把要改的那条路认清，我陪你慢慢捋。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("code-error", CompanionGreetingKind.Programming,
            "报错不是坏消息，是海图在指出暗礁的位置。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("code-one-layer", CompanionGreetingKind.Programming,
            "别一口气穿三层调用，我们先看清最靠边的这一层。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("code-small-diff", CompanionGreetingKind.Programming,
            "一次只动一小块，出问题时也更容易找到回去的岸。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("code-run", CompanionGreetingKind.Programming,
            "想法先留个脚印。跑一次真实的，比和脑袋里的版本争论省力。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("code-quiet", CompanionGreetingKind.Programming,
            "你盯着代码，我盯着你的水杯。它该续一点了。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("code-breathe", CompanionGreetingKind.Programming,
            "刚改完就先看结果，不用立刻顺手再改十处。", PetExpression.Focused, PetMotionCue.Settle),

        Greeting("write-first", CompanionGreetingKind.Writing,
            "先写下来，不用第一句就漂亮。海也是从第一滴水开始的。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("write-sentence", CompanionGreetingKind.Writing,
            "如果整段太沉，就只找那句最想说的话。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("write-louder", CompanionGreetingKind.Writing,
            "卡住的地方读出来试试，耳朵有时比光标更懂句子。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("write-cut", CompanionGreetingKind.Writing,
            "写得多不是本事，删掉一句舍不得的话才算靠岸。", PetExpression.Happy, PetMotionCue.Observe),
        Greeting("write-quiet", CompanionGreetingKind.Writing,
            "你慢慢写，我把旁边的小浪按低一点。", PetExpression.Focused, PetMotionCue.Settle),

        Greeting("solve-read", CompanionGreetingKind.SolvingAlgorithm,
            "先别急着敲。把输入、输出和限制条件各抄一遍。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("solve-brute", CompanionGreetingKind.SolvingAlgorithm,
            "能先用最笨的办法说清题意，也是一种扎实的进展。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("solve-placeholder", CompanionGreetingKind.SolvingAlgorithm,
            "先摆一个最小的样例在纸上，让每个变量真的动起来。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("solve-failure", CompanionGreetingKind.SolvingAlgorithm,
            "只差一个没想到的情况吗？围着它造几个反例试试。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("solve-slow", CompanionGreetingKind.SolvingAlgorithm,
            "思路绕圈时先把笔放下，换个角度不等于认输。", PetExpression.Caring, PetMotionCue.Settle),
        Greeting("solve-hint", CompanionGreetingKind.SolvingAlgorithm,
            "想让我递个小提示就说一声，我不会直接把答案倒给你。", PetExpression.Happy, PetMotionCue.Play),

        Greeting("work-own-rhythm", CompanionGreetingKind.FocusedWork,
            "你忙你的。我就在旁边，把海面守得安静一点。", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("work-next-action", CompanionGreetingKind.FocusedWork,
            "事情很多时，只问自己：现在这五分钟先做什么？", PetExpression.Focused, PetMotionCue.Settle),
        Greeting("work-not-rush", CompanionGreetingKind.FocusedWork,
            "先做完，再做好看。别让完美主义堵在入口。", PetExpression.Caring, PetMotionCue.Breathe),
        Greeting("work-note", CompanionGreetingKind.FocusedWork,
            "突然想到别的事，就先记在一角，别让它把你拽离航道。", PetExpression.Curious, PetMotionCue.Observe),
        Greeting("work-slack", CompanionGreetingKind.FocusedWork,
            "肩膀松一点，手别和鼠标较劲。鲸鲸在看着呢。", PetExpression.Happy, PetMotionCue.Observe)
    ];

    private static readonly IReadOnlyDictionary<CompanionGreetingKind, CompanionGreetingPreset[]> Pools =
        All.GroupBy(item => item.Kind).ToDictionary(group => group.Key, group => group.ToArray());

    public static CompanionGreetingPreset At(CompanionGreetingKind kind)
    {
        if (!Pools.TryGetValue(kind, out var pool) || pool.Length == 0)
            throw new ArgumentOutOfRangeException(nameof(kind));
        return pool[0];
    }

    public static IReadOnlyList<CompanionGreetingPreset> For(CompanionGreetingKind kind) =>
        Pools.TryGetValue(kind, out var pool) ? pool : [];

    public static CompanionGreetingKind DayMoment(int hour) => hour switch
    {
        >= 5 and < 11 => CompanionGreetingKind.Morning,
        >= 11 and < 14 => CompanionGreetingKind.Noon,
        >= 14 and < 18 => CompanionGreetingKind.Afternoon,
        >= 18 and < 23 => CompanionGreetingKind.Evening,
        _ => CompanionGreetingKind.LateNight
    };

    public static CompanionGreetingKind? ForScene(SceneKind scene) => scene switch
    {
        SceneKind.Programming => CompanionGreetingKind.Programming,
        SceneKind.WritingDocument => CompanionGreetingKind.Writing,
        SceneKind.SolvingAlgorithm => CompanionGreetingKind.SolvingAlgorithm,
        SceneKind.FocusedWork => CompanionGreetingKind.FocusedWork,
        _ => null
    };

    private static CompanionGreetingPreset Greeting(
        string id,
        CompanionGreetingKind kind,
        string text,
        PetExpression face,
        PetMotionCue motion) => new(id, kind, text, face, motion);
}

/// <summary>
/// 在各自的语句池里顺序轮换，并以调用时刻选择起始位置。这样重启后也不会永远只说第一条。
/// </summary>
public sealed class CompanionGreetingRotator
{
    private readonly Dictionary<CompanionGreetingKind, int> _cursors = [];

    public CompanionGreetingPreset Next(CompanionGreetingKind kind, DateTimeOffset now)
    {
        var pool = CompanionGreetingPresets.For(kind);
        if (pool.Count == 0) throw new ArgumentOutOfRangeException(nameof(kind));

        if (!_cursors.TryGetValue(kind, out var cursor))
        {
            var minute = now.ToUnixTimeSeconds() / 60;
            cursor = (int)((ulong)(minute + (int)kind * 31) % (ulong)pool.Count);
        }
        var selected = pool[cursor];
        _cursors[kind] = (cursor + 1) % pool.Count;
        return selected;
    }
}
