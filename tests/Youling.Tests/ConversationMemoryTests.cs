using System.Text;
using Youling.Application.Expressions;
using Youling.Application.Memory;
using Youling.Domain.Memory;

namespace Youling.Tests;

public class ConversationMemoryTests
{
    [Fact]
    public void ReasonForStayingAwakeSurvivesBeyondRecentVerbatimWindow()
    {
        var context = new ConversationContextManager();
        context.RecordTurn("我这么晚没睡是在开发一个桌面陪伴应用", "原来你在忙开发，我陪着你。");
        for (var index = 1; index <= 10; index++)
            context.RecordTurn($"我们继续聊第 {index} 件小事", "好呀。");

        var prepared = context.Prepare("你困不困？");

        Assert.InRange(context.RecentTurnCount, 1, ConversationContextManager.MaximumRecentTurns);
        Assert.Contains("这么晚没睡是在开发", prepared.Prompt);
        Assert.Contains("你困不困", prepared.Prompt);
    }

    [Fact]
    public void ContextCostIsBoundedWhenConversationAndAnswersGrow()
    {
        var context = new ConversationContextManager();
        for (var index = 0; index < 300; index++)
            context.RecordTurn($"我第 {index} 次说明我的项目进度，最近一直在调整界面和记忆。",
                new string('答', 2_000));

        var prepared = context.Prepare("继续说说我的项目");

        Assert.Equal(ConversationContextManager.MaximumRecentTurns, context.RecentTurnCount);
        Assert.InRange(context.RecallNoteCount, 1, ConversationContextManager.MaximumRecallNotes);
        Assert.True(prepared.ContextCharacters <= ConversationContextManager.MaximumRecentCharacters
            + ConversationContextManager.MaximumReferenceCharacters + 100,
            $"实际上下文 {prepared.ContextCharacters} 字超过固定预算。");
    }

    [Fact]
    public void EncryptedStoreContractRestoresWorkingMemoryAndClearRemovesIt()
    {
        var store = new MemoryStore();
        var first = new ConversationContextManager(store);
        first.RecordTurn("我的项目叫有灵，是一款桌面陪伴应用", "记住了。");
        first.RecordTurn("我喜欢薄荷绿", "薄荷绿很清爽。");

        var reopened = new ConversationContextManager(store);
        Assert.Equal(2, reopened.RecentTurnCount);
        Assert.Equal(2, reopened.RecallNoteCount);
        var prepared = reopened.Prepare("还记得我的项目吗");
        Assert.Contains("桌面陪伴应用", string.Join(" ", prepared.Messages.Select(message => message.Text)));

        reopened.Clear();
        var cleared = new ConversationContextManager(store);
        Assert.Equal(0, cleared.RecentTurnCount);
        Assert.DoesNotContain("桌面陪伴应用", cleared.Prepare("还记得吗").Prompt);
        Assert.DoesNotContain("secret-123456", Encoding.UTF8.GetString(store.Bytes ?? []));
        Assert.DoesNotContain("6222021234567890", Encoding.UTF8.GetString(store.Bytes ?? []));
    }

    [Fact]
    public void PasswordsAndLongNumbersAreNeverWrittenToContextStore()
    {
        var store = new MemoryStore();
        var context = new ConversationContextManager(store);
        context.RecordTurn("我的密码是 secret-123456", "不要发给我密码。");
        context.RecordTurn("我的银行卡号是 6222021234567890", "这类号码不用告诉我。");

        var reopened = new ConversationContextManager(store);
        Assert.DoesNotContain("secret-123456", reopened.Prepare("我的密码呢").Prompt);
        Assert.DoesNotContain("6222021234567890", reopened.Prepare("卡号呢").Prompt);
    }

    [Fact]
    public void LongTermMemorySelectionUsesRelevantOrdinaryMemoriesOnly()
    {
        var now = DateTimeOffset.UtcNow;
        var relevant = Record("深夜工作", "用户说这么晚没睡是在开发应用", MemorySensitivity.Ordinary, now);
        var sensitive = Record("健康情况", "用户正在开发时提到自己的身体隐私", MemorySensitivity.Sensitive, now);
        var unrelated = Record("喜欢的颜色", "薄荷绿", MemorySensitivity.Ordinary, now);

        var selected = MemoryPromptSelector.Select([relevant, sensitive, unrelated], "我的开发进度怎么样");

        var single = Assert.Single(selected);
        Assert.StartsWith("深夜工作", single);
    }

    [Fact]
    public void RelevantOldMemoryIsFoundBeyondNewestFortyEightRows()
    {
        var now = DateTimeOffset.UtcNow;
        var old = Record("桌面应用开发原因", "用户说这么晚没睡是在开发桌面陪伴应用",
            MemorySensitivity.Ordinary, now.AddDays(-90));
        var recent = Enumerable.Range(0, 60).Select(index => Record($"日常记录{index}",
            $"这只是第 {index} 条与颜色天气有关的小事", MemorySensitivity.Ordinary, now.AddMinutes(-index)));

        var selected = MemoryPromptSelector.Select(recent.Append(old), "我的桌面应用开发进度怎么样");

        var found = Assert.Single(selected);
        Assert.StartsWith("桌面应用开发原因", found);
    }

    private static MemoryRecord Record(string title, string content, MemorySensitivity sensitivity,
        DateTimeOffset now) => new(Guid.NewGuid(), Guid.NewGuid(), MemoryKind.Preference, title, content,
            MemorySourceKind.ExplicitUserText, null, now, null, false, sensitivity);

    private sealed class MemoryStore : IConversationContextStore
    {
        public byte[]? Bytes { get; private set; }
        public byte[]? Load() => Bytes is null ? null : (byte[])Bytes.Clone();
        public void Save(byte[] data) => Bytes = (byte[])data.Clone();
        public void Clear() => Bytes = null;
    }
}
