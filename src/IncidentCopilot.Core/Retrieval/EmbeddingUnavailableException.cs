namespace IncidentCopilot.Core.Retrieval;

/// <summary>The query embedding could not be generated. Database failures never use this type.</summary>
public sealed class EmbeddingUnavailableException(Exception innerException)
    : Exception("Query embedding generation failed.", innerException);
