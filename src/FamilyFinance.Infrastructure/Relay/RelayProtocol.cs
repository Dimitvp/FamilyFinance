using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FamilyFinance.Infrastructure.Crypto;

namespace FamilyFinance.Infrastructure.Relay;

/// <summary>A sealed batch as it travels to and from the relay (binary parts in base64).</summary>
/// <param name="Position">Set by the server: the batch's place in the family's stream.</param>
public sealed record RelayBatch(int Version, Guid FamilyId, Guid SpaceId, Guid KeyId, long Sequence, string Signer, string Box, string Signature, long Position = 0)
{
    public static RelayBatch From(SealedChanges s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new(s.Version, s.FamilyId, s.SpaceId, s.KeyId, s.Sequence, Convert.ToBase64String(s.Signer), Convert.ToBase64String(s.Box), Convert.ToBase64String(s.Signature));
    }

    public SealedChanges ToSealed() =>
        new(Version, FamilyId, SpaceId, KeyId, Sequence, Convert.FromBase64String(Signer), Convert.FromBase64String(Box), Convert.FromBase64String(Signature));
}

public sealed record CreateFamilyRequest(Guid FamilyId);

/// <summary>One sealed piece of an attached file, base64.</summary>
public sealed record FilePart(string Box)
{
    /// <summary>What a device puts in one part before sealing: with base64 it stays well under the relay's 1 MiB per request.</summary>
    public const int PlainBytes = 512 * 1024;

    /// <summary>A part as sealed: the plain bytes plus the nonce and tag, with room to spare.</summary>
    public const int MaxBoxBytes = PlainBytes + 1024;
}

/// <param name="IsMember">A member's key (signs batches) rather than a device's (signs requests).</param>
public sealed record AddDeviceRequest(string PublicKey, bool IsMember = false);

/// <param name="Last">The position to ask "after" next time.</param>
public sealed record BatchPage(IReadOnlyList<RelayBatch> Batches, long Last);

/// <summary>
/// How a device proves who it is to the relay: every request is signed with the member's Ed25519 key over the
/// method, path, time and a hash of the body. No password or token ever reaches the server, and a request older
/// than <see cref="MaxSkew"/> is refused. (Replaying a request within that window changes nothing: every write is
/// idempotent.)
/// </summary>
public static class RequestSigning
{
    public const string KeyHeader = "X-FF-Key";
    public const string TimeHeader = "X-FF-Time";
    public const string SignatureHeader = "X-FF-Signature";
    public static readonly TimeSpan MaxSkew = TimeSpan.FromMinutes(5);

    public static byte[] Canonical(string method, string pathAndQuery, long unixSeconds, ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(pathAndQuery);
        var text = string.Create(CultureInfo.InvariantCulture,
            $"ffrelay1\n{method.ToUpperInvariant()}\n{pathAndQuery}\n{unixSeconds}\n{Convert.ToBase64String(SHA256.HashData(body))}");
        return Encoding.UTF8.GetBytes(text);
    }

    public static (string Key, string Time, string Signature) Sign(MemberKeys keys, string method, string pathAndQuery, long unixSeconds, ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(keys);
        return (Convert.ToBase64String(keys.Public.SigningKey),
            unixSeconds.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(keys.Sign(Canonical(method, pathAndQuery, unixSeconds, body))));
    }

