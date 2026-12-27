using Youling.Application.Memory;
using Youling.Domain.Memory;
using Youling.Infrastructure.Local.Memory;

namespace Youling.Tests.Memory;

public sealed class CompanionMemoryServiceTests : IDisposable
{
    private static readonly Guid PetId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "youling-memory-tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExplicitMemory_RoundTripsThroughSqliteAndPromptContext()
    {
        var service = await CreateServiceAsync();

        var memory = await service.RememberExplicitlyAsync(
            PetId,
            MemoryKind.Preference,
            "蓝色的布让我安心",
            "用户说蓝色的小布会让它安静下来。",
            "manual-note",
            expiresAt: null,
            MemorySensitivity.Ordinary,
            Now);
        var context = await service.BuildPromptContextAsync(PetId, Now.AddMinutes(1));

        Assert.Single(context);
        Assert.Equal(memory.Id, context[0].Id);
        Assert.Equal("蓝色的布让我安心", context[0].Title);
    }

    [Fact]
    public async Task InteractionMemory_IsCreatedNaturally_Deduplicated_AndIncludedInDiary()
    {
        var service = await CreateServiceAsync();
        var first = await service.RememberInteractionAsync(PetId,
            "我这么晚没睡是在开发一个桌面陪伴应用", Now);
        var duplicate = await service.RememberInteractionAsync(PetId,
            "我这么晚没睡是在开发一个桌面陪伴应用！", Now.AddMinutes(1));
        var sensitive = await service.RememberInteractionAsync(PetId, "我的密码是 secret-123456", Now);

        Assert.NotNull(first);
        Assert.Equal(first!.Id, duplicate!.Id);
        Assert.Null(sensitive);
        Assert.Equal(MemorySourceKind.ConversationInteraction, first.SourceKind);
        Assert.Equal("我这么晚没睡是在开发一个桌面陪伴应用", first.Content);
        Assert.StartsWith("我这么晚没睡", first.Title);

        var preview = await service.PreviewDiaryAsync(PetId, Now.AddHours(-1), Now.AddHours(1), Now.AddHours(2));
        Assert.Contains("听你说过：我这么晚没睡是在开发一个桌面陪伴应用", preview.Body);
        Assert.DoesNotContain("密码", preview.Body);
    }

    [Fact]
    public async Task SharedExperience_RemembersGamesAndTheatreWithoutKeywordFiltering()
    {
        var service = await CreateServiceAsync();
        var game = await service.RememberSharedExperienceAsync(
            PetId, "和鲸鲸下五子棋 · 第 2 回合",
            "我下黑棋 H8，鲸鲸下白棋 I9。鲸鲸说：“这步棋有点东西。”",
            "game:gomoku", Now);
        var theater = await service.RememberSharedExperienceAsync(
            PetId, "鲸鲸的小剧场 · 晚安，收灯啦",
            "鲸鲸抱着月亮说：“灯光调暗，把今天轻轻收好。”",
            "theater:goodnight", Now.AddMinutes(1));
        var privateMoment = await service.RememberSharedExperienceAsync(
            PetId, "私密互动", "我的密码是 secret-123456", "private", Now.AddMinutes(2));

        var all = await service.ListForUserAsync(PetId);
        Assert.Contains(all, item => item.Id == game.Id &&
            item.SourceKind == MemorySourceKind.SharedActivity);
        Assert.Contains(all, item => item.Id == theater.Id && item.Content.Contains("抱着月亮"));
        Assert.Equal("一次涉及隐私或凭据的交流，具体内容没有写入记忆。", privateMoment.Content);
        Assert.DoesNotContain("secret", privateMoment.Content);
        var context = await service.BuildPromptContextAsync(PetId, Now.AddMinutes(3));
        Assert.Contains(context, item => item.Id == game.Id);
        Assert.Contains(context, item => item.Id == theater.Id);
    }

    [Fact]
    public async Task ObservedActivity_BecomesAThrottledSharedEventAndDiarySource()
    {
        var service = await CreateServiceAsync();

        var first = await service.RememberObservedActivityAsync(
            PetId, "编程", "正在调试登录验证功能", Now);
        var repeated = await service.RememberObservedActivityAsync(
            PetId, "编程", "正在定位登录按钮的校验问题", Now.AddMinutes(5));
        var sensitive = await service.RememberObservedActivityAsync(
            PetId, "编程", "看到我的银行卡号 6222021234567890", Now.AddMinutes(6));

        Assert.NotNull(first);
        Assert.Equal(first!.Id, repeated!.Id);
        Assert.Null(sensitive);
        Assert.Equal(MemorySourceKind.CompanionObservation, first.SourceKind);
        Assert.Equal(Now.AddHours(24), first.ExpiresAt);
        Assert.StartsWith("编程 · ", first.Title);
        var preview = await service.PreviewDiaryAsync(
            PetId, Now.AddHours(-1), Now.AddHours(1), Now.AddMinutes(10));
        Assert.Contains("陪你时看到：正在调试登录验证功能", preview.Body);
    }

