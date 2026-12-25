using System.Numerics;
using Youling.Renderer.Rig;

namespace Youling.Tests.Renderer;

public sealed class RigManifestTests
{
    [Fact]
    public async Task ProbeRig_LoadsAllPartsAndValidates()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "assets", "rigs", "probe-sprite");
        var library = new RigAssetLibrary();

        var manifest = await library.LoadAsync(root);

        Assert.Equal(RigManifest.CurrentSchemaVersion, manifest.SchemaVersion);
        Assert.True(manifest.IdentityFeatures.Count >= 3);
        Assert.Equal(6, manifest.Parts.Count);
        Assert.Contains(manifest.Animations, item => item.Id == "serious" && !item.Loop);
        Assert.Contains(
            manifest.BehaviorEffects,
            item => item.MementoKind == "algorithm_growth" && item.PartId == "patch");
        Assert.True(File.Exists(library.ResolvePartAsset(root, manifest, "face")));
    }

    [Fact]
    public void Validator_RequiresThreeIdentityFeaturesAndKnownParents()
    {
        var manifest = Valid() with
        {
            IdentityFeatures = ["only one"],
            Bones =
            [
                new RigBone("root", "missing", RigTransform.Identity, 0)
            ]
        };

        var codes = RigManifestValidator.Validate(manifest).Select(issue => issue.Code).ToArray();

        Assert.Contains("identity_features_required", codes);
        Assert.Contains("missing_parent_bone", codes);
        Assert.Contains("missing_part_bone", codes);
    }

    [Fact]
    public void Validator_RejectsParentEscapeAndBoneCycle()
    {
        var manifest = Valid() with
        {
            Bones =
            [
                new RigBone("root", "child", RigTransform.Identity, 0),
                new RigBone("child", "root", RigTransform.Identity, 1)
            ],
            Parts =
            [
                new RigPart("body", "../face.png", "child", 1)
            ]
        };

        var codes = RigManifestValidator.Validate(manifest).Select(issue => issue.Code).ToArray();

        Assert.Contains("bone_cycle", codes);
        Assert.Contains("unsafe_asset_path", codes);
    }

    [Fact]
    public void Sampler_LerpsKeyframesAndLoopsAtDuration()
    {
        var manifest = Valid();
        var sampler = new RigAnimationSampler();

        var midpoint = sampler.Sample(manifest, "breath", 0.5f);
        var looped = sampler.Sample(manifest, "breath", 2.5f);

        Assert.Equal(0.5f, midpoint.TimeSeconds);
        Assert.Equal(1.05f, midpoint.LocalTransforms["root"].ScaleX, 5);
        Assert.Equal(0.5f, looped.TimeSeconds);
        Assert.Equal(0.02f, sampler.Sample(manifest, "once", 99).LocalTransforms["root"].X);
    }

    [Fact]
    public void ComposeWorld_AppliesParentTranslationToChild()
    {
        var manifest = Valid();
        var sampler = new RigAnimationSampler();
        var pose = sampler.Sample(manifest, "once", 0);

        var world = sampler.ComposeWorld(manifest, pose);

        Assert.Equal(10.02f, Vector2.Transform(Vector2.Zero, world["child"]).X, 4);
        Assert.Equal(4f, Vector2.Transform(Vector2.Zero, world["child"]).Y, 4);
    }

    [Fact]
    public async Task AssetLibrary_RejectsMissingPartFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "youling-rig-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(directory, "rig.json"),
                """
                {
                  "schemaVersion": 1,
                  "rigId": "bad",
                  "petId": "pet",
                  "canvasWidth": 1,
                  "canvasHeight": 1,
                  "identityFeatures": ["a", "b", "c"],
                  "bones": [{"id":"root","parentId":null,"bindPose":{"x":0,"y":0,"scaleX":1,"scaleY":1,"rotationDegrees":0,"alpha":1},"depth":0}],
                  "parts": [{"id":"body","assetPath":"missing.svg","boneId":"root","zIndex":1}],
                  "expressions": ["neutral"],
                  "animations": [{"id":"idle","loop":true,"tracks":[{"boneId":"root","keyframes":[{"timeSeconds":0,"transform":{"x":0,"y":0,"scaleX":1,"scaleY":1,"rotationDegrees":0,"alpha":1}}]}]}],
                  "behaviorEffects": []
                }
                """);

            await Assert.ThrowsAsync<FileNotFoundException>(
                async () => await new RigAssetLibrary().LoadAsync(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static RigManifest Valid() =>
        new(
            RigManifest.CurrentSchemaVersion,
            "test-rig",
            "pet",
            100,
            100,
            ["feature-a", "feature-b", "feature-c"],
            [
                new RigBone("root", null, RigTransform.Identity, 0),
                new RigBone(
                    "child",
                    "root",
                    RigTransform.Identity with { X = 10, Y = 4 },
                    1)
            ],
            [new RigPart("body", "parts/body.svg", "child", 1)],
            ["neutral"],
            [
                new RigAnimation(
                    "breath",
                    true,
                    [
                        new RigAnimationTrack(
                            "root",
                            [
                                new RigKeyframe(0, RigTransform.Identity),
                                new RigKeyframe(1, RigTransform.Identity with { ScaleX = 1.1f }),
                                new RigKeyframe(2, RigTransform.Identity)
                            ])
                    ]),
                new RigAnimation(
                    "once",
                    false,
                    [
                        new RigAnimationTrack(
                            "root",
                            [
                                new RigKeyframe(0, RigTransform.Identity with { X = 0.02f }),
                                new RigKeyframe(1, RigTransform.Identity with { X = 0.02f })
                            ])
                    ])
            ],
            []);
}

