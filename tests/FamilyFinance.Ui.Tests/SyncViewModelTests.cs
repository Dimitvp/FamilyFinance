using System.Net;
using Avalonia.Headless.XUnit;
using FamilyFinance.Application.Attachments;
using FamilyFinance.Application.Sync;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>Settings → Синхронизация, against the Application's sync abstractions only: no relay, no database.</summary>
public sealed class SyncViewModelTests : IDisposable
{
    private readonly FakeSyncConnection _connection = new();
    private readonly FakeChangeNotifications _notifications = new();
    private readonly FakeInvitations _invitations = new();
    private readonly FakeFamilyDevices _devices = new();
    private readonly FakeSyncServer _server = new();
    private readonly FakeAttachmentSharing _sharing = new();
    private readonly AppState _state = new();
    private readonly FakeFamilySetup _setup;
    private readonly SyncViewModel _sync;

    public SyncViewModelTests()
    {
        _setup = new FakeFamilySetup(_connection);
        var scopes = InlineScopes.With(services => services
            .AddSingleton<IFamilySetup>(_setup)
            .AddSingleton<IMemberInvitations>(_invitations)
            .AddSingleton<IFamilyDevices>(_devices)
            .AddSingleton<IAttachmentSharing>(_sharing)
            .AddSingleton<ISyncStore>(_server)
            .AddSingleton<ISyncChannel>(_server)
            .AddSingleton<SyncService>());
        var log = new AppLog(Path.Combine(Directory.CreateTempSubdirectory("ff-sync-vm-").FullName, "app.log"));
        _sync = new SyncViewModel(scopes, _connection, _state, _notifications, _notifications, new FakeCodeFormat(), log, new AppActivity(log), new InlineUiThread());
    }

    public void Dispose() => _sync.Dispose();

    [Fact]
    public void NotConnected_OffersToConnect()
    {
        Assert.True(_sync.IsAvailable);
        Assert.False(_sync.IsConnected);
        Assert.True(_sync.IsNotConnected);
        Assert.Equal(string.Empty, _sync.ConnectedAs);
    }

    [Fact]
    public void ConnectedWithoutAConfirmedAuthenticator_AsksForIt()
    {
        _connection.Account = new SyncAccount("ivan@example.com", LoginReady: false);

        Assert.True(_sync.IsConnected);
        Assert.Equal("Свързан като ivan@example.com.", _sync.ConnectedAs);
        Assert.True(_sync.NeedsAuthenticator);
        Assert.False(_sync.NeedsLogin);
    }

    [Fact]
    public void JoinedByInvitation_AsksForALoginOfTheirOwn_NotForTheAuthenticator()
    {
        _connection.Account = new SyncAccount(string.Empty, LoginReady: false);

        Assert.True(_sync.NeedsLogin);
        Assert.False(_sync.NeedsAuthenticator);
    }

    [Fact]
    public async Task SyncNow_RegistersThisDeviceOnce_AndTellsWhatCameIn()
    {
        _connection.Account = new SyncAccount("ivan@example.com", LoginReady: true);
        _server.Pulled = new ApplyResult(Received: 3, Applied: 2, Deleted: 0, Pending: 0, Rejected: 0);
        var dataChanged = 0;
        _state.DataChanged += (_, _) => dataChanged++;

        await _sync.SyncNowCommand.ExecuteAsync(null);
        await _sync.SyncNowCommand.ExecuteAsync(null);

        Assert.Equal(["register"], _devices.Calls);
        Assert.Equal(2, _server.Syncs);
        Assert.Equal(2, dataChanged);
        Assert.Contains("получени 3 промени", _sync.Status, StringComparison.Ordinal);
        Assert.False(_sync.IsBusy);
    }

    [Fact]
    public async Task SyncNow_WhileNotConnected_DoesNothing()
    {
        await _sync.SyncNowCommand.ExecuteAsync(null);

        Assert.Equal(0, _server.Syncs);
        Assert.Empty(_devices.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "достъпът му до семейството е отнет")]
    [InlineData(HttpStatusCode.TooManyRequests, "Твърде много опити")]
    public async Task SyncNow_RefusedByTheServer_SaysWhyInWords(HttpStatusCode status, string expected)
    {
        _connection.Account = new SyncAccount("ivan@example.com", LoginReady: true);
        _server.Failure = new SyncServerException(status, "refused");

        await _sync.SyncNowCommand.ExecuteAsync(null);

        Assert.Contains(expected, _sync.Status, StringComparison.Ordinal);
        Assert.False(_sync.IsBusy);
    }

    [Fact]
    public async Task SyncNow_WhenTheLocalDatabaseIsBusy_SaysItWillRetry_AndDoesNotThrow()
    {
        _connection.Account = new SyncAccount("ivan@example.com", LoginReady: true);
        _server.Failure = new InvalidOperationException("database is locked"); // stands for EF's DbUpdateException

        await _sync.SyncNowCommand.ExecuteAsync(null);

        Assert.Contains("ще опитам пак", _sync.Status, StringComparison.Ordinal);
        Assert.False(_sync.IsBusy);
    }

