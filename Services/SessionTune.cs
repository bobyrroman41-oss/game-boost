using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GameBoost.Services;

public static class SessionTune
{
    private static readonly List<RegSlot> Changes = [];
    private static bool _timerOn;

    public static IReadOnlyList<string> Apply(string? gamePath)
    {
        var notes = new List<string> { ArmTimer() };
        notes.Add(SetDword(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, "Игровой режим Windows включён."));
        notes.Add(SetDword(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1, "Игровой режим разрешён для игр."));
        notes.Add(SetDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0, "Фоновая запись Xbox выключена на время сессии."));
        notes.Add(SetDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, "Захват окна игры выключен."));
        notes.Add(MarkFullscreen(gamePath));
        notes.Add(PreferGameCpu());
        return notes.Where(note => note.Length > 0).ToList();
    }

    public static IReadOnlyList<string> Revert()
    {
        var notes = new List<string>();
        if (_timerOn)
        {
            timeEndPeriod(1);
            _timerOn = false;
            notes.Add("Таймер Windows возвращён.");
        }

        for (var i = Changes.Count - 1; i >= 0; i--)
        {
            notes.Add(Restore(Changes[i]));
        }

        Changes.Clear();
        return notes.Where(note => note.Length > 0).ToList();
    }

    private static string ArmTimer()
    {
        if (_timerOn)
        {
            return "";
        }

        if (timeBeginPeriod(1) != 0)
        {
            return "Таймер Windows оставил как есть.";
        }

        _timerOn = true;
        return "Таймер Windows на время сессии стал чаще. Это убирает часть задержки, а не десятки кадров.";
    }

    private static string MarkFullscreen(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !File.Exists(gamePath))
        {
            return "";
        }

        const string flag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", true)
                ?? throw new InvalidOperationException();
            var current = key.GetValue(gamePath) as string;
            if (current?.Contains(flag, StringComparison.OrdinalIgnoreCase) == true)
            {
                return "Полноэкранные оптимизации Windows для этой игры уже выключены.";
            }

            var next = string.IsNullOrWhiteSpace(current) ? "~ " + flag : current + " " + flag;
            key.SetValue(gamePath, next, RegistryValueKind.String);
            Changes.Add(new RegSlot(RegistryHive.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", gamePath, current, RegistryValueKind.String));
            return "Для файла игры выключены полноэкранные оптимизации Windows.";
        }
        catch
        {
            return "Полноэкранные оптимизации оставил как есть.";
        }
    }

    private static string PreferGameCpu()
    {
        var profile = SetDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 0, "Windows отдаёт игре больше времени процессора.");
        if (profile.Contains("отказано", StringComparison.OrdinalIgnoreCase) || profile.Contains("доступ", StringComparison.OrdinalIgnoreCase))
        {
            return "Долю процессора для игр не изменил: нужно запустить программу от администратора.";
        }

        SetDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority", 8, "");
        SetDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", 6, "");
        SetString(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Scheduling Category", "High");
        SetString(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "SFIO Priority", "High");
        return profile;
    }

    private static string SetDword(RegistryHive hive, string path, string name, int value, string success)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.CreateSubKey(path, true);
            if (key is null)
            {
                return "";
            }

            var old = key.GetValue(name);
            if (old is int current && current == value)
            {
                return "";
            }

            key.SetValue(name, value, RegistryValueKind.DWord);
            Changes.Add(new RegSlot(hive, path, name, old, RegistryValueKind.DWord));
            return success;
        }
        catch (UnauthorizedAccessException)
        {
            return "доступ запрещён";
        }
        catch
        {
            return "";
        }
    }

    private static void SetString(RegistryHive hive, string path, string name, string value)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.CreateSubKey(path, true);
            if (key is null)
            {
                return;
            }

            var old = key.GetValue(name);
            if (old is string current && current == value)
            {
                return;
            }

            key.SetValue(name, value, RegistryValueKind.String);
            Changes.Add(new RegSlot(hive, path, name, old, RegistryValueKind.String));
        }
        catch
        {
            // Без прав администратора эта ветка просто пропускается.
        }
    }

    private static string Restore(RegSlot slot)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(slot.Hive, RegistryView.Registry64);
            using var key = root.CreateSubKey(slot.Path, true);
            if (key is null)
            {
                return "";
            }

            if (slot.Previous is null)
            {
                key.DeleteValue(slot.Name, false);
            }
            else
            {
                key.SetValue(slot.Name, slot.Previous, slot.Kind);
            }

            return "";
        }
        catch
        {
            return "Часть настроек сессии не удалось вернуть.";
        }
    }

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint period);

    private readonly record struct RegSlot(RegistryHive Hive, string Path, string Name, object? Previous, RegistryValueKind Kind);
}
