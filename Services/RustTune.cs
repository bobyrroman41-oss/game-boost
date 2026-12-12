using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace GameBoost.Services;

public static class RustTune
{
    private static readonly Dictionary<string, string> Performance = new(StringComparer.OrdinalIgnoreCase)
    {
        ["effects.ao"] = "False",
        ["effects.bloom"] = "False",
        ["effects.lensdirt"] = "False",
        ["effects.motionblur"] = "False",
        ["effects.shafts"] = "False",
        ["effects.sharpen"] = "False",
        ["effects.vignet"] = "False",
        ["effects.otherplayerslightflares"] = "False",
        ["graphics.volumetric_clouds"] = "0",
        ["graphics.shadowmode"] = "1",
        ["graphics.shadowlights"] = "0",
        ["graphics.contactshadows"] = "False",
        ["graphics.drawdistance"] = "400",
        ["graphics.lodbias"] = "0.4",
        ["graphics.parallax"] = "0",
        ["graphics.af"] = "1",
        ["graphics.branding"] = "False",
        ["grass.displacement"] = "False",
        ["grass.distance"] = "0",
        ["grass.quality"] = "0",
        ["tree.quality"] = "0",
        ["tree.meshes"] = "0",
        ["decor.quality"] = "0",
        ["water.quality"] = "0",
        ["water.reflections"] = "0",
        ["particle.quality"] = "0",
        ["terrain.quality"] = "0",
        ["mesh.quality"] = "0",
        ["gc.buffer"] = "4096"
    };

    private static double? _previousPowerLimit;

    public static string? FindClientCfg(string? gamePath)
    {
        var fromGame = CfgNear(gamePath);
        if (fromGame is not null)
        {
            return fromGame;
        }

        foreach (var root in SteamRoots())
        {
            var candidate = Path.Combine(root, "steamapps", "common", "Rust", "cfg", "client.cfg");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static string? FindRustClient()
    {
        var cfg = FindClientCfg(null);
        if (cfg is null)
        {
            return null;
        }

        var client = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(cfg)!, "..", "RustClient.exe"));
        return File.Exists(client) ? client : null;
    }

    public static IReadOnlyList<string> Apply(string? gamePath)
    {
        var notes = new List<string>();
        if (Process.GetProcessesByName("RustClient").Length > 0)
        {
            notes.Add("Rust сейчас запущен. Закрой его и нажми Старт снова, иначе игра затрёт новые настройки при выходе.");
        }

        notes.AddRange(MachineTune.Apply(gamePath));
        notes.Add(WriteGraphics(gamePath));
        notes.Add("Память не разгонялась: частоту и напряжение модулей меняют только в BIOS.");
        return notes;
    }

    public static string RestoreGraphics(string? gamePath)
    {
        var cfg = FindClientCfg(gamePath);
        if (cfg is null)
        {
            return "Файл настроек Rust не найден.";
        }

        var backup = cfg + ".gameboost-backup";
        if (!File.Exists(backup))
        {
            return "Запасной копии графики ещё нет.";
        }

        File.Copy(backup, cfg, true);
        return "Графика Rust возвращена из копии.";
    }

    public static string RevertRuntime()
    {
        var notes = new List<string>();
        if (_previousPowerLimit is double watts)
        {
            notes.Add(SetPowerLimit(watts));
            _previousPowerLimit = null;
        }

        notes.AddRange(MachineTune.Revert());
        return notes.Count == 0
            ? "Лимит видеокарты не менялся."
            : string.Join(" ", notes);
    }

    public static string RaiseNvidiaPower() => RaiseGpuPower();

    public static (int Code, string Text) RunTool(string file, string arguments) => Run(file, arguments);

    private static string WriteGraphics(string? gamePath)
    {
        var cfg = FindClientCfg(gamePath);
        if (cfg is null)
        {
            return "Rust не найден. Графика не изменена.";
        }

        var backup = cfg + ".gameboost-backup";
        if (!File.Exists(backup))
        {
            File.Copy(cfg, backup);
        }

        var lines = File.ReadAllLines(cfg).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < lines.Count; i++)
        {
            var key = KeyOf(lines[i]);
            if (key is null || !Performance.TryGetValue(key, out var value))
            {
                continue;
            }

            lines[i] = $"{key} \"{value}\"";
            seen.Add(key);
        }

