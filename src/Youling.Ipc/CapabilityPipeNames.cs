using System.Security.Principal;

namespace Youling.Infrastructure.Windows.Ipc;

public static class CapabilityPipeNames
{
    public const string DefaultNamespaceSuffix = "default";

    public static string CreateCurrentUserCapabilityPipe(string namespaceSuffix = DefaultNamespaceSuffix)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Capability local IPC is supported on Windows only.");
        }

        if (string.IsNullOrWhiteSpace(namespaceSuffix)
            || namespaceSuffix.Length > 48
            || !namespaceSuffix.All(character =>
                char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))
        {
            throw new ArgumentException("Pipe namespace suffix is invalid.", nameof(namespaceSuffix));
        }

        using var identity = WindowsIdentity.GetCurrent();
        var userSid = identity.User?.Value
            ?? throw new InvalidOperationException("The current Windows user has no security identifier.");
        return $"Youling.Sense.Capability.v1.{userSid}.{namespaceSuffix}";
    }
}
