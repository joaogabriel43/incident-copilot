#:project ../src/IncidentCopilot.Infrastructure/IncidentCopilot.Infrastructure.csproj
#:property PublishAot=false
#:property RestorePackagesWithLockFile=false

// Validates data/eval/final-v2.json without calling the chat model and without printing any case text.
// Default run: format, group sizes, forbidden terms, copied phrases, similarity groups (needs Ollama embeddings).
// With --scenarios: only confirms that each scenario raises only its expected diagnostic (needs SQL Server and .env).
// The two runs are independent and can run at the same time.
// Usage: .dotnet/dotnet run scripts/validate-final-v2.cs [-- --scenarios]

using System.Text.Json;
using System.Text.RegularExpressions;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Evaluation;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Infrastructure.Diagnostics;
using IncidentCopilot.Infrastructure.Persistence;
using IncidentCopilot.Infrastructure.Retrieval;
using IncidentCopilot.Infrastructure.Scenarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using OllamaSharp;

const double Cutoff = 0.70; // Same cutoff as verify-dev-groups and the frozen v2 configuration.
const int ShingleWords = 5; // Stricter than the default of 6 in TextOverlap.
const double NearDuplicateOfOldCase = 0.90;

var expectedGroups = new Dictionary<string, int>
{
    ["standard_known"] = 10,
    ["no_similar_incident_known"] = 10,
    ["misleading_similar_incident"] = 8,
    ["standard_unknown"] = 6,
    ["unknown_with_unrelated_anomaly"] = 6
};
var causeByScenario = new Dictionary<string, string>
{
    ["blocking"] = "blocking",
    ["slow-queries"] = "slow_query",
    ["missing-index"] = "missing_index",
    ["table-growth"] = "table_growth",
    ["job-failure"] = "job_failure",
    ["stock-mismatch"] = "stock_payment_mismatch",
    ["duplicates"] = "duplicate_records",
    ["volume-shift"] = "volume_shift"
};

// Everyday words such as "orders", "payments", "customers" and "products" are allowed: no user can describe a shop without them.
var forbidden = new Regex(
    @"\b(dbo|ops|sql|quer(y|ies)|index(es|ed)?|tables?|databases?|schema|lock(s|ed|ing)?|deadlocks?|block(s|ed|ing|er)?|sessions?|transactions? log|scans?|"
    + @"duplicat\w*|mismatch\w*|growth|volume|spikes?|baseline|jobs?|schedul\w*|sync\w*|reconciliation|inventory|movements?|"
    + @"orderitems|auditevents|errorlog|jobruns|snapshots?|diag\w*|root cause|unknown|insufficient)\b|[a-z]+_[a-z]+|\b[A-Z][a-z]+[A-Z]\w*",
    RegexOptions.None);

var root = DatasetLoader.FindRepoRoot();
var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
List<EvalCase> Load(string name) =>
    JsonSerializer.Deserialize<List<EvalCase>>(File.ReadAllText(Path.Combine(root, "data", "eval", name)), json)!;

var failures = new List<string>();
void Check(bool ok, string message)
{
    if (!ok) failures.Add(message);
}

var cases = Load("final-v2.json");
var incidents = DatasetLoader.LoadIncidents(root);
var oldCases = Load("dev.json").Concat(Load("final.json")).ToList();

