using Youling.Renderer.HitTesting;

namespace Youling.Tests.Renderer;

public sealed class AlphaHitRegionTests
{
    [Fact]
    public void IsHit_UsesThresholdAndExcludesRightBottomOuterEdge()
    {
        var region = new AlphaHitRegion([0, 15, 16, 255], width: 2, height: 2, minimumAlpha: 16);

        Assert.False(region.IsHit(0.1, 0.1));
        Assert.False(region.IsHit(0.9, 0.1));
        Assert.True(region.IsHit(0.1, 0.9));
        Assert.True(region.IsHit(0.9, 0.9));
        Assert.False(region.IsHit(1, 0.5));
        Assert.False(region.IsHit(double.NaN, 0.5));
    }

    [Fact]
    public void Constructor_RejectsMismatchedBuffer()
    {
        Assert.Throws<ArgumentException>(() => new AlphaHitRegion(new byte[3], 2, 2));
    }

    [Fact]
    public void EllipseMask_HitsCenterAndTransparentCorners()
    {
        var mask = RasterMasks.CreateEllipse(128, 128);
        var region = new AlphaHitRegion(mask, 128, 128);

        Assert.True(region.IsHit(0.5, 0.5));
        Assert.False(region.IsHit(0.05, 0.05));
        Assert.False(region.IsHit(0.95, 0.95));
        Assert.Contains(mask, value => value == byte.MaxValue);
        Assert.Contains(mask, value => value == byte.MinValue);
    }
}