    /// <returns>The signer's public key (base64) when the request is signed, fresh and intact; otherwise null.</returns>
    public static string? Verify(string? key, string? time, string? signature, string method, string pathAndQuery, ReadOnlySpan<byte> body, DateTimeOffset now)
    {
        if (key is null || time is null || signature is null
            || !long.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || Math.Abs(now.ToUnixTimeSeconds() - seconds) > MaxSkew.TotalSeconds)
        {
            return null;
        }

        try
        {
            return MemberKeys.Verify(Convert.FromBase64String(key), Canonical(method, pathAndQuery, seconds, body), Convert.FromBase64String(signature)) ? key : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>A device's side of the relay: signed requests for its family's stream of sealed batches.</summary>
internal sealed record NotificationToken(string Token);

public sealed class RelayClient(HttpClient http, MemberKeys keys, Guid familyId, TimeProvider time)
{
    public Task CreateFamilyAsync(CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Post, "/v1/families", new CreateFamilyRequest(familyId), cancellationToken);

    /// <summary>Deletes the family from the relay: every batch, login, key and invitation. The devices keep their data.</summary>
    public Task DeleteFamilyAsync(CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Delete, $"/v1/families/{familyId}", null, cancellationToken);

    public Task AddDeviceAsync(PublicIdentity device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        return SendAndForgetAsync(HttpMethod.Post, $"/v1/families/{familyId}/devices", new AddDeviceRequest(Convert.ToBase64String(device.SigningKey)), cancellationToken);
    }

    /// <summary>A member's key: it signs the member's batches, but the relay takes no request signed with it.</summary>
    public Task AddMemberKeyAsync(PublicIdentity member, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(member);
        return SendAndForgetAsync(HttpMethod.Post, $"/v1/families/{familyId}/devices", new AddDeviceRequest(Convert.ToBase64String(member.SigningKey), IsMember: true), cancellationToken);
    }

    public Task RemoveDeviceAsync(PublicIdentity device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        return RemoveKeyAsync(device.SigningKey, cancellationToken);
    }

    /// <summary>Revokes a device's or a member's key; the batches it signed stay.</summary>
    public Task RemoveKeyAsync(byte[] signingKey, CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Delete, $"/v1/families/{familyId}/devices/{System.Buffers.Text.Base64Url.EncodeToString(signingKey)}", null, cancellationToken);

    /// <summary>Removes a member's password login, so it cannot bring in a new device.</summary>
    /// <remarks>The username is base64url in the path: an address's '@' would be read differently on the way.</remarks>
    public Task RemoveLoginAsync(string username, CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Delete, $"/v1/families/{familyId}/logins/{System.Buffers.Text.Base64Url.EncodeToString(System.Text.Encoding.UTF8.GetBytes(username))}", null, cancellationToken);

    /// <returns>The batch's position in the family's stream.</returns>
    public async Task<long> PushAsync(SealedChanges batch, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/v1/families/{familyId}/changes", RelayBatch.From(batch), cancellationToken).ConfigureAwait(false);
        return (await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<RelayBatch>(response.Content, cancellationToken).ConfigureAwait(false))!.Position;
    }

    /// <summary>Sets up or changes this member's password login (see <see cref="PasswordKeys.SetupFor"/>).</summary>
    public Task SetUpLoginAsync(LoginSetupRequest setup, CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Put, $"/v1/families/{familyId}/logins", setup, cancellationToken);

    /// <summary>A new authenticator-app secret; it counts only after <see cref="ConfirmTotpAsync"/> with a code from the app.</summary>
    public Task<TotpSetupResponse> StartTotpAsync(string username, CancellationToken cancellationToken) =>
        SendAsync<TotpSetupResponse>(HttpMethod.Post, $"/v1/families/{familyId}/logins/totp", new TotpSetupRequest(username), cancellationToken);

    public Task ConfirmTotpAsync(string username, string code, CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Post, $"/v1/families/{familyId}/logins/totp/confirm", new TotpConfirmRequest(username, code), cancellationToken);

    /// <summary>A new invitation; the relay keeps only the hash of the code.</summary>
    /// <param name="inviter">The inviting member's keys (not this device's).</param>
    public Task<CreateInvitationResponse> CreateInvitationAsync(byte[] token, PublicIdentity inviter, CancellationToken cancellationToken) =>
        SendAsync<CreateInvitationResponse>(HttpMethod.Post, $"/v1/families/{familyId}/invitations", new CreateInvitationRequest(InviteCodes.TokenHash(token), inviter), cancellationToken);

    /// <summary>Invitations someone has answered, waiting for the safety code to be compared.</summary>
    public Task<IReadOnlyList<PendingInvitation>> PendingInvitationsAsync(CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<PendingInvitation>>(HttpMethod.Get, $"/v1/families/{familyId}/invitations", null, cancellationToken);

    public Task AcceptInvitationAsync(Guid invitationId, AcceptInvitationRequest accept, CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Post, $"/v1/families/{familyId}/invitations/{invitationId}/accept", accept, cancellationToken);

    /// <summary>Signed with the new device's key; the relay answers with the family and the inviter's public keys.</summary>
    public Task<JoinInvitationResponse> JoinInvitationAsync(byte[] token, PublicIdentity member, CancellationToken cancellationToken) =>
        SendAsync<JoinInvitationResponse>(HttpMethod.Post, "/v1/invitations/join", new JoinInvitationRequest(Convert.ToBase64String(token), member), cancellationToken);

    public Task<InvitationStatus> InvitationStatusAsync(Guid invitationId, CancellationToken cancellationToken) =>
        SendAsync<InvitationStatus>(HttpMethod.Get, $"/v1/invitations/{invitationId}", null, cancellationToken);

    public Task AddCertificateAsync(MemberCertificate certificate, CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Post, $"/v1/families/{familyId}/certificates", certificate, cancellationToken);

    public Task<IReadOnlyList<MemberCertificate>> CertificatesAsync(CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<MemberCertificate>>(HttpMethod.Get, $"/v1/families/{familyId}/certificates", null, cancellationToken);

    /// <summary>A one-minute token with which a notification connection joins this family.</summary>
    public async Task<string> NotificationTokenAsync(CancellationToken cancellationToken) =>
        (await SendAsync<NotificationToken>(HttpMethod.Post, $"/v1/families/{familyId}/notifications/token", null, cancellationToken).ConfigureAwait(false)).Token;

    public Task PutFilePartAsync(Guid fileId, int part, byte[] box, CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Put, string.Create(CultureInfo.InvariantCulture, $"/v1/families/{familyId}/files/{fileId}/{part}"), new FilePart(Convert.ToBase64String(box)), cancellationToken);

    public async Task<byte[]> GetFilePartAsync(Guid fileId, int part, CancellationToken cancellationToken) =>
        Convert.FromBase64String((await SendAsync<FilePart>(HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"/v1/families/{familyId}/files/{fileId}/{part}"), null, cancellationToken).ConfigureAwait(false)).Box);

    public Task DeleteFileAsync(Guid fileId, CancellationToken cancellationToken) =>
        SendAndForgetAsync(HttpMethod.Delete, $"/v1/families/{familyId}/files/{fileId}", null, cancellationToken);

    public async Task<BatchPage> PullAsync(long after, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"/v1/families/{familyId}/changes?after={after}"), null, cancellationToken).ConfigureAwait(false);
        return (await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<BatchPage>(response.Content, cancellationToken).ConfigureAwait(false))!;
    }

    internal async Task<T> SendAsync<T>(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, pathAndQuery, body, cancellationToken).ConfigureAwait(false);
        return (await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<T>(response.Content, cancellationToken).ConfigureAwait(false))!;
    }

    private async Task SendAndForgetAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, pathAndQuery, body, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string pathAndQuery, object? body, CancellationToken cancellationToken)
    {
        var bytes = body is null ? [] : System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(body, body.GetType());
        using var request = new HttpRequestMessage(method, pathAndQuery);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(bytes);
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        var (key, seconds, signature) = RequestSigning.Sign(keys, method.Method, pathAndQuery, time.GetUtcNow().ToUnixTimeSeconds(), bytes);
        request.Headers.Add(RequestSigning.KeyHeader, key);
        request.Headers.Add(RequestSigning.TimeHeader, seconds);
        request.Headers.Add(RequestSigning.SignatureHeader, signature);
        var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            using (response)
            {
                throw new RelayException(response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            }
        }

        return response;
    }
}

public sealed class RelayException(System.Net.HttpStatusCode status, string detail)
    : Exception($"The relay refused the request ({(int)status}): {detail}")
{
    public System.Net.HttpStatusCode Status { get; } = status;
}
