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
        Assert.NotNull(moment?.GreetingKind);
        Assert.Equal(CompanionActionRules.ForGreeting(moment!.GreetingKind!.Value), moment.Action);
        Assert.NotNull(CompanionActionPresets.Find(moment.Action));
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
        var finished = await schedule.TickAsync(state, false, 0);
        Assert.NotNull(finished?.Message);
        Assert.Equal(CompanionActionId.SeaBreeze, finished?.Action);
        Assert.Equal(CompanionGreetingKind.FocusComplete, finished?.GreetingKind);
        Assert.Null(await schedule.TickAsync(state, false, 30));
        schedule.Focus(TimeSpan.FromMinutes(1));
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        Assert.Null(await schedule.TickAsync(state with { QuietMode = true }, false, 30));
        Assert.Null(schedule.FocusRemaining);
    }

    [Fact]
    public void GreetingBookHasRichAndUniquePoolsForEveryMoment()
    {
        Assert.True(CompanionGreetingPresets.All.Count >= 80);
        Assert.Equal(CompanionGreetingPresets.All.Count,
            CompanionGreetingPresets.All.Select(item => item.Id).Distinct().Count());
        Assert.Equal(CompanionGreetingPresets.All.Count,
            CompanionGreetingPresets.All.Select(item => item.Text).Distinct().Count());
        foreach (var kind in Enum.GetValues<CompanionGreetingKind>())
        {
            var pool = CompanionGreetingPresets.For(kind);
            Assert.True(pool.Count >= 5, $"{kind} should offer at least five presets");
            Assert.All(pool, item =>
            {
                Assert.Equal(kind, item.Kind);
                Assert.InRange(item.Text.Length, 12, 48);
                Assert.DoesNotContain("{", item.Text);
            });
        }
    }

    [Fact]
    public void GreetingRotationUsesWholePoolBeforeRepeating()
    {
        var clock = new Clock { UtcNow = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero) };
        var rotator = new CompanionGreetingRotator();
        var pool = CompanionGreetingPresets.For(CompanionGreetingKind.Play);
        var spoken = Enumerable.Range(0, pool.Count)
            .Select(index => rotator.Next(CompanionGreetingKind.Play, clock.UtcNow.AddMinutes(index * 3)).Id)
            .ToArray();
        Assert.Equal(pool.Count, spoken.Distinct().Count());
    }

    [Theory]
    [InlineData(6, CompanionGreetingKind.Morning)]
    [InlineData(12, CompanionGreetingKind.Noon)]
    [InlineData(15, CompanionGreetingKind.Afternoon)]
    [InlineData(20, CompanionGreetingKind.Evening)]
    [InlineData(2, CompanionGreetingKind.LateNight)]
    public void DailyMomentFollowsLocalClock(int hour, CompanionGreetingKind expected) =>
        Assert.Equal(expected, CompanionGreetingPresets.DayMoment(hour));

    [Fact]
    public void SceneGreetingsUseDedicatedCharacterVoice()
    {
        Assert.Equal(CompanionGreetingKind.Programming,
            CompanionGreetingPresets.ForScene(Youling.Contracts.Sensing.SceneKind.Programming));
        Assert.Equal(CompanionGreetingKind.Writing,
            CompanionGreetingPresets.ForScene(Youling.Contracts.Sensing.SceneKind.WritingDocument));
        Assert.Equal(CompanionGreetingKind.SolvingAlgorithm,
            CompanionGreetingPresets.ForScene(Youling.Contracts.Sensing.SceneKind.SolvingAlgorithm));
        Assert.Equal(CompanionGreetingKind.FocusedWork,
            CompanionGreetingPresets.ForScene(Youling.Contracts.Sensing.SceneKind.FocusedWork));
        Assert.Null(CompanionGreetingPresets.ForScene(Youling.Contracts.Sensing.SceneKind.WatchingVideo));
    }

    [Fact]
    public void EveryGreetingMomentMapsToAnExistingMatchingAction()
    {
        var covered = new HashSet<CompanionActionId>();
        foreach (var kind in Enum.GetValues<CompanionGreetingKind>())
        {
            var id = CompanionActionRules.ForGreeting(kind);
            Assert.NotEqual(CompanionActionId.None, id);
            Assert.NotNull(CompanionActionPresets.Find(id));
            covered.Add(id);
        }

        Assert.Equal(
            CompanionActionPresets.All.Select(item => item.Id).ToHashSet(),
            covered);
        Assert.Equal(10, covered.Count);
        Assert.Equal(CompanionActionId.HeadphoneDance,
            CompanionActionRules.ForGreeting(CompanionGreetingKind.MusicPlaying));
        Assert.Equal(CompanionActionId.Goodnight,
            CompanionActionRules.ForGreeting(CompanionGreetingKind.LateNight));
        Assert.Equal(CompanionActionId.QuietReading,
            CompanionActionRules.ForGreeting(CompanionGreetingKind.FocusedWork));
    }

    [Theory]
    [InlineData("先别说话。", SpokenAction.Mute)]
    [InlineData("别看我的屏幕", SpokenAction.StopScreen)]
    [InlineData("关闭麦克风", SpokenAction.StopMic)]
    [InlineData("我说他应该先别说话。", SpokenAction.None)]
    [InlineData("暂停一个小时", SpokenAction.PauseHour)]
    [InlineData("恢复刚才的功能", SpokenAction.Resume)]
    [InlineData("安静陪我看", SpokenAction.Watch)]
    [InlineData("一起看这个", SpokenAction.LookNow)]
    [InlineData("鲸鲸，快看这里！", SpokenAction.LookNow)]
    [InlineData("帮我看下这个报错，怎么解决？", SpokenAction.LookNow)]
    [InlineData("你现在看一下我的屏幕", SpokenAction.LookNow)]
    [InlineData("立马看这个画面", SpokenAction.LookNow)]
    [InlineData("你能不能看看我现在的窗口？", SpokenAction.LookNow)]
    [InlineData("看看我在干嘛", SpokenAction.LookNow)]
    [InlineData("看看屏幕上有什么", SpokenAction.LookNow)]
    [InlineData("允许语音看屏。", SpokenAction.ConfirmLook)]
    [InlineData("停止看屏", SpokenAction.StopScreen)]
    [InlineData("等会儿再看这里", SpokenAction.None)]
    [InlineData("他说快看这个画面", SpokenAction.None)]
    [InlineData("看看这个画面但不要上传", SpokenAction.None)]
    [InlineData("帮我盯着下载", SpokenAction.None)]
    [InlineData("看屏功能怎么开", SpokenAction.None)]
    [InlineData("安静一会儿", SpokenAction.QuietBriefly)]
    [InlineData("陪我认真工作", SpokenAction.Focus)]
    public void CommandsRequireExactIntent(string input, SpokenAction expected) =>
        Assert.Equal(expected, SpokenControl.Parse(input));
}
