using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Payroll;
using FamilyFinance.Application.Queries;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using System.Globalization;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>A regular income known by its net (e.g. a salary without payslips); gross only if known.</summary>
public sealed partial class IncomeSourceEditorViewModel(IScoped<IIncomeSourceService> incomeSources, IScoped<ILookupQueries> lookups, AppState state) : DialogViewModel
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
        var input = await incomeSources.RunAsync(service => service.GetForEditAsync(id, CancellationToken.None));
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
                Error = "Брутото не е число - остави го празно, ако не го знаеш.";
                return;
            }
        }

        var input = new IncomeSourceInput(Name, Owner?.MemberId, net, gross);
        try
        {
            await incomeSources.RunAsync(service => _editingId is { } id
                ? service.UpdateAsync(id, input, CancellationToken.None)
                : service.CreateAsync(input, CancellationToken.None));
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (Exception ex) when (ex is DomainException or NotFoundException)
        {
            Error = ex.Message;
        }
    }

    /// <summary>The first tap on Изтрий only asks.</summary>
    public DeleteConfirmation DeleteGuard { get; } = new();

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editingId is not { } id)
        {
            return;
        }

        if (DeleteGuard.AskFirst())
        {
            return;
        }

        await incomeSources.RunAsync(service => service.DeleteAsync(id, CancellationToken.None));
        Host?.Close();
        state.NotifyDataChanged();
    }

    private async Task LoadOwnersAsync()
    {
        var members = await lookups.RunAsync(queries => queries.MembersAsync(CancellationToken.None));
        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Общо семейство"));
        foreach (var m in members)
        {
            Owners.Add(new OwnerOption(m.Id, m.Name));
        }
    }
}
