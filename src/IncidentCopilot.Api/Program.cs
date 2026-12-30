using System.Threading.RateLimiting;
using IncidentCopilot.Api;
using IncidentCopilot.Core.Abstractions;
using IncidentCopilot.Core.Analysis;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Diagnostics;
using IncidentCopilot.Core.Observability;
using IncidentCopilot.Infrastructure.Ai;
using IncidentCopilot.Infrastructure.Diagnostics;
using IncidentCopilot.Infrastructure.Persistence;
using IncidentCopilot.Infrastructure.Retrieval;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

LoopbackGuard.ValidateConfiguration(builder.Configuration, builder.WebHost.GetSetting("urls"));

builder.Services.AddProblemDetails();
builder.Services.AddRazorPages();

var permitLimit = builder.Configuration.GetValue("RateLimiting:PermitLimit", 30);
var windowSeconds = builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/problem+json";
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            type = "https://httpstatuses.com/429",
            title = "Too Many Requests",
            status = 429,
            detail = "Analysis request rate limit exceeded. Please retry later."
        }, token);
    };
    options.AddFixedWindowLimiter("analyses", limiter =>
    {
        limiter.PermitLimit = permitLimit;
        limiter.Window = TimeSpan.FromSeconds(windowSeconds);
        limiter.QueueLimit = 0;
    });
});

var otlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing =>
    {
        tracing
            .AddSource(IncidentCopilotTelemetry.SourceName)
            .AddAspNetCoreInstrumentation();

        if (!string.IsNullOrWhiteSpace(otlpEndpoint) && Uri.TryCreate(otlpEndpoint, UriKind.Absolute, out var otlpUri))
        {
            tracing.AddOtlpExporter(o => o.Endpoint = otlpUri);
        }
    });

var aiSettings = AiProviderRegistration.ReadSettings(builder.Configuration);
builder.Services.AddSingleton(aiSettings);

builder.Services.AddSingleton<Func<CopilotDbContext>>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    return () =>
    {
        var conn = config.GetConnectionString("CopilotDb")
            ?? Environment.GetEnvironmentVariable("COPILOT_DB_CONNECTION")
            ?? throw new InvalidOperationException("CopilotDb connection string is not configured.");
        var opts = new DbContextOptionsBuilder<CopilotDbContext>().UseSqlServer(conn).Options;
        return new CopilotDbContext(opts);
    };
});

builder.Services.AddSingleton<ILlmUsageLedger, EfLlmUsageLedger>();
builder.Services.AddSingleton<IAnalysisStore, EfAnalysisStore>();

builder.Services.AddSingleton<IDiagnosticRunner>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var shopDiagConn = config.GetConnectionString("ShopDbDiagReader")
        ?? Environment.GetEnvironmentVariable("SHOP_DIAG_CONNECTION")
        ?? throw new InvalidOperationException("ShopDbDiagReader connection string is not configured.");
    return new DiagnosticRunner(shopDiagConn, sp.GetRequiredService<Func<CopilotDbContext>>());
});

builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
    AiProviderRegistration.CreateOllamaEmbeddingGenerator(sp.GetRequiredService<AiSettings>())
        .AsBuilder()
        .UseLogging()
        .Build(sp));

builder.Services.AddSingleton<HybridIncidentSearch>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var minSim = config.GetValue<double?>("Retrieval:MinCosineSimilarity") ?? 0.70;
    return new HybridIncidentSearch(
        sp.GetRequiredService<Func<CopilotDbContext>>(),
        sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
        defaultMode: "vector",
        minCosineSimilarity: minSim);
});
builder.Services.AddSingleton<IIncidentSearch>(sp => sp.GetRequiredService<HybridIncidentSearch>());
builder.Services.AddSingleton<IIncidentDetailsProvider>(sp => sp.GetRequiredService<HybridIncidentSearch>());

builder.Services.AddSingleton<IChatClient>(sp =>
{
    var rawClient = AiProviderRegistration.CreateChatClient(
        sp.GetRequiredService<AiSettings>(),
        sp.GetRequiredService<IConfiguration>(),
        sp.GetRequiredService<ILlmUsageLedger>());

    // Never capture sensitive prompt/response payloads in telemetry spans.
    return new ChatClientBuilder(rawClient)
        .UseOpenTelemetry(configure: c => c.EnableSensitiveData = false)
        .Build(sp);
});

builder.Services.AddScoped<AnalysisPipeline>(sp =>
{
    var settings = sp.GetRequiredService<AiSettings>();
    var modelName = string.Equals(settings.Provider, "OpenAI", StringComparison.OrdinalIgnoreCase)
        ? settings.OpenAiModel
        : settings.OllamaChatModel;

    return new AnalysisPipeline(
        sp.GetRequiredService<IIncidentSearch>(),
        sp.GetRequiredService<IIncidentDetailsProvider>(),
        sp.GetRequiredService<IDiagnosticRunner>(),
        sp.GetRequiredService<IChatClient>(),
        sp.GetRequiredService<IAnalysisStore>(),
        new AnalysisPipelineOptions(ModelName: modelName, SearchMode: "vector", TextSearchFallback: true));
});

var app = builder.Build();

var loopbackFailed = false;
app.Lifetime.ApplicationStarted.Register(() =>
{
    var server = app.Services.GetService<IServer>();
    if (string.Equals(server?.GetType().Name, "TestServer", StringComparison.Ordinal))
    {
        return;
    }

    try
    {
        LoopbackGuard.ValidateEffectiveAddresses(app.Urls);
    }
    catch (Exception ex)
    {
        loopbackFailed = true;
        app.Logger.LogCritical(ex, "Effective server addresses failed loopback guard; stopping application.");
        app.Lifetime.StopApplication();
    }
});

app.Use(async (context, next) =>
{
    if (loopbackFailed)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsync("Server refused non-loopback binding.");
        return;
    }
    await next();
});

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/api/diagnostics", () =>
    Results.Ok(DiagnosticCatalog.All.Select(d => d.Metadata)));

app.MapPost("/api/analyses", async (
    AnalysisRequest request,
    AnalysisPipeline pipeline,
    CancellationToken cancellationToken) =>
{
    var description = (request.Description ?? string.Empty).Trim();
    if (description.Length is < AnalysisPipeline.MinDescriptionLength or > AnalysisPipeline.MaxDescriptionLength)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["description"] =
            [
                $"Description must be between {AnalysisPipeline.MinDescriptionLength} and {AnalysisPipeline.MaxDescriptionLength} characters."
            ]
        });
    }

    var result = await pipeline.AnalyzeAsync(request with { Description = description }, AnalysisMode.Full, cancellationToken);
    return Results.Ok(result);
}).RequireRateLimiting("analyses");

app.MapGet("/api/analyses/{id:guid}", async (
    Guid id,
    IAnalysisStore store,
    CancellationToken cancellationToken) =>
{
    var analysis = await store.GetAsync(id, cancellationToken);
    return analysis is null
        ? Results.Problem(title: "Analysis not found", statusCode: StatusCodes.Status404NotFound)
        : Results.Ok(analysis);
});

app.MapRazorPages();

app.Run();

public partial class Program;
