using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace GameBoost.Services;

public readonly record struct SlowSensors(
    double? CpuTemp,
    string CpuTempNote,
    double? GpuLoad,
    double? GpuTemp,
    string? GpuName);

public sealed class SensorBoard : IDisposable
{
    private readonly object _gate = new();
    private readonly GpuEngineLoad _engines = new();
    private Computer? _computer;
    private bool _libreFailed;
    private bool _nvidiaMissing;
    private DateTime _zoneAt = DateTime.MinValue;
    private (double? Temp, string Note) _zone = (null, "нет датчика");
    private DateTime _nvidiaAt = DateTime.MinValue;
    private (double? Load, double? Temp, string? Name) _nvidia;

    public SlowSensors Read()
    {
        lock (_gate)
        {
            var zone = ReadCpuZone();
            var libre = ReadLibre();
            var load = libre.Load;
            var temp = libre.Temp;
            var name = libre.Name;
            load ??= _engines.Read();
            if (temp is null || string.IsNullOrWhiteSpace(name))
            {
                var nvidia = ReadNvidiaCached();
                temp ??= nvidia.Temp;
                load ??= nvidia.Load;
                name ??= nvidia.Name;
            }

            return new SlowSensors(zone.Temp, zone.Note, load, temp, name);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _engines.Dispose();
            try
            {
                _computer?.Close();
            }
            catch
            {
                // Датчик уже закрыт.
            }
        }
    }

    private (double? Temp, string Note) ReadCpuZone()
    {
        if (DateTime.UtcNow - _zoneAt < TimeSpan.FromSeconds(4))
        {
            return _zone;
        }

        _zoneAt = DateTime.UtcNow;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            double? best = null;
            foreach (var entry in searcher.Get())
            {
                using var obj = (ManagementObject)entry;
                var raw = Convert.ToDouble(obj["CurrentTemperature"], CultureInfo.InvariantCulture);
                var celsius = raw / 10d - 273.15;
                if (celsius is < 15 or > 105)
                {
                    continue;
                }

                best = best is null ? celsius : Math.Max(best.Value, celsius);
            }

            _zone = best is null ? (null, "нет датчика") : (best, "зона платы");
        }
        catch
        {
            _zone = (null, "нет датчика");
        }

