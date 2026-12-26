using KlarBlock.App;
using KlarBlock.Core;
using KlarBlock.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace KlarBlock;

internal static class Program
{
    /// <summary>
    /// Eine einzige .exe mit drei Rollen:
    ///   --service   Windows-Dienst (läuft als SYSTEM, setzt die Sperre durch)
    ///   --cleanup   vom Deinstaller aufgerufen: Hosts-Einträge und Richtlinien entfernen
    ///   (ohne)      Tray-App des Benutzers: Einrichtung, Nerv-Popup, Werbe-Freigaben, Deinstallation
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var mode = args.FirstOrDefault()?.ToLowerInvariant() ?? "";
        switch (mode)
        {
            case "--service":
                Host.CreateDefaultBuilder(args)
                    .UseWindowsService(o => o.ServiceName = Paths.ServiceName)
                    .ConfigureServices(s => s.AddHostedService<BlockerService>())
                    .Build()
                    .Run();
                return 0;

            case "--cleanup":
                new Engine(Paths.DataDir, new WindowsPlatform()).Cleanup();
                return 0;

            case "--status-only":
                Application.EnableVisualStyles();
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.Run(new StatusForm());
                return 0;

            default:
                return TrayApp.Run(openStatus: mode == "--status");
        }
    }
}

internal static class Paths
{
    public const string ServiceName = "KlarBlock";

    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KlarBlock");

    public static string InstallDir => AppContext.BaseDirectory;

    public static string HostsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    public static string Uninstaller => Path.Combine(InstallDir, "unins000.exe");
}
