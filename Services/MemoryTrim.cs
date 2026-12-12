using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameBoost.Services;

public static class MemoryTrim
{
    public static string Release(string? gameName)
    {
        var before = ReadUsedMb();
        var trimmed = 0;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.SessionId == 0 || ProcessCatalog.IsProtected(process.ProcessName))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(gameName)
                    && process.ProcessName.Equals(gameName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Shrink(process))
                {
                    trimmed++;
                }
            }
            catch
            {
                // Процесс закрылся между чтением и очисткой.
            }
            finally
            {
                process.Dispose();
            }
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        var cache = PurgeStandby();
        var after = ReadUsedMb();
        var freed = Math.Max(0, before - after);
        var cacheNote = cache
            ? " Кэш неиспользуемых страниц Windows тоже снят."
            : " Кэш Windows оставлен: для него нужны права администратора.";
        return $"Память: сняты неиспользуемые страницы у {trimmed} программ, свободно стало на {freed / 1024d:0.00} ГБ.{cacheNote}";
    }

    private static bool Shrink(Process process)
    {
        var handle = OpenProcess(0x0400 | 0x0100, false, process.Id);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var unlimited = (IntPtr)(-1);
            return SetProcessWorkingSetSize(handle, unlimited, unlimited) || EmptyWorkingSet(handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool PurgeStandby()
    {
        try
        {
            if (!EnablePrivilege("SeProfileSingleProcessPrivilege"))
            {
                return false;
            }

            var command = 4;
            return NtSetSystemInformation(80, ref command, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool EnablePrivilege(string name)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008, out var token))
        {
            return false;
        }

        try
        {
            if (!LookupPrivilegeValue(null, name, out var luid))
            {
                return false;
            }

            var privileges = new TokenPrivileges
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = 0x2
            };
            return AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero)
                && Marshal.GetLastWin32Error() == 0;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private static double ReadUsedMb()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            return 0;
        }

        return (status.TotalPhys - status.AvailPhys) / 1024d / 1024d;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr process);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr token,
        bool disableAll,
        ref TokenPrivileges newState,
        uint bufferLength,
        IntPtr previousState,
        IntPtr returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int @class, ref int info, int length);

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public Luid Luid;
        public uint Attributes;
    }
}
