using System.Text;
using Microsoft.Graph;
using Microsoft.Graph.Models;

namespace SitePages.Ingestion;

/// <summary>
/// A single SharePoint Site Page with extracted plain-text content and list-item metadata.
/// </summary>
public sealed record SitePageContent(
    string Id,
    string? Title,
    string? Name,
    string? WebUrl,
    string? Description,
    string? Author,
    string? AuthorEmail,
    string? Editor,
    string? EditorEmail,
    DateTimeOffset? Created,
    DateTimeOffset? LastModified,
    string Text);

/// <summary>
/// Wraps Microsoft Graph to enumerate Site Pages and extract their text content.
/// </summary>
public sealed class SitePagesClient(GraphServiceClient graph)
{
    private readonly GraphServiceClient _graph = graph;

    /// <summary>
    /// Resolves a SharePoint site URL (e.g. https://contoso.sharepoint.com/sites/Foo)
    /// into a Graph site id.
    /// </summary>
    public async Task<string> ResolveSiteIdAsync(string siteUrl, CancellationToken ct = default)
    {
        var uri = new Uri(siteUrl);
        var hostname = uri.Host;
        var relativePath = uri.AbsolutePath.TrimEnd('/');

        // Graph addressing: {hostname}:/{server-relative-path}
        var sitePath = string.IsNullOrEmpty(relativePath)
            ? hostname
            : $"{hostname}:{relativePath}";

        var site = await _graph.Sites[sitePath].GetAsync(cancellationToken: ct)
            ?? throw new InvalidOperationException($"Site not found: {siteUrl}");

        return site.Id ?? throw new InvalidOperationException("Site returned without an id.");
    }

    /// <summary>
    /// Enumerates Site Pages in the given site (following paging) and returns their extracted text.
    /// </summary>
    /// <param name="limit">Optional cap on the number of pages to return (useful for demos).</param>
    public async Task<IReadOnlyList<SitePageContent>> GetPagesAsync(
        string siteId, int? limit = null, CancellationToken ct = default)
    {
        var result = new List<SitePageContent>();

        // Collect page summaries across all result pages by following @odata.nextLink.
        var summaries = new List<SitePage>();
        var response = await _graph.Sites[siteId].Pages.GraphSitePage
            .GetAsync(cancellationToken: ct);

        while (response?.Value is not null)
        {
            summaries.AddRange(response.Value);

            if (limit is int max && summaries.Count >= max)
            {
                summaries = summaries.Take(max).ToList();
                break;
            }

            if (string.IsNullOrEmpty(response.OdataNextLink))
                break;

            response = await _graph.Sites[siteId].Pages.GraphSitePage
                .WithUrl(response.OdataNextLink)
                .GetAsync(cancellationToken: ct);
        }

        foreach (var page in summaries)
        {
            if (page.Id is null)
                continue;

            // Fetch the individual page with canvas layout expanded to read web part text.
            var full = await _graph.Sites[siteId].Pages[page.Id].GraphSitePage
                .GetAsync(r => r.QueryParameters.Expand = ["canvasLayout"], ct);

            var text = full is null
                ? string.Empty
                : ExtractCanvasText(full.CanvasLayout);

            // Prefer the fully-fetched page for metadata; fall back to the list summary.
            var meta = full ?? page;

            result.Add(new SitePageContent(
                Id: page.Id,
                Title: meta.Title,
                Name: meta.Name,
                WebUrl: meta.WebUrl,
                Description: meta.Description,
                Author: meta.CreatedBy?.User?.DisplayName,
                AuthorEmail: GetEmail(meta.CreatedBy),
                Editor: meta.LastModifiedBy?.User?.DisplayName,
                EditorEmail: GetEmail(meta.LastModifiedBy),
                Created: meta.CreatedDateTime,
                LastModified: meta.LastModifiedDateTime,
                Text: text));
        }

        return result;
    }

    /// <summary>
    /// Extracts a user email/UPN from an IdentitySet, checking additional data when not surfaced directly.
    /// </summary>
    private static string? GetEmail(IdentitySet? identitySet)
    {
        var user = identitySet?.User;
        if (user is null)
            return null;

        if (user.AdditionalData.TryGetValue("email", out var email) && email is not null)
            return email.ToString();

        return null;
    }

    /// <summary>
    /// Walks HorizontalSections → Columns → Webparts and concatenates text web part HTML.
    /// </summary>
    private static string ExtractCanvasText(CanvasLayout? canvas)
    {
        if (canvas is null)
            return string.Empty;

        var sb = new StringBuilder();

        var webParts = (canvas.HorizontalSections ?? [])
            .SelectMany(s => s.Columns ?? [])
            .SelectMany(c => c.Webparts ?? []);

        foreach (var part in webParts)
        {
            if (part is TextWebPart text && text.InnerHtml is not null)
                sb.AppendLine(HtmlTextExtractor.ExtractText(text.InnerHtml));
        }

        return sb.ToString().Trim();
    }
}
