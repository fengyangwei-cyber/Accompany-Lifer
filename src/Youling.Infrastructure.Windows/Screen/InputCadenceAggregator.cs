namespace Youling.Infrastructure.Windows.Screen;

/// <summary>
/// 只比较 Windows 最后一次输入 tick 是否改变，输出单位时间聚合次数。
/// 不区分键盘/鼠标，不保存设备、按键、坐标、轨迹或内容。
/// </summary>
public sealed class InputCadenceAggregator(TimeSpan observationWindow)
{
    private readonly TimeSpan _observationWindow = observationWindow > TimeSpan.Zero
        ? observationWindow
        : throw new ArgumentOutOfRangeException(nameof(observationWindow));
    private uint? _previousTick;
    private int _bursts;

    public void Observe(uint lastInputTick)
    {
        if (lastInputTick != 0
            && _previousTick is { } previous
            && previous != lastInputTick)
        {
            _bursts++;
        }

        if (lastInputTick != 0)
        {
            _previousTick = lastInputTick;
        }
    }

    public double ConsumeBurstsPerSecond()
    {
        var rate = _bursts / _observationWindow.TotalSeconds;
        _bursts = 0;
        return rate;
    }

    public void Reset()
    {
        _previousTick = null;
        _bursts = 0;
    }
}
