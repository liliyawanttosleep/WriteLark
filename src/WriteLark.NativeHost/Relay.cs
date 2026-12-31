using System.Text.Json;
using System.Text.Json.Nodes;
using WriteLark.Contracts;

namespace WriteLark.NativeHost;

/// <summary>Opens the app's pipe. wake: start the app if it is not running. Null = the app cannot be reached.</summary>
public delegate Task<Stream?> AppConnector(bool wake, CancellationToken ct);

public enum RelayResult { BrowserClosed, AppClosed, ProtocolError }

/// <summary>
/// Copies frames between the browser (stdio) and the app (pipe) without changing them. The pipe is opened by the first
/// message. While the app cannot be reached every message is answered with "app_not_running" and the next one tries
/// again. Only a message with "wake":true may start the app: checking text in the background never does.
/// </summary>
public sealed class Relay(Stream browserIn, Stream browserOut, AppConnector connect)
{
    public async Task<RelayResult> RunAsync(CancellationToken ct = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Stream? app = null;
        Task<RelayResult>? fromApp = null;
        try
        {
            while (true)
            {
                var read = BridgeFraming.ReadAsync(browserIn, stop.Token);
                if (fromApp is not null && await Task.WhenAny(read, fromApp).ConfigureAwait(false) == fromApp)
                    return await fromApp.ConfigureAwait(false);

                if (await read.ConfigureAwait(false) is not { } frame) return RelayResult.BrowserClosed;
                if (app is null)
                {
                    var (id, wake) = Peek(frame);
                    app = await connect(wake, stop.Token).ConfigureAwait(false);
                    if (app is null)
                    {
                        var reply = JsonSerializer.SerializeToUtf8Bytes(new { id, ok = false, error = "app_not_running" });
                        await BridgeFraming.WriteAsync(browserOut, reply, stop.Token).ConfigureAwait(false);
                        continue;
                    }
                    fromApp = CopyFromAppAsync(app, stop.Token);
                }
                try { await BridgeFraming.WriteAsync(app, frame, stop.Token).ConfigureAwait(false); }
                catch (IOException) { return RelayResult.AppClosed; }
            }
        }
        catch (InvalidDataException) { return RelayResult.ProtocolError; }
        // Chrome closes both pipes at once, so a failing read or write on stdio means the same as end of file.
        catch (IOException) { return RelayResult.BrowserClosed; }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            if (app is not null) await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<RelayResult> CopyFromAppAsync(Stream app, CancellationToken ct)
    {
        while (true)
        {
            byte[]? frame;
            try { frame = await BridgeFraming.ReadAsync(app, ct).ConfigureAwait(false); }
            catch (InvalidDataException) { return RelayResult.ProtocolError; }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { return RelayResult.AppClosed; }
            if (frame is null) return RelayResult.AppClosed;
            try { await BridgeFraming.WriteAsync(browserOut, frame, ct).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { return RelayResult.BrowserClosed; }
        }
    }

    private static (JsonNode? Id, bool Wake) Peek(byte[] frame)
    {
        try
        {
            if (JsonNode.Parse(frame) is not JsonObject message) return (null, false);
            return (message["id"]?.DeepClone(), message["wake"]?.GetValueKind() == JsonValueKind.True);
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { return (null, false); }
    }
}
