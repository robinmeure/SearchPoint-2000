using Azure.AI.OpenAI;
using OpenAI.Embeddings;

namespace SitePages.Ingestion;

/// <summary>
/// Generates embeddings via Azure OpenAI (text-embedding-3-large).
/// </summary>
public sealed class EmbeddingService(EmbeddingClient client)
{
    // Azure OpenAI accepts up to ~16 inputs per embeddings call.
    private const int BatchSize = 16;

    /// <summary>
    /// Generates embedding vectors for the given texts, preserving input order.
    /// </summary>
    public async Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var vectors = new List<float[]>(texts.Count);

        for (int i = 0; i < texts.Count; i += BatchSize)
        {
            var batch = texts.Skip(i).Take(BatchSize).ToList();
            var response = await client.GenerateEmbeddingsAsync(batch, cancellationToken: ct);

            foreach (var embedding in response.Value)
                vectors.Add(embedding.ToFloats().ToArray());
        }

        return vectors;
    }
}
