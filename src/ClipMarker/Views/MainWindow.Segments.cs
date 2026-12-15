using System.IO;
using System.Windows;
using System.Windows.Media;
using ClipMarker.Data;
using ClipMarker.Models;

namespace ClipMarker.Views;

public partial class MainWindow
{
    private void OpenVideo(VideoItem video, long startMs)
    {
        _noteOwnerSegmentId = null;
        _currentVideo = video;
        _currentSegment = null;
        ResetMarkInState();

        TitleVideoName.Text = $"  /  {video.FileName}  ({video.DurationText})";
        ReviewedLabel.Text = video.Reviewed ? "取消已审" : "标为已审";
        SyncInspectorFromCurrentSegment();

        // Immediately sync timeline duration from DB so old video duration NEVER leaks!
        TimelineCtrl.SetDurationMs(video.DurationMs);
        TimelineCtrl.SetCurrentMs(startMs > 0 ? startMs : 0);
        TimelineCtrl.SetFilmstripFrames(Array.Empty<string>());

        if (!File.Exists(video.Path))
        {
            StatusText.Text = $"文件离线或不存在：{video.Path}";
            _player.Stop();
        }
        else
        {
            StatusText.Text = $"正在播放：{video.FileName}";
            _player.LoadFile(video.Path, startMs);
            LoadFilmstripAsync(video);
        }
        RefreshCurrentVideoSegments();
    }

    private void LoadFilmstripAsync(VideoItem video)
    {
        _stripCts?.Cancel();
        _stripCts = new CancellationTokenSource();
        var ct = _stripCts.Token;
        long videoId = video.Id;

        Task.Run(async () =>
        {
            long durMs = video.DurationMs;
            if (durMs <= 0)
            {
                var meta = await _probe.ProbeAsync(video.Path, ct);
                if (meta != null && meta.DurationMs > 0) durMs = meta.DurationMs;
            }
            if (durMs <= 0 || ct.IsCancellationRequested) return;

            var frames = await _probe.GenerateFilmstripFramesAsync(
                video.Path, video.Fingerprint, _settings.CacheDirectory, durMs, 16, ct);
            if (ct.IsCancellationRequested) return;

            _ = Dispatcher.BeginInvoke(() =>
            {
                if (_currentVideo?.Id == videoId)
                {
                    if (_player.DurationSec <= 0) TimelineCtrl.SetDurationMs(durMs);
                    TimelineCtrl.SetFilmstripFrames(frames);
                }
            });
        }, ct);
    }

    private void RefreshCurrentVideoSegments(long selectSegmentId = -1)
    {
        if (_currentVideo == null)
        {
            TimelineCtrl.SetSegments(new List<SegmentItem>(), -1);
            TimelineSummaryText.Text = "0 个已标记片段";
            SyncInspectorFromCurrentSegment();
            return;
        }
        var segs = _db.GetSegmentsForVideo(_currentVideo.Id);
        TimelineSummaryText.Text = $"{segs.Count} 个已标记片段";
        if (selectSegmentId > 0)
            _currentSegment = segs.FirstOrDefault(s => s.Id == selectSegmentId);
        else if (_currentSegment != null)
            _currentSegment = segs.FirstOrDefault(s => s.Id == _currentSegment.Id);

        TimelineCtrl.SetSegments(segs, _currentSegment?.Id ?? -1);
        SyncInspectorFromCurrentSegment();
    }

    private void SelectSegmentById(long segId)
    {
        RefreshCurrentVideoSegments(segId);
        if (_currentSegment != null && _currentVideo != null && File.Exists(_currentVideo.Path))
        {
            TimelineCtrl.SetCurrentMs(_currentSegment.StartMs);
            _player.SeekAbsolute(_currentSegment.StartMs / 1000.0);
        }
    }

    private void OnTimelineSegmentRangeChanged(long segId, long newStartMs, long newEndMs)
    {
        if (_currentVideo == null) return;
        var segs = _db.GetSegmentsForVideo(_currentVideo.Id);
        var seg = segs.FirstOrDefault(s => s.Id == segId);
        if (seg == null) return;
        _db.UpdateSegment(seg.Id, newStartMs, newEndMs, seg.Star, seg.PrimaryTagId, seg.Note);
        RefreshCurrentVideoSegments(segId);
        RefreshGlobalSegments();
        StatusText.Text = $"已调整区间：{VideoItem.FormatMs(newStartMs)} - {VideoItem.FormatMs(newEndMs)}";
    }

    private void SyncInspectorFromCurrentSegment()
    {
        if (_currentSegment == null)
        {
            InspectorEmptyState.Visibility = Visibility.Visible;
            InspectorEditor.Visibility = Visibility.Collapsed;
            return;
        }
        InspectorEmptyState.Visibility = Visibility.Collapsed;
        InspectorEditor.Visibility = Visibility.Visible;
        InspectorHeader.Text = $"片段 {_currentSegment.TimeRangeText}";
        // 先标记归属片段并抑制 LostFocus，避免程序化赋值把备注写串到新片段
        _noteOwnerSegmentId = _currentSegment.Id;
        _suppressNoteSave = true;
        NoteBox.Text = _currentSegment.Note;
        _suppressNoteSave = false;
        PrimaryTagHint.Text = $"主标签：{(string.IsNullOrWhiteSpace(_currentSegment.PrimaryTagName) ? "未分类" : _currentSegment.PrimaryTagName)}";
        UpdateStarIcons(_currentSegment.Star);
        RefreshTagFiltersAndPresets();
    }

    private void UpdateStarIcons(int star)
    {
        for (int i = 0; i < StarIconsPanel.Children.Count; i++)
        {
            if (StarIconsPanel.Children[i] is System.Windows.Controls.Button btn && btn.Content is Wpf.Ui.Controls.SymbolIcon icon)
            {
                bool active = (i + 1) <= star;
                icon.Filled = active;
                icon.Foreground = active
                    ? new SolidColorBrush(Color.FromRgb(245, 158, 11))
                    : new SolidColorBrush(Color.FromRgb(63, 63, 70));
            }
        }
    }

    private void ResetMarkInState()
    {
        _markInMs = null;
        MarkInText.Text = "";
        MarkInBtn.Visibility = Visibility.Visible;
        MarkOutGroup.Visibility = Visibility.Collapsed;
        TimelineCtrl.SetMarkInMs(null);
    }

    private void CancelMarkIn_Click(object sender, RoutedEventArgs e) => ResetMarkInState();

    private void MarkIn_Click(object sender, RoutedEventArgs e)
    {
        if (_currentVideo == null) return;
        _markInMs = (long)(_player.CurrentTimeSec * 1000);
        MarkInText.Text = $"入点 {VideoItem.FormatMs(_markInMs.Value)}";
        MarkInBtn.Visibility = Visibility.Collapsed;
        MarkOutGroup.Visibility = Visibility.Visible;
        TimelineCtrl.SetMarkInMs(_markInMs);
    }

    private void MarkOut_Click(object sender, RoutedEventArgs e)
    {
        if (_currentVideo == null || !_markInMs.HasValue) return;
        long outMs = (long)(_player.CurrentTimeSec * 1000);
        long inMs = _markInMs.Value;
        if (outMs - inMs < DatabaseService.MinSegmentDurationMs)
            outMs = inMs + DatabaseService.MinSegmentDurationMs;

        var id = _db.AddSegment(_currentVideo.Id, inMs, outMs);
        ResetMarkInState();

        RefreshCurrentVideoSegments(id);
        RefreshVideos();
        RefreshGlobalSegments();
    }
}
