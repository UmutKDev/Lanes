using System.Diagnostics;
using System.Management;
using Lanes.Core;

namespace Lanes.App.Platform;

/// <summary>Finds, starts and brings forward Claude for each account.</summary>
static class ClaudeProcesses
{
    public static List<ClaudeProcess> List()
    {
        var result = new List<ClaudeProcess>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, CommandLine, ExecutablePath FROM Win32_Process WHERE Name = 'claude.exe'");
            foreach (var item in searcher.Get())
            {
                using (item)
                {
                    if (item["CommandLine"] is string line && item["ProcessId"] is uint pid)
                        result.Add(new ClaudeProcess((int)pid, line, item["ExecutablePath"] as string, item["ParentProcessId"] is uint parent ? (int)parent : 0));
                }
            }
        }
        catch (ManagementException) { /* WMI unavailable: nothing is shown as running */ }
        return result;
    }

    public static ClaudeInstallation DetectInstallation()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return ClaudeInstallation.Detect(local, File.Exists, Native.PackageFolder);
    }

    public static int Start(LaunchPlan plan)
    {
        foreach (var dir in plan.DirectoriesToCreate) Directory.CreateDirectory(dir);
        var info = new ProcessStartInfo(plan.Executable)
        {
            UseShellExecute = false,
            // Not the program's folder: Windows couldn't remove the old version of a package while Claude stands in it.
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var arg in plan.Arguments) info.ArgumentList.Add(arg);
        foreach (var name in plan.EnvironmentRemovals) info.Environment.Remove(name);
        foreach (var (name, value) in plan.EnvironmentAdditions) info.Environment[name] = value;
        using var process = Process.Start(info)!;
        return process.Id;
    }
}
