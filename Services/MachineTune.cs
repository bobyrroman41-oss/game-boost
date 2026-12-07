using System.Management;
using System.Runtime.InteropServices;

namespace GameBoost.Services;

public static class MachineTune
{
    public static bool IsNvidia { get; private set; }

    public static IReadOnlyList<string> Apply()
    {
        var machine = Inspect();
        IsNvidia = machine.Vendor == GpuVendor.Nvidia;
        var notes = new List<string> { machine.Summary, PushCpu(machine.OnBattery), RaiseGpu(machine) };
        return notes;
    }

    private static Machine Inspect()
    {
        var onBattery = ReadPower() == 0;
        var (vendor, name) = ReadGpu();
        var power = onBattery ? "работает от батареи" : "подключён к сети";
        var gpu = vendor switch
        {
            GpuVendor.Nvidia => $"видеокарта NVIDIA ({name})",
            GpuVendor.Amd => $"видеокарта AMD ({name})",
            GpuVendor.Intel => $"графика Intel ({name})",
            _ => "отдельная видеокарта не найдена"
        };
        return new Machine(onBattery, vendor, $"{power}. {gpu}.");
    }

    private static string PushCpu(bool onBattery)
    {
        var minPlugged = 100;
        var minBattery = onBattery ? 5 : 100;
        var minOk = WriteProcessor("893dee8e-2bef-41e0-89c6-b55d0929964c", minPlugged, minBattery);
        var maxOk = WriteProcessor("bc5038f7-23e0-4960-96da-33abaf5935ec", 100, 100);
        var coresOk = WriteProcessor("0cc5b647-c1df-4637-891a-dec35c318583", 100, onBattery ? 5 : 100);
        var boostOk = WriteProcessor("be337238-0d82-4146-a960-4f3749d470c7", 2, onBattery ? 1 : 2);
        var preferenceOk = WriteProcessor("36687f9e-e3a5-4dbf-b1dc-15eb381c6863", 0, onBattery ? 50 : 0);
        var idleOk = WriteProcessor("5d76a2ca-e8c0-402f-a133-2158492d58ad", onBattery ? 0 : 1, 0);
        var coolOk = WriteProcessor("94d3a615-a899-4ac5-ae2b-e4d8f634367f", 1, 1);
        var busOk = WriteSetting("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, onBattery ? 1 : 0);
        if (!minOk || !maxOk || !coresOk || !boostOk || !preferenceOk || !idleOk || !coolOk || !busOk)
        {
            return "Часть настроек процессора Windows не приняла. Напряжение не менялось.";
        }

        return onBattery
            ? "На батарее процессор может ускоряться, но ядра не заперты и простой не запрещён, чтобы не сажать заряд."
            : "От сети включён потолок штатного ускорения: ядра не засыпают, шина PCI Express не экономит питание. Напряжение и память не менялись.";
    }

    private static string RaiseGpu(Machine machine)
    {
        if (machine.OnBattery)
        {
            return "Лимит питания видеокарты не поднимал: компьютер на батарее.";
        }

        return machine.Vendor switch
        {
            GpuVendor.Nvidia => RustTune.RaiseNvidiaPower(),
            GpuVendor.Amd => "У AMD потолок питания ставится в Adrenalin. Программа частоту и напряжение не меняет.",
            GpuVendor.Intel => "У встроенной графики Intel отдельного лимита питания нет. Разгон из программы пропущен.",
            _ => "Видеокарту для лимита питания определить не удалось."
        };
    }

    private static bool WriteProcessor(string setting, int plugged, int battery) =>
        WriteSetting("54533251-82be-4824-96c1-47b60b740d00", setting, plugged, battery);

    private static bool WriteSetting(string subgroup, string setting, int plugged, int battery)
    {
        var (ac, _) = RustTune.RunTool("powercfg", $"-setacvalueindex SCHEME_CURRENT {subgroup} {setting} {plugged}");
        var (dc, _) = RustTune.RunTool("powercfg", $"-setdcvalueindex SCHEME_CURRENT {subgroup} {setting} {battery}");
        RustTune.RunTool("powercfg", "-setactive SCHEME_CURRENT");
        return ac == 0 && dc == 0;
    }

    private static byte ReadPower()
    {
        try
        {
            return GetSystemPowerStatus(out var status) ? status.ACLineStatus : (byte)255;
        }
        catch
        {
            return 255;
        }
    }

    private static (GpuVendor Vendor, string Name) ReadGpu()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility FROM Win32_VideoController");
            GpuVendor best = GpuVendor.Unknown;
            var bestName = "";
            foreach (var entry in searcher.Get())
            {
                using var item = (ManagementObject)entry;
                var name = item["Name"]?.ToString() ?? "";
                var maker = item["AdapterCompatibility"]?.ToString() ?? "";
                var blob = name + " " + maker;
                var vendor = Classify(blob);
                if (Rank(vendor) > Rank(best))
                {
                    best = vendor;
                    bestName = name;
                }
            }

            return (best, bestName);
        }
        catch
        {
            return (GpuVendor.Unknown, "");
        }
    }

    private static GpuVendor Classify(string text)
    {
        if (text.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Nvidia;
        }

        if (text.Contains("AMD", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
            || text.Contains("ATI", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Amd;
        }

        if (text.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Intel;
        }

        return GpuVendor.Unknown;
    }

    private static int Rank(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => 3,
        GpuVendor.Amd => 3,
        GpuVendor.Intel => 1,
        _ => 0
    };

    private readonly record struct Machine(bool OnBattery, GpuVendor Vendor, string Summary);

    private enum GpuVendor
    {
        Unknown,
        Intel,
        Amd,
        Nvidia
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }
}
