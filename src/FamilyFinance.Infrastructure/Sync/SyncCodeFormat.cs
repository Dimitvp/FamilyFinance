using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;

namespace FamilyFinance.Infrastructure.Sync;

/// <summary>The kit-text codes of the relay: invitation codes and recovery secrets.</summary>
public sealed class SyncCodeFormat : ISyncCodeFormat
{
    public bool IsInvitationCode(string text) => InviteCodes.IsInvitation(text);

    public bool IsRecoverySecret(string text) => RecoverySecret.IsValid(text);
}
