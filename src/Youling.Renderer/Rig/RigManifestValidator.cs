namespace Youling.Renderer.Rig;

public sealed record RigValidationIssue(string Code, string Path, string Message);

public static class RigManifestValidator
{
    public static IReadOnlyList<RigValidationIssue> Validate(RigManifest? manifest)
    {
        var issues = new List<RigValidationIssue>();
        if (manifest is null)
        {
            issues.Add(new("manifest_required", "$", "Rig manifest is required."));
            return issues;
        }

        if (manifest.SchemaVersion != RigManifest.CurrentSchemaVersion)
        {
            issues.Add(new(
                "unsupported_schema",
                "$.schemaVersion",
                $"Only schema version {RigManifest.CurrentSchemaVersion} is supported."));
        }

        RequireText(manifest.RigId, "$.rigId", issues);
        RequireText(manifest.PetId, "$.petId", issues);

        if (manifest.CanvasWidth <= 0 || manifest.CanvasHeight <= 0)
        {
            issues.Add(new("invalid_canvas", "$.canvas", "Canvas dimensions must be positive."));
        }

        ValidateIdentityFeatures(manifest, issues);
        var bones = ValidateBones(manifest, issues);
        ValidateParts(manifest, bones, issues);
        ValidateExpressions(manifest, issues);
        ValidateAnimations(manifest, issues);
        ValidateBehaviorEffects(manifest, issues);
        return issues;
    }

    private static void ValidateIdentityFeatures(
        RigManifest manifest,
        List<RigValidationIssue> issues)
    {
        var nonEmpty = manifest.IdentityFeatures.Count(feature => !string.IsNullOrWhiteSpace(feature));
        if (nonEmpty < 3)
        {
            issues.Add(new(
                "identity_features_required",
                "$.identityFeatures",
                "A generated pet must preserve at least three user-recognizable identity features."));
        }
    }

    private static HashSet<string> ValidateBones(
        RigManifest manifest,
        List<RigValidationIssue> issues)
    {
        var bones = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bone in manifest.Bones)
        {
            if (!bones.Add(bone.Id))
            {
                issues.Add(new("duplicate_bone", "$.bones", $"Duplicate bone '{bone.Id}'."));
            }
        }

        if (bones.Count == 0)
        {
            issues.Add(new("bone_required", "$.bones", "At least one bone is required."));
        }

        foreach (var bone in manifest.Bones)
        {
            var path = $"$.bones[{bone.Id}]";
            RequireText(bone.Id, path, issues);
            ValidateTransform(bone.BindPose, $"{path}.bindPose", issues);

            if (bone.ParentId is not null && !bones.Contains(bone.ParentId))
            {
                issues.Add(new("missing_parent_bone", $"{path}.parentId", $"Parent bone '{bone.ParentId}' does not exist."));
            }

            if (bone.ParentId == bone.Id)
            {
                issues.Add(new("bone_cycle", $"{path}.parentId", "A bone cannot parent itself."));
            }
        }

