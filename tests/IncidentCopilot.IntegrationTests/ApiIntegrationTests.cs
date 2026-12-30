using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using IncidentCopilot.Core.Abstractions;
using IncidentCopilot.Core.Analysis;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Observability;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Infrastructure.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Trace;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

public sealed class ApiIntegrationTests
{
    private sealed class StubSearch : IIncidentSearch, IIncidentDetailsProvider
    {
        private static readonly IncidentRecord Sample = new(
            "INC-0001", "Checkout lock wait", "Orders timed out", "Open tx", "blocking", "Rollback", ["lock"], ["DIAG-BLOCKING"]);

        public Task<IReadOnlyList<SimilarIncidentResult>> SearchAsync(string query, string mode, int top, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SimilarIncidentResult>>([new SimilarIncidentResult(Sample.Id, Sample.Title, Sample.CauseCode, 0.95, ["vector"])]);

        public Task<IReadOnlyList<IncidentRecord>> GetByIdsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<IncidentRecord>>([Sample]);
    }

    private sealed class StubDiagnosticRunner : IDiagnosticRunner
    {
        public Task<DiagnosticExecutionResult> RunAsync(string diagnosticId, IReadOnlyDictionary<string, object?>? parameters, int? timeoutSeconds = null, Guid? analysisId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new DiagnosticExecutionResult(
                diagnosticId, Guid.NewGuid(), new Dictionary<string, object?>(), DiagnosticRunStatus.Ok, 10, 1, false,
                new DiagnosticFinding(FindingSeverity.Critical, "Blocked session detected", ["Session 55 waiting"]), []));
    }

    private sealed class InMemoryAnalysisStore : IAnalysisStore
    {
        private readonly ConcurrentDictionary<Guid, AnalysisResponse> _store = new();
        public Task SaveAsync(AnalysisResponse response, AnalysisRequest request, CancellationToken cancellationToken = default)
        {
            _store[response.AnalysisId] = response;
            return Task.CompletedTask;
        }
        public Task<AnalysisResponse?> GetAsync(Guid analysisId, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.GetValueOrDefault(analysisId));
    }

    private sealed class ScriptedChatClient : IChatClient
    {
        private int _call;
        public ChatClientMetadata Metadata { get; } = new("api-test-fake");

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var idx = Interlocked.Increment(ref _call);
            var json = idx % 2 == 1
                ? """{"diagnostics":[{"id":"DIAG-BLOCKING","parameters":{"minWaitSeconds":1}}]}"""
                : """{"status":"hypotheses","hypotheses":[{"causeCode":"blocking","cause":"Open lock on Inventory","confidence":"high","citations":["DIAG-BLOCKING","INC-0001"],"evidence":"Blocking session detected."}]}""";
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private const string InternalError = "Connection refused (127.0.0.1:11434) CANARY_INCIDENT_TEXT";

    private sealed class EmbeddingDownSearch : IIncidentSearch, IIncidentDetailsProvider
    {
        private readonly StubSearch _inner = new();

        public Task<IReadOnlyList<SimilarIncidentResult>> SearchAsync(string query, string mode, int top, CancellationToken cancellationToken = default)
            => mode == "text"
                ? _inner.SearchAsync(query, mode, top, cancellationToken)
                : throw new EmbeddingUnavailableException(new HttpRequestException(InternalError));

        public Task<IReadOnlyList<IncidentRecord>> GetByIdsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default)
            => _inner.GetByIdsAsync(ids, cancellationToken);
    }

