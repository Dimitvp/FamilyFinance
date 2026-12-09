using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>A regular income known by its net (e.g. a salary without payslips); gross only if known.</summary>
public sealed partial class IncomeSourceEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private Guid? _editingId;

    [ObservableProperty]
    private string _name = "Заплата";

    [ObservableProperty]
    private string _net = string.Empty;

    [ObservableProperty]
    private string _gross = string.Empty;

    [ObservableProperty]
    private OwnerOption? _owner;

    public override string Title => _editingId is null ? "Нов редовен доход" : "Редовен доход";

    public bool IsEditing => _editingId is not null;

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public async Task InitializeForNewAsync()
    {
        await LoadOwnersAsync();
        Owner = Owners.FirstOrDefault(o => o.MemberId == state.Filter.MemberId) ?? Owners.FirstOrDefault();
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadOwnersAsync();
        var input = await scopes.RunAsync(sp => sp.GetRequiredService<IncomeSourceService>().GetForEditAsync(id, CancellationToken.None));
        Name = input.Name;
        Net = input.NetMonthly.ToString("0.00", CultureInfo.InvariantCulture);
        Gross = input.GrossMonthly?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty;
        Owner = Owners.FirstOrDefault(o => o.MemberId == input.OwnerMemberId);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (PayslipEditorViewModel.Parse(Net) is not { } net)
        {
            Error = "Въведи нетната сума на месец.";
            return;
        }

        decimal? gross = null;
        if (!string.IsNullOrWhiteSpace(Gross))
        {
            gross = PayslipEditorViewModel.Parse(Gross);
            if (gross is null)
            {
                Error = "Брутото не е число — остави го празно, ако не го знаеш.";
                return;
            }
        }

        var input = new IncomeSourceInput(Name, Owner?.MemberId, net, gross);
        try
        {
            await scopes.RunAsync(async sp =>
            {
                var service = sp.GetRequiredService<IncomeSourceService>();
                if (_editingId is { } id)
                {
                    await service.UpdateAsync(id, input, CancellationToken.None);
                }
                else
                {
                    await service.CreateAsync(input, CancellationToken.None);
                }

                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        await scopes.RunAsync(async sp =>
        {
            await sp.GetRequiredService<IncomeSourceService>().DeleteAsync(id, CancellationToken.None);
            return true;
        });
        Host?.Close();
        state.NotifyDataChanged();
    }

    private async Task LoadOwnersAsync()
    {
        var members = await scopes.RunAsync(sp => sp.GetRequiredService<ILookupQueries>().MembersAsync(CancellationToken.None));
        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }
    }
}
