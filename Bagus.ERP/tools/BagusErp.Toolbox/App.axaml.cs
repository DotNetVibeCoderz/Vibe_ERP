using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace BagusErp.Toolbox.Desktop;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new MainWindow(new ToolboxModel());
        base.OnFrameworkInitializationCompleted();
    }
}

/// <summary>True when the page shown is the one named in the parameter.</summary>
public sealed class PageIs : IValueConverter
{
    public static readonly PageIs Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value, parameter);
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The colour of a tone: critical sindur, warning kunyit, ok daun, info nila.</summary>
public sealed class ToneBrush : IValueConverter
{
    public static readonly ToneBrush Instance = new();
    public static IBrush For(string? tone) => tone switch
    {
        "critical" => new SolidColorBrush(Color.Parse("#C2362F")),
        "warning" => new SolidColorBrush(Color.Parse("#D99A1E")),
        "ok" => new SolidColorBrush(Color.Parse("#2E7D5B")),
        _ => new SolidColorBrush(Color.Parse("#2B59C3"))
    };
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => For(value?.ToString());
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A percentage as the width of a meter of 180 pixels.</summary>
public sealed class Meter : IValueConverter
{
    public static readonly Meter Instance = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Math.Clamp(System.Convert.ToDouble(value, CultureInfo.InvariantCulture), 0, 100) * 1.8;
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
