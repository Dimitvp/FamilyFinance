using System.Runtime.CompilerServices;
using FamilyFinance.Application.Attachments;
using FamilyFinance.Application.Sync;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>Runs the view model's work straight away, on the services the test registered.</summary>
internal sealed class InlineScopes(IServiceProvider services) : IScopeRunner
{
    public static InlineScopes With(Action<ServiceCollection> register)
    {
        var services = new ServiceCollection();
        register(services);
        return new InlineScopes(services.BuildServiceProvider());
    }

    public Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> work, [CallerMemberName] string caller = "", [CallerFilePath] string file = "") => work(services);

    public Task<T> RunInBackgroundAsync<T>(Func<IServiceProvider, Task<T>> work, [CallerMemberName] string caller = "", [CallerFilePath] string file = "") => work(services);

    public Task<T> RunLongInBackgroundAsync<T>(Func<IServiceProvider, Task<T>> work, [CallerMemberName] string caller = "", [CallerFilePath] string file = "") => work(services);
}

internal sealed class FakeSyncConnection : ISyncConnection
{
    public bool IsAvailable { get; init; } = true;

    public SyncAccount? Account { get; set; }

    public bool Disconnected { get; private set; }

    public void Disconnect() => (Account, Disconnected) = (null, true);
}

internal sealed class FakeChangeNotifications : IFamilyChangeNotifications, ILocalChangeNotifier
{
    public event EventHandler? Changed;

    public event EventHandler? ChangesLogged;

    public bool Stopped { get; private set; }

    public Task<bool> TryListenAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task StopAsync()
    {
        Stopped = true;
        return Task.CompletedTask;
    }

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public void RaiseLogged() => ChangesLogged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Accepts only the codes it was told are well formed.</summary>
internal sealed class FakeCodeFormat : ISyncCodeFormat
{
    public const string Invitation = "FFP1-GOOD";
    public const string Recovery = "FF1-GOOD";

    public bool IsInvitationCode(string text) => text == Invitation;

    public bool IsRecoverySecret(string text) => text == Recovery;
}

internal sealed class FakeFamilySetup(FakeSyncConnection connection) : IFamilySetup
{
    public static readonly NewLogin Login = new("FF1-THE-KIT", new AuthenticatorSetup("JBSWY3DPEHPK3PXP", "otpauth://totp/FamilyFinance:ivan?secret=JBSWY3DPEHPK3PXP"));

    public List<string> Calls { get; } = [];

    public Exception? Failure { get; set; }

    public Task<NewLogin> CreateFamilyAsync(string username, string password, CancellationToken cancellationToken)
    {
        Calls.Add($"create {username} {password}");
        connection.Account = new SyncAccount(username, LoginReady: false);
        return Answer(Login);
    }

    public Task<NewLogin> SetUpLoginAsync(string username, string password, CancellationToken cancellationToken)
    {
        Calls.Add($"login {username} {password}");
        return Answer(Login);
    }

    public Task<AuthenticatorSetup> StartAuthenticatorAsync(CancellationToken cancellationToken) => Answer(Login.Authenticator);

    public Task ConfirmAuthenticatorAsync(string code, CancellationToken cancellationToken)
    {
        Calls.Add($"confirm {code}");
        return Answer(true);
    }

    public Task DeleteFamilyAsync(CancellationToken cancellationToken)
    {
        Calls.Add("delete");
        connection.Account = null;
        return Answer(true);
    }

    public Task JoinAsync(string username, string password, string recoveryKitText, string code, CancellationToken cancellationToken)
    {
        Calls.Add($"join {username} {password} {recoveryKitText} {code}");
        return Answer(true);
    }

    private Task<T> Answer<T>(T value) => Failure is null ? Task.FromResult(value) : Task.FromException<T>(Failure);
}

internal sealed record FakeInvitee(Guid InvitationId, string SafetyCode) : WaitingInvitee(InvitationId, SafetyCode);

internal sealed class FakeInvitations : IMemberInvitations
{
    public List<WaitingInvitee> Waiting { get; } = [];

    public List<WaitingInvitee> Accepted { get; } = [];

    public List<string> Joined { get; } = [];

    public Task<string> InviteAsync(CancellationToken cancellationToken) => Task.FromResult(FakeCodeFormat.Invitation);

    public Task<IReadOnlyList<WaitingInvitee>> WaitingAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<WaitingInvitee>>(Waiting);

    public Task AcceptAsync(WaitingInvitee invitee, CancellationToken cancellationToken)
    {
        Accepted.Add(invitee);
        return Task.CompletedTask;
    }

    public Task<string> StartJoinAsync(string code, CancellationToken cancellationToken)
    {
        Joined.Add(code);
        return Task.FromResult("111 222 333 444");
    }

    public Task<bool> FinishJoinAsync(CancellationToken cancellationToken) => Task.FromResult(false);
}

internal sealed class FakeFamilyDevices : IFamilyDevices
{
    public List<FamilyMemberView> Members { get; } = [];

    public List<string> Calls { get; } = [];

    public Exception? Failure { get; set; }

    public Task RegisterThisDeviceAsync(CancellationToken cancellationToken)
    {
        Calls.Add("register");
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<FamilyMemberView>> MembersAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FamilyMemberView>>([.. Members]);

    public Task RevokeDeviceAsync(Guid deviceId, CancellationToken cancellationToken)
    {
        Calls.Add($"revoke {deviceId}");
        return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
    }

    public Task RemoveMemberAsync(string memberKey, CancellationToken cancellationToken)
    {
        Calls.Add($"remove {memberKey}");
        return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
    }
}

/// <summary>The far side of a sync: what this device receives, or how the server refuses.</summary>
internal sealed class FakeSyncServer : ISyncStore, ISyncChannel
{
    public ApplyResult Pulled { get; set; } = new(0, 0, 0, 0, 0);

    public Exception? Failure { get; set; }

    public int Syncs { get; private set; }

    public Task<string> DeviceAsync(CancellationToken cancellationToken) => Task.FromResult("here");

    public Task<IReadOnlyList<ChangeEvent>> UnpublishedAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ChangeEvent>>([]);

    public Task MarkPublishedAsync(IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<ApplyResult> ApplyAsync(IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken) => Task.FromResult(Pulled);

    public Task PublishAsync(string device, IReadOnlyList<ChangeEvent> events, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<ChangeEvent>> ReceiveAsync(string device, CancellationToken cancellationToken)
    {
        Syncs++;
        return Failure is null ? Task.FromResult<IReadOnlyList<ChangeEvent>>([]) : Task.FromException<IReadOnlyList<ChangeEvent>>(Failure);
    }

    public Task AcknowledgeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class FakeAttachmentSharing : IAttachmentSharing
{
    public ShareReport Report { get; set; } = new(0, 0, 0);

    public Task<ShareReport> ShareAsync(TimeSpan budget, CancellationToken cancellationToken) => Task.FromResult(Report);
}
