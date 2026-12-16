using FamilyFinance.Application.Receipts;

namespace FamilyFinance.Application.Tests.Reports;

public sealed class GroupSuggesterTests
{
    [Fact]
    public void SameFirstWord_AsGroupedProducts_SuggestsTheirGroup()
    {
        var known = new[] { ("Бира Загорка 0.5 л", "бира"), ("Бира Шумен 0.5 л", "бира"), ("Хляб Добруджа", "хляб") };

        Assert.Equal("бира", GroupSuggester.Suggest("БИРА Апостол кен", known, []));
    }

    [Fact]
    public void TwoGroupsAsCommon_IsNotSafe()
    {
        var known = new[] { ("Сок портокал", "напитки"), ("Сок за готвене", "подправки") };

        Assert.Null(GroupSuggester.Suggest("Сок ябълка", known, []));
    }

    [Fact]
    public void AGroupNamedLikeTheWord_IsSuggested_AndNothingElseIsGuessed()
    {
        Assert.Equal("банани", GroupSuggester.Suggest("Банан Еквадор", [], ["банани", "ябълки"]));
        Assert.Null(GroupSuggester.Suggest("Препарат за съдове", [], ["банани", "ябълки"]));
    }
}
