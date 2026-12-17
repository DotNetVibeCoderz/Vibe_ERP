using System.Reflection;
using Avalonia;

namespace BagusErp.Toolbox.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Lets installers and scripts check what is installed without a screen.
        if (args is ["--version"])
        {
            Console.WriteLine(typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]);
            return 0;
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
