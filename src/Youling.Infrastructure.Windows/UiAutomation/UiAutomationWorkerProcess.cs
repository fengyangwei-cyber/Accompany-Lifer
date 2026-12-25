using System.Diagnostics;
using System.Reflection;

namespace Youling.Infrastructure.Windows.UiAutomation;

public sealed record UiAutomationWorkerLaunchOptions(
    string ExecutablePath,
    IReadOnlyList<string> Arguments);

public interface IUiAutomationWorkerProcess : IAsyncDisposable
{
    Stream StandardInput { get; }
    Stream StandardOutput { get; }
    bool HasExited { get; }

    void KillEntireTree();
    ValueTask WaitForExitAsync(CancellationToken cancellationToken);
}

public interface IUiAutomationWorkerProcessFactory
{
    IUiAutomationWorkerProcess Start(UiAutomationWorkerLaunchOptions options);
}

public sealed class WindowsUiAutomationWorkerProcessFactory : IUiAutomationWorkerProcessFactory
{
    public IUiAutomationWorkerProcess Start(UiAutomationWorkerLaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var startInfo = new ProcessStartInfo
        {
            FileName = options.ExecutablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        foreach (var argument in options.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the UI Automation worker.");
        return new WindowsUiAutomationWorkerProcess(process);
    }

    private sealed class WindowsUiAutomationWorkerProcess(Process process)
        : IUiAutomationWorkerProcess
    {
        public Stream StandardInput { get; } = process.StandardInput.BaseStream;
        public Stream StandardOutput { get; } = process.StandardOutput.BaseStream;
        public bool HasExited
        {
            get
            {
                try
                {
                    return process.HasExited;
                }
                catch
                {
                    return true;
                }
            }
        }

        public void KillEntireTree()
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // 进程已退出或无法终止时由 Dispose 完成资源回收。
            }
        }

        public ValueTask WaitForExitAsync(CancellationToken cancellationToken) =>
            new(process.WaitForExitAsync(cancellationToken));

        public ValueTask DisposeAsync()
        {
            process.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

public static class UiAutomationWorkerLaunchOptionsFactory
{
    public static UiAutomationWorkerLaunchOptions CreateForCurrentEntryProcess()
    {
        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException(
                "The current Sense entry executable is unavailable.");
        var arguments = new List<string>();
        if (string.Equals(
                Path.GetFileNameWithoutExtension(processPath),
                "dotnet",
                StringComparison.OrdinalIgnoreCase))
        {
            var assemblyPath = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrWhiteSpace(assemblyPath))
            {
                throw new InvalidOperationException(
                    "The current Sense entry assembly is unavailable.");
            }

            arguments.Add(assemblyPath);
        }

        arguments.Add("--uia-probe-worker");
        return new(processPath, arguments);
    }
}