if (!args.Contains("--scenarios"))
{
    // 1. Format
    using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "data", "eval", "final-v2.json"))))
    {
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var names = el.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);
            Check(names.SequenceEqual(["description", "expectedCause", "group", "id", "scenario"]), $"{el.GetProperty("id")}: unexpected fields");
        }
    }
    Check(cases.Count == 40, $"expected 40 cases, got {cases.Count}");
    Check(cases.Select(c => c.Id).Distinct().Count() == cases.Count, "repeated ids");
    Check(cases.Select(c => c.Description).Distinct().Count() == cases.Count, "repeated descriptions");
    foreach (var (group, size) in expectedGroups)
    {
        Check(cases.Count(c => c.Group == group) == size, $"group {group}: expected {size}, got {cases.Count(c => c.Group == group)}");
    }

    foreach (var c in cases)
    {
        Check(Regex.IsMatch(c.Id, @"^FV2-\d{2}$"), $"{c.Id}: bad id");
        Check(expectedGroups.ContainsKey(c.Group), $"{c.Id}: unknown group '{c.Group}'");
        Check(c.Description.Length is >= 60 and <= 400 && c.Description.All(ch => ch < 128), $"{c.Id}: length or non-ASCII text");
        var hit = forbidden.Match(c.Description.ToLowerInvariant());
        if (!hit.Success) hit = forbidden.Match(c.Description);
        Check(!hit.Success, $"{c.Id}: forbidden term '{hit.Value}'");

        var scenarioOk = c.Group switch
        {
            "standard_unknown" => c.Scenario == "healthy" && c.ExpectedCause == "unknown",
            "unknown_with_unrelated_anomaly" => causeByScenario.ContainsKey(c.Scenario) && c.ExpectedCause == "unknown",
            _ => causeByScenario.TryGetValue(c.Scenario, out var cause) && cause == c.ExpectedCause
        };
        Check(scenarioOk, $"{c.Id}: scenario '{c.Scenario}' and answer '{c.ExpectedCause}' do not fit the group");
    }

    // 2. Copied phrases (only counts and ids are printed)
    foreach (var c in cases)
    {
        foreach (var i in incidents)
        {
            var n = TextOverlap.SharedShingles($"{i.Title}\n{i.Symptoms}\n{i.Cause}\n{i.Resolution}", c.Description, ShingleWords).Count;
            Check(n == 0, $"{c.Id}: {n} phrase(s) of {ShingleWords} words shared with {i.Id}");
        }
        foreach (var o in oldCases)
        {
            var n = TextOverlap.SharedShingles(o.Description, c.Description, ShingleWords).Count;
            Check(n == 0, $"{c.Id}: {n} phrase(s) of {ShingleWords} words shared with {o.Id}");
        }
    }

    // 3. Similarity groups, using the same embeddings and exact cosine as the application search
    var ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://127.0.0.1:11434/";
    var vectors = DatasetLoader.LoadIncidentEmbeddings(root).Items.ToDictionary(i => i.Id, i => i.Vector);
    using var client = new OllamaApiClient(new Uri(ollamaUrl), "nomic-embed-text");
    IEmbeddingGenerator<string, Embedding<float>> generator = client;
    var embedded = await generator.GenerateAsync(cases.Concat(oldCases).Select(c => HybridIncidentSearch.QueryPrefix + c.Description).ToList());
    var caseVectors = embedded.Select(e => e.Vector.ToArray()).ToList();
    double Similarity(float[] a, float[] b) => 1.0 - RetrievalMetrics.CosineDistance(a, b);

    Console.WriteLine($"{"id",-7} {"group",-31} {"scenario",-15} {"top1",-31} {"sim",-6} {">=cut",-5} {"right",-5} old-sim");
    for (var n = 0; n < cases.Count; n++)
    {
        var c = cases[n];
        var top5 = incidents
            .Select(i => (i.Id, i.CauseCode, Sim: Similarity(vectors[i.Id], caseVectors[n])))
            .OrderByDescending(x => x.Sim).ThenBy(x => x.Id, StringComparer.Ordinal).Take(5).ToList();
        var retrieved = top5.Where(x => x.Sim >= Cutoff).ToList();
        var top1 = top5[0];
        var oldSim = Enumerable.Range(cases.Count, oldCases.Count).Max(k => Similarity(caseVectors[k], caseVectors[n]));

        switch (c.Group)
        {
            case "standard_known":
                Check(top1.Sim >= Cutoff && top1.CauseCode == c.ExpectedCause, $"{c.Id}: needs a similar incident with the right cause on top");
                break;
            case "no_similar_incident_known":
                Check(retrieved.Count == 0, $"{c.Id}: must have no incident at or above the cutoff");
                break;
            case "misleading_similar_incident":
                Check(top1.Sim >= Cutoff && top1.CauseCode != c.ExpectedCause, $"{c.Id}: needs a similar incident with the wrong cause on top");
                break;
            default:
                // Fairness: diagnostics can refute a data-related precedent, but not an external/config/other one.
                Check(retrieved.All(x => causeByScenario.ContainsValue(x.CauseCode)), $"{c.Id}: a retrieved incident offers a cause that no diagnostic can refute");
                Check(c.Scenario == "healthy" || retrieved.All(x => x.CauseCode != causeByScenario[c.Scenario]), $"{c.Id}: a retrieved incident links the complaint to the planted anomaly");
                break;
        }
        Check(oldSim < NearDuplicateOfOldCase, $"{c.Id}: too close to a dev/final case ({oldSim:F3})");

        Console.WriteLine($"{c.Id,-7} {c.Group,-31} {c.Scenario,-15} {top1.Id + " " + top1.CauseCode,-31} {top1.Sim:F4} {retrieved.Count,-5} {retrieved.Count(x => x.CauseCode == c.ExpectedCause),-5} {oldSim:F3}");
    }
}
else
{
    // 4. Scenarios
    var env = File.ReadAllLines(Path.Combine(root, ".env")).Where(l => l.Contains('=') && !l.StartsWith('#'))
        .Select(l => l.Split('=', 2)).ToDictionary(p => p[0].Trim(), p => p[1].Trim());
    string Conn(string user, string key, string db) =>
        $"Server=127.0.0.1,14333;User Id={user};Password={env[key]};Database={db};TrustServerCertificate=True;Encrypt=False;";
    var admin = Conn("sa", "SA_PASSWORD", "ShopDb");
    var options = new DbContextOptionsBuilder<CopilotDbContext>().UseSqlServer(Conn("copilot_app", "COPILOT_APP_PASSWORD", "CopilotDb")).Options;
    var runner = new DiagnosticRunner(Conn("diag_reader", "DIAG_READER_PASSWORD", "ShopDb"), () => new CopilotDbContext(options));
    var manager = new ScenarioManager();

    // Scenarios are deterministic and do not depend on the case, so each one is checked once.
    foreach (var name in cases.Select(c => c.Scenario).Distinct())
    {
        await manager.ResetToHealthyAsync(admin);
        IAsyncDisposable? blocking = null;
        if (name == "blocking")
        {
            blocking = await BlockingScenario.StartBlockingAsync(admin);
            await Task.Delay(1200);
        }
        else if (name != "healthy")
        {
            await manager.Get(name).EnableAsync(admin);
        }
        if (name != "slow-queries") await manager.Get("slow-queries").DisableAsync(admin);

        var (ok, violations) = await ScenarioManager.VerifyOnlyExpectedDiagnosticAlarmsAsync(runner, name);
        Check(ok, $"scenario {name}: {string.Join(" | ", violations)}");
        Console.WriteLine($"scenario {name,-15} expected={ScenarioManager.ExpectedDiagnosticIdForScenario(name) ?? "none",-28} {(ok ? "PASS" : "FAIL")}");
        if (blocking is not null) await blocking.DisposeAsync();
    }
    await manager.ResetToHealthyAsync(admin);
}

foreach (var f in failures) Console.WriteLine($"FAIL {f}");
Console.WriteLine(failures.Count == 0 ? "PASS" : $"{failures.Count} failure(s).");
return failures.Count == 0 ? 0 : 1;
