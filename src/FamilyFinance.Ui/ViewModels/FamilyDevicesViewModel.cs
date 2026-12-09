using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Infrastructure.Relay;
using FamilyFinance.Infrastructure.Sync;
using FamilyFinance.Ui.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels;

public sealed record FamilyDeviceRow(FamilyDeviceView Device)
{
    public string Title => Device.IsThisDevice ? $"{Device.Name} (това устройство)" : Device.Name;

    public string Added => $"добавено {Device.AddedAt.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.CurrentCulture)}";

    public bool CanRevoke => !Device.IsThisDevice;
}

public sealed record FamilyMemberRow(FamilyMemberView Member)
{
    public string Title => (Member.Username.Length > 0 ? Member.Username : "член без вход") + (Member.IsYou ? " (ти)" : string.Empty);

    public bool CanRemove => !Member.IsYou;

    public IReadOnlyList<FamilyDeviceRow> Devices { get; } = [.. Member.Devices.Select(d => new FamilyDeviceRow(d))];
}

/// <summary>
/// Settings → Синхронизация → „Устройства и членове“: who has access, and taking it away from a lost device or from a
/// member who leaves. Every removal is asked once more before it is done.
/// </summary>
public sealed partial class FamilyDevicesViewModel(IScopeRunner scopes) : ViewModelBase
{
    private Func<Task>? _confirmed;

    public ObservableCollection<FamilyMemberRow> Members { get; } = [];

    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsking))]
    private string? _question;

    public bool IsAsking => Question is not null;

    [RelayCommand]
    private Task LoadAsync() => RunAsync(async () =>
    {
        var members = await scopes.RunAsync(sp => sp.GetRequiredService<DeviceRegistry>().MembersAsync(CancellationToken.None));
        Members.Clear();
        foreach (var member in members)
        {
            Members.Add(new FamilyMemberRow(member));
        }

        if (Members.Count == 0)
        {
            Status = "Устройствата се появяват тук след първата им синхронизация с тази версия.";
        }
    });

    [RelayCommand]
    private void AskRevokeDevice(FamilyDeviceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Ask(
            $"Да отнема ли достъпа на „{row.Device.Name}“? То спира да получава и изпраща промени веднага. Данните, които вече са на него, остават там.",
            () => scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<DeviceRegistry>().RevokeDeviceAsync(row.Device.Id, CancellationToken.None);
                return true;
            }),
            $"Достъпът на „{row.Device.Name}“ е отнет.");
    }

    [RelayCommand]
    private void AskRemoveMember(FamilyMemberRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Ask(
            $"Да премахна ли {row.Title} от семейството? Всичките му устройства и входът му с парола спират да работят веднага. Записаното от него остава; данните на устройствата му остават при него.",
            () => scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<DeviceRegistry>().RemoveMemberAsync(row.Member.MemberKey, CancellationToken.None);
                return true;
            }),
            $"{row.Title} вече не е в семейството.");
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        var confirmed = _confirmed;
        Cancel();
        if (confirmed is not null)
        {
            await RunAsync(confirmed);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private void Cancel() => (Question, _confirmed) = (null, null);

    private void Ask(string question, Func<Task<bool>> remove, string done)
    {
        Question = question;
        _confirmed = async () =>
        {
            await remove();
            Status = done;
        };
    }

    private async Task RunAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or RelayException or InvalidOperationException)
        {
            Status = ex is RelayException { Status: System.Net.HttpStatusCode.Forbidden }
                ? "Сървърът отказа: и на това устройство достъпът е отнет."
                : ex is HttpRequestException or TaskCanceledException ? "Няма връзка със сървъра. Опитай по-късно." : ex.Message;
        }
    }
}
