namespace Youling.Renderer.HitTesting;

public static class RasterMasks
{
    /// <summary>
    /// 生成用于透明窗口尖刺的椭圆形 Alpha 掩码。后续可替换为真实动作帧的 Alpha。
    /// </summary>
    public static byte[] CreateEllipse(int width, int height)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        var alpha = new byte[checked(width * height)];
        for (var y = 0; y < height; y++)
        {
            var normalizedY = ((y + 0.5) / height) - 0.5;
            for (var x = 0; x < width; x++)
            {
                var normalizedX = ((x + 0.5) / width) - 0.5;
                var distance = (normalizedX * normalizedX) + (normalizedY * normalizedY);
                alpha[(y * width) + x] = distance <= 0.2 ? byte.MaxValue : byte.MinValue;
            }
        }

        return alpha;
    }
}

