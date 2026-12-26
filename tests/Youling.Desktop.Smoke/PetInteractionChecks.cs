using System.IO;
using System.Windows;
using System.Windows.Controls;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Desktop;
using Youling.Desktop.Integration;
using Youling.Desktop.Rendering;

internal static class PetInteractionChecks
{
    public static int Run()
    {
        var rightClick = (nint)((1L << 16) | 0x0204);
        if (!Youling.Desktop.PetCommands.ShouldKeepForeground(0x0021, rightClick) ||
            Youling.Desktop.PetCommands.ShouldKeepForeground(0x0021, (nint)((1L << 16) | 0x0200)) ||
            Youling.Desktop.PetCommands.ShouldKeepForeground(0x0021, (nint)((0x0204L << 16) | 1)))
            throw new InvalidDataException("右键没有按正确的窗口消息保持前台窗口");

        var tracker = new Youling.Desktop.Integration.RecentForegroundTracker(_ => true);
        if (tracker.CurrentExternal(new nint(101), foregroundIsYouling: false) != new nint(101) ||
            tracker.CurrentExternal(new nint(900), foregroundIsYouling: true) != new nint(101) ||
            tracker.CurrentExternal(new nint(303), foregroundIsYouling: false) != new nint(303))
            throw new InvalidDataException("即时看屏没有记住桌宠前面的目标应用窗口");
        if (Youling.Desktop.MainWindow.DirectLookQuestion.Length < 8 ||
            Youling.Desktop.MainWindow.PreviewLookQuestion.Length < 8)
            throw new InvalidDataException("即时看屏缺少默认理解请求");

        var pet = new PetWindow(autoCloseAfter: TimeSpan.FromSeconds(3));
        string? sent = null;
        var talked = false;
        var visibilityChanges = new List<bool>();
        pet.MessageSubmitted += text => sent = text;
        pet.TalkRequested += () => talked = true;
        pet.InputVisibilityChanged += visible => visibilityChanges.Add(visible);
        pet.Show();
        if (pet.Height != 220 || ((Border)pet.FindName("InputBar")).Visibility != Visibility.Collapsed)
            throw new InvalidDataException("Desktop pet input must start collapsed.");
        var toggle = pet.CompanionMenu.Items.OfType<MenuItem>()
            .Single(item => item.Header?.ToString() == "显示输入栏");
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (pet.Height != 282 || ((Border)pet.FindName("InputBar")).Visibility != Visibility.Visible)
            throw new InvalidDataException("Desktop pet input toggle did not expand.");
        pet.SetInput("帮我放首歌");
        var input = (TextBox)pet.FindName("PetInput");
        var send = (Button)pet.FindName("PetSendButton");
        var talk = (Button)pet.FindName("PetTalkButton");
        pet.UpdateLayout();
        if (input.ActualWidth < 70 || send.ActualWidth < 40 || talk.ActualWidth < 40)
            throw new InvalidDataException("Desktop pet input controls are not usable.");
        send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (sent != "帮我放首歌" || input.Text != "")
            throw new InvalidDataException("Desktop pet text submission failed.");
        talk.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!talked) throw new InvalidDataException("Desktop pet voice entry failed.");
        pet.Left = SystemParameters.WorkArea.Right - 280;
        pet.UpdateLayout();
        var originalLeft = pet.Left;
        pet.ShowNote("已经听到啦，马上为你安排。");
        pet.UpdateLayout();
        var note = (FrameworkElement)pet.FindName("Note");
        var petContent = (FrameworkElement)pet.FindName("PetContent");
        var noteRight = note.TranslatePoint(new System.Windows.Point(note.ActualWidth, 0), pet).X;
        var petLeft = petContent.TranslatePoint(new System.Windows.Point(0, 0), pet).X;
        if (note.Visibility != Visibility.Visible || pet.Width != 552 ||
            Math.Abs(pet.Left - (originalLeft - 272)) > 1 ||
            noteRight > petLeft + 1 || pet.Left + pet.Width > SystemParameters.WorkArea.Right + 1)
            throw new InvalidDataException("Desktop pet reply bubble covered the model or moved it.");
        var collapse = (Button)pet.FindName("CollapseInputButton");
        collapse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (pet.Height != 220 || ((Border)pet.FindName("InputBar")).Visibility != Visibility.Collapsed ||
            visibilityChanges.Count < 2 || !visibilityChanges[0] || visibilityChanges[1])
            throw new InvalidDataException("Desktop pet input could not be collapsed.");
        pet.ShowNote(null);
        if (pet.Width != 280 || Math.Abs(pet.Left - originalLeft) > 1 ||
            ((FrameworkElement)pet.FindName("Note")).Visibility != Visibility.Collapsed)
            throw new InvalidDataException("Desktop pet reply bubble did not collapse cleanly.");
        pet.Close();

