using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GameBoost.Models;

namespace GameBoost.Services;

public static class ProcessCatalog
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Secure System", "Memory Compression",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost",
        "dwm", "explorer", "fontdrvhost", "sihost", "taskhostw", "RuntimeBroker",
        "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "ctfmon",
        "dllhost", "conhost", "audiodg", "spoolsv", "MsMpEng", "NisSrv",
        "SecurityHealthService", "SecurityHealthSystray", "GameBoost",
        "ApplicationFrameHost", "TextInputHost", "SystemSettings", "LockApp",
        "WmiPrvSE", "SearchIndexer", "SearchProtocolHost", "SearchFilterHost",
        "unsecapp", "dashost", "backgroundTaskHost", "BackgroundTransferHost",
        "CompPkgSrv", "DataExchangeHost", "UserOOBEBroker", "ShellHost",
        "WidgetService", "Widgets", "PhoneExperienceHost", "MpDefenderCoreService",
        "steam", "steamwebhelper", "steamservice", "EasyAntiCheat", "EasyAntiCheat_EOS",
        "EasyAntiCheat_Setup", "start_protected_game"
    };

    public static bool IsProtected(string name) => Protected.Contains(name);

    public static readonly string[] SuggestedQuiet =
    [
        "Discord", "Spotify", "Telegram", "chrome", "msedge", "opera", "firefox",
        "OneDrive", "Teams", "Slack",
        "XboxGameBar", "GameBar", "GameBarFTServer"
    ];

    public static List<ProcessItem> Load()
    {
        var groups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.SessionId == 0 || process.Id == Environment.ProcessId)
                {
                    continue;
                }

                var name = process.ProcessName;
                if (string.IsNullOrWhiteSpace(name) || Protected.Contains(name))
                {
                    continue;
                }

                var memory = process.WorkingSet64;
                if (!groups.TryGetValue(name, out var group))
                {
                    group = new Group(name);
                    groups.Add(name, group);
                }

                group.Memory += memory;
                group.Pids.Add(process.Id);
                group.ExePath ??= ExecutablePath(process.Id);
            }
            catch
            {
                // Процесс уже завершился или система не отдала его данные.
            }
            finally
            {
                process.Dispose();
            }
        }

        return groups.Values
            .Select(group => new ProcessItem
            {
                Name = group.Name,
                Count = group.Pids.Count,
                MemoryMb = group.Memory / 1024d / 1024d,
                Pids = group.Pids.ToArray(),
                ExePath = group.ExePath
            })
            .OrderByDescending(item => item.MemoryMb)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static (int Closed, int Failed, List<string> Notes) Close(IEnumerable<ProcessItem> items, string? gameName)
    {
        var closed = 0;
        var failed = 0;
        var notes = new List<string>();

        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(gameName)
                && item.Name.Equals(gameName, StringComparison.OrdinalIgnoreCase))
            {
                notes.Add($"{item.Name} оставлен: это выбранная игра.");
                continue;
            }

            if (Protected.Contains(item.Name))
            {
                notes.Add($"{item.Name} пропущен: системный процесс.");
                continue;
            }

            foreach (var pid in item.Pids)
            {
                try
                {
                    using var process = Process.GetProcessById(pid);
                    if (!process.ProcessName.Equals(item.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    process.Kill(entireProcessTree: true);
                    closed++;
                }
                catch
                {
                    failed++;
                }
            }
        }

        return (closed, failed, notes);
    }

    private static string? ExecutablePath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString() : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    private sealed class Group(string name)
    {
        public string Name { get; } = name;
        public long Memory { get; set; }
        public List<int> Pids { get; } = [];
        public string? ExePath { get; set; }
    }
}
