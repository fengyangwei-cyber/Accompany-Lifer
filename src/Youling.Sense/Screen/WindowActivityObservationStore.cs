using System.Threading.Channels;
using Youling.Contracts.Sensing;

namespace Youling.Sense.Screen;

public interface IWindowActivityObservationSink
{
    void Publish(WindowActivityObservation observation);
}

/// <summary>
/// 只保存最近的结构化窗口观察；默认每项 5 秒过期。没有窗口标题、输入字符、
/// 剪贴板、鼠标轨迹或命令行，不写磁盘和日志。
/// </summary>
public sealed class WindowActivityObservationStore : IWindowActivityObservationSink
{
    private readonly Channel<WindowActivityObservation> _channel =
        Channel.CreateBounded<WindowActivityObservation>(
            new BoundedChannelOptions(32)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = true
            });
    private WindowActivityObservation? _latest;
    private long _published;

    public ChannelReader<WindowActivityObservation> Reader => _channel.Reader;
    public long PublishedCount => Interlocked.Read(ref _published);

    public void Publish(WindowActivityObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        lock (_channel)
        {
            _latest = observation;
        }

        Interlocked.Increment(ref _published);
        _channel.Writer.TryWrite(observation);
    }

    public bool TryGetLatest(DateTimeOffset now, out WindowActivityObservation? observation)
    {
        lock (_channel)
        {
            observation = _latest is not null && _latest.ExpiresAt > now
                ? _latest
                : null;
            return observation is not null;
        }
    }
}
