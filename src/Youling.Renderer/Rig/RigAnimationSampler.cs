using System.Numerics;

namespace Youling.Renderer.Rig;

public sealed record RigPose(
    string AnimationId,
    float TimeSeconds,
    IReadOnlyDictionary<string, RigTransform> LocalTransforms);

public sealed class RigAnimationSampler
{
    public RigPose Sample(RigManifest manifest, string animationId, float elapsedSeconds)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (!float.IsFinite(elapsedSeconds) || elapsedSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        }

        var animation = manifest.Animations.FirstOrDefault(item => item.Id == animationId) ??
                        throw new KeyNotFoundException($"Animation '{animationId}' does not exist.");
        if (animation.Tracks.Count == 0)
        {
            throw new InvalidDataException($"Animation '{animationId}' has no tracks.");
        }

        var tracks = animation.Tracks.ToDictionary(
            track => track.BoneId,
            track => track.Keyframes.OrderBy(frame => frame.TimeSeconds).ToArray(),
            StringComparer.Ordinal);
        var duration = tracks.Values.Max(frames => frames[^1].TimeSeconds);
        var time = animation.Loop && duration > 0
            ? elapsedSeconds % duration
            : Math.Min(elapsedSeconds, duration);

        var transforms = manifest.Bones.ToDictionary(
            bone => bone.Id,
            bone => tracks.TryGetValue(bone.Id, out var frames)
                ? Add(bone.BindPose, Evaluate(frames, time))
                : bone.BindPose,
            StringComparer.Ordinal);
        return new RigPose(animation.Id, time, transforms);
    }

    public IReadOnlyDictionary<string, Matrix3x2> ComposeWorld(
        RigManifest manifest,
        RigPose pose)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(pose);

        var bones = manifest.Bones.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var world = new Dictionary<string, Matrix3x2>(StringComparer.Ordinal);

        Matrix3x2 Resolve(string boneId, HashSet<string> resolving)
        {
            if (world.TryGetValue(boneId, out var existing))
            {
                return existing;
            }

            if (!resolving.Add(boneId) || !bones.TryGetValue(boneId, out var bone))
            {
                throw new InvalidDataException($"Bone hierarchy is invalid at '{boneId}'.");
            }

            var local = MatrixFor(pose.LocalTransforms[boneId]);
            var matrix = bone.ParentId is null
                ? local
                : local * Resolve(bone.ParentId, resolving);
            world[boneId] = matrix;
            resolving.Remove(boneId);
            return matrix;
        }

        foreach (var bone in manifest.Bones)
        {
            Resolve(bone.Id, new HashSet<string>(StringComparer.Ordinal));
        }

        return world;
    }

    private static RigTransform Evaluate(IReadOnlyList<RigKeyframe> frames, float time)
    {
        if (time <= frames[0].TimeSeconds)
        {
            return frames[0].Transform;
        }

        for (var index = 0; index < frames.Count - 1; index++)
        {
            var left = frames[index];
            var right = frames[index + 1];
            if (time <= right.TimeSeconds)
            {
                var duration = right.TimeSeconds - left.TimeSeconds;
                var amount = duration <= 0 ? 0 : (time - left.TimeSeconds) / duration;
                return Lerp(left.Transform, right.Transform, amount);
            }
        }

        return frames[^1].Transform;
    }

    private static RigTransform Lerp(RigTransform left, RigTransform right, float amount) =>
        new(
            Mix(left.X, right.X, amount),
            Mix(left.Y, right.Y, amount),
            Mix(left.ScaleX, right.ScaleX, amount),
            Mix(left.ScaleY, right.ScaleY, amount),
            Mix(left.RotationDegrees, right.RotationDegrees, amount),
            Mix(left.Alpha, right.Alpha, amount));

    private static float Mix(float left, float right, float amount) =>
        left + ((right - left) * amount);

    private static Matrix3x2 MatrixFor(RigTransform transform) =>
        Matrix3x2.CreateScale(transform.ScaleX, transform.ScaleY) *
        Matrix3x2.CreateRotation(float.DegreesToRadians(transform.RotationDegrees)) *
        Matrix3x2.CreateTranslation(transform.X, transform.Y);

    private static RigTransform Add(RigTransform bind, RigTransform animation) =>
        new(
            bind.X + animation.X,
            bind.Y + animation.Y,
            bind.ScaleX * animation.ScaleX,
            bind.ScaleY * animation.ScaleY,
            bind.RotationDegrees + animation.RotationDegrees,
            bind.Alpha * animation.Alpha);
}
