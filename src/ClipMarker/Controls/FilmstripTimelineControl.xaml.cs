using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipMarker.Models;

namespace ClipMarker.Controls;

public partial class FilmstripTimelineControl : UserControl
{
    public event Action<double, bool>? SeekRequested; // seconds, isFastDrag
    public event Action<long>? SegmentSelected;
    public event Action<long, long, long>? SegmentRangeChanged; // segId, newStartMs, newEndMs

    private double _durationMs;
    private double _currentMs;
    private List<SegmentItem> _segments = new();
    private long _selectedSegmentId = -1;
    private long? _markInMs;

    private DragMode _dragMode = DragMode.None;
    private SegmentItem? _dragSegment;

    private enum DragMode { None, Scrub, LeftHandle, RightHandle }

    public FilmstripTimelineControl()
    {
        InitializeComponent();
    }

    public void SetDurationMs(double durationMs)
    {
        _durationMs = Math.Max(0, durationMs);
        RenderAll();
    }

    public void SetCurrentMs(double currentMs)
    {
        if (_dragMode != DragMode.None) return; // Don't let async mpv ticks fight active drag
        _currentMs = Math.Max(0, currentMs);
        UpdatePlayhead();
    }

    public void SetMarkInMs(long? markInMs)
    {
        _markInMs = markInMs;
        RenderFilmOverlay();
    }

    public void SetSegments(List<SegmentItem> segments, long selectedSegmentId)
    {
        _segments = segments ?? new();
        _selectedSegmentId = selectedSegmentId;
        RenderAll();
    }

    public void SetFilmstripFrames(IReadOnlyList<string> framePaths)
    {
        FramesGrid.Children.Clear();
        if (framePaths == null || framePaths.Count == 0) return;
        FramesGrid.Columns = framePaths.Count;
        foreach (var path in framePaths)
        {
            if (!File.Exists(path)) continue;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 180;
                bmp.UriSource = new Uri(path);
                bmp.EndInit();
                FramesGrid.Children.Add(new Image { Source = bmp, Stretch = Stretch.UniformToFill, Opacity = 0.9 });
            }
            catch { }
        }
    }

    private void Timeline_SizeChanged(object sender, SizeChangedEventArgs e) => RenderAll();
}
