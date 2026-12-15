using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ClipMarker.Models;
using Microsoft.Win32;

namespace ClipMarker.Views;

public partial class MainWindow
{
    private bool _isGlobalTab;

    private void RefreshAllLists()
    {
        RefreshRoots();
        RefreshTagFiltersAndPresets();
        RefreshVideos();
        RefreshGlobalSegments();
    }

    private void RefreshRoots()
    {
        RootsCombo.Items.Clear();
        RootsCombo.Items.Add(new ComboBoxItem { Content = NoWrapText("全部素材目录"), Tag = (long?)null });
        foreach (var r in _db.GetRoots())
            RootsCombo.Items.Add(new ComboBoxItem { Content = NoWrapText(r.Label), ToolTip = r.Path, Tag = (long?)r.Id });
        if (RootsCombo.Items.Count > 0) RootsCombo.SelectedIndex = 0;
    }

    // ComboBoxItem 用纯字符串 Content 时，其内部 ContentPresenter 生成的 TextBlock 会裁字。
    // 改用显式 TextBlock + TextTrimming=NoWrap，确保选中项文字完整显示。
    private static TextBlock NoWrapText(string text) => new()
    {
        Text = text, TextTrimming = TextTrimming.None, TextAlignment = TextAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left
    };

    private void SwitchToVideosTab_Click(object sender, RoutedEventArgs e)
    {
        _isGlobalTab = false;
        VideosList.Visibility = Visibility.Visible;
        GlobalSegmentsList.Visibility = Visibility.Collapsed;
        GlobalFilterBox.Visibility = Visibility.Collapsed;
        DirRow.Visibility = Visibility.Visible;          // 素材库：显示目录行
        UnreviewedOnlyCheck.Visibility = Visibility.Visible; // 素材库：显示"仅未审"
        RootsCombo.Visibility = Visibility.Visible;
        TabVideosBtn.Style = (Style)FindResource("LimeActionBtn");
        TabGlobalBtn.Style = (Style)FindResource("GhostBtn");
    }

    private void SwitchToGlobalTab_Click(object sender, RoutedEventArgs e)
    {
        _isGlobalTab = true;
        VideosList.Visibility = Visibility.Collapsed;
        GlobalSegmentsList.Visibility = Visibility.Visible;
        GlobalFilterBox.Visibility = Visibility.Visible;
        DirRow.Visibility = Visibility.Collapsed;             // 全局片段：隐藏目录行
        UnreviewedOnlyCheck.Visibility = Visibility.Collapsed; // 全局片段：隐藏"仅未审"
        RootsCombo.Visibility = Visibility.Collapsed;
        TabGlobalBtn.Style = (Style)FindResource("LimeActionBtn");
        TabVideosBtn.Style = (Style)FindResource("GhostBtn");
        RefreshGlobalSegments();
    }

    private void RefreshTagFiltersAndPresets()
    {
        var tags = _db.GetAllTags();
        GlobalTagsFilterPanel.Children.Clear();
        AddGlobalFilterPill("全部", null, null);
        // 只显示有使用量的标签，避免一堆 0 计数 pill 撑满窄栏
        foreach (var t in tags.Where(x => x.UsageCount > 0).Take(10))
            AddGlobalFilterPill(t.Name, t.Id, t.UsageCount);

        PresetTagsPanel.Children.Clear();
        foreach (var t in tags.Where(x => x.IsPreset).Take(12))
        {
            var active = _currentSegment?.Tags.Any(st => st.Id == t.Id) == true;
            var btn = new Button
            {
                Content = t.Name, Tag = t,
                Style = (Style)FindResource(active ? "AccentBlueBtn" : "StudioBtn"),
                Margin = new Thickness(0, 0, 5, 5), Padding = new Thickness(9, 4, 9, 4), FontSize = 11.5
            };
            btn.Click += PresetTagBtn_Click;
            PresetTagsPanel.Children.Add(btn);
        }
    }

