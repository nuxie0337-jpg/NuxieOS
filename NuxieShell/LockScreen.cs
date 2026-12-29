using System.IO;

namespace NuxieShell;

// Sets the Windows lock screen picture via the same policy key Windows itself reads
// (Settings -> Personalization uses it too, under Enterprise/Education; it also works set
// directly, on any edition). Writing it needs admin rights, which the shell itself doesn't
// have, so a small elevated helper does just this one thing and nothing else.
internal static class LockScreen
{
    private const string Key = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization";

    // Windows only honours this policy once all three values are present: the path (twice,
    // under both names LogonUI has used across versions) and the "status" switch that turns
    // the policy on. Without LockScreenImageStatus=1, LogonUI silently ignores the path and
    // keeps showing its own default picture - which is exactly what was happening before.
    public static bool Apply(string path) => File.Exists(path) &&
        Admin.Run($"reg add \"{Key}\" /v LockScreenImageStatus /t REG_DWORD /d 1 /f & " +
                   $"reg add \"{Key}\" /v LockScreenImagePath /t REG_SZ /d \"{path}\" /f & " +
                   $"reg add \"{Key}\" /v LockScreenImageUrl /t REG_SZ /d \"{path}\" /f");

    public static bool Clear() => Admin.Run($"reg delete \"{Key}\" /v LockScreenImageStatus /f & " +
                                             $"reg delete \"{Key}\" /v LockScreenImagePath /f & " +
                                             $"reg delete \"{Key}\" /v LockScreenImageUrl /f");
}
