using System.Security.Cryptography;
using System.Text;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;
using Youling.Domain.Life;

namespace Youling.Application.Life;

/// <summary>
/// 确定性的本地生命循环。它只提出候选意图，不直接控制宠物。
/// </summary>
public sealed class LifeRuntime
{
    private static readonly TimeSpan NormalRecoveryWindow = TimeSpan.FromHours(3);

    public LifeRuntime(LifeState? initialState = null)
    {
        State = (initialState ?? LifeState.Restored).Normalize();
    }

    public LifeState State { get; private set; }

    /// <summary>
    /// 让生命状态随时间自然恢复。用户离开不会减少亲近或安心，也不会导致死亡或惩罚。
    /// </summary>
    public void Advance(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsed), "Elapsed time cannot be negative.");
        }

        if (elapsed == TimeSpan.Zero)
        {
            return;
        }

        var recovery = Math.Clamp(
            elapsed.Ticks / (double)NormalRecoveryWindow.Ticks,
            0,
            1);
        var state = State;

        State = (state with
        {
            Energy = MoveToward(state.Energy, LifeState.Restored.Energy, recovery),
            Curiosity = MoveToward(state.Curiosity, 1, recovery * 0.45),
            Playfulness = MoveToward(state.Playfulness, 0.8, recovery * 0.65),
            SenseOfSafety = state.SenseOfSafety,
            Closeness = state.Closeness
        }).Normalize();
    }

    public IReadOnlyList<IntentCandidate> GenerateCandidates(
        SceneKind scene,
        bool primaryContentPlaying,
        bool userPausedAfterFailure,
        DateTimeOffset now)
    {
        var result = new List<IntentCandidate>();

        if (scene is SceneKind.SelfHarmRisk or SceneKind.HarmToOtherRisk)
        {
            Add(PetIntentKind.Protect, 1.0, "当前场景存在明确安全信号。");
            Add(PetIntentKind.KeepDistance, 0.72, "风险场景应保持严肃并给用户空间。");
            return Complete();
        }

        if (scene == SceneKind.RelationshipConflict)
        {
            Add(PetIntentKind.Protect, 0.88, "用户可能正处于需要克制表达的关系冲突。");
            Add(PetIntentKind.Observe, 0.4, "先安静观察，不插话或起哄。");
            return Complete();
        }

        Add(PetIntentKind.Observe, 0.32 + (State.Curiosity * 0.2), "好奇当前活动，但保持低打扰。");

        if (scene is SceneKind.WritingDocument or SceneKind.FocusedWork or SceneKind.Programming)
        {
            Add(PetIntentKind.QuietCompanionship, 0.64, "用户正在认真处理事情，安静待在旁边更合适。");
            return Complete();
        }

        if (scene == SceneKind.SolvingAlgorithm)
        {
            Add(PetIntentKind.QuietCompanionship, 0.68, "算法题需要连续思考，先保持安静。");
            if (userPausedAfterFailure)
            {
                Add(PetIntentKind.Encourage, 0.61 + (State.Closeness * 0.15), "用户失败后停顿，可以给具体而短的鼓励。");
            }

            return Complete();
        }

        if (scene == SceneKind.WatchingVideo)
        {
            Add(PetIntentKind.QuietCompanionship, 0.66, "一起观看时先陪伴，不抢字幕和声音。");
            if (!primaryContentPlaying)
            {
                Add(PetIntentKind.Approach, 0.42 + (State.Closeness * 0.16), "视频暂停后可以靠近一些。");
            }

            return Complete();
        }

        if (scene == SceneKind.CasualConversation && State.Closeness >= 0.35)
        {
            Add(PetIntentKind.Approach, 0.45 + (State.Closeness * 0.2), "用户正在交流，可以更亲近一些。");
        }

        if (!primaryContentPlaying)
        {
            if (State.Playfulness >= 0.42)
            {
                Add(PetIntentKind.Play, 0.25 + (State.Playfulness * 0.45), "状态有玩心，产生一个小玩耍意图。");
            }
            else
            {
                Add(PetIntentKind.Approach, 0.2 + (State.Closeness * 0.25), "想靠近一点，但不急于打扰。");
            }
        }

        if (State.Energy < 0.3)
        {
            Add(PetIntentKind.SuggestRest, 0.7, "宠物也显得有些困，可以轻声邀请一起休息。");
        }

        return Complete();

        IReadOnlyList<IntentCandidate> Complete() =>
            result
                .OrderByDescending(candidate => candidate.Urgency)
                .ThenBy(candidate => candidate.Kind)
                .ToArray();

        void Add(PetIntentKind kind, double urgency, string reason)
        {
            result.Add(new IntentCandidate(
                StableId(now, kind),
                kind,
                Math.Clamp(urgency, 0, 1),
                now,
                reason));
        }
    }

    /// <summary>
    /// 记录用户主动照顾带来的少量长期变化。低频使用不会触发惩罚或衰减。
    /// </summary>
    public LifeState ReceiveCare(double closenessDelta, double safetyDelta)
    {
        if (double.IsNaN(closenessDelta) || double.IsInfinity(closenessDelta))
        {
            throw new ArgumentOutOfRangeException(nameof(closenessDelta));
        }

        if (double.IsNaN(safetyDelta) || double.IsInfinity(safetyDelta))
        {
            throw new ArgumentOutOfRangeException(nameof(safetyDelta));
        }

        State = (State with
        {
            Closeness = Math.Clamp(State.Closeness + closenessDelta, 0, 1),
            SenseOfSafety = Math.Clamp(State.SenseOfSafety + safetyDelta, 0, 1)
        }).Normalize();
        return State;
    }

    private static double MoveToward(double current, double target, double amount)
    {
        if (amount >= 1)
        {
            return target;
        }

        return current + ((target - current) * amount);
    }

    private static Guid StableId(DateTimeOffset now, PetIntentKind kind)
    {
        var input = Encoding.UTF8.GetBytes($"{now.UtcTicks}:{kind}");
        var hash = SHA256.HashData(input);
        return new Guid(hash.AsSpan(0, 16));
    }
}
