using System.Runtime.InteropServices;
using System.Windows.Interop;
using ClipMarker.Native;

namespace ClipMarker.Player;

public sealed partial class MpvPlayerHost : HwndHost
{
    private IntPtr _hwnd;
    private IntPtr _mpv;
    private Thread? _eventThread;
    private Thread? _initThread;
    private volatile bool _disposed;
    private string? _pendingFile;
    private long _pendingSeekMs = -1;

    public event Action<double>? PositionChanged;
    public event Action<double>? DurationChanged;
    public event Action<bool>? PauseChanged;
    public event Action? FileLoaded;

    public double CurrentTimeSec { get; private set; }
    public double DurationSec { get; private set; }
    public bool IsPaused { get; private set; }
    public double Speed { get; private set; } = 1.0;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hwndParent,
        IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        const int WS_CHILD = 0x40000000;
        const int WS_VISIBLE = 0x10000000;
        const int WS_CLIPCHILDREN = 0x02000000;
        _hwnd = CreateWindowEx(0, "STATIC", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
            0, 0, 100, 100, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        // 窗口骨架立即返回给 WPF，UI 得以先显示；mpv 初始化（加载 123MB DLL）放后台线程。
        var hwnd = _hwnd;
        _initThread = new Thread(() => InitMpv(hwnd)) { IsBackground = true, Name = "libmpv-init" };
        _initThread.Start();
        return new HandleRef(this, _hwnd);
    }

    private void InitMpv(IntPtr hwnd)
    {
        var mpv = LibMpv.mpv_create();
        if (mpv == IntPtr.Zero) return;

        long wid = hwnd.ToInt64();
        LibMpv.mpv_set_option(mpv, "wid", LibMpv.MpvFormatInt64, ref wid);
        LibMpv.mpv_set_option_string(mpv, "hwdec", "auto-safe");
        LibMpv.mpv_set_option_string(mpv, "hr-seek", "yes");
        LibMpv.mpv_set_option_string(mpv, "keep-open", "yes");
        LibMpv.mpv_set_option_string(mpv, "osc", "no");
        LibMpv.mpv_set_option_string(mpv, "osd-level", "0");
        LibMpv.mpv_set_option_string(mpv, "input-default-bindings", "no");
        LibMpv.mpv_set_option_string(mpv, "input-vo-keyboard", "no");
        LibMpv.mpv_set_option_string(mpv, "demuxer-max-bytes", "64MiB");
        LibMpv.mpv_set_option_string(mpv, "demuxer-max-back-bytes", "32MiB");

        if (LibMpv.mpv_initialize(mpv) < 0)
        {
            LibMpv.mpv_terminate_destroy(mpv);
            return;
        }

        // 竞态：若窗口在初始化期间已关闭，丢弃刚创建的实例，不要泄漏
        lock (_mpvLock)
        {
            if (_disposed)
            {
                LibMpv.mpv_terminate_destroy(mpv);
                return;
            }
            _mpv = mpv;
        }

        LibMpv.mpv_observe_property(mpv, 1, "time-pos", LibMpv.MpvFormatDouble);
        LibMpv.mpv_observe_property(mpv, 2, "duration", LibMpv.MpvFormatDouble);
        LibMpv.mpv_observe_property(mpv, 3, "pause", LibMpv.MpvFormatFlag);

        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "libmpv-events" };
        _eventThread.Start();

        // 兑现排队请求：LoadFile 在 mpv 就绪前调用时把目标暂存，这里补发
        string? pending;
        long pendingSeek;
        lock (_mpvLock)
        {
            pending = _pendingFile;
            pendingSeek = _pendingSeekMs;
            _pendingFile = null;
            _pendingSeekMs = -1;
        }
        if (!string.IsNullOrEmpty(pending))
            LoadFile(pending, pendingSeek);
    }
}
