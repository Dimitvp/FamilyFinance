using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Relay;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>
/// Listens for "something new" from the relay while the app is open, so changes from the family arrive within seconds.
/// Server-sent events (or long polling) rather than WebSockets: they pass through the nginx in front of the relay
/// unchanged. Reconnects by itself and joins the family again each time.
/// </summary>
public sealed class RelayNotifications(RelayHttp http, SyncConnection connection, TimeProvider time) : IFamilyChangeNotifications, IAsyncDisposable
{
    private HubConnection? _hub;

    /// <summary>Raised on a background thread.</summary>
    public event EventHandler? Changed;

    public bool IsListening => _hub?.State == HubConnectionState.Connected;

    /// <summary>Starts listening, or does nothing when already listening or not connected to a family.</summary>
    public async Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        if (connection.Identity is null || _hub is { State: not HubConnectionState.Disconnected })
        {
            return;
        }

        if (_hub is null)
        {
            _hub = new HubConnectionBuilder()
                .WithUrl(new Uri(http.Client.BaseAddress!, "/v1/hub"), options =>
                {
                    options.Transports = HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling;
                    if (http.Handler is { } handler)
                    {
                        options.HttpMessageHandlerFactory = _ => handler();
                    }
                })
                .WithAutomaticReconnect()
                .Build();
            _hub.On<long, string>("changed", (_, sender) =>
            {
                // Our own changes coming back: nothing to fetch, and fetching would only start another round.
                if (connection.Identity is { } identity && sender != Convert.ToBase64String(identity.Device.Public.SigningKey))
                {
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            });
            _hub.Reconnected += _ => JoinAsync(CancellationToken.None); // a new connection is in no family yet
        }

        await _hub.StartAsync(cancellationToken).ConfigureAwait(false);
        await JoinAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Like <see cref="EnsureStartedAsync"/>, but a server that cannot be reached is reported, not thrown.</summary>
    public async Task<bool> TryListenAsync(CancellationToken cancellationToken)
    {
        try
        {
            await EnsureStartedAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or RelayException or InvalidOperationException or TaskCanceledException or Microsoft.AspNetCore.SignalR.HubException)
        {
            return false;
        }
    }

    public async Task StopAsync()
    {
        if (_hub is not null)
        {
            await _hub.StopAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_hub is not null)
        {
            await _hub.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task JoinAsync(CancellationToken cancellationToken)
    {
        var identity = connection.Identity ?? throw new InvalidOperationException("This device is not connected.");
        var token = await new RelayClient(http.Client, identity.Device, identity.FamilyId, time).NotificationTokenAsync(cancellationToken).ConfigureAwait(false);
        await _hub!.InvokeAsync("Subscribe", token, cancellationToken).ConfigureAwait(false);
    }
}
