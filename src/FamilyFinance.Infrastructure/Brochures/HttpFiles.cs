namespace FamilyFinance.Infrastructure.Brochures;

/// <summary>Saving a download straight to a file, without holding a 50 MB brochure in memory.</summary>
internal static class HttpFiles
{
    public static async Task SaveAsync(HttpClient http, Uri address, string file, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var target = File.Create(file);
        await using (target.ConfigureAwait(false))
        {
            await response.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The page's HTML, to find the brochures listed on it.</summary>
    public static Task<string> PageAsync(HttpClient http, string address, CancellationToken cancellationToken) =>
        http.GetStringAsync(new Uri(address), cancellationToken);
}

/// <summary>The one HTTP client of the brochure catalogs, so that it is not mistaken for another singleton HttpClient.</summary>
internal sealed record BrochureHttp(HttpClient Client);
