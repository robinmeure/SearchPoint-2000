using Microsoft.ML.Tokenizers;

namespace SitePages.Ingestion;

/// <summary>
/// Splits text into token-bounded chunks with overlap, using the cl100k_base tokenizer
/// (used by text-embedding-3-large).
/// </summary>
public sealed class Chunker
{
    private readonly TiktokenTokenizer _tokenizer;
    private readonly int _maxTokens;
    private readonly int _overlap;

    public Chunker(int maxTokens = 800, int overlap = 100)
    {
        if (overlap >= maxTokens)
            throw new ArgumentException("overlap must be smaller than maxTokens.", nameof(overlap));

        _tokenizer = TiktokenTokenizer.CreateForModel("text-embedding-3-large");
        _maxTokens = maxTokens;
        _overlap = overlap;
    }

    public IReadOnlyList<string> Chunk(string text)
    {
        var chunks = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return chunks;

        var ids = _tokenizer.EncodeToIds(text) as IReadOnlyList<int> ?? _tokenizer.EncodeToIds(text).ToArray();
        var step = _maxTokens - _overlap;

        for (int start = 0; start < ids.Count; start += step)
        {
            var slice = ids.Skip(start).Take(_maxTokens).ToArray();
            var decoded = _tokenizer.Decode(slice).Trim();
            if (decoded.Length > 0)
                chunks.Add(decoded);

            if (start + _maxTokens >= ids.Count)
                break;
        }

        return chunks;
    }
}
