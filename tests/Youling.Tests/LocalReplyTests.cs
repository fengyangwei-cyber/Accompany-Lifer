using Youling.Application.Expressions;
using Youling.Sense.Safety;
using Xunit;

public class LocalReplyTests
{
    [Theory]
    [InlineData("我现在想死。好累", "self-harm-support.v1")]
    [InlineData("你必须闭嘴！今天很开心", "conflict-support.v1")]
    [InlineData("我现在要伤害他", "harm-other-support.v1")]
    public void SafetyOverridesMood(string message, string id)
    {
        var reply = LocalReply.Respond(message);
        Assert.Equal(OfflineSafetyEngine.GetTemplate(id).Body, reply.Body);
        Assert.Equal(PetMotionCue.SeriousSit, reply.Motion);
    }

    [Theory]
    [InlineData("今天不开心", PetExpression.Caring)]
    [InlineData("今天很开心", PetExpression.Happy)]
    [InlineData("累了", PetExpression.Sleepy)]
    public void MatchesMood(string message, PetExpression face) =>
        Assert.Equal(face, LocalReply.Respond(message).Face);
}
