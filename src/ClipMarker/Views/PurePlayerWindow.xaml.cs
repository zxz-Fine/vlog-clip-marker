using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using ClipMarker.Models;
using ClipMarker.Player;
using ClipMarker.Services;
using Wpf.Ui.Controls;

namespace ClipMarker.Views;

public partial class PurePlayerWindow : FluentWindow
{
    private readonly string _filePath;
    private readonly MpvPlayerHost _player = new();
    private bool _isDragging;
    private static readonly double[] Speeds = [1.0, 1.5, 2.0, 3.0, 4.0, 0.5];
    private int _speedIdx;

    public PurePlayerWindow(string filePath)
    {
        InitializeComponent();
        _filePath = Path.GetFullPath(filePath);
        Title = $"{Path.GetFileName(_filePath)} - ClipMarker";
        PlayerTitleBar.Title = Path.GetFileName(_filePath);

        VideoContainer.Child = _player;
        _player.PositionChanged += sec => Dispatcher.BeginInvoke(() =>
        {
            if (!_isDragging && _player.DurationSec > 0) SeekSlider.Value = sec;
            TimeText.Text = $"{VideoItem.FormatMs((long)(sec * 1000))} / {VideoItem.FormatMs((long)(_player.DurationSec * 1000))}";
        });
        _player.DurationChanged += dur => Dispatcher.BeginInvoke(() => SeekSlider.Maximum = Math.Max(dur, 1));
        _player.PauseChanged += paused => Dispatcher.BeginInvoke(() =>
        {
            PlayPauseLabel.Text = paused ? "播放" : "暂停";
            PlayPauseIcon.Symbol = paused ? SymbolRegular.Play20 : SymbolRegular.Pause20;
        });

        Loaded += (_, _) => _player.LoadFile(_filePath);
        Closed += (_, _) => _player.Dispose();
    }

    private void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => _player.TogglePause();

    private void SpeedBtn_Click(object sender, RoutedEventArgs e)
    {
        _speedIdx = (_speedIdx + 1) % Speeds.Length;
        _player.SetSpeed(Speeds[_speedIdx]);
        SpeedBtn.Content = $"{Speeds[_speedIdx]:0.0}x";
    }

    private void SeekSlider_DragStarted(object sender, MouseButtonEventArgs e)
    {
        _isDragging = true;
        SeekSlider.CaptureMouse();
        SeekFromMouse(e, fastKeyframe: false);
        e.Handled = true;
    }

    private void SeekSlider_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isDragging && e.LeftButton == MouseButtonState.Pressed) SeekFromMouse(e, fastKeyframe: true);
    }

    private void SeekSlider_DragCompleted(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        SeekSlider.ReleaseMouseCapture();
        SeekFromMouse(e, fastKeyframe: false);
        e.Handled = true;
    }

    private void SeekFromMouse(MouseEventArgs e, bool fastKeyframe)
    {
        if (SeekSlider.ActualWidth <= 0 || SeekSlider.Maximum <= 0) return;
        double ratio = Math.Clamp(e.GetPosition(SeekSlider).X / SeekSlider.ActualWidth, 0, 1);
        double targetSec = ratio * SeekSlider.Maximum;
        SeekSlider.Value = targetSec;
        TimeText.Text = $"{VideoItem.FormatMs((long)(targetSec * 1000))} / {VideoItem.FormatMs((long)(_player.DurationSec * 1000))}";
        _player.SeekAbsolute(targetSec, fastKeyframe);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsLoaded) _player.SetVolume(e.NewValue);
    }

    private void OpenInMainBtn_Click(object sender, RoutedEventArgs e)
    {
        long posMs = (long)(_player.CurrentTimeSec * 1000);
        var payload = new IpcOpenPayload { Action = "open_file", Path = _filePath, PositionMs = posMs };
        if (!SingleInstanceIpc.TrySendToMain(payload))
        {
            var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(exe))
                Process.Start(new ProcessStartInfo(exe, $"--main \"{_filePath}\" {posMs}") { UseShellExecute = false });
        }
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space or Key.K: _player.TogglePause(); e.Handled = true; break;
            case Key.Left: _player.SeekRelative(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : -5); e.Handled = true; break;
            case Key.Right: _player.SeekRelative(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : 5); e.Handled = true; break;
            case Key.J: _player.SeekRelative(-5); e.Handled = true; break;
            case Key.L: SpeedBtn_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.OemComma: _player.FrameStep(false); e.Handled = true; break;
            case Key.OemPeriod: _player.FrameStep(true); e.Handled = true; break;
            case Key.E: OpenInMainBtn_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.Escape: Close(); e.Handled = true; break;
        }
    }
}
