using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Insurance;
using FamilyFinance.Application.Queries;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;

namespace FamilyFinance.Application.Reports;

public enum BalanceSection
{
    FinancialAssets,
    PersonalAssets,
    Liabilities,
}

/// <param name="AssetId">Set for a hand-valued asset, so it can be edited.</param>
public sealed record BalanceLine(BalanceSection Section, string Group, string Name, decimal AmountEur, Guid? AssetId = null, string? Note = null);

/// <summary>A loan account: what is left and, from the last installment, roughly when it ends.</summary>
/// <param name="MonthsLeft">Remaining ÷ last installment, rounded up; ignores interest, so it is an estimate.</param>
/// <param name="InterestRate">Yearly percent, when entered on the loan account.</param>
public sealed record LoanLine(string Name, decimal Remaining, decimal? LastInstallment, DateOnly? LastPaidOn, int? MonthsLeft, DateOnly? EstimatedEnd, decimal? InterestRate = null)
{
    /// <summary>Enough to plan its payoff: an installment and a rate.</summary>
    public Debt? AsDebt => LastInstallment is { } payment && InterestRate is { } rate ? new Debt(Name, Remaining, rate, payment) : null;
}

/// <summary>
/// How much of the wealth is "quick" money (ROADMAP 7.12): cash and deposits within days, investments sold within a
/// week, and what is owed against them. Property, gold, life policies and things are kept apart.
/// </summary>
/// <param name="Cash">Current, card, cash and savings accounts, and the cash left at a broker.</param>
/// <param name="Investments">Positions at the last known price, without gold and silver.</param>
/// <param name="Debts">Loans and negative balances.</param>
public sealed record Liquidity(decimal Cash, decimal Investments, decimal Debts)
{
    public decimal LiquidNetWorth => Cash + Investments - Debts;
}

/// <summary>Стойне's „Баланс“: assets minus liabilities at a moment — the personal net worth.</summary>
public sealed record BalanceSheet(DateOnly AsOf, IReadOnlyList<BalanceLine> Lines, IReadOnlyList<LoanLine> Loans, IReadOnlyList<string> NotIncluded, Liquidity? Liquidity = null)
{
    /// <summary>What is not quick money: the rest of the assets (property, gold, policies, things).</summary>
    public decimal Illiquid => FinancialAssets + PersonalAssets - (Liquidity is { } l ? l.Cash + l.Investments : 0m);

    public decimal FinancialAssets => Total(BalanceSection.FinancialAssets);

    public decimal PersonalAssets => Total(BalanceSection.PersonalAssets);

    public decimal Liabilities => Total(BalanceSection.Liabilities);

    public decimal NetWorth => FinancialAssets + PersonalAssets - Liabilities;

    /// <summary>Share of financial assets in all assets; Стойне advises to grow it.</summary>
    public decimal? FinancialSharePercent => FinancialAssets + PersonalAssets is var all and > 0m ? decimal.Round(FinancialAssets / all * 100m, 1) : null;

    private decimal Total(BalanceSection section) => Lines.Where(l => l.Section == section).Sum(l => l.AmountEur);
}

/// <param name="Pieces">Gold and silver: how many pieces of the product on <paramref name="PricePages"/>; null = valued by hand.</param>
/// <param name="PricePages">The product's pages at the dealers, one per line.</param>
public sealed record AssetInput(string Name, AssetKind Kind, decimal Value, DateOnly ValuedOn, Guid? OwnerMemberId, string? Note, int? Pieces = null, string? PricePages = null, PropertyDetails? Property = null);

/// <summary>Builds the balance from accounts (investments at market value), life policies, hand-valued assets and loans.</summary>
public interface IBalanceSheetService
{
    Task<BalanceSheet> GetAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken);

    /// <summary>Creates the asset when <paramref name="id"/> is null, otherwise updates it.</summary>
    Task<Guid> SaveAssetAsync(Guid? id, AssetInput input, CancellationToken cancellationToken);

    Task<AssetInput> GetAssetAsync(Guid id, CancellationToken cancellationToken);

    Task DeleteAssetAsync(Guid id, CancellationToken cancellationToken);
}

