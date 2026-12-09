using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FamilyFinance.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef migrations add</c>; migrations target the local SQLite database.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<FinanceDbContext>
{
    public FinanceDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite("Data Source=design.db").Options);
}
