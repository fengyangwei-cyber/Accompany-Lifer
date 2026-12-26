using System.Globalization;
using System.Text.RegularExpressions;

namespace Youling.Desktop.Integration;

internal static class EverydayContext
{
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

    internal static string Clock(DateTimeOffset now) =>
        "电脑本地时间：" + now.ToString("yyyy年M月d日 dddd HH:mm:ss 'UTC'zzz", Chinese);

    internal static string? Answer(string message, string name, DateTimeOffset now)
    {
        var text = Regex.Replace(message, @"[\s，,。？！!?～~]", "");
        if (name.Length > 0 && text.StartsWith(name, StringComparison.Ordinal)) text = text[name.Length..];
        text = Regex.Replace(text, @"^(?:鲸鲸|晶晶)?(?:请问|帮我看看|告诉我|你知道|帮我看下|报一下|请告诉我|你能告诉我|能不能告诉我|帮我查一下)?", "");
        text = Regex.Replace(text, @"(?:了吗|了没|了嘛|了|吗|呀|啊|呢|吧|嘛)+$", "");
        if (Regex.IsMatch(text, @"^(?:今天)?(?:现在|这会儿|当前|此刻)?(?:的时间|时间)?(?:是)?(?:几点(?:钟|几分)?|什么时间|时间|报时)$"))
            return "现在是" + now.ToString("HH:mm", Chinese) + "。";
        var date = Regex.Match(text, @"^(昨天|今天|明天|后天|前天|大后天|现在|今日)?(?:是)?(星期几|周几|礼拜几|几月几[日号](?:星期几|周几)?|几号|什么日子|日期|几几年|哪一年)$");
        if (date.Success)
        {
            var day = date.Groups[1].Value;
            var offset = day switch { "昨天" => -1, "前天" => -2, "明天" => 1, "后天" => 2, "大后天" => 3, _ => 0 };
            return (offset == 0 ? "今天" : day) + "是" + now.AddDays(offset).ToString("yyyy年M月d日，dddd。", Chinese);
        }
        var later = Regex.Match(text, @"^(?:从现在起|再过|过)?(\d{1,4})(分钟|小时|天)(?:以?后|之?前)(?:是)?(?:几点|几号|星期几|周几|几月几号|什么时间)$");
        if (!later.Success) return null;
        var amount = int.Parse(later.Groups[1].Value, CultureInfo.InvariantCulture) * (text.Contains('前') ? -1 : 1);
        var target = later.Groups[2].Value switch
        {
            "分钟" => now.AddMinutes(amount),
            "小时" => now.AddHours(amount),
            _ => now.AddDays(amount)
        };
        return "算了一下，是" + target.ToLocalTime().ToString("yyyy年M月d日 dddd HH:mm。", Chinese);
    }
}
