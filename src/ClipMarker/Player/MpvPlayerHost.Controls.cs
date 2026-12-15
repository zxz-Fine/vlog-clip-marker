using System.Globalization;
using System.Runtime.InteropServices;
using ClipMarker.Native;

namespace ClipMarker.Player;

public sealed partial class MpvPlayerHost
{
    private readonly object _mpvLock = new();

    public void LoadFile(string path, long startMs = -1)
    {
        lock (_mpvLock)
        {
            if (_mpv == IntPtr.Zero)
            {
                _pendingFile = path;
                _pendingSeekMs = startMs;
                return;
            }
            _pendingSeekMs = startMs;
            CurrentTimeSec = startMs > 0 ? startMs / 1000.0 : 0;
            DurationSec = 0; // Reset immediately so old video duration never leaks into new timeline
            // Bug2: 将起点作为 mpv 原生 start 属性入队，紧邻 loadfile，使 seek 成为加载的一部分。
            // 命令队列 FIFO，多次切换时每次 start 都与其 loadfile 相邻配对，不会被后续请求的 start 污染。
            var startSec = startMs > 0
                ? (startMs / 1000.0).ToString("F3", CultureInfo.InvariantCulture)
                : "0";
            LibMpv.CommandAsync(_mpv, "set_property", "start", startSec);
            LibMpv.CommandAsync(_mpv, "loadfile", path, "replace");
            int flag = 0;
            LibMpv.mpv_set_property_async(_mpv, 0, "pause", LibMpv.MpvFormatFlag, ref flag);
        }
    }

    public void Stop()
    {
        lock (_mpvLock)
        {
            if (_mpv != IntPtr.Zero) LibMpv.CommandAsync(_mpv, "stop");
        }
    }

    public void TogglePause() => SetPaused(!IsPaused);

    public void SetPaused(bool paused)
    {
        lock (_mpvLock)
        {
            if (_mpv == IntPtr.Zero) return;
            int flag = paused ? 1 : 0;
            LibMpv.mpv_set_property_async(_mpv, 0, "pause", LibMpv.MpvFormatFlag, ref flag);
        }
    }

    private long _lastFastSeekTick;

    public void SeekAbsolute(double seconds, bool fastKeyframe = false)
    {
        if (seconds < 0) seconds = 0;
        if (fastKeyframe)
        {
            long now = Environment.TickCount64;
            if (now - _lastFastSeekTick < 45) return;
            _lastFastSeekTick = now;
        }
        lock (_mpvLock)
        {
            if (_mpv == IntPtr.Zero) return;
            CurrentTimeSec = seconds;
            var mode = fastKeyframe ? "absolute+keyframes" : "absolute+exact";
            LibMpv.CommandAsync(_mpv, "seek", seconds.ToString("F3", CultureInfo.InvariantCulture), mode);
        }
    }

    public void SeekRelative(double deltaSeconds)
    {
        lock (_mpvLock)
        {
            if (_mpv == IntPtr.Zero) return;
            LibMpv.CommandAsync(_mpv, "seek", deltaSeconds.ToString("F3", CultureInfo.InvariantCulture), "relative+exact");
        }
    }

    public void FrameStep(bool forward)
    {
        lock (_mpvLock)
        {
            if (_mpv == IntPtr.Zero) return;
            LibMpv.CommandAsync(_mpv, forward ? "frame-step" : "frame-back-step");
        }
    }

    public void SetSpeed(double speed)
    {
        lock (_mpvLock)
        {
            if (_mpv == IntPtr.Zero) return;
            Speed = Math.Clamp(speed, 0.25, 4.0);
            double val = Speed;
            LibMpv.mpv_set_property_async(_mpv, 0, "speed", LibMpv.MpvFormatDouble, ref val);
        }
    }

    public void SetVolume(double volume)
    {
        lock (_mpvLock)
        {
            if (_mpv == IntPtr.Zero) return;
            double val = Math.Clamp(volume, 0, 100);
            LibMpv.mpv_set_property_async(_mpv, 0, "volume", LibMpv.MpvFormatDouble, ref val);
        }
    }

    private void EventLoop()
    {
        while (!_disposed && _mpv != IntPtr.Zero)
        {
            try
            {
                var ptr = LibMpv.mpv_wait_event(_mpv, 0.2);
                if (ptr == IntPtr.Zero) continue;
                var ev = Marshal.PtrToStructure<LibMpv.MpvEvent>(ptr);
                if (ev.EventId == LibMpv.MpvEventShutdown) break;

                if (ev.EventId == LibMpv.MpvEventFileLoaded)
                {
                    // Bug2: seek 已由 LoadFile 中入队的 start 属性完成，此处仅通知，不再二次 seek。
                    // 原先基于单值 _pendingSeekMs 的二次 seek 会把后一次切换的目标应用到先加载的视频上。
                    FileLoaded?.Invoke();
                }
                else if (ev.EventId == LibMpv.MpvEventPropertyChange && ev.Data != IntPtr.Zero)
                {
                    var prop = Marshal.PtrToStructure<LibMpv.MpvEventProperty>(ev.Data);
                    if (prop.Data == IntPtr.Zero) continue;
                    if (ev.ReplyUserdata == 1 && prop.Format == LibMpv.MpvFormatDouble)
                    {
                        CurrentTimeSec = Marshal.PtrToStructure<double>(prop.Data);
                        PositionChanged?.Invoke(CurrentTimeSec);
                    }
                    else if (ev.ReplyUserdata == 2 && prop.Format == LibMpv.MpvFormatDouble)
                    {
                        DurationSec = Marshal.PtrToStructure<double>(prop.Data);
                        DurationChanged?.Invoke(DurationSec);
                    }
                    else if (ev.ReplyUserdata == 3 && prop.Format == LibMpv.MpvFormatFlag)
                    {
                        IsPaused = Marshal.ReadInt32(prop.Data) != 0;
                        PauseChanged?.Invoke(IsPaused);
                    }
                }
            }
            catch { }
        }
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        _disposed = true;
        lock (_mpvLock)
        {
            if (_mpv != IntPtr.Zero)
            {
                LibMpv.mpv_terminate_destroy(_mpv);
                _mpv = IntPtr.Zero;
            }
        }
        // 若 init 线程仍在加载 DLL（_mpv 尚未发布），它会检测 _disposed 自行销毁，此处无需等待
        if (hwnd.Handle != IntPtr.Zero) DestroyWindow(hwnd.Handle);
    }
}
