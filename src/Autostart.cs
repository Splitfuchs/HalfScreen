using System.Diagnostics;
using Microsoft.Win32;

namespace HalfScreen;

/// Start mit Windows ueber HKCU\...\Run (ohne Adminrechte).
/// Wer eine geplante Aufgabe namens "HalfScreen" angelegt hat (z. B. fuer Adminrechte), behaelt diese - dann wird hier nichts geaendert.
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "HalfScreen";

    public static bool HasTask()
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"/query /tn \"{Name}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi)!;
            if (!p.WaitForExit(3000)) return false;
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    public static bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) is string; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
