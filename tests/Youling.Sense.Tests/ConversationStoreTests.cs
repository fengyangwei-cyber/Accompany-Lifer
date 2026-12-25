using System.Text;
using Youling.Infrastructure.Windows.Cloud;

namespace Youling.Sense.Tests;

public class ConversationStoreTests
{
    [Fact]
    public void DpapiStoreEncryptsRoundTripsAndClears()
    {
        var directory = Path.Combine(Path.GetTempPath(), "YoulingTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "context.dpapi");
        var store = new DpapiConversationContextStore(path, () => true);
        var clear = Encoding.UTF8.GetBytes("我这么晚没睡是在开发");

        store.Save(clear);

        var encrypted = File.ReadAllBytes(path);
        Assert.NotEqual(clear, encrypted);
        Assert.DoesNotContain("这么晚没睡", Encoding.UTF8.GetString(encrypted));
        Assert.Equal(clear, store.Load());
        store.Clear();
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void DisabledMemoryNeitherWritesNorLoads()
    {
        var path = Path.Combine(Path.GetTempPath(), "YoulingTests", Guid.NewGuid().ToString("N"), "context.dpapi");
        var store = new DpapiConversationContextStore(path, () => false);
        store.Save([1, 2, 3]);
        Assert.Null(store.Load());
        Assert.False(File.Exists(path));
    }
}
