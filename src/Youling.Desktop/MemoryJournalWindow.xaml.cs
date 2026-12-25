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
    }

    private async void AddMemory_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateInput())
        {
            return;
        }

        await _memories.RememberExplicitlyAsync(
            LocalPetId,
            MemoryKind.Preference,
            TitleBox.Text,
            ContentBox.Text,
            "memory-journal",
            expiresAt: null,
            MemorySensitivity.Ordinary,
            DateTimeOffset.UtcNow);
        TitleBox.Clear();
        ContentBox.Clear();
        await RefreshAsync();
    }

    private async void UpdateMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMemory is null || !ValidateInput())
        {
            return;
        }

        await _memories.UpdateContentAsync(
            _selectedMemory.Id,
            TitleBox.Text,
            ContentBox.Text,
            DateTimeOffset.UtcNow);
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
        TitleBox.Clear();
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
        var localNow = DateTimeOffset.Now;
        var start = new DateTimeOffset(localNow.Date, localNow.Offset);
        _preview = await _memories.PreviewDiaryAsync(
            LocalPetId,
            start,
            start.AddDays(1),
            DateTimeOffset.UtcNow);
        DiaryPicker.SelectedIndex = -1;
        Sources.Text = _preview.Sources.Count == 0
            ? "本次没有引用长期记忆。"
            : $"引用记忆 · {string.Join("、", _preview.Sources.Select(item => item.Title))}";
        DiaryBox.Text = _preview.Body;
        DiaryBox.IsReadOnly = false;
        SaveButton.IsEnabled = true;
        DiaryBox.Focus();
    }

    private async void SaveDiary_Click(object sender, RoutedEventArgs e)
    {
        if (_preview is null || string.IsNullOrWhiteSpace(DiaryBox.Text))
        {
            WpfMessageBox.Show(this, "请填写日记正文。", "有灵");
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

    private void MemoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedMemory = MemoryList.SelectedItem as MemoryRecord;
        UpdateButton.IsEnabled = MentionButton.IsEnabled = ForgetButton.IsEnabled = _selectedMemory is not null;
        MentionButton.Content = _selectedMemory?.MentionDisabled == true ? "恢复主动提起" : "停止主动提起";
        if (_selectedMemory is not null)
        {
            TitleBox.Text = _selectedMemory.Title;
            ContentBox.Text = _selectedMemory.Content;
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
        MemoryList.ItemsSource = await _memories.ListForUserAsync(LocalPetId);
        var diaries = await _memories.ListDiariesAsync(LocalPetId);
        DiaryPicker.ItemsSource = diaries;
        DiaryPicker.DisplayMemberPath = nameof(DiaryEntry.Title);
    }

    private bool ValidateInput()
    {
        if (!string.IsNullOrWhiteSpace(TitleBox.Text) && !string.IsNullOrWhiteSpace(ContentBox.Text))
        {
            return true;
        }

        WpfMessageBox.Show(this, "请先填写标题和内容。", "有灵");
        return false;
    }
}
