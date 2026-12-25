using IncidentCopilot.Core.Analysis;
using IncidentCopilot.Core.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace IncidentCopilot.Api.Pages;

public sealed class IndexModel(AnalysisPipeline pipeline) : PageModel
{
    [BindProperty]
    public string Description { get; set; } = string.Empty;

    [BindProperty]
    public string? Service { get; set; }

    public string? ValidationError { get; private set; }
    public AnalysisResponse? Result { get; private set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var trimmed = (Description ?? string.Empty).Trim();
        if (trimmed.Length is < AnalysisPipeline.MinDescriptionLength or > AnalysisPipeline.MaxDescriptionLength)
        {
            ValidationError = $"Please describe the incident using between {AnalysisPipeline.MinDescriptionLength} and {AnalysisPipeline.MaxDescriptionLength} characters.";
            return Page();
        }

        Result = await pipeline.AnalyzeAsync(
            new AnalysisRequest(trimmed, string.IsNullOrWhiteSpace(Service) ? null : Service.Trim()),
            AnalysisMode.Full,
            cancellationToken);

        return Page();
    }
}
