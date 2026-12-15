using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ClipMarker.Models;

namespace ClipMarker.Controls;

public partial class FilmstripTimelineControl
{
    private void RenderLanes()
    {
        LanesCanvas.Children.Clear();
        double w = FilmstripHost.ActualWidth;
        if (w <= 20 || _durationMs <= 0) { LanesCanvas.Height = 44; return; }
        LanesCanvas.Width = w;

        if (_segments.Count == 0)
        {
            LanesCanvas.Height = 44;
            var empty = new TextBlock
            {
                Text = "点击胶片条任意位置跳转进度 · 按 I 设入点、O 设出点标记片段 · 重叠片段自动竖向分轨展示",
                Foreground = new SolidColorBrush(Color.FromRgb(107, 114, 128)), FontSize = 12
            };
            Canvas.SetLeft(empty, 8);
            Canvas.SetTop(empty, 12);
            LanesCanvas.Children.Add(empty);
            return;
        }

        // Greedy Interval Lane Packing: overlapping segments stack cleanly into separate vertical rows
        var sorted = _segments.OrderBy(s => s.StartMs).ThenBy(s => s.EndMs).ToList();
        var laneEnds = new List<long>();
        var assignments = new List<(SegmentItem Seg, int Lane)>();

        foreach (var seg in sorted)
        {
            int chosen = laneEnds.FindIndex(end => end <= seg.StartMs);
            if (chosen < 0) { chosen = laneEnds.Count; laneEnds.Add(seg.EndMs); }
            else laneEnds[chosen] = seg.EndMs;
            assignments.Add((seg, chosen));
        }

        const double laneH = 34;
        const double laneGap = 6;
        LanesCanvas.Height = Math.Max(44, laneEnds.Count * (laneH + laneGap) + 6);

        for (int k = 0; k < laneEnds.Count; k++)
        {
            var rail = new Border
            {
                Width = w, Height = laneH, CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromRgb(20, 23, 29)), IsHitTestVisible = false
            };
            Canvas.SetTop(rail, k * (laneH + laneGap));
            LanesCanvas.Children.Add(rail);
        }