        foreach (var pair in Performance)
        {
            if (!seen.Contains(pair.Key))
            {
                lines.Add($"{pair.Key} \"{pair.Value}\"");
            }
        }

        var dlss = "";
        if (MachineTune.IsNvidia)
        {
            Upsert(lines, "graphics.dlss", "3");
            dlss = " DLSS переведён в режим производительности.";
        }

        File.WriteAllLines(cfg, lines);
        return "Графика Rust снижена: тени, облака, трава, деревья, лишние эффекты." + dlss;
    }

    private static string RaiseGpuPower()
    {
        var reading = QueryPower();
        if (reading is null)
        {
            return "Видеокарта NVIDIA не ответила, лимит питания не изменён.";
        }

        if (reading.Value.Max <= reading.Value.Current + 0.5)
        {
            return $"Лимит видеокарты уже на потолке драйвера: {reading.Value.Current:0} Вт.";
        }

        _previousPowerLimit ??= reading.Value.Current;
        return SetPowerLimit(reading.Value.Max);
    }

    private static string SetPowerLimit(double watts)
    {
        var smi = FindSmi();
        if (smi is null)
        {
            return "nvidia-smi не найден.";
        }

        var rounded = Math.Round(watts).ToString(CultureInfo.InvariantCulture);
        var (code, text) = Run(smi, $"-pl {rounded}");
        if (code != 0)
        {
            return "Драйвер не дал поднять лимит питания. Запусти GameBoost от имени администратора и нажми Старт ещё раз.";
        }

        return $"Лимит питания видеокарты: {rounded} Вт. Это потолок, который разрешает сам драйвер, без поднятия напряжения.";
    }

    private static (double Current, double Max)? QueryPower()
    {
        var smi = FindSmi();
        if (smi is null)
        {
            return null;
        }

        var (code, text) = Run(smi, "--query-gpu=power.limit,power.max_limit --format=csv,noheader,nounits");
        if (code != 0 || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (line is null)
        {
            return null;
        }

        var parts = line.Split(',');
        if (parts.Length < 2
            || !double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var current)
            || !double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var max))
        {
            return null;
        }

        return (current, max);
    }

    private static string? CfgNear(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
        {
            return null;
        }

        var dir = new DirectoryInfo(Path.GetDirectoryName(gamePath) ?? "");
        while (dir is not null)
        {
            var cfg = Path.Combine(dir.FullName, "cfg", "client.cfg");
            if (File.Exists(cfg))
            {
                return cfg;
            }

            if (dir.Name.Equals("common", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static IEnumerable<string> SteamRoots()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            var vdf = Path.Combine(Environment.GetFolderPath(folder), "Steam", "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf))
            {
                continue;
            }

            foreach (Match match in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
            {
                yield return match.Groups[1].Value.Replace("\\\\", "\\");
            }
        }
    }

    private static void Upsert(List<string> lines, string key, string value)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (string.Equals(KeyOf(lines[i]), key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = $"{key} \"{value}\"";
                return;
            }
        }

        lines.Add($"{key} \"{value}\"");
    }

    private static string? KeyOf(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        var space = trimmed.IndexOf(' ');
        return space <= 0 ? trimmed : trimmed[..space];
    }

    private static string? FindSmi()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            @"C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe"
        };
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            candidates.AddRange(pathEnv.Split(Path.PathSeparator).Select(dir => Path.Combine(dir.Trim(), "nvidia-smi.exe")));
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private static (int Code, string Text) Run(string file, string arguments)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = file,
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    UseShellExecute = false
                }
            };
            process.Start();
            var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            if (!process.WaitForExit(4000))
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // Команда уже завершилась.
                }

                return (-1, text);
            }

            return (process.ExitCode, text);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
