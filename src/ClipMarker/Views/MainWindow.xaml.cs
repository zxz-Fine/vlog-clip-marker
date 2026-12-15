using System.IO;
using System.Windows;
using ClipMarker.Data;
using ClipMarker.Models;
using ClipMarker.Player;
using ClipMarker.Services;
using Wpf.Ui.Controls;

namespace ClipMarker.Views;

public partial class MainWindow : FluentWindow
{
    private readonly AppSettings _settings;
    private readonly DatabaseService _db;
    private readonly MediaProbeService _probe;
    private readonly LibraryScannerService _scanner;
    private readonly ExportService _exporter;
    private readonly MpvPlayerHost _player = new();

    private VideoItem? _currentVideo;
    private SegmentItem? _currentSegment;
    private long? _selectedRootId;
    private long? _selectedFilterTagId;
    private long? _markInMs;
    private long? _noteOwnerSegmentId;
    private bool _suppressNoteSave;
    private bool _suppressVideoSelection;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _stripCts;
    private static readonly double[] Speeds = [1.0, 1.5, 2.0, 3.0, 4.0, 0.5];
    private int _speedIdx;

    public MainWindow(IpcOpenPayload? initialPayload = null)
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        _db = new DatabaseService(_settings.DataDirectory);
        _probe = new MediaProbeService(_settings.FfmpegPath);
        _scanner = new LibraryScannerService(_db, _probe, _settings.CacheDirectory);
        _exporter = new ExportService(_db, _probe);

        PlayerContainer.Child = _player;
        BindPlayerAndTimelineEvents();

        Loaded += (_, _) =>
        {
            // 把列表加载推迟到窗口首次渲染之后，避免首次 DB 访问阻塞窗口显示
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshAllLists();
                if (initialPayload != null) HandleIncomingPayload(initialPayload);
            }), System.Windows.Threading.DispatcherPriority.Background);
        };
        Closed += (_, _) =>
        {
            _scanCts?.Cancel();
            _stripCts?.Cancel();
            _player.Dispose();
            _db.BackupTo(Path.Combine(_settings.DataDirectory, "backups"));
        };
    }

    private void BindPlayerAndTimelineEvents()
    {
        _player.PositionChanged += sec => Dispatcher.BeginInvoke(() =>
        {
            long ms = (long)(sec * 1000);
            TimelineCtrl.SetCurrentMs(ms);
            double dur = _player.DurationSec > 0 ? _player.DurationSec : (_currentVideo?.DurationMs ?? 0) / 1000.0;
            TimeText.Text = $"{VideoItem.FormatMs(ms)} / {VideoItem.FormatMs((long)(dur * 1000))}";
        });
        _player.DurationChanged += dur => Dispatcher.BeginInvoke(() =>
        {
            if (dur > 0) TimelineCtrl.SetDurationMs(dur * 1000.0);
        });
        _player.PauseChanged += paused => Dispatcher.BeginInvoke(() =>
        {
            PlayPauseIcon.Symbol = paused ? SymbolRegular.Play20 : SymbolRegular.Pause20;
        });

        TimelineCtrl.SeekRequested += (sec, isFast) =>
        {
            _player.SeekAbsolute(sec, fastKeyframe: isFast);
            double dur = _player.DurationSec > 0 ? _player.DurationSec : (_currentVideo?.DurationMs ?? 0) / 1000.0;
            TimeText.Text = $"{VideoItem.FormatMs((long)(sec * 1000))} / {VideoItem.FormatMs((long)(dur * 1000))}";
        };
        TimelineCtrl.SegmentSelected += SelectSegmentById;
        TimelineCtrl.SegmentRangeChanged += OnTimelineSegmentRangeChanged;
    }

    public async void HandleIncomingPayload(IpcOpenPayload payload)
    {
        Activate();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;

        if (payload.Action == "open_dir" && Directory.Exists(payload.Path))
        {
            var root = _db.AddOrGetRoot(payload.Path);
            RefreshAllLists();
            _ = RunScanAsync(root);
        }
        else if (payload.Action == "open_file" && File.Exists(payload.Path))
        {
            var video = _db.GetVideoByPath(payload.Path);
            if (video == null)
            {
                // Bug11: 未入库文件先探针回填时长/分辨率/缩略图，否则时间轴时长为 0 无法打标
                var fi = new FileInfo(payload.Path);
                var fp = FingerprintService.Compute(payload.Path);
                var id = _db.UpsertVideoByFingerprint(new VideoItem
                {
                    Path = fi.FullName, FileName = fi.Name, Size = fi.Length, Fingerprint = fp
                });
                var meta = await _probe.ProbeAsync(payload.Path, CancellationToken.None);
                if (meta != null)
                {
                    var thumb = await _probe.GenerateThumbnailAsync(
                        payload.Path, fp, _settings.CacheDirectory, meta.DurationMs, CancellationToken.None);
                    _db.SetVideoThumbAndMeta(id, meta.DurationMs, meta.Width, meta.Height, thumb, meta.CreationTime);
                }
                RefreshVideos();
                video = _db.GetVideoByPath(payload.Path);
                if (video != null && meta != null) video.DurationMs = meta.DurationMs;
            }
            if (video != null) OpenVideo(video, payload.PositionMs);
        }
    }
}
