using PicoFan.Core.Config;

namespace PicoFan.Tray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApplicationContext(args));
    }
}
