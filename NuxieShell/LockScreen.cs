using System.IO;

namespace NuxieShell;

// Sets the Windows lock screen picture via the same policy key Windows itself reads
// (Settings -> Personalization uses it too, under Enterprise/Education; it also works set
// directly, on any edition). Writing it needs admin rights, which the shell itself doesn't
// have, so a small elevated helper does just this one thing and nothing else.
internal static class LockScreen
{
    private const string Key = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization";

    public static bool Apply(string path) => File.Exists(path) &&
        Admin.Run($"reg add \"{Key}\" /v LockScreenImage /t REG_SZ /d \"{path}\" /f");

    public static bool Clear() => Admin.Run($"reg delete \"{Key}\" /v LockScreenImage /f");
}
