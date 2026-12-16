using FamilyFinance.Application.Abstractions;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Reports;
using FamilyFinance.Domain.Assets;
using FamilyFinance.Domain.Calculators;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Application.Assets;

public sealed record ValuationPoint(DateOnly ValuedOn, decimal Value);

/// <summary>A home or a property to let, with what it is worth, what is owed on it and what it brings.</summary>
/// <param name="GainPercentPerYear">The rise since purchase spread evenly over the years held; null without a purchase.</param>
/// <param name="LoanRemaining">What is still owed on the linked loan account; null without one.</param>
/// <param name="Rent">Rent of the last <see cref="PropertyService.Months"/> months (the rent category).</param>
/// <param name="Costs">The property's costs in that time (the cost category).</param>
/// <param name="Yield">Net yield and payback on today's value; null when there is no rent.</param>
/// <param name="RentTax">Estimated tax on that rent.</param>
public sealed record PropertyView(
    Guid Id,
    string Name,
    AssetKind Kind,
    Guid? OwnerMemberId,
    decimal Value,
    DateOnly ValuedOn,
    PropertyDetails Details,
    decimal? Gain,
    decimal? GainPercent,
    decimal? GainPercentPerYear,
    string? LoanName,
    decimal? LoanRemaining,
    decimal Equity,
    decimal Rent,
    decimal Costs,
    RentalYield? Yield,
    decimal RentTax,
    IReadOnlyList<ValuationPoint> History);

/// <summary>„Имоти“: each property with its value over time, what is owed on it, rent, costs and return.</summary>
public interface IPropertyService
{
    Task<IReadOnlyList<PropertyView>> ListAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken);

    Task SaveDetailsAsync(Guid assetId, PropertyDetails details, CancellationToken cancellationToken);

    /// <summary>A new market valuation: the asset takes the value, and the history keeps it.</summary>
    Task RevalueAsync(Guid assetId, decimal value, DateOnly valuedOn, CancellationToken cancellationToken);
}

/// <summary>
/// „Имоти“ (ROADMAP 7.2): the value over time, the mortgage as what is owed, the rent as income and the return as
/// „Умни пари“ counts it — net yield on today's value and years to pay back.
/// </summary>
public sealed class PropertyService(
    IPersonalAssetRepository assets,
    IAssetValuationRepository valuations,
    AssetValuationRecorder recorder,
    IAccountQueries accounts,
    IReportQueries reports,
    BaseCurrency baseCurrency,
    IUnitOfWork unitOfWork) : IPropertyService
{
    /// <summary>The rent and costs window: the last complete year of months.</summary>
    public const int Months = 12;

    public async Task<IReadOnlyList<PropertyView>> ListAsync(OwnerFilter filter, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var properties = (await assets.ListAsync(cancellationToken).ConfigureAwait(false)).Where(a => a.IsProperty && filter.Matches(a.Owner)).ToList();
        if (properties.Count == 0)
        {
            return [];
        }

        var balances = (await accounts.GetBalancesAsync(OwnerFilter.Everyone, cancellationToken).ConfigureAwait(false)).ToDictionary(b => b.Id);
        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-Months);
        var totals = await reports.CategoryTotalsAsync(from, Months, cancellationToken).ConfigureAwait(false);
        var history = (await valuations.ListAsync(cancellationToken).ConfigureAwait(false)).ToLookup(v => v.AssetId);

        return [.. properties.OrderBy(p => p.Name, StringComparer.CurrentCulture).Select(p =>
        {
            var details = p.Property ?? new PropertyDetails();
            var value = p.Value.Amount;
            decimal? gain = details.PurchasePrice is { } price ? value - price : null;
            decimal? gainPercent = details.PurchasePrice is { } paid ? decimal.Round(gain!.Value / paid * 100m, 1) : null;
            var days = details.PurchasedOn is { } bought ? today.DayNumber - bought.DayNumber : 0;
            decimal? perYear = details.PurchasePrice is { } cost && days > 0 ? decimal.Round(AnnualizedReturn.Percent(cost, gain!.Value, days), 1) : null;
            var loan = details.LoanAccountId is { } loanId && balances.TryGetValue(loanId, out var l) ? l : null;
            decimal? owed = loan is null ? null : Math.Max(0m, -loan.Value);
            var rent = details.RentCategoryId is { } rentId ? totals.GetValueOrDefault(rentId) : 0m;
            var costs = details.CostCategoryId is { } costId ? totals.GetValueOrDefault(costId) : 0m;
            var yield = rent > 0m && value > 0m ? RentalYield.Of(value, rent / Months, Math.Max(0m, costs)) : null;
            var points = history[p.Id].OrderBy(v => v.ValuedOn).Select(v => new ValuationPoint(v.ValuedOn, v.Value.Amount)).ToList();
            return new PropertyView(
                p.Id, p.Name, p.Kind, p.Owner.MemberId, value, p.ValuedOn, details, gain, gainPercent, perYear,
                loan?.Name, owed, value - (owed ?? 0m), rent, costs, yield, RentTax.On(rent), points);
        })];
    }

    public async Task SaveDetailsAsync(Guid assetId, PropertyDetails details, CancellationToken cancellationToken)
    {
        var asset = await GetAsync(assetId, cancellationToken).ConfigureAwait(false);
        asset.DescribeProperty(details);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A new market valuation: the asset takes the value, and the history keeps it.</summary>
    public async Task RevalueAsync(Guid assetId, decimal value, DateOnly valuedOn, CancellationToken cancellationToken)
    {
        var asset = await GetAsync(assetId, cancellationToken).ConfigureAwait(false);
        asset.Update(asset.Name, asset.Kind, baseCurrency.Of(value), valuedOn, asset.Owner, asset.Note);
        await recorder.RecordAsync(asset, cancellationToken).ConfigureAwait(false);
        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<PersonalAsset> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await assets.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new NotFoundException("Asset", id);
}

/// <summary>Keeps a property's valuations: each new value goes into its history, one entry a day.</summary>
public sealed class AssetValuationRecorder(IAssetValuationRepository valuations)
{
    public async Task RecordAsync(PersonalAsset asset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (!asset.IsProperty)
        {
            return;
        }

        var history = await valuations.ListAsync(cancellationToken).ConfigureAwait(false);
        var latest = history.Where(v => v.AssetId == asset.Id).MaxBy(v => v.ValuedOn);
        if (latest is not null && latest.ValuedOn == asset.ValuedOn && latest.Value == asset.Value)
        {
            return; // nothing changed
        }

        foreach (var sameDay in history.Where(v => v.AssetId == asset.Id && v.ValuedOn == asset.ValuedOn))
        {
            valuations.Remove(sameDay);
        }

        valuations.Add(new AssetValuation(Guid.NewGuid(), asset.Id, asset.ValuedOn, asset.Value));
    }
}
