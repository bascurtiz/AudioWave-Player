using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AudioWavePlayer.Models;

public sealed class WaveformMarker : INotifyPropertyChanged
{
    private string _name;
    private double _position;
    private TimeSpan _time;
    private int _index;

    public WaveformMarker(Guid id, string name, double position, TimeSpan time, bool isEmbedded = false)
    {
        Id = id;
        _name = name;
        _position = Math.Clamp(position, 0, 1);
        _time = time;
        IsEmbedded = isEmbedded;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid Id { get; }
    public bool IsEmbedded { get; }

    public int Index
    {
        get => _index;
        set
        {
            if (_index == value)
            {
                return;
            }

            _index = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShortcutHint));
        }
    }

    public string ShortcutHint => Index is >= 1 and <= 9 ? $"{Index}" : "•";

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value)
            {
                return;
            }

            _name = value;
            OnPropertyChanged();
        }
    }

    public double Position
    {
        get => _position;
        set
        {
            var clamped = Math.Clamp(value, 0, 1);
            if (Math.Abs(_position - clamped) < 0.000001)
            {
                return;
            }

            _position = clamped;
            OnPropertyChanged();
        }
    }

    public TimeSpan Time
    {
        get => _time;
        set
        {
            if (_time == value)
            {
                return;
            }

            _time = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TimeText));
        }
    }

    public string TimeText => $"{(int)Time.TotalMinutes}:{Time.Seconds:00}.{Time.Milliseconds:000}";

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
