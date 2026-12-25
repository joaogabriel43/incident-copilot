using System.Net;

namespace IncidentCopilot.Api;

public static class LoopbackGuard
{
    public static void ValidateUrls(IEnumerable<string> rawUrls)
    {
        var urls = rawUrls
            .SelectMany(u => u.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();

        if (urls.Count == 0)
        {
            throw new InvalidOperationException("No listening URLs configured. Bind explicitly to a loopback address (e.g., http://127.0.0.1:5080).");
        }

        foreach (var raw in urls)
        {
            if (raw.Contains('*', StringComparison.Ordinal) || raw.Contains('+', StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Refusing to listen on wildcard URL '{raw}'. Only loopback addresses are allowed because there is no login.");
            }

            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri))
            {
                throw new InvalidOperationException($"Invalid listening URL '{raw}'.");
            }

            if (!IsLoopbackHost(uri.Host))
            {
                throw new InvalidOperationException($"Refusing to listen on non-loopback host '{uri.Host}' in '{raw}'. Only loopback addresses are allowed because there is no login.");
            }
        }
    }

    private static bool IsLoopbackHost(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var trimmed = host.Trim('[', ']');
        return IPAddress.TryParse(trimmed, out var ip) && IPAddress.IsLoopback(ip);
    }
}
