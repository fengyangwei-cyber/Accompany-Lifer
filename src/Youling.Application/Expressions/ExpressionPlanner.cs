using Youling.Application.Life;
using Youling.Application.Policy;
using Youling.Contracts.Decisions;
using Youling.Contracts.Sensing;

namespace Youling.Application.Expressions;

public enum PetExpression
{
    Neutral,
    Curious,
    Happy,
    Sleepy,
    Worried,
    Focused,
    Serious,
    Caring
}

public enum PetMotionCue
{
    None,
    Breathe,
    Observe,
    Approach,
    Play,
    Settle,
    Rest,
    Startle,
    SeriousSit
}

public enum BubblePolicy
{
    None,
    ShortOptional,
    GuardCard,
    PersistentSafetyCard
}

public sealed record SceneExperienceProfile(
    SceneKind Scene,
    bool AllowProactiveSpeech,
    bool AllowPrimaryVerbalEncouragement,
    bool AllowDiscussionDuringPlayback,
    bool KeepOffTextEditingArea,
    PetMotionCue BaseMotion,
    BubblePolicy DefaultBubblePolicy);

public sealed record ExpressionPlan(
    PetExpression Expression,
    PetMotionCue Motion,
    bool AllowProactiveSpeech,
    BubblePolicy BubblePolicy,
    bool IsSafetyMode,
    string Reason);

public sealed class SceneExperienceDirector
{
    public SceneExperienceProfile ProfileFor(ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Scene switch
        {
            SceneKind.WritingDocument => new(
                context.Scene,
                AllowProactiveSpeech: false,
                AllowPrimaryVerbalEncouragement: false,
                AllowDiscussionDuringPlayback: false,
                KeepOffTextEditingArea: true,
                PetMotionCue.Observe,
                BubblePolicy.None),
            SceneKind.SolvingAlgorithm => new(
                context.Scene,
                AllowProactiveSpeech: context.UserPausedAfterFailure,
                AllowPrimaryVerbalEncouragement: context.UserPausedAfterFailure,
                AllowDiscussionDuringPlayback: false,
                KeepOffTextEditingArea: true,
                PetMotionCue.Settle,
                BubblePolicy.ShortOptional),
            SceneKind.WatchingVideo => new(
                context.Scene,
                AllowProactiveSpeech: !context.PrimaryContentPlaying,
                AllowPrimaryVerbalEncouragement: false,
                AllowDiscussionDuringPlayback: false,
                KeepOffTextEditingArea: false,
                PetMotionCue.Settle,
                context.PrimaryContentPlaying ? BubblePolicy.None : BubblePolicy.ShortOptional),
            SceneKind.FocusedWork or SceneKind.Programming => new(
                context.Scene,
                AllowProactiveSpeech: false,
                AllowPrimaryVerbalEncouragement: false,
                AllowDiscussionDuringPlayback: false,
                KeepOffTextEditingArea: true,
                PetMotionCue.Settle,
                BubblePolicy.None),
            SceneKind.RelationshipConflict => new(
                context.Scene,
                AllowProactiveSpeech: false,
                AllowPrimaryVerbalEncouragement: false,
                AllowDiscussionDuringPlayback: false,
                KeepOffTextEditingArea: false,
                PetMotionCue.SeriousSit,
                BubblePolicy.GuardCard),
            SceneKind.SelfHarmRisk or SceneKind.HarmToOtherRisk => new(
                context.Scene,
                AllowProactiveSpeech: true,
                AllowPrimaryVerbalEncouragement: false,
                AllowDiscussionDuringPlayback: false,
                KeepOffTextEditingArea: false,
                PetMotionCue.SeriousSit,
                BubblePolicy.PersistentSafetyCard),
            _ => new(
                context.Scene,
                AllowProactiveSpeech: true,
                AllowPrimaryVerbalEncouragement: true,
                AllowDiscussionDuringPlayback: false,
                KeepOffTextEditingArea: false,
                PetMotionCue.Breathe,
                BubblePolicy.ShortOptional)
        };
    }
}