    [Fact]
    public async Task DisabledMention_RemainsVisibleInStorageButNeverEntersPrompt()
    {
        var service = await CreateServiceAsync();
        var store = Store();
        await StoreServiceWith(store).InitializeAsync();
        var memory = await StoreServiceWith(store).RememberExplicitlyAsync(
            PetId,
            MemoryKind.Relationship,
            "昵称",
            "用户希望被叫作小满。",
            null,
            null,
            MemorySensitivity.Ordinary,
            Now);
        var serviceWithSameStore = StoreServiceWith(store);

        var updated = await serviceWithSameStore.SetMentionEnabledAsync(memory.Id, false);

        Assert.NotNull(updated);
        Assert.True(updated.MentionDisabled);
        Assert.Empty(await serviceWithSameStore.BuildPromptContextAsync(PetId, Now));
        Assert.Single(await store.ListMemoriesAsync(PetId, includeMentionDisabled: true, CancellationToken.None));
        _ = service;
    }

    [Fact]
    public async Task Proposal_OnlyBecomesMemoryAfterExplicitAcceptance()
    {
        var service = await CreateServiceAsync();
        var proposal = new MemoryProposal(
            PetId,
            MemoryKind.ComfortWords,
            "慢慢来，我在呢",
            "用户教过这句话，希望疲惫时也被这样安慰。",
            "conversation-42",
            Now);
        Assert.Empty(await service.BuildPromptContextAsync(PetId, Now));

        var memory = await service.AcceptProposalAsync(proposal, null, Now.AddSeconds(1));

        Assert.Equal(MemorySourceKind.UserApprovedProposal, memory.SourceKind);
        Assert.Single(await service.BuildPromptContextAsync(PetId, Now.AddSeconds(2)));
    }

    [Fact]
    public async Task ExpiredMemory_IsExcludedFromPromptButDeletionStillAvailable()
    {
        var service = await CreateServiceAsync();
        var memory = await service.RememberExplicitlyAsync(
            PetId,
            MemoryKind.SharedEvent,
            "临时约定",
            "今天一起完成一道题。",
            null,
            Now.AddHours(1),
            MemorySensitivity.Ordinary,
            Now);

        Assert.Single(await service.BuildPromptContextAsync(PetId, Now.AddMinutes(30)));
        Assert.Empty(await service.BuildPromptContextAsync(PetId, Now.AddHours(2)));
        Assert.True(await service.ForgetAsync(memory.Id));
    }

    [Fact]
    public async Task Memento_IsBehavioralRatherThanStaticBadge()
    {
        var service = await CreateServiceAsync();
        var memory = await service.RememberExplicitlyAsync(
            PetId,
            MemoryKind.AlgorithmGrowth,
            "一起解决空数组",
            "用户自己处理了空数组边界。",
            null,
            null,
            MemorySensitivity.Ordinary,
            Now);

        var memento = await service.CreateMementoAsync(memory, Now.AddMinutes(1));

        Assert.Equal(MementoKind.Star, memento.Kind);
        Assert.Equal(MementoBehaviorType.PlayWith, memento.Behavior.Type);
        Assert.Equal("roll-star", memento.Behavior.Value);
    }

    [Fact]
    public async Task DeletingSourceMemory_CascadesMementoAndWithdrawsDiary()
    {
        var service = await CreateServiceAsync();
        var memory = await service.RememberExplicitlyAsync(
            PetId,
            MemoryKind.UnspokenSentence,
            "没发出去的半句话",
            "我先停一下，等准备好再说。",
            null,
            null,
            MemorySensitivity.Sensitive,
            Now);
        await service.CreateMementoAsync(memory, Now.AddMinutes(1));
        var preview = await service.PreviewDiaryAsync(
            PetId,
            Now.AddHours(-1),
            Now.AddHours(1),
            Now.AddMinutes(2));
        Assert.Single(preview.Sources);
        await service.SaveDiaryAsync(preview, userEditedBody: null, Now.AddMinutes(3));
        Assert.Single(await service.ListMementosAsync(PetId));
        Assert.Single(await service.ListDiariesAsync(PetId));

        var deleted = await service.ForgetAsync(memory.Id);

        Assert.True(deleted);
        Assert.Empty(await service.ListMementosAsync(PetId));
        Assert.Empty(await service.ListDiariesAsync(PetId));
        Assert.Null(await StoreServiceWith(Store()).UpdateContentAsync(memory.Id, "x", "y", Now));
    }

    [Fact]
    public async Task DiaryPreview_DisclosesSourcesAndSupportsUserEditedText()
    {
        var service = await CreateServiceAsync();
        await service.RememberExplicitlyAsync(
            PetId,
            MemoryKind.SharedEvent,
            "一起听歌",
            "没有完成任务，只是一起听了很久音乐。",
            null,
            null,
            MemorySensitivity.Ordinary,
            Now);

        var preview = await service.PreviewDiaryAsync(
            PetId,
            Now.AddHours(-1),
            Now.AddHours(1),
            Now.AddMinutes(1));
        var entry = await service.SaveDiaryAsync(preview, "这是我自己改过的一句话。", Now.AddMinutes(2));

        Assert.Single(preview.Sources);
        Assert.Contains("没有完成任务，只是一起听了很久音乐", preview.Body);
        Assert.DoesNotContain("“一起听歌”", preview.Body);
        Assert.True(entry.IsUserEdited);
        Assert.Equal("这是我自己改过的一句话。", entry.Body);
        Assert.Single(await service.ListDiariesAsync(PetId));
        Assert.True(await service.DeleteDiaryAsync(entry.Id));
    }

