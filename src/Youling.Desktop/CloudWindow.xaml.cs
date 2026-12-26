using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using Youling.Gateway.Protocol;

namespace Youling.Desktop;

public partial class CloudWindow : Window
{
    public CloudWindow()
    {
        InitializeComponent();
        var p = CloudPreferences.Load();
        var exists = File.Exists(CloudPreferences.KeyFile);
        ChatModel.Text = p.ChatModel;
        ReasonModel.Text = p.ReasonModel;
        RouterLabel.Text = File.Exists(CloudPreferences.RouterKeyFile) ? "OpenRouter 密钥已保存，留空保持" : "OpenRouter API Key";
        Enable.IsChecked = p.Enabled;
        Speech.IsChecked = p.AllowSpeech;
        Voice.IsChecked = p.AllowVoice;
        Memory.IsChecked = p.AllowMemory;
        KeyLabel.Text = exists ? "API Key 已保存，留空保持原值" : "API Key";
        Remove.IsEnabled = exists || File.Exists(CloudPreferences.RouterKeyFile);
        Daily.Text = p.DailyLimit.ToString();
        Monthly.Text = p.MonthlyLimit.ToString();
        Usage.Text = "尚无用量记录。次数上限不等同于金额上限。";
        try
        {
            if (File.Exists(CloudPreferences.UsageFile) &&
                new CloudUsageLedger(CloudPreferences.UsageFile).Read(DateTime.Now) is { } t)
                Usage.Text = $"截至 {t.Date} · 当日 {t.Today} 次 · 当月 {t.Month} 次 · 当月返回用量 {t.Input + t.Output:N0} tokens";
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(this, "从这台电脑移除所有云端密钥并关闭云端功能？", "鲸鲸在场",
            MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try
        {
            CloudPreferences.Write(CloudPreferences.SettingsFile, JsonSerializer.SerializeToUtf8Bytes(new CloudPreferences()));
            File.Delete(CloudPreferences.KeyFile);
            File.Delete(CloudPreferences.RouterKeyFile);
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "未能移除，请检查存储权限。"; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Daily.Text, out var daily) || daily is < 1 or > 10000 ||
            !int.TryParse(Monthly.Text, out var monthly) || monthly is < 1 or > 100000)
        { Status.Text = "每天可设 1–10000 次，每月可设 1–100000 次。"; return; }
        var chat = ChatModel.Text.Trim();
        var reason = ReasonModel.Text.Trim();
        var router = RouterKey.Password.Trim();
        if (new[] { chat, reason }.Any(x => x.Length > 0 && !CloudPreferences.ValidModel(x)))
        { Status.Text = "模型 ID 需要填写为 厂商/模型，留空使用默认服务。"; return; }
        if ((router.Length > 0 && (router.Length < 16 || router.Any(c => c < 33 || c > 126))) ||
            ((chat.Length > 0 || reason.Length > 0) && router.Length == 0 && !File.Exists(CloudPreferences.RouterKeyFile)))
        { Status.Text = "请提供独立的 OpenRouter API Key。"; return; }
        var key = Secret.Password.Trim();
        if ((key.Length > 0 && (key.Length < 16 || key.Any(c => c < 33 || c > 126))) ||
            (Enable.IsChecked == true && key.Length == 0 && !File.Exists(CloudPreferences.KeyFile)))
        { Status.Text = "请填写有效的 API Key。"; return; }
        try
        {
            if (key.Length > 0)
            {
                var bytes = Encoding.UTF8.GetBytes(key);
                try { CloudPreferences.Write(CloudPreferences.KeyFile, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser)); }
                finally { CryptographicOperations.ZeroMemory(bytes); Secret.Clear(); }
            }
            if (router.Length > 0)
            {
                var bytes = Encoding.UTF8.GetBytes(router);
                try { CloudPreferences.Write(CloudPreferences.RouterKeyFile, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser)); }
                finally { CryptographicOperations.ZeroMemory(bytes); RouterKey.Clear(); }
            }
            var settings = new CloudPreferences(Enable.IsChecked == true, daily, monthly, Voice.IsChecked == true,
                Memory.IsChecked == true, Speech.IsChecked == true, chat, reason);
            CloudPreferences.Write(CloudPreferences.SettingsFile, JsonSerializer.SerializeToUtf8Bytes(settings));
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        { Status.Text = "无法加密保存，请检查 Windows 账户与存储权限。"; }
    }
}
