using System.Text.Json;

namespace FamilyFinance.Infrastructure.Crypto;

/// <summary>
/// A member's keys in one piece: their own keys and the keys of the spaces they can read. Wrapped with the wrapping
/// key, it is what the relay keeps for the password login and what a new device gets back.
/// </summary>
public sealed class KeyRing(MemberKeys member, IReadOnlyList<SpaceKey> spaces) : IDisposable
{
    public MemberKeys Member { get; } = member;

    public IReadOnlyList<SpaceKey> Spaces { get; } = spaces;

    public SpaceKey Space(Guid keyId) => Spaces.FirstOrDefault(s => s.Id == keyId)
        ?? throw new KeyNotFoundException($"No key {keyId} in this key ring.");

    public byte[] WrapWith(ReadOnlySpan<byte> wrappingKey)
    {
        var spaces = new List<WrappedSpace>();
        foreach (var space in Spaces)
        {
            spaces.Add(new WrappedSpace(space.Id, space.WrapWith(wrappingKey)));
        }

        var wrapped = new Wrapped(Member.WrapWith(wrappingKey), spaces);
        return JsonSerializer.SerializeToUtf8Bytes(wrapped);
    }

    /// <exception cref="System.Security.Cryptography.CryptographicException">Wrong wrapping key or damaged.</exception>
    public static KeyRing Unwrap(ReadOnlySpan<byte> wrappingKey, ReadOnlySpan<byte> wrapped)
    {
        var parts = JsonSerializer.Deserialize<Wrapped>(wrapped) ?? throw new System.Security.Cryptography.CryptographicException("Empty key ring.");
        var member = MemberKeys.Unwrap(wrappingKey, parts.Member);
        var spaces = new List<SpaceKey>();
        foreach (var space in parts.Spaces)
        {
            spaces.Add(SpaceKey.Unwrap(space.Id, wrappingKey, space.Key));
        }

        return new KeyRing(member, spaces);
    }

    public void Dispose() => Member.Dispose();

    private sealed record Wrapped(byte[] Member, IReadOnlyList<WrappedSpace> Spaces);

    private sealed record WrappedSpace(Guid Id, byte[] Key);
}
