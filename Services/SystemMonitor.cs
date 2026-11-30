using System.Runtime.InteropServices;

namespace GameBoost.Services;

public readonly record struct MachineLoad(double CpuPercent, double RamUsedGb, double RamTotalGb, double RamPercent);

public sealed class SystemMonitor
{
    private long _lastIdle;
    private long _lastKernel;
    private long _lastUser;
    private bool _hasSample;

    public MachineLoad Read()
    {
        var cpu = ReadCpu();
        var memory = MemoryStatus.Read();
        var used = memory.TotalPhys - memory.AvailPhys;
        var percent = memory.TotalPhys == 0 ? 0 : used * 100d / memory.TotalPhys;
        return new MachineLoad(
            cpu,
            used / 1024d / 1024d / 1024d,
            memory.TotalPhys / 1024d / 1024d / 1024d,
            percent);
    }

    private double ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return 0;
        }

        if (!_hasSample)
        {
            _lastIdle = idle;
            _lastKernel = kernel;
            _lastUser = user;
            _hasSample = true;
            return 0;
        }

        var idleDiff = idle - _lastIdle;
        var total = (kernel - _lastKernel) + (user - _lastUser);
        _lastIdle = idle;
        _lastKernel = kernel;
        _lastUser = user;

        if (total <= 0)
        {
            return 0;
        }

        var busy = total - idleDiff;
        return Math.Clamp(busy * 100d / total, 0, 100);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    private static class MemoryStatus
    {
        public static MEMORYSTATUSEX Read()
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref status))
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }

            return status;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;

            public ulong TotalPhys => ullTotalPhys;
            public ulong AvailPhys => ullAvailPhys;
        }
    }
}
