using SkiaSharp;
using Youling.Application.Expressions;

namespace Youling.Desktop.Integration;

internal sealed record ArchetypeProfile(
    string Id,
    string Name,
    string Summary,
    string[] Aliases,
    string Story,
    int Temperament,
    int Style,
    int FaceY,
    SKColor Body,
    SKColor Accent,
    SKColor Detail,
    string RecommendedVoice);

internal sealed record CharacterPackAction(string Name, PetExpression Expression, PetMotionCue Motion);

/// <summary>
/// 原创视觉原型。常见角色名只作为风格检索词，保存的是自己的造型、背景和性格。
/// </summary>
internal static class ArchetypeCatalog
{
    public static IReadOnlyList<ArchetypeProfile> All { get; } =
    [
        new("tide", "提灯鲸娘", "爱吃白饭，夜里提着灯，陪你收好今天的尾巴。",
            ["鲸鱼娘", "鲸娘", "蓝色大肥鱼", "提灯鲸娘", "DeepSeek娘"],
            "来自蓝色海湾的勘测员，喜欢白饭和海风。慢热，会善意吐槽。对方熬夜时记住他在忙什么，先关心进度，陪他找一个小收尾，不反复催睡。",
            1, 1, 50, SKColors.Blue, SKColors.Gold, SKColors.Navy, "星晓 · 自然女声"),
        new("ivory", "白龙司书", "守着云端图书馆，擅长把纠结的事一件件理清。",
            ["白龙", "白龙娘", "司书", "ChatGPT娘"],
            "掌管云上书库的白龙，随身带一把水晶钥匙。温和而有主见，先听人说完，再把难题拆成一个能开始的小步骤。",
            2, 2, 50, SKColors.White, SKColors.Gold, SKColors.Purple, "星晓 · 自然女声"),
        new("maple", "枫糖书友", "记得你上回读到哪，也愿意听你说一件小事。",
            ["橘发", "书友", "枫糖", "Claude娘"],
            "总抱着一本夹满枫叶的旧书，擅长捕捉细微的情绪，喜欢回应具体的小事，不急着给建议。",
            2, 0, 50, SKColors.Orange, SKColors.Gold, SKColors.Green, "星晓 · 自然女声"),
        new("astro", "星轨猫娘", "喜欢给星星取名，遇到难题总有意外的联想。",
            ["猫娘", "星空猫", "猫耳", "Gemini娘"],
            "在山顶观测流星的猫耳天文学徒，常用有趣的类比分享新发现。说话轻快简短，知道什么时候该安静。",
            0, 2, 50, SKColors.Purple, SKColors.Gold, SKColors.Blue, "星晓 · 自然女声"),
        new("fish", "圆圆鱼宝", "圆滚滚、慢悠悠，嘴上说随便，其实很会记挂人。",
            ["大肥鱼", "肥鱼", "胖鱼", "小鱼", "鲸鱼", "鱼宝"], 
            "来自一片安静午后的浅水。它喜欢慢慢游到熟悉的人身边，记住对方随口提过的小事，饿了会装作不在意，被关心时尾巴会藏不住地摇。",
            2, 1, 48, Parse("#87BFC2"), Parse("#F1D58A"), Parse("#4C7475"), "星晓 · 自然女声"),
        new("dragon", "眠角龙姬", "有点小骄傲，护短又粘人，认定的人会一直守在身边。",
            ["龙娘", "小龙女", "龙女", "小龙", "幼龙", "龙宝"],
            "住在云层缝隙里的小龙。她收集亮晶晶的日常碎片，嘴上偶尔逞强，遇到委屈却会先关心喜欢的人。被信任以后，会把最柔软的肚皮和睡醒的短发都留给你。",
            1, 2, 46, Parse("#A9B7D4"), Parse("#F1A8B2"), Parse("#58647D"), "星晓 · 自然女声"),
        new("abyss", "墨星触手娘", "安静、好奇、带一点神秘感，喜欢观察也从不说教。",
            ["克娘", "克苏鲁", "克系", "触手", "深海少女", "古神", "星海少女"],
            "从没有地图的海沟里醒来，把星星当作尚未读完的信。她的触手会替重要的人卷好散落的纸页，也能安静陪在深夜。她看起来神秘，其实很珍惜每一个愿意靠近的人。",
            0, 0, 49, Parse("#7C829F"), Parse("#D6A6D8"), Parse("#44495F"), "海岚 · 沉稳男声"),
        new("cultivator", "青岚小修者", "谨慎、沉稳、爱琢磨，嘴上寡言，行动却总替人留好后路。",
            ["小韩立", "韩立", "修仙少年", "修仙", "散修", "炼丹", "青衫少年"],
            "从山脚小镇一路走来的年轻修者，习惯先看清风险再迈步。他珍惜每一份机缘，也记得谁曾在困境里递来一碗热汤。不会许太大的诺，但答应的陪伴会认真做到。",
            2, 1, 45, Parse("#9ABDA8"), Parse("#E8D3A1"), Parse("#476556"), "海岚 · 沉稳男声"),
        new("flame", "赤霄热血少年", "嘴硬心热，遇到困难不服输，对认定的人格外护短。",
            ["小萧炎", "萧炎", "斗气", "热血少年", "少年", "火焰少年", "炼药少年"],
            "从一次次失败里站起来的少年，习惯把不甘藏进笑里。他记得低谷时谁没有离开，也愿意在你疲惫时把那份不服输借你一点。看起来张扬，内心却很有分寸。",
            1, 0, 47, Parse("#D89A79"), Parse("#F4C36D"), Parse("#774C3E"), "海岚 · 沉稳男声"),
        new("fox", "云尾小狐", "机灵、敏锐、爱打趣，能很快察觉你的情绪变化。",
            ["小狐", "狐狸", "狐娘", "狐仙", "狐妖", "大尾巴"],
            "在秋天的交换集市长大，喜欢收集风声和故事。尾巴蓬松，脚步很轻，总能从你的语气里听出没说完的半句。她爱开无伤大雅的玩笑，却从不在真正难过时胡闹。",
            0, 0, 48, Parse("#D8B58D"), Parse("#E79CA2"), Parse("#6A5140"), "星晓 · 自然女声"),
        new("robot", "星尘机械陪伴体", "理性、可靠、好奇心强，会认真记录你的习惯。",
            ["机器人", "机甲", "机械", "赛博", "AI助手", "电子宠物", "小机灵"],
            "一枚从旧观测站启动的小型陪伴机械体，记性很好，却总把最重要的位置留给同行的人。它用清晰的观察代替空泛安慰，也会在你不安时故意放慢回答速度，让你确定它一直都在。",
            0, 1, 47, Parse("#A6B8BC"), Parse("#F0C77E"), Parse("#47595D"), "海岚 · 沉稳男声")
    ];

