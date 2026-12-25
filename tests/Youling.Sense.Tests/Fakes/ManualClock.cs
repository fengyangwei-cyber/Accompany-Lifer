using Youling.Sense.Capture;

namespace Youling.Sense.Tests.Fakes;

internal sealed class ManualClock(DateTimeOffset utcNow) : ISenseClock
{
    public DateTimeOffset UtcNow { get; private set; } = utcNow;

    public void Advance(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        UtcNow += duration;
    }
}
