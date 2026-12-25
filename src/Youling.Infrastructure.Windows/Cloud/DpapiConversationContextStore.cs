using System.Security.Cryptography;
using Youling.Application.Expressions;
using Youling.Gateway.Protocol;

namespace Youling.Infrastructure.Windows.Cloud;

/// <summary>
/// 对话工作记忆的当前用户加密存储。只有用户允许长期记忆且不是自动验证模式时才读取或写入。
/// </summary>
public sealed class DpapiConversationContextStore : IConversationContextStore
{
    private readonly string _path;
    private readonly Func<bool> _allowed;

    public DpapiConversationContextStore(string? path = null, Func<bool>? allowed = null)
    {
        _path = path ?? FilePath;
        _allowed = allowed ?? Allowed;
    }

    public static string FilePath => Path.Combine(CloudPreferences.DirectoryPath, "conversation-context.dpapi");

    public byte[]? Load()
    {
        if (!_allowed() || !OperatingSystem.IsWindows() || !File.Exists(_path)) return null;
        var encrypted = File.ReadAllBytes(_path);
        if (encrypted.Length is 0 or > 600_000) return null;
        var clear = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
        try { return clear.ToArray(); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    public void Save(byte[] data)
    {
        if (!_allowed() || !OperatingSystem.IsWindows()) return;
        var encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllBytes(_path, encrypted);
    }

    public void Clear()
    {
        if (OperatingSystem.IsWindows() && File.Exists(_path)) File.Delete(_path);
    }

    private static bool Allowed() => CloudPreferences.Load() is { Enabled: true, AllowMemory: true } &&
        Environment.GetEnvironmentVariable("YOULING_VERIFY") != "1";
}
