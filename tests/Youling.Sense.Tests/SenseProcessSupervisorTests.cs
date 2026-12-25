using System.Diagnostics;
using Youling.Guard.Supervision;

namespace Youling.Sense.Tests;

public sealed class SenseProcessSupervisorTests
{
    [Fact]
    public async Task ForceStop_TerminatesUnresponsiveChild_AndSecondCallIsIdempotent()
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
        var supervisor = new SenseProcessSupervisor(TimeSpan.FromSeconds(3));

        Assert.False(process.HasExited);
        var first = await supervisor.ForceStopAsync(process);
        var second = await supervisor.ForceStopAsync(process);

        Assert.Equal(ForceStopResult.ForceStopped, first);
        Assert.Equal(ForceStopResult.AlreadyExited, second);
        Assert.True(process.HasExited);
    }
}
