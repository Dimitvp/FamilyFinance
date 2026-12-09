using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FamilyFinance.Application.Receipts.Reading;

namespace FamilyFinance.Infrastructure.AiReading;

/// <summary>
/// What the three providers share: post JSON with the key in a header, turn refusals into messages the user can act
/// on, and pull the answer's text out of the provider's own response shape.
/// </summary>
public abstract class VisionModelClient(HttpClient http) : IVisionModelClient
{
    public abstract AiProvider Provider { get; }

    public async Task<string> ReadAsync(VisionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint(request))
        {
            Content = new StringContent(Body(request).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        AddKey(message.Headers, request.ApiKey);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AiReadingException($"{Name} не отговаря — провери връзката с интернет.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiReadingException($"{Name} не отговори навреме. Опитай пак.", ex);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new AiReadingException(Refusal(response.StatusCode, ErrorMessage(text)));
            }

            try
            {
                return Answer(JsonNode.Parse(text)!)
                    ?? throw new AiReadingException($"{Name} не върна текст. Опитай пак.");
            }
            catch (JsonException ex)
            {
                throw new AiReadingException($"{Name} върна неочакван отговор.", ex);
            }
        }
    }

    protected string Name => AiProviders.DisplayName(Provider);

    protected abstract Uri Endpoint(VisionRequest request);

    protected abstract void AddKey(HttpRequestHeaders headers, string apiKey);

    protected abstract JsonObject Body(VisionRequest request);

    /// <summary>The model's text from the provider's response, or null when there is none.</summary>
    protected abstract string? Answer(JsonNode response);

    private string Refusal(HttpStatusCode status, string? detail) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => $"{Name} не прие API ключа. Провери го в Настройки.",
        HttpStatusCode.TooManyRequests => $"{Name}: лимитът на заявки или кредитът по сметката е изчерпан.",
        HttpStatusCode.NotFound => $"{Name} не намира модела. Провери името му в Настройки.",
        _ => $"{Name} отказа ({(int)status})" + (detail is null ? "." : $": {detail}"),
    };

    /// <summary>All three providers put a readable message at error.message.</summary>
    private static string? ErrorMessage(string body)
    {
        try
        {
            return JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>Claude through the Messages API.</summary>
public sealed class AnthropicVisionClient(HttpClient http) : VisionModelClient(http)
{
    public override AiProvider Provider => AiProvider.Anthropic;

    protected override Uri Endpoint(VisionRequest request) => new("https://api.anthropic.com/v1/messages");

    protected override void AddKey(HttpRequestHeaders headers, string apiKey)
    {
        headers.Add("x-api-key", apiKey);
        headers.Add("anthropic-version", "2023-06-01");
    }

    protected override JsonObject Body(VisionRequest request) => new()
    {
        ["model"] = request.Model,
        ["max_tokens"] = 8000,
        ["messages"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["content"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "image",
                    ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = request.MediaType, ["data"] = Convert.ToBase64String(request.Image) },
                },
                new JsonObject { ["type"] = "text", ["text"] = request.Instructions }),
        }),
    };

    protected override string? Answer(JsonNode response) =>
        response["content"] is JsonArray parts
            ? string.Concat(parts.Where(p => p?["type"]?.GetValue<string>() == "text").Select(p => p!["text"]?.GetValue<string>()))
            : null;
}

/// <summary>ChatGPT models through Chat Completions, asked for a JSON object.</summary>
public sealed class OpenAiVisionClient(HttpClient http) : VisionModelClient(http)
{
    public override AiProvider Provider => AiProvider.OpenAi;

    protected override Uri Endpoint(VisionRequest request) => new("https://api.openai.com/v1/chat/completions");

    protected override void AddKey(HttpRequestHeaders headers, string apiKey) =>
        headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

    protected override JsonObject Body(VisionRequest request) => new()
    {
        ["model"] = request.Model,
        ["response_format"] = new JsonObject { ["type"] = "json_object" },
        ["messages"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["content"] = new JsonArray(
                new JsonObject { ["type"] = "text", ["text"] = request.Instructions },
                new JsonObject
                {
                    ["type"] = "image_url",
                    ["image_url"] = new JsonObject { ["url"] = $"data:{request.MediaType};base64,{Convert.ToBase64String(request.Image)}" },
                }),
        }),
    };

    protected override string? Answer(JsonNode response) =>
        response["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
}

/// <summary>Gemini through generateContent, asked for JSON.</summary>
public sealed class GeminiVisionClient(HttpClient http) : VisionModelClient(http)
{
    public override AiProvider Provider => AiProvider.Google;

    protected override Uri Endpoint(VisionRequest request) =>
        new($"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(request.Model)}:generateContent");

    protected override void AddKey(HttpRequestHeaders headers, string apiKey) => headers.Add("x-goog-api-key", apiKey);

    protected override JsonObject Body(VisionRequest request) => new()
    {
        ["contents"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["parts"] = new JsonArray(
                new JsonObject { ["text"] = request.Instructions },
                new JsonObject
                {
                    ["inline_data"] = new JsonObject { ["mime_type"] = request.MediaType, ["data"] = Convert.ToBase64String(request.Image) },
                }),
        }),
        ["generationConfig"] = new JsonObject { ["responseMimeType"] = "application/json" },
    };

    protected override string? Answer(JsonNode response) =>
        response["candidates"]?[0]?["content"]?["parts"] is JsonArray parts
            ? string.Concat(parts.Select(p => p?["text"]?.GetValue<string>()))
            : null;
}
