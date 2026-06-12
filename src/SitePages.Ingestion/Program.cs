using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Graph;
using SitePages.Ingestion;

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddUserSecrets<Program>(optional: true)
    .Build();

// --- Command-line flags (POC helpers) ---
//   --dry-run          Fetch + chunk + print metadata only; no embedding or indexing.
//   --recreate-index   Delete the index before (re)creating it (resets the schema).
//   --limit <n>        Process at most n pages.
var dryRun = args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);
var recreateIndex = args.Contains("--recreate-index", StringComparer.OrdinalIgnoreCase);
int? limit = null;
var limitIndex = Array.FindIndex(args, a => a.Equals("--limit", StringComparison.OrdinalIgnoreCase));
if (limitIndex >= 0 && limitIndex + 1 < args.Length && int.TryParse(args[limitIndex + 1], out var parsedLimit))
    limit = parsedLimit;

var tenantId = config["Graph:TenantId"];
var clientId = config["Graph:ClientId"];
var clientSecret = config["Graph:ClientSecret"];
var siteUrl = config["SharePoint:SiteUrl"];

var openAiEndpoint = config["AzureOpenAI:Endpoint"];
var embeddingDeployment = config["AzureOpenAI:EmbeddingDeployment"] ?? "text-embedding-3-large";
var searchEndpoint = config["Search:Endpoint"];
var indexName = config["Search:IndexName"] ?? "sitepages";

var hasGraphSecret = !string.IsNullOrWhiteSpace(clientSecret) || GraphAuth.UsesCertificate(config);

if (string.IsNullOrWhiteSpace(tenantId) ||
    string.IsNullOrWhiteSpace(clientId) ||
    !hasGraphSecret ||
    string.IsNullOrWhiteSpace(siteUrl))
{
    Console.Error.WriteLine(
        "Missing configuration. Set Graph:TenantId, Graph:ClientId, SharePoint:SiteUrl, and either " +
        "Graph:ClientSecret or Graph:Certificate settings via appsettings.json, user secrets, or environment variables.");
    return 1;
}

if (string.IsNullOrWhiteSpace(openAiEndpoint) || string.IsNullOrWhiteSpace(searchEndpoint))
{
    if (!dryRun)
    {
        Console.Error.WriteLine(
            "Missing configuration. Set AzureOpenAI:Endpoint and Search:Endpoint.");
        return 1;
    }
}

// Graph uses the app registration (client secret or X.509 certificate);
// Azure OpenAI and AI Search use managed identity.
var graphCredential = GraphAuth.CreateCredential(config);
var graph = new GraphServiceClient(graphCredential, ["https://graph.microsoft.com/.default"]);

Console.WriteLine($"Graph auth: {(GraphAuth.UsesCertificate(config) ? "certificate" : "client secret")}");
if (dryRun)
    Console.WriteLine("Mode: DRY RUN (no embedding or indexing)");
if (limit is int lim)
    Console.WriteLine($"Page limit: {lim}");

var client = new SitePagesClient(graph);

EmbeddingService? embeddingService = null;
SearchIndexer? indexer = null;
var chunker = new Chunker();

if (!dryRun)
{
    var azureCredential = new DefaultAzureCredential();

    var openAi = new AzureOpenAIClient(new Uri(openAiEndpoint!), azureCredential);
    embeddingService = new EmbeddingService(openAi.GetEmbeddingClient(embeddingDeployment));

    indexer = new SearchIndexer(new Uri(searchEndpoint!), indexName, azureCredential);

    if (recreateIndex)
    {
        Console.WriteLine($"Deleting existing index '{indexName}' (--recreate-index)...");
        await indexer.DeleteIndexAsync();
    }

    Console.WriteLine($"Ensuring search index '{indexName}' exists...");
    await indexer.CreateIndexAsync();
}

Console.WriteLine($"Resolving site: {siteUrl}");
var siteId = await client.ResolveSiteIdAsync(siteUrl);
Console.WriteLine($"Site id: {siteId}\n");

var pages = await client.GetPagesAsync(siteId, limit);
Console.WriteLine($"Found {pages.Count} page(s).\n");

var totalChunks = 0;

foreach (var page in pages)
{
    Console.WriteLine(new string('-', 80));
    Console.WriteLine($"Title:    {page.Title}");
    Console.WriteLine($"Url:      {page.WebUrl}");
    Console.WriteLine($"Author:   {page.Author}");
    Console.WriteLine($"Editor:   {page.Editor}");
    Console.WriteLine($"Created:  {page.Created:u}");
    Console.WriteLine($"Modified: {page.LastModified:u}");

    if (string.IsNullOrWhiteSpace(page.Text))
    {
        Console.WriteLine("(no text content; skipping)\n");
        continue;
    }

    var textChunks = chunker.Chunk(page.Text);
    if (textChunks.Count == 0)
    {
        Console.WriteLine("(no chunks produced; skipping)\n");
        continue;
    }

    if (dryRun)
    {
        totalChunks += textChunks.Count;
        Console.WriteLine($"Would index {textChunks.Count} chunk(s).\n");
        continue;
    }

    var embeddings = await embeddingService!.EmbedAsync(textChunks);

    var pageChunks = new List<PageChunk>(textChunks.Count);
    for (int i = 0; i < textChunks.Count; i++)
    {
        pageChunks.Add(new PageChunk
        {
            Id = $"{page.Id}-{i}",
            SiteId = siteId,
            PageId = page.Id,
            Title = page.Title ?? string.Empty,
            Url = page.WebUrl ?? string.Empty,
            Chunk = textChunks[i],
            ChunkNumber = i,
            LastModified = page.LastModified,
            Name = page.Name,
            Description = page.Description,
            Author = page.Author,
            AuthorEmail = page.AuthorEmail,
            Editor = page.Editor,
            EditorEmail = page.EditorEmail,
            Created = page.Created,
            Embedding = embeddings[i]
        });
    }

    await indexer!.UploadPageChunksAsync(page.Id, pageChunks);
    totalChunks += pageChunks.Count;
    Console.WriteLine($"Indexed {pageChunks.Count} chunk(s).\n");
}

Console.WriteLine(new string('=', 80));
Console.WriteLine(dryRun
    ? $"Dry run complete. Would index {totalChunks} chunk(s) across {pages.Count} page(s)."
    : $"Done. Indexed {totalChunks} chunk(s) across {pages.Count} page(s).");

return 0;
