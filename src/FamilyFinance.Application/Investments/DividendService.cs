using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Export;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Investments;

namespace FamilyFinance.Application.Investments;

/// <param name="Currency">Empty for the account's currency.</param>
public sealed record DividendInput(Guid AccountId, string Symbol, string? Isin, DateOnly PaidOn, decimal Gross, decimal WithheldAbroad, string? Currency = null, string? Note = null);

/// <summary>A dividend in its own currency, with its tax and the base-currency amounts.</summary>
public sealed record DividendRow(
    Guid Id,
    string Account,
    string Symbol,
    string? Isin,
    string? Country,
    DateOnly PaidOn,
    string Currency,
    decimal Gross,
    decimal WithheldAbroad,
    DividendTaxLine Tax,
    decimal? GrossInBase,
    decimal? NetInBase,
    decimal? DueInBase,
    string? Note);

public sealed record DividendSymbolTotal(string Symbol, int Payments, decimal GrossInBase, decimal NetInBase);

/// <param name="Years">Years that have dividends, newest first (the current year always included).</param>
/// <param name="ConvertedAtTodaysRate">Some dividends are in another currency and were converted at the app's rate,
/// not the official one of their payment day - the tax return needs the latter.</param>
/// <param name="WithoutRate">Currencies with no rate in the app: their dividends are listed but left out of the totals.</param>
public sealed record DividendYearView(
    int Year,
    IReadOnlyList<int> Years,
    IReadOnlyList<DividendRow> Rows,
    IReadOnlyList<DividendSymbolTotal> BySymbol,
    decimal GrossInBase,
    decimal WithheldInBase,
    decimal NetInBase,
    decimal DueInBase,
    bool ConvertedAtTodaysRate,
    IReadOnlyList<string> WithoutRate);

public sealed record DividendImportResult(int Added, int AlreadyThere);

/// <summary>Dividends by year: what came in, what was kept abroad and the Bulgarian tax still to pay (ROADMAP 7.1, 7.15).</summary>
public interface IDividendService
{
    Task<DividendYearView> ListAsync(int year, OwnerFilter filter, CancellationToken cancellationToken);

    Task<Guid> AddAsync(DividendInput input, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);

    Task<DividendImportResult> ImportAsync(IReadOnlyList<BrokerDividend> paid, Func<string, Guid?> accountFor, CancellationToken cancellationToken);

