using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ClipMarker.Models;

namespace ClipMarker.Controls;

public partial class FilmstripTimelineControl
{
    private static readonly SolidColorBrush AmberBrush = new(Color.FromRgb(59, 130, 246));   // Active segment: Pro Studio Blue
    private static readonly SolidColorBrush LimeBrush = new(Color.FromRgb(113, 113, 122));   // Inactive segment: Neutral Gray
    private static readonly SolidColorBrush MarkInBrush = new(Color.FromRgb(245, 158, 11));  // Pending Mark-In: Amber
    private static readonly SolidColorBrush PlayheadBrush = new(Color.FromRgb(56, 189, 248));// Sleek Sky-Blue Playhead (Fig.2 style)
    private static readonly SolidColorBrush DarkInk = new(Color.FromRgb(9, 9, 11));

    private void RenderAll()
    {
        RenderRuler();
        RenderFilmOverlay();
        RenderLanes();
        UpdatePlayhead();
    }

    private void RenderRuler()
    {
        RulerCanvas.Children.Clear();
        double w = FilmstripHost.ActualWidth;
        if (w <= 20 || _durationMs <= 0) return;
        int ticks = Math.Max(6, Math.Min(14, (int)(w / 100)));
        for (int i = 0; i <= ticks; i++)
        {
            double ratio = (double)i / ticks;
            double x = ratio * w;
            var tickMark = new Rectangle { Width = 1, Height = 5, Fill = new SolidColorBrush(Color.FromRgb(64, 70, 82)) };
            Canvas.SetLeft(tickMark, x);
            Canvas.SetTop(tickMark, 15);
            RulerCanvas.Children.Add(tickMark);

            var txt = new TextBlock
            {
                Text = VideoItem.FormatMs((long)(ratio * _durationMs)),
                FontFamily = new FontFamily("Consolas"), FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromRgb(118, 125, 140))
            };
            Canvas.SetLeft(txt, i == ticks ? Math.Max(0, x - 36) : x + 3);
            Canvas.SetTop(txt, 0);
            RulerCanvas.Children.Add(txt);
        }
    }

    private void RenderFilmOverlay()
    {
        FilmOverlayCanvas.Children.Clear();
        double w = FilmstripHost.ActualWidth;
        double h = FilmstripHost.ActualHeight;
        if (w <= 10 || h <= 10 || _durationMs <= 0) return;

        // Mark-In indicator flag on filmstrip
        if (_markInMs.HasValue)
        {
            double mx = Math.Clamp(_markInMs.Value / _durationMs * w, 0, w);
            var line = new Rectangle { Width = 2, Height = h, Fill = MarkInBrush, IsHitTestVisible = false };
            Canvas.SetLeft(line, mx);
            FilmOverlayCanvas.Children.Add(line);
        }

        // Active Amber Selection Frame (Fig.2 style)
        var active = _segments.FirstOrDefault(s => s.Id == _selectedSegmentId);
        if (active == null) return;

        double x1 = Math.Clamp(active.StartMs / _durationMs * w, 0, w);
        double x2 = Math.Clamp(active.EndMs / _durationMs * w, 0, w);
        if (x2 < x1 + 30) x2 = Math.Min(w, x1 + 30);
        if (x2 - x1 < 30) x1 = Math.Max(0, x2 - 30);

        var dim = new SolidColorBrush(Color.FromArgb(145, 8, 10, 14));
        if (x1 > 0)
            FilmOverlayCanvas.Children.Add(new Rectangle { Width = x1, Height = h, Fill = dim, IsHitTestVisible = false });
        if (x2 < w)
        {
            var rDim = new Rectangle { Width = Math.Max(0, w - x2), Height = h, Fill = dim, IsHitTestVisible = false };
            Canvas.SetLeft(rDim, x2);
            FilmOverlayCanvas.Children.Add(rDim);
        }

        var frame = new Border
        {
            Width = Math.Max(30, x2 - x1), Height = h,
            BorderBrush = AmberBrush, BorderThickness = new Thickness(0, 3, 0, 3),
            Background = new SolidColorBrush(Color.FromArgb(28, 59, 130, 246)),
            CornerRadius = new CornerRadius(6), IsHitTestVisible = false
        };
        Canvas.SetLeft(frame, x1);
        FilmOverlayCanvas.Children.Add(frame);

        var leftH = BuildGrabHandle(14, h, AmberBrush, new CornerRadius(6, 0, 0, 6));
        AttachHandleStart(leftH, active, DragMode.LeftHandle);
        Canvas.SetLeft(leftH, x1);
        FilmOverlayCanvas.Children.Add(leftH);

        var rightH = BuildGrabHandle(14, h, AmberBrush, new CornerRadius(0, 6, 6, 0));
        AttachHandleStart(rightH, active, DragMode.RightHandle);
        Canvas.SetLeft(rightH, Math.Max(x1 + 14, x2 - 14));
        FilmOverlayCanvas.Children.Add(rightH);
    }

    private void UpdatePlayhead()
    {
        PlayheadCanvas.Children.Clear();
        double w = FilmstripHost.ActualWidth;
        double totalH = TimelineRoot.ActualHeight;
        if (w <= 10 || totalH <= 10 || _durationMs <= 0) return;

        double x = Math.Clamp(_currentMs / _durationMs * w, 0, w);

        // Single sleek continuous playhead: top pill knob + one clean vertical hairline
        var knob = new Ellipse { Width = 10, Height = 10, Fill = PlayheadBrush, Stroke = DarkInk, StrokeThickness = 1 };
        Canvas.SetLeft(knob, x - 5);
        Canvas.SetTop(knob, 9);
        PlayheadCanvas.Children.Add(knob);

        var line = new Rectangle { Width = 1.5, Height = Math.Max(20, totalH - 18), Fill = PlayheadBrush };
        Canvas.SetLeft(line, x - 0.75);
        Canvas.SetTop(line, 18);
        PlayheadCanvas.Children.Add(line);
    }
}
