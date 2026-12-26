using System.IO;
using System.Windows;
using Youling.Desktop.Integration;

namespace Youling.Desktop;

internal partial class PreferencesWindow : Window
{
    public CompanionPreferences Preferences { get; private set; }

    public PreferencesWindow(CompanionPreferences p, string[] voices)
    {
        InitializeComponent();
        Preferences = p;
        Nickname.Text = p.Name;
        Coat.SelectedIndex = p.Coat;
        Model.IsChecked = p.UseModel;
        Interval.SelectedIndex = p.Interval switch { 0 => 0, 60 => 1, _ => 2 };
        ReadAloud.IsChecked = p.ReadAloud;
        Dictation.IsChecked = p.AllowDictation;
        ComputerControl.IsChecked = p.AllowComputerControl;
        Volume.Value = p.Volume;
        Voices.ItemsSource = voices;
        var selectedVoice = Array.IndexOf(voices, p.Voice);
        if (selectedVoice < 0) selectedVoice = Array.IndexOf(voices, NeuralVoiceCatalog.Resolve(p.Voice).DisplayName);
        Voices.SelectedIndex = voices.Length == 0 ? -1 : Math.Max(0, selectedVoice);
        ReadAloud.IsEnabled = voices.Length > 0;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Nickname.Text) || !Nickname.Text.Trim().All(char.IsLetterOrDigit))
        {
            System.Windows.MessageBox.Show(this, "名字可用中文、字母和数字，最多 10 个字。", "鲸鲸在场");
            Nickname.Focus();
            return;
        }
        var computerControl = ComputerControl.IsChecked == true;
        if (computerControl && !Preferences.AllowComputerControl &&
            System.Windows.MessageBox.Show(this,
                "允许桌宠按你的指令操作电脑？\n\n它可能需要启动应用、修改文件、访问网页或运行 PowerShell。每个新任务都会再次确认，高风险命令仍会被本机规则拒绝。你可以随时回到这里关闭。",
                "授权电脑操作", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        Preferences = new(Nickname.Text.Trim(), Coat.SelectedIndex,
            Interval.SelectedIndex switch { 0 => 0, 1 => 60, _ => 30 },
            ReadAloud.IsEnabled && ReadAloud.IsChecked == true, (int)Volume.Value, Preferences.Rate,
            Voices.SelectedItem as string ?? "", Dictation.IsChecked == true, Model.IsChecked == true,
            Preferences.ShowPetInput, computerControl, Preferences.AllowAutonomousScreen);
        try { Preferences.Save(); DialogResult = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Windows.MessageBox.Show(this, "未能保存设置，请检查本机存储。", "鲸鲸在场");
        }
    }
}
