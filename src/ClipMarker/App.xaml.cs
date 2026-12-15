using System.IO;
using System.Windows;
using ClipMarker.Services;
using ClipMarker.Views;

namespace ClipMarker;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) =>
        {
            try
            {
                var logDir = Path.Combine(AppContext.BaseDirectory, "data");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "crash.log"), $"[{DateTime.Now:O}] {ex.Exception}\n\n");
            }
            catch { }
            ex.Handled = true;
        };
        var args = e.Args;

        // Mode 1: Pure lightweight player (zero DB / zero library scan)
        if (args.Length >= 2 && args[0] == "--play" && File.Exists(args[1]))
        {
            new PurePlayerWindow(args[1]).Show();
            return;
        }
        if (args.Length == 1 && File.Exists(args[0]) && !args[0].StartsWith("--"))
        {
            new PurePlayerWindow(args[0]).Show();
            return;
        }

        // Mode 2: Main library window (parse optional --main <file> [posMs] or --dir <dir>)
        IpcOpenPayload? initialPayload = null;
        if (args.Length >= 2 && args[0] == "--main")
        {
            long pos = args.Length >= 3 && long.TryParse(args[2], out var ms) ? ms : 0;
            initialPayload = new IpcOpenPayload { Action = "open_file", Path = args[1], PositionMs = pos };
        }
        else if (args.Length >= 2 && args[0] == "--dir")
        {
            initialPayload = new IpcOpenPayload { Action = "open_dir", Path = args[1] };
        }

        if (initialPayload != null && SingleInstanceIpc.TrySendToMain(initialPayload))
        {
            Shutdown();
            return;
        }

        var main = new MainWindow(initialPayload);
        main.Show();
    }
}