    [Fact]
    public async Task SyncNow_WithPhotosLeftForLater_SaysHowManyWait()
    {
        _connection.Account = new SyncAccount("ivan@example.com", LoginReady: true);
        _sharing.Report = new ShareReport(Uploaded: 2, Left: 5, Removed: 0);

        await _sync.SyncNowCommand.ExecuteAsync(null);

        Assert.Contains("качени 2, остават 5", _sync.PhotoStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMistypedInvitationCode_IsCaughtBeforeTheServerIsAsked()
    {
        _sync.InvitationInput = "FFP1-TYPO";

        await _sync.StartInvitationJoinCommand.ExecuteAsync(null);

        Assert.Empty(_invitations.Joined);
        Assert.Contains("започва с FFP1", _sync.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWellFormedInvitationCode_ShowsTheSafetyCodeToCompare()
    {
        _sync.InvitationInput = FakeCodeFormat.Invitation;

        await _sync.StartInvitationJoinCommand.ExecuteAsync(null);

        Assert.Equal([FakeCodeFormat.Invitation], _invitations.Joined);
        Assert.Equal("111 222 333 444", _sync.JoinSafetyCode);
    }

    [Fact]
    public async Task TheInviter_AcceptsExactlyThePersonWhoseCodeWasCompared()
    {
        _connection.Account = new SyncAccount("ivan@example.com", LoginReady: true);
        var maria = new FakeInvitee(Guid.NewGuid(), "123 456 789 012");
        _invitations.Waiting.Add(maria);

        await _sync.CheckInvitationsCommand.ExecuteAsync(null);
        Assert.Equal("123 456 789 012", _sync.WaitingSafetyCode);
        await _sync.AcceptInvitationCommand.ExecuteAsync(null);

        Assert.Same(maria, Assert.Single(_invitations.Accepted));
        Assert.Null(_sync.Waiting);
    }

    [Fact]
    public async Task AMistypedRecoverySecret_IsCaughtBeforeTheServerIsAsked()
    {
        (_sync.JoinUsername, _sync.JoinPassword, _sync.JoinRecovery, _sync.JoinCode) = ("ivan@example.com", "дълга парола за тест", "FF1-TYPO", "123456");

        await _sync.JoinCommand.ExecuteAsync(null);

        Assert.Empty(_setup.Calls);
        Assert.Contains("започва с FF1", _sync.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Joining_HandsTheKitAsTyped_AndForgetsTheSecretsAfterwards()
    {
        (_sync.JoinUsername, _sync.JoinPassword, _sync.JoinRecovery, _sync.JoinCode) = ("ivan@example.com", "дълга парола за тест", FakeCodeFormat.Recovery, "123456");

        await _sync.JoinCommand.ExecuteAsync(null);

        Assert.Equal([$"join ivan@example.com дълга парола за тест {FakeCodeFormat.Recovery} 123456"], _setup.Calls);
        Assert.Equal((string.Empty, string.Empty, string.Empty), (_sync.JoinPassword, _sync.JoinRecovery, _sync.JoinCode));
    }

    [Fact]
    public async Task AWrongPasswordOrCode_IsExplained_AndTheFormStaysFilled()
    {
        _setup.Failure = new SyncServerException(HttpStatusCode.Unauthorized, "wrong");
        (_sync.JoinUsername, _sync.JoinPassword, _sync.JoinRecovery, _sync.JoinCode) = ("ivan@example.com", "дълга парола за тест", FakeCodeFormat.Recovery, "123456");

        await _sync.JoinCommand.ExecuteAsync(null);

        Assert.Contains("Грешен имейл, парола", _sync.Status, StringComparison.Ordinal);
        Assert.Equal(FakeCodeFormat.Recovery, _sync.JoinRecovery);
    }

    [Fact]
    public async Task APasswordShorterThanTwelve_IsRefusedBeforeAnythingIsMade()
    {
        (_sync.Username, _sync.Password, _sync.PasswordAgain) = ("ivan@example.com", "кратка", "кратка");

        await _sync.CreateCommand.ExecuteAsync(null);

        Assert.Empty(_setup.Calls);
        Assert.Contains("поне 12 знака", _sync.Status, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task MakingTheFamily_ShowsTheKitOnce_AndTheAuthenticatorAsAQrCode()
    {
        (_sync.Username, _sync.Password, _sync.PasswordAgain) = ("ivan@example.com", "дълга парола за тест", "дълга парола за тест");

        await _sync.CreateCommand.ExecuteAsync(null);

        Assert.Equal(["create ivan@example.com дълга парола за тест"], _setup.Calls);
        Assert.Equal(FakeFamilySetup.Login.RecoveryKitText, _sync.RecoveryText);
        Assert.Equal(FakeFamilySetup.Login.Authenticator.Secret, _sync.AuthenticatorSecret);
        Assert.NotNull(_sync.AuthenticatorQr);
        Assert.Equal((string.Empty, string.Empty), (_sync.Password, _sync.PasswordAgain));
        Assert.True(_sync.IsConnected);
    }

    [Fact]
    public void Disconnecting_StopsListening_AndForgetsTheConnection()
    {
        _connection.Account = new SyncAccount("ivan@example.com", LoginReady: true);

        _sync.DisconnectCommand.Execute(null);

        Assert.True(_connection.Disconnected);
        Assert.True(_notifications.Stopped);
        Assert.False(_sync.IsConnected);
    }

    [Fact]
    public async Task DeletingTheFamily_NeedsTheWordTyped_ThenStopsListeningAndDeletes()
    {
        _connection.Account = new SyncAccount("ivan@example.com", LoginReady: true);
        Assert.False(_sync.DeleteFamilyCommand.CanExecute(null));

        _sync.DeleteConfirmation = SyncViewModel.DeleteWord.ToLowerInvariant();
        await _sync.DeleteFamilyCommand.ExecuteAsync(null);

        Assert.Equal(["delete"], _setup.Calls);
        Assert.True(_notifications.Stopped);
        Assert.False(_sync.IsConnected);
    }
}
