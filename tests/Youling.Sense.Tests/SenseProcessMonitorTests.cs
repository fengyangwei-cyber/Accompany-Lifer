using System.Diagnostics;
using Youling.Guard.Supervision;

namespace Youling.Sense.Tests;

public sealed class SenseProcessMonitorTests
{
    [Fact]
    public async Task Monitor_ReturnsWhenTargetExits_WithoutStoppingCaller()
    {
        using var process = Process.Start(
            new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/d /c exit 0",
                CreateNoWindow = true,
                UseShellExecute = false
            })
            ?? throw new InvalidOperationException("Could not start the process-exit test helper.");
        var monitor = new SenseProcessMonitor(
            new SenseProcessSupervisor(),
            probeInterval: TimeSpan.FromMilliseconds(50),
            probeTimeout: TimeSpan.FromMilliseconds(100));

        var result = await monitor.RunAsync(
            process,
            _ => ValueTask.FromResult(true));

        Assert.Equal(ProcessSupervisionResult.TargetExited, result);
    }

    [Fact]
    public async Task Monitor_ForceStopsTargetAfterConsecutiveHealthFailures()
    {
        using var process = Process.Start(
            new ProcessStartInfo
            {
                FileName = "ping.exe",
                Arguments = "-n 30 127.0.0.1",
                CreateNoWindow = true,
                UseShellExecute = false
            })
            ?? throw new InvalidOperationException("Could not start the process-isolation test helper.");
        var monitor = new SenseProcessMonitor(
            new SenseProcessSupervisor(TimeSpan.FromSeconds(2)),
            probeInterval: TimeSpan.FromMilliseconds(20),
            probeTimeout: TimeSpan.FromMilliseconds(50),
            maximumConsecutiveFailures: 2);

        var result = await monitor.RunAsync(
            process,
            _ => ValueTask.FromResult(false));

        Assert.Equal(ProcessSupervisionResult.ForceStoppedAfterHealthFailure, result);
        Assert.True(process.HasExited);
    }
}
