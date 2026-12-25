using Youling.Sense.Capabilities;
using Youling.Sense.Capture;
using Youling.Infrastructure.Windows.Platform;

Console.WriteLine("Youling.Sense architecture host");
Console.WriteLine(WindowsPlatformProbe.Describe());
Console.WriteLine("Capture adapters start disabled and require capability leases.");

await using var coordinator = new CapabilityLeaseCoordinator(
    Array.Empty<ICaptureAdapter>(),
    new SystemSenseClock());
await coordinator.InitializeAsync();
Console.WriteLine("No capture adapter is registered; B0 lease handling is ready for the B1 local IPC transport.");

