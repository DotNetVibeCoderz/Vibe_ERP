using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using BagusAppGen.Views;
using BagusErp.DevKit;

namespace BagusAppGen;

public sealed class App : Application
{
    public static Texts Texts { get; } = new(typeof(App).Assembly);

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = Settings.Load();
            Texts.Use(settings.UiLanguage);
            UseTheme(settings.Theme);
            var main = new MainViewModel(settings);
            desktop.MainWindow = new MainWindow(main);
            var start = desktop.Args?.FirstOrDefault() ?? settings.LastProject;
            if (Directory.Exists(start)) _ = main.OpenProjectAsync(start);
        }
        base.OnFrameworkInitializationCompleted();
    }

    public static void UseTheme(string theme) => Current!.RequestedThemeVariant = theme switch { "Light" => ThemeVariant.Light, "Dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };
}

/// <summary>The T extension in XAML gives the text in the language of the user.</summary>
public sealed class T(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => App.Texts[text];
}
