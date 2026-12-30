using IncidentCopilot.Core.Analysis;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Infrastructure.Persistence;
using IncidentCopilot.Infrastructure.Retrieval;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

/// <summary>Runs the real search against SQL Server with a faulty embedding service.</summary>
[Collection("SqlServer")]
public sealed class SearchFallbackIntegrationTests(SqlServerFixture fixture)
{
    private const string Description = "Checkout requests time out waiting on database locks CANARY_INCIDENT_TEXT.";
    private const string InternalError = "Connection refused (127.0.0.1:11434) CANARY_INCIDENT_TEXT";

    private const string PlanJson = """{"diagnostics":[{"id":"DIAG-JOB-FAILURES","parameters":{}}]}""";
    private const string UnknownJson = """{"status":"insufficient_evidence","hypotheses":[],"unknown":{"reason":"Not enough data.","missing":["logs"]}}""";

    private sealed class StubEmbeddings(Func<CancellationToken, Task<GeneratedEmbeddings<Embedding<float>>>> generate)
        : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
            => generate(cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubChat(params string[] replies) : IChatClient
    {
        private int _next;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => _next < replies.Length
                ? Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, replies[_next++])))
                : throw new HttpRequestException(InternalError);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static StubEmbeddings Failing(Exception ex) => new(_ => throw ex);

    private async Task<AnalysisPipeline> CreatePipelineAsync(
        StubEmbeddings embeddings, StubChat chat, bool fallback, Func<CopilotDbContext>? dbFactory = null)
    {
        var root = DatasetLoader.FindRepoRoot();
        await using (var db = fixture.CreateCopilotDbContext())
        {
            await HybridIncidentSearch.SeedIncidentsAsync(
                db, DatasetLoader.LoadIncidents(root), DatasetLoader.LoadIncidentEmbeddings(root), TestContext.Current.CancellationToken);
        }

        var search = new HybridIncidentSearch(dbFactory ?? fixture.CreateCopilotDbContext, embeddings);
        return new AnalysisPipeline(
            search, search, fixture.CreateDiagnosticRunner(), chat,
            options: new AnalysisPipelineOptions(TextSearchFallback: fallback));
    }

    private static Task<AnalysisResponse> AnalyzeAsync(AnalysisPipeline pipeline, CancellationToken ct)
        => pipeline.AnalyzeAsync(new AnalysisRequest(Description), AnalysisMode.Full, ct);

    private static void AssertSafe(string? warning)
    {
        Assert.NotNull(warning);
        Assert.DoesNotContain("127.0.0.1", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("11434", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("CANARY_INCIDENT_TEXT", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Embedding_and_chat_down_returns_ai_unavailable_with_incidents_and_diagnostics()
    {
        var pipeline = await CreatePipelineAsync(Failing(new HttpRequestException(InternalError)), new StubChat(), fallback: true);

        var result = await AnalyzeAsync(pipeline, TestContext.Current.CancellationToken);

        Assert.Equal(AnalysisStatus.AiUnavailable, result.Status);
        Assert.NotEmpty(result.SimilarIncidents);
        Assert.All(result.SimilarIncidents, i => Assert.Equal(["text"], i.MatchedBy));
        Assert.NotEmpty(result.Diagnostics);
        Assert.Contains("text search", result.Warning, StringComparison.OrdinalIgnoreCase);
        AssertSafe(result.Warning);
    }

    [Fact]
    public async Task Only_embedding_down_continues_analysis_with_warning()
    {
        // An HTTP timeout surfaces as TaskCanceledException without the caller having cancelled.
        var pipeline = await CreatePipelineAsync(
            Failing(new TaskCanceledException(InternalError)), new StubChat(PlanJson, UnknownJson), fallback: true);

        var result = await AnalyzeAsync(pipeline, TestContext.Current.CancellationToken);

        Assert.Equal(AnalysisStatus.InsufficientEvidence, result.Status);
        Assert.NotEmpty(result.SimilarIncidents);
        Assert.Equal("DIAG-JOB-FAILURES", Assert.Single(result.Diagnostics).Id);
        Assert.Contains("text search", result.Warning, StringComparison.OrdinalIgnoreCase);
        AssertSafe(result.Warning);
    }

    [Fact]
    public async Task Fallback_is_off_by_default_and_the_original_failure_propagates()
    {
        Assert.False(new AnalysisPipelineOptions().TextSearchFallback);
        var original = new HttpRequestException(InternalError);
        var pipeline = await CreatePipelineAsync(Failing(original), new StubChat(PlanJson, UnknownJson), fallback: false);

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() => AnalyzeAsync(pipeline, TestContext.Current.CancellationToken));

        Assert.Same(original, thrown);
    }

    [Fact]
    public async Task User_cancellation_during_embedding_still_cancels()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var embeddings = new StubEmbeddings(ct =>
        {
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The caller's token was not passed to the embedding service.");
        });
        var pipeline = await CreatePipelineAsync(embeddings, new StubChat(PlanJson, UnknownJson), fallback: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AnalyzeAsync(pipeline, cts.Token));
    }

    [Fact]
    public async Task Database_failure_after_embedding_is_not_reported_as_ai_failure()
    {
        // The embedding succeeds, but SQL Server rejects a 3-dimension vector against VECTOR(768).
        var embeddings = new StubEmbeddings(_ => Task.FromResult(
            new GeneratedEmbeddings<Embedding<float>>([new Embedding<float>(new float[] { 1, 2, 3 })])));
        var pipeline = await CreatePipelineAsync(embeddings, new StubChat(PlanJson, UnknownJson), fallback: true);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => AnalyzeAsync(pipeline, TestContext.Current.CancellationToken));

        Assert.IsType<SqlException>(ex.GetBaseException());
    }

    [Fact]
    public async Task Database_offline_is_not_reported_as_ai_failure()
    {
        var offline = new SqlConnectionStringBuilder(fixture.CopilotAppConnectionString) { InitialCatalog = "NoSuchDatabase" }.ConnectionString;
        var pipeline = await CreatePipelineAsync(
            Failing(new HttpRequestException(InternalError)),
            new StubChat(PlanJson, UnknownJson),
            fallback: true,
            () => new CopilotDbContext(new DbContextOptionsBuilder<CopilotDbContext>().UseSqlServer(offline).Options));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => AnalyzeAsync(pipeline, TestContext.Current.CancellationToken));

        Assert.IsType<SqlException>(ex.GetBaseException());
    }
}
