using System.Text.Json.Serialization;
using Azure.Search.Documents.Indexes;
using Azure.Search.Documents.Indexes.Models;

namespace SitePages.Ingestion;

/// <summary>
/// A single chunk of a SharePoint Site Page, the unit stored in Azure AI Search for RAG.
/// </summary>
public sealed class PageChunk
{
    [SimpleField(IsKey = true, IsFilterable = true)]
    public string Id { get; set; } = default!;            // {pageId}-{chunkNumber}

    [SimpleField(IsFilterable = true)]
    public string SiteId { get; set; } = default!;

    [SimpleField(IsFilterable = true)]
    public string PageId { get; set; } = default!;

    [SearchableField(IsSortable = true)]
    public string Title { get; set; } = default!;

    [SimpleField(IsFilterable = true)]
    public string Url { get; set; } = default!;

    [SearchableField(AnalyzerName = "en.microsoft")]
    public string Chunk { get; set; } = default!;

    [SimpleField(IsFilterable = true, IsSortable = true)]
    public int ChunkNumber { get; set; }

    [SimpleField(IsFilterable = true, IsSortable = true)]
    public DateTimeOffset? LastModified { get; set; }

    // --- SharePoint list-item metadata ---

    [SimpleField(IsFilterable = true)]
    public string? Name { get; set; }

    [SearchableField(AnalyzerName = "en.microsoft")]
    public string? Description { get; set; }

    [SearchableField(IsFilterable = true, IsFacetable = true)]
    public string? Author { get; set; }

    [SimpleField(IsFilterable = true)]
    public string? AuthorEmail { get; set; }

    [SearchableField(IsFilterable = true, IsFacetable = true)]
    public string? Editor { get; set; }

    [SimpleField(IsFilterable = true)]
    public string? EditorEmail { get; set; }

    [SimpleField(IsFilterable = true, IsSortable = true)]
    public DateTimeOffset? Created { get; set; }

    [VectorSearchField(VectorSearchDimensions = 3072, VectorSearchProfileName = "default-profile")]
    public IReadOnlyList<float> Embedding { get; set; } = Array.Empty<float>();
}
