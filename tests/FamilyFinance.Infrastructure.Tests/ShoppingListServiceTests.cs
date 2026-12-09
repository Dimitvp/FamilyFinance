using FamilyFinance.Application.Queries;
using FamilyFinance.Application.Shopping;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Receipts;
using FamilyFinance.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FamilyFinance.Infrastructure.Tests;

public sealed class ShoppingListServiceTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Guid _ivan = Guid.NewGuid();
    private readonly Guid _maria = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        await using var db = Context();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task AnItemNamedLikeAKnownProduct_IsLinkedToIt_AndSurvivesASave()
    {
        var milk = Product.ForLine(Guid.NewGuid(), "Прясно мляко 3% 1 л", "Млечни", QuantityUnit.Piece);
        milk.AddAlias("ПРЯСНО МЛЯКО 3% 1Л");
        await using (var db = Context())
        {
            db.Products.Add(milk);
            await db.SaveChangesAsync();
        }

        var listId = await Run(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        await Run(s => s.AddItemAsync(listId, "прясно мляко 3% 1л", "2", default));
        await Run(s => s.AddItemAsync(listId, "Нещо ново", null, default));

        var list = (await Run(s => s.ListAsync(OwnerFilter.Everyone, default))).Single();
        Assert.Equal([("прясно мляко 3% 1л", "2", (Guid?)milk.Id), ("Нещо ново", null, null)], list.Items.Select(i => (i.Text, i.Quantity, i.ProductId)));
    }

    [Fact]
    public async Task AThingPutInAGroup_GoesThereAgain_WhenAddedLater()
    {
        var dairy = await Groups(g => g.AddAsync("Млечни", default));
        var listId = await Run(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        var milk = await Run(s => s.AddItemAsync(listId, "Прясно мляко", null, default));
        Assert.Null(Item(await Run(s => s.ListAsync(OwnerFilter.Everyone, default)), milk).GroupId); // not needed to add

        await Run(s => s.SetGroupAsync(listId, milk, dairy, default));
        await Run(s => s.SetTakenAsync(listId, milk, true, default));
        await Run(s => s.ClearTakenAsync(listId, default));
        var again = await Run(s => s.AddItemAsync(listId, "  прясно   МЛЯКО ", "2", default));

        Assert.Equal(dairy, Item(await Run(s => s.ListAsync(OwnerFilter.Everyone, default)), again).GroupId);
    }

    [Fact]
    public async Task APersonalListsThings_AreNotRemembered_SoTheirNamesStayWithTheOwner()
    {
        var other = await Groups(g => g.AddAsync("Други неща", default));
        var mine = await Run(s => s.CreateAsync("Лично", Ownership.Of(_ivan), default));
        var gift = await Run(s => s.AddItemAsync(mine, "Подарък", null, default));
        await Run(s => s.SetGroupAsync(mine, gift, other, default));

        var shared = await Run(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        var again = await Run(s => s.AddItemAsync(shared, "Подарък", null, default));

        var lists = await Run(s => s.ListAsync(OwnerFilter.Everyone, default));
        Assert.Equal(other, Item(lists, gift).GroupId);
        Assert.Null(Item(lists, again).GroupId);
    }

    [Fact]
    public async Task Groups_AreOrderedRenamedAndRemoved_AndTheirItemsStayOnTheList()
    {
        Assert.Equal(6, await Groups(g => g.AddUsualAsync(default)));
        Assert.Equal(0, await Groups(g => g.AddUsualAsync(default)));
        var bread = (await Groups(g => g.ListAsync(default)))[1];
        await Groups(async g => { await g.MoveAsync(bread.Id, -1, default); return 0; });
        await Groups(async g => { await g.RenameAsync(bread.Id, "Хляб и закуски", default); return 0; });
        await Assert.ThrowsAsync<FamilyFinance.Domain.Common.DomainException>(() => Groups(async g => { await g.RenameAsync(bread.Id, "млечни", default); return 0; }));
        Assert.Equal(["Хляб и закуски", "Плодове и зеленчуци"], (await Groups(g => g.ListAsync(default))).Take(2).Select(g => g.Name));

        var listId = await Run(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        var loaf = await Run(s => s.AddItemAsync(listId, "Хляб", null, default));
        await Run(s => s.SetGroupAsync(listId, loaf, bread.Id, default));
        await Groups(async g => { await g.DeleteAsync(bread.Id, default); return 0; });

        Assert.Null(Item(await Run(s => s.ListAsync(OwnerFilter.Everyone, default)), loaf).GroupId);
        var again = await Run(s => s.AddItemAsync(listId, "Хляб", null, default));
        Assert.Null(Item(await Run(s => s.ListAsync(OwnerFilter.Everyone, default)), again).GroupId);
        Assert.Equal(5, (await Groups(g => g.ListAsync(default))).Count);
    }

    [Fact]
    public async Task TakingAndClearing_GoThroughTheDatabase()
    {
        var listId = await Run(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        var bread = await Run(s => s.AddItemAsync(listId, "Хляб", null, default));
        await Run(s => s.AddItemAsync(listId, "Яйца", "10", default));

        await Run(s => s.SetTakenAsync(listId, bread, true, default));
        Assert.Equal(1, (await Run(s => s.ListAsync(OwnerFilter.Everyone, default))).Single().ToBuy);

        await Run(s => s.ClearTakenAsync(listId, default));
        Assert.Equal(["Яйца"], (await Run(s => s.ListAsync(OwnerFilter.Everyone, default))).Single().Items.Select(i => i.Text));
    }

    [Fact]
    public async Task EachMemberSees_TheSharedLists_TheirOwn_AndTheOnesTheyAreInvitedTo()
    {
        await Run(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        var tools = await Run(s => s.CreateAsync("Материали", Ownership.Of(_ivan), default));
        await Run(s => s.CreateAsync("Подаръци", Ownership.Of(_maria), default));

        Assert.Equal(["Седмица", "Подаръци"], await Names(OwnerFilter.Of(_maria)));
        await Run(s => s.SetInvitedAsync(tools, _maria, true, default));
        Assert.Equal(["Седмица", "Материали", "Подаръци"], await Names(OwnerFilter.Of(_maria)));
        Assert.Equal(["Седмица"], await Names(OwnerFilter.Shared));

        await Run(s => s.SetInvitedAsync(tools, _maria, false, default));
        Assert.Equal(["Седмица", "Подаръци"], await Names(OwnerFilter.Of(_maria)));
    }

    [Fact]
    public async Task DeletingAList_DeletesItsItems()
    {
        var listId = await Run(s => s.CreateAsync("Седмица", Ownership.Shared, default));
        await Run(s => s.AddItemAsync(listId, "Хляб", null, default));

        await Run(s => s.DeleteAsync(listId, default));

        await using var db = Context();
        Assert.Equal(0, await db.Set<Domain.Shopping.ShoppingItem>().CountAsync());
    }

    private async Task<List<string>> Names(OwnerFilter filter) =>
        [.. (await Run(s => s.ListAsync(filter, default))).Select(l => l.Name)];

    private async Task<T> Run<T>(Func<ShoppingListService, Task<T>> work)
    {
        await using var db = Context();
        return await work(new ShoppingListService(new ShoppingListRepository(db), new ProductRepository(db), new ShoppingGroupRepository(db), db, TimeProvider.System));
    }

    private async Task Run(Func<ShoppingListService, Task> work) => await Run(async s => { await work(s); return 0; });

    private static ShoppingItemView Item(IEnumerable<ShoppingListView> lists, Guid id) => lists.SelectMany(l => l.Items).Single(i => i.Id == id);

    private async Task<T> Groups<T>(Func<ShoppingGroupService, Task<T>> work)
    {
        await using var db = Context();
        return await work(new ShoppingGroupService(new ShoppingGroupRepository(db), new ShoppingListRepository(db), db));
    }

    private FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlite(_connection).Options);
}
