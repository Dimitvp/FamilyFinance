using System.IO.Pipes;
using System.Text;

namespace FamilyFinance.Desktop.Services;

/// <summary>
/// One running app per Windows user. A second start does not open another window: it asks the running one
/// (over a named pipe) to come to the front, then exits.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string ActivateMessage = "activate";
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();

    private SingleInstance(string id)
    {
        _pipeName = $"{id}-activate";
        _mutex = new Mutex(initiallyOwned: true, $"Local\\{id}", out var createdNew);
        IsFirst = createdNew;
    }

    public bool IsFirst { get; }

    public static SingleInstance Acquire(string appId) => new($"{appId}-{Environment.UserName}");

    /// <summary>Called by a second start: wakes up the running instance. Silent if it cannot be reached.</summary>
    public void ActivateRunningInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(TimeSpan.FromSeconds(2));
            client.Write(Encoding.UTF8.GetBytes(ActivateMessage));
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            // The first instance is starting or closing; nothing more to do.
        }
    }

    /// <summary>Called by the first instance: runs <paramref name="onActivate"/> whenever another start knocks.</summary>
    public void ListenForActivation(Action onActivate) => _ = ListenAsync(onActivate, _stop.Token);

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        if (IsFirst)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
    }

    private async Task ListenAsync(Action onActivate, CancellationToken cancellationToken)
    {
        var buffer = new byte[64];
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                var read = await server.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (Encoding.UTF8.GetString(buffer, 0, read) == ActivateMessage)
                {
                    onActivate();
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
                // A client disconnected mid-way; keep listening.
            }
        }
    }
}
