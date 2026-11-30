using System.ComponentModel;
using System.Windows.Media;

namespace GameBoost.Models;

public sealed class ProcessItem : INotifyPropertyChanged
{
    private bool _isChecked;

    private ImageSource? _icon;

    public required string Name { get; init; }
    public int Count { get; init; }
    public double MemoryMb { get; init; }
    public int[] Pids { get; init; } = [];
    public string? ExePath { get; init; }

    public string Title => Count > 1 ? $"{Name}   ×{Count}" : Name;
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    public string MemoryLabel => MemoryMb >= 1024
        ? $"{MemoryMb / 1024d:0.00} ГБ"
        : $"{MemoryMb:0} МБ";

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
            {
                return;
            }

            _isChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
