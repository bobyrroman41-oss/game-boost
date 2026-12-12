using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameBoost.Services;

public static class MachineTune
{
    public static bool IsNvidia { get; private set; }

    public static IReadOnlyList<string> Apply(string? gamePath = null)
    {
        var machine = Inspect();
        IsNvidia = machine.Gpu == GpuVendor.Nvidia;
        var notes = new List<string> { machine.Summary, PushCpu(machine), RaiseGpu(machine, gamePath) };
        return notes;
    }

    public static IReadOnlyList<string> Revert()
    {
        var restored = 0;
        for (var i = GpuEdits.Count - 1; i >= 0; i--)
        {
            if (Restore(GpuEdits[i]))
            {
                restored++;
            }
        }

        GpuEdits.Clear();
        return restored == 0
            ? []
            : ["Настройки видеокарты, которые меняла программа, возвращены."];
    }

    private static Machine Inspect()
    {
        var onBattery = ReadPower() == 0;
        var cpu = ReadCpu();
        var chips = ReadChips();
        var best = chips.OrderByDescending(Rank).FirstOrDefault();
        var power = onBattery ? "работает от батареи" : "подключён к сети";
        var cpuText = cpu.Vendor switch
        {
            CpuVendor.Intel => $"процессор Intel ({cpu.Name})",
            CpuVendor.Amd => $"процессор AMD ({cpu.Name})",
            _ => $"процессор ({cpu.Name})"
        };
        var gpu = best.Vendor switch
        {
            GpuVendor.Nvidia => $"видеокарта NVIDIA ({best.Name})",
            GpuVendor.Amd when best.Integrated => $"встроенная графика AMD ({best.Name})",
            GpuVendor.Amd => $"видеокарта AMD ({best.Name})",
            GpuVendor.Intel when best.Integrated => $"встроенная графика Intel ({best.Name})",
            GpuVendor.Intel => $"графика Intel ({best.Name})",
            _ => "видеокарта не найдена"
        };
        var extraIgpu = chips
            .Where(chip => chip.Integrated && !(chip.Vendor == best.Vendor && chip.Name == best.Name))
            .Select(chip => chip.Name)
            .Distinct()
            .ToList();
        if (extraIgpu.Count > 0)
        {
            gpu += ". Встроенное видеоядро: " + string.Join(", ", extraIgpu);
        }

        return new Machine(onBattery, cpu.Vendor, cpu.Hybrid, best.Vendor, best.Name, best.Integrated, chips, $"{power}. {cpuText}. {gpu}.");
    }

