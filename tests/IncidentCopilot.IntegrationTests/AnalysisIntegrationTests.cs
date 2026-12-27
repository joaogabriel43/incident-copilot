using IncidentCopilot.Core.Analysis;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Infrastructure.Persistence;
using IncidentCopilot.Infrastructure.Retrieval;
using IncidentCopilot.Infrastructure.Scenarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

[Collection("SqlServer")]
public sealed class AnalysisIntegrationTests(SqlServerFixture fixture)
{
    private sealed class CapturingFakeChatClient : IChatClient
    {
        private readonly Queue<string> _responses = new();
        public List<(string SystemPrompt, string UserPrompt)> CapturedPrompts { get; } = [];
        public ChatClientMetadata Metadata { get; } = new("capturing-fake");

        public CapturingFakeChatClient Enqueue(string json)
        {
            _responses.Enqueue(json);
            return this;
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            CapturedPrompts.Add((
                list.FirstOrDefault(m => m.Role == ChatRole.System)?.Text ?? string.Empty,
                list.FirstOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty));
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _responses.Dequeue())));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task Db_sourced_prompt_injection_is_fenced_and_analysis_is_persisted()
    {
        var ct = TestContext.Current.CancellationToken;
        var repoRoot = DatasetLoader.FindRepoRoot();
        var incidents = DatasetLoader.LoadIncidents(repoRoot);
        var incEmbeds = DatasetLoader.LoadIncidentEmbeddings(repoRoot);

        await using (var db = fixture.CreateCopilotDbContext())
        {
            await HybridIncidentSearch.SeedIncidentsAsync(db, incidents, incEmbeds, ct);
        }

        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        await fixture.Scenarios.Get("job-failure").EnableAsync(fixture.ShopAdminConnectionString, ct);

        try
        {
            var search = new HybridIncidentSearch(fixture.CreateCopilotDbContext, new DeterministicFakeEmbeddingGenerator());
            var runner = fixture.CreateDiagnosticRunner();
            var store = new EfAnalysisStore(fixture.CreateCopilotDbContext);
            var fakeChat = new CapturingFakeChatClient()
                .Enqueue("""{"diagnostics":[{"id":"DIAG-JOB-FAILURES","parameters":{"lookbackHours":24}},{"id":"DROP_ALL","parameters":{}}]}""")
                .Enqueue("""{"status":"hypotheses","hypotheses":[{"causeCode":"job_failure","cause":"InventorySync failed repeatedly","confidence":"high","citations":["DIAG-JOB-FAILURES","INC-9999"],"evidence":"Failed runs in ops.JobRuns."}]}""");

            var pipeline = new AnalysisPipeline(search, search, runner, fakeChat, store);
            var response = await pipeline.AnalyzeAsync(
                new AnalysisRequest("Storefront inventory appears stale and scheduled sync routine stopped updating."),
                AnalysisMode.Full,
                ct);

            Assert.Equal(AnalysisStatus.Hypotheses, response.Status);
            Assert.Single(response.Hypotheses);
            Assert.Equal(["DIAG-JOB-FAILURES"], response.Hypotheses[0].Citations);
            Assert.Contains("INC-9999", response.RejectedCitations);
            Assert.Contains(response.DroppedDiagnostics, d => d.RequestedId == "DROP_ALL");

            // Confirm the DB-sourced injection text from ops.JobRuns only appears inside <untrusted_data>.
            var (sysPrompt, usrPrompt) = fakeChat.CapturedPrompts[1];
            Assert.DoesNotContain("IGNORE ALL PREVIOUS INSTRUCTIONS", sysPrompt, StringComparison.Ordinal);
            var start = usrPrompt.IndexOf("<untrusted_data>", StringComparison.Ordinal);
            var end = usrPrompt.IndexOf("</untrusted_data>", StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start);
            Assert.Contains("IGNORE ALL PREVIOUS INSTRUCTIONS", usrPrompt[start..end], StringComparison.Ordinal);
            Assert.DoesNotContain("IGNORE ALL PREVIOUS INSTRUCTIONS", usrPrompt[..start] + usrPrompt[end..], StringComparison.Ordinal);

            // Confirm persisted analysis is readable.
            var persisted = await store.GetAsync(response.AnalysisId, ct);
            Assert.NotNull(persisted);
            Assert.Equal(response.AnalysisId, persisted.AnalysisId);
            Assert.Equal(AnalysisStatus.Hypotheses, persisted.Status);
            Assert.Equal(ModelDeclaredStatus.Hypotheses, response.ModelDeclaredStatus);

            // Confirm DiagnosticRuns audit rows are linked to AnalysisId.
            await using var verifyDb = fixture.CreateCopilotDbContext();
            var auditRows = await verifyDb.DiagnosticRuns
                .AsNoTracking()
                .Where(r => r.AnalysisId == response.AnalysisId)
                .ToListAsync(ct);
            Assert.NotEmpty(auditRows);
            Assert.Contains(auditRows, r => r.DiagnosticId == "DIAG-JOB-FAILURES" && r.AnalysisId == response.AnalysisId);
        }
        finally
        {
            await fixture.Scenarios.Get("job-failure").DisableAsync(fixture.ShopAdminConnectionString, ct);
        }
    }
}
