namespace FamilyFinance.Application.Sync;

/// <summary>Recognises the codes a person types in while connecting, so a typo is caught before the server is asked.</summary>
public interface ISyncCodeFormat
{
    /// <summary>Whether <paramref name="text"/> reads as an invitation code (<c>FFP1-…</c>).</summary>
    bool IsInvitationCode(string text);

    /// <summary>Whether <paramref name="text"/> reads as a recovery secret (<c>FF1-…</c>).</summary>
    bool IsRecoverySecret(string text);
}
