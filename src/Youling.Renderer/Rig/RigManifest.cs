namespace Youling.Renderer.Rig;

public sealed record RigTransform(
    float X,
    float Y,
    float ScaleX,
    float ScaleY,
    float RotationDegrees,
    float Alpha = 1)
{
    public static RigTransform Identity { get; } = new(0, 0, 1, 1, 0, 1);
}

public sealed record RigBone(
    string Id,
    string? ParentId,
    RigTransform BindPose,
    float Depth);

public sealed record RigPart(
    string Id,
    string AssetPath,
    string BoneId,
    int ZIndex,
    string? ExpressionGroup = null);

public sealed record RigKeyframe(
    float TimeSeconds,
    RigTransform Transform);

public sealed record RigAnimationTrack(
    string BoneId,
    IReadOnlyList<RigKeyframe> Keyframes);

public sealed record RigAnimation(
    string Id,
    bool Loop,
    IReadOnlyList<RigAnimationTrack> Tracks);

public sealed record RigBehaviorEffect(
    string Id,
    string MementoKind,
    string AnimationId,
    string? PartId,
    float XOffset = 0,
    float YOffset = 0);

/// <summary>
/// 物灵可动画资产的版本化入口。资产只引用本地相对内容路径，不内嵌模型输出。
/// </summary>
public sealed record RigManifest(
    int SchemaVersion,
    string RigId,
    string PetId,
    int CanvasWidth,
    int CanvasHeight,
    IReadOnlyList<string> IdentityFeatures,
    IReadOnlyList<RigBone> Bones,
    IReadOnlyList<RigPart> Parts,
    IReadOnlyList<string> Expressions,
    IReadOnlyList<RigAnimation> Animations,
    IReadOnlyList<RigBehaviorEffect> BehaviorEffects)
{
    public const int CurrentSchemaVersion = 1;
}