    private sealed class DownChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new HttpRequestException(HttpRequestError.ConnectionError, InternalError);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static WebApplicationFactory<Program> CreateOllamaDownFactory()
        => CreateFactory([]).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IIncidentSearch>();
            services.RemoveAll<IChatClient>();
            services.AddSingleton<IIncidentSearch, EmbeddingDownSearch>();
            services.AddSingleton<IChatClient>(new TransportRetryChatClient(new DownChatClient()));
        }));

    private static void AssertNoInternalDetails(string body)
    {
        Assert.DoesNotContain("127.0.0.1", body, StringComparison.Ordinal);
        Assert.DoesNotContain("11434", body, StringComparison.Ordinal);
        Assert.DoesNotContain("CANARY_INCIDENT_TEXT", body, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Api_returns_ai_unavailable_instead_of_500_when_ollama_is_down()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateOllamaDownFactory();
        using var client = factory.CreateClient();

        var post = await client.PostAsJsonAsync("/api/analyses", new AnalysisRequest("Checkout timed out waiting for a row lock."), ct);
        var body = await post.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        var result = await post.Content.ReadFromJsonAsync<AnalysisResponse>(ct);
        Assert.NotNull(result);
        Assert.Equal(AnalysisStatus.AiUnavailable, result.Status);
        Assert.NotEmpty(result.SimilarIncidents);
        Assert.NotEmpty(result.Diagnostics);
        Assert.Contains("text search", result.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(result.Usage.TransportLog!);
        AssertNoInternalDetails(body);
    }

    [Fact]
    public async Task Page_shows_warning_incidents_and_diagnostics_when_ollama_is_down()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateOllamaDownFactory();
        using var client = factory.CreateClient();
        var token = Regex.Match(await client.GetStringAsync("/", ct), "__RequestVerificationToken[^>]*value=\"([^\"]+)\"").Groups[1].Value;

        var post = await client.PostAsync("/", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Description"] = "Checkout timed out waiting for a row lock.",
            ["__RequestVerificationToken"] = token
        }), ct);
        var html = await post.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Contains("AiUnavailable", html, StringComparison.Ordinal);
        Assert.Contains("text search", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("INC-0001", html, StringComparison.Ordinal);
        Assert.Contains("DIAG-BLOCKING", html, StringComparison.Ordinal);
        AssertNoInternalDetails(html);
    }

    private static WebApplicationFactory<Program> CreateFactory(List<Activity> exported, int permitLimit = 30)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Urls", "http://127.0.0.1:5080");
            builder.UseSetting("RateLimiting:PermitLimit", permitLimit.ToString());
            builder.UseSetting("RateLimiting:WindowSeconds", "60");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IIncidentSearch>();
                services.RemoveAll<IIncidentDetailsProvider>();
                services.RemoveAll<IDiagnosticRunner>();
                services.RemoveAll<IAnalysisStore>();
                services.RemoveAll<IChatClient>();

                var stubSearch = new StubSearch();
                services.AddSingleton<IIncidentSearch>(stubSearch);
                services.AddSingleton<IIncidentDetailsProvider>(stubSearch);
                services.AddSingleton<IDiagnosticRunner, StubDiagnosticRunner>();
                services.AddSingleton<IAnalysisStore, InMemoryAnalysisStore>();
                services.AddSingleton<IChatClient, ScriptedChatClient>();

                services.AddOpenTelemetry().WithTracing(t => t
                    .AddSource(IncidentCopilotTelemetry.SourceName)
                    .AddInMemoryExporter(exported));
            });
        });

    [Fact]
    public async Task Health_diagnostics_ui_and_validation_endpoints_work()
    {
        var ct = TestContext.Current.CancellationToken;
        var exported = new List<Activity>();
        await using var factory = CreateFactory(exported);
        using var client = factory.CreateClient();

        var health = await client.GetAsync("/health", ct);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var diags = await client.GetFromJsonAsync<JsonElement>("/api/diagnostics", ct);
        Assert.Equal(8, diags.GetArrayLength());

        var bad = await client.PostAsJsonAsync("/api/analyses", new AnalysisRequest("too short"), ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("problem+json", bad.Content.Headers.ContentType?.MediaType ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var notFound = await client.GetAsync($"/api/analyses/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Contains("problem+json", notFound.Content.Headers.ContentType?.MediaType ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var ui = await client.GetStringAsync("/", ct);
        Assert.Contains("incident-copilot", ui, StringComparison.Ordinal);
        Assert.Contains("Analyze Incident", ui, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_and_get_analysis_exports_stage_spans_without_leaking_incident_text()
    {
        var ct = TestContext.Current.CancellationToken;
        const string secretPhrase = "UNIQUE_INCIDENT_SECRET_XYZ_987654321";
        var exported = new List<Activity>();
        await using var factory = CreateFactory(exported);
        using var client = factory.CreateClient();

        var post = await client.PostAsJsonAsync(
            "/api/analyses",
            new AnalysisRequest($"Checkout timed out repeatedly during demo: {secretPhrase}"),
            ct);
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);

        var created = await post.Content.ReadFromJsonAsync<AnalysisResponse>(ct);
        Assert.NotNull(created);
        Assert.Equal(AnalysisStatus.Hypotheses, created.Status);
        Assert.Single(created.Hypotheses);

        var fetched = await client.GetFromJsonAsync<AnalysisResponse>($"/api/analyses/{created.AnalysisId}", ct);
        Assert.NotNull(fetched);
        Assert.Equal(created.AnalysisId, fetched.AnalysisId);

        var spanNames = exported.Select(a => a.OperationName).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("analysis.search", spanNames);
        Assert.Contains("analysis.plan", spanNames);
        Assert.Contains("analysis.diagnostic", spanNames);
        Assert.Contains("analysis.hypothesize", spanNames);
        Assert.Contains("analysis.validate", spanNames);

        foreach (var activity in exported)
        {
            foreach (var tag in activity.TagObjects)
            {
                var valueText = tag.Value?.ToString() ?? string.Empty;
                Assert.DoesNotContain(secretPhrase, valueText, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task Rate_limiter_rejects_requests_exceeding_window_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        var exported = new List<Activity>();
        await using var factory = CreateFactory(exported, permitLimit: 2);
        using var client = factory.CreateClient();

        var req = new AnalysisRequest("Checkout timed out waiting for inventory row lock during load test.");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/analyses", req, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/analyses", req, ct)).StatusCode);

        var third = await client.PostAsJsonAsync("/api/analyses", req, ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }
}
