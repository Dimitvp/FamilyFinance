namespace FamilyFinance.Application.Receipts.Reading;

/// <summary>The AI services a receipt photo can be sent to, each with the user's own API key.</summary>
public enum AiProvider
{
    Anthropic,
    OpenAi,
    Google,
}

/// <summary>Names and defaults shown in Settings. The model can be changed there when a provider releases a newer one.</summary>
public static class AiProviders
{
    public static IReadOnlyList<AiProvider> All { get; } = [AiProvider.Anthropic, AiProvider.OpenAi, AiProvider.Google];

    public static string DisplayName(AiProvider provider) => provider switch
    {
        AiProvider.Anthropic => "Claude (Anthropic)",
        AiProvider.OpenAi => "ChatGPT (OpenAI)",
        AiProvider.Google => "Gemini (Google)",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    public static string DefaultModel(AiProvider provider) => provider switch
    {
        AiProvider.Anthropic => "claude-sonnet-5-5",
        AiProvider.OpenAi => "gpt-6.2-sol",
        AiProvider.Google => "gemini-3.8-flash",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    /// <summary>Where to create an API key.</summary>
    public static string KeyPage(AiProvider provider) => provider switch
    {
        AiProvider.Anthropic => "console.anthropic.com",
        AiProvider.OpenAi => "platform.openai.com/api-keys",
        AiProvider.Google => "aistudio.google.com/apikey",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };
}

/// <summary>Whether reading is on, with which provider and model, and that provider's key (null when none is saved).</summary>
public sealed record AiReaderSettings(bool Enabled, AiProvider Provider, string Model, string? ApiKey)
{
    /// <summary>Never prints the key, so it cannot end up in a log or an error message.</summary>
    public override string ToString() => $"{Provider} {Model}, {(Enabled ? "on" : "off")}, {(ApiKey is null ? "no key" : "key saved")}";
}

/// <summary>Per-machine AI settings; keys are kept per provider and encrypted where the platform allows.</summary>
public interface IAiReaderSettingsStore
{
    AiReaderSettings AiReader { get; }

    bool HasAiKey(AiProvider provider);

    string AiModel(AiProvider provider);

    void SaveAiReader(bool enabled, AiProvider provider, string model);

    /// <summary>Saves the key for the provider; blank removes it.</summary>
    void SaveAiKey(AiProvider provider, string? key);
}

/// <summary>One photo and the instructions, for one provider's vision model.</summary>
public sealed record VisionRequest(string Model, string ApiKey, string Instructions, byte[] Image, string MediaType)
{
    public override string ToString() => $"{Model}, {Image.Length} bytes {MediaType}";
}

/// <summary>Sends a photo with instructions to one provider and returns the model's text answer.</summary>
public interface IVisionModelClient
{
    AiProvider Provider { get; }

    Task<string> ReadAsync(VisionRequest request, CancellationToken cancellationToken);
}

/// <summary>The provider could not be reached or refused the request; the message is for the user.</summary>
public sealed class AiReadingException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What was read from a photo, to be checked by the user in the receipt editor before saving.</summary>
/// <param name="Currency">The ISO code of the currency the amounts are in; null when it could not be told.</param>
/// <param name="Notes">Anything the user should check: another currency, a total that does not add up.</param>
public sealed record ReceiptDraft(
    string? Store,
    DateOnly? Date,
    TimeOnly? Time,
    decimal? Total,
    string? Currency,
    IReadOnlyList<ReceiptLineInput> Lines,
    IReadOnlyList<string> Notes);
