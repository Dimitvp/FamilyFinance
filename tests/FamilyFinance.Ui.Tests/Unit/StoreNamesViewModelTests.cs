using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.Tests.Unit.Fakes;
using FamilyFinance.Ui.ViewModels;
using FamilyFinance.Ui.ViewModels.Dialogs;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>„Имена на магазини“ on its own: one tick corrects a name, several make one store.</summary>
public sealed class StoreNamesViewModelTests
{
    private readonly FakeStores _stores = new();
    private readonly AppState _state = new();
    private readonly StoreNamesViewModel _dialog;

    public StoreNamesViewModelTests() =>
        _dialog = new StoreNamesViewModel(new InlineScoped<IStoreQueries>(_stores), new InlineScoped<IStoreNameService>(_stores), _state);

    private StoreNameRow Row(string name) => _dialog.Stores.Single(s => s.Name == name);

    [Fact]
    public async Task OneStore_IsRenamed_OnlyOnceItsNameIsChanged()
    {
        var id = _stores.Add("Ябалка", 2);
        await _dialog.InitializeAsync();
        var changes = 0;
        _state.DataChanged += (_, _) => changes++;

        Row("Ябалка").IsChosen = true;
        Assert.Equal(("Ябалка", "Преименувай"), (_dialog.NewName, _dialog.ApplyText));
        Assert.False(_dialog.ApplyCommand.CanExecute(null));

        _dialog.NewName = " Ябълка ";
        await _dialog.ApplyCommand.ExecuteAsync(null);

        var (ids, name) = Assert.Single(_stores.Named);
        Assert.Equal([id], ids);
        Assert.Equal("Ябълка", name);
        Assert.Equal(1, changes);
        Assert.False(_dialog.HasChosen);
    }

    [Fact]
    public async Task SeveralStores_AreMerged_UnderTheMostVisitedName_UntilAnotherIsPicked()
    {
        var small = _stores.Add("При Мими", 1);
        var big = _stores.Add("Ябълка", 9);
        await _dialog.InitializeAsync();

        Row("При Мими").IsChosen = true;
        Row("Ябълка").IsChosen = true;
        Assert.Equal(("Ябълка", "Слей 2 магазина"), (_dialog.NewName, _dialog.ApplyText));

        _dialog.PickNameCommand.Execute(Row("При Мими"));
        await _dialog.ApplyCommand.ExecuteAsync(null);

        var (ids, name) = Assert.Single(_stores.Named);
        Assert.Equal([big, small], ids);
        Assert.Equal("При Мими", name);
    }

    [Fact]
    public async Task ATypedName_StaysWhenAnotherStoreIsTicked()
    {
        _stores.Add("При Мими", 1);
        _stores.Add("Ябълка", 9);
        await _dialog.InitializeAsync();
        Row("При Мими").IsChosen = true;
        _dialog.NewName = "Плод и зеленчук";

        Row("Ябълка").IsChosen = true;

        Assert.Equal("Плод и зеленчук", _dialog.NewName);
    }

    [Fact]
    public async Task TheNameOfAnotherStore_SaysThatTheyWillBeMerged()
    {
        _stores.Add("Ябалка", 1);
        _stores.Add("Ябълка", 9);
        await _dialog.InitializeAsync();
        Row("Ябалка").IsChosen = true;

        _dialog.NewName = "ябълка";

        Assert.Equal("Слей 2 магазина", _dialog.ApplyText);
        Assert.Contains("„Ябълка“", _dialog.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_LooksInTheOtherNamesToo_AndKeepsTheTicks()
    {
        _stores.Add("Ябълка", 9, "При Мими");
        _stores.Add("Круша", 1);
        await _dialog.InitializeAsync();
        Row("Круша").IsChosen = true;

        _dialog.Search = "мими";

        Assert.Equal(["Ябълка"], _dialog.Stores.Select(s => s.Name));
        Assert.Equal(["Круша"], _dialog.Chosen.Select(s => s.Name));
    }

    [Fact]
    public async Task OneSearch_FindsBothSpellings_AndMergesOnlyWhatIsTicked()
    {
        var latin = _stores.Add("Kaufland", 9);
        var cyrillic = _stores.Add("Кауфланд", 2);
        _stores.Add("Аптека (Кауфланд)", 1);
        await _dialog.InitializeAsync();

        _dialog.Search = "кауф";
        Assert.Equal(3, _dialog.Stores.Count);
        Assert.False(_dialog.HasChosen);

        Row("Kaufland").IsChosen = true;
        Row("Кауфланд").IsChosen = true;
        await _dialog.ApplyCommand.ExecuteAsync(null);

        var (ids, name) = Assert.Single(_stores.Named);
        Assert.Equal([latin, cyrillic], ids);
        Assert.Equal("Kaufland", name);
    }

    [Fact]
    public async Task StoresFoundByDifferentSearches_CanBeMerged()
    {
        _stores.Add("Ябълка", 9);
        _stores.Add("При Мими", 1);
        await _dialog.InitializeAsync();

        _dialog.Search = "ябъ";
        Row("Ябълка").IsChosen = true;
        _dialog.Search = "мими";
        Row("При Мими").IsChosen = true;

        Assert.Equal("Слей 2 магазина", _dialog.ApplyText);
    }

    [Fact]
    public async Task ALongList_IsDrawnAPageAtATime()
    {
        for (var i = 0; i < StoreNamesViewModel.PageSize + 5; i++)
        {
            _stores.Add($"Магазин {i}", 1);
        }

        await _dialog.InitializeAsync();
        Assert.Equal((StoreNamesViewModel.PageSize, "Покажи още (5)"), (_dialog.Stores.Count, _dialog.MoreText));

        _dialog.ShowMoreCommand.Execute(null);
        Assert.False(_dialog.HasMore);
    }

    [Fact]
    public async Task AStoreGoneInTheMeantime_IsSaid_AndTheListIsFresh()
    {
        var id = _stores.Add("Ябалка", 1);
        await _dialog.InitializeAsync();
        Row("Ябалка").IsChosen = true;
        _dialog.NewName = "Ябълка";
        _stores.Stores.Clear();
        _stores.Failure = new NotFoundException("Merchant", id);

        await _dialog.ApplyCommand.ExecuteAsync(null);

        Assert.NotNull(_dialog.Error);
        Assert.Empty(_dialog.Stores);
    }
}
