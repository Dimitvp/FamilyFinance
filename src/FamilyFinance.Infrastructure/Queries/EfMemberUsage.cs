using FamilyFinance.Application.Household;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Queries;

/// <summary>
/// Counts the rows owned by a member in every table with an owner (the OwnerMemberId column every owned entity maps
/// its <see cref="Domain.Household.Ownership"/> to), so a new owned entity is covered without changing this class.
/// </summary>
internal sealed class EfMemberUsage(FinanceDbContext db) : IMemberUsage
{
    private const string OwnerColumn = "OwnerMemberId";

    public async Task<int> OwnedRecordsAsync(Guid memberId, CancellationToken cancellationToken)
    {
        var tables = db.Model.GetEntityTypes()
            .Where(t => t.GetTableName() is not null && t.GetComplexProperties().Any(c => c.ComplexType.GetProperties().Any(p => p.GetColumnName() == OwnerColumn)))
            .Select(t => t.GetTableName()!)
            .Distinct()
            .ToList();
        var total = 0;
        foreach (var table in tables)
        {
            // Table names come from the model, not from input; the id is a parameter. Guids are stored as upper-case text.
#pragma warning disable EF1002
            total += await db.Database.SqlQueryRaw<int>($"SELECT COUNT(*) AS \"Value\" FROM \"{table}\" WHERE \"{OwnerColumn}\" = {{0}}", memberId.ToString().ToUpperInvariant())
                .SingleAsync(cancellationToken).ConfigureAwait(false);
#pragma warning restore EF1002
        }

        return total;
    }
}
