using System.IO;
using System.Windows;
using System.Windows.Controls;
using Youling.Application.Memory;
using Youling.Domain.Memory;
using Youling.Infrastructure.Local.Memory;
using WpfMessageBox = System.Windows.MessageBox;
using WpfSaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace Youling.Desktop;

public partial class MemoryJournalWindow : Window
{
    internal static readonly Guid LocalPetId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private readonly SqliteMemoryStore _store;
    private readonly CompanionMemoryService _memories;
    private DiaryPreview? _preview;
    private MemoryRecord? _selectedMemory;
    private DiaryEntry? _selectedDiary;
    private sealed record MemoryCard(string Text, string Meta, string MentionNote, MemoryRecord Record);

    public MemoryJournalWindow() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Youling", "memories.db")) { }

    internal MemoryJournalWindow(string path)
    {
        InitializeComponent();
        _store = new SqliteMemoryStore(path);
        _memories = new CompanionMemoryService(_store);
        Loaded += MemoryJournalWindow_Loaded;
    }

    private async void MemoryJournalWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await _memories.InitializeAsync();
        await RefreshAsync();
        var today = DateTimeOffset.Now.Date;
        var savedToday = (DiaryPicker.ItemsSource as IEnumerable<DiaryEntry>)?.FirstOrDefault(
            diary => diary.PeriodStart.ToLocalTime().Date == today);
        if (savedToday != null)
        {
            DiaryPicker.SelectedItem = savedToday;
        }
        else
        {
            await PreviewTodayAsync();
        }
    }

    private async void AddMemory_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateInput())
        {
            return;
        }

        var text = ContentBox.Text.Trim();
        await _memories.RememberExplicitlyAsync(LocalPetId, InferKind(text),
            CompanionMemoryService.NaturalTitle(text), text, "memory-journal", expiresAt: null,
            MemorySensitivity.Ordinary, DateTimeOffset.UtcNow);
        _selectedMemory = null;
        MemoryList.SelectedItem = null;
        ContentBox.Clear();
        await RefreshAsync();
    }

    private async void UpdateMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMemory is null || !ValidateInput())
        {
            return;
        }

        var text = ContentBox.Text.Trim();
        await _memories.UpdateContentAsync(_selectedMemory.Id, CompanionMemoryService.NaturalTitle(text),
            text, DateTimeOffset.UtcNow);
        await RefreshAsync();
    }

    private async void ToggleMention_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMemory is null)
        {
            return;
        }

        await _memories.SetMentionEnabledAsync(
            _selectedMemory.Id,
            enabled: _selectedMemory.MentionDisabled);
        await RefreshAsync();
    }

    private async void ForgetMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMemory is null)
        {
            return;
        }

        var result = WpfMessageBox.Show(
            this,
            "这会同时移除由它形成的记忆物效果、相关日记和检索来源。确定继续吗？",
            "彻底忘记",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        await _memories.ForgetAsync(_selectedMemory.Id);
        _selectedMemory = null;
        ContentBox.Clear();
        DiaryBox.Clear();
        _preview = null;
        SaveButton.IsEnabled = false;
        DiaryBox.IsReadOnly = true;
        Sources.Text = "已移除记忆和相关日记，请重新生成草稿。";
        await RefreshAsync();
    }

    private async void PreviewDiary_Click(object sender, RoutedEventArgs e)
    {
        await PreviewTodayAsync();
    }

    private async Task PreviewTodayAsync()
    {
        var localNow = DateTimeOffset.Now;
        var start = new DateTimeOffset(localNow.Date, localNow.Offset);
        _preview = await _memories.PreviewDiaryAsync(
            LocalPetId,
            start,
            start.AddDays(1),
            DateTimeOffset.UtcNow);
        DiaryPicker.SelectedIndex = -1;
        Sources.Text = _preview.Sources.Count == 0
            ? "今天还很安静，也可以自己写一点。"
            : $"想起了 {_preview.Sources.Count} 件小事：" +
              string.Join("；", _preview.Sources.Take(2).Select(item =>
                  item.Content.Length > 24 ? item.Content[..24] + "…" : item.Content));
        DiaryBox.Text = _preview.Body;
        DiaryBox.IsReadOnly = false;
        SaveButton.IsEnabled = true;
        ExportButton.IsEnabled = false;
        DiaryBox.Focus();
    }

    private async void SaveDiary_Click(object sender, RoutedEventArgs e)
    {
        if (_preview is null || string.IsNullOrWhiteSpace(DiaryBox.Text))
        {
            WpfMessageBox.Show(this, "请填写日记正文。", "鲸鲸在场");
            return;
        }
        SaveButton.IsEnabled = false;
        var body = DiaryBox.Text.Trim();
        var saved = await _memories.SaveDiaryAsync(_preview,
            body == _preview.Body.Trim() ? null : body, DateTimeOffset.UtcNow);
        await RefreshAsync();
        DiaryPicker.SelectedItem = DiaryPicker.Items.Cast<DiaryEntry>().FirstOrDefault(d => d.Id == saved.Id);
    }

    private void ExportDiary_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDiary is null)
        {
            return;
        }

        var dialog = new WpfSaveFileDialog
        {
            Filter = "Markdown|*.md|文本|*.txt",
            FileName = $"{_selectedDiary.Title}.md"
        };
        if (dialog.ShowDialog(this) == true)
        {
            File.WriteAllText(
                dialog.FileName,
                $"# {_selectedDiary.Title}\n\n{_selectedDiary.Body}\n");
        }
    }

    private void DiaryPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedDiary = DiaryPicker.SelectedItem as DiaryEntry;
        ExportButton.IsEnabled = _selectedDiary is not null;
        if (_selectedDiary is not null)
        {
            SaveButton.IsEnabled = false;
            DiaryBox.IsReadOnly = true;
            Sources.Text = "已保存 · 可导出为 Markdown";
            DiaryBox.Text = _selectedDiary.Body;
            _preview = null;
        }
    }

    private async Task RefreshAsync()
    {
        if (_preview is not null && SaveButton.IsEnabled)
        {
            _preview = null;
            SaveButton.IsEnabled = false;
            Sources.Text = "记忆有变化，请先复制需要保留的文字，再重新生成草稿。";
        }
        var records = await _memories.ListForUserAsync(LocalPetId);
        MemoryList.ItemsSource = records.Select(record => new MemoryCard(record.Content,
            SourceLabel(record.SourceKind) + " · " + record.CreatedAt.ToLocalTime().ToString("M月d日 HH:mm"),
            record.MentionDisabled ? "已停止主动提起" : "可以自然想起", record)).ToArray();
        var diaries = await _memories.ListDiariesAsync(LocalPetId);
        DiaryPicker.ItemsSource = diaries;
        DiaryPicker.DisplayMemberPath = nameof(DiaryEntry.Title);
    }

    private bool ValidateInput()
    {
        if (!string.IsNullOrWhiteSpace(ContentBox.Text)) return true;

        WpfMessageBox.Show(this, "先随意写下一句话就好。", "鲸鲸在场");
        return false;
    }

    private void MemoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedMemory = (MemoryList.SelectedItem as MemoryCard)?.Record;
        UpdateButton.IsEnabled = MentionButton.IsEnabled = ForgetButton.IsEnabled = _selectedMemory is not null;
        MentionButton.Content = _selectedMemory?.MentionDisabled == true ? "恢复主动提起" : "停止主动提起";
        if (_selectedMemory is not null)
        {
            ContentBox.Text = _selectedMemory.Content;
            AddButton.Content = "另记一条";
        }
        else AddButton.Content = "记下来";
    }

    private static string SourceLabel(MemorySourceKind kind) => kind switch
    {
        MemorySourceKind.ConversationInteraction => "来自聊天",
        MemorySourceKind.CompanionObservation => "自主陪伴时看到",
        MemorySourceKind.UserApprovedProposal => "你确认过的记忆",
        _ => "你随手记下的"
    };

    private static MemoryKind InferKind(string text) =>
        text.Contains("喜欢", StringComparison.Ordinal) || text.Contains("讨厌", StringComparison.Ordinal) ||
        text.Contains("习惯", StringComparison.Ordinal)
            ? MemoryKind.Preference
            : text.Contains("我叫", StringComparison.Ordinal) || text.Contains("我是", StringComparison.Ordinal)
                ? MemoryKind.Identity
                : text.Contains("朋友", StringComparison.Ordinal) || text.Contains("家人", StringComparison.Ordinal)
                    ? MemoryKind.Relationship
                    : MemoryKind.SharedEvent;
}