        foreach (var (seg, lane) in assignments)
        {
            double x1 = Math.Clamp(seg.StartMs / _durationMs * w, 0, w);
            double x2 = Math.Clamp(seg.EndMs / _durationMs * w, 0, w);
            double segW = Math.Max(36, x2 - x1);
            if (x1 + segW > w) x1 = Math.Max(0, w - segW);

            bool isSel = seg.Id == _selectedSegmentId;
            var accent = isSel ? AmberBrush : LimeBrush;
            var bodyBg = isSel ? new SolidColorBrush(Color.FromArgb(56, 59, 130, 246)) : new SolidColorBrush(Color.FromArgb(36, 113, 113, 122));

            var grid = new Grid { Width = segW, Height = laneH };
            const double handleW = 8;
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(handleW) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(handleW) });

            var leftH = BuildGrabHandle(handleW, laneH, accent, new CornerRadius(6, 0, 0, 6));
            var rightH = BuildGrabHandle(handleW, laneH, accent, new CornerRadius(0, 6, 6, 0));
            AttachHandleStart(leftH, seg, DragMode.LeftHandle);
            AttachHandleStart(rightH, seg, DragMode.RightHandle);

            var labelText = BuildSegmentDisplayText(seg);
            var body = new Border
            {
                Background = bodyBg, BorderBrush = accent, BorderThickness = new Thickness(0, 1.5, 0, 1.5),
                Cursor = Cursors.Hand, ToolTip = $"{labelText}\n拖动左右把手调整区间，点击选中",
                Child = new TextBlock
                {
                    Text = labelText, Foreground = Brushes.White, FontSize = 11.5,
                    FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
            body.MouseLeftButtonDown += (_, e) => { SegmentSelected?.Invoke(seg.Id); e.Handled = true; };

            Grid.SetColumn(leftH, 0); Grid.SetColumn(body, 1); Grid.SetColumn(rightH, 2);
            grid.Children.Add(leftH); grid.Children.Add(body); grid.Children.Add(rightH);

            Canvas.SetLeft(grid, x1);
            Canvas.SetTop(grid, lane * (laneH + laneGap));
            LanesCanvas.Children.Add(grid);
        }
    }

    private static string BuildSegmentDisplayText(SegmentItem s)
    {
        var tag = string.IsNullOrWhiteSpace(s.PrimaryTagName) ? "未分类" : s.PrimaryTagName;
        var star = s.Star > 0 ? $" · {s.Star}星" : "";
        var note = string.IsNullOrWhiteSpace(s.Note) ? "" : $" · {s.Note}";
        return $"{tag}  {s.TimeRangeText}{star}{note}";
    }

    private static Border BuildGrabHandle(double w, double h, Brush bg, CornerRadius radius) => new()
    {
        Width = w, Height = h, Background = bg, CornerRadius = radius, Cursor = Cursors.SizeWE,
        Child = new Rectangle { Width = 2, Height = Math.Min(16, h * 0.45), Fill = DarkInk, RadiusX = 1, RadiusY = 1 }
    };

    private void ScrubArea_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode != DragMode.None || _durationMs <= 0) return;
        _dragMode = DragMode.Scrub;
        TimelineRoot.CaptureMouse();
        ApplyMouseDrag(e, isFinal: false, allowExactClick: true);
        e.Handled = true;
    }

    private void AttachHandleStart(UIElement handle, SegmentItem seg, DragMode mode)
    {
        handle.MouseLeftButtonDown += (_, e) =>
        {
            _dragMode = mode;
            _dragSegment = seg;
            _selectedSegmentId = seg.Id;
            TimelineRoot.CaptureMouse(); // Capture on persistent parent so redrawing handles NEVER breaks drag!
            e.Handled = true;
        };
    }

    private void Root_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragMode == DragMode.None || e.LeftButton != MouseButtonState.Pressed) return;
        ApplyMouseDrag(e, isFinal: false, allowExactClick: false);
    }

    private void Root_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None) return;
        ApplyMouseDrag(e, isFinal: true, allowExactClick: true);
        FinishDrag();
        e.Handled = true;
    }

    private void Root_LostCapture(object sender, MouseEventArgs e) => FinishDrag();

    private void ApplyMouseDrag(MouseEventArgs e, bool isFinal, bool allowExactClick)
    {
        double w = FilmstripHost.ActualWidth;
        if (w <= 10 || _durationMs <= 0) return;
        long ms = (long)(Math.Clamp(e.GetPosition(FilmstripHost).X / w, 0, 1) * _durationMs);

        if (_dragMode == DragMode.Scrub)
        {
            _currentMs = ms;
            UpdatePlayhead();
            SeekRequested?.Invoke(_currentMs / 1000.0, !allowExactClick && !isFinal);
        }
        else if (_dragSegment != null)
        {
            const long minDur = 500;
            if (_dragMode == DragMode.LeftHandle)
                _dragSegment.StartMs = Math.Clamp(ms, 0, Math.Max(0, _dragSegment.EndMs - minDur));
            else if (_dragMode == DragMode.RightHandle)
                _dragSegment.EndMs = Math.Clamp(ms, Math.Min((long)_durationMs, _dragSegment.StartMs + minDur), (long)_durationMs);

            _currentMs = _dragMode == DragMode.LeftHandle ? _dragSegment.StartMs : _dragSegment.EndMs;
            RenderFilmOverlay();
            RenderLanes();
            UpdatePlayhead();
            SeekRequested?.Invoke(_currentMs / 1000.0, !isFinal);
        }
    }

    private void FinishDrag()
    {
        var finishedMode = _dragMode;
        var finishedSeg = _dragSegment;
        _dragMode = DragMode.None;
        _dragSegment = null;
        if (TimelineRoot.IsMouseCaptured) TimelineRoot.ReleaseMouseCapture();
        if ((finishedMode == DragMode.LeftHandle || finishedMode == DragMode.RightHandle) && finishedSeg != null)
            SegmentRangeChanged?.Invoke(finishedSeg.Id, finishedSeg.StartMs, finishedSeg.EndMs);
    }
}