    public static ArchetypeProfile Match(string description)
    {
        var clean = Compact(description);
        ArchetypeProfile? best = null;
        var bestScore = 0;
        foreach (var profile in All)
        {
            var score = profile.Aliases.Where(alias => clean.Contains(Compact(alias), StringComparison.Ordinal))
                .Select(alias => Compact(alias).Length * Compact(alias).Length).DefaultIfEmpty(0).Max();
            if (score > bestScore) { best = profile; bestScore = score; }
        }
        if (best != null) return best;
        var temperament = clean.Contains("活泼") || clean.Contains("元气") || clean.Contains("热闹") ? 1
            : clean.Contains("安静") || clean.Contains("温柔") || clean.Contains("沉稳") ? 2 : 0;
        var body = temperament switch { 1 => Parse("#D5A8B5"), 2 => Parse("#A8BFAF"), _ => Parse("#B8B6D2") };
        var story = string.IsNullOrWhiteSpace(description)
            ? "一枚从你的描述里长出来的原创小灵，安静、好奇，会认真记住与你相处的细节。"
            : $"由你的描述孵化：{description.Trim()}。它会带着这份气质陪伴你，在相处里慢慢形成自己的小习惯。";
        return new ArchetypeProfile("spirit", "原创小灵", "没有固定模板，会按照你描述的意象和性格慢慢长大。",
            [], story, temperament, 1, 48, body, Parse("#F0D493"), Parse("#5D5B78"), "星晓 · 自然女声");
    }

    public static ArchetypeProfile? Find(string id) => All.FirstOrDefault(item => item.Id == id);

    public static CharacterPackAction? ActionFor(string? id) => id switch
    {
        "tide" => new("提灯打招呼", PetExpression.Happy, PetMotionCue.Play),
        "fish" => new("跃出水面", PetExpression.Happy, PetMotionCue.Play),
        "ivory" or "dragon" => new("展翼闪星", PetExpression.Happy, PetMotionCue.Play),
        "astro" or "abyss" => new("让星点环游", PetExpression.Curious, PetMotionCue.Observe),
        "cultivator" => new("拂袖唤云纹", PetExpression.Focused, PetMotionCue.Settle),
        "flame" => new("燃起一簇火星", PetExpression.Happy, PetMotionCue.Play),
        "maple" or "fox" => new("追一片飘叶", PetExpression.Curious, PetMotionCue.Observe),
        "robot" => new("启动扫描光束", PetExpression.Curious, PetMotionCue.Observe),
        "spirit" => new("聚拢一圈星光", PetExpression.Happy, PetMotionCue.Play),
        _ => null
    };

    private static string Compact(string value) =>
        new(value.ToLowerInvariant().Where(character => !char.IsWhiteSpace(character) &&
            !char.IsPunctuation(character) && character is not '，' and not '。').ToArray());

    private static SKColor Parse(string hex) => SKColor.Parse(hex);
}
