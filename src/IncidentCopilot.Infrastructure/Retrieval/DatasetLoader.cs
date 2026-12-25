using System.Text.Json;
using IncidentCopilot.Core.Retrieval;

namespace IncidentCopilot.Infrastructure.Retrieval;

public static class DatasetLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static string FindRepoRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "IncidentCopilot.slnx")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing IncidentCopilot.slnx.");
    }

    public static IReadOnlyList<IncidentRecord> LoadIncidents(string? repoRoot = null)
        => LoadJson<List<IncidentRecord>>(Path.Combine(repoRoot ?? FindRepoRoot(), "data", "incidents.json"));

    public static IReadOnlyList<RetrievalBenchmarkQuery> LoadRetrievalQueries(string? repoRoot = null)
        => LoadJson<List<RetrievalBenchmarkQuery>>(Path.Combine(repoRoot ?? FindRepoRoot(), "data", "retrieval-queries.json"));

    public static EmbeddingDataset LoadIncidentEmbeddings(string? repoRoot = null)
        => LoadJson<EmbeddingDataset>(Path.Combine(repoRoot ?? FindRepoRoot(), "data", "embeddings", "incidents.json"));

    public static EmbeddingDataset LoadQueryEmbeddings(string? repoRoot = null)
        => LoadJson<EmbeddingDataset>(Path.Combine(repoRoot ?? FindRepoRoot(), "data", "embeddings", "queries.json"));

    public static void SaveJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions));
    }

    private static T LoadJson<T>(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidOperationException($"Failed to deserialize '{path}'.");
    }
}
