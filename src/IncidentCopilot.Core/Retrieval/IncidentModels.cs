using System.Security.Cryptography;
using System.Text;

namespace IncidentCopilot.Core.Retrieval;

public sealed record IncidentRecord(
    string Id,
    string Title,
    string Symptoms,
    string Cause,
    string CauseCode,
    string Resolution,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> RelatedDiagnostics)
{
    public string ToSearchDocument()
        => $"{Title}\n{Symptoms}\nTags: {string.Join(", ", Tags)}";

    public string ToLexicalText()
        => $"{Title} {Symptoms} {string.Join(' ', Tags)}";

    public string ComputeDocumentHash()
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ToSearchDocument()))).ToLowerInvariant();
}

public sealed record RetrievalBenchmarkQuery(
    string Id,
    string Query,
    IReadOnlyList<string> ExpectedIncidentIds)
{
    public string ComputeQueryHash()
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Query))).ToLowerInvariant();
}

public sealed record EmbeddingItem(
    string Id,
    string TextSha256,
    float[] Vector);

public sealed record EmbeddingDataset(
    string Model,
    string Digest,
    int Dimensions,
    string Prefix,
    DateTimeOffset GeneratedAtUtc,
    IReadOnlyList<EmbeddingItem> Items);
