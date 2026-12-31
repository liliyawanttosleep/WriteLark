using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using WriteLark.Ai;
using WriteLark.App.Services;
using WriteLark.Contracts;

namespace WriteLark.App.Bridge;

/// <summary>
/// Named pipe endpoint for the browser's native messaging host. Only the current user on this computer can connect.
/// Requests on one connection run side by side, so a rewrite does not hold up checking.
/// </summary>
public sealed class BridgeServer(Api api, string pipeName) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, Client> _clients = new();
    private Task? _accepting;
    private int _next;
    public int ClientCount => _clients.Count;
    public event Action? ClientsChanged;

    public void Start()
    {
        var first = CreatePipe(PipeOptions.FirstPipeInstance);      // refuses to join a pipe that someone else made under our name
        _accepting = Task.Run(() => AcceptAsync(first));
    }

    /// <summary>Tells the browsers that open texts should be checked again.</summary>
    public void Push(object message)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, WlJson.Options);
        foreach (var c in _clients.Values) _ = c.SendAsync(bytes, _stop.Token).ContinueWith(t => t.Exception, TaskScheduler.Default);
    }

    private NamedPipeServerStream CreatePipe(PipeOptions extra = PipeOptions.None)
    {
        using var identity = WindowsIdentity.GetCurrent(); var user = identity.User!; var security = new PipeSecurity();
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | extra, 65536, 65536, security);
    }

    private async Task AcceptAsync(NamedPipeServerStream? pipe)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                pipe ??= CreatePipe(); await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                var id = ++_next; var client = _clients[id] = new Client(api, pipe); pipe = null; ClientsChanged?.Invoke();
                _ = client.RunAsync(_stop.Token).ContinueWith(_ => { _clients.TryRemove(id, out var _); ClientsChanged?.Invoke(); }, TaskScheduler.Default);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("bridge", e); if (pipe is not null) await pipe.DisposeAsync().ConfigureAwait(false); pipe = null;
                try { await Task.Delay(500, _stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }
        if (pipe is not null) await pipe.DisposeAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync() { await _stop.CancelAsync().ConfigureAwait(false); if (_accepting is not null) await _accepting.ConfigureAwait(false); }

    private sealed class Client(Api api, NamedPipeServerStream pipe)
    {
        private readonly SemaphoreSlim _write = new(1), _requests = new(24);
        public async Task SendAsync(byte[] message, CancellationToken ct)
        {
            await _write.WaitAsync(ct).ConfigureAwait(false);
            try { await BridgeFraming.WriteAsync(pipe, message, ct).ConfigureAwait(false); } finally { _write.Release(); }
        }

        public async Task RunAsync(CancellationToken stop)
        {
            using var gone = CancellationTokenSource.CreateLinkedTokenSource(stop);
            try
            {
                while (await BridgeFraming.ReadAsync(pipe, gone.Token).ConfigureAwait(false) is { } frame)
                {
                    await _requests.WaitAsync(gone.Token).ConfigureAwait(false);
                    _ = Task.Run(() => HandleAsync(frame, gone.Token), CancellationToken.None);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException) { }
            finally { await gone.CancelAsync().ConfigureAwait(false); await pipe.DisposeAsync().ConfigureAwait(false); }
        }

        private async Task HandleAsync(byte[] frame, CancellationToken ct)
        {
            JsonNode? id = null; object reply;
            try
            {
                var message = JsonNode.Parse(frame) as JsonObject ?? throw new ArgumentException("message"); id = message["id"]?.DeepClone();
                reply = new { id, ok = true, data = await api.HandleAsync(message, ct).ConfigureAwait(false) };
            }
            catch (OperationCanceledException) { reply = new { id, ok = false, error = "cancelled" }; }
            catch (CloudException e) { reply = new { id, ok = false, error = "failed", message = e.Message }; }
            catch (Exception e) { AppLog.Error("request", e); reply = new { id, ok = false, error = "failed", message = "处理这个请求时出错了" }; }
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(reply, WlJson.Options);
                if (bytes.Length > BridgeFraming.MaxMessageBytes) bytes = JsonSerializer.SerializeToUtf8Bytes(new { id, ok = false, error = "failed", message = "文字太长，请分段处理" }, WlJson.Options);
                await SendAsync(bytes, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
            finally { _requests.Release(); }
        }
    }
}
