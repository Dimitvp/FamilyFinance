using System.Text.Json;
using FamilyFinance.Application.Currencies;
using FamilyFinance.Domain.Common;

namespace FamilyFinance.Application.Receipts.Reading;

/// <summary>
/// Reads a receipt photo with the AI service the user chose, using their own key. Off until they turn it on.
/// The result is a draft for the receipt editor, never saved without the user checking it.
/// </summary>
public sealed class ReceiptReadingService(IEnumerable<IVisionModelClient> clients, IAiReaderSettingsStore settings, BaseCurrency baseCurrency)
{
    public bool IsEnabled => settings.AiReader is { Enabled: true, ApiKey: not null };

    public async Task<ReceiptDraft> ReadAsync(byte[] image, string mediaType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        var current = settings.AiReader;
        if (!current.Enabled)
        {
            throw new DomainException("Четенето с AI е изключено. Включи го в Настройки → Четене на бележки с AI.");
        }

        if (string.IsNullOrWhiteSpace(current.ApiKey))
        {
            throw new DomainException($"Няма запазен API ключ за {AiProviders.DisplayName(current.Provider)}.");
        }

        var client = clients.FirstOrDefault(c => c.Provider == current.Provider)
            ?? throw new DomainException($"{AiProviders.DisplayName(current.Provider)} не се поддържа.");
        var answer = await client.ReadAsync(
            new VisionRequest(current.Model, current.ApiKey, ReceiptPrompt.For(baseCurrency.Code), image, mediaType), cancellationToken).ConfigureAwait(false);
        try
        {
            return ReceiptDraftParser.Parse(answer, baseCurrency.Code);
        }
        catch (JsonException ex)
        {
            throw new AiReadingException("Отговорът не можа да се разчете като бележка. Опитай пак или с по-ясна снимка.", ex);
        }
    }
}