        return _zone;
    }

    private (double? Load, double? Temp, string? Name) ReadLibre()
    {
        if (_libreFailed)
        {
            return default;
        }

        try
        {
            _computer ??= OpenComputer();
            if (_computer is null)
            {
                return default;
            }

            double? load = null;
            double? temp = null;
            string? name = null;
            foreach (var hardware in _computer.Hardware)
            {
                Visit(hardware, ref load, ref temp, ref name);
            }

            return (load, temp, name);
        }
        catch
        {
            _libreFailed = true;
            return default;
        }
    }

    private static Computer? OpenComputer()
    {
        var computer = new Computer { IsGpuEnabled = true };
        computer.Open();
        return computer;
    }

    private static void Visit(IHardware hardware, ref double? load, ref double? temp, ref string? name)
    {
        hardware.Update();
        if (IsGpu(hardware.HardwareType))
        {
            name ??= hardware.Name;
            foreach (var sensor in hardware.Sensors)
            {
                if (sensor.Value is not float value)
                {
                    continue;
                }

                if (sensor.SensorType == SensorType.Load && IsGpuLoad(sensor.Name))
                {
                    load = load is null ? value : Math.Max(load.Value, value);
                }

                if (sensor.SensorType == SensorType.Temperature && IsGpuTemp(sensor.Name))
                {
                    temp ??= value;
                }
            }
        }

        foreach (var sub in hardware.SubHardware)
        {
            Visit(sub, ref load, ref temp, ref name);
        }
    }

    private static bool IsGpu(HardwareType type) =>
        type is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    private static bool IsGpuLoad(string name) =>
        name.Contains("Core", StringComparison.OrdinalIgnoreCase)
        || name.Contains("3D", StringComparison.OrdinalIgnoreCase);

    private static bool IsGpuTemp(string name) =>
        name.Contains("Core", StringComparison.OrdinalIgnoreCase)
        || name.Contains("GPU", StringComparison.OrdinalIgnoreCase);

    private (double? Load, double? Temp, string? Name) ReadNvidiaCached()
    {
        if (_nvidiaMissing)
        {
            return _nvidia;
        }

        if (DateTime.UtcNow - _nvidiaAt < TimeSpan.FromSeconds(2))
        {
            return _nvidia;
        }

        _nvidiaAt = DateTime.UtcNow;
        var path = FindNvidiaSmi();
        if (path is null)
        {
            _nvidiaMissing = true;
            return default;
        }

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = path,
                    Arguments = "--query-gpu=name,utilization.gpu,temperature.gpu --format=csv,noheader,nounits",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    StandardOutputEncoding = Encoding.UTF8
                }
            };
            process.Start();
            var text = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(1500))
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // Процесс опроса уже завершился.
                }

                return _nvidia;
            }

            var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(line))
            {
                return _nvidia;
            }

            var parts = line.Trim().Split(',');
            if (parts.Length < 3)
            {
                return _nvidia;
            }

            double? util = double.TryParse(parts[^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedUtil)
                ? parsedUtil
                : null;
            double? temperature = double.TryParse(parts[^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedTemp)
                ? parsedTemp
                : null;
            var gpuName = string.Join(',', parts[..^2]).Trim();
            _nvidia = (util, temperature, gpuName);
            return _nvidia;
        }
        catch
        {
            _nvidiaMissing = true;
            return default;
        }
    }

    private static string? FindNvidiaSmi()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            @"C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe"
        };
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator))
            {
                candidates.Add(Path.Combine(dir.Trim(), "nvidia-smi.exe"));
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private sealed class GpuEngineLoad : IDisposable
    {
        private readonly List<PerformanceCounter> _counters = [];
        private readonly Dictionary<PerformanceCounter, int> _pids = [];
        private int _warm;
        private int _ticks;

        public double? Read()
        {
            try
            {
                _ticks++;
                if (_counters.Count == 0 || _ticks % 6 == 0)
                {
                    Rebuild();
                }

                if (_counters.Count == 0)
                {
                    return null;
                }

                var perPid = new Dictionary<int, float>();
                foreach (var counter in _counters)
                {
                    var value = counter.NextValue();
                    var pid = _pids[counter];
                    if (!perPid.TryGetValue(pid, out var current) || value > current)
                    {
                        perPid[pid] = value;
                    }
                }

                if (_warm < 2)
                {
                    _warm++;
                    return null;
                }

                return Math.Clamp(perPid.Values.Sum(), 0, 100);
            }
            catch
            {
                return null;
            }
        }

        public void Dispose()
        {
            Clear();
        }

        private void Rebuild()
        {
            Clear();
            _warm = 0;
            if (!PerformanceCounterCategory.Exists("GPU Engine"))
            {
                return;
            }

            var category = new PerformanceCounterCategory("GPU Engine");
            foreach (var instance in category.GetInstanceNames())
            {
                if (!instance.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var pid = PidOf(instance);
                if (pid is null)
                {
                    continue;
                }

                try
                {
                    var counter = new PerformanceCounter("GPU Engine", "Utilization Percentage", instance, true);
                    _counters.Add(counter);
                    _pids[counter] = pid.Value;
                }
                catch
                {
                    // Экземпляр счётчика уже исчез.
                }
            }
        }

        private void Clear()
        {
            foreach (var counter in _counters)
            {
                counter.Dispose();
            }

            _counters.Clear();
            _pids.Clear();
        }

        private static int? PidOf(string instance)
        {
            const string marker = "pid_";
            var start = instance.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                return null;
            }

            start += marker.Length;
            var end = instance.IndexOf('_', start);
            if (end < 0 || !int.TryParse(instance[start..end], out var pid))
            {
                return null;
            }

            return pid;
        }
    }
}