    private static string PushCpu(Machine machine)
    {
        var onBattery = machine.OnBattery;
        var minOk = WriteProcessor("893dee8e-2bef-41e0-89c6-b55d0929964c", 100, onBattery ? 5 : 100);
        var maxOk = WriteProcessor("bc5038f7-23e0-4960-96da-33abaf5935ec", 100, 100);
        var coresOk = WriteProcessor("0cc5b647-c1df-4637-891a-dec35c318583", 100, onBattery ? 5 : 100);
        var boostOk = WriteProcessor("be337238-0d82-4146-a960-4f3749d470c7", 2, onBattery ? 1 : 2);
        var preferenceOk = WriteProcessor("36687f9e-e3a5-4dbf-b1dc-15eb381c6863", 0, onBattery ? 50 : 0);
        var idleOk = WriteProcessor("5d76a2ca-e8c0-402f-a133-2158492d58ad", onBattery ? 0 : 1, 0);
        var coolOk = WriteProcessor("94d3a615-a899-4ac5-ae2b-e4d8f634367f", 1, 1);
        var busOk = WriteSetting("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, onBattery ? 1 : 0);
        var hybrid = false;
        if (machine.Hybrid)
        {
            var policy = WriteProcessor("7f2f5cfa-f10c-4823-b5e1-e93ae85f46b5", onBattery ? 5 : 2, 5);
            var shortThreads = WriteProcessor("93b8b6dc-0698-4d1c-9ee4-0644e900c85d", onBattery ? 5 : 2, 5);
            WriteProcessor("0cc5b647-c1df-4637-891a-dec35c318584", onBattery ? 5 : 100, 5);
            hybrid = policy && shortThreads;
        }

        if (!minOk || !maxOk || !coresOk || !boostOk || !preferenceOk || !idleOk || !coolOk || !busOk)
        {
            return "Часть настроек процессора Windows не приняла. Напряжение не менялось.";
        }

        if (onBattery)
        {
            return machine.Cpu switch
            {
                CpuVendor.Intel => "Процессор Intel на батарее может ускоряться, но ядра не заперты и простой не запрещён.",
                CpuVendor.Amd => "Процессор AMD на батарее может ускоряться, но ядра не заперты и простой не запрещён.",
                _ => "На батарее процессор может ускоряться, но ядра не заперты и простой не запрещён, чтобы не сажать заряд."
            };
        }

        return machine.Cpu switch
        {
            CpuVendor.Intel when hybrid => "Процессор Intel: ядра не засыпают, шина PCI Express не экономит питание, игровые потоки держатся на производительных ядрах. Напряжение и память не менялись.",
            CpuVendor.Intel => "Процессор Intel: включён потолок штатного ускорения, ядра не засыпают, шина PCI Express не экономит питание. Напряжение и память не менялись.",
            CpuVendor.Amd => "Процессор AMD: включён потолок штатного ускорения, ядра не засыпают, шина PCI Express не экономит питание. Напряжение, PBO и память не менялись.",
            _ => "От сети включён потолок штатного ускорения: ядра не засыпают, шина PCI Express не экономит питание. Напряжение и память не менялись."
        };
    }

    private static string RaiseGpu(Machine machine, string? gamePath)
    {
        var preference = PinGameGpu(gamePath, machine.GpuName, machine.GpuIntegrated);
        if (machine.OnBattery)
        {
            var battery = machine.Chips.Any(chip => chip.Integrated)
                ? "Лимит питания не поднимал: компьютер на батарее. Встроенное видеоядро оставлено в экономичном режиме."
                : "Лимит питания видеокарты не поднимал: компьютер на батарее.";
            return Join(preference, battery);
        }

        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(preference))
        {
            notes.Add(preference);
        }

        if (machine.Gpu == GpuVendor.Nvidia)
        {
            notes.Add(RustTune.RaiseNvidiaPower());
        }

        var chipset = TuneChipsets(machine);
        if (!string.IsNullOrWhiteSpace(chipset))
        {
            notes.Add(chipset);
        }

        return notes.Count == 0 ? "Видеокарту определить не удалось." : string.Join(" ", notes);
    }

