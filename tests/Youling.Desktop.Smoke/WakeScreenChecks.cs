using System.IO;
using System.Reflection;
using System.Windows.Controls;
using Youling.Desktop;
using Youling.Desktop.Integration;

internal static class WakeScreenChecks
{
    // 不启动窗口 Loaded 流程，不打开真实采集设备或云端服务。
    public static int Run()
    {
        var window = new MainWindow();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = window.GetType();
        void Set(string name, object? value) => type.GetField(name, flags)!.SetValue(window, value);
        void Call(string name, params object[] args) => type.GetMethod(name, flags)!.Invoke(window, args);
        bool Read(string name) => (bool)type.GetProperty(name, flags)!.GetValue(window)!;
        string Text(string name) => ((TextBlock)window.FindName(name)).Text;
        using var voice = new CancellationTokenSource();
        using var screen = new CancellationTokenSource();
        Set("_watch", screen);
        Set("_autonomous", new AutonomousScreenSession(Environment.TickCount64));
        Set("_live", voice);
        Set("_waitingForWake", true);
        Call("UpdateLiveStatus");
        if (!Read("CanComment") || !Read("CanObserveScreen") ||
            !Text("LiveState").Contains("本机待命") || !Text("ScreenState").Contains("自主看屏"))
            throw new InvalidDataException("待机时未能同时开启看屏和提醒。");
        Set("_waitingForWake", false);
        if (Read("CanComment") || !Read("CanObserveScreen"))
            throw new InvalidDataException("正在说话时应保留观察，暂停插话。");
        Set("_waitingForWake", true);
        Call("ToggleWake");
        if (!voice.IsCancellationRequested || screen.IsCancellationRequested ||
            !Text("ScreenState").Contains("自主看屏"))
            throw new InvalidDataException("关闭唤醒误关看屏。");
        using var second = new CancellationTokenSource();
        Set("_live", second);
        Set("_waitingForWake", true);
        Call("StopScene", false);
        if (second.IsCancellationRequested || !Text("LiveState").Contains("本机待命"))
            throw new InvalidDataException("停止看屏误关唤醒。");
        Console.WriteLine("Wake and screen coexistence checks passed.");
        return 0;
    }
}
