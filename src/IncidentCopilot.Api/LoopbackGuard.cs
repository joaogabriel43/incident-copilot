using System.Net;
using Microsoft.Extensions.Configuration;

namespace IncidentCopilot.Api;

public static class LoopbackGuard
{
    public const string DefaultUrl = "http://127.0.0.1:5080";

    public static void ValidateConfiguration(IConfiguration configuration, string? webHostUrls = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var httpPorts = configuration["HTTP_PORTS"] ?? Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS");
        if (!string.IsNullOrWhiteSpace(httpPorts))
        {
            throw new InvalidOperationException(
                $"Refusing to start with ASPNETCORE_HTTP_PORTS='{httpPorts}' because it binds wildcard addresses. Use explicit loopback URLs (e.g., {DefaultUrl}).");
        }

        var httpsPorts = configuration["HTTPS_PORTS"] ?? Environment.GetEnvironmentVariable("ASPNETCORE_HTTPS_PORTS");
        if (!string.IsNullOrWhiteSpace(httpsPorts))
        {
            throw new InvalidOperationException(
                $"Refusing to start with ASPNETCORE_HTTPS_PORTS='{httpsPorts}' because it binds wildcard addresses. Use explicit loopback URLs (e.g., {DefaultUrl}).");
        }

        var collected = new List<string>();
        var configUrls = configuration["Urls"];
        if (!string.IsNullOrWhiteSpace(configUrls))
        {
            collected.Add(configUrls);
        }

        if (!string.IsNullOrWhiteSpace(webHostUrls))
        {
            collected.Add(webHostUrls);
        }

        var aspnetCoreUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        if (!string.IsNullOrWhiteSpace(aspnetCoreUrls))
        {
            collected.Add(aspnetCoreUrls);
        }

        foreach (var endpoint in configuration.GetSection("Kestrel:Endpoints").GetChildren())
        {
            var endpointUrl = endpoint["Url"];
            if (!string.IsNullOrWhiteSpace(endpointUrl))
            {
                collected.Add(endpointUrl);
            }
        }

        if (collected.Count == 0)
        {
            collected.Add(DefaultUrl);
        }

        ValidateUrls(collected);
    }

    public static void ValidateEffectiveAddresses(IEnumerable<string> addresses)
    {
        var list = addresses.Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
        if (list.Count == 0)
        {
            throw new InvalidOperationException("No effective server listening addresses were bound.");
        }

        ValidateUrls(list);
    }

    public static void ValidateUrls(IEnumerable<string> rawUrls)
    {
        var urls = rawUrls
            .SelectMany(u => u.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();

        if (urls.Count == 0)
        {
            throw new InvalidOperationException($"No listening URLs configured. Bind explicitly to a loopback address (e.g., {DefaultUrl}).");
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
