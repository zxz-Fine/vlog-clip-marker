using System.IO;
using System.Windows;
using ClipMarker.Data;
using ClipMarker.Models;
using ClipMarker.Services;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace ClipMarker.Views;

public partial class SettingsDialog : FluentWindow
{
    private readonly AppSettings _settings;
    private readonly DatabaseService _db;

    public SettingsDialog(AppSettings settings, DatabaseService db)
    {
        InitializeComponent();
        _settings = settings;
        _db = db;

        DataDirBox.Text = _settings.DataDirectory;
        CacheDirBox.Text = _settings.CacheDirectory;
        FfmpegBox.Text = _settings.FfmpegPath;
        AssocCheck.IsChecked = WindowsIntegrationService.IsDefaultAssociationRegistered();
        ContextMenuCheck.IsChecked = WindowsIntegrationService.IsContextMenuRegistered();
    }

    private void BrowseData_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "选择数据库目录（建议非 C 盘）" };
        if (dlg.ShowDialog(this) == true) DataDirBox.Text = dlg.FolderName;
    }

    private void BrowseCache_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "选择缩略图缓存目录（建议 X 盘或非 C 盘）" };
        if (dlg.ShowDialog(this) == true) CacheDirBox.Text = dlg.FolderName;
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Directory.Exists(CacheDirBox.Text))
            {
                foreach (var f in Directory.EnumerateFiles(CacheDirBox.Text, "*.jpg", SearchOption.AllDirectories))
                    File.Delete(f);
            }
            HintText.Text = "缩略图缓存已清理";
        }
        catch (Exception ex) { HintText.Text = $"清理失败: {ex.Message}"; }
    }

    private void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "JSON 备份|*.json", FileName = $"clipmarker_backup_{DateTime.Now:yyyyMMdd}.json" };
        if (dlg.ShowDialog(this) == true)
        {
            _db.ExportJsonBackup(dlg.FileName);
            HintText.Text = "JSON 备份已导出";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var oldDataDir = _settings.DataDirectory;
        var newDataDir = DataDirBox.Text.Trim();
        var cacheChanged = !string.Equals(_settings.CacheDirectory, CacheDirBox.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        var dataDirChanged = !string.IsNullOrWhiteSpace(newDataDir)
            && !string.Equals(oldDataDir, newDataDir, StringComparison.OrdinalIgnoreCase);

        // Bug4: 数据库目录变更时迁移旧库，避免重启后标记"丢失"
        if (dataDirChanged)
        {
            try
            {
                _db.MigrateTo(newDataDir);
            }
            catch (Exception ex)
            {
                HintText.Text = $"数据库迁移失败，已保留原目录: {ex.Message}";
                System.Windows.MessageBox.Show(
                    $"数据库迁移失败，数据库目录保持不变。\n{ex.Message}", "迁移失败",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return;
            }
        }

        _settings.DataDirectory = newDataDir;
        _settings.CacheDirectory = CacheDirBox.Text.Trim();
        _settings.FfmpegPath = FfmpegBox.Text.Trim();
        _settings.Save();

        // 迁移后当前进程仍连着旧库，必须提示重启，否则新标记仍写入旧路径
        if (dataDirChanged)
            HintText.Text = "数据库已迁移，请重启程序后新目录生效";
        else if (cacheChanged)
            HintText.Text = "缓存目录已变更，缩略图将在下次扫描时重新生成";

        var exe = Environment.ProcessPath ?? "";
        if (!string.IsNullOrEmpty(exe))
        {
            if (AssocCheck.IsChecked == true) WindowsIntegrationService.RegisterDefaultDoubleClick(exe);
            else WindowsIntegrationService.UnregisterDefaultDoubleClick();

            WindowsIntegrationService.SetContextMenu(ContextMenuCheck.IsChecked == true, exe);
        }

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
