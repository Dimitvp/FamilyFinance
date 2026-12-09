using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyFinance.Infrastructure.Persistence;

/// <summary>
/// Builds EF's model of the database on a background thread while the app is still starting. Building it takes one to
/// two seconds on a phone; EF keeps it for every later context set up the same way, so the first real one finds it
/// ready. It uses an in-memory database and the same registrations as the app, and touches no file.
/// </summary>
public static class DatabaseWarmUp
{
    public static Task StartAsync() => Task.Run(() =>
    {
        var services = new ServiceCollection();
        services.AddFamilyFinanceInfrastructure(DatabaseProvider.Sqlite, "Data Source=:memory:", Path.GetTempPath());
        services.AddFamilyFinanceSync(new Uri("https://localhost"), identityFile: null);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<FinanceDbContext>().Model;
    });
}
