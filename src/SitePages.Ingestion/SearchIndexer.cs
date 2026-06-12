using Azure;
using Azure.Search.Documents;
using Azure.Search.Documents.Indexes;
using Azure.Search.Documents.Indexes.Models;
using Azure.Search.Documents.Models;

namespace SitePages.Ingestion;

/// <summary>
/// Creates the Azure AI Search index (vector + semantic) and uploads page chunks.
/// </summary>
public sealed class SearchIndexer
{
    private const string VectorProfile = "default-profile";
    private const string VectorAlgorithm = "default-algo";
    private const string SemanticConfig = "default";

    private readonly SearchIndexClient _indexClient;
    private readonly SearchClient _searchClient;
    private readonly string _indexName;

    public SearchIndexer(Uri endpoint, string indexName, Azure.Core.TokenCredential credential)
    {
        _indexName = indexName;
        _indexClient = new SearchIndexClient(endpoint, credential);
        _searchClient = new SearchClient(endpoint, indexName, credential);
    }

    /// <summary>
    /// Creates or updates the index with a vector search profile and semantic configuration.
    /// </summary>
    public async Task CreateIndexAsync(CancellationToken ct = default)
    {
        var fields = new FieldBuilder().Build(typeof(PageChunk));

        var index = new SearchIndex(_indexName, fields)
        {
            VectorSearch = new VectorSearch
            {
                Algorithms = { new HnswAlgorithmConfiguration(VectorAlgorithm) },
                Profiles = { new VectorSearchProfile(VectorProfile, VectorAlgorithm) }
            },
            SemanticSearch = new SemanticSearch
            {
                Configurations =
                {
                    new SemanticConfiguration(SemanticConfig, new SemanticPrioritizedFields
                    {
                        TitleField = new SemanticField(nameof(PageChunk.Title)),
                        ContentFields = { new SemanticField(nameof(PageChunk.Chunk)) }
                    })
                }
            }
        };

        await _indexClient.CreateOrUpdateIndexAsync(index, cancellationToken: ct);
    }

    /// <summary>
    /// Deletes the index if it exists (used to reset the schema during POC runs).
    /// </summary>
    public async Task DeleteIndexAsync(CancellationToken ct = default)
    {
        try
        {
            await _indexClient.DeleteIndexAsync(_indexName, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Index does not exist; nothing to delete.
        }
    }

    /// <summary>
    /// Removes any existing chunks for a page, then uploads the new set.
    /// </summary>
    public async Task UploadPageChunksAsync(
        string pageId, IReadOnlyList<PageChunk> chunks, CancellationToken ct = default)
    {
        await DeletePageChunksAsync(pageId, ct);

        if (chunks.Count > 0)
            await _searchClient.MergeOrUploadDocumentsAsync(chunks, cancellationToken: ct);
    }

    private async Task DeletePageChunksAsync(string pageId, CancellationToken ct)
    {
        var existing = await _searchClient.SearchAsync<PageChunk>(
            searchText: "*",
            new SearchOptions
            {
                Filter = $"PageId eq '{pageId.Replace("'", "''")}'",
                Select = { nameof(PageChunk.Id) },
                Size = 1000
            },
            ct);

        var ids = new List<string>();
        await foreach (var result in existing.Value.GetResultsAsync())
            ids.Add(result.Document.Id);

        if (ids.Count > 0)
            await _searchClient.DeleteDocumentsAsync(nameof(PageChunk.Id), ids, cancellationToken: ct);
    }
}
