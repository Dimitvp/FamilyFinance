using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Merchants;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

internal sealed class EfStoreQueries(FinanceDbContext db, TimeZoneInfo timeZone) : IStoreQueries
{
    public async Task<IReadOnlyList<StoreSummary>> ListAsync(CancellationToken cancellationToken)
    {
        var merchants = await db.Merchants.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var visits = (await db.Receipts.AsNoTracking().Where(r => r.MerchantId != null)
                .Select(r => new { r.MerchantId, r.IssuedAt }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(r => r.MerchantId!.Value, r => r.IssuedAt);
        return merchants
            .Select(m => Summary(m, [.. visits[m.Id]]))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private StoreSummary Summary(Merchant merchant, IReadOnlyList<DateTimeOffset> visits) => new(
        merchant.Id,
        merchant.DisplayName,
        visits.Count,
        visits.Count == 0 ? null : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(visits.Max(), timeZone).DateTime),
        [.. merchant.Aliases.Select(a => a.Text)
            .Where(text => !string.Equals(text, merchant.DisplayName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)]);
}
