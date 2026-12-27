using System;
using System.Diagnostics;
using System.IO;

namespace NuxieShell;

// Sets the Windows lock screen picture via the same policy key Windows itself reads
// (Settings -> Personalization uses it too, under Enterprise/Education; it also works set
// directly, on any edition). Writing it needs admin rights, which the shell itself doesn't
// have, so a small elevated helper does just this one thing and nothing else.
internal static class LockScreen
{
    private const string Key = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization";

    public static bool Apply(string path)
    {
        if (!File.Exists(path)) return false;
        return Elevate($"reg add \"{Key}\" /v LockScreenImage /t REG_SZ /d \"{path}\" /f");
    }

    public static bool Clear() => Elevate($"reg delete \"{Key}\" /v LockScreenImage /f");

    private static bool Elevate(string command)
    {
        try
        {
            var info = new ProcessStartInfo("cmd.exe", "/c " + command)
            {
                Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true
            };
            using var process = Process.Start(info);
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            // The user said no to the UAC prompt, or something else went wrong either way.
            Program.Log(ex.Message);
            return false;
        }
    }
}
