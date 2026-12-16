using System.Net;
using FamilyFinance.Application.Sync;
using FamilyFinance.Ui.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.Tests;

/// <summary>Settings → „Устройства и членове“, against <see cref="IFamilyDevices"/> only.</summary>
public sealed class FamilyDevicesViewModelTests
{
    private static readonly FamilyDeviceView Laptop = new(Guid.NewGuid(), "Лаптоп", DateTimeOffset.UnixEpoch, IsThisDevice: true);
    private static readonly FamilyDeviceView Phone = new(Guid.NewGuid(), "Телефон", DateTimeOffset.UnixEpoch, IsThisDevice: false);
    private static readonly FamilyMemberView Ivan = new("ivan-key", "ivan@example.com", IsYou: true, [Laptop, Phone]);
    private static readonly FamilyMemberView Maria = new("maria-key", string.Empty, IsYou: false, []);

    private readonly FakeFamilyDevices _devices = new();
    private readonly FamilyDevicesViewModel _viewModel;

    public FamilyDevicesViewModelTests()
    {
        _devices.Members.AddRange([Ivan, Maria]);
        _viewModel = new FamilyDevicesViewModel(InlineScopes.With(services => services.AddSingleton<IFamilyDevices>(_devices)));
    }

    [Fact]
    public async Task Loading_ListsTheMembers_WithThisDeviceAndTheMemberMarked()
    {
        await _viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["ivan@example.com (ти)", "член без вход"], _viewModel.Members.Select(m => m.Title));
        var you = _viewModel.Members[0];
        Assert.False(you.CanRemove);
        Assert.Equal(["Лаптоп (това устройство)", "Телефон"], you.Devices.Select(d => d.Title));
        Assert.Equal([false, true], you.Devices.Select(d => d.CanRevoke));
    }

    [Fact]
    public async Task Loading_BeforeAnyDeviceSynced_SaysWhyTheListIsEmpty()
    {
        _devices.Members.Clear();

        await _viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(_viewModel.Members);
        Assert.NotNull(_viewModel.Status);
    }

    [Fact]
    public async Task RevokingADevice_IsAskedFirst_AndDoneOnlyOnConfirm()
    {
        await _viewModel.LoadCommand.ExecuteAsync(null);
        var phone = _viewModel.Members[0].Devices[1];

        _viewModel.AskRevokeDeviceCommand.Execute(phone);
        Assert.True(_viewModel.IsAsking);
        Assert.Empty(_devices.Calls);

        await _viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal([$"revoke {Phone.Id}"], _devices.Calls);
        Assert.False(_viewModel.IsAsking);
        Assert.Equal("Достъпът на „Телефон“ е отнет.", _viewModel.Status);
    }

    [Fact]
    public async Task RemovingAMember_ThenCancelling_RemovesNobody()
    {
        await _viewModel.LoadCommand.ExecuteAsync(null);

        _viewModel.AskRemoveMemberCommand.Execute(_viewModel.Members[1]);
        _viewModel.CancelCommand.Execute(null);
        await _viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Empty(_devices.Calls);
        Assert.False(_viewModel.IsAsking);
    }

    [Fact]
    public async Task ARemovalTheServerRefuses_IsExplained()
    {
        await _viewModel.LoadCommand.ExecuteAsync(null);
        _devices.Failure = new SyncServerException(HttpStatusCode.Forbidden, "revoked");

        _viewModel.AskRemoveMemberCommand.Execute(_viewModel.Members[1]);
        await _viewModel.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(["remove maria-key"], _devices.Calls);
        Assert.Equal("Сървърът отказа: и на това устройство достъпът е отнет.", _viewModel.Status);
    }
}
