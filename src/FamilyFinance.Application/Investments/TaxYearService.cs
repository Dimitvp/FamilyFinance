using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Assets;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Application.Investments;

/// <param name="IsExempt">Sold on an EU/EEA regulated market (by the price symbol), so not taxed.</param>
/// <param name="ResultInBase">Null when the currency has no rate in the app.</param>
public sealed record SaleRow(
    DateOnly SoldOn,
    string Symbol,
    string Account,
    string Currency,
    decimal Quantity,
    decimal SalePrice,
    decimal AcquisitionPrice,
    decimal Result,
    bool IsExempt,
    decimal? ResultInBase);

public sealed record RentRow(string Property, decimal Rent, decimal Tax);

/// <summary>Interest received in a category marked „Лихви“.</summary>
public sealed record InterestRow(string Category, decimal Amount);

/// <summary>A year's income for the annual return (Приложение 5 for sales, 8 for foreign dividends, rent).</summary>
/// <param name="Years">Years with sales or dividends, newest first; the current year always.</param>
/// <param name="ExemptResult">Result of the sales on EU/EEA regulated markets (declared, not taxed).</param>
/// <param name="Taxable">The other sales and their tax.</param>
/// <param name="WithoutRate">Currencies with no rate: their sales are listed but not in the totals.</param>
public sealed record TaxYearView(
    int Year,
    IReadOnlyList<int> Years,
    IReadOnlyList<SaleRow> Sales,
    decimal ExemptResult,
    SalesTaxResult Taxable,
    DividendYearView Dividends,
    IReadOnlyList<RentRow> Rents,
    IReadOnlyList<string> WithoutRate,
    IReadOnlyList<InterestRow>? Interest = null)
{
    public decimal InterestTotal => Interest?.Sum(i => i.Amount) ?? 0m;

    /// <summary>The annual return and the tax are due by 30 April of the next year (чл. 53 ЗДДФЛ).</summary>
    public DateOnly Deadline => new(Year + 1, 4, 30);

    public decimal RentTax => Rents.Sum(r => r.Tax);

    /// <summary>Sales tax, the dividend tax still due here and the rent tax, together.</summary>
    public decimal TotalTax => Taxable.Tax + Dividends.DueInBase + RentTax;
}

/// <summary>Gathers the year's taxable investment and rent income (ROADMAP 7.1) — an estimate, not tax advice.</summary>
public sealed class TaxYearService(
    IHoldingRepository holdings,
    IInstrumentRepository instruments,
    IAccountRepository accounts,
    IPersonalAssetRepository assets,
    IReportQueries reports,
    ICurrencyRateRepository rates,
    BaseCurrency baseCurrency,
    IDividendService dividends,
    ILookupQueries lookups)
{
    public async Task<TaxYearView> GetAsync(int year, OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var currencies = new CurrencyRates(baseCurrency.Value, await rates.ListAsync(cancellationToken).ConfigureAwait(false));
        var byAccount = (await accounts.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Id);
        var byInstrument = (await instruments.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(i => i.Id);

        var allSales = (await holdings.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(h => byAccount.TryGetValue(h.AccountId, out var account) && filter.Matches(account.Owner) && byInstrument.ContainsKey(h.InstrumentId))
            .SelectMany(h =>
            {
                var instrument = byInstrument[h.InstrumentId];
                return h.Sales().Select(s => (Sale: s, Instrument: instrument, Account: byAccount[h.AccountId].Name));
            })
            .ToList();
        var rows = allSales
            .Where(x => x.Sale.SoldAt.Year == year)
            .OrderBy(x => x.Sale.SoldAt)
            .Select(x => new SaleRow(
                DateOnly.FromDateTime(x.Sale.SoldAt.Date), x.Instrument.QuoteSymbol, x.Account, x.Instrument.Currency.Code, x.Sale.Quantity,
                x.Sale.SalePrice, x.Sale.AcquisitionPrice, x.Sale.Result, x.Instrument.IsOnEuRegulatedMarket,
                currencies.ToBase(new Money(x.Sale.Result, x.Instrument.Currency))?.Amount))
            .ToList();

        var dividendYear = await dividends.ListAsync(year, filter, cancellationToken).ConfigureAwait(false);
        var years = allSales.Select(x => x.Sale.SoldAt.Year).Concat(dividendYear.Years).Append(year).Distinct().OrderDescending().ToList();
        return new TaxYearView(
            year,
            years,
            rows,
            rows.Where(r => r.IsExempt).Sum(r => r.ResultInBase ?? 0m),
            SalesTax.For(rows.Where(r => !r.IsExempt && r.ResultInBase is not null).Select(r => r.ResultInBase!.Value)),
            dividendYear,
            await RentsAsync(year, filter, cancellationToken).ConfigureAwait(false),
            [.. rows.Where(r => r.ResultInBase is null).Select(r => r.Currency).Distinct()],
            await InterestAsync(year, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The year's income in the categories whose budget row is „Лихви“ (the whole household).</summary>
    private async Task<IReadOnlyList<InterestRow>> InterestAsync(int year, CancellationToken cancellationToken)
    {
        var categories = (await lookups.CategoriesAsync(cancellationToken).ConfigureAwait(false))
            .Where(c => c.Kind == Domain.Transactions.CategoryKind.Income && c.BudgetGroup == Domain.Transactions.BudgetGroup.Interest)
            .ToList();
        if (categories.Count == 0)
        {
            return [];
        }

        var totals = await reports.CategoryTotalsAsync(new DateOnly(year, 1, 1), 12, cancellationToken).ConfigureAwait(false);
        return [.. categories
            .Select(c => new InterestRow(c.Name, totals.GetValueOrDefault(c.Id)))
            .Where(r => r.Amount != 0m)
            .OrderByDescending(r => r.Amount)];
    }

    private async Task<IReadOnlyList<RentRow>> RentsAsync(int year, OwnerFilter filter, CancellationToken cancellationToken)
    {
        var lets = (await assets.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(a => a.IsProperty && a.Property?.RentCategoryId is not null && filter.Matches(a.Owner))
            .ToList();
        if (lets.Count == 0)
        {
            return [];
        }

        var totals = await reports.CategoryTotalsAsync(new DateOnly(year, 1, 1), 12, cancellationToken).ConfigureAwait(false);
        return [.. lets
            .Select(a => (a.Name, Rent: totals.GetValueOrDefault(a.Property!.RentCategoryId!.Value)))
            .Where(r => r.Rent > 0m)
            .Select(r => new RentRow(r.Name, r.Rent, RentTax.On(r.Rent)))];
    }
}
