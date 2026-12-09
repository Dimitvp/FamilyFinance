using System.Net;
using System.Reflection;

namespace FamilyFinance.Relay;

/// <summary>
/// The relay's public pages: the privacy policy that Google Play links to. The contact address comes from
/// <c>Relay:ContactEmail</c>, so it is set on the server and never kept in the repository.
/// </summary>
public static class PublicPages
{
    private const string ContactPlaceholder = "CONTACT_EMAIL";

    public static void MapPublicPages(this IEndpointRouteBuilder app, string? contactEmail)
    {
        ArgumentNullException.ThrowIfNull(app);
        var privacy = Privacy(contactEmail);
        app.MapGet("/privacy", () => Results.Content(privacy, "text/html; charset=utf-8"));
    }

    /// <summary>The policy with the contact address filled in (HTML-encoded), or a note where none is set.</summary>
    public static string Privacy(string? contactEmail)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("FamilyFinance.Relay.Pages.privacy.html")
            ?? throw new InvalidOperationException("The privacy page is not embedded.");
        using var reader = new StreamReader(stream);
        var html = reader.ReadToEnd();
        return string.IsNullOrWhiteSpace(contactEmail)
            ? html.Replace($"<a href=\"mailto:{ContactPlaceholder}\">{ContactPlaceholder}</a>", "(адресът за връзка още не е зададен)", StringComparison.Ordinal)
            : html.Replace(ContactPlaceholder, WebUtility.HtmlEncode(contactEmail.Trim()), StringComparison.Ordinal);
    }
}
