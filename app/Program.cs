using GlyphWallpaper.Services;

namespace GlyphWallpaper;

internal static class Program
{
    private const string SingleInstanceMutexName = "Global\\GlyphWallpaper_SingleInstance_Mutex";
    public const string ShowSettingsEventName = "Global\\GlyphWallpaper_ShowSettings_Event";
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    private static void Main(string[] args)
    {
        // Silent 0%-CPU watchdog mode: waits for main process exit and restores native Windows wallpaper
        // if the main process was killed abruptly (Task Manager, TerminateProcess, crash).
        if (args.Length >= 2 &&
            args[0].Equals("--watchdog", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(args[1], out int parentPid))
        {
            DesktopWallpaperHost.RunWatchdogLoop(parentPid);
            return;
        }

        if (args.Any(a => a.Equals("--restore-desktop", StringComparison.OrdinalIgnoreCase)))
        {
            DesktopWallpaperHost.RestoreDesktopWallpaper();
            return;
        }

        // Headless CLI export: --export <input> <output> <preset> <textMode> <theme> <startSec> <durSec> [cellBg] [fontSize] [textAnim] [mediaUnderlay]
        if (args.Length >= 8 && args[0].Equals("--export", StringComparison.OrdinalIgnoreCase))
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            string inPath = args[1];
            string outPath = args[2];
            string preset = args[3];
            string textMode = args[4];
            string theme = args[5];
            double start = double.Parse(args[6], ci);
            double dur = double.Parse(args[7], ci);
            double cellBg = args.Length > 8 ? double.Parse(args[8], ci) : 0.16;
            int fontSize = args.Length > 9 ? int.Parse(args[9], ci) : 13;
            string textAnim = args.Length > 10 ? args[10] : "live_type";
            double mediaUnderlay = args.Length > 11 ? double.Parse(args[11], ci) : 0.0;
            string outMode = Path.GetExtension(outPath).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "png" : "mp4";
            var req = new ExportRequest(
                inPath, outPath, preset, outMode, "cover", theme, textMode, 1 | 2 | 4 | 16, 8,
                textAnim, 1.0, "shadow light pulse matrix cyber flow neon drift", "Consolas", true, cellBg,
                fontSize, 0.04, 1.05, 0.95, 1.18, 1.10, 0.80, 1.55, mediaUnderlay, 0.0, false,
                start, dur, start, false);
            GlyphOfflineExporter.Export(req, null, CancellationToken.None);
            return;
        }

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // Second launch: wake up the running instance and show its Settings window
            try
            {
                if (EventWaitHandle.TryOpenExisting(ShowSettingsEventName, out var ev))
                {
                    using (ev)
                    {
                        ev.Set();
                    }
                }
            }
            catch { }
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
        {
            DesktopWallpaperHost.RestoreDesktopWallpaper();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            DesktopWallpaperHost.RestoreDesktopWallpaper();
            DesktopWallpaperHost.StopDesktopWatchdog();
        };

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, _) =>
        {
            DesktopWallpaperHost.RestoreDesktopWallpaper();
        };

        string? initialVideo = args.FirstOrDefault(a => !a.StartsWith("--") && File.Exists(a));
        Application.Run(new TrayApplicationContext(initialVideo));
    }
}
