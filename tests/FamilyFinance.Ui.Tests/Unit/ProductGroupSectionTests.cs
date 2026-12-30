using FamilyFinance.Application.Receipts;
using FamilyFinance.Ui.ViewModels.Pages;

namespace FamilyFinance.Ui.Tests.Unit;

/// <summary>Product groups under their letters: what goes where, and which letters are open.</summary>
public sealed class ProductGroupSectionTests
{
    private static readonly IReadOnlySet<string> NoneOpen = new HashSet<string>();

    [Fact]
    public void ByLetter_PutsOtherFirstWithNoLetter_ThenTheLettersInOrder()
    {
        var sections = ProductGroupSection.ByLetter(Rows("друго", "алкохол", "Аптека", "бира", "дете"), NoneOpen).ToList();

        Assert.Equal([null, "А", "Б", "Д"], sections.Select(s => s.Letter));
        Assert.Equal(["алкохол", "Аптека"], sections[1].Groups.Select(g => g.Name));
        Assert.Equal(["дете"], sections[3].Groups.Select(g => g.Name));
        Assert.Equal(["2 групи", "1 група"], sections.Skip(1).Take(2).Select(s => s.Count));
    }

    [Fact]
    public void ByLetter_OpensOnlyOtherAndTheGivenLetters()
    {
        var sections = ProductGroupSection.ByLetter(Rows("друго", "алкохол", "бира"), new HashSet<string> { "Б" });

        Assert.Equal([true, false, true], sections.Select(s => s.IsOpen));
    }

    [Theory]
    [InlineData("„био“ храни", "Б")]
    [InlineData("pet shop", "P")]
    [InlineData("3D печат", ProductGroupSection.NoLetter)]
    [InlineData("***", ProductGroupSection.NoLetter)]
    public void ByLetter_UsesTheFirstLetterOfTheName(string name, string letter) =>
        Assert.Equal(letter, Assert.Single(ProductGroupSection.ByLetter(Rows(name), NoneOpen)).Letter);

    [Fact]
    public void Toggle_OpensAndCloses()
    {
        var section = ProductGroupSection.ByLetter(Rows("бира"), NoneOpen).Single();

        section.ToggleCommand.Execute(null);
        Assert.True(section.IsOpen);

        section.ToggleCommand.Execute(null);
        Assert.False(section.IsOpen);
    }

    private static List<ProductGroupRow> Rows(params string[] names) =>
        [.. names.Select(name => new ProductGroupRow(new ProductGroupInfo(name, 1, null), [BudgetChoice.Own], _ => { }, (_, _) => Task.CompletedTask))];
}
