using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.SinkingFunds;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

public sealed partial class SinkingFundEditorViewModel(IScoped<IScheduledPaymentService> scheduledPayments, IScoped<ILookupQueries> lookups, AppState state) : DialogViewModel
{
    private Guid? _editingId;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _amount = string.Empty;

    [ObservableProperty]
    private OwnerOption? _owner;

    public override string Title => _editingId is null ? "Нова купчинка" : "Купчинка";

    public bool IsEditing => _editingId is not null;

    public IReadOnlyList<MonthToggle> Months { get; } =
        Enumerable.Range(1, 12).Select(m => new MonthToggle(m, Formats.ShortMonth(m))).ToList();

    public ObservableCollection<OwnerOption> Owners { get; } = [];

    public void InitializeForNew()
    {
        _ = LoadOwnersAsync().ContinueWith(_ => Owner = Owners.FirstOrDefault(), TaskScheduler.FromCurrentSynchronizationContext());
    }

    public async Task InitializeForEditAsync(Guid id)
    {
        _editingId = id;
        await LoadOwnersAsync();
        var fund = (await scheduledPayments.RunAsync(service => service.GetOverviewAsync(CancellationToken.None)))
            .Funds.Single(f => f.Id == id);
        Name = fund.Name;
        Amount = fund.AmountPerPayment.ToString("0.00", CultureInfo.InvariantCulture);
        Owner = Owners.FirstOrDefault(o => o.MemberId == fund.OwnerMemberId);
        foreach (var month in Months)
        {
            month.IsSelected = fund.DueMonths.Contains(month.Month);
        }

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEditing));
    }

    [RelayCommand]
    private void SelectAllMonths()
    {
        foreach (var m in Months)
        {
            m.IsSelected = true;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (!decimal.TryParse(Amount.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
        {
            Error = "Въведи сума на едно плащане.";
            return;
        }

        var due = Months.Where(m => m.IsSelected).Select(m => m.Month).ToList();
        if (due.Count == 0)
        {
            Error = "Отбележи в кои месеци се плаща.";
            return;
        }

        var input = new ScheduledPaymentInput(Name, amount, due, Owner?.MemberId);
        try
        {
            await scheduledPayments.RunAsync(service => _editingId is { } id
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

        await scheduledPayments.RunAsync(service => service.DeleteAsync(id, CancellationToken.None));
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

public sealed partial class MonthToggle(int month, string name) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public int Month { get; } = month;

    public string Name { get; } = name;
}
