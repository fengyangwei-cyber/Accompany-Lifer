using System.Windows;
using System.Windows.Interop;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Separator = System.Windows.Controls.Separator;

namespace Youling.Desktop;

public enum VoiceSessionMode { Off, Standby, Conversation }

internal static class PetCommands
{
    public static void Build(Window owner, ContextMenu menu, MenuItem actions, MenuItem input,
        Action<PetCommand> send, Func<PetCommand?> activeMode, Action talk, MenuItem? reduceMotion = null,
        Func<bool>? commonStoryActive = null, Func<VoiceSessionMode>? voiceMode = null)
    {
        menu.Style = (Style)owner.FindResource("SeaMenuStyle");
        var style = (Style)owner.FindResource("PetRowStyle");
        MenuItem Row(string title, string icon, Action? onClick = null, string hint = "")
        {
            var row = new MenuItem { Header = title, Icon = icon, Style = style, InputGestureText = hint };
            if (onClick != null) row.Click += (_, _) => onClick();
            return row;
        }
        MenuItem Command(PetCommand command, string title, string icon, string hint = "")
        {
            var item = Row(title, icon, () => send(command), hint);
            item.Tag = command;
            return item;
        }
        void Divide() => menu.Items.Add(new Separator { Style = (Style)owner.FindResource("PetDivider") });

        var look = Command(PetCommand.LookNow, "看一眼当前窗口", "");
        look.Style = (Style)owner.FindResource("LookStyle");
        menu.Items.Add(look);
        var watch = Row("持续陪伴", "\uE7F4");
        watch.Items.Add(Command(PetCommand.Local, "安静跟随", "\uE72E", "只在本机感知场景，不截图"));
        watch.Items.Add(Command(PetCommand.Share, "只看指定窗口", "\uE8B4", "先预览，确认后仅跟随这个窗口"));
        var automatic = Command(PetCommand.Autonomous, "开启自主看屏", "\uE890");
        watch.Items.Add(automatic);
        menu.Opened += (_, _) =>
        {
            var current = activeMode();
            watch.Header = current switch
            {
                PetCommand.Autonomous => "持续陪伴  ·  自主看屏中",
                PetCommand.Share => "持续陪伴  ·  限定窗口中",
                PetCommand.Local => "持续陪伴  ·  本机跟随中",
                _ => "持续陪伴"
            };
            automatic.Header = current == PetCommand.Autonomous ? "关闭自主看屏" : "开启自主看屏";
            automatic.InputGestureText = current == PetCommand.Autonomous
                ? "停止自动观察并撤销授权" : "授权后跟随前台窗口，适时回应";
        };
        menu.Items.Add(watch);
        var commonStory = Command(PetCommand.CommonStory, "共同故事", "\uE8F1",
            "和鲸鲸一起看故事、拿主意；不会自行选择");
        menu.Opened += (_, _) =>
            commonStory.Header = commonStoryActive?.Invoke() == true ? "共同故事  ·  正在同桌共玩" : "共同故事";
        menu.Items.Add(commonStory);
        var stop = Command(PetCommand.Stop, "停止全部陪伴", "\uE71A");
        stop.ToolTip = "停止语音、共同故事、持续陪伴、看屏与监控任务，并撤销看屏授权";
        menu.Items.Add(stop);
        Divide();

        var wake = Command(PetCommand.OfflineWake, "开启离线唤醒", "\uE720");
        menu.Opened += (_, _) =>
        {
            var mode = voiceMode?.Invoke() ?? VoiceSessionMode.Off;
            wake.Header = mode switch
            {
                VoiceSessionMode.Standby => "关闭离线唤醒",
                VoiceSessionMode.Conversation => "结束语音对话",
                _ => "开启离线唤醒"
            };
            wake.InputGestureText = mode == VoiceSessionMode.Off ? "在吗鲸鲸" : "保留看屏状态";
        };
        menu.Items.Add(wake);
        menu.Items.Add(Row("语音输入", "\uE720", talk));
        input.Style = style;
        input.Icon = "\uE765";
        menu.Items.Add(input);
        actions.Style = style;
        actions.Icon = "\uE899";
        menu.Items.Add(actions);
        var music = Row("QQ 音乐", "\uE8D6");
        music.Items.Add(Command(PetCommand.Music, "帮我选一首", "\uE8B1"));
        music.Items.Add(Command(PetCommand.Next, "换一首", "\uE893"));
        music.Items.Add(Command(PetCommand.Pause, "暂停", "\uE769"));
        music.Items.Add(Command(PetCommand.Resume, "继续播放", "\uE768"));
        music.Items.Add(Command(PetCommand.Status, "这是什么歌？", "\uE946"));
        menu.Items.Add(music);
        menu.Items.Add(Command(PetCommand.Play, "玩猜数字", "\uE7FC"));
        menu.Items.Add(Command(PetCommand.Gomoku, "和鲸鲸下五子棋", "\uE8F1", "你执黑先行，边下边听鲸鲸嘴硬"));
        Divide();
        var display = Row("桌宠显示", "\uE713");
        var pin = Row("保持置顶", "\uE718");
        pin.IsCheckable = true;
        pin.IsChecked = owner.Topmost;
        pin.Click += (_, _) => owner.Topmost = pin.IsChecked;
        display.Items.Add(pin);
        if (reduceMotion != null)
        {
            reduceMotion.Style = style;
            reduceMotion.Icon = "\uE916";
            display.Items.Add(reduceMotion);
        }
        menu.Items.Add(display);
        menu.Items.Add(Row("收起伙伴", "\uE921", owner.Close));

        // WM_MOUSEACTIVATE: keep the user's window in front on a right-click.
        // Left-click and text input still activate the pet normally.
        owner.SourceInitialized += (_, _) =>
            HwndSource.FromHwnd(new WindowInteropHelper(owner).Handle)?.AddHook(KeepForeground);
    }

    private static nint KeepForeground(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (!ShouldKeepForeground(message, lParam)) return 0;
        handled = true;
        return 3; // MA_NOACTIVATE
    }

    internal static bool ShouldKeepForeground(int message, nint lParam)
    {
        if (message != 0x0021) return false;
        // For WM_MOUSEACTIVATE, LOWORD(lParam) is the mouse message and
        // HIWORD(lParam) is the hit-test result (e.g. HTCLIENT = 1).
        var value = lParam.ToInt64();
        var mouseMessage = value & 0xffff;
        var hitTest = (value >> 16) & 0xffff;
        return mouseMessage is 0x0204 or 0x0205 && hitTest is 1 or 2;
    }
}
