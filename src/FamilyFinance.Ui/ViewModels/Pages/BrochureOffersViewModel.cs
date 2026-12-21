using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Brochures;
using FamilyFinance.Ui.Services;

namespace FamilyFinance.Ui.ViewModels.Pages;

/// <summary>
/// „Промоции от брошурите“ in „Пазаруване“: every offer read from this week's (and next week's, once out) grocery
/// brochures of Lidl, Kaufland and Fantastico, with a search. For now the whole list, so the reading can be checked; the
/// products we buy often are picked out of it later.
/// </summary>
public sealed partial class BrochureOffersViewModel(IScoped<IBrochureService> brochures) : ObservableObject
{
    public const int PageSize = 40;

    private List<BrochureOfferRow> _all = [];
    private List<BrochureOfferRow> _matching = [];

    [ObservableProperty] private bool _isShown;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "Още не са четени брошури. Натисни „Прочети брошурите“.";
    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private bool _hasMore;

    public ObservableCollection<BrochureOfferRow> Offers { get; } = [];

    /// <summary>Shows what was read before, without going online.</summary>
    public async Task LoadAsync()
    {
        if (_all.Count > 0)
        {
            return;
        }

        Show(await brochures.RunAsync(s => s.CurrentAsync(CancellationToken.None)), []);
    }

    [RelayCommand]
    private void Toggle() => IsShown = !IsShown;

    /// <summary>Downloads and reads the brochures that came out since the last time.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        Status = "Чета брошурите. Всяка е 20-50 MB, затова отнема около минута.";
        try
        {
            var refresh = await brochures.RunInBackgroundAsync(s => s.RefreshAsync(CancellationToken.None));
            Show(refresh.Readings, refresh.Problems);
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSearchChanged(string value) => Filter();

    [RelayCommand]
    private void ShowMore()
    {
        foreach (var row in _matching.Skip(Offers.Count).Take(PageSize))
        {
            Offers.Add(row);
        }

        HasMore = Offers.Count < _matching.Count;
    }

    private void Show(IReadOnlyList<BrochureReading> readings, IReadOnlyList<string> problems)
    {
        var rows = readings
            .OrderBy(r => r.Brochure.Chain).ThenBy(r => r.Brochure.ValidFrom)
            .SelectMany(r => r.Offers.Select(o => new BrochureOfferRow(r.Brochure, o)))
            .ToList();
        if (!rows.Select(r => r.Key).SequenceEqual(_all.Select(r => r.Key)))
        {
            _all = rows;
            Filter();
        }

        Status = Summary(readings, problems);
    }

    private void Filter()
    {
        var search = Search.Trim();
        _matching = search.Length == 0
            ? _all
            : [.. _all.Where(r => r.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase))];
        Offers.Clear();
        ShowMore();
    }

    private static string Summary(IReadOnlyList<BrochureReading> readings, IReadOnlyList<string> problems)
    {
        var read = readings.Count == 0
            ? "Няма прочетени брошури."
            : string.Join(", ", readings
                .GroupBy(r => r.Brochure.Chain)
                .Select(g => $"{g.Key} {g.Sum(r => r.Offers.Count)} оферти"));
        return problems.Count == 0 ? read : $"{read} Не стигнах до: {string.Join("; ", problems)}";
    }
}

/// <summary>One offer as the card shows it: the product, the brochure price and where in which brochure it is.</summary>
public sealed class BrochureOfferRow(Brochure brochure, BrochureOffer offer)
{
    private static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");

    /// <summary>Tells two lists apart without comparing every text.</summary>
    public (BrochureChain, string, int, decimal) Key => (brochure.Chain, brochure.Id, offer.Page, offer.Price);

    public string Name => offer.Name ?? "(без име)";

    public string Price => offer.Price.ToString("0.00 €", Bulgarian);

    public string Before => offer.RegularPrice is { } before
        ? $"преди {before.ToString("0.00", Bulgarian)}" + (offer.DiscountPercent is { } cut ? $", -{cut}%" : string.Empty)
        : offer.DiscountPercent is { } only ? $"-{only}%" : string.Empty;

    /// <summary>"21.12-27.12", or "до 10.03" when the chain gives only the last day.</summary>
    private string Days => brochure.ValidFrom is { } from
        ? string.Create(Bulgarian, $"{from:dd.MM}-{brochure.ValidTo:dd.MM}")
        : string.Create(Bulgarian, $"до {brochure.ValidTo:dd.MM}");

    public string Where => string.Create(Bulgarian,
        $"{brochure.Chain}, {(brochure.Kind == BrochureKind.CareBasket ? "Кошница с грижа" : "брошура")} {Days}, стр. {brochure.PageLabel(offer.Page)}");
}
