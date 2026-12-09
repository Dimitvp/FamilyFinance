using FamilyFinance.Application.Household;
using FamilyFinance.Domain.Accounts;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Infrastructure.Persistence;
using FamilyFinance.Infrastructure.Queries;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>Members are added and renamed by the user; nobody's name is in the code.</summary>
public sealed class MemberServiceTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private FinanceDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private MemberService Service() => new(new MemberRepository(_db), new EfMemberUsage(_db), _db);

    [Fact]
    public async Task Add_Rename_AndOnlyOneSelf()
    {
        var me = await Service().AddAsync(new MemberInput("Иван", MemberRole.Self), default);
        var spouse = await Service().AddAsync(new MemberInput(" Мария ", MemberRole.Spouse), default);

        await Assert.ThrowsAsync<DomainException>(() => Service().AddAsync(new MemberInput("Петър", MemberRole.Self), default));
        await Assert.ThrowsAsync<DomainException>(() => Service().AddAsync(new MemberInput("мария", MemberRole.Child), default));
        await Assert.ThrowsAsync<DomainException>(() => Service().UpdateAsync(me, new MemberInput("Иван", MemberRole.Spouse), default));

        await Service().UpdateAsync(spouse, new MemberInput("Мария Иванова", MemberRole.Spouse), default);
        Assert.Equal(["Иван", "Мария Иванова"], (await _db.Members.AsNoTracking().OrderBy(m => m.Name).ToListAsync()).Select(m => m.Name));
    }

    [Fact]
    public async Task Delete_OnlyWhenTheMemberOwnsNothing()
    {
        var child = await Service().AddAsync(new MemberInput("Ани", MemberRole.Child), default);
        var other = await Service().AddAsync(new MemberInput("Бори", MemberRole.Child), default);
        _db.Accounts.Add(new Account(Guid.NewGuid(), "Касичка", AccountType.SavingsPot, Currency.Eur, Ownership.Of(child), Money.Eur(10m)));
        await _db.SaveChangesAsync();

        Assert.Equal(1, await new EfMemberUsage(_db).OwnedRecordsAsync(child, default));
        await Assert.ThrowsAsync<DomainException>(() => Service().DeleteAsync(child, default));

        await Service().DeleteAsync(other, default);
        Assert.Single(_db.Members);
    }
}
