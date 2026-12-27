using System;
using System.Diagnostics;

namespace NuxieShell;

// A one-off elevated command, with its own UAC prompt. The shell itself runs as the
// logged-in user, so anything that touches machine-wide state goes through here instead
// of trying to run the whole process elevated (which would break Winlogon's own rules).
internal static class Admin
{
    public static bool Run(string command)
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