    [Fact]
    public async Task QuietDayDiary_DoesNotInventProductivityOrDiagnosis()
    {
        var service = await CreateServiceAsync();

        var preview = await service.PreviewDiaryAsync(
            PetId,
            Now.Date,
            Now.Date.AddDays(1),
            Now);

        Assert.Empty(preview.Sources);
        Assert.Contains("没有要求今天一定要发生什么", preview.Body);
        Assert.DoesNotContain("效率", preview.Body);
        Assert.DoesNotContain("诊断", preview.Body);
    }

    [Fact]
    public async Task MemoryPocket_FindsOnlySavedReferencesAndAllowsDeletion()
    {
        var store = Store();
        var memories = StoreServiceWith(store);
        await memories.InitializeAsync();
        var pocket = new MemoryPocketService(store);
        var note = await pocket.PutAsync(
            PetId,
            MemoryPocketKind.Text,
            "周末想看的书",
            "《献给阿尔吉侬的花束》",
            Now);
        await pocket.PutAsync(
            PetId,
            MemoryPocketKind.FileReference,
            "方案草稿",
            @"C:\notes\plan.md",
            Now.AddMinutes(1));

        var matches = await pocket.FindAsync(PetId, "阿尔吉侬");

        Assert.Single(matches);
        Assert.Equal(note.Id, matches[0].Id);
        Assert.Equal(2, (await pocket.ListAsync(PetId)).Count);
        Assert.True(await pocket.RemoveAsync(note.Id));
        Assert.Single(await pocket.ListAsync(PetId));
    }

    [Fact]
    public async Task EarlierGamesAndVerifiedFilesSurviveRestartAndUnrelatedChat()
    {
        var service = await CreateServiceAsync();
        await service.RememberSharedExperienceAsync(PetId, "和鲸鲸下五子棋 · 第 1 回合",
            "我下黑棋 H8，鲸鲸下白棋 I8。", "game:gomoku", Now);
        await service.RememberSharedExperienceAsync(PetId, "和鲸鲸下五子棋 · 我赢了",
            "黑棋连成五子。", "game:gomoku", Now.AddSeconds(1));
        await service.RememberSharedExperienceAsync(PetId, "和鲸鲸一起完成文档",
            @"已回读确认《心愿.txt》，保存位置：%USERPROFILE%\Desktop\心愿.txt", "create-document", Now.AddSeconds(2));
        for (int i = 0; i < 26; i++)
            await service.RememberSharedExperienceAsync(PetId, "聊天", "今天没有再下五子棋。", "chat", Now.AddMinutes(i + 1));

        var reopened = await CreateServiceAsync();
        var records = await reopened.ListForUserAsync(PetId);
        var later = Now.AddHours(1);
        var game = SharedExperienceRecall.Answer(records, "还记得我们下过五子棋吗？", later);
        Assert.Contains("你赢了", game);
        Assert.Contains("H8", game);
        Assert.Contains("你赢了", SharedExperienceRecall.Answer(records, "上次谁赢了？", later));
        Assert.Contains("心愿.txt", SharedExperienceRecall.Answer(records, "我们刚才创建了什么文件？", later));
        Assert.Null(SharedExperienceRecall.Answer(records, "还记得别的文件.txt吗？", later));
        Assert.Null(SharedExperienceRecall.Answer(records, "昨天我们下过棋吗", later));
        Assert.Null(SharedExperienceRecall.Answer(records, "陪我下五子棋", later));
        Assert.Null(SharedExperienceRecall.Answer(records.Select(m => m with { MentionDisabled = true }), "谁赢了", later));
        Assert.Null(SharedExperienceRecall.Answer(records.Select(m => m with { ExpiresAt = Now }), "谁赢了", later));
        Assert.Null(SharedExperienceRecall.Answer(records.Select(m => m with { Sensitivity = MemorySensitivity.Sensitive }), "谁赢了", later));
        await reopened.RememberSharedExperienceAsync(PetId, "和鲸鲸下五子棋 · 开局", "刚摆好棋盘。", "game:gomoku", later);
        var updated = await reopened.ListForUserAsync(PetId);
        Assert.Contains("还不知道结果", SharedExperienceRecall.Answer(updated, "我们下棋谁赢了", later));
    }

    private async Task<CompanionMemoryService> CreateServiceAsync()
    {
        var service = StoreServiceWith(Store());
        await service.InitializeAsync();
        return service;
    }

    private SqliteMemoryStore Store() =>
        new(Path.Combine(_directory, "memories.db"));

    private static CompanionMemoryService StoreServiceWith(SqliteMemoryStore store) => new(store);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
