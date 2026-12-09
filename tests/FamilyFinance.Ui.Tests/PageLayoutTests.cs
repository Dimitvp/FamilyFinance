using Avalonia.Headless.XUnit;

namespace FamilyFinance.Ui.Tests;

/// <summary>Every page, on a phone and on a computer: nothing cut off, nothing off the screen.</summary>
public sealed class PageLayoutTests
{
    public static TheoryData<string, bool> Pages()
    {
        var data = new TheoryData<string, bool>();
        foreach (var page in PageTitles)
        {
            data.Add(page, true);
            data.Add(page, false);
        }

        return data;
    }

    private static readonly string[] PageTitles =
    [
        "Транзакции", "Сметки", "Статистика", "Отчети", "Данъци", "Месечен преглед", "Заплата", "Категории",
        "Бележки", "Цени", "Списък за пазар", "Пазаруване", "Цели", "Копчинки", "Инвестиции", "Инвестиционна торта",
        "Дивиденти", "Имоти", "Пенсия", "Застраховки", "Калкулатори", "Настройки",
    ];

    [AvaloniaTheory]
    [MemberData(nameof(Pages))]
    public async Task APage_FitsTheScreen(string page, bool onPhone)
    {
        await using var app = await AppUnderTest.StartAsync(onPhone ? AppUnderTest.Phone : AppUnderTest.Computer);
        await app.OpenPageAsync(page);
        app.Snap($"{(onPhone ? "phone" : "computer")}-{page}");

        Assert.Empty(Layout.Problems(app.Window));
    }
}
