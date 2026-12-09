using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FamilyFinance.Application.Investments;
using FamilyFinance.Ui.Services;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Ui.ViewModels.Dialogs;

/// <summary>
/// "Цена от": connects an instrument already held to where its price and history come from — a symbol at Yahoo or
/// Twelve Data, a dealer's product pages, or none (then it counts at the price of its trades).
/// </summary>
public sealed partial class PriceSourceEditorViewModel(IScopeRunner scopes, AppState state) : DialogViewModel
{
    private string _instrument = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBullion), nameof(NeedsSymbol), nameof(Hint))]
    private SourceChoice _source = TradeEditorViewModel.SourceChoices[^1];

    [ObservableProperty]
    private string _symbol = string.Empty;

    [ObservableProperty]
    private string _pricePages = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    public override string Title => "Цена от";

    public override double Width => 560;

    public static IReadOnlyList<SourceChoice> Sources => TradeEditorViewModel.SourceChoices;

    public bool IsBullion => Source.Value == PriceSource.BullionBuyback;

    public bool NeedsSymbol => Source.Value is PriceSource.Yahoo or PriceSource.TwelveData;

    public string Hint => Source.Value switch
    {
        PriceSource.Yahoo => "Символът както е в finance.yahoo.com, с борсата след точката: SXR8.DE (Xetra), SMH.MI (Милано), VUAA.L (Лондон). Графиката взима дневните цени оттам.",
        PriceSource.TwelveData => "За крипто: BTC/EUR. Трябва безплатен ключ от twelvedata.com в Настройки.",
        PriceSource.BullionBuyback => "Страницата на продукта в igold.bg или tavex.bg (по една на ред). Цената е колкото търговецът изкупува днес; историята се събира всеки ден, в който се отвори „Инвестиции“.",
        _ => "Без жива цена позицията се води по цената на последната сделка — и в графиката също.",
    };

    public async Task InitializeAsync(string symbol, string name)
    {
        _instrument = symbol;
        Subtitle = $"{symbol} · {name}";
        var current = await scopes.RunAsync(sp => sp.GetRequiredService<InvestmentService>().GetPriceSourceAsync(symbol, CancellationToken.None));
        Source = Sources.First(s => s.Value == current.Source);
        Symbol = current.QuoteSymbol;
        PricePages = current.PricePages ?? string.Empty;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = null;
        if (NeedsSymbol && string.IsNullOrWhiteSpace(Symbol))
        {
            Error = "Въведи символа при източника, напр. SXR8.DE.";
            return;
        }

        try
        {
            var input = new PriceSourceInput(Source.Value, NeedsSymbol ? Symbol : _instrument, IsBullion ? PricePages : null);
            await scopes.RunAsync(async sp =>
            {
                await sp.GetRequiredService<InvestmentService>().ChangePriceSourceAsync(_instrument, input, CancellationToken.None);
                return true;
            });
            Host?.Close();
            state.NotifyDataChanged();
        }
        catch (DomainException ex)
        {
            Error = ex.Message;
        }
    }
}