    private static string PinGameGpu(string? gamePath, string gpuName, bool integrated)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !File.Exists(gamePath))
        {
            return "";
        }

        const string path = @"Software\Microsoft\DirectX\UserGpuPreferences";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, true);
            if (key is null)
            {
                return "";
            }

            var current = key.GetValue(gamePath) as string;
            var next = WithHighPerformance(current);
            var target = string.IsNullOrWhiteSpace(gpuName)
                ? "видеокарту Windows"
                : integrated ? $"встроенную графику {gpuName}" : gpuName;
            if (string.Equals(current, next, StringComparison.Ordinal))
            {
                return $"Игра уже назначена на {target}.";
            }

            Remember(RegistryHive.CurrentUser, path, gamePath, current, RegistryValueKind.String);
            key.SetValue(gamePath, next, RegistryValueKind.String);
            return $"Игра назначена на {target}.";
        }
        catch
        {
            return "";
        }
    }

    private static readonly string[] IntelSaverNames =
    [
        "EnablePSR",
        "PSR_Feature_Enable",
        "DPSTLevel",
        "Feature_DPS",
        "DisplayPowerSaving",
        "PowerSaverEnabled"
    ];

    private static string TuneChipsets(Machine machine)
    {
        var intelIgpu = Names(machine, GpuVendor.Intel, true);
        var amdIgpu = Names(machine, GpuVendor.Amd, true);
        var amdDiscrete = machine.Chips.Any(chip => chip.Vendor == GpuVendor.Amd && !chip.Integrated);
        if (intelIgpu.Count == 0 && amdIgpu.Count == 0 && !amdDiscrete)
        {
            return machine.Gpu == GpuVendor.Intel
                ? "У графики Intel отдельного лимита питания нет. Частоту и напряжение не менял."
                : "";
        }

        var intelChanged = false;
        var amdIgpuChanged = false;
        var amdDiscreteChanged = false;
        var denied = false;
        const string gpuClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(gpuClass, true);
            if (key is not null)
            {
                foreach (var sub in key.GetSubKeyNames())
                {
                    if (sub.Length != 4 || !sub.All(char.IsDigit))
                    {
                        continue;
                    }

                    using var adapter = key.OpenSubKey(sub, true);
                    if (adapter is null)
                    {
                        continue;
                    }

                    var desc = (adapter.GetValue("DriverDesc")?.ToString() ?? "") + " " + (adapter.GetValue("ProviderName")?.ToString() ?? "");
                    var vendor = Classify(desc);
                    var path = gpuClass + "\\" + sub;
                    if (vendor == GpuVendor.Amd)
                    {
                        var integrated = !IsAmdDiscrete(desc);
                        var changed = SetDword(adapter, path, "EnableUlps", 0)
                            | SetDword(adapter, path, "EnableUlps_NA", 0);
                        if (integrated)
                        {
                            changed |= SetDword(adapter, path, "PP_SclkDeepSleepDisable", 1);
                            amdIgpuChanged |= changed;
                        }
                        else
                        {
                            amdDiscreteChanged |= changed;
                        }
                    }
                    else if (vendor == GpuVendor.Intel && !IsIntelDiscrete(desc))
                    {
                        foreach (var saver in IntelSaverNames)
                        {
                            intelChanged |= SetDword(adapter, path, saver, 0);
                        }
                    }
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            denied = true;
        }
        catch
        {
            denied = false;
        }

        if (denied)
        {
            return "Встроенное видеоядро не переключил: запусти GameBoost от имени администратора. Частоту и напряжение не менял.";
        }

        var lines = new List<string>();
        if (intelIgpu.Count > 0)
        {
            lines.Add(intelChanged
                ? $"Встроенная графика Intel ({string.Join(", ", intelIgpu)}): экономия питания драйвера выключена до отката. Частоту и напряжение не менял."
                : $"Встроенная графика Intel ({string.Join(", ", intelIgpu)}): отдельного лимита питания у драйвера нет, игра может идти на этом видеоядре. Частоту и напряжение не менял.");
        }

        if (amdIgpu.Count > 0)
        {
            lines.Add(amdIgpuChanged
                ? $"Встроенная графика AMD ({string.Join(", ", amdIgpu)}): спящий режим ULPS выключен до отката. Частоту и напряжение не менял."
                : $"Встроенная графика AMD ({string.Join(", ", amdIgpu)}): драйвер не показал ULPS или он уже выключен. Частоту и напряжение не менял.");
        }

        if (amdDiscrete)
        {
            lines.Add(amdDiscreteChanged
                ? "Видеокарта AMD: спящий режим ULPS выключен до отката. Частоту и напряжение Adrenalin не менял."
                : "Видеокарта AMD: спящий режим ULPS уже выключен. Частоту и напряжение не менял.");
        }

        return string.Join(" ", lines);
    }

    private static List<string> Names(Machine machine, GpuVendor vendor, bool integrated) =>
        machine.Chips
            .Where(chip => chip.Vendor == vendor && chip.Integrated == integrated)
            .Select(chip => chip.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static bool SetDword(RegistryKey key, string path, string name, int value)
    {
        if (key.GetValue(name) is not int)
        {
            return false;
        }

        var current = (int)key.GetValue(name)!;
        if (current == value)
        {
            return false;
        }

        Remember(RegistryHive.LocalMachine, path, name, current, RegistryValueKind.DWord);
        key.SetValue(name, value, RegistryValueKind.DWord);
        return true;
    }

    private static void Remember(RegistryHive hive, string path, string name, object? previous, RegistryValueKind kind)
    {
        if (GpuEdits.Exists(slot => slot.Hive == hive && slot.Path == path && slot.Name == name))
        {
            return;
        }

        GpuEdits.Add(new RegSlot(hive, path, name, previous, kind));
    }

    private static bool Restore(RegSlot slot)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(slot.Hive, RegistryView.Registry64);
            using var key = root.CreateSubKey(slot.Path, true);
            if (key is null)
            {
                return false;
            }

            if (slot.Previous is null)
            {
                key.DeleteValue(slot.Name, false);
            }
            else
            {
                key.SetValue(slot.Name, slot.Previous, slot.Kind);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string WithHighPerformance(string? current)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            return "GpuPreference=2;";
        }

        return Regex.IsMatch(current, @"GpuPreference=\d")
            ? Regex.Replace(current, @"GpuPreference=\d+", "GpuPreference=2")
            : current.Trim().TrimEnd(';') + ";GpuPreference=2;";
    }

    private static string Join(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left))
        {
            return right;
        }

        if (string.IsNullOrWhiteSpace(right))
        {
            return left;
        }

        return left + " " + right;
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

    private static (CpuVendor Vendor, string Name, bool Hybrid) ReadCpu()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, Manufacturer FROM Win32_Processor");
            foreach (var entry in searcher.Get())
            {
                using var item = (ManagementObject)entry;
                var name = item["Name"]?.ToString()?.Trim() ?? "процессор";
                var maker = (item["Manufacturer"]?.ToString() ?? "") + " " + name;
                var vendor = maker.Contains("AMD", StringComparison.OrdinalIgnoreCase) || maker.Contains("AuthenticAMD", StringComparison.OrdinalIgnoreCase)
                    ? CpuVendor.Amd
                    : maker.Contains("Intel", StringComparison.OrdinalIgnoreCase) || maker.Contains("GenuineIntel", StringComparison.OrdinalIgnoreCase)
                        ? CpuVendor.Intel
                        : CpuVendor.Other;
                return (vendor, name, vendor == CpuVendor.Intel && IsHybridIntel(name));
            }
        }
        catch
        {
            // Имя процессора останется общим.
        }

        return (CpuVendor.Other, "процессор", false);
    }

    private static bool IsHybridIntel(string name)
    {
        if (name.Contains("Core Ultra", StringComparison.OrdinalIgnoreCase)
            || name.Contains("12th", StringComparison.OrdinalIgnoreCase)
            || name.Contains("13th", StringComparison.OrdinalIgnoreCase)
            || name.Contains("14th", StringComparison.OrdinalIgnoreCase)
            || name.Contains("15th", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Regex.IsMatch(name, @"i[3-9]-1[2-9]\d{3}", RegexOptions.IgnoreCase);
    }

    private static List<GpuChip> ReadChips()
    {
        var chips = new List<GpuChip>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility FROM Win32_VideoController");
            foreach (var entry in searcher.Get())
            {
                using var item = (ManagementObject)entry;
                var name = item["Name"]?.ToString()?.Trim() ?? "";
                if (name.Length == 0 || name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var maker = item["AdapterCompatibility"]?.ToString() ?? "";
                var vendor = Classify(name + " " + maker);
                if (vendor == GpuVendor.Unknown)
                {
                    continue;
                }

                var integrated = vendor switch
                {
                    GpuVendor.Amd => !IsAmdDiscrete(name),
                    GpuVendor.Intel => !IsIntelDiscrete(name),
                    _ => false
                };
                chips.Add(new GpuChip(vendor, name, integrated));
            }
        }
        catch
        {
            // Список видеокарт останется пустым.
        }

        return chips;
    }

    private static bool IsAmdDiscrete(string text) =>
        Regex.IsMatch(text, @"\bRX\b", RegexOptions.IgnoreCase)
        || text.Contains("FirePro", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Instinct", StringComparison.OrdinalIgnoreCase);

    private static bool IsIntelDiscrete(string text) =>
        text.Contains("Arc", StringComparison.OrdinalIgnoreCase)
        && Regex.IsMatch(text, @"\bA\d{3}\b", RegexOptions.IgnoreCase);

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

    private static int Rank(GpuChip chip) => chip.Vendor switch
    {
        GpuVendor.Nvidia => 5,
        GpuVendor.Amd when !chip.Integrated => 4,
        GpuVendor.Intel when !chip.Integrated => 3,
        GpuVendor.Amd => 2,
        GpuVendor.Intel => 1,
        _ => 0
    };

    private static readonly List<RegSlot> GpuEdits = [];

    private readonly record struct GpuChip(GpuVendor Vendor, string Name, bool Integrated);

    private readonly record struct Machine(bool OnBattery, CpuVendor Cpu, bool Hybrid, GpuVendor Gpu, string GpuName, bool GpuIntegrated, IReadOnlyList<GpuChip> Chips, string Summary);

    private readonly record struct RegSlot(RegistryHive Hive, string Path, string Name, object? Previous, RegistryValueKind Kind);

    private enum CpuVendor
    {
        Other,
        Intel,
        Amd
    }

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
