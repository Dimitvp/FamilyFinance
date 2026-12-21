using System.Net.Http.Headers;

namespace FamilyFinance.Infrastructure.Brochures;

/// <summary>
/// The chains' sites through one HTTP client. Requests say which program asks (some sites refuse requests that name
/// none), and a refused request tells which site refused it, so that „Не стигнах до“ says where to look.
/// </summary>
internal static class HttpFiles
{
    /// <summary>The client the brochure catalogs share.</summary>
    public static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SemeyniFinansi", "1.0"));
        http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/json,application/pdf,*/*;q=0.8");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("bg-BG,bg;q=0.9");
        return http;
    }

    public static async Task SaveAsync(HttpClient http, Uri address, string file, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response, address);
        var target = File.Create(file);
        await using (target.ConfigureAwait(false))
        {
            await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The page's text: a chain's list of brochures, a viewer page or a leaflet's JSON.</summary>
    public static async Task<string> TextAsync(HttpClient http, Uri address, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(address, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response, address);
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureSuccess(HttpResponseMessage response, Uri address)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{address.Host} отговори {(int)response.StatusCode} ({response.ReasonPhrase})", null, response.StatusCode);
        }
    }
}

/// <summary>The one HTTP client of the brochure catalogs, so that it is not mistaken for another singleton HttpClient.</summary>
internal sealed record BrochureHttp(HttpClient Client);