    Task<int> ExportAsync(int year, OwnerFilter filter, ExportFormat format, Stream destination, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IDividendService"/>
public sealed class DividendService(
    IDividendRepository dividends,
    IAccountRepository accounts,
    ICurrencyRateRepository rates,
    BaseCurrency baseCurrency,
    IEnumerable<ITableWriter> writers,
    IUnitOfWork unitOfWork) : IDividendService
{
    public static readonly IReadOnlyList<string> Columns =
        ["Дата", "Символ", "ISIN", "Държава (по ISIN)", "Сметка", "Валута", "Бруто", "Удържан в чужбина", "Данък 5 %", "Приспада се", "Дължим в БГ", "Бруто в основна валута", "Дължим в основна валута", "Бележка"];

    public async Task<DividendYearView> ListAsync(int year, OwnerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var currencies = new CurrencyRates(baseCurrency.Value, await rates.ListAsync(cancellationToken).ConfigureAwait(false));
        var byId = (await accounts.ListAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(a => a.Id);
        var visible = (await dividends.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(d => byId.TryGetValue(d.AccountId, out var account) && filter.Matches(account.Owner))
            .ToList();
        decimal? InBase(decimal amount, Currency currency) => currencies.ToBase(new Money(amount, currency))?.Amount;

        var rows = visible
            .Where(d => d.PaidOn.Year == year)
            .OrderBy(d => d.PaidOn)
            .ThenBy(d => d.Symbol, StringComparer.Ordinal)
            .Select(d =>
            {
                var tax = DividendTax.For(d.Gross.Amount, d.WithheldAbroad.Amount);
                return new DividendRow(
                    d.Id, byId[d.AccountId].Name, d.Symbol, d.Isin, d.IsinCountry, d.PaidOn, d.Gross.Currency.Code, d.Gross.Amount, d.WithheldAbroad.Amount, tax,
                    InBase(d.Gross.Amount, d.Gross.Currency), InBase(d.Net.Amount, d.Gross.Currency), InBase(tax.DueInBulgaria, d.Gross.Currency), d.Note);
            })
            .ToList();
        var years = visible.Select(d => d.PaidOn.Year).Append(year).Distinct().OrderDescending().ToList();
        var bySymbol = rows.GroupBy(r => r.Symbol)
            .Select(g => new DividendSymbolTotal(g.Key, g.Count(), g.Sum(r => r.GrossInBase ?? 0m), g.Sum(r => r.NetInBase ?? 0m)))
            .OrderByDescending(t => t.GrossInBase)
            .ToList();
        return new DividendYearView(
            year, years, rows, bySymbol,
            rows.Sum(r => r.GrossInBase ?? 0m), rows.Sum(r => (r.GrossInBase - r.NetInBase) ?? 0m), rows.Sum(r => r.NetInBase ?? 0m), rows.Sum(r => r.DueInBase ?? 0m),
            rows.Any(r => !baseCurrency.Is(r.Currency) && r.GrossInBase is not null),
            [.. rows.Where(r => r.GrossInBase is null).Select(r => r.Currency).Distinct()]);
    }

    public async Task<Guid> AddAsync(DividendInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var account = await accounts.GetAsync(input.AccountId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Account", input.AccountId);
        var currency = string.IsNullOrWhiteSpace(input.Currency) ? account.Currency : new Currency(input.Currency);
        var dividend = new Dividend(Guid.NewGuid(), account.Id, input.Symbol, input.Isin, input.PaidOn, new Money(input.Gross, currency), new Money(input.WithheldAbroad, currency), input.Note);
        dividends.Add(dividend);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return dividend.Id;
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        dividends.Remove(await dividends.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Dividend", id));
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Dividends from an IBKR statement; one already recorded (same account, symbol, day and amount) is skipped.</summary>
    /// <param name="accountFor">The account a symbol's dividend goes to; null skips it.</param>
    public async Task<DividendImportResult> ImportAsync(IReadOnlyList<BrokerDividend> paid, Func<string, Guid?> accountFor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paid);
        ArgumentNullException.ThrowIfNull(accountFor);
        var known = (await dividends.ListAsync(cancellationToken).ConfigureAwait(false)).ToList();
        int added = 0, skipped = 0;
        foreach (var d in paid)
        {
            if (accountFor(d.Symbol) is not { } accountId)
            {
                continue;
            }

            var gross = new Money(d.Gross, new Currency(d.Currency));
            if (known.Any(k => k.IsSameAs(accountId, d.Symbol, d.PaidOn, gross)))
            {
                skipped++;
                continue;
            }

            var dividend = new Dividend(Guid.NewGuid(), accountId, d.Symbol, d.Isin, d.PaidOn, gross, new Money(d.Withheld, gross.Currency), "IBKR");
            dividends.Add(dividend);
            known.Add(dividend);
            added++;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new DividendImportResult(added, skipped);
    }

    public string ExtensionOf(ExportFormat format) => Writer(format).Extension;

    /// <returns>How many dividends were written.</returns>
    public async Task<int> ExportAsync(int year, OwnerFilter filter, ExportFormat format, Stream destination, CancellationToken cancellationToken)
    {
        var view = await ListAsync(year, filter, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<IReadOnlyList<object?>> rows = [.. view.Rows.Select(r => (IReadOnlyList<object?>)
        [
            r.PaidOn, r.Symbol, r.Isin, r.Country, r.Account, r.Currency, r.Gross, r.WithheldAbroad,
            r.Tax.BulgarianTax, r.Tax.Credit, r.Tax.DueInBulgaria, r.GrossInBase, r.DueInBase, r.Note,
        ])];
        await Writer(format).WriteAsync(new ExportTable($"Дивиденти {year}", Columns, rows), destination, cancellationToken).ConfigureAwait(false);
        return rows.Count;
    }

    private ITableWriter Writer(ExportFormat format) => writers.First(w => w.Format == format);
}
