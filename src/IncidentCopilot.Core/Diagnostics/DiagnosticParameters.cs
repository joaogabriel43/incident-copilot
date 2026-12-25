using System.Globalization;
using System.Text.Json;

namespace IncidentCopilot.Core.Diagnostics;

public sealed record ParameterValidationResult(
    bool IsValid,
    IReadOnlyDictionary<string, object?> Values,
    IReadOnlyList<string> Errors);

public static class DiagnosticParameters
{
    public static ParameterValidationResult Validate(
        DiagnosticMetadata metadata,
        IReadOnlyDictionary<string, object?>? rawParameters)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var input = rawParameters ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var definitions = metadata.Parameters.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var validated = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();

        foreach (var key in input.Keys)
        {
            if (!definitions.ContainsKey(key))
            {
                errors.Add($"Unknown parameter '{key}' for diagnostic '{metadata.Id}'.");
            }
        }

        foreach (var def in metadata.Parameters)
        {
            var provided = TryGetIgnoreCase(input, def.Name, out var rawValue);
            if (!provided || rawValue is null || (rawValue is JsonElement je && je.ValueKind == JsonValueKind.Null))
            {
                if (def.DefaultValue is not null)
                {
                    validated[def.Name] = def.DefaultValue;
                    continue;
                }

                if (def.Required)
                {
                    errors.Add($"Missing required parameter '{def.Name}'.");
                }
                else
                {
                    validated[def.Name] = def.Type == ParameterType.String ? string.Empty : null;
                }

                continue;
            }

            switch (def.Type)
            {
                case ParameterType.Int:
                    if (!TryConvertToInt(rawValue, out var intVal))
                    {
                        errors.Add($"Parameter '{def.Name}' must be an integer.");
                        break;
                    }

                    if (def.MinInt.HasValue && intVal < def.MinInt.Value)
                    {
                        errors.Add($"Parameter '{def.Name}' must be >= {def.MinInt.Value} (got {intVal}).");
                        break;
                    }

                    if (def.MaxInt.HasValue && intVal > def.MaxInt.Value)
                    {
                        errors.Add($"Parameter '{def.Name}' must be <= {def.MaxInt.Value} (got {intVal}).");
                        break;
                    }

                    validated[def.Name] = intVal;
                    break;

                case ParameterType.String:
                    if (!TryConvertToString(rawValue, out var strVal))
                    {
                        errors.Add($"Parameter '{def.Name}' must be a string.");
                        break;
                    }

                    if (def.MaxLength.HasValue && strVal.Length > def.MaxLength.Value)
                    {
                        errors.Add($"Parameter '{def.Name}' exceeds max length {def.MaxLength.Value}.");
                        break;
                    }

                    if (def.Required && string.IsNullOrWhiteSpace(strVal))
                    {
                        errors.Add($"Parameter '{def.Name}' cannot be blank.");
                        break;
                    }

                    validated[def.Name] = strVal;
                    break;

                default:
                    errors.Add($"Unsupported parameter type for '{def.Name}'.");
                    break;
            }
        }

        return new ParameterValidationResult(errors.Count == 0, validated, errors);
    }

    private static bool TryGetIgnoreCase(
        IReadOnlyDictionary<string, object?> dict,
        string name,
        out object? value)
    {
        foreach (var pair in dict)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static bool TryConvertToInt(object raw, out int result)
    {
        switch (raw)
        {
            case int i:
                result = i;
                return true;
            case long l when l is >= int.MinValue and <= int.MaxValue:
                result = (int)l;
                return true;
            case JsonElement { ValueKind: JsonValueKind.Number } je when je.TryGetInt32(out var ji):
                result = ji;
                return true;
            case string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var si):
                result = si;
                return true;
            default:
                result = 0;
                return false;
        }
    }

    private static bool TryConvertToString(object raw, out string result)
    {
        switch (raw)
        {
            case string s:
                result = s;
                return true;
            case JsonElement { ValueKind: JsonValueKind.String } je:
                result = je.GetString() ?? string.Empty;
                return true;
            default:
                result = string.Empty;
                return false;
        }
    }
}
