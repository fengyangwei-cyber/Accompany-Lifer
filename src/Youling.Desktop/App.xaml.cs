using System.Windows;

namespace Youling.Desktop;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--setup-cloud"))
        {
            MainWindow = new CloudWindow();
            MainWindow.Show();
            return;
        }

        var petProbe = e.Args.Contains("--pet-probe", StringComparer.OrdinalIgnoreCase);
        var reducedMotion = e.Args.Contains("--reduced-motion", StringComparer.OrdinalIgnoreCase);
        var targetFps = ParseTargetFps(e.Args);
        var autoCloseAfter = ParseAutoCloseAfter(e.Args);
        Window startupWindow = petProbe
            ? new PetWindow(targetFps, reducedMotion, autoCloseAfter)
            : new MainWindow();

        if (startupWindow is PetWindow probe && e.Args.Contains("--check-whale"))
            probe.CheckDefaultWhale();
        MainWindow = startupWindow;
        startupWindow.Show();

        if (!petProbe && autoCloseAfter is { } delay)
        {
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = delay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                startupWindow.Close();
            };
            timer.Start();
        }
    }

    private static int ParseTargetFps(string[] arguments)
    {
        var index = Array.FindIndex(
            arguments,
            argument => argument.Equals("--fps", StringComparison.OrdinalIgnoreCase));
        if (index >= 0 &&
            index + 1 < arguments.Length &&
            int.TryParse(arguments[index + 1], out var fps) &&
            fps is 30 or 60)
        {
            return fps;
        }

        return 30;
    }

    private static TimeSpan? ParseAutoCloseAfter(string[] arguments)
    {
        var index = Array.FindIndex(
            arguments,
            argument => argument.Equals("--auto-close-seconds", StringComparison.OrdinalIgnoreCase));
        if (index >= 0 &&
            index + 1 < arguments.Length &&
            double.TryParse(arguments[index + 1], out var seconds) &&
            seconds is > 0 and <= 3600)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return null;
    }
}