        foreach (var bone in manifest.Bones)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var current = bone;
            while (current.ParentId is not null)
            {
                if (!visited.Add(current.Id))
                {
                    issues.Add(new("bone_cycle", $"$.bones[{bone.Id}]", "Bone parent relationship contains a cycle."));
                    break;
                }

                current = manifest.Bones.FirstOrDefault(item => item.Id == current.ParentId);
                if (current is null)
                {
                    break;
                }
            }
        }

        return bones;
    }

    private static void ValidateParts(
        RigManifest manifest,
        HashSet<string> bones,
        List<RigValidationIssue> issues)
    {
        if (manifest.Parts.Count == 0)
        {
            issues.Add(new("part_required", "$.parts", "At least one visual part is required."));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in manifest.Parts)
        {
            var path = $"$.parts[{part.Id}]";
            if (!ids.Add(part.Id))
            {
                issues.Add(new("duplicate_part", path, $"Duplicate part '{part.Id}'."));
            }

            RequireText(part.Id, $"{path}.id", issues);
            if (!bones.Contains(part.BoneId))
            {
                issues.Add(new("missing_part_bone", $"{path}.boneId", $"Bone '{part.BoneId}' does not exist."));
            }

            if (!IsSafeRelativeAssetPath(part.AssetPath))
            {
                issues.Add(new(
                    "unsafe_asset_path",
                    $"{path}.assetPath",
                    "Asset path must be a non-empty relative path without parent traversal or URI schemes."));
            }
        }
    }

    private static void ValidateExpressions(
        RigManifest manifest,
        List<RigValidationIssue> issues)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var expression in manifest.Expressions)
        {
            if (!RequireText(expression, "$.expressions", issues))
            {
                continue;
            }

            if (!seen.Add(expression))
            {
                issues.Add(new("duplicate_expression", "$.expressions", $"Duplicate expression '{expression}'."));
            }
        }
    }

    private static void ValidateAnimations(
        RigManifest manifest,
        List<RigValidationIssue> issues)
    {
        if (manifest.Animations.Count == 0)
        {
            issues.Add(new("animation_required", "$.animations", "At least one animation is required."));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var animation in manifest.Animations)
        {
            var path = $"$.animations[{animation.Id}]";
            if (!ids.Add(animation.Id))
            {
                issues.Add(new("duplicate_animation", path, $"Duplicate animation '{animation.Id}'."));
            }

            RequireText(animation.Id, $"{path}.id", issues);
            if (animation.Tracks.Count == 0)
            {
                issues.Add(new("track_required", $"{path}.tracks", "Animation needs at least one bone track."));
                continue;
            }

            var boneIds = manifest.Bones.Select(bone => bone.Id).ToHashSet(StringComparer.Ordinal);
            var trackBones = new HashSet<string>(StringComparer.Ordinal);
            foreach (var track in animation.Tracks)
            {
                var trackPath = $"{path}.tracks[{track.BoneId}]";
                if (!trackBones.Add(track.BoneId))
                {
                    issues.Add(new("duplicate_track", trackPath, $"Duplicate animation track for bone '{track.BoneId}'."));
                }

                if (!boneIds.Contains(track.BoneId))
                {
                    issues.Add(new("missing_track_bone", trackPath, $"Track bone '{track.BoneId}' does not exist."));
                }

                if (track.Keyframes.Count == 0)
                {
                    issues.Add(new("keyframe_required", $"{trackPath}.keyframes", "A track needs at least one keyframe."));
                    continue;
                }

                var previous = -1f;
                foreach (var keyframe in track.Keyframes)
                {
                    if (!float.IsFinite(keyframe.TimeSeconds) || keyframe.TimeSeconds < 0)
                    {
                        issues.Add(new("invalid_keyframe_time", $"{trackPath}.keyframes", "Keyframe time must be finite and non-negative."));
                    }

                    if (keyframe.TimeSeconds < previous)
                    {
                        issues.Add(new("unsorted_keyframes", $"{trackPath}.keyframes", "Keyframes must be sorted by time."));
                    }

                    ValidateTransform(keyframe.Transform, $"{trackPath}.keyframes", issues);
                    previous = keyframe.TimeSeconds;
                }
            }
        }
    }

    private static void ValidateBehaviorEffects(
        RigManifest manifest,
        List<RigValidationIssue> issues)
    {
        var animationIds = manifest.Animations.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var partIds = manifest.Parts.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var effect in manifest.BehaviorEffects)
        {
            var path = $"$.behaviorEffects[{effect.Id}]";
            if (!ids.Add(effect.Id))
            {
                issues.Add(new("duplicate_behavior_effect", path, $"Duplicate behavior effect '{effect.Id}'."));
            }

            RequireText(effect.MementoKind, $"{path}.mementoKind", issues);
            if (!animationIds.Contains(effect.AnimationId))
            {
                issues.Add(new("missing_effect_animation", $"{path}.animationId", $"Animation '{effect.AnimationId}' does not exist."));
            }

            if (effect.PartId is not null && !partIds.Contains(effect.PartId))
            {
                issues.Add(new("missing_effect_part", $"{path}.partId", $"Part '{effect.PartId}' does not exist."));
            }

            if (!float.IsFinite(effect.XOffset) || !float.IsFinite(effect.YOffset))
            {
                issues.Add(new("invalid_effect_offset", path, "Behavior effect offsets must be finite."));
            }
        }
    }

    private static void ValidateTransform(
        RigTransform transform,
        string path,
        List<RigValidationIssue> issues)
    {
        if (!float.IsFinite(transform.X) ||
            !float.IsFinite(transform.Y) ||
            !float.IsFinite(transform.ScaleX) ||
            !float.IsFinite(transform.ScaleY) ||
            !float.IsFinite(transform.RotationDegrees) ||
            !float.IsFinite(transform.Alpha))
        {
            issues.Add(new("invalid_transform", path, "Transform values must be finite."));
        }

        if (transform.ScaleX < 0 || transform.ScaleY < 0)
        {
            issues.Add(new("negative_scale", path, "Scale values must be non-negative."));
        }

        if (transform.Alpha is < 0 or > 1)
        {
            issues.Add(new("invalid_alpha", path, "Alpha must be between zero and one."));
        }
    }

    private static bool RequireText(
        string? value,
        string path,
        List<RigValidationIssue> issues)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        issues.Add(new("text_required", path, "Value cannot be empty."));
        return false;
    }

    private static bool IsSafeRelativeAssetPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            Path.IsPathRooted(path) ||
            path.Contains(':'))
        {
            return false;
        }

        var normalized = path.Replace('\\', '/');
        return normalized.Split('/').All(segment => segment is not "" and not "." and not "..");
    }
}