    private void AddGlobalFilterPill(string name, long? tagId, int? usageCount)
    {
        bool active = _selectedFilterTagId == tagId;

        // 名称与数字分列：名称左对齐、数字右对齐且占固定宽度，使一行内各 pill 边缘整齐
        var content = new System.Windows.Controls.Grid { MinWidth = 44 };
        content.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (usageCount.HasValue)
            content.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(16) });

        var nameText = new TextBlock
        {
            Text = name, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        System.Windows.Controls.Grid.SetColumn(nameText, 0);
        content.Children.Add(nameText);

        if (usageCount.HasValue)
        {
            var countText = new TextBlock
            {
                Text = usageCount.Value.ToString(), FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(138, 146, 160)),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            System.Windows.Controls.Grid.SetColumn(countText, 1);
            content.Children.Add(countText);
        }

        var btn = new Button
        {
            Content = content, Tag = tagId,
            Style = (Style)FindResource(active ? "AccentBlueBtn" : "StudioBtn"),
            Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3), FontSize = 11,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        btn.Click += (_, _) =>
        {
            _selectedFilterTagId = tagId;
            RefreshTagFiltersAndPresets();
            RefreshGlobalSegments();
            if (tagId.HasValue) SwitchToGlobalTab_Click(this, new RoutedEventArgs());
        };
        GlobalTagsFilterPanel.Children.Add(btn);
    }

    private void RefreshVideos()
    {
        bool? revFilter = UnreviewedOnlyCheck.IsChecked == true ? false : null;
        var list = _db.GetVideos(_selectedRootId, SearchBox.Text, revFilter, false);

        // Bug10: 扫描期间重建列表时保留选中项，避免高亮丢失与误触发 OpenVideo
        string? selectedPath = (VideosList.SelectedItem as ListBoxItem)?.Tag is VideoItem sel ? sel.Path : null;
        _suppressVideoSelection = true;
        try
        {
            VideosList.Items.Clear();
            ListBoxItem? restore = null;
            foreach (var v in list)
            {
                var item = new ListBoxItem { Content = BuildCleanVerticalVideoCard(v), Tag = v };
                VideosList.Items.Add(item);
                if (selectedPath != null && string.Equals(v.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
                    restore = item;
            }
            if (restore != null) VideosList.SelectedItem = restore;
        }
        finally { _suppressVideoSelection = false; }
    }

    /// <summary>
    /// Clean vertical file row: pure thumbnail on left (ZERO overlaid text!), metadata cleanly on right.
    /// </summary>
    private static UIElement BuildCleanVerticalVideoCard(VideoItem v)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var thumb = new Border
        {
            Width = 104, Height = 60, CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromRgb(8, 9, 12)), ClipToBounds = true
        };
        if (!string.IsNullOrEmpty(v.ThumbPath) && File.Exists(v.ThumbPath))
        {
            try
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 220;
                bmp.UriSource = new Uri(v.ThumbPath);
                bmp.EndInit();
                thumb.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
            }
            catch { }
        }
        Grid.SetColumn(thumb, 0);
        grid.Children.Add(thumb);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        info.Children.Add(new TextBlock
        {
            Text = v.FileName, FontSize = 12.5, FontWeight = FontWeights.Medium,
            Foreground = v.IsOffline ? new SolidColorBrush(Color.FromRgb(107, 114, 128)) : new SolidColorBrush(Color.FromRgb(243, 244, 246)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        metaRow.Children.Add(new TextBlock
        {
            Text = v.DurationText, FontFamily = new FontFamily("Consolas"), FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(156, 163, 175)), VerticalAlignment = VerticalAlignment.Center
        });
        metaRow.Children.Add(new Ellipse
        {
            Width = 6, Height = 6, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
            Fill = v.Reviewed ? new SolidColorBrush(Color.FromRgb(16, 185, 129)) : new SolidColorBrush(Color.FromRgb(82, 82, 91))
        });
        metaRow.Children.Add(new TextBlock
        {
            Text = v.StatusText, FontSize = 11,
            Foreground = v.Reviewed ? new SolidColorBrush(Color.FromRgb(52, 211, 153)) : new SolidColorBrush(Color.FromRgb(113, 113, 122)),
            VerticalAlignment = VerticalAlignment.Center
        });
        if (v.SegmentCount > 0)
        {
            metaRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(42, 59, 130, 246)),
                CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(8, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = $"{v.SegmentCount} 段", FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(147, 197, 253))
                }
            });
        }
        info.Children.Add(metaRow);
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);
        return grid;
    }

    private void RefreshGlobalSegments()
    {
        int minStar = GetMinStarFilter();
        var segs = _db.SearchSegments(null, _selectedFilterTagId, minStar, SearchBox.Text, false);
        GlobalSegmentsList.Items.Clear();
        foreach (var s in segs)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = s.VideoFileName, FontSize = 12, FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(243, 244, 246)), TextTrimming = TextTrimming.CharacterEllipsis
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"{s.TimeRangeText}  ·  {s.TagsSummary}{(s.Star > 0 ? $"  ·  {s.Star}星" : "")}",
                FontSize = 11, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 3, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(161, 161, 170))
            });
            GlobalSegmentsList.Items.Add(new ListBoxItem { Content = sp, Tag = s });
        }
    }

    private int GetMinStarFilter() =>
        int.TryParse((StarFilterBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var n) ? n : 0;

    private async void AddRoot_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "选择要加入全局素材库的文件夹" };
        if (dlg.ShowDialog(this) != true) return;
        var root = _db.AddOrGetRoot(dlg.FolderName);
        RefreshRoots();
        await RunScanAsync(root);
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _db.GetRoots()) await RunScanAsync(r);
    }

    private async Task RunScanAsync(LibraryRoot root)
    {
        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        ScanProgressBanner.Visibility = Visibility.Visible;
        ScanProgressText.Text = $"正在扫描「{root.Label}」中的 MP4 素材...";
        StatusText.Text = ScanProgressText.Text;

        var prog = new Progress<string>(msg =>
        {
            StatusText.Text = msg;
            ScanProgressText.Text = msg;
        });
        try
        {
            await _scanner.ScanRootAsync(root, prog, () => Dispatcher.BeginInvoke(RefreshVideos), _scanCts.Token);
        }
        catch (OperationCanceledException) { StatusText.Text = "扫描已取消"; }
        finally
        {
            ScanProgressBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshVideos();
        RefreshGlobalSegments();
    }

    private void RootsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RootsCombo.SelectedItem is ComboBoxItem item) { _selectedRootId = item.Tag as long?; RefreshVideos(); }
    }

    private void VideosList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressVideoSelection) return;
        if (VideosList.SelectedItem is ListBoxItem { Tag: VideoItem v }) OpenVideo(v, -1);
    }

    private void GlobalSegmentsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GlobalSegmentsList.SelectedItem is ListBoxItem { Tag: SegmentItem s })
        {
            var v = _db.GetVideoByPath(s.VideoPath);
            if (v != null) OpenVideo(v, s.StartMs);
        }
    }
}
