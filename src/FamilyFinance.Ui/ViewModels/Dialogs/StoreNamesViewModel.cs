using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Application.Text;
using FamilyFinance.Domain.Common;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.Visuals;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// Цени → „Имена на магазини“: tick a store to correct its name, or tick several that are the same store and choose the
/// one name they have from now on.
/// </summary>
public sealed partial class StoreNamesViewModel(
    IScoped<IStoreQueries> queries, IScoped<IStoreNameService> names, AppState state) : DialogViewModel
{
    /// <summary>Stores are drawn this many at a time, as in the other long lists.</summary>
    public const int PageSize = 40;

    private List<StoreNameRow> _all = [];
    private List<StoreNameRow> _matching = [];
    private string _suggestedName = string.Empty;

    [ObservableProperty]
    private string _search = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyText), nameof(Note))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private string _newName = string.Empty;

    [ObservableProperty]
    private string? _message;

    public override string Title => "Имена на магазини";

    public override double Width => 760;

    public ObservableCollection<StoreNameRow> Stores { get; } = [];

    /// <summary>The ticked stores, most visited first; they stay ticked while the search hides them.</summary>
    public ObservableCollection<StoreNameRow> Chosen { get; } = [];

    public bool HasChosen => Chosen.Count > 0;

    /// <summary>With several ticked, each of their names is one tap away.</summary>
    public bool CanPickName => Chosen.Count > 1;

    public bool HasMore => _matching.Count > Stores.Count;

    public string MoreText => $"Покажи още ({_matching.Count - Stores.Count})";

    public string ApplyText => StoresBecomingOne().Count > 1 ? $"Слей {StoresBecomingOne().Count} магазина" : "Преименувай";

    /// <summary>What is about to happen, before it happens.</summary>
    public string Note
    {
        get
        {
            var stores = StoresBecomingOne();
            return stores.Count > 1
                ? $"Стават един магазин: {string.Join(", ", stores.Select(s => $"„{s.Name}“"))}. Сливането не може да се върне."
                : "Новото име се вижда навсякъде. Старото се помни и пак означава този магазин.";
        }
    }

    private bool CanApply => HasChosen && NewName.Trim() is { Length: > 0 } name && (Chosen.Count > 1 || Chosen[0].Name != name);

    public async Task InitializeAsync()
    {
        var stores = await queries.RunAsync(q => q.ListAsync(CancellationToken.None));
        _all = [.. stores.Select(s => new StoreNameRow(s, OnChosenChanged))];
        OnChosenChanged();
        Show();
    }

    partial void OnSearchChanged(string value) => Show();

    [RelayCommand]
    private void ShowMore()
    {
        foreach (var row in _matching.Skip(Stores.Count).Take(PageSize))
        {
            Stores.Add(row);
        }

        OnShownChanged();
    }

    [RelayCommand]
    private void PickName(StoreNameRow row) => NewName = row.Name;

    [RelayCommand]
    private void ClearChosen()
    {
        foreach (var row in Chosen.ToList())
        {
            row.IsChosen = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        Error = null;
        Message = null;
        var name = NewName.Trim();
        var merged = StoresBecomingOne().Count;
        var former = Chosen[0].Name;
        try
        {
            await names.RunAsync(s => s.UseNameAsync([.. Chosen.Select(c => c.Id)], name, CancellationToken.None));
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
            return;
        }
        catch (NotFoundException)
        {
            await InitializeAsync();
            Error = "Магазин от избраните вече го няма. Списъкът е обновен, избери отново.";
            return;
        }

        await InitializeAsync();
        Message = merged > 1 ? $"{merged} магазина вече са „{name}“." : $"„{former}“ вече е „{name}“.";
        state.NotifyDataChanged();
    }

    private void Show()
    {
        var words = Search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        _matching = [.. _all.Where(s => s.Matches(words))];
        Stores.Clear();
        ShowMore();
    }

    private void OnShownChanged()
    {
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreText));
    }

    /// <summary>Suggests the most visited store's name, unless the user has typed or picked another one.</summary>
    private void OnChosenChanged()
    {
        Chosen.Clear();
        foreach (var row in _all.Where(s => s.IsChosen).OrderByDescending(s => s.Receipts))
        {
            Chosen.Add(row);
        }

        var isUntouched = NewName == _suggestedName;
        _suggestedName = Chosen.FirstOrDefault()?.Name ?? string.Empty;
        if (isUntouched || !HasChosen)
        {
            NewName = _suggestedName;
        }

        OnPropertyChanged(nameof(HasChosen));
        OnPropertyChanged(nameof(CanPickName));
        OnPropertyChanged(nameof(ApplyText));
        OnPropertyChanged(nameof(Note));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The ticked stores and the one that already has the typed name, which joins them.</summary>
    private List<StoreNameRow> StoresBecomingOne() =>
        [.. Chosen.Union(_all.Where(s => string.Equals(s.Name, NewName.Trim(), StringComparison.OrdinalIgnoreCase)))];
}

/// <summary>One store in the list, with a tick.</summary>
public sealed partial class StoreNameRow(StoreSummary store, Action chosenChanged) : ObservableObject
{
    [ObservableProperty]
    private bool _isChosen;

    public Guid Id { get; } = store.Id;

    public string Name { get; } = store.Name;

    public int Receipts { get; } = store.Receipts;

    public string Detail { get; } = store.LastVisit is { } last
        ? $"{store.Receipts} {(store.Receipts == 1 ? "бележка" : "бележки")} · последно {last.ToString("dd.MM.yyyy", Formats.Bulgarian)}"
        : "няма бележки";

    public string OtherNames { get; } = $"и като: {string.Join(", ", store.OtherNames)}";

    public bool HasOtherNames { get; } = store.OtherNames.Count > 0;

    /// <summary>Every word is in its name or in one of the others, typed in either alphabet.</summary>
    public bool Matches(IReadOnlyList<string> words) => NameSound.ContainsAll(words, [Name, .. store.OtherNames]);

    partial void OnIsChosenChanged(bool value) => chosenChanged();
}
