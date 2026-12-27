using System.Windows;
using Youling.Desktop.Integration;
using Youling.Desktop.Rendering;

namespace Youling.Desktop;

public partial class MainWindow
{
    private SpiritAsset? _spirit;
    private void LoadSpirit()
    {
        var saved = SpiritAsset.Load();
        _spirit = saved ?? SpiritAsset.DefaultWhale();
        if ((saved == null || saved.ArchetypeId == "tide") && _preferences.Name is "小绒" or "提灯鲸娘" or "鲸鱼娘")
            _preferences = _preferences with { Name = "鲸鲸" };
        if (saved?.ArchetypeId == "tide")
            _spirit = saved with { Png = SkiaPetRenderer.DefaultWhalePng(), Illustrated = true, ModelFile = "" };
        _portrait?.SetSpirit(_spirit);
        _petProbe?.SetSpirit(_spirit);
        HatchButton.Content = "更换物灵";
    }

    private void Hatch_Click(object sender, RoutedEventArgs e)
    {
        StopScene();
        StopLive();
        Interrupt();
        var window = new HatchWindow(_preferences, _spirit, CloudReady ? _dialogue : null) { Owner = this };
        if (window.ShowDialog() != true) return;
        _preferences = window.Profile;
        PetName.Text = _preferences.Name;
        _petProbe?.Close();
        LoadSpirit();
        if (!Frozen) OpenPetProbe_Click(sender, e);
        Clear_Click(sender, e);
        ShowReply("初次见面", $"我叫{_preferences.Name}。以后一起过好每一天吧。");
        if (!Frozen) Pose(Youling.Application.Expressions.PetExpression.Happy, Youling.Application.Expressions.PetMotionCue.Play);
    }
}
