using System.Globalization;
using Avalonia.Data.Converters;
using NetWatchr.Core.Presentation;

namespace NetWatchr.App.ViewModels;

/// <summary>Turns the banner's tone into its style class (info, ready, warn) in XAML.</summary>
public sealed class ToneIs(UpdateBannerTone tone) : IValueConverter
{
    public static readonly ToneIs Info = new(UpdateBannerTone.Info);
    public static readonly ToneIs Ready = new(UpdateBannerTone.Ready);
    public static readonly ToneIs Warn = new(UpdateBannerTone.Warn);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is UpdateBannerTone t && t == tone;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
