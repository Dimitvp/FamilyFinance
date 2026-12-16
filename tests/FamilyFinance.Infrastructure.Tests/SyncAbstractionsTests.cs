using FamilyFinance.Application.Attachments;
using FamilyFinance.Application.Sync;
using FamilyFinance.Infrastructure.Crypto;
using FamilyFinance.Infrastructure.Relay;
using FamilyFinance.Infrastructure.Sync;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>The screens see sync only through the Application's abstractions; here, that each one is the real thing.</summary>
public sealed class SyncAbstractionsTests
{
    [Fact]
    public async Task TheLongLivedAbstractions_AreTheSameObjectsAsTheirImplementations()
    {
        await using var services = Services().BuildServiceProvider();

        Assert.Same(services.GetRequiredService<SyncConnection>(), services.GetRequiredService<ISyncConnection>());
        Assert.Same(services.GetRequiredService<SyncSwitch>(), services.GetRequiredService<ILocalChangeNotifier>());
        Assert.Same(services.GetRequiredService<RelayNotifications>(), services.GetRequiredService<IFamilyChangeNotifications>());
        Assert.IsType<SyncCodeFormat>(services.GetRequiredService<ISyncCodeFormat>());
    }

    [Theory]
    [InlineData(typeof(IFamilySetup), typeof(RelaySetup))]
    [InlineData(typeof(IMemberInvitations), typeof(MemberInvitations))]
    [InlineData(typeof(IFamilyDevices), typeof(DeviceRegistry))]
    [InlineData(typeof(IAttachmentSharing), typeof(AttachmentCopies))]
    public void ThePerWorkAbstractions_AreScoped_AndImplemented(Type abstraction, Type implementation)
    {
        var services = Services();
        services.AddFamilyFinanceInfrastructure(DatabaseProvider.Sqlite, "Data Source=:memory:", Path.GetTempPath());

        var registered = Assert.Single(services, s => s.ServiceType == abstraction);
        Assert.Equal(ServiceLifetime.Scoped, registered.Lifetime);
        Assert.True(abstraction.IsAssignableFrom(implementation));
    }

    [Fact]
    public void WithoutAnIdentityFile_SyncIsNotAvailable_AndNobodyIsConnected()
    {
        using var services = Services().BuildServiceProvider();
        var connection = services.GetRequiredService<ISyncConnection>();

        Assert.False(connection.IsAvailable);
        Assert.Null(connection.Account);
    }

    [Fact]
    public void TheCodeFormat_KnowsInvitationCodesAndRecoverySecrets_ApartFromEachOther()
    {
        var format = new SyncCodeFormat();
        var invitation = InviteCodes.NewInvitation().Code;
        var recovery = RecoverySecret.Generate().ToKitText();

        Assert.True(format.IsInvitationCode(invitation));
        Assert.True(format.IsInvitationCode(invitation.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal)));
        Assert.False(format.IsInvitationCode(recovery));
        Assert.True(format.IsRecoverySecret(recovery));
        Assert.False(format.IsRecoverySecret(invitation));
        Assert.False(format.IsRecoverySecret("FF1-1234"));
    }

    [Fact]
    public void AnInvitee_WaitingOnTheRelay_IsTheApplicationsWaitingInvitee()
    {
        WaitingInvitee waiting = new InviteeWaiting(Guid.NewGuid(), MemberKeys.Generate().Public, "123 456 789 012");

        Assert.Equal("123 456 789 012", waiting.SafetyCode);
    }

    [Fact]
    public void ARelayRefusal_IsASyncServerException_WithItsStatus()
    {
        SyncServerException refused = new RelayException(System.Net.HttpStatusCode.Forbidden, "revoked");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, refused.Status);
    }

    private static ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddFamilyFinanceSync(new Uri("http://relay"), identityFile: null);
        return services;
    }
}