        var whale = new PetWindow(autoCloseAfter: TimeSpan.FromSeconds(10));
        var art = ArchetypeArtwork.Render(ArchetypeCatalog.Find("tide")!);
        whale.SetSpirit(new SpiritAsset(art, "", 50, 0, 0, "tide", Illustrated: true));
        whale.Show();
        CompanionActionPreset? performed = null;
        whale.ActionRequested += preset => performed = preset;
        var menu = whale.CompanionMenu;
        var look = (MenuItem)menu.Items[0];
        PetCommand? selected = null;
        whale.CommandRequested += command => selected = command;
        look.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (selected != PetCommand.LookNow || menu.Items.OfType<MenuItem>().Count(x => x.Tag is PetCommand.Stop) != 1)
            throw new InvalidDataException("即时看屏或停止入口未接通");
        whale.ActiveMode = () => PetCommand.Autonomous;
        whale.VoiceMode = () => VoiceSessionMode.Standby;
        menu.PlacementTarget = whale;
        menu.IsOpen = true;
        menu.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),
            (int)Math.Ceiling(menu.ActualHeight), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(menu);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(AppContext.BaseDirectory, "pet-menu.png"))) png.Save(file);
        var modes = (MenuItem)menu.Items[1];
        var wake = menu.Items.OfType<MenuItem>().Single(i => i.Tag is PetCommand.OfflineWake);
        if (wake.Header.ToString() != "关闭离线唤醒")
            throw new InvalidDataException("看屏期间菜单没有反映离线唤醒状态。");
        wake.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (selected != PetCommand.OfflineWake)
            throw new InvalidDataException("离线唤醒没有独立的菜单命令。");
        if (modes.Items.Count != 3 || !modes.Header.ToString()!.Contains("自主看屏中") ||
            ((MenuItem)modes.Items[2]).Header.ToString() != "关闭自主看屏")
            throw new InvalidDataException("持续陪伴子菜单没有反映当前模式");
        modes.IsSubmenuOpen = true;
        menu.UpdateLayout();
        modes.IsSubmenuOpen = false;
        menu.IsOpen = false;
        var theater = whale.CompanionMenu.Items.OfType<MenuItem>()
            .Single(item => item.Header?.ToString() == "鲸鲸的小剧场");
        if (theater.Items.Count != CompanionActionPresets.All.Count || theater.Items.Count < 10)
            throw new InvalidDataException("鲸鲸动作预设没有完整装入右键菜单。");
        var last = (MenuItem)theater.Items[^1];
        last.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (performed?.Id != CompanionActionId.Daydream)
            throw new InvalidDataException("点击小剧场没有发出可朗读、可记忆的动作事件");
        if (whale.ActivePreviewAction != CompanionActionId.Daydream)
            throw new InvalidDataException("点击小剧场后桌宠没有切换到对应动作造型");
        whale.UpdateLayout();
        if (((FrameworkElement)whale.FindName("Note")).Visibility != Visibility.Visible ||
            ((FrameworkElement)whale.FindName("NoteKickerRow")).Visibility != Visibility.Visible ||
            ((TextBlock)whale.FindName("NoteKicker")).Text != CompanionActionPresets.All[^1].Title)
            throw new InvalidDataException("鲸鲸动作预设没有展示配套的小剧场气泡。");
        var breeze = CompanionActionPresets.Get(CompanionActionId.SeaBreeze);
        whale.PlayAction(breeze with { DurationSeconds = 0.15 }, "该休息一下啦。");
        whale.UpdateLayout();
        if (((TextBlock)whale.FindName("NoteText")).Text != "该休息一下啦。" ||
            ((TextBlock)whale.FindName("NoteKicker")).Text != breeze.Title)
            throw new InvalidDataException("桌宠接口没有把自动问候与相应动作一起展示。");
        // 让实际帧计时器收起气泡，确认下一次轮播前仍保留当前插画。
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.9) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        if (!whale.IsVisible || whale.ActivePreviewAction != CompanionActionId.SeaBreeze)
            throw new InvalidDataException("气泡结束后鲸鲸提前退回了初始造型。");
        if (whale.Width != 280) throw new InvalidDataException("鲸鲸动作气泡没有正常收起。");
        whale.PlayAction(CompanionActionPresets.Get(CompanionActionId.NightPatrol));
        if (whale.ActivePreviewAction != CompanionActionId.NightPatrol)
            throw new InvalidDataException("鲸鲸未能直接切换到下一张插画。");
        whale.React(PetExpression.Neutral, PetMotionCue.Breathe, false);
        whale.Close();
        var vrm = new VrmPetWindow();
        if (!vrm.CompanionMenu.Items.OfType<MenuItem>().Any(i => i.Tag is PetCommand.OfflineWake))
            throw new InvalidDataException("VRM 菜单缺少离线唤醒。");
        if (vrm.Height != 430 || ((Border)vrm.FindName("InputBar")).Visibility != Visibility.Collapsed)
            throw new InvalidDataException("VRM pet input must start collapsed.");
        vrm.SetInputVisible(true);
        if (vrm.Height != 494 || ((Border)vrm.FindName("InputBar")).Visibility != Visibility.Visible)
            throw new InvalidDataException("VRM pet input toggle did not expand.");
        vrm.Left = SystemParameters.WorkArea.Right - 320;
        vrm.ShowNote("VRM 气泡也应该在旁边。");
        if (vrm.Width != 592 || ((FrameworkElement)vrm.FindName("Note")).Visibility != Visibility.Visible ||
            System.Windows.Controls.Grid.GetColumn((UIElement)vrm.FindName("Surface")) != 1)
            throw new InvalidDataException("VRM reply bubble did not expand beside the model.");
        vrm.ShowNote(null);
        if (vrm.Width != 320) throw new InvalidDataException("VRM reply bubble did not collapse.");
        var tideArt = ArchetypeArtwork.Render(ArchetypeCatalog.Find("tide")!);
        vrm.SetSpirit(new SpiritAsset(tideArt, "", 50, 0, 0, "tide", Illustrated: true));
        var vrmTheater = vrm.CompanionMenu.Items.OfType<MenuItem>()
            .Single(item => item.Header?.ToString() == "鲸鲸的小剧场");
        if (((MenuItem)vrm.CompanionMenu.Items[0]).Tag is not PetCommand.LookNow)
            throw new InvalidDataException("VRM 缺少即时看屏入口");
        if (vrmTheater.Visibility != Visibility.Visible ||
            vrmTheater.Items.Count != CompanionActionPresets.All.Count)
            throw new InvalidDataException("VRM 桌宠接口没有接入统一的鲸鲸动作目录。");
        vrm.PlayAction(CompanionActionPresets.Get(CompanionActionId.Goodnight), "晚安，收灯啦。");
        if (((TextBlock)vrm.FindName("NoteText")).Text != "晚安，收灯啦。")
            throw new InvalidDataException("VRM 桌宠接口没有展示动作配套问候。");
        vrm.ShowNote(null);
        vrm.SetInputVisible(false);
        vrm.Close();
        Console.WriteLine("Desktop and VRM pet optional input and side bubble checks passed.");
        return 0;
    }
}
