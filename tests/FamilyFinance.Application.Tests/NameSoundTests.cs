using FamilyFinance.Application.Text;

namespace FamilyFinance.Application.Tests;

public sealed class NameSoundTests
{
    [Theory]
    [InlineData("Kaufland", "кауф")]
    [InlineData("Кауфланд", "kauf")]
    [InlineData("Lidl", "лидл")]
    [InlineData("Лидл", "LIDL")]
    [InlineData("Billa", "била")]
    [InlineData("Билла", "bila")]
    [InlineData("Decathlon Подуяне", "декатлон")]
    [InlineData("Аптека Sopharmacy", "софармаси")]
    [InlineData("Аптека Софармаси", "sopharmacy")]
    [InlineData("Фантастико", "fantastico")]
    [InlineData("Praktis София", "sofia")]
    [InlineData("Магазин Хемус 50", "50")]
    public void Contains_FindsTheName_InEitherAlphabet(string name, string typed) => Assert.True(NameSound.Contains(name, typed));

    [Theory]
    [InlineData("Lidl", "кауф")]
    [InlineData("Фантастико", "билла")]
    [InlineData("Гергьовче", "500г")]
    [InlineData("Lidl", "ь")]
    public void Contains_LeavesOutOtherNames(string name, string typed) => Assert.False(NameSound.Contains(name, typed));

    [Fact]
    public void ContainsAll_NeedsEveryWord_InAnyOfTheNames()
    {
        Assert.True(NameSound.ContainsAll(["кауф", "младост"], "Kaufland", "Kaufland София-Младост"));
        Assert.False(NameSound.ContainsAll(["кауф", "люлин"], "Kaufland", "Kaufland София-Младост"));
    }
}
