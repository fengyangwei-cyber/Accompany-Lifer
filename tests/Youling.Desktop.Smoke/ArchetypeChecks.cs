using System.IO;
using SkiaSharp;
using Youling.Desktop.Integration;
using Youling.Desktop.Rendering;

internal static class ArchetypeChecks
{
    public static int Run(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var expectations = new Dictionary<string, string>
            {
                ["我喜欢懒懒的大肥鱼，爱吃又粘人"] = "fish",
                ["想要骄傲护短的龙娘"] = "dragon",
                ["克娘那种安静神秘的触手少女"] = "abyss",
                ["小韩立那样谨慎沉稳的修仙少年"] = "cultivator",
                ["小萧炎那种嘴硬心热的热血少年"] = "flame"
            };
            foreach (var pair in expectations)
            {
                var profile = ArchetypeCatalog.Match(pair.Key);
                if (profile.Id != pair.Value || profile.Story.Length < 30)
                    throw new InvalidDataException($"匹配失败：{pair.Key} -> {profile.Id}");
                Console.WriteLine($"{pair.Key} -> {profile.Name} ({profile.Id})");
            }
            if (CharacterBondStore.DescribeCount(0) == CharacterBondStore.DescribeCount(10) ||
                CharacterBondStore.DescribeCount(10) == CharacterBondStore.DescribeCount(30) ||
                CharacterBondStore.DescribeCount(30) == CharacterBondStore.DescribeCount(60))
                throw new InvalidDataException("角色关系阶段没有递进。");
            foreach (var profile in ArchetypeCatalog.All.Append(ArchetypeCatalog.Match("安静、有点温柔的原创小灵")))
            {
                if (NeuralVoiceCatalog.Resolve(profile.RecommendedVoice).DisplayName != profile.RecommendedVoice)
                    throw new InvalidDataException("原型推荐声音不存在：" + profile.RecommendedVoice);
                if (ArchetypeCatalog.ActionFor(profile.Id) == null)
                    throw new InvalidDataException("原型专属动作缺失：" + profile.Id);
                var png = ArchetypeArtwork.Render(profile);
                using var bitmap = SKBitmap.Decode(png) ?? throw new InvalidDataException("原型图片解码失败");
                var opaque = bitmap.Pixels.Count(pixel => pixel.Alpha > 80);
                if (png.Length < 1_000 || opaque < 6_000)
                    throw new InvalidDataException("原型图片内容不足：" + profile.Id);
                var path = Path.Combine(directory, profile.Id + ".png");
                File.WriteAllBytes(path, png);
                Console.WriteLine($"{profile.Name}: {png.Length} bytes, {opaque} visible pixels");
            }
            Console.WriteLine("Archetypes OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
