using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClipMarker.Models;
using ClipMarker.Services;

namespace ClipMarker.Views;

public partial class MainWindow
{
    private void PlayPause_Click(object sender, RoutedEventArgs e) => _player.TogglePause();
    private void SeekBack5_Click(object sender, RoutedEventArgs e) => _player.SeekRelative(-5);
    private void SeekForward5_Click(object sender, RoutedEventArgs e) => _player.SeekRelative(5);
    private void FrameBack_Click(object sender, RoutedEventArgs e) => _player.FrameStep(false);
    private void FrameForward_Click(object sender, RoutedEventArgs e) => _player.FrameStep(true);

    private void Speed_Click(object sender, RoutedEventArgs e)
    {
        _speedIdx = (_speedIdx + 1) % Speeds.Length;
        _player.SetSpeed(Speeds[_speedIdx]);
        SpeedBtn.Content = $"{Speeds[_speedIdx]:0.0}x";
    }

    private void StarBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSegment == null || sender is not Button b || !int.TryParse(b.Tag?.ToString(), out int star)) return;
        SetCurrentSegmentStar(star);
    }

    private void SetCurrentSegmentStar(int star)
    {
        if (_currentSegment == null) return;
        _db.SetSegmentStar(_currentSegment.Id, star);
        RefreshCurrentVideoSegments(_currentSegment.Id);
        RefreshGlobalSegments();
    }

    private void PresetTagBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSegment == null || sender is not Button { Tag: TagItem tag }) return;
        var ids = _currentSegment.Tags.Select(t => t.Id).ToList();
        if (ids.Contains(tag.Id)) ids.Remove(tag.Id);
        else ids.Add(tag.Id);
        _db.SetSegmentTags(_currentSegment.Id, ids, _currentSegment.PrimaryTagId);
        RefreshCurrentVideoSegments(_currentSegment.Id);
        RefreshGlobalSegments();
    }

    private void AddCustomTag_Click(object sender, RoutedEventArgs e)
    {
        var name = CustomTagBox.Text.Trim();
        if (_currentSegment == null || string.IsNullOrEmpty(name)) return;
        var tag = _db.GetOrCreateTag(name, isPreset: false);
        var ids = _currentSegment.Tags.Select(t => t.Id).ToList();
        if (!ids.Contains(tag.Id)) ids.Add(tag.Id);
        _db.SetSegmentTags(_currentSegment.Id, ids, _currentSegment.PrimaryTagId ?? tag.Id);
        CustomTagBox.Text = "";
        RefreshCurrentVideoSegments(_currentSegment.Id);
        RefreshGlobalSegments();
    }

    private void NoteBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressNoteSave || !_noteOwnerSegmentId.HasValue) return;
        var ownerId = _noteOwnerSegmentId.Value;
        _db.UpdateSegmentNote(ownerId, NoteBox.Text);
        // 仅当备注归属片段仍是当前选中片段时刷新，避免切换后把视图拽回旧片段
        if (_currentSegment?.Id == ownerId) RefreshCurrentVideoSegments(ownerId);
        else RefreshGlobalSegments();
    }

    private void DeleteSegment_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSegment == null) return;
        _db.DeleteSegment(_currentSegment.Id);
        _currentSegment = null;
        RefreshCurrentVideoSegments();
        RefreshVideos();
        RefreshGlobalSegments();
    }

    private void ToggleReviewed_Click(object sender, RoutedEventArgs e)
    {
        if (_currentVideo == null) return;
        _currentVideo.Reviewed = !_currentVideo.Reviewed;
        _db.SetVideoReviewed(_currentVideo.Id, _currentVideo.Reviewed);
        ReviewedLabel.Text = _currentVideo.Reviewed ? "取消已审" : "标为已审";
        RefreshVideos();
    }

    private void TrashVideo_Click(object sender, RoutedEventArgs e)
    {
        if (_currentVideo == null) return;
        if (MessageBox.Show($"确定将「{_currentVideo.FileName}」移入回收站并从库中移除？", "废片处理", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _player.Stop();
        if (System.IO.File.Exists(_currentVideo.Path)) WindowsIntegrationService.MoveToRecycleBin(_currentVideo.Path);
        _db.DeleteVideo(_currentVideo.Id);
        _currentVideo = null;
        _currentSegment = null;
        RefreshVideos();
        RefreshCurrentVideoSegments();
        RefreshGlobalSegments();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var segs = _isGlobalTab
            ? _db.SearchSegments(null, _selectedFilterTagId, GetMinStarFilter(), SearchBox.Text, hideOffline: true)
            : (_currentVideo != null
                ? _db.GetSegmentsForVideo(_currentVideo.Id)
                : _db.SearchSegments(null, _selectedFilterTagId, GetMinStarFilter(), SearchBox.Text, hideOffline: true));
        if (segs.Count == 0) { MessageBox.Show("当前没有可导出的已标记片段。"); return; }
        new ExportDialog(segs, _exporter, _settings) { Owner = this }.ShowDialog();
        RefreshCurrentVideoSegments(_currentSegment?.Id ?? -1);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        new SettingsDialog(_settings, _db) { Owner = this }.ShowDialog();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;
        switch (e.Key)
        {
            case Key.Space or Key.K: _player.TogglePause(); e.Handled = true; break;
            case Key.Left: _player.SeekRelative(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : -5); e.Handled = true; break;
            case Key.Right: _player.SeekRelative(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : 5); e.Handled = true; break;
            case Key.J: _player.SeekRelative(-5); e.Handled = true; break;
            case Key.L: Speed_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.OemComma: _player.FrameStep(false); e.Handled = true; break;
            case Key.OemPeriod: _player.FrameStep(true); e.Handled = true; break;
            case Key.I: MarkIn_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.O: if (_markInMs.HasValue) MarkOut_Click(this, new RoutedEventArgs()); e.Handled = true; break;
            case Key.Escape: if (_markInMs.HasValue) { ResetMarkInState(); e.Handled = true; } break;
            case Key.D1: SetCurrentSegmentStar(1); e.Handled = true; break;
            case Key.D2: SetCurrentSegmentStar(2); e.Handled = true; break;
            case Key.D3: SetCurrentSegmentStar(3); e.Handled = true; break;
            case Key.D4: SetCurrentSegmentStar(4); e.Handled = true; break;
            case Key.D5: SetCurrentSegmentStar(5); e.Handled = true; break;
        }
    }
}
