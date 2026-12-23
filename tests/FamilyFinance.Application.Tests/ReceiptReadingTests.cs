using FamilyFinance.Application.Currencies;
using FamilyFinance.Application.Receipts.Reading;
using FamilyFinance.Domain.Common;
using FamilyFinance.Domain.Receipts;

namespace FamilyFinance.Application.Tests;

/// <summary>Invented answers in the shapes models give back.</summary>
public sealed class ReceiptReadingTests
{
    private const string Answer = """
        ```json
        {"store": "Магазин Ябълка", "date": "2026-11-10", "time": "18:42", "currency": "EUR", "total": 7.55,
         "lines": [
           {"name": "Мляко Верея 1 л", "quantity": 2, "unit": "pcs", "unit_price": 1.79, "total": 3.58},
           {"name": "Отстъпка", "quantity": 1, "unit": "pcs", "unit_price": null, "total": -0.50},
           {"name": "Домати", "quantity": "0,85", "unit": "kg", "unit_price": "3.49", "total": 2.97},
           {"name": "Хляб", "quantity": 1, "unit": "pcs", "total": 1.50}
         ]}
        ```
        """;

    [Fact]
    public void Parse_ReadsTheReceipt_FoldsTheDiscountIntoTheProductAbove_AndAcceptsNumbersAsText()
    {
        var draft = ReceiptDraftParser.Parse(Answer, "EUR");

        Assert.Equal("Магазин Ябълка", draft.Store);
        Assert.Equal(new DateOnly(2026, 11, 10), draft.Date);
        Assert.Equal(new TimeOnly(18, 42), draft.Time);
        Assert.Equal(7.55m, draft.Total);
        Assert.Equal(["Мляко Верея 1 л", "Домати", "Хляб"], draft.Lines.Select(l => l.Product));
        Assert.Equal(3.08m, draft.Lines[0].Total); // 3.58 − 0.50
        Assert.Equal(QuantityUnit.Kilogram, draft.Lines[1].Unit);
        Assert.Equal(0.85m, draft.Lines[1].Quantity);
        Assert.Null(draft.Lines[1].LineTotal); // 0.85 × 3.49 rounds to the printed 2.97
        Assert.Equal(1.50m, draft.Lines[2].UnitPrice); // no unit price: total ÷ quantity
        Assert.Empty(draft.Notes); // 3.08 + 2.97 + 1.50 = 7.55
    }

    [Fact]
    public void Parse_PointsOutAnotherCurrency_AndATotalThatDoesNotAddUp()
    {
        var draft = ReceiptDraftParser.Parse("""{"currency": "BGN", "total": 10, "lines": [{"name": "Хляб", "total": 2}]}""", "EUR");

        Assert.Equal("BGN", draft.Currency);
        Assert.Equal(2, draft.Notes.Count);
        Assert.Null(draft.Date);
    }

    [Theory]
    [InlineData("RON", "RON")]
    [InlineData("ron", "RON")]
    [InlineData("lei", "RON")]
    [InlineData("лв.", "BGN")]
    [InlineData("€", "EUR")]
    public void Parse_TellsTheCurrency_ByItsCodeOrByWhatIsPrinted(string printed, string expected) =>
        Assert.Equal(expected, ReceiptDraftParser.Parse($$"""{"currency": "{{printed}}", "total": 2}""", "EUR").Currency);

    [Fact]
    public void Parse_AsksForTheCurrency_WhenItIsNotKnown()
    {
        var draft = ReceiptDraftParser.Parse("""{"currency": "монети", "total": 2}""", "EUR");

        Assert.Null(draft.Currency);
        Assert.Contains("монети", Assert.Single(draft.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_RejectsAnAnswerWithoutJson() =>
        Assert.Throws<AiReadingException>(() => ReceiptDraftParser.Parse("Не мога да прочета снимката.", "EUR"));

    [Fact]
    public async Task Read_UsesTheChosenProvidersModelAndKey()
    {
        var anthropic = new FakeClient(AiProvider.Anthropic);
        var google = new FakeClient(AiProvider.Google);
        var service = new ReceiptReadingService([anthropic, google], new FakeSettings(new(true, AiProvider.Google, "модел-x", "ключ")), new BaseCurrency());

        var draft = await service.ReadAsync([1, 2, 3], "image/jpeg", CancellationToken.None);

        Assert.Null(anthropic.Request);
        Assert.Equal("модел-x", google.Request!.Model);
        Assert.Equal("ключ", google.Request.ApiKey);
        Assert.Contains("EUR", google.Request.Instructions, StringComparison.Ordinal);
        Assert.Equal("Хляб", Assert.Single(draft.Lines).Product);
    }

    [Theory]
    [InlineData(false, "ключ")]
    [InlineData(true, null)]
    public async Task Read_RefusesWhileOff_OrWithoutAKey(bool enabled, string? key)
    {
        var client = new FakeClient(AiProvider.OpenAi);
        var service = new ReceiptReadingService([client], new FakeSettings(new(enabled, AiProvider.OpenAi, "m", key)), new BaseCurrency());

        await Assert.ThrowsAsync<DomainException>(() => service.ReadAsync([1], "image/jpeg", CancellationToken.None));
        Assert.Null(client.Request);
        Assert.False(service.IsEnabled);
    }

    private sealed class FakeClient(AiProvider provider) : IVisionModelClient
    {
        public AiProvider Provider { get; } = provider;

        public VisionRequest? Request { get; private set; }

        public Task<string> ReadAsync(VisionRequest request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult("""{"store": "Магазин", "lines": [{"name": "Хляб", "quantity": 1, "unit_price": 1.2, "total": 1.2}]}""");
        }
    }

    private sealed class FakeSettings(AiReaderSettings settings) : IAiReaderSettingsStore
    {
        public AiReaderSettings AiReader => settings;

        public bool HasAiKey(AiProvider provider) => settings.ApiKey is not null;

        public string AiModel(AiProvider provider) => settings.Model;

        public void SaveAiReader(bool enabled, AiProvider provider, string model)
        {
        }

        public void SaveAiKey(AiProvider provider, string? key)
        {
        }
    }
}
