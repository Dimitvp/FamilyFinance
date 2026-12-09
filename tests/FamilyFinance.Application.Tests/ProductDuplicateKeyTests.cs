using FamilyFinance.Application.Receipts;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Tests;

public sealed class ProductDuplicateKeyTests
{
    private static string Key(string name) => ProductDuplicateService.Key(Product.ForLine(Guid.NewGuid(), name, "храна", QuantityUnit.Piece));

    [Theory]
    [InlineData("Хляб Симид Добруджа 830 г", "Хляб Добруджа Симид 830 г")]
    [InlineData("Фреш портокал 500 мл", "Фреш портокал 0.5 л")]
    [InlineData("Кока-Кола 0.5 л", "Coca-Cola 500 мл")]
    [InlineData("Вафли Ная класик 28 бр.", "Вафли Ная класик 28 бр")]
    [InlineData("Пресен лук", "лук ПРЕСЕН")]
    public void Key_IsTheSame_ForTheSameProductWrittenDifferently(string a, string b) => Assert.Equal(Key(a), Key(b));

    [Theory]
    [InlineData("Кисело мляко Верея 4.5%", "Кисело мляко Верея 2.9%")]
    [InlineData("Яйца L 6 бр", "Яйца L 10 бр")]
    [InlineData("Изворна вода Девин 0.5 л", "Изворна вода Девин 1.5 л")]
    [InlineData("Торбичка", "Торбичка M")]
    [InlineData("Бира Шьофенхофер", "Бира Шьофенхофер грейпфрут")]
    public void Key_Differs_ForDifferentProducts(string a, string b) => Assert.NotEqual(Key(a), Key(b));
}
