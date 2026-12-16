using FamilyFinance.Application.Sync;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;

namespace FamilyFinance.Relay.Tests;

/// <summary>The same journeys as the app's screens take them: only through the Application's sync abstractions.</summary>
public abstract partial class RelaySyncTests
{
    [Fact]
    public async Task ThroughTheApplicationAbstractions_AFamilyIsMade_AnotherComputerJoinsWithTheKit_AndBothAreListed()
    {
        await using var desktop = await ComputerAsync("desktop");
        var login = await desktop.RunAsync<IFamilySetup, NewLogin>(s => s.CreateFamilyAsync(Username, Password, default));
        Assert.True(desktop.Services.GetRequiredService<ISyncCodeFormat>().IsRecoverySecret(login.RecoveryKitText));
        Assert.Equal(new SyncAccount(Username, LoginReady: false), desktop.Services.GetRequiredService<ISyncConnection>().Account);

        var authenticator = Base32Encoding.ToBytes(login.Authenticator.Secret);
        await desktop.RunAsync<IFamilySetup>(s => s.ConfirmAuthenticatorAsync(Code(authenticator), default));
        Assert.Equal(new SyncAccount(Username, LoginReady: true), desktop.Services.GetRequiredService<ISyncConnection>().Account);
        await desktop.RunAsync<IFamilyDevices>(d => d.RegisterThisDeviceAsync(default));
        await desktop.SyncAsync();

        _time.Advance(TimeSpan.FromSeconds(30));
        await using var laptop = await ComputerAsync("laptop");
        await laptop.RunAsync<IFamilySetup>(s => s.JoinAsync(Username, Password, login.RecoveryKitText, Code(authenticator), default));
        await laptop.RunAsync<IFamilyDevices>(d => d.RegisterThisDeviceAsync(default));
        await laptop.SyncAsync();
        await desktop.SyncAsync();

        var you = Assert.Single(await desktop.RunAsync<IFamilyDevices, IReadOnlyList<FamilyMemberView>>(d => d.MembersAsync(default)));
        Assert.True(you.IsYou);
        Assert.Equal(["desktop", "laptop"], you.Devices.Select(d => d.Name));
    }

    [Fact]
    public async Task ThroughTheApplicationAbstractions_AnInvitedMember_ComparesTheSafetyCode_AndJoins()
    {
        await using var ivan = await ComputerAsync("ivan");
        await ivan.RunAsync<IFamilySetup, NewLogin>(s => s.CreateFamilyAsync(Username, Password, default));
        var code = await ivan.RunAsync<IMemberInvitations, string>(i => i.InviteAsync(default));
        Assert.True(ivan.Services.GetRequiredService<ISyncCodeFormat>().IsInvitationCode(code));

        await using var maria = await ComputerAsync("maria");
        var safetyCode = await maria.RunAsync<IMemberInvitations, string>(i => i.StartJoinAsync(code, default));
        var waiting = Assert.Single(await ivan.RunAsync<IMemberInvitations, IReadOnlyList<WaitingInvitee>>(i => i.WaitingAsync(default)));
        Assert.Equal(waiting.SafetyCode, safetyCode);

        await ivan.RunAsync<IMemberInvitations>(i => i.AcceptAsync(waiting, default));
        Assert.True(await maria.RunAsync<IMemberInvitations, bool>(i => i.FinishJoinAsync(default)));
        Assert.Equal(new SyncAccount(string.Empty, LoginReady: false), maria.Services.GetRequiredService<ISyncConnection>().Account);
    }

    [Fact]
    public async Task ThroughTheApplicationAbstractions_AnInviteeTheRelayDidNotGive_IsRefused()
    {
        await using var ivan = await ComputerAsync("ivan");
        await ivan.RunAsync<IFamilySetup, NewLogin>(s => s.CreateFamilyAsync(Username, Password, default));

        await Assert.ThrowsAsync<ArgumentException>(() => ivan.RunAsync<IMemberInvitations>(i => i.AcceptAsync(new MadeUpInvitee(Guid.NewGuid(), "000 000 000 000"), default)));
    }

    private sealed record MadeUpInvitee(Guid InvitationId, string SafetyCode) : WaitingInvitee(InvitationId, SafetyCode);
}
