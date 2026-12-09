using System.Net;
using System.Text.Json.Nodes;
using FamilyFinance.Application.Receipts.Reading;
using FamilyFinance.Infrastructure.AiReading;

namespace FamilyFinance.Infrastructure.Tests;

/// <summary>What each provider is sent and how its answer and refusals are read; no network.</summary>
public sealed class VisionModelClientTests
{
    private static readonly VisionRequest Request = new("модел-1", "тайна", "Прочети бележката", [0xFF, 0xD8, 0xFF], "image/jpeg");

    [Fact]
    public async Task Anthropic_SendsTheImageAndKey_AndReadsTheTextBlocks()
    {
        var handler = new Recorder(HttpStatusCode.OK, """{"content":[{"type":"text","text":"{\"store\":"},{"type":"text","text":"\"A\"}"}]}""");

        var answer = await new AnthropicVisionClient(new HttpClient(handler)).ReadAsync(Request, CancellationToken.None);

        Assert.Equal("""{"store":"A"}""", answer);
        Assert.Equal("https://api.anthropic.com/v1/messages", handler.Uri);
        Assert.Equal("тайна", handler.Header("x-api-key"));
        Assert.Equal("2023-06-01", handler.Header("anthropic-version"));
        var body = JsonNode.Parse(handler.Body)!;
        Assert.Equal("модел-1", body["model"]!.GetValue<string>());
        Assert.Equal("/9j/", body["messages"]![0]!["content"]![0]!["source"]!["data"]!.GetValue<string>());
    }

    [Fact]
    public async Task OpenAi_SendsADataUrlAndBearerKey_AndReadsTheMessage()
    {
        var handler = new Recorder(HttpStatusCode.OK, """{"choices":[{"message":{"content":"{}"}}]}""");

        var answer = await new OpenAiVisionClient(new HttpClient(handler)).ReadAsync(Request, CancellationToken.None);

        Assert.Equal("{}", answer);
        Assert.Equal("https://api.openai.com/v1/chat/completions", handler.Uri);
        Assert.Equal("Bearer тайна", handler.Header("Authorization"));
        var image = JsonNode.Parse(handler.Body)!["messages"]![0]!["content"]![1]!["image_url"]!["url"]!.GetValue<string>();
        Assert.Equal("data:image/jpeg;base64,/9j/", image);
    }

    [Fact]
    public async Task Gemini_PutsTheModelInThePath_AndReadsTheParts()
    {
        var handler = new Recorder(HttpStatusCode.OK, """{"candidates":[{"content":{"parts":[{"text":"{}"}]}}]}""");

        var answer = await new GeminiVisionClient(new HttpClient(handler)).ReadAsync(Request, CancellationToken.None);

        Assert.Equal("{}", answer);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/%D0%BC%D0%BE%D0%B4%D0%B5%D0%BB-1:generateContent", handler.Uri);
        Assert.Equal("тайна", handler.Header("x-goog-api-key"));
        Assert.Equal("image/jpeg", JsonNode.Parse(handler.Body)!["contents"]![0]!["parts"]![1]!["inline_data"]!["mime_type"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "ключа")]
    [InlineData(HttpStatusCode.TooManyRequests, "кредитът")]
    [InlineData(HttpStatusCode.BadRequest, "image too large")]
    public async Task Refusals_BecomeMessagesTheUserCanActOn(HttpStatusCode status, string expected)
    {
        var handler = new Recorder(status, """{"error":{"message":"image too large"}}""");

        var ex = await Assert.ThrowsAsync<AiReadingException>(() => new OpenAiVisionClient(new HttpClient(handler)).ReadAsync(Request, CancellationToken.None));

        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    private sealed class Recorder(HttpStatusCode status, string response) : HttpMessageHandler
    {
        private HttpRequestMessage? _request;

        public string Uri => _request!.RequestUri!.AbsoluteUri;

        public string Body { get; private set; } = string.Empty;

        public string Header(string name) => _request!.Headers.GetValues(name).Single();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _request = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(response) };
        }
    }
}
