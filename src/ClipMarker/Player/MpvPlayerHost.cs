using System.Runtime.InteropServices;
using System.Windows.Interop;
using ClipMarker.Native;

namespace ClipMarker.Player;

public sealed partial class MpvPlayerHost : HwndHost
{
    private IntPtr _hwnd;
    private IntPtr _mpv;
    private Thread? _eventThread;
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

        InitMpv(_hwnd);
        return new HandleRef(this, _hwnd);
    }

    private void InitMpv(IntPtr hwnd)
    {
        _mpv = LibMpv.mpv_create();
        if (_mpv == IntPtr.Zero) return;

        long wid = hwnd.ToInt64();
        LibMpv.mpv_set_option(_mpv, "wid", LibMpv.MpvFormatInt64, ref wid);
        LibMpv.mpv_set_option_string(_mpv, "hwdec", "auto-safe");
        LibMpv.mpv_set_option_string(_mpv, "hr-seek", "yes");
        LibMpv.mpv_set_option_string(_mpv, "keep-open", "yes");
        LibMpv.mpv_set_option_string(_mpv, "osc", "no");
        LibMpv.mpv_set_option_string(_mpv, "osd-level", "0");
        LibMpv.mpv_set_option_string(_mpv, "input-default-bindings", "no");
        LibMpv.mpv_set_option_string(_mpv, "input-vo-keyboard", "no");
        LibMpv.mpv_set_option_string(_mpv, "demuxer-max-bytes", "64MiB");
        LibMpv.mpv_set_option_string(_mpv, "demuxer-max-back-bytes", "32MiB");

        if (LibMpv.mpv_initialize(_mpv) < 0)
        {
            LibMpv.mpv_terminate_destroy(_mpv);
            _mpv = IntPtr.Zero;
            return;
        }

        LibMpv.mpv_observe_property(_mpv, 1, "time-pos", LibMpv.MpvFormatDouble);
        LibMpv.mpv_observe_property(_mpv, 2, "duration", LibMpv.MpvFormatDouble);
        LibMpv.mpv_observe_property(_mpv, 3, "pause", LibMpv.MpvFormatFlag);

        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "libmpv-events" };
        _eventThread.Start();

        if (!string.IsNullOrEmpty(_pendingFile))
        {
            var f = _pendingFile;
            _pendingFile = null;
            LoadFile(f, _pendingSeekMs);
        }
    }
}
