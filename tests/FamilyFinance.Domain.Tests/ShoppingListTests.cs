using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Household;
using FamilyFinance.Domain.Shopping;

namespace FamilyFinance.Domain.Tests;

public sealed class ShoppingListTests
{
    private static readonly DateTimeOffset Morning = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();

    [Fact]
    public void TakenItems_MoveBelowTheOnesStillToBuy_AndLeaveWhenCleared()
    {
        var list = new ShoppingList(Guid.NewGuid(), "Седмица", Ownership.Shared, Morning);
        var bread = list.AddItem(Guid.NewGuid(), "Хляб", null, null, Morning);
        list.AddItem(Guid.NewGuid(), "Мляко", "2", null, Morning.AddMinutes(1));

        list.MarkTaken(bread.Id, Morning.AddHours(1));

        Assert.Equal(["Мляко", "Хляб"], list.Items.Select(i => i.Text));
        Assert.Equal(1, list.ClearTaken());
        Assert.Equal(["Мляко"], list.Items.Select(i => i.Text));
    }

    [Fact]
    public void TakingTwice_KeepsTheFirstTime()
    {
        var list = new ShoppingList(Guid.NewGuid(), "Седмица", Ownership.Shared, Morning);
        var item = list.AddItem(Guid.NewGuid(), "Хляб", null, null, Morning);

        list.MarkTaken(item.Id, Morning.AddHours(1));
        list.MarkTaken(item.Id, Morning.AddHours(2));

        Assert.Equal(Morning.AddHours(1), item.TakenAt);
    }

    [Fact]
    public void APersonalList_IsSeenByItsOwnerAndInvitedMembers_UntilTheInvitationIsWithdrawn()
    {
        var list = new ShoppingList(Guid.NewGuid(), "За колата", Ownership.Of(_owner), Morning);
        Assert.True(list.IsVisibleTo(_owner));
        Assert.False(list.IsVisibleTo(_other));

        list.InviteMember(_other);
        list.InviteMember(_other);
        Assert.True(list.IsVisibleTo(_other));
        Assert.Single(list.SharedWith);

        list.WithdrawInvitation(_other);
        Assert.False(list.IsVisibleTo(_other));
    }

    [Fact]
    public void InvitationsAreOnlyForPersonalLists_AndNotForTheOwner()
    {
        Assert.Throws<DomainException>(() => new ShoppingList(Guid.NewGuid(), "Общ", Ownership.Shared, Morning).InviteMember(_other));
        Assert.Throws<DomainException>(() => new ShoppingList(Guid.NewGuid(), "Мой", Ownership.Of(_owner), Morning).InviteMember(_owner));
    }

    [Fact]
    public void AnEmptyNameOrItem_IsRejected()
    {
        Assert.Throws<DomainException>(() => new ShoppingList(Guid.NewGuid(), " ", Ownership.Shared, Morning));
        var list = new ShoppingList(Guid.NewGuid(), "Седмица", Ownership.Shared, Morning);
        Assert.Throws<DomainException>(() => list.AddItem(Guid.NewGuid(), "", null, null, Morning));
    }
}
