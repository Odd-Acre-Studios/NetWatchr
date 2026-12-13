using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using NetWatchr.Core.Presentation;

namespace NetWatchr.App.ViewModels;

/// <summary>A tone's color: green live, gray ended, amber warned, red lost or failed.</summary>
public sealed class ToneBrush : IValueConverter
{
    public static readonly ToneBrush Instance = new();

    public static readonly IBrush Good = new SolidColorBrush(Color.Parse("#3FD18A"));
    public static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#8A8F98"));
    public static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#E8B339"));
    public static readonly IBrush Bad = new SolidColorBrush(Color.Parse("#F0605A"));

    public static IBrush For(Tone tone) => tone switch
    {
        Tone.Good => Good,
        Tone.Warn => Warn,
        Tone.Bad => Bad,
        _ => Muted,
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Tone tone ? For(tone) : Muted;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
