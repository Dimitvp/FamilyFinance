using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;

namespace FamilyFinance.Relay;

/// <summary>
/// "There is something new" for the family's open apps, so a shopping list shows a tick at once instead of at the
/// next scheduled sync. Only the new position is sent; the devices fetch and open the changes as usual.
/// </summary>
/// <remarks>
/// A connection proves nothing by itself: it joins a family with a short-lived token that only a signed request from
/// one of the family's devices can get (<see cref="NotificationEndpoints"/>).
/// </remarks>
public sealed class RelayHub(NotificationTokens tokens) : Hub
{
    public const string Path = "/v1/hub";
    public const string Changed = "changed";

    public async Task Subscribe(string token)
    {
        var familyId = tokens.Redeem(token) ?? throw new HubException("Unknown or expired token.");
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(familyId)).ConfigureAwait(false);
    }

    public static string Group(Guid familyId) => "family:" + familyId.ToString("N");
}

/// <summary>Single-use tokens that let a hub connection join its family, valid for a minute.</summary>
public sealed class NotificationTokens(IMemoryCache cache)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    public string Issue(Guid familyId)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        cache.Set(Key(token), familyId, Lifetime);
        return token;
    }

    public Guid? Redeem(string token)
    {
        if (string.IsNullOrEmpty(token) || !cache.TryGetValue(Key(token), out Guid familyId))
        {
            return null;
        }

        cache.Remove(Key(token));
        return familyId;
    }

    private static string Key(string token) => "notify:" + token;
}

public sealed record NotificationTokenResponse(string Token);

public static class NotificationEndpoints
{
    public static void MapNotifications(this IEndpointRouteBuilder app, RouteGroupBuilder signedGroup)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(signedGroup);

        signedGroup.MapPost("/families/{familyId:guid}/notifications/token", async (Guid familyId, HttpContext http, RelayDbContext db, NotificationTokens tokens, CancellationToken ct) =>
            await RelayEndpoints.IsActiveDeviceAsync(db, familyId, RelayEndpoints.Signer(http), ct).ConfigureAwait(false)
                ? Results.Ok(new NotificationTokenResponse(tokens.Issue(familyId)))
                : Results.StatusCode(StatusCodes.Status403Forbidden));
        app.MapHub<RelayHub>(RelayHub.Path);
    }

    /// <summary>nginx would hold back a server-sent event stream until its buffer fills; this header asks it not to.</summary>
    public static IApplicationBuilder UseUnbufferedHub(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments(RelayHub.Path, StringComparison.Ordinal))
        {
            context.Response.Headers["X-Accel-Buffering"] = "no";
        }

        await next(context).ConfigureAwait(false);
    });
}
