namespace Youling.Renderer.Rig;

/// <summary>
/// 物灵可动画资产的版本化入口。资源只从本地绑定库加载。
/// </summary>
public sealed record RigManifest(
    string SchemaVersion,
    string RigId,
    string PetId,
    IReadOnlyList<string> BoneIds,
    IReadOnlyList<string> ActionIds,
    IReadOnlyList<string> BehaviorEffects);

