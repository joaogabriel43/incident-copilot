using IncidentCopilot.Core.Diagnostics;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/api/diagnostics", () =>
    Results.Ok(DiagnosticCatalog.All.Select(d => d.Metadata)));

app.Run();

public partial class Program;
