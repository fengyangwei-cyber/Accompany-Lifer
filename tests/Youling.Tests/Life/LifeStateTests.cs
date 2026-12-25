using Youling.Domain.Life;

namespace Youling.Tests.Life;

public sealed class LifeStateTests
{
    [Fact]
    public void Normalize_ClampsEveryContinuousState()
    {
        var state = new LifeState(-2, 3, 0.4, -0.1, 1.5);

        var normalized = state.Normalize();

        Assert.Equal(0, normalized.Energy);
        Assert.Equal(1, normalized.Curiosity);
        Assert.Equal(0.4, normalized.Playfulness);
        Assert.Equal(0, normalized.SenseOfSafety);
        Assert.Equal(1, normalized.Closeness);
    }

    [Fact]
    public void RestoredState_IsAlreadyWithinBounds()
    {
        var restored = LifeState.Restored;

        Assert.Equal(restored, restored.Normalize());
    }
}

