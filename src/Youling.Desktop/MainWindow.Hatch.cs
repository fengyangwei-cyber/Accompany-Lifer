using System.Windows;
using Youling.Desktop.Integration;
using Youling.Desktop.Rendering;

namespace Youling.Desktop;

public partial class MainWindow
{
    private SpiritAsset? _spirit;
    private void LoadSpirit()
    {
        _spirit = SpiritAsset.Load();
        _portrait?.SetSpirit(_spirit);
        _petProbe?.SetSpirit(_spirit);
        HatchButton.Content = _spirit == null ? "孵化物灵" : "我的物灵";
    }

    private void Hatch_Click(object sender, RoutedEventArgs e)
    {
        StopScene();
        StopLive();
        Interrupt();
        var window = new HatchWindow(_preferences, _spirit, CloudReady ? _dialogue : null) { Owner = this };
        if (window.ShowDialog() != true) return;
        _preferences = window.Profile;
        if (_preferences.ReadAloud)
            VoiceLeadCache.WarmInBackground(NeuralVoiceCatalog.Resolve(_preferences.Voice));
        PetName.Text = _preferences.Name;
        LoadSpirit();
        Clear_Click(sender, e);
        ShowReply("初次见面", $"我叫{_preferences.Name}。以后一起过好每一天吧。");
        if (!Frozen) Pose(Youling.Application.Expressions.PetExpression.Happy, Youling.Application.Expressions.PetMotionCue.Play);
    }
}