/// <inheritdoc cref="IBalanceSheetService"/>
public sealed class BalanceSheetService(
    IAccountQueries accounts,
    IInsuranceService insurance,
    IPersonalAssetRepository assets,
    IReportQueries reports,
    ICurrencyRateRepository rates,
    IUnitOfWork unitOfWork,
    Currencies.BaseCurrency baseCurrency,
    Assets.AssetValuationRecorder valuationRecorder) : IBalanceSheetService
{
    public async Task<BalanceSheet> GetAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var balances = await accounts.GetBalancesAsync(filter, cancellationToken).ConfigureAwait(false);
        var policies = await insurance.GetOverviewAsync(filter, today, cancellationToken).ConfigureAwait(false);
        var owned = (await assets.ListAsync(cancellationToken).ConfigureAwait(false)).Where(a => filter.Matches(a.Owner)).ToList();
        var payments = await reports.LoanPaymentsAsync(filter, cancellationToken).ConfigureAwait(false);

        var currencies = new Currencies.CurrencyRates(baseCurrency.Value, await rates.ListAsync(cancellationToken).ConfigureAwait(false));
        var lines = new List<BalanceLine>();
        var notIncluded = new List<string>();
        decimal cash = 0m, investments = 0m, debts = 0m;
        foreach (var b in balances)
        {
            if (b.Value == 0m)
            {
                continue;
            }

            // An account in another currency counts at the rate from Settings → Валути; without a rate it is listed apart.
            var value = b.Value;
            string? note = null;
            if (!baseCurrency.Is(b.Currency))
            {
                if (currencies.ToBase(new Money(b.Value, new Currency(b.Currency))) is not { } converted)
                {
                    notIncluded.Add($"{b.Name} ({b.Value:0.00} {b.Currency}, няма курс)");
                    continue;
                }

                value = converted.Amount;
                note = $"{b.Value:0.00} {b.Currency} по курс {currencies.For(new Currency(b.Currency))!.UnitsPerBase:0.####}";
            }

            // A policy's surrender value replaces the money paid into its account: that is what it would bring today.
            if (b.Type == "InsuranceInvestment" && policies.Count > 0)
            {
                continue;
            }

            var rate = b.Value == 0m ? 1m : value / b.Value;
            if (b.IsLiability || value < 0m)
            {
                debts -= value;
            }
            else if (b.Type is "BankCurrent" or "Cash" or "Card" or "Savings" or "SavingsPot" or "Brokerage")
            {
                cash += Math.Max(0m, (b.Value - b.HoldingsValue) * rate);
                investments += (b.HoldingsValue - b.BullionValue) * rate;
            }

            if (b.IsLiability || value < 0m)
            {
                lines.Add(new BalanceLine(BalanceSection.Liabilities, b.Type == "Loan" ? "Кредити" : "Отрицателни салда", b.Name, -value, Note: note));
            }
            else if (value > 0m)
            {
                lines.Add(new BalanceLine(BalanceSection.FinancialAssets, AccountGroup(b.Type), b.Name, value, Note: note));
            }
        }

        lines.AddRange(policies.Select(p => new BalanceLine(
            BalanceSection.FinancialAssets, "Застраховки „Живот“ със спестовна част", $"{p.Insurer} {p.Number}", p.SurrenderToday.Value,
            Note: "стойност при откупуване днес")));
        foreach (var a in owned)
        {
            // Gold is valued at a Bulgarian dealer's buyback in euro; with another base currency it counts at the set rate.
            if (currencies.ToBase(a.Value) is not { } value)
            {
                notIncluded.Add($"{a.Name} ({a.Value.Amount:0.00} {a.Value.Currency}, няма курс)");
                continue;
            }

            lines.Add(new BalanceLine(
                a.IsFinancial ? BalanceSection.FinancialAssets : BalanceSection.PersonalAssets, KindGroup(a.Kind), a.Name, value.Amount, a.Id,
                $"оценка към {a.ValuedOn:dd.MM.yyyy}"));
        }

        var loans = balances.Where(b => b.Type == "Loan" && b.Value < 0m)
            .Select(b => LoanLine(b, payments.GetValueOrDefault(b.Id), today))
            .ToList();
        return new BalanceSheet(today, lines, loans, notIncluded, new Liquidity(decimal.Round(cash, 2), decimal.Round(investments, 2), decimal.Round(debts, 2)));
    }

    public async Task<Guid> SaveAssetAsync(Guid? id, AssetInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var owner = Ownership.FromNullable(input.OwnerMemberId);
        if (id is { } existingId)
        {
            var asset = await assets.GetAsync(existingId, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Asset", existingId);
            asset.Update(input.Name, input.Kind, baseCurrency.Of(input.Value), input.ValuedOn, owner, input.Note);
            asset.TrackBuyback(input.Kind == AssetKind.Gold ? input.Pieces : null, PricePages.Parse(input.PricePages));
            asset.DescribeProperty(asset.IsProperty ? input.Property : null);
            await valuationRecorder.RecordAsync(asset, cancellationToken).ConfigureAwait(false);
            await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return existingId;
        }

        var created = new PersonalAsset(Guid.NewGuid(), input.Name, input.Kind, baseCurrency.Of(input.Value), input.ValuedOn, owner, input.Note);
        created.TrackBuyback(input.Kind == AssetKind.Gold ? input.Pieces : null, PricePages.Parse(input.PricePages));
        created.DescribeProperty(created.IsProperty ? input.Property : null);
        assets.Add(created);
        await valuationRecorder.RecordAsync(created, cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return created.Id;
    }

    public async Task<AssetInput> GetAssetAsync(Guid id, CancellationToken cancellationToken)
    {
        var a = await assets.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Asset", id);
        return new AssetInput(a.Name, a.Kind, a.Value.Amount, a.ValuedOn, a.Owner.MemberId, a.Note, a.Pieces, string.Join(Environment.NewLine, a.PricePages), a.Property);
    }

    public async Task DeleteAssetAsync(Guid id, CancellationToken cancellationToken)
    {
        var a = await assets.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Asset", id);
        assets.Remove(a);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static LoanLine LoanLine(AccountBalance loan, LoanPayment? last, DateOnly today)
    {
        var remaining = -loan.Value;
        int? months = last is { Amount: > 0m } p ? (int)Math.Ceiling(remaining / p.Amount) : null;
        var from = last?.PaidOn ?? today;
        return new LoanLine(loan.Name, remaining, last?.Amount, last?.PaidOn, months, months is { } m ? from.AddMonths(m) : null, loan.InterestRate);
    }

    private static string AccountGroup(string type) => type switch
    {
        "Cash" or "BankCurrent" or "Card" or "Voucher" => "Пари в брой и по сметки",
        "Savings" or "SavingsPot" => "Спестявания и депозити",
        "Brokerage" => "Инвестиции (по пазарна цена)",
        "InsuranceInvestment" => "Застраховки „Живот“ със спестовна част",
        _ => "Други сметки",
    };

    private static string KindGroup(AssetKind kind) => kind switch
    {
        AssetKind.Home => "Жилище",
        AssetKind.Car => "Автомобил",
        AssetKind.Household => "Обзавеждане, техника, вещи",
        AssetKind.Gold => "Злато и благородни метали",
        AssetKind.RealEstate => "Имоти под наем",
        AssetKind.Business => "Дял от бизнес",
        AssetKind.OtherFinancial => "Други финансови активи",
        _ => "Други лични активи",
    };
}

/// <summary>The latest transfer into a loan account.</summary>
public sealed record LoanPayment(DateOnly PaidOn, decimal Amount);
