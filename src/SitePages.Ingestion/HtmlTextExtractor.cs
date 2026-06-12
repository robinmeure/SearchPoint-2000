using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace SitePages.Ingestion;

/// <summary>
/// Extracts clean, readable text from SharePoint page HTML (CanvasContent1 or web part InnerHtml).
/// </summary>
public static partial class HtmlTextExtractor
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static string ExtractText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var unwanted = doc.DocumentNode.SelectNodes("//script|//style|//nav");
        if (unwanted is not null)
        {
            foreach (var node in unwanted.ToList())
                node.Remove();
        }

        var text = HtmlEntity.DeEntitize(doc.DocumentNode.InnerText) ?? string.Empty;
        return WhitespaceRegex().Replace(text, " ").Trim();
    }
}
