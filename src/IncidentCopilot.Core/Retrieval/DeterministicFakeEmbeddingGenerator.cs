using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;

namespace IncidentCopilot.Core.Retrieval;

public sealed class DeterministicFakeEmbeddingGenerator(int dimensions = 768)
    : IEmbeddingGenerator<string, Embedding<float>>
{
    public EmbeddingGeneratorMetadata Metadata { get; } = new("deterministic-fake");

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var list = values.Select(text => new Embedding<float>(EmbedText(text))).ToList();
        return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
    }

    public float[] EmbedText(string text)
    {
        var vec = new float[dimensions];
        foreach (var token in Bm25Index.Tokenize(text))
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
            var idx = BitConverter.ToUInt16(hash, 0) % dimensions;
            var sign = (hash[2] & 1) == 0 ? 1f : -1f;
            vec[idx] += sign;
        }

        var norm = MathF.Sqrt(vec.Sum(v => v * v));
        if (norm > 0f)
        {
            for (var i = 0; i < vec.Length; i++)
            {
                vec[i] /= norm;
            }
        }
        return vec;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
