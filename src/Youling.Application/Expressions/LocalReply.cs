using Youling.Sense.Safety;

namespace Youling.Application.Expressions;

public sealed record LocalReply(string Title, string Body, PetExpression Face, PetMotionCue Motion)
{
    public static LocalReply Respond(string message)
    {
        var decision = new OfflineSafetyEngine().Evaluate(new(RiskTextSource.UserDraft, message, true));
        if (decision.TemplateId is { } id)
        {
            var card = OfflineSafetyEngine.GetTemplate(id);
            return new(card.Title, card.Body, PetExpression.Serious, PetMotionCue.SeriousSit);
        }

        if (message.Contains("累") || message.Contains("休息") || message.Contains("晚安"))
            return new("一起歇一会儿", "把肩膀放松一点吧。我也把耳朵收起来，陪你慢慢休息。", PetExpression.Sleepy, PetMotionCue.Rest);
        if (message.Contains("难过") || message.Contains("不开心") || message.Contains("烦"))
            return new("我在这里", "不用马上打起精神。要不要把最在意的那件事写进今天的日记？", PetExpression.Caring, PetMotionCue.Breathe);
        if (message.Contains("开心") || message.Contains("完成") || message.Contains("摸摸"))
            return new("给你一个击掌！", "把这份好心情收好吧。以后翻开日记，还能想起今天。", PetExpression.Happy, PetMotionCue.Play);
        return new("我在听", "我还只会几种简单的回应。试试告诉我「有点累」或「今天很开心」。", PetExpression.Curious, PetMotionCue.Observe);
    }
}
