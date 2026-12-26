using Youling.Application.Life;
using Youling.Contracts.Sensing;
using System.Text;
using System.Text.Json;

namespace Youling.Tests.Life;

public sealed class CompanionActivityMemoryTests
{
    [Fact]
    public void RecentActivity_IsAvailableToTheNextChatEvenWhenPetStayedSilent()
    {
        var memory = new CompanionActivityMemory();
        var now = DateTimeOffset.Now;

        var result = memory.Record(SceneKind.Programming,
            "正在调试订单页的提交校验，已经定位到第二个分支", "", now);
        var prompt = memory.BuildPrompt("你刚才不是看到我在编程吗？", now.AddMinutes(3));

        Assert.Equal(CompanionActivityRecordResult.Added, result);
        Assert.Contains("近期共同经历", prompt);
        Assert.Contains("编程", prompt);
        Assert.Contains("正在调试订单页的提交校验", prompt);
        Assert.Contains("安静陪着", prompt);
    }

    [Fact]
    public void DuplicateAndSensitiveObservations_AreBoundedAndNeverRemembered()
    {
        var memory = new CompanionActivityMemory();
        var now = DateTimeOffset.Now;
        Assert.Equal(CompanionActivityRecordResult.Added,
            memory.Record(SceneKind.Programming, "正在编写桌面陪伴界面", "", now));
        Assert.Equal(CompanionActivityRecordResult.Refreshed,
            memory.Record(SceneKind.Programming, "正在编写桌面陪伴界面", "这一页快收尾了。", now.AddMinutes(4)));
        Assert.Equal(CompanionActivityRecordResult.Rejected,
            memory.Record(SceneKind.Programming, "看到密码是 secret-123456", "", now.AddMinutes(5)));

        Assert.Equal(1, memory.Count);
        var prompt = memory.BuildPrompt("现在呢", now.AddMinutes(6));
        Assert.Contains("这一页快收尾了", prompt);
        Assert.DoesNotContain("secret", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ActivityMemory_PersistsSummariesWithoutScreenshotsAndExpires()
    {
        var store = new MemoryStore();
        var now = DateTimeOffset.Now;
        var first = new CompanionActivityMemory(store);
        first.Record(SceneKind.WatchingVideo, "正在看一段两人争论方案的片段", "这次先不猜后面的剧情。", now);

        var loaded = new CompanionActivityMemory(store);
        var persisted = Encoding.UTF8.GetString(store.Data!);
        var snapshot = JsonSerializer.Deserialize<CompanionActivitySnapshot>(store.Data!);
        Assert.Contains("正在看一段两人争论方案", loaded.BuildPrompt("刚才演到哪里了", now.AddMinutes(2)));
        Assert.Contains(snapshot!.Entries, entry => entry.Summary == "正在看一段两人争论方案的片段");
        Assert.DoesNotContain("image", persisted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("screenshot", persisted, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("", loaded.BuildPrompt("刚才在干嘛", now.AddHours(25)));
        Assert.Equal(0, loaded.Count);
    }

    private sealed class MemoryStore : ICompanionActivityStore
    {
        public byte[]? Data { get; private set; }
        public byte[]? Load() => Data?.ToArray();
        public void Save(byte[] data) => Data = data.ToArray();
        public void Clear() => Data = null;
    }
}
