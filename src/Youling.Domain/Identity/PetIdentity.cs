namespace Youling.Domain.Identity;

public sealed record PetIdentity(
    Guid PetId,
    string Name,
    string SourceObjectKind,
    IReadOnlyList<string> PreservedFeatures,
    string RigAssetVersion);

