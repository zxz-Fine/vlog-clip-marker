using System.IO;
using System.Linq;
using System.Windows;
using ClipMarker.Services;
using ClipMarker.Views;

namespace ClipMarker;

public partial class App : Application
{
    private readonly SingleInstanceIpc _ipc = new();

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

        var payload = ParseArgs(e.Args);

        // 已有宿主进程：把请求转发过去，本进程立即退出（秒开关键）
        if (payload != null && SingleInstanceIpc.TrySendToMain(payload))
        {
            Shutdown();
            return;
        }

        // 本进程成为宿主：启动 IPC server 并常驻，供后续双击复用
        _ipc.MessageReceived += p => Dispatcher.BeginInvoke(() => DispatchPayload(p));
        _ipc.StartServer();

        // 打开初始窗口。无参数时落到主界面。
        if (payload == null)
            new MainWindow(null).Show();
        else
            DispatchPayload(payload, isInitial: true);
    }

    private void DispatchPayload(IpcOpenPayload payload, bool isInitial = false)
    {
        if (payload.Action == "play_file" && File.Exists(payload.Path))
        {
            // 纯播放窗：每次双击开一个新窗，共享已常驻的进程（WPF/libmpv 无需重新加载）
            new PurePlayerWindow(payload.Path).Show();
            return;
        }

        if (payload.Action == "open_dir" || payload.Action == "open_file")
        {
            var main = Current.Windows.OfType<MainWindow>().FirstOrDefault();
            if (main == null)
            {
                main = new MainWindow(isInitial ? payload : null);
                main.Show();
            }
            if (!isInitial) main.HandleIncomingPayload(payload);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _ipc.Dispose();
        base.OnExit(e);
    }

    private static IpcOpenPayload? ParseArgs(string[] args)
    {
        // 双击 mp4 / --play <file> → 纯播放窗
        if (args.Length >= 2 && args[0] == "--play" && File.Exists(args[1]))
            return new IpcOpenPayload { Action = "play_file", Path = args[1] };
        if (args.Length == 1 && File.Exists(args[0]) && !args[0].StartsWith("--"))
            return new IpcOpenPayload { Action = "play_file", Path = args[0] };

        // --main <file> [posMs] → 切入主界面定位
        if (args.Length >= 2 && args[0] == "--main")
        {
            long pos = args.Length >= 3 && long.TryParse(args[2], out var ms) ? ms : 0;
            return new IpcOpenPayload { Action = "open_file", Path = args[1], PositionMs = pos };
        }

        // --dir <dir> → 扫描目录
        if (args.Length >= 2 && args[0] == "--dir")
            return new IpcOpenPayload { Action = "open_dir", Path = args[1] };

        return null;
    }
}
