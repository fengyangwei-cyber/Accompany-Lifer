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
            var whale = ArchetypeCatalog.Match("鲸鲸");
            if (new CompanionPreferences().Name != "鲸鲸" || whale.Name != "鲸鲸" ||
                !ArchetypeArtwork.Render(whale).SequenceEqual(SpiritAsset.DefaultWhale().Png))
                throw new InvalidDataException("图库与首启鲸鲸形象不一致");
            if (ArchetypeCatalog.Match("蓝色大肥鱼鲸鱼娘").Id != "tide")
                throw new InvalidDataException("拟人形象匹配失败");
            if (MusicRequest.Parse("帮我放音乐") != new MusicRequest(MusicAction.Play)
                || MusicRequest.Parse("帮我用 QQ 音乐放首歌！") != new MusicRequest(MusicAction.Play)
                || MusicRequest.Parse("给我放点适合编程听的音乐")?.Mood != "编程"
                || MusicRequest.Parse("帮我播放周杰伦的晴天")?.Query != "周杰伦的晴天"
                || MusicRequest.Parse("告诉我这是什么歌")?.Action != MusicAction.Status
                || MusicRequest.Parse("暂停音乐")?.Action != MusicAction.Pause
                || MusicRequest.Parse("下一首")?.Action != MusicAction.Next
                || MusicRequest.Parse("我想听你讲故事") != null || MusicRequest.Parse("放假去哪玩") != null
                || MusicRequest.Parse("播放视频") != null
                || CompanionMusic.Choose("周杰伦的晴天", [new Song(1, "晴天", "其他"), new Song(2, "晴天", "周杰伦")])?.Id != 2)
                throw new InvalidDataException("音乐指令或曲目匹配错误");
            var share = new Youling.Desktop.SharedWindow(42, 0);
            var first = ArchetypeArtwork.Render(ArchetypeCatalog.All[0]);
            var second = ArchetypeArtwork.Render(ArchetypeCatalog.All[1]);
            using var source = SKBitmap.Decode(first);
            using var webp = source.Encode(SKEncodedImageFormat.Webp, 95);
            var sample = Path.Combine(directory, "sample.webp");
            File.WriteAllBytes(sample, webp.ToArray());
            using var imported = SKBitmap.Decode(Youling.Desktop.HatchWindow.ReadIllustration(sample));
            if (imported.GetPixel(0, 0).Alpha != 0 || imported.GetPixel(imported.Width / 2, imported.Height / 2).Alpha < 128)
                throw new InvalidDataException("WebP 立绘透明度错误");
            if (share.Accept(41, first, 0, Youling.Contracts.Sensing.SceneKind.Unknown) ||
                !share.Accept(42, first, 0, Youling.Contracts.Sensing.SceneKind.Unknown) ||
                share.Accept(42, second, 39999, Youling.Contracts.Sensing.SceneKind.Unknown) ||
                share.Accept(42, first, 40000, Youling.Contracts.Sensing.SceneKind.Unknown) ||
                !share.Accept(42, second, 40000, Youling.Contracts.Sensing.SceneKind.Unknown) ||
                !share.Accept(42, first, 80000, Youling.Contracts.Sensing.SceneKind.Unknown) ||
                !share.Accept(42, second, 120000, Youling.Contracts.Sensing.SceneKind.Unknown) ||
                !share.Accept(42, first, 160000, Youling.Contracts.Sensing.SceneKind.Unknown) ||
                share.Due(200000) ||
                new Youling.Desktop.SharedWindow(42, 0).Due(600000))
                throw new InvalidDataException("共看窗口、变化或次数限制失效");
            Console.WriteLine("Archetypes and sharing limits OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
