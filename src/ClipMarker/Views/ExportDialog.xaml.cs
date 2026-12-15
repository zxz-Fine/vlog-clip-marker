using System.IO;
using System.Windows;
using System.Windows.Controls;
using ClipMarker.Models;
using ClipMarker.Services;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace ClipMarker.Views;

public partial class ExportDialog : FluentWindow
{
    private readonly IReadOnlyList<SegmentItem> _segments;
    private readonly ExportService _exportService;
    private readonly AppSettings _settings;
    private CancellationTokenSource? _cts;

    public ExportDialog(IReadOnlyList<SegmentItem> segments, ExportService exportService, AppSettings settings)
    {
        InitializeComponent();
        _segments = segments;
        _exportService = exportService;
        _settings = settings;

        SummaryText.Text = $"待导出片段：{_segments.Count} 个（无损流复制，起点对齐关键帧可能有数秒误差；自动过滤相机非视音频流）";
        OutputDirBox.Text = string.IsNullOrWhiteSpace(_settings.LastExportDirectory)
            ? @"D:\Fine\vlog-clip-marker\exports"
            : _settings.LastExportDirectory;
        TemplateBox.Text = _settings.ExportNameTemplate;
    }

    private void BrowseBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "选择导出根目录" };
        if (dlg.ShowDialog(this) == true) OutputDirBox.Text = dlg.FolderName;
    }

    private async void StartBtn_Click(object sender, RoutedEventArgs e)
    {
        var outDir = OutputDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outDir)) { System.Windows.MessageBox.Show("请先指定导出目录。"); return; }

        if (!ExportService.HasEnoughDiskSpace(outDir, 500L * 1024 * 1024, out var freeBytes))
        {
            var mb = freeBytes / (1024 * 1024);
            var ask = System.Windows.MessageBox.Show($"目标磁盘剩余空间仅 {mb} MB，确定继续导出吗？", "空间预警", System.Windows.MessageBoxButton.YesNo);
            if (ask != System.Windows.MessageBoxResult.Yes) return;
        }

        var policy = (ConflictBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "rename";
        _settings.LastExportDirectory = outDir;
        _settings.ExportNameTemplate = TemplateBox.Text.Trim();
        _settings.ExportConflictPolicy = policy;
        _settings.Save();

        StartBtn.IsEnabled = false;
        _cts = new CancellationTokenSource();
        var prog = new Progress<ExportProgressInfo>(p =>
        {
            ExportProgress.Maximum = Math.Max(1, p.Total);
            ExportProgress.Value = p.Completed;
            StatusText.Text = p.Message;
        });

        try
        {
            await _exportService.ExportSegmentsAsync(_segments, outDir, _settings.ExportNameTemplate, policy, prog, _cts.Token);
        }
        catch (OperationCanceledException) { StatusText.Text = "导出已取消"; }
        finally { StartBtn.IsEnabled = true; _cts = null; }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) _cts.Cancel();
        else Close();
    }
}