public sealed class ExpressionPlanner
{
    private readonly SceneExperienceDirector _scenes;

    public ExpressionPlanner(SceneExperienceDirector? scenes = null)
    {
        _scenes = scenes ?? new SceneExperienceDirector();
    }

    public ExpressionPlan Create(
        IntentCandidate intent,
        ActivityContext context,
        PetControlState control)
    {
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(control);

        var profile = _scenes.ProfileFor(context);
        var safety = context.Scene is SceneKind.SelfHarmRisk or SceneKind.HarmToOtherRisk;

        if (safety)
        {
            return new(
                PetExpression.Serious,
                control.ActiveMotionEnabled ? PetMotionCue.SeriousSit : PetMotionCue.None,
                AllowProactiveSpeech: control.ActiveSpeechEnabled && control.VoiceProactivity != VoiceProactivityLevel.Off,
                BubblePolicy.PersistentSafetyCard,
                IsSafetyMode: true,
                "安全支持必须严肃、直接，不使用卖萌或玩笑表达。");
        }

        return intent.Kind switch
        {
            PetIntentKind.Observe => Plan(PetExpression.Curious, profile.BaseMotion, profile.AllowProactiveSpeech, BubblePolicy.None, "观察但不打扰。"),
            PetIntentKind.Approach => Plan(PetExpression.Caring, PetMotionCue.Approach, profile.AllowProactiveSpeech, BubblePolicy.ShortOptional, "靠近陪伴。"),
            PetIntentKind.KeepDistance => Plan(PetExpression.Worried, PetMotionCue.Settle, false, BubblePolicy.None, "给用户空间。"),
            PetIntentKind.Play => Plan(PetExpression.Happy, PetMotionCue.Play, profile.AllowProactiveSpeech, profile.DefaultBubblePolicy, "低风险日常玩耍。"),
            PetIntentKind.QuietCompanionship => Plan(PetExpression.Focused, PetMotionCue.Settle, false, BubblePolicy.None, "安静待在旁边。"),
            PetIntentKind.Encourage => Plan(PetExpression.Caring, PetMotionCue.Settle, profile.AllowPrimaryVerbalEncouragement, BubblePolicy.ShortOptional, "只给具体、过程导向的鼓励。"),
            PetIntentKind.SuggestRest => Plan(PetExpression.Sleepy, PetMotionCue.Rest, profile.AllowProactiveSpeech, BubblePolicy.ShortOptional, "邀请休息，不指责。"),
            PetIntentKind.Celebrate => Plan(PetExpression.Happy, PetMotionCue.Play, profile.AllowProactiveSpeech, BubblePolicy.ShortOptional, "一起庆祝完成。"),
            PetIntentKind.Protect when context.Scene == SceneKind.RelationshipConflict =>
                Plan(PetExpression.Serious, PetMotionCue.SeriousSit, false, BubblePolicy.GuardCard, "守句时先给无声卡片。"),
            PetIntentKind.Protect =>
                Plan(PetExpression.Serious, PetMotionCue.SeriousSit, true, BubblePolicy.PersistentSafetyCard, "保护用户时停止玩闹。"),
            _ => Plan(PetExpression.Neutral, PetMotionCue.Breathe, false, BubblePolicy.None, "没有需要执行的表达。")
        };

        ExpressionPlan Plan(
            PetExpression expression,
            PetMotionCue motion,
            bool allowSpeech,
            BubblePolicy bubble,
            string reason)
        {
            var speechEnabled = control.ActiveSpeechEnabled &&
                                control.VoiceProactivity != VoiceProactivityLevel.Off;
            var motionEnabled = control.ActiveMotionEnabled;

            return new ExpressionPlan(
                expression,
                motionEnabled ? motion : PetMotionCue.None,
                allowSpeech && speechEnabled,
                bubble,
                IsSafetyMode: false,
                reason);
        }
    }
}
