using Youling.Gateway.Protocol;

namespace Youling.Infrastructure.Windows.Audio;

public static class MicrophoneChoice
{
    private static string FileName => Path.Combine(CloudPreferences.DirectoryPath, "microphone.txt");

    public static string Read() => File.Exists(FileName) ? File.ReadAllText(FileName).Trim() : "";
    public static void Save(string id) => CloudPreferences.Write(FileName, System.Text.Encoding.UTF8.GetBytes(id));
}
