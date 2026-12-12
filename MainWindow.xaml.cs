using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using GameBoost.Models;
using GameBoost.Services;
using Microsoft.Win32;

namespace GameBoost;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly PowerPlanService _power = new();
    private readonly SystemMonitor _monitor = new();
    private readonly SensorBoard _board = new();
    private readonly SettingsStore _store = new();
    private readonly AppIcons _icons = new();
    private readonly DispatcherTimer _timer;
    private readonly UserSettings _settings;
    private readonly List<int> _boostedPids = [];

    private ICollectionView? _processView;
    private RectangleGeometry _iconClip = CreateClip(7);
    private Guid? _savedScheme;
    private bool _sessionActive;
    private bool _busy;
    private bool _suppressSave;
    private bool _uiReady;
    private bool _sensorBusy;
    private bool _closing;
    private int _planTicks = 99;
    private int _pingTick;
    private bool _pingBusy;
    private readonly Queue<double> _cpuHist = new();
    private readonly Queue<double> _pingHist = new();
    private MachineLoad _lastLoad;
    private SlowSensors _lastSensors;

    public ObservableCollection<ProcessItem> Processes { get; } = [];
    public ObservableCollection<string> Journal { get; } = [];

    public RectangleGeometry IconClip
    {
        get => _iconClip;
        private set
        {
            _iconClip = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IconClip)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        _settings = _store.Load();
        Normalize(_settings);
        if (string.IsNullOrWhiteSpace(_settings.GamePath))
        {
            _settings.GamePath = RustTune.FindRustClient();
        }

        ApplyPowerBox.IsChecked = _settings.ApplyPowerPlan;
        CloseMarkedBox.IsChecked = _settings.CloseMarked;
        RestoreExitBox.IsChecked = _settings.RestoreOnExit;
        RustProfileBox.IsChecked = _settings.RustProfile;
        SessionExtrasBox.IsChecked = _settings.SessionExtras;

        ApplyGamePath(_settings.GamePath);
        ApplyLook();
        _processView = System.Windows.Data.CollectionViewSource.GetDefaultView(Processes);
        _processView.Filter = FilterProcess;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;
        _timer.Start();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(KeepInsideWorkArea);
            FitToWorkArea();
        };
        Loaded += async (_, _) =>
        {
            FitToWorkArea();
            await ReloadProcesses();
            ShowCpuRam(_monitor.Read());
            _ = ReadHardwareNames();
            _uiReady = true;
            Log("Панель обновлена. Стиль, обои, звук и оптимизация — в меню слева.");
        };
    }

    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        MaxWidth = area.Width;
        MaxHeight = area.Height;
        if (Width > area.Width)
        {
            Width = area.Width;
        }

        if (Height > area.Height)
        {
            Height = area.Height;
        }

        if (Left < area.Left)
        {
            Left = area.Left;
        }

        if (Top < area.Top)
        {
            Top = area.Top;
        }

        if (Left + Width > area.Right)
        {
            Left = Math.Max(area.Left, area.Right - Width);
        }

        if (Top + Height > area.Bottom)
        {
            Top = Math.Max(area.Top, area.Bottom - Height);
        }
    }

    private IntPtr KeepInsideWorkArea(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int wmGetMinMaxInfo = 0x0024;
        if (msg != wmGetMinMaxInfo)
        {
            return IntPtr.Zero;
        }

        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return IntPtr.Zero;
        }

        var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        limits.MaxPosition.X = info.Work.Left - info.Monitor.Left;
        limits.MaxPosition.Y = info.Work.Top - info.Monitor.Top;
        limits.MaxSize.X = info.Work.Right - info.Work.Left;
        limits.MaxSize.Y = info.Work.Bottom - info.Work.Top;
        Marshal.StructureToPtr(limits, lParam, true);
        handled = true;
        return IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public PointInt Reserved;
        public PointInt MaxSize;
        public PointInt MaxPosition;
        public PointInt MinTrackSize;
        public PointInt MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointInt
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectInt
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public RectInt Monitor;
        public RectInt Work;
        public uint Flags;
    }

    private async void OnTick(object? sender, EventArgs e)
    {
        try
        {
            ShowCpuRam(_monitor.Read());
            if (++_planTicks >= 5)
            {
                _planTicks = 0;
                ShowPlan();
            }

            if (++_pingTick >= 5)
            {
                _pingTick = 0;
                _ = ReadPing();
            }
        }
        catch
        {
            // Следующий такт повторит чтение.
        }

        if (_sensorBusy)
        {
            return;
        }

        _sensorBusy = true;
        try
        {
            var slow = await Task.Run(_board.Read);
            ShowSlow(slow);
        }
        catch
        {
            // Карточки остаются на прошлом значении.
        }
        finally
        {
            _sensorBusy = false;
        }
    }

    private void Home_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        ShowPage(false);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        ShowPage(true);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        var dialog = new OpenFileDialog
        {
            Filter = "Программы (*.exe)|*.exe",
            Title = "Выбери игру"
        };
        var folder = Path.GetDirectoryName(_settings.GamePath);
        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
        {
            dialog.InitialDirectory = folder;
        }

        if (dialog.ShowDialog(this) == true)
        {
            ApplyGamePath(dialog.FileName);
            SaveSettings();
            Log($"Игра: {Path.GetFileName(dialog.FileName)}");
        }
    }

    private void ClearGame_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        ApplyGamePath(null);
        SaveSettings();
        Log("Путь к игре убран.");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        await ReloadProcesses();
    }

    private void Suggest_Click(object sender, RoutedEventArgs e)
    {
        var suggested = new HashSet<string>(ProcessCatalog.SuggestedQuiet, StringComparer.OrdinalIgnoreCase);
        var marked = 0;
        _suppressSave = true;
        try
        {
            foreach (var item in Processes)
            {
                if (suggested.Contains(item.Name) && !item.IsChecked)
                {
                    item.IsChecked = true;
                    marked++;
                }
            }
        }
        finally
        {
            _suppressSave = false;
        }

        UpdateQuietCount();
        SaveSettings();
        Tap();
        Log(marked == 0 ? "Типичный фон сейчас не запущен." : $"Отмечен фон: {marked}.");
    }

    private void ClearChecks_Click(object sender, RoutedEventArgs e)
    {
        _suppressSave = true;
        try
        {
            foreach (var item in Processes)
            {
                item.IsChecked = false;
            }
        }
        finally
        {
            _suppressSave = false;
        }

        UpdateQuietCount();
        SaveSettings();
        Tap();
    }

    private void QuietChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressSave || !_uiReady)
        {
            return;
        }

        Tap();
        UpdateQuietCount();
        SaveSettings();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchWatermark.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _processView?.Refresh();
    }

    private async void Boost_Click(object sender, RoutedEventArgs e) => await RunStart();

    private async void RefreshDash_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        ShowCpuRam(_monitor.Read());
        ShowPlan();
        await ReloadProcesses();
        await ReadPing();
    }

    private async void PingReset_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        if (MessageBox.Show(this, "Очистить кэш DNS и вернуть автонастройку TCP?", "NEX BOOST", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        var dns = await Task.Run(() => RustTune.RunTool("ipconfig", "/flushdns"));
        var tcp = await Task.Run(() => RustTune.RunTool("netsh", "interface tcp set global autotuninglevel=normal"));
        Log(dns.Code == 0 ? "Кэш DNS очищен." : "DNS очистить не удалось.");
        Log(tcp.Code == 0 ? "Автонастройка TCP: normal." : "Автонастройку TCP не изменил. Нужны права администратора.");
    }

    private async void Start_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        await RunStart();
    }

    private async Task RunStart()
    {
        if (_busy)
        {
            return;
        }

        Tap();
        _busy = true;
        PaintOrb();
        RestoreButton.IsEnabled = false;
        try
        {
            if (_settings.ApplyPowerPlan)
            {
                if (!_sessionActive)
                {
                    _savedScheme = await Task.Run(_power.GetActive);
                    var previousName = await Task.Run(() => _power.GetName(_savedScheme!.Value));
                    Log($"Схема была: {previousName}");
                }

                var active = await Task.Run(_power.ActivateHighPerformance);
                var activeName = await Task.Run(() => _power.GetName(active));
                Log($"Включена схема: {activeName}");
            }
            else
            {
                Log("Схема питания не менялась — так задано в меню.");
            }

            var notes = await Task.Run(() => _settings.RustProfile
                ? RustTune.Apply(_settings.GamePath)
                : MachineTune.Apply(_settings.GamePath));
            foreach (var note in notes)
            {
                Log(note);
            }

            if (_settings.SessionExtras)
            {
                var extra = await Task.Run(() => SessionTune.Apply(_settings.GamePath));
                foreach (var note in extra)
                {
                    Log(note);
                }
            }

            var gameName = string.IsNullOrWhiteSpace(_settings.GamePath)
                ? null
                : Path.GetFileNameWithoutExtension(_settings.GamePath);
            if (_settings.CloseMarked)
            {
                var selected = Processes.Where(item => item.IsChecked).ToList();
                var closeResult = await Task.Run(() => ProcessCatalog.Close(selected, gameName));
                foreach (var note in closeResult.Notes)
                {
                    Log(note);
                }

                Log($"Закрыто процессов: {closeResult.Closed}. Не удалось: {closeResult.Failed}.");
            }
            else
            {
                Log("Отмеченные программы оставлены — так задано в меню.");
            }

            if (!string.IsNullOrWhiteSpace(_settings.GamePath) && File.Exists(_settings.GamePath))
            {
                var path = _settings.GamePath;
                var steamAppId = SteamLibrary.FindAppId(path);
                if (steamAppId is not null)
                {
                    Process.Start(new ProcessStartInfo($"steam://rungameid/{steamAppId}")
                    {
                        UseShellExecute = true
                    });
                    Log($"Запуск через Steam ({steamAppId}). Так поднимается Easy Anti-Cheat, и сервер пускает в игру.");
                    await Task.Delay(4000);
                }
                else
                {
                    Process.Start(new ProcessStartInfo(path)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory
                    });
                    Log($"Запуск {Path.GetFileName(path)}. Если сервер пишет про Easy Anti-Cheat, открой игру кнопкой Steam, а не этим файлом.");
                    await Task.Delay(1200);
                }

                RaiseGamePriority(path);
            }
            else if (!string.IsNullOrWhiteSpace(_settings.GamePath))
            {
                Log("Файл игры не найден. Запуск пропущен.");
            }
            else
            {
                Log("Путь к игре пуст. Настроена только система.");
            }

            _sessionActive = true;
            StatusLine.Text = "Компьютер оптимизирован";
            Log("Сессия включена.");
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Сессия не собралась";
            Log("Ошибка: " + ex.Message);
        }
        finally
        {
            _busy = false;
            RestoreButton.IsEnabled = _sessionActive;
            PaintOrb();
            ShowPlan();
            await ReloadProcesses();
        }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !_sessionActive)
        {
            return;
        }

        Tap();
        _busy = true;
        PaintOrb();
        try
        {
            await RestoreSessionAsync();
            StatusLine.Text = "Система возвращена";
            Log("Откат выполнен.");
        }
        catch (Exception ex)
        {
            Log("Откат не завершился: " + ex.Message);
        }
        finally
        {
            _busy = false;
            RestoreButton.IsEnabled = _sessionActive;
            PaintOrb();
            ShowPlan();
        }
    }

    private void Min_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        WindowState = WindowState.Minimized;
    }

    private void Max_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        if (_settings.SoundId != "off")
        {
            await Task.Delay(80);
        }

        await ExitAsync();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_closing)
        {
            _timer.Stop();
            SaveSettings();
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        _ = ExitAsync();
    }

    private void Theme_Click(object sender, RoutedEventArgs e) => ChooseAppearance(sender, id => _settings.ThemeId = id);

    private void Sound_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id })
        {
            return;
        }

        _settings.SoundId = id;
        Tap();
        Mark(SoundChoices, id);
        SaveSettings();
    }

    private void Frame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id })
        {
            return;
        }

        _settings.IconFrame = id;
        UpdateClip();
        Tap();
        Mark(FrameChoices, id);
        SaveSettings();
    }

    private void Emblem_Click(object sender, RoutedEventArgs e) => ChooseAppearance(sender, id => _settings.EmblemId = id);

    private async void ApplyRust_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        var notes = await Task.Run(() => RustTune.Apply(_settings.GamePath));
        foreach (var note in notes)
        {
            Log(note);
        }

        ShowPage(false);
    }

    private void RestoreRust_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        Log(RustTune.RestoreGraphics(_settings.GamePath));
    }

    private void Priority_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id })
        {
            return;
        }

        _settings.Priority = id;
        Tap();
        Mark(PriorityChoices, id);
        SaveSettings();
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady)
        {
            return;
        }

        _settings.ApplyPowerPlan = ApplyPowerBox.IsChecked == true;
        _settings.CloseMarked = CloseMarkedBox.IsChecked == true;
        _settings.RestoreOnExit = RestoreExitBox.IsChecked == true;
        _settings.RustProfile = RustProfileBox.IsChecked == true;
        _settings.SessionExtras = SessionExtrasBox.IsChecked == true;
        Tap();
        SaveSettings();
    }

    private async Task ExitAsync()
    {
        if (_closing || _busy)
        {
            return;
        }

        _closing = true;
        try
        {
            if (_sessionActive && _settings.RestoreOnExit)
            {
                _busy = true;
                PaintOrb();
                await RestoreSessionAsync();
            }
        }
        catch (Exception ex)
        {
            Log("Перед выходом откат не удался: " + ex.Message);
        }

        _busy = false;
        _sessionActive = false;
        _ = Task.Run(() =>
        {
            try
            {
                _board.Dispose();
            }
            catch
            {
                // Окно уже закрывается, датчики можно бросить.
            }
        });
        Close();
    }

    private async Task RestoreSessionAsync()
    {
        var powerNote = await Task.Run(RustTune.RevertRuntime);
        Log(powerNote);
        foreach (var note in await Task.Run(SessionTune.Revert))
        {
            Log(note);
        }

        if (_savedScheme is Guid scheme)
        {
            await Task.Run(() => _power.SetActive(scheme));
            var name = await Task.Run(() => _power.GetName(scheme));
            Log($"Схема питания возвращена: {name}");
        }

        foreach (var pid in _boostedPids.ToArray())
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                process.PriorityClass = ProcessPriorityClass.Normal;
                Log($"Приоритет обычный: {process.ProcessName}");
            }
            catch
            {
                // Игра уже закрыта.
            }
        }

        _boostedPids.Clear();
        _savedScheme = null;
        _sessionActive = false;
    }

    private void RaiseGamePriority(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var matches = Process.GetProcessesByName(name);
        if (matches.Length == 0)
        {
            Log("Процесс игры пока не найден. Если это лаунчер, приоритет мог достаться ему, а не самой игре.");
            return;
        }

        var priority = _settings.Priority == "above" ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.High;
        var label = priority == ProcessPriorityClass.AboveNormal ? "выше обычного" : "высокий";
        foreach (var process in matches)
        {
            try
            {
                process.PriorityClass = priority;
                _boostedPids.Add(process.Id);
                Log($"Приоритет {label}: {process.ProcessName} ({process.Id})");
            }
            catch (Exception ex)
            {
                Log($"Приоритет не изменён у {process.ProcessName}: {ex.Message}");
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    private async Task ReloadProcesses()
    {
        var keep = Processes.Where(item => item.IsChecked).Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (keep.Count == 0)
        {
            keep = _settings.QuietNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        var items = await Task.Run(ProcessCatalog.Load);
        _suppressSave = true;
        try
        {
            Processes.Clear();
            foreach (var item in items)
            {
                item.IsChecked = keep.Contains(item.Name);
                item.Icon = _icons.Load(item.ExePath);
                Processes.Add(item);
            }
        }
        finally
        {
            _suppressSave = false;
        }

        EmptyQuiet.Visibility = Processes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateQuietCount();
        SaveSettings();
    }

    private async void Diagnose_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        Log("Спрашиваю Gemini, есть ли смысл разгонять комплектующие…");
        var facts = $"Процессор {_lastLoad.CpuPercent:0}%, температура {_lastSensors.CpuTemp?.ToString("0") ?? "нет датчика"} ({_lastSensors.CpuTempNote}). "
                    + $"Память {_lastLoad.RamUsedGb:0.0} из {_lastLoad.RamTotalGb:0.0} ГБ. "
                    + $"Видеокарта {GpuNameLabel.Text}, загрузка {(_lastSensors.GpuLoad is double gpu ? $"{gpu:0}%" : "нет данных")}, "
                    + $"температура {(_lastSensors.GpuTemp is double temp ? $"{temp:0}°" : "нет датчика")}. "
                    + "Игра Rust, кадр часто упирается и в процессор, и в видеокарту одновременно.";
        try
        {
            var answer = await GeminiAdvisor.DiagnoseAsync(_settings.GeminiKey, facts);
            foreach (var line in answer.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                Log(line.Trim());
            }
        }
        catch (Exception ex)
        {
            Log("Диагностика не выполнилась: " + ex.Message);
        }
    }

    private async void TrimRam_Click(object sender, RoutedEventArgs e)
    {
        Tap();
        TrimRamButton.IsEnabled = false;
        try
        {
            var game = string.IsNullOrWhiteSpace(_settings.GamePath)
                ? null
                : Path.GetFileNameWithoutExtension(_settings.GamePath);
            var note = await Task.Run(() => MemoryTrim.Release(game));
            Log(note);
            ShowCpuRam(_monitor.Read());
        }
        catch (Exception ex)
        {
            Log("Память не очистилась: " + ex.Message);
        }
        finally
        {
            TrimRamButton.IsEnabled = true;
        }
    }

    private void ShowCpuRam(MachineLoad load)
    {
        _lastLoad = load;
        CpuLabel.Text = $"{load.CpuPercent:0}%";
        CpuMeter.Value = load.CpuPercent;
        RamLabel.Text = $"{load.RamUsedGb:0.0} / {load.RamTotalGb:0.0} ГБ";
        RamMeter.Value = load.RamPercent;
        RamHint.Text = $"{load.RamPercent:0}% занято";
        PushSpark(CpuSpark, _cpuHist, load.CpuPercent);
        UpdateScore(load);
    }

    private void ShowSlow(SlowSensors sensors)
    {
        _lastSensors = sensors;
        CpuTempLabel.Text = Degrees(sensors.CpuTemp);
        CpuTempHint.Text = sensors.CpuTempNote;
        CpuMeter.Foreground = sensors.CpuTemp is >= 85 ? Brushes.OrangeRed : new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97));
        GpuNameLabel.Text = string.IsNullOrWhiteSpace(sensors.GpuName) ? "видеокарта" : sensors.GpuName;
        GpuLabel.Text = sensors.GpuLoad is null ? "—" : $"{sensors.GpuLoad.Value:0}%";
        GpuMeter.Value = sensors.GpuLoad ?? 0;
        GpuMeter.Foreground = sensors.GpuTemp is >= 85 ? Brushes.OrangeRed : new SolidColorBrush(Color.FromRgb(0x3E, 0x8B, 0xFF));
        GpuTempLabel.Text = Degrees(sensors.GpuTemp);
        GpuTempHint.Text = sensors.GpuTemp is null ? "нет датчика" : "ядро";
    }

    private void ShowPlan()
    {
        try
        {
            var scheme = _power.GetActive();
            PlanLabel.Text = _power.GetName(scheme);
        }
        catch
        {
            PlanLabel.Text = "схема не читается";
        }
    }

    private void ApplyLook()
    {
        var theme = ThemeCatalog.Find(_settings.ThemeId);
        ThemeCatalog.Apply(theme);
        ThemeTitle.Text = theme.Title;
        LookLabel.Text = theme.Title;
        Hole.Visibility = Visibility.Collapsed;
        WallpaperHost.Visibility = Visibility.Collapsed;
        ImageSource wallpaper;
        if (_settings.WallpaperId == "custom"
            && !string.IsNullOrWhiteSpace(_settings.WallpaperPath)
            && File.Exists(_settings.WallpaperPath))
        {
            try
            {
                wallpaper = WallpaperStudio.LoadFile(_settings.WallpaperPath);
            }
            catch
            {
                wallpaper = WallpaperStudio.Create("nebula", theme.Accent, theme.Window);
            }
        }
        else
        {
            wallpaper = WallpaperStudio.Create(_settings.WallpaperId, theme.Accent, theme.Window);
        }

        WallpaperHost.Background = new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill };
        var accent = theme.Accent;
        EmblemPrism.Source = EmblemFactory.Create("prism", accent);
        EmblemBolt.Source = EmblemFactory.Create("bolt", accent);
        EmblemRing.Source = EmblemFactory.Create("ring", accent);
        EmblemGlyph.Source = EmblemFactory.Create("glyph", accent);
        var emblem = EmblemFactory.Create(_settings.EmblemId, accent);
        EmblemImage.Source = emblem;
        FramePreview.Source = emblem;
        if (emblem is BitmapSource bitmap)
        {
            Icon = EmblemFactory.ToWindowIcon(bitmap);
        }

        UpdateClip();
        PaintOrb();
        Mark(ThemeChoices, theme.Id);
        Mark(SoundChoices, _settings.SoundId);
        Mark(FrameChoices, _settings.IconFrame);
        Mark(EmblemChoices, _settings.EmblemId);
        Mark(PriorityChoices, _settings.Priority);
        ShowPage(SettingsPage.Visibility == Visibility.Visible);
    }

    private void ChooseAppearance(object sender, Action<string> assign)
    {
        if (sender is not Button { Tag: string id })
        {
            return;
        }

        assign(id);
        Tap();
        ApplyLook();
        SaveSettings();
    }

    private void ShowPage(bool settings)
    {
        MainPage.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        SettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        var on = new SolidColorBrush(Color.FromRgb(0x12, 0x3A, 0x2A));
        HomeButton.Background = settings ? Brushes.Transparent : on;
        SettingsButton.Background = settings ? on : Brushes.Transparent;
        HomeButton.Foreground = Brushes.White;
        SettingsButton.Foreground = Brushes.White;
    }

    private void Mark(Panel panel, string id)
    {
        var accent = (Brush)FindResource("Accent");
        var line = (Brush)FindResource("Line");
        foreach (var button in panel.Children.OfType<Button>())
        {
            var on = string.Equals(button.Tag as string, id, StringComparison.Ordinal);
            button.BorderBrush = on ? accent : line;
            button.BorderThickness = new Thickness(on ? 2 : 1);
        }
    }

    private void UpdateClip()
    {
        var radius = _settings.IconFrame switch
        {
            "circle" => 14d,
            "sharp" => 0d,
            _ => 7d
        };
        IconClip = CreateClip(radius);
    }

    private static RectangleGeometry CreateClip(double radius)
    {
        var clip = new RectangleGeometry(new Rect(0, 0, 28, 28), radius, radius);
        clip.Freeze();
        return clip;
    }

    private void ApplyGamePath(string? path)
    {
        _settings.GamePath = string.IsNullOrWhiteSpace(path) ? null : path;
        if (_settings.GamePath is null)
        {
            GameTitle.Text = "Игра не выбрана";
            GamePathText.Text = "Укажи exe — он откроется вместе с сессией.";
            return;
        }

        GameTitle.Text = Path.GetFileNameWithoutExtension(_settings.GamePath);
        GamePathText.Text = _settings.GamePath;
        GamePathText.ToolTip = _settings.GamePath;
    }

    private void UpdateQuietCount()
    {
        QuietCount.Text = $"отмечено {Processes.Count(item => item.IsChecked)}";
    }

    private bool FilterProcess(object candidate)
    {
        if (candidate is not ProcessItem item || string.IsNullOrWhiteSpace(SearchBox?.Text))
        {
            return true;
        }

        return item.Name.Contains(SearchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private void SaveSettings()
    {
        if (_suppressSave)
        {
            return;
        }

        _settings.QuietNames = Processes.Where(item => item.IsChecked).Select(item => item.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _store.Save(_settings);
    }

    private void Log(string message)
    {
        void Write()
        {
            Journal.Add($"{DateTime.Now:HH:mm:ss}  {message}");
            while (Journal.Count > 80)
            {
                Journal.RemoveAt(0);
            }

            if (Journal.Count > 0)
            {
                JournalList.ScrollIntoView(Journal[^1]);
            }
        }

        if (Dispatcher.CheckAccess())
        {
            Write();
        }
        else
        {
            Dispatcher.Invoke(Write);
        }
    }

    private void Tap() => ClickSounds.Play(_settings.SoundId);

    private void PaintOrb()
    {
        OrbTitle.Text = _busy ? "…" : "✓";
        OrbSub.Text = _busy ? "Жди" : "Готово";
        OrbRing.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0xC7, 0x6A));
        OrbRing.BorderBrush = OrbRing.Background;
        OrbTitle.Foreground = Brushes.White;
        OrbSub.Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0xE0, 0xB0));
        Orb.IsHitTestVisible = !_busy;
    }

    private void UpdateScore(MachineLoad load)
    {
        var score = 100;
        if (load.CpuPercent >= 90)
        {
            score -= 20;
        }
        else if (load.CpuPercent >= 70)
        {
            score -= 8;
        }

        if (load.RamPercent >= 90)
        {
            score -= 15;
        }

        if (_lastSensors.CpuTemp is >= 90 || _lastSensors.GpuTemp is >= 88)
        {
            score -= 20;
        }

        if (!_sessionActive)
        {
            score -= 8;
        }

        score = Math.Clamp(score, 0, 100);
        ScoreValue.Text = score.ToString();
        ScoreWord.Text = score >= 85 ? "Отлично" : score >= 70 ? "Нормально" : "Нагрузка";
        var full = Math.PI * 112 / 9;
        ScoreRing.StrokeDashArray = new DoubleCollection { full * score / 100d, full };
    }

    private static void PushSpark(System.Windows.Shapes.Polyline line, Queue<double> history, double value)
    {
        history.Enqueue(value);
        while (history.Count > 32)
        {
            history.Dequeue();
        }

        var points = new PointCollection();
        var width = line.ActualWidth > 10 ? line.ActualWidth : 160;
        var index = 0;
        var count = Math.Max(history.Count - 1, 1);
        foreach (var sample in history)
        {
            var x = width * index / count;
            var y = 32 - Math.Clamp(sample, 0, 100) / 100d * 28;
            points.Add(new Point(x, y));
            index++;
        }

        line.Points = points;
    }

    private async Task ReadPing()
    {
        if (_pingBusy)
        {
            return;
        }

        _pingBusy = true;
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync("1.1.1.1", 1200);
            if (reply.Status == IPStatus.Success)
            {
                PingValue.Text = reply.RoundtripTime.ToString();
                PingLoss.Text = "потери: 0%";
                PushSpark(PingSpark, _pingHist, Math.Min(reply.RoundtripTime, 100));
            }
            else
            {
                PingValue.Text = "—";
                PingLoss.Text = "нет ответа";
            }
        }
        catch
        {
            PingValue.Text = "—";
            PingLoss.Text = "нет ответа";
        }
        finally
        {
            _pingBusy = false;
        }
    }

    private async Task ReadHardwareNames()
    {
        string cpu = "процессор";
        string driver = "драйвер: нет данных";
        await Task.Run(() =>
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
                foreach (var entry in searcher.Get())
                {
                    using var item = (ManagementObject)entry;
                    cpu = item["Name"]?.ToString() ?? cpu;
                    break;
                }
            }
            catch
            {
                // Имя процессора останется общим.
            }

            var (code, text) = RustTune.RunTool("nvidia-smi", "--query-gpu=driver_version --format=csv,noheader");
            if (code == 0 && !string.IsNullOrWhiteSpace(text))
            {
                driver = "драйвер: " + text.Trim().Split('\n')[0].Trim();
            }
        });
        CpuNameLabel.Text = cpu;
        GpuDriverLabel.Text = driver;
    }

    private static string Degrees(double? value) => value is null ? "—" : $"{value.Value:0}°";

    private static void Normalize(UserSettings settings)
    {
        settings.ThemeId = ThemeCatalog.Find(settings.ThemeId).Id;
        if (settings.DesignId is not ("hole" or "panels"))
        {
            settings.DesignId = "hole";
        }
        if (settings.WallpaperId is not ("nebula" or "mesh" or "rings" or "custom"))
        {
            settings.WallpaperId = "nebula";
        }

        if (settings.SoundId is not ("off" or "click" or "tone" or "pulse"))
        {
            settings.SoundId = "click";
        }

        if (settings.IconFrame is not ("round" or "circle" or "sharp"))
        {
            settings.IconFrame = "round";
        }

        if (settings.EmblemId is not ("prism" or "bolt" or "ring" or "glyph"))
        {
            settings.EmblemId = "prism";
        }

        if (settings.Priority is not ("high" or "above"))
        {
            settings.Priority = "high";
        }
    }
}
