namespace Youling.Domain.Life;

/// <summary>
/// 宠物的连续内部状态。它是行为输入，不在界面显示成好感度数值。
/// </summary>
public sealed record LifeState(
    double Energy,
    double Curiosity,
    double Playfulness,
    double SenseOfSafety,
    double Closeness)
{
    public static LifeState Restored { get; } = new(0.65, 0.55, 0.45, 0.7, 0.4);

    public LifeState Normalize() =>
        this with
        {
            Energy = Math.Clamp(Energy, 0, 1),
            Curiosity = Math.Clamp(Curiosity, 0, 1),
            Playfulness = Math.Clamp(Playfulness, 0, 1),
            SenseOfSafety = Math.Clamp(SenseOfSafety, 0, 1),
            Closeness = Math.Clamp(Closeness, 0, 1)
        };
}

