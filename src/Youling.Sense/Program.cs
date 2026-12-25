using Youling.Sense.Capabilities;
using Youling.Sense.Capture;
using Youling.Sense.Ipc;
using Youling.Infrastructure.Windows.Platform;

Console.WriteLine("Youling.Sense architecture host");
Console.WriteLine(WindowsPlatformProbe.Describe());
Console.WriteLine("Capture adapters start disabled and require capability leases.");

await using var coordinator = new CapabilityLeaseCoordinator(
    Array.Empty<ICaptureAdapter>(),
    new SystemSenseClock());
await coordinator.InitializeAsync();

if (args is ["--architecture-check"])
{
    _ = new CapabilityLocalIpcServer(coordinator, new SystemSenseClock());
    Console.WriteLine("Current-user local IPC, lease handling, and expiry supervision are configured.");
    return;
}

var pipeServer = new CapabilityLocalIpcServer(coordinator, new SystemSenseClock());
var leaseMonitor = new CapabilityLeaseMonitor(coordinator);
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    shutdown.Cancel();
};
Console.WriteLine("Sense is resident with capture disabled until a valid short lease is received.");

try
{
    await Task.WhenAll(
        pipeServer.RunAsync(shutdown.Token),
        leaseMonitor.RunAsync(shutdown.Token));
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
{
    // 正常退出；不得在日志里输出管道名、用户 SID 或采集内容。
}

