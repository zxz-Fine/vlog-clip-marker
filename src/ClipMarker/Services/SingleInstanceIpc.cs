using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace ClipMarker.Services;

public sealed class IpcOpenPayload
{
    // play_file: 纯播放窗打开视频 | open_file: 切入主界面定位 | open_dir: 扫描目录
    public string Action { get; set; } = "open_file";
    public string Path { get; set; } = string.Empty;
    public long PositionMs { get; set; }
}

public sealed class SingleInstanceIpc : IDisposable
{
    private const string PipeName = "VlogClipMarker_MainIpc_v1";
    private CancellationTokenSource? _cts;

    public event Action<IpcOpenPayload>? MessageReceived;

    public void StartServer()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 4,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var json = await reader.ReadToEndAsync(ct);
                    var payload = JsonSerializer.Deserialize<IpcOpenPayload>(json);
                    if (payload != null) MessageReceived?.Invoke(payload);
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(200, ct); }
            }
        }, ct);
    }

    public static bool TrySendToMain(IpcOpenPayload payload, int timeoutMs = 400)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            var json = JsonSerializer.Serialize(payload);
            var bytes = Encoding.UTF8.GetBytes(json);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch { return false; }
    }

    public void Dispose() => _cts?.Cancel();
}
