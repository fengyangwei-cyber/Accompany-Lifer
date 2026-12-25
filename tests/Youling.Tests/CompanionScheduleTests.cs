using Youling.Application.Abstractions;
using Youling.Application.Control;
using Youling.Application.Life;
using Youling.Application.Policy;
using Xunit;

namespace Youling.Tests;

public sealed class CompanionScheduleTests
{
    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    [Fact]
    public async Task QuietBusyDisabledAndDeclineAreRespected()
    {
        var clock = new Clock();
        var schedule = new CompanionSchedule(clock);
        var state = PetControlState.Default;
        Assert.Null(await schedule.TickAsync(state, false, 30));
        clock.UtcNow = clock.UtcNow.AddMinutes(3);
        Assert.Null(await schedule.TickAsync(state with { QuietMode = true }, false, 30));
        Assert.Null(await schedule.TickAsync(state with { PausedUntil = clock.UtcNow.AddHours(1) }, false, 30));
        Assert.Null(await schedule.TickAsync(state, true, 30));
        Assert.Null(await schedule.TickAsync(state, false, 0));
        var moment = await schedule.TickAsync(state, false, 30);
        Assert.NotNull(moment?.Message);
        schedule.Decline();
        clock.UtcNow = clock.UtcNow.AddMinutes(59);
        Assert.Null(await schedule.TickAsync(state, false, 30));
    }

    [Fact]
    public async Task FocusEndsOnceAndDoesNotReplayAfterPause()
    {
        var clock = new Clock();
        var schedule = new CompanionSchedule(clock);
        var state = PetControlState.Default;
        schedule.Focus(TimeSpan.FromMinutes(25));
        clock.UtcNow = clock.UtcNow.AddMinutes(24);
        Assert.Null(await schedule.TickAsync(state, false, 30));
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        Assert.NotNull((await schedule.TickAsync(state, false, 0))?.Message);
        Assert.Null(await schedule.TickAsync(state, false, 30));
        schedule.Focus(TimeSpan.FromMinutes(1));
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        Assert.Null(await schedule.TickAsync(state with { QuietMode = true }, false, 30));
        Assert.Null(schedule.FocusRemaining);
    }

    [Theory]
    [InlineData("先别说话。", SpokenAction.Mute)]
    [InlineData("别看我的屏幕", SpokenAction.StopScreen)]
    [InlineData("关闭麦克风", SpokenAction.StopMic)]
    [InlineData("我说他应该先别说话。", SpokenAction.None)]
    [InlineData("暂停一个小时", SpokenAction.PauseHour)]
    [InlineData("恢复刚才的功能", SpokenAction.Resume)]
    [InlineData("一起看这个", SpokenAction.Watch)]
    [InlineData("安静一会儿", SpokenAction.QuietBriefly)]
    [InlineData("陪我认真工作", SpokenAction.Focus)]
    public void CommandsRequireExactIntent(string input, SpokenAction expected) =>
        Assert.Equal(expected, SpokenControl.Parse(input));
}
