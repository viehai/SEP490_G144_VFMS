using Microsoft.AspNetCore.SignalR.Client;
using VFMS.Client.Auth;

namespace VFMS.Client.Services;

/// <summary>Receives change pings from the API so open pages refresh at once instead of waiting for a reload.</summary>
public sealed class RealtimeUpdates : IAsyncDisposable
{
    private readonly HubConnection _connection;

    public event Action? NotificationsChanged;
    public event Action? AnnouncementsChanged;

    public RealtimeUpdates(Uri apiBaseUrl, AuthSession session)
    {
        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(apiBaseUrl, "hubs/realtime"), options => options.AccessTokenProvider = session.GetAccessTokenAsync)
            .WithAutomaticReconnect()
            .Build();
        _connection.On("NotificationsChanged", () => NotificationsChanged?.Invoke());
        _connection.On("AnnouncementsChanged", () => AnnouncementsChanged?.Invoke());
    }

    /// <summary>Connects once; a failure (for example, signed out) is ignored and retried by the next caller.</summary>
    public async Task EnsureConnectedAsync()
    {
        if (_connection.State != HubConnectionState.Disconnected) return;
        try { await _connection.StartAsync(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();
}
