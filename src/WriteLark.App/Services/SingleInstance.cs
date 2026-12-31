using System.IO.Pipes;
using System.Text;

namespace WriteLark.App.Services;

/// <summary>The first copy owns a mutex; a later one asks it to show itself and ends.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly string _name;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();
    public bool IsFirst { get; }
    public SingleInstance(string name) { _name = name; _mutex = new Mutex(true, @"Local\" + name, out var created); IsFirst = created; }

    public void Listen(Action<string> received) => _ = Task.Run(async () =>
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token); using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); limit.CancelAfter(3000);
                var buffer = new byte[256]; var n = await pipe.ReadAsync(buffer, limit.Token); if (n > 0) received(Encoding.UTF8.GetString(buffer, 0, n));
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
            catch (Exception e) when (e is IOException or OperationCanceledException) { AppLog.Error("instance", e); await Task.Delay(300); }
        }
    });

    public bool Send(string message)
    {
        try { using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.Out, PipeOptions.CurrentUserOnly); pipe.Connect(3000); pipe.Write(Encoding.UTF8.GetBytes(message)); pipe.Flush(); return true; }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }
    public void Dispose() { _stop.Cancel(); _mutex.Dispose(); }
}
