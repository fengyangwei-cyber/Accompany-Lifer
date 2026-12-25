using System.Diagnostics;
using Youling.Contracts.Capabilities;
using Youling.Guard.Ipc;
using Youling.Guard.Supervision;

if (args is ["--emergency-stop"])
{
    var acknowledgement = await new GuardSenseClient().RequestEmergencyStopAsync();
    if (acknowledgement is null)
    {
        Console.Error.WriteLine("Sense emergency stop could not be confirmed.");
        return 2;
    }

    Console.WriteLine(
        $"Emergency stop: {acknowledgement.Result}; leases stopped={acknowledgement.LeasesStopped}; "
        + $"capture still active={acknowledgement.IsCaptureStillActive}.");
    return acknowledgement.IsCaptureStillActive
        || acknowledgement.Result is CapabilityEmergencyStopResult.CaptureStopFailed
            or CapabilityEmergencyStopResult.RejectedInvalidMessage
            or CapabilityEmergencyStopResult.RejectedUnsupportedVersion
        ? 3
        : 0;
}

if (args is ["--supervise-pid", var pidText] && int.TryParse(pidText, out var pid))
{
    Process process;
    try
    {
        process = Process.GetProcessById(pid);
    }
    catch (ArgumentException)
    {
        Console.Error.WriteLine("The target Sense process does not exist.");
        return 4;
    }

    using (process)
    {
        var client = new GuardSenseClient();
        var monitor = new SenseProcessMonitor(new SenseProcessSupervisor());
        var result = await monitor.RunAsync(
            process,
            async cancellationToken => await client.IsHealthyAsync(cancellationToken));
        Console.WriteLine($"Supervision result: {result}.");
        return result is ProcessSupervisionResult.ForceStopFailed
            or ProcessSupervisionResult.Cancelled
            ? 5
            : 0;
    }
}

Console.WriteLine("Youling.Guard");
Console.WriteLine("Use --emergency-stop or --supervise-pid <pid>.");
return 0;

