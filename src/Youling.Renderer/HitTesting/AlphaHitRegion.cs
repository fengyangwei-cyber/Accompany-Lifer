namespace Youling.Renderer.HitTesting;

/// <summary>
/// 依据预乘/非预乘无关的 Alpha 通道判断桌宠命中区域。
/// </summary>
public sealed class AlphaHitRegion
{
    private readonly byte[] _alpha;
    private readonly byte _minimumAlpha;

    public AlphaHitRegion(byte[] alpha, int width, int height, byte minimumAlpha = 16)
    {
        ArgumentNullException.ThrowIfNull(alpha);

        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        if (alpha.Length != checked(width * height))
        {
            throw new ArgumentException("Alpha length must equal width multiplied by height.", nameof(alpha));
        }

        _alpha = alpha;
        Width = width;
        Height = height;
        _minimumAlpha = minimumAlpha;
    }

    public int Width { get; }

    public int Height { get; }

    public bool IsHit(double normalizedX, double normalizedY)
    {
        if (double.IsNaN(normalizedX) ||
            double.IsNaN(normalizedY) ||
            normalizedX < 0 ||
            normalizedY < 0 ||
            normalizedX >= 1 ||
            normalizedY >= 1)
        {
            return false;
        }

        var x = Math.Min(Width - 1, (int)(normalizedX * Width));
        var y = Math.Min(Height - 1, (int)(normalizedY * Height));
        return _alpha[(y * Width) + x] >= _minimumAlpha;
    }
}

