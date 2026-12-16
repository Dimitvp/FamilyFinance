using FamilyFinance.Application.Shopping;
using FamilyFinance.Ui.Services;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests;

/// <summary>How the shopping list is ordered and cut into the parts of the shop.</summary>
public sealed class ShoppingListLayoutTests
{
    private static readonly ShoppingGroupView Fruit = new(Guid.NewGuid(), "Плодове");
    private static readonly ShoppingGroupView Bread = new(Guid.NewGuid(), "Хлебни");
    private static readonly DateTimeOffset Monday = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ThingsToBuy_ComeBeforeTakenOnes_InTheOrderAdded()
    {
        var rows = Rows([], ("Ябълки", Fruit, 0, true), ("Банани", Fruit, 1, false), ("Домати", Fruit, 2, false));

        var ordered = ShoppingListLayout.Order(rows, byName: false);

        Assert.Equal(["Банани", "Домати", "Ябълки"], ordered.Select(r => r.Text));
    }

    [Fact]
    public void ByName_SortsAlphabetically_StillTakenLast()
    {
        var rows = Rows([], ("Домати", null, 0, false), ("Ябълки", null, 1, true), ("Банани", null, 2, false));

        var ordered = ShoppingListLayout.Order(rows, byName: true);

        Assert.Equal(["Банани", "Домати", "Ябълки"], ordered.Select(r => r.Text));
    }

    [Fact]
    public void WithoutGroups_EverythingIsInOnePlainOpenSection()
    {
        var rows = Rows([], ("Хляб", null, 0, false), ("Мляко", null, 1, false));

        var section = Assert.Single(ShoppingListLayout.Sections(rows, [], new FakeStore()));

        Assert.False(section.HasTitle);
        Assert.True(section.IsOpen);
        Assert.Equal(2, section.Items.Count);
    }

    [Fact]
    public void WithoutGroups_AnEmptyList_HasNoSections()
    {
        Assert.Empty(ShoppingListLayout.Sections([], [], new FakeStore()));
    }

    [Fact]
    public void Groups_FollowTheShopsOrder_EmptyOnesLeftOut_AndTheRestLastAsOther()
    {
        var dairy = new ShoppingGroupView(Guid.NewGuid(), "Млечни");
        var gone = new ShoppingGroupView(Guid.NewGuid(), "Изтрита");
        IReadOnlyList<ShoppingGroupView> groups = [Fruit, dairy, Bread];
        var rows = Rows(groups, ("Хляб", Bread, 0, false), ("Сапун", null, 1, false), ("Банани", Fruit, 2, false), ("Пипер", gone, 3, false));

        var sections = ShoppingListLayout.Sections(rows, groups, new FakeStore()).ToList();

        Assert.Equal(["Плодове", "Хлебни", ShoppingListLayout.OtherTitle], sections.Select(s => s.Title));
        Assert.Equal(["Сапун", "Пипер"], sections[2].Items.Select(i => i.Text));
    }

    [Fact]
    public void AGroupClosedOnThisDevice_IsShownClosed()
    {
        IReadOnlyList<ShoppingGroupView> groups = [Fruit, Bread];
        var rows = Rows(groups, ("Банани", Fruit, 0, false), ("Хляб", Bread, 1, false), ("Сапун", null, 2, false));
        var store = new FakeStore();
        store.SaveShoppingGroupClosed(Fruit.Id.ToString("N"), closed: true);
        store.SaveShoppingGroupClosed(ShoppingSection.OtherKey, closed: true);

        var sections = ShoppingListLayout.Sections(rows, groups, store).ToList();

        Assert.Equal([false, true, false], sections.Select(s => s.IsOpen));
    }

    [Fact]
    public void ClosingASection_IsRemembered()
    {
        IReadOnlyList<ShoppingGroupView> groups = [Fruit];
        var store = new FakeStore();
        var section = ShoppingListLayout.Sections(Rows(groups, ("Банани", Fruit, 0, false)), groups, store).Single();

        section.ToggleCommand.Execute(null);

        Assert.Contains(Fruit.Id.ToString("N"), store.ShoppingClosedGroups);
    }

    private static List<ShoppingItemRow> Rows(IReadOnlyList<ShoppingGroupView> groups, params (string Text, ShoppingGroupView? Group, int Minute, bool Taken)[] items) =>
        [.. items.Select(i => new ShoppingItemRow(
            new ShoppingItemView(Guid.NewGuid(), i.Text, null, i.Taken, null, i.Group?.Id, Monday.AddMinutes(i.Minute)),
            _ => Task.CompletedTask, _ => Task.CompletedTask, groups, (_, _) => Task.CompletedTask))];

    private sealed class FakeStore : IShoppingListViewStore
    {
        private readonly HashSet<string> _closed = [];

        public bool ShoppingByName { get; private set; }

        public IReadOnlySet<string> ShoppingClosedGroups => _closed;

        public void SaveShoppingByName(bool byName) => ShoppingByName = byName;

        public void SaveShoppingGroupClosed(string group, bool closed)
        {
            if (closed)
            {
                _closed.Add(group);
            }
            else
            {
                _closed.Remove(group);
            }
        }
    }
}
